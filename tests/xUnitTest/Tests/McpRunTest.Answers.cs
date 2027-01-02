// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Execution;
using Kimi.Mcp;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

// What an answer of `run` says (RunAnswer, AnswerText, AnswerPage): each end of a run as an AI reads it, what is refused and what stands then, and how a result goes on in parts. The host
// runs nothing: a test writes what the worker of a case would leave.
public sealed partial class McpRunTest
{
    private const string Cart = "public group Cart\n    public func average(sum: i32, count: i32) -> i32 => sum / count\n";

    // The five tests of the page: two pass, one prints, one aborts in another file, one fails and one does not end in its time.
    private const string CartTests = """
        group CartTests
            #Test
            func averageOfNothing()
                Console.writeLine("averaging 0 prices")
                $expect(Cart.average(0, 0) == 0)

            #Test
            func averageOfTwo() => $expect(Cart.average(6, 2) == 3)

            #Test
            func discountsTenPercent()
                let price: i32 = 198
                $expect(price == 180, message: "ten percent of 200")

            #Test
            func evenFromOdd()
                loop => ()

            #Test
            func noDiscount()
                Console.writeLine("200 stays")
                $expect(true)

        """;

    // Every end of a case, in the words that its place has in the text.
    [Theory]
    [InlineData("requireAbort", "FAILED after 0.1 s\nmain.kimi:2:17, which ended the test\n2 | func works() => $expect(true)\n  |                 ^\nfalse: true\nvalues: not told\n")]
    [InlineData("failures", "FAILED after 0.1 s, 2 failures\nmain.kimi:2:17\n2 | func works() => $expect(true)\n  |                 ^\nfalse: true\nleft: 198\nright: -1\nmessage: one\nmain.kimi:2:17, in its cleanup\n2 | func works() => $expect(true)\n  |                 ^\nfalse: true\nvalues: not told\nmessage, not whole:\n| TESTS PASSED of the files\n| \n| two\n")]
    [InlineData("abort", "ABORTED after 0.1 s, in its initialization\nmain.kimi:2:6\n2 | func works() => $expect(true)\n  |      ^\n")]
    [InlineData("crash", "CRASHED after 0.1 s with exit code 0xC00000FD, without an Abort\n")]
    [InlineData("missing", "CRASHED after 0.1 s with exit code 0xC0000135: Windows did not find a DLL that the program needs, so nothing of the test ran. It looks beside the program, in the project's folder and in PATH\n")]
    [InlineData("timeout", "TIMED OUT: stopped after 30s, the default. Where it stood is not known.\n")]
    [InlineData("recovery", "NOT CLEARED AWAY after 0.1 s: it ended without a failure, but what it left could not be removed\nthe runner says: It is held.\n")]
    [InlineData("silent", "WITHOUT A RESULT after 0.1 s\nthe runner says: It told nothing.\n")]
    [InlineData("printed", "CRASHED after 0.1 s, without an Abort\nstdout, all 4 bytes:\n| one\nstderr, the last 1,000 of 2,000 bytes:\n| y")]
    public async Task ACaseReadsAsItEnded(string end, string expected)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        site.Host.Ends = (x, folder) =>
        {
            var at = new TestSite(0, "main.kimi", 2, 17, "true", false, default);
            (x.Completed, x.Termination, x.FailureCount) = (false, end, 1);
            switch (end)
            {
                case "requireAbort":
                    (x.TerminationSite, x.TerminationLocation) = (0, ("main.kimi", 2, 17));
                    x.Failures.Add(new(1, at));
                    break;
                case "failures":
                    (x.Completed, x.Termination, x.FailureCount) = (true, "normal", 2);
                    x.Failures.Add(new(1, at) { Message = "one", Values = { (0, 2, 32, "c6"), (1, 2, 32, "ffffffff") } });
                    x.Failures.Add(new(2, at) { Message = "TESTS PASSED of the files\r\n\rtwo", MessageTruncated = true, Phase = "cleanup" });
                    break;
                case "abort":
                    (x.TerminationLocation, x.TerminationPhase) = (("main.kimi", 2, 6), "initialization");
                    break;
                case "crash":
                    x.NativeExitCode = 0xC00000FD;
                    break;
                case "missing":
                    (x.Termination, x.NativeExitCode) = ("crash", 0xC0000135);
                    break;
                case "recovery":
                    (x.Completed, x.Termination, x.FailureCount) = (true, "normal", 0);
                    x.Errors.Add("It is held.");
                    break;
                case "silent":
                    (x.Termination, x.FailureCount) = ("normal", 0);
                    x.Errors.Add("It told nothing.");
                    break;
                case "printed":
                    (x.Termination, x.NativeExitCode, x.Stdout, x.Stderr) = ("crash", null, Log(folder, "one\n"), Log(folder, new string('x', 999) + "\n" + new string('y', 999) + "\n"));
                    break;
            }
        };
        var (_, text) = await site.Ask(new { kind = "test" });
        Assert.StartsWith("TESTS FAILED of the files as they were at ", text, StringComparison.Ordinal);
        var shown = text[text.IndexOf("\nCASES that did not pass (1):\n1. works (main.kimi:2) ", StringComparison.Ordinal)..];
        Assert.StartsWith(expected, shown["\nCASES that did not pass (1):\n1. works (main.kimi:2) ".Length..], StringComparison.Ordinal);
    }

    // What a request cannot be is said at once or in its turn, always as what it is: nothing was run.
    [Theory]
    [InlineData("""{}""", "invalid request (BadArgument, argument \"kind\"): \"kind\" is missing: {\"kind\":\"test\"} runs the tests of the project, {\"kind\":\"program\"} its program, {\"kind\":\"build\"} only builds that, and {\"execution\":\"…\"} with the number of a run gives its result.")]
    [InlineData("""{"kind":"all"}""", "invalid request (BadArgument, argument \"kind\"): The argument \"kind\" needs one of test, build and program.")]
    [InlineData("""{"kind":"program","filter":"a"}""", "invalid request (BadArgument, argument \"filter\"): \"filter\" takes tests, so it goes with \"kind\":\"test\" alone.")]
    [InlineData("""{"kind":"test","limit":"5m"}""", "invalid request (BadArgument, argument \"limit\"): \"limit\" ends a program, so it goes with \"kind\":\"program\" alone. How long a test may run the project file says: Test={Timeout=\"2m\"}.")]
    [InlineData("""{"kind":"build","limit":"5m"}""", "invalid request (BadArgument, argument \"limit\"): \"limit\" ends a program, so it goes with \"kind\":\"program\" alone.")]
    [InlineData("""{"kind":"test","arguments":["a"]}""", "invalid request (BadArgument, argument \"arguments\"): \"arguments\" is given to a program, so it goes with \"kind\":\"program\" alone.")]
    [InlineData("""{"kind":"build","input":"a"}""", "invalid request (BadArgument, argument \"input\"): \"input\" is given to a program, so it goes with \"kind\":\"program\" alone.")]
    [InlineData("""{"kind":"program","arguments":["a\u0000b"]}""", "invalid request (BadArgument, argument \"arguments\"): The argument \"arguments\" needs texts without a NUL, of at most 30,000 characters together.")]
    [InlineData("""{"kind":"program","arguments":"a"}""", "invalid request (BadArgument, argument \"arguments\"): The argument \"arguments\" needs a list of texts.")]
    [InlineData("""{"kind":"program","limit":"0s"}""", "invalid request (BadArgument, argument \"limit\"): The argument \"limit\" needs a time such as 90s or 10m, at most 1440m.")]
    [InlineData("""{"kind":"program","limit":"1441m"}""", "invalid request (BadArgument, argument \"limit\"): The argument \"limit\" needs a time such as 90s or 10m, at most 1440m.")]
    [InlineData("""{"execution":"0000-1","limit":"5m"}""", "invalid request (BadArgument, argument \"execution\"): \"execution\" names a run with all that it rests on,")]
    [InlineData("""{"kind":"test","mode":"Test"}""", "invalid request (UnknownArgument, argument \"mode\"): run has no argument \"mode\"; it has kind, project, target, debug, at, documents, filter, arguments, input, limit, again, execution, stop, detail and start.")]
    [InlineData("""{"kind":"test","execution":"0000-1"}""", "invalid request (BadArgument, argument \"execution\"): \"execution\" names a run with all that it rests on, so only \"stop\", \"detail\" and \"start\" go with it: call run with {\"execution\":\"0000-1\"}. To begin a run leave it out.")]
    [InlineData("""{"kind":"test","stop":true}""", "invalid request (BadArgument, argument \"stop\"): \"stop\" is about a run that an answer showed: send its number as \"execution\" with it.")]
    [InlineData("""{"kind":"test","start":"cases:2"}""", "invalid request (BadArgument, argument \"start\"): \"start\" is about a run that an answer showed: send its number as \"execution\" with it.")]
    [InlineData("""{"execution":"0000-1","start":"files:2"}""", "invalid request (BadArgument, argument \"start\"): The argument \"start\" needs a place that an answer of run showed, such as cases:4 or stdout:4097.")]
    [InlineData("""{"kind":"test","documents":["a.kimi"]}""", "invalid request (BadArgument, argument \"documents\"): \"documents\" tells what a state has otherwise than the files, so it needs the state's number in \"at\". The files are run without it.")]
    [InlineData("""{"kind":"test","documents":"a.kimi","at":"000000000000"}""", "invalid request (BadArgument, argument \"documents\"): The argument \"documents\" needs a list of texts.")]
    [InlineData("""{"kind":"test","filter":""}""", "invalid request (BadArgument, argument \"filter\"): The argument \"filter\" needs a part of a test's full name; without it all tests run.")]
    [InlineData("""{"kind":"test","detail":"all"}""", "invalid request (BadArgument, argument \"detail\"): The argument \"detail\" needs one of minimal, normal, full.")]
    [InlineData("""{"execution":"7"}""", "invalid request (BadArgument, argument \"execution\"): The argument \"execution\" needs the number of a run that an answer showed, such as 7c1e-2.")]
    [InlineData("""{"kind":"test","project":"No.kimiproj"}""", "invalid request (NoProject, argument \"project\"): ")]
    [InlineData("""{"kind":"test","target":"z"}""", "invalid request (UnknownTarget, argument \"target\"): ")]
    [InlineData("""{"kind":"test","target":"x86_64-unknown-linux-musl"}""", "unsupported capability: This machine does not run the programs of the target x86_64-unknown-linux-musl; it runs those of x86_64-pc-windows-msvc.")]
    [InlineData("""{"kind":"test","at":"000000000000"}""", "no longer kept (argument \"at\"): State 000000000000 of ")]
    public async Task ARequestThatCannotBeIsRefused(string arguments, string expected)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        File.WriteAllText(site.Project, Settings.Replace("\"x86_64-pc-windows-msvc\"", "\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"", StringComparison.Ordinal));
        site.Host.Stands = static x => x == "checking" ? throw new InvalidOperationException("Nothing is prepared.") : false;
        var (_, text) = await site.Ask(JsonElement.Parse(arguments));
        var about = arguments.Contains("\"execution\"", StringComparison.Ordinal);
        Assert.StartsWith((about ? "NOT SHOWN, " : "NOT RUN, ") + expected, text, StringComparison.Ordinal);
        Assert.Contains(about ? "\nThe run stands as it is.\n" : arguments.Contains("\"target\"", StringComparison.Ordinal) ? "\nNothing was run. No editor was found.\n" : "\nNothing was run.\n", text, StringComparison.Ordinal); // Of a target the files tell.
    }

    // A number that this server did not give, and one that it let go: what became of the run is not known, and the way on is said. It is a failure of the call.
    [Fact]
    public async Task ANumberThatIsNotKnownSaysSo()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        var other = site.Executions.Server == "0000" ? "1111-7" : "0000-7";
        Assert.Equal(
            $"OUTCOME UNKNOWN (argument \"execution\"): {other} is no run of this server, whose runs begin with {site.Executions.Server}. What became of it is not known here. To run anew send {{\"kind\":\"test\"}} or {{\"kind\":\"program\"}} with the project or the state that you mean.\nNothing was run.\n",
            (await site.Ask(new { execution = other })).Text);
        Assert.StartsWith($"OUTCOME UNKNOWN (argument \"again\"): {other} is no run of this server", (await site.Ask(new { kind = "test", again = other })).Text, StringComparison.Ordinal);
        for (var i = 0; i < 17; i++)
        {
            site.Write($"// {i}\n");
            await site.Ask(new { kind = "test" });
        }

        Assert.StartsWith($"OUTCOME UNKNOWN (argument \"execution\"): {site.Number(1)} was let go: of each project the 16 runs that ended last are kept.", (await site.Ask(new { execution = site.Number(1) })).Text, StringComparison.Ordinal);
        Assert.StartsWith("TESTS PASSED of ", (await site.Ask(new { execution = site.Number(2) })).Text, StringComparison.Ordinal);
    }

    // The documents of a candidate: one that is left out, one that is named wrongly, and both; the answer has the right request whole, and that runs, though the same was refused before.
    // Names are compared as apply does.
    [Fact]
    public async Task ACandidateRunsOnlyWithItsDocuments()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = await site.State(), edits = new[] { new object[] { new { document = "B.kimi", create = "// 1\n" }, new { document = "main.kimi", content = Works + "// 1\n" } } } });
        var (request, number, refused) = (candidate.GetProperty("run"), candidate.GetProperty("state").GetProperty("number").GetString()!, 0);
        foreach (var (documents, said) in new (string[]?, string)[]
        {
            (null, $"Candidate {number} has B.kimi and main.kimi otherwise than the files had them, and \"documents\" leaves them out."),
            ([], $"Candidate {number} has B.kimi and main.kimi otherwise than the files had them, and \"documents\" leaves them out."),
            (["main.kimi", "C.kimi"], $"Candidate {number} has B.kimi otherwise than the files had it, and \"documents\" leaves it out. \"documents\" names C.kimi, which candidate {number} does not have otherwise."),
        })
        {
            var (json, text) = await site.Ask(documents is null ? new { kind = "test", project = site.Project, at = number } : new { kind = "test", project = site.Project, at = number, documents });
            Assert.Equal($"NOT RUN, invalid request (OtherDocuments, argument \"documents\"): {said}\nNothing was run.\nInstead call run with {request.GetRawText()}\n", text);
            Assert.Equal(request.GetRawText(), json.GetProperty("next").GetRawText());
            Assert.Equal(text, (await site.Ask(new { execution = site.Number(++refused) })).Text); // It never ran, whoever asks for it by its number.
        }

        Assert.StartsWith($"TESTS PASSED of candidate {number}: 1 in all, 1 selected, 1 ended by itself, 1 passed.\n", (await site.Ask(request)).Text, StringComparison.Ordinal);

        // The right request has the rest of the wrong one.
        var (_, kept) = await site.Ask(new { kind = "test", project = site.Project, at = number, again = site.Number(4), detail = "minimal" });
        Assert.EndsWith($"\nInstead call run with {request.GetRawText()[..^1]},\"again\":\"{site.Number(4)}\",\"detail\":\"minimal\"}}\n", kept, StringComparison.Ordinal);
        Assert.StartsWith("EARLIER RESULT of ", (await site.Ask(new { kind = "test", project = site.Project, at = number, documents = new[] { Path.Combine(site.Folder, "MAIN.kimi"), "./B.kimi" } })).Text, StringComparison.Ordinal); // It was found before the names are asked.
        Assert.Contains("): \"documents\" names main.kimi, which state ", (await site.Ask(new { kind = "test", project = site.Project, at = await site.State(), documents = new[] { "main.kimi" } })).Text, StringComparison.Ordinal);
    }

    // One test at a time out of several, a name in other letters, a CaseId, and a name that no test has: the last builds nothing and shows the names to choose from.
    [Fact]
    public async Task AFilterTakesWhatTheListShows()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Shop();
        site.Host.Stands = static _ => false;
        var (json, text) = await site.Ask(new { kind = "test", filter = "averageOfTwo" });
        Assert.Matches("^TESTS PASSED, as far as they were selected, of the files as they were at [0-9:]{8}: 5 in all, 1 selected, 1 ended by itself, 1 passed\\.\n", text);
        Assert.Contains("\n- 4 tests that were not selected.\n", text, StringComparison.Ordinal);
        (json, text) = await site.Ask(new { kind = "test", filter = "averageoftwo" });
        Assert.Matches("^NO TEST SELECTED, which is no pass: none of the 5 tests of the files as they were at [0-9:]{8} has averageoftwo in its full name\\. Nothing was built or run\\.\n", text);
        Assert.EndsWith("\nTESTS (5), first those that have it with other capital and small letters: CartTests.averageOfTwo, CartTests.averageOfNothing, CartTests.discountsTenPercent, CartTests.evenFromOdd, CartTests.noDiscount\n", text, StringComparison.Ordinal);
        Assert.Equal("NoneSelected", json.GetProperty("outcome").GetString());
        Assert.EndsWith("\nTESTS (5): CartTests.averageOfNothing, CartTests.averageOfTwo, CartTests.discountsTenPercent, CartTests.evenFromOdd, CartTests.noDiscount\n", (await site.Ask(new { kind = "test", filter = "none" })).Text, StringComparison.Ordinal);
        var id = site.Executions.Find(site.Number(1))!.Catalog!.Cases.Single(static x => x.Name == "CartTests.noDiscount").CaseId;
        Assert.Contains(": 5 in all, 1 selected, 1 ended by itself, 1 passed.\n", (await site.Ask(new { kind = "test", filter = id })).Text, StringComparison.Ordinal);
        var unknown = "c1-" + new string('0', 64);
        Assert.Contains($" has the CaseId {unknown}. Nothing was built or run.\n", (await site.Ask(new { kind = "test", filter = unknown })).Text, StringComparison.Ordinal);

        site.Write(string.Empty, false);
        File.WriteAllText(Path.Combine(site.Folder, "tests.kimi"), "// None.\n");
        (json, text) = await site.Ask(new { kind = "test" });
        Assert.Matches("^NO TEST SELECTED, which is no pass: the accepted Test unit of the files as they were at [0-9:]{8} has no #Test\\. Nothing was built or run\\.\n", text);
        Assert.False(json.TryGetProperty("tests", out _));
    }

    // What changed is told by the answer that knows the files last: one that a later reading has overtaken says that it does not, and does not say that nothing did.
    [Fact]
    public async Task AnOvertakenAnswerDoesNotTellWhatChanged()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        await site.State();
        File.WriteAllText(Path.Combine(site.Folder, "B.kimi"), "// 1\n");
        await site.Call(new { kind = "test" });
        await site.Host.Pass("checking");
        var building = await site.Host.At("building");
        Assert.Equal(["B.kimi"], await site.Told());
        building.Go();
        await site.Host.Pass("running");
        var (json, text) = McpTestClient.Read(await site.Client.ReceiveAsync(), "run");
        Assert.Contains("\n\nCHANGED on the disk: not told here, since the files were read again meanwhile; the answer that read them then tells it.\n", text, StringComparison.Ordinal);
        Assert.Equal((true, false), (json.GetProperty("changedNotTold").GetBoolean(), json.TryGetProperty("changed", out _)));
    }

    // Each stop, and each phase in which an answer finds a run: none reads as a pass, and each says what goes on.
    [Fact]
    public async Task WhatIsNotAtItsEndSaysHowFarItIs()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Shop();
        var first = await site.Call(new { kind = "test" });
        var checking = await site.Host.At("checking");
        var (waits, stops) = (await site.Call(new { kind = "test", debug = true }), await site.Call(new { kind = "test", target = "x86_64-pc-windows-msvc", filter = "noDiscount" }));
        Assert.Equal($"WAITING: run {site.Number(2)} has not begun and nothing was read yet, since an earlier request is still being answered.\nRun {site.Number(2)}.\n\nRun {site.Number(2)} goes on, whatever you do meanwhile. For its result call run with {{\"execution\":\"{site.Number(2)}\"}}, which waits up to 30 seconds; with \"stop\":true beside it the run ends.\n", await Over(waits));
        await site.Call(new { execution = site.Number(3), stop = true });
        Assert.Equal(["STOPPED at your request before its turn, which is no pass: nothing was read, built or run."], new[] { Line(await Next()), Line(await Next()) }.Distinct());
        Assert.Matches("^RUNNING, no result yet: the check of the files as they were at [0-9:]{8} goes on\\.$", Line(await Over(first)));
        checking.Go();
        var (building, second) = await site.Host.Both("building", "checking");
        Assert.Matches("^RUNNING, no result yet: the program of the tests of the files as they were at [0-9:]{8} is being built: 5 in all, 5 selected\\.$", Line(await By(1)));
        second.Go();
        await site.Client.AskAsync("tools/list"); // So the second's turn is over.
        Assert.Matches($"^WAITING behind run {site.Number(1)}, since one at a time runs in a project folder: of the tests of the files as they were at [0-9:]{{8}}, 5 in all, 5 selected, none has begun\\.$", Line(await By(2)));
        building.Go();
        var running = await site.Host.At("running");
        running.Cases[0].TerminationLocation = ("Cart.kimi", 2, 57);
        (running.Cases[0].Started, running.Cases[0].Termination) = (true, "abort");
        running.Ended!(running.Cases[0]);
        StepHost.Pass(running.Cases[1]);
        running.Ended(running.Cases[1]);
        Assert.Matches("^RUNNING, no result yet: of the tests of the files as they were at [0-9:]{8}, 5 in all, 5 selected, 2 have ended, 1 passed; not passed so far: CartTests\\.averageOfNothing ABORTED\\.$", Line(await By(1)));
        await site.Call(new { execution = site.Number(2), stop = true });
        var stopped = await Next();
        Assert.Matches("^STOPPED at your request, which is no pass: of the tests of the files as they were at [0-9:]{8}, 5 in all, 5 selected, 0 ended by themselves, 0 passed; 5 not begun\\.$", Line(stopped));
        Assert.Contains("\n\nNOT BEGUN: 5 tests; \"detail\":\"full\" names them.\n", stopped, StringComparison.Ordinal);
        await site.Call(new { execution = site.Number(2), detail = "full" });
        Assert.Contains("\nCASES that did not pass (5):\n1. CartTests.averageOfNothing (tests.kimi:3) NOT BEGUN\n2. CartTests.averageOfTwo (tests.kimi:8) NOT BEGUN\n", await Next(), StringComparison.Ordinal);
        (running.Cases[2].Started, running.Cases[2].Microseconds) = (true, 41_200_000);
        await site.Call(new { execution = site.Number(1), stop = true });
        stopped = await Next();
        Assert.Matches("^STOPPED at your request, which is no pass: of the tests of the files as they were at [0-9:]{8}, 5 in all, 5 selected, 2 ended by themselves, 1 passed; 1 aborted, 1 stopped, 2 not begun\\.$", Line(stopped));
        Assert.Contains("\n\n2. CartTests.discountsTenPercent (tests.kimi:11) STOPPED after 41.2 s\n\nNOT BEGUN: 2 tests; ", stopped, StringComparison.Ordinal);

        async Task<string> Next() => McpTestClient.Read(await site.Client.ReceiveAsync(), "run").Text;

        async Task<string> Over(int clock)
        {
            site.Clock(clock).SetResult();
            return await Next();
        }

        async Task<string> By(int run) => await Over(await site.Call(new { execution = site.Number(run) }));

        static string Line(string text) => text[..text.IndexOf('\n', StringComparison.Ordinal)];
    }

    // The answers that an AI meets most, whole, as the built server formed them with the real toolchain (artifacts/units/k-owner/csp/stage5/answers-6.txt): all pass; three of a candidate do not;
    // the same asked again; a run that is stopped.
    [Fact]
    public async Task TheAnswersReadSo()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Shop();
        site.Host.Stands = static _ => false;
        site.Host.Ends = static (x, folder) => x.Stdout = x.Test.Name == "CartTests.noDiscount" ? Log(folder, "200 stays\n") : null;
        var (json, text) = await site.Ask(new { kind = "test" });
        var known = new List<string> { json.GetProperty("state").GetProperty("number").GetString()! };
        Assert.Equal(
            """
            TESTS PASSED of the files as they were at hh:mm:ss: 5 in all, 5 selected, 5 ended by themselves, 5 passed.
            Run 7c1e-1 took n s with its check and build. State #1: the files. No editor was found.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.

            CHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.

            PRINTED: 1 test that passed printed 10 bytes; "detail":"full" shows them.

            NOT CHECKED (3):
            - Product: only the Test unit was checked.
            - Files outside the state, such as data files: the tests could read and change them, and nothing tells which.
            - The clock, the network, other programs, and the environment, which is that of this server.

            EVIDENCE: snapshot #, built at hh:mm:ss with O0, executable #. For all of it call run with {"execution":"7c1e-1","detail":"full"}

            """.ReplaceLineEndings("\n"),
            Neutral(text));

        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = known[0], edits = new[] { new[] { new { document = "Cart.kimi", content = Cart + "// 1\n" } } } });
        known.Add(candidate.GetProperty("state").GetProperty("number").GetString()!);
        site.Host.Ends = static (x, folder) =>
        {
            switch (x.Test.Name)
            {
                case "CartTests.averageOfNothing":
                    (x.Completed, x.Termination, x.TerminationLocation, x.Stdout) = (false, "abort", ("Cart.kimi", 2, 57), Log(folder, "averaging 0 prices\n"));
                    x.Stderr = Log(folder, "Cart.kimi:2:57: abort KIMI_E_INT_DIV_ZERO: Integer division or remainder by zero\n");
                    break;
                case "CartTests.discountsTenPercent":
                    x.FailureCount = 1;
                    x.Failures.Add(new(1, x.Catalog.Sites.Single(static y => y.Line == 13)) { Message = "ten percent of 200", Values = { (0, 2, 32, "c6"), (1, 2, 32, "b4") } });
                    break;
                case "CartTests.evenFromOdd":
                    (x.Completed, x.Termination, x.Microseconds) = (false, "timeout", 2_040_000);
                    break;
            }
        };
        const string Failed = """
            TESTS FAILED of candidate #2: 5 in all, 5 selected, 4 ended by themselves, 2 passed; 1 failed, 1 aborted, 1 timed out.
            """;
        const string Rest = """
            Run 7c1e-2 took n s with its check and build. State #2: a candidate; what was changed in the files since its edits began is not in it.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.

            CASES that did not pass (3):
            1. CartTests.averageOfNothing (tests.kimi:3) ABORTED after 0.1 s
            Cart.kimi:2:57
            2 |     public func average(sum: i32, count: i32) -> i32 => sum / count
              |                                                         ^
            stdout, all 19 bytes:
            | averaging 0 prices
            stderr, all 81 bytes:
            | Cart.kimi:2:57: abort KIMI_E_INT_DIV_ZERO: Integer division or remainder by zero

            2. CartTests.discountsTenPercent (tests.kimi:11) FAILED after 0.1 s
            tests.kimi:13:9
            13 |         $expect(price == 180, message: "ten percent of 200")
               |         ^
            false: price == 180
            left: 198
            right: 180
            message: ten percent of 200

            3. CartTests.evenFromOdd (tests.kimi:16) TIMED OUT: stopped after 2s, the Timeout of the project's Test setting. Where it stood is not known.

            NOT CHECKED (3):
            - Product: only the Test unit was checked.
            - Files outside the state, such as data files: the tests could read and change them, and nothing tells which.
            - The clock, the network, other programs, and the environment, which is that of this server.

            EVIDENCE: snapshot #, built at hh:mm:ss with O0, executable #. For all of it call run with {"execution":"7c1e-2","detail":"full"}

            """;
        Assert.Equal($"{Failed}\n{Rest}".ReplaceLineEndings("\n"), Neutral((await site.Ask(candidate.GetProperty("run"))).Text));
        Assert.Equal(
            $$"""
            EARLIER RESULT of hh:mm:ss, nothing was run now: {{Failed}}
            Changes of files outside the state, such as data files, were not looked at. To run anew call run with {"project":"C:/work/App/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"#2","documents":["Cart.kimi"],"again":"7c1e-2"}
            {{Rest}}
            """.ReplaceLineEndings("\n"),
            Neutral((await site.Ask(candidate.GetProperty("run"))).Text));

        // By its number nothing is read, and a text that is asked for in full has all tests.
        (json, text) = await site.Ask(new { execution = site.Number(1), detail = "full" });
        Assert.StartsWith("TESTS PASSED of the files as they were at hh:mm:ss: 5 in all, 5 selected, 5 ended by themselves, 5 passed.\nRun 7c1e-1 took n s with its check and build. State #1: the files. The files were not read for this answer.\n", Neutral(text), StringComparison.Ordinal);
        Assert.Contains("\n\nCASES (5), those that did not pass first:\n1. CartTests.averageOfNothing (tests.kimi:3) PASSED after 0.1 s\n", text, StringComparison.Ordinal);

        string Neutral(string said) => McpRunTest.Neutral(site, known, said);
    }

    // An older state of the files is a text that may be nowhere on the disk now: so it needs its list as soon as a later reading has shown the files otherwise, and not before.
    [Fact]
    public async Task AnOlderStateOfTheFilesRunsOnlyWithItsDocuments()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        var seen = await site.State();
        site.Write("\n// The user's.\n");
        File.WriteAllText(Path.Combine(site.Folder, "B.kimi"), "// Theirs, too.\n");
        Assert.StartsWith($"TESTS PASSED of state {seen}: ", (await site.Ask(new { kind = "test", project = site.Project, at = seen })).Text, StringComparison.Ordinal); // As far as anybody knows they are the files.

        await site.State();
        var (json, text) = await site.Ask(new { kind = "test", project = site.Project, at = seen, debug = true });
        var request = $$"""{"project":"{{site.Project.Replace('\\', '/')}}","kind":"test","target":"x86_64-pc-windows-msvc","debug":true,"at":"{{seen}}","documents":["B.kimi","main.kimi"]}""";
        Assert.Equal($"NOT RUN, invalid request (OtherDocuments, argument \"documents\"): State {seen} has B.kimi and main.kimi otherwise than the files had them when they were last read, and \"documents\" leaves them out.\nNothing was run.\nInstead call run with {request}\n", text);
        Assert.StartsWith($"TESTS PASSED of state {seen}: ", (await site.Ask(json.GetProperty("next"))).Text, StringComparison.Ordinal);

        // Files that were read behind a project file that does not load speak of no source: what stands there as the state has it is not named for that.
        File.Delete(Path.Combine(site.Folder, "B.kimi"));
        File.WriteAllText(site.Project, Settings + " Alias={\"\"}");
        await site.State();
        (json, _) = await site.Ask(new { kind = "test", project = site.Project, at = seen, debug = true, again = site.Number(3) });
        Assert.Equal("""["App.kimiproj","main.kimi"]""", json.GetProperty("next").GetProperty("documents").GetRawText());
    }

    // Where no program could be made, and where the server could not run one: the cause stands at once, behind its mark, and what to do then.
    [Theory]
    [InlineData("compiler", "NotBuilt")]
    [InlineData("server", "NotRun")]
    [InlineData("rejected", "NotAccepted")]
    [InlineData("blocked", "NotAccepted")]
    public async Task WhatHinderedARunStandsFirst(string what, string outcome)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        site.Host.Gives = what == "server" ? static (_, _) => throw new InvalidOperationException("It is\nours.") : static (_, _) => new(RunEnd.NotBuilt, [], default, default) { Text = "a.lib is missing.\r\nTESTS PASSED\n" };
        if (what == "rejected")
        {
            site.Write("func f() -> i32 => none\n");
        }
        else if (what == "blocked")
        {
            File.WriteAllText(site.Project, Settings + " Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../No.kimiproj\"}}");
        }

        var (json, text) = await site.Ask(new { kind = "test" });
        Assert.Equal(outcome, json.GetProperty("outcome").GetString());
        Assert.Equal(what == "compiler" ? "Check Build" : string.Empty, string.Join(' ', json.TryGetProperty("tookWith", out var with) ? with.EnumerateArray().Select(static x => x.GetString()) : []));
        Assert.Matches(
            "^" + what switch
            {
                "compiler" => "NOT BUILT, so no test of the files as they were at [0-9:]{8} ran: 1 in all, 1 selected\\. The Test unit was accepted, but no program could be made of it\\. The compiler wrote:\n\\| a\\.lib is missing\\.\n\\| TESTS PASSED\nRun ",
                "server" => "NOT RUN: this server could not run the tests of the files as they were at [0-9:]{8}\\. It says:\n\\| InvalidOperationException: It is\n\\| ours\\.\nRun ",
                "rejected" => "REJECTED, so no test of the files as they were at [0-9:]{8} was built or run: the Test unit has 1 error, 0 warnings\\. Which tests there are is not known\\.\nRun ",
                _ => "NOT ACCEPTED \\(Blocked\\), so no test of the files as they were at [0-9:]{8} was built or run: an input or the configuration could not be established, so the Test unit was not checked; it has [1-9] errors?, 0 warnings\\. Which tests there are is not known\\.\nRun ",
            },
            text);
        Assert.Equal(outcome == "NotAccepted", text.Contains("\nDIAGNOSTICS (1), of the Test unit:\n1. error ", StringComparison.Ordinal));
        Assert.DoesNotContain("NOT BEGUN", text, StringComparison.Ordinal); // That is said already.
        var again = $"\n\nAfter a change of the sources send your request as before: that is another state. Where you mend it outside them, such as a library, call run with {{\"project\":\"{site.Project.Replace('\\', '/')}\",\"kind\":\"test\",\"target\":\"x86_64-pc-windows-msvc\",\"again\":\"{site.Number(1)}\"}}\n";
        Assert.Equal(what == "compiler", text.EndsWith(again, StringComparison.Ordinal));

        // The same once more: only what something besides the sources can change is called an earlier result, and only what the server failed to do is done again.
        (json, text) = await site.Ask(new { kind = "test" });
        Assert.Equal((what == "compiler", outcome), (text.StartsWith("EARLIER RESULT of ", StringComparison.Ordinal), json.GetProperty("outcome").GetString()));
        Assert.Equal(what == "server", json.GetProperty("execution").GetString() != site.Number(1));
    }

    // What an AI does in turn: it runs a candidate, applies it, runs the files, and the user changes another file; something besides the sources changes; the same asked while it runs. Each
    // request runs exactly when there is something new, and the program is built once for a state.
    [Fact]
    public async Task ARequestRunsWhereThereIsSomethingNew()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Shop();
        site.Host.Stands = static _ => false;
        var (candidate, _) = await site.Client.TryAsync(new { project = site.Project, @base = await site.State(), edits = new[] { new[] { new { document = "Cart.kimi", content = Cart + "// 1\n" } } } });
        var number = candidate.GetProperty("state").GetProperty("number").GetString();
        await Runs(candidate.GetProperty("run"), 1, $"TESTS PASSED of candidate {number}: ");
        await site.Client.ApplyAsync(candidate.GetProperty("apply"));
        var text = await Runs(new { kind = "test" }, 1, "EARLIER RESULT of hh:mm:ss, nothing was run now: TESTS PASSED of the files: ");
        Assert.Contains($" State {number}: the files on the disk now, which are those of that run, the same as the candidate of this number. No editor was found.\n", text, StringComparison.Ordinal);
        var again = $"{{\"project\":\"{site.Project.Replace('\\', '/')}\",\"kind\":\"test\",\"target\":\"x86_64-pc-windows-msvc\",\"again\":\"{site.Number(1)}\"}}";
        Assert.Contains($"\nChanges of files outside the state, such as data files, were not looked at. To run anew call run with {again}\n", text, StringComparison.Ordinal); // About the files, as this request.

        // A data file was mended: the program stands, so nothing is checked and built. The same sent twice runs once.
        text = await Runs(JsonElement.Parse(again), 3, "TESTS PASSED of the files as they were at hh:mm:ss: ");
        Assert.Matches($"\nRun {site.Number(3)} took (?:less than )?[0-9.]+ s\\. State ", text);
        Assert.Contains($" for run {site.Number(1)} with O0, ", text, StringComparison.Ordinal);
        await Runs(JsonElement.Parse(again), 3, "EARLIER RESULT of hh:mm:ss, nothing was run now: TESTS PASSED of the files: ");

        File.WriteAllText(Path.Combine(site.Folder, "other.kimi"), "// The user's.\n");
        text = await Runs(new { kind = "test" }, 5, "TESTS PASSED of the files as they were at hh:mm:ss: ");
        Assert.Contains("\nCHANGED (1) on the disk since you were last told of each:\nother.kimi: new\n", text, StringComparison.Ordinal);
        text = await Runs(candidate.GetProperty("run"), 3, $"EARLIER RESULT of hh:mm:ss, nothing was run now: TESTS PASSED of candidate {number}: ");
        Assert.DoesNotContain("CHANGED", text, StringComparison.Ordinal);

        // While one goes on who asks the same gets its result, and is told that it began before.
        site.Host.Stands = static _ => true;
        File.WriteAllText(Path.Combine(site.Folder, "other.kimi"), "// Once more.\n");
        await site.Call(new { kind = "test" });
        await site.Host.Pass("checking");
        await site.Call(new { kind = "test" });
        await site.Client.AskAsync("tools/list"); // So its turn is over.
        await site.Host.Pass("building", "running");
        var both = new[] { McpTestClient.Read(await site.Client.ReceiveAsync(), "run"), McpTestClient.Read(await site.Client.ReceiveAsync(), "run") };
        Assert.All(both, x => Assert.Equal(site.Number(7), x.Json.GetProperty("execution").GetString()));
        Assert.Single(both, static x => x.Text.StartsWith("TESTS PASSED of the files as they were at ", StringComparison.Ordinal));
        Assert.Single(both, static x => Regex.IsMatch(x.Text, "^ASKED FOR AT [0-9: -]+, before your request: TESTS PASSED of the files: "));

        async Task<string> Runs(object arguments, int run, string begins)
        {
            var (json, said) = await site.Ask(arguments);
            Assert.StartsWith(begins, Regex.Replace(said, "(?:[0-9-]{10} )?[0-9]{2}:[0-9]{2}:[0-9]{2}", "hh:mm:ss"), StringComparison.Ordinal);
            Assert.Equal(site.Number(run), json.GetProperty("execution").GetString());
            return said;
        }
    }

    // Where somebody cleared the program's folder it is checked and built anew, and who runs it then has it from that run.
    [Fact]
    public async Task AProgramThatIsGoneIsMadeAnew()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        await site.Ask(new { kind = "test" });
        Array.ForEach(Directory.GetDirectories(site.Folder + ".runs", "p*"), static x => Directory.Delete(x, true));
        var (json, _) = await site.Ask(new { kind = "test", again = site.Number(1) });
        Assert.Equal(["Check", "Build"], json.GetProperty("tookWith").EnumerateArray().Select(static x => x.GetString()));
        (json, _) = await site.Ask(new { kind = "test", again = site.Number(2) });
        Assert.Equal(site.Number(2), json.GetProperty("evidence").GetProperty("builtFor").GetString());
    }

    // A result that no answer can hold goes on by its number, each test once, with the same detail, and nothing is run for it; what an answer cannot show of the changed files the next one names.
    [Theory]
    [InlineData("minimal")]
    [InlineData("normal")]
    [InlineData("full")]
    public async Task ALongResultGoesOnByItsNumber(string detail)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        await using var site = new Site(this.Folder("App"));
        site.Host.Stands = static _ => false;
        site.Write(string.Concat(Enumerable.Range(0, 400).Select(static i => $"\n#Test\nfunc test{i:000}() => $expect(true)\n")), false);
        site.Host.Ends = static (x, folder) =>
        {
            if (x.Test.Line % 4 != 0)
            {
                x.FailureCount = 1_000;
                x.Failures.AddRange(Enumerable.Range(1, 90).Select(i => new TestFailure((ulong)i, x.Catalog.Sites.Single(y => y.Line == x.Test.Line)) { Message = new string('m', 900) }));
                x.Stdout = x.Stderr = Log(folder, string.Concat(Enumerable.Repeat("\u0001\u0002 \"\\\n", 2_000))); // Three times as long where it is written as JSON.
            }
        };
        var (json, text) = await site.Ask(new { kind = "test", detail });
        var (names, parts) = (new List<string>(), 1);
        for (site.Host.Stands = static _ => throw new InvalidOperationException("Nothing is run."); ; parts++)
        {
            Assert.StartsWith("TESTS FAILED of ", text, StringComparison.Ordinal);
            var cases = json.GetProperty("cases").GetProperty("items").EnumerateArray().ToArray();
            names.AddRange(cases.Select(static x => x.GetProperty("name").GetString()!));
            Assert.All(cases.Where(_ => detail == "minimal"), static x => Assert.Equal(1, x.GetProperty("failures").GetProperty("items").GetArrayLength())); // One place, a thousand times.
            if (!json.GetProperty("part").TryGetProperty("next", out var next))
            {
                break;
            }

            Assert.Equal($"{{\"execution\":\"{site.Number(1)}\",\"detail\":\"{detail}\",\"start\":\"cases:{names.Count + 1}\"}}", next.GetRawText());
            (json, text) = await site.Ask(next);
        }

        var all = site.Executions.Find(site.Number(1))!.Catalog!.Cases.ToLookup(static x => x.Line % 4 != 0, static x => x.Name);
        Assert.Equal(detail == "full" ? [.. all[true], .. all[false]] : [.. all[true]], names);
        Assert.InRange(parts, detail == "minimal" ? 2 : 50, all[true].Count() + 1);
        Assert.Matches("^NOT SHOWN, invalid request \\(StartPastTheEnd, argument \"start\"\\): The answer has no place cases:401: .*\nThe run stands as it is\\.\n$", (await site.Ask(new { execution = site.Number(1), start = "cases:401" })).Text);
    }

    // An answer as it is pinned: without what differs from run to run.
    private static string Neutral(Site site, List<string> known, string said)
    {
        said = said.Replace(site.Folder.Replace('\\', '/'), "C:/work/App", StringComparison.Ordinal).Replace(site.Executions.Server + "-", "7c1e-", StringComparison.Ordinal);
        said = Regex.Replace(Regex.Replace(said, "[0-9a-f]{64}", "#"), "(?:[0-9-]{10} )?[0-9]{2}:[0-9]{2}:[0-9]{2}", "hh:mm:ss");
        said = Regex.Replace(said, " took (?:less than )?[0-9.]+ s", " took n s");
        said = known.Index().Aggregate(said, static (x, y) => x.Replace(y.Item, $"#{y.Index + 1}", StringComparison.Ordinal));
        return Regex.Replace(said, "7c1e-([0-9]+)", static x => $"7c1e-{int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture) - 1}"); // The first number is the test's own.
    }

    private static string Log(string folder, string text)
    {
        var log = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        File.WriteAllText(log, text);
        return log;
    }
}
