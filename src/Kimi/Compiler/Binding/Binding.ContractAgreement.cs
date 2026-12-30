// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// ContractAgreement (SPEC 8.9.1, 8.9.2; DECISIONS R7-M250; O-639 (e) U0): the agreement of a Type's conformances to one Contract
// declaration, and of a scope's premise specifications of one projection.
// - Responsibility: 8.9.2's agreement of two paths of one Type to one Contract declaration where they may meet: within one bound
//   reference, each pair of an identity's paths (VerifyConformanceAgreement), and across two bound references that may unify as written
//   (ValidateBoundConformanceAgreement, with their overlap, WrittenOverlap, the agreement entries' own, O-639 (e) A3), by one judgment of a
//   pair (PathsAgree): each associated Type in the pair's joint head scope by the identity classes (AssociatedTypesAgree, O-639 (e) A1a,
//   every pair, an inherited path's included since A2; the pair excluded only where that scope is contradictory, HeadsNeverMeet), and each
//   mapping in the pair's overlap scope (OverlapScope; none where the references are Apart in the Type head) where the paths' conditions,
//   each asked under the other's, do not exclude each other; 8.9.1's exclusion of two paths'
//   conditions (a refutation in an independently valid view, RefutedOverlapInputs over CollisionScope, or a concrete mismatch,
//   DisjointConformanceFacts); 8.9.2's agreement of a scope's premise specifications of one projection through two references that may
//   coincide (ValidateAssociatedOverlapAgreement).
// - Entries: VerifyAgreements, once per run of ValidateConformances (Binding.Contracts), after every path's verdict
//   (JudgeConformancePath) and InvalidateAssociatedEvidence; ValidateAssociatedOverlapAgreement, per scope, from
//   ValidateContractDeclarations in its owner's site frame; VerifyCollisions, once per pass at completion's end (Binding.Bind after
//   PrepareAssociatedInference, O-639 (e) A1b): 8.6.1's duplicates and 8.9.1's collisions of a Type's direct conformances on completed
//   headers (ReferencesRelate in the head scope of the Type's Constraints), then DropRefusedVerdicts.
// - Read outside: SameNormalizedRequirement, also RequirementMember's candidate dedup (Binding.ContractCalls);
//   ReportDisagreement, the diagnostics adapter's renderer of this component's records (Binding.Problems).
// - Inputs: ImplTable's InPass identities and ByType lists, PathsOf (a direct path's Repeated, the registrar's); each path's
//   verification and verdict (VerifyConformance, ContractMatching; IsVerified), scope, conditions and mappings (WitnessStorage,
//   AssociatedStorage, PropertyWitnessStorage); the judge (SameConformanceType, ProveConformanceConditions, ProveConstraint); a pair's
//   joint head scope (JointHeadScope, Binding.AssociatedTypes.Specification) and its readings (HeadIdentityProven, HeadIdentityReading,
//   HeadClasses: Binding.TypeIdentity); Closure(view)'s TypeIdentity and Semantics rows, read only (ContractSolver's Readers);
//   MayUnify's collision substitution (the relation's, ReferencesRelate in the head scope of the Type's Constraints, TypeHeadScope; a
//   scope's premises' ContractType forms, ValidateAssociatedOverlapAgreement; two identities' references as written, WrittenOverlap,
//   O-639 (e) A3); the run's BindingMode.
// - Outputs: an identity's Invalid and IsVerified; Overridden on a disagreeing pair's paths; IncompatibleContractImplementation_Kd at both
//   paths' declarations within a reference and at the left path's use across references (ReportDisagreement), InvalidAssociatedType and
//   the premises' failure for a scope's premises; the agreement's verdict required at the identity's first path's use
//   (RequireConstraintInFrame) unless every path is inherited and the verdict is not Error; a direct path's clause failed where its record
//   is (HirTables.WriteClauseFailed, G1141-B2 W2: both paths' within a reference, the left path's across references, the first path's
//   where its use's verdict fails); VerifyCollisions' DuplicateBinding_Kd at both clauses (FailDuplicate) or the declaration's limit
//   refusal (ReadIdentityLimit), the earlier identity's Invalid and the verdicts dropped on the groups' later members (DropRefusedVerdicts);
//   an associated Type's limit refusal as its own record at the declaration (KeyRefused, a requirement's own judge outside a proof), on
//   which a pair's use rests where no requirement of the pair differs (O-639 (e) OE-189).
//   The scopes of its questions (scopePool: LendScope, ReturnScopes) are its own: two identities' overlap for the pass (WrittenOverlap,
//   O-639 (e) A3), an overlap of two paths or premises and its collision view for the pair's questions alone.
// - Invariants: the order is every identity's agreement within its reference, in InPass registration order, then each Type's pairs of
//   identities to one Contract declaration, in ByType order (a check's proofs read an earlier check's Invalid through ResolveConformance);
//   a residual term never excludes; a path's specifications are compared, never an excuse for the overlap; every reference the relation
//   reads is ReferenceOf's (DECISIONS R4-M253).
// - Prohibitions: no path agreement before every path's verdict in ValidateConformances' run (ValidateAssociatedOverlapAgreement, a scope's
//   premises, runs earlier, from ValidateContractDeclarations); no record of its own outside the sites above; no second entry for paths.
// - Temporary (PLAN G3325 (b)): whether the order above still decides anything, now that a pair's agreement on an associated Type is held.
public sealed partial class Binding
{
    private readonly List<BindingScope> scopePool = new(); // LendScope's, the first lentScopes in use: none at each pass's start (ResetPass)
    private readonly List<(BoundConstraint A, BoundConstraint B)> associatedOverlapPairs = new();

    // ValidateBoundConformanceAgreement's copy of an identity pair's collision substitution (ReferencesRelate's), read by the pair's overlap
    // scopes after other unifications ran (O-639 (e) A1b); cleared per pair, capacity kept.
    private readonly Dictionary<CollisionTerm, CollisionTerm> relationSubstitution = new();

    // The pass's overlaps (O-639 (e) A3): one parentless scope per pair of identities whose references may meet as written (WrittenOverlap,
    // its memo by pair, null for a pair that never meets), lent for the pass; read by the pair's agreement entries (HeldEntry.Overlap) and
    // its verdict (ValidateBoundConformanceAgreement). Emptied by Discovery's DiscoverAgreements each pass, capacity kept.
    private readonly Dictionary<(BoundConformance, BoundConformance), BindingScope?> writtenOverlaps = new();

    private int lentScopes;

    // The answers that a store took under a scope that its readers then trust with no view serial: RequestCapability's works (to the next
    // publication) and ContractTypes' contractRests (to the next pass). A scope one of them names keeps its view so
    // long (ReturnScopes). Every other store keyed by a scope checks its view's serial, which a changed view moves.
    private int scopeAnswers;

    // SPEC 8.9.2 as revised (O-639 (e) A1a's screen, A1c; DECISIONS R7-M271): whether `a` and `b` store one object for `key` (equal stored
    // Types are interned, so one object agrees and reads nothing). Readers: discovery's agreement entries (none for such a pair) and
    // HeldAgreement's pair without one.
    private static bool OneObject(BoundConformancePath a, BoundConformancePath b, BoundRequirement key)
        => a.AssociatedStorage.TryGetValue(key, out var x) && b.AssociatedStorage.TryGetValue(key, out var y) && ReferenceEquals(x, y);

