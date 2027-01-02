// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Execution;
using Kimi.Testing;
using static System.FormattableString;

#pragma warning disable SA1402 // The answer and its parts are one vocabulary.

namespace Kimi.Mcp;

/// <summary>How a run stands. Passed: each selected test ran whole and nothing is to be said of it. NotAccepted: the check did not accept the Test unit. NotRun: this server could not run it.</summary>
internal enum RunOutcome : byte
{
    Passed,
    Failed,
    NoneSelected,
    NotAccepted,
    NotBuilt,
    NotRun,
    Stopped,
    Running,
}

/// <summary>What a run did between the reading of its state and its end, besides running the tests: what it did not do is not named.</summary>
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

/// <summary>What a test wrote to a stream.</summary>
/// <param name="Bytes">How many bytes.</param>
/// <param name="Shown">How many of them, the last ones, <paramref name="Text"/> has; null for all.</param>
/// <param name="Text">The text; null where none is held.</param>
/// <param name="Unread">Why it could not be read; else null.</param>
internal sealed record OutputItem(long Bytes, int? Shown, string? Text, string? Unread)
{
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

            // What is written longer than it is, such as control characters, is shown in part.
            for (var most = whole ? KeptOutput.Maximum : MaximumOutput; ; most /= 2)
            {
                var (bytes, text) = output.Last(most);
                if (OutputItem.Cost(text) <= (whole ? KeptOutput.Maximum : MaximumOutput) * 3 / 2)
                {
                    return new(output.Bytes, bytes == output.Bytes ? null : bytes, text, null);
                }
            }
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

    public AnswerList<LibraryItem>? Libraries { get; init; }

    public string? System { get; init; }

    public int? Processors { get; init; }

    public int? AtATime { get; init; }

    /// <summary>Forms what a run rests on.</summary>
    /// <param name="run">The run.</param>
    /// <param name="built">What its tests ran from.</param>
    /// <param name="anew">Whether it built that itself.</param>
    /// <param name="limits">What the tests could use together.</param>
    /// <param name="detail">How much is shown.</param>
    /// <returns>The evidence.</returns>
    public static EvidenceItem Of(RunExecution run, BuiltProgram built, bool anew, TestLimits limits, OutlineDetail detail)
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
            Libraries = new(built.Libraries.Length, [.. built.Libraries.Take(MaximumLibraries).Select(static x => new LibraryItem(x.Name, x.Sha256))]),
            System = RuntimeInformation.OSDescription,
            Processors = Environment.ProcessorCount,
            AtATime = limits.Jobs,
        };
    }
}

/// <summary>The answer of <c>run</c> on a run of tests, whole or a part of it (<see cref="AnswerPage"/>); <c>run.output.schema.json</c> describes its members. A member that is null is left out.</summary>
internal sealed record RunAnswer
{
    private const int MaximumTests = 40; // That an answer names where none was selected.
    private const int MaximumText = 8_000; // Of the compiler or the system.

    public AnswerPart? Part { get; init; }

    public required RunOutcome Outcome { get; init; }

    /// <summary>Gets the first line of the text: the verdict, what it is of, and the counts.</summary>
    public required string Message { get; init; }

    public required string Execution { get; init; }

    public ExecutionPhase? Phase { get; init; }

    public bool? Stopping { get; init; }

    /// <summary>Gets when the state of the earlier run that answers was taken; null where the request's own run does.</summary>
    public DateTimeOffset? EarlierOf { get; init; }

    /// <summary>Gets when the files were read that the request is about; null where it names a state.</summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Gets the seconds from the reading of the state that was run to the end.</summary>
    public double? Took { get; init; }

    /// <summary>Gets what these have in them besides the tests; null for nothing.</summary>
    public RunStep[]? TookWith { get; init; }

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

        if (end is null && asked.Start is not null)
        {
            throw TryException.Refuse(RefusalReason.BadArgument, "start", $"Run {run.Number} goes on, so it has no result yet in which \"start\" could go on: leave it out.");
        }

