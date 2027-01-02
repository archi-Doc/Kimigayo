// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// SPEC 23.2.1, 23.4, 23.5: each result of an editor's watch names the state of its project on which its unit was checked (UnitResult.Snapshot). That the state is
// that one is AnEditorsStateIsCheckedAsTheEditorSeesIt's.
public sealed partial class SnapshotTest
{
    // SPEC 23.4: what changes while the Product is checked, and is none of its inputs, takes neither its result nor its state away: the state has each input as it
    // was at the base. One that no earlier check had is there as the disk has it at the closing, a text that no adopted result has read: no opened document's.
    // A new file beside the sources is the Product's input, whose result is dropped.
    [Theory]
    [InlineData("edit", false, "open")]
    [InlineData("edit", true, "open")]
    [InlineData("save", false, "late")]
    [InlineData("save", true, "disk")]
    [InlineData("open", false, "disk")]
    [InlineData("open", true, "disk")]
    [InlineData("new", false, null)]
    [InlineData("new", true, null)]
    public async Task AnEventInTheMiddleOfACheckLeavesItsState(string what, bool again, string? text)
    {
        var project = this.WriteProject("App", "TestSources={\"tests/t.kimi\"}", ("main.kimi", Valid), ("tests/t.kimi", TestsOf("disk")));
        var (main, test, added) = (this.In("main.kimi"), this.In("tests/t.kimi"), this.In("new.kimi"));
        var product = new UnitKey(SourceIdentity.FromPath(project), UnitKind.Product, Target);
        await using var harness = new CheckSchedulerTest.SchedulerHarness();
        harness.Workspace.Runner = (snapshot, inputs, plan, source, token) =>
        {
            _ = harness.Run(snapshot, inputs, plan, source, token); // It waits in the middle of the check.
            return WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, source, token);
        };
        harness.At(0).Open(main.Value, Valid);
        if (what == "edit")
        {
            harness.Open(test.Value, TestsOf("open"));
        }

        UnitResult? former = null;
        if (again)
        {
            harness.At(250);
            await harness.RunCheckAsync();
            former = harness.Workspace.Units[product].Result!;
            harness.At(300).Change(main.Value, 2, Valid + "\n");
        }

        harness.At(550);
        await harness.RunCheckAsync(block: true, whileBlocked: Happen);
        var result = harness.Workspace.Units[product].Result;
        if (text is null)
        {
            Assert.Same(former, result);
            return;
        }

        Assert.NotSame(former, result);
        Assert.DoesNotContain(InputKey.File(test), result!.Inputs.Select(static x => x.Key));
        Assert.Equal(TestsOf(text), TextIn(result));

        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Same(result, harness.Workspace.Units[product].Result);
        var tested = harness.Workspace.Units[product with { Kind = UnitKind.Test }].Result!;
        Assert.Contains(InputKey.File(test), tested.Inputs.Select(static x => x.Key));
        Assert.Equal(TestsOf("late"), TextIn(tested));
        Assert.Equal(TestsOf(text), TextIn(result));

        void Happen()
        {
            harness.At(560);
            switch (what)
            {
                case "edit":
                    harness.Change(test.Value, 2, TestsOf("late"));
                    break;
                case "save":
                    File.WriteAllText(test.Value, TestsOf("late"));
                    harness.Watched(test.Value);
                    break;
                case "open":
                    harness.Open(test.Value, TestsOf("late"));
                    break;
                default:
                    File.WriteAllText(added.Value, Broken);
                    harness.Watched(added.Value);
                    break;
            }
        }

