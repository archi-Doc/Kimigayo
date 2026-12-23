// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's Loans of the view (A3 4's issued, E3, E13 (4)): one per non-raw Ref and Reborrowing PairAcquire past no shared borrow Deref, by
// location, each with its Place's steps, those up to its receiver an access is compared with (ReceiverSteps: before an Array element,
// the Array its index call borrows, SPEC 4.7.1) and whether it is a raw Place borrow's (Anchored: its Place passes a raw Deref, so its
// fresh anchor's, which no access reaches, R4-M156), in group order (MirBorrows.Groups); whether the view has an input of a Loan-stratum
// producer (D5, R4-M98): a Loan, a guard candidate, whose guard-local Origin a check follows without a Loan (E7), a Drop of a mutable
// static (R3) or a write rooted at a default template's PreparedInput (R26-access); for the effect rule (R4-M92) the view's effect roots,
// the mutable statics its Loans are on, each static's A4 Field number, whether the view drops a mutable static and, by block, the
// statics its Direct Loans borrow (MirBorrows.Passes' entries); and by local, whether a direct Loan or receiver entry names it (a flow
// holder), whether it is an exposed holder (Exposed) and its
// stores, the one record of them (Refer), which gives its reference the Places it refers to (Referring: wherever it is read, Referred),
// and the Place a Ref lent into it (LentInto).
internal sealed partial class MirBorrows
{
    private readonly List<int> effectRoots = []; // The root keys of the mutable statics the view's Loans are on, each once.
    private bool[] borrowed = []; // By root key (Key): whether a Loan's Place has that root.
    private int[] referFirst = []; // By local: its last whole store in referStores, -1 for none (Referred).
    private int[] referStores = []; // The whole stores, two entries each: the location, and its local's store before it.
    private int referCount; // The whole stores.
    private Loan[] loans = [];
    private MirStep[] loanSteps = []; // The Loans' Places, each a run.
    private int[] loanAt = []; // By location (Location): the Loan its Ref or Reborrowing PairAcquire issues, or -1.
    private bool[] reserves = []; // By slot: whether a two-phase Loan is issued into it.
    private int loanCount;
    private int loanStepCount;
    private bool producing; // Whether the view has an input of a Loan-stratum producer, which each producer's scan below sets (D5).
    private bool dropsStatic; // Whether the view has a Drop of a mutable static (R3).
    private int[] fields = []; // By static: A4's number of its Field (MirEffects.Field), -1 for none.

