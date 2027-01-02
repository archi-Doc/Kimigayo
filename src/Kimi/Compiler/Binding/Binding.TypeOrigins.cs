// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The sites in local annotations whose declarations have not formed their rows yet (SPEC 15.6.1, 15.4.4; R7-O2 A4-L, PLAN G2995).
    // - Contract: FormAtSite, the one door of the rows a written Type owes at its own site, appends each site inside a local's annotation, with
    //   the local and what forms its rows, in place of forming them; that local's declaration (RetainLocalWellFormedness) forms the rows at
    //   its own sites, its only input, and removes them. A declaration nested in an initializer forms and removes its own first.
    // - Invariants: a site appears once per completion of its node and per member that forms rows there; no reader but the declaration's step;
    //   ResetPass clears it, so an entry a demand completed for a declaration that did not bind outlives no pass.
    private readonly List<(VariableKoto Local, Koto Site, Action<Binding, BoundType, Koto> Form)> localSites = new();

    // The layers whose rows wait for clause binding to end (SPEC 15.6.1, 15.6.5; DECISIONS R7-M348).
    // - Contract: RetainLayerOutlives, while clauses are open (ClausesOpen), appends its layer here in place of forming the rows (no
    //   row has a Condition from an admitted set whose clauses are not all bound, AddRow), with the body it is formed in
    //   (formingBody); FormDeferredLayers forms them, in order, each in its body, where the clauses' Types are published (PublishStatedTypes:
    //   before PublishFormations and after each rank of BindBodyFunctionConstraints): the same formation moved in time, never in site (its body is carried).
    // - Invariants: a selection query appends none (querying); ResetPass clears it.
    // - Kept with clausesBindable (DECISIONS R7-M640): a demand would bind every premise of the scope at the first Type formed in it.
    private readonly List<(BoundType Type, Koto Use, OriginDischarge Discharge, ExecutableBody Body)> deferredLayers = new();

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

    // SPEC 15.3.1 Path segments: the slots that the braces on a Type name can fill, those of the header of the declaration that the name denotes,
    // never of the Type that it results in; none for an associated Type, a Type parameter, a primitive, a Contract and its Self.
    private static IReadOnlyList<string> OwnOrigins(TypeSemanticsKoto annotation)
        => HirTables.Symbol(UnwrapTypeSyntax(annotation))?.Declaration is DeclarationContainerKoto { OriginNames: var own } ? own : [];

    // SPEC 15.3.1: the slot of a header `own` that entry `index` fills, or -1: a header with one slot takes one unnamed entry, one with several takes
    // each slot by its name, once.
    private static int SlotOf(IReadOnlyList<string> own, OriginEntry[] entries, int index)
    {
        var name = entries[index].Slot;
        for (var i = 0; i < index; i++)
        {
            if (entries[i].Slot == name)
            {
                return -1; // The slot is written twice, or a second entry names none.
            }
        }

        for (var i = 0; i < own.Count; i++)
        {
            if (name is null ? own.Count == 1 : own.Count > 1 && own[i] == name)
            {
                return i;
            }
        }

        return -1;
    }

    // SPEC 15.3.1: the written Type below the transparent wrappers of `use` whose name has braces, or null where it has none.
    private static TypeSemanticsKoto? BracedName(Koto use)
    {
        for (Koto? node = use; node is not null; node = TypeKoto.TransparentInner(node))
        {
            if (node is TypeSemanticsKoto { HasOrigin: true } name)
            {
                return name;
            }
        }

        return null;
    }

    // Whether a written Origin atom is the spelling `static`, parentheses aside (SPEC 15.2.3), never a name whose Origin is `static`.
    private static bool SpellsStatic(TypeSemanticsKoto annotation)
        => annotation.OriginExpression is { } expression && KotoHelper.UnwrapParentheses(expression) is IdentifierNameKoto { IdentifierName: "static" };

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

    // The kind of the entry of a written list that a node stands in, or null outside every list.
    private static OriginEntryKind? EntryKindOf(Koto node)
    {
        for (; node.Parent is { } parent && parent is not DeclarationKoto; node = parent)
        {
            foreach (ref readonly var entry in EntriesOf(parent))
            {
                if (ReferenceEquals(entry.Value, node))
                {
                    return entry.Kind;
                }
            }
        }

        return null;
    }

    // SPEC 15.3.5, Phantom Origins' last sentence (PLAN G2278): a virtual slot is no storage and does not by itself remove a Phantom slot's
    // invariance, so a join at Virtual into a Phantom slot (OriginParameter.Phantom, GenericSlot.Phantom) is none, its variance and its
    // occurrence alike. The Fields' walk alone writes what Phantom reads, before the virtuals in each visit, so a slot that storage reaches
    // later is joined at that later visit (monotone).
    private static bool JoinsAt(StoragePosition position, bool phantom) => position != StoragePosition.Virtual || !phantom;

    // What an occurrence below `layers` joins into the slot it names (PositionLayers): a way to it, or that a signature names it.
    private static PositionLayers ToSlot(PositionLayers layers)
        => (layers & ~WrittenThrough) == PositionLayers.None ? layers | PositionLayers.Inline : layers;

    // A slot's facts once every way to it is known (SolveSlotProperties' phase 1): where neither a way nor a signature names it, no Field shows it
    // to be stored, and it stands where the value stands, a Phantom one as what an unsafe body may write.
    private static PositionLayers Unshown(PositionLayers slot, bool phantom)
        => slot != PositionLayers.None ? slot : phantom ? WrittenThrough | PositionLayers.Inline : PositionLayers.Inline;

    // A declaration whose storage leads to projections without end keeps none (DeclarationSchema.IsKeptPast).
    private static void KeepNone(DeclarationSchema schema, ref bool changed)
    {
        changed |= !schema.IsKeptPast;
        schema.IsKeptPast = true;
        schema.Kept.Clear();
    }

    // Joins what stands at an occurrence of a Type parameter into its slot (AccumulateLayers).
    private static void AddLayers(BoundType type, DeclarationSchema schema, PositionLayers layers, ref bool changed)
    {
        for (var i = 0; type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && i < schema.GenericSlots.Count; i++)
        {
            if (schema.GenericSlots[i] is var slot && ReferenceEquals(slot.Symbol, type.Symbol!.Root) && (ToSlot(layers) & ~slot.Layers) != 0)
            {
                slot.Layers |= ToSlot(layers);
                changed = true;
            }
        }
    }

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

    // SPEC 8.1.1, 8.1.2: what a part is an occurrence of: a made target (TyCtxt.TargetOf) of a projection is one of the projection, which an instance
    // can make an owner Type, its own target; the target of a parameter names its slot already (BindingSymbol.Root).
    private static BoundType OccurrenceOf(BoundType type)
    {
        while (type is { Kind: BoundTypeKind.TargetProjection, Stands: { Kind: not BoundTypeKind.Parameter } whole })
        {
            type = whole;
        }

        return type;
    }

    private BoundType WithOrigins(BoundType type, BoundOrigin? origin, ReadOnlySpan<BoundOrigin> arguments)
        => type.Kind == BoundTypeKind.SemanticsAdaptation ? this.TransformFamily(type, FamilyTransform.Origin, origin)!
            : this.types.Rebuild(type, (BoundType[])type.Components, origin, arguments);

    // SPEC 15.3.1, 9.7.2: the Type that a name denotes with the Origins that its braces write, the one owner of the question which slot an entry
    // fills (SlotOf). Every other slot keeps what it has: `Self`'s binding, the environment's, or null, which is omitted like a slot of a Type
    // written without braces (CompleteOrigins). Each entry is bound, its failure its own (SPEC 23.1.2); a list that does not fit the slots is one
    // InvalidOriginBinding_Kd at the Type. An associated Type's name has applied its own list (ApplyFamily).
    private BoundType? FillSlots(BoundType type, TypeSemanticsKoto annotation, Koto use, BindingScope scope)
    {
        if (UseNode(annotation) is var name && HirTables.Symbol(name) is { Kind: BindingSymbolKind.AssociatedType } && ListOf(name, out var writer) is not null &&
            ReferenceEquals(writer, annotation))
        {
            return type;
        }

        var entries = annotation.OriginEntries!.Items;
        if (Array.Exists(entries, static x => x.Kind != OriginEntryKind.Reference) && OnSubject(annotation))
        {
            return this.Record(use, BindingRequirement.InvalidOrigin, []); // SPEC 8.5.4: a family alone is applied for every Origin.
        }

        var own = this.NamedAliasOf(annotation) is null ? OwnOrigins(annotation) : []; // An alias has no header (SPEC 18.2.1).
        var arguments = (BoundOrigin[])type.OriginArguments;
        var count = Math.Max(arguments.Length, type.Symbol?.Schema?.Origins.Count ?? 0);
        var length = Math.Max(count, own.Count); // A Slice's slot is its own Origin, not an argument.
        var slots = this.originScratch.Rent(length);
        Array.Clear(slots, 0, length);
        try
        {
            arguments.CopyTo(slots, 0);
            var (fits, bound) = (true, true);
            for (var i = 0; i < entries.Length; i++)
            {
                var slot = SlotOf(own, entries, i);
                var origin = this.WrittenOrigin(entries[i], scope);
                fits &= slot >= 0;
                bound &= origin is not null;
                if (slot >= 0)
                {
                    slots[slot] = origin!;
                }
            }

            return !fits ? this.Record(use, BindingRequirement.InvalidOrigin, [])
                : !bound ? null
                : type.Kind == BoundTypeKind.Slice ? this.WithOrigins(type, slots[0], []) : this.WithOrigins(type, type.Origin, slots.AsSpan(0, count));
        }
        finally
        {
            this.originScratch.Return(slots, clearArray: true);
        }
    }

    private BoundType? CompleteOrigins(BoundType type, TypeSemanticsKoto? annotation, Koto use, BindingScope scope, TypeBindingContext context)
    {
        if (HirTables.Symbol(UseNode(use)) is { Kind: BindingSymbolKind.AssociatedType } && ListOf(use, out var writer) is not null &&
            !ReferenceEquals(writer, use))
        {
            return type; // SPEC 8.5.4: the name of a family, applied (ApplyFamily): the node that writes its list completes the Type, once.
        }

        if (annotation is not null && Unread(annotation))
        {
            return null; // The record of a declaration that Binding cannot read yet stands (PrepareOriginDeclarations).
        }

        // SPEC 15.3.1: the Origins on a Type name fill slots of the Type it denotes, first; those on a layer (`written`) are the layer's own.
        var named = annotation is { HasOrigin: true } && (annotation.Type is null || annotation.IsTransparentWrapper);
        if (named)
        {
            if (this.FillSlots(type, annotation!, use, scope) is not { } filled)
            {
                return null;
            }

            type = filled;
        }

        // SPEC 15.3.1: a layer that takes an outer Origin: a borrow, a Slice or an application `s/U`, and a written Type parameter, which here is
        // a pair binder's layer or carries Origin arguments.
        var written = !named && annotation is { HasOrigin: true };
        if (IsBorrow(type.Semantics) || type.Kind is BoundTypeKind.Slice or BoundTypeKind.SemanticsApplication || (type.Kind == BoundTypeKind.Parameter && written))
        {
            var origin = written ? this.WrittenOrigin(annotation!.OriginEntries!.Items[0], scope) : type.Origin;
            if (written && type.Kind == BoundTypeKind.Parameter)
            {
                this.AddObligation(new(BindingObligationKind.TypeFormation, use, BindingDeadline.Definition, type));
            }

            if (origin is null && !written && !context.SuppressOuter)
            {
                var at = new UseScope(use);
                if (type.Kind == BoundTypeKind.SemanticsApplication && !context.Direct && context.Position is not (TypePosition.Local or TypePosition.Result) &&
                    !(context.Position == TypePosition.Parameter && this.PairSlotCases(type, ref at, default) != SlotPresence.Never) &&
                    !(context.Position == TypePosition.Given && SuppliesOrigin(use, -1, context.Owner)) && !IsBorrow(this.WithHead(type, scope).Semantics))
                {
                    // Definition proof must show this position needs no borrow Origin. A Local, a Result, an input whose layer is a borrow in
                    // some case, a Given row whose owner supplies the Origin and a layer that is one borrow (8.2.3) complete it by their rows
                    // (SPEC 15.4.2; 8.1.2: `s/U` follows the position rules symbolically).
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

            // SPEC 15.2.3: the one check on an Origin `static` in a Type: an exclusive layer whose own annotation spells `static`, at
            // its own node. A pair layer, and a layer whose Origin is `static` by a name, a rule or a substitution, is valid: no value of
            // it exists.
            if (written && IsExclusive(type.Semantics) && SpellsStatic(annotation!))
            {
                return this.Record(use, BindingRequirement.InvalidOrigin, []);
            }

            var supplied = named; // A Slice's, which FillSlots supplied.
            if (!ReferenceEquals(origin, type.Origin))
            {
                type = this.WithOrigins(type, origin, (BoundOrigin[])type.OriginArguments);
                supplied = true;
            }

            // A conditional pair slot exists only in admitted borrow cases. Its payload keeps its own Origins
            // in every case, but value/object cases impose no outlives relation to an inactive outer slot. A nested signature's input (an
            // anonymous function's or a Function Type's parameter) forms none: its well-formedness is a premise of that signature (R2) and
            // an obligation of each call (RequireInputPremises), never a relation of the body it is written in (SPEC 15.3.4, 15.6.1), but for
            // a part of a projection (Projected), which no call can see: it is owed outside that signature (OutsideInputs).
            // A transparent wrapper returns its inner node's Type, whose well-formedness that node formed: it forms the relation only
            // when it supplies the outer Origin itself (SPEC 23.1.2: one requirement, one record), and a layer whose wrapper supplies its
            // outer Origin (none written, SuppressOuter) has none to relate; nor has a layer of a test's or cast's target, completed as `static`
            // over a Type that is `static` too, or left undecided (SPEC 13.6.5). This is the one site rule of a layer's rows (PLAN G412);
            // when they are formed is FormAtSite's.
            if (origin is not null && (supplied || TypeKoto.TransparentInner(use) is null) && context.Position != TypePosition.TestTarget &&
                context is not { Position: TypePosition.Parameter, Owner: FunctionKoto { IsAnonymous: true } or FunctionTypeKoto, Projected: false })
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
            if (written)
            {
                return this.Record(use, BindingRequirement.InvalidOrigin, []); // SPEC 5.7: a raw layer states no Origin; its entries are not looked up.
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

            // The node that fills the last slot, written or omitted, forms the Type: a name whose slots a wrapper completes (SuppressOuter) does not.
            var open = LeavesSlotOpen(target);
            var completes = open ? !context.SuppressOuter : named;
            if (open && completes)
            {
                var arguments = this.originScratch.Rent(count);
                Array.Clear(arguments, 0, count);
                try
                {
                    for (var i = 0; i < target.OriginArguments.Count; i++)
                    {
                        arguments[i] = target.OriginArguments[i];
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
            // Type, above; a construction, FormCallClauses; a member's, TypeSideMember). A part of a projection's subject or Contract reference
            // (Projected) is formed with them (FormAssociatedProjection). A projection or a family's
            // application owes at its own node, wherever it stands, what it resolves to (BindAssociatedProjection). A local's annotation and
            // a nested signature's result are formed whole by their own entries (AddTypeClauseObligations), over the resolved Type, which
            // holds no argument of a subject that a projection drops, and a signature's input is its premise.
            if ((completes || (!objectLayer && TypeKoto.TransparentInner(use) is null)) && !QualifiesPath(use) &&
                !context.Projected && StandsInExpression(use, context))
            {
                this.FormWrittenClauses(target, use);
            }
        }

        this.CompleteLevels(use, type);
        return type;
    }

    // The Type of an occurrence that is formed outside BindType, with its levels.
    private BoundType? PublishLevels(Koto use, BoundType? type)
    {
        var published = this.PublishType(use, type);
        if (published is not null && !Withheld(use, published))
        {
            this.CompleteLevels(use, published);
        }

        return published;
    }

    // The levels of a written Type below its occurrence `use`: transparent syntax exposes the same completed Type as its normalized owner, and each segment of its path that
    // encloses it has its part of it, whose Constraints are judged there (JudgeOccurrence). One before an alias stays as it is formed (temporary: PLAN G4398): the alias's Type may be
    // another application of the same Container, or none of it.
    private void CompleteLevels(Koto use, BoundType type)
    {
        var node = use;
        for (; TypeKoto.TransparentInner(node) is { } inner; node = inner)
        {
            Complete(inner, type);
        }

        this.CompleteRootedLevels(node, type);
        if (!LeavesSlotOpen(type) && this.NamedAliasOf(node) is null && this.EnclosingSegment(node, type) is var (segment, part))
        {
            this.CompleteLevels(segment, Complete(segment, part));
        }
    }

    // SPEC 9.7.2, 15.3.1, 15.4.2: the segment that encloses the component `name` of a path, with its part of the component's completed Type `type`, the slots behind the component's own.
    // None before a projection, which stands for a Type of its own, maybe nested in another Type of the same Container (SPEC 8.5.2), and before a base clause, where an expression
    // leaves the slot open (temporary: PLAN G3752).
    private (Koto Segment, BoundType Type)? EnclosingSegment(Koto name, BoundType type)
        => ContainerPath(name) is MemberAccessKoto { Left: { } segment } path && HirTables.LookupOf(path) != PathEnd.Projection && HirTables.TypeOf(segment) is { } outer &&
            type.Symbol?.Declaration is DeclarationContainerKoto declaration && ReferenceEquals(outer.Symbol?.Declaration, declaration.Parent)
            ? (segment, this.WithOrigins(outer, outer.Origin, ((BoundOrigin[])type.OriginArguments).AsSpan(declaration.OriginNames.Count))) : null;

    // SPEC 9.6: the levels between a root-name form and its application are the form, as an application without the root is: each forms the
    // completed Type of a written Type or a Contract reference (FormedTypeRows) with the form's symbol.
    private void CompleteRootedLevels(Koto form, BoundType type)
    {
        for (var level = form is SyntaxFormKoto && ContractApplication(form) is not null ? form.TypeComponent(0) : null; level is not null; level = level is GenericsKoto ? null : level.TypeComponent(0))
        {
            HirTables.WriteSymbol(level, HirTables.Symbol(form));
            FormedTypeRows.Add(level, this.formingBody);
            Complete(level, type);
        }
    }

    // SPEC 15.6.1: the well-formedness of the completed layer `type` at `use` (WellFormedLayer), its outer Origin its own: each Origin its
    // target stores outlives that Origin (RetainInnerOutlives), in the layer's cases, discharged as the caller's position takes it. The one
    // formation of a layer's rows: at the layer's binding (CompleteOrigins), or for a local's annotation at its declaration
    // (RetainLocalWellFormedness); a layer completed while clauses are open, right after them (FormDeferredLayers).
    private void RetainLayerOutlives(BoundType type, Koto use, OriginDischarge discharge)
    {
        if (this.ClausesOpen)
        {
            Debug.Assert(!this.querying, "A selection query defers no layer (querying; InternalInvariant; PLAN G2945).");
            this.deferredLayers.Add((type, use, discharge, this.formingBody)); // Kept with clausesBindable (deferredLayers; DECISIONS R7-M640).
            return;
        }

        // A written Type's own layer at its use, in no comparison (default), as its retention below: WellFormedLayer's, so an annotated original
        // `s{b}/T` too (SPEC 8.1.2). An original without an annotation has the Origin of its argument, which formed the relation.
        var formation = new UseScope(use);
        if (type.Origin is not null && this.WellFormedLayer(type, ref formation, default) is { } layer)
        {
            this.RetainInnerOutlives(layer.Target, layer.Outer, ref formation, discharge, RequiredCondition(layer.Condition));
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

    // The one binding of an entry of a written list. A declared Name binds as a use of itself; one that was
    // refused keeps its record, which a binding would clear, and is what each use of it is (UnknownOrigin); `own` and `_` name none. Null when the atom
    // failed otherwise (its own record), but where the Type forms with an Origin that rests on that record too (FormsOverFailure).
    private BoundOrigin? WrittenOrigin(in OriginEntry entry, BindingScope scope)
        => (entry.Kind == OriginEntryKind.Unused ? null :
                entry.Kind == OriginEntryKind.Declaration && (entry.Value is not IdentifierNameKoto name || this.RefusalOf(name) is not null) ? this.UnknownOrigin(entry.Value as IdentifierNameKoto)
                    : this.BindOrigin(entry.Value, scope)) ??
            this.OriginOverFailure(entry.Value, scope);

    // SPEC 23.1.2: the Origin that is not known in the place of `failed`, a written entry or a Type that omits an Origin it owes (OmittedOrigin): it rests on
    // the record there. Null where that has no record, or where the Type does not form over it, as none does over its own circle (`x: ref{x}/i32`).
    private BoundOrigin? OriginOverFailure(Koto failed, BindingScope scope)
        => this.FormsOverFailure(failed, scope) && this.ReportedRecord(failed) is { } record && this.RecordedFailure(record) != BindingRequirement.Cycle
            ? this.OriginAtom(record, OriginKind.Unbound, 0) : null;

    // SPEC 23.1.2: whether a Type forms over an entry of it that failed, so that what does not read the entry is still judged: where it is bound once and not
    // compared whole. That is a stored Type (a Field's, a payload's, a base), a specification's right-hand side, an alias's target and a literal's header; and
    // a header that is bound first to find its original, whose search reads no Origin (SPEC 8.13.1, 6.4.2). Elsewhere a local that is demanded ahead of
    // its statement is bound again there only where its Type did not form (BindVariable), and a named header, an accessor, an effect selector and a
    // conformance compare the whole Type.
    private bool FormsOverFailure(Koto entry, BindingScope scope) => OriginOwner(entry) switch
    {
        FunctionKoto { IsAnonymous: false } => this.AwaitingHeader(scope) is { } header && InInheritedContract(entry, (FunctionKoto)header.Owner),
        PropertyKoto { Parent: StructKoto } field => IsStoredVariable(field),
        FunctionKoto or AliasKoto or { Akind: KotoKind.EnumCase } => true,
        StructKoto { BaseClause: { } clause } => IsWithin(entry, clause),
        IsKoto { IsAssociatedConstraint: true } specification => IsWithin(entry, specification.Right),
        _ => false,
    };

    // SPEC 23.1.2: the Origins written on `syntax`, which formed no Type: none depends on that failure, so each that this binding of the node left
    // unbound binds here, its failure its own; a raw layer's braces are its own error, as on one that forms. A list that the gate refused (Unread) is
    // not read.
    private void BindLeftOrigins(Koto syntax, BindingScope scope)
    {
        if (syntax is TypeSemanticsKoto { HasOrigin: true } annotation && Unread(annotation))
        {
            return;
        }

        if (syntax is TypeSemanticsKoto { HasOrigin: true, SemanticsKind: SemanticsKind.Raw } raw)
        {
            this.Record(raw, BindingRequirement.InvalidOrigin, []);
            return;
        }

        foreach (ref readonly var entry in EntriesOf(syntax))
        {
            if (HirTables.State(entry.Value) != BindingState.Resolved)
            {
                this.WrittenOrigin(entry, scope);
            }
        }
    }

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
            if (origin.Projection is { } inner ? !this.FixedNodes(inner) : !FixedIn(origin, this.formingBody))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.6.4, 8.2.3, 15.2.3 (PLAN G4437): `type`, what the call `use` gives to the body around it, with each projection's atom in it read there (AtomsAtUse, below), so that no
    // region of that body lies inside an atom of a value, whose readers would miss it. Every kind of call publishes its result through it, and the call alone compares an atom
    // whole: one projection is one atom. A signature in `type` is a contract and keeps its own.
    private BoundType AtomsAtUse(BoundType type, Koto use)
    {
        foreach (var origin in this.SummaryOf(type).Nodes)
        {
            if (origin.Projection is { } projection && !this.FixedNodes(projection))
            {
                var query = this.rewrittenParts.Begin(this.storageVersion);
                try
                {
                    return new TypeAtUse(this, use, query).Part(type, OriginVariance.Covariant);
                }
                finally
                {
                    this.rewrittenParts.End(query);
                }
            }
        }

        return type;
    }

    private struct TypeAtUse(Binding binding, Koto use, uint query) : IPartRewrite
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1) => binding.AtomsAtUse(origin, use);

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default)
        {
            if (!binding.rewrittenParts.TryGet(part, query, out var read))
            {
                read = part.CarriesOrigin && part.Kind is not (BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure) ? binding.RebuildEachPart(part, variance, ref this) : part;
                binding.rewrittenParts.Set(part, query, read);
            }

            return read!;
        }
    }

    // SPEC 8.2.3, 15.2.3 (PLAN G2414): `origin` with each projection's atom in it, itself or a meet's operand, read at `use`: the atom of the projection read there
    // (RegionValuesAt) where that names Origins fixed in the forming body alone, the only ones a premise states it over; else the meet of its parts (AtomParts), each read so,
    // which it outlives in every Semantics case. Asked while the body forms alone (FixedIn): a later reader images an atom and never splits it (RegionValueAtUse). A row is split
    // by its cases (AddAtomRow).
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

    // What a layer of its own puts at the positions of a Type's target (PositionLayers); its own have Exclusive of that, which it is, and no more, for
    // it does not stand above them. It is WrittenThrough where it is written through in some case, BelowRaw for a raw layer, for code may write through the
    // pointer that a value keeps (SPEC 15.3.5, 15.6), else a shared one (SPEC 15.6.2: `rc` and `arc` too).
    private PositionLayers LayersOf(BoundType type)
    {
        const SemanticsMask shared = SemanticsMask.Ref | SemanticsMask.ObjRef | SemanticsMask.Rc | SemanticsMask.Arc;
        var semantics = TryPairLayer(type, out _, out _) ? this.LayerAdmitted(type) : type.Semantics.ToMask() & (shared | SemanticsMask.Uniq | SemanticsMask.ObjUniq);
        return type.IsPointer || type.Kind == BoundTypeKind.KeptPointer ? BelowRaw : (semantics & ~shared) != 0 || (type.IsPairLayer && semantics == SemanticsMask.None) ? WrittenThrough | PositionLayers.BelowExclusive
            : semantics != SemanticsMask.None || type.Kind == BoundTypeKind.Slice ? PositionLayers.BelowShared : PositionLayers.None;
    }

    // SPEC 15.6.4 (PLAN G3008): one stored Type's visit of the slot fixed point for each slot's Layers, a walk beside the variance's over stored
    // content: a virtual slot is no storage, and a callable's signature stores nothing, so what it names has Signature alone, whatever stands
    // above the callable, with Gives once every other fact is final. Each distinct part once per state of what stands above it.
    // A slot of a nested declaration is read as it stands, one without a fact not at all: it only gains, and its consumers are visited again.
    // SPEC 8.5.4 (PLAN G4072): a projection that the declaration leaves one (StoredForm) is one part more of it (DeclarationSchema.Kept), with its variance, and
    // what its subject and its arguments name stands there too (AddProjected). The walk goes on into what each one that a nested declaration keeps is there. visitedParts has a bit
    // for each of the eight states with each polarity, and one more for each state in which AddProjected met the part.
    private bool AccumulateLayers(BoundType type, SlotPropertyWork work)
    {
        var changed = false;
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.LayersPart(type, work, PositionLayers.None, 1, 0, ref changed, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        return changed;
    }

    private void LayersPart(BoundType type, SlotPropertyWork work, PositionLayers above, int polarity, int kept, ref bool changed, uint query)
    {
        var schema = work.Schema;
        if ((above & Signed) != 0 && (above & ~Signed) != 0)
        {
            this.LayersPart(type, work, above & Signed, polarity, kept, ref changed, query); // A nested declaration both stores the slot and names it so.
            above &= ~(Signed | PositionLayers.Named);
        }

        if (above == PositionLayers.Exclusive)
        {
            this.LayersPart(type, work, PositionLayers.BelowShared | PositionLayers.Exclusive, polarity, kept, ref changed, query); // Two ways: one past a shared layer, one past none.
            above = PositionLayers.None;
        }

        var state = above switch
        {
            PositionLayers.None => 0,
            WrittenThrough => 1,
            PositionLayers.BelowShared => 2,
            PositionLayers.BelowShared | PositionLayers.Exclusive => 3,
            PositionLayers.BelowExclusive | WrittenThrough => 4,
            PositionLayers.Signature => 5,
            Signed => 6,
            BelowRaw => 7,
            _ => throw new UnreachableException(),
        };
        if (!type.CarriesOriginOrSlot || !this.FirstVisit(type, query, 1u << ((3 * state) + polarity + 1)))
        {
            return;
        }

        type = OccurrenceOf(type);
        AddLayers(type, schema, above, ref changed);
        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            if (this.KeptSlot(schema, type, ref changed) is >= 0 and var own)
            {
                var entry = schema.Kept[own];
                schema.Kept[own] = entry with { Variance = JoinVariance(entry.Variance, PolarityVariance(polarity)), Layers = entry.Layers | ToSlot(above), Carried = entry.Carried && kept != 0 };
                changed |= schema.Kept[own] != entry;
            }

            if ((above & Signed) == 0)
            {
                AddProjected(type, 1u << (24 + state), ref changed);
                return;
            }
        }

        // The declaration does not show what a stored Closure holds. A Function Item's signature is read as one that gives.
        PositionLayers? alone = (above & Signed) != 0 ? above
            : type.Kind == BoundTypeKind.FunctionItem || (type.Kind == BoundTypeKind.Function && this.slotPhase == 3 && this.Gives(type, binder: null)) ? Signed
            : type.Kind == BoundTypeKind.Function ? PositionLayers.Signature : null;
        var layers = type.Kind == BoundTypeKind.Closure ? WrittenThrough : this.LayersOf(type);
        var below = alone ?? Under(above, layers);
        if (type.Origin is { } origin)
        {
            AddLayers(origin, schema, alone ?? Under(above, layers & PositionLayers.Exclusive), ref changed);
        }

        var (parts, declared) = (this.PartsOf(type), DeclaredSlots(type));
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            PositionLayers? slot = alone is null && i < declared?.Origins.Count ? Shown(declared.Origins[i].Layers, declared.Origins[i].Phantom) : null;
            if (Nested(below, slot) is { } at)
            {
                AddLayers(parts.Origins[i], schema, at, ref changed);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            PositionLayers? slot = alone is null && i < declared?.GenericSlots.Count ? Shown(declared.GenericSlots[i].Layers, declared.GenericSlots[i].Phantom) : null;
            if (Nested(below, slot) is { } at)
            {
                this.LayersPart(parts.Types[i], work, at, ComposePolarity(polarity, this.PartVariance(type, i, this, null, default)), kept, ref changed, query);
            }
        }

        if (alone is null && declared is { Keeps: true })
        {
            this.keptAsked = true;
            if (kept == KeptLimit || declared.IsKeptPast)
            {
                KeepNone(schema, ref changed);
            }

            ConstraintProof? premises = null;
            for (var i = 0; !schema.IsKeptPast && i < declared.Kept.Count; i++)
            {
                var one = declared.Kept[i];
                if (Nested(below, one.Layers) is { } at && this.KeptForm(one.Projection, type, work) is { } form && (kept != 0 || this.StandsAt(form, one.Carried, type, work, ref premises)))
                {
                    var own = kept == 0 && !one.Carried && ReferenceEquals(form, this.StoredType(one.Projection, type)); // `T.Label` of a `Tray<T>` is that projection here too, not a part of what one gives.
                    this.LayersPart(form, work, at, ComposePolarity(polarity, one.Variance), own ? 0 : kept + 1, ref changed, query);
                }
            }
        }

        // Joins what stands above a stored projection into each slot that it names, at any depth.
        void AddProjected(BoundType part, uint visit, ref bool changed)
        {
            if (!part.CarriesOriginOrSlot || !this.FirstVisit(part, query, visit))
            {
                return;
            }

            AddLayers(part, schema, above, ref changed);
            if (part.Origin is { } origin)
            {
                AddLayers(origin, schema, above, ref changed);
            }

            for (var i = 0; i < part.OriginArguments.Count; i++)
            {
                AddLayers(part.OriginArguments[i], schema, above, ref changed);
            }

            for (var i = 0; i < part.Components.Count; i++)
            {
                AddProjected(part.Components[i], visit, ref changed);
            }
        }

        // The facts of a nested declaration's slot. While the ways to `schema`'s are looked for (phase 0), one that no Field shows (Unshown) is no way.
        PositionLayers Shown(PositionLayers slot, bool phantom)
            => this.slotPhase == 0 && phantom && (slot & PositionLayers.Inline) != 0 ? PositionLayers.None : slot;

        // What stands above an argument below `own` that fills a declaration's slot, or none (null); null where the slot has no fact yet (Unshown).
        static PositionLayers? Nested(PositionLayers own, PositionLayers? slot)
            => slot is not { } reached ? own : reached == PositionLayers.None ? null
                : Under(own, AtSlot(reached)) is var at && OriginPlace.Holds(at) ? at : at & Signed;
    }

    // SPEC 8.3.3, 8.5.2 (PLAN G4270, G4338): whether `form`, what a nested declaration keeps, is a Type at `type`, which the declaration of `work` writes: a line that it forgets has its record
    // there. A projection of the nested one's own has evidence here. A carried one is kept by a Type that the nested one's premises give: nobody writes it, so no record would stand for it, and
    // what it is rests on those premises. So each of them is proven at `type` (`premises`, asked once), by what this scope has, which is finite: a carried part is one of finitely many classes.
    private bool StandsAt(BoundType form, bool carried, BoundType type, SlotPropertyWork work, ref ConstraintProof? premises)
    {
        var (scope, judging) = (this.scopes[work.Owner], this.JudgingFacts);
        if (carried && premises is null)
        {
            this.BeginProof(work.Owner);
            premises = this.EndProof(this.EndTypeFormation(type, scope, ConstraintProof.Proven));
        }

        var stands = carried ? premises == ConstraintProof.Proven : form.Kind != BoundTypeKind.AssociatedProjection || this.HasEvidence(form, scope, work.Owner);
        this.JudgingFacts = judging; // It judges nothing: whoever judges `type` finds its own cause.
        return stands;
    }

    // What a projection that a nested declaration keeps is at `type`, a Type of it, for the declaration of `work`, which is visited again as the declarations that it names gain facts.
    private BoundType? KeptForm(BoundType projection, BoundType type, SlotPropertyWork work)
    {
        var form = this.KeptType(projection, type) is { } kept ? this.StoredForm(kept, this.scopes[work.Owner]) : null;
        if (form is null)
        {
            return null;
        }

        if (this.keptEdges.Add((work, form)))
        {
            this.slotWorkConsumer++;
            this.CollectSlotEdges(form, work);
        }

        return form;
    }

    // The entry of a projection that the declaration of `schema` keeps, which its Fields enter, a callable's signature too; -1 before the conformances stand, when it is asked for only.
    private int KeptSlot(DeclarationSchema schema, BoundType projection, ref bool changed)
    {
        for (var i = 0; i < schema.Kept.Count; i++)
        {
            if (ReferenceEquals(schema.Kept[i].Projection, projection))
            {
                return i;
            }
        }

        this.keptAsked = true;
        if (!this.keptReady || schema.IsKeptPast)
        {
            return -1;
        }

        if (schema.Kept.Count == TyCtxt.FlowBound)
        {
            KeepNone(schema, ref changed);
            return -1;
        }

        changed = true;
        schema.Kept.Add(new(projection, OriginVariance.Unused, this.slotPhase == 0 ? PositionLayers.None : Unshown(PositionLayers.None, phantom: true), Carried: true)); // Met only now, it is one that no Field shows.
        return schema.Kept.Count - 1;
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
        type = OccurrenceOf(type);
        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                var slot = schema.GenericSlots[i];
                if (!ReferenceEquals(slot.Symbol, type.Symbol!.Root) || !JoinsAt(position, slot.Phantom))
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
        // SPEC 11.6, 3.2.1: a declaration's stored Types are written, and no written Type names a Closure or a Function Item.
        if (type.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem)
        {
            throw new InvalidOperationException($"`{type}` stands in a declaration's storage (InternalInvariant).");
        }

        // Only Origins and Type Parameter slots contribute; other subtrees cannot change a summary.
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

        type = OccurrenceOf(type); // What stands in a made target stands in what it is the target of, as SlotLayer reads its own layer.

        // A Type may carry fewer or more arguments than its declaration while a pass is
        // still completing; only the slots the declaration actually owns carry requirements.
        var declared = type.Symbol?.Schema;

        // A part reached through a signature (a nested slot's stored signature, a projection's Origin argument)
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

        // An Origin argument of a projection that the declaration's scope leaves one (StoredForm) is an invariant position and no use, an
        // occurrence in every case (DECISIONS R7-M265): no declaration states its variance (SPEC 15.3.5, 8.5.4; PLAN G2270).
        for (var i = 0; type.Kind == BoundTypeKind.AssociatedProjection && i < type.OriginArguments.Count; i++)
        {
            this.AccumulateOrigin(type.OriginArguments[i], schema, 0, default, new SlotCases(true, default), inSignature, ref changed);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            // SPEC 15.3.5: a component's variance is PartVariance's at the declaring scope, the declaration's own context (B's
            // ruling (z15) 2); a slot no position uses (Unused) contributes nothing.
            var variance = this.PartVariance(type, i, this, null, default);
            if (variance == OriginVariance.Unused)
            {
                continue;
            }

            // SPEC 15.3.5 (DECISIONS BU-272): a component is reached where its holder stores it, a Function Type's parameters and
            // result in a signature and a Type argument where its declaration stores the parameter, and the walk passes at the weaker
            // position.
            var sign = ComposePolarity(polarity, variance);

            // An argument beyond its declaration's slots, while a pass still completes (:459-460), is walked as written, as its
            // variance is.
            var argument = type.Kind == BoundTypeKind.Constructed && declared is { } stored && i < stored.GenericSlots.Count ? stored.GenericSlots[i] : null;
            var component = type.Kind switch
            {
                BoundTypeKind.Function => StoragePosition.Signature,
                BoundTypeKind.Constructed => argument?.Position ?? StoragePosition.Stored,
                BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.AssociatedProjection
                    or BoundTypeKind.RestedProjection or BoundTypeKind.Slice or BoundTypeKind.Array or BoundTypeKind.Dictionary => StoragePosition.Stored,
                _ => throw new InvalidOperationException($"`{type}` ({type.Kind}) holds components no storage row covers (InternalInvariant)."),
            };

            var at = component < position ? component : position;

            // SPEC 8.1.1, 8.1.2 (G1466b): a Constructed argument's outer Origin is reached where its declaration stores the pair
            // (OuterPosition, never above Position); every other part's layer at `at`.
            var outer = argument is { } slot && slot.OuterPosition < at ? slot.OuterPosition : at;
            if (argument is { KeepsQuantification: true })
            {
                var kept = new KeptQuantifications(schema);
                this.JoinNamed(type.Components[i], ref kept, query);
                changed |= kept.Changed;
            }

            this.SlotLayer(type.Components[i], schema, sign, at, outer, ref changed);
            if (this.FirstVisit(type.Components[i], query, VisitState(sign, at)))
            {
                this.SlotPropertyPart(type.Components[i], schema, sign, at, ref changed, query);
            }
        }

        // visitedParts' state of a part met at `sign` and `at`: one bit per polarity and position; an Unstored part is met at sign 0
        // only (StoragePosition.Unstored), so its one state is bit 0. A Virtual part takes Stored's bits: a virtual's walk is a query of
        // its own (VisitSlotTypes' AccumulateSlots at Virtual) whose positions never rise above Virtual, so it shares no query with them. The
        // last bit is JoinNamed's.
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

    private void ValidateStaticStorage()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is PropertyKoto property && HirTables.TypeOf(property) is { } type && IsStoredVariable(property) && this.symbols[property].Scope.Owner is GroupKoto)
            {
                if (property.TypeKoto is { } annotation && HirTables.State(annotation) == BindingState.Invalid)
                {
                    this.CompleteDependent(property, annotation);
                    continue;
                }

                // Check the stored value under the inherited premises, not the enclosing Type. Owned is the whole demand: a shared static
                // borrow is Owned, so a static that stores one is well formed (SPEC 11.8, 15.4.2; PLAN G1765).
                this.RequireConstraint(property, this.ProveOwned(type, property), this.capabilityMode);
            }
        }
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

    // SPEC 15.3.2, 15.3.4: the storage of a struct or an enum, its base Type included, and each of its other Constraints name public Origins alone: an
    // Origin that a conformance clause declares and no relation fixed is hidden there, whether it is written or a completed Type brings it. The record
    // stands at the Origin written, else at the innermost written Type whose completed Type names it. Judged once every relation of the declarations stands,
    // which a base, a payload and a Constraint are bound before. A stored part keeps its Type with an Origin that is not known in its place (SPEC 23.1.2), so that
    // whoever reads the part rests at that position alone.
    // An associated Type's specification is none of these: it names what is visible. Made with the first such Origin (OmittedOrigin): without one,
    // no Type is asked.
    private sealed class HiddenOrigins(Binding binding) : KotoVisitor
    {
        private readonly Dictionary<BoundOrigin, BoundOrigin> unknown = new(ReferenceEqualityComparer.Instance); // What stands for each hidden one of a part.
        private DeclarationContainerKoto container = null!;
        private bool brings; // Whether the completed Type around the visited node names one, or none is around it.
        private Koto? named; // The part refused last among the visited ones of a node.

        public override void Visit(Koto node)
        {
            var (beside, around) = (this.named, this.brings);
            this.named = null;

            // A path's last name and a name that takes Origins have the Type of the node around them, which is judged. A clause, its operators, a Contract
            // and a path's selector, `T.(C)`, say nothing of the Types below them.
            var within = node.Parent is MemberAccessKoto path ? ReferenceEquals(path.Right, node) : node.Parent is TypeSemanticsKoto layer && ReferenceEquals(TypeKoto.TransparentInner(layer), node);
            var use = UseNode(node);
            var silent = node is IsKoto or ParenthesizedKoto or MemberAccessKoto { Right: ParenthesizedTypeKoto } or { Akind: KotoKind.Not or KotoKind.And or KotoKind.Or } ||
                binding.PublishedPath(use, HirTables.LookupOf(use)).Symbol is { IsContract: true };
            var judged = around && !within && !silent ? HirTables.TypeOf(node) : null;
            if (judged is not null)
            {
                this.brings = Array.Exists(binding.SummaryOf(this.Completed(judged)).Nodes, Hides);
            }

            node.VisitChildren(this);
            if (node is TypeSemanticsKoto { OriginEntries.Items: var entries })
            {
                foreach (var entry in entries)
                {
                    if (HirTables.Meaning(entry.Value) is BoundOrigin origin && Hides(origin))
                    {
                        this.Refuse(entry.Value);
                    }
                }
            }

            if (judged is not null && this.brings && this.named is null)
            {
                this.Refuse(node);
            }

            this.named ??= beside;
            this.brings = around;
        }

        internal void Judge(DeclarationContainerKoto declaration)
        {
            (this.container, this.brings) = (declaration, true);
            for (var i = 0; i < declaration.ConstraintNodes.Count; i++)
            {
                if (!IsSelfConstraint(declaration.ConstraintNodes[i]))
                {
                    this.Visit(declaration.ConstraintNodes[i]);
                }
            }

            if (declaration is StructKoto { BaseClause: { } clause })
            {
                this.JudgePart(clause);
            }

            var members = new StoredSyntax(declaration);
            while (members.MoveNext())
            {
                if (members.Syntax is { } stored && this.JudgePart(stored) is { } type && members.Member is PropertyKoto property)
                {
                    HirTables.Symbol(property)!.Type = type;
                }
            }
        }

        private static bool Hides(BoundOrigin origin)
        {
            var hides = origin.Kind == OriginKind.ConstraintSet;
            for (var i = 0; i < origin.Operands.Count && !hides; i++)
            {
                hides = Hides(origin.Operands[i]);
            }

            return hides;
        }

        // A Type with a projection that names none (its record is told elsewhere) is asked as it is written.
        private BoundType Completed(BoundType type) => binding.CompleteProjections(type, this.container) ?? type;

        // The Type that a refused part has from here on, or null for one that stands as it is.
        private BoundType? JudgePart(Koto part)
        {
            this.named = null;
            this.Visit(part);
            if (this.named is null || HirTables.TypeOf(part) is not { } written)
            {
                return null;
            }

            var type = this.Completed(written);
            this.unknown.Clear();
            foreach (var origin in binding.SummaryOf(type).Nodes)
            {
                if (origin.Kind == OriginKind.ConstraintSet)
                {
                    this.unknown[origin] = binding.OriginAtom(this.named, OriginKind.Unbound, 0);
                }
            }

            type = binding.KeepOccurrence(type, this.unknown);
            HirTables.WriteMeaning(part, type);
            return type;
        }

        private void Refuse(Koto part)
        {
            binding.Record(part, BindingRequirement.InvalidOrigin, []);
            this.named = part;
        }
    }
}
