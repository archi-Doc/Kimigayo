// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Execution;
using Kimi.Mcp;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

// What `run` says of a program and of a build (RunAnswer, AnswerText, OutputPart): each end, what it wrote and how that is read on, and when the same question runs it anew. The host runs
// nothing: a test writes what the program would.
public sealed partial class McpRunTest
{
    private const string Started = "the program of the files as they were at hh:mm:ss";

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Every end of a program, as its first line tells it: with its code, what it wrote, and never that this is right.
    [Theory]
    [InlineData("ends", "Ended", "ENDED with exit code 0: {0} ran 0.1 s and wrote 4 bytes to stdout, none to stderr.")]
    [InlineData("abort", "Ended", "ENDED with exit code 1, as an Abort ends: {0} ran 0.1 s and wrote 4 bytes to stdout, 9 to stderr.")]
    [InlineData("one", "Ended", "ENDED with exit code 1: {0} ran 0.1 s and wrote nothing.")]
    [InlineData("largest", "Ended", "ENDED with exit code 2147483647: {0} ran 0.1 s and wrote nothing to stdout, 1 byte to stderr.")]
    [InlineData("breakpoint", "Ended", "ENDED with exit code 0x80000003: {0} ran 0.1 s and wrote nothing.")]
    [InlineData("minus one", "Ended", "ENDED with exit code 0xFFFFFFFF: {0} ran 0.1 s and wrote nothing.")]
    [InlineData("descendants", "Ended", "ENDED with exit code 0: {0} ran 0.1 s and wrote nothing, and its processes had not all ended 5s later.")]
    [InlineData("crash", "Crashed", "CRASHED with exit code 0xC00000FD: {0} had run 0.1 s and written 4 bytes to stdout, none to stderr.")]
    [InlineData("missing", "Crashed", "CRASHED with exit code 0xC0000135: Windows did not find a DLL that {0} needs, so nothing of it ran. It was started as {1} in {2}: Windows looks beside that file, in the project's folder and in PATH, not in bin/x86_64-pc-windows-msvc.")]
    [InlineData("the code of its tool", "Crashed", "CRASHED with exit code 0xC0000135: {0} had run 0.1 s and written 4 bytes to stdout, none to stderr.")]
    [InlineData("limit", "TimedOut", "TIMED OUT: {0} was ended after 30s, its limit, and had written 4 bytes to stdout, none to stderr. Where it stood is not known. If it should have ended by then, print where it is; if it needs longer, send \"limit\":\"5m\".")]
    [InlineData("limit of 24h", "TimedOut", "TIMED OUT: {0} was ended after 1440m, its limit, and had written nothing. Where it stood is not known. If it should have ended by then, print where it is.")]
    [InlineData("full disk", "EndedByServer", "ENDED BY THIS SERVER after 0.1 s, since what it wrote could not be kept: {0} had written 4 bytes to stdout, none to stderr. How it would have ended is not known. The system says:\n| IOException: The disk is full.")]
    public async Task AProgramReadsAsItEnded(string end, string outcome, string expected)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        var ran = default(RanProgram);
        site.Host.Stands = static _ => false;
        site.Host.Exits = x =>
        {
            ran = x;
            StepHost.Write(x.Stdout, end is "ends" or "abort" or "crash" or "the code of its tool" or "limit" or "full disk" ? "one\n"u8 : []);
            StepHost.Write(x.Stderr, end switch { "abort" => "a.kimi:1\n"u8, "largest" => "!"u8, _ => [] });
            return end switch
            {
                "abort" or "one" => StepHost.Exit(1),
                "largest" => StepHost.Exit(int.MaxValue),
                "breakpoint" => StepHost.Exit(0x80000003),
                "minus one" => StepHost.Exit(uint.MaxValue),
                "descendants" => StepHost.Exit(0) with { Recovered = false },
                "crash" => StepHost.Exit(0xC00000FD),
                "missing" or "the code of its tool" => StepHost.Exit(JobProcess.DllNotFound),
                "limit" or "limit of 24h" => StepHost.Exit(0) with { End = ChildEnd.Limit, ExitCode = null },
                "full disk" => StepHost.Exit(0) with { End = ChildEnd.ReadFailed, ExitCode = null, Failure = new IOException("The disk is full.") },
                _ => StepHost.Exit(0),
            };
        };
        object request = end == "limit of 24h" ? new { kind = "program", limit = "1440m" } : new { kind = "program" };
        var (json, text) = await site.Ask(request);
        expected = string.Format(null, expected, Started, ran!.Executable.Replace('\\', '/'), site.Folder.Replace('\\', '/'));
        Assert.StartsWith(expected + $"\nRun {site.Number(1)} took ", Timeless(text), StringComparison.Ordinal);
        Assert.Equal((outcome, ran.End!.ExitCode), (json.GetProperty("outcome").GetString(), json.TryGetProperty("exitCode", out var code) ? code.GetUInt32() : default(uint?)));
        Assert.Equal(end == "limit of 24h", text.Contains("\nStarted with limit 1440m.\n", StringComparison.Ordinal));
        Assert.Equal(end switch { "limit" => "30s", "limit of 24h" => "1440m", _ => null }, json.TryGetProperty("limit", out var limit) ? limit.GetString() : null);
        Assert.Equal(end == "abort", text.EndsWith("\nstdout, all 4 bytes:\n| one\nstderr, all 9 bytes, where an Abort says its place and reason:\n| a.kimi:1\nWhich of the two streams was written first is not told.\n" + Foot(text), StringComparison.Ordinal));
        Assert.DoesNotContain("TEST", text, StringComparison.Ordinal);
        Assert.Contains("\n- Test: only the Product unit was checked.\n- Files outside the state, such as data files: the program could read and change them, and nothing tells which.\n", text, StringComparison.Ordinal);
        Assert.EndsWith(" processors.\n", (await site.Ask(new { execution = site.Number(1), detail = "full" })).Text, StringComparison.Ordinal); // No word on tests at a time.

