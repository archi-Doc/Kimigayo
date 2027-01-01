// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The part of a declaration and its place are one unit.

namespace Kimi.Csp;

/// <summary>A part of a written declaration.</summary>
internal enum DeclarationPart : byte
{
    Whole,
    Signature,
    Body,
    Before,
    After,
    End,
}

/// <summary>Turns the name of a declaration into a place of a state's documents (settled design 4.5), for the edits of one ChangeSet. It reads where the parser says
/// that the declarations of a text are written (<see cref="WrittenDeclarations"/>), and the text; no syntax tree, and no kind of declaration.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="snapshot">The state.</param>
internal sealed partial class DeclarationPlaces(Kimigayo kimigayo, Snapshot snapshot)
{
    private const int MaximumChosen = 6;
    private readonly Dictionary<SourceIdentity, Listing> listings = [];
    private readonly List<(int Edit, FoundPlace Comment)> commentsLeft = [];

    /// <summary>Gets the line comments that stand directly above what an edit deletes, and stay.</summary>
    public IReadOnlyList<(int Edit, FoundPlace Comment)> CommentsLeft => this.commentsLeft;

    /// <summary>Finds the one declaration that an edit names, and there its place.</summary>
    /// <param name="number">The edit's number.</param>
    /// <param name="edit">The edit.</param>
    /// <param name="files">The documents to search.</param>
    /// <returns>The edit of the declaration's document; or why there is none.</returns>
    public (EditFailure? Failure, DocumentEdit? Edit) Decide(int number, DocumentEdit.Declared edit, SourceIdentity[] files)
    {
        var searched = Array.ConvertAll(files, this.List);
        if (searched is [{ Unread: null }] && files[0] == edit.File)
        {
            return (new(number, EditReason.NotUtf8, edit.File), null);
        }

        var all = searched.SelectMany(static x => x.Items).ToArray();
        var meant = Meant(all, Plain(edit.Name));
        if (meant is not [var one])
        {
            // Each spelling of one of them can mean only those that have the same Names around it.
            var rivals = meant.Length == 0 ? [] : Array.FindAll(all, x => Fits(x.Path, string.Concat(meant[0].Path.Where(static x => !IsList(x)))));
            FoundPlace[] places = [.. meant.Take(ChangeSet.MaximumPlaces).Select(x =>
            {
                var alone = Shortest(x, rivals);
                return PlaceOf(x, x.Written.Name) with { Name = alone ?? Shortest(x, Array.FindAll(rivals, y => y.File == x.File)), InDocument = alone is null || edit.File == x.File };
            })];
            var gaps = searched.Where(static x => !x.Complete).Select(static x => (x.File, x.Unread)).ToArray();
            return (new(number, meant.Length == 0 ? EditReason.NoDeclaration : EditReason.SeveralDeclarations, edit.File, 0, null, meant.Length, places) { Name = edit.Name, Search = new(files.Length, gaps) }, null);
        }

        var deletes = edit.Part == DeclarationPart.Whole && edit.Quotation is null && Plain(edit.Text).Length == 0;
        var (reason, place, indent) = PartOf(one, edit.Part, deletes);
        if (reason is not null)
        {
            var parts = Array.FindAll(Enum.GetValues<DeclarationPart>(), x => PartOf(one, x, false).Reason is null);
            return (new(number, reason.Value, one.File, 0, null, 1, [PlaceOf(one, place)]) { Name = edit.Name, Parts = parts }, null);
        }

        if (edit.Quotation is { } quotation)
        {
            return (null, new DocumentEdit.Replace(one.File, quotation, edit.Text, place));
        }

        var line = one.Text.GetPosition(place.Start).Line;
        var comment = line;
        while (deletes && comment > 0 && Code(one.Text, comment - 1).StartsWith("//", StringComparison.Ordinal))
        {
            comment--;
        }

        if (comment < line)
        {
            this.commentsLeft.Add((number, PlaceOf(one, SourceSpan.FromBounds(one.Text.LineStarts[comment], place.Start))));
        }

        // Whole lines stay whole: a text gets a line end where its place ends in one or stands behind one. At the end of a document without one it is put first.
        var ended = place.End == 0 || one.Text.SourceText[place.End - 1] is '\r' or '\n';
        var text = edit.Text is "" || (ended && edit.Text[^1] is '\r' or '\n') ? edit.Text : ended ? edit.Text + "\n" : place.Length == 0 ? "\n" + edit.Text : edit.Text;
        return (null, new DocumentEdit.Splice(one.File, place, text, indent));
    }

