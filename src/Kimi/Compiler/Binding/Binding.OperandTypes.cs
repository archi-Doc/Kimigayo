// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Operand Types (SPEC 13.4, 13.3.1): the Type each operand of a binary operation is bound at.
// - Responsibility: asking an operand whether it has a Type of its own (BindOperand), the Type two operands without one take together
//   (OperandsType) and the one an operand takes beside the other's terminal Type (OriginsAside), in the order of a comparison
//   (BindComparison).
// - Inputs: the operation, its scope, and the terminal Type its route admits (OperatorApplicabilityOf's Counterpart).
// - Outputs: both operands bound, each once: at no expected Type where it has a Type of its own, else at the other's or the common one.
// - Invariants: an operand is asked as a source of a selection is: bound with no expected Type while its operation is its decider
//   (collectingElements, DecidedLater), it waits exactly where it has none (Deferred): an untyped literal, a Tuple, array, fill or
//   Dictionary literal, a Case, a nested call that is not independently typable, and a selection, `do` or `loop` none of whose sources
//   has one. An operand that waited holds nothing bound that its later binding forms again.
// - Prohibitions: no second classification of an operand by its form, no trial binding and no record of its own here.
public sealed partial class Binding
{
    // SPEC 13.4: whether the node, through the forms that deliver it, is an operand of the operation now asking its operands.
    private bool IsAskedOperand(Koto node)
    {
        if (this.collectingElements is not BinaryKoto operation)
        {
            return false;
        }

        while (node.Parent is { } parent && !ReferenceEquals(parent, operation))
        {
            if (!ReferenceEquals(DeliveredOperand(parent), node))
            {
                return false;
            }

            node = parent;
        }

        return node.Parent is not null;
    }

    // SPEC 13.4: binds an operand with the operation as its decider: the Type it has of its own, or null where it has none and waits
    // (Deferred), or where it failed.
    private BoundType? BindOperand(BinaryKoto operation, Koto operand, BindingScope scope)
    {
        var collecting = this.collectingElements;
        this.collectingElements = operation;
        var type = this.BindNode(operand, scope);
        this.collectingElements = collecting;
        return type;
    }

    // SPEC 13.4, 14.9.2 steps 2-3: the Type two operands without one take as two sources of a selection without an expected Type do: the
    // Type their parts form (FormRoot), the waiting calls typed by their own literals' defaults taking their Types first. Null where they
    // form none; a conflict or a call without a Type is then recorded where the operands are bound without one.
    private BoundType? OperandsType(BinaryKoto operation)
    {
        var own = this.ownTypeParts.Count;
        var kind = ComparisonFailureKind.None;
        Koto? cause = null;
        var type = this.FormRoot(operation, operation.Left, operation.Right, ref kind, ref cause);
        var taken = false;
        for (var i = own; i < this.ownTypeParts.Count; i++)
        {
            if (this.TypedByDefaults(this.ownTypeParts[i]))
            {
                taken = true;
                _ = this.OwnType(this.ownTypeParts[i], this.ConstraintScope(this.ownTypeParts[i]));
            }
        }

        type = taken ? this.FormRoot(operation, operation.Left, operation.Right, ref kind, ref cause) : type;
        this.CloseOwnTypes(own);
        return type;
    }

    // SPEC 13.4: the Type an operand without one is checked against beside a counterpart of terminal Type `terminal`, Origins aside: the
    // Types of its typed parts stand at their places wherever they agree with `terminal` in structure (PlaceType).
    private BoundType? OriginsAside(Koto operand, BoundType? terminal)
    {
        if (terminal is not { CarriesAnyOrigin: true })
        {
            return terminal;
        }

        var start = this.positionParts.Count;
        this.AddResultPart(operand);
        var conflict = ComparisonFailureKind.None;
        var type = this.PlaceType(start, this.positionParts.Count, terminal, late: false, ref conflict);
        this.ClosePosition(start);
        return conflict == ComparisonFailureKind.Shape ? terminal : type ?? terminal;
    }

    // SPEC 13.4: a comparison, whose operands need no expected Type: one without a Type of its own takes the other's terminal Type, on
    // whichever side it stands, or, where neither has one, the Type they form together. Only the binding runs from the operand that has a
    // Type: the operands are evaluated in their written order.
    private BoundType? BindComparison(BinaryKoto comparison, BindingScope scope)
    {
        HirTables.WriteComparisonActive(comparison, active: false);
        var left = this.BindOperand(comparison, comparison.Left, scope);
        BoundType? right = null;
        var decision = default(OperatorApplicability);
        var asked = this.Deferred(comparison.Left);
        if (asked)
        {
            right = this.BindOperand(comparison, comparison.Right, scope);
            if (!this.Deferred(comparison.Right))
            {
                right = this.ReadReferent(comparison.Right, right);
                decision = right is null ? default : this.OperatorApplicabilityOf(comparison, null, right, scope);
                left = this.ReadReferent(comparison.Left, this.BindNode(comparison.Left, scope, this.OriginsAside(comparison.Left, decision.Counterpart)));
                return this.CompleteOperands(comparison, left, right, scope, decision);
            }

            left = this.BindNode(comparison.Left, scope, this.OriginsAside(comparison.Left, this.OperandsType(comparison)));
        }

        left = this.ReadReferent(comparison.Left, left);
        decision = this.OperatorApplicabilityOf(comparison, left, null, scope);
        if (!asked && decision.Counterpart is { CarriesAnyOrigin: true })
        {
            asked = true;
            right = this.BindOperand(comparison, comparison.Right, scope);
        }

        if (!asked || (right is null && !this.PartFailed(comparison.Right)))
        {
            right = this.BindNode(comparison.Right, scope, asked ? this.OriginsAside(comparison.Right, decision.Counterpart) : decision.Counterpart);
        }

        return this.CompleteOperands(comparison, left, this.ReadReferent(comparison.Right, right), scope, decision);
    }

    // SPEC 13.3.4: a decision made from one operand that gave the other no Type (it is Never, which fits the other, or it has none, its own
    // verdict) is made with both.
    private BoundType? CompleteOperands(BinaryKoto operation, BoundType? left, BoundType? right, BindingScope scope, OperatorApplicability decision)
    {
        if (decision.Failure == BindingFailure.None && decision.ExpectedOperand is null && right is not null)
        {
            decision = this.OperatorApplicabilityOf(operation, left, right, scope);
        }

        return decision.Failure != BindingFailure.None ? this.FailOperator(operation, operation, decision)
            : left is null || right is null ? Complete(operation, null) : this.CompleteBinary(operation, left, right, scope, decision);
    }
}
