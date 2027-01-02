// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using Kimi.Testing;
using static System.FormattableString;

#pragma warning disable SA1402 // The answer and its parts are one vocabulary.

namespace Kimi.Mcp;

/// <summary>How a run stands. Passed: each selected test ran whole and nothing is to be said of it. Of a program, Ended and Crashed: it ended by itself, with a code of its own or of the system's;
/// EndedByServer: what it wrote could not be kept. NotAccepted: the check did not accept the unit. NotRun: this server could not run it.</summary>
internal enum RunOutcome : byte
{
    Passed,
    Failed,
    Ended,
    Crashed,
    TimedOut,
    EndedByServer,
    Built,
    NoneSelected,
    NotAccepted,
    NotBuilt,
    NotRun,
    Stopped,
    Running,
}

/// <summary>What a run did between the reading of its state and its end, besides running the tests or the program: what it did not do is not named.</summary>
internal enum RunStep : byte
{
    Check,
    Wait,
    Build,
}

/// <summary>How many tests there are. Of a run that goes on all but the first two are those of now.</summary>
/// <param name="All">All of the project.</param>
/// <param name="Selected">Those that the request takes.</param>
/// <param name="EndedThemselves">Those whose process ended by itself: a failure, an Abort and a crash count, a timeout and a stop do not.</param>
/// <param name="Passed">Those that passed.</param>
/// <param name="NotBegun">Of a run that has ended, those that never began, where they are not listed.</param>
internal sealed record TestCounts(int All, int Selected, int EndedThemselves, int Passed, int? NotBegun);

/// <summary>A verification that did not hold (<see cref="RanFailure"/>). <paramref name="Left"/> and <paramref name="Right"/> are the two values that it compared, as Kimigayo writes them.</summary>
internal sealed record FailureItem(Place At, DiagnosticExcerptLine? Excerpt, string? Expression, string? Left, string? Right, string? Message, bool? MessageCut, string? Phase, bool? EndedTheTest);

/// <summary>Where a test aborted (<see cref="RanCase.Abort"/>); no place where it told none.</summary>
internal sealed record AbortItem(Place? At, DiagnosticExcerptLine? Excerpt, string[]? Projects, string? Phase);

/// <summary>What a test or a program wrote to a stream.</summary>
/// <param name="Bytes">How many bytes.</param>
/// <param name="Shown">How many of them <paramref name="Text"/> has, the last ones but where it begins at <paramref name="From"/>; null for all.</param>
/// <param name="Text">The text; null where none is held or asked for.</param>
/// <param name="Unread">Why it could not be read; else null.</param>
/// <param name="From">In a part, the byte at which <paramref name="Text"/> begins, counted from 1.</param>
/// <param name="Kept">How many of a program's bytes, the first ones, its file has; null for all.</param>
/// <param name="File">That file, where <paramref name="Text"/> does not have all of them.</param>
internal sealed record OutputItem(long Bytes, int? Shown, string? Text, string? Unread, long? From = null, long? Kept = null, string? File = null)
{
    /// <summary>Takes as much of an output as an answer has room for: of what is written longer than it is, such as control characters, less.</summary>
    /// <param name="take">Gives a part of it, and how many bytes that is, by the most UTF-16 units.</param>
    /// <param name="most">The most of them.</param>
    /// <param name="room">The most that they may take (<see cref="Cost"/>).</param>
    /// <returns>The part.</returns>
    public static (int Bytes, string Text) Fit(Func<int, (int Bytes, string Text)> take, int most, int room)
    {
        for (; ;)
        {
            var taken = take(most);
            if (Cost(taken.Text) is var cost && cost <= room)
            {
                return taken;
            }

            most = (int)((long)most * room / cost);
        }
    }

    /// <summary>Gets how much of an answer it takes at most.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The UTF-16 units of the longer form.</returns>
    public static int Cost(string? text) => text is null ? 0 : Math.Max(McpProtocol.Json(text).Length, text.Length + (2 * text.AsSpan().Count('\n')));
}

/// <summary>A test that was selected, as it ended (<see cref="RanCase"/>).</summary>
internal sealed record CaseItem(string Name, string File, int Line, CaseEnd End, double? Seconds, AnswerList<FailureItem>? Failures, AbortItem? Abort, uint? ExitCode, string? Limit, string? Runner, OutputItem? Stdout, OutputItem? Stderr, long? NotKept)
{
    private const int MaximumFailures = 4_000; // UTF-16 units of the failures of a case that an answer shows; twice as many with "full".
    private const int MaximumCase = 14_000; // Of all that grows in it, so that one case has room in an answer.
    private const int MaximumMessage = 1_000;
    private const int MaximumOutput = 1_000; // Of a stream; with "full" all that is held.

