// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json.Serialization;
using Kimi.Testing;

namespace Kimi.Mcp;

/// <summary>The arguments of <c>run</c>, which are also how an answer hands a request out: one that begins a run has a kind, and one about a run that is there its number.</summary>
/// <param name="Project">The project, or null for what is selected.</param>
/// <param name="Kind">What is run.</param>
/// <param name="Target">The target, or null for the default one.</param>
/// <param name="Debug">The <c>Debug</c> setting; null for false.</param>
/// <param name="At">The number of the state that is run, or null for the files as they are.</param>
/// <param name="Documents">The documents that a candidate has otherwise than the files had when the client's edits began, for the person who is asked to allow it (DECISIONS Q189).</param>
/// <param name="Filter">A part of the full names of the cases that are run, or a CaseId; null for every case.</param>
/// <param name="Again">The number of the run whose result is not enough, or null.</param>
/// <param name="Execution">The number of the run that is asked about; null for a request that begins one.</param>
/// <param name="Stop">Whether that run is to stop; null for no.</param>
internal sealed record RunArguments(string? Project = null, string? Kind = null, string? Target = null, bool? Debug = null, string? At = null, string[]? Documents = null, string? Filter = null, string? Again = null, string? Execution = null, bool? Stop = null)
    : ToolRequest(RunTool.Name)
{
    public const string Test = "test";

    /// <summary>The most UTF-16 units of a request that an answer on a candidate hands out: it stands beside the one to write it (<see cref="ReadyRequest.MaximumLength"/>), and four proposals have both.</summary>
    public const int MaximumLength = 1_000;

    /// <summary>Gets the cases that are asked for.</summary>
    [JsonIgnore]
    public TestChoice Choice => TestChoice.Of(this.Filter);
}
