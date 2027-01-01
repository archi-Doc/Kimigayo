// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's check sets (A3 5, E5 and E13 (1), (5); SPEC 15.6.3; PLAN G3008): what an access at a location meets: the Loans in the slots of E and of the
// parts live after it (MirBorrows.Liveness), but one that it replaces, and those of the values that it takes. One gather for each location makes every
// access's set, in passes: the live parts (Based); what the location puts into a slot of a part live after it, or into E (Stored); a borrow's own value
// and the parents that it goes through (Parented); an observing destruction's value (Observed); what an activated reservation's holder refers to
// (Seeded); each operand's value in operand order, so a Loan keeps the first operand that has it (Valued); the part that each operand uses in reverse,
// so it keeps the last (Rooted). Last the drop tier (DECISIONS R4-M153): from each part live after the location only by a Drop past the destruction
// walk's bound, Based and Stored again. A destruction, of a part live after the location or at it, takes what its `drop`s are given alone.
// Input: the state before the location, the location's entries (MirBorrows.Carrying), each web's readings (MirBorrows.Readings), the live parts, what
// each stands for (MirBorrows.Parts).
// Invariants: a holder's Type names the positions of what it borrows, so its own readings have those Loans: no pass follows a Loan to the local that
// it lends. A pass reads each reading once, and one set of Loans in at most two slots, which is all that an activation asks to tell apart.
// Must not: read a Type for what a value carries, or decide a conflict (MirBorrows.Checks); the elements found become candidates
// (MirBorrows.Candidates).
internal sealed partial class MirBorrows
{
    private const byte Based = 1;
    private const byte Stored = 2;
    private const byte Parented = 4;
    private const byte Observed = 8;
    private const byte Seeded = 16;
    private const byte Valued = 32;
    private const byte Rooted = 64;
    private const byte DropTier = 128; // A Based or Stored pass of the drop tier.
    private const int None = int.MinValue; // No via, operand or candidate.
    private const int Taken = -2; // A witness: the access's own location, whose operation uses the value that carries the Loan.
    private const int Outside = -3; // A via: E, the storage that the caller sees; any other via is the path of a live part.

    // An access's check set (A3 E13 (1)): operand i's (from 0) its earlier and own operands' values and its later operands' roots; a
    // destination write's, a store's and an access that takes no value transit (TakesStores); a borrow's its parents (TakesParents); an
    // observing destruction's its value (TakesValue); an activation's in a slot (Activation) the operands' values and what its holder refers to,
    // the reservation's own slot left out.
    private const int TakesStores = -1;
    private const int TakesParents = -2;
    private const int TakesValue = -3;
    private const int Activating = -4;

    private readonly List<MirOperand> operating = []; // The location's operands, in operand order.
    private int[] reached = []; // By reading: the check that read it.
    private byte[] readFlags = []; // By reading: the passes that read it at the check.
    private int[] readValue = []; // By reading: the first operand whose value read it.
    private int[] readRoot = []; // By reading: the last operand whose root read it.
    private int[] heard = []; // By reading: the last Based pass that a live holder brought it to.
    private (int Instance, int Count)[] scannedBy = []; // By set, twice for shared: the pass that read it last, and in how many slots.
    private int hearing; // The Based pass whose holders the Stored pass asks.
    private int instance; // The gather's passes, never reset.
    private int stamp;
    private byte pass;
    private int passIndex; // A Valued or Rooted pass's operand.
    private int dropVia; // A drop-tier pass's path, the via of what it finds.

    // The check set of an activation in a slot.
    private static int Activation(int slot) => Activating - slot;

