// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Owns a projection's specification (SPEC 8.5.2, 8.6.1, 8.9.2): the one outcome of what Type an associated projection names on its
// receiver, through the builtin routes, a chain scope's conformance path naming the receiver, or the receiver's conformances registered
// by declaration or selected by a bound reference, whose paths must agree (PathsAgree). ProjectionReading is a storage walk's reading of
// a projection: the identity judge (ClassForm), then the specification. Reads the associated bindings (ResolveAssociated(path),
// AssociatedInPath: Binding.AssociatedTypes) and the conformance tables.
// Binding selection (SPEC 8.2.3 Projections, 8.5.1, 8.6.1; DECISIONS R7-M245): SelectedBindings, the selection of the bindings a
// projection on a constructed member denotes; ResolveAssociated's by-declaration loop, which also proves path conditions, stays a second
// selection until O-639 (e) A4 makes ProjectionSpecification's by-declaration route its reader. Readers: the identity table's binding
// grounds (BindingGrounds, each binding a ground of the projection node) and ContractTypeCore's Member specification (one Type).
// - Responsibility: the member declaration's conformance selected by the projection's Contract declaration, each path's associated
//   identity (AssociatedInPath, the one pattern test) and binding (ResolveAssociated(path, identity)), instanced at the member's
//   arguments and the projection's Origin arguments.
// - Inputs: the member, the projection and the declarations as published.
// - Outputs: the distinct binding instances, appended to the caller's list (the caller takes the count before the call and removes its
//   range after reading it), and `pending` while a binding or its instance is incomplete.
// - Invariants: a function of the declarations; a path is selected only when unconditional, not inherited and named by a reference
//   without Type arguments, and two unequal instances give none, until O-639 (e)'s A1c (the per-node gate), A2 (conditional and
//   inherited paths) and A3 (references with Type arguments).
// - Prohibitions: no judgment (ProveConformance, ProveConstraint, PathConditions, RequestCapability, SameConformanceType,
//   NormalizeProof*, IsGenericInteger), no class form, no collision verdict, no mode parameter, no second copy of the pattern test.
// Head scopes (SPEC 8.2.3 Projections as revised (4), 8.9.2 (14b); O-639 (e) A1a, DECISIONS R7-M<h>): HeadScope, the head premises of a
// scope chain (a path's conditions and the Type's Constraints: identity and Semantics atoms, and connectives over identity atoms) in a
// parentless view owned by the Type's declaration, kept on the chain's start (BindingScope.Head); JointHeadScope, a pair's two heads
// and, where two references meet, their collision substitution, kept on the pair's left path, with the joint head scope's Types (both
// paths' bindings, its connectives' atoms' Types) seeded in its tables (ConstraintEnvironment.HeadTypes, its one writer). No judgment
// enters a head: a Contract, capability or Callable atom is no head premise, and no derived supply is read. Reader: ContractAgreement's
// AssociatedTypesAgree.
public sealed partial class Binding
{
    // SelectedBindings appends at the list's end; its caller takes the count before the call and removes that range after reading it,
    // so a nested call (through ResolveAssociated, or BindingGrounds' Add) leaves the list as it found it.
    private readonly List<BoundType> bindingScratch = new();

    // Whether `fact` is an identity atom or a connective (and, or, not) over identity atoms only: HeadPremise's third arm and the operands
    // ContractAgreement's HeadReading reads.
    private static bool IdentityConnective(BoundConstraint fact)
        => fact.Kind == ConstraintKind.TypeIdentity ||
            (fact.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not && IdentityConnective(fact.Left!) && (fact.Right is null || IdentityConnective(fact.Right)));

    // The Types of a connective head premise's identity atoms (IdentityConnective's operands; HeadPremise keeps no other Or or Not in a
    // head), Types of the joint head scope (JointHeadScope).
    private static void AddAtomTypes(ConstraintEnvironment environment, BoundConstraint fact)
    {
        if (fact.Kind == ConstraintKind.TypeIdentity)
        {
            environment.AddHeadType(fact.Subject!);
            environment.AddHeadType(fact.RequiredType!);
            return;
        }

        AddAtomTypes(environment, fact.Left!);
        if (fact.Right is { } right)
        {
            AddAtomTypes(environment, right);
        }
    }

