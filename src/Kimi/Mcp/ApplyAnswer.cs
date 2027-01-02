// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The answer and its parts are one vocabulary.

namespace Kimi.Mcp;

/// <summary>What an apply came to, where it is no failure. Applied: every document was given the candidate's state or had it, and not all had it. AlreadyApplied: all had it.
/// PartlyApplied: something was written, but not all, or not surely. NothingWritten: the host failed before anything was.</summary>
internal enum ApplyOutcome : byte
{
    Applied,
    AlreadyApplied,
    PartlyApplied,
    NothingWritten,
}

/// <summary>What became of a document. Done: written, made or deleted. Already: it had the candidate's state. InPlace: it has it, but the host reported a failure. NotReached:
/// the writing did not come to it. Missing: no file has its name, and its text lies under another. Conflict: it stands otherwise than the request says. An answer lists its
/// documents in the order of these members.</summary>
internal enum DocumentOutcome : byte
{
    Conflict,
    Missing,
    NotKnown,
    NotDone,
    InPlace,
    NotReached,
    Done,
    Already,
}

/// <summary>A document of an apply.</summary>
/// <param name="File">The document.</param>
/// <param name="Change">What was to become of it: Created, Edited or Deleted.</param>
/// <param name="Outcome">What did.</param>
/// <param name="Why">Why it is not simply done.</param>
/// <param name="Kept">The files of the writer's that are still there.</param>
internal sealed record DocumentItem(string File, DocumentChange Change, DocumentOutcome Outcome, string? Why = null, string[]? Kept = null);

/// <summary>A unit for which the candidate was checked.</summary>
internal readonly record struct CheckedUnit(string? Target, bool Debug, UnitVerdict Unit);

/// <summary>A candidate that was made from the one applied, with the request by which it is written now, or why there is none.</summary>
internal sealed record CandidateItem(string Candidate, ApplyArguments? Apply, string? NoApply);

/// <summary>The answer of <c>apply</c> where it was neither refused nor kept from writing by what the files are: what it did, or the conflict that kept it from writing; and
/// how the files stand now. <c>apply.output.schema.json</c> describes its members. A member that is null is left out.</summary>
internal sealed record ApplyAnswer
{
    public ApplyOutcome? Applied { get; init; }

    public TryFailureKind? Failure { get; init; }

    /// <summary>Gets the first line: what was done, and whether the files are the candidate now.</summary>
    public required string Message { get; init; }

    public int? Answer { get; init; }

    public CheckedState? State { get; init; }

    public required string Project { get; init; }

    public required string Candidate { get; init; }

    public StateName[]? Released { get; init; }

    public required AnswerList<DocumentItem> Documents { get; init; }