        // Each is a result: the same request starts nothing, and by its number it reads the same.
        site.Host.Stands = static _ => throw new InvalidOperationException("Nothing is run.");
        (json, text) = await site.Ask(request);
        Assert.StartsWith("EARLIER RESULT of hh:mm:ss, nothing was run now: " + expected.Replace(Started, "the program of the files", StringComparison.Ordinal), Timeless(text), StringComparison.Ordinal);
        Assert.Contains($"\"kind\":\"program\",\"target\":\"x86_64-pc-windows-msvc\",{(end == "limit of 24h" ? "\"limit\":\"1440m\"," : string.Empty)}\"again\":\"{site.Number(1)}\"}}\n", text, StringComparison.Ordinal);
        Assert.StartsWith(expected, Timeless((await site.Ask(new { execution = site.Number(1) })).Text), StringComparison.Ordinal);
    }

    // The answers that an AI meets most, whole, as the built server formed them with the real toolchain (artifacts/units/k-owner/csp/stage5/answers-7.txt, answers-7b.txt): it ends; a candidate aborts; it goes on and is
    // stopped; its limit ends it behind more than is kept; it is built alone, and asked for again; it has arguments and an input and ends with a code of its own; it is not built.
    [Fact]
    public async Task TheAnswersOfAProgramReadSo()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        const string Unit = """
            NOT CHECKED (3):
            - Target x86_64-unknown-linux-musl.
            - Files outside the state, such as data files: the program could read and change them, and nothing tells which.
            - The clock, the network, other programs, and the environment, which is that of this server.
            """;
        const string Project = "Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.";
        await using var site = this.Program("\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"");
        File.Delete(Path.Combine(site.Folder, "works.kimi"));
        File.WriteAllText(Path.Combine(site.Folder, "Cart.kimi"), Cart);
        var written = "1 りんご 120\n2 りんご 240\n3 りんご 360\n";
        site.Host.Stands = static _ => false;
        site.Host.Exits = x =>
        {
            StepHost.Write(x.Stdout, Encoding.UTF8.GetBytes(written));
            return StepHost.Exit(0);
        };
        var (json, text) = await site.Ask(new { kind = "program" });
        var known = new List<string> { json.GetProperty("state").GetProperty("number").GetString()! };
        Reads(
            $$"""
            ENDED with exit code 0: the program of the files as they were at hh:mm:ss ran 0.1 s and wrote 48 bytes to stdout, none to stderr.
            Run 7c1e-1 took n s with its check and build. State #1: the files. No editor was found.
            {{Project}}

            CHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.

            stdout, all 48 bytes:
            | 1 りんご 120
            | 2 りんご 240
            | 3 りんご 360

            {{Unit}}

            EVIDENCE: snapshot #, built at hh:mm:ss with O0, executable #. For all of it call run with {"execution":"7c1e-1","detail":"full"}

            """);

        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = known[0], edits = new[] { new[] { new { document = "main.kimi", content = "Console.writeLine(\"\\(Cart.average(0, 0))\")\n" } } } });
        known.Add(candidate.GetProperty("state").GetProperty("number").GetString()!);
        site.Host.Exits = static x =>
        {
            StepHost.Write(x.Stdout, "averaging 0 prices\n"u8);
            StepHost.Write(x.Stderr, "Cart.kimi:2:57: abort KIMI_E_INT_DIV_ZERO: Integer division or remainder by zero\n"u8);
            return StepHost.Exit(1);
        };
        (json, text) = await site.Ask(candidate.GetProperty("run"));
        Reads(
            $$"""
            ENDED with exit code 1, as an Abort ends: the program of candidate #2 ran 0.1 s and wrote 19 bytes to stdout, 81 to stderr.
            Run 7c1e-2 took n s with its check and build. State #2: a candidate; what was changed in the files since its edits began is not in it.
            {{Project}}

            stdout, all 19 bytes:
            | averaging 0 prices
            stderr, all 81 bytes, where an Abort says its place and reason:
            | Cart.kimi:2:57: abort KIMI_E_INT_DIV_ZERO: Integer division or remainder by zero
            Which of the two streams was written first is not told.

            {{Unit}}

            EVIDENCE: snapshot #, built at hh:mm:ss with O0, executable #. For all of it call run with {"execution":"7c1e-2","detail":"full"}

            """);

        // By the state of the files that is there, so nothing on the disk is told.
        site.Host.Stands = static x => x == "running";
        var clock = await site.Call(new { kind = "program", at = known[0], project = site.Project, limit = "10m" });
        var running = await site.Host.At("running");
        StepHost.Write(running.Ran!.Stdout, Lines(400));
        site.Clock(clock).SetResult();
        (json, text) = McpTestClient.Read(await site.Client.ReceiveAsync(), "run");
        Reads(
            $$"""
            RUNNING, no result yet: the program of state #1 has run n s of its limit of 10m and has written 15,892 bytes to stdout, none to stderr.
            Run 7c1e-3. State #1: as you saw it before; what was changed in the files since is not in it.
            {{Project}}
            Started with limit 10m.

            stdout so far, the last 1,000 of 15,892 bytes; "detail":"full" shows all that is held:
            | line 376 of a program that does not end
            | ..
            | line 400 of a program that does not end

            Run 7c1e-3 goes on, whatever you do meanwhile. For its result call run with {"execution":"7c1e-3"}, which waits up to 30 seconds; with "stop":true beside it the run ends.

            """);
        await site.Call(new { execution = json.GetProperty("execution").GetString(), stop = true });
        (json, text) = McpTestClient.Read(await site.Client.ReceiveAsync(), "run");
        Reads(
            $$"""
            STOPPED at your request: the program of state #1 had run 0.1 s and written 15,892 bytes to stdout, none to stderr. Where it stood is not known.
            Run 7c1e-3 took n s. State #1: as you saw it before; what was changed in the files since is not in it.
            {{Project}}
            Started with limit 10m.

            stdout, the last 10,000 of 15,892 bytes; run with {"execution":"7c1e-3","start":"stdout:1"} reads it from its beginning:
            | line 151 of a program that does not end
            | ..
            | line 400 of a program that does not end
            All of it lies in C:/work/App.runs/r5/stdout as long as the run is kept.

            {{Unit}}

            EVIDENCE: snapshot #, built at hh:mm:ss for run 7c1e-1 with O0, executable #. For all of it call run with {"execution":"7c1e-3","detail":"full"}

            """);

        site.Host.Stands = static _ => false;
        site.Host.Exits = static x =>
        {
            StepHost.Write(x.Stdout, Lines(110_000));
            return StepHost.Exit(0, 30_000) with { End = ChildEnd.Limit, ExitCode = null };
        };
        (json, text) = await site.Ask(new { kind = "program", at = known[0], project = site.Project, again = site.Number(1) });
        Reads(
            $$"""
            TIMED OUT: the program of state #1 was ended after 30s, its limit, and had written 4,618,895 bytes to stdout, none to stderr. Where it stood is not known. If it should have ended by then, print where it is; if it needs longer, send "limit":"5m".
            Run 7c1e-4 took n s. State #1: as you saw it before; what was changed in the files since is not in it.
            {{Project}}

            stdout, the last 9,976 of 4,618,895 bytes; of those before, run with {"execution":"7c1e-4","start":"stdout:1"} reads the first 4,194,304:
            | line 109769 of a program that does not end
            | ..
            | line 110000 of a program that does not end
            These first 4,194,304 bytes lie in C:/work/App.runs/r6/stdout as long as the run is kept.

            {{Unit}}

            EVIDENCE: snapshot #, built at hh:mm:ss for run 7c1e-1 with O0, executable #. For all of it call run with {"execution":"7c1e-4","detail":"full"}

            """);

        foreach (var (run, begins, took, built) in new[] { (5, string.Empty, " with its check and build", string.Empty), (6, ", by run 7c1e-5 at hh:mm:ss", string.Empty, " for run 7c1e-5") })
        {
            (json, text) = await site.Ask(new { kind = "build", at = known[0], project = site.Project, target = "x86_64-unknown-linux-musl" });
            Reads(
                $$"""
                BUILT, not started{{begins}}: the program of state #1 for x86_64-unknown-linux-musl, which this machine does not run.
                Run 7c1e-{{run}} took n s{{took}}. State #1: as you saw it before; what was changed in the files since is not in it.
                {{Project.Replace("pc-windows-msvc", "unknown-linux-musl", StringComparison.Ordinal)}}

                Executable: C:/work/App.runs/p7/#, 14,336 bytes. It lies there until this server ends or 16 newer runs of the project have ended, or sooner where these fill 1 GiB: copy it to keep it. Nothing was written into the project's folder.

                NOT CHECKED (1):
                - Target x86_64-pc-windows-msvc.

                EVIDENCE: snapshot #, built at hh:mm:ss{{built}} with O0, executable #. For all of it call run with {"execution":"7c1e-{{run}}","detail":"full"}

                """);
        }

        site.Host.Exits = static x =>
        {
            StepHost.Write(x.Stdout, "the rows:\n1 りんご 120\n2 みかん 80\n"u8);
            return StepHost.Exit(3);
        };
        (json, text) = await site.Ask(new { kind = "program", at = known[1], project = site.Project, documents = new[] { "main.kimi" }, arguments = new[] { "--rows", "りんご" }, input = "1 りんご 120\n2 みかん 80\n", limit = "10m" });
        Reads(
            $$"""
            ENDED with exit code 3: the program of candidate #2 ran 0.1 s and wrote 41 bytes to stdout, none to stderr.
            Run 7c1e-7 took n s. State #2: a candidate; what was changed in the files since its edits began is not in it.
            {{Project}}
            Started with ["--rows","りんご"], 31 bytes of input, limit 10m.

            stdout, all 41 bytes:
            | the rows:
            | 1 りんご 120
            | 2 みかん 80

            {{Unit}}

            EVIDENCE: snapshot #, built at hh:mm:ss for run 7c1e-2 with O0, executable #. For all of it call run with {"execution":"7c1e-7","detail":"full"}

            """);

        site.Host.Gives = static (_, _) => new(RunEnd.NotBuilt, [], default, default) { Text = "Could not find a part of the path 'C:\\work\\Lib\\native\\observer.lib'.\n" };
        foreach (var (run, kind, begins, took) in new[] { (8, "program", "no program of state #1 ran", "check and build"), (9, "build", "there is no program of state #1", "build") })
        {
            (json, text) = await site.Ask(new { kind, at = known[0], project = site.Project, debug = true });
            Reads(
                $$"""
                NOT BUILT, so {{begins}}. The Product unit was accepted, but no program could be made of it. The compiler wrote:
                | Could not find a part of the path 'C:\work\Lib\native\observer.lib'.
                Run 7c1e-{{run}} took n s with its {{took}}. State #1: as you saw it before; what was changed in the files since is not in it.
                {{Project.Replace("Debug false", "Debug true", StringComparison.Ordinal)}}

                After a change of the sources send your request as before: that is another state. Where you mend it outside them, such as a library, call run with {"project":"C:/work/App/App.kimiproj","kind":"{{kind}}","target":"x86_64-pc-windows-msvc","debug":true,"at":"#1","again":"7c1e-{{run}}"}

                """);
        }

        static byte[] Lines(int count) => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, count).Select(static i => $"line {i} of a program that does not end\n")));

        // The lines between the first and the last one of a long output are counted nowhere.
        void Reads(string expected)
            => Assert.Equal(expected.ReplaceLineEndings("\n"), Regex.Replace(Regex.Replace(Neutral(site, known, text), "(\n\\| line [^\n]*)(?:\n\\| line [^\n]*)+(?=\n\\| line )", "$1\n| .."), " has run (?:less than )?[0-9.]+ s", " has run n s"));
    }

    // A request stands for what was asked: a limit in another unit is the same, another one or another kind is not, and all of them have one program. A build is no earlier result.
    [Fact]
    public async Task AProgramIsBuiltOnceAndRunAsItIsAsked()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        site.Host.Stands = static _ => false;
        var (json, text) = await site.Ask(new { kind = "build" });
        Assert.StartsWith($"BUILT, not started: {Started}.\nRun {site.Number(1)} took n s with its check and build.", Timeless(text), StringComparison.Ordinal);
        var file = json.GetProperty("executable").GetProperty("path").GetString()!;
        Assert.Equal((File.ReadAllBytes(file).Length, false), (json.GetProperty("executable").GetProperty("bytes").GetInt32(), json.TryGetProperty("ran", out _)));
        Assert.Contains($"\n\nExecutable: {file}, 14,336 bytes. It lies there until this server ends or 16 newer runs of the project have ended, or sooner where these fill 1 GiB: copy it to keep it. Nothing was written into the project's folder.\n\nNOT CHECKED (1):\n- Test: only the Product unit was checked.\n\nEVIDENCE: ", text, StringComparison.Ordinal);

        site.Host.Stands = static x => x == "checking" ? throw new InvalidOperationException("It is there.") : false;
        foreach (var (request, run, begins) in new (object Request, int Run, string Begins)[]
        {
            (new { kind = "build" }, 2, $"BUILT, not started, by run {site.Number(1)} at hh:mm:ss: {Started}.\n"),
            (new { kind = "program" }, 3, $"ENDED with exit code 0: {Started} ran "),
            (new { kind = "program", limit = "30000ms" }, 3, "EARLIER RESULT of hh:mm:ss, nothing was run now: ENDED "),
            (new { kind = "program", limit = "60s" }, 5, $"ENDED with exit code 0: {Started} ran "),
            (new { kind = "program", limit = "1m" }, 5, "EARLIER RESULT of hh:mm:ss, nothing was run now: ENDED "),
            (new { kind = "program", again = site.Number(3) }, 7, $"ENDED with exit code 0: {Started} ran "),
        })
        {
            (json, text) = await site.Ask(request);
            Assert.StartsWith(begins, Timeless(text), StringComparison.Ordinal);
            Assert.Equal((site.Number(run), run == 5), (json.GetProperty("execution").GetString(), text.Contains("\nStarted with limit 1m.\n", StringComparison.Ordinal)));
            Assert.Contains($" for run {site.Number(1)} with O0, ", text, StringComparison.Ordinal);
        }

        // The tests are another program.
        site.Host.Stands = static _ => false;
        Assert.Contains(" with its check and build. ", (await site.Ask(new { kind = "test" })).Text, StringComparison.Ordinal);
    }

    // What a program is started with goes to it as it stands, is told, and is part of the question: who asks with the same content starts nothing. What is long is told in part.
    [Fact]
    public async Task AProgramIsGivenWhatIsSent()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        site.Host.Stands = static _ => false;
        string[] arguments = ["--rows", "りんご😀", "a \"b\" \\", string.Empty];
        const string input = "1\r\nりんご";
        foreach (var run in new[] { 1, 1 })
        {
            var (json, text) = await site.Ask(new { kind = "program", arguments, input, limit = "10m" });
            Assert.Equal((site.Number(run), arguments.Length, 12), (json.GetProperty("execution").GetString(), json.GetProperty("arguments").GetProperty("count").GetInt32(), json.GetProperty("inputBytes").GetInt32()));
            Assert.Contains($"\nStarted with {JsonSerializer.Serialize(arguments, Plain)}, 12 bytes of input, limit 10m.\n", text, StringComparison.Ordinal); // As a request has them.
            var asked = Assert.IsType<ProgramCall>(site.Host.Asked);
            Assert.Equal(arguments, asked.Arguments);
            Assert.Equal(input, asked.Input);
        }

        var (_, whole) = await site.Ask(new { kind = "program", arguments, input, limit = "10m", detail = "full" });
        Assert.Contains($",\"arguments\":{JsonSerializer.Serialize(arguments, Plain)},\"input\":\"1\\r\\nりんご\",\"limit\":\"10m\",\"again\":\"{site.Number(1)}\"}}\n", whole, StringComparison.Ordinal);
        Assert.Contains($", input {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(input)))}.\n", whole, StringComparison.Ordinal);
        foreach (var (run, request) in new (int, object)[]
        {
            (4, new { kind = "program", arguments = arguments[..3], input, limit = "10m" }), // An empty one is one, too.
            (5, new { kind = "program", arguments = new[] { "--rowsりんご😀" }, input, limit = "10m" }),
            (6, new { kind = "program", arguments, input = input + "\n", limit = "10m" }),
            (7, new { kind = "program", arguments = Array.Empty<string>(), input = string.Empty }),
            (7, new { kind = "program" }),
        })
        {
            var (json, text) = await site.Ask(request);
            Assert.Equal((site.Number(run), run != 7), (json.GetProperty("execution").GetString(), text.Contains("\nStarted with ", StringComparison.Ordinal)));
        }

        // As much as can be sent, which no answer shows whole and no request hands out.
        var (_, longest) = await site.Ask(new { kind = "program", arguments = Enumerable.Repeat(new string('a', 100), 300), input = new string('b', 1_000_000) });
        Assert.Matches("\nStarted with \\[\"a{100}\",\"a{100}\"\\] and 298 more arguments, 1,000,000 bytes of input\\.\n", longest);
        (_, longest) = await site.Ask(new { kind = "program", arguments = Enumerable.Repeat(new string('a', 100), 300), input = new string('b', 1_000_000) });
        Assert.Contains($" To run anew send your request once more with \"again\":\"{site.Number(9)}\" beside it.\n", longest, StringComparison.Ordinal);
        foreach (var (name, refused) in new (string, object)[] { ("arguments", new { kind = "program", arguments = new[] { new string('a', 30_000), "b" } }), ("input", new { kind = "program", input = new string('b', 1_000_001) }) })
        {
            Assert.StartsWith($"NOT RUN, invalid request (BadArgument, argument \"{name}\"): ", (await site.Ask(refused)).Text, StringComparison.Ordinal);
        }
    }

    // Who asks the same while it goes on gets that run and is told when it began: what lies outside the state, such as a data file, may have changed between. Once it has ended that is told with
    // the request that runs anew. Who began it reads nothing of it.
    [Theory]
    [InlineData("test", "running", "of the tests of the files as they were at hh:mm:ss, ", "TESTS PASSED of the files: ")]
    [InlineData("program", "running", "the program of the files as they were at hh:mm:ss has run 0.1 s of its limit of 30s ", "ENDED with exit code 0: the program of the files ran ")]
    [InlineData("build", "building", "the program of the files as they were at hh:mm:ss is being built.", "BUILT, not started: the program of the files.")]
    public async Task ARequestThatMeetsARunSaysWhenThatBegan(string kind, string step, string goes, string ended)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        site.Host.Stands = x => x == step;
        var clock = await site.Call(new { kind });
        var running = await site.Host.At(step);
        var run = site.Executions.Find(site.Number(1))!;
        run.Subject = run.Subject! with { At = run.Subject!.At.AddMinutes(-1) }; // Given, so that it is not the second of a later request.
        running.Ran?.End = StepHost.Exit(3); // The program has ended, and its run clears up: no exit code stands beside RUNNING.
        var before = $"ASKED FOR AT {AnswerText.Time(run.Subject.At)}, before your request: ";
        Assert.StartsWith("RUNNING, no result yet: " + goes, Timeless((await By(clock)).Text), StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(site.Folder, "settings.txt"), "rate=99\n");
        clock = await site.Call(new { kind });
        await site.Client.AskAsync("tools/list"); // So its turn is over.
        var (json, text) = await By(clock);
        Assert.StartsWith(before + "RUNNING, no result yet: ", text, StringComparison.Ordinal);
        Assert.Contains(": " + goes, Timeless(text), StringComparison.Ordinal);
        Assert.Equal((site.Number(1), false, false), (json.GetProperty("execution").GetString(), json.TryGetProperty("earlierOf", out _), json.TryGetProperty("exitCode", out _)));

        await site.Call(new { kind });
        await site.Client.AskAsync("tools/list");
        running.Go();
        (json, text) = McpTestClient.Read(await site.Client.ReceiveAsync(), "run");
        Assert.StartsWith(before + ended, text, StringComparison.Ordinal);
        Assert.Equal(run.Subject.At, json.GetProperty("earlierOf").GetDateTimeOffset());
        Assert.Contains("\nChanges of files outside the state, such as data files, were not looked at. To run anew call run with {\"project\":", text, StringComparison.Ordinal);
        Assert.Contains($",\"again\":\"{site.Number(1)}\"}}\n", text, StringComparison.Ordinal);
        Assert.StartsWith(before, (await site.Ask(new { execution = site.Number(2) })).Text, StringComparison.Ordinal);
        Assert.StartsWith(ended.Split(':')[0], (await site.Ask(new { execution = site.Number(1) })).Text, StringComparison.Ordinal);

        async Task<(JsonElement Json, string Text)> By(int waiting)
        {
            site.Clock(waiting).SetResult();
            return McpTestClient.Read(await site.Client.ReceiveAsync(), "run");
        }
    }

    // In each phase an answer says how far it is, and a stop what there was of it; only one that had begun is a result.
    [Theory]
    [InlineData("program")]
    [InlineData("build")]
    public async Task AProgramThatIsNotAtItsEndSaysHowFarItIs(string kind)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        var (program, build) = (kind == "program", kind == "build");
        var limit = program ? ",\"limit\":\"10m\"" : string.Empty;
        await site.Call(JsonElement.Parse($"{{\"kind\":\"{kind}\"{limit}}}"));
        var checking = await site.Host.At("checking");
        Assert.Equal($"RUNNING, no result yet: the check of the files as they were at hh:mm:ss goes on.", await By(1));
        checking.Go();
        var building = await site.Host.At("building");
        Assert.Equal($"RUNNING, no result yet: {Started} is being built.", await By(1));
        await site.Call(new { kind = "test" });
        await site.Host.Pass("checking");
        await site.Client.AskAsync("tools/list"); // So its turn is over.
        await site.Call(new { kind, debug = true });
        await site.Host.Pass("checking");
        await site.Client.AskAsync("tools/list");
        Assert.Equal($"WAITING behind run {site.Number(1)}, since one at a time runs in a project folder: {Started} {(build ? "is not built yet" : "has not begun")}.", await By(3));
        await site.Call(new { execution = site.Number(3), stop = true });
        Assert.Equal($"STOPPED at your request before {Started} {(build ? "was built" : "began")}.", Line(await Next()));
        await Next();
        building.Go();
        if (program)
        {
            var running = await site.Host.At("running");
            StepHost.Write(running.Ran!.Stdout, "Name? "u8); // No line end: it stands all the same.
            site.Clock(await site.Call(new { execution = site.Number(1) })).SetResult();
            var text = await Next();
            Assert.Matches($"^RUNNING, no result yet: {Regex.Escape(Started)} has run (?:less than )?[0-9.]+ s of its limit of 10m and has written 6 bytes to stdout, none to stderr\\.\nRun ", Timeless(text));
            Assert.Contains("\nStarted with limit 10m.\n", text, StringComparison.Ordinal);
            Assert.Contains($"\n\nstdout so far, all 6 bytes:\n| Name? \n\nRun {site.Number(1)} goes on, whatever you do meanwhile.", text, StringComparison.Ordinal);
            StepHost.Write(running.Ran.Stdout, Encoding.UTF8.GetBytes("\n" + string.Concat(Enumerable.Range(1, 2_000).Select(static i => $"line {i:0000}\n"))));
            foreach (var (detail, shown, more) in new[] { ("normal", 1_000, "; \"detail\":\"full\" shows all that is held"), ("full", 10_000, string.Empty) })
            {
                site.Clock(await site.Call(new { execution = site.Number(1), detail })).SetResult();
                text = await Next();
                Assert.Matches($"\nstdout so far, the last [0-9,]+ of 20,007 bytes{more}:\n\\| line [0-9]{{4}}\n(?:\\| line [0-9]{{4}}\n)*\\| line 2000\n\nRun ", text);
                Assert.InRange(Regex.Count(text, "\n\\| line "), shown / 10 * 8 / 10, shown / 10);
            }

            site.Clock(await site.Call(new { execution = site.Number(1), start = "stdout:1" })).SetResult();
            Assert.Equal($"NOT SHOWN, invalid request (BadArgument, argument \"start\"): Run {site.Number(1)} goes on, so it has no result yet in which \"start\" could go on: leave it out.\nThe run stands as it is.\n", await Next());
            await site.Call(new { execution = site.Number(1), stop = true });
            Assert.Equal($"STOPPED at your request: {Started} had run 0.1 s and written 20,007 bytes to stdout, none to stderr. Where it stood is not known.", Line(await Next()));
            await Next();
            await site.Call(new { kind, limit = "600s" });
            Assert.StartsWith("EARLIER RESULT of hh:mm:ss, nothing was run now: STOPPED at your request: the program of the files had run ", Line(await Next()), StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("BUILT, not started: ", await Next(), StringComparison.Ordinal);
        }

        await site.Host.Pass("building", "running");
        Assert.StartsWith("TESTS PASSED of ", await Next(), StringComparison.Ordinal);

        async Task<string> Next() => McpTestClient.Read(await site.Client.ReceiveAsync(), "run").Text;

        async Task<string> By(int run)
        {
            site.Clock(await site.Call(new { execution = site.Number(run) })).SetResult();
            return Line(await Next());
        }

        static string Line(string text) => Timeless(text[..text.IndexOf('\n', StringComparison.Ordinal)]);
    }

    // What a program wrote is read on from its first byte to the last one that is kept, whole lines where there are some, and joined it is the file: letters of every length, a line that no
    // answer holds, characters that are written longer than they are, no line end at its end. What lies behind is not kept but for the end.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStreamIsReadToItsEnd(bool more)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        var written = Encoding.UTF8.GetBytes("りんご😀é\n" + string.Concat(Enumerable.Range(1, 3_000).Select(static i => $"{i}: りんご 😀\n")) + new string('x', 50_001) + "😀" + string.Concat(Enumerable.Repeat("\u0001\u001b[0m\t", 4_000)) + "\nthe end");
        written = more ? [.. Enumerable.Repeat(written, (new TestSettings().LogBytes / written.Length) + 1).SelectMany(static x => x)] : written;
        var held = written[..Math.Min(written.Length, new TestSettings().LogBytes)];
        site.Host.Stands = static _ => false;
        site.Host.Exits = x =>
        {
            StepHost.Write(x.Stdout, written);
            return StepHost.Exit(3);
        };
        var (json, text) = await site.Ask(new { kind = "program" });
        var (all, file) = (json.GetProperty("stdout"), Path.Combine(Directory.GetDirectories(site.Folder + ".runs", "r*").Single(), "stdout").Replace('\\', '/'));
        var own = $"run with {{\"execution\":\"{site.Number(1)}\",\"start\":\"stdout:1\"}} reads ";
        Assert.Contains(more ? $" of {written.Length:N0} bytes; of those before, {own}the first 4,194,304:\n" : $" of {written.Length:N0} bytes; {own}it from its beginning:\n", text, StringComparison.Ordinal);
        Assert.Contains(more ? $"\n| the end\nThese first 4,194,304 bytes lie in {file} as long as the run is kept.\n" : $"\n| the end\nAll of it lies in {file} as long as the run is kept.\n", text, StringComparison.Ordinal);
        Assert.Equal((written.LongLength, more ? held.LongLength : default(long?), file), (all.GetProperty("bytes").GetInt64(), all.TryGetProperty("kept", out var kept) ? kept.GetInt64() : default(long?), all.GetProperty("file").GetString()));

        var (joined, request) = (new List<byte>(), JsonElement.Parse($"{{\"execution\":\"{site.Number(1)}\",\"start\":\"stdout:{(more ? held.Length - 60_000 : 1)}\"}}"));
        for (var first = more ? held.Length - 60_000 : 1; ;)
        {
            (json, text) = await site.Ask(request);
            Assert.StartsWith($"ENDED with exit code 3: {Started} ran 0.1 s and wrote {written.Length:N0} bytes to stdout, none to stderr.\nRun {site.Number(1)}.\n\nstdout from byte ", Timeless(text), StringComparison.Ordinal);
            var part = json.GetProperty("stdout");
            var (from, shown) = (part.GetProperty("from").GetInt32(), part.GetProperty("shown").GetInt32());
            Assert.InRange(from, first, first + (joined.Count == 0 ? 3 : 0)); // Only the first one was anybody's own choice.
            joined.AddRange(held[(from - 1)..(from - 1 + shown)]);
            Assert.Equal(Encoding.UTF8.GetString(held, from - 1, shown), part.GetProperty("text").GetString());
            if (!json.GetProperty("part").TryGetProperty("next", out request))
            {
                Assert.EndsWith(more ? "\nWhat follows is not kept but for the end, which the answer without \"start\" shows.\n" : "\n| the end\nThat is its end.\n", text, StringComparison.Ordinal);
                Assert.Equal(held.Length, from - 1 + shown);
                break;
            }

            Assert.EndsWith($"\nFor what follows call run with {request.GetRawText()}\n", text, StringComparison.Ordinal);
            Assert.Equal(held.AsSpan(from - 1, shown).Contains((byte)'\n'), held[from + shown - 2] == '\n');
            first = from + shown;
        }

        Assert.Equal(held[^joined.Count..], joined);
    }

    // Each `start` that cannot be says what there is instead, and the run stands.
    [Fact]
    public async Task AStartThatCannotBeSaysWhatThereIs()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        site.Host.Stands = static _ => false;
        site.Host.Exits = static x =>
        {
            StepHost.Write(x.Stdout, "aりんご\n"u8);
            StepHost.Write(x.Stderr, new byte[new TestSettings().LogBytes + 10]);
            return StepHost.Exit(0);
        };
        await site.Ask(new { kind = "program" });
        await site.Ask(new { kind = "test" });
        await site.Ask(new { kind = "build" });
        var (json, text) = await site.Ask(new { execution = site.Number(1), start = "stdout:3" });
        Assert.EndsWith("\n\nstdout from byte 5 of 11, where the next letter begins, to byte 11:\n| んご\nThat is its end.\n", text, StringComparison.Ordinal);
        Assert.Equal(5, json.GetProperty("stdout").GetProperty("from").GetInt32());
        foreach (var (run, start, said) in new[]
        {
            (1, "stdout:12", "StartPastTheEnd, argument \"start\"): stdout has 11 bytes, and \"start\" names byte 12."),
            (1, "stderr:4194305", "StartPastTheEnd, argument \"start\"): Of stderr the first 4,194,304 of 4,194,314 bytes are kept, and \"start\" names byte 4,194,305."),
            (1, "cases:1", $"BadArgument, argument \"start\"): Run {site.Number(1)} is one of a program, which has no cases: \"stdout:1\" and \"stderr:1\" read what it wrote."),
            (2, "stdout:1", $"BadArgument, argument \"start\"): Run {site.Number(2)} is one of tests, whose output stands with each case: \"cases:1\"."),
            (3, "stderr:1", $"BadArgument, argument \"start\"): Run {site.Number(3)} only built its program, which wrote nothing."),
        })
        {
            Assert.Equal($"NOT SHOWN, invalid request ({said}\nThe run stands as it is.\n", (await site.Ask(new { execution = site.Number(run), start })).Text);
        }

        // It ended between the wait and the answer, so nothing was read of it.
        var run1 = site.Executions.Find(site.Number(1))!;
        Assert.StartsWith($"Run {site.Number(1)} goes on, ", Assert.Throws<TryException>(() => RunAnswer.Of(new(run1, run1, null, false), new(Execution: run1.Number, Start: "stdout:1"))).Failure.Message, StringComparison.Ordinal);

        // The folder of a run goes at any time; what an answer shows without a file stays.
        Array.ForEach(Directory.GetDirectories(site.Folder + ".runs", "r*"), static x => Directory.Delete(x, true));
        var anew = $"{{\"project\":\"{site.Project.Replace('\\', '/')}\",\"kind\":\"program\",\"target\":\"x86_64-pc-windows-msvc\",\"again\":\"{site.Number(1)}\"}}";
        Assert.Equal($"NOT SHOWN, no longer kept (argument \"start\"): What run {site.Number(1)} wrote is not held any more but for its end.\nThe run stands as it is.\nInstead call run with {anew}\n", (await site.Ask(new { execution = site.Number(1), start = "stdout:1" })).Text);
        Assert.Contains("\n\nstdout, all 11 bytes:\n| aりんご\n", (await site.Ask(new { execution = site.Number(1) })).Text, StringComparison.Ordinal);
    }

    // Where a program is not run, the answer names what to do instead, and nothing was checked; where it could not be built or the check did not accept it, that stands first.
    [Fact]
    public async Task WhatIsNoProgramSaysWhatToDoInstead()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program("\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\" \"aarch64-pc-windows-msvc\"");
        site.Host.Stands = static x => x == "checking" ? throw new InvalidOperationException("Nothing is prepared.") : false;
        var (json, text) = await site.Ask(new { kind = "program", target = "x86_64-unknown-linux-musl" });
        var build = $"{{\"project\":\"{site.Project.Replace('\\', '/')}\",\"kind\":\"build\",\"target\":\"x86_64-unknown-linux-musl\"}}";
        Assert.Equal($"NOT RUN, unsupported capability: This machine does not run the programs of the target x86_64-unknown-linux-musl; it runs those of x86_64-pc-windows-msvc. It can build one.\nNothing was run. No editor was found.\nInstead call run with {build}\n", text);
        Assert.Equal(("UnsupportedCapability", build), (json.GetProperty("failure").GetString(), json.GetProperty("next").GetRawText()));
        foreach (var kind in new[] { "program", "build" })
        {
            Assert.Equal("NOT RUN, unsupported capability: The compiler makes no executable for the target aarch64-pc-windows-msvc. try checks the project for it.\nNothing was run. No editor was found.\n", (await site.Ask(new { kind, target = "aarch64-pc-windows-msvc" })).Text);
        }

        // It stays so where that program is there.
        site.Host.Stands = static _ => false;
        Assert.StartsWith($"BUILT, not started: {Started} for x86_64-unknown-linux-musl, which this machine does not run.\n", Timeless((await site.Ask(new { kind = "build", target = "x86_64-unknown-linux-musl" })).Text), StringComparison.Ordinal);
        Assert.Equal(text, (await site.Ask(new { kind = "program", target = "x86_64-unknown-linux-musl" })).Text);
        site.Write("func f() -> i32 => none\n\nConsole.writeLine(\"here\")\n", false);
        foreach (var (kind, done) in new[] { ("program", "built or run"), ("build", "built") })
        {
            (json, text) = await site.Ask(new { kind, target = "x86_64-pc-windows-msvc" });
            Assert.StartsWith($"REJECTED, so no program of the files as they were at hh:mm:ss was {done}: the Product unit has 1 error, 0 warnings.\nRun ", Timeless(text), StringComparison.Ordinal);
            Assert.Contains("\nDIAGNOSTICS (1), of the Product unit:\n1. error ", text, StringComparison.Ordinal);
            Assert.Equal("Product", json.GetProperty("unit").GetProperty("mode").GetString());
        }

        File.WriteAllText(site.Project, Settings);
        foreach (var kind in new[] { "program", "build" })
        {
            Assert.Equal("NOT RUN, unsupported capability: The project has \"OutputKind\" \"Library\", so it has no program. try checks it, and run with {\"kind\":\"test\"} runs its tests.\nNothing was run. No editor was found.\n", (await site.Ask(new { kind })).Text);
        }
    }

    // What a program writes as long as an answer can show it fits with all that stands around it, in both forms, whatever it is.
    [Theory]
    [InlineData("\u0001\u0002 \"\\\n")]
    [InlineData("\n")]
    [InlineData("りんご")]
    [InlineData("a line as they mostly are\n")]
    public async Task WhatAnAnswerShowsOfItsOutputFits(string piece)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = this.Program();
        site.Host.Stands = static _ => false;
        site.Host.Exits = x =>
        {
            var written = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(piece, 20_000)));
            StepHost.Write(x.Stdout, written);
            StepHost.Write(x.Stderr, written);
            return StepHost.Exit(0);
        };
        foreach (object request in new object[] { new { kind = "program" }, new { execution = site.Number(1), detail = "full" }, new { execution = site.Number(1), start = "stderr:1" } })
        {
            var (json, text) = await site.Ask(request);
            Assert.InRange(Math.Max(text.Length, json.GetRawText().Length), 9_000, AnswerPage.Maximum);
            Assert.StartsWith("ENDED with exit code 0: ", text, StringComparison.Ordinal);
        }

        var (least, said) = await site.Ask(new { execution = site.Number(1), detail = "minimal" });
        Assert.Equal((false, false), (least.GetProperty("stdout").TryGetProperty("text", out _), said.Contains("\nstdout", StringComparison.Ordinal)));
    }

    // What an answer names of time, as it is not pinned.
    private static string Timeless(string said) => Regex.Replace(Regex.Replace(said, "(?:[0-9-]{10} )?[0-9]{2}:[0-9]{2}:[0-9]{2}", "hh:mm:ss"), " took (?:less than )?[0-9.]+ s", " took n s");

    private static string Foot(string text) => text[text.IndexOf("\nNOT CHECKED (", StringComparison.Ordinal)..];

    // A project that has a program and a test.
    private Site Program(string targets = "\"x86_64-pc-windows-msvc\"")
    {
        var site = new Site(this.Folder("App"));
        File.WriteAllText(site.Project, $"OutputKind=\"Application\" Optimization=\"O0\" Targets={{{targets}}}");
        File.WriteAllText(Path.Combine(site.Folder, "main.kimi"), "Console.writeLine(\"here\")\n");
        File.WriteAllText(Path.Combine(site.Folder, "works.kimi"), Works);
        return site;
    }
}
