// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Execution;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

// The runs of one server (Executions) by themselves: the test is the worker, and its host (StepHost) builds and runs nothing. Whatever is done to them, each one ends.
public sealed class ExecutionsTest : IAsyncDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("kimi-runs-").FullName;
    private readonly StepHost host;
    private Executions executions;

    public static MatrixTheoryData<string, bool> Phases => new(["waiting", "checking", "behind", "building", "running", "ended"], [false, true]);

    public ExecutionsTest()
    {
        this.host = new(this.directory);
        this.executions = new(this.host);
    }

    public async ValueTask DisposeAsync()
    {
        await this.executions.DisposeAsync();
        Directory.Delete(this.directory, true);
    }

    // The same question finds the run that goes on, and the later request ends with it and as it, not before; one that has ended answers at once. `again` runs anew with the
    // program that is there, and once: a repeated one finds the newer result.
    [Fact]
    public async Task TheSameQuestionHasOneRun()
    {
        var (first, second) = (this.Turn("s"), this.Turn("s"));
        Assert.Equal((first, first), (this.executions.ActualOf(first), this.executions.ActualOf(second)));
        await this.host.Pass("building");
        var running = await this.host.At("running");
        Assert.False(second.End.IsCompleted);
        running.Go();
        Assert.Same(await this.Ended(first), await this.Ended(second));
        var third = this.Turn("s");
        Assert.Same(await this.Ended(first), await this.Ended(third));

        var fourth = this.Turn("s", again: third.Number);
        Assert.Equal((fourth, first.Program), (this.executions.ActualOf(fourth), fourth.Program));
        Assert.Same(fourth, this.executions.ActualOf(this.Turn("s", again: first.Number))); // While it runs.
        await this.host.Pass("building", "running");
        await this.Ended(fourth);
        Assert.Same(fourth, this.executions.ActualOf(this.Turn("s", again: first.Number)));
        Assert.Same(fourth, this.executions.ActualOf(this.Turn("s")));

        // The numbers of this server, and no others.
        Assert.Equal((4, null, null, null, null), (this.executions.CountOf(fourth.Number), this.executions.CountOf("x" + fourth.Number), this.executions.CountOf(fourth.Number[..5] + "99"), this.executions.CountOf(fourth.Number[..5] + "0"), this.executions.CountOf("4")));
        Assert.Equal((third, null), (this.executions.Find(third.Number), this.executions.Find(fourth.Number[..5] + "99")));
    }

    // Each member of the question makes another one of it: also the folder, where two have one content.
    [Fact]
    public void AnotherQuestionIsAnotherRun()
    {
        var question = this.Question("s");
        RunQuestion[] all = [question, question with { Project = this.Question("s", "Bpp").Project }, question with { SnapshotId = "t" }, question with { Target = "u" }, question with { Debug = true }, question with { Call = new TestCall(new(null, "f")) }, question with { Call = new TestCall(new("c", null)) }, question with { Call = new BuildCall() }, question with { Call = new ProgramCall(TimeSpan.FromSeconds(30)) }, question with { Call = new ProgramCall(TimeSpan.FromSeconds(60)) }];
        var asked = Array.ConvertAll(all, x =>
        {
            var execution = this.Open();
            Assert.True(this.executions.Ask(execution, new(x, true, false, default, "s", []), null));
            return execution;
        });
        Array.ForEach(asked, x => this.executions.Close(x, new(new Preparation(PreparationEnd.NoneChosen))));
        Assert.All(all.Zip(asked), x =>
        {
            var later = this.Open();
            Assert.False(this.executions.Ask(later, new(x.First, false, false, default, "s", []), null));
            Assert.Same(x.Second, this.executions.ActualOf(later));
        });
    }

    // The program of a unit does whatever is asked of it, so what is built alone is started without a build; that of the other unit is another one. What was built alone is never an
    // earlier result: the next one who asks for it has a run of his own, which looks whether it is there.
    [Fact]
    public async Task ABuildAndARunHaveOneProgram()
    {
        var (build, run, test) = (new BuildCall(), new ProgramCall(TimeSpan.FromSeconds(1)), TestCall.All);
        var built = this.Turn("s", call: build);
        Assert.Same(built, this.executions.ActualOf(this.Turn("s", call: build))); // As long as it goes on.
        await this.host.Pass("building");
        var result = (await this.Ended(built)).Result!;
        Assert.Equal((RunEnd.Built, true), (result.End, File.Exists(result.Executable!.Value.Path)));
        var (started, tested, again) = (this.Turn("s", call: run), this.Turn("s", call: test), this.Turn("s", call: build));
        Assert.Equal((built.Program, built.Number, null), (started.Program, started.MadeFor, tested.MadeFor));
        Assert.Equal((again, built.Program), (this.executions.ActualOf(again), again.Program));
        await this.host.Pass("building", "running", "building", "running", "building");
        var ran = (await this.Ended(started)).Result!.Program!;
        Assert.Equal((0U, null, RunEnd.Built), (ran.End!.ExitCode, tested.Ran, (await this.Ended(again)).Result!.End));
        Assert.Same(started, this.executions.ActualOf(this.Turn("s", call: run)));
        Assert.Same(ran, started.Ran);
    }

    // An end that says nothing of the tests is no answer to the one who asks again: a refusal, a failure of the host, a check that faulted, a stop before a case had ended. A program that
    // was started did something, however it ended.
    [Theory]
    [InlineData("stopped", false)]
    [InlineData("rejected", true)]
    [InlineData("none chosen", true)]
    [InlineData("not generated", true)]
    [InlineData("ran", true)]
    [InlineData("not built", true)]
    [InlineData("stopped as it ran", false)]
    [InlineData("stopped behind a case", true)]
    [InlineData("stopped as the program ran", true)]
    [InlineData("the program was lost", true)]
    [InlineData("built", false)]
    [InlineData("faulted", false)]
    [InlineData("refused", false)]
    [InlineData("no host", false)]
    [InlineData("no folder", false)]
    [InlineData("the host failed", false)]
    public async Task OnlyAnEndThatSaysSomethingIsFoundAgain(string end, bool found)
    {
        var first = this.Open();
        this.executions.Ask(first, new(this.Question("s"), true, false, default, "s", []), null);
        var outcome = end == "faulted" ? CheckOutcome.Faulted : CheckOutcome.Completed;
        first.Check = new(new("s", "c", outcome, false, [], [], []), [], TestPresence.Yes, false);
        ExecutionEnd how = end switch
        {
            "stopped" => new(),
            "rejected" or "faulted" => new(new Preparation(PreparationEnd.Rejected)),
            "none chosen" => new(new Preparation(PreparationEnd.NoneChosen)),
            "not generated" => new(new Preparation(PreparationEnd.NotGenerated)),
            "no host" => new(new Preparation(PreparationEnd.NoHost)),
            "no folder" => new(new Preparation(PreparationEnd.Failed)),
            "refused" => new(Fault: new InvalidOperationException()),
            "stopped as the program ran" => new(Result: new(RunEnd.Stopped, [], default, default) { Program = new("x", "y") }),
            _ => new(Result: new(end switch { "ran" or "the program was lost" => RunEnd.Ran, "built" => RunEnd.Built, "not built" => RunEnd.NotBuilt, "the host failed" => RunEnd.Failed, _ => RunEnd.Stopped }, [], default, default)),
        };
        CaseEnd[] cases = end switch { "stopped as it ran" => [CaseEnd.Stopped], "stopped behind a case" => [CaseEnd.Passed, CaseEnd.Stopped], _ => [] };
        Array.ForEach(cases, x => first.Ended.Enqueue(new(null!, x, [], null, null, null, null)));
        this.executions.Close(first, how);
        var second = this.Turn("s");
        Assert.Equal(found ? first : second, this.executions.ActualOf(second));
        if (!found)
        {
            await this.host.Pass("building", "running");
        }

        await this.Ended(second);
    }

    // With the real preparation: where the server's folder could not be made, the same question prepares anew, and what is kept of a run holds no part of its analysis.
    [Fact]
    public async Task APreparationThatFailedIsMadeAnewAndHoldsNoCompilation()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The host runs the Windows target's executables.");
        var question = this.Question("s") with { Target = TargetProfile.Windows.Target };
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.GetDirectoryName(question.Project.Value)!).FullName, "main.kimi"), "#Test\nfunc works() => $expect(true)\n");
        File.WriteAllText(question.Project.Value, $"OutputKind=\"Library\" Optimization=\"O0\" Targets={{\"{question.Target}\"}}");
        var (session, root) = (new Session(question.Project), Path.Combine(this.directory, "root"));
        File.WriteAllText(root, string.Empty);
        using var real = new ExecutionHost(root);
        var failed = this.Open();
        var how = Prepare(failed, real);
        Assert.Equal(PreparationEnd.Failed, how.End);
        this.executions.Close(failed, new(how));
        File.Delete(root);

        this.host.Stands = static _ => false;
        var made = this.Open();
        this.executions.Begin(made, Prepare(made, this.host).Program!, Read);
        Assert.Equal(RunEnd.Ran, (await this.Ended(made)).Result!.End);
        GC.Collect();
        Assert.Equal((false, true, 1), (this.host.Compilation!.IsAlive, made.Check!.Document.Accepted, made.Program!.Tests!.Catalog.Cases.Count));

        Preparation Prepare(RunExecution execution, ExecutionHost host)
        {
            Assert.True(this.executions.Ask(execution, new(question, true, false, default, "s", []), null));
            (var preparation, execution.Check) = session.PrepareRun(session.Take(), question.Target, false, TestCall.All, host, TestContext.Current.CancellationToken);
            return preparation;
        }
    }

    // In one folder one run goes on at a time, whatever file of it is the project and however it is spelled; the last waits for all before it, also where the one between them
    // was stopped and ends first. Another folder's runs beside them.
    [Fact]
    public async Task OneAtATimeRunsInAFolder()
    {
        var folder = OperatingSystem.IsWindows() ? "APP" : "App";
        var (first, second, third) = (this.Turn("1"), this.Turn("2"), this.Turn("3", project: folder));
        Assert.Same(first.Program, (await this.host.At("building")).Program);
        var other = this.Turn("4", project: "Bpp");
        var beside = await this.host.At("building");
        Assert.Same(other.Program, beside.Program);
        Assert.Equal([ExecutionPhase.Building, ExecutionPhase.Behind, ExecutionPhase.Behind, ExecutionPhase.Building], new[] { first, second, third, other }.Select(static x => x.Phase));
        this.executions.Stop(second);
        Assert.Equal((RunEnd.Stopped, 0), ((await this.Ended(second)).Result!.End, second.Ended.Count));
        beside.Go();
        Assert.Same(other.Program, (await this.host.At("running")).Program); // And not the third's building.
        this.executions.Stop(first);
        await this.Ended(first);
        Assert.Same(third.Program, (await this.host.At("building")).Program);
    }

    // Nobody has the number of a run whose request was cancelled before its turn: it never begins, and it has ended. So has one that was stopped then.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatEndsBeforeItsTurnNeverBegins(bool cancelled)
    {
        using var request = new CancellationTokenSource();
        var execution = this.executions.Open(request.Token);
        if (cancelled)
        {
            request.Cancel();
        }
        else
        {
            this.executions.Stop(execution);
            Assert.True(execution.End.IsCompleted);
        }

        Assert.False(this.executions.TakeUp(execution));
        Assert.Equal((true, true, null), (execution.End.IsCompleted, execution.Stop.IsCancellationRequested, execution.Subject));
    }

    // Stopped between its turn's beginning and its question, it does not take that stop to the run that goes on.
    [Fact]
    public async Task AStopInItsTurnIsItsOwn()
    {
        var first = this.Turn("s");
        await this.host.At("building");
        var second = this.Open();
        this.executions.Stop(second);
        Assert.Throws<OperationCanceledException>(() => this.executions.Ask(second, new(this.Question("s"), true, false, default, "s", []), null));
        this.executions.Close(second, new());
        var third = this.Turn("s");
        Assert.False(first.Stop.IsCancellationRequested);
        this.executions.Stop(third); // This one leads to the first.
        Assert.True(first.Stop.IsCancellationRequested);
        Assert.Equal(RunEnd.Stopped, (await this.Ended(third)).Result!.End);
    }

    // A host that throws, and a run whose folder is gone as it is measured, end as any other, and the next one of the project's folder begins.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEndComesWhateverHappens(bool throws)
    {
        this.host.Gives = (_, output) =>
        {
            Directory.Delete(output);
            return throws ? throw new InvalidOperationException("The host throws.") : new(RunEnd.Ran, [], default, default) { Folder = output };
        };
        var (first, second) = (this.Turn("1"), this.Turn("2"));
        await this.host.Pass("building", "running");
        Assert.Equal(throws ? "The host throws." : null, (await this.Ended(first)).Fault?.Message);
        await this.host.Pass("building", "running");
        await this.Ended(second);
    }

    // Of each project sixteen that have ended are kept. The oldest goes, with the numbers that lead to it, which do not count, and with its folders; so it is with those that
    // never had a project.
    [Fact]
    public async Task SixteenOfAProjectAreKept()
    {
        var (other, oldest) = (await this.Whole("s", "Bpp"), await this.Whole("0"));
        var leads = Enumerable.Range(0, 3).Select(_ => this.Turn("0")).ToArray();
        for (var i = 1; i < 16; i++)
        {
            await this.Whole($"{i}");
        }

        Assert.All([oldest, .. leads], x => Assert.Same(x, this.executions.Find(x.Number)));
        string[] folders = [.. oldest.Folders];
        Assert.All(folders, static x => Assert.True(Directory.Exists(x)));
        await this.Whole("16");
        Assert.All([oldest, .. leads], x => Assert.Null(this.executions.Find(x.Number)));
        Assert.All(folders, static x => Assert.False(Directory.Exists(x)));
        Assert.Same(other, this.executions.Find(other.Number));
        Assert.Equal(oldest.Count, this.executions.CountOf(oldest.Number)); // It was given, and is only older.
        Assert.Equal((17, 17), (Directory.GetDirectories(this.directory, "p*").Length, Directory.GetDirectories(this.directory, "r*").Length));

        var refused = this.Open();
        this.executions.Close(refused, new(Fault: new InvalidOperationException()));
        for (var i = 0; i < 16; i++)
        {
            Assert.Same(refused, this.executions.Find(refused.Number));
            this.executions.Close(this.Open(), new(Fault: new InvalidOperationException()));
        }

        Assert.Null(this.executions.Find(refused.Number));
    }

    // The one that ends is the last, also where sixteen others began behind it and ended before it: neither it nor its folders go, but the one that ended first.
    [Fact]
    public async Task TheLastToEndStaysHoweverEarlyItBegan()
    {
        this.executions = new(this.host) { MaximumBytes = 10 };
        var early = this.Turn("0", bytes: 40);
        var others = Enumerable.Range(1, 16).Select(x =>
        {
            var other = this.Open();
            this.executions.Ask(other, new(this.Question($"{x}"), true, false, default, "s", []), null);
            this.executions.Close(other, new(new Preparation(PreparationEnd.Rejected)));
            return other;
        }).ToArray();
        await this.host.Pass("building", "running");
        await this.Ended(early);
        Assert.Equal((early, null, others[1]), (this.executions.Find(early.Number), this.executions.Find(others[0].Number), this.executions.Find(others[1].Number)));
        Assert.Equal((2, true), (early.Folders.Count(), early.Folders.All(Directory.Exists)));
        Assert.Same(early, this.executions.ActualOf(this.Turn("0")));
    }

    // Beyond the bytes of a project the older ones lose their folders and keep their answer, the newest never. A program that a newer one has stays; and a question whose program
    // is gone is prepared anew.
    [Fact]
    public async Task TheOlderOnesLoseTheirFolders()
    {
        this.executions = new(this.host) { MaximumBytes = 100 };
        var (first, second) = (await this.Whole("1", bytes: 40), await this.Whole("2", bytes: 40)); // Each with a run of 30 bytes.
        Assert.Equal((0, 2), (first.Folders.Count(), second.Folders.Count()));
        Assert.Equal(RunEnd.Ran, (await this.Ended(first)).Result!.End);
        var program = second.Program!;
        var third = await this.Whole("2", again: second.Number);
        Assert.Equal((0, program), (second.Folders.Count(), third.Program));
        Assert.Equal((1, 1, true), (Directory.GetDirectories(this.directory, "p*").Length, Directory.GetDirectories(this.directory, "r*").Length, program.IsWhole));

        var anew = await this.Whole("1", again: first.Number, bytes: 500);
        Assert.Equal((0, 2), (third.Folders.Count(), anew.Folders.Count()));
        Assert.Equal((1, 1), (Directory.GetDirectories(this.directory, "p*").Length, Directory.GetDirectories(this.directory, "r*").Length));
    }

    // Stopped, or the server's end, wherever it is: it ends, no step stands any more, and the host goes behind the last. What is opened behind the end has ended.
    [Theory]
    [MemberData(nameof(Phases))]
    public async Task AStopAndTheServersEndEndAll(string phase, bool server)
    {
        var first = phase == "behind" ? this.Turn("1") : null;
        var execution = phase == "waiting" ? this.executions.Open(TestContext.Current.CancellationToken) : phase == "checking" ? this.Open() : this.Turn("2");
        string[] steps = phase switch { "behind" or "building" => ["building"], "running" => ["building", "running"], "ended" => ["building", "running", string.Empty], _ => [] };
        await this.host.Pass([.. steps.SkipLast(1)]);
        if (phase == "ended")
        {
            await this.Ended(execution);
        }
        else if (steps.Length != 0)
        {
            await this.host.At(steps[^1]);
        }

        if (phase == "checking")
        {
            execution.Stop.Token.Register(() => this.executions.Close(execution, new())); // As its turn does.
        }

        if (server)
        {
            await this.executions.DisposeAsync();
            Assert.Equal((true, true), (execution.End.IsCompleted, first?.End.IsCompleted != false));
        }
        else
        {
            this.executions.Stop(execution);
        }

        var end = await this.Ended(execution);
        Assert.Equal((phase == "ended" ? RunEnd.Ran : phase is "waiting" or "checking" ? null : RunEnd.Stopped, null), (end.Result?.End, end.Fault));
        Assert.Equal((first is null || server ? 0 : 1, server), (this.host.Inside, this.host.IsDisposed));
        Assert.Equal(phase != "ended", execution.Stop.IsCancellationRequested); // One that has ended was not asked to stop.
        Assert.Equal(server, this.executions.Open(TestContext.Current.CancellationToken).End.IsCompleted);
    }

    // Where a step does not hear the stop in time, the host stays: its folder is the next server's.
    [Fact]
    public async Task AHostWithAStepThatStandsStays()
    {
        this.executions = new(this.host) { Patience = TimeSpan.Zero };
        this.host.IsDeaf = true;
        var execution = this.Turn("s");
        var step = await this.host.At("building");
        await this.executions.DisposeAsync();
        Assert.Equal((false, true, false), (this.host.IsDisposed, execution.Stop.IsCancellationRequested, execution.End.IsCompleted));
        step.Go();
        await this.host.Pass("running");
        await this.Ended(execution);
    }

    private static RanCase Read(TestOutcome x) => new(x, x.Started ? CaseEnd.Passed : CaseEnd.NotBegun, [], null, null, null, null);

    private RunQuestion Question(string state, string project = "App") => new(SourceIdentity.FromPath(Path.Combine(this.directory, project, "App.kimiproj")), state, "t", false, TestCall.All);

    private async Task<ExecutionEnd> Ended(RunExecution execution) => await execution.End.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);

    private RunExecution Open()
    {
        var execution = this.executions.Open(default);
        Assert.True(this.executions.TakeUp(execution));
        return execution;
    }

    // A request's turn: it finds its answer, or runs on the program that is there, or on a new one.
    private RunExecution Turn(string state, string project = "App", string? again = null, int bytes = 0, RunCall? call = null)
    {
        var (execution, asked) = (this.Open(), call ?? TestCall.All);
        if (this.executions.Ask(execution, new(this.Question(state, project) with { Call = asked }, true, false, default, "s", []), again is null ? null : this.executions.CountOf(again)))
        {
            this.executions.Begin(execution, execution.Program ?? this.host.Make(asked is TestCall ? new() : null, Path.Combine(this.directory, project), bytes), Read);
        }

        return execution;
    }

    // One that runs to its end and leaves thirty bytes.
    private async Task<RunExecution> Whole(string state, string project = "App", string? again = null, int bytes = 0)
    {
        this.host.Gives = static (_, output) =>
        {
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(output, "case")).FullName, "stdout"), new byte[30]);
            return new(RunEnd.Ran, [], default, default) { Folder = output };
        };
        var execution = this.Turn(state, project, again, bytes);
        await this.host.Pass("building", "running");
        await this.Ended(execution);
        return execution;
    }
}
