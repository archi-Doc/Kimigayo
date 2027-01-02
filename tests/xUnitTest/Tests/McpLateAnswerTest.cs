// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.4: an answer that waits for something besides the requests before it. Its waiter gives it, and the worker has its turn of it alone. What the tests complete goes on
// within the call that completes it, so behind it all is done that comes of it.
public sealed class McpLateAnswerTest : IDisposable
{
    private readonly SemaphoreSlim entered = new(0);
    private readonly SemaphoreSlim go = new(0);
    private readonly ConcurrentQueue<string> work = new(); // What the worker did, in its order.
    private readonly ConcurrentQueue<string> formed = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> due = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        this.entered.Dispose();
        this.go.Dispose();
    }

    // The worker stands in a request, and each late answer comes as it is due. Their turns come in the order of the requests, answered or not.
    [Fact]
    public async Task ItComesBesideTheWorkerAsItIsDue()
    {
        await using var client = this.Client();
        await client.SendAsync(client.Request("stand"), client.Request("late one"), client.Request("late two"), client.Request("stand"), client.Request("ping"));
        await this.Entered();
        Assert.Equal(5, (await client.ReceiveAsync()).GetProperty("id").GetInt32()); // The ping's, so all before it were read.
        this.due["late two"].SetResult();
        Assert.Equal("""{"jsonrpc":"2.0","id":3,"result":"late two"}""", (await client.ReceiveAsync()).GetRawText());
        this.due["late one"].SetResult();
        Assert.Equal("""{"jsonrpc":"2.0","id":2,"result":"late one"}""", (await client.ReceiveAsync()).GetRawText());
        Assert.Equal(["stand"], this.work);
        this.go.Release(2);
        Assert.Equal(1, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal(4, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal(["stand", "late one", "late two", "stand"], this.work);
    }

    // Cancelled before its turn or behind it, it is not formed when it is due, and has its turn all the same, since what was begun as it was read has to end. A later request with
    // its id has its own answer.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledOneIsNotFormedAndHasItsTurn(bool behind)
    {
        await using var client = this.Client();
        await client.SendAsync(client.Request("stand"), """{"jsonrpc":"2.0","id":7,"method":"late one"}""");
        await this.Entered();
        if (behind)
        {
            this.go.Release();
            await client.ReceiveAsync();
            await this.Entered();
        }

        await client.SendAsync("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":7}}""", """{"jsonrpc":"2.0","id":7,"method":"late two"}""", client.Request("ping"));
        Assert.Equal("{}", (await client.ReceiveAsync()).GetProperty("result").GetRawText());
        this.due["late one"].SetResult();
        this.due["late two"].SetResult();
        Assert.Equal("""{"jsonrpc":"2.0","id":7,"result":"late two"}""", (await client.ReceiveAsync()).GetRawText());
        this.go.Release(2);
        Assert.Equal(behind ? 3 : 1, (await client.AskAsync("stand")).GetProperty("id").GetInt32());
        if (!behind)
        {
            Assert.Equal(3, (await client.ReceiveAsync()).GetProperty("id").GetInt32()); // So the turns before it are over.
        }

        Assert.Equal(["late two"], this.formed);
        Assert.Equal(["stand", "late one", "late two"], this.work.Take(3));
    }

    // Behind the end of the input nothing is formed and nothing is sent, and who waits for its turn has it.
    [Fact]
    public async Task TheEndOfTheInputLeavesItUnanswered()
    {
        await using var client = this.Client();
        await client.SendAsync(client.Request("stand"), client.Request("late one"), client.Request("late two"));
        await this.Entered();
        client.EndInput();
        Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, Token));
        this.due["late one"].SetResult();
        this.go.Release();
        await this.Entered(2);
        this.due["late two"].SetResult();
        Assert.Empty(this.formed);
        Assert.Equal(["stand", "late one", "late two"], this.work);
        client.EndOutput();
        await Assert.ThrowsAnyAsync<Exception>(client.ReceiveAsync);
    }

    // The worker goes on behind the end of the input with what was read, and a late answer that is due then is neither formed nor sent.
    [Fact]
    public async Task BehindTheEndOfTheInputTheWorkerAloneAnswers()
    {
        await using var client = new McpTestClient(this.Answer, older: true, this.Beside, LspTestClient.Patience, () => this.due["late one"].SetResult());
        await client.SendAsync(client.Request("stand"), client.Request("late one"), client.Request("stand"), client.Request("ping"));
        await this.Entered();
        Assert.Equal(4, (await client.ReceiveAsync()).GetProperty("id").GetInt32()); // The ping's, so all before it were read.
        client.EndInput();
        await this.due["late one"].Task.WaitAsync(LspTestClient.Patience, Token); // So the end was seen.
        this.go.Release(2);
        Assert.Equal(1, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal(3, (await client.ReceiveAsync()).GetProperty("id").GetInt32());
        Assert.Equal(0, await client.Server.WaitAsync(LspTestClient.Patience, Token));
        Assert.Empty(this.formed);
        Assert.Equal(["stand", "late one", "stand"], this.work);
    }

    // What goes wrong as it is read or formed is this request's error and ends nothing; its id is free again. One whose id is in use is refused before anything is asked of it.
    [Fact]
    public async Task WhatGoesWrongIsTheErrorOfItsRequest()
    {
        await using var client = this.Client();
        foreach (var (method, code, message) in new[] { ("refused", -32602, "None of them."), ("broken", -32603, "Internal error: InvalidOperationException: broken"), ("late broken", -32603, "Internal error: InvalidOperationException: late broken") })
        {
            await client.SendAsync($$"""{"jsonrpc":"2.0","id":7,"method":"{{method}}"}""");
            if (method == "late broken")
            {
                await this.Entered();
                this.due[method].SetResult();
            }

            var error = (await client.ReceiveAsync()).GetProperty("error");
            Assert.Equal((code, message), (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()));
        }

        await client.SendAsync("""{"jsonrpc":"2.0","id":7,"method":"late one"}""", """{"jsonrpc":"2.0","id":7,"method":"late two"}""");
        Assert.Equal(-32600, (await client.ReceiveAsync()).GetProperty("error").GetProperty("code").GetInt32());
        Assert.False(this.due.ContainsKey("late two"));
        this.due["late one"].SetResult();
        Assert.Equal("\"late one\"", (await client.ReceiveAsync()).GetProperty("result").GetRawText());
    }

    // A client that reads no more, and leaves its own end open, ends the server by a waiter's answer as by the worker's.
    [Fact]
    public async Task AClientThatIsGoneEndsTheServer()
    {
        var (input, output) = (new Pipe(), new MemoryStream());
        output.Dispose();
        var server = new McpServer(output, this.Answer, this.Beside).Run(input.Reader.AsStream(), Token);
        await input.Writer.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"late one\"}\n"u8.ToArray(), Token);
        await this.Entered();
        this.due["late one"].SetResult();
        Assert.Equal(0, await server.WaitAsync(LspTestClient.Patience, Token));
    }

    private McpTestClient Client() => new(this.Answer, older: true, this.Beside);

    private async Task Entered(int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            Assert.True(await this.entered.WaitAsync(LspTestClient.Patience, Token));
        }
    }

    private (string Json, Action? Sent) Answer(McpRequest request)
    {
        this.work.Enqueue(request.Method);
        this.entered.Release();
        this.go.Wait(Token);
        return ("{}", null);
    }

    private LateAnswer? Beside(McpRequest request)
    {
        switch (request.Method)
        {
            case "refused":
                throw new McpException(-32602, "None of them.");
            case "broken":
                throw new InvalidOperationException(request.Method);
            case var late when late.StartsWith("late ", StringComparison.Ordinal):
                this.due[late] = new();
                return new(Turn, this.due[late].Task, Form);
            default:
                return null;
        }

        void Turn()
        {
            this.work.Enqueue(request.Method);
            this.entered.Release();
        }

        string Form()
        {
            this.formed.Enqueue(request.Method);
            return request.Method == "late broken" ? throw new InvalidOperationException(request.Method) : McpProtocol.Json(request.Method);
        }
    }
}
