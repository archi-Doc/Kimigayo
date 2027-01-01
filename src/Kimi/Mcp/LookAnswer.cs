// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Csp;

namespace Kimi.Mcp;

/// <summary>The answer of <c>look</c>, whole or a part of it (<see cref="AnswerPage"/>); <c>look.output.schema.json</c> describes its members. A member that is null is left
/// out.</summary>
internal sealed record LookAnswer
{
    public AnswerPart? Part { get; init; }

    /// <summary>Gets a value indicating whether a check stands behind the answer: none does, since it is read from the text alone.</summary>
    public bool Checked { get; }

    public required CheckedState State { get; init; }

    public required string Project { get; init; }

    public string? Target { get; init; }

    public required bool Debug { get; init; }

    public StateName[]? Released { get; init; }

    /// <summary>Gets why no source of the project is known, so that the diagnostics are the whole answer.</summary>
    public EditReason? SourcesNotKnown { get; init; }

    /// <summary>Gets a value indicating whether it is not known what directives exclude; null where it is known.</summary>
    public bool? ExcludedNotKnown { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    /// <summary>Gets what a check of the product says that ends before it reads a source; null where no such one stands in the way.</summary>
    public AnswerList<DiagnosticItem>? Diagnostics { get; init; }

    /// <summary>Gets the place, its document as the project spells it; null for the project.</summary>
    public LookPlace? Place { get; init; }

    /// <summary>Gets a value indicating whether the place lies in a source of <c>TestSources</c>; null for no, or for the project.</summary>
    public bool? ForTests { get; init; }

    /// <summary>Gets a value indicating whether the source of the place has a syntax Error, so that a declaration may be missing; null for no, or for the project.</summary>
    public bool? SyntaxErrors { get; init; }

    public string? Name { get; init; }

    public string? Detail { get; init; }

    /// <summary>Gets of a look for a Name how many declarations have it.</summary>
    public int? Found { get; init; }

    /// <summary>Gets of a look for a Name how many declarations the place has.</summary>
    public int? Searched { get; init; }

    /// <summary>Gets of a look for a Name how many sources were searched.</summary>
    public int? Sources { get; init; }

    public AnswerList<OutlineEntry>? Outline { get; init; }

    /// <summary>Gets the lines of the place.</summary>
    public AnswerList<string>? Text { get; init; }

    /// <summary>Gets the number in the document of the first line that is shown.</summary>
    public int? Line { get; init; }

    /// <summary>Gets what directives exclude of these lines.</summary>
    public ExcludedLines[]? Excluded { get; init; }
}
