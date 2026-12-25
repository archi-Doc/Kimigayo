// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Operators (SPEC 13.2-13.5): the built-in operators, a sequence's metadata, `and`/`or` and the conversions, each a MIR rvalue of its operands
// with its check Proven where IMPL 21.3.3 omits it.
internal sealed partial class MirBuilder
{
    private static MirBinaryOp? BinaryOp(KotoKind kind) => kind switch
    {
        KotoKind.Plus => MirBinaryOp.Add,
        KotoKind.Minus => MirBinaryOp.Sub,
        KotoKind.Asterisk => MirBinaryOp.Mul,
        KotoKind.Slash => MirBinaryOp.Div,
        KotoKind.Percent => MirBinaryOp.Rem,
        KotoKind.LessThanLessThan => MirBinaryOp.Shl,
        KotoKind.GreaterThanGreaterThan => MirBinaryOp.Shr,
        KotoKind.Ampersand => MirBinaryOp.BitAnd,
        KotoKind.Bar => MirBinaryOp.BitOr,
        KotoKind.Caret => MirBinaryOp.BitXor,
        KotoKind.EqualsEquals => MirBinaryOp.Eq,
        KotoKind.ExclamationEquals => MirBinaryOp.Ne,
        KotoKind.LessThan => MirBinaryOp.Lt,
        KotoKind.LessThanEquals => MirBinaryOp.Le,
        KotoKind.GreaterThan => MirBinaryOp.Gt,
        KotoKind.GreaterThanEquals => MirBinaryOp.Ge,
        _ => null,
    };

    // SPEC 13.2, 13.3.1: a built-in operator on its operands (Operands, Binary); or a sequence's metadata.
    private void Primitive(MirPlace destination, Koto node, BoundType type)
    {
        switch (node)
        {
            case MemberAccessKoto member:
                this.Metadata(destination, member);
                break;
            case BinaryKoto binary when BinaryOp(binary.Akind) is { } op:
                this.Binary(destination, binary, op, this.Operands(binary), type);
                break;
            case UnaryKoto { Akind: KotoKind.PrefixPlus } plus:
                this.Assign(destination, plus.Operand);
                break;
            case UnaryKoto { Akind: KotoKind.PrefixMinus or KotoKind.Not } unary:
                var negate = unary.Akind == KotoKind.PrefixMinus;
                this.Set(
                    destination,
                    MirRvalue.Unary(
                    negate ? MirUnaryOp.Neg : MirUnaryOp.Not,
                    this.body.AddOperand(this.Operand(unary.Operand, expected: null)),
                    !negate || type.IsFloatingPoint || type.IsWrappingInteger),
                    node);
                break;
            default: // Binding resolves a PrimitiveOp only as one of these (KindOp, HasFacts).
                this.Invariant(node, destination);
                break;
        }
    }

    // A built-in binary operator's operands, pushed in order; where the first is pushed. The left operand is pending while the right one is
    // evaluated, so a transfer there ends a comparison's inspection Loan, on its check edge too (SPEC 13.4, 14.10.3: a comparison's left
    // operand is an inspection while the right one is evaluated), and secured where the right one builds code (SPEC 12.2). A `$expect`
    // comparison's operands (Recorded) are pushed here too, so its inspection is registered as an operator's is.
    private int Operands(BinaryKoto binary)
    {
        var start = this.arguments.Count;
        var left = this.Operand(binary.Left, expected: null);
        this.arguments.Add(Builds(binary.Right, HirTables.AdjustOf(binary.Right)) ? this.Secure(left, binary.Left) : left);
        var open = this.inspections.Count;
        if (BinaryOp(binary.Akind) >= MirBinaryOp.Eq)
        {
            this.inspections.Add(start);
        }

        this.arguments.Add(this.Operand(binary.Right, expected: null));
        this.inspections.RemoveRange(open, this.inspections.Count - open);
        return start;
    }

    // SPEC 13.2, 13.3.1: a built-in binary operator on the operands pushed since start, its check Proven where IMPL 21.3.3 omits it.
    private void Binary(MirPlace destination, BinaryKoto node, MirBinaryOp op, int start, BoundType type)
    {
        if (this.Rests(node, destination, start))
        {
            return;
        }

        if (this.Witnessed(op, start, node.Left, node.Right) is { } comparison)
        {
            this.Compared(destination, comparison, op, start, node);
            return;
        }

        var proven = this.Proven(op, type, this.arguments[^1]);
        this.Set(destination, MirRvalue.Binary(op, this.Flush(start), proven), node);
    }

