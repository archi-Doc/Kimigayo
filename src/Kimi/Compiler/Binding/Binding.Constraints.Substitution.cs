// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 8.3, 10.5.5, 10.8: a declaration's Constraint clauses under a substitution of its slots, and their judgment.
public sealed partial class Binding
{
    // SPEC 6.2.2, 15.3.1, 9.7.2 (PLAN G425): a declaration's clause at an occurrence of its Type, under the occurrence's Type and Origin
    // arguments in one pass, as StoredType substitutes a Field's Type.
    private BoundConstraint StoredConstraint(BoundConstraint constraint, BoundType owner)
    {
        Span<BoundOrigin> single = [BoundOrigin.Static];
        return this.SubstituteConstraint(constraint, new CallSubstitution(owner.Symbol!.Declaration, (BoundType[])owner.Components, origins: OccurrenceOrigins(owner, single)));
    }

    // A clause under a call's substitution, as its signature is (Substitute; PLAN G707): one pass over the callee's and its declaring
    // Type's slots.
    private BoundConstraint SubstituteConstraint(BoundConstraint constraint, in CallSubstitution substitution, bool incomplete = false)
    {
        if (constraint.Kind == ConstraintKind.Not)
        {
            return this.NegateConstraint(this.SubstituteConstraint(constraint.Left!, substitution, incomplete));
        }

        if (constraint.Kind is ConstraintKind.And or ConstraintKind.Or)
        {
            return this.InternConstraint(new(constraint.Kind, left: this.SubstituteConstraint(constraint.Left!, substitution, incomplete), right: this.SubstituteConstraint(constraint.Right!, substitution, incomplete)));
        }

        if (constraint.Subject is null)
        {
            return constraint;
        }

        // SPEC 10.8, 8.1.1 (PLAN G2793): `s is C` checks the pair's Semantics projection, which needs its binder alone, so while the pair's
        // slot is unbound the binder's source at a trial (its selector evidence, whose outer Semantics fixes `s`) is the subject.
        var subject = this.Substitute(constraint.Subject, substitution) ?? (constraint.Kind == ConstraintKind.Semantics ? substitution.Selector(constraint.Subject) : null);
        var required = constraint.RequiredType is null ? null : this.Substitute(constraint.RequiredType, substitution);
        var contract = constraint.Contract;
        if (contract?.Type is { } written)
        {
            // SPEC 10.8: a Contract argument that holds a slot no evidence binds leaves the clause unresolved, never the callee's own. The
            // declaration's own reference (`R<A>` written in R) is substituted as any reference is (SPEC 8.4.1).
            var substituted = this.Substitute(written, substitution);
            subject = substituted is null && incomplete ? null : subject;
            contract = substituted is null ? contract : this.BoundContractReference(substituted);
        }

        // SPEC 10.8: `F is Callable<S>` keeps its subject and receiver mode while S holds an unbound slot (JudgeConstraintAtom).
        return subject is null || (constraint.RequiredType is not null && required is null && !(incomplete && constraint.Kind == ConstraintKind.Callable)) ? this.InternConstraint(new(incomplete ? ConstraintKind.Unresolved : ConstraintKind.Error)) : this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask));
    }

    // R7-C3 (F's C2 rulings 271 (3), 273): a clause list judged at a use reads its declaration's clauses, each a premise of that
    // declaration's environment, through the one consult (AvailableConstraintFact): a failed one is the obligation's Error resting on
    // the declaration's record (JoinOrSettle), which yields to the list's independent obligations (CombineProof's conjunction, DECISIONS
    // R7-M286: `S<i32>.f(1)` over f's `U is Missing`).
    // None at once while nothing failed (premiseFailures, the Failed state's census).
    private PremiseFailure? FailedClauseRead(IsKoto clause, BoundConstraint fact)
        => this.premiseFailures != 0 && clause.Parent is { } declaration && this.scopes.TryGetValue(declaration, out var scope) &&
            scope.Constraints is { } environment && environment.IsFailed(fact) && !this.AvailableConstraintFact(environment, fact, out _)
            ? environment.FailedPremise : null;

    // R7-C3 (SPEC 8.2.3 "never again at uses", 23.1.2; DECISIONS R7-M63 "its uses rest", R7-M286; G2200f, F rulings 6, 8 and 15): a use
    // whose clause list failed only on failed inputs rests on the failed node the channel's PremiseFailure names, whatever node that is,
    // as its Part (IsDerived's part arm); the record is still written and derived. Only where the list's clause fact (LeaveClause: the
    // first clause at the combined verdict, R > L > U > E) is an Error clause, so every clause that failed read a failed input. An
    // Unknown clause fact keeps the record: an own Unknown decides the conjunction (R7-M286) and is the use's independent failure, which
    // EndProof settles as Error only on the limit a failed clause's consult left in the list; one resting on a limit may rank above an
    // own Unknown. The one use-rest member, called only by the use recorders (JudgeOccurrence). A fact's own check (JudgeFacts over its
    // own environment, a conformance's own check: ChecksOwnSite) never calls it and keeps its record (R7-M63's premise naming an invalid
    // declaration, and a conformance over a Failed premise). A cause naming the judging declaration itself (the occurrence inside its own
    // failed premise, cc-n2) and a use that already failed keep their records. The channel's cause is left to the recorder
    // (RequireConstraint); the clause fact, which no other reader at the use takes, is taken here.
    private void RestUseOnFailedPremise(Koto use, ConstraintProof proof, BindingScope scope)
    {
        if (proof == ConstraintProof.Error && this.failedCause is PremiseFailure { Use: var failed } && !ReferenceEquals(failed, scope.Declaration) &&
            this.RecordedFailure(use) == BindingFailure.None && this.TakeClauseFact(use) is { Outcome: ConstraintProof.Error })
        {
            this.AddPrerequisite(use, failed);
        }
    }

    // With `skipUnresolved`, a clause whose judgment needs an unbound slot, and that is not otherwise refuted, is not judged (SPEC 10.8):
    // it contributes Proven, so only the clauses that can be judged decide.
    private ConstraintProof CheckConstraints(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, QuerySite site, bool incomplete = false, bool skipUnresolved = false)
    {
        var binder = substitution.Binder;
        this.BeginProof(site); // A clause list is one conjunction (DECISIONS BU-22).
        var result = ConstraintProof.Proven;
        ClauseFact? best = null;
        for (var i = 0; i < clauses.Count; i++)
        {
            var constraint = (IsKoto)clauses[i];
            var bound = HirTables.Constraint(constraint);
            // Formation of a Contract reference or a Type occurrence judges a declaration clause's formed part (SPEC 6.1.4, 8.4.3; RolePart): a
            // Contract's reference input conditions, never its implementation requirements, obligations of a conforming Self; a Type
            // declaration's input conditions and specifications, never its closed conditions or conformances, its own obligations. An
            // unbound clause, or one that failed without a subject, has no condition to read: it is judged (as Error) where its subject
            // published a generic input or a projection, unless it is a Contract's `associate` (by its form). Removal condition: BindConstraint
            // keeps the formed subject on those paths (an open PLAN item).
            if (binder is DeclarationContainerKoto && (bound is null or { Kind: ConstraintKind.Error, Subject: null }
                ? (constraint.IsAssociatedConstraint && constraint.Parent is ContractKoto) ||
                    (HirTables.Symbol(constraint.Left) is not { IsGenericInput: true } && HirTables.TypeOf(constraint.Left)?.Kind != BoundTypeKind.AssociatedProjection)
                : (bound = this.RolePart(constraint, bound!, RoleColumn.Formed)) is null))
            {
                continue;
            }

            // Associated identities also need normalization for calls without a receiver.
            var substituted = bound is null ? null : this.ContractConstraint(this.SubstituteConstraint(bound, substitution, incomplete), scope, null);
            var judged = this.JudgeClause(constraint, bound, substituted, scope, skipUnresolved);
            best = FirstAtVerdict(best, judged with { Order = i });
            result = CombineProof(result, judged.Outcome, true);
        }

        var verdict = this.EndProof(result);
        this.LeaveClause(best, result);
        return verdict;
    }

    // SPEC 8.3.2: the one step of a clause list (CheckConstraints; a conditional declaration's conditions, ProveConditionalPremises): what the
    // clause says in `scope`, as the fact the list keeps where it is not Proven (FirstAtVerdict). `written` is its bound Constraint, none
    // for a clause that is not bound, and `substituted` the same under the list's own substitution. The step joins into the list's scope the
    // clause's limit or cause and the list's U fact, and hands on no R fact. `skipUnresolved`: CheckConstraints'.
    private ClauseFact JudgeClause(IsKoto clause, BoundConstraint? written, BoundConstraint? substituted, BindingScope scope, bool skipUnresolved = false)
    {
        if (written is null || substituted is null)
        {
            return new(clause, null, this.UnboundClause(clause), Limit: false);
        }

        var unknown = this.ScopeReads.Unknown;
        this.ScopeReads.Unknown = null; // The clause's own, taken below.
        var limit = this.ScopeReads.Limit;
        this.ScopeReads.Conformance = null; // The R fact is the clause's own proof's (PLAN G1386), taken below: the list hands none on.
        var unbounded = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false; // The clause's own, taken below (ClauseFact.SoFar).
        var proof = this.FailedClauseRead(clause, written) is { } failed ? this.JoinOrSettle(ConstraintProof.Error, failed, null) : this.ProveConstraint(substituted, scope, QuerySite.Nested);
        var soFar = this.readsUnboundedRegion;
        this.readsUnboundedRegion |= unbounded;
        var conformance = this.ScopeReads.Conformance;
        this.ScopeReads.Conformance = null;
        if (skipUnresolved && proof == ConstraintProof.Unknown && substituted.HasUnresolved && !written.HasUnresolved)
        {
            this.ScopeReads.Unknown = unknown; // A clause that is not judged contributes no U fact.
            return new(clause, substituted, ConstraintProof.Proven, Limit: false);
        }

        // SPEC 8.3.3 Limits: the list's U fact is its first that is no comparison's limit, else its first.
        // The clause stamps a copy: every clause that asks one capability reads the same kept fact (CapabilityWork.Fact).
        var own = this.ScopeReads.Unknown is { } fact ? new CallableUnknown(fact.Proposition, fact.Failure) { Clause = clause } : null;
        this.ScopeReads.Unknown = unknown is null || (unknown.OnLimit && own is { OnLimit: false }) ? own : unknown;
        var outcome = written.HasUnresolved && proof == ConstraintProof.Proven ? ConstraintProof.Unknown : proof;
        var onLimit = outcome == ConstraintProof.Unknown && this.ScopeReads.Limit is { } read && !ReferenceEquals(read, limit);
        return new(clause, substituted, outcome, onLimit) { Compared = own is { OnLimit: true }, Conformance = conformance, SoFar = soFar };
    }

    // What a clause list says of a clause that is not bound. A condition of a conditional declaration is not bound yet, since that
    // declaration's failure is read before its list (ReadFailedDeclaration): Unknown. A clause of any other declaration is Error: it
    // failed, or is in binding (a cycle keeps its path, DECISIONS R7-M456). It has no cause but where its function's pass has not begun
    // (UnreachedClause; PLAN G2497's residue, review-f R1): a located limit decided at this read, so every reader rests on the clause,
    // whose one Unsupported_Kd Binding.Check's Final prologue publishes once a failing check rested on it (ComponentSite).
    private ConstraintProof UnboundClause(IsKoto clause)
    {
        if (clause.Parent is SyntaxFormKoto)
        {
            return ConstraintProof.Unknown;
        }

        if (clause.Parent is FunctionKoto callee && this.UnreachedClause(callee, clause))
        {
            _ = this.ReadVerdict(ConstraintProof.Error, new ComponentSite(this.neededSites) { Use = clause }, null);
        }

        return ConstraintProof.Error;
    }

    // SPEC 10.5, 8.3: whether a clause that no unbound slot leaves unresolved is Unknown. Such a proof waits on no argument, so it proves
    // neither applicability nor negation even while a waiting argument is still open. One over a Type with a region that has no value yet is none of these:
    // that argument may bound the region (15.3.6), and the selected call's obligation asks it again (10.1 step 5).
    private bool ResolvedClauseUnknown(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, QuerySite site)
    {
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is not IsKoto clause || HirTables.Constraint(clause) is not { HasUnresolved: false } bound)
            {
                continue;
            }

            var substituted = this.SubstituteConstraint(bound, substitution, true);

            if (!substituted.HasUnresolved && this.ProveConstraint(this.ContractConstraint(substituted, scope, null), scope, site) == ConstraintProof.Unknown && !Waits(substituted))
            {
                return true;
            }
        }

        return false;

        bool Waits(BoundConstraint? of) => of is not null && ((of.Subject is { } subject && this.HasLocalRegion(this.RegionValuesAt(subject, JudgedAt(scope)))) || Waits(of.Left) || Waits(of.Right));
    }
}
