// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 7.3 and 10.5-10.6: forms a function-group reference under a required Function Type.
// Existing candidate inference and a comparison of structure (ReferenceSignatureFits) select the reference and publish its binding or
// failure; no Origin part drops a candidate (SPEC 15.6.1): the selected one's slots are judged by FailReferenceSlots, its contract by its
// erasure (ErasesToFunction) or, at an `F`, by the call's Callable proof (CheckCallObligation). Per-candidate slot facts keep their
// existing reset/read lifetime; Function Type structure and shared contract comparison stay in Binding.FunctionTypes.
// Rule W (SPEC 23.1.2, DECISIONS Q13): a parameter or result of a candidate's declared signature whose own written Type failed
// (RefutedSignatureParts: its root, not a Type nested in it) is a wildcard of its comparison against S, and every other part and
// clause is still judged; a candidate that fails nowhere else and whose signature is Refuted is FailedSignature
// (FunctionReferenceApplicability, which reads that verdict last): never selected; a reference with no applicable candidate rests on
// the first one. The wildcards are the reference's alone, the reader of that verdict: every other comparison takes none.
public sealed partial class Binding
{
    // SPEC 10.5.3, 10.8, 15.3.6: what a reference row's trial found (EvaluatedCandidate.ReferenceFailure, written once by it): a slot that S leaves
    // unbound or that its Constraints refuse; what the slots of the selected row ask (PlaceReferenceSlots, FailReferenceSlots), which fails
    // no row; whether a clause holds by the names of a slot whose value waits, so that the selected row's Item is asked at S again at Final (JudgeErasedOwned);
    // its comparison's failure against S (PLAN G515). The dispatch reads it and proves nothing again.
    internal readonly record struct ReferenceFailure(bool Unbound, OriginVariance Differs = OriginVariance.Unused, bool HoldsInput = false, bool Waits = false, ComparisonFailure Contract = default);

    // DECISIONS BU-240 (temporary, removed with (R)): a frame's first `count` slot bindings, each slot's Type, length and selector, by
    // which a part of a split search that bound one is told (InferReferencePart compares the references).
    private static object?[] SlotBindings(SlotFrame frame, int count)
    {
        count = Math.Min(count, frame.Types.Length);
        var bindings = new object?[3 * count];
        for (var i = 0; i < count; i++)
        {
            bindings[3 * i] = frame.Types[i];
            bindings[(3 * i) + 1] = frame.Lengths[i];
            bindings[(3 * i) + 2] = frame.Selectors[i];
        }

        return bindings;
    }

    // Ordinary members of Origin-bearing containers remain limited; constrained requirements use RequirementItems.
    // An instance member is referenced unbound through its Type (SPEC 7.3).
    private static bool UnsupportedReference(BindingSymbol candidate, bool unbound, BoundType? declaringType)
        => (candidate.ReceiverIndex >= 0 && !unbound) || candidate.Scope.Owner is ContractKoto || HirTables.Symbol(candidate.Scope.Owner)?.Schema is { Origins.Count: > 0 } ||
            (HirTables.Symbol(candidate.Scope.Owner)?.Schema is { GenericSlots.Count: > 0 } && !ContainerBound(candidate, declaringType));

    // SV (SPEC 7.3, 23.1.1): a group a reference cannot form, whatever S: a member that is no function, or one UnsupportedReference
    // limits (G1565's arm included). Indexing facts only, so it is judged before any row is tried.
    private static bool UnsupportedGroup(in FunctionGroup group, bool unbound, BoundType? declaringType)
    {
        foreach (var candidate in group)
        {
            if (candidate.Declaration is not FunctionKoto || UnsupportedReference(candidate, unbound, declaringType))
            {
                return true;
            }
        }

        return false;
    }

