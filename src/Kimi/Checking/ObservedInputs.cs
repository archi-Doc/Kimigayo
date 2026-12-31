// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Checking;

/// <summary>The first observation of each input, which counts for everything that asks for the input again (SPEC 23.2.1).</summary>
/// <remarks>
/// An execution of a command makes one, as a run of the watch does, and drops it at its end: no state outlives the execution that observed it, so
/// the next one, in the same process too, sees what has changed. One thread at a time asks.
/// </remarks>
/// <param name="observe">Observes an input that nobody asked for before; an exception of its own leaves the read and is not kept.</param>
internal sealed class ObservedInputs(Func<InputKey, InputState> observe)
{
    private readonly Dictionary<InputKey, InputState> states = new();

    /// <summary>Gives an input's state: the supplier of the units' readers (<see cref="UnitInputs"/>).</summary>
    /// <param name="key">The input.</param>
    /// <returns>The state of its first observation.</returns>
    public InputState Read(InputKey key)
    {
        if (!this.states.TryGetValue(key, out var state))
        {
            state = observe(key);
            this.states.Add(key, state);
        }

        return state;
    }
}
