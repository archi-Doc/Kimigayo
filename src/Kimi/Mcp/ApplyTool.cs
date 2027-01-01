// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Pipes;
using static System.FormattableString;

#pragma warning disable SA1402 // The call and what it gives are one unit.

namespace Kimi.Mcp;

/// <summary>An apply that is done or was refused. What it wrote is recorded already.</summary>
/// <param name="From">The state from which the candidate was to be written.</param>
/// <param name="Candidate">The candidate.</param>
/// <param name="Documents">The documents that differ between the two.</param>
/// <param name="Refused">Why it was refused, before the disk was asked; null where it was not.</param>
/// <param name="Done">What it did; null where it was refused.</param>
/// <param name="Editors">What the open editors said when they were asked last; null where it was refused.</param>
/// <param name="Number">The number of its answer, where it wrote something; else the answer is given one as it is formed.</param>
internal sealed record ApplyCall(HeldState From, HeldState Candidate, ApplyDocuments Documents, RefusalReason? Refused, Application? Done, EditorTexts? Editors, int? Number = null);

/// <summary>What an answer tells besides what the apply did, and what is remembered of it.</summary>
/// <param name="Number">The answer's number.</param>
/// <param name="Standing">The state of the disk, read last; null where that failed.</param>
/// <param name="Held">What is held once the answer is sent.</param>
/// <param name="Released">What no longer is.</param>
/// <param name="Changed">The files that stand otherwise than the client last knew them, without what the apply wrote; null where the disk could not be read.</param>
/// <param name="Next">The held candidates that were made from the one applied, each with its new request.</param>
/// <param name="Sent">Remembers the answer once it is sent, by the files that it names as changed or in conflict.</param>
internal sealed record ApplySequel(int Number, HeldState? Standing, HeldStates Held, HeldState[] Released, (string File, bool Was, bool Is)[]? Changed, (HeldState Candidate, ReadyRequest Ready)[] Next, Action<IEnumerable<string>> Sent);