        var (subject, check, catalog, detail) = (own.Subject, run.Check, run.Catalog, asked.DetailOf);
        var (preparation, result) = (end?.Preparation, end?.Result);
        RanCase[] cases = end?.Cases ?? [.. run.Ended];
        var outcome = end switch
        {
            null => RunOutcome.Running,
            { Fault: not null } or { Preparation.End: PreparationEnd.NoHost or PreparationEnd.Failed } or { Result.End: RunEnd.Failed } => RunOutcome.NotRun,
            { Preparation.End: PreparationEnd.Rejected } => RunOutcome.NotAccepted,
            { Preparation.End: PreparationEnd.NoneChosen } or { Result.End: RunEnd.NoneChosen } => RunOutcome.NoneSelected,
            { Preparation: not null } or { Result.End: RunEnd.NotBuilt } => RunOutcome.NotBuilt,
            { Result.End: RunEnd.Ran } => Array.TrueForAll(cases, static x => x.End == CaseEnd.Passed) ? RunOutcome.Passed : RunOutcome.Failed,
            _ => RunOutcome.Stopped,
        };

        // Only of what something besides the state had a part in the earlier run is another one: the check says the same every time.
        var earlier = run != own && end?.At < subject!.At && outcome is RunOutcome.Passed or RunOutcome.Failed or RunOutcome.NotBuilt or RunOutcome.Stopped ? run.Subject!.At : default(DateTimeOffset?);
        var ran = outcome is RunOutcome.Passed or RunOutcome.Failed or RunOutcome.Stopped;
        var folder = subject is null ? string.Empty : Path.GetDirectoryName(subject.Question.Project.Value)!;
        var choice = (subject?.Question.Call as TestCall)?.Choice ?? default;
        var counts = catalog is null ? null : new TestCounts(catalog.Cases.Count, catalog.Cases.Count(choice.Takes), cases.Count(static x => x.EndedItself), cases.Count(static x => x.End == CaseEnd.Passed), cases.Count(static x => x is { End: CaseEnd.NotBegun, Runner: null }) is > 0 and var idle && ran && detail != OutlineDetail.Full ? idle : null);
        var checkedUnit = outcome == RunOutcome.NotAccepted ? TryAnswer.Create(check!, subject!.Number, subject.Question.Project, null, null, null) : null;
        var emission = preparation?.Emission;
        var reason = outcome is not (RunOutcome.NotBuilt or RunOutcome.NotRun) ? null : (end?.Fault ?? result?.Fault) is { } fault ? $"{fault.GetType().Name}: {fault.Message}" : preparation?.Text ?? result?.Text;
        var stopping = end is null && run.Stop.IsCancellationRequested;

