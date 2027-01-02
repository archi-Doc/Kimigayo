// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Build;
using Kimi.Compiler;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

/// <summary>The run of chosen cases (TestRun) without kimi test's command. Each case is TestProcessRecoveryTest's process probe, which ends at once and
/// reports nothing, but in the row that needs a passing case.</summary>
public sealed class TestRunTest : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("kimi-run-").FullName;

    // A run whose fault left a case before its logs were read may hold the folder for a moment: a sharing failure is tried again, up to 30 s.
    public void Dispose()
    {
        for (var start = Stopwatch.StartNew(); ;)
        {
            try
            {
                TestFolder.Delete(this.directory);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && start.Elapsed < TimeSpan.FromSeconds(30))
            {
                Thread.Sleep(100);
            }
        }
    }

    // IMPL 20.6.4: what the runner cannot classify in a case, or what the reader of `ended` throws, ends only that case: it is the case's fault, the
    // first one where both happen, each case is told once, with its last word, and the later case runs. A deadline that does not parse leaves the worker
    // after the launch, a grace that does not before it (TestProcessRecoveryTest.RunRecordsNothingForAnExceptionItDoesNotClassify).
    [Theory]
    [InlineData("0s", "30s", false, true, "runnerError")]
    [InlineData("30s", "0s", false, false, "notStarted")]
    [InlineData("30s", "30s", true, true, "normal")]
    [InlineData("0s", "30s", true, true, "runnerError")]
    public async Task AFaultEndsOnlyItsCaseAndEachIsToldOnce(string timeout, string grace, bool readerThrows, bool started, string termination)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        using var ready = this.Ready(out var environment);
        var (first, second) = (Outcome("first"), Outcome("second"));
        var thrown = new InvalidOperationException("The reader failed.");
        var told = new List<(string Name, string Termination)>();
        var run = this.Run([first, second], new() { Timeout = timeout, RecoveryGrace = grace }, environment, Ended, TestContext.Current.CancellationToken);
        await run;

        Assert.Equal([("first", termination), ("second", "normal")], told);
        Assert.Equal((started, termination), (first.Started, first.Termination));
        Assert.True(timeout == "0s" || grace == "0s" ? first.Fault is InvalidDataException : ReferenceEquals(thrown, first.Fault), first.Fault?.ToString());
        Assert.True(second.Started);
        Assert.Null(second.Fault);

        void Ended(TestOutcome outcome)
        {
            told.Add((outcome.Test.Name, outcome.Termination));
            if (readerThrows && outcome == first)
            {
                throw thrown;
            }
        }
    }

    // The run's own cancellation is no fault, whoever lets its exception pass, and the run returns as it always does: the cases that never began say so
    // and are not told. A fault that the cancelled case had before is kept, so that its reader can record it (IMPL 20.6.4's order is the reader's), and so
    // is the word that it was told with, also where it could not be launched.
    [Theory]
    [InlineData("0s", "30s", true, "runnerError")]
    [InlineData("30s", "0s", false, "notStarted")]
    [InlineData("30s", "30s", true, "normal")]
    public async Task ACancelledRunKeepsItsFaultsAndEndsTheRest(string timeout, string grace, bool started, string termination)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows job management test.");
        using var ready = this.Ready(out var environment);
        using var cancellation = new CancellationTokenSource();
        TestOutcome[] chosen = [Outcome("first"), Outcome("second"), Outcome("third")];
        var told = new List<string>();
        await this.Run(chosen, new() { Timeout = timeout, RecoveryGrace = grace }, environment, Ended, cancellation.Token);

        Assert.Equal(["first"], told);
        Assert.Equal(termination == "normal" ? null : typeof(InvalidDataException), chosen[0].Fault?.GetType());
        Assert.Equal([(started, termination), (false, "cancelled"), (false, "cancelled")], chosen.Select(static x => (x.Started, x.Termination)));
        Assert.Equal(130, chosen[2].ExitCode);

        void Ended(TestOutcome outcome)
        {
            told.Add(outcome.Test.Name);
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
        }
    }

    // A passing case's output is named and there when the case is told, and stays until the reader drops it; kimi test's own reader does
    // (TestCommand.DropLogs). `filter` chooses by a part of the full name (IMPL 20.6.2).
    [Fact]
    public async Task APassingCasesOutputIsItsReaders()
    {
        var c = TestExecutionAnalysisTest.Analyze("#Test\nfunc passes()\n    Console.writeLine(\"heard\")\n    $expect(true)\n#Test\nfunc passes_not() => $expect(false)\n#Test\nfunc other() => ()");
        var heard = new List<(string Name, int Exit, string Text)>();
        var outcomes = await this.BuildAndRun(c, "passes", x => heard.Add((x.Test.Name, x.ExitCode, File.ReadAllText(x.Stdout!))));
        Assert.Equal([("other", false), ("passes", true), ("passes_not", true)], outcomes.Select(static x => (x.Test.Name, x.Selected)));
        Assert.Equal([("passes", 0, "heard\n"), ("passes_not", 1, string.Empty)], heard);
        Assert.Equal("heard\n", File.ReadAllText(outcomes[1].Stdout!));
    }

    // A record's payload has at most 65,504 bytes: an Abort whose place is a longer text is told without it, and is an Abort all the same.
    [Theory]
    [InlineData(65504, true)]
    [InlineData(65505, false)]
    public async Task AnAbortWhosePlaceIsTooLongIsToldWithoutIt(int bytes, bool told)
    {
        var name = new string('a', bytes - ":2:18".Length);
        var c = TestExecutionAnalysisTest.Analyze("#Test\nfunc aborts() => $abort(\"x\")", name);
        var outcome = Assert.Single(await this.BuildAndRun(c, null, static _ => { }));
        Assert.Empty(outcome.Errors);
        Assert.Equal("abort", outcome.Termination);
        Assert.Equal(told ? (name, 2, 18) : null, outcome.TerminationLocation);
    }

    // A case of a catalog of its own, named by its function, so that each has its own settings.
    private static TestOutcome Outcome(string name)
    {
        var c = TestExecutionAnalysisTest.Analyze($"#Test\nfunc {name}() => ()");
        c.Tests.Discover(c);
        return Assert.Single(TestRun.Choose(c.Tests, new(c.Tests.Cases[0].CaseId, null)));
    }

    // One case after the other; the settings are the first case's, the later ones have the defaults.
    private Task Run(TestOutcome[] chosen, TestSettings settings, SortedDictionary<string, string> environment, Action<TestOutcome> ended, CancellationToken cancellationToken)
    {
        var executable = Path.ChangeExtension(typeof(TestProcessRecoveryTest).Assembly.Location, ".exe");
        var programs = chosen.ToDictionary(static x => x.Catalog, x => new TestProgram(executable, this.directory, x == chosen[0] ? settings : new()));
        return TestRun.Run(chosen, programs, new() { Jobs = 1 }, this.directory, this.directory, environment, ended, cancellationToken);
    }

    // Builds a test program without optimization and runs the cases that the filter chooses, one after the other.
    private async Task<TestOutcome[]> BuildAndRun(Compilation c, string? filter, Action<TestOutcome> ended)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
        c.Tests.Discover(c);
        c.Project.Directory = this.directory;
        var paths = ArtifactPaths.Create(Path.Combine(this.directory, "tests.ll"), "O0", TargetProfile.Windows);
        Assert.True(EmissionArtifacts.Publish(c, paths), MinimalEmissionTest.Describe(c));
        await NativeToolchain.Build(c.Project, paths, static (_, _) => { }, TestContext.Current.CancellationToken);
        var outcomes = TestRun.Choose(c.Tests, new(null, filter)).ToArray();
        await TestRun.Run(
            [.. outcomes.Where(static x => x.Selected)],
            new Dictionary<TestCatalog, TestProgram> { [c.Tests] = new(paths.Executable, this.directory, new() { Timeout = "10m", RecoveryGrace = "60s" }) }, // No case loops; a busy machine starts one late, and clears away behind it late, too.
            new() { Jobs = 1 },
            this.directory,
            this.directory,
            TestProcess.Inherited(),
            ended,
            TestContext.Current.CancellationToken);
        return outcomes;
    }

    // The probe's environment, and the event that it sets before it ends.
    private EventWaitHandle Ready(out SortedDictionary<string, string> environment)
    {
        var name = "kimi-run-ready-" + Path.GetFileName(this.directory);
        environment = TestProcess.Inherited();
        environment["KIMI_TEST_PROCESS_PROBE"] = "exit";
        environment["KIMI_TEST_PROCESS_READY"] = name;
        return new(initialState: false, EventResetMode.ManualReset, name);
    }
}
