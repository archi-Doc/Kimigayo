// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Checking;

/// <summary>The first observation of each input, which counts for everything that asks for the input again (SPEC 23.2.1).</summary>
/// <remarks>
/// An execution of a command makes one, as a run of the watch does, and drops it at its end: no state outlives the execution that observed it, so
/// the next one, in the same process too, sees what has changed. A Snapshot (<c>Kimi.Csp</c>) closes its own and keeps it. One thread at a time asks.
/// </remarks>
/// <param name="observe">Observes an input that nobody asked for before; an exception of its own leaves the read and is not kept.</param>
internal sealed class ObservedInputs(Func<InputKey, InputState> observe)
{
    private readonly Dictionary<InputKey, InputState> states = new();
    private Func<InputKey, InputState>? observe = observe; // Null once closed.

    /// <summary>Gives an input's state: the supplier of the units' readers (<see cref="UnitInputs"/>).</summary>
    /// <param name="key">The input.</param>
    /// <returns>The state of its first observation.</returns>
    /// <exception cref="InvalidOperationException">The inputs are closed and nobody asked for this one before. No reader takes it for a
    /// failed read, so the check is Faulted (SPEC 23.2.2).</exception>
    public InputState Read(InputKey key)
    {
        if (!this.states.TryGetValue(key, out var state))
        {
            state = (this.observe ?? throw new InvalidOperationException($"An input outside the closed inputs was asked for: {key} (InternalInvariant)."))(key);
            this.states.Add(key, state);
        }

        return state;
    }

    /// <summary>Closes the inputs: from here on nothing more is observed.</summary>
    /// <returns>Every input that was asked for, with its state.</returns>
    public IReadOnlyDictionary<InputKey, InputState> Close()
    {
        this.observe = null;
        return this.states;
    }
}
