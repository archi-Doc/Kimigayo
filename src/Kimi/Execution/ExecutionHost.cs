// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a server of the compiler does to run a unit's tests, in two halves with one joint. Prepare writes the IR and the link manifest of an accepted
// check into a folder of the server's own, where the check was made; Run builds them in a child, runs the chosen cases and tells how it ended, anywhere.
// Input: an accepted check with its compilation, which is held no longer than Prepare; a choice. Output: plain data, a PreparedProgram and a RunResult.
// Invariants: every file is made in the server's folder (ServerFolder), none in the project's. Generation hears no token, which is asked before and
// behind it. Run throws nothing: whatever goes wrong is an end of its own. The process that it starts last has ended when it returns.
// Must not: know a Snapshot, a window or a client, print, or decide how long a program or a run is kept.

using System.Diagnostics;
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

/// <summary>What a run is at.</summary>
internal enum RunPhase : byte
{
    Building,
    Running,
}

/// <summary>How a run ended: the choice names no case, and nothing was built; each chosen case was run, and its outcome says how it ended; the compiler did not build the program; the run was stopped, and a case
/// that never began says <c>cancelled</c>; or the host itself failed.</summary>
internal enum RunEnd : byte
{
    NoneChosen,
    Ran,
    NotBuilt,
    Stopped,
    Failed,
}

/// <summary>What a run gave.</summary>
/// <param name="End">How it ended.</param>
/// <param name="Cases">The chosen cases in the catalog's order, filled as far as they ran.</param>
/// <param name="Begun">When it began.</param>
/// <param name="Duration">How long it took, the build included.</param>
internal sealed record RunResult(RunEnd End, TestOutcome[] Cases, DateTimeOffset Begun, TimeSpan Duration)
{
    /// <summary>Gets the compiler's text of <see cref="RunEnd.NotBuilt"/>, or the failure's of <see cref="RunEnd.Failed"/>.</summary>
    internal string? Text { get; init; }

    /// <summary>Gets how many characters followed the kept <see cref="Text"/>.</summary>
    internal long Omitted { get; init; }

    /// <summary>Gets the exception of <see cref="RunEnd.Failed"/> that nobody classifies.</summary>
    internal Exception? Fault { get; init; }

    /// <summary>Gets what the cases ran from, where a case could begin.</summary>
    internal BuiltProgram? Built { get; init; }

    /// <summary>Gets the folder with the cases' output, where a case could begin.</summary>
    internal string? Folder { get; init; }
}

/// <summary>Prepares and runs tests for one server. One thread at a time prepares; a program is run by one at a time. What it does is virtual for tests alone, whose host builds
/// and runs nothing.</summary>
/// <param name="root">The directory of all servers' folders, as a full path.</param>
internal class ExecutionHost(string root) : IDisposable
{
    private ServerFolder? folder;

    /// <summary>Initializes a new instance of the <see cref="ExecutionHost"/> class, with the directory that every server of this user has.</summary>
    internal ExecutionHost()
        : this(Path.Combine(Path.GetTempPath(), "kimi-csp"))
    {
    }

    /// <summary>Deletes the server's folder. Every run has ended.</summary>
    public virtual void Dispose() => Interlocked.Exchange(ref this.folder, null)?.Dispose();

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
    internal virtual Preparation Prepare(CheckContext accepted, TestChoice choice, CancellationToken cancellationToken)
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

    /// <summary>Runs the chosen cases of a program, which is built first where no executable stands for it.</summary>
    /// <param name="program">The program, which is whole (<see cref="PreparedProgram.IsWhole"/>).</param>
    /// <param name="choice">The cases.</param>
    /// <param name="began">Takes each phase as it begins.</param>
    /// <param name="ended">Takes each case as it ends (<see cref="TestRun.Run"/>).</param>
    /// <param name="stop">Stops the run with every process that it started.</param>
    /// <returns>The result.</returns>
    internal virtual async Task<RunResult> Run(PreparedProgram program, TestChoice choice, Action<RunPhase> began, Action<TestOutcome> ended, CancellationToken stop)
    {
        var begun = DateTimeOffset.UtcNow;
        var start = Stopwatch.GetTimestamp();
        var cases = Chosen(program.Catalog, choice);
        if (cases.Length == 0)
        {
            return End(RunEnd.NoneChosen);
        }

        try
        {
            stop.ThrowIfCancellationRequested(); // One that was stopped while it waited starts nothing.
            var standing = program.Standing();
            if (standing is null)
            {
                began(RunPhase.Building);
                var (exitCode, text, omitted) = await program.Build(stop);
                standing = exitCode == 0 ? program.TakeBuilt() : null;
                if (standing is null)
                {
                    // 1 is the compiler's own word; any other, 0 without an executable that the record names included, stands before what it wrote.
                    return End(RunEnd.NotBuilt) with { Text = exitCode == 1 ? text : $"The compiler ended with exit code {exitCode}.\n{text}", Omitted = omitted };
                }
            }

            var (executable, built) = standing.Value;
            using (executable)
            {
                began(RunPhase.Running);
                var run = this.folder!.NewRun();
                var programs = new Dictionary<TestCatalog, TestProgram> { [program.Catalog] = new(executable.Name, program.Directory, program.Settings) };
                await TestRun.Run(cases, programs, new(), run, run, TestProcess.Inherited(), ended, stop);
                return End(Array.Exists(cases, static x => x.Termination == "cancelled") ? RunEnd.Stopped : RunEnd.Ran) with { Built = built, Folder = run };
            }
        }
        catch (Exception ex) when (DiagnosticFaults.IsCancellation(ex, stop))
        {
            // Stopped while it was built: TestRun.Run returns where it is stopped.
            Array.ForEach(cases, static x => x.Termination = "cancelled");
            return End(RunEnd.Stopped);
        }
        catch (Exception ex)
        {
            return NativeToolchain.IsToolchainFailure(ex) ? End(RunEnd.Failed) with { Text = ex.Message } : End(RunEnd.Failed) with { Fault = ex };
        }

        RunResult End(RunEnd end) => new(end, cases, begun, Stopwatch.GetElapsedTime(start));
    }

    private static TestOutcome[] Chosen(TestCatalog catalog, TestChoice choice)
        => [.. TestRun.Choose(catalog, choice.CaseId, choice.Filter).Where(static x => x.Selected)];
}
