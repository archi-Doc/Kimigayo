// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Testing;

#pragma warning disable SA1402 // The three are one choice.

namespace Kimi.Execution;

/// <summary>What is asked of a run: the cases of the Test unit, the program of the Product unit, or that it is built alone. Two that are equal ask for the same.</summary>
internal abstract record RunCall
{
    /// <summary>Gets the unit of which the program is made.</summary>
    public CheckMode Mode => this is TestCall ? CheckMode.Test : CheckMode.Product;
}

/// <summary>Runs cases.</summary>
/// <param name="Choice">Which ones.</param>
internal sealed record TestCall(TestChoice Choice) : RunCall
{
    /// <summary>Gets the call that runs every case.</summary>
    public static TestCall All { get; } = new(default(TestChoice));
}

/// <summary>Starts the program once.</summary>
/// <param name="Limit">How long it may run from its start.</param>
internal sealed record ProgramCall(TimeSpan Limit) : RunCall;

/// <summary>Starts nothing.</summary>
internal sealed record BuildCall : RunCall;
