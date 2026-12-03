// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Applies existing Origin atoms to an associated Type, or records its declaration parameters.</summary>
public sealed class OriginApplicationKoto : ApplicationKoto
{
    internal OriginApplicationKoto(ref TokenReader reader, SourceSpan span, Koto type, IReadOnlyList<Koto> arguments)
        : base(ref reader, span, type, arguments)
    {
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.OriginApplication;

    /// <inheritdoc/>
    internal override int TypeComponentCount => 1;

    /// <inheritdoc/>
    internal override Koto TypeComponent(int index) => this.Type;

    /// <summary>Gets the associated-Type name or projection.</summary>
    public Koto Type => this.Target!; // Its one constructor takes the written Type; only a pinned call has no target (InvocationKoto).

    /// <inheritdoc/>
    public override void ReplaceArgument(int index, Koto replacement)
    {
        if (ReferenceEquals(this.ArgumentNodes[index], replacement))
        {
            return;
        }

        base.ReplaceArgument(index, replacement);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        this.Type.WriteTo(ref builder);
        this.WriteArgumentsTo(ref builder, '(', ')');
    }
}
