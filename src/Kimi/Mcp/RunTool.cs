// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using static System.FormattableString;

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
/// <param name="TellsChanges">Whether the answer says what changed on the disk, also where that is nothing. Else the one that read the files behind it does.</param>
/// <param name="Part">What the request reads of a program's output; null for nothing, and where there was none yet.</param>
internal sealed record RunStanding(RunExecution? Run, RunExecution? Own, RunHead? Head, bool TellsChanges, OutputPart? Part = null);

/// <summary>Builds a project's program and runs it or its tests beside the requests (settled design 2.4). The worker takes a run as far as its IR, in its turn; the host goes on with it; and each request has
/// a waiter, which answers at the run's end or after half a minute, with what there is then. A request that names a run needs nothing of the worker.</summary>
/// <param name="client">What the client's tools remember.</param>
/// <param name="executions">The server's runs.</param>
/// <param name="clock">Begins the time that a request waits, for tests; null for half a minute.</param>
internal sealed class RunTool(ClientStates client, Executions executions, Func<Task>? clock = null)
{
    public const string Name = "run";

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"Build a Kimigayo project, run its tests or its program","description":{{McpProtocol.Json(
            "Builds a Kimigayo project and runs its tests (\"kind\":\"test\") or its program (\"program\"), or only builds the program (\"build\"), on the files as they are on the disk now or, with \"at\", on a candidate of try that is in no file yet. " +
            "This starts the project's code with the user's own rights and without a sandbox; one permission covers building, tests and program, and files that the code writes are not managed.\n" +
            "For a candidate send the request that the answer of try on it hands out, with the \"kind\" that you want: \"documents\" tells the person who allows it what the candidate changes.\n" +
            "test: the first line gives the verdict and four counts: tests in all, selected, ended by themselves, passed. Each one that did not pass follows with its place, source line, message, the end of its output and, where two numbers, bool or char are compared, both values. Other values are not shown: write them into the message, as in message: \"\\(name)\". look with {\"want\":\"tests\"} lists the tests.\n" +
            "program: it starts in the project's folder, with nobody at a keyboard. The first line says how it ended and with which exit code, never whether its output is right: that is yours to judge. What it wrote follows, of long output the end; once it has ended, \"start\" reads any part of the first 4 MiB of each stream. After an Abort the exit code is 1 and stderr has its place and reason. When it ends, every process that it started is ended too. Kimi's library cannot read arguments or input yet: \"arguments\" and \"input\" serve a program that reads them through a native library.\n" +
            "build: takes any target of the project, starts nothing of it and says where the executable lies.\n" +
            "An answer comes after 30 seconds at the latest. RUNNING means that the run goes on: ask by its number in \"execution\" until it has ended, or end it with \"stop\". Cancelling a call does not stop a run that has begun.\n" +
            Invariant($"A request that was answered before is not run again as long as its result is kept, the last {Executions.MaximumEnded} of a project: the earlier result is given and says so. Where something besides the sources has changed, such as a data file, run anew with \"again\". Runs in one project folder go one after another. A program has 30 seconds unless \"limit\" says otherwise. A test has 30 seconds unless the project file says otherwise: Test={{Timeout=\"2m\"}}."))}},"inputSchema":{{TryTool.Schema("input", Name)}},"outputSchema":{{TryTool.Schema("output", Name)}},"annotations":{"readOnlyHint":false,"destructiveHint":true,"idempotentHint":false,"openWorldHint":true} }
        """;

    private static readonly FailureWords Refused = new("Nothing was run.", "Send a state's \"project\" with its number as \"at\", or leave out \"at\" and \"documents\" to run the files as they are now.", "NOT RUN, ");

    private static readonly FailureWords NotShown = new("The run stands as it is.", string.Empty, "NOT SHOWN, "); // Of a request about a run, which may have stopped it.

    /// <summary>Takes a call as it is read. Arguments that are wrong, and a number that is not known, are answered at once.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="request">Is cancelled with the call (<see cref="Read"/>).</param>
    /// <param name="envelope">Gives the JSON of a result, from both forms of the answer and whether it is a failure.</param>
    /// <param name="admit">Is asked at the beginning of the turn, and throws the protocol's refusal; null for none.</param>
    /// <returns>The late answer.</returns>
    public LateAnswer Call(JsonElement arguments, CancellationToken request, Func<string, string, bool, string> envelope, Action? admit = null)
    {
        try
        {
            var asked = RunArguments.Read(arguments);
            return this.Read(asked, request, x => Words(x, asked), admit);
        }
        catch (TryException ex)
        {
            return new(null, Task.CompletedTask, () => Failed(ex.Failure, null));
        }

        // A failure tells of no file that changed.
        (string Json, IEnumerable<string>? Named) Words(RunStanding answer, RunArguments asked)
        {
            if (answer.Run is { End: { IsCompleted: true, Result.Fault: McpException refusal } })
            {
                throw refusal;
            }

            try
            {
                var whole = RunAnswer.Of(answer.Run is null ? throw this.Unknown(asked) : answer, asked);
                var (text, json) = AnswerPage.Cut(whole, asked, out var named);
                return (envelope(text, json, false), named.Select(static x => x.File));
            }
            catch (TryException ex)
            {
                return (Failed(ex.Failure with { Released = answer.Head?.Released is { Length: > 0 } gone ? gone : null }, answer.Run), null);
            }
        }

        // A run that was refused never ran, whoever asks for it by its number.
        string Failed(TryFailure failure, RunExecution? run)
        {
            var about = failure.Failure != TryFailureKind.OutcomeUnknown && run is not { End: { IsCompleted: true, Result.Fault: TryException } } && arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("execution", out _);
            var (text, json) = AnswerPage.Cut(failure, about || failure.Failure == TryFailureKind.TooLarge ? NotShown : Refused);
            return envelope(text, json, true);
        }
    }

    /// <summary>Takes a request as it is read.</summary>
    /// <param name="asked">What it asks.</param>
    /// <param name="request">Is cancelled with it: a run that has not had its turn then never begins, and any other goes on.</param>
    /// <param name="words">Gives the JSON of an answer and the changed files that it names, as it names them; null where it says nothing of them.</param>
    /// <param name="admit">Is asked at the beginning of the turn: what it throws ends the run; null for none.</param>
    /// <returns>The late answer.</returns>
    public LateAnswer Read(RunArguments asked, CancellationToken request, Func<RunStanding, (string Json, IEnumerable<string>? Named)> words, Action? admit = null)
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
        var part = default(OutputPart); // By its waiter.
        return new(asked.Execution is null ? Turn : null, Due(), Form);

        // The disk is read here: an answer is formed under the gate.
        async Task Due()
        {
            await Task.WhenAny(execution.End, clock?.Invoke() ?? Task.Delay(Longest, CancellationToken.None)).ConfigureAwait(false);
            if (asked.Start is { } start && AnswerPlace.Read(start) is { List: AnswerPlace.Stdout or AnswerPlace.Stderr } place && executions.ActualOf(execution)?.End is { IsCompleted: true, Result.Result.Program: { } program })
            {
                Volatile.Write(ref part, OutputPart.Read((place.List == AnswerPlace.Stdout ? program.Stdout : program.Stderr).File, place.Item));
            }
        }

        // Whatever it meets ends the run: who waits for that has nothing else but the clock.
        void Turn()
        {
            if (!executions.TakeUp(execution))
            {
                return;
            }

            try
            {
                admit?.Invoke();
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
                var (json, named) = words(new(executions.ActualOf(execution), execution, turn?.Head, tells, Volatile.Read(ref part)));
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
        var candidate = subject.Candidate;
        var (left, wrong) = ApplyDocuments.Compare(asked.Documents ?? [], Array.ConvertAll(subject.Documents, x => TryAnswer.Name(x.Value, folder)), folder);
        if (left is [] && wrong is [])
        {
            return;
        }

        var it = left.Length == 1 ? "it" : "them";
        var message = string.Join(' ', new[]
        {
            left is [] ? null : $"{(candidate ? "Candidate" : "State")} {subject.Number} has {AnswerText.Few(left)} otherwise than the files had {it}{(candidate ? string.Empty : " when they were last read")}, and \"documents\" leaves {it} out.",
            wrong is [] ? null : $"\"documents\" names {AnswerText.Few(Array.ConvertAll(wrong, static x => DiagnosticText.Bound(x).Text))}, which {(candidate ? "candidate" : "state")} {subject.Number} does not have otherwise.",
        }.OfType<string>());
        throw TryException.Refuse(RefusalReason.OtherDocuments, "documents", message, x => x with { Next = RunArguments.Of(subject.Question, subject.Number, subject.Documents) with { Again = asked.Again, Detail = asked.Detail } });
    }

    // What this host does nothing with, and what to do instead.
    private static TryFailure Refusal(PreparationEnd end, RunSubject subject)
    {
        var (target, builds) = (subject.Question.Target, subject.Question.Call is ProgramCall);
        return end switch
        {
            PreparationEnd.NoProgram => new(TryFailureKind.UnsupportedCapability, "The project has \"OutputKind\" \"Library\", so it has no program. try checks it, and run with {\"kind\":\"test\"} runs its tests.", null, "kind"),
            PreparationEnd.NoTarget => new(TryFailureKind.UnsupportedCapability, $"The compiler makes no executable for the target {target}. try checks the project for it.", null, "target"),
            PreparationEnd.NoHost => new(TryFailureKind.UnsupportedCapability, $"This machine does not run the programs of the target {target}{(ExecutionHost.Target is { } own ? $"; it runs those of {own}" : string.Empty)}.{(builds ? " It can build one." : string.Empty)}", null, "target")
            {
                Next = builds ? RunArguments.Of(subject.Question with { Call = new BuildCall() }, subject.Files ? null : subject.Number, subject.Documents) : null,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(end)),
        };
    }

    private TryException Unknown(RunArguments asked)
    {
        var (number, argument) = asked.Execution is { } one ? (one, "execution") : (asked.Again!, "again");
        return new(new(
            TryFailureKind.OutcomeUnknown,
            $"{(executions.CountOf(number) is null ? $"{number} is no run of this server, whose runs begin with {executions.Server}" : $"{number} was let go: of each project the {Executions.MaximumEnded} runs that ended last are kept")}. What became of it is not known here. To run anew send {{\"kind\":\"test\"}} or {{\"kind\":\"program\"}} with the project or the state that you mean.",
            null,
            argument));
    }

    private void Begin(RunArguments asked, int? again, RunExecution execution, Action<Found> tell)
    {
        client.Settle();
        var (stop, at) = (execution.Stop.Token, DateTimeOffset.UtcNow); // The time is before the reading: what was changed before it is in the state.
        var project = client.Select(asked.Project, asked.At, stop);
        var (state, editor) = asked.At is null ? client.Read(project, stop) : (client.Find(asked.At, "at", project), null);
        try
        {
            this.Begin(asked, again, execution, tell, project, state, editor, at);
        }
        catch (TryException ex) when (editor is not null)
        {
            throw new TryException(ex.Failure with { Editor = editor }); // What is missed may stand in an editor.
        }
    }

    // The turn: the state is held and told of before it is asked who answers, for an earlier result ends the wait at once; behind that nothing of the client is touched, since the
    // waiter may tell.
    private void Begin(RunArguments asked, int? again, RunExecution execution, Action<Found> tell, OpenedProject project, HeldState state, EditorView? editor, DateTimeOffset at)
    {
        var (stop, now) = (execution.Stop.Token, asked.At is null);
        var (target, debug) = (ClientStates.Target(asked.Target, project, state.Snapshot), asked.Debug == true);
        Array.ForEach([.. client.Behind(state)], x => x.Runs.Add(execution));
        var kept = client.With([], state);
        var head = new RunHead(ClientStates.Describe(state, kept.Held, editor, null), at, now ? client.Known.ChangedIn(state.Snapshot) : null, kept.Held.Names(kept.Released));
        client.Hold(kept, state, now);
        tell(new(head, state, now ? client.Readings : null));
        var documents = now ? [] : client.DocumentsOf(state, kept.Held, null);
        var subject = new RunSubject(new(project.Input, state.Id, target, debug, asked.Call), now, project.Lineage.IsCandidate(state.Id), at, head.State.Number, documents);
        if (!executions.Ask(execution, subject, again))
        {
            return;
        }

        Require(asked, subject, Path.GetDirectoryName(project.Input.Value)!);
        if (project.Session.Refusal(state.Snapshot, target, asked.Call) is { } end)
        {
            throw new TryException(Refusal(end, subject)); // Also where the program is there: it may be built for another machine.
        }

        if (execution.Program is not { IsWhole: true } program)
        {
            execution.MadeFor = null; // Somebody cleared the folder of the program that was made before.
            (var preparation, execution.Check) = project.Session.PrepareRun(state.Snapshot, target, debug, asked.Call, executions.Host, stop);
            if (preparation.Program is not { } made)
            {
                execution.Catalog = preparation.Catalog;
                executions.Close(execution, new(preparation));
                return;
            }

            program = made;
        }

        executions.Begin(execution, program, new CaseReader(state.Snapshot, execution.Check!.Document.Units[0], program.Tests?.Settings).Read);
    }

    // Reading: the client's count behind this turn's reading of the disk; null where it read nothing.
    private sealed record Found(RunHead Head, HeldState State, int? Reading);
}
