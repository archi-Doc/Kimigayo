// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 8.3, 10.5.5, 10.8: a declaration's Constraint clauses under a substitution of its slots, and their judgment.
public sealed partial class Binding
{
    // A Constraint as RewriteOrigins gives its Types.
    internal BoundConstraint RewriteConstraint(BoundConstraint constraint, OriginDeclaration declaration) => constraint.Kind switch
    {
        ConstraintKind.Not => this.NegateConstraint(this.RewriteConstraint(constraint.Left!, declaration)),
        ConstraintKind.And or ConstraintKind.Or => this.InternConstraint(new(constraint.Kind, left: this.RewriteConstraint(constraint.Left!, declaration), right: this.RewriteConstraint(constraint.Right!, declaration))),
        ConstraintKind.Error => constraint,
        _ when constraint.Subject is null => constraint,
        _ => this.InternConstraint(new(
            constraint.Kind,
            this.RewriteOrigins(constraint.Subject!, declaration),
            constraint.RequiredType is { } required ? this.RewriteOrigins(required, declaration) : null,
            constraint.Contract?.Type is { CarriesAnyOrigin: true } reference ? this.BoundContractReference(this.RewriteOrigins(reference, declaration)) : constraint.Contract,
            constraint.Mask)),
    };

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
    // declaration's environment: a failed one is the obligation's Error resting on the declaration's record (JoinOrSettle), which yields to
    // the list's independent obligations (CombineProof's conjunction, DECISIONS R7-M286: `S<i32>.f(1)` over f's `U is Missing`). It is no
    // limit of the list, as a premise consult's is (AvailableConstraintFact), so another clause's Unknown keeps its own record.
    // A clause that forms a cycle of Contracts is refused as a whole, whatever it says (SPEC 8.3.3; FailRecursive).
    // None at once while nothing failed (premiseFailures, the Failed state's census).
    private PremiseFailure? FailedClauseRead(IsKoto clause, BoundConstraint fact)
        => this.premiseFailures == 0 ? null : this.recursiveClauses.TryGetValue(SourceRef.Written(clause), out var recursive) ? recursive :
            clause.Parent is { } declaration && this.scopes.TryGetValue(declaration, out var scope) &&
                scope.Constraints is { } environment && environment.IsFailed(fact) ? environment.FailedPremise : null;

    // With `skipUnresolved`, a clause whose judgment needs an unbound slot, and that is not otherwise refuted, is not judged (SPEC 10.8):
    // it contributes Proven, so only the clauses that can be judged decide. `only`: the one clause that is asked, where each has a substitution of its own (ApartArgumentProof).
    private ConstraintProof CheckConstraints(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, QuerySite site, bool incomplete = false, bool skipUnresolved = false, int? only = null)
    {
        var binder = substitution.Binder;
        this.BeginProof(site); // A clause list is one conjunction (DECISIONS BU-22).
        var result = ConstraintProof.Proven;
        ClauseFact? best = null;
        for (var i = only ?? 0; i < (only + 1 ?? clauses.Count); i++)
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
            var asked = bound is null ? null : this.ContractConstraint(this.SubstituteConstraint(bound, substitution, incomplete), scope, null);
            var waits = asked is not null && ((skipUnresolved && asked.HasUnresolved && !bound!.HasUnresolved) || (substitution.OpensCallOrigins && this.NamesCallOrigin(bound, binder)));
            var judged = this.JudgeClause(constraint, bound, asked, scope, waits);
            best = FirstAtVerdict(best, judged with { Order = i });
            result = CombineProof(result, judged.Outcome, true);
        }

