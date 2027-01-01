// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // What is told of a text, and the sources that it is told of, are one vocabulary.

namespace Kimi.Csp;

/// <summary>How much an outline tells.</summary>
internal enum OutlineDetail : byte
{
    /// <summary>The signatures, without the comments.</summary>
    Minimal,

    /// <summary>The first line of each comment, too.</summary>
    Normal,

    /// <summary>The whole comments, and the declarations of every level.</summary>
    Full,
}

/// <summary>Why nothing is told of a source.</summary>
internal enum UnreadReason : byte
{
    NotUtf8,
    NotRead,
}

/// <summary>The innermost directive that excludes a part of a text (SPEC 19.4).</summary>
/// <param name="Directive">The directive as written, on one line.</param>
/// <param name="Line">Its line, counted from 1.</param>
/// <param name="InError">Whether an Error keeps it from selecting; null for no: then its Condition is False, or an earlier arm was selected.</param>
internal sealed record Exclusion(string Directive, int Line, bool? InError);

/// <summary>Lines of a text that a directive excludes.</summary>
/// <param name="Line">The first line, counted from 1.</param>
/// <param name="EndLine">The last one.</param>
/// <param name="By">The directive.</param>
internal sealed record ExcludedLines(int Line, int EndLine, Exclusion By);

/// <summary>The head of the block in which a member stands, without which the member does not hold (SPEC 8.8.1).</summary>
/// <param name="Text">The head as written.</param>
internal sealed record Premise(string Text);

/// <summary>An entry of an outline: a source, or one of its declarations with all that a text says of its contract. What is null is not there, or is not told.</summary>
/// <param name="File">The source.</param>
internal sealed record OutlineEntry(string File)
{
    /// <summary>Gets of a source how many outermost declarations it has; null where that is not told, or where nothing could be read.</summary>
    public int? Declarations { get; init; }

    /// <summary>Gets why nothing is told of the source.</summary>
    public UnreadReason? Unread { get; init; }

    /// <summary>Gets a value indicating whether the source has a syntax Error, so that a declaration of it may be missing; null for no.</summary>
    public bool? SyntaxErrors { get; init; }

    /// <summary>Gets a value indicating whether the source is one of <c>TestSources</c>; null for no.</summary>
    public bool? ForTests { get; init; }

    /// <summary>Gets the first line of the declaration, its comment and Attributes included, counted from 1; null for a source.</summary>
    public int? Line { get; init; }

    public int? EndLine { get; init; }

    /// <summary>Gets the source, where <see cref="Declaration"/> means the declaration alone only together with it.</summary>
    public string? Document { get; init; }

    /// <summary>Gets the shortest name that means the declaration alone; null where none does, and then its name as far as it goes is <see cref="Path"/>.</summary>
    public string? Declaration { get; init; }

    public string? Path { get; init; }

    /// <summary>Gets its access where the signature does not show it: <c>private</c>, the default (SPEC 9.4.1), or <c>document-local</c>, as a function at the root is
    /// (SPEC 6.1.1); or the word, where it stands before an Attribute. Null where the signature shows it, for a <c>rootgroup</c>, which has an access only by a word, and for a Case, a
    /// requirement and what else has the access of something other.</summary>
    public string? Access { get; init; }

    public Premise? Premise { get; init; }

    /// <summary>Gets how many declarations stand inside it that the outline does not show; null for none.</summary>
    public int? Inside { get; init; }

    /// <summary>Gets a value indicating whether it is a struct that writes no <c>init</c>, so that it may have an implicit one (SPEC 6.3.6); null for no.</summary>
    public bool? NoInit { get; init; }

    public Exclusion? Excluded { get; init; }

    /// <summary>Gets a value indicating whether its header has a syntax Error, so that its parts are a guess; null for no.</summary>
    public bool? Guessed { get; init; }

    /// <summary>Gets the documentation comment without its marks.</summary>
    public string? Comment { get; init; }

    /// <summary>Gets how many lines of the comment are left out; null for none.</summary>
    public int? CommentLinesLeftOut { get; init; }

    public string[]? Attributes { get; init; }

    public string? Signature { get; init; }

    /// <summary>Gets how many lines of the signature are left out; null for none.</summary>
    public int? SignatureLinesLeftOut { get; init; }

    /// <summary>Gets the lines of its body that say what its use may rely on, in the order of the text: Constraints, Origin clauses, effect bounds, conditional conformances,
    /// and the headers of its accessors.</summary>
    public string[]? Clauses { get; init; }
}

