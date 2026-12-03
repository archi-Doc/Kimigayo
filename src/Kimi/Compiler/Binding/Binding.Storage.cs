// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<BoundType, AdtDef.InstanceStorage> instances = new(ReferenceEqualityComparer.Instance);
    private readonly List<DeclarationContainerKoto> storageDeclarations = new();
    private readonly List<PropertyKoto> storedFields = new();
    private readonly List<BoundEnumCase?> storedCases = new();
    private readonly List<BoundType> enumPayloadTypes = new();
    private readonly TypeMemo<BoundType, BoundType?> completedParts = new(); // CompleteProjections' results.
    private readonly TypeMemo<(BoundType Type, IntrinsicKind Kind), bool> headerParts = new(); // The Types one header walk met, each under a kind (DemandContainedHeaders).
    private bool inferringHeader; // An inferred stored Property's header is the innermost one being computed (BindHeader).

    internal int HeaderWalkWork { get; private set; } // The Types the header walks visited (TypeDagScalingTest).

    // The stored Types of a struct or enum instance: its declaration's base, Fields and Case payloads under the instance's
    // substitution. They are substituted once per pass after PrepareStorage refilled the declaration, and on every request before; an
    // instance first requested after the last pass on that request. One substitution, two forms (DECISIONS BU-41): the kept parts
    // (Parts, PartsBase; TyCtxt.StoredParts) with the raw Origins it gives, `self` as Holder and Unstated on each raw layer the declaration
    // writes without `during` (KeptType, DECISIONS BU-46), each associated projection completed as its subject specifies
    // (CompleteProjections, DECISIONS BU-50), which StoredLayer and the hold walk read, and AdtDef's view, the same Types
    // WithoutRawOrigins (DECISIONS BU-24; design-final §15): an erased instance is often the user's own
    // Type (no Origins, or only `static`), so the erasure of an AdtDef stored Type is the stored Type of the erased instance only then
    // (R5-M39). The formation owns its height refusals inside the instance collector's answer frame (Binding.TypeHeight, R7-T1) and,
    // after Binding's run, under every after-run owner (PLAN G651 U2b): a stored Type past IMPL A.4's height leaves its part null and the
    // instance's HeightLimit set, the cause every reader of the instance reads (Binding's storage walk a limit, Layout its HeightLimit),
    // so no record is made here; each return of a refused instance outside a storage walk is a read answered to the innermost after-run
    // owner (AnswerSite, R3.4), the walk's own reads answering through PrepareTypeStorage (R3.5). During the run the refusal is recorded
    // at its site, or site-less in a pass not yet framed (a1-a4), and HeightLimit stays false.
    internal AdtDef.InstanceStorage Instance(BoundType type)
    {
        var adt = type.Symbol!.Adt;
        if (!this.instances.TryGetValue(type, out var instance))
        {
            this.instances.Add(type, instance = new());
        }

        if (adt is null || instance.Version != this.storageVersion || !Current(adt.Version, this.storageVersion))
        {
            // An instance is current exactly when the ADT it was formed from is: one formed from a stale ADT (before PrepareStorage
            // refreshes it in this run) is never current, so the refreshed ADT forms it again.
            var formation = this.OpenFormation();
            try
            {
                this.Substitute(type, adt, instance);
            }
            finally
            {
                instance.HeightLimit = this.CloseAnswer(formation); // No throw leaves it open (as InstanceCollector.Run's frame).
            }

            instance.Version = adt is not null && Current(adt.Version, this.storageVersion) ? this.storageVersion : 0;
        }

        if (instance.HeightLimit && this.storageStack.Count == 0)
        {
            this.AnswerSite(type); // PLAN G651 U2b R3.4: a read of the refused instance, fresh or memoized, outside a storage walk.
        }

        return instance;
    }

    // SPEC 8.2.3, 5.7 (DECISIONS BU-50): a stored part's Type under an instance (a Field, a Case payload, a base clause) as a reader
    // outside a body reads it (a body reads PartTypeIn): its kept part without the Unstated mark, so every reader gets the one
    // producer's Type (KeptType, its projections completed); null where it does not substitute.
    internal BoundType? StoredType(Koto syntax, BoundType owner) => WrittenType(syntax) is { } written ? this.PartType(written, owner) : null;

    // SPEC 15.3.2, 5.7: the struct or enum whose storage contains a node: a stored Field's Type, an enum Case's payload or a base
    // clause, read from OriginOwner and the owners' published members; null for any other position, such as an accessor signature or
    // an attached relation. The one storage predicate: the raw `self` test and the storage Origin checks read it.
    private static DeclarationContainerKoto? StorageType(Koto use)
    {
        var owner = OriginOwner(use);
        if (owner is PropertyKoto { DeclarationKind: PropertyDeclarationKind.Let or PropertyDeclarationKind.Var, Parent: StructKoto structure } property)
        {
            return IsWithin(use, property.TypeKoto) ? structure : null;
        }

        // A Case's payload list is an inner form of the same kind as the Case.
        while (owner is { Akind: KotoKind.EnumCase, Parent: { Akind: KotoKind.EnumCase } outer })
        {
            owner = outer;
        }

        if (owner is { Akind: KotoKind.EnumCase, Parent: EnumKoto enumeration })
        {
            return enumeration;
        }

        return owner is StructKoto { BaseClause: { } clause } declared && IsWithin(use, clause) ? declared : null;

        static bool IsWithin(Koto node, Koto? root)
        {
            for (var current = node; current is not null; current = current.Parent)
            {
                if (ReferenceEquals(current, root))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The Type a Field or Case payload declaration writes, before any instance substitutes it; null for none.
    private static BoundType? WrittenType(Koto? declaration) => declaration?.BoundType ?? (declaration as PropertyKoto)?.BoundSymbol?.Type;

    private static bool IsStoredVariable(Koto node)
        => node is VariableKoto && node is not PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement };

    private static bool TryEnumPayload(Koto node, out SyntaxFormKoto payload)
    {
        if (node is SyntaxFormKoto { Akind: KotoKind.EnumCase } form && form.Operands.Length == 2 && form.Operands[1] is SyntaxFormKoto { Akind: KotoKind.EnumCase } found)
        {
            payload = found;
            return true;
        }

        payload = null!;
        return false;
    }

    // PLAN G949 S1-1's freeze of a library Type's storage shape (FreezeLibrary): an ADT, and its dispatch table, that the run refilled
    // read current in every later pass; a stale one stays stale.
    private void FreezeStorage(AdtDef? adt)
    {
        if (adt is not null && adt.Version == this.storageVersion)
        {
            adt.Version = Frozen;
        }

        if (adt?.VTable is { } table && table.Version == this.storageVersion)
        {
            table.Version = Frozen;
        }
    }

    private void Substitute(BoundType type, AdtDef? adt, AdtDef.InstanceStorage instance)
    {
        if (type.Symbol!.Declaration is StructKoto declaration)
        {
            // DECISIONS BU-37 (PLAN G651 a2, R13.2): a base clause with a recorded failure gives no stored base part (AdtDef.BaseNotStored).
            (instance.PartsBase, instance.Base) = declaration.BaseClause is { } clause && this.RecordedState(clause) != BindingState.Invalid
                ? this.KeptPart(clause, type) : default;
            var count = adt?.Fields.Length ?? 0;
            if (instance.Fields.Length != count)
            {
                (instance.Fields, instance.Parts) = (new BoundType?[count], new BoundType?[count]);
            }

            for (var i = 0; i < count; i++)
            {
                (instance.Parts[i], instance.Fields[i]) = this.KeptPart(adt!.Fields[i], type);
            }

            return;
        }

        var cases = adt?.Cases ?? [];
        if (instance.Cases.Length != cases.Length)
        {
            (instance.Cases, instance.Parts) = (new BoundType?[cases.Length], new BoundType?[cases.Length]);
        }

        for (var i = 0; i < cases.Length; i++)
        {
            instance.Parts[i] = cases[i] is { } selected ? this.PayloadTuple(selected, type) : null;
            instance.Cases[i] = this.WithoutRawOrigins(instance.Parts[i]);
        }
    }

    // SPEC 6.3.3 (G651 a2-2): the base a constructor's selection reads: the base clause under the struct's Self as Substitute forms Base
    // (KeptPart's view), also where the instance does not store it, so an independent selection failure stays judged, as LookupMember's
    // base step reads a failed clause (R7-N3b, R7-N2c); none where the clause names no Type or the struct lies on an inline cycle
    // (AdtDef.Base's reading), which no selection reads past.
    private BoundType? SelectionBase(StructKoto declaration)
        => declaration.BaseClause is { } clause && declaration.BoundSymbol!.Adt is not { InlineCycle: true }
            ? this.KeptPart(clause, this.SelfType(declaration.BoundSymbol!)).View : null;

    // A declared Field's or base clause's two stored forms under an instance (AdtDef.InstanceStorage): its kept part with the raw Origins
    // it gives (KeptType: Parts, PartsBase) and AdtDef's view of it without them (WithoutRawOrigins: Fields, Base). The one formula
    // Substitute's struct lines and SelectionBase read.
    private (BoundType? Part, BoundType? View) KeptPart(Koto syntax, BoundType owner)
    {
        var part = this.KeptType(syntax, owner);
        return (part, this.WithoutRawOrigins(part));
    }

    // The kept part of a declared Field, Case payload or base clause (Substitute; DECISIONS BU-46, BU-50): its written Type with its
    // completable projections completed (CompleteProjections), then each raw layer it writes without `during` stating Unstated
    // (WithUnstatedOrigins, the one producer of a Type stating Unstated), then under the instance's substitution, completed again for the
    // projections whose subjects the substitution closes, then its closures closed in the instance (a stored Field initializer's closure
    // holds it, DECISIONS BU-60: the closing step is last, on the completed instance); null where it does not substitute or names no Type
    // (a projection that finally names none, whatever its subject: a dependent of Binding's records, so the instance's storage is Rejected,
    // DECISIONS BU-38).
    // `BaseI<Src2<raw/u8>.Item>` is `BaseI<raw/u8>` (SPEC 8.2.3), so its layer is one the declaration writes.
    private BoundType? KeptType(Koto syntax, BoundType owner) => WrittenType(syntax) is { } written ? this.KeptType(written, owner) : null;

    private BoundType? KeptType(BoundType written, BoundType owner)
    {
        if (owner.Symbol is null)
        {
            return null;
        }

        var declaration = owner.Symbol.Declaration;
        if (this.CompleteProjections(written, declaration) is not { } declared)
        {
            return null;
        }

        var stored = this.StoredType(this.WithUnstatedOrigins(declared), owner) is { } substituted ? this.CompleteProjections(substituted, declaration) : null;
        return stored is { ContainsNested: true } ? this.CloseHeldNested(stored, owner) : stored;
    }

    // The read form of a member's declared Type under an instance (StoredType's): KeptType without its marks.
    private BoundType? PartType(BoundType declared, BoundType owner) => this.WithoutUnstated(this.KeptType(declared, owner));

    // SPEC 8.2.3 (DECISIONS BU-50): the read form as a body in `scope` reads it (a member access, a constructor's `self.f` included, a
    // Case payload's construction and pattern, a stored witness Field and its bridge): PartType normalized there as a call's signature is
    // (ContractType), so the use scope's premises complete a projection the storage keeps pending (`HAd<T>`'s `T.Output` is T under
    // `T is PrimitiveInteger`).
    private BoundType? PartTypeIn(BoundType declared, BoundType owner, BindingScope scope)
        => this.PartType(declared, owner) is { } part ? this.ContractType(part, scope) : null;

    private BoundType? PartTypeIn(Koto syntax, BoundType owner, BindingScope scope)
        => WrittenType(syntax) is { } written ? this.PartTypeIn(written, owner, scope) : null;

    // SPEC 5.7, 8.2.3: the Type a member access `node` of `symbol` reads in `scope`: the stored part of the declaring Type member
    // selection published, as a body reads it (PartTypeIn), else the symbol's Type; its `during self` layer read through the access.
    private BoundType? MemberRead(Koto node, BindingSymbol symbol, BindingScope scope)
    {
        var type = symbol.Type is { } declared && node is MemberAccessKoto member && this.memberSelections.TryGetValue(member, out var selection) &&
            selection.DeclaringType is { } owner ? this.PartTypeIn(declared, owner, scope) : symbol.Type;
        return type is null ? null : this.ReadHolder(type, node, node);
    }

    // SPEC 8.6.1, 5.7 Calls (DECISIONS BU-50): a part with each associated projection replaced by ProjectionSpecification's outcome: a
    // builtin output or fixed-array iterator Type as it is, a subject's conformance binding as a kept part of the subject (KeptType), so
    // a raw layer the subject's declaration writes (`Src { Item is raw/u8 }`, a base clause's argument) states Unstated and one the
    // subject's argument supplies (`Src2<raw/u8>`, `Item is T`) carries the argument's mark; a pending projection (one with an abstract
    // part, or a binding whose evidence is not ready yet) stays a projection; one that finally names no Type, whatever its subject and
    // reason (SPEC 8.3.3 so ends an expanding or cyclic specification), makes the part null. A part without an abstract part is its own
    // result, and a projection is completed after its components, so a subject that is itself a projection is completed first. A
    // projection is resolved in the scope of the owner's `declaration`, where PrepareStorage binds its parts. A part's result depends on
    // the part alone in one query (its declaration fixed), so each distinct part is completed once (DECISIONS BU-19, BU-55). PLAN G651 a2
    // (F2, BU-161; IMPL 21.3.2): the completion runs in a site frame at that declaration where none is open, so a Type past the limit it
    // forms outside the projections' proofs is refused there.
    private BoundType? CompleteProjections(BoundType part, Koto declaration)
    {
        if (!part.HasAbstractPart)
        {
            return part;
        }

        var site = this.OpenQuerySite(declaration);
        var query = this.completedParts.Begin(this.storageVersion);
        BoundType? completed;
        try
        {
            completed = this.CompletedParts(part, declaration, query);
        }
        finally
        {
            this.completedParts.End(query);
        }

        this.CloseQuerySite(site);
        return completed;
    }

    // A component's result (CompleteProjections), each distinct one with components completed once per query; a leaf is cheaper to
    // complete again than to record.
    private BoundType? CompletedPart(BoundType part, Koto declaration, uint query)
    {
        if (!part.HasAbstractPart)
        {
            return part;
        }

        if (part.Components.Count == 0)
        {
            return this.CompletedParts(part, declaration, query);
        }

        if (!this.completedParts.TryGet(part, query, out var result))
        {
            result = this.CompletedParts(part, declaration, query);
            this.completedParts.Set(part, query, result);
        }

        return result;
    }

    // A part with an abstract part, its components completed first (CompleteProjections), and a closure's held instance (DECISIONS BU-60)
    // with them, given back through its producer (TyCtxt.HeldContext).
    private BoundType? CompletedParts(BoundType part, Koto declaration, uint query)
    {
        var components = this.RentTypes(part.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < part.Components.Count; i++)
            {
                if (this.CompletedPart(part.Components[i], declaration, query) is not { } component)
                {
                    return null;
                }

                components[i] = component;
                changed |= !ReferenceEquals(component, part.Components[i]);
            }

            var parts = components.AsSpan(0, part.Components.Count);
            var completed = changed ? this.types.Rebuild(part, parts, part.Origin, (BoundOrigin[])part.OriginArguments) : part;
            if (this.types.HeldInstance(part) is { } held)
            {
                if (this.CompletedPart(held, declaration, query) is not { } image)
                {
                    return null;
                }

                completed = this.WithContext(completed, this.types.MapHeld(part, image));
            }

            return completed.Kind == BoundTypeKind.AssociatedProjection ? this.CompletedProjection(completed, declaration) : completed;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    private BoundType? CompletedProjection(BoundType projection, Koto declaration)
    {
        var outcome = this.ProjectionSpecification(projection, this.scopes[declaration], declaration);
        if (outcome.Type is not { } specified)
        {
            return outcome.Pending ? projection : null;
        }

        if (outcome.Subject is not { } subject)
        {
            return specified;
        }

        return this.KeptType(specified, subject);
    }

    // SPEC 5.7 Fits, Calls (DECISIONS BU-46): a declared Type with each raw layer it writes without `during` stating Unstated, the Origin
    // such a layer counts as stating, so that a kept part tells a layer a declaration writes from one a Type argument supplies at any depth.
    // Provenance follows the binding: substitution copies a layer with its mark (a Type slot's argument, a component), and a layer formed
    // from a pair binder's binding reads it through TyCtxt.PairBinding, which keeps the mark (`s/T`, and `s/U` in ApplySemantics). A layer
    // stating an Origin, an abstract part but a pair binder's application `s/U` (whose `U` the declaration writes; KeptType has completed
    // the completable projections first, DECISIONS BU-50) and a callable are kept as written; an Unbound layer, a reported error's
    // dependent, is not marked. A declared part is never a Semantics family (a family
    // comes only from an expression's adaptation): one is a broken contract. A part's result depends on the part alone, so each distinct
    // part is marked once per call (DECISIONS BU-19, BU-58).
    private BoundType WithUnstatedOrigins(BoundType declared)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.MarkedParts(declared, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A component's result (WithUnstatedOrigins), each distinct one with components marked once per query; a leaf is cheaper to mark
    // again than to record.
    private BoundType MarkedPart(BoundType part, uint query)
    {
        if (part.Components.Count == 0)
        {
            return this.MarkedParts(part, query);
        }

        if (!this.rewrittenParts.TryGet(part, query, out var result))
        {
            result = this.MarkedParts(part, query);
            this.rewrittenParts.Set(part, query, result);
        }

        return result!;
    }

    // A declared part, its components marked first (WithUnstatedOrigins).
    private BoundType MarkedParts(BoundType declared, uint query)
    {
        if (declared.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            throw new InvalidOperationException($"A declared part `{declared}` is a Semantics family (InternalInvariant; DECISIONS BU-46).");
        }

        if (declared.Components.Count == 0 || (declared.IsAbstract && declared.Kind != BoundTypeKind.SemanticsApplication) ||
            declared.Kind is BoundTypeKind.Function or BoundTypeKind.Closure or BoundTypeKind.FunctionItem)
        {
            return declared;
        }

        var components = this.RentTypes(declared.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < declared.Components.Count; i++)
            {
                components[i] = this.MarkedPart(declared.Components[i], query);
                changed |= !ReferenceEquals(components[i], declared.Components[i]);
            }

            var parts = components.AsSpan(0, declared.Components.Count);
            if (declared is { IsPointer: true, RawOrigin: null })
            {
                return this.types.Pointer(parts[0], BoundOrigin.Unstated);
            }

            return changed ? this.types.Rebuild(declared, parts, declared.Origin, (BoundOrigin[])declared.OriginArguments) : declared;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // WithUnstatedOrigins' inverse (DECISIONS BU-50): a kept part with each Unstated layer stating no Origin, the Type a body reads, so no
    // MIR local states Unstated (MirValidator's Local row). Only a part carrying a raw Origin is walked, and a part's result depends on the
    // part alone, so each distinct part is rewritten once per call (DECISIONS BU-19, PLAN G309).
    private BoundType? WithoutUnstated(BoundType? kept)
    {
        if (kept is null || !kept.CarriesRawOrigin)
        {
            return kept;
        }

        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.UnmarkedParts(kept, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A component's result (WithoutUnstated), each distinct one carrying a raw Origin, so with components, rewritten once per query.
    private BoundType UnmarkedPart(BoundType part, uint query)
    {
        if (!part.CarriesRawOrigin)
        {
            return part;
        }

        if (!this.rewrittenParts.TryGet(part, query, out var result))
        {
            result = this.UnmarkedParts(part, query);
            this.rewrittenParts.Set(part, query, result);
        }

        return result!;
    }

    // A kept part carrying a raw Origin, its components rewritten first (WithoutUnstated).
    private BoundType UnmarkedParts(BoundType kept, uint query)
    {
        var components = this.RentTypes(kept.Components.Count);
        try
        {
            for (var i = 0; i < kept.Components.Count; i++)
            {
                components[i] = this.UnmarkedPart(kept.Components[i], query);
            }

            var parts = components.AsSpan(0, kept.Components.Count);
            return TyCtxt.RawStated(kept) ? this.types.Pointer(parts[0]) : this.types.Rebuild(kept, parts, kept.Origin, (BoundOrigin[])kept.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A Case's payload Types under an instance's substitution, with the raw Origins it gives, as one Tuple; null when one does not
    // substitute.
    private BoundType? PayloadTuple(BoundEnumCase selected, BoundType type)
    {
        this.enumPayloadTypes.Clear();
        foreach (var syntax in selected.Payload)
        {
            if (this.KeptType(syntax, type) is not { } payload)
            {
                this.enumPayloadTypes.Clear();
                return null;
            }

            this.enumPayloadTypes.Add(payload);
        }

        var tuple = this.types.Tuple(CollectionsMarshal.AsSpan(this.enumPayloadTypes));
        this.enumPayloadTypes.Clear();
        return tuple;
    }

    // SPEC 6.5.2, 15.3.3: an enum's Cases, each Case's ordinal and its payload Types, which need no header, are prepared before every
    // header: a Field's inferred Type (BindPropertyHeader) may construct a Case (BindEnumConstruction) or match one (CalculateMatchCoverage).
    // The Case's sets and clauses bind every payload together, as a Field's bind its Type. As for a Field, a payload Type that failed
    // leaves the clauses unbound, so they add no record derived from that failure. PrepareStorage keeps the parts that need the headers.
    private void PrepareCases()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not EnumKoto container)
            {
                continue;
            }

            var scope = this.scopes[container];
            this.storedCases.Clear();
            for (var i = 0; i < container.Members.Count; i++)
            {
                if (!TryEnumPayload(container.Members[i], out var payload))
                {
                    continue;
                }

                if (container.Members[i].BoundSymbol?.EnumCase is { } enumeration)
                {
                    enumeration.Ordinal = this.storedCases.Count;
                }

                this.storedCases.Add(container.Members[i].BoundSymbol?.EnumCase);
                var originDeclaration = this.BeginOriginDeclaration(container.Members[i], scope);
                Koto? failedPayload = null;
                for (var j = 0; j < payload.Operands.Length; j++)
                {
                    if (this.BindType(payload.Operands[j], scope) is null)
                    {
                        failedPayload ??= payload.Operands[j];
                    }
                }

                if (failedPayload is null)
                {
                    this.CompleteOriginDeclaration(originDeclaration);
                }
                else
                {
                    RestPendingOn(originDeclaration, failedPayload);
                }
            }

            (container.BoundSymbol!.Adt ??= new()).SetCases(this.storedCases);
        }

        this.storedCases.Clear(); // The step's scratch is empty at its end (PLAN G949 S1-e's rule): the last container's cases are no fact.
    }

    private void PrepareStorage()
    {
        this.storageDeclarations.Clear();
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not (StructKoto or EnumKoto))
            {
                continue;
            }

            var container = (DeclarationContainerKoto)this.nodes[n];
            var shape = container.BoundSymbol!.Adt ??= new();
            shape.Types.Clear();
            shape.DestructorKoto = null;
            this.storedFields.Clear();
            this.storageDeclarations.Add(container);
            var scope = this.scopes[container];
            // An `open` on an enum is the parser's (ModifierKind.Judged), kept only for recovery: no check here judges it again (SPEC 23.1.2).
            if (container is EnumKoto && (container.Bases.Count != 0 || container.NestedContainers.Count != 0))
            {
                this.Fail(container, BindingFailure.InvalidTypeFormation);
            }

            for (var i = 0; i < container.Bases.Count; i++)
            {
                var syntax = container.Bases[i];
                this.BindType(syntax, scope);
                shape.Types.Add(syntax);
            }

            var members = new StoredSyntax(container);
            while (members.MoveNext())
            {
                var member = members.Member;
                if (members.Syntax is not { } syntax)
                {
                    if (member is FunctionKoto { IsDestructor: true } destructor)
                    {
                        shape.DestructorKoto ??= destructor;
                        if (container is EnumKoto)
                        {
                            this.Fail(member, BindingFailure.InvalidTypeFormation);
                        }
                    }
                    else if (container is EnumKoto && member is not (FunctionKoto { IsConstructor: false, IsDestructor: false } or IsKoto or EffectBoundKoto or
                        SyntaxFormKoto { Akind: KotoKind.ConditionalConformance or KotoKind.AssociatedType }))
                    {
                        // An effect item's place is the parser's judgment (Parser.ParseEffectItem); it leaves the enum's formation valid.
                        this.Fail(member, BindingFailure.InvalidTypeFormation);
                    }

                    continue;
                }

                if (member is PropertyKoto field)
                {
                    if (container is EnumKoto)
                    {
                        this.Fail(member, BindingFailure.InvalidTypeFormation);
                    }

                    if (field.TypeKoto is not null)
                    {
                        this.BindType(syntax, scope);
                    }
                    else
                    {
                        this.BindNode(field, scope);
                    }

                    this.storedFields.Add(field);
                }
                else if (syntax.BoundType is { } type && this.InaccessibleType(type, container.BoundSymbol!, container.BoundSymbol!) is { } inaccessible)
                {
                    // A Case payload operand: the Case and its payload Types were prepared before the headers (PrepareCases).
                    this.RecordAccess(member, inaccessible, syntax);
                }

                shape.Types.Add(syntax);
            }

            if (container is EnumKoto && shape.Cases.Length == 0)
            {
                this.Fail(container, BindingFailure.InvalidTypeFormation);
            }

            shape.SetFields(this.storedFields);
            shape.Version = this.storageVersion;
        }

        this.storedFields.Clear(); // The step's scratch is empty at its end (PLAN G949 S1-e's rule).
        this.ValidateEnumProjections();
    }

    // SPEC 11.6 (PLAN G1220; DECISIONS BU-267): a fact request made while an inferred stored Property's header types its initializer
    // (inferringHeader, which BindHeader sets for that header alone, so a function's or an annotated header's own requests walk nothing)
    // demands the Signature query of every stored Property the request's Type contains: the parts the capability rows read and its
    // declaration's storage in its formals (StoredSyntax; the base through DirectBase), each part the leaf rule does not decide. The parts
    // are CapabilityParts', except that Copy of a declaration-judged instance reads, as NominalCopy does, each conditional opt-in's premises
    // for the instance's arguments under each premise's own kind (SubstitutedPremise; SPEC 8.8.2), never an argument no premise names. A
    // demand that meets the running header is its re-entry, whose rule records the cycle (ReenterHeader); the request then answers as
    // before. Each Type is visited once per kind per walk (headerParts, this walk's own table), a declaration's storage once per instance
    // and kind; a nested walk, begun by a header a demand binds, keeps its own frame (TypeMemo's contract), so the outer walk skips each
    // part it met, whose revisit would only demand headers already completed; the walks of a pass stay bounded by the headers times the
    // parts.
    // Temporary (DECISIONS BU-267): deleted with its gate when the proof's stored-Type reads demand the Signature query during the headers (R7-D2
    // d2 / C2 b, PLAN G381's removal).
    private void DemandContainedHeaders(BoundType type, IntrinsicKind kind, BindingScope scope)
    {
        var query = this.headerParts.Begin(this.storageVersion);
        try
        {
            this.DemandHeaders(type, kind, scope, query);
        }
        finally
        {
            this.headerParts.End(query);
        }
    }

    private void DemandHeaders(BoundType type, IntrinsicKind kind, BindingScope scope, uint query)
    {
        if (this.headerParts.TryGet((type, kind), query, out _) || this.TryLeafCapability(type, kind, out _))
        {
            return;
        }

        this.headerParts.Set((type, kind), query, true);
        this.HeaderWalkWork++;
        if (JudgedByDeclaration(type))
        {
            var container = (DeclarationContainerKoto)type.Symbol!.Declaration!;
            this.DemandStoredHeaders(container, kind, scope, query); // Once per instance: its stored Types repeat in formals, met once.
            if (kind == IntrinsicKind.Copy)
            {
                this.DemandPremiseHeaders(container, type, scope, query);
                return;
            }
        }

        foreach (var (part, _, _) in new CapabilityParts(type, BoundType.Unit))
        {
            if (part is not null)
            {
                this.DemandHeaders(part, kind, scope, query);
            }
        }
    }

    private void DemandPremiseHeaders(DeclarationContainerKoto container, BoundType type, BindingScope scope, uint query)
    {
        if (!this.copyByType.TryGetValue(container, out var copies))
        {
            return;
        }

        for (var i = 0; i < copies.Count; i++)
        {
            for (var j = 0; j < (copies[i].Premises?.Operands.Length ?? 0); j++)
            {
                this.DemandConditionHeaders(this.SubstitutedPremise((IsKoto)copies[i].Premises!.Operands[j], type, scope), scope, query);
            }
        }
    }

    // A premise's atoms, each under its own kind where the intrinsic table judges it, as JudgeConstraintAtom requests it (SPEC 8.8.1: the
    // requirements of one clause joined by `and`).
    private void DemandConditionHeaders(BoundConstraint? premise, BindingScope scope, uint query)
    {
        if (premise is { Kind: ConstraintKind.And })
        {
            this.DemandConditionHeaders(premise.Left, scope, query);
            this.DemandConditionHeaders(premise.Right, scope, query);
        }
        else if (premise is { Subject: { } subject, Contract: { } contract } && IntrinsicContract.Of(contract.Intrinsic).Judged)
        {
            this.DemandHeaders(subject, contract.Intrinsic, scope, query);
        }
    }

    private void DemandStoredHeaders(DeclarationContainerKoto container, IntrinsicKind kind, BindingScope scope, uint query)
    {
        if (container is StructKoto structure && this.DirectBase(structure) is { } baseSymbol)
        {
            this.DemandHeaders(structure.BaseClause!.BoundType ?? this.SelfType(baseSymbol), kind, scope, query);
        }

        var members = new StoredSyntax(container);
        while (members.MoveNext())
        {
            if (members.Syntax is not { } syntax)
            {
                continue;
            }

            if (members.Member is PropertyKoto { BoundSymbol: { } field })
            {
                this.BindHeader(field);
            }

            if ((members.Member is PropertyKoto ? members.Member.BoundSymbol?.Type : syntax.BoundType) is { } stored)
            {
                this.DemandHeaders(stored, kind, scope, query);
            }
        }
    }

    // SPEC 9.7.2, 15.3.1 (PLAN G425): a declaration's Type at an occurrence of its Type, every Type and declared Origin slot mapped to the
    // occurrence's arguments in one pass (SubstituteType); a clause's form (StoredConstraint) uses the same images.
    private BoundType? StoredType(BoundType field, BoundType owner)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        return this.SubstituteType(field, owner.Symbol!.Declaration, (BoundType[])owner.Components, default, OccurrenceOrigins(owner, single));
    }

    // StoredType continuing the substitution query `query` (SubstituteContractReference's, in ContractType's frames).
    private BoundType? StoredType(BoundType field, BoundType owner, uint query)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        return this.SubstituteType(field, owner.Symbol!.Declaration, (BoundType[])owner.Components, OccurrenceOrigins(owner, single), query);
    }

    // Substitutes a stored Origin's declared slots and the binder's per-call atoms (PerCallImages): each atom becomes its SlotImage, a meet
    // the meet of its operands' images, and an atom without an image is kept.
    private BoundOrigin SubstituteStoredOrigin(
        BoundOrigin origin, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default, ReadOnlySpan<BoundType?> types = default)
    {
        if (this.SlotImage(origin, binder, arguments, images, types) is { } image)
        {
            return image;
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var result = this.SubstituteStoredOrigin(origin.Operands[0], binder, arguments, images, types);
            for (var i = 1; i < origin.Operands.Count; i++)
            {
                result = this.Meet(result, this.SubstituteStoredOrigin(origin.Operands[i], binder, arguments, images, types));
            }

            return result;
        }

        return origin;
    }

    // SPEC 15.3.6, 15.6.4: an atom's image under a substitution of `binder`'s slots, null where it has none. A declared slot takes its
    // argument, a pair's outer Origin `o` (a negative slot) its Type argument's when they are given (SPEC 8.1.1, 8.1.2), an input or a
    // reserved atom its per-call image. Whether an atom is substituted is this image's existence, never what the image names: in the
    // binder's own body an image is often one of the binder's own atoms (PLAN G458).
    private BoundOrigin? SlotImage(BoundOrigin origin, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images, ReadOnlySpan<BoundType?> types)
    {
        if (images.Argument(origin) is { } valueArgument)
        {
            return valueArgument;
        }

        if (origin.Kind == OriginKind.Projection && ReferenceEquals(origin.Binder, binder) && images.Reserved(origin.Slot) is { } reserved)
        {
            return reserved;
        }

        if (origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, binder))
        {
            if ((uint)origin.Slot < (uint)arguments.Length && arguments[origin.Slot] is { } argument)
            {
                return argument;
            }

            if (origin.Slot < 0 && this.PairOuterImage(origin, binder, types) is { } image)
            {
                return image;
            }
        }

        if (origin.Kind == OriginKind.Parameter && binder is DeclarationContainerKoto && binder.BoundSymbol?.Schema is { } schema)
        {
            for (var i = 0; i < schema.Origins.Count && i < arguments.Length; i++)
            {
                if (ReferenceEquals(schema.Origins[i].Origin, origin) && arguments[i] is { } inherited)
                {
                    return inherited;
                }
            }
        }

        if (origin.Kind == OriginKind.Input && ReferenceEquals(origin.Binder, binder) && (uint)origin.Slot < (uint)images.Inputs.Length &&
            images.Inputs[origin.Slot] is { } input)
        {
            return input;
        }

        return null;
    }

    // Whether substituting `type` (SubstituteStoredOrigins with these images) keeps a slot of `binder`, an Origin parameter or an input,
    // for want of its SlotImage: a test of the Type before substitution, through its Origin summary, its raw layers' included, since the
    // result cannot tell a kept slot from an image that names the binder's own slot (PLAN G458).
    private bool LacksImage(BoundType type, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default)
    {
        var summary = this.SummaryOf(type);
        return Lacks(this, summary.Nodes, binder, arguments, images) || Lacks(this, summary.RawNodes, binder, arguments, images);

        static bool Lacks(Binding binding, BoundOrigin[] nodes, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Kind is OriginKind.Parameter or OriginKind.Input && ReferenceEquals(nodes[i].Binder, binder) &&
                    binding.SlotImage(nodes[i], binder, arguments, images, default) is null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // One call is one query of rewrittenParts, its binder, arguments, images and corresponding binder fixed: a part's result depends on the
    // part alone, so each distinct part is substituted once per call (DECISIONS BU-19, PLAN G309).
    private BoundType SubstituteStoredOrigins(
        BoundType type, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default, Koto? correspondingBinder = null)
    {
        if (arguments.IsEmpty && images.IsEmpty && correspondingBinder is null)
        {
            return type;
        }

        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.StoredOriginParts(type, binder, arguments, images, correspondingBinder, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A component's result (SubstituteStoredOrigins); a leaf is cheaper to substitute again than to record.
    private BoundType StoredOriginPart(BoundType part, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images, Koto? correspondingBinder, uint query)
    {
        if (part.Components.Count == 0)
        {
            return this.StoredOriginParts(part, binder, arguments, images, correspondingBinder, query);
        }

        if (!this.rewrittenParts.TryGet(part, query, out var result))
        {
            result = this.StoredOriginParts(part, binder, arguments, images, correspondingBinder, query);
            this.rewrittenParts.Set(part, query, result);
        }

        return result!;
    }

    private BoundType StoredOriginParts(BoundType type, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images, Koto? correspondingBinder, uint query)
    {
        // Without a corresponding binder this rewrites Origins only, so an Origin-free
        // subtree is already its own result; skip its scratch frames and recursion.
        if (!type.CarriesAnyOrigin && correspondingBinder is null)
        {
            return type;
        }

        var origin = type.Origin is { } outer ? this.SubstituteStoredOrigin(outer, binder, arguments, images) : null;
        if (type.RawOrigin is { } raw)
        {
            origin = this.SubstituteStoredOrigin(raw, binder, arguments, images);
        }

        var length = correspondingBinder is null ? type.LengthExpression : this.CorrespondingLength(type.LengthExpression, binder, correspondingBinder);
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        var lengths = correspondingBinder is null ? type.LengthArguments : this.lengthScratch.Rent(type.LengthArguments.Length);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin ?? type.RawOrigin) || !ReferenceEquals(length, type.LengthExpression);
            if (correspondingBinder is not null)
            {
                for (var i = 0; i < type.LengthArguments.Length; i++)
                {
                    lengths[i] = this.CorrespondingLength(type.LengthArguments[i], binder, correspondingBinder);
                    changed |= !ReferenceEquals(lengths[i], type.LengthArguments[i]);
                }
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.StoredOriginPart(parts.Types[i], binder, arguments, images, correspondingBinder, query);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.SubstituteStoredOrigin(parts.Origins[i], binder, arguments, images);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Intern(type.Kind, type.Symbol, type.Semantics, components.AsSpan(0, type.Components.Count), type.Length, origin, origins.AsSpan(0, type.OriginArguments.Count), length, type.InstanceContext, lengths.AsSpan(0, type.LengthArguments.Length), type.Binder), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
            if (correspondingBinder is not null)
            {
                this.lengthScratch.Return(lengths, clearArray: true);
            }
        }
    }

    // A call's images of its callee binder's per-call atoms (SPEC 15.6.4, 15.8.2; DECISIONS R4-M152, R4-M159): its inputs, in parameter-slot
    // order, and its two reserved atoms', the call receiver ρ (a value call's receiver acquisition's Origin, built only where the result
    // names ρ) and the call result (Owned's closed signature images it to static, DECISIONS BU-73; a value call to its own call result
    // region, CallResultRegion, B1); a missing image keeps its atom.
    // A Closure Type's Origin arguments are the images of its definition's (DECISIONS R4-M159): `definition[i]` becomes `value[i]`.
    private readonly ref struct PerCallImages(
        ReadOnlySpan<BoundOrigin> inputs,
        BoundOrigin? receiver,
        BoundOrigin? result,
        ReadOnlySpan<BoundOrigin> definition = default,
        ReadOnlySpan<BoundOrigin> value = default)
    {
        private readonly ReadOnlySpan<BoundOrigin> definition = definition;
        private readonly ReadOnlySpan<BoundOrigin> value = value;

        internal ReadOnlySpan<BoundOrigin> Inputs { get; } = inputs;

        internal bool IsEmpty => this.Inputs.IsEmpty && receiver is null && result is null && this.definition.IsEmpty;

        public static implicit operator PerCallImages(ReadOnlySpan<BoundOrigin> inputs) => new(inputs, null, null);

        public static implicit operator PerCallImages(Span<BoundOrigin> inputs) => new(inputs, null, null);

        // The image of a definition's Origin argument, null for any other atom.
        internal BoundOrigin? Argument(BoundOrigin origin)
        {
            for (var i = 0; i < this.definition.Length; i++)
            {
                if (ReferenceEquals(this.definition[i], origin))
                {
                    return this.value[i];
                }
            }

            return null;
        }

        // The image of the binder's reserved atom at a Projection slot, null for any other slot.
        internal BoundOrigin? Reserved(int slot) => slot switch
        {
            ClosureValueSlot => receiver,
            CallResultSlot => result,
            _ => null,
        };
    }

    // A container's members in declaration order with the syntax each stores (SPEC 11.7: layout, Copy derivation and destruction use
    // only stored Fields and base components; SPEC 15.2.3: the payloads of every Case): a stored Property once, with its annotation or,
    // inferred, itself; a Case payload once per operand (none for an empty payload); any other member once, storing nothing (Syntax
    // null). The one enumeration of a container's stored syntax: PrepareStorage forms the shape from it, the header walk demands its Properties
    // (DemandStoredHeaders). Base clauses are no members.
    private ref struct StoredSyntax(DeclarationContainerKoto container)
    {
        private readonly DeclarationContainerKoto container = container;
        private int member = -1;
        private int operand = -1;
        private SyntaxFormKoto? payload;

        public Koto Member { readonly get; private set; } = null!;

        public Koto? Syntax { readonly get; private set; }

        public bool MoveNext()
        {
            if (this.payload is { } open && ++this.operand < open.Operands.Length)
            {
                this.Syntax = open.Operands[this.operand];
                return true;
            }

            this.payload = null;
            while (++this.member < this.container.Members.Count)
            {
                this.Member = this.container.Members[this.member];
                if (this.Member is PropertyKoto field && IsStoredVariable(field))
                {
                    this.Syntax = field.TypeKoto ?? field;
                    return true;
                }

                if (!TryEnumPayload(this.Member, out var found))
                {
                    this.Syntax = null;
                    return true;
                }

                if (found.Operands.Length != 0)
                {
                    (this.payload, this.operand, this.Syntax) = (found, 0, found.Operands[0]);
                    return true;
                }
            }

            return false;
        }
    }
}