        var verdict = this.EndProof(result);
        this.LeaveClause(best, result);
        return verdict;
    }

    // SPEC 15.3.7, 15.6.4 step 3: the Constraints of `function` that name one of its call Origins, under the solution that `substitution` holds, as the premises
    // of `scope` prove them: conditions of the contract, asked by each fit of a function value (Owe) and each call of one (Binding.Check). The first that is
    // not proven; none where each is. The judgment that asks keeps its own facts.
    private ReferenceConstraintFailure? ProveCallOriginClauses(FunctionKoto function, in CallSubstitution substitution, BindingScope scope, Koto use)
    {
        var clauses = function.TypeConstraints;
        for (var i = 0; i < clauses.Count; i++)
        {
            if (HirTables.Constraint((IsKoto)clauses[i]) is not { } written || !this.NamesCallOrigin(written, function))
            {
                continue;
            }

            if (this.NamesCallOrigin(written, function, substitution))
            {
                // SPEC 15.3.6: one that nothing bounds has no value, so the clause is Unknown; the atom left in it is no premise's Origin.
                return new((IsKoto)clauses[i], this.SubstituteConstraint(written, substitution), ConstraintProof.Unknown);
            }

            var facts = this.JudgingFacts;
            var nested = this.proofNesting != 0;
            this.ScopeReads.Clause = null;
            this.failedClause = null;
            var proof = this.CheckConstraints(clauses, substitution, scope, nested ? QuerySite.Nested : use, only: i);
            var fact = nested ? this.ScopeReads.Clause : this.failedClause;
            this.JudgingFacts = facts;
            if (proof != ConstraintProof.Proven)
            {
                return ClauseFailure(fact, null) ?? new((IsKoto)clauses[i], this.SubstituteConstraint(written, substitution), proof);
            }
        }

        return null;
    }

    // SPEC 15.3.7: whether a clause that `binder` declares, or a Type that one names (WhereType), names one of its call Origins, a parameter or an input, at
    // its own level; under `given`, one that it gives no image.
    private bool NamesCallOrigin(BoundConstraint? clause, Koto binder, in CallSubstitution given = default)
        => clause is not null && (this.NamesCallOrigin(clause.Subject, binder, given) || this.NamesCallOrigin(clause.RequiredType, binder, given) || this.NamesCallOrigin(clause.Contract?.Type, binder, given) ||
            this.NamesCallOrigin(clause.Left, binder, given) || this.NamesCallOrigin(clause.Right, binder, given));

    private bool NamesCallOrigin(BoundType? type, Koto binder, in CallSubstitution given = default)
        => type is not null && this.LacksImage(type, binder, given.Origins, given.Images, given.Types);

    // SPEC 8.3.2: the one step of a clause list (CheckConstraints; a conditional declaration's conditions, ProveConditionalPremises): what the
    // clause says in `scope`, as the fact the list keeps where it is not Proven (FirstAtVerdict). `written` is its bound Constraint, none
    // for a clause that is not bound, and `substituted` the same under the list's own substitution. The step joins into the list's scope the
    // clause's limit or cause and the list's U fact, and hands on no R fact. `waits`: a clause over what is not solved yet, an unbound slot (SPEC 10.8) or an
    // open call Origin (15.3.7: owed by each fit and each call, ProveCallOriginClauses), is not judged unless it is refuted.
    private ClauseFact JudgeClause(IsKoto clause, BoundConstraint? written, BoundConstraint? substituted, BindingScope scope, bool waits = false)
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
        if (waits && proof == ConstraintProof.Unknown)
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
    // (UnreachedClause; PLAN G2497's residue): a located limit decided at this read, so every reader rests on the clause, whose one
    // Unsupported_Kd Binding.Check's Final prologue publishes once a failing check rested on it (ComponentSite).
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

            if (this.ContractConstraint(this.SubstituteConstraint(bound, substitution, true), scope, null) is { HasUnresolved: false } asked && this.ProveConstraint(asked, scope, site) == ConstraintProof.Unknown && !Waits(asked))
            {
                return true;
            }
        }

        return false;

        bool Waits(BoundConstraint? of) => of is not null && ((of.Subject is { } subject && this.HasLocalRegion(this.RegionValuesAt(subject, JudgedAt(scope)))) || Waits(of.Left) || Waits(of.Right));
    }
}
