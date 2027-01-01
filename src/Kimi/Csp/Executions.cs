// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the runs of one server: what was asked of each, how far it is, how it ended, which one answers a question that was asked before, and how long each is kept.
// Input: a number for a request as it is read, its question, its program and the reader of its cases from the worker, and the host that runs them. Output: a RunExecution, which everybody reads.
// Invariants: each one ends, and once (Close), whatever goes wrong; its End comes last, when its processes are gone and what was let go for it is deleted. Of the runs in one
// project's folder one goes on at a time, in the order of their turns. A folder of the host's is deleted when no execution names it any more. The gate is asked for last of all
// locks, and nothing is awaited under it; who waits for an end goes on elsewhere. It stands in no project, which is forgotten with its last state, and in no client.
// Must not: read a project, hold a compilation or a Session, or know a window or a protocol.

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Kimi.Checking;
using Kimi.Execution;
using Kimi.Testing;

#pragma warning disable SA1402 // The list and what it lists are one vocabulary.

namespace Kimi.Csp;

/// <summary>What is asked of a run. Two requests that ask the same have one result, until one of them asks for another.</summary>
/// <param name="Project">The project file, or the lone <c>.kimi</c>: one content in two folders is two questions.</param>
/// <param name="SnapshotId">The whole identity of the state.</param>
/// <param name="Target">The target.</param>
/// <param name="Debug">The <c>Debug</c> setting.</param>
/// <param name="Choice">The cases.</param>
internal sealed record RunQuestion(SourceIdentity Project, string SnapshotId, string Target, bool Debug, TestChoice Choice);

/// <summary>What one execution is about.</summary>
/// <param name="Question">The question.</param>
/// <param name="Files">Whether the state was the files on the disk, read for it; else it was one that an answer had shown.</param>
/// <param name="At">When the state was taken.</param>
internal sealed record RunSubject(RunQuestion Question, bool Files, DateTimeOffset At);

/// <summary>What an execution is at. Waiting: the requests before it are not answered, and nothing was read for it. Behind: another one runs in the project's folder.</summary>
internal enum ExecutionPhase : byte
{
    Waiting,
    Checking,
    Behind,
    Building,
    Running,
}

/// <summary>How an execution ended: by a preparation that gave no program, by a run, or by a fault, a refusal of the window's too; none of them where it was stopped before.</summary>
internal sealed record ExecutionEnd(Preparation? Preparation = null, RunResult? Result = null, Exception? Fault = null)
{
    /// <summary>Gets when it ended.</summary>
    public DateTimeOffset At { get; } = DateTimeOffset.UtcNow;

    /// <summary>Gets the chosen cases of a run in the catalog's order, those that never began among them.</summary>
    public RanCase[] Cases { get; init; } = [];
}

/// <summary>One run, from the reading of its request on. <see cref="Executions"/> alone writes it, but for its check.</summary>
/// <param name="count">Which one of the server it is, from 1.</param>
/// <param name="number">The number that names it and the server.</param>
/// <param name="request">Is cancelled with the request that began it.</param>
internal sealed class RunExecution(int count, string number, CancellationToken request)
{
    private readonly TaskCompletionSource<ExecutionEnd> end = new(TaskCreationOptions.RunContinuationsAsynchronously); // Who ends it may hold a lock.
    private volatile ExecutionPhase phase;

    public int Count { get; } = count;

    public string Number { get; } = number;

    public CancellationToken Request { get; } = request;

    /// <summary>Gets what stops it, and tells whether it was asked to stop: it ends where it is, and generation does not hear it.</summary>
    public CancellationTokenSource Stop { get; } = new();

    /// <summary>Gets or sets what it is about; null before its turn.</summary>
    public RunSubject? Subject { get; set; }

    public ExecutionPhase Phase
    {
        get => this.phase;
        set => this.phase = value;
    }

    /// <summary>Gets the cases that have ended so far.</summary>
    public ConcurrentQueue<RanCase> Ended { get; } = [];

    /// <summary>Gets or sets the result of its unit's check; null where there was none.</summary>
    public SnapshotCheck? Check { get; set; }

    /// <summary>Gets how it ended, or will.</summary>
    public Task<ExecutionEnd> End => this.end.Task;

    /// <summary>Gets a value indicating whether it answers who asks the same: it goes on, or its end says something of the tests. A stop says
    /// something where a case had ended before it.</summary>
    public bool IsAnswer => !this.End.IsCompleted || (this.End.Result is var how && how.Fault is null && how.Result?.End != RunEnd.Failed &&
        how.Preparation?.End is not (PreparationEnd.NoHost or PreparationEnd.Failed) && this.Check?.Document.Outcome != CheckOutcome.Faulted &&
        !(how is { Preparation: null, Result: null or { End: RunEnd.Stopped } } && this.Ended.All(static x => x.End is CaseEnd.Stopped or CaseEnd.NotBegun)));

