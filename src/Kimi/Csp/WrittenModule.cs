// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // A module and the project that names it are one unit.

namespace Kimi.Csp;

/// <summary>What the texts of one module say on one state, read alone: no name is resolved, and nothing is checked. What its Conditions exclude is told where the values of these
/// are known.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="input">The project's own file, which a failure names where it is of no document.</param>
/// <param name="files">The module's sources, in command order.</param>
/// <param name="stateOf">Gives the state of each.</param>
/// <param name="isForTests">Tells whether one belongs to the tests alone.</param>
/// <param name="conditions">The values of its Conditions for the unit asked about; null where its check ends before it has them and says why.</param>
internal sealed class WrittenModule(Kimigayo kimigayo, SourceIdentity input, SourceIdentity[] files, Func<SourceIdentity, InputState?> stateOf, Func<SourceIdentity, bool> isForTests, IReadOnlyDictionary<string, BasicValue>? conditions)
{
    private const int MaximumComment = 6_000; // So that an entry fits into an answer.
    private const int MaximumClause = 1_000; // Of a first line that stands alone, too.

    private readonly DeclarationPlaces places = new(kimigayo, stateOf);

    /// <summary>Gets a value indicating whether it is known what the Conditions exclude.</summary>
    public bool KnowsConditions => conditions is not null;

    /// <summary>Tells whether a source belongs to the tests alone.</summary>
    /// <param name="file">The source.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool IsForTests(SourceIdentity file) => isForTests(file);

    /// <summary>Finds a place.</summary>
    /// <param name="document">One of its sources, or null.</param>
    /// <param name="declaration">The name of a declaration, or null.</param>
    /// <returns>The place; or why it is none, by the rules of an edit's place (<see cref="DeclarationPlaces"/>).</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(SourceIdentity? document, string? declaration)
    {
        SourceIdentity[] searched = document is { } only ? [only] : files;
        if (declaration is null)
        {
            return (null, new(this, Array.ConvertAll(searched, this.places.List), document, null));
        }

        var (failure, one) = this.places.Find(0, declaration, document ?? input, searched);
        return failure is null ? (null, new(this, [one!.In], one.In.File, one)) : (failure with { Name = declaration }, null);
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
    /// <returns>The entry.</returns>
    internal OutlineEntry EntryOf(DeclarationPlaces.Listing source) => new(source.File.Value)
    {
        Declarations = source.Written is null ? null : source.Items.Count(static x => x.Depth == 0),
        Unread = source.Written is not null ? null : stateOf(source.File)?.Content is null ? UnreadReason.NotRead : UnreadReason.NotUtf8,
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
        var (name, inDocument) = this.places.NameOf(one, files);
        string[] comment = written.Comment.Length == 0 || detail == OutlineDetail.Minimal ? [] : [.. TextEdits.Lines(Cut(written.Comment)).Select(static x => x.TrimStart()[3..]).Select(static x => x is [' ', ..] ? x[1..] : x)];
        var (shown, left) = comment is [] ? (null, 0) : detail == OutlineDetail.Full ? TextEdits.FirstLines(string.Join('\n', comment), int.MaxValue, MaximumComment, 0) : (comment[0], comment.Length - 1);
        var (signature, first) = (Written(SourceSpan.FromBounds(written.Header, written.SignatureEnd)).Split('\n'), written.Guessed || written.Introducer is TokenKind.Let or TokenKind.Var);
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
                ModifierKind.NoModifier => written.Introducer == TokenKind.RootGroup ? null : "private",
                null => one.Depth == 0 && written.Introducer == TokenKind.Func ? "document-local" : null,
                { } word => Cut(SourceSpan.FromBounds(written.Header, written.Name.Start)).Contains(word.ToText(), StringComparison.Ordinal) ? null : word.ToText(),
            },
            Premise = one.Premise is { } premise ? DiagnosticText.Bound(Written(SourceSpan.FromBounds(premise.Start, premise.End)), MaximumClause).Text : null,
            Inside = closed && one.Inside != 0 ? one.Inside : null,
            NoInit = written.Introducer == TokenKind.Struct && (!closed || one.Inside == 0) && !one.In.Items.Exists(x => x.Outer == one && x.Name == "init") ? true : null,
            Excluded = this.ExcludedOf(one.In)?.At(written.Header) is { } part ? Of(text, part) : null,
            Guessed = written.Guessed ? true : null,
            Comment = shown?.TrimEnd('\n'),
            CommentLinesLeftOut = left == 0 ? null : left,
            Attributes = written.Attributes is [] ? null : Array.ConvertAll(written.Attributes, x => DiagnosticText.Bound(Written(x), MaximumClause).Text),
            Signature = first ? DiagnosticText.Bound(signature[0], MaximumClause).Text : string.Join('\n', signature),
            SignatureLinesLeftOut = first && signature.Length != 1 ? signature.Length - 1 : null,
            Clauses = written.Clauses is [] ? null : Array.ConvertAll(written.Clauses, x => DiagnosticText.Bound(Written(SourceSpan.FromBounds(x.Start, x.End)), MaximumClause).Text),
        };