/// <summary>A place of the own sources of a project that a client asks about.</summary>
/// <param name="In">The sources: all of them, or the one of the place.</param>
/// <param name="Document">The source that the place is or in which it lies; null for the project.</param>
/// <param name="Declaration">The declaration that the place is; null for the project or a source.</param>
internal sealed record WrittenPlace(DeclarationPlaces.Listing[] In, SourceIdentity? Document, DeclarationPlaces.Named? Declaration)
{
    /// <summary>Gets a value indicating whether the place holds declarations, as the project, a source and a container do, so that one who names it asks for these first.</summary>
    public bool IsOutlined => this.Declaration is null or { Introducer: "group" or "rootgroup" or "struct" or "enum" or "contract" };
}

/// <summary>Whole lines of a source.</summary>
/// <param name="Line">The first line, counted from 1.</param>
/// <param name="Lines">The lines without their ends.</param>
/// <param name="Excluded">What of the text around them directives exclude, as far as it meets these lines.</param>
internal sealed record WrittenText(int Line, string[] Lines, ExcludedLines[] Excluded);

/// <summary>The declarations of a place, by level or by Name. Each entry is formed when it is asked for, since an answer shows few of many.</summary>
internal sealed class Outline
{
    private readonly WrittenProject project;
    private readonly OutlineDetail detail;
    private readonly List<(DeclarationPlaces.Listing In, DeclarationPlaces.Named? One, bool Closed)> rows = [];

    /// <summary>Initializes a new instance of the <see cref="Outline"/> class.</summary>
    /// <param name="project">The project.</param>
    /// <param name="place">The place.</param>
    /// <param name="detail">How much it tells. Except in full it has the outermost declarations of the project, those of a source with their members, and those in a container.</param>
    /// <param name="name">A part of a Name: then it has the declarations of every level whose Name holds this, and behind them the sources that could not be read whole.</param>
    public Outline(WrittenProject project, WrittenPlace place, OutlineDetail detail, string? name)
    {
        (this.project, this.detail) = (project, detail);
        var levels = detail == OutlineDetail.Full ? int.MaxValue : place.Document is null ? 1 : place.Declaration is null ? 2 : place.Declaration.Depth + 2;
        foreach (var source in place.In)
        {
            var items = source.Items.Where(x => place.Declaration is not { Written: var around } || (around.Start <= x.Written.Start && x.Written.End <= around.End)).ToArray();
            this.Searched += items.Length;
            if (name is not null)
            {
                this.rows.AddRange(items.Where(x => x.Name.Contains(name, StringComparison.Ordinal)).Select(x => (source, (DeclarationPlaces.Named?)x, true)));
                continue;
            }

            if (place.Document is null)
            {
                this.rows.Add((source, null, false));
            }

            this.rows.AddRange(items.Where(x => x.Depth < levels).Select(x => (source, (DeclarationPlaces.Named?)x, x.Depth == levels - 1)));
        }

        this.Found = this.rows.Count;
        this.rows.AddRange(name is null ? [] : place.In.Where(static x => x.Written is not { Complete: true }).Select(static x => (x, default(DeclarationPlaces.Named), true)));
    }

    /// <summary>Gets how many entries there are.</summary>
    public int Count => this.rows.Count;

    /// <summary>Gets how many declarations the place has at every level, as far as they could be read.</summary>
    public int Searched { get; }

    /// <summary>Gets how many of the entries are no sources that could not be read whole.</summary>
    public int Found { get; }

    /// <summary>Forms an entry.</summary>
    /// <param name="index">Its index.</param>
    public OutlineEntry this[int index] => this.rows[index] is var (source, one, closed) && one is null ? this.project.EntryOf(source, !closed) : this.project.EntryOf(one!, this.detail, closed);
}

/// <summary>What the texts of a project's own sources say on one state, read alone: no name is resolved, and nothing is checked. What their Conditions exclude is told where the
/// values of these are known.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="snapshot">The state.</param>
/// <param name="sources">The project's own sources.</param>
/// <param name="conditions">The values of the project's Conditions for the unit asked about; null where its check ends before it has them and says why.</param>
internal sealed class WrittenProject(Kimigayo kimigayo, Snapshot snapshot, EditableSources sources, IReadOnlyDictionary<string, BasicValue>? conditions)
{
    private const int MaximumText = 6_000; // Of one comment or signature, so that an entry fits into an answer.
    private const int MaximumClause = 1_000;

