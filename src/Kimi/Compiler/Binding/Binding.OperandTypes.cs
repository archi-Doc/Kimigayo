// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Operand Types (SPEC 12.3.1, 13.3.1, 13.4): the Type each operand of an operation is bound at.
// - Responsibility: asking an operand whether it has a Type of its own (BindOperand); the Type operands without one take together, or one
//   takes alone (OperandsType, BindAlone); the one an operand takes beside the other's terminal Type (OriginsAside); and the order of the
//   built-in route of every operation but an assignment, `not`, `and` and `or` (BindOperands).
// - Inputs: the operation, its scope, its expected Type, and the terminal Type its route admits (OperatorApplicabilityOf's Counterpart).
// - Outputs: both operands bound, each once: at no expected Type where it has a Type of its own, else at the other's, the expected or the
//   common one; or an operation whose operands all wait, a waiting nested call itself at a classified position (DeferNestedCall).
// - Invariants: an operand is asked as a source of a selection is: bound with no expected Type while its operation is its decider
//   (collectingElements, DecidedLater), it waits exactly where it has none (Deferred): an untyped literal, a Tuple, array, fill or
//   Dictionary literal, a Case, a nested call that is not independently typable, a selection, `do` or `loop` none of whose sources
//   has one, and an operation all of whose operands wait. An operand that waited holds nothing bound that its later binding forms again,
//   and it is asked once: asking it again reads that it waits, so nested operations bind in linear time.
// - A range asks its written boundaries, and `^x` its operand, alike, and waits where one does (WaitsAtPosition, Binding.Ranges;
//   IsOperation); boundaries are independent of each other (SPEC 4.6.2), so their own rules give each its Type (BindPositionOperand).
// - A written borrow `n@ref` or `n@uniq` waits where its operand is literals alone (BindBorrowed; SPEC 10.8); its value is a borrow value.
// - Prohibitions: no second classification of an operand by its form, no trial binding and no record of its own here.
public sealed partial class Binding
{
    // Whether an operation is asking its operands for their Types (BindOperand).
    private bool AsksOperands => this.collectingElements is BinaryKoto or UnaryKoto or RangeKoto;

    // SPEC 10.5.1, 12.3.1: whether the node is an expression formed from operands that an expected Type reaches, so that it waits for a
    // Type where they do, as a nested call: an operation of the built-in route (BindOperands), a range or `^x` (WaitsAtPosition), or a
    // written borrow (BindBorrowed).
    private static bool IsOperation(Koto node) => node is RangeKoto or FromEndIndexKoto || IsNumericOperation(node) || BareBorrow(node) is not null;

    // The written operands of an operation (IsOperation): null for a unary one's second and for an omitted boundary.
    private static (Koto? First, Koto? Second) OperandsOf(Koto operation) => operation switch
    {
        ConversionKoto borrow => (borrow.Left, null), // A written borrow.
        BinaryKoto binary => (binary.Left, binary.Right),
        RangeKoto range => (range.Start, range.End),
        _ => (((UnaryKoto)operation).Operand, null),
    };

    // SPEC 12.3.1: whether the node is an operation of the built-in route that waits for a Type where its operands do (BindOperands).
    private static bool IsNumericOperation(Koto node) => node switch
    {
        UnaryKoto => node.Akind is KotoKind.PrefixPlus or KotoKind.PrefixMinus,
        BinaryKoto => node.Akind is KotoKind.Asterisk or (>= KotoKind.Slash and <= KotoKind.GreaterThanGreaterThan) or (>= KotoKind.Ampersand and <= KotoKind.Bar),
        _ => false,
    };

    // SPEC 13.4: whether the node, through the forms that deliver it, is an operand of the operation now asking its operands.
    private bool IsAskedOperand(Koto node)
    {
        if (!this.AsksOperands)
        {
            return false;
        }

        while (node.Parent is { } parent && !ReferenceEquals(parent, this.collectingElements))
        {
            if (!ReferenceEquals(DeliveredOperand(parent), node))
            {
                return false;
            }

            node = parent;
        }

        return node.Parent is not null;
    }

