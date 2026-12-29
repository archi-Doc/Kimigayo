// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;

namespace Kimi.Compiler.Mir;

// Rvalues and operands (plan 5.4).
// - Responsibility: an rvalue's kind row, operand range, marked Use (a PairAcquire's only, A3 E13 (4)), Opaque site and arity by its
//   kind and Type (Rvalue, Arity), an aggregate's by its shape, the one rule of its operand count and each operand's Type (MirFlows.Shape), a
//   Discriminant's enum Place and a Len's sequence Place (IsSequence); and each operand MirUses reports (Operand): its kind row, a
//   constant in range and an Integer constant its Type's canonical payload or of the widthless family MirTypes.HoldsIntegerConstant
//   publishes, ranged by its member (Holds, G620, G644), a Length constant an isize term the body leaves open (Holds, SPEC 4.4.1), a
//   PairAcquire only as a marked Use's whole rvalue and of its Place's pair
//   binder, a function item constant only as an Assign's Use (G154), and a Copy, but a case site's (Views), only of a Type that
//   is Copy by Binding's rule or by its decision at a node of the body (TyCtxt.Copied; DECISIONS BU-88).
// - Inputs: an Assign's rvalue with its destination's Type; each location's operands, with the positions Statement marks.
// - Outputs: UnknownKind, OperandRange, Operation, Unpublished, Opaque, Arity, Discriminant, Len, Const and Binder findings; each Opaque value
//   counted for Finish; an rvalue whose arity holds goes to the Type tier (MirValidator.Types), which reads an
//   aggregate's shape (MirFlows).
// - Invariants: Rvalue returns false when its operands or its Opaque site are out of range, which MirUses then does not walk.
// - Prohibitions: no Type agreement (MirValidator.Types), no Call rule (MirValidator.Calls) and no proof: a Copy reads
//   Binding's decisions.
internal sealed partial class MirValidator
{
    private partial struct Checker
    {
        public void Operand(in MirOperand operand)
        {
            if (!MirDescriptors.Of(operand.Kind).Defined)
            {
                this.Report(MirViolation.UnknownKind);
            }
            else if (operand.Kind == MirOperandKind.Const && ((uint)operand.Arg >= (uint)body.Consts.Length || !Holds(body.Consts[operand.Arg], body.Key.Decl)))
            {
                this.Report(MirViolation.Const);
            }
            else if (operand.Kind == MirOperandKind.PairAcquire && !this.acquires)
            {
                this.Report(MirViolation.Operation); // A3 E13 (4): always the whole rvalue of an Assign to a local, marked.
            }
            else if (operand.Kind == MirOperandKind.Const && body.Consts[operand.Arg].Kind == MirConstKind.FnItem && !this.used)
            {
                this.Report(MirViolation.Operation); // G154: the collector finds a function item's edge only at a Use (K 4.8).
            }
            else if (operand.Kind == MirOperandKind.Const && body.Consts[operand.Arg].IsRecord && !this.calling)
            {
                this.Report(MirViolation.Operation); // ConstantRecords: a constant record is only a Call's input.
            }
            else if (operand.Kind == MirOperandKind.PairAcquire && this.IsValid(operand.Place) && !body.Binds(
                operand.Arg,
                TyCtxt.PairBinder(body.TypeOf(operand.Place))))
            {
                this.Report(MirViolation.Binder);
            }
            else if (operand.Kind == MirOperandKind.Copy && !this.byCase && this.TypeOf(operand) is { } type && this.copied.Answer(type) is not true and var copy)
            {
                // DECISIONS BU-88: Binding's decisions, read, never made. Without one, a built-in integer operation's abstract Type is a
                // PrimitiveInteger's, which is Copy, and an inline default copy is its template's check, as in SharedPath.
                if (copy == false)
                {
                    this.Report(MirViolation.Operation);
                }
                else if (!this.operates && !this.Unscoped && body.Inlining(this.at.Scope) < 0)
                {
                    this.Report(MirViolation.Unpublished);
                }
            }
        }

        // G620, G644: an Integer constant has a Type of the family MirTypes.HoldsIntegerConstant publishes and holds a value of it: (i) a
        // Type with a width its canonical N-bit payload, sign-extended for every Type (TyCtxt.Normalize, MirConstKind.Integer; an
        // unsigned value of 2^(N-1) and above is negative), isize and usize at the profile's width; (ii) char a Unicode scalar value (SPEC
        // 3.1); (iii) a raw pointer null, 0 (SPEC 5.1); (iv) a Type whose instance decides it a generic literal, 0 through 127, a value of
        // every instance (SPEC 8.7.4; Binding types a literal it fits through an identity premise at the complete Type, BU-72); else a
        // finding. SPEC 4.4.1 (condition (a) of R8-W2 c2a): a Length constant is of isize and its term is open, its slots and Type
        // parameters the body definition's or an enclosing declaration's (Scoped): a closed term is an Integer (MirBuilder.LengthOperand).
        private static bool Holds(in MirConst constant, BindingSymbol? definition) => constant.Kind switch
        {
            MirConstKind.Integer => HoldsInteger(constant),
            MirConstKind.Length => ReferenceEquals(constant.Type, BoundType.ISize) && constant.Value is BoundLength { IsConstant: false } length &&
                Scoped(length, definition),
            _ => true,
        };

