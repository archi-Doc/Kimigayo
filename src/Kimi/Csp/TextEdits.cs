// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // An edit and what is done with it are one unit.

namespace Kimi.Csp;

/// <summary>A place of a document's text, without its byte order mark, and the text that takes it.</summary>
internal readonly record struct TextEdit(int Start, int Length, string Text)
{
    public int End => this.Start + this.Length;
}

/// <summary>Texts and their edits. Where a line ends is <see cref="SourceDocument"/>'s to say (SPEC 2.1): at LF, CRLF or CR.</summary>
internal static class TextEdits
{
    /// <summary>Gets a text's lines, without their ends.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The lines; behind a line end at the end of the text stands an empty one.</returns>
    public static string[] Lines(string text)
    {
        var document = new SourceDocument(string.Empty, text);
        return [.. Enumerable.Range(0, document.LineCount).Select(x => document.GetLineSpan(x).ToString())];
    }

    /// <summary>Finds the places of a quotation, which may overlap: character by character, but for the line ends, which are all one.</summary>
    /// <param name="document">The text.</param>
    /// <param name="quotation">The quotation, not empty.</param>
    /// <returns>The places in the text; none begins or ends inside a CRLF.</returns>
    public static List<SourceSpan> Find(SourceDocument document, string quotation)
    {
        // With one kind of line end, a place has the line and the character that it has in the text itself.
        var searched = new SourceDocument(string.Empty, string.Join('\n', Lines(document.SourceText)));
        quotation = string.Join('\n', Lines(quotation));
        var places = new List<SourceSpan>();
        for (var i = -1; (i = searched.SourceText.IndexOf(quotation, i + 1, StringComparison.Ordinal)) >= 0;)
        {
            places.Add(document.GetTextSpan(searched.GetSourceRange(new(i, quotation.Length))));
        }

        return places;
    }

    /// <summary>Gives every line of a text the end that a document's first line has, or LF where it has none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="document">The document.</param>
    /// <returns>The text with these line ends.</returns>
    public static string Fit(string text, SourceDocument document)
        => string.Join(document.LineCount > 1 ? document.SourceText[document.GetLineSpan(0).Length..document.LineStarts[1]] : "\n", Lines(text));

    /// <summary>Applies edits.</summary>
    /// <param name="text">The text, or a part of it.</param>
    /// <param name="edits">The edits in the order of their places, of which none overlap.</param>
    /// <param name="offset">Where the part begins.</param>
    /// <returns>The edited text.</returns>
    public static string Apply(string text, ReadOnlySpan<TextEdit> edits, int offset = 0)
    {
        var edited = new StringBuilder(text.Length);
        var done = 0;
        foreach (var edit in edits)
        {
            edited.Append(text, done, edit.Start - offset - done).Append(edit.Text);
            done = edit.End - offset;
        }

        return edited.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>Leaves out the lines at both ends of two texts that are equal; of its end counts whether a line has one, and not of which kind it is.</summary>
    /// <param name="before">The one text.</param>
    /// <param name="after">The other text.</param>
    /// <returns>How many lines are left out at the beginning, and what remains of each text.</returns>
    public static (int Equal, string Before, string After) Differing(string before, string after)
    {
        SourceDocument one = new(string.Empty, before), other = new(string.Empty, after);
        var (count, otherCount) = (Count(one), Count(other));
        var (most, first, last) = (Math.Min(count, otherCount), 0, 0);
        while (first < most && Same(first, first))
        {
            first++;
        }

        while (last < most - first && Same(count - 1 - last, otherCount - 1 - last))
        {
            last++;
        }

        return (first, before[Start(one, first)..Start(one, count - last)], after[Start(other, first)..Start(other, otherCount - last)]);

        bool Same(int x, int y) => one.GetLineSpan(x).SequenceEqual(other.GetLineSpan(y)) && (x + 1 < one.LineCount) == (y + 1 < other.LineCount);

        static int Count(SourceDocument text) => text.LineCount - (text.LineStarts[^1] == text.SourceText.Length ? 1 : 0);

        static int Start(SourceDocument text, int line) => line < text.LineCount ? text.LineStarts[line] : text.SourceText.Length;
    }

    /// <summary>Gets the first lines of a text, as many as fit, each whole; of a first line that is too long by itself, the part around a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="lines">The most lines.</param>
    /// <param name="length">The most UTF-16 units.</param>
    /// <param name="place">The place in the first line.</param>
    /// <returns>The lines with their ends, and how many lines are left out or cut.</returns>
    public static (string Text, int LeftOut) FirstLines(string text, int lines, int length, int place)
    {
        var starts = new SourceDocument(string.Empty, text).LineStarts;
        int[] ends = [.. starts[1..], .. starts[^1] == text.Length ? Array.Empty<int>() : [text.Length]];
        var shown = Math.Min(lines, ends.Count(x => x <= length));
        if (shown > 0 || ends.Length == 0)
        {
            return (shown == 0 ? text : text[..ends[shown - 1]], ends.Length - shown);
        }

        var from = DiagnosticText.TailStart(text, Math.Max(0, Math.Min(place - DiagnosticLimits.ExcerptLead, ends[0] - length)));
        var to = DiagnosticText.HeadLength(text, Math.Min(ends[0], from + length));
        return ((from == 0 ? string.Empty : DiagnosticText.Elision) + text[from..to] + (to == ends[0] ? string.Empty : DiagnosticText.Elision), ends.Length);
    }
}
