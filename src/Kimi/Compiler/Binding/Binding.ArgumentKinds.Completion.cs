// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Argument completion (SPEC 10.5, 10.5.4, 10.2, 7.7.4, 23.1.2; DECISIONS BU-2, BU-43): the completion of a call's argument parts, an
// output of Binding.ArgumentKinds.cs. CompleteAtSelectedParameters takes each argument of the selected candidate (TakeArgument), completes its
// waiting arguments and the waiting callables at its F (TakeWaiting), and judges a join that awaited them again (DecideTaken);
// CompleteArguments completes its arguments at its operations and erases a callable completed at a common Function Type (ErasePart);
// CompleteValueCallPart completes a value call's part at its one candidate's parameter Type, a waiting one (WaitsForValueCallSolve) at
// the instantiated parameter, and a resting part of a call on the split at the canonical case's open formed parameter (DECISIONS BU-240,
// Binding.OpenForm); CompleteUnselected binds on its own each part of a call that completes none, outside its site. The
// selection, its defaults and their re-check (SolveSelected, CheckDefaulted) stay in Binding.ArgumentKinds.cs.
public sealed partial class Binding
{
    // SPEC 10.5, 10.5.4: takes each argument first (TakeArgument, CallRelation.Taken), then completes the selected candidate's waiting
    // arguments against its Types, and the waiting callables of its Tuple and array literal arguments and of its control-flow
    // arguments' results that bind an F, `ref/F` or `uniq/F` of it, a join that awaited them then judged again (DecideTaken; DECISIONS
    // BU-43). A body or capture failure never retries another candidate, and an inferred result never supplies outer signature
    // evidence. Every part is completed, a failed one being its own record (SPEC 23.1.2, PLAN G418); false when one fails.
    private bool CompleteAtSelectedParameters(ref CallEvaluation evaluation, int winner, bool[] completedWaiting, BoundType?[] waitingContexts)
    {
        var call = evaluation.Call;
        var selected = (FunctionKoto)evaluation.Evaluated[winner].Symbol!.Declaration;
        var solution = this.Solution(evaluation, winner, selected, evaluation.Evaluated[winner].DeclaringType);
        var operations = evaluation.OperationsOf(winner);
        var completed = true;
        for (var i = 0; i < PartCount(call); i++)
        {
            var argument = PartAt(call, i);
            var pattern = this.ParameterOf(solution.Signature, solution.Mapping[i])!;
            this.TakeArgument(argument); // SPEC 10.5.1: the call has selected; no conflict in the argument waits for it since.
            if (this.AwaitsParameterType(argument))
            {
                completedWaiting[i] = true;
                waitingContexts[i] = operations[i].ParameterType;
                completed &= this.CompleteWaitingPart(argument.Node!, pattern, solution.SlotOwner, operations[i].ParameterType, evaluation.Scope) is not null;
            }
            else
            {
                // What its join awaited before the take; one that awaited nothing waits for its parameter Type alone (DecideTaken).
                var join = ControlFlowExpression(argument);
                var awaited = join is not null && this.AwaitsPosition(join);
                var taken = this.TakeWaiting(argument, pattern, solution.SlotOwner, solution);
                completed &= taken && (!awaited || this.DecideTaken(argument.Node!, join!));
            }
        }

        return completed;
    }

