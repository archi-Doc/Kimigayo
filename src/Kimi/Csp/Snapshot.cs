// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Kimi.Checking;
using Kimi.Compiler.Helper;

namespace Kimi.Csp;

/// <summary>The inputs of one project, observed once and fixed (SPEC 23.2.1): whatever a check of it asks for, for every configured target, in both
/// modes and with either Debug setting. A check on it reads nothing else, so it says what a check on the disk would have said then.</summary>
internal sealed class Snapshot
{
    // A file that a listing leaves out.
    private static readonly InputState Left = new() { Absent = true };

    private readonly ObservedInputs inputs;

    private Snapshot(SourceIdentity input, ObservedInputs inputs)
    {
        this.Input = input;
        this.inputs = inputs;
        this.States = inputs.Close();
    }

    /// <summary>Gets the project file, or the lone <c>.kimi</c> of an implicit project.</summary>
    public SourceIdentity Input { get; }

    /// <summary>Gets the catalogue: the state of every input.</summary>
    public IReadOnlyDictionary<InputKey, InputState> States { get; }

    /// <summary>Gets the lowercase hexadecimal SHA-256 of the catalogue, computed when it is first asked for. Two Snapshots of one project with one
    /// identity give the same check results; those of two folders differ in the paths that the records name. It holds no time, no size, no absolute
    /// path but of an input on another drive, and no word of the host.</summary>
    public string Id => field ??= this.ComputeId();

    /// <summary>Closes a project's inputs: loads the project and reads every part of its inputs (<see cref="ProjectInputs.ReadAll"/>) for every
    /// configured target in both modes, or without a target where it has none.</summary>
    /// <remarks>It always succeeds. What cannot be read is a state too, and a project that does not load has what its load read. A fault of the
    /// compiler ends the reading of its target and mode; that unit's check meets it again, or the input that it left out, and is Faulted.</remarks>
    /// <param name="kimigayo">The silent compiler service.</param>
    /// <param name="input">The project file or the lone <c>.kimi</c>.</param>
    /// <param name="observe">Observes one input; it is not kept.</param>
    /// <returns>The Snapshot.</returns>
    /// <exception cref="PendingInputException">An input has an event after its base.</exception>
    public static Snapshot Close(Kimigayo kimigayo, SourceIdentity input, Func<InputKey, InputState> observe)
    {
        var observed = new ObservedInputs(observe);
        var reader = new UnitInputs(observed.Read);
        _ = Project.Load(kimigayo, null, input.Value, reader, null, out var project);
        if (project is not null)
        {
            foreach (var target in project.ProjectFile.Targets.DefaultIfEmpty())
            {
                foreach (var mode in (ReadOnlySpan<CheckMode>)[CheckMode.Product, CheckMode.Test])
                {
                    try
                    {
                        new ProjectInputs(project, target, mode, reader, CancellationToken.None).ReadAll();
                    }
                    catch (Exception ex) when (ex is not PendingInputException)
                    {
                        // The unit's check says it: the catalogue lacks what was not read.
                    }
                }
            }
        }

        return new(input, observed);
    }

    /// <summary>Gives an input's state from the catalogue alone: the supplier of a check's reader (<see cref="UnitInputs"/>).</summary>
    /// <param name="key">The input.</param>
    /// <returns>The state.</returns>
    /// <exception cref="InvalidOperationException">The catalogue does not hold the input (<see cref="ObservedInputs.Read"/>).</exception>
    public InputState Read(InputKey key) => this.inputs.Read(key);

    /// <summary>Tells what the state says of a file: what it holds of it, or that it is absent where the listing of its folder leaves it out.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The state, or null where it does not speak of the file.</returns>
    public InputState? StateOf(SourceIdentity file) => StateOf(this.States, file);

