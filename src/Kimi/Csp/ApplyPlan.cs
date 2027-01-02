// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler.Helper;

#pragma warning disable SA1402 // The plan and what it tells are one vocabulary.

namespace Kimi.Csp;

/// <summary>What is to become of a document that a candidate has otherwise. Write: it stands as it was before the change, and as the client last knew it. Already: it has
/// the candidate's state. Conflict: it stands otherwise, or a state does not speak of it or could not read it.</summary>
internal enum ApplyDecision : byte
{
    Write,
    Already,
    Conflict,
}

/// <summary>One document of an apply.</summary>
/// <param name="File">The document, as the disk spells it where it is to be written, a test source as the project file does.</param>
/// <param name="Before">The state from which the change was made; null where that state does not speak of it.</param>
/// <param name="After">The candidate's; likewise.</param>
/// <param name="Standing">What stood there when it was decided; likewise.</param>
/// <param name="Decision">What was decided on that.</param>
internal sealed record AppliedDocument(SourceIdentity File, InputState? Before, InputState? After, InputState? Standing, ApplyDecision Decision)
{
    /// <summary>Gets why it may not be written, as the project stands now; null where it may.</summary>
    public EditReason? Refused { get; init; }

    /// <summary>Gets what its writer told; null where it was not asked to write, or the writing did not come to it.</summary>
    public WriteResult? Result { get; init; }

    /// <summary>Gets a value indicating whether the writing came to it and did something to it, as far as is known.</summary>
    public bool Written => this.Result is { Outcome: not WriteOutcome.NotWritten };

    /// <summary>Gets a value indicating whether it keeps every document from being written by what it is now, or by another program that uses it.</summary>
    public bool Hinders => this.Decision == ApplyDecision.Conflict || (this.Decision == ApplyDecision.Write && this.Result is { Outcome: WriteOutcome.NotWritten, Problem: WriteProblem.Changed or WriteProblem.InUse });

    /// <summary>Gets the files of its writer that are still there (<see cref="DiskWriter.Kept"/>).</summary>
    public string[] Kept { get; init; } = [];
}

/// <summary>What an apply did.</summary>
/// <param name="Documents">The documents that differ between the two states, in Unicode scalar order of their paths.</param>
/// <param name="Begun">Whether the writing began. If not, nothing was written.</param>
/// <param name="Standing">The project's state, read after it; null where that failed.</param>
/// <param name="Failure">Why it could not be read.</param>
internal sealed record Application(IReadOnlyList<AppliedDocument> Documents, bool Begun, Snapshot? Standing, Exception? Failure = null)
{
    /// <summary>Gets a value indicating whether every document was given the candidate's state or had it, and the host reported no failure. Another program may have changed
    /// one since.</summary>
    public bool Whole => this.Documents.All(static x => x.Decision == ApplyDecision.Already || x.Result is { Outcome: WriteOutcome.Written, Problem: WriteProblem.None or WriteProblem.Changed });
}

/// <summary>Brings documents from one state of a project to another (settled design 6.4, 6.7): decides for each on states alone, then writes them in order.</summary>
/// <param name="Documents">The documents, each with what is known of it by now.</param>
internal sealed record ApplyPlan(AppliedDocument[] Documents)
{
    /// <summary>Decides on each document that differs between two states. No disk is asked.</summary>
    /// <param name="from">The state from which the candidate was made.</param>
    /// <param name="candidate">The state that the documents are to have.</param>
    /// <param name="standing">Gives the state in which a document stands; null for none. For a request that is only offered this is what the client knows, too.</param>
    /// <param name="known">Gives the state in which the client last knew a document; null for none.</param>
    /// <returns>The plan.</returns>
    public static ApplyPlan Decide(Snapshot from, Snapshot candidate, Func<SourceIdentity, InputState?> standing, Func<SourceIdentity, InputState?> known)
    {
        var files = from.States.Keys.Union(candidate.States.Keys).Where(static x => x.Kind == InputKind.File).Select(static x => x.Identity);
        return new([.. files.OrderBy(static x => x.Value, UnicodeNameHelper.ScalarOrder)
            .Select(x => (File: x, Before: from.StateOf(x), After: candidate.StateOf(x)))
            .Where(static x => x.Before is null || x.After is null || !PathChange.Same(x.Before, x.After))
            .Select(x => (x.File, x.Before, x.After, Now: standing(x.File)))
            .Select(x => new AppliedDocument(x.File, x.Before, x.After, x.Now, Of(x.File, x.Before, x.After, x.Now)))]);

        // What is the candidate's already is asked first: nothing is written over there, whatever the client knew.
        ApplyDecision Of(SourceIdentity file, InputState? before, InputState? after, InputState? now)
            => now is null ? ApplyDecision.Conflict :
                now.SameDocument(after) ? ApplyDecision.Already :
                after?.Established == true && now.SameDocument(before) && now.SameDocument(known(file)) ? ApplyDecision.Write : ApplyDecision.Conflict;
    }

