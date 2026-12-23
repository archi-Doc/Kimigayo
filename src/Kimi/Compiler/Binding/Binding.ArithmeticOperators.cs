// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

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
        => this.Library.GetSymbol(id) is { } contract && this.PremiseRefines(type, contract, scope);

    private bool ArithmeticNumericDomain(BoundType type, KotoKind operation, BindingScope scope, QuerySite site)
    {
        if (this.BuiltinNumeric(type, scope, site))
        {
            return true;
        }

        // SPEC 13.3.3, 13.3.4: a Left premise of this operation's Contract over the Type publishes its numeric eligibility for this
        // operation without enumerating concrete numeric Types; directly applicable evidence is per operation, so another's publishes none.
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (fact.Kind == ConstraintKind.Contract && fact.Contract is { Type.Components: [var counterpart] } contract &&
                    ArithmeticContractSyntax.Identity(contract) == ArithmeticContract(operation, true) && AssociatedIdentityMatches(type, counterpart) &&
                    this.AvailableConstraintFact(environment, fact, out _))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Type independent expressions once. Candidate trials inspect only their structure or literal syntax. The right operand's independent
    // Type leaves as `right` (none for a literal, a control flow of literals or another operator) for the built-in route's one decision (BindBinary).
    private bool TryArithmetic(BinaryKoto binary, BindingScope scope, out BoundType? result, out BoundType? right)
    {
        result = right = null;
        var compound = binary.Akind is >= KotoKind.PlusEquals and <= KotoKind.PercentEquals;
        var operation = compound ? KotoHelper.CompoundOperation(binary.Akind) : binary.Akind;
        if (operation is not (KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent) || IsLiteralOnlyOperation(binary))
        {
            return false;
        }

        // A compound assignment's left is its destination (CompleteRoutedUpdate), never a literal waiting for a Type.
        var leftLiteral = !compound && IsUnfittedLiteral(binary.Left);
        var rightLiteral = IsUnfittedLiteral(binary.Right);
        var left = leftLiteral ? null : this.BindIndependentOperand(binary.Left, scope);
        var leftCore = left is null ? null : this.OperandTerminal(binary.Left, left);
        // SPEC 13.3.4 row 1, before any premise: both operands numeric (built-in numeric terminal Types, or numeric literal-only operands,
        // SPEC 12.3.3), whatever arithmetic premise is stated or supplied.
        var leftNumeric = this.NumericOperand(leftLiteral ? binary.Left : null, leftCore, scope, binary);
        // SPEC 14.9.2, 12.3.3: a built-in input Type still guides a control-flow operand of numeric literals, whose defaults its form walk
        // does not commit.
        if (leftCore is not null && leftNumeric && ControlFlowExpression(binary.Right) is { } operand &&
            this.SurveyResult(operand, scope) is { AllLiteral: true, Default.IsNumeric: true })
        {
            return false;
        }

        // A fixed left provider can give the other operand a bounded expected Type after selection.
        right = rightLiteral ? null : this.BindIndependentOperand(binary.Right, scope);
        var rightCore = right is null ? null : this.OperandTerminal(binary.Right, right);
        if (leftNumeric && this.NumericOperand(rightLiteral ? binary.Right : null, rightCore, scope, binary))
        {
            return false;
        }

        // SPEC 13.3.4: a user provider fixes its route; otherwise only directly applicable evidence for the pair does.
        var ordinary = leftCore is not null &&
            (UserArithmeticProvider(leftCore) || this.ApplicablePremise(leftCore, binary.Right, rightCore, ArithmeticContract(operation), scope, binary));
        var domain = leftCore is not null && this.ArithmeticNumericDomain(leftCore, operation, scope, binary);
        if ((!leftLiteral && this.RestsOn(binary.Left, left)) || (!rightLiteral && this.RestsOn(binary.Right, right)))
        {
            // Missing inputs defer provider selection, while successful operand facts retain independent prohibitions. SPEC 13.3.4: a left
            // that may take a Contract route, its own or the right's (ordinary, a numeric domain), keeps only the string restriction; any
            // other left takes no row whatever the right is, so its verdict stands.
            var decision = ordinary || domain ? ArithmeticPairApplicability(left, leftCore, right, rightCore)
                : this.OperatorApplicabilityOf(binary, left, right, scope);
            result = decision.Failure == BindingFailure.None ? Complete(binary, null)
                : this.FailOperator(binary, binary, decision);
            return true;
        }

        // SPEC 13.3.4: a pair that takes neither Contract route is the built-in table's (BindBinary), a non-numeric left beside a right
        // provider included (no provider).
        var reverse = ((leftLiteral && leftNumeric) || domain) && rightCore is not null &&
            (UserArithmeticProvider(rightCore) || this.ApplicablePremise(rightCore, binary.Left, leftCore, ArithmeticContract(operation, true), scope, binary));
        if (!ordinary && !reverse)
        {
            return false;
        }

        var restriction = ArithmeticPairApplicability(left, leftCore, right, rightCore);
        if (restriction.Failure != BindingFailure.None)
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
        plan.Call = this.BindSelectedRequirement(binary, plan.Call, [binary.Left, binary.Right], self, requirement.Contract, requirement.Symbol, null, scope);
        plan.Active = this.CallOf(plan.Call) is not null;
        // A compound assignment's route gives its result; BindBinary completes the assignment at its destination (CompleteRoutedUpdate).
        result = plan.Active ? HirTables.TypeOf(plan.Call) : null;
        if (!compound)
        {
            Complete(binary, result);
        }

        return true;
    }

    // SPEC 13.3.4 row 1's test of one operand, read before any premise by every arithmetic arm: a numeric literal-only operand waiting for
    // its Type (`literal`, SPEC 12.3.3), which fits only built-in numeric Types, or a built-in numeric terminal Type (SPEC 13.3.3 Terms).
    private bool NumericOperand(Koto? literal, BoundType? terminal, BindingScope scope, QuerySite site)
        => literal is not null ? NumericLiteralDefault(literal) is not null : terminal is not null && this.BuiltinNumeric(terminal, scope, site);

    // SPEC 13.3.4: directly applicable evidence for the pair: an available premise row of `self` for the operation's Contract `id`
    // (PremiseRows, the rows SelectArithmetic selects among) whose counterpart the other operand can be (FitsArithmeticCounterpart).
    // A premise for another counterpart fixes nothing: the other operand's provider or the built-in table decides.
    private bool ApplicablePremise(BoundType self, Koto other, BoundType? counterpart, KimiDeclarationId id, BindingScope scope, QuerySite site)
    {
        var start = this.premiseRows.Count;
        this.PremiseRows(self, scope, this.premiseRows);
        var applicable = false;
        for (var i = start; !applicable && i < this.premiseRows.Count; i++)
        {
            applicable = this.premiseRows[i] is { Alias: false, Available: true, Symbol: { } contract } &&
                ArithmeticContractSyntax.Identity(contract) == id &&
                this.FitsArithmeticCounterpart(self, contract.Type!.Components[0], other, counterpart, scope, site);
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        return applicable;
    }

    // SPEC 13.3.4: whether the other operand can be `expected`, the counterpart of a conformance of `self`: a literal-only operand fits it
    // (SPEC 12.3.3), a typed one fits `ref/expected` structurally, and one waiting for its Type is guided by it (Literals); never when
    // `self` and `expected` are both built-in numeric, a pair the built-in route takes even with a premise stated (a waiting operand's
    // only settled case; another counterpart beside it fixes this route: O-654 (a)). The route (ApplicablePremise) and selection share it.
    private bool FitsArithmeticCounterpart(BoundType self, BoundType expected, Koto other, BoundType? counterpart, BindingScope scope, QuerySite site)
        => (IsUnfittedLiteral(other) ? this.FitsInputLiteral(other, expected, scope) : counterpart is null || this.FitsStructuralPart(counterpart, expected)) &&
            !(this.BuiltinNumeric(self, scope, site) && this.BuiltinNumeric(expected, scope, site));

    // SPEC 23.1.2, rule W (DECISIONS BU-79): a probed operand that bound to nothing and is no deferred call or waiting callable has failed,
    // itself or through a part it rests on, so its operator rests at once; binding it again would bind the failed subtree again (PLAN G506).
    private bool RestsOn(Koto operand, BoundType? bound)
        => bound is null && !this.IsCheckedCall(operand) && !this.IsWaitingCallable(operand);

    private bool TryArithmetic(UnaryKoto unary, BindingScope scope, out BoundType? result)
    {
        result = null;
        if (unary.Akind != KotoKind.PrefixMinus || NumericLiteralDefault(unary) is not null)
        {
            return false;
        }

        var operand = this.BindIndependentOperand(unary.Operand, scope);
        if (operand is null)
        {
            // A waiting operand is bound once more by the ordinary path, on its own (SPEC 13.3.4); a failed one is not bound again (PLAN G506).
            if (!this.RestsOn(unary.Operand, operand))
            {
                return false;
            }

            result = Complete(unary, null);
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
        plan.Call = this.BindSelectedRequirement(unary, plan.Call, [unary.Operand], self, requirement.Contract, requirement.Symbol, null, scope);
        plan.Active = this.CallOf(plan.Call) is not null;
        result = Complete(unary, plan.Active ? HirTables.TypeOf(plan.Call) : null);
        return true;
    }

    private BindingSymbol? SelectArithmetic(Koto use, BoundArithmetic plan, BoundType self, Koto? other, BoundType? counterpart, KimiDeclarationId id, BindingScope scope)
    {
        plan.Candidates.Clear();
        plan.Sources.Clear();

        // SPEC 8.3.2, 13.3.4: the applicable conformances the premises supply for the provider are the available non-Alias Contract rows of
        // Enumerate's rows (PremiseRows, the candidate readers' read; RequirementMember's). A refined Contract's ancestor is a row of its own,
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

        // SPEC 8.6, 8.4.3: the provider's declared conformances, each identity at the provider (ConformanceInstance); a refined Contract's
        // ancestor is an identity of its own (registered with its refinement), so it is read here as every other.
        if (self.Symbol is { } owner && this.ConformancesOf(owner) is { } identities)
        {
            for (var i = 0; i < identities.Count; i++)
            {
                if (identities[i].Contract.Type is { } reference && this.ConformanceInstance(reference, self) is { } bound)
                {
                    Candidate(this.BoundContractReference(bound), identities[i].DirectClause ?? (Koto)this.impls.PathsOf(identities[i])[0].Declaration);
                }
            }
        }

        BindingSymbol? selected = null;
        var count = 0;
        var pending = false;
        for (var i = 0; i < plan.Candidates.Count; i++)
        {
            var candidate = plan.Candidates[i];
            if (other is not null && !this.FitsArithmeticCounterpart(self, candidate.Type!.Components[0], other, counterpart, scope, use))
            {
                continue;
            }

            var proof = this.ProveConformance(self, candidate, scope, QuerySite.Owing(use, use));
            if (proof == ConstraintProof.Error)
            {
                this.Fail(use, BindingFailure.InvalidConstraint);
                return null;
            }

            pending |= proof == ConstraintProof.Unknown;
            if (proof == ConstraintProof.Proven)
            {
                selected = candidate;
                count++;
            }
        }

        if (pending || count != 1)
        {
            this.RecordArithmeticSelection(use, self, counterpart, id, pending ? ArithmeticSelectionCause.Unproven : count == 0 ? ArithmeticSelectionCause.NoFit : ArithmeticSelectionCause.Ambiguous, plan);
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
