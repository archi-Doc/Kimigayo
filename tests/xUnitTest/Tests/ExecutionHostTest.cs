// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using Xunit;

namespace XunitTest;

/// <summary>The host that builds and runs a project's tests for a server: what it prepares of a state of the project (Session.PrepareRun, ExecutionHost.Prepare).</summary>
public sealed partial class ExecutionHostTest : IDisposable
{
    private const string Works = "#Test\nfunc works() => $expect(true)\n";
    private const string Broken = "func one() -> i32 => 1 +\n";
    private const string NoSupply = "group Native\n    #LibraryImport(\"observer\", \"observe\")\n    public unsafe func observe() -> i32\n#Test\nfunc works()\n    var n: i32 = 0\n    unsafe => n = Native.observe()\n    $expect(n == 1)\n";
    private const string NotHere = "The host runs the Windows target's executables.";

    private static readonly string Target = TargetProfile.Windows.Target;
    private static readonly string Other = TargetProfile.Linux.Target;

    private readonly string directory = Directory.CreateTempSubdirectory("kimi-host-").FullName;

    private string Root => Path.Combine(this.directory, "root");

    public void Dispose() => TestFolder.Delete(this.directory);

    // Each end of a preparation but the last leaves no folder of a program, and until there is something to generate not even the server's; the project's own
    // folder stays as it was. A target that this host does not run is refused before the check; one that the project does not have is the check's to name.
    [Theory]
    [InlineData("the other target", 2, "other", Works, null, nameof(PreparationEnd.NoHost), false)]
    [InlineData("the host's target of two", 2, "host", Works, "another", nameof(PreparationEnd.NoneChosen), false)]
    [InlineData("no target of two", 2, "", Works, null, nameof(PreparationEnd.Rejected), false)]
    [InlineData("a target that is not configured", 1, "other", Works, null, nameof(PreparationEnd.Rejected), false)]
    [InlineData("a project that does not load", -1, "host", Works, null, nameof(PreparationEnd.Rejected), false)]
    [InlineData("a broken source", 1, "host", Broken, null, nameof(PreparationEnd.Rejected), false)]
    [InlineData("no tests", 1, "host", "func one() -> i32 => 1\n", null, nameof(PreparationEnd.NoneChosen), false)]
    [InlineData("no supply", 1, "host", NoSupply, null, nameof(PreparationEnd.NotGenerated), true)]
    [InlineData("accepted", 1, "host", Works, "ork", nameof(PreparationEnd.Ready), true)]
    public void APreparationEndsInOneOfItsWays(string row, int targets, string target, string source, string? filter, string end, bool made)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var settings = targets < 0 ? "Targets=" : $"Targets={{\"{Target}\"{(targets == 2 ? $" \"{Other}\"" : string.Empty)}}}";
        settings += source == NoSupply ? $" NativeRequirements={{\"{Target}\"={{observer={{Kind=\"import\" ContractId=\"o.v1\"}}}}}}" : string.Empty;
        var session = this.Open(source, settings);
        var before = this.Files();
        using var host = new ExecutionHost(this.Root);
        var (preparation, check) = session.PrepareRun(session.Take(), target switch { "host" => Target, "other" => Other, _ => target }, false, new TestCall(new(null, filter)), host, TestContext.Current.CancellationToken);
        Assert.Equal((row, end), (row, preparation.End.ToString()));
        Assert.Equal(end == nameof(PreparationEnd.NoHost) ? null : end != nameof(PreparationEnd.Rejected), check?.Document.Accepted);
        Assert.Equal(check?.Document.Accepted == true ? (source.Contains("#Test", StringComparison.Ordinal) ? 1 : 0) : null, preparation.Catalog?.Cases.Count);
        Assert.Equal(row == "no supply" ? [nameof(DiagnosticCode.ArtifactPublicationFailed_Kd)] : [], preparation.Emission?.Diagnostics.Select(static x => x.Code) ?? []);
        Assert.Equal(made, Directory.Exists(this.Root));
        Assert.Equal(end == nameof(PreparationEnd.Ready) ? [preparation.Program!.Folder] : [], made ? Directory.GetDirectories(this.Root, "p*", SearchOption.AllDirectories) : []);
        Assert.Equal(before, this.Files());
    }

    // The unit's result is the one that a check records, and a rejected one that stands is taken: an accepted one is checked once more, since its compilation is
    // gone, and a Faulted one stands for none. What is checked hears that it is cancelled, and what stands does not ask.
    [Theory]
    [InlineData(Works, true, true)]
    [InlineData(Broken, true, false)]
    [InlineData(null, false, true)]
    public void AUnitIsRecordedAndARejectedOneIsTaken(string? source, bool recorded, bool checkedAgain)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var session = this.Open(source ?? Works);

        // A state that says neither a content nor a failure: the compiler's own fault (SnapshotTest.AFaultedResultIsNeverReused).
        var snapshot = source is not null ? session.Take() : Snapshot.Close(
            Kimigayo.CreateSilent(),
            SourceIdentity.FromPath(this.ProjectFile()),
            static x => x.Identity.Value.EndsWith("main.kimi", StringComparison.Ordinal) ? new() : DiskReader.Read(x));
        using var host = new ExecutionHost(this.Root);
        var first = Prepare();
        Assert.Equal(recorded, Record.Exception(Check) is null);
        Assert.Equal(checkedAgain, Record.Exception(() => Prepare(true)) is OperationCanceledException);
        Assert.Equal(first.Document.Units[0].Diagnostics, Prepare().Document.Units[0].Diagnostics);
        Assert.Equal(recorded, Record.Exception(Check) is null);

        SnapshotCheck Prepare(bool cancelled = false) => session.PrepareRun(snapshot, Target, false, TestCall.All, host, cancelled ? new(true) : TestContext.Current.CancellationToken).Check!;
        void Check() => session.Check(snapshot, Target, CheckMode.Test, false, new(true));
    }

    // A server without a folder says what the system said, and has one the next time if it can.
    [Fact]
    public void AFolderThatCannotBeMadeIsAnEndOfItsOwn()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var session = this.Open(Works);
        File.WriteAllText(this.Root, string.Empty);
        using var host = new ExecutionHost(this.Root);
        var (failed, check) = session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken);
        Assert.Equal((PreparationEnd.Failed, true, 1), (failed.End, check!.Document.Accepted, failed.Catalog!.Cases.Count));
        Assert.Contains(this.Root, failed.Text, StringComparison.Ordinal);
        File.Delete(this.Root);
        Assert.Equal(PreparationEnd.Ready, session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken).Preparation.End);
    }

    // Let go twice is let go once; and what is prepared behind that lies in a folder that a later server finds, since somebody holds its mark.
    [Fact]
    public void AHostThatWasLetGoLeavesNothingWithoutAMark()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var session = this.Open(Works);
        using (var host = new ExecutionHost(this.Root))
        {
            Prepare(host);
            host.Dispose();
            Assert.Empty(Directory.GetDirectories(this.Root));
            host.Dispose();
            Prepare(host);
            Assert.True(File.Exists(Path.Combine(Assert.Single(Directory.GetDirectories(this.Root)), ".server")));
        }

        Assert.Empty(Directory.GetDirectories(this.Root));

        void Prepare(ExecutionHost host) => Assert.Equal(PreparationEnd.Ready, session.PrepareRun(session.Take(), Target, false, TestCall.All, host, TestContext.Current.CancellationToken).Preparation.End);
    }

    // A cancelled one has no result and makes nothing, and a program holds no part of the compilation that it was generated from.
    [Fact]
    public void APreparationIsCancelledWholeAndHoldsNoCompilation()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var session = this.Open(Works);
        using var host = new ExecutionHost(this.Root);
        Assert.ThrowsAny<OperationCanceledException>(() => session.PrepareRun(session.Take(), Target, false, TestCall.All, host, new(true)));
        var (program, compilation) = this.Prepare(host);
        Assert.Equal(["p1"], Directory.GetDirectories(this.Root, "p*", SearchOption.AllDirectories).Select(Path.GetFileName));
        GC.Collect();
        Assert.False(compilation.IsAlive);
        Assert.Equal(["works"], program.Tests!.Catalog.Cases.Select(static x => x.Name));
    }

    // One that was stopped while it waited for another starts nothing.
    [Fact]
    public async Task AStoppedRunBeginsNothing()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        this.Open(Works);
        using var host = new ExecutionHost(this.Root);
        var began = new List<RunPhase>();
        var result = await host.Run(this.Prepare(host).Program, TestCall.All, began.Add, NoProgram, static _ => { }, new(true));
        Assert.Equal((RunEnd.Stopped, 0), (result.End, began.Count));
    }

    private static void NoProgram(RanProgram ran) => Assert.Fail("A program was started.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private (PreparedProgram Program, WeakReference Compilation) Prepare(ExecutionHost host)
    {
        var inputs = TestInputs.Disk();
        Assert.Null(Project.Load(Kimigayo.CreateSilent(), null, this.ProjectFile(), inputs, Target, out var project));
        var context = new CheckContext(inputs);
        Assert.True(CheckService.Run(project!, Target, CheckMode.Test, false, context, TestContext.Current.CancellationToken).Accepted);
        Assert.ThrowsAny<OperationCanceledException>(() => host.Prepare(context, TestCall.All, new(true)));
        Assert.False(Directory.Exists(this.Root));
        return (host.Prepare(context, TestCall.All, TestContext.Current.CancellationToken).Program!, new(context.Compilation));
    }

    // A session on a project with one source.
    private Session Open(string source, string? settings = null, string name = "App", string kind = "Library")
    {
        var project = this.ProjectFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, $"OutputKind=\"{kind}\" Optimization=\"O0\" {settings ?? $"Targets={{\"{Target}\"}}"}");
        File.WriteAllText(Path.Combine(this.directory, name, "main.kimi"), source);
        return new(SourceIdentity.FromPath(project));
    }

    private string ProjectFile(string name = "App") => Path.Combine(this.directory, name, "App.kimiproj");

    // Everything in the project's folder, with the time of its last change.
    private string[] Files()
        => [.. Directory.GetFileSystemEntries(Path.Combine(this.directory, "App"), "*", SearchOption.AllDirectories).Select(static x => $"{x} {File.GetLastWriteTimeUtc(x).Ticks}")];
}
