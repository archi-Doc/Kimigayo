// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // RetainsBorrow's path: each container entered, its entry step and the last step that read it (a cut or a hit; 0: none).
    private readonly List<(BindingSymbol Symbol, uint Entry, uint Read)> borrowPath = new();

    // The layer sites of local annotations whose declarations have not formed their rows yet (SPEC 15.6.1, 15.4.4; R7-O2 A4-L).
    // - Contract: CompleteOrigins, the one owner of a layer's site rule, appends each site it decides inside a local's annotation, with
    //   the local, in place of forming the row; that local's declaration (RetainLocalWellFormedness) forms the rows at its own sites, its
    //   only input, and removes them. A declaration nested in an initializer forms and removes its own first.
    // - Invariants: a site appears once per completion of its node; no reader but the declaration's step; ResetPass clears it, so an
    //   entry a demand completed for a declaration that did not bind outlives no pass.
    private readonly List<(VariableKoto Local, Koto Site)> localLayerSites = new();

    // The Origin arguments the completion owner supplied at a Type node (SPEC 15.4.2, 15.4.3 rule 3; G1466 part 2 D4, B1 §1.5).
    // - Contract: CompleteOrigins, where it fills an omitted argument, and CompletePendingOrigins, where it replaces a pending slot, add
    //   the argument's ordinal at the node; RequirementAt, the evaluation, reads a node's ordinals as the Unbound atom no premise names
    //   (C4), so a completed `static` is told from a written one without a second atom for `static` (a second Type).
    // - Invariants: written only by those two; read only by the evaluation (RequirementAt), at the node's own later completions
    //   (CompleteOrigins) and at ValidateOriginRequirements' Type nodes; a pass family, so a row of an earlier pass reads none.
    private readonly CompletedArgumentRows completedArguments;

    private readonly List<BoundOrigin> rowNames = new(); // MapRows' Origins its cut row names, a kept scratch, empty between calls.

    // The words beyond 64 of the sets the stored-projection rows build for one call, OrdinalSet.Union's reused scratch kept across passes:
    // Entered's (a new row copies its own, DeclarationSchema.Row), RecordCut's slots and MapRows' cut Type parameters (TypeParametersIn).
    private ulong[]? enteredScratch;
    private ulong[]? slotScratch;
    private ulong[]? parameterScratch;

    private uint borrowStep; // RetainsBorrow's composite visits in its query, from 1.

    // The stored-projection steps: RecordRow's and RecordCut's calls, the rows a cut replaces and TypeParametersIn's visits
    // (TypeDagScalingTest.StoredProjections).
    internal long StoredProjectionRowWork { get; private set; }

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

    private static Koto OriginFormationSite(Koto node, BoundType type)
    {
        var declaration = node is VariableKoto ? node : HirTables.Symbol(node)?.Declaration;
        Koto? annotation = declaration switch
        {
            VariableKoto variable => variable.TypeKoto,
            FunctionKoto function => function.ReturnType,
            _ => null,
        };
        var site = annotation is not null && ReferenceEquals(HirTables.TypeOf(annotation), type) ? annotation : node;
        while (site.Parent is TypeKoto parent && ReferenceEquals(HirTables.TypeOf(parent), type))
        {
            site = parent;
        }

        return site;
    }

    // SPEC 3.3.2, 15.3.1, 8.5.1: whether a slot binding has a target in the denoted Type: an unbound Slice, or an owner Type whose schema has
    // one Origin, not yet bound. No other Type (a borrow, raw, pair or object layer, a Type parameter, a Tuple, a Function) has one.
    private static bool HasOpenSlot(BoundType type) => type.Kind == BoundTypeKind.Slice ? type.Origin is null
        : type is { Semantics: SemanticsKind.Owner, Symbol.Schema.Origins.Count: 1 } && (type.OriginArguments.Count == 0 || type.OriginArguments[0] is null);

    // SPEC 15.3.1, 15.6.1: whether `type` is a layer whose outer Origin is its own: a borrow, a Slice or a SemanticsApplication. The one
    // kind test of the Origin branch (CompleteOrigins) and of a layer's rows (RetainLayerOutlives).
    private static bool IsOriginLayer(BoundType type) => IsBorrow(type.Semantics) || type.Kind is BoundTypeKind.Slice or BoundTypeKind.SemanticsApplication;

    // SPEC 15.2.3 (G1466 part 2): the ordinal of a projection's first Origin argument that is `static`, else -1; a projection with one is
    // a fixed-argument row, recorded (RequirementPart) and judged (ValidateFixedRows) by this one test. A `static` in its subject or
    // Contract reference is the Origin of a Type written there, judged at that Type's node.
    private static int FixedArgument(BoundType projection)
    {
        for (var i = 0; i < projection.OriginArguments.Count; i++)
        {
            if (projection.OriginArguments[i].Kind == OriginKind.Static)
            {
                return i;
            }
        }

        return -1;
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
                origin = this.OmittedOrigin(use, scope, type.Kind == BoundTypeKind.Slice ? context with { Direct = false } : context, mayBeExclusive ? LoanRequirement.Uniq : LoanRequirement.Ref, type.Kind == BoundTypeKind.Slice ? 0 : -1, condition);
                if (type.Kind == BoundTypeKind.SemanticsApplication && origin?.Kind == OriginKind.Input && context.Direct)
                {
                    origin.BorrowCondition = type.Symbol;
                }
            }

            if (origin is null && (written || !context.SuppressOuter))
            {
                return null;
            }

            if (origin?.Kind == OriginKind.Static && IsExclusive(type.Semantics))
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
            // outer Origin (none written, SuppressOuter) has none to relate. This is the one site rule of a layer's rows (PLAN G412). A
            // site inside a local's annotation is published to its declaration, which forms the row over the Type it resolves
            // (localLayerSites, RetainLocalWellFormedness; R7-O2 A4-L): the declaration moves the time of formation, never its site.
            if (origin is not null && (supplied || TypeKoto.TransparentInner(use) is null) &&
                context is not { Position: TypePosition.Parameter, Owner: FunctionKoto { IsAnonymous: true } or FunctionTypeKoto })
            {
                // SPEC 8.1.2, 15.6.4: a direct borrowed input of a struct, or a pair layer whose outer slot is active only for a borrow
                // binding, guarantees its own stored Origins outlive the borrow: each call judges them as the instantiated input's
                // well-formedness (RequireInputPremises), whether its argument is a Borrow formed there or an existing reference. A layer
                // of a definition's assumed result Type walks as AssumedResult (a held Function Type below it forms HeldResult rows).
                var discharge = context is { Position: TypePosition.Parameter, Direct: true, Owner: FunctionKoto function } &&
                    origin is { Kind: OriginKind.Input } && ReferenceEquals(origin.Binder, function) && origin.Slot == context.Slot &&
                    (AdtDef.IsStruct(type.SafeReferent) || TryPairLayer(type, out _, out _)) ? OriginDischarge.CallBorrows
                    : context.Position == TypePosition.Result && AssumesResult(context.Owner) ? OriginDischarge.AssumedResult : OriginDischarge.Judgment;
                if (context is { Position: TypePosition.Local, Owner: VariableKoto { TypeKoto: { } local } variable } && IsWithin(use, local))
                {
                    this.localLayerSites.Add((variable, use)); // A Local layer's rows are Judgment rows (RetainLocalWellFormedness).
                }
                else
                {
                    this.RetainLayerOutlives(type, use, discharge);
                }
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

            if (count != 0 && (written || (!context.SuppressOuter && (target.OriginArguments.Count != count || target.OriginArguments.Contains(null!)))))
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

                        var requirement = this.RequirementAt(schema!.Origins[i], target, scope, use).Strongest;
                        var bound = this.OmittedOrigin(use, scope, context with { Direct = false }, requirement, i);
                        if (bound is null)
                        {
                            return null;
                        }

                        arguments[i] = bound;
                        this.completedArguments.Add(use, i);
                    }

                    target = this.WithOrigins(target, target.Origin, arguments.AsSpan(0, count));
                    type = objectLayer ? this.types.Rebuild(type, [target], type.Origin, []) : target;
                }
                finally
                {
                    this.originScratch.Return(arguments, clearArray: true);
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
    // (RetainLocalWellFormedness).
    private void RetainLayerOutlives(BoundType type, Koto use, OriginDischarge discharge)
    {
        if (IsOriginLayer(type) && type.Origin is { } origin &&
            type.Components.Count != 0 && !this.InactiveOuterOrigin(type, this, use, use, default))
        {
            // A written Type's own layer at its use, in no comparison (default), as its retention below.
            var formation = new UseScope(use);
            this.RetainInnerOutlives(type.Components[0], origin, ref formation, discharge, RequiredCondition(this.PairSlotCondition(type, ref formation, default)));
        }
    }

    // SPEC 15.6.1, 15.4.4 (R7-O2 A4-L): `local`'s annotation's layer rows, formed by its declaration (BindVariableCore, after
    // InferLocalOrigins and before FixDeclaredRegions, which reads them as bounds of its region slots) at each site CompleteOrigins
    // published for it (localLayerSites, its only input, which it removes), over that node's Type as the declaration left it
    // (`node.BoundType`, an omitted slot the local's region slot), Judgment rows as every Local layer's. A layer that formed keeps its
    // rows when the annotation as a whole fails (SPEC 23.1.2); a Function Type's layers are its signature's, at their own positions.
    private void RetainLocalWellFormedness(VariableKoto local)
    {
        var kept = 0;
        for (var i = 0; i < this.localLayerSites.Count; i++)
        {
            var (owner, site) = this.localLayerSites[i];
            if (!ReferenceEquals(owner, local))
            {
                this.localLayerSites[kept++] = (owner, site);
            }
            else if (HirTables.TypeOf(site) is { } type)
            {
                this.RetainLayerOutlives(type, site, OriginDischarge.Judgment);
            }
        }

        this.localLayerSites.RemoveRange(kept, this.localLayerSites.Count - kept);
    }

    // The one binding of a written Origin atom: its expression, or the name it was written as. Null when the atom failed (its own record).
    private BoundOrigin? WrittenOrigin(TypeSemanticsKoto annotation, Koto use, BindingScope scope)
        => annotation.OriginExpression is { } expression ? this.BindOrigin(expression, scope) : this.BindOriginName(annotation.OriginName!, use, scope);

    // SPEC 15.6.1: each relation is the well-formedness of the Type occurrence `use` (WellFormed), never a fit of a value: every Origin
    // of OwnedOrigins(inner) (SPEC 15.2.3) outlives `outer`. A held Function Type's part is its call signature with its own per-call
    // Origins closed (DECISIONS BU-73, StoredSignature): its fixed Origins relate, its per-call Origins never do, as they cannot escape
    // their binder (SPEC 15.3.4). `discharge` applies to the Origins stored directly in `inner`; those of its components are judged,
    // except below a definition's assumed result layer (AssumedResult, the walk's state, whose own rows are Judgment rows): there a held
    // Function Type's Origins form HeldResult rows (DECISIONS BU-73's amendment, F's ruling O3-24). `condition` is the Semantics case in
    // which `outer` stores `inner`; a pair layer's own slot, the implicit `o` of an original `s/T` included, is stored only in its binder's
    // borrow cases (SPEC 15.6.5). The layers below one written layer share its use's scope.
    private void RetainInnerOutlives(BoundType inner, BoundOrigin outer, ref UseScope use, OriginDischarge discharge = OriginDischarge.Judgment, ulong condition = 0)
    {
        if (!inner.StoresOrigin)
        {
            return;
        }

        var below = discharge is OriginDischarge.AssumedResult or OriginDischarge.HeldResult
            ? inner.Kind == BoundTypeKind.Function ? OriginDischarge.HeldResult : discharge
            : OriginDischarge.Judgment;
        var row = discharge == OriginDischarge.AssumedResult ? below == OriginDischarge.HeldResult ? below : OriginDischarge.Judgment : discharge;
        inner = this.StoredSignature(inner);

        // A written Type's retention at its use, in no comparison (default).
        if (this.StoredSlot(inner, ref use, out var slot, default) is { } origin && !OriginOutlives(origin, outer))
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, use.Use, BindingDeadline.BodyOrigins, inner, origin, outer, WellFormed: true, Discharge: row, Condition: condition | RequiredCondition(slot)));
        }

        for (var i = 0; i < inner.OriginArguments.Count; i++)
        {
            var argument = inner.OriginArguments[i];
            if (!OriginOutlives(argument, outer))
            {
                this.AddObligation(new(BindingObligationKind.OriginOutlives, use.Use, BindingDeadline.BodyOrigins, inner, argument, outer, WellFormed: true, Discharge: row, Condition: condition));
            }
        }

        for (var i = 0; i < inner.Components.Count; i++)
        {
            this.RetainInnerOutlives(inner.Components[i], outer, ref use, below, condition);
        }
    }

    // One query of the requirement fixed point's visit of a declared Type: each distinct part once per polarity and position (visitedParts'
    // state, one bit per polarity and StoragePosition). A part met again in a state repeats its joins, duplicates only; a join
    // a revisit would have made after this visit changed a slot the part reads is made when the declaration is visited again (its
    // self-edge, CollectRequirementEdges, queues it as its own dependent), so the least fixed point is the same (DECISIONS BU-19, PLAN G309).
    // The walk's one entry, a Type at Stored into any schema whose slots it joins (a declaration's, or a kept scratch schema whose one Origin
    // parameter a reader reads, G1466 part 2), its stored-projection rows recorded at `site` (the visit's node; `siteIndex`, its ordinal
    // among the declaration's sites, keys them, so no table is keyed by a node): whether a join or a row changed the schema.
    private bool AccumulateRequirements(BoundType type, DeclarationSchema schema, int polarity, Koto site, int siteIndex)
    {
        var changed = false;
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.RequirementLayer(type, schema, polarity, StoragePosition.Stored, StoragePosition.Stored, ref changed);
            this.RequirementPart(type, schema, polarity, StoragePosition.Stored, site, siteIndex, ref changed, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        return changed;
    }

    // A part's own layer, reached by one edge of the walk: its occurrence of a slot and its Origin (G1466b). Each edge walks it, revisits
    // included, so the layer's positions need no bit of visitedParts' state: the joins are idempotent. `outer` is where the edge stores
    // the layer's outer Origin (SPEC 8.1.1), never above `position`.
    private void RequirementLayer(BoundType type, DeclarationSchema schema, int polarity, StoragePosition position, StoragePosition outer, ref bool changed)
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
                if (!ReferenceEquals(slot.Symbol, type.Symbol))
                {
                    continue;
                }

                var variance = polarity == 0 ? OriginVariance.Invariant : polarity > 0 ? OriginVariance.Covariant : OriginVariance.Contravariant;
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
            var conditional = TryPairLayer(type, out var whole, out _);
            var loan = IsExclusive(type.Semantics) ? LoanRequirement.Uniq : LoanRequirement.Ref;
            var occurrence = conditional ? this.ConditionalUse(schema, whole) : new SlotRequirement(loan, default, default);
            this.AccumulateOrigin(origin, schema, polarity, at != StoragePosition.Stored ? default : occurrence, occurrence, at, ref changed);
        }
    }

    private void RequirementPart(BoundType type, DeclarationSchema schema, int polarity, StoragePosition position, Koto site, int siteIndex, ref bool changed, uint query)
    {
        // A Type may carry fewer or more arguments than its declaration while a pass is
        // still completing; only the slots the declaration actually owns carry requirements.
        var declared = type.Symbol?.Schema;

        // SPEC 15.3.5 stored projections (G1466 part 2; B1 §1.4, B-1, C1): stored content records the declaration's rows, a projection its
        // own (Fixed where a `static` is among its Origin arguments, FixedArgument) and a Constructed Type its declaration's whole table and
        // cut, mapped (MapRows), before and apart from the slot joins below.
        if (position == StoragePosition.Stored)
        {
            if (type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection)
            {
                changed |= this.RecordRow(schema, type, site, siteIndex, this.Entered(default, schema), FixedArgument(type) >= 0, this.SummaryOf(type).Nodes);
            }
            else if (type.Kind == BoundTypeKind.Constructed && declared is not null && (declared.StoredProjections.Count > 0 || !declared.CutTypes.IsEmpty))
            {
                changed |= this.MapRows(type, declared, schema, site, siteIndex);
            }
        }

        // Only Origins and Type Parameter slots contribute; other subtrees cannot change a summary.
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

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
            var use = position != StoragePosition.Stored ? default : this.NestedUse(source.Requirement, type, schema);
            this.AccumulateOrigin(type.OriginArguments[i], schema, sign, use, default, at, ref changed);
            this.AccumulateOrigin(type.OriginArguments[i], schema, sign, default, this.NestedUse(source.Occurrence, type, schema), at, ref changed);
        }

        // SPEC 15:393, 03:102 (R7-P7b-3): a held part (PartsOf's entries past the own ones) that its definition's signature never names
        // (HeldSlotOccurrence, Unused) is an invariant position and no use, an occurrence in every case (Occurrence, DECISIONS R7-M265; no
        // pair layer's slot); one it names is read through that signature (below).
        var parts = this.PartsOf(type);
        var heldOrigins = parts.Origins.Count - type.OriginArguments.Count;
        for (var i = type.OriginArguments.Count; i < parts.Origins.Count; i++)
        {
            if (this.HeldSlotOccurrence(type, i - type.OriginArguments.Count) == OriginVariance.Unused)
            {
                this.AccumulateOrigin(parts.Origins[i], schema, 0, default, new SlotRequirement(LoanRequirement.Ref, default, default), inSignature, ref changed);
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
                // position. A projection's subject and Contract reference are a variance position only: its use is its row's (G1466 part 2).
                sign = ComposePolarity(polarity, variance);

                // An argument beyond its declaration's slots, while a pass still completes (:459-460), is walked as written, as its
                // variance is.
                argument = type.Kind == BoundTypeKind.Constructed && declared is { } stored && i < stored.GenericSlots.Count ? stored.GenericSlots[i] : null;
                component = type.Kind switch
                {
                    BoundTypeKind.Function => StoragePosition.Signature,
                    BoundTypeKind.Constructed => argument?.Position ?? StoragePosition.Stored,
                    BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection => StoragePosition.Unstored,
                    BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Slice
                        or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Closure or BoundTypeKind.FunctionItem => StoragePosition.Stored,
                    _ => throw new InvalidOperationException($"`{type}` ({type.Kind}) holds components no storage row covers (InternalInvariant)."),
                };
            }

            var at = component < position ? component : position;

            // SPEC 8.1.1, 8.1.2 (G1466b): a Constructed argument's outer Origin is reached where its declaration stores the pair
            // (OuterPosition, never above Position); every other part's layer at `at`.
            var outer = argument is { } slot && slot.OuterPosition < at ? slot.OuterPosition : at;
            this.RequirementLayer(parts.Types[i], schema, sign, at, outer, ref changed);
            if (this.FirstVisit(parts.Types[i], query, VisitState(sign, at)))
            {
                this.RequirementPart(parts.Types[i], schema, sign, at, site, siteIndex, ref changed, query);
            }
        }

        // SPEC 15:393 (R7-P7b-3): a stored Closure's call signature as its value reads it is a stored Function Type's signature. Its
        // Origin arguments are atoms that signature names (ClosureType), so they are read here; a Closure has no schema.
        if (type.Kind == BoundTypeKind.Closure && this.ClosureSignature(type) is { } signature)
        {
            this.RequirementLayer(signature, schema, polarity, inSignature, inSignature, ref changed);
            if (this.FirstVisit(signature, query, VisitState(polarity, inSignature)))
            {
                this.RequirementPart(signature, schema, polarity, inSignature, site, siteIndex, ref changed, query);
            }
        }

        // visitedParts' state of a part met at `sign` and `at`: one bit per polarity and position; an Unstored part is met at sign 0
        // only (StoragePosition.Unstored), so its one state is bit 0.
        static byte VisitState(int sign, StoragePosition at)
            => (byte)(at == StoragePosition.Unstored ? 1 : 2 << (sign + 1 + (at == StoragePosition.Signature ? 3 : 0)));
    }

    // Joins an Origin's occurrence into each slot it names: its variance, a stored signature's reach, its stored use (Requirement) and the
    // occurrence itself (Occurrence, every position; DECISIONS R7-M265).
    private void AccumulateOrigin(
        BoundOrigin origin, DeclarationSchema schema, int polarity, SlotRequirement use, SlotRequirement occurrence, StoragePosition position, ref bool changed)
    {
        var variance = polarity == 0 ? OriginVariance.Invariant : polarity > 0 ? OriginVariance.Covariant : OriginVariance.Contravariant;
        foreach (var parameter in new SlotMatch(origin, schema))
        {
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

            changed |= parameter.Absorb(use);
            changed |= parameter.AbsorbOccurrence(occurrence);
        }
    }

    // SPEC 15.3.5 stored projections, Fixed points (B1 §1.4 Mapped rows, B-1; C1's cut; the re-scope's linear form): the rows of a
    // Constructed Type's declaration's table, met at Stored, substituted through the Type's arguments into `schema`'s table at `site`, each
    // once per edge (site, Type): only the projection rows past the edge's cursor (DeclarationSchema.Advance), a mapped row Fixed where
    // its nested row is. At a lengthening edge (a Type argument with an abstract part that is no Type parameter occurrence) a row that has
    // entered `schema`'s table is cut: `schema`'s cut row at `site` names the Origins and Type parameters it would name. The nested table's
    // cut maps as its summary to that cut row, naming the arguments of the nested Origin parameters holding it and the Origins of the Type
    // arguments of its Type parameters. Rows of a table no running work owns (a frozen library's) enter with no set of this call. The Type
    // parameters the cut names are one query of visitedParts, `schema` fixed (TypeParametersIn). Whether `schema` changed.
    private bool MapRows(BoundType type, DeclarationSchema nested, DeclarationSchema schema, Koto site, int siteIndex)
    {
        var lengthens = false;
        for (var i = 0; i < type.Components.Count && !lengthens; i++)
        {
            lengthens = type.Components[i] is { HasAbstractPart: true, Kind: not (BoundTypeKind.Parameter or BoundTypeKind.TargetProjection) };
        }

        var (changed, cutFixed, types) = (false, nested.CutFixed, default(OrdinalSet));
        var names = this.rowNames;
        var rows = nested.ProjectionRows;
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            // A self edge appends to the list it reads: its entries past `count` are mapped when the growth revisits the declaration.
            var count = rows.Count;
            for (var i = schema.Advance(siteIndex, type, count); i < count; i++)
            {
                var (projection, _, set, fixedRow) = nested.StoredProjections[rows[i]];
                var mapped = this.StoredType(projection!, type) ?? throw new InvalidOperationException("A stored projection substitutes under its declaration's instance (InternalInvariant; G1466 part 2).");
                var entered = nested.Work < 0 ? default : set;
                if (!lengthens || schema.Work < 0 || entered.Next(schema.Work) != schema.Work)
                {
                    changed |= this.RecordRow(schema, mapped, site, siteIndex, this.Entered(entered, schema), fixedRow, this.SummaryOf(mapped).Nodes);
                    continue;
                }

                this.StoredProjectionRowWork++;
                names.AddRange(this.SummaryOf(mapped).Nodes);
                types = this.TypeParametersIn(mapped, schema, types, query);
                cutFixed |= fixedRow;
            }

            var arguments = this.PartsOf(type).Origins;
            for (var i = nested.CutOrigins.Next(0); i >= 0 && i < arguments.Count; i = nested.CutOrigins.Next(i + 1))
            {
                names.Add(arguments[i]);
            }

            for (var i = nested.CutTypes.Next(0); i >= 0 && i < type.Components.Count; i = nested.CutTypes.Next(i + 1))
            {
                names.AddRange(this.SummaryOf(type.Components[i]).Nodes);
                types = this.TypeParametersIn(type.Components[i], schema, types, query);
            }

            if (names.Count > 0 || !types.IsEmpty || cutFixed)
            {
                changed |= this.RecordCut(schema, site, siteIndex, cutFixed, types, CollectionsMarshal.AsSpan(names));
            }

            return changed;
        }
        finally
        {
            this.visitedParts.End(query);
            names.Clear(); // On every exit (PLAN G949 S1-e).
        }
    }

    // Records a row of `schema`'s stored-projection table (B1 §1.4): `projection` at `site` entered in `set`, `fixedRow` where a `static`
    // is among its Origin arguments (FixedArgument) or its nested row is Fixed (a slot's `static` argument makes none: the 15.2.3 reader
    // judges it at the Type that passes it), naming `names`; unless it names nothing a reader reads (no slot of `schema`, not Fixed and
    // no Type parameter a later mapping substitutes). Each slot it names absorbs its ordinal through Absorb only: no polarity, no
    // Variance and no Occurrence ("never toward its variance"). Whether the table or a slot changed.
    private bool RecordRow(DeclarationSchema schema, BoundType projection, Koto site, int siteIndex, OrdinalSet set, bool fixedRow, ReadOnlySpan<BoundOrigin> names)
    {
        this.StoredProjectionRowWork++;
        var named = fixedRow || projection.ContainsParameter;
        foreach (var origin in names)
        {
            named |= new SlotMatch(origin, schema).MoveNext();
        }

        if (!named)
        {
            return false;
        }

        var row = this.SingleBinder(schema.Row(projection, site, siteIndex, set, fixedRow, out var changed));
        foreach (var origin in names)
        {
            foreach (var slot in new SlotMatch(origin, schema))
            {
                changed |= slot.Absorb(new(LoanRequirement.None, default, row));
            }
        }

        return changed;
    }

    // Records `schema`'s cut row at `site` (C1, Q3 (A)), naming `names` and the Type parameters `types`, Fixed where a row it replaces is:
    // the cut joins the table's summary (DeclarationSchema.Cut: the Origin parameters holding it, `types`, `fixedRow`), and the row is
    // recorded where a slot holds it or it is Fixed, each slot absorbing its ordinal as RecordRow's do. A cut naming only Type parameters
    // stays in the summary. Whether the table, its summary or a slot changed.
    private bool RecordCut(DeclarationSchema schema, Koto site, int siteIndex, bool fixedRow, OrdinalSet types, ReadOnlySpan<BoundOrigin> names)
    {
        this.StoredProjectionRowWork++;
        var origins = default(OrdinalSet);
        foreach (var origin in names)
        {
            for (var match = new SlotMatch(origin, schema); match.MoveNext();)
            {
                origins = origins.Union(this.SingleBinder(match.Ordinal), ref this.slotScratch, out _);
            }
        }

        var changed = schema.Cut(origins, types, fixedRow);
        if (origins.IsEmpty && !fixedRow)
        {
            return changed;
        }

        var row = this.SingleBinder(schema.Row(null, site, siteIndex, default, fixedRow, out var added));
        for (var slot = origins.Next(0); slot >= 0; slot = origins.Next(slot + 1))
        {
            changed |= schema.Origins[slot].Absorb(new(LoanRequirement.None, default, row));
        }

        return changed || added;
    }

    // `types` with the ordinals of `schema`'s Type parameters that `type` names, built beyond 64 into parameterScratch. Each distinct
    // part is decided once in MapRows' query of visitedParts (DECISIONS BU-55): a part met again names the ordinals it named. Each visit
    // is a step.
    private OrdinalSet TypeParametersIn(BoundType type, DeclarationSchema schema, OrdinalSet types, uint query)
    {
        if (!type.ContainsParameter || !this.FirstVisit(type, query))
        {
            return types;
        }

        this.StoredProjectionRowWork++;
        for (var i = 0; type.Kind == BoundTypeKind.Parameter && i < schema.GenericSlots.Count; i++)
        {
            if (ReferenceEquals(schema.GenericSlots[i].Symbol, type.Symbol) || ReferenceEquals(schema.GenericSlots[i].Semantics, type.Symbol))
            {
                types = types.Union(this.SingleBinder(i), ref this.parameterScratch, out _);
            }
        }

        var parts = this.PartsOf(type).Types;
        for (var i = 0; i < parts.Count; i++)
        {
            types = this.TypeParametersIn(parts[i], schema, types, query);
        }

        return types;
    }

    // C1's set of a row entering `schema`'s table: `set` with the work owning `schema`, if one runs, built beyond 64 into enteredScratch
    // (a new row copies it into its own words, DeclarationSchema.Row).
    private OrdinalSet Entered(OrdinalSet set, DeclarationSchema schema)
        => schema.Work < 0 ? set : set.Union(this.SingleBinder(schema.Work), ref this.enteredScratch, out _);

    private void ValidateOriginRequirements()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            var node = this.nodes[n];
            if (node is DeclarationContainerKoto && HirTables.Symbol(node)?.Schema is { StoredProjections.Count: > 0 } declared)
            {
                this.ValidateFixedRows(declared);
            }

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

            var (invalid, open) = (false, false);
            if (type.Symbol?.Schema is { } schema)
            {
                for (var i = 0; i < type.OriginArguments.Count && i < schema.Origins.Count; i++)
                {
                    // The judging scope: the scope that names the Type (G1466 part 2's readers).
                    if (type.OriginArguments[i].Kind != OriginKind.Static)
                    {
                        continue;
                    }

                    var range = this.RequirementAt(schema.Origins[i], type, this.ConstraintScope(node), node);
                    if (range.Strongest != LoanRequirement.Uniq)
                    {
                        // The readers' ladder past a decided failure (B1 §1.3): a row resting on a failed input's record adds none (SPEC
                        // 23.1.2); a row with no decided value (the cut) is the located Unsupported_Kd below, where no slot's decided rows
                        // fail (Q3 (A)).
                        open |= range.LocatedLimit;
                        continue;
                    }

                    // A late storage summary may establish uniq after this Type was completed. The written
                    // annotation owns formation; its declaration and names only repeat the already invalid Type.
                    // SPEC 15.3.5: uniq in some case the Type selects, the record naming those cases (DECISIONS BU-44).
                    var site = OriginFormationSite(node, type);
                    this.RecordFailingCase(site, schema.Origins[i], type, range);
                    if (!ReferenceEquals(site, node))
                    {
                        this.CompleteDependent(node, site);
                    }

                    // Transitional, R7-E5 (E4c, N1; PLAN's second independent failure at an occupied Origin key): a site's first
                    // failing uniq slot only. A further slot reads the same Type at the same site, not a failed input, but its
                    // record would be a second InvalidOrigin under the site's key (a Defect), until RecordNumbered per failure.
                    invalid = true;
                    break;
                }
            }

            if (!invalid && open)
            {
                // SPEC 23.1.1, 15.3.5 Fixed points (Q3 (A); B1 §1.7, R4): the cut read by this judgment, at the site its Language record
                // would take.
                var site = OriginFormationSite(node, type);
                this.Record(site, BindingFailure.Unsupported, []);
                if (!ReferenceEquals(site, node))
                {
                    this.CompleteDependent(node, site);
                }

                invalid = true;
            }

            if (invalid)
            {
                continue;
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
                    this.Fail(node, BindingFailure.Unsupported, true);
                }
            }
        }
    }

    // SPEC 15.2.3, 15.3.5 stored projections (G1466 part 2; B1 §1.5, design-i2 §3 row 4 with the re-scope's fix 5 (b)): a container
    // declaration's fixed-argument rows, own or mapped (StoredProjection.Fixed), each judged once, after the fixed point, in the
    // declaration's own scope with no instance, the use measured that of `static` (RowUse), by the readers' ladder at the row's site: a
    // decided `uniq` is the row's record (RecordFixedRow); else, where no row failed, a row with no decided value and no rest (the cut) is
    // the located Unsupported_Kd at its site (Q3 (A)). A row's fixed Origin is an argument of its associated declaration (FixedArgument);
    // a `static` in a subject is that Type's own slot argument, judged at its node below. A function's or accessor's slot-held rows are
    // its FunctionItem schema's, read where that Type is judged (D-e); its fixed rows are held by no slot and have no reader yet (fam-w's
    // class, PLAN G1941).
    private void ValidateFixedRows(DeclarationSchema schema)
    {
        var (failed, open) = (false, (Koto?)null);
        for (var row = 0; row < schema.StoredProjections.Count; row++)
        {
            var (projection, site, _, fixedRow) = schema.StoredProjections[row];
            var ordinal = projection is null ? -1 : FixedArgument(projection);
            if (!fixedRow || (projection is not null && ordinal < 0))
            {
                continue;
            }

            var range = this.RowUse(projection, BoundOrigin.Static, this.ConstraintScope(site), site);
            if (range.Strongest == LoanRequirement.Uniq)
            {
                failed = true;
                this.RecordFixedRow(site, projection!, ordinal);
            }
            else if (range.LocatedLimit)
            {
                open ??= site;
            }
        }

        if (!failed && open is not null)
        {
            this.RecordNumbered(open, BindingFailure.Unsupported, []);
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

    /// <summary>The `completedArguments` family's one accessor (DECISIONS BU-220; G1466 part 2 D4): a working-state family, the ordinals of
    /// the Origin arguments the completion owner supplied at a Type node, an <see cref="OrdinalSet"/> row in the node's module's
    /// NodeColumns at its SyntaxId. A row of an earlier pass reads none, and the library's rows are released at its freeze
    /// (NodeColumns.Freeze).</summary>
    private readonly struct CompletedArgumentRows(Binding binding)
    {
        internal void Add(Koto node, int ordinal)
        {
            ref var row = ref HirTables.Of(node).Families.CompletedArguments.Ref(node.SyntaxId, binding);
            var words = row.Words;
            row = row.Union(binding.SingleBinder(ordinal), ref words, out _);
        }

        internal OrdinalSet Of(Koto node) => node.SyntaxOwner is { } table ? HirTables.In(table).Families.CompletedArguments.Get(node.SyntaxId, binding) : default;
    }

    // SPEC 15.3.5: the slots of a schema an Origin names, each operand of an intersection ("gives its use to each operand"; Intersect
    // keeps operands atoms) then each slot whose Origin it is, in that order. The one slot match of the requirement walk's joins
    // (AccumulateOrigin) and a stored projection's absorption (G1466 part 2); it allocates nothing.
    private struct SlotMatch
    {
        private readonly BoundOrigin origin;
        private readonly IReadOnlyList<OriginParameter> slots;
        private int operand;
        private int slot;

        internal SlotMatch(BoundOrigin origin, DeclarationSchema schema) => (this.origin, this.slots, this.operand, this.slot) = (origin, schema.Origins, 0, -1);

        public readonly OriginParameter Current => this.slots[this.slot];

        public readonly int Ordinal => this.slot; // Current's ordinal in the schema's Origins.

        public readonly SlotMatch GetEnumerator() => this;

        public bool MoveNext()
        {
            var intersection = this.origin.Kind == OriginKind.Intersection;
            for (var operands = intersection ? this.origin.Operands.Count : 1; this.operand < operands; (this.operand, this.slot) = (this.operand + 1, -1))
            {
                var atom = intersection ? this.origin.Operands[this.operand] : this.origin;
                while (++this.slot < this.slots.Count)
                {
                    if (ReferenceEquals(this.slots[this.slot].Origin, atom))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
