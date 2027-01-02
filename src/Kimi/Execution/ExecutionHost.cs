// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a server of the compiler does to run a unit's tests or its program, in two halves with one joint. Prepare writes the IR and the link manifest of an accepted
// check into a folder of the server's own, where the check was made; Run builds them in a child, runs what is asked for and tells how it ended, anywhere.
// Input: an accepted check with its compilation, which is held no longer than Prepare; a call. Output: plain data, a PreparedProgram and a RunResult.
// Invariants: every file is made in the server's folder (ServerFolder), none in the project's. Generation hears no token, which is asked before and
// behind it. Run throws nothing: whatever goes wrong is an end of its own. The process that it starts last has ended when it returns.
// Must not: know a Snapshot, a window or a client, print, or decide how long a program or a run is kept.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Build;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Testing;

#pragma warning disable SA1402 // The host and its results are one vocabulary.

namespace Kimi.Execution;

/// <summary>How a preparation ended. Nothing was checked: this host does not run the target's executables, the project is a Library, which has no program, or the compiler makes
/// none for the target. Else the check did not accept the unit; the choice names no case, and nothing was generated; the accepted unit has no IR; the server has no folder; or the
/// program can be run.</summary>
internal enum PreparationEnd : byte
{
    NoHost,
    NoProgram,
    NoTarget,
    Rejected,
    NoneChosen,
    NotGenerated,
    Failed,
    Ready,
}

/// <summary>What a preparation gave.</summary>
/// <param name="End">How it ended.</param>
/// <param name="Catalog">The unit's cases, chosen or not; null where the unit was not accepted, and of a Product unit.</param>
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

/// <summary>How a run ended: the choice names no case, and nothing was built; each chosen case, or the program, was run, and its outcome says how it ended; the program was
/// built, and no more was asked for; the compiler did not build it; the run was stopped, and a case that never began says <c>cancelled</c>; or the host itself failed.</summary>
internal enum RunEnd : byte
{
    NoneChosen,
    Ran,
    Built,
    NotBuilt,
    Stopped,
    Failed,
}

/// <summary>What a run gave.</summary>
/// <param name="End">How it ended.</param>
/// <param name="Cases">The chosen cases in the catalog's order, filled as far as they ran; none where no cases were asked for.</param>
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

    /// <summary>Gets what was built, where it was.</summary>
    internal BuiltProgram? Built { get; init; }

    /// <summary>Gets the file of <see cref="Built"/>, as a full path, and its length.</summary>
    internal (string Path, long Bytes)? Executable { get; init; }

    /// <summary>Gets the folder of the output, where something could begin.</summary>
    internal string? Folder { get; init; }

    /// <summary>Gets the program, where it was started.</summary>
    internal RanProgram? Program { get; init; }

    /// <summary>Gets what cases use together at most.</summary>
    internal TestLimits? Limits { get; init; }
}

