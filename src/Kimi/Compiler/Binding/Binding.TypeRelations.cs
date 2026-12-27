// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Type relation (SPEC 3.8, 15.3.5, 15.6.1; DECISIONS BU-4): subtyping, identity up to Origin variance, read by Type-to-Type
// comparisons (identity tests, slot unification, ranking, contract and layer matching) through IsSubtype, IsSubtypeAt and
// FitsStructuralPart, and by the value fits (Binding.ValueFits.cs) below their root. Never relates only to itself: a
// Type holding Never is an ordinary Type, and Never fitting is a value judgment (SPEC 3.8), as 10.7's result compatibility is a
// callable one (CallableSignatureFits). Each entry is one query of the relation's one walk (RelationWalk, Binding.TypeRelations.Walk.cs).
public sealed partial class Binding
{
    // SPEC 3.8: whether `actual` is a subtype of `expected`.
    internal bool IsSubtype(BoundType actual, BoundType expected)
        => new RelationWalk(this, null, null, OriginPart.Judged).Fits(actual, expected);

    // IsSubtype with the walk's first failure, for a comparison that records its mismatch (FailMismatch).
    internal bool IsSubtype(BoundType actual, BoundType expected, out ComparisonFailure failure)
    {
        var walk = new RelationWalk(this, null, null, OriginPart.Judged);
        var fits = walk.Fits(actual, expected);
        failure = walk.Failure;
        return fits;
    }

    // SPEC 10.4 step 2, 15.6.1: the structural part with every Origin binding treated as equal, inside Function Types too, since Origin
    // bindings never rank candidates.
    internal bool FitsStructuralPart(BoundType actual, BoundType expected)
        => new RelationWalk(this, null, null, OriginPart.Everywhere).Fits(actual, expected);

    // FitsStructuralPart with whether its walk held a part against an open atom (RelationWalk.MetOpenSlot), for the identity questions
    // that read it (Binding.OpenSlots: such a pair holds for a fit and is identical for none, SPEC 10.8 Unbound slots).
    internal bool FitsStructuralPart(BoundType actual, BoundType expected, out bool metOpenSlot)
    {
        var walk = new RelationWalk(this, null, null, OriginPart.Everywhere);
        var fits = walk.Fits(actual, expected);
        metOpenSlot = walk.MetOpenSlot;
        return fits;
    }

    // SPEC 10.7, 15.3.7, 15.6.1: callable compatibility of a Function value's signature with a required one at `use` (a Callable
    // proof's; a Closure's and a Function Item's contract is DefinitionContractFits'), a whole-contract comparison: its member Origins
    // and the implementation's conditions, its own well-formedness among them (the owner's (a); FunctionFits), are proven from the
    // required signature's premises and those of `use` alone (DECISIONS BU-93); a region conjunct is not proven (no row reader).
    internal bool CallableSignatureFits(BoundType actual, BoundType expected, Koto use, out ComparisonFailure failure)
    {
        var walk = new RelationWalk(this, this, use, OriginPart.Contract);
        var fits = walk.Fits(actual, this.CompatibleSignature(actual, expected));
        failure = walk.Failure;
        return fits;
    }

    // SPEC 3.8 at a use whose premises and Origins the relation reads, in the whole-contract comparison `comparison` (SPEC 15.3.7), whose
    // required signature's own well-formedness its proofs assume.
    internal bool IsSubtypeAt(BoundType actual, BoundType expected, Koto use, in CallableInstance comparison)
        => new RelationWalk(this, this, use, OriginPart.Judged).Fits(actual, expected, instance: comparison);

    // SPEC 10.7: an implementation's result R fits a required result Q when R <: Q or R is Never, at the result's top level only: the
    // result R is compared as, Q where R is Never (Q stays a premise).
    private static BoundType CompatibleResult(BoundType result, BoundType required) => ReferenceEquals(result, BoundType.Never) ? required : result;

    // SPEC 10.7, 10.8: the same rule from the required side, for a match that the later fit relates by 10.7: the required result a known
    // result is matched against, Never where it is Never (CompatibleResult), which then names no slot and supplies no evidence.
    private static BoundType RequiredResult(BoundType result, BoundType required) => ReferenceEquals(CompatibleResult(result, required), result) ? required : result;

