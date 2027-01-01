// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 10.8, 8.3.4: while a call's evidence is judged (EnterEvidence), the scope of its solve's node, whose premises judge an abstract
    // evidence Type (PremiseScope); null otherwise.
    private BindingScope? premiseUse;

    // A finite Type family stores complete case Types in SemanticsOrder, packed by its Length mask.
    // Only the selecting binder is a dependency; no source expression or operation plan is retained.
    private enum FamilyTransform : byte
    {
        Target,
        Origin,
        Apply,
        Select,
    }

    /// <summary>Gets the pair selector of a layer or finite result-Type family.</summary>
    /// <param name="type">The complete Type.</param>
    /// <param name="whole">The selector's whole Type.</param>
    /// <returns>Whether a selector remains.</returns>
    internal static bool TryAdaptationSelector(BoundType type, out BoundType whole)
    {
        if (TryPairLayer(type, out whole, out _))
        {
            return true;
        }

        if (type.Kind == BoundTypeKind.SemanticsAdaptation && type.Symbol?.WholeType is { } selected)
        {
            whole = selected;
            return true;
        }

        whole = null!;
        return false;
    }

    /// <summary>Forms the finite family of complete result Types of a short adaptation.</summary>
    /// <param name="pair">The selector's pair target Symbol.</param>
    /// <param name="source">The independently fixed input Type.</param>
    /// <param name="value">The operand, whose Borrow's Origin each borrow case takes (BorrowOrigin).</param>
    /// <param name="scope">The adaptation's scope, whose premises give each binder's admitted cases (SPEC 8.3.4).</param>
    /// <returns>An interned family, collapsed when every case is identical.</returns>
    internal BoundType SemanticsAdaptation(BindingSymbol pair, BoundType source, Koto value, BindingScope scope)
        => this.AdaptationFamily(pair, source, value, scope);

    /// <summary>Gets the possible outer Semantics of a complete Type or finite result-Type family.</summary>
    /// <param name="type">The complete Type.</param>
    /// <param name="scope">The available premises.</param>
    /// <param name="site">Where its capability queries are asked from (QuerySite; PLAN G651 a1).</param>
    /// <returns>A conservative set of outer Semantics; None where a part of it reads a set that admits no case, over which each requirement is an Error (SPEC 8.3.4).</returns>
    internal SemanticsMask ResultSemantics(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Kind != BoundTypeKind.SemanticsAdaptation)
        {
            if (TryPairLayer(type, out var whole, out var target))
            {
                var admitted = this.AdmittedSemantics(whole, scope);
                // Applying owner to another target is transparent; its result can itself be a borrow or handle.
                return (admitted & SemanticsMask.Owner) != 0 && this.AppliesToOther(type, scope)
                    ? this.ResultSemantics(target, scope, site) is not SemanticsMask.None and var owned ? (admitted & ~SemanticsMask.Owner) | owned : SemanticsMask.None : admitted;
            }

            if (type.IsAbstract)
            {
                var cases = this.TargetCases(type, scope, default);
                return cases == SemanticsMask.None ? cases : cases == SemanticsMask.Owner ||
                    this.RequestCapability(type, this.Library.ObjectPayload, scope, site) == ConstraintProof.Proven ||
                    this.RequestCapability(type, this.Library.Sealed, scope, site) == ConstraintProof.Proven ||
                    this.RequestCapability(type, this.Library.PrimitiveInteger, scope, site) == ConstraintProof.Proven
                    ? SemanticsMask.Owner : this.AdmittedSemantics(type, scope);
            }

            return type.Semantics.ToMask();
        }

        var result = SemanticsMask.None;
        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = this.ResultSemantics(type.Components[i], scope, site);
            if (part == SemanticsMask.None)
            {
                return part;
            }

            result |= part;
        }

        return result;
    }

    /// <summary>Forms a short adaptation's result after its selected Semantics is known.</summary>
    /// <param name="semantics">The selected Semantics.</param>
    /// <param name="source">The complete input Type.</param>
    /// <param name="value">The operand, whose Borrow's Origin a borrow takes (BorrowOrigin).</param>
    /// <param name="scope">The adaptation's scope, whose premises give each binder's admitted cases (SPEC 8.3.4).</param>
    /// <returns>The normalized ordinary Type or a finite family over an independent source selector.</returns>
    internal BoundType AdaptedType(SemanticsKind semantics, BoundType source, Koto value, BindingScope scope)
    {
        if (ReferenceEquals(source, BoundType.Never) || semantics == SemanticsKind.Owner)
        {
            return source;
        }

        var target = source;
        if (IsObjectSemantics(semantics))
        {
            if (TryAdaptationSelector(source, out _))
            {
                return this.AdaptationFamily(source.Symbol!, source, value, scope, semantics);
            }

            // SPEC 13.5.6: a Copy of an `objref` is its operand, with the Origin BorrowOrigin gives it.
            if (semantics == SemanticsKind.ObjRef && source.Semantics == SemanticsKind.ObjRef)
            {
                return source;
            }

            if (IsObjectSemantics(source.Semantics) && source.Components.Count == 1)
            {
                target = source.Components[0];
            }
        }

        // Value borrows and addresses wrap the written slot; object targets select its View Target; a Borrow takes BorrowOrigin's Origin.
        return this.Form(semantics, target, IsBorrow(semantics) ? this.BorrowOrigin(value, source, semantics) : null);
    }

    private static BoundType? FamilyCase(BoundType family, SemanticsKind mode)
    {
        var mask = (uint)family.Length;
        var bit = (uint)mode.ToMask();
        return (mask & bit) == 0 ? null : family.Components[BitOperations.PopCount(mask & (bit - 1))];
    }

    // SPEC 7.5, 8.3.4, 8.15.1, 10.8: the scope whose premises judge an abstract Type, by the Type's one meaning where it is read. A source's
    // outer Semantics at a call (its evidence, while EnterEvidence holds the solve's node) is judged under the premises at that node, a
    // conditional member's leading region and an enclosing `when` condition included, wherever the Type is in scope there. Any other
    // reading, a pair slot's stored binding above all, is the Type it is in every phase (Binding's substitution, MIR's TyCtxt.Signature),
    // so it reads what the Type carries: its root's declaration, a projection's receiver's (`T` of `T.Element`, so the caller's
    // `T.Element is ObjectPayload` and a refinement through its `T is Holder` are read), where the generic declaring it states its
    // Constraints; a receiver without a declaration leaves the projection's own. A binding that only the use's premises make owner
    // is read as its target there (IsItsTarget).
    private BindingScope PremiseScope(BoundType type)
    {
        while (type is { Kind: BoundTypeKind.AssociatedProjection, Components: [{ Symbol: not null } receiver, ..] })
        {
            type = receiver;
        }

        var declaring = type.Symbol!.Scope;
        for (var scope = this.premiseUse; scope is not null; scope = scope.Parent)
        {
            if (ReferenceEquals(scope, declaring))
            {
                return this.premiseUse!;
            }
        }

        return declaring;
    }

    // SPEC 10.8, 8.3.4: opens the judgment of a call's evidence at the solve's node (PremiseScope) and returns the scope it replaces, which
    // the caller restores.
    private BindingScope? EnterEvidence(SlotFrame frame)
    {
        var saved = this.premiseUse;
        this.premiseUse = this.ConstraintScope(frame.Node);
        return saved;
    }

    // SPEC 8.1.2, 8.2.3, 8.7.3: whether a pair slot's binding is abstract, its outer Semantics not yet known: a pair's original or
    // occurrence, an application (Semantics Parameter), or an abstract Type (a Type parameter, a pair target alone, an unresolved
    // projection: its Semantics field is the constructor default, never an outer Semantics) unless its premises (PremiseScope) prove it
    // owner (ResultSemantics; the owner's O-311 (a)), when it binds as an owner Type. ApplySemantics, the substitution of a family,
    // HasOuterSlot and the premise walk's owner binding (WellFormedPremises.PatternPart) read it.
    private bool IsAbstractBinding(BoundType binding) => binding.IsAbstractType
        ? this.ResultSemantics(binding, this.PremiseScope(binding), QuerySite.Nested) != SemanticsMask.Owner
        : binding.IsAbstract;

    // SPEC 8.1.1, 8.2.3 (Rd3): the cases a pair target alone takes from its pair, the selected case or else its binder's admitted set, empty included; in
    // the owner case it is `W` itself, an owner Type (`t is owner` alone makes U owner). All for any other Type, whose premises alone fix
    // its outer Semantics. ResultSemantics, CanSelectIdentity and TransformFamily's owner case read it.
    private SemanticsMask TargetCases(BoundType type, BindingScope scope, ReadOnlySpan<PairCase> cases)
        => type is { Kind: BoundTypeKind.TargetProjection, Symbol: { Kind: BindingSymbolKind.SemanticsTarget, WholeType: { } whole } pair }
            ? PairCase.Of(cases, pair)?.Semantics.ToMask() ?? this.AdmittedSemantics(whole, scope) : SemanticsMask.All;

    // SPEC 8.1.2: whether a pair layer formed under this binding (an annotated original, or an application `s/U`, ApplySemantics) keeps
    // its outer-Origin slot: a borrow binding does, an abstract binding or a family conditionally; a value binding keeps none.
    private bool HasOuterSlot(BoundType binding)
        => this.IsAbstractBinding(binding) || IsBorrow(binding.Semantics) || binding.Kind == BoundTypeKind.SemanticsAdaptation;

    // Short adaptations select the output mode with the input case; a fixed mode maps every input case. The cases are the binder's
    // admitted set at the adaptation (SPEC 8.3.4, 8.15.2: a conditional member's or block's premises included), not at its declaration,
    // within a family source's own cases. A family never reaches a scope wider than where it was formed (result and parameter Types are
    // declared, SPEC 7.1), and a scope's premises stand before anything in it is formed (ExpandContractPremises, SupplyOwnPremises), so the cases any
    // reader selects lie within its mask: a nested scope only adds premises, and one whose clauses empty the set sees no local of an outer one.
    private BoundType AdaptationFamily(BindingSymbol pair, BoundType source, Koto value, BindingScope scope, SemanticsKind? fixedMode = null)
    {
        var admitted = this.BodyCases(pair.WholeType!, scope) &
            (source.Kind == BoundTypeKind.SemanticsAdaptation && ReferenceEquals(source.Symbol, pair) ? (SemanticsMask)source.Length : SemanticsMask.All);
        var children = this.RentTypes(BitOperations.PopCount((uint)admitted));
        var cases = this.adaptationCaseScratch.Rent(1);
        try
        {
            var count = 0;
            foreach (var mode in SemanticsOrder)
            {
                if (admitted.Contains(mode))
                {
                    cases[0] = new(pair, mode);
                    children[count++] = this.AdaptedType(fixedMode ?? mode, this.CaseType(source, cases.AsSpan(0, 1)), value, scope);
                }
            }

            return this.TypeFamily(pair, admitted, children.AsSpan(0, count));
        }
        finally
        {
            this.typeScratch.Return(children, clearArray: true);
            this.adaptationCaseScratch.Return(cases, clearArray: true);
        }
    }

    // A placeholder's Owner tag is not mode evidence. A pair's owner case does establish its target's owner form. Asked from the
    // conversion's `site` (QuerySite).
    private bool CanSelectIdentity(BoundType type, BindingScope scope, QuerySite site, ReadOnlySpan<PairCase> cases = default)
        => !type.IsAbstract || this.TargetCases(type, scope, cases) == SemanticsMask.Owner || this.ResultSemantics(type, scope, site) == SemanticsMask.Owner;

    // A family is interned only when no pair application has its cases: SPEC 13.5.1's `p@s` abbreviates `p@s/U`, whose Type is the
    // application `s/U` (8.2.3: one Type, one representation), so a case list that one application's cases (CaseType) give is that
    // application, as a list of identical cases is that case (TyCtxt.Intern).
    private BoundType TypeFamily(BindingSymbol pair, SemanticsMask admitted, ReadOnlySpan<BoundType> children)
        => this.FamilyApplication(pair, admitted, children) ??
            this.types.Intern(BoundTypeKind.SemanticsAdaptation, pair, SemanticsKind.Parameter, children, length: (long)admitted);

    // The pair application `s/U` (with the outer Origin its borrow cases state) whose case Types over the family's mask are `children` in
    // SemanticsOrder, or null. `U` and the Origin are read off a layer case; the owner case is `U` itself. The mask is the binder's
    // admitted set where the family is formed, and no reader of it is in a wider scope (DECISIONS BU-172), so only the cases compare.
    private BoundType? FamilyApplication(BindingSymbol pair, SemanticsMask admitted, ReadOnlySpan<BoundType> children)
    {
        // One case stays that case (TyCtxt.Intern), the concrete Type its application's determined head forms (SPEC 8.2.3).
        if (children.Length < 2 || pair.WholeType is not { } whole)
        {
            return null;
        }

        BoundType? target = null;
        BoundOrigin? origin = null;
        var count = 0;
        foreach (var mode in SemanticsOrder)
        {
            if (admitted.Contains(mode))
            {
                var child = children[count++];
                if (mode == SemanticsKind.Owner)
                {
                    target ??= child;
                }
                else if (child is { Kind: BoundTypeKind.Semantics, Components: [var below] } && child.Semantics == mode)
                {
                    target ??= below;
                    origin ??= IsBorrow(mode) ? child.Origin : null;
                }
            }
        }

        if (target is null)
        {
            return null;
        }

        var application = this.PairApplication(pair, target, origin);
        count = 0;
        foreach (var mode in SemanticsOrder)
        {
            if (admitted.Contains(mode))
            {
                ReadOnlySpan<PairCase> selected = [new(pair, mode)];
                if (!ReferenceEquals(this.CaseType(application, selected), children[count++]))
                {
                    return null;
                }
            }
        }

        return application;
    }

    // A family with an operation mapped over its cases. Select reads the case Type as the binding of `selector`, whose family is `target`
    // (FamilyUnder), and is null where that family has no such case; every other operation maps every case.
    private BoundType? TransformFamily(BoundType family, FamilyTransform operation, BoundOrigin? origin = null, BoundType? target = null, BindingSymbol? selector = null)
    {
        var children = this.RentTypes(family.Components.Count);
        var cases = this.adaptationCaseScratch.Rent(1);
        try
        {
            var count = 0;
            foreach (var mode in SemanticsOrder)
            {
                if (((SemanticsMask)family.Length).Contains(mode))
                {
                    var child = family.Components[count];
                    cases[0] = new(family.Symbol!, mode);
                    var formed = operation switch
                    {
                        FamilyTransform.Target => this.DirectTarget(child),
                        FamilyTransform.Select => this.FamilyUnder(target!, selector!, child) is { } selected ? this.CaseType(selected, cases.AsSpan(0, 1)) : null,
                        FamilyTransform.Origin => this.AnnotatedOriginal(child, origin),
                        // A pair target alone whose case is owner is `W` itself (TargetCases): the case forms the target itself.
                        _ when child.IsAbstractType && this.TargetCases(child, this.PremiseScope(child), cases.AsSpan(0, 1)) == SemanticsMask.Owner
                            => this.CaseType(target!, cases.AsSpan(0, 1)),
                        _ => this.ApplySemantics(child, this.CaseType(target!, cases.AsSpan(0, 1)), origin),
                    };
                    if (formed is null)
                    {
                        return null;
                    }

                    children[count++] = formed;
                }
            }

            return this.TypeFamily(family.Symbol!, (SemanticsMask)family.Length, children.AsSpan(0, count));
        }
        finally
        {
            this.typeScratch.Return(children, clearArray: true);
            this.adaptationCaseScratch.Return(cases, clearArray: true);
        }
    }

    // SPEC 8.1.2: `s/U`, a pair binder's binding `whole` applied to `target`: a family case by case, an abstract binding's application, and
    // a layer the binding's Semantics forms over the target, never with its Origin: a borrow states `origin`, the annotation's, and any other
    // layer none; an owner binding gives the target.
    private BoundType ApplySemantics(BoundType whole, BoundType target, BoundOrigin? origin) => whole switch
    {
        { Kind: BoundTypeKind.SemanticsAdaptation } => this.TransformFamily(whole, FamilyTransform.Apply, origin, target: target)!,
        _ when this.IsAbstractBinding(whole) => this.PairApplication(this.types.Selector(whole), target, origin),
        { Kind: BoundTypeKind.Semantics } => this.types.Rebuild(whole, [target], IsBorrow(whole.Semantics) ? origin : null, []),
        _ => this.Form(whole.Semantics, target, origin),
    };

    // SPEC 8.1.2: a pair's `s/U` for an abstract binding: the pair's own target gives its original, with the occurrence's slot where it
    // is not the pair's `o` (AnnotatedOriginal), and a made target the Type that it was made for, with its Origins (BoundType.Stands); any
    // other target an application, a plain type parameter's binding (no whole) included.
    // The one maker of an application: a written Type (BindTypeStructure), a substitution (ApplySemantics), a family
    // (FamilyApplication) and `x@s` (BindSemanticsAdaptation) read it; `x@s` with a borrow case makes its own.
    private BoundType PairApplication(BindingSymbol pair, BoundType target, BoundOrigin? origin)
        => pair.WholeType is { } original && target.Kind == BoundTypeKind.TargetProjection && ReferenceEquals(target.Symbol, pair)
            ? this.AnnotatedOriginal(target.Components is [var carrying] ? carrying : original, ReferenceEquals(origin, this.OuterOrigin(original)) ? null : origin)
            : this.types.Intern(BoundTypeKind.SemanticsApplication, pair, SemanticsKind.Parameter, [target], origin: origin);

    // SPEC 8.1.2: an occurrence of a pair's original under its binding, annotated with `origin` (`s{b}/T`): the binding with that
    // outer-Origin slot where it keeps one (HasOuterSlot); a value binding keeps none. An abstract Type has no slot that shows, so its occurrence is its
    // selector's layer over its direct target: it has its parts beside `T`, and what gives the Type a form forms it (FormedOver). Substitution, a family and PairApplication read it.
    private BoundType AnnotatedOriginal(BoundType binding, BoundOrigin? origin)
        => origin is null || !this.HasOuterSlot(binding) ? binding
            : binding.IsAbstractType ? this.types.Intern(BoundTypeKind.SemanticsApplication, this.types.Selector(binding), SemanticsKind.Parameter, [this.types.TargetOf(binding)], origin: origin)
            : this.WithOrigins(binding, origin, (BoundOrigin[])binding.OriginArguments);

    // SPEC 13.5.1, 8.1.2: a family of `selector`, its cases formed already, under the selector's binding `whole`: the case of `whole`, and case by
    // case where `whole` is a family itself. The formed cases may be the selector's application (TypeFamily), which `whole` applies as any application.
    private BoundType? FamilyUnder(BoundType family, BindingSymbol selector, BoundType whole)
        => whole.Kind == BoundTypeKind.SemanticsAdaptation ? this.TransformFamily(whole, FamilyTransform.Select, target: family, selector: selector)
            : family.Kind == BoundTypeKind.SemanticsAdaptation ? this.SubstituteFamily(family, whole)
            : TryPairLayer(family, out var formed, out var target) && ReferenceEquals(formed, selector.WholeType) ? this.ApplySemantics(whole, target, family.Origin) : family;

    // SPEC 8.1.2: `type`, a layer, a target or a family of a made selector with its parts formed, where the Type `selected` that the selector stands for
    // (BoundType.Stands) is `stands`: formed from that; itself where the two are one. Asked by the readings that take a projection for the Type that a
    // premise identifies it with: a query's (ContractTypeCore), a class's (FormParts, IdentityClasses.Made) and a declaration's (StoredForm). A substitution forms it as it goes (SelectorBinding).
    private BoundType FormedOver(BoundType type, BoundType selected, BoundType stands)
        => ReferenceEquals(stands, selected) ? type : type.Kind switch
        {
            BoundTypeKind.TargetProjection => this.DirectTarget(stands),
            BoundTypeKind.SemanticsApplication => this.ApplySemantics(stands, type.Components[0], type.Origin),
            _ => this.FamilyUnder(type, type.Symbol!, stands) ?? type,
        };

    private BoundType? SubstituteFamily(BoundType family, BoundType whole)
    {
        if (this.IsAbstractBinding(whole))
        {
            var selector = this.types.Selector(whole);
            var admitted = CasesOf(this.ResultSemantics(whole, this.PremiseScope(whole), QuerySite.Nested)) & (SemanticsMask)family.Length;
            var children = this.RentTypes(BitOperations.PopCount((uint)admitted));
            try
            {
                var count = 0;
                foreach (var mode in SemanticsOrder)
                {
                    if (admitted.Contains(mode))
                    {
                        children[count++] = FamilyCase(family, mode)!;
                    }
                }

                return this.TypeFamily(selector, admitted, children.AsSpan(0, count));
            }
            finally
            {
                this.typeScratch.Return(children, clearArray: true);
            }
        }

        return FamilyCase(family, whole.Semantics);
    }
}
