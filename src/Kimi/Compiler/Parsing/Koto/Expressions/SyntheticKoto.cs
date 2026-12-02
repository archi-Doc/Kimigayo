// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

/// <summary>A compiler-synthesized node that is already resolved: the pinned callee of a range construction (SPEC 4.6.2), a view's
/// position call (4.7.1) or an object creation (13.6.2), whose explicit Type arguments are its pin's (CallTarget). It has no source
/// spelling of its own.</summary>
internal sealed class SyntheticKoto(Koto root) : ExpressionKoto(root.CodeContext, root.Span)
{
    public override KotoKind Akind => KotoKind.Invalid;

    public override void WriteTo(ref IndentedStringBuilder builder) => builder.Append("<synthetic>");

    /// <summary>Resolves the node to its pinned declaration.</summary>
    /// <param name="symbol">The pinned declaration.</param>
    internal void Resolve(BindingSymbol? symbol)
    {
        this.BoundSymbol = symbol;
        this.BindingFailure = BindingFailure.None;
        this.BindingState = BindingState.Resolved;
    }
}
