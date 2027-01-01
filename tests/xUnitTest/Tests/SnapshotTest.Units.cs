// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.2.3, 23.4: a target's units on one Snapshot with their common verdict, what they did not look at, and what changed between two Snapshots.
public sealed partial class SnapshotTest
{
    private const string Linux = "x86_64-unknown-linux-musl";
    private const string Tested = "TestSources={\"t.kimi\"}";
    private const string Marked = Valid + Tests;

    // DECISIONS CS-M7: the tests are checked beside the Product where the watch would check them: with TestSources, with a #Test, and where the
    // Product cannot tell; a mode that is asked for is that unit alone. What is not known to be there is said to be not known.
    [Theory]
    [InlineData(Tested, Valid, null, "Product Test", TestPresence.Yes, "Execution")]
    [InlineData("", Marked, null, "Product Test", TestPresence.Yes, "Execution")]
    [InlineData("", Valid, null, "Product", TestPresence.No, "Execution")]
    [InlineData("", Broken, null, "Product Test", TestPresence.Unknown, "Execution")]
    [InlineData(Tested, Valid, CheckMode.Product, "Product", TestPresence.Yes, "Mode Test True;Execution")]
    [InlineData("", Broken, CheckMode.Product, "Product", TestPresence.Unknown, "Mode Test False;Execution")]
    [InlineData("", Valid, CheckMode.Product, "Product", TestPresence.No, "Execution")]
    [InlineData(Tested, Valid, CheckMode.Test, "Test", TestPresence.Yes, "Mode Product True;Execution")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}", "#if debug\n    func two() -> i32 => none\n", null, "Product", TestPresence.No, "Target x86_64-unknown-linux-musl True;Debug true True;Execution")]
    public void ATargetIsCheckedWithItsTestsAndSaysWhatItLeavesOut(string settings, string main, CheckMode? mode, string modes, TestPresence tests, string left)
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", settings, ("main.kimi", main), ("t.kimi", Tests))));
        if (settings != Tested)
        {
            File.Delete(Path.Combine(this.directory, "App", "t.kimi"));
        }

