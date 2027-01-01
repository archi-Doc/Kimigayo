// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's conflicts relation (A3 5's hits and conflicts, with E1, E3, E11, R4-M68 and R4-M92): what an access does (AccessKind), a Call's or
// Drop's effect rows included; the first Loan of its check set on the access's root it conflicts with, by mode (a reservation the call
// activates is unique at its effect rows, W6) and syntactically by Place prefix up to an Unproven index (Meets), a Loan through an Array's
// element on its steps up to that element's index call's receiver, the Array (Loan.ReceiverSteps, SPEC 4.7.1), with the route rule for a
// Loan in its reservation holder, never a raw Place borrow's Loan, its fresh anchor's (SPEC 5.2.2, 15.6.2; DECISIONS R4-M156), a Loan its
// template owns skipped (MirBorrows.Defaults' Covered, D11, R4-M97); and err(ended) (E7): at a guard candidate's EndBorrow, a value live
// after it that keeps its guard-local Origin, but where the EndBorrow and the candidate lie in one inline default copy (D12). A candidate
// or marker a real pass found is the decided answer, and one only the drop tier found (MirBorrows.CheckSets) the Deep one: a check joins
// what met (MirOutcome) and is the depth limit only where the Join is Deep (R4-M153).
// Must not list or classify a location's accesses (MirBorrows.Accesses) or record a problem (MirBorrows.Reports).
internal sealed partial class MirBorrows
{
    /// <summary>What an access does (A3 5's access): read, borrow shared or exclusive, Move, write, destroy, or destroy observing what the
    /// Place holds (exclusive and deep, A3 5's obs; E3 leaves it no shared cut); a reservation's activation, deep as an exclusive borrow
    /// (R4-M68); a destruction past the destruction walk's bound is not classified (OwnershipDepthLimit_Kd, as A4's Deep); a Call's
    /// or Drop's effect on a mutable static root by A4's keys, a read or a write of the whole root, shallow (SPEC 15.6.4, 15.6.2;
    /// MirBorrows.Effects). The deep kinds (<see cref="Deep"/>) are SharedBorrow through Activate.</summary>
    private enum AccessKind : byte
    {
        Read,
        SharedBorrow,
        UniqueBorrow,
        Move,
        Observe,
        Activate,
        Write,
        Destroy,
        ActivateThrough, // An activation at its parent Loans' Places on a root (SPEC 15.6.3, 15.6.7), shallow: it meets a shared Loan, no reservation (R4-M68).
        Unclassified,
        EffectRead, // A read key: it meets a unique Loan, or one the call activates (W6).
        EffectWrite, // A write key or an unknown effect: it meets a Loan in any mode.
    }

    // Whether two paths may select the same storage (SPEC 15.6.2, D-910): their steps compared in order up to the shorter one's length,
    // disjoint at the first pair proven distinct (distinct Fields, bases or Downcasts, distinct constant indices: a ConstIndex step, also
    // a fixed array's Index at a constant index, MirSteps), else they meet: every pair is the same step, or a pair holds an index other
    // than a constant one, which proves nothing, so the comparison stops there and no later step proves the paths disjoint (Unproven).
    // The parents' trie states the same stop in its walk (MirBorrows.Activations' Below). An Array's or Slice's element has no constant
    // index, so a part of one meets every part of every element of that sequence; a Loan through an Array's element is met at its
    // receiver, the whole Array (Loan.ReceiverSteps: Hits and Through compare it on the steps before the element, SPEC 4.7.1, D-920).
    private static bool Meets(ReadOnlySpan<MirStep> left, ReadOnlySpan<MirStep> right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            if (left[i].Kind == MirProjectionKind.Index || right[i].Kind == MirProjectionKind.Index)
            {
                return left[i].Kind is MirProjectionKind.Index or MirProjectionKind.ConstIndex &&
                    right[i].Kind is MirProjectionKind.Index or MirProjectionKind.ConstIndex;
            }

            if (left[i].Kind != right[i].Kind || (left[i].Kind != MirProjectionKind.Deref && left[i].Arg != right[i].Arg))
            {
                return false;
            }
        }

