// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The Function Type pairs a matching walk is inside (MatchInputOrigins, MatchResultOrigins); empty between walks, which never nest.
    private readonly PairQuantifiers matchedPairs = new(new());

    // SPEC 8.4.2, 8.6.3: the bound Schemas' generic slot kinds, position by position, of two declarations whose generic counts
    // (FnSig.GenericCount) the caller found equal.
    private static bool SameGenericShape(FunctionKoto requirement, FunctionKoto implementation)
    {
        var a = HirTables.Symbol(requirement)!.Schema!;
        var b = HirTables.Symbol(implementation)!.Schema!;
        for (var i = 0; i < a.GenericSlots.Count; i++)
        {
            if (a.GenericSlots[i].Kind != b.GenericSlots[i].Kind)
            {
                return false;
            }
        }

        return true;
    }

    private static bool ExternallyVisible(BindingSymbol symbol)
    {
        for (var current = symbol; current is not null; current = EnclosingAccessDeclaration(current))
        {
            if (current.Declaration is DeclarationContainerKoto { IsRoot: true })
            {
                break;
            }

            if (DeclarationAccess(current) is not (ModifierKind.Public or ModifierKind.Protected or ModifierKind.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 12.7, 23.1.1: a witness whose ObjectCallCompatible status is not computed leaves the verification Unknown; it is the
    // conformance's limit (Unsupported) only when nothing else is unproven.
    private static ConstraintProof UnsupportedProof(BoundConformancePath path, ConstraintProof proof)
    {
        path.Unsupported &= proof == ConstraintProof.Proven;
        return path.Unsupported ? ConstraintProof.Unknown : proof;
    }

    // A function requirement's premises scope on its path, kept with the path (BoundConformancePath.WitnessScopes).
    private static BindingScope WitnessScope(BoundConformancePath path, BoundRequirement identity, FunctionKoto requirement)
    {
        var scopes = path.WitnessScopes ??= new();
        for (var i = 0; i < scopes.Count; i++)
        {
            if (scopes[i].Requirement == identity)
            {
                return scopes[i].Premises;
            }
        }

        var premises = new BindingScope(requirement);
        scopes.Add((identity, premises));
        return premises;
    }

    // SPEC 8.6, 8.3.2 (G1141-B2 W1a): a direct root whose check recorded a part of its clause (a path's Invalid record, the limit record,
    // the eligibility fold, whose verdict may be Refuted or Unknown beside them, R7-M286) fails the clause's own verdict: a later read of
    // any path of the clause answers Error with that record as its evidence (CheckConformance's guard). An Error with no record at the
    // clause (a failed declaration context or source state) is verified again at each read. An inherited path never writes: its clause is
    // its base's.
    private static void FailClause(BoundConformancePath conformance)
    {
        if (conformance.InheritedFrom is null && ReferenceEquals(conformance.RootPath, conformance))
        {
            HirTables.WriteClauseFailed(conformance.Declaration, true);
        }
    }

    // SPEC 8.8.2: a path's conforming Type in its conformance scope, normalized there as both sides of each requirement are (the scope's
    // identity premises included). Every reading of a path's Self (its verification, inherited or declared, its requirement
    // identification and its associated bindings) is this one, so what the path keeps by a requirement (its RequirementMatches) has one
    // Self.
    private BoundType ConformanceSelf(BoundConformancePath path) => this.ContractType(this.SelfType(path.Type), path.Scope);

    // R7-C3 (F's C2 rulings 273, 274, 289-290; SPEC 8.2.3, 8.8.2, 23.1.2): a conformance's verification reads the premises it is judged
    // under, each through the one consult (AvailableConstraintFact), whose read of a failed one is the verification's limit: its
    // Contract's (the Self requirements every conformer meets: ModuleBindingTest's late witness of `associate Item is Source.(Origin).Item`)
    // and its conformance scope's, the declaration D and a conditional's own premises P, by one walk of the chain (C3-1b).
    private PremiseFailure? ConsultsFailedPremise(BindingScope? scope)
    {
        PremiseFailure? failed = null;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { FailedPremises.Count: > 0 } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (environment.IsFailed(fact))
                {
                    // A state read (R7-E5 c1, Rev 2 R2.2 (2), R2.3 (S)): the consult's limit set here without the consult, as the
                    // environment's origin-less cause, so no state read rests on a failed fact's origin.
                    this.ScopeReads.Limit ??= environment.FailedPremise;
                    failed ??= environment.FailedPremise;
                }
            }
        }

        return failed;
    }

    // The failed premise of its Contract that a conformance's check reads, as the cause that the check rests on (SPEC 8.6, 23.1.2; PLAN
    // G3764): the written Type that failed the premise's clause (JudgeOccurrence), whose record the Contract does not hold, else the
    // Contract's own record. No other reader of a failed premise rests on the Type: it may have a failure of its own.
    private PremiseFailure? FailedContractPremise(BindingScope scope)
    {
        var failed = this.ConsultsFailedPremise(scope);
        if (failed?.Use is DeclarationContainerKoto { ConstraintNodes: var clauses } && scope.Constraints is { } environment)
        {
            for (var i = 0; i < clauses.Count; i++)
            {
                if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { } fact && environment.IsFailed(fact) &&
                    (this.failedSignaturePartVisitor ??= new(this)).Find(clause, static (binding, node) => binding.judgedOccurrences.Contains(node) && IsInvalid(node)) is { } type)
                {
                    return scope.FailedCause(type);
                }
            }
        }

        return failed;
    }

    // A path keeps Proven (IsVerified) and Invalid, and a root the limit its completed Unknown rested on (Limit, which the gate reads once
    // the clause has failed: G1585); Unknown and a non-Invalid Error are verified again at each read (its open obligation answers Unknown):
    // on-demand verification (DECISIONS BU-59). The conforming declaration's own check is
    // its published source state. The verification is the path's own judgment, whichever reader asks (its conformance check, an
    // agreement, a resolution's disjunction): its verdict is kept on the path and its records are at the path's use, so every query it
    // asks names conformance.Use (QuerySite; R7-C6 a, F's C8 ruling 22: one site source, not the first reader's). SPEC 8.3.3 Limits,
    // 23.1.1-23.1.2 (C4 rulings 17-19): every exit of the check passes here, its single exit after its own judgment, where the
    // component's one Resource record is written when this conformance's use holds it (DecideAtLimit's decision, read by
    // HoldsInferenceLimit), so the record depends on nothing the check found (an early exit over a failed declaration context included),
    // every Resource binding's use rests on it, and the check's own records stay beside it (one written before the check would fail the
    // declaration it reads and drop them).
    private ConstraintProof VerifyConformance(BoundConformancePath conformance, (ConstraintProof Proof, ICheckCause? Limit)? inheritedProof = null)
    {
        var proof = this.CheckConformance(conformance, inheritedProof);
        this.unreadyReads += proof == ConstraintProof.Unknown || (proof != ConstraintProof.Proven && this.InferenceRequestOpen) ? 1 : 0;
        if (!this.HoldsInferenceLimit(conformance, out var undecided))
        {
            return proof;
        }

        conformance.Invalid = true;
        conformance.Overridden();
        if (undecided)
        {
            this.RecordNumbered(conformance.Use, BindingRequirement.Unsupported, []); // SPEC 23.1.1: the limit's one location
        }
        else
        {
            this.RecordNumbered(conformance.Use, BindingRequirement.AnalysisLimit, [new(ProblemFactKind.Reason, this.FactSite(conformance.Use), (long)AnalysisBound.InferenceStates)]);
        }

        FailClause(conformance);
        return ConstraintProof.Error;
    }

    // The conformance's check (VerifyConformance's): its own judgment, every exit returning its verdict.
    private ConstraintProof CheckConformance(BoundConformancePath conformance, (ConstraintProof Proof, ICheckCause? Limit)? inheritedProof)
    {
        // A limit is the fact of a completed verification; an early or in-progress answer has none (ResolveConformance). Stored only on
        // a change, so a verified frozen path, never Unsupported (FreezeLibrary's UnsettledPath check), is never written (PLAN G949
        // Stage 2 U3).
        if (!this.Verifying(conformance) && conformance.Unsupported)
        {
            conformance.Unsupported = false;
        }

        if (this.InferenceRequestOpen && (conformance.InheritedFrom is null || this.HeldEntryOf(HeldFactKey.Eligibility(conformance)) is null))
        {
            return this.VerdictInRequest(conformance, inheritedProof);
        }

        // SPEC 8.6.2, 8.5.5, 8.3.3 Finality (O-639 (e) A1e, A4-2; DECISIONS R7-M271): an inherited path's eligibility, decided in its phase
        // by this arm, its owner. Until the pass's inferred bindings are stored (inferredBindingsStored, PrepareAssociatedInference's fact),
        // a source's verification would read a binding not yet stored and keep its verdict and record, so the read is its eligibility
        // entry's state (HeldFact: the held state in the open request, else the published answer, else held) or, with no entry, Unknown
        // (EligibilityUnpublished: pending); never a certain verification of its sources. After it, the verification, which reads stored
        // bindings only (no request opens after the store).
        if (conformance.InheritedFrom is not null)
        {
            if (!this.inferredBindingsStored)
            {
                return this.associatedInferenceReady && this.HeldEntryOf(HeldFactKey.Eligibility(conformance)) is { } entry ? this.HeldFact(entry, out _) : ConstraintProof.Unknown;
            }

            return this.VerifyInheritedConformance(conformance);
        }

        return this.CheckDeclaredConformance(conformance, inheritedProof);
    }

    // A declared conformance's own check. In an inference request (VerdictInRequest) it is a view: the same judgment under the open hold,
    // the declaration's source state left to the pass's own check, which records nothing and keeps nothing.
    private ConstraintProof CheckDeclaredConformance(BoundConformancePath conformance, (ConstraintProof Proof, ICheckCause? Limit)? inheritedProof)
    {
        var view = this.InferenceRequestOpen;

        // SPEC 23.1.2 (G1141-B2): the guard reads the check's own verdicts and its owners' facts, never another check's state of the
        // clause or the identity: the path's records, the clause's own verdict (ClauseFailed), TypeHeight's refusal, the clause's Duplicate
        // (one with an earlier clause it collides with has its record; any other is verified), the premises and declaration contexts the check consults, and an
        // inferred binding of the clause on an inline cycle (InlineLayouts, SPEC 6.2).
        PremiseFailure? premise = null;
        if (conformance.Invalid || HirTables.ClauseFailed(conformance.Declaration) || this.HeightRefused(conformance) ||
            this.IsLaterDuplicate(conformance.Declaration) ||
            (this.scopes.TryGetValue(conformance.Contract.Declaration, out var contractScope) && (premise = this.FailedContractPremise(contractScope)) is not null) ||
            this.InvalidDeclarationContext(conformance.Contract.Declaration) || this.InvalidDeclarationContext(conformance.Type.Declaration) ||
            (!this.ChecksOwnSite(conformance.Use) && (premise = this.ConsultsFailedPremise(conformance.Scope.Parent)) is not null) ||
            this.InlineCycleAtClause(conformance.RootPath))
        {
            conformance.IsVerified = false;
            if (conformance.Invalid && (this.HasRest(conformance.Use, RestRole.Part) || this.HasRest(conformance.Use, RestRole.Read)))
            {
                this.failedCause ??= conformance; // A use rests on a conformance that rests on its specification or its proof's evidence.
            }
            else if (conformance.RootPath.Limit is { } limit && !conformance.Identity.Invalid && !conformance.Invalid &&
                !this.InvalidDeclarationContext(conformance.Contract.Declaration) && !this.InvalidDeclarationContext(conformance.Type.Declaration))
            {
                return this.JoinOrSettle(ConstraintProof.Unknown, limit, null); // BU-22's settle (SPEC 8.3.3): the clause's root rested on a limit
            }
            else if (this.RecordedFailure(conformance.RootPath.Use) != BindingRequirement.None)
            {
                this.failedCause ??= conformance.RootPath; // The evidence: the failed root the proof read.
            }
            else if ((this.InvalidDeclarationContextCause(conformance.Contract.Declaration) ?? this.InvalidDeclarationContextCause(conformance.Type.Declaration)) is { } context)
            {
                this.ErrorFrom(context); // The failed declaration the check reads.
            }
            else if (this.IsLaterDuplicate(conformance.Declaration))
            {
                this.ErrorFrom(conformance.Use); // The later clause, whose record is its Duplicate.
            }
            else if (premise is not null)
            {
                this.JoinOrSettle(ConstraintProof.Error, premise, null); // The failed premise the check would assume.
            }

            conformance.Overridden(); // BU-22's settle: a failed clause's Error over its kept limit decided the clause's verdict, once
            return ConstraintProof.Error;
        }

        if (UnresolvedTypeDeclarationContext(conformance.Type.Declaration) || UnresolvedTypeDeclarationContext(conformance.Contract.Declaration))
        {
            conformance.IsVerified = false;
            return ConstraintProof.Unknown; // An early Unknown: every later part reads the unresolved declarations' context.
        }

        if (conformance.IsVerified)
        {
            return ConstraintProof.Proven;
        }

        // SPEC 8.3.3 Recursion at the declaration's own obligation (any instance of the path), keyed by the path in the one table.
        var otherwise = this.RecordedFailure(conformance.RootContract.Declaration) == BindingRequirement.Unsupported || this.ReadsParentsOtherwise(conformance.RootContract, conformance.Type, conformance.Scope);
        conformance.Unsupported |= otherwise;
        if (otherwise || !this.BeginVerification(conformance, out var held))
        {
            return ConstraintProof.Unknown; // An early Unknown: every later part reads the limited clause's parents, or is the open verification's, which this re-entry reads none of.
        }

        this.conformanceChecks++;
        conformance.Stores.Clear();
        var completed = false;
        var recorded = false; // an ancestor path of the clause recorded in this check (FailClause)
        var rests = default((int Rank, ICheckCause? Limit)); // what the parts judged here rest on (Part, JoinPart)
        var refuted = false; // a part judged here answered Refuted, a failed requirement with no record of its own (Part, RecordRefuted)
        try
        {
            var shape = conformance.Contract.Contract!;
            var scope = conformance.Scope;
            var self = this.ConformanceSelf(conformance);
            var declarationProof = view ? ConstraintProof.Proven : this.ReadSourceState(conformance.Type, conformance.Use, out _);

            // R7-N6 (SPEC 8.6, 23.1.2): every own check of the conformance records and folds into the proof, and the walk continues; the
            // identity verdict, which rests on a failed part, comes last. The eligibility check (SPEC 13.3.3) is the first.
            var proof = declarationProof;
            if (!this.ValidArithmeticConformance(conformance, self))
            {
                conformance.Invalid = true;
                proof = CombineProof(proof, ConstraintProof.Error, true);
            }

            if (conformance.Premises is { } premises)
            {
                for (var p = 0; p < premises.Operands.Length; p++)
                {
                    if (premises.Operands[p] is IsKoto clause && HirTables.Constraint(clause) is { } constraint &&
                        this.InaccessibleConstraint(constraint, conformance.Type, conformance.Contract) is { } inaccessible)
                    {
                        if (view)
                        {
                            return ConstraintProof.Error;
                        }

                        // The premise's own record; the conditional's and the conformance use's derive from it (RecordAccessOwner).
                        this.RecordAccess(clause, inaccessible, null);
                        this.RecordAccessOwner(premises.Parent!, clause);
                        proof = CombineProof(proof, Invalid(BindingRequirement.Access, [this.Cause(clause)]), true);
                    }
                }
            }

            if (IntrinsicContract.Of(conformance.Contract.Intrinsic).Judged)
            {
                // SPEC 8.7.1: the capability judgment of `Self is K`; a declared Copy is validated where it opts in.
                var capability = this.RequestCapability(self, conformance.Contract, scope, conformance.Use);
                refuted = capability == ConstraintProof.Refuted;
                var intrinsicProof = CombineProof(proof, capability, true);
                conformance.Completed(intrinsicProof, null);
                if (conformance.Invalid)
                {
                    RecordRefuted();
                    FailClause(conformance);
                }

                return intrinsicProof;
            }

            (IsKoto Clause, Koto? Requirement)? specification = null;
            Koto? failedRequirement = null;
            (Koto Use, BoundRequirement Identity, AssociatedBinding Binding)? limited = null;
            for (var i = 0; i < shape.AssociatedTypes.Count; i++)
            {
                if (!conformance.AssociatedStorage.ContainsKey(shape.AssociatedTypes[i]))
                {
                    if (view && this.HeadBinding(conformance, shape.AssociatedTypes[i]) is { } stored)
                    {
                        conformance.AssociatedStorage[shape.AssociatedTypes[i]] = stored;
                        continue;
                    }

                    if (view)
                    {
                        // SPEC 8.5.5, 8.3.3 Finality (O-639 (e) A1e): the pass stores a path's bindings when its requests end
                        // (PrepareAssociatedInference: the inferred ones and the written ones naming them), so inside a request a missing
                        // one is no failed part yet. An early Unknown: every later part reads the path's bindings; the check after the
                        // requests decides the path and writes its records.
                        return ConstraintProof.Unknown;
                    }

                    var identity = shape.AssociatedTypes[i];
                    if (this.CandidateHole(conformance, identity) is not null)
                    {
                        // SPEC 23.1.2 (R7-N6, F's N6-7): the verdict compares the binding's candidates, and one names a hole of this
                        // conformance with no Type, a failed part it reads directly: it rests on that hole, whose own verdict is this
                        // loop's, at this use (as a limit's at its own use), and adds no record.
                        continue;
                    }

                    if (this.SpecificationPart(conformance, identity) is { } part)
                    {
                        if (this.WrittenBinding(conformance, identity) is { } waiting && this.PendingAssociatedType(waiting) && this.AwaitsValue(waiting))
                        {
                            // SPEC 8.5.5: the clause names a value that is undecided or at a limit, which is no failure of the clause: the Type is the one it writes.
                            conformance.AssociatedStorage[identity] = waiting;
                            continue;
                        }

                        // SPEC 23.1.2: an identity whose explicit specification did not bind is never inferred; its absence rests on
                        // that specification, while every other missing identity still reports.
                        specification ??= (part, identity.Symbol.Declaration);
                        continue;
                    }

                    if (this.HasFailureCauses(identity.Symbol.Declaration))
                    {
                        // SPEC 23.1.2: a requirement that failed in its Contract has no Type to bind; the absence rests on it (G686).
                        failedRequirement ??= identity.Symbol.Declaration;
                        continue;
                    }

                    if (this.InferenceHole(conformance, identity))
                    {
                        var binding = this.AssociatedBindingOf(conformance.RootPath, identity)!;
                        if (this.SettleUndecided(conformance, binding) == ConstraintProof.Unknown)
                        {
                            return ConstraintProof.Unknown; // An early Unknown: whether the hole failed waits.
                        }

                        if (binding.AtLimit)
                        {
                            // SPEC 8.3.3 Limits, 23.1.2 (C4 ruling 17 B2): a Resource binding rests on the component's one record
                            // (DecideAtLimit's); the conformance's own failing hole, if it has one, is its record beside it.
                            limited ??= (binding.ProblemDetail!, identity, binding);
                            continue;
                        }

                        if (binding.Problem is InferenceProblem.Missing or InferenceProblem.Ambiguous)
                        {
                            var problem = binding.Problem == InferenceProblem.Missing ? BindingRequirement.MissingImplementation : BindingRequirement.Ambiguous;
                            proof = CombineProof(proof, Invalid(problem, binding.ProblemDetail is { } tied && this.IsDuplicate(tied) ? [Rel(identity.Symbol.Declaration), this.Cause(tied)] : [Rel(identity.Symbol.Declaration)]), true);
                            continue;
                        }

                        proof = CombineProof(proof, Invalid(BindingRequirement.AssociatedInference, this.InferenceFacts(identity, binding)), true);
                        continue;
                    }

                    proof = CombineProof(proof, Invalid(BindingRequirement.InvalidAssociatedType, [Rel(identity.Symbol.Declaration)]), true);
                    continue;
                }

                // SPEC 9.4.4 (any exposed binding), 9.4.6 (O-639 (e) U3): access judges the binding in the conformance scope, as the
                // selection reads it (ResolveAssociated). CheckConformance's body is a formation read (BeginVerification), so this is
                // FormBinding's Result, the Type the path stored before U3; the stored binding, written in the path's head scope, is not
                // judged here. A binding revisited while it is being formed (state 4) gives no Type and is not judged (SPEC 8.3.3
                // Recursion).
                if (this.ResolveAssociated(conformance, shape.AssociatedTypes[i]).Type is { } resolved &&
                    this.InaccessibleType(resolved, conformance.Type, conformance.Contract) is { } inaccessible)
                {
                    // SPEC 9.4.4 (any exposed binding), 9.4.6: the use is located, the declaration related; the binding is the Container's
                    // specification or an inferred one, outside the use's syntax, so no part (RecordAccess' rule).
                    proof = CombineProof(proof, Invalid(BindingRequirement.Access, [this.AccessFact(inaccessible)]), true);
                }
            }

            // SPEC 8.3.2, 8.3.3 Limits and Finality, 8.6.1 (PLAN G207, DECISIONS BU-22; R7-C5 r3 as amended by R7-M258): the path's
            // ancestors' verifications and its own parts are one judgment at its use, one proof scope every part's scope nests in, closed
            // after the failed-premise consult; a part's limit (L) settles at that close, where the answer is no longer combined, so an
            // exact refutation in one part decides over another's L, an ancestor's included, and the root's kept limit (Completed) is
            // its ancestors' too. The source state is read before it as a settled answer; a path to a judged intrinsic Contract returns
            // before it.
            this.BeginProof(conformance.Use);
            if (inheritedProof is { } inherited)
            {
                this.ScopeReads.Limit = inherited.Limit; // Its own ancestors', verified before it.
                proof = this.JoinPart(proof, inherited.Proof, ref rests);
            }
            else if (shape.Ancestors.Count != 0)
            {
                var ancestorProofs = this.conformanceProofScratch.Rent(shape.Ancestors.Count);
                try
                {
                    for (var i = 0; i < shape.Ancestors.Count; i++)
                    {
                        var ancestor = shape.Ancestors[i];
                        var prerequisites = ConstraintProof.Proven;
                        // These candidates are Contract identities, so membership in Seen
                        // denotes an ancestor; member identities cannot match them.
                        for (var p = 0; p < i; p++)
                        {
                            if (ancestor.Contract!.Seen.Contains(shape.Ancestors[p]))
                            {
                                prerequisites = CombineProof(prerequisites, ancestorProofs[p], true);
                            }
                        }

                        var ancestorPath = this.impls.Path(conformance.Type, ancestor, conformance.Declaration, conformance.RootContract);
                        ancestorProofs[i] = this.VerifyConformance(ancestorPath, (prerequisites, rests.Limit));
                        this.FailAncestorLimit(ancestor, ancestorProofs[i], this.ScopeReads.Limit);
                        recorded |= ancestorPath.Invalid;
                        proof = Part(proof, ancestorProofs[i]);
                    }
                }
                finally
                {
                    this.conformanceProofScratch.Return(ancestorProofs, clearArray: false);
                }
            }

            for (var i = 0; i < shape.ClauseStorage.Count; i++)
            {
                if (HirTables.Constraint(shape.ClauseStorage[i]) is not { } constraint)
                {
                    // SPEC 8.3.1, 23.1.2 (R7-C2e2 e2-5b R2.1): an unbound clause supplies no evidence and no later part reads it, so every
                    // other part is judged and a later Refuted is independent.
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                    continue;
                }

                var associated = this.AssociatedIdentity(HirTables.TypeOf(shape.ClauseStorage[i].Left), shape.Symbol);
                var clauseScope = this.AssociatedFormationScope(conformance, associated, scope);
                proof = Part(proof, this.ProveRequirement(constraint, clauseScope, self, this.ReferenceAt(conformance), conformance.Use));
            }

            // The clauses of the path's own block, one that did not bind and may name any of its bindings included, then the Type's.
            var container = (DeclarationContainerKoto)conformance.Type.Declaration;
            IReadOnlyList<Koto> own = conformance.Declaration.Parent is SyntaxFormKoto syntax && TryConditionalBlock(syntax, out var block) ? block.Items : [];
            for (var i = 0; i < own.Count + container.Members.Count; i++)
            {
                if ((i < own.Count ? own[i] : container.Members[i - own.Count]) is not IsKoto { IsAssociatedConstraint: true } clause)
                {
                    continue;
                }

                var named = this.Specified(conformance, clause, out var waiting);
                if (HirTables.State(clause) == BindingState.Invalid && (i < own.Count || named is not null))
                {
                    specification ??= (clause, i < own.Count ? null : named!.Value.Symbol.Declaration);
                }
                else if (named is { } identity)
                {
                    var clauseScope = this.AssociatedFormationScope(conformance, identity, scope);
                    proof = Part(proof, this.ProveSpecification(HirTables.Constraint(clause)!, clauseScope, self, this.SpecifiedBinding(conformance, identity), conformance.Use));
                }
                else if (waiting)
                {
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                }
            }

            var witnessed = true; // Whether each ancestor gave its witnesses: one that gave none has its own verdict in the fold.
            for (var i = 0; i < shape.Requirements.Count; i++)
            {
                var identity = shape.Requirements[i];
                var requirement = identity.Symbol;
                if (!shape.Declares(identity))
                {
                    var ancestor = this.impls.Path(conformance.Type, identity.Contract, conformance.Declaration, conformance.RootContract);
                    witnessed &= this.CopyRequirementWitness(ancestor, conformance, identity);
                    continue;
                }

                if (requirement.Property is { } property)
                {
                    var propertyProof = this.VerifyPropertyRequirement(conformance, property, self, scope);
                    if (propertyProof == ConstraintProof.Refuted)
                    {
                        proof = CombineProof(proof, Invalid(BindingRequirement.IncompatibleImplementation, [Rel(requirement.Declaration)]), true);
                        continue;
                    }

                    proof = Part(proof, propertyProof);
                    continue;
                }

                if (requirement.Declaration is not FunctionKoto function)
                {
                    proof = CombineProof(proof, ConstraintProof.Unknown, true); // No function to match: no evidence; the other requirements are judged.
                    continue;
                }

                var match = this.IdentifyRequirement(conformance, identity);
                if (match.State == RequirementMatchState.Ambiguous)
                {
                    proof = CombineProof(proof, Invalid(BindingRequirement.Ambiguous, [Rel(function)]), true);
                    continue;
                }

                if (match.State is RequirementMatchState.Pending or RequirementMatchState.Unknown or RequirementMatchState.Failed)
                {
                    // No candidate decided (a held part's included): no compatibility.
                    proof = Part(proof, match.State == RequirementMatchState.Failed ? ConstraintProof.Error : ConstraintProof.Unknown);
                    continue;
                }

                if (match.State == RequirementMatchState.Missing)
                {
                    proof = CombineProof(proof, Invalid(BindingRequirement.MissingImplementation, [Rel(function)]), true);
                    continue;
                }

                var selected = match.Member!;
                var selection = match.Selection;
                var (compatibility, bound, failure) = this.CompatibleRequirement(conformance, function, (FunctionKoto)selected.Declaration, self, scope, selection);
                if (compatibility == ConstraintProof.Error)
                {
                    // SPEC 8.3.3 Limits, 23.1.2: it rests on what failed, a value at a limit too, which the clause's own verdict names; another
                    // requirement that is unproven or refuted decides that verdict (R7-M286), so no record of this one may stand for it.
                    proof = Part(proof, compatibility);
                    continue;
                }

                if (compatibility == ConstraintProof.Refuted)
                {
                    // SPEC 8.11.4: an implementation's bounded Callable clause the requirement's premises do not declare (Related, role 0)
                    // and the requirement (role 1); the requirement and the Origin condition that fails (SPEC 15.3.7); any other names the requirement alone.
                    ProblemFact[] facts = bound is not null ? [new(ProblemFactKind.Related, this.FactSite(bound), 0), Rel(function)]
                        : failure.IsCondition ? [Rel(function), this.OriginFact(conformance.Use, new(null, this.ContractFact(conformance.Use, failure, conformance.Use)))]
                        : [Rel(function)];
                    var incompatible = Invalid(BindingRequirement.IncompatibleImplementation, facts);
                    proof = CombineProof(proof, incompatible, true);
                    continue;
                }

                proof = Part(proof, compatibility);
                var witness = new BoundWitness(identity, selected, this.FunctionWitness(conformance, identity));
                conformance.WitnessStorage.Add(witness);
                conformance.WitnessMap.Add(identity, witness);
            }

            // The identity verdict (SPEC 23.1.2): a missing identity rests on its first failed part, and the rest's problem names that
            // part (a Cause, never shown).
            if (limited is { } limit)
            {
                if (ReferenceEquals(limit.Use, conformance.Use))
                {
                    // Its use holds the component's one record (VerifyConformance writes it).
                    proof = CombineProof(proof, ConstraintProof.Error, true);
                }
                else
                {
                    this.AddPendingPrerequisite(conformance.Use, limit.Use); // a pending part: its state is read at publication
                    this.InferenceFacts(limit.Identity, limit.Binding);
                    this.inferenceFacts.Add(this.Cause(limit.Use));
                    var rested = Invalid(BindingRequirement.AssociatedInference, CollectionsMarshal.AsSpan(this.inferenceFacts));
                    proof = proof == ConstraintProof.Refuted ? proof : rested; // A part left Unknown reads the identity, which the record decides.
                }
            }
            else if (specification is { } specified)
            {
                proof = CombineProof(proof, RestOnSpecification(specified.Clause, specified.Requirement), true);
            }
            else if (failedRequirement is not null)
            {
                this.Rest(conformance.Use, RestRole.Part, failedRequirement);
                proof = CombineProof(proof, Invalid(BindingRequirement.InvalidAssociatedType, [this.Cause(failedRequirement)]), true);
            }

            this.ScopeReads.Limit = rests.Limit;
            proof = proof == ConstraintProof.Proven && !witnessed ? ConstraintProof.Unknown : proof; // No evidence withholds a Proven (CombineProof).
            proof = UnsupportedProof(conformance, proof);
            // R7-C3 C3-1b (F's C2 rulings 289-290, R1; SPEC 8.2.3, 23.1.2): in the conformance's own check every check ran and its own
            // Refuted, Error or Unknown verdict keeps its record; a verdict otherwise Proven rests on the conforming scope's Failed
            // premise: the premise leaves it open, and the consult's read is the verification scope's limit, so the verification scope's
            // close rests the Unknown on that premise's record: unverified, and the conformance clause keeps dev's record, a kept
            // dependent (F's C2 ruling 294, DECISIONS Q13). Every other reader rested at the first branch.
            if (proof == ConstraintProof.Proven && this.ConsultsFailedPremise(conformance.Scope.Parent) is not null)
            {
                proof = ConstraintProof.Unknown;
            }

            var kept = proof == ConstraintProof.Unknown ? this.ScopeReads.Limit : null; // the verdict's limit, read before the closer pops its slot
            proof = this.EndProof(proof);
            conformance.Completed(proof, kept);
            if (!view && (conformance.Invalid || recorded))
            {
                RecordRefuted();
                FailClause(conformance);
            }

            completed = true;
            return proof;
        }
        finally
        {
            this.EndVerification(conformance, held);
            conformance.Unsupported &= completed; // An interrupted verification records no limit.
            this.conformanceChecks--;
        }

        // The conformance's problem at its use (SPEC 8.6, 23.1.2): its own record beside any other of the use, an inference hole's and an
        // undeclared Callable bound's with their facts, an own check's with its requirement (Rel), a rest's with its part (Cause). Numbered (RecordNumbered): a refinement's ancestor
        // path checks its own requirements at the same use before the child checks its own, so two failed requirements of one code
        // (two IncompatibleImplementation problems, a premise's and another's) are two problems; an equal one is its first's. The
        // verdict's cause is this use, so the clause's own verdict record is none (RequireConstraint's same-node input).
        ConstraintProof Invalid(BindingRequirement failure, ReadOnlySpan<ProblemFact> facts)
        {
            if (view)
            {
                return ConstraintProof.Error;
            }

            conformance.Invalid = true;
            this.RecordNumbered(conformance.Use, failure, facts);
            return this.JoinOrSettle(ConstraintProof.Error, conformance, null);
        }

        // A part's verdict folded into the check's (JoinPart); a Refuted one is noted for RecordRefuted.
        ConstraintProof Part(ConstraintProof verdict, ConstraintProof part)
        {
            refuted |= part == ConstraintProof.Refuted;
            return this.JoinPart(verdict, part, ref rests);
        }

        // SPEC 8.6.1, 23.1.2 (O-639 (e) S1 C1): a check that recorded a part of its clause records, beside it, the parts that answered Refuted (an
        // intrinsic ancestor such as Copy, SPEC 8.7.1; a Contract clause or a specification, 8.5.1), each an independent failed requirement: the
        // clause's verdict record they would have had (RequireConstraint's Refuted arm: the one mapping and the constraint record's inputs), since the
        // guard of ValidateConformances' run reads the failed clause. Fact-less, so they are one record at the use, as that verdict record
        // grouped them. A check that recorded nothing leaves them to its verdict, as before. The gate is a local patch (AGENTS), kept until
        // PLAN G1842 (rule W improvement (1)): the check records every failed part with its proposition, ungated, and the
        // clause's verdict record is retired for conformance clauses.
        void RecordRefuted()
        {
            if (refuted)
            {
                var failure = ConstraintFailureOf(ConstraintProof.Refuted);
                this.RecordNumbered(conformance.Use, failure, []);
            }
        }

        // SPEC 23.1.2: the conformance rests on a specification that did not bind or failed. It may fail only later, as its formation
        // at the Definition deadline, or fail in its specified Type alone (PLAN G1405), so both are causes whatever their states are now, read
        // at publication; the failure is derived only when one of them has failed (IsDerived). Where nothing it reads failed (SPEC 8.5.1: the specified Type does not
        // satisfy the requirement), the record is the conformance's own: the requirement (Related, role 1) and the clause (role 0).
        ConstraintProof RestOnSpecification(IsKoto clause, Koto? requirement)
        {
            if (view)
            {
                return ConstraintProof.Error;
            }

            this.Rest(conformance.Use, RestRole.Part, clause);
            Span<ProblemFact> facts = [default, default, this.Cause(clause), clause.Right is { } type ? this.Cause(type) : default];
            if (requirement is not null)
            {
                (facts[0], facts[1]) = (Rel(requirement), new(ProblemFactKind.Related, this.FactSite(clause), 0));
            }

            return Invalid(BindingRequirement.InvalidAssociatedType, facts[(requirement is null ? 2 : 0)..(clause.Right is null ? 3 : 4)]);
        }

        // The requirement an own check failed (Related, role 1), so each failed requirement is its own record (RecordNumbered).
        ProblemFact Rel(Koto requirement) => new(ProblemFactKind.Related, this.FactSite(requirement), 1);
    }

    // Whether the conformance's use holds its component's one inference-limit record (DecideAtLimit: a Resource binding's ProblemDetail;
    // DecideHeldAtLimit: an inherited path's eligibility entry's LimitUse, O-639 (e) A1e, as RecordAgreementLimit's), the published
    // fields read first, since every exit of a check asks it; a Contract without a shape has no hole. `undecided`: the record is the
    // implementation's limit, for a hole whose evidence the inference could not judge (SettleUndecided), not the analysis limit's.
    private bool HoldsInferenceLimit(BoundConformancePath conformance, out bool undecided)
    {
        undecided = false;
        if (conformance.Contract.Contract is not { } shape)
        {
            return false;
        }

        if (conformance.InheritedFrom is not null && this.associatedInferenceReady &&
            this.HeldEntryOf(HeldFactKey.Eligibility(conformance)) is { LimitUse: { } use } && ReferenceEquals(use, conformance.Use))
        {
            return true;
        }

        for (var i = 0; i < shape.AssociatedTypes.Count; i++)
        {
            if (this.AssociatedBindingOf(conformance.RootPath, shape.AssociatedTypes[i]) is { AtLimit: true } binding &&
                ReferenceEquals(binding.ProblemDetail, conformance.Use) && this.InferenceHole(conformance, shape.AssociatedTypes[i]))
            {
                undecided = binding.Problem == InferenceProblem.Undecided;
                return true;
            }
        }

        return false;
    }

    // SPEC 8.6.1, 8.3.3 Limits, 23.1.2 (PLAN G207 (b), R7-M258): an ancestor conformance verified inside its refinement's scope is also
    // its own judgment at the clause, one record per judgment: where its answer is a verdict (the pass decides, conformancesDecided, E3e
    // ruling 20, and the refinement's scope is a judgment's own verdict scope, OwnVerdictScope: not inside a source-state publication's
    // rounds, a capability work or a candidate trial, where the limit joins the combined answer as every limit does) and that answer is
    // the limit (`answer` Unknown: an L read inside the scope), it fails on the limit its own verification rested on (`own`),
    // whatever the refinement's answer (FailOnLimit). Each program path its own records did not fail is verified again at
    // its own judgment in ValidateConformances (JudgeConformancePath), a Refuted or Unknown path being kept by none; one whose own check failed
    // where it was first verified (VerifyConformances, or a nested read in ValidateConformances) is not, so its ancestors' limits get no
    // judgment there (PLAN G207 (b)). A Refuted or Error answer rests on no limit (a limit its reads met beside it is no judgment's),
    // and Proven on none. A judged intrinsic ancestor is no such judgment: its conformance is the capability judgment
    // (SPEC 8.7.1; DECISIONS BU-152), whose limit joins the refinement's as every capability work's does.
    private void FailAncestorLimit(BindingSymbol ancestor, ConstraintProof answer, ICheckCause? own)
    {
        if (answer == ConstraintProof.Unknown && own is not null && this.conformancesDecided && this.OwnVerdictScope &&
            !IntrinsicContract.Of(ancestor.Intrinsic).Judged)
        {
            this.FailOnLimit(own);
        }
    }

    // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-3b Revision 4): a requirement's evidence, that the specified Types meet a Contract clause (or a
    // specification's obligation): one answer holding pending the obligations open when it began (BeginEvidence), so a part of the
    // specified Types whose route depends on one stays the projection there (HeldPending) and only a judgment reading that part reads it
    // pending; Unknown when the answer depends on one (it supplies none). The clause is instantiated for the conforming Type inside it, a
    // Contract's at the conformance's `reference` (RequirementPart's rule; null for a specification's own conjunct).
    private ConstraintProof ProveRequirement(BoundConstraint written, BindingScope scope, BoundType self, BindingSymbol? reference, QuerySite site)
    {
        var mark = this.BeginEvidence();
        var verdict = ConstraintProof.Unknown;
        try
        {
            verdict = this.ProveConstraint(this.ContractConstraint(written, scope, self, reference: reference), scope, site);
        }
        finally
        {
            verdict = this.EndEvidence(mark, verdict, out _);
        }

        return verdict;
    }

    // SPEC 8.5.1, 8.6.1 (PLAN G3161): the associated Type of `path` that `clause` of the conforming Type specifies, or null: the path's verification proves the clause whole
    // (ProveSpecification) and the path's column holds what that evidence needs (AddClauseParts).
    // SPEC 8.3.3 Finality (O-639 (e) A1b): a held clause is the specification, and the obligation, of the bindings its grouping names (HeldNames; ResolveAssociated's held arm),
    // never of its bind-time projection's identity alone; while its grouping waits (`waiting`) the check is Unknown, verified again at its next read.
    // SPEC 8.6.1, 8.6.2 (PLAN G3588): a line of an heir is one of the conformance that the heir declares, else of the one that it inherits: an inherited path answers where no declared
    // one of the Type does or waits, asked by the same relation, since two references are one once proven identical, whatever their symbols.
    private BoundRequirement? Specified(BoundConformancePath path, IsKoto clause, out bool waiting)
    {
        waiting = false;
        if (!clause.IsAssociatedConstraint || HirTables.Constraint(clause) is null || this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is not { } identity ||
            !(this.HeldClauseOf(path.Type, clause) is { } held ? this.HeldNames(held, path, out waiting) : this.IsPathAssociated(path, identity)))
        {
            return null;
        }

        var conformances = path.InheritedFrom is null ? null : this.impls.OfType(path.Type);
        for (var i = 0; i < conformances?.Count; i++)
        {
            foreach (var declared in this.impls.PathsOf(conformances[i]))
            {
                if (declared.InheritedFrom is null && (this.Specified(declared, clause, out waiting) is not null || waiting))
                {
                    return null;
                }
            }
        }

        return identity;
    }

    // SPEC 8.5.1, 8.6.3: a conforming Type's specification clause, by conjunction elimination (8.3.2). The identity atom the binding is
    // formed from (`binding`, its first candidate) is the binding itself, a formation read (the Types it names are formed where written,
    // after the conformance holds); every other conjunct is an obligation of the conformance, a requirement's evidence: a further identity
    // atom (its consequence, an identity between Types, is checked and never assumed) or any other conjunct. One proof, as the clause's.
    private ConstraintProof ProveSpecification(BoundConstraint written, BindingScope scope, BoundType self, BoundType? binding, QuerySite site)
    {
        this.BeginProof(site);
        return this.EndProof(Conjunct(written));

        ConstraintProof Conjunct(BoundConstraint conjunct)
            => conjunct.Kind switch
            {
                ConstraintKind.And => CombineProof(Conjunct(conjunct.Left!), Conjunct(conjunct.Right!), true),
                ConstraintKind.TypeIdentity when ReferenceEquals(conjunct.RequiredType, binding) => this.ProveConstraint(this.ContractConstraint(conjunct, scope, self), scope, QuerySite.Nested),
                _ => this.ProveRequirement(conjunct, scope, self, null, site),
            };
    }

    // SPEC 8.6.3, 8.5.5, 8.3.3 Finality (R7-C2e2 e2-5b): whether `implementation` is `requirement`'s candidate at `path` (its
    // identification), one evidence (BeginEvidence): Refuted where the generic shape, a parameter's role or name, or a parameter's Type
    // (SignatureRelation: identity first, an undecided projection Unknown, so a mismatched sibling still refutes) differs; Unknown where a
    // parameter's Type is not bound yet or reads an undecided part, with `held` when it depends on an obligation the evidence holds pending
    // (EndEvidence: a held part); Error where one of the two failed, resting on it; else Proven. The parameters are conjoined (CombineProof), and the first Refuted answers. Read in the
    // conformance scope (path.Scope) at the conformance's use (path.Use, 8.5.5's site). Its caller binds the candidate's header first
    // (BindHeader, a formation read).
    private ConstraintProof MatchesRequirement(FunctionKoto requirement, FunctionKoto implementation, BoundType self, BoundConformancePath path, MemberSelection selection, out bool held)
    {
        var mark = this.BeginEvidence();
        var verdict = ConstraintProof.Unknown;
        try
        {
            verdict = Identify();
        }
        finally
        {
            verdict = this.EndEvidence(mark, verdict, out held);
        }

        return verdict;

        ConstraintProof Identify()
        {
            var demanded = new FnSig(requirement);
            var declared = new FnSig(implementation);
            if (implementation.IsSpecialization || demanded.GenericCount != declared.GenericCount || !SameGenericShape(requirement, implementation) || demanded.InputCount != declared.InputCount)
            {
                return ConstraintProof.Refuted;
            }

            // SPEC 8.6.3, 9.1 (DECISIONS Q101): the two whole Signatures, as each declaration reads its own pair layers, else as written.
            return Inputs(demanded, declared) is var read && (read == ConstraintProof.Proven || this.SignaturesAsWritten(requirement, implementation) is not var (x, y)) ? read
                : CombineProof(read, Inputs(x, y), false);
        }

        ConstraintProof Inputs(FnSig demanded, FnSig declared)
        {
            var scope = path.Scope;
            var proof = ConstraintProof.Proven;
            for (var i = 0; i < demanded.InputCount; i++)
            {
                var a = requirement.Parameters[i];
                var b = implementation.Parameters[i];
                if ((a.InternalName == "self") != (b.InternalName == "self") || a.ExternalName != b.ExternalName)
                {
                    return ConstraintProof.Refuted;
                }

                // Both inputs as written, formed under the frozen premises (SPEC 8.5.5; design R3.3.2 B1, CC-62: reqfi's identification).
                var (demand, given) = (this.WrittenSignaturePart(demanded, i), this.WrittenSignaturePart(declared, i));
                if (demand is not { } required || given is not { } actual)
                {
                    proof = CombineProof(proof, this.UnreadPart((demand is null ? a : b).Type), true);
                    continue;
                }

                required = this.RequirementPart(required, path, scope, self);
                if (i == demanded.ReceiverIndex && selection.Path is not null)
                {
                    required = this.ProjectRequirementReceiver(required, self, selection.DeclaringType)!;
                    if (required is null)
                    {
                        return ConstraintProof.Refuted;
                    }
                }

                actual = this.MemberType(actual, selection.DeclaringType)!;
                if (actual is null)
                {
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                    continue;
                }

                actual = this.ContractType(actual, scope);
                proof = CombineProof(proof, this.SignatureRelation(required, actual, demanded.Binder, declared.Binder, scope, path.Use), true);
                if (proof == ConstraintProof.Refuted)
                {
                    return proof;
                }
            }

            return proof;
        }
    }

    // SPEC 8.3.3 Limits, 23.1.2: what a comparison answers for a part whose written Type `syntax` gave none: an Unknown resting on the
    // limit that left it so, or an Error resting on its failure, which yields to what the use or the clause does not prove itself
    // (CombineProof); an Unknown alone where it has no record yet.
    private ConstraintProof UnreadPart(Koto? syntax)
        => (this.Combined ? this.FailedStoredType(syntax, null) : null) is not { } failed ? ConstraintProof.Unknown
            : this.LimitRecord(failed) ? this.JoinOrSettle(ConstraintProof.Unknown, this.ConstraintScope(failed).FailedCause(failed), null) : this.ErrorFrom(failed);

    // SPEC 8.3.1, 23.1.2: a requirement or an implementation whose declaration failed supplies no evidence, a function's or an accessor's
    // alike: an Error that rests on it (ReadFailedDeclaration). The two are compared all the same, since a Signature that does not fit is a failure of its own.
    private ConstraintProof FailedDeclarations(FnSig requirement, FnSig implementation)
        => this.InvalidDeclarationContext(requirement.Binder) || this.InvalidDeclarationContext(implementation.Binder) ? ConstraintProof.Error : ConstraintProof.Proven;

    // An implementation's compatibility with a requirement, and with a Refuted verdict the first of the implementation's bounded Callable
    // clauses its requirement's premises refute (SPEC 8.11.4; an Unknown effect answer is the limit's, 8.3.3), or else the condition that its
    // comparison fails, both values the verdict carries: a return without a verdict carries none.
    private (ConstraintProof Proof, IsKoto? Bound, ComparisonFailure Failure) CompatibleRequirement(BoundConformancePath conformance, FunctionKoto requirement, FunctionKoto implementation, BoundType self, BindingScope scope, MemberSelection selection)
    {
        // As a Property's (VerifyPropertyRequirement): a header that waited for a value while it was bound or identified completes here.
        // What a header read is no cause of this verdict.
        var (error, failed) = (this.ScopeReads.Error, this.failedCause);
        this.BindHeader(HirTables.Symbol(requirement)!);
        this.BindHeader(HirTables.Symbol(implementation)!);
        (this.ScopeReads.Error, this.failedCause) = (error, failed);
        if (((implementation.Modifier & ModifierKind.Unsafe) != 0 && (requirement.Modifier & ModifierKind.Unsafe) == 0) || !this.ConformanceAccessible(conformance, implementation))
        {
            return (ConstraintProof.Refuted, null, default); // SPEC 8.6.3: the implementation's own fault, whatever a value is that its header names.
        }

        var identity = new BoundRequirement(HirTables.Symbol(requirement)!, conformance.Contract);
        var premises = WitnessScope(conformance, identity, requirement);
        premises.Reset();
        premises.Parent = scope;
        premises.Requirement = this.scopes[requirement];
        var environment = premises.Constraints ??= new();
        var arguments = this.typeScratch.Rent(requirement.GenericArguments.Count);
        var origins = this.originScratch.Rent(implementation.Origins.Count);
        var inputs = this.originScratch.Rent(InputOriginCount(implementation));
        Array.Clear(origins, 0, implementation.Origins.Count);
        Array.Clear(inputs, 0, InputOriginCount(implementation));
        var mark = this.BeginEvidence();
        var proof = this.FailedDeclarations(new(requirement), new(implementation)); // The first part of the conjunction.
        var rests = default((int Rank, ICheckCause? Limit));
        var outer = this.SetAsideLimit(); // An enclosing conjunction's (VerifyInheritedConformance), joined at the end.
        IsKoto? bound = null;
        var failure = default(ComparisonFailure);
        try
        {
            for (var i = 0; i < requirement.TypeConstraints.Count; i++)
            {
                if (HirTables.Constraint((IsKoto)requirement.TypeConstraints[i]) is not { } constraint)
                {
                    // SPEC 8.3.1, 23.1.2 (R7-C2e2 e2-5b R2.1): an unbound premise supplies no evidence; the obligations below are judged.
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                    continue;
                }

                var instance = this.ContractConstraint(constraint, premises, self, reference: this.ReferenceAt(conformance));
                this.AddConstraintFact(environment, instance);
                if (!ReferenceEquals(instance, constraint))
                {
                    environment.AddStatement(instance, requirement, constraint); // at Self (SPEC 8.11.4); an unchanged one is in place
                }
            }

            this.ExpandScopeContractPremises(premises);

            for (var i = 0; i < requirement.GenericArguments.Count; i++)
            {
                var required = arguments[i] = HirTables.Symbol(requirement)!.Schema!.GenericSlots[i].Symbol.WholeType!;
                if (TryPairLayer(required, out _, out _) && this.HeadOf(required, premises) is { } head)
                {
                    // SPEC 8.2.3, 8.6.3: the two slots are one here, so what the requirement leaves to its binder is what the implementation's has in the comparison too.
                    var given = HirTables.Symbol(implementation)!.Schema!.GenericSlots[i].Symbol.WholeType;
                    this.AddConstraintFact(environment, this.InternConstraint(new(ConstraintKind.Semantics, given, mask: head.ToMask())));
                }
            }

            // SPEC 15.3.7: the implementation's Origins are solved first (CompareCallableContracts), and its clauses are read under the
            // one substitution its signature is (PLAN G700, G707); when the result names an identity no Type fills (below), none is
            // solved and the clauses read the implementation's own.
            proof = this.JoinPart(proof, this.ProveMemberConditions(HirTables.Symbol(implementation)!, selection.DeclaringType, premises, conformance.Use), ref rests);

            // SPEC 23.1.2 (R7-N6, t-k10): a result naming an identity of the conformance that no Type fills is compared with nothing; the
            // comparison rests on that identity, whose verdict is the conformance's own (TypeHole, as CandidateHole's reads a candidate).
            var demanded = new FnSig(requirement);
            var compared = this.WrittenSignaturePart(demanded, demanded.InputCount) is { } result && this.TypeHole(conformance, this.RequirementPart(result, conformance, premises, self)) is not null
                ? OwedContract.Rests
                : this.CompareCallableContracts(demanded, new(implementation), premises, conformance, self, selection.DeclaringType, arguments, origins, inputs, selection.Path);
            proof = this.JoinPart(proof, compared.Proof, ref rests);
            failure = compared.Failure;
            var substitution = SubstitutionOf(implementation, selection.DeclaringType, arguments.AsSpan(0, requirement.GenericArguments.Count), default, origins, inputs);
            for (var i = 0; i < implementation.TypeConstraints.Count; i++)
            {
                var clause = (IsKoto)implementation.TypeConstraints[i];
                if (HirTables.Constraint(clause) is not { } constraint)
                {
                    proof = CombineProof(proof, ConstraintProof.Unknown, true); // An unbound clause: no evidence; the others are judged.
                    continue;
                }

                if (constraint.HasError && this.FindConformanceDiagnosticCause(implementation, constraint) is { } input)
                {
                    this.ErrorFrom(input); // What the clause's Error rests on.
                }

                var substituted = this.SubstituteConstraint(constraint, substitution);
                proof = this.JoinPart(proof, this.ProveConstraint(this.ContractConstraint(substituted, premises, null), premises, conformance.Use), ref rests);
                if (clause.EffectBounds.Count != 0 && substituted.Kind == ConstraintKind.Callable)
                {
                    var normalized = this.ContractConstraint(substituted, premises, null);
                    var receiver = normalized.Mask == SemanticsMask.Ref ? SemanticsKind.Ref : normalized.Mask == SemanticsMask.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;
                    var effects = this.AvailableCallableEffects(normalized.Subject!, normalized.RequiredType!, receiver, premises);
                    for (var e = 0; e < clause.EffectBounds.Count; e++)
                    {
                        if (!this.AppliesBound(clause.EffectBounds[e]))
                        {
                            continue; // An invalid item declares no obligation for the implementation.
                        }

                        proof = this.JoinPart(proof, effects, ref rests);
                        if (effects == ConstraintProof.Refuted)
                        {
                            bound ??= clause;
                        }
                    }
                }
            }

            var witness = this.FunctionWitness(conformance, identity);
            witness.DeclaringType = selection.DeclaringType!;
            witness.BasePath = selection.Path;
            witness.RequirementReceiver = HirTables.Symbol(requirement)!.ReceiverIndex is var receiverIndex && receiverIndex >= 0 ? this.RequirementPart(HirTables.TypeOf(requirement.Parameters[receiverIndex].Type)!, conformance, premises, self) : null;
            witness.ImplementationReceiver = HirTables.Symbol(implementation)!.ReceiverIndex is var implementationIndex && implementationIndex >= 0 ? this.CallType(HirTables.TypeOf(implementation.Parameters[implementationIndex].Type)!, implementation, arguments, premises, null, origins, inputs, selection.DeclaringType) : null;
            witness.SetOrigins(origins.AsSpan(0, implementation.Origins.Count), inputs.AsSpan(0, InputOriginCount(implementation)));
            if (witness is { BasePath: not null, RequirementReceiver.IsObjectBorrow: true })
            {
                // SPEC 8.6.2, 6.4.5: its base view of the object is an erasure. No answer while D's storage waits for an open conformance (R7-M33): the
                // located limit (PLAN G1020).
                var asked = this.BeginAnswer();
                var owned = this.ProveOwned(self, premises, conformance.Use);
                var held = owned == ConstraintProof.Unknown && this.dependence < asked.Depth;
                _ = this.EndAnswer(asked, owned);
                conformance.Unsupported |= held;
                proof = held ? proof : this.JoinPart(proof, owned, ref rests);
            }

            witness.ObjectCompatibility = selection.Path is not null && receiverIndex >= 0 ? ProjectedReceiverProof(HirTables.Symbol(implementation)!) : ConstraintProof.Proven;
            if (witness.ObjectCompatibility == ConstraintProof.Unknown)
            {
                conformance.Unsupported = true; // SPEC 12.7: OCC-X (UnsupportedProof).
            }
            else
            {
                proof = CombineProof(proof, witness.ObjectCompatibility, true);
            }

            this.ScopeReads.Limit = outer ?? rests.Limit;
        }
        finally
        {
            proof = this.EndEvidence(mark, proof, out _);
            this.typeScratch.Return(arguments, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }

        return (proof, bound, failure);
    }

    private void MatchResultOrigins(BoundType pattern, BoundType expected, Koto binder, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
    {
        if (!pattern.CarriesOrigin || !expected.CarriesOrigin)
        {
            return;
        }

        if (pattern.Origin is { } p && expected.Origin is { } a)
        {
            Match(p, a, origins, inputs);
        }

        for (var i = 0; i < Math.Min(pattern.OriginArguments.Count, expected.OriginArguments.Count); i++)
        {
            Match(pattern.OriginArguments[i], expected.OriginArguments[i], origins, inputs);
        }

        var enclosing = this.matchedPairs.Enter(pattern, expected);
        for (var i = 0; i < Math.Min(pattern.Components.Count, expected.Components.Count); i++)
        {
            this.MatchResultOrigins(pattern.Components[i], expected.Components[i], binder, origins, inputs);
        }

        this.matchedPairs.Leave(enclosing);

        // The spans are parameters: a local function cannot capture a span.
        void Match(BoundOrigin parameter, BoundOrigin value, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            if (IsOwnVariable(parameter, binder) && !this.matchedPairs.Quantifies(value))
            {
                var target = parameter.Kind == OriginKind.Parameter ? origins : inputs;
                if ((uint)parameter.Slot < (uint)target.Length && target[parameter.Slot] is null)
                {
                    target[parameter.Slot] = value;
                }
            }
        }
    }

    // `known` is the binder of an argument's known call signature (SPEC 10.8): the Origins it quantifies, such as per-call inputs,
    // lie beyond the call and are no evidence for the callee's own Origins. Nor are those that a Function Type pair at any depth
    // quantifies per call (PairQuantifiers); `known` adds the Origins that the signature's declaration names, an Item's or a Closure's.
    // Returns whether each Origin of the binder that stands at two places met one Origin at both.
    private bool MatchInputOrigins(BoundType pattern, BoundType actual, Koto binder, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Koto? known = null)
    {
        var one = true;
        if (!actual.CarriesOrigin || !this.GivesInputOrigin(pattern, binder))
        {
            return one;
        }

        this.termWalks++;
        if (pattern.Kind == BoundTypeKind.SemanticsApplication)
        {
            // SPEC 8.1.2: the outer slot of s/U binds only when s is a borrow, so s/U is matched only formed (FormedApplication forms every
            // application whose s is known, at every depth, and an input still holding an open one is not matched yet). A formed
            // application, of a caller's or another fixed pair, meets the actual's layer of that pair (LayerTarget, as Infer), whose
            // outer slot and target it matches; it binds nothing otherwise.
            if (LayerTarget(pattern, actual) is { } target)
            {
                if (pattern.Origin is { } slot && actual.Origin is { } supplied)
                {
                    one &= this.MatchInputOrigin(slot, supplied, binder, origins, inputs, known);
                }

                one &= this.MatchInputOrigins(pattern.Components[0], target, binder, origins, inputs, known);
            }

            return one;
        }

        if (pattern.Origin is { } p && actual.Origin is { } a)
        {
            one &= this.MatchInputOrigin(p, a, binder, origins, inputs, known);
        }

        for (var i = 0; i < Math.Min(pattern.OriginArguments.Count, actual.OriginArguments.Count); i++)
        {
            one &= this.MatchInputOrigin(pattern.OriginArguments[i], actual.OriginArguments[i], binder, origins, inputs, known);
        }

        var enclosing = this.matchedPairs.Enter(pattern, actual);
        for (var i = 0; i < Math.Min(pattern.Components.Count, actual.Components.Count); i++)
        {
            one &= this.MatchInputOrigins(pattern.Components[i], actual.Components[i], binder, origins, inputs, known);
        }

        this.matchedPairs.Leave(enclosing);
        return one;
    }

    // Whether a pattern names an Origin that MatchInputOrigin matches: one of the binder, which a declared Type's own match knows by its schema.
    private bool GivesInputOrigin(BoundType pattern, Koto binder)
    {
        foreach (var origin in this.SummaryOf(pattern).Nodes)
        {
            if (binder is DeclarationContainerKoto || IsOwnVariable(origin, binder))
            {
                return true;
            }
        }

        return false;
    }

    private bool MatchInputOrigin(BoundOrigin pattern, BoundOrigin actual, Koto binder, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Koto? known = null)
    {
        var one = true;
        if ((known is not null && QuantifiedBy(actual, known)) || this.matchedPairs.Quantifies(actual))
        {
            return one;
        }

        if (pattern.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < pattern.Operands.Count; i++)
            {
                one &= this.MatchInputOrigin(pattern.Operands[i], actual, binder, origins, inputs, known);
            }
        }
        else if (IsOwnVariable(pattern, binder))
        {
            // Anonymous aggregate input slots are recorded while parameter Types bind, so a
            // pattern can outrun the width the caller reserved. Skip what cannot be carried.
            var target = pattern.Kind == OriginKind.Parameter ? origins : inputs;
            if ((uint)pattern.Slot < (uint)target.Length)
            {
                one = target[pattern.Slot] is not { } previous || ReferenceEquals(previous, actual);
                target[pattern.Slot] = one ? actual : this.Meet(target[pattern.Slot], actual);
            }
        }
        else if (pattern.Kind == OriginKind.Parameter && binder is DeclarationContainerKoto && HirTables.Symbol(binder)?.Schema is { } schema)
        {
            for (var i = 0; i < schema.Origins.Count && i < origins.Length; i++)
            {
                if (ReferenceEquals(schema.Origins[i].Origin, pattern))
                {
                    origins[i] = origins[i] is { } previous ? this.Meet(previous, actual) : actual;
                    break;
                }
            }
        }

        return one;
    }

    private bool ConformanceAccessible(BoundConformancePath conformance, FunctionKoto implementation)
        => this.AccessCovers(HirTables.Symbol(implementation)!, conformance.Type, conformance.Contract);
}
