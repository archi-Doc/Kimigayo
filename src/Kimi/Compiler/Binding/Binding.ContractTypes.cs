// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Owns a Type's reading in a scope (ContractType): a Contract's Self replaced by the conforming Type and completed associated identities
// normalized, without member selection, each distinct part once per call (contractParts); the image of a conformance's requirement
// (RequirementPart); a Type or Contract reference that a Contract's declaration writes, instantiated for a conforming Type
// (InstantiatedType, InstantiatedContract), and a declared conformance identity's reference read at a receiver (ConformanceInstance).
// A reading substitutes no bound Contract reference and no scope names one (DeclaredImage's rule (b); PLAN G2607): the conforming
// declaration's T, or the caller's, and the Contract's are one Type (`Self is G<B>.K` in `struct G<T>`), so only the maker of a declared
// Type's image, which knows whose terms it is written in, applies the reference, once: DeclaredImage, through RequirementPart for a
// conformance, and InstantiatedType for a Contract's declaration (SPEC 8.6.4, 9.7.1).
// Reads the conformance tables and the scope's facts. No answer names the conformance paths it resolved through: a component summary
// reads a binding's node (DECISIONS R7-M233). A projection it leaves unresolved resting on a record, where its Member arm's closed
// selection rested (a head's premise error, a nested read's or a blocking rival's rest, or past PremiseClosureLimit) or the projection's
// specification is Failed (ProjectionOutcome.Rest: a rejected binding, a failed input, or the route's selection resting), is answered by
// the record's category at one rest point: on a reached limit's record, its rested projection (BoundTypeKind.RestedProjection,
// TyCtxt.Rested; the owner's O-690 (a)), of which it is the one owner and which it reads as the projection it stands for, so an image
// never nests and is formed in its own query's scope; on a Language record, the projection with the record kept for the scope
// (contractRests; the owner's O-691 (a)). Read by TypeIdentity's readings (O-639 (e) A2, A4-2; DECISIONS R7-M233, R7-M271, R7-M275).
public sealed partial class Binding
{
    // The images of ContractType's queries (DECISIONS BU-64): one outermost call is a query, its scope, Self, normalize flag and
    // normalizingAssociated's set fixed, so each distinct part is rewritten once per query; the held Type and a length's values continue
    // the query (ContractPart). The set changes only by a push after a part's components are rewritten, popped before that part returns,
    // and what runs under the push enters ContractType afresh: a nested query (the inner entry) in its own frame. Keyed without the guard
    // set (R7-C2e2 e2-5b), so an entry is kept in the base (ContractQuery.Kept) only where its formation read nothing that can differ between the queries that read the base, and any other in
    // its query's own frame; a read looks in the base first, then in the own frame (TypeMemo's base read). The base is the frame of the evidence in progress (BeginEvidence: evidenceQuery),
    // whose every call reads it and which asks unkeyedReads and guardReach. Where none is open, each nested query directly under the outermost call begins one and ends it, for itself and the queries
    // under it (PLAN G4422): what one has formed the next reads, or n bindings that each name the one before twice are formed 2^n times. Those queries have one scope, Self and flag, and
    // ContractTypeCore alone begins them, so no state that a caller sets differs between them, and this base asks guardReach alone. This rests on the table's contract (DECISIONS BU-285), not on
    // equality with a recomputation: the base's entry answers every query that reads it, and an entry kept for its query answers that
    // query. A hit on an entry kept for its query beside a base counts as its formation's read did, so an image formed over it is
    // kept for its query too (CC-53 B1). A hit on one an evidence kept for itself is that evidence's read (evidenceReads). A run of the associated
    // inference keeps no images of its own: each of its answers is Provisional (AssociatedEvidencePending).
    private readonly TypeMemo<(BoundType Part, BindingScope Scope, BoundType? Self, bool Normalize), (BoundType Image, Completion Completion)> contractParts = new();

