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
    // required result it is compared against.
    private static BoundType CompatibleResult(BoundType result, BoundType required) => ReferenceEquals(result, BoundType.Never) ? BoundType.Never : required;

    // SPEC 15.3.5, 15.8.1: the Semantics invariant in their target (uniq, obj, objuniq, raw), the one set both arms of IsInvariantLayer
    // read.
    private const SemanticsMask InvariantTargets = SemanticsMask.Uniq | SemanticsMask.Obj | SemanticsMask.ObjUniq | SemanticsMask.Raw;

    // SPEC 15.3.5: the layers invariant in their target: a layer of an InvariantTargets Semantics, and a pair layer whose binder admits
    // one of them (InvariantAdmitted), since a relation between pair layers must hold for every admitted Semantics. A comparison without
    // a Binding sees only the concrete layers.
    private static bool IsInvariantLayer(BoundType type, Binding? binding, Koto? use, in CallableInstance comparison)
        => (type.Semantics.ToMask() & InvariantTargets) != 0 || (binding is not null && binding.InvariantAdmitted(type, use, comparison));

    // SPEC 10.7: within one Callable comparison, `a` outlives `b` after the implementation's call-time Origins are instantiated. The
    // required per-call Origins are rigid: one outlives another only at the same position or by the own well-formedness of the
    // comparison's required signatures (the owner's (a)), and a fixed Origin outlives one only when it is static, since the call that
    // binds it may come after every point of the enclosing body. A meet outlives an Origin when each operand does, and an Origin
    // outlives a meet when the premises alone prove it to outlive one operand, else by the comparison's one decision over the whole meet
    // (SPEC 15.3.6: never split); nested meets stop at depth 8. `condition` is the Semantics cases the relation is
    // required in (SPEC 15.6.5), so a premise of those cases proves it. `owner` is the walk's Binding, which reads Types' parts (PartsOf);
    // `binding` gives the region facts, null for a walk that judges without them.
    private static bool InstanceOutlives(BoundOrigin a, BoundOrigin b, in CallableInstance instance, Binding owner, Binding? binding, Koto? use, BorrowPattern condition = default)
    {
        return Outlives(a, b, instance, 0);

        // The ends as written, before the implementation's per-call Origins are instantiated: every exit hands them so to the comparison's
        // one decision for a region conjunct (LeavesBodyRows, directly or through FitOrigin), which instantiates where it reads them.
        bool Outlives(BoundOrigin writtenLonger, BoundOrigin writtenShorter, in CallableInstance comparison, int depth)
        {
            if (depth > 8)
            {
                return false;
            }

            var longer = comparison.Instantiate(writtenLonger);
            var shorter = comparison.Instantiate(writtenShorter);
            if (ReferenceEquals(longer, shorter) || longer.Kind == OriginKind.Static)
            {
                return true;
            }

            if (longer.Kind == OriginKind.Intersection)
            {
                for (var i = 0; i < longer.Operands.Count; i++)
                {
                    if (!Outlives(longer.Operands[i], writtenShorter, comparison, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (shorter.Kind == OriginKind.Intersection)
            {
                // SPEC 15.3.6: `x outlives a` proves `x outlives (a and b)`, and a meet on the right is never split into separate
                // requirements. Each operand is tried by the premises alone (the comparison without its row sink, CallableInstance.Rows);
                // with none proven, the meet goes whole to the one decision, as FitOrigin hands it without an implementation signature,
                // so no operand's row stands for the meet.
                var premises = comparison with { Rows = null };
                for (var i = 0; i < shorter.Operands.Count; i++)
                {
                    if (Outlives(writtenLonger, shorter.Operands[i], premises, depth + 1))
                    {
                        return true;
                    }
                }

                return binding is not null && binding.LeavesBodyRows(writtenLonger, writtenShorter, use!, comparison, condition, null);
            }

            if (comparison.IsRequiredSlot(longer) || comparison.IsRequiredSlot(shorter))
            {
                // A required per-call Origin relates to another only through the required signatures' own well-formedness; a local
                // region at the longer end is the comparison's one decision's (LeavesBodyRows, the L1 lift), on the written ends.
                return binding is not null && (binding.ProvesOriginOutlives(longer, shorter, use!, binding.formingBody, comparison, condition) ||
                    binding.LeavesBodyRows(writtenLonger, writtenShorter, use!, comparison, condition, null));
            }

            if (shorter is { Kind: OriginKind.Inference, Open: true } && comparison.IsResultOnlyOrigin(longer, owner))
            {
                return true;
            }

            return binding is null ? OriginOutlives(longer, shorter) : binding.FitOrigin(writtenLonger, writtenShorter, use!, comparison, condition);
        }
    }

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

    // The required signature an implementation's is compared against (CompatibleResult): the required one, its result replaced.
    private BoundType CompatibleSignature(BoundType implementation, BoundType required)
    {
        if (implementation.Kind != BoundTypeKind.Function || required.Kind != BoundTypeKind.Function ||
            implementation.Components.Count != 2 || required.Components.Count != 2)
        {
            return required;
        }

        return ReferenceEquals(CompatibleResult(implementation.Components[1], required.Components[1]), required.Components[1]) ? required
            : this.types.Rebuild(required, [required.Components[0], BoundType.Never], required.Origin, (BoundOrigin[])required.OriginArguments);
    }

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
            return whole.Symbol!.Kind == BindingSymbolKind.SemanticsTarget ? whole.Symbol.Type!
                : this.IsAbstractBinding(whole) ? this.types.Intern(BoundTypeKind.TargetProjection, whole.Symbol, SemanticsKind.Owner, []) : whole;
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

    // SubstituteType's binder slots and Origins alone, continuing the substitution query `query` (StoredType's part form).
    private BoundType? SubstituteType(BoundType type, Koto binder, ReadOnlySpan<BoundType?> arguments, ReadOnlySpan<BoundOrigin> origins, uint query)
        => this.Substitute(type, new CallSubstitution(binder, arguments, default, origins) { SlotOwner = binder }, query);

    // An Origin of a declaration-terms Type under a substitution, each atom mapped once: its SlotImage under the Origin binder's images, else
    // a pair's `o` through its Type argument (PairOuterImage); a meet is rebuilt from its operands' images only when one of them changes.
    private BoundOrigin SubstituteSlotOrigin(BoundOrigin origin, in CallSubstitution substitution)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return this.AtomImage(origin, substitution) ?? origin;
        }

        var changed = false;
        for (var i = 0; i < origin.Operands.Count && !changed; i++)
        {
            changed = this.AtomImage(origin.Operands[i], substitution) is { } image && !ReferenceEquals(image, origin.Operands[i]);
        }

        if (!changed)
        {
            return origin;
        }

        var result = this.AtomImage(origin.Operands[0], substitution) ?? origin.Operands[0];
        for (var i = 1; i < origin.Operands.Count; i++)
        {
            result = this.Meet(result, this.AtomImage(origin.Operands[i], substitution) ?? origin.Operands[i]);
        }

        return result;
    }

    // Without images no atom has a SlotImage, so the common substitution of Type slots alone reads the pair arm only, through the one
    // pass's column (PairOuterImage; R7-M153).
    private BoundOrigin? AtomImage(BoundOrigin origin, in CallSubstitution substitution)
        => (substitution.Origins.IsEmpty && substitution.Images.IsEmpty ? null : this.SlotImage(origin, substitution.Binder, substitution.Origins, substitution.Images, default)) ??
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

    private BoundType? SubstituteTypeCore(BoundType type, in CallSubstitution substitution, uint query)
    {
        this.substitutedPartVisits++;
        var slot = substitution.Slot(type.Symbol, out var slotArguments, out _);
        if (type.Kind == BoundTypeKind.SemanticsAdaptation && slot >= 0 && slot < slotArguments.Length && slotArguments[slot] is { } selection)
        {
            if (selection.Kind == BoundTypeKind.SemanticsAdaptation)
            {
                return this.SubstituteFamilyArgument(type, substitution, slot, selection);
            }

            if (!this.IsAbstractBinding(selection))
            {
                return FamilyCase(type, selection.Semantics) is { } child ? this.SubstitutePart(child, substitution, query) : null;
            }
        }

        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && slot >= 0)
        {
            if ((uint)slot >= (uint)slotArguments.Length)
            {
                return null;
            }

            var whole = slotArguments[slot];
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

            if (type.Kind is BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation && slot >= 0)
            {
                if ((uint)slot >= (uint)slotArguments.Length)
                {
                    return null;
                }

                var whole = slotArguments[slot];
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