    /// <summary>Gets or sets the one that answers in its place, asked under the gate (<see cref="Executions.ActualOf"/>).</summary>
    public RunExecution? Actual { get; set; }

    /// <summary>Gets or sets the program, as long as its folder is kept.</summary>
    public PreparedProgram? Program { get; set; }

    /// <summary>Gets or sets the folder of its run, as long as it is kept.</summary>
    public string? Output { get; set; }

    /// <summary>Gets or sets how many bytes its two folders had as it ended.</summary>
    public long Size { get; set; }

    public IEnumerable<string> Folders => new[] { this.Program?.Folder, this.Output }.OfType<string>();

    public void Finish(ExecutionEnd how) => this.end.TrySetResult(how);
}

/// <summary>The runs of one server (SPEC 23.5; settled design 2.4, 6.6).</summary>
/// <param name="host">The server's host, which goes with them.</param>
internal sealed class Executions(ExecutionHost host) : IAsyncDisposable
{
    private const int MaximumEnded = 16; // Of each project.
    private const int ServerDigits = 4;

    private readonly Lock gate = new();
    private readonly List<RunExecution> all = []; // In the order of their counts.
    private readonly string server = RandomNumberGenerator.GetHexString(ServerDigits, lowercase: true) + "-";
    private int count;
    private bool disposed;

    public ExecutionHost Host { get; } = host;

    /// <summary>Gets how many bytes the folders of a project's ended executions may have together.</summary>
    public long MaximumBytes { get; init; } = 1L << 30;