    // SPEC 8.8.2, 8.3.2, 23.1.2 (O-639 (e) A2, A4-2; DECISIONS R7-M271, R7-M275; the owner's O-691 (a)): the images ContractTypeCore
    // answered unresolved in its query's scope resting on a Language record (a head's premise error's clause, a nested read's or a blocking
    // rival's record, a Failed specification's Rest), kept with the image for the pass, so a judgment over the image reads that rest with
    // no second selection, as a failed input (ContractRestRead: IdentityPremiseErrorRead, and J1's judgment, ProveProposition, as its
    // proof's limit). A rest on a reached limit's record is never an entry: its image is the rested projection (TyCtxt.Rested), since the
    // rest point decides once by the record's category. Written by ContractTypeCore alone, the first rest of an image kept; cleared by
    // ResetPass (rejected programs only: an entry is a record's).
    private readonly Dictionary<(BoundType Image, BindingScope Scope), PremiseFailure> contractRests = new();

    // SPEC 8.6.3 (R7-C2e2 e2-5b, design R3.1.1): the query of contractParts the innermost requirement's evidence began (BeginEvidence),
    // spanning every ContractType call until EndEvidence, or that of a loop over one scope's facts (BeginParts); 0 where none is open, a formation
    // read (BeginFormation) included. Written only by ConditionalConformances' brackets.
    private uint evidenceQuery;

    // The reads a formation made that contractParts' key does not carry and that can differ between the calls of one evidence (design R3.1.1, R3.1.4), but for the
    // guard's stack (guardReach): every hit on an open obligation, held or not (OpenObligation, ReadOpen: HeldPending tests the
    // innermost evidence, which can begin inside the formation; CC-77 P1), the body's binding (ReadBodyBinding) and a projection not yet
    // inferred (ProjectionSpecification). An entry whose formation raised none and lies on no cycle of the guard is the same in every call of
    // its evidence; any other keeps its own query. Only ever raised: a store compares it before and after a formation.
    private int unkeyedReads;

    // The lowest height of the guard's stack (normalizingAssociated) that the formation in progress has hit; int.MaxValue: none. What a formation that begins at height h pushes stands at h and
    // above. So a hit below h reads what stands around it, and one at h is on what it entered first: it lies on a cycle, whose projections have another form where another of them is entered
    // first (`T is Pack<i32, U.Item>, U is Pack<(T.Item, bool), i32>`). It is kept for its query. Where each hit is above h, the cycle lies within it: nothing that it read leads back to it, so
    // no reader stands within what it read, and each would form the same (PLAN G4461). The guard's stack is the only one of these states that
    // differs between the nested queries of one outermost call (PLAN G4422): an obligation, an evaluation of the inference, a binding being formed or the body's binding that one of them
    // meets open stands open around the call, and what a query's own question opens is closed when it is answered. BeginReach starts it anew and EndReach hands the lower one on.
    private int guardReach = int.MaxValue;

    // The reads a formation made that are the same throughout the evidence in progress but can differ in another (R7-C2e2 e2-5b 3b3a-2,
    // CC-77 P1): an obligation it opened (OpenObligation's open arm) and an entry that evidence kept (a contractParts entry stamped with
    // evidenceQuery, an inferred binding's value kept for it: AssociatedBinding.Evidence). No site raises it and unkeyedReads both. Only
    // ever raised: ResolveAssociated's inferred arm compares it before and after InferredEvidence.
    private int evidenceReads;

    private BindingScope? keyView; // The view of the keys that name an Origin (KeyScope), once asked.

    // The scaling rows' measure: the parts ContractType rewrote past its memo in this compilation (ContractTypeCore's runs).
    internal int ContractPartWork { get; private set; }

    // SPEC 8.6.1, 8.2.3 (design-t 13.3, PLAN G2301): the Contract reference that the declared conformance of `self` which `reference`
    // selects states, at `self` (KnownConformance), with the conformance's associated-Type bindings in it; null where `self` declares none.
    // The one reading of a handed requirement at a known Self: its record (TyCtxt.RecordOf), its clauses (AddEvidence) and the relation of
    // its Contract arguments (Binding.ConformanceArguments).
    internal BoundType? ConformanceReference(BoundType self, BoundType reference) => this.KnownConformance(self, reference, default)?.Reference;