    // Restarts the checks' stamps for the view, so that a view's cost is its own.
    private void Restamp()
    {
        this.stamp = 0;
        var keys = this.body.Locals.Length + this.body.Statics.Length;
        var reads = 2 * this.slotCount;
        MirDataflow.Grow(ref this.reached, reads);
        MirDataflow.Grow(ref this.readFlags, reads);
        MirDataflow.Grow(ref this.readValue, reads);
        MirDataflow.Grow(ref this.readRoot, reads);
        MirDataflow.Grow(ref this.heard, reads);
        MirDataflow.Grow(ref this.loanMarks, 4 * this.loanCount);
        MirDataflow.Grow(ref this.candidateAt, 4 * this.loanCount);
        MirDataflow.Grow(ref this.rootMarks, keys);
        MirDataflow.Grow(ref this.rootFirst, keys);
        MirDataflow.Grow(ref this.rootLast, keys);
        MirDataflow.Grow(ref this.markSeen, this.loanBase);
        MirDataflow.Grow(ref this.markVia, this.loanBase);
        MirDataflow.Grow(ref this.markKept, this.loanBase);
        this.reached.AsSpan(0, reads).Clear();
        this.heard.AsSpan(0, reads).Clear();
        this.loanMarks.AsSpan(0, 4 * this.loanCount).Clear();
        this.rootMarks.AsSpan(0, keys).Clear();
        this.markSeen.AsSpan(0, this.loanBase).Clear();
        this.markKept.AsSpan(0, this.loanBase).Clear();
        this.Work += (2 * reads) + (4 * this.loanCount) + keys + (2 * this.loanBase);
        if (this.lanes > 1)
        {
            MirDataflow.Grow(ref this.markDropped, this.loanBase);
            this.markDropped.AsSpan(0, this.loanBase).Clear();
            this.Work += this.loanBase;
        }
    }

    // The gather of a location's check sets; `storing`: the path that the location replaces, -1 for none.
    private void Gather(ulong[] state, MirLocation at, int storing)
    {
        this.stamp++;
        this.candidateCount = 0;
        this.BasePass(state, storing);
        this.StoredPass(Stored);
        this.TakenValues(state, at);
        for (int group = this.lanes > 1 ? this.NextLive(0) : -1, next = 0; group >= 0; group = this.NextLive(group + 1))
        {
            for (var bits = this.Here(group, 1) & this.unsure[group]; bits != 0; bits &= bits - 1)
            {
                var path = (group << 6) + BitOperations.TrailingZeroCount(bits);
                if (path >= next)
                {
                    this.dropVia = path;
                    this.Pass(Based | DropTier);
                    this.hearing = this.instance;
                    next = this.Live(state, path, storing, drops: true);
                    this.StoredPass(Stored | DropTier);
                }
            }
        }
    }

    // The Based pass: E and the live parts; also Entry(B)'s gather (MirBorrows.Defaults), where nothing is stored.
    private void BasePass(ulong[] state, int storing)
    {
        this.Pass(Based);
        this.hearing = this.instance;
        this.heard[Reading(Escaped, shared: false)] = this.instance;
        this.Read(state, Reading(Escaped, shared: false), Outside);
        this.Work++;
        for (int group = this.NextLive(0), next = 0; group >= 0; group = this.NextLive(group + 1))
        {
            var used = this.Here(group, 0);
            for (var bits = used | (this.lanes > 1 ? this.Here(group, 1) : 0); bits != 0; bits &= bits - 1)
            {
                var path = (group << 6) + BitOperations.TrailingZeroCount(bits);
                next = path < next ? next : this.Live(state, path, storing, drops: (used & (1UL << path)) == 0);
            }
        }
    }

    // A live path: what stands at the positions that its own bit stands for, or, of one that the location replaces, what the location puts there; `drops`:
    // of one that Drops alone use, what their `drop`s are given, or in the drop tier may be. Gives the next path that is still to be read: a whole part has what those below it have.
    private int Live(ulong[] state, int path, int storing, bool drops)
    {
        var at = moves.Paths[path];
        var replaced = storing >= 0 && path >= storing && path < moves.Paths[storing].End;
        var (web, via) = replaced ? (this.WebAfter(at.Local), -1) : (this.current[at.Local], path);
        var whole = !drops && (this.parts[path].Whole ??= this.IsWhole(path, drops));
        if (at.Parent < 0 && (whole || at.End == path + 1))
        {
            foreach (var reading in this.ReadingsOf(web))
            {
                this.Hear(state, reading, via, drops);
            }
        }
        else
        {
            var positions = this.Shown(path, drops);
            this.Work += positions.Length + 1;
            foreach (var shown in positions)
            {
                foreach (var slot in this.SlotsOf(this.SpotOf(web, shown >> 1)))
                {
                    this.Hear(state, Reading(slot, (shown & 1) != 0), via, drops);
                }
            }
        }

        return whole ? at.End : path + 1;
    }

    // A reading of a live path, for the Stored pass too; not read where the location replaces what stands there (`via` -1); none that no `drop` is given (`drops`),
    // which past the walks' bound nobody knows.
    private void Hear(ulong[] state, int reading, int via, bool drops)
    {
        if (drops && (this.pass & DropTier) == 0 && !this.dropSlots[reading >> 1])
        {
            return;
        }

        this.heard[reading] = this.instance;
        if (via >= 0)
        {
            this.Read(state, reading, via);
        }
    }

