// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<PairCase> adaptationCaseScratch = new();

    // The plan of a conversion bound as a case adaptation (BindCaseAdaptation below) of the current pass (IsCurrent); null for any other
    // conversion.
    internal ExplicitAdaptationPlan? AdaptationOf(ConversionKoto conversion)
        => this.IsCurrent(conversion) && conversion.ConversionBinding == ConversionBinding.CaseAdaptation ? conversion.AdaptationStorage : null;

    // SPEC 13.5.6, 15.1.5, 8.14: whether an explicit adaptation borrows its operand exclusively (AdaptationBorrow), a case adaptation in
    // some admitted case: every case of its plan holds, and a case whose target is an exclusive reference or object view borrows there.
    internal bool BorrowsExclusively(ConversionKoto conversion)
        => conversion.ConversionBinding == ConversionBinding.CaseAdaptation
            ? this.AdaptationOf(conversion) is { } plan &&
                (this.ResultSemantics(plan.Target, this.ConstraintScope(conversion), conversion) & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0
            : conversion.BoundType is { } target && AdaptationBorrow(conversion.ConversionBinding, target) == true;

    // SPEC 13.5.6, 5.4, 8.14 (G1615): whether an explicit adaptation lends its operand, its result a reference, object view or address
    // of the operand's Place (AdaptationBorrow), a case adaptation in some admitted case: a case whose target is a reference or object
    // view, or an address (the plan's AddressBorrow).
    internal bool LendsOperand(ConversionKoto conversion)
        => conversion.ConversionBinding == ConversionBinding.CaseAdaptation
            ? this.AdaptationOf(conversion) is { } plan && (plan.AddressBorrow is not null ||
                (this.ResultSemantics(plan.Target, this.ConstraintScope(conversion), conversion) & SemanticsMask.Borrow) != 0)
            : conversion.BoundType is { } target && AdaptationBorrow(conversion.ConversionBinding, target) is not null;

    // SPEC 5.2.1 condition 3, 5.4, 8.15.2: whether the result is a raw pointer derived from the operand in some admitted case: a conversion
    // between raw pointer Types or a raw pointer's Copy, never usize's or an address. The conversion's owner decides it once, per case on
    // the case path (ExplicitAdaptationPlan.Derived).
    internal bool DerivesFromOperand(ConversionKoto conversion)
        => conversion.ConversionBinding == ConversionBinding.CaseAdaptation ? this.AdaptationOf(conversion) is { Derived: true }
            : ExplicitAdaptationPlan.Derives(conversion.ConversionBinding, conversion.Left.BoundType, conversion.BoundType);

    // Inputs and acquisition were verified at definition. A context substitutes them and selects the canonical factory.
    internal CallPlan ResolveObjectCreation(ConversionKoto conversion, BoundType source, BoundType target, CallPlan destination)
    {
        var factory = this.Library.GetSymbol(ObjectFactoryId(target.Semantics))!;
        var argument = new BoundArgumentOperation(conversion.Left, source, source, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: 0);
        destination.Set(this, factory, target, null, [argument.ParameterIndex], [source], inputOrigins: [this.PlaceOrigin(conversion.Left)], operations: [argument]);
        destination.AdaptationSource = conversion;
        return destination;
    }

    // SPEC 13.5.6, 15.1.5: the Borrow an explicit adaptation's operation to a target forms of its operand: exclusive (true) to an
    // exclusive reference or object view, shared (false) to any other reference or view, Address included, or none (null).
    private static bool? AdaptationBorrow(ConversionBinding operation, BoundType target)
        => operation is ConversionBinding.Borrow or ConversionBinding.Address || (operation == ConversionBinding.ObjectUpcast && target.IsObjectBorrow)
            ? IsExclusive(target.Semantics) : null;

    // Short generic targets apply the selected Semantics, not a second round of operand inference.
    private BoundType? BindSemanticsAdaptation(ConversionKoto conversion, BindingScope scope, BindingSymbol semantics)
    {
        var source = this.BindNode(conversion.Left, scope);
        if (source is null)
        {
            return Complete(conversion, null);
        }

        if (ReferenceEquals(source, BoundType.Never))
        {
            Complete(conversion.Right, source);
            conversion.ConversionBinding = ConversionBinding.Abrupt;
            return Complete(conversion, source);
        }

        var whole = semantics.Pair!.WholeType!;
        var admitted = this.AdmittedSemantics(whole, scope);
        var payload = source;
        const SemanticsMask objectFamily = SemanticsMask.Object | SemanticsMask.ObjectBorrow;
        if ((admitted & ~(SemanticsMask.Owner | objectFamily)) == 0 &&
            TryPairLayer(source, out var original, out _) && ReferenceEquals(original, whole))
        {
            return this.BindCaseAdaptation(conversion, scope, source, source, true);
        }

        if ((admitted & SemanticsMask.ObjectBorrow) != 0 && (TryAdaptationSelector(source, out _) || IsObjectSemantics(source.Semantics)))
        {
            return this.BindCaseAdaptation(conversion, scope, source, this.SemanticsAdaptation(semantics.Pair, source, conversion.Left, scope), true);
        }

        if ((admitted & ~objectFamily) == 0)
        {
            if (IsObjectSemantics(source.Semantics))
            {
                payload = source.Components[0];
            }
            else if (TryPairLayer(source, out var inputWhole, out var inputTarget) &&
                (this.AdmittedSemantics(inputWhole, scope) & ~(SemanticsMask.Owner | objectFamily)) == 0)
            {
                payload = inputTarget;
            }
        }
        else if ((admitted & ~(SemanticsMask.Owner | SemanticsMask.Object)) == 0 &&
            TryPairLayer(source, out var same, out var projection) && ReferenceEquals(same, whole))
        {
            payload = projection;
        }
        else if ((admitted & objectFamily) != 0 && (TryAdaptationSelector(source, out _) || IsObjectSemantics(source.Semantics)))
        {
            return this.BindCaseAdaptation(conversion, scope, source, this.SemanticsAdaptation(semantics.Pair, source, conversion.Left, scope), true);
        }

        // A value application: the object family above takes every source an object case borrows, so its cases are value Borrows.
        var origin = (admitted & SemanticsMask.Borrow) == 0 ? null : this.SlotOrigin(conversion.Left);
        var target = ReferenceEquals(payload, semantics.Pair.Type) && origin is null
            ? whole : this.types.Intern(BoundTypeKind.SemanticsApplication, semantics.Pair, SemanticsKind.Parameter, [payload], origin: origin);
        return this.BindCaseAdaptation(conversion, scope, source, target, true);
    }

    // Select only the outer modes needed by the operation. Complete payload Types retain their symbolic proofs.
    private BoundType? BindCaseAdaptation(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, bool shorthand = false)
    {
        // A definition beyond the case bound verifies none of its cases (Binding.CaseLimits); within it, a row is one of its cases.
        if (Definition(conversion) is { BindingFailure: BindingFailure.CaseLimit } definition)
        {
            return this.CompleteDependent(conversion, definition);
        }

        this.PairBinders(conversion, this.caseBinders ??= new()); // A row selects at most one case of each binder in scope.
        if (PairBinder.CaseProduct(this.caseBinders) == 0)
        {
            return this.RestOnEmptiedSet(conversion, scope); // SPEC 8.3.4: no case, so no row; the binders' definition has none either.
        }

        uint operations = 0;
        var derived = false;
        BoundType? creationSource = null;
        BoundType? creationTarget = null;
        var caseCount = this.caseBinders.Count;
        var cases = this.adaptationCaseScratch.Rent(caseCount);
        try
        {
            var verdict = this.CheckAdaptationRows(
                conversion,
                scope,
                source,
                target,
                source,
                target,
                shorthand,
                cases.AsSpan(0, caseCount),
                0,
                ref operations,
                ref derived,
                ref creationSource,
                ref creationTarget);
            if (verdict != true)
            {
                return verdict is null ? this.Fail(conversion, BindingFailure.Unsupported) : null;
            }
        }
        finally
        {
            this.adaptationCaseScratch.Return(cases, clearArray: true);
        }

        if (creationSource is not null && this.BindObjectCreationCall(conversion, scope, creationSource, creationTarget!, selectedCase: true) is null)
        {
            return Complete(conversion, null);
        }

        var plan = conversion.AdaptationStorage ??= new();
        plan.Source = source;
        plan.Target = target;
        plan.Operations = operations;
        plan.IsShorthand = shorthand;
        plan.Derived = derived;
        plan.AddressBorrow = (operations & (1U << (int)ConversionBinding.Address)) == 0 ? null
            : this.types.Reference(SemanticsKind.Ref, source, this.SlotOrigin(conversion.Left));
        if (plan.Creates)
        {
            Complete(conversion.CreationStorage!, target);
        }

        Complete(conversion.Right, target);
        conversion.ConversionBinding = ConversionBinding.CaseAdaptation;
        return Complete(conversion, target);
    }

    // Judges the cases a row selects up to the first that fails (false); otherwise null when some hold only but for a Borrow Binding
    // cannot form yet, true when all hold (CheckAdaptationCase). Each admitted case adds its operation and whether it derives (Derives).
    private bool? CheckAdaptationRows(
        ConversionKoto conversion,
        BindingScope scope,
        BoundType source,
        BoundType target,
        BoundType writtenSource,
        BoundType writtenTarget,
        bool shorthand,
        Span<PairCase> cases,
        int caseCount,
        ref uint operations,
        ref bool derived,
        ref BoundType? creationSource,
        ref BoundType? creationTarget)
    {
        if (TryAdaptationSelector(source, out var whole) || TryAdaptationSelector(target, out whole))
        {
            var admitted = this.AdmittedSemantics(whole, scope);
            if (admitted == SemanticsMask.None || caseCount == cases.Length)
            {
                this.Fail(conversion, BindingFailure.UnprovenConstraint);
                return false;
            }

            var unsupported = false;
            foreach (var mode in SemanticsOrder)
            {
                if (admitted.Contains(mode))
                {
                    cases[caseCount] = new(whole.Symbol!, mode);
                    var selected = cases.Slice(caseCount, 1);
                    var actual = this.CaseType(source, selected);
                    var expected = this.CaseType(target, selected);
                    if (ReferenceEquals(actual, source) && ReferenceEquals(expected, target))
                    {
                        this.Fail(conversion, BindingFailure.UnprovenConstraint);
                        return false;
                    }

                    var row = this.CheckAdaptationRows(
                        conversion,
                        scope,
                        actual,
                        expected,
                        writtenSource,
                        writtenTarget,
                        shorthand,
                        cases,
                        caseCount + 1,
                        ref operations,
                        ref derived,
                        ref creationSource,
                        ref creationTarget);
                    if (row == false)
                    {
                        return false;
                    }

                    unsupported |= row is null;
                }
            }

            return unsupported ? null : true;
        }

        var operation = ExplicitAdaptationPlan.Select(this, source, target, shorthand);
        if (operation == ConversionBinding.None)
        {
            this.FailMismatch(conversion, conversion, writtenSource, writtenTarget, ComparisonFailure.Shape);
            return false;
        }

        var verdict = this.CheckAdaptationCase(conversion, scope, source, target, operation, cases[..caseCount]);
        if (verdict == false)
        {
            return false;
        }

        operations |= 1U << (int)operation;
        derived |= ExplicitAdaptationPlan.Derives(operation, source, target);
        if (operation == ConversionBinding.ObjectCreation)
        {
            creationSource ??= source;
            creationTarget ??= target;
        }

        return verdict;
    }

    // Judges one case: true when it holds, null when it holds but for a Borrow SPEC lends and Binding cannot form yet (BorrowFailure:
    // Unsupported, not recorded, so that another case's Language error is reported instead, SPEC 23.1.1), false once its failure (an
    // Origin relation the result does not rest on excepted) is recorded or it depends on one.
    private bool? CheckAdaptationCase(
        ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, ConversionBinding operation, ReadOnlySpan<PairCase> cases)
    {
        if (operation == ConversionBinding.None)
        {
            this.FailMismatch(conversion, conversion, source, target, ComparisonFailure.Shape);
            return false;
        }

        if (operation == ConversionBinding.Identity && !this.CanSelectIdentity(source, scope, conversion, cases))
        {
            this.Fail(conversion, BindingFailure.UnprovenConstraint);
            return false;
        }

        if (operation == ConversionBinding.ObjectCreation)
        {
            if (this.ObjectPayloadOptOut(source.Symbol) is { } renounced)
            {
                this.FailObjectPayload(conversion, renounced);
                return false;
            }

            var proof = this.RequestCapability(source, this.Library.ObjectPayload, scope, conversion);
            if (proof != ConstraintProof.Proven)
            {
                this.RequireConstraint(conversion, proof, this.capabilityMode);
                return false;
            }
        }

        // An upcast's Types are judged before its Borrow, whose Place may only be unsupported (null), and its result after.
        if (operation == ConversionBinding.ObjectUpcast && !this.ObjectUpcastFits(conversion, source, target))
        {
            return false;
        }

        if (operation == ConversionBinding.Pointer)
        {
            this.CheckPointerClaim(conversion, source, target);
        }

        // SPEC 23.1.2: any other operation's result fit and its acquisition are both judged, their inputs independent, the fit first (as
        // ObjectUpcastFits and CompleteIdentity).
        var fits = true;
        if (operation != ConversionBinding.ObjectUpcast && !this.FitsResult(operation, source, target, conversion.Left, out var fitFailure))
        {
            this.FailMismatch(conversion, conversion, source, target, fitFailure);
            fits = false;
        }

        if (AdaptationBorrow(operation, target) is { } exclusive)
        {
            // SPEC 5.7 J4: an exclusive case's borrow is final here, the adaptation family's one site; every case row records the same
            // problem at the conversion, kept once (RecordBeside).
            if (exclusive)
            {
                this.RecordOwningLayerBorrow(conversion.Left, conversion);
            }

            // SPEC 13.5.6, 15.1.5: a borrowing case, shared or exclusive, Reborrows an object view that lends its object in its mode
            // (LendsView), as the concrete @objref and @objuniq do (AdaptObjectBorrow), and otherwise borrows a Place that lends in its
            // mode or a Temporary Value (OwnedLending's written form).
            if (source.IsObjectBorrow && target.IsObjectBorrow ? !this.LendsView(conversion.Left, source, exclusive)
                : this.OwnedLending(conversion.Left, scope, exclusive, explicitBorrow: true, receiver: false, fixedExpectation: false) is null)
            {
                var failure = this.BorrowFailure(conversion.Left, scope, exclusive);
                if (failure == BindingFailure.Unsupported)
                {
                    return fits ? null : false;
                }

                this.RecordWrite(conversion, failure, conversion.Left);
                return false;
            }
        }
        else if (operation != ConversionBinding.ObjectUpcast && this.IsBarePlace(conversion.Left) &&
            this.ProveCopy(source, this.ConstraintScope(conversion), conversion) is not ConstraintProof.Proven and var copyProof)
        {
            if (!this.ProofRestsOnLimit(conversion, copyProof))
            {
                this.FailAcquisition(conversion, BindingFailure.TransferRequired, conversion.Left);
            }

            return false;
        }

        return operation == ConversionBinding.ObjectUpcast ? this.ObjectUpcastResult(conversion, scope, source, target) is not null : fits;
    }

    // SPEC 13.5.2, 13.5.3, 13.5.6, 13.6.1, 15.3.5 (PLAN G1553): an operation selected by structure, its Origins set aside (Select), fits
    // its result against the written target: the operand under the target's layer, at a covariant root, and a safe borrow's referent
    // exactly (13.5.6: the written V is the stored Type), each layer below the root as the relation makes it (IsInvariantLayer). An
    // Origin-only difference is a row A5 judges at `value` (R7-O1), never a Type mismatch (SPEC 3.8); `failure` is the fit's, which the
    // caller records. A raw pointer conversion fits nothing here (SPEC 5.4 reads it exactly), nor an upcast's operand (ObjectUpcastFits
    // fits its matched base). A safe borrow's result, a value or an object Borrow's, lives within the Origin the Borrow takes in the
    // case judged (BorrowOrigin; SPEC 13.5.6, 15.6.3): its outer Origin, the operation's (13.5.1), fits that Origin at a covariant root
    // (15.3.5), first. The shorthand's is that Origin (identity). The typed case route's is the pair Place's, which each case's view
    // outlives by well-formedness (15.3.4). A written case target's omission (a Local row's variable, an open stand-in) gets the row.
    // That fit differs in the outer Origin only, so it is a row and never a failure, and the referent's fit is always judged (SPEC
    // 23.1.2). A target with no outer Origin yet (a typed borrow's pattern, SuppressOuter) has none to fit (R7-M199, R7-M201).
    private bool FitsResult(ConversionBinding operation, BoundType operand, BoundType target, Koto value, out ComparisonFailure failure)
    {
        failure = default;
        (BoundType Actual, BoundType Written, OriginVariance Root)? fit = operation switch
        {
            ConversionBinding.Identity => (operand, target, OriginVariance.Covariant),
            ConversionBinding.Borrow when target.SafeReferent is { } referent => (operand, referent, OriginVariance.Invariant),
            ConversionBinding.Borrow => (this.types.Rebuild(target, [operand.Components[0]], target.Origin, (BoundOrigin[])target.OriginArguments), target, OriginVariance.Covariant),
            ConversionBinding.Address or ConversionBinding.ObjectCreation or ConversionBinding.ObjectUpcast
                => (this.types.Rebuild(target, [operand], target.Origin, (BoundOrigin[])target.OriginArguments), target, OriginVariance.Covariant),
            _ => null,
        };
        return (operation != ConversionBinding.Borrow || target is not { Components: [var below], Origin: not null } ||
                this.CheckTypeUse(this.types.Rebuild(target, [below], this.BorrowOrigin(value, operand, target.Semantics), (BoundOrigin[])target.OriginArguments), target, value, OriginVariance.Covariant, out failure)) &&
            (fit is not { } part || this.CheckTypeUse(part.Actual, part.Written, value, part.Root, out failure));
    }
}