    // SPEC 15.3.5, 15.8.1: the Semantics invariant in their target (uniq, obj, objuniq, raw), the one set both arms of IsInvariantLayer
    // read.
    private const SemanticsMask InvariantTargets = SemanticsMask.Uniq | SemanticsMask.Obj | SemanticsMask.ObjUniq | SemanticsMask.Raw;

    // SPEC 15.3.5: the layers invariant in their target: a layer of an InvariantTargets Semantics, and a pair layer whose binder admits
    // one of them (InvariantAdmitted), since a relation between pair layers must hold for every admitted Semantics. A comparison without
    // a Binding sees only the concrete layers.
    private static bool IsInvariantLayer(BoundType type, Binding? binding, Koto? use, in CallableInstance comparison)
        => (type.Semantics.ToMask() & InvariantTargets) != 0 || (binding is not null && binding.InvariantAdmitted(type, use, comparison));

    // The images of an occurrence's declared Origin slots: its Origin arguments, or a Slice's one slot, its layer Origin, written into the
    // caller's `single` so that no Slice occurrence allocates.
    private static ReadOnlySpan<BoundOrigin> OccurrenceOrigins(BoundType owner, Span<BoundOrigin> single)
    {
        if (owner.Kind == BoundTypeKind.Slice && owner.Origin is { } origin)
        {
            single[0] = origin;
            return single;
        }

        return (BoundOrigin[])owner.OriginArguments;
    }

    // SPEC 8.3.2 Conjunction, 8.3.3 Limits, 23.1.2 (OE-418, OE-419): an unscoped fit's verdict as a part of a combined decision: Proven
    // where it fits, Unknown where its walk held a rested side and failed nowhere else (failure none, RelationWalk.Held), Refuted where a
    // part failed on its own. A decision over several parts joins them by CombineProof's conjunction: an independent failure decides and
    // is the decision's failure (the first; the caller stops there), a held part makes it Unknown (failure none) and never ends the parts
    // before the rest are walked, and only then a fit. A scoped comparison reads the sink itself (RestsOnHeld, its scoped twin). A joint
    // check over all parts (an Origin solve, a clause check) after a held part may rest on it: Unknown (as CallableContracts' solve and
    // clause check). A false entry that no walk decided publishes Shape, never none.
    private static ConstraintProof FitProof(bool fits, in ComparisonFailure failure)
        => fits ? ConstraintProof.Proven : failure.Kind == ComparisonFailureKind.None ? ConstraintProof.Unknown : ConstraintProof.Refuted;

    // R7-C2e2 e2-5b (SPEC 8.6.3, 8.3.1): a judgment's verdict as its reader reads it against the held sink: Unknown when a relation the
    // judgment read held a side since `mark` (heldPairs grew: the verdict may rest on a part no evidence decides yet), else `verdict`.
    private ConstraintProof RestsOnHeld(int mark, ConstraintProof verdict) => this.heldPairs != mark ? ConstraintProof.Unknown : verdict;

    // The one opening of a comparison's required signature (SPEC 15.3.7: required universal Origins are rigid): its own per-call Origins are
    // the atoms of the comparison's level in its chain (BoundOrigin.InputSlot), `outer` the comparisons around it. A signature that
    // quantifies no input is its own; so is an opened one.
    private BoundType OpenedSignature(BoundType required, ComparisonPremises? outer)
    {
        if (required.Binder is not { } binder)
        {
            return required;
        }

        var level = 1;
        for (; outer is not null; outer = outer.Outer)
        {
            level++;
        }

        return this.RestatedSignature(required, binder, level);
    }

    // The required signature an implementation's is compared, or a known one matched, against: the required one, its result RequiredResult's.
    private BoundType CompatibleSignature(BoundType implementation, BoundType required)
    {
        if (implementation.Kind != BoundTypeKind.Function || required.Kind != BoundTypeKind.Function ||
            implementation.Components.Count != 2 || required.Components.Count != 2)
        {
            return required;
        }

        var result = RequiredResult(implementation.Components[1], required.Components[1]);
        return ReferenceEquals(result, required.Components[1]) ? required
            : this.types.Rebuild(required, [required.Components[0], result], required.Origin, (BoundOrigin[])required.OriginArguments);
    }