    // SPEC 13.3.1, 13.4: binds an operand with the operation as its decider: the Type it has of its own, or null where it has none and
    // waits (Deferred), or where it failed.
    private BoundType? BindOperand(Koto operation, Koto operand, BindingScope scope)
    {
        if (HirTables.State(operand) == BindingState.Unresolved && this.Deferred(operand))
        {
            return null;
        }

        var collecting = this.collectingElements;
        this.collectingElements = operation;
        var type = this.BindNode(operand, scope);
        this.collectingElements = collecting;
        return type;
    }

    // SPEC 14.9.2 step 3: the Type waiting operands take together with none from outside (PlaceAlone), which is their operation's.
    private BoundType? AloneType(Koto first, Koto? second, BindingScope scope)
    {
        var start = this.positionParts.Count;
        this.AddResultPart(first);
        if (second is not null)
        {
            this.AddResultPart(second);
        }

        var type = this.PlaceAlone(start, scope, first);
        this.ClosePosition(start);
        return type;
    }

    // SPEC 13.3.4: binds a waiting operand at the Type it takes alone; null where it does not wait or takes none.
    private BoundType? BindAlone(Koto operation, Koto operand, BindingScope scope)
        => this.Deferred(operand) && this.OperandsType(operation, operand, null) is { } type
            ? this.BindAside(operand, scope, type) : null;

    // SPEC 13.3.1, 13.4, 14.9.2 steps 2-3: the Type operands without one take as the sources of a selection without an expected Type do
    // (one operand, alone, as its one source): the Type their parts form (FormRoot), the waiting calls typed by their own literals'
    // defaults taking their Types first. Null where they form none; a conflict or a call without a Type is then recorded where the
    // operands are bound without one.
    private BoundType? OperandsType(Koto operation, Koto first, Koto? second)
    {
        var own = this.ownTypeParts.Count;
        var kind = ComparisonFailureKind.None;
        Koto? cause = null;
        var type = this.FormRoot(operation, first, second, ref kind, ref cause);
        var taken = false;
        for (var i = own; i < this.ownTypeParts.Count; i++)
        {
            if (this.ownTypeParts[i] is (var part, null, _) && this.TypedByDefaults(part))
            {
                taken = true;
                _ = this.OwnType(part, this.ConstraintScope(part));
            }
        }

        type = taken ? this.FormRoot(operation, first, second, ref kind, ref cause) : type;
        this.CloseOwnTypes(own);
        return type;
    }

    // SPEC 13.4, 14.9.2 step 2: binds a waiting operand at the Type it takes beside `terminal` (OriginsAside), the root of whose place it is (EndPlace).
    private BoundType? BindAside(Koto operand, BindingScope scope, BoundType? terminal)
        => this.EndPlace(PartCore(operand), this.BindNode(operand, scope, this.OriginsAside(operand, terminal)));

    // SPEC 13.4: the Type an operand without one is checked against beside a counterpart of terminal Type `terminal`, Origins aside: the
    // Types of its typed parts stand at their places wherever they agree with `terminal` in structure (PlaceType).
    private BoundType? OriginsAside(Koto operand, BoundType? terminal)
    {
        if (terminal is not { CarriesOrigin: true })
        {
            return terminal;
        }

        var start = this.positionParts.Count;
        this.AddResultPart(operand);
        var conflict = ComparisonFailureKind.None;
        var type = this.PlaceType(start, this.positionParts.Count, terminal, late: false, PlaceAt(PartCore(operand)), ref conflict);
        this.ClosePosition(start);
        return conflict == ComparisonFailureKind.Shape ? terminal : type ?? terminal;
    }

