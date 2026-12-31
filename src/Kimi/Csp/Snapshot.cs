// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>The inputs of one project, observed once and fixed (SPEC 23.2.1): whatever a check of it asks for, for every configured target, in both
/// modes and with either Debug setting. A check on it reads nothing else, so it says what a check on the disk would have said then.</summary>
internal sealed class Snapshot
{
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
}
