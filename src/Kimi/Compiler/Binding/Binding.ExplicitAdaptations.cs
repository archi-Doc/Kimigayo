// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<PairCase> adaptationCaseScratch = new();

    // The plan of a conversion bound as a case adaptation (BindCaseAdaptation below) of the current pass (IsCurrent); null for any other
    // conversion.
    internal ExplicitAdaptationPlan? AdaptationOf(ConversionKoto conversion)
        => this.IsCurrent(conversion) && HirTables.Conversion(conversion) == ConversionBinding.CaseAdaptation ? HirTables.AdaptationStorage(conversion) : null;

    // SPEC 13.5.6, 15.1.5, 8.14: whether an explicit adaptation borrows its operand exclusively (AdaptationBorrow), a case adaptation in
    // some admitted case: every case of its plan holds, and a case whose target is an exclusive reference or object view borrows there.
    internal bool BorrowsExclusively(ConversionKoto conversion)
        => HirTables.Conversion(conversion) == ConversionBinding.CaseAdaptation
            ? this.AdaptationOf(conversion) is { } plan &&
                (this.ResultSemantics(plan.Target, this.ConstraintScope(conversion), conversion) & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0
            : HirTables.TypeOf(conversion) is { } target && AdaptationBorrow(HirTables.Conversion(conversion), target) == true;

    // SPEC 13.5.6, 5.4, 8.14 (G1615): whether an explicit adaptation lends its operand, its result a reference, object view or address
    // of the operand's Place (AdaptationBorrow), a case adaptation in some admitted case: a case whose target is a reference or object
    // view, or an address (the plan's AddressBorrow).
    internal bool LendsOperand(ConversionKoto conversion)
        => HirTables.Conversion(conversion) == ConversionBinding.CaseAdaptation
            ? this.AdaptationOf(conversion) is { } plan && (plan.AddressBorrow is not null ||
                (this.ResultSemantics(plan.Target, this.ConstraintScope(conversion), conversion) & SemanticsMask.Borrow) != 0)
            : HirTables.TypeOf(conversion) is { } target && AdaptationBorrow(HirTables.Conversion(conversion), target) is not null;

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
            return this.CompleteUntyped(conversion, conversion.Left);
        }

        if (ReferenceEquals(source, BoundType.Never))
        {
            Complete(conversion.Right, source);
            HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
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

        // A value application: the object family above takes every source an object case borrows, so its cases are value Borrows, at one
        // Origin, an exclusive borrow's where a case is one (SPEC 5.2.2, 8.15.2: the body holds in that case; LentOrigin).
        // That application is not PairApplication's: over the pair's own target (`x: T`) PairApplication gives the annotated original.
        var origin = (admitted & SemanticsMask.Borrow) == 0 ? null
            : this.LentOrigin(this.SlotOrigin(conversion.Left), (admitted & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0);
        var target = origin is null ? this.PairApplication(semantics.Pair, payload, null)
            : this.types.Intern(BoundTypeKind.SemanticsApplication, semantics.Pair, SemanticsKind.Parameter, [payload], origin: origin);
        return this.BindCaseAdaptation(conversion, scope, source, target, true);
    }

    // Select only the outer modes needed by the operation. Complete payload Types retain their symbolic proofs.
    private BoundType? BindCaseAdaptation(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, bool shorthand = false)
    {
        // A definition beyond the case bound verifies none of its cases (Binding.CaseLimits); within it, a row is one of its cases.
        if (Definition(conversion) is { } definition && this.RecordedFailure(definition) == BindingRequirement.CaseLimit)
        {
            return this.CompleteDependent(conversion, definition);
        }

        this.PairBinders(conversion, this.caseBinders ??= new()); // A row selects at most one case of each binder in scope.
        if (PairBinder.CaseProduct(this.caseBinders) == 0)
        {
            return this.RestOnEmptiedSet(conversion, scope); // SPEC 8.3.4: no case, so no row; the binders' definition has none either.
        }

        uint operations = 0;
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
                ref creationSource,
                ref creationTarget);
            if (verdict != true)
            {
                return verdict is null ? this.Record(conversion, BindingRequirement.Unsupported, []) : null;
            }
        }
        finally
        {
            this.adaptationCaseScratch.Return(cases, clearArray: true);
        }

        if (creationSource is not null && this.BindObjectCreationCall(conversion, scope, creationSource, creationTarget!, selectedCase: true) is null)
        {
            return this.CompleteUntyped(conversion, HirTables.CreationStorage(conversion));
        }

        var plan = HirTables.AdaptationStorage(conversion);
        if (plan is null)
        {
            HirTables.WriteAdaptationStorage(conversion, plan = new());
        }

        plan.Source = source;
        plan.Target = target;
        plan.Operations = operations;
        plan.IsShorthand = shorthand;
        plan.AddressBorrow = (operations & (1U << (int)ConversionBinding.Address)) == 0 ? null
            : this.types.Reference(SemanticsKind.Ref, source, this.SlotOrigin(conversion.Left));
        if (plan.Creates)
        {
            Complete(HirTables.CreationStorage(conversion)!, target);
        }

        Complete(conversion.Right, target);
        HirTables.WriteConversion(conversion, ConversionBinding.CaseAdaptation);
        return Complete(conversion, target);
    }

    // Judges the cases a row selects up to the first that fails (false); otherwise null when some hold only but for a Borrow Binding
    // cannot form yet, true when all hold (CheckAdaptationCase). Each admitted case adds its operation.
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
        ref BoundType? creationSource,
        ref BoundType? creationTarget)
    {
        if ((TryAdaptationSelector(source, out var whole) ? source : TryAdaptationSelector(target, out whole) ? target : null) is { } layer)
        {
            var admitted = this.AdmittedSemantics(whole, scope);
            if (admitted == SemanticsMask.None || caseCount == cases.Length)
            {
                this.Record(conversion, BindingRequirement.UnprovenConstraint, []);
                return false;
            }

            var unsupported = false;
            foreach (var mode in SemanticsOrder)
            {
                if (admitted.Contains(mode))
                {
                    cases[caseCount] = new(layer.Symbol!, mode);
                    var selected = cases.Slice(caseCount, 1);
                    var actual = this.CaseType(source, selected);
                    var expected = this.CaseType(target, selected);
                    if (ReferenceEquals(actual, source) && ReferenceEquals(expected, target))
                    {
                        this.Record(conversion, BindingRequirement.UnprovenConstraint, []);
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

        var (from, to) = this.InOneForm(source, target, scope);
        var operation = ExplicitAdaptationPlan.Select(this, from, to, out var failure, shorthand);
        if (operation == ConversionBinding.None)
        {
            this.FailMismatch(conversion, conversion, writtenSource, writtenTarget, failure);
            return false;
        }

        var verdict = this.CheckAdaptationCase(conversion, scope, source, target, operation, cases[..caseCount]);
        if (verdict == false)
        {
            return false;
        }

        operations |= 1U << (int)operation;
        if (operation == ConversionBinding.ObjectCreation)
        {
            creationSource ??= source;
            creationTarget ??= target;
        }

        return verdict;
    }

    // Judges one case: true when it holds, null when it holds but for a Borrow SPEC lends and Binding cannot form yet (a constructor's
    // Field, lent exclusively, PLAN G166; BorrowFailure's Unsupported, not recorded, so that another case's Language error is reported
    // instead, SPEC 23.1.1), false once its failure (an Origin relation the result does not rest on excepted) is recorded or it depends
    // on one. `operation` is never None: each caller records a None with the failure of the walk that selected it
    // (ExplicitAdaptationPlan.Select; OE-417).
    private bool? CheckAdaptationCase(
        ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, ConversionBinding operation, ReadOnlySpan<PairCase> cases)
    {
        if (operation == ConversionBinding.Identity && !this.CanSelectIdentity(source, scope, conversion, cases))
        {
            this.RecordFirst(conversion, BindingRequirement.UnprovenConstraint); // SPEC 23.1.2: rests on a cut proof's limit where one stands at this node (ReadIdentityLimit).
            return false;
        }

        if (operation == ConversionBinding.ObjectCreation)
        {
            if (source.Symbol?.ObjectPayloadOptOut is { } renounced)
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
                var failure = this.BorrowFailure(conversion.Left, exclusive);
                if (failure == BindingRequirement.Unsupported)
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
                this.FailAcquisition(conversion, BindingRequirement.TransferRequired, conversion.Left);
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
    // outlives by well-formedness (15.3.4), each in the exclusive mode of a raw anchor where the target's is (LentOrigin). A written
    // case target's omission (a Local row's variable, an open stand-in) gets the row.
    // That fit differs in the outer Origin only, so it is a row and never a failure, and the referent's fit is always judged (SPEC
    // 23.1.2). A target with no outer Origin yet (a typed borrow's pattern, SuppressOuter) has none to fit (R7-M199, R7-M201).
    private bool FitsResult(ConversionBinding operation, BoundType operand, BoundType target, Koto value, out ComparisonFailure failure)
    {
        failure = default;
        if (operation == ConversionBinding.Borrow && target is { Components: [var below], Origin: { } outer })
        {
            var origin = this.LentOrigin(this.BorrowOrigin(value, operand, target.Semantics), IsExclusive(target.Semantics) || AnchorModes(outer, this.formingBody).Exclusive);
            if (!this.CheckTypeUse(this.types.Rebuild(target, [below], origin, (BoundOrigin[])target.OriginArguments), target, value, OriginVariance.Covariant, out failure))
            {
                return false;
            }
        }

        (BoundType Actual, BoundType Written, OriginVariance Root)? fit = operation switch
        {
            ConversionBinding.Identity => (operand, target, OriginVariance.Covariant),
            ConversionBinding.Borrow when target.SafeReferent is { } referent => (operand, referent, OriginVariance.Invariant),
            ConversionBinding.Borrow => (this.types.Rebuild(target, [operand.Components[0]], target.Origin, (BoundOrigin[])target.OriginArguments), target, OriginVariance.Covariant),
            ConversionBinding.Address or ConversionBinding.ObjectCreation or ConversionBinding.ObjectUpcast
                => (this.types.Rebuild(target, [operand], target.Origin, (BoundOrigin[])target.OriginArguments), target, OriginVariance.Covariant),
            _ => null,
        };
        return fit is not { } part || this.CheckTypeUse(part.Actual, part.Written, value, part.Root, out failure);
    }
}
