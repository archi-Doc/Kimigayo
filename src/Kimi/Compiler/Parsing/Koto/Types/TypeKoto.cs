// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Provides the base representation of a type-syntax node.</summary>
public abstract class TypeKoto : Koto
{
    /// <summary>Gets the ownership semantics applied to this type.</summary>
    public virtual SemanticsKind SemanticsKind => SemanticsKind.Owner;

    /// <summary>Gets the custom semantics parameter, if present.</summary>
    public virtual string? SemanticsParameter => default;

    /// <summary>Gets the type identifier when this node has a simple name.</summary>
    public virtual string Identifier => string.Empty;

    /// <summary>Gets the origin associated with this type, if present.</summary>
    public virtual string? OriginName => default;

    /// <summary>Initializes a new instance of the <see cref="TypeKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The type source span.</param>
    protected TypeKoto(ref TokenReader reader, SourceSpan range)
        : base(ref reader, range)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TypeKoto"/> class.</summary>
    /// <param name="codeContext">The owning code context.</param>
    /// <param name="range">The type source span.</param>
    protected TypeKoto(CodeContext codeContext, SourceSpan range)
        : base(codeContext, range)
    {
    }

    /// <summary>Gets the node whose Type a transparent wrapper returns (SPEC 3.3.2: grouping and redundant <c>owner</c> prefixes
    /// normalize away): a parenthesized Type's, or a Semantics layer's that adds no Semantics (a transparent wrapper, or <c>owner/</c>
    /// without a Semantics parameter). It reads only the written syntax, and every reader of a written Type's normalized layer
    /// follows it.</summary>
    /// <param name="node">A Type node.</param>
    /// <returns>The inner node, or <see langword="null"/> for any other node.</returns>
    internal static Koto? TransparentInner(Koto node) => node switch
    {
        ParenthesizedTypeKoto p => p.Type,
        TypeSemanticsKoto s when s.Type is not null && (s.IsTransparentWrapper || (s.SemanticsParameter is null && s.SemanticsKind == SemanticsKind.Owner)) => s.Type,
        _ => null,
    };
}