    /// <summary>Asks of each document that is to be written whether it may be, and how the disk spells it.</summary>
    /// <param name="sources">What may be edited of the project as it stands.</param>
    /// <returns>Whether nothing stands against the writing.</returns>
    public bool Allow(EditableSources sources)
    {
        for (var i = 0; i < this.Documents.Length; i++)
        {
            if (this.Documents[i] is { Decision: ApplyDecision.Write } document)
            {
                // A text that UTF-8 cannot hold would be written as another one.
                var refused = sources.Refuse(document.File, out var own) ?? (document.After!.Content is { Digest: null } ? EditReason.SplitCharacter : null);
                this.Documents[i] = document with { File = own, Refused = refused };
            }
        }

        return Array.TrueForAll(this.Documents, static x => x is { Decision: not ApplyDecision.Conflict, Refused: null });
    }

    /// <summary>Writes what is to be written, where every document of it can be prepared and still stands as it was read, and the one who is asked last is not against it: new
    /// ones first and deletions last, so that a text that goes to another name is always there. A document that is not simply written ends it.</summary>
    /// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
    /// <param name="last">Is asked last, while every document is held and none is written; what it throws leaves as a cancellation does. Null for nobody.</param>
    /// <param name="cancellationToken">Cancels it until the writing begins.</param>
    /// <returns>Whether the writing began. From there on nothing is thrown, and each document has its result as soon as it is written.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled; nothing is written.</exception>
    public bool Write(Func<string, InputState, InputState, DiskWriter>? writer, Action<AppliedDocument[]>? last, CancellationToken cancellationToken)
    {
        writer ??= static (path, before, after) => new DiskWriter(path, before, after);
        var writers = this.Documents.Index().Where(static x => x.Item.Decision == ApplyDecision.Write)
            .OrderBy(static x => x.Item.Before!.Absent ? 0 : x.Item.After!.Absent ? 2 : 1)
            .Select(x => (x.Index, Writer: writer(x.Item.File.Value, x.Item.Before!, x.Item.After!))).ToArray();
        try
        {
            foreach (var step in (ReadOnlySpan<Func<DiskWriter, WriteResult?>>)[static x => x.Prepare(), static x => x.Hold()])
            {
                foreach (var (i, document) in writers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (step(document) is { } refused)
                    {
                        this.Documents[i] = this.Documents[i] with { Result = refused };
                        return false;
                    }
                }
            }

            last?.Invoke(this.Documents);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (i, document) in writers)
            {
                WriteResult result;
                try
                {
                    result = document.Write();
                }
                catch (Exception ex)
                {
                    result = new(WriteOutcome.NotKnown, WriteProblem.Failed, null, ex); // A fault of ours: what was written before it is told all the same.
                }

                this.Documents[i] = this.Documents[i] with { Result = result };
                if (result is not { Outcome: WriteOutcome.Written, Problem: WriteProblem.None })
                {
                    break;
                }
            }

            return true;
        }
        finally
        {
            foreach (var (i, document) in writers)
            {
                document.Dispose();
                this.Documents[i] = this.Documents[i] with { Kept = document.Kept };
            }
        }
    }
}
