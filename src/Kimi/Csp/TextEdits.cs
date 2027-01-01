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

/// <summary>Neighboring lines in which two texts differ.</summary>
/// <param name="Line">The first line in the one text, counted from 0.</param>
/// <param name="Count">How many lines of it.</param>
/// <param name="Later">The first line in the other text.</param>
/// <param name="LaterCount">How many lines of that one.</param>
internal readonly record struct LineBlock(int Line, int Count, int Later, int LaterCount);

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

    /// <summary>Finds where the lines of two texts differ. Of a line's end counts whether it has one, and not of which kind it is; behind a line end at the end of a
    /// text stands no line.</summary>
    /// <param name="before">The one text.</param>
    /// <param name="after">The other text.</param>
    /// <returns>The blocks in order, with equal lines between them. No line stands on both sides of one.</returns>
    public static List<LineBlock> Blocks(SourceDocument before, SourceDocument after)
    {
        var (lines, later, blocks) = (Told(before), Told(after), new List<LineBlock>());
        Compare(0, lines.Length, 0, later.Length);
        return blocks;

        void Compare(int from, int to, int laterFrom, int laterTo)
        {
            for (; from < to && laterFrom < laterTo && lines[from] == later[laterFrom]; from++, laterFrom++)
            {
            }

            for (; from < to && laterFrom < laterTo && lines[to - 1] == later[laterTo - 1]; to--, laterTo--)
            {
            }

            var equal = Equal(from, to, laterFrom, laterTo);
            foreach (var (line, other) in equal)
            {
                Compare(from, line, laterFrom, other);
                (from, laterFrom) = (line + 1, other + 1);
            }

            if (equal.Length != 0)
            {
                Compare(from, to, laterFrom, laterTo);
            }
            else if (from < to || laterFrom < laterTo)
            {
                blocks.Add(new(from, to - from, laterFrom, laterTo - laterFrom));
            }
        }

        // Of the lines that both parts have, those that are rarest there, since a blank line says little of what stands around it: the k-th with the k-th, and of
        // these pairs the most that stand in one order.
        (int Line, int Later)[] Equal(int from, int to, int laterFrom, int laterTo)
        {
            var others = Enumerable.Range(laterFrom, laterTo - laterFrom).ToLookup(x => later[x]);
            var rarest = Enumerable.Range(from, to - from).GroupBy(x => lines[x]).Where(x => others.Contains(x.Key)).GroupBy(x => Math.Max(x.Count(), others[x.Key].Count())).MinBy(static x => x.Key);
            (int Line, int Later)[] pairs = rarest is null ? [] : [.. rarest.SelectMany(x => x.Zip(others[x.Key])).OrderBy(static x => x.First)];

            // For each length the chain whose last later line is the first: the pair at its end, and this line.
            var (ends, last, previous) = (new List<int>(), new List<int>(), new int[pairs.Length]);
            for (var i = 0; i < pairs.Length; i++)
            {
                var length = ~last.BinarySearch(pairs[i].Later);
                previous[i] = length == 0 ? -1 : ends[length - 1];
                if (length == ends.Count)
                {
                    ends.Add(i);
                    last.Add(pairs[i].Later);
                }

                (ends[length], last[length]) = (i, pairs[i].Later);
            }

            var chain = new (int Line, int Later)[ends.Count];
            for (var (i, pair) = (chain.Length - 1, ends.LastOrDefault()); i >= 0; i--, pair = previous[pair])
            {
                chain[i] = pairs[pair];
            }

            return chain;
        }

        static string[] Told(SourceDocument text) => [.. Enumerable.Range(0, Count(text)).Select(x => string.Concat(text.GetLineSpan(x), x + 1 < text.LineCount ? "\n" : string.Empty))];
    }

    /// <summary>Finds edits that make one text from another: for each block of lines that differ (<see cref="Blocks"/>), and of one with as many lines on both
    /// sides for each line, the one that is left without the common beginning and end, and one for each other line whose end is of another kind.</summary>
    /// <param name="before">The text that is edited.</param>
    /// <param name="after">The text that the edits make.</param>
    /// <returns>The edits in the order of their places; none divides a CRLF or a character, in either text.</returns>
    public static TextEdit[] Between(SourceDocument before, SourceDocument after)
    {
        var edits = new List<TextEdit>();
        var (line, later) = (0, 0);
        foreach (var block in Blocks(before, after).Append(new(Count(before), 0, Count(after), 0)))
        {
            for (; line < block.Line; line++, later++)
            {
                var length = before.GetLineSpan(line).Length;
                Add(before.LineStarts[line] + length, Lines(before, line, 1)[length..], Lines(after, later, 1)[length..]);
            }

            (line, later) = (block.Line + block.Count, block.Later + block.LaterCount);

            // As many lines as before are changed line by line, so that no edit holds what stays between the changes of two.
            var pieces = block.Count == block.LaterCount ? block.Count : 1;
            for (var i = 0; i < pieces; i++)
            {
                Add(Start(before, block.Line + i), Lines(before, block.Line + i, block.Count / pieces), Lines(after, block.Later + i, block.LaterCount / pieces));
            }
        }

        return [.. edits];

        void Add(int start, string taken, string given)
        {
            var first = taken.AsSpan().CommonPrefixLength(given);
            first -= Divides(taken, first) || Divides(given, first) ? 1 : 0;
            var (last, most) = (0, Math.Min(taken.Length, given.Length) - first);
            while (last < most && taken[^(last + 1)] == given[^(last + 1)])
            {
                last++;
            }

            last -= Divides(taken, taken.Length - last) || Divides(given, given.Length - last) ? 1 : 0;
            if (taken != given)
            {
                edits.Add(new(start + first, taken.Length - first - last, given[first..^last]));
            }
        }

        static bool Divides(string text, int offset)
            => DiagnosticText.HeadLength(text, offset) != offset || (offset > 0 && offset < text.Length && text[offset - 1] == '\r' && text[offset] == '\n');
    }

    /// <summary>Carries a place over edits: one before it moves it, and one inside it moves its end.</summary>
    /// <param name="place">The place in the text that is edited.</param>
    /// <param name="edits">The edits in the order of their places, of which none overlap.</param>
    /// <returns>The place in the edited text; null where an edit crosses its border, or puts a text in at an empty place, which may be before or behind it.</returns>
    public static SourceSpan? Carry(SourceSpan place, ReadOnlySpan<TextEdit> edits)
    {
        var (start, end) = (place.Start, place.End);
        foreach (var edit in edits)
        {
            var (before, behind, grown) = (edit.End <= place.Start, edit.Start >= place.End, edit.Text.Length - edit.Length);
            if ((before && behind) || (!before && !behind && (edit.Start < place.Start || edit.End > place.End)))
            {
                return null;
            }

            start += before ? grown : 0;
            end += behind ? 0 : grown;
        }

        return SourceSpan.FromBounds(start, end);
    }

    /// <summary>Gets lines of a text with their ends.</summary>
    /// <param name="text">The text.</param>
    /// <param name="first">The first line, counted from 0.</param>
    /// <param name="count">How many lines.</param>
    /// <returns>The lines.</returns>
    public static string Lines(SourceDocument text, int first, int count) => text.SourceText[Start(text, first)..Start(text, first + count)];

    /// <summary>Gets where a line begins, or the end of the text behind the last one.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The offset.</returns>
    public static int Start(SourceDocument text, int line) => line < text.LineCount ? text.LineStarts[line] : text.SourceText.Length;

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

    // The lines of a text, without the empty one behind a line end at its end.
    private static int Count(SourceDocument text) => text.LineCount - (text.LineStarts[^1] == text.SourceText.Length ? 1 : 0);
}
