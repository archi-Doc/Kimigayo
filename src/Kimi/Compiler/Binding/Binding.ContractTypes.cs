// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns a Type's Contract environment rewrite (ContractType): a Contract's Self replaced by the conforming Type, a bound Contract
// reference's arguments substituted, and completed associated identities normalized in a scope, without member selection, each distinct
// part once per call (contractParts); a declaration's Contract reference instantiated for a conforming Type (InstantiatedContract), and a
// declared conformance identity's reference read at a receiver by the same order (ConformanceInstance).
// The bound reference (activeRequirementContract) has two setters: PropertyCalls' accessor window (an accessor has no own Type slot,
// PLAN G457 (R1)(a)) and CheckSignatureTypeConstraints' bracket around a requirement candidate's signature (R7-C2 (b), PLAN G375); a
// call's boundary (BindCall, SelectionQuery) clears and restores it; a call's requirement reference is otherwise its DeclaringType,
// substituted through its call slots (SPEC 8.6.4, 9.7.1).
// Reads the conformance tables and the scope's facts; publishes each answer's hops (ResolutionHops): the conformance paths a projection's
// specification resolved it through, outermost first, each with the step it resolved, written by the run that made the image and carried
// by the memo and the associated collection's batch, so a hit never resolves again (DECISIONS BU-76); and whether the image rests on a
// Deferred route at any part (ProjectionOutcome.Deferred, met as Completion is, since a route's condition reads every argument), carried
// as hops are.
public sealed partial class Binding
{
    // The images of ContractType's queries (DECISIONS BU-64): one outermost call is a query, its scope, Self, normalize flag,
    // activeRequirementContract and normalizingAssociated's set fixed, so each distinct part is rewritten once per query; the held Type
    // and a length's values continue the query (ContractPart). The set changes only by a push after a part's components are rewritten,
    // popped before that part returns, and what runs under the push enters ContractType afresh: a nested query (the inner entry), which
    // can only evict this query's entries, recomputed then (TypeMemo's contract), and continues its Environment and Requirement
    // substitution frames (ContractQuery), begun below it and ended after it (LIFO). Keyed as the
    // associated collection's batch, without the guard set (R7-C2e2 e2-5b), so a requirement's evidence (BeginEvidence) keeps an entry
    // for its evidence query (evidenceQuery) where its formation made no unkeyed read (unkeyedReads), and any other for its call's query.
    // A hit on an entry an evidence kept for its call counts as an unkeyed read, as its formation did, so an image formed over it is kept
    // for its call too (CC-53 B1); the batch's entries likewise (BatchedContractType). A hit on one it kept for itself is that evidence's
    // read (evidenceReads). It keeps the fallback form (EvictingTypeMemo, G309-R): under frames the call's entry and its evidence's could
    // both hold one key, where one table keeps the last Set; G309-R's C2c moves it to frames, one entry per key and frame with the
    // evidence's frame read first.
    private readonly EvictingTypeMemo<(BoundType Part, BindingScope Scope, BoundType? Self, bool Normalize, BindingSymbol? Contract), (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred)> contractParts = new();

    // SPEC 8.6.3 (R7-C2e2 e2-5b, design R3.1.1): the query of contractParts the innermost requirement's evidence began (BeginEvidence),
    // spanning every ContractType call until EndEvidence; 0 where none is open, a formation read (BeginFormation) included. Written only
    // by ConditionalConformances' brackets.
    private uint evidenceQuery;

    // The reads a formation made that the evidence query's key does not carry (design R3.1.1, R3.1.4): a guard hit (ContractTypeCore's
    // normalizingAssociated arm), every hit on an open obligation, held or not (OpenObligation, ReadOpen: HeldPending tests the
    // innermost evidence, which can begin inside the formation; CC-77 P1), the body's binding (ReadBodyBinding) and a projection not yet
    // inferred (ProjectionSpecification). An entry whose formation raised none is the same under every guard set and in every call of
    // its evidence; any other keeps its call's query. Only ever raised: a store compares it before and after a formation.
    private int unkeyedReads;

    // The reads a formation made that are the same throughout the evidence in progress but can differ in another (R7-C2e2 e2-5b 3b3a-2,
    // CC-77 P1): an obligation it opened (OpenObligation's open arm) and an entry that evidence kept (a contractParts entry stamped with
    // evidenceQuery, an inferred binding's value kept for it: AssociatedBinding.Evidence). No site raises it and unkeyedReads both. Only
    // ever raised: ResolveAssociated's inferred arm compares it before and after InferredEvidence.
    private int evidenceReads;