/// <summary>The tool <c>apply</c>: brings the documents that differ between two states to the disk, on the client's explicit request (settled design 6.4, 6.7).</summary>
/// <param name="client">What the client's tools remember.</param>
internal sealed class ApplyTool(ClientStates client)
{
    public const string Name = "apply";

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10); // That an editor is waited for which says nothing.

    private static readonly FailureWords Words = new("Nothing was written.", "A candidate that is not kept is made again by the same edits with try, whose answer hands its request out anew.");

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"Write a tried candidate to the files","description":{{McpProtocol.Json(
            "Writes a candidate that `try` made to the files: the documents that differ between the states `from` and `candidate` are written, made and deleted, all of them or none; only where the system fails or another program comes between does the first line say PARTLY APPLIED, or that a file is MISSING, and what was written. " +
            "Send the request that stands at the end of an answer of try on the candidate as it is; `documents` tells the person who allows it what is written and deleted. " +
            "A document is written only if it still is as in `from`, nothing changed in it that you were not told, and no editor has it otherwise. " +
            "Where the disk has another text the answer is CONFLICT, nothing was written, and shows it: with try make your edits again on the state that it names. " +
            "The first line says what was done and whether the files are the candidate now; below it stand each document, what others changed since you were last told, and what the checks of the candidate said. " +
            "Nothing is checked, built or run by it, and a candidate with errors is written too. The same request sent twice writes nothing twice. " +
            "To take a candidate back, give its documents their earlier text with try (\"as\") and apply that. " +
            "Two things stay open on Linux, where no program can be shut out. What one writes in that very moment into a file that it had open before is lost. " +
            "And while a document is replaced or deleted no file has its name for about a millisecond: run no git command beside an apply.")}},"inputSchema":{{TryTool.Schema("input", Name)}},"outputSchema":{{TryTool.Schema("output", Name)}},"annotations":{"readOnlyHint":false,"destructiveHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
    /// <param name="stop">Cancels the call until the first document is written.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled; nothing is written.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, Func<string, InputState, InputState, DiskWriter>? writer, CancellationToken stop)
    {
        try
        {
            var asked = ApplyArguments.Read(arguments);
            var call = this.Apply(asked, writer, stop);
            if (this.Refusal(asked, call) is { } refusal)
            {
                throw refusal;
            }

            try
            {
                var after = this.Follow(call);
                var answer = ApplyAnswer.Create(asked, call, after, client);
                var (text, json) = AnswerPage.Cut(answer, out var named);
                return (text, json, answer.Failure is not null, () => after.Sent(named));
            }
            catch (Exception) when (call.Done!.Begun)
            {
                // A fault of ours hides nothing of what was written: that alone is told, and the next answer on the files tells the rest.
                var answer = ApplyAnswer.Create(asked, call, null, client);
                var (text, json) = AnswerPage.Cut(answer, out _);
                return (text, json, answer.Failure is not null, null);
            }
        }
        catch (TryException ex)
        {
            var (text, json) = AnswerPage.Cut(ex.Failure, Words);
            return (text, json, true, null);
        }
    }

    /// <summary>Does one call. What was written is recorded before it returns, so neither a cancellation nor an answer that fails or is not sent loses it.</summary>
    /// <param name="asked">The arguments.</param>
    /// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
    /// <param name="stop">Cancels the call until the first document is written.</param>
    /// <returns>What it did.</returns>
    /// <exception cref="TryException">The project cannot be told, a state is not kept, or an editor has a document otherwise; nothing is written.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled; nothing is written.</exception>
    public ApplyCall Apply(ApplyArguments asked, Func<string, InputState, InputState, DiskWriter>? writer, CancellationToken stop)
    {
        var project = client.Select(asked.Project, asked.From, stop);
        var (from, candidate, folder) = (client.Find(asked.From, "from", project), client.Find(asked.Candidate, "candidate", project), Path.GetDirectoryName(project.Input.Value)!);

        // Here only which documents differ is asked, and nothing of the disk.
        var documents = ApplyDocuments.Of(ApplyPlan.Decide(from.Snapshot, candidate.Snapshot, static _ => null, static _ => null).Documents, folder);
        RefusalReason? refused = !project.Lineage.Stood(from.Id) ? RefusalReason.NeverStood :
            !project.Lineage.Leads(from.Id, candidate.Id) ? RefusalReason.NotMadeFromIt :
            !asked.Documents.Same(documents, folder) ? RefusalReason.OtherDocuments :
            asked.Answer < 1 || asked.Answer > client.Answers ? RefusalReason.NoSuchAnswer : null;
        if (refused is not null)
        {
            return new(from, candidate, documents, refused, null, null);
        }

        // Who is about to read a file again is waited for here, while none is held: behind that nobody can.
        var editors = Answered(client.AskSettled(from.Snapshot, Longest, stop));

        // The request was formed without what a later answer told: of such a document it knows nothing.
        client.Outdate();
        var done = project.Session.Apply(from.Snapshot, candidate.Snapshot, x => client.Known.StateOf(x, asked.Answer), writer, stop, Last);
        var number = default(int?);
        foreach (var document in done.Documents.Where(static x => x.Result?.Outcome == WriteOutcome.Written))
        {
            client.Known.Write(document.File, document.After!, number ??= client.Number());
        }

        if (done.Whole)
        {
            project.Lineage.Apply(candidate.Id, done.Begun);
        }

        return new(from, candidate, documents, null, done, editors, number);

        // Asked once more as late as can be, since the user types on. An editor may have the text from which the change was made, or the candidate's: so a file that was deleted
        // comes back though its old tab stands open.
        void Last(AppliedDocument[] plan)
        {
            editors = Answered(client.Ask(from.Snapshot, ClientStates.Patience, stop));
            SourceIdentity[] held = [.. plan.Where(x => x.Decision == ApplyDecision.Write && editors.Texts.Any(y => y.File == x.File && (y.Digest is null || (y.Digest != EditorView.DigestOf(x.Before!) && y.Digest != EditorView.DigestOf(x.After!))))).Select(static x => x.File)];
            if (held.Length != 0)
            {
                var (names, them) = (AnswerText.Names([.. held.Take(EditorView.MaximumNames).Select(x => TryAnswer.Name(x.Value, folder))], held.Length), held.Length == 1 ? "it" : "them");
                throw Held($"of the {AnswerText.Number(plan.Length, "document")} of candidate {client.Held.Number(project, candidate.Id)} an editor has {names} otherwise than the disk, unsaved or not read again yet. Save or undo {them} there, or read {them} again from the disk; then send the same request.");
            }
        }

        // Nothing is written over what nobody said; who can never say it does not keep everything from being written for good, and that is told.
        static EditorTexts Answered(EditorTexts said) => said.Late ? throw Held(said.NotKnown + ". Send the same request again; where that stays so, restart Kimi's server in the editor, or close the editor.") : said;

        static TryException Held(string message) => new(new(TryFailureKind.HeldByEditor, message));
    }

    /// <summary>Finds what an answer tells besides, on the state that was read last.</summary>
    /// <param name="call">A call that was not refused.</param>
    /// <returns>What it tells, and what is remembered of it.</returns>
    public ApplySequel Follow(ApplyCall call)
    {
        var (candidate, done, project, number) = (call.Candidate, call.Done!, call.Candidate.Project, call.Number ?? client.Number());
        var standing = done.Standing is { } state ? client.StateOf(state, project) : null;
        var (held, released) = client.With([], candidate, standing is null ? [call.From] : [call.From, standing]);
        var others = held.States.Where(x => x.Project == project && x != candidate && project.Lineage.From(x.Id, null) == candidate.Id && !project.Lineage.Stood(x.Id)); // What stood was taken back.
        return new(
            number,
            standing,
            held,
            released,
            standing is null ? null : client.Known.ChangedIn(standing.Snapshot),
            !done.Whole || standing is null ? [] : [.. others.Select(x => (x, client.Request(x, held, number, null, standing.Snapshot)))],
            Sent);

        void Sent(IEnumerable<string> named)
        {
            client.Keep((held, released), standing ?? candidate, standing is not null, named, number);
            if (done.Whole && project.Made.Contains(candidate.Id))
            {
                project.Made = []; // It was written, whatever stands beside it.
            }
        }
    }

    // Why nothing was written, where the request can only be made anew or the machine cannot do it. Nothing is remembered of it.
    private TryException? Refusal(ApplyArguments asked, ApplyCall call)
    {
        var (project, held) = (call.Candidate.Project, client.Held);
        var (from, candidate) = (held.Number(project, call.From.Id), held.Number(project, call.Candidate.Id));
        if (call.Refused is { } reason)
        {
            var usable = project.Lineage.From(call.Candidate.Id, null) is not { } id || id == call.From.Id ? string.Empty :
                id == call.Candidate.Id ? $" State {candidate} itself was on the disk before: to go back to it, give the documents their text of state {candidate} with try (\"as\") and apply that." :
                $" It is written from state {held.Number(project, id)}.";
            return reason switch
            {
                RefusalReason.NeverStood => TryException.Refuse(reason, "from", $"State {from} never stood in the folder, so what was changed before it would be left out.{usable}"),
                RefusalReason.NotMadeFromIt => TryException.Refuse(reason, "candidate", $"Candidate {candidate} was not made from state {from} by your edits, so what others may have changed between the two would be undone.{usable}"),
                RefusalReason.OtherDocuments => TryException.Refuse(reason, "documents", $"The documents that differ between state {from} and candidate {candidate} are others than \"documents\" names.{asked.Documents.Against(call.Documents, Path.GetDirectoryName(project.Input.Value)!)}", x => x with { Documents = call.Documents }),
                _ => TryException.Refuse(reason, "answer", Invariant($"No answer had the number {asked.Answer}; the last one has the number {client.Answers}.")),
            };
        }

        var documents = call.Done!.Documents;
        if (documents.Any(static x => x.Hinders))
        {
            return null;
        }

        var folder = Path.GetDirectoryName(project.Input.Value)!;
        return documents.FirstOrDefault(static x => x.Refused is not null) is { } refused ? new(new(TryFailureKind.InvalidChangeSet, FailedEdit.Create(new(0, refused.Refused!.Value, refused.File), project.Input, from, null).Message, null, "candidate")) :
            documents.FirstOrDefault(static x => x.Result?.Problem is WriteProblem.ReadOnly or WriteProblem.NoLinks) is { } unable ? new(new(
                TryFailureKind.UnsupportedCapability,
                TryAnswer.Name(unable.File.Value, folder) is var name && unable.Result!.Problem == WriteProblem.ReadOnly ? $"{name} is read-only." : $"The volume of {name}, or the file, takes no hard link, without which it cannot be written safely here.")) : null;
    }
}
