// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>An associated Type's Name with its Origin parameters, or a projection with the Origins applied to it (SPEC 8.5.4).</summary>
public sealed class OriginApplicationKoto : ExpressionKoto
{
    internal OriginApplicationKoto(ref TokenReader reader, SourceSpan span, Koto type, OriginEntries origins)
        : base(ref reader, span)
    {
        this.Type = type;
        this.OriginEntries = origins;
        this.Adopt(type);
        origins.AttachTo(this);
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.OriginApplication;

    /// <inheritdoc/>
    internal override int TypeComponentCount => 1;

    /// <inheritdoc/>
    internal override Koto TypeComponent(int index) => this.Type;

    /// <summary>Gets the associated-Type name or projection.</summary>
    public Koto Type { get; private set; }

    /// <summary>Gets the parameters or the applied Origins.</summary>
    public OriginEntries OriginEntries { get; }

    /// <summary>Gets a copy of the entries' values.</summary>
    public IReadOnlyList<Koto> ArgumentNodes => Array.ConvertAll(this.OriginEntries.Items, static x => x.Value);

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        this.Type.WriteTo(ref builder);
        var parentheses = this.OriginEntries.InParentheses;
        this.OriginEntries.WriteTo(ref builder, parentheses ? '(' : '{', parentheses ? ')' : '}');
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.Type = slots.Slot(this.Type);
        this.OriginEntries.Walk(ref slots);
    }
}
