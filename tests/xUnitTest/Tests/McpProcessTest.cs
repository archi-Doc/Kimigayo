// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 23.4 at the process boundary: `kimi csp --Mcp`, as an AI client starts it, says of a project what `kimi check --Format json`, run beside it over the same
// folder, says, and of its tests what the preparation of `kimi test` says; standard output carries the protocol alone, and the end of the input ends the process with 0.
public sealed partial class McpProcessTest : IDisposable
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-mcp-process-" + Guid.NewGuid().ToString("N"));

    public McpProcessTest() => Directory.CreateDirectory(this.directory);

    // Under load a process's own folder is still held a moment behind its exit, by none that could be named: the next try has it.
    public void Dispose()
    {
        for (var tries = 1; Directory.Exists(this.directory); tries++)
        {
            try
            {
                Directory.Delete(this.directory, true);
            }
            catch (IOException) when (tries < 100)
            {
                Thread.Sleep(10);
            }
        }
    }

    [Fact]
    public async Task TheProcessSaysWhatTheCommandsSay()
    {
        const string valid = "public group G\n    public func one() -> i32 => 1\n";
        var folders = new (string Name, string Settings, string Main, bool Product, bool Tests)[]
        {
            ("Valid", string.Empty, valid, true, true),
            ("Binding", string.Empty, valid + "func two() -> i32 => none\n", false, false),
            ("Borrow", string.Empty, valid + "func f()\n    var total = 1\n    let read = total@ref\n    total = 2\n    let again = read@copy\n    _ = again\n", false, false),
            ("Test", string.Empty, "public group G\n    public func one() -> bool => true\n", true, false),
            ("Setting", string.Empty, valid + "#if debug\n    func two() -> i32 => none\n", true, true),
            ("Blocked", "Alias={\"\"}", valid, false, false),
        };
        foreach (var (name, members, main, _, _) in folders)
        {
            Directory.CreateDirectory(Path.Combine(this.directory, name));
            File.WriteAllText(Path.Combine(this.directory, name, name + ".kimiproj"), $"OutputKind=\"Library\" Targets={{\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}} TestSources={{\"t.kimi\"}} {members}");
            File.WriteAllText(Path.Combine(this.directory, name, "main.kimi"), main);
            File.WriteAllText(Path.Combine(this.directory, name, "t.kimi"), "#Test\nfunc works()\n    $expect(G.one() == 1)\n");
        }

        using var server = this.Start("csp", "--Mcp");
        var error = server.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var lines = 0;
        foreach (var (name, _, _, product, tests) in folders)
        {
            bool[] settings = name == "Setting" ? [false, true] : [false];
            foreach (var debug in settings)
            {
                var arguments = JsonSerializer.Serialize(new { project = name, target = "x86_64-unknown-linux-musl", debug });
                var answer = await Try(server, ++lines, arguments);

                var holds = !(debug && name == "Setting");
                var (exit, output, _) = await this.Run("check", name, "--Format", "json", "--Target", "x86_64-unknown-linux-musl", "--Debug", debug ? "true" : "false");
                var document = JsonElement.Parse(output);
                McpAgainstCheck.AssertSame(answer, document);
                Assert.Equal((product && holds, product && holds ? 0 : 1), (document.GetProperty("accepted").GetBoolean(), exit));

                // The other command writes its records as text: message, code and place.
                var (tested, listing, records) = await this.Run("test", name, "--list", "--Target", "x86_64-unknown-linux-musl", "--Debug", debug ? "true" : "false");
                Assert.Equal(tests && holds ? 0 : 2, tested);
                Assert.Equal(tests && holds, answer.GetProperty("accepted").GetBoolean());
                if (name != "Blocked")
                {
                    Assert.Equal(tests && holds, answer.GetProperty("units")[1].GetProperty("accepted").GetBoolean());
                    Assert.Equal(
                        answer.GetProperty("diagnostics").GetProperty("items").EnumerateArray().Where(static x => x.GetProperty("units").EnumerateArray().Any(static y => y.GetString() == "Test"))
                            .Select(x => $"{x.GetProperty("message")} : {x.GetProperty("code")} --> {x.GetProperty("at").GetProperty("file")}:{x.GetProperty("at").GetProperty("line")}:{x.GetProperty("at").GetProperty("character")}").Order(StringComparer.Ordinal),
                        Records().Matches((listing + records).ReplaceLineEndings("\n")).Select(static x => $"{x.Groups[1].Value} --> {x.Groups[2].Value.Replace('\\', '/')}").Order(StringComparer.Ordinal));
                }
            }
        }

        server.StandardInput.Close();
        Assert.Empty(await server.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken));
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal(0, server.ExitCode);
        Assert.Empty(await error);
    }

    // SPEC 23.5: a candidate of the process, of which no file is written, is what `kimi check` says once somebody writes it.
    [Fact]
    public async Task TheProcessSaysOfACandidateWhatTheCommandSaysOfTheFiles()
    {
        const string main = "public group G\r\n    public func one() -> i32 => 1\r\n";
        Directory.CreateDirectory(Path.Combine(this.directory, "App"));
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}");
        File.WriteAllText(Path.Combine(this.directory, "App", "main.kimi"), main);
        using var server = this.Start("csp", "--Mcp");
        var state = (await Try(server, 1, "{\"project\":\"App\"}")).GetProperty("state").GetProperty("number").GetString();
        var edits = new object[][] { [new { document = "main.kimi", quote = "one() -> i32 => 1\n", @new = "one() -> i32 => none\n" }, new { document = "New.kimi", create = "func f()\n    let s = \"語\"\n    let t = s\n    _ = t@move\n" }] };
        var answer = await Try(server, 2, JsonSerializer.Serialize(new { project = "App", @base = state, edits }));
        Assert.Equal(main, File.ReadAllText(Path.Combine(this.directory, "App", "main.kimi")));
        Assert.Equal(["App.kimiproj", "main.kimi"], Directory.GetFiles(Path.Combine(this.directory, "App")).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal));

        File.WriteAllText(Path.Combine(this.directory, "App", "main.kimi"), main.Replace("=> 1", "=> none", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(this.directory, "App", "New.kimi"), "func f()\n    let s = \"語\"\n    let t = s\n    _ = t@move\n");
        var (exit, output, _) = await this.Run("check", "App", "--Format", "json");
        Assert.Equal(1, exit);
        McpAgainstCheck.AssertSame(answer, JsonElement.Parse(output));
        Assert.Equal(2, answer.GetProperty("errors").GetInt32());
        var written = await Try(server, 3, JsonSerializer.Serialize(new { project = "App", @from = state }));
        Assert.Equal(answer.GetProperty("state").GetProperty("number").GetString(), written.GetProperty("state").GetProperty("number").GetString());
        Assert.Equal((answer.GetProperty("difference").GetRawText(), 2), (written.GetProperty("difference").GetRawText(), written.GetProperty("difference").GetProperty("units")[0].GetProperty("new").GetInt32()));
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
    }

    // SPEC 23.5: the process shows what a project declares, letters of every kind as they are written, and the name that it gives is taken by an edit.
    [Fact]
    public async Task TheProcessShowsWhatAProjectDeclares()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "App"));
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}");
        File.WriteAllText(Path.Combine(this.directory, "App", "語.kimi"), "public group 辞書\n    /// 語の数。\n    public func 数() -> i32 => 1\n");
        using var server = this.Start("csp", "--Mcp");
        var answer = await Call(server, 1, "look", "{\"project\":\"App\",\"place\":{\"declaration\":\"辞書\"}}");
        var entry = answer.GetProperty("outline").GetProperty("items")[1];
        Assert.Equal(("語.kimi", "辞書.数", "語の数。", "public func 数() -> i32"), (entry.GetProperty("file").GetString(), entry.GetProperty("declaration").GetString(), entry.GetProperty("comment").GetString(), entry.GetProperty("signature").GetString()));
        var edits = new[] { new[] { new { declaration = entry.GetProperty("declaration").GetString(), part = "signature", @new = "public func 数() -> i64" } } };
        var tried = await Try(server, 2, JsonSerializer.Serialize(new { project = "App", @base = answer.GetProperty("state").GetProperty("number").GetString(), edits }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.True(tried.GetProperty("accepted").GetBoolean());
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
    }

    // The process lists the tests that `kimi test --list` lists: the same names in the same order, with their places; and the CaseId that it shows is that one's.
    [Fact]
    public async Task TheProcessListsTheTestsThatTheCommandLists()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "App", "tests"));
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"} TestSources={\"tests/a.kimi\" \"tests/b.kimi\"}");
        File.WriteAllText(Path.Combine(this.directory, "App", "main.kimi"), "#Test\nfunc last() => $expect(true)\n");
        File.WriteAllText(Path.Combine(this.directory, "App", "tests", "a.kimi"), "group Of\n    #Test\n    func two() => $expect(true)\n\n    #Test\n    func twoMore() => $expect(true)\n\n#Test\nfunc same() => $expect(true)\n");
        File.WriteAllText(Path.Combine(this.directory, "App", "tests", "b.kimi"), "#Test\nfunc same() => $expect(true)\n");
        using var server = this.Start("csp", "--Mcp");
        var shown = (await Call(server, 1, "look", "{\"project\":\"App\",\"want\":\"tests\"}")).GetProperty("tests").GetProperty("items").EnumerateArray().ToArray();
        var (exit, output, _) = await this.Run("test", "App", "--list", "--Format", "json");
        Assert.Equal(0, exit);
        var listed = JsonElement.Parse(output).GetProperty("cases").EnumerateArray().ToArray();
        Assert.Equal(5, listed.Length);
        Assert.Equal(listed.Select(static x => $"{x.GetProperty("name")} {x.GetProperty("file")} {x.GetProperty("line")}"), shown.Select(static x => $"{x.GetProperty("name")} {x.GetProperty("file")} {x.GetProperty("line")}"));
        Assert.Equal(listed.Where(static x => x.GetProperty("name").GetString() is "Of.two" or "same").Select(static x => x.GetProperty("caseId").GetString()), shown.Where(static x => x.TryGetProperty("caseId", out _)).Select(static x => x.GetProperty("caseId").GetString()));
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
    }

    // Settled design 6.7: what changed while the project file was broken, of which no state speaks then, is told once it is mended.
    [Fact]
    public async Task TheProcessTellsWhatChangedBehindABrokenProjectFile()
    {
        const string settings = "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}";
        Directory.CreateDirectory(Path.Combine(this.directory, "App"));
        Write("App.kimiproj", settings);
        Write("main.kimi", "func one() -> i32 => 1\n");
        using var server = this.Start("csp", "--Mcp");
        Assert.False((await Try(server, 1, "{\"project\":\"App\"}")).TryGetProperty("changed", out _));
        Write("App.kimiproj", settings + " OutputKind=");
        Write("main.kimi", "func one() -> i32 => 2\n");
        Assert.Equal(["App.kimiproj"], await Changed(2));
        Assert.Empty(await Changed(3));
        Write("App.kimiproj", settings);
        Assert.Equal(["App.kimiproj", "main.kimi"], await Changed(4));
        Assert.Empty(await Changed(5));
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);

        void Write(string file, string text) => File.WriteAllText(Path.Combine(this.directory, "App", file), text);

        async Task<string?[]> Changed(int id) => [.. (await Try(server, id, "{\"project\":\"App\"}")).GetProperty("changed").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString())];
    }

    // SPEC 23.5, 23.2.3: the process writes a candidate to the files, which `kimi check` then says of them what `try` said; and where its input ends while it writes, it ends with 0 behind the last one.
    [Fact]
    public async Task TheProcessWritesWhatItBegan()
    {
        const int count = 200;
        Directory.CreateDirectory(Path.Combine(this.directory, "App"));
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}");
        string[] files = [.. Enumerable.Range(0, count).Select(i => Path.Combine(this.directory, "App", $"f{i:000}.kimi"))];
        Array.ForEach(files, static x => File.WriteAllText(x, "// 0\n"));
        using var server = this.Start("csp", "--Mcp");
        var state = (await Try(server, 1, "{\"project\":\"App\"}")).GetProperty("state").GetProperty("number").GetString();
        var first = await Try(server, 2, JsonSerializer.Serialize(new { project = "App", @base = state, edits = new[] { new[] { new { document = "f000.kimi", content = "func one() -> i32 => none\n" } } } }));
        var applied = await Call(server, 3, "apply", first.GetProperty("apply").GetRawText());
        Assert.StartsWith("APPLIED: 1 document written. The files are candidate ", applied.GetProperty("message").GetString(), StringComparison.Ordinal);
        var (exit, output, _) = await this.Run("check", "App", "--Format", "json");
        Assert.Equal(1, exit);
        McpAgainstCheck.AssertSame(first, JsonElement.Parse(output));

        state = first.GetProperty("state").GetProperty("number").GetString();
        var all = await Try(server, 4, JsonSerializer.Serialize(new { project = "App", @base = state, edits = new[] { files.Select(static x => new { document = Path.GetFileName(x), content = "// 1\n" }) } }));
        await Send(server, 5, "apply", JsonSerializer.Serialize(new { project = "App", from = state, candidate = all.GetProperty("state").GetProperty("number").GetString(), documents = new { write = files.Select(static x => Path.GetFileName(x)), delete = Array.Empty<string>() }, answer = 4 }));
        await Task.WhenAny(Written(), Task.Delay(LspTestClient.Patience, TestContext.Current.CancellationToken));
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal((0, count), (server.ExitCode, files.Count(static x => File.ReadAllText(x) == "// 1\n")));
        Assert.Equal(count + 1, Directory.GetFiles(Path.Combine(this.directory, "App")).Length);

        // Until the first one is written; it is kept from everybody while it is.
        async Task Written()
        {
            while (new FileInfo(files[0]).Length > 10)
            {
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }
    }

    // SPEC 23.5 with the real toolchain: the files and a candidate that is in no file, with each value as the program itself writes it; one test alone, and all anew, by the program that is there; a
    // library that is missing.
    [Fact]
    public async Task TheProcessRunsTheTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The programs of this machine's target are built and run.");
        const string cart = "public group Cart\n    public func total(a: i32, b: i32) -> i32 => a - b\n";
        const string tests = """
            group CartTests
                #Test
                func adds() => $expect(Cart.total(1, 2) == 3)

                #Test
                func keeps() => $expect(true)

                #Test
                func values()
                    let sum: f64 = 0.1 + 0.2
                    let small: f32 = 0.00001234
                    let large: f64 = 1e300
                    let count: u64 = 18446744073709551615
                    let least: i8 = -128
                    Console.writeLine("\(sum) \(small) \(large) \(count) \(least) \(false)")
                    $expect(sum == 0.3)
                    $expect(small == 1.0)
                    $expect(large == 1.0)
                    $expect(count == 1)
                    $expect(least == 1)
                    $expect(false == true)
            """;
        this.WriteApp(cart, tests);
        using var server = this.Start("csp", "--Mcp");
        var files = await Call(server, 1, "run", "{\"project\":\"App\",\"kind\":\"test\"}");
        Assert.Equal("Failed 3 3 3 1", Counted(files));
        var cases = files.GetProperty("cases").GetProperty("items");
        Assert.Equal(["CartTests.adds", "CartTests.values"], cases.EnumerateArray().Select(static x => x.GetProperty("name").GetString()));
        Assert.Equal(("-1", "3"), (Failures(cases[0])[0].GetProperty("left").GetString(), Failures(cases[0])[0].GetProperty("right").GetString()));
        Assert.Equal(cases[1].GetProperty("stdout").GetProperty("text").GetString(), string.Join(' ', Failures(cases[1]).Select(static x => x.GetProperty("left").GetString())) + "\n");

        var edits = new[] { new[] { new { document = "main.kimi", quote = "a - b", @new = "a + b" } } };
        var tried = await Try(server, 2, JsonSerializer.Serialize(new { project = "App", @base = files.GetProperty("state").GetProperty("number").GetString(), edits }));
        var candidate = await Call(server, 3, "run", tried.GetProperty("run").GetRawText());
        Assert.Equal("Failed 3 3 3 2", Counted(candidate));
        Assert.Equal(cart, File.ReadAllText(Path.Combine(this.directory, "App", "main.kimi")));
        Assert.Equal(["App.kimiproj", "main.kimi", "tests.kimi"], Directory.GetFileSystemEntries(Path.Combine(this.directory, "App")).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)); // Nothing of a build is in the project.
        var number = candidate.GetProperty("execution").GetString();

        // Neither needs a check or a build.
        var one = await Call(server, 4, "run", tried.GetProperty("run").GetRawText()[..^1] + ",\"filter\":\"CartTests.adds\"}");
        var anew = await Call(server, 5, "run", tried.GetProperty("run").GetRawText()[..^1] + $",\"again\":\"{number}\"}}");
        Assert.Equal(("Passed 3 1 1 1", "Failed 3 3 3 2"), (Counted(one), Counted(anew)));
        Assert.All(new[] { one, anew }, x => Assert.Equal((number, false), (x.GetProperty("evidence").GetProperty("builtFor").GetString(), x.TryGetProperty("tookWith", out _))));
        Assert.Equal(3, new[] { candidate, one, anew }.Select(static x => x.GetProperty("execution").GetString()).Distinct().Count());

        this.WriteApp("group Native\n    #LibraryImport(\"observer\", \"observer_notify\")\n    public unsafe func notify(size: u32) -> u32\n", "#Test\nfunc asks()\n    unsafe => $expect(Native.notify(1) == 1)\n", " NativeLibraries={\"x86_64-pc-windows-msvc\"={observer={Kind=\"import\" Input=\"observer.lib\"}}}");
        var missing = await Call(server, 6, "run", "{\"project\":\"App\",\"kind\":\"test\"}");
        Assert.Equal("NotBuilt", missing.GetProperty("outcome").GetString());
        Assert.Contains("observer.lib", missing.GetProperty("reason").GetString(), StringComparison.Ordinal);
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal(0, server.ExitCode);

        static string Counted(JsonElement x) => x.GetProperty("counts") is var counts ? $"{x.GetProperty("outcome")} {counts.GetProperty("all")} {counts.GetProperty("selected")} {counts.GetProperty("endedThemselves")} {counts.GetProperty("passed")}" : string.Empty;

        static JsonElement[] Failures(JsonElement x) => [.. x.GetProperty("failures").GetProperty("items").EnumerateArray()];
    }

    // A test without an end goes on until somebody stops it, and its process with it. Where the server itself is killed the system ends what it ran, and the next server knows nothing of the run; where its input ends it ends what it runs itself, and then with 0.
    [Fact]
    public async Task ATestWithoutAnEndIsStopped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The programs of this machine's target are built and run.");
        this.WriteApp(string.Empty, "#Test\nfunc quick() => $expect(true)\n\n#Test\nfunc turns()\n    loop => ()\n");
        string number;
        using (var server = this.Start("csp", "--Mcp"))
        {
            var quick = await Call(server, 1, "run", "{\"project\":\"App\",\"kind\":\"test\",\"filter\":\"quick\"}");
            Assert.Equal("Passed", quick.GetProperty("outcome").GetString());
            var (first, name) = (quick.GetProperty("execution").GetString()!, quick.GetProperty("evidence").GetProperty("executable").GetString()!);
            number = first[..^1] + "2";
            await Send(server, 2, "run", "{\"project\":\"App\",\"kind\":\"test\",\"filter\":\"turns\"}");
            using (var program = await Runs(name))
            {
                await Send(server, 3, "run", $"{{\"execution\":\"{number}\",\"stop\":true}}");
                for (var i = 0; i < 2; i++)
                {
                    var stopped = McpTestClient.Read(JsonElement.Parse((await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken))!), "run").Json;
                    Assert.Equal(("Stopped", "Stopped"), (stopped.GetProperty("outcome").GetString(), stopped.GetProperty("cases").GetProperty("items")[0].GetProperty("end").GetString()));
                }

                await program.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
            }

            number = first[..^1] + "3";
            await Send(server, 4, "run", $"{{\"project\":\"App\",\"kind\":\"test\",\"filter\":\"turns\",\"again\":\"{first[..^1]}2\"}}");
            using (var program = await Runs(name))
            {
                server.Kill();
                await program.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
            }

            await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        }

        using var next = this.Start("csp", "--Mcp");
        var unknown = await Call(next, 1, "run", $"{{\"execution\":\"{number}\"}}");
        Assert.Equal("OutcomeUnknown", unknown.GetProperty("failure").GetString());
        var built = await Call(next, 2, "run", "{\"project\":\"App\",\"kind\":\"test\",\"filter\":\"quick\"}");
        await Send(next, 3, "run", "{\"project\":\"App\",\"kind\":\"test\",\"filter\":\"turns\"}");
        using var last = await Runs(built.GetProperty("evidence").GetProperty("executable").GetString()!);
        next.StandardInput.Close();
        await last.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        await next.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal(0, next.ExitCode);
    }

    // The program of a project, with the real toolchain: built alone for either target, then started by the file that the answer names; a candidate's, which aborts behind what it writes; one without an
    // end, which its limit ends, then a stop, then the end of the server: no process of it is left.
    [Fact]
    public async Task TheProcessRunsTheProgram()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The programs of this machine's target are built and run.");
        this.WriteApp("Console.writeLine(\"りんご 120\")\n", string.Empty);
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Application\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}");
        using var server = this.Start("csp", "--Mcp");
        foreach (var (id, target, begins) in new[] { (1, "x86_64-unknown-linux-musl", "\u007fE"), (2, "x86_64-pc-windows-msvc", "MZ") })
        {
            var built = await Call(server, id, "run", $"{{\"project\":\"App\",\"kind\":\"build\",\"target\":\"{target}\"}}");
            var (file, bytes) = (built.GetProperty("executable"), File.ReadAllBytes(built.GetProperty("executable").GetProperty("path").GetString()!));
            Assert.Equal(("Built", bytes.Length, begins), (built.GetProperty("outcome").GetString(), file.GetProperty("bytes").GetInt32(), Encoding.Latin1.GetString(bytes[..2])));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), built.GetProperty("evidence").GetProperty("executable").GetString());
        }

        var ran = await Call(server, 3, "run", "{\"project\":\"App\",\"kind\":\"program\"}");
        Assert.Equal(("Ended", 0, "りんご 120\n"), (ran.GetProperty("outcome").GetString(), ran.GetProperty("exitCode").GetInt32(), ran.GetProperty("stdout").GetProperty("text").GetString()));
        Assert.Equal(ran.GetProperty("execution").GetString()![..^1] + "2", ran.GetProperty("evidence").GetProperty("builtFor").GetString());
        Assert.Equal(["App.kimiproj", "main.kimi", "tests.kimi"], Directory.GetFileSystemEntries(Path.Combine(this.directory, "App")).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal));

        var edits = new[] { new[] { new { document = "main.kimi", content = "Console.writeLine(\"before\")\n$abort(\"ended\")\n" } } };
        var tried = await Try(server, 4, JsonSerializer.Serialize(new { project = "App", @base = ran.GetProperty("state").GetProperty("number").GetString(), edits }));
        var aborted = await Call(server, 5, "run", tried.GetProperty("run").GetRawText());
        Assert.Equal(("Ended", 1, "before\n", "main.kimi:2:1: abort KIMI_E_ABORT: ended\n"), (aborted.GetProperty("outcome").GetString(), aborted.GetProperty("exitCode").GetInt32(), aborted.GetProperty("stdout").GetProperty("text").GetString(), aborted.GetProperty("stderr").GetProperty("text").GetString()));

        File.WriteAllText(Path.Combine(this.directory, "App", "main.kimi"), "loop => ()\n");
        var limited = await Call(server, 6, "run", "{\"project\":\"App\",\"kind\":\"program\",\"limit\":\"1s\"}");
        var (name, next) = (limited.GetProperty("evidence").GetProperty("executable").GetString()!, limited.GetProperty("execution").GetString()![..^1] + "6");
        Assert.Equal(("TimedOut", "1s", 0), (limited.GetProperty("outcome").GetString(), limited.GetProperty("limit").GetString(), Process.GetProcessesByName(name).Length));
        await Send(server, 7, "run", "{\"project\":\"App\",\"kind\":\"program\",\"limit\":\"10m\"}");
        using (var program = await Runs(name))
        {
            await Send(server, 8, "run", $"{{\"execution\":\"{next}\",\"stop\":true}}");
            for (var i = 0; i < 2; i++)
            {
                var line = await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
                Assert.Equal("Stopped", McpTestClient.Read(JsonElement.Parse(line!), "run").Json.GetProperty("outcome").GetString());
            }

            await program.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        }

        await Send(server, 9, "run", $"{{\"project\":\"App\",\"kind\":\"program\",\"limit\":\"10m\",\"again\":\"{next}\"}}");
        using var last = await Runs(name);
        server.Kill();
        await last.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
    }

    // Settled design 2.5: the process finds the one of an open editor, told of nothing but the project; and behind a kill of that nobody is there, at once.
    [Fact]
    public async Task TheProcessFindsTheOneOfAnEditor()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "App"));
        var file = Path.Combine(this.directory, "App", "main.kimi");
        File.WriteAllText(Path.Combine(this.directory, "App", "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}");
        File.WriteAllText(file, "func one() -> i32 => 1\n");
        using var server = this.Start("csp", "--Mcp");
        using var editor = this.Start("csp");
        try
        {
            var heard = editor.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await Say("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{},\"initializationOptions\":{\"checkQuietPeriodMs\":0}}}");
            await Say("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\",\"params\":{}}");
            await Say($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(file)}\",\"languageId\":\"kimi\",\"version\":1,\"text\":\"func one() -> i32 => none\"}}}}}}");
            var id = 0;
            using var patience = new CancellationTokenSource(LspTestClient.Patience);
            while (await Editor(++id) is var found && found != "{\"found\":true,\"otherwise\":{\"count\":1,\"items\":[{\"file\":\"main.kimi\"}]}}")
            {
                patience.Token.ThrowIfCancellationRequested();
                Assert.True(found == "{\"found\":false}" || found.Contains("notKnown", StringComparison.Ordinal), found); // The name is there behind the editor's first check, and a full machine may keep the answer too long.
            }

            editor.Kill();
            await editor.WaitForExitAsync(TestContext.Current.CancellationToken);
            await heard;
            Assert.Equal("{\"found\":false}", await Editor(++id));
        }
        finally
        {
            if (!editor.HasExited)
            {
                editor.Kill();
            }
        }

        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);

        async Task Say(string message)
        {
            await editor.StandardInput.BaseStream.WriteAsync(LspTestClient.Frame(message), TestContext.Current.CancellationToken);
            await editor.StandardInput.BaseStream.FlushAsync(TestContext.Current.CancellationToken);
        }

        async Task<string> Editor(int call) => (await Try(server, call, "{\"project\":\"App\"}")).GetProperty("state").GetProperty("editor").GetRawText();
    }

    // Who looks by a pipe whether the server works has written all and closed the input before the first answer: each request is answered, in its order. On a full machine a new process
    // may need longer for both than the server's patience; then it is tried again.
    [Fact]
    public async Task WhatAPipeSentIsAnsweredBehindItsEnd()
    {
        int[] answered;
        var tried = Stopwatch.StartNew();
        do
        {
            using var server = this.Start("csp", "--Mcp");
            var error = server.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await server.StandardInput.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n");
            server.StandardInput.Close();
            var answers = (await server.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n');
            await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
            Assert.Equal((0, string.Empty), (server.ExitCode, await error));
            answered = [.. answers[..^1].Select(static x => JsonElement.Parse(x)).Where(static x => x.TryGetProperty("result", out _)).Select(static x => x.GetProperty("id").GetInt32())];
            Assert.Equal(new[] { 1, 2 }.Take(answered.Length), answered);
        }
        while (answered.Length < 2 && tried.Elapsed < LspTestClient.Patience);
        Assert.Equal(2, answered.Length);
    }

    // The option takes no value and no input stands beside it: a wrong word ends the command before anything is served.
    [Theory]
    [InlineData("--Mcp", "true")]
    [InlineData("--Mcp", "--Target", "a")]
    public async Task AWrongWordBesideTheOptionIsAnError(params string[] words)
    {
        using var server = this.Start(["csp", .. words]);
        var output = server.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(await server.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal(1, server.ExitCode);
        Assert.Empty(await output);
    }

    [GeneratedRegex("^(.+ : \\w+_Kd)\\n --> (.+)$", RegexOptions.Multiline)]
    private static partial Regex Records();

    // A program stands in the server's folder by its hash, which is its process's name.
    private static async Task<Process> Runs(string name)
    {
        for (var until = Stopwatch.StartNew(); until.Elapsed < LspTestClient.Patience; await Task.Delay(1, TestContext.Current.CancellationToken))
        {
            if (Process.GetProcessesByName(name) is [var one, ..])
            {
                return one;
            }
        }

        throw new TimeoutException(name);
    }

    private static Task<JsonElement> Try(Process server, int id, string arguments) => Call(server, id, "try", arguments);

    private static async Task Send(Process server, int id, string tool, string arguments)
    {
        await server.StandardInput.WriteLineAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"tools/call\",\"params\":{{{McpTestClient.Meta},\"name\":\"{tool}\",\"arguments\":{arguments}}}}}");
        await server.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> Call(Process server, int id, string tool, string arguments)
    {
        await Send(server, id, tool, arguments);
        var response = JsonElement.Parse((await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken))!);
        Assert.Equal(id, response.GetProperty("id").GetInt32());
        return McpTestClient.Read(response, tool).Json;
    }

    private void WriteApp(string main, string tests, string settings = "")
    {
        var folder = Directory.CreateDirectory(Path.Combine(this.directory, "App")).FullName;
        File.WriteAllText(Path.Combine(folder, "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"tests.kimi\"} Test={RecoveryGrace=\"60s\" Timeout=\"10m\"}" + settings); // A full machine has time to read all that a case told.
        File.WriteAllText(Path.Combine(folder, "main.kimi"), main);
        File.WriteAllText(Path.Combine(folder, "tests.kimi"), tests);
    }

    private async Task<(int Exit, string Output, string Error)> Run(params string[] arguments)
    {
        using var process = this.Start(arguments);
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, output, await error);
    }

    private Process Start(params string[] arguments)
        => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"), arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8, // Else the code page of this process's console, which another process may have set.
            StandardOutputEncoding = Utf8,
            WorkingDirectory = this.directory,
        })!;
}