    // SPEC 23.1.2 (PLAN G1280): whether a built-in binary operator or a conversion rests on one of its operands, pushed since start, which has no
    // Type since Binding failed it after it judged the operation: its result is derived, and every other operand is read as the operation reads it.
    private bool Rests(Koto node, MirPlace destination, int start)
    {
        var failed = start;
        while (failed < this.arguments.Count && this.TypeOf(this.arguments[failed]) is not null)
        {
            failed++;
        }

        if (failed == this.arguments.Count)
        {
            return false;
        }

        this.ClearUses();
        for (var i = start; i < this.arguments.Count; i++)
        {
            var operand = this.arguments[i];
            if (operand.Kind != MirOperandKind.Const)
            {
                this.SiteUse(this.TypeOf(operand) is null ? operand.Place : this.Secure(operand, node).Place);
            }
        }

        this.arguments.RemoveRange(start, this.arguments.Count - start);
        this.Derived(node, destination, Completes(node));
        return true;
    }

    // SPEC 4.7, 4.6.2: a sequence's length, whether it is empty (its length equals 0) and its indices (the ResolvedRange of start 0 and
    // end its length), from Len of the receiver; of a Utf8Slice, the one struct Binding serves as a sequence (SequenceMember), Len of its
    // byte Slice. SPEC 4.9.5: an Array's or a Dictionary's capacity is the call of its library Field read on a shared view of the handle.
    private void Metadata(MirPlace destination, MemberAccessKoto member)
    {
        var form = Binding.FormOf(member);
        if (form == BuiltinForm.None)
        {
            this.Invariant(member, destination); // HasFacts' PrimitiveOp row: a member access is published with its BuiltinForm.
            return;
        }

        var sequence = this.Place(member.Left);
        if (form == BuiltinForm.Capacity)
        {
            var start = this.arguments.Count;
            this.arguments.Add(this.Borrow(SemanticsKind.Ref, sequence, member));
            var collection = this.body.TypeOf(sequence)!;
            var read = compilation.Library.GetSymbol(
                collection.Kind == BoundTypeKind.Array ? KimiDeclarationId.StorageArrayCapacity : KimiDeclarationId.DictionaryStorageCapacity)!;
            var subst = compilation.Types.Synthesized(read, null, [.. collection.Components], []);
            this.Invoke(destination, new MirCallee(MirCalleeKind.Fn, read, subst), start, member);
            return;
        }

        if (AdtDef.IsStruct(this.body.TypeOf(sequence)))
        {
            sequence = this.body.Project(compilation.Types, sequence, MirProjectionKind.Field, AdtDef.IndexOf(this.body.TypeOf(sequence)!, "value"));
        }

        var length = form == BuiltinForm.Length ? destination : this.Temp(BoundType.ISize, member);
        this.Set(length, MirRvalue.Len(sequence), member);
        if (form != BuiltinForm.Length)
        {
            var start = this.body.AddOperand(MirOperand.Const(this.body.Const(new(MirConstKind.Integer, BoundType.ISize))));
            this.body.AddOperand(MirOperand.Move(length));
            var value = form == BuiltinForm.IsEmpty ? MirRvalue.Binary(MirBinaryOp.Eq, start, proven: true)
                : MirRvalue.Aggregate(MirAggregateKind.Adt, start, 2, TypeOf(member));
            this.Set(destination, value, member);
        }
    }

