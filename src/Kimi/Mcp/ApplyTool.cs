// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;

#pragma warning disable SA1402 // The call and what it gives are one unit.

namespace Kimi.Mcp;

/// <summary>Why an apply is refused as an invalid request, before the disk is asked. NeverStood: the disk was never the state from which it is to be written, as far as the
/// client knows. NotMadeFromIt: the candidate does not come from that state by the client's edits. OtherDocuments: others differ between the two than the request names.
/// NoSuchAnswer: no answer had the number.</summary>
internal enum ApplyRefusal : byte
{
    NeverStood,
    NotMadeFromIt,
    OtherDocuments,
    NoSuchAnswer,
}

/// <summary>An apply that is done or was refused. What it wrote is recorded already.</summary>
/// <param name="From">The state from which the candidate was to be written.</param>
/// <param name="Candidate">The candidate.</param>
/// <param name="Documents">The documents that differ between the two.</param>
/// <param name="Refused">Why it was refused; null where it was not.</param>
/// <param name="Done">What it did; null where it was refused.</param>
internal sealed record ApplyCall(HeldState From, HeldState Candidate, ApplyDocuments Documents, ApplyRefusal? Refused, Application? Done);

/// <summary>What an answer tells besides what the apply did, and what is remembered of it.</summary>
/// <param name="Standing">The state of the disk, read last; null where that failed.</param>
/// <param name="Held">What is held once the answer is sent.</param>
/// <param name="Released">What no longer is.</param>
/// <param name="Changed">The files that stand otherwise than the client last knew them, without what the apply wrote; null where the disk could not be read.</param>
/// <param name="Next">The held candidates that were made from the one applied, each with its new request.</param>
/// <param name="Sent">Remembers the answer once it is sent, by the files that it names as changed or in conflict.</param>
internal sealed record ApplySequel(HeldState? Standing, HeldStates Held, HeldState[] Released, (string File, bool Was, bool Is)[]? Changed, (HeldState Candidate, ReadyRequest Ready)[] Next, Action<IEnumerable<string>> Sent);

/// <summary>The tool <c>apply</c>: brings the documents that differ between two states to the disk, on the client's explicit request (settled design 6.4, 6.7).</summary>
/// <param name="client">What the client's tools remember.</param>
internal sealed class ApplyTool(ClientStates client)
{
    /// <summary>Does one call. What was written is recorded before it returns, so neither a cancellation nor an answer that fails or is not sent loses it.</summary>
    /// <param name="asked">The arguments.</param>
    /// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
    /// <param name="stop">Cancels the call until the first document is written.</param>
    /// <returns>What it did.</returns>
    /// <exception cref="TryException">The project cannot be told, or a state is not kept.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled; nothing is written.</exception>
    public ApplyCall Apply(ApplyArguments asked, Func<string, InputState, InputState, DiskWriter>? writer, CancellationToken stop)
    {
        var project = client.Select(asked.Project, asked.From, stop);
        var (from, candidate, folder) = (client.Find(asked.From, "from", project), client.Find(asked.Candidate, "candidate", project), Path.GetDirectoryName(project.Input.Value)!);

        // Here only which documents differ is asked, and nothing of the disk.
        var documents = ApplyDocuments.Of(ApplyPlan.Decide(from.Snapshot, candidate.Snapshot, static _ => null, static _ => null).Documents, folder);
        ApplyRefusal? refused = !project.Lineage.Stood(from.Id) ? ApplyRefusal.NeverStood :
            !project.Lineage.Leads(from.Id, candidate.Id) ? ApplyRefusal.NotMadeFromIt :
            !asked.Documents.Same(documents, folder) ? ApplyRefusal.OtherDocuments :
            asked.Answer < 1 || asked.Answer > client.Answers ? ApplyRefusal.NoSuchAnswer : null;
        if (refused is not null)
        {
            return new(from, candidate, documents, refused, null);
        }

        // The request was formed without what a later answer told: of such a document it knows nothing.
        var known = project.Known;
        var done = project.Session.Apply(from.Snapshot, candidate.Snapshot, x => known.NumberOf(x) > asked.Answer ? null : known.StateOf(x), writer, stop);
        foreach (var document in done.Documents.Where(static x => x.Result?.Outcome == WriteOutcome.Written))
        {
            known.Write(document.File, document.After!, client.Answers + 1);
        }

        if (done.Whole)
        {
            project.Lineage.Apply(candidate.Id, done.Begun);
        }

        return new(from, candidate, documents, null, done);
    }

    /// <summary>Finds what an answer tells besides, on the state that was read last.</summary>
    /// <param name="call">A call that was not refused.</param>
    /// <returns>What it tells, and what is remembered of it.</returns>
    public ApplySequel Follow(ApplyCall call)
    {
        var (candidate, done, project) = (call.Candidate, call.Done!, call.Candidate.Project);
        var standing = done.Standing is { } state ? client.StateOf(state, project) : null;
        var (held, released) = client.With([], candidate, standing is null ? [call.From] : [call.From, standing]);
        var others = held.States.Where(x => x.Project == project && x != candidate && project.Lineage.From(x.Id, null) == candidate.Id);
        return new(
            standing,
            held,
            released,
            standing is null ? null : project.Known.ChangedIn(standing.Snapshot),
            !done.Whole || standing is null ? [] : [.. others.Select(x => (x, client.Request(x, held, client.Answers + 1, null, standing.Snapshot)))],
            Sent);

        void Sent(IEnumerable<string> named)
        {
            client.Keep((held, released), standing ?? candidate, standing is not null, named);
            if (done.Whole && project.Made.Contains(candidate.Id))
            {
                project.Made = []; // It was written, whatever stands beside it.
            }
        }
    }
}
