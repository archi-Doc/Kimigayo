// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, owning raw layers (`raw{own}`; SPEC 5.7 Reading and Writing a Field; DECISIONS BU-24, R4-M105, R7-M195; contract in
// Binding.RawOrigins.cs): the whole Type of a struct's Field or of a Case's payload element (IsOwningLayer), the layer that is a Place's
// Type (HolderPlace), the layer read and written as `raw/T` (ReadHolder), and the need of an unsafe context (WritesOrLendsHolder), for the
// write that puts a pointer in a layer (WritesHolder) and for the exclusive borrow of its Place.
public sealed partial class Binding
{
    // Whether a Type is a `raw{own}` layer. No other Type holds one in its inline storage (WrittenRawOrigin).
    private static bool IsOwningLayer(BoundType type) => type.RawOrigin?.Kind == OriginKind.Holder;

    // SPEC 5.7 Writing a Field (DECISIONS R7-M195): the owning raw layer that a Place is, on every path: the Type of the stored Field it
    // selects; null for any other Place.
    private static BoundType? HolderPlace(Koto place)
        => KotoHelper.UnwrapParentheses(place) is MemberAccessKoto member && HirTables.Symbol(member) is { Property.IsStored: true, Type: { } stored } &&
            IsOwningLayer(stored) ? stored : null;

    // SPEC 5.7 Writing a Field: the declared Type of the Case payload's element that a Pattern position matches, as its declaration writes
    // it; null for any other position.
    private static BoundType? PatternPart(Koto position)
    {
        while (position.Parent is ParenthesizedKoto grouping)
        {
            position = grouping;
        }

        return position.Parent is SyntaxFormKoto { Parent: SyntaxFormKoto { Akind: KotoKind.CasePattern } owner } payload && HirTables.Symbol(owner)?.EnumCase is { } selected
            ? WrittenType(selected.Payload[payload.Operands.IndexOf(position)]) : null;
    }

    // SPEC 5.7 Reading and Writing a Field (S1-h44, h31): a `raw{own}` layer is read and written as `raw/T`, whatever Place it is read
    // at (a Field or a Case payload) or written at (an `=`'s target, a Field's initializer, a Case payload's
    // construction, CompletePayloads): neither states an Origin.
    private BoundType ReadHolder(BoundType type) => IsOwningLayer(type) ? this.types.Pointer(type.Components[0]) : type;

    // SPEC 5.7 Writing a Field, 5 (DECISIONS R7-M195): whether a resolved node needs an unsafe context for an owning raw layer: an `=`, a
    // Field's initializer or a Case construction that puts a pointer in one (WritesHolder), or an exclusive borrow of its Place, by which
    // safe code would write any pointer: an explicit one, in some admitted case (BorrowsExclusively), or a match binding of a payload
    // element. The unsafe-context rule asks it of the node (RequiresUnsafe); nothing is recorded, for the source fits the layer's raw/T
    // (ReadHolder), so no relation forms.
    private bool WritesOrLendsHolder(Koto node) => node switch
    {
        BinaryKoto { Akind: KotoKind.Equals } write => this.WritesHolder(HolderPlace(write.Left), write.Right),
        PropertyKoto { InitializerKoto: { } initializer } field => this.WritesHolder(HirTables.Symbol(field)?.Type, initializer),
        InvocationKoto when this.TryGetEnumConstruction(node, out var construction) => this.ConstructsHolder(construction!),
        ConversionKoto borrow => HolderPlace(borrow.Left) is not null && this.BorrowsExclusively(borrow),
        SyntaxFormKoto { Akind: KotoKind.BindingPattern } binding => HirTables.Symbol(binding)?.Type is { Semantics: SemanticsKind.Uniq } &&
            PatternPart(binding) is { } part && IsOwningLayer(part),
        _ => false,
    };

    // SPEC 5.1, 5.7 Writing a Field (DECISIONS R7-M195): whether a write of `source` to storage of the declared Type `stored` puts a pointer
    // in an owning raw layer: any source but the null literal. A failed source (PartFailed) is no evidence of what it writes (rule W,
    // DECISIONS BU-79), its own record reported.
    private bool WritesHolder(BoundType? stored, Koto source)
        => stored is not null && IsOwningLayer(stored) && KotoHelper.UnwrapParentheses(source) is not NullLiteralKoto and var written && !this.PartFailed(written);

    // Whether some payload of a Case construction puts a pointer in an owning raw layer.
    private bool ConstructsHolder(BoundEnumConstruction construction)
    {
        var operations = construction.PayloadOperations;
        for (var i = 0; i < operations.Length; i++)
        {
            if (this.WritesHolder(WrittenType(construction.Case.Payload[i]), operations[i].Source!))
            {
                return true;
            }
        }

        return false;
    }
}
