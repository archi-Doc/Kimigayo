// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Argument completion (SPEC 10.5, 10.5.4, 10.2, 7.7.4, 23.1.2; DECISIONS BU-2, BU-43): the completion of a call's argument parts, an
// output of Binding.ArgumentKinds.cs. CompleteAtSelectedParameters takes each argument of the selected candidate (TakeArgument), completes its
// waiting arguments and the waiting callables at its F (TakeWaiting), republishes what its held joins await (PublishAwaiting), and
// decides a join they alone kept waiting (DecideTaken);
// CompleteArguments completes its arguments at its operations and erases a callable completed at a common Function Type (ErasePart);
// CompleteValueCallPart completes a value call's part at its one candidate's parameter Type, a waiting one (WaitsForValueCallSolve) at
// the instantiated parameter, and a resting part of a call on the split at the canonical case's open formed parameter (DECISIONS BU-240,
// Binding.OpenForm); CompleteUnselected binds on its own each part of a call that completes none, outside its consultation. The
// selection, its defaults and their re-check (SolveSelected, CheckDefaulted) stay in Binding.ArgumentKinds.cs.
public sealed partial class Binding
{
    // SPEC 10.5, 10.5.4: takes each argument first (TakeArgument, CallRelation.Taken), then completes the selected candidate's waiting
    // arguments against its Types, and the waiting callables of its Tuple and array literal arguments and of its control-flow
    // arguments' results that bind an F, `ref/F` or `uniq/F` of it, a join they alone kept waiting then decided (DecideTaken; DECISIONS
    // BU-43). A body or capture failure never retries another candidate, and an inferred result never supplies outer signature
    // evidence. Every part is completed, a failed one being its own record (SPEC 23.1.2, PLAN G418); false when one fails.
    private bool CompleteAtSelectedParameters(ref CallEvaluation evaluation, int winner, bool[] completedWaiting, BoundType?[] waitingContexts)
    {
        var call = evaluation.Call;
        var selected = (FunctionKoto)evaluation.Evaluated[winner].Symbol!.Declaration;
        var solution = this.Solution(evaluation, winner, selected, evaluation.Evaluated[winner].DeclaringType);
        var operations = evaluation.OperationsOf(winner);
        var completed = true;
        for (var i = 0; i < call.ArgumentNodes.Count; i++)
        {
            var argument = call.ArgumentNodes[i];
            var pattern = this.ParameterOf(solution.Signature, solution.Mapping[i])!;
            this.TakeArgument(argument); // SPEC 10.5.1: the call has selected; no conflict in the argument waits for it since.
            if (this.AwaitsParameterType(argument))
            {
                completedWaiting[i] = true;
                waitingContexts[i] = operations[i].ParameterType;
                completed &= this.CompleteWaitingPart(argument, pattern, solution.SlotOwner, operations[i].ParameterType, evaluation.Scope) is not null;
            }
            else
            {
                // What its join awaited before the take, as JoinFormation publishes it (AwaitingOf; DECISIONS R7-M189, R7-M197).
                var join = ControlFlowExpression(argument);
                var awaited = join is not null && this.AwaitsPosition(join);
                var taken = this.TakeWaiting(argument, pattern, solution.SlotOwner, solution);
                this.PublishAwaiting(argument); // The take bound parts of the argument's tree, taken or failed (DECISIONS R7-M189).
                completed &= taken && (!awaited || this.DecideTaken(argument, join!));
            }
        }

        return completed;
    }

    // SPEC 10.5.1 (DECISIONS BU-43, R7-M197): a call's waiting join that awaited its position (for example for the anonymous functions
    // among its results), which its call completed (TakeWaiting) and republished (PublishAwaiting), decides again: with nothing else
    // awaiting, at once with no expectation, as a join none of whose sources supplies a candidate (the sources holding them are
    // Deferred, so its Type is formed part by part and they take it), its call then fitting it as a bound argument; otherwise under its
    // call's argument probe, where its one formation fails it at once when those functions, now typed parts, conflict, and else it waits
    // for its call again. False when it fails, on which the call rests.
    private bool DecideTaken(Koto argument, Koto join)
    {
        if (this.WaitingResult(join) is null)
        {
            return true;
        }

        return this.AwaitsPosition(join)
            ? this.BindIndependentArgument(argument, this.ConstraintScope(join)) is not null || this.WaitingResult(join) is not null
            : this.BindNode(join, this.ConstraintScope(join), null) is not null;
    }

