// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's view loop (A3 5, Carrying, with E8): Run checks a body under the selected view, once, and once more where a call has a projection that
// names Origins (naming; MirBorrows.Outliving). A conflict that either run finds is the view's, one record as two views' are (MirReport.Add). A run
// takes the view's Loans, its positions and slots (MirBorrows.Reaching), its holders (MirBorrows.Holders), endings, touches, the copies' entries
// and the passed fact (MirBorrows.Passes), then holder liveness backward and carrying forward over the dataflow's chains, each slot's set joined
// by node union, then the checks replay and R26-access's pass
// (MirBorrows.Defaults). A block's locations are carried in order, each planned on the state before it (Transfer, MirBorrows.Carrying), checked
// in the replay, then settled; at a destruction in place the Loans it ends are then removed from every slot (`step`: σ_out \ ended, so a
// call's transfer still reads its destroyed target), and before a Call that moves pending slots their inspection Loans (R-a,
// MirBorrows.Endings); in the replay, a copy's Entry(B) is gathered before its entry's plan.
// E8's held-slot index: End walks only the slots that may hold a Loan (Lends), so an ending costs the held slots, not every slot; no other
// slot has what an ending removes, so the states are those of a walk over all of them. Invariants: every slot with a Loan is in the index
// (Settle, which writes what a location enters, adds its slot: Hold); one that crosses heads stays from then to the end of the Run, the solve
// and the replay, since a chain or a join refills it without Settle; another leaves only when End finds none in it; the only reset is Initial.
internal sealed partial class MirBorrows
{
    [Transitional("PLAN G3360", Reason = "The run without names goes when the origin judge has the relations of SPEC 15.6.4 that MirBorrows.Outliving names.")]
    private bool naming; // Whether a projection stands, at a callee that no one sees, for each Origin that it names too (AddGroupEnds).
    private int chainHead = -1; // The chain that is carried: its head and first block.
    private int chainFirst;
    private bool replaying; // Whether Carry runs the checks replay.
    private Action<int>? read; // What LentAt's reader asks at each location; null in a compile.
    private int[] held = []; // The held-slot index's slots, heldCount of them (Hold, End).
    private bool[] inHeld = []; // By slot: whether it is in the index.
    private int heldCount;
    private long endings; // The slots that End has walked: a part of Work alone, for they are the live holders', not the carrying's.

    /// <summary>Gets the part of <see cref="Work"/> that carrying the Loans over the slots took: the forward problem without its endings and checks.</summary>
    internal long CarryingWork { get; private set; }

    /// <summary>Checks a body under the selected view; view 0 of a body no view decides checks it for every view.</summary>
    /// <param name="program">The program, whose drop table it reads and whose problems it adds to.</param>
    /// <param name="body">The body.</param>
    /// <param name="view">The selected view.</param>
    /// <param name="origins">The Origin stratum that judged the body and recorded its problems.</param>
    internal void Run(MirProgram program, MirBody body, long view, MirOrigins origins)
    {
        if (view > 0 && !moves.ViewDependent)
        {
            return;
        }

        (this.program, this.body, this.origins) = (program, body, origins);
        (this.view, this.views) = (view, moves.ViewDependent ? 1UL << (int)view : MirCases.Every(body));
        this.naming = false;
        this.RunOnce();
        this.naming = this.namingAt is not null && this.loanCount > 0;
        if (this.naming)
        {
            this.RunOnce();
        }
    }

