// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents a tuple type.
/// </summary>
public sealed class TupleTypeKoto : TypeKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.TupleType;

    /// <inheritdoc/>
    internal override int TypeComponentCount => this.ElementNodes.Count;

    /// <inheritdoc/>
    internal override Koto TypeComponent(int index) => this.ElementNodes[index];

    /// <summary>Gets the tuple element types.</summary>
    public List<Koto> Elements => this.elements is List<Koto> list ? list : (List<Koto>)(this.elements = new List<Koto>(this.elements));

    /// <summary>Gets the task slot <c>task;</c> that makes the list a Function Parameter List (SPEC 3.2, 24.2.1), or null.</summary>
    public SyntaxFormKoto? TaskSlot { get; internal init => this.Adopt(field = value); }

    private IReadOnlyList<Koto> elements;

    /// <summary>Gets element types without materializing a mutable list.</summary>
    public IReadOnlyList<Koto> ElementNodes => this.elements;

    /// <inheritdoc/>
    internal override void CompleteLazyFields() => _ = this.Elements;

    /// <summary>Initializes a new instance of the <see cref="TupleTypeKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete source span.</param>
    /// <param name="elements">The tuple element types.</param>
    public TupleTypeKoto(ref TokenReader reader, SourceSpan range, IReadOnlyList<Koto> elements)
        : base(ref reader, range)
    {
        this.elements = elements;
        this.Adopt(elements);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        builder.Append('(');
        Parser.UnparseTaskSlot(this.TaskSlot, this.elements.Count > 0, ref builder);
        for (var i = 0; i < this.elements.Count; i++)
        {
            if (i > 0)
            {
                builder.AppendCommaAndSpace();
            }

            this.elements[i].WriteTo(ref builder);
        }

        if (this.elements.Count == 1 && this.TaskSlot is null)
        {
            builder.Append(',');
        }

        builder.Append(')');
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        slots.Fixed(this.TaskSlot); // Nothing but itself stands there.
        slots.List(this.elements);
    }
}
