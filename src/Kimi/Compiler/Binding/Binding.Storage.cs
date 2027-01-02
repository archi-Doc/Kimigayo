// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<BoundType, AdtDef.InstanceStorage> instances = new(ReferenceEqualityComparer.Instance);
    private readonly List<DeclarationContainerKoto> storageDeclarations = new();
    private readonly List<PropertyKoto> storedFields = new();
    private readonly List<BoundEnumCase?> storedCases = new();
    private readonly List<BoundType> enumPayloadTypes = new();
    private readonly TypeMemo<(BoundType Part, Koto Declaration), BoundType?> completedParts = new(); // CompleteProjections' results.
    private HiddenOrigins? hiddenOrigins; // PrepareStorage's walk, one per Binding; none before a conformance clause declares an Origin (OmittedOrigin).

    // The stored Types of a struct or enum instance: its declaration's base, Fields and Case payloads under the instance's
    // substitution. They are substituted once per pass after PrepareStorage refilled the declaration, once more where the conformances have said
    // since what a stored projection is (KeepProjections), and on every request before; an instance first requested after the last pass on that
    // request. Each is its kept part (KeptType, DECISIONS BU-50). An erased instance is often the user's own Type (no Origins, or
    // only `static`), so the erasure of a stored Type is the stored Type of the erased instance only then (R5-M39). The formation owns its height refusals inside the instance collector's answer frame (Binding.TypeHeight, R7-T1) and,
    // after Binding's run, under every after-run owner (PLAN G651 U2b): a stored Type past IMPL A.4's height leaves its part null and the
    // instance's HeightLimit set, the cause every reader of the instance reads (Binding's storage walk a limit, Layout its HeightLimit),
    // so no record is made here; each return of a refused instance outside a storage walk is a read answered to the innermost after-run
    // owner (AnswerSite, R3.4), the walk's own reads answering through PrepareTypeStorage (R3.5). During the run the refusal is recorded
    // at its site, or beside its binder where no site runs (RefuseHeight), and HeightLimit stays false.
    internal AdtDef.InstanceStorage Instance(BoundType type)
    {
        var adt = type.Symbol!.Adt;
        if (!this.instances.TryGetValue(type, out var instance))
        {
            this.instances.Add(type, instance = new());
        }

        var stage = (this.storageVersion * 2) + (this.keptReady ? 1UL : 0);
        if (adt is null || instance.Stage < stage || !Current(adt.Version, this.storageVersion))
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

            instance.Stage = adt is not null && Current(adt.Version, this.storageVersion) ? stage : 0;
        }

        if (instance.HeightLimit && this.storageStack.Count == 0)
        {
            this.AnswerSite(type); // PLAN G651 U2b R3.4: a read of the refused instance, fresh or memoized, outside a storage walk.
        }

        return instance;
    }

    // SPEC 8.2.3, 5.7 (DECISIONS BU-50): a stored part's Type under an instance (a Field, a Case payload, a base clause) as a reader
    // outside a body reads it (a body reads PartTypeIn): its kept part, so every reader gets the one producer's Type (KeptType, its
    // projections completed); null where it does not substitute.
    internal BoundType? StoredType(Koto syntax, BoundType owner) => WrittenType(syntax) is { } written ? this.KeptType(written, owner) : null;

    // SPEC 8.10: whether a part of a signature, its inputs or its result, names an Origin that it quantifies, its `binder`'s at its own level.
    internal bool Quantifies(BoundType part, Koto binder) => this.LacksImage(part, binder, []);

    // SPEC 8.2.3 (Common Function Type), 15.3.4: the number of a per-call Origin of `signature` that every writing of the Type gives it: that of the input whose
    // outer layer it stands at, also where a projection put it there; the others follow (InnerOrigins). Of none: their count.
    internal int InputNumber(BoundType signature, BoundOrigin? atom)
    {
        var inputs = signature.Components[0].Components;
        if (atom is not null && OuterInput(inputs, atom) is >= 0 and var outer)
        {
            return outer;
        }

        var inner = this.InnerOrigins(signature);
        return inputs.Count + (inner.IndexOf(atom!) is >= 0 and var at ? at : inner.Count);
    }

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

    // SPEC 8.2.3 (PLAN G2300): the Type that a stored part's declaration writes, with its Origins, before any instance substitutes it: a Field's is its header's, since its node has the form
    // that the declaration's own premises give it (ClassForm), which holds at the declaration's Origins alone; null for none.
    private static BoundType? WrittenType(Koto? declaration)
        => declaration is PropertyKoto property ? HirTables.Symbol(property)?.Type : declaration is null ? null : HirTables.TypeOf(declaration);

    private static bool IsStoredVariable(Koto node)
        => node is VariableKoto && node is not PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement };

    // SPEC 15.3.4: whether `type` is a Function Type that quantifies `binder`'s input atoms per call (BoundType.Binder), so a declared atom
    // of that binder inside it is its own (a comparison's rigid one, BoundOrigin.IsRigid, never is). One syntax can form signatures at
    // several levels of a Type: a walk that rewrites `binder`'s inputs at an outer level never enters such a part.
    private static bool QuantifiesInputsOf(BoundType type, Koto binder) => type.Kind == BoundTypeKind.Function && ReferenceEquals(type.Binder, binder);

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

    private static int OuterInput(IReadOnlyList<BoundType> inputs, BoundOrigin atom)
    {
        for (var i = 0; i < inputs.Count; i++)
        {
            if (ReferenceEquals(inputs[i].Origin, atom))
            {
                return i;
            }
        }

        return -1;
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
            instance.Base = declaration.BaseClause is { } clause && this.RecordedState(clause) != BindingState.Invalid ? this.StoredType(clause, type) : null;
            var count = adt?.Fields.Length ?? 0;
            if (instance.Fields.Length != count)
            {
                instance.Fields = new BoundType?[count];
            }

            for (var i = 0; i < count; i++)
            {
                instance.Fields[i] = this.StoredType(adt!.Fields[i], type);
            }

            return;
        }

        var cases = adt?.Cases ?? [];
        if (instance.Cases.Length != cases.Length)
        {
            instance.Cases = new BoundType?[cases.Length];
        }

        for (var i = 0; i < cases.Length; i++)
        {
            instance.Cases[i] = cases[i] is { } selected ? this.PayloadTuple(selected, type) : null;
        }
    }

    // SPEC 6.3.3 (G651 a2-2): the base a constructor's selection reads: the base clause under the struct's Self as Substitute forms Base
    // (StoredType), also where the instance does not store it, so an independent selection failure stays judged, as LookupMember's
    // base step reads a failed clause (R7-N3b, R7-N2c); none where the clause names no Type, or the
    // struct lies on an inline cycle (AdtDef.Base's reading), which no selection reads past.
    private BoundType? SelectionBase(StructKoto declaration)
        => declaration.BaseClause is { } clause && HirTables.Symbol(declaration)!.Adt is not { InlineCycle: true }
            ? this.StoredType(clause, this.SelfType(HirTables.Symbol(declaration)!)) : null;

    // The kept part of a declared Field, Case payload or base clause (Substitute; DECISIONS BU-50): its written Type with its completable
    // projections completed (CompleteProjections), then under the instance's substitution, completed again for the projections whose
    // subjects the substitution closes, then its closures closed in the instance (a stored Field initializer's closure holds it,
    // DECISIONS BU-60: the closing step is last, on the completed instance). SPEC 8.2.3, 15.3.5 (PLAN G2300, G4072): `owner` stands, so its Constraints hold there, and a
    // projection that stays has the form that its Self's conformance states whatever Origins its conditions name (KnownForm), once the conformances say it (keptReady); null where it does not substitute or names no Type (a
    // projection that finally names none, whatever its subject: a dependent of Binding's records, so the instance's storage is Rejected,
    // DECISIONS BU-38). `query`: the completion it continues, where it is a binding on that one's way (CompletedProjection); 0: none.
    private BoundType? KeptType(BoundType written, BoundType owner, uint query = 0)
    {
        if (owner.Symbol is null)
        {
            return null;
        }

        var declaration = owner.Symbol.Declaration;
        if (this.CompleteProjections(written, declaration, query) is not { } declared)
        {
            return null;
        }

        var stored = this.StoredType(declared, owner) is { } substituted ? this.CompleteProjections(substituted, declaration, query) : null;
        stored = this.keptReady && stored is { NamesAssociatedProjection: true } ? this.KnownForm(stored, this.scopes[declaration]) : stored;
        return stored is { ContainsNested: true } ? this.CloseHeldNested(stored, owner) : stored;
    }

    // SPEC 8.2.3 (DECISIONS BU-50): the read form as a body in `scope` reads it (a member access, a constructor's `self.f` included, a
    // Case payload's construction and pattern, a stored witness Field and its bridge): KeptType as a call's signature is there
    // (CallableContractType), so the use scope's premises complete a projection the storage keeps pending (`HAd<T>`'s `T.Output` is T
    // under `T is PrimitiveInteger`) and give it their form (`En<T>`'s payload `T.Item` is `(i32, bool)` under `T.Item is (i32, bool)`).
    private BoundType? PartTypeIn(BoundType declared, BoundType owner, BindingScope scope)
        => this.KeptType(declared, owner) is { } part ? this.CallableContractType(part, scope) : null;

    private BoundType? PartTypeIn(Koto syntax, BoundType owner, BindingScope scope)
        => WrittenType(syntax) is { } written ? this.PartTypeIn(written, owner, scope) : null;

    // SPEC 5.7, 8.2.3, 18.2.2: the Type a member access `node` of `symbol`, or a static's bare name, reads in `scope`: the stored part of
    // the declaring Type its selection or its import gives (DeclaringOccurrence), as a body reads it (PartTypeIn), else the symbol's Type.
    private BoundType? MemberRead(Koto node, BindingSymbol symbol, BindingScope scope)
        => symbol.Type is { } declared && this.DeclaringOccurrence(node, symbol, scope) is { } owner ? this.PartTypeIn(declared, owner, scope) : symbol.Type;

    // SPEC 8.6.1 (DECISIONS BU-50): a part with each associated projection replaced by ProjectionSpecification's outcome: a builtin output
    // or fixed-array iterator Type as it is, a subject's conformance binding as a kept part of the subject (KeptType); a pending
    // projection (one with an abstract part, or a binding whose evidence is not ready yet) stays a projection; one that finally names no
    // Type, whatever its subject and reason (SPEC 8.3.3 so ends an expanding or cyclic specification), makes the part null. A part
    // without an abstract part is its own result, and a projection is completed after its components, so a subject that is itself a
    // projection is completed first. A projection is resolved in the scope of the owner's `declaration`, where its parts are
    // bound. The outermost call (`query` 0) begins and ends the query, and the kept parts of the bindings on its way continue it, each at its subject's
    // declaration. A part's result depends on the part and the declaration alone in one query, so each distinct pair is completed once (DECISIONS BU-19, BU-55; PLAN G4422): a
    // part that stays pending does so throughout it, since what it waits for is the pass's stage or is being formed around the query, never by it (the resolving of a projection
    // has returned before its binding is completed). PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the completion runs in a site frame at the outermost declaration where
    // none is open, so a Type past the limit it forms outside the projections' proofs is refused there.
    private BoundType? CompleteProjections(BoundType part, Koto declaration, uint query = 0)
    {
        if (query != 0 || !part.HasAbstractPart)
        {
            return this.CompletedPart(part, declaration, query);
        }

        var site = this.OpenQuerySite(declaration);
        query = this.completedParts.Begin(this.storageVersion);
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

        if (!this.completedParts.TryGet((part, declaration), query, out var result))
        {
            result = this.CompletedParts(part, declaration, query);
            this.completedParts.Set((part, declaration), query, result);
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

            return completed.Kind == BoundTypeKind.AssociatedProjection ? this.CompletedProjection(completed, declaration, query) : completed;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A projection with no Type stays itself while it is Pending, and where its outcome rests on a reached limit's record (SPEC 8.3.3
    // Limits, 23.1.2; O-639 (e) A4-2, the owner's O-690 (a)): the storage is not Rejected by a resource failure, so a reader of the part
    // (a capability's derivation, a bridge) forms it in its own query, where it rests on that record and its judgment with it.
    private BoundType? CompletedProjection(BoundType projection, Koto declaration, uint query)
    {
        var outcome = this.ProjectionSpecification(projection, this.scopes[declaration], declaration);
        if (outcome.Type is not { } specified)
        {
            return outcome.Pending || (outcome.Rest is { } rest && this.LimitRecord(rest)) ? projection : null;
        }

        if (outcome.Subject is not { } subject)
        {
            return specified;
        }

        return this.KeptType(specified, subject, query);
    }

    // A Case's payload Types under an instance's substitution, as one Tuple; null when one does not
    // substitute.
    private BoundType? PayloadTuple(BoundEnumCase selected, BoundType type)
    {
        this.enumPayloadTypes.Clear();
        foreach (var syntax in selected.Payload)
        {
            if (this.StoredType(syntax, type) is not { } payload)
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

    // SPEC 6.5.2, 15.3.3: an enum's Cases, each Case's ordinal and its payload Types, which need no header, are prepared before the
    // formations are published (PublishFormations): a payload's Type is one of them.
    // A Case declares no Origin and owns no clause, so what a payload declares, a refused name, is formed before them and no slot waits for
    // it: each payload's Type is judged alone (SPEC 23.1.2). PrepareStorage keeps the parts that need the headers.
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

                if (HirTables.Symbol(container.Members[i])?.EnumCase is { } enumeration)
                {
                    enumeration.Ordinal = this.storedCases.Count;
                }

                this.storedCases.Add(HirTables.Symbol(container.Members[i])?.EnumCase);
                this.FormOriginDeclaration(container.Members[i], scope);
                for (var j = 0; j < payload.Operands.Length; j++)
                {
                    this.BindType(payload.Operands[j], scope);
                }
            }

            (HirTables.Symbol(container)!.Adt ??= new()).SetCases(this.storedCases);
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
            var shape = HirTables.Symbol(container)!.Adt ??= new();
            shape.Types.Clear();
            shape.DestructorKoto = null;
            this.storedFields.Clear();
            this.storageDeclarations.Add(container);
            var scope = this.scopes[container];
            // An `open` on an enum is the parser's (ModifierKind.Judged), kept only for recovery: no check here judges it again (SPEC 23.1.2).
            if (container is EnumKoto && (container.Bases.Count != 0 || container.NestedContainers.Count != 0))
            {
                this.RecordNumbered(container, BindingRequirement.InvalidTypeFormation, []);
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
                            this.Record(member, BindingRequirement.InvalidTypeFormation, []);
                        }
                    }
                    else if (container is EnumKoto && member is not (FunctionKoto { IsConstructor: false, IsDestructor: false } or IsKoto or EffectBoundKoto or PropertyKoto or
                        SyntaxFormKoto { Akind: KotoKind.ConditionalConformance or KotoKind.AssociatedType }))
                    {
                        // An effect item's place is the parser's judgment (Parser.ParseEffectItem); it leaves the enum's formation valid.
                        this.Record(member, BindingRequirement.InvalidTypeFormation, []);
                    }

                    continue;
                }

                if (member is PropertyKoto field)
                {
                    if (container is EnumKoto)
                    {
                        this.Record(member, BindingRequirement.InvalidTypeFormation, []);
                    }

                    // SPEC 15.3.2 (DECISIONS R7-M422 L1; PLAN G2426): its Type is its header's, formed before the formations are published; a
                    // formation root its header failed is never formed again here, where no publication reads its rows.
                    this.storedFields.Add(field);
                }
                else if (HirTables.TypeOf(syntax) is { } type && this.InaccessibleType(type, HirTables.Symbol(container)!, HirTables.Symbol(container)!) is { } inaccessible)
                {
                    // A Case payload operand: the Case and its payload Types were prepared before the headers (PrepareCases).
                    this.RecordAccess(member, inaccessible, syntax);
                }

                shape.Types.Add(syntax);
            }

            if (container is EnumKoto && shape.Cases.Length == 0)
            {
                this.RecordNumbered(container, BindingRequirement.InvalidTypeFormation, []);
            }

            shape.SetFields(this.storedFields);
            shape.Version = this.storageVersion;
        }

        this.storedFields.Clear(); // The step's scratch is empty at its end (PLAN G949 S1-e's rule).
        foreach (var container in this.storageDeclarations)
        {
            this.hiddenOrigins?.Judge(container);
        }

        this.ValidateEnumProjections();
    }

    // SPEC 9.7.2, 15.3.1 (PLAN G425): a declaration's Type at an occurrence of its Type, every Type and declared Origin slot mapped to the
    // occurrence's arguments in one pass (SubstituteType); a clause's form (StoredConstraint) uses the same images.
    // At a Contract's occurrence, a bound reference, `self` is the conforming Type, its declaration's Self in the same pass.
    private BoundType? StoredType(BoundType field, BoundType owner, BoundType? self = null)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var binder = owner.Symbol!.Declaration;
        return this.Substitute(field, new CallSubstitution(binder, (BoundType[])owner.Components, default, OccurrenceOrigins(owner, single)) { SlotOwner = binder, Self = self });
    }

    // Substitutes a stored Origin's declared slots and the binder's per-call atoms (PerCallImages): each atom becomes its SlotImage, a meet
    // the meet of its operands' images, and an atom without an image is kept.
    private BoundOrigin SubstituteStoredOrigin(
        BoundOrigin origin, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default)
    {
        if (this.SlotImage(origin, binder, arguments, images) is { } image)
        {
            return image;
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var stored = new StoredImage(this, binder, arguments, images);
            return this.MeetImage(origin, ref stored, out _);
        }

        if (origin.Projection is not { } projection)
        {
            return origin;
        }

        var atom = this.ProjectionAtom(this.SubstituteStoredOrigins(projection, binder, arguments, images)); // SPEC 8.2.3: one projection.
        return images.Call is { } call ? this.AtomsAtUse(atom, call) : atom;
    }

    private readonly ref struct StoredImage(
        Binding binding, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images) : IOriginImage
    {
        private readonly ReadOnlySpan<BoundOrigin> arguments = arguments;
        private readonly PerCallImages images = images;

        public BoundOrigin Of(BoundOrigin atom) => binding.SubstituteStoredOrigin(atom, binder, this.arguments, this.images);
    }

    // SPEC 15.3.6, 15.6.4: an atom's image under a substitution of `binder`'s slots, null where it has none. A declared slot takes its
    // argument, an input, a reserved atom, a failed one or a Closure result's fixed Origin its per-call image; a pair's outer Origin is its Type argument's (PairOuterImage). Whether an atom
    // is substituted is this image's existence, never what the image names: in the binder's own body an image is often one of the binder's
    // own atoms (PLAN G458).
    private BoundOrigin? SlotImage(BoundOrigin origin, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images)
    {
        if (images.Argument(origin) is { } valueArgument)
        {
            return valueArgument;
        }

        // SPEC 23.1.2: a declared Name that rests on a failed clause is that Origin in a Constraint too, as in the signature (RestDeclaredNames).
        var failed = origin.Kind == OriginKind.Parameter && this.originDeclarations.TryGetValue(binder, out var declaration) &&
            declaration.Substitution(origin) is { Kind: OriginKind.Unbound } rested ? rested : origin;
        if (images.Call is { } call && failed is { Kind: OriginKind.Unbound, Binder: { } part } && ReferenceEquals(OriginOwner(part), binder) && this.Rests(failed))
        {
            return this.OriginAtom(part, OriginKind.Unbound, failed.Slot, borrowRoot: call);
        }

        if (images.Published is { } published && FixedByResult(origin) && (ReferenceEquals(origin.Binder, binder) || !IsWithin(binder, origin.Binder!)))
        {
            return published;
        }

        if (ReferenceEquals(origin.Binder, binder) && images.Reserved(origin) is { } reserved)
        {
            return reserved;
        }

        if (origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, binder) &&
            (uint)origin.Slot < (uint)arguments.Length && arguments[origin.Slot] is { } argument)
        {
            return argument;
        }

        if (origin.Kind == OriginKind.Parameter && binder is DeclarationContainerKoto && HirTables.Symbol(binder)?.Schema is { } schema)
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

    // SPEC 15.3.4 (RR-1 c2 design 2.4; PLAN G2243, G2248): whether substituting `type` (SubstituteStoredOrigins with these images) keeps
    // an atom of `binder` at the binder's own level, an Origin parameter or an input, for want of its SlotImage, since the result cannot
    // tell a kept slot from an image that names the binder's own slot (PLAN G458). The Type's Origin summary answers "no"; a "yes" is decided by one walk of the parts as
    // SubstituteStoredOrigins reads them, which stops at a Function Type quantifying `binder`'s inputs (QuantifiesInputsOf: a nested copy's
    // atoms are its own). A rigid atom is passed over (BoundOrigin.IsRigid: a required side's atom of the same syntax, fixed at this level).
    private bool LacksImage(BoundType type, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default)
    {
        if (QuantifiesInputsOf(type, binder) || !Any(this, this.SummaryOf(type).Nodes, binder, arguments, images))
        {
            return false;
        }

        var parts = this.PartsOf(type);
        var lacks = Names(this, type.Origin, binder, arguments, images);
        for (var i = 0; !lacks && i < parts.Origins.Count; i++)
        {
            lacks = Names(this, parts.Origins[i], binder, arguments, images);
        }

        for (var i = 0; !lacks && i < parts.Types.Count; i++)
        {
            lacks = this.LacksImage(parts.Types[i], binder, arguments, images);
        }

        return lacks;

        static bool Any(Binding binding, BoundOrigin[] nodes, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                if (Lacked(binding, nodes[i], binder, arguments, images) || (nodes[i].Projection is { } projection && binding.LacksImage(projection, binder, arguments, images)))
                {
                    return true;
                }
            }

            return false;
        }

        // An Origin expression of the part itself, a meet's operands included.
        static bool Names(Binding binding, BoundOrigin? origin, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images)
        {
            if (origin is null || Lacked(binding, origin, binder, arguments, images))
            {
                return origin is not null;
            }

            if (origin.Projection is { } projection)
            {
                return binding.LacksImage(projection, binder, arguments, images);
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (Names(binding, origin.Operands[i], binder, arguments, images))
                {
                    return true;
                }
            }

            return false;
        }

        static bool Lacked(Binding binding, BoundOrigin atom, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images)
            => atom.Kind is OriginKind.Parameter or OriginKind.Input && ReferenceEquals(atom.Binder, binder) && !atom.IsRigid &&
                binding.SlotImage(atom, binder, arguments, images) is null;
    }

    // One call is one query of rewrittenParts, its binder, arguments, images and corresponding binder fixed: a part's result depends on the
    // part alone, so each distinct part is substituted once per call (DECISIONS BU-19, PLAN G309).
    // A signature's own per-call Origins are bound by it (SPEC 15.3.4), so a Function Type whose Binder is `binder` is its own image, the part
    // given included: the same syntax formed it at another level (QuantifiesInputsOf; PLAN G2243). A caller that replaces a signature's own inputs
    // starts at its parts (SubstituteSignature).
    private BoundType SubstituteStoredOrigins(
        BoundType type, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default, Koto? correspondingBinder = null)
    {
        if ((arguments.IsEmpty && images.IsEmpty && correspondingBinder is null && (images.Call is null || this.RestingPart(type) is null)) || QuantifiesInputsOf(type, binder))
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

    // SubstituteStoredOrigins of a call signature's own per-call atoms, entered at its parts: the result quantifies none of the inputs it
    // images (BoundType.Binder); a signature nested in it keeps its own. A Function Item's declared signature, an environment
    // Tuple that ItemForm closes, enters here too, so the parts are the Type's, never two members.
    private BoundType SubstituteSignature(BoundType signature, Koto binder, PerCallImages images, ReadOnlySpan<BoundOrigin> arguments = default)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.StoredOriginParts(signature, binder, arguments, images, null, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // The per-call Origins of `signature` that stand at no input's outer layer, by the places at which each stands in it: first place first. The operands of a
    // meet, which is commutative (SPEC 15.2.2), share its place, and the next one at which not both stand decides; two that share every place are one to the Type.
    private List<BoundOrigin> InnerOrigins(BoundType signature)
    {
        var (inner, meets) = (this.innerOrigins, false);
        inner.Clear();
        Add(signature.Components[0]);
        Add(signature.Components[1]); // One that a header declares may stand in the result alone (SPEC 15.3.4).
        return inner;

        void Add(BoundType part)
        {
            foreach (var named in this.NamedOrigins(part))
            {
                meets |= named.Kind == OriginKind.Intersection;
                if (IsOwnVariable(named, signature.Binder!) && OuterInput(signature.Components[0].Components, named) < 0 && !inner.Contains(named))
                {
                    var at = inner.Count;
                    while (meets && at > 0 && this.StandsFirst(signature, named, inner[at - 1]))
                    {
                        at--;
                    }

                    inner.Insert(at, named);
                }
            }
        }
    }

    // Whether `one` stands at the first place of `type` at which not both stand; a part met again has no new one.
    private bool StandsFirst(BoundType type, BoundOrigin one, BoundOrigin other)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return First(type) ?? false;
        }
        finally
        {
            this.visitedParts.End(query);
        }

        bool? First(BoundType part)
        {
            var parts = this.PartsOf(part);
            var first = part.Origin is { } outer ? At(outer) : null;
            for (var i = 0; first is null && i < parts.Origins.Count; i++)
            {
                first = At(parts.Origins[i]);
            }

            for (var i = 0; first is null && i < parts.Types.Count; i++)
            {
                first = this.FirstVisit(parts.Types[i], query) ? First(parts.Types[i]) : null;
            }

            return first;
        }

        bool? At(BoundOrigin place) => HoldsOrigin(place, one) is var stands && stands != HoldsOrigin(place, other) ? stands : null;
    }

    // A signature that quantifies an input, its own per-call Origins restated as `owner`'s input atoms at `level` (BoundOrigin.InputSlot), each by its number
    // (InputNumber). An anonymous function, whose header has Origins of its own too, takes one below an input's outer layer by its place (InnerInput) at level 0.
    private BoundType RestatedSignature(BoundType signature, Koto owner, int level)
    {
        var (binder, number) = (signature.Binder!, signature.Components[0].Components.Count);
        var count = InputOriginCount(binder);
        var inputs = this.originScratch.Rent(count);
        try
        {
            for (var i = number - 1; i >= 0; i--)
            {
                inputs[i] = this.OriginAtom(owner, OriginKind.Input, BoundOrigin.InputSlot(level, i));
                if (signature.Components[0].Components[i].Origin is { Occurrence: not null } outer && IsOwnVariable(outer, binder))
                {
                    inputs[outer.Slot] = inputs[i];
                }
            }

            foreach (var named in this.InnerOrigins(signature))
            {
                if (named.Occurrence is { } place)
                {
                    inputs[named.Slot] = owner is FunctionKoto && level == 0 ? this.InnerInput(owner, named.InputIndex, place, named.TargetSlot)
                        : this.OriginAtom(owner, OriginKind.Input, BoundOrigin.InputSlot(level, number++), at: (named.InputIndex, place, named.TargetSlot));
                }
            }

            return this.SubstituteSignature(signature, binder, inputs.AsSpan(0, count));
        }
        finally
        {
            this.originScratch.Return(inputs, clearArray: true);
        }
    }

    // A component's result (SubstituteStoredOrigins); a leaf is cheaper to substitute again than to record.
    private BoundType StoredOriginPart(BoundType part, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images, Koto? correspondingBinder, uint query)
    {
        if (QuantifiesInputsOf(part, binder))
        {
            return part;
        }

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
        if (!type.CarriesOrigin && correspondingBinder is null)
        {
            return type;
        }

        var origin = type.Origin is { } outer ? this.SubstituteStoredOrigin(outer, binder, arguments, images) : null;
        var length = correspondingBinder is null ? type.LengthExpression : this.CorrespondingLength(type.LengthExpression, binder, correspondingBinder);
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        var lengths = correspondingBinder is null ? type.LengthArguments : this.lengthScratch.Rent(type.LengthArguments.Length);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin) || !ReferenceEquals(length, type.LengthExpression);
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
    // names ρ) and the call result (a closed signature closes it to its caller's atom, DECISIONS BU-73; a value call to its own call result
    // region, CallResultRegion, B1); a missing image keeps its atom.
    // A Closure Type's Origin arguments are the images of its definition's (DECISIONS R4-M159): `definition[i]` becomes `value[i]`.
    // `call`: SPEC 15.6.4, 23.1.2: the call that takes an Origin which failed in its callee's signature as its own, as it would a good one: what one call
    // gives such an Origin never reaches another call's result. It is no image that IsEmpty counts: only a Type that holds one is asked for it.
    // `published`: the image of the fixed Origins that a Closure's inferred result publishes (FixedByResult; ClosedSignature closes it), but of
    // a literal's that encloses the binder: the signature names a region of that literal's body, which is fixed for it (SPEC 15.2.3).
    private readonly ref struct PerCallImages(
        ReadOnlySpan<BoundOrigin> inputs,
        BoundOrigin? receiver,
        BoundOrigin? result,
        ReadOnlySpan<BoundOrigin> definition = default,
        ReadOnlySpan<BoundOrigin> value = default,
        BoundOrigin? published = null,
        Koto? call = null)
    {
        private readonly ReadOnlySpan<BoundOrigin> definition = definition;
        private readonly ReadOnlySpan<BoundOrigin> value = value;

        internal ReadOnlySpan<BoundOrigin> Inputs { get; } = inputs;

        internal bool IsEmpty => this.Inputs.IsEmpty && receiver is null && result is null && this.definition.IsEmpty && published is null;

        public static implicit operator PerCallImages(ReadOnlySpan<BoundOrigin> inputs) => new(inputs, null, null);

        public static implicit operator PerCallImages(Span<BoundOrigin> inputs) => new(inputs, null, null);

        internal BoundOrigin? Published => published;

        internal Koto? Call => call;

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

        // The image of a reserved atom of the binder, null for any other atom.
        internal BoundOrigin? Reserved(BoundOrigin origin)
            => origin is { Kind: OriginKind.Projection, Slot: ClosureValueSlot } ? receiver : IsCallResult(origin) ? result : null;
    }

    // A container's members in declaration order with the syntax each stores (SPEC 11.7: layout, Copy derivation and destruction use
    // only stored Fields and base components; SPEC 15.2.3: the payloads of every Case): a stored Property once, with its annotation; a Case
    // payload once per operand (none for an empty payload); any other member once, storing nothing (Syntax null). PrepareStorage forms the
    // shape from it. Base clauses are no members.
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
                    this.Syntax = field.TypeKoto!;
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
