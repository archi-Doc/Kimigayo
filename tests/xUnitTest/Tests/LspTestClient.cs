// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Kimi.Csp;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

/// <summary>An in-process LSP client over pipes: it frames requests and reads the server's frames in order.</summary>
internal sealed class LspTestClient : IAsyncDisposable
{
    /// <summary>How long a test waits for the server, which only a hang reaches: an answer may be late on a loaded machine.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private static readonly PipeOptions Unbounded = new(pauseWriterThreshold: 0, resumeWriterThreshold: 0);

    private readonly Pipe toServer = new(Unbounded);
    private readonly Pipe fromServer = new(Unbounded);
    private readonly LspFrameReader reader;
    private readonly CancellationTokenSource timeout;
    private int nextId;

    public LspTestClient(Func<long>? clock = null, Action<Workspace>? configure = null, TimeProvider? pipes = null)
    {
        this.timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        this.timeout.CancelAfter(Patience);
        this.Server = LspServer.Run(this.toServer.Reader.AsStream(), this.fromServer.Writer.AsStream(), clock ?? (static () => Environment.TickCount64), configure, pipes, this.timeout.Token);
        this.reader = new(this.fromServer.Reader.AsStream());
    }

    /// <summary>Gets the server task, whose result is the exit code.</summary>
    public Task<int> Server { get; }

    /// <summary>Gets every frame read so far, in order.</summary>
    public List<JsonElement> Received { get; } = [];

    public CancellationToken Token => this.timeout.Token;

