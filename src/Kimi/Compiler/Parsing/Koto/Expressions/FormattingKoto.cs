// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

// Compiler-only expressions retain the source root as their parent. They introduce
// neither a scope nor a temporary boundary, and never adopt an embedded expression.
[Transitional("R9", Reason = "A formatting plan's capacity, buffer, writer, $tryWrite writer and dummy stay argument nodes of their pipeline-bound synthesized calls (O-630 (A), DECISIONS R7-M214) until R9's ArgumentPart units take a prepared input at its published position (CallPlan.Evaluated).")]
internal sealed class FormattingKoto(Koto root, FormattingOperation operation)
    : ExpressionKoto(root.CodeContext, root.Span)
{
    public override KotoKind Akind => KotoKind.Invalid;

    public override void WriteTo(ref IndentedStringBuilder builder) => builder.Append("<formatting>");

    internal FormattingOperation Operation { get; } = operation;

    internal void Resolve(BoundType type)
    {
        this.BoundType = type;
        this.BindingState = BindingState.Resolved;
    }
}

internal enum FormattingOperation : byte
{
    Storage,
    Capacity,
}
