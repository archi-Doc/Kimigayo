// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly BindingSymbol?[] builtinArithmetic = new BindingSymbol[6];

    // The slot of a Contract TyCtxt.HasBuiltinArithmetic admits in builtinArithmetic: the right-hand Contracts, then Negatable.
    private static int ArithmeticSlot(KimiDeclarationId id) => id == KimiDeclarationId.Negatable ? 5 : id - KimiDeclarationId.Addable;

    // The reference of a library Contract at its one argument: an arithmetic Contract's counterpart (Negatable takes none), an index's key.
    private BindingSymbol LibraryReference(KimiDeclarationId id, BoundType argument)
    {
        var declaration = this.Library.GetSymbol(id)!;
        return id == KimiDeclarationId.Negatable ? declaration
            : this.BoundContractReference(this.types.Intern(BoundTypeKind.Constructed, declaration, SemanticsKind.Owner, [argument]));
    }
}
