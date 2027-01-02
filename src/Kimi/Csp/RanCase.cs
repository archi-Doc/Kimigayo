// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a run keeps of a case as it ends, so that the result is whole when the state and the files of the run are gone: how it ended, each place with its line, and the
// end of its output. Input: the case's outcome (Testing), the Snapshot that was run and the files that its unit read. Output: a RanCase, which everybody reads.
// Invariants: a line comes from the Snapshot alone, never from the disk. What a log does not give is said and fails nothing: what is thrown here would be the case's fault.
// Must not: write a value or a sentence as a window does, or know who asks.

using System.Text;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Testing;

#pragma warning disable SA1402 // A case and its parts are one vocabulary.

namespace Kimi.Csp;

/// <summary>How a case ended. Failed: a <c>$require</c> ended it or a verification failed. NotBegun: nothing of it ran. NotRecovered: it ended without a failure, but not everything of
/// it could be cleared away. NoResult: it told no end, or the runner failed.</summary>
internal enum CaseEnd : byte
{
    Passed,
    Failed,
    Aborted,
    Crashed,
    TimedOut,
    Stopped,
    NotBegun,
    NotRecovered,
    NoResult,
}

/// <summary>A place that a case named.</summary>
/// <param name="File">The source's full path; where it is not known which source is meant, the name that was told.</param>
/// <param name="Line">The line, counted from 1.</param>
/// <param name="Column">The UTF-16 character in it, counted from 1.</param>
/// <param name="Excerpt">The line's text in the state that was run; null where it is not known which source is meant.</param>
/// <param name="Projects">The projects that each have a source of this name, where there are several; else null.</param>
internal sealed record RanPlace(string File, int Line, int Column, DiagnosticExcerptLine? Excerpt, string[]? Projects = null);

/// <summary>A verification that did not hold.</summary>
/// <param name="Told">What the case told of it.</param>
/// <param name="At">Its place.</param>
/// <param name="EndedIt">Whether it is a <c>$require</c>, which ended the case.</param>
internal sealed record RanFailure(TestFailure Told, RanPlace At, bool EndedIt);

/// <summary>What is held of a stream of a case.</summary>
/// <param name="Bytes">How many bytes it wrote, as far as they were kept.</param>
/// <param name="End">The last ones; null where they are not held.</param>
/// <param name="Unread">Why they could not be read; else null.</param>
internal sealed record KeptOutput(long Bytes, byte[]? End, string? Unread = null)
{
    /// <summary>The most UTF-16 units that are held.</summary>
    public const int Maximum = 4_000;

    /// <summary>Gives the last characters, from a line's beginning where one begins there.</summary>
    /// <param name="most">The most UTF-16 units.</param>
    /// <returns>How many bytes they are, and the text.</returns>
    public (int Bytes, string Text) Last(int most)
    {
        var (end, at) = (this.End!, this.End!.Length);
        for (var left = most; at > 0;)
        {
            Rune.DecodeLastFromUtf8(end.AsSpan(0, at), out var rune, out var length);
            if ((left -= rune.Utf16SequenceLength) < 0)
            {
                break;
            }

            at -= length;
        }

        if (at > 0 && end[at - 1] != '\n' && end.AsSpan(at, end.Length - at - 1).IndexOf((byte)'\n') is >= 0 and var next)
        {
            at += next + 1;
        }

        return (end.Length - at, Encoding.UTF8.GetString(end, at, end.Length - at));
    }
}

/// <summary>A case as it ended: its outcome, which is plain data, and what would go with the state and the files of the run.</summary>
/// <param name="Told">The outcome. Its logs are gone with the run's folder.</param>
/// <param name="End">How it ended.</param>
/// <param name="Failures">The first verifications that did not hold.</param>
/// <param name="Abort">Where it aborted; null where it did not, and where no place was told.</param>
/// <param name="Limit">The time that it had, where that ended it, as the setting is written; else null.</param>
/// <param name="Stdout">What it wrote to standard output; null for nothing.</param>
/// <param name="Stderr">What it wrote to standard error; null for nothing.</param>
internal sealed record RanCase(TestOutcome Told, CaseEnd End, RanFailure[] Failures, RanPlace? Abort, string? Limit, KeptOutput? Stdout, KeptOutput? Stderr)
{
    /// <summary>Gets a value indicating whether its process ended by itself.</summary>
    public bool EndedItself => this.Told.Started && this.Told.Termination is "normal" or "abort" or "requireAbort" or "crash";

    /// <summary>Gets what the runner says of it; null for nothing.</summary>
    public string? Runner => string.Join(' ', [.. this.Told.Errors, .. this.Told.Fault is { } fault ? new[] { $"{fault.GetType().Name}: {fault.Message}" } : []]) is { Length: > 0 } said ? said : null;
}

