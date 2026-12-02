// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns unary and binary operator binding: syntax, scope and expected Type enter; bound Types, adaptations and failures leave, and a
// write's undecided-placement verdict (its plan row's Mode, HirTables.UndecidedPlacement).
// Operand binding, destination authority, fitting and operator completion retain their order. Arithmetic selection and
// comparison composition keep their existing owners. This owner neither emits code nor formats diagnostics.
public sealed partial class Binding
{
    // SPEC 13.7.1, 13.7.2, 23.1.2 (DECISIONS R5-M195): whether a write's placed value is one Binding did not decide, by the write's own
    // facts: `=`'s value, whose fit failed (a Type mismatch, an Origin or Owned fit, a fit's limit: the write's failure), or an update's
    // computed value, whose route rests (no Type and no failure: a built-in operator over an operand of no Type, or an arithmetic route
    // that gave no result, DECISIONS R7-M190). `=` has no rest arm: a resting `=` places its Right, which publishes its own Error. The
    // update arm's "no failure" is R5-M195's staged exclusion (O-241 (a)): a rejected update's computed value is undecided too, but the
    // update stays an Error until rejected updates are covered, which removes the condition. The writer reads it where BindBinary admits
    // the write and where an admitted routed update's route gave no result (CompleteRoutedUpdate), the accessor on the write's final
    // facts (HirTables.UndecidedPlacement).
    internal static bool Undecided(BinaryKoto write) => write.Akind == KotoKind.Equals ? HirTables.Failure(write) != BindingFailure.None
        : HirTables.Failure(write) == BindingFailure.None && HirTables.TypeOf(write) is null;

    // SPEC 13.3.1: a primitive without arithmetic (bool, Unit, char, string) or safe reference layers ending in string.
    // Never fitting needs a valid counterpart Type; it is not numeric capability. Pointer displacement follows SPEC 5.3.
    private static bool NonNumericOperand(BoundType type)
        => (type.Kind == BoundTypeKind.Primitive && !type.IsNumeric && !ReferenceEquals(type, BoundType.Never)) || ReferenceEquals(ComparisonReferent(type), BoundType.String);

    // The write whose undecided placement's value a node is (HirTables.UndecidedPlacement): `=`'s Right, the value it places derived from
    // the write's fit failure.
    private static BinaryKoto? MisfitWrite(Koto node)
        => node.Parent is BinaryKoto { Akind: KotoKind.Equals } write && ReferenceEquals(write.Right, node) && HirTables.UndecidedPlacement(write) ? write : null;

    // The one writer of UndecidedPlacement's verdict, the write's plan row's Mode, written at each binding of the write where BindBinary's
    // one destination check (CheckDestination, then the Holder admission) admitted a typed target: a row only for an undecided placement;
    // any other binary keeps its row. A write refused there, or whose target Binding did not type, is not one. `=` and an update alike.
    private static void SetUndecidedPlacement(BinaryKoto binary, bool undecided)
    {
        if (binary.Akind is >= KotoKind.Equals and <= KotoKind.GreaterThanGreaterThanEquals)
        {
            HirTables.PlanFor(binary, undecided).Mode = undecided ? (byte)1 : (byte)0;
        }
    }

