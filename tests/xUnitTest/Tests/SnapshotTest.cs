// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.2.1, 23.2.2: a project's inputs closed once (Snapshot), and the checks on them (Session), which say what a check on the disk said then.
public sealed partial class SnapshotTest : IDisposable
{
    private const string Valid = "func one() -> i32 => 1\n";
    private const string Broken = "func two() -> i32 => 2 +\n";
    private const string Tests = "#Test\nfunc works()\n    $expect(true)\n";
    private const string Lib = "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}";
    private const string LibIdentity = "PackageId=\"lib\" PackageVersion=\"1\"";

    private static readonly string Target = TargetProfile.Windows.Target;

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-snapshot-" + Guid.NewGuid().ToString("N"));

    public SnapshotTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    // The closing asks for whatever a check asks for: every stored project, each target, mode and Debug setting, record for record.
    [Fact]
    public void AStoredProjectIsCheckedOnASnapshotAsOnTheDisk()
    {
        string[] projects = [.. new[] { "docs/examples", "tests/linux-elf" }.SelectMany(static x => Directory.GetFiles(Path.Combine(Repository.Root, x), "*.kimiproj", SearchOption.AllDirectories))];
        Assert.True(projects.Length >= 45);
        Parallel.ForEach(projects, new() { MaxDegreeOfParallelism = 4 }, static x => AssertAsOnTheDisk(x));
    }

    // Each place where a check stops reading, so that the closing must not stop there, or has another input in another mode.
    [Theory]
    [InlineData("no target", "Targets={}", "", CheckOutcome.Blocked)]
    [InlineData("no target, tests", "Targets={} TestSources={\"t.kimi\"}", "", CheckOutcome.Blocked)]
    [InlineData("an unresolved dependency", $"Dependencies={{{Lib}}} TestSources={{\"t.kimi\"}}", "", CheckOutcome.Blocked)]
    [InlineData("an unresolved test dependency beside a lock", $"TestDependencies={{{Lib}}}", "", CheckOutcome.Blocked)]
    [InlineData("a target without a profile row", "Targets={\"unknown-none-elf\"} TestSources={\"t.kimi\"}", "unknown-none-elf", CheckOutcome.Blocked)]
    [InlineData("several targets", "Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}", "x86_64-unknown-linux-musl", CheckOutcome.Completed)]
    [InlineData("a project that does not load", "Targets=", "", CheckOutcome.Blocked)]
    [InlineData("an invalid configuration", "TestSources={\"t.kimi\" \"t.kimi\"}", "", CheckOutcome.Blocked)]
    public void WhereACheckStopsReadingTheClosingGoesOn(string stop, string settings, string target, CheckOutcome product)
    {
        var project = this.WriteProject("App", settings, ("main.kimi", Valid), ("t.kimi", Tests));
        if (stop.Contains("lock", StringComparison.Ordinal))
        {
            this.Write("App/App.kimi.lock.json", "{}");
        }

        AssertAsOnTheDisk(project, target);
        Assert.Equal(product == CheckOutcome.Completed, OnTheDisk(project, target, CheckMode.Product, false).Output.Outcome == CheckOutcome.Completed);
    }

    // IMPL 20.3.1: a lone source has one input. Its state stands for the question whether it exists, so it is there also where the host has no
    // target, and for each target that is named.
    [Fact]
    public void ALoneSourceIsClosedWithItsOneFile()
    {
        var source = this.Write("main.kimi", Valid);
        AssertAsOnTheDisk(source, string.Empty, Target, "x86_64-unknown-linux-musl", "unknown-none-elf");
        Assert.Equal(InputKey.File(source), Assert.Single(Close(source).States).Key);
        AssertAsOnTheDisk(Path.Combine(this.directory, "missing.kimi"), Target);
    }