    private BoundType? BindFunctionReference(Koto use, BindingSymbol symbol, BoundType required, BindingScope scope, bool erase = true)
    {
        // The reference's one classification (ClassifyItemReference): its requirement and bound-method rows bind here as BindFunctionItem's
        // do; every other kind is selected by S below.
        var reference = this.ClassifyItemReference(use, symbol);
        switch (reference.Kind)
        {
            case ItemReference.Requirement:
                return this.BindRequirementItem(use, reference.Requirements!, scope, required, erase);
            case ItemReference.BoundMethod:
                return this.FailBoundMethodValue(use, reference.Found!.Declaration);
        }

        var unbound = this.UnboundMemberReference(use);
        var declaring = this.ReferenceDeclaringType(use);
        var group = this.GroupOf(use, symbol);
        if (UnsupportedGroup(group, unbound, declaring))
        {
            return this.Record(use, BindingRequirement.Unsupported, []);
        }

        Debug.Assert(this.candidateTrials == 0, "A reference is bound outside every candidate's trial, so what its selection owes is recorded.");

        // SV (DECISIONS R7-M132, row 8): the group's rows at S, no receiver; EV: each row's trial in its own frame (R7-M40), which the
        // winner's Item and the one candidate's record read (SPEC 10.5.3), so nothing is tried again.
        var evaluated = this.RentCandidates(group, new(symbol, null, null, false, [], null), scope, out var count);
        var stride = required.Components[0].Components.Count + 1;
        var operations = this.argumentOperationScratch.Rent(count * stride);
        var frames = this.RentFrames(count, this.MeasureCandidates(group, evaluated.AsSpan(0, count), solveOrigins: false).Generics, use, scope);
        try
        {
            var applicable = 0;
            Koto? invalid = null;
            FunctionKoto? failedSignature = null;
            var error = false;
            var resting = false;
            this.failedCause = null;
            for (var index = 0; index < count; index++)
            {
                ref var row = ref evaluated[index];
                var function = (FunctionKoto)row.Symbol!.Declaration;
                this.TryReferenceRow(use, ref row, required, scope, QuerySite.Owing(use, use), operations.AsSpan(index * stride, stride - 1), frames[index]);
                resting |= row.State == CandidateApplicability.Pending;
                if (row.State == CandidateApplicability.Error)
                {
                    error = true;
                    invalid ??= this.InvalidDeclarationContextCause(function) ?? this.FailedSignaturePart(function);
                }

                if (row.State == CandidateApplicability.FailedSignature)
                {
                    failedSignature ??= function;
                }

                if (row.State == CandidateApplicability.Applicable)
                {
                    applicable++;
                }
            }

            if (error)
            {
                return (invalid ?? this.TakeFailedCause().Use) is { } cause ? this.CompleteDependent(use, cause)
                    : this.RecordConstraint(use, ConstraintProof.Error, [], BindingState.Invalid);
            }

            if (resting)
            {
                // DECISIONS BU-240 (temporary, PLAN G886): a candidate rests on a Type no binding represents (SplitState's Pending), so the reference
                // is one located Unsupported_Kd, whatever the other candidates (SPEC 10.1's unproven candidate). Its erasure's Owned
                // proof reads only its bound Type arguments, so it is still judged (FailUnformedOwned), and a reference resting on a
                // failed argument is no record of its own (SPEC 23.1.2).
                var unowned = erase ? this.FailUnformedOwned(use, required, count == 1 ? frames[0] : null) : null;
                return unowned is null ? this.Record(use, BindingRequirement.Unsupported, [])
                    : ReferenceEquals(unowned, use) ? null : this.CompleteDependent(use, unowned);
            }

            if (applicable == 0 && failedSignature is not null)
            {
                // SPEC 10.1, 23.1.2 (rule W): no candidate applies, and one failed only at its own failed signature (FailedSignature, never
                // selected nor ambiguous): the reference rests on the first such, at its declaration, whatever the states of the written
                // Types its verdict restates when the reference binds (they are judged after the bodies, ValidateConstraintUses).
                return this.CompleteDependent(use, failedSignature);
            }

            var winner = this.SelectBest(evaluated.AsSpan(0, count), operations, stride);
            if (winner < 0)
            {
                if (count == 1 && evaluated[0].ConstraintFailure is { } failure)
                {
                    return this.FailClauseRecord(use, failure, BindingState.Invalid);
                }

                // SPEC 10.5.3, 10.7: the one candidate's record reads the signature its trial substituted, its Item over the arguments the
                // trial bound (the written ones where given) and its container; with a slot unbound there is none, and the declaration's
                // own signature is the Type mismatch's found side.
                if (count == 1 && evaluated[0].Symbol is { Declaration: FunctionKoto function } single)
                {
                    var slots = function.GenericArguments.Count;
                    var solved = frames[0];
                    var bound = !evaluated[0].ReferenceFailure.Unbound && (slots == 0 || ReferenceSlotsComplete(function, solved.Types, solved.Lengths));
                    var candidateItem = bound ? this.FunctionItemType(single, slots == 0 ? default : solved.Types[..slots], this.ReferenceContainer(use, single), slots == 0 ? default : solved.Lengths[..slots])
                        : this.FunctionItemType(single, default);
                    var signatureMark = this.unformedWrites;
                    var candidateSignature = this.FunctionItemSignature(candidateItem);
                    if (this.UnformedSince(signatureMark))
                    {
                        // DECISIONS BU-240 (temporary, PLAN G886): the bound Item's signature forms no Type, and no combination of its split
                        // cases meets S (SplitState): the record names the Item, its Note the erasure's part, decided from that
                        // search's verdict (DecideErasure; no second search).
                        this.unformedWrites = signatureMark;
                        _ = this.DecideErasure(use, candidateItem, required, OwedContract.Refused, out var erasure); // Independent.
                        return this.FailMismatch(use, use, candidateItem, required, erasure);
                    }

                    if (candidateSignature is { } actual)
                    {
                        // PLAN G515: the trial's own comparison failure (its row's); no proof runs again to explain it (AGENTS Diagnostics). A
                        // structural one keeps its failing pair, at which the record's dependence is read (OE-419).
                        var trial = evaluated[0].ReferenceFailure.Contract;
                        var contract = bound && (TyCtxt.StorageMatches(required, actual) || trial.Kind == ComparisonFailureKind.Shape) ? trial : ComparisonFailure.Shape;
                        return this.FailMismatch(use, use, actual, required, contract);
                    }
                }

                // A reference use, no call: each earlier failure returns, so the record is always written (R7-E3 E3b delta 2.4).
                for (var i = 0; i < count; i++)
                {
                    if (applicable == 0 || evaluated[i].State == CandidateApplicability.Applicable)
                    {
                        var candidate = evaluated[i].Symbol!;
                        var item = this.types.Intern(BoundTypeKind.FunctionItem, candidate, SemanticsKind.Owner, []);
                        var pair = this.FunctionItemSignature(item) is { } signature ? (use, signature, required) : ((Koto, BoundType, BoundType?)?)null;

                        // A function of a tie has no refuted clause: its own is Unknown at most (PLAN G1745), as at a call.
                        this.CandidateFacts((FunctionKoto)candidate.Declaration, applicable == 0 ? evaluated[i].ConstraintFailure : null, CandidateFlags.CallableSignature | CandidateFlags.ReferenceSignature, pair);
                    }
                }

                this.Record(use, applicable == 0 ? BindingRequirement.NoApplicableCandidate : BindingRequirement.Ambiguous, CollectionsMarshal.AsSpan(this.candidateFacts));
                this.candidateFacts.Clear();
                return null;
            }

            var selected = evaluated[winner].Symbol!;
            var target = (FunctionKoto)selected.Declaration;
            if (DirectCallOnly(target))
            {
                return this.Record(use, BindingRequirement.DirectCallFunctionValue, []);
            }

            // SPEC 10.1 (PLAN G1745): an Unknown Constraint of the selected candidate, its own or its container's, is judged here: no later
            // check of a reference proves it. The slots and the contract, which do not read its verdict, are judged beside it (SPEC 23.1.2),
            // and a reference that has failed owes, solves and forms nothing; at an `F` the call rests on it.
            var unproven = evaluated[winner].PremiseUnknown;
            if (unproven)
            {
                _ = evaluated[winner].ConstraintFailure is { } clause ? this.FailClauseRecord(use, clause, BindingState.Invalid)
                    : this.RecordConstraint(use, ConstraintProof.Unknown, [], BindingState.Invalid);
            }

            if (target.GenericArguments.Count != 0 && this.FailReferenceSlots(use, selected, target, required, scope, frames[winner], evaluated[winner].ReferenceFailure))
            {
                return null; // Before the selection owes, solves or forms anything: no Item holds an Origin that S binds at each call.
            }

            if (unproven)
            {
                if (erase && this.ReferenceContract(use, selected, required, this.ReferenceContainer(use, selected), frames[winner]).Failure is { IsCondition: true } condition)
                {
                    this.RecordOrigin(use, new(null, this.ContractFact(use, condition, use)));
                }

                return null;
            }

            this.OweRefutations(use, evaluated.AsSpan(0, count), winner, [], 0, required);
            var waits = evaluated[winner].ReferenceFailure.Waits ? required : null;
            if (target.GenericArguments.Count != 0)
            {
                // The selected generic Item keeps the arguments its trial bound in its own frame (R7-M40); at a common Function Type it is
                // then erased (SPEC 7.7.4).
                var frame = frames[winner];
                if (KotoHelper.UnwrapParentheses(use) is GenericsKoto written)
                {
                    for (var i = 0; i < target.GenericArguments.Count && i < written.TypeArguments.Count; i++)
                    {
                        if (HirTables.TypeOf(written.TypeArguments[i]) is { } type && frame.Types[i] is { } bound && SameExceptOmittedOrigins(this.types, type, bound))
                        {
                            this.SolveOmittedOrigins(type, bound, use);
                        }
                    }
                }

                var item = this.CompleteFunctionItem(use, selected, frame.Types[..target.GenericArguments.Count], this.ReferenceContainer(use, selected), frame.Lengths[..target.GenericArguments.Count], waits);
                return item is null || (erase && !this.ErasePart(use, item, required)) ? null : erase ? required : item;
            }

            // The reference is its Function Item; at a common Function Type that Item is erased (SPEC 7.7.4), whatever syntax names it.
            var concrete = this.CompleteFunctionItem(use, selected, default, this.ReferenceContainer(use, selected));
            return concrete is null || (erase && !this.ErasePart(use, concrete, required)) ? null : erase ? required : concrete;
        }
        finally
        {
            this.ReturnFrames(frames, count);
            this.argumentOperationScratch.Return(operations, clearArray: true);
            this.candidateScratch.Return(evaluated, clearArray: true);
        }
    }

