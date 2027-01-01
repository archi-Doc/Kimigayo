// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading.Channels;
using Kimi.JsonRpc;
using static System.FormattableString;

#pragma warning disable SA1402 // A request and its error belong to the host.

namespace Kimi.Mcp;

/// <summary>A request that waits for its answer.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Method">The method.</param>
/// <param name="Params">The parameters; undefined when the request has none.</param>
/// <param name="Stop">Cancels the request.</param>
/// <param name="Publication">Is held by an answer that writes files as long as it may write. The server takes it when it ends, so that what was begun is written to its end (SPEC 23.2.3).</param>
internal sealed record McpRequest(RequestId Id, string Method, JsonElement Params, CancellationToken Stop, SemaphoreSlim Publication);

/// <summary>A request that is answered with a JSON-RPC error.</summary>
/// <param name="code">The code.</param>
/// <param name="message">The message.</param>
/// <param name="data">The JSON of <c>data</c>, or null for none.</param>
internal sealed class McpException(int code, string message, string? data = null) : Exception(message)
{
    /// <summary>Writes the error.</summary>
    /// <param name="writer">The writer.</param>
    public void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteNumber("code"u8, code);
        writer.WriteString("message"u8, this.Message);
        if (data is not null)
        {
            writer.WritePropertyName("data"u8);
            writer.WriteRawValue(data);
        }

        writer.WriteEndObject();
    }
}

/// <summary>
/// The window of AI clients over a pair of streams (SPEC 23.4): one JSON-RPC message a line, and nothing else on the output. One loop reads all the
/// time, so that a cancellation is seen while a check runs; another answers the requests in their order, one at a time. The gate guards the output and
/// the requests in progress, so a request is either answered and remembered, or cancelled and nothing of it is: its token is cancelled under the gate and
/// asked there before the answer is sent.
/// </summary>
/// <param name="output">The protocol output; nothing else may write to it.</param>
/// <param name="answer">Gives the JSON of a request's result, and what is remembered of the request once that is sent (<see cref="McpProtocol.Answer"/>).</param>
internal sealed class McpServer(Stream output, Func<McpRequest, (string Json, Action? Sent)> answer)
{
    /// <summary>The longest accepted line, in bytes.</summary>
    public const int MaximumLine = 64 * 1024 * 1024;

    private readonly Lock gate = new();
    private readonly Dictionary<RequestId, CancellationTokenSource> pending = [];
    private readonly SemaphoreSlim publication = new(1, 1);
    private readonly Channel<McpRequest> requests = Channel.CreateUnbounded<McpRequest>(new() { SingleReader = true });
    private bool ended;

