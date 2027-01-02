// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // A failure and what carries it are one unit.

namespace Kimi.Mcp;

/// <summary>Why a call gives nothing.</summary>
internal enum TryFailureKind : byte
{
    InvalidRequest,
    NoLongerKept,
    TooLarge,
    PlaceNotDecided,
    Conflict,
    InvalidChangeSet,
    UnsupportedCapability,
    OutcomeUnknown,
    HeldByEditor,
}

/// <summary>What is wrong with an invalid request. The last four are those of <c>apply</c>, and OtherDocuments of <c>run</c>, too. NeverStood: the disk was never the state from which the candidate is to be written,
/// as far as the client knows. NotMadeFromIt: the candidate does not come from that state by the client's edits. OtherDocuments: others differ between the two than the
/// request names. NoSuchAnswer: no answer had the number.</summary>
internal enum RefusalReason : byte
{
    UnknownArgument,
    BadArgument,
    NoProject,
    SeveralProjects,
    UnknownTarget,
    TargetNeeded,
    AmbiguousBase,
    StartWithoutBase,
    StartPastTheEnd,
    EditsWithoutBase,
    EditsWithStart,
    RepairOfAnotherCheck,
    NoSuchRepair,
    NeverStood,
    NotMadeFromIt,
    OtherDocuments,
    NoSuchAnswer,
}

/// <summary>What the text of a failure says for its tool.</summary>
/// <param name="Nothing">What was not done.</param>
/// <param name="Kept">What to do where a state is not kept.</param>
/// <param name="First">The words before the failure.</param>
internal sealed record FailureWords(string Nothing, string Kept, string First = "FAILED, ");

/// <summary>The answer of a call that gives nothing; the output schema of each tool describes the members that it can have.</summary>
internal sealed record TryFailure(TryFailureKind Failure, string Message, RefusalReason? Reason = null, string? Argument = null)
{
    /// <summary>Initializes a new instance of the <see cref="TryFailure"/> class for edits that cannot be made; the first one names the failure of the call.</summary>
    /// <param name="failed">The failed edits.</param>
    /// <param name="proposals">How many edits each proposal of the call has.</param>
    /// <param name="number">The number of the state that they edit.</param>
    public TryFailure(FailedEdit[] failed, int[] proposals, string number)
        : this(failed[0].Failure, Invariant($"{failed.Length} of {proposals.Sum()} edits cannot be made on state {number}, so none was.{(proposals.Length == 1 ? string.Empty : " Each proposal is made on that state by itself, without the edits of the others.")}"), null, "edits")
    {
        this.Edits = new(failed.Length, failed);
    }

    public string[]? Targets { get; init; }

    public StateName[]? States { get; init; }

    public StateName[]? Released { get; init; }

    public AnswerList<string>? Projects { get; init; }

    public LookedBelow? LookedBelow { get; init; }

    public AnswerList<FailedEdit>? Edits { get; init; }

    /// <summary>Gets the number of the answer, where the call is remembered though it failed.</summary>
    public int? Answer { get; init; }

    /// <summary>Gets what the open editors have beside the files, where these were read: what is missed may stand there.</summary>
    public EditorView? Editor { get; init; }

    /// <summary>Gets why a place that is asked about is none: an edit's failure, without an edit.</summary>
    public FailedEdit? Place { get; init; }

    /// <summary>Gets the documents that an apply would have to name.</summary>
    public ApplyDocuments? Documents { get; init; }

    public ToolRequest? Next { get; init; }
}

/// <summary>A place that an edit may mean.</summary>
/// <param name="At">The place.</param>
/// <param name="Excerpt">The line on which it begins.</param>
/// <param name="Document">Of a declaration, the document without which <paramref name="Declaration"/> does not mean it alone; null where it does.</param>
/// <param name="Declaration">The shortest name of the declaration that decides; null where none does.</param>
internal readonly record struct PlaceItem(Place At, DiagnosticExcerptLine Excerpt, string? Document = null, string? Declaration = null);

/// <summary>A searched document that could not be read whole.</summary>
/// <param name="File">The document.</param>
/// <param name="Unread">How many of its declarations have no name that could be read; null where it is no text that could be read.</param>
internal readonly record struct GapItem(string File, int? Unread);

