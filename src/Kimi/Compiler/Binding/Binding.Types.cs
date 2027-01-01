// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ResolvingTypeRows resolvingTypes;

    private readonly List<ProblemFact> projectionCauses = []; // A withheld Type's causes, a kept scratch (ProjectionCauses).

    // The count of Type-expression nodes withheld so far (PublishType, BindType); never reset, read only as a difference (Withholds).
    private int withheldTypes;

    // withheldTypes at the entry of the innermost running BindType, -1 outside any: the frame whose parts Withholds reads. BindType saves
    // and restores it, so each frame compares against its own entry: a nested frame's withholding moves its enclosing frames' difference,
    // never a sibling's; a declaration demanded inside a frame (a header, a request's headers) runs in it.
    private int formingParts = -1;

    /// <summary>Tests whether a Type name is written directly as the target of an object form such as <c>objref/T</c>.</summary>
    private static bool IsDirectObjectTarget(Koto syntax)
        => syntax.Parent is TypeSemanticsKoto { SemanticsKind: SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq } application &&
        ReferenceEquals(application.Type, syntax);

    // Whether a walk's failing use is a qualifier of the path `syntax` names (a left of its member steps; `::A.B` and `A<T>.B` name the
    // path of their operand and their identifier), so its record belongs there and not at the path (SPEC 23.1.2).
    private static bool StoppedAtQualifier(Koto use, Koto syntax)
    {
        for (var left = (UseNode(ContainerPath(syntax)) as MemberAccessKoto)?.Left; left is not null; left = (UseNode(left) as MemberAccessKoto)?.Left)
        {
            if (ReferenceEquals(UseNode(left), use))
            {
                return true;
            }
        }

        return false;
    }

    private static Koto UnwrapTypeSyntax(Koto node)
    {
        while (node is TypeSemanticsKoto { Type: { } inner, SemanticsKind: SemanticsKind.Owner, SemanticsParameter: null, ConversionOperation: null })
        {
            node = inner;
        }

        return node;
    }

    // A transparent wrapper (a TypeSemanticsKoto the parser adds around a written Type, IsTransparentWrapper) is the Type it wraps: the one
    // unwrap of it, for an associated head, a qualifier and the node a requirement's failure rests on.
    private static Koto? UnwrapTransparentType(Koto? syntax)
    {
        while (syntax is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
        {
            syntax = inner;
        }

        return syntax;
    }

    // The same down to a wrapper that writes Origins, which is a part of the name that it wraps (SPEC 15.3.1).
    private static Koto UnwrapUnbraced(Koto syntax)
    {
        while (syntax is TypeSemanticsKoto { IsTransparentWrapper: true, HasOrigin: false, Type: { } inner })
        {
            syntax = inner;
        }

        return syntax;
    }

    private static string? TypeSpelling(Koto syntax) => syntax switch
    {
        IdentifierNameKoto identifier => identifier.IdentifierName,
        TypeSemanticsKoto { Type: null } simple => simple.Identifier,
        _ => null,
    };

    // A Container's direct Type members named `name`, as a path (SPEC 9.6) or an opening alias (18.2.1) reaches them: never its formal
    // parameters, which only the scope walk finds at their declaring position (9.5; BindingScope.Parameters).
    private static BindingSymbol? MemberTypes(BindingScope container, string name) => container.Types.GetValueOrDefault(name);

    // Whether BindType formed `formed` for the written node `syntax` and published nothing (PublishType's held arm, BindType's held return:
    // a pending projection in its Type or a part withheld while it was formed): the one test of a withheld node for readers outside Types.
    private static bool Withheld(Koto? syntax, BoundType? formed) => syntax is not null && formed is not null && HirTables.TypeOf(syntax) is null;

    // SPEC 8.2.1, 8.2.3 (PLAN G202, G327): a subject, a Constraint's or a projection's receiver, names its Type. A pair target's bare name
    // there is the abstract Type itself, no standalone value-Type use (SPEC 8.1.1), so it adds no role obligation; any other subject, a
    // pair target written with Type arguments included (SPEC 8.1.3; C6B-F7), is bound as written.
    private BoundType? SubjectType(Koto syntax, BindingSymbol? symbol, BindingScope scope, TypeBindingContext context)
    {
        if (symbol?.Kind != BindingSymbolKind.SemanticsTarget || TypeSpelling(UseNode(syntax)) is null || BracedName(syntax) is not null)
        {
            return this.BindType(syntax, scope, context);
        }

        HirTables.WriteSymbol(syntax, symbol);
        return this.PublishType(syntax, symbol.Type);
    }

    private BoundType? BindType(Koto syntax, BindingScope scope)
        => this.BindType(syntax, scope, this.TypeContext(syntax));

    // SPEC 8.5.5 (C4 rulings 8-9): a Type-expression node's Type value is published here, once, and only Complete: after the gate a Type
    // holding a pending projection (HoldsPendingProjection) stays unpublished and is returned for a partial header to inspect, so the
    // binding after the requests forms the node and its parts again. A node formed while a node was withheld in its formation (its parts
    // and what its frame demands: withheldTypes moved since the frame's entry) is withheld too (Withholds; O-639 (e) A4-1), whichever
    // publisher in the frame publishes it: publication is bottom-up, so a node BindType's frame publishes has its parts published
    // (AsWritten's precondition), and that re-formation reaches every withheld part. A Contract reference's node is published outside this
    // rule (BindContractReference, CompleteQualifier) and may be published over a withheld argument: every AsWritten walk enters through a
    // node BindType publishes, and a projection's qualifier is bound again with it (ProjectionQualifier). A projection's name node and a
    // specification's head keep their own write, the projection the name denotes as written (BindAssociatedProjection,
    // BindAssociatedName; AsWritten's input, SPEC 8.6.1).
    private BoundType? PublishType(Koto syntax, BoundType? type)
    {
        if (type is null)
        {
            return this.CompleteUntyped(syntax, this.UntypedPart(syntax));
        }

        if (!this.Withholds(type) || this.RestedForm(type, this.ConstraintScope(syntax)))
        {
            return Complete(syntax, type); // A held Type here is a rested form, final (RestedForm).
        }

        this.withheldTypes++;
        return type;
    }

    // Whether a node formed with `type` is withheld (PublishType, BindType): its Type holds a pending projection, or a node was withheld while
    // the running BindType frame formed it (its parts or what it demands: withheldTypes moved since formingParts). Withheld is the node's test
    // for other readers.
    private bool Withholds(BoundType type) => this.HoldsPendingProjection(type) || (this.formingParts >= 0 && this.withheldTypes != this.formingParts);

    // The one predicate of a Type value not yet publishable: after the gate, a pending projection (PendingAssociatedType) is a value
    // inference has not determined (formed Types hold a determined projection's value, never the projection), but in a Constraint clause,
    // which keeps its projections as written (bindingConstraintTypes). It tests a Type; Withheld tests a node, whose parts may be withheld
    // under a Type that holds none.
    private bool HoldsPendingProjection(BoundType type) => this.associatedInferenceReady && !this.bindingConstraintTypes && this.PendingAssociatedType(type);

    // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) A4-2; the owner's O-690 (a)): a written Type held back only for a concrete projection (no part
    // withheld in its frame) is final where that projection, formed in its scope (ContractType), rests on a reached limit's record and no
    // pending part is left outside its rested projections: the bare projection a declaration keeps (TyCtxt.Unrested) is then the Resource
    // rest's form, and BindType publishes it, each reader forming it again in its own query.
    private bool RestedForm(BoundType type, BindingScope scope)
        => this.withheldTypes == this.formingParts && !this.bindingConstraintTypes &&
            this.ContractType(type, scope) is { ContainsRested: true } formed && !this.PendingOutsideRest(formed, new(ReferenceEqualityComparer.Instance));

    // A part of a formed Type pending outside its rested projections (a rested projection's parts are the rest's form, never pending).
    // `cleared` holds the parts already walked, each found none: a DAG is walked once per distinct part.
    private bool PendingOutsideRest(BoundType type, HashSet<BoundType> cleared)
    {
        if (type.Kind == BoundTypeKind.RestedProjection || !this.PendingAssociatedType(type) || !cleared.Add(type))
        {
            return false;
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            return true;
        }

        for (var i = 0; type.Named(i) is { } part; i++)
        {
            if (this.PendingOutsideRest(part, cleared))
            {
                return true;
            }
        }

        return false;
    }

    // The Type binding of a written Type occurrence: the one producer of its Type, which it completes on `syntax` and publishes as formed
    // there in the frame it forms it in (FormedTypeRows; PLAN G1278), whatever names it: a declaration, a `Self`, an alias, a Type
    // parameter.
    private BoundType? BindType(Koto syntax, BindingScope scope, TypeBindingContext context)
    {
        if (HirTables.TypeOf(syntax) is { } known && !(this.closureHeader?.ReturnType is { } result && IsWithin(syntax, result)))
        {
            return known;
        }

        if (IsArrayHole(syntax) && HirTables.State(syntax) != BindingState.Unvisited)
        {
            return null; // A failed local inference request is not a Type name to look up again.
        }

        if (!this.resolvingTypes.Add(syntax))
        {
            return this.RecordPending(syntax, BindingRequirement.Cycle, []);
        }

        // A Type expression is checked like an expression: the components that failed are its prerequisites. A Type a local owns is
        // formed in the local's declaring body whoever demands it (FormingBodyOf; SPEC 15.3.4, DECISIONS R8-M56; PLAN G1369):
        // the atoms, rows and regions of its Origin declaration are that body's.
        var frame = this.BeginSite(syntax);
        var parts = this.formingParts;
        this.formingParts = this.withheldTypes;
        var (uses, applied) = (this.projectionUses.Count, this.associatedApplications.Count);
        var owner = OriginOwner(syntax);
        var saved = this.EnterBody(this.FormingBodyOf(owner));
        try
        {
            var originDeclaration = owner is not null and not (FunctionKoto or PropertyAccessorKoto) ? this.BeginOriginDeclaration(owner, scope) : null;
            var type = this.HeightChecked(syntax, this.BindTypeStructure(syntax, scope, context));
            if (IsRecovery(syntax, out _))
            {
                // The children were checked in their Type/length contexts; the rejected combination establishes no Type.
                this.BindLeftOrigins(syntax, scope);
                RestPendingOn(originDeclaration, syntax);
                this.CompleteUntyped(syntax);

                // SPEC 23.1.2: a slot that it leaves open is what the rejected wrapper had written, so that Type rests on the wrapper.
                for (var inner = TypeKoto.TransparentInner(syntax); inner is not null && HirTables.TypeOf(inner)?.OriginArguments.Contains(null!) == true; inner = TypeKoto.TransparentInner(inner))
                {
                    this.CompleteDependent(inner, syntax);
                }

                return null;
            }

            if (type is null)
            {
                this.BindLeftOrigins(syntax, scope);
                RestPendingOn(originDeclaration, syntax);
                return this.CompleteUntyped(syntax, this.UntypedPart(syntax)); // A lookup's Resolved (PublishQualifier) yields to its binder's outcome.
            }

            var withheld = this.Withholds(type);
            if (withheld && !this.RestedForm(type, scope))
            {
                // SPEC 15.3.2, 8.5.4 (DECISIONS R7-M422 L1; PLAN G2182): a formation root held back before PublishFormations (its projection
                // normalizes only under its own declaration's formation) is the located limit, removed when the staged formation lands; its
                // declaration's pending Origins and every consumer rest on it (SPEC 23.1.2), as at BindType's other failing exits. Until the
                // inferred bindings are stored a head bound before its values (BindHeads) only waits, as any other.
                if (this.inferredBindingsStored && FormationRoot(syntax) is not null)
                {
                    RestPendingOn(originDeclaration, syntax);
                    return this.Record(syntax, BindingRequirement.Unsupported, this.ProjectionCauses(syntax, uses, applied));
                }

                this.withheldTypes++;
                return type; // A partial header may inspect structure; syntax is not a completed Type yet.
            }

            var annotated = syntax as TypeSemanticsKoto;
            var (structure, waiting) = (type, this.withheldTypes);
            type = this.CompleteOrigins(type, annotated, syntax, scope, context);
            if (type is null && this.withheldTypes != waiting)
            {
                return structure; // An Origin that it omits (InputLoan) or names (FindOriginCandidate) is a withheld input's: so is this node.
            }

            if (OverHeight(type))
            {
                RestPendingOn(originDeclaration, syntax);
                return this.HeightChecked(syntax, type);
            }

            type = type is { Kind: BoundTypeKind.SemanticsApplication } && (!IsCallSlot(type, scope, context.Position) || this.IsItsTarget(type, scope, out _)) ? this.WithHead(type, scope) : type; // The layer's own Origin and obligations are formed above.
            FormedTypeRows.Add(syntax, this.formingBody);
            _ = withheld && type is { } rested ? Complete(syntax, rested) : this.PublishType(syntax, type); // A held Type here is a rested form, decided above in the premises it is formed in (`scope`: an override header's are not its node's).
            this.CompleteOriginDeclaration(originDeclaration);
            return HirTables.TypeOf(syntax);
        }
        finally
        {
            this.formingParts = parts;
            this.formingBody = saved;
            this.resolvingTypes.Remove(syntax);
            this.EndSite(frame);
        }
    }

    private BoundType? BindTypeStructure(Koto syntax, BindingScope scope, TypeBindingContext context)
    {
        switch (syntax)
        {
            case SyntaxFormKoto { Akind: KotoKind.InferredType } when
                scope.Owner is FunctionKoto { IsAnonymous: false, IsConstructor: false } function && HirTables.Symbol(function) is { ReceiverIndex: >= 0 } functionSymbol &&
                ReferenceEquals(function.Parameters[functionSymbol.ReceiverIndex].Type, syntax):
                // Bare self has a fixed shared receiver Type; the body supplies no inference.
                return this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [this.DeclarationSelf(HirTables.Symbol(functionSymbol.Scope.Owner)!)]);
            case SyntaxFormKoto { Akind: KotoKind.RootName } root when root.Operands.Length == 1 && UnwrapTypeSyntax(root.Operands[0]) is GenericsKoto rootedGeneric:
                var rootDefinition = this.TypeName(root, scope);
                var rootType = this.BindConstructedType(rootedGeneric, rootDefinition, scope, context);
                HirTables.WriteSymbol(root, rootDefinition);
                return rootType; // Its levels resolve with it (CompleteOrigins, CompleteRootedLevels).
            case GenericParameterKoto:
                return HirTables.Symbol(syntax)?.WholeType;
            case LengthParameterKoto:
                return BoundType.ISize;
            case OptionalTypeKoto optional:
                var payload = this.BindType(optional.Type, scope, context.Nested);
                return payload is null ? null : this.types.Intern(BoundTypeKind.Constructed, this.Library.Option, SemanticsKind.Owner, [payload]);
            case ParenthesizedTypeKoto parentheses:
                return this.BindType(parentheses.Type, scope, context);
            case TypeSemanticsKoto semantics:
                if (semantics.Type is not null)
                {
                    var transparent = TypeKoto.TransparentInner(semantics) is not null;
                    var innerContext = transparent ? context with { SuppressOuter = true } : context.Nested;
                    // A pair target is a projection, not a complete value type until its role is proved.
                    BoundType? inner;
                    if (!semantics.IsTransparentWrapper && semantics.SemanticsParameter is not null)
                    {
                        var targetSyntax = semantics.Type;
                        while (targetSyntax is ParenthesizedTypeKoto grouped)
                        {
                            targetSyntax = grouped.Type;
                        }

                        var target = this.TypeName(targetSyntax, scope);
                        if (target?.Kind == BindingSymbolKind.SemanticsTarget &&
                            targetSyntax is not TypeSemanticsKoto { HasOrigin: true })
                        {
                            inner = target.Type;
                            // Grouping preserves the projection's role (SPEC 8.1.1–8.1.2).
                            // An annotated target still needs ordinary complete-Type validation.
                            var groupedTarget = semantics.Type;
                            while (true)
                            {
                                HirTables.WriteSymbol(groupedTarget, target);
                                this.PublishType(groupedTarget, inner);
                                if (groupedTarget is not ParenthesizedTypeKoto targetParentheses)
                                {
                                    break;
                                }

                                groupedTarget = targetParentheses.Type;
                            }
                        }
                        else
                        {
                            inner = this.BindType(semantics.Type, scope, innerContext);
                        }

                        var mark = this.nameSteps.Count;
                        var parameter = this.PublishPath(this.ResolveName(semantics.SemanticsParameter, scope, syntax, LookupRole.TypeSemantics, 0), mark);
                        if (parameter?.Kind != BindingSymbolKind.SemanticsParameter)
                        {
                            return this.RecordFirst(syntax, BindingRequirement.InvalidTypeFormation); // SPEC 23.1.2: rests on the name's ambiguity where it stands at this node (PublishPath).
                        }

                        HirTables.WriteSymbol(syntax, parameter);
                        if (inner is null)
                        {
                            return null;
                        }

                        if (ReferenceEquals(inner.Symbol, parameter.Pair) && inner.Kind == BoundTypeKind.TargetProjection)
                        {
                            return parameter.Pair!.WholeType;
                        }

                        this.AddObligation(new(BindingObligationKind.TypeFormation, syntax, BindingDeadline.Definition, inner));
                        return this.PairApplication(parameter.Pair!, inner, null);
                    }

                    inner = this.BindType(semantics.Type, scope, innerContext);
                    if (inner is null)
                    {
                        return null;
                    }

                    if (transparent)
                    {
                        return inner;
                    }

                    var kind = semantics.SemanticsKind;
                    if (kind is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq)
                    {
                        // SPEC 8.7.3: the target must be an Object Target. Generic targets and a Contract's
                        // Self are proven from their premises at the definition deadline.
                        if (inner.IsProofDecided)
                        {
                            this.AddObligation(new(BindingObligationKind.TypeRole, syntax, BindingDeadline.Definition, inner));
                        }
                        else if (inner.Semantics != SemanticsKind.Owner || ReferenceEquals(inner, BoundType.Never))
                        {
                            return this.Record(syntax, BindingRequirement.InvalidTypeFormation, []);
                        }
                        else if (this.ClausesOpen)
                        {
                            // A Constraint's Type is judged once its scope's clauses are bound and the opt-outs published (VerifyEarlyObjectForms).
                            (this.earlyObjectForms ??= []).Add((syntax, inner));
                        }
                        else if (this.RenouncedObjectTarget(syntax, inner))
                        {
                            return null;
                        }
                    }

                    return this.types.Intern(BoundTypeKind.Semantics, null, kind, [inner]);
                }

                if (BoundType.Primitives.TryGetValue(semantics.Identifier, out var primitive))
                {
                    return primitive;
                }

                break;
            case TupleTypeKoto tuple:
                if (tuple.ElementNodes.Count == 0)
                {
                    return BoundType.Unit;
                }

                return this.BindTypeList(tuple.ElementNodes, scope, context.Nested, BoundTypeKind.Tuple);
            case FunctionTypeKoto function:
                return this.BindFunctionType(function, scope);
            case FixedArrayTypeKoto array:
                var element = this.BindType(array.ElementType, scope, context.Nested);
                var length = this.BindLength(array.Length, scope);
                if (length is null)
                {
                    return HirTables.State(array.Length) != BindingState.Resolved
                        ? this.CompleteDependent(array, array.Length) : this.Record(array, BindingRequirement.InvalidTypeFormation, []);
                }

                return element is null ? null : this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], length.IsConstant ? length.Value : 0, lengthExpression: length.IsConstant ? null : length);
        }

        return this.BindNamedType(syntax, scope, context);
    }

    // SPEC 23.1.2: where a Type use that selected nothing fails, at every Type position (BindNamedType, BindConstructedType), a Contract's
    // parent (BuildContract) and an alias target (SelectAliasTarget), read from the use's published lookup alone (NamePath; F's ruling
    // N1-13 B1, PLAN G1298), so every reader names one site whoever evaluated the walk: an Unresolved walk at its failing step when that
    // step is a qualifier of the path, as `S.Missing` of `S.Missing.X` and of `S.Missing.X<T>`, and a Refused walk at its refused step
    // there; else a generic at its Name (its arguments keep their own records); else the use, where an ambiguity or a qualification stop
    // keeps its own record. `recorded`: where the lookup recorded its failure (ResolvedPath.Recorded), which the miss reads.
    private Koto UnselectedTypeSite(Koto syntax, out Koto? recorded)
    {
        var use = UseNode(syntax);
        var path = this.PublishedPath(use, HirTables.LookupOf(use));
        recorded = path.Recorded;
        return path.End is PathEnd.Unresolved or PathEnd.Refused && StoppedAtQualifier(path.Use, syntax) ? path.Use
            : syntax is GenericsKoto generic ? generic.Identifier : syntax;
    }

    // SPEC 23.1.2: a withheld Type's inputs, each judged after the bodies: the associated projections it holds (their conformance) and their
    // applications to Origins (their formation). `uses`, `applied`: where the two lists stood when its binding began. A family's name with a list
    // (SPEC 8.5.4) has its verdict at the node that writes the list, which alone completes its Type (CompleteOrigins).
    private ReadOnlySpan<ProblemFact> ProjectionCauses(Koto syntax, int uses, int applied)
    {
        this.projectionCauses.Clear();
        for (; uses < this.projectionUses.Count; uses++)
        {
            Name(ListOf(this.projectionUses[uses].Use, out var writer) is null ? this.projectionUses[uses].Use : writer);
        }

        for (; applied < this.associatedApplications.Count; applied++)
        {
            Name(this.associatedApplications[applied].Use);
        }

        return CollectionsMarshal.AsSpan(this.projectionCauses);

        void Name(Koto use)
        {
            if (IsWithin(use, syntax))
            {
                this.projectionCauses.Add(this.Cause(use));
            }
        }
    }

    // SPEC 23.1.2: the part a written Type that formed no Type rests on: the site its lookup failed at (UnselectedTypeSite), else its first
    // failed written component (Koto.TypeComponent), else its first failed written Origin, else the declaration its Name selected, whose
    // own Type is missing.
    private Koto? UntypedPart(Koto syntax)
    {
        if (this.UnselectedTypeSite(syntax, out _) is var site && !ReferenceEquals(site, syntax) && this.ReadFailed(site))
        {
            return site;
        }

        for (var i = 0; i < syntax.TypeComponentCount; i++)
        {
            var part = syntax.TypeComponent(i);
            if (HirTables.TypeOf(part) is null && !this.ReadFailed(part))
            {
                part = this.UntypedPart(part) ?? part; // A parameter list or what a rooted path walked, of which its parts alone fail.
            }

            if (this.ReadFailed(part))
            {
                return part;
            }
        }

        if (syntax is TypeSemanticsKoto { OriginEntries.Items: var entries })
        {
            foreach (var entry in entries)
            {
                if (this.ReadFailed(entry.Value))
                {
                    return entry.Value;
                }
            }
        }

        return HirTables.Symbol(syntax)?.Declaration;
    }

    // The named Type a use's one lookup selected: the lookup published on the use (a requirement's, a qualifier's, a Contract parent's,
    // an Origin set's), else BindType's own, the use's first. Nothing here looks the name up again; a failed lookup's facts (a
    // qualification stop, an ambiguity) are the ones FailMissing explains.
    private BoundType? BindNamedType(Koto syntax, BindingScope scope, TypeBindingContext context)
    {
        var head = this.NamePath(syntax, scope);
        if (syntax is GenericsKoto generic)
        {
            return this.BindConstructedType(generic, head.Symbol, scope, context);
        }

        var symbol = head.Symbol;
        if (syntax is SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } path] } && head.End == PathEnd.Projection)
        {
            // SPEC 9.6: the `::` is a fact of the path's head (IsRooted), so the path below it is the projection.
            var type = this.BindType(path, scope, context);
            HirTables.WriteSymbol(syntax, HirTables.Symbol(UseNode(path)));
            return type;
        }

        if (syntax is MemberAccessKoto projection && head.End == PathEnd.Projection)
        {
            return this.BindAssociatedProjection(projection, scope, context, out var recorded) ?? this.FailMissing(syntax, scope, BindingRequirement.MissingType, null, recorded);
        }

        AssociatedSearch search = default;
        if (symbol is null && this.EnclosingContractSelf(scope) is { } contractSelf && syntax is TypeSemanticsKoto { Type: null } or IdentifierNameKoto)
        {
            var name = syntax is IdentifierNameKoto identifier ? identifier.IdentifierName : ((TypeSemanticsKoto)syntax).Identifier;
            symbol = this.FindAssociated(contractSelf, scope, name, null, syntax, out search);
        }

        if (symbol is null)
        {
            return this.FailTypeName(syntax, scope, search.MissRead);
        }

        HirTables.WriteSymbol(syntax, symbol);
        if (symbol.Kind is BindingSymbolKind.Container or BindingSymbolKind.SemanticsParameter || symbol.IsContract)
        {
            return this.Record(syntax, BindingRequirement.InvalidTypeFormation, []);
        }

        if (symbol.Kind == BindingSymbolKind.AssociatedType)
        {
            if (this.UnappliedFamily(syntax, symbol.Declaration))
            {
                return this.Record(syntax, BindingRequirement.InvalidAssociatedType, []);
            }

            var self = this.EnclosingContractSelf(scope);
            if (self is null)
            {
                return this.Record(syntax, BindingRequirement.InvalidAssociatedType, []);
            }

            symbol = this.FindAssociated(self, scope, symbol.Name, null, syntax, out search);
            if (symbol is null)
            {
                this.ReadIdentityLimit(syntax, scope, search.MissRead); // SPEC 8.3.3: a miss over cut rows is the limit's
                return null;
            }

            HirTables.WriteSymbol(syntax, symbol);
            this.projectionUses.Add((syntax, self, search.Reference!, false));
            return this.ApplyFamily(syntax, this.ProjectionIdentity(self, symbol, search.Reference!), scope) is { } applied ? this.NormalizedProjection(applied, scope) : null;
        }

        if (symbol.Kind == BindingSymbolKind.SemanticsTarget && !IsDirectObjectTarget(syntax))
        {
            // SPEC 8.1.1: a standalone use of the pair target needs the value-Type role. As the direct target
            // of an object form it needs the Object Target role instead, which that form's obligation proves.
            this.AddObligation(new(BindingObligationKind.TypeRole, syntax, BindingDeadline.Definition, symbol.Type));
        }

        if (symbol.Kind == BindingSymbolKind.TypeParameter || symbol.SelfOf is not null)
        {
            // A Type parameter is its own Type, a Contract's Self among them; a struct's or enum's Self is its declaration applied to its
            // own bindings (SPEC 9.1), the Type its symbol carries.
            return symbol.Type;
        }

        return symbol.Declaration is DeclarationContainerKoto or AliasKoto
            ? this.BindContainerReference(syntax, symbol, scope, context, [])
            : symbol.Type;
    }

    // A Type name that selected nothing, recorded where its walk failed: a base clause's component that an associated Type or an inherited
    // member would name (SPEC 6.2.2) relates that declaration (role 2); any other is a missing Name.
    private BoundType? FailTypeName(Koto syntax, BindingScope scope, IdentityClasses? read)
    {
        var site = this.UnselectedTypeSite(syntax, out var recorded);
        return recorded is null && InBaseHead(site) && this.IndirectBase(site, scope) is { } declared
            ? this.Record(site, BindingRequirement.InvalidTypeFormation, [new(ProblemFactKind.Related, this.FactSite(declared.Declaration), 2)])
            : this.FailMissing(site, scope, BindingRequirement.MissingType, read, recorded);
    }

    // What a base clause's refused component names, for its record alone: the associated Type of a written projection, the inherited member
    // or the associated Type that the short form means. No base's search asks this.
    private BindingSymbol? IndirectBase(Koto site, BindingScope scope)
    {
        if (site is not MemberAccessKoto member)
        {
            return null;
        }

        if (member.Right is ParenthesizedTypeKoto written)
        {
            return member.Parent is MemberAccessKoto { Right: var right } && TypeSpelling(right) is { } associated &&
                this.ProbePath(written.Type, scope, LookupRole.ContractReference, Omitted).Symbol is { IsContract: true } contract
                ? this.scopes[contract.Declaration].Types.GetValueOrDefault(associated) : null;
        }

        if (this.ProbePath(member.Left, scope, UseRow(UseNode(member.Left)), 0).Symbol is not { Declaration: StructKoto structure } left || TypeSpelling(member.Right) is not { } name ||
            MemberTypes(this.scopes[structure], name) is not null)
        {
            return null; // One that the struct declares itself is inaccessible (ReportUnavailableQualifier).
        }

        return this.InheritedDeclaration(structure, name, scope, LookupRole.Qualifier) ??
            (left.Named.Type is { } type ? this.SearchAssociatedUse(type, scope, name, null, member).Found : null);
    }

    private BoundType? BindConstructedType(GenericsKoto generic, BindingSymbol? definition, BindingScope scope, TypeBindingContext context)
    {
        var container = definition?.Declaration as DeclarationContainerKoto;
        if (definition is null || container is null or ContractKoto || generic.TypeArguments.Count != definition.GenericArity)
        {
            // A missing Name, a head that is no Type or a wrong arity (the symbol's own: a Self has none) forms no application (SPEC 9.5,
            // 9.7), and each is its own record.
            this.BindUnappliedArguments(generic, scope, context.Nested);
            return this.NamedAliasOf(generic) is not null ? this.BindContainerReference(generic, definition!, scope, context, []) // It has failed (AddTypeCandidates).
                : definition is null ? this.FailTypeName(generic, scope, null)
                : container is null or ContractKoto && definition.Declaration is not AliasKoto ? this.Record(generic, BindingRequirement.InvalidTypeFormation, [])
                : this.RecordArity(generic, definition, definition.GenericArity, generic.TypeArguments.Count);
        }

        PublishQualifier(generic.Identifier, definition); // A failed Type is bound again: its head keeps its binder's record (PLAN G2588).
        HirTables.WriteSymbol(generic, definition);
        var own = this.BindTypeList(generic.TypeArguments, scope, context.Nested, BoundTypeKind.Constructed, definition);
        if (own is { IsWrappingInteger: true })
        {
            // SPEC 3.1.1: Wrapping<T> over an integer Type is already the interned Scalar, and that argument satisfies the
            // declaration's only Constraint, so no container reference or obligation is formed.
            return this.PublishType(generic, own);
        }

        // SPEC 15.3.5: Loan<T> is formed only over a borrow Type (UnformedLoan): the occurrence's own failure, naming the argument it judged
        // (Related role 1, read by its adapter row; R7-E5 b2).
        if (own is not null && this.UnformedLoan(definition, own.Components))
        {
            return this.Record(generic, BindingRequirement.InvalidTypeFormation, [new(ProblemFactKind.Related, this.FactSite(generic.TypeArguments[0]), 1)]);
        }

        return own is null ? null : this.PublishType(generic, this.BindContainerReference(generic, definition, scope, context, (BoundType[])own.Components));
    }

    // SPEC 15.3.5 (PLAN G1831, G1830): whether `arguments` fail to form Loan<T> when `declaration` is Loan's: T has no borrow value's outer
    // Semantics (HasBorrowSemantics: ref, uniq, objref or objuniq, or a pair layer whose binder's admitted set lies within borrow, 8.3.4).
    // Read where a Loan Type is formed: a written occurrence (BindConstructedType) and an inferred construction's solved Type
    // (PublishSelected); its requirement is no clause of Loan<T> (SPEC 3.3), so no clause judge reads it.
    private bool UnformedLoan(BindingSymbol? declaration, IReadOnlyList<BoundType> arguments)
        => declaration?.LibraryDeclaration == KimiDeclarationId.Loan && arguments is [var borrowed] && !this.HasBorrowSemantics(borrowed);

    // SPEC 9.7, 23.1.2: explicit Type arguments resolve in the use-site context, whatever their head, so a head or arity that forms no
    // application (a Type's or a Contract reference's) never hides their own failures; only a formed application interns them.
    private void BindUnappliedArguments(GenericsKoto? written, BindingScope scope, TypeBindingContext context)
    {
        if (written is null)
        {
            return;
        }

        for (var i = 0; i < written.TypeArguments.Count; i++)
        {
            var argument = written.TypeArguments[i];
            this.BindType(argument, scope, context);
        }
    }

    private BoundType? BindTypeList(
        IReadOnlyList<Koto> elements,
        BindingScope scope,
        TypeBindingContext context,
        BoundTypeKind kind,
        BindingSymbol? symbol = null)
    {
        var buffer = this.RentTypes(elements.Count);
        try
        {
            var complete = true;
            for (var i = 0; i < elements.Count; i++)
            {
                var type = this.BindType(elements[i], scope, context);
                complete &= type is not null;
                buffer[i] = type!;
            }

            return complete ? this.types.Intern(kind, symbol, SemanticsKind.Owner, buffer.AsSpan(0, elements.Count)) : null;
        }
        finally
        {
            this.typeScratch.Return(buffer, clearArray: true);
        }
    }

    /// <summary>The `resolvingTypes` family's one accessor (DECISIONS BU-220): a pass family, BindType's cycle guard, the Type syntax whose
    /// BindType is on the stack, a `bool` row in the syntax's module's NodeColumns at its SyntaxId, set at BindType's start and reset in its
    /// finally. Its rows are the running pass's working state, all reset when no BindType runs, so the freeze releases them
    /// (NodeColumns.Freeze). Its members keep the names its readers use.</summary>
    private readonly struct ResolvingTypeRows(Binding binding)
    {
        // False when the syntax is already on the stack (a cycle), as HashSet.Add.
        internal bool Add(Koto syntax)
        {
            ref var row = ref HirTables.Of(syntax).Families.ResolvingTypes.Ref(syntax.SyntaxId, binding);
            if (row)
            {
                return false;
            }

            row = true;
            return true;
        }

        internal void Remove(Koto syntax) => HirTables.Of(syntax).Families.ResolvingTypes.Ref(syntax.SyntaxId, binding) = false;

        internal bool Contains(Koto syntax) => syntax.SyntaxOwner is { } table && HirTables.In(table).Families.ResolvingTypes.Get(syntax.SyntaxId, binding);
    }

    /// <summary>The `formedTypes` family's one accessor (DECISIONS BU-220, R7-M80; PLAN G1278, SPEC 9.7, 9.7.1, 12.4): a kept family, the
    /// frame a node formed its Type in. A FormationFrame row (None: no row) in the node's module's NodeColumns at its SyntaxId, written by
    /// each producer where it completes the node's Type, from the frame it forms the node in (formingBody): BindType's completion of a
    /// written occurrence (a `Self`, an alias and a Type parameter included) and of a rooted name's operand; EnumQualifierType, for a Case
    /// or construction qualifier that writes its own list or is its declaration's `Self`; ConstructionTargetType, for a qualifier with no
    /// own parameters, whose path forms the whole Type; BindContractReference, at each node of a written Contract reference it completes;
    /// and the Dictionary literal's binder. A pass's reset empties its modules' rows (Empty), which its binders write again, so a row is
    /// its node's in the latest pass over its module: a writer's decision reads the resolved declaration (ConstructionTargetType's own
    /// parameters, the binder a qualifier's symbol selects), which an edit can change under an unchanged node. A node of another pass's
    /// module (the frozen library's) keeps its row, and a renumbering moves it; read only with the node's Type. A node that takes its Type
    /// from an expected Type, an inference or another node never has one. Read by ValidateConstraintUses' site test (ConstrainedType,
    /// presence only): a constructed Type with clauses is judged at the node that forms it, and every other node carries it. The frame is
    /// read by ValidateOriginRelations' root walk (a written Type formed in a declaration frame is the declaration judge's) and by
    /// FormNestedResult (it forms the rows of a written nested result with a Body row; a result with no row is neither's). Invariant (not
    /// checked): a body's node is first formed by its body's binder, so its row is Body, as its BoundOrigin.Body is that body; a producer
    /// reached first from a pass-level validator is a broken contract, under which the root walk would take that body's node as a root and
    /// FormNestedResult would skip it.</summary>
    private static class FormedTypeRows
    {
        internal static void Add(Koto node, ExecutableBody frame)
            => HirTables.Of(node).Families.FormedTypes.Ref(node.SyntaxId) = frame.IsBody ? FormationFrame.Body : FormationFrame.Declaration;

        internal static FormationFrame Frame(Koto node) => node.SyntaxOwner is { } table ? HirTables.In(table).Families.FormedTypes.Get(node.SyntaxId) : FormationFrame.None;

        internal static bool Contains(Koto node) => Frame(node) != FormationFrame.None;

        // Whether a row's Type states its node's whole syntax: every row but a Dictionary literal's, whose entries are values.
        internal static bool CoversSyntax(Koto node) => node is not DictionaryLiteralKoto && Contains(node);

        // The pass reset's step (ResetPass), over the running pass's modules.
        internal static void Empty(BindingPass pass)
        {
            for (var i = 0; i < pass.Count; i++)
            {
                HirTables.In(pass[i].Syntax).Families.FormedTypes.Empty();
            }
        }
    }
}
