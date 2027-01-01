// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Csp;

namespace Kimi.Mcp;

/// <summary>The answer of <c>look</c>, whole or a part of it (<see cref="AnswerPage"/>); <c>look.output.schema.json</c> describes its members. A member that is null is left
/// out.</summary>
internal sealed record LookAnswer
{
    public AnswerPart? Part { get; init; }

    public bool Checked { get; }

    public required CheckedState State { get; init; }

    public required string Project { get; init; }

    public string? Target { get; init; }

    public required bool Debug { get; init; }

    public StateName[]? Released { get; init; }

    public EditReason? SourcesNotKnown { get; init; }

    public bool? ExcludedNotKnown { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    public AnswerList<DiagnosticItem>? Diagnostics { get; init; }

    public LookPlace? Place { get; init; }

    public bool? ForTests { get; init; }

    public bool? SyntaxErrors { get; init; }

    public string? Name { get; init; }

    public string? Detail { get; init; }

    public int? Found { get; init; }

    public int? Searched { get; init; }

    public int? Sources { get; init; }

    public AnswerList<OutlineEntry>? Outline { get; init; }

    public AnswerList<string>? Text { get; init; }

    public int? Line { get; init; }

    public ExcludedLines[]? Excluded { get; init; }
}