    // SPEC 3.3.1, 8.13.3 (DECISIONS R7-M659): the view in which the back end asks, after the pass, about `self`, a Type with no abstract part, and a
    // Contract reference. Where neither names an Origin, the key is one Type and is asked as that Type, a condition as it is written. Any other key
    // is every Type that is it but for declared Origins. Its view has no premise, and each Type formed in it is settled (ContractTypeAnswer; TyCtxt.Settled),
    // a condition's as the instance's own, so a condition fails there only where it fails for each of them, a negated one too (InstanceProof): the
    // one atom that Binding refutes by an Origin alone, a conformance to a reference that holds one, is Refuted where it fails for each and else
    // Unknown (ResolveConformance). So one that itself writes an Origin may hold there though it fails for each. An atom of another kind that an
    // Origin decides, an identity or Owned, Binding leaves Unknown, so no accepted use rests on its negation. The view is a scope of its own, by
    // which every answer that a proof keeps is kept apart (IsKeyView).
    internal BindingScope KeyScope(BoundType? self, BoundType? reference)
        => self is { MayNameOrigin: true } || reference is { MayNameOrigin: true } ? this.keyView ??= new(this.Library.Kotonoha.RootKoto) : this.EffectPremises(null);

    // SPEC 8.2.3 (DECISIONS R7-M659): the Type that an associated projection on a closed subject names: the binding of a path that holds at the
    // subject's key (WitnessPath, KeyScope), its Origins for the reader to erase: any one, since paths whose heads may meet have one Item, whatever their
    // conditions (8.9.2). Where the subject declares none, a built-in's (StatedType). Null where it names no Type. Reader: TyCtxt.Settled.
    internal BoundType? DeclaredItem(BoundType projection)
    {
        var (subject, reference) = (projection.Components[0], projection.Components[1]);
        var scope = this.KeyScope(subject, reference);
        if (this.WitnessPath(null, subject, reference, scope, QuerySite.AfterPass) is not { Path: { } path })
        {
            return this.StatedType(projection, this.EffectPremises(null)) is { IsAbstract: false } item ? item : null;
        }

        return this.AssociatedInPath(path, subject, projection.Symbol!, reference, scope, QuerySite.AfterPass) is { } identity &&
            this.FormedBinding(path, identity) is { } binding ? this.StoredType(binding, subject) : null;
    }

    // Whether `type`'s form as its contract states it (StatedType) can give another row than `type` as written: it names a projection, and an Origin or
    // an input whose atom one is (BoundType.AtomRoot). Another Type's form may name one through an identity premise, but where that premise holds, its
    // closed subject's binding names `static` alone, whose relations all hold (SPEC 15.2.3).
    private static bool NamesStatedType(BoundType type) => type.NamesAssociatedProjection && (type.CarriesOrigin || type.AtomRoot is not null);

    // Whether a scope is the view of a key that names an Origin (KeyScope): its readers settle each Type and rule out by a head alone.
    private bool IsKeyView(BindingScope scope) => ReferenceEquals(scope, this.keyView);

    // SPEC 8.6.1, 8.2.3 (design-t 15.1, M's C12): the declared conformance of `self` that a handed requirement's Contract reference
    // `reference` selects, with its reference at `self` as ContractType forms it in the scope of `self`'s declaration (ConformanceInstance,
    // its associated projections normalized; t-restart revision 1, R1.1): of `reference`'s Contract declaration, and one Type with
    // `reference` but for Origins, which the handing contract relates at each same place (ConformanceArguments). `Self is Multipliable<f64>`
    // and `Self is Multipliable<Vec2>` are two conformances, told apart by their Type arguments. Not SelectConformance: it compares
    // complete Types, Origins included (SameCompleteType), and the reference's Origins are the handing callee's own (`Src<ref{j}/i32>`
    // at a conformance `Src<ref{w}/i32>`), so it selects none. Exact by 8.9.1: two conformances differing by Origins alone
    // collide, so two matches with different references select none (M's C12 guard), never the first; members naming one reference are
    // one conformance (SelectConformance's set), the first its representative. Null where `self` declares none. Two that differ by
    // Origins alone may be given by refinements (`Np<A>` and `Np<C>`; 8.9.1 compares the direct ones): `known` lists every match, of which a
    // use takes any (EvidenceAt). The one lookup of ConformanceReference, HasEvidence, EvidenceAt and GivenEvidence, whose `view` reads the references that the
    // conformances state as the caller's premises give them (Seen), as it reads `reference`; no other has one.
    private (BoundConformance Identity, BoundType Reference)? KnownConformance(BoundType self, BoundType reference, in RetentionView view, List<(BoundConformance Identity, BoundType Reference)>? known = null)
    {
        if (self.Symbol is not { } owner || this.ConformancesOf(owner) is not { } identities)
        {
            return null;
        }

        (BoundConformance Identity, BoundType Reference)? one = null;
        var (erased, several) = (this.types.Erase(reference), false);
        for (var i = 0; i < identities.Count; i++)
        {
            if (ReferenceEquals(identities[i].Contract.Type?.Symbol, reference.Symbol) && this.StatedReference(identities[i], self, view) is { } bound &&
                ReferenceEquals(this.types.Erase(bound), erased))
            {
                known?.Add((identities[i], bound));
                one ??= (identities[i], bound);
                several |= !ReferenceEquals(bound, one.Value.Reference);
            }
        }

        return several ? null : one;
    }

