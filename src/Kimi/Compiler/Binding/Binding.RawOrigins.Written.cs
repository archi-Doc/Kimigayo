// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Raw Origins, written forms (SPEC 5.7 Origins; DECISIONS BU-24; contract in Binding.RawOrigins.cs): the Origin a raw layer writes
// (WrittenRawOrigin), the owning mark or one InvalidOrigin at the layer (FailOrigin).
public sealed partial class Binding
{
    // SPEC 3.3.2, 5.7 Origins (S1-h44, S2-h23, S2-h24; DECISIONS BU-24): a raw layer states only the owning mark, `{own}`, on a
    // layer in inline storage (a Field's or Case payload's Type or a Tuple or fixed-array element of one): it names the holding value (Holder).
    // Every other written Origin, any name, projection, `static` or meet, and the mark anywhere else, is one InvalidOriginBinding_Kd at the
    // layer with no name lookup; null then.
    private BoundOrigin? WrittenRawOrigin(TypeSemanticsKoto annotation, Koto use)
    {
        var entry = annotation.OriginEntries!.Items[0];
        if (entry.Kind != OriginEntryKind.Own || StorageType(annotation) is null || !InlineStorage(annotation))
        {
            return this.FailOrigin(use);
        }

        HirTables.WriteState(entry.Value, BindingState.Resolved);
        HirTables.WriteMeaning(entry.Value, BoundOrigin.Holder);
        return BoundOrigin.Holder;

        static bool InlineStorage(Koto node)
        {
            while (node.Parent is ParenthesizedTypeKoto or TupleTypeKoto ||
                (node.Parent is FixedArrayTypeKoto array && ReferenceEquals(array.ElementType, node)))
            {
                node = node.Parent;
            }

            var field = node.Parent is VariableKoto variable && ReferenceEquals(variable.TypeKoto, node);
            return node.Parent is SyntaxFormKoto { Akind: KotoKind.EnumCase } || field;
        }
    }

    private BoundOrigin? FailOrigin(Koto use)
    {
        this.Record(use, BindingRequirement.InvalidOrigin, []);
        return null;
    }
}
