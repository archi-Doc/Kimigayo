// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A constructor check's closed reason, the low byte of its record's Reason (RecordCorrelation, ValidateFixedConstruction's Reject).
    internal enum ConstructionCheck : byte
    {
        ChangedSelection,
        WaitingContext,
        UnprovenCandidate,
        AcquisitionCorrelation,
    }

    // A failed typed-input obligation with no slot, projection, length or Origin premise is
    // independent of inference mode. Other rejections must be revisited, even after a partial fit.
    private static bool IndependentInputPattern(BoundType type)
    {
        if (type.CarriesOrigin || type.LengthExpression is not null || type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.AssociatedProjection)
        {
            return false;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (!IndependentInputPattern(type.Components[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool StableConstructionPremises(CandidateApplicability state, bool unsolved, BoundType? construction, ReadOnlySpan<BoundArgumentOperation> operations)
    {
        if (state != CandidateApplicability.Applicable || unsolved || construction is null || construction.CarriesOrigin)
        {
            return false;
        }

        foreach (var operation in operations)
        {
            if (operation.Source is null)
            {
                continue;
            }

            // A complete, exact input has no literal/default or waiting-context dependency.
            // Its checked acquisition and constraints remain valid at the same fixed bindings.
            if (HirTables.TypeOf(operation.Source) is not { } actual || operation.ParameterType is not { } required ||
                operation.Adaptation != ArgumentAdaptation.Exact || !ReferenceEquals(actual, required))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 10.8.1: whether each row of the call's group already is the query's answer at the construction (FB's contract): the
    // selected row Stable at this construction; every other row rejected at every construction.
    private static bool AnswersFixedConstruction(in CallEvaluation evaluation, BoundType construction, int selected)
    {
        var rows = evaluation.Evaluated.AsSpan(0, evaluation.Count);
        for (var i = 0; i < rows.Length; i++)
        {
            ref readonly var row = ref rows[i];
            if (i == selected
                ? !row.StableConstruction || !ReferenceEquals(row.DeclaringType, construction)
                : row.ArgumentMap.Valid && row.Accessible && !row.IndependentRejection)
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 10.8.1 (the pipeline's FB): the fixed-binding check is a query of the call's own pipeline (BeginSelectionQuery) over its
    // original group, inference-rejected candidates included, in RentCandidates' order, so an index names the same candidate, whose
    // Origin state is the call's (DECISIONS BU-255). It keeps the original argument mapping (MapCallArguments, syntax only) and untyped
    // literals, with the construction Type WC formed explicit (Construction); an inferred construction binds no explicit argument.
    // EV gives each verdict, RK the ranking; the check owns its three Reasons (JudgeFixedConstruction, Reject). Accepted only on the
    // same winner, whose Origins, input Origins and operations at the fixed Type replace the call's, its frame reseeded fixed.
    // The group answers the query itself (DECISIONS R7-M181, the owner's O-582 B) when its selected row is Stable at the construction
    // and every other row is rejected at every construction (AnswersFixedConstruction): the query's rows would equal the call's, so
    // its verdict is the call's selection and nothing is asked. Either way the selected frame is reseeded at the fixed Type.
    private bool ValidateFixedConstruction(in CallEvaluation evaluation, in FunctionGroup candidates, in CandidateShape shape, BoundType construction, int selected)
    {
        var call = evaluation.Call;
        var selectedFunction = (FunctionKoto)evaluation.Evaluated[selected].Symbol!.Declaration;
        (ConstructionCheck? Check, FunctionKoto? Other) verdict = (null, null);
        (bool Rests, Koto? Cause) error = (false, null);
        if (AnswersFixedConstruction(evaluation, construction, selected))
        {
            if (this.MeasureCallInference)
            {
                this.inferenceFixedReuses += evaluation.Count;
            }
        }
        else
        {
            var query = this.BeginSelectionQuery();
            var fixedCall = this.RentEvaluation(call, evaluation.Callee, evaluation.Target, null, evaluation.Scope, evaluation.Expected, shape);
            var ownStates = fixedCall.Inferences;
            fixedCall.Inferences = evaluation.Inferences; // BU-255: candidate i's trial solves on the call's state i.
            fixedCall.Evaluated = this.RentCandidates(candidates, evaluation.Target, evaluation.Scope, out _);
            fixedCall.Self = evaluation.Self;
            fixedCall.Requirements = evaluation.Requirements;
            fixedCall.Construction = construction;
            try
            {
                this.EvaluateCallCandidates(ref fixedCall, candidates);
                Debug.Assert(fixedCall.Count == evaluation.Count, "The query evaluates the call's group in its order.");
                for (var i = 0; i < fixedCall.Count; i++)
                {
                    Debug.Assert(fixedCall.Evaluated[i].Symbol == evaluation.Evaluated[i].Symbol, "BU-255: the query's index i names the call's candidate i.");
                }

                if (this.MeasureCallInference)
                {
                    this.inferenceFixedChecks += fixedCall.Count;
                }

                if (fixedCall.Error)
                {
                    // DECISIONS BU-22 (G944, amending R7-M181's Records): a row the query reads as Error rests the call on its cause, as
                    // the trial's does (RestSelection), taken here before EndSelectionQuery restores the channel; no other constructor.
                    error = (true, this.SelectionCause(fixedCall));
                }
                else if ((verdict = this.JudgeFixedConstruction(evaluation, ref fixedCall, selected)).Check is null && !this.FixesOutsideView(ref fixedCall, selected))
                {
                    verdict = (ConstructionCheck.ChangedSelection, null);
                }
                else if (verdict.Check is null)
                {
                    fixedCall.OriginsOf(selected).CopyTo(evaluation.OriginsOf(selected));
                    fixedCall.InputsOf(selected).CopyTo(evaluation.InputsOf(selected));
                    fixedCall.OperationsOf(selected).CopyTo(evaluation.OperationsOf(selected));
                }
            }
            finally
            {
                fixedCall.Inferences = ownStates; // Returned unused: the call's ReturnEvaluation returns its states.
                this.EndSelectionQuery(query);
                this.ReturnEvaluation(fixedCall);
            }
        }

        if (error.Rests)
        {
            this.RestSelection(call, error.Cause);
            return false;
        }

        if (verdict.Check is { } check)
        {
            return Reject(verdict.Other, check);
        }

        // The call's own solution at the fixed Type: its frame, function and declaring Type; FB writes FixedConstruction (WC's
        // construction's owner), since the call's evaluation has no Construction column.
        Debug.Assert(evaluation.Construction is null, "The call's own evaluation is not a query.");
        _ = this.FixCallSlots(this.Solution(evaluation, selected, selectedFunction, construction) with { FixedConstruction = true });
        return true;

        // SPEC 10.8: the check (Reason), the tentative selection (role 0) with the construction it was selected for (its Instance, a
        // construction's constructed Type), and the constructor the check found instead (role 1), when it is another.
        bool Reject(FunctionKoto? other, ConstructionCheck check)
        {
            var site = this.FactSite(selectedFunction);
            this.candidateFacts.Add(new(ProblemFactKind.Reason, SourceRef.Of(call), (long)check));
            this.candidateFacts.Add(new(ProblemFactKind.Related, site, 0));
            this.candidateFacts.Add(new(ProblemFactKind.Instance, site, this.report.Keep(construction)));
            if (other is not null && !ReferenceEquals(other, selectedFunction))
            {
                this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(other), 1));
            }

            this.RecordSelection(call, BindingRequirement.ConstructorSelectionChanged);
            return false;
        }
    }

    // SPEC 10.1 "Selection reads no Origin", 10.8.1: the query chooses in the view, as every selection does; what it hands to the call comes from its
    // selected row outside it (LeaveView), only where a premise says what a projection is. Whether that row fits there.
    private bool FixesOutsideView(ref CallEvaluation query, int selected)
    {
        if (!HasTypeIdentity(query.Scope) || !this.LeaveView(ref query.Evaluated[selected], ref query.Frames[selected], query.Scope))
        {
            return true;
        }

        var row = query.Evaluated[selected]; // A local copy, as every trial after the first (CheckDefaulted).
        this.TryCandidate(this.SolutionAgain(query, selected), query.Expected, query.OperationsOf(selected), ref row);
        return AsSelected(row.State, row.ConstraintFailure, CandidateApplicability.Applicable) == CandidateApplicability.Applicable;
    }

    // SPEC 10.8.1's verdict over the query's rows, which hold no Error (ValidateFixedConstruction rests the call on one first), in group
    // order: a candidate the check cannot prove (Pending, Unsolved), a completed waiting argument whose context differs at the fixed Type (SPEC 10.5.4) or a candidate still
    // waiting; then another winner. An Unknown premise is the selected call's obligation (SPEC 10.1). SPEC 10.1, 10.2.1 (PLAN G680):
    // the selected constructor keeps its selection past a refuted clause (AsSelected), which ClassifySelection cannot know. The State
    // it writes is the query's own row's, never the call's (R7-M52 D2-3: the call's row keeps its one writer).
    private (ConstructionCheck? Check, FunctionKoto? Other) JudgeFixedConstruction(in CallEvaluation evaluation, ref CallEvaluation query, int selected)
    {
        var rows = query.Evaluated.AsSpan(0, query.Count);
        for (var i = 0; i < rows.Length; i++)
        {
            ref var row = ref rows[i];
            var function = (FunctionKoto)row.Symbol!.Declaration;
            row.State = i == selected ? AsSelected(row.State, row.ConstraintFailure, CandidateApplicability.Applicable) : row.State;
            if (row.State == CandidateApplicability.Pending || row.Unsolved)
            {
                return (ConstructionCheck.UnprovenCandidate, function);
            }

            if (row.State == CandidateApplicability.Waiting ||
                (row.State == CandidateApplicability.Applicable && !this.KeepsWaitingContexts(evaluation, query, i)))
            {
                return (ConstructionCheck.WaitingContext, function);
            }
        }

        var winner = this.SelectBest(rows, query.Operations, query.OperationStride);
        var other = winner;
        for (var i = 0; other < 0 && i < rows.Length; i++)
        {
            other = i != selected && rows[i].State == CandidateApplicability.Applicable ? i : other;
        }

        return winner == selected ? (null, null) : (ConstructionCheck.ChangedSelection, other < 0 ? null : (FunctionKoto)rows[other].Symbol!.Declaration);
    }

    // SPEC 10.5, 10.8: whether each waiting argument the call completed keeps, at the query's candidate i, the context its completion
    // used (WaitingContexts): S for a waiting callable, else the parameter Type. The structural part decides (SPEC 15.6.1): an Origin that a
    // slot which only a waiting argument gave shortened after the completion is a relation of the argument, judged after selection at its
    // final parameter Type: by its fit (JudgeSelectedCall) or, of an argument that the call erases, by its erasure (EraseArgument).
    private bool KeepsWaitingContexts(in CallEvaluation evaluation, in CallEvaluation query, int i)
    {
        var call = evaluation.Call;
        var function = (FunctionKoto)query.Evaluated[i].Symbol!.Declaration;
        var solution = this.Solution(query, i, function, query.Construction);
        for (var a = 0; a < PartCount(call); a++)
        {
            if (!evaluation.CompletedWaiting[a])
            {
                continue;
            }

            var pattern = this.ParameterOf(solution.Signature, solution.Mapping[a])!;
            var contextPattern = this.WasWaitingCallable(PartAt(call, a)) ? this.ExpectedCallSignature(function, pattern) : pattern;
            var context = contextPattern is null ? null : solution.Type(contextPattern);
            var used = evaluation.WaitingContexts[a];
            if (!ReferenceEquals(context, used) && (context is null || used is null || !this.SameStructuralPart(context, used, call, solution.View, out _)))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 7.4: a group contract's correlation at a slot that the call's inputs and fixed bindings do not establish (CheckCallShapeContracts):
    // the check with the slot's ordinal above it (Reason), the group contract (role 0), the corresponding declaration (role 1), when it is
    // another, and, where both are known, the slot's two bindings at its Type parameter, Actual then Expected as the candidate builder's
    // pair: the corresponding declaration's found (Actual), the group contract's required (Expected).
    private void RecordCorrelation(InvocationKoto call, FunctionKoto group, FunctionKoto corresponding, int slot, BoundType? left, BoundType? right)
    {
        this.candidateFacts.Add(new(ProblemFactKind.Reason, SourceRef.Of(call), (long)ConstructionCheck.AcquisitionCorrelation | ((long)slot << 8)));
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(group), 0));
        if (!ReferenceEquals(corresponding, group))
        {
            this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(corresponding), 1));
        }

        if (left is not null && right is not null)
        {
            var parameter = this.FactSite(CallOwnSlots(group)[slot]);
            this.candidateFacts.Add(new(ProblemFactKind.Actual, parameter, this.report.Keep(right)));
            this.candidateFacts.Add(new(ProblemFactKind.Expected, parameter, this.report.Keep(left)));
        }

        this.RecordSelection(call, BindingRequirement.UnprovenAcquisitionCorrelation);
    }

    // SPEC 7.4, 10.8, 23.3: a constructor check's record from its facts (Reject, RecordCorrelation): the check and a correlation's slot, the
    // two declarations labelled by the check (the second read by its role), the Note by the check, and as evidence the construction or the
    // slot with its two bindings in the group contract's order. The record has no Cause fact (RecordSelection's record), so its tail is the
    // pair, read by position.
    private void ReportConstructionCheck(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var check = (ConstructionCheck)(byte)facts[0].Value;
        var selected = (FunctionKoto)this.compilation.SyntaxOf(facts[1].Site);
        var correlation = check == ConstructionCheck.AcquisitionCorrelation;
        (string Role, Koto At, string? Label)[] related = facts[(correlation ? 2 : 3)..] is [{ Kind: ProblemFactKind.Related, Value: 1 } other, ..]
            ? [("declaration", selected, correlation ? "Group contract" : "Tentative selection"), ("declaration", this.compilation.SyntaxOf(other.Site), correlation ? "Corresponding declaration" : "Fixed-binding check")]
            : [("declaration", selected, "Tentative selection")];
        var note = check switch
        {
            ConstructionCheck.WaitingContext => "The fixed-binding check needs a different or additional waiting-argument context; the argument is never analyzed again to select another constructor (SPEC 10.8)",
            ConstructionCheck.UnprovenCandidate => "The original constructor group cannot be fully judged with the inferred construction Type fixed (SPEC 10.8)",
            ConstructionCheck.AcquisitionCorrelation => "The group contract is checked before applicability filtering; independent inputs and fixed bindings do not establish the required shared acquisition (SPEC 7.4)",
            _ => "The original constructor group, including inference-rejected candidates, no longer has the same unique Best Candidate when the construction Type is fixed (SPEC 10.8)",
        };
        object[] evidence = !correlation ? [DiagnosticTypeName(this.report.Value(facts[2]))]
            : facts[^1] is { Kind: ProblemFactKind.Expected } left
                ? [CallOwnSlots(selected)[(int)(facts[0].Value >> 8)].Identifier, DiagnosticTypeName(this.report.Value(left)), DiagnosticTypeName(this.report.Value(facts[^2]))]
                : [CallOwnSlots(selected)[(int)(facts[0].Value >> 8)].Identifier];
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: evidence, related: related, note: note, condition: problem.Condition);
    }
}