    /// <summary>Serves one client until its input ends or it is gone. What is not answered then is cancelled, and no running check is waited for, but files that are being
    /// written are written.</summary>
    /// <param name="input">The client's messages.</param>
    /// <param name="cancellationToken">Ends the server.</param>
    /// <returns>The process exit code: 0, or 130 where the token ended the server.</returns>
    public async Task<int> Run(Stream input, CancellationToken cancellationToken)
    {
        try
        {
            // A console's read ignores cancellation, so the token ends the wait and not the loops.
            await (await Task.WhenAny(this.Receive(input), Task.Run(this.Work, CancellationToken.None)).WaitAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return 0; // A stream broke: the client is gone.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        finally
        {
            await Task.Yield(); // Off the thread of a Ctrl+C: one that waits here would keep the next from ending the process (IMPL 20.3).
            this.requests.Writer.Complete();
            lock (this.gate)
            {
                this.ended = true;
                foreach (var stop in this.pending.Values)
                {
                    stop.Cancel();
                }
            }

            await this.publication.WaitAsync(CancellationToken.None).ConfigureAwait(false); // Never given back: nothing is written any more.
        }
    }

    // Decided once for the whole message, so that no reader of it meets a name or a text that .NET cannot give: bytes that are no UTF-8, or an escaped
    // lone surrogate.
    private static bool IsText(ReadOnlySpan<byte> message)
    {
        if (!Utf8.IsValid(message))
        {
            return false;
        }

        try
        {
            for (var reader = new Utf8JsonReader(message); reader.Read();)
            {
                _ = reader.ValueIsEscaped ? reader.GetString() : null; // It throws where the escapes are no text.
            }

            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task Receive(Stream input)
    {
        var reader = PipeReader.Create(input, new(bufferSize: 64 * 1024));
        for (long searched = 0; ;)
        {
            var read = await reader.ReadAsync().ConfigureAwait(false);
            var buffer = read.Buffer;
            while (buffer.Slice(searched).PositionOf((byte)'\n') is { } end)
            {
                this.Take(buffer.Slice(0, end).ToArray());
                buffer = buffer.Slice(buffer.GetPosition(1, end));
                searched = 0;
            }

            searched = buffer.Length;
            if (searched > MaximumLine)
            {
                this.Refuse(null, -32700, Invariant($"Parse error: a line holds more than {MaximumLine} bytes."));
                return;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
            if (read.IsCompleted)
            {
                return; // What stands behind the last line feed is no message.
            }
        }
    }

    // One line of the client.
    private void Take(byte[] line)
    {
        if (line.AsSpan().IndexOfAnyExcept(" \t\r"u8) < 0)
        {
            return;
        }

        var invalid = JsonRpcMessage.Read(line, [], long.MaxValue, out var message);
        var text = invalid is null && IsText(line);
        if (invalid is not null || (message.HasId && (message.Id is null || !text)))
        {
            this.Refuse(message.Id, invalid?.Code ?? -32600, invalid?.Message ?? "Invalid request: an id is a string or an integer, and every name and text of a message is well-formed Unicode.");
            return;
        }

        if (!text)
        {
            return; // A notification has no answer.
        }

        var parameters = message.Params.Length == 0 ? default : JsonElement.Parse(line.AsSpan(message.Params.Start, message.Params.Length));
        if (message is not { Method: { } method, Id: { } id })
        {
            // A notification, of which this server uses one, or a response, and it asks nothing.
            if (message.Method == "notifications/cancelled" && McpProtocol.CancelledRequest(parameters) is { } cancelled)
            {
                lock (this.gate)
                {
                    if (this.pending.Remove(cancelled, out var stopped))
                    {
                        stopped.Cancel();
                    }
                }
            }

            return;
        }

        if (method == "ping" && !McpProtocol.NamesRevision(parameters))
        {
            this.Send(id, "{}", null); // It asks whether the server lives, so it passes the requests that wait.
            return;
        }

        var stop = new CancellationTokenSource();
        lock (this.gate)
        {
            if (!this.pending.TryAdd(id, stop))
            {
                this.Refuse(id, -32600, "Invalid request: a request with this id is in progress.");
                return;
            }
        }

        this.requests.Writer.TryWrite(new(id, method, parameters, stop.Token, this.publication));
    }

    private async Task Work()
    {
        await foreach (var request in this.requests.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var (result, sent, error) = (default(string), default(Action), default(McpException));
            try
            {
                request.Stop.ThrowIfCancellationRequested();
                (result, sent) = answer(request);
            }
            catch (OperationCanceledException) when (request.Stop.IsCancellationRequested)
            {
                continue;
            }
            catch (Exception ex)
            {
                error = ex as McpException ?? new(-32603, $"Internal error: {ex.GetType().Name}: {ex.Message}");
            }

            lock (this.gate)
            {
                if (!request.Stop.IsCancellationRequested)
                {
                    this.pending.Remove(request.Id);
                    sent?.Invoke();
                    this.Send(request.Id, result, error);
                }
            }
        }
    }

    private void Refuse(RequestId? id, int code, string message) => this.Send(id, null, new(code, message));

    // An id that could not be read is left out. JSON escapes a line feed, so the message is one line.
    private void Send(RequestId? id, string? result, McpException? error)
    {
        var line = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(line, new() { Encoder = McpJsonContext.Plain.Options.Encoder }))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc"u8, "2.0"u8);
            if (id is { } known)
            {
                writer.WritePropertyName("id"u8);
                known.WriteTo(writer);
            }

            if (error is null)
            {
                writer.WritePropertyName("result"u8);
                writer.WriteRawValue(result!);
            }
            else
            {
                writer.WritePropertyName("error"u8);
                error.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        line.Write("\n"u8);
        lock (this.gate)
        {
            if (!this.ended)
            {
                output.Write(line.WrittenSpan);
                output.Flush();
            }
        }
    }
}