    // The Contract reference that `identity`, a conformance with a bound one, states at `self` (KnownConformance); null where the substitution is refused.
    private BoundType? StatedReference(BoundConformance identity, BoundType self, in RetentionView view)
        => this.ConformanceInstance(identity.Contract.Type!, self) is { } instance ? this.Seen(this.ContractType(instance, this.ConstraintScope(self.Symbol!.Declaration)), view) : null;

    /// <summary>Substitutes Contract Self and normalizes completed associated identities without performing member selection.</summary>
    /// <remarks>A Type with neither an abstract part nor an Origin is its own image: a Contract's Self is a Parameter and normalization
    /// rewrites only abstract kinds, so a shared closed part is never walked (DECISIONS BU-19). Any other part is rewritten once per call
    /// (contractParts, DECISIONS BU-64).</remarks>
    private BoundType ContractType(BoundType type, BindingScope scope, BoundType? self = null, bool normalize = true)
        => this.ContractTypeAnswer(type, scope, self, normalize).Image;

    // SPEC 8.2.3 (PLAN G2863): the Type `type`, written in `scope`, as a declaration's contract states it: each projection in it resolved there, on
    // a constructed subject or one identical with one, and none left in a rested form, whose reader forms it again in its own query (TyCtxt.Unrested).
    // The one reading of a written Type: where it is bound (NormalizedProjection) or, for a clause, which keeps its projections as written while the
    // premises it is resolved by are bound, once they are (PublishStatedTypes, OwedType). An associated specification's is formed the same way as its
    // conformance's binding (FormBinding), where OwedType reads it (SpecifiedForm).
    private BoundType StatedType(BoundType type, BindingScope scope)
        => type.NamesAssociatedProjection ? this.types.Unrested(this.ContractType(type, scope)) : type;

    // SPEC 15.6.1, 8.6.1 (PLAN G2863): the Type whose rows the declaration owes where `node` writes `type`: as its contract states it, the published
    // form of a clause's (PublishStatedTypes) or of an associated specification's (SpecifiedForm), else (a part of a written Type, a closed
    // obligation's) formed here, at the site of the clause's owner or `node`. The reference of a clause `Self is C` owes none: its conditions are the
    // conformance's, which each use proves. So it stays as written, whose rows are still judged (PLAN G2384 removes them, and this exception with them).
    private BoundType OwedType(BoundType type, Koto node)
    {
        if (!NamesStatedType(type))
        {
            return type;
        }

        Koto? current = node;
        while (current is not (null or IsKoto or DeclarationKoto))
        {
            current = current.Parent;
        }

        if (current is IsKoto clause && IsSelfConstraint(clause))
        {
            return type;
        }

        var scope = this.ConstraintScope(node);
        if ((scope.Constraints?.StatedForm(type) ?? (current is IsKoto { IsAssociatedConstraint: true } specification ? this.SpecifiedForm(specification, type) : null)) is { } form)
        {
            return form;
        }

        var site = this.OpenQuerySite(current is IsKoto ? scope.Owner : node);
        try
        {
            return this.StatedType(type, scope);
        }
        finally
        {
            this.CloseQuerySite(site);
        }
    }

    // ContractType's answer with its Completion (W4, ContractSolver's): Complete for its own image, else ContractTypeCore's.
    // The outer entry: a query of its own over the given inputs.
    private (BoundType Image, Completion Completion) ContractTypeAnswer(BoundType type, BindingScope scope, BoundType? self = null, bool normalize = true)
        => this.ContractTypeAnswer(type, new ContractQuery(scope, self, normalize, 0, this.evidenceQuery));

