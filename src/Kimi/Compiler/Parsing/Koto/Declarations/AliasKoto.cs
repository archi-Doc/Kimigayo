// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents an alias declaration.
/// </summary>
public sealed class AliasKoto : DeclarationKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Alias;

    /// <summary>Gets the Name of <c>alias Name = Target</c>, or null for an opening alias.</summary>
    public string? Name { get; }

    /// <summary>Gets the written Name's location.</summary>
    public SourceSpan NameSpan { get; init; }

    /// <summary>Gets the access word of a named alias (SPEC 9.4.1).</summary>
    public ModifierKind Modifier { get; init; }

    /// <summary>Gets the target, a ContainerReference read as a Type (SPEC F.6.1, F.5).</summary>
    public Koto TargetSyntax { get; private set; }

    /// <summary>Initializes a new instance of the <see cref="AliasKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="targetSyntax">The target.</param>
    /// <param name="name">The Name, or null for an opening alias.</param>
    /// <param name="span">The declaration location.</param>
    public AliasKoto(ref TokenReader reader, Koto targetSyntax, string? name, SourceSpan span)
        : base(ref reader, span)
    {
        this.Name = name;
        this.TargetSyntax = targetSyntax;
        targetSyntax.Parent = this;
    }

    /// <inheritdoc/>
    public override bool IsToplevel => true;

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        this.WriteAttributeChainTo(ref builder, KotoWriteOptions.AppendLineFeed);
        this.Modifier.WriteTo(ref builder, KotoWriteOptions.AppendSpace);
        builder.Append(TokenKind.Alias.ToText());
        builder.AppendSpace();
        if (this.Name is { } name)
        {
            builder.Append(name);
            builder.Append(" = ");
        }

        this.TargetSyntax.WriteTo(ref builder);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.TargetSyntax = slots.Slot(this.TargetSyntax);
    }
}
