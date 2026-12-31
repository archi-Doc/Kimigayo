// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Conformance registration (SPEC 8.6.1, 8.6.2, 8.8): the Self-clause and conditional-block registrar of ImplTable. Self clauses register
// their direct and refinement paths here, conditional blocks' heads theirs (RegisterConditionalConformances), both through
// RegisterConformanceDeclaration; inherited paths (RegisterInheritedConformances) through ImplTable.Register.
// Input: bound Self clauses, conditional blocks. Output: their paths in ImplTable (a direct path Repeated where its clause declares it
// again); each Type's ObjectPayload opt-out, its own or inherited (SPEC 8.7.3), and the object forms formed before it
// (VerifyEarlyObjectForms); the clauses' failures: a closed or intrinsic Contract's grant, an invalid negated clause and an invalid block
// (SPEC 8.7, 8.7.1, 8.8.1).
// Invariants: a clause registers its direct path before its ancestors' paths, in the Contract's ancestor order.
// Must not: verify a path (ContractMatching, InheritedConformances), decide availability at a use (ResolveConformance) or decide a
// duplicate or a collision (ContractAgreement's VerifyCollisions, SPEC 8.6.1, 8.9.1).
public sealed partial class Binding
{
    // The compilation's overlay over the library's base (LibraryLayer.Impls), made with the Binding.
    private readonly ImplTable impls;

    // Early reads of the conformances (VerifyEarlyProjections), each with the path end its producer formed (End): a Projection over a
    // declared struct or enum that found no associated Type before this pass's conformance declarations registered (NoteEarlyProjection),
    // and a Selected nested Type whose 9.7.3 judgment found no evidence before the proofs answer (AlsoAssociated). They go
    // with G621's located limit, which stays past R7 (PLAN G621; the owner's O-1163 (A)).
    private readonly List<(MemberAccessKoto Use, PathEnd End, BoundType Type, BindingScope Scope, string Name, BindingSymbol? Qualifier)> earlyProjections = new();

    // Whether this pass's Self clauses have registered: before, a Name that a declared Type's conformances may supply is a projection
    // (EvaluateMember) and one not found is noted (NoteEarlyProjection). It goes with G621's located limit, as
    // earlyProjections.
    private bool conformancesRegistered;

    // Object forms over a concrete Type formed before the opt-outs are published (VerifyEarlyObjectForms).
    private List<(Koto Use, BoundType Target)>? earlyObjectForms;

    /// <summary>Gets the path entries the conformance table's lookups compared in its identities' rows so far (ImplTable.PathScans), read
    /// by the scaling tests.</summary>
    internal long ConformancePathScans => this.impls.PathScans;

    // SPEC 8.6.1: `Self is C` in a Type declaration declares conformance; RegisterConformances registers exactly these clauses.
    private static bool DeclaresConformance(IsKoto clause)
        => clause.Parent is StructKoto or EnumKoto && IsSelfConstraint(clause);