    // SPEC 8.3.2, 8.2.3, 10.7: whether a call signature is known to differ from a required one as compatibility compares it: its
    // structure alone (Origins erased; a Never result compared as the required result, CompatibleSignature), Refuted by the identity
    // judge (IdentityRefuted, whose reading is `read`). The one refutation of 10.7's rule, read by the Callable judge (JudgeConstraintAtom).
    private bool CallableSignatureRefuted(BoundType signature, BoundType required, BindingScope scope, out IdentityClasses? read)
        => this.IdentityRefuted(this.types.Erase(this.CompatibleSignature(signature, required)), this.types.Erase(signature), scope, out read);

    // SPEC 8.1.1: the direct target of a pair binder's binding: a family's case by case, a layer's target, a Type parameter's or pair
    // original's projection, and a value Type or an owner-proven abstract Type itself; a binding that forms no Type has none represented
    // (Unformed, BU-240).
    private BoundType? DirectTarget(BoundType whole)
    {
        if (whole.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            return this.TransformFamily(whole, FamilyTransform.Target);
        }

        if (whole.Kind is BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication)
        {
            return whole.Components[0];
        }

        if (whole.Kind == BoundTypeKind.Parameter)
        {
            return this.IsAbstractBinding(whole) ? this.types.Selector(whole).Type! : whole;
        }

        return this.FormsUnder(whole) ? whole : this.Unformed();
    }

    // A Type with its binder's slots, lengths and pair Origins and the images of its Origin binder's declared slots and per-call atoms
    // substituted in one pass, so an argument's own Origins are never mapped again (PLAN G425, G457). The Origin binder is `binder`, or a
    // constructor whose Type slots its structure owns (CallSlotOwner) or an accessor's binder (OriginBinder). One outermost call is one query
    // of the substitution table, its binder, arguments, lengths and images fixed, so a part shared within the Type is substituted once
    // (DECISIONS BU-19).
    private BoundType? SubstituteType(
        BoundType type,
        Koto binder,
        ReadOnlySpan<BoundType?> arguments,
        ReadOnlySpan<BoundLength?> lengths = default,
        ReadOnlySpan<BoundOrigin> origins = default,
        PerCallImages images = default,
        Koto? originBinder = null)
        => this.Substitute(type, new CallSubstitution(originBinder ?? binder, arguments, lengths, origins) { SlotOwner = binder, Images = images });

    // An Origin of a declaration-terms Type under a substitution, each atom mapped once: its SlotImage under the Origin binder's images, else
    // a pair's `o` through its Type argument (PairOuterImage); a meet is rebuilt from its operands' images only when one of them changes.
    private BoundOrigin SubstituteSlotOrigin(BoundOrigin origin, in CallSubstitution substitution)
    {
        var image = new SubstitutedImage(this, substitution);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly ref struct SubstitutedImage(Binding binding, in CallSubstitution substitution) : IOriginImage
    {
        private readonly CallSubstitution substitution = substitution;

        public BoundOrigin Of(BoundOrigin atom) => binding.AtomImage(atom, this.substitution) ?? atom;
    }

    // Without images no atom but a failed one has a SlotImage (PerCallImages.Call), so the common substitution of Type slots alone reads the
    // pair arm only, through the one pass's column (PairOuterImage; R7-M153).
    private BoundOrigin? AtomImage(BoundOrigin origin, in CallSubstitution substitution)
        => (substitution.Every is { } every && Quantified(origin, every.Declaration) ? every.Of(origin) : null) ??
            substitution.Owned?.GetValueOrDefault(origin) ??
            (substitution.Origins.IsEmpty && substitution.Images.IsEmpty && origin.Kind != OriginKind.Unbound ? null : this.SlotImage(origin, substitution.Binder, substitution.Origins, substitution.Images, default)) ??
            this.PairOuterImage(origin, substitution) ??
            (substitution.Declaring is null ? null : this.DeclaringImage(origin, substitution.Declaring));

    // SPEC 15.6.4 (PLAN G457, G707): an atom's image under the occurrence of the Type declaring the binder, the second binder of the one
    // pass: its Origin arguments' (OccurrenceOrigins). A pair's `o` reads the column the one pass picks, the occurrence's included
    // (PairOuterImage through CallSubstitution.Slot).
    private BoundOrigin? DeclaringImage(BoundOrigin origin, BoundType declaring)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var origins = OccurrenceOrigins(declaring, single);
        return origins.IsEmpty ? null : this.SlotImage(origin, declaring.Symbol!.Declaration, origins, default, default);
    }