    // SPEC 12.3.1: the Type a built-in operation's operands take from its expected Type where none has one of its own: a built-in numeric
    // one's (at `ref/U`, U's); no other expected Type reaches them.
    private BoundType? NumericExpectation(BoundType? expected, BindingScope scope, QuerySite site)
        => expected is not null && this.ExpectedTypeOf(expected) is { } type && this.BuiltinNumeric(type, scope, site) ? type : null;

    // SPEC 10.8 Semantics, 10.5.1: binds the operand of a written borrow `n@s`. One that is literal-only, or a selection, `do` or `loop` whose
    // sources other than Never are, has no Type of its own: it takes the T of an expected `s/T`; without an expected Type at a classified
    // position the borrow waits for its position's Type, as a nested call does; else the operand takes the Type it has alone. Any other
    // operand keeps its own Type. A literal shows by its form, control flow once it is asked (BindOperand). Null where the borrow waits
    // or the operand failed.
    private BoundType? BindBorrowed(ConversionKoto conversion, SemanticsKind borrow, BindingScope scope, BoundType? expected)
    {
        var operand = conversion.Left;
        var flow = ControlFlowExpression(operand) is not null;
        var type = flow ? this.BindOperand(conversion, operand, scope) : null;
        if (flow && (type is not null || !this.Deferred(operand)))
        {
            return type;
        }

        var start = this.positionParts.Count;
        this.AddResultPart(operand);
        var literal = this.LiteralsAlone(start);
        if (literal && expected is null && this.AtClassifiedPosition(conversion))
        {
            this.DeferNestedCall(conversion, null, this.AloneType(operand, null, scope) is { } alone ? this.types.Reference(borrow, alone, this.SlotOrigin(operand, LendingUse(borrow))) : null);
            return null;
        }

        var referent = literal ? this.BorrowedAt(borrow, expected) : null;
        type = flow ? this.BindAside(operand, scope, referent ?? this.OperandsType(conversion, operand, null)) : this.BindNode(operand, scope, referent);
        if (type is null && this.AwaitsCall(conversion))
        {
            this.EndAwait(conversion); // As BindOperands: it gets no Type, so it rests on the operand that failed (PartFailed).
        }

        return type;
    }

    // SPEC 10.8 Semantics: the T that an expected `s/T` gives the literal operand of a written borrow of the same `s`; null at any other Type,
    // and where T has a borrow value's outer Semantics, which no literal fits (ExpectedTypeOf).
    private BoundType? BorrowedAt(SemanticsKind borrow, BoundType? type)
        => type is { Kind: BoundTypeKind.Semantics, Components: [var referent] } && type.Semantics == borrow && !this.HasBorrowSemantics(referent) ? referent : null;

    // SPEC 12.3.1, 13.3.1, 4.6.1, 4.6.2, 10.8: the Type that `type` gives each operand of an operation (IsOperation), null for one it does not
    // reach: a shift's count, an omitted boundary, a borrow's operand at a Type that takes the borrow it is alone. False where the
    // operation has no value of that Type, so none is reached.
    private bool OperandTypesAt(Koto operation, BoundType type, BindingScope scope, out BoundType? first, out BoundType? second)
    {
        if (operation is RangeKoto range)
        {
            var shaped = this.IsRangeShape(range, type);
            (first, second) = (range.Start is null ? null : ExpectedChild(range, 0, type), range.End is null ? null : ExpectedChild(range, 1, type));
            return shaped && (first is not null || Omitted(type.Components[0], this.StartType)) && (second is not null || Omitted(type.Components[1], this.EndType));
        }

        if (BareBorrow(operation) is { } borrow)
        {
            (first, second) = (this.BorrowedAt(borrow, type), null);
            return first is not null || (this.RecordedPart(operation).Alone is { } alone && this.AdmitsAt(alone, type, operation, scope));
        }

        if (operation is FromEndIndexKoto)
        {
            (first, second) = (this.FromEndOffsetType(type), null);
            return first is not null && (IsOpenAtom(first) || this.IsIntegerOperand(first, scope, operation));
        }

        var kind = OperatorKind(operation);
        first = type;
        second = operation is BinaryKoto && kind is not (KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan) ? type : null;
        return this.BuiltinNumeric(type, scope, operation) && this.LeftOperatorApplicability(type, kind, scope, operation).Failure == BindingRequirement.None;

        static bool Omitted(BoundType position, BoundType omitted) => ReferenceEquals(position, omitted) || IsOpenAtom(position);
    }

