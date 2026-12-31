// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Kimi.JsonRpc;

namespace Kimi.Lsp;

/// <summary>
/// Reads one JSON-RPC body in a single pass (SPEC 23.4). The parameters of a known method are deserialized straight
/// from the frame, and a known method name is its <see cref="LspMethods"/> constant, so no JSON is copied or parsed twice.
/// </summary>
internal static class LspMessageReader
{
    private static readonly (byte[] Utf8, string Name)[] Methods = [.. new[]
    {
        LspMethods.DidChange, LspMethods.DidOpen, LspMethods.DidClose, LspMethods.DidChangeWatchedFiles,
        LspMethods.Initialize, LspMethods.Initialized, LspMethods.Shutdown, LspMethods.Exit,
        LspMethods.CodeAction, LspMethods.Hover,
    }.Select(static x => (Encoding.UTF8.GetBytes(x), x))];

    /// <summary>Parses a body.</summary>
    /// <param name="body">The UTF-8 body.</param>
    /// <returns>An <see cref="LspMessage"/>, or an <see cref="InvalidFrame"/> for malformed JSON (-32700) or an invalid request (-32600).</returns>
    public static object Parse(ReadOnlySpan<byte> body)
    {
        // LSP IDs are integers of 32 bits or strings.
        if (JsonRpcMessage.Read(body, Methods, int.MaxValue, out var message) is { } invalid)
        {
            return invalid;
        }

        var (_, id, method, parameters, error) = message;
        object? value = null;
        string? paramsError = null;
        if (parameters.Length != 0 && ParamsType(method) is { } typeInfo)
        {
            try
            {
                value = JsonSerializer.Deserialize(body.Slice(parameters.Start, parameters.Length), typeInfo);
            }
            catch (JsonException ex)
            {
                paramsError = ex.Message; // Reported where the method reads its parameters.
            }
        }

        return new LspMessage
        {
            Id = id,
            Method = method,
            Params = value,
            ParamsError = paramsError,
            Error = method is null && error.Length != 0 ? Encoding.UTF8.GetString(body.Slice(error.Start, error.Length)) : null,
        };
    }

    private static JsonTypeInfo? ParamsType(string? method) => method switch
    {
        LspMethods.DidChange => LspJsonContext.Default.DidChangeTextDocumentParams,
        LspMethods.DidOpen => LspJsonContext.Default.DidOpenTextDocumentParams,
        LspMethods.DidClose => LspJsonContext.Default.DidCloseTextDocumentParams,
        LspMethods.DidChangeWatchedFiles => LspJsonContext.Default.DidChangeWatchedFilesParams,
        LspMethods.Initialize => LspJsonContext.Default.InitializeParams,
        LspMethods.CodeAction => LspJsonContext.Default.CodeActionParams,
        LspMethods.Hover => LspJsonContext.Default.HoverParams,
        _ => null,
    };
}
