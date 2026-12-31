// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

#pragma warning disable SA1402 // A session and its results are one vocabulary.

namespace Kimi.Csp;

/// <summary>A unit's official check: what it gave and what it read, by which it stands for every Snapshot that gives the same.</summary>
/// <param name="Target">The unit's target, or empty where none could be selected.</param>
/// <param name="Mode">The unit's mode.</param>
/// <param name="Debug">The unit's <c>Debug</c> setting.</param>
/// <param name="Output">The output, with its mark on Debug (<see cref="CheckOutput.ReadsDebug"/>).</param>
/// <param name="Inputs">Every input that the check asked for, with the state that it was given.</param>
internal sealed record CheckedUnit(string Target, CheckMode Mode, bool Debug, CheckOutput Output, IReadOnlyDictionary<InputKey, InputState?> Inputs);

/// <summary>
/// One project's state for a client that asks (SPEC 23.5): the Snapshot last taken from the disk, which is Current, the Snapshots that its window
/// holds, and the results of their units. <see cref="Workspace"/> owns what an editor's server knows, open documents and what is watched; the two
/// hold no fact in common. One thread at a time asks.
/// </summary>
/// <param name="input">The project file, or the lone <c>.kimi</c> of an implicit project.</param>
internal sealed class Session(SourceIdentity input)
{
    private readonly Kimigayo kimigayo = Kimigayo.CreateSilent();
    private readonly HashSet<Snapshot> held = [];
    private readonly List<CheckedUnit> results = [];
    private Snapshot? current;

    private IEnumerable<Snapshot> Kept => this.current is null ? this.held : this.held.Append(this.current);

    /// <summary>Reads every input anew from the disk and makes that state Current.</summary>
    /// <returns>Current: the kept Snapshot with these inputs, or a new one, in which an unchanged input keeps the state of the last Current.</returns>
    public Snapshot Take()
    {
        var last = this.current;
        var taken = Snapshot.Close(this.kimigayo, input, key =>
        {
            var state = DiskReader.Read(key);
            return last?.States.GetValueOrDefault(key) is { } before && before.SameIdentity(state) ? before : state;
        });
        this.current = this.Kept.FirstOrDefault(x => x.States.Count == taken.States.Count && x.Gives(taken.States!)) ?? taken;
        this.Forget();
        return this.current;
    }

    /// <summary>Keeps a Snapshot of the project, with the results that it gives, until <see cref="Release"/>.</summary>
    /// <param name="snapshot">The Snapshot; held twice, it is held once.</param>
    public void Hold(Snapshot snapshot) => this.held.Add(snapshot);

    /// <summary>Keeps a held Snapshot no longer, unless it is Current.</summary>
    /// <param name="snapshot">The Snapshot.</param>
    public void Release(Snapshot snapshot)
    {
        this.held.Remove(snapshot);
        this.Forget();
    }

    /// <summary>Checks one unit on a Snapshot as <c>kimi check</c> checks it on the disk, or gives the result that stands for it: that of a check of
    /// the unit whose every input the Snapshot gives with the same identity. A Faulted result stands for none.</summary>
    /// <param name="snapshot">The Snapshot of the project.</param>
    /// <param name="target">The unit's target, or empty where none could be selected.</param>
    /// <param name="mode">The unit's mode.</param>
    /// <param name="debug">The unit's <c>Debug</c> setting.</param>
    /// <returns>The result.</returns>
    public CheckedUnit Check(Snapshot snapshot, string target, CheckMode mode, bool debug)
    {
        if (this.results.Find(x => x.Target == target && x.Mode == mode && x.Debug == debug && snapshot.Gives(x.Inputs)) is { } standing)
        {
            return standing;
        }

        // A check writes into its project, so each loads its own from the Snapshot.
        var reader = new UnitInputs(snapshot.Read);
        var output = Project.Load(this.kimigayo, null, input.Value, reader, target, out var project)
            ?? CheckService.Run(project!, target, mode, debug, reader, CancellationToken.None);
        var result = new CheckedUnit(target, mode, debug, output, reader.Recorded);
        if (output.Outcome != CheckOutcome.Faulted)
        {
            this.results.Add(result);
        }

        return result;
    }

    // A result is kept as long as a kept Snapshot gives what it read.
    private void Forget()
        => this.results.RemoveAll(x => !this.Kept.Any(y => y.Gives(x.Inputs)));
}