    // The relation as a held fact's proof (O-639 (e) A1b): One Proven, Apart Refuted, MayMeet Unknown. Readers: the reference entry's judge
    // (JudgeHeldFact) and a pair without an entry (HeldReference).
    private static ConstraintProof RelationProof(ReferenceRelation relation)
        => relation switch { ReferenceRelation.One => ConstraintProof.Proven, ReferenceRelation.Apart => ConstraintProof.Refuted, _ => ConstraintProof.Unknown };

    // SPEC 8.9.1 steps 1 and 3 (O-639 (e) A1b; DECISIONS R7-M271): whether the relation of two bound references `a` and `b` reads the Type
    // head: two references of one Contract declaration, not one object, one of them with an abstract part or no known head or constant
    // length of theirs apart (IdentityClasses.Distinct). Any other pair is One (one object) or Apart (other declarations and other heads
    // never collide) by its forms alone; two closed ones that an Origin or a quantification structure alone tells apart may collide (step 4;
    // PLAN G3338, G3345). Readers: ReferencesRelate, Discovery's reference entries (DiscoverReferences).
    private bool ReadsTypeHead(BoundType a, BoundType b)
        => !ReferenceEquals(a, b) && ReferenceEquals(a.Symbol, b.Symbol) && (a.HasAbstractPart || b.HasAbstractPart || !IdentityClasses.Distinct(this.types, a, b));

    // SPEC 8.9.2: the overlap of two paths of one Type over `a`'s conformance scope: `a`'s whole conditions and what holds where the pair's
    // references are one (FillOverlap over the relation's substitution; nothing within one reference). The pair's agreement is the Type's,
    // so a limit reached in it is the Type's one refusal, never the block's of `a`'s conditions.
    private BindingScope OverlapScope(BoundConformancePath a, BoundConformancePath b)
        => this.FillOverlap(this.LendScope(a.Declaration, a.Type.Declaration), a.Scope, a.Contract, b.Contract, this.relationSubstitution);

    // A scope of this component's questions, lent from one pool with an empty view of its own (BindingScope.Lend), so that no view is kept
    // per pair: to its pair's end (ReturnScopes), or for the pass (WrittenOverlap's, outside every pair).
    private BindingScope LendScope(Koto owner, Koto declaration)
    {
        if (this.lentScopes == this.scopePool.Count)
        {
            this.scopePool.Add(new(owner, declaration));
        }

        var scope = this.scopePool[this.lentScopes++];
        scope.Lend(owner, declaration);
        return scope;
    }

    // The end of the questions begun at (`lent`, `answers`), lentScopes and scopeAnswers then: the scopes lent since are free, unless a
    // store took an answer since that names a scope with no serial (scopeAnswers): then they stay lent until the next pass's reset.
    private void ReturnScopes(int lent, int answers)
        => this.lentScopes = answers == this.scopeAnswers ? lent : this.lentScopes;

    // SPEC 8.4.3, 8.6.1 (11) (O-639 (e) A1b; DECISIONS R4-M253, R7-M271): the reference a relation of `type`'s bound references reads for a
    // Contract symbol, the one form of every reference ReferencesRelate, TypeHeadScope and a held reference entry read: a bound reference at
    // the Type (ConformanceInstance: a refinement-implied identity's `Addable<Self>` of `contract MyNum: Addable<Self>` is V2's `Addable<V2>`;
    // a reference written in the Type's terms is itself). It is also the reference at which a conformance's requirement is read
    // (RequirementPart, ReferenceAt) and its conditions are published and assumed (PublishConformanceConditions, AddConformingPremises). Keys
    // stay in Contract terms. As written where the instance is refused (IMPL A.4's height, recorded).
    private BoundType ReferenceOf(BindingSymbol contract, BindingSymbol type)
        => this.ConformanceInstance(contract.Type!, this.SelfType(type)) ?? contract.Type!;

    // SPEC 8.8.2: the same as `scope` reads it, before it is taken apart or named there: a layer whose binder the premises there, a `when` block's or a
    // supplied one, admit owner alone is its target (WithoutOwnerLayer). The identity keeps the reference as the declaration's head reads it
    // (8.6.1: a condition makes no two references one).
    private BoundType ReferenceOf(BindingSymbol contract, BindingSymbol type, BindingScope scope)
        => this.ReferenceOf(contract, type) is var reference && reference.ContainsPairLayer ? this.ContractType(reference, scope, normalize: false) : reference;

    private BoundType ReferenceOf(BoundConformancePath path) => this.ReferenceOf(path.Contract, path.Type, path.Scope);

    // SPEC 8.4.3, 8.6.1, 13.5.5 (PLAN G4046, G4124): whether a Contract reference that `type`'s declaration writes, a conformance clause's or a Contract's parent, has other parents in
    // `scope` than those taken from it before the scope's premises stood: a layer in it is its target there alone, and a parent takes it apart (`contract Sub<w/Z>: Part<Z>`).
    // No one identity states both, so the clause (CheckDeclaredConformance) or the Contract (ValidateContractDeclarations) is a limit.
    private bool ReadsParentsOtherwise(BindingSymbol contract, BindingSymbol type, BindingScope scope)
    {
        var parents = contract.Contract!.Ancestors;
        var read = parents.Count != 0 && contract.Type is { ContainsPairLayer: true } ? this.BoundContractReference(this.ReferenceOf(contract, type, scope)) : contract;
        var same = read.Contract!.Ancestors.Count == parents.Count;
        for (var i = 0; same && !ReferenceEquals(read, contract) && i < parents.Count; i++)
        {
            same = this.IdentityProven(this.ReferenceOf(parents[i], type, scope), this.ReferenceOf(read.Contract.Ancestors[i], type, scope), scope, out _);
        }

        return !same;
    }

    // ContractAgreement's entry: every identity's agreement within its reference, then each Type's pairs across references (the contract's order).
    private void VerifyAgreements(BindingMode mode)
    {
        foreach (var identity in this.impls.InPass.Identities)
        {
            if (this.impls.PathsOf(identity).Count != 0)
            {
                this.failedCause = null;
                this.conformanceChecks++;
                var frame = this.BeginSite(this.impls.PathsOf(identity)[0].Use); // The agreement's judgment is at its first path's use.
                var agreement = this.VerifyConformanceAgreement(identity);
                this.conformanceChecks--;
                var explicitPath = false;
                foreach (var path in this.impls.PathsOf(identity))
                {
                    explicitPath |= path.InheritedFrom is null;
                }

                if (explicitPath || agreement == ConstraintProof.Error)
                {
                    // SPEC 8.9.2 (G1141-B2 W2): the agreement's failure is its first path's use's record, so that clause's own verdict.
                    if (this.RequireConformance(this.impls.PathsOf(identity)[0].Use, agreement, mode, frame) && this.impls.PathsOf(identity)[0] is { InheritedFrom: null } first)
                    {
                        HirTables.WriteClauseFailed(first.Declaration, true);
                    }
                }
                else
                {
                    this.EndSite(frame);
                }
            }
        }

        this.ValidateBoundConformanceAgreement();
    }

