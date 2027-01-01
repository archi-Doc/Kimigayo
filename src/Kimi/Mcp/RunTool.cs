// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;

#pragma warning disable SA1402 // The tool and what its answer is made of are one unit.

namespace Kimi.Mcp;

/// <summary>What a turn found of the state that its request is about. It is the request's own, also where an earlier run answers.</summary>
/// <param name="State">The state.</param>
/// <param name="At">When it was taken: of the files, when they were read. An earlier run that answers has a time of its own.</param>
/// <param name="Changed">The files that stand otherwise than the client last knew them; null where the state is not the disk's, and of a project that was not told yet.</param>
/// <param name="Released">What is held no longer.</param>
internal sealed record RunHead(CheckedState State, DateTimeOffset At, (string File, bool Was, bool Is)[]? Changed, StateName[] Released);

/// <summary>How a run stands as an answer on it is formed. That shows no number of its own: an answer that came out before it may be still on its way, and who has read this one has not
/// read that.</summary>
/// <param name="Run">The run that answers, which may have been there before; null where this server does not know the number that the request names.</param>
/// <param name="Own">The request's own, or the one that it names.</param>
/// <param name="Head">The request's own part; null where it names a run, and as long as nothing was read for it.</param>
/// <param name="TellsChanges">Whether the answer says what changed on the disk, also where that is nothing. Else the next answer on the files does.</param>
internal sealed record RunStanding(RunExecution? Run, RunExecution? Own, RunHead? Head, bool TellsChanges);

/// <summary>Runs a project's tests beside the requests (settled design 2.4). The worker takes a run as far as its IR, in its turn; the host goes on with it; and each request has
/// a waiter, which answers at the run's end or after half a minute, with what there is then. A request that names a run needs nothing of the worker.</summary>
/// <param name="client">What the client's tools remember.</param>
/// <param name="executions">The server's runs.</param>
/// <param name="clock">Begins the time that a request waits, for tests; null for half a minute.</param>
internal sealed class RunTool(ClientStates client, Executions executions, Func<Task>? clock = null)
{
    public const string Name = "run";

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    private static readonly FailureWords Refused = new("Nothing was run.", "Send a state's \"project\" with its number as \"at\", or leave out \"at\" and \"documents\" to run the files as they are now.", "NOT RUN, ");

    private static readonly FailureWords NotShown = new("The run is not touched by it.", string.Empty, "NOT SHOWN, ");

    /// <summary>Takes a call as it is read. Arguments that are wrong, and a number that is not known, are answered at once.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="request">Is cancelled with the call (<see cref="Read"/>).</param>
    /// <param name="envelope">Gives the JSON of a result, from both forms of the answer and whether it is a failure.</param>
    /// <returns>The late answer.</returns>
    public LateAnswer Call(JsonElement arguments, CancellationToken request, Func<string, string, bool, string> envelope)
    {
        try
        {
            var asked = RunArguments.Read(arguments);
            return this.Read(asked, request, x => Words(x, asked));
        }
        catch (TryException ex)
        {
            return new(null, Task.CompletedTask, () => Failed(ex.Failure));
        }

        // A failure tells of no file that changed.
        (string Json, IEnumerable<string>? Named) Words(RunStanding answer, RunArguments asked)
        {
            try
            {
                var whole = RunAnswer.Of(answer.Run is null ? throw this.Unknown(asked) : answer, asked);
                var (text, json) = AnswerPage.Cut(whole, asked, out var named);
                return (envelope(text, json, false), named.Select(static x => x.File));
            }
            catch (TryException ex)
            {
                return (Failed(ex.Failure with { Released = answer.Head?.Released is { Length: > 0 } gone ? gone : null }), null);
            }
        }

        string Failed(TryFailure failure)
        {
            var (text, json) = AnswerPage.Cut(failure, failure.Failure == TryFailureKind.TooLarge ? NotShown : Refused);
            return envelope(text, json, true);
        }
    }

    /// <summary>Takes a request as it is read.</summary>
    /// <param name="asked">What it asks.</param>
    /// <param name="request">Is cancelled with it: a run that has not had its turn then never begins, and any other goes on.</param>
    /// <param name="words">Gives the JSON of an answer and the changed files that it names, as it names them; null where it says nothing of them.</param>
    /// <returns>The late answer.</returns>
    public LateAnswer Read(RunArguments asked, CancellationToken request, Func<RunStanding, (string Json, IEnumerable<string>? Named)> words)
    {
        var again = asked.Again is null ? null : executions.CountOf(asked.Again);
        var execution = asked.Execution is not null ? executions.Find(asked.Execution) : asked.Again is null || again is not null ? executions.Open(request) : null;
        if (execution is null)
        {
            return new(null, Task.CompletedTask, () => words(new(null, null, null, false)).Json);
        }

        if (asked.Stop == true)
        {
            executions.Stop(execution);
        }

        var found = default(Found); // By its turn, which its own waiter reads alone.
        return new(asked.Execution is null ? Turn : null, Task.WhenAny(execution.End, clock?.Invoke() ?? Task.Delay(Longest, CancellationToken.None)), Form);

        // Whatever it meets ends the run: who waits for that has nothing else but the clock.
        void Turn()
        {
            if (!executions.TakeUp(execution))
            {
                return;
            }

            try
            {
                this.Begin(asked, again, execution, x => Volatile.Write(ref found, x));
            }
            catch (OperationCanceledException) when (execution.Stop.IsCancellationRequested)
            {
                executions.Close(execution, new());
            }
            catch (Exception ex)
            {
                executions.Close(execution, new(Fault: ex));
            }
        }

        // What changed is told only while nothing is known of the files behind the turn's reading: else a newer answer has the last word on them.
        string Form()
        {
            lock (client.Telling)
            {
                var turn = Volatile.Read(ref found);
                var tells = turn is not null && turn.Reading == client.Readings;
                var (json, named) = words(new(executions.ActualOf(execution), execution, turn?.Head, tells));
                if (tells && named is not null)
                {
                    client.Tell(turn!.State, true, named, client.Number());
                }

                return json;
            }
        }
    }