    public AnswerList<EditedItem>? Standing { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    public AnswerList<CheckedUnit>? Checked { get; init; }

    public AnswerList<NotCheckedItem>? NotChecked { get; init; }

    public AnswerList<CandidateItem>? Candidates { get; init; }

    /// <summary>Gets what holds of the same request, sent again.</summary>
    public string? Again { get; init; }

    /// <summary>Gets the request that goes on: a check of the files as they are now, or of edits made on them.</summary>
    public TryArguments? Try { get; init; }

    /// <summary>Forms the whole answer.</summary>
    /// <param name="asked">The arguments.</param>
    /// <param name="call">What the apply did; not refused.</param>
    /// <param name="after">What the answer tells besides; null where that could not be found, and then the answer says only what was done.</param>
    /// <param name="client">What the client's tools remember, without this answer.</param>
    /// <returns>The answer.</returns>
    public static ApplyAnswer Create(ApplyArguments asked, ApplyCall call, ApplySequel? after, ClientStates client)
    {
        var (project, done, folder) = (call.Candidate.Project, call.Done!, Path.GetDirectoryName(call.Candidate.Project.Input.Value)!);
        var held = after?.Held ?? client.Held;
        var (from, candidate) = (held.Number(project, call.From.Id), held.Number(project, call.Candidate.Id));
        var outcome = done.Documents.Any(static x => x.Written) ? done.Whole ? ApplyOutcome.Applied : ApplyOutcome.PartlyApplied :
            done.Documents.All(static x => x.Decision == ApplyDecision.Already) ? ApplyOutcome.AlreadyApplied :
            done.Documents.Any(static x => x.Hinders) ? default(ApplyOutcome?) : ApplyOutcome.NothingWritten;
        DocumentItem[] documents = [.. done.Documents.Select(Item).OrderBy(static x => x.Outcome).ThenBy(static x => x.Why is null)];
        DocumentItem[] conflicts = [.. documents.Where(static x => x.Outcome == DocumentOutcome.Conflict)];
        TryAnswer[] checks = [.. call.Candidate.Begun.Values];
        var standing = after?.Standing is { } state ? held.Number(project, state.Id) : null;
        var left = done.Standing is null || done.Whole ? [] : ApplyPlan.Decide(call.From.Snapshot, call.Candidate.Snapshot, done.Standing.StateOf, x => client.Known.StateOf(x, asked.Answer)).Documents;
        var passes = Array.TrueForAll(left, static x => x.Decision != ApplyDecision.Conflict);
        EditedItem[] stands = after is null || outcome is not null ? [] : [.. done.Documents.Where(static x => x.Hinders).SelectMany(Stands)];
        return new()
        {
            Applied = outcome,
            Failure = outcome is null ? TryFailureKind.Conflict : null,
            Message = outcome switch
            {
                null => $"CONFLICT, nothing was written: {Sentences(conflicts)}{Others(documents.Length - conflicts.Length)}",
                ApplyOutcome.Applied => $"APPLIED: {Counts()}. {Folder()}",
                ApplyOutcome.AlreadyApplied => $"ALREADY APPLIED: nothing was written. {Folder()}",
                ApplyOutcome.NothingWritten => $"NOTHING WRITTEN: {string.Join("; ", documents.Where(static x => x.Outcome == DocumentOutcome.NotDone).Select(static x => $"{x.File} could not be {AnswerText.Done(x.Change)}: {x.Why}"))}.{(done.Standing is null ? " " + Folder() : string.Empty)}",
                _ => $"{Partly()} {Folder()}",
            },
            Answer = after?.Number,
            State = after?.Standing is { } now ? ClientStates.Describe(now, held, EditorView.Of(call.Editors!, now.Snapshot, done.Documents.Where(static x => x.Written).Select(static x => x.File)), null) : null,
            Project = SourceIdentity.Spelling(project.Input.Value),
            Candidate = candidate,
            Released = after?.Released is { Length: > 0 } gone ? held.Names(gone) : null,
            Documents = AnswerList<DocumentItem>.Of(outcome is null ? conflicts : documents),
            Standing = stands is [] ? null : AnswerList<EditedItem>.Of(stands),
            Changed = after?.Changed is { } changed ? ChangedItem.Of(changed, folder) : null,
            Checked = after is null || outcome is null ? null : AnswerList<CheckedUnit>.Of(checks.SelectMany(static x => x.Units.Select(y => new CheckedUnit(x.Target, x.Debug == true, y))).Distinct()),
            NotChecked = after is null || outcome is null || checks.Length == 0 ? null : AnswerList<NotCheckedItem>.Of(checks.Select(static x => x.NotChecked!.Items!).Aggregate(static (x, y) => [.. x.Intersect(y)])),
            Candidates = after?.Next is { Length: > 0 } next ? AnswerList<CandidateItem>.Of(next.Select(x => (Number: held.Number(project, x.Candidate.Id), x.Ready)).Select(static x => (x.Number, Ready: x.Ready.For(x.Number))).Select(static x => new CandidateItem(x.Number, x.Ready.Request, x.Ready.None))) : null,
            Again = Array.TrueForAll(left, static x => x.Decision == ApplyDecision.Already) ? null : passes ? $"The same request, sent again, writes {(outcome == ApplyOutcome.PartlyApplied ? "what is left" : "them")}." :
                after is { Number: var number } && Array.TrueForAll(left, static x => x.Standing is { } y && (y.SameDocument(x.Before) || y.SameDocument(x.After))) ? Invariant($"To write candidate {candidate} all the same, over what you were just told, the request needs \"answer\":{number}.") : null,
            Try = standing is null || done.Standing!.Id == call.Candidate.Id || (outcome is null && passes) ? null : new(SourceIdentity.Spelling(project.Input.Value), Base: outcome is null ? standing : null),
        };

        string Name(SourceIdentity file) => TryAnswer.Name(file.Value, folder);

        DocumentItem Item(AppliedDocument x)
        {
            var change = x.After?.Absent == true ? DocumentChange.Deleted : x.Before?.Absent == true ? DocumentChange.Created : DocumentChange.Edited;
            string[] kept = [.. x.Kept.Select(y => TryAnswer.Name(y, folder))];
            var (became, why) = x switch
            {
                _ when outcome is null && x.Hinders => (DocumentOutcome.Conflict, Conflict(x)),
                { Decision: ApplyDecision.Already } => (DocumentOutcome.Already, null),
                { Result: null } => (DocumentOutcome.NotReached, null),
                { Result: { Outcome: WriteOutcome.Missing, Moved: { } moved } } => (DocumentOutcome.Missing, $"its text {(x.Kept.Contains(moved) ? "is in" : "was moved to, and is gone from,")} {TryAnswer.Name(moved, folder)}"),
                { Result: { Outcome: WriteOutcome.NotKnown } lost } => (DocumentOutcome.NotKnown, Problem(lost)),
                { Result: { Outcome: WriteOutcome.Written, Problem: WriteProblem.None } } => (DocumentOutcome.Done, null),
                { Result: { Outcome: WriteOutcome.Written, Problem: WriteProblem.Changed } } => (DocumentOutcome.Done, "another program has changed it since"),
                { Result: { Outcome: WriteOutcome.Written } reported } => (DocumentOutcome.InPlace, Problem(reported)),
                { Result: { } result } => (DocumentOutcome.NotDone, Problem(result)),
            };
            return new(Name(x.File), change, became, why, kept is [] ? null : kept);
        }

        static string Problem(WriteResult result) => result switch
        {
            { Problem: WriteProblem.Changed } => "another program changed it",
            { Problem: WriteProblem.InUse } => "another program uses it",
            { Failure: { } failure } => "the system reported: " + Host(failure),
            _ => "it could not be read afterwards",
        };

        // What stands against the writing of a document, as a sentence about it.
        string Conflict(AppliedDocument x)
        {
            var (known, since) = (client.Known.StateOf(x.File), client.Known.NumberOf(x.File));
            return x switch
            {
                { Decision: ApplyDecision.Write, Result.Problem: WriteProblem.InUse } => "is used by another program",
                { Decision: ApplyDecision.Write } => "changed for a moment and is as before: send the request again",
                { Before: not { Established: true } } => $"could not be read in state {from}: make the candidate on a new base",
                { Standing: null } => "could not be looked at, since the project as it stands now does not say which files it has",
                { Standing.Established: false } => "could not be read now",
                { Standing: { } now } when now.SameDocument(x.Before) && !now.SameDocument(known) => $"{As(now, "state " + from, " again")}; you last knew it {(known is not null && Holder(x.File, known) is { } other ? "as in " + other : "otherwise")}",
                { Standing: { } now } when now.SameDocument(known) && since > asked.Answer => Invariant($"changed, and answer {since} told it, after answer {asked.Answer}, from which this request comes"),
                { Standing: { } now } => Holder(x.File, now) is { } other ? As(now, other, string.Empty) : now.Absent ? $"is gone, and neither state {from} nor candidate {candidate} has it so" : $"is neither what state {from} nor what candidate {candidate} has",
            };
        }

        static string As(InputState now, string where, string again) => now.Absent ? $"is gone{again}, as in {where}" : $"has the text of {where}{again}";

        // A state that the client can name already in which a document is as it is here.
        string? Holder(SourceIdentity file, InputState here)
            => here.SameDocument(call.Candidate.Snapshot.StateOf(file)) ? "candidate " + candidate :
                client.Held.States.FirstOrDefault(y => y.Project == project && here.SameDocument(y.Snapshot.StateOf(file))) is { } other ? "state " + held.Number(project, other.Id) : null;

        // How a document stands, against the state in which the client last knew it; where that is so, against the one from which it was to be written.
        IEnumerable<EditedItem> Stands(AppliedDocument x)
        {
            var known = client.Known.StateOf(x.File);
            var (before, since) = known is null || x.Standing?.SameDocument(known) == true ? (x.Before, from) : (known, null);
            return before is null || x.Standing is null || PathChange.Same(before, x.Standing) ? [] :
                EditedItem.Of(new([new(x.File, before, x.Standing, null)], []), folder).Select(y => y with { Change = y.Change == DocumentChange.ReplacedWhole ? DocumentChange.Edited : y.Change, Since = since });
        }

        string Counts()
        {
            var counts = documents.Where(static x => x.Outcome == DocumentOutcome.Done).CountBy(static x => x.Change).OrderBy(static x => x.Key == DocumentChange.Edited ? 0 : x.Key == DocumentChange.Created ? 1 : 2)
                .Select(static (x, i) => $"{(i == 0 ? AnswerText.Number(x.Value, "document") : Invariant($"{x.Value}"))} {AnswerText.Done(x.Key)}");
            var already = documents.Count(static x => x.Outcome == DocumentOutcome.Already);
            return string.Join(", ", counts) + (already == 0 ? string.Empty : Invariant($", {already} had what the candidate has"));
        }

        // What is missing stands before everything else.
        string Partly()
        {
            var plain = documents.Where(static x => x is { Outcome: DocumentOutcome.Done, Why: null }).ToArray();
            var others = documents.Where(static x => x is not { Outcome: DocumentOutcome.Done, Why: null } and not { Outcome: DocumentOutcome.Missing or DocumentOutcome.Already }).ToArray();
            IEnumerable<string> said = plain.Length > AnswerText.MaximumNames ? [Counts()] : plain.Select(AnswerText.About);
            if (others.Length != 0)
            {
                said = said.Append(string.Join("; ", others.Take(AnswerText.MaximumNames).Select(AnswerText.About)) + (others.Length > AnswerText.MaximumNames ? Invariant($"; and {others.Length - AnswerText.MaximumNames} more") : string.Empty));
            }

            return string.Concat(documents.Where(static x => x.Outcome == DocumentOutcome.Missing).Select(static x => $"{x.File} is {AnswerText.Of(x)}. ")) +
                (documents.Any(static x => x.Outcome is DocumentOutcome.Done or DocumentOutcome.InPlace or DocumentOutcome.NotKnown) ? $"PARTLY APPLIED: {string.Join(", ", said)}." : "Nothing else was written.");
        }

        static string Others(int count) => count == 0 ? string.Empty : count == 1 ? " The other one was not written either." : Invariant($" The {count} others were not written either.");

        static string Sentences(DocumentItem[] items) => string.Join(". ", items.Take(AnswerText.MaximumNames).Select(AnswerText.About)) + "." + (items.Length > AnswerText.MaximumNames ? Invariant($" And {items.Length - AnswerText.MaximumNames} more.") : string.Empty);

        // Whether the files are the candidate now, which is asked of the state that was read last, and only then what the candidate's checks said.
        string Folder()
        {
            if (done.Standing is not { } now)
            {
                return $"The files could not be read again ({(done.Failure is { } failure ? Host(failure) : "the answer failed")}), so whether they are candidate {candidate} is not known.";
            }

            if (now.Id == call.Candidate.Id)
            {
                return $"The files are candidate {candidate} now, {Verdict(checks)}.";
            }

            var others = now.Since(call.Candidate.Snapshot.States).OrderBy(static x => x.File.Value, StringComparer.Ordinal).ToArray();
            var differ = others.Where(static x => !PathChange.Same(x.Before, x.After)).ToLookup(static x => x.After.Established, x => Name(x.File));
            var what = string.Join("; ", new[] { Said(differ[true], "differs", "differ"), Said(differ[false], "could not be read", "could not be read") }.Where(static x => x.Length != 0));
            return $"But the files are NOT candidate {candidate}{(what.Length != 0 ? ": " + what : $", though no document has another text{Besides(now, others)}")}. This answer did not check them.";

            static string Said(IEnumerable<string> files, string one, string more) => files.ToArray() is { Length: > 0 } some ? $"{AnswerText.Few(some)} {(some.Length == 1 ? one : more)}" : string.Empty;
        }

        // What makes two states of the folder two though each document is the same: the spelling of a name, and why one is absent.
        string Besides(Snapshot now, PathChange[] absent)
        {
            var was = call.Candidate.Snapshot.States;
            var names = now.States.SelectMany(x => (x.Value.Names ?? []).Except(was.GetValueOrDefault(x.Key)?.Names ?? [], StringComparer.Ordinal)).Select(x => $"the folder spells a name as {TryAnswer.Name(x, folder)}");
            var folders = absent.Select(x => $"{Name(x.File)} is absent in both, {(x.After.Failure?.Exception is DirectoryNotFoundException ? "here" : "there")} because its folder is missing");
            string[] all = [.. names, .. folders];
            return all is [] ? string.Empty : ": " + AnswerText.Few(all);
        }

        static string Host(Exception failure) => DiagnosticText.Bound(failure.Message, DiagnosticLimits.NoteLength).Text.ReplaceLineEndings(" ").TrimEnd('.');
    }

    // ACCEPTED only where every unit of every check is, and as far as they go.
    private static string Verdict(TryAnswer[] checks)
        => checks.SelectMany(static x => x.Units).FirstOrDefault(static x => x.Outcome != CheckOutcome.Completed) is { Outcome: not CheckOutcome.Completed } unit ? $"whose {unit.Mode} unit was {unit.Outcome}" :
            Array.Find(checks, static x => !x.Accepted) is { } rejected ? $"which was REJECTED: {AnswerText.Number(rejected.Errors, "error")}" : checks is [] ? "which was not checked" : "which was " + AnswerText.Accepted(checks.SelectMany(static x => x.Units));
}