    public static byte[] Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        return [.. Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), .. body];
    }

    public static string Uri(string path) => new Uri(path).AbsoluteUri;

    /// <summary>Gets another URI spelling of an existing file that <c>SourceIdentity</c> resolves to the same document: a <c>..</c>
    /// segment, which every host resolves, or the directory's 8.3 short name, which only a Windows volume that generates short names
    /// has (null otherwise).</summary>
    /// <param name="path">The file, in a directory with a long name.</param>
    /// <param name="shortName">Whether to spell the directory by its short name.</param>
    /// <returns>The URI, or null.</returns>
    public static string? OtherSpelling(string path, bool shortName)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (!shortName)
        {
            return Uri(directory) + "/spelling/../" + Path.GetFileName(path);
        }

        var buffer = new char[1024];
        var length = OperatingSystem.IsWindows() ? GetShortPathNameW(directory, buffer, buffer.Length) : 0;
        var shortDirectory = new string(buffer, 0, length < buffer.Length ? length : 0);
        return shortDirectory.Length == 0 || shortDirectory.Equals(directory, StringComparison.OrdinalIgnoreCase)
            ? null : Uri(Path.Combine(shortDirectory, Path.GetFileName(path)));
    }

    /// <summary>Gets a value indicating whether a message publishes diagnostics.</summary>
    /// <param name="message">The message.</param>
    /// <returns><see langword="true"/> for <c>textDocument/publishDiagnostics</c>.</returns>
    public static bool IsPublish(JsonElement message)
        => message.TryGetProperty("method", out var method) && method.GetString() == "textDocument/publishDiagnostics";

    public static bool IsPublish(JsonElement message, string uri)
        => IsPublish(message) && string.Equals(message.GetProperty("params").GetProperty("uri").GetString(), uri, StringComparison.OrdinalIgnoreCase);

    public static bool IsLog(JsonElement message, string text)
        => message.TryGetProperty("method", out var method) && method.GetString() == "window/logMessage" &&
            message.GetProperty("params").GetProperty("message").GetString()!.Contains(text, StringComparison.Ordinal);

    public static string Full(string text) => $"{{\"text\":{JsonSerializer.Serialize(text)}}}";

    /// <summary>Gets the text of a Hover's contents.</summary>
    /// <param name="hover">The Hover.</param>
    /// <returns>The contents' value.</returns>
    public static string HoverText(JsonElement hover) => hover.GetProperty("contents").GetProperty("value").GetString()!;

    public static string Range(int startLine, int startCharacter, int endLine, int endCharacter, string text)
        => $"{{\"range\":{{\"start\":{{\"line\":{startLine},\"character\":{startCharacter}}},\"end\":{{\"line\":{endLine},\"character\":{endCharacter}}}}},\"text\":{JsonSerializer.Serialize(text)}}}";

    public async Task WriteAsync(ReadOnlyMemory<byte> bytes)
    {
        await this.toServer.Writer.WriteAsync(bytes, this.Token);
    }

    public Task SendAsync(string json) => this.WriteAsync(Frame(json));

    public Task NotifyAsync(string method, string parameters)
        => this.SendAsync($"{{\"jsonrpc\":\"2.0\",\"method\":\"{method}\",\"params\":{parameters}}}");

    public async Task<JsonElement> RequestAsync(string method, string parameters = "null")
    {
        var id = ++this.nextId;
        await this.SendAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{parameters}}}");
        return await this.ReceiveAsync(x => x.TryGetProperty("id", out var value) && value.ValueKind == JsonValueKind.Number && value.GetInt32() == id);
    }

    /// <summary>Requests Hover at a position.</summary>
    /// <param name="path">The file.</param>
    /// <param name="line">The zero-based line.</param>
    /// <param name="character">The zero-based character.</param>
    /// <returns>The result: a Hover or a JSON null.</returns>
    public async Task<JsonElement> HoverAsync(string path, int line, int character)
    {
        var response = await this.RequestAsync("textDocument/hover", $"{{\"textDocument\":{{\"uri\":\"{Uri(path)}\"}},\"position\":{{\"line\":{line},\"character\":{character}}}}}");
        return response.GetProperty("result");
    }

    /// <summary>Requests Hover until it is current and asserts that its contents contain a text. The session adopts Hover on its own
    /// state events, independently of diagnostic publication (docs/dev/HOVER.md), so published diagnostics do not yet mean a current
    /// Hover; until it is adopted, the session answers only null or a Hover marked as previous.</summary>
    /// <param name="path">The file.</param>
    /// <param name="line">The zero-based line.</param>
    /// <param name="character">The zero-based character.</param>
    /// <param name="expected">The text the contents contain.</param>
    /// <returns>The first current Hover.</returns>
    public async Task<JsonElement> WaitForHoverAsync(string path, int line, int character, string expected)
    {
        JsonElement result = default;
        for (var i = 0; i < 500; i++)
        {
            result = await this.HoverAsync(path, line, character);
            if (result.ValueKind != JsonValueKind.Null && !HoverText(result).StartsWith(HoverRenderer.PreviousNotice, StringComparison.Ordinal))
            {
                Assert.Contains(expected, HoverText(result), StringComparison.Ordinal);
                return result;
            }

            await Task.Delay(20, this.Token);
        }

        Assert.Fail("Expected a current Hover containing " + expected + "; last response: " + result);
        return result;
    }

    /// <summary>Initializes the session; the quiet period defaults to zero so each event checks at once.</summary>
    /// <param name="options">The <c>initializationOptions</c> JSON.</param>
    /// <param name="capabilities">The client capabilities JSON.</param>
    /// <returns>The initialize response.</returns>
    public async Task<JsonElement> InitializeAsync(string options = "{\"checkQuietPeriodMs\":0}", string capabilities = "{}")
    {
        var response = await this.RequestAsync("initialize", $"{{\"capabilities\":{capabilities},\"initializationOptions\":{options}}}");
        await this.NotifyAsync("initialized", "{}");
        return response;
    }

    public Task OpenAsync(string path, string text, int version = 1)
        => this.OpenUriAsync(Uri(path), text, version);

    public Task OpenUriAsync(string uri, string text, int version = 1)
        => this.NotifyAsync(
            "textDocument/didOpen",
            $"{{\"textDocument\":{{\"uri\":\"{uri}\",\"languageId\":\"kimi\",\"version\":{version},\"text\":{JsonSerializer.Serialize(text)}}}}}");

    public Task ChangeAsync(string path, int version, params string[] changes)
        => this.NotifyAsync("textDocument/didChange", $"{{\"textDocument\":{{\"uri\":\"{Uri(path)}\",\"version\":{version}}},\"contentChanges\":[{string.Join(',', changes)}]}}");

    public Task CloseAsync(string path)
        => this.CloseUriAsync(Uri(path));

    public Task CloseUriAsync(string uri)
        => this.NotifyAsync("textDocument/didClose", $"{{\"textDocument\":{{\"uri\":\"{uri}\"}}}}");

    /// <summary>Reads frames until one satisfies the predicate.</summary>
    /// <param name="predicate">The condition.</param>
    /// <returns>The matching frame.</returns>
    public async Task<JsonElement> ReceiveAsync(Func<JsonElement, bool> predicate)
    {
        while (true)
        {
            var frame = await this.reader.ReadAsync(this.Token) ?? throw new EndOfStreamException("The server output ended.");
            JsonElement message;
            try
            {
                using var document = JsonDocument.Parse(frame.Buffer.AsMemory(0, frame.Length));
                message = document.RootElement.Clone();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(frame.Buffer);
            }

            this.Received.Add(message);
            if (predicate(message))
            {
                return message;
            }
        }
    }

    /// <summary>Reads until the next diagnostics notification for a file and returns its diagnostics.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The diagnostics array.</returns>
    public async Task<JsonElement> PublishAsync(string path)
    {
        var uri = Uri(path);
        return (await this.ReceiveAsync(x => IsPublish(x, uri))).GetProperty("params").GetProperty("diagnostics");
    }

    public void CloseInput() => this.toServer.Writer.Complete();

    public void Cancel() => this.timeout.Cancel();

    public async ValueTask DisposeAsync()
    {
        this.toServer.Writer.Complete();
        try
        {
            await this.Server;
        }
        catch (OperationCanceledException)
        {
        }

        this.fromServer.Reader.Complete();
        this.timeout.Dispose();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetShortPathNameW(string longPath, char[] shortPath, int length);
}