    // SPEC 12.3.1, 13.3.1, 13.4: the operands of a built-in operation, one of a unary one (`second` null). One without a Type of its own
    // takes the other's terminal Type, on whichever side it stands. Where neither has one, or the other is Never, a built-in numeric
    // expected Type reaches them (no comparison's), else the operation waits for its position's Type as a nested call does, else they
    // take the Type they form together. A shift's count has no part in this: it is bound alone. Only the binding runs from the operand
    // that has a Type: the operands are evaluated in their written order. `decision` is the operator's over both. False where the
    // operation waits.
    private bool BindOperands(
        Koto operation, Koto first, Koto? second, BindingScope scope, BoundType? expected, out BoundType? left, out BoundType? right, out OperatorApplicability decision)
    {
        var shift = OperatorKind(operation) is KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan;
        left = this.ReadReferent(first, this.BindOperand(operation, first, scope));
        right = second is null ? null : this.ReadReferent(second, shift ? this.BindNode(second, scope) : this.BindOperand(operation, second, scope));
        decision = this.OperatorApplicabilityOf(operation, left, right, scope);
        var leftWaits = left is null && this.Deferred(first);
        var rightWaits = second is not null && !shift && right is null && this.Deferred(second);
        if (!leftWaits && !rightWaits)
        {
            if (right is not null && ReferenceEquals(decision.ExpectedOperand, second) && decision.Counterpart is { CarriesOrigin: false } counterpart)
            {
                right = this.ReadReferent(second!, this.BindNode(second!, scope, counterpart)); // Its misfit there is its own record.
            }

            return true;
        }

        var together = second is null || (shift ? right is not null : (leftWaits || ReferenceEquals(left, BoundType.Never)) && (rightWaits || ReferenceEquals(right, BoundType.Never)));
        var comparison = Parser.IsComparison(operation.Akind);
        var (waiting, other) = leftWaits ? (first, rightWaits ? second : null) : (second!, null);
        if (together && !comparison && expected is null && this.AtClassifiedPosition(operation))
        {
            return !this.DeferNestedCall(operation, null, ComparisonReferent(this.AloneType(waiting, other, scope)));
        }

        var common = comparison ? null : this.NumericExpectation(expected, scope, operation);
        common ??= together ? this.OperandsType(operation, waiting, other) : null;
        if (leftWaits)
        {
            left = this.ReadReferent(first, this.BindAside(first, scope, decision.Counterpart ?? common));
            decision = this.CompleteDecision(operation, left, right, scope, decision);
        }

        if (rightWaits)
        {
            right = this.ReadReferent(second!, this.BindAside(second!, scope, decision.Counterpart ?? common));
            decision = this.CompleteDecision(operation, left, right, scope, decision);
        }

        if ((left is null || (second is not null && right is null)) && this.AwaitsCall(operation))
        {
            this.EndAwait(operation); // It gets no Type, so it rests on the operand that failed (PartFailed).
        }

        return true;
    }

    // SPEC 13.3.4: a decision made from operands that gave the other no Type (one waited, or is Never, which fits the other) is made once
    // more with the Types they have since.
    private OperatorApplicability CompleteDecision(Koto operation, BoundType? left, BoundType? right, BindingScope scope, OperatorApplicability decision)
        => decision.Failure == BindingRequirement.None && decision.ExpectedOperand is null ? this.OperatorApplicabilityOf(operation, left, right, scope) : decision;
}
