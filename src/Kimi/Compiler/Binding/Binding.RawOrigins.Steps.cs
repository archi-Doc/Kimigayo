// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, steps (SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-41, BU-46, BU-113; contract in Binding.RawOrigins.cs): the
// authority a raw layer's Origin can keep, which retention and the TyCtxt views read after Binding: by its Origin (StepOf, which the hold
// walk reads) and a layer an instance stores (by WrittenAt, the Type its declaration writes there).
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

    // DECISIONS BU-58: the Type an instance's declaration writes (WrittenType) at a struct's Field `part`, or at the payload an enum's
    // Case `part` selects by the first position, then at the inline positions below it, while it is a Tuple, a fixed array or a raw layer
    // (Written): null at or past any other Type (a Type parameter, a pair layer, a nominal, an open
    // projection) and where the declaration writes no such part (`writes` false; an enum's [] is null). Monotone from a part's first
    // positions; it reads the declaration only, never an instance's kept part, in O(|positions|).
    internal static BoundType? WrittenAt(BoundType instance, int part, ReadOnlySpan<int> positions, out bool writes)
    {
        var adt = instance.Symbol?.Adt;
        var structure = AdtDef.IsStruct(instance);
        var written = WrittenType(structure ? (uint)part < (uint)adt!.Fields.Length ? adt.Fields[part] : null
            : adt is not null && (uint)part < (uint)adt.Cases.Length && adt.Cases[part] is { } selected && positions.Length > 0 &&
                (uint)positions[0] < (uint)selected.Payload.Length ? selected.Payload[positions[0]] : null);
        writes = written is not null;
        for (var i = structure ? 0 : 1; i < positions.Length && written is not null; i++)
        {
            written = InlinePart(written, positions[i]);
        }

        return Written(written);
    }

    // The declared slot a raw Origin names: an Input atom's target slot (a projection `x.s` whose slot argument is omitted) with the
    // Type of the input it projects (`instance`), a declaration's own slot (no instance: its declaration's cases); null for any other.
    private static OriginParameter? NamedSlot(BoundOrigin? atom, out BoundType? instance)
    {
        instance = atom?.Kind == OriginKind.Input ? atom.Occurrence?.BoundType : null;
        return atom switch
        {
            { Kind: OriginKind.Input, Occurrence.BoundType.Symbol.Schema: { } schema } when (uint)atom.TargetSlot < (uint)schema.Origins.Count
                => schema.Origins[atom.TargetSlot],
            { Kind: OriginKind.Parameter, Slot: >= 0, Binder: DeclarationContainerKoto { BoundSymbol.Schema: { } schema } }
                when atom.Slot < schema.Origins.Count => schema.Origins[atom.Slot],
            _ => null,
        };
    }

    // The component a Tuple's or fixed array's inline position selects; null for any other Type or none.
    private static BoundType? InlinePart(BoundType? type, int position)
        => type is { Kind: BoundTypeKind.Tuple } && (uint)position < (uint)type.Components.Count ? type.Components[position]
            : type is { Kind: BoundTypeKind.FixedArray } ? type.Components[0] : null;

    // BU-35's `written` (DECISIONS BU-58): a Type a declaration writes while it is a Tuple, a fixed array or a raw layer, the one form
    // WrittenAt and the hold walk (Held) read; null for any other.
    private static BoundType? Written(BoundType? written)
        => written is { IsPointer: true } || written?.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray ? written : null;
}