        var check = session.CheckUnits(session.Take(), Target, mode, false, TestContext.Current.CancellationToken);
        Assert.Equal(modes, string.Join(' ', check.Document.Units.Select(static x => x.Unit.Mode)));
        Assert.Equal((tests, main != Broken), (check.Tests, check.Document.Accepted));
        Assert.Equal(left, Left(check));
    }

    // SPEC 23.2.3: where no unit can be formed the one that is asked for is Blocked, with the command's reason, and both modes would say it twice.
    [Theory]
    [InlineData("Targets={} " + Tested, "At least one compilation target must be configured.")]
    [InlineData("Targets={\"none\"", "Invalid project configuration")]
    public void AProjectWithoutATargetIsBlockedOnce(string settings, string note)
    {
        var project = this.WriteProject("App", settings, ("main.kimi", Valid), ("t.kimi", Tests));
        var session = new Session(SourceIdentity.FromPath(project));
        var snapshot = session.Take();
        var (configured, chosen) = session.TargetsOf(snapshot);
        Assert.Empty(configured);
        Assert.Null(chosen);
        var check = session.CheckUnits(snapshot, string.Empty, null, false, TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Blocked, check.Document.Outcome);
        Assert.Contains(Assert.Single(check.Document.Units).Diagnostics, x => x.Note!.Contains(note, StringComparison.Ordinal));
        Assert.EndsWith("Debug true False;Execution", Left(check), StringComparison.Ordinal);
    }

    // The target of a check that names none is the project's one, else the host's among several, else none; a lone .kimi has the host's and takes any.
    [Fact]
    public void TheTargetsAreTheConfiguredOnes()
    {
        var host = TargetProfile.Host?.Target;
        AssertTargets(this.WriteProject("One", $"Targets={{\"{Linux}\"}}"), [Linux], Linux);
        AssertTargets(this.WriteProject("Both", $"Targets={{\"{Linux}\" \"{Target}\"}}"), [Linux, Target], host);
        AssertTargets(this.WriteProject("None", "Targets={\"a\" \"b\"}"), ["a", "b"], null);

        var lone = new Session(SourceIdentity.FromPath(this.Write("Lone/main.kimi", "let x = 1\n_ = x\n" + Tests)));
        Assert.False(lone.IsProjectFile);
        var (configured, chosen) = lone.TargetsOf(lone.Take());
        Assert.Empty(configured);
        Assert.Equal(host, chosen);
        var check = lone.CheckUnits(lone.Take(), Linux, null, true, TestContext.Current.CancellationToken);
        Assert.True(check.Document.Accepted);
        Assert.Equal([(Linux, CheckMode.Product, true), (Linux, CheckMode.Test, true)], check.Document.Units.Select(static x => (x.Unit.Target, x.Unit.Mode, x.Unit.Debug)));
        Assert.Equal("Execution", Left(check));

        static void AssertTargets(string project, string[] expected, string? expectedDefault)
        {
            var session = new Session(SourceIdentity.FromPath(project));
            var targets = session.TargetsOf(session.Take());
            Assert.Equal(expected, targets.Configured);
            Assert.Equal(expectedDefault, targets.Default);
        }
    }

    // A cancelled check leaves no result: the unit is checked when it is asked for again.
    [Fact]
    public void ACancelledCheckLeavesNoResult()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", Tested, ("main.kimi", Valid), ("t.kimi", Tests))));
        var snapshot = session.Take();
        Assert.Throws<OperationCanceledException>(() => session.CheckUnits(snapshot, Target, null, false, new(true)));
        Assert.True(session.CheckUnits(snapshot, Target, null, false, TestContext.Current.CancellationToken).Document.Accepted);
    }

    // Of the files that both states speak of, those that differ; a state speaks of a file that its folder's listing leaves out, and not of one that
    // it never came to ask for.
    [Fact]
    public void TwoStatesSayWhichFilesDiffer()
    {
        var project = this.WriteTree("one");
        var session = new Session(SourceIdentity.FromPath(project));
        var first = session.Take();
        Assert.Empty(first.ChangedSince(first.States));

        this.Write("one/App/main.kimi", Valid + "\n");
        this.Write("one/App/new.kimi", Valid.Replace("one", "two", StringComparison.Ordinal));
        this.Write("one/App/unread.txt", "changed");
        File.Delete(Path.Combine(this.directory, "one", "App", "t.kimi"));
        var second = session.Take();
        Assert.Equal(["App/main.kimi True True", "App/new.kimi False True", "App/t.kimi True False"], Changed(second, first));
        Assert.Equal(["App/main.kimi True True", "App/new.kimi True False", "App/t.kimi False True"], Changed(first, second));

        // A project file that breaks names no source and no dependency any more: they are not gone.
        this.Write("one/App/App.kimiproj", "Targets={");
        Assert.Equal(["App/App.kimiproj True True"], Changed(session.Take(), second));

        string[] Changed(Snapshot now, Snapshot before)
            => [.. now.ChangedSince(before.States).Select(x => $"{Path.GetRelativePath(Path.Combine(this.directory, "one"), x.File).Replace('\\', '/')} {x.Was} {x.Is}")];
    }

    // SPEC 23.3: the line of a related place stands beside it, for a reader without the file.
    [Fact]
    public void ARelatedPlaceHasItsLine()
    {
        const string lent = "func f()\n    var total = 1\n    let read = total@ref\n    total = 2\n    let again = read@copy\n    _ = again\n";
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", string.Empty, ("main.kimi", lent))));
        var record = Assert.Single(session.Check(session.Take(), Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Output.Diagnostics);
        Assert.Equal(["borrow", "loan"], record.Related!.Select(static x => x.Role));
        Assert.Equal([new(3, "    let read = total@ref", 15, 9), new(5, "    let again = read@copy", 16, 4)], record.RelatedLines!.Select(static x => x!.Value));
    }

    private static string Left(SnapshotCheck check)
        => string.Join(';', check.NotChecked([]).Select(static x => x.Kind == UncheckedKind.Execution ? "Execution" : $"{x.Kind} {x.Name} {x.Known}"));
}
