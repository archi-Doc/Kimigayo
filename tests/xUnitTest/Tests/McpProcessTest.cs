// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 23.4 at the process boundary: `kimi csp --Mcp`, as an AI client starts it, says of a project what `kimi check --Format json`, run beside it over the same
// folder, says, and of its tests what the preparation of `kimi test` says; standard output carries the protocol alone, and the end of the input ends the process with 0.
public sealed partial class McpProcessTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-mcp-process-" + Guid.NewGuid().ToString("N"));

    public McpProcessTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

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
                await server.StandardInput.WriteLineAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{++lines},\"method\":\"tools/call\",\"params\":{{{McpTestClient.Meta},\"name\":\"try\",\"arguments\":{arguments}}}}}");
                await server.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
                var response = JsonElement.Parse((await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken))!);
                Assert.Equal(lines, response.GetProperty("id").GetInt32());
                var (answer, _) = McpTestClient.Read(response);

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
            WorkingDirectory = this.directory,
        })!;
}