    // SPEC 8.6.1 (DECISIONS BU-50): what a projection names before its subject substitutes it, asked in the owner declaration's scope, one
    // outcome for every subject. Finality is independence of scope: a Type found there is the answer, since the declaration's premises are
    // each instance's obligations (a builtin arithmetic output or a fixed array's iterator Type, complete, no Subject; else the subject's
    // conformance binding, ResolveAssociated, an inherited conformance's under the base clause's arguments, in the subject declaration's
    // terms with the associated Type's Origin parameters bound to the projection's arguments, for the caller to instantiate under the
    // Subject: as a view, ContractTypeCore, or as a kept part, CompleteProjections); no Type is pending while the pass's evidence is
    // incomplete, the projection has an abstract part (a use scope may carry a premise the declaration's lacks: `T is PrimitiveInteger`
    // for `Wrapping<T>.Output`), or its subject or Contract reference names an input, an Origin included (NamesInputs; SPEC 6.1.4: the
    // input is assumed in the definition and the projection is selected once its substitution closes it), else none, final, whatever the
    // reason: the projection names no Type, and the records are the declarations' and the use's (SPEC 23.1.2). No subject-kind test
    // decides pending or none.
    // W5 (ContractSolver's Completion): Complete only where no route applies (each route's static gate, no chain path naming the
    // receiver, no registered conformance for it), Provisional past any gate.
    private ProjectionOutcome ProjectionSpecification(BoundType projection, BindingScope scope, QuerySite site)
    {
        var builtin = this.BuiltinArithmeticOutput(projection, scope, site, out var completion);
        if (builtin is null)
        {
            builtin = this.FixedArrayIteratorType(projection, out var iterator);
            completion = Meet(completion, iterator);
        }

        if (builtin is not null)
        {
            return new(builtin, null, false, null, default, completion);
        }

        var subject = projection.Components[0];
        var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
        var resolved = this.ResolveAssociated(subject, projection.Symbol!, scope, site, qualifier);
        completion = Meet(completion, resolved.Completion);
        if (resolved.Type is not { } binding)
        {
            // Not yet inferred and not held: an image formed over it holds for its call only (unkeyedReads; design R3.1.4, CC-50 N1).
            this.unkeyedReads += resolved.Pending && !resolved.Held ? 1 : 0;

            // A projection is itself abstract, and one naming an input (an Origin included) waits for its substitution (SPEC 6.1.4).
            return resolved with { Pending = resolved.Pending || subject.HasAbstractPart || qualifier is { HasAbstractPart: true } || this.NamesInputs(subject) || this.NamesInputs(qualifier), Completion = completion };
        }

        return resolved with { Type = this.SubstituteStoredOrigins(binding, projection.Symbol!.Declaration, (BoundOrigin[])projection.OriginArguments) };
    }

    // A projection a storage walk meets at a by-value position, read in the walking node's scope (SPEC 6.2, 8.2.3, 8.6.1; DECISIONS
    // R7-M233): the one identity judge first, so a projection the scope identifies with another Type by a premise is that Type
    // (ClassForm; R7-C3, F's C2 ruling 304), a Type with no Subject; else its specification (ProjectionSpecification). One outcome, which
    // each walk reads by its own contract: the inline walk, a formation fact, reads the Type, Deferred included.
    private ProjectionOutcome ProjectionReading(BoundType projection, BindingScope scope, QuerySite site)
        => this.ClassForm(projection, scope, out var completion) is { Kind: not BoundTypeKind.AssociatedProjection } identified
            ? new(identified, null, false, null, default, completion)
            : this.ProjectionSpecification(projection, scope, site);

