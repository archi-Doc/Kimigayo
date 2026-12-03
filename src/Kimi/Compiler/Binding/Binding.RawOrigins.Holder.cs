// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, owning raw layers (`during self`; SPEC 5.7 Reading and Writing a Field; DECISIONS BU-24, R4-M105, R7-M195; contract in
// Binding.RawOrigins.cs): a Type holding one in inline storage (HoldsHolder), the layer a Place's stored part holds (HolderPlace), the
// layer read as `raw/T` (ReadHolder, ReplaceHolder), and whether a write puts a pointer in a layer (JudgeHolderWrite). An exclusive borrow
// of its Place is PlaceAuthority's verdict (OwningLayerBorrow, SPEC 5.7 J4), never an access verdict here.
public sealed partial class Binding
{
    // Whether a Type holds a `during self` layer in its inline storage: the layer, or a Tuple or fixed array with a component holding one
    // (its Origin summary's bit, Binding.OriginSummaries).
    private bool HoldsHolder(BoundType type) => this.SummaryOf(type).HoldsHolder;

    // SPEC 5.7 Writing a Field (DECISIONS R7-M195): the owning raw layer a Place is or encloses: its stored part (PathOrigin's Stored, the
    // leaf's stored Type in the stored Field its inline selections start from, on every path) where that holds a layer, else null. A
    // struct or enum value holds no layer inline, so a Place selecting no stored Field is no layer's Place.
    private BoundType? HolderPlace(Koto place) => this.PathOrigin(place).Stored is { } stored && this.HoldsHolder(stored) ? stored : null;

    // SPEC 5.1, 5.7 (R4-M105, OQ-R1 (a)): what a write of `source` puts in a `during self` layer that `stored` is or holds inline, other
    // than the null literal: `source` itself at the layer, or the first such element at a layer's position of a Tuple or array literal,
    // recursively; any other source reaches the layers as a whole. Null when every layer receives null. A failed part (PartFailed) is
    // no evidence of what it writes (rule W, DECISIONS BU-79): it is passed over, its own record reported, and the other layers judged.
    // Only the elements the stored Tuple has are walked: a longer Tuple literal is its fit's misfit, and that check owns its record.
    private Koto? NonNullAtLayers(BoundType stored, Koto source)
    {
        source = KotoHelper.UnwrapParentheses(source);
        if (this.PartFailed(source))
        {
            return null;
        }

        if (stored.RawOrigin?.Kind == OriginKind.Holder)
        {
            return source is NullLiteralKoto ? null : source;
        }

        var elements = (stored.Kind, source) switch
        {
            (BoundTypeKind.Tuple, TupleLiteralKoto tuple) => tuple.Elements,
            (BoundTypeKind.FixedArray, ArrayLiteralKoto array) => array.Elements,
            _ => null,
        };
        for (var i = 0; elements is not null && i < elements.Count && (stored.Kind == BoundTypeKind.FixedArray || i < stored.Components.Count); i++)
        {
            var part = stored.Components[stored.Kind == BoundTypeKind.FixedArray ? 0 : i];
            if (this.HoldsHolder(part) && this.NonNullAtLayers(part, elements[i]) is { } written)
            {
                return written;
            }
        }

        return elements is null ? source : null;
    }

    // SPEC 5.7 Reading a Field (S1-h44): a `during self` layer is read as `raw/T`, whatever Place it is read at (a Field, a Case payload
    // or a key past the layer): a read states no Origin.
    private BoundType ReadHolder(BoundType type) => type.CarriesRawOrigin && this.HoldsHolder(type) ? this.ReplaceHolder(type, type, null) : type;

    // `type` with each `during self` layer that `marks`, a Type of its structure, has at the same position stated with `image`. A part
    // of `marks` holding no layer is `type`'s part unchanged (HoldsHolder, its Origin summary's bit), so only the parts holding one are
    // rebuilt, each a Tuple or fixed array a declaration writes inline: no Type argument or projection states `during self` (SPEC 5.7;
    // PLAN G309).
    private BoundType ReplaceHolder(BoundType marks, BoundType type, BoundOrigin? image)
    {
        if (marks.RawOrigin?.Kind == OriginKind.Holder)
        {
            return this.types.Pointer(type.Components[0], image);
        }

        if (!this.HoldsHolder(marks))
        {
            return type;
        }

        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = this.ReplaceHolder(marks.Components[i], type.Components[i], image);
            }

            return this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // SPEC 5.7 Writing a Field (DECISIONS R7-M195): a write of `source` to storage whose Type `stored` is or holds a layer (an `=`'s
    // HolderPlace, a Case payload's stored Type, a Field's declared Type at its initializer) needs an unsafe context unless it puts null in
    // every layer (NonNullAtLayers). The verdict, true or false, is `at`'s HolderWrite, which the unsafe-context rule reads
    // (RequiresUnsafe). It records nothing: the source fits the layer's raw/T (ReplaceHolder with no Origin), so no relation forms.
    private bool JudgeHolderWrite(BoundType stored, Koto source, Koto at)
    {
        var write = this.NonNullAtLayers(stored, source) is not null;
        HirTables.WriteHolderWrite(at, write);
        return write;
    }
}
