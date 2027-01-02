// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>What an entry of a written Origin list says (SPEC 15.3.1); a place that takes entries admits a union of kinds.</summary>
[Flags]
public enum OriginEntryKind : byte
{
    /// <summary>An Origin expression, which only references visible Origins.</summary>
    Reference = 1,

    /// <summary>A declaration <c>origin a</c>, whose value is its Name.</summary>
    Declaration = 2,

    /// <summary>An unused parameter <c>_</c> of an associated Type's specification (SPEC 8.5.4), whose value is that token and no Origin.</summary>
    Unused = 4,
}

/// <summary>One entry of a written Origin list.</summary>
/// <param name="kind">What the entry says.</param>
/// <param name="span">The entry as written, which its slot name begins.</param>
/// <param name="value">The Origin expression, or the name it stands as.</param>
/// <param name="slot">The slot name of a named entry.</param>
public struct OriginEntry(OriginEntryKind kind, SourceSpan span, Koto value, string? slot = null)
{
    /// <summary>Gets what the entry says.</summary>
    public OriginEntryKind Kind { get; } = kind;

    /// <summary>Gets the entry as written; a named entry begins with its slot name.</summary>
    public SourceSpan Span { get; } = span;

    /// <summary>Gets the Origin expression, or the name it stands as; a child of the list's owner.</summary>
    public Koto Value { get; internal set; } = value;

    /// <summary>Gets the slot the entry names, or null.</summary>
    public string? Slot { get; } = slot;
}

/// <summary>
/// The Origins written in braces at one place: after a Semantics word or a Type name (<see cref="TypeSemanticsKoto"/>), after an
/// associated Type's Name (<see cref="OriginApplicationKoto"/>) or before the inputs of a callable signature, as its header
/// (<see cref="FunctionKoto"/>, <see cref="PropertyAccessorKoto"/>, <see cref="FunctionTypeKoto"/>). It is syntax and no node: its values are children of its owner, which
/// attaches and walks them through it. Entries without a slot name come first. Input: the parser's entries; output: the entries, their
/// spans and spelling. It never says what a name denotes, nor which slot or parameter an entry fills (Binding). The names that the
/// header of a container or of a named callable declares are its <see cref="OriginNameList"/>. A place without Origins has no list and pays nothing.
/// </summary>
public sealed class OriginEntries
{
    internal OriginEntries(SourceSpan span, params OriginEntry[] items)
    {
        this.Span = span;
        this.Items = items;
    }

    /// <summary>Gets the list as written, its braces included.</summary>
    public SourceSpan Span { get; }

    /// <summary>Gets the entries, at least one, those without a slot name first.</summary>
    public OriginEntry[] Items { get; }

    internal void AttachTo(Koto owner)
    {
        foreach (var entry in this.Items)
        {
            entry.Value.Parent = owner;
        }
    }

    internal void Walk(ref ChildSlots slots)
    {
        for (var i = 0; i < this.Items.Length; i++)
        {
            this.Items[i].Value = slots.Slot(this.Items[i].Value);
        }
    }

    /// <summary>Writes the header of a callable's signature between what stands before it and the inputs.</summary>
    /// <param name="builder">The destination builder.</param>
    internal void WriteHeaderTo(ref IndentedStringBuilder builder)
    {
        builder.AppendSpace();
        this.WriteTo(ref builder);
        builder.AppendSpace();
    }

    internal void WriteTo(ref IndentedStringBuilder builder)
    {
        builder.Append('{');
        for (var i = 0; i < this.Items.Length; i++)
        {
            if (i > 0)
            {
                builder.AppendCommaAndSpace();
            }

            if (this.Items[i].Slot is { } slot)
            {
                builder.Append(slot);
                builder.Append(": ");
            }

            if (this.Items[i].Kind == OriginEntryKind.Declaration)
            {
                builder.Append("origin ");
            }

            this.Items[i].Value.WriteTo(ref builder);
        }

        builder.Append('}');
    }
}
