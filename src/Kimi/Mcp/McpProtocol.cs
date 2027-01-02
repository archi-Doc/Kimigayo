// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using Kimi.JsonRpc;

namespace Kimi.Mcp;

/// <summary>
/// The Model Context Protocol as this server speaks it, in two revisions. A request that names its revision in <c>_meta</c> is answered by
/// <see cref="Revision"/>, which has no handshake; one that does not is answered by <see cref="OlderRevision"/> once <c>initialize</c> was answered. The
/// tools, their arguments and their answers are the same.
/// </summary>
/// <param name="folder">The folder in which the client's words are read.</param>
/// <param name="writer">Makes the writer of a document, for tests; null for the disk's.</param>
/// <param name="host">Runs the tests, for tests; null for this machine's.</param>
/// <param name="clock">The clock by which an editor is waited for, for tests; null for the system's.</param>
internal sealed class McpProtocol(string folder, Func<string, InputState, InputState, DiskWriter>? writer = null, ExecutionHost? host = null, TimeProvider? clock = null) : IAsyncDisposable
{
    /// <summary>The revision whose requests each name it.</summary>
    public const string Revision = "2026-07-28";

    /// <summary>The revision that begins with <c>initialize</c>.</summary>
    public const string OlderRevision = "2025-11-25";

    private const string Meta = "io.modelcontextprotocol/";

    // What the server is and offers, for every client and as long as it runs.
    private const string Offer = "\"capabilities\":{\"tools\":{}},\"instructions\":\"If you have not learned Kimigayo, call look with {\\\"want\\\":\\\"guide\\\"} first. Call look to see what a project, a file or a type declares, with the names by which your edits can point at it. Call try after each change to .kimi or .kimiproj files. It names the project, or lists the projects that you can name. To try a change without writing it, send it as edits of a state that an answer showed. Apply writes such a candidate to the files and run runs its tests, each by the request that the answer on it hands out; run with {\\\"kind\\\":\\\"test\\\"} runs those of the files, and with \\\"program\\\" their program.\"";
    private const string Lasting = "\"ttlMs\":300000,\"cacheScope\":\"public\"";

    private static readonly string Server = $$"""{"name":"kimi","version":{{Json(Workspace.Version)}}}""";

    private volatile bool initialized; // A request that names a run asks it beside the worker.

    /// <summary>Gets what the client's tools remember.</summary>
    internal ClientStates Client { get; } = new(folder, clock);

    /// <summary>Gets the runs.</summary>
    internal Executions Executions { get; } = new(host ?? new());

    /// <summary>Writes a text as JSON.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The JSON string.</returns>
    public static string Json(string text) => JsonSerializer.Serialize(text, McpJsonContext.Plain.String);

    /// <summary>Tells whether a request names its revision.</summary>
    /// <param name="parameters">The request's parameters.</param>
    /// <returns><see langword="true"/> when <c>_meta</c> has the revision's member.</returns>
    public static bool NamesRevision(JsonElement parameters)
        => Member(Member(parameters, "_meta"), Meta + "protocolVersion").ValueKind != JsonValueKind.Undefined;