        return true;
    }

    // A step's key in the parents' trie (MirBorrows.Activations), Meets' relation as a key: a Deref or an Index step by its kind alone (an
    // Index step meets every index step, which the trie's walk resolves), every other step by its kind and argument.
    private static (MirProjectionKind Kind, int Arg) StepKey(in MirStep step)
        => (step.Kind, step.Kind is MirProjectionKind.Deref or MirProjectionKind.Index ? 0 : step.Arg);

    // A3 5's deep(k): an access that reaches every Loan below its Place, through every Deref: a Move or a borrow, an observing
    // destruction (E3) and a reservation's activation, as an exclusive borrow (R4-M68).
    private static bool Deep(AccessKind kind) => kind is >= AccessKind.SharedBorrow and <= AccessKind.Activate;

    // The first Loan on an access's root in its check set (Takes) it conflicts with (Conflicts), None for none: one whose failure its template
    // owns, by the location's scope and the reservation (-1: none), is skipped and the scan goes on (D11), so it hides no later one. In a run
    // with rule W's elements the scan goes on past the first: the access is derived exactly when every conflicting candidate is
    // (MirBorrows.Causes' Derived, R4-M96), its causes then left for its record, else none. The conflicting candidates' outcomes
    // (Candidate.Outcome) are joined: the first decided one is the answer, where the scan stops at the top, else the first Deep one, which
    // only the drop tier takes and so hides no real one (Report records it as the depth limit, R4-M153).
    private int Conflict(int root, ReadOnlySpan<MirStep> steps, AccessKind kind, int taking, int reservation, int carried)
    {
        var (first, dropped, met) = (None, None, MirOutcome.None);
        this.causes.Clear();
        for (var c = this.First(root); c != None; c = this.candidates[c].Next)
        {
            if (this.Conflicts(c, root, steps, kind, taking) && !this.CarrierRead(carried, this.candidates[c]) && !this.Covered(this.Source(this.planLocation).Scope, this.candidates[c].Loan, reservation))
            {
                var outcome = this.candidates[c].Outcome(taking);
                met = met.Join(outcome);
                if (!outcome.IsDecided)
                {
                    dropped = dropped == None && outcome.IsDeep ? c : dropped;
                    continue;
                }

                first = first == None ? c : first;
                if (this.wCount == 0 || !this.Derived(c))
                {
                    this.causes.Clear();
                    return first;
                }
            }
        }

        return met.IsDecided ? first : dropped;
    }

    // What the shared reference that a read goes through carries (SPEC 15.6.2, a holder that lends to itself), 0 where it goes through none: the first
    // value on the Place's way that counts as one, or the Place's own, whichever value stores it, a local or one that exclusive layers lead to; none for
    // a reservation, whose activation leaves the exclusive Loans to it (Conflicts). Who else has the Loan and may write is asked of each candidate (CarrierRead).
    private int Carrier(ulong[] state, in Access access, int count)
    {
        var place = access.Place;
        if (access is not { Kind: AccessKind.Read or AccessKind.SharedBorrow, Reborrow: false, Reserves: false } || place.Root < 0 || !this.holding[place.Root])
        {
            return 0;
        }

        for (var i = 0; i < count; i++)
        {
            var way = place with { Projection = this.accessSteps[i].Prefix };
            if (this.CountsShared(cases.KnownTypeOf(way)))
            {
                place = way;
                break;
            }
        }

        var type = cases.KnownTypeOf(place);
        var positions = this.CountsShared(type) ? types.Positions(type).Length : 0;
        var carried = 0;
        for (var p = 0; p < positions; p++)
        {
            foreach (var root in this.Roots(this.Map(place), p))
            {
                foreach (var slot in this.SlotsOf(this.SpotOf(this.current[place.Root], root)))
                {
                    carried = this.sets.Union(carried, Placed(state[slot]));
                }
            }
        }

        return carried;
    }

    // Whether a value counts as a shared reference (SPEC 15.6.2): a `ref`, an `objref`, a Slice, or another Copy value that shows no exclusive reference.
    // One without a position, a raw pointer too, has nothing that a Loan stands at.
    private bool CountsShared(BoundType? type)
    {
        var counts = type is not null && types.Copies(this.body.Key.Decl).Copy(type);
        foreach (ref readonly var at in counts && !Binding.HasOwnPosition(type!) ? types.Positions(type) : [])
        {
            counts &= at.Shared || (at.Part is not null && !this.IsExclusive(at));
        }

        return counts;
    }

    // Whether the access reads through the shared reference that carries the Loan (SPEC 15.6.2): the Loan is on the reference's own root, and it was
    // found behind shared layers alone. One that a value used later has where it may write, or a fixed Origin has, is another candidate.
    private bool CarrierRead(int carried, in Candidate candidate) => carried != 0 && candidate.Shared && this.sets.Contains(carried, this.loanBase + candidate.Loan);

    // Whether a candidate of an access's check set conflicts with it (A3 5's conflicts and hits): a write, Move, exclusive borrow,
    // destruction or write key with any mode, a read, shared borrow or read key with a unique one, an activation with
    // one shared in the holder found (R4-M68: an exclusive Loan that hits the reservation was met where the later Borrow was formed or
    // activated, SPEC 15.6.7), and at a parent Loan's Place with a shared Loan alone: a reservation that exclusive parent hits was met so.
    private bool Conflicts(int c, int root, ReadOnlySpan<MirStep> steps, AccessKind kind, int taking)
    {
        ref readonly var candidate = ref this.candidates[c];
        this.Work++;
        var meets = kind switch
        {
            AccessKind.Activate => !candidate.Unique,
            AccessKind.ActivateThrough => this.loans[candidate.Loan].Mode == MirRefKind.Shared,
            _ => this.Unique(candidate, kind) || kind is not (AccessKind.Read or AccessKind.SharedBorrow or AccessKind.EffectRead),
        };
        return candidate.Takes(taking) && meets && this.Hits(root, steps, kind, candidate);
    }

    // hits(A, X, k) (A3 5, E1, E3): never where X is a raw Place borrow's Loan, its fresh anchor's, compared with no Place not derived from
    // it (SPEC 5.2.2, 15.6.2; DECISIONS R4-M156), whatever k; else within(A, X), or within(X, A) where the access is deep, a destruction past a
    // reference only where a `drop` is given that (Reaches), or no borrow Deref
    // of X lies below A, or it writes or destroys a prefix of a Loan that sits in its reservation holder across borrow
    // Derefs (E1, SPEC 15.6.7). At a parent Loan's Place the access is
    // every parent on the root at once, through the parents' trie (MirBorrows.Activations' Through), shallow, as no steps of its own. X's
    // steps are those up to its receiver (Loan.ReceiverSteps): a Loan through an Array's element is its index call's receiver Loan, of the
    // Array, past the element's Deref too (SPEC 4.7.1, 15.6.2, 15.6.3; Through states the same).
    private bool Hits(int root, ReadOnlySpan<MirStep> steps, AccessKind kind, in Candidate candidate)
    {
        ref readonly var loan = ref this.loans[candidate.Loan];
        if (root != loan.Root || loan.Anchored)
        {
            return false;
        }

        if (kind == AccessKind.ActivateThrough)
        {
            return this.Through(root, loan);
        }

        if (!Meets(steps, this.loanSteps.AsSpan(loan.Start, loan.ReceiverSteps)))
        {
            return false;
        }

        if (steps.Length >= loan.ReceiverSteps || (Deep(kind) && kind != AccessKind.Observe))
        {
            return true;
        }

        var route = kind is AccessKind.Write or AccessKind.Destroy && this.Reserved(candidate, kind);
        for (var i = steps.Length; i < loan.ReceiverSteps; i++)
        {
            if (!route && this.loanSteps[loan.Start + i].Class is MirStepClass.Shared or MirStepClass.Uniq)
            {
                return kind == AccessKind.Observe && this.Reaches(loan.Place with { Projection = this.loanSteps[loan.Start + i].Prefix });
            }
        }

        return true;
    }

    // Whether the destruction at the location reaches what a reference in its Place refers to: a `drop` is given the reference, or one past the walk's
    // bound may be (SPEC 15.6.6).
    private bool Reaches(MirPlace reference)
    {
        var reaches = reference.IsStatic || this.deliveries[this.planLocation].Deep;
        foreach (var position in reaches ? [] : this.Roots(this.Map(reference), 0))
        {
            foreach (var slot in this.SlotsOf(this.SpotOf(this.current[reference.Root], position)))
            {
                reaches |= this.dropSlots[slot];
            }
        }

        return reaches;
    }

    // Whether a Loan of the check set sits in its reservation holder, where its two-phase mode is shared, as the access sees it (Unique).
    private bool Reserved(in Candidate candidate, AccessKind kind)
        => this.loans[candidate.Loan].Mode == MirRefKind.TwoPhaseUniq && !this.Unique(candidate, kind);

    // A candidate's mode as an access sees it (W6, SPEC 15.6.7, A3 E13 (1)): its mode in the holder it was found in, but unique at the
    // effect rows of the call that activates it (stamped by MirBorrows.Effects), where every reservation is live at once with the call's
    // effects; the call's other accesses see a reservation shared in its holder.
    private bool Unique(in Candidate candidate, AccessKind kind)
        => candidate.Unique || (kind is AccessKind.EffectRead or AccessKind.EffectWrite && this.activated[candidate.Loan] == this.effecting);

    // err(ended) (A3 E7, SPEC 14.8.3): at a guard candidate's EndBorrow its guard-local Origin ends, so a value live after it that carries its
    // γ (CS(ℓ), transit included) is a borrow that escapes the guard: ComparisonLoanConflict_Kd at the cleanup (DIAGNOSTICS, escaped
    // borrows), anchored at the candidate; a copy's template reports it where the EndBorrow and the candidate lie in one copy (D12). Its
    // sightings are joined, a real pass's decided and the drop tier's Deep: a γ only the drop tier saw is the depth limit at its holder's
    // declaration (R4-M153).
    private void Ended(MirLocation at, int candidate)
    {
        var mark = Markers + candidate;
        var met = (this.markSeen[mark] == this.stamp ? MirOutcome.Decided : MirOutcome.None)
            .Join(this.lanes > 1 && this.markDropped[mark].Stamp == this.stamp ? MirOutcome.Deep : MirOutcome.None);
        if (met.IsNone || this.Covered(this.body.Common(this.Source(at).Scope, this.body.Locals[candidate].Source.Scope), -1, -1))
        {
            return;
        }

        if (!met.IsDecided)
        {
            this.Limit(this.Declaration(this.markDropped[mark].Via), met);
            return;
        }

        this.EndedCauses(candidate, mark);
        this.Found(DiagnosticCode.ComparisonLoanConflict_Kd, mark, this.markVia[mark], at, -1, null);
    }
}
