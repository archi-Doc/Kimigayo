// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>What an entry of a written Origin list says (SPEC 15.3.1).</summary>
public enum OriginEntryKind : byte
{
    /// <summary>An Origin after <c>during</c> or in parentheses: its place decides whether an unbound name declares an Origin.</summary>
    Name,

    /// <summary>A binding set <c>{s}</c>.</summary>
    Set,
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
        // A malformed set that also names slots is written by its named entries alone.
        var first = this.Items is [{ Slot: null }, { Slot: not null }, ..] ? 1 : 0;
        builder.Append(open);
        for (var i = first; i < this.Items.Length; i++)
        {
            if (i > first)
            {
                builder.AppendCommaAndSpace();
            }

            if (this.Items[i].Slot is { } slot)
            {
                builder.Append(slot);
                builder.Append(" => ");
            }

            this.Items[i].Value.WriteTo(ref builder);
        }

        builder.Append(close);
    }
}