    private static FoundPlace PlaceOf(Named one, SourceSpan span)
    {
        var range = one.Text.GetSourceRange(span);
        return new(one.File, range, DiagnosticOwner.ExcerptLine(one.Text, range));
    }

    // Those that a name can mean: the one whose every list it writes, else each that has more.
    private static Named[] Meant(Named[] among, string name)
    {
        var fitting = Array.FindAll(among, x => Fits(x.Path, name));
        return Array.FindAll(fitting, x => x.Path.Sum(static x => x.Length) == name.Length) is { Length: > 0 } whole ? whole : fitting;
    }

    // Whether a name writes the Names of a path and, where it writes a list, that list.
    private static bool Fits(ReadOnlySpan<string> path, ReadOnlySpan<char> name)
        => path is not [var piece, .. var rest] ? name.IsEmpty : name.StartsWith(piece) ? Fits(rest, name[piece.Length..]) : IsList(piece) && Fits(rest, name);

    private static bool IsList(string piece) => piece[0] is '<' or '(';

    // The shortest name that means one declaration alone, by the choice of its lists; of more than a few the outer ones are always written.
    private static string? Shortest(Named one, Named[] among)
    {
        int[] lists = [.. Enumerable.Range(0, one.Path.Length).Where(x => IsList(one.Path[x])).TakeLast(MaximumChosen)];
        return Enumerable.Range(0, 1 << lists.Length)
            .Select(choice => string.Concat(one.Path.Where((_, i) => Array.IndexOf(lists, i) is var list && (list < 0 || (choice & (1 << list)) != 0))))
            .OrderBy(static x => x.Length)
            .FirstOrDefault(x => Meant(among, x) is [var only] && ReferenceEquals(only, one))?.Replace(",", ", ", StringComparison.Ordinal);
    }

    // A text without blanks, line ends and comments, but for one blank between two words: two Types written alike but for these are the same tokens.
    private static string Plain(string text)
    {
        return Blanks().Replace(text, x => IsWord(x.Index - 1) && IsWord(x.Index + x.Length) ? " " : string.Empty);

        bool IsWord(int at) => at >= 0 && at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_');
    }

    [GeneratedRegex(@"(?:\s|//[^\r\n]*|/\*.*?\*/)+", RegexOptions.Singleline)]
    private static partial Regex Blanks();

    // A part as a place of the text, for an insertion with the indentation of what is to stand there; or why it is none, with the place that shows it.
    private static (EditReason? Reason, SourceSpan Place, int Indent) PartOf(Named one, DeclarationPart part, bool deletes)
    {
        var (text, written) = (one.Text, one.Written);
        var (first, header, last, body) = (Line(written.Start), Line(written.Header), Line(written.End), Line(written.Body.Start));
        var indented = body > Line(written.SignatureEnd);
        return part switch
        {
            DeclarationPart.Whole or DeclarationPart.Before when !Begins(written.Start) => (EditReason.StartShared, CodeOf(first), 0),
            DeclarationPart.Before => Lines(first, first),
            _ when Doubtful() is { } line => (EditReason.EndUnsure, CodeOf(line), 0),
            DeclarationPart.Whole => Lines(deletes ? Above() : Below(), last + 1),
            DeclarationPart.After => Lines(last + 1, last + 1),
            _ when written.Guessed => (EditReason.PartGuessed, written.Name, 0),
            DeclarationPart.Signature => (null, SourceSpan.FromBounds(written.Header, written.SignatureEnd), 0),
            _ when written.Body.Length == 0 || (part == DeclarationPart.End && !indented) => (EditReason.PartNotThere, written.Name, 0),
            DeclarationPart.End => Lines(last + 1, last + 1) with { Indent = Indent(text, body) },
            _ => indented && Begins(written.Body.Start) ? Lines(body, last + 1) : (null, written.Body, 0),
        };

        int Line(int offset) => text.GetPosition(offset).Line;

        bool Begins(int offset) => text.GetPosition(offset).Character == Indent(text, Line(offset));

        SourceSpan CodeOf(int line) => new(text.LineStarts[line] + Indent(text, line), Code(text, line).Length);

        // Whole lines, from one to in front of another; or the place between two, for what stands at the declaration's indentation.
        (EditReason? Reason, SourceSpan Place, int Indent) Lines(int from, int to)
            => (null, SourceSpan.FromBounds(Start(from), Start(to)), from == to ? Indent(text, first) : 0);

        int Start(int line) => line < text.LineCount ? text.LineStarts[line] : text.SourceText.Length;

        // A line of the declaration that may be another one's: its last one where more stands behind it; and, since a literal that is not closed takes the lines to the
        // next quotation mark, in a text with an Error one below the header that stands no deeper.
        int? Doubtful()
        {
            if (Plain(text.SourceText[written.End..(text.LineStarts[last] + text.GetLineSpan(last).Length)]).Length != 0)
            {
                return last;
            }

            for (var line = header + 1; !one.Complete && line <= last; line++)
            {
                if (Indent(text, line) <= Indent(text, header) && HasCode(text, line) && !GoesOn(text.AsSpan()[written.Header..text.LineStarts[line]], Code(text, line) + ' '))
                {
                    return line;
                }
            }

            return null;
        }

        // The first line of the declaration itself, below the directives that control it, which a new text leaves.
        int Below()
        {
            var line = first;
            while (line < header && (IsDirective(text, line) || !HasCode(text, line)) && !Code(text, line).StartsWith("///", StringComparison.Ordinal))
            {
                line++;
            }

            return line;
        }

        // The first line that goes with the deleted declaration: that of the outermost directive which would otherwise control the next item, since this one is alone
        // below it, at its level or in its block (SPEC 19.1).
        int Above()
        {
            var (top, next) = (first, last + 1);
            while (next < text.LineCount && !HasCode(text, next))
            {
                next++;
            }

            for (var line = first - 1; line >= 0 && (!HasCode(text, line) || (IsDirective(text, line) && Indent(text, line) <= Indent(text, top) && (Indent(text, line) == Indent(text, top) || Indent(text, next) < Indent(text, top)))); line--)
            {
                top = HasCode(text, line) ? line : top;
            }

            return top;
        }
    }