    // SPEC 10.8, 15.3.6, 15.6.1 (PLAN G379 (b)): the slots of the selected function, whose Origins decided no candidate's applicability: an
    // input Origin that S binds at each call never becomes part of a bound argument. Whether a slot fails, its failure recorded: the
    // slot that only per-call Origins of S would satisfy (PerCallReferenceSlot); one that needs slot variables, the located limit; any other
    // that holds an input Origin by the condition that the contract fails with it, else as a missing Origin. The limit and the missing Origin
    // have no record yet beside an Unknown Constraint (PLAN G3304). Every other slot, a written argument's (ExplicitReferenceAgrees)
    // and one whose bindings are not equal included, is judged by the erasure against S, or at an `F` by the call's Callable proof.
    private bool FailReferenceSlots(Koto use, BindingSymbol selected, FunctionKoto function, BoundType required, BindingScope scope, SlotFrame frame, in ReferenceFailure slots)
    {
        var limit = slots.Differs is OriginVariance.Covariant or OriginVariance.Contravariant;
        if (!limit && !slots.HoldsInput)
        {
            return false;
        }

        var container = this.ReferenceContainer(use, selected);
        if (slots.HoldsInput && this.PerCallReferenceSlot(use, selected, function, required, scope, KotoHelper.UnwrapParentheses(use) as GenericsKoto, container) is { } slot)
        {
            this.FailPerCallSlot(use, function, slot, required);
            return true;
        }

        var failure = limit ? default : this.ReferenceContract(use, selected, required, container, frame).Failure;
        if (failure.IsCondition)
        {
            this.RecordOrigin(use, new(null, this.ContractFact(use, failure, use)));
        }
        else if (this.RecordedFailure(use) == BindingRequirement.None)
        {
            this.Record(use, limit || failure.Kind == ComparisonFailureKind.Limit ? BindingRequirement.Unsupported : BindingRequirement.MissingOrigin, []);
        }

        return true;
    }

    // SPEC 10.6, 15.3.6: the record of a slot that only per-call Origins of S would satisfy: the function's declaration (role 0), the Type
    // parameter's ordinal, the parameters of S as bits (a ulong, read by position) and S, the side required.
    private BoundType? FailPerCallSlot(Koto use, Koto declaration, (int Slot, ulong Parameters) slot, BoundType required)
    {
        var at = SourceRef.Of(use);
        return this.Record(
            use,
            BindingRequirement.MissingOrigin,
            [
                new(ProblemFactKind.Related, this.FactSite(declaration), 0),
                new(ProblemFactKind.Reason, at, slot.Slot),
                new(ProblemFactKind.Reason, at, (long)slot.Parameters),
                new(ProblemFactKind.Expected, at, this.report.Keep(required)),
            ]);
    }

    // SPEC 10.5.1, 10.5.3 (PLAN G1747): how a group's own selection at S ends (10.4), asked for each outer candidate: Selected, NoneApplicable or
    // Ambiguous, at which the reference does not check. While S is open, in a parameter Type or in its result, the group is not ranked: its
    // functions are matched against the closed parts of S, and where one fits the reference waits (Selected), a tie and one best function
    // alike, so the outer candidate stays applicable. A group that BindFunctionReference refuses with another record of its own
    // (UnsupportedGroup, an Error row or one that rests on the split: PLAN G886) counts as Selected, so that record is
    // published after the outer selection. The query owes nothing (its site is not Owing), so an Unknown Constraint may be one that a
    // region of the body decides later: a group in which such a function fits counts as Selected too (the rest of PLAN G1745).
    private CallSelection SelectReferenceAt(Koto use, BindingSymbol symbol, BoundType required, BindingScope scope)
    {
        var group = this.GroupOf(use, symbol);
        if (UnsupportedGroup(group, this.UnboundMemberReference(use), this.ReferenceDeclaringType(use)))
        {
            return CallSelection.Selected;
        }

        var mark = this.unformedWrites;
        var evaluated = this.RentCandidates(group, new(symbol, null, null, false, [], null), scope, out var count);
        var stride = required.Components[0].Components.Count + 1;
        var operations = this.argumentOperationScratch.Rent(count * stride);
        try
        {
            var applicable = false;
            for (var index = 0; index < count; index++)
            {
                ref var row = ref evaluated[index];
                this.TryReferenceRow(use, ref row, required, scope, use, operations.AsSpan(index * stride, stride - 1));
                var fits = row.State == CandidateApplicability.Applicable; // A FailedSignature row fits no parameter (PLAN G375).
                if (row.State is CandidateApplicability.Pending or CandidateApplicability.Error ||
                    (fits && (row.PremiseUnknown || required.ContainsOpenSlot)))
                {
                    // One that rests on the split leaves its writes at a closed S: the trial that fits this part rests on it too.
                    this.unformedWrites = required.ContainsOpenSlot ? mark : this.unformedWrites;
                    return CallSelection.Selected;
                }

                applicable |= fits;
            }

            return !applicable ? CallSelection.NoneApplicable
                : this.SelectBest(evaluated.AsSpan(0, count), operations, stride) >= 0 ? CallSelection.Selected
                : CallSelection.Ambiguous;
        }
        finally
        {
            this.argumentOperationScratch.Return(operations, clearArray: true);
            this.candidateScratch.Return(evaluated, clearArray: true);
        }
    }

    // SPEC 10.5.3: one row of a reference's group at S, for its binding (BindFunctionReference) and for the query of each outer candidate
    // (SelectReferenceAt): its trial, then an unformed split judged by its cases (SplitState; temporary, PLAN G886). It writes the row's
    // State and facts; a row that rests on the split leaves its writes.
    private void TryReferenceRow(Koto use, ref EvaluatedCandidate row, BoundType required, BindingScope scope, QuerySite site, Span<BoundArgumentOperation> operations, SlotFrame? frame = null)
    {
        var mark = this.unformedWrites;
        row.State = row.Accessible ? this.FunctionReferenceApplicability(use, ref row, required, scope, site, operations, frame) : CandidateApplicability.Inapplicable;
        if (this.UnformedSince(mark))
        {
            // DECISIONS BU-240: the candidate's own run left its unformed parts unknown, so its state, and a Constraint fact its proof left
            // over an unformed Type, are the split's: the combinations decide (SplitState).
            row.State = this.SplitState(use, row.Symbol!, required, scope, mark, row.State);
            row.ConstraintFailure = row.State == CandidateApplicability.Inapplicable ? null : row.ConstraintFailure;
        }
    }

    // DECISIONS BU-240 with rule W (BU-79; C-359 C1, E2; temporary, PLAN G886): the state of a candidate whose check at S formed a Type no
    // binding represents (a write since `mark`). A reference's binder is fixed before any evidence, so the same check is judged in
    // each combination of split cases (RestsOnSplitCases), whatever its own run gave: that run left its unformed parts unknown. A
    // candidate inapplicable in every combination is inapplicable by itself, its Language record the reference's (SPEC 23.1.2);
    // one whose own check was an Error, or failed only at its failed signature, and is so in every combination keeps it; any other rests
    // on the split: Pending. A combination with an Unknown Constraint fails nothing by itself, whatever its comparison says.
    private CandidateApplicability SplitState(Koto use, BindingSymbol candidate, BoundType required, BindingScope scope, int mark, CandidateApplicability state)
    {
        if (!this.SplitStateRests(use, candidate, required, scope, mark, CandidateApplicability.Inapplicable))
        {
            return CandidateApplicability.Inapplicable;
        }

        return state is CandidateApplicability.Error or CandidateApplicability.FailedSignature && !this.SplitStateRests(use, candidate, required, scope, mark, state)
            ? state : CandidateApplicability.Pending;
    }

    private bool SplitStateRests(Koto use, BindingSymbol candidate, BoundType required, BindingScope scope, int mark, CandidateApplicability failing)
        => this.RestsOnSplitCases(
            mark,
            (use, candidate, required, scope, failing),
            static (binding, check) => binding.ReferenceRow(check.use, check.candidate, check.required, check.scope) is { PremiseUnknown: false } row && row.State == check.failing);

