// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.4: the AI clients' window as a server of the Model Context Protocol, revisions 2026-07-28 and 2025-11-25: frames, envelope, order, cancellation, end.
public sealed class McpProtocolTest : IDisposable
{
    private const string Lone = "\\u" + "d800"; // An escaped lone surrogate: JSON, and no text.
    private const string Older = "{\"jsonrpc\":\"2.0\",\"id\":\"greeting\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"c\",\"version\":\"1\"}}}";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-mcp-" + Guid.NewGuid().ToString("N"));

    public McpProtocolTest()
    {
        Directory.CreateDirectory(this.directory);
        File.WriteAllText(Path.Combine(this.directory, "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
        File.WriteAllText(Path.Combine(this.directory, "main.kimi"), "func one() -> i32 => 1\n");
    }

    public void Dispose() => Directory.Delete(this.directory, true);

    // Each request names its revision; no greeting comes before one. Every result says that it is whole and by whom it is.
    [Fact]
    public async Task TheNewerRevisionNeedsNoGreeting()
    {
        await using var client = new McpTestClient(this.directory);
        var found = Result(await client.AskAsync("server/discover"));
        Assert.Equal(["2026-07-28"], found.GetProperty("supportedVersions").EnumerateArray().Select(static x => x.GetString()));
        Assert.True(found.GetProperty("capabilities").TryGetProperty("tools", out _));
        Assert.Matches("Call look .* Call try ", found.GetProperty("instructions").GetString());
        AssertCached(found);

        var listed = Result(await client.AskAsync("tools/list"));
        AssertCached(listed);
        AssertTools(listed);
        var called = Result(await client.AskAsync("tools/call", "\"name\":\"try\""));
        Assert.True(called.GetProperty("structuredContent").GetProperty("accepted").GetBoolean());

        Assert.Equal(-32601, Error(await client.AskAsync("ping")).GetProperty("code").GetInt32());
        Assert.Equal(-32601, Error(await client.AskAsync("initialize")).GetProperty("code").GetInt32());

        static JsonElement Result(JsonElement response)
        {
            var result = response.GetProperty("result");
            Assert.Equal("complete", result.GetProperty("resultType").GetString());
            var server = result.GetProperty("_meta").GetProperty("io.modelcontextprotocol/serverInfo");
            Assert.Equal(("kimi", Workspace.Version), (server.GetProperty("name").GetString(), server.GetProperty("version").GetString()));
            return result;
        }

        static void AssertCached(JsonElement result)
        {
            Assert.Equal("public", result.GetProperty("cacheScope").GetString());
            Assert.True(result.GetProperty("ttlMs").GetInt32() > 0);
        }
    }

    // The same tool and the same answer for a client that begins with initialize, whatever version it asks for, without what its revision does not know.
    [Theory]
    [InlineData("2025-11-25")]
    [InlineData("2024-11-05")]
    public async Task TheOlderRevisionBeginsWithInitialize(string version)
    {
        await using var client = new McpTestClient(this.directory, older: true);
        var before = Error(await client.AskAsync("tools/list"));
        Assert.Equal(-32602, before.GetProperty("code").GetInt32());
        Assert.Contains("2026-07-28", before.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("initialize (2025-11-25)", before.GetProperty("message").GetString(), StringComparison.Ordinal);

        await client.SendAsync(Older.Replace("2025-11-25", version, StringComparison.Ordinal), "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        var greeting = await client.ReceiveAsync();
        Assert.Equal("greeting", greeting.GetProperty("id").GetString());
        Assert.Equal(["protocolVersion", "serverInfo", "capabilities", "instructions"], greeting.GetProperty("result").EnumerateObject().Select(static x => x.Name));
        Assert.Equal("2025-11-25", greeting.GetProperty("result").GetProperty("protocolVersion").GetString());

        var listed = (await client.AskAsync("tools/list")).GetProperty("result");
        Assert.Equal(["tools"], listed.EnumerateObject().Select(static x => x.Name));
        AssertTools(listed);
        var called = (await client.AskAsync("tools/call", "\"name\":\"try\"")).GetProperty("result");
        Assert.Equal(["content", "structuredContent", "isError"], called.EnumerateObject().Select(static x => x.Name));
        Assert.Equal(-32601, Error(await client.AskAsync("server/discover")).GetProperty("code").GetInt32());

        // A request that names the newer revision is served by it all the same.
        await client.SendAsync($"{{\"jsonrpc\":\"2.0\",\"id\":70,\"method\":\"server/discover\",\"params\":{{{McpTestClient.Meta}}}}}");
        Assert.Equal("complete", (await client.ReceiveAsync()).GetProperty("result").GetProperty("resultType").GetString());
    }

    [Theory]
    [InlineData("\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2027-01-01\",\"io.modelcontextprotocol/clientCapabilities\":{}}", -32022, "Unsupported protocol version")]
    [InlineData("\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"}", -32602, "clientCapabilities")]
    [InlineData("\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":20260728,\"io.modelcontextprotocol/clientCapabilities\":{}}", -32602, "protocolVersion")]
    [InlineData("\"_meta\":5", -32602, "names no protocol version")]
    [InlineData("", -32602, "names no protocol version")]
    public async Task ARequestThatDoesNotNameTheRevisionRightIsRefused(string members, int code, string message)
    {
        await using var client = new McpTestClient(this.directory, older: true);
        var error = Error(await client.AskAsync("tools/list", members));
        Assert.Equal(code, error.GetProperty("code").GetInt32());
        Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(code == -32022, error.TryGetProperty("data", out var data));
        if (code == -32022)
        {
            Assert.Equal("{\"supported\":[\"2026-07-28\"],\"requested\":\"2027-01-01\"}", data.GetRawText());
        }
    }

    // What is no request of the tool is an error of the protocol; what the tool cannot do is its answer (McpTryTest).
    [Theory]
    [InlineData("tools/call", "\"name\":\"edit\"", -32602, "Unknown tool: edit")]
    [InlineData("tools/call", "", -32602, "needs the name of a tool")]
    [InlineData("tools/call", "\"name\":1", -32602, "needs the name of a tool")]
    [InlineData("tools/call", "\"name\":\"try\",\"arguments\":[]", -32602, "an object")]
    [InlineData("tools/call", "\"name\":\"try\",\"arguments\":null", -32602, "an object")]
    [InlineData("resources/list", "", -32601, "Method not found: resources/list")]
    public async Task AnUnknownToolOrMethodIsAnErrorOfTheProtocol(string method, string members, int code, string message)
    {
        await using var client = new McpTestClient(this.directory);
        var error = Error(await client.AskAsync(method, members));
        Assert.Equal(code, error.GetProperty("code").GetInt32());
        Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    // One message a line; empty lines and CRLF pass. What has no readable id is answered without one, and never with null.
    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",", -32700, null)]
    [InlineData("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]", -32600, null)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}", -32600, null)]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1.5,\"method\":\"ping\"}", -32600, null)]
    [InlineData("{\"id\":7,\"method\":\"ping\"}", -32600, "7")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"a\\u0022b\",\"method\":5}", -32600, "\"a\\\"b\"")]
    public async Task AMalformedFrameIsAnsweredAndTheServerGoesOn(string line, int code, string? id)
    {
        await using var client = new McpTestClient(this.directory);
        await client.SendAsync(string.Empty, " \t\r", line + "\r");
        var response = await client.ReceiveAsync();
        Assert.Equal(code, Error(response).GetProperty("code").GetInt32());
        Assert.Equal(id, response.TryGetProperty("id", out var given) ? given.GetRawText() : null);
        await AssertGoesOn(client);
    }

    // Decided once for the whole message: no reader of it meets a name or a text that is no Unicode, wherever it stands. A request is refused by its id; a
    // notification has no answer.
    [Theory]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"params\":{\"{0}\":1}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"{0}\":1}}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"{0}\",\"io.modelcontextprotocol/clientCapabilities\":{}}}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"params\":{\"_meta\":\"{0}\"}", true)]
    [InlineData("\"id\":7,\"method\":\"ping\",\"params\":{\"{0}\":1}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/call\",\"params\":{META,\"name\":\"{0}\"}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/call\",\"params\":{META,\"{0}\":1,\"name\":\"try\"}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/call\",\"params\":{META,\"name\":\"try\",\"arguments\":{\"{0}\":1}}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/call\",\"params\":{META,\"name\":\"try\",\"arguments\":{\"project\":\"{0}\"}}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/call\",\"params\":{META,\"name\":\"try\",\"arguments\":{\"base\":\"{0}\"}}", true)]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"params\":\"{0}\"", true)]
    [InlineData("\"id\":7,\"method\":\"tools/list\",\"{0}\":1,\"params\":{META}", true)]
    [InlineData("\"id\":7,\"method\":\"{0}\"", true)]
    [InlineData("\"id\":\"{0}\",\"method\":\"tools/list\"", true)]
    [InlineData("\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":\"{0}\"}", false)]
    [InlineData("\"method\":\"notifications/cancelled\",\"params\":{\"{0}\":1,\"requestId\":7}", false)]
    [InlineData("\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":7,\"reason\":\"{0}\"}", false)]
    public async Task ANameOrATextThatIsNoUnicodeIsRefusedWhereverItStands(string members, bool answered)
    {
        await using var client = new McpTestClient(this.directory);
        await client.SendAsync("{\"jsonrpc\":\"2.0\"," + members.Replace("META", McpTestClient.Meta, StringComparison.Ordinal).Replace("{0}", Lone, StringComparison.Ordinal) + "}");
        if (answered)
        {
            Assert.Equal(-32600, Error(await client.ReceiveAsync()).GetProperty("code").GetInt32());
        }

        await AssertGoesOn(client);
    }

    // The answers come in the requests' order, but a ping's, which asks whether the server lives. A request that is cancelled is never answered, whether it is
    // checked or waits, and is remembered in nothing; an unknown, a finished and a malformed cancellation are passed over.
    [Fact]
    public async Task RequestsAreAnsweredInTheirOrderAndACancelledOneNever()
    {
        using var read = new SemaphoreSlim(0);
        var protocol = new McpProtocol(this.directory);
        await using var client = new McpTestClient(
            request =>
            {
                if (request.Id.Number == 1)
                {
                    read.Wait(TestContext.Current.CancellationToken); // Until everything behind it was read.
                }

                return protocol.Answer(request);
            },
            older: true);
        await client.SendAsync(Older);
        await client.ReceiveAsync();
        await client.SendAsync(client.Try(), client.Try(), client.Try(), Cancel("1"), Cancel("2"), Cancel("99"), Cancel("\"1\""), Cancel("{}"), "{\"jsonrpc\":\"2.0\",\"id\":\"p\",\"method\":\"ping\"}", client.Try());
        var ping = await client.ReceiveAsync();
        Assert.Equal(("p", "{}"), (ping.GetProperty("id").GetString(), ping.GetProperty("result").GetRawText()));
        read.Release();
        var third = await client.ReceiveAsync();
        Assert.Equal(3, third.GetProperty("id").GetInt32());
        var fourth = await client.ReceiveAsync();
        Assert.Equal(4, fourth.GetProperty("id").GetInt32());

        // Nothing of the two was remembered, so the third compares with no earlier answer, and the fourth with the third's.
        Assert.False(McpTestClient.Read(third).Json.TryGetProperty("changed", out _));
        Assert.Equal(0, McpTestClient.Read(fourth).Json.GetProperty("changed").GetProperty("count").GetInt32());
        await client.SendAsync(Cancel("4"));
        Assert.True((await client.AskAsync("tools/list")).TryGetProperty("result", out _));

        static string Cancel(string id) => $"{{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{{\"requestId\":{id},\"reason\":\"r\"}}}}";
    }

    // The last word on a request is the gate's: a cancellation that comes before the answer is sent is in time, whatever its work saw of it. What is answered is
    // remembered, and nothing else is; a defect of an answer is told and ends nothing; and the end of the input leaves a request unanswered that runs longer than the server's patience.
    [Fact]
    public async Task ARequestIsEitherAnsweredAndRememberedOrNeither()
    {
        using var entered = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var remembered = new List<long>();
        var stops = new List<CancellationToken>();
        await using var client = new McpTestClient(
            request =>
            {
                stops.Add(request.Stop);
                entered.Release();
                go.Wait(TestContext.Current.CancellationToken);
                return request.Method == "defect" ? throw new InvalidOperationException("broken") : ("{}", () => remembered.Add(request.Id.Number));
            },
            older: true);
        var token = TestContext.Current.CancellationToken;
        await client.SendAsync(client.Request("a"));
        Assert.True(await entered.WaitAsync(LspTestClient.Patience, token));
        await client.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}", client.Request("ping"), client.Request("b"), client.Request("defect"), client.Request("c"));
        Assert.Equal(2, (await client.ReceiveAsync()).GetProperty("id").GetInt32()); // The ping's, so the cancellation was read, too.
        Assert.True(stops[0].IsCancellationRequested);
        go.Release(4);
        Assert.Equal(3, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        var defect = await client.ReceiveAsync();
        Assert.Equal((4, -32603, "Internal error: InvalidOperationException: broken"), (defect.GetProperty("id").GetInt32(), Error(defect).GetProperty("code").GetInt32(), Error(defect).GetProperty("message").GetString()));
        Assert.Equal(5, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal([3, 5], remembered);

        await client.SendAsync(client.Request("d"));
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await entered.WaitAsync(LspTestClient.Patience, token)); // b, the defect, c and d.
        }

        client.EndInput();
        Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, token));
        Assert.True(stops[^1].IsCancellationRequested);
        var more = client.ReceiveAsync();
        go.Release();
        await Task.Delay(300, token);
        Assert.False(more.IsCompleted);
        client.EndOutput();
        await Assert.ThrowsAnyAsync<Exception>(() => more);
    }

    // No client should use the ID of a request that it cancelled again; one that does gets the later request's answer under it, and never the first one's.
    [Fact]
    public async Task AnIdUsedAgainAfterItsCancellationIsTheLaterRequests()
    {
        using var entered = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var remembered = new List<string>();
        await using var client = new McpTestClient(
            request =>
            {
                entered.Release();
                go.Wait(TestContext.Current.CancellationToken);
                return ($"\"{request.Method}\"", () => remembered.Add(request.Method));
            },
            older: true);
        await client.SendAsync("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"first\"}");
        Assert.True(await entered.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        await client.SendAsync(
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":7}}",
            "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"second\"}",
            client.Request("ping"));
        Assert.Equal(1, (await client.ReceiveAsync()).GetProperty("id").GetInt32()); // The ping's, so the two before it were read.
        go.Release(2);
        Assert.Equal("""{"jsonrpc":"2.0","id":7,"result":"second"}""", (await client.ReceiveAsync()).GetRawText());
        Assert.Equal(2, (await client.AskAsync("ping")).GetProperty("id").GetInt32()); // Nothing more came under the ID.
        Assert.Equal(["second"], remembered);
    }

    // JSON has one minus sign, whatever the user's region writes: Swedish has U+2212. Every error code is negative, and an ID may be.
    [Fact]
    public async Task ANumberIsJsonsInEveryRegion()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE"); // Of this test and what it starts alone: the culture goes with the flow of the call.
        Assert.Equal("\u22121", $"{-1}");
        await using var client = new McpTestClient(this.directory);
        await client.SendAsync("{\"jsonrpc\":\"2.0\",\"id\":-7,\"method\":\"resources/list\",\"params\":{" + McpTestClient.Meta + "}}");
        var refused = await client.ReceiveAsync();
        Assert.Equal((-7, -32601), (refused.GetProperty("id").GetInt32(), Error(refused).GetProperty("code").GetInt32()));
        await client.SendAsync("{");
        Assert.Equal(-32700, Error(await client.ReceiveAsync()).GetProperty("code").GetInt32());
        await client.SendAsync(client.Try());
        Assert.True(McpTestClient.Read(await client.ReceiveAsync()).Json.GetProperty("accepted").GetBoolean());
    }

    // An id is a request's own while it is in progress, and wider than 32 bits if the client likes.
    [Fact]
    public async Task AnIdInProgressIsRefused()
    {
        using var go = new SemaphoreSlim(0);
        await using var client = new McpTestClient(Answer);
        var line = client.Request("stand").Replace("\"id\":1,", "\"id\":9007199254740991,", StringComparison.Ordinal);
        await client.SendAsync(line, line); // The first one stands until the second one was read.
        var refused = await client.ReceiveAsync();
        Assert.Equal((9007199254740991, -32600), (refused.GetProperty("id").GetInt64(), Error(refused).GetProperty("code").GetInt32()));
        go.Release(2);
        Assert.Equal(9007199254740991, (await client.ReceiveAsync()).GetProperty("id").GetInt64());
        await client.SendAsync(line);
        Assert.Equal("{}", (await client.ReceiveAsync()).GetProperty("result").GetRawText());

        (string Json, Action? Sent) Answer(McpRequest request)
        {
            go.Wait(TestContext.Current.CancellationToken);
            return ("{}", null);
        }
    }

    // The end of the input is the end of the server, with 0: what was read before is answered first, in its order, and a part of a line is no request.
    [Fact]
    public async Task TheEndOfTheInputEndsTheServer()
    {
        using var output = new MemoryStream();
        await using var client = new McpTestClient(this.directory);
        var requests = string.Concat(Enumerable.Range(1, 20).Select(x => (x % 2 == 0 ? client.Try() : client.Request("tools/list")) + "\n"));
        var ended = new McpServer(output, new McpProtocol(this.directory).Answer) { Patience = LspTestClient.Patience }.Run(new MemoryStream(Encoding.UTF8.GetBytes(requests + client.Try())), TestContext.Current.CancellationToken);
        Assert.Equal(0, await ended.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        var answers = Encoding.UTF8.GetString(output.ToArray()).Split('\n');
        Assert.Equal(Enumerable.Range(1, 20), answers[..^1].Select(static x => JsonElement.Parse(x)).Where(static x => x.TryGetProperty("result", out _)).Select(static x => x.GetProperty("id").GetInt32()));
        Assert.Empty(answers[^1]);
    }

    // An apply that was read is done behind the end of the input, and answered, though it waits for a check. Where the check takes longer than the server's patience neither is
    // answered, and the apply never begins.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnApplyBehindTheEndOfTheInputIsDoneOrNeverBegins(bool inTime)
    {
        using var entered = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        using var seen = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var (protocol, file) = (new McpProtocol(this.directory), Path.Combine(this.directory, "main.kimi"));
        await using var client = new McpTestClient(Answer, beside: x => x.Method == "last" ? new(() => seen.Release(), Task.Delay(Timeout.Infinite, token), static () => "{}") : null, patience: inTime ? LspTestClient.Patience : TimeSpan.Zero, stopBeside: () => seen.Release());
        var state = (await client.TryAsync()).Json.GetProperty("state").GetProperty("number").GetString();
        var candidate = (await client.TryAsync(new { @base = state, edits = new[] { new[] { new { document = "main.kimi", quote = "=> 1", @new = "=> 2" } } } })).Json;
        await client.SendAsync(client.Request("stand"), client.Apply(candidate.GetProperty("apply")), client.Request("last"));
        Assert.True(await entered.WaitAsync(LspTestClient.Patience, token));
        client.EndInput();
        Assert.True(await seen.WaitAsync(LspTestClient.Patience, token)); // The end of the input.
        if (!inTime)
        {
            Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, token));
        }

        go.Release();
        Assert.True(await seen.WaitAsync(LspTestClient.Patience, token)); // The worker is behind the apply.
        if (inTime)
        {
            Assert.Equal(3, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
            Assert.Equal("Applied", McpTestClient.Read(await client.ReceiveAsync(), "apply").Json.GetProperty("applied").GetString());
            Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, token));
        }

        client.EndOutput();
        await Assert.ThrowsAnyAsync<Exception>(client.ReceiveAsync);
        Assert.Equal($"func one() -> i32 => {(inTime ? 2 : 1)}\n", File.ReadAllText(file));

        (string Json, Action? Sent) Answer(McpRequest request)
        {
            if (request.Method != "stand")
            {
                return protocol.Answer(request);
            }

            entered.Release();
            go.Wait(token);
            return ("{}", null);
        }
    }

    // A client that is gone ends the server at once, and so does the host's token, with the command's 130: also behind the end of the input, whatever the server's patience is.
    [Fact]
    public async Task ABrokenOutputAndATokenEndTheServer()
    {
        var token = TestContext.Current.CancellationToken;
        var open = new System.IO.Pipelines.Pipe();
        await open.Writer.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}\n"u8.ToArray(), token);
        Assert.Equal(0, await new McpServer(new BrokenStream(), new McpProtocol(this.directory).Answer).Run(open.Reader.AsStream(), token).WaitAsync(LspTestClient.Patience, token));

        var client = new McpTestClient(this.directory);
        await AssertGoesOn(client);
        client.Cancel();
        Assert.Equal(130, await client.Server.WaitAsync(LspTestClient.Patience, token));

        var ending = new MemoryStream("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}\n"u8.ToArray());
        Assert.Equal(0, await new McpServer(new BrokenStream(), new McpProtocol(this.directory).Answer) { Patience = Timeout.InfiniteTimeSpan }.Run(ending, token).WaitAsync(LspTestClient.Patience, token));
        using var ended = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var patient = new McpTestClient(
            _ =>
            {
                go.Wait(token);
                return ("{}", null);
            },
            patience: Timeout.InfiniteTimeSpan,
            stopBeside: () => ended.Release());
        await patient.SendAsync(patient.Request("stand"));
        patient.EndInput();
        Assert.True(await ended.WaitAsync(LspTestClient.Patience, token));
        Assert.False(patient.Server.IsCompleted);
        patient.Cancel();
        Assert.Equal(130, await patient.Server.WaitAsync(LspTestClient.Patience, token));
        go.Release();
    }

    // A client that closes its end and reads nothing, so that an answer cannot be sent, keeps no process.
    [Fact]
    public async Task AnAnswerThatNobodyReadsKeepsNoServer()
    {
        var (input, token) = (new System.IO.Pipelines.Pipe(), TestContext.Current.CancellationToken);
        using var output = new StandingStream();
        var server = new McpServer(output, static _ => ("{}", null)) { Patience = TimeSpan.Zero }.Run(input.Reader.AsStream(), token);
        await input.Writer.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"a\"}\n"u8.ToArray(), token);
        Assert.True(await output.Entered.WaitAsync(LspTestClient.Patience, token));
        input.Writer.Complete();
        Assert.Equal(0, await server.WaitAsync(LspTestClient.Patience, token));
        output.Go.Release();
    }

    [Fact]
    public async Task ALineHasABound()
    {
        using var output = new MemoryStream();
        Assert.Equal(0, await new McpServer(output, new McpProtocol(this.directory).Answer).Run(new MemoryStream(new byte[McpServer.MaximumLine + 1]), TestContext.Current.CancellationToken));
        using var response = JsonDocument.Parse(output.ToArray());
        Assert.Equal(-32700, Error(response.RootElement).GetProperty("code").GetInt32());
        Assert.False(response.RootElement.TryGetProperty("id", out _));
    }

    // The server's runs end with it, and their files go.
    [Fact]
    public async Task TheRunsEndWithTheServer()
    {
        var host = new StepHost(this.directory);
        await using (new McpProtocol(this.directory, host: host))
        {
            Assert.False(host.IsDisposed);
        }

        Assert.True(host.IsDisposed);
    }

    // A run answers beside the worker, in the form of its request's revision. Who began with the handshake has it asked where it can be known: of a run that is begun in its turn,
    // behind the requests before it, and of one that is named at once, since its number came behind it.
    [Fact]
    public async Task ARunIsAnsweredInTheFormOfItsRevision()
    {
        const string begin = "\"name\":\"run\",\"arguments\":{\"kind\":\"test\",\"project\":\"No.kimiproj\"}", named = "\"name\":\"run\",\"arguments\":{\"execution\":\"0000-1\"}";
        const string initialize = "\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}";
        await using (var client = new McpTestClient(this.directory))
        {
            var newer = await client.AskAsync("tools/call", named);
            Assert.Equal(("complete", "OutcomeUnknown"), (newer.GetProperty("result").GetProperty("resultType").GetString(), McpTestClient.Read(newer, "run").Json.GetProperty("failure").GetString()));
            Assert.Equal("NoProject", McpTestClient.Read(await client.AskAsync("tools/call", begin), "run").Json.GetProperty("reason").GetString());
            await client.SendAsync(client.Request("tools/call", begin).Replace("2026-07-28", "2024-11-05", StringComparison.Ordinal));
            Assert.Equal(-32022, Error(await client.ReceiveAsync()).GetProperty("code").GetInt32());
            Assert.Equal(-32602, Error(await client.AskAsync("tools/call", "\"name\":\"run\",\"arguments\":[]")).GetProperty("code").GetInt32());
        }

        await using (var client = new McpTestClient(this.directory, older: true))
        {
            foreach (var members in new[] { begin, named })
            {
                Assert.Contains("or begin with initialize (2025-11-25)", Error(await client.AskAsync("tools/call", members)).GetProperty("message").GetString(), StringComparison.Ordinal);
            }

            // Sent together: the run's turn is behind the handshake.
            await client.SendAsync(client.Request("initialize", initialize), client.Request("tools/call", begin));
            Assert.Equal("2025-11-25", (await client.ReceiveAsync()).GetProperty("result").GetProperty("protocolVersion").GetString());
            var older = await client.ReceiveAsync();
            Assert.Equal((false, "NoProject"), (older.GetProperty("result").TryGetProperty("resultType", out _), McpTestClient.Read(older, "run").Json.GetProperty("reason").GetString()));
            Assert.Equal("OutcomeUnknown", McpTestClient.Read(await client.AskAsync("tools/call", named), "run").Json.GetProperty("failure").GetString());
        }
    }

    private static JsonElement Error(JsonElement response)
    {
        Assert.False(response.TryGetProperty("result", out _));
        return response.GetProperty("error");
    }

    private static async Task AssertGoesOn(McpTestClient client) => Assert.True((await client.AskAsync("tools/list", McpTestClient.Meta)).TryGetProperty("result", out _));

    // The tools, of which apply alone writes, each with its two published schemas: the file as it is, and what it refers to and does not define as in that of try.
    private static void AssertTools(JsonElement listed)
    {
        var tools = listed.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["look", "try", "apply", "run"], tools.Select(static x => x.GetProperty("name").GetString()));
        Assert.Equal(["{\"readOnlyHint\":true,\"openWorldHint\":false}", "{\"readOnlyHint\":true,\"openWorldHint\":false}", "{\"readOnlyHint\":false,\"destructiveHint\":true,\"openWorldHint\":false}", "{\"readOnlyHint\":false,\"destructiveHint\":true,\"idempotentHint\":false,\"openWorldHint\":true}"], tools.Select(static x => x.GetProperty("annotations").GetRawText()));
        Assert.All(tools[2..], static x => Assert.InRange(x.GetProperty("description").GetString()!.Length, 1, x.GetProperty("name").GetString() == "run" ? 2_400 : 2_000));
        foreach (var (tool, form) in tools.SelectMany(static x => new[] { (x, "input"), (x, "output") }))
        {
            var (name, schema) = (tool.GetProperty("name").GetString()!, tool.GetProperty(form + "Schema"));
            Assert.Equal("object", schema.GetProperty("type").GetString());
            var (file, published) = (JsonNode.Parse(McpTestClient.Resource(form, name))!, JsonNode.Parse(schema.GetRawText())!);
            foreach (var (definition, text) in published["$defs"]?.AsObject().Where(x => file["$defs"]![x.Key] is null).ToArray() ?? [])
            {
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(McpTestClient.Resource(form))!["$defs"]![definition], text));
                published["$defs"]!.AsObject().Remove(definition);
            }

            Assert.True(JsonNode.DeepEquals(file, published));
            Assert.All(Regex.Matches(schema.GetRawText(), "#/\\$defs/(\\w+)"), x => Assert.Equal(JsonValueKind.Object, schema.GetProperty("$defs").GetProperty(x.Groups[1].Value).ValueKind));
        }
    }

    // A pipe that is full.
    private sealed class StandingStream : MemoryStream
    {
        public SemaphoreSlim Entered { get; } = new(0);

        public SemaphoreSlim Go { get; } = new(0);

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            this.Entered.Release();
            this.Go.Wait();
        }
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("The pipe is broken.");
    }
}