    // The parts the substitution core rewrote in the latest pass: one per SubstituteTypeCore call, a leaf or a part past substitutedParts.
    private int substitutedPartVisits;

    /// <summary>Gets the parts the substitution core (SubstituteTypeCore) rewrote in the latest pass, a leaf or a part past its table,
    /// which the scaling checks read.</summary>
    internal int SubstitutedPartWork => this.substitutedPartVisits;

    // A part of a substitution query. Without length arguments a part with neither an abstract part nor an Origin is its own image: every
    // arm that changes a part substitutes a slot of an abstract kind, a length, an Origin or an interpolation-bound term's value Types (an
    // abstract part, BoundLength.HasAbstractPart).
    private BoundType? SubstitutePart(BoundType type, in CallSubstitution substitution, uint query)
    {
        if (substitution.Lengths.IsEmpty && !type.HasAbstractPart && !type.CarriesAnyOrigin)
        {
            return type;
        }

        if (type.Components.Count == 0)
        {
            return this.SubstituteTypeCore(type, substitution, query);
        }

        if (!this.substitutedParts.TryGet(type, query, out var image))
        {
            image = this.SubstituteTypeCore(type, substitution, query);
            this.substitutedParts.Set(type, query, image);
        }

        return image;
    }

    // SPEC 8.1.2 (PLAN G886): whether the substitution binds `symbol`, the parameter or the selector that a parameter, a target, a layer or a
    // family names, and its binding: a declared symbol's is its slot's argument (null: not solved), a made selector's (TyCtxt.Selector) the
    // image of the abstract Type that it stands for, in the same one pass.
    private bool SelectorBinding(BindingSymbol symbol, in CallSubstitution substitution, uint query, out BoundType? binding)
    {
        var slot = substitution.Slot(symbol.Root, out var column);
        binding = symbol.Selected is { } selected ? this.SubstitutePart(selected, substitution, query) : (uint)slot < (uint)column.Length ? column[slot] : null;
        return slot >= 0 || !ReferenceEquals(binding, symbol.Selected);
    }

