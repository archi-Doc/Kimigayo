// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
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

/// <summary>Turns the name of a declaration, a part of it or a quotation into a place of a state's documents (settled design 4.5): the one way from what a client names to
/// a range, for an edit and for a question. It reads where the parser says that the declarations of a text are written (<see cref="WrittenDeclarations"/>), and the text;
/// no syntax tree, and no kind of declaration.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="module">The reference name of the module, with which the name of each of its declarations begins; null for the project's own.</param>
/// <param name="stateOf">Gives the state of each document.</param>
internal sealed partial class DeclarationPlaces(Kimigayo kimigayo, string? module, Func<SourceIdentity, InputState?> stateOf)
{
    private const int MaximumChosen = 6;
    private readonly Dictionary<SourceIdentity, Listing> listings = [];
    private readonly List<(int Edit, Listing In, int Start, bool Deletes)> begun = []; // The edits whose place begins where a declaration does.
    private readonly List<LeftAbove> leftAbove = [];
    private readonly Dictionary<string, bool> doubted = []; // The last Names of which a source has an item that could not be read.
    private ILookup<string, Named>? alike; // The declarations of the project by their Names without the lists.

    /// <summary>Gets what the edits leave directly above their places.</summary>
    public IReadOnlyList<LeftAbove> LeftAbove => this.leftAbove;

    /// <summary>Finds the one place where a text, or a range of it, has a quotation.</summary>
    /// <param name="number">The number of the edit that quotes it; 0 for none.</param>
    /// <param name="file">The document.</param>
    /// <param name="text">Its text.</param>
    /// <param name="quotation">The quotation, not empty.</param>
    /// <param name="within">The range; null for the whole text.</param>
    /// <returns>The place; or, where it stands there not exactly once, the failure.</returns>
    public static (EditFailure? Failure, SourceSpan Place) Find(int number, SourceIdentity file, SourceDocument text, string quotation, SourceSpan? within)
    {
        var range = within ?? new(0, text.SourceText.Length);
        var places = TextEdits.Find(text, quotation).FindAll(x => range.Start <= x.Start && x.End <= range.End);
        if (places is [var one])
        {
            return (null, one);
        }

        FoundPlace[] shown = [.. places.Take(ChangeSet.MaximumPlaces).Select(x => PlaceOf(file, text, x))];
        return (new(number, shown.Length == 0 ? EditReason.NoPlace : EditReason.SeveralPlaces, file, 0, text.GetSourceRange(range), places.Count, shown), default);
    }

    /// <summary>Finds the place of a part of a declaration.</summary>
    /// <param name="number">The number of the edit that names it; 0 for none.</param>
    /// <param name="one">The declaration.</param>
    /// <param name="part">The part.</param>
    /// <returns>The place, for an insertion with the indentation of what is to stand there; or, where it is not there or not sure, the failure.</returns>
    public static (EditFailure? Failure, SourceSpan Place, int Indent) Find(int number, Named one, DeclarationPart part)
    {
        var (reason, place, indent) = PartOf(one, part);
        return reason is null ? (null, place, indent) :
            (new(number, reason.Value, one.In.File, 0, null, 1, [PlaceOf(one.In, place)]) { Parts = Array.FindAll(Enum.GetValues<DeclarationPart>(), x => PartOf(one, x).Reason is null) }, default, 0);
    }

    /// <summary>Gets those of some documents that could not be read whole, so that a declaration of them may be missing.</summary>
    /// <param name="searched">The documents.</param>
    /// <returns>Each with the number of its items that have no Name that could be read; null where it is no text that was read.</returns>
    public static (SourceIdentity File, int? Unread)[] GapsOf(Listing[] searched)
        => [.. searched.Where(static x => x.Written is not { Complete: true }).Select(static x => (x.File, x.Written?.Items.Count - x.Items.Count))];