    // SPEC 13.4: `and` and `or` evaluate the right operand only where the left does not decide the result: the left into a bool, then the
    // branch on it to the right operand into the destination or, where the left decides the result (false for `and`, true for `or`), to the
    // left's value into it, so that each path writes the destination once (a let binding is initialized once). SPEC 14.10.3: where the
    // destination's consumer takes its value-less paths apart (Wanted), so does the operation: the paths on which the left has no value
    // get a test of their own, whose undecided side goes on to the right operand with the paths that hold the left's value (the
    // operation's value there is the right's) and whose decided side has no value of the operation; those and the right operand's
    // value-less paths are the operation's, handed to its consumer (Hand), and where neither operand has a value on any path, the
    // operation has none.
    private void Logical(MirPlace destination, BinaryKoto logical)
    {
        var wanted = this.Wanted(destination);
        var left = this.Hold(BoundType.Boolean, logical.Left);
        var none = (Block: -1, Valueless: false); // The left operand's value-less paths (SPEC 14.10.3), which get a test of their own.
        if (wanted)
        {
            none = this.AssignApart(left, logical.Left);
        }
        else
        {
            this.Assign(left, logical.Left);
        }

        this.Made(left);
        var right = this.body.AddBlock();
        var decided = none.Valueless ? -1 : this.body.AddBlock();
        var join = this.body.AddBlock();
        var and = logical.Akind == KotoKind.And;
        if (decided < 0)
        {
            none.Block = this.current; // The left's whole continuation has no value.
        }
        else
        {
            this.Branch(left, logical.Left, and ? decided : right, and ? right : decided);
            this.current = decided;
            this.Use(destination, MirOperand.Copy(left), logical);
            this.body.Terminate(decided, MirTerminator.Goto(join, this.Info(logical)));
        }

        var aside = -1; // The operation's value-less paths, which its consumer takes on.
        if (none.Block >= 0)
        {
            // SPEC 13.4, 14.10.3: a left without a value is tested on its own paths; the side it would decide gives the operation none.
            (this.current, aside) = (none.Block, this.body.AddBlock());
            this.Branch(left, logical.Left, and ? aside : right, and ? right : aside);
        }

        this.current = right;
        this.Assign(destination, logical.Right);
        var rest = this.TakeLeft(logical.Right); // The right operand's value-less paths.
        var valueless = wanted && rest.Valueless; // SPEC 14.10.3: a right operand without a value gives the operation none on that path.
        if (valueless)
        {
            rest.Block = this.body.AddBlock();
            this.body.Terminate(this.current, MirTerminator.Unreachable(this.Info(logical.Right), rest.Block));
        }
        else
        {
            this.Join(join, logical.Right);
        }

        if (rest.Block >= 0 && aside >= 0)
        {
            this.body.Terminate(rest.Block, MirTerminator.Goto(aside, this.Info(logical.Right)));
        }

        this.Hand(join, aside >= 0 ? aside : rest.Block, decided >= 0 || !valueless, this.Info(logical));
    }

    // SPEC 13.5.4, 13.6.1, 5.4: a numeric, wrapping, bit, pointer or object conversion, a Cast of its operand, Proven where it checks
    // nothing; a folded direct literal is its constant and evaluates nothing, a fitted literal is its operand, and a Never operand only
    // diverges. A case adaptation (SPEC 8.14) is an Adapt, whose operation each Semantics case selects, as a call's input where it produces
    // one (input).
    private void Convert(MirPlace destination, ConversionKoto conversion, BoundType type, bool input)
    {
        ref readonly var row = ref HirTables.PlanOf(conversion);
        var binding = HirTables.Conversion(conversion);
        if (row.Folded is { } wrapped && binding == ConversionBinding.Wrap && type.Width == 0)
        {
            // DECISIONS R7-M14 (G658): a folded wrap to a Type whose instance decides its width holds the exact value modulo 2^128
            // (Binding, TyCtxt.Normalize); MIR states the wrap as a Wrap Cast of that i128 constant, which takes each instance's low
            // bits, so a widthless Integer constant stays a generic literal, 0 through 127.
            var wide = this.body.AddOperand(MirOperand.Const(this.body.Const(new(MirConstKind.Integer, BoundType.Primitives["i128"], wrapped))));
            this.Set(destination, MirRvalue.Cast(MirCastKind.Wrap, wide, type) with { Proven = true }, conversion);
        }
        else if (row.Folded is { } folded)
        {
            this.Use(
                destination,
                MirOperand.Const(
                this.body.Const(
                new(
                type.IsFloatingPoint ? MirConstKind.Float : MirConstKind.Integer,
                type,
                folded))),
                conversion);
        }
        else if (binding == ConversionBinding.Literal)
        {
            this.Assign(destination, conversion.Left);
        }
        else if (binding == ConversionBinding.Abrupt)
        {
            var value = this.Hold(TypeOf(conversion.Left), conversion.Left);
            this.Assign(value, conversion.Left);
            this.Made(value);
        }
        else if (binding == ConversionBinding.CaseAdaptation)
        {
            this.Adapt(destination, conversion, (ExplicitAdaptationPlan)row.Plan!, input);
        }
        else
        {
            // SPEC 13.6.1, 15.1.5 (DECISIONS BU-27): an upcast to a view of another Semantics borrows its operand's payload in the view's
            // mode, one of its own Semantics Reborrows the stored exclusive reference; either is the reference Binding names for the upcast's
            // borrow, to the payload in the view's Semantics and of the view's Origin, whose view the Cast then changes.
            var borrowed = HirTables.AdjustOf(conversion.Left) is { Adaptation: HirAdaptation.SharedBorrow or HirAdaptation.ExclusiveBorrow } or
                { Acquire: HirAcquire.Reborrow, Adaptation: HirAdaptation.None } && TypeOf(conversion.Left).Components is [var payload]
                ? compilation.Types.Reference(type.Semantics, payload, type.Origin) : null;
            var start = this.arguments.Count;
            this.arguments.Add(this.Operand(conversion.Left, borrowed));
            if (this.Rests(conversion, destination, start))
            {
                return;
            }

            var source = this.TypeOf(this.arguments[start])!;
            var kind = binding switch
            {
                ConversionBinding.Wrap => MirCastKind.Wrap,
                ConversionBinding.Bits => MirCastKind.Bits,
                ConversionBinding.ObjectUpcast => MirCastKind.Upcast,
                ConversionBinding.Pointer => MirTypes.PointerCast(source),
                _ when source.IsFloatingPoint == type.IsFloatingPoint => source.IsFloatingPoint ? MirCastKind.Floating : MirCastKind.Integer,
                _ => MirCastKind.Numeric,
            };

            // IMPL 21.3.3: an integer conversion whose source range lies within its target's checks nothing (Within), nor does a widening
            // floating-point one or one from an integer to a floating-point Type.
            var proven = kind switch
            {
                MirCastKind.Integer => this.Within(source, type),
                MirCastKind.Floating => ReferenceEquals(type, BoundType.F64),
                MirCastKind.Numeric => type.IsFloatingPoint,
                _ => true,
            };

            this.Set(destination, MirRvalue.Cast(kind, this.Flush(start), type) with { Proven = proven }, conversion);
        }
    }