    // The inner entry: a nested query with `running`'s fixed inputs, its own contractParts frame begun here and ended in its finally
    // (the calls under ContractTypeCore's guard push, whose scope, Self and normalize are their query's). The first one under a call that has
    // no base begins one below it, for itself and the queries under it.
    // In the view of a key each Type is settled (KeyScope), a question's as a condition's.
    private (BoundType Image, Completion Completion) ContractTypeAnswer(BoundType type, in ContractQuery running)
    {
        var key = this.IsKeyView(running.Scope);
        if (key || (!type.HasAbstractPart && !type.CarriesOrigin))
        {
            return (key ? this.types.Settled(type) : type, Completion.Complete);
        }

        var kept = running is { Parts: not 0, Kept: 0 } ? this.contractParts.Begin(this.storageVersion) : 0;
        var query = this.contractParts.Begin(this.storageVersion);
        try
        {
            return this.ContractTypeCore(type, running with { Parts = query, Kept = kept != 0 ? kept : running.Kept });
        }
        finally
        {
            this.contractParts.End(query);
            if (kept != 0)
            {
                this.contractParts.End(kept);
            }
        }
    }

    // SPEC 8.4, 8.3.2: a Type that a Contract's declaration writes (a clause's, the reference of a clause's Contract or of an ancestor) for
    // the conforming Type `self`. With a bound `reference` (the premise supply's, a conformance's), the Self the declaration writes is
    // `self` and its parameters are the reference's arguments in one pass, so neither maps a part of the other: a Self that an argument
    // carries from the premise's context stays the context's (DECISIONS R4-M166; PLAN G402), and a parameter that `self` names stays the
    // conforming declaration's. Its image is at `self` already: whoever reads it later only forms it, with no Self. The declaration's own
    // reference (`MT<A>` written in MT) is bound like any other (PLAN G837).
    private BoundType InstantiatedType(BoundType type, BindingScope scope, BoundType? self, bool normalize, BindingSymbol? reference)
        => this.ContractTypeAnswer(reference is null ? type : this.SubstituteContractReference(type, reference, out _, self), scope, reference is null ? self : null, normalize).Image;

    // InstantiatedType for a Contract reference (a clause's Contract, an ancestor), itself where unchanged; a Contract without a Type is its
    // own image.
    private BindingSymbol InstantiatedContract(BindingSymbol contract, BindingScope scope, BoundType? self, bool normalize, BindingSymbol? reference)
    {
        if (contract.Type is not { } type)
        {
            return contract;
        }

        // An interned reference is read in every scope: it holds no rested projection (O-690 (a)).
        var image = this.types.Unrested(this.InstantiatedType(type, scope, self, normalize, reference));
        return ReferenceEquals(image, type) ? contract : this.BoundContractReference(image);
    }

    // SPEC 8.4.3, 8.6.3 (PLAN G2607): `declared`, a Type of a requirement's declaration, as `conformance` reads it in `scope` (its own, or a
    // witness's premises), Self the conforming Type `self`: the one reading of a requirement's part, of its identification, its comparison,
    // a Property's bridge and an inferred associated Type's demand. The Contract's parameters, its enclosing Containers' included, are the
    // arguments of the bound reference (ReferenceOf, at which the conformance's conditions are published too), applied once and here
    // alone (RequirementAt; a clause of the Contract: ContractConstraint at the same reference, ReferenceAt). An implementation's part, a
    // binding and `self` are in the conforming declaration's terms, which can name the same parameters (`Self is G<B>.K` in
    // `struct G<T>`): they take no reference (ContractType). As written where the image is refused (IMPL A.4's height, recorded).
    private BoundType RequirementPart(BoundType declared, BoundConformancePath conformance, BindingScope scope, BoundType self)
        => this.DeclaredImage(declared, RequirementAt(this.ReferenceOf(conformance), self), scope) ?? declared;

    // The bound reference of `conformance` at its conforming Type (ReferenceOf), as the symbol that a clause of its Contract is read at.
    private BindingSymbol ReferenceAt(BoundConformancePath conformance)
        => this.BoundContractReference(this.ReferenceOf(conformance));

