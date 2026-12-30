// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Function Types and their conversions (SPEC 7.7.4, 8.10, 10.7, 15.3.7, 15.6.4).
// - Responsibility: a Function Type's syntax (BindFunctionType), which gives the Type its per-call binder (BoundType.Binder, the one
//   answer to whose per-call inputs a Function Type's are); a nested signature's written result's formation, a Function Type's and an
//   anonymous function's (FormNestedResult; SPEC 15.3.4, DECISIONS R4-M162); the shape of a signature's per-call inputs (SignatureOwner,
//   InputOrigins); the erasure of a Closure or Function Item to a common
//   Function Type (ErasesToFunction, and ErasureSignatureFits, its signature part that applicability reads); and the solved
//   comparison of a named function's contract with a required signature (ContractFits), of every part, one that failed where written
//   too: none of its readers reads the signature's own verdict (SPEC 23.1.2, DECISIONS Q13 rule W).
// - Inputs: the Types compared, the use whose premises the comparison reads, the Type relation (Binding.TypeRelations) and, for a
//   Closure's erasure, the graph of its call's contract (TyCtxt.Premises).
// - Outputs: the verdicts.
// - Invariants: an erasure's Shared receiver (SharedReceiver), the structural part of its signature and a result that depends on its
//   receiver (ReceiverIndependence) decide applicability; its Origin part, its Owned part and a contract past its limits are judged
//   after selection, by the conversion (SPEC 10.1).
// - Prohibitions: the Type relation's walk stays in Binding.TypeRelations.Walk.cs; these judgments call its entries.
public sealed partial class Binding
{
    // The declaration whose own per-call inputs the signature of a Function Item or closure names (SPEC 8.10), below the callee's
    // acquisition layers (CallableCore).
    internal static Koto? SignatureOwner(BoundType callee)
        => CallableCore(callee) is { Kind: BoundTypeKind.FunctionItem or BoundTypeKind.Closure, Symbol.Declaration: FunctionKoto declaration } ? declaration : null;

    // SPEC 10.5: the input Origins a slot binding holds, formed from the opened S (OpenedSignature), whose inputs are `parameters`. `perCall`
    // collects the parameters of S whose per-call Origin, the rigid outer Origin of a direct input that S quantifies, the binding holds,
    // alone or in a meet; `foreign` is any other input Origin, except one that a Function Type inside the binding quantifies itself (an
    // inner per-call Origin never escapes its Function Type) and an input Origin of a function enclosing the reference, which is fixed in
    // its body (SPEC 15.6.5), so a bound argument may hold it.
    private static void InputOrigins(BoundType type, BoundType parameters, Koto use, bool nested, ref ulong perCall, ref bool foreign)
    {
        Origin(type.Origin, parameters, use, nested, ref perCall, ref foreign, 0);
        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            Origin(type.OriginArguments[i], parameters, use, nested, ref perCall, ref foreign, 0);
        }

        nested |= type.Kind == BoundTypeKind.Function;
        for (var i = 0; i < type.Components.Count; i++)
        {
            InputOrigins(type.Components[i], parameters, use, nested, ref perCall, ref foreign);
        }