    // Binding selection (the file's header).
    private void SelectedBindings(BoundType member, BoundType projection, List<BoundType> into, out bool pending)
    {
        pending = false;
        var associated = projection.Symbol!;
        var qualifier = projection.Components.Count == 2 ? projection.Components[1] : null;
        if (member.Symbol is not { } owner || qualifier is { Kind: BoundTypeKind.Constructed } || associated.Scope.Owner.BoundSymbol is not { } contract ||
            this.SelectConformance(member, contract, owner.Scope, QuerySite.Nested, out _) is not { } identity)
        {
            return; // a Contract reference with Type arguments selects by reference (a proof): none until A3
        }

        var start = into.Count;
        for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
        {
            var path = this.impls.PathsOf(identity)[i];
            if (path.InheritedFrom is not null || path.Premises is not null ||
                this.AssociatedInPath(path, member, associated, qualifier, path.Scope, QuerySite.Nested) is not { } selected)
            {
                continue; // the restriction: unconditional, not inherited (until A2)
            }

            var answer = this.ResolveAssociated(path, selected);
            var binding = answer.Type;
            var instance = binding is null ? null : this.StoredType(this.SubstituteStoredOrigins(binding, associated.Declaration, (BoundOrigin[])projection.OriginArguments), member);
            pending |= instance is null && (binding is not null || answer.Pending); // a refused instance is pending, as ContractTypeCore's route
            if (instance is null)
            {
                continue;
            }

            if (into.Count == start)
            {
                into.Add(instance);
            }
            else if (!ReferenceEquals(into[start], instance))
            {
                into.RemoveRange(start, into.Count - start); // the unequal-instance test (interned: equal instances are one object); A1c's gate replaces it
                return;
            }
        }
    }

    // Head scopes (the file's header). SPEC 8.2.3 Projections (revised (4): path heads), 8.5.5, 8.9.2 (14b): the head scope of the scope
    // chain from `start`, a view of its own (no parent). `start` is a conformance path's scope (the path's head scope), owned by the Type's
    // declaration, the head's Owner.
    // - Premises: the head premises (HeadPremise) among the direct facts of the chain from `start` to its root: a path's conditions (an
    //   inherited path's substituted conditions on its own scope; a block's on the block scope) and the Type's Constraints with its
    //   enclosing declarations' (D: 8.2.3's nominal row); no other scope of the chain holds a Constraint. Never a derived supply
    //   (DerivedFacts), and never a Contract, capability or Callable atom, which are judgments.
    // - Origin relations: D's `origin` relations are no fact; they reach the head through its Owner, where the classes decide the Origin
    //   attribute (OriginsAgree at the table's Owner).
    // - Its Types are compared by HeadIdentityProven alone; its projection nodes ground through SelectedBindings, each path's bindings as
    //   stored (written).
    // Kept on `start` (Head) and refilled in place at its first read after `start`'s Reset: a warm pass allocates nothing.
    private BindingScope HeadScope(BindingScope start)
    {
        var scope = start.Head ??= new BindingScope(start.Owner, start.Owner); // the limit is the Type's (SPEC 8.3.3)
        if (start.HeadFilled)
        {
            return scope;
        }

        start.HeadFilled = true;
        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        for (var current = start; current is not null; current = current.Parent)
        {
            this.AddHeadPremises(environment, current);
        }

        return scope;
    }

    // The head premises among `scope`'s direct facts, added to `environment` (HeadScope's chain, JointHeadScope's overlap).
    private void AddHeadPremises(ConstraintEnvironment environment, BindingScope? scope)
    {
        if (scope?.Constraints is not { } facts)
        {
            return;
        }

        foreach (var fact in facts.DirectFacts)
        {
            if (this.HeadPremise(fact) is { } premise)
            {
                this.AddConstraintFact(environment, premise);
            }
        }
    }

    // A head premise (SPEC 8.2.3 revised (4), 8.3.4, 8.9.1 step 1 and 8.9.2 (14b) as revised): an identity or Semantics atom as written;
    // a Semantics premise written with and, or or not over one subject as the one Semantics atom of its admitted set (SemanticsPremise,
    // SemanticsSet, as ProveProposition reads it), so DisjointConformanceFacts, which compares Semantics atoms by mask, reads it; a
    // connective all of whose atoms are identity atoms (IdentityConnective: `A is i32 or u8`, `A is not i32`) as written: no ground
    // (8.2.3: atoms under or or not are none; IdentityClasses.SeedTypes stops at an identity atom, so no table changes), read only by the
    // joint head scope's contradiction test (ContractAgreement's HeadsNeverMeet), whose atoms' Types the joint head names itself
    // (AddAtomTypes); anything else is none (a connective with a Contract, capability or Callable atom: a judgment).
    private BoundConstraint? HeadPremise(BoundConstraint fact)
        => fact.Kind is ConstraintKind.TypeIdentity or ConstraintKind.Semantics ? fact :
            fact.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not && ClauseSubject(fact) is { } whole && SemanticsPremise(fact, whole)
                ? this.InternConstraint(new(ConstraintKind.Semantics, whole, mask: SemanticsSet(fact))) : IdentityConnective(fact) ? fact : null;

