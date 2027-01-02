// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Testing;
using static System.FormattableString;

namespace Kimi.Mcp;

/// <content>The text form of an answer of <c>run</c>. What a program, the compiler or the system wrote is never at the beginning of a line: so none of it can be read as this server's word.</content>
internal static partial class AnswerText
{
    /// <summary>Writes an answer of <c>run</c> or a part of one.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="maximum">The most characters of an answer.</param>
    /// <returns>The text.</returns>
    public static string Of(RunAnswer answer, int maximum)
    {
        var text = new StringBuilder(answer.Message).Append((answer.Outcome, answer.Reason) switch
        {
            (RunOutcome.NotBuilt, null) => " DIAGNOSTICS says why.\n",
            (RunOutcome.NotBuilt, _) => " The compiler wrote:\n",
            (RunOutcome.EndedByServer, not null) => " The system says:\n",
            (_, not null) => " It says:\n",
            _ => "\n",
        });
        if (answer.Part is { } part && (answer.Stdout ?? answer.Stderr) is null)
        {
            var (here, elsewhere) = (new List<string>(), new List<string>());
            Tell("CHANGED", answer.Changed, here, elsewhere);
            Tell("DIAGNOSTICS", answer.Diagnostics, here, elsewhere);
            Tell("CASES", answer.Cases, here, elsewhere);
            text.Append(Of(part, maximum, here, elsewhere));
        }

        if (answer.Reason is { } said)
        {
            Quote(text, said);
        }

        Line(answer.EarlierOf is null ? null : "Changes of files outside the state, such as data files, were not looked at. " + Anew("To run anew", answer));
        Line($"Run {answer.Execution}{(answer.Took is not { } took ? string.Empty : $" took {Seconds(took)}{(answer.TookWith is { } with ? $" with its {Few([.. with.Select(static x => x.ToString().ToLowerInvariant())])}" : string.Empty)}")}.{StateOf(answer)}");
        text.Append(answer.Project is null ? string.Empty : Named(answer.Project, answer.Target, answer.Debug == true));
        var given = new[]
        {
            answer.Arguments is { } arguments ? $"[{string.Join(",", arguments.Items!.Select(McpProtocol.Json))}]{(arguments.Count == arguments.Items!.Length ? string.Empty : $" and {Number(arguments.Count - arguments.Items.Length, "more argument")}")}" : null,
            answer.InputBytes is { } input ? $"{Number(input, "byte")} of input" : null,
            answer.Limit is null || answer.Limit == new TestSettings().Timeout ? null : "limit " + answer.Limit,
        }.OfType<string>().ToArray();
        Line(given is [] ? null : $"Started with {string.Join(", ", given)}.");
        text.Append(Of(answer.Released));
        if (answer.ChangedNotTold is null)
        {
            Changes(text, answer.Changed, answer.State?.Now == true);
            Line(answer.Changed is { } changed && changed.Count != (changed.Items?.Length ?? 0) ? Invariant($"CHANGED: {changed.Count - (changed.Items?.Length ?? 0)} more, which the next answer of try or look on the files names.") : null);
        }
        else
        {
            Line("\nCHANGED on the disk: not told here, since the files were read again meanwhile; the answer that read them then tells it.");
        }

        if (answer.Diagnostics is { } found)
        {
            List(text, found, Invariant($"DIAGNOSTICS ({found.Count}), of {(answer.Unit is { } unit ? $"the {unit.Mode} unit" : "the making of the program")}:"), "DIAGNOSTICS: none.", Counted(found));
        }

        if (answer.Cases is { } cases)
        {
            var failed = answer.Counts is { } counts && cases.Count == counts.Selected && counts.Passed != 0 ? Invariant($"CASES ({cases.Count}), those that did not pass first:") : Invariant($"CASES that did not pass ({cases.Count}):");
            var several = false; // Of the entry before: one of several lines stands apart from the next.
            List(text, cases, failed, string.Empty, (x, i) =>
            {
                var (entry, apart) = (Of(x), several ? "\n" : string.Empty);
                several = entry.Contains('\n', StringComparison.Ordinal);
                return Invariant($"{apart}{i}. {entry}");
            });
        }

        if (answer.Tests is { } tests)
        {
            Line(Invariant($"\nTESTS ({tests.Count}){(answer.OtherCase is null ? string.Empty : ", first those that have it with other capital and small letters")}: {string.Join(", ", tests.Items!)}"));
            Line(answer.Look is { } look ? Invariant($"{tests.Count - tests.Items!.Length} more: for all of them call {Request(look)}") : null);
        }

        Written("stdout", answer.Stdout, true);
        Written("stderr", answer.Stderr, answer.Stdout?.Text is null);
        Line(answer is { Stdout.Text: not null, Stderr.Text: not null } ? "Which of the two streams was written first is not told." : null);
        Line(answer.Executable is { } file ? $"\nExecutable: {file.Path}, {Number(file.Bytes, "byte")}. It lies there until this server ends or {Executions.MaximumEnded} newer runs of the project have ended, or sooner where these fill 1 GiB: copy it to keep it. Nothing was written into the project's folder." : null);
        Line(answer.Counts?.NotBegun is { } idle ? $"\nNOT BEGUN: {Number(idle, "test")}; \"detail\":\"full\" names {(idle == 1 ? "it" : "them")}." : null);
        Line(answer.Printed is { } printed ? $"\nPRINTED: {Number(printed.Tests, "test")} that passed printed {Number(printed.Bytes, "byte")}; \"detail\":\"full\" shows {(printed.Bytes == 1 ? "it" : "them")}." : null);
        if (answer.NotChecked is { } left)
        {
            List(text, left, Invariant($"NOT CHECKED ({left.Count}):"), string.Empty, (x, _) => Of(x, answer.Counts is null ? "program" : "tests"));
        }

        Line(answer.Evidence is { } evidence ? "\n" + Of(evidence) : null);
        Line(answer is { Outcome: RunOutcome.NotBuilt, EarlierOf: null } ? "\nAfter a change of the sources send your request as before: that is another state. " + Anew("Where you mend it outside them, such as a library,", answer) : null);
        Line(answer.Next is { } next ? $"\nRun {answer.Execution} goes on, whatever you do meanwhile. For its result call {Request(next)}, which waits up to 30 seconds; with \"stop\":true beside it the run ends." : null);
        return text.ToString();

        void Line(string? line) => text.Append(line is null ? string.Empty : line + "\n");

        // What a program wrote to a stream; where no text is shown, the first line has its size.
        void Written(string name, OutputItem? output, bool first)
        {
            if (output is null or { Text: null, Unread: null })
            {
                return;
            }

            var (shown, bytes, running) = (output.Shown ?? 0, output.Bytes, answer.Outcome == RunOutcome.Running);
            Line((first ? "\n" : string.Empty) + name + output switch
            {
                { Unread: { } why } => $" could not be read: {why.ReplaceLineEndings(" ")}",
                { From: { } from } => Invariant($" from byte {from:N0} of {bytes:N0}{(answer.Part!.From == Invariant($"{name}:{from}") ? string.Empty : ", where the next letter begins")}, to byte {from + shown - 1:N0}:"),
                { Shown: null } => $"{(running ? " so far" : string.Empty)}, all {Number(bytes, "byte")}{(answer.ExitCode == 1 && name == "stderr" ? ", where an Abort says its place and reason" : string.Empty)}:",
                _ when running => Invariant($" so far, the last {shown:N0} of {bytes:N0} bytes{(answer.Next?.Detail == LookArguments.Full ? string.Empty : "; \"detail\":\"full\" shows all that is held")}:"),
                _ => Invariant($", the last {shown:N0} of {bytes:N0} bytes; {(output.Kept is null ? string.Empty : "of those before, ")}{Request(new RunArguments(Execution: answer.Execution, Start: name + ":1"))} reads {(output.Kept is { } kept ? Invariant($"the first {kept:N0}") : "it from its beginning")}:"),
            });
            if (output.Text is { } said)
            {
                Quote(text, said);
                Line(output.File is null ? null : Invariant($"{(output.Kept is { } some ? $"These first {some:N0} bytes lie" : "All of it lies")} in {output.File} as long as the run is kept."));
                Line(answer.Part is not { } part ? null : part.Next is { } next ? $"For what follows call {Request(next)}" : output.From + shown > bytes ? "That is its end." : "What follows is not kept but for the end, which the answer without \"start\" shows.");
            }
        }