    /// <summary>Finds the one declaration that a name means.</summary>
    /// <param name="number">The number of the edit that names it; 0 for none.</param>
    /// <param name="called">The name.</param>
    /// <param name="file">The document that is named with it, or the project's own file where it may stand in any source.</param>
    /// <param name="files">The documents to search.</param>
    /// <returns>The declaration; or, where the name means none or several, the failure.</returns>
    public (EditFailure? Failure, Named? One) Find(int number, string called, SourceIdentity file, SourceIdentity[] files)
    {
        var searched = Array.ConvertAll(files, this.List);
        if (searched is [{ Written: null }] && files[0] == file)
        {
            return (new(number, EditReason.NotUtf8, file), null);
        }

        var all = searched.SelectMany(static x => x.Items).ToArray();
        var name = Plain(called);
        var meant = Meant(all, name);

        // Where a name leaves a list out, an item that could not be read and has the last Name may be the one that is meant.
        var unread = meant is not [var first, ..] || IsWhole(first, name) ? [] : searched.SelectMany(x => Unread(x, LastOf(first))).ToArray();
        if (meant.Length != 1 || unread.Length != 0)
        {
            // Each spelling of one of them can mean only those that have the same Names around it.
            var rivals = meant.Length == 0 ? [] : Array.FindAll(all, x => x.Bare == meant[0].Bare);
            FoundPlace[] places = [.. meant.Take(ChangeSet.MaximumPlaces).Select(x =>
            {
                var (shortest, inDocument) = Shortest(x, rivals, unread.Length != 0);
                return PlaceOf(x.In, x.Written.Name) with { Name = shortest, InDocument = inDocument || file == x.In.File };
            }).Concat(unread).Take(ChangeSet.MaximumPlaces)];
            return (new(number, meant.Length == 0 ? EditReason.NoDeclaration : EditReason.SeveralDeclarations, file, 0, null, meant.Length + unread.Length, places) { Search = new(files.Length, GapsOf(searched)) }, null);
        }

        return (null, meant[0]);
    }

    /// <summary>Gives the name by which a declaration is asked for: the shortest that means it alone, else the shortest that does so together with its document.</summary>
    /// <param name="one">The declaration.</param>
    /// <param name="files">The documents of the project.</param>
    /// <returns>The name, null where none decides; and whether it needs the document.</returns>
    public (string? Name, bool InDocument) NameOf(Named one, SourceIdentity[] files)
    {
        var last = LastOf(one);
        if (!this.doubted.TryGetValue(last, out var doubt))
        {
            this.doubted[last] = doubt = files.Any(x => Unread(this.List(x), last).Any());
        }

        return Shortest(one, [.. this.Alike(files)[one.Bare]], doubt);
    }

    /// <summary>Gives the parts of a container, which may stand in several places with the same Names and lists (SPEC 6.1.2).</summary>
    /// <param name="one">One of them.</param>
    /// <param name="files">The documents of the module.</param>
    /// <returns>All of them.</returns>
    public IEnumerable<Named> PartsOf(Named one, SourceIdentity[] files) => this.Alike(files)[one.Bare].Where(x => x.Called == one.Called);

    /// <summary>Lists the declarations of a document, each with its path: the Names and lists of those around it and its own. An item whose Name could not be read has none.</summary>
    /// <param name="file">The document.</param>
    /// <returns>The declarations; neither text nor declarations where it is no text that was read.</returns>
    public Listing List(SourceIdentity file)
    {
        if (this.listings.TryGetValue(file, out var listing))
        {
            return listing;
        }

        var content = stateOf(file)?.Content;
        if (PathChange.TextOf(content) is not { } text)
        {
            return this.listings[file] = new(file, null, null, []);
        }

        listing = this.listings[file] = new(file, text, content!.Declarations(kimigayo), []);
        var around = new Stack<Named>();
        foreach (var item in listing.Written!.Items.Where(static x => x.Name.Length != 0))
        {
            while (around.TryPeek(out var last) && last.Written.End <= item.Start)
            {
                around.Pop();
            }

            var outer = around.TryPeek(out var inner) ? inner : null;
            string[] path = outer?.Path ?? (module is null ? [] : [module]);
            var one = new Named(listing, item, outer, Read(item.Name), [.. path, (path.Length == 0 ? string.Empty : ".") + Read(item.Name), .. Entries(item.Generics, "<", ">"), .. Entries(item.Parameters, "(", ")")]);
            listing.Items.Add(one);
            around.Push(one);
            for (; outer is not null; outer = outer.Outer)
            {
                outer.Inside++;
            }
        }

        return listing;

        string Read(SourceSpan span) => Plain(text.SourceText.Substring(span.Start, span.Length));

        string[] Entries(SourceSpan[]? entries, string open, string close) => entries is null ? [] : [open + string.Join(',', entries.Select(Read)) + close];
    }

