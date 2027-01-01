// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // A failure and what carries it are one unit.

namespace Kimi.Mcp;

/// <summary>Why a call does nothing.</summary>
internal enum TryFailureKind : byte
{
    InvalidRequest,
    NoLongerKept,
    TooLarge,
    PlaceNotDecided,
    Conflict,
    InvalidChangeSet,
    UnsupportedCapability,
}

/// <summary>What is wrong with an invalid request. The last four are those of <c>apply</c>. NeverStood: the disk was never the state from which the candidate is to be written,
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
internal sealed record FailureWords(string Nothing, string Kept);

/// <summary>The answer of a call that does nothing; the schema of each tool's output describes the members that it can have.</summary>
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

    public AnswerList<string>? Projects { get; init; }

    public LookedBelow? LookedBelow { get; init; }

    public AnswerList<FailedEdit>? Edits { get; init; }

    /// <summary>Gets the documents that an apply would have to name.</summary>
    public ApplyDocuments? Documents { get; init; }

    public TryArguments? Next { get; init; }
}

internal readonly record struct PlaceItem(Place At, DiagnosticExcerptLine Excerpt);

/// <summary>An edit that cannot be made, by its number in the proposal, and the proposal's where the call has several.</summary>
internal sealed record FailedEdit(int? Proposal, int Edit, TryFailureKind Failure, EditReason Reason, string File, string Message, Place? Searched, AnswerList<PlaceItem>? Places)
{
    /// <summary>Forms the entry of a failure.</summary>
    /// <param name="x">The failure.</param>
    /// <param name="folder">The project's folder.</param>
    /// <param name="number">The number of the state that is edited.</param>
    /// <param name="proposal">The number of the proposal; null for the only one.</param>
    /// <returns>The entry.</returns>
    public static FailedEdit Create(EditFailure x, string folder, string number, int? proposal)
    {
        var file = DiagnosticText.Bound(TryAnswer.Name(x.File.Value, folder), DiagnosticLimits.NoteLength).Text;
        return new(
            proposal,
            x.Edit,
            x.Reason switch { <= EditReason.SeveralPlaces => TryFailureKind.PlaceNotDecided, <= EditReason.NotRead => TryFailureKind.Conflict, _ => TryFailureKind.InvalidChangeSet },
            x.Reason,
            file,
            Sentence(x, file, SourceIdentity.Spelling(folder), number),
            x.Searched is { } range ? Place.Of(file, range) : null,
            x.Found == 0 ? null : new(x.Found, Array.ConvertAll(x.Places!, y => new PlaceItem(Place.Of(file, y.Range), y.Line))));
    }

    private static string Sentence(EditFailure x, string file, string folder, string number) => x.Reason switch
    {
        EditReason.NoPlace => $"In state {number} {file} does not have this quotation. It must stand there character by character, blanks too; only the kinds of line ends count as one. No similar place was looked for.",
        EditReason.SeveralPlaces => Invariant($"{file} has this quotation {x.Found} times, and it must stand there exactly once. Quote more of the text around the place that you mean."),
        EditReason.AlreadyThere => $"{file} is there already. \"create\" makes a new document; to replace this one whole send \"content\".",
        EditReason.NotThere => $"{file} is not there. \"create\" makes a new document.",
        EditReason.AnotherState => $"{file} is another in this state than the change was made from.",
        EditReason.NotRead => $"{file} could not be read in this state, so what stands there is not known. \"content\" gives it a whole new text.",
        EditReason.ProjectNotLoaded => "The project does not load in this state, so which files are its sources is not known. Mend it on the disk, then call try without \"base\".",
        EditReason.ConfigurationRefused => "The configuration of the project is refused in this state, so its sources were not read. Mend it on the disk, then call try without \"base\".",
        EditReason.ProjectOrLockFile => $"{file} is no source, and only sources are edited here. Change it on the disk, then call try without \"base\".",
        EditReason.DependencyFile => $"{file} belongs to a dependency or to the library, not to this project, so it is only read here.",
        EditReason.OutsideTheProject => $"{file} lies outside the project's folder.",
        EditReason.NoSource => $"{file} is no source of this project. Its sources are the .kimi files that lie directly in its folder, and what TestSources lists. Documents are named from {folder}.",
        EditReason.SecondFileOfALoneSource => $"{file} is no source here: a lone .kimi is the only source of its project.",
        EditReason.BehindALink => $"{file} is a link or lies behind one, so the file itself is elsewhere; it is not edited here.",
        EditReason.DiskNotAsked => $"The disk could not be asked whether {file} lies behind a link, so it is not edited.",
        EditReason.NoFileName => $"No file on this machine can have the name {file}.",
        EditReason.NotUtf8 => $"{file} is no UTF-8 text in this state, so no part of it can be edited. \"content\" gives it a whole new text.",
        EditReason.SplitCharacter => $"The edit of {file} would divide a character that is two UTF-16 units.",
        EditReason.Overlap => Invariant($"Its place in {file} overlaps that of edit {x.Other}. All places are those of the base: quote once what both change, or make one of them and edit its candidate."),
        EditReason.EditedTwice => Invariant($"Edit {x.Other} changes {file}, too, and one of the two changes it as a whole: send one edit for it."),
        EditReason.NotReadThere => $"{file} could not be read in the state that \"as\" names.",
        _ => $"The state that \"as\" names does not tell whether {file} was there.",
    };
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