    // Whether a line that stands no deeper than a header can be its declaration's all the same (SPEC F.4): what closes or goes on behind a body in a delimiter, an else,
    // and the text of a literal of several lines or of a comment.
    private static bool GoesOn(ReadOnlySpan<char> before, string code)
        => code[0] is ')' or ']' or '}' or '>' or ',' or '!' || code.StartsWith("else ", StringComparison.Ordinal) || code.StartsWith("/*", StringComparison.Ordinal) ||
             (before.Count("\"\"\"") & 1) != 0 || before.Count("/*") > before.Count("*/");

    private static string Code(SourceDocument text, int line) => text.GetLineSpan(line).Trim().ToString();

    private static bool HasCode(SourceDocument text, int line) => Plain(Code(text, line)).Length != 0;

    private static bool IsDirective(SourceDocument text, int line) => Code(text, line).StartsWith("#if", StringComparison.Ordinal);

    // Behind the last line, and for a blank one, -1.
    private static int Indent(SourceDocument text, int line) => line < text.LineCount ? text.GetLineSpan(line).IndexOfAnyExcept(' ', '\t') : -1;

    // The declarations of a document, each with its path: the Names and lists of those around it and its own. An item whose Name could not be read has none.
    private Listing List(SourceIdentity file)
    {
        if (this.listings.TryGetValue(file, out var listing))
        {
            return listing;
        }

        var content = snapshot.StateOf(file)?.Content;
        if (PathChange.TextOf(content) is not { } text)
        {
            return this.listings[file] = new(file, [], null, false);
        }

        var written = content!.Declarations(kimigayo);
        var items = new List<Named>();
        var around = new Stack<(int End, string[] Path)>([(int.MaxValue, [])]);
        foreach (var item in written.Items)
        {
            while (around.Peek().End <= item.Start)
            {
                around.Pop();
            }

            var path = around.Peek().Path;
            if (item.Name.Length != 0)
            {
                path = [.. path, (path.Length == 0 ? string.Empty : ".") + Read(item.Name), .. Entries(item.Generics, "<", ">"), .. Entries(item.Parameters, "(", ")")];
                items.Add(new(file, text, item, path, written.Complete));
            }

            around.Push((item.End, path));
        }

        return this.listings[file] = new(file, items, written.Items.Count - items.Count, written.Complete);

        string Read(SourceSpan span) => Plain(text.SourceText.Substring(span.Start, span.Length));

        string[] Entries(SourceSpan[]? entries, string open, string close) => entries is null ? [] : [open + string.Join(',', entries.Select(Read)) + close];
    }

    // A declaration with its path in pieces: a Name, with the dot before it, or a list, which a name may leave out.
    private sealed record Named(SourceIdentity File, SourceDocument Text, WrittenDeclaration Written, string[] Path, bool Complete);

    // What is known of a document: how many of its items have no Name that could be read, null where it is no text that was read; and whether these are all.
    private sealed record Listing(SourceIdentity File, List<Named> Items, int? Unread, bool Complete);
}
