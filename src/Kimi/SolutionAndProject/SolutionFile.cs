// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kind = Kimi.ConfigurationText.Kind;

namespace Kimi;

/// <summary>Defines the settings of a <c>.kimisln</c> file (IMPL 20.1): its Projects and its default LangVersion.</summary>
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial record class SolutionFile
{
    // The solution's settings (IMPL 20.1, 20.2) and its removed name: the walk's dispatch for a solution file (ConfigurationText.Read).
    // Each row but a Removed one names a member.
    internal static readonly (string Name, Kind Kind, string? Text)[] Settings =
    [
        ("Projects", Kind.Array, null),
        ("LangVersion", Kind.Value, null),
        ("Configuration", Kind.Removed, "Configuration was removed: LangVersion is a top-level solution setting. Write it beside Projects."),
    ];

    /// <summary>Gets the project-file paths included by the solution.</summary>
    public List<string> Projects { get; init; } = [];

    /// <summary>Gets the default language version of the solution's projects, or null for the compiler's current one (IMPL 20.2.2).</summary>
    public string? LangVersion { get; init; }
}
