// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>An expression that runs its Body once and gives the Body's value (SPEC 14.3).</summary>
public abstract class BlockExpressionKoto : ExpressionKoto
{
    /// <summary>Gets the single-item or indented body.</summary>
    public CodeBlockKoto Body { get; private set; }

    /// <summary>Gets the word that introduces the expression.</summary>
    protected abstract TokenKind Keyword { get; }

    /// <summary>Initializes a new instance of the <see cref="BlockExpressionKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="span">The complete expression span.</param>
    /// <param name="body">The executable body.</param>
    protected BlockExpressionKoto(ref TokenReader reader, SourceSpan span, CodeBlockKoto body)
        : base(ref reader, span)
    {
        this.Body = body;
        this.Adopt(body);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        builder.Append(this.Keyword.ToText());
        this.Body.WriteBranchTo(ref builder);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.Body = slots.Slot(this.Body);
    }
}

/// <summary>A <c>do</c>, which an <c>exit</c> may target.</summary>
public sealed class DoKoto : BlockExpressionKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Do;

    /// <inheritdoc/>
    protected override TokenKind Keyword => TokenKind.Do;

    /// <summary>Initializes a new instance of the <see cref="DoKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="span">The complete expression span.</param>
    /// <param name="body">The executable body.</param>
    public DoKoto(ref TokenReader reader, SourceSpan span, CodeBlockKoto body)
        : base(ref reader, span, body)
    {
    }
}

/// <summary>An Unsafe Block: its Body has lexical permission for unsafe operations (<see cref="KotoHelper.IsUnsafeContext"/>). No transfer
/// targets it and no label names it (SPEC 14.3).</summary>
public sealed class UnsafeBlockKoto : BlockExpressionKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.UnsafeBlock;

    /// <inheritdoc/>
    protected override TokenKind Keyword => TokenKind.Unsafe;

    /// <summary>Initializes a new instance of the <see cref="UnsafeBlockKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="span">The complete expression span.</param>
    /// <param name="body">The executable body.</param>
    public UnsafeBlockKoto(ref TokenReader reader, SourceSpan span, CodeBlockKoto body)
        : base(ref reader, span, body)
    {
    }
}
