// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 23.2.1, 23.5: Current, the held Snapshots and which result stands for which.
public sealed partial class SnapshotTest
{
    // An unchanged project is the same Snapshot; a changed one shares the state of every other input with the last.
    [Fact]
    public void TakingAnewKeepsWhatIsUnchanged()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteTree("one")));
        var first = session.Take();
        var main = InputKey.File(this.Write("one/App/main.kimi", Valid));
        Assert.Same(first, session.Take());

        this.Write("one/App/main.kimi", Valid + Valid.Replace("one", "two", StringComparison.Ordinal));
        var second = session.Take();
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first.States.Keys, second.States.Keys);
        Assert.All(second.States, x => Assert.Equal(x.Key != main, ReferenceEquals(x.Value, first.States[x.Key])));
    }

    // SPEC 23.2.1: a unit is its target, its mode and its Debug setting. The same unit is checked once on a Snapshot; each other is its own.
    [Fact]
    public void AUnitIsCheckedOnce()
    {
        const string linux = "x86_64-unknown-linux-musl";
        var project = this.WriteProject("App", $"Targets={{\"{Target}\" \"{linux}\"}} TestSources={{\"t.kimi\"}}", ("main.kimi", Valid + "#if debug\n    func two() -> i32 => none\n#if linux\n    func three() -> i32 => none\n"), ("t.kimi", Tests));
        var session = new Session(SourceIdentity.FromPath(project));
        var snapshot = session.Take();
        var units = Units(project).ToArray();
        var results = units.Select(x => session.Check(snapshot, x.Target, x.Mode, x.Debug, TestContext.Current.CancellationToken)).ToArray();
        Assert.Equal(8, results.Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.All(units.Zip(results), x =>
        {
            AssertSame(OnTheDisk(project, x.First.Target, x.First.Mode, x.First.Debug).Output, x.Second.Output);
            Assert.Same(x.Second, session.Check(session.Take(), x.First.Target, x.First.Mode, x.First.Debug, TestContext.Current.CancellationToken));
            Assert.Equal(!x.First.Debug && x.First.Target != linux, x.Second.Output.Accepted);
        });
    }

    // The tests of an accepted Test unit are its result's, in the order of a listing; a Product has none, nor has a unit that was not accepted.
    [Fact]
    public void AnAcceptedTestUnitTellsItsTests()
    {
        var project = this.WriteProject("App", $"Targets={{\"{Target}\"}} TestSources={{\"t.kimi\"}}", ("main.kimi", Valid + "#Test\nfunc another() => $expect(one() == 1)\n#if debug\n    func two() -> i32 => none\n"), ("t.kimi", Tests));
        var session = new Session(SourceIdentity.FromPath(project));
        var snapshot = session.Take();
        var unit = Check(CheckMode.Test, false);
        Assert.Equal(["another main.kimi 3", "works t.kimi 2"], unit.Output.Tests!.Select(static x => $"{x.Name} {x.File} {x.Line}"));
        Assert.Equal((true, null), (Check(CheckMode.Product, false).Output.Accepted, Check(CheckMode.Product, false).Output.Tests));
        Assert.Equal((false, null), (Check(CheckMode.Test, true).Output.Accepted, Check(CheckMode.Test, true).Output.Tests));
        Assert.Same(unit, Check(CheckMode.Test, false));

        CheckedUnit Check(CheckMode mode, bool debug) => session.Check(snapshot, Target, mode, debug, TestContext.Current.CancellationToken);
    }

    // SPEC 23.2.1: the next Snapshot takes a unit's result over where every input that the unit read is the same there, and no other: a source, a
    // listing, an absence and a failure are inputs too. The tests' own source leaves the Product's result.
    [Theory]
    [InlineData("App/t.kimi", Broken, true)]
    [InlineData("App/main.kimi", Broken, false)]
    [InlineData("App/new.kimi", Broken, false)]
    [InlineData("App/App.kimi.lock.json", "no lock", false)]
    [InlineData("App/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} Alias={\"\"}", false)]
    [InlineData("Unread/Any.kimi", Broken, true)]
    public void AResultIsTakenOverWhereItsInputsAreTheSame(string file, string text, bool product)
    {
        var project = this.WriteProject("App", "TestSources={\"t.kimi\"}", ("main.kimi", Valid), ("t.kimi", Tests));
        var session = new Session(SourceIdentity.FromPath(project));
        var before = Check();
        this.Write(file, text);
        var after = Check();
        Assert.Equal(product, ReferenceEquals(before[0], after[0]));
        Assert.Equal(file.StartsWith("Unread", StringComparison.Ordinal), ReferenceEquals(before[1], after[1]));

        CheckedUnit[] Check()
        {
            var snapshot = session.Take();
            return Array.ConvertAll([CheckMode.Product, CheckMode.Test], mode =>
            {
                var result = session.Check(snapshot, Target, mode, false, TestContext.Current.CancellationToken);
                AssertSame(OnTheDisk(project, Target, mode, false).Output, result.Output);
                return result;
            });
        }
    }

    // SPEC 23.2.1: a failure is its kind: a dependency's folder that comes to be leaves the project file missing, and the record says another thing.
    [Fact]
    public void AnotherFailureIsAnotherInput()
    {
        var project = this.WriteProject("App", $"Dependencies={{{Lib}}}", ("main.kimi", Valid));
        var session = new Session(SourceIdentity.FromPath(project));
        var missingFolder = session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(Path.Combine(this.directory, "Lib"));
        var missingFile = session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        AssertSame(OnTheDisk(project, Target, CheckMode.Product, false).Output, missingFile.Output);
        Assert.NotEqual(missingFolder.Output.Diagnostics, missingFile.Output.Diagnostics);
    }

    // SPEC 23.2.2: a Faulted result stands for no check, not even for the same one again.
    [Fact]
    public void AFaultedResultIsNeverReused()
    {
        var project = this.WriteProject("App", string.Empty, ("main.kimi", Valid));

        // A state that says neither a content nor a failure: the compiler's own fault, met by the check with every input given.
        var snapshot = Close(project, static key => key.Identity.Value.EndsWith("main.kimi", StringComparison.Ordinal) ? new() : DiskReader.Read(key));
        var session = new Session(snapshot.Input);
        var first = session.Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Faulted, first.Output.Outcome);
        Assert.True(snapshot.Gives(first.Inputs));
        Assert.NotSame(first, session.Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken));
    }

    // A held Snapshot keeps its results, for itself, for the same content that comes back, and for another Snapshot with the unit's inputs; one that
    // is neither held nor Current keeps none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHeldSnapshotKeepsItsResults(bool hold)
    {
        var project = this.WriteProject("App", "TestSources={\"t.kimi\"}", ("main.kimi", Valid), ("t.kimi", Tests));
        var session = new Session(SourceIdentity.FromPath(project));
        var first = session.Take();
        session.Hold(first);
        var result = session.Check(first, Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        this.Write("App/main.kimi", Broken);
        Assert.False(session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output.Accepted);
        if (!hold)
        {
            session.Release(first);
        }

        Assert.Equal(hold, ReferenceEquals(result, session.Check(first, Target, CheckMode.Product, false, TestContext.Current.CancellationToken)));
        this.Write("App/main.kimi", Valid);
        var again = session.Take();
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(hold, ReferenceEquals(first, again));

        this.Write("App/t.kimi", Broken);
        session.Release(first); // It is not Current any more where it was held, and unknown otherwise.
        Assert.Equal(hold, ReferenceEquals(result, session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken)));
    }

    // SPEC 23.2.2: Binding alone accepts nothing: a violation that a later phase finds rejects the unit; and the tests' errors are the Test unit's.
    [Fact]
    public void AUnitsVerdictIsTheWholeChecks()
    {
        const string moved = "func f()\n    let s = \"a\"\n    _ = s@move\n    _ = s@move\n";
        var project = this.WriteProject("App", "TestSources={\"t.kimi\"}", ("main.kimi", moved), ("t.kimi", Broken));
        var session = new Session(SourceIdentity.FromPath(project));
        var output = session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output;
        Assert.Equal((CheckOutcome.Completed, false), (output.Outcome, output.Accepted));
        Assert.Equal(nameof(DiagnosticCode.MovedPlace_Kd), Assert.Single(output.Diagnostics).Code);

        this.Write("App/main.kimi", Valid);
        var snapshot = session.Take();
        Assert.True(session.Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output.Accepted);
        Assert.Equal([("t.kimi", nameof(DiagnosticCode.MissingSyntax_Kd))], Located(session.Check(snapshot, Target, CheckMode.Test, false, TestContext.Current.CancellationToken).Output));
    }

    // SPEC 23.4, 23.5: the Snapshot of a result of an editor's server, open documents in place of their files, is what the server has checked: it has the very
    // states that the unit read, and gives the same records by the unit and by a check, in the editor's lists each once, none more and none less. Each project has
    // its own, for both of its units, also of a source that two of them read. Saved, it is the same content.
    [Fact]
    public async Task AnEditorsStateIsCheckedAsTheEditorSeesIt()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        var project = this.WriteProject("App", $"Dependencies={{{Lib}}} TestSources={{\"t.kimi\"}}", ("main.kimi", Valid), ("surrogate.kimi", "// \uFFFD\n"), ("t.kimi", Tests));
        this.WriteLock(project);
        var texts = new Dictionary<string, string>
        {
            [Path.Combine(this.directory, "App", "main.kimi")] = "\uFEFF" + Valid + Broken,
            [Path.Combine(this.directory, "App", "new.kimi")] = "func three() -> i32 => 3 +\n",
            [Path.Combine(this.directory, "App", "t.kimi")] = Tests + "func four() -> i32 => 4 +\n",
            [Path.Combine(this.directory, "Lib", "lib.kimi")] = Valid + "func five() -> i32 => 5 +\n",
        };
        var surrogate = Path.Combine(this.directory, "App", "surrogate.kimi");
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0);
        foreach (var (path, text) in texts)
        {
            harness.Open(path, text);
        }

        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(surrogate)}\",\"languageId\":\"kimi\",\"version\":1,\"text\":\"// \\ud800\\n\"}}}}}}");
        harness.At(1000);
        await harness.RunCheckAsync();

        // App's two units and Lib's, whose open source leaves its tests undecided.
        Assert.Equal(4, harness.Workspace.Units.Count);
        Assert.Equal(2, harness.Workspace.Units.Values.Select(static x => x.Result!.Snapshot).Distinct().Count());
        var expected = new HashSet<(string Path, string Code, string Range)>();
        foreach (var (key, unit) in harness.Workspace.Units)
        {
            var snapshot = unit.Result!.Snapshot;
            Assert.Equal(key.Owner, snapshot.Input);
            Assert.All(unit.Result.Inputs, x => Assert.Same(harness.Workspace.Store.Find(x.Key)!.State, snapshot.States[x.Key]));
            var output = new Session(key.Owner).Check(snapshot, key.Target, key.Kind == UnitKind.Test ? CheckMode.Test : CheckMode.Product, false, TestContext.Current.CancellationToken).Output;
            AssertSame(unit.Result.Output, output);
            expected.UnionWith(output.Diagnostics.Select(x => (output.Sources[x.Source].Path, x.Code, Range(x.Display?.Range ?? default))));
        }

        Assert.Equal(new[] { "lib.kimi", "main.kimi", "new.kimi", "surrogate.kimi", "t.kimi" }, expected.Select(static x => Path.GetFileName(x.Path)).Distinct().Order());
        var published = new List<(string Path, string Code, string Range)>();
        foreach (var path in texts.Keys.Append(surrogate).Append(project))
        {
            if (await harness.PublishesAsync(path) is [.., var last])
            {
                published.AddRange(last.GetProperty("diagnostics").EnumerateArray().Select(x => (path, x.GetProperty("code").GetString()!, Sent(x.GetProperty("range")))));
            }
        }

        Assert.Equal(expected.Order(), published.Order());

        var open = harness.Workspace.Units[new(SourceIdentity.FromPath(project), UnitKind.Test, Target)].Result!.Snapshot;
        foreach (var (path, text) in texts)
        {
            File.WriteAllText(path, text);
        }

        // What UTF-8 cannot hold cannot be saved: the file is another content.
        Assert.NotEqual(open.Id, Close(project).Id);
        Assert.Equal(open.Id, Close(project, key => key == InputKey.File(surrogate) ? open.States[key] : DiskReader.Read(key)).Id);

        static string Range(SourceRange range) => $"{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}";
        static string Sent(JsonElement range) => $"{End(range, "start")}-{End(range, "end")}";
        static string End(JsonElement range, string end) => $"{range.GetProperty(end).GetProperty("line").GetInt32()}:{range.GetProperty(end).GetProperty("character").GetInt32()}";
    }

    // The lock of the project's Product and Test partitions, as restore writes it.
    private void WriteLock(string project)
        => DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), Target, Compilation.CurrentLanguageVersion), TestContext.Current.CancellationToken);
}