        static void Origin(BoundOrigin? origin, BoundType parameters, Koto use, bool nested, ref ulong perCall, ref bool foreign, int depth)
        {
            if (origin is null)
            {
                return;
            }

            if (origin.Kind == OriginKind.Intersection)
            {
                for (var i = 0; i < origin.Operands.Count && depth < 64; i++)
                {
                    Origin(origin.Operands[i], parameters, use, nested, ref perCall, ref foreign, depth + 1);
                }

                return;
            }

            if (origin.Kind != OriginKind.Input)
            {
                return;
            }

            if (origin.IsRigid && origin.InputIndex < Math.Min(parameters.Components.Count, 64) && ReferenceEquals(parameters.Components[origin.InputIndex].Origin, origin))
            {
                perCall |= 1UL << origin.InputIndex;
            }
            else if (!(nested && origin.Binder is FunctionTypeKoto && !origin.IsRigid) && !(origin.Declaration is FunctionKoto owner && IsWithin(use, owner)))
            {
                foreign = true;
            }
        }
    }

    // SPEC 15.4.4: whether a written Type argument is the binding except in Origins it omits, which local inference would solve.
    private static bool SameExceptOmittedOrigins(TyCtxt types, BoundType written, BoundType binding)
    {
        if (ReferenceEquals(written, binding))
        {
            return true;
        }

        if (!types.SameExceptOrigins(written, binding) || !Omitted(written.Origin, binding.Origin))
        {
            return false;
        }

        for (var i = 0; i < written.OriginArguments.Count; i++)
        {
            if (!Omitted(written.OriginArguments[i], binding.OriginArguments[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < written.Components.Count; i++)
        {
            if (!SameExceptOmittedOrigins(types, written.Components[i], binding.Components[i]))
            {
                return false;
            }
        }

        return true;

        static bool Omitted(BoundOrigin? written, BoundOrigin? binding) => ReferenceEquals(written, binding) || written?.Kind == OriginKind.Inference;
    }

    // SPEC 15.4.4: whether a written Type argument omits an Origin, an inference variable that the binding from S solves.
    private static bool OmitsOrigins(BoundType written)
    {
        if (!written.CarriesOrigin)
        {
            return false;
        }

        if (written.Origin?.Kind == OriginKind.Inference)
        {
            return true;
        }

        for (var i = 0; i < written.OriginArguments.Count; i++)
        {
            if (written.OriginArguments[i].Kind == OriginKind.Inference)
            {
                return true;
            }
        }

        for (var i = 0; i < written.Components.Count; i++)
        {
            if (OmitsOrigins(written.Components[i]))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.7: the member of a declared Type that a contract walk's failure names by its path through nested Callable signatures
    // (ComparisonFailure.Path: one step per member, the outermost highest; a parameter n + 1 or the result), or null where the
    // failure is the Type's own or its path leaves the Function Types.
    private static BoundType? FailedMember(BoundType declared, in ComparisonFailure failure)
    {
        var member = declared;
        for (var depth = failure.Depth - 1; depth >= 0; depth--)
        {
            var step = (byte)(failure.Path >> (8 * depth));
            if (member is not { Kind: BoundTypeKind.Function, Components: [var inputs, var result] })
            {
                return null;
            }

            if (step != ComparisonFailure.ResultStep && (step == 0 || step > inputs.Components.Count))
            {
                return null;
            }

            member = step == ComparisonFailure.ResultStep ? result : inputs.Components[step - 1];
        }

        return failure.Depth == 0 ? null : member;
    }

    // SPEC 7.7.4: whether a value of `actual` at `expected` is an erasure's pair, a Closure or Function Item at a Function Type, whatever
    // its judgment (ErasesToFunction).
    private static bool IsErasure(BoundType actual, BoundType expected)
        => actual.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && expected.Kind == BoundTypeKind.Function;

    // SPEC 7.7.4: an erasure's receiver condition, its source's minimum receiver Shared (ClosureDef.Receiver, classified with its body);
    // an Item, or a Closure with no signature, has none.
    private static bool SharedReceiver(BoundType actual) => (ClosureDef.Of(actual)?.Receiver ?? SemanticsKind.Ref) == SemanticsKind.Ref;

    // SPEC 7.7.4, 17.3: the plan of a try at `use` whose failure path erases its error (ErrorFit (Move, Erasure)), a failure value with
    // no node. The failure path's own check judges that erasure with FailureType withheld, published once it passes (CheckErrorFit at
    // binding; its deferred Owned part, JudgeErasedOwned at Final); a consumer erases the try's value only after BindTry, the plan then
    // settled, rejected (ErrorFit withdrawn) or waiting for its function's result (ErrorFit still default). RecordErasure and
    // JudgeErasedOwned read it.
    private static TryPlan? ErasingFailurePath(Koto use)
        => use is TryKoto attempt && HirTables.TryPlanOf(attempt) is { ErrorFit.Adaptation: HirAdaptation.Erasure } plan ? plan : null;

    // DECISIONS BU-240 (temporary, PLAN G886): whether a Closure or Function Item value at a common Function Type carries the located limit
    // its erasure reported for an unformed split (ErasesToFunction).
    private bool RestsOnErasure(Koto node, BoundType actual, BoundType expected)
        => this.RecordedFailure(node) == BindingRequirement.Unsupported && IsErasure(actual, expected);

    // SPEC 10.7, 15.3.7: the whole-contract comparison ContractFits judges, its required signature read at `use` as the
    // implementation's is (CallableContractType; SPEC 8.2.3) and opened (OpenedSignature), without an
    // implementation signature (it solves the implementation's Origins itself): every proof, its solve's too, assumes the required
    // signature's own well-formedness (the owner's (a)), and `rows` is the sink of the reader that builds it (CallableInstance.Rows; null: a
    // region conjunct is not proven).
    private CallableInstance ContractComparison(BoundType required, Koto use, List<BindingObligation>? rows, BoundType? actual = null)
        => new(this.OpenedSignature(this.CallableContractType(required, this.ConstraintScope(use)), null), required.Binder, null) { Rows = rows, Supplies = this.Supplies(required, rows, actual) };

    // SPEC 7.7.4: a concrete Closure or Function Item converts to an expected common Function Type when its minimum receiver is Shared, its
    // contract fits under its conditions (DefinitionContractFits), its environment is Owned and its result contract does not
    // depend on its receiver (ReceiverIndependence). Initializations, returns and call arguments share this judgment. A failure publishes
    // its first failed part for its record (erasureOutcomes): the receiver, the signature's structure and the receiver dependence, the
    // consumer's Type mismatch; Owned (its Error's cause held, its member named) and a condition, the value's own failure, recorded at its
    // use (RecordErasure; DECISIONS BU-107): at `node`, on which every consumer rests (a call argument, a payload, a Tuple or array
    // element, a grouping, a join arm), or beside a try whose failure value it converts. The conversion at the value is a reader of its
    // comparison's region conjuncts: it forms them as the body's rows when the signature fits (FormComparisonRows). An Owned part whose
    // proof read a region with no answer yet (ValueIn's deferral fact, while a body is bound) is no verdict: the erasure's obligation
    // (BindingObligationKind.Owned), judged once the body is bound (JudgeErasedOwned; the owner's O-471 (a)), its other parts judged here.
    // A proof given while the body is bound decides here, over the bounds recorded so far, and is judged again there wherever the environment
    // names an Origin: a later line can still bound a `var` whose region a call's region has for a source (SPEC 15.3.6, 8.3.3; PLAN G2297).
    // `failure` is the failed erasure's for its consumer's record (DecideErasure; OE-417).
    private bool ErasesToFunction(Koto node, BoundType actual, BoundType expected, out ComparisonFailure failure)
    {
        var unformedMark = this.unformedWrites;
        var rows = this.comparisonRows.Count;
        var contract = this.ErasureFits(actual, expected, node, this.comparisonRows);
        if (this.UnformedSince(unformedMark))
        {
            // DECISIONS BU-240 (temporary, PLAN G886): the Item's signature rests on a Type no binding represents (ItemSignatureFits), so the
            // conversion is one located Unsupported_Kd, which forms no comparison row; its environment is still judged
            // (FailErasedOwned), that record the node's one.
            this.DropComparisonRows(rows);
            if (!this.FailErasedOwned(node, actual, expected))
            {
                _ = this.RecordErasure(node, BindingRequirement.Unsupported, [], unresolved: true);
            }

            failure = ComparisonFailure.Shape;
            return false;
        }

        if (contract.Proof == ConstraintProof.Proven)
        {
            this.FormComparisonRows(rows);
        }
        else
        {
            this.DropComparisonRows(rows); // A Function Item's contract (ContractFits) fails after the rows its earlier conditions left.
        }

        return this.DecideErasure(node, actual, expected, contract, out failure);
    }

    // SPEC 7.7.4: an erasure's decision from the verdict of its receiver and signature part (`contract`, with the failure of a
    // signature that does not fit), and its published outcome. The verdict is ErasesToFunction's own (ErasureFits), or a Function
    // reference's, whose candidate search decided that its bound Item's signature meets the required Type in no case of its split
    // (BindFunctionReference; DECISIONS BU-240, temporary, PLAN G886), so that decision is not searched a second time. SPEC 8.3.2
    // Conjunction, 23.1.2 (OE-419): the parts join by CombineProof's conjunction (FitProof): the signature's independent misfit decides
    // before Owned; a held signature (its walk held a rested side and failed nowhere else) waits for Owned's own outcome and is then the
    // Shape part, held. `published` is the join's failure, which a consumer's record passes on (FailMismatch, RestedFit; OE-417): the
    // signature walk's where the erasure failed at its signature (the Condition part, or the Shape part at its failing pair), none where
    // the signature is held, a Shape at every other part. A failed condition is recorded beside a failed Owned part, whose outcome it
    // leaves (SPEC 23.1.2: Owned reads the environment, the condition the signature, neither the other's verdict).
    private bool DecideErasure(Koto node, BoundType actual, BoundType expected, in OwedContract contract, out ComparisonFailure published)
    {
        published = default;
        var (fits, failure) = (contract.Proof == ConstraintProof.Proven, contract.Failure);
        var unformedMark = this.unformedWrites;
        var signature = this.ClosureSignature(actual) ?? this.FunctionItemSignature(actual);
        this.unformedWrites = unformedMark; // An Item that no case of its split fits fails by itself (ItemSignatureFits).
        OwnedFact owned = default;
        var independence = ConstraintProof.Proven;
        var shape = signature is null || (!fits && failure.Kind != ComparisonFailureKind.Constraint && !this.SameStructuralPart(expected, signature, node, this.ConstraintScope(node), out _)); // A clause is owed once the members fit (Owe).
        var proof = signature is null ? ConstraintProof.Refuted : contract.Proof;
        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        var part = !SharedReceiver(actual) ? ErasurePart.Receiver
            : shape && proof == ConstraintProof.Refuted ? ErasurePart.Shape
            : this.ProveErasedOwned(actual, node, this.formingBody, out owned) != ConstraintProof.Proven ? (shape ? ErasurePart.Shape : ErasurePart.Owned)
            : proof == ConstraintProof.Unknown ? ErasurePart.Shape
            : ErasurePart.Condition;
        // R7-O2 O2-F: a target Type naming a deferred slot's atom is a reading with no answer yet, as the deferral fact.
        var deferred = part == ErasurePart.Owned && (this.readsUnboundedRegion || this.DeferredAtomIn(expected) is not null) && this.formingBody.IsBody;
        this.readsUnboundedRegion = held;
        if (part == ErasurePart.Condition || deferred)
        {
            part = fits && (independence = this.ReceiverIndependence(actual)) != ConstraintProof.Proven ? ErasurePart.Dependence
                : proof == ConstraintProof.Unknown ? ErasurePart.Shape : ErasurePart.Condition;
        }

        if (independence == ConstraintProof.Error)
        {
            _ = this.RecordErasure(node, BindingRequirement.Unsupported, []); // A contract past its limits decides nothing: the located limit.
        }

        if (part == ErasurePart.Condition && fits)
        {
            if (deferred || (this.formingBody.IsBody && this.ErasureSubject(actual).MayNameOrigin))
            {
                this.AddObligation(new(BindingObligationKind.Owned, node, BindingDeadline.BodyOrigins, actual));
            }

            return true;
        }

        (this.erasureOutcomes ??= new())[(actual, expected)] = new(part, owned);
        published = part == ErasurePart.Condition ? failure
            : part != ErasurePart.Shape ? ComparisonFailure.Shape
            : proof == ConstraintProof.Unknown ? default
            : failure.Kind == ComparisonFailureKind.Shape ? failure : ComparisonFailure.Shape;
        if (part == ErasurePart.Owned)
        {
            this.FailOwnedConversion(actual, expected, node, node);
        }

        if (part == ErasurePart.Condition || (part == ErasurePart.Owned && failure.IsCondition))
        {
            this.RecordCondition(node, failure);
        }

        return false;
    }

    // SPEC 7.7.4, 17.3, 23.1.2 (DECISIONS BU-107, R7-M227): the one recorder of an erasure's value-side failure at its use: a limit
    // (Unsupported; no facts, `unresolved` for an unformed split), a failed condition (OriginContract; its OriginRecord), the Owned part
    // (its constraint family's failure; RecordOwned's facts) and a derived failure (InvalidConstraint; its cause). Where the use's value
    // is the erased value it fails the use, on which every consumer rests, by its family's rule, and answers true (FailDerived lists
    // the use). A try's failure value has no node: while its failure path's own check judges the error's erasure (ErasingFailurePath,
    // FailureType withheld), the try keeps its value, which comes from its operand alone (SPEC 17.3), the failure path fails in its
    // stead (its erasure withdrawn, ErrorFit), and the record is beside the try, a limit located there, a derived failure none.
    private bool RecordErasure(Koto use, BindingRequirement failure, ReadOnlySpan<ProblemFact> facts, bool unresolved = false)
    {
        if (ErasingFailurePath(use) is { FailureType: null } plan)
        {
            plan.ErrorFit = default;
            if (failure != BindingRequirement.InvalidConstraint)
            {
                this.RecordBeside(use, failure, facts.IsEmpty ? [LocatedFact(use, use.Span)] : facts);
            }

            return false;
        }

        if (failure == BindingRequirement.OriginContract)
        {
            this.RecordNumbered(use, failure, facts); // RecordOrigin's record: its node's failure, then the record numbered from 0.
        }
        else
        {
            this.RecordConstraint(use, failure, facts, unresolved ? BindingState.Unresolved : BindingState.Invalid);
        }

        return true;
    }

    // SPEC 7.7.4, 15.6.4 (the owner's O-28 (a), DECISIONS BU-116): whether a concrete Closure's result contract depends on its call
    // receiver: a Loan at the receiver's own layer may stand in the result by what the declarations say of the contract (TyCtxt.Premises, Rows).
    // The callables that it hands its body (Handed, StatedUnseen), which A5 adds at each call, are not asked: such a call stands in the
    // Closure's body, which is checked against the same premises, so a Loan of the receiver comes only to an Origin that the receiver's is
    // proven to outlive. Nothing proves that it outlives one of the environment's or of an input's, so that is the receiver's own or one below it,
    // as a meet with it: a position of the result, to which Rows lead. So what a graph leaves unread (FlowState) hides none of them:
    // past a bound every written Origin is still a position, and a projection of a known Self without a form, whose Self's Origins are none, has a
    // record of its own, or the call that gives it has. A Function Item has no receiver input (TyCtxt.HasReceiverInput); a Closure whose receiver is
    // asked for is Shared, so its input 0 has a layer. Proven when independent, Refuted when it depends; a graph without a node, past its limits
    // (PastNodes, PastStorage), decides nothing (Error): the located limit, at the erasure's value (ErasesToFunction).
    private ConstraintProof ReceiverIndependence(BoundType actual)
    {
        if (!this.types.HasReceiverInput(actual))
        {
            return ConstraintProof.Proven;
        }

        var signature = this.ClosureDefinitionSignature(actual)!;
        if (this.Positions(signature.Components[1]).IsEmpty)
        {
            return ConstraintProof.Proven; // A result without a position holds no Loan.
        }

        var contract = this.types.Premises(actual, signature, null, []); // A declaration's reading, no view (R4-M246).
        foreach (var node in contract.Nodes(ContractFlow.Result))
        {
            if (node >= 0 && contract.Has(contract.Rows, contract.Nodes(0)[0], node))
            {
                return ConstraintProof.Refuted;
            }
        }

        return contract.Origins.IsEmpty ? ConstraintProof.Error : ConstraintProof.Proven;
    }

    // SPEC 7.7.4, 10.7, 15.3.7, 15.6.1: the receiver and signature part of an erasure as its conversion reads it, under the premises
    // of `use`: a Closure's Shared receiver and its contract (DefinitionContractFits), a Function Item's contract (ItemSignatureFits).
    // ErasesToFunction's alone: every fit before it, a join source's late Type included (LateAdaptation), reads the structural part
    // (ErasureSignatureFits; ArgFlow ruling 184). `rows` takes the comparison's region conjuncts (CallableInstance.Rows).
    private OwedContract ErasureFits(BoundType actual, BoundType expected, Koto use, List<BindingObligation>? rows)
        => actual.Kind == BoundTypeKind.Closure
            ? expected.Kind == BoundTypeKind.Function && SharedReceiver(actual) && this.ClosureSignature(actual) is not null
                ? this.DefinitionContractFits(actual, expected, use, rows) : OwedContract.Refused // A part no walk decided fails on its own (OE-419).
            : expected.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.FunctionItem ? this.ItemSignatureFits(actual, expected, use, rows) : OwedContract.Refused;

    // SPEC 10.7, 15.3.7: a Function value converts to an expected Function Type of its storage where it meets it, as a Closure or a
    // Function Item erases (ErasesToFunction), also as a Tuple or array literal's element: a contract whose condition fails fails the
    // value with that conversion's own record, by its walk's facts (RecordMismatch), never a mismatch of the literal holding it (held
    // 353a12e81). A Closure's or Function Item's erasure that recorded its failed condition or Owned part, or the located limit of an
    // unformed split (ErasesToFunction; DECISIONS BU-240), is the value's failure. The value's Type at the position: null when it failed;
    // the expected Type when it converted, written to the node's own Type (unlike an erasure, which keeps the node's Type and publishes
    // HirTables.ErasedType for HIR's Erasure; subtyping inserts no operation, SPEC 3.8, so no adaptation records it), so every consumer's
    // fit (a declaration, a join, a store, a return) is identity and the conversion's comparison has one judge; otherwise its own.
    private BoundType? ConvertFunctionValue(Koto node, BoundType actual, BoundType expected)
    {
        if (this.RecordedFailure(node) == BindingRequirement.OriginContract || this.RestsOnErasure(node, actual, expected) ||
            (HirTables.State(node) == BindingState.Invalid && this.ErasureOf(actual, expected) is { Part: ErasurePart.Owned or ErasurePart.Condition }))
        {
            return null;
        }

        if (expected.Kind != BoundTypeKind.Function || actual.Kind != BoundTypeKind.Function || ReferenceEquals(actual, expected) ||
            !TyCtxt.StorageMatches(expected, actual))
        {
            return actual;
        }

        if (this.CheckTypeUse(actual, expected, node, OriginVariance.Covariant, out var failure))
        {
            HirTables.WriteMeaning(node, expected);
            return expected;
        }

        if (!failure.IsCondition)
        {
            return actual; // A limit (design-r2 A1) or a plain position stays the enclosing fit's record (S3Demo: at the declaration).
        }

        this.FailMismatch(node, node, actual, expected, failure);
        return null;
    }

    // SPEC 7.7.4, 10.5, 10.5.3, 10.7, 10.8, 15.6.1 (DECISIONS R4-M155, R4-M213; ArgFlow ruling 181): the signature part of an erasure,
    // which every fit before selection reads (a candidate trial, a checked part's query, FitPerCall, a join source's late Type:
    // LateAdaptation, ArgFlow ruling 184): the structural part of the
    // callable's signature's compatibility (FitsStructuralPartAt, every pre-selection fit's one entry), a Closure's with its Shared
    // receiver (SharedReceiver, a fact of its bound body) and a result that does not depend on it (ReceiverIndependence; past its limits
    // the conversion records it), a Function Item's alike. Its Origin and Loan contract and its Owned environment are the conversion's
    // alone (ErasesToFunction, ErasureFits), judged after selection at the argument, where a failure never selects another candidate. An Item whose signature formed a Type no
    // binding represents rests on its split as ItemSignatureFits does (DECISIONS BU-240, temporary, PLAN G886).
    private bool ErasureSignatureFits(BoundType actual, BoundType expected, Koto use, BindingScope scope) => this.ErasureSignatureFits(actual, expected, use, scope, out _);

    // The same fit with its signature's failure, which FitProof reads: none where only a rested part held it, Shape where no walk decided: the
    // receiver and a result that depends on it, which no value of a rested part changes, are asked before the walk.
    private bool ErasureSignatureFits(BoundType actual, BoundType expected, Koto use, BindingScope scope, out ComparisonFailure failure)
    {
        failure = ComparisonFailure.Shape;
        if (expected.Kind != BoundTypeKind.Function || actual.Kind != BoundTypeKind.FunctionItem)
        {
            return expected.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Closure && SharedReceiver(actual) &&
                this.ClosureSignature(actual) is { } closureSignature &&
                this.ReceiverIndependence(actual) != ConstraintProof.Refuted &&
                this.FitsStructuralPartAt(closureSignature, this.CompatibleSignature(closureSignature, expected), use, scope, out failure, out _);
        }

        var mark = this.unformedWrites;
        this.CarrySplitPart(this.splitPartStamp); // In a split search: what the enclosing part read before (the required Type) is handed on.
        if (this.FunctionItemSignature(actual) is { } itemSignature)
        {
            this.EnterSplitPart(); // The signature's inputs and result are parts of their own, each forming its own Type again.
            return this.FitsStructuralPartAt(itemSignature, this.CompatibleSignature(itemSignature, expected), use, scope, out failure, out _);
        }

        return this.UnformedSince(mark) && this.RestsOnSplitCases(
            mark, (actual, expected, use, scope), static (binding, check) => !binding.ErasureSignatureFits(check.actual, check.expected, check.use, check.scope));
    }

    // SPEC 7.7.4, 10.7: whether a Function Item's signature fits the required contract. DECISIONS BU-240 with rule W (BU-79; C-359 C1, C2;
    // temporary, PLAN G886): an Item whose signature formed a Type no binding represents has its binder fixed before any evidence, so
    // the same check is judged in each combination of split cases (RestsOnSplitCases). One that no combination fits fails by itself;
    // one that some combination fits rests on the split: it fits here, and its writes stay, so its reader rests on it too (the
    // conversion's decision, ErasesToFunction). `rows` takes the contract's region conjuncts in every combination
    // (CallableInstance.Rows), which its reader forms or drops.
    private OwedContract ItemSignatureFits(BoundType item, BoundType expected, Koto use, List<BindingObligation>? rows)
    {
        var mark = this.unformedWrites;
        this.CarrySplitPart(this.splitPartStamp); // In a split search: what the enclosing part read before (the required Type) is handed on.
        if (this.FunctionItemSignature(item) is not null)
        {
            this.EnterSplitPart(); // The contract's inputs and result are parts of their own, each forming its own Type again.
            return this.DefinitionContractFits(item, expected, use, rows);
        }

        return RestsOnSplit(this.UnformedSince(mark) && this.RestsOnSplitCases(
            mark, (item, expected, use, rows), static (binding, check) => binding.ItemSignatureFits(check.item, check.expected, check.use, check.rows).Proof != ConstraintProof.Proven));
    }

    // SPEC 10.7, 15.3.7: the implementation's per-call Origins are solved against the required signature, whose quantifiers and fixed
    // Origins stay rigid, under its declared relations and result premises; then the required inputs fit the implementation's, its
    // result fits the required one, and its conditions are proven for the solution. The implementation's Types are its members within
    // `container` with `arguments` bound, or those of `item`, a Function Item or a Closure (its signature). `comparison` is the query
    // (ContractComparison): the required signature and the row sink that takes the region conjuncts its premises leave unproven.
    // The verdict is the comparison's token (ContractRelations.CompareContracts, Unsolved).
    private OwedContract ContractFits(
        Koto use,
        BindingSymbol symbol,
        CallableInstance comparison,
        BoundType? container,
        BoundType? item,
        SlotFrame? frame)
    {
        // PLAN G1082: the comparison's proof requests share one premise environment of its use and comparison (Binding.OriginPremises.cs).
        var session = this.OpenPremiseSession();
        var heldMark = this.heldPairs; // The held sink's mark (RestsOnHeld): a joint check after a held part may rest on it.
        var function = (FunctionKoto)symbol.Declaration;
        var inputCount = InputOriginCount(function);
        var origins = this.originScratch.Rent(function.Origins.Count); // The solution.
        var inputs = this.originScratch.Rent(inputCount);
        Array.Clear(origins, 0, function.Origins.Count);
        Array.Clear(inputs, 0, inputCount);

        // SPEC 15.3.7, 15.6.1 (PLAN G2224): a comparison made at an anonymous function's own literal judges that function's contract, which is
        // a premise of its body alone (CallableInstance.Literal). A named function's uses keep theirs: one in its own body has the body's premises.
        if (function.IsAnonymous && ReferenceEquals(use, function))
        {
            comparison = comparison with { Literal = function };
        }

        try
        {
            var required = comparison.Expected!;
            var parameters = required.Components[0];
            var generic = function.GenericArguments.Count;
            var closure = item is { Kind: BoundTypeKind.Closure } ? this.ClosureSignature(item) : null;

            // DECISIONS BU-240 (G812 ruling 103 D1): in a split search each input and the result is a part of the check; a part's structural
            // misfit is blamed on the bindings its own Type reads, with those the required signature read before (CarrySplitPart), and
            // any other failure (an Origin, a premise, a clause) on the whole run: the solve joins every part.
            this.CarrySplitPart(this.splitPartStamp);

            // SPEC 8.1.2 (PLAN G2249, G2227): the result premises are read under the binding that Bound reads the implementation's Types under,
            // as bounds of the solve and as rows after it.
            var pairs = item is not null ? this.ItemSubstitution(item)
                : frame is { } slots ? SubstitutionOf(function, container, slots.Types[..generic], slots.Lengths[..generic]) : SubstitutionOf(function, container, default, default);
            var inference = this.BeginOriginInference(this.RentInference(use, function));
            var members = this.RentTypes(function.Parameters.Count);
            var requiredMembers = this.RentTypes(function.Parameters.Count);
            try
            {
                inference.Comparison = comparison;
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    if (Read(Declared(i)) is not { } parameter)
                    {
                        return OwedContract.Rests;
                    }

                    (members[i], requiredMembers[i]) = (parameter, parameters.Components[i]);
                }

                // The solver's own failure: the first bound, a member's position or a declared clause, that no solution satisfies.
                var produced = Read(Declared(function.Parameters.Count));
                var memberCount = function.Parameters.Count;
                if (!this.Bound(inference, members.AsSpan(0, memberCount), members.AsSpan(0, memberCount), requiredMembers.AsSpan(0, memberCount), produced, required.Components[1], origins, inputs, null, pairs, produced, use, use))
                {
                    return this.Unsolved(heldMark, inference.Failure); // SPEC 15.3.6: no solution rests on a held pair it read.
                }

                this.OpenComparedOrigins(use, origins.AsSpan(0, function.Origins.Count), inputs.AsSpan(0, inputCount), required);
            }
            finally
            {
                this.typeScratch.Return(requiredMembers, clearArray: true);
                this.typeScratch.Return(members, clearArray: true);
                this.ReturnInference(inference); // Nothing reads the state after its solve.
            }

            // SPEC 10.7, 15.6.1 (RR-1 c2 design 0.1, 2.1, 2.3): the implementation's signature under the solution, each part formed as a part
            // of its own (DECISIONS BU-240), a `Never` result (SPEC 10.7: it fits the required result, which stays a premise) in the
            // required result's place; then the walk's Function arm fits the members and owes the rows
            // (ContractRelations.Owe): no Origin relation is formed where the structure fails, and every owed row reads the rows of all members.
            var count = function.Parameters.Count;
            var images = this.RentTypes(count);
            try
            {
                var result = BoundType.Never;
                for (var i = 0; i <= count; i++)
                {
                    this.EnterSplitPart();
                    if (Image(Declared(i), pairs) is not { } image)
                    {
                        return OwedContract.Rests;
                    }

                    if (i < count)
                    {
                        images[i] = image;
                    }
                    else
                    {
                        result = CompatibleResult(image, required.Components[1]);
                    }
                }

                this.EnterJointSplitPart();
                var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [count == 0 ? BoundType.Unit : this.types.Tuple(images.AsSpan(0, count)), result]);
                var owed = this.CompareContracts(new(signature, function, pairs.Declaring, function.IsRequirement ? pairs with { Self = item!.Components[0] } : pairs, origins, inputs), comparison, use, OriginPart.Contract, heldMark);
                if (owed.Proof != ConstraintProof.Proven)
                {
                    BlameMisfit(owed.Failure);
                }

                return owed;
            }
            finally
            {
                this.typeScratch.Return(images, clearArray: true);
            }

            // DECISIONS BU-240 (G812 rulings 103 D1, 105; temporary, removed with (R)): in a split search, what a failed part of the contract is
            // blamed on. Any failure but a structural one joins every part (an Origin, a premise, a clause: the solve; the joint part the
            // walk ran in). A structural misfit belongs to the member it names (ComparisonFailure.Path's outermost step), formed again on
            // its own (Read), and to the layer that misfits: where the failure names a member inside that part's nested Callable signatures
            // (FailedMember), that member is the failing part, formed again on its own, so the run blames the bindings its layer reads and
            // not those of its siblings; otherwise the whole part.
            void BlameMisfit(in ComparisonFailure failure)
            {
                if (failure.Kind != ComparisonFailureKind.Shape || failure.Depth == 0)
                {
                    return;
                }

                var shift = 8 * (failure.Depth - 1);
                var step = (byte)(failure.Path >> shift);
                if (step == 0 || (step != ComparisonFailure.ResultStep && step > count))
                {
                    return;
                }

                var declared = Declared(step == ComparisonFailure.ResultStep ? count : step - 1);
                this.EnterSplitPart();
                _ = Read(declared) is { } formed ? Substitute(formed) : null;
                var within = failure with { Path = failure.Path & ((1UL << shift) - 1), Depth = (byte)(failure.Depth - 1) };
                if (this.splitOpen && declared is not null && FailedMember(declared, within) is { } member)
                {
                    this.EnterSplitPart();
                    _ = Read(member) is { } layer ? Substitute(layer) : null;
                }
            }

            // The implementation's input `i`, or its result at i = the parameter count, as the definition declares it: a Closure's from its
            // signature, any other's written Type.
            BoundType? Declared(int i)
                => i < function.Parameters.Count
                    ? (closure is not null ? closure.Components[0].Components[i] : this.ParameterOf(new FnSig(function), i))
                    : closure is not null ? closure.Components[1] : symbol.Type;

            // A declared part (or a member of one) as the compared value reads it: a Closure's in the use's scope, any other's through the
            // definition's item, container or frame (Bound).
            BoundType? Read(BoundType? declared)
                => declared is null ? null : closure is not null ? this.ContractType(declared, this.ConstraintScope(use)) : Bound(declared);

            BoundType? Bound(BoundType type)
                => item is null ? this.ReferencePart(type, function, container, frame, this.ConstraintScope(use))
                    : this.ItemType(type, item, function) is { } bound ? this.ContractType(bound, this.ConstraintScope(use)) : null;

            // SPEC 15.3.7, 8.1.2 (PLAN G457 (R2)): the declared part under the solution, its slots and call Origins in one pass, so an Origin that a Type argument
            // or a premise of the use names is never read as the definition's; a Closure's, and a requirement Item's (ItemType), from what the solve read.
            BoundType? Image(BoundType? declared, in CallSubstitution pairs)
            {
                if (Read(declared) is not { } read || Substitute(read) is not { } image)
                {
                    return null; // Also where an atom has none: a pair layer's Origin is one in its borrow cases alone, so its slot is read first.
                }

                return closure is not null || function.IsRequirement ? image
                    : this.DeclaredImage(declared!, SubstitutionOf(function, pairs.Declaring, pairs.Types, pairs.Lengths, origins.AsSpan(0, function.Origins.Count), inputs.AsSpan(0, inputCount)) with { Chain = pairs.Chain }, this.ConstraintScope(use));
            }

            // The solution's images; null where an atom of the function has none (LacksImage).
            BoundType? Substitute(BoundType type)
                => this.LacksImage(type, function, origins.AsSpan(0, function.Origins.Count), inputs.AsSpan(0, inputCount))
                    ? null : this.SubstituteStoredOrigins(type, function, origins.AsSpan(0, function.Origins.Count), inputs.AsSpan(0, inputCount));
        }
        finally
        {
            session?.Close();
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // SPEC 15.3.3, 15.3.4, 15.6.1 (DECISIONS R4-M162; the owner's O-397 (A), PLAN G962): a nested signature's written result, a Function
    // Type's or an anonymous function's, is a Type of the declaration that contains it, formed where it is written: its Types' own clauses
    // are obligations at that occurrence, under that declaration's premises and the signature's own well-formed inputs, for every choice
    // of its per-call Origins (AddTypeClauseObligations forms a row only for a clause those premises do not entail). It is never a premise
    // of a body and never proven by a call. The one entry of both: BindFunctionType, wherever a Function Type is bound (a Closure header's
    // probe included; the obligation set keeps one), and an anonymous function's own written result once per binding of its header, at
    // its commitment (BindClosureHeader) or at its failed fit (FailClosureHeader), never by a header probe (ClosureSignatureFits). A result
    // written in a declaration frame (its FormedTypes row's) is the declaration judge's root after Completion (ValidateOriginRelations),
    // so this forms the rows of a result written in a body (a Body row); a result with no row is neither's. The bound result passes
    // through, also when there is no written result (`written` null) or its binding failed (null).
    private BoundType? FormNestedResult(BoundType? result, Koto? written)
    {
        if (result is not null && written is not null && FormedTypeRows.Frame(written) == FormationFrame.Body)
        {
            this.FormAtSite(result, written, static (binding, type, site) => binding.AddTypeClauseObligations(type, site));
        }

        return result;
    }

    private BoundType? BindFunctionType(FunctionTypeKoto function, BindingScope scope)
    {
        var tuple = function.Parameters as TupleTypeKoto;
        var count = tuple?.ElementNodes.Count ?? 1;
        var scratch = this.RentTypes(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var syntax = tuple is null ? function.Parameters : tuple.ElementNodes[i];
                if (this.BindType(syntax, scope, new(TypePosition.Parameter, function, i, true)) is not { } input)
                {
                    return null;
                }

                scratch[i] = input;
            }

            var parameters = count == 0 ? BoundType.Unit : this.types.Tuple(scratch.AsSpan(0, count));
            if (tuple is not null)
            {
                this.PublishType(tuple, parameters);
            }

            // The result is formed where it is written (FormNestedResult); the inputs add no obligation here (R4-M137).
            var result = this.FormNestedResult(this.BindType(function.ReturnType, scope, new(TypePosition.Result, function, Inputs: parameters)), function.ReturnType);
            if (result is null)
            {
                return null;
            }

            return this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [parameters, result], binder: function);
        }
        finally
        {
            this.typeScratch.Return(scratch, clearArray: true);
        }
    }
}