/// <summary>An edit that cannot be made, by its number in the proposal, and the proposal's where the call has several; or a place that is none, without a number.</summary>
internal sealed record FailedEdit(int? Proposal, int? Edit, TryFailureKind Failure, EditReason Reason, string File, string Message, Place? Searched, AnswerList<PlaceItem>? Places, string[]? Parts, AnswerList<GapItem>? Gaps)
{
    /// <summary>Forms the entry of a failure.</summary>
    /// <param name="x">The failure.</param>
    /// <param name="project">The project.</param>
    /// <param name="number">The number of the state that is edited or looked at; null for none.</param>
    /// <param name="proposal">The number of the proposal; null for the only one.</param>
    /// <returns>The entry.</returns>
    public static FailedEdit Create(EditFailure x, SourceIdentity project, string? number, int? proposal)
    {
        var folder = Path.GetDirectoryName(project.Value)!;
        var file = x.Module is { } module && x.File == project ? module : Name(x.File);

        // The client's own words, which may be long; the text in which a quotation was looked for, and the documents in which a name was.
        var name = DiagnosticText.Bound(x.Name ?? string.Empty).Text;
        var text = x.Name is null ? file : $"{file}, in the part of {name} that was searched,";
        var searched = x.Search is { } search && x.File == project ? $"the {AnswerText.Number(search.Files, "source")} of {file}" : file;
        return new(
            proposal,
            x.Edit == 0 ? null : x.Edit,
            x.Reason switch { <= EditReason.PartNotThere => TryFailureKind.PlaceNotDecided, <= EditReason.NotRead => TryFailureKind.Conflict, _ => TryFailureKind.InvalidChangeSet },
            x.Reason,
            file,
            Sentence(x, file, SourceIdentity.Spelling(folder), number, name, text, searched),
            x.Searched is { } range ? Place.Of(file, range) : null,
            x.Found == 0 ? null : new(x.Found, Array.ConvertAll(x.Places!, y => new PlaceItem(Place.Of(Name(y.File), y.Range), y.Line, y is { Name: not null, InDocument: true } ? Name(y.File) : null, y.Name))),
            x.Parts is null ? null : Array.ConvertAll(x.Parts, static y => WrittenEdit.Parts[(int)y]),
            x is { Reason: EditReason.NoDeclaration, Search.Gaps: { Length: > 0 } gaps } ? AnswerList<GapItem>.Of(gaps.Select(y => new GapItem(Name(y.File), y.Unread))) : null);

        string Name(SourceIdentity document) => DiagnosticText.Bound(TryAnswer.Name(document.Value, folder), DiagnosticLimits.NoteLength).Text;
    }

    // What stands last in a name, without its lists, which may stand in one another.
    private static string LastName(string name) => Regex.Replace(name, @"\s*(?:<(?:->|[^<>])*>|\([^()]*\))", string.Empty) is var bare && bare.Length != name.Length ? LastName(bare) : name.Split('.')[^1];

