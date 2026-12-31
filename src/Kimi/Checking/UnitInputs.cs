// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Checking;

/// <summary>What one unit, a check or a search, reads: a <see cref="CheckInputSource"/> that answers from the inputs' states and records every input
/// it was asked for (SPEC 23.2.1), failures, absences and listings included.</summary>
/// <param name="supply">Gives an input's state; an exception of its own leaves the read.</param>
internal sealed class UnitInputs(Func<InputKey, InputState> supply) : CheckInputSource
{
    private readonly Dictionary<InputKey, InputState?> recorded = new();
    private readonly List<SourceIdentity> sources = [];

    /// <summary>Gets the recorded inputs with the state that each was first given; null where the supplier threw, so that whoever adopts
    /// what went on without the input knows of it.</summary>
    public IReadOnlyDictionary<InputKey, InputState?> Recorded => this.recorded;

    /// <summary>Gets the source files read through <see cref="ReadSource"/>.</summary>
    public IReadOnlyList<SourceIdentity> Sources => this.sources;

    /// <inheritdoc/>
    /// <remarks>An open document exists. The read is recorded, so the item is revalidated when the file appears or goes.</remarks>
    public override bool Exists(string path)
        => !this.Read(InputKey.File(path)).Absent;

    /// <inheritdoc/>
    public override byte[] ReadAllBytes(string path)
        => this.ReadFile(InputKey.File(path), path).Content!.GetBytes();

    /// <inheritdoc/>
    public override SourceContent ReadSource(string path)
    {
        var identity = SourceIdentity.FromPath(path);
        var state = this.ReadFile(InputKey.File(identity), path);
        this.sources.Add(identity);
        return state.Content!;
    }

    /// <inheritdoc/>
    public override string[] GetFiles(string directory, string pattern)
    {
        var state = this.Read(InputKey.Listing(directory, pattern));
        if (!state.Established)
        {
            throw Unreadable(state);
        }

        return state.Names!;
    }

    private static IOException Unreadable(InputState state)
        => state.Failure == DesynchronizedInputException.Failure ? new DesynchronizedInputException() : new IOException(state.Failure);

    private InputState ReadFile(InputKey key, string path)
    {
        var state = this.Read(key);
        if (!state.Established)
        {
            throw Unreadable(state);
        }

        if (state.Absent)
        {
            throw new FileNotFoundException("Could not find file '" + path + "'.", path);
        }

        return state;
    }

    private InputState Read(InputKey key)
    {
        InputState? state = null;
        try
        {
            return state = supply(key);
        }
        finally
        {
            this.recorded.TryAdd(key, state);
        }
    }
}
