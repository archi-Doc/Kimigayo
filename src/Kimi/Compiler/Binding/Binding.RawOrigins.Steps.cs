// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Raw Origins, steps (SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-41, BU-46, BU-113; contract in Binding.RawOrigins.cs): the
// authority a raw layer's Origin can keep, which retention and the TyCtxt views read after Binding (StepOf, which the hold walk reads),
// what a `during self` layer admits (SelfAdmitted), and the Type a declaration writes at an inline position (InlinePart, Written).
public sealed partial class Binding
{
    // SPEC 5.7, 5.2.1 condition 3 (DECISIONS BU-24; R4's constraint 2): the authority a raw layer's Origin can keep, by its Origin: `self`
    // (the owning mark, Holder) Own, any other Address. A raw layer's own Origin is the owning mark, Unstated (a kept part's layer its
    // declaration writes without `during`, DECISIONS BU-46), none or, left by a reported error, Unbound (raw-c C1b), so no other step has
    // a row; the hold walk (RawHoldings) reads this rule.
    internal static HoldStep StepOf(BoundType layer) => layer.RawOrigin?.Kind == OriginKind.Holder ? HoldStep.Own : HoldStep.Address;

    // SPEC 5.7 Calls ("for self, the holding value's Type"; the owner's Q2 (a)): what a `during self` layer of a stored part admits past
    // it besides its pointee, the one reading of it, which RawHoldings publishes to every reader as row 13's entries: the holding instance's
    // Type arguments by their actual Types (`arguments`), or, where the instance has an Origin argument, the write fact instead (true): any
    // value at each of them.
    internal static bool SelfAdmitted(BoundType? holder, out IReadOnlyList<BoundType> arguments)
    {
        var write = holder is { OriginArguments.Count: > 0 };
        arguments = write || holder is null ? [] : holder.Components;
        return write;
    }

    // The component a Tuple's or fixed array's inline position selects; null for any other Type or none.
    private static BoundType? InlinePart(BoundType? type, int position)
        => type is { Kind: BoundTypeKind.Tuple } && (uint)position < (uint)type.Components.Count ? type.Components[position]
            : type is { Kind: BoundTypeKind.FixedArray } ? type.Components[0] : null;

    // BU-35's `written` (DECISIONS BU-58): a Type a declaration writes while it is a Tuple, a fixed array or a raw layer, the one form
    // the hold walk (Held) reads; null for any other.
    private static BoundType? Written(BoundType? written)
        => written is { IsPointer: true } || written?.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray ? written : null;
}
