// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

// A non-owning call view keeps operand parents and temporary/control-transfer boundaries intact.
internal sealed class RequirementCalleeKoto(Koto root) : ExpressionKoto(root.CodeContext, root.Span)
{
    public override KotoKind Akind => KotoKind.Invalid;

    internal BindingSymbol Contract { get; set; } = null!;

    internal BoundType Self { get; set; } = null!;

    internal CallPlan? RequirementStorage { get; set; }

    /// <summary>Gets a requirement call's non-owning receiver view: a `for` entry's input (SPEC 14.6.2); none for an operator's.</summary>
    internal Koto? Receiver { get; init; }

    public override void WriteTo(ref IndentedStringBuilder builder) => builder.Append("<requirement>");
}