/// <summary>Reads the cases of one run as they end, several at a time.</summary>
/// <param name="snapshot">The state that is run.</param>
/// <param name="unit">The result of its unit's check, which names what it read.</param>
/// <param name="settings">The project's <c>Test</c> settings; null for a program, of which no case is read.</param>
internal sealed class CaseReader(Snapshot snapshot, CheckUnitResult unit, TestSettings? settings)
{
    /// <summary>The most failures of a case that are kept: more than one answer shows.</summary>
    public const int MaximumFailures = 100;

    private const int MaximumHeld = 1_000_000; // Bytes of a run's output, behind which a case that passed keeps their number alone.

    private readonly string folder = Path.GetDirectoryName(snapshot.Input.Value)!;
    private readonly HashSet<string> files = unit.Inputs.Select(static x => x.Path).ToHashSet(SourceIdentity.PathComparer);
    private long held;

    /// <summary>Reads a case that has ended, or that will not begin any more.</summary>
    /// <param name="x">Its outcome.</param>
    /// <returns>The case.</returns>
    public RanCase Read(TestOutcome x)
    {
        var documents = new Dictionary<string, SourceDocument?>(); // Of this case, since a document finds its lines when it is asked.
        var end = x switch
        {
            { Started: true, ExitCode: 0, Fault: null } => CaseEnd.Passed,
            { Termination: "cancelled" } => x.Started ? CaseEnd.Stopped : CaseEnd.NotBegun,
            { Termination: "timeout" } => CaseEnd.TimedOut,
            { Termination: "abort" } => CaseEnd.Aborted,
            { Termination: "crash" } => CaseEnd.Crashed,
            { Termination: "requireAbort" } or { FailureCount: not 0 } => CaseEnd.Failed,
            { Started: false } => CaseEnd.NotBegun,
            { Termination: "normal", Completed: true, Fault: null } => CaseEnd.NotRecovered,
            _ => CaseEnd.NoResult,
        };
        var last = x.Termination == "requireAbort" ? x.Failures.FindLast(y => y.Site.Id == x.TerminationSite) : null;
        return new(
            x,
            end,
            [.. x.Failures.Take(MaximumFailures).Select(y => new RanFailure(y, At(Path.Combine(this.folder, y.Site.File), y.Site.Line, y.Site.Column), y == last))],
            end == CaseEnd.Aborted && x.TerminationLocation is { } place ? Abort(place) : null,
            end == CaseEnd.TimedOut ? settings!.Timeout : null,
            this.Output(x.Stdout, end),
            this.Output(x.Stderr, end));

        // A verification stands in the project's own module; an Abort tells a logical name, which a dependency may have, too. Whose it is the files say that the unit read.
        RanPlace Abort((string File, int Line, int Column) at)
        {
            (string Project, string File)[] meant = [.. this.files.Where(static x => x.EndsWith(Constants.KimiProjectExtension, StringComparison.OrdinalIgnoreCase)).Append(snapshot.Input.Value)
                .Select(y => (Project: Path.GetFileNameWithoutExtension(y), File: Path.GetFullPath(Path.Combine(Path.GetDirectoryName(y)!, at.File)))).Where(y => this.files.Contains(y.File)).DistinctBy(static y => y.File, SourceIdentity.PathComparer)];
            return meant is [var one] ? At(one.File, at.Line, at.Column) : new(at.File, at.Line, at.Column, null, meant is [] ? null : [.. meant.Select(static y => y.Project).Order(StringComparer.Ordinal)]);
        }

        RanPlace At(string path, int line, int column)
        {
            if (!documents.TryGetValue(path, out var document))
            {
                documents[path] = document = snapshot.StateOf(SourceIdentity.FromPath(path))?.Content?.CreateDocument(path);
            }

            var at = new SourcePosition(line - 1, column - 1);
            return new(path, line, column, document is null ? null : DiagnosticOwner.ExcerptLine(document, new(at, at)));
        }
    }

    // A log is a file of the run's; another program may hold it, or the case's own recovery.
    private KeptOutput? Output(string? path, CaseEnd end)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            using var log = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var (length, most) = (log.Length, (KeptOutput.Maximum * 3) + 1); // No UTF-16 unit takes more than three bytes: so a stream that is longer is cut behind one at least.
            var bytes = new byte[Math.Min(length, most)];
            log.Seek(-bytes.Length, SeekOrigin.End);
            log.ReadExactly(bytes);
            bytes = bytes[^new KeptOutput(length, bytes).Last(KeptOutput.Maximum).Bytes..];
            return length == 0 ? null : new(length, Interlocked.Add(ref this.held, bytes.Length) > MaximumHeld && end == CaseEnd.Passed ? null : bytes);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            return new(0, null, ex.Message);
        }
    }
}