    // SPEC 8.14, 13.5.3: a case adaptation of its plan (MirCases.Adapt resolves it per Semantics case): the operand acquired by value, a
    // Place Copied (Binding proved Copy where a case acquires it by value) or a temporary moved, beside the token of Binding's source Type;
    // the payload is the Place one implicit layer below the operand's, which an object borrow borrows. As an invocation's input, its
    // exclusive borrow is two-phase (A3 E13 (4)). A payload in an Opaque temp is adapted by none: the value is derived (Unlent).
    private void Adapt(MirPlace destination, BinaryKoto conversion, ExplicitAdaptationPlan plan, bool input)
    {
        var temporary = HirTables.AdjustOf(conversion.Left).Acquire == HirAcquire.Temporary;
        var operand = temporary ? this.Value(conversion.Left) : this.Place(conversion.Left);
        var payload = this.FollowLayers(operand, 1);
        if (this.Unlent(payload, plan.Target) is { } derived)
        {
            this.Set(destination, derived, conversion);
            return;
        }

        var start = this.body.AddOperand(temporary ? MirOperand.Move(operand) : MirOperand.Copy(operand));
        this.body.AddOperand(MirOperand.Const(this.body.Const(new(MirConstKind.TypeToken, plan.Source))));
        var flags = (byte)((plan.IsShorthand ? MirRvalue.AdaptShorthand : 0) | (input ? MirRvalue.AdaptInput : 0));
        this.Set(destination, MirRvalue.Adapt(start, payload, plan.Target, flags), conversion);
    }

    // IMPL 21.3.3: whether an operation cannot Abort: it checks nothing (a comparison, a bit operation, or an operation of a floating-point,
    // raw pointer or wrapping Type), or a literal right operand proves its check: a divisor other than 0 and, for a checked signed
    // quotient, -1; a shift count below the left operand's width.
    private bool Proven(MirBinaryOp op, BoundType type, in MirOperand right)
    {
        var literal = right.Kind == MirOperandKind.Const && this.body.Consts[right.Arg].Kind == MirConstKind.Integer
            ? this.body.Consts[right.Arg].Bits : (Int128?)null;
        return op switch
        {
            MirBinaryOp.Add or MirBinaryOp.Sub or MirBinaryOp.Mul => type.IsFloatingPoint || type.IsWrappingInteger || type.IsPointer,
            MirBinaryOp.Div or MirBinaryOp.Rem => type.IsFloatingPoint || (literal is { } divisor && divisor != 0 && (divisor != -1 ||
                op == MirBinaryOp.Rem || !type.IsInteger || !type.IsSigned)),
            MirBinaryOp.Shl or MirBinaryOp.Shr => literal is { } count && count >= 0 && count < type.Width,
            _ => true,
        };
    }

    // IMPL 21.3.3: whether an integer Type's range lies within another's (T and Wrapping<T>, u8 in u32, i8 in i64), so converting between
    // them checks nothing; false where an instance decides a width.
    private bool Within(BoundType source, BoundType target)
    {
        var (from, to) = (source.Width, target.Width);
        if (from == 0 || to == 0)
        {
            return false;
        }

        var (signed, wide) = (source.IsSigned, target.IsSigned);
        return (wide || !signed) && from - (signed ? 1 : 0) <= to - (wide ? 1 : 0);
    }
}