/// <summary>Prepares and runs tests and programs for one server. One thread at a time prepares; a program is run by one at a time. What it does is virtual for tests alone, whose host builds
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

    /// <summary>Gets the target whose executables this host runs; null for none.</summary>
    internal static string? Target => TargetProfile.Host?.Target;

    /// <summary>Deletes the server's folder. Every run has ended.</summary>
    public virtual void Dispose() => Interlocked.Exchange(ref this.folder, null)?.Dispose();

    /// <summary>Tells why this host does nothing with a target, before the unit is checked.</summary>
    /// <param name="project">The loaded project, whose target is then the given one.</param>
    /// <param name="target">The target.</param>
    /// <param name="call">What is asked for.</param>
    /// <returns>Why, or null; null also where the check says why, such as of a target that the project does not have.</returns>
    internal static PreparationEnd? Refusal(Project project, string target, RunCall call)
    {
        project.KimiOptions = new() { Target = target };
        if (call is not TestCall && project.ProjectFile.OutputKind == OutputKind.Library)
        {
            return PreparationEnd.NoProgram;
        }

        if (project.ArtifactTarget() is null)
        {
            return call is TestCall || project.ProjectFile.SelectTarget(target).Target is null ? null : PreparationEnd.NoTarget;
        }

        return call is BuildCall || project.RunsOnHost() ? null : PreparationEnd.NoHost;
    }

    /// <summary>Makes a program of an accepted unit.</summary>
    /// <param name="accepted">The context of the check that accepted it, in the call's mode, on a target that is not refused (<see cref="Refusal"/>).</param>
    /// <param name="call">What is asked for: where it takes no case, nothing is generated.</param>
    /// <param name="cancellationToken">Cancels it before or behind generation.</param>
    /// <returns>The program, or why there is none.</returns>
    /// <exception cref="OperationCanceledException">It was cancelled; no folder of the program stays.</exception>
    internal virtual Preparation Prepare(CheckContext accepted, RunCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var compilation = accepted.Compilation!;
        var catalog = call is TestCall ? compilation.Tests : null;
        if (catalog is not null && Chosen(catalog, call).Length == 0)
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
            var paths = ArtifactPaths.Create(Path.Combine(place, catalog is null ? "program.ll" : "tests.ll"), project.ProjectFile.Optimization, project.ArtifactTarget()!);
            var emission = project.PublishArtifacts(compilation, paths);
            cancellationToken.ThrowIfCancellationRequested();
            var tests = catalog is null ? null : new PreparedTests(catalog, project.ProjectFile.Test);
            program = emission is null ? new(paths, Path.GetFullPath(project.Directory), tests) : null;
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

    /// <summary>Does what is asked for with a program, which is built first where no executable stands for it.</summary>
    /// <param name="program">The program, which is whole (<see cref="PreparedProgram.IsWhole"/>), of the call's mode.</param>
    /// <param name="call">What is asked for.</param>
    /// <param name="began">Takes each phase as it begins; building alone has none behind it.</param>
    /// <param name="started">Takes the program as it has been started, before its phase begins.</param>
    /// <param name="ended">Takes each case as it ends (<see cref="TestRun.Run"/>).</param>
    /// <param name="stop">Stops the run with every process that it started.</param>
    /// <returns>The result.</returns>
    internal virtual async Task<RunResult> Run(PreparedProgram program, RunCall call, Action<RunPhase> began, Action<RanProgram> started, Action<TestOutcome> ended, CancellationToken stop)
    {
        var begun = DateTimeOffset.UtcNow;
        var start = Stopwatch.GetTimestamp();
        var limits = new TestLimits();
        (FileStream Executable, BuiltProgram Built)? standing = null;
        string? run = null;
        RanProgram? ran = null;
        var cases = program.Tests is { } tests ? Chosen(tests.Catalog, call) : [];
        if (call is TestCall && cases.Length == 0)
        {
            return End(RunEnd.NoneChosen);
        }

        try
        {
            stop.ThrowIfCancellationRequested(); // One that was stopped while it waited starts nothing.
            standing = program.Standing();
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

            using (var executable = standing.Value.Executable)
            {
                if (call is BuildCall)
                {
                    return End(RunEnd.Built) with { Executable = (executable.Name, executable.Length) };
                }

                if (call is ProgramCall asked)
                {
                    run = this.folder!.NewRun();
                    Func<SafeHandle?>? input = null;
                    if (asked.Input is not null)
                    {
                        var given = Path.Combine(run, "stdin"); // A file, as by `program < file`: nobody waits for a program that does not read.
                        File.WriteAllText(given, asked.Input);
                        input = () => File.OpenHandle(given);
                    }

                    using var child = new JobProcess(executable.Name, asked.Arguments, program.Directory, null, input);
                    ran = new(executable.Name, run);
                    started(ran);
                    began(RunPhase.Running);
                    ran.End = await ChildRun.Run(child, new(ran.Stdout.File, ran.Stdout.Take), new(ran.Stderr.File, ran.Stderr.Take), RanProgram.Bounds.LogBytes, new(limits), ran.Started, asked.Limit, TestSettings.Duration(RanProgram.Bounds.RecoveryGrace), stop);
                }
                else
                {
                    began(RunPhase.Running);
                    run = this.folder!.NewRun();
                    var programs = new Dictionary<TestCatalog, TestProgram> { [program.Tests!.Catalog] = new(executable.Name, program.Directory, program.Tests.Settings) };
                    await TestRun.Run(cases, programs, limits, run, run, TestProcess.Inherited(), ended, stop);
                }

                var stopped = ran is null ? Array.Exists(cases, static x => x.Termination == "cancelled") : ran.End!.End == ChildEnd.Cancelled;
                return End(stopped ? RunEnd.Stopped : RunEnd.Ran);
            }
        }
        catch (Exception ex) when (DiagnosticFaults.IsCancellation(ex, stop))
        {
            // Stopped while it was built: TestRun.Run returns where it is stopped.
            Array.ForEach(cases, static x => x.Termination = "cancelled");
            return End(RunEnd.Stopped);
        }
        catch (Exception ex) when (ran is not null)
        {
            // Nobody knows its end, but it was started, and what it did stands. Its job has ended its processes.
            ran.End = new(ChildEnd.ReadFailed, ran.Ran, null, Recovered: true, ex, 0, 0, default);
            return End(RunEnd.Ran);
        }
        catch (Exception ex)
        {
            return NativeToolchain.IsToolchainFailure(ex) ? End(RunEnd.Failed) with { Text = ex.Message } : End(RunEnd.Failed) with { Fault = ex };
        }

        RunResult End(RunEnd end) => new(end, cases, begun, Stopwatch.GetElapsedTime(start)) { Built = standing?.Built, Folder = run, Program = ran, Limits = limits };
    }

    private static TestOutcome[] Chosen(TestCatalog catalog, RunCall call)
        => call is TestCall { Choice: var choice } ? [.. TestRun.Choose(catalog, choice).Where(static x => x.Selected)] : [];
}
