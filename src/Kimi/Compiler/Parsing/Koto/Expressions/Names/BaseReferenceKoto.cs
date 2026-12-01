// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;

namespace Kimi.Compiler.Parsing;

/// <summary>The lexical self reference used only as a direct base-call receiver.</summary>
public sealed class BaseReferenceKoto : IdentifierNameKoto
{
    internal BaseReferenceKoto(ref TokenReader reader, Token token)
        : base(ref reader, token, "self")
    {
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.BaseReference;

    [Transitional("R7", Reason = "Base-path forwarding; R7 removes syntax-owned semantic access (DECISIONS R5-M9, R5-M190).")]
    internal BoundMemberPath? BasePath
    {
        get => HirTables.BasePath(this);
        set => HirTables.WriteBasePath(this, value);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder) => builder.Append(TokenKind.Base.ToText());
}