    // SPEC 8.9.2 (14b): a pair's joint head scope, no parent: both paths' head premises and, where two references meet, the overlap's
    // head premises (its collision substitution and the references' identity, ContractOverlapScope); the facts AddOverlapFacts adds there
    // from b's chain pass HeadPremise only as b's head premises again, which add nothing. Kept with the pair's left path (JointHeadScopes,
    // as OverlapScopes) and refilled in place at each read.
    private BindingScope JointHeadScope(BoundConformancePath a, BoundConformancePath b, BindingScope? overlap)
    {
        var scopes = a.JointHeadScopes ??= new();
        BindingScope? scope = null;
        for (var i = 0; i < scopes.Count && scope is null; i++)
        {
            scope = ReferenceEquals(scopes[i].Right, b) ? scopes[i].Scope : null;
        }

        if (scope is null)
        {
            scopes.Add((b, scope = new BindingScope(a.Type.Declaration, a.Type.Declaration)));
        }

        scope.Reset();
        scope.Parent = null;
        var environment = scope.Constraints ??= new();
        foreach (var fact in this.HeadScope(a.Scope).Constraints!.DirectFacts)
        {
            this.AddConstraintFact(environment, fact);
        }

        foreach (var fact in this.HeadScope(b.Scope).Constraints!.DirectFacts)
        {
            this.AddConstraintFact(environment, fact);
        }

        this.AddHeadPremises(environment, overlap);

        // The joint head scope's Types (r1.5): both paths' bindings as stored and the Types of its connective premises' identity atoms, the
        // Types its readings compare (HeadIdentityProven, HeadIdentityReading), seeded as nodes of its tables, never premises.
        foreach (var type in a.AssociatedStorage.Values)
        {
            environment.AddHeadType(type);
        }

        foreach (var type in b.AssociatedStorage.Values)
        {
            environment.AddHeadType(type);
        }

        foreach (var fact in environment.DirectFacts)
        {
            if (fact.Kind is ConstraintKind.Or or ConstraintKind.Not)
            {
                AddAtomTypes(environment, fact);
            }
        }

        return scope;
    }

