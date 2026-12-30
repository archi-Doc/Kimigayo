// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Raw Origins, owning raw layers (`raw{own}`; SPEC 5.7 Reading and Writing a Field; DECISIONS BU-24, R4-M105, R7-M195; contract in
// Binding.RawOrigins.cs): the whole Type of a struct's Field or of a Case's payload element (IsOwningLayer) and the layer read and written
// as `raw/T` (ReadHolder).
public sealed partial class Binding
{
    // Whether a Type is a `raw{own}` layer. No other Type holds one in its inline storage (WrittenRawOrigin).
    private static bool IsOwningLayer(BoundType type) => type.RawOrigin?.Kind == OriginKind.Holder;

    // SPEC 5.7 Reading and Writing a Field (S1-h44, h31): a `raw{own}` layer is read and written as `raw/T`, whatever Place it is read
    // at (a Field or a Case payload) or written at (an `=`'s target, a Field's initializer, a Case payload's
    // construction, CompletePayloads): neither states an Origin.
    private BoundType ReadHolder(BoundType type) => IsOwningLayer(type) ? this.types.Pointer(type.Components[0]) : type;
}
