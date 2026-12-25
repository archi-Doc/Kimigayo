// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// One source operation, with input inference already complete. Selection changes neither the syntax nor its bindings.
internal sealed class ExplicitAdaptationPlan
{
    internal BoundType Source { get; set; } = null!;

    internal BoundType Target { get; set; } = null!;

    internal uint Operations { get; set; }

    internal bool IsShorthand { get; set; }

    internal BoundType? AddressBorrow { get; set; }

    internal bool Creates => (this.Operations & (1U << (int)ConversionBinding.ObjectCreation)) != 0;

    // SPEC 13.5.2: the operation is selected by the written target and the operand's Type structure, every Origin set aside
    // (SameStructuralPart), both read (InOneForm) or case Types; the result's Origins are fitted after selection (Binding.FitsResult). A raw pointer conversion keeps SPEC 5.4's
    // exact reading (PointerOperation). `failure` is the failure of the identity walk that left no operation (OE-417; none where it held a
    // rested side and failed nowhere else), a Shape where no walk decided it, for the record a None takes (FailMismatch).
    internal static ConversionBinding Select(Binding binding, BoundType source, BoundType target, out Binding.ComparisonFailure failure, bool shorthand = false)
    {
        failure = Binding.ComparisonFailure.Shape;
        if (target.IsPointer && shorthand && !ReferenceEquals(source, target))
        {
            return binding.SameStructuralPart(source, target.Components[0], out failure) ? ConversionBinding.Address : ConversionBinding.None;
        }

        if (target.HandleMode is not null)
        {
            if (source.HandleMode is not null)
            {
                return source.Semantics != target.Semantics ? ConversionBinding.None
                    : binding.SameStructuralPart(source, target) ? ConversionBinding.Identity : ConversionBinding.ObjectUpcast;
            }

            return source.Semantics == SemanticsKind.Owner && binding.SameStructuralPart(source, target.Components[0], out failure)
                ? ConversionBinding.ObjectCreation : ConversionBinding.None;
        }

        if (target.SafeReferent is { } referent)
        {
            return binding.SameStructuralPart(source, referent, out failure) ? ConversionBinding.Borrow : ConversionBinding.None;
        }

        if (target.IsObjectBorrow)
        {
            if ((source.HandleMode is not null || source.IsObjectBorrow) &&
                (target.Semantics != SemanticsKind.ObjUniq || source.Semantics is SemanticsKind.Obj or SemanticsKind.ObjUniq))
            {
                return binding.SameStructuralPart(source.Components[0], target.Components[0]) ? ConversionBinding.Borrow : ConversionBinding.ObjectUpcast;
            }

            return ConversionBinding.None;
        }

        if (IsRawPointerForm(source, target))
        {
            return PointerOperation(source, target);
        }

        return binding.SameStructuralPart(source, target, out failure) ? ConversionBinding.Identity : ConversionBinding.None;
    }

    // SPEC 13.5.1's raw pointer forms, PointerOperation's domain: a conversion whose operand or target is a raw pointer.
    internal static bool IsRawPointerForm(BoundType source, BoundType target) => source.IsPointer || target.IsPointer;

    // SPEC 5.4's conversion rows (P@raw is the Address row's): a pointer whose Type is the target's after normalization, read exactly,
    // is an ordinary Copy; otherwise a pointer converts to another pointer Type or usize, and usize to a pointer; None for any other pair.
    internal static ConversionBinding PointerOperation(BoundType source, BoundType target)
        => ReferenceEquals(source, target) ? ConversionBinding.Identity
            : (source.IsPointer && (target.IsPointer || ReferenceEquals(target, BoundType.USize))) ||
                (ReferenceEquals(source, BoundType.USize) && target.IsPointer) ? ConversionBinding.Pointer : ConversionBinding.None;
}