        string TextIn(UnitResult unit) => Encoding.UTF8.GetString(unit.Snapshot.States[InputKey.File(test)].Content!.GetBytes());
        static string TestsOf(string word) => $"{Tests}// {word}\n";
    }

    // SPEC 23.1.3, 23.5: the state on which a diagnostic was told stays the base of its repair, whatever the user types or saves behind it.
    [Fact]
    public async Task ARepairIsMadeOnTheStateOfItsResult()
    {
        const string Kept = "func keep(name: string)\n    let kept = name\n    _ = kept@move\n";
        this.WriteProject("App", string.Empty, ("main.kimi", Valid));
        var main = this.In("main.kimi");
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main.Value, Kept);
        harness.At(250);
        await harness.RunCheckAsync();
        var result = Assert.Single(harness.Workspace.Units).Value.Result!;
        harness.At(300).Change(main.Value, 2, Broken);
        File.WriteAllText(main.Value, Broken);

        var session = new Session(result.Key.Owner);
        var repair = Assert.Single(Assert.Single(result.Output.Diagnostics).Repairs!);
        var (changes, candidate) = session.Prepare(result.Snapshot, DocumentEdit.Of(repair, [.. result.Output.Sources.Select(static x => new CheckSourceEntry(x.Path, x.IsInput, null))]));
        Assert.Empty(changes.Failures);
        Assert.Equal(Kept.Replace("= name", "= name@move", StringComparison.Ordinal), candidate!.States[InputKey.File(main)].Content!.Text);
        Assert.True(session.CheckUnits(candidate, Target, null, false, TestContext.Current.CancellationToken).Document.Accepted);
    }

    // A state lives as long as a result that names it: until the unit's next one, the unit's end or the server's. After an edit of the tests alone there are two.
    [Fact]
    public async Task AStateGoesWithTheLastResultThatNamesIt()
    {
        this.WriteProject("App", Tested, ("main.kimi", Valid), ("t.kimi", Tests));
        var (main, test) = (this.In("main.kimi").Value, this.In("t.kimi").Value);
        var states = new List<WeakReference>();
        var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main, Valid);
        harness.Open(test, Tests);
        Assert.Equal((1, 1), await CheckedAsync());
        harness.Change(test, 2, Tests + "\n");
        Assert.Equal((2, 2), await CheckedAsync());
        harness.Change(test, 3, Tests);
        Assert.Equal((3, 2), await CheckedAsync());
        harness.Change(main, 2, Valid + "\n");
        Assert.Equal((4, 1), await CheckedAsync());
        harness.Close(main);
        harness.Close(test);
        Assert.Equal((4, 0), await CheckedAsync());
        harness.Open(main, Valid);
        Assert.Equal((5, 1), await CheckedAsync());
        await harness.DisposeAsync();
        Assert.Equal(0, Living());
        GC.KeepAlive(harness);

        async Task<(int Made, int Living)> CheckedAsync()
        {
            harness.At(harness.Now + 250);
            await harness.RunCheckAsync();
            Note();
            return (states.Count, Living());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Note()
        {
            foreach (var unit in harness.Workspace.Units.Values)
            {
                if (!states.Exists(x => ReferenceEquals(x.Target, unit.Result!.Snapshot.States)))
                {
                    states.Add(new(unit.Result!.Snapshot.States));
                }
            }
        }

        int Living()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return states.Count(static x => x.IsAlive);
        }
    }

    // SPEC 23.4: what only the closing reads is in the state and nowhere else: the store does not have it, and the result's inputs are those of its check.
    [Fact]
    public async Task WhatOnlyTheStateNeedsIsNotWatched()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        this.WriteLock(this.WriteProject("App", $"TestDependencies={{{Lib}}}", ("main.kimi", Valid)));
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(this.In("main.kimi").Value, Valid);
        harness.At(250);
        await harness.RunCheckAsync();
        var result = Assert.Single(harness.Workspace.Units).Value.Result!;
        Assert.True(result.Output.Accepted);
        Assert.Equal(["App", "App.kimi.lock.json", "App.kimiproj", "main.kimi"], result.Inputs.Select(static x => Path.GetFileName(x.Key.Identity.Value)).Order(StringComparer.Ordinal));
        var source = InputKey.File(Path.Combine(this.directory, "Lib", "lib.kimi"));
        Assert.Equal(Encoding.UTF8.GetBytes(Valid), result.Snapshot.States[source].Content!.GetBytes());
        Assert.Null(harness.Workspace.Store.Find(source));
    }

    // What only the closing reads is read once: the next state has the same object while the file has its time and its length, and so has a Test unit that comes to read it. An open text
    // is no file's. What neither the time nor the length tells is seen where the client tells it in the pause before a check.
    [Theory]
    [InlineData("nothing", "disk")]
    [InlineData("time", "next")]
    [InlineData("length", "longer")]
    [InlineData("told", "next")]
    [InlineData("opened", "disk")]
    public async Task WhatOnlyTheStateNeedsIsReadOnce(string what, string text)
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid + "// disk\n"));
        this.WriteLock(this.WriteProject("App", $"TestDependencies={{{Lib}}}", ("main.kimi", Valid)));
        var (main, lib) = (this.In("main.kimi").Value, Path.Combine(this.directory, "Lib", "lib.kimi"));
        var written = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(lib, written);
        var product = new UnitKey(SourceIdentity.FromPath(this.In("App.kimiproj").Value), UnitKind.Product, Target);
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main, Valid);
        var first = await CheckedAsync();
        switch (what)
        {
            case "opened":
                harness.Open(lib, Valid + "// open\n");
                harness.Change(main, 2, Valid + "\n");
                Assert.True((await CheckedAsync()).Overlay);
                harness.Close(lib);
                await CheckedAsync(); // Nobody checks App, and the store lets go of the file.
                Assert.Null(harness.Workspace.Store.Find(InputKey.File(lib)));
                break;
            case not "nothing":
                File.WriteAllText(lib, $"{Valid}// {text}\n");
                File.SetLastWriteTimeUtc(lib, what == "time" ? written.AddSeconds(1) : written);
                if (what == "told")
                {
                    harness.Watched(lib);
                }

                break;
        }

        harness.Change(main, 3, Valid + "// 3\n");
        var second = await CheckedAsync();
        Assert.Equal((what == "nothing", false, $"{Valid}// {text}\n"), (ReferenceEquals(first, second), second.Overlay, Encoding.UTF8.GetString(second.Content!.GetBytes())));
        harness.Change(main, 4, Valid + Tests);
        Assert.Same(second, await CheckedAsync());
        Assert.Same(second, harness.Workspace.Store.Find(InputKey.File(lib))!.State);

        async Task<InputState> CheckedAsync()
        {
            harness.At(harness.Now + 250);
            await harness.RunCheckAsync();
            return harness.Workspace.Units[product].Result!.Snapshot.States[InputKey.File(lib)];
        }
    }

    // SPEC 23.4: a result names its state also where nothing was checked or the check failed, and the state says so: a check on it gives the same records. A fault
    // of the compiler is the check's own, and the state is whole.
    [Theory]
    [InlineData("project", CheckOutcome.Blocked)]
    [InlineData("lock", CheckOutcome.Blocked)]
    [InlineData("document", CheckOutcome.Blocked)]
    [InlineData("fault", CheckOutcome.Faulted)]
    public async Task AResultWithoutACheckNamesItsState(string what, CheckOutcome outcome)
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        var project = this.WriteProject("App", $"Dependencies={{{Lib}}}", ("main.kimi", Valid));
        this.WriteLock(project);
        var main = this.In("main.kimi").Value;
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        switch (what)
        {
            case "project":
                this.Write("App/App.kimiproj", "OutputKind=");
                break;
            case "lock":
                this.Write("App/App.kimi.lock.json", "no lock");
                break;
            case "fault":
                harness.Workspace.Runner = (_, _, plan, _, token) =>
                    WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, new UnitInputs(TestInputs.Failing(main, new InvalidOperationException("supplier"))), token);
                break;
        }

        harness.At(0).Open(main, Valid);
        if (what == "document")
        {
            harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(main)}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Range(10, 0, 10, 0, "x")}]}}}}");
        }

        harness.At(250);
        await harness.RunCheckAsync();
        var (key, unit) = harness.Workspace.Units.First(x => x.Key.Owner == SourceIdentity.FromPath(project));
        var result = unit.Result!;
        Assert.Equal(what == "project" ? UnitKind.FailedRoot : UnitKind.Product, key.Kind);
        Assert.Equal(outcome, result.Output.Outcome);
        Assert.Equal(key.Owner, result.Snapshot.Input);
        var output = new Session(key.Owner).Check(result.Snapshot, key.Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output;
        if (what == "fault")
        {
            Assert.True(output.Accepted);
        }
        else
        {
            AssertSame(result.Output, output);
        }
    }

    // SPEC 23.4, 23.5: an AI client's `try`, again and again on another thread, and on the state that the watch's result names, leaves the editor's Hover as it is.
    [Fact]
    public async Task AHoverIsTheSameBesideAnotherClientsChecks()
    {
        this.WriteProject("App", string.Empty, ("main.kimi", Valid));
        var main = this.In("main.kimi");
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main.Value, "/// Gives one.\n" + Valid);
        harness.At(250);
        await harness.RunCheckAsync();
        var state = Assert.Single(harness.Workspace.Units).Value.Result!.Snapshot;
        Hover();
        var (begun, ended) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), false);
        var other = Task.Run(Try, TestContext.Current.CancellationToken);
        await await Task.WhenAny(begun.Task, other);
        try
        {
            for (var i = 0; i < 1000; i++)
            {
                Hover();
            }
        }
        finally
        {
            Volatile.Write(ref ended, true);
        }

        await other;
        var answers = (await harness.FramesAsync()).Where(static x => x.TryGetProperty("id", out var id) && id.GetInt32() == 7).Select(static x => x.GetRawText()).ToArray();
        Assert.Equal(1001, answers.Length);
        Assert.Contains("Gives one.", Assert.Single(answers.Distinct()), StringComparison.Ordinal);

        void Hover()
            => harness.Message($"{{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"textDocument/hover\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(main.Value)}\"}},\"position\":{{\"line\":1,\"character\":6}}}}}}");

        void Try()
        {
            for (var i = 0; !Volatile.Read(ref ended); i++)
            {
                var session = new Session(state.Input);
                var candidate = session.Prepare(state, [new DocumentEdit.Replace(main, "=> 1", $"=> {i + 2}")]).Candidate!;
                Assert.True(session.CheckUnits(candidate, Target, null, false, TestContext.Current.CancellationToken).Document.Accepted);
                begun.TrySetResult();
            }
        }
    }
}