    // SPEC 8.4.3, 8.6.1: a declared conformance identity's bound reference `formal` (in its Contract's and declaration's terms) as
    // `receiver`, a Type of the declaring Type, sees it: the Self the declaration writes is the receiver and its parameters are the
    // receiver's arguments in one pass, so a Self they carry from the receiver's context stays the context's (DECISIONS R4-M166).
    // Precondition: `receiver` is a Type of the identity's declaring Type, as every reader's `ConformancesOf(receiver.Symbol)` gives (an
    // inherited identity is read with the heir as Self, DECISIONS R4-M253's limit). A `formal` without a Contract Self is StoredType's
    // image unchanged; so is every identity of an Array, Slice or Dictionary receiver (ResolveConformance), since no library Contract
    // refines a Self-carrying parent and no declaration adds a conformance to a library Type (SPEC 8.6.1).
    private BoundType? ConformanceInstance(BoundType formal, BoundType receiver)
        => receiver.Symbol is null ? null : this.StoredType(formal, receiver, receiver);

    // SPEC 8.4.3 ("with `Self` the final conforming Type"), 8.6.1 (PLAN G2646): the reference that a question about `self` asks with, from
    // a reference `written` in a declaration, at `occurrence` of that declaration, in one pass: a conformance's or a key of its table, at
    // the conforming Type (which is `self` too), or a refinement's key, at the bound reference of the Contract that states it. Every
    // reference taken out of a table and then asked, or put in a projection of `self`, is made here: as written it names the Self of the
    // Contract that wrote it (`UniqIndexable<Self>` of `contract Keyed: UniqIndexable<Self>`), which no question outside that Contract
    // means. At a Contract's own Self every Contract's Self is the conforming Type (ContractTypeCore), so the keys stand. Null where the
    // substitution is refused (a height). A table's own keys stay as written (SubstituteRequirementContract, DECISIONS R4-M253).
    private BindingSymbol? ReferenceAt(BindingSymbol written, BoundType occurrence, BoundType self)
        => !HasArguments(written) ? written
            : this.StoredType(written.Type!, occurrence, IsContractSelf(self) ? null : self) is { } reference ? this.BoundContractReference(reference) : null;

    // The start and the end of a formation whose answer may outlive its query (an image, a proof, an inferred binding's evidence): guardReach of its own, and whether no cycle of the guard runs
    // through it, so that each later reader would form the same. Returned and handed back: what the formation around it has hit.
    private int BeginReach()
    {
        var outer = this.guardReach;
        this.guardReach = int.MaxValue;
        return outer;
    }

    private bool EndReach(int outer)
    {
        var reach = this.guardReach;
        this.guardReach = Math.Min(outer, reach);
        return reach > this.normalizingAssociated.Count;
    }

    // A component of a query: one with components is recorded, a leaf being cheaper to rewrite again than to record and a query's root met
    // once (DECISIONS BU-55).
    private (BoundType Image, Completion Completion) ContractPart(BoundType type, in ContractQuery q)
    {
        if (!type.HasAbstractPart && !type.CarriesOrigin)
        {
            return (type, Completion.Complete);
        }

        if (type.Components.Count == 0)
        {
            return this.ContractTypeCore(type, in q);
        }

        var key = (type, q.Scope, q.Self, q.Normalize);
        if (!this.contractParts.TryGet(key, q.Parts, q.Kept, out var answer, out var stamp))
        {
            var (unkeyed, reach) = (this.unkeyedReads, this.BeginReach());
            answer = this.ContractTypeCore(type, in q);
            var kept = this.EndReach(reach) && (this.evidenceQuery == 0 || unkeyed == this.unkeyedReads); // it read nothing that can differ between the queries that read the base
            this.contractParts.Set(key, kept && q.Kept != 0 ? q.Kept : q.Parts, answer);
        }
        else if (q.Kept != 0 && stamp == q.Parts)
        {
            this.guardReach = Math.Min(this.guardReach, this.normalizingAssociated.Count); // An entry kept for its query alone: what is formed over it there is kept for it too.
        }
        else if (stamp == this.evidenceQuery)
        {
            this.evidenceReads++; // An entry the evidence kept for itself: the same throughout it.
        }

        return answer;
    }

