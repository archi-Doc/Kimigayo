// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's view loop (A3 5, Carrying, with E8): Run checks a body under the selected view: its Loans, addresses, its holders' slots (Holders), endings,
// touches, the copies' entries and the passed fact (MirBorrows.Passes), then holder liveness backward and carrying forward over the dataflow's
// chains, each holder's set joined by node union, then the checks replay and R26-access's pass (MirBorrows.Defaults). A block's locations are
// carried in order, each planned on the state before it (MirBorrows.Flow), checked in the replay, then committed; at a destruction in place
// the Loans it ends are then removed from every holder (`step`: σ_out \ ended, so a call's transfer still reads its destroyed target), and
// before a Call that moves pending slots their inspection Loans (R-a, MirBorrows.Endings); in the replay, a copy's Entry(B) is gathered
// before its entry's plan.
// E8's held-slot index: End walks only the slots that may hold an element an ending removes (Endable and above), so
// an ending costs the held slots, not every holder; any other slot's sets lie Apart from every ended set, so its Remove is the identity
// and the states are those of a walk over every holder. Invariants: every slot holding an element at or above Endable is in the index
// (Commit, the only writer that adds elements, adds its slot: Hold); a flow slot stays from its first such Commit to the end of the Run,
// the solve and the replay, since a Chain or Join refills it without a Commit; a chain-local slot leaves only when End finds it holding
// none; the only reset is Initial.
internal sealed partial class MirBorrows
{
    private int chainHead = -1; // The checks replay's chain: its head and first block.
    private int chainFirst;
    private bool replaying; // Whether Carry runs the checks replay.
    private int[] held = []; // The held-slot index's slots, heldCount of them (Hold, End).
    private bool[] inHeld = []; // By slot: whether it is in the index.
    private int heldCount;

    /// <summary>Checks a body under the selected view; view 0 of a body no view decides checks it for every view.</summary>
    /// <param name="program">The program, whose drop table it reads and whose problems it adds to.</param>
    /// <param name="body">The body.</param>
    /// <param name="view">The selected view.</param>
    internal void Run(MirProgram program, MirBody body, long view)
    {
        if (view > 0 && !moves.ViewDependent)
        {
            return;
        }

        var all = MirCases.Every(body);
        (this.program, this.body, this.view, this.views) = (program, body, view, moves.ViewDependent ? 1UL << (int)view : all);
        this.mixedKnown = false;
        this.sets.Clear();
        (this.loanBase, this.writableSet) = (Markers + body.Locals.Length, this.sets.Add(0, Writable));
        (this.escapedSet, this.readEscapedSet) = (this.sets.Add(this.writableSet, Escaped), this.sets.Add(0, Escaped));
        this.unformedSet = this.sets.Add(0, Unformed);
        this.offgridSet = this.sets.Add(0, Offgrid);
        this.maybeSet = this.sets.Add(this.sets.Rest(this.escapedSet), Maybe);
        this.builtSet = this.sets.Add(0, Built);
        this.Loans();
        this.Droppings();
        this.Addresses();
        this.Receivers();
        this.BeginStoring();
        this.producing |= this.owning; // The storing rule reads an own part formed without a Loan (MirBorrows.Storing; PLAN G581).
        if (!this.producing)
        {
            // No input of a Loan-stratum producer, no problem (A3 6.1, D5; E7's γ, R3, a slot write, an own-step entry an access may
            // depart and the storing rule's own part formed without a Loan need no Loan, R4-M141).
            return;
        }

        this.Caused(); // Rule W's elements (MirBorrows.Causes), before any set holds a Loan.
        this.Holders();
        this.Escapes();
        this.Endings();
        this.Touches();
        this.Entries();
        if (!this.Passes(all))
        {
            return; // The passed fact's arena over the byte limit (MirBorrows.Passes, R4-M15a).
        }

        var words = (this.holderCount + 63) >> 6;
        var state = flow.Prepare((this.flowCount + 63) >> 6, this.flowCount, Math.Max(words, this.holderCount), out var arena);
        if (state is null)
        {
            MirDataflow.StorageLimit(program.Problems, body, all, MirStorageTable.Loans, arena); // R4-M15a.
            return;
        }

        MirDataflow.Grow(ref this.eStores, body.Statements.Length + body.Blocks.Length);
        MirDataflow.Grow(ref this.held, this.holderCount);
        MirDataflow.Grow(ref this.inHeld, this.holderCount);
        var liveness = new Liveness(this, state);
        flow.Backward(ref liveness);
        liveness.Recording = true;
        flow.ReplayBackward(ref liveness);
        var carrying = new Carrying(this, state);
        flow.Forward(ref carrying);
        (carrying.Checks, this.chainHead) = (true, -1);
        this.Restamp();
        flow.Replay(ref carrying);
        this.DefaultAccesses();
        this.Bytes += this.sets.Bytes;
        this.Work += this.sets.Bytes + this.sets.Scanned;
    }

