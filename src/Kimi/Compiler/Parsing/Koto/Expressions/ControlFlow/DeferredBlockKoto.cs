// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>A registration of deferred cleanup, a statement and not an expression (SPEC 14.3, 16.1).</summary>
public sealed class DeferredBlockKoto : Koto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.DeferredBlock;

    /// <summary>Gets the body, including the scope of a single-item body.</summary>
    public CodeBlockKoto Body { get; private set; }

    /// <summary>Initializes a new instance of the <see cref="DeferredBlockKoto"/> class.</summary>
    /// <param name="reader">The owning reader.</param>
    /// <param name="span">The complete span.</param>
    /// <param name="body">The body.</param>
    public DeferredBlockKoto(ref TokenReader reader, SourceSpan span, CodeBlockKoto body)
        : base(ref reader, span)
    {
        this.Body = body;
        this.Adopt(body);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        this.WriteAttributeChainTo(ref builder, KotoWriteOptions.AppendLineFeed);
        builder.Append(TokenKind.Defer.ToText());
        this.Body.WriteBranchTo(ref builder);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.Body = slots.Slot(this.Body);
    }
}
