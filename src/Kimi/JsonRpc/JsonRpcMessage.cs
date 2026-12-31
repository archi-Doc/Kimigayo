// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;

#pragma warning disable SA1402 // The envelope, its identifier and its failure are one vocabulary.

namespace Kimi.JsonRpc;

/// <summary>A JSON-RPC request ID: an integer or a string.</summary>
/// <param name="Number">The integer, when <paramref name="Text"/> is null.</param>
/// <param name="Text">The string, or null for an integer.</param>
internal readonly record struct RequestId(long Number, string? Text)
{
    /// <summary>Writes the ID as it was received.</summary>
    /// <param name="writer">The writer.</param>
    public void WriteTo(Utf8JsonWriter writer)
    {
        if (this.Text is { } text)
        {
            writer.WriteStringValue(text);
        }
        else
        {
            writer.WriteNumberValue(this.Number);
        }
    }

    // A null ID is absent.
    internal static bool TryRead(ref Utf8JsonReader reader, long maximum, out RequestId? id)
    {
        id = null;
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return true;
            case JsonTokenType.Number when reader.TryGetInt64(out var number) && number >= ~maximum && number <= maximum:
                id = new(number, null);
                return true;
            case JsonTokenType.String:
                try
                {
                    id = new(0, reader.GetString());
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false; // A lone surrogate could not be echoed.
                }

            default:
                return false;
        }
    }
}

/// <summary>A frame that is no message; it is answered with a JSON-RPC error.</summary>
/// <param name="Code">The error code.</param>
/// <param name="Message">The message.</param>
internal sealed record InvalidFrame(int Code, string Message);

/// <summary>The envelope of one JSON-RPC 2.0 message, read in one pass (SPEC 23.4), with the places of its values in the body.</summary>
/// <param name="HasId">Whether the message has an <c>id</c>, a null one included.</param>
/// <param name="Id">The request ID, or null when it is absent or null.</param>
/// <param name="Method">The method, or null when it is absent or null, which makes the message a response.</param>
/// <param name="Params">The place of <c>params</c>; empty when it is absent or null.</param>
/// <param name="Error">The place of <c>error</c>; empty when it is absent or null.</param>
internal readonly record struct JsonRpcMessage(bool HasId, RequestId? Id, string? Method, (int Start, int Length) Params, (int Start, int Length) Error)
{
    /// <summary>Reads a body.</summary>
    /// <param name="body">The UTF-8 body.</param>
    /// <param name="methods">The methods whose names are given as these constants, without an allocation.</param>
    /// <param name="maximumId">The largest integer that the protocol takes as an ID, which fixes the width of its integers.</param>
    /// <param name="message">The envelope; of an invalid request, what of it was readable.</param>
    /// <returns>Null, or the failure: malformed JSON (-32700) or an invalid request (-32600).</returns>
    public static InvalidFrame? Read(ReadOnlySpan<byte> body, ReadOnlySpan<(byte[] Utf8, string Name)> methods, long maximumId, out JsonRpcMessage message)
    {
        message = default;
        var valid = true;
        var version = false;
        var hasId = false;
        RequestId? id = null;
        string? method = null;
        (int Start, int Length) parameters = default, error = default;
        try
        {
            var reader = new Utf8JsonReader(body);
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                valid = false;
                reader.Skip();
            }
            else
            {
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("jsonrpc"u8))
                    {
                        reader.Read();
                        version = reader.TokenType == JsonTokenType.String && reader.ValueTextEquals("2.0"u8);
                    }
                    else if (reader.ValueTextEquals("id"u8))
                    {
                        reader.Read();
                        hasId = true;
                        valid &= RequestId.TryRead(ref reader, maximumId, out id);
                    }
                    else if (reader.ValueTextEquals("method"u8))
                    {
                        reader.Read();
                        valid &= TryReadMethod(ref reader, methods, out method);
                    }
                    else if (reader.ValueTextEquals("params"u8))
                    {
                        reader.Read();
                        parameters = ValueRange(ref reader);
                    }
                    else if (reader.ValueTextEquals("error"u8))
                    {
                        reader.Read();
                        error = ValueRange(ref reader);
                    }
                    else
                    {
                        reader.Read();
                    }

                    reader.Skip(); // A container value that was not read, or nothing.
                }
            }

            while (reader.Read())
            {
                // A second top-level value throws; trailing white space ends the loop.
            }
        }
        catch (JsonException ex)
        {
            return new(-32700, "Parse error: " + ex.Message);
        }

        message = new(hasId, id, method, parameters, error);
        return valid && version ? null : new(-32600, "Invalid request.");
    }

    // A null method is absent.
    private static bool TryReadMethod(ref Utf8JsonReader reader, ReadOnlySpan<(byte[] Utf8, string Name)> methods, out string? method)
    {
        method = null;
        if (reader.TokenType == JsonTokenType.Null)
        {
            return true;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            return false;
        }

        foreach (var (utf8, name) in methods)
        {
            if (reader.ValueTextEquals(utf8))
            {
                method = name;
                return true;
            }
        }

        try
        {
            method = reader.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // Skips the current value and returns its byte range, or an empty range for null.
    private static (int Start, int Length) ValueRange(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }

        var start = (int)reader.TokenStartIndex;
        reader.Skip();
        return (start, (int)reader.BytesConsumed - start);
    }
}
