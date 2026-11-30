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

    internal static ConversionBinding Select(Binding binding, BoundType source, BoundType target, bool shorthand = false)
    {
        if (target.IsPointer && shorthand && !ReferenceEquals(source, target))
        {
            return ReferenceEquals(source, target.Components[0]) ? ConversionBinding.Address : ConversionBinding.None;
        }

        if (target.HandleMode is not null)
        {
            if (source.HandleMode is not null)
            {
                return source.Semantics != target.Semantics ? ConversionBinding.None
                    : ReferenceEquals(source, target) ? ConversionBinding.Identity : ConversionBinding.ObjectUpcast;
            }

            return source.Semantics == SemanticsKind.Owner && ReferenceEquals(source, target.Components[0])
                ? ConversionBinding.ObjectCreation : ConversionBinding.None;
        }

        if (target.SafeReferent is { } referent)
        {
            return ReferenceEquals(source, referent) ? ConversionBinding.Borrow : ConversionBinding.None;
        }

        if (target.IsObjectBorrow)
        {
            if ((source.HandleMode is not null || source.IsObjectBorrow) &&
                (target.Semantics != SemanticsKind.ObjUniq || source.Semantics is SemanticsKind.Obj or SemanticsKind.ObjUniq))
            {
                return ReferenceEquals(source.Components[0], target.Components[0]) ? ConversionBinding.Borrow : ConversionBinding.ObjectUpcast;
            }

            return ConversionBinding.None;
        }

        if (IsRawPointerForm(source, target))
        {
            return PointerOperation(source, target);
        }

        if (ReferenceEquals(source, target))
        {
            return ConversionBinding.Identity;
        }

        return ConversionBinding.None;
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