    private bool IsGenericInteger(BoundType? type, BindingScope scope, QuerySite site)
        => type is { IsProofDecided: true } &&
            this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.PrimitiveInteger)), scope, site) == ConstraintProof.Proven;

    // SPEC 8.7.4, 3.1.1: Wrapping<T> over a Type proven PrimitiveInteger has the wrapping integer operators, unary minus for
    // every instantiation, the generic literals 0 through 127 and the conversions to and from T; each instance uses its Scalar.
    private bool IsGenericWrapping(BoundType? type, BindingScope scope, QuerySite site)
        => type is { Kind: BoundTypeKind.Constructed, Components.Count: 1 } && type.Symbol?.LibraryDeclaration == KimiDeclarationId.Wrapping &&
            this.IsGenericInteger(type.Components[0], scope, site);

    // An integer Type, concrete or generic: the Types that positions, range boundaries, lengths and shift counts accept.
    private bool IsIntegerOperand(BoundType? type, BindingScope scope, QuerySite site) => type is { IsInteger: true } || this.IsGenericInteger(type, scope, site);

    // A Type with the integer operators (SPEC 13.3.1): an integer or wrapping integer Type, concrete or generic.
    private bool IsArithmeticInteger(BoundType? type, BindingScope scope, QuerySite site)
        => type is { HasIntegerArithmetic: true } || this.IsGenericInteger(type, scope, site) || this.IsGenericWrapping(type, scope, site);

    private BoundType? BindUnary(UnaryKoto unary, BindingScope scope, BoundType? expected)
    {
        if (unary is FromEndIndexKoto fromEnd)
        {
            return this.BindFromEnd(fromEnd, scope, expected);
        }

        if (unary is MacroKoto)
        {
            return unary.Operand is InvocationKoto { Method: IdentifierNameKoto { IdentifierName: "tryWrite" } }
                ? this.BindTryWrite(unary, scope) : this.BindAbort(unary, scope);
        }

        if (this.TryArithmetic(unary, scope, out var arithmeticResult))
        {
            return arithmeticResult;
        }

        if (unary.Akind is KotoKind.PrefixMinus or KotoKind.PrefixPlus && unary.Operand is NumberLiteralKoto number)
        {
            if (this.TakesGenericLiterals(expected, scope, unary))
            {
                if (!number.IsInteger)
                {
                    return this.RecordDecidedMismatch(unary, unary, new(null, MismatchForm.FloatingPointLiteral), expected!); // SPEC 12.3.1, 8.7.4.
                }

                if (!FitsGenericInteger(number, unary.Akind == KotoKind.PrefixMinus))
                {
                    return this.Record(unary, BindingFailure.InvalidLiteral, []);
                }

                Complete(number, expected);
                return Complete(unary, expected);
            }

            // A directly signed literal is fitted as a signed value (SPEC 12.3).
            var type = DefaultLiteralType(number, expected);
            if (!LiteralCategoryMatches(number, type) && !(ReferenceEquals(number, this.floatingIntegerLiteral) && type.IsFloatingPoint))
            {
                return this.RecordTypeMismatch(unary, unary, new(null, number.IsInteger ? MismatchForm.IntegerLiteral : MismatchForm.FloatingPointLiteral), type);
            }

            if (!FitsLiteral(number, type, unary.Akind == KotoKind.PrefixMinus))
            {
                return this.Record(unary, BindingFailure.InvalidLiteral, []);
            }

            Complete(number, type);
            return Complete(unary, type);
        }

        // SPEC 12.3, 13.3.4: only a literal-only operand takes the expected Type; any other operand is typed on its own, once.
        var operand = this.BindNode(unary.Operand, scope, unary.Akind == KotoKind.Not ? BoundType.Boolean : unary.Akind != KotoKind.Dereference && IsUnfittedLiteral(unary.Operand) ? expected : null);
        if (unary.Akind is KotoKind.Not or KotoKind.PrefixPlus or KotoKind.PrefixMinus)
        {
            operand = this.ReadReferent(unary.Operand, operand); // SPEC 3.3: a value operand denotes its Copy referent.
        }

        if (operand is null)
        {
            return Complete(unary, null);
        }

        switch (unary.Akind)
        {
            case KotoKind.Not:
                return this.FitsType(operand, BoundType.Boolean) ? Complete(unary, BoundType.Boolean) : this.RecordTypeMismatch(unary, unary, operand, BoundType.Boolean);
            case KotoKind.PrefixPlus or KotoKind.PrefixMinus:
                var decision = this.OperatorApplicabilityOf(unary, operand, null, scope);
                return decision.Failure == BindingFailure.None ? Complete(unary, operand) : this.FailOperator(unary, unary, decision);
            case KotoKind.PrefixPlusPlus or KotoKind.PrefixMinusMinus or KotoKind.PostfixIncrement or KotoKind.PostfixDecrement:
                // SPEC 13.7.1, 23.1.2: the route reads no verdict of the destination, so it is judged whatever the destination gave, its
                // record beside the destination's, in the read Type a located target has (DesignatesDestination); a refused update keeps
                // no Type. Increment and decrement apply to integer and wrapping integer Types, never to floats (SPEC 13.2).
                var refused = !this.CheckDestination(unary, unary.Operand, operand, scope) || !this.FitsUpdateResult(unary, unary.Operand, operand);
                if (refused && !this.DesignatesDestination(unary.Operand))
                {
                    return Complete(unary, null);
                }

                var update = this.OperatorApplicabilityOf(unary, this.UpdateOperand(unary, unary.Operand, operand), null, scope);
                return update.Failure != BindingFailure.None ? this.FailOperator(unary, unary, update) : Complete(unary, refused ? null : operand);
            case KotoKind.Dereference:
                // SPEC 5.2: *p denotes a Place of the pointee Type; the unsafe context is checked by control flow.
                return operand.IsPointer ? Complete(unary, operand.Components[0]) : this.Fail(unary, BindingFailure.TypeMismatch);
            default:
                return this.Fail(unary, BindingFailure.Internal);
        }
    }

    private BoundType? BindBinary(BinaryKoto binary, BindingScope scope, BoundType? expected)
    {
        var kind = binary.Akind;
        if (Parser.IsComparison(kind))
        {
            binary.ComparisonActive = false;
        }

        var assignment = kind is >= KotoKind.Equals and <= KotoKind.GreaterThanGreaterThanEquals;
        SetUndecidedPlacement(binary, undecided: false);
        if (kind == KotoKind.Equals)
        {
            HirTables.WriteHolderWrite(binary, false); // SPEC 5.7: each binding writes the fact, false until its judgment (JudgeHolderWrite).
        }

        if (this.TryArithmetic(binary, scope, out var arithmeticResult, out var independent))
        {
            return assignment ? this.CompleteRoutedUpdate(binary, arithmeticResult, scope) : arithmeticResult;
        }

        if (kind is KotoKind.Conversion or KotoKind.As or KotoKind.Is)
        {
            this.BindNode(binary.Left, scope);
            this.BindType(binary.Right, scope);
            return this.Fail(binary, BindingFailure.Unsupported, true);
        }

        var operation = OperatorKind(binary);
        var shift = operation is KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan;
        if (!assignment && !shift && IsUnfittedLiteral(binary.Left) && !IsUnfittedLiteral(binary.Right))
        {
            return this.BindBinaryFromRight(binary, scope, expected);
        }

        var context = Parser.IsComparison(kind) || assignment ? null : expected;
        if (kind is KotoKind.And or KotoKind.Or)
        {
            context = BoundType.Boolean;
        }

        var bound = this.BindNode(binary.Left, scope, context);
        // SPEC 5.7 Writing a Field (h31; DECISIONS R7-M195): the source of a write to an owning raw layer's Place, or an enclosing one, is a
        // `raw/T`, no fit by Origins applying: its destination Type is the Left's read Type with no Origin at the layers (ReplaceHolder).
        var holder = kind == KotoKind.Equals && bound is not null ? this.HolderPlace(binary.Left) : null;
        var left = !assignment ? this.ReadReferent(binary.Left, bound) : kind != KotoKind.Equals ? this.UpdateOperand(binary, binary.Left, bound)
            : holder is null ? bound : this.ReplaceHolder(holder, bound!, null);
        // SPEC 15.1.6 (R7-E4 rulings 8, 9, 15): an `=` that names a reference binding's mode (ReferenceBindingAssignment's one decision: an
        // `=` to a non-reassignable binding, whatever the value) records it ahead of the value's fit; an `=` to a reassignable one is a
        // rebind, bound and judged below as any `=`. An update names the mode at its destination check, its route judged below.
        var referenceBinding = kind == KotoKind.Equals ? ReferenceBindingAssignment(binary.Left, bound, binary) : null;
        if (referenceBinding is { } binding && IsUnfittedLiteral(binary.Right))
        {
            this.BindNode(binary.Right, scope, bound!.SafeReferent);
            return this.RecordWrite(binary, binding, binary.Left);
        }

        // SPEC 13.7.1, 13.7.2, 23.1.2: a write's value takes its expected Type, and its route and fit their Types, from a target that
        // designates a destination only (DesignatesDestination); a target that designates none gives its value no expectation. SPEC 13.3.4:
        // the route takes both terminal Types, so its one decision reads the right's independent Type where TryArithmetic typed it, and a
        // right that defeats every row fails the operation, never a fit.
        var located = !assignment || this.DesignatesDestination(binary.Left);
        var decision = this.OperatorApplicabilityOf(binary, left, independent, scope);
        var counterpart = located && ReferenceEquals(decision.ExpectedOperand, binary.Right) ? decision.Counterpart : null;
        var right = this.BindExpected(binary.Right, scope, counterpart, assignment ? binary.Left : null);
        if (referenceBinding is { } assigned)
        {
            return this.RecordWrite(binary, assigned, binary.Left);
        }

        right = !assignment || shift ? this.ReadReferent(binary.Right, right) : right;
        // SPEC 13.7.1, 13.7.2, 23.1.2: whether the destination admits the write reads the target only, never the value, and the route and
        // the value's fit read no verdict of it, so each is judged whatever the other gave, its records beside the other's, in the Types a
        // located target has (DesignatesDestination); a refused node keeps no Type. SPEC 5.7: a write that puts a pointer in an owning raw
        // layer needs an unsafe context, which the value decides (JudgeHolderWrite).
        var refused = assignment && bound is not null &&
            (!this.CheckDestination(binary, binary.Left, bound, scope) || (kind != KotoKind.Equals && !this.FitsUpdateResult(binary, binary.Left, bound)));
        if (refused && !located)
        {
            return Complete(binary, null);
        }

        if (!refused && holder is not null)
        {
            this.JudgeHolderWrite(holder, binary.Right, binary);
        }

        // SPEC 13.3.4: a decision made without the right's Type, over a left that is Never (it fits the right) or missing (the right's own
        // verdict), is made with it; one that read TryArithmetic's independent Type judged the same terminal Types, so it is made once.
        if (decision.Failure == BindingFailure.None && independent is null && right is not null && (left is null || ReferenceEquals(left, BoundType.Never)))
        {
            decision = this.OperatorApplicabilityOf(binary, left, right, scope);
        }

        var result = decision.Failure != BindingFailure.None ? this.FailOperator(binary, binary, decision)
            : left is null || right is null ? Complete(binary, null) : this.CompleteBinary(binary, left, right, scope, decision);
        // An admitted typed target's failure recorded since its destination check is its value's fit, and an update completed without a
        // Type or failure rests on an operand (Undecided): a reference binding's mode record returns above.
        SetUndecidedPlacement(binary, undecided: !refused && left is not null && Undecided(binary));
        return refused ? Complete(binary, null) : result;
    }

    // A literal may receive a Type from the known right operand only after that ordered operation is legal.
    private BoundType? BindBinaryFromRight(BinaryKoto binary, BindingScope scope, BoundType? expected)
    {
        var logical = binary.Akind is KotoKind.And or KotoKind.Or;
        var right = this.ReadReferent(binary.Right, this.BindNode(binary.Right, scope, logical ? BoundType.Boolean : null));
        var decision = right is null ? default : this.OperatorApplicabilityOf(binary, null, right, scope);
        var context = ReferenceEquals(decision.ExpectedOperand, binary.Left) ? decision.Counterpart : null;
        if (right is null && !Parser.IsComparison(binary.Akind))
        {
            context = expected;
        }

        var left = this.BindNode(binary.Left, scope, context);
        if (decision.Failure != BindingFailure.None)
        {
            return this.FailOperator(binary, binary, decision);
        }

        if (left is null || right is null)
        {
            return Complete(binary, null);
        }

        if (decision.ExpectedOperand is null)
        {
            decision = this.OperatorApplicabilityOf(binary, left, right, scope);
        }

        return decision.Failure == BindingFailure.None ? this.CompleteBinary(binary, left, right, scope, decision)
            : this.FailOperator(binary, binary, decision);
    }

    // SPEC 15.1.6, 13.7.1, 13.3.4: the operand a compound assignment's or update's route reads. An update of a reference binding, whose mode
    // its destination check records (ReferenceBindingAssignment, the one predicate both read), computes in the read Type its layers reach,
    // a query that writes no adaptation (a raw pointer is no read Type, so its own Type stays); any other update reads its destination's
    // Type, as the admitted path does.
    private BoundType? UpdateOperand(Koto operation, Koto target, BoundType? type)
        => ReferenceBindingAssignment(target, type, operation) is not null && this.ReadTypeReferent(type, target) is { } read ? read : type;

    // SPEC 13.7.1, 13.7.2, 23.1.2: whether a write's target designates a destination, a Place (IsBarePlace) or a Property access, whose
    // destination and read Types stand whatever its permission, so a refused write's value fit and route are still judged in them. A
    // target that designates neither (a Temporary Value: a call result, a literal, an element of a Never receiver) has no destination or
    // read Type, so a refused write's value fit and route over it rest on the destination's record.
    private bool DesignatesDestination(Koto target)
        => this.IsBarePlace(target) || KotoHelper.UnwrapParentheses(target).BoundSymbol?.Property is not null;

    // SPEC 13.7.1, 3.4, 15.1.5: the one destination check of an assignment, compound assignment, increment or decrement, run once the
    // operands and route have bound, whatever they gave: the target is located with write permission under the path, `let`/`var` and
    // Property permissions. It reads the target, never the value's Type. A write whose code is a reference binding's mode
    // (ReferenceBindingAssignment's one decision, SPEC 15.1.6) records it.
    private bool CheckDestination(Koto operation, Koto target, BoundType type, BindingScope scope)
    {
        if (!this.ValidPropertyWritePath(target, scope))
        {
            this.FailWrite(operation, target);
            return false;
        }

        if (ReferenceBindingAssignment(target, type, operation) is { } referenceBinding)
        {
            this.RecordWrite(operation, referenceBinding, target);
            return false;
        }

        var write = operation is BinaryKoto { Akind: KotoKind.Equals };
        if (!this.Writable(target) &&
            !(write && (CanInitializeLocal(target, scope) || (IsSpecialField(target, out var constructor) && constructor.IsConstructor))))
        {
            this.FailWrite(operation, target);
            return false;
        }

        return true;
    }

    // SPEC 13.7.1, 13.7.2: a compound assignment through an arithmetic route (TryArithmetic) has its destination checked whatever the route
    // gave, then fits the route's result to the destination Type: a Property's setter input, else the Place's. A route that gave no result
    // over an admitted typed target (an operand rests, or its selected requirement call is not bound) leaves the write's placed value
    // undecided (Undecided; DECISIONS R5-M195, R7-M190).
    private BoundType? CompleteRoutedUpdate(BinaryKoto binary, BoundType? computed, BindingScope scope)
    {
        if (binary.Left.BoundType is not { } target || !this.CheckDestination(binary, binary.Left, target, scope))
        {
            return Complete(binary, null);
        }

        if (computed is null)
        {
            var rest = Complete(binary, null);
            SetUndecidedPlacement(binary, undecided: Undecided(binary));
            return rest;
        }

        var destination = this.PropertyUpdateDestination(binary.Left) ?? target;
        return this.FitsValueAt(computed, destination, binary, binary, out var failure)
            ? Complete(binary, BoundType.Unit) : this.FailMismatch(binary, binary, computed, destination, failure);
    }

    // SPEC 13.7.1: compound assignment, increment and decrement compute in the read Type; the result is fitted to a Property's destination
    // Type. An arithmetic route fits its own result (CompleteRoutedUpdate).
    private bool FitsUpdateResult(Koto operation, Koto target, BoundType read)
    {
        if (this.PropertyUpdateDestination(target) is not { } destination || this.FitsValueAt(read, destination, operation, target, out var failure))
        {
            return true;
        }

        this.FailMismatch(operation, target, read, destination, failure);
        return false;
    }

    // Completes the already judged operation: fit its other operand, enforce implementation boundaries, or select its existing plan.
    private BoundType? CompleteBinary(BinaryKoto binary, BoundType left, BoundType right, BindingScope scope, OperatorApplicability decision)
    {
        var operation = OperatorKind(binary);
        if (ReferenceEquals(decision.ExpectedOperand, binary.Left) && decision.Counterpart is { } fitted)
        {
            left = fitted;
        }

        if (Parser.IsComparison(operation))
        {
            return this.CompleteComparison(binary, left, right, scope, decision);
        }

        var assignment = binary.Akind is >= KotoKind.Equals and <= KotoKind.GreaterThanGreaterThanEquals;
        var result = assignment ? BoundType.Unit : left;
        if (operation is KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan)
        {
            var count = this.ShiftCountApplicability(right, scope, binary);
            return count.Failure == BindingFailure.None ? Complete(binary, result) : this.FailOperator(binary, binary.Right, count);
        }

        if (operation is KotoKind.And or KotoKind.Or)
        {
            return !this.FitsType(left, BoundType.Boolean) ? this.FailMismatch(binary, binary.Left, left, BoundType.Boolean, ComparisonFailure.Shape)
                : !this.FitsType(right, BoundType.Boolean) ? this.FailMismatch(binary, binary.Right, right, BoundType.Boolean, ComparisonFailure.Shape)
                : Complete(binary, BoundType.Boolean);
        }

        if (left.IsPointer && operation is KotoKind.Plus or KotoKind.Minus)
        {
            return ReferenceEquals(right, BoundType.ISize) || ReferenceEquals(right, BoundType.Never)
                ? Complete(binary, result) : this.FailMismatch(binary, binary.Right, right, BoundType.ISize, ComparisonFailure.Shape);
        }

        if (!this.FitsValueAt(right, left, binary, binary.Right, out var fit))
        {
            return this.FailMismatch(binary, binary.Right, right, left, fit);
        }

        if (binary.Akind == KotoKind.Equals)
        {
            return Complete(binary, BoundType.Unit);
        }

        if (decision.Requirement?.Contract == this.Library.PrimitiveInteger && decision.Proof == ConstraintProof.Proven)
        {
            return Complete(binary, result);
        }

        if (left.IsNumeric)
        {
            // A valid wide division remains an implementation boundary, independently of operator applicability.
            return left.Width == 128 && operation is KotoKind.Slash or KotoKind.Percent
                ? this.Fail(binary, BindingFailure.Unsupported, true) : Complete(binary, result);
        }

        // The operator table admits no other left here (OperatorApplicabilityOf): a Never left has no provider at the decision.
        return this.Fail(binary, BindingFailure.Internal);
    }
}
