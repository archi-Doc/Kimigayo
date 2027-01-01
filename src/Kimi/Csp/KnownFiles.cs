// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>What a client last knew of a project's files on the disk (settled design 6.7, rule 3), of each by itself: the state in which an answer that was sent told it.
/// It is a catalogue as a Snapshot's is, with the listings, so it speaks of a file that a listing leaves out, too.</summary>
internal sealed class KnownFiles
{
    private readonly Dictionary<InputKey, InputState> states = [];
    private Snapshot? last;

    /// <summary>Finds what a client is to be told of a state of the disk: the files that are otherwise than it last knew them, of those that the state speaks of.</summary>
    /// <param name="disk">The state.</param>
    /// <returns>The files (<see cref="Snapshot.ChangedSince"/>); null where the client knows nothing of the project yet.</returns>
    public (string File, bool Was, bool Is)[]? ChangedIn(Snapshot disk) => this.last is null ? null : disk.ChangedSince(this.states);

    /// <summary>Records what an answer that is sent tells of the disk. A file of which it does not speak, or which changed and is not named, stays as the client knew it.</summary>
    /// <param name="state">The state that the answer is about.</param>
    /// <param name="now">Whether it was read from the disk for this answer. Any other answer tells something of the disk only while its state is the one last read for an
    /// answer: it gives the rest of what changed. Later the newer answer has said more, by its silence too.</param>
    /// <param name="named">The changed files that the answer names.</param>
    public void Tell(Snapshot state, bool now, IEnumerable<SourceIdentity> named)
    {
        if (!now && state != this.last)
        {
            return;
        }

        this.last = state;
        var (changes, told) = (state.Since(this.states).ToArray(), named.ToHashSet());

        // A listing names files that nobody read, as where the project's settings are refused: what was known of them stays, also that they were not there.
        foreach (var file in state.States.Values.SelectMany(static x => x.Names ?? []).Select(SourceIdentity.FromPath).Where(x => state.StateOf(x) is null))
        {
            if (Snapshot.StateOf(this.states, file) is { } known)
            {
                this.states[InputKey.File(file)] = known;
            }
        }

        foreach (var (key, input) in state.States.Where(static x => x.Key.Kind == InputKind.File || x.Value.Names is not null))
        {
            this.states[key] = input; // A listing that failed says nothing of its files.
        }

        foreach (var x in changes)
        {
            this.states[InputKey.File(x.File)] = told.Contains(x.File) ? x.After : x.Before;
        }
    }
}