    /// <summary>Tells whether the catalogue gives each of the inputs with the same identity, so that a check which read these alone gives the same
    /// result here.</summary>
    /// <param name="read">What was read; null for an input that its supplier did not give.</param>
    /// <returns><see langword="true"/> when it gives all of them.</returns>
    public bool Gives(IReadOnlyDictionary<InputKey, InputState?> read)
    {
        foreach (var (key, state) in read)
        {
            if (!this.States.TryGetValue(key, out var own) || (!ReferenceEquals(own, state) && !own.SameIdentity(state)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds the files of which an earlier catalogue and this state both speak. A catalogue speaks of a file that it holds, and of one that the listing of its
    /// folder leaves out; so a project file that breaks does not say that every source is gone.</summary>
    /// <param name="before">The earlier catalogue: a Snapshot's, or what a client last knew (<see cref="KnownFiles"/>).</param>
    /// <returns>Each file with its two states, which may be one.</returns>
    public IEnumerable<PathChange> Shared(IReadOnlyDictionary<InputKey, InputState> before)
    {
        foreach (var key in this.States.Keys.Union(before.Keys))
        {
            if (key.Kind == InputKind.File && StateOf(before, key.Identity) is { } was && this.StateOf(key.Identity) is { } now)
            {
                yield return new(key.Identity, was, now, null);
            }
        }
    }

    /// <summary>Finds the files whose state is another one than in an earlier catalogue, of those that both speak of (<see cref="Shared"/>).</summary>
    /// <param name="before">The earlier catalogue.</param>
    /// <returns>Each file's change, of the whole document.</returns>
    public IEnumerable<PathChange> Since(IReadOnlyDictionary<InputKey, InputState> before) => this.Shared(before).Where(static x => !x.Before.SameIdentity(x.After));

    /// <summary>Tells which files an earlier catalogue of the project has and this state has otherwise or not, and which are there only now (<see cref="Since"/>).</summary>
    /// <param name="before">The earlier catalogue.</param>
    /// <returns>The files' full paths in Unicode scalar order, with what became of each: whether it was there, and whether it is.</returns>
    public (string File, bool Was, bool Is)[] ChangedSince(IReadOnlyDictionary<InputKey, InputState> before)
        => [.. this.Since(before).Where(static x => !PathChange.Same(x.Before, x.After)).Select(static x => (x.File.Value, !x.Before.Absent, !x.After.Absent)).OrderBy(static x => x.Value, UnicodeNameHelper.ScalarOrder)];

    /// <summary>Tells what a catalogue says of a file (<see cref="StateOf(SourceIdentity)"/>).</summary>
    /// <param name="states">The catalogue.</param>
    /// <param name="file">The file.</param>
    /// <returns>The state, or null where it does not speak of the file.</returns>
    internal static InputState? StateOf(IReadOnlyDictionary<InputKey, InputState> states, SourceIdentity file)
        => states.GetValueOrDefault(InputKey.File(file)) ??
            (InputKey.TryGetListing(file, out var listing) && states.GetValueOrDefault(listing)?.Names?.Contains(file.Value, SourceIdentity.PathComparer) == false ? Left : null);

    // A version tag, then every item in ordinal order of its name: its kind, name and pattern, and its state. Every string has its length before it
    // and is written as its UTF-16 units, since a listed name need not be well-formed.
    private string ComputeId()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var folder = Path.GetDirectoryName(this.Input.Value)!;
        Write("kimi.snapshot/1");
        foreach (var (name, key, state) in this.States.Select(x => (Name: NameOf(x.Key.Identity), x.Key, x.Value))
            .OrderBy(static x => x.Name, StringComparer.Ordinal).ThenBy(static x => x.Key.Kind).ThenBy(static x => x.Key.Pattern, StringComparer.Ordinal))
        {
            writer.Write((byte)key.Kind);
            Write(name);
            Write(key.Pattern);
            if (state.Failure is { } failure)
            {
                writer.Write(state.Absent ? 'a' : 'f');
                Write(failure.Identity.Type);
                writer.Write(failure.Identity.Code);
            }
            else if (state.Names is { } names)
            {
                writer.Write('n');
                writer.Write(names.Length);
                foreach (var listed in names)
                {
                    Write(Path.GetFileName(listed)); // The folder is the item's name.
                }
            }
            else if (state.Content!.Digest is { } digest)
            {
                writer.Write('c');
                Write(digest);
            }
            else
            {
                writer.Write('t');
                writer.Write(state.Content.Marked);
                Write(state.Content.Body);
            }
        }

        writer.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));

        // The name relative to the project's folder, with '/'; an input on another drive has only its own.
        string NameOf(SourceIdentity identity) => Path.GetRelativePath(folder, identity.Value).Replace(Path.DirectorySeparatorChar, '/');

        void Write(string text)
        {
            writer.Write(text.Length);
            writer.Write(MemoryMarshal.AsBytes(text.AsSpan()));
        }
    }
}