        string Cut(SourceSpan span) => text.SourceText.Substring(span.Start, span.Length);

        // As it is written, each further line without the indentation of the line on which it begins.
        string Written(SourceSpan span)
        {
            var indent = text.GetLineSpan(text.GetPosition(span.Start).Line).IndexOfAnyExcept(' ');
            return string.Join('\n', TextEdits.Lines(Cut(span)).Select((x, i) => i == 0 ? x : x[Math.Min(indent, x.Length - x.TrimStart(' ').Length)..]));
        }
    }

    private static Exclusion Of(SourceDocument text, ExcludedPart part)
    {
        var written = string.Join(' ', text.SourceText.Substring(part.Directive.Start, part.Directive.Length).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return new(DiagnosticText.Bound(written is ['#', ..] ? written : "#if " + written).Text, text.GetPosition(part.Directive.Start).Line + 1, part.InError ? true : null);
    }

    private ExcludedCode? ExcludedOf(DeclarationPlaces.Listing source) => conditions is null ? null : stateOf(source.File)!.Content!.Excluded(kimigayo, conditions);
}

/// <summary>What the texts of a project say on one state.</summary>
/// <param name="kimigayo">The silent compiler service.</param>
/// <param name="snapshot">The state.</param>
/// <param name="sources">The project's own sources.</param>
/// <param name="conditions">The values of the project's Conditions, or null (<see cref="WrittenModule"/>).</param>
internal sealed class WrittenProject(Kimigayo kimigayo, Snapshot snapshot, EditableSources sources, IReadOnlyDictionary<string, BasicValue>? conditions)
{
    /// <summary>Gets why no source of the project is known; null where they are.</summary>
    public EditReason? Unknown => sources.None;

    /// <summary>Gets the module of the project's own sources.</summary>
    public WrittenModule Own { get; } = new(kimigayo, snapshot.Input, sources.All(), snapshot.StateOf, sources.IsForTests, conditions);

    /// <summary>Tells whether a name begins with that of a module other than the project: the library's, or the reference name of a dependency.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool NamesAnotherModule(string name) => sources.IsModule(name.Split('.', 2)[0].Trim());

    /// <summary>Finds a place.</summary>
    /// <param name="document">The source that the client names, or null.</param>
    /// <param name="declaration">The declaration that it names, or null.</param>
    /// <returns>The place; or why it is none.</returns>
    public (EditFailure? Failure, WrittenPlace? Place) Find(SourceIdentity? document, string? declaration)
    {
        if (document is not { } named)
        {
            return this.Own.Find(null, declaration);
        }

        var reason = sources.Seek(named, out var file) ?? snapshot.StateOf(file) switch
        {
            { Absent: true, Established: true } => EditReason.NotThere,
            { Content: { } content } => PathChange.TextOf(content) is null ? EditReason.NotUtf8 : null,
            _ => EditReason.NotRead,
        };
        return reason is null ? this.Own.Find(file, declaration) : (new(0, reason.Value, file), null);
    }
}
