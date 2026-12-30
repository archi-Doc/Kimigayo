// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents a local binding declaration.
/// </summary>
public sealed class FieldKoto : VariableKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Field;

    /// <summary>Initializes a new instance of the <see cref="FieldKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="context">The declaration context.</param>
    /// <param name="token">The declaration keyword token.</param>
    /// <param name="nameKoto">The declared name.</param>
    /// <param name="typeKoto">The declared type, if specified.</param>
    /// <param name="initializerKoto">The initializer expression, if present.</param>
    public FieldKoto(ref TokenReader reader, TokenContext context, Token token, IdentifierNameKoto nameKoto, Koto? typeKoto, Koto? initializerKoto)
        : base(ref reader, context, token, nameKoto, typeKoto, initializerKoto)
    {
    }
}
