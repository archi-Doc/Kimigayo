// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Where a part of a written Type stands for an applied associated Type's domain (NestedPart).
    private const byte Outside = 1;
    private const byte NestedInput = 2;
    private const byte NestedResult = 4;

    // Persist declaration storage across provisional/final binding passes. No environment is
    // allocated for declarations with neither written relations nor declared names.
    private readonly OriginDeclarationRows originDeclarations;

    private readonly DiscoveredOriginRows discoveredOrigins;

    // The domains that one walk found (AddDomains) and the projections that it met where a domain counts, its caller's until the next.
    private readonly List<OriginRelation> domains = new();
    private readonly List<BoundType> outsideProjections = new();
    private OriginRewriteVisitor? originRewriteVisitor;

    // SPEC 15.3.5, 6.1.3 (R7-P7b-2, the owner's O-560 (a)): a Type's parts as every relation, identity, inference, rewrite and display
    // walk reads them, in one numbering: its Origin arguments, then its held row's Origin slots (Origins), and its components, then its
    // held row's Type slots (Types), the held row being the instance a Type-held definition is read in (TyCtxt.HeldInstance); a Type with
    // no held instance has only its own. A held entry's variance is HeldSlotVariance's.
    internal TypeParts PartsOf(BoundType type)
        => this.types.HeldInstance(type) is { } held ? new(new(type.OriginArguments, held.OriginArguments), new(type.Components, held.Components))
            : new(new(type.OriginArguments, Array.Empty<BoundOrigin>()), new(type.Components, Array.Empty<BoundType>()));

    // SPEC 15.3.5, 15:387, 15:393, 06:80 (R7-P7b-2, R7-P7b-3; DECISIONS R4-M159's Variance bullet): the occurrence of held slot `slot` of
    // a Type-held definition's Type in its definition's signature (HeldSlotPosition's Every.At), its declaring Type's slot in its own frame
    // (SelfType), an Origin slot's atom or a Type slot's parameter; Unused where no Closure signature names it, so always for an Item's.
    // One numbering over HeldInstance(type): the held Origin slots, then the held Type slots, so PartsOf's held .Origins[i] is slot
    // i - type.OriginArguments.Count and its held .Types[i] is (parts.Origins.Count - type.OriginArguments.Count) +
    // i - type.Components.Count; SlotPropertyPart, Occurrences and Relate pass it so. Final while schema variances are pending: no
    // composition yields Unused (ComposeVariance). PartsOf's layout is the own parts, then the held row, and nothing after it: a part
    // appended after the held row (G1466p; B's ruling (z) 7) must bound these held loops and this numbering by HeldInstance's counts.
    internal OriginVariance HeldSlotOccurrence(BoundType type, int slot) => this.HeldSlotPosition(type, slot).Position.At;

    // A held slot's variance (Relate, Occurrences, PartVariance, PlaceCommonType): its occurrence; one never named is invariant (15:393).
    internal OriginVariance HeldSlotVariance(BoundType type, int slot)
        => this.HeldSlotOccurrence(type, slot) is var variance && variance == OriginVariance.Unused ? OriginVariance.Invariant : variance;

    // SPEC 15.3.5 (R7-P7b-2, B's ruling (m)): the variance of a Type's Type part `index` in PartsOf's numbering (a precondition), the one
    // every walk over a Type's parts reads for a Type part (Relate, Occurrences, PlaceCommonType, ComponentPolarity,
    // SlotPropertyPart; B's ruling (z15)): an own component's ComponentVariance, a held Type slot's HeldSlotVariance, in design-b3a §3e's
    // numbering (the held Origin slots first). `use` and `comparison` are the reading site's relation scope, which ComponentVariance's
    // layer arm reads (B's ruling (z14)); `null, default` is the binder's declaring scope.
    internal OriginVariance PartVariance(BoundType type, int index, Binding? binding, Koto? use, in CallableInstance comparison)
        => index < type.Components.Count ? ComponentVariance(type, index, binding, use, comparison)
            : this.HeldSlotVariance(type, this.types.HeldInstance(type)!.OriginArguments.Count + index - type.Components.Count);

    // R7-P7b-2 (B's rulings (m), (n)): the one write of every rewrite and place walk over a Type's parts, in PartsOf's numbering. `own` is
    // the Type the caller built from `type`'s own parts (by Rebuild, or by its own Intern where it also changes fields that are no parts);
    // where `type` has a held instance, that instance is rebuilt from the held entries (past the own counts) and gives `own`'s context
    // (MapHeld). Without one, `own` is the result.
    internal BoundType RebuildParts(BoundType type, BoundType own, ReadOnlySpan<BoundType> components, ReadOnlySpan<BoundOrigin> origins)
        => this.types.HeldInstance(type) is { } held
            ? this.WithContext(own, this.types.MapHeld(type, this.types.Rebuild(held, components[type.Components.Count..], held.Origin, origins[type.OriginArguments.Count..])))
            : own;

    private static Koto? OriginOwner(Koto node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (IsOriginOwner(current))
            {
                // SPEC 15.3.4: a Case's payload list is an inner form of the same kind; the Case owns the names that its payloads declare, each
                // refused.
                return current is { Akind: KotoKind.EnumCase, Parent: { Akind: KotoKind.EnumCase } outer } ? outer : current;
            }
        }

        return null;
    }

    // SPEC 8.6.1, 8.8.1, 15.3.4: whether `node` stands in a conformance clause, `Self is C` of a struct or an enum, with `when` conditions or without: the one
    // clause whose Contract reference declares Origins, its Type's or its block's.
    private static bool InConformanceClause(Koto node)
        => ConstraintAt(node) is { } clause && (DeclaresConformance(clause) ||
            (IsSelfConstraint(clause) && clause.Parent is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: StructKoto or EnumKoto }));

    private static IsKoto? ConstraintAt(Koto node)
    {
        var parent = node.Parent;
        while (parent is not (null or IsKoto) && !IsOriginOwner(parent))
        {
            parent = parent.Parent;
        }

        return parent as IsKoto;
    }

    // SPEC 15.3.3, 15.3.4: the declarations that an Origin declared in them belongs to, one row per kind; OriginOwner returns the nearest. A
    // Property, a Case and a local own no clause. An alias declares none: a refused name in its target is known in it alone.
    private static bool IsOriginOwner(Koto node) => node switch
    {
        FunctionKoto or PropertyAccessorKoto or AliasKoto or VariableKoto => true,
        DeclarationContainerKoto or IsKoto { IsAssociatedConstraint: true } => true,

        // SPEC 15.3.4: a name declared in a conformance clause is its declaration's; a conditional conformance owns its `when` list's and its
        // implementation block's, and a Contract-wide clause its own (a Contract has no Origins).
        IsKoto { Parent: ContractKoto } or SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto } => true,
        _ => node.Akind is KotoKind.EnumCase or KotoKind.AssociatedType,
    };

    // SPEC 15.3.4, 8.10: where a written Origin may name a nested signature's per-call Origin, a Function Type's or an anonymous function's: inside its binder
    // only, since a per-call Origin never escapes it, and there also in the Type of another input. An input that names itself, or one that leads back to it, is a
    // circle, which the demand of its Type refuses (BindType).
    private static bool OriginVisible(BoundOrigin origin, Koto use)
    {
        if (origin.Binder is FunctionTypeKoto || origin is { Kind: OriginKind.Input, Binder: FunctionKoto { IsAnonymous: true } })
        {
            if (!IsWithin(use, origin.Binder))
            {
                return false;
            }
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!OriginVisible(origin.Operands[i], use))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.3.5: the variance of a position nested at `inner` within a position of variance `outer`; an unused position is compared
    // as an invariant one (RelationWalk).
    private static OriginVariance ComposeVariance(OriginVariance outer, OriginVariance inner)
        => outer == OriginVariance.Invariant || inner is OriginVariance.Invariant or OriginVariance.Unused ? OriginVariance.Invariant
            : inner == OriginVariance.Covariant ? outer
            : outer == OriginVariance.Covariant ? OriginVariance.Contravariant : OriginVariance.Covariant;

    // SPEC 15.3.5, 15.3.6: the row of one variable's positions joined, in either order: equal positions keep their variance, different
    // ones are invariant, and no position (Unused) adds none. Read by an atom's occurrences (OccurrenceVariance).
    private static OriginVariance JoinVariance(OriginVariance a, OriginVariance b)
        => a == OriginVariance.Unused || a == b ? b : b == OriginVariance.Unused ? a : OriginVariance.Invariant;

    // OccurrenceOf's grouping of a target's occurrences (DECISIONS R7-M254): occurrences of variance `at` with the pair layers `pairs`,
    // named by the Origin `by`, join the target's own group where `by` is the target, else the group of the meet `by` that names it as
    // an operand (MeetPosition). Every occurrence is grouped so, a premise's (TargetPremises) included.
    private static RegionPosition Grouped(RegionPosition into, BoundOrigin by, BoundOrigin target, OriginVariance at, PairOccurrences pairs)
        => ReferenceEquals(by, target) ? into.Join(at, pairs) : into with { Meets = MeetPosition.Join(into.Meets, by, at, pairs) };

    // SPEC 15.3.4: whether a node stands in the signature of a function or accessor around it, in an input's written Type or in a function's written
    // result, thus in no clause, default or body. The one test of it, for the names that a signature introduces and for the lengths that it states.
    private static bool InSignature(Koto node, Koto callable)
    {
        while (node.Parent is { } parent && !ReferenceEquals(parent, callable))
        {
            node = parent;
        }

        for (var i = 0; i < InputCount(callable); i++)
        {
            if (ReferenceEquals(node, InputType(callable, i)))
            {
                return true;
            }
        }

        return ReferenceEquals(node, ResultType(callable));
    }

    // SPEC 15.3.4: the named callable whose signature a written Type stands in, which owns the Origins that the Type declares; null outside every
    // signature, in an anonymous function's, in the header of a specialization or an override, which declares none (SPEC 8.13.2), and on a raw
    // layer, which takes none (SPEC 15.3.1). The one answer to which signature a declared name belongs to.
    private static Koto? DeclaringSignature(TypeSemanticsKoto written)
        => written.SemanticsKind != SemanticsKind.Raw && OriginOwner(written) is { } owner &&
            owner is PropertyAccessorKoto or FunctionKoto { IsAnonymous: false, InheritsContract: false } && InSignature(written, owner) ? owner : null;

    // SPEC 15.3.4: whether a written Type stands where no Origin is declared: outside a named callable's signature (DeclaringSignature), a conformance
    // clause (InConformanceClause) and a local's annotation, thus in a Constraint, an associated Type's right-hand side or formation Type, storage, a base
    // clause, a Property's Type, an alias, an expression, an anonymous function and the header of a specialization or an override (SPEC 8.13.2). Each Name
    // that it declares is its own Error.
    private static bool DeclaresNone(TypeSemanticsKoto written)
        => DeclaringSignature(written) is null && !InConformanceClause(written) && AnnotatedLocal(written) is null;

    // SPEC 15.3.1: whether a raw layer's list declares an Origin, which a raw layer does not take: one Error at the Type
    // (PrepareOriginDeclarations), and no Type is formed with it.
    private static bool Unread(TypeSemanticsKoto written) => written is { DeclaredOrigin: not null, SemanticsKind: SemanticsKind.Raw };

    // SPEC F.5: whether a node is a path's segment with Origin braces.
    private static bool IsBracedSegment(Koto node)
        => node is TypeSemanticsKoto { HasOrigin: true, Parent: MemberAccessKoto path } && ReferenceEquals(path.Left, node);

    // The regions a local's equalities fixed at its completion (SubstituteOriginEqualities, FixedRegion), numbered first: BindVariableCore
    // numbers the local's other regions after them.
    private static int FixedRegions(OriginDeclaration? local)
    {
        var count = 0;
        if (local is null)
        {
            return count;
        }

        foreach (var value in local.Forming.Replacements.Values)
        {
            count += IsLocalRegion(value) && ReferenceEquals(value.Binder, local.Owner) ? 1 : 0;
        }

        return count;
    }

    // SPEC 15.3.5: the variance of a Type's component within it, which ComposeVariance composes: a layer's target invariant where the
    // layer is (IsInvariantLayer), else covariant; a Function Type's inputs contravariant and its result covariant; a declared Type
    // argument by its slot's inferred variance; a Function Item Type's instantiation Type arguments invariant (SPEC 15.3.5, D-1507
    // New 1: never by expanding its signature; design-b3a :288, an Item's held parts likewise); an associated projection's base and
    // Contract reference invariant until per-instance variance (the owner's O-594 (a), PLAN G1466p-V); any other component covariant. A
    // comparison without a Binding sees only the concrete layers (IsInvariantLayer). The layer arm judges the layer in the reading
    // site's relation context (`use`, `comparison`, as IsInvariantLayer takes them; B's ruling (z14)): a narrower scope admits fewer
    // Semantics, so its answer is the site's own.
    private static OriginVariance ComponentVariance(BoundType type, int component, Binding? binding, Koto? use, in CallableInstance comparison) => type.Kind switch
    {
        BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication when IsInvariantLayer(type, binding, use, comparison) => OriginVariance.Invariant,
        BoundTypeKind.Function when type.Components.Count == 2 && component == 0 => OriginVariance.Contravariant,
        BoundTypeKind.Constructed when type.Symbol?.Schema is { } schema && component < schema.GenericSlots.Count => schema.GenericSlots[component].OriginVariance,
        BoundTypeKind.FunctionItem or BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection or BoundTypeKind.KeptPointer => OriginVariance.Invariant,
        _ => OriginVariance.Covariant,
    };

    // SPEC 15.3.5, Virtual slots (PLAN G3474): whether a Type's component is an argument whose Function Types keep their per-call Origins
    // whatever its variance (GenericSlot.KeepsQuantification).
    private static bool KeepsQuantification(BoundType type, int component)
        => type is { Kind: BoundTypeKind.Constructed, Symbol.Schema: { } schema } && component < schema.GenericSlots.Count && schema.GenericSlots[component].KeepsQuantification;

    // SPEC 15.6.1 (K's words, edit 1; PLAN G2498): where a part of a written Type stands, the one rule of both walks that read an applied
    // associated Type's domain there (StateDomains for a signature, ClauseObligationPart for a written Type): component `i` of `type` met at
    // `at` stands outside every nested signature (Outside), among the inputs of the innermost nested signature around it (NestedInput) or in
    // a nested result (NestedResult). A domain counts as one outside at the first two (CountsOutside); in a nested result it is proven where
    // it is written (SPEC 15.3.4).
    private static byte NestedPart(BoundType type, int i, byte at) => type.Kind != BoundTypeKind.Function ? at : i == 0 ? NestedInput : NestedResult;

    private static bool CountsOutside(BoundType type, byte at) => at != NestedResult && type.Kind == BoundTypeKind.AssociatedProjection;

    // SPEC 15.4.4: whether `name`, declared in a local's annotation, stands in an input of the innermost Function Type around it.
    private static bool NamedInInput(Koto name)
    {
        while (name.Parent is { } parent and not (FunctionTypeKoto or VariableKoto))
        {
            name = parent;
        }

        return name.Parent is FunctionTypeKoto signature && !ReferenceEquals(signature.ReturnType, name);
    }

    // SPEC 15.3.1, 23.1.2: whether a Type whose braces declare or reference Origins failed at them, in the parser or in the pass's gate
    // (PrepareOriginDeclarations): the names that it declares, and what its Origins apply to, rest on it. A failure of the Type itself is none of theirs.
    private bool RefusedOrigins(TypeSemanticsKoto annotation) => this.RecordedFailure(annotation) == BindingRequirement.InvalidOrigin || IsRecovery(annotation, out _);

    // SPEC 15.3.4, 23.1.2: the node whose record refuses a declared Name, or null where the Name is good: the Name, which repeats or hides another
    // (RecordReusedName) or stands where none is declared (DeclaresNone, IntroduceHeader), or its Type (RefusedOrigins).
    private Koto? RefusalOf(IdentifierNameKoto declared)
        => this.RecordedFailure(declared) != BindingRequirement.None ? declared : declared.Parent is TypeSemanticsKoto written && this.RefusedOrigins(written) ? written : null;

    // The annotation of the local that declares `name`, where it failed: it forms no Type, so the Name's Origin is not inferred. One that its local still binds
    // has no failure yet. Another declaration's Name has its Origin whatever its Type.
    private Koto? FailedAnnotation(IdentifierNameKoto name) => AnnotatedLocal(name)?.TypeKoto is { } annotation && this.HasFailureCauses(annotation) ? annotation : null;

    // SPEC 15.3.2, 23.1.2: the Origin that is not known of a declared Name, for its own place and each use, or none: one Unbound Origin that rests on the
    // record (UnboundCause), so that the Type forms with the slot and every other position is judged. The one place that says which failure opens a slot: the
    // Name's own refusal by a Language record, or its local's failed annotation, a limit included. Behind another limit no Type forms: it stands alone.
    private BoundOrigin? UnknownOrigin(IdentifierNameKoto? name) => name is not null && this.UnknownCause(name) is not null ? this.OriginAtom(name, OriginKind.Unbound, 0) : null;

    // The failed part that a declared Name's Origin is not known by, or none.
    private Koto? UnknownCause(IdentifierNameKoto name)
        => this.RecordedFailure(name) == BindingRequirement.None ? this.FailedAnnotation(name) : this.LanguageRecord(name) is not null ? name : null;

    // The part that an Origin which is not known rests on (RestingPart), as UnknownOrigin opens it; none for one that another limit leaves open.
    private Koto? UnknownPart(BoundOrigin origin) => this.RestingPart(origin) is { } part && (AnnotatedLocal(part) is not null || this.LanguageRecord(part) is not null) ? part : null;

    // The record of a Language failure that `node` holds or rests on (ReportedRecord), never a limit's.
    private Koto? LanguageRecord(Koto node)
        => this.RestHolding(node, static (binding, part) => IsRecovery(part, out _) || (binding.RecordedFailure(part) != BindingRequirement.None && !binding.LimitRecord(part)));

    // SPEC 15.3.1, 15.3.4: whether a declared Name that references know stands against a later declaration of the same name (HiddenBy): a refused one
    // too, since its place may hold a declaration, but not one refused as Invalid (a raw layer's, or where none is declared), which declares nothing.
    private bool Hides(IdentifierNameKoto declared)
        => this.RefusalOf(declared) is not { } refusal || this.RecordedFailure(refusal) != BindingRequirement.InvalidOrigin;

    // Whether a written Name declares its Origin: the list of its signature holds it, or its declaration's names do. A refused or repeated one
    // declares none; only a Name that one of them holds is asked for its refusal (RefusalOf), never a Type's.
    private bool Declares(Koto name)
        => name is IdentifierNameKoto declared && (name.Parent is FunctionTypeKoto signature ? signature : OriginOwner(name)) is { } owner &&
            ((this.discoveredOrigins.TryGetValue(owner, out var names) && ((OriginNameList)names).DeclaredBy(declared)) ||
            ReferenceEquals(this.originDeclarations.GetValueOrDefault(owner)?.DeclaredAt(declared.IdentifierName), declared)) &&
            this.RefusalOf(declared) is null;

    // SPEC 15.3.5: the variance of a Type's Origin part `index` (PartsOf's numbering), the one reading every relation, fit and walk takes:
    // a held Origin slot's by HeldSlotVariance (R7-P7b-2); a Closure Type's argument by its occurrences in its definition's signature
    // (ClosureArgumentOccurrence, DECISIONS R4-M159); a declared Type's by its schema's inferred variance; an argument without one is
    // invariant.
    private OriginVariance OriginArgumentVariance(BoundType type, int index)
        => this.OriginArgumentOccurrence(type, index).Every.At;

    // OriginArgumentVariance as a RegionPosition, with the pair layers whose outer slot the occurrences through the argument are (Pairs):
    // a Closure Type's and a held slot's from the position that its definition publishes (SlotOf)
    // (HeldOccurrence); a declared Type's from its slot's occurrences in its storage, the declaration's fixed point
    // (OriginParameter.Occurrence, never by expanding the instance: SPEC 15.3.5), each at a pair slot of the declaration's binder read as
    // the instance's argument selects it (SelectedOccurrences; a slot at a pair parameter's outer slot is a use only in the cases its
    // arguments select, SPEC 15.3.5, 8.1.2). DECISIONS R7-M265 (PLAN G1801 (12)). A slot whose Variance is still Unused (no position
    // reached yet: phases 0 and 1 of the slot fixed point, before phase 2 closes it as Invariant) has no Occurrence. It is read as
    // invariant and as existing in every case, as HeldOccurrence's unnamed slot, so the walk keeps it (Join's Add drops an Unused group
    // with no pair layer) and HeldSlotOccurrence stays final while variances are pending; phase 2 closes it so, its Occurrence in every
    // case (DECISIONS R7-M280; PLAN G1801 (12)).
    private RegionPosition OriginArgumentOccurrence(BoundType type, int index)
        => index >= type.OriginArguments.Count ? this.HeldOccurrence(type, index - type.OriginArguments.Count)
            : type.Kind == BoundTypeKind.Closure ? this.ClosureArgumentOccurrence(type, index)
            : type.Symbol?.Schema?.Origins[index] is { Variance: not OriginVariance.Unused } slot
                ? new RegionPosition(slot.Variance, this.SelectedOccurrences(slot, type), Types: VarianceSet.Of(slot.Variance))
            : new RegionPosition(OriginVariance.Invariant, new(true, null), Types: VarianceSet.Of(OriginVariance.Invariant));

    // HeldSlotOccurrence's position (SlotOf's groups joined, Every) and the declaring Type's schema; Unused with none where no Closure
    // signature names the slot. HeldSlotOccurrence's readers (HeldSlotVariance, so PartVariance and its walks, and TypeOrigins' held loops)
    // read its At alone, with no layer mapped. OriginArgumentVariance's held arm reads HeldOccurrence, which maps them (SelectedOccurrences'
    // Cost).
    private (RegionPosition Position, DeclarationSchema? Schema) HeldSlotPosition(BoundType type, int slot)
        => ClosureDef.Of(type) is { Signature: not null, EnvironmentType: { } definition } closure &&
            this.types.EnclosingDeclaration(type.Symbol!) is { } declaration && TyCtxt.HasInstance(declaration)
            ? (this.SlotOf(closure, definition.OriginArguments.Count + slot).Every, declaration.Schema)
            : (new(OriginVariance.Unused, default), null);

    // A held slot's position (OriginArgumentOccurrence): HeldSlotPosition's, its pair layers of the declaring Type's binders read as the
    // held instance's arguments select them (SelectedLayers; SPEC 15.3.5: a conditional slot is a use only in the cases its arguments
    // select), so an occurrence through a held slot names its weakest cases (DECISIONS R7-M265; PLAN G1801 (12)); a slot no signature
    // names is invariant (15:393) and, being no pair layer's slot, exists in every case (review C3). A named slot's schema is its
    // declaring Type's, which SelfType has read, and its instance is PartsOf's held row's.
    private RegionPosition HeldOccurrence(BoundType type, int slot)
        => this.HeldSlotPosition(type, slot) is ({ At: not OriginVariance.Unused } held, var schema)
            ? held with { Pairs = this.SelectedLayers(schema!, held.Pairs, this.types.HeldInstance(type)!) }
            : new(OriginVariance.Invariant, new(true, null), Types: VarianceSet.Of(OriginVariance.Invariant));

    // A declared slot's occurrences (OriginParameter.Occurrence) in `instance`: its unconditional part, and each pair binder's as the
    // instance's argument selects it (Selected). A slot without Occurrence binders returns at once.
    // Cost: per read, ListingSchema and, per Occurrence binder, Selecting (O(GenericSlots)) and TakesBorrow or one PairLayer. For
    // HeldOccurrence, one PairLayer per layer of the held walk (SelectedLayers). Paid by every reader of OriginArgumentOccurrence,
    // including the variance readers that read only Every.At: OriginArgumentVariance's (Relate, TypeRelations.Walk; PlaceCandidate,
    // TypeRelations.Origins; OriginInference; OpenOrigins; Retention.Atoms; LocalRegions.Types) and OccurrenceOf's (OccurrenceVariance:
    // LocalOrigins, LocalRegions, OpenOrigins, OriginDeclarations; HeldSlotOccurrence). That walk also makes a PairLayer per pair binder
    // per group, where the First/Second struct made none. RP8 measures time and allocations.
    private PairOccurrences SelectedOccurrences(OriginParameter slot, BoundType instance)
    {
        if (slot.Occurrence.Binders.IsEmpty)
        {
            return new(slot.Occurrence.Unconditional, null);
        }

        var schema = ListingSchema(slot, instance);
        var pairs = new PairOccurrences(slot.Occurrence.Unconditional, null);
        for (var ordinal = slot.Occurrence.Binders.Next(0); ordinal >= 0; ordinal = slot.Occurrence.Binders.Next(ordinal + 1))
        {
            pairs = this.Selected(pairs, schema, ordinal, instance);
        }

        return pairs;
    }

    // `pairs`' layers read in `instance`: a layer of a pair binder of `schema` as the instance's argument selects it (Selected), any other
    // (an enclosing declaration's binder) as it is.
    private PairOccurrences SelectedLayers(DeclarationSchema schema, PairOccurrences pairs, BoundType instance)
    {
        var selected = pairs with { Layers = null };
        for (var at = pairs.Layers; at is not null; at = at.Next)
        {
            selected = TryPairLayer(at.Layer, out var whole, out _) && PairOrdinal(schema, whole) is >= 0 and var ordinal
                ? this.Selected(selected, schema, ordinal, instance) : selected.With(at.Layer);
        }

        return selected;
    }

    // `pairs` with an occurrence at the outer slot of `schema`'s pair binder `ordinal` in `instance` (SPEC 15.3.5, 8.15.2): at the slot of
    // the argument's binder where the argument is a pair layer, in every case where it takes a borrow in some case (TakesBorrow), and
    // nowhere where it takes none.
    private PairOccurrences Selected(PairOccurrences pairs, DeclarationSchema schema, int ordinal, BoundType instance)
    {
        var argument = Selecting(schema, ordinal, instance);
        return TryPairLayer(argument, out _, out _) ? pairs.With(argument)
            : this.TakesBorrow(argument) ? pairs with { Unconditional = true } : pairs;
    }

    // The rows of the omitted Origins named in the Types read since the latest RowsOf (AddRows), kept until the next: its caller's scratch.
    private readonly Dictionary<BoundOrigin, RegionRow> originRows = new(ReferenceEqualityComparer.Instance);

    // The Type of the latest RowsOf: a reader that keeps its rows over other work asserts that they are still its own.
    private BoundType? originRowsType;

    // The parts the walks of a Type's Origin positions (OccurrenceOf, AddRows) visited in the latest pass: a root or a part FirstVisit admits.
    private int occurrenceVisits;

    /// <summary>Gets the parts the walks of a Type's Origin positions (OccurrenceOf, AddRows) visited in the latest pass, a root or a part
    /// FirstVisit admits, which the scaling checks read.</summary>
    internal int OccurrenceWork => this.occurrenceVisits;

    // SPEC 15.3.5: the variance of a target's occurrences in `type` (a meet operand included), each position's variance composed from the
    // Type's own as RelationWalk composes it (ComponentVariance, OriginArgumentVariance); equal occurrences keep their variance, different
    // ones are invariant, and none is Unused (JoinVariance). The targets: `atom`, an Origin (named in any operand), and `parameter`, a Type
    // part (by reference: Types are interned), joined at that part's position; a null target matches nothing (R7-P7b-2: a held Origin slot's
    // atom or a held Type slot's parameter, HeldSlotVariance). The walk continues on any part that carries an Origin or a Type parameter
    // (CarriesOriginOrSlot). One query of `visitedParts` meets each distinct part once per polarity (a state bit per polarity): the join is
    // idempotent, so a part met again at a polarity adds nothing (DECISIONS BU-63). Read by SlotOf, a definition's slots;
    // a local region's row is RowOf's.
    private OriginVariance OccurrenceVariance(BoundType type, BoundOrigin? atom, BoundType? parameter)
        => this.OccurrenceOf(type, atom, parameter).Every.At;

    // SPEC 15.3.5, 15.6.5, 8.15.2 (DECISIONS R7-M249, R7-M254): the walk of OccurrenceVariance and LocalRegions' PositionOf: a target's
    // position in `type` (RegionPosition), its occurrences grouped by the Origin that names the target there (Join: the whole group where
    // that Origin is the target, a meet's group where a meet names it as an operand, at the slot or as an argument, a Closure's signature's
    // included), each group's variance (At) and the pair layers whose outer slot its occurrences are (Pairs: layers, not bits), a pair
    // layer's outer slot existing only in its binder's cases (SPEC 8.1.1, 15.3.6), and occurrences reached through a declared Type's
    // argument or a held slot Unread (OriginArgumentOccurrence); and, where a meet names the target, each place of a part's Origin with its
    // own groups (Positions, R7-M259). A reader that needs only the variance reads Every.At.
    private RegionPosition OccurrenceOf(BoundType type, BoundOrigin? atom, BoundType? parameter)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            var position = new RegionPosition(OriginVariance.Unused, default);
            Occurrences(type, atom, parameter, OriginVariance.Covariant, ref position, this, query);
            return position;
        }
        finally
        {
            this.visitedParts.End(query);
        }

        static void Occurrences(
            BoundType type, BoundOrigin? atom, BoundType? parameter, OriginVariance polarity, ref RegionPosition position, Binding owner, uint query)
        {
            owner.occurrenceVisits++;
            if (!type.CarriesOriginOrSlot)
            {
                return;
            }

            var parts = owner.PartsOf(type);
            if (Names(type.Origin, atom))
            {
                position = Join(position, type, null, type.Origin!, atom!, polarity, new(OriginVariance.Covariant, PairOccurrences.Of(type), Types: VarianceSet.Of(OriginVariance.Covariant)));
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                if (Names(parts.Origins[i], atom))
                {
                    position = Join(position, type, i, parts.Origins[i], atom!, polarity, owner.OriginArgumentOccurrence(type, i));
                }
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                var part = parts.Types[i];
                var at = ComposeVariance(polarity, owner.PartVariance(type, i, owner, null, default));
                position = ReferenceEquals(part, parameter) ? position with { At = JoinVariance(position.At, at), Types = position.Types.With(VarianceSet.Of(at)) } : position;
                if (part.CarriesOriginOrSlot && owner.FirstVisit(part, query, (byte)(1 << (int)at)))
                {
                    Occurrences(part, atom, parameter, at, ref position, owner, query);
                }
            }
        }

        static bool Names(BoundOrigin? origin, BoundOrigin? atom)
        {
            if (origin is null)
            {
                return false;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (Names(origin.Operands[i], atom))
                {
                    return true;
                }
            }

            return ReferenceEquals(origin, atom);
        }

        // The walk's one row (PLAN G1801 (14)): `occurrences`, met at `polarity` through `named`, the Origin at `part`'s place `argument`
        // (its Origin argument in PartsOf's numbering, null for its own Origin) that names `target` (OriginArgumentOccurrence's walk
        // through an argument), grouped by the Origin that names the target: their own group under `named` (the whole group where `named`
        // is the target, else that meet's), each of their meets' under that meet. A group with no occurrence (Unused with no pair layer: a
        // signature that names the argument only inside meets) adds none; an Unread argument's variance joins as it reads. These groups
        // are joined into the target's, and where a meet names the target there they are also that place's own (OriginPosition, R7-M259:
        // SPEC 15.8.2 publishes each Origin of the result per position).
        static RegionPosition Join(RegionPosition position, BoundType part, int? argument, BoundOrigin named, BoundOrigin target, OriginVariance polarity, RegionPosition occurrences)
        {
            var own = Add(new(OriginVariance.Unused, default), named, occurrences.At, occurrences.Pairs);
            for (var meet = occurrences.Meets; meet is not null; meet = meet.Next)
            {
                own = Add(own, meet.Meet, meet.Position.At, meet.Position.Pairs);
            }

            position = position.Join(own) with { Types = position.Types.With(occurrences.Types.Composed(polarity)) };
            return own.Meets is null ? position : position with { Positions = OriginPosition.Join(position.Positions, part, argument, own) };

            RegionPosition Add(RegionPosition into, BoundOrigin by, OriginVariance at, PairOccurrences pairs)
                => at == OriginVariance.Unused && pairs == default ? into : Grouped(into, by, target, ComposeVariance(polarity, at), pairs);
        }
    }

    // SPEC 15.3.5, 15.6.5, 8.15.2 (DECISIONS R7-M249, R7-M251, R7-M265): the weakest cases of a region's occurrences in a published Type
    // (its position's Pairs), tested in `scope`, the Closure's body (InBody): None for one that exists in every case (no pair layer's
    // outer slot, or one whose binder admits only borrows: Zero), its binder for a pair layer's slot (SPEC 8.1.1, 15.3.6; Binders), none
    // for a slot that never exists. Each occurrence's requirement starts at its own weakest case, so the cases are read one by one, never
    // merged; every one is returned (no Binders and no Zero: no occurrence exists in any case). Each layer's weakest case is None or one
    // binder (SlotCondition: one layer, one binder), so Binders and Zero name them all (PositionCases.With, the one fold). Read by
    // LocalRegions' PositionValue and a Closure result's groups; PlaceRow, at one position, folds its one layer without a list.
    private PositionCases WeakestCases(PairOccurrences pairs, in SlotScope scope)
    {
        var cases = new PositionCases(BorrowPattern.None, pairs.Unconditional);
        for (var at = pairs.Layers; at is not null; at = at.Next)
        {
            cases = cases.With(scope.ConditionOf(this, at.Layer));
        }

        return cases;
    }

    // The row of `atom`, an omitted Origin, in `type`, its declaration's Type (AddRows); a reader of several Origins of one Type reads RowsOf once.
    private RegionRow RowOf(BoundType type, BoundOrigin atom) => this.RowsOf(type, SlotScope.In(this.formingBody)).GetValueOrDefault(atom);

    // The rows of the Origins that `type` names alone (AddRows), valid until the next call; an Origin it does not name has none (default).
    private Dictionary<BoundOrigin, RegionRow> RowsOf(BoundType type, in SlotScope scope)
    {
        this.originRows.Clear();
        this.originRowsType = type;
        this.AddRows(type, scope);
        return this.originRows;
    }

    // SPEC 15.3.6, 8.1.2, 15.3.5, 8.15.2 (RS-F5a; DECISIONS R7-M339): joins into originRows the row of each Origin that `type`, a declaration's
    // Type or one of a call's instantiated signature, names, itself or as a meet's operand: its positions of each polarity with the cases that
    // have them, numbered in `scope`: the body the declaration's region is formed in, as SlotCases numbers them, or the call's use. A reader
    // takes the Origins it asks about. A pair layer that is a borrow in no admitted case is no position, and an Origin argument is one in every
    // case, its slot's one variance (OccurrenceOf's Pairs reads it as a use, where the arguments select it). One walk for all of them, each
    // distinct part once per polarity as OccurrenceOf's, so n Origins of one Type walk it once.
    private void AddRows(BoundType type, in SlotScope scope)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.AddRows(type, OriginVariance.Covariant, scope, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void AddRows(BoundType type, OriginVariance polarity, in SlotScope scope, uint query)
    {
        this.occurrenceVisits++;
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

        var parts = this.PartsOf(type);
        for (var i = -1; i < parts.Origins.Count; i++)
        {
            if ((i < 0 ? type.Origin : parts.Origins[i]) is not { } named)
            {
                continue;
            }

            var row = this.PlaceRow(type, i, polarity, scope);
            for (var k = 0; k < (named.Kind == OriginKind.Intersection ? named.Operands.Count : 1); k++)
            {
                var atom = named.Kind == OriginKind.Intersection ? named.Operands[k] : named;
                this.originRows[atom] = this.originRows.GetValueOrDefault(atom).Join(row);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            var at = ComposeVariance(polarity, this.PartVariance(type, i, this, null, default));
            if (parts.Types[i].CarriesOriginOrSlot && this.FirstVisit(parts.Types[i], query, (byte)(1 << (int)at)))
            {
                this.AddRows(parts.Types[i], at, scope, query);
            }
        }
    }

    // The row of one place of a Type met at `polarity`: `type`'s own Origin (`argument` below 0) or its Origin argument in PartsOf's numbering.
    private RegionRow PlaceRow(BoundType type, int argument, OriginVariance polarity, in SlotScope scope)
    {
        var inner = argument < 0 ? OriginVariance.Covariant : this.OriginArgumentOccurrence(type, argument).Every.At;
        var at = inner == OriginVariance.Unused ? inner : ComposeVariance(polarity, inner);
        var cases = new PositionCases(BorrowPattern.None, argument >= 0 || !TryPairLayer(type, out _, out _));
        cases = cases.Zero ? cases : cases.With(scope.ConditionOf(this, type)); // A pair layer's own outer slot, as WeakestCases reads one of a group's.
        return new(at is OriginVariance.Covariant or OriginVariance.Invariant ? cases : default, at is OriginVariance.Contravariant or OriginVariance.Invariant ? cases : default);
    }

    // A pair occurrence's weakest case (WeakestCases): its layer's outer slot exists in its binder's borrow cases (PairSlotCondition,
    // RequiredCondition: None for a binder that admits only borrows), tested in `body` (InBody); null for a slot that never exists.
    private BorrowPattern? SlotCondition(BoundType layer, ExecutableBody body)
    {
        var root = this.BodyRoot(body)!;
        var use = new UseScope(root);
        return this.PairSlotCondition(layer, ref use, default) is { } condition ? this.InBody(RequiredCondition(condition), root, body) : null;
    }

    private OriginDeclaration OriginDeclarationFor(Koto owner)
    {
        if (!this.originDeclarations.TryGetValue(owner, out var declaration))
        {
            this.originDeclarations.Add(owner, declaration = new(owner));
            this.originStateVersion++;
        }

        return declaration;
    }

    private void PrepareOriginDeclarations()
    {
        this.staticPremises.Clear(); // The premises' published fact (PremisesProveStatic) goes with the declarations it reads.
        foreach (var declaration in this.originDeclarations.Values.In(this.pass))
        {
            declaration!.Reset();
        }

        foreach (var declaration in this.initializerOrigins.Values.In(this.pass))
        {
            declaration!.Reset();
        }

        foreach (var names in this.discoveredOrigins.Values.In(this.pass))
        {
            names!.Clear();
            ((OriginNameList)names).Places.Clear();
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (OriginClauses.Get(node).Count != 0)
            {
                this.OriginDeclarationFor(node);
            }

            if (HeaderOf(node) is { } header)
            {
                this.IntroduceHeader(header, node);
            }

            if (node is not TypeSemanticsKoto { OriginEntries: { } entries } annotation)
            {
                continue;
            }

            // SPEC 15.3.1: the one gate of the lists that Binding does not read (Unread): one record at the Type, before any reader of the pass. A
            // malformed list has its syntax Error.
            var declarer = OriginOwner(node);
            var refused = IsRecovery(annotation, out _);
            if (!refused && Unread(annotation))
            {
                refused = true;
                this.Record(annotation, BindingRequirement.InvalidOrigin, []);
            }

            foreach (var entry in entries.Items)
            {
                if (entry is not { Kind: OriginEntryKind.Declaration, Value: IdentifierNameKoto name } || declarer is null)
                {
                    continue;
                }

                if (refused)
                {
                    this.MakeKnown(name, declarer);
                }
                else if (DeclaresNone(annotation))
                {
                    this.Record(name, BindingRequirement.InvalidOrigin, []);
                    this.MakeKnown(name, declarer);
                }
                else if (DeclaringSignature(annotation) is not null)
                {
                    this.Introduce(name, declarer);
                }
                else
                {
                    this.Declare(name, declarer);
                }
            }
        }
    }

    // The names that a signature introduces, in order, kept with it across passes.
    private OriginNameList IntroducedNames(Koto signature)
    {
        if (!this.discoveredOrigins.TryGetValue(signature, out var names))
        {
            this.discoveredOrigins.Add(signature, names = new OriginNameList());
        }

        return (OriginNameList)names;
    }

    // SPEC 15.3.4: the signature declares the Origin that `name` names (`origin a`), once: a second declaration is its own Error, and references bind
    // to the first in the text, which the pass visits first.
    private void Introduce(IdentifierNameKoto name, Koto signature)
    {
        var names = this.IntroducedNames(signature);
        if (names.IndexOf(name.IdentifierName) is var at && at < 0)
        {
            names.Add(name.IdentifierName, name.Span, name);
        }
        else
        {
            this.RecordReusedName(name, ((IdentifierNameKoto)names.Places[at].Name!, null, 1));
        }
    }

    // SPEC 15.3.4: a conformance clause of `owner`, or the annotation of the local `owner`, declares the Origin that `name` names, once in the declaration.
    // DeclaredOrigin gives it.
    private void Declare(IdentifierNameKoto name, Koto owner)
    {
        if (!this.MakeKnown(name, owner))
        {
            this.RecordReusedName(name, (this.OriginDeclarationFor(owner).DeclaredAt(name.IdentifierName)!, null, 1));
        }
    }

    // SPEC 8.6.1, 15.3.4, 15.4.4: the Origin of a good Name that a conformance clause or a local's annotation declares, for its own place and every use, asked once
    // its declaration forms or has formed (FormDeclarationOf, a local's by its Type's demand): a pending one while its clauses may fix it, which the
    // completion rewrites, then what they fixed, else what OmittedOrigin gives at the Name's place: fixed in a conformance clause, inferred in a local, whose
    // other omitted Origins it joins. It belongs to the declaration, whatever body names it.
    private BoundOrigin? DeclaredOrigin(IdentifierNameKoto name, BindingScope scope)
    {
        if (HirTables.Meaning(name) is BoundOrigin known)
        {
            return known;
        }

        var context = this.DeclaredContext(name);
        var frame = this.EnterBody(default);
        try
        {
            var origin = this.OmittedOrigin(name, scope, context, exclusive: false, 0);
            if (origin is not null)
            {
                HirTables.WriteMeaning(name, origin);
            }

            return origin;
        }
        finally
        {
            this.formingBody = frame;
        }
    }

    // SPEC 15.3.4, 15.4.2, 15.4.4: the declaration row of a declared Name's place: that of the outermost Function Type around it, since the Origin is the
    // enclosing declaration's, fixed for every call.
    private TypeBindingContext DeclaredContext(IdentifierNameKoto name)
    {
        Koto place = name;
        for (Koto current = name; !IsOriginOwner(current); current = current.Parent!)
        {
            place = current is FunctionTypeKoto ? current : place;
        }

        return this.DeclarationContext(place);
    }

    // SPEC 15.3.4: the declaration whose conformance clause declares a name forms before the name is read, since its clauses fix the name in any order;
    // nothing where it forms now or has formed. It is never the use's prerequisite (SPEC 23.1.2), so the use's site is suspended.
    private void FormDeclarationOf(Koto owner, BindingScope scope)
    {
        var outer = this.SuspendSite();
        try
        {
            this.FormOriginDeclaration(owner, scope);
        }
        finally
        {
            this.EndSite(outer);
        }

        if (this.originDeclarations.GetValueOrDefault(owner) is not { Forming.State: not 0 })
        {
            throw new InvalidOperationException($"The declaration of an Origin that a conformance clause of {owner.Akind} declares did not form before the name's use (InternalInvariant; SPEC 15.3.4).");
        }
    }

    private void FormOriginDeclaration(Koto owner, BindingScope scope)
    {
        var frame = this.EnterBody(default);
        try
        {
            this.CompleteOriginDeclaration(this.BeginOriginDeclaration(owner, scope));
        }
        finally
        {
            this.formingBody = frame;
        }
    }

    // SPEC 15.3.1, 15.3.4, 23.1.2: makes a declared name known where the names of `owner` are looked up: at its declaration, a local's in its block too,
    // for what follows it; a refused one as well, so a reference to it rests on its record (RefusalOf). Whether the declaration knows this one now.
    private bool MakeKnown(IdentifierNameKoto name, Koto owner)
    {
        if (owner is VariableKoto and not PropertyKoto && HirTables.Symbol(owner) is { } local)
        {
            this.MakeKnown(name, local.Scope.DeclaredOrigins ??= new(StringComparer.Ordinal));
        }

        return this.MakeKnown(name, this.OriginDeclarationFor(owner).Forming.Declared);
    }

    // Whether `name` is the one that references know now: of equal names the first, but one that hides before one that does not (Hides).
    private bool MakeKnown(IdentifierNameKoto name, Dictionary<string, IdentifierNameKoto> known)
    {
        if (!known.TryAdd(name.IdentifierName, name))
        {
            if (this.Hides(known[name.IdentifierName]) || !this.Hides(name))
            {
                return false;
            }

            known[name.IdentifierName] = name;
        }

        return true;
    }

    // The names that the signature of `owner` introduces (PrepareOriginDeclarations' list), without those that enclosing scopes bind, as its schema
    // takes them; `written`, a header's own, where it has none.
    private IReadOnlyList<string> DiscoverOriginNames(Koto owner, IReadOnlyList<string> written, BindingScope scope)
    {
        if (!this.discoveredOrigins.TryGetValue(owner, out var names))
        {
            return written;
        }

        // SPEC 15.3.4: a declared name that is bound already (HiddenBy) is an Error and declares nothing.
        var places = ((OriginNameList)names).Places;
        for (var i = names.Count - 1; i >= 0; i--)
        {
            if (this.HiddenBy(names[i], owner, scope) is { } hidden)
            {
                var declared = (IdentifierNameKoto)places[i].Name!;
                this.RecordReusedName(declared, hidden);
                if (owner is not FunctionTypeKoto)
                {
                    this.MakeKnown(declared, owner); // A Function Type is no scope: a use in it finds the Name in its header (OriginTargetOf).
                }

                names.RemoveAt(i);
                places.RemoveAt(i);
            }
        }

        if (owner is FunctionKoto { IsAnonymous: false } function)
        {
            function.SetOrigins(names);
        }
        else if (owner is PropertyAccessorKoto accessor)
        {
            accessor.Origins = names;
        }

        return names;
    }

    // SPEC 15.3.4: the binding that an Origin declared under `name` at `owner` would hide, the first from `scope` outward, as its record names it
    // (RecordReusedName), or null. An Origin of a scope's declaration: where it is a slot of its schema, that declaration and the slot's span (role
    // 2), else the declaration (an associated Type's parameter; a specialization's or an override's inherited names, which enter their scope after a
    // signature's names were asked for, RefuseInheritedNames; before that a name there that is no slot is a mark, UnboundOrigin, and binds nothing);
    // a parameter, its function and its Name's span, but a receiver `self`, a setter's `value` and a stored accessor's `storage` at their own
    // callable alone (SPEC 7.3.1, 9.3); a local, or a name that its annotation declares, whose declaration ends before the owner, since a local's
    // initializer sees neither (SPEC 9.3), and the local that declares the name itself (SPEC 15.3.4); a name that an enclosing declaration declares outside its signature (both by Hides). `owner`'s own
    // declared names are its caller's question. Bound is not visible: a later parameter of a function whose default holds the owner is bound here
    // though no lookup may select it (SPEC 7.2.3, ParameterVisible), the reading the owner's D-1236 (A) requires: its name introduces nothing and
    // selects nothing, so it fails where it is written. A captured variable is met where it is declared: an environment forms after every signature.
    private (Koto At, SourceSpan? Part, int Role)? HiddenBy(string name, Koto owner, BindingScope scope)
    {
        // The Function Types around a Function Type's header, its own inputs' Names first (SPEC 15.3.4).
        for (var node = owner; !IsOriginOwner(node); node = node.Parent!)
        {
            if (node is FunctionTypeKoto around)
            {
                if (!ReferenceEquals(around, owner) && HeaderOf(around) is { } header && HeaderName(header, name) is { } outer)
                {
                    return (outer, null, 1);
                }

                if (InputNamed(around, name) is >= 0 and var input)
                {
                    return (InputType(around, input)!, around.InputNames![input].Span, 1);
                }
            }
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Origins?.TryGetValue(name, out var origin) == true)
            {
                var slots = HirTables.Symbol(current.Owner)?.Schema?.Origins ?? [];
                for (var i = 0; i < slots.Count; i++)
                {
                    if (ReferenceEquals(slots[i].Origin, origin))
                    {
                        return (current.Owner, slots[i].Span, 2);
                    }
                }

                if (!this.AwaitsNames(current))
                {
                    return (current.Owner, null, 1);
                }
            }

            if (current.Values.TryGetValue(name, out var value) && value.Kind switch
                {
                    BindingSymbolKind.Parameter => ReferenceEquals(current, scope) || !IsContextualBinding(value),
                    BindingSymbolKind.Storage => ReferenceEquals(current, scope),
                    BindingSymbolKind.Local => value.Declaration.Span.End <= owner.Span.Start || ReferenceEquals(value.Declaration, owner),
                    _ => false,
                })
            {
                return value is { Kind: BindingSymbolKind.Parameter, Declaration: FunctionKoto function, Slot: var slot } && (uint)slot < (uint)function.Parameters.Count
                    ? (function, function.Parameters[slot].InternalNameSpan, 1) : (value.Declaration, null, 1);
            }

            if (!ReferenceEquals(current.Owner, owner) && this.originDeclarations.GetValueOrDefault(current.Owner)?.DeclaredAt(name) is { } declared && this.Hides(declared))
            {
                return (declared, null, 1);
            }

            if (current.DeclaredOrigins?.TryGetValue(name, out var local) == true && OriginOwner(local)!.Span.End <= owner.Span.Start && this.Hides(local))
            {
                return (local, null, 1);
            }
        }

        return null;
    }

    private OriginDeclaration? BeginOriginDeclaration(Koto owner, BindingScope scope)
    {
        if (!this.originDeclarations.TryGetValue(owner, out var declaration) || declaration.Forming.State != 0)
        {
            return null;
        }

        (declaration.Forming.Scope, declaration.Forming.State) = (scope, 1);
        this.originStateVersion++;
        foreach (var (text, name) in declaration.Forming.Declared)
        {
            if (this.RefusalOf(name) is null && this.HiddenBy(text, owner, scope) is { } hidden)
            {
                this.RecordReusedName(name, hidden);
            }
        }

        return declaration;
    }

    // SPEC 15.3.4, 23.1.2 (R7-E5 b2-set; PLAN G1375, DECISIONS BU-298): a declared Origin that repeats or hides a name is one DuplicateBinding_Kd at
    // its Name, naming the binding its check hit: a Related fact at that binding's node, role 2 for an Origin slot, else role 1 for any other
    // declaration of the name (the signature's first, HiddenBy's), with a Span fact where the binding is a part of that node (a slot, a
    // parameter's name). ReportReusedOrigin renders these facts alone.
    private void RecordReusedName(IdentifierNameKoto declared, (Koto At, SourceSpan? Part, int Role) hidden)
    {
        ProblemFact named = new(ProblemFactKind.Related, this.FactSite(hidden.At), hidden.Role);
        this.Record(declared, BindingRequirement.Duplicate, hidden.Part is { } span ? [named, LocatedFact(hidden.At, span)] : [named]);
    }

    // SPEC 15.3.1, 23.1.2: a name that resolves to a refused declared Name names neither that Origin nor an outer one, so the Origin it would
    // denote, as in a clause attached to the same declaration or `{a}` beside it, rests on the record that `refusal` holds (RefusalOf) and
    // reports nothing of its own; it never resolves to an outer name.
    private void RestOnRefusedOrigins(Koto use, Koto refusal)
    {
        if (this.RecordedFailure(use) == BindingRequirement.None)
        {
            this.RecordPending(use, BindingRequirement.MissingName, this.FailedInput(refusal) is { } input ? [input] : []);
        }
    }

    private BoundOrigin? PendingOrigin(Koto use, BindingScope scope, TypeBindingContext context, bool exclusive, int slot, BindingSymbol? borrowCondition)
    {
        var owner = OriginOwner(use);
        if (owner is null || !this.originDeclarations.TryGetValue(owner, out var declaration) || declaration.Forming.State != 1 ||
            (context.Position == TypePosition.Parameter && ((slot < 0 && context.Direct) || context.Owner is FunctionTypeKoto)))
        {
            return null; // An input's own Origin, or one of a Function Type's inputs, which no clause can name (SPEC 15.3.4).
        }

        for (var i = 0; i < declaration.Forming.Pending.Count; i++)
        {
            if (ReferenceEquals(declaration.Forming.Pending[i].Use, use) && declaration.Forming.Pending[i].Slot == slot)
            {
                return this.ResolveOrigin(declaration.Forming.Pending[i].Origin, declaration);
            }
        }

        var origin = this.OriginAtom(use, OriginKind.Unbound, slot);
        declaration.Forming.Pending.Add(new(use, scope, context, exclusive, slot, origin, borrowCondition));
        return origin;
    }

    private BoundOrigin ResolveOrigin(BoundOrigin origin, OriginDeclaration declaration, int depth = 0)
    {
        if (depth > declaration.Substitutions)
        {
            return origin;
        }

        if (declaration.Substitution(origin) is { } replacement)
        {
            return this.ResolveOrigin(replacement, declaration, depth + 1);
        }

        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new ResolvedImage(this, declaration, depth);
            return this.MeetImage(origin, ref image, out _);
        }

        return origin.Projection is { } projection ? this.ProjectionAtom(this.RewriteOrigins(projection, declaration)) : origin; // SPEC 8.2.3: one projection.
    }

    private readonly struct ResolvedImage(Binding binding, OriginDeclaration declaration, int depth) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.ResolveOrigin(atom, declaration, depth);
    }

    // SPEC 15.3.3, 15.4.1: a declaration's completion binds its clauses, a failed one resting the slots it names
    // (Binding.OriginDeclarations.Failures.cs); its equalities substitute, its pending slots complete, and its Types and Origins are
    // rewritten to the completed Origins.
    private void CompleteOriginDeclaration(OriginDeclaration? declaration)
    {
        if (declaration is null || declaration.Forming.State != 1)
        {
            return;
        }

        var rests = declaration.PendingCause is not null; // A failed clause rests its slots too, below.
        var clauses = OriginClauses.Get(declaration.Owner);
        for (var i = 0; i < clauses.Count; i++)
        {
            var clause = clauses[i];
            var a = this.BindOrigin(clause.Left, declaration.Forming.Scope!);
            var b = this.BindOrigin(clause.Right, declaration.Forming.Scope!);
            if (a is null || b is null)
            {
                this.FailOriginClause(declaration, clause, a, b);
            }
            else
            {
                declaration.Forming.Relations.Add(new(a, b, Equality: false, clause));
                HirTables.WriteState(clause, BindingState.Resolved);
            }
        }

        if (rests)
        {
            // SPEC 23.1.2: the declaration's Type failed, so nothing gives what it leaves open: each pending Origin rests on that Type, the clauses judged.
            declaration.Forming.State = 3;
            this.originStateVersion++;
            return;
        }

        // SPEC 15.4.1, 15.4.3: an input's omitted slot is its own Origin, which no line fixes; a result defaults by its inputs as the lines have made them.
        if (declaration.Relations.Length != 0)
        {
            this.CompletePendingOrigins(declaration, inputs: true);
            this.SubstituteOriginEqualities(declaration);
        }
        else if (declaration.IsLocal)
        {
            this.SubstituteOriginEqualities(declaration);
        }

        this.CompletePendingOrigins(declaration);
        this.RewriteDeclaredTypes(declaration.Owner);
        for (var i = 0; i < declaration.Forming.Relations.Count; i++)
        {
            var relation = declaration.Forming.Relations[i];
            declaration.Forming.Relations[i] = relation with
            {
                Longer = this.ResolveOrigin(relation.Longer, declaration),
                Shorter = this.ResolveOrigin(relation.Shorter, declaration),
            };
        }

        declaration.Forming.State = 3;
        this.originStateVersion++;
    }

    // SPEC 8.5.4, 15.6.1 (PLAN G2498): the domain of each associated Type that a signature's written Types apply (its inputs, the result its
    // definition assumes, the Types its where clause names) is a relation of its contract beside its clauses, formed here once, in its own
    // Origins, so that each reader of a clause assumes, proves, keeps and owes it as one, substituted as a relation: the binding that a
    // use's Type arguments select need not name the Origins that it relates (once a use's substitution has resolved an application,
    // no call of the callable can see its domain). A step of the signature's stated clauses (StateInOrder); a Closure literal's parts stay
    // abstract in the one body that forms it.
    // SPEC 15.6.1, 8.2.3 (PLAN G3905): so is what each projection that the signature writes needs (writtenProjections), which the Type that it
    // resolves to need not name: the domain of its own application and the well-formedness of its subject and of its Contract reference's
    // arguments (the walk by which a call owes an input's), where the projection counts outside every nested result (OutsideRoot). A header that
    // restates its original's contract states nothing of its own: it takes the original's relations (CompleteImplementationOrigins).
    private void StateDomains(Koto signature)
    {
        this.domains.Clear();
        this.outsideProjections.Clear();
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            for (var i = 0; i < InputCount(signature); i++)
            {
                this.AddDomains(this.BoundInputType(signature, i), Outside, signature, query);
            }

            this.AddDomains(AssumedResult(signature), Outside, signature, query);
            if (this.scopes.GetValueOrDefault(signature)?.Constraints is { } clauses)
            {
                foreach (var fact in clauses.DirectFacts)
                {
                    this.AddDomains(WhereType(fact), Outside, signature, query);
                }
            }

            foreach (var projection in this.writtenProjections)
            {
                if (ReferenceEquals(projection.Signature, signature) && StatesPremise(projection) && OutsideRoot(projection.Use) is not null)
                {
                    this.AddProjectionPremises(projection, signature, query);
                }
            }
        }
        finally
        {
            this.visitedParts.End(query);
        }

        foreach (var domain in this.domains)
        {
            if (QuantifiedBy(domain.Longer, null) || QuantifiedBy(domain.Shorter, null))
            {
                continue; // A condition on a per-call Origin of a nested signature is judged there (DeclarationTypeRoot), and no call of this one could prove it.
            }

            var declaration = this.FormationDeclaration(signature);
            declaration.Forming.Relations.Add(domain with { Longer = this.ResolveOrigin(domain.Longer, declaration), Shorter = this.ResolveOrigin(domain.Shorter, declaration), Rule = OriginPremiseRule.Domain });
            this.originStateVersion++;
        }
    }

    // Adds to `domains` what `projection` needs where it is written (StateDomains), each distinct Type of a signature once.
    private void AddProjectionPremises(in (Koto Use, BoundType Subject, BindingSymbol Contract, Koto? Signature) projection, Koto signature, uint query)
    {
        this.AddDomains(HirTables.TypeOf(((MemberAccessKoto)projection.Use).Right), Outside, signature, query);
        this.AddFormation(this.CompletedSubject(projection.Use, projection.Subject), projection.Use, query);
        for (var (arguments, i) = (this.CompletedContract(projection.Use, projection.Contract).Type?.Components, 0); i < arguments?.Count; i++)
        {
            this.AddFormation(arguments[i], projection.Use, query);
        }
    }

    // Adds to `domains` the relations by which `type`, written at `use`, is well formed, once in `query` (visitedParts, a bit of its own). A
    // subject that is a projection itself is a use of its own, which states them.
    private void AddFormation(BoundType type, Koto use, uint query)
    {
        const byte Formed = 4;
        this.visitedParts.TryGet(type, query, out var met);
        if (!type.StoresOrigin || type.Kind == BoundTypeKind.AssociatedProjection || (met & Formed) != 0)
        {
            return;
        }

        this.visitedParts.Set(type, query, (byte)(met | Formed));
        foreach (var premise in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.Requirement, null, use, default))
        {
            this.domains.Add(new(premise.Value, premise.Substituted, premise.Equality, premise.Clause ?? use, premise.Cases, Layer: premise.Layer));
        }
    }

    // Adds to `domains` those of the associated Types that `type`, read at `use` and standing at `at`, applies where a domain counts
    // (CountsOutside): the one walk of a signature's (StateDomains) and of a conformance's bindings and bound reference
    // (PublishConformanceConditions). `query` (visitedParts) reads each part once where it counts (bit 1) and once where not (bit 2).
    private void AddDomains(BoundType? type, byte at, Koto use, uint query)
    {
        if (type is not { NamesAssociatedProjection: true } || !FirstVisit(this.visitedParts, type, query, at == NestedResult ? (byte)2 : (byte)1))
        {
            return;
        }

        var cursor = CountsOutside(type, at) && type.OriginArguments.Count != 0 ? ClausesOf(type) : default;
        while (this.NextClause(type, ref cursor, use, default, out var domain))
        {
            this.domains.Add(domain);
        }

        if (CountsOutside(type, at))
        {
            this.outsideProjections.Add(type);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddDomains(type.Components[i], NestedPart(type, i, at), use, query);
        }
    }

    // Equalities are substitutions, before a result defaults. What the declaration states (its relations; a local, which has no clause (SPEC 15.3.3), the
    // conditions that the declared Types in its written Type publish: AddPublished, NextClause, a formation's rows of every Semantics case), taken
    // together, makes the Origins of each cycle of `outlives` equal (SPEC 15.3.3, 15.3.6; the owner's O-1042 (A); CloseEqualities), and every one that is
    // the declaration's own to fix (OwnRank) takes its set's value, so that each Type of the declaration holds one Origin for each set, whatever the
    // order of the lines. A signature's own Origins are those that it declares; a local's its unfixed slots, its regions
    // (DECISIONS R8-M56): a slot takes its region, numbered first (FixedRegions), whose value is the set's as the body reads it (FixedRegion; SPEC 15.3.6
    // "Unless fixed by equality", 15.4.4), so its own body reads the value and a nested signature or body the region, fixed there with no premise (SPEC
    // 15.3.4, 15.6.1, 15.6.5); two unfixed slots of a set with no other Origin are one variable (Equal); a slot no equality fixes completes as its own region.
    private void SubstituteOriginEqualities(OriginDeclaration declaration)
    {
        var forming = declaration.Forming;
        var (slots, regions, start) = (forming.Pending, 0, this.staticClauses.Count);

        // A value can make two meets or two projections one Origin, which adds a set: at most one for each line. A local has none and takes one pass.
        for (var (pass, changed) = (0, declaration.IsLocal || declaration.Relations.Length != 0); changed && pass <= declaration.Relations.Length; pass++)
        {
            changed = false;
            foreach (var relation in declaration.Relations)
            {
                AddStaticClause(this.staticClauses, this.ResolveOrigin(relation.Longer, declaration), this.ResolveOrigin(relation.Shorter, declaration), relation.Equality, relation.Syntax);
            }

            if (declaration.IsLocal && slots.Count != 0 && ((VariableKoto)declaration.Owner).TypeKoto is { } annotation && AnnotationType(annotation) is { } type)
            {
                var query = this.visitedParts.Begin(this.storageVersion);
                try
                {
                    AddPublished(type, annotation, query);
                }
                finally
                {
                    this.visitedParts.End(query);
                }
            }

            // An equality may follow through an Origin omitted in a nested result, but none fixes it (PendingOriginSlot.Inferred).
            var fixes = this.CloseEqualities(this.staticClauses, start, declaration);
            for (var i = 0; i < fixes.Length; i++)
            {
                if (fixes[i] is var at and >= 0 && at != i && this.equalityEnds[i] is var own && OwnRank(own, declaration) != 0 && Inferred(own) &&
                    this.ResolveOrigin(this.equalityEnds[at], declaration) is var value && !ContainsOrigin(value, own))
                {
                    Substitute(own, value);
                    changed = true;
                }
            }

            if (declaration.IsLocal)
            {
                // SPEC 15.3.6 (the owner's O-835 (A)): each slot that the conditions put above `static` is `static`, from `static` and each end equal to it
                // by no clause (StaticEnd). They stay obligations (AddTypeClauseObligations).
                CloseStatics(this.statics, this.staticClauses, start);
                foreach (var pending in slots)
                {
                    if (pending.Inferred && this.ResolveOrigin(pending.Origin, declaration) is { Kind: OriginKind.Unbound } slot && this.statics.ContainsKey(slot))
                    {
                        Substitute(slot, BoundOrigin.Static);
                    }
                }
            }

            this.staticClauses.RemoveRange(start, this.staticClauses.Count - start);
        }

        // Whether an equality that a local's Types publish fixes `slot`, an open end of their clauses: every one but a pending slot that is not Inferred.
        bool Inferred(BoundOrigin slot)
        {
            foreach (var pending in slots)
            {
                if (ReferenceEquals(pending.Origin, slot))
                {
                    return pending.Inferred;
                }
            }

            return true;
        }

        // An unfixed slot takes `value`: a local's its region, which has that value (FixedRegion).
        void Substitute(BoundOrigin slot, BoundOrigin value)
        {
            forming.Replacements[slot] = declaration.IsLocal ? this.FixedRegion(declaration.Owner, slot, value, -1 - regions++) : value;
            this.originStateVersion++;
        }

        // SPEC 15.2.3, 15.3.6: an end, or each operand of a meet, outlives the value its own body fixed for its region, read in each case
        // (EveryCaseMeet: the meet of those values, which it outlives in every case; RS-7f c2, M's 12-21 14:17 ruling), itself read so, or
        // `static` where the signature's premises prove it equal to `static` (PremisesProveStatic).
        void StaticEnd(BoundOrigin end)
        {
            for (var i = 0; i < end.Operands.Count; i++)
            {
                StaticEnd(end.Operands[i]);
            }

            var read = end.Binder is { } binder && !ReferenceEquals(this.RegionValueIn(end, BodyOwner(binder), BorrowPattern.None), end) ? this.EveryCaseMeet(end) ?? end : end;
            if (!ReferenceEquals(read, end))
            {
                this.staticClauses.Add((end, read, null));
                StaticEnd(read);
            }
            else if (end.Kind is not (OriginKind.Static or OriginKind.Intersection) && this.PremisesProveStatic(end, declaration.Owner))
            {
                this.staticClauses.Add((end, BoundOrigin.Static, null));
            }
        }

        // The Type of a local's annotation, or, of an array whose hole its elements have yet to fill (InferArrayAnnotation), that of its innermost element.
        static BoundType? AnnotationType(Koto annotation)
            => HirTables.TypeOf(annotation) ?? (ArrayShapeSyntax(annotation) is var shape && shape is FixedArrayTypeKoto array ? AnnotationType(array.ElementType) : HirTables.TypeOf(shape));

        // SPEC 15.3.6, 15.3.4: the conditions of every declared Type in the local's written Type. A nested signature's input gives none; its result gives
        // those that name no Origin of a call.
        void AddPublished(BoundType type, Koto annotation, uint query)
        {
            if (!this.FirstVisit(type, query))
            {
                return;
            }

            var cursor = ClausesOf(type);
            while (this.NextClause(type, ref cursor, annotation, default, out var clause))
            {
                if (clause.Cases.Fixed.IsNone && OriginVisible(clause.Longer, declaration.Owner) && OriginVisible(clause.Shorter, declaration.Owner))
                {
                    var (longer, shorter) = (this.ResolveOrigin(clause.Longer, declaration), this.ResolveOrigin(clause.Shorter, declaration));
                    AddStaticClause(this.staticClauses, longer, shorter, clause.Equality, clause.Syntax);
                    StaticEnd(longer);
                    StaticEnd(shorter);
                }
            }

            for (var i = type.Kind == BoundTypeKind.Function ? 1 : 0; i < type.Components.Count; i++)
            {
                AddPublished(type.Components[i], annotation, query);
            }
        }
    }

    // A local's slot `pending` an equality fixes to `value` (SubstituteOriginEqualities): its region at `slot`, its row the slot's
    // positions in the local's written Type (RowOf), where a slot no position of that Type names (no written Type, or a slot of the
    // initializer's written Type) is invariant, as SPEC 15.3.5 compares an unused position (ComposeVariance, ClosureArgumentOccurrence);
    // publishing `value` as the region's value (DECISIONS R8-M56 as amended, C-548, C-554). The region is `value`, so the published value,
    // `value` as the body reads it, is an equality, unless `value` holds a region of the body published as an inclusion (ReadsLetValue),
    // which the region then is: an inclusion (`P{a: r, b: origin k}` whose P makes a and b equal, with `let r = p`, publishes p as an inclusion, as r's region does; with a
    // region published as an equality the equality composes). Where the published value is a `var` region of the body, the slot is one
    // variable with it (SPEC 15.3.6, the owner's O-725 (a); M's ruling 21 (1)) and its positions join that region's row, as two clauses join them.
    private BoundOrigin FixedRegion(Koto local, BoundOrigin pending, BoundOrigin value, int slot)
    {
        var row = (local as VariableKoto)?.TypeKoto is { } annotation && HirTables.TypeOf(annotation) is { } type ? this.RowOf(type, pending) : default;
        var region = this.DeclaredRegion(local, slot, row == default ? RegionRow.Of(OriginVariance.Invariant) : row, pending);
        var published = this.PublishRegionValue(region, value, local);
        if (published.FixedBy == RegionFixing.Pending)
        {
            var at = this.pendingIndex[region];
            this.pendingCloses[at] = this.pendingCloses[at] with { Fixed = local }; // its kind, at its publication (M's G2188 ruling 12)
            return region;
        }

        this.FixedKind(published, value, local);
        return region;
    }

    // FixedRegion's kind of its published slot: an equality unless `value` reads a `let` value (ReadsLetValue), and one variable with a
    // `var` region it names; also at a `Pending` close's publication of the slot (ClosePending).
    private void FixedKind(LocalRegion published, BoundOrigin value, Koto local)
    {
        published.Equality = !this.ReadsLetValue(value, local);
        if (published.Value is { } read && RegionIn(read, this.formingBody) && VarRegion(read))
        {
            this.JoinRow(read, published.Row); // one variable with that `var` region, as two clauses make it (LetCandidate)
        }
    }

    // The pending slots no equality substituted and no failed clause rests (RestsOnFailedClause) complete by the position rule
    // (OmittedOrigin); `inputs`: those of the inputs alone.
    private void CompletePendingOrigins(OriginDeclaration declaration, bool inputs = false)
    {
        var forming = declaration.Forming;
        forming.State = 2; // Further omission performs the established position rule.
        this.originStateVersion++;
        if (!inputs)
        {
            this.RestDeclaredNames(declaration, forming.Scope!, forming.Replacements);
        }

        foreach (var pending in forming.Pending)
        {
            var origin = this.ResolveOrigin(pending.Origin, declaration);
            if ((inputs && pending.Context.Position != TypePosition.Parameter) ||
                origin.Kind != OriginKind.Unbound || !ReferenceEquals(origin, pending.Origin) || this.RestsOnFailedClause(declaration, origin))
            {
                continue;
            }

            // SPEC 15.4.1: the slot completes as it would have without the clauses, including its Semantics condition.
            var completed = this.OmittedOrigin(pending.Use, pending.Scope, pending.Context, pending.Exclusive, pending.Slot, pending.BorrowCondition);
            if (completed is not null && !ReferenceEquals(completed, origin))
            {
                forming.Replacements[origin] = completed;
                this.originStateVersion++;
            }
        }
    }

    // SPEC 15.3.4, 23.1.2: a name that a signature declares is its place's Origin, so it rests on a failed clause that names it, as the place does where
    // its Origin is omitted: a pending slot, unless it is, or an equality fixes it to, an input's own borrow, which PendingOrigin never holds (IsOwnBorrow).
    private void RestDeclaredNames(OriginDeclaration declaration, BindingScope scope, Dictionary<BoundOrigin, BoundOrigin> replacements)
    {
        if (declaration.Forming.FailedClauses is null || !this.discoveredOrigins.TryGetValue(declaration.Owner, out var names))
        {
            return;
        }

        foreach (var (_, place) in ((OriginNameList)names).Places)
        {
            if (place is IdentifierNameKoto name && scope.Origins?.GetValueOrDefault(name.IdentifierName) is { } origin && ReferenceEquals(this.ResolveOrigin(origin, declaration), origin) &&
                this.RestsOnFailedClause(declaration, origin) && !this.IsOwnBorrow(declaration, scope, origin))
            {
                replacements[origin] = this.OriginAtom(name, OriginKind.Unbound, 0);
                this.originStateVersion++;
            }
        }
    }

    // Whether an Origin is, through the declaration's equalities, the borrow that an input itself is: the name declared at that layer, or a header's that
    // stands there, or the input's Origin.
    private bool IsOwnBorrow(OriginDeclaration declaration, BindingScope scope, BoundOrigin origin)
    {
        for (var i = 0; i < InputCount(declaration.Owner); i++)
        {
            var own = this.OriginAtom(declaration.Owner, OriginKind.Input, i);
            for (var type = InputType(declaration.Owner, i); type is not null; type = TypeKoto.TransparentInner(type))
            {
                own = type is TypeSemanticsKoto layer && IsLayer(layer) && (HeaderOf(declaration.Owner) is null ? layer.DeclaredOrigin : layer.OriginName) is { } name
                    ? scope.Origins?.GetValueOrDefault(name) ?? own
                    : own;
            }

            if (ReferenceEquals(this.ResolveOrigin(own, declaration), origin))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.2.2, 15.3.4: once a header has closed, nothing that is read names an Origin that the header replaced. A declaration rewrites at its own close
    // everything that it bound before it: its nodes outside its body, its columns without a node (an accessor's receiver and input, a computed
    // Property's Type) and the facts of its Constraints. It rewrites them by its own replacements and by those of every declaration around it, since its
    // clauses may name their Origins and bind before they have closed (BindBodyFunctionConstraints). A name bound after a close gives its replacement
    // (FindOriginCandidate), and a projection filed before one is completed by the same two rules where it is read (CompletedSubject).
    private void RewriteDeclaredTypes(Koto owner)
    {
        for (var at = owner; at is not null; at = at.Parent)
        {
            if (this.originDeclarations.TryGetValue(at, out var declaration) && (ReferenceEquals(at, owner) || declaration is { IsLocal: false, Substitutions: not 0 }))
            {
                this.RewriteDeclaredTypes(owner, declaration);
            }
        }
    }

    private void RewriteDeclaredTypes(Koto owner, OriginDeclaration declaration)
    {
        var visitor = this.originRewriteVisitor ??= new(this);
        visitor.Declaration = declaration;
        visitor.Visit(owner);
        if (owner is PropertyAccessorKoto syntax && Accessor(syntax) is var accessor)
        {
            accessor.Receiver = accessor.Receiver is { } receiver ? this.RewriteOrigins(receiver, declaration) : null;
            accessor.Input = accessor.Input is { } input ? this.RewriteOrigins(input, declaration) : null;
            if (accessor is { Kind: PropertyAccessorKind.Get, Property: { IsStored: false } property })
            {
                visitor.Visit(property.Declaration.TypeKoto!); // It binds as its getter's result (SPEC 11.4).
                property.Symbol.Type = HirTables.TypeOf(property.Declaration.TypeKoto!) ?? property.Symbol.Type;
            }
        }

        visitor.Declaration = null;
        if (declaration.Substitutions != 0 && this.scopes.GetValueOrDefault(owner)?.Constraints is { } environment)
        {
            environment.Rewrite(this, declaration, this.rewrittenFacts, this.statedForms);
            foreach (var (written, form) in this.statedForms)
            {
                environment.State(this.RewriteOrigins(written, declaration), this.RewriteOrigins(form, declaration));
            }

            this.statedForms.Clear();
        }
    }

    // SPEC 15.4.1, 15.2.2: the subject of a projection, filed as `use` was bound, with the Origins that the declarations around it have given since: the
    // filed Type names each pending or replaced one (RewriteDeclaredTypes), which no judgment and no record may read.
    private BoundType CompletedSubject(Koto use, BoundType filed)
    {
        var owner = filed.CarriesOrigin ? OriginOwner(use) : null;
        for (var at = owner; at is not null; at = at.Parent)
        {
            if (this.originDeclarations.TryGetValue(at, out var declaration) && (ReferenceEquals(at, owner) || declaration is { IsLocal: false, Substitutions: not 0 }))
            {
                filed = this.RewriteOrigins(filed, declaration);
            }
        }

        return filed;
    }

    // Its Contract reference, likewise.
    private BindingSymbol CompletedContract(Koto use, BindingSymbol filed)
        => filed.Type is { CarriesOrigin: true } reference ? this.BoundContractReference(this.CompletedSubject(use, reference)) : filed;

    private (Koto Use, BoundType Type, BindingSymbol Contract, bool Proven) ProjectionUse(int index)
    {
        var use = this.projectionUses[index];
        return use with { Type = this.CompletedSubject(use.Use, use.Type), Contract = this.CompletedContract(use.Use, use.Contract) };
    }

    private BoundType RewriteOrigins(BoundType type, OriginDeclaration declaration)
    {
        if (!type.CarriesOrigin || declaration.Substitutions == 0)
        {
            return type;
        }

        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var arguments = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.RewriteOrigins(parts.Types[i], declaration);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = parts.Origins[i] is { } argument ? this.ResolveOrigin(argument, declaration) : null!; // An open slot stays open.
            }

            var origin = type.Origin is { } outer ? this.ResolveOrigin(outer, declaration) : null;

            return this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, arguments.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }
    }

    // A Type's parts in PartsOf's numbering: its Origin parts and its Type parts.
    internal readonly record struct TypeParts(PartRow<BoundOrigin> Origins, PartRow<BoundType> Types);

    // One row of a Type's parts (PartsOf): its own entries, then its held row's, read by index; no enumerator, so nothing is boxed.
    internal readonly struct PartRow<T>
    {
        private readonly IReadOnlyList<T> own;
        private readonly IReadOnlyList<T> held;

        internal PartRow(IReadOnlyList<T> own, IReadOnlyList<T> held)
        {
            this.own = own;
            this.held = held;
        }

        internal int Count => this.own.Count + this.held.Count;

        internal T this[int index] => index < this.own.Count ? this.own[index] : this.held[index - this.own.Count];
    }

    // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M249, R7-M251, R7-M265): a group of a target's occurrences in a Type (OccurrenceOf; RegionPosition's
    // Pairs): whether one occurrence is no pair layer's outer slot (Unconditional), and the pair layer of each distinct binder whose outer
    // slot names it (Layers), which WeakestCases numbers. Every occurrence is read, through a declared Type's argument and a held slot too
    // (OriginArgumentOccurrence), so a group names every weakest case of its occurrences (PLAN G1801 (5), (12)).
    internal readonly record struct PairOccurrences(bool Unconditional, PairLayer? Layers)
    {
        // The occurrence at `type`'s own Origin: its outer slot where `type` is a pair layer, else unconditional.
        public static PairOccurrences Of(BoundType type) => TryPairLayer(type, out _, out _) ? new(false, new(type, null)) : new(true, null);

        public PairOccurrences With(BoundType layer) => PairLayer.Holds(this.Layers, layer) ? this : this with { Layers = new(layer, this.Layers) };

        public PairOccurrences Join(PairOccurrences other)
        {
            var joined = this with { Unconditional = this.Unconditional || other.Unconditional };
            for (var at = other.Layers; at is not null; at = at.Next)
            {
                joined = joined.With(at.Layer);
            }

            return joined;
        }
    }

    // A group of occurrences' weakest cases (WeakestCases): whether one exists in every case (Zero), and the binder of each that exists only
    // in its binder's borrow cases (Binders, a body's numbering): a set of binders, each its own weakest case, not one borrow pattern, so
    // never passed to PresentIn (BorrowPattern's third reading); In is its one test.
    internal readonly record struct PositionCases(BorrowPattern Binders, bool Zero)
    {
        // Whether an occurrence exists in the case whose borrows are `borrows`: some binder of it is a borrow there.
        internal bool In(BorrowPattern borrows) => this.Zero || !(this.Binders & borrows).IsNone;

        // The borrows that every case having an occurrence has, so what is present there is present in each: the one binder's where one alone is
        // a weakest case, else none.
        internal BorrowPattern Common => this.Zero || !this.Binders.Less(this.Binders.Lowest).IsNone ? BorrowPattern.None : this.Binders;

        internal PositionCases Join(PositionCases other) => new(this.Binders | other.Binders, this.Zero || other.Zero);

        // With one more pair layer's occurrence, whose outer slot exists in the cases `condition` names (its SlotCondition, asked in the
        // reader's scope): None, a binder that admits only borrows, in every case (Zero); a binder in its borrow cases (Binders); null, a
        // slot that no admitted case has, no occurrence. The one fold from a group's pair layers (WeakestCases).
        internal PositionCases With(BorrowPattern? condition) => condition is { } c ? new(this.Binders | c, this.Zero || c.IsNone) : this;
    }

    // Where a walk of a Type's positions reads a pair layer's borrow cases (WeakestCases): in a body, as its regions' rows and a Closure's
    // published positions are numbered, or at a call's use in the comparison its relations belong to, as its bounds' Conditions are.
    private readonly struct SlotScope(ExecutableBody body, Koto? use, CallableInstance comparison)
    {
        internal static SlotScope In(ExecutableBody body) => new(body, null, default);

        internal static SlotScope At(Koto use, in CallableInstance comparison) => new(default, use, comparison);

        // The cases that have the outer slot of `layer`, a pair layer, by its scope's SlotCondition.
        internal BorrowPattern? ConditionOf(Binding binding, BoundType layer)
            => use is null ? binding.SlotCondition(layer, body) : SlotCondition(layer, binding, use, comparison);
    }

    // A pair layer of a group of occurrences (PairOccurrences.Layers), one per binder, then the next: a short list, made only where a pair
    // layer's outer slot names the target.
    internal sealed record PairLayer(BoundType Layer, PairLayer? Next)
    {
        // Whether `layers` holds a layer of `layer`'s binder: one target symbol, the binder PairBinders lists (PairBinder.Target).
        internal static bool Holds(PairLayer? layers, BoundType layer)
        {
            for (var at = layers; at is not null; at = at.Next)
            {
                if (ReferenceEquals(at.Layer.Symbol, layer.Symbol))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6, 15.8.2 (DECISIONS R7-M254; PLAN G1801 (14)): a meet that names a target as an operand and its occurrences' group
    // (RegionPosition.Meets; a meet group has no Meets of its own), then the next distinct meet: a short list, made only where a meet names
    // the target. Meets are interned (Meet), so one meet is one reference.
    internal sealed record MeetPosition(BoundOrigin Meet, RegionPosition Position, MeetPosition? Next)
    {
        // `meets` with occurrences inside `meet` (their variance `at` and pair layers `pairs`) joined into that meet's group, or appended as
        // its group.
        internal static MeetPosition Join(MeetPosition? meets, BoundOrigin meet, OriginVariance at, PairOccurrences pairs)
            => meets is null ? new(meet, new(at, pairs), null)
                : ReferenceEquals(meets.Meet, meet) ? meets with { Position = meets.Position.Join(at, pairs) }
                : meets with { Next = Join(meets.Next, meet, at, pairs) };
    }

    // SPEC 15.8.2 (DECISIONS R7-M259; PLAN G1801 (14)): one Origin position of a part where a meet names the target, keyed by its place
    // in the part: `Argument`, the Origin argument's index in PartsOf's numbering (a returned literal's argument whose signature names
    // the target inside a meet, or a meet that is itself the argument), null for the part's own Origin, which that numbering does not
    // count; with its own groups (OccurrenceOf's row, composed at the part's polarity), then the next: a short list, made only where a meet
    // names the target. The same place met again (the part reached at another polarity) joins its groups; two places of one part are two
    // positions even where they hold one Origin, so a place that names the target only whole records none and reads the region's groups.
    internal sealed record OriginPosition(BoundType Part, int? Argument, RegionPosition Position, OriginPosition? Next)
    {
        // The meet every key of the position holds (it outlives each as written, OriginOutlives: each key holds each of its operands; the
        // place's Origin itself where that is a meet its images hold), where no occurrence there names the target alone (no whole group);
        // null where no key is so held. The first pass ends at the only key that can be it (one that does not outlive a later key is not
        // it), the second checks that key against every key. Each key holds the place's Origin, so that Origin published as this meet's
        // value reads each key's value in every case that has the key's slots (LocalRegions.Types' At).
        internal BoundOrigin? CommonMeet
        {
            get
            {
                if (this.Position.At != OriginVariance.Unused || this.Position.Pairs != default)
                {
                    return null;
                }

                var common = this.Position.Meets?.Meet;
                for (var meet = this.Position.Meets; meet is not null; meet = meet.Next)
                {
                    common = OriginOutlives(common!, meet.Meet) ? common : meet.Meet;
                }

                for (var meet = this.Position.Meets; common is not null && meet is not null; meet = meet.Next)
                {
                    common = OriginOutlives(common, meet.Meet) ? common : null;
                }

                return common;
            }
        }

        // `positions` with the groups `position` of `part`'s place `argument` joined into that place's position, or prepended as it (Find
        // ignores the order).
        internal static OriginPosition Join(OriginPosition? positions, BoundType part, int? argument, RegionPosition position)
            => Find(positions, part, argument) is null ? new(part, argument, position, positions) : JoinAt(positions!, part, argument, position);

        // The position of `part`'s place `argument` in `positions`, null where no meet names the target there.
        internal static OriginPosition? Find(OriginPosition? positions, BoundType part, int? argument)
        {
            for (var at = positions; at is not null; at = at.Next)
            {
                if (ReferenceEquals(at.Part, part) && at.Argument == argument)
                {
                    return at;
                }
            }

            return null;
        }

        private static OriginPosition JoinAt(OriginPosition positions, BoundType part, int? argument, RegionPosition position)
            => ReferenceEquals(positions.Part, part) && positions.Argument == argument ? positions with { Position = positions.Position.Join(position) }
                : positions with { Next = JoinAt(positions.Next!, part, argument, position) };
    }

    private sealed class OriginRewriteVisitor(Binding binding) : KotoVisitor
    {
        internal OriginDeclaration? Declaration { get; set; }

        public override void Visit(Koto node)
        {
            if (node.Parent is FunctionKoto function && (ReferenceEquals(node, function.Body) || ReferenceEquals(node, function.ExpressionBody)))
            {
                return;
            }

            var declaration = this.Declaration!;
            if (HirTables.TypeOf(node) is { } type)
            {
                HirTables.WriteMeaning(node, binding.RewriteOrigins(type, declaration));
            }

            if (HirTables.Meaning(node) is BoundOrigin origin)
            {
                var resolved = binding.ResolveOrigin(origin, declaration);
                HirTables.WriteMeaning(node, resolved);
                if (!OriginVisible(resolved, node))
                {
                    binding.Record(node, BindingRequirement.InvalidOrigin, []);
                }
            }

            if (node is IsKoto clause && HirTables.Constraint(clause) is { } constraint)
            {
                HirTables.WriteConstraint(clause, binding.RewriteConstraint(constraint, declaration));
            }

            if (HirTables.Symbol(node) is { Type: { } symbolType } symbol && ReferenceEquals(symbol.Declaration, node))
            {
                symbol.Type = binding.RewriteOrigins(symbolType, declaration);
            }

            node.VisitChildren(this);
        }
    }

    /// <summary>The `originDeclarations` family's one accessor (DECISIONS BU-220): a kept family, an owner's declared Origins (SPEC 15.3),
    /// made once and reset in place by each pass (PrepareOriginDeclarations), kept in its key node's module's NodeColumns at its SyntaxId.
    /// Its members keep the names its readers use.</summary>
    private readonly struct OriginDeclarationRows(Binding binding)
    {
        internal FamilyRows<OriginDeclaration?> Values => new(binding, static (table, _) => HirTables.In(table).Families.OriginDeclarations.Enumerate());

        internal void Add(Koto node, OriginDeclaration value)
        {
            ref var row = ref HirTables.Of(node).Families.OriginDeclarations.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`originDeclarations` already holds a row at `{node}`.", nameof(node));
        }

        internal bool ContainsKey(Koto node) => this.TryGetValue(node, out _);

        internal OriginDeclaration? GetValueOrDefault(Koto node)
            => node.SyntaxOwner is { } table ? HirTables.In(table).Families.OriginDeclarations.Get(node.SyntaxId) : null;

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out OriginDeclaration? value)
            => (value = this.GetValueOrDefault(node)) is not null;
    }

    /// <summary>The `discoveredOrigins` family's one accessor (DECISIONS BU-220): a kept family, a binder's discovered Origin names, an
    /// OriginNameList made once and emptied in place by each pass (PrepareOriginDeclarations), kept in its key node's module's NodeColumns
    /// at its SyntaxId. Its members keep the names its readers use.</summary>
    private readonly struct DiscoveredOriginRows(Binding binding)
    {
        internal FamilyRows<List<string>?> Values => new(binding, static (table, _) => HirTables.In(table).Families.DiscoveredOrigins.Enumerate());

        internal void Add(Koto node, List<string> value)
        {
            ref var row = ref HirTables.Of(node).Families.DiscoveredOrigins.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`discoveredOrigins` already holds a row at `{node}`.", nameof(node));
        }

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out List<string>? value)
            => (value = node.SyntaxOwner is { } table ? HirTables.In(table).Families.DiscoveredOrigins.Get(node.SyntaxId) : null) is not null;
    }
}
