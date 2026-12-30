// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, owning raw layers (`raw{own}`; SPEC 5.7 Reading and Writing a Field; DECISIONS BU-24, R4-M105, R7-M195; contract in
// Binding.RawOrigins.cs): the whole Type of a struct's Field or of a Case's payload element (IsOwningLayer), the layer that is a Place's
// Type (HolderPlace), the layer read and written as `raw/T` (ReadHolder), and the need of an unsafe context, one fact for the write that
// puts a pointer in a layer (WritesHolder, which JudgeHolderWrite records at a write expression and the standard `set` bridge reads) and
// for the exclusive borrow of its Place (JudgeHolderBorrow).
public sealed partial class Binding
{
    // Whether a Type is a `raw{own}` layer. No other Type holds one in its inline storage (WrittenRawOrigin).
    private static bool IsOwningLayer(BoundType type) => type.RawOrigin?.Kind == OriginKind.Holder;

    // SPEC 5.7 Writing a Field (DECISIONS R7-M195): the owning raw layer that a Place is, on every path: the Type of the stored Field it
    // selects; null for any other Place.
    private static BoundType? HolderPlace(Koto place)
        => KotoHelper.UnwrapParentheses(place) is MemberAccessKoto member && HirTables.Symbol(member) is { Property.IsStored: true, Type: { } stored } &&
            IsOwningLayer(stored) ? stored : null;

    // SPEC 5.7 Writing a Field: the judgment at an explicit exclusive borrow that is final (a conversion's, or its case row's): safe code
    // writes any pointer through it, so it needs the context that such a write needs, by the same fact at the borrow. A `uniq` match
    // binding of a payload element is the other such borrow (BindPattern).
    private static void JudgeHolderBorrow(ConversionKoto borrow) => HirTables.WriteHolderWrite(borrow, HolderPlace(borrow.Left) is not null);

    // SPEC 5.7 Reading and Writing a Field (S1-h44, h31): a `raw{own}` layer is read and written as `raw/T`, whatever Place it is read
    // at (a Field, a Case payload or a key past the layer) or written at (an `=`'s target, a Field's initializer, a Case payload's
    // construction, CompletePayloads): neither states an Origin.
    private BoundType ReadHolder(BoundType type) => IsOwningLayer(type) ? this.types.Pointer(type.Components[0]) : type;

    // SPEC 5.1, 5.7 Writing a Field, 5 (DECISIONS R7-M195): whether a write of `source` to storage of Type `stored` needs an unsafe
    // context: it puts a source other than the null literal in a layer. A failed source (PartFailed) is no evidence of what it writes (rule
    // W, DECISIONS BU-79), its own record reported. A write no expression states (`source` null: the standard `set` bridge's input, SPEC
    // 11.9.2) puts a value there. The rule's one judgment.
    private bool WritesHolder(BoundType stored, Koto? source)
        => IsOwningLayer(stored) && (source is null || (KotoHelper.UnwrapParentheses(source) is not NullLiteralKoto and var written && !this.PartFailed(written)));

    // The judgment at a write expression (an `=`'s HolderPlace, a Case payload's stored Type, a Field's declared Type at its initializer):
    // `at`'s HolderWrite, which the unsafe-context rule reads (RequiresUnsafe). It records nothing: the source fits the layer's raw/T
    // (ReadHolder), so no relation forms.
    private bool JudgeHolderWrite(BoundType stored, Koto source, Koto at)
    {
        var write = this.WritesHolder(stored, source);
        HirTables.WriteHolderWrite(at, write);
        return write;
    }
}
