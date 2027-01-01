// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kimi.Build;

/// <summary>Shared artifact identity and path validation for emission and native builds: an artifact file's replacement, deletion, hash
/// and path, and the toolchain files' JSON reads: one member lookup and the total value readers (<see cref="Member"/>, <see cref="Text"/>,
/// <see cref="Number"/>), which read a member that is missing, of another kind or not an Int32 as absent, so no JSON accessor's exception
/// leaves a read and each reader fails with its own InvalidDataException (PLAN G983); and whether a record's JSON restates the strings its
/// reader expects.</summary>
internal static class ArtifactFiles
{
    // The encoding of every text artifact and record: UTF-8 without a byte order mark.
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // Total retry wait stays below one second; observed holds end within about 20 ms.
    private const int ReplaceDelayLimitMilliseconds = 512;

    // Atomically replaces destination with source. Windows briefly keeps a just-published file open (real-time
    // scanning, indexing), and replacing it during that hold fails with access denied or a sharing violation.
    // The hold is transient, so the rename is retried with a bounded backoff before the failure is reported. The move's output failure
    // names no path on Windows, so it is reported as one IOException that names the destination, keeps the system's message and has the
    // failure as its inner exception, for every caller (PLAN G1257); any other exception propagates as itself.
    internal static void Replace(string source, string destination)
    {
        try
        {
            Retry(() => File.Move(source, destination, overwrite: true), destination);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            throw new IOException($"The file could not be replaced: {destination}. {ex.Message}", ex);
        }
    }

    // Deletes a file that is of no use any more, with Replace's patience; one that stays held is left, for no result depends on it.
    internal static void Discard(string path)
    {
        try
        {
            Retry(() => File.Delete(path), path);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            // Somebody still holds it.
        }
    }

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Hash(stream);
    }

    // The SHA-256 (lower-case hex) of a stream's remaining bytes.
    internal static string Hash(Stream stream)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(stream, hash);
        return Convert.ToHexStringLower(hash);
    }

    internal static string ResolvePath(string value, string directory)
    {
        CheckPath(value);
        return Path.GetFullPath(value, directory);
    }

    /// <summary>A JSON object's member by name.</summary>
    /// <param name="element">The element, of any kind.</param>
    /// <param name="name">The member's name.</param>
    /// <returns>The member, or the undefined element when the element is not an object or has no such member.</returns>
    internal static JsonElement Member(JsonElement element, ReadOnlySpan<char> name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var member) ? member : default;

    /// <summary>The string a JSON value is.</summary>
    /// <param name="value">The value, of any kind (undefined for a missing member).</param>
    /// <returns>The string, or null for another kind.</returns>
    internal static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The Int32 a JSON value is.</summary>
    /// <param name="value">The value, of any kind (undefined for a missing member).</param>
    /// <returns>The number, or null for another kind or a number that is not an Int32.</returns>
    internal static int? Number(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    /// <summary>Whether a JSON element is an object stating each named string with its value, read in the rows' order up to the first
    /// difference.</summary>
    /// <param name="element">The element.</param>
    /// <param name="rows">The names and their expected values.</param>
    /// <returns>Whether every row matches.</returns>
    internal static bool States(JsonElement element, params ReadOnlySpan<(string Name, string Value)> rows)
    {
        foreach (var (name, value) in rows)
        {
            if (Text(Member(element, name)) != value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares a JSON string array with an expected ordered list without allocating.</summary>
    /// <param name="array">The JSON array.</param>
    /// <param name="expected">The expected strings.</param>
    /// <returns>Whether both contain the same strings in order.</returns>
    internal static bool SequenceEqual(JsonElement array, ReadOnlySpan<string> expected)
    {
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() != expected.Length)
        {
            return false;
        }

        var i = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !item.ValueEquals(expected[i++]))
            {
                return false;
            }
        }

        return true;
    }

    // A link manifest's path, by the configuration's rule (DependencyConfiguration.ValidPath).
    internal static void CheckPath(string path)
    {
        if (!DependencyConfiguration.ValidPath(path, null))
        {
            throw new InvalidDataException("Paths must be nonempty file/directory names, without embedded linker options.");
        }
    }

    // Repeats a change of a file while a hold on it may pass (Replace).
    private static void Retry(Action change, string path)
    {
        for (var delay = 1; ; delay *= 2)
        {
            try
            {
                change();
                return;
            }
            catch (Exception ex) when (delay <= ReplaceDelayLimitMilliseconds && FileFailures.IsTransientReplaceFailure(ex) && !Directory.Exists(path))
            {
                Thread.Sleep(delay);
            }
        }
    }
}