        // In full all of them, those that did not pass first. Else neither those that passed nor those of which there is nothing to say but that they never began.
        RanCase[] shown = !ran ? [] : detail == OutlineDetail.Full ? [.. cases.OrderBy(static x => x.End == CaseEnd.Passed)] : Array.FindAll(cases, static x => x.End != CaseEnd.Passed && x is not { End: CaseEnd.NotBegun, Runner: null });
        RanCase[] silent = !ran || detail == OutlineDetail.Full ? [] : Array.FindAll(cases, static x => x.End == CaseEnd.Passed && (x.Stdout ?? x.Stderr) is not null);
        var anew = result?.Built is { } program && program.At >= run.Subject!.At; // Else an earlier run built it.
        var took = (ran || outcome == RunOutcome.NotBuilt) && run.Subject is { } begun ? Seconds(end!.At - begun.At) : default(double?);
        (RunStep Step, bool Done)[] steps = [(RunStep.Check, check is not null && run.MadeFor is null), (RunStep.Wait, run.Waited), (RunStep.Build, anew || result?.End == RunEnd.NotBuilt)];
        var first = asked.Start is { } start && AnswerPlace.Read(start) is { List: AnswerPlace.Cases } place ? place.Item : 1;
        var (names, other) = outcome == RunOutcome.NoneSelected ? Names() : ([], false);
        var again = subject is not null && (earlier is not null || outcome == RunOutcome.NotBuilt) ? RunArguments.Of(subject.Question, subject.Files ? null : subject.Number, subject.Documents) with { Again = run.Number } : null;
        NotCheckedItem[] left = ran && result?.Built is not null ? [.. NotChecked(static x => x != UncheckedKind.Execution), .. counts!.Selected == counts.All ? Array.Empty<NotCheckedItem>() : [new(UncheckedKind.Tests, Invariant($"{counts.All - counts.Selected}"), null)], new(UncheckedKind.OtherFiles, null, null), new(UncheckedKind.Surroundings, null, null)] :
            outcome == RunOutcome.NoneSelected ? [.. NotChecked(static x => x == UncheckedKind.Debug)] : [];
        return new()
        {
            Outcome = outcome,
            Message = (earlier is { } then ? $"EARLIER RESULT of {AnswerText.Time(then)}, nothing was run now: " : string.Empty) + Message(),
            Execution = run.Number,
            Phase = end is null ? phase : null,
            Stopping = stopping ? true : null,
            EarlierOf = earlier?.ToLocalTime(),
            ReadAt = subject is { Files: true } ? subject.At.ToLocalTime() : null,
            Took = took,
            TookWith = took is not null && steps.Where(static x => x.Done).Select(static x => x.Step).ToArray() is { Length: > 0 } with ? with : null,
            State = head?.State ?? (subject is null ? null : new(subject.Number, false, subject.Candidate ? true : null)),
            Project = subject is null ? null : SourceIdentity.Spelling(subject.Question.Project.Value),
            Target = subject?.Question.Target is { Length: > 0 } target ? target : null,
            Debug = subject?.Question.Debug,
            Released = head is null or { Released: [] } ? null : head.Released,
            Changed = answer.TellsChanges && head?.Changed is { } changed ? ChangedItem.Of(changed, folder) : null,
            ChangedNotTold = head is { State.Now: true } && !answer.TellsChanges ? true : null,
            Counts = outcome == RunOutcome.NotRun ? null : counts,
            Unit = checkedUnit?.Units[0],
            Diagnostics = checkedUnit?.Diagnostics ?? (emission is null ? null : AnswerList<DiagnosticItem>.Of(emission.Diagnostics.Select(x => DiagnosticItem.Create(x, Array.ConvertAll(emission.Sources, static y => new CheckSourceEntry(y.Path, y.IsInput, null)), folder) with { Units = [CheckMode.Test] }))),
            Reason = reason is null ? null : DiagnosticText.Bound(reason, MaximumText).Text,
            Cases = shown is [] ? null : new(shown.Length, [.. shown.Skip(first - 1).Take(AnswerPage.Maximum / 50).Select(x => CaseItem.Of(x, folder, detail))], first == 1 ? null : first),
            Tests = names is [] ? null : new(names.Length, names[..Math.Min(names.Length, MaximumTests)]),
            OtherCase = other ? true : null,
            Look = names.Length <= MaximumTests ? null : new(SourceIdentity.Spelling(subject!.Question.Project.Value), subject.Question.Target, subject.Question.Debug ? true : null, subject.Number, Want: LookArguments.Tests),
            Printed = silent is [] ? null : new(silent.Length, silent.Sum(static x => (x.Stdout?.Bytes ?? 0) + (x.Stderr?.Bytes ?? 0) + x.Told.OmittedLogBytes)),
            NotChecked = left is [] ? null : AnswerList<NotCheckedItem>.Of(left),
            Evidence = ran && result?.Built is { } built ? EvidenceItem.Of(run, built, anew, result.Limits!, detail) : null,
            Again = again?.Fits(ReadyRequest.MaximumLength) == true ? again : null,
            Next = end is null ? new(Execution: run.Number, Detail: asked.Detail) : null,
        };