    // A Stored pass (plain or of the drop tier): what the location puts into the slots that the Based pass before it met. A Loan that the location
    // issues is none of it: a borrow is not checked against itself.
    private void StoredPass(byte pass)
    {
        this.Pass(pass);
        for (var e = 0; e < this.entryCount; e++)
        {
            var (slot, value, _) = this.entries[e];
            for (var shared = 0; shared < 2; shared++)
            {
                if (this.heard[(2 * slot) + shared] == this.hearing)
                {
                    this.Scan(value, -1, -1, shared != 0);
                }
            }
        }

        this.Work += this.entryCount;
    }

    // The passes of what the location's accesses and activations take (A3 E13 (1)).
    private void TakenValues(ulong[] state, MirLocation at)
    {
        var operands = false;
        for (var a = 0; a < this.accessCount; a++)
        {
            var access = this.accesses[a];
            operands |= access.Taking >= 0;
            if (access.Taking == TakesValue && this.deliveries[this.planLocation] is { Deep: false } drop)
            {
                this.Pass(Observed);
                foreach (var spot in CollectionsMarshal.AsSpan(this.placeSpots)[drop.Spots..drop.End])
                {
                    foreach (var slot in this.SlotsOf(spot))
                    {
                        this.Read(state, Reading(slot, shared: false), this.PathOf(access.Place.Root));
                    }
                }
            }
            else if (access.Taking is TakesParents or TakesValue)
            {
                this.Pass(access.Taking == TakesParents ? Parented : Observed);
                if (access.Taking == TakesParents)
                {
                    this.Parents(state, access.Place, access.Reborrow);
                }

                this.Value(state, access.Place);
            }
        }

        this.Pass(Seeded);
        foreach (var (local, _, _) in this.reserving)
        {
            foreach (var reading in this.ReadingsOf(this.current[local]))
            {
                if (reading >> 1 != this.FirstSlot(local))
                {
                    this.Read(state, reading, this.PathOf(local));
                }
            }
        }

        if (!operands && this.reserving.Count == 0)
        {
            return;
        }

        this.Operating(at);
        var kept = this.KeptOperands(at);
        for (var j = 0; j < this.operating.Count; j++)
        {
            this.Pass(Valued, j < kept ? j : j + 1); // A value the operation consumes meets the later operands' accesses, not its own.
            if (this.operating[j] is { Kind: not MirOperandKind.Const } operand)
            {
                this.Value(state, operand.Place);
            }
        }

        for (var j = this.operating.Count - 1; operands && j >= 0; j--)
        {
            this.Pass(Rooted, j);
            if (this.operating[j] is { Kind: not MirOperandKind.Const } operand)
            {
                this.Value(state, this.Inline(operand.Place));
            }
        }
    }

    // The leading operands of a location (Operating's order) whose values its operation keeps, so each is used after its own access (A3
    // E13 (1a); SPEC 15.6): an rvalue's value operands (ValueOperands, val's one rule), every operand of a Call (its inputs, which its
    // contract retains and its body uses); none of a SwitchInt's or of an rvalue that keeps none (a comparison, arithmetic, Len), whose
    // operation uses its operands at its point and gives a value that carries none of them, as a Borrow is not checked against the Loan
    // it forms.
    private int KeptOperands(MirLocation at)
    {
        ref readonly var data = ref this.body.Blocks[at.Block];
        if (at.Index < data.Count)
        {
            var assigned = this.body.Statements[data.Start + at.Index].Rvalue;
            return this.ValueOperands(assigned.Kind == MirRvalueKind.Adapt ? cases.Adapt(assigned, out _) : assigned);
        }

        return data.Terminator.Kind == MirTerminatorKind.Call ? int.MaxValue : 0;
    }