    // SPEC 8.6.1 (11), 8.9.1 (13a) as revised, 8.3.3 Limits (O-639 (e) A1b; DECISIONS R7-M271): two bound references of `type` to one
    // Contract declaration (an identity's reference or a clause's qualifier, read at the Type: ReferenceOf) in the head scope of its Constraints,
    // per pair (TypeHeadScope(type, a, b)), read in its one table (HeadClasses over both): One when Same there (ClassesProven: D's identity
    // atoms, D's Origin clauses through the Owner, the bindings SelectedBindings selects); Apart when known heads differ (IdentityRead
    // gives no reading) or, at a reading that is not Limited, 8.9.1's unifier over the table (MayUnify with its identity) finds none; else
    // MayMeet. `read`: the reading for the limit of a MayMeet answer, which each record writer passes to ReadIdentityLimit before its
    // record (TI's rule); null for One and Apart. `pending`: the table is not Final (a binding or a held qualification it read is not
    // published); the caller then asks the held state (HeldReference) or holds its clause (QualifiedSet, through Grouping), never takes the
    // answer as a default, and where no held state answers (VerifyCollisions and a held clause's judgment, both after completion) a pending
    // read is a broken contract. On MayMeet over a reading that is not Limited the collision substitution is the unifier's, and on One or a
    // Limited MayMeet it is empty (an Apart pair has no overlap): its one reader copies it at once (relationSubstitution).
    private ReferenceRelation ReferencesRelate(BindingSymbol type, BoundType a, BoundType b, out bool pending, out IdentityClasses? read)
    {
        (pending, read) = (false, null);
        this.collisionSubstitutions.Clear();
        if (!this.ReadsTypeHead(a, b))
        {
            return ReferenceEquals(a, b) ? ReferenceRelation.One : ReferenceRelation.Apart;
        }

        var head = this.TypeHeadScope(type, a, b);
        var classes = this.HeadClasses(head);
        pending = !classes.Final;
        if (this.ClassesProven(a, b, head, classes, out read))
        {
            this.collisionSubstitutions.Clear();
            return ReferenceRelation.One;
        }

        var apart = read is null || (!read.Limited && !this.MayUnify(a, b, identity: classes));
        this.collisionIdentity = null; // the walk's end (Unification's collisionIdentity)
        if (apart)
        {
            read = null;
            return ReferenceRelation.Apart;
        }

        if (read is { Limited: true })
        {
            this.collisionSubstitutions.Clear();
        }

        return ReferenceRelation.MayMeet;
    }

    // ContractAgreement's second entry. SPEC 8.6.1 and 8.9.1 as revised, on completed headers (8.6.3) (O-639 (e) A1b; DECISIONS R7-M271):
    // once per pass at completion's end (Binding.Bind after PrepareAssociatedInference published every value: every relation is read at
    // hold ∅, so none is pending). For each Type: one identity declared twice directly, and each pair of identities to
    // one Contract declaration whose references are not Apart (One: 8.6.1's duplicate; MayMeet: 8.9.1's possible collision), both with a
    // direct clause (DirectClause): the earlier identity is Invalid and each clause of the one fails with each of the other (FailClauses);
    // at a Limited reading the declaration's refusal replaces the record (ReadIdentityLimit; the earlier clause rests on it).
    // Then the verdicts completion kept on the later clauses go (DropRefusedVerdicts). Reads no other verdict and no condition.
    private void VerifyCollisions()
    {
        var joined = this.duplicateOrder.Count;
        foreach (var identities in this.impls.InPass.ByType)
        {
            for (var i = 0; i < identities.Count; i++)
            {
                var left = identities[i];
                left.Invalid |= left.DirectClause is not null && this.FailClauses(left, left);
                for (var j = 0; j < i; j++)
                {
                    var right = identities[j];
                    if (left.DirectClause is null || right.DirectClause is not { } earlier ||
                        this.ReferencesRelate(left.Type, this.ReferenceOf(left.Contract, left.Type), this.ReferenceOf(right.Contract, left.Type), out var pending, out var read) == ReferenceRelation.Apart)
                    {
                        continue;
                    }

                    if (pending)
                    {
                        throw new InvalidOperationException("A reference relation read after completion is not final (InternalInvariant; O-639 (e) A1b).");
                    }

                    right.Invalid = true;
                    if (!this.ReadIdentityLimit(earlier, this.scopes[left.Type.Declaration], read))
                    {
                        _ = this.FailClauses(right, left);
                    }
                }
            }
        }

        if (this.duplicateOrder.Count != joined)
        {
            this.DropRefusedVerdicts();
        }
    }

    // SPEC 8.6.1, 8.9.1 (O-639 (e) A1b): every direct clause of one identity fails with every one of another that it may meet, or of one
    // identity with every other (declared twice) and, where its own clause declared it again (Repeated, `Self is C and C`), with itself, as
    // two colliding conjuncts of one clause do; whether any did.
    private bool FailClauses(BoundConformance left, BoundConformance right)
    {
        var failed = false;
        foreach (var one in this.impls.PathsOf(left))
        {
            for (var i = 0; Direct(one, left) && i < this.impls.PathsOf(right).Count; i++)
            {
                if (this.impls.PathsOf(right)[i] is var other && Direct(other, right) && (!ReferenceEquals(one, other) || one.Repeated))
                {
                    failed = true;
                    this.FailDuplicate(one.Use, other.Use);
                }
            }
        }

        return failed;

        // RegisterConformanceDeclaration's root path, a block's included: its own root, inheriting nothing and rooted at the identity's Contract.
        static bool Direct(BoundConformancePath path, BoundConformance identity)
            => ReferenceEquals(path.RootPath, path) && path.InheritedFrom is null && ReferenceEquals(path.RootContract, identity.Contract);
    }