    /// <summary>Gets how long the end of the server waits for what runs: a case that is stopped ends with its process, at the latest behind its RecoveryGrace.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Stops all, and lets the host go behind the last. Where one does not end in time the host stays: its processes end with this one, and its folder is the next server's.</summary>
    /// <returns>The end.</returns>
    public async ValueTask DisposeAsync()
    {
        Task ends;
        lock (this.gate)
        {
            this.disposed = true;
            Array.ForEach([.. this.all], this.Stop);
            ends = Task.WhenAll(this.all.Select(static x => x.End));
        }

        await ends.WaitAsync(this.Patience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (ends.IsCompleted)
        {
            this.Host.Dispose();
        }
    }

    /// <summary>Lists a run as its request is read, before its turn.</summary>
    /// <param name="request">Is cancelled with the request.</param>
    /// <returns>The execution; behind the end of the server one that has ended.</returns>
    public RunExecution Open(CancellationToken request)
    {
        lock (this.gate)
        {
            var execution = new RunExecution(++this.count, this.server + this.count.ToString(CultureInfo.InvariantCulture), request);
            this.all.Add(execution);
            if (this.disposed)
            {
                this.Stop(execution);
            }

            return execution;
        }
    }

    /// <summary>Finds an execution by its number.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The execution; null where this server has not given the number, or has let the execution go: its outcome is not known.</returns>
    public RunExecution? Find(string number)
    {
        lock (this.gate)
        {
            return this.all.Find(x => x.Number == number);
        }
    }

    /// <summary>Gets which execution of this server a number names, kept or not.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The count, or null where this server has not given the number.</returns>
    public int? CountOf(string number)
    {
        lock (this.gate)
        {
            return number.StartsWith(this.server, StringComparison.Ordinal) && int.TryParse(number.AsSpan(this.server.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var given) && given >= 1 && given <= this.count ? given : null;
        }
    }

    /// <summary>Gets the execution that answers for another one.</summary>
    /// <param name="execution">The execution.</param>
    /// <returns>That one, or the earlier one that its question has (<see cref="Ask"/>).</returns>
    public RunExecution ActualOf(RunExecution execution)
    {
        lock (this.gate)
        {
            return execution.Actual ?? execution;
        }
    }

    /// <summary>Begins the turn of an execution.</summary>
    /// <param name="execution">The execution.</param>
    /// <returns>Whether there is something to do: it was not stopped, and its request was not cancelled, of which nobody has the number.</returns>
    public bool TakeUp(RunExecution execution)
    {
        lock (this.gate)
        {
            if (execution.Request.IsCancellationRequested)
            {
                this.Stop(execution);
            }

            if (execution.End.IsCompleted)
            {
                return false;
            }

            execution.Phase = ExecutionPhase.Checking;
            return true;
        }
    }

    /// <summary>Says what an execution is about, and finds the last one that answers it (<see cref="RunExecution.IsAnswer"/>): the later one ends with that one and as it.</summary>
    /// <param name="execution">The execution, in its turn.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="again">The count of the result that is not wanted any more, or null: one that came behind it is the answer, so that a repeated request runs once.</param>
    /// <returns>Whether it runs itself. Behind an earlier one it has that one's program and check then, if the program is still kept.</returns>
    /// <exception cref="OperationCanceledException">It was stopped meanwhile.</exception>
    public bool Ask(RunExecution execution, RunSubject subject, int? again)
    {
        RunExecution earlier;
        lock (this.gate)
        {
            execution.Stop.Token.ThrowIfCancellationRequested(); // From here on a stop is the other one's.
            execution.Subject = subject;
            if (this.all.FindLast(x => x != execution && x.Actual is null && x.Subject?.Question == subject.Question && x.IsAnswer) is not { } last)
            {
                return true;
            }

            if (last.End.IsCompleted && again >= last.Count)
            {
                (execution.Program, execution.Check) = (last.Program, last.Check);
                return true;
            }

            execution.Actual = earlier = last;
        }

        _ = Follow();
        return false;

        async Task Follow() => execution.Finish(await earlier.End.ConfigureAwait(false));
    }

    /// <summary>Runs a program, behind those that run in its project's folder already. It goes on elsewhere.</summary>
    /// <param name="execution">The execution, in its turn.</param>
    /// <param name="program">The program.</param>
    /// <param name="read">Reads a case as it ends, several at a time, and one that never began. Behind the end of the run nobody has it any more.</param>
    public void Begin(RunExecution execution, PreparedProgram program, Func<TestOutcome, RanCase> read)
    {
        Task[] earlier;
        lock (this.gate)
        {
            // All of them, not the last alone: one that is stopped while it waits ends before the one that it waits for.
            earlier = [.. this.all.Where(x => x != execution && x.Phase >= ExecutionPhase.Behind && !x.End.IsCompleted && SourceIdentity.PathComparer.Equals(x.Program?.Directory, program.Directory)).Select(static x => x.End)];
            (execution.Program, execution.Phase) = (program, earlier.Length == 0 ? ExecutionPhase.Building : ExecutionPhase.Behind);
        }

        _ = Task.Run(Run);

        async Task Run()
        {
            ExecutionEnd end;
            try
            {
                await Task.WhenAll(earlier).WaitAsync(execution.Stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                var result = await this.Host.Run(program, execution.Subject!.Question.Choice, Began, x => execution.Ended.Enqueue(read(x)), execution.Stop.Token).ConfigureAwait(false);
                var ended = execution.Ended.ToDictionary(static x => x.Told);
                end = new(Result: result) { Cases = Array.ConvertAll(result.Cases, x => ended.GetValueOrDefault(x) ?? read(x)) };
            }
            catch (Exception ex)
            {
                end = new(Fault: ex);
            }

            this.Close(execution, end);
        }

        void Began(RunPhase phase) => execution.Phase = phase == RunPhase.Building ? ExecutionPhase.Building : ExecutionPhase.Running;
    }

    /// <summary>Stops an execution, or the one that answers for it. One that waits for its turn ends at once; any other ends where it is, and not before this returns.</summary>
    /// <param name="execution">The execution; one that has ended stays as it is.</param>
    public void Stop(RunExecution execution)
    {
        lock (this.gate)
        {
            execution = execution.Actual ?? execution;
            if (execution.End.IsCompleted)
            {
                return;
            }

            _ = execution.Stop.CancelAsync(); // What hears it does so elsewhere.
            if (execution.Phase == ExecutionPhase.Waiting)
            {
                this.Close(execution, new());
            }
        }
    }

    /// <summary>Ends an execution. What is then too much of its project goes: of the ended ones the one that ended first, and the folders of those behind which the newer ones fill the room.</summary>
    /// <param name="execution">The execution.</param>
    /// <param name="end">How it ended.</param>
    public void Close(RunExecution execution, ExecutionEnd end)
    {
        try
        {
            execution.Output = end.Result?.Folder;
            execution.Size = execution.Folders.Sum(ServerFolder.Size);
            string[] gone;
            lock (this.gate)
            {
                gone = this.LetGo(execution);
            }

            Array.ForEach(gone, ServerFolder.Drop);
        }
        finally
        {
            execution.Finish(end); // Whatever happened: those that wait for it, and for its project's folder, have nothing else.
        }
    }

    // The folders that no execution names any more, once the one given has ended. That one is the last: it may have begun before the others.
    private string[] LetGo(RunExecution execution)
    {
        var project = execution.Subject?.Question.Project; // Those without one never had a folder.
        RunExecution[] ended = [.. this.all.Where(x => x != execution && x.Actual is null && x.End.IsCompleted && x.Subject?.Question.Project == project).OrderBy(static x => x.End.Result.At), execution];
        string[] named = [.. ended.SelectMany(static x => x.Folders)];
        var (kept, gone) = (ended.TakeLast(MaximumEnded).Reverse(), ended.SkipLast(MaximumEnded).ToHashSet());
        this.all.RemoveAll(x => gone.Contains(x.Actual ?? x));
        var bytes = 0L;
        foreach (var (nth, one) in kept.Index())
        {
            bytes += one.Size; // A program that several have counts for each.
            if (nth != 0 && bytes > this.MaximumBytes)
            {
                (one.Program, one.Output) = (null, null);
            }
        }

        return [.. named.Except(this.all.SelectMany(static x => x.Folders))];
    }
}
