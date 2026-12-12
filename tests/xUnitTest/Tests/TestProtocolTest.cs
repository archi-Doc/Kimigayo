// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Kimi.Command;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

public class TestProtocolTest
{
    private const string Durations = "Test durations require a positive integer and ms, s or m, at most 24 hours.";
    private const string Conflict = "Invalid or conflicting test selection or concurrency options.";

    [Theory]
    [InlineData("artifact")]
    [InlineData("case")]
    [InlineData("version")]
    [InlineData("size")]
    [InlineData("site")]
    [InlineData("missingLatch")]
    [InlineData("duplicateCompletion")]
    [InlineData("messageWithoutFailure")]
    [InlineData("phase")]
    public async Task RejectsMalformedAndStaleRecords(string error)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: error == "artifact" ? new string('0', 67) : outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: error == "case" ? new string('0', 67) : outcome.Test.CaseId);
        switch (error)
        {
            case "version":
                Frame(input, 6, version: 2);
                break;
            case "size":
                input.Write([1, 0, 1, 0]);
                break;
            case "site":
                Frame(input, 2, 1, 99, 1);
                break;
            case "missingLatch":
                Frame(input, 6, count: 1);
                break;
            case "duplicateCompletion":
                Frame(input, 6);
                Frame(input, 6);
                break;
            case "messageWithoutFailure":
                Frame(input, 3, 1, 0, 0, "missing");
                break;
            case "phase":
                Frame(input, 6);
                Phase(input, (int)TestRuntime.Phase.Shutdown + 1);
                break;
        }

        input.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => TestWorker.Receive(input, outcome, new(), new(TestOptions.Read([])), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task KeepsFailureStateWithZeroRetentionAndOmittedDetails()
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Frame(input, 6, count: 1000);
        input.Position = 0;
        await TestWorker.Receive(input, outcome, new() { DiagnosticCount = 0, DiagnosticBytes = 0 }, new(TestOptions.Read([])), TestContext.Current.CancellationToken);
        Assert.True(outcome.Completed);
        Assert.Equal(1000UL, outcome.FailureCount);
        Assert.Empty(outcome.Failures);
    }

    [Fact]
    public async Task CorrelatesOuterMessageAfterNestedFailure()
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Frame(input, 2, 2, 0, 2);
        Frame(input, 3, 2, 0, 2, "inner");
        Frame(input, 3, 1, 0, 2, "outer");
        Frame(input, 4, 1, 0, 2);
        input.Position = 0;
        await TestWorker.Receive(input, outcome, new(), new(TestOptions.Read([])), TestContext.Current.CancellationToken);
        Assert.False(outcome.Completed);
        Assert.Equal("requireAbort", outcome.Termination);
        Assert.Equal("outer", outcome.Failures[0].Message);
        Assert.Equal("inner", outcome.Failures[1].Message);
    }

    // The runner names the phase a frame reports by the test runtime's numbering (TestRuntime.Phase), a failure's and an Abort's alike.
    [Theory]
    [InlineData((int)TestRuntime.Phase.Body, "body")]
    [InlineData((int)TestRuntime.Phase.Cleanup, "cleanup")]
    [InlineData((int)TestRuntime.Phase.Initialization, "initialization")]
    [InlineData((int)TestRuntime.Phase.Shutdown, "shutdown")]
    public async Task NamesEachPhaseByTheRuntimesNumbering(int phase, string name)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Phase(input, phase);
        Frame(input, 5, count: 1);
        Phase(input, phase);
        input.Position = 0;
        await TestWorker.Receive(input, outcome, new(), new(TestOptions.Read([])), TestContext.Current.CancellationToken);
        Assert.Equal("abort", outcome.Termination);
        Assert.Equal(name, outcome.Failures[0].Phase);
        Assert.Equal(name, outcome.TerminationPhase);
    }

    // The test runtime starts each case in the body phase: its phase's initial value is TestRuntime.Phase.Body, and the runtime text sets no
    // other phase (code generation's windows do, TestRuntime.WritePhase; DECISIONS R5-M137).
    [Fact]
    public void TheRuntimeStartsInTheBodyPhase()
    {
        Assert.Single(Regex.Matches(TestRuntime.Text, $"(?m)^@__kimi_test_phase = internal global i32 {(int)TestRuntime.Phase.Body}$"));
        Assert.DoesNotMatch(@"store i32 [^\n]*, ptr @__kimi_test_phase", TestRuntime.Text);
    }

    [Fact]
    public async Task TruncatedFrameCannotCompleteACase()
    {
        var outcome = Create();
        using var input = new MemoryStream([32, 0, 0]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => TestWorker.Receive(input, outcome, new(), new(TestOptions.Read([])), TestContext.Current.CancellationToken));
        Assert.False(outcome.Completed);
    }

    // TestOptions' own checks of the values read (IMPL 20.6.2; the reader's rows are CommandOptionsTest's).
    [Theory]
    [InlineData("--jobs", "0")]
    [InlineData("--jobs", "1", "--no-parallel")]
    [InlineData("--case", "id", "--filter", "name")]
    [InlineData("--timeout", "0s")]
    [InlineData("--timeout", "1441m")]
    [InlineData("--case-log-bytes", "-1")]
    [InlineData("--run-diagnostic-bytes", "2147483648")]
    [InlineData("a", "b")]
    public void RejectsInvalidOptions(params string[] args)
        => Assert.Throws<CommandInputException>(() => TestOptions.Read(args).Validate());

    // SPEC 23.1.2 (PLAN G1649; the owner's O-623 (a)): each independent option failure is its own message, the reader's (IMPL 20.3) and
    // TestOptions' own (20.6.2): first the reader's in argument order, then the input count, the conflict, each number that does not
    // read in the option table's order, the deadlines and --results-dir (the last row the whole order). A repeated option's later value
    // is checked as the first is, beside its repeat (PLAN G1715: t6-t9; each check still reports once). A --results-dir holding a name
    // no file on this host can have is Solution.FullPath's naming record (PLAN G1735; fail-before the host's text for the NUL).
    [Theory]
    [InlineData(new[] { "--timeout", "x", "--case-log-bytes", "y" }, new[] { "Invalid nonnegative integer: --case-log-bytes", Durations })]
    [InlineData(new[] { "--jobs", "x", "--no-parallel" }, new[] { Conflict, "Invalid nonnegative integer: --jobs" })]
    [InlineData(new[] { "--run-log-bytes", "y", "--case-log-bytes", "x" }, new[] { "Invalid nonnegative integer: --case-log-bytes", "Invalid nonnegative integer: --run-log-bytes" })]
    [InlineData(new[] { "--bogus", "--Format", "xml" }, new[] { "Unknown option: --bogus", "Invalid value: --Format xml" })]
    [InlineData(new[] { "--bogus", "--timeout", "x" }, new[] { "Unknown option: --bogus", Durations })]
    [InlineData(new[] { "--jobs", "2", "--jobs", "x" }, new[] { "Repeated option: --jobs", "Invalid nonnegative integer: --jobs" })]
    [InlineData(new[] { "--jobs", "2", "--jobs", "0" }, new[] { "Repeated option: --jobs", Conflict })]
    [InlineData(new[] { "--timeout", "1s", "--timeout", "0s" }, new[] { "Repeated option: --timeout", Durations })]
    [InlineData(new[] { "--recovery-grace", "1s", "--recovery-grace", "x" }, new[] { "Repeated option: --recovery-grace", Durations })]
    [InlineData(new[] { "--bogus", "--results-dir", "R\0x" }, new[] { "Unknown option: --bogus", "Invalid path: 'R\0x' holds a name no file on this host can have." })]
    [InlineData(
        new[] { "--Format", "xml", "a", "b", "--bogus", "--case", "id", "--filter", "f", "--run-log-bytes", "y", "--case-log-bytes", "x", "--timeout", "0s" },
        new[] { "Invalid value: --Format xml", "Unknown option: --bogus", "Test accepts one project, source, solution or directory input.", Conflict, "Invalid nonnegative integer: --case-log-bytes", "Invalid nonnegative integer: --run-log-bytes", Durations })]
    public void EachIndependentOptionFailureIsItsOwnMessage(string[] args, string[] messages)
        => Assert.Equal(messages, Assert.Throws<CommandInputException>(() => TestOptions.Read(args).Validate()).Messages);

    // A repeated --results-dir's later value is made full as the first is (PLAN G1715): its failure is the one path record, beside the
    // repeat, Solution.FullPath's naming the word with the host's text (IMPL 20.6.4: 2; PLAN G1760), which keeps the row out of the
    // Theory.
    [Fact]
    public void EachResultsDirectoryValueIsMadeFull()
    {
        var host = Assert.ThrowsAny<ArgumentException>(() => Path.GetFullPath(string.Empty)).Message;
        var options = TestOptions.Read(["--results-dir", "R", "--results-dir", string.Empty]);
        var messages = Assert.Throws<CommandInputException>(() => options.Validate()).Messages;
        Assert.Equal(new[] { "Repeated option: --results-dir", "Invalid path: '': " + host }, messages);
    }

    [Fact]
    public void ValidOptionsAreRead()
    {
        var options = TestOptions.Read(["--timeout", "1s", "--case-log-bytes", "0", "--jobs", "2"]);
        options.Validate();
        var settings = options.Settings(new());
        Assert.Equal(("1s", 0, 2), (settings.Timeout, settings.LogBytes, options.Jobs));
    }

    [Theory]
    [InlineData("Test = { Unknown = 1 }")]
    [InlineData("Test = { Timeout = \"1s\", Timeout = \"2s\" }")]
    [InlineData("Test = {}, Test = {}")]
    [InlineData("Test = { Environment = { A = \"1\", A = \"2\" } }")]
    public void RejectsAmbiguousProjectSettings(string text)
        => Assert.Throws<Kimi.ProjectConfigurationException>(() => Kimi.ProjectFile.Load(Encoding.UTF8.GetBytes(text)));

    private static TestOutcome Create()
    {
        var compilation = TestExecutionAnalysisTest.Analyze("#Test\nfunc sample() => $expect(false, message: \"message\")");
        Assert.True(compilation.Analysis.IsVerified);
        compilation.Tests.Discover(compilation);
        return new(compilation.Tests.Cases[0], compilation.Tests);
    }

    private static void Frame(Stream stream, ushort kind, ulong issue = 0, int site = -1, ulong count = 0, string payload = "", ushort version = 1)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        Span<byte> header = stackalloc byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(header, 32 + bytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], version);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], kind);
        BinaryPrimitives.WriteUInt64LittleEndian(header[8..], issue);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], site);
        BinaryPrimitives.WriteInt32LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], count);
        stream.Write(header);
        stream.Write(bytes);
    }

    // The phase of the frame without payload just written: its header's field at offset 20.
    private static void Phase(MemoryStream stream, int phase)
        => BinaryPrimitives.WriteInt32LittleEndian(stream.GetBuffer().AsSpan((int)stream.Position - 12), phase);
}