    // The row of `candidate` at S asked again by itself.
    private EvaluatedCandidate ReferenceRow(Koto use, BindingSymbol candidate, BoundType required, BindingScope scope)
    {
        var row = new EvaluatedCandidate(candidate, default, null, 0) { Signature = new((FunctionKoto)candidate.Declaration) };
        row.State = this.FunctionReferenceApplicability(use, ref row, required, scope, use);
        return row;
    }

    // SPEC 10.5: a generic candidate's own slots are bound by matching its parameter Types against those of S and its result
    // against the result of S, without adaptations; true when every slot is bound, with the `proof` of its Constraints. While S is open a slot
    // that no closed part of it binds waits (HoldReferenceSlots).
    // Two parts of S that bind one slot, and an explicit argument with them (InferReferenceSlots), agree in structure alone: an Origin of
    // a slot drops no row (SPEC 15.6.1), and the selected one's slots are asked for it (FailReferenceSlots).
    private bool BindReferenceArguments(Koto use, ref EvaluatedCandidate row, FunctionKoto function, BoundType required, SlotFrame frame, BindingScope scope, QuerySite site, GenericsKoto? explicitReference, BoundType? container, out ConstraintProof proof)
    {
        proof = ConstraintProof.Proven;
        var opened = this.OpenedSignature(required, null); // The comparison's S (ContractComparison).
        var matched = this.InferReferenceSlots(row.Signature, function, opened, frame, container, true, explicitReference) &&
            (explicitReference is null || this.ExplicitReferenceAgrees(explicitReference, frame, function.GenericArguments.Count, function, scope));
        if (matched && opened.ContainsOpenSlot)
        {
            this.HoldReferenceSlots(function, frame);
        }

        if (!matched || !ReferenceSlotsComplete(function, frame.Types, frame.Lengths))
        {
            row.ReferenceFailure = new(true);
            return false;
        }

        var read = this.typeScratch.Rent(function.GenericArguments.Count);
        try
        {
            var (slots, holdsInput, holder) = this.PlaceReferenceSlots(use, function, container, frame, required, read);
            (proof, var waits) = slots.Valued.IsEmpty ? (this.ReferenceArgumentProof(function, frame.Types, scope, container, site, frame.Lengths), false)
                : this.ValuedArgumentProof(use, function, slots, frame, container, read, holder, scope, site);
            row.ReferenceFailure = new(proof is not (ConstraintProof.Proven or ConstraintProof.Unknown), slots.Differs, holdsInput, waits);
            return true;
        }
        finally
        {
            this.typeScratch.Return(read, clearArray: true);
        }
    }

