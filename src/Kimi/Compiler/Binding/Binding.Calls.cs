// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<BoundDefaultArgument> defaultArgumentScratch = new();
    private readonly List<CallPlan> owedSelections = []; // The pass's plans that hold a selection alone (CallPlan.FormsNoResult), marked until the next pass (ResetSyntheticCalls).

    // The plan of a named callee's call (CallPlan.Set below) of the current pass (IsCurrent); null before selection and for a value call.
    internal CallPlan? CallOf(InvocationKoto call) => this.IsCurrent(call) && HirTables.CallStorage(call) is { Kind: not CalleeKind.Value } plan ? plan : null;

    // SPEC 10.1, 23.1.2: what the pass selected for a named callee's call: its plan, or, where a part failed after the selection, so that the call
    // forms no result, the selection alone (OweClauses). Final asks the call's clauses of it; every other reader asks for the plan.
    private CallPlan? SelectionOf(InvocationKoto call) => HirTables.CallStorage(call) is { FormsNoResult: true } selection ? selection : this.CallOf(call);

    private BoundType? BindCall(InvocationKoto call, BindingScope scope, BoundType? expected)
    {
        if (HirTables.CallStorage(call) is { } earlier)
        {
            earlier.FormsNoResult = false; // Bound again (a Case's payload, SPEC 10.5.1): what this selection finds, also none, decides what the call owes.
        }

        var enclosingAcquisition = this.acquisitionFailure;
        try
        {
            return this.CompleteUnselected(call, scope, this.BindCallCore(call, scope, expected));
        }
        finally
        {
            this.acquisitionFailure = enclosingAcquisition;
        }
    }

    // SPEC 10.8, 22.1: a named call's explicit Type and length arguments, bound into its evaluation; a spelling that both a Type and a
    // length slot of an accessible candidate (of its `count` candidate rows, each with its Accessible verdict: RentCandidates) can take
    // is not chosen (false). Binding an already bound argument binds nothing again.
    private bool BindExplicitArguments(ref CallEvaluation evaluation, int count)
    {
        var (generic, scope) = (evaluation.Generic, evaluation.Scope);
        var pinned = evaluation.Target.TypeArguments; // A pinned call's, bound by its creator (CallTarget); a written call's are syntax.
        for (var i = 0; i < pinned.Length; i++)
        {
            (evaluation.ExplicitTypes[i], evaluation.ExplicitLengths[i]) = (pinned[i], null);
        }

        for (var i = 0; generic is not null && i < generic.TypeArguments.Count; i++)
        {
            var syntax = generic.TypeArguments[i];
            var isLength = this.IsLengthArgument(syntax, scope);
            var argumentName = UnwrapTypeSyntax(syntax);
            while (argumentName is ParenthesizedTypeKoto parentheses)
            {
                argumentName = UnwrapTypeSyntax(parentheses.Type);
            }

            // A question, not the argument's lookup (R7-N1e2-1R): whether its spelling also names a Type, in a Type position's row.
            // It publishes nothing: the argument is then looked up once, as a length (a value) or by its BindType.
            if (isLength && this.ProbePath(argumentName, scope, UseRow(argumentName), 0).Symbol is not null)
            {
                var typeSlot = false;
                var lengthSlot = false;
                foreach (ref readonly var candidate in evaluation.Evaluated.AsSpan(0, count))
                {
                    if (candidate.Accessible && candidate.Symbol!.Declaration is FunctionKoto declaration && declaration.GenericArguments.Count == generic.TypeArguments.Count)
                    {
                        lengthSlot |= declaration.GenericArguments[i] is LengthParameterKoto;
                        typeSlot |= declaration.GenericArguments[i] is GenericParameterKoto;
                    }
                }

                if (typeSlot && lengthSlot)
                {
                    return false;
                }

                isLength = !typeSlot;
            }

            evaluation.ExplicitLengths[i] = isLength ? this.BindLength(syntax, scope) : null;
            if (!isLength)
            {
                this.BindType(syntax, scope);
            }

            evaluation.ExplicitTypes[i] = evaluation.ExplicitLengths[i] is null ? HirTables.TypeOf(syntax) : null;
        }

        return true;
    }

    // The call pipeline's driver (DECISIONS R7-M132; the contract heads Binding.CallSelection.cs): after the form's entry, AP
    // (PrepareCallArguments), SV (NamedCandidates), EV and RK (SelectAt), InvalidDeclaration's dispatch, CO (CheckCallShapeContracts),
    // the dispatch of RK's other kinds, WC (CompleteSelected), then FB and CP (PublishSelected).
    private BoundType? BindCallCore(InvocationKoto call, BindingScope scope, BoundType? expected)
    {
        if (HirTables.CallStorage(call)?.Pin is { } pin)
        {
            // DECISIONS R7-M210: a pinned call's target, explicit Type arguments and group are its creator's pin, never a lookup; it
            // has no written callee, so no callee is published on (CallEvaluation.Callee is none). A pin names a function (b4).
            if (pin.Symbol is null)
            {
                return this.Record(call, BindingRequirement.Internal, []);
            }

            var pinned = GroupOf(pin);
            return this.SelectFromGroup(call, null, null, pin, pinned, !this.PrepareCallArguments(call, scope, pinned), scope, expected);
        }

        var callee = call.Method!; // A call with no pin has its written callee (InvocationKoto's contract).
        var generic = callee as GenericsKoto;
        if (generic is not null)
        {
            callee = generic.Identifier;
        }

        // Where a callee no lookup selected recorded its failure (FailUnselected's `recorded`, DECISIONS R7-M231): the lookup's or
        // Member's statement, or for a callee bound as a value (BaseReference, InferredCase, BindNode) its bind's outcome (ValueRecorded).
        Koto? recorded;
        BindingSymbol? group;
        if (callee is BaseReferenceKoto baseReference)
        {
            this.BindNode(baseReference, scope);
            group = null;
            recorded = this.ValueRecorded(callee);
        }
        else if (callee is IdentifierNameKoto name)
        {
            var path = this.Lookup(name.IdentifierName, scope, name);
            group = path.Symbol;
            recorded = path.Recorded;
        }
        else if (callee is MemberAccessKoto member && member.Right is not NumberLiteralKoto)
        {
            // The callee is checked in its own frame: what its lookup consults is its prerequisite, not the call's.
            var frame = this.BeginSite(member);
            group = this.Member(member, scope, out recorded, expected);
            this.EndSite(frame);
        }
        else if (callee is SyntaxFormKoto { Akind: KotoKind.InferredCase } inferred)
        {
            group = this.InferredCase(inferred, scope, expected);
            recorded = this.ValueRecorded(callee);
        }
        else
        {
            this.BindNode(callee, scope);
            group = HirTables.Symbol(callee);
            recorded = this.ValueRecorded(callee); // the `(f)(1)` sub-arm's Member (below) replaces it with the member's own
            var inner = KotoHelper.UnwrapParentheses(callee);
            var named = inner is GenericsKoto { Identifier: var identifier } ? identifier : inner;
            if (callee is ParenthesizedKoto && named is IdentifierNameKoto or MemberAccessKoto && HirTables.Symbol(named) is { Kind: BindingSymbolKind.Function } function)
            {
                // SPEC 12.5.2: parentheses stay part of a referenced function name, so `(f)(1)` is the call `f(1)`; a member is
                // selected again as a callee, with its receiver.
                callee = named;
                generic = inner as GenericsKoto;
                group = function;
                if (named is MemberAccessKoto calleeMember)
                {
                    var frame = this.BeginSite(calleeMember);
                    group = this.Member(calleeMember, scope, out recorded, expected);
                    this.EndSite(frame);
                }
            }
        }

        if (group?.EnumCase is not null)
        {
            return ConstructsCase(call, group) // Then the callee is the call's Method: it is no generic name.
                ? this.BindEnumConstruction(call, callee, this.PublishedTarget(callee, group, expected), call, scope, expected)
                : this.Record(call, BindingRequirement.NotCallable, []);
        }

        IdentityClasses? read = null; // the callable rows' reading (TryCallable), which a not-callable record reads (ReadIdentityLimit)
        if (callee is InvocationKoto || group?.Kind != BindingSymbolKind.Function)
        {
            var callableType = callee is InvocationKoto || group is null ? HirTables.TypeOf(callee) : this.BindReference(callee, group, scope);
            var several = false;
            BoundType signature = null!;
            var receiverKind = SemanticsKind.Owner;
            var unformedMark = this.unformedWrites;
            BoundType? itemInstance = null;
            var callable = callableType is not null && this.TryCallable(callableType, scope, out signature, out receiverKind, out several, out read, out itemInstance);
            if (this.UnformedSince(unformedMark))
            {
                // DECISIONS BU-240 (temporary, PLAN G886): the callee's signature (a function item's) needed a Type no binding represents:
                // the call is judged in the cases of the split layer, each part as the unsplit path judges it (BindValueCallOnSplit).
                return this.BindValueCallOnSplit(call, scope, callableType!, expected, unformedMark);
            }

            if (callable)
            {
                this.NoteBound(callee); // A name's or a member's callee is bound here, not by BindNode.
                return this.BindValueCall(call, scope, this.ValueCallRow(call, signature), receiverKind, expected, itemInstance);
            }

            if (several)
            {
                return this.SelectValueCall(call, scope, callableType!, expected);
            }

            if (callableType is not null && this.FailedCallableClause(callableType, scope) is { } failedClause)
            {
                return this.CompleteDependent(call, failedClause);
            }

            if (callee is InvocationKoto)
            {
                // SPEC 12.5.2, 23.1.2 (E3e ruling 18 Q3, P1): an invocation is called by its value; its symbol is its own call's
                // target, no group of this call. Without a Type it rests the call (its failure is the call's prerequisite); with one that
                // takes no call it is not callable: the rule of a callee whose symbol is no function's (below), taken before the arguments
                // are prepared against a group, so they are bound on their own (CompleteUnselected).
                return callableType is null ? this.CompleteUntyped(call, callee)
                    : this.ReadIdentityLimit(call, scope, read) ? null : this.Record(call, BindingRequirement.NotCallable, []);
            }
        }

        var candidates = this.GroupOf(callee, group);
        var unknownArgument = !this.PrepareCallArguments(call, scope, candidates);

        if (group is null)
        {
            if (ReferenceEquals(recorded, callee) && this.OnlyRests(callee))
            {
                // SPEC 12.5.2, 23.1.2 rule W (R7-E5 b2-sel): a callee that only rests on a reported record, bound as a value (`(missing)(1)`)
                // or a construction whose omitted base selection failed (FailConstructorAbsence), is the call's failed input: the call
                // rests on it, and nothing is written at the callee.
                return this.CompleteDependent(call, callee);
            }

            this.FailMissing(callee, scope, BindingRequirement.MissingName, this.RequirementRead(callee), recorded);
            return this.CompleteUntyped(call, callee);
        }

        if (group.Kind != BindingSymbolKind.Function)
        {
            // A callee whose symbol is no function's: without a Type it rests the call, with one that takes no call it is not callable,
            // the rule of the invocation callee's exit (above); here the arguments were prepared in the call's frame, so a failed one is
            // the call's prerequisite.
            return this.BindReference(callee, group, scope) is null ? this.CompleteUntyped(call, callee)
                : this.ReadIdentityLimit(call, scope, read) ? null : this.Record(call, BindingRequirement.NotCallable, []);
        }

        return this.SelectFromGroup(call, callee, generic, this.CallTargetOf(callee, group), candidates, unknownArgument, scope, expected);
    }

    // SPEC 23.1.2 (DECISIONS R7-M231's `recorded`, R7-M240's c2-call line): what a callee bound as a value recorded, by its bind's
    // outcome: none when it resolved (`(x)(1)`: its failure is its own, which FailUnselected records at the callee with dev's code until
    // PLAN G1537's NotCallable at the call), else the callee (its own failure, or a rest, on which BindCallCore rests the call).
    private Koto? ValueRecorded(Koto callee) => this.RecordedState(callee) == BindingState.Resolved ? null : callee;

    // The pipeline from SV (NamedCandidates) for a call whose target and group are fixed: a written callee's (BindCallCore's arms) or a
    // pin's. Its target's Symbol is the group's head (non-null: a written call returned at a null group, a pinned one at a null pin Symbol, above).
    private BoundType? SelectFromGroup(InvocationKoto call, Koto? callee, GenericsKoto? generic, in CallTarget target, in FunctionGroup candidates, bool unknownArgument, BindingScope scope, BoundType? expected)
    {
        var group = target.Symbol!;
        var requirementGroup = candidates.Requirements;
        var (evaluated, self, shape) = this.NamedCandidates(target, group, candidates, scope);

        // SPEC 6.3.4, 7.3.2-7.3.3: a group with a receiver shape acquires the call's Receiver Expression whole, a use that a special
        // receiver's row without Whole never permits (BindReference rejects its other uses). The record is at the receiver, beside its
        // own failure (the use reads the receiver's row, not its verdict), and the call's own judgments continue: its adaptations and
        // verdict read the failed receiver (RefusedReceiver).
        if (shape.Receiver && target.Receiver is { } callReceiver && Receiver(callReceiver) is { Whole: false })
        {
            this.Record(callReceiver, BindingRequirement.InvalidAssignment, []);
        }

        // A written callee's publication; a pinned call has none (DECISIONS R7-M210).
        if (callee is { } written)
        {
            HirTables.WriteSymbol(written, group);
            HirTables.WriteState(written, ResolvedState(HirTables.State(written)));
            if (this.GatheredGroupFails(written, candidates))
            {
                this.candidateScratch.Return(evaluated, clearArray: true); // NamedCandidates' rows; RentEvaluation rented nothing yet
                return this.CompleteUntyped(call, written);
            }
        }

        var evaluation = this.RentEvaluation(call, callee, target, generic, scope, expected, shape);
        Debug.Assert(this.candidateTrials == 0, "A call selects to publish outside every candidate's trial, so what its selection owes is recorded.");
        evaluation.Site = QuerySite.Owing(call, call);
        evaluation.Evaluated = evaluated;
        evaluation.Self = self;
        evaluation.Requirements = requirementGroup;
        BoundDefaultArgument[]? defaults = null;
        try
        {
            if (!this.BindExplicitArguments(ref evaluation, shape.Count))
            {
                // Both namespaces can supply a spelling. Do not silently choose a kind before candidate-local dual-namespace binding is
                // available.
                return this.RecordPending(call, BindingRequirement.Unsupported, []);
            }

            // SPEC 10.6 (ArgFlow ruling 188): the call's resolution, its selection and every run of it on BU-240's split, is one count,
            // read after each: past the limit no candidate is selected (RefusesResolution).
            var outermost = this.BeginResolution();
            var (selection, winnerIndex) = this.SelectAt(ref evaluation, candidates);
            if (this.RefusesResolution(call, outermost))
            {
                return null;
            }

            var count = evaluation.Count;
            if (selection == CallSelection.InvalidDeclaration)
            {
                // A candidate in a failed declaration cannot be judged, nor one whose Constraint fails on a conformance resting on a failed
                // associated specification or limited by OCC-X, so the selection rests on that failure (SPEC 23.1.2).
                return this.RestSelection(call, this.SelectionCause(evaluation));
            }

            if (!this.CheckCallShapeContracts(in evaluation, shape.Generics))
            {
                return this.CompleteUntyped(call);
            }

            if (unknownArgument && AnyArgumentsMatch(evaluated.AsSpan(0, count), evaluation.ExplicitLengths.AsSpan(0, evaluation.ExplicitCount)))
            {
                // SPEC 10.1, 23.1.2 (DECISIONS BU-79, its G455 amendment): beside an unprepared argument the call reports only the checks
                // SPEC 10.1 makes before inference, which read no argument's Type: the shape contracts and the explicit Type arguments'
                // own records above, and NoApplicable below when no candidate passes step 1's count and kinds and step 2's matching;
                // every other outcome rests on the part.
                return this.CompleteUntyped(call);
            }

            if (selection == CallSelection.FailedSignature)
            {
                // A candidate whose own signature failed, such as a nested borrow without its Origin (`ref/uniq/i32`), stays
                // pending at every call; the selection rests on that failure (SPEC 23.1.2).
                return this.CompleteDependent(call, evaluation.FailedPendingSignature!);
            }

            if (selection == CallSelection.UnformedSplit)
            {
                // DECISIONS BU-240 (temporary, PLAN G886; ClassifySelection; G812 rulings 139, 141): judged case by case; a candidate every
                // case selects, whose own trial reads no split, is the selection (SelectionOnSplit), else the call rests or fails there.
                var split = this.SelectionOnSplit(in evaluation);
                if (this.RefusesResolution(call, outermost))
                {
                    return null;
                }

                if (split.Selected < 0)
                {
                    return this.FailUnformedCall(ref evaluation, split.Fails, split.Canonical);
                }

                winnerIndex = split.Selected;
            }

            if (selection == CallSelection.Unproven)
            {
                // SPEC 8.3.3: an Unknown premise that can affect the selection defers it. Omitted header Types rest on the call. The located
                // limit only where each Pending candidate is Unknown on a comparison's limit alone: one Unknown on its own decides.
                return evaluation.PendingCount == 1 && evaluation.CallableFailure is { } callable ? this.FailCallableSelection(call, callable)
                    : evaluation.PendingCount == 1 && evaluation.CallableLimits == 0 && evaluation.ConstraintFailure is { } constraint ? this.FailPendingConstraint(call, constraint)
                    : evaluation.PendingCount == 1 && evaluation.PendingJudgment is { } judgment ? this.FailPendingJudgment(call, judgment)
                    : evaluation.PendingCount != 0 && evaluation.CallableLimits == evaluation.PendingCount ? this.FailWaitingSelection(call, BindingRequirement.Unsupported)
                    : this.FailWaitingSelection(call, BindingRequirement.UnprovenConstraint);
            }

            if (selection == CallSelection.IncompleteSignature)
            {
                // A candidate whose signature failed cannot be judged, so the selection rests on that failure.
                return this.CompleteDependent(call, evaluation.IncompleteSignature!);
            }

            if (selection == CallSelection.NoneApplicable)
            {
                return this.RecordNoneApplicable(in evaluation);
            }

            if (selection == CallSelection.Ambiguous)
            {
                return this.CompleteAmbiguous(evaluation);
            }

            if (LacksRequirementSubject(candidates.Requirements, evaluated[winnerIndex].Symbol!))
            {
                // SPEC 8.6.4 (F's rulings N1-7 (1), N1-13 B3): the selected candidate, never a gathered group's first, is read.
                this.FailUnselected(evaluation.CalleeSite, BindingRequirement.MissingName, null);
                return this.CompleteUntyped(call, evaluation.CalleeSite);
            }

            if (this.SettleSelected(evaluated[winnerIndex].HeldRefusal) is { } refused)
            {
                // SPEC 10.1, 8.3.3: an Unknown judgment of the selected candidate is its obligation; resting on a refused analysis, it is
                // a resource failure, on which the call rests (a losing candidate's held refusal is never settled).
                return this.CompleteDependent(call, refused);
            }

            if (!this.CompleteSelected(ref evaluation, winnerIndex, out defaults))
            {
                return null;
            }

            return this.PublishSelected(in evaluation, in candidates, winnerIndex, in shape, out defaults);
        }
        finally
        {
            if (defaults is not null)
            {
                this.defaultArgumentScratch.Return(defaults, clearArray: true);
            }

            this.ReturnEvaluation(evaluation);
        }
    }

    // SPEC 10.5.1, 10.2.1, 10.5 (the pipeline's WC): the selected candidate's completion: its solve (SolveSelected), its support, and its
    // waiting parts completed at its parameters, the candidate then tried once more over them (the waiting re-trial; CheckDefaulted's is
    // the other, R7-M132). False when the call is complete: waiting, resting or failed on its record; `defaults` is rented for the
    // caller to return.
    private bool CompleteSelected(ref CallEvaluation evaluation, int winner, out BoundDefaultArgument[]? defaults)
    {
        defaults = null;
        var call = evaluation.Call;
        var symbol = evaluation.Evaluated[winner].Symbol!;
        var selected = (FunctionKoto)symbol.Declaration;
        if (LeaveView(ref evaluation.Evaluated[winner], ref evaluation.Frames[winner], evaluation.Scope))
        {
            var again = this.TrialSolution(evaluation, winner);
            if (!this.CheckDefaulted(ref evaluation, winner, again, evaluation.OperationsOf(winner)))
            {
                return false;
            }

            _ = this.WriteDeclaringType(ref evaluation.Evaluated[winner], selected, again.DeclaringType, evaluation.Frames[winner], evaluation.OperationsOf(winner));
        }

        var selectedType = evaluation.Evaluated[winner].DeclaringType;
        var limited = this.RestedPart(in evaluation, winner); // SPEC 8.3.3, 23.1.2: asked first; a candidate that rests is not solved further.
        if (limited is null && !this.SolveSelected(ref evaluation, winner, selectedType))
        {
            return false; // SPEC 10.5.1, 10.2.1: the nested call waits, or the call rests on its record (SolveSelected).
        }

        // SPEC 10.8.1, 10.5.4: a waiting part of an inferred construction is completed at the Type that the slots solved so far bound
        // (ConstructorType), so the selected candidate's checks, which form its parameter Types, run once more there. A slot that only a waiting
        // part gives is solved by the re-trial below, and its bounds join where the construction's own Type is formed (PublishSelected).
        if (limited is null && evaluation.Evaluated[winner].State == CandidateApplicability.Waiting && selected.IsConstructor && selectedType is { OriginArguments.Count: > 0 } &&
            this.InfersConstruction(call))
        {
            selectedType = this.ConstructorType(evaluation, winner, selected, evaluation.Frames[winner].Types);
            evaluation.Evaluated[winner].DeclaringType = selectedType;
            if (!this.CheckDefaulted(ref evaluation, winner, this.Solution(evaluation, winner, selected, selectedType), evaluation.OperationsOf(winner)))
            {
                return false;
            }
        }

        if (!this.SupportedFunction(evaluation.CalleeSite, symbol))
        {
            this.MarkWaitingHeaders(call); // As a failed selection (FailWaitingSelection); the record is the callee's (SPEC 22.1, R8).
            this.CompleteUntyped(call, evaluation.CalleeSite);
            return false;
        }

        if (limited is { } rested)
        {
            this.RestValue(rested.Part, rested.Limit);
            this.CompleteDependent(call, rested.Part);
            return false;
        }

        if (evaluation.Evaluated[winner].State != CandidateApplicability.Waiting)
        {
            return true;
        }

        // SPEC 10.5: selection precedes bodies. Complete only this candidate; a body or capture failure never retries another overload,
        // and its inferred result never supplies outer signature evidence.
        var waitingOperations = evaluation.OperationsOf(winner);
        if (!this.CompleteAtSelectedParameters(ref evaluation, winner, evaluation.CompletedWaiting, evaluation.WaitingContexts))
        {
            // SPEC 10.8: a completed waiting part fills no outer slot, so the solution is selection's; no judgment reads a failed part's
            // Type, since a part without an AdaptedType is not fitted (JudgeCallFit) and a failed one rests (PartFailed).
            this.JudgeSelected(call, evaluation, winner, selectedType, waitingOperations, out defaults, out _);
            this.OweClauses(evaluation, winner, selectedType);
            this.CompleteUntyped(call);
            return false;
        }

        var trial = evaluation.Evaluated[winner]; // A local copy: the row stays its first evaluation's.
        this.failedCause = null; // The channel is clear before the re-trial's proof, so a cause it holds after it is that proof's (ICheckCause).
        this.TryCandidate(this.Solution(evaluation, winner, selected, selectedType), evaluation.Expected, waitingOperations, ref trial);
        var state = trial.State;
        if (AsSelected(state, trial.ConstraintFailure, CandidateApplicability.Applicable) == CandidateApplicability.Applicable)
        {
            return true;
        }

        // SPEC 10.5: the selected candidate's argument constraints failed; a Pending outcome records no candidate (R7-M62), and an Error
        // rests on its cause (RestSelection).
        if (state == CandidateApplicability.Pending)
        {
            this.RecordSelection(call, BindingRequirement.UnprovenConstraint);
            return false;
        }

        if (state == CandidateApplicability.Error)
        {
            this.RestSelection(call, this.SelectionCause(evaluation));
            return false;
        }

        (SemanticsKind, SemanticsKind, int)? receivers = null;
        var mapping = evaluation.MappingOf(winner);
        for (var i = 0; i < PartCount(call); i++)
        {
            var argument = PartAt(call, i);
            if (this.KindOf(argument) == PartKind.Function && Core(argument).Node! is FunctionKoto literal && ClosureDef.Of(literal) is { } closure &&
                this.TryCallable(this.ParameterOf(evaluation.Evaluated[winner].Signature, mapping[i])!, this.ConstraintScope(selected), out _, out var required) &&
                !CallableReceiverFits(closure.Receiver, CallableReceiverMask(required)))
            {
                receivers = (closure.Receiver, required, -1);
                break;
            }
        }

        this.CandidateFacts(selected, null, CandidateFlags.Selected, receivers: receivers);
        this.RecordSelection(call, BindingRequirement.NoApplicableCandidate);
        return false;
    }

    // SPEC 10.8, 15.3.6, 15.3.7, 8.2.3 (the pipeline's FB and CP): the selected candidate's judgments over the solution WC completed, then
    // the callee's publication and the call's plan. The call's Type, or null when it rests or fails on its record; `defaults` is rented
    // for the caller to return.
    private BoundType? PublishSelected(in CallEvaluation evaluation, in FunctionGroup candidates, int winner, in CandidateShape shape, out BoundDefaultArgument[]? defaults)
    {
        defaults = null;
        var call = evaluation.Call;
        var callee = evaluation.Callee;
        var symbol = evaluation.Evaluated[winner].Symbol!;
        var selected = (FunctionKoto)symbol.Declaration;
        var selectedType = evaluation.Evaluated[winner].DeclaringType;
        var solveFrame = evaluation.Frames[winner];
        var argumentCount = PartCount(call);
        for (var i = 0; i < CallOwnSlots(selected).Count; i++)
        {
            if (CallOwnSlots(selected)[i] is LengthParameterKoto ? solveFrame.Lengths[i] is null : solveFrame.Types[i] is null)
            {
                return this.RecordPending(call, BindingRequirement.MissingType, this.FailedInput(this.FirstFailedPart(call)) is { } input ? [input] : []);
            }
        }

        // SPEC 10.8.1: every slot is solved here, a waiting part's too, and bounds an inferred construction's Origins, as its explicit form's
        // Type arguments do; the fixed-binding check solves the constructor's own Origins at this Type (ValidateFixedConstruction).
        if (selected.IsConstructor && selectedType is not null)
        {
            selectedType = selectedType.OriginArguments.Count != 0 && this.InfersConstruction(call)
                ? this.ConstructorType(evaluation, winner, selected, solveFrame.Types)
                : this.ConstructionType(selected, selectedType, solveFrame.Types);
        }

        if (selected.IsConstructor && selectedType is not null && this.InfersConstruction(call))
        {
            if (this.UnformedLoan(selectedType.Symbol, selectedType.Components))
            {
                // SPEC 15.3.5, 10.8.1 (PLAN G1831): the construction formed its Type here, as a written one is formed at BindConstructedType;
                // its own failure, naming the Type it formed (Instance, read by its adapter row), before any query asks at that Type.
                return this.Record(call, BindingRequirement.InvalidTypeFormation, [new(ProblemFactKind.Instance, this.FactSite(call), this.report.Keep(selectedType))]);
            }

            if (!this.ValidateFixedConstruction(evaluation, candidates, shape, selectedType, winner))
            {
                return this.CompleteUntyped(call);
            }
        }

        if (selected.IsConstructor && selectedType is not null && call.Method is MemberAccessKoto { Left: { } name })
        {
            this.CompleteConstructionName(name, selectedType);
        }

        if (symbol.Type is not { } returnType)
        {
            return this.RecordPending(call, BindingRequirement.MissingType, []);
        }

        var selectedOperations = evaluation.OperationsOf(winner);
        var receiverOperation = selectedOperations[argumentCount];
        if (receiverOperation.Source is not null)
        {
            if (receiverOperation.BasePath is { } objectBase && receiverOperation.ParameterType is { IsObjectBorrow: true } &&
                !this.RequireObjectErasure(call, receiverOperation.Source, this.ViewTarget(receiverOperation.SourceType, receiverOperation.Source)!, objectBase.Type))
            {
                return null;
            }

            receiverOperation = receiverOperation with { ObjectCompatibility = receiverOperation.BasePath is null ? ConstraintProof.Proven : ProjectedReceiverProof(symbol) };
            this.receiverOperations[call] = receiverOperation;
            if (receiverOperation.ObjectCompatibility != ConstraintProof.Proven)
            {
                // Pending effect verification is an implementation boundary, not a
                // completed public NotProven guarantee (SPEC 12.7).
                return this.RecordPending(call, BindingRequirement.Unsupported, []);
            }
        }

        for (var i = 0; i < argumentCount; i++)
        {
            if (selectedOperations[i].MissingOrigin)
            {
                // SPEC 15.3.6, 10.8: judged after selection; it never made the candidate inapplicable.
                return this.FailPerCallOrigin(call, selected, solveFrame.Types, PartAt(call, i).Location);
            }
        }

        var completed = this.CompleteArguments(call, evaluation.Scope, selectedOperations);
        var formed = this.JudgeSelected(call, evaluation, winner, selectedType, selectedOperations, out defaults, out var limit);
        if (!completed)
        {
            this.OweClauses(evaluation, winner, selectedType);
            return this.CompleteUntyped(call);
        }

        if (!formed)
        {
            // Beside its clause records. SPEC 8.3.3 Limits: as over a given part (RestedPart), the call rests on a used default's limit.
            return limit is not null ? this.CompleteDependent(call, limit) : this.RecordFirst(call, BindingRequirement.MissingType, pending: true);
        }

        // SPEC 8.6.1, 15.6.4 step 3, 15.3.7 (PLAN G2788): the call's one substitution, the one its proof read (SlotSolution.Pairs: Types,
        // lengths, the callee's Origins and per-call images, a requirement's Self); every reader below takes it, never a narrower copy.
        var solution = this.Solution(evaluation, winner, selected, selectedType);

        // SPEC 8.2.3 (F's C2 ruling 268): the call publishes its instantiated result in its one form in the call's view, the form its
        // Type takes there (BindAndAdaptNode), through the normalizer a value call's signature takes (TryCallable), once the call's regions
        // have their values (RecordOpenings), which a projection reads. A result with no
        // abstract part is its own form (F's C2 ruling 317 (2): over the whole suite no such result's form differed from it). Its result
        // premises read the instance, the callee's result under the call's binding, never that form (WellFormedPremises' input contract).
        if (solution.Type(returnType) is not { } instance)
        {
            return this.RecordPending(call, BindingRequirement.MissingType, []);
        }

        var result = instance.HasAbstractPart ? this.CallableContractType(instance, evaluation.Scope) : instance;
        this.RequireResultPremises(selected, instance, call, solution.Pairs); // SPEC 15.3.7: the callee's result premises.
        var rests = evaluation.RestsOf(winner);
        if (rests is (var provider, var reference))
        {
            this.BoundOwnSlots(provider, reference, evaluation.Scope, call);
        }

        var occurrence = selected.IsConstructor ? null : evaluation.Self ?? selectedType;
        this.BoundOccurrence(occurrence, evaluation.Scope, call);
        this.FixCallRegions(call, result, selectedType, selectedOperations, defaults.AsSpan(0, evaluation.Evaluated[winner].DefaultsUsed));
        this.RequireSlotSolutions(solution, call); // SPEC 15.3.6, 15.6.4 step 3 (PLAN G2225): owed, checked against the fixed solution.
        this.OweOccurrence(occurrence, evaluation.Scope, call);
        this.OweMemberEvidence(symbol, solution.Pairs, selectedType, evaluation.Scope, call); // SPEC 8.6.1, 10.8: the conditions of the conformances that the call uses, against its fixed solution.
        if (rests is (var self, var contract))
        {
            this.OweEvidence(self, contract, evaluation.Scope, call);
        }

        // A written callee's publication (DECISIONS R7-M210).
        if (callee is { } written)
        {
            HirTables.WriteSymbol(written, symbol);
            HirTables.WriteState(written, ResolvedState(HirTables.State(written)));
            if (written is MemberAccessKoto selectedMember)
            {
                HirTables.WriteSymbol(selectedMember.Right, symbol);
            }
        }

        if (evaluation.Generic is { } generic)
        {
            HirTables.WriteSymbol(generic, symbol);
            HirTables.WriteState(generic, ResolvedState(HirTables.State(generic)));
        }

        for (var wrapper = call.Method; wrapper is ParenthesizedKoto parentheses; wrapper = parentheses.Operand)
        {
            HirTables.WriteSymbol(wrapper, symbol);
            HirTables.WriteState(wrapper, ResolvedState(HirTables.State(wrapper)));
        }

        HirTables.WriteSymbol(call, symbol);
        if (selected.IsConstructor)
        {
            result = selectedType!;
        }

        if (this.ExecutedTarget(symbol, evaluation.Self) is not { } executed)
        {
            return this.Record(call, BindingRequirement.Internal, []); // SPEC 22.1: the catalog links every linked constructor.
        }

        if (this.RefusedReceiver(evaluation.Target.Receiver))
        {
            // Rule W (DECISIONS BU-79): the call's own verdict over its refused receiver rests on that record; it is never published.
            return this.CompleteDependent(call, evaluation.Target.Receiver!);
        }

        RequireOriginWidths(selected, evaluation.OriginSlots, evaluation.InputSlots);
        var plan = HirTables.CallStorage(call);
        if (plan is null)
        {
            HirTables.WriteCallStorage(call, plan = new());
        }

        plan.Set(this, executed, result, evaluation.Target.Receiver, evaluation.MappingOf(winner), solveFrame.Types[..selected.GenericArguments.Count], evaluation.Self, selectedType, evaluation.OriginsOf(winner)[..(shape.SolveOrigins ? selected.Origins.Count : 0)], evaluation.InputsOf(winner)[..(shape.SolveOrigins ? InputOriginCount(selected) : 0)], selectedOperations[..argumentCount], receiverOperation, evaluation.Target.BasePath, defaults.AsSpan(0, evaluation.Evaluated[winner].DefaultsUsed), solveFrame.Lengths[..selected.GenericArguments.Count]);
        plan.PremiseReadsMark = evaluation.Evaluated[winner].PremiseReadsMark; // DECISIONS BU-240 (G812 ruling 159).
        if (selected.IsRequirement)
        {
            // Retain the bound Contract selected by member lookup or by an operator.
            plan.RequirementContract = evaluation.RequirementContractOf(winner);
        }

        return Complete(call, result);
    }

    // SPEC 8.3.3 Limits, 23.1.2 (RestValue): the first part by which `candidate` stands only over a reached limit, with the limit's record:
    // a part the selection left without an operation (Unknown, UnformedPart) at a parameter that rests on the limit (RestedParameter) fits
    // only over that rested side. The part rests on the record, and a call that reads the candidate rests on the part. Null where none does.
    private (Koto Part, Koto Limit)? RestedPart(in CallEvaluation evaluation, int candidate)
    {
        var row = evaluation.Evaluated[candidate];
        var operations = evaluation.OperationsOf(candidate);
        var mapping = evaluation.MappingOf(candidate);
        for (var i = 0; i < PartCount(evaluation.Call); i++)
        {
            if (operations[i].Source is null && mapping[i] >= 0 && PartAt(evaluation.Call, i).Node is { } part &&
                this.RestedParameter(this.Solution(evaluation, candidate, (FunctionKoto)row.Symbol!.Declaration, row.DeclaringType), mapping[i], out _) is { } rest)
            {
                return (part, rest);
            }
        }

        return null;
    }

    // SPEC 10.1, 23.1.2: a call whose part failed after the selection forms no result, but it owes its clauses as any selected call does: its
    // selection is kept for Final (SelectionOf). A slot that only the failed part would fill has no value there (CheckCallObligation).
    private void OweClauses(in CallEvaluation evaluation, int winner, BoundType? declaringType)
    {
        ref var row = ref evaluation.Evaluated[winner];
        var selected = (FunctionKoto)row.Symbol!.Declaration;
        var (frame, own) = (evaluation.Frames[winner], selected.GenericArguments.Count);
        var origins = evaluation.OriginsOf(winner);
        var selection = HirTables.CallStorage(evaluation.Call);
        if (selection is null)
        {
            HirTables.WriteCallStorage(evaluation.Call, selection = new());
        }

        selection.Set(this, row.Symbol, BoundType.Never, evaluation.Target.Receiver, evaluation.MappingOf(winner), frame.Types[..own], evaluation.Self, declaringType, origins[..Math.Min(origins.Length, selected.Origins.Count)], operations: evaluation.OperationsOf(winner)[..PartCount(evaluation.Call)], lengthArguments: frame.Lengths[..own]);
        selection.PremiseReadsMark = row.PremiseReadsMark;
        selection.FormsNoResult = true;
        this.owedSelections.Add(selection);
    }

    // SPEC 10.4, 23.1.2: the Ambiguous outcome of a call's selection. At a classified position a nested call waits (DeferNestedCall);
    // otherwise the kept candidates explain the failed selection, a failed argument part included (rule W, DECISIONS BU-79). Where fewer
    // than two of them stand without a limit, the limit made the selection ambiguous, and the call rests on it (RestedPart).
    private BoundType? CompleteAmbiguous(in CallEvaluation evaluation)
    {
        var call = evaluation.Call;
        if (this.DeferNestedCall(call, evaluation.Expected))
        {
            return this.CompleteUntyped(call);
        }

        (Koto Part, Koto Limit)? limit = null;
        var standing = 0;
        for (var i = 0; i < evaluation.Count; i++)
        {
            if (evaluation.Evaluated[i].State is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
            {
                var rested = this.RestedPart(in evaluation, i);
                limit ??= rested;
                standing += rested is null ? 1 : 0;
            }
        }

        if (limit is { } reached && standing < 2)
        {
            this.RestValue(reached.Part, reached.Limit);
            return this.CompleteDependent(call, reached.Part);
        }

        return this.FailAmbiguous(in evaluation, AppliedCandidates(in evaluation));
    }

    // SPEC 10.4, 23.1.2: a call ambiguous between the candidates `applied` names (bits of their indices in the evaluation), each a party
    // of the record (CandidateFacts); a split check's call gives its canonical run's (FailUnformedCall, G812 ruling 141).
    private BoundType? FailAmbiguous(in CallEvaluation evaluation, ulong applied)
    {
        var (call, evaluated) = (evaluation.Call, evaluation.Evaluated);
        var flags = ErasureIncomparable(in evaluation) ? CandidateFlags.ErasureIncomparable : CandidateFlags.None;
        for (var i = 0; i < Math.Min(evaluation.Count, 64); i++)
        {
            if ((applied & (1UL << i)) != 0)
            {
                this.CandidateFacts((FunctionKoto)evaluated[i].Symbol!.Declaration, null, flags);
            }
        }

        return this.FailWaitingSelection(call, BindingRequirement.Ambiguous);
    }

    // SPEC 10.1, 15.1.5 (R7-P2 commit 4, folded into R7-E3 E3b-1): the NoneApplicable outcome. A bare Place that was the only obstacle names
    // its missing spelling; otherwise each candidate the selection considered is a party of the record, with the facts its row and columns
    // hold: one pair (the first argument's range shape or refused call signature, else the receiver's authority: the precedence dev's
    // rows showed), the closure receivers, the checked part (SPEC 10.5.1) and the refuted clause. It reads rows, columns and
    // LastAcquisition, and runs no fit, inference or proof. The named Place rests on the record that names it (RestOnPart; SPEC 23.1.2:
    // its acquisition is reported once, by that record, located at it), so no later judgment of that acquisition (CheckTransfers' S4,
    // a held join's source left Replaced under this call) records it again; where the call keeps an earlier failure, no record names
    // the Place, and it does not rest.
    private BoundType? RecordNoneApplicable(in CallEvaluation evaluation)
    {
        var (call, evaluated) = (evaluation.Call, evaluation.Evaluated);
        var acquisition = LastAcquisition(in evaluation);
        var failure = acquisition?.Kind ?? BindingRequirement.NoApplicableCandidate;
        if (failure != BindingRequirement.NoApplicableCandidate && acquisition is { } absent)
        {
            var records = this.RecordedFailure(call) == BindingRequirement.None;
            this.AcquisitionFacts(this.candidateFacts, call, failure, absent.Place, absent.Object);
            this.RecordSelection(call, failure); // The selection's one guard (R7-E4 ruling 6, D2).
            if (records)
            {
                this.RestOnPart(absent.Place, call);
            }

            return null;
        }

        var argumentCount = PartCount(call);
        Koto? guess = null;
        var fits = 0;
        for (var i = 0; i < evaluation.Count; i++)
        {
            var function = (FunctionKoto)evaluated[i].Symbol!.Declaration;
            var operations = evaluation.OperationsOf(i);
            var receiver = operations[argumentCount];
            fits = Math.Max(fits, function.Parameters.Count - (evaluation.Target.Receiver is null ? 0 : 1));
            guess ??= GuessedArgument(in evaluation, i);
            (Koto, BoundType, BoundType?)? pair = null;
            var flags = CandidateFlags.None;
            for (var a = 0; pair is null && a < argumentCount; a++)
            {
                // A range argument's shape, or a refused call signature (a signature-refusal fact has no selected parameter operation).
                var operation = operations[a];
                if (operation.SourceType is { } actual && operation.ParameterType is { } parameter && DifferentRangeShapes(actual, parameter))
                {
                    pair = (PartAt(call, a).Location, actual, parameter);
                }
                else if (operation.ParameterIndex == -1 && operation.SourceType is { Kind: BoundTypeKind.Function } signature && operation.ParameterType is { Kind: BoundTypeKind.Function } required)
                {
                    (pair, flags) = ((PartAt(call, a).Location, signature, required), CandidateFlags.CallableSignature);
                }
            }

            if (pair is null && receiver.SourceType is { } receiverActual && receiver.ParameterType is { } receiverExpected && SharedObjectAuthorityMismatch(receiverActual, receiverExpected))
            {
                (pair, flags) = ((call, receiverActual, receiverExpected), CandidateFlags.SharedReceiver);
            }

            var receivers = evaluated[i].ClosureReceiver is { } closure ? (closure.Actual, closure.Required, closure.Parameter) : ((SemanticsKind, SemanticsKind, int)?)null;
            this.CandidateFacts(function, evaluated[i].ConstraintFailure, flags, pair, receivers, evaluated[i].CheckedFailure);
        }

        if ((GuessedPart(call, fits) ?? MisplacedPart(call) ?? guess) is { } input)
        {
            this.candidateFacts.Add(this.Cause(input)); // No candidate takes the arguments as they were read.
        }

        return this.FailWaitingSelection(call, failure);
    }

    // SPEC 15.6.1, 15.6.4 step 3, 23.1.2 (DECISIONS BU-51, BU-96): the selected candidate's Origin relations, never part of its
    // applicability, judged at their sources over the solution its selection fixed, a default's at the call; `defaults` is rented for the
    // caller to return, and false when one has no Type (`limit`: SelectedDefaults). The written inputs are judged also then, and the clauses
    // and the other inputs also when a part failed after selection: the call then forms no result and rests on that part.
    private bool JudgeSelected(
        InvocationKoto call, in CallEvaluation evaluation, int winner, BoundType? declaringType, ReadOnlySpan<BoundArgumentOperation> operations, out BoundDefaultArgument[]? defaults, out Koto? limit)
    {
        var count = evaluation.Evaluated[winner].DefaultsUsed;
        var receiver = operations[^1];
        var solution = this.Solution(evaluation, winner, (FunctionKoto)evaluation.Evaluated[winner].Symbol!.Declaration, declaringType);
        var formed = this.SelectedDefaults(solution, receiver.Source is null ? -1 : receiver.ParameterIndex, count, out defaults, out limit);
        this.JudgeSelectedCall(call, solution, operations, defaults.AsSpan(0, formed ? count : 0));
        return formed;
    }

    // SPEC 7.2.3, 10.1 step 2: the `count` defaults the selected candidate uses (DefaultSlots), each with its instantiated parameter Type;
    // `defaults` is rented for the caller to return. False when one has no Type, `limit` then the limit's record on which its parameter rests
    // (RestedParameter), or none.
    private bool SelectedDefaults(in SlotSolution solution, int receiverSlot, int count, out BoundDefaultArgument[]? defaults, out Koto? limit)
    {
        (defaults, limit) = (null, null);
        if (count == 0)
        {
            return true;
        }

        var function = solution.Function;
        var slots = this.RentSlotSet(function.Parameters.Count);
        try
        {
            DefaultSlots(function, solution.Mapping, receiverSlot, ref slots);
            defaults = this.defaultArgumentScratch.Rent(count);
            var next = 0;
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (slots.Contains(i))
                {
                    var parameter = function.Parameters[i];
                    if (parameter.DefaultValue is not { } expression || this.ParameterOf(solution.Signature, i) is not { } pattern ||
                        solution.Type(pattern) is not { } parameterType)
                    {
                        limit = this.RestedParameter(in solution, i, out _);
                        return false;
                    }

                    defaults[next++] = new(expression, this.ParameterSymbol(function, i), parameterType);
                }
            }

            return true;
        }
        finally
        {
            this.ReturnSlotSet(slots);
        }
    }

    // A written call's receiver: a member access's qualifier when its published side is Value (PLAN G724, B4). A pinned call's is its
    // pin's (one receiver column for both synthesized callees, U7's D row §5).
    private Koto? CallReceiver(Koto callee)
        => callee is MemberAccessKoto member && this.MemberSideOf(member) == MemberSide.Value ? member.Left : null;

    // DECISIONS R7-M203, R7-M210: a written call's target, the selection's one input for its callee: its lookup's (the group the callee
    // walk found, the qualifier's receiver and base path; its declaring Type is lookup's tables', CallDeclaringType), with no
    // pinned Type arguments or group. A pinned call's target is its pin (BindCallCore, ProbeSelection).
    private CallTarget CallTargetOf(Koto callee, BindingSymbol? group)
        => new(group, null, this.CallReceiver(callee), Unrestricted: false, [], null)
        {
            BasePath = callee is MemberAccessKoto member && this.memberSelections.TryGetValue(member, out var selection) ? selection.Path : null,
        };
}