    private readonly DeclarationPlaces places = new(kimigayo, snapshot);

    /// <summary>Gets why no source of the project is known; null where they are.</summary>
    public EditReason? Unknown => sources.None;

    /// <summary>Gets a value indicating whether it is known what the Conditions exclude.</summary>
    public bool KnowsConditions => conditions is not null;

    private SourceIdentity[] All => field ??= sources.All();

    /// <summary>Tells whether a name begins with that of a module other than the project: the library's, or the reference name of a dependency.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool NamesAnotherModule(string name) => sources.IsModule(name.Split('.', 2)[0].Trim());

    /// <summary>Tells whether a source is one of <c>TestSources</c>.</summary>
    /// <param name="file">The source.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool IsForTests(SourceIdentity file) => sources.IsForTests(file);

    /// <summary>Finds a place.</summary>
    /// <param name="document">The source that the client names, or null.</param>
    /// <param name="declaration">The declaration that it names, or null.</param>
    /// <returns>The place; or why it is none, by the rules of an edit's place (<see cref="DeclarationPlaces"/>).</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(SourceIdentity? document, string? declaration)
    {
        var (file, files) = (snapshot.Input, this.All);
        if (document is { } named)
        {
            var reason = sources.Seek(named, out file) ?? snapshot.StateOf(file) switch
            {
                { Absent: true, Established: true } => EditReason.NotThere,
                { Content: { } content } => PathChange.TextOf(content) is null ? EditReason.NotUtf8 : null,
                _ => EditReason.NotRead,
            };
            if (reason is not null)
            {
                return (new(0, reason.Value, file), null);
            }

            files = [file];
        }

        if (declaration is null)
        {
            return (null, new(Array.ConvertAll(files, this.places.List), document is null ? null : file, null));
        }

        var (failure, one) = this.places.Find(0, declaration, file, files);
        return failure is null ? (null, new([one!.In], one.In.File, one)) : (failure with { Name = declaration }, null);
    }

    /// <summary>Gets the lines of a place in one source.</summary>
    /// <param name="place">The source, or the declaration.</param>
    /// <param name="part">Which part of the declaration.</param>
    /// <param name="quotation">A text in it whose lines are meant, or null.</param>
    /// <returns>The lines; or why the part or the quotation is no place.</returns>
    public (EditFailure? Failure, WrittenText? Text) Text(WrittenPlace place, DeclarationPart part, string? quotation)
    {
        var (source, text) = (place.In[0], place.In[0].Text!);
        var (failure, range, _) = place.Declaration is { } one ? DeclarationPlaces.Find(0, one, part) : (null, new(0, text.SourceText.Length), 0);
        if (failure is null && quotation is not null)
        {
            (failure, range) = DeclarationPlaces.Find(0, source.File, text, quotation, range);
        }

        if (failure is not null)
        {
            return (failure with { Name = place.Declaration?.Called }, null);
        }

        // A place that ends where a line begins has nothing of it.
        var at = text.GetSourceRange(range);
        var (first, behind) = (at.Start.Line, range.Length == 0 ? at.Start.Line : at.End.Line + (at.End.Character == 0 ? 0 : 1));
        var excluded = this.ExcludedOf(source)?.Parts.GroupBy(static x => x.Directive.Start).Select(x => new ExcludedLines(
            x.Min(y => text.GetPosition(y.Range.Start).Line) + 1,
            x.Max(y => text.GetPosition(y.Range.End).Line) + 1,
            Of(text, x.First()))).Where(x => x.Line <= behind && x.EndLine > first).OrderBy(static x => x.Line);
        return (null, new(first + 1, [.. Enumerable.Range(first, behind - first).Select(x => text.GetLineSpan(x).ToString())], excluded?.ToArray() ?? []));
    }

    /// <summary>Forms the entry of a source.</summary>
    /// <param name="source">The source.</param>
    /// <param name="counted">Whether it says how many declarations it has.</param>
    /// <returns>The entry.</returns>
    internal OutlineEntry EntryOf(DeclarationPlaces.Listing source, bool counted) => new(source.File.Value)
    {
        Declarations = counted && source.Written is not null ? source.Items.Count(static x => x.Depth == 0) : null,
        Unread = source.Written is not null ? null : snapshot.StateOf(source.File)?.Content is null ? UnreadReason.NotRead : UnreadReason.NotUtf8,
        SyntaxErrors = source.Written?.Complete == false ? true : null,
        ForTests = this.IsForTests(source.File) ? true : null,
    };

