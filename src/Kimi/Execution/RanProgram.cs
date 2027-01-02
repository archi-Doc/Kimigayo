// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a server holds of a program that it has started: from where and into which folder, how long, what it wrote last, and how it ended.
// Input: the bytes of its two streams as they pass (ChildRun), and its end. Output: the same, asked at any time and by anybody, while it runs, too.
// Invariants: the end of a stream is what the program wrote last, however much went before it and whatever of that its file has.
// Must not: judge how it ended, or cut a text.

using System.Diagnostics;
using Kimi.Testing;

#pragma warning disable SA1402 // A program and its streams are one vocabulary.

namespace Kimi.Execution;

/// <summary>A stream of a running program: how much has passed, and its last bytes.</summary>
/// <param name="file">The file that takes its first bytes.</param>
internal sealed class StreamTail(string file)
{
    /// <summary>The most bytes that are held: 10,000 UTF-16 units of a text, none of which takes more than three, and one by which a longer stream is known.</summary>
    public const int Maximum = 30_001;

    private readonly Lock gate = new();
    private readonly byte[] last = new byte[Maximum]; // A ring.
    private long bytes;

    public string File { get; } = file;

    /// <summary>Takes the next bytes.</summary>
    /// <param name="piece">The bytes.</param>
    public void Take(ReadOnlySpan<byte> piece)
    {
        lock (this.gate)
        {
            var kept = piece[^Math.Min(piece.Length, Maximum)..];
            this.bytes += piece.Length;
            var at = (int)((this.bytes - kept.Length) % Maximum);
            var first = Math.Min(kept.Length, Maximum - at);
            kept[..first].CopyTo(this.last.AsSpan(at));
            kept[first..].CopyTo(this.last);
        }
    }

    /// <summary>Gives what has passed by now.</summary>
    /// <returns>How many bytes, and the last of them.</returns>
    public (long Bytes, byte[] End) Read()
    {
        lock (this.gate)
        {
            var at = (int)(this.bytes % Maximum);
            return (this.bytes, this.bytes <= Maximum ? this.last[..(int)this.bytes] : [.. this.last[at..], .. this.last[..at]]);
        }
    }
}

/// <summary>A program that was started.</summary>
/// <param name="executable">The file that was started, as a full path.</param>
/// <param name="folder">The folder of its run.</param>
internal sealed class RanProgram(string executable, string folder)
{
    /// <summary>Gets what bounds a program: how long it runs, how much of its output is kept and how long its processes have to end, as of a case of a project that says nothing of it.</summary>
    public static TestSettings Bounds { get; } = new();

    public string Executable { get; } = executable;

    /// <summary>Gets when it was started, a timestamp of <see cref="Stopwatch"/>.</summary>
    public long Started { get; } = Stopwatch.GetTimestamp();

    public StreamTail Stdout { get; } = new(Path.Combine(folder, "stdout"));

    public StreamTail Stderr { get; } = new(Path.Combine(folder, "stderr"));

    /// <summary>Gets or sets how it ended; null while it runs, and where the host lost it.</summary>
    public ChildResult? End { get; set; }

    /// <summary>Gets how long it has run, or did.</summary>
    public TimeSpan Ran => this.End?.Ran ?? Stopwatch.GetElapsedTime(this.Started);
}