    // σ at the entry: a Loan-capable argument, and what storage the body does not own holds, refer to such storage (Φ_E; SPEC 15.6), so
    // every value read through E carries Φ_E (R4-M120, B1). E's content is writable (Φ_W), and an argument is where its Type reaches past
    // its own storage through no shared layer, the holding walk's Writable (SPEC 15.6.4 item 1, 5.2.1 condition 3; R4-M170).
    private void Initial(ulong[] state)
    {
        state.AsSpan(0, this.holderCount).Clear();
        this.inHeld.AsSpan(0, this.holderCount).Clear();
        this.heldCount = 0;
        state[Escaped] = State(this.escapedSet, 0);
        for (var i = 1; i < this.body.Locals.Length && this.body.Locals[i].Kind == MirLocalKind.Arg; i++)
        {
            if (this.slots[i] >= 0)
            {
                var writable = this.ReachesWritable(cases.KnownType(this.body.Locals[i].Type));
                state[this.slots[i]] = State(writable ? this.escapedSet : this.readEscapedSet, 0);
            }
        }
    }

    // A block's locations: in the checks replay, the live holders after each, its plan on the state before it and its checks first; the
    // terminator's inspection Loans end before its plan (R-a).
    private void Carry(ulong[] state, int block, bool checks)
    {
        this.replaying = checks;
        if (checks && flow.Head(block) != this.chainHead)
        {
            (this.chainHead, this.chainFirst) = (flow.Head(block), block);
            this.Enter(this.chainHead);
            if (this.contract is not null)
            {
                this.EnterStoring();
            }
        }

        var count = this.body.Blocks[block].Count;
        for (var i = 0; i <= count; i++)
        {
            var location = this.Location(block, i);
            var site = this.OpenAt(location);
            this.Work++;
            if (checks && this.copying && this.entering[location])
            {
                this.Entering(state, location);
            }

            if (i == count)
            {
                this.End(state, this.inspected[block]);
            }

            this.Plan(state, block, i);
            if (checks)
            {
                this.Advance(location);
                this.Check(state, block, i, location);
            }

            this.Commit(state);
            this.End(state, this.ended[location]);
            types.CloseSite(site);
        }
    }

    // Ended Loans removed from every holder (E8, R-a), with their indirect markers (rule W): from the held slots, a chain-local one left
    // holding no element an ending removes leaving the index.
    private void End(ulong[] state, int ended)
    {
        if (ended == 0)
        {
            return;
        }

        ended = this.Indirect(ended);
        var kept = 0;
        for (var i = 0; i < this.heldCount; i++)
        {
            var s = this.held[i];
            state[s] = State(this.sets.Remove(Placed(state[s]), ended), this.sets.Remove(Shared(state[s]), ended));
            this.inHeld[s] = s < this.flowCount || this.Ends(state[s]);
            this.held[kept] = s;
            kept += this.inHeld[s] ? 1 : 0;
        }

        this.Work += this.heldCount;
        this.heldCount = kept;
    }

    // A slot a Commit gave an element an ending removes joins the held-slot index.
    private void Hold(ulong[] state, int slot)
    {
        if (!this.inHeld[slot] && this.Ends(state[slot]))
        {
            this.inHeld[slot] = true;
            this.held[this.heldCount++] = slot;
        }
    }

    // The node-union join (R4-M34).
    private bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming)
    {
        var grew = false;
        for (var s = 0; s < target.Length; s++)
        {
            var union = State(this.sets.Union(Placed(target[s]), Placed(incoming[s])), this.sets.Union(Shared(target[s]), Shared(incoming[s])));
            grew |= union != target[s];
            target[s] = union;
        }

        this.Work += target.Length;
        return grew;
    }

    // The forward problem over holder slots: E and the flow holders stored at heads, each slot a set.
    private struct Carrying(MirBorrows owner, ulong[] state) : IMirFlow
    {
        internal bool Checks { get; set; }

        public readonly void Entry() => owner.Initial(state);

        public readonly void Block(int block) => owner.Carry(state, block, this.Checks);

        public readonly bool Edge(int block, int edge, Span<ulong> into) => false;

        public readonly bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming) => owner.Join(target, incoming);
    }
}