    /// <summary>Finds the one declaration that an edit names, and there its place.</summary>
    /// <param name="number">The edit's number.</param>
    /// <param name="edit">The edit.</param>
    /// <param name="files">The documents to search.</param>
    /// <returns>The edit of the declaration's document; or why there is none.</returns>
    public (EditFailure? Failure, DocumentEdit? Edit) Decide(int number, DocumentEdit.Declared edit, SourceIdentity[] files)
    {
        var (failure, one) = this.Find(number, edit.Name, edit.File, files);
        (failure, var place, var indent) = one is null ? (failure, default, 0) : Find(number, one, edit.Part);
        if (failure is not null)
        {
            return (failure, null);
        }

        var text = one!.In.Text!;

        // A new text for the whole leaves the directives before the header: one that the declaration begins with where it is, one below an Attribute above the text.
        var kept = string.Empty;
        var deletes = edit.Part == DeclarationPart.Whole && edit.Quotation is null && Plain(edit.Text).Length == 0;
        if (edit.Part == DeclarationPart.Whole && !deletes)
        {
            var directives = one.In.Written!.Directives.Where(x => one.Written.Start <= x.Start && x.Start < one.Written.Header).Select(x => LinesOf(text, x)).ToArray();
            foreach (var lines in directives)
            {
                (place, kept) = lines.Start == place.Start ? (SourceSpan.FromBounds(lines.End, place.End), kept) : (place, kept + text.SourceText[lines.Start..lines.End]);
            }

            if (directives.Length != 0 && edit.Quotation is null)
            {
                this.leftAbove.Add(new(number, LeftKind.Directive, PlaceOf(one.In, SourceSpan.FromBounds(directives[0].Start, directives[^1].End))));
            }
        }

        if (edit.Quotation is { } quotation)
        {
            return (null, new DocumentEdit.Replace(one.In.File, quotation, edit.Text, place));
        }

        // Where a directive stays above the new text, that was told with the comments below it.
        if (edit.Part is DeclarationPart.Whole or DeclarationPart.Before && place.Start == text.LineStarts[LineOf(text, one.Written.Start)])
        {
            this.begun.Add((number, one.In, place.Start, deletes));
        }

        // Whole lines stay whole: a text gets a line end where its place ends in one or stands behind one. At the end of a document without one it is put first.
        var ended = place.End == 0 || text.SourceText[place.End - 1] is '\r' or '\n';
        var given = edit.Text is "" || (ended && edit.Text[^1] is '\r' or '\n') ? edit.Text : ended ? edit.Text + "\n" : place.Length == 0 ? "\n" + edit.Text : edit.Text;
        return (null, new DocumentEdit.Splice(one.In.File, place, kept + given, indent));
    }

    /// <summary>Adds to the edits of a document what goes with the declarations that they delete by name: the lines of each directive that is left with nothing to
    /// control, since it would control the next item (SPEC 19.1); and tells which comments stay above that, above a new text and above one that is put before a declaration.</summary>
    /// <param name="file">The document.</param>
    /// <param name="edits">Its edits, in the order of their places.</param>
    /// <returns>The edits, in the order of their places.</returns>
    public TextEdit[] Complete(SourceIdentity file, TextEdit[] edits)
    {
        var gone = this.begun.FindAll(x => x.In.File == file);
        if (gone is not [var (_, listing, _, _), ..])
        {
            return edits;
        }

        // The inner ones first: an outer one may control nothing but them.
        var text = listing.Text!;
        foreach (var directive in listing.Written!.Directives.Reverse())
        {
            // What the edits leave below it, to the end of its last line; what they put behind that is below it only where it is indented more.
            var (end, level) = (TextEdits.Start(text, LineOf(text, directive.End) + 1), Indent(text, LineOf(text, directive.Start)));
            var below = edits.Where(x => directive.ConditionEnd <= x.Start && x.Start <= end)
                .Select(x => new TextEdit(x.Start, Math.Min(x.Length, end - x.Start), (x.End > end || x.Start == end) && IndentOf(x.Text) <= level ? string.Empty : x.Text)).ToArray();
            if (gone.FindLast(x => x.Deletes && directive.ConditionEnd <= x.Start && x.Start < end) is { In: not null } last && !edits.Any(x => x.Start < directive.ConditionEnd && directive.Start < x.End) &&
                Plain(TextEdits.Apply(text.SourceText[directive.ConditionEnd..end], below, directive.ConditionEnd)).Length == 0)
            {
                var lines = LinesOf(text, directive);
                edits = [.. edits.Append(new(lines.Start, Math.Min(lines.End, below[0].Start) - lines.Start, string.Empty)).OrderBy(static x => x.Start).ThenBy(static x => x.Length != 0)];
                gone.Add((last.Edit, listing, lines.Start, true));
            }
        }

        foreach (var (edit, _, start, _) in gone)
        {
            var (line, comment) = (LineOf(text, start), LineOf(text, start));
            while (comment > 0 && Code(text, comment - 1).StartsWith("//", StringComparison.Ordinal) && !edits.Any(x => x.Start < text.LineStarts[comment] && text.LineStarts[comment - 1] < x.End))
            {
                comment--;
            }

            if (comment < line)
            {
                this.leftAbove.Add(new(edit, LeftKind.Comment, PlaceOf(listing, SourceSpan.FromBounds(text.LineStarts[comment], start))));
            }
        }

        return edits;
    }