    // SPEC 23.2.1: an input that cannot be read keeps no other from being read, and one of the tests alone says nothing of the Product.
    [Fact]
    public void AnUnreadableInputLeavesItsSiblingsAndTheOtherMode()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Broken));
        var project = this.WriteProject("App", $"TestDependencies={{{Lib}}}", ("A.kimi", Valid), ("B.kimi", Broken));
        var unreadable = Path.Combine(this.directory, "App", "A.kimi");
        var snapshot = Close(project, TestInputs.Failing(unreadable, new UnauthorizedAccessException("denied")));
        Assert.False(snapshot.States[InputKey.File(unreadable)].Established);
        Assert.NotNull(snapshot.States[InputKey.File(Path.Combine(this.directory, "App", "B.kimi"))].Content);
        Assert.NotNull(snapshot.States[InputKey.File(Path.Combine(this.directory, "Lib", "lib.kimi"))].Content);
        Assert.Equal(
            [("A.kimi", nameof(DiagnosticCode.SourceReadFailed_Kd)), ("B.kimi", nameof(DiagnosticCode.MissingSyntax_Kd))],
            Located(new Session(snapshot.Input).Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output));

        var tested = this.WriteProject("Tested", "TestSources={\"t.kimi\"}", ("main.kimi", Valid), ("t.kimi", Tests));
        snapshot = Close(tested, TestInputs.Failing(Path.Combine(this.directory, "Tested", "t.kimi"), new UnauthorizedAccessException("denied")));
        var session = new Session(snapshot.Input);
        Assert.True(session.Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output.Accepted);
        Assert.Equal([("t.kimi", nameof(DiagnosticCode.SourceReadFailed_Kd))], Located(session.Check(snapshot, Target, CheckMode.Test, false, TestContext.Current.CancellationToken).Output));
    }

    // SPEC 23.2.1: the first observation of an input counts for every target and both modes, also where it changes while the others are read.
    [Fact]
    public void AnInputThatChangesWhileTheInputsAreTakenIsObservedOnce()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Broken));
        var project = this.WriteProject("App", "TestSources={\"t.kimi\"}", ("main.kimi", Valid), ("t.kimi", Tests));
        var before = Units(project, Target).ToDictionary(static x => x, x => OnTheDisk(project, x.Target, x.Mode, x.Debug).Output);
        var asked = new List<InputKey>();
        var snapshot = Close(project, key =>
        {
            var state = DiskReader.Read(key);
            asked.Add(key);
            if (key == InputKey.File(project))
            {
                this.WriteProject("App", $"Targets={{\"x86_64-unknown-linux-musl\"}} Dependencies={{{Lib}}}");
            }

            return state;
        });
        Assert.Equal(asked, asked.Distinct());
        Assert.Equal(asked.Count, snapshot.States.Count);
        Assert.All(before, x => AssertSame(x.Value, new Session(snapshot.Input).Check(snapshot, x.Key.Target, x.Key.Mode, x.Key.Debug, TestContext.Current.CancellationToken).Output));
    }

    // SPEC 23.2.1: a listing and its files are observed at different times. A listed file that has gone is an absence, which the check reports; one that
    // came after the listing belongs to the next Snapshot.
    [Fact]
    public void AListedFileThatWentIsAbsent()
    {
        var project = this.WriteProject("App", string.Empty, ("gone.kimi", Valid), ("main.kimi", Valid));
        var gone = Path.Combine(this.directory, "App", "gone.kimi");
        var late = Path.Combine(this.directory, "App", "late.kimi");
        var snapshot = Close(project, key =>
        {
            var state = DiskReader.Read(key);
            if (key.Kind == InputKind.Listing)
            {
                File.Move(gone, late);
            }

            return state;
        });
        Assert.True(snapshot.States[InputKey.File(gone)].Absent);
        Assert.DoesNotContain(InputKey.File(late), snapshot.States.Keys);
        Assert.Equal([("gone.kimi", nameof(DiagnosticCode.SourceReadFailed_Kd))], Located(new Session(snapshot.Input).Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output));
    }

    // SPEC 23.2.1: a check on a Snapshot is a check of the inputs that it holds, whatever became of the files: the tests also where only the
    // Product was asked for before.
    [Fact]
    public void FilesThatChangeAfterASnapshotDoNotChangeItsChecks()
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", "public group Numbers\n    public func one() -> i32 => 1\n"));
        var project = this.WriteProject("App", $"Dependencies={{{Lib}}} TestSources={{\"t.kimi\"}}", ("main.kimi", "alias Lib.Numbers\n\nfunc two() -> i32 => one() + one()\n"), ("t.kimi", Tests + Broken));
        this.WriteLock(project);
        var units = Units(project, Target).ToArray();
        var before = units.Select(x => OnTheDisk(project, x.Target, x.Mode, x.Debug).Output).ToArray();
        Assert.True(before[0].Accepted);
        var session = new Session(SourceIdentity.FromPath(project));
        var snapshot = session.Take();
        AssertSame(before[0], session.Check(snapshot, units[0].Target, units[0].Mode, units[0].Debug, TestContext.Current.CancellationToken).Output);

        Directory.Delete(Path.Combine(this.directory, "Lib"), true);
        Directory.Delete(Path.Combine(this.directory, "App"), true);
        Assert.All(units.Zip(before), x => AssertSame(x.Second, session.Check(snapshot, x.First.Target, x.First.Mode, x.First.Debug, TestContext.Current.CancellationToken).Output));
    }

    // SPEC 23.2.2: a question outside the closed inputs is a violated contract: the check is Faulted, with its one record, and nothing is read
    // for it. A fault while the inputs are taken ends the reading of its unit alone.
    [Fact]
    public void AQuestionOutsideTheCatalogueFaultsTheCheck()
    {
        var project = this.WriteProject("App", "TestSources={\"t.kimi\"}", ("main.kimi", Valid), ("t.kimi", Tests));
        var supply = TestInputs.Failing(Path.Combine(this.directory, "App", "t.kimi"), new InvalidOperationException("supplier"));
        var asked = 0;
        var snapshot = Close(project, key =>
        {
            asked++;
            return supply(key);
        });
        var closed = asked;
        var session = new Session(snapshot.Input);
        Assert.True(session.Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output.Accepted);
        AssertFaulted(session.Check(snapshot, Target, CheckMode.Test, false, TestContext.Current.CancellationToken).Output);
        AssertFaulted(new Session(SourceIdentity.FromPath(this.WriteProject("Other", string.Empty, ("main.kimi", Valid)))).Check(snapshot, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output);
        Assert.Equal(closed, asked);

        static void AssertFaulted(CheckOutput output)
        {
            Assert.Equal(CheckOutcome.Faulted, output.Outcome);
            var record = Assert.Single(output.Diagnostics);
            Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), record.Code);
            Assert.Contains("outside the closed inputs", record.Note, StringComparison.Ordinal);
        }
    }

    // SPEC 23.2.1: the identity is the content's, in whatever folder it stands and whenever it was written.
    [Fact]
    public void OneContentHasOneIdentity()
    {
        var first = this.WriteTree("one");
        var second = this.WriteTree("two");
        var id = Close(first).Id;
        Assert.Equal(64, id.Length);
        Assert.Equal(id, Close(second).Id);

        var main = this.Write("one/App/main.kimi", Valid + "// changed\n");
        Assert.NotEqual(id, Close(first).Id);
        this.Write("one/App/main.kimi", Valid);
        File.SetLastWriteTimeUtc(main, new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(id, Close(first).Id);
    }

    // SPEC 23.2.1: each input takes part in the identity: a content, a listing, an absence, a failure.
    [Theory]
    [InlineData("App/App.kimiproj")]
    [InlineData("App/t.kimi")]
    [InlineData("App/new.kimi")]
    [InlineData("App/App.kimi.lock.json")]
    [InlineData("Lib/Lib.kimiproj")]
    [InlineData("Lib/lib.kimi")]
    [InlineData("Lib/new.kimi")]
    public void EachInputTakesPartInTheIdentity(string file)
    {
        var project = this.WriteTree("one");
        var id = Close(project).Id;
        var path = Path.GetFullPath(Path.Combine(this.directory, "one", file));
        var text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        this.Write("one/" + file, text + " ");
        var changed = Close(project).Id;
        var failed = Close(project, TestInputs.Failing(path, new UnauthorizedAccessException("denied"))).Id;
        var otherwise = Close(project, TestInputs.Failing(path, new IOException("held"))).Id;
        File.Delete(path);
        string[] all = [id, changed, failed, otherwise, Close(project).Id];
        Assert.Equal(file.EndsWith("new.kimi", StringComparison.Ordinal) || file.EndsWith(".json", StringComparison.Ordinal) ? 4 : 5, all.Distinct().Count());
        this.Write("one/" + file, text);
        Assert.Equal(text.Length != 0, id == Close(project).Id);
    }

    // SPEC 2.1, 23.2.1: an open text is the file of its bytes, its own leading U+FEFF the mark where the file has none; what UTF-8 cannot hold is
    // equal to the same text alone.
    [Theory]
    [InlineData("x", false, "x", true)]
    [InlineData("x", true, "\uFEFFx", true)]
    [InlineData("\uFEFFx", false, "\uFEFFx", true)]
    [InlineData("\uFEFFx", true, "\uFEFFx", false)]
    [InlineData("\uFEFFx", true, "\uFEFF\uFEFFx", true)]
    [InlineData("<D800>", false, "\uFFFD", false)]
    public void AnOpenTextHasTheIdentityOfItsBytes(string text, bool hasBom, string file, bool same)
    {
        text = text.Replace("<D800>", "\uD800", StringComparison.Ordinal);
        var source = Path.Combine(this.directory, "main.kimi");
        var open = Id(SourceContent.FromText(text, hasBom));
        Assert.Equal(same, open == Id(SourceContent.FromBytes(Encoding.UTF8.GetBytes(file))));
        Assert.Equal(open, Id(SourceContent.FromText(new string(text), hasBom)));
        Assert.NotEqual(open, Id(SourceContent.FromText(text, !hasBom)));
        Assert.NotEqual(open, Id(SourceContent.FromText(text.Replace('\uD800', '\uD801') + (text.Contains('\uD800') ? string.Empty : "y"), hasBom)));

        string Id(SourceContent content) => Close(source, _ => new() { Content = content }).Id;
    }

    // SPEC 23.2.1: a failure is its type and its code, never its words. It is no absence, also where the host says the same of both (a folder in the
    // file's place is no file), and no empty content.
    [Fact]
    public void AFailureIsItsTypeAndItsCode()
    {
        var source = Path.Combine(this.directory, "main.kimi");
        InputState[] states =
        [
            Failed(new IOException("held", 1)),
            Failed(new IOException("held", 2)),
            Failed(new IOException("the document is out of sync")),
            Failed(new DesynchronizedInputException()),
            new() { Established = false, Failure = new(new IOException("held", 1)), Absent = true },
            new() { Content = SourceContent.FromBytes([]) },
        ];
        var ids = Array.ConvertAll(states, Id);
        Assert.Equal(states.Length, ids.Distinct().Count());
        Assert.Equal(ids[0], Id(Failed(new IOException("gehalten", 1))));

        string Id(InputState state) => Close(source, _ => state).Id;
        static InputState Failed(Exception exception) => InputState.Unestablished(new(exception));
    }

    // SPEC 23.2.1, IMPL 20.1: a listing keeps every name as it is spelled. Two that differ in case are one input on Windows; the catalogue holds
    // both names, the check reports them, and their identity is not that of one.
    [Fact]
    public void AListingKeepsItsNames()
    {
        var project = this.WriteProject("App", string.Empty);
        var folder = Path.GetDirectoryName(project)!;
        var both = Close(project, Listing("Foo.kimi", "foo.kimi"));
        var output = new Session(both.Input).Check(both, Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output;
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Contains("'Foo.kimi', 'foo.kimi'", Assert.Single(output.Diagnostics).Note, StringComparison.Ordinal);
        string[][] others = [["Foo.kimi"], ["foo.kimi"], ["foo.kimi", "Foo.kimi"], ["Foo.kimi", "FOO.kimi"]];
        Assert.Equal(5, others.Select(x => Close(project, Listing(x)).Id).Append(both.Id).Distinct().Count());

        Func<InputKey, InputState> Listing(params string[] names) => key =>
            key.Kind == InputKind.Listing ? new() { Names = [.. names.Select(x => Path.Combine(folder, x))] } :
            key.Identity.Value.EndsWith(".kimi", StringComparison.Ordinal) ? new() { Content = SourceContent.FromText(Valid, false) } : DiskReader.Read(key);
    }

    private static Snapshot Close(string input, Func<InputKey, InputState>? observe = null)
        => Snapshot.Close(Kimigayo.CreateSilent(), SourceIdentity.FromPath(input), observe ?? DiskReader.Read);

    private static (CheckOutput Output, UnitInputs Inputs) OnTheDisk(string input, string target, CheckMode mode, bool debug)
    {
        var kimigayo = Kimigayo.CreateSilent();
        var inputs = TestInputs.Disk();
        var output = Project.Load(kimigayo, null, input, inputs, target, out var project) ?? CheckService.Run(project!, target, mode, debug, inputs, TestContext.Current.CancellationToken);
        return (output, inputs);
    }

    // The given targets, or the project's.
    private static IEnumerable<(string Target, CheckMode Mode, bool Debug)> Units(string input, params string[] targets)
    {
        if (targets.Length == 0)
        {
            _ = Project.Load(Kimigayo.CreateSilent(), null, input, TestInputs.Disk(), null, out var project);
            targets = project!.ProjectFile.Targets;
        }

        return from target in targets from mode in new[] { CheckMode.Product, CheckMode.Test } from debug in new[] { false, true } select (target, mode, debug);
    }

    private static void AssertAsOnTheDisk(string input, params string[] targets)
    {
        var snapshot = Close(input);
        var session = new Session(snapshot.Input);
        foreach (var (target, mode, debug) in Units(input, targets))
        {
            var (expected, inputs) = OnTheDisk(input, target, mode, debug);
            var actual = session.Check(snapshot, target, mode, debug, TestContext.Current.CancellationToken);
            AssertSame(expected, actual.Output);
            Assert.Equal(inputs.Recorded.Keys, actual.Inputs.Keys);
            Assert.NotEqual(CheckOutcome.Faulted, actual.Output.Outcome);
        }
    }

    private static void AssertSame(CheckOutput expected, CheckOutput actual)
    {
        Assert.Equal(expected.Diagnostics, actual.Diagnostics);
        Assert.Equal(expected.Sources, actual.Sources);
        Assert.Equal((expected.Outcome, expected.Accepted, expected.Presence, expected.ReadsDebug), (actual.Outcome, actual.Accepted, actual.Presence, actual.ReadsDebug));
    }

    private static (string File, string Code)[] Located(CheckOutput output)
        => [.. output.Diagnostics.Select(x => (Path.GetFileName(output.Sources[x.Source].Path), x.Code))];

    // App, whose tests use Lib, which has a source of its own; no lock.
    private string WriteTree(string root)
    {
        this.WriteProject(root + "/Lib", LibIdentity, ("lib.kimi", "public func two() -> i32 => 2\n"));
        return this.WriteProject(root + "/App", $"TestSources={{\"t.kimi\"}} TestDependencies={{{Lib}}}", ("main.kimi", Valid), ("t.kimi", Tests));
    }

    private string WriteProject(string name, string settings, params (string File, string Text)[] sources)
    {
        foreach (var (file, text) in sources)
        {
            this.Write($"{name}/{file}", text);
        }

        var targets = settings.Contains("Targets=", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{Target}\"}} ";
        return this.Write($"{name}/{Path.GetFileName(name)}.kimiproj", $"OutputKind=\"Library\" {targets}{settings}");
    }

    private string Write(string file, string text)
    {
        var path = Path.GetFullPath(Path.Combine(this.directory, file));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }
}
