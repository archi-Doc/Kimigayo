// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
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
                Phase(input, (int)TestRuntime.Phase.Initialization + 1);
                break;
        }

        input.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken));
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
        await TestWorker.Receive(input, outcome, new() { DiagnosticCount = 0, DiagnosticBytes = 0 }, new(new TestLimits()), TestContext.Current.CancellationToken);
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
        await TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken);
        Assert.False(outcome.Completed);
        Assert.Equal("requireAbort", outcome.Termination);
        Assert.Equal("outer", outcome.Failures[0].Message);
        Assert.Equal("inner", outcome.Failures[1].Message);
    }

    // IMPL 20.6.3, 21.4.2: an Abort's record has its location's text, or nothing where the place is not told; the result says file, line and column as it
    // says them of a failure, and null for none.
    [Theory]
    [InlineData("Shop.kimi:6:16", "Shop.kimi")]
    [InlineData("C:/Shop/\\u{30C6}\\u{30B9}\\u{30C8}.kimi:6:16", "C:/Shop/テスト.kimi")]
    [InlineData("", null)]
    public async Task AnAbortTellsItsPlace(string payload, string? file)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 5, payload: payload);
        input.Position = 0;
        await TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken);
        Assert.Equal("abort", outcome.Termination);
        Assert.Equal(file is null ? null : (file, 6, 16), outcome.TerminationLocation);
        Assert.Equal(file is null ? null : (file, 6, 16), WrittenLocation(outcome));
    }

    // A failed $require's place is its site's, also where no failure is kept; its record has none of its own.
    [Fact]
    public async Task AFailedRequiresPlaceIsItsSites()
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Frame(input, 4, 1, 0, 1);
        input.Position = 0;
        await TestWorker.Receive(input, outcome, new() { DiagnosticCount = 0 }, new(new TestLimits()), TestContext.Current.CancellationToken);
        Assert.Equal("requireAbort", outcome.Termination);
        Assert.Empty(outcome.Failures);
        Assert.Equal(("Tests.kimi", 2, 18), outcome.TerminationLocation);
        Assert.Equal(("Tests.kimi", 2, 18), WrittenLocation(outcome));
    }

    [Theory]
    [InlineData(5, "Shop.kimi")]
    [InlineData(5, "Shop.kimi:6")]
    [InlineData(5, "Shop.kimi:6:x")]
    [InlineData(5, "\\u{30C6.kimi:6:16")]
    [InlineData(5, "テスト.kimi:6:16")]
    [InlineData(4, "Shop.kimi:6:16")]
    public async Task RejectsAnAbortWithAnotherPayload(int kind, string payload)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Frame(input, (ushort)kind, kind == 4 ? 1UL : 0, kind == 4 ? 0 : -1, 1, payload);
        input.Position = 0;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken));
        Assert.Equal("Invalid Abort record.", error.Message);
        Assert.Equal(("notStarted", null), (outcome.Termination, outcome.TerminationLocation));
    }

    // The time limit while a case Aborts: its word stays. A whole record tells the place beside it; of one that is cut off nothing counts, and its end
    // inside a frame is the case's runner failure (TestWorker.Run).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTimeLimitKeepsItsWordBesideAnAbort(bool cut)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 5, payload: "Shop.kimi:6:16");
        input.SetLength(input.Length - (cut ? 3 : 0));
        input.Position = 0;
        outcome.Termination = "timeout";
        var received = TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken);
        if (cut)
        {
            await Assert.ThrowsAsync<EndOfStreamException>(() => received);
        }
        else
        {
            await received;
        }

        Assert.Equal("timeout", outcome.Termination);
        Assert.Equal(cut ? null : "body", outcome.TerminationPhase);
        Assert.Equal(cut ? null : ("Shop.kimi", 6, 16), outcome.TerminationLocation);
    }

    // SPEC 17.6.3: a compared value's record names its Type's kind, by the test runtime's numbering (TestRuntime.ValueKind), and a width that the kind has:
    // a char of 32 bits alone. The result says the kind in words.
    [Theory]
    [InlineData(1, 1, "bool")]
    [InlineData(2, 64, "signed")]
    [InlineData(3, 32, "unsigned")]
    [InlineData(4, 32, "float")]
    [InlineData(5, 32, "char")]
    [InlineData(0, 32, null)]
    [InlineData(1, 32, null)]
    [InlineData(3, 1, null)]
    [InlineData(4, 16, null)]
    [InlineData(5, 16, null)]
    [InlineData(5, 64, null)]
    [InlineData(6, 32, null)]
    public async Task AComparedValueHasItsTypesKind(int kind, int width, string? type)
    {
        var outcome = Create();
        using var input = new MemoryStream();
        Frame(input, 0, payload: outcome.Catalog.ArtifactId);
        Frame(input, 1, payload: outcome.Test.CaseId);
        Frame(input, 2, 1, 0, 1);
        Frame(input, 7, 1, -1, 1, $"\0\0\0\0{(char)kind}\0{(char)width}\0\u0001" + new string('\0', 15)); // The left side's value, whose bits are 1.
        input.Position = 0;
        var received = TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken);
        if (type is null)
        {
            Assert.Equal("Invalid scalar snapshot type.", (await Assert.ThrowsAsync<InvalidDataException>(() => received)).Message);
            return;
        }

        await received;
        using var document = Written(outcome);
        var value = document.RootElement.GetProperty("failures")[0].GetProperty("values")[0];
        Assert.Equal(("left", type, width, "1".PadLeft(32, '0')), (value.GetProperty("role").GetString(), value.GetProperty("type").GetString(), value.GetProperty("width").GetInt32(), value.GetProperty("bits").GetString()));
    }

    // The runner names the phase a frame reports by the test runtime's numbering (TestRuntime.Phase), a failure's and an Abort's alike.
    [Theory]
    [InlineData((int)TestRuntime.Phase.Body, "body")]
    [InlineData((int)TestRuntime.Phase.Cleanup, "cleanup")]
    [InlineData((int)TestRuntime.Phase.Initialization, "initialization")]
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
        await TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken);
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
        await Assert.ThrowsAsync<EndOfStreamException>(() => TestWorker.Receive(input, outcome, new(), new(new TestLimits()), TestContext.Current.CancellationToken));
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
        Assert.Equal(("1s", 0, 2), (settings.Timeout, settings.LogBytes, options.Limits.Jobs));
    }

    [Theory]
    [InlineData("Test = { Unknown = 1 }")]
    [InlineData("Test = { Timeout = \"1s\", Timeout = \"2s\" }")]
    [InlineData("Test = {}, Test = {}")]
    [InlineData("Test = { Environment = { A = \"1\", A = \"2\" } }")]
    public void RejectsAmbiguousProjectSettings(string text)
        => Assert.Throws<Kimi.ProjectConfigurationException>(() => Kimi.ProjectFile.Load(Encoding.UTF8.GetBytes(text)));

    // A case with one failure's site.
    internal static TestOutcome Create()
    {
        var compilation = TestExecutionAnalysisTest.Analyze("#Test\nfunc sample() => $expect(false, message: \"message\")");
        Assert.True(compilation.Analysis.IsVerified);
        compilation.Tests.Discover(compilation);
        return new(compilation.Tests.Cases[0], compilation.Tests);
    }

    // A record of the result channel (TestWorker.Receive).
    internal static void Frame(Stream stream, ushort kind, ulong issue = 0, int site = -1, ulong count = 0, string payload = "", ushort version = 1)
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

    // A case's part of the result document.
    private static JsonDocument Written(TestOutcome outcome)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            outcome.Write(writer);
        }

        return JsonDocument.Parse(output.ToArray());
    }

    // The place in it.
    private static (string? File, int Line, int Column)? WrittenLocation(TestOutcome outcome)
    {
        using var document = Written(outcome);
        var location = document.RootElement.GetProperty("terminationLocation");
        return location.ValueKind == JsonValueKind.Null ? null : (location.GetProperty("file").GetString(), location.GetProperty("line").GetInt32(), location.GetProperty("column").GetInt32());
    }

    // The phase of the frame without payload just written: its header's field at offset 20.
    private static void Phase(MemoryStream stream, int phase)
        => BinaryPrimitives.WriteInt32LittleEndian(stream.GetBuffer().AsSpan((int)stream.Position - 12), phase);
}