    private static FoundPlace PlaceOf(Listing listing, SourceSpan span) => PlaceOf(listing.File, listing.Text!, span);

    private static FoundPlace PlaceOf(SourceIdentity file, SourceDocument text, SourceSpan span)
    {
        var range = text.GetSourceRange(span);
        return new(file, range, DiagnosticOwner.ExcerptLine(text, range));
    }

    // The items of a document that could not be read and have a Name as a word, each at that word.
    private static IEnumerable<FoundPlace> Unread(Listing listing, string name)
        => from item in listing.Written?.Items ?? []
           where item.Name.Length == 0
           let word = Regex.Match(listing.Text!.SourceText[item.Header..item.End], $@"\b{Regex.Escape(name)}\b")
           where word.Success
           select PlaceOf(listing, new(item.Header + word.Index, word.Length));

    // Those that a name can mean: the one whose every list it writes, else each that has more.
    private static Named[] Meant(Named[] among, string name)
    {
        var fitting = Array.FindAll(among, x => Fits(x.Path, name));
        return Array.FindAll(fitting, x => IsWhole(x, name)) is { Length: > 0 } whole ? whole : fitting;
    }

    // Whether a name that fits writes every list, too.
    private static bool IsWhole(Named one, string name) => one.Path.Sum(static x => x.Length) == name.Length;

    // Whether a name writes the Names of a path and, where it writes a list, that list.
    private static bool Fits(ReadOnlySpan<string> path, ReadOnlySpan<char> name)
        => path is not [var piece, .. var rest] ? name.IsEmpty : name.StartsWith(piece) ? Fits(rest, name[piece.Length..]) : IsList(piece) && Fits(rest, name);

    private static bool IsList(string piece) => piece[0] is '<' or '(';

    // The last Name of a path, which may be written as a path itself.
    private static string LastOf(Named one) => one.Name.Split('.')[^1];

    // The shortest name among those that have the same Names around them, else the shortest within the document.
    private static (string? Name, bool InDocument) Shortest(Named one, Named[] rivals, bool doubt)
        => OfLists(one, rivals, doubt) is { } alone ? (alone, false) : (OfLists(one, Array.FindAll(rivals, x => x.In == one.In), doubt), true);

    // The shortest name that means one declaration alone, by the choice of its lists, or the whole one alone; of more than a few the outer ones are always written.
    private static string? OfLists(Named one, Named[] among, bool whole)
    {
        int[] lists = [.. Enumerable.Range(0, one.Path.Length).Where(x => !whole && IsList(one.Path[x])).TakeLast(MaximumChosen)];
        return Enumerable.Range(0, 1 << lists.Length)
            .Select(choice => string.Concat(one.Path.Where((_, i) => Array.IndexOf(lists, i) is var list && (list < 0 || (choice & (1 << list)) != 0))))
            .OrderBy(static x => x.Length)
            .FirstOrDefault(x => Meant(among, x) is [var only] && only == one) is { } name ? Shown(name) : null;
    }