    // The image of one part of a query. W4: the meet of the parts', the held Type's, the length's and the projection's specification
    // (W5); a Contract Self, a kind not normalized and the guard's hit (normalizingAssociated, empty when a reading's formation starts)
    // add nothing. No identity step (R7-C2c2 c2-4b, design R4.12): a projection or parameter that (E) and the specification leave
    // unresolved is returned as written, never in a class's form, since the image is stored and read in other views; a judgment that needs
    // it identified forms it at its own intake (ClassForm's readers).
    private (BoundType Image, Completion Completion) ContractTypeCore(BoundType type, in ContractQuery q)
    {
        this.ContractPartWork++;
        if (type.Kind == BoundTypeKind.RestedProjection)
        {
            type = type.Components[0]; // a rested form is the projection it stands for: formed in this query's scope, never nested (O-690 (a))
        }

        var completion = Completion.Complete;
        // SPEC 8.4: Self of any Contract, including an ancestor whose requirement is read here, is the conforming Type. A
        // reference to a Contract, such as a projection's declaring Contract, only has its Type arguments substituted.
        if (IsContractSelf(type))
        {
            return (q.Self ?? this.EnclosingContractSelf(q.Scope) ?? type, completion);
        }

        var count = type.Components.Count;
        var components = count == 0 ? null : this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                var part = this.ContractPart(type.Components[i], in q);
                components![i] = i == 0 && q.Normalize && type.Kind == BoundTypeKind.AssociatedProjection ? this.OwnerTarget(part.Image, q.Scope) : part.Image; // SPEC 8.2.3: its subject, as the proof reads it.
                completion = Meet(completion, part.Completion);
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            var result = changed ? this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
            if (this.types.HeldInstance(type) is { } held)
            {
                // DECISIONS BU-60: the Type instance a closure's context holds is normalized with the Closure Type.
                (var image, var heldPart) = this.ContractPart(held, in q);
                completion = Meet(completion, heldPart);
                result = this.WithContext(result, this.types.MapHeld(type, image));
            }

            // SPEC 8.1.2: what the made selector stands for may be another Type by a premise of this scope.
            if (type.Stands is { } selected)
            {
                (var stands, var read) = this.ContractPart(selected, in q);
                completion = Meet(completion, read);
                result = this.FormedOver(result, selected, stands);
            }

            (result, var length) = this.ContractLength(result, in q);
            completion = Meet(completion, length);
            if (this.WithHead(result, q.Scope) is var target && !ReferenceEquals(target, result))
            {
                return (target, completion);
            }

            if (!q.Normalize || result.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication))
            {
                return (result, completion);
            }

            if (!this.normalizingAssociated.TryAdd((result, q.Scope), this.normalizingAssociated.Count))
            {
                this.guardReach = Math.Min(this.guardReach, this.normalizingAssociated[(result, q.Scope)]); // The guard's hit: the image reads the stack, which no key carries.
                return (result, completion);
            }

