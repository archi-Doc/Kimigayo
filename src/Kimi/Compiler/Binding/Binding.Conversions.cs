// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private BindingScope? conversionEvidenceScope;
    private NumberLiteralKoto? floatingIntegerLiteral;

    // SPEC 13.5.3: E@copy is bound as the Identity acquisition of a proven-Copy value.
    internal static bool IsCopyOperation(ConversionKoto conversion)
        => TargetOperation(ConversionTargetSyntax(conversion)) == Constants.CopyOperation;

    internal bool ResultNeverEvidence(Koto source)
    {
        if (HirTables.TypeOf(source) is { } known)
        {
            return ReferenceEquals(known, BoundType.Never);
        }

        // Probe only ordinary name/signature evidence, without binding operands
        // or reentering conversion inference during the structural traversal.
        if (this.conversionEvidenceScope is not { } scope || source is not (InvocationKoto or IdentifierNameKoto))
        {
            return false;
        }

        for (var parent = source.Parent; parent is not null; parent = parent.Parent)
        {
            if (this.ScopeOf(parent) is { } enclosing)
            {
                scope = enclosing;
                break;
            }
        }

        return ReferenceEquals(this.ResultEvidence(source, scope), BoundType.Never);
    }

    // A Kimi position or range Type other than an integer (SPEC 4.6.1, 4.6.2).
    private static bool IsPositionOrRangeType(BoundType type)
        => type.Symbol?.LibraryDeclaration is KimiDeclarationId.FromEnd or KimiDeclarationId.Start or KimiDeclarationId.End or KimiDeclarationId.Range or
            KimiDeclarationId.ClosedRange or KimiDeclarationId.ResolvedRange;

    // SPEC 13.5: a bare Semantics name or operation directly after @ completes the operation. A grouped target is a Type,
    // so a grouped bare name such as (ref) is bound, and rejected, as a Type; grouping stays transparent for complete targets.
    // Bare @owner remains invalid; object shorthands select their payload target from the input (SPEC 13.6.2).
    private static Koto ConversionTargetSyntax(ConversionKoto conversion)
    {
        var syntax = conversion.Right;
        var grouped = false;
        while (true)
        {
            if (syntax is ParenthesizedTypeKoto parentheses)
            {
                syntax = parentheses.Type;
                grouped = true;
            }
            else if (syntax is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
            {
                syntax = inner;
            }
            else
            {
                return grouped && syntax is TypeSemanticsKoto { Type: null } bare &&
                    !(SemanticsMaskHelper.TryParse(bare.Identifier, out SemanticsKind semantics) &&
                    semantics is SemanticsKind.Owner or SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc)
                    ? conversion.Right : syntax;
            }
        }
    }

    // SPEC 13.5.1: the operation a target written as a bare word names (ConversionTargetSyntax): `move`, `copy`, `follow`, `raw` or a
    // Semantics shorthand; null for a Type target. BindConversion's operation arms dispatch on it. The parser's IsBareOperationTarget
    // (the grammar) and TypeSemanticsKoto.HoverOperation (hover) test the same words for their own contracts; one classification for
    // the three is a later unification candidate.
    private static string? TargetOperation(Koto syntax)
        => syntax is TypeSemanticsKoto { Type: null, HasOrigin: false } bare && (bare.Identifier is Constants.MoveOperation or Constants.CopyOperation or
            Constants.FollowOperation || SemanticsMaskHelper.TryParse(bare.Identifier, out SemanticsKind _)) ? bare.Identifier : null;

    // SPEC 13.5.1, 13.5.4, F.9.4 (R9-M39): the Type syntax a conversion's target writes. An operation target `wrap<...>` or `bits<...>`
    // holds its word and its Type arguments as written (a GenericsKoto, never a Type use): it writes its one argument U, or no Type for
    // another number, the operation's own failure. Any other target writes itself. BindConversion's operation arm and IndependentTargetType
    // read it, so no binder binds an operation's word or list as a Type.
    private static Koto? WrittenTarget(ConversionKoto conversion)
        => conversion.Right is not TypeSemanticsKoto { ConversionOperation: not null, Type: GenericsKoto written } ? conversion.Right
            : written.TypeArguments is [var argument] ? argument : null;

    // SPEC 13.5.1, 15.4.2 (From the operand): the conversions whose target's omitted Origins NamesOperand's table takes from the operand:
    // every target but an object form's (`obj`, `rc`, `arc`, `objref`, `objuniq`; 13.6.2's payload and View Target rows are not in the
    // table yet), whose omission is the AdaptationTarget row's located Unsupported_Kd (PLAN G203 (1)).
    private static bool TakesOperandOrigins(ConversionKoto conversion)
        => ConversionTargetSyntax(conversion) is not TypeSemanticsKoto { Type: not null, SemanticsParameter: null } written || !IsObjectSemantics(written.SemanticsKind);

    // SPEC 13.5.1, 13.5.6, 13.6.1: a typed borrow's target. Its outer layer's Origin is the Borrow's new Loan, which only BindConversion's
    // borrow arm forms, after the operand (SuppressOuter); the arm and IndependentTargetType read this.
    private static bool IsBorrowTarget(Koto syntax)
        => syntax is TypeSemanticsKoto { Type: not null, SemanticsParameter: null, SemanticsKind: SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq };

    // SPEC 13.5.1, 15.4.2: an omitted Origin the operand supplies, bound inside the target `conversion.Right`: AdaptationTarget's open
    // stand-in or a Local row's variable (R4-M112), which the local's declaration resolves where NamesOperand takes none. A written Origin
    // is not one, nor the operation's (IsOperationOrigin).
    private static bool IsTargetOmission(BoundOrigin? origin, ConversionKoto conversion)
        => origin is { Kind: OriginKind.Inference, Binder: { } binder } && IsWithin(binder, conversion.Right) &&
            !IsOperationOrigin(binder, origin.Slot, conversion);

    // SPEC 13.5.1, 13.5.6, 8.14: the target's own outer Origin (Slot < 0 at the target's syntax) is the operation's, never the operand's: a
    // typed borrow's new Loan or each case's, which BindCaseAdaptation selects with.
    private static bool IsOperationOrigin(Koto binder, int slot, ConversionKoto conversion)
        => slot < 0 && ReferenceEquals(binder, ConversionTargetSyntax(conversion));

    // SPEC 15.4.2, 8.1.2 (DECISIONS R7-M198): whether `conversion` completes the omitted Origin that `use` leaves in its target, a pair
    // layer's included (the AdaptationTarget row; CompleteOrigins routes by it): the operation's, or the operand's where
    // TakesOperandOrigins holds. An object target's omission is the row's located Unsupported_Kd and its pair layer's stays with the
    // definition proof (PLAN G203 (1)).
    private static bool SuppliesOrigin(Koto use, int slot, ConversionKoto conversion)
        => IsOperationOrigin(use, slot, conversion) || TakesOperandOrigins(conversion);

    // SPEC 13.5.1 (PLAN G203): whether `type` holds a target omission, which only NamesOperand completes; an operand's open Origin, a
    // local input's included, is not one. The domain of the general path's NamesOperand call and its guard, the pointer step, the typed
    // borrow's case guard and the result survey.
    private static bool HoldsTargetOmission(BoundType type, ConversionKoto conversion)
    {
        if (!type.CarriesOrigin)
        {
            return false;
        }

        if (IsTargetOmission(type.Origin, conversion))
        {
            return true;
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            if (IsTargetOmission(type.OriginArguments[i], conversion))
            {
                return true;
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (HoldsTargetOmission(type.Components[i], conversion))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 13.5.6: @ref, @uniq and the borrow of @raw (SPEC 5.4) borrow the immediately written slot whatever it stores, Never too.
    private static bool BorrowsWrittenSlot(BoundType type)
        => AdtDef.IsStruct(type) || AdtDef.IsEnum(type) || type.Kind is BoundTypeKind.FixedArray or BoundTypeKind.Tuple or BoundTypeKind.Closure or BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice or BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation ||
            TyCtxt.IsStoredReference(type) || type.IsPointer || type.IsScalar || IsRuntimeRecordType(type) ||
            IsBorrow(type.Semantics) || IsObjectSemantics(type.Semantics);

    // Unit, string and Never: the intrinsic Types the runtime's records lay out (IMPL 21.1.3), which are no Scalar (BoundType.IsScalar).
    private static bool IsRuntimeRecordType(BoundType type)
        => ReferenceEquals(type, BoundType.Unit) || ReferenceEquals(type, BoundType.String) || ReferenceEquals(type, BoundType.Never);

    // SPEC 5.4 (a Copy keeps the Origins), 13.5.6, 15.4.2: whether `target` names `operand`'s Type, both read at the use (RegionValuesAt;
    // DECISIONS R8-M56's readers). Each layer is compared as TyCtxt.SameExceptOrigins compares it, a raw layer's Origin exactly (BU-24;
    // the judge's SameStructuralPart), and each borrow-role Origin with the operand's: identical, the same; a target omission, taken;
    // either holding a local region or a pending atom (HasLocalRegion, as RegionalAt reads), undecided (null; PLAN G203 (4)); otherwise,
    // they differ. A pair that differs decides (`&`): no reading of an undecided pair makes the Types equal. Equal Origins are
    // identity: the interner keeps a binder only with its `Input` Origin.
    private bool? NamesOperand(BoundType target, BoundType operand, ConversionKoto conversion)
    {
        return Same(this.RegionValuesAt(target, conversion), this.RegionValuesAt(operand, conversion));

        bool? Same(BoundType t, BoundType o)
        {
            if (!this.types.SameExceptOrigins(t, o))
            {
                return false;
            }

            var same = Taken(t.Origin, o.Origin);
            for (var i = 0; i < t.OriginArguments.Count; i++)
            {
                same &= Taken(t.OriginArguments[i], o.OriginArguments[i]);
            }

            for (var i = 0; i < t.Components.Count; i++)
            {
                same &= Same(t.Components[i], o.Components[i]);
            }

            return same;
        }

        // The undecided arm follows the omission arm, since a target omission is itself a local region (IsLocalRegion).
        bool? Taken(BoundOrigin? t, BoundOrigin? o)
            => ReferenceEquals(t, o) || IsTargetOmission(t, conversion) ? true
                : (t is not null && HasLocalRegion(t)) || (o is not null && HasLocalRegion(o)) ? null : false;
    }

    // SPEC 15.4.2: `target` with each target omission replaced by `operand`'s Origin in its place, on the layers where both agree as
    // NamesOperand compares them (TyCtxt.SameExceptOrigins); below a layer where they differ an omission stays (PLAN G203 (1)). Its
    // parts are Binding's nested scratch: the components rented before the recursion (each inner layer rents and returns above them),
    // the Origin arguments after it, both returned in reverse order once Rebuild has interned the layer, so a warm take allocates nothing.
    private BoundType TakeOmissions(BoundType target, BoundType operand, ConversionKoto conversion)
    {
        if (!target.CarriesOrigin || !this.types.SameExceptOrigins(target, operand))
        {
            return target;
        }

        var count = target.Components.Count;
        var components = this.RentTypes(count);
        var arguments = Array.Empty<BoundOrigin>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                components[i] = this.TakeOmissions(target.Components[i], operand.Components[i], conversion);
            }

            var argumentCount = target.OriginArguments.Count;
            arguments = this.originScratch.Rent(argumentCount);
            for (var i = 0; i < argumentCount; i++)
            {
                arguments[i] = IsTargetOmission(target.OriginArguments[i], conversion) ? operand.OriginArguments[i] : target.OriginArguments[i];
            }

            var origin = IsTargetOmission(target.Origin, conversion) ? operand.Origin : target.Origin;
            return this.types.Rebuild(target, components.AsSpan(0, count), origin, arguments.AsSpan(0, argumentCount));
        }
        finally
        {
            this.originScratch.Return(arguments, clearArray: true);
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // SPEC 8.15.2, 15.4.2: the Type `target` takes its omissions from (TakeOmissions): `operand`, unless the case route's selector layer
    // (TryAdaptationSelector: the binder and scope CheckAdaptationRows enumerates) is on `operand` alone; then the complete Type of the
    // admitted case that agrees with `target` as selection compares them (SameStructuralPart, ExplicitAdaptationPlan.Select), every Origin
    // aside. Each case adds a distinct layer or none over the direct target, so at most one agrees; where none does, `operand`, below
    // whose differing layer the omission stays for the guard (PLAN G203 (1)).
    private BoundType AgreeingCase(BoundType target, BoundType operand, BindingScope scope)
    {
        if (this.types.SameExceptOrigins(target, operand) || !TryAdaptationSelector(operand, out var whole))
        {
            return operand;
        }

        var admitted = this.AdmittedSemantics(whole, scope);
        foreach (var mode in SemanticsOrder)
        {
            if (admitted.Contains(mode) && this.CaseType(operand, [new(whole.Symbol!, mode)]) is var complete && this.SameStructuralPart(complete, target))
            {
                return complete;
            }
        }

        return operand;
    }

    // SPEC 8.15.2, 15.4.2, 13.5.3 (PLAN G203 (1), (4), G1724, G1725): whether a target omission that no rule took decides the verdict,
    // for the general path's guard and its second site, the typed borrow arm's case guard (a selecting conversion): read once over the
    // Semantics cases of the resolved pair binders in scope (Cases; CaseType maps every pair layer, a nested one's included), every
    // case's complete pair has an operation (ExplicitAdaptationPlan.Select, which sets every Origin aside), and some case's complete
    // target still holds the omission. A case without one is a Language error under any Origin, and a pair layer's slot exists only in
    // its binder's borrow cases, so an omission there that no case holds decides nothing.
    private bool OmissionDecides(BoundType source, BoundType target, ConversionKoto conversion)
    {
        var holds = false;
        foreach (var assignment in this.Cases(conversion))
        {
            var complete = this.CaseType(target, assignment);
            if (ExplicitAdaptationPlan.Select(this, this.CaseType(source, assignment), complete) == ConversionBinding.None)
            {
                return false;
            }

            holds |= HoldsTargetOmission(complete, conversion);
        }

        return holds;
    }

    // SPEC 14.9.3, 14.10.3 (DECISIONS BU-6): an operand of Type Never that is no Place is a Never value, which a conversion only passes
    // on (Abrupt); an explicit acquisition of a Place of Type Never (a move, a copy, a borrow) keeps its operation and its effect.
    private bool IsNeverValue(Koto operand, BoundType type)
        => ReferenceEquals(type, BoundType.Never) && !this.IsBarePlace(operand);

    // SPEC 3.5: a same-Type acquisition Copies a proven-Copy value and transfers a temporary; a Non-Copy Place needs @move. SPEC 13.5.3:
    // the `source` selected by structure fits the written `type` (FitsResult). SPEC 23.1.2: the fit and the acquisition are both judged,
    // their inputs independent, the fit first (as ObjectUpcastFits and CheckAdaptationCase).
    private BoundType? CompleteIdentity(ConversionKoto conversion, BoundType source, BoundType type)
    {
        var scope = this.ConstraintScope(conversion);
        // Copy alone admits borrow Types, whose normalized targets select Borrow rather than identity.
        if (!this.CanSelectIdentity(type, scope, conversion))
        {
            return this.Fail(conversion, BindingFailure.UnprovenConstraint);
        }

        var fits = this.FitsResult(ConversionBinding.Identity, source, type, conversion.Left, out var failure);
        if (!fits)
        {
            this.FailMismatch(conversion, conversion, source, type, failure);
        }

        if (this.IsBarePlace(conversion.Left) && this.ProveCopy(type, scope, conversion) is not ConstraintProof.Proven and var copyProof)
        {
            return this.ProofRestsOnLimit(conversion, copyProof) ? null : this.FailAcquisition(conversion, BindingFailure.TransferRequired, conversion.Left);
        }

        if (!fits)
        {
            return null;
        }

        HirTables.WriteConversion(conversion, ConversionBinding.Identity);
        return Complete(conversion, type);
    }

    // SPEC 13.5.3: @move of a Place of Type Never keeps its Move (IsNeverValue; SPEC 14.10.3: x@move Moves x on an assumed path),
    // whose Type alone makes it supply no normal completion (SPEC 14.9.3). SPEC 5.7: a Move of a `during self` layer's Place or of an
    // enclosing one is a read, so `type` is the Place's read Type (ReadHolder), element by element (DECISIONS R4-M117 item 6).
    private BoundType? CompleteTransfer(ConversionKoto conversion, BoundType type, BindingScope scope)
    {
        // SPEC 6.3.4: a special receiver's part may give up no Non-Copy value (Receiver).
        if (!this.OffersTake(conversion.Left))
        {
            return this.FailTake(conversion, conversion.Left);
        }

        if (this.ReceiverOfPart(conversion.Left) is not null && this.ProveCopy(type, this.ConstraintScope(conversion), conversion) is not ConstraintProof.Proven and var copyProof)
        {
            return this.ProofRestsOnLimit(conversion, copyProof) ? null : this.FailTake(conversion, conversion.Left);
        }

        // SPEC 11.2: consuming var storage requires its accessible standard setter,
        // including enclosing owned projections. Move does not require a writable
        // root; a custom getter instead starts a separate result value.
        var source = KotoHelper.UnwrapParentheses(conversion.Left);
        while (!IsGetterResult(source))
        {
            if (HirTables.Symbol(source)?.Property is { Declaration.DeclarationKind: PropertyDeclarationKind.Var } property)
            {
                if (!property.Setter.IsStandard)
                {
                    return this.Record(conversion, BindingFailure.InvalidAssignment, []);
                }

                if (!this.Accessible(property.Symbol, scope, property.Setter.Access, source is MemberAccessKoto accessed ? HirTables.TypeOf(accessed.Left) : null))
                {
                    return this.Fail(conversion, BindingFailure.Access);
                }
            }

            if (source is not BinaryKoto projection || !(projection is MemberAccessKoto || this.IsSyntax(projection)) ||
                HirTables.TypeOf(projection.Left)?.Semantics != SemanticsKind.Owner)
            {
                break;
            }

            source = KotoHelper.UnwrapParentheses(projection.Left);
        }

        HirTables.WriteConversion(conversion, this.IsNeverValue(conversion.Left, type) ? ConversionBinding.Abrupt : ConversionBinding.Transfer);
        return Complete(conversion, type);
    }

    private bool ConversionCanComplete(Koto source, BindingScope scope)
    {
        var structural = this.ResultStructure();
        this.conversionEvidenceScope = scope;
        try
        {
            return structural.CanComplete(source);
        }
        finally
        {
            this.conversionEvidenceScope = null;
        }
    }

    // SPEC 8.2.3 with 13.5.1: a conversion's written target (a Type target, a typed borrow's, the U of @wrap<U> and @bits<U>) is the
    // one Type the identity premises of the conversion's scope make of it, as its operand's is ((ii), BindAndAdaptNode), so the
    // operation's comparisons meet identical Types as one Type (PLAN G1240).
    private BoundType? BindConversionTarget(Koto target, BindingScope scope, TypeBindingContext context)
        => this.BindType(target, scope, context) is { } bound ? this.ClassForm(bound, scope, out _) : null;

    // SPEC 14.9.2, 15.4.2: the Type a conversion supplies before its operand is bound (ResultEvidence): the Type its target writes
    // (WrittenTarget), bound as BindConversion binds it, or none where the target names an operation (13.5.1: the operand forms the Type),
    // writes no one Type (13.5.4: the operation's own failure), holds a target omission or is a typed borrow's outside a local (13.5.6: its
    // outer Origin is the Borrow's Loan), whose Origins only the conversion's binding forms.
    private BoundType? IndependentTargetType(ConversionKoto conversion, BindingScope scope)
    {
        var syntax = ConversionTargetSyntax(conversion);
        if (TargetOperation(syntax) is not null || WrittenTarget(conversion) is not { } written)
        {
            return null;
        }

        var context = this.TypeContext(written, scope);
        return context.Position == TypePosition.AdaptationTarget && IsBorrowTarget(syntax) ? null
            : this.BindConversionTarget(written, scope, context) is { } target && !HoldsTargetOmission(target, conversion) ? target : null;
    }

    private BoundType? BindConversion(ConversionKoto conversion, BindingScope scope, BoundType? expected = null)
    {
        var syntax = ConversionTargetSyntax(conversion);
        var targetOperation = TargetOperation(syntax);
        if (targetOperation == Constants.FollowOperation)
        {
            // SPEC 13.5.5: E@follow selects the referent Place of a ref/uniq value, or the complete payload of a
            // proven Sealed object handle. It reads only the reference and acquires nothing.
            var reference = this.BindNode(conversion.Left, scope);
            if (reference is null)
            {
                return Complete(conversion, null);
            }

            if (ReferenceEquals(reference, BoundType.Never))
            {
                HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
                return Complete(conversion, reference);
            }

            if (reference.SafeReferent is { } referent)
            {
                Complete(conversion.Right, referent);
                HirTables.WriteConversion(conversion, ConversionBinding.Follow);
                return Complete(conversion, referent);
            }

            if (IsObjectSemantics(reference.Semantics) && reference.Components.Count == 1 &&
                this.ProveSealed(reference.Components[0], scope, conversion) == ConstraintProof.Proven)
            {
                Complete(conversion.Right, reference.Components[0]);
                HirTables.WriteConversion(conversion, ConversionBinding.PayloadFollow);
                return Complete(conversion, reference.Components[0]);
            }

            if (TryPairLayer(reference, out _, out _))
            {
                // SPEC 13.5.5: a pair layer is followed only when its admitted set lies in value or valueborrow.
                if (this.FollowablePair(reference, scope, out var pairTarget) is not { } admitted)
                {
                    return this.Fail(conversion, BindingFailure.UnprovenConstraint);
                }

                if (admitted == SemanticsMask.None)
                {
                    return this.RestOnEmptiedSet(conversion, scope);
                }

                this.pairFollows[conversion] = admitted;
                Complete(conversion.Right, pairTarget);
                HirTables.WriteConversion(conversion, ConversionBinding.PairFollow);
                return Complete(conversion, pairTarget);
            }

            return this.Fail(conversion, BindingFailure.TypeMismatch);
        }

        if (targetOperation == Constants.RawKeyword)
        {
            return this.BindAddress(conversion, scope);
        }

        if (IsBorrowTarget(syntax))
        {
            var pattern = this.BindConversionTarget(conversion.Right, scope, this.TypeContext(conversion.Right, scope) with { SuppressOuter = true });
            var actual = this.BindNode(conversion.Left, scope);
            if (pattern is null || actual is null)
            {
                return Complete(conversion, null);
            }

            if (this.IsNeverValue(conversion.Left, actual))
            {
                HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
                return Complete(conversion, actual);
            }

            // SPEC 13.5.6, 15.4.2: a typed borrow names exactly the stored Type of the written slot, both read at the use, the target's
            // omissions taken from it (NamesOperand); it selects no referent, copies no same-Type reference and never Reborrows. A decided V
            // takes them: the stored Type where it names it, otherwise each omission NamesOperand compared (TakeOmissions); an undecided V
            // keeps them. So a pair operand's case route judges a complete V per case (8.15.2), and its guard (OmissionDecides, the general
            // path guard's second site) meets only an omission that no decision takes and that every case's operation leaves deciding.
            var named = pattern.SafeReferent;
            bool? names = named is null ? true : this.NamesOperand(named, actual, conversion);
            if (names is { } decided && named is not null)
            {
                pattern = this.types.Rebuild(pattern, [decided ? actual : this.TakeOmissions(named, this.AgreeingCase(named, actual, scope), conversion)], pattern.Origin, (BoundOrigin[])pattern.OriginArguments);
            }

            if (TryAdaptationSelector(actual, out _) && IsBorrow(pattern.Semantics))
            {
                var origin = this.BorrowOrigin(conversion.Left, actual, pattern.Semantics);
                var borrowed = this.types.Reference(pattern.Semantics, pattern.Components[0], pattern.Origin ?? origin);
                return HoldsTargetOmission(borrowed, conversion) && this.OmissionDecides(actual, borrowed, conversion)
                    ? this.RecordLocated(conversion, conversion.Right.Span) : this.BindCaseAdaptation(conversion, scope, actual, borrowed);
            }

            // SPEC 5.7 J4: a typed exclusive borrow is final here, before each branch below (a case adaptation's at its case row).
            if (IsExclusive(pattern.Semantics))
            {
                this.RecordOwningLayerBorrow(conversion.Left, conversion);
            }

            if (pattern.Semantics == SemanticsKind.ObjUniq && actual.HandleMode is { PayloadAuthority: LoanRequirement.Ref })
            {
                return this.FailObjectAuthority(conversion, conversion.Left);
            }

            if (pattern.IsObjectBorrow && (actual.HandleMode is not null || actual.IsObjectBorrow) &&
                !this.SameStructuralPart(actual.Components[0], pattern.Components[0]))
            {
                return this.BindObjectUpcast(conversion, scope, actual, pattern);
            }

            // SPEC 13.5.6: once no pair case was selected, a written V that is not the stored Type (NamesOperand above), or an
            // undecided pair (PLAN G203 (4)).
            if (names != true && named is not null)
            {
                return names is null ? this.RecordLocated(conversion, conversion.Right.Span) : this.RecordTypeMismatch(conversion, conversion, actual, named);
            }

            if (pattern.SafeReferent is not null && pattern.Origin is null && this.IsRawRooted(conversion.Left))
            {
                return this.BorrowRawPlace(conversion, pattern.Semantics, actual);
            }

            if (pattern.SafeReferent is not null && pattern.Origin is null && this.BorrowablePlace(conversion.Left, scope, pattern.Semantics == SemanticsKind.Uniq))
            {
                var storage = this.types.Intern(BoundTypeKind.Semantics, null, pattern.Semantics, [actual], origin: this.SlotOrigin(conversion.Left));
                Complete(conversion.Right, storage);
                HirTables.WriteConversion(conversion, ConversionBinding.Borrow);
                return Complete(conversion, storage);
            }

            BoundType adapted;
            var failure = default(ComparisonFailure);
            var fits = pattern.IsObjectBorrow
                ? this.AdaptObjectBorrow(conversion.Left, pattern, actual, scope, true, out adapted, out _, out _)
                : this.AdaptInput(conversion.Left, FixedPattern.Open(pattern), actual, scope, null, null, out adapted, out _, out _, explicitBorrow: true);
            if (!fits ||
                !this.FitsResult(ConversionBinding.Borrow, actual, pattern, conversion.Left, out failure) ||
                (pattern.Origin is not null && !this.CheckTypeUse(adapted, pattern, conversion, OriginVariance.Covariant, out failure)))
            {
                return failure.IsCondition ? this.RecordMismatch(conversion, conversion, adapted, pattern, failure)
                    : this.RecordWrite(conversion, this.BorrowFailure(conversion.Left, scope, pattern.Semantics is SemanticsKind.Uniq or SemanticsKind.ObjUniq), conversion.Left);
            }

            var result = pattern.Origin is null ? adapted : pattern;
            Complete(conversion.Right, result);
            HirTables.WriteConversion(conversion, ConversionBinding.Borrow);
            return Complete(conversion, result);
        }

        if (targetOperation == Constants.MoveOperation)
        {
            // SPEC 13.5.3: @move transfers a Movable Place, even a Copy one; a Temporary Value passes its ownership.
            var transferred = this.BindNode(conversion.Left, scope);
            if (transferred is null)
            {
                return Complete(conversion, null);
            }

            Complete(conversion.Right, transferred);
            return this.CompleteTransfer(conversion, transferred, scope);
        }

        if (targetOperation == Constants.CopyOperation)
        {
            // SPEC 13.5.3: @copy Copies a proven-Copy value and never transfers or borrows; a Temporary Value is used as is.
            var copied = this.BindNode(conversion.Left, scope);
            if (copied is null)
            {
                return Complete(conversion, null);
            }

            Complete(conversion.Right, copied);
            this.failedCause = null; // The channel is clear before the operand proof, so a cause it holds after it is that proof's (ICheckCause).
            if (this.ProveCopy(copied, this.ConstraintScope(conversion), conversion) is not ConstraintProof.Proven and var copyProof)
            {
                return this.ProofRestsOnLimit(conversion, copyProof) ? null
                    : this.Record(conversion, BindingFailure.NonCopyOperand, copyProof == ConstraintProof.Error && this.FailedInput(this.TakeFailedCause().Use) is { } input ? [input] : []);
            }

            HirTables.WriteConversion(conversion, this.IsNeverValue(conversion.Left, copied) ? ConversionBinding.Abrupt : ConversionBinding.Identity);
            return Complete(conversion, copied);
        }

        if (targetOperation is not null && SemanticsMaskHelper.TryParse(targetOperation, out SemanticsKind semantics))
        {
            // SPEC 10.8: an expected borrow of the same Semantics fits an untyped literal operand to its referent
            // Type. A typed operand keeps its own Type: the borrow or reborrow forms from its Place, never from a read.
            var operandExpectation = semantics is not (SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc) &&
                this.KindOf(conversion.Left) == PartKind.Literal &&
                expected is { Kind: BoundTypeKind.Semantics, Components: [var referent] } && expected.Semantics == semantics ? referent : null;
            var operandType = this.BindNode(conversion.Left, scope, operandExpectation);
            if (operandType is null)
            {
                return Complete(conversion, null);
            }

            if (IsExclusive(semantics))
            {
                this.RecordOwningLayerBorrow(conversion.Left, conversion); // SPEC 5.7 J4: final here, before each branch below.
            }

            // SPEC 14.9.3: an object creation of a Never operand and a borrow of a Never value only pass it on (IsNeverValue).
            if ((semantics is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc && ReferenceEquals(operandType, BoundType.Never)) ||
                (semantics is SemanticsKind.Ref or SemanticsKind.Uniq && this.IsNeverValue(conversion.Left, operandType)))
            {
                Complete(conversion.Right, operandType);
                HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
                return Complete(conversion, operandType);
            }

            if (semantics is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc)
            {
                var payload = IsObjectSemantics(operandType.Semantics) ? operandType.Components[0] : operandType;
                var objectTarget = this.types.Intern(BoundTypeKind.Semantics, null, semantics, [payload]);
                return this.BindObjectAdaptation(conversion, scope, operandType, objectTarget);
            }

            if (semantics is SemanticsKind.ObjRef or SemanticsKind.ObjUniq && IsObjectSemantics(operandType.Semantics))
            {
                if (semantics == SemanticsKind.ObjUniq && operandType.HandleMode is { PayloadAuthority: LoanRequirement.Ref })
                {
                    return this.FailObjectAuthority(conversion, conversion.Left);
                }

                var pattern = this.types.Intern(BoundTypeKind.Semantics, null, semantics, [operandType.Components[0]]);
                if (!this.AdaptObjectBorrow(conversion.Left, pattern, operandType, scope, true, out var adapted, out _, out _))
                {
                    return this.RecordWrite(conversion, this.BorrowFailure(conversion.Left, scope, semantics == SemanticsKind.ObjUniq), conversion.Left);
                }

                Complete(conversion.Right, adapted);
                HirTables.WriteConversion(conversion, ConversionBinding.Borrow);
                return Complete(conversion, adapted);
            }

            if (semantics is SemanticsKind.Ref or SemanticsKind.Uniq && this.IsRawRooted(conversion.Left))
            {
                return this.BorrowRawPlace(conversion, semantics, operandType);
            }

            if (semantics is SemanticsKind.Ref or SemanticsKind.Uniq && BorrowsWrittenSlot(operandType))
            {
                // SPEC 13.5.6: @ref/@uniq borrow the immediately written slot whatever it stores; a stored
                // reference is Reborrowed only through @follow or at a fixed expected Type (SPEC 10.2).
                var pattern = this.types.Intern(BoundTypeKind.Semantics, null, semantics, [operandType]);
                if (!this.AdaptInput(conversion.Left, FixedPattern.Open(pattern), operandType, scope, null, null, out var adapted, out _, out _, explicitBorrow: true))
                {
                    return this.RecordWrite(conversion, this.BorrowFailure(conversion.Left, scope, semantics == SemanticsKind.Uniq), conversion.Left);
                }

                Complete(conversion.Right, adapted);
                HirTables.WriteConversion(conversion, ConversionBinding.Borrow);
                return Complete(conversion, adapted);
            }

            // SPEC 13.5.3: bare @owner names no Core and is not an operation; @copy, @move or a complete
            // target such as @owner/T states the acquisition.
            if (semantics == SemanticsKind.Owner)
            {
                Complete(conversion.Right, operandType);
                return this.Record(conversion, BindingFailure.BareOwningShorthand, []);
            }

            // SPEC 13.5.6: @objref and @objuniq borrow an object payload; another operand has none, as for @objref/T.
            if (semantics is SemanticsKind.ObjRef or SemanticsKind.ObjUniq && !this.IsNeverValue(conversion.Left, operandType))
            {
                Complete(conversion.Right, operandType);
                return this.Record(conversion, BindingFailure.InvalidAssignment, []);
            }

            this.Fail(conversion.Right, BindingFailure.Unsupported, true);
            return this.Fail(conversion, BindingFailure.Unsupported, true);
        }

        if (syntax is TypeSemanticsKoto { ConversionOperation: { } operation, Type: GenericsKoto written })
        {
            // SPEC 13.5.4, 23.2.2 (R9-M39): the operation's word and its list as written are its syntax, never a Type use: resolved here
            // whatever their number, as a call's callee and its Generics are (R7-M210), so the census counts them; U alone is bound as a Type.
            written.Identifier.BindingState = ResolvedState(written.Identifier.BindingState);
            written.BindingState = ResolvedState(written.BindingState);
            return WrittenTarget(conversion) is { } argument ? this.BindWrapConversion(conversion, scope, argument, operation)
                : this.BindConversionArity(conversion, scope, written.TypeArguments, operation);
        }

        if (syntax is TypeSemanticsKoto { Type: null } or IdentifierNameKoto &&
            this.LookupAdaptationTarget(syntax, scope, out var genericSemantics) is { } designation && genericSemantics)
        {
            return this.BindSemanticsAdaptation(conversion, scope, designation);
        }

        var target = this.BindConversionTarget(conversion.Right, scope, this.TypeContext(conversion.Right, scope));
        if (target is not null)
        {
            Complete(conversion.Right, target);
        }

        // Explicit owner targets use the same normalized numeric/identity operation.
        // Borrow and other ownership adaptations retain their separate rules.
        var plain = syntax is not TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false } explicitSemantics ||
            (explicitSemantics.SemanticsKind == SemanticsKind.Owner && explicitSemantics.SemanticsParameter is null);
        var operand = KotoHelper.UnwrapParentheses(conversion.Left);
        var signed = KotoHelper.SignedNumber(operand, out _);
        var literal = signed is { IsInteger: true };
        var floatingLiteral = signed is { IsInteger: false };
        if (plain && floatingLiteral && target is { IsInteger: true })
        {
            return this.BindTruncatedLiteral(conversion, target, operand);
        }

        var fit = plain && ((literal && (target is { HasIntegerArithmetic: true } || this.TakesGenericLiterals(target, scope, conversion))) || (target is { IsFloatingPoint: true } && (literal || floatingLiteral)));
        var previousLiteral = this.floatingIntegerLiteral;
        BoundType? source;
        try
        {
            this.floatingIntegerLiteral = fit && literal && target is { IsFloatingPoint: true }
                ? operand as NumberLiteralKoto ?? ((UnaryKoto)operand).Operand as NumberLiteralKoto : null;
            source = this.BindNode(conversion.Left, scope, fit ? target : PointerInput(target, literal, operand));
        }
        finally
        {
            this.floatingIntegerLiteral = previousLiteral;
        }

        if (source is null || target is null)
        {
            return Complete(conversion, null);
        }

        // A conversion of a Never operand passes it on (Abrupt); its same-Type acquisition of a Place is an Identity (IsNeverValue).
        if (ReferenceEquals(source, BoundType.Never) && (!ReferenceEquals(target, source) || this.IsNeverValue(conversion.Left, source)))
        {
            HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
            return Complete(conversion, BoundType.Never);
        }

        // SPEC 13.5.2: the operand of a numeric conversion, or of an Identity Acquisition to a read Type, is a read position, so
        // safe value-reference layers ending in a read Type supply its value, a qualifying pair layer included: such an operand is
        // read in every case and selects no case. Borrow, follow and object targets took the reference above.
        if (plain && target.HandleMode is null && !TryAdaptationSelector(target, out _))
        {
            source = this.ReadReferent(conversion.Left, source)!;
        }

        // SPEC 15.4.2 (From the operand), 13.5.1 (PLAN G203 (1)): NamesOperand's table takes every other target's omission from the
        // operand: a case target `s/U` compares U, since each case is the operation's layer over U (8.14; its outer Origin is the
        // operation's), and an operand's selector layer the target does not mirror compares its agreeing case (AgreeingCase, 8.15.2). An
        // undecided pair is the located Unsupported_Kd (G203 (4)). The pointer step decides a pointer form's (5.4) and the row an object
        // target's.
        var general = TakesOperandOrigins(conversion) && !ExplicitAdaptationPlan.IsRawPointerForm(source, target);
        var direct = target;
        var whole = target;
        var paired = target.Kind == BoundTypeKind.SemanticsApplication && TryPairLayer(target, out whole, out direct);
        var compared = paired ? direct : target;

        // SPEC 8.2.3 (PLAN G1696, G1008): a case target whose pair binder admits one Semantics has that Semantics as its head, which no
        // Type represents yet, so its result `s/U` would meet that head at a fit as a mismatch. It takes no omission, and the guard below
        // records the located Unsupported_Kd, until G1696 or G1008 lands (then the head reads, and the table takes it as any target's).
        if (general && HoldsTargetOmission(target, conversion) && !(paired && this.AdmittedSemantics(whole, scope).IsSingle()))
        {
            if (this.NamesOperand(compared, source, conversion) is null)
            {
                return this.RecordLocated(conversion, conversion.Right.Span);
            }

            var taken = this.TakeOmissions(compared, this.AgreeingCase(compared, source, scope), conversion);
            target = paired ? this.types.Rebuild(target, [taken], target.Origin, (BoundOrigin[])target.OriginArguments) : taken;
            Complete(conversion.Right, target);
        }

        // The general path's guard (PLAN G203 (1), G1724, G1725, G1696): a target omission no rule took, a one-Semantics case target's
        // included, is the located Unsupported_Kd where it decides the verdict (OmissionDecides; the typed borrow arm's case guard is its
        // second site, a selecting conversion) and the route that judges the conversion takes none: it selects, so the case route judges
        // each case by Select's rows, taking nothing; or its written pair differs, which the general path judges as written, not per case.
        // Elsewhere the route's own verdict stands: a case without an operation is its TypeMismatch_Kd, and a written pair that agrees is
        // Identity with the omission inferred (a raw layer's Origin fit).
        var selects = TryAdaptationSelector(target, out _) || TryAdaptationSelector(source, out _);
        if (HoldsTargetOmission(target, conversion) && (selects || (general && !this.SameStructuralPart(source, target))) &&
            this.OmissionDecides(source, target, conversion))
        {
            return this.RecordLocated(conversion, conversion.Right.Span);
        }

        if (selects)
        {
            return this.BindCaseAdaptation(conversion, scope, source, target);
        }

        if (target.HandleMode is not null)
        {
            return this.BindObjectAdaptation(conversion, scope, source, target);
        }

        if (ExplicitAdaptationPlan.IsRawPointerForm(source, target))
        {
            return this.CompletePointerConversion(conversion, scope, source, target);
        }

        if (!plain)
        {
            return this.Fail(conversion, BindingFailure.Unsupported, true);
        }

        // SPEC 13.5.3: an explicitly written owning Semantics on an unchanged Type is the same-Type
        // acquisition, including for numeric values; it is neither a transfer nor a numeric conversion.
        if (this.SameStructuralPart(source, target) && source.Semantics == SemanticsKind.Owner &&
            syntax is TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false, SemanticsKind: SemanticsKind.Owner, SemanticsParameter: null })
        {
            return this.CompleteIdentity(conversion, source, target);
        }

        // SPEC 8.7.4: a checked conversion between Types that satisfy PrimitiveInteger, including unbound ones, and the
        // conversions between a proven T and Wrapping<T>, including a generic literal fitted to Wrapping<T>.
        if ((this.IsGenericInteger(source, scope, conversion) && this.IsIntegerOperand(target, scope, conversion)) || (source.IsInteger && this.IsGenericInteger(target, scope, conversion)) ||
            (this.IsGenericWrapping(source, scope, conversion) && (ReferenceEquals(target, source) || ReferenceEquals(target, source.Components[0]))) ||
            (this.IsGenericWrapping(target, scope, conversion) && ReferenceEquals(source, target.Components[0])))
        {
            HirTables.WriteConversion(conversion, fit ? ConversionBinding.Literal : ConversionBinding.Integer);
            return Complete(conversion, target);
        }

        // SPEC 13.5.4: the only numeric conversion that involves a wrapping integer Type is between U and Wrapping<U>, which
        // keeps the value and the bits; a different integer argument or a floating-point Type is a static error, so that a
        // conversion whose name suggests wrapping never Aborts at runtime.
        if (source.IsWrappingInteger || target.IsWrappingInteger)
        {
            if (!ReferenceEquals(source.Underlying, target.Underlying))
            {
                return this.FailMismatch(conversion, conversion, source, target, ComparisonFailure.Shape);
            }

            HirTables.WriteConversion(conversion, fit ? ConversionBinding.Literal : ConversionBinding.Integer);
            return Complete(conversion, target);
        }

        if (source.IsNumeric && target.IsNumeric)
        {
            if (source.IsFloatingPoint && target.IsFloatingPoint)
            {
                HirTables.WriteConversion(conversion, fit ? ConversionBinding.Literal : ConversionBinding.Floating);
                return Complete(conversion, target);
            }

            // SPEC 13.5.4: a conversion between an integer and a floating-point Type; a valid one of a 128-bit integer remains an
            // implementation boundary. An integer conversion is checked against the target's range, whatever its width.
            if (!(source.IsInteger && target.IsInteger))
            {
                var integer = source.IsInteger ? source : target;
                if (integer.Width <= 64)
                {
                    HirTables.WriteConversion(conversion, ConversionBinding.Numeric);
                    return Complete(conversion, target);
                }

                return this.Fail(conversion, BindingFailure.Unsupported, true);
            }

            HirTables.WriteConversion(conversion, fit ? ConversionBinding.Literal : ConversionBinding.Integer);
            return Complete(conversion, target);
        }

        // SPEC 13.5.3 (PLAN G1261): the defined adaptations of a Type target that no route above took, one row per operand and target outer
        // Semantics (the target is no object handle here) with its verified path. Every other pair is the located Unsupported_Kd: a borrow or
        // object-borrow target a Type names (13.5.6's typed Borrow is the borrow arm's, by syntax), an object-borrow operand, a Semantics
        // parameter that selects no case. A newly verified pair adds a row.
        switch (source, target)
        {
            // Identity Acquisition of an owning operand's own Type: a Copy Place, a Temporary Value, or the value read of a reference to a
            // read Type (13.5.2, taken above).
            case ({ Semantics: SemanticsKind.Owner } or { HandleMode: not null }, _) when this.SameStructuralPart(source, target):
                return this.CompleteIdentity(conversion, source, target);

            // No defined operation reaches an owned target, a Type error, not an unimplemented form: from another owned Core (only a numeric
            // conversion changes one, so a Core primitive on one side only, or another position or range Type, differs in Shape), from an
            // object handle (its payload only by @follow, 13.5.5) or from a safe reference (a Non-Copy referent is never extracted).
            case ({ Semantics: SemanticsKind.Owner } or { HandleMode: not null } or { SafeReferent: not null }, { Semantics: SemanticsKind.Owner }):
                return source.Semantics == SemanticsKind.Owner && ((source.Kind == BoundTypeKind.Primitive) != (target.Kind == BoundTypeKind.Primitive) ||
                    (IsPositionOrRangeType(source) && IsPositionOrRangeType(target)))
                    ? this.FailMismatch(conversion, conversion, source, target, ComparisonFailure.Shape) : this.RecordTypeMismatch(conversion, conversion, source, target);

            default:
                return this.Fail(conversion, BindingFailure.Unsupported, true);
        }
    }
}