    private BoundType? SubstituteTypeCore(BoundType type, in CallSubstitution substitution, uint query)
    {
        this.substitutedPartVisits++;
        if (substitution.Self is { } self && IsContractSelf(type))
        {
            return self;
        }

        BoundType? whole = null;
        var bound = type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation &&
            this.SelectorBinding(type.Symbol!, substitution, query, out whole);
        if (bound && type.Kind == BoundTypeKind.SemanticsAdaptation && whole is { } selection)
        {
            if (selection.Kind == BoundTypeKind.SemanticsAdaptation)
            {
                return this.SubstituteFamilyArgument(type, substitution, selection);
            }

            if (!this.IsAbstractBinding(selection))
            {
                return FamilyCase(type, selection.Semantics) is { } child ? this.SubstitutePart(child, substitution, query) : null;
            }
        }

        if (bound && type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            if (whole is null)
            {
                return null;
            }

            // SPEC 8.1.2: an original `s/T` denotes the pair's binding (TyCtxt.PairBinding), its projection `T` the direct target.
            var projected = type.Kind == BoundTypeKind.TargetProjection ? this.DirectTarget(whole)
                : type.Symbol is { Kind: BindingSymbolKind.SemanticsTarget } ? this.types.PairBinding(whole) : whole;
            return projected is not null && type.Origin is { } replacement ? this.AnnotatedOriginal(projected, this.SubstituteSlotOrigin(replacement, substitution)) : projected;
        }

        // DECISIONS BU-60: the Type instance a closure's context holds is a part of the Closure Type: its held row (PartsOf) is substituted
        // with the own parts and rebuilt into the context (RebuildParts; B's ruling (n): a held instance has no lengths).
        var parts = this.PartsOf(type);
        if (parts.Types.Count == 0 && type.LengthArguments.Length == 0 && !type.CarriesOrigin)
        {
            return type;
        }

        var scratch = this.RentTypes(parts.Types.Count);
        var itemLengths = this.lengthScratch.Rent(type.LengthArguments.Length);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var length = type.Length;
            var expression = type.LengthExpression;
            if (expression is not null && (!substitution.Lengths.IsEmpty || expression.HasAbstractPart))
            {
                expression = this.SubstituteLength(expression, substitution);
                if (expression is null || (expression.IsConstant && !ValidLength(expression.Value)))
                {
                    return null;
                }

                if (expression.IsConstant)
                {
                    length = expression.Value;
                    expression = null;
                }
            }

            var changed = length != type.Length || !ReferenceEquals(expression, type.LengthExpression);
            for (var i = 0; i < type.LengthArguments.Length; i++)
            {
                var argument = type.LengthArguments[i];
                itemLengths[i] = argument is null || substitution.Lengths.IsEmpty ? argument : this.SubstituteLength(argument, substitution);
                if (argument is not null && (itemLengths[i] is null || (itemLengths[i]!.IsConstant && !ValidLength(itemLengths[i]!.Value))))
                {
                    return null;
                }

                changed |= !ReferenceEquals(argument, itemLengths[i]);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                var substituted = this.SubstitutePart(parts.Types[i], substitution, query);
                if (substituted is null)
                {
                    return null;
                }

                scratch[i] = substituted;
                changed |= !ReferenceEquals(substituted, parts.Types[i]);
            }

            if (bound)
            {
                if (whole is null)
                {
                    return null;
                }

                if (type.Kind == BoundTypeKind.SemanticsAdaptation)
                {
                    // The re-formed cases may be the binder's application (TypeFamily), which the argument applies as any application.
                    var family = this.TypeFamily(type.Symbol!, (SemanticsMask)type.Length, scratch.AsSpan(0, type.Components.Count));
                    return family.Kind == BoundTypeKind.SemanticsAdaptation ? this.SubstituteFamily(family, whole)
                        : TryPairLayer(family, out var formed, out var target) && ReferenceEquals(formed, type.Symbol!.WholeType)
                        ? this.ApplySemantics(whole, target, family.Origin) : family;
                }

                return this.ApplySemantics(whole, scratch[0], type.Origin is { } slotOrigin ? this.SubstituteSlotOrigin(slotOrigin, substitution) : null);
            }

            // SPEC 8.1.1, 8.1.2: every `o` of the binder's pairs, as an outer Origin, a meet operand or an Origin argument, is bound
            // through its Type argument.
            var origin = type.Origin is { } outer ? this.SubstituteSlotOrigin(outer, substitution) : null;
            if (type.RawOrigin is { } raw)
            {
                origin = this.SubstituteSlotOrigin(raw, substitution);
            }

            changed |= !ReferenceEquals(origin, type.Origin ?? type.RawOrigin);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.SubstituteSlotOrigin(parts.Origins[i], substitution);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed
                ? this.RebuildParts(type, this.types.Intern(type.Kind, type.Symbol, type.Semantics, scratch.AsSpan(0, type.Components.Count), length, origin, origins.AsSpan(0, type.OriginArguments.Count), expression, type.InstanceContext, itemLengths.AsSpan(0, type.LengthArguments.Length), type.Binder), scratch.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count))
                : type;
        }
        finally
        {
            this.originScratch.Return(origins, clearArray: true);
            this.typeScratch.Return(scratch, clearArray: true);
            this.lengthScratch.Return(itemLengths, clearArray: true);
        }
    }
}
