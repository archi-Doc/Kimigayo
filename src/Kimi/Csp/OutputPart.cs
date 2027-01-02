// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>A part of what a program wrote, from a byte of its run's file on. Whether the file is there its opening says, since the folder of a run goes at any time.</summary>
/// <param name="Kept">How many bytes the file has; 0 where it is not there.</param>
/// <param name="From">The byte at which the part begins, counted from 1: the one that was asked for or, where that is inside a letter, the next letter's.</param>
/// <param name="Bytes">What stands there, more than <see cref="First"/> gives; empty behind the end, and null where the file is not there or cannot be read.</param>
/// <param name="Unread">Why it cannot be read; else null.</param>
internal sealed record OutputPart(long Kept, long From, byte[]? Bytes, string? Unread)
{
    /// <summary>The most UTF-16 units of a part.</summary>
    public const int Maximum = 14_000;

    private const int Longest = 4; // Bytes of a letter.

    /// <summary>Reads the file from a byte on.</summary>
    /// <param name="file">The file.</param>
    /// <param name="from">The byte, counted from 1.</param>
    /// <returns>The part.</returns>
    public static OutputPart Read(string file, long from)
    {
        try
        {
            using var output = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var before = (int)Math.Min(Longest - 1, from - 1); // Where a letter that goes over the byte can begin.
            var bytes = new byte[Math.Clamp(output.Length - from + 1, 0, (Maximum * 3) + Longest) + before];
            if (bytes.Length == before)
            {
                return new(output.Length, from, [], null);
            }

            output.Seek(from - 1 - before, SeekOrigin.Begin);
            output.ReadExactly(bytes);
            var at = before;
            for (var i = 0; i < before && at == before; i++)
            {
                _ = Rune.DecodeFromUtf8(bytes.AsSpan(i), out _, out var length);
                at = Math.Max(at, i + length);
            }

            return new(output.Length, from - before + at, bytes[at..], null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(0, from, null, null);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            return new(0, from, null, ex.Message);
        }
    }

    /// <summary>Gives the first characters, to the end of the last line that is whole where one is, and to the file's end where that comes before.</summary>
    /// <param name="most">The most UTF-16 units.</param>
    /// <returns>How many bytes they are, and the text.</returns>
    public (int Bytes, string Text) First(int most)
    {
        var (bytes, end) = (this.Bytes!, 0);
        for (var left = most; end < bytes.Length;)
        {
            Rune.DecodeFromUtf8(bytes.AsSpan(end), out var rune, out var length);
            if ((left -= rune.Utf16SequenceLength) < 0)
            {
                break;
            }

            end += length;
        }

        if (this.From - 1 + end < this.Kept && bytes.AsSpan(0, end).LastIndexOf((byte)'\n') is >= 0 and var last)
        {
            end = last + 1;
        }

        return (end, Encoding.UTF8.GetString(bytes, 0, end));
    }
}
