// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // RetainsBorrow's path: each container entered, its entry step and the last step that read it (a cut or a hit; 0: none).
    private readonly List<(BindingSymbol Symbol, uint Entry, uint Read)> borrowPath = new();

    // The sites in local annotations whose declarations have not formed their rows yet (SPEC 15.6.1, 15.4.4; R7-O2 A4-L, PLAN G2995).
    // - Contract: FormAtSite, the one door of the rows a written Type owes at its own site, appends each site inside a local's annotation, with
    //   the local and what forms its rows, in place of forming them; that local's declaration (RetainLocalWellFormedness) forms the rows at
    //   its own sites, its only input, and removes them. A declaration nested in an initializer forms and removes its own first.
    // - Invariants: a site appears once per completion of its node and per member that forms rows there; no reader but the declaration's step;
    //   ResetPass clears it, so an entry a demand completed for a declaration that did not bind outlives no pass.
    private readonly List<(VariableKoto Local, Koto Site, Action<Binding, BoundType, Koto> Form)> localSites = new();

    // The layers whose rows wait for clause binding to end (SPEC 15.6.1, 15.6.5; DECISIONS R7-M348).
    // - Contract: RetainLayerOutlives, while clauses are open (ClausesOpen), appends its layer here in place of forming the rows (no
    //   Condition is formed from an admitted set whose clauses are not all bound, PairSlotCondition), with the body it is formed in
    //   (formingBody); FormDeferredLayers forms them, in order, each in its body, where the clauses' Types are published (PublishStatedTypes:
    //   before PublishFormations and after each rank of BindBodyFunctionConstraints): the same formation moved in time, never in site (its body is carried).
    // - Invariants: a selection query appends none (querying); ResetPass clears it.
    // - Removal: at R7-D2 d3 with clausesBindable (COMPILER_ARCHITECTURE ledger, R7-N2d's): a clause bound on demand forms its rows at once
    //   or at its own end.
    private readonly List<(BoundType Type, Koto Use, OriginDischarge Discharge, ExecutableBody Body)> deferredLayers = new();

    private uint borrowStep; // RetainsBorrow's composite visits in its query, from 1.

    internal BoundType SelfType(BindingSymbol symbol)
    {
        // A Self symbol carries its Type (SPEC 9.1: `S<Slot(0), ...>` or the Contract's Self parameter); no Type is headed by it.
        if (symbol.SelfOf is not null)
        {
            return symbol.Type!;
        }

        var schema = symbol.Schema!;
        var types = this.RentTypes(schema.GenericSlots.Count);
        var origins = this.originScratch.Rent(schema.Origins.Count);
        try
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                var slot = schema.GenericSlots[i];
                // An invalid nominal length header is diagnosed by BindSchemas; its recovery Type must still be complete.
                types[i] = slot.Kind == GenericSlotKind.Length ? BoundType.Never : slot.Symbol.WholeType!;
            }

            for (var i = 0; i < schema.Origins.Count; i++)
            {
                origins[i] = schema.Origins[i].Origin;
            }

            if (schema.GenericSlots.Count == 0 && schema.Origins.Count == 0)
            {
                return symbol.Type!;
            }

            return this.types.Intern(schema.GenericSlots.Count == 0 ? BoundTypeKind.Nominal : BoundTypeKind.Constructed, symbol, SemanticsKind.Owner, types.AsSpan(0, schema.GenericSlots.Count), originArguments: origins.AsSpan(0, schema.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(types, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // Whether an Origin expression names an atom, itself or through a meet's operands.
    private static bool ContainsOrigin(BoundOrigin expression, BoundOrigin atom)
    {
        if (ReferenceEquals(expression, atom))
        {
            return true;
        }

        for (var i = 0; i < expression.Operands.Count; i++)
        {
            if (ContainsOrigin(expression.Operands[i], atom))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 3.3.2, 15.3.1, 8.5.1: whether a slot binding has a target in the denoted Type: an unbound Slice, or an owner Type whose schema has
    // one Origin, not yet bound. No other Type (a borrow, raw, pair or object layer, a Type parameter, a Tuple, a Function) has one.
    private static bool HasOpenSlot(BoundType type) => type.Kind == BoundTypeKind.Slice ? type.Origin is null
        : type is { Semantics: SemanticsKind.Owner, Symbol.Schema.Origins.Count: 1 } && (type.OriginArguments.Count == 0 || type.OriginArguments[0] is null);

    // SPEC 15.3.1, 15.6.1: whether `type` is a layer whose outer Origin is its own: a borrow, a Slice or a SemanticsApplication. The one
    // kind test of the Origin branch (CompleteOrigins) and of a layer's rows (RetainLayerOutlives).
    private static bool IsOriginLayer(BoundType type) => IsBorrow(type.Semantics) || type.Kind is BoundTypeKind.Slice or BoundTypeKind.SemanticsApplication;

    // Whether a written Origin atom is the spelling `static`, parentheses aside (SPEC 15.2.3), never a name whose Origin is `static`.
    private static bool SpellsStatic(TypeSemanticsKoto annotation)
        => (annotation.OriginExpression is { } expression ? (KotoHelper.UnwrapParentheses(expression) as IdentifierNameKoto)?.IdentifierName : annotation.OriginName) == "static";

    // Whether the written Type `use`, through its parentheses, qualifies a longer path.
    private static bool QualifiesPath(Koto use)
    {
        while (use.Parent is ParenthesizedTypeKoto outer)
        {
            use = outer;
        }

        return use.Parent is MemberAccessKoto path && ReferenceEquals(path.Left, use);
    }

    // SPEC 15.6.1: whether the written Type `use` of a body stands in an expression, whose nodes each owe what they form, and in no signature's
    // part and no local's annotation, which the signature and the declaration form whole.
    private static bool StandsInExpression(Koto use, in TypeBindingContext context)
        => context.Position is not (TypePosition.Parameter or TypePosition.Result) && AnnotatedLocal(use) is null;

    // The local whose annotation, not its initializer, holds the written Type `use`, a nested signature's included.
    private static VariableKoto? AnnotatedLocal(Koto use)
        => OriginOwner(use) is VariableKoto { TypeKoto: { } annotation } local and not PropertyKoto && IsWithin(use, annotation) ? local : null;

    // SPEC 15.3.5, Phantom Origins' last sentence (PLAN G2278): a virtual slot is no storage and does not by itself remove a Phantom slot's
    // invariance, so a join at Virtual into a Phantom slot (OriginParameter.Phantom, GenericSlot.Phantom) is none, its variance and its
    // occurrence alike. The Fields' walk alone writes what Phantom reads, before the virtuals in each visit, so a slot that storage reaches
    // later is joined at that later visit (monotone).
    private static bool JoinsAt(StoragePosition position, bool phantom) => position != StoragePosition.Virtual || !phantom;

    // What an occurrence below `layers` joins into the slot it names (PositionLayers): a way to it, or that a signature or a raw layer names it.
    private static PositionLayers ToSlot(PositionLayers layers)
        => (layers & ~PositionLayers.Exclusive) == PositionLayers.None ? layers | PositionLayers.Inline : layers;

    // A slot's facts once every way to it is known (SolveSlotProperties' phase 1): where neither a way nor a signature names it, no Field shows it
    // to be stored, and it stands where the value stands.
    private static PositionLayers Unshown(PositionLayers slot)
        => (slot & ~PositionLayers.Named) == PositionLayers.None ? slot | PositionLayers.Inline : slot;

    // Joins what stands at an occurrence of an Origin into each slot it names (AccumulateLayers).
    private static void AddLayers(BoundOrigin origin, DeclarationSchema schema, PositionLayers layers, ref bool changed)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            AddLayers(origin.Operands[i], schema, layers, ref changed);
        }

        for (var i = 0; i < schema.Origins.Count; i++)
        {
            if (schema.Origins[i] is var slot && ReferenceEquals(slot.Origin, origin) && (ToSlot(layers) & ~slot.Layers) != 0)
            {
                slot.Layers |= ToSlot(layers);
                changed = true;
            }
        }
    }

    private BoundType WithOrigins(BoundType type, BoundOrigin? origin, ReadOnlySpan<BoundOrigin> arguments)
        => type.Kind == BoundTypeKind.SemanticsAdaptation ? this.TransformFamily(type, FamilyTransform.Origin, origin)!
            : this.types.Rebuild(type, (BoundType[])type.Components, origin, arguments);

    private BoundType? CompleteOrigins(BoundType type, TypeSemanticsKoto? annotation, Koto use, BindingScope scope, TypeBindingContext context)
    {
        var bindingSet = annotation?.BindingSetName is not null;
        var written = annotation is { HasOrigin: true } && !bindingSet;
        if (bindingSet)
        {
            if (type.Symbol?.Schema is not { Origins.Count: > 0 })
            {
                return this.Record(use, BindingFailure.InvalidOrigin, []);
            }

            HirTables.WriteState(annotation!.OriginExpression!, BindingState.Resolved);
            context = context with { SuppressOuter = false };
        }

        // SPEC 3.3.2, 15.3.1, 8.5.1: a slot binding targets the one open schema slot of the Type its name denotes; any other Type gives it no
        // target. Its written atom is bound first, its failure being its own (SPEC 23.1.2).
        if (written && annotation!.IsSlotBinding && !HasOpenSlot(type))
        {
            _ = this.WrittenOrigin(annotation, use, scope);
            return this.Record(use, BindingFailure.InvalidOrigin, []);
        }

        // A written Type parameter here is a pair binder's layer or carries Origin arguments: a slot binding's target is decided above.
        if (IsOriginLayer(type) || (type.Kind == BoundTypeKind.Parameter && written))
        {
            if (annotation?.OriginArguments is not null)
            {
                return this.Record(use, BindingFailure.InvalidOrigin, []);
            }

            var origin = written ? this.WrittenOrigin(annotation!, use, scope) : type.Origin;
            if (written && type.Kind == BoundTypeKind.Parameter)
            {
                this.AddObligation(new(BindingObligationKind.TypeFormation, use, BindingDeadline.Definition, type));
            }

            if (origin is null && !written && !context.SuppressOuter)
            {
                if (type.Kind == BoundTypeKind.SemanticsApplication && !context.Direct && context.Position is not (TypePosition.Local or TypePosition.Result) &&
                    !(context is { Position: TypePosition.AdaptationTarget, Owner: ConversionKoto conversion } && SuppliesOrigin(use, -1, conversion)))
                {
                    // Definition proof must show this position needs no borrow Origin. A Local, a Result and a conversion that supplies the
                    // Origin complete it by their rows (SPEC 15.4.2; 8.1.2: `s/U` follows the position rules symbolically).
                    return type;
                }

                var condition = type.Kind == BoundTypeKind.SemanticsApplication ? type.Symbol : null;
                var mayBeExclusive = IsExclusive(type.Semantics) || (condition?.WholeType is { } whole &&
                    !this.HasSemanticsRole(whole, SemanticsMask.Owner | SemanticsMask.Ref | SemanticsMask.ObjRef | SemanticsMask.Obj | SemanticsMask.Rc | SemanticsMask.Arc | SemanticsMask.Raw, scope));
                origin = this.OmittedOrigin(use, scope, type.Kind == BoundTypeKind.Slice ? context with { Direct = false } : context, mayBeExclusive, type.Kind == BoundTypeKind.Slice ? 0 : -1, condition);
                if (type.Kind == BoundTypeKind.SemanticsApplication && origin?.Kind == OriginKind.Input && context.Direct)
                {
                    origin.BorrowCondition = type.Symbol;
                }
            }

            if (origin is null && (written || !context.SuppressOuter))
            {
                return null;
            }

            // SPEC 15.2.3: the one check on an Origin `static` in a Type: an exclusive layer whose own annotation spells `during static`, at
            // its own node. A pair layer, and a layer whose Origin is `static` by a name, a rule or a substitution, is valid: no value of
            // it exists.
            if (written && IsExclusive(type.Semantics) && SpellsStatic(annotation!))
            {
                return this.Record(use, BindingFailure.InvalidOrigin, []);
            }

            var supplied = !ReferenceEquals(origin, type.Origin);
            if (supplied)
            {
                type = this.WithOrigins(type, origin, (BoundOrigin[])type.OriginArguments);
            }

            // A conditional pair slot exists only in admitted borrow cases. Its payload keeps its own Origins
            // in every case, but value/object cases impose no outlives relation to an inactive outer slot. A nested signature's input (an
            // anonymous function's or a Function Type's parameter) forms none: its well-formedness is a premise of that signature (R2) and
            // an obligation of each call (RequireInputPremises), never a relation of the body it is written in (SPEC 15.3.4, 15.6.1).
            // A transparent wrapper returns its inner node's Type, whose well-formedness that node formed: it forms the relation only
            // when it supplies the outer Origin itself (SPEC 23.1.2: one requirement, one record), and a layer whose wrapper supplies its
            // outer Origin (none written, SuppressOuter) has none to relate. This is the one site rule of a layer's rows (PLAN G412);
            // when they are formed is FormAtSite's.
            if (origin is not null && (supplied || TypeKoto.TransparentInner(use) is null) &&
                context is not { Position: TypePosition.Parameter, Owner: FunctionKoto { IsAnonymous: true } or FunctionTypeKoto })
            {
                // SPEC 8.1.2, 15.6.4: a direct borrowed input of a struct, or a pair layer whose outer slot is active only for a borrow
                // binding, guarantees its own stored Origins outlive the borrow: each call judges them as the instantiated input's
                // well-formedness (RequireInputPremises), whether its argument is a Borrow formed there or an existing reference.
                var callBorrows = context is { Position: TypePosition.Parameter, Direct: true, Owner: FunctionKoto function } &&
                    origin is { Kind: OriginKind.Input } && ReferenceEquals(origin.Binder, function) && origin.Slot == context.Slot &&
                    (AdtDef.IsStruct(type.SafeReferent) || TryPairLayer(type, out _, out _));
                Action<Binding, BoundType, Koto> form = callBorrows
                    ? static (binding, layer, site) => binding.RetainLayerOutlives(layer, site, OriginDischarge.CallBorrows)
                    : static (binding, layer, site) => binding.RetainLayerOutlives(layer, site, OriginDischarge.Judgment);
                this.FormAtSite(type, use, form);
            }
        }
        else if (type is { IsPointer: true })
        {
            // SPEC 5.7: a raw layer states the Origin its `during` writes (WrittenRawOrigin) or none, and forms no borrow Origin.
            if (written)
            {
                if (this.WrittenRawOrigin(annotation!, use) is not { } raw)
                {
                    return null;
                }

                type = this.types.Pointer(type.Components[0], raw);
            }
        }
        else
        {
            var target = type;
            var objectLayer = type.Kind == BoundTypeKind.Semantics && type.Semantics is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc;
            if (objectLayer)
            {
                target = type.Components[0];
            }

            var schema = target.Symbol?.Schema;
            var count = schema?.Origins.Count ?? 0;

            // SPEC 15.3.1: braces never apply Origins. A trailing during binds the only slot of a one-slot schema (the target decided
            // above); it adds no borrow layer.
            if (written && annotation!.OriginArguments is not null)
            {
                return this.Record(use, BindingFailure.InvalidOrigin, []);
            }

            var completes = count != 0 && (written || (!context.SuppressOuter && (target.OriginArguments.Count != count || target.OriginArguments.Contains(null!))));
            if (completes)
            {
                var arguments = this.originScratch.Rent(count);
                Array.Clear(arguments, 0, count);
                try
                {
                    for (var i = 0; i < target.OriginArguments.Count; i++)
                    {
                        arguments[i] = target.OriginArguments[i];
                    }

                    if (written)
                    {
                        var slot = this.WrittenOrigin(annotation!, use, scope);
                        if (slot is null)
                        {
                            return null;
                        }

                        arguments[0] = slot;
                    }

                    for (var i = 0; i < count; i++)
                    {
                        if (arguments[i] is not null)
                        {
                            continue;
                        }

                        var bound = this.OmittedOrigin(use, scope, context with { Direct = false }, exclusive: false, i);
                        if (bound is null)
                        {
                            return null;
                        }

                        arguments[i] = bound;
                    }

                    target = this.WithOrigins(target, target.Origin, arguments.AsSpan(0, count));
                    type = objectLayer ? this.types.Rebuild(type, [target], type.Origin, []) : target;
                }
                finally
                {
                    this.originScratch.Return(arguments, clearArray: true);
                }
            }

            // SPEC 6.1.3, 15.3.3, 15.6.1: a written Type in a body's expression (a Type argument, a conversion's or a test's target) is
            // formed here, once: by the node that binds its Origins, else, where a qualifier gave them, by the path's node, not by its
            // transparent wrapper or object layer. A path's qualifier is a part of what the path forms, which its use states (a path's
            // Type, above; a construction, FormCallClauses; a member's, TypeSideMember; a projection's subject). A projection or a family's
            // application owes at its own node, wherever it stands, what it resolves to (OweResolved). A local's annotation and a nested
            // signature's result are formed whole by their own entries (AddTypeClauseObligations), over the resolved Type, which holds no
            // argument of a subject that a projection drops, and a signature's input is its premise.
            if ((completes || (!objectLayer && TypeKoto.TransparentInner(use) is null)) && !QualifiesPath(use) &&
                StandsInExpression(use, context))
            {
                if (context.Projected)
                {
                    this.FormProjectedClauses(target, use);
                }
                else
                {
                    this.FormWrittenClauses(target, use);
                }
            }
        }

        // Transparent syntax must expose the same completed type as its normalized owner.
        for (var node = use; TypeKoto.TransparentInner(node) is { } inner; node = inner)
        {
            Complete(inner, type);
        }

        return type;
    }

    // SPEC 15.6.1: the well-formedness of the completed layer `type` at `use`, a borrow, Slice or SemanticsApplication layer with an outer
    // Origin and a component, its outer slot active (InactiveOuterOrigin): each Origin its component stores outlives that Origin
    // (RetainInnerOutlives), in the cases its pair slot exists (PairSlotCondition), discharged as the caller's position takes it. The one
    // formation of a layer's rows: at the layer's binding (CompleteOrigins), or for a local's annotation at its declaration
    // (RetainLocalWellFormedness); a layer completed while clauses are open, right after them (FormDeferredLayers).
    private void RetainLayerOutlives(BoundType type, Koto use, OriginDischarge discharge)
    {
        if (this.ClausesOpen)
        {
            Debug.Assert(!this.querying, "A selection query defers no layer (querying; InternalInvariant; PLAN G2945).");
            this.deferredLayers.Add((type, use, discharge, this.formingBody)); // Removed at R7-D2 d3 with clausesBindable (deferredLayers).
            return;
        }

        if (IsOriginLayer(type) && type.Origin is { } origin &&
            type.Components.Count != 0 && !this.InactiveOuterOrigin(type, this, use, use, default))
        {
            // A written Type's own layer at its use, in no comparison (default), as its retention below.
            var formation = new UseScope(use);
            this.RetainInnerOutlives(type.Components[0], origin, ref formation, discharge, RequiredCondition(this.PairSlotCondition(type, ref formation, default)));
        }
    }

    // The rows of the layers completed while clauses were open (deferredLayers), each in the body it was completed in and over the Type as the
    // declaration owes it (OwedType), as the clause's premise is (PublishStatedTypes).
    private void FormDeferredLayers()
    {
        for (var i = 0; i < this.deferredLayers.Count; i++)
        {
            var (type, use, discharge, body) = this.deferredLayers[i];
            var saved = this.EnterBody(body);
            try
            {
                this.RetainLayerOutlives(this.OwedType(type, use), use, discharge);
            }
            finally
            {
                this.formingBody = saved;
            }
        }

        this.deferredLayers.Clear();
    }

    // SPEC 15.4.4, 15.6.1: the rows that the written Type `type` owes at its own site `site` (a layer's, a projection's subject's and its
    // evidence's, a nested signature's result's, a family application's), formed by `form`: at once, or, inside a local's annotation, by the
    // local's declaration over the Type it resolves (localSites). The declaration moves the time of formation, never its site: until it is
    // complete an omitted Origin of the annotation is an open slot, which may complete as a nested signature's own per-call Origin, foreign to
    // the body and no part of what the signature stores (PLAN G2995).
    private void FormAtSite(BoundType type, Koto site, Action<Binding, BoundType, Koto> form)
    {
        if (AnnotatedLocal(site) is { } local)
        {
            this.localSites.Add((local, site, form));
        }
        else
        {
            form(this, type, site);
        }
    }

    // SPEC 15.6.1, 15.4.4 (R7-O2 A4-L): the rows of `local`'s annotation's sites, formed by its declaration (BindVariableCore, after
    // InferLocalOrigins and before FixDeclaredRegions, which reads them as bounds of its region slots) at each site FormAtSite published for
    // it (localSites, its only input, which it removes), over that node's Type as the declaration left it (`HirTables.TypeOf(node)`, an omitted slot
    // the local's region slot). A site that formed keeps its rows when the annotation as a whole fails (SPEC 23.1.2).
    private void RetainLocalWellFormedness(VariableKoto local)
    {
        var kept = 0;
        for (var i = 0; i < this.localSites.Count; i++)
        {
            var (owner, site, form) = this.localSites[i];
            if (!ReferenceEquals(owner, local))
            {
                this.localSites[kept++] = (owner, site, form);
            }
            else if (HirTables.TypeOf(site) is { } type)
            {
                form(this, type, site);
            }
        }

        this.localSites.RemoveRange(kept, this.localSites.Count - kept);
    }

    // The one binding of a written Origin atom: its expression, or the name it was written as. Null when the atom failed (its own record).
    private BoundOrigin? WrittenOrigin(TypeSemanticsKoto annotation, Koto use, BindingScope scope)
        => annotation.OriginExpression is { } expression ? this.BindOrigin(expression, scope) : this.BindOriginName(annotation.OriginName!, use, scope, out _);

    // SPEC 15.6.1: each relation is the well-formedness of the Type occurrence `use` (WellFormed), never a fit of a value: every Origin
    // of OwnedOrigins(inner) (SPEC 15.2.3; StoredOrigins, a held Function Type's fixed Origins included) outlives `outer`, its own
    // stored Type the row's Type. `discharge` applies to the Origins stored directly in `inner`; those of its parts are judged, an abstract
    // Type's owned atom among them (PLAN G2134); CollectDeclarationRows consumes its row in a held declaration site. `condition` is the
    // Semantics case in which `outer` stores `inner`; a stored slot is stored only in its binder's borrow cases (RequiredCondition of its
    // item's Case, SPEC 15.6.5). The layers below one written layer share its use's scope; a written Type's retention is in no comparison
    // (default). A revisit would form the same rows, which the obligation list keeps once (DECISIONS BU-19). An unresolved projection is
    // one Origin here (its owned atom), whose row RetainRow takes.
    private void RetainInnerOutlives(BoundType inner, BoundOrigin outer, ref UseScope use, OriginDischarge discharge = OriginDischarge.Judgment, BorrowPattern condition = default)
    {
        foreach (var stored in new StoredOrigins(this, inner, ref use, default))
        {
            var row = stored.Direct ? discharge : OriginDischarge.Judgment;
            if (stored.Origin is { } longer)
            {
                this.RetainRow(new(BindingObligationKind.OriginOutlives, use.Use, BindingDeadline.BodyOrigins, stored.Type, longer, outer, WellFormed: true, Discharge: row) { Cases = new(condition | RequiredCondition(stored.Case)), Stated = true });
            }
        }
    }

    // One row of a written layer, `row`, unless it holds by itself. A projection's atom (OwnedOrigin) is an end like a Type parameter's,
    // whatever the other end is, a region included (PLAN G2422); AddObligation reads it at the row's use.
    private void RetainRow(in BindingObligation row)
    {
        if (!HeldAlone(row.Longer!, row.Shorter!))
        {
            this.AddObligation(row);
        }
    }

    // SPEC 15.2.3, 8.2.3 (PLAN G2414): whether every Origin that `projection` names is fixed in the forming body (FixedIn). Only then does a premise
    // state the projection's atom in the terms of the body, so its row keeps it whole; otherwise the row is its parts' (AddObligation).
    private bool FixedNodes(BoundType projection)
    {
        foreach (var origin in this.SummaryOf(projection).Nodes)
        {
            if (!FixedIn(origin, this.formingBody))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.2.3, 15.2.3 (PLAN G2414): `origin`, an end that a call's solve forms a value of at `use`, with each projection's atom in it, itself
    // or a meet's operand, read there: the atom of the projection read there (RegionValuesAt) where that names Origins fixed in the forming
    // body alone, the only ones a premise states it over; else the meet of its parts (AtomParts), each read so, which it outlives in every
    // Semantics case. So no region of the body lies inside an atom of a value, whose readers would miss it. Asked while the body forms alone
    // (FixedIn): a later reader images an atom and never splits it (RegionValueAtUse). A row is split by its cases (AddAtomRow).
    private BoundOrigin AtomsAtUse(BoundOrigin origin, Koto use)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new AtomAtUseImage(this, use);
            return this.MeetImage(origin, ref image, out _);
        }

        if (origin.Projection is not { } projection)
        {
            return origin;
        }

        projection = this.RegionValuesAt(projection, use);
        if (this.FixedNodes(projection))
        {
            return this.ProjectionAtom(projection);
        }

        var (read, at) = (BoundOrigin.Static, new UseScope(use));
        foreach (var part in new AtomParts(this, projection, ref at))
        {
            read = part.Origin is { } stored ? this.Meet(read, this.AtomsAtUse(stored, use)) : read;
        }

        return read;
    }

    private readonly struct AtomAtUseImage(Binding binding, Koto use) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.AtomsAtUse(atom, use);
    }

    // SPEC 15.2.3's forward implication (PLAN G2264): the rows that imply `row`, over the atom of `projection`: each of its parts (AtomParts)
    // outlives the row's other end, in its own Semantics cases. A projection among those is one atom again (RetainRow). A part is
    // discharged as its row is, but for a direct input's: a call judges the Origins stored directly there alone (RetainInnerOutlives), the
    // projection's Origin arguments.
    private void RetainParts(in BindingObligation row, BoundType projection)
    {
        var use = new UseScope(row.Use);
        var discharge = row.Discharge == OriginDischarge.CallBorrows ? OriginDischarge.Judgment : row.Discharge;
        foreach (var part in new AtomParts(this, projection, ref use))
        {
            if (part.Direct)
            {
                this.RetainRow(row with { Type = projection, Longer = part.Origin });
            }
            else if (part.Origin is { } longer)
            {
                this.RetainRow(row with { Type = part.Type, Longer = longer, Discharge = discharge, Cases = row.Cases.And(new(RequiredCondition(part.Case))) });
            }
        }
    }

    // SPEC 15.2.3's forward implication (PLAN G2264; owner O-877 3 (A); G2421): whether a formation's rows make the atom of `projection`
    // outlive `shorter` at `use` by its parts (AtomParts), the parts the body's rows take for the atom's row (RetainParts): each part
    // outlives `shorter` by the formation's leaf, which takes a projection part through this walk again. Never in reverse: a part's relation
    // does not follow from the atom's.
    private bool PartsOutlive(BoundType projection, BoundOrigin shorter, Koto use, BorrowPattern condition, FormationLeaf leaf)
    {
        var at = new UseScope(use);
        foreach (var part in new AtomParts(this, projection, ref at))
        {
            if (part.Origin is { } origin && !leaf.Holds(origin, shorter, condition | RequiredCondition(part.Case)))
            {
                return false;
            }
        }

        return true;
    }

    // One query of the slot fixed point's visit of a declared Type: each distinct part once per polarity and position (visitedParts'
    // state, one bit per polarity and StoragePosition). A part met again in a state repeats its joins, duplicates only; a join
    // a revisit would have made after this visit changed a slot the part reads is made when the declaration is visited again (its
    // self-edge, CollectSlotEdges, queues it as its own dependent), so the least fixed point is the same (DECISIONS BU-19, PLAN G309).
    // `position` is where the declaration holds the Type. Whether a join changed the schema.
    private bool AccumulateSlots(BoundType type, DeclarationSchema schema, int polarity, StoragePosition position)
    {
        var changed = false;
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.SlotLayer(type, schema, polarity, position, position, ref changed);
            this.SlotPropertyPart(type, schema, polarity, position, ref changed, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        return changed;
    }

    // What a layer of its own puts at the positions of a Type's target (PositionLayers), and at its own what it is alone: Exclusive where the value
    // owns what a raw layer points to (SPEC 5.7), which no safe layer shows, or where it is written through in some case, else a shared one (SPEC
    // 15.6.2: `rc` and `arc` too). A raw layer that owns nothing puts nothing: what stands behind it is its unsafe body's.
    private PositionLayers LayersOf(BoundType type)
    {
        const SemanticsMask shared = SemanticsMask.Ref | SemanticsMask.ObjRef | SemanticsMask.Rc | SemanticsMask.Arc;
        if (type.IsPointer && StepOf(type) == HoldStep.Own)
        {
            return PositionLayers.Exclusive;
        }

        var semantics = TryPairLayer(type, out _, out _) ? this.LayerAdmitted(type) : type.Semantics.ToMask() & (shared | SemanticsMask.Uniq | SemanticsMask.ObjUniq);
        return (semantics & ~shared) != 0 || (type.IsPairLayer && semantics == SemanticsMask.None) ? PositionLayers.Exclusive | PositionLayers.BelowExclusive
            : semantics != SemanticsMask.None || type.Kind == BoundTypeKind.Slice ? PositionLayers.BelowShared : PositionLayers.None;
    }

    // SPEC 15.6.4 (PLAN G3008): one stored Type's visit of the slot fixed point for each slot's Layers, a walk beside the variance's over stored
    // content: a virtual slot is no storage, and a callable's signature stores nothing, so what it names has Signature alone, whatever stands
    // above the callable, with Gives once every other fact is final, and what a raw layer that owns nothing points to has Named alone. Each distinct part once per state of what stands above it.
    // A slot of a nested declaration is read as it stands, one without a fact not at all: it only gains, and its consumers are visited again.
    private bool AccumulateLayers(BoundType type, DeclarationSchema schema)
    {
        var changed = false;
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.LayersPart(type, schema, PositionLayers.None, ref changed, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        return changed;
    }

    private void LayersPart(BoundType type, DeclarationSchema schema, PositionLayers above, ref bool changed, uint query)
    {
        if ((above & Signed) != 0 && (above & ~Signed) != 0)
        {
            this.LayersPart(type, schema, above & Signed, ref changed, query); // A nested declaration both stores the slot and names it so.
            above &= ~(Signed | PositionLayers.Named);
        }

        var state = above switch
        {
            PositionLayers.None => 0,
            PositionLayers.Exclusive => 1,
            PositionLayers.BelowShared => 2,
            PositionLayers.BelowShared | PositionLayers.Exclusive => 3,
            PositionLayers.BelowExclusive | PositionLayers.Exclusive => 4,
            PositionLayers.Named => 5,
            PositionLayers.Signature => 6,
            Signed => 7,
            _ => throw new UnreachableException(),
        };
        if (!type.CarriesOriginOrSlot || !this.FirstVisit(type, query, (byte)(1 << state)))
        {
            return;
        }

        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                if (schema.GenericSlots[i] is var slot && ReferenceEquals(slot.Symbol, type.Symbol) && (ToSlot(above) & ~slot.Layers) != 0)
                {
                    slot.Layers |= ToSlot(above);
                    changed = true;
                }
            }
        }

        // SPEC 8.5.4: what an instance puts in a projection that the declaration leaves one (StoredForm), the declaration does not show, for its
        // subject and for its Origin arguments; nor does it show what a stored Closure holds. A Function Item's signature is read as one that gives.
        PositionLayers? alone = (above & Signed) != 0 ? above
            : type.Kind == BoundTypeKind.FunctionItem || (type.Kind == BoundTypeKind.Function && this.slotsSolved && this.Gives(type, null, null)) ? Signed
            : type.Kind == BoundTypeKind.Function ? PositionLayers.Signature
            : above == PositionLayers.Named || (type.IsPointer && StepOf(type) != HoldStep.Own) ? PositionLayers.Named : null;
        var layers = type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection or BoundTypeKind.Closure ? PositionLayers.Exclusive : this.LayersOf(type);
        var own = alone ?? Under(above, layers);
        if (type.Origin is { } origin)
        {
            AddLayers(origin, schema, alone ?? Under(above, layers & PositionLayers.Exclusive), ref changed);
        }

        var (parts, declared) = (this.PartsOf(type), DeclaredSlots(type));
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (Nested(own, alone is null && i < declared?.Origins.Count ? declared.Origins[i].Layers : null) is { } at)
            {
                AddLayers(parts.Origins[i], schema, at, ref changed);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (Nested(own, alone is null && i < declared?.GenericSlots.Count ? declared.GenericSlots[i].Layers : null) is { } at)
            {
                this.LayersPart(parts.Types[i], schema, at, ref changed, query);
            }
        }

        // What stands above an argument below `own` that fills a declaration's slot, or none (null); null where the slot has no fact yet (Unshown).
        static PositionLayers? Nested(PositionLayers own, PositionLayers? slot)
            => slot is not { } reached ? own : (reached & ~PositionLayers.Named) == PositionLayers.None ? null
                : Under(own, AtSlot(reached)) is var at && OriginPlace.Holds(at) ? at : at & Signed;
    }

    // A part's own layer, reached by one edge of the walk: its occurrence of a slot and its Origin (G1466b). Each edge walks it, revisits
    // included, so the layer's positions need no bit of visitedParts' state: the joins are idempotent. `outer` is where the edge stores
    // the layer's outer Origin (SPEC 8.1.1), never above `position`.
    private void SlotLayer(BoundType type, DeclarationSchema schema, int polarity, StoragePosition position, StoragePosition outer, ref bool changed)
    {
        // Only Origins and Type Parameter slots contribute; other subtrees cannot change a summary.
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

        // SPEC 8.1.1, 15.3.5 (DECISIONS BU-272): an occurrence of a Type parameter, the whole Parameter (`s/T`) or a pair's bare target
        // (`T`), joins the slot's variance and Position; an `s/U` carries the symbol too but is no occurrence of the argument (8.1.2).
        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                var slot = schema.GenericSlots[i];
                if (!ReferenceEquals(slot.Symbol, type.Symbol) || !JoinsAt(position, slot.Phantom))
                {
                    continue;
                }

                var variance = PolarityVariance(polarity);
                var combined = slot.OriginVariance == OriginVariance.Unused ? variance : slot.OriginVariance == variance ? variance : OriginVariance.Invariant;
                if (combined != slot.OriginVariance)
                {
                    slot.OriginVariance = combined;
                    changed = true;
                }

                if (position > slot.Position)
                {
                    slot.Position = position;
                    changed = true;
                }

                // SPEC 8.1.1, 8.1.2 (G1466b): an occurrence without its own Origin, a Type slot's `T` or the unannotated original `s/T`,
                // stores the argument's outer Origin too; an annotated original or a bare target keeps only the target.
                if (type.Kind == BoundTypeKind.Parameter && type.Origin is null && outer > slot.OuterPosition)
                {
                    slot.OuterPosition = outer;
                    changed = true;
                }
            }
        }

        if (type.Origin is { } origin)
        {
            // SPEC 15.3.5 (DECISIONS BU-44): a pair layer's slot is a conditional use (ConditionalUse); a use of none still counts
            // toward variance. Only stored content is a use; an outer Origin is stored where the edge stores it (G1466b), another
            // layer's Origin (a Slice's) where its part is.
            var at = HasOuterOrigin(type) ? outer : position;
            var occurrence = TryPairLayer(type, out var whole, out _) ? this.ConditionalUse(schema, whole) : new SlotCases(true, default);
            this.AccumulateOrigin(origin, schema, polarity, at != StoragePosition.Stored ? default : occurrence, occurrence, at, ref changed);
        }
    }

    private void SlotPropertyPart(BoundType type, DeclarationSchema schema, int polarity, StoragePosition position, ref bool changed, uint query)
    {
        // Only Origins and Type Parameter slots contribute; other subtrees cannot change a summary.
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

        // A Type may carry fewer or more arguments than its declaration while a pass is
        // still completing; only the slots the declaration actually owns carry requirements.
        var declared = type.Symbol?.Schema;

        // A part reached through a signature (a nested slot's stored signature, a held part no signature names, a Closure's signature)
        // is met at the weaker of Signature and the walk's own position (SPEC 15.3.5, DECISIONS BU-272).
        var inSignature = position < StoragePosition.Signature ? position : StoragePosition.Signature;
        for (var i = 0; i < type.OriginArguments.Count && i < (declared?.Origins.Count ?? 0); i++)
        {
            var source = declared!.Origins[i];
            if (source.Variance == OriginVariance.Unused)
            {
                continue;
            }

            // SPEC 15.3.5: the chain through a nested Type's slot bound to the argument reaches a stored signature where the slot's does,
            // and passes only where the walk's own chain does (the weaker).
            var sign = source.Variance == OriginVariance.Invariant ? 0 : source.Variance == OriginVariance.Contravariant ? -polarity : polarity;
            // NestedUse's binders live in binderScratch until the next NestedUse, so the use and the occurrence are joined one by one.
            var at = source.InStoredSignature ? inSignature : position;
            var use = position != StoragePosition.Stored ? default : this.NestedUse(source.Stored, type, schema);
            this.AccumulateOrigin(type.OriginArguments[i], schema, sign, use, default, at, ref changed);
            this.AccumulateOrigin(type.OriginArguments[i], schema, sign, default, this.NestedUse(source.Occurrence, type, schema), at, ref changed);
        }

        // SPEC 15:393, 03:102 (R7-P7b-3): a held part (PartsOf's entries past the own ones) that its definition's signature never names
        // (HeldSlotOccurrence, Unused) is an invariant position and no use, an occurrence in every case (Occurrence, DECISIONS R7-M265; no
        // pair layer's slot); one it names is read through that signature (below). So is an Origin argument of a projection that the
        // declaration's scope leaves one (StoredForm): no declaration states its variance (SPEC 15.3.5, 8.5.4; PLAN G2270).
        var parts = this.PartsOf(type);
        var heldOrigins = parts.Origins.Count - type.OriginArguments.Count;
        for (var i = type.Kind == BoundTypeKind.AssociatedProjection ? 0 : type.OriginArguments.Count; i < parts.Origins.Count; i++)
        {
            if (i < type.OriginArguments.Count || this.HeldSlotOccurrence(type, i - type.OriginArguments.Count) == OriginVariance.Unused)
            {
                this.AccumulateOrigin(parts.Origins[i], schema, 0, default, new SlotCases(true, default), inSignature, ref changed);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            StoragePosition component;
            int sign;
            GenericSlot? argument = null;
            if (i >= type.Components.Count)
            {
                if (this.HeldSlotOccurrence(type, heldOrigins + i - type.Components.Count) != OriginVariance.Unused)
                {
                    continue;
                }

                (component, sign) = (StoragePosition.Signature, 0);
            }
            else
            {
                // SPEC 15.3.5: an own component's variance is PartVariance's at the declaring scope, the declaration's own context (B's
                // ruling (z15) 2); a slot no position uses (Unused) contributes nothing.
                var variance = this.PartVariance(type, i, this, null, default);
                if (variance == OriginVariance.Unused)
                {
                    continue;
                }

                // SPEC 15.3.5 (DECISIONS BU-272): a component is reached where its holder stores it, a Function Type's parameters and
                // result in a signature and a Type argument where its declaration stores the parameter, and the walk passes at the weaker
                // position.
                sign = ComposePolarity(polarity, variance);

                // An argument beyond its declaration's slots, while a pass still completes (:459-460), is walked as written, as its
                // variance is.
                argument = type.Kind == BoundTypeKind.Constructed && declared is { } stored && i < stored.GenericSlots.Count ? stored.GenericSlots[i] : null;
                component = type.Kind switch
                {
                    BoundTypeKind.Function => StoragePosition.Signature,
                    BoundTypeKind.Constructed => argument?.Position ?? StoragePosition.Stored,
                    BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.AssociatedProjection
                        or BoundTypeKind.RestedProjection or BoundTypeKind.Slice or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Closure or BoundTypeKind.FunctionItem => StoragePosition.Stored,
                    _ => throw new InvalidOperationException($"`{type}` ({type.Kind}) holds components no storage row covers (InternalInvariant)."),
                };
            }

            var at = component < position ? component : position;

            // SPEC 8.1.1, 8.1.2 (G1466b): a Constructed argument's outer Origin is reached where its declaration stores the pair
            // (OuterPosition, never above Position); every other part's layer at `at`.
            var outer = argument is { } slot && slot.OuterPosition < at ? slot.OuterPosition : at;
            this.SlotLayer(parts.Types[i], schema, sign, at, outer, ref changed);
            if (this.FirstVisit(parts.Types[i], query, VisitState(sign, at)))
            {
                this.SlotPropertyPart(parts.Types[i], schema, sign, at, ref changed, query);
            }
        }

        // SPEC 15:393 (R7-P7b-3): a stored Closure's call signature as its value reads it is a stored Function Type's signature. Its
        // Origin arguments are atoms that signature names (ClosureType), so they are read here; a Closure has no schema.
        if (this.StoredClosureSignature(type) is { } signature)
        {
            this.SlotLayer(signature, schema, polarity, inSignature, inSignature, ref changed);
            if (this.FirstVisit(signature, query, VisitState(polarity, inSignature)))
            {
                this.SlotPropertyPart(signature, schema, polarity, inSignature, ref changed, query);
            }
        }

        // visitedParts' state of a part met at `sign` and `at`: one bit per polarity and position; an Unstored part is met at sign 0
        // only (StoragePosition.Unstored), so its one state is bit 0. A Virtual part takes Stored's bits: a virtual's walk is a query of
        // its own (VisitSlotTypes' AccumulateSlots at Virtual) whose positions never rise above Virtual, so it shares no query with them.
        static byte VisitState(int sign, StoragePosition at)
            => (byte)(at == StoragePosition.Unstored ? 1 : 2 << (sign + 1 + (at == StoragePosition.Signature ? 3 : 0)));
    }

    // Joins an Origin's occurrence into each slot it names: its variance, a stored signature's reach, its stored use (Stored) and the
    // occurrence itself (Occurrence, every position; DECISIONS R7-M265).
    private void AccumulateOrigin(
        BoundOrigin origin, DeclarationSchema schema, int polarity, SlotCases use, SlotCases occurrence, StoragePosition position, ref bool changed)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                this.AccumulateOrigin(origin.Operands[i], schema, polarity, use, occurrence, position, ref changed);
            }

            return;
        }

        for (var i = 0; i < schema.Origins.Count; i++)
        {
            var parameter = schema.Origins[i];
            if (!ReferenceEquals(parameter.Origin, origin) || !JoinsAt(position, parameter.Phantom))
            {
                continue;
            }

            var variance = PolarityVariance(polarity);
            var combined = parameter.Variance == OriginVariance.Unused ? variance : parameter.Variance == variance ? variance : OriginVariance.Invariant;
            if (combined != parameter.Variance)
            {
                parameter.Variance = combined;
                changed = true;
            }

            if (position == StoragePosition.Signature && !parameter.InStoredSignature)
            {
                parameter.InStoredSignature = true;
                changed = true;
            }

            changed |= parameter.AbsorbStored(use);
            changed |= parameter.AbsorbOccurrence(occurrence);
        }
    }

    private void ValidateStorageOrigins()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            var node = this.nodes[n];
            if (HirTables.TypeOf(node) is not { } type)
            {
                continue;
            }

            // SPEC 15.3.2 (DECISIONS BU-100): storage holds only public Origins; a written Origin there that is a Constraint set's
            // unrelated slot is a hidden Origin, judged once every declaration completed.
            if (node is TypeSemanticsKoto { OriginExpression: { } expression } semantics && HirTables.TypeOf(semantics) is { Origin.Kind: OriginKind.ConstraintSet } && StorageType(node) is not null)
            {
                this.Record(expression, BindingFailure.InvalidOrigin, []);
            }

            if (node is PropertyKoto property && IsStoredVariable(property) && this.symbols[property].Scope.Owner is GroupKoto)
            {
                if (property.TypeKoto is { } annotation && HirTables.State(annotation) == BindingState.Invalid)
                {
                    this.CompleteDependent(property, annotation);
                    continue;
                }

                // Check the stored value under the inherited premises, not the enclosing Type. A shared static borrow
                // may be Owned; carrying a borrow is not itself a language error (SPEC 11.8, 15.4.2).
                var owned = this.ProveOwned(type, property);
                this.RequireConstraint(property, owned, this.capabilityMode);

                if (owned == ConstraintProof.Proven && this.RetainsBorrow(type, property))
                {
                    this.RecordPending(node, BindingFailure.Unsupported, []);
                }
            }
        }
    }

    // Whether a group stored Property's Type retains a borrow through its stored Fields and components, a container met again on its own
    // path cutting to false (SPEC 11.8, 15.2.3; one query of borrowParts). A part's false answer is kept with the deepest path entry it
    // read, so each distinct part is walked at most once per container entry on its path: linear in the distinct parts where the DAG
    // holds no container part (a Tuple DAG under the declarations its `rc` handles re-enter). The residual (PLAN G140 U3): a container
    // ladder, an associated-Type ladder under a container entry, re-walks a part once per entry its stored read names, Θ(n²) as before.
    // PLAN G651 a3 (F2, BU-161; IMPL 21.3.2): the walk forms the stored parts outside the Owned proof, in a site frame at the Property
    // (`site`), so a Type past the limit is refused there; a refused part is null, read as no borrow.
    private bool RetainsBorrow(BoundType type, Koto site)
    {
        this.borrowPath.Clear();
        this.borrowStep = 0;
        var frame = this.OpenQuerySite(site);
        var query = this.borrowParts.Begin(this.storageVersion);
        try
        {
            return this.RetainsBorrow(type, query);
        }
        finally
        {
            this.borrowParts.End(query);
            this.CloseQuerySite(frame);
        }
    }

    private bool RetainsBorrow(BoundType type, uint query)
    {
        if (IsBorrow(type.Semantics))
        {
            return true;
        }

        var container = type.Symbol?.Declaration as DeclarationContainerKoto;
        if (type.IsPointer || type.Kind == BoundTypeKind.Function || (container is null && type.Components.Count == 0))
        {
            return false;
        }

        // A cut (the container is on the path) or a hit (the deepest entry its answer read is still there) reads that entry.
        var read = container is null ? -1 : this.borrowPath.Count - 1;
        while (read >= 0 && !ReferenceEquals(this.borrowPath[read].Symbol, type.Symbol))
        {
            read--;
        }

        if (read < 0 && this.borrowParts.TryGet(type, query, out var known) && (known.Entry == 0 || (known.Index < this.borrowPath.Count && this.borrowPath[known.Index].Entry == known.Entry)))
        {
            if (known.Entry == 0)
            {
                return false;
            }

            read = known.Index;
        }

        if (read >= 0)
        {
            this.borrowPath[read] = this.borrowPath[read] with { Read = this.borrowStep };
            return false;
        }

        var start = ++this.borrowStep;
        if (container is not null)
        {
            this.borrowPath.Add((type.Symbol!, start, 0));
        }

        try
        {
            if (container is null)
            {
                for (var i = 0; i < type.Components.Count; i++)
                {
                    if (this.RetainsBorrow(type.Components[i], query))
                    {
                        return true;
                    }
                }
            }
            else if (HirTables.Symbol(container)?.Adt is { } shape)
            {
                for (var i = 0; i < shape.Types.Count; i++)
                {
                    var actual = this.StoredType(shape.Types[i], type);
                    if (actual is not null && this.RetainsBorrow(actual, query))
                    {
                        return true;
                    }
                }
            }
        }
        finally
        {
            if (container is not null)
            {
                this.borrowPath.RemoveAt(this.borrowPath.Count - 1);
            }
        }

        var deepest = this.borrowPath.Count - 1;
        while (deepest >= 0 && this.borrowPath[deepest].Read < start)
        {
            deepest--;
        }

        this.borrowParts.Set(type, query, deepest < 0 ? (0, 0u) : (deepest, this.borrowPath[deepest].Entry));
        return false;
    }

    // SPEC 15.2.3's forward implication (PLAN G2264): the parts of the atom of `projection` (OwnedOrigin) whose relations to an Origin imply
    // its own: each Origin argument of the projection (Direct: stored in the projection itself), then each item of the Origins its subject
    // stores (StoredOrigins, in no comparison, none Direct; a projection among them is one atom again, a Type slot an item with no
    // Origin). SPEC's own list reads one component, the subject, which bounds what the Contract reference stores (the second implication, a
    // premise of AddConstraintPremises). The one list of the implication beside the proof's edges (AddProjectionPremises): the body's rows
    // (RetainParts) and a formation's set (PartsOutlive) read it.
    private ref struct AtomParts
    {
        private readonly Binding binding;
        private readonly BoundType projection;
        private readonly ref UseScope use;
        private StoredOrigins parts;
        private int next;
        private bool open;

        internal AtomParts(Binding binding, BoundType projection, ref UseScope use)
        {
            this.binding = binding;
            this.projection = projection;
            this.use = ref use;
        }

        public StoredOrigin Current { readonly get; private set; }

        public readonly AtomParts GetEnumerator() => this;

        public bool MoveNext()
        {
            var arguments = this.projection.OriginArguments.Count;
            if (this.next < arguments)
            {
                this.Current = new(this.projection, this.projection.OriginArguments[this.next++], BorrowPattern.None, Held: false, Direct: true);
                return true;
            }

            if (this.next == arguments)
            {
                this.next++;
                this.parts = new(this.binding, this.projection.Components[0], ref this.use, default);
                this.open = true;
            }

            if (!this.open || !this.parts.MoveNext())
            {
                this.Dispose();
                return false;
            }

            this.Current = this.parts.Current with { Direct = false };
            return true;
        }

        public void Dispose()
        {
            if (this.open)
            {
                this.parts.Dispose();
                this.open = false;
            }
        }
    }
}