    /// <summary>Forms the entry of a case.</summary>
    /// <param name="x">The case.</param>
    /// <param name="folder">The project's folder.</param>
    /// <param name="detail">How much it shows.</param>
    /// <returns>The entry.</returns>
    public static CaseItem Of(RanCase x, string folder, OutlineDetail detail)
    {
        var test = x.Told.Test;
        var (whole, least) = (detail == OutlineDetail.Full, detail == OutlineDetail.Minimal);
        var (stdout, stderr) = least ? default : (Output(x.Stdout), Output(x.Stderr));
        var room = Math.Min(whole ? 2 * MaximumFailures : MaximumFailures, MaximumCase - OutputItem.Cost(stdout?.Text) - OutputItem.Cost(stderr?.Text));
        var failures = new List<FailureItem>();
        foreach (var failure in x.Failures)
        {
            var item = Failure(failure);
            if (least && failures.Contains(item))
            {
                continue; // The same place once more, as in a loop.
            }

            room -= JsonSerializer.Serialize(item, McpJsonContext.Plain.FailureItem).Length;
            if (room < 0 && failures.Count != 0)
            {
                break;
            }

            failures.Add(item);
        }

        return new(
            test.Name,
            test.File,
            test.Line,
            x.End,
            x.End is CaseEnd.NotBegun or CaseEnd.TimedOut ? null : RunAnswer.Seconds(TimeSpan.FromMicroseconds(x.Told.Microseconds)),
            failures.Count == 0 ? null : new((int)Math.Min(int.MaxValue, Math.Max(x.Told.FailureCount, (ulong)x.Failures.Length)), [.. failures]),
            x.End != CaseEnd.Aborted ? null : new(x.Abort is null ? null : At(x.Abort), least ? null : x.Abort?.Excerpt, x.Abort?.Projects, Phase(x.Told.TerminationPhase)),
            x.End == CaseEnd.Crashed ? x.Told.NativeExitCode : null,
            x.Limit,
            x.Runner is null ? null : DiagnosticText.Bound(x.Runner, MaximumMessage).Text,
            stdout,
            stderr,
            least || x.Told.OmittedLogBytes == 0 ? null : x.Told.OmittedLogBytes);

        FailureItem Failure(RanFailure y) => least ? new(At(y.At), null, null, null, null, null, null, Phase(y.Told.Phase), y.EndedIt ? true : null) : new(
            At(y.At),
            y.At.Excerpt,
            DiagnosticText.Bound(y.Told.Site.Expression).Text,
            Value(y, 0),
            Value(y, 1),
            y.Told.Message is null ? null : DiagnosticText.Bound(y.Told.Message, MaximumMessage).Text,
            y.Told.MessageTruncated || y.Told.Message?.Length > MaximumMessage ? true : null,
            Phase(y.Told.Phase),
            y.EndedIt ? true : null);

        OutputItem? Output(KeptOutput? output)
        {
            if (output?.End is null)
            {
                return output is null ? null : new(output.Bytes, null, null, output.Unread);
            }

            var most = whole ? KeptOutput.Maximum : MaximumOutput;
            var (bytes, text) = OutputItem.Fit(output.Last, most, most * 3 / 2);
            return new(output.Bytes, bytes == output.Bytes ? null : bytes, text, null);
        }

        Place At(RanPlace y) => new(TryAnswer.Name(y.File, folder), y.Line, y.Column, null, null);

        static string? Phase(string? phase) => phase == "body" ? null : phase;

        static string? Value(RanFailure y, int side) => y.Told.Values.FindIndex(v => v.Side == side) is >= 0 and var i && y.Told.Values[i] is var (_, kind, width, bits) ? ComparedValue.Of(kind, width, bits) : null;
    }
}

/// <summary>What the tests that passed wrote, where it is not shown.</summary>
/// <param name="Tests">How many of them wrote something.</param>
/// <param name="Bytes">How many bytes.</param>
internal sealed record PrintedItem(int Tests, long Bytes);

internal readonly record struct LibraryItem(string Name, string Sha256);

internal sealed record ExecutableItem(string Path, long Bytes);

/// <summary>What a run rests on: in short, whole, or but for the request that shows it whole not at all.</summary>
/// <param name="Snapshot">The whole identity of the state.</param>
/// <param name="Built">When the program was built.</param>
/// <param name="BuiltFor">The earlier run for which it was; null where this one built it.</param>
/// <param name="Full">The request that shows the rest; null where this is the whole.</param>
internal sealed record EvidenceItem(string? Snapshot = null, DateTimeOffset? Built = null, string? BuiltFor = null, string? Optimization = null, string? Executable = null, RunArguments? Full = null)
{
    private const int MaximumLibraries = 20;

    public string? Kimi { get; init; }

    public string? TataraBuild { get; init; }

    public string? Ir { get; init; }

    /// <summary>Gets the hash of what the program's standard input gave; null for nothing.</summary>
    public string? Input { get; init; }