    // A text without blanks, line ends and comments, but for one blank between two words: two Types written alike but for these are the same tokens.
    private static string Plain(string text)
    {
        return Blanks().Replace(text, x => IsWord(x.Index - 1) && IsWord(x.Index + x.Length) ? " " : string.Empty);

        bool IsWord(int at) => at >= 0 && at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_');
    }

    [GeneratedRegex(@"(?:\s|//[^\r\n]*|/\*.*?\*/)+", RegexOptions.Singleline)]
    private static partial Regex Blanks();

    // What stands between a directive and its item, up to a documentation comment, which is the item's.
    [GeneratedRegex(@"\G(?:\s|//(?!/(?!/))[^\r\n]*|/\*.*?\*/)*", RegexOptions.Singleline)]
    private static partial Regex Below();

    // The lines of a directive, and of the comments between it and what it controls.
    private static SourceSpan LinesOf(SourceDocument text, WrittenDirective directive)
    {
        var next = directive.ConditionEnd + Below().Match(text.SourceText, directive.ConditionEnd).Length;
        return SourceSpan.FromBounds(text.LineStarts[LineOf(text, directive.Start)], TextEdits.Start(text, Math.Max(LineOf(text, directive.ConditionEnd) + 1, LineOf(text, next))));
    }

    private static int LineOf(SourceDocument text, int offset) => text.GetPosition(offset).Line;

    // That of the first line of a text with more than blanks and comments.
    private static int IndentOf(string text) => new SourceDocument(string.Empty, text).GetPosition(Below().Match(text).Length).Character;

    // A part as a place of the text, for an insertion with the indentation of what is to stand there; or why it is none, with the place that shows it.
    private static (EditReason? Reason, SourceSpan Place, int Indent) PartOf(Named one, DeclarationPart part)
    {
        var (text, written) = (one.In.Text!, one.Written);
        var (first, header, last, body) = (Line(written.Start), Line(written.Header), Line(written.End), Line(written.Body.Start));
        var indented = body > Line(written.SignatureEnd);
        return part switch
        {
            DeclarationPart.Whole or DeclarationPart.Before when !Begins(written.Start) => (EditReason.StartShared, CodeOf(first), 0),
            DeclarationPart.Before => Lines(first, first),
            _ when Doubtful() is { } line => (EditReason.EndUnsure, CodeOf(line), 0),
            DeclarationPart.Whole => Lines(first, last + 1),
            DeclarationPart.After => Lines(last + 1, last + 1),
            _ when written.Guessed => (EditReason.PartGuessed, written.Name, 0),
            DeclarationPart.Signature => (null, SourceSpan.FromBounds(written.Header, written.SignatureEnd), 0),
            _ when written.Body.Length == 0 || (part == DeclarationPart.End && !indented) => (EditReason.PartNotThere, written.Name, 0),
            DeclarationPart.End => Lines(last + 1, last + 1) with { Indent = Indent(text, body) },
            _ => indented && Begins(written.Body.Start) ? Lines(body, last + 1) : (null, written.Body, 0),
        };

        int Line(int offset) => LineOf(text, offset);

        bool Begins(int offset) => text.GetPosition(offset).Character == Indent(text, Line(offset));

        SourceSpan CodeOf(int line) => new(text.LineStarts[line] + Indent(text, line), Code(text, line).Length);

        // Whole lines, from one to in front of another; or the place between two, for what stands at the declaration's indentation.
        (EditReason? Reason, SourceSpan Place, int Indent) Lines(int from, int to)
            => (null, SourceSpan.FromBounds(TextEdits.Start(text, from), TextEdits.Start(text, to)), from == to ? Indent(text, first) : 0);

        // A line that may be the declaration's or another one's: its last one where more stands behind it; in a text with an Error, since a literal that is not closed
        // takes the lines to the next quotation mark, one below the header that stands less deep, or as deep and does not go on in the declaration; and the next one
        // with code below it where that stands deeper, as an expression on the line behind its "=>", which a new block would take in.
        int? Doubtful()
        {
            if (Plain(text.SourceText[written.End..(text.LineStarts[last] + text.GetLineSpan(last).Length)]).Length != 0)
            {
                return last;
            }

            if (one.In.Written!.Complete)
            {
                return null;
            }

            for (var line = header + 1; line <= last; line++)
            {
                if (HasCode(text, line) && (Indent(text, line) < Indent(text, header) || (Indent(text, line) == Indent(text, header) && !GoesOn(Code(text, line) + ' '))))
                {
                    return line;
                }
            }

            // Behind a comment that is not closed stands no code.
            var below = TextEdits.Start(text, last + 1);
            below += Below().Match(text.SourceText, below).Length;
            return text.SourceText.AsSpan(below) is not ([] or ['/', '*', ..]) && Indent(text, Line(below)) > Indent(text, header) ? Line(below) : null;
        }
    }