    // SPEC 10.5.3, 10.8 (Unbound slots; PLAN G1747): each slot of a reference that no closed part of an open S binds stands as its own atom
    // (Binding.OpenSlots), under the Semantics that S told its binder, so the proof and the comparison judge every closed part of the row.
    // A binding that is open where another is closed takes that part, so a slot whose Type is closed is placed over all of its bindings.
    private void HoldReferenceSlots(FunctionKoto function, SlotFrame frame)
    {
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            var slot = HirTables.Symbol(function.GenericArguments[i])!;
            if (function.GenericArguments[i] is LengthParameterKoto)
            {
                frame.SetLength(i, frame.Lengths[i] ?? this.types.OpenSlotLength(slot, this.infer.OwnerCount));
            }
            else if (frame.Types[i] is not { } bound || (IsOpenAtom(bound) && frame.Selectors[i] is not null))
            {
                var atom = this.types.OpenSlot(slot, this.infer.OwnerCount);
                frame.SetType(i, frame.Selectors[i] is { } told ? this.ApplySemantics(told, atom, null) ?? atom : atom);
            }
            else
            {
                for (var node = frame.Bindings(i); node is not null; node = node.Next)
                {
                    node.Type = this.FillOpenSlots(node.Type, bound);
                }
            }
        }
    }

    // SPEC 10.8, 15.3.6, G1128 R1.3 (h) (PLAN G379 (b)): the slots of a reference once S is matched: each Origin of a slot that S binds takes its candidate over
    // all of its bindings at their recorded polarity (OwnPlaceType), in the frame as the contract reads it. `read` and `Holder`: the slots and the container as a
    // condition reads them that asks a value (ValuedArgumentProof): of a slot bound apart, or, a clause, of one whose Type names a local region, which a lower bound
    // gives no value (PLAN G3336). `HoldsInput`: a slot holds an input Origin of S (InputOrigins), in its place or in a binding of an equality; SPEC 10.8's rule
    // judges it, not the limit.
    private (ReferenceSlots Slots, bool HoldsInput, BoundType? Holder) PlaceReferenceSlots(Koto use, FunctionKoto function, BoundType? container, SlotFrame frame, BoundType required, Span<BoundType?> read = default)
    {
        var comparison = this.ContractComparison(required, null);
        var (slots, strongest, holdsInput, inputs) = (new ReferenceSlots(this, use, comparison, function.GenericArguments.Count), OriginVariance.Unused, false, comparison.Expected!.Components[0]);
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            if (frame.BindsDistinctTypes(i))
            {
                slots.Apart.Add(i);
                slots.Valued.Add(i);
            }
            else if (!read.IsEmpty && function.TypeConstraints.Count != 0 && this.NamesLocalRegion(frame.Types[i]))
            {
                slots.Valued.Add(i);
            }
        }

        var valued = !slots.Valued.IsEmpty;
        slots.Query = valued ? this.partForms.Begin(this.storageVersion) : 0;
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            if (frame.Types[i] is not { } place)
            {
                continue;
            }

            var (perCall, foreign, head, start, value) = (0UL, false, valued ? frame.Bindings(i) : null, this.columnTypes.Count, place);
            for (var node = head; node is not null; node = node.Next)
            {
                this.columnTypes.Add((node.Next is null ? place : node.Type, node.Polarity == 0 ? OriginVariance.Invariant : node.Polarity == 1 ? OriginVariance.Covariant : OriginVariance.Contravariant));
            }

            (slots.Differs, slots.Equates) = (OriginVariance.Unused, false);
            if (head is not null)
            {
                this.columnTypes.Reverse(start, this.columnTypes.Count - start); // The slot's own Type, its first binding's, first.
                (place, value) = this.OwnPlaceType(start, use, ref slots);
                frame.SetType(i, place);
            }

            if (!read.IsEmpty)
            {
                read[i] = valued && head is null ? slots.Part(value, OriginVariance.Invariant) : value; // A written argument is one equality.
            }

            slots.Settle(i);
            InputOrigins(place, inputs, use, false, ref perCall, ref foreign);
            for (var node = slots.Equates ? head : null; node is not null; node = node.Next)
            {
                InputOrigins(node.Type, inputs, use, false, ref perCall, ref foreign);
            }

            var holds = perCall != 0 || foreign;
            holdsInput |= holds;
            strongest = slots.Differs > strongest && (!holds || slots.Differs == OriginVariance.Invariant) ? slots.Differs : strongest;
            if (slots.Differs == OriginVariance.Contravariant && !holds)
            {
                slots.Upper.Add(i);
            }
        }

        container = valued && container is not null ? slots.Part(container, OriginVariance.Invariant) : container;
        if (valued)
        {
            slots.Settle(function.GenericArguments.Count);
            slots.End();
        }

        return (slots with { Differs = strongest }, holdsInput, container);
    }

    // SPEC 10.1, 10.8, 15.3.6 (PLAN G379 (b), G3336): the proof of a reference's candidate that has a slot read by its value (`slots.Valued`; ReferenceArgumentProof):
    // each clause, the formation of each slot bound apart and, last, everything else is a judgment by the slots that it names, in any part of a Type, and by no other
    // slot. One that asks no value (ConditionNames) is judged by the names, as where no slot is so read. One that asks one reads all of its slots one way, so that one
    // Origin has one name in them: by their values, or while a later line decides one of these by the names, which answer where they hold it. `Waits`: some did, so
    // Final asks the candidate whole.
    private (ConstraintProof Proof, bool Waits) ValuedArgumentProof(Koto use, FunctionKoto function, in ReferenceSlots slots, SlotFrame frame, BoundType? container, BoundType?[] read, BoundType? holder, BindingScope scope, QuerySite site)
    {
        var (count, clauses, proof, held, stands) = (function.GenericArguments.Count, function.TypeConstraints, ConstraintProof.Proven, (ClauseFact?)null, false);
        var (last, unbound, met) = (clauses.Count + count, NewSlotSet(count), this.typeScratch.Rent(count));
        CallableUnknown? unknown = null;
        try
        {
            for (var i = 0; proof != ConstraintProof.Refuted && i <= last; i++)
            {
                // SPEC 10.5.3 (PLAN G1747): an open S is only asked whether the row can fit, so it waits for no later line: `read` answers, by the names where a
                // value is open (ReferenceSlots.Read), and what that leaves Unknown leaves the outer candidate. Temporary is a closed S's way, not this one (PLAN G379).
                var (valued, waits) = (this.ConditionNames(function, i, slots.Valued, slots.Apart), !slots.Contract.Expected!.ContainsOpenSlot && this.ConditionNames(function, i, slots.Waiting, slots.Waiting));
                if (!valued && i >= clauses.Count && i < last)
                {
                    continue;
                }

                var part = i == last ? this.ReferenceArgumentProof(function, frame.Types, scope, container, site, frame.Lengths, slots.Apart)
                    : valued && !waits ? Judge(i, read, holder) : Judge(i, frame.Types, container);
                stands |= valued && waits;
                if (waits && part is (ConstraintProof.Refuted or ConstraintProof.Unknown))
                {
                    // The names do not hold it. By a condition that asks a value the candidate falls here, and Final asks it whole (OweRefutations,
                    // JudgeRefutation). At a site that owes nothing it falls by any, where the bindings of some slot have no common Type; else these Types answer
                    // (MeetReferenceSlots; temporary with it, no rule of SPEC's: the outer selection has to owe what it drops, PLAN G379).
                    if (site.Owed is null)
                    {
                        this.MeetReferenceSlots(use, function, frame, met);
                        part = !UnboundSlots(function, met, frame.Lengths, ref unbound).IsEmpty ? ConstraintProof.Refuted : valued ? Judge(i, met, container) : part;
                    }
                    else if (valued && this.HoldClause(null) is { } fallen)
                    {
                        this.LeaveClause(fallen with { SoFar = true }, fallen.Outcome);
                        return (ConstraintProof.Refuted, true);
                    }
                }

                // At a contravariant place another Type than the bindings' may meet it: an Unknown over theirs is no answer, but the limit (FailReferenceSlots).
                part = part == ConstraintProof.Unknown && this.ConditionNames(function, i, slots.Upper, slots.Upper) ? ConstraintProof.Proven : part;
                proof = CombineProof(proof, part, true);
                var (fact, before) = (this.TakeUnknownFact(), held);
                held = part == ConstraintProof.Proven ? held : this.HoldClause(held);
                unknown = held == before ? unknown : fact; // The U fact of the clause that explains the list (FailClauseRecord).
            }
        }
        finally
        {
            this.typeScratch.Return(met, clearArray: true);
        }

        _ = this.HoldClause(null);
        this.LeaveUnknown(unknown, proof);
        this.LeaveClause(held, proof);
        return (proof, stands);

        ConstraintProof Judge(int condition, ReadOnlySpan<BoundType?> types, BoundType? declaring)
            => condition < clauses.Count ? this.CheckConstraints(clauses, SubstitutionOf(function, declaring, types[..count], frame.Lengths[..count]), scope, site, only: condition)
                : this.CheckTypeConstraints(types[condition - clauses.Count]!, scope, site);
    }

    // Whether a condition of `function`, its clause of that number or after them the formation of a slot's Type, names one of `slots`; the container is the number after
    // the function's own slots. One that asks a relation and no value names one of `related` instead: a formation, which holds of the Type in S already, and a Callable,
    // whose Origin part is what its signatures' Origins outlive (SPEC 15.6.1), so that the names answer both of a slot that S binds one Type.
    private bool ConditionNames(FunctionKoto function, int condition, SlotSet slots, SlotSet related)
    {
        var count = function.GenericArguments.Count;
        return condition >= function.TypeConstraints.Count ? related.Contains(condition - function.TypeConstraints.Count) : Names(HirTables.Constraint((IsKoto)function.TypeConstraints[condition]));

        bool Names(BoundConstraint? clause)
            => clause is not null && (Holds(clause.Subject, clause.Kind) || Holds(clause.RequiredType, clause.Kind) || Holds(clause.Contract?.Type, clause.Kind) || Names(clause.Left) || Names(clause.Right));

        bool Holds(BoundType? type, ConstraintKind kind)
        {
            var asked = kind == ConstraintKind.Callable ? related : slots;
            return type is not null && (this.MentionsSlots(type, function, asked) ||
                (asked.Contains(count) && DeclaringContainer(function) is { } container && this.MentionsSlots(type, container, this.AllSlots(CallSlotCount(container)))));
        }
    }

    // Whether a Type names a local region in any part, a Function Type's included.
    private bool NamesLocalRegion(BoundType? type)
    {
        foreach (var origin in this.NamedOrigins(type))
        {
            if (IsLocalRegion(origin))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.1: the answer of a site that owes nothing (SelectReferenceAt) for slots whose values a later line decides: each slot in `met` the common Type of its
    // bindings, in the order of S's parts, or none. Temporary, until the outer selection owes what it drops (PLAN G379 (b)).
    private void MeetReferenceSlots(Koto use, FunctionKoto function, SlotFrame frame, Span<BoundType?> met)
    {
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            met[i] = frame.Bindings(i) is { } newest ? Common(newest) : frame.Types[i];
        }

        BoundType? Common(SlotBinding node)
            => node.Next is null ? node.Type : Common(node.Next) is { } before ? this.CommonOriginType(before, node.Type, use, out _) : null;
    }

    // SPEC 9.7.1 (selfcall F1): a reference's container slots, after its own, fixed to its container occurrence's arguments as a call's
    // are (SeedDeclaringSlots); none for a function whose container has no slots.
    private void SeedReferenceContainer(FunctionKoto function, BoundType? container, SlotFrame frame)
    {
        if (CallSlotCount(function) != function.GenericArguments.Count)
        {
            _ = this.SeedDeclaringSlots(function, container, function.GenericArguments.Count, false, frame);
        }
    }

    // SPEC 10.5, 10.8: binds a reference's slots from the parameters of S and, with `result`, from its result: a slot keeps its first binding
    // and records each (Infer; PlaceReferenceSlots reads them). Explicit arguments bind first, as a call's
    // (FixCallSlots): a written Type argument is its slot's fixed binding before S is matched, so S's parts agree with it in structure
    // alone (Infer) and are no evidence for a binder it fixes (IsSource); one that omits an Origin is the binding from S, which solves
    // that Origin (SPEC 15.4.4), so its slot is bound from S and compared after (ExplicitReferenceAgrees), as a written length is.
    private bool InferReferenceSlots(in FnSig signature, FunctionKoto function, BoundType required, SlotFrame frame, BoundType? container, bool result, GenericsKoto? explicitReference)
    {
        frame.ClearTypes(FrameWidth(function));
        frame.ClearLengths(FrameWidth(function));
        for (var i = 0; explicitReference is not null && i < function.GenericArguments.Count; i++)
        {
            if (function.GenericArguments[i] is not LengthParameterKoto && HirTables.TypeOf(explicitReference.TypeArguments[i]) is { } written && !OmitsOrigins(written))
            {
                frame.SetType(i, written);
                frame.SetFixedType(i, written);
            }
        }

        this.SeedReferenceContainer(function, container, frame);

        var count = function.Parameters.Count + (result ? 1 : 0);
        var sources = new ReferenceSources(signature, function, required, container, frame, count);
        var open = this.RentSlotSet(count);
        for (var i = 0; i < count; i++)
        {
            open.Add(i);
        }

        var matched = this.SettleSources(ref sources, ref open, out _);
        this.ReturnSlotSet(open);
        if (matched)
        {
            this.EnterJointSplitPart(); // What follows the parts (the written arguments' agreement, the proof, the contract) reads them all.
        }

        return matched;
    }

    // The sources of a reference's solve (SPEC 10.5, 10.8; InferReferenceSlots): each parameter of its signature beside S's, then its
    // result, where it is one, beside S's.
    private struct ReferenceSources(FnSig signature, FunctionKoto function, BoundType required, BoundType? container, SlotFrame frame, int count) : ISolveSources
    {
        private ulong? wildcards; // The parts that failed where written (RefutedSignatureParts), asked at the first misfit.

        public readonly SlotFrame Frame => frame;

        public readonly int Stages => 1;

        public readonly int First(int stage) => stage * count;

        public bool Read(Binding binding, int source, int began, ref SlotSet open)
        {
            // DECISIONS BU-240 with rule W (BU-79; C-359 E2): each parameter and the result is a part of the check a split search
            // judges. One whose own Type or match formed no Type is unknown, and the next part is judged, so that a part
            // which reads no unformed formation still fails by itself.
            var last = source == function.Parameters.Count;
            binding.EnterSplitPart();
            if ((last ? signature.Result : binding.ParameterOf(signature, source)) is not { } written)
            {
                return binding.SplitPartUnknown();
            }

            // SPEC 23.1.2 (rule W): a part whose own written Type failed is a wildcard: its misfit fails nothing; the reference reads the
            // candidate's verdict after its comparison (FunctionReferenceApplicability).
            var part = binding.CallMemberPattern(written, container);
            return binding.InferReferencePart(part, last ? RequiredResult(part, required.Components[1]) : required.Components[0].Components[source], new(function), frame) ||
                RefutedPart(this.wildcards ??= binding.RefutedSignatureParts(function), source);
        }
    }

    // SPEC 10.5, 10.8: one part of a reference's signature matched against its part of S (InferReferenceSlots), as a part of the
    // check a split search judges (DECISIONS BU-240): unknown, so true, where it formed no Type and no place refused it (AtPlace); one that
    // bound a slot in its case hands its reads to the later parts, which read that binding (CarrySplitPart).
    private bool InferReferencePart(BoundType part, BoundType actual, SolveBinder binder, SlotFrame frame)
    {
        var (stamp, start) = (this.splitPartStamp, this.EvidenceMark with { Writes = this.splitPartMark });
        var count = CallSlotCount(binder.Declaration);
        var bound = this.splitOpen ? SlotBindings(frame, count) : null;
        var matched = this.AtPlace(start, this.Infer(part, actual, binder, frame, inferOrigins: true, lengths: true, structural: true));
        if (bound is not null && !bound.AsSpan().SequenceEqual(SlotBindings(frame, count), ReferenceEqualityComparer.Instance))
        {
            this.CarrySplitPart(stamp);
        }

        return matched || this.RestsSince(start); // The match's own layers moved the part's mark.
    }

    // SPEC 10.5, 10.8, 15.6.1: whether the explicit arguments agree with S's bindings. A Type argument that omits no Origin fixed its slot,
    // with which S's parts agreed in structure (Infer): the Item keeps the written Type. One that omits an Origin is the written Type with S's
    // Origin at each place it omits (StatedPlaceType), which local inference solves from S (SPEC 15.4.4); a binding of another structure states
    // none of it. A length is one of S's.
    private bool ExplicitReferenceAgrees(GenericsKoto explicitReference, SlotFrame frame, int count, FunctionKoto function, BindingScope scope)
    {
        for (var i = 0; i < count; i++)
        {
            var syntax = explicitReference.TypeArguments[i];
            if (function.GenericArguments[i] is LengthParameterKoto)
            {
                if (!this.IsLengthArgument(syntax, scope) || this.BindLength(syntax, scope) is not { } length ||
                    (frame.Lengths[i] is { } inferred && !ReferenceEquals(inferred, length)))
                {
                    return false;
                }

                frame.SetLength(i, length);
                continue;
            }

            if (this.IsLengthArgument(syntax, scope))
            {
                return false;
            }

            if (HirTables.TypeOf(explicitReference.TypeArguments[i]) is not { } written)
            {
                return false;
            }

            if (frame.Types[i] is not { } bound || !OmitsOrigins(written))
            {
                frame.SetType(i, written);
                continue;
            }

            var solved = this.StatedPlaceType(bound, written);
            if (!SameExceptOmittedOrigins(this.types, written, solved))
            {
                return false;
            }

            frame.SetType(i, solved);
            for (var node = frame.Bindings(i); node is not null; node = node.Next)
            {
                node.Type = this.StatedPlaceType(node.Type, written); // Each binding, for the place they share (PlaceReferenceSlots).
            }
        }

        return true;
    }

    // SPEC 15.4.4: an Origin that a written Type argument omits is an inference variable of the local whose initializer holds the
    // reference; the selected binding from S solves it, as an initializer's acquisition bounds it, read at the reference (SuppliedAtUse:
    // the one reading, which the alias keeps, as a fit's bound is read at its use; the owner's O-385 (a)). Elsewhere it stays unsolved.
    private void SolveOmittedOrigins(BoundType written, BoundType binding, Koto use)
    {
        if (ReferenceEquals(written, binding))
        {
            return;
        }

        this.termWalks++;
        this.SolveOmittedOrigin(written.Origin, binding.Origin, use);
        for (var i = 0; i < written.OriginArguments.Count && i < binding.OriginArguments.Count; i++)
        {
            this.SolveOmittedOrigin(written.OriginArguments[i], binding.OriginArguments[i], use);
        }

        for (var i = 0; i < written.Components.Count && i < binding.Components.Count; i++)
        {
            this.SolveOmittedOrigins(written.Components[i], binding.Components[i], use);
        }
    }

    private void SolveOmittedOrigin(BoundOrigin? written, BoundOrigin? binding, Koto use)
    {
        if (written is { Kind: OriginKind.Inference } atom && binding is not null && !ReferenceEquals(atom, binding) && this.OpenInitializer(atom, use) is { } local)
        {
            this.BoundInitializerOrigin(local, atom, this.SuppliedAtUse(binding, use, RegionCases.Every), use, BorrowPattern.None);
        }
    }

    // SPEC 10.6, 15.3.6: the slot that only per-call Origins of S would satisfy. The slots are bound as a call of the reference would bind
    // them: from the parameters of S, meeting the Origins that two parameters give one slot, and a slot that no parameter binds from the
    // result of S. Some slot then holds per-call Origins of S and no other input Origin, a written Type argument differs from that binding
    // only in Origins it omits, the Constraints are Proven and the substituted signature fits S. A fixed Origin cannot satisfy that slot,
    // since a per-call Origin never becomes part of a bound argument.
    private (int Slot, ulong Parameters)? PerCallReferenceSlot(Koto use, BindingSymbol symbol, FunctionKoto function, BoundType required, BindingScope scope, GenericsKoto? explicitReference, BoundType? container)
    {
        var count = function.GenericArguments.Count;
        if (required.Binder is null)
        {
            return null;
        }

        var opened = this.OpenedSignature(required, null);
        var signature = new FnSig(function);
        var frame = this.infer.Rent(FrameWidth(function), use, scope);
        var fromResult = this.infer.Rent(FrameWidth(function), use, scope);
        try
        {
            if (!this.InferReferenceSlots(signature, function, opened, frame, container, false, explicitReference))
            {
                return null;
            }

            _ = this.PlaceReferenceSlots(use, function, null, frame, required); // Its contract below judges every Origin of a slot.
            fromResult.ClearTypes(FrameWidth(function));
            fromResult.ClearLengths(FrameWidth(function));
            this.SeedReferenceContainer(function, container, fromResult);
            if (signature.Result is not { } writtenResult ||
                !this.Infer(this.CallMemberPattern(writtenResult, container), RequiredResult(writtenResult, opened.Components[1]), new(function), fromResult, inferOrigins: true, lengths: true, structural: true))
            {
                return null;
            }

            _ = this.PlaceReferenceSlots(use, function, null, fromResult, required);
            (int Slot, ulong Parameters)? slot = null;
            for (var i = 0; i < count; i++)
            {
                if (function.GenericArguments[i] is LengthParameterKoto)
                {
                    var writtenLength = explicitReference is null ? null : this.BindLength(explicitReference.TypeArguments[i], scope);
                    if (frame.Lengths[i] is null)
                    {
                        frame.SetLength(i, fromResult.Lengths[i] ?? writtenLength);
                    }

                    if (frame.Lengths[i] is not { } argumentLength ||
                        (explicitReference is not null && !ReferenceEquals(writtenLength, argumentLength)))
                    {
                        return null;
                    }

                    continue;
                }

                var written = explicitReference is null ? null : HirTables.TypeOf(explicitReference.TypeArguments[i]);
                if (frame.Types[i] is null)
                {
                    frame.SetType(i, fromResult.Types[i] ?? written);
                }

                if (frame.Types[i] is not { } argument ||
                    (explicitReference is not null && (written is null || !SameExceptOmittedOrigins(this.types, written, argument))))
                {
                    return null;
                }

                var perCall = 0UL;
                var foreign = false;
                InputOrigins(argument, opened.Components[0], use, false, ref perCall, ref foreign);
                if (foreign)
                {
                    return null;
                }

                if (perCall != 0 && slot is null)
                {
                    slot = (i, perCall);
                }
            }

            if (slot is not { } found || this.ReferenceArgumentProof(function, frame.Types, scope, container, use, frame.Lengths) != ConstraintProof.Proven)
            {
                return null;
            }

            return this.ReferenceContract(use, symbol, required, container, frame).Proof == ConstraintProof.Proven && this.CheckSignatureTypeConstraints(function, use) == ConstraintProof.Proven ? found : null;
        }
        finally
        {
            this.infer.Return(fromResult);
            this.infer.Return(frame);
        }
    }

    // SPEC 10.7, 15.3.7: the whole contract of `symbol`, its slots those of `frame`, against S. No reader forms its region conjuncts (the
    // erasure forms its own, ErasesToFunction).
    private OwedContract ReferenceContract(Koto use, BindingSymbol symbol, BoundType required, BoundType? container, SlotFrame frame)
    {
        var rows = this.comparisonRows.Count;
        var owed = this.ContractFits(use, symbol, this.ContractComparison(required, this.comparisonRows), container, null, frame);
        this.DropComparisonRows(rows);
        return owed;
    }

    // SPEC 10.4, 10.5.3, 10.7, 15.6.1 (PLAN G379 (b)): whether the signature of `symbol`, its slots those of `frame`, fits S in structure, part by
    // part, every Origin equal: an input is S's Type, where Never is a Type like any other (SameStructuralPart), and the result fits S's as a
    // value does (FitsStructuralPartAt). `operations` takes the inputs, by whose structure SelectBest ranks the rows that fit. A part that failed where
    // written is compared with nothing and has no operation (RefutedSignatureParts): the reader reads that verdict itself (rule W). While S is
    // open, so is a part that holds an application of a pair binder that nothing told: it has no Type yet (SPEC 10.5.3, 10.8), and the others
    // are compared.
    // `misfit` is the first part's own failure, none where the parts that do not fit rest on a limit's record (RelationWalk.Held) or form no Type.
    private bool ReferenceSignatureFits(Koto use, BindingSymbol symbol, BoundType required, BoundType? container, SlotFrame? frame, Span<BoundArgumentOperation> operations, out ComparisonFailure misfit)
    {
        misfit = default;
        var function = (FunctionKoto)symbol.Declaration;
        var (signature, count) = (new FnSig(function), function.Parameters.Count);
        var wildcards = this.RefutedSignatureParts(function);
        var fits = true;
        this.CarrySplitPart(this.splitPartStamp);
        for (var i = 0; i <= count; i++)
        {
            if (RefutedPart(wildcards, i))
            {
                continue;
            }

            // DECISIONS BU-240: each input and the result is a part of the check a split search judges, formed on its own; one that forms no Type
            // leaves the row to that search (SplitState).
            this.EnterSplitPart();
            var written = i < count ? this.ParameterOf(signature, i) : symbol.Type;
            if (required.ContainsOpenSlot && written is not null && frame is { } slots && this.HasOpenApplication(written, function, slots))
            {
                continue;
            }

            if (this.ReferencePart(written, function, container, frame, use) is not { } part)
            {
                return false;
            }

            ComparisonFailure failure;
            if (i < count ? this.SameStructuralPart(part, required.Components[0].Components[i], use, out failure) : this.FitsStructuralPartAt(part, required.Components[1], use, out failure, out _))
            {
                if (i < count && !operations.IsEmpty)
                {
                    operations[i] = new(null, null, part, ArgumentOperationKind.Value, ArgumentAdaptation.Exact); // References adapt nothing and use no default.
                }

                continue;
            }

            fits = false;
            if (failure.Kind == ComparisonFailureKind.None)
            {
                continue; // A later part may fail on its own.
            }

            if (this.splitOpen && FailedMember(written!, failure) is { } member)
            {
                this.EnterSplitPart(); // The member of a nested Callable that misfits is the failing part (as ContractFits' BlameMisfit).
                _ = this.ReferencePart(member, function, container, frame, use);
            }

            misfit = failure.Within(i < count ? (byte)(i + 1) : ComparisonFailure.ResultStep);
            return false;
        }

        return fits;
    }

    // A declared part of `function`, or a member of one, as a reference to it reads it in the use's view: its slots from `frame`, those of a
    // function without its own from its container's occurrence.
    private BoundType? ReferencePart(BoundType? written, FunctionKoto function, BoundType? container, SlotFrame? frame, Koto use)
    {
        var generic = function.GenericArguments.Count;
        var bound = written is null ? null
            : frame is not { } slots ? this.MemberType(written, container) : this.Substitute(written, SubstitutionOf(function, container, slots.Types[..generic], slots.Lengths[..generic]));
        return bound is null ? null : this.ContractType(bound, this.ConstraintScope(use));
    }

    // A substitution must be a valid complete Type, and the Constraints hold for it, as for a call (SPEC 8.1.3, 10.1 step 5). The callee's
    // own declared signature is a judgment of its own (CheckSignatureTypeConstraints), which each reader reads beside this proof: a
    // reference's candidate last (FunctionReferenceApplicability), an Item first (FunctionItems). With `apart`, the clauses and these slots' Types are ValuedArgumentProof's.
    private ConstraintProof ReferenceArgumentProof(FunctionKoto function, ReadOnlySpan<BoundType?> arguments, BindingScope scope, BoundType? container, QuerySite site, ReadOnlySpan<BoundLength?> lengths = default, SlotSet? apart = null)
    {
        var count = function.GenericArguments.Count;
        var proof = apart is not null ? ConstraintProof.Proven
            : this.CheckConstraints(function.TypeConstraints, SubstitutionOf(function, container, arguments[..count], lengths.IsEmpty ? default : lengths[..count]), scope, site);
        var clauses = this.TakeUnknownFact(); // The clause list's U fact, for the reference's record.
        var held = this.HoldClause(null); // Each clause list's clause fact (G351a), for the reference's record and its trial's (G352).
        proof = CombineProof(proof, this.ProveMemberConditions(HirTables.Symbol(function)!, container, scope, site), true);
        held = this.HoldClause(held);
        if (container is not null)
        {
            proof = CombineProof(proof, this.CheckTypeConstraints(container, scope, site), true);
            held = this.HoldClause(held); // A Type's formation leaves its clause fact (G354 (2)).
        }

        for (var i = 0; i < count; i++)
        {
            var argumentProof = function.GenericArguments[i] is LengthParameterKoto
                ? i < lengths.Length && lengths[i] is { } length && this.ProveLength(length, scope.Function) ? ConstraintProof.Proven : ConstraintProof.Refuted
                : apart is { } own && own.Contains(i) ? ConstraintProof.Proven : this.CheckTypeConstraints(arguments[i]!, scope, site);
            proof = CombineProof(proof, argumentProof, true);
            held = this.HoldClause(held);
        }

        // Length expressions in a declaration signature may defer formation until its arguments are fixed. A reference
        // binds them now, just as a direct call does; its mere creation cannot publish a signature with an invalid length.
        if (!lengths.IsEmpty && ItemTypeArgumentCount(function) != count)
        {
            var signature = new FnSig(function);
            proof = CombineProof(proof, Formed(signature.Result, arguments[..count], lengths[..count]), true);
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                proof = CombineProof(proof, Formed(this.ParameterOf(signature, i), arguments[..count], lengths[..count]), true);
            }
        }

        this.LeaveUnknown(clauses, proof);
        this.LeaveClause(held, proof);
        return proof;

        ConstraintProof Formed(BoundType? written, ReadOnlySpan<BoundType?> slots, ReadOnlySpan<BoundLength?> slotLengths)
            => written is not null && this.Substitute(written, SubstitutionOf(function, container, slots, slotLengths)) is { } bound &&
                this.ProveTypeLengths(bound, scope.Function)
                ? ConstraintProof.Proven : ConstraintProof.Refuted;
    }

    // EV (SPEC 10.5.3; DECISIONS R7-M132 row 8): a reference row's trial at S. It returns the row's verdict and writes the facts it
    // failed with (ConstraintFailure, ReferenceFailure); its slots are `boundFrame`, the row's own frame. Its contract is not a call's
    // trial's (no argument, no adaptation: 10.7 compatibility), so it stays the form's own (TryCandidate is a call's). `site` asks its proofs (owing in the reference's own selection, BindFunctionReference).
    private CandidateApplicability FunctionReferenceApplicability(Koto use, ref EvaluatedCandidate row, BoundType required, BindingScope scope, QuerySite site, Span<BoundArgumentOperation> operations = default, SlotFrame? boundFrame = null)
    {
        var symbol = row.Symbol!;
        var function = (FunctionKoto)symbol.Declaration;
        (row.ConstraintFailure, row.ReferenceFailure) = (null, default);
        var parameters = required.Components[0];
        var explicitReference = KotoHelper.UnwrapParentheses(use) as GenericsKoto;
        if (parameters.Components.Count != function.Parameters.Count ||
            (explicitReference is not null && explicitReference.TypeArguments.Count != function.GenericArguments.Count))
        {
            row.ReferenceFailure = row.ReferenceFailure with { Contract = ComparisonFailure.Shape }; // PLAN G515: S's shape (SPEC 10.5.3 step 1).
            return CandidateApplicability.Inapplicable;
        }

        var generic = function.GenericArguments.Count;
        var container = this.ReferenceContainer(use, symbol);
        SlotFrame? frame = generic == 0 ? null : boundFrame ?? this.infer.Rent(FrameWidth(function), use, scope);
        try
        {
            var proof = ConstraintProof.Proven;
            if (frame is { } bound)
            {
                if (!this.BindReferenceArguments(use, ref row, function, required, bound, scope, site, explicitReference, container, out proof))
                {
                    return CandidateApplicability.Inapplicable;
                }

                // The fact ReferenceArgumentProof left, taken before the comparison's proofs drop it.
                row.ConstraintFailure = proof is ConstraintProof.Proven or ConstraintProof.Error ? null : ClauseFailure(this.TakeClauseFact(use), null);
            }

            // SPEC 10.1, 10.4 (PLAN G1745): a row with an Unknown Constraint is compared, and at a closed S ranked, like any other, so that it
            // neither wins nor refuses the reference by a missing proof; the selected one's is judged by BindFunctionReference. A row that
            // misfits keeps the flag for the split search alone (SplitStateRests).
            if (proof is ConstraintProof.Proven or ConstraintProof.Unknown && !this.ReferenceSignatureFits(use, symbol, required, container, frame, operations, out var misfit))
            {
                row.ReferenceFailure = row.ReferenceFailure with { Contract = misfit }; // PLAN G515: kept where it fails.
                (row.PremiseUnknown, row.ConstraintFailure) = (proof == ConstraintProof.Unknown, null);
                return CandidateApplicability.Inapplicable;
            }

            // A bound enclosing Type can supply conditions even when the function has no own slots.
            if (frame is null && (proof = this.ReferenceArgumentProof(function, [], scope, container, site)) is ConstraintProof.Refuted or ConstraintProof.Unknown)
            {
                row.ConstraintFailure = ClauseFailure(this.TakeClauseFact(use), null);
            }

            // SPEC 10.5.3, 23.1.2 (DECISIONS Q13 rule W): the declared signature, read last, once every part whose own Type did not fail
            // fits S (one whose own Type failed is a wildcard there) and every clause holds. One Refuted where it is written is then the
            // only failure, read from the failed input: FailedSignature, never selected; an Error is the candidate's Error. A clause
            // refuted beside a failed signature fails the candidate first, so the reference keeps that clause's record, beside an Error
            // verdict too (an independent record, where a proof combining both was Error and rested).
            if (proof == ConstraintProof.Proven && (proof = this.CheckSignatureTypeConstraints(function, use)) == ConstraintProof.Refuted)
            {
                return CandidateApplicability.FailedSignature;
            }

            row.PremiseUnknown = proof == ConstraintProof.Unknown;
            return proof switch
            {
                ConstraintProof.Proven or ConstraintProof.Unknown => CandidateApplicability.Applicable,
                ConstraintProof.Refuted => CandidateApplicability.Inapplicable,
                _ => CandidateApplicability.Error,
            };
        }
        finally
        {
            if (frame is { } rented && boundFrame is null)
            {
                this.infer.Return(rented);
            }
        }
    }
}