    // A location's operands in operand order (MirUses's): an rvalue's, but a Reborrowing PairAcquire's, which is its Use's borrow; an
    // Opaque site's kept uses' values, its activation's inputs as a Call's operands are (DECISIONS Z17c); a SwitchInt's operand; a Call's
    // Value callee, then its arguments.
    private void Operating(MirLocation at)
    {
        this.operating.Clear();
        ref readonly var data = ref this.body.Blocks[at.Block];
        if (at.Index < data.Count)
        {
            ref readonly var statement = ref this.body.Statements[data.Start + at.Index];
            if (statement.Kind == MirStatementKind.Assign && this.Reborrowing(statement) == MirRefKind.Raw)
            {
                var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
                this.operating.AddRange(this.body.Operands.Slice(rvalue.Start, rvalue.Count));
            }

            foreach (var use in this.KeptUses(statement))
            {
                if (use is { Projection: 0, Root: >= 0 })
                {
                    this.operating.Add(MirOperand.Copy(use));
                }
            }

            return;
        }

        var terminator = data.Terminator;
        if (terminator.Kind == MirTerminatorKind.SwitchInt || terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value })
        {
            this.operating.Add(terminator.Operand);
        }

        if (terminator.Kind == MirTerminatorKind.Call)
        {
            this.operating.AddRange(this.body.Operands.Slice(terminator.Start, terminator.Count));
        }
    }

    // A value read at a Place: its positions, by the root's. A static's is E's, which the Based pass has read.
    private void Value(ulong[] state, MirPlace place)
    {
        if (place.Root < 0 || !this.holding[place.Root])
        {
            return;
        }

        if (place.Projection == 0)
        {
            foreach (var reading in this.ReadingsOf(this.current[place.Root]))
            {
                this.Read(state, reading, this.PathOf(place.Root));
            }

            return;
        }

        var positions = types.Positions(cases.KnownTypeOf(place));
        var map = positions.IsEmpty ? -1 : this.Map(place);
        for (var p = 0; p < positions.Length; p++)
        {
            foreach (var root in this.Roots(map, p))
            {
                this.ReadAt(state, place.Root, root, positions[p].Shared);
            }
        }
    }

    // What a borrow of a Place goes through: the own position of each layer (Layers).
    private void Parents(ulong[] state, MirPlace place, bool reborrow)
    {
        if (place.Root < 0 || !this.holding[place.Root])
        {
            return;
        }

        this.Layers(place, reborrow);
        foreach (var layer in this.layers)
        {
            foreach (var root in this.Roots(this.Map(layer), 0))
            {
                this.ReadAt(state, place.Root, root, types.Positions(cases.KnownTypeOf(layer))[0].Shared);
            }
        }
    }

    // One position of a local, `shared` as the part that is read has it; a holder with one slot for all its positions is read as a whole.
    private void ReadAt(ulong[] state, int local, int position, bool shared)
    {
        var web = this.current[local];
        if (!this.apart[local])
        {
            foreach (var reading in this.ReadingsOf(web))
            {
                this.Read(state, reading, this.PathOf(local));
            }

            return;
        }

        var at = types.Positions(cases.KnownType(this.body.Locals[local].Type))[position];
        var spot = this.spotFirst[web] + position;
        if (at.Held && this.spots[spot].Kind != SpotKind.None)
        {
            foreach (var slot in this.SlotsOf(spot))
            {
                this.Read(state, Reading(slot, shared), this.PathOf(local));
            }
        }
    }

    // Starts a pass.
    private void Pass(byte pass, int index = 0) => (this.pass, this.passIndex, this.instance) = (pass, index, this.instance + 1);

    // A slot's Loans, where the pass reads the reading first (a Based read stands for every pass, a Valued one for the later operands and a
    // Rooted one for the earlier).
    private void Read(ulong[] state, int reading, int via)
    {
        if (this.reached[reading] != this.stamp)
        {
            (this.reached[reading], this.readFlags[reading], this.readValue[reading], this.readRoot[reading]) = (this.stamp, 0, int.MaxValue, -1);
        }

        var first = (this.readFlags[reading] & Based) == 0 && this.pass switch
        {
            Valued => this.readValue[reading] > this.passIndex,
            Rooted => this.readRoot[reading] < this.passIndex,
            _ => (this.readFlags[reading] & this.pass) == 0,
        };
        if (first)
        {
            this.readFlags[reading] |= this.pass is Valued or Rooted ? (byte)0 : this.pass;
            this.readValue[reading] = this.pass == Valued ? this.passIndex : this.readValue[reading];
            this.readRoot[reading] = this.pass == Rooted ? this.passIndex : this.readRoot[reading];
            this.Scan(Placed(state[reading >> 1]), reading >> 1, via, (reading & 1) != 0);
        }
    }
}
