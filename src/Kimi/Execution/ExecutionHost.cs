// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a server of the compiler does to run a unit's tests. Prepare writes the IR and the link manifest of an accepted check into a folder of the
// server's own, where the check was made.
// Input: an accepted check with its compilation, which is held no longer than Prepare; a choice. Output: plain data, a PreparedProgram.
// Invariants: every file is made in the server's folder (ServerFolder), none in the project's. Generation hears no token, which is asked before and
// behind it.
// Must not: know a Snapshot, a window or a client, print, or decide how long a program or a run is kept.

using Kimi.Build;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Testing;

#pragma warning disable SA1402 // The host and its results are one vocabulary.

namespace Kimi.Execution;

/// <summary>Which cases run (IMPL 20.6.2); the default chooses every one.</summary>
/// <param name="CaseId">The one CaseId to choose, or null.</param>
/// <param name="Filter">A part of the full name, where no CaseId is given, or null.</param>
internal readonly record struct TestChoice(string? CaseId, string? Filter);

/// <summary>How a preparation ended: this host does not run the target's executables, and nothing was checked; the check did not accept the unit; the choice
/// names no case, and nothing was generated; the accepted unit has no IR; the server has no folder; or the program can be run.</summary>
internal enum PreparationEnd : byte
{
    NoHost,
    Rejected,
    NoneChosen,
    NotGenerated,
    Failed,
    Ready,
}

/// <summary>What a preparation gave.</summary>
/// <param name="End">How it ended.</param>
/// <param name="Catalog">The unit's cases, chosen or not; null where the unit was not accepted.</param>
internal sealed record Preparation(PreparationEnd End, TestCatalog? Catalog = null)
{
    /// <summary>Gets the Emission result of <see cref="PreparationEnd.NotGenerated"/>.</summary>
    internal DiagnosticResult? Emission { get; init; }

    /// <summary>Gets the system's text of <see cref="PreparationEnd.Failed"/>.</summary>
    internal string? Text { get; init; }

    /// <summary>Gets the program of <see cref="PreparationEnd.Ready"/>.</summary>
    internal PreparedProgram? Program { get; init; }
}

/// <summary>Prepares and runs tests for one server. One thread at a time prepares; a program is run by one at a time.</summary>
/// <param name="root">The directory of all servers' folders, as a full path.</param>
internal sealed class ExecutionHost(string root) : IDisposable
{
    private ServerFolder? folder;

    /// <summary>Initializes a new instance of the <see cref="ExecutionHost"/> class, with the directory that every server of this user has.</summary>
    internal ExecutionHost()
        : this(Path.Combine(Path.GetTempPath(), "kimi-csp"))
    {
    }

    /// <summary>Deletes the server's folder. Every run has ended.</summary>
    public void Dispose() => this.folder?.Dispose();

    /// <summary>Tells whether this host runs a target's executables, before the unit is checked.</summary>
    /// <param name="project">The loaded project, whose target is then the given one.</param>
    /// <param name="target">The target.</param>
    /// <returns>Whether it does; true also of a target that the project does not have, since the check says why.</returns>
    internal static bool Runs(Project project, string target)
    {
        project.KimiOptions = new() { Target = target };
        return project.ArtifactTarget() is null || project.RunsOnHost();
    }

    /// <summary>Makes a program of an accepted test unit.</summary>
    /// <param name="accepted">The context of the check that accepted it on this host's target.</param>
    /// <param name="choice">The cases that are wanted: where there is none, nothing is generated.</param>
    /// <param name="cancellationToken">Cancels it before or behind generation.</param>
    /// <returns>The program, or why there is none.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled; no folder of the program stays.</exception>
    internal Preparation Prepare(CheckContext accepted, TestChoice choice, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var compilation = accepted.Compilation!;
        var catalog = compilation.Tests;
        if (Chosen(catalog, choice).Length == 0)
        {
            return new(PreparationEnd.NoneChosen, catalog);
        }

        string place;
        try
        {
            place = (this.folder ??= new(root)).NewProgram();
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            return new(PreparationEnd.Failed, catalog) { Text = ex.Message };
        }

        PreparedProgram? program = null;
        try
        {
            var project = compilation.Project;
            var paths = ArtifactPaths.Create(Path.Combine(place, "tests.ll"), project.ProjectFile.Optimization, TargetProfile.Host!); // The host rule's row.
            var emission = project.PublishArtifacts(compilation, paths);
            cancellationToken.ThrowIfCancellationRequested();
            program = emission is null ? new(paths, catalog, project.ProjectFile.Test, Path.GetFullPath(project.Directory)) : null;
            return new(program is null ? PreparationEnd.NotGenerated : PreparationEnd.Ready, catalog) { Emission = emission, Program = program };
        }
        finally
        {
            if (program is null)
            {
                ServerFolder.Drop(place);
            }
        }
    }

    private static TestOutcome[] Chosen(TestCatalog catalog, TestChoice choice)
        => [.. TestRun.Choose(catalog, choice.CaseId, choice.Filter).Where(static x => x.Selected)];
}