    // The scaling rows' measure: the parts ContractType rewrote past its memo in this compilation (ContractTypeCore's runs).
    internal int ContractPartWork { get; private set; }

    // The compilation's level of the hop chains through a frozen library path (Hop; PLAN G949 Stage 2 U3, Revision 3): the chains first
    // formed after the seal, kept for the compilation's life as an interner's compilation level, so a warm pass allocates none.
    private readonly Dictionary<(BoundConformancePath Path, BoundType Step, ResolutionHops? Inner), ResolutionHops> frozenPathHops = new();

    /// <summary>Substitutes Contract Self and normalizes completed associated identities without performing member selection.</summary>
    /// <remarks>A Type with neither an abstract part nor an Origin is its own image: the environment substitutes slots and Origins, a
    /// Contract's Self is a Parameter and normalization rewrites only abstract kinds, so a shared closed part is never walked
    /// (DECISIONS BU-19). Any other part is rewritten once per call (contractParts, DECISIONS BU-64).</remarks>
    private BoundType ContractType(BoundType type, BindingScope scope, BoundType? self = null, bool normalize = true)
        => this.ContractTypeAnswer(type, scope, self, normalize).Image;

    // ContractType's answer with the hops it resolved through (the component summaries' walk), its Completion (W4, ContractSolver's) and
    // whether it rests on a Deferred route: Complete and not Deferred for its own image, else ContractTypeCore's; the associated
    // collection's batch is Provisional whatever it stored. The outer entry: a query of its own over the given inputs. A Type that is
    // not its own image (the inner entry's test) has its scope's Contract environment found once (ContractEnvironment) and begins a
    // substitution frame for it where one is found (Environment) and for the bound requirement where one is set (Requirement), each
    // continued by every query of its tower and ended, the requirement's first, after the tower returns.
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) ContractTypeAnswer(BoundType type, BindingScope scope, BoundType? self = null, bool normalize = true)
    {
        var formed = type.HasAbstractPart || type.CarriesOrigin;
        var contract = formed ? this.ContractEnvironment(scope) : null;
        var environment = contract is null ? 0 : this.substitutedParts.Begin(this.storageVersion);
        var requirement = formed && this.activeRequirementContract is not null ? this.substitutedParts.Begin(this.storageVersion) : 0;
        try
        {
            return this.ContractTypeAnswer(type, new ContractQuery(scope, self, normalize, 0, contract, environment, requirement));
        }
        finally
        {
            if (requirement != 0)
            {
                this.substitutedParts.End(requirement);
            }

            if (environment != 0)
            {
                this.substitutedParts.End(environment);
            }
        }
    }

    // The inner entry: a nested query with `running`'s fixed inputs, its own contractParts frame begun here and ended in its finally
    // (the calls under ContractTypeCore's guard push, whose scope, Self and normalize are their query's), continuing `running`'s
    // substitution frames: their values are the tower's, since its scope and activeRequirementContract are.
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) ContractTypeAnswer(BoundType type, in ContractQuery running)
    {
        if (!type.HasAbstractPart && !type.CarriesOrigin)
        {
            return (type, null, Completion.Complete, false);
        }

        var query = this.contractParts.Begin(this.storageVersion);
        try
        {
            var q = running with { Parts = query };
            return this.Batched ? this.BatchedContractType(type, in q) : this.ContractTypeCore(type, in q);
        }
        finally
        {
            this.contractParts.End(query);
        }
    }

    // SPEC 8.4, 8.3.2: a Contract reference written in a Contract's declaration (a clause's Contract, an ancestor) for the conforming Type
    // `self`, itself where unchanged. With a bound `reference` (the premise supply's), the Self the declaration writes is `self` first and
    // the reference's arguments come after, so a Self they carry from the premise's context stays the context's (DECISIONS R4-M166). The
    // declaration's own reference (`MT<A>` written in MT: the declaration symbol) is its SelfType (ContractReferenceType), which the
    // reference binds like any other (PLAN G837). W4: `completion` meets the reference's substitution's and the image's
    // (ContractTypeAnswer); a Contract without a Type is its own image and meets nothing.
    private BindingSymbol InstantiatedContract(BindingSymbol contract, BindingScope scope, BoundType? self, bool normalize, BindingSymbol? reference, ref Completion completion)
    {
        if (contract.Type is null)
        {
            return contract;
        }

        var type = this.ContractReferenceType(contract);
        var substituted = completion;
        var written = reference is null ? type : this.SubstituteContractReference(self is null ? type : this.WithConformingSelf(type, self), reference, out substituted);
        var (image, _, formed, _) = this.ContractTypeAnswer(written, scope, reference is null ? self : null, normalize);
        completion = Meet(completion, Meet(substituted, formed));
        return ReferenceEquals(image, type) ? contract : this.BoundContractReference(image);
    }

    // SPEC 8.4.3, 8.6.1: a declared conformance identity's bound reference `formal` (in its Contract's and declaration's terms) as
    // `receiver`, a Type of the declaring Type, sees it: the Self the declaration writes is the declaring Type first, then the receiver's
    // arguments, so a Self they carry from the receiver's context stays the context's (DECISIONS R4-M166, InstantiatedContract's order).
    // Precondition: `receiver` is a Type of the identity's declaring Type, as every reader's `ConformancesOf(receiver.Symbol)` gives (an
    // inherited identity is read with the heir as Self, DECISIONS R4-M253's limit). A `formal` without a Contract Self is StoredType's
    // image unchanged; so is every identity of an Array, Slice or Dictionary receiver (ResolveConformance), since no library Contract
    // refines a Self-carrying parent and no declaration adds a conformance to a library Type (SPEC 8.6.1).
    private BoundType? ConformanceInstance(BoundType formal, BoundType receiver)
        => receiver.Symbol is { } owner ? this.StoredType(this.WithConformingSelf(formal, this.SelfType(owner)), receiver) : null;

    // `type` with each Contract's Self in it as `self` and nothing else rewritten: a declaration's Types name only its own Self and its
    // ancestors', each the conforming Type (SPEC 8.4).
    private BoundType WithConformingSelf(BoundType type, BoundType self)
    {
        if (IsContractSelf(type))
        {
            return self;
        }

        var count = type.Components.Count;
        if (count == 0 || !type.HasAbstractPart)
        {
            return type;
        }

        var components = this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                components[i] = this.WithConformingSelf(type.Components[i], self);
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            return changed ? this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A component of a query: the associated collection's batch answers it where one is open (unchanged); otherwise a component with
    // components is recorded, a leaf being cheaper to rewrite again than to record and a query's root met once (DECISIONS BU-55).
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) ContractPart(BoundType type, in ContractQuery q)
    {
        if (!type.HasAbstractPart && !type.CarriesOrigin)
        {
            return (type, null, Completion.Complete, false);
        }

        if (this.Batched)
        {
            return this.BatchedContractType(type, in q);
        }

        if (type.Components.Count == 0)
        {
            return this.ContractTypeCore(type, in q);
        }

        var key = (type, q.Scope, q.Self, q.Normalize, this.activeRequirementContract);
        if (!this.contractParts.TryGet(key, q.Parts, this.evidenceQuery, out var answer, out var stamp))
        {
            var reads = this.unkeyedReads;
            answer = this.ContractTypeCore(type, in q);
            this.contractParts.Set(key, this.evidenceQuery != 0 && reads == this.unkeyedReads ? this.evidenceQuery : q.Parts, answer);
        }
        else if (this.evidenceQuery != 0 && stamp == q.Parts)
        {
            this.unkeyedReads++; // An entry the evidence kept for its call: its formation's unkeyed read.
        }
        else if (stamp == this.evidenceQuery)
        {
            this.evidenceReads++; // An entry the evidence kept for itself: the same throughout it.
        }

        return answer;
    }

    // Whether the associated collection's batch answers: one is open, and no requirement's evidence holds obligations pending, an input
    // its key does not carry (FormationRead; R7-C2e2 e2-3b Revision 4).
    private bool Batched => this.collectingAssociated is not null && this.FormationRead;

    // The associated collection's answer, by every input including the active requirement (Binding.AssociatedInference's batch);
    // Provisional (W4) whatever the batch stored, as the batch is open. An entry whose formation made an unkeyed read (unkeyedReads)
    // keeps its call's query and answers that call only (design R3.1.1), a hit on it counting as that read (CC-53 B1); any other (Query 0)
    // answers the batch.
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) BatchedContractType(BoundType type, in ContractQuery q)
    {
        var batch = this.collectingAssociated!;
        var key = (type, q.Scope, q.Self, q.Normalize, this.activeRequirementContract);
        if (!batch.Normalized.TryGetValue(key, out var known) || (known.Query != 0 && known.Query != q.Parts))
        {
            var reads = this.unkeyedReads;
            var result = this.ContractTypeCore(type, in q);
            batch.Normalized[key] = known = (result.Image, result.Hops, result.Deferred, reads == this.unkeyedReads ? 0 : q.Parts);
        }
        else if (known.Query != 0)
        {
            this.unkeyedReads++; // An entry kept for its call: its formation's unkeyed read.
        }

        return (known.Image, known.Hops, Completion.Provisional, known.Deferred);
    }

    // The image and its hops: a projection resolved by a specification adds its path and itself, its components normalized, to its
    // subject's (component 0's) hops. W4: the meet of the environment's and the requirement's substitutions, the parts', the held
    // Type's, the length's and the projection's specification (W5); a Contract Self, a kind not normalized and the guard's hit
    // (normalizingAssociated, empty when a reading's formation starts) add nothing. Deferred is met over the same answers. No identity step (R7-C2c2 c2-4b, design R4.12): a
    // projection or parameter that (E) and the specification leave unresolved is returned as written, never in a class's form, since
    // the image is stored and read in other views; a judgment that needs it identified forms it at its own intake (ClassForm's readers).
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) ContractTypeCore(BoundType type, in ContractQuery q)
    {
        this.ContractPartWork++;
        var completion = Completion.Complete;
        if (q.EnvironmentContract is { } environment)
        {
            type = this.SubstituteContractReference(type, environment, q.Environment, out completion); // The scope's Contract environment.
        }

        if (this.activeRequirementContract is { } bound)
        {
            type = this.SubstituteContractReference(type, bound, q.Requirement, out var substituted); // SPEC 8.4.1, 8.6.4: the requirement of a bound reference.
            completion = Meet(completion, substituted);
        }

        // SPEC 8.4: Self of any Contract, including an ancestor whose requirement is read here, is the conforming Type. A
        // reference to a Contract, such as a projection's declaring Contract, only has its Type arguments substituted.
        if (IsContractSelf(type))
        {
            return (q.Self ?? this.EnclosingContractSelf(q.Scope) ?? type, null, completion, false);
        }

        var count = type.Components.Count;
        var components = count == 0 ? null : this.RentTypes(count);
        try
        {
            var changed = false;
            var deferred = false;
            ResolutionHops? inner = null;
            for (var i = 0; i < count; i++)
            {
                var part = this.ContractPart(type.Components[i], in q);
                components![i] = part.Image;
                inner = i == 0 ? part.Hops : inner;
                completion = Meet(completion, part.Completion);
                deferred |= part.Deferred;
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            var result = changed ? this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
            if (this.types.HeldInstance(type) is { } held)
            {
                // DECISIONS BU-60: the Type instance a closure's context holds is normalized with the Closure Type.
                (var image, _, var heldPart, var heldDeferred) = this.ContractPart(held, in q);
                completion = Meet(completion, heldPart);
                deferred |= heldDeferred;
                result = this.WithContext(result, this.types.MapHeld(type, image));
            }

            (result, _, var length, var lengthDeferred) = this.ContractLength(result, in q);
            completion = Meet(completion, length);
            deferred |= lengthDeferred;
            if (!q.Normalize || result.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication))
            {
                return (result, null, completion, deferred);
            }

            if (!this.normalizingAssociated.Add((result, q.Scope)))
            {
                this.unkeyedReads++; // The guard's hit: the image reads the set, which no key carries.
                return (result, null, completion, deferred);
            }

            try
            {
                // R7-C2c2 c2-4 (design (E), S3): a projection whose subject has a constructed Member is specified on it, through the one
                // unconditional lookup the identity table's grounds read (SPEC 8.2.3 Projections). The table's Completion is met (W4): a
                // non-Final or re-entered table leaves the projection's form Provisional, specified or not. Hops: the binding's resolution
                // gives none, so a use keeps the subject's (a named limit for hover and diagnostics' "identical Type it used"). The
                // Member is formed first, as the subject was (its components' images), so the instance grows only through the binding's
                // substitution (StoredType's, IMPL A.4's checked growth site, refused at its frame), as a specification's does.
                if (result.Kind == BoundTypeKind.AssociatedProjection)
                {
                    var member = this.MemberOf(result.Components[0], q.Scope, out var table);
                    completion = Meet(completion, table);
                    if (!ReferenceEquals(member, result.Components[0]) && this.ContractTypeAnswer(member, in q) is var formed &&
                        this.UnconditionalBinding(formed.Image, result, QuerySite.Nested, out var unfinished) is { } grounded)
                    {
                        var instance = this.ContractTypeAnswer(grounded, in q);
                        return (instance.Image, inner, Meet(Meet(completion, formed.Completion), unfinished ? Completion.Provisional : instance.Completion), deferred || formed.Deferred || instance.Deferred);
                    }
                }

                if (result.Kind == BoundTypeKind.AssociatedProjection)
                {
                    var outcome = this.ProjectionSpecification(result, q.Scope, QuerySite.Nested);
                    completion = Meet(completion, outcome.Completion);
                    deferred |= outcome.Deferred;
                    if (outcome.Type is { } specified)
                    {
                        var hops = outcome.Path is { } path ? this.Hop(path, result, inner) : inner;

                        // A container substitution can expose another associated projection (Wrapper<S>.Element -> S.Element). Normalize
                        // that identity too; the active query above still guards recursive specifications.
                        if (outcome.Subject is not { } subject)
                        {
                            return (specified, hops, completion, deferred);
                        }

                        if (this.StoredType(specified, subject) is not { } stored)
                        {
                            return (result, hops, Completion.Provisional, deferred);
                        }

                        var instance = this.ContractTypeAnswer(stored, in q);
                        return (instance.Image, hops, Meet(completion, instance.Completion), deferred || instance.Deferred);
                    }
                }

                return (result, null, completion, deferred);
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
    // length read as an isize value, SPEC 4.4.1), never an Item's length argument (R8-W2 a2). Answered as ContractPart is, without hops.
    private (BoundType Image, ResolutionHops? Hops, Completion Completion, bool Deferred) ContractLength(BoundType type, in ContractQuery q)
    {
        if (type is not { Kind: BoundTypeKind.FixedArray, LengthExpression: { Values: { HasAbstractPart: true } values } term })
        {
            return (type, null, Completion.Complete, false);
        }

        var (image, _, completion, deferred) = this.ContractPart(values, in q);
        var length = this.types.Refold(term, image);
        return (this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [type.Components[0]], length.IsConstant ? length.Value : 0, lengthExpression: length.IsConstant ? null : length), null, completion, deferred);
    }

    // The interned chain of a hop resolving step through path before inner: one per path, step and inner chain, kept with the path it
    // names (BoundConformancePath.HopChains), so a warm pass allocates none. Over U4's two levels (PLAN G949 Stage 2 U3, Revision 3): a
    // frozen path's chains are the library pass's, found first and never extended; a chain first formed after the seal is the
    // compilation's (frozenPathHops), as an interner's insert after the seal goes to the compilation's level, so no compilation writes a
    // frozen path.
    private ResolutionHops Hop(BoundConformancePath path, BoundType step, ResolutionHops? inner)
    {
        var chains = path.HopChains;
        for (var i = 0; chains is not null && i < chains.Count; i++)
        {
            if (ReferenceEquals(chains[i].Step, step) && ReferenceEquals(chains[i].Inner, inner))
            {
                return chains[i];
            }
        }

        if (path.Stamp == Frozen)
        {
            if (!this.frozenPathHops.TryGetValue((path, step, inner), out var own))
            {
                this.frozenPathHops.Add((path, step, inner), own = new(path, step, inner));
            }

            return own;
        }

        var hop = new ResolutionHops(path, step, inner);
        (path.HopChains ??= new()).Add(hop);
        return hop;
    }

    // The conformance paths one ContractType answer resolved through, outermost hop first, each with the projection step it resolved;
    // interned (Hop), so one chain is one object. As a cause its candidates are the hops' clauses (DECISIONS BU-76).
    internal sealed class ResolutionHops(BoundConformancePath path, BoundType step, ResolutionHops? inner) : ICheckCause
    {
        public Koto Use => this.Path.Use;

        public ICheckCause? Next => this.Inner;

        public ICheckCause? ReentrySite => null;

        internal BoundConformancePath Path { get; } = path;

        // The associated projection this hop resolved, its components normalized (the component summaries' re-entry test).
        internal BoundType Step { get; } = step;

        internal ResolutionHops? Inner { get; } = inner;

        public void Rest()
        {
        }
    }

    // A query of ContractType (DECISIONS BU-64): the fixed inputs it carries (the scope, Self and normalize flag; activeRequirementContract
    // and normalizingAssociated's set are fixed through it as contractParts' comment states), its contractParts frame (Parts), the
    // scope's Contract environment (EnvironmentContract, null for none) and the substitutedParts frames of its tower's two substitutions
    // (Environment, Requirement; 0 for none). Created only by ContractTypeAnswer's entries: the outer one gives the inputs and begins the
    // substitution frames, the inner one begins Parts for each query, its own or a nested one under the guard push, and continues the
    // substitution frames, which stay below every Parts frame of the tower (LIFO); the walk below passes it unchanged by `in`, the held
    // Type and a length's values included (continue).
    private readonly record struct ContractQuery(BindingScope Scope, BoundType? Self, bool Normalize, uint Parts, BindingSymbol? EnvironmentContract, uint Environment, uint Requirement);
}
