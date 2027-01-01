// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// Which operands an rvalue's value is (val, A3 5): what a check of the location takes them for (MirBorrows.CheckSets' KeptOperands). What the value
// carries, by position, is MirFlows'.
internal sealed partial class MirBorrows
{
    // The leading operands whose values an rvalue's value is (val, A3 5), the one statement of that rule: its first where it keeps it
    // (Keeps), all of an aggregate's (a Closure's environment included), none of another's. Value unions them on a state and
    // MirBorrows.Holders' Flowing follows them.
    private int ValueOperands(in MirRvalue rvalue) => rvalue.Kind switch
    {
        _ when this.Keeps(rvalue) => 1,
        MirRvalueKind.Aggregate => rvalue.Count,
        _ => 0,
    };

    // Whether an rvalue's value is its first operand's (val, A3 5): a Use, an Adapt, a value-keeping Cast (Erasure, a change of View, between raw
    // pointer Types, 5.4) or a raw pointer's displacement (5.3); the may-set (ValueOperands) reads it.
    // An operand of no Type, a derived temp's read (PLAN G1073, MirCases.KnownTypeOf), is no raw pointer (rule W). Each kind has its
    // row; a kind without one is an InternalInvariant.
    private bool Keeps(in MirRvalue rvalue) => rvalue.Kind switch
    {
        MirRvalueKind.Use or MirRvalueKind.Adapt => true,
        MirRvalueKind.Cast => (MirCastKind)rvalue.Op switch
        {
            MirCastKind.Erasure or MirCastKind.Upcast or MirCastKind.ObjectDowncast => true,
            MirCastKind.Pointer => rvalue.Type is { IsPointer: true },
            MirCastKind.Integer or MirCastKind.Floating or MirCastKind.Numeric or MirCastKind.Wrap => false, // Numeric.
            MirCastKind.Bits or MirCastKind.IntToPointer => false, // A bit pattern.
            _ => throw new InvalidOperationException($"A5's val has no row for the cast kind {rvalue.Op} (InternalInvariant)."),
        },
        MirRvalueKind.BinaryOp => (MirBinaryOp)rvalue.Op is MirBinaryOp.Add or MirBinaryOp.Sub &&
            cases.KnownTypeOf(this.body.Operands[rvalue.Start]) is { IsPointer: true },
        MirRvalueKind.Ref or MirRvalueKind.Storage => false, // An issue or an address.
        MirRvalueKind.UnaryOp or MirRvalueKind.Discriminant or MirRvalueKind.Len => false, // A scalar of its operand.
        MirRvalueKind.Aggregate or MirRvalueKind.Opaque => false, // All operands (ValueOperands); Φ_E.
        _ => throw new InvalidOperationException($"A5's val has no row for the rvalue kind {rvalue.Kind} (InternalInvariant)."),
    };
}
