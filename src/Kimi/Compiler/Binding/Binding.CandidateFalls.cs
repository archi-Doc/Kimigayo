// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// What a selection owes for a part of its call that does not check by the bounds so far alone (SPEC 10.1, 10.5.1, 8.3.3, 15.3.6; PLAN G379).
// Responsibility: a clause may be refuted by the bounds that a region has so far, though a later line takes that away. The selection
// that drops a candidate by its own clause owes it (OweRefutations); a part's own selection at an expected Type owes nothing and publishes
// nothing, so its fall is handed to the candidate whose trial fitted the part, which falls with it and owes it in its turn.
// Inputs: the rows of a part's selection at its expected Type (SelectReferenceAt, ProbeSelection) and the trial of a candidate (OpenFall).
// Outputs: the part's outcome as its candidate reads it (LeaveFall); the parts that a dropped candidate fell by (EvaluatedCandidate.Parts, in
// its obligation), and whether it falls still at Final (AskAgain).
// Invariants: a fall is taken by the innermost trial that it was found in, or again by each one that reads the part's kept verdict
// (CheckedVerdict.Falls); one that nobody takes counts as a fit, and the part is judged where it is bound. The regions of a call are the
// selected candidate's, so Final reads the S of a dropped one over its own arguments (AtEvidence). The lists live as long as the
// obligations that name them (ResetPass).
// Prohibitions: no record, no bound and no second selection; the part's own binding and JudgeRefutation write those.
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The rows that fell in a part's selection, those parts, and the ranges over both by index: a part's rows, a candidate's parts.
    private readonly List<CandidateFall> candidateFalls = new();
    private readonly List<PartFall> partFalls = new();
    private readonly List<int> fallRanges = new();

    // The parts found to fall that no candidate has taken yet. An outermost resolution begins with none.
    private readonly List<int> openFalls = new();

    // SPEC 10.1, 10.5.1: the outcome of the selection at `use` of a part at its expected Type, as the candidate that fits the part reads it. Where no row applies, or
    // no single one is best, and a row fell by the bounds so far alone, that is no misfit for good: the part counts as fitting and leaves these rows to its
    // candidate. A tie that a row takes part in by these bounds alone is owed to nobody, so there the part counts as fitting alone. `required`: S, a reference's.
    private CallSelection LeaveFall(Koto use, CallSelection outcome, ReadOnlySpan<EvaluatedCandidate> rows, BoundType? required = null)
    {
        if (outcome is not (CallSelection.NoneApplicable or CallSelection.Ambiguous))
        {
            return outcome;
        }

        var start = this.fallRanges.Count;
        foreach (ref readonly var row in rows)
        {
            if (row.State != CandidateApplicability.Inapplicable && row.SoFar)
            {
                this.fallRanges.RemoveRange(start, this.fallRanges.Count - start);
                return CallSelection.Selected;
            }

            if (row.Fell)
            {
                this.fallRanges.Add(this.candidateFalls.Count);
                this.candidateFalls.Add(new(use, row.Symbol!, required, row.FallenClause, row.Parts));
            }
        }

        var count = this.fallRanges.Count - start;
        if (count == 0)
        {
            return outcome;
        }

        this.openFalls.Add(this.partFalls.Count);
        this.partFalls.Add(new((start, count), count == 1 && outcome == CallSelection.NoneApplicable, false));
        return CallSelection.Selected;
    }

    // A candidate's trial begins: what it reads of the bounds so far is its own (CloseFall takes the mark).
    private (int Open, bool SoFar) OpenFall()
    {
        var mark = (this.openFalls.Count, this.readsUnboundedRegion);
        this.readsUnboundedRegion = false;
        return mark;
    }

    // SPEC 10.1, 8.3.3: ends a candidate's trial: the parts of its call that fell since `mark`, which refute it here, unless it falls for good beside them: by a clause,
    // or since it does not fit. Where the selection owes nothing (`owes`), they count as fitting. `call`: a call's candidate's.
    private void CloseFall(ref EvaluatedCandidate row, (int Open, bool SoFar) mark, bool owes, InvocationKoto? call = null)
    {
        if (owes && (row.FallenClause is not null || row.State is CandidateApplicability.Applicable or CandidateApplicability.Waiting or CandidateApplicability.Pending))
        {
            row.Parts = this.KeepFalls(mark.Open);
            row.State = row.Parts.Count != 0 ? CandidateApplicability.Inapplicable : row.State;
            var bounded = row.Parts.Count == 0 || call is null || !this.BoundsToCome(call);
            foreach (var part in CollectionsMarshal.AsSpan(this.openFalls)[mark.Open..])
            {
                this.partFalls[part] = this.partFalls[part] with { Bounded = bounded };
            }
        }

        row.SoFar = this.readsUnboundedRegion || row.ReferenceFailure.Waits;
        this.readsUnboundedRegion |= mark.SoFar;
        this.openFalls.RemoveRange(mark.Open, this.openFalls.Count - mark.Open);
    }

    // SPEC 10.5.1, 15.3.6: whether an argument that waits for its call may bound an Origin of a slot once a candidate is selected. A function's name and a literal bound none.
    private bool BoundsToCome(InvocationKoto call)
    {
        for (var i = 0; i < PartCount(call); i++)
        {
            if (this.KindOf(PartAt(call, i)) is not (PartKind.Typed or PartKind.Literal or PartKind.Reference))
            {
                return true;
            }
        }

        return false;
    }

    // The open falls from `open`, as a range that outlives them.
    private (int Start, int Count) KeepFalls(int open)
    {
        var (start, count) = (this.fallRanges.Count, this.openFalls.Count - open);
        this.fallRanges.AddRange(CollectionsMarshal.AsSpan(this.openFalls)[open..]);
        return (start, count);
    }

    // The falls of a part's kept verdict (KeepFalls) opened again, for each candidate that fits the part.
    private void ReopenFalls((int Start, int Count) falls)
        => this.openFalls.AddRange(CollectionsMarshal.AsSpan(this.fallRanges).Slice(falls.Start, falls.Count));

    // Whether a candidate that fell by the bounds so far alone applies with every bound recorded, Refuted where it falls still: each reason of its fall by
    // itself, a clause, or a reference's whole row, since the bounds decide what its slots have too (ReferenceSlots.Read), and a part, which checks as any of its
    // rows does. Final adds no bound and no choice, so a row's answer stands and is asked once, however many parts hold it. `part` and `call`: the part of a dropped
    // candidate of that call that the row belongs to, so its S is read as that candidate's evidence bound it (AtEvidence), and has no answer where it did not.
    private ConstraintProof AskAgain(in CandidateFall fall, PartFall? part = null, Koto? call = null)
    {
        var scope = this.ConstraintScope(fall.Use);
        var asked = part is { } held && fall.Required is { } expected ? this.AtEvidence(expected, call!, held.Bounded) : fall.Required;
        var proof = asked is { } required ? this.AskReference(fall.Use, fall.Candidate, required, scope).Proof
            : fall.Required is not null ? ConstraintProof.Unknown
            : fall.Clause is { } clause ? this.ProveConstraint(clause.Constraint, scope, fall.Use) : ConstraintProof.Proven;
        for (var i = 0; proof != ConstraintProof.Refuted && i < fall.Parts.Count; i++)
        {
            var fallen = this.partFalls[this.fallRanges[fall.Parts.Start + i]];
            var (rows, checks) = (fallen.Rows, ConstraintProof.Refuted);
            for (var k = 0; checks != ConstraintProof.Proven && k < rows.Count; k++)
            {
                var row = this.fallRanges[rows.Start + k];
                var answer = this.candidateFalls[row].Answer ?? this.AskAgain(this.candidateFalls[row], fallen, fall.Use);
                CollectionsMarshal.AsSpan(this.candidateFalls)[row].Answer = answer;
                checks = CombineProof(checks, answer, false);
            }

            proof = CombineProof(proof, checks, true);
        }

        return proof;
    }

    // SPEC 10.8, 15.3.6: S of a part of a dropped candidate of `call`, read as the arguments bound it: a region of the call stands beside its bounds so far for the ones that
    // a selected candidate's waiting arguments give (OpenSlotOrigins), and by its key it is the selected candidate's, whose slots are others. Null where such an argument may
    // bound it (not `bounded`), or where an Origin input of the candidate has no one bound.
    private BoundType? AtEvidence(BoundType required, Koto call, bool bounded)
    {
        var (image, none) = (new EvidenceImage(this, call, bounded, false), false);
        var type = this.MapOrigins(required, ref image, ref none);
        return none ? null : type;
    }

    // Whether each part of a dropped candidate checks exactly if its one row applies (PartFall.Sole).
    private bool SoleFalls((int Start, int Count) parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            if (!this.partFalls[this.fallRanges[parts.Start + i]].Sole)
            {
                return false;
            }
        }

        return true;
    }

    // A part that a dropped candidate fell by and whose own binding failed, or null.
    private Koto? FailedFall((int Start, int Count) parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var rows = this.partFalls[this.fallRanges[parts.Start + i]].Rows;
            if (this.candidateFalls[this.fallRanges[rows.Start]].Use is var part && this.PartFailed(part))
            {
                return part;
            }
        }

        return null;
    }

    // A candidate of the selection at `use` that falls by the bounds so far alone: by a clause of its own, by parts of its call, or by both, of which one is
    // enough. `Required`: S, a reference's, which is asked whole. `Answer`: AskAgain's.
    private record struct CandidateFall(Koto Use, BindingSymbol Candidate, BoundType? Required, ReferenceConstraintFailure? Clause, (int Start, int Count) Parts)
    {
        internal ConstraintProof? Answer { get; set; }
    }

    // A part that does not check at its expected Type, each row of its selection there that could make it check having fallen by the bounds so far alone. `Sole`: there is
    // one such row, and none beside it applies. `Bounded`: no argument of the call that waits may bound its slots (BoundsToCome).
    private readonly record struct PartFall((int Start, int Count) Rows, bool Sole, bool Bounded);

    // AtEvidence's image of an Origin, or of an operand of one (`met`): a region of the call adds nothing to its meet. Alone, a slot's stands for `static`, an Origin input's for no bound.
    private readonly struct EvidenceImage(Binding binding, Koto call, bool bounded, bool met) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin origin)
        {
            if (origin.Kind == OriginKind.Intersection)
            {
                var operands = new EvidenceImage(binding, call, bounded, true);
                return binding.MeetImage(origin, ref operands, out var none) is var meet && !none ? meet : null;
            }

            return !IsCallRegion(origin) || !ReferenceEquals(origin.Binder, call) ? origin : bounded && (met || IsSlotRegion(origin)) ? BoundOrigin.Static : null;
        }
    }
}
