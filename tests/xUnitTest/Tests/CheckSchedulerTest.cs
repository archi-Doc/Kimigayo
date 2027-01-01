// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 23.4 to 23.4: the quiet period, the base rule, reuse, pending units and publication, driven step by step
// with a fake clock and a controllable runner. Each line's "error" words become diagnostics.
public sealed class CheckSchedulerTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-schedule-" + Guid.NewGuid().ToString("N"));

    public CheckSchedulerTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    [Fact]
    public async Task EditsWithinTheQuietPeriodStartOneCheck()
    {
        await using var harness = new SchedulerHarness(quietPeriod: null);
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "error");
        harness.At(90).Change(path, 2, "error error");
        harness.At(180).Change(path, 3, "error");
        harness.At(1179);
        Assert.Equal(0, harness.Starts);
        harness.At(1180);
        Assert.Equal(1, harness.Starts);

        await harness.RunCheckAsync();
        var publish = Assert.Single(await harness.PublishesAsync(path));
        Assert.Equal(3, publish.GetProperty("version").GetInt32());
        Assert.Equal(1, publish.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task AnEditAfterTheBaseDiscardsTheResultAndSchedulesTheNextCheck()
    {
        await using var harness = new SchedulerHarness(quietPeriod: null);
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "error");
        harness.At(1000);
        await harness.RunCheckAsync(block: true, whileBlocked: () => harness.At(1210).Change(path, 2, "error error"));
        Assert.Empty(await harness.PublishesAsync(path));
        Assert.Equal(2210, harness.Workspace.Deadline);

        harness.At(2210);
        await harness.RunCheckAsync();
        var publish = Assert.Single(await harness.PublishesAsync(path));
        Assert.Equal(2, publish.GetProperty("version").GetInt32());
        Assert.Equal(2, publish.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task AnUnchangedIdentityReusesTheResult()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "error");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Equal(1, harness.Runs);

        harness.At(300).Change(path, 2, "error!");
        harness.At(310).Change(path, 3, "error");
        harness.At(560);
        await harness.RunCheckAsync();
        Assert.Equal(1, harness.Runs);
        var publishes = await harness.PublishesAsync(path);
        Assert.Equal(2, publishes.Count);
        Assert.Equal(3, publishes[1].GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task PendingUnitsAreSkippedAndKeepTheirLastDiagnostics()
    {
        await using var harness = new SchedulerHarness();
        var first = this.PathOf("A.kimi");
        var second = this.PathOf("B.kimi");
        harness.At(0).Open(first, "error");
        harness.At(1).Open(second, "error");
        harness.At(251);
        await harness.RunCheckAsync();
        Assert.Equal(2, harness.Runs);

        harness.At(300).Change(first, 2, "error error");
        harness.At(301).Change(second, 2, "error error");
        harness.At(551);
        await harness.RunCheckAsync(block: true, whileBlocked: () => harness.At(600).Change(first, 3, "error error error"));
        Assert.Equal(3, harness.Runs); // The most recently edited project runs first; the other is pending and skipped.
        Assert.Single(await harness.PublishesAsync(first));
        Assert.Equal(2, (await harness.PublishesAsync(second))[1].GetProperty("diagnostics").GetArrayLength());

        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Equal(4, harness.Runs);
        Assert.Equal(3, (await harness.PublishesAsync(first))[1].GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task ClosingAnImplicitSourceRetiresItsUnitAndClearsItsDiagnostics()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "error");
        harness.At(250);
        await harness.RunCheckAsync();
        harness.At(300).Close(path);
        harness.At(550);
        await harness.RunCheckAsync();
        var publishes = await harness.PublishesAsync(path);
        Assert.Equal(2, publishes.Count);
        Assert.Equal(0, publishes[1].GetProperty("diagnostics").GetArrayLength());
        Assert.False(publishes[1].TryGetProperty("version", out _));
        Assert.Empty(harness.Workspace.Units);
    }

    [Fact]
    public async Task EmptyResultsAreNotSentBeforeAnyDiagnostics()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "fine");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Empty(await harness.PublishesAsync(path));
        Assert.Single(harness.Workspace.Units, static x => x.Key.Kind == UnitKind.Product);
    }

    [Fact]
    public async Task ShutdownRetiresThePendingCheck()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "error");
        harness.Message("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"shutdown\"}");
        Assert.Null(harness.Workspace.Deadline);
        harness.At(1000);
        Assert.Equal(0, harness.Starts);
        Assert.Contains(await harness.FramesAsync(), static x => x.TryGetProperty("id", out var id) && id.GetInt32() == 9 && x.GetProperty("result").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task ADiscardedProductCannotRetireItsTestUnit()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "test error");
        harness.At(250);
        await harness.RunCheckAsync();
        var test = Assert.Single(harness.Workspace.Units, static x => x.Key.Kind == UnitKind.Test).Value.Result;

        harness.At(300).Change(path, 2, "error");
        harness.At(550);
        await harness.RunCheckAsync(block: true, whileBlocked: () => harness.At(600).Change(path, 3, "test error"));
        Assert.Same(test, Assert.Single(harness.Workspace.Units, static x => x.Key.Kind == UnitKind.Test).Value.Result);
        Assert.Single(await harness.PublishesAsync(path));

        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Single(harness.Workspace.Units, static x => x.Key.Kind == UnitKind.Test);
    }

    [Fact]
    public async Task SharedDiagnosticsRemainDistinctWhenContributorsChangeAndRetire()
    {
        await using var harness = new SchedulerHarness();
        var shared = this.PathOf("Shared.kimi");
        var identity = SourceIdentity.FromPath(shared);
        harness.Workspace.Runner = (_, _, plan, source, _) =>
        {
            var text = source.ReadSource(plan.Key.Owner.Value).Text!;
            return new(
                CheckOutcome.Completed,
                false,
                TestPresence.No,
                [Fake("common", 0, default), Fake(text, 0, default)],
                [new(identity.Value, true)]);
        };
        var first = this.PathOf("A.kimi");
        var second = this.PathOf("B.kimi");
        harness.At(0).Open(first, "A");
        harness.At(1).Open(second, "B");
        harness.At(251);
        await harness.RunCheckAsync();
        var published = await harness.PublishesAsync(shared);
        // SPEC 23.4: range, then contributor (A before B), then result order; a value both send appears once.
        Assert.Equal(["common", "A", "B"], published[^1].GetProperty("diagnostics").EnumerateArray().Select(static x => x.GetProperty("message").GetString()));

        harness.At(300).Change(first, 2, "C");
        harness.At(550);
        await harness.RunCheckAsync();
        published = await harness.PublishesAsync(shared);
        Assert.Equal(["common", "C", "B"], published[^1].GetProperty("diagnostics").EnumerateArray().Select(static x => x.GetProperty("message").GetString()));

        harness.At(600).Close(second);
        harness.At(850);
        await harness.RunCheckAsync();
        published = await harness.PublishesAsync(shared);
        Assert.Equal(["common", "C"], published[^1].GetProperty("diagnostics").EnumerateArray().Select(static x => x.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task DesynchronizationSurvivesUnrelatedChecksAndDiskChanges()
    {
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, plan, source, token) => WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, source, token);
        var path = this.PathOf("A.kimi");
        File.WriteAllText(path, "let x = 1\n");
        harness.At(0).Open(path, "let x = 1\n");
        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Range(10, 0, 10, 0, "x")}]}}}}");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.False(harness.Workspace.Store.Find(InputKey.File(path))!.State!.Established);

        File.WriteAllText(path, "let x = 1234\n");
        harness.At(300).Open(this.PathOf("B.kimi"), "let y = 2\n");
        harness.At(550);
        await harness.RunCheckAsync();
        var state = harness.Workspace.Store.Find(InputKey.File(path))!.State!;
        Assert.False(state.Established);
        Assert.True(state.Overlay);
        Assert.Single(await harness.PublishesAsync(path));

        harness.At(600).Change(path, 3, "let x = 1\n");
        harness.At(850);
        await harness.RunCheckAsync();
        Assert.True(harness.Workspace.Store.Find(InputKey.File(path))!.State!.Established);
        Assert.Equal(0, (await harness.PublishesAsync(path))[1].GetProperty("diagnostics").GetArrayLength());
    }

    // SPEC 23.4, 2.1: an open text that UTF-8 cannot hold is no file's content, also not that of the file which has U+FFFD in its place, so
    // opening it checks the project again.
    [Fact]
    public async Task ALoneSurrogateIsNotTheFilesReplacementCharacter()
    {
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, plan, source, token) => WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, source, token);
        this.WriteProject("App");
        var main = this.PathOf("App/Main.kimi");
        var other = this.PathOf("App/Other.kimi");
        File.WriteAllText(main, "// \uFFFD\n");
        File.WriteAllText(other, "let y = 2\n");
        harness.At(0).Open(other, "let y = 2\n");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Empty(await harness.PublishesAsync(main));

        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(main)}\",\"languageId\":\"kimi\",\"version\":1,\"text\":\"// \\ud800\\n\"}}}}}}");
        harness.At(500);
        await harness.RunCheckAsync();
        Assert.Equal(["InvalidSourceEncoding_Kd"], Codes(Assert.Single(await harness.PublishesAsync(main))));
    }

    // SPEC 2.1: the mark at the beginning of an open text is the text's own in every version of it: the file, which has none, stays without one.
    [Fact]
    public async Task ALeadingMarkIsReadAnewInEveryVersion()
    {
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, plan, source, token) => WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, source, token);
        var path = this.PathOf("A.kimi");
        File.WriteAllText(path, "let x = 1\n");
        harness.At(0).Open(path, "\uFEFFlet x = 1\n");
        string[] texts = ["\uFEFFlet x = 2\n", "\uFEFF\uFEFFlet x = 2\n", "let x = 3\n", "\uFEFFlet x = 3\n"];
        var time = 250;
        for (var version = 1; version <= texts.Length + 1; version++)
        {
            harness.At(time);
            await harness.RunCheckAsync();
            Assert.Equal(version == 3, (await harness.PublishesAsync(path)).Count != 0 && Codes((await harness.PublishesAsync(path))[^1]).Contains("InvalidCharacter_Kd"));
            if (version <= texts.Length)
            {
                harness.At(time += 50).Change(path, version + 1, texts[version - 1]);
                time += 250;
            }
        }
    }

    [Fact]
    public async Task AnUnreadableChangeDesynchronizesTheOpenDocument()
    {
        // The client applied every change, so dropping the notification would leave the server's text silently stale.
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, plan, source, token) => WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, source, token);
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "let x = 1\n");
        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Range(0, 0, 0, 0, "x")},{{\"text\":null}}]}}}}");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.False(harness.Workspace.Store.Find(InputKey.File(path))!.State!.Established);
        var frames = await harness.FramesAsync();
        Assert.Contains(frames, static x => LspTestClient.IsLog(x, "Invalid params"));
        Assert.Contains(frames, static x => LspTestClient.IsLog(x, "out of sync"));

        harness.At(300).Change(path, 3, "let x = 1\n");
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.True(harness.Workspace.Store.Find(InputKey.File(path))!.State!.Established);
    }

    [Fact]
    public async Task ARepeatedOpenResynchronizesTheDocument()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "fine");
        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Range(9, 0, 9, 0, "x")}]}}}}");
        harness.At(100).Open(path, "error");
        harness.At(350);
        await harness.RunCheckAsync();
        Assert.Equal(["Fake_Kd"], Codes(Assert.Single(await harness.PublishesAsync(path))));
    }

    [Fact]
    public async Task AnotherSpellingOfTheUriFindsTheOpenDocument()
    {
        await using var harness = new SchedulerHarness();
        var path = this.PathOf("A.kimi");
        var spelling = LspTestClient.Uri(path).Replace("/A.kimi", "/%41.kimi", StringComparison.Ordinal);
        harness.At(0).Open(path, "fine");
        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{spelling}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Full("error")}]}}}}");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Equal(1, Assert.Single(await harness.PublishesAsync(path)).GetProperty("diagnostics").GetArrayLength());

        harness.At(300).Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didClose\",\"params\":{{\"textDocument\":{{\"uri\":\"{spelling}\"}}}}}}");
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.Empty(harness.Workspace.Units);

        // The close released the first spelling too, so a reopened document receives its changes.
        harness.At(600).Open(path, "fine");
        harness.Change(path, 2, "error error");
        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Equal(2, (await harness.PublishesAsync(path))[^1].GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task AnAlreadyLoadedCandidateStillExpandsItsProductDependencies()
    {
        var app = this.WriteProject("App", "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}");
        this.WriteProject("Lib", "Dependencies={Leaf={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../Leaf/Leaf.kimiproj\"}}");
        var leaf = this.WriteProject("Leaf", "TestSources={\"../Lib/Nested/Test.kimi\"}");
        var source = this.PathOf("Lib/Nested/Test.kimi");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, _, _, _) => new(CheckOutcome.Completed, true, TestPresence.No, DiagnosticResult.Empty);
        harness.At(0).Open(app, File.ReadAllText(app));
        harness.At(1).Open(source, "test");
        harness.At(251);
        await harness.RunCheckAsync();
        Assert.Contains(harness.Workspace.Units.Keys, key => key.Owner == SourceIdentity.FromPath(leaf) && key.Kind == UnitKind.Product);
        Assert.DoesNotContain(harness.Workspace.Units.Keys, key => key.Owner == SourceIdentity.FromPath(source));
    }

    [Fact]
    public async Task APendingSourceListingDoesNotBecomeAProjectLoadFailure()
    {
        var project = this.WriteProject("App");
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, _, _, _) => new(CheckOutcome.Completed, true, TestPresence.No, DiagnosticResult.Empty);
        harness.At(0).Open(project, File.ReadAllText(project));
        harness.At(250);
        await harness.RunCheckAsync(beforeCommit: () => harness.At(260).Open(this.PathOf("App/New.kimi"), "new"));
        Assert.Empty(harness.Workspace.Units);
        Assert.Empty(await harness.PublishesAsync(project));

        harness.At(510);
        await harness.RunCheckAsync();
        Assert.Single(harness.Workspace.Units, static x => x.Key.Kind == UnitKind.Product);
    }

    // SPEC 23.4 (G1624, O-593 (a)): a listing naming a project file that is not well-formed UTF-16 (<D800>, a lone surrogate, on a host
    // whose names hold one) leaves the open source's membership undetermined, as an unreadable listing does: the name is no candidate
    // and no unit is planned, where the same name without <D800> plans its project's unit.
    [Theory]
    [InlineData("P.kimiproj", true)]
    [InlineData("P<D800>.kimiproj", false)]
    public async Task AListedProjectNameThatIsNotWellFormedLeavesMembershipUndetermined(string name, bool planned)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The row needs a host whose names hold a lone surrogate.");
        var project = this.PathOf("App/" + name.Replace("<D800>", "\uD800", StringComparison.Ordinal));
        var source = this.PathOf("App/Main.kimi");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, $"OutputKind=\"Library\" Targets={{\"{TargetProfile.Windows.Target}\"}}");
        File.WriteAllText(source, "main");
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, _, _, _) => new(CheckOutcome.Completed, true, TestPresence.No, DiagnosticResult.Empty);
        harness.At(0).Open(source, "main");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Equal(planned, harness.Workspace.Units.Keys.Any(key => key.Owner == SourceIdentity.FromPath(project)));
        Assert.Equal(planned, harness.Workspace.Units.Count != 0);
    }

    // SPEC 23.2.3 (DECISIONS R9-M12, PLAN G1717): only the run's token decides its cancellation, so an OperationCanceledException that
    // leaves a check run under a live token is the run's failure, posted with CheckDone. Fail-before: the run ended silently.
    [Fact]
    public async Task AnOperationCanceledExceptionOutsideTheRunsCancellationIsItsFailure()
    {
        await using var harness = new SchedulerHarness();
        var exception = new OperationCanceledException();
        harness.Workspace.Runner = (_, _, _, _, _) => throw exception;
        harness.At(0).Open(this.PathOf("A.kimi"), "fine");
        harness.At(250);
        Assert.Same(exception, (await harness.CheckAsync()).Failure);
        Assert.Contains(await harness.FramesAsync(), static x => LspTestClient.IsLog(x, "The workspace check failed: "));
    }

    // SPEC 23.4: a project file that does not load is the state of its project: the units it had stay, and each reports the load's failure
    // in place of its sources' lists; mended, everything returns.
    [Fact]
    public async Task AProjectFileThatBreaksKeepsItsUnits()
    {
        var project = this.WriteProject("App");
        var source = this.PathOf("App/Main.kimi");
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(project, File.ReadAllText(project));
        harness.At(1).Open(source, "test error");
        harness.At(251);
        await harness.RunCheckAsync();
        var units = harness.Workspace.Units.Keys.ToHashSet();
        Assert.Equal([UnitKind.Product, UnitKind.Test], units.Select(static x => x.Kind).Order());

        harness.At(300).Change(project, 2, "OutputKind=");
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.Equal(units, harness.Workspace.Units.Keys.ToHashSet());
        Assert.Equal(["ProjectLoadFailed_Kd"], Codes(Assert.Single(await harness.PublishesAsync(project))));
        Assert.Empty(Codes((await harness.PublishesAsync(source))[^1]));

        harness.At(600).Change(project, 3, File.ReadAllText(project));
        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Equal(units, harness.Workspace.Units.Keys.ToHashSet());
        Assert.Empty(Codes((await harness.PublishesAsync(project))[^1]));
        Assert.Equal(["Fake_Kd"], Codes((await harness.PublishesAsync(source))[^1]));
    }

    // SPEC 23.4: a project that does not load keeps its units while a search reaches it, also as a dependency alone: closing its last source
    // does not take the load's error away.
    [Fact]
    public async Task ABrokenDependencyKeepsItsLoadErrorWhenItsLastSourceCloses()
    {
        await using var harness = await this.OpenAppAndLibAsync("fine");
        var library = this.PathOf("Lib/Lib.kimiproj");
        File.WriteAllText(library, "OutputKind=");
        harness.At(300).Watched(library);
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.Equal(["ProjectLoadFailed_Kd"], Codes(Assert.Single(await harness.PublishesAsync(library))));

        harness.At(600).Close(this.PathOf("Lib/Lib.kimi"));
        harness.At(850);
        await harness.RunCheckAsync();
        Assert.Contains(harness.Workspace.Units.Keys, key => key.Owner == SourceIdentity.FromPath(library) && key.Kind == UnitKind.Product);
        Assert.Single(await harness.PublishesAsync(library));
    }

    // SPEC 23.4: a project that comes to contain an open source takes it: the source's implicit unit and its list go, the project's come.
    [Fact]
    public async Task AProjectThatContainsALoneSourceTakesItsPlace()
    {
        var source = this.PathOf("App/Main.kimi");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(source, "error");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Equal(SourceIdentity.FromPath(source), Assert.Single(harness.Workspace.Units.Keys).Owner);

        var project = this.WriteProject("App");
        harness.At(300).Watched(project);
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.Equal(SourceIdentity.FromPath(project), Assert.Single(harness.Workspace.Units.Keys).Owner);
        Assert.Equal([1, 0, 1], (await harness.PublishesAsync(source)).Select(static x => Codes(x).Length));
    }

    // SPEC 23.4: a project file beside an open source that does not load reports itself, and leaves the source's membership undetermined, so
    // the source forms no implicit project.
    [Fact]
    public async Task ABrokenProjectFileBesideASourceFormsNoImplicitUnit()
    {
        var project = this.WriteProject("App");
        File.WriteAllText(project, "OutputKind=");
        var source = this.PathOf("App/Main.kimi");
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(source, "error");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Equal(new(SourceIdentity.FromPath(project), UnitKind.FailedRoot, string.Empty), Assert.Single(harness.Workspace.Units.Keys));
        Assert.Equal(["ProjectLoadFailed_Kd"], Codes(Assert.Single(await harness.PublishesAsync(project))));
        Assert.Empty(await harness.PublishesAsync(source));
    }

    // SPEC 23.4: when the last #Test is removed, the Test unit goes, and with it the list that it alone reported.
    [Fact]
    public async Task ARemovedLastTestRetiresTheTestUnitAndItsList()
    {
        await using var harness = new SchedulerHarness();
        harness.Workspace.Runner = static (_, _, plan, source, _) =>
        {
            var path = plan.Key.Owner.Value;
            var presence = source.ReadSource(path).Text!.Contains("test", StringComparison.Ordinal) ? TestPresence.Yes : TestPresence.No;
            CheckDiagnostic[] records = plan.Mode == CheckMode.Test ? [Fake("test", 0, default)] : [];
            return new(CheckOutcome.Completed, records.Length == 0, presence, records, [new(path, true)]);
        };
        var path = this.PathOf("A.kimi");
        harness.At(0).Open(path, "test");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.Contains(harness.Workspace.Units.Keys, static x => x.Kind == UnitKind.Test);
        Assert.Equal(["Fake_Kd"], Codes(Assert.Single(await harness.PublishesAsync(path))));

        harness.At(300).Change(path, 2, "fine");
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.Equal(UnitKind.Product, Assert.Single(harness.Workspace.Units.Keys).Kind);
        Assert.Empty(Codes((await harness.PublishesAsync(path))[^1]));
    }

    // SPEC 23.4: a project listing that changes between the search and its adoption refuses the search's record: no unit comes or goes, a
    // unit that the search does not plan gets no list, and one that it plans reports. The next search decides.
    [Fact]
    public async Task ARefusedSearchChangesNoUnitAndItsPlannedUnitsReport()
    {
        await using var harness = new SchedulerHarness();
        var closed = this.PathOf("A.kimi");
        var kept = this.PathOf("B.kimi");
        var added = this.PathOf("C.kimi");
        File.WriteAllText(closed, "error error");
        harness.At(0).Open(closed, "error");
        harness.At(1).Open(kept, "error");
        harness.At(251);
        await harness.RunCheckAsync();
        var units = harness.Workspace.Units.Keys.ToHashSet();

        harness.At(300).Close(closed);
        harness.At(301).Change(kept, 2, "error error");
        harness.At(302).Open(added, "error");
        harness.At(552);
        await harness.RunCheckAsync(beforeAdoption: () => harness.At(560).Watched(this.PathOf("App.kimiproj")));
        Assert.Equal(units, harness.Workspace.Units.Keys.ToHashSet());
        Assert.Single(await harness.PublishesAsync(closed));
        Assert.Equal([1, 2], (await harness.PublishesAsync(kept)).Select(static x => Codes(x).Length));
        Assert.Empty(await harness.PublishesAsync(added));

        harness.At(810);
        await harness.RunCheckAsync();
        Assert.Equal([1, 0], (await harness.PublishesAsync(closed)).Select(static x => Codes(x).Length));
        Assert.Equal([1], (await harness.PublishesAsync(added)).Select(static x => Codes(x).Length));
    }

    // SPEC 23.4 (PLAN G4174): the same change before the search reads the listing: the search is refused as well, so the project of an open
    // source, which it could not find, keeps its units and their lists. App is saved; Twin is a new project beside it, which the next search finds.
    [Theory]
    [InlineData("App/App.kimiproj")]
    [InlineData("App/Twin.kimiproj")]
    public async Task ASearchThatMeetsAChangedListingRetiresNoUnit(string changed)
    {
        var project = File.ReadAllText(this.WriteProject("App"));
        var source = this.PathOf("App/Main.kimi");
        File.WriteAllText(source, "error");
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(source, "error");
        harness.At(250);
        await harness.RunCheckAsync();
        var units = harness.Workspace.Units.Keys.ToHashSet();
        Assert.Contains(units, key => key.Owner == SourceIdentity.FromPath(this.PathOf("App/App.kimiproj")));

        harness.At(300).Change(source, 2, "error error");
        harness.At(550);
        await harness.RunCheckAsync(beforeCommit: () =>
        {
            File.WriteAllText(this.PathOf(changed), project);
            harness.At(560).Watched(this.PathOf(changed));
        });
        Assert.Equal(units, harness.Workspace.Units.Keys.ToHashSet());

        harness.At(810);
        await harness.RunCheckAsync();
        Assert.Subset(harness.Workspace.Units.Keys.ToHashSet(), units);
        Assert.Contains(harness.Workspace.Units.Keys, key => key.Owner == SourceIdentity.FromPath(this.PathOf(changed)));
        Assert.Equal([1, 2], (await harness.PublishesAsync(source)).Select(static x => Codes(x).Length));
    }

    // SPEC 23.4: a project file that changes after the base keeps its project's former load for this run's search, so a project that is still
    // reached but no longer needed goes in this run, with its lists.
    [Fact]
    public async Task AProjectNoLongerNeededGoesWhileItsFileIsPending()
    {
        await using var harness = await this.OpenAppAndLibAsync("error");
        var library = this.PathOf("Lib/Lib.kimiproj");
        var source = this.PathOf("Lib/Lib.kimi");
        Assert.Equal(["Fake_Kd"], Codes(Assert.Single(await harness.PublishesAsync(source))));

        harness.At(300).Close(source);
        harness.At(550);
        await harness.RunCheckAsync(beforeCommit: () => harness.At(560).Watched(library));
        Assert.DoesNotContain(harness.Workspace.Units.Keys, key => key.Owner == SourceIdentity.FromPath(library));
        Assert.Empty(Codes((await harness.PublishesAsync(source))[^1]));
    }

    // SPEC 23.4: shutdown and the end of the input end a run that waits for its commit and one that checks a unit; nothing more is sent
    // than shutdown's answer.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AnEndDuringARunEndsItWithoutFurtherOutput(bool shutdown, bool checking)
    {
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(this.PathOf("A.kimi"), "error");
        harness.At(250);
        await harness.RunCheckAsync(block: checking, whileBlocked: checking ? End : null, beforeCommit: checking ? null : End);
        Assert.Equal(shutdown ? 9 : 1, (await harness.FramesAsync())[^1].GetProperty("id").GetInt32());
        if (shutdown)
        {
            harness.Message("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}");
        }

        Assert.True(harness.Session.Exited);
        Assert.Equal(shutdown ? 0 : 1, harness.Session.ExitCode);

        void End()
        {
            if (shutdown)
            {
                harness.Message("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"shutdown\"}");
            }
            else
            {
                harness.Process(EndOfInput.Instance);
            }
        }
    }

    // SPEC 23.4: a dependency whose folder is missing is another failure than one whose file is missing, so a check after the folder came to be
    // sees the change, though no event names the file.
    [Fact]
    public async Task AMissingFolderThatAppearsChangesTheFailure()
    {
        var project = this.WriteProject("App", "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}");
        var library = InputKey.File(this.PathOf("Lib/Lib.kimiproj"));
        await using var harness = new SchedulerHarness();
        harness.At(0).Open(this.PathOf("App/Main.kimi"), "fine");
        harness.At(250);
        await harness.RunCheckAsync();
        Assert.IsType<DirectoryNotFoundException>(harness.Workspace.Store.Find(library)!.State!.Failure!.Exception);

        Directory.CreateDirectory(this.PathOf("Lib"));
        harness.At(300).Watched(project);
        harness.At(550);
        await harness.RunCheckAsync();
        Assert.IsType<FileNotFoundException>(harness.Workspace.Store.Find(library)!.State!.Failure!.Exception);
    }

    // SPEC 23.4: a folder above an open document that the user may not list leaves open to which projects the document belongs; the run goes on.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AFolderThatCannotBeListedDoesNotEndTheRun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are Windows'.");
        var folder = Directory.CreateDirectory(this.PathOf("Denied"));
        var path = this.PathOf("Denied/Main.kimi");
        await using var harness = new SchedulerHarness();
        var allow = TestFolder.Deny(folder, FileSystemRights.ListDirectory);
        try
        {
            harness.At(0).Open(path, "fine");
            harness.At(250);
            await harness.RunCheckAsync();
            Assert.IsType<UnauthorizedAccessException>(harness.Workspace.Store.Find(InputKey.Listing(folder.FullName, InputKey.ProjectPattern))!.State!.Failure!.Exception);
            Assert.Empty(harness.Workspace.Units);
        }
        finally
        {
            allow();
        }
    }

    [Fact]
    public void UnreadableInputsAreNotReportedAsAbsent()
    {
        Assert.False(DiskReader.Read(InputKey.File(this.directory)).Established);
        var path = this.PathOf("not-a-directory");
        File.WriteAllText(path, "file");
        Assert.False(DiskReader.Read(InputKey.Listing(path, InputKey.SourcePattern)).Established);
        Assert.True(DiskReader.Read(InputKey.File(this.PathOf("missing.kimi"))).Absent);
        Assert.Empty(DiskReader.Read(InputKey.Listing(this.PathOf("missing"), InputKey.SourcePattern)).Names!);
    }

    private static string?[] Codes(JsonElement publish)
        => publish.GetProperty("diagnostics").EnumerateArray().Select(static x => x.GetProperty("code").GetString()).ToArray();

    // App depends on Lib, and a source of each is open and checked.
    private async Task<SchedulerHarness> OpenAppAndLibAsync(string text)
    {
        this.WriteProject("App", "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}");
        this.WriteProject("Lib", "PackageId=\"lib\" PackageVersion=\"1\"");
        var source = this.PathOf("Lib/Lib.kimi");
        File.WriteAllText(source, text);
        var harness = new SchedulerHarness();
        harness.At(0).Open(this.PathOf("App/Main.kimi"), "fine");
        harness.At(1).Open(source, text);
        harness.At(251);
        await harness.RunCheckAsync();
        return harness;
    }

    private string WriteProject(string name, string settings = "")
    {
        var directory = this.PathOf(name);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name + ".kimiproj");
        File.WriteAllText(path, $"OutputKind=\"Library\" Targets={{\"{TargetProfile.Windows.Target}\"}} {settings}");
        return path;
    }

    private string PathOf(string name) => Path.Combine(this.directory, name);

    /// <summary>Drives one session on the test thread; the worker runs on the thread pool and its products are pumped in order.</summary>
    internal sealed class SchedulerHarness : IAsyncDisposable
    {
        private readonly Channel<object> posted = Channel.CreateUnbounded<object>();
        private readonly MemoryStream output = new();
        private readonly SemaphoreSlim gate = new(0);
        private WorkspaceCheck? started;
        private int blockNext;
        private int runs;

        // A null quiet period leaves the server default in effect.
        public SchedulerHarness(int? quietPeriod = 250)
        {
            this.Sender = new(this.output);
            this.Workspace = new(this.Start, item => this.posted.Writer.TryWrite(item)) { Runner = this.Run };
            this.Session = new(this.Sender, this.Workspace);
            var period = quietPeriod is { } value ? $"\"checkQuietPeriodMs\":{value}," : string.Empty;
            this.Message($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{{\"capabilities\":{{}},\"initializationOptions\":{{{period}\"target\":\"{TargetProfile.Windows.Target}\"}}}}}}");
            this.Message("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}");
        }

        public LspSender Sender { get; }

        public Workspace Workspace { get; }

        public LspSession Session { get; }

        public long Now { get; private set; }

        public int Starts { get; private set; }

        public int Runs => Volatile.Read(ref this.runs);

        public SchedulerHarness At(long now)
        {
            this.Now = now;
            this.Workspace.Tick(now);
            return this;
        }

        public void Process(object item)
            => LspServer.Process(item, this.Now, this.Workspace, this.Session);

        public void Message(string json)
            => this.Process(LspMessageReader.Parse(Encoding.UTF8.GetBytes(json)));

        public void Open(string path, string text)
            => this.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\",\"languageId\":\"kimi\",\"version\":1,\"text\":{JsonSerializer.Serialize(text)}}}}}}}");

        public void Change(string path, int version, string text)
            => this.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\",\"version\":{version}}},\"contentChanges\":[{LspTestClient.Full(text)}]}}}}");

        public void Close(string path)
            => this.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didClose\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(path)}\"}}}}}}");

        public void Watched(string path)
            => this.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"workspace/didChangeWatchedFiles\",\"params\":{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(path)}\",\"type\":2}}]}}}}");

        /// <summary>Runs the started check to completion, which ends without a failure, processing its products as the state owner would.</summary>
        /// <param name="block">Whether the first unit waits until <paramref name="whileBlocked"/> ran.</param>
        /// <param name="whileBlocked">State-owner steps taken while the first unit runs.</param>
        /// <param name="beforeCommit">State-owner steps taken before re-validation is committed.</param>
        /// <param name="beforeAdoption">State-owner steps taken before the search is adopted.</param>
        /// <returns>A task that completes after <see cref="CheckDone"/>.</returns>
        public async Task RunCheckAsync(bool block = false, Action? whileBlocked = null, Action? beforeCommit = null, Action? beforeAdoption = null)
            => Assert.Null((await this.CheckAsync(block, whileBlocked, beforeCommit, beforeAdoption)).Failure);

        /// <summary>Runs the started check to completion, processing its products as the state owner would.</summary>
        /// <param name="block">Whether the first unit waits until <paramref name="whileBlocked"/> ran.</param>
        /// <param name="whileBlocked">State-owner steps taken while the first unit runs.</param>
        /// <param name="beforeCommit">State-owner steps taken before re-validation is committed.</param>
        /// <param name="beforeAdoption">State-owner steps taken before the search is adopted.</param>
        /// <returns>The run's <see cref="CheckDone"/>.</returns>
        public async Task<CheckDone> CheckAsync(bool block = false, Action? whileBlocked = null, Action? beforeCommit = null, Action? beforeAdoption = null)
        {
            var check = this.started ?? throw new InvalidOperationException("No check was started.");
            this.started = null;
            this.blockNext = block ? 1 : 0;
            var worker = Task.Run(check.Run, TestContext.Current.CancellationToken);
            while (true)
            {
                var item = await this.posted.Reader.ReadAsync(TestContext.Current.CancellationToken);
                if (item is RunnerEntered)
                {
                    whileBlocked?.Invoke();
                    this.gate.Release();
                    continue;
                }

                if (item is CommitRequest)
                {
                    beforeCommit?.Invoke();
                }
                else if (item is DerivationDone)
                {
                    beforeAdoption?.Invoke();
                }

                this.Process(item);
                if (item is CheckDone done)
                {
                    await worker;
                    return done;
                }
            }
        }

        public async Task<List<JsonElement>> FramesAsync()
        {
            await this.Sender.FlushAsync();
            using var stream = new MemoryStream(this.output.ToArray());
            var reader = new LspFrameReader(stream);
            var frames = new List<JsonElement>();
            while (await reader.ReadAsync(TestContext.Current.CancellationToken) is { } frame)
            {
                using var document = JsonDocument.Parse(frame.Buffer.AsMemory(0, frame.Length));
                frames.Add(document.RootElement.Clone());
                ArrayPool<byte>.Shared.Return(frame.Buffer);
            }

            return frames;
        }

        public async Task<List<JsonElement>> PublishesAsync(string path)
        {
            var uri = LspTestClient.Uri(path);
            return (await this.FramesAsync()).Where(x => LspTestClient.IsPublish(x, uri)).Select(static x => x.GetProperty("params")).ToList();
        }

        public async ValueTask DisposeAsync()
        {
            this.Session.Dispose();
            await this.Sender.DrainAsync();
            this.gate.Dispose();
        }

        /// <summary>Checks a unit by the words of its first source, and waits before that where <see cref="CheckAsync"/> says so; a runner of a test's own may call it.</summary>
        /// <param name="snapshot">The committed inputs.</param>
        /// <param name="inputs">The run's inputs.</param>
        /// <param name="plan">The unit.</param>
        /// <param name="source">The unit's reader.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <returns>The output.</returns>
        public CheckOutput Run(StoreSnapshot snapshot, CheckInputs inputs, UnitPlan plan, CheckInputSource source, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.runs);
            var path = plan.Members[0].Value;
            var content = source.ReadSource(path);
            var text = content.Text ?? Encoding.UTF8.GetString(content.GetBytes());
            if (Interlocked.Exchange(ref this.blockNext, 0) == 1)
            {
                this.posted.Writer.TryWrite(RunnerEntered.Instance);
                this.gate.Wait(cancellationToken);
            }

            var diagnostics = new List<CheckDiagnostic>();
            var lines = text.Split('\n');
            for (var line = 0; line < lines.Length; line++)
            {
                for (var index = lines[line].IndexOf("error", StringComparison.Ordinal); index >= 0; index = lines[line].IndexOf("error", index + 5, StringComparison.Ordinal))
                {
                    diagnostics.Add(Fake("error", 0, new SourceRange(new(line, index), new(line, index + 5))));
                }
            }

            return new(CheckOutcome.Completed, diagnostics.Count == 0, text.Contains("test", StringComparison.Ordinal) ? TestPresence.Yes : TestPresence.No, diagnostics.ToArray(), [new(SourceIdentity.FromPath(path).Value, true)]);
        }

        private void Start(WorkspaceCheck check)
        {
            this.started = check;
            this.Starts++;
        }
    }

    // A published record at one source of the result's table, with the given display range.
    private static CheckDiagnostic Fake(string message, int source, SourceRange range)
        => new("Fake_Kd", DiagnosticSeverity.Error, DiagnosticCategory.Language, message, source, new SourceSpan(0, 1)) { Display = new(range, []) };

    private sealed class RunnerEntered
    {
        public static readonly RunnerEntered Instance = new();
    }
}
