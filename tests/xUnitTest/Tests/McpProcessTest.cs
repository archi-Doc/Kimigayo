// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace XunitTest;

// SPEC 23.4 at the process boundary: `kimi csp --Mcp`, as an AI client starts it, says of a project what `kimi check --Format json`, run beside it over the same
// folder, says; standard output carries the protocol alone, and the end of the input ends the process with 0.
public sealed class McpProcessTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-mcp-process-" + Guid.NewGuid().ToString("N"));

    public McpProcessTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    [Fact]
    public async Task TheProcessSaysWhatKimiCheckSays()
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
        foreach (var (name, settings, main, _, _) in folders)
        {
            Directory.CreateDirectory(Path.Combine(this.directory, name));
            File.WriteAllText(Path.Combine(this.directory, name, name + ".kimiproj"), $"OutputKind=\"Library\" Targets={{\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}} TestSources={{\"t.kimi\"}} {settings}");
            File.WriteAllText(Path.Combine(this.directory, name, "main.kimi"), main);
            File.WriteAllText(Path.Combine(this.directory, name, "t.kimi"), "#Test\nfunc works()\n    $expect(G.one() == 1)\n");
        }

        using var server = this.Start("csp", "--Mcp");
        var error = server.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var lines = 0;
        foreach (var (name, _, _, product, tests) in folders)
        {
            foreach (var debug in new[] { false, true })
            {
                var arguments = JsonSerializer.Serialize(new { project = name, target = "x86_64-unknown-linux-musl", debug });
                await server.StandardInput.WriteLineAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{++lines},\"method\":\"tools/call\",\"params\":{{{McpTestClient.Meta},\"name\":\"try\",\"arguments\":{arguments}}}}}");
                await server.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
                var response = JsonElement.Parse((await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken))!);
                Assert.Equal(lines, response.GetProperty("id").GetInt32());
                var (answer, _) = McpTestClient.Read(response);

                using var check = this.Start("check", name, "--Format", "json", "--Target", "x86_64-unknown-linux-musl", "--Debug", debug ? "true" : "false");
                check.StandardInput.Close();
                var checkError = check.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
                var document = JsonElement.Parse(await check.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken));
                await check.WaitForExitAsync(TestContext.Current.CancellationToken);
                await checkError;
                McpAgainstCheck.AssertSame(answer, document);
                var holds = !(debug && name == "Setting");
                Assert.Equal((product && holds, product && holds ? 0 : 1), (document.GetProperty("accepted").GetBoolean(), check.ExitCode));
                Assert.Equal(tests && holds, answer.GetProperty("accepted").GetBoolean());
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