    // One run of the view.
    private void RunOnce()
    {
        this.sets.Clear();
        this.Inputs();
        this.loanBase = this.Loose + (this.carried > 0 ? 1 : 0);
        this.BeginGraphs();
        this.Loans();
        this.Droppings();
        if (!this.producing)
        {
            // No input of a Loan-stratum producer, no problem (A3 6.1, D5; E7's γ, R3 and a slot write need no Loan, R4-M141).
            return;
        }

        this.Reach(); // The positions and what they lead to (MirBorrows.Reaching), of a body with something to check alone.
        this.Readings();
        this.Reservations();
        this.Caused(); // Rule W's elements (MirBorrows.Causes).
        this.Holders();
        this.Escapes();
        this.Endings();
        this.Touches();
        this.Entries();
        if (!this.Passes(MirCases.Every(this.body)))
        {
            return; // The passed fact's arena over the byte limit (MirBorrows.Passes, R4-M15a).
        }

        var words = (this.holderCount + 63) >> 6;
        var state = flow.Prepare((this.flowHolders + 63) >> 6, this.flowSlotCount, Math.Max(words, this.slotCount), out var arena);
        if (state is null)
        {
            MirDataflow.StorageLimit(this.program.Problems, this.body, MirCases.Every(this.body), MirStorageTable.Loans, arena); // R4-M15a.
            return;
        }

        this.walked = state;
        MirDataflow.Grow(ref this.eStores, this.body.Statements.Length + this.body.Blocks.Length);
        MirDataflow.Grow(ref this.now, this.slotCount);
        MirDataflow.Grow(ref this.changed, this.slotCount);
        MirDataflow.Grow(ref this.held, this.slotCount);
        MirDataflow.Grow(ref this.inHeld, this.slotCount);
        var liveness = new Liveness(this, state);
        flow.Backward(ref liveness);
        liveness.Recording = true;
        flow.ReplayBackward(ref liveness);
        var carrying = new Carrying(this, state);
        var work = this.Work + this.sets.Scanned;
        this.endings = 0;
        flow.Forward(ref carrying);
        this.CarryingWork += this.Work + this.sets.Scanned - work;
        carrying.Checks = true;
        this.Restamp();
        flow.Replay(ref carrying);
        this.DefaultAccesses();
        this.Bytes += this.sets.Bytes;
        this.Work += this.sets.Bytes + this.sets.Scanned + this.endings;
    }

    // The slots at the entry: none has a Loan of the body, a marked input's have its marker.
    private void Initial(ulong[] state)
    {
        state.AsSpan(0, this.slotCount).Clear();
        this.Mark(state);
        this.inHeld.AsSpan(0, this.slotCount).Clear();
        (this.heldCount, this.chainHead) = (0, -1);
    }

    // A block's locations: each planned on the state before it, checked there in the replay with the holders live after it, then settled. The
    // terminator's inspection Loans end before its plan (R-a), the Loans that the location destroys after it (E8).
    private void Carry(ulong[] state, int block, bool checks)
    {
        this.replaying = checks;
        this.EnterWebs(block);
        if (flow.Head(block) != this.chainHead || block == this.chainFirst)
        {
            (this.chainHead, this.chainFirst) = (flow.Head(block), block);
            this.Enter(this.chainHead);
        }

        var count = this.body.Blocks[block].Count;
        for (var i = 0; i <= count; i++)
        {
            var location = this.Location(block, i);
            var site = this.OpenAt(location);
            this.Work++;
            this.read?.Invoke(location);
            if (checks && this.copying && this.entering[location])
            {
                this.Entering(state, location);
            }

            if (i == count)
            {
                this.End(state, this.inspected[block]);
            }

            this.Advance(location);
            this.Transfer(state, block, i, location);
            if (checks)
            {
                this.Check(state, block, i, location);
            }

            this.Settle(state);
            this.End(state, this.ended[location]);
            this.Cross(location);
            types.CloseSite(site);
        }
    }

    // Ended Loans leave every slot (E8, R-a): the held ones alone have one; one that crosses no head and holds none any more leaves the index.
    private void End(ulong[] state, int ended)
    {
        if (ended == 0)
        {
            return;
        }

        var kept = 0;
        for (var i = 0; i < this.heldCount; i++)
        {
            var s = this.held[i];
            state[s] = State(this.sets.Remove(Placed(state[s]), ended), Onward(state[s]));
            this.inHeld[s] = s < this.flowSlotCount || this.Lends(state[s]);
            this.held[kept] = s;
            kept += this.inHeld[s] ? 1 : 0;
        }

        this.endings += this.heldCount;
        this.heldCount = kept;
    }

    // A slot that a location has given a Loan joins the held-slot index.
    private void Hold(ulong[] state, int slot)
    {
        if (!this.inHeld[slot] && this.Lends(state[slot]))
        {
            this.inHeld[slot] = true;
            this.held[this.heldCount++] = slot;
        }
    }

    // Whether a slot's word has a Loan.
    private bool Lends(ulong word) => this.sets.Elements(Placed(word)) is [.., var last] && last >= this.loanBase;

    // The forward problem over the slots: a head stores those that cross heads.
    private struct Carrying(MirBorrows owner, ulong[] state) : IMirFlow
    {
        internal bool Checks { get; set; }

        public readonly void Entry() => owner.Initial(state);

        public readonly void Block(int block) => owner.Carry(state, block, this.Checks);

        public readonly bool Edge(int block, int edge, Span<ulong> into) => false;

        public readonly bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming) => owner.JoinSlots(target, incoming);
    }
}