        static string Anew(string when, RunAnswer answer) => $"{when} {(answer.Again is { } again ? "call " + Request(again) : $"send your request once more with \"again\":\"{answer.Execution}\" beside it")}{(answer.Again is null ? "." : string.Empty)}";
    }

    /// <summary>Names a time of this machine's day; that of another day with its date.</summary>
    /// <param name="at">The time.</param>
    /// <returns>The words.</returns>
    public static string Time(DateTimeOffset at) => at.ToLocalTime() is var own && own.Date == DateTimeOffset.Now.Date ? Invariant($"{own:HH:mm:ss}") : Invariant($"{own:yyyy-MM-dd HH:mm:ss}");

    /// <summary>Says how a test ended, in a count of them or in capitals.</summary>
    /// <param name="end">How.</param>
    /// <returns>The word.</returns>
    public static string Word(CaseEnd end) => end switch
    {
        CaseEnd.TimedOut => "timed out",
        CaseEnd.NotBegun => "not begun",
        CaseEnd.NotRecovered => "not cleared away",
        CaseEnd.NoResult => "without a result",
        _ => end.ToString().ToLowerInvariant(),
    };

    /// <summary>Writes how long a program may run, as a <c>Test</c> setting does.</summary>
    /// <param name="limit">The time.</param>
    /// <returns>The text, in the largest unit that holds it whole.</returns>
    public static string Limit(TimeSpan limit)
        => limit.Ticks % TimeSpan.TicksPerMinute == 0 ? Invariant($"{limit.TotalMinutes}m") : limit.Ticks % TimeSpan.TicksPerSecond == 0 ? Invariant($"{limit.TotalSeconds}s") : Invariant($"{limit.TotalMilliseconds}ms");

    /// <summary>Writes an exit code: one of those that Windows gives in hexadecimal, as it is looked up.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The text.</returns>
    public static string Code(uint code) => code < 0x80000000 ? Invariant($"{code}") : Invariant($"0x{code:X8}");

    /// <summary>Writes a time that something took.</summary>
    /// <param name="took">The seconds.</param>
    /// <returns>The text.</returns>
    public static string Seconds(double took) => took < 0.05 ? "less than 0.1 s" : Invariant($"{took:0.0} s");

    // What the state is that the request is about; an answer by number, which reads nothing, says so.
    private static string StateOf(RunAnswer answer)
    {
        if (answer.State is not { } state)
        {
            return string.Empty;
        }

        var said = (answer.ReadAt, state.Candidate) switch
        {
            (not null, _) => (answer.EarlierOf is not null && state.Now ? "the files on the disk now, which are those of that run" : "the files") + Besides(state),
            (_, true) => "a candidate; what was changed in the files since its edits began is not in it",
            _ => "as you saw it before; what was changed in the files since is not in it",
        };
        return $" State {state.Number}: {said}.{Besides(state.Editor)}{(answer.ReadAt is null || state.Now ? string.Empty : " The files were not read for this answer.")}";
    }

    private static string Of(CaseItem item)
    {
        var after = item.Seconds is { } took ? " after " + Seconds(took) : string.Empty;
        var (word, failures) = (Word(item.End).ToUpperInvariant(), item.Failures?.Count ?? 0);
        var text = new StringBuilder(Invariant($"{item.Name} ({item.File}:{item.Line}) ")).Append(item.End switch
        {
            CaseEnd.Failed when failures > 1 => $"{word}{after}, {Number(failures, "failure")}",
            CaseEnd.Aborted => $"{word}{after}{(item.Abort!.Phase is { } phase ? ", in its " + phase : string.Empty)}",
            CaseEnd.Crashed when item.ExitCode == JobProcess.DllNotFound => $"{word}{after} with exit code 0xC0000135: Windows did not find a DLL that the program needs, so nothing of the test ran. It looks beside the program, in the project's folder and in PATH",
            CaseEnd.Crashed => $"{word}{after}{(item.ExitCode is { } code ? Invariant($" with exit code 0x{code:X8}") : string.Empty)}, without an Abort",
            CaseEnd.TimedOut => $"{word}: stopped after {item.Limit}, {(item.Limit == new TestSettings().Timeout ? "the default" : "the Timeout of the project's Test setting")}. Where it stood is not known.",
            CaseEnd.NotRecovered => $"{word}{after}: it ended without a failure, but what it left could not be removed",
            _ => word + after,
        });
        foreach (var failure in item.Failures?.Items ?? [])
        {
            Place(failure.At, null, $"{(failure.Phase is { } phase ? ", in its " + phase : string.Empty)}{(failure.EndedTheTest is null ? string.Empty : ", which ended the test")}", failure.Excerpt);
            if (failure.Expression is { } expression)
            {
                Said("false", expression);
                Said("left", failure.Left);
                Said("right", failure.Right);
                text.Append(failure.Left is null && failure.Right is null ? "\nvalues: not told" : string.Empty);
                Said(failure.MessageCut is null ? "message" : "message, not whole", failure.Message ?? (failure.MessageCut is null ? null : "lost"));
            }
        }

        text.Append(failures > (item.Failures?.Items!.Length ?? 0) ? Invariant($"\nand {failures - item.Failures!.Items!.Length:N0} more") : string.Empty);
        if (item.Abort is { At: { } at } abort)
        {
            Place(at, abort.Projects, string.Empty, abort.Excerpt);
        }

        Said("the runner says", item.Runner);
        Output("stdout", item.Stdout);
        Output("stderr", item.Stderr);
        text.Append(item.NotKept is { } lost ? $"\n{Number(lost, "later byte")} of its output {(lost == 1 ? "was" : "were")} not kept" : string.Empty);
        return text.ToString();

        void Place(Place place, string[]? projects, string more, Diagnostics.DiagnosticExcerptLine? line)
        {
            text.Append(Invariant($"\n{place.File}:{place.Line}:{place.Character}{(projects is null ? string.Empty : $", in one of the projects {string.Join(", ", projects[..^1])} and {projects[^1]}, which each have a file of that name")}{more}"));
            if (line is { } shown)
            {
                Excerpt(text, shown, shown.Line);
            }
        }

        void Said(string what, string? said)
        {
            if (said?.ReplaceLineEndings("\n").Contains('\n') == true)
            {
                text.Append($"\n{what}:\n");
                Quote(text, said);
                text.Length--;
            }
            else
            {
                text.Append(said is null ? string.Empty : $"\n{what}: {said}");
            }
        }

        void Output(string name, OutputItem? output)
        {
            if (output?.Text is null)
            {
                text.Append(output is null ? string.Empty : $"\n{name}: {(output.Unread is null ? $"{Number(output.Bytes, "byte")}, which are not held, since this run printed too much" : "could not be read: " + output.Unread.ReplaceLineEndings(" "))}");
                return;
            }

            text.Append(output.Shown is { } shown ? Invariant($"\n{name}, the last {shown:N0} of {output.Bytes:N0} bytes:\n") : $"\n{name}, all {Number(output.Bytes, "byte")}:\n");
            Quote(text, output.Text);
            text.Length--;
        }
    }

    private static string Of(EvidenceItem x)
    {
        if (x.Snapshot is null)
        {
            return $"EVIDENCE: for all of it call {Request(x.Full!)}";
        }

        var text = new StringBuilder($"EVIDENCE: snapshot {x.Snapshot}, built at {Time(x.Built!.Value)}{(x.BuiltFor is null ? string.Empty : " for run " + x.BuiltFor)} with {x.Optimization}, executable {x.Executable}.");
        return (x.Full is { } full ? text.Append($" For all of it call {Request(full)}") :
            text.Append(CultureInfo.InvariantCulture, $"\nkimi {x.Kimi}, Tatara {x.TataraBuild}, IR {x.Ir}{(x.Input is null ? string.Empty : ", input " + x.Input)}.\nLibraries ({x.Libraries!.Count}{(x.Libraries.Count == x.Libraries.Items!.Length ? string.Empty : $", the first {x.Libraries.Items.Length}")}): {string.Join("; ", x.Libraries.Items.Select(static y => $"{y.Name} {y.Sha256}"))}.\n{x.System}, {Number(x.Processors!.Value, "processor")}{(x.AtATime is { } jobs ? $", at most {Number(jobs, "test")} at a time" : string.Empty)}.")).ToString();
    }

    // Each line of a text that is not this server's behind a mark; a line end at its end begins no line.
    private static void Quote(StringBuilder text, string said)
        => text.AppendJoin(string.Empty, (said.ReplaceLineEndings("\n") is [.. var lines, '\n'] ? lines : said.ReplaceLineEndings("\n")).Split('\n').Select(x => $"| {x}\n"));
}