            Koto? rest = null; // the image rests (its rested form): the Member arm's closed read's rest (its Error or refusal), or a Failed outcome's
            try
            {
                // R7-C2c2 c2-4 (design (E), S3): a projection whose subject has a constructed Member is specified on it, through the one
                // selection the identity table's grounds read (SelectedBindings; SPEC 8.2.3 Projections). The table's Completion is met (W4): a
                // non-Final or re-entered table leaves the projection's form Provisional, specified or not. No answer names the binding
                // it resolved through (PLAN G1054). The Member is formed first, as the subject was (its components' images), so the
                // instance grows only through the binding's substitution (StoredType's, IMPL A.4's checked growth site, refused at its
                // frame), as a specification's does.
                if (result.Kind == BoundTypeKind.AssociatedProjection)
                {
                    var member = this.MemberOf(result.Components[0], q.Scope, out var table, out var classes);
                    completion = Meet(completion, table);
                    if (!ReferenceEquals(member, result.Components[0]) && this.ContractTypeAnswer(member, in q) is var formed)
                    {
                        // The gate reads the table MemberOf read (non-null: the Member differs). Two instances are two selected paths
                        // proven to agree, one Type wherever both heads hold: the first, by declaration order (O-639 (e) A1c).
                        var start = this.bindingScratch.Count;
                        var selection = this.OuterSelection(formed.Image, result, classes!, -1);
                        var refused = selection.Limited ? this.RefuseProof(q.Scope, BindingRequirement.AnalysisLimit) : null; // a closed table's own-selection read past the limit (SPEC 8.3.3 Limits)
                        rest = selection.Error ?? refused;
                        if (this.FirstInstanceRow(start) is var k && k >= 0)
                        {
                            var grounded = this.bindingScratch[k].Instance!;
                            this.bindingScratch.RemoveRange(start, this.bindingScratch.Count - start);
                            var instance = this.ContractTypeAnswer(grounded, in q);
                            return (instance.Image, Meet(Meet(completion, formed.Completion), selection.Pending ? Completion.Provisional : instance.Completion));
                        }

                        this.bindingScratch.RemoveRange(start, this.bindingScratch.Count - start);
                    }
                }

                if (result.Kind == BoundTypeKind.AssociatedProjection)
                {
                    var outcome = this.ProjectionSpecification(result, q.Scope, QuerySite.Nested);
                    completion = Meet(completion, outcome.Completion);
                    if (outcome.Type is { } specified)
                    {
                        // A container substitution can expose another associated projection (Wrapper<S>.Element -> S.Element). Normalize
                        // that identity too; the active query above still guards recursive specifications.
                        if (outcome.Subject is not { } subject)
                        {
                            return (specified, completion);
                        }

                        if (this.StoredType(specified, subject) is not { } stored)
                        {
                            return (result, Completion.Provisional);
                        }

                        var instance = this.ContractTypeAnswer(stored, in q);
                        return (instance.Image, Meet(completion, instance.Completion));
                    }

                    rest ??= outcome.Rest; // a Failed outcome is Error resting on its record (O-639 (e) A4-2, DECISIONS R7-M233, R7-M275)
                }

                // SPEC 8.2.3, 8.3.3 Limits, 23.1.2 (the owner's O-690 (a) and O-691 (a), DECISIONS R7-M271, R7-M275): the one rest
                // point, which decides once by the record's category. A projection left unresolved on a reached limit's record
                // (LimitRecord) is its rested form, which carries that record to every reader of the image; on a Language record it
                // stays the projection, with the record kept for the query's scope (contractRests).
                if (rest is not null && this.LimitRecord(rest))
                {
                    return (this.types.Rested(result, rest), completion);
                }

                if (rest is not null)
                {
                    this.scopeAnswers++;
                    this.contractRests.TryAdd((result, q.Scope), this.ConstraintScope(rest).FailedCause(rest));
                }

                return (result, completion);
            }
            finally
            {
                this.normalizingAssociated.Remove((result, q.Scope));
            }
        }
        finally
        {
            if (components is not null)
            {
                this.typeScratch.Return(components, clearArray: true);
            }
        }
    }

    // R8-W2: a fixed array whose length is a term over abstract value Types, with the term's value Types normalized as
    // this rewrite normalizes the Type, a Contract's Self and a completed projection included, which a substitution leaves
    // (Binding.SubstituteLength), and the term folded again (TyCtxt.Refold); any other Type itself. A term is only a fixed
    // array's length, a substitution's length entry (Binding.InstanceLength) or a MIR Length constant's value (R8-W2 c2a: the operand of a
    // length read as an isize value, SPEC 4.4.1), never an Item's length argument (R8-W2 a2). Answered as ContractPart is.
    private (BoundType Image, Completion Completion) ContractLength(BoundType type, in ContractQuery q)
    {
        if (type is not { Kind: BoundTypeKind.FixedArray, LengthExpression: { Values: { HasAbstractPart: true } values } term })
        {
            return (type, Completion.Complete);
        }

        var (image, completion) = this.ContractPart(values, in q);
        var length = this.types.Refold(term, image);
        return (this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [type.Components[0]], length.IsConstant ? length.Value : 0, lengthExpression: length.IsConstant ? null : length), completion);
    }

    // A query of ContractType (DECISIONS BU-64): the fixed inputs it carries (the scope, Self and normalize flag;
    // normalizingAssociated's set is fixed through it as contractParts' comment states), its contractParts frame (Parts) and the base
    // (Kept, 0: none; the evidence's, which is one throughout a call, since each bracket inside it restores evidenceQuery). Created only
    // by ContractTypeAnswer's entries: the outer one gives the inputs, the inner one begins Parts for each query, its own or a nested one
    // under the guard push; the walk below passes it unchanged by `in`, the held Type and a length's values included (continue).
    private readonly record struct ContractQuery(BindingScope Scope, BoundType? Self, bool Normalize, uint Parts, uint Kept);
}
