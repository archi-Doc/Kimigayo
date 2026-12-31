// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.Threading.Channels;
using Kimi.Csp;

#pragma warning disable SA1402 // The queue items belong to the host.

namespace Kimi.Lsp;

/// <summary>
/// The language server host (SPEC 23.4): the receive loop, the one queue with its loop and the sender over injected streams.
/// </summary>
public sealed class LspServer
{
    /// <summary>Runs one session until <c>exit</c> or the end of the input.</summary>
    /// <param name="input">The client's messages.</param>
    /// <param name="output">The protocol output; nothing else may write to it.</param>
    /// <param name="cancellationToken">Ends the session like the end of the input.</param>
    /// <returns>The process exit code: 0 after <c>shutdown</c>, otherwise 1.</returns>
    public Task<int> Run(Stream input, Stream output, CancellationToken cancellationToken)
        => Run(input, output, static () => Environment.TickCount64, null, cancellationToken);

    /// <summary>Runs one session with a replaceable clock and runner, for tests.</summary>
    /// <param name="input">The client's messages.</param>
    /// <param name="output">The protocol output.</param>
    /// <param name="clock">The time in milliseconds.</param>
    /// <param name="configure">Configures the core before the first message.</param>
    /// <param name="cancellationToken">Ends the session like the end of the input.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> Run(Stream input, Stream output, Func<long> clock, Action<Workspace>? configure, CancellationToken cancellationToken)
    {
        var queue = Channel.CreateUnbounded<object>(new() { SingleReader = true });
        var writer = queue.Writer;
        var sender = new LspSender(output);
        var workspace = new Workspace(static check => Task.Run(check.Run), item => writer.TryWrite(item));
        using var session = new LspSession(sender, workspace);
        using var timer = new Timer(static state => ((ChannelWriter<object>)state!).TryWrite(CheckTimer.Instance), writer, Timeout.Infinite, Timeout.Infinite);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var receive = Receive(new(input), writer, stop.Token);
        try
        {
            configure?.Invoke(workspace);
            await foreach (var item in queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var now = clock();
                Process(item, now, workspace, session);
                if (session.Exited)
                {
                    break;
                }

                workspace.Tick(now);
                timer.Change(workspace.Deadline is { } deadline ? Math.Max(0, deadline - now) : Timeout.Infinite, Timeout.Infinite);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            // Exit waits for neither a running check nor the receive loop: a console read ignores cancellation.
            session.Dispose();
            writer.TryComplete();
            await stop.CancelAsync().ConfigureAwait(false);
            _ = receive.ContinueWith(static (_, state) => ((CancellationTokenSource)state!).Dispose(), stop, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            await sender.DrainAsync().ConfigureAwait(false);
        }

        return session.ExitCode;
    }

    /// <summary>Gives a queued item to its owner, what the client sent to the window and the running check's products to the core, and lets the
    /// window refresh Hover after an item that changed the core.</summary>
    /// <param name="item">The item.</param>
    /// <param name="now">The current time in milliseconds.</param>
    /// <param name="workspace">The core.</param>
    /// <param name="session">The window.</param>
    internal static void Process(object item, long now, Workspace workspace, LspSession session)
    {
        if (session.Exited)
        {
            return;
        }

        var changes = workspace.Changes;
        switch (item)
        {
            case LspMessage or InvalidFrame or EndOfInput:
                session.Process(item, now);
                break;
            case CheckTimer:
                break; // The loop looks at the deadline after every item.
            default:
                workspace.Process(item);
                break;
        }

        if (workspace.Changes != changes)
        {
            session.RefreshHover();
        }
    }

    // Reads frames and enqueues each parsed message; a malformed body is answered, a malformed header ends the input.
    // The input ends whatever stops the loop, so an unexpected failure cannot leave the session waiting for messages.
    private static async Task Receive(LspFrameReader reader, ChannelWriter<object> writer, CancellationToken cancellationToken)
    {
        try
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) is { } frame)
            {
                var (buffer, length) = frame;
                try
                {
                    writer.TryWrite(LspMessageReader.Parse(buffer.AsSpan(0, length)));
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
        catch (InvalidDataException ex)
        {
            writer.TryWrite(new InvalidFrame(-32700, ex.Message));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
        finally
        {
            writer.TryWrite(EndOfInput.Instance);
        }
    }
}

/// <summary>A frame that could not be parsed; the window answers with a JSON-RPC error.</summary>
/// <param name="Code">The error code.</param>
/// <param name="Message">The message.</param>
internal sealed record InvalidFrame(int Code, string Message);

/// <summary>The input ended.</summary>
internal sealed class EndOfInput
{
    /// <summary>The only instance.</summary>
    public static readonly EndOfInput Instance = new();
}

/// <summary>The check deadline passed.</summary>
internal sealed class CheckTimer
{
    /// <summary>The only instance.</summary>
    public static readonly CheckTimer Instance = new();
}
