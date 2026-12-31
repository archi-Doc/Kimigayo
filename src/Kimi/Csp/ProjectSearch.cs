// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

#pragma warning disable SA1402 // The search's answer and the choice made from it are one vocabulary.

namespace Kimi.Csp;

/// <summary>What a search knows of a project.</summary>
internal enum ProjectState : byte
{
    /// <summary>The project file is loaded.</summary>
    Loaded,

    /// <summary>The project file does not load.</summary>
    Unreadable,

    /// <summary>An open source that no project contains forms its implicit project.</summary>
    Implicit,
}

/// <summary>One configured target of a project.</summary>
/// <param name="Name">The target.</param>
/// <param name="Known">Whether the compiler has a row for it.</param>
internal readonly record struct SearchedTarget(string Name, bool Known);

/// <summary>One project that a search found.</summary>
/// <param name="Owner">The project file, or the source of an implicit project.</param>
/// <param name="State">What the search knows of it.</param>
/// <param name="Root">Whether the search starts from it: a selected project, an open document, or a project file beside or above an open source.</param>
/// <param name="Needed">Whether a selected project or an open document needs it; false for one that is reached alone, and for one that does not load.</param>
/// <param name="Targets">The configured targets, in the project file's order; empty unless it is loaded.</param>
/// <param name="DefaultTarget">The target taken when none is selected: the only one, else the host's, or null for none.</param>
internal sealed record SearchedProject(SourceIdentity Owner, ProjectState State, bool Root, bool Needed, SearchedTarget[] Targets, string? DefaultTarget);

/// <summary>A search's answer (SPEC 23.4): a row for each project file that it reached, whether it loads or not, and for each open source that
/// forms an implicit project. A project that the inputs leave undetermined has no row.</summary>
/// <param name="Projects">The projects, in the search's order.</param>
internal sealed record ProjectSearch(IReadOnlyList<SearchedProject> Projects);

/// <summary>What is watched of one project.</summary>
/// <param name="Owner">The project's <see cref="SearchedProject.Owner"/>.</param>
/// <param name="Products">The targets of its Product units; empty to watch it without a target.</param>
/// <param name="Test">The target of its Test unit, or null for none.</param>
internal sealed record WatchedProject(SourceIdentity Owner, string[] Products, string? Test);