        string Message()
        {
            var what = subject is null ? string.Empty : !subject.Files ? $"{(subject.Candidate ? "candidate" : "state")} {subject.Number}" : earlier is not null ? "the files" : $"the files as they were at {AnswerText.Time(subject.At)}";
            var some = counts is null ? string.Empty : Invariant($"{counts.All} in all, {counts.Selected} selected");
            var not = cases.Where(static x => x.End != CaseEnd.Passed).ToArray();
            var all = counts is null ? string.Empty : Invariant($"{some}, {counts.EndedThemselves} ended by {(counts.EndedThemselves == 1 ? "itself" : "themselves")}, {counts.Passed} passed") +
                string.Join(", ", not.CountBy(static x => x.End).OrderBy(static x => x.Key).Select((x, i) => Invariant($"{(i == 0 ? "; " : string.Empty)}{x.Value} {AnswerText.Word(x.Key)}")));
            return outcome switch
            {
                RunOutcome.Passed => $"TESTS PASSED{(counts!.Selected == counts.All ? string.Empty : ", as far as they were selected,")} of {what}: {all}.",
                RunOutcome.Failed => $"TESTS FAILED of {what}: {all}.",
                RunOutcome.NoneSelected when counts!.All == 0 => $"NO TEST SELECTED, which is no pass: the accepted Test unit of {what} has no #Test. Nothing was built or run.",
                RunOutcome.NoneSelected => $"NO TEST SELECTED, which is no pass: {(counts!.All == 1 ? "the only test" : Invariant($"none of the {counts.All} tests"))} of {what} {(counts.All == 1 ? "does not have" : "has")} {(choice.CaseId is { } id ? $"the CaseId {id}" : $"{DiagnosticText.Bound(choice.Filter!).Text} in its full name")}. Nothing was built or run.",
                RunOutcome.NotAccepted => $"{checkedUnit!.Units[0] switch
                {
                    { Outcome: CheckOutcome.Blocked } => $"NOT ACCEPTED (Blocked), so no test of {what} was built or run: an input or the configuration could not be established, so the Test unit was not checked; it has",
                    { Outcome: CheckOutcome.Faulted } => $"NOT ACCEPTED (Faulted), so no test of {what} was built or run: the compiler itself failed, which says nothing about the code; the Test unit has",
                    _ => $"REJECTED, so no test of {what} was built or run: the Test unit has",
                }} {AnswerText.Number(checkedUnit.Errors, "error")}, {AnswerText.Number(checkedUnit.Warnings, "warning")}. Which tests there are is not known.",
                RunOutcome.NotBuilt => $"NOT BUILT, so no test of {what} ran: {some}. The Test unit was accepted, but no program could be made of it.",
                RunOutcome.NotRun => $"NOT RUN: this server could not run the tests{(what.Length == 0 ? string.Empty : " of " + what)}.",
                RunOutcome.Stopped when subject is null => "STOPPED at your request before its turn, which is no pass: nothing was read, built or run.",
                RunOutcome.Stopped when counts is null => $"STOPPED at your request in the check of {what}, which is no pass: nothing was built or run, and which tests there are is not known.",
                RunOutcome.Stopped => $"STOPPED at your request, which is no pass: of the tests of {what}, {all}.",
                _ when phase == ExecutionPhase.Waiting => $"WAITING: run {run.Number} has not begun and nothing was read yet, since an earlier request is still being answered.",
                _ when phase == ExecutionPhase.Behind && Array.Find(run.Before, static x => !x.End.IsCompleted) is { } before => $"WAITING behind run {before.Number}, since one at a time runs in a project folder: of the tests of {what}, {some}, none has begun.",
                _ => $"RUNNING{(stopping ? " still, though it was asked to stop: " : ", no result yet: ")}{phase switch
                {
                    ExecutionPhase.Checking => what.Length == 0 ? "its turn has just begun" : $"the check of {what} goes on",
                    ExecutionPhase.Running => Invariant($"of the tests of {what}, {some}, {cases.Length} have ended, {counts!.Passed} passed{(not is [] ? string.Empty : $"; not passed so far: {AnswerText.Few(Array.ConvertAll(not, static x => $"{DiagnosticText.Bound(x.Told.Test.Name).Text} {AnswerText.Word(x.End).ToUpperInvariant()}"))}")}"),
                    _ => $"the program of the tests of {what} is being built: {some}",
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
