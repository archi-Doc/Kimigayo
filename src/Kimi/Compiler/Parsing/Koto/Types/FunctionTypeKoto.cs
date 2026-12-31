// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>The Name that an input of a Function Type writes (SPEC F.5 FunctionInput).</summary>
/// <param name="Name">The Name, or null for an input without one.</param>
/// <param name="Span">Where it stands.</param>
internal readonly record struct FunctionInputName(string? Name, SourceSpan Span);

/// <summary>What stands before the <c>-&gt;</c> of a Function Type (SPEC F.5).</summary>
/// <param name="OriginHeader">The Origin header, or null.</param>
/// <param name="Inputs">The parameter type expression.</param>
/// <param name="Names">The inputs' Names by their places, or null where none has one.</param>
/// <param name="IsList">Whether the expression is a bare group, as a Function Parameter List is.</param>
internal readonly record struct FunctionTypeHead(OriginEntries? OriginHeader, Koto Inputs, FunctionInputName[]? Names, bool IsList);

/// <summary>
/// Represents a function type.
/// </summary>
public sealed class FunctionTypeKoto : TypeKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.FunctionType;

    /// <inheritdoc/>
    internal override int TypeComponentCount => 2;

    /// <inheritdoc/>
    internal override Koto TypeComponent(int index) => index == 0 ? this.Parameters : this.ReturnType;

    /// <summary>Gets the Origin header before the inputs, or null, as on most Function Types (SPEC 15.3.4).</summary>
    public OriginEntries? OriginHeader { get; }

    /// <summary>Gets the parameter type expression.</summary>
    public Koto Parameters { get; private set; }

    /// <summary>Gets the Names that the inputs write, by their places, or null where none writes one. A Name is no part of the Type (SPEC 15.3.4).</summary>
    internal FunctionInputName[]? InputNames { get; }

    /// <summary>Gets the return type.</summary>
    public Koto ReturnType { get; private set; }

    /// <summary>Initializes a new instance of the <see cref="FunctionTypeKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete source span.</param>
    /// <param name="head">What stands before the arrow.</param>
    /// <param name="returnType">The return type.</param>
    internal FunctionTypeKoto(ref TokenReader reader, SourceSpan range, in FunctionTypeHead head, Koto returnType)
        : base(ref reader, range)
    {
        (this.OriginHeader, this.Parameters, this.InputNames, this.ReturnType) = (head.OriginHeader, head.Inputs, head.Names, returnType);
        this.OriginHeader?.AttachTo(this);
        this.Parameters.Parent = this;
        returnType.Parent = this;
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        if (this.OriginHeader is { } header)
        {
            header.WriteTo(ref builder);
            builder.AppendSpace();
        }

        if (this.InputNames is { } names)
        {
            builder.Append('(');
            for (var i = 0; i < names.Length; i++)
            {
                builder.Append(i == 0 ? string.Empty : ", ");
                builder.Append(names[i].Name is { } name ? name + ": " : string.Empty);
                (this.Parameters is TupleTypeKoto list ? list.ElementNodes[i] : ((ParenthesizedTypeKoto)this.Parameters).Type).WriteTo(ref builder);
            }

            builder.Append(')');
        }
        else
        {
            this.Parameters.WriteTo(ref builder);
        }

        builder.Append(" -> ");
        this.ReturnType.WriteTo(ref builder);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.OriginHeader?.Walk(ref slots);
        this.Parameters = slots.Slot(this.Parameters);
        this.ReturnType = slots.Slot(this.ReturnType);
    }
}