    private static string Sentence(EditFailure x, string file, string folder, string? number, string name, string text, string searched) => x.Reason switch
    {
        EditReason.NoPlace => $"{(number is null ? string.Empty : $"In state {number} ")}{text} does not have this quotation. It must stand there character by character, blanks too; only the kinds of line ends count as one. No similar place was looked for.",
        EditReason.SeveralPlaces => Invariant($"{text} has this quotation {x.Found} times, and it must stand there exactly once. Quote more of the text around the place that you mean."),
        EditReason.NoDeclaration when name == x.Module => $"{name} is a module: call look with {{\"place\":{{\"module\":{McpProtocol.Json(name)}}}}} for what it declares.",
        EditReason.NoDeclaration => $"No declaration {name} {(x.Search!.Gaps.Length == 0 ? "stands" : "could be read")} in {searched}. {(x.Search.Gaps.Length == 0 ? string.Empty : $"That does not say that there is none: {AnswerText.Number(x.Search.Gaps.Length, "source")} could not be read whole. ")}A name begins at the outermost declaration, as in Group.Type.member. Similar names were not searched: call look with {{\"name\":{McpProtocol.Json(LastName(name))}{(x.Module is null ? string.Empty : $",\"place\":{{\"module\":{McpProtocol.Json(x.Module)}}}")}}} to find Names in {x.Module ?? "the project, the library and the dependencies"}.",
        EditReason.SeveralDeclarations => Invariant($"{x.Found} declarations in {searched} have{(x.Search!.Gaps.Length == 0 ? string.Empty : ", or may have,")} the name {name}. Send the name behind the place that you mean; where there is none, quote its text."),
        EditReason.GivenByTheLanguage => $"No text declares {name}: the language gives it, as {x.Given}. The outline of its Type says so.",
        EditReason.ModuleNotRead => $"What {name} declares is not known in this state, since a check does not get as far as its sources. Call try, which says why.",
        EditReason.StartShared => $"Something else stands in front of {name} on its first line, so it has no whole lines of its own.{Others(x, file)}",
        EditReason.EndUnsure => $"Where {name} ends is not sure: the line shown, or what stands at its end, may be part of it or not.{Others(x, file)}",
        EditReason.PartGuessed => $"The header of {name} has a syntax error, so where its signature ends and its body begins is a guess.{Others(x, file)}",
        EditReason.PartNotThere => $"{name} does not have this part: \"body\" needs a body{(x.Edit == 0 ? string.Empty : ", and \"end\" one that stands on lines of its own")}.{Others(x, file)}",
        EditReason.AlreadyThere => $"{file} is there already. \"create\" makes a new document; to replace this one whole send \"content\".",
        EditReason.NotThere => $"{file} is not there. \"create\" makes a new document.",
        EditReason.AnotherState => $"{file} is another in this state than the change was made from.",
        EditReason.NotRead => $"{file} could not be read in this state, so what stands there is not known. \"content\" gives it a whole new text.",
        EditReason.ProjectNotLoaded => "The project does not load in this state, so which files are its sources is not known. Mend it on the disk, then call try without \"base\".",
        EditReason.ConfigurationRefused => "The configuration of the project is refused in this state, so its sources were not read. Mend it on the disk, then call try without \"base\".",
        EditReason.ProjectOrLockFile => $"{file} is no source, and only sources are edited here. Change it on the disk, then call try without \"base\".",
        EditReason.DependencyFile when x.Search is not null => $"{name} is of a dependency or of the library, not of {file}, so it is only read here.",
        EditReason.DependencyFile => $"{file} belongs to a dependency or to the library, not to this project, so it is only read here.",
        EditReason.OutsideTheProject => $"{file} lies outside the project's folder.",
        EditReason.NoSource => $"{file} is no source of this project. Its sources are the .kimi files that lie directly in its folder, and what TestSources lists. Documents are named from {folder}.",
        EditReason.SecondFileOfALoneSource => $"{file} is no source here: a lone .kimi is the only source of its project.",
        EditReason.BehindALink => $"{file} is a link or lies behind one, so the file itself is elsewhere; it is not edited here.",
        EditReason.DiskNotAsked => $"The disk could not be asked whether {file} lies behind a link, so it is not edited.",
        EditReason.NoFileName => $"No file on this machine can have the name {file}.",
        EditReason.NotUtf8 => $"{file} is no UTF-8 text in this state, so no part of it can be edited. \"content\" gives it a whole new text.",
        EditReason.SplitCharacter => $"The edit of {file} would divide a character that is two UTF-16 units.",
        EditReason.Overlap => Invariant($"Its place in {file} overlaps that of edit {x.Other}. All places are those of the base: send one edit for what both change, or make one of them and edit its candidate."),
        EditReason.EditedTwice => Invariant($"Edit {x.Other} changes {file}, too, and one of the two changes it as a whole: send one edit for it."),
        EditReason.NotReadThere => $"{file} could not be read in the state that \"as\" names.",
        _ => $"The state that \"as\" names does not tell whether {file} was there.",
    };

    // What of a declaration can be used in place of the part that was asked for, and the way to its text without it: an edit knows the text and quotes it, a question does not.
    private static string Others(EditFailure x, string file)
    {
        var other = x.Edit != 0 ? "quote the text that you mean, without \"declaration\"" : $"ask for the text of its document: {{\"want\":\"text\",\"place\":{{\"document\":{McpProtocol.Json(file)}}}}}";
        return Array.ConvertAll(x.Parts!, static y => $"\"{WrittenEdit.Parts[(int)y]}\"") is [.. var first, var last] ? $" Its {string.Join(", ", first)}{(first.Length == 0 ? string.Empty : " and ")}{last} can be used; else {other}." : $" {char.ToUpperInvariant(other[0])}{other[1..]}.";
    }
}

/// <summary>Ends a call with a failure.</summary>
/// <param name="failure">The failure.</param>
internal sealed class TryException(TryFailure failure) : Exception(failure.Message)
{
    /// <summary>Gets the failure.</summary>
    public TryFailure Failure { get; } = failure;

    /// <summary>Refuses an invalid request.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="argument">The argument.</param>
    /// <param name="message">The message, bounded here, since it may hold the client's words.</param>
    /// <param name="more">Adds what the client can choose from.</param>
    /// <returns>The exception.</returns>
    public static TryException Refuse(RefusalReason reason, string argument, string message, Func<TryFailure, TryFailure>? more = null)
    {
        var failure = new TryFailure(TryFailureKind.InvalidRequest, DiagnosticText.Bound(message, 2_000).Text, reason, DiagnosticText.Bound(argument).Text);
        return new(more is null ? failure : more(failure));
    }
}