    // Whether a line that stands as deep as a header goes on in its declaration all the same (SPEC F.4.2, F.4.3, F.4.5): it closes or goes on in a delimiter behind a
    // body, or is an else. That it may be the text of a literal of several lines is no answer: a literal that lacks its end looks so, too.
    private static bool GoesOn(string code) => code[0] is ')' or ']' or '}' or '>' or ',' or '!' || code.StartsWith("else ", StringComparison.Ordinal);

    private static string Code(SourceDocument text, int line) => text.GetLineSpan(line).Trim().ToString();

    private static bool HasCode(SourceDocument text, int line) => Plain(Code(text, line)).Length != 0;

    // Behind the last line, and for a blank one, -1.
    private static int Indent(SourceDocument text, int line) => line < text.LineCount ? text.GetLineSpan(line).IndexOfAnyExcept(' ', '\t') : -1;

    private static string Shown(string name) => name.Replace(",", ", ", StringComparison.Ordinal);

    private ILookup<string, Named> Alike(SourceIdentity[] files) => this.alike ??= files.SelectMany(x => this.List(x).Items).ToLookup(static x => x.Bare);

    /// <summary>A document with what the parser says of it, and its named declarations; a document that is no text that was read has neither.</summary>
    /// <param name="File">The document.</param>
    /// <param name="Text">Its text.</param>
    /// <param name="Written">What the parser says.</param>
    /// <param name="Items">The declarations in the order of the text.</param>
    internal sealed record Listing(SourceIdentity File, SourceDocument? Text, WrittenDeclarations? Written, List<Named> Items);

    /// <summary>A declaration that has a Name.</summary>
    /// <param name="list">Its document.</param>
    /// <param name="written">Its record.</param>
    /// <param name="outer">The declaration in which it stands; null for an outermost one.</param>
    /// <param name="name">Its Name.</param>
    /// <param name="path">Its path in pieces: a Name, with the dot before it, or a list, which a name may leave out.</param>
    internal sealed class Named(Listing list, WrittenDeclaration written, Named? outer, string name, string[] path)
    {
        public Listing In => list;

        public WrittenDeclaration Written => written;

        public Named? Outer => outer;

        public string Name => name;

        public string[] Path => path;

        /// <summary>Gets a value indicating whether it holds declarations that are its members.</summary>
        public bool IsContainer => this.IsGroup || written.Introducer is TokenKind.Struct or TokenKind.Enum or TokenKind.Contract;

        /// <summary>Gets a value indicating whether it is a group, which may be written in several parts, each with an access word or, as a <c>rootgroup</c>, without one (SPEC 6.1.2).</summary>
        public bool IsGroup => written.Introducer is TokenKind.Group or TokenKind.RootGroup;

        /// <summary>Gets how many declarations stand around it.</summary>
        public int Depth { get; } = outer is null ? 0 : outer.Depth + 1;

        /// <summary>Gets or sets how many stand inside it, at every depth.</summary>
        public int Inside { get; set; }

        /// <summary>Gets the path without a list.</summary>
        public string Bare => string.Concat(path.Where(static x => !IsList(x)));

        /// <summary>Gets the whole path as an answer writes it.</summary>
        public string Called => Shown(string.Concat(path));

        /// <summary>Tells whether a declaration of the same document is this one or stands inside it.</summary>
        /// <param name="one">The declaration.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        public bool Holds(Named one) => written.Start <= one.Written.Start && one.Written.End <= written.End;

        /// <summary>Gets the head of the block in which it stands, if it holds under that premise alone (SPEC 8.8.1).</summary>
        public WrittenClause? Premise
            => outer is null ? null : Array.Find(outer.Written.Clauses, x => x.End <= written.Start && written.End <= x.BlockEnd) is { End: not 0 } clause ? clause : outer.Premise;
    }
}
