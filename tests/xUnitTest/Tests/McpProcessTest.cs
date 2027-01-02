// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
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
