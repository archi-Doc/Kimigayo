// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<CallableCandidate> callableCandidateScratch = new();

    // G812 ruling 132: what a value call's split check found at each argument (from the check's own start in the list): whether it
    // was prepared (one that failed there is rule W's wildcard), the parameter a run formed for it and whether that run read a split
    // layer (a binding of a search, or a formation that formed none); then the judgment, whether it fails in every case of what it
    // reads, and at which waiting part (none: a misfit, the call's own record), a failed part's parameter being the canonical case's.
    private readonly List<SplitPart> splitParts = [];

    // DECISIONS BU-240 with rule W (G812 rulings 123-132; temporary with the search): of a value call's split check, the part awaiting
    // its call (a named Call, a contextual Case or a Case construction) that failed the current part of a run, with the parameter the
    // run formed for its argument (runWaiting, RunFitFails); the current run's failure, the part (an argument's index, the result's after
    // them, -1 the call's argument count) with that waiting part, none for a misfit (runFailure, ItemPartFails); and the failure of the search's
    // first run, the canonical case (each binding at its first admitted Semantics, the combination the first run takes whatever order
    // later runs take; ruling 130), with whether every failing run failed at that same part and waiting part (splitFailure,
    // FoldRunFailure; null before the first run).
    private (Koto? Part, BoundType? Parameter) runWaiting;
    private (int Part, Koto? Waiting, BoundType? Parameter) runFailure;
    private (int Part, Koto? Waiting, BoundType? Parameter, bool Same)? splitFailure;

    // DECISIONS BU-240 (G812 ruling 139): the first run's selection of a named call's split check (SelectionOnSplit; null before it).
    private ProbedSelection? canonicalSelection;

    // DECISIONS BU-240 (G812 ruling 158): the one walk that unmarks a completed split part's published Types (CompleteOnSplit), kept.
    private OpenMarkRemover? openMarkRemover;

    // The one walk that gathers the causes of a split call's limit (EndOnSplit), kept.
    private CallCauses? callCauses;

    // SPEC 8.2, 8.4: a Type as a comparison in a scope takes it: its associated projections normalized and its owner layers read (ComparedType),
    // in its identity class's form (ClassForm). A value's Type keeps the layers (ValueForm).
    internal BoundType CallableContractType(BoundType type, BindingScope scope) => this.ClassForm(this.ComparedType(type, scope), scope, out _);

    private static SemanticsKind CallableReceiver(SemanticsMask mask)
        => mask == SemanticsMask.Ref ? SemanticsKind.Ref : mask == SemanticsMask.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;

    private static SemanticsKind WeakestReceiver(SemanticsKind a, SemanticsKind b)
        => a == SemanticsKind.Ref || b == SemanticsKind.Ref ? SemanticsKind.Ref : a == SemanticsKind.Uniq || b == SemanticsKind.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;

    // SPEC 8.10: two Callable rows' signatures are compared as they meet (InOneForm).
    private bool SameRowSignature(BoundType a, BoundType b, BindingScope scope)
        => this.InOneForm(a, b, scope) is var (left, right) && this.SameCallableSignature(left, right);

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
        var classes = this.FirstRows(owner, scope, this.premiseRows);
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

                var signature = this.ValueForm(fact.RequiredType!, scope);
                var receiver = CallableReceiver(fact.Mask);
                var index = 0;
                while (index < count && !this.SameRowSignature(evaluated[index].Signature.FunctionType!, signature, scope))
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

    // DECISIONS BU-240 with rule W (BU-79; C-359 C1; G812 rulings 123-132; temporary, PLAN G886): a value call whose callee signature (a
    // Function Item's) formed a Type no binding represents. Its binder is fixed before any evidence, so the call is probed in each
    // combination of split cases (RestsOnSplitCases, ItemCallFails), an argument that failed its preparation being rule W's
    // wildcard, and each part is then judged as the unsplit path (BindValueCall) judges it, every failing part keeping its record
    // (SPEC 23.1.2; ruling 132):
    // - where the call fails in every combination, each part from the canonical case's first failing one on is judged in every case
    //   of the bindings it reads: the search's verdict where every run failed there, else the part's own search (JudgeSplitPart);
    //   one that fails so is a misfit, the call's own record, or fails at a waiting Call or Case, its argument then completed whole
    //   at the canonical case's parameter as the unsplit path completes an argument, where each part failing there is its own record
    //   (CompleteFailedPart); the parts before it passed that case, and the result is judged only where it failed first (a call that
    //   forms no result checks none: BindValueCall);
    // - a part whose parameter reads no split layer is completed at it as the unsplit path completes it (CompleteValueCallPart): its
    //   check rests on nothing, so an anonymous function's body is judged; any other part that fails in no case and awaits the call is
    //   completed the same way at the canonical case's open formed parameter (CompletePartOnSplit, OpenForm), where every check that
    //   reads a position a split binding decides rests;
    // - the call then fails by itself on a misfit, or where it fails in every combination with no part failing so; else it rests on
    //   a failed part (rule W), else on the split (one located Unsupported_Kd, O-332 (a); EndOnSplit).
    private BoundType? BindValueCallOnSplit(InvocationKoto call, BindingScope scope, BoundType callee, BoundType? expected, int mark)
    {
        if (call.Method is GenericsKoto || this.CalledThrough(callee, scope) is not { Kind: BoundTypeKind.FunctionItem, Symbol.Declaration: FunctionKoto } item)
        {
            return this.RecordPending(call, BindingRequirement.Unsupported, []);
        }

        var count = PartCount(call);
        var parts = this.splitParts.Count;
        for (var i = 0; i < count; i++)
        {
            this.splitParts.Add(new(this.PrepareArgument(PartAt(call, i), scope, default, callableContext: true), null, true, false, null));
        }

        for (var i = 0; i < count; i++)
        {
            this.PrepareWaitingCases(PartAt(call, i), scope); // A run binds nothing (G812 ruling 123).
        }

        var (positionBase, enclosing) = (this.positionOperations.Count, this.splitFailure);
        try
        {
            this.splitFailure = null;
            var rests = this.RestsOnSplitCases(
                mark,
                (call, scope, item, expected, parts),
                static (binding, check) => binding.FoldRunFailure(binding.ItemCallFails(check.call, check.scope, check.item, check.expected, check.parts)));
            var canonical = this.splitFailure.GetValueOrDefault((-1, null, null, false));
            var (own, found) = (!rests && canonical.Part < 0, false);
            for (var i = rests ? -1 : canonical.Part; i >= 0 && (i < count || i == canonical.Part); i++)
            {
                var (fails, waiting, parameter) = i == canonical.Part && canonical.Same ? (true, canonical.Waiting, canonical.Parameter)
                    : this.JudgeSplitPart((call, scope, item, expected, parts, i), static (binding, c) => binding.ItemPartFails(c.call, c.scope, c.item, c.expected, c.parts, c.i));
                (own, found) = (own || (fails && waiting is null), found || fails);
                if (fails && i < count)
                {
                    this.splitParts[parts + i] = this.splitParts[parts + i] with { Fails = true, Waiting = waiting, Parameter = parameter };
                }
            }

            Koto? failed = null;
            for (var i = 0; i < count; i++)
            {
                var part = this.splitParts[parts + i];
                if (part is { Fails: true, Waiting: { } waiting })
                {
                    this.CompleteFailedPart(PartAt(call, i).Node!, part.Parameter!, scope);
                    failed ??= waiting;
                }
                else if (part is { Fails: false, Prepared: true } && this.CompletePartOnSplit(call, part, item, scope, i) is { } completed)
                {
                    failed ??= completed;
                }
            }

            return own || (!rests && !found) ? this.Record(call, BindingRequirement.NoApplicableCandidate, [])
                : this.EndOnSplit(call, failed);
        }
        finally
        {
            this.positionOperations.RemoveRange(positionBase, this.positionOperations.Count - positionBase);
            this.splitParts.RemoveRange(parts, this.splitParts.Count - parts);
            this.splitFailure = enclosing;
        }
    }

    // DECISIONS BU-240 (rule W, SPEC 23.1.2): how a split call that does not fail by itself ends: resting on `failed`, the part that failed, else at
    // its one located limit. What a part owes (SPEC 10.1) is judged at Final (RequireCallVerdicts), and the limit reads each part, so it names the calls
    // of its parts as its causes (Cause): it is derived where one of them fails.
    private BoundType? EndOnSplit(InvocationKoto call, Koto? failed)
    {
        if (failed is not null && this.FailureReported(failed))
        {
            return this.CompleteDependent(call, failed);
        }

        return (this.callCauses ??= new(this)).Record(call);
    }

    // G812 rulings 132, 136, 143: a part of a value call on the split that fails in no case, completed by the unsplit completion
    // (CompleteValueCallPart): one whose run read no split layer at the parameter that run formed (H2), any other part awaiting the call
    // at the Item's parameter in the canonical case, marked open where a split binding decides it (OpenForm, as ItemPart forms the
    // parameter; none past the Item's parameters: the call fails by its count). A typed part awaits nothing; one at a parameter open as a
    // whole rests (RestsAtOpenPosition). The part that failed so, else null (CompleteOnSplit).
    private Koto? CompletePartOnSplit(InvocationKoto call, in SplitPart part, BoundType item, BindingScope scope, int i)
        => (!part.Split ? part.Parameter
            : this.KindOf(PartAt(call, i)) != PartKind.Typed && ((FunctionKoto)item.Symbol!.Declaration).Parameters is var parameters && i < parameters.Count &&
                HirTables.TypeOf(parameters[i].Type) is { } declared
                ? this.OpenForm(declared, (item, scope), static (binding, state, type) => binding.ItemPart(type, state.item, (FunctionKoto)state.item.Symbol!.Declaration, state.scope))
                : null) is { } parameter && this.CompleteOnSplit(PartAt(call, i).Node!, parameter, scope, call) ? PartAt(call, i).Node! : null;

    // DECISIONS BU-240 (rule W): a resting part of a split call completed at `parameter` by the unsplit completion (CompleteValueCallPart),
    // read by no check of that call but its failure (SPEC 23.1.2: the call rests on a failed part, CompleteDependent; as
    // CompleteUnselected, no frame is open): whether it failed, by its own verdict (G812 ruling 151): its own record, or the record it
    // rests on, is reported (FailureReported, the one dependence test; G812 ruling 164). An input pending with no record (a join's arm
    // waiting for the call's solve) is no failure cause. A part that rests where a split binding decides its position
    // (RestsAtOpenPosition), or that formed no Type over such a part, is the split's own limit and fails nothing. Every node of the part the
    // split leaves open rests on `call` (OpenMarkRemover, G812 ruling 165): the call cannot be formed, so its located record, or the
    // record it rests on, is that node's cause, and a check reading the node derives from a reported record.
    private bool CompleteOnSplit(Koto part, BoundType parameter, BindingScope scope, InvocationKoto call)
    {
        var outer = this.SuspendSite();
        try
        {
            var failed = !RestsAtOpenPosition(part, parameter) && this.CompleteValueCallPart(part, parameter, scope) is null && this.FailureReported(part);
            (this.openMarkRemover ??= new(this)).Complete(part, call);
            return failed;
        }
        finally
        {
            this.EndSite(outer);
        }
    }

    // The split call's limit (EndOnSplit): the calls of its parts are its causes, and its failed input.
    private sealed class CallCauses(Binding binding) : KotoVisitor
    {
        private readonly List<ProblemFact> causes = [];

        public BoundType? Record(InvocationKoto call)
        {
            for (var i = 0; i < PartCount(call); i++)
            {
                this.Visit(PartAt(call, i).Node!);
            }

            if (binding.FailedInput(binding.FirstFailedPart(call)) is { } input)
            {
                this.causes.Add(input);
            }

            var ended = binding.RecordPending(call, BindingRequirement.Unsupported, CollectionsMarshal.AsSpan(this.causes));
            this.causes.Clear();
            return ended;
        }

        public override void Visit(Koto node)
        {
            if (node is InvocationKoto)
            {
                this.causes.Add(binding.Cause(node));
            }

            node.VisitChildren(this);
        }
    }

    // DECISIONS BU-240 (temporary with BoundTypeKind.Open; G812 rulings 158, 165, 172): the walk over a split call's completed part, the one
    // place the split completes. The completion is the one former of marks (OpenForm), and a mark is never a node's published Type, so
    // it gives each node of the part whose Type holds one the canonical case's Type (Unmarked), its state unchanged: a node that took its
    // Type from its marked position (a waiting call's inferred slot, a join, a Never Tuple element, a construction target). The binder
    // read the marked Type it returned; the HIR publisher's Broken check guards every other writer. A node the split leaves open rests
    // on the call (CompleteDependent), whose located record (or the record it rests on) becomes its cause, unless a record of its own or
    // below it is reported (FailureReported): one not resolved, such as a join's waiting arm, an open-typed closure parameter's use or
    // any argument still pending, and, whatever its state, one left at an open position (its Type held a mark: it was never completed
    // in a case, so the canonical case's Type is no fact of it); inner nodes first, so an enclosing one meets them resting.
    private sealed class OpenMarkRemover(Binding binding) : KotoVisitor
    {
        private InvocationKoto? call;

        public override void Visit(Koto node)
        {
            var open = HirTables.TypeOf(node) is { ContainsOpen: true };
            if (open)
            {
                HirTables.WriteMeaning(node, binding.Unmarked(HirTables.TypeOf(node)!));
            }

            node.VisitChildren(this);
            if ((open || HirTables.State(node) == BindingState.Unresolved) && !binding.FailureReported(node))
            {
                binding.CompleteDependent(node, this.call!);
            }
        }

        internal void Complete(Koto part, InvocationKoto call)
        {
            this.call = call;
            this.Visit(part);
            this.call = null;
        }
    }

    // G812 rulings 132, 156: whether one part of a split call's check (a value call's argument or its result after them, a named call's
    // argument) fails in every case of the bindings it reads, by its own search (`fails`, one run's judgment of the part), and the
    // waiting part it fails at with the canonical case's parameter where every failing run failed there (none: a misfit, or a failure
    // that moves between its waiting parts by case: the call's own record).
    private (bool Fails, Koto? Waiting, BoundType? Parameter) JudgeSplitPart<TState>(TState check, Func<Binding, TState, bool> fails)
    {
        this.splitFailure = null;
        var failed = !this.RestsOnSplitCases(this.unformedWrites, (check, fails), static (binding, s) => binding.FoldRunFailure(s.fails(binding, s.check)));
        return failed && this.splitFailure is { Same: true } failure ? (true, failure.Waiting, failure.Parameter) : (failed, null, null);
    }

    // G812 rulings 126, 130, 132: a failing run's failure (runFailure) folded into its search's: the first run's is kept, the canonical
    // case's, and stays the same while every failing run failed at that part and waiting part. How a part fails can differ with the
    // Type (`pick(.None)` is ambiguous at `Box` and has no candidate at `raw/Box`), so a record is the canonical case's (SPEC 8.15.2
    // leaves the enumeration unspecified, 23.1.2 groups one failure found under several cases).
    private bool FoldRunFailure(bool fails)
    {
        if (fails)
        {
            var run = this.runFailure;
            this.splitFailure = this.splitFailure is { } kept
                ? (kept.Part, kept.Waiting, kept.Parameter, kept.Same && kept.Part == run.Part && ReferenceEquals(kept.Waiting, run.Waiting))
                : (run.Part, run.Waiting, run.Parameter, true);
        }

        return fails;
    }

    // SPEC 10.1.1, 10.5.1, 12.5.2: whether a value call fails against a Function Item's signature in a run: the argument count, then
    // each part in order (ItemPartFails); the run's failure is its first failing part's, which the search blames (RestsOnSplitCases).
    private bool ItemCallFails(InvocationKoto call, BindingScope scope, BoundType item, BoundType? expected, int parts)
    {
        this.runFailure = (-1, null, null);
        if (((FunctionKoto)item.Symbol!.Declaration).Parameters.Count != PartCount(call))
        {
            return true;
        }

        for (var i = 0; i <= PartCount(call); i++)
        {
            if (this.ItemPartFails(call, scope, item, expected, parts, i))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.1.1, 10.5.1, 12.5.2: whether one part of a value call fails against a Function Item's signature in a run, probed as
    // against a Callable candidate's (MapValueCallArguments, ProbeValueCall) but formed parameter by parameter: argument `i` at its
    // parameter (a label fails it), or with `i` past the arguments the result at `expected`. A search over split cases so reads only
    // the bindings of the part (RestsOnSplitCases). A part that forms no Type fails nothing. An argument that fails at a component of
    // its parameter (a Tuple's element, a constructed Type's argument, an array's element), a literal's or a typed value's, fails by
    // that component: the fit names it (argumentMisfit), and the declared component, formed again on its own, is the failing part,
    // so the run blames the bindings its layers read and not its siblings' (the owner's O-392 (c), G812 rulings 109, 111; the
    // contract fit's member is the same reading, ContractFits). A failure at the own shape of a part that formation keeps (a Tuple's
    // arity, an array's kind) reads no binding: the failing part forms nothing, so the run blames none (ruling 116). The Item is the
    // selected candidate, so the parts awaiting their call that the fit met are read at the Types the run formed (RunFitFails;
    // rulings 118, 122, 123; ArgFlow ruling 146). The argument's parameter and whether the run read a split layer for it are kept (splitParts), and a
    // failure is the run's (runFailure).
    private bool ItemPartFails(InvocationKoto call, BindingScope scope, BoundType item, BoundType? expected, int parts, int i)
    {
        this.EnterRunPart();
        var function = (FunctionKoto)item.Symbol!.Declaration;
        bool fails;
        if (i == PartCount(call))
        {
            fails = expected is not null && this.ItemPart(item.Symbol.Type, item, function, scope) is { } formed && !this.AdmitsAt(formed, expected, call, scope);
        }
        else if (call.GetArgumentLabel(i) is not null)
        {
            fails = true;
        }
        else
        {
            fails = this.ArgumentPartFails(
                PartAt(call, i).Node!,
                HirTables.TypeOf(function.Parameters[i].Type),
                (item, function, scope),
                static (binding, s, type) => binding.ItemPart(type, s.item, s.function, s.scope),
                scope,
                call,
                out var parameter,
                out var split);
            this.splitParts[parts + i] = this.splitParts[parts + i] with { Parameter = parameter, Split = split };
        }

        return this.EndRunPart(i, fails);
    }

    // DECISIONS BU-240 (G812 rulings 132, 156): a run's judgment of one part of a split call's check starts (a part of its own,
    // EnterSplitPart, with no waiting part failed yet) and ends: a failure is the run's, with the waiting part it failed at (runFailure).
    private void EnterRunPart()
    {
        this.EnterSplitPart();
        this.runWaiting = default;
    }

    private bool EndRunPart(int part, bool fails)
    {
        this.runFailure = fails ? (part, this.runWaiting.Part, this.runWaiting.Parameter) : this.runFailure;
        return fails;
    }

    // SPEC 10.5.1, 23.1.2 (G812 rulings 109, 111, 122, 123, 156): in a run, whether an argument fails at the parameter `form` gives its
    // declared Type (`parameter`; none: it fails nothing), with whether that formation read a split layer (`split`): by its fit, the
    // Item's one candidate's check (RunFitFails). A failing component the fit names (argumentMisfit) is formed again on its own as the
    // failing part, so the run blames the bindings its layers read. A value call's part forms at its Item (ItemPart), a named call's
    // at the canonical run's candidate (FailUnformedCall).
    private bool ArgumentPartFails<TState>(
        Koto argument, BoundType? declared, TState state, Func<Binding, TState, BoundType, BoundType?> form, BindingScope scope, Koto use, out BoundType? parameter, out bool split)
    {
        var (stamp, mark) = (this.splitReads, this.unformedWrites);
        parameter = declared is null ? null : form(this, state, declared);
        var fails = parameter is not null && this.RunFitFails(argument, parameter, scope, use);
        split = this.ReadSplitSince(stamp, mark);
        if (fails && this.argumentMisfit.Names(declared!, out var element))
        {
            this.EnterSplitPart(); // A shape's failure names no member: the part forms nothing, so the run blames none (ruling 116).
            _ = element is null ? null : form(this, state, element);
        }

        return fails;
    }

    // SPEC 10.5.1, 10.1, 23.1.2 (ArgFlow rulings 146, 152 C2; G812 rulings 122, 123): an argument's fit in a run as the Item's one
    // candidate's check, reading the published verdicts of the parts awaiting their call at the Types the run formed (FitChecked: one
    // judge, never a second judgment here) in source order: a part the fit kept, before any failure, whose selection there, or a part's
    // below it, is unproven (UnprovenWaiting: an obligation of the selected candidate, SPEC 10.1) fails the run at that part; else a
    // part that does not check there fails the fit, with its checked failure (CheckedPartFailure, taken right after the fit). The
    // failing waiting part is the run's (runWaiting), with the argument's parameter, where a failed argument is completed whole
    // (CompleteFailedPart), and argumentMisfit the components from the argument down to it.
    private bool RunFitFails(Koto argument, BoundType parameter, BindingScope scope, Koto use)
    {
        var fails = this.FitArgument(argument, parameter, scope, use, out _) == CandidateApplicability.Inapplicable;
        var failed = fails ? this.TakeTrialChecked(use) : null;
        if (this.UnprovenWaiting() is { } unproven)
        {
            this.runWaiting = (KotoHelper.UnwrapParentheses(unproven.Part), parameter);
            this.argumentMisfit = unproven.Unproven;
            return true;
        }

        this.runWaiting = failed is { } part ? (part.Part, parameter) : default;
        return fails;
    }

    // One part of a Function Item's signature as its value call reads it (TryCallable: ItemType, then the scope's contract Type).
    private BoundType? ItemPart(BoundType? declared, BoundType item, FunctionKoto function, BindingScope scope)
        => declared is not null && this.ItemType(declared, item, function) is { } part ? this.ContractType(part, scope) : null;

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

    private readonly record struct SplitPart(bool Prepared, BoundType? Parameter, bool Split, bool Fails, Koto? Waiting);
}