    // SPEC 10.5: a waiting part at F, `ref/F` or `uniq/F`: an anonymous function with the fixed expected call signature S (`context`), a
    // reference selected by S, or without S a value only when it needs none (FailUnfixedReference otherwise); any other at its Type.
    private BoundType? CompleteWaitingPart(Koto part, BoundType pattern, Koto owner, BoundType? context, BindingScope scope)
    {
        var concrete = CallableSlotType(pattern, owner) is not null;
        var node = KotoHelper.UnwrapParentheses(part);
        var kind = this.KindOf(part);
        if (concrete && kind == PartKind.Function && node is FunctionKoto closure)
        {
            return this.BindClosureArgument(part, closure, scope, context);
        }

        if (!concrete || kind != PartKind.Reference)
        {
            return this.BindNode(part, scope, context);
        }

        return context is { } signature
            ? this.BindFunctionReference(part, node.BoundSymbol!, signature, scope, erase: false) : this.BindFunctionItem(part, node.BoundSymbol!, scope);
    }

    // SPEC 10.5, 10.2: completes the selected candidate's arguments at its operations: a part still unbound is bound at its parameter's
    // Type, and a Closure or Function Item the candidate erases is converted to the common Function Type. Every part is completed; false
    // when one fails. Every failing part is reported, since the call rests on it and another candidate is never selected.
    private bool CompleteArguments(InvocationKoto call, BindingScope scope, Span<BoundArgumentOperation> operations)
    {
        var completed = true;
        for (var i = 0; i < call.ArgumentNodes.Count; i++)
        {
            var argument = call.ArgumentNodes[i];
            if (this.PropagateBound(argument, operations[i].ParameterType) is null)
            {
                if (this.RecordsFacts && !this.synthesizedCalls.ContainsKey(call))
                {
                    // Selection wrote the call's operations (the receiver's last), and this argument's header may state their Borrows'
                    // atoms: formed before it binds (Binding.RawOrigins.Borrows). A synthesized call's plan is its consumer's to commit
                    // (it may replace it: a requirement's witness, BindSelectedRequirement), so its consumer's node forms it.
                    this.CallBorrows(this.borrows, operations[call.ArgumentNodes.Count], operations[..call.ArgumentNodes.Count]);
                }

                this.RequireType(argument, scope, operations[i].SourceType ?? operations[i].ParameterType);
                if (argument.BindingState != BindingState.Resolved)
                {
                    completed = false;
                    continue;
                }

                operations[i] = operations[i] with { SourceType = this.ArgumentTypeAt(argument) };
            }
            else if (argument.BoundType is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } closureType &&
                operations[i].ParameterType is { Kind: BoundTypeKind.Function } erasedType && operations[i].Adaptation == ArgumentAdaptation.Erasure)
            {
                completed &= this.ErasePart(argument, closureType, erasedType);
                operations[i] = operations[i] with { SourceType = erasedType };
            }
        }