    /// <summary>Forms the entry of a declaration.</summary>
    /// <param name="one">The declaration.</param>
    /// <param name="detail">How much it tells.</param>
    /// <param name="closed">Whether the outline does not show what stands inside.</param>
    /// <returns>The entry.</returns>
    internal OutlineEntry EntryOf(DeclarationPlaces.Named one, OutlineDetail detail, bool closed)
    {
        var (text, written) = (one.In.Text!, one.Written);
        var (name, inDocument) = this.places.NameOf(one, this.All);
        string[] comment = written.Comment.Length == 0 || detail == OutlineDetail.Minimal ? [] : [.. TextEdits.Lines(Cut(written.Comment)).Select(static x => x.TrimStart()[3..]).Select(static x => x is [' ', ..] ? x[1..] : x)];
        var (shown, left) = comment is [] ? (null, 0) : detail == OutlineDetail.Full ? First(string.Join('\n', comment)) : (comment[0], comment.Length - 1);
        var (signature, more) = First(Written(SourceSpan.FromBounds(written.Header, written.SignatureEnd)));
        return new(one.In.File.Value)
        {
            ForTests = this.IsForTests(one.In.File) ? true : null,
            Line = text.GetPosition(written.Start).Line + 1,
            EndLine = text.GetPosition(written.End).Line + 1,
            Document = name is not null && inDocument ? one.In.File.Value : null,
            Declaration = name,
            Path = name is null ? one.Called : null,
            Access = written.Access switch
            {
                ModifierKind.NoModifier => one.Introducer == "rootgroup" ? null : "private",
                null => one is { Depth: 0, Introducer: "func" } ? "document-local" : null,
                { } word => signature.Contains(word.ToText(), StringComparison.Ordinal) ? null : word.ToText(),
            },
            Premise = one.Premise is { } premise ? new(DiagnosticText.Bound(Written(SourceSpan.FromBounds(premise.Start, premise.End)), MaximumClause).Text) : null,
            Inside = closed && one.Inside != 0 ? one.Inside : null,
            NoInit = one.Introducer == "struct" && (!closed || one.Inside == 0) && !one.In.Items.Exists(x => x.Outer == one && x.Name == "init") ? true : null,
            Excluded = this.ExcludedOf(one.In)?.At(SourceSpan.FromBounds(written.Header, written.SignatureEnd)) is { } part ? Of(text, part) : null,
            Guessed = written.Guessed ? true : null,
            Comment = shown,
            CommentLinesLeftOut = left == 0 ? null : left,
            Attributes = written.Attributes is [] ? null : Array.ConvertAll(written.Attributes, x => DiagnosticText.Bound(Written(x), MaximumClause).Text),
            Signature = signature,
            SignatureLinesLeftOut = more == 0 ? null : more,
            Clauses = written.Clauses is [] ? null : Array.ConvertAll(written.Clauses, x => DiagnosticText.Bound(Written(SourceSpan.FromBounds(x.Start, x.End)), MaximumClause).Text),
        };

        string Cut(SourceSpan span) => text.SourceText.Substring(span.Start, span.Length);

        // As it is written, each further line without the indentation of the line on which it begins.
        string Written(SourceSpan span)
        {
            var indent = text.GetLineSpan(text.GetPosition(span.Start).Line).IndexOfAnyExcept(' ');
            return string.Join('\n', TextEdits.Lines(Cut(span)).Select((x, i) => i == 0 ? x : x[Math.Min(indent, x.Length - x.TrimStart(' ').Length)..]));
        }

        static (string Text, int LeftOut) First(string text)
        {
            var (shown, left) = TextEdits.FirstLines(text, int.MaxValue, MaximumText, 0);
            return (shown.TrimEnd('\n'), left);
        }
    }

    private static Exclusion Of(SourceDocument text, ExcludedPart part)
    {
        var written = string.Join(' ', text.SourceText.Substring(part.Directive.Start, part.Directive.Length).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return new(DiagnosticText.Bound(written is ['#', ..] ? written : "#if " + written).Text, text.GetPosition(part.Directive.Start).Line + 1, part.InError ? true : null);
    }

    private ExcludedCode? ExcludedOf(DeclarationPlaces.Listing source) => conditions is null ? null : snapshot.StateOf(source.File)!.Content!.Excluded(kimigayo, conditions);
}
