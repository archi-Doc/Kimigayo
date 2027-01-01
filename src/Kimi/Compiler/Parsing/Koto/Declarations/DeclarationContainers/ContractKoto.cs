// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents a contract declaration.
/// </summary>
public sealed class ContractKoto : DeclarationContainerKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Contract;

    /// <inheritdoc/>
    public override TokenKind TokenKind => TokenKind.Contract;

    /// <inheritdoc/>
    public override bool IsInstantiable => false;

    /// <summary>Gets a value indicating whether Type parameters are declared: a Contract declares them (SPEC §8.4) but no Origin parameters.</summary>
    public override bool TakesGenericParameters => true;

    /// <inheritdoc/>
    public override bool TakesConstraints => true;

    /// <summary>Initializes a new instance of the <see cref="ContractKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The declaration source span.</param>
    public ContractKoto(ref TokenReader reader, SourceSpan range)
        : base(ref reader, range)
    {
    }

    internal ContractKoto(CodeContext codeContext, TokenContext state, SourceSpan range)
        : base(codeContext, state, range)
    {
    }

    /// <inheritdoc/>
    public override void Parse(ref TokenReader reader, IReadOnlyList<TypeKoto>? slots = null)
        => this.ParseMembers(ref reader, parseDeclarationContainers: false, slots);
}
