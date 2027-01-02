// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>The inputs of one workspace check as the worker reads them (SPEC 23.4).</summary>
/// <remarks>
/// A committed input is read from the snapshot; an input read for the first time is read once per check and shared by
/// every unit of the check. The published set of inputs changed after the base lets a check stop early; adoption stays
/// the authority, so a stale view only wastes work.
/// The worker owns this instance; file reads are serialized before parsing.
/// </remarks>
internal sealed class CheckInputs
{
    private readonly ObservedInputs firstReads;
    private readonly Func<ImmutableHashSet<InputKey>> changedAfterBase;
    private readonly Dictionary<string, List<string>> openByDirectory;

    /// <summary>Initializes a new instance of the <see cref="CheckInputs"/> class.</summary>
    /// <param name="snapshot">The committed snapshot.</param>
    /// <param name="changedAfterBase">Reads the published set of inputs changed after the base.</param>
    /// <param name="former">The states of the last results, each once: a file that the store does not have is as in one of them while its stamp and its length are the same (settled
    /// design 3.5). A change that neither tells is seen where an event tells of it in the pause before a check.</param>
    public CheckInputs(StoreSnapshot snapshot, Func<ImmutableHashSet<InputKey>> changedAfterBase, Snapshot[] former)
    {
        this.Snapshot = snapshot;
        this.changedAfterBase = changedAfterBase;
        var open = new List<string>();
        foreach (var (key, entry) in snapshot.Entries)
        {
            if (key.Kind == InputKind.File && entry.State.Overlay)
            {
                open.Add(key.Identity.Value);
            }
        }

        this.openByDirectory = GroupOpenPaths(open);
        this.firstReads = new(key => key.Kind != InputKind.File ? this.ReadListing(key, null) : former.Select(x => x.States.GetValueOrDefault(key))
            .FirstOrDefault(x => x is { Content: not null, Overlay: false } && (x.Stamp, x.Length) == DiskReader.Stat(key.Identity.Value)) ?? DiskReader.Read(key));
    }

    /// <summary>Gets the committed snapshot.</summary>
    public StoreSnapshot Snapshot { get; }

    /// <summary>Groups the open paths once, so each listing only visits its own directory's overlays.</summary>
    /// <param name="paths">The open file paths.</param>
    /// <returns>The paths by directory, retained for the check.</returns>
    public static Dictionary<string, List<string>> GroupOpenPaths(IEnumerable<string> paths)
    {
        var directories = new Dictionary<string, List<string>>(SourceIdentity.PathComparer);
        foreach (var path in paths)
        {
            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            if (!directories.TryGetValue(directory, out var names))
            {
                names = [];
                directories.Add(directory, names);
            }

            names.Add(path);
        }

        return directories;
    }

    /// <summary>Gets a value indicating whether an input has an event after the base.</summary>
    /// <param name="key">The input.</param>
    /// <returns><see langword="true"/> when work that needs the input takes no effect.</returns>
    public bool IsPending(InputKey key)
    {
        var changed = this.changedAfterBase();
        return changed.Count != 0 && changed.Contains(key); // Usually nothing changed, and no path is hashed.
    }

    /// <summary>Reads an input from the snapshot, or reads it for the first time: the supplier of every unit's reader (<see cref="UnitInputs"/>).</summary>
    /// <param name="key">The input.</param>
    /// <returns>The state.</returns>
    /// <exception cref="PendingInputException">The input has an event after the base.</exception>
    public InputState Read(InputKey key)
    {
        if (this.IsPending(key))
        {
            throw new PendingInputException(key.ToString());
        }

        return this.ReadAtBase(key);
    }

    /// <summary>Gives an input as <see cref="Read"/> does, also where it has an event after the base: the supplier of the run's Snapshots.</summary>
    /// <remarks>An input that changed after the base and has no committed state is as this run first read it, now at the latest; no adopted result of this project has read it.</remarks>
    /// <param name="key">The input.</param>
    /// <returns>The state.</returns>
    public InputState ReadAtBase(InputKey key)
        => this.Snapshot.Entries.TryGetValue(key, out var entry) ? entry.State : this.firstReads.Read(key);

    /// <summary>Gives what a unit's reader recorded with the revisions that the store registers it by.</summary>
    /// <remarks>An input that changed after the base has no state and no revision, so an item that went on without it is never adopted
    /// (<see cref="InputStore.TryRegister"/>).</remarks>
    /// <param name="unit">The reader.</param>
    /// <param name="additional">Inputs recorded by another item that the unit also relies on.</param>
    /// <returns>The recorded inputs.</returns>
    public RecordedInput[] Recorded(UnitInputs unit, RecordedInput[]? additional = null)
    {
        var recorded = new List<RecordedInput>(unit.Recorded.Count + (additional?.Length ?? 0));
        foreach (var (key, state) in unit.Recorded)
        {
            recorded.Add(state is not null && this.Snapshot.Entries.TryGetValue(key, out var entry) ? new(key, entry.Revision, null) : new(key, 0, state));
        }

        foreach (var input in additional ?? [])
        {
            if (!unit.Recorded.ContainsKey(input.Key))
            {
                recorded.Add(input);
            }
        }

        return recorded.ToArray();
    }

    /// <summary>Computes a listing: its disk names, reused or read again, merged with the open documents that match its pattern.</summary>
    /// <param name="key">The listing.</param>
    /// <param name="reuse">Retained disk names to reuse, or null to read the directory.</param>
    /// <returns>The state.</returns>
    public InputState ReadListing(InputKey key, InputState? reuse)
    {
        var directory = key.Identity.Value;
        var disk = reuse?.DiskNames is not null ? reuse : DiskReader.Read(key);
        return DiskReader.MergeListing(key, disk, CollectionsMarshal.AsSpan(this.openByDirectory.GetValueOrDefault(directory)));
    }
}
