// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<CallableCandidate> callableCandidateScratch = new();

    // SPEC 8.2, 8.4: a Type as a scope's premises make it, its associated projections normalized and in its identity class's form (ClassForm).
    internal BoundType CallableContractType(BoundType type, BindingScope scope) => this.ClassForm(this.ContractType(type, scope), scope, out _);

    private static SemanticsKind CallableReceiver(SemanticsMask mask)
        => mask == SemanticsMask.Ref ? SemanticsKind.Ref : mask == SemanticsMask.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;

    private static SemanticsKind WeakestReceiver(SemanticsKind a, SemanticsKind b)
        => a == SemanticsKind.Ref || b == SemanticsKind.Ref ? SemanticsKind.Ref : a == SemanticsKind.Uniq || b == SemanticsKind.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;

    // Whole-contract equality includes fixed Origins and alpha-equivalent per-call binders, not just the storage Type.
    private bool SameCallableSignature(BoundType a, BoundType b)
        => ReferenceEquals(a, b) || (this.IsSubtype(a, b) && this.IsSubtype(b, a));

    private bool SameProofPremise(BoundConstraint a, BoundConstraint b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a.Kind == ConstraintKind.Not && b.Kind == ConstraintKind.Not)
        {
            return this.SameProofPremise(a.Left!, b.Left!);
        }

        return a is { Kind: ConstraintKind.Callable, RequiredType: { } x } && b is { Kind: ConstraintKind.Callable, RequiredType: { } y } && a.Mask == b.Mask && ReferenceEquals(a.Subject, b.Subject) && this.SameCallableSignature(x, y);
    }

    private BoundType? SelectValueCall(InvocationKoto call, BindingScope scope, BoundType type, BoundType? expected)
    {
        var owner = this.CallableContractType(type.Kind == BoundTypeKind.Semantics ? type.Components[0] : type, scope);

        // The candidates are the callee's available Callable rows (TryCallable's), one per normalized signature with its weakest
        // receiver; a failure relates the row supplying that receiver by its use (PremiseUse: the written clause, else its scope's owner).
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(owner, scope);
        var rows = this.premiseRows.Count - start;
        var candidates = this.callableCandidateScratch.Rent(rows);
        var evaluated = this.candidateScratch.Rent(rows);
        var count = 0;
        try
        {
            for (var r = start; r < start + rows; r++)
            {
                if (this.premiseRows[r] is not { Available: true, Clause: { Kind: ConstraintKind.Callable } fact } row)
                {
                    continue;
                }

                var signature = this.CallableContractType(fact.RequiredType!, scope);
                var receiver = CallableReceiver(fact.Mask);
                var index = 0;
                while (index < count && !this.SameCallableSignature(evaluated[index].Signature.FunctionType!, signature))
                {
                    index++;
                }

                if (index == count)
                {
                    evaluated[count] = this.ValueCallRow(call, signature) with { Scope = scope.SelectionView };
                    candidates[count++] = new(receiver, row);
                }
                else if (receiver != candidates[index].Receiver && WeakestReceiver(candidates[index].Receiver, receiver) == receiver)
                {
                    candidates[index] = candidates[index] with { Receiver = receiver, Row = row };
                }
            }

            this.premiseRows.RemoveRange(start, rows);
            if (count != 1)
            {
                this.ReadIdentityLimit(call, scope, classes); // e2-7 R3.3: no candidate or several over cut rows is a negative answer
            }

            var choices = candidates.AsSpan(0, count);
            var choiceRows = evaluated.AsSpan(0, count);
            for (var a = 0; a < count; a++)
            {
                for (var b = 0; b < a; b++)
                {
                    if (candidates[a].Receiver != candidates[b].Receiver)
                    {
                        return this.FailCallableCandidates(call, scope, choices, choiceRows, BindingRequirement.ReceiverShapeMismatch);
                    }

                    var left = evaluated[a].Signature.FunctionType!.Components[0].Components;
                    var right = evaluated[b].Signature.FunctionType!.Components[0].Components;
                    for (var p = 0; p < Math.Min(left.Count, right.Count); p++)
                    {
                        if (!ReferenceEquals(left[p], right[p]) && this.ParameterShapesConflict(left[p], right[p], this.ShapeOf(left[p], scope.Owner, true), this.ShapeOf(right[p], scope.Owner, true), out var mode, out var other, out _, out _))
                        {
                            // The subject's fact first: the two modes, a byte each, and above them the position (ProblemFact.cs).
                            this.candidateFacts.Add(new(ProblemFactKind.Reason, this.FactSite(call), (long)mode | ((long)other << 8) | ((long)(p + 1) << 24)));
                            return this.FailCallableCandidates(call, scope, choices, choiceRows, BindingRequirement.ParameterShapeMismatch);
                        }
                    }
                }
            }

            if (call.Method is GenericsKoto)
            {
                return this.FailCallableCandidates(call, scope, choices, choiceRows, BindingRequirement.NoApplicableCandidate);
            }

            var unknownArgument = !this.PrepareCallArguments(call, scope, callableContext: true);
            var stride = PartCount(call) + 1;
            var operations = this.argumentOperationScratch.Rent(count * stride);
            var positionBase = this.positionOperations.Count;
            try
            {
                var applicable = 0;
                for (var i = 0; i < count; i++)
                {
                    var state = evaluated[i].ArgumentMap.Valid ? this.ProbeValueCall(call, evaluated[i].Scope!, evaluated[i].Signature.FunctionType!, expected, operations.AsSpan(i * stride, stride)) : CandidateApplicability.Inapplicable;
                    evaluated[i].CheckedFailure = this.TakeTrialChecked(call); // SPEC 10.5.1: the row's reason (R2.4).
                    evaluated[i].State = state;
                    if (state is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
                    {
                        applicable++;
                    }
                }

                if (unknownArgument && AnyArgumentsMatch(evaluated.AsSpan(0, count), []))
                {
                    return this.CompleteUntyped(call); // As at a named call (BindCallCore): only argument matching's NoApplicable is reported.
                }

                var selected = this.SelectBest(evaluated.AsSpan(0, count), operations, stride);
                if (selected >= 0)
                {
                    return this.BindValueCall(call, scope, in evaluated[selected], candidates[selected].Receiver, expected, null);
                }

                if (applicable != 0)
                {
                    var remaining = 0;
                    for (var i = 0; i < count; i++)
                    {
                        if (evaluated[i].State is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
                        {
                            evaluated[remaining] = evaluated[i];
                            candidates[remaining++] = candidates[i];
                        }
                    }

                    choices = candidates.AsSpan(0, remaining);
                    choiceRows = evaluated.AsSpan(0, remaining);
                }

                return this.FailCallableCandidates(call, scope, choices, choiceRows, applicable == 0 ? BindingRequirement.NoApplicableCandidate : BindingRequirement.Ambiguous);
            }
            finally
            {
                this.argumentOperationScratch.Return(operations, clearArray: true);
                this.positionOperations.RemoveRange(positionBase, this.positionOperations.Count - positionBase);
            }
        }
        finally
        {
            this.candidateScratch.Return(evaluated, clearArray: true);
            this.callableCandidateScratch.Return(candidates, clearArray: true);
        }
    }

    // SPEC 8.10, 10.1.1 (DECISIONS R7-M132): a value call's row for one Callable signature, its one writer: the view, the callee's
    // Function Type (FnSig.FunctionType), and the argument match, mapped once; a trial writes State and CheckedFailure.
    private EvaluatedCandidate ValueCallRow(InvocationKoto call, BoundType signature)
    {
        if (this.MeasureCallInference)
        {
            this.inferenceMappings++; // The row's mapping, as EvaluateCallCandidate counts a named candidate's.
        }

        return new(null, CandidateApplicability.Inapplicable, null, 0, ArgumentMap: MapValueCallArguments(call, signature)) { Signature = new(signature) };
    }

    // One premise candidate's trial in its row's scope, the view of the call's (SPEC 10.1 "Selection reads no Origin"); the selected signature is
    // bound in the call's own (BindValueCall).
    private CandidateApplicability ProbeValueCall(InvocationKoto call, BindingScope scope, BoundType signature, BoundType? expected, Span<BoundArgumentOperation> operations)
    {
        if (this.MeasureCallInference)
        {
            this.inferenceCandidateChecks++; // The row's trial, as TryCandidate counts a named candidate's (CallSelection.Candidates.cs:20).
        }

        operations.Clear();
        var parameters = signature.Components[0].Components;
        for (var i = 0; i < parameters.Count; i++)
        {
            // SPEC 10.5.1: each argument fits its parameter as a call argument does, a nested call or Case checked against it (FitChecked).
            var state = this.FitArgument(PartAt(call, i), parameters[i], scope, call, out var operation);
            if (state is not (CandidateApplicability.Applicable or CandidateApplicability.Waiting))
            {
                return state;
            }

            operations[i] = operation with { ParameterIndex = i };
        }

        var result = signature.Components[1];
        return expected is not null && !this.AdmitsAt(result, expected, call, scope) ? CandidateApplicability.Inapplicable : CandidateApplicability.Applicable;
    }

    // SPEC 8.10, 10.1, 10.4, 23.3: a failed Callable value call's record, after the subject's facts its caller wrote: per premise candidate
    // its use (Related, role 5, "premise candidate", located once here: PremiseUse), the Callable signature the premise states (Instance,
    // reading 1), its receiver (Reason) and its checked part where its trial left one (Checked, SPEC 10.5.1: CheckedFact). Then it is a
    // failed selection (FailWaitingSelection): its omitted header Types wait.
    private BoundType? FailCallableCandidates(InvocationKoto call, BindingScope scope, ReadOnlySpan<CallableCandidate> candidates, ReadOnlySpan<EvaluatedCandidate> rows, BindingRequirement failure)
    {
        for (var i = 0; i < candidates.Length; i++)
        {
            var at = this.FactSite(this.PremiseUse(candidates[i].Row, scope));
            this.candidateFacts.Add(new(ProblemFactKind.Related, at, 5));
            this.candidateFacts.Add(new(ProblemFactKind.Instance, at, this.report.Keep(rows[i].Signature.FunctionType!)));
            this.candidateFacts.Add(new(ProblemFactKind.Reason, at, (long)candidates[i].Receiver));
            if (rows[i].CheckedFailure is { } part)
            {
                this.candidateFacts.Add(this.CheckedFact(part));
            }
        }

        return this.FailWaitingSelection(call, failure);
    }

    // SPEC 8.10, 7.4, 10.1, 10.4: a failed Callable value call from its facts (FailCallableCandidates), each premise candidate related
    // with its receiver and signature, and its checked part (CheckedPartText); a parameter-shape conflict's position and modes from the
    // subject's Reason.
    private void ReportCallableCandidates(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var parties = 0;
        foreach (ref readonly var fact in facts)
        {
            parties += fact is { Kind: ProblemFactKind.Related, Value: 5 } ? 1 : 0;
        }

        var related = new (string Role, Koto At, string? Label)[parties];
        var shape = 0L;
        for (int i = 0, c = 0; i < facts.Length; i++)
        {
            if (facts[i] is not { Kind: ProblemFactKind.Related, Value: 5 })
            {
                shape = facts[i].Kind == ProblemFactKind.Reason ? facts[i].Value : shape; // The subject's, before the first party.
                continue;
            }

            var at = this.compilation.SyntaxOf(facts[i].Site);
            var (signature, receiver, checkedPart) = ((BoundType?)null, SemanticsKind.Ref, (string?)null);
            for (; i + 1 < facts.Length && facts[i + 1] is not { Kind: ProblemFactKind.Related, Value: 5 }; i++)
            {
                (signature, receiver) = facts[i + 1].Kind == ProblemFactKind.Instance ? (this.report.Value(facts[i + 1]), receiver)
                    : facts[i + 1].Kind == ProblemFactKind.Reason ? (signature, (SemanticsKind)facts[i + 1].Value) : (signature, receiver);
                checkedPart = facts[i + 1].Kind == ProblemFactKind.Checked ? this.CheckedPartText(facts[i + 1]) : checkedPart;
            }

            var label = $"Callable<{receiver.ToString().ToLowerInvariant()}, {DiagnosticTypeName(signature!)}>";
            related[c++] = ("candidate", at, checkedPart is null ? label : $"{label}: {checkedPart}");
        }

        if (problem.Code == DiagnosticCode.ParameterShapeMismatch_Kd)
        {
            node.ReportIn(
                store,
                problem.Requirement,
                problem.Code,
                (AcquisitionMode)(byte)shape,
                (AcquisitionMode)(byte)(shape >> 8),
                evidence: [$"position {shape >> 24} of a Callable call", "overlapping Types"],
                related: related,
                note: "All available Callable signatures must agree on acquisition before arguments exclude any candidate (SPEC 8.10, 7.4)",
                condition: problem.Condition);
        }
        else
        {
            var note = problem.Code == DiagnosticCode.ReceiverShapeMismatch_Kd ? "Distinct Callable signatures require one receiver; each signature uses its weakest declared receiver (SPEC 8.10)"
                : problem.Code == DiagnosticCode.AmbiguousBinding_Kd ? "No Callable signature is better than every other applicable signature under the ordinary argument ranking rules (SPEC 10.4)"
                : "No Callable signature applies; candidate checks use positional arguments and any fixed expected result (SPEC 8.10, 10.1)";
            node.ReportIn(store, problem.Requirement, problem.Code, evidence: problem.Code == DiagnosticCode.ReceiverShapeMismatch_Kd ? null : [parties], related: related, note: note, condition: problem.Condition);
        }
    }

    // A value call's premise candidate: its receiver and the premise row its record relates (PremiseUse); its signature and its checked
    // part (SPEC 10.5.1, FitChecked) are its row's (ValueCallRow, EvaluatedCandidate.CheckedFailure).
    private readonly record struct CallableCandidate(SemanticsKind Receiver, PremiseRow Row);
}
