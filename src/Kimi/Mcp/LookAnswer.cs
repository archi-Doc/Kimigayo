// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Csp;

#pragma warning disable SA1402 // What the tool answers is one vocabulary.

namespace Kimi.Mcp;

/// <summary>An answer on how Kimigayo is written (<see cref="Guide"/>), whole or a part of it: what there is, a section, or what may be meant.</summary>
/// <param name="Kimi">The version of the compiler, whose own these texts are.</param>
/// <param name="Asked">What was asked for, where it is no single section.</param>
/// <param name="Section">The section.</param>
/// <param name="Text">Its lines.</param>
/// <param name="Sections">The sections there are; those inside the section, where the lines are its own alone; or those that may be meant.</param>
internal sealed record GuideAnswer(string Kimi, string? Asked, SectionItem? Section, AnswerList<string>? Text, AnswerList<SectionItem>? Sections)
{
    public AnswerPart? Part { get; init; }
}

/// <summary>A section by its name.</summary>
/// <param name="Name">The name.</param>
/// <param name="Heading">The heading.</param>
/// <param name="Inside">How many sections are inside it; null for none.</param>
internal sealed record SectionItem(string Name, string Heading, int? Inside);

/// <summary>A module that the project's sources can name beside their own.</summary>
/// <param name="Name">Its reference name.</param>
/// <param name="ForTests">Whether the tests alone can; null for no.</param>
/// <param name="Count">How many of its declarations have the Name that is looked for and can be used by the project; null where none is looked for.</param>
/// <param name="Gaps">How many of its sources could not be read whole; null for none.</param>
/// <param name="Unread">Whether nothing of it is known; null for no.</param>
/// <param name="Next">The request that shows these declarations; null where there are none.</param>
internal sealed record ModuleItem(string Name, bool? ForTests, int? Count = null, int? Gaps = null, bool? Unread = null, LookArguments? Next = null);

/// <summary>A test of the project.</summary>
/// <param name="Name">Its full name.</param>
/// <param name="File">Its source, named as every file of an answer is.</param>
/// <param name="Line">The line of its declaration.</param>
/// <param name="CaseId">Its CaseId, where its name does not take it alone; else null.</param>
internal sealed record TestItem(string Name, string File, int Line, string? CaseId);

/// <summary>The answer of <c>look</c>, whole or a part of it (<see cref="AnswerPage"/>); <c>look.output.schema.json</c> describes its members. A member that is null is left
/// out. One on the library where no project is has the folder in place of a number, a state, a project and <c>Debug</c>.</summary>
internal sealed record LookAnswer
{
    public AnswerPart? Part { get; init; }

    /// <summary>Gets a value indicating whether the answer is a check's: the list of the tests alone is.</summary>
    public bool Checked { get; init; }

    /// <summary>Gets the number, which it has once it is whole.</summary>
    public int? Answer { get; init; }

    public CheckedState? State { get; init; }

    public string? Project { get; init; }

    /// <summary>Gets the folder in which no project was found.</summary>
    public string? NoProjectIn { get; init; }

    public string? Target { get; init; }

    public bool? Debug { get; init; }

    public StateName[]? Released { get; init; }

    /// <summary>Gets what the check of the tests gave; null for an answer that is read from the text alone.</summary>
    public UnitVerdict? Unit { get; init; }

    /// <summary>Gets the other targets and the other <c>Debug</c> setting, where other tests may stand.</summary>
    public AnswerList<NotCheckedItem>? NotChecked { get; init; }

    public EditReason? SourcesNotKnown { get; init; }

    public bool? ExcludedNotKnown { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    public AnswerList<DiagnosticItem>? Diagnostics { get; init; }

    public LookPlace? Place { get; init; }

    public bool? ForTests { get; init; }

    /// <summary>Gets the name that was asked for, where the place is the library's (<see cref="WrittenPlace.Asked"/>).</summary>
    public string? Asked { get; init; }

    /// <summary>Gets a value indicating whether the project's code cannot use the declaration that the place is (<see cref="WrittenModule.Reaches"/>); null where it can.</summary>
    public bool? Unusable { get; init; }

    /// <summary>Gets the sources of the place, or those searched for a Name, that could not be read whole: how many, and the first ones.</summary>
    public AnswerList<GapItem>? Gaps { get; init; }

    public string? Name { get; init; }

    public string? Detail { get; init; }

    public int? Searched { get; init; }

    public int? Sources { get; init; }

    public int? OutOfReach { get; init; }

    public AnswerList<OutlineEntry>? Outline { get; init; }

    public AnswerList<ModuleItem>? Modules { get; init; }

    public AnswerList<string>? Text { get; init; }

    public int? Line { get; init; }

    public ExcludedLines[]? Excluded { get; init; }

    /// <summary>Gets the tests that were asked for; null where a unit that is not accepted tells none.</summary>
    public AnswerList<TestItem>? Tests { get; init; }
}
