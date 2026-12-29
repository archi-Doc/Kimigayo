// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private static KimiDeclarationId ArithmeticContract(KotoKind operation, bool left = false)
    {
        var id = operation switch
        {
            KotoKind.Plus => KimiDeclarationId.Addable,
            KotoKind.Minus => KimiDeclarationId.Subtractable,
            KotoKind.Asterisk => KimiDeclarationId.Multipliable,
            KotoKind.Slash => KimiDeclarationId.Dividable,
            KotoKind.Percent => KimiDeclarationId.RemainderProvider,
            _ => KimiDeclarationId.Negatable,
        };
        return left ? id + (KimiDeclarationId.LeftAddable - KimiDeclarationId.Addable) : id;
    }

    private bool HasArithmeticPremise(BoundType type, KimiDeclarationId id, BindingScope scope)
        => this.Library.GetSymbol(id) is { } contract && this.PremiseRefinesDeclaration(type, contract.Declaration, scope);

    // Asks each operand once (BindOperand). Candidate trials inspect only their structure or literal syntax. The right operand's own Type
    // leaves as `right` (none for one that waits, or another operator) for an update's built-in decision (BindBinary), and
    // the refused premise that the pair's missing evidence rests on (ApplicablePremises, RestingOn).
    private bool TryArithmetic(BinaryKoto binary, BindingScope scope, out BoundType? result, out BoundType? right, out ICheckCause? rests)
    {
        (result, right, rests) = (null, null, null);
        var compound = binary.Akind is >= KotoKind.PlusEquals and <= KotoKind.PercentEquals;
        var operation = compound ? KotoHelper.CompoundOperation(binary.Akind) : binary.Akind;
        if (operation is not (KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent) || IsUnfittedLiteral(binary))
        {
            return false;
        }

        // A compound assignment's left is its destination (CompleteRoutedUpdate), which waits for no Type.
        var left = compound ? this.BindNode(binary.Left, scope) : this.BindOperand(binary, binary.Left, scope);
        right = this.BindOperand(binary, binary.Right, scope);
        var leftCore = Terminal(binary.Left, left, null);
        var rightCore = Terminal(binary.Right, right, leftCore);
        leftCore ??= Terminal(binary.Left, left, rightCore);
        // SPEC 13.3.4 row 1, before any premise: both operands numeric (built-in numeric terminal Types, or numeric literal-only operands,
        // SPEC 12.3.3), whatever arithmetic premise is stated or supplied.
        if (this.NumericOperand(left is null ? binary.Left : null, leftCore, scope, binary) &&
            this.NumericOperand(right is null ? binary.Right : null, rightCore, scope, binary))
        {
            return false;
        }

        // SPEC 13.3.4: directly applicable evidence for the pair fixes the route, and its one counterpart guides a waiting right operand.
        // Without either a waiting operand that is not literal-only counts with the Type it takes alone (BindAlone) where that is a user
        // provider or a raw pointer, or where the other operand selects: a user provider, or one with evidence. Any other waits for the
        // built-in route.
        var evidence = leftCore is null ? 0 : this.ApplicablePremises(leftCore, binary.Right, rightCore, ArithmeticContract(operation), scope, binary, ref rests);
        if (evidence == 0 && left is null && this.TakesProvider(binary.Left, scope))
        {
            left = this.BindAlone(binary, binary.Left, scope);
            leftCore = Terminal(binary.Left, left, rightCore);
        }

        if (evidence != 1 && right is null && !IsUnfittedLiteral(binary.Right) &&
            (evidence > 1 || (leftCore is not null && UserArithmeticProvider(leftCore)) || this.TakesProvider(binary.Right, scope)))
        {
            right = this.BindAlone(binary, binary.Right, scope);
            rightCore = Terminal(binary.Right, right, leftCore);
            evidence = evidence == 0 || right is null ? evidence : this.ApplicablePremises(leftCore!, binary.Right, rightCore, ArithmeticContract(operation), scope, binary, ref rests);
        }

        if (left is null && rightCore is not null && !IsUnfittedLiteral(binary.Left) &&
            (UserArithmeticProvider(rightCore) || this.ApplicablePremises(rightCore, binary.Left, null, ArithmeticContract(operation, true), scope, binary, ref rests) > 0))
        {
            left = this.BindAlone(binary, binary.Left, scope);
        }

        leftCore ??= Terminal(binary.Left, left, rightCore);
        rightCore ??= Terminal(binary.Right, right, leftCore);

        // SPEC 13.3.4: a user provider fixes its route; otherwise only directly applicable evidence for the pair does.
        var ordinary = evidence > 0 || (leftCore is not null && UserArithmeticProvider(leftCore));
        var numeric = leftCore is not null && this.BuiltinNumeric(leftCore, scope, binary);
        if ((left is null && !this.Deferred(binary.Left)) || (right is null && !this.Deferred(binary.Right)))
        {
            // Missing inputs defer provider selection, while successful operand facts retain independent prohibitions. SPEC 13.3.4: a left
            // that may take a Contract route by its own Type (ordinary, or built-in numeric: the table's left column) keeps only the string
            // restriction. Any other left takes no row by its Type, so its verdict stands: a Left premise naming it is the right's evidence.
            var decision = ordinary || numeric ? ArithmeticPairApplicability(left, leftCore, right, rightCore)
                : this.RestingOn(rests, this.OperatorApplicabilityOf(binary, left, right, scope));
            result = decision.Failure == BindingRequirement.None ? this.CompleteUntyped(binary, binary.Left, binary.Right)
                : this.FailOperator(binary, binary, decision);
            return true;
        }

        // SPEC 13.3.4: the right's Left Contract. A provider on the right needs a built-in numeric or a numeric literal-only left (the
        // table's third row); any typed left takes it by directly applicable evidence, asked at the right. A pair that takes neither
        // Contract route is the built-in table's (BindBinary).
        var reverse = !ordinary && rightCore is not null && (leftCore is not null || NumericLiteralDefault(binary.Left) is not null) &&
            (((leftCore is null || numeric) && UserArithmeticProvider(rightCore)) ||
                this.ApplicablePremises(rightCore, binary.Left, leftCore, ArithmeticContract(operation, true), scope, binary, ref rests) > 0);
        if (!ordinary && !reverse)
        {
            return false;
        }

        var restriction = ArithmeticPairApplicability(left, leftCore, right, rightCore);
        if (restriction.Failure != BindingRequirement.None)
        {
            this.FailOperator(binary, binary, restriction);
            return true;
        }

        var plan = HirTables.ArithmeticStorage(binary);
        if (plan is null)
        {
            HirTables.WriteArithmeticStorage(binary, plan = new());
        }

        plan.Active = false;
        var self = ordinary ? leftCore! : rightCore!;
        var other = ordinary ? binary.Right : binary.Left;
        var counterpart = ordinary ? rightCore : leftCore;
        var id = ArithmeticContract(operation, !ordinary);
        var selected = this.SelectArithmetic(binary, plan, self, other, counterpart, id, scope);
        if (selected is null)
        {
            return true;
        }

        var requirement = selected.Contract!.MembersByName[ArithmeticContractSyntax.Method(id)][0];
        plan.Call = this.BindSelectedRequirement(binary, plan.Call, [binary.Left, binary.Right], self, requirement.Contract, this.WrittenConformance(self, selected), requirement.Symbol, null, scope);
        plan.Active = this.CallOf(plan.Call) is not null;
        // A compound assignment's route gives its result; BindBinary completes the assignment at its destination (CompleteRoutedUpdate).
        result = plan.Active ? HirTables.TypeOf(plan.Call) : null;
        if (!compound)
        {
            _ = result is { } computed ? Complete(binary, computed) : this.CompleteUntyped(binary, plan.Call);
        }

        return true;

        // An operand's terminal Type. SPEC 13.3.4 Literals: a Never operand proves no direction or counterpart; it fits the Type of the `other` operand, so it counts with that one's as soon
        // as it is known. By its own (it fits every Type, NeverFits) evidence for another pair, `V is LeftAddable<T>`, would select the route.
        BoundType? Terminal(Koto operand, BoundType? type, BoundType? other)
            => type is null ? null : NeverFits(type) ? other : this.OperandTerminal(operand, type);
    }

    // SPEC 13.3.4 row 1's test of one operand, read before any premise by every arithmetic arm: a numeric literal-only operand waiting for
    // its Type (`literal`, SPEC 12.3.3), which fits only built-in numeric Types, or a built-in numeric terminal Type (SPEC 13.3.3 Terms).
    private bool NumericOperand(Koto? literal, BoundType? terminal, BindingScope scope, QuerySite site)
        => literal is not null ? NumericLiteralDefault(literal) is not null : terminal is not null && this.BuiltinNumeric(terminal, scope, site);

    // SPEC 13.3.4, 23.1.2: the built-in table's verdict of a pair without evidence: what it leaves open rests on the refused premise that would be
    // evidence (`rests`, ApplicablePremises); what it decides stands.
    private OperatorApplicability RestingOn(ICheckCause? rests, OperatorApplicability decision)
        => decision.Proof == ConstraintProof.Unknown && this.JoinOrSettle(ConstraintProof.Unknown, rests, null) == ConstraintProof.Error
            ? decision with { Failure = BindingRequirement.InvalidConstraint, Proof = ConstraintProof.Error, Cause = this.TakeFailedCause().Use } : decision;

    // SPEC 13.3.4: directly applicable evidence for the pair, none, one or more (2): the available premise rows of `self` for the
    // operation's Contract `id` (PremiseRows, the rows SelectArithmetic selects among) whose counterpart the other operand can be
    // (FitsArithmeticCounterpart).
    // A premise for another counterpart fixes nothing: the other operand's provider or the built-in table decides. None rests on a
    // refused premise that would be one (`rests`; Stands).
    private int ApplicablePremises(BoundType self, Koto other, BoundType? counterpart, KimiDeclarationId id, BindingScope scope, QuerySite site, ref ICheckCause? rests)
    {
        var start = this.premiseRows.Count;
        this.PremiseRows(self, scope, this.premiseRows);
        BindingSymbol? first = null;
        var applicable = 0;
        for (var i = start; applicable < 2 && i < this.premiseRows.Count; i++)
        {
            var row = this.premiseRows[i];
            var applies = row is { Alias: false, Symbol: { } contract } && !ReferenceEquals(contract, first) && ArithmeticContractSyntax.Identity(contract) == id &&
                this.FitsArithmeticCounterpart(self, contract.Type!.Components[0], other, counterpart, scope, site);
            if (this.Stands(row, applies, ref rests))
            {
                first = row.Symbol;
                applicable++;
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        return applicable;
    }

    // SPEC 13.3.4: whether the other operand can be `expected`, the counterpart of a conformance of `self`: a literal-only operand fits it
    // (SPEC 12.3.3), a typed one fits `ref/expected` structurally, and one waiting for its Type is checked there (FitsWaiting); never when
    // `self` and `expected` are both built-in numeric, a pair the built-in route takes even with a premise stated (a waiting operand's
    // only settled case; another counterpart beside it fixes this route: O-654 (a)). The route (ApplicablePremises) and selection share it.
    private bool FitsArithmeticCounterpart(BoundType self, BoundType expected, Koto other, BoundType? counterpart, BindingScope scope, QuerySite site)
        => (IsUnfittedLiteral(other) ? this.FitsInputLiteral(other, expected, scope.SelectionView)
            : counterpart is null ? this.FitsWaiting(other, expected, scope.SelectionView) : this.FitsStructuralPartAt(counterpart, expected, other, scope.SelectionView)) &&
            !(this.BuiltinNumeric(self, scope, site) && this.BuiltinNumeric(expected, scope, site));

    // SPEC 13.3.4: whether an operand without a Type can be `expected`. A nested call and a function are guided by it (Literals), whatever
    // they then give; the parts of any other waiting operand, a selection's sources among them, fit there as an argument's do (FitsPosition).
    private bool FitsWaiting(Koto operand, BoundType expected, BindingScope scope)
    {
        if (!this.Deferred(operand) || this.KindOf(operand) is PartKind.Call or PartKind.Function or PartKind.Reference)
        {
            return true;
        }

        var query = this.BeginSelectionQuery();
        var fits = this.FitsOperand(operand, expected, scope);
        this.EndSelectionQuery(query);
        return fits;
    }

    // SPEC 13.3.4: whether the Type a waiting operand takes alone is a user provider or a raw pointer, which then selects its route.
    private bool TakesProvider(Koto operand, BindingScope scope)
        => this.Deferred(operand) && ComparisonReferent(this.AloneType(operand, null, scope)) is { } type && (type.IsPointer || UserArithmeticProvider(type));

    private bool TryArithmetic(UnaryKoto unary, BindingScope scope, out BoundType? result)
    {
        result = null;
        if (unary.Akind != KotoKind.PrefixMinus || IsUnfittedLiteral(unary))
        {
            return false;
        }

        var operand = this.BindOperand(unary, unary.Operand, scope) ?? (this.TakesProvider(unary.Operand, scope) ? this.BindAlone(unary, unary.Operand, scope) : null);
        if (operand is null)
        {
            // A waiting operand is the built-in route's (BindOperands); a failed one is not bound again (PLAN G506).
            if (this.Deferred(unary.Operand))
            {
                return false;
            }

            result = this.CompleteUntyped(unary, unary.Operand);
            return true;
        }

        var self = this.OperandTerminal(unary.Operand, operand);
        // SPEC 13.3, 13.3.4 row 1 for the one operand: a numeric operand takes the built-in route whatever Negatable premise is stated (BindUnary's
        // table judges it, SPEC 8.7.4, 13.2); otherwise a user provider or an available Negatable premise fixes the Contract route.
        if (this.NumericOperand(null, self, scope, unary) || !(UserArithmeticProvider(self) || this.HasArithmeticPremise(self, KimiDeclarationId.Negatable, scope)))
        {
            return false;
        }

        var plan = HirTables.ArithmeticStorage(unary);
        if (plan is null)
        {
            HirTables.WriteArithmeticStorage(unary, plan = new());
        }

        plan.Active = false;
        var selected = this.SelectArithmetic(unary, plan, self, null, null, KimiDeclarationId.Negatable, scope);
        if (selected is null)
        {
            return true;
        }

        var requirement = selected.Contract!.MembersByName["negated"][0];
        plan.Call = this.BindSelectedRequirement(unary, plan.Call, [unary.Operand], self, requirement.Contract, null, requirement.Symbol, null, scope);
        plan.Active = this.CallOf(plan.Call) is not null;
        result = plan.Active ? Complete(unary, HirTables.TypeOf(plan.Call)!) : this.CompleteUntyped(unary, plan.Call);
        return true;
    }

    // SPEC 8.6: the conformance that the declaration of `self` writes and to which `selected` is bound (SelectArithmetic); null where only a
    // premise states it, whose reference names Origins that no call replaces.
    private BoundConformance? WrittenConformance(BoundType self, BindingSymbol selected)
    {
        if (self is { RelatesOrigin: true, Symbol: { } owner } && this.ConformancesOf(owner) is { } identities)
        {
            for (var i = 0; i < identities.Count; i++)
            {
                if (ReferenceEquals(this.ReferenceAt(identities[i].Contract, self, self), selected))
                {
                    return identities[i];
                }
            }
        }

        return null;
    }

    private BindingSymbol? SelectArithmetic(Koto use, BoundArithmetic plan, BoundType self, Koto? other, BoundType? counterpart, KimiDeclarationId id, BindingScope scope)
    {
        plan.Candidates.Clear();
        plan.Sources.Clear();

        // SPEC 8.3.2, 13.3.4: the applicable conformances the premises supply for the provider are the available non-Alias Contract rows of
        // the supply (PremiseRows, the candidate readers' read; RequirementMember's). A refined Contract's ancestor is a row of its own,
        // at Self = the row's prefix (ContractSupply).
        var start = this.premiseRows.Count;
        this.PremiseRows(self, scope, this.premiseRows);
        for (var i = start; i < this.premiseRows.Count; i++)
        {
            if (this.premiseRows[i] is { Alias: false, Available: true, Symbol: { } contract } row)
            {
                Candidate(contract, this.PremiseUse(row, scope));
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);

        // SPEC 8.6, 8.4.3: the provider's declared conformances, each identity at the provider (ReferenceAt); a refined Contract's
        // ancestor is an identity of its own (registered with its refinement), so it is read here as every other.
        if (self.Symbol is { } owner && this.ConformancesOf(owner) is { } identities)
        {
            for (var i = 0; i < identities.Count; i++)
            {
                if (this.ReferenceAt(identities[i].Contract, self, self) is { } bound)
                {
                    Candidate(bound, identities[i].DirectClause ?? (Koto)this.impls.PathsOf(identities[i])[0].Declaration);
                }
            }
        }

        BindingSymbol? selected = null;
        var count = 0;
        for (var i = 0; i < plan.Candidates.Count; i++)
        {
            var candidate = plan.Candidates[i];
            if (other is not null && !this.FitsArithmeticCounterpart(self, candidate.Type!.Components[0], other, counterpart, scope, use))
            {
                continue;
            }

            var proof = this.ProveConformance(self, candidate, scope.SelectionView, use); // SPEC 10.1 "Selection reads no Origin"; the call of the requirement leaves the view.
            if (proof == ConstraintProof.Error)
            {
                this.RequireConstraint(use, proof, this.capabilityMode);
                return null;
            }

            if (proof != ConstraintProof.Refuted)
            {
                selected = candidate; // SPEC 10.1: an Unknown condition applies and is the selected call's obligation (CallPlan.Rests).
                count++;
            }
        }

        if (count != 1)
        {
            this.RecordArithmeticSelection(use, self, counterpart, id, count == 0 ? ArithmeticSelectionCause.NoFit : ArithmeticSelectionCause.Ambiguous, plan);
            return null;
        }

        return selected;

        void Candidate(BindingSymbol reference, Koto source)
        {
            if (ArithmeticContractSyntax.Identity(reference) == id && !plan.Candidates.Contains(reference))
            {
                plan.Candidates.Add(reference);
                plan.Sources.Add(source);
            }
        }
    }
}
