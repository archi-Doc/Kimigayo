// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

// What a run keeps of a case as it ends (CaseReader): how it ended, the lines of its places as the state had them, and the end of its output. No case runs here: each test writes the
// outcome that a worker leaves.
public sealed class RanCaseTest : IDisposable
{
    private const string Settings = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}";
    private const string Source = "#Test\nfunc first()\n    let price = 198\n    $require(price == 180)\n\n#Test\nfunc second() => $expect(true)\n";

    private readonly string directory = Directory.CreateTempSubdirectory("kimi-case-").FullName;
    private TestCatalog? catalog;

    public void Dispose() => Directory.Delete(this.directory, true);

    // Every way in which a case can end, and whether it ended by itself. What passed is a case that ran whole without anything that the runner has to say.
    [Theory]
    [InlineData("normal", true, true, 0, null, nameof(CaseEnd.Passed), true)]
    [InlineData("normal", true, true, 2, null, nameof(CaseEnd.Failed), true)]
    [InlineData("requireAbort", true, false, 1, null, nameof(CaseEnd.Failed), true)]
    [InlineData("abort", true, false, 1, null, nameof(CaseEnd.Aborted), true)]
    [InlineData("crash", true, false, 1, "The child did not establish its assigned test identity.", nameof(CaseEnd.Crashed), true)]
    [InlineData("timeout", true, false, 1, null, nameof(CaseEnd.TimedOut), false)]
    [InlineData("cancelled", true, false, 0, null, nameof(CaseEnd.Stopped), false)]
    [InlineData("cancelled", false, false, 0, null, nameof(CaseEnd.NotBegun), false)]
    [InlineData("notStarted", false, false, 0, "Access is denied.", nameof(CaseEnd.NotBegun), false)]
    [InlineData("notStarted", false, false, 0, "fault", nameof(CaseEnd.NotBegun), false)]
    [InlineData("normal", true, false, 0, "A zero process exit without a valid completion record is not a successful test.", nameof(CaseEnd.NoResult), true)]
    [InlineData("normal", true, true, 0, "Temporary directory recovery failed: C:/t (IOException)", nameof(CaseEnd.NotRecovered), true)]
    [InlineData("normal", true, true, 1, "Temporary directory recovery failed: C:/t (IOException)", nameof(CaseEnd.Failed), true)]
    [InlineData("normal", true, true, 0, "fault", nameof(CaseEnd.NoResult), true)]
    [InlineData("runnerError", true, false, 0, "The pipe is broken.", nameof(CaseEnd.NoResult), false)]
    public void EachEndIsTold(string termination, bool started, bool completed, ulong failures, string? error, string end, bool itself)
    {
        var reader = this.Reader();
        var outcome = this.Outcome(0);
        (outcome.Termination, outcome.Started, outcome.Completed, outcome.FailureCount, outcome.NativeExitCode) = (termination, started, completed, failures, started ? 7 : null);
        if (error == "fault")
        {
            outcome.Fault = new InvalidOperationException("It is ours.");
        }
        else if (error is not null)
        {
            outcome.Errors.Add(error);
        }

        var read = reader.Read(outcome);
        Assert.Equal((end, itself, error == "fault" ? "InvalidOperationException: It is ours." : error, end == nameof(CaseEnd.TimedOut) ? "2s" : null), (read.End.ToString(), read.EndedItself, read.Runner, read.Limit));
        Assert.Same(outcome, read.Told);
    }

    // The lines are those of the state that was run, whatever the file has now; a $require is told as what ended the case.
    [Fact]
    public void APlaceHasItsLineInTheState()
    {
        var reader = this.Reader();
        this.Write("App/main.kimi", "// Another text.\n");
        var outcome = this.Outcome(0);
        (outcome.Started, outcome.Termination, outcome.FailureCount, outcome.TerminationSite, outcome.TerminationLocation) = (true, "requireAbort", 2, 0, ("main.kimi", 4, 5));
        outcome.Failures.Add(new(1, this.catalog!.Sites[1]) { Message = "one", Phase = "cleanup" });
        outcome.Failures.Add(new(2, this.catalog.Sites[0]) { Values = { (0, 2, 32, "c6"), (1, 2, 32, "b4") } });
        var read = reader.Read(outcome);
        Assert.Equal((Path.Combine(this.directory, "App", "main.kimi"), 7, 18, "func second() => $expect(true)", 17, "true", "one", "cleanup", false), (read.Failures[0].At.File, read.Failures[0].At.Line, read.Failures[0].At.Column, read.Failures[0].At.Excerpt!.Value.Text, read.Failures[0].At.Excerpt!.Value.Start, read.Failures[0].Told.Site.Expression, read.Failures[0].Told.Message, read.Failures[0].Told.Phase, read.Failures[0].EndedIt));
        Assert.Equal((4, 5, "    $require(price == 180)", 4, 1, "price == 180", true), (read.Failures[1].At.Line, read.Failures[1].At.Column, read.Failures[1].At.Excerpt!.Value.Text, read.Failures[1].At.Excerpt!.Value.Start, read.Failures[1].At.Excerpt!.Value.Length, read.Failures[1].Told.Site.Expression, read.Failures[1].EndedIt));
        Assert.Null(read.Abort);
    }

    // An Abort tells a logical name. Where the project alone has it, or a dependency alone, its line is shown, the dependency's by its path; where both do, none is, and both are named.
    [Theory]
    [InlineData("main.kimi", 1, "main.kimi", "#Test", null)]
    [InlineData("other.kimi", 2, "Lib/other.kimi", "    public func two() -> i32 => 2", null)]
    [InlineData("same.kimi", 1, "same.kimi", null, "App Lib")]
    [InlineData("nix.kimi", 1, "nix.kimi", null, null)]
    public void AnAbortIsAtTheLineOfItsOwnProject(string told, int line, string file, string? text, string? projects)
    {
        this.Write("Lib/Lib.kimiproj", Settings + " PackageId=\"lib\" PackageVersion=\"1\"");
        this.Write("Lib/other.kimi", "public group Other\n    public func two() -> i32 => 2\n");
        this.Write("Lib/same.kimi", "// Of the library.\n");
        this.Write("App/same.kimi", "// Of the project.\n");
        var reader = this.Reader(" Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}");
        var outcome = this.Outcome(0);
        (outcome.Started, outcome.Termination, outcome.TerminationLocation, outcome.TerminationPhase) = (true, "abort", (told, line, 1), "initialization");
        var read = reader.Read(outcome);
        Assert.Equal((CaseEnd.Aborted, line, 1, text), (read.End, read.Abort!.Line, read.Abort.Column, read.Abort.Excerpt?.Text));
        Assert.Equal(file.Contains('/') ? Path.GetFullPath(Path.Combine(this.directory, file)) : text is null ? file : Path.Combine(this.directory, "App", file), read.Abort.File);
        Assert.Equal(projects, read.Abort.Projects is { } all ? string.Join(' ', all) : null);
    }

    // The end of a stream, from a line's beginning where one begins there, with the bytes that it has; letters of two and three bytes are never divided.
    [Fact]
    public void TheEndOfTheOutputIsHeld()
    {
        var reader = this.Reader();
        Assert.Equal((5, 5, "a\nb\r\n"), Read("a\nb\r\n"));
        Assert.Null(reader.Read(this.Logged(string.Empty)).Stdout);
        var lines = string.Concat(Enumerable.Range(0, 2000).Select(static i => $"{i:0000}é\n")); // Six characters and seven bytes each.
        Assert.Equal((14_000, 666 * 7, lines[^(666 * 6)..]), Read(lines));
        var text = reader.Read(this.Logged(lines)).Stdout!.Last(100);
        Assert.Equal((16 * 7, lines[^(16 * 6)..]), text);
        Assert.Equal((36_000, 12_000, new string('語', 4_000)), Read(new string('語', 12_000)));
        Assert.Equal((20_000, 8_000, string.Concat(Enumerable.Repeat("😀", 2_000))), Read(string.Concat(Enumerable.Repeat("😀", 5_000))));

        (long, int, string) Read(string written)
        {
            var output = reader.Read(this.Logged(written)).Stdout!;
            var (bytes, last) = output.Last(KeptOutput.Maximum);
            return (output.Bytes, bytes, last);
        }
    }

    // A log that nobody can read fails nothing and is said; past a million bytes of a run a case that passed keeps their number alone, and one that did not has its end.
    [Fact]
    public void WhatIsHeldIsBounded()
    {
        var reader = this.Reader();
        var locked = this.Logged("x");
        using (new FileStream(locked.Stdout!, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var unread = reader.Read(locked).Stdout!;
            Assert.Equal((0, null, false), (unread.Bytes, unread.End, string.IsNullOrEmpty(unread.Unread)));
        }

        var log = this.Logged(new string('x', 12_001));
        var read = Enumerable.Range(0, 260).Select(_ => reader.Read(log).Stdout!).ToArray();
        Assert.Equal((250, 12_001), (read.Count(static x => x.End is not null), read[^1].Bytes));
        log.Termination = "timeout";
        Assert.Equal(4_000, reader.Read(log).Stdout!.End!.Length);
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine(this.directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private CaseReader Reader(string settings = "")
    {
        this.Write("App/App.kimiproj", Settings + settings);
        this.Write("App/main.kimi", Source);
        var project = Path.Combine(this.directory, "App", "App.kimiproj");
        if (settings.Length != 0)
        {
            DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion), TestContext.Current.CancellationToken);
        }

        var session = new Session(SourceIdentity.FromPath(project));
        var snapshot = session.Take();
        var check = session.CheckUnits(snapshot, TargetProfile.Windows.Target, CheckMode.Test, false, TestContext.Current.CancellationToken);
        Assert.True(check.Document.Accepted);

        // The catalog of the unit, whose sites a check does not publish.
        this.catalog = new();
        this.catalog.Cases.AddRange(session.Check(snapshot, TargetProfile.Windows.Target, CheckMode.Test, false, TestContext.Current.CancellationToken).Output.Tests!);
        this.catalog.Sites.AddRange([new(0, "main.kimi", 4, 5, "price == 180", false, default), new(1, "main.kimi", 7, 18, "true", false, default)]);
        return new(snapshot, check.Document.Units[0], new() { Timeout = "2s" });
    }

    private TestOutcome Outcome(int nth) => new(this.catalog!.Cases[nth], this.catalog);

    // One that passed and wrote a text to standard output.
    private TestOutcome Logged(string text)
    {
        var (log, outcome) = (Path.Combine(this.directory, Guid.NewGuid().ToString("N")), this.Outcome(1));
        File.WriteAllText(log, text, new UTF8Encoding(false));
        (outcome.Started, outcome.Completed, outcome.Termination, outcome.Stdout) = (true, true, "normal", log);
        return outcome;
    }
}
