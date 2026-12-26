// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>What an entry of a written Origin list says (SPEC 15.3.1); a place that takes entries admits a union of kinds.</summary>
[Flags]
public enum OriginEntryKind : byte
{
    /// <summary>An Origin after <c>during</c> or in parentheses: its place decides whether an unbound name declares an Origin.</summary>
    Name = 1,

    /// <summary>An Origin in braces, which only references visible Origins.</summary>
    Reference = 2,

    /// <summary>A declaration <c>origin a</c> in braces, whose value is its Name.</summary>
    Declaration = 4,

    /// <summary>The owning mark <c>own</c> of a raw layer (SPEC 5.7), whose value is that word and no Origin.</summary>
    Own = 8,

    /// <summary>An unused parameter <c>_</c> of an associated Type's specification (SPEC 8.5.4), whose value is that token and no Origin.</summary>
    Unused = 16,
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
/// The Origins written at one place, by any form: after a Semantics word or a Type name (<see cref="TypeSemanticsKoto"/>) or after an
/// associated Type's Name (<see cref="OriginApplicationKoto"/>). It is syntax and no node: its values are children of its owner, which
/// attaches and walks them through it. Entries without a slot name come first. Input: the parser's entries; output: the entries, their
/// spans and spelling. It never says what a name denotes, nor which slot or parameter an entry fills (Binding). The names that a header or
/// a signature declares are its <see cref="OriginNameList"/>. A place without Origins has no list and pays nothing.
/// </summary>
public sealed class OriginEntries
{
    internal OriginEntries(SourceSpan span, params OriginEntry[] items)
    {
        this.Span = span;
        this.Items = items;
    }

    /// <summary>Gets the list as written, its delimiters or its keyword included.</summary>
    public SourceSpan Span { get; }

    /// <summary>Gets the entries, those without a slot name first; empty only in an associated Type's list after a syntax Error.</summary>
    public OriginEntry[] Items { get; }

    /// <summary>Gets a value indicating whether the list is one Origin, or the owning mark, without a slot name.</summary>
    internal bool IsSingle => this.Items is [{ Slot: null, Kind: not OriginEntryKind.Declaration }];

    /// <summary>Gets a value indicating whether an associated Type's list stands in parentheses, not in braces (temporary: OB-N16).</summary>
    internal bool InParentheses => this.Items is not [{ Kind: not OriginEntryKind.Name }, ..];

    /// <summary>Makes the list of Origins written in parentheses (SPEC 8.5.4).</summary>
    /// <param name="span">The parentheses.</param>
    /// <param name="values">The Origins as written.</param>
    /// <returns>The list.</returns>
    internal static OriginEntries Names(SourceSpan span, IReadOnlyList<Koto> values)
    {
        var items = new OriginEntry[values.Count];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = new(OriginEntryKind.Name, values[i].Span, values[i]);
        }

        return new(span, items);
    }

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

    internal void WriteTo(ref IndentedStringBuilder builder, char open, char close)
    {
        builder.Append(open);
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

        builder.Append(close);
    }
}
