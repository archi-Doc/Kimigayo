// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

/// <summary>A compiler-synthesized node that is already resolved: the pinned callee of a range construction (SPEC 4.6.2), a view's
/// position call (4.7.1) or an object creation (13.6.2), or one of its explicit Type arguments. It has no source spelling of its
/// own.</summary>
internal sealed class SyntheticKoto(Koto root) : ExpressionKoto(root.CodeContext, root.Span)
{
    public override KotoKind Akind => KotoKind.Invalid;

    public override void WriteTo(ref IndentedStringBuilder builder) => builder.Append("<synthetic>");

    /// <summary>Resolves the node to a declaration or a Type.</summary>
    /// <param name="symbol">The pinned declaration, or null for a Type argument.</param>
    /// <param name="type">The Type of a Type argument, or null for a callee.</param>
    internal void Resolve(BindingSymbol? symbol, BoundType? type)
    {
        this.BoundSymbol = symbol;
        this.BoundType = type;
        this.BindingFailure = BindingFailure.None;
        this.BindingState = BindingState.Resolved;
    }
}