    // SPEC 8.6.1, 8.9.1 on completed headers (8.6.3), 23.1.2 (O-639 (e) A1b; DECISIONS R7-M271): the verdicts completion kept
    // on the paths CheckConformance's guard now refuses. Completion verified paths on demand before VerifyCollisions found their clauses'
    // pairs (8.6.3: inference never reads these checks); once every pair is known, a path whose clause collides with an earlier one
    // (IsLaterDuplicate, the guard's own test, G1141-B2) loses the Proven it kept: the clause's direct path, the ancestor paths it
    // registered and heirs' paths inheriting them (each carries the clause as its Declaration). Its next check is the guard's Error (an
    // heir's, its source's), as on dev. Any other clause keeps its verdict. Reads no other verdict; writes no record.
    private void DropRefusedVerdicts()
    {
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            var path = this.impls.InPass.Paths[i];
            if (path.IsVerified && this.IsLaterDuplicate(path.Declaration))
            {
                path.IsVerified = false;
                path.Overridden();
            }
        }
    }

    // SPEC 8.9.1: two conformances' conditions exclude each other when a's chain and b's hold facts of one subject that cannot both
    // hold: identities to different complete Types, or Semantics sets that share no member. Each TypeIdentity or Semantics fact of a's
    // chain meets b's facts of its kind and subject key in Closure(view of b)'s row (ContractSolver's Readers: nothing here proves).
    private bool DisjointConformanceFacts(BindingScope a, BindingScope b)
    {
        ViewIndex? index = null;
        try
        {
            for (var left = a; left is not null; left = left.Parent)
            {
                if (left.Constraints is not { } x)
                {
                    continue;
                }

                for (var right = b; right is not null; right = right.Parent)
                {
                    if (right.Constraints is not { } y)
                    {
                        continue;
                    }

                    foreach (var p in x.Facts)
                    {
                        if (p is not { Kind: ConstraintKind.TypeIdentity or ConstraintKind.Semantics, Subject: { } subject } ||
                            (index ??= this.BeginClosureRead(b)).Buckets.GetValueOrDefault((right, p.Kind, this.SubjectKey(subject).Chain, this.SubjectKey(subject).Type)) is not { } bucket)
                        {
                            continue;
                        }

                        foreach (var (q, _) in bucket)
                        {
                            if (!ReferenceEquals(subject, q.Subject) || !this.AvailableConstraintFact(x, p, out _) || !this.AvailableConstraintFact(y, q, out _))
                            {
                                continue;
                            }

                            // Substitute explicit identities, then compare determined concrete atoms.
                            // No case splitting, contrapositive, or general satisfiability solver.
                            if (p.Kind == ConstraintKind.TypeIdentity ?
                                p.RequiredType is { } pt && q.RequiredType is { } qt && !this.DependentType(pt) && !this.DependentType(qt) && !this.SameCompleteType(pt, qt) :
                                (p.Mask & q.Mask) == 0)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            if (index is not null)
            {
                this.EndClosureRead();
            }
        }

        return false;
    }

    private ConstraintProof VerifyConformanceAgreement(BoundConformance identity)
    {
        if (identity.Invalid)
        {
            this.RecordAgreementLimit(identity);
            return this.ErrorFrom(identity);
        }

        var proof = ConstraintProof.Proven;
        var pending = false;
        for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
        {
            var a = this.impls.PathsOf(identity)[i];
            var available = this.VerifyConformance(a);
            if (a.InheritedFrom is not null && available != ConstraintProof.Proven)
            {
                if (available == ConstraintProof.Error)
                {
                    proof = CombineProof(proof, available, true);
                }

                pending |= available == ConstraintProof.Unknown;
                continue; // An unavailable inherited path is not a declaration obligation: its Unknown withholds a Proven (CombineProof).
            }

            proof = CombineProof(proof, available, true);
            for (var j = 0; j < i; j++)
            {
                var b = this.impls.PathsOf(identity)[j];
                if (b.InheritedFrom is not null && !b.IsVerified)
                {
                    continue;
                }

                // A pair with an unverified path is not compared: a no-evidence marker, not an operand (CombineProof).
                if (!a.IsVerified || !b.IsVerified)
                {
                    pending = true;
                    continue;
                }

                var agree = this.PathsAgree(a, b, null, ReferenceRelation.One, out var limit);
                if (agree == ConstraintProof.Refuted)
                {
                    identity.Invalid = true;
                    a.Overridden();
                    b.Overridden();
                    this.Record(a.Declaration, BindingRequirement.IncompatibleImplementation, []);
                    this.Record(b.Declaration, BindingRequirement.IncompatibleImplementation, []);

                    // SPEC 8.9.2 (G1141-B2 W2): the disagreement's records are each direct path's clause's own verdict; an inherited path's
                    // clause is its base's, which has no failure of its own (8.6.2).
                    if (a.InheritedFrom is null)
                    {
                        HirTables.WriteClauseFailed(a.Declaration, true);
                    }

                    if (b.InheritedFrom is null)
                    {
                        HirTables.WriteClauseFailed(b.Declaration, true);
                    }

                    proof = CombineProof(proof, this.ErrorFrom(identity), true);
                }
                else if (agree != ConstraintProof.Proven)
                {
                    // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) OE-189): no requirement of the pair differs, so its answer rests on a condition's
                    // failed input (Error) or on a key's refusal (or a held key), never a disagreement: its use rests on the refusal in the
                    // agreement's frame (ReadIdentityLimit, the record writer's form), and the answer on that use.
                    proof = CombineProof(proof, limit is { } at && this.ReadIdentityLimit(a.Use, at.Joint, at.Read) ? this.ErrorFrom(a.Use) : ConstraintProof.Error, true);
                }
            }
        }

        if (this.RecordAgreementLimit(identity))
        {
            proof = CombineProof(proof, ConstraintProof.Error, true);
        }

        proof = pending && proof == ConstraintProof.Proven ? ConstraintProof.Unknown : proof;
        identity.IsVerified = proof == ConstraintProof.Proven;
        return proof;
    }

    // SPEC 8.3.3 Limits, 23.1.1-23.1.2 (O-639 (e) A1c; OE-143 item 2; as HoldsInferenceLimit for bindings): at each exit of the identity's
    // agreement, whether one of its paths' uses holds its component's one agreement-limit record (DecideHeldAtLimit: a limited entry's
    // LimitUse, the Path's use of the component's least pair), written there once, beside the pair's own records, depending on nothing
    // the check found. A cross pair's least path may be its identity's only path (O-639 (e) A3).
    private bool RecordAgreementLimit(BoundConformance identity)
    {
        var paths = this.impls.PathsOf(identity);
        if (paths.Count == 0 || !this.associatedInferenceReady || !this.heldEntriesOf.TryGetValue(paths[0].Type, out var range))
        {
            return false;
        }

        for (var e = range.Start; e < range.Start + range.Count; e++)
        {
            if (this.heldEntries[e] is { Fact.Kind: HeldKind.Agreement, LimitUse: { } use } limited && ReferenceEquals(use, limited.Use) && paths.Contains(limited.Fact.Path!))
            {
                this.RecordNumbered(use, BindingRequirement.AnalysisLimit, [new(ProblemFactKind.Reason, this.FactSite(use), (long)AnalysisBound.InferenceStates)]);
                return true;
            }
        }

        return false;
    }

    // SPEC 8.9.2: these equalities describe the intersection where two references coincide, not new declaration
    // premises. The ordinary bounded prover must establish consistency there; a residual term is never disjointness. The substitution is that
    // of ValidateAssociatedOverlapAgreement's own MayUnify, read at once; two paths' overlap is OverlapScope's.
    private BindingScope ContractOverlapScope(BindingScope parent, BindingSymbol left, BindingSymbol right)
        => this.FillOverlap(this.LendScope(parent.Owner, parent.Declaration), parent, left, right, this.collisionSubstitutions);

    // SPEC 8.9.1 steps 2-4, 8.9.2: an overlap's facts, where two bound references coincide: the collision substitution of the test that found
    // that they may meet, as its caller holds it (never the member another unification left), and the two references, made one; none where
    // they are one reference; in `scope`, lent empty, under `parent`. Writers: ContractOverlapScope (a scope's premises), OverlapScope (two
    // paths; the relation's substitution) and WrittenOverlap (no parent, the references as written, its own MayUnify's; O-639 (e) A3).
    private BindingScope FillOverlap(BindingScope scope, BindingScope? parent, BindingSymbol left, BindingSymbol right, Dictionary<CollisionTerm, CollisionTerm> substitution)
    {
        scope.Parent = parent;
        var environment = scope.Constraints ??= new();
        if (ReferenceEquals(left, right))
        {
            return scope;
        }

        foreach (var (variable, target) in substitution)
        {
            this.AddConstraintFact(environment, this.InternConstraint(new(ConstraintKind.TypeIdentity, variable.Type, target.Type)));
        }

        this.AddConstraintFact(environment, this.InternConstraint(new(ConstraintKind.TypeIdentity, left.Type, right.Type)));
        return scope;
    }

    // SPEC 8.9.1 steps 2-4 on the references as written, 8.9.2 (14b) (O-639 (e) A3): two identities' overlap, one per identity pair and
    // pass, read by the pair's agreement entries and its verdict alike (one overlap, one pair set): null where they have other declarations
    // or never meet as written (ReferenceOf substitutes only, so a projection is a residual: no stored or inferred binding is read). Filled
    // at the pair's first read in the pass (discovery's, or the verdict's for an identity registered after discovery), by FillOverlap.
    private BindingScope? WrittenOverlap(BoundConformance left, BoundConformance right)
    {
        if (this.writtenOverlaps.TryGetValue((left, right), out var known))
        {
            return known;
        }

        BindingScope? overlap = null;
        if (ReferenceEquals(left.Contract.Declaration, right.Contract.Declaration) &&
            this.MayUnify(this.ReferenceOf(left.Contract, left.Type), this.ReferenceOf(right.Contract, left.Type)))
        {
            overlap = this.FillOverlap(this.LendScope(left.Type.Declaration, left.Type.Declaration), null, left.Contract, right.Contract, this.collisionSubstitutions);
        }

        this.writtenOverlaps[(left, right)] = overlap;
        return overlap;
    }

    // R7-C3 (B2'; SPEC 8.9.1 step 1, 8.9.2): the collision conditions are the collision substitution together with all the Type's inputs,
    // never the specifications (CollisionScope). The inputs rule the intersection out when the judge finds that view contradictory: an
    // identity class in Conflict (heads or constant lengths, as HeadsNeverMeet), or an input the view's closed world refutes (Refuted, or
    // Error: a premise against its closed world), alike for every input kind. `self`: the Type whose specifications are compared.
    private bool RefutedOverlapInputs(BindingScope original, BindingScope overlap, BoundType self, QuerySite site)
    {
        var collision = this.CollisionScope(original, overlap, self);
        if (this.ClassesOf(collision, out _) is { Worst: IdentityClasses.Conflict })
        {
            return true;
        }

        for (var scope = original; scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.DirectFacts)
            {
                // Associated specifications are the obligations being compared, so their contradiction cannot excuse
                // the overlap. Only independently valid generic inputs can rule the intersection out.
                var subject = fact.Kind == ConstraintKind.Not ? fact.Left?.Subject : fact.Subject;
                if (subject is { Kind: BoundTypeKind.Parameter or BoundTypeKind.TargetProjection } && !IsContractSelf(subject) &&
                    this.ProveConstraint(this.ContractConstraint(fact, collision, null), collision, site) is ConstraintProof.Refuted or ConstraintProof.Error)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The collision conditions in a view of their own, no parent: the overlap's own identities (the collision substitution and the two
    // references made one) and the Type's inputs with their supply, the facts RefutedOverlapInputs reads (a generic input's, never a
    // specification: a premise on the parameter that `self` starts from supplies the specifications compared, so it stands without its supply).
    private BindingScope CollisionScope(BindingScope original, BindingScope overlap, BoundType self)
    {
        while (self.Kind == BoundTypeKind.AssociatedProjection)
        {
            self = self.Components[0];
        }

        var scope = this.LendScope(overlap.Owner, overlap.Owner);
        var environment = scope.Constraints ??= new();
        foreach (var fact in overlap.Constraints!.DirectFacts)
        {
            this.AddConstraintFact(environment, fact);
        }

        AddInputs(own: false);
        this.ExpandScopeContractPremises(scope);
        AddInputs(own: true);
        return scope;

        void AddInputs(bool own)
        {
            for (var current = original; current is not null; current = current.Parent)
            {
                if (current.Constraints is not { } inputs)
                {
                    continue;
                }

                foreach (var fact in inputs.DirectFacts)
                {
                    if ((fact.Kind == ConstraintKind.Not ? fact.Left?.Subject : fact.Subject) is { Kind: BoundTypeKind.Parameter or BoundTypeKind.TargetProjection } subject &&
                        !IsContractSelf(subject) && ReferenceEquals(subject.Symbol, self.Symbol) == own)
                    {
                        this.AddConstraintFact(environment, fact);
                    }
                }
            }
        }
    }

    // The premises written along `source`'s chain in `target`, with what they supply there.
    private void AddOverlapFacts(BindingScope target, BindingScope source)
    {
        var environment = target.Constraints ??= new();
        for (var scope = source; scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is { } stated)
            {
                foreach (var fact in stated.DirectFacts)
                {
                    this.AddConstraintFact(environment, fact);
                }
            }
        }

        this.ExpandScopeContractPremises(target);
    }

    private void ValidateAssociatedOverlapAgreement(BindingScope scope)
    {
        if (scope.Constraints is not { } environment)
        {
            return;
        }

        // SPEC 8.9.2, 8.2.3: the pairs are the scope's available identities of one projection that the declaration obtains directly (Obtains; one
        // farther away is judged in its class), each with those before it: a bucket of
        // Closure(view)'s TypeIdentity row of this scope (SubjectKey: its projections and its first subject). The judgment below
        // proves, and nothing proves while an entry is read (ContractSolver's Readers), so the pairs are taken first.
        this.associatedOverlapPairs.Clear();
        ViewIndex? index = null;
        try
        {
            foreach (var a in environment.Facts)
            {
                if (a is not { Kind: ConstraintKind.TypeIdentity, Subject: { Kind: BoundTypeKind.AssociatedProjection } x, RequiredType: not null } ||
                    !environment.Obtains(a) || !this.AvailableConstraintFact(environment, a, out _) ||
                    (index ??= this.BeginClosureRead(scope)).Buckets.GetValueOrDefault((scope, ConstraintKind.TypeIdentity, this.SubjectKey(x).Chain, this.SubjectKey(x).Type)) is not { } bucket)
                {
                    continue;
                }

                for (var j = 0; j < bucket.Count && !ReferenceEquals(bucket[j].Raw, a); j++)
                {
                    if (bucket[j].Raw is { RequiredType: not null } b && ReferenceEquals(b.Subject!.Components[0], x.Components[0]) && environment.Obtains(b) && this.AvailableConstraintFact(environment, b, out _))
                    {
                        this.associatedOverlapPairs.Add((a, b));
                    }
                }
            }
        }
        finally
        {
            if (index is not null)
            {
                this.EndClosureRead();
            }
        }

        foreach (var (a, b) in this.associatedOverlapPairs)
        {
            var (x, y) = (a.Subject!, b.Subject!);
            if (!((BoundOrigin[])x.OriginArguments).AsSpan().SequenceEqual((BoundOrigin[])y.OriginArguments) ||
                this.AssociatedIdentity(x) is not { } left || this.AssociatedIdentity(y) is not { } right ||
                ReferenceEquals(left.Contract, right.Contract) || !ReferenceEquals(left.Contract.Declaration, right.Contract.Declaration) ||
                !this.MayUnify(this.ContractType(left.Contract.Type!, scope), this.ContractType(right.Contract.Type!, scope)))
            {
                continue; // SPEC 8.9.1 step 1 in this scope (8.2.3 premise consistency): the premises' ContractType forms may meet
            }

            var (lent, answers) = (this.lentScopes, this.scopeAnswers);
            var overlap = this.ContractOverlapScope(scope, left.Contract, right.Contract);
            var agree = this.RefutedOverlapInputs(scope, overlap, x, scope.Owner) || this.SameConformanceType(a.RequiredType, b.RequiredType, overlap, scope.Owner);
            this.ReturnScopes(lent, answers);
            if (!agree)
            {
                this.FailPremise(environment, a, scope.Owner); // R7-C3 gate 2: the disagreeing specifications fail (b where it is this one's)
                this.FailPremise(environment, b, scope.Owner);
                var (l, r, item) = (this.FactSite(left.Contract.Declaration), this.FactSite(right.Contract.Declaration), this.FactSite(left.Symbol.Declaration));
                this.RecordNumbered(
                    scope.Owner,
                    BindingRequirement.InvalidAssociatedType,
                    [
                        new(ProblemFactKind.Related, l, 0),
                        new(ProblemFactKind.Instance, l, this.report.Keep(left.Contract.Type!)),
                        new(ProblemFactKind.Instance, item, this.report.Keep(a.RequiredType!)),
                        new(ProblemFactKind.Related, r, 0),
                        new(ProblemFactKind.Instance, r, this.report.Keep(right.Contract.Type!)),
                        new(ProblemFactKind.Instance, item, this.report.Keep(b.RequiredType!)),
                    ]);
            }
        }
    }

    private void ValidateBoundConformanceAgreement()
    {
        foreach (var identities in this.impls.InPass.ByType)
        {
            for (var i = 0; i < identities.Count; i++)
            {
                var left = identities[i];
                for (var j = 0; j < i; j++)
                {
                    // SPEC 8.9.2 (14b) (O-639 (e) A3): the agreement's pairs and overlap are the entries' (WrittenOverlap, read before the
                    // relation, whose unification it may replace): a pair that never meets as written never meets in the Type head (13a),
                    // so it has no agreement and no mapping comparison. SPEC 8.9.1 (13a) as revised (O-639 (e) A1b): the mappings are
                    // compared where its references are not Apart in the Type head (ReferencesRelate, once per pair, after completion: never
                    // pending, as VerifyCollisions'); their overlap scopes read the relation's collision substitution, copied here.
                    var right = identities[j];
                    if (!ReferenceEquals(left.Contract.Declaration, right.Contract.Declaration) || ReferenceEquals(left.Contract, right.Contract) ||
                        this.WrittenOverlap(left, right) is not { } overlap)
                    {
                        continue;
                    }

                    var relation = this.ReferencesRelate(left.Type, this.ReferenceOf(left.Contract, left.Type), this.ReferenceOf(right.Contract, left.Type), out var pending, out var read);
                    if (pending)
                    {
                        throw new InvalidOperationException("A reference relation read after completion is not final (InternalInvariant; O-639 (e) A1b).");
                    }

                    this.relationSubstitution.Clear();
                    foreach (var (variable, target) in this.collisionSubstitutions)
                    {
                        this.relationSubstitution.Add(variable, target);
                    }

                    foreach (var a in this.impls.PathsOf(left))
                    {
                        foreach (var b in this.impls.PathsOf(right))
                        {
                            if (!a.IsVerified || !b.IsVerified)
                            {
                                continue;
                            }

                            var agree = this.PathsAgree(a, b, overlap, relation, out var limit);
                            if (agree == ConstraintProof.Refuted)
                            {
                                left.Invalid = right.Invalid = true;
                                left.IsVerified = right.IsVerified = false;
                                a.Overridden();
                                b.Overridden();

                                // SPEC 8.3.3 Limits (O-639 (e) A1b): whether the pair meets at all depends on the cut where the relation's
                                // reading is Limited: the declaration's refusal replaces the record (`a.Use` rests on it).
                                if (!this.ReadIdentityLimit(a.Use, this.scopes[left.Type.Declaration], read))
                                {
                                    var (l, r) = (this.FactSite(left.Contract.Declaration), this.FactSite(right.Contract.Declaration));
                                    this.RecordNumbered(
                                        a.Use,
                                        BindingRequirement.IncompatibleImplementation,
                                        [
                                            new(ProblemFactKind.Related, l, 0),
                                            new(ProblemFactKind.Instance, l, this.report.Keep(left.Contract.Type!)),
                                            new(ProblemFactKind.Related, r, 0),
                                            new(ProblemFactKind.Instance, r, this.report.Keep(right.Contract.Type!)),
                                        ]);

                                    // SPEC 8.9.2 (G1141-B2 W2): the record is a's clause's own verdict; b's clause has none (its paths stay
                                    // unusable through the identities' Invalid).
                                    if (a.InheritedFrom is null)
                                    {
                                        HirTables.WriteClauseFailed(a.Declaration, true);
                                    }
                                }
                            }
                            else if (limit is { } at)
                            {
                                this.ReadIdentityLimit(a.Use, at.Joint, at.Read); // OE-189: no requirement differs; the pair's use rests on a key's refusal
                            }
                        }
                    }
                }
            }
        }
    }

    // SPEC 8.9.2: whether two verified paths of one Type to one Contract declaration agree: on their associated Types wherever their heads
    // may meet, whatever their conditions (AssociatedTypesAgree); on their mappings where both paths' whole conditions can hold, in the
    // pair's overlap scope, so which clause is written first decides nothing. The conditions exclude the pair where one path's are
    // Refuted under the other's in the overlap (over that other's scope), where the Type's inputs refute the overlap over either
    // (RefutedOverlapInputs), or where two of their facts cannot both hold (DisjointConformanceFacts). `overlap`, `relation`: the pair's
    // written overlap and its references' relation (none and One within one reference); where the relation is Apart no mapping is compared.
    // Answers: Refuted, a requirement differs (the caller's record); Error, none does and a condition rests on a failed input, which has its
    // record; else AssociatedTypesAgree's, with its `limit`. Callers: VerifyConformanceAgreement, ValidateBoundConformanceAgreement.
    private ConstraintProof PathsAgree(BoundConformancePath a, BoundConformancePath b, BindingScope? overlap, ReferenceRelation relation, out (BindingScope Joint, IdentityClasses Read)? limit)
    {
        var agree = this.AssociatedTypesAgree(a, b, overlap, out limit);
        if (agree == ConstraintProof.Refuted || relation == ReferenceRelation.Apart)
        {
            return agree;
        }

        var (lent, answers) = (this.lentScopes, this.scopeAnswers);
        var mapped = this.MappingsAgree(a, b);
        this.ReturnScopes(lent, answers);
        return mapped == ConstraintProof.Proven ? agree : mapped;
    }

    // PathsAgree's mappings, in the views of the pair alone (LendScope), which its caller returns: Proven where the pair is excluded or
    // each mapping of either path is the other's, Refuted where one is not, Error where a condition rests on a failed input.
    private ConstraintProof MappingsAgree(BoundConformancePath a, BoundConformancePath b)
    {
        // Only a refutation in an independently valid view excludes. Each is asked over one path's scope before the other's facts join it.
        var (left, right) = (this.OverlapScope(a, b), this.OverlapScope(b, a));
        var self = this.SelfType(a.Type);
        var (ab, ba) = (this.ProveConformanceConditions(a, self, right, a.Use), this.ProveConformanceConditions(b, self, left, a.Use));
        if (ab == ConstraintProof.Refuted || ba == ConstraintProof.Refuted || this.RefutedOverlapInputs(a.Scope, left, self, a.Use) ||
            this.RefutedOverlapInputs(b.Scope, right, self, a.Use) || this.DisjointConformanceFacts(a.Scope, b.Scope))
        {
            return ConstraintProof.Proven;
        }

        if (ab == ConstraintProof.Error || ba == ConstraintProof.Error)
        {
            return ConstraintProof.Error;
        }

        // The intersection holds every premise of b's too, read along b's scope chain where b keeps them (a declared path's in its block,
        // an inherited path's in its own scope).
        this.AddOverlapFacts(left, b.Scope);
        return this.SameNormalizedMappings(a, b, left, a.Use) && this.SameNormalizedMappings(b, a, left, a.Use) ? ConstraintProof.Proven : ConstraintProof.Refuted;
    }

    // SPEC 8.9.2 as revised (O-639 (e) A1a; DECISIONS R7-M271): two paths of one Type to one Contract declaration agree on their associated
    // Types where their heads may meet: each associated Type `a` binds agrees (AssociatedTypeAgrees, one associated Type at a time), and
    // where the counts differ a binding has no counterpart, which disagrees where the heads may meet (HeadsNeverMeet; SPEC 8.9.1 step 1 as
    // revised). One direction suffices: the counts are equal and each path's keys are distinct requirements of its one reference. Each
    // key is its own requirement (O-639 (e) OE-189): every key is read, past one that differs too, and its limit refusal is its own record
    // (KeyRefused), whatever the keys' order (SPEC 23.1.2); the answers join as a conjunction (CombineProof). Answers: Proven, they agree;
    // Refuted, a binding differs (the caller's record, beside any key's refusal); Unknown, no binding differs for certain and a key's reading,
    // or the heads' own, reached the limit (`limit`, the first such reading, which the caller rests its use on where no other requirement of
    // the pair differs: SPEC 8.3.3 Limits, 23.1.1) or a key is held. Caller: PathsAgree, directly: at the verdict every binding is stored
    // and every pair's entries are published over the same bindings and overlap, so the gate's published answers (HeldAgreement) equal this
    // one wherever they are Proven or Refuted (8.3.3 Finality; O-639 (e) A3).
    private ConstraintProof AssociatedTypesAgree(BoundConformancePath a, BoundConformancePath b, BindingScope? overlap, out (BindingScope Joint, IdentityClasses Read)? limit)
    {
        limit = null;
        if (a.AssociatedStorage.Count != b.AssociatedStorage.Count)
        {
            // A binding of the path with more keys has no counterpart, read in that path's first key's scope (every key reads the pair's
            // joint head through a scope of its own, JointHeadScope; batch-align §3; the content is the pair's, so any key's answers alike).
            foreach (var key in (a.AssociatedStorage.Count > b.AssociatedStorage.Count ? a : b).AssociatedStorage.Keys)
            {
                var joint = this.JointHeadScope(a, b, key, overlap);
                return this.HeadsNeverMeet(joint, out var heads) ? ConstraintProof.Proven : this.KeyRefused(joint, heads, ref limit) ? ConstraintProof.Unknown : ConstraintProof.Refuted;
            }
        }

        var proof = ConstraintProof.Proven;
        foreach (var key in a.AssociatedStorage.Keys)
        {
            proof = CombineProof(proof, this.AssociatedTypeAgrees(a, b, key, overlap, out var refused), true);
            limit ??= refused;
        }

        return proof;
    }

    // SPEC 8.9.2 as revised (O-639 (e) A1a, A1c; DECISIONS R7-M271): one associated Type `key` that `a` binds, which `b` binds by the same
    // requirement (the keys one where the heads meet: one reference, or their references one in the joint head scope, HeadIdentityProven,
    // which holds the collision substitution and the references' identity; O-639 (e) A1b) to a Type that is one with it where the heads may
    // meet: one object, or one Type of the joint head scope (HeadIdentityProven: the Types are compared without a judgment, no
    // ProveConstraint or ContractType normalization). The joint head scope is formed only at the first counterpart that is
    // not one object or where `b` has none, and the heads never meet where it is contradictory (HeadsNeverMeet). Answers as
    // AssociatedTypesAgree's, for one associated Type; `limit`, its reading past the limit (KeyRefused), which a pair's caller reads and a
    // held entry's judge reads through HeldAgreementAnswer.
    private ConstraintProof AssociatedTypeAgrees(BoundConformancePath a, BoundConformancePath b, BoundRequirement key, BindingScope? overlap, out (BindingScope Joint, IdentityClasses Read)? limit)
    {
        // The bindings as the joint head holds them (HeadBinding: stored, or read now inside the pass's requests, O-639 (e) A1c); a held
        // one (no Type yet) is not decided.
        limit = null;
        if (this.HeadBinding(a, key) is not { } x)
        {
            return ConstraintProof.Unknown;
        }

        BindingScope? joint = null;
        IdentityClasses? heads = null; // the joint head's table that Meets read: a difference rests on it as on its own reading
        var meets = true;
        var proof = ConstraintProof.Proven;
        var found = false;
        foreach (var other in b.Contract.Contract!.AssociatedStorage)
        {
            if (!ReferenceEquals(key.Symbol, other.Symbol))
            {
                continue;
            }

            IdentityClasses? keyRead = null;
            if (!ReferenceEquals(key.Contract, other.Contract) && (!Meets() || !this.HeadIdentityProven(key.Contract.Type!, other.Contract.Type!, joint!, out keyRead)))
            {
                if (Meets() && this.KeyRefused(joint!, keyRead, ref limit))
                {
                    (found, proof) = (true, ConstraintProof.Unknown); // the counterpart is unknown past the limit: never "no counterpart" (8.3.3)
                }

                continue;
            }

            found = true;
            if (this.HeadBinding(b, other) is not { } y)
            {
                proof = ConstraintProof.Unknown; // held: not decided
                continue;
            }

            if (ReferenceEquals(x, y) || !Meets() || this.HeadIdentityProven(x, y, joint!, out var read))
            {
                continue; // one object needs no scope (the library's LentItem pairs)
            }

            if (!this.KeyRefused(joint!, read ?? heads, ref limit))
            {
                return ConstraintProof.Refuted;
            }

            proof = ConstraintProof.Unknown;
        }

        return found || !Meets() ? proof : this.KeyRefused(joint!, heads, ref limit) ? ConstraintProof.Unknown : ConstraintProof.Refuted;

        bool Meets()
        {
            if (joint is null)
            {
                joint = this.JointHeadScope(a, b, key, overlap);
                meets = !this.HeadsNeverMeet(joint, out heads);
                if (meets)
                {
                    this.SeedBindings(joint, a, b);
                }
            }

            return meets;
        }
    }

    // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) A4-2; DECISIONS R7-M275): a held agreement entry's answer (JudgeHeldFact's agreement arm):
    // AssociatedTypeAgrees' answer, and where it is Unknown past the limit, the record it rests on, the node of the Type declaration's
    // refusal its key reading reached (KeyRefused, recorded at once: RecordedRefusal), as VerifyConformanceAgreement rests a pair's use on
    // it. The entry publishes it (LimitUse), so a selection a blocking rival decides rests on it (Blocked).
    private HeldFactAnswer HeldAgreementAnswer(BoundConformancePath a, BoundConformancePath b, BoundRequirement key, BindingScope? overlap)
    {
        var proof = this.AssociatedTypeAgrees(a, b, key, overlap, out var limit);
        return new(proof, null, proof == ConstraintProof.Unknown && limit is { } at ? this.RecordedRefusal(at.Joint, BindingRequirement.AnalysisLimit) : null);
    }

    // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) OE-189): a key's reading past the limit, refused as that key's own (ReadIdentityLimit's form
    // for a requirement's own judge outside a proof: no node, and no frame open, SuspendSite), so the refusal settles at once at
    // the declaration, which keeps its context (RefusedAt), no record of the pair rests on it and the agreement's frame does not read it;
    // the pair's record writer rests its use on it where no requirement of the pair differs (VerifyConformanceAgreement,
    // ValidateBoundConformanceAgreement). Its callers are AssociatedTypeAgrees (the key match, the bindings, a missing counterpart), so a held
    // agreement entry's judge refuses through it too, and AssociatedTypesAgree's count: no Refuted is given without it. `read`: the
    // comparison's reading, or the heads' table (HeadsNeverMeet) where the comparison read none, so no Refuted rests on heads that meet
    // only as far as a cut table says; the key match passes its own reading alone, since a requirement whose known heads differ is no
    // counterpart and forms no Refuted (a missing counterpart does, and asks the heads). `limit`: the first such reading.
    private bool KeyRefused(BindingScope joint, IdentityClasses? read, ref (BindingScope Joint, IdentityClasses Read)? limit)
    {
        var frame = this.SuspendSite();
        var refused = this.ReadIdentityLimit(null, joint, read);
        this.EndSite(frame);
        if (refused)
        {
            limit ??= (joint, read!);
        }

        return refused;
    }

    // SPEC 8.9.1 step 1 and 8.9.2 (14b) as revised, 8.3.2 (O-639 (e) A1a): two paths' heads never meet where their joint head scope is
    // contradictory: its base table (HeadClasses, nothing asked) holds a class in Conflict (known heads or constant lengths differ, 8.9.1
    // step 3; in Structure, Function Types of other quantification structures, a compared attribute of step 4, they meet), or on a cycle
    // through constructors (Cyclic: 8.2.3 Refuted, a proper part, O-639 (e) A3; a cycle only through pair layers that may be their target
    // is Unproven, one through a projection's arguments refutes nothing, an instance's projection being any Type, and both meet); two of its atoms of one subject cannot both hold (DisjointConformanceFacts over its own facts, which pairs
    // TypeIdentity and Semantics facts only); or a head premise over identity atoms (`or`, `not`; HeadPremise's IdentityConnective arm; a top-level `and` is split
    // into its atoms) reads Refuted under its classes (HeadReading). No case splitting: `A is i32 or u8` where A is string never meets; two
    // disjunctions whose sets share no Type meet (8.3.2: no case analysis). Its callers are AssociatedTypesAgree and AssociatedTypeAgrees,
    // once per joint head scope and before the pair's bindings join it (SeedBindings); it reads only that scope (no judgment, no overlap
    // scope). `heads`: that table, whose cut leaves a false undecided (KeyRefused).
    private bool HeadsNeverMeet(BindingScope joint, out IdentityClasses heads)
    {
        heads = this.HeadClasses(joint);
        if (heads.Worst >= IdentityClasses.Cyclic || this.DisjointConformanceFacts(joint, joint))
        {
            return true;
        }

        foreach (var premise in joint.Constraints!.DirectFacts)
        {
            if (premise.Kind is ConstraintKind.Or or ConstraintKind.Not && this.HeadReading(premise, joint) == ConstraintProof.Refuted)
            {
                return true;
            }
        }

        return false;
    }

    // A connective over identity atoms (IdentityConnective) read in `head` by 8.3.2's rules, as ProveProposition combines them (NegateProof,
    // CombineProof): each atom by TypeIdentity's HeadIdentityReading; a negated compound identity reads Refuted only where the compound
    // is Proven (8.2.3: it never chooses which component differs).
    private ConstraintProof HeadReading(BoundConstraint premise, BindingScope head)
        => premise.Kind switch
        {
            ConstraintKind.TypeIdentity => this.HeadIdentityReading(premise.Subject!, premise.RequiredType!, head),
            ConstraintKind.Not => NegateProof(this.HeadReading(premise.Left!, head)),
            _ => CombineProof(this.HeadReading(premise.Left!, head), this.HeadReading(premise.Right!, head), premise.Kind == ConstraintKind.And),
        };

    // SPEC 8.9.2: two coinciding instances of one Contract that disagree, one problem per disagreeing pair (RecordNumbered): each instance's
    // Contract declaration (Related, role 0, shared by both) with the instance (Instance) and, for an associated Type they bind to Types
    // not proven equal, the Type each binds it to at its declaration (a second Instance); otherwise their effective implementation
    // mappings disagree.
    private void ReportDisagreement(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var associated = (BindingRequirement)problem.Requirement.Kind == BindingRequirement.InvalidAssociatedType;
        var right = associated ? 3 : 2;
        var first = DiagnosticTypeName(this.report.Value(facts[1]));
        var second = DiagnosticTypeName(this.report.Value(facts[right + 1]));
        object[] evidence = associated
            ? [first, second, this.AssociatedName(this.compilation.SyntaxOf(facts[2].Site)), DiagnosticTypeName(this.report.Value(facts[2])), DiagnosticTypeName(this.report.Value(facts[5]))]
            : [$"At {first} = {second}, effective implementation mappings do not agree"];
        node.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: evidence,
            related: [("contract", this.compilation.SyntaxOf(facts[0].Site), first), ("contract", this.compilation.SyntaxOf(facts[right].Site), second)],
            condition: problem.Condition);
    }

    // SPEC 8.2.3, 8.6.1: one requirement reached through two references that are one Type (SameConformanceType: J1's reading, then
    // the judge). Its readers: the agreement checks (SameNormalizedMappings) and RequirementMember's candidate dedup (Identified).
    private bool SameNormalizedRequirement(BoundRequirement a, BoundRequirement b, BindingScope scope, QuerySite site)
        => ReferenceEquals(a.Symbol, b.Symbol) && (ReferenceEquals(a.Contract, b.Contract) || this.SameConformanceType(a.Contract.Type, b.Contract.Type, scope, site));

    private bool SameNormalizedMappings(BoundConformancePath a, BoundConformancePath b, BindingScope scope, QuerySite site)
    {
        foreach (var x in a.WitnessStorage)
        {
            var found = false;
            foreach (var y in b.WitnessStorage)
            {
                if (!this.SameNormalizedRequirement(x.Identity, y.Identity, scope, site))
                {
                    continue;
                }

                if (!ReferenceEquals(x.Implementation, y.Implementation) || !this.SameFunctionWitness(x.Function, y.Function, scope, site))
                {
                    return false;
                }

                found = true;
            }

            if (!found)
            {
                return false;
            }
        }

        foreach (var x in a.PropertyWitnessStorage)
        {
            var found = false;
            foreach (var y in b.PropertyWitnessStorage)
            {
                if (x.Requirement.Kind != y.Requirement.Kind || !this.SameNormalizedRequirement(x.Identity, y.Identity, scope, site))
                {
                    continue;
                }

                if (!this.SamePropertyWitness(x, y, scope, site))
                {
                    return false;
                }

                found = true;
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    // As SameFunctionWitness: the operation's Types and Origins follow from the requirement and the receiver, so they tell no mapping apart.
    private bool SamePropertyWitness(BoundPropertyWitness x, BoundPropertyWitness y, BindingScope scope, QuerySite site)
        => ReferenceEquals(x.Requirement, y.Requirement) && ReferenceEquals(x.Implementation, y.Implementation) && x.Kind == y.Kind && this.SameMemberPath(x.BasePath, y.BasePath, scope, site) && x.ObjectCompatibility == y.ObjectCompatibility &&
            this.SameConformanceType(x.ReceiverType, y.ReceiverType, scope, site) && this.SameConformanceType(x.ImplementationType, y.ImplementationType, scope, site);

    // ReferencesRelate's answer (O-639 (e) A1b; SPEC 8.6.1 (11), 8.9.1 (13a)): One, proven one in the Type head; Apart, never one there;
    // MayMeet, neither. A held reference entry stores it as its proof (Proven, Refuted, Unknown: JudgeHeldFact).
    internal enum ReferenceRelation : byte
    {
        MayMeet,
        One,
        Apart,
    }
}
