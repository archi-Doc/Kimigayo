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
/// <param name="Line">What it is started with, each argument behind the other and ended by a NUL, which none can have: so two calls are compared by their arguments.</param>
/// <param name="Input">All that its standard input gives; null for nothing.</param>
internal sealed record ProgramCall(TimeSpan Limit, string Line = "", string? Input = null) : RunCall
{
    /// <summary>Gets the arguments.</summary>
    public string[] Arguments => this.Line.Split('\0')[..^1];
}

/// <summary>Starts nothing.</summary>
internal sealed record BuildCall : RunCall;