    // SPEC 14.9.2 steps 1 and 4, 10.5.1, 3.2.1 (DECISIONS BU-43, R7-M197): a call's waiting join that awaited its position (for example
    // for the anonymous functions among its results), whose callables its call took (TakeWaiting), is judged again under the call's
    // argument probe. A conflict among its sources, now typed parts, is its own record; else it waits for the parameter Type that the
    // re-trial completes, at which the call binds it, and is never decided as a root. False when it fails, on which the call rests.
    private bool DecideTaken(Koto argument, Koto join)
        => this.WaitingResult(join) is null || this.BindIndependentArgument(argument, this.ConstraintScope(join)) is not null ||
            this.WaitingResult(join) is not null;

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
            ? this.BindFunctionReference(part, HirTables.Symbol(node)!, signature, scope, erase: false) : this.BindFunctionItem(part, HirTables.Symbol(node)!, scope);
    }

    // SPEC 10.5, 10.2: completes the selected candidate's arguments at its operations: a part still unbound is bound at its parameter's
    // Type, and a Closure or Function Item the candidate erases is converted to the common Function Type (a join taken through its sources
    // was erased at them, so its operation's source is a Function Type). Every part is completed; false when one fails. Every failing part
    // is reported, since the call rests on it and another candidate is never selected.
    private bool CompleteArguments(InvocationKoto call, BindingScope scope, Span<BoundArgumentOperation> operations)
    {
        var completed = true;
        for (var i = 0; i < PartCount(call); i++)
        {
            var argument = PartAt(call, i);
            var own = this.PropagateBound(argument, operations[i].ParameterType);
            if (own is null)
            {
                this.RequireType(argument.Node!, scope, operations[i].SourceType ?? operations[i].ParameterType);
                if (HirTables.State(argument.Node!) != BindingState.Resolved)
                {
                    completed = false;
                    continue;
                }

                operations[i] = operations[i] with { SourceType = this.ArgumentTypeAt(argument) };
            }
            else if (operations[i] is { Adaptation: ArgumentAdaptation.Erasure, SourceType: not { Kind: BoundTypeKind.Function }, ParameterType: { Kind: BoundTypeKind.Function } erased })
            {
                completed &= this.EraseArgument(argument.Node!, erased);
                operations[i] = operations[i] with { SourceType = erased };
            }
            else if (operations[i].ValueAtParameter && !ReferenceEquals(own, BoundType.Never) && (this.TakesPremise(call, scope) || this.WritesOwnerLayer(call, scope)))
            {
                // SPEC 15.6.1: a composite literal that its operation bound before its call is judged by its own Type (JudgeCallFit). A premise's parameter names the scope's own Origins.
                // TEMPORARY condition (PLAN G2467, G3250): a declared conformance's names the receiver's, which nothing opens yet, so the relation is asked only where a layer is written;
                // Q-1589 opens them and asks it of every such literal, so the whole condition goes with it.
                operations[i] = operations[i] with { AdaptedType = operations[i].Kind == ArgumentOperationKind.Borrow ? this.TemporaryBorrow(argument.Node!, own) : own };
            }
        }

        return completed;
    }

    // Whether a premise of `scope` supplies the requirement that the operator call `call` is pinned to (SPEC 13.3.4), and no declared conformance.
    private bool TakesPremise(InvocationKoto call, BindingScope scope)
    {
        if (HirTables.CallStorage(call)?.Pin?.Requirements is not { } group)
        {
            return false;
        }

        var start = this.premiseRows.Count;
        this.PremiseRows(group.Self, scope, this.premiseRows);
        var found = false;
        for (var i = start; !found && i < this.premiseRows.Count; i++)
        {
            found = this.premiseRows[i] is { Alias: false, Available: true, Symbol: { } contract } && ReferenceEquals(contract, group.Contracts[0]);
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        return found;
    }

    // Whether an operand of `call`, or a part of its literal, has a Type written with a layer that `scope` reads as its target (ReadLayers); a literal's own Type keeps none.
    private bool WritesOwnerLayer(InvocationKoto call, BindingScope scope)
    {
        for (var i = 0; i < PartCount(call); i++)
        {
            if (PartAt(call, i).Node is { } node && this.WritesOwnerLayer(node, scope))
            {
                return true;
            }
        }

        return false;
    }

    private bool WritesOwnerLayer(Koto node, BindingScope scope)
    {
        var written = HirTables.TypeOf(node) is { } type && !ReferenceEquals(this.ReadLayers(type, scope), type);
        var part = KotoHelper.UnwrapParentheses(node);
        var children = written || LiteralPartCount(part) < 0 ? 0 : IndexedChildren(part);
        for (var i = 0; !written && i < children; i++)
        {
            var start = this.positionParts.Count;
            this.AddIndexedChild(part, i);
            for (var j = start; !written && j < this.positionParts.Count; j++)
            {
                written = this.positionParts[j].Node is { } child && this.WritesOwnerLayer(child, scope);
            }

            this.ClosePosition(start);
        }

        return written;
    }

    // An argument that its selected operation erases, at that operation's Type and at the node that keeps the callable's own Type: the
    // argument, else its core. The completion of a waiting core (CompleteWaitingPart) gave its groups the Function Type of its context,
    // which a slot solved later may have changed in an Origin (KeepsWaitingContexts), so they take this one.
    private bool EraseArgument(Koto argument, BoundType erased)
    {
        var node = HirTables.TypeOf(argument) is { Kind: BoundTypeKind.Function } ? KotoHelper.UnwrapParentheses(argument) : argument;
        if (HirTables.TypeOf(node) is not { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } callable)
        {
            throw new InvalidOperationException("An erased argument is a Closure or a Function Item (InternalInvariant).");
        }

        for (var group = argument; !ReferenceEquals(group, node); group = ((ParenthesizedKoto)group).Operand)
        {
            Complete(group, erased);
        }

        return this.ErasePart(node, callable, erased);
    }

    // SPEC 7.7.4, 10.5: a Closure or Function Item part completed at a common Function Type, or the Item that a reference selected there
    // (BindRequirementItem, BindFunctionReference), is converted to it; its signature, Shared receiver and Owned environment are judged
    // here, after selection, and a failure is the part's own record, an environment that is not Owned the Constraint record and a receiver
    // that is not Shared a Type mismatch (SPEC 23.1.2).
    private bool ErasePart(Koto part, BoundType actual, BoundType erased)
    {
        if (!this.ErasesToFunction(part, actual, erased, out var failure))
        {
            // The erasure recorded its failed Origin condition, Owned part or limit at the part (ErasesToFunction), so a mismatch here is
            // that conversion's second record (CallableOriginForwardingTest's erasure rows; probes g1-g3).
            if (!this.KeepsFirst(part))
            {
                this.FailMismatch(part, part, actual, erased, failure); // The erasure's published failure (DecideErasure; OE-419).
            }

            return false;
        }

        HirTables.WriteErasedType(part, erased);
        return true;
    }

    // SPEC 10.5.1, 10.5.4, 7.7.4, 15.6.4 step 2 (PLAN G494): whether a value call's prepared part waits for the call's solve, to be completed
    // at its instantiated parameter, as a named call completes its waiting parts and erasures after selection (CompleteAtSelectedParameters,
    // CompleteArguments): every part that CompleteValueCallPart binds at its parameter, erases there or lets take its position's Type
    // there (TakesPosition; PLAN G2058). A Literal is no Type evidence (SPEC 10.5.1; `null` takes any Origin, SPEC 5.7, PLAN G584); the
    // temporary's bound is AddTemporaryBound's. An aggregate or a join its call classifies is the solve's evidence only by its typed parts'
    // rows, read whether or not they wait (PLAN G504, G2058, SolveValueCallOrigins): the first pass is this predicate's one reader.
    private bool WaitsForValueCallSolve(Koto part, BoundType parameter) => this.KindOf(part) switch
    {
        PartKind.Typed => HirTables.TypeOf(part) is not { } typed || this.TakesPosition(part, parameter) ||
            (typed.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && parameter.Kind == BoundTypeKind.Function),
        _ => true,
    };

    // SPEC 12.5.2, 10.5.1, 10.1.1 (D1): a value call's part, classified as a named call's is (PrepareArgument, by its caller, which
    // composes its rows in between) and completed at its known parameter Type with no selection probe, since a value call has one
    // candidate: a Typed part keeps its own Type, which the call adapts, unless it takes the parameter Type (PropagateBound, as a named
    // call's CompleteArguments); every other part is bound at the parameter Type, a Literal at its literal input Type. A part that waits
    // for the solve (WaitsForValueCallSolve) is completed at its instantiated parameter on the unsplit path; a split call
    // (BindValueCallOnSplit) completes at its formed parameter and always fails, so the view rests (BU-102 in an incomplete compilation).
    // Null when it fails.
    private BoundType? CompleteValueCallPart(Koto part, BoundType parameter, BindingScope scope)
    {
        if (this.KindOf(part) != PartKind.Typed || HirTables.TypeOf(part) is not { } typed)
        {
            return this.BindNode(part, scope, this.Materialization(part, parameter, scope) ?? parameter);
        }

        // SPEC 7.7.4, 10.5, 10.7 (PLAN G494, DECISIONS BU-107): a Closure or Function Item completed at a Function Type is converted to
        // it, as after a named call's selection (ErasePart). Its erasure is decided once, here, by ErasesToFunction under the use's
        // premises; a failed one keeps its own Type and its published outcome, from which the call's fit records it (RecordMismatch).
        if (typed.Kind is not (BoundTypeKind.Closure or BoundTypeKind.FunctionItem) || parameter.Kind != BoundTypeKind.Function ||
            !this.ErasesToFunction(part, typed, parameter, out _))
        {
            return this.PropagateBound(part, parameter);
        }

        HirTables.WriteErasedType(part, parameter);
        return parameter;
    }

    // SPEC 23.1.2, 10.1 (DECISIONS U4b): a call that ends unresolved, with no selected candidate or one that failed before completing
    // its arguments, binds each argument part still unbound on its own under the argument probe, so that the part's own problems are
    // reported once and none that only the missing expectation causes: a control-flow part's literal sources and its source calls that
    // would wait stay unbound, and the parts of a literal (LiteralPart), a contextual Case and a waiting nested call are completed
    // alike, as is a Typed part no preparation reached (after a value call's or a construction's stop). The call was decided before and
    // reads no result of these parts, so they are bound with its site suspended: none is its prerequisite, and its own record
    // (a failed callee's) stays direct. A control-flow part already bound in this pass is not bound again. An anonymous function's body
    // is checked by Binding.Closures, unpublished and undecided (CheckUnselectedClosure, with the innermost call whose argument it is;
    // PLAN R1e); no candidate is selected again (SPEC 10.1); a deferred call is completed by its outer call.
    private BoundType? CompleteUnselected(InvocationKoto call, BindingScope scope, BoundType? type)
    {
        if (type is not null || this.IsCheckedCall(call))
        {
            return type;
        }

        var outer = this.SuspendSite();
        try
        {
            for (var i = 0; i < PartCount(call); i++)
            {
                this.CompleteUnselectedPart(PartAt(call, i), call, scope);
            }
        }
        finally
        {
            this.EndSite(outer);
        }

        return type;
    }

    // SPEC 23.1.2, 10.5.1, 8.15.2 (DECISIONS BU-240 with rule W; G812 rulings 124, 126, 128, 132; ArgFlow rulings 153, 164): an argument
    // of a call on the split that fails in every case of the bindings it reads, always at the same part awaiting its call (a named Call
    // or a contextual Case), is completed whole at the parameter the canonical case formed for it (each binding at its first admitted
    // Semantics), as the closed path completes an argument (CompleteValueCallPart), outside the probes and outside the call's
    // site: the waiting part fails as that run found, and each part failing there is its own record, the canonical case's (a
    // part failing only in another case gets none: BU-240's canonical completion, PLAN G886). The call rests on the waiting part unless
    // it fails by itself (BindValueCallOnSplit). Every other deferred call stays completed by its outer call (CompleteUnselectedPart):
    // what only the missing expectation causes is dependent.
    private void CompleteFailedPart(Koto argument, BoundType parameter, BindingScope scope)
    {
        var outer = this.SuspendSite();
        var probe = this.argumentProbe;
        this.argumentProbe = null;
        _ = this.CompleteValueCallPart(argument, parameter, scope);
        this.argumentProbe = probe;
        this.EndSite(outer);
    }

    private void CompleteUnselectedPart(Koto part, InvocationKoto call, BindingScope scope)
    {
        var node = KotoHelper.UnwrapParentheses(part);
        if (HirTables.TypeOf(node) is not null)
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
        if (ClassifyPart(part) == PartKind.Typed && HirTables.State(part) == BindingState.Unvisited && this.BindIndependentArgument(part, scope) is not null)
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

        // An operation whose operands wait (IsOperation) holds them as a waiting nested call its arguments.
        if (IsOperation(node) && this.WasDeferred(node))
        {
            var (first, second) = OperandsOf(node);
            foreach (var operand in (ReadOnlySpan<Koto?>)[first, second])
            {
                if (operand is not null)
                {
                    this.CompleteUnselectedPart(operand, call, scope);
                }
            }
        }

        if (node is InvocationKoto nested && (this.KindOf(node) == PartKind.Case || this.WasDeferred(nested)))
        {
            for (var i = 0; i < PartCount(nested); i++)
            {
                this.CompleteUnselectedPart(PartAt(nested, i), nested, scope);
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
