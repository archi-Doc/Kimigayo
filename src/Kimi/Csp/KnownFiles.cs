// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>What a client last knew of the files on the disk (settled design 6.7, rule 3), of each by itself: the state in which an answer that was sent told it, on whichever
/// of its projects, since one client is one reader. It is a catalogue as a Snapshot's is, with the listings, so it speaks of a file that a listing leaves out, too. With
/// each state stands the number of the answer since which the client knows it so, by which a request that was formed before is told from one that was formed behind it.</summary>
internal sealed class KnownFiles
{
    private readonly Dictionary<InputKey, InputState> states = [];
    private readonly Dictionary<InputKey, int> numbers = [];
    private readonly Dictionary<SourceIdentity, HashSet<InputKey>> inputs = []; // Of each project, those of the states that were told of it.
    private Snapshot? last;

    /// <summary>Finds what a client is to be told of a state of the disk: the files that are otherwise than it last knew them, of those that the state speaks of.</summary>
    /// <param name="disk">The state.</param>
    /// <returns>The files (<see cref="Snapshot.ChangedSince"/>); null for a project that was not told yet, or was forgotten, of whose own files the client knows nothing. What
    /// it knows of one through another project stays as it was known, so the next answer names that.</returns>
    public (string File, bool Was, bool Is)[]? ChangedIn(Snapshot disk) => this.inputs.ContainsKey(disk.Input) ? disk.ChangedSince(this.states) : null;

    /// <summary>Gives the state in which the client last knew a file.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The state, or null where nothing that the client was told speaks of the file.</returns>
    public InputState? StateOf(SourceIdentity file) => Snapshot.StateOf(this.states, file);

    /// <summary>Gives the state in which the client last knew a file when it read an answer.</summary>
    /// <param name="file">The file.</param>
    /// <param name="answer">The number of the answer.</param>
    /// <returns>The state, or null where a later answer told of the file: one who read only this one knows nothing of it.</returns>
    public InputState? StateOf(SourceIdentity file, int answer) => this.NumberOf(file) > answer ? null : this.StateOf(file);

    /// <summary>Gives the number of the answer since which the client knows a file as <see cref="StateOf(SourceIdentity)"/> gives it.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The number, or 0 where the client knows nothing of the file; of one that a listing names and nobody read, of which it knows no state, the listing's.</returns>
    public int NumberOf(SourceIdentity file)
        => this.numbers.TryGetValue(InputKey.File(file), out var number) || (InputKey.TryGetListing(file, out var listing) && this.numbers.TryGetValue(listing, out number)) ? number : 0;

    /// <summary>Records what an answer that is sent tells of the disk. A file of which it does not speak, or which changed and is not named, stays as the client knew it.</summary>
    /// <param name="state">The state that the answer is about.</param>
    /// <param name="now">Whether it was read from the disk for this answer. Any other answer tells something of the disk only while its state is the one last read for an
    /// answer, on any project: it gives the rest of what changed. Later the newer answer has said more, by its silence too.</param>
    /// <param name="named">The changed files that the answer names.</param>
    /// <param name="number">The answer's number. A file that stands as it was known keeps its own.</param>
    /// <returns>Whether it told of a changed file.</returns>
    public bool Tell(Snapshot state, bool now, IEnumerable<SourceIdentity> named, int number)
    {
        if (!now && state != this.last)
        {
            return false;
        }

        this.last = state;
        this.inputs[state.Input] = [.. this.inputs.GetValueOrDefault(state.Input, []), .. state.States.Keys];
        var (changes, told) = (state.Since(this.states).Select(x => (Change: x, Number: this.NumberOf(x.File))).ToArray(), named.ToHashSet());

        // A listing names files that nobody read, as where the project's settings are refused: what was known of them stays, also that they were not there.
        foreach (var file in state.States.Values.SelectMany(static x => x.Names ?? []).Select(SourceIdentity.FromPath).Where(x => state.StateOf(x) is null))
        {
            if (Snapshot.StateOf(this.states, file) is { } known)
            {
                (this.states[InputKey.File(file)], this.numbers[InputKey.File(file)]) = (known, this.NumberOf(file));
            }
        }

        foreach (var (key, input) in state.States.Where(static x => x.Key.Kind == InputKind.File || x.Value.Names is not null))
        {
            this.states[key] = input; // A listing that failed says nothing of its files.
            this.numbers.TryAdd(key, number);
        }

        foreach (var (x, before) in changes)
        {
            var key = InputKey.File(x.File);
            (this.states[key], this.numbers[key]) = told.Contains(x.File) && !PathChange.Same(x.Before, x.After) ? (x.After, number) : (x.Before, before); // An absence of another cause is no change.
        }

        return told.Count != 0;
    }

    /// <summary>Records what the client's own apply wrote, whether or not its answer is sent. The rest of an answer that was formed before has not the last word any more.</summary>
    /// <param name="file">The file.</param>
    /// <param name="state">The state that it was given.</param>
    /// <param name="number">The number of the apply's answer.</param>
    public void Write(SourceIdentity file, InputState state, int number)
    {
        this.last = null;
        (this.states[InputKey.File(file)], this.numbers[InputKey.File(file)]) = (state, number);
    }

    /// <summary>Forgets a project, and every file of which neither another one speaks nor a state that is held, by its inputs or by the listing of a folder.</summary>
    /// <param name="project">The project file, or the lone <c>.kimi</c>.</param>
    /// <param name="held">The states that are held. What is told of one may come later (<see cref="Tell"/>), and is compared with what was known.</param>
    public void Forget(SourceIdentity project, params IEnumerable<Snapshot> held)
    {
        this.inputs.Remove(project);
        this.last = this.last?.Input == project ? null : this.last;
        HashSet<InputKey>[] spoken = [.. this.inputs.Values, .. held.Select(static x => x.States.Keys.ToHashSet())];
        foreach (var key in this.states.Keys.Where(x => !Array.Exists(spoken, y => y.Contains(x) || (x.Kind == InputKind.File && InputKey.TryGetListing(x.Identity, out var listing) && y.Contains(listing)))))
        {
            this.states.Remove(key);
            this.numbers.Remove(key);
        }
    }
}
