// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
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

        var subject = this.Substitute(constraint.Subject, substitution);
        var required = constraint.RequiredType is null ? null : this.Substitute(constraint.RequiredType, substitution);
        var contract = constraint.Contract;
        if (contract?.Type is not null)
        {
            // SPEC 10.8: a Contract argument that holds a slot no evidence binds leaves the clause unresolved, never the callee's own. The
            // declaration's own reference (`R<A>` written in R) is substituted as any reference is (ContractReferenceType, SPEC 8.4.1).
            var substituted = this.Substitute(this.ContractReferenceType(contract), substitution);
            subject = substituted is null && incomplete ? null : subject;
            contract = substituted is null ? contract : this.BoundContractReference(substituted);
        }

        return subject is null || (constraint.RequiredType is not null && required is null) ? this.InternConstraint(new(incomplete ? ConstraintKind.Unresolved : ConstraintKind.Error)) : this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask));
    }

    // R7-C3 (F's C2 rulings 271 (3), 273): a clause list judged at a use reads its declaration's clauses, each a premise of that
    // declaration's environment, through the one consult (AvailableConstraintFact): a failed one is the obligation's Error resting on
    // the declaration's record (JoinOrSettle), which yields to the list's independent obligations (CombineProof's conjunction, DECISIONS
    // R7-M286: `S<i32>.f(1)` over f's `U is Missing`).
    // None at once while nothing failed (premiseFailures, the Failed state's census).
    private PremiseFailure? FailedClauseRead(IsKoto clause, BoundConstraint fact)
        => this.premiseFailures != 0 && clause.Parent is { } declaration && this.scopes.TryGetValue(declaration, out var scope) &&
            scope.Constraints is { } environment && environment.IsFailed(fact) && !this.AvailableConstraintFact(environment, fact, out _)
            ? environment.CauseOf(fact) : null;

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

    // PLAN G2582 (SPEC 15.6.5, 15.3.4, 8.2.3): the node at which a Constraint judgment in `scope` opened at `site` reads each clause it
    // judges, once substituted (RegionValuesAt: CheckConstraints, a formation's clause lists included; ProveConditionalPremises), as every
    // judgment at a use reads its Types: the site's node where it lies in the body the scope judges (BodyOwner of JudgedAt). None
    // at a site without a node (Nested, AfterPass: the enclosing judgment's clause is read), and none at a function's own check (a
    // specialization's included), whose node lies in the enclosing body while its premises may name that body's regions (15.3.4), or in
    // the signature of a function without a body. Access's check of a signature projection, at the function, is such a check: a
    // signature names a region itself (15.3.4). A bodied function's signature nodes pass the test and still read nothing, since no
    // region of its body can be named in its signature.
    private Koto? JudgedUse(BindingScope scope, QuerySite site)
    {
        if (this.regionValues == 0 || site.Node is not { } node)
        {
            return null;
        }

        var inBody = ReferenceEquals(BodyOwner(node), BodyOwner(JudgedAt(scope)));
        Debug.Assert(
            inBody || (scope.Owner is FunctionKoto function && (ReferenceEquals(node, function) || ReferenceEquals(BodyOwner(node), function))),
            "A judgment outside its scope's body is a function's own check: at the function (a specialization's included) or in the signature of one without a body (PLAN G2582).");
        return inBody ? node : null;
    }

    // With `skipUnresolved`, a clause whose judgment needs an unbound slot, and that is not otherwise refuted, is not judged (SPEC 10.8):
    // it contributes Proven, so only the clauses that can be judged decide. Each substituted clause is read at the site's node
    // (JudgedUse), the use whose judgment needs the answer; the clause fact keeps the clause as written (SPEC 8.2.3).
    private ConstraintProof CheckConstraints(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, QuerySite site, BoundType? self = null, bool incomplete = false, bool skipUnresolved = false)
    {
        var binder = substitution.Binder;
        var use = clauses.Count == 0 ? null : this.JudgedUse(scope, site);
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
                    (constraint.Left.BoundSymbol is not { IsGenericInput: true } && constraint.Left.BoundType?.Kind != BoundTypeKind.AssociatedProjection)
                : (bound = this.RolePart(constraint, bound!, RoleColumn.Formed)) is null))
            {
                continue;
            }

            if (bound is null)
            {
                // PLAN G2497's residue (review-f R1): a clause of a document-local function whose pass its step has not begun
                // (UnreachedClause) is a located limit, decided at this read: every reader rests on the clause, whose one Unsupported_Kd
                // Binding.Check's Final prologue publishes once a failing check rested on it (ComponentSite). Any other unbound clause is
                // an Error with no cause.
                if (binder is FunctionKoto callee && this.UnreachedClause(callee, constraint))
                {
                    _ = this.ReadVerdict(ConstraintProof.Error, new ComponentSite(this.neededSites) { Use = constraint }, null);
                }

                result = CombineProof(result, ConstraintProof.Error, true);
                best = FirstAtVerdict(best, new(constraint, null, ConstraintProof.Error, Limit: false) { Order = i });
                continue;
            }

            var substituted = this.SubstituteConstraint(bound, substitution, incomplete);
            var atUse = use is null ? substituted : this.RegionValuesAt(substituted, use);

            // Associated identities also need normalization for calls without a receiver.
            var judged = this.ContractConstraint(atUse, scope, self);
            var unknown = this.ScopeReads.Unknown;
            var limit = this.ScopeReads.Limit;
            this.ScopeReads.Conformance = null; // The R fact is the clause's own proof's (PLAN G1386), taken below: the list hands none on.
            var proof = this.FailedClauseRead(constraint, bound) is { } failed ? this.JoinOrSettle(ConstraintProof.Error, failed, null) : this.ProveConstraint(judged, scope, QuerySite.Nested);
            var conformance = this.ScopeReads.Conformance;
            this.ScopeReads.Conformance = null;
            if (skipUnresolved && proof == ConstraintProof.Unknown && judged.HasUnresolved && !bound.HasUnresolved)
            {
                proof = ConstraintProof.Proven;
                this.ScopeReads.Unknown = unknown; // A clause that is not judged contributes no U fact.
            }
            else if (this.ScopeReads.Unknown is { } fact && !ReferenceEquals(fact, unknown))
            {
                fact.Clause = constraint; // The outermost clause list's stamp is the last (design-r2 Amendment 4).
            }

            var outcome = bound.HasUnresolved && proof == ConstraintProof.Proven ? ConstraintProof.Unknown : proof;
            if (outcome != ConstraintProof.Proven)
            {
                var onLimit = outcome == ConstraintProof.Unknown && this.ScopeReads.Limit is { } read && !ReferenceEquals(read, limit);
                var written = judged;
                if (!ReferenceEquals(atUse, substituted))
                {
                    // The fact's clause as written (SPEC 8.2.3), normalized for a failed clause only: no part of the judgment.
                    var reads = this.ScopeReads;
                    written = this.ContractConstraint(substituted, scope, self);
                    this.ScopeReads = reads;
                }

                best = FirstAtVerdict(best, new(constraint, written, outcome, onLimit) { Conformance = conformance, Order = i });
            }

            result = CombineProof(result, outcome, true);
        }

        var verdict = this.EndProof(result);
        this.LeaveClause(best, result);
        return verdict;
    }

    // SPEC 10.5, 8.3: whether a clause that no unbound slot leaves unresolved is Unknown. Such a proof waits on no argument, so it proves
    // neither applicability nor negation even while a waiting argument is still open. Each clause is read as CheckConstraints reads it.
    private bool ResolvedClauseUnknown(IReadOnlyList<Koto> clauses, in CallSubstitution substitution, BindingScope scope, BoundType? self, QuerySite site)
    {
        var use = this.JudgedUse(scope, site);
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is not IsKoto clause || HirTables.Constraint(clause) is not { HasUnresolved: false } bound)
            {
                continue;
            }

            var substituted = this.SubstituteConstraint(bound, substitution, true);
            substituted = use is null ? substituted : this.RegionValuesAt(substituted, use);
            if (!substituted.HasUnresolved && this.ProveConstraint(this.ContractConstraint(substituted, scope, self), scope, site) == ConstraintProof.Unknown)
            {
                return true;
            }
        }

        return false;
    }
}
