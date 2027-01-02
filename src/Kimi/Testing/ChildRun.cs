// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the run of one child process whose output is kept, for a test case (TestWorker) and for whoever else runs a program so: its two streams into a file each, the wait
// for its end, the end of every process that it leaves, and the grace within which all of that is over (IMPL 20.6.3).
// Input: the child, started, which its caller disposes; where each stream goes and how much of it its file takes; when its time began, its limit and the grace; what
// else reads of it (a case's result channel). Output: what happened, as a ChildResult.
// Invariants: when it returns, the child's job was told to end, and its streams are read to their ends; what is not behind the grace is given up. A read that fails ends
// the child, which would else stand before a full pipe. That a time has passed is the Stopwatch's word alone.
// Must not: put an end into words, judge an exit code, or make or delete a folder.

using System.Diagnostics;

#pragma warning disable SA1402 // A run and what it gives are one vocabulary.

namespace Kimi.Testing;

/// <summary>Where a stream of a child goes.</summary>
/// <param name="File">The file that takes its first bytes, which does not exist.</param>
/// <param name="Receivers">What takes every byte as it passes, before the file does.</param>
internal sealed record ChildOutput(string File, params Action<ReadOnlySpan<byte>>[] Receivers);

/// <summary>What ended the wait for a child: its exit, its limit, its caller's token, or a read of its streams that failed.</summary>
internal enum ChildEnd : byte
{
    Exited,
    Limit,
    Cancelled,
    ReadFailed,
}

/// <summary>What the run of a child came to.</summary>
/// <param name="End">What ended the wait for it.</param>
/// <param name="Ran">How long that took from where its time began.</param>
/// <param name="ExitCode">Its exit code, where it had exited before it was ended; else null.</param>
/// <param name="Recovered">Whether all its processes ended and every read came to its end within the grace.</param>
/// <param name="Failure">What a read failed with, the caller's own before those of the two streams; null where none did.</param>
/// <param name="OmittedOutput">How many bytes of its standard output its file does not have; 0 also where it is not recovered or a read failed, and nobody counted to the end.</param>
/// <param name="OmittedError">The same of its standard error.</param>
/// <param name="GraceLeft">What is left of the grace.</param>
internal sealed record ChildResult(ChildEnd End, TimeSpan Ran, uint? ExitCode, bool Recovered, Exception? Failure, long OmittedOutput, long OmittedError, TimeSpan GraceLeft);

internal static class ChildRun
{
    /// <summary>Runs a started child to its end.</summary>
    /// <param name="child">The child.</param>
    /// <param name="output">Where its standard output goes.</param>
    /// <param name="error">Where its standard error goes.</param>
    /// <param name="fileBytes">How many bytes the file of each takes at most.</param>
    /// <param name="budget">What both may take together with the logs of every other child that has the same one.</param>
    /// <param name="started">When its time began, a timestamp of <see cref="Stopwatch"/>.</param>
    /// <param name="limit">How long it may run from then on, less than the 49 days that a wait can have.</param>
    /// <param name="grace">How long its processes and streams may take to end behind it.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <param name="readers">What else reads of it, async functions alone: one that threw at once would leave the child alone with both files open. Each ends by itself when the child
    /// has ended, by its token at the latest, and where it fails the child is ended.</param>
    /// <returns>What happened.</returns>
    internal static async Task<ChildResult> Run(JobProcess child, ChildOutput output, ChildOutput error, int fileBytes, TestBudget budget, long started, TimeSpan limit, TimeSpan grace, CancellationToken cancellationToken, params Func<CancellationToken, Task>[] readers)
    {
        using var reading = new CancellationTokenSource();
        var stdout = Drain(child.Stdout, output, fileBytes, budget, reading.Token);
        var stderr = Drain(child.Stderr, error, fileBytes, budget, reading.Token);
        Task[] streams = [.. readers.Select(x => x(reading.Token)), stdout, stderr];

        // It runs until its exit, else until a stream fails, the run is cancelled or its limit passes, by the Stopwatch: a wait whose timer ends it early waits again for the
        // rest. The rest is rounded up to a whole millisecond, WaitAsync's unit, which completes at once for less than one, so the loop never spins.
        // A Task, not WhenAny's Task<Task>: SuppressThrowing throws on a Task<TResult> (CA2261).
        var wait = (Task)Task.WhenAny(child.Exited, Failure(streams));
        TimeSpan remaining;
        while (!wait.IsCompleted && !cancellationToken.IsCancellationRequested && (remaining = limit - Stopwatch.GetElapsedTime(started)) > TimeSpan.Zero)
        {
            await wait.WaitAsync(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        var end = child.Exited.IsCompleted ? ChildEnd.Exited : cancellationToken.IsCancellationRequested ? ChildEnd.Cancelled : Stopwatch.GetElapsedTime(started) >= limit ? ChildEnd.Limit : ChildEnd.ReadFailed;
        var ran = Stopwatch.GetElapsedTime(started);
        uint? exitCode = child.Exited.IsCompleted ? child.ExitCode : null;

        // Its remaining descendants end with it even where it exited by itself.
        child.Kill();
        var killed = Stopwatch.GetTimestamp();
        var reads = Task.WhenAll(streams);
        while ((!child.IsRecovered || !reads.IsCompleted) && Stopwatch.GetElapsedTime(killed) < grace)
        {
            await Task.Delay(10, CancellationToken.None).ConfigureAwait(false);
        }

        var recovered = child.IsRecovered && reads.IsCompleted;
        if (!recovered)
        {
            reading.Cancel();
            _ = reads.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        var (whole, left) = (recovered && reads.IsCompletedSuccessfully, grace - Stopwatch.GetElapsedTime(killed));
        return new(end, ran, exitCode, recovered, reads.Exception?.InnerException, whole ? stdout.Result : 0, whole ? stderr.Result : 0, left > TimeSpan.Zero ? left : TimeSpan.Zero);
    }

    // Reads a stream to its end, its first bytes into the file, and counts the others.
    private static async Task<long> Drain(Stream input, ChildOutput target, int remaining, TestBudget budget, CancellationToken cancellationToken)
    {
        await using var output = new FileStream(target.File, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous);
        var buffer = new byte[8192];
        long omitted = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            Array.ForEach(target.Receivers, x => x(buffer.AsSpan(0, read)));
            var keep = budget.Bytes(Math.Min(read, remaining), true);
            await output.WriteAsync(buffer.AsMemory(0, keep), cancellationToken).ConfigureAwait(false);
            remaining -= keep;
            omitted = checked(omitted + read - keep);
        }

        return omitted;
    }

    // A task that completes at the first failure of the tasks, and never when none fails.
    private static Task Failure(params ReadOnlySpan<Task> tasks)
    {
        var failed = new TaskCompletionSource();
        foreach (var task in tasks)
        {
            _ = task.ContinueWith(static (_, state) => ((TaskCompletionSource)state!).TrySetResult(), failed, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return failed.Task;
    }
}
