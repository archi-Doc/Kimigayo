// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 15.1.6: a pattern or for binding on a shared or exclusive path is a reference. The one decision of a write's code there, from the
    // binding, the target's Type and the operation (R7-E4 rulings 8, 9, 15), read alike by a plain write, the destination check and an
    // update's route operand (BindBinary, CheckDestination, UpdateOperand): through a target whose Type has a safe layer, an update, and an
    // `=` unless the binding is reassignable, names that mode and the spellings that bind or update a value instead, whatever the value's
    // form; an `=` to a reassignable one (`var`: on a borrowed path a reassignable reference) is a rebind, judged as any `=`: its value fits
    // the binding's Type (a borrow, or an owner temporary at `ref/U`, SPEC 10.2) or is the value's mismatch. A binding whose stored Type is
    // itself a reference, on an owned path, gets the ordinary mismatch. A guard candidate is a shared layer that grants Read only (SPEC
    // 14.8.3).
    private static BindingRequirement? ReferenceBindingAssignment(BinaryKoto write, BoundType? targetType)
    {
        if (targetType?.SafeReferent is null)
        {
            return null;
        }

        var (mode, symbol) = KotoHelper.UnwrapParentheses(write.Left) is IdentifierNameKoto guarded && HirTables.Symbol(guarded) is { Kind: BindingSymbolKind.PatternCandidate } candidate
            ? (BindingRequirement.SharedPathAccess, candidate)
            : KotoHelper.UnwrapParentheses(write.Left) is IdentifierNameKoto named && HirTables.Symbol(named) is { Kind: BindingSymbolKind.Local, Type: { SafeReferent: not null } type } local &&
                (local.BindsReference || (local.Declaration is IdentifierNameKoto { Parent: ForKoto loop } && HirTables.Mode(loop) != SubjectMode.ByValue))
            ? (type.Semantics == SemanticsKind.Uniq ? BindingRequirement.ExclusiveBindingAssignment : BindingRequirement.SharedBindingAssignment, local)
            : (BindingRequirement.None, (BindingSymbol?)null);
        return symbol is null || (write.Akind == KotoKind.Equals && Reassignable(symbol)) ? null : mode;
    }

    // SPEC 7.6, 22.6: the functions that support direct calls only: an unsafe function and a #LibraryImport function, the latter by
    // its Attribute whatever the Attribute's verdict. A requirement is never an import, so a requirement's Item is a value whatever
    // its witness.
    private static bool DirectCallOnly(FunctionKoto function)
        => (function.Modifier & ModifierKind.Unsafe) != 0 || function.FindAttribute(AttributeKind.LibraryImport) is not null;

    // SPEC 7.6, 22.6: such a function supports direct calls only, so every appearance of its name
    // that is not the callee of a direct call acquires it as a value. This is the complement of
    // the callee position, not a list of acquisition positions, so no position stays unchecked.
    private static bool IsValueUse(Koto node)
        => !TryNameRoot(node, out var target) || target.Parent is not InvocationKoto invocation || !ReferenceEquals(invocation.Method, target);

    // Parentheses, the member-access right side and an explicit type-argument list stay part of the
    // referenced name. Any other enclosing node consumes the name itself. A name used as a
    // member-access receiver is already a value use, so it has no enclosing name root.
    private static bool TryNameRoot(Koto node, out Koto root)
    {
        var target = node;
        while (true)
        {
            switch (target.Parent)
            {
                case ParenthesizedKoto:
                case MemberAccessKoto member when ReferenceEquals(member.Right, target):
                case GenericsKoto generics when ReferenceEquals(generics.Identifier, target):
                    target = target.Parent!;
                    continue;
                default:
                    root = target;
                    return target.Parent is not MemberAccessKoto;
            }
        }
    }

    private static bool CanInitializeLocal(Koto node, BindingScope scope)
    {
        node = KotoHelper.UnwrapParentheses(node);
        if (HirTables.Symbol(node) is not { Kind: BindingSymbolKind.Local, Declaration: FieldKoto, Scope: var declarationScope })
        {
            return false;
        }

        // Source scopes deliberately have no function owner. Nested functions cannot assign
        // these locals; CFG alone decides first placement for a local in its own body.
        return ReferenceEquals(declarationScope.Function, scope.Function);
    }

    // SPEC 12.3: an unfitted literal is an untyped literal or literal-only expression still waiting for its Type. An operation already
    // asked for its operands (BindOperands leaves it Unresolved) is none, and is not walked again: nested operations are read on the way in.
    private static bool IsUnfittedLiteral(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        return HirTables.TypeOf(node) is null && !(HirTables.State(node) == BindingState.Unresolved && IsNumericOperation(node)) && IsLiteralForm(node);
    }

    // SPEC 12.3, 10.5.1: a literal or literal-only expression by its form, fitted or not, whose Type is always its position's.
    private static bool IsLiteralForm(Koto node)
        => node is NullLiteralKoto || KotoHelper.SignedNumber(node, out _) is not null ||
            IsLiteralOnlyOperation(node) || IsLiteralOnlyFromEnd(node) || IsLiteralOnlyRange(node);

    // SPEC 4.6.2, 12.3: a range whose written boundaries, at least one, are all literal-only is itself literal-only.
    private static bool IsLiteralOnlyRange(Koto node)
        => node is RangeKoto range && (range.Start ?? range.End) is not null &&
            (range.Start is null || IsLiteralOnlyPosition(range.Start)) && (range.End is null || IsLiteralOnlyPosition(range.End));

    // SPEC 12.3: one classification serves waiting arguments, defaults and integer-only positions. Numeric classes
    // never mix; position/range syntax is classified separately. No values are evaluated or Types committed here.
    private static bool IsLiteralOnlyOperation(Koto node)
        => node is UnaryKoto or BinaryKoto && NumericLiteralDefault(node) is not null;

    private static bool IsIntegerLiteralOnly(Koto node)
        => ReferenceEquals(NumericLiteralDefault(node), BoundType.I32);

    private static BoundType? NumericLiteralDefault(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        if (node is NumberLiteralKoto literal)
        {
            return literal.IsInteger ? BoundType.I32 : BoundType.F64;
        }

        if (node is UnaryKoto { Akind: KotoKind.PrefixMinus or KotoKind.PrefixPlus } sign)
        {
            return NumericLiteralDefault(sign.Operand);
        }

        if (node is BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent or KotoKind.Ampersand or KotoKind.Bar or KotoKind.Caret or KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan } binary &&
            NumericLiteralDefault(binary.Left) is { } kind &&
            (ReferenceEquals(kind, BoundType.I32) || binary.Akind is KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash) &&
            ReferenceEquals(kind, NumericLiteralDefault(binary.Right)))
        {
            return kind;
        }

        return null;
    }

    private static BoundType DefaultLiteralType(NumberLiteralKoto literal, BoundType? expected)
        => expected ?? (literal.IsInteger ? BoundType.I32 : BoundType.F64);

    // SPEC 8.7.4: an untyped literal fits an unbound integer Type only when it fits all twelve integer Types, 0 through 127.
    private static bool FitsGenericInteger(NumberLiteralKoto literal, bool negative)
        => literal.IsInteger && literal.TryGetIntegerMagnitude(out var magnitude) && (negative ? magnitude == 0 : magnitude <= 127);

    private static bool LiteralCategoryMatches(NumberLiteralKoto literal, BoundType type)
        => literal.IsInteger ? type.HasIntegerArithmetic : type.IsFloatingPoint;

    private static bool FitsLiteral(NumberLiteralKoto literal, BoundType type, bool negative)
    {
        if (type.IsFloatingPoint)
        {
            return TryFloatLiteral(literal, type, negative, out _);
        }

        return literal.TryGetIntegerMagnitude(out var magnitude) && TryLiteral(type, magnitude, negative, out _);
    }

    private static BoundType Complete(Koto node, BoundType type)
    {
        WriteCompletion(node, type);
        return type;
    }

    private static void WriteCompletion(Koto node, BoundType? type)
    {
        HirTables.WriteMeaning(node, type);
        if (HirTables.State(node) != BindingState.Invalid)
        {
            HirTables.WriteState(node, CompletedState(HirTables.State(node), type));
        }
    }

    // The state Complete gives: an invalid node stays invalid, any other is resolved with a Type and unresolved without one; the
    // recorder gives it to a dependent of a module the pass does not bind in its entry (CompleteDependent).
    private static BindingState CompletedState(BindingState state, BoundType? type)
        => type is null && state != BindingState.Invalid ? BindingState.Unresolved : ResolvedState(state);

    // The state a resolution gives (Complete with a Type; a callee its call resolves, its Generics and parentheses included): a node
    // failed in its own binding stays invalid, so its failure stands (G1406-54: a refusal its lookup settles is never overwritten).
    private static BindingState ResolvedState(BindingState state) => state == BindingState.Invalid ? state : BindingState.Resolved;

    // DECISIONS BU-240 (temporary with BoundTypeKind.Open; rule W): an unbound part other than an anonymous function at a position a split
    // binding decides as a whole: every check of it reads the position, so it rests, unbound, as a part awaiting its position does,
    // and is bound on its own once its call ends (CompleteUnselected). A typed part there holds (the relation holds at a mark); an
    // anonymous function reads the mark (BindClosure: every part open).
    private static bool RestsAtOpenPosition(Koto node, BoundType? expected)
        => expected is { Kind: BoundTypeKind.Open } && HirTables.TypeOf(node) is null && KotoHelper.UnwrapParentheses(node) is not FunctionKoto { IsAnonymous: true };

    // A symbolic Type whose literals are the generic 0 through 127 (SPEC 8.7.4).
    private bool TakesGenericLiterals(BoundType? type, BindingScope scope, QuerySite site) => this.IsGenericInteger(type, scope, site) || this.IsGenericWrapping(type, scope, site);

    // SPEC 12.3.2, 8.7.4: whether a direct integer literal (its number and sign) fits an integer or wrapping integer Type, concrete or
    // generic, and its constant (DECISIONS BU-133): a Type with a width holds its N-bit sign-extended payload; a Type whose literals are
    // the generic 0 through 127 holds the value, which is every instance's payload. Literal Patterns and literal keys (SPEC 14.8.1,
    // 12.4.3) and input fitting read this one rule.
    private bool TryIntegerLiteral(NumberLiteralKoto number, bool negative, BoundType type, BindingScope scope, out Int128 bits)
    {
        bits = 0;
        if (!number.IsInteger || !number.TryGetIntegerMagnitude(out var magnitude))
        {
            return false;
        }

        if (this.TakesGenericLiterals(type, scope, number))
        {
            bits = (Int128)magnitude;
            return FitsGenericInteger(number, negative);
        }

        return TryLiteral(type, magnitude, negative, out bits);
    }

    // SPEC 12.3: the default Type of an unfitted literal or literal-only expression, or null for null and other syntax.
    private BoundType? LiteralDefault(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        return NumericLiteralDefault(node) ?? (IsLiteralOnlyFromEnd(node) || IsLiteralOnlyRange(node) ? this.LiteralPositionDefault(node) : null);
    }

    private bool FitsInputLiteral(Koto node, BoundType type, BindingScope scope)
    {
        if (IsOpenAtom(type))
        {
            return true; // SPEC 10.5.1, 10.8 (Binding.OpenSlots' place rule): it holds at a bare atom, a range's S or E too, and binds nothing.
        }

        node = KotoHelper.UnwrapParentheses(node);
        if ((IsLiteralOnlyFromEnd(node) || IsLiteralOnlyRange(node)) && HirTables.TypeOf(node) is null)
        {
            // SPEC 4.6.2: each boundary fits its S or E, and a `^a` operand the T of FromEnd<T>. A comparison operand is
            // already fitted.
            return this.FitsLiteralPosition(node, type, scope);
        }

        var number = KotoHelper.SignedNumber(node, out var negative);
        if (number is { IsInteger: true })
        {
            return this.TryIntegerLiteral(number, negative, type, scope, out _);
        }

        if (number is null && IsLiteralOnlyOperation(node))
        {
            // SPEC 12.3: every literal fits the Type its operator propagates and every operator is defined for that Type;
            // a shift count is typed independently of the candidate. A wrapping integer Type has unary - for every argument.
            var integer = this.IsArithmeticInteger(type, scope, node);
            var numeric = integer || type.IsFloatingPoint;
            return node switch
            {
                UnaryKoto { Akind: KotoKind.PrefixMinus } negated => numeric && !type.IsUnsignedInteger && !this.IsGenericInteger(type, scope, node) && this.FitsInputLiteral(negated.Operand, type, scope),
                UnaryKoto { Akind: KotoKind.PrefixPlus } plus => numeric && this.FitsInputLiteral(plus.Operand, type, scope),
                BinaryKoto { Akind: KotoKind.LessThanLessThan or KotoKind.GreaterThanGreaterThan } shifted => integer && this.FitsInputLiteral(shifted.Left, type, scope),
                BinaryKoto binary => numeric && this.FitsInputLiteral(binary.Left, type, scope) && this.FitsInputLiteral(binary.Right, type, scope),
                _ => false,
            };
        }

        if (number is not null)
        {
            return LiteralCategoryMatches(number, type) && FitsLiteral(number, type, negative);
        }

        return node is not NullLiteralKoto || type is { IsPointer: true };
    }

    // `result`: at a position that takes a bare value (no `expected`), the Type that still excludes a call's candidates by their results
    // (SPEC 10.3; OwnType): a source of one value at `objref/U`.
    private BoundType? BindNode(Koto node, BindingScope scope, BoundType? expected = null, BoundType? result = null)
    {
        if (this.WaitsForPosition(node, expected) || this.AwaitsCallAtResult(node, scope, expected) || RestsAtOpenPosition(node, expected))
        {
            return null; // SPEC 10.5.1, 14.9.2, 4.3: a literal waits for the Type its position decides later, a result for its call.
        }

        var parent = this.BeginSite(node);
        var adapted = this.BindAndAdaptNode(node, scope, expected, result);

        // The node publisher: a node's Type, and every declaration Type inferred from it, holds no rested projection (TyCtxt.Unrested;
        // the owner's O-690 (a)). In a body every node whose Type holds one has already rested on its record (BindAndAdaptNode).
        var type = this.HeightChecked(node, adapted is null ? null : this.types.Unrested(adapted));

        // SPEC 23.1.2 (E3e Revision 2): a decision that read a written Type whose occurrence's judgment fails rests on it where it
        // is made, so its readers, bound after it, rest by their own binding; a decision deferred without a Type too (ruling 18 P1: a
        // reference awaiting its call is completed outside BindNode, PrepareArgument). A decision is a use, bound in an executable body
        // (formingBody); a declaration's own syntax, bound with no body (a clause, a declared Property Type), asks nothing here: its
        // occurrences are judged after the declaration checks they read (ValidateConstraintUses), a Property's at its certificate.
        // One without a Type that rests on a failure already keeps that rest.
        if (this.formingBody.IsBody && this.RecordedFailure(node) == BindingRequirement.None && this.FailedWrittenType(node) is { } failedType && (type is not null || !this.FailureReported(node)))
        {
            type = this.CompleteDependent(node, failedType);
        }

        this.NoteBound(node);
        this.EndSite(parent);
        return type;
    }

    private BoundType? BindAndAdaptNode(Koto node, BindingScope scope, BoundType? expected, BoundType? result)
    {
        // DECISIONS BU-240 (temporary with BoundTypeKind.Open): an anonymous function reads the marks of its expected signature (BindClosure)
        // and is then adapted at the unmarked one, the erasure's signature having been judged case by case.
        var closure = KotoHelper.UnwrapParentheses(node) is FunctionKoto { IsAnonymous: true };
        var formed = expected;
        if (expected is not null)
        {
            formed = this.ClassForm(this.BodyForm(expected, scope), scope, out _); // SPEC 8.2.3: the binding input's form (a literal at T under `T is i32` is i32)

            // C2 (the owner's O-690 (a)): the body form is the node publisher's own reading (R1, the fit, the adaptation, the mismatch's rest).
            // The binders below are given it as published (TyCtxt.Unrested: images kept, a rested form its bare projection), so a part's Type
            // a binder writes from it (a Case's reference, a temporary, a waited result) is published as written, as every written Type is.
            expected = this.types.Unrested(formed);
        }

        // SPEC 14.9.2: a result target that waited for its position takes the Type that position supplies, or the outcome its root gave it.
        // SPEC 10.2 row 2, 14.9.2 step 3 (PLAN G924 rule B): a value at ref/U (Materialization: a literal, or a value join waited or not)
        // is bound as its owner temporary at U, which the common adaptation below borrows once. Its Type is U also where it rests on a
        // failed part (a join or a literal, SPEC 23.1.2: no record of its own), so the value its kept parts build still takes the borrow
        // its position needs.
        BoundType? actual;
        var temporary = this.Materialization(node, expected, scope);
        if (this.WaitedResult(node) is { } waited)
        {
            actual = this.DecideWaiting(node, waited, temporary ?? expected);
        }
        else if (temporary is not null)
        {
            actual = this.BindNodeCore(node, scope, temporary);
            if (actual is null && this.RecordedFailure(node) == BindingRequirement.None && this.HasRest(node, RestRole.Read))
            {
                HirTables.WriteMeaning(node, temporary);
                actual = temporary;
            }
        }
        else
        {
            actual = this.BindNodeCore(node, scope, expected ?? result);
        }

        expected = formed ?? (actual is null ? null : this.FoundPosition(node));
        this.regionSteps++; // the node is bound: a call's regions have their call's Type (CallRegionComplete), a row of before may not (RegionTableKey)

        // SPEC 8.3.3 Limits, 23.1.2 (the owner's O-690 (a), DECISIONS R7-M275): the node publisher's reading of a rested projection. A
        // use in a body whose Type, formed in the body's view (BodyForm), holds a projection rested on a reached limit's record (RestOf) is
        // that record's dependent before its form and its adaptation are judged: it has no Type and rests on the record (rule W), so its
        // readers rest by their own binding.
        actual = actual is null ? null : this.BodyForm(actual, scope);
        if (this.formingBody.IsBody && actual is { ContainsRested: true } && this.RecordedFailure(node) == BindingRequirement.None && RestOf(actual) is { } rest)
        {
            return this.CompleteDependent(node, rest);
        }

        if (closure && expected is { ContainsOpen: true })
        {
            expected = this.Unmarked(expected);
        }

        if (expected is not null && actual is not null && HasArrayLengthHole(expected))
        {
            expected = this.CompleteArrayExpectation(expected, actual);
        }

        if (actual is not null && this.ClassForm(actual, scope, out _) is var substituted && !ReferenceEquals(substituted, actual))
        {
            // SPEC 8.2: the expression has the one Type that the identity premises of its scope make of its Types.
            if (ReferenceEquals(HirTables.TypeOf(node), actual))
            {
                HirTables.WriteMeaning(node, substituted);
            }

            actual = substituted;
        }

        if (actual is null && expected?.Kind == BoundTypeKind.Function && HirTables.State(node) == BindingState.Resolved &&
            HirTables.Symbol(node) is { Kind: BindingSymbolKind.Function } symbol && IsValueUse(node))
        {
            return this.BindFunctionReference(node, symbol, expected, scope);
        }

        if (actual is null && expected?.Kind != BoundTypeKind.Function && HirTables.State(node) == BindingState.Resolved &&
            HirTables.Symbol(node) is { Kind: BindingSymbolKind.Function } item && IsValueUse(node) &&
            (expected is not null || !this.AtArgumentPosition(node, item, scope)))
        {
            actual = this.BindFunctionItem(node, item, scope);
        }

        if (expected is not null && actual is not null && this.ErasesToFunction(node, actual, expected, out _))
        {
            HirTables.WriteErasedType(node, expected);
            return expected;
        }

        if (expected is not null && actual is not null)
        {
            actual = this.ConvertFunctionValue(node, actual, expected);
            if (actual is null)
            {
                return null;
            }
        }

        // SPEC 10.2: one implicit operation of the common adaptation, recorded once for every later stage; a fitting stored exclusive
        // reference is Reborrowed (SPEC 3.5.1, 10.2.2), as at a bare acquisition position.
        if (expected is not null && actual is not null && HirTables.ErasedType(node) is null &&
            (!this.FitsType(actual, expected) || this.StoresExclusiveReference(node, actual)))
        {
            return this.ExpectedAdaptation(node, actual, expected, this.ConstraintScope(node));
        }

        // SPEC 3.5: without a fixed expected Type, the bare acquisition of a Place storing an exclusive reference Reborrows it.
        return expected is null ? this.StoredReborrow(node, actual) : HirTables.ErasedType(node) ?? actual;
    }

    // SPEC 14.9.2 step 3: the Type of the position of a join at no expected Type that is one value of the Target Result Type that step 2
    // found (DecideResult), at which its value is adapted; null for any other node, a source of such a join among them (ValuePosition), and
    // where the value is discarded, which keeps no borrow.
    private BoundType? FoundPosition(Koto node)
        => DeliversResult(node) && this.resultContexts.TryGetValue(node, out var context) && context.Inferred && !Discards(Grouped(node)) &&
            this.ValuePosition(node, null) is null ? context.Position : null;

    // SPEC 8.2.3 (ClassForm's Readings: a reader of a published Type forms what it reads in its own view; the owner's O-690 (a)): C2's one
    // re-forming. In a body, a Type holding an abstract part is read as ContractType forms it in the node's view, since a published Type
    // keeps a projection as written (TyCtxt.Unrested): so a projection resting on a reached limit's record reaches the node publisher's
    // reading (BindAndAdaptNode's expected and bound Types, RestOf) and a transfer's fit (ResultTypeOf) as its rested form.
    private BoundType BodyForm(BoundType type, BindingScope scope) => this.formingBody.IsBody && type.HasAbstractPart ? this.ContractType(type, scope) : type;

    // SPEC 10.2, 14.4, 3.5: a group (parentheses, a label) delivers its operand, whose one operation is the group's row (AdaptationRows),
    // which the group's consumer applies (the Adjust rule's Group row), by the rule of a Type known late (LateType): a Place's operation is at
    // the Place, so the group is that Place and has the Type the operation delivers (a bare Reborrow's, DECISIONS BU-27); a value's reads the
    // value at its outermost group, which keeps the value's Type, its operand's own. The consumer gets what the operand delivered.
    private BoundType? CompleteGroup(Koto group, Koto operand, BoundType? delivered)
    {
        _ = delivered is null ? this.CompleteUntyped(group, operand) : Complete(group, this.adaptations.ContainsKey(operand) && !this.IsBarePlace(group) ? HirTables.TypeOf(operand)! : delivered);
        return delivered;
    }

    private BoundType? BindNodeCore(Koto node, BindingScope scope, BoundType? expected)
    {
        if (this.indexedPatterns[node].Pattern)
        {
            throw new InvalidOperationException("Pattern syntax must be handled by the positional Pattern binder.");
        }

        scope = this.NodeScope(node, scope);
        if (node is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto } conditionalDeclaration && TryConditionalBlock(conditionalDeclaration, out var implementationBlock))
        {
            this.BindNode(implementationBlock, scope);
            for (var i = 0; i < implementationBlock.Items.Count; i++)
            {
                this.BindStoredParts(implementationBlock.Items[i], scope);
            }

            return Complete(node, BoundType.Unit);
        }

        // Attribute-chain entries are independent selected markers. An indexed
        // error or completed built-in marker must not suppress an earlier entry.
        if (node is AttributeKoto { AttributeChain: { } precedingAttribute })
        {
            this.BindNode(precedingAttribute, scope);
        }

        if (HirTables.State(node) == BindingState.Resolved)
        {
            return HirTables.TypeOf(node);
        }

        // Declaration errors must not prevent independent bodies and siblings from being visited.
        if (HirTables.State(node) == BindingState.Invalid && node is not DeclarationKoto)
        {
            return HirTables.TypeOf(node);
        }

        if (node is FunctionKoto testDefinition && TestDefinition.Marker(testDefinition) is not null && !TestDefinition.IsIncluded(this.compilation, testDefinition))
        {
            if (TestDefinition.IsValidSyntax(testDefinition))
            {
                this.BindNode(testDefinition.AttributeChain!, scope); // Indexed with its declaration (IndexExcludedTest).
            }

            return HirTables.TypeOf(testDefinition);
        }

        if (node is not AttributeKoto && node.AttributeChain is { } attribute)
        {
            this.BindNode(attribute, scope);
        }

        switch (node)
        {
            case ExpressionKoto recovered when recovered is not ErrorKoto && recovered.CodeContext.RecoveryCause(recovered) is not null:
                // The parser's guess of a rejected form, or a form it reported as misplaced: its operands are checked on their
                // own, its combination is not, and every check of it rests on the syntax Error (DIAGNOSTICS.md §4.3). Arm
                // Patterns have no meaning apart from their match, so a recovered match with arms is checked by its own binder. The
                // recovery's result sources are still their joins' (SPEC 14.9.1): their forms reach them before any of it binds.
                this.AddUncollectedSources(recovered, scope);
                if (recovered is MatchKoto { Arms.Count: > 0 } recoveredMatch)
                {
                    this.BindMatch(recoveredMatch, scope, null);
                }
                else if (recovered is IsKoto clause)
                {
                    // A recovery Constraint keeps an Error constraint and binds none of its parts, as a function's does.
                    HirTables.WriteConstraint(clause, this.InternConstraint(new(ConstraintKind.Error)));
                }
                else
                {
                    this.BindUnknownChildren(recovered, scope);
                }

                return this.CompleteUntyped(node);
            case EffectBoundKoto effect:
                return this.BindEffectBound(effect);
            case SyntaxFormKoto { Akind: KotoKind.EnumCase } enumeration when TryEnumPayload(enumeration, out var payload):
                HirTables.WriteSymbol(enumeration.Operands[0], HirTables.Symbol(enumeration));
                Complete(enumeration.Operands[0], BoundType.Unit);
                Complete(payload, BoundType.Unit);
                return Complete(enumeration, BoundType.Unit);
            case ParenthesizedTypeKoto:
                // Grouped Types are bound by Type/qualifier entry points, never as runtime values.
                return this.Record(node, BindingRequirement.InvalidTypeFormation, []);
            case SyntaxFormKoto { Akind: KotoKind.ConstructorReference } constructorReference:
                return this.BindBaseConstructor(constructorReference, scope);
            case TypeKoto:
                return this.BindType(node, scope);
            case DeclarationContainerKoto container:
                for (var i = 0; i < container.GenericParameterNodes.Count; i++)
                {
                    this.BindType(container.GenericParameterNodes[i], scope);
                }

                // A Contract's parents are ContractReferences (F.6) bound by its registration (BuildContract), never Type occurrences.
                for (var i = 0; container is not ContractKoto && i < container.Bases.Count; i++)
                {
                    this.BindType(container.Bases[i], scope);
                }

                for (var i = 0; i < container.ConstraintNodes.Count; i++)
                {
                    this.BindNode(container.ConstraintNodes[i], scope);
                }

                this.BindContainedDeclarations(container, scope);
                if (LengthSlot(container) is { } slot)
                {
                    // A slot the parser reported as misplaced is the failure's input and the node's part.
                    this.AddPrerequisite(node, slot);
                    return this.Record(node, BindingRequirement.InvalidTypeFormation, this.FailedInput(slot) is { } input ? [input] : []);
                }

                return Complete(node, HirTables.Symbol(container)?.Type ?? BoundType.Unit);
            case FunctionKoto function:
                return function.IsAnonymous ? this.BindClosure(function, scope, expected) : this.BindFunction(function, scope);
            case VariableKoto variable:
                return this.BindVariable(variable, scope);
            case NoInitKoto directive:
                return this.BindNoInit(directive, scope, expected);
            case AliasKoto alias:
                this.AliasType(alias);
                return null;
            case DiscardKoto discard:
                this.BindNode(discard.Operand, scope);
                return Complete(node, BoundType.Unit);
            case CodeBlockKoto block:
                BoundType? blockType = BoundType.Unit;
                for (var i = 0; i < block.Items.Count; i++)
                {
                    var type = this.BindNode(block.Items[i], scope, block.HasTrailingExpression && IsValueContext(block) ? expected : null);
                    if (block.HasTrailingExpression && IsValueContext(block))
                    {
                        blockType = type;
                    }
                    else if (ReferenceEquals(type, BoundType.Never))
                    {
                        blockType = BoundType.Never;
                    }
                }

                return blockType is { } formed ? Complete(node, formed) : this.CompleteUntyped(node, block.Items[^1]);
            case BoolLiteralKoto:
                return Complete(node, BoundType.Boolean);
            case UnitLiteralKoto:
                return Complete(node, BoundType.Unit);
            case CharLiteralKoto:
                return Complete(node, BoundType.Char);
            case StringLiteralKoto:
                return Complete(node, BoundType.String);
            case InterpolatedStringKoto interpolation:
                return this.BindInterpolation(interpolation, scope);
            case NumberLiteralKoto number:
                if (this.TakesGenericLiterals(expected, scope, node))
                {
                    // SPEC 12.3.1, 8.7.4: a generic literal position takes integer literals only (a floating-point literal adopts only an
                    // expected f32 or f64); the mismatch names both sides and compares no Type (RecordDecidedMismatch, G1406-61).
                    return !number.IsInteger ? this.RecordDecidedMismatch(node, node, new(null, MismatchForm.FloatingPointLiteral), expected!, ComparisonFailure.Shape) : FitsGenericInteger(number, false) ? Complete(node, expected!) : this.Record(node, BindingRequirement.InvalidLiteral, []);
                }

                var numberType = DefaultLiteralType(number, expected);
                if (!LiteralCategoryMatches(number, numberType) && !(ReferenceEquals(number, this.floatingIntegerLiteral) && numberType.IsFloatingPoint))
                {
                    // The Type keeps a generic default's parameter (SPEC 7.2.3); the fit's one writer (FailMismatch) rests one at a rested Type.
                    var found = number.IsInteger ? MismatchForm.IntegerLiteral : MismatchForm.FloatingPointLiteral;
                    return this.FailMismatch(node, node, new(null, found), numberType, ComparisonFailure.Shape);
                }

                return FitsLiteral(number, numberType, false) ? Complete(node, numberType) : this.Record(node, BindingRequirement.InvalidLiteral, []);
            case NullLiteralKoto:
                return expected is { IsPointer: true } ? Complete(node, expected) : this.RecordPending(node, BindingRequirement.MissingType, []);
            case BaseReferenceKoto baseReference:
                return this.BindBaseReference(baseReference, scope);
            case IdentifierNameKoto identifier:
                return this.BindName(identifier, scope);
            case InvocationKoto { Method: TypeSemanticsKoto { BareOperation: { } word } } operation:
                return this.BindAtOperation(operation, word, scope, expected);
            case InvocationKoto invocation:
                var called = this.BindCall(invocation, scope, expected);
                this.CheckLiteralArguments(invocation); // SPEC 17.5.4
                return called;
            case SyntaxFormKoto { Akind: KotoKind.InferredCase } inferred:
                var inferredSymbol = this.InferredCase(inferred, scope, expected);
                return inferredSymbol is null ? null : this.BindEnumConstruction(inferred, inferred, this.PublishedTarget(inferred, inferredSymbol, expected), null, scope, expected);
            case IndexKoto index:
                return this.BindElement(index, scope);
            case RangeKoto range:
                return this.BindRangeValue(range, scope, expected); // SPEC 4.6.2: range syntax outside an index position.
            case MemberAccessKoto { Right: NumberLiteralKoto } tupleElement:
                return this.BindElement(tupleElement, scope);
            case MemberAccessKoto { Right: ErrorKoto missing } incomplete:
                return this.CompleteDependent(incomplete, missing); // SPEC 23.1.2: a member name that failed to parse explains the access.
            case MemberAccessKoto member:
                if (this.BindSequenceMember(member, scope, out var sequenceType))
                {
                    return sequenceType;
                }

                var memberSymbol = this.Member(member, scope, out var recorded, expected);
                if (memberSymbol is null)
                {
                    return this.FailMissing(member, scope, BindingRequirement.MissingName, this.RequirementRead(member), recorded);
                }

                return memberSymbol.EnumCase is not null ? this.BindEnumConstruction(member, member, this.PublishedTarget(member, memberSymbol, expected), null, scope, expected) : this.BindReference(member, memberSymbol, scope);
            case ParenthesizedKoto parent:
                return this.CompleteGroup(node, parent.Operand, this.BindNode(parent.Operand, scope, expected));
            case AttributeKoto { Kind: AttributeKind.Test }:
                return null; // An excluded test's marker, which has no meaning in this build (IndexAttribute).
            case AttributeKoto unread: // IndexAttribute's fall-through: the attributes no kind's row took.
                return this.BindUnreadAttribute(unread, scope);
            case UnaryKoto unary:
                return this.BindUnary(unary, scope, expected);
            case ConversionKoto conversion:
                return this.BindConversion(conversion, scope, expected);
            case IsKoto { IsRuntimeTest: true } test:
                return this.BindRuntimeTypeTest(test, scope);
            case BinaryKoto binary:
                return this.BindBinary(binary, scope, expected);
            case TryKoto attempt:
                return this.BindTry(attempt, scope);
            case MatchKoto match:
                return this.BindMatch(match, scope, expected);
            case SyntaxFormKoto { Akind: KotoKind.NamedTerm } term:
                return this.BindNamedTerm(term, scope);
            case IfKoto conditional:
                var conditionalResult = this.BeginResult(conditional, scope, expected);
                for (var i = 0; i < conditional.Branches.Count; i++)
                {
                    var branch = conditional.Branches[i];
                    this.RequireType(branch.Condition, scope, BoundType.Boolean);
                    this.BindNode(branch.Body, scope, conditionalResult.Target);
                }

                if (conditional.ElseBody is { } elseBody)
                {
                    this.BindNode(elseBody, scope, conditionalResult.Target);
                }

                return this.FinishResult(conditional, conditionalResult);
            case DoKoto scoped:
                var scopedResult = this.BeginResult(scoped, scope, expected);
                this.BindNode(scoped.Body, scope, scopedResult.Target);
                return this.FinishResult(scoped, scopedResult);
            case ForKoto iteration:
                return this.BindIteration(iteration, scope);
            case WhileKoto loop:
                var whileResult = this.BeginResult(loop, scope, BoundType.Unit);
                this.RequireType(loop.Condition, scope, BoundType.Boolean);
                this.BindNode(loop.Body, scope);
                return this.FinishResult(loop, whileResult);
            case LoopKoto loop:
                var loopResult = this.BeginResult(loop, scope, expected);
                this.BindNode(loop.Body, scope);
                return this.FinishResult(loop, loopResult);
            case JumpKoto jump:
                var target = BindTransferTarget(jump);
                this.resultContexts.TryGetValue(target ?? jump, out var targetResult);
                var resultType = this.ResultTypeOf(target, targetResult, scope);

                var actual = jump.Expression is { } operand ? this.BindExpected(operand, scope, resultType, (target as FunctionKoto)?.ReturnType) : BoundType.Unit;
                if (jump is not ContinueKoto)
                {
                    if (targetResult is not null)
                    {
                        this.AddSource(targetResult, jump.Expression, actual);
                    }

                    if (actual is not null && resultType is not null &&
                        !this.FitsValueAt(actual, resultType, jump.Expression ?? jump, out var failure))
                    {
                        this.HandErasure((actual, this.ClassForm(resultType, scope, out _)), (actual, resultType)); // The operand was bound at the result's form (BindAndAdaptNode).
                        this.FailMismatch(jump, jump.Expression ?? jump, actual, resultType, failure); // A rested result rests the operand.
                    }
                }

                return Complete(jump, BoundType.Never);
            case BlockStatementKoto statement:
                this.BindNode(statement.Body, scope);
                return Complete(node, BoundType.Unit);
            case RequireKoto require:
                this.RequireType(require.Condition, scope, BoundType.Boolean);
                this.BindNode(require.ElseBody, scope);
                return Complete(node, BoundType.Unit);
            case TestVerificationKoto verification:
                return this.BindVerification(verification, scope);
            case LabeledKoto labeled:
                return this.CompleteGroup(node, labeled.Target, this.BindNode(labeled.Target, scope, expected));
            case TupleLiteralKoto tuple:
                return this.BindTuple(tuple, scope, expected);
            case DictionaryLiteralKoto dictionary:
                return this.BindDictionaryLiteral(dictionary, scope, expected);
            case ArrayLiteralKoto { FillLength: not null } fill:
                return this.BindArrayFill(fill, scope, expected);
            case ArrayLiteralKoto array when expected is { Kind: BoundTypeKind.FixedArray or BoundTypeKind.Array }:
                return this.BindContextualArrayLiteral(array, scope, expected);
            case ArrayLiteralKoto { Elements.Count: 0 } array when expected is null && this.MissingArrayElementCause(array) is { } holeCause:
                return this.CompleteDependent(array, holeCause);
            case ArrayLiteralKoto { Elements.Count: 0 } array when expected is null && this.MissingExpectationCause(array) is { } arrayCause:
                return this.CompleteDependent(array, arrayCause);
            case ArrayLiteralKoto array when TypedByPlaceRule(expected):
                return this.BindIndependentArrayLiteral(array, scope);
            case PropertyAccessorKoto accessor:
                return this.BindAccessorBody(accessor, scope);
            case GenericsKoto { Identifier: IdentifierNameKoto or MemberAccessKoto } reference when IsValueUse(reference):
                return this.BindExplicitReferenceName(reference, scope);
        }

        // Unsupported semantics stay explicit and cannot pass final Bound checking.
        this.BindUnknownChildren(node, scope);
        return this.RecordPending(node, BindingRequirement.Unsupported, []);
    }

    // The node bound at `expected` and fitted to it. SPEC 23.1.2: a node whose fit failed supplies no Type: its record is its own, and
    // what reads the result rests on it instead of judging the misfitting Type once more.
    private BoundType? RequireType(Koto node, BindingScope scope, BoundType? expected)
    {
        var actual = this.BindNode(node, scope, expected);
        if (expected is not null && actual is not null && !this.FitsValueAt(actual, expected, node, out var failure))
        {
            this.FailMismatch(node, node, actual, expected, failure);
            return null;
        }

        return actual;
    }

    private ChildBinder? childBinder;

    private void BindUnknownChildren(Koto node, BindingScope scope)
    {
        var visitor = this.childBinder ??= new(this);
        var previous = visitor.Scope;
        visitor.Scope = scope;
        node.VisitChildren(visitor);
        visitor.Scope = previous;
    }

    // The children of a form bound without its meaning (a recovery or an unsupported form), each on its own; a name the form declares (its
    // symbol's declaration, such as a recovered loop's binding, or a named term's Pattern) is no operand, so it rests on the form, whose
    // record explains it (SPEC 23.1.2, DIAGNOSTICS 4.3).
    private sealed class ChildBinder(Binding binding) : KotoVisitor
    {
        internal BindingScope Scope { get; set; } = null!;

        public override void Visit(Koto node)
        {
            if (node is IdentifierNameKoto name && HirTables.Symbol(name) is { } declared && ReferenceEquals(declared.Declaration, node) && node.Parent is { } form)
            {
                binding.CompleteDependent(node, form);
            }
            else if (node.SelectionRole == SelectionRole.Pattern)
            {
                binding.MarkPatternTree(node, node.Parent, this.Scope);
            }
            else
            {
                binding.BindNode(node, this.Scope);
            }
        }
    }
}