        // Holds' Integer row, SPEC's integer constant range: (i) a sized width's canonical payload; else, of the family
        // MirTypes.HoldsIntegerConstant publishes, (ii) a char's Unicode scalar value, (iii) and (iv) a raw pointer's 0, a generic literal's 0 through 127.
        private static bool HoldsInteger(in MirConst constant)
        {
            if (constant.Type.Width is > 0 and var width)
            {
                return TyCtxt.Normalize(constant.Bits, width) == constant.Bits;
            }

            if (!MirTypes.HoldsIntegerConstant(constant.Type))
            {
                return false;
            }

            if (ReferenceEquals(constant.Type, BoundType.Char))
            {
                return constant.Bits >= 0 && constant.Bits <= 0x10FFFF && Rune.IsValid((int)constant.Bits);
            }

            return constant.Bits >= 0 && constant.Bits <= (constant.Type.IsPointer ? 0 : 127);
        }

        // Whether a term's slots and its value Types' parameters are each declared by the definition or a declaration enclosing it.
        private static bool Scoped(BoundLength length, BindingSymbol? definition)
            => (length.Parameter is not { } slot || Within(slot, definition)) && (length.Values is not { } values || Scoped(values, definition)) &&
                (length.Left is not { } left || Scoped(left, definition)) && (length.Right is not { } right || Scoped(right, definition));

        private static bool Scoped(BoundType type, BindingSymbol? definition)
        {
            if (type is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: BindingSymbolKind.TypeParameter } parameter } && !Within(parameter, definition))
            {
                return false;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (type.Components[i] is { HasAbstractPart: true } component && !Scoped(component, definition))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether a generic slot is the definition's own, or of a declaration whose scope the definition's is in.
        private static bool Within(BindingSymbol slot, BindingSymbol? definition)
        {
            var owner = slot.Scope.Owner;
            if (ReferenceEquals(definition?.Declaration, owner))
            {
                return true;
            }

            for (var scope = definition?.Scope; scope is not null; scope = scope.Parent)
            {
                if (ReferenceEquals(scope.Owner, owner))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSequence(BoundType type)
            => type.Kind is BoundTypeKind.FixedArray or BoundTypeKind.Slice or BoundTypeKind.Array or BoundTypeKind.Dictionary ||
                ReferenceEquals(type, BoundType.String);

        // The operands an rvalue has: one or two, a keyed Storage's two, or an aggregate's by its shape (MirFlows.Shape); none for the other kinds.
        private int Arity(in MirRvalue rvalue) => rvalue.Kind switch
        {
            MirRvalueKind.Use or MirRvalueKind.UnaryOp or MirRvalueKind.Cast => 1,
            MirRvalueKind.BinaryOp or MirRvalueKind.Adapt => 2,
            MirRvalueKind.Storage when rvalue.Count != 0 => 2, // A key selection's: the start and the key's Type token (G597).
            MirRvalueKind.Aggregate => MirFlows.Shape(types, rvalue).Count,
            _ => 0,
        };

        // False when the operands or the Opaque site are out of range, which MirUses then does not walk.
        private bool Rvalue(in MirRvalue rvalue, BoundType? destination)
        {
            if (!MirDescriptors.Of(rvalue.Kind).Defined || (rvalue.Kind == MirRvalueKind.Ref && rvalue.Op > (byte)MirRefKind.Raw) ||
                (rvalue.Kind == MirRvalueKind.Storage && rvalue.Op != (byte)MirRefKind.Raw) ||
                (rvalue.Kind == MirRvalueKind.Adapt && rvalue.Op > (MirRvalue.AdaptShorthand | MirRvalue.AdaptInput)))
            {
                this.Report(MirViolation.UnknownKind);
                return false;
            }

            if (!InRange(rvalue.Start, rvalue.Count, body.Operands.Length))
            {
                this.Report(MirViolation.OperandRange);
                return false;
            }

            if (rvalue is { Kind: MirRvalueKind.Use, Op: not 0, Count: 1 } && body.Operands[rvalue.Start].Kind != MirOperandKind.PairAcquire)
            {
                this.Report(MirViolation.Operation); // Only a PairAcquire's Use is marked (A3 E13 (4)).
            }

            if (rvalue.Kind == MirRvalueKind.Opaque && (uint)rvalue.Arg >= (uint)body.OpaqueSites.Length)
            {
                this.Report(MirViolation.Opaque);
                return false;
            }

            this.opaqueValues += rvalue.Kind == MirRvalueKind.Opaque ? 1 : 0;
            if (this.Arity(rvalue) != rvalue.Count)
            {
                this.Report(MirViolation.Arity);
            }
            else
            {
                this.Types(rvalue, destination);
            }

            var type = rvalue.Kind is MirRvalueKind.Discriminant or MirRvalueKind.Len && this.IsValid(rvalue.Place) ? body.TypeOf(rvalue.Place) : null;
            if (type is not null && (rvalue.Kind == MirRvalueKind.Discriminant ? !AdtDef.IsEnum(type) : !IsSequence(type)))
            {
                this.Report(rvalue.Kind == MirRvalueKind.Discriminant ? MirViolation.Discriminant : MirViolation.Len);
            }

            return true;
        }
    }
}