    public AnswerList<LibraryItem>? Libraries { get; init; }

    public string? System { get; init; }

    public int? Processors { get; init; }

    public int? AtATime { get; init; }

    /// <summary>Forms what a run rests on.</summary>
    /// <param name="run">The run.</param>
    /// <param name="built">What its tests ran from, or its program.</param>
    /// <param name="anew">Whether it built that itself.</param>
    /// <param name="limits">What the tests could use together; null where there are none.</param>
    /// <param name="detail">How much is shown.</param>
    /// <returns>The evidence.</returns>
    public static EvidenceItem Of(RunExecution run, BuiltProgram built, bool anew, TestLimits? limits, OutlineDetail detail)
    {
        var full = new RunArguments(Execution: run.Number, Detail: LookArguments.Full);
        if (detail == OutlineDetail.Minimal)
        {
            return new(Full: full);
        }

        var (_, _, _, _, tatara, _) = built;
        var some = new EvidenceItem(run.Subject!.Question.SnapshotId, new DateTimeOffset(built.At).ToLocalTime(), anew ? null : run.MadeFor, built.Optimization, built.Sha256, full);
        return detail != OutlineDetail.Full ? some : some with
        {
            Full = null,
            Kimi = Workspace.Version,
            TataraBuild = tatara,
            Ir = built.IrSha256,
            Input = run.Subject.Question.Call is ProgramCall { Input: { } input } ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input))) : null,
            Libraries = new(built.Libraries.Length, [.. built.Libraries.Take(MaximumLibraries).Select(static x => new LibraryItem(x.Name, x.Sha256))]),
            System = RuntimeInformation.OSDescription,
            Processors = Environment.ProcessorCount,
            AtATime = limits?.Jobs,
        };
    }
}

/// <summary>The answer of <c>run</c>, whole or a part of it (<see cref="AnswerPage"/>); <c>run.output.schema.json</c> describes its members. A member that is null is left out.</summary>
internal sealed record RunAnswer
{
    private const int MaximumTests = 40; // That an answer names where none was selected.
    private const int MaximumText = 8_000; // Of the compiler or the system.
    private const int MaximumStdout = 10_000; // UTF-16 units of a program's output.
    private const int MaximumStderr = 4_000;
    private const int MaximumSoFar = 1_000; // Of each while it runs.
    private const int MaximumPart = 18_000; // What a part of one takes of an answer.
    private const int MaximumArguments = 300; // Of a program, as JSON; with "full" three times as many.

    public AnswerPart? Part { get; init; }

    public required RunOutcome Outcome { get; init; }

    /// <summary>Gets the first line of the text: the verdict, what it is of, and the counts.</summary>
    public required string Message { get; init; }

    public required string Execution { get; init; }

    public ExecutionPhase? Phase { get; init; }

    public bool? Stopping { get; init; }

    /// <summary>Gets when the state of the earlier run that answers was taken; null where the request's own run does, and while that one goes on.</summary>
    public DateTimeOffset? EarlierOf { get; init; }

    /// <summary>Gets when the files were read that the request is about; null where it names a state.</summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Gets the seconds from the reading of the state that was run to the end.</summary>
    public double? Took { get; init; }

    /// <summary>Gets what these have in them besides the tests or the program; null for nothing.</summary>
    public RunStep[]? TookWith { get; init; }

    /// <summary>Gets the exit code of a program that ended by itself.</summary>
    public uint? ExitCode { get; init; }

    /// <summary>Gets the seconds that a program has run.</summary>
    public double? Ran { get; init; }

    /// <summary>Gets what it was started with, the first arguments; null for none.</summary>
    public AnswerList<string>? Arguments { get; init; }

    /// <summary>Gets how many bytes its standard input gave; null for none.</summary>
    public int? InputBytes { get; init; }

    /// <summary>Gets how long it may run; null where that is the default and did not end it.</summary>
    public string? Limit { get; init; }

    public CheckedState? State { get; init; }

    public string? Project { get; init; }

    public string? Target { get; init; }

    public bool? Debug { get; init; }