    // Who is asked to allow the call sees each document that the program has otherwise (DECISIONS Q189): only the files as they are now need no list.
    private static void Require(RunArguments asked, RunSubject subject, string folder)
    {
        var (needed, candidate) = (subject.Documents, subject.Candidate);
        var named = Array.ConvertAll(asked.Documents ?? [], x => (Name: DiagnosticText.Bound(x).Text, File: ApplyDocuments.File(x, folder)));
        string[] left = [.. needed.Where(x => !Array.Exists(named, y => y.File == x)).Select(x => TryAnswer.Name(x.Value, folder))];
        string[] wrong = [.. named.Where(x => x.File is not { } file || !needed.Contains(file)).Select(static x => x.Name)];
        if (left is [] && wrong is [])
        {
            return;
        }

        var it = left.Length == 1 ? "it" : "them";
        var message = string.Join(' ', new[]
        {
            left is [] ? null : $"{(candidate ? "Candidate" : "State")} {subject.Number} has {AnswerText.Few(left)} otherwise than the files had {it}{(candidate ? string.Empty : " when they were last read")}, and \"documents\" leaves {it} out.",
            wrong is [] ? null : $"\"documents\" names {AnswerText.Few(wrong)}, which {(candidate ? "candidate" : "state")} {subject.Number} does not have otherwise.",
        }.OfType<string>());
        throw TryException.Refuse(RefusalReason.OtherDocuments, "documents", message, x => x with { Next = RunArguments.Of(subject.Question, subject.Number, subject.Documents) with { Again = asked.Again, Detail = asked.Detail } });
    }

    private TryException Unknown(RunArguments asked)
    {
        var (number, argument) = asked.Execution is { } one ? (one, "execution") : (asked.Again!, "again");
        return new(new(
            TryFailureKind.OutcomeUnknown,
            $"{(executions.CountOf(number) is null ? $"{number} is no run of this server, whose runs begin with {executions.Server}" : $"{number} was let go: of each project the {Executions.MaximumEnded} runs that ended last are kept")}. What became of it is not known here. To run the tests anew send {{\"kind\":\"test\"}} with the project or the state that you mean.",
            null,
            argument));
    }

    // The turn: the state is held and told of before it is asked who answers, for an earlier result ends the wait at once; behind that nothing of the client is touched, since the
    // waiter may tell.
    private void Begin(RunArguments asked, int? again, RunExecution execution, Action<Found> tell)
    {
        client.Settle();
        var (stop, at, now) = (execution.Stop.Token, DateTimeOffset.UtcNow, asked.At is null); // The time is before the reading: what was changed before it is in the state.
        var project = client.Select(asked.Project, asked.At, stop);
        var state = now ? client.StateOf(client.Read(project), project) : client.Find(asked.At!, "at", project);
        var (target, debug) = (ClientStates.Target(asked.Target, project, state.Snapshot), asked.Debug == true);
        Array.ForEach([.. client.Behind(state)], x => x.Runs.Add(execution));
        var kept = client.With([], state);
        var head = new RunHead(ClientStates.Describe(state, kept.Held, now, null), at, now ? client.Known.ChangedIn(state.Snapshot) : null, kept.Held.Names(kept.Released));
        client.Hold(kept, state, now);
        tell(new(head, state, now ? client.Readings : null));
        var documents = now ? [] : client.DocumentsOf(state, kept.Held, null).ToArray();
        var subject = new RunSubject(new(project.Input, state.Id, target, debug, asked.Choice), now, project.Lineage.IsCandidate(state.Id), at, head.State.Number, documents);
        if (!executions.Ask(execution, subject, again))
        {
            return;
        }

        Require(asked, subject, Path.GetDirectoryName(project.Input.Value)!);

        if (execution.Program is not { IsWhole: true } program)
        {
            (var preparation, execution.Check) = project.Session.PrepareRun(state.Snapshot, target, debug, asked.Choice, executions.Host, stop);
            if (preparation.End == PreparationEnd.NoHost)
            {
                throw new TryException(new(TryFailureKind.UnsupportedCapability, $"This machine does not run the programs of the target {target}{(ExecutionHost.Target is { } own ? $"; it runs those of {own}" : string.Empty)}.", null, "target"));
            }

            if (preparation.Program is not { } made)
            {
                execution.Catalog = preparation.Catalog;
                executions.Close(execution, new(preparation));
                return;
            }

            program = made;
        }

        executions.Begin(execution, program, new CaseReader(state.Snapshot, execution.Check!.Document.Units[0], program.Settings.Timeout).Read);
    }

    // Reading: the client's count behind this turn's reading of the disk; null where it read nothing.
    private sealed record Found(RunHead Head, HeldState State, int? Reading);
}