        return completed;
    }

    // SPEC 7.7.4, 10.5: a Closure or Function Item part completed at a common Function Type is converted to it; its signature, Shared
    // receiver and Owned environment are judged here, after selection, and a failure is the part's own record, an environment that is
    // not Owned the Constraint record and a receiver that is not Shared a Type mismatch (SPEC 23.1.2).
    private bool ErasePart(Koto part, BoundType actual, BoundType erased)
    {
        if (!this.ErasesToFunction(part, actual, erased))
        {
            // Transitional, R7-E5 (D-924; B's E3a-2 ruling): the erasure recorded its failed Origin condition, Owned part or limit at the
            // part (ErasesToFunction), so a mismatch here is that conversion's second record; the part keeps its first failure, as a Fail
            // does, until R7-E5's per-problem inputs (CallableOriginForwardingTest's erasure rows; probes g1-g3).
            if (this.RecordedFailure(part) != BindingFailure.None)
            {
                this.Fail(part, BindingFailure.TypeMismatch);
                return false;
            }

            this.RecordMismatch(part, part, actual, erased, default);
            return false;
        }

        part.ErasedFunctionType = erased;
        return true;
    }

    // SPEC 10.5.1, 10.5.4, 7.7.4, 15.6.4 step 2 (PLAN G494): whether a value call's prepared part waits for the call's solve, to be completed
    // at its instantiated parameter, as a named call completes its waiting parts and erasures after selection (CompleteAtSelectedParameters,
    // CompleteArguments): every part CompleteValueCallPart binds at its parameter or erases there. A Literal is no Type evidence (SPEC
    // 10.5.1; `null` takes any Origin, SPEC 5.7, PLAN G584); the temporary's bound is AddTemporaryBound's. An aggregate or a join its call
    // classifies is the solve's evidence only by its typed parts' rows (PLAN G504, SolveValueCallOrigins).
    private bool WaitsForValueCallSolve(Koto part, BoundType parameter) => this.KindOf(part) switch
    {
        PartKind.Typed => part.BoundType is not { } typed ||
            (typed.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && parameter.Kind == BoundTypeKind.Function),
        _ => true,
    };

    // SPEC 12.5.2, 10.5.1, 10.1.1 (D1): a value call's part, classified as a named call's is (PrepareArgument, by its caller, which
    // composes its rows in between) and completed at its known parameter Type with no selection probe, since a value call has one
    // candidate: a Typed part keeps its own Type, which the call adapts; every other part is bound at the parameter Type, a Literal at
    // its literal input Type. A part that waits for the solve (WaitsForValueCallSolve) is completed at its instantiated parameter. Null
    // when it fails.
    private BoundType? CompleteValueCallPart(Koto part, BoundType parameter, BindingScope scope)
    {
        if (this.KindOf(part) != PartKind.Typed || part.BoundType is not { } typed)
        {
            return this.BindNode(part, scope, this.Materialization(part, parameter, scope) ?? parameter);
        }

        // SPEC 7.7.4, 10.5, 10.7 (PLAN G494, DECISIONS BU-107): a Closure or Function Item completed at a Function Type is converted to
        // it, as after a named call's selection (ErasePart). Its erasure is decided once, here, by ErasesToFunction under the use's
        // premises; a failed one keeps its own Type and its published outcome, from which the call's fit records it (RecordMismatch).
        if (typed.Kind is not (BoundTypeKind.Closure or BoundTypeKind.FunctionItem) || parameter.Kind != BoundTypeKind.Function ||
            !this.ErasesToFunction(part, typed, parameter))
        {
            return typed;
        }

        part.ErasedFunctionType = parameter;
        return parameter;
    }

    // SPEC 23.1.2, 10.1 (DECISIONS U4b): a call that ends unresolved, with no selected candidate or one that failed before completing
    // its arguments, binds each argument part still unbound on its own under the argument probe, so that the part's own problems are
    // reported once and none that only the missing expectation causes: a control-flow part's literal sources and its source calls that
    // would wait stay unbound, and the parts of a literal (LiteralPart), a contextual Case and a waiting nested call are completed
    // alike, as is a Typed part no preparation reached (after a value call's or a construction's stop). The call was decided before and
    // reads no result of these parts, so they are bound with its consultation suspended: none is its prerequisite, and its own record
    // (a failed callee's) stays direct. A control-flow part already bound in this pass is not bound again. An anonymous function's body
    // is checked by Binding.Closures, unpublished and undecided (CheckUnselectedClosure, with the innermost call whose argument it is;
    // PLAN R1e); no candidate is selected again (SPEC 10.1); a deferred call is completed by its outer call.
    private BoundType? CompleteUnselected(InvocationKoto call, BindingScope scope, BoundType? type)
    {
        if (type is not null || this.IsCheckedCall(call))
        {
            return type;
        }

        var consultation = this.SuspendConsultation();
        try
        {
            for (var i = 0; i < call.ArgumentNodes.Count; i++)
            {
                this.CompleteUnselectedPart(call.ArgumentNodes[i], call, scope);
            }
        }
        finally
        {
            this.ResumeConsultation(consultation);
        }

        return type;
    }

    // SPEC 23.1.2, 10.5.1, 8.15.2 (DECISIONS BU-240 with rule W; G812 rulings 124, 126, 128, 132; ArgFlow rulings 153, 164): an argument
    // of a call on the split that fails in every case of the bindings it reads, always at the same part awaiting its call (a named Call
    // or a contextual Case), is completed whole at the parameter the canonical case formed for it (each binding at its first admitted
    // Semantics), as the closed path completes an argument (CompleteValueCallPart), outside the probes and outside the call's
    // consultation: the waiting part fails as that run found, and each part failing there is its own record, the canonical case's (a
    // part failing only in another case gets none: BU-240's canonical completion, PLAN G886). The call rests on the waiting part unless
    // it fails by itself (BindValueCallOnSplit). Every other deferred call stays completed by its outer call (CompleteUnselectedPart):
    // what only the missing expectation causes is dependent.
    private void CompleteFailedPart(Koto argument, BoundType parameter, BindingScope scope)
    {
        var consultation = this.SuspendConsultation();
        var probes = (this.argumentProbe, this.nestedOperandProbe);
        (this.argumentProbe, this.nestedOperandProbe) = (null, null);
        _ = this.CompleteValueCallPart(argument, parameter, scope);
        (this.argumentProbe, this.nestedOperandProbe) = probes;
        this.ResumeConsultation(consultation);
    }

    private void CompleteUnselectedPart(Koto part, InvocationKoto call, BindingScope scope)
    {
        var node = KotoHelper.UnwrapParentheses(part);
        if (node.BoundType is not null)
        {
            return;
        }

        if (ControlFlowExpression(node) is { } flow)
        {
            if (!this.resultContexts.ContainsKey(flow))
            {
                this.BindIndependentArgument(node, scope); // Not yet bound in this pass: a Literal or waiting part.
            }

            if (this.KindOf(node) == PartKind.Join)
            {
                this.CompleteJoinResults(flow, call, scope);
            }

            if (this.resultContexts.ContainsKey(flow))
            {
                this.ReportHeldConflicts(flow); // Rule W: a held join's own Conflict is reported; nothing rests on it.
            }

            return;
        }

        // Unprepared, as a waiting Case's payload is: bound on its own; a nested call that defers under the probe is completed below.
        if (ClassifyPart(part) == PartKind.Typed && part.BindingState == BindingState.Unvisited && this.BindIndependentArgument(part, scope) is not null)
        {
            return;
        }

        if (this.KindOf(node) == PartKind.Function)
        {
            this.CheckUnselectedClosure((FunctionKoto)PartCore(node), call, scope);
            return;
        }

        for (int i = 0, count = LiteralPartCount(node); i < count; i++)
        {
            this.CompleteUnselectedPart(LiteralPart(node, i, out _), call, scope);
        }

        if (node is InvocationKoto nested && (this.KindOf(node) == PartKind.Case || this.WasDeferred(nested)))
        {
            for (var i = 0; i < nested.ArgumentNodes.Count; i++)
            {
                this.CompleteUnselectedPart(nested.ArgumentNodes[i], nested, scope);
            }
        }
    }

    // SPEC 23.1.2: each result of a Join a call completes none of, completed as an argument part is (CompleteUnselectedPart): a
    // literal's parts (LiteralPart), and a waiting Case's payloads bound alone, at any depth (U1.6 fix C: n13b's
    // `(.Some(undefinedName), 3)`).
    private void CompleteJoinResults(Koto join, InvocationKoto call, BindingScope scope)
    {
        var start = this.positionParts.Count;
        this.AddResults(join);
        for (var i = start; i < this.positionParts.Count; i++)
        {
            this.CompleteUnselectedPart(this.positionParts[i], call, scope);
        }

        this.ClosePosition(start);
    }
}
