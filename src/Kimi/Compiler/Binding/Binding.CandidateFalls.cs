// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// What a selection owes for a part of its call whose check rests on the bounds so far alone (SPEC 10.1, 10.4, 10.5.1, 10.8, 8.3.3, 15.3.6; PLAN G379).
// Responsibility: a clause may be refuted by the bounds that a region has so far, though a later line takes that away. The selection
// that drops a candidate by its own clause owes it (OweRefutations); a part's own selection at an expected Type owes nothing and publishes
// nothing, so each row that fell there and that, counted as applicable (10.1), changes what the outer candidate reads of the part, whether it
// checks or its class, is handed to that candidate, which owes it in its turn.
// Inputs: the rows of a part's selection at its expected Type (SelectReferenceAt, ProbeSelection) and the trial of a candidate (CloseFall).
// Outputs: the part's outcome as its candidate reads it (LeaveFall); the parts that a candidate falls by or that would rise in it
// (EvaluatedCandidate.Parts, Rises, in its obligation), and whether each falls still at Final (AskAgain).
// Invariants: a fall is taken by the innermost trial that it was found in, or again by each one that reads the part's kept verdict
// (CheckedVerdict.Falls); one that nobody takes leaves the part to its own binding. A slot of a dropped candidate that an argument which waits may
// bound has no answer, whichever call on the way it is of: it holds a region of that call (NamesOpenRegion), or is known by its name (LeaveOpen).
// The lists live as long as the obligations that name them (ResetPass).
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

    // SPEC 10.1, 10.4, 10.5.1: what the candidate that fits the part at `use` reads of its selection at an expected Type, `outcome`. A row that fell by the bounds so
    // far alone is handed to that candidate where, counted as applicable, it is strictly best and changes what is read: no row was best, so the part counts as fitting,
    // or it has a better class than the best one's, `taken`, which stands. A tie that stands beside it is a misfit for good. `required`: S, a reference's. Second, the class
    // that the part takes by these rows.
    private (CallSelection Outcome, ArgumentAdaptation Class) LeaveFall(
        Koto use, CallSelection outcome, Span<EvaluatedCandidate> rows, BoundArgumentOperation[] operations, int stride, BoundType? required = null, ArgumentAdaptation? taken = null)
    {
        var (start, best) = (this.fallRanges.Count, taken ?? ArgumentAdaptation.Erasure);
        for (var i = 0; (outcome is CallSelection.NoneApplicable or CallSelection.Ambiguous || taken is not null) && i < rows.Length; i++)
        {
            ref var row = ref rows[i];
            if ((taken is null || row.Class < taken) && this.Counts(rows, i, -1, operations, stride))
            {
                this.fallRanges.Add(this.candidateFalls.Count);
                this.candidateFalls.Add(new(use, row.Symbol!, required, row.FallenClause, row.Parts));
                best = row.Class < best ? row.Class : best;
            }
        }

        if (this.fallRanges.Count == start)
        {
            return (outcome, best);
        }

        this.openFalls.Add(this.partFalls.Count);
        this.partFalls.Add(new((start, this.fallRanges.Count - start), taken is not null, false));
        return (CallSelection.Selected, best);
    }

    // SPEC 10.1, 8.3.3: ends a candidate's trial: the parts of its call that fell since `from` refute it here, unless it falls for good beside them: by a clause, or since
    // it does not fit; those that would rise are kept beside them as one. Where the selection owes nothing (`owes`), a part that fell counts as fitting.
    private void CloseFall(ref EvaluatedCandidate row, int from, bool owes)
    {
        if (owes && (row.FallenClause is not null || row.State is CandidateApplicability.Applicable or CandidateApplicability.Waiting or CandidateApplicability.Pending))
        {
            var (rising, open) = (this.fallRanges.Count, false);
            for (var i = from; i < this.openFalls.Count; i++)
            {
                for (var (part, k) = (this.partFalls[this.openFalls[i]], 0); part.Rises && k < part.Rows.Count; k++)
                {
                    this.fallRanges.Add(this.fallRanges[part.Rows.Start + k]);
                    open |= part.Open;
                }
            }

            var start = this.fallRanges.Count;
            for (var i = from; i < this.openFalls.Count; i++)
            {
                if (!this.partFalls[this.openFalls[i]].Rises)
                {
                    this.fallRanges.Add(this.openFalls[i]);
                }
            }

            row.Parts = (start, this.fallRanges.Count - start);
            row.State = row.Parts.Count != 0 ? CandidateApplicability.Inapplicable : row.State;
            row.Rises = start != rising;
            if (row.Rises)
            {
                this.fallRanges.Add(this.partFalls.Count); // After its Parts, which take it in where the candidate owes it too (Counts).
                this.partFalls.Add(new((rising, start - rising), true, open));
            }
        }

        this.openFalls.RemoveRange(from, this.openFalls.Count - from);
    }

    // SPEC 10.1, 10.4: whether a candidate that the bounds so far drop (Fell) or give a part's class (Rises), counted as applicable, wins over each ranked one, or, with a
    // `winner`, does not lose to it: as it stands, or else with the part risen, which its Parts then hold too.
    private bool Counts(Span<EvaluatedCandidate> rows, int index, int winner, BoundArgumentOperation[] operations, int stride)
    {
        ref var row = ref rows[index];
        var counts = row.Fell && this.StandsAgainst(rows, index, winner, operations, stride);
        if (!counts && row.Rises && index != winner)
        {
            var part = this.partFalls[this.fallRanges[row.Parts.Start + row.Parts.Count]];
            var own = operations.AsSpan(index * stride, stride - 1);
            this.WriteClass(part, own, ArgumentAdaptation.ExpectedTypeFitting);
            counts = this.StandsAgainst(rows, index, winner, operations, stride);
            this.WriteClass(part, own, ArgumentAdaptation.CrossSemanticsBorrow);
            row.Parts = counts ? (row.Parts.Start, row.Parts.Count + 1) : row.Parts;
        }

        return counts;
    }

    private bool StandsAgainst(Span<EvaluatedCandidate> rows, int index, int winner, BoundArgumentOperation[] operations, int stride)
    {
        if (winner >= 0)
        {
            rows[index].Rival = this.BetterCandidate(rows[index], rows[winner], Row(index), Row(winner)) ? null : rows[winner].Symbol;
            return !this.BetterCandidate(rows[winner], rows[index], Row(winner), Row(index));
        }

        for (var i = 0; i < rows.Length; i++)
        {
            if (i != index && Ranked(rows[i], true) && !this.BetterCandidate(rows[index], rows[i], Row(index), Row(i)))
            {
                return false;
            }
        }

        return true;

        ReadOnlySpan<BoundArgumentOperation> Row(int candidate) => stride == 0 ? default : operations.AsSpan(candidate * stride, stride - 1);
    }

    // The class of a part that rises, written at its argument's operation or its element position's; a part of a join, a Case or an operation gives its own no class.
    private void WriteClass(in PartFall part, Span<BoundArgumentOperation> operations, ArgumentAdaptation adaptation)
    {
        for (var k = 0; k < part.Rows.Count; k++)
        {
            var use = this.candidateFalls[this.fallRanges[part.Rows.Start + k]].Use;
            foreach (ref var operation in operations)
            {
                operation = Of(operation, use);
                var (start, length) = operation.Positions.GetOffsetAndLength(this.positionOperations.Count);
                for (var i = start; length != 0 && i < start + length; i++)
                {
                    this.positionOperations[i] = Of(this.positionOperations[i], use);
                }
            }
        }

        BoundArgumentOperation Of(in BoundArgumentOperation operation, Koto use)
            => operation.Source is { } source && ReferenceEquals(PartCore(source), use) ? operation with { Adaptation = adaptation } : operation;
    }

    // SPEC 10.8, 15.3.6: the parts that fell since `from` at `pattern`, a parameter Type of the candidate of `solution`, have no answer where it names a slot that an argument which
    // waits may still bound and that holds no region for it (SlotSolution.OpenWaited): one that a Constraint reads, or that its evidence bounds from below alone. An equality
    // or a written argument closes a slot.
    private void LeaveOpen(in SlotSolution solution, BoundType pattern, int from)
    {
        if (this.openFalls.Count == from || solution.Waited() is not { } waited)
        {
            return;
        }

        var (open, count) = (false, OriginNameCount(solution.Binder));
        var names = this.RentSlotSet(count);
        this.AddNames(pattern, EveryPosition, solution, ref names);
        for (var i = 0; !open && i < count; i++)
        {
            open = names.Contains(i) && waited.Waiting.Contains(i) && (i < CallSlotCount(solution.Binder) ? solution.LeavesOpen(waited, i) : waited.Blocked.Contains(i));
        }

        this.ReturnSlotSet(names);
        waited.Return(this);
        for (var i = from; open && i < this.openFalls.Count; i++)
        {
            this.partFalls.Add(this.partFalls[this.openFalls[i]] with { Open = true }); // Its own: another candidate reads the part's kept verdict too.
            this.openFalls[i] = this.partFalls.Count - 1;
        }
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

    // Whether a candidate that fell by the bounds so far alone in the selection at `call`, or in one of a part of it, applies with every bound recorded, Refuted where it falls
    // still: each reason of its fall by itself, a clause, or a reference's whole row, since the bounds decide what its slots have too (ReferenceSlots.Read), and a part, which
    // checks as any of its rows does. Final adds no bound and no choice, so a row's answer stands and is asked once for a call, however many parts hold it.
    private ConstraintProof AskAgain(in CandidateFall fall, Koto call)
    {
        var scope = this.ConstraintScope(fall.Use);
        var proof = this.NamesOpenRegion(fall, call) ? ConstraintProof.Unknown
            : fall.Required is { } required ? this.AskReference(fall.Use, fall.Candidate, required, scope).Proof
            : fall.Clause is { } clause ? this.ProveConstraint(clause.Constraint, scope, fall.Use) : ConstraintProof.Proven;
        for (var i = 0; proof != ConstraintProof.Refuted && i < fall.Parts.Count; i++)
        {
            var (rows, _, open) = this.partFalls[this.fallRanges[fall.Parts.Start + i]];
            var checks = open ? ConstraintProof.Unknown : ConstraintProof.Refuted;
            for (var k = 0; !open && checks != ConstraintProof.Proven && k < rows.Count; k++)
            {
                var row = this.fallRanges[rows.Start + k];
                var answer = this.candidateFalls[row].Answer is { } kept && ReferenceEquals(kept.Call, call) ? kept.Proof : this.AskAgain(this.candidateFalls[row], call);
                this.candidateFalls[row] = this.candidateFalls[row] with { Answer = (call, answer) };
                checks = CombineProof(checks, answer, false);
            }

            proof = CombineProof(proof, checks, true);
        }

        return proof;
    }

    // SPEC 10.8, 15.3.6: whether what `fall` reads, its S or its clause, names a region of a call between it and the selection at `call`: such a region stands for the bounds
    // that a selected candidate's waiting arguments give (OpenSlotOrigins), and by its key it is that one's, whose slots are others, so a dropped one's slot has no value.
    private bool NamesOpenRegion(in CandidateFall fall, Koto call)
    {
        var use = fall.Use;
        return fall.Required is { } required ? OfType(required) : OfClause(fall.Clause?.Constraint);

        bool OfClause(BoundConstraint? clause) => clause is not null &&
            (OfType(clause.Subject) || OfType(clause.RequiredType) || OfType(clause.Contract?.Type) || OfClause(clause.Left) || OfClause(clause.Right));

        bool OfType(BoundType? type)
        {
            foreach (var origin in this.NamedOrigins(type))
            {
                if (IsCallRegion(origin) && IsWithin(use, origin.Binder!) && IsWithin(origin.Binder!, call))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // A part that a dropped candidate fell by and whose own binding failed, or null, and whether each part checks exactly if its one row applies.
    private (Koto? Failed, bool Sole) ReadFalls((int Start, int Count) parts)
    {
        var sole = true;
        for (var i = 0; i < parts.Count; i++)
        {
            var rows = this.partFalls[this.fallRanges[parts.Start + i]].Rows;
            if (this.candidateFalls[this.fallRanges[rows.Start]].Use is var part && this.PartFailed(part))
            {
                return (part, false);
            }

            sole &= rows.Count == 1;
        }

        return (null, sole);
    }

    // A candidate of the selection at `use` that the bounds so far alone drop, or give a part's class: by a clause of its own, by parts of its call, or by both, of which
    // one is enough. `Required`: S, a reference's, which is asked whole. `Answer`: AskAgain's, for the call that asked.
    private readonly record struct CandidateFall(Koto Use, BindingSymbol Candidate, BoundType? Required, ReferenceConstraintFailure? Clause, (int Start, int Count) Parts)
    {
        internal (Koto Call, ConstraintProof Proof)? Answer { get; init; }
    }

    // The rows that fell in a part's selection and change what its candidate reads there: that the part checks, or (`Rises`) checks at a better class than its best row's.
    // `Open`: LeaveOpen's.
    private readonly record struct PartFall((int Start, int Count) Rows, bool Rises, bool Open);
}