    public StateName[]? Released { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    public bool? ChangedNotTold { get; init; }

    public TestCounts? Counts { get; init; }

    public UnitVerdict? Unit { get; init; }

    public AnswerList<DiagnosticItem>? Diagnostics { get; init; }

    /// <summary>Gets what the compiler wrote as it did not build the program, or what this server met as it could not run it.</summary>
    public string? Reason { get; init; }

    public AnswerList<CaseItem>? Cases { get; init; }

    public OutputItem? Stdout { get; init; }

    public OutputItem? Stderr { get; init; }

    public ExecutableItem? Executable { get; init; }

    public AnswerList<string>? Tests { get; init; }

    /// <summary>Gets a value indicating whether the first of <see cref="Tests"/> have the filter with other capital and small letters; null for no.</summary>
    public bool? OtherCase { get; init; }

    /// <summary>Gets the request that lists all tests, where <see cref="Tests"/> does not.</summary>
    public LookArguments? Look { get; init; }

    public PrintedItem? Printed { get; init; }

    public AnswerList<NotCheckedItem>? NotChecked { get; init; }

    public EvidenceItem? Evidence { get; init; }

    /// <summary>Gets the request that runs the same anew; null where nothing asks for it, and where it is too long.</summary>
    public RunArguments? Again { get; init; }

    /// <summary>Gets the request for the result of a run that goes on.</summary>
    public RunArguments? Next { get; init; }

    public static double Seconds(TimeSpan took) => Math.Round(took.TotalSeconds, 3);

    /// <summary>Forms the whole answer.</summary>
    /// <param name="answer">The run, and what the request's turn found.</param>
    /// <param name="asked">The request.</param>
    /// <returns>The answer, with its entries from the asked place on, as many as an answer can hold.</returns>
    /// <exception cref="TryException">The turn refused the request, or it goes on in a result that is not there.</exception>
    public static RunAnswer Of(RunStanding answer, RunArguments asked)
    {
        var (run, own, head) = (answer.Run!, answer.Own!, answer.Head);
        var (phase, end) = (run.Phase, run.End.IsCompleted ? run.End.Result : null); // The phase first: who wrote it wrote the cases before it.
        if (end?.Fault is TryException { Failure: var refusal })
        {
            throw new TryException(refusal);
        }

        // A stream's part is read behind the wait: where the run ended only then, it had no end yet.
        var start = asked.Start is null ? default(AnswerPlace?) : AnswerPlace.Read(asked.Start);
        if (start is { } && (end is null || (start is { List: AnswerPlace.Stdout or AnswerPlace.Stderr } && end.Result?.Program is not null && answer.Part is null)))
        {
            throw TryException.Refuse(RefusalReason.BadArgument, "start", $"Run {run.Number} goes on, so it has no result yet in which \"start\" could go on: leave it out.");
        }

        var (subject, check, catalog, detail) = (own.Subject, run.Check, run.Catalog, asked.DetailOf);
        var (preparation, result) = (end?.Preparation, end?.Result);
        RanCase[] cases = end?.Cases ?? [.. run.Ended];
        var (call, program) = (subject?.Question.Call, end is null ? run.Ran : result?.Program);
        var (stdout, stderr) = program is null ? default : (program.Stdout.Read(), program.Stderr.Read()); // Once: while it runs they grow.
        var outcome = end switch
        {
            null => RunOutcome.Running,
            { Fault: not null } or { Preparation.End: PreparationEnd.Failed } or { Result.End: RunEnd.Failed } => RunOutcome.NotRun,
            { Preparation.End: PreparationEnd.Rejected } => RunOutcome.NotAccepted,
            { Preparation.End: PreparationEnd.NoneChosen } or { Result.End: RunEnd.NoneChosen } => RunOutcome.NoneSelected,
            { Preparation: not null } or { Result.End: RunEnd.NotBuilt } => RunOutcome.NotBuilt,
            { Result.End: RunEnd.Built } => RunOutcome.Built,
            { Result.Program.End: { } its } => its switch
            {
                { End: ChildEnd.Limit } => RunOutcome.TimedOut,
                { End: ChildEnd.Cancelled } => RunOutcome.Stopped,
                { End: ChildEnd.ReadFailed } => RunOutcome.EndedByServer,
                { ExitCode: >= 0xC0000000 and < 0xD0000000 } => RunOutcome.Crashed,
                _ => RunOutcome.Ended,
            },
            { Result.End: RunEnd.Ran } => Array.TrueForAll(cases, static x => x.End == CaseEnd.Passed) ? RunOutcome.Passed : RunOutcome.Failed,
            _ => RunOutcome.Stopped,
        };

        // Who meets a run that began before is told so, where something besides the state had a part in it: the check says the same every time.
        var ran = outcome is RunOutcome.Passed or RunOutcome.Failed or RunOutcome.Ended or RunOutcome.Crashed or RunOutcome.TimedOut or RunOutcome.EndedByServer or RunOutcome.Stopped;
        var before = run != own && (ran || outcome is RunOutcome.NotBuilt or RunOutcome.Built or RunOutcome.Running) ? run.Subject!.At : default(DateTimeOffset?);
        var earlier = end is null ? null : before;
        var folder = subject is null ? string.Empty : Path.GetDirectoryName(subject.Question.Project.Value)!;
        var choice = (call as TestCall)?.Choice ?? default;
        var counts = catalog is null ? null : new TestCounts(catalog.Cases.Count, catalog.Cases.Count(choice.Takes), cases.Count(static x => x.EndedItself), cases.Count(static x => x.End == CaseEnd.Passed), cases.Count(static x => x is { End: CaseEnd.NotBegun, Runner: null }) is > 0 and var idle && ran && detail != OutlineDetail.Full ? idle : null);
        var checkedUnit = outcome == RunOutcome.NotAccepted ? TryAnswer.Create(check!, subject!.Number, subject.Question.Project, null, null, null) : null;
        var emission = preparation?.Emission;
        var reason = outcome is not (RunOutcome.NotBuilt or RunOutcome.NotRun or RunOutcome.EndedByServer) ? null : (end?.Fault ?? result?.Fault ?? program?.End?.Failure) is { } fault ? $"{fault.GetType().Name}: {fault.Message}" : preparation?.Text ?? result?.Text;
        var stopping = end is null && run.Stop.IsCancellationRequested;

        // In full all of them, those that did not pass first. Else neither those that passed nor those of which there is nothing to say but that they never began.
        RanCase[] shown = !ran ? [] : detail == OutlineDetail.Full ? [.. cases.OrderBy(static x => x.End == CaseEnd.Passed)] : Array.FindAll(cases, static x => x.End != CaseEnd.Passed && x is not { End: CaseEnd.NotBegun, Runner: null });
        RanCase[] silent = !ran || detail == OutlineDetail.Full ? [] : Array.FindAll(cases, static x => x.End == CaseEnd.Passed && (x.Stdout ?? x.Stderr) is not null);
        var anew = result?.Built is { } made && made.At >= run.Subject!.At; // Else an earlier run built it.
        var (most, ranFor) = ((call as ProgramCall)?.Limit ?? default, program is null ? 0 : Seconds(program.Ran));
        var limit = AnswerText.Limit(most);
        var message = (before is not { } then ? string.Empty : end?.At < subject!.At ? $"EARLIER RESULT of {AnswerText.Time(then)}, nothing was run now: " : $"ASKED FOR AT {AnswerText.Time(then)}, before your request: ") + Message();
        if (start is { List: >= AnswerPlace.Cases } place && (place.List != AnswerPlace.Cases || call is not TestCall))
        {
            return Written(place);
        }

        var took = (ran || outcome is RunOutcome.NotBuilt or RunOutcome.Built) && run.Subject is { } begun ? Seconds(end!.At - begun.At) : default(double?);
        (RunStep Step, bool Done)[] steps = [(RunStep.Check, check is not null && run.MadeFor is null), (RunStep.Wait, run.Waited), (RunStep.Build, anew || result?.End == RunEnd.NotBuilt)];
        var first = start is { List: AnswerPlace.Cases, Item: var at } ? at : 1;
        var (names, other) = outcome == RunOutcome.NoneSelected ? Names() : ([], false);
        NotCheckedItem[] left = outcome == RunOutcome.Built ? [.. NotChecked(static x => x != UncheckedKind.Execution)] :
            ran && result?.Built is not null ? [.. NotChecked(static x => x != UncheckedKind.Execution), .. counts?.Selected == counts?.All ? Array.Empty<NotCheckedItem>() : [new(UncheckedKind.Tests, Invariant($"{counts!.All - counts.Selected}"), null)], new(UncheckedKind.OtherFiles, null, null), new(UncheckedKind.Surroundings, null, null)] :
            outcome == RunOutcome.NoneSelected ? [.. NotChecked(static x => x == UncheckedKind.Debug)] : [];
        return new()
        {
            Outcome = outcome,
            Message = message,
            Execution = run.Number,
            Phase = end is null ? phase : null,
            Stopping = stopping ? true : null,
            EarlierOf = earlier?.ToLocalTime(),
            ReadAt = subject is { Files: true } ? subject.At.ToLocalTime() : null,
            Took = took,
            TookWith = took is not null && steps.Where(static x => x.Done).Select(static x => x.Step).ToArray() is { Length: > 0 } with ? with : null,
            ExitCode = end is null ? null : program?.End?.ExitCode, // Its run may still be clearing up.
            Ran = program is null ? null : ranFor,
            Arguments = program is not null && call is ProgramCall { Arguments: { Length: > 0 } given } ? First(given, detail == OutlineDetail.Full ? 3 * MaximumArguments : MaximumArguments) : null,
            InputBytes = program is not null && call is ProgramCall { Input: { } input } ? Encoding.UTF8.GetByteCount(input) : null,
            Limit = program is not null && (limit != RanProgram.Bounds.Timeout || outcome is RunOutcome.Running or RunOutcome.TimedOut) ? limit : null,
            State = head?.State ?? (subject is null ? null : new(subject.Number, false, subject.Candidate ? true : null)),
            Project = subject is null ? null : SourceIdentity.Spelling(subject.Question.Project.Value),
            Target = subject?.Question.Target is { Length: > 0 } target ? target : null,
            Debug = subject?.Question.Debug,
            Released = head is null or { Released: [] } ? null : head.Released,
            Changed = answer.TellsChanges && head?.Changed is { } changed ? ChangedItem.Of(changed, folder) : null,
            ChangedNotTold = head is { State.Now: true } && !answer.TellsChanges ? true : null,
            Counts = outcome == RunOutcome.NotRun ? null : counts,
            Unit = checkedUnit?.Units[0],
            Diagnostics = checkedUnit?.Diagnostics ?? (emission is null ? null : AnswerList<DiagnosticItem>.Of(emission.Diagnostics.Select(x => DiagnosticItem.Create(x, Array.ConvertAll(emission.Sources, static y => new CheckSourceEntry(y.Path, y.IsInput, null)), folder) with { Units = [call!.Mode] }))),
            Reason = reason is null ? null : DiagnosticText.Bound(reason, MaximumText).Text,
            Cases = shown is [] ? null : new(shown.Length, [.. shown.Skip(first - 1).Take(AnswerPage.Maximum / 50).Select(x => CaseItem.Of(x, folder, detail))], first == 1 ? null : first),
            Stdout = Tail(program?.Stdout, stdout, MaximumStdout),
            Stderr = Tail(program?.Stderr, stderr, MaximumStderr),
            Executable = result?.Executable is var (path, bytes) ? new(SourceIdentity.Spelling(path), bytes) : null,
            Tests = names is [] ? null : new(names.Length, names[..Math.Min(names.Length, MaximumTests)]),
            OtherCase = other ? true : null,
            Look = names.Length <= MaximumTests ? null : new(SourceIdentity.Spelling(subject!.Question.Project.Value), subject.Question.Target, subject.Question.Debug ? true : null, subject.Number, Want: LookArguments.Tests),
            Printed = silent is [] ? null : new(silent.Length, silent.Sum(static x => (x.Stdout?.Bytes ?? 0) + (x.Stderr?.Bytes ?? 0) + x.Told.OmittedLogBytes)),
            NotChecked = left is [] ? null : AnswerList<NotCheckedItem>.Of(left),
            Evidence = (ran || outcome == RunOutcome.Built) && result?.Built is { } built ? EvidenceItem.Of(run, built, anew, counts is null ? null : result.Limits, detail) : null,
            Again = earlier is not null || outcome == RunOutcome.NotBuilt ? Anew() : null,
            Next = end is null ? new(Execution: run.Number, Detail: asked.Detail) : null,
        };

        static AnswerList<string> First(string[] arguments, int room)
        {
            var longest = room / 2; // Of one; room itself shrinks as they are taken.
            return new(arguments.Length, [.. arguments.Select(x => DiagnosticText.Bound(x, longest).Text).TakeWhile(x => (room -= McpProtocol.Json(x).Length) >= 0)]);
        }

        RunArguments? Anew() => subject is not null && RunArguments.Of(subject.Question, subject.Files ? null : subject.Number, subject.Documents) with { Again = run.Number } is var again && again.Fits(ReadyRequest.MaximumLength) ? again : null;

        // The end of what a program wrote by now.
        OutputItem? Tail(StreamTail? stream, (long Bytes, byte[] End) read, int most)
        {
            if (stream is null || read.Bytes == 0 || detail == OutlineDetail.Minimal)
            {
                return stream is null || read.Bytes == 0 ? null : new(read.Bytes, null, null, null);
            }

            most = end is null && detail != OutlineDetail.Full ? MaximumSoFar : most;
            var (bytes, text) = OutputItem.Fit(new KeptOutput(read.Bytes, read.End).Last, most, most * 11 / 10);
            return bytes == read.Bytes ? new(bytes, null, text, null) : new(read.Bytes, bytes, text, null, Kept: read.Bytes > RanProgram.Bounds.LogBytes ? RanProgram.Bounds.LogBytes : null, File: end is null ? null : SourceIdentity.Spelling(stream.File));
        }

        // A part of it, which stands alone behind the first line.
        RunAnswer Written(AnswerPlace at)
        {
            if (program is null || at.List == AnswerPlace.Cases)
            {
                var what = call switch
                {
                    TestCall => "is one of tests, whose output stands with each case: \"cases:1\"",
                    BuildCall => "only built its program, which wrote nothing",
                    _ when program is null => "did not start its program, which wrote nothing",
                    _ => "is one of a program, which has no cases: \"stdout:1\" and \"stderr:1\" read what it wrote",
                };
                throw TryException.Refuse(RefusalReason.BadArgument, "start", $"Run {run.Number} {what}.");
            }

            var (error, part) = (at.List == AnswerPlace.Stderr, answer.Part!);
            var bytes = error ? stderr.Bytes : stdout.Bytes;
            if (part is { Bytes: null, Unread: null })
            {
                throw new TryException(new(TryFailureKind.NoLongerKept, $"What run {run.Number} wrote is not held any more but for its end.", null, "start") { Next = Anew() });
            }

            if (part.Unread is null && part.From > part.Kept)
            {
                throw TryException.Refuse(RefusalReason.StartPastTheEnd, "start", (part.Kept == bytes ? Invariant($"{at.Name} has {AnswerText.Number(bytes, "byte")}") : Invariant($"Of {at.Name} the first {part.Kept:N0} of {bytes:N0} bytes are kept")) + Invariant($", and \"start\" names byte {at.Item:N0}."));
            }

            var (shown, text) = part.Unread is null ? OutputItem.Fit(part.First, OutputPart.Maximum, MaximumPart) : default;
            var (item, next) = (new OutputItem(bytes, shown, text, part.Unread, part.From), part.From + shown);
            return new()
            {
                Outcome = outcome,
                Message = message,
                Execution = run.Number,
                Part = new(at.ToString(), next > part.Kept ? null : new RunArguments(Execution: run.Number, Start: (at with { Item = (int)next }).ToString())),
                Stdout = error ? null : item,
                Stderr = error ? item : null,
            };
        }

        string Message()
        {
            var what = subject is null ? string.Empty : !subject.Files ? $"{(subject.Candidate ? "candidate" : "state")} {subject.Number}" : earlier is not null ? "the files" : $"the files as they were at {AnswerText.Time(subject.At)}";
            var some = counts is null ? string.Empty : Invariant($"{counts.All} in all, {counts.Selected} selected");
            var not = cases.Where(static x => x.End != CaseEnd.Passed).ToArray();
            var all = counts is null ? string.Empty : Invariant($"{some}, {counts.EndedThemselves} ended by {(counts.EndedThemselves == 1 ? "itself" : "themselves")}, {counts.Passed} passed") +
                string.Join(", ", not.CountBy(static x => x.End).OrderBy(static x => x.Key).Select((x, i) => Invariant($"{(i == 0 ? "; " : string.Empty)}{x.Value} {AnswerText.Word(x.Key)}")));
            var (tests, build) = (call is not (ProgramCall or BuildCall), call is BuildCall);
            var (unit, it) = (tests ? "Test" : "Product", $"the program of {what}");
            var none = $"no {(tests ? "test" : "program")} of {what}";
            var wrote = (stdout.Bytes, stderr.Bytes) switch
            {
                (0, 0) => "nothing",
                (0, var errors) => $"nothing to stdout, {AnswerText.Number(errors, "byte")} to stderr",
                (var output, var errors) => $"{AnswerText.Number(output, "byte")} to stdout, {(errors == 0 ? "none" : Invariant($"{errors:N0}"))} to stderr",
            };
            wrote += program?.End?.Recovered == false ? $", and its processes had not all ended {RanProgram.Bounds.RecoveryGrace} later" : string.Empty;
            var (lasted, code) = (AnswerText.Seconds(ranFor), AnswerText.Code(program?.End?.ExitCode ?? 0));
            return outcome switch
            {
                RunOutcome.Ended => $"ENDED with exit code {code}{(code == "1" && stderr.Bytes != 0 ? ", as an Abort ends" : string.Empty)}: {it} ran {lasted} and wrote {wrote}.",
                RunOutcome.Crashed when program!.End!.ExitCode == JobProcess.DllNotFound && stdout.Bytes + stderr.Bytes == 0 => $"CRASHED with exit code {code}: Windows did not find a DLL that {it} needs, so nothing of it ran. It was started as {SourceIdentity.Spelling(program.Executable)} in {SourceIdentity.Spelling(folder)}: Windows looks beside that file, in the project's folder and in PATH, not in bin/{subject!.Question.Target}.",
                RunOutcome.Crashed => $"CRASHED with exit code {code}: {it} had run {lasted} and written {wrote}.",
                RunOutcome.TimedOut => $"TIMED OUT: {it} was ended after {limit}, its limit, and had written {wrote}. Where it stood is not known. If it should have ended by then, print where it is{(most.TotalDays > 0.1 ? string.Empty : $"; if it needs longer, send \"limit\":\"{AnswerText.Limit(most * 10)}\"")}.",
                RunOutcome.EndedByServer => $"ENDED BY THIS SERVER after {lasted}, since what it wrote could not be kept: {it} had written {wrote}. How it would have ended is not known.",
                RunOutcome.Built => $"BUILT, not started{(anew || run.MadeFor is null ? string.Empty : $", by run {run.MadeFor} at {AnswerText.Time(result!.Built!.At)}")}: {it}{(subject!.Question.Target == ExecutionHost.Target ? string.Empty : $" for {subject.Question.Target}, which this machine does not run")}.",
                RunOutcome.Passed => $"TESTS PASSED{(counts!.Selected == counts.All ? string.Empty : ", as far as they were selected,")} of {what}: {all}.",
                RunOutcome.Failed => $"TESTS FAILED of {what}: {all}.",
                RunOutcome.NoneSelected when counts!.All == 0 => $"NO TEST SELECTED, which is no pass: the accepted Test unit of {what} has no #Test. Nothing was built or run.",
                RunOutcome.NoneSelected => $"NO TEST SELECTED, which is no pass: {(counts!.All == 1 ? "the only test" : Invariant($"none of the {counts.All} tests"))} of {what} {(counts.All == 1 ? "does not have" : "has")} {(choice.CaseId is { } id ? $"the CaseId {id}" : $"{DiagnosticText.Bound(choice.Filter!).Text} in its full name")}. Nothing was built or run.",
                RunOutcome.NotAccepted => $"{checkedUnit!.Units[0] switch
                {
                    { Outcome: CheckOutcome.Blocked } => $"NOT ACCEPTED (Blocked), so {none} was {(build ? "built" : "built or run")}: an input or the configuration could not be established, so the {unit} unit was not checked; it has",
                    { Outcome: CheckOutcome.Faulted } => $"NOT ACCEPTED (Faulted), so {none} was {(build ? "built" : "built or run")}: the compiler itself failed, which says nothing about the code; the {unit} unit has",
                    _ => $"REJECTED, so {none} was {(build ? "built" : "built or run")}: the {unit} unit has",
                }} {AnswerText.Number(checkedUnit.Errors, "error")}, {AnswerText.Number(checkedUnit.Warnings, "warning")}.{(tests ? " Which tests there are is not known." : string.Empty)}",
                RunOutcome.NotBuilt => $"NOT BUILT, so {(build ? $"there is {none}" : $"{none} ran")}{(tests ? $": {some}" : string.Empty)}. The {unit} unit was accepted, but no program could be made of it.",
                RunOutcome.NotRun => $"NOT RUN: this server could not {(build ? "build" : "run")} {(subject is null ? "it" : tests ? $"the tests of {what}" : it)}.",
                RunOutcome.Stopped when subject is null => "STOPPED at your request before its turn, which is no pass: nothing was read, built or run.",
                RunOutcome.Stopped when program is not null => $"STOPPED at your request: {it} had run {lasted} and written {wrote}. Where it stood is not known.",
                RunOutcome.Stopped when !tests => $"STOPPED at your request before {it} {(build ? "was built" : "began")}.",
                RunOutcome.Stopped when counts is null => $"STOPPED at your request in the check of {what}, which is no pass: nothing was built or run, and which tests there are is not known.",
                RunOutcome.Stopped => $"STOPPED at your request, which is no pass: of the tests of {what}, {all}.",
                _ when phase == ExecutionPhase.Waiting => $"WAITING: run {run.Number} has not begun and nothing was read yet, since an earlier request is still being answered.",
                _ when phase == ExecutionPhase.Behind && Array.Find(run.Before, static x => !x.End.IsCompleted) is { } before => $"WAITING behind run {before.Number}, since one at a time runs in a project folder: {(tests ? $"of the tests of {what}, {some}, none has begun" : $"{it} {(build ? "is not built yet" : "has not begun")}")}.",
                _ => $"RUNNING{(stopping ? " still, though it was asked to stop: " : ", no result yet: ")}{phase switch
                {
                    ExecutionPhase.Checking => what.Length == 0 ? "its turn has just begun" : $"the check of {what} goes on",
                    ExecutionPhase.Running when program is not null => $"{it} has run {lasted} of its limit of {limit} and has written {wrote}",
                    ExecutionPhase.Running => Invariant($"of the tests of {what}, {some}, {cases.Length} have ended, {counts!.Passed} passed{(not is [] ? string.Empty : $"; not passed so far: {AnswerText.Few(Array.ConvertAll(not, static x => $"{DiagnosticText.Bound(x.Told.Test.Name).Text} {AnswerText.Word(x.End).ToUpperInvariant()}"))}")}"),
                    _ => tests ? $"the program of the tests of {what} is being built: {some}" : $"{it} is being built",
                }}.",
            };
        }

        // The names to choose from: where the filter has other capital and small letters than some of them, these first.
        (string[] Names, bool OtherCase) Names()
        {
            var all = catalog!.Cases.Select(static x => DiagnosticText.Bound(x.Name).Text).ToArray();
            var near = choice.Filter is { } filter ? Array.FindAll(all, x => x.Contains(filter, StringComparison.OrdinalIgnoreCase)) : [];
            return ([.. near, .. all.Where(x => !near.Contains(x))], near is not []);
        }

        IEnumerable<NotCheckedItem> NotChecked(Func<UncheckedKind, bool> which) => check!.NotChecked([]).Where(x => which(x.Kind)).Select(static x => new NotCheckedItem(x.Kind, x.Name, x.Known ? null : false));
    }
}
