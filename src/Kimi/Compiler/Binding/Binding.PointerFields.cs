// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Pointer Fields (SPEC 5.7 Storing a raw pointer; DECISIONS Q117): whether a node puts a raw pointer in a Field or a Case's payload, or lends such
// a Place exclusively, by which safe code would write any pointer; either needs an unsafe context.
// - Responsibility: the judgment at a resolved node (WritesOrLendsPointer, and LendsPointer at a call), which the unsafe-context rule asks
//   (RequiresUnsafe); and at an Unsafe Block (FillsPointer), which the lint of an unused one asks.
// - Inputs: the declared Types of Fields and payloads (BoundType.KeepsPointer; as bound, a projection with a selected binding is that binding), never
//   a Type at an instance: a Field of Type `T` keeps no pointer for the bodies of its declaration. Of a source its syntax alone, never what its
//   Type came to be: a source that failed is no input, and its record stands beside this one (SPEC 23.1.2).
// - Prohibitions: no stored fact, no access verdict, no message text.
public sealed partial class Binding
{
    // The declared Type of a component of a declared Type: a Tuple's, a fixed array's or an Option's payload; null for any other.
    private static BoundType? DeclaredPart(BoundType? declared, int position)
        => declared is { Kind: BoundTypeKind.Tuple } && (uint)position < (uint)declared.Components.Count ? declared.Components[position]
            : declared is { Kind: BoundTypeKind.FixedArray } or { Symbol.LibraryDeclaration: KimiDeclarationId.Option } ? declared.Components[0] : null;

    // The declared Type of a payload element of a Case at a position of the Type `declared`: an Option's is the component of that Type, any other's
    // is what its declaration writes.
    private static BoundType? DeclaredPayload(BoundEnumCase selected, int index, BoundType? declared)
        => selected.Owner.LibraryDeclaration == KimiDeclarationId.Option ? DeclaredPart(declared, index) : WrittenType(selected.Payload[index]);

    // The declared Type at a Pattern position below a Case's payload; null for any other position.
    private static BoundType? DeclaredPattern(Koto position)
    {
        position = Grouped(position);
        return position.Parent is not SyntaxFormKoto { Akind: KotoKind.TuplePattern } parts ? null
            : parts.Parent is not SyntaxFormKoto { Akind: KotoKind.CasePattern } selected ? DeclaredPart(DeclaredPattern(parts), parts.Operands.IndexOf(position))
            : HirTables.Symbol(selected)?.EnumCase is { } declared ? DeclaredPayload(declared, parts.Operands.IndexOf(position), DeclaredPattern(selected)) : null;
    }

    private bool WritesOrLendsPointer(Koto node) => node switch
    {
        ConversionKoto borrow => this.DeclaredPlace(borrow.Left) is { KeepsPointer: true } && this.BorrowsExclusively(borrow),
        SyntaxFormKoto { Akind: KotoKind.BindingPattern } => HirTables.Symbol(node)?.Type is { Semantics: SemanticsKind.Uniq } && DeclaredPattern(node) is { KeepsPointer: true },
        _ => this.WritesPointer(node, null),
    };

    // Whether a write puts the value of `block`, an Unsafe Block, in a raw layer, and so uses the block's permission (SPEC 5.7).
    private bool FillsPointer(UnsafeBlockKoto block)
    {
        for (var node = block.Parent; node is not (null or CodeBlockKoto); node = node.Parent)
        {
            if (this.WritesPointer(node, block))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a write puts a pointer in a raw layer (PutsPointer): an assignment, an instance Field's initialization (a static's needs no unsafe
    // context, SPEC 11.8) or the construction of a Case.
    private bool WritesPointer(Koto node, UnsafeBlockKoto? block) => node switch
    {
        BinaryKoto { Akind: KotoKind.Equals } write => this.PutsPointer(this.DeclaredPlace(write.Left), write.Right, block),
        PropertyKoto { InitializerKoto: { } initializer } => HirTables.Symbol(node) is { } field && !IsStatic(field) && this.PutsPointer(field.Type, initializer, block),
        InvocationKoto when this.TryGetEnumConstruction(node, out var construction) => this.PutsPointer(construction!, null, block),
        _ => false,
    };

    // Whether a call borrows its receiver, a Place that keeps a pointer, exclusively: the one implicit exclusive borrow of a Place (SPEC 10.2).
    private bool LendsPointer(CallPlan call)
        => call.ReceiverOperation is { Source: { } receiver, AdaptedType: { } adapted } && IsExclusive(adapted.Semantics) && this.DeclaredPlace(receiver) is { KeepsPointer: true };

    // The declared Type at a Place that is the storage of a Field, by its name, a member access or `storage`, or a component of one; null for any other
    // Place, a custom accessor's result (DirectAccess) included.
    private BoundType? DeclaredPlace(Koto place)
    {
        place = KotoHelper.UnwrapParentheses(place);
        return HirTables.Symbol(place) switch
        {
            { Kind: BindingSymbolKind.Storage } storage => storage.Type, // Its Property's.
            { Property: { IsStored: true } property } => DirectAccess(place, property) ? property.Type : null,
            _ => place is MemberAccessKoto { Right: NumberLiteralKoto } or IndexKoto && !this.IsSlicing(place)
                ? DeclaredPart(this.DeclaredPlace(((BinaryKoto)place).Left), this.StaticSelector((BinaryKoto)place)) : null,
        };
    }

    private bool PutsPointer(BoundEnumConstruction construction, BoundType? declared, UnsafeBlockKoto? block)
    {
        var operations = construction.PayloadOperations;
        for (var i = 0; i < operations.Length; i++)
        {
            if (this.PutsPointer(DeclaredPayload(construction.Case, i, declared), operations[i].Source!, block))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 5.7: whether a write of `source` to storage of the Type `declared` puts a pointer in a raw layer, each layer that a Tuple, array or Case
    // expression fills by its own element: from a source that is neither a `null` literal nor an Unsafe Block, whose permission the write uses, or,
    // where `block` is one, from that block.
    private bool PutsPointer(BoundType? declared, Koto source, UnsafeBlockKoto? block)
    {
        source = KotoHelper.UnwrapParentheses(source);
        if (declared is not { KeepsPointer: true } || source is NullLiteralKoto)
        {
            return false;
        }

        if (source is UnsafeBlockKoto)
        {
            return ReferenceEquals(source, block);
        }

        if (this.TryGetEnumConstruction(source, out var construction))
        {
            return this.PutsPointer(construction!, declared, block);
        }

        var count = declared.IsPointer ? -1 : LiteralPartCount(source);
        for (var i = 0; i < count; i++)
        {
            if (this.PutsPointer(DeclaredPart(declared, LiteralPartChild(source, i)), LiteralPart(source, i, out _), block))
            {
                return true;
            }
        }

        return count < 0 && block is null;
    }
}