    private void RegisterConformances()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not DeclarationContainerKoto container)
            {
                continue;
            }

            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                var clause = container.ConstraintNodes[i];
                if (DeclaresConformance(clause) && HirTables.Constraint(clause) is { } constraint)
                {
                    HirTables.WriteClauseFailed(clause, false); // G1141-B2: the clause's own verdict in this pass, before its conjuncts register
                    Register(constraint, HirTables.Symbol(container)!, clause, true);
                }
            }
        }

        this.conformancesRegistered = true;
        this.VerifyEarlyProjections();
        this.PublishInheritedOptOuts();

        void Register(BoundConstraint constraint, BindingSymbol type, IsKoto use, bool standalone)
        {
            if (constraint.Kind == ConstraintKind.And)
            {
                Register(constraint.Left!, type, use, false);
                Register(constraint.Right!, type, use, false);
            }
            else if (constraint.Contract is { } named && this.RefusedDeclaration(named, type, use))
            {
                return; // Recorded, the clause's own verdict with it.
            }
            else if (constraint is { Kind: ConstraintKind.Contract, Contract: { Contract: not null } contract })
            {
                this.RegisterConformanceDeclaration(type, contract, use, this.scopes[type.Declaration], null);
            }
            else if (constraint.Kind == ConstraintKind.Not)
            {
                // SPEC 8.2, 8.7.3: the only negated Self clause is the standalone, unrepeated ObjectPayload opt-out.
                if (standalone && constraint.Left is { Kind: ConstraintKind.Contract, Contract.Intrinsic: IntrinsicKind.ObjectPayload } && !ReferenceEquals(type.ObjectPayloadOptOut, type))
                {
                    type.ObjectPayloadOptOut = type;
                }
                else
                {
                    this.Record(use, BindingRequirement.InvalidSelfClause, this.FailedRequirementPart(use) is { } part ? [this.Cause(part)] : []); // What a failed one negates is not known.
                    HirTables.WriteClauseFailed(use, true);
                }
            }
            else if (constraint.Kind is ConstraintKind.Unresolved or ConstraintKind.Error)
            {
                type.OpenConformance ??= this.FailedRequirementPart(use) ?? use;
            }
        }
    }

    // SPEC 8.7, 8.7.1: whether no Type may declare conformance to `contract` as `use` does: the conforming Types of a closed Contract are
    // fixed, and an intrinsic one's are decided by the Type's structure alone. Recorded at the clause, whose own verdict fails with it for
    // every conjunct (G1141-B2 W-l).
    private bool RefusedDeclaration(BindingSymbol contract, BindingSymbol type, IsKoto use)
    {
        var failure = this.IsClosedContractGrant(contract, type) ? BindingRequirement.ClosedContractConformance : IntrinsicContract.Of(contract.Intrinsic).Declaration;
        if (failure == BindingRequirement.None)
        {
            return false;
        }

        this.Record(use, failure, []);
        HirTables.WriteClauseFailed(use, true);
        return true;
    }

    // SPEC 8.6.1, 8.8.1: the conditional blocks' heads, after the Self clauses and the Copy declarations; a form that is no block with a
    // premise list is recorded here, and its premises bind in no pass (ConditionalPremises).
    private void RegisterConditionalConformances()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto container } syntax)
            {
                continue;
            }

            if (ConditionalPremises(syntax) is { } premises)
            {
                this.RegisterConditionalConformance(syntax, premises, container);
            }
            else
            {
                this.Record(syntax, BindingRequirement.InvalidConstraint, []);
            }
        }
    }

    private void RegisterConditionalConformance(SyntaxFormKoto syntax, SyntaxFormKoto premises, DeclarationContainerKoto container)
    {
        var target = (IsKoto)syntax.Operands[0];
        var outer = this.scopes[container];
        var scope = this.GetScope(syntax, outer);
        if (IsRecovery(target, out _) || IsRecovery(target.Right, out _))
        {
            // SPEC 23.1.2: a head whose subject or ContractReference Parsing rejected (F.6.2) explains the conformance's verdicts.
            this.AddPrerequisite(syntax, IsRecovery(target, out _) ? target : target.Right);
        }

        this.ValidateConditionalBlock(syntax);
        this.BindConstraint(target, outer);
        var type = HirTables.Symbol(container)!;

        // A subject other than Self is Parsing's record (F.6.2, ParseConformanceConditions); its head rests (the prerequisite above).
        var own = type.Schema!.GenericSlots.Count == 0 || premises.Operands.Length == 0;
        if (own || HirTables.Constraint(target) is not { Kind: ConstraintKind.Contract or ConstraintKind.Unresolved } head)
        {
            type.OpenConformance ??= this.FailedRequirementPart(target) ?? target;
            this.Record(syntax, BindingRequirement.InvalidConstraint, !own && this.FailedInput(this.FailedRequirementPart(target) ?? target) is { } failed ? [failed] : []);
            return;
        }

        if (head.Kind == ConstraintKind.Unresolved)
        {
            type.OpenConformance ??= this.FailedRequirementPart(target) ?? target;
            return; // A pending Contract reference (SPEC 9.2, 9.5) registers nothing yet; the pending loop leaves the conformance and its Type pending (PendingDeclaration).
        }

        var contract = head.Contract!;
        HirTables.WriteClauseFailed(target, false); // G1141-B2: the target clause's own verdict in this pass
        if (this.RefusedDeclaration(contract, type, target))
        {
            return;
        }

        this.RegisterConformanceDeclaration(type, contract, target, scope, premises);
        if (ReferenceEquals(contract, this.Library.Copy))
        {
            this.RegisterCopy(target, container, scope, premises);
        }
    }

    // SPEC 8.6.1, 8.5.2 (G621's limit): an unqualified projection over a declared Type that found no associated Type before the
    // conformance declarations registered (its candidates come from the conformance table) and finds one now names an existing member;
    // its conformance declaration bound before the table filled, which is an analysis limit: a located Unsupported_Kd that stays
    // unresolved, so the clause and the Type rest on it, never a missing member. One that still finds none keeps its missing-Type
    // record. A qualified projection searches its Contract, so it finds an existing member before
    // registration. A nested Type whose 9.7.3 judgment (AlsoAssociated) found no evidence, or was read while its scope's clauses were
    // open, is judged again by AlsoAssociated: here, once the proofs answer (BindDeclarations, after VerifyConformances) and where a
    // document-local rank's clauses close (BindBodyFunctionConstraints; G2588 r2.4): one that resolves both ways is ambiguous, the record its
    // timely judgment gives (BindContainerReference), though its users were bound on the nested Type; one still without evidence before
    // the proofs answer notes itself again. The note says which judgment it is (End), never where the path's lookup was published.
    private void VerifyEarlyProjections()
    {
        var noted = this.earlyProjections.Count; // A judgment still early notes itself again, behind these.
        for (var i = 0; i < noted; i++)
        {
            var (use, end, type, scope, name, qualifier) = this.earlyProjections[i];
            if (end == PathEnd.Selected)
            {
                if (this.AlsoAssociated(type, name, use, scope))
                {
                    this.RecordPending(use, BindingRequirement.Ambiguous, []); // SPEC 9.7.3: it resolves both ways.
                }
            }
            else if (this.RecordedFailure(use) is BindingRequirement.MissingName or BindingRequirement.MissingType && this.FindAssociated(type, scope, name, qualifier, use) is not null)
            {
                this.ClearFailure(use); // The miss's failure leaves with its problem (the recorder's one way out, Problems.cs).
                this.ClearRests(use);
                this.RecordPending(use, BindingRequirement.Unsupported, []);
            }
        }

        this.earlyProjections.RemoveRange(0, noted);
    }

    // SPEC 8.7.3: derived structs inherit the opt-out, by the declarations their base clauses name (DirectBase), so every later object
    // formation sees the effective state.
    private void PublishInheritedOptOuts()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is StructKoto { BaseClause: not null } structure && HirTables.Symbol(structure) is { ObjectPayloadOptOut: null } symbol)
            {
                symbol.ObjectPayloadOptOut = this.InheritedObjectPayloadOptOut(structure);
            }
        }
    }

    // SPEC 8.7.3: an object form over a concrete Type formed while the Constraints bind, before the opt-outs are published, is judged
    // again by the same rule once they are and the clauses bound (ClausesOpen): the opt-out clauses are Self clauses, bound with the forms.
    private void VerifyEarlyObjectForms()
    {
        if (this.earlyObjectForms is not { Count: > 0 } forms)
        {
            return;
        }

        foreach (var (use, target) in forms)
        {
            this.RenouncedObjectTarget(use, target); // SPEC 8.7.3, 23.1.2: its own record beside any other failure of the form (R7-E5 c2-decl).
        }

        forms.Clear();
    }

    // SPEC 8.7.3: the one read of an object form's concrete target against the opt-out, its own or inherited: an opted-out target fails
    // the form with NotObjectPayload_Kd naming the declaring Type. BindType reads it at formation and VerifyEarlyObjectForms once more.
    private bool RenouncedObjectTarget(Koto form, BoundType target)
    {
        if (target.Symbol?.ObjectPayloadOptOut is not { } renounced)
        {
            return false;
        }

        this.FailObjectPayload(form, renounced);
        return true;
    }

    private BindingSymbol? InheritedObjectPayloadOptOut(StructKoto structure)
    {
        foreach (var layer in this.BaseLayers(structure))
        {
            if (layer.ObjectPayloadOptOut is { } optOut)
            {
                return optOut;
            }
        }

        return null;
    }

    private void RegisterConformanceDeclaration(BindingSymbol type, BindingSymbol contract, IsKoto use, BindingScope scope, SyntaxFormKoto? premises)
    {
        var direct = this.impls.Register(type, contract, contract, use, scope, premises);
        direct.Repeated = ReferenceEquals(direct.Identity.DirectClause, use); // a registration fact, not a duplicate decision (FailClauses)
        direct.Identity.DirectClause = use; // the last direct clause. Duplicates and collisions are ContractAgreement's (VerifyCollisions).
        var shape = contract.Contract!;
        if (this.DeclarationFailed(contract.Declaration))
        {
            type.OpenConformance ??= contract.Declaration; // Its ancestors are those that bound (SPEC 8.4.3).
        }

        for (var i = 0; i < shape.Ancestors.Count; i++)
        {
            this.impls.Register(type, shape.Ancestors[i], contract, use, scope, premises);
        }
    }
}
