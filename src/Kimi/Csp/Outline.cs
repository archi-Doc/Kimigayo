// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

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

/// <summary>An entry of an outline: a source, or one of its declarations with all that a text says of its contract, each member as
/// <c>look.output.schema.json</c> describes it. What is null is not there, or is not told.</summary>
/// <param name="File">The source.</param>
internal sealed record OutlineEntry(string File)
{
    public int? Declarations { get; init; }

    public UnreadReason? Unread { get; init; }

    public bool? SyntaxErrors { get; init; }

    public bool? ForTests { get; init; }

    public int? Line { get; init; }

    public int? EndLine { get; init; }

    public string? Document { get; init; }

    public string? Declaration { get; init; }

    public string? Path { get; init; }

    /// <summary>Gets its access where the signature does not show it: <c>private</c>, the default (SPEC 9.4.1), or <c>document-local</c>, as a function at the root is
    /// (SPEC 6.1.1); or the word, where it stands before an Attribute. Null where the signature shows it, for a <c>rootgroup</c>, which has an access only by a word, and for a Case, a
    /// requirement and what else has the access of something other.</summary>
    public string? Access { get; init; }

    /// <summary>Gets the head of the block in which it stands, as written, without which it does not hold (SPEC 8.8.1).</summary>
    public string? Premise { get; init; }

    public int? Inside { get; init; }

    public bool? NoInit { get; init; }

    /// <summary>Gets the members that no text declares, since the language gives them to this Type, each with its Type (SPEC 4.7, 4.9.5).</summary>
    public string[]? Given { get; init; }

    public Exclusion? Excluded { get; init; }

    public bool? Guessed { get; init; }

    public string? Comment { get; init; }

    public int? CommentLinesLeftOut { get; init; }

    public string[]? Attributes { get; init; }

    /// <summary>Gets what stands before its body; of a variable the first line, since an initializer may have many, and of a guessed header, which may take a body in braces in.</summary>
    public string? Signature { get; init; }

    public int? SignatureLinesLeftOut { get; init; }

    /// <summary>Gets the lines of its body that say what its use may rely on, in the order of the text: Constraints, Origin clauses, effect bounds, conditional conformances,
    /// and the headers of its accessors.</summary>
    public string[]? Clauses { get; init; }
}

/// <summary>A place that a client asks about.</summary>
/// <param name="Module">The module in which it lies.</param>
/// <param name="In">The sources: all of them, or the one of the place.</param>
/// <param name="Document">The source that the place is or in which it lies; null for the module.</param>
/// <param name="Declaration">The declaration that the place is; null for the module or a source.</param>
internal sealed record WrittenPlace(WrittenModule Module, DeclarationPlaces.Listing[] In, SourceIdentity? Document, DeclarationPlaces.Named? Declaration)
{
    /// <summary>Gets a value indicating whether the place holds declarations, as the project, a source and a container do, so that one who names it asks for these first.</summary>
    public bool IsOutlined => this.Declaration is null or { IsContainer: true };

    /// <summary>Gets the name with which the client asked, where the project has no such declaration and the library's was taken.</summary>
    public string? Asked { get; init; }
}

/// <summary>Whole lines of a source.</summary>
/// <param name="Line">The first line, counted from 1.</param>
/// <param name="Lines">The lines without their ends.</param>
/// <param name="Excluded">What of the text around them directives exclude, as far as it meets these lines.</param>
internal sealed record WrittenText(int Line, string[] Lines, ExcludedLines[] Excluded);

/// <summary>The declarations of a place, by level or by Name. Each entry is formed when it is asked for, since an answer shows few of many.</summary>
internal sealed class Outline
{
    private readonly WrittenModule module;
    private readonly OutlineDetail detail;
    private readonly List<(DeclarationPlaces.Listing In, DeclarationPlaces.Named? One)> rows = [];
    private readonly int closed; // How deep the declarations stand of which what is inside is not listed.

    /// <summary>Initializes a new instance of the <see cref="Outline"/> class.</summary>
    /// <param name="place">The place.</param>
    /// <param name="detail">How much it tells. Except in full it has the outermost declarations of the project, those of a source with their members, and those in a container; of another module those alone that the project's code can reach.</param>
    /// <param name="name">A part of a Name: then it has the declarations of every level whose Name holds this, and those to which the language gives such a member.</param>
    public Outline(WrittenPlace place, OutlineDetail detail, string? name)
    {
        (this.module, this.detail) = (place.Module, detail);
        var levels = detail == OutlineDetail.Full ? int.MaxValue : place.Document is null ? 1 : place.Declaration is null ? 2 : place.Declaration.Depth + 2;
        this.closed = name is null ? levels - 1 : 0;
        foreach (var source in place.In)
        {
            var items = source.Items.FindAll(x => place.Declaration?.Holds(x) != false);
            this.Searched += items.Count;
            if (place.Document is null && name is null && this.module.Name is null)
            {
                this.rows.Add((source, null));
            }

            var meant = items.FindAll(x => name is null || x.Name.Contains(name, StringComparison.Ordinal) || this.module.GivenTo(x).Any(y => y.Name.Contains(name, StringComparison.Ordinal)));
            var reached = meant.FindAll(x => x == place.Declaration || this.module.Reaches(x));
            this.OutOfReach += meant.Count - reached.Count;
            this.rows.AddRange(reached.Where(x => name is not null || x.Depth < levels).Select(x => (source, (DeclarationPlaces.Named?)x)));
        }
    }

    /// <summary>Gets how many entries there are.</summary>
    public int Count => this.rows.Count;

    /// <summary>Gets how many declarations the place has at every level, as far as they could be read.</summary>
    public int Searched { get; }

    /// <summary>Gets how many of them, or of those with the Name, have no entry, since the code of the module in which they stand alone can use them.</summary>
    public int OutOfReach { get; }

    /// <summary>Forms an entry.</summary>
    /// <param name="index">Its index.</param>
    public OutlineEntry this[int index] => this.rows[index] is var (source, one) && one is null ? this.module.EntryOf(source) : this.module.EntryOf(one!, this.detail, one!.Depth >= this.closed);
}
