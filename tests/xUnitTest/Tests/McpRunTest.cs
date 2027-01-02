// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Text.Json;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Execution;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The runs of an AI's tests beside its other requests (RunTool), over today's server and tools: who answers, what is held, what is told. The host builds and runs nothing (StepHost), each
// step of it stands until the test lets it go, and the half minute is over when the test says so; the last test alone has the real host.
public sealed partial class McpRunTest : IDisposable
{
    private const string Works = "#Test\nfunc works() => $expect(true)\n";
    private const string Settings = "OutputKind=\"Library\" Optimization=\"O0\" Targets={\"x86_64-pc-windows-msvc\"}";
    private const string NotHere = "The host runs the Windows target's executables.";

    private readonly string directory = Directory.CreateTempSubdirectory("kimi-mcp-run-").FullName;

    public void Dispose() => TestFolder.Delete(this.directory);

    // In each phase, the clock, the run's end, a stop, the client's cancellation and the end of the input, each first and each behind each: one answer for each request or none, the
    // one of what came first; whatever comes, no step stands at the end, the host is gone behind the last, and each run has ended.
    [Fact]
    public async Task EachRequestHasOneAnswerWhateverComesFirst()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        string[] events = ["clock", "end", "stop", "cancel", "input"];
        var all = from phase in new[] { "Waiting", "Checking", "Behind", "Building", "Running", "Ended" }
                  from first in events
                  from second in events.Prepend(null)
                  where first != "input" || second is null
                  select (phase, first, second);
        await Parallel.ForEachAsync(all, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, async (x, _) =>
        {
            try
            {
                await this.Play(x.phase, [x.first, .. x.second is null ? [] : new[] { x.second }]);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(x.ToString(), ex);
            }
        });
    }

    // Asked on, stopped and pinged while the worker stands in a try, which read the files behind the run: nothing of them needs it.
    [Fact]
    public async Task ARunIsAskedAndStoppedBesideATry()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        await site.Run(new { });
        await site.Host.Pass("checking");
        await site.Host.At("building");
        site.Holds = true;
        await site.Client.SendAsync(site.Client.Try());
        await site.Entered();
        var asked = await site.Run(new { Execution = site.Number(1) });
        site.Clock(asked.Clock).SetResult();
        Assert.Equal((asked.Id, "Building", null), Says(await site.Client.ReceiveAsync()));
        await site.Ping();
        var stop = await site.Run(new { Execution = site.Number(1), Stop = true });
        Assert.Equal(new HashSet<(int, string, bool?)> { (1, "Stopped", false), (stop.Id, "Stopped", null) }, new HashSet<(int, string, bool?)> { Says(await site.Client.ReceiveAsync()), Says(await site.Client.ReceiveAsync()) });
        site.Release();
        Assert.Equal(2, (await site.Client.ReceiveAsync()).GetProperty("id").GetInt32());
    }

    // The table of an undo (review of the design, C3): a try that read the files behind the run has the last word, also while it stands in its check as the run answers.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewerReadingHasTheLastWord(bool stands)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        await site.Told();
        site.Write("// 1\n");
        Assert.Equal(["main.kimi"], await site.Told());
        site.Write(string.Empty); // Undone; the run reads that, and waits.
        var run = await site.Run(new { });
        await site.Host.Pass("checking");
        await site.Host.At("building");
        site.Write("// 1\n");
        site.Holds = stands;
        await site.Client.SendAsync(site.Client.Try());
        await (stands ? site.Entered() : AssertNone());
        site.Clock(run.Clock).SetResult();
        Assert.Equal((run.Id, "Building", false), Says(await site.Client.ReceiveAsync()));
        site.Release();
        await (stands ? AssertNone() : Task.CompletedTask);
        site.Write(string.Empty);
        Assert.Equal(["main.kimi"], await site.Told());

        async Task AssertNone() => Assert.Empty(Changed(McpTestClient.Read(await site.Client.ReceiveAsync()).Json));
    }

    // The rest of an older answer tells a file that the user has taken back meanwhile; the run that read it so says nothing then, or its silence would say that it stands as told.
    [Fact]
    public async Task TheRestOfAnAnswerIsNotToldOver()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        string[] names = [.. Enumerable.Range(0, 200).Select(static i => $"f{i:000}{new string('x', 196)}.kimi")];
        Write(names, "// 1\n");
        await site.Told();
        Write(names, "// 2\n");
        var (part, _) = await site.Client.TryAsync();
        Write(names[^1..], "// 1\n");
        var run = await site.Run(new { });
        await site.Host.Pass("checking");
        await site.Host.At("building");
        var told = Changed(part);
        while (part.GetProperty("part").TryGetProperty("next", out var next))
        {
            (part, _) = await site.Client.TryAsync(next);
            told = [.. told, .. Changed(part)];
        }

        Assert.Equal(names, told);
        site.Clock(run.Clock).SetResult();
        Assert.Equal((run.Id, "Building", false), Says(await site.Client.ReceiveAsync()));
        Assert.Equal([names[^1]], await site.Told());

        void Write(string[] files, string text) => Array.ForEach(files, x => File.WriteAllText(Path.Combine(site.Folder, x), text));
    }

    // A file of two projects, of which the one goes with its last state as the run's state is held, since a run that has ended brought its own back among the eight. The file was told
    // otherwise on that one, and the run, whose project was not told yet, names nothing: so the next answer names it.
    [Fact]
    public async Task AFileOfAProjectThatIsLetGoIsStillTold()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        File.Copy(site.Project, Path.Combine(site.Folder, "Bpp.kimiproj"));
        var lone = this.Lone();
        await site.Told();
        var earlier = await site.Run(new { Project = lone });
        await site.Host.Pass("checking");
        await site.Candidates(lone, 7);
        await site.Host.Pass("building", "running");
        Assert.Equal((earlier.Id, "Ran", false), Says(await site.Client.ReceiveAsync())); // The candidates' base was read behind it.

        site.Write("// 1\n");
        var run = await site.Run(new { Project = "Bpp.kimiproj" });
        await site.Host.Pass("checking");
        await site.Host.At("building");
        site.Clock(run.Clock).SetResult();
        var answer = await site.Client.ReceiveAsync();
        Assert.Equal((run.Id, "Building", true), Says(answer));
        Assert.EndsWith("App.kimiproj", Assert.Single(answer.GetProperty("result").GetProperty("released").EnumerateArray()).GetString(), StringComparison.Ordinal);
        Assert.Empty(answer.GetProperty("result").GetProperty("changed").EnumerateArray());
        Assert.Equal(["main.kimi"], await site.Told("Bpp.kimiproj"));
    }

    // The state from which a candidate is to be written is held as long as its run, and goes with it among the eight, before it: so what was tested can be applied, by the request
    // that the candidate's answer handed out.
    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task WhatWasTestedCanBeApplied(int behind)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = await site.State(), edits = new[] { new[] { new { document = "main.kimi", content = Works + "// 1\n" } } } });
        var run = await site.Run(new { site.Project, At = candidate.GetProperty("state").GetProperty("number").GetString(), Documents = new[] { "main.kimi" } });
        await site.Host.Pass("checking");
        var step = await site.Host.At("building");
        await Others(8);
        step.Go();
        await site.Host.Pass("running");
        Assert.Equal((run.Id, "Ran", false), Says(await site.Client.ReceiveAsync()));
        await Others(behind);
        Assert.Equal("Applied", (await site.Client.ApplyAsync(candidate.GetProperty("apply"))).Json.GetProperty("applied").GetString());

        async Task Others(int count)
        {
            for (var i = 0; i < count; i++)
            {
                File.AppendAllText(Path.Combine(site.Folder, "other.kimi"), "// o\n");
                await site.Told();
            }
        }
    }

    // The same with a third project between: what lets the one go is a request about that, while the run stands that will tell of the second one.
    [Fact]
    public async Task AFileOfAStateThatIsRunIsStillTold()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        File.Copy(site.Project, Path.Combine(site.Folder, "Bpp.kimiproj"));
        var lone = this.Lone();
        var @base = await site.State(lone);
        await site.Told();
        site.Write("// 1\n");
        var run = await site.Run(new { Project = "Bpp.kimiproj" });
        await site.Host.Pass("checking");
        await site.Host.At("building");
        await site.Candidates(lone, 7, @base);
        Assert.DoesNotContain(site.Protocol.Client.Held.States, static x => x.Project.Input.Value.EndsWith("App.kimiproj", StringComparison.Ordinal));
        site.Clock(run.Clock).SetResult();
        Assert.Equal((run.Id, "Building", true), Says(await site.Client.ReceiveAsync()));
        Assert.Equal(["main.kimi"], await site.Told("Bpp.kimiproj"));
    }

    // While it goes on its state is held beside the eight, however many candidates are made; behind its end the next request puts it first of them, and the answer names what goes.
    [Fact]
    public async Task AStateIsHeldBesideTheEightWhileItRuns()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        var run = await site.Run(new { });
        await site.Host.Pass("checking");
        var step = await site.Host.At("building");
        var state = Held()[0];
        var made = new List<string>();
        for (var i = 0; i < 9; i++)
        {
            site.Write($"// {i}\n");
            var (json, _) = await site.Client.TryAsync();
            made.Add(json.GetProperty("state").GetProperty("number").GetString()!);
            Assert.Equal(i < 8 ? [] : made[..1], Released(json));
        }

        Assert.Equal([.. made[1..].AsEnumerable().Reverse(), state], Held());
        step.Go();
        await site.Host.Pass("running");
        Assert.Equal((run.Id, "Ran", false), Says(await site.Client.ReceiveAsync()));
        var (next, _) = await site.Client.TryAsync(new { project = site.Project, @base = made[^1] });
        Assert.Equal([made[1]], Released(next));
        Assert.Equal([made[^1], state, .. made[2..^1].AsEnumerable().Reverse()], Held());

        string[] Held() => [.. site.Protocol.Client.Held.States.Select(static x => x.Id[..HeldStates.Digits])];

        static string[] Released(JsonElement json) => json.TryGetProperty("released", out var all) ? [.. all.EnumerateArray().Select(static x => x.GetProperty("number").GetString()!)] : [];
    }

    // A candidate that was run, applied and run again as the files has its result, and the answer calls it what this request asked for. `again` runs it anew without a check, and a number of
    // another server runs nothing.
    [Fact]
    public async Task ACandidateThatWasAppliedHasItsResult()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = await site.State(), edits = new[] { new[] { new { document = "main.kimi", content = Works + "// 1\n" } } } });
        var number = candidate.GetProperty("state").GetProperty("number").GetString();
        await site.Run(new { site.Project, At = number, Documents = new[] { "main.kimi" } });
        AssertRun(await site.Client.ReceiveAsync(), 1, number, now: false);
        Assert.Equal("Applied", (await site.Client.ApplyAsync(candidate.GetProperty("apply"))).Json.GetProperty("applied").GetString());
        await site.Run(new { });
        var files = await site.Client.ReceiveAsync();
        AssertRun(files, 1, number, now: true);
        Assert.True(files.GetProperty("result").GetProperty("at").GetDateTimeOffset() > site.Executions.Find(site.Number(1))!.Subject!.At); // When this request read them, and not the run.
        Assert.Equal((false, true), (site.Executions.Find(site.Number(1))!.Subject!.Files, site.Executions.Find(site.Number(1))!.IsAnswer));

        site.Host.Stands = static x => x == "checking"; // None comes.
        await site.Run(new { Again = site.Number(2) });
        AssertRun(await site.Client.ReceiveAsync(), 3, number, now: true);
        await site.Run(new { Again = "none-1" });
        await site.Run(new { Execution = "none-1" });
        Assert.All([await site.Client.ReceiveAsync(), await site.Client.ReceiveAsync()], static x => Assert.Equal("unknown", Says(x).Said));
        Assert.Equal((4, null), (site.Executions.CountOf(site.Number(3)), site.Executions.CountOf(site.Number(4)))); // With the test's own.

        void AssertRun(JsonElement answer, int run, string? state, bool now)
        {
            var said = answer.GetProperty("result");
            Assert.Equal((site.Number(run), "Ran", state, now), (said.GetProperty("run").GetString(), said.GetProperty("said").GetString(), said.GetProperty("state").GetString(), said.GetProperty("now").GetBoolean()));
        }
    }

    // A project that is forgotten leaves its runs: opened anew, the same question has its answer. What the window refuses and what the host throws is told, by number too where the clock
    // was first, and the same request runs then.
    [Fact]
    public async Task ARunOutlivesItsProjectAndARefusalIsTold()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        await site.Run(new { });
        Assert.Equal((1, "Ran", true), Says(await site.Client.ReceiveAsync()));
        await site.Candidates(this.Lone(), 7);
        Assert.DoesNotContain(site.Protocol.Client.Held.States, static x => x.Project.Input.Value.EndsWith("App.kimiproj", StringComparison.Ordinal));
        var again = await site.Run(new { site.Project });
        var answer = await site.Client.ReceiveAsync();
        Assert.Equal(((again.Id, "Ran", true), site.Number(1)), (Says(answer), answer.GetProperty("result").GetProperty("run").GetString()));

        site.Holds = true;
        await site.Client.SendAsync(site.Client.Try(new { project = site.Project }));
        await site.Entered();
        var refused = await site.Run(new { Project = "No.kimiproj" });
        site.Clock(refused.Clock).SetResult();
        Assert.Equal((refused.Id, "Waiting", null), Says(await site.Client.ReceiveAsync()));
        site.Release();
        await site.Client.ReceiveAsync();
        var asked = await site.Run(new { Execution = site.Number(3) });
        Assert.Equal((asked.Id, "TryException", null), Says(await site.Client.ReceiveAsync()));

        site.Host.Gives = static (_, _) => throw new InvalidOperationException("The host throws.");
        site.Write("// 1\n");
        var thrown = await site.Run(new { site.Project });
        Assert.Equal((thrown.Id, "InvalidOperationException", true), Says(await site.Client.ReceiveAsync()));
        site.Host.Gives = static (_, output) => new(RunEnd.Ran, [], default, default) { Folder = output };
        var anew = await site.Run(new { site.Project });
        Assert.Equal((anew.Id, "Ran", true), Says(await site.Client.ReceiveAsync()));
    }

    // As the input ends a run is stopped at once, though the worker stands, and none is answered: nothing of the user's begins for somebody who has gone. What was read behind it is answered.
    [Fact]
    public async Task TheEndOfTheInputStopsEachRunAndTheWorkerGoesOn()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var (folder, host) = (this.Folder("App"), new StepHost(this.Folder("App.runs")));
        File.WriteAllText(Path.Combine(folder, "App.kimiproj"), Settings);
        File.WriteAllText(Path.Combine(folder, "main.kimi"), Works);
        await using var protocol = new McpProtocol(folder, host: host);
        await using var client = new McpTestClient(protocol, patience: LspTestClient.Patience);
        await client.SendAsync(Run(false));
        await host.Pass("checking");
        await host.At("building");
        host.IsDeaf = true;
        await client.SendAsync(Run(true), client.Request("tools/list"));
        var turn = await host.At("checking"); // The worker stands in it.
        client.EndInput();
        Assert.Equal(RunEnd.Stopped, (await End(1)).Result!.End);
        turn.Go();
        Assert.Equal(3, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        Assert.Equal(RunEnd.Stopped, (await End(2)).Result!.End);

        string Run(bool debug) => client.Request("tools/call", $"\"name\":\"run\",\"arguments\":{{\"kind\":\"test\",\"debug\":{(debug ? "true" : "false")}}}");

        Task<ExecutionEnd> End(int count) => protocol.Executions.Find($"{protocol.Executions.Server}-{count}")!.End.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
    }

    // With the real host: a test that never ends, and the end of the input. No process of ours is left, and no folder.
    [Fact]
    public async Task TheEndOfTheInputEndsTheProcesses()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var root = Path.Combine(this.directory, "root");
        await using var site = new Site(this.Folder("App"), new ExecutionHost(root));
        site.Write("#Test\nfunc endless()\n    loop => ()\n", false);
        await site.Run(new { });
        await site.Ping(); // So the request was read.
        var run = site.Executions.Find(site.Number(1))!;
        Assert.True(SpinWait.SpinUntil(() => run.Phase == ExecutionPhase.Running && Directory.GetDirectories(root, "r*", SearchOption.AllDirectories).Length != 0, TimeSpan.FromMinutes(2)));
        await site.DisposeAsync();
        Assert.Equal(RunEnd.Stopped, (await run.End).Result!.End);
        Assert.Empty(Directory.GetDirectories(root)); // An executable that runs could not be deleted.
    }

    private static (int Id, string Said, bool? Tells) Says(JsonElement response)
    {
        var said = response.GetProperty("result");
        return (response.GetProperty("id").GetInt32(), said.GetProperty("said").GetString()!, said.GetProperty("tells").ValueKind == JsonValueKind.Null ? null : said.GetProperty("tells").GetBoolean());
    }

    private static string[] Changed(JsonElement json) => json.TryGetProperty("changed", out var changed) ? [.. changed.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!)] : [];

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(this.directory, name)).FullName;

    private async Task Play(string phase, string[] events)
    {
        await using var site = new Site(this.Folder($"{phase} {string.Join(' ', events)}"));
        var (client, standing) = (site.Client, new List<StepHost.Step>());
        if (phase is "Waiting" or "Behind")
        {
            // Another run stands before it, with a program of its own. Its request is cancelled, so nobody is answered by it.
            var other = await site.Run(new { Debug = true });
            standing.Add(await site.Host.At("checking"));
            await site.Cancel(other.Id);
            if (phase == "Behind")
            {
                standing[0].Go();
                standing.Add(await site.Host.At("building"));
            }
        }

        var (id, clock) = await site.Run(new { });
        await site.Ping();
        var number = site.Number(standing.Count == 0 ? 1 : 2);
        var run = site.Executions.Find(number)!;
        string[] steps = ["checking", "building", "running"];
        var passed = phase switch { "Behind" or "Building" => 1, "Running" => 2, "Ended" => 3, _ => 0 };
        await site.Host.Pass(steps[..passed]);
        switch (phase)
        {
            case "Behind":
                await client.AskAsync("tools/list"); // So its turn is over.
                break;
            case "Checking" or "Building" or "Running":
                standing.Add(await site.Host.At(phase.ToLowerInvariant()));
                break;
            case "Ended":
                Assert.Equal((id, "Ran", true), Says(await client.ReceiveAsync()));
                break;
        }

        // What each event has to bring: of the request, while nobody has answered or cancelled it, and of the one that stops.
        var (open, end) = (phase != "Ended", phase == "Ended" ? "Ran" : null);
        foreach (var what in events)
        {
            var expected = new HashSet<(int, string, bool?)>();
            bool? tells = phase == "Waiting" && what != "end" ? null : true;
            switch (what)
            {
                case "clock":
                    site.Clock(clock).TrySetResult();
                    Expect(end ?? phase);
                    break;
                case "end":
                    site.Host.Stands = static _ => false;
                    standing.ForEach(static x => x.Go());
                    await run.End.WaitAsync(LspTestClient.Patience);
                    Expect(end ??= "Ran");
                    break;
                case "stop":
                    var stop = await site.Run(new { Execution = number, Stop = true });
                    expected.Add((stop.Id, end ??= "Stopped", null));
                    Expect(end);
                    break;
                case "cancel":
                    await site.Cancel(id);
                    end ??= open && phase == "Waiting" ? "Stopped" : null; // It never begins.
                    break;
                case "input":
                    await site.DisposeAsync();
                    break;
            }

            open = false;
            var received = new HashSet<(int, string, bool?)>();
            while (received.Count < expected.Count)
            {
                Assert.True(received.Add(Says(await client.ReceiveAsync())));
            }

            Assert.Equal(expected, received);

            void Expect(string said)
            {
                if (open)
                {
                    expected.Add((id, said, tells));
                }
            }
        }

        await site.DisposeAsync();
        site.Clock(clock).TrySetResult();
        await Assert.ThrowsAnyAsync<Exception>(client.ReceiveAsync); // Nothing more was sent.
        Assert.Equal((0, true), (site.Host.Inside, site.Host.IsDisposed));
        Assert.All(new[] { 1, 2 }.Select(x => site.Executions.Find(site.Number(x))).OfType<RunExecution>(), static x => Assert.True(x.End.IsCompleted));
    }

    // A project of its own, far from the others.
    private string Lone()
    {
        var project = Path.Combine(this.Folder("Lone"), "Lone.kimiproj");
        File.WriteAllText(project, Settings);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(project)!, "main.kimi"), Works);
        return project;
    }

    // A client whose method `run` is the tool, and a project with a test.
    private sealed class Site : IAsyncDisposable
    {
        private const string Ours = "{\"jsonrpc\":\"2.0\",\"id\":\"ping\",\"method\":\"ping\"}";

        private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

        private readonly SemaphoreSlim entered = new(0);
        private readonly SemaphoreSlim go = new(0);
        private readonly ConcurrentDictionary<int, TaskCompletionSource> clocks = new();
        private readonly string server;
        private int read;
        private int sent;

        public Site(string folder, ExecutionHost? host = null)
        {
            (this.Folder, this.Project) = (folder, Path.Combine(folder, "App.kimiproj"));
            File.WriteAllText(this.Project, Settings);
            this.Write(string.Empty);
            this.Host = new(Directory.CreateDirectory(folder + ".runs").FullName);
            this.Executions = new(host ?? this.Host);
            var first = this.Executions.Open(default); // It is the test's, which has the server's digits by it.
            this.Executions.Stop(first);
            this.server = first.Number[..^1];
            this.Protocol = new(folder);
            var tool = new RunTool(this.Protocol.Client, this.Executions, () => this.Clock(this.read++).Task);
            this.Client = new(this.Answer, beside: x => x.Method switch
            {
                "run" => tool.Read(x.Params.Deserialize<RunArguments>(Options)!, x.Stop, Words),
                "tools/call" when x.Params.GetProperty("name").GetString() == RunTool.Name => tool.Call(x.Params.GetProperty("arguments"), x.Stop, static (text, json, failed) => $"{{\"content\":[{{\"type\":\"text\",\"text\":{McpProtocol.Json(text)}}}],\"structuredContent\":{json},\"isError\":{(failed ? "true" : "false")}}}"),
                _ => null,
            });
        }

        public string Folder { get; }

        public string Project { get; }

        public McpProtocol Protocol { get; }

        public McpTestClient Client { get; }

        public StepHost Host { get; }

        public Executions Executions { get; }

        /// <summary>Gets or sets a value indicating whether the worker stands once it has formed an answer.</summary>
        public bool Holds { get; set; }

        public async ValueTask DisposeAsync()
        {
            await this.Client.DisposeAsync();
            await this.Executions.DisposeAsync();
        }

        public string Number(int run) => $"{this.server}{run + 1}";

        /// <summary>Gets the clock of a request that waits, by its place among them.</summary>
        public TaskCompletionSource Clock(int request) => this.clocks.GetOrAdd(request, static _ => new());

        public void Write(string text, bool works = true) => File.WriteAllText(Path.Combine(this.Folder, "main.kimi"), (works ? Works : string.Empty) + text);

        /// <summary>Gives the project the five tests of the page.</summary>
        public void Shop()
        {
            File.WriteAllText(this.Project, Settings + " TestSources={\"tests.kimi\"} Test={Timeout=\"2s\"}");
            File.WriteAllText(Path.Combine(this.Folder, "Cart.kimi"), Cart);
            File.WriteAllText(Path.Combine(this.Folder, "tests.kimi"), CartTests);
            File.Delete(Path.Combine(this.Folder, "main.kimi"));
        }

        public async Task Ping()
        {
            await this.Client.SendAsync(Ours);
            Assert.Equal("ping", (await this.Client.ReceiveAsync()).GetProperty("id").ToString());
        }

        public async Task Cancel(int id)
        {
            await this.Client.SendAsync($"{{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{{\"requestId\":{id}}}}}");
            await this.Ping();
        }

        public async Task<(int Id, int Clock)> Run(object arguments)
        {
            var line = this.Client.Request("run", JsonSerializer.Serialize(arguments)[1..^1]);
            await this.Client.SendAsync(line);
            return (JsonElement.Parse(line).GetProperty("id").GetInt32(), this.sent++);
        }

        /// <summary>Sends a call of the tool as an AI does.</summary>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The place of its clock among those that wait. One that is refused as it is read has none.</returns>
        public async Task<int> Call(object arguments)
        {
            await this.Client.SendAsync(this.Client.Request("tools/call", $"\"name\":\"run\",\"arguments\":{JsonSerializer.Serialize(arguments)}"));
            return this.sent++;
        }

        /// <summary>Calls the tool and takes its answer.</summary>
        /// <param name="arguments">The arguments.</param>
        /// <returns>Both forms.</returns>
        public async Task<(JsonElement Json, string Text)> Ask(object arguments)
        {
            await this.Call(arguments);
            return McpTestClient.Read(await this.Client.ReceiveAsync(), "run");
        }

        public async Task Entered() => Assert.True(await this.entered.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));

        public void Release()
        {
            if (this.Holds)
            {
                this.Holds = false;
                this.go.Release();
            }
        }

        /// <summary>Checks the files as they are, and gives the names that the answer tells as changed.</summary>
        public async Task<string[]> Told(string? project = null) => Changed((await this.Client.TryAsync(new { project = project ?? this.Project })).Json);

        public async Task<string> State(string? project = null) => (await this.Client.TryAsync(new { project = project ?? this.Project })).Json.GetProperty("state").GetProperty("number").GetString()!;

        public async Task Candidates(string project, int count, string? @base = null)
        {
            @base ??= await this.State(project);
            for (var i = 0; i < count; i++)
            {
                await this.Client.TryAsync(new { project, @base, edits = new[] { new[] { new { document = "new.kimi", create = $"// {i}\n" } } } });
            }
        }

        private static (string Json, IEnumerable<string>? Named) Words(RunStanding answer)
        {
            string[] changed = answer is { TellsChanges: true, Head.Changed: { } all } ? [.. all.Select(static x => Path.GetFileName(x.File))] : [];
            var (run, head) = (answer.Run, answer.Head);
            return (JsonSerializer.Serialize(new { run = run?.Number, said = Said(), tells = head is null ? default(bool?) : answer.TellsChanges, changed, state = head?.State.Number, at = head?.At, now = head?.State.Now, released = head?.Released.Select(static x => x.Project) }), changed);

            string Said() => run is null ? "unknown" : !run.End.IsCompleted ? run.Phase.ToString() : run.End.Result is var end && end.Fault is { } fault ? fault.GetType().Name :
                end.Result?.End.ToString() ?? end.Preparation?.End.ToString() ?? "Stopped";
        }

        private (string Json, Action? Sent) Answer(McpRequest request)
        {
            var answer = this.Protocol.Answer(request);
            if (this.Holds)
            {
                this.entered.Release();
                this.go.Wait(TestContext.Current.CancellationToken);
            }

            return answer;
        }
    }
}
