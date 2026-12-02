// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, owning raw layers (`during self`; SPEC 5.7 Reading and Writing a Field; DECISIONS BU-24, R4-M105, R7-M195; contract in
// Binding.RawOrigins.cs): a Type holding one in inline storage (HoldsHolder), the layer a Place's stored part holds (HolderPlace), whether
// a constructor's or drop's receiver holds a layer a path reaches (ReceiverHolds), the layer read at a Place with the Origin its path is
// reached through (ReadHolder, ReplaceHolder), whether a write puts a pointer in a layer (JudgeHolderWrite), and an exclusive borrow of
// its Place reached through no dereference (JudgeHolderPlace).
public sealed partial class Binding
{
    // Whether a Type holds a `during self` layer in its inline storage: the layer, or a Tuple or fixed array with a component holding one
    // (its Origin summary's bit, Binding.OriginSummaries).
    private bool HoldsHolder(BoundType type) => this.SummaryOf(type).HoldsHolder;

    // SPEC 5.7 Writing a Field (DECISIONS R7-M195): the owning raw layer a Place is or encloses: its stored part (PathOrigin's Stored, the
    // leaf's stored Type in the stored Field its inline selections start from, on every path) where that holds a layer, else null. A
    // struct or enum value holds no layer inline, so a Place selecting no stored Field is no layer's Place.
    private BoundType? HolderPlace(Koto place) => this.PathOrigin(place).Stored is { } stored && this.HoldsHolder(stored) ? stored : null;

    // SPEC 5.7 Origins, Reading and Writing a Field (DECISIONS R4-M105, OQ-R1 (a); BU-24; PLAN G1119): whether `path` reaches a `during
    // self` layer "through `self` in the constructors and drop of the struct or enum whose inline storage holds the layer": the stored
    // Field holding the layer (Field, a Tuple or fixed-array selection below it included: Stored) is selected directly from a special
    // receiver (Receiver), which then is the layer's holding value ("`self` names the holding value"). There the layer reads with the
    // receiver's Origin (ReadHolder) and its exclusive borrow is not judged (JudgeHolderPlace): the one decision both read. Below another
    // stored Field (`self.inner.data`, at any depth) the holding value is that Field's, which no Origin expression names (15.2.1), so the
    // layer reads with no Origin and its borrow is judged: construction rights cover the receiver's own Fields only (6.3.4, 15.1.2).
    private bool ReceiverHolds(in RawPath path) => Receiver(path.Field?.Left) is not null && path.Stored is { } stored && this.HoldsHolder(stored);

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

    // SPEC 5.7, Reading a Field: a `during self` layer read at `place` (a Field, or a Subject a payload is selected from in place)
    // states the Origin of the last borrow or raw pointer the path dereferences (PathOrigin), the special receiver's where it holds the
    // layer (ReceiverHolds), or none through no dereference; null after a located Unsupported_Kd at `node` (U2).
    private BoundType? ReadHolder(BoundType type, Koto place, Koto node)
    {
        if (!type.CarriesRawOrigin || !this.HoldsHolder(type))
        {
            return type;
        }

        var path = this.PathOrigin(place);
        if (path.Dereferences is null)
        {
            this.Fail(node, BindingFailure.Unsupported);
            return null;
        }

        return this.ReplaceHolder(type, type, path.Dereferences == true || this.ReceiverHolds(path) ? path.Origin : null);
    }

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

    // SPEC 5.7 (DECISIONS R4-M105, OQ-R1 (a); R4-M110; R4-M117 item 6): an exclusive borrow, written or a receiver's implicit one
    // (JudgeCallFit), of a `during self` layer's Place or an enclosing Tuple or fixed-array Place reached through no dereference, except
    // through `self` in the constructors and drop of the Type whose inline storage holds the layer (ReceiverHolds), is an Origin relation
    // problem of `at` that forms no relation and leaves `at` Resolved (R7-O1 B4; SPEC 15.6.1: a failed relation adds no constraint, so the
    // access's Loans reach MIR; 23.1.2): the holder's storage, which no Origin expression names, outlives the Unstated Origin of the
    // Place's read Type, which the borrow admits. C1a's J4 (an exclusive borrow is an error on every path, R7-M195) replaces it.
    private void JudgeHolderPlace(Koto place, Koto at)
    {
        if (this.PathOrigin(place) is { Dereferences: false, Stored: { } stored } path && this.HoldsHolder(stored) && !this.ReceiverHolds(path))
        {
            var relation = new OriginRelationFact(at, BoundOrigin.Unstated, this.SuppliedAtUse(BoundOrigin.Unstated, at), BoundOrigin.Holder, Equality: false, stored, Refuted: true);
            this.RecordResolvedOrigin(at, relation);
        }
    }
}
