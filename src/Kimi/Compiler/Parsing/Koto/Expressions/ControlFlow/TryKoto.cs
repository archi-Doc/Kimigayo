// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Source try syntax: its operand only; Binding's try plan holds the rest (SPEC 17.3; DECISIONS R7-M&lt;p11e&gt;).</summary>
public sealed class TryKoto : ExpressionKoto
{
    internal TryKoto(ref TokenReader reader, SourceSpan span, Koto operand)
        : base(ref reader, span)
    {
        this.Expression = operand;
        operand.Parent = this;
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Try;

    /// <summary>Gets the operand whose failure the try propagates.</summary>
    public Koto Expression { get; private set; }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        builder.Append(TokenKind.Try.ToText());
        builder.Append(' ');
        this.Expression.WriteTo(ref builder);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots) => this.Expression = slots.Slot(this.Expression);
}