    // `qualifier` is the declaring Contract reference of the projection (SPEC 8.6.1); a bound reference of a Contract with Type
    // arguments selects that conformance, and a Contract without them has one conformance per Type. `pending`: a null result is not final
    // (as the path's ResolveAssociated); once the pass's evidence is complete, a Type without the conformance gives none. The paths whose
    // conditions the receiver meets must agree (PathsAgree), else none. The path the binding comes from is returned with it, its Scope the
    // conformance scope (SPEC 8.8.2, D + P) the binding was formed in, and the path's associated identity it binds, as the outcome's
    // Type (the binding in the subject declaration's terms), Path and Identity. W5: Complete when no chain path names the receiver and no
    // conformance is registered for it by declaration. SPEC 8.3.3 Finality, 8.6.3 (R7-C2e2 e2-3b Revision 4): in a requirement's
    // evidence, a path the evidence holds pending (PathConditions) names no Type: the projection stays itself there, its outcome Held (the
    // held mark, EvidenceProjection), and only a judgment that reads that part reads the obligation pending. A formation read uses dev's
    // deferred binding, whose retained obligation the written site's formation proves after the conformance holds. A binding chosen
    // without a Proven route is Deferred, except at a receiver holding a value inference has not determined (PendingReceiver; PLAN
    // G1792, until O-639 (e) A4): there an unproven route gives no Type and the outcome is Undecided.
    private ProjectionOutcome ResolveAssociated(BoundType receiver, BindingSymbol associated, BindingScope scope, QuerySite site, BoundType? qualifier)
    {
        var pending = this.AssociatedEvidencePending;
        var named = false;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.ConformancePath is { } path && ReferenceEquals(path.Type, receiver.Symbol))
            {
                named = true;
                if (this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) is { } selected)
                {
                    var found = this.ResolveAssociated(path, selected);
                    return found.Type is { } type ? new(type, receiver, false, path, selected, Completion.Provisional) : found.Failed ? found with { Path = path, Identity = selected } : found;
                }
            }
        }

        var constructed = qualifier is { Kind: BoundTypeKind.Constructed };
        if (receiver.Symbol is null ||
            this.SelectConformance(receiver, associated.Scope.Owner.BoundSymbol!, constructed ? qualifier : null, scope, site, out _) is not { } identity)
        {
            return new(null, null, pending, null, default, named || (receiver.Symbol is not null && constructed) ? Completion.Provisional : Completion.Complete);
        }

        (BoundType Binding, BoundConformancePath Path, BoundRequirement Identity)? available = null;
        (BoundType Binding, BoundConformancePath Path, BoundRequirement Identity)? unproven = null;
        (BoundConformancePath Path, BoundRequirement Identity)? failed = null;
        var conflicting = false;
        var heldRoute = false;
        var undecided = false;
        for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
        {
            var path = this.impls.PathsOf(identity)[i];
            var condition = this.PathConditions(path, receiver, scope, site, out var held);
            if (condition == ConstraintProof.Error)
            {
                return new(null, null, pending, path, this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) ?? default, Completion.Provisional) { Failed = true };
            }

            if (condition == ConstraintProof.Refuted || this.AssociatedInPath(path, receiver, associated, qualifier, scope, site) is not { } selected)
            {
                continue;
            }

            if (held)
            {
                pending = true;
                heldRoute = true;
                continue;
            }

            var answer = this.ResolveAssociated(path, selected);
            if (answer.Type is not { } binding)
            {
                pending |= answer.Pending;
                undecided |= answer.Undecided;
                failed ??= answer.Failed && condition == ConstraintProof.Proven ? (path, selected) : null;
                continue;
            }

            if (condition == ConstraintProof.Proven)
            {
                if (available is { } agreed && !this.PathsAgree(agreed.Binding, binding, receiver, scope, site))
                {
                    return new(null, null, pending, null, default, Completion.Provisional);
                }

                available = (binding, path, selected);
            }
            else if (this.PendingReceiver(receiver))
            {
                undecided = true; // the route's condition reads a value not determined yet: no Type, as an undecided binding (answer.Undecided above)
                continue;
            }

            conflicting |= unproven is { } other && !this.PathsAgree(other.Binding, binding, receiver, scope, site);
            unproven = (binding, path, selected);
        }

        return (available ?? (conflicting ? null : unproven)) is { } chosen ? new(chosen.Binding, receiver, false, chosen.Path, chosen.Identity, Completion.Provisional) { Deferred = available is null }
            : new(null, null, pending, failed?.Path, failed?.Identity ?? default, Completion.Provisional) { Held = heldRoute, Undecided = undecided, Failed = failed is not null };
    }

    // SPEC 8.2.3, 8.6.1, 8.6.3, 8.3.3 Finality (R7-C2e2 e2-5b, e2-3b Revision 4): a path's conditions at a receiver, and whether the
    // requirement's evidence in progress holds the path pending (`held`): the path's evidence (its conditions and, for a path they do not
    // rule out, the receiver's formation, one answer) depends on an obligation that evidence holds (EndHeldAnswer). A formation read holds
    // none, so it reads the conditions alone. Its `held` is the held mark's one source (ProjectionOutcome.Held, EvidenceProjection).
    private ConstraintProof PathConditions(BoundConformancePath path, BoundType receiver, BindingScope scope, QuerySite site, out bool held)
    {
        held = false;
        if (this.FormationRead)
        {
            return this.PathEvidence(path, receiver, scope, site);
        }

        var mark = this.BeginAnswer();
        var condition = this.PathEvidence(path, receiver, scope, site);
        var evidence = condition is ConstraintProof.Proven or ConstraintProof.Unknown ? CombineProof(condition, this.InstanceFormation(receiver, scope, site), true) : condition;
        held = this.EndHeldAnswer(mark, evidence);
        return condition;
    }

    // SPEC 8.3.3 Finality, 8.6.3, 8.3.1 (R7-C2e2 e2-5b, design R3.1; DECISIONS R7-M47): a comparison's side `type` as the requirement's
    // evidence in progress reads it, the one answer the relations' projection arms ask. Held (true): a projection that evidence keeps as
    // itself because a path its receiver meets rests on an obligation the evidence holds pending (ProjectionOutcome.Held, from
    // PathConditions' `held`); such a part is neither its binding nor absent: a relation reading it holds and binds nothing, and its
    // reader's verdict is Unknown. Else `image`: a projection whose specification names a Type, as its image in the comparison's scope
    // (ContractType, the evidence query's entry), which the relation reads in its place. The kind test's rule: an image that is itself a
    // projection gives no image, so the relation reads the written side. It is also the relation walk's termination guarantee: an image
    // read in the side's place that were a projection would ask this answer again on the same kind, without end on cyclic bindings. Else
    // neither, which keeps the side's verdict (Refuted where a relation reads it): a projection that fails, has no conformance or is not
    // yet inferred, any other Type, and every side in a formation read (it holds none: the bracket is ConditionalConformances'
    // BeginEvidence and EndEvidence, read through FormationRead). Asked inside the evidence that kept the part, so it reads the same open
    // and held obligations.
    private bool EvidenceProjection(BoundType type, BindingScope scope, QuerySite site, out BoundType? image)
    {
        image = null;
        if (this.FormationRead || type.Kind != BoundTypeKind.AssociatedProjection)
        {
            return false;
        }

        var outcome = this.ProjectionSpecification(type, scope, site);
        image = !outcome.Held && outcome.Type is not null && this.ContractType(type, scope) is { Kind: not BoundTypeKind.AssociatedProjection } formed ? formed : null;
        return outcome.Held;
    }

    // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-5b, design R3.3.4 (H), CC-57 item 5): whether a comparison's pair of the implementation's
    // `actual` and the requirement's `expected` holds, the one answer the judge's and CollectOriginInference's projection arms read. A
    // pair that is one Type under the comparison's binders (SignatureEquals, its Origins excluded) is not held: its reader relates it
    // structurally, Origins included. Else a held side (EvidenceProjection) holds the pair; where neither does, each side's image (null:
    // none) is read in its place. Outside a comparison's scope nothing holds and no side has an image.
    private bool HeldPair(BoundType actual, BoundType expected, in CallableInstance comparison, QuerySite site, out BoundType? actualImage, out BoundType? expectedImage)
    {
        actualImage = null;
        expectedImage = null;

        // A comparison without binders compares slots by identity (SignatureSlotEquals).
        return comparison.Scope is { } scope && !SignatureEquals(actual, expected, comparison.ActualBinder!, comparison.ExpectedBinder!) &&
            (this.EvidenceProjection(actual, scope, site, out actualImage) || this.EvidenceProjection(expected, scope, site, out expectedImage));
    }

    // SPEC 8.5.5, 8.6.3 (R7-C2e2 e2-5b, design R3.3.5, CC-57 item 3): whether `type` is a projection whose binding depends on a missing
    // associated Type of the current definition (ProjectionOutcome.Undecided), the one fact an identification reads as Unknown at that
    // node (SignatureRelation). No held mark (HeldPair's) and no pass-wide flag decide it, and one receiver test only: ResolveAssociated's
    // PendingReceiver arm, an unproven route at a receiver holding a value inference has not determined (PLAN G1792, DECISIONS R7-M246;
    // Transitional until O-639 (e) A4).
    private bool UndecidedProjection(BoundType type, BindingScope scope, QuerySite site)
        => type.Kind == BoundTypeKind.AssociatedProjection && this.ProjectionSpecification(type, scope, site).Undecided;

    // SPEC 8.5.5, 8.3.3 Finality (PLAN G1792; DECISIONS R7-M246): whether ResolveAssociated's fallback skips an unproven route at
    // `receiver` because the receiver holds a value inference has not determined (HoldsPendingProjection, BindType's publication predicate):
    // before its component's request (an Undecided binding) or inside it (a binding the run's hold leaves without a Type). The route's
    // condition reads that value, so it gives no Type and the outcome is Undecided; the projection stays pending, withheld with its receiver
    // (C4 rulings 8-9), and each run normalizes it under its hold. Receiver-wide: while the value is undetermined, a route whose condition
    // reads another argument is skipped too (the fallback is dev's, A4 removes it). The one receiver test that decides Undecided (e2-5b's
    // contract excepted, UndecidedProjection): the held arm never publishes Undecided (CC-64), so a run's undetermined value shows only here.
    [Transitional("R7", Reason = "The Deferred fallback's exception at a receiver holding an undetermined value (PLAN G1792), until O-639 (e) A4 deletes the fallback and ProjectionOutcome.Deferred with it.")]
    private bool PendingReceiver(BoundType receiver) => this.HoldsPendingProjection(receiver);

    // SPEC 8.9.2 (DECISIONS BU-50, revised by bu55): two conformance paths of a receiver agree on an associated Type when their bindings are
    // one Type as written or as the receiver's Types. Each binding is in the subject declaration's terms, normalized under its own path's
    // conditions only: OwningIterator's direct `Self is LendingIterator` binds `I.(LendingIterator).LentItem(step)` and its refinement path
    // through `Self is Iterator when I is Iterator` binds `I.Item` (Iterator's `LendingIterator.LentItem(step) is Item`), both i32 under
    // OwningIterator<Counter>. The instances are judged by SameConformanceType, as the declaration's agreement check judges two paths.
    private bool PathsAgree(BoundType left, BoundType right, BoundType receiver, BindingScope scope, QuerySite site)
        => this.SameCompleteType(left, right) ||
            (this.StoredType(left, receiver) is { } x && this.StoredType(right, receiver) is { } y && this.SameConformanceType(x, y, scope, site));

    // ProjectionSpecification's one outcome (DECISIONS BU-50): the Type, with the Subject it is instantiated under (none for a builtin's
    // complete Type), the conformance path it comes from (its Scope the binding's conformance scope) and the path's identity it binds (a
    // binding's node, DECISIONS BU-65); else Pending (nothing decides it yet) or none; with its Completion (W5). A path's binding answer
    // (ResolveAssociated(path)) is one too: its Type, Pending and Undecided, the route naming the Subject, Path and Identity.
    private readonly record struct ProjectionOutcome(BoundType? Type, BoundType? Subject, bool Pending, BoundConformancePath? Path, BoundRequirement Identity, Completion Completion)
    {
        // R7-C2e2 e2-5b: no Type because the requirement's evidence in progress holds a path the receiver meets pending (PathConditions'
        // `held`), so Pending too; set only by ResolveAssociated's held path, never in a formation read (EvidenceProjection reads it).
        internal bool Held { get; init; }

        // R7-C2e2 e2-5b (design R3.3.5, CC-57 item 3, CC-63): no Type because a route the receiver meets has a binding nothing decides
        // yet (a missing associated Type of the current definition, SPEC 8.5.5), published by ResolveAssociated(path) from its own arm,
        // or, until O-639 (e) A4 (PLAN G1792), by the receiver loop for an unproven route at a receiver holding a value inference has not
        // determined (PendingReceiver, the one receiver test); never from the pass-wide flag or a held path (UndecidedProjection reads
        // it). Pending's contract (the pass's evidence in progress) is another: neither implies the other.
        internal bool Undecided { get; init; }

        // R7-C2e2 e2-5b T (SPEC 8.6.3, 8.8.2, 8.3.3): the Type comes from a route whose conditions are not Proven at the receiver (the
        // fallback of ResolveAssociated): a written Type's formation reads it (8.6.3's deferred binding, whose retained obligation its
        // written site proves); no proof reads it (ContractTypes' Deferred, NormalizeProofTypeCore).
        internal bool Deferred { get; init; }

        // R7-C6 c (SPEC 8.3.2, 8.6.3; DECISIONS R7-M233): no Type because the binding of a route the receiver meets is rejected: its
        // conformance refused (RefusedConformance), its specification failed (BU-50's state 3, an inline cycle) or its path's conditions
        // are Error at the receiver. ResolveAssociated(path) publishes it and the receiver's loop carries it with Path and Identity; only
        // a component summary's reading reads it (Error resting on the failed node), every other reader tests Type first.
        internal bool Failed { get; init; }
    }
}