    // The Reborrow a statement's PairAcquire makes under the view (A3 E13 (4)): the borrow its Use's marker names (Uniq, or TwoPhaseUniq for
    // an invocation's input), or Raw where it Copies or the statement is none.
    private MirRefKind Reborrowing(in MirStatement statement)
        => statement is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Use, Op: not 0 } use } && cases.Reborrows(this.body.Operands[use.Start])
            ? (MirRefKind)use.Op : MirRefKind.Raw;

    // The Place the last non-raw Ref into a local's whole Place lent into it, or the local itself: a Call's input temp's target and its
    // destroying reservations' Type read it flow-insensitively (G136, R5-M72: the builder writes such a temp once, MirValidator's Lent).
    // It reads the store record: the Place of the last Ref, whatever the other stores, for a temp written once.
    private MirPlace LentInto(int local)
    {
        for (var store = this.referFirst[local]; store >= 0; store = this.referStores[(2 * store) + 1])
        {
            var location = this.referStores[2 * store];
            if (location < this.body.Statements.Length && this.body.Statements[location].Rvalue is var assigned &&
                (assigned.Kind == MirRvalueKind.Adapt ? cases.Adapt(assigned, out _) : assigned) is { Kind: MirRvalueKind.Ref } rvalue &&
                (MirRefKind)rvalue.Op != MirRefKind.Raw)
            {
                return rvalue.Place;
            }
        }

        return new(local);
    }

    // The Loans of the view (A3 4's issued, E3): a non-raw Ref of a Place that passes no shared borrow Deref and a PairAcquire the view makes a
    // Reborrow, of its Place's referent in its marker's mode (A3 E13 (4)), by location; each named by its whole Place, then ordered by group.
    private void Loans()
    {
        var locals = this.body.Locals.Length;
        var locations = this.body.Statements.Length + this.body.Blocks.Length;
        var keys = locals + this.body.Statics.Length;
        MirDataflow.Grow(ref this.loanAt, locations);
        MirDataflow.Grow(ref this.borrowed, keys);
        MirDataflow.Grow(ref this.referFirst, locals);
        MirDataflow.Grow(ref this.apart, locals);
        MirDataflow.Grow(ref this.giverFirst, locals);
        Array.Fill(this.loanAt, -1, 0, locations);
        Array.Clear(this.borrowed, 0, keys);
        Array.Fill(this.referFirst, -1, 0, locals);
        Array.Clear(this.apart, 0, locals);
        Array.Fill(this.giverFirst, -1, 0, locals);
        MirDataflow.Grow(ref this.fields, this.body.Statics.Length);
        MirDataflow.Grow(ref this.passBit, this.body.Statics.Length);
        MirDataflow.Grow(ref this.passStarts, this.body.Blocks.Length + 1);
        for (var i = 0; i < this.body.Statics.Length; i++)
        {
            (this.fields[i], this.passBit[i]) = (effects.Field(this.body.Statics[i].Symbol), -1);
        }

        this.producing = false;
        this.effectRoots.Clear();
        this.divided.Clear();
        this.givers.Clear();
        for (var i = 0; i < locals; i++)
        {
            this.producing |= this.MarkerOf(i) != Marker.None; // A role-table marker: γ_H (E7) or a marked input's (MirBorrows.Inputs).
        }

        (this.loanCount, this.loanStepCount, this.referCount, this.dropsStatic) = (0, 0, 0, false);
        (this.passCount, this.passBitCount) = (0, 0);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            ref readonly var data = ref this.body.Blocks[block];
            this.passStarts[block] = this.passBitCount;
            for (var i = 0; i < data.Count; i++)
            {
                ref readonly var statement = ref this.body.Statements[data.Start + i];
                if (statement.Kind != MirStatementKind.Assign)
                {
                    continue;
                }

                this.producing |= MirSteps.Prepared(this.body, statement.Place.Root);
                var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
                if (rvalue.Kind == MirRvalueKind.Ref && (MirRefKind)rvalue.Op != MirRefKind.Raw)
                {
                    this.loanAt[data.Start + i] = this.Issue(rvalue.Place, reborrow: false, (MirRefKind)rvalue.Op, statement.Place.Root, data.Start + i);
                }
                else if (this.Reborrowing(statement) is var kind and not MirRefKind.Raw)
                {
                    this.loanAt[data.Start + i] = this.Issue(this.body.Operands[rvalue.Start].Place, reborrow: true, kind, statement.Place.Root, data.Start + i);
                }

                this.Refer(statement.Place, data.Start + i);
                this.Ask(statement.Place, statement.Place.Root);
                this.Ask(this.body.Operands.Slice(rvalue.Start, rvalue.Count), statement.Place.Root);
                if (MirDescriptors.Of(rvalue.Kind).HasPlace)
                {
                    this.Ask(rvalue.Place, statement.Place.Root);
                }
            }

            var terminator = data.Terminator;
            if (terminator.Kind == MirTerminatorKind.Call)
            {
                this.Refer(terminator.Place, this.Location(block, data.Count));
                this.Ask(terminator.Place, terminator.Place.Root);
                this.Ask(this.body.Operands.Slice(terminator.Start, terminator.Count), -1);
                this.Ask(terminator.Callee.Kind == MirCalleeKind.Value ? [terminator.Operand] : [], -1);
            }

            this.dropsStatic |= this.DroppedStatic(terminator) >= 0;
            this.producing |= terminator.Kind == MirTerminatorKind.Call && MirSteps.Prepared(this.body, terminator.Place.Root);
        }

        this.passStarts[this.body.Blocks.Length] = this.passBitCount;
        this.producing |= this.loanCount > 0 || this.dropsStatic;

        this.Order(moves.Paths.Length + this.body.Statics.Length);
        this.Renumber(this.loanAt.AsSpan(0, locations));
        this.Work += locations;
    }

    // One more store into a local's whole Place, by its location (LentInto): its stores are one list from the last on.
    private void Refer(MirPlace place, int location)
    {
        if (place is { Root: >= 0 and var local, Projection: 0 })
        {
            MirDataflow.Grow(ref this.referStores, 2 * (this.referCount + 1));
            (this.referStores[2 * this.referCount], this.referStores[(2 * this.referCount) + 1]) = (location, this.referFirst[local]);
            this.referFirst[local] = this.referCount++;
        }
    }

    // A Loan of a Place issued into a local (-1: none) at a location, or -1 past a shared borrow Deref (E3); compared on its steps up to
    // its receiver, before its first ArrayElement step, else on all of them (Loan.ReceiverSteps).
    private int Issue(MirPlace place, bool reborrow, MirRefKind mode, int into, int location)
    {
        var count = this.placeSteps.Walk(place, reborrow, ref this.walk);
        var (direct, anchored, receiver) = (true, false, count);
        for (var i = 0; i < count; i++)
        {
            if (this.walk[i].Class == MirStepClass.Shared)
            {
                return -1;
            }

            direct &= this.walk[i].Class is not (MirStepClass.Uniq or MirStepClass.Raw);
            anchored |= this.walk[i].Class == MirStepClass.Raw;
            receiver = this.walk[i].Class == MirStepClass.ArrayElement ? Math.Min(receiver, i) : receiver;
        }

        var key = this.Key(place.Root);
        var root = direct ? place.Root : -1;
        if (place.IsStatic && !this.borrowed[key] && this.body.Statics[~place.Root].Mutable)
        {
            this.effectRoots.Add(key);
        }

        this.borrowed[key] = true;
        if (place.IsStatic && direct)
        {
            this.PassBit(~place.Root); // A Borrow of the static's storage, a part of it or the payload it owns (MirBorrows.Passes).
        }

        var loan = new Loan
        {
            Root = key,
            Place = place,
            Group = place.IsStatic ? moves.Paths.Length + ~place.Root : moves.Find(place, out _),
            Mode = mode,
            Holder = into,
            Named = root,
            Anchored = anchored,
            ReceiverSteps = receiver,
            Location = location,
        };
        return this.Record(this.loanCount++, loan, count);
    }

    // A two-phase Loan's reservation holder as the slot where it is issued; such a slot is a reservation's (reserves).
    private void Reservations()
    {
        MirDataflow.Grow(ref this.reserves, this.slotCount);
        Array.Clear(this.reserves, 0, this.slotCount);
        foreach (ref var loan in this.loans.AsSpan(0, this.loanCount))
        {
            var (first, count) = this.spotFlowsAt[loan.Location];
            loan.Holder = -1;
            for (var f = first; f < first + count && loan.Mode == MirRefKind.TwoPhaseUniq; f++)
            {
                if (this.spotFlows[f].From == IssuedHere)
                {
                    loan.Holder = this.SlotsOf(this.spotFlows[f].To)[0];
                    this.reserves[loan.Holder] = true;
                }
            }
        }

        this.Work += this.loanCount + this.slotCount;
    }

    // Records a Loan at its index, with the step walk's first `count` steps as its Place's.
    private int Record(int index, in Loan loan, int count)
    {
        MirDataflow.Grow(ref this.loans, index + 1);
        MirDataflow.Grow(ref this.loanSteps, this.loanStepCount + count);
        this.walk.AsSpan(0, count).CopyTo(this.loanSteps.AsSpan(this.loanStepCount));
        this.loans[index] = loan with { Start = this.loanStepCount, Count = count };
        this.loanStepCount += count;
        return index;
    }

    /// <summary>A Loan (A3 3).</summary>
    private struct Loan
    {
        /// <summary>Gets or sets its Place's root key.</summary>
        internal int Root { get; set; }

        /// <summary>Gets or sets its Place, whose case Type names the storage it lends (a call's Reached entry, MirBorrows.Calls).</summary>
        internal MirPlace Place { get; set; }

        /// <summary>Gets or sets its Place's group: the Move Path of its longest inline prefix (MirMoveData), or for a static's Place the
        /// number of paths and the static's index.</summary>
        internal int Group { get; set; }

        /// <summary>Gets or sets the first of its Place's steps.</summary>
        internal int Start { get; set; }

        /// <summary>Gets or sets the number of its Place's steps.</summary>
        internal int Count { get; set; }

        /// <summary>Gets or sets the number of its Place's steps up to its receiver, which an access is compared with (the conflicts
        /// relation, MirBorrows.Checks' Hits and its trie form Through): those before its first ArrayElement step, the Array whose
        /// element's index call borrows it whole, so the Loan is met as that call's receiver Loan (SPEC 4.7.1, 15.6.3), else Count, also
        /// a receiver entry's.</summary>
        internal int ReceiverSteps { get; set; }

        /// <summary>Gets or sets its mode.</summary>
        internal MirRefKind Mode { get; set; }

        /// <summary>Gets or sets the local that it is issued into, a two-phase Loan's then the slot there (Reservations); -1 for none.</summary>
        internal int Holder { get; set; }

        /// <summary>Gets or sets the local whose own storage it lends, its Place passing no borrow or raw Deref; below 0 for none.</summary>
        internal int Named { get; set; }

        /// <summary>Gets or sets a value indicating whether it is a raw Place borrow's: its Place passes a raw Deref, so it is its fresh
        /// anchor's, which no access reaches (SPEC 5.2.2, 15.6.2; DECISIONS R4-M156).</summary>
        internal bool Anchored { get; set; }

        /// <summary>Gets or sets a value indicating whether it is a destroying reservation: its call destroys its target in place.</summary>
        internal bool Destroying { get; set; }

        /// <summary>Gets or sets its issuing statement's or terminator's location (Location's index), whose subject is its anchor and whose
        /// scope its issue's (D14).</summary>
        internal int Location { get; set; }
    }
}
