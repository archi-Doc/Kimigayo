// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Declares a named slot or a complete-Type pair.</summary>
public sealed class GenericParameterKoto : TypeKoto
{
    internal GenericParameterKoto(ref TokenReader reader, SourceSpan span, string name, string? semantics)
        : base(ref reader, span)
    {
        this.Identifier = name;
        this.SemanticsParameter = semantics;
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.GenericParameter;

    /// <inheritdoc/>
    public override string Identifier { get; }

    /// <inheritdoc/>
    public override string? SemanticsParameter { get; }

    /// <inheritdoc/>
    public override SemanticsKind SemanticsKind => this.SemanticsParameter is null ? SemanticsKind.Owner : SemanticsKind.Parameter;

    /// <summary>Gets the slot as a message names it: what it declares, without its requirement.</summary>
    internal string DisplayName => this.SemanticsParameter is null ? this.Identifier : $"{this.SemanticsParameter}/{this.Identifier}";

    /// <summary>Gets the Constraint Clauses of the slot's declaration, those written on its slots first (SPEC 8.2.1).</summary>
    internal IReadOnlyList<Koto> DeclarationConstraints => this.Parent switch
    {
        FunctionKoto function => function.TypeConstraints,
        DeclarationContainerKoto container => container.ConstraintNodes,
        _ => [],
    };

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        builder.Append(this.DisplayName);
        var clauses = this.DeclarationConstraints;
        var word = TokenKind.Is;
        for (var i = 0; i < clauses.Count; i++)
        {
            if (this.Holds(clauses[i]))
            {
                builder.AppendSpace();
                builder.Append(word.ToText());
                builder.AppendSpace();
                ((IsKoto)clauses[i]).Right.WriteTo(ref builder);
                word = TokenKind.And;
            }
        }
    }

    /// <summary>Gets whether a clause of the declaration is written on this slot.</summary>
    /// <param name="clause">The clause.</param>
    /// <returns><see langword="true"/> for one of this slot's.</returns>
    internal bool Holds(Koto clause)
        => clause is IsKoto { IsSlotConstraint: true, Left: IdentifierNameKoto subject } && subject.IdentifierName == this.Identifier;
}