    /// <summary>Gets the request that a cancellation names.</summary>
    /// <param name="parameters">The notification's parameters.</param>
    /// <returns>The ID, or null where it names none.</returns>
    public static RequestId? CancelledRequest(JsonElement parameters)
    {
        var id = Member(parameters, "requestId");
        return id.ValueKind == JsonValueKind.String ? new(0, id.GetString()) : id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var number) ? new(number, null) : null;
    }

    /// <summary>Ends what runs, and lets its files go.</summary>
    /// <returns>The end.</returns>
    public ValueTask DisposeAsync() => this.Executions.DisposeAsync();

    /// <summary>Gives the late answer of a request that runs tests or is about a run.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The answer; null for any other request.</returns>
    /// <exception cref="McpException">The request is refused.</exception>
    public LateAnswer? Beside(McpRequest request)
    {
        if (request.Method != "tools/call" || Member(request.Params, "name") is not { ValueKind: JsonValueKind.String } name || name.GetString() != RunTool.Name)
        {
            return null;
        }

        var (named, arguments) = (NamesRevision(request.Params), Called(request.Params).Arguments);
        if (named)
        {
            Require(Member(request.Params, "_meta"));
        }
        else if (Member(arguments, "execution").ValueKind != JsonValueKind.Undefined)
        {
            this.RequireInitialized(); // Its number came by an answer behind the handshake.
        }

        return new RunTool(this.Client, this.Executions).Call(arguments, request.Stop, (text, json, failed) => Enveloped(named, Result(text, json, failed)), named ? null : this.RequireInitialized);
    }

    /// <summary>Answers a request.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The JSON of the result, and what the server remembers of the request, done when the answer is sent.</returns>
    /// <exception cref="McpException">The request is refused.</exception>
    /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
    public (string Json, Action? Sent) Answer(McpRequest request)
    {
        var named = NamesRevision(request.Params);
        if (named)
        {
            Require(Member(request.Params, "_meta"));
        }
        else if (request.Method == "initialize")
        {
            // This server's own revision, whatever the client asks for.
            return ($$"""{"protocolVersion":"{{OlderRevision}}","serverInfo":{{Server}},{{Offer}}}""", () => this.initialized = true);
        }
        else
        {
            this.RequireInitialized();
        }

        var (members, sent) = request.Method switch
        {
            "server/discover" when named => ($"\"supportedVersions\":[\"{Revision}\"],{Offer},{Lasting}", null),
            "tools/list" => ($"\"tools\":[{LookTool.Description},{TryTool.Description},{ApplyTool.Description},{RunTool.Description}]{(named ? "," + Lasting : string.Empty)}", null),
            "tools/call" => this.Call(request),
            var method => throw new McpException(-32601, "Method not found: " + DiagnosticText.Bound(method).Text),
        };
        return (Enveloped(named, members), sent);
    }

    private static string Enveloped(bool named, string members) => named ? $$$"""{"resultType":"complete",{{{members}}},"_meta":{"{{{Meta}}}serverInfo":{{{Server}}}}}""" : $"{{{members}}}";

    private static string Result(string text, string json, bool failed) => $"\"content\":[{{\"type\":\"text\",\"text\":{Json(text)}}}],\"structuredContent\":{json},\"isError\":{(failed ? "true" : "false")}";

    // The name of the tool that a request calls, and its arguments.
    private static (string Name, JsonElement Arguments) Called(JsonElement parameters)
    {
        var (name, arguments) = (Member(parameters, "name"), Member(parameters, "arguments"));
        return name.ValueKind == JsonValueKind.String && arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Object ? (name.GetString()!, arguments) :
            throw new McpException(-32602, "tools/call needs the name of a tool, a string, and its arguments, an object, if it has any.");
    }

    // The member of an object, or nothing: a value that is no object has none.
    private static JsonElement Member(JsonElement value, string name)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member) ? member : default;

    // What the newer revision asks of every request.
    private static void Require(JsonElement meta)
    {
        if (Member(meta, Meta + "protocolVersion") is not { ValueKind: JsonValueKind.String } version || Member(meta, Meta + "clientCapabilities").ValueKind != JsonValueKind.Object)
        {
            throw new McpException(-32602, $"params._meta needs {Meta}protocolVersion, a string, and {Meta}clientCapabilities, an object.");
        }

        if (version.GetString() is var requested && requested != Revision)
        {
            throw new McpException(-32022, "Unsupported protocol version", $$"""{"supported":["{{Revision}}"],"requested":{{Json(requested!)}}}""");
        }
    }

    // A request that names no revision is of a client that began with the handshake.
    private void RequireInitialized()
    {
        if (!this.initialized)
        {
            throw new McpException(-32602, $"This request names no protocol version: put {Meta}protocolVersion ({Revision}) into params._meta, or begin with initialize ({OlderRevision}).");
        }
    }

    // One that is cancelled while it waits, as when the server ends, never begins.
    private (string Text, string Json, bool Failed, Action? Sent) Apply(JsonElement arguments, McpRequest request)
    {
        request.Publication.Wait(request.Stop);
        try
        {
            return new ApplyTool(this.Client).Call(arguments, writer, request.Stop);
        }
        finally
        {
            request.Publication.Release();
        }
    }

    private (string Members, Action? Sent) Call(McpRequest request)
    {
        var (name, arguments) = Called(request.Params);
        this.Client.Settle();
        var (text, json, failed, sent) = name switch
        {
            LookTool.Name => new LookTool(this.Client).Call(arguments, request.Stop),
            TryTool.Name => new TryTool(this.Client).Call(arguments, request.Stop),
            ApplyTool.Name => this.Apply(arguments, request),
            var called => throw new McpException(-32602, "Unknown tool: " + DiagnosticText.Bound(called).Text),
        };
        return (Result(text, json, failed), sent);
    }
}
