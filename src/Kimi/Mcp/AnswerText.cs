// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

namespace Kimi.Mcp;

/// <summary>The text form of an answer, for a client that shows its model the text alone. It is written from the JSON form's data, so it says the same.</summary>
internal static partial class AnswerText
{
    /// <summary>How many things a sentence names; the others it counts.</summary>
    public const int MaximumNames = 3;

    /// <summary>Writes the answer to several proposals.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The text.</returns>
    public static string Of(ProposalsAnswer answer)
    {
        var text = new StringBuilder(Invariant($"{Number(answer.Proposals.Length, "proposal")}, each made and checked by itself on state {answer.From}. Edits that belong together stand in one list: [[a,b]].\n"));
        text.Append(Numbered(answer.Answer)).Append(Named(answer.Project, answer.Target, answer.Debug)).Append(Of(answer.Released));
        List(text, answer.NotChecked, Invariant($"NOT CHECKED ({answer.NotChecked.Count}), of each proposal:"), string.Empty, static (x, _) => Of(x));
        text.Append(answer.NotChecked.Items?.Length == answer.NotChecked.Count ? string.Empty : Invariant($"NOT CHECKED: {answer.NotChecked.Count - (answer.NotChecked.Items?.Length ?? 0)} more, which the whole answer of each proposal lists.\n"));
        text.Append(Of(answer.LookedBelow)).Append("\nThe edited lines, the repairs made and the diagnostics that are no longer reported are not shown here: the whole answer of each proposal shows them.\n");
        for (var i = 0; i < answer.Proposals.Length; i++)
        {
            text.Append(Invariant($"\nPROPOSAL {i + 1}\n")).Append(Of(answer.Proposals[i], AnswerPage.Maximum));
        }

        return text.ToString();
    }

    /// <summary>Writes an answer or a part of one.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="maximum">The most characters of an answer.</param>
    /// <returns>The text.</returns>
    public static string Of(TryAnswer answer, int maximum)
    {
        var text = new StringBuilder();
        if (answer.Part is { } part)
        {
            var (here, elsewhere) = (new List<string>(), new List<string>());
            Tell("NOT CHECKED", answer.NotChecked, here, elsewhere);
            Tell("EDITED", answer.Edited, here, elsewhere);
            Tell("CHANGED", answer.Changed, here, elsewhere);
            Tell("DIAGNOSTICS", answer.Diagnostics, here, elsewhere);
            Tell("NO LONGER REPORTED", answer.Gone, here, elsewhere);
            Tell("REPAIRED", answer.Repaired, here, elsewhere);
            Tell("FILES READ", answer.Files, here, elsewhere);
            text.Append(Of(part, maximum, here, elsewhere));
        }

        var counts = $"{Number(answer.Errors, "error")}, {Number(answer.Warnings, "warning")}";
        Line(answer switch
        {
            { Outcome: CheckOutcome.Faulted } => $"NOT ACCEPTED (Faulted): for a unit marked Faulted below, the compiler itself failed, which says nothing about its code. {counts}.",
            { Outcome: CheckOutcome.Blocked } => $"NOT ACCEPTED (Blocked): for a unit marked Blocked below, an input or the configuration could not be established, so that unit was not checked. {counts}.",
            { Accepted: true } => $"{Accepted(answer.Units)}: {counts}. What NOT CHECKED lists was not looked at{(HasMore(answer.State.Editor) ? ", nor what NOT SEEN tells" : string.Empty)}.",
            _ => $"REJECTED: {counts}.",
        });
        Line($"{Numbered(answer.Answer)}State {answer.State.Number}: {Of(answer.State)}.{Besides(answer.State.Editor)}");
        text.Append(answer.Project is { } project ? Named(project, answer.Target, answer.Debug == true) : string.Empty);
        foreach (var unit in answer.Units)
        {
            Line(Of(unit));
        }

        if (answer.Difference is { } difference)
        {
            Line($"COMPARED with state {difference.Since}:");
            foreach (var unit in difference.Units)
            {
                Line($"{unit.Mode}: {Of(unit, difference.Since)}");
            }
        }

        text.Append(answer.Tests is not { } tests ? string.Empty : tests == TestPresence.No ? "Tests: the project has none.\n" : "Tests: whether the project has any is not known.\n");
        text.Append(Of(answer.Released));
        if (answer.NotChecked is { } notChecked)
        {
            List(text, notChecked, Invariant($"NOT CHECKED{(answer.Next is null ? string.Empty : ", besides,")} ({notChecked.Count}):"), string.Empty, static (x, _) => Of(x));
        }

        text.Append(Of(answer.LookedBelow));
        if (answer.Edited is { } edited)
        {
            List(text, edited, Invariant($"EDITED ({edited.Count}), places and - lines are those of state {edited.Since}, + lines the candidate's:"), string.Empty, static (x, _) => Of(x));
        }

        Changes(text, answer.Changed, answer.State.Now);

        var found = answer.Diagnostics;
        List(text, found, Invariant($"DIAGNOSTICS ({found.Count}){(answer.Units.Length == 1 ? string.Empty : ", each once, with the units that gave it")}:"), "DIAGNOSTICS: none.", Counted(found));
        if (answer.Gone is { } gone)
        {
            List(text, gone, Invariant($"NO LONGER REPORTED ({gone.Count}), as state {gone.Since} has them, at their places there, without repairs, notes and related places:"), string.Empty, Counted(gone));
        }

        if (answer.Repaired is { } repaired)
        {
            List(text, repaired, Invariant($"REPAIRED ({repaired.Count}), each as state {repaired.Since} offers it; what it requires was open there, and the check above is its only proof:"), string.Empty, static (x, _) => Of(x));
        }

        if (answer.Files is { } files)
        {
            List(text, files, Invariant($"FILES READ ({files.Count}), with their SHA-256:"), string.Empty, (x, _) => $"{x.File} {x.Sha256}{(x.Units.Length == answer.Units.Length ? string.Empty : $" ({x.Units[0]} alone)")}");
            text.Append(files.Next is { } list ? Invariant($"\nFILES READ ({files.Count}): not listed. For their names and SHA-256 call {Request(list)}\n") : string.Empty);
        }

        if (answer.Next is { } own)
        {
            var left = found.Count - (found.Items?.Length ?? 0);
            Line($"\n{(left == 0 ? string.Empty : Number(left, "more diagnostic") + ". ")}For the whole answer call {Request(own)}");
        }

        Line(answer.Run is { } run ? ToRun(run) : answer.NoRun is { } many ? "\n" + many : null);
        Line(answer.Apply is { } apply ? $"\nTo write this candidate to the files call apply with {Request(apply)}" : answer.NoApply is { } none ? "\n" + none : null);

        return text.ToString();

        void Line(string? line) => text.Append(line is null ? string.Empty : line + "\n");
    }

    /// <summary>Writes the answer of an apply.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The text.</returns>
    public static string Of(ApplyAnswer answer)
    {
        var text = new StringBuilder(answer.Message).Append('\n');
        Line(answer.State is { } state ? $"{Numbered(answer.Answer)}State {state.Number}: {Of(state)}.{Besides(state.Editor)}" : answer.Answer is null ? null : Numbered(answer.Answer).TrimEnd());
        text.Append(Named(answer.Project)).Append(Of(answer.Released));
        Some(answer.Failure is null ? "DOCUMENTS" : "IN CONFLICT", answer.Documents, $"{(answer.Failure is null ? string.Empty : ", of the documents")} that candidate {answer.Candidate} changes", static x => $"{x.File}{(x.Outcome is DocumentOutcome.Missing or DocumentOutcome.NotDone or DocumentOutcome.NotReached or DocumentOutcome.Done ? ": " : " ")}{Of(x)}");
        Some("WHAT STANDS", answer.Standing, ", - lines as you last knew them or as the entry says, + lines as they are now", Of);
        Some("CHANGED", answer.Changed, " on the disk since you were last told of each", Of, "CHANGED on the disk since you were last told: none.");
        Line(answer.Changed is { } changed && changed.Count != changed.Items?.Length ? "The next answer on the files names those that this one does not." : null);
        Some("CHECKED", answer.Checked, $", what the checks of candidate {answer.Candidate} said", static x => $"{x.Target ?? "no target"}, Debug {(x.Debug ? "true" : "false")}, {Of(x.Unit)}");
        Some("NOT CHECKED", answer.NotChecked, string.Empty, static x => x is { What: UncheckedKind.Mode, Known: null } ? $"- {x.Name}: no check of the candidate looked at it." : Of(x));
        text.Append(answer is { Candidates: null, Again: null, Try: null } ? string.Empty : "\n");
        foreach (var x in answer.Candidates?.Items ?? [])
        {
            Line($"Candidate {x.Candidate} was made from it. {(x.Apply is { } apply ? $"To write {x.Candidate} to the files call apply with {Request(apply)}" : x.NoApply)}");
        }

        Line(answer.Candidates is { } all && all.Count != all.Items?.Length ? Invariant($"{all.Count} candidates were made from it; an answer of try on each has its request.") : null);
        Line(answer.Again);
        Line(answer.Try is not { } next ? null : answer.Failure is null ? $"To check the files as they are now call {Request(next)}" : $"To go on call {Request(next)} and your edits.");
        return text.ToString();

        void Line(string? line) => text.Append(line is null ? string.Empty : line + "\n");

        void Some<T>(string name, AnswerList<T>? list, string what, Func<T, string> entry, string empty = "")
        {
            if (list is { Count: > 0 } || (list is not null && empty.Length != 0))
            {
                var shown = list.Items?.Length ?? 0;
                List(text, list, Invariant($"{name} ({list.Count}{(shown == list.Count ? string.Empty : Invariant($", the first {shown}"))}){what}:"), empty, (x, _) => entry(x));
                Line(list.Items is null ? Invariant($"\n{name} ({list.Count}): none is listed, for lack of room.") : null);
            }
        }
    }

    /// <summary>Says what became of a document.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The words that stand behind its name.</returns>
    public static string Of(DocumentItem document)
    {
        var (done, why) = (Done(document.Change), document.Why);
        var said = document.Outcome switch
        {
            DocumentOutcome.Conflict => why!,
            DocumentOutcome.Missing => "MISSING: " + why,
            DocumentOutcome.NotKnown => "is in a state that is NOT KNOWN: " + why,
            DocumentOutcome.NotDone => $"NOT {done}: {why}",
            DocumentOutcome.InPlace => $"{(document.Change == DocumentChange.Deleted ? "is gone" : "has the candidate's text")}, though {why}",
            DocumentOutcome.NotReached => $"NOT {done}: the writing did not come to it",
            DocumentOutcome.Done => done + (why is null ? string.Empty : ", and " + why),
            _ => "had what the candidate has",
        };

        return said + string.Concat((document.Kept ?? []).Where(x => why?.Contains(x, StringComparison.Ordinal) != true).Select(static x => $", and its {(x.EndsWith(".old", StringComparison.Ordinal) ? "old" : "new")} text lies in {x}"));
    }

    /// <summary>Says what became of a document, as a part of a sentence.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The words.</returns>
    public static string About(DocumentItem document) => $"{document.File} {Of(document)}";

    /// <summary>Says that a state was accepted, and how far.</summary>
    /// <param name="units">The units that were checked.</param>
    /// <returns>The words.</returns>
    public static string Accepted(IEnumerable<UnitVerdict> units) => $"ACCEPTED as far as it was checked, {string.Join(" and ", units.Select(static x => x.Mode).Distinct())}";

    /// <summary>Says what is done to a document.</summary>
    /// <param name="change">What becomes of it.</param>
    /// <returns>The word.</returns>
    public static string Done(DocumentChange change) => change switch { DocumentChange.Deleted => "deleted", DocumentChange.Created => "made", _ => "written" };

    /// <summary>Names a few things and counts the others.</summary>
    /// <param name="names">The names, at least one.</param>
    /// <returns>The words.</returns>
    public static string Few(string[] names)
        => names.Length <= MaximumNames ? string.Join(" and ", new[] { string.Join(", ", names[..^1]), names[^1] }.Where(static x => x.Length != 0)) : Invariant($"{string.Join(", ", names[..MaximumNames])} and {names.Length - MaximumNames} more");

    /// <summary>Writes a failure.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="words">What the text says for its tool.</param>
    /// <returns>The text.</returns>
    public static string Of(TryFailure failure, FailureWords words)
    {
        var text = new StringBuilder(failure.Failure == TryFailureKind.OutcomeUnknown ? null : words.First).Append(failure.Failure switch
        {
            TryFailureKind.InvalidRequest => $"invalid request ({failure.Reason}, argument \"{failure.Argument}\")",
            TryFailureKind.TooLarge => "too large",
            TryFailureKind.UnsupportedCapability => "unsupported capability",
            TryFailureKind.HeldByEditor => "held by an editor",
            var kind => $"{Of(kind)} (argument \"{failure.Argument}\")",
        }).Append(": ").Append(failure.Message).Append('\n').Append(words.Nothing).Append(Besides(failure.Editor)).Append('\n').Append(failure.Answer is null ? string.Empty : Numbered(failure.Answer).TrimEnd() + "\n").Append(Of(failure.Released));
        text.Append(failure.Targets is { } targets ? $"Its targets: {string.Join(", ", targets)}.\n" : string.Empty);
        if (failure.States is { } states)
        {
            text.Append(states.Length == 0 ? "No state of it is kept.\n" : "Kept, and perhaps meant:\n").AppendJoin(string.Empty, states.Select(static x => $"state {x.Number} of {x.Project}\n"));
            text.Append(Invariant($"The {HeldStates.Maximum} states last asked for are kept, over all projects. {words.Kept}\n"));
        }

        text.Append(failure.Documents is { } documents ? $"They are {JsonSerializer.Serialize(documents, McpJsonContext.Plain.ApplyDocuments)}\n" : string.Empty);

        if (failure.Projects is { Items: { } projects } list)
        {
            text.Append(failure.LookedBelow is { } below ? $"Looked for projects {Below(below, "found")}" : $"Selected: {Number(list.Count, "project")}");
            text.Append(projects.Length == list.Count ? ".\n" : Invariant($", of which the first {projects.Length} are listed.\n")).AppendJoin(string.Empty, projects.Select(static x => x + "\n"));
        }

        foreach (var edit in failure.Place is { } none ? [none] : failure.Edits?.Items ?? [])
        {
            text.Append($"{(edit.Edit is { } number ? $"{TryArguments.EditName(number, edit.Proposal)}, {Of(edit.Failure)} ({edit.Reason})" : edit.Reason)}: {edit.Message}\n").Append(edit.Searched is { } range ? $"searched: {At(range)}\n" : string.Empty);
            foreach (var place in edit.Places?.Items ?? [])
            {
                text.Append(At(place.At)).Append(edit.Reason != EditReason.SeveralDeclarations ? string.Empty : place.Declaration is null ? ", no name means it alone: quote its text" : ", " + Name(place.Document, place.Declaration));
                Excerpt(text, place.Excerpt, place.Excerpt.Line);
                text.Append('\n');
            }

            foreach (var gap in edit.Gaps?.Items ?? [])
            {
                text.Append(Of(gap)).Append('\n');
            }

            text.Append(More(edit.Places, "more place", ".")).Append(More(edit.Gaps, "more document", "."));
        }

        text.Append(More(failure.Edits, "more edit", " cannot be made."));
        return text.Append(failure.Next is { } next ? $"{(failure.Failure == TryFailureKind.TooLarge ? "For what stands behind it" : "Instead")} call {Request(next)}\n" : string.Empty).ToString();

        static string More<T>(AnswerList<T>? list, string name, string end) => list is null || list.Count == list.Items!.Length ? string.Empty : $"{Number(list.Count - list.Items.Length, name)}{end}\n";
    }

    /// <summary>Says what the open editors have beside the files that an answer is on, behind the sentence that names these. Every answer on the files as they are now says it, also
    /// where that is nothing.</summary>
    /// <param name="editor">What is known of them; null for an answer on an earlier state.</param>
    /// <returns>The words.</returns>
    public static string Besides(EditorView? editor)
        => editor is null ? string.Empty : !editor.Found ? " No editor was found." : !HasMore(editor) ? " An editor has nothing otherwise." :
            (editor.Otherwise is not { } other ? string.Empty : $"\nNOT SEEN ({Invariant($"{other.Count}")}): what an editor has otherwise than the disk, unsaved or not read again yet: {Names([.. other.Items!.Select(Of)], other.Count)}. This answer is of the disk's text; once it is saved, closed or read again there, try sees it.") +
            (editor.NotKnown is not { } why ? string.Empty : $"\nNOT SEEN: {why}. This answer is of the disk's text.");

    /// <summary>Names the first ones of several documents and counts the others.</summary>
    /// <param name="first">The first ones.</param>
    /// <param name="count">How many there are.</param>
    /// <returns>The words.</returns>
    public static string Names(string[] first, int count) => string.Join(", ", first) + (count == first.Length ? string.Empty : Invariant($", and {count - first.Length} more"));

    /// <summary>Writes a number of things.</summary>
    /// <param name="count">The number.</param>
    /// <param name="name">What one of them is called; more have an s.</param>
    /// <returns>The text.</returns>
    public static string Number(long count, string name) => Invariant($"{count:N0} {name}{(count == 1 ? string.Empty : "s")}");

    /// <summary>Names what a request runs.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The word.</returns>
    public static string Runs(RunArguments request) => request.Kind == RunArguments.Test ? "tests" : "program";

    private static bool HasMore(EditorView? editor) => editor is { Otherwise: not null } or { NotKnown: not null };

    private static string Of(NotSeenItem x) => x.File + x.Why switch { NotSeenReason.NoFile => " (no such file on the disk)", NotSeenReason.TextNotKnown => " (its text there is not known)", _ => string.Empty };

    // One of several proposals has no number of its own.
    private static string Numbered(int? answer) => answer is null ? string.Empty : Invariant($"Answer {answer}. ");

    private static string Named(string project, string? target, bool debug)
        => Named($"{project}, {(target is null ? "no target" : "target " + target)}, Debug {(debug ? "true" : "false")}", project);

    private static string Named(string said, string? project = null)
    {
        project ??= said;
        return $"Project {said}. Files are named from {project[..project.LastIndexOf('/')]}.\n";
    }

    private static string Of(UnitVerdict unit)
        => $"{unit.Mode}: {Verdict(unit)}, {Number(unit.Errors, "error")}, {Number(unit.Warnings, "warning")}.";

    private static string Verdict(UnitVerdict unit) => unit.Outcome != CheckOutcome.Completed ? unit.Outcome.ToString() : unit.Accepted ? "accepted" : "rejected";

    private static string Of(ChangedItem x) => $"{x.File}: {(x.Change == FileChange.Added ? "new" : x.Change == FileChange.Removed ? "gone" : "changed")}";

    private static string ToRun(RunArguments request) => $"\nTo run its {Runs(request)} call {Request(request)}";

    private static string Of(StateName[]? released)
        => released is null ? string.Empty : $"No longer kept: {string.Join(", ", released.Select(static x => $"state {x.Number} of {x.Project}"))}.\n";

    private static string Of(LookedBelow? below) => below is null ? string.Empty : $"Looked for projects that use this one {Below(below, "looked at")}.\n";

    private static string Of(NotCheckedItem item, string ran = "tests") => "- " + (item.What, item.Known) switch
    {
        (UncheckedKind.Target, _) => $"Target {item.Name}.",
        (UncheckedKind.Mode, null) => $"{item.Name}: only the {(item.Name == nameof(CheckMode.Product) ? CheckMode.Test : CheckMode.Product)} unit was checked.",
        (UncheckedKind.Mode, _) => $"{item.Name}: whether the project has tests is not known.",
        (UncheckedKind.Debug, null) => $"Debug {item.Name}. The code asks for `debug` or `release`, so other code is selected there.",
        (UncheckedKind.Debug, _) => $"Debug {item.Name}. Whether it selects other code is not known.",
        (UncheckedKind.Project, _) => $"{item.Name}, which names this project as a dependency.",
        (UncheckedKind.Tests, _) => item.Name == "1" ? "1 test that was not selected." : $"{item.Name} tests that were not selected.",
        (UncheckedKind.OtherFiles, _) => $"Files outside the state, such as data files: the {ran} could read and change them, and nothing tells which.",
        (UncheckedKind.Surroundings, _) => "The clock, the network, other programs, and the environment, which is that of this server.",
        _ => "Nothing was built or run.",
    };

    // A list that a part shows: its title, or what stands for an empty one, and each entry by its number.
    private static void List<T>(StringBuilder text, AnswerList<T> list, string title, string empty, Func<T, int, string> entry)
    {
        if (list.Items is { } items)
        {
            text.Append('\n').Append(list.Count == 0 ? empty : title).Append('\n');
            for (var i = 0; i < items.Length; i++)
            {
                text.Append(entry(items[i], (list.First ?? 1) + i)).Append('\n');
            }
        }
    }

    // What changed on the disk, or for an answer about it that this is not known.
    private static void Changes(StringBuilder text, AnswerList<ChangedItem>? changed, bool now)
    {
        if (changed is not null)
        {
            List(text, changed, Invariant($"CHANGED ({changed.Count}) on the disk since you were last told of each:"), "CHANGED on the disk since you were last told: none.", static (x, _) => Of(x));
        }
        else if (now)
        {
            text.Append("\nCHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.\n");
        }
    }

    // Each diagnostic behind its number, apart from the one before it.
    private static Func<DiagnosticItem, int, string> Counted(AnswerList<DiagnosticItem> list) => (x, i) => Invariant($"{(i == (list.First ?? 1) ? string.Empty : "\n")}{i}. {Of(x)}");

    private static string Of(TryFailureKind kind) => kind switch
    {
        TryFailureKind.PlaceNotDecided => "place not decided",
        TryFailureKind.Conflict => "conflict",
        TryFailureKind.InvalidChangeSet => "invalid edits",
        TryFailureKind.OutcomeUnknown => "OUTCOME UNKNOWN",
        _ => "no longer kept",
    };

    // What the state is by the request, which may be a candidate and the disk's at once.
    private static string Of(CheckedState state)
    {
        return (state.Now, state.Candidate, state.From) switch
        {
            (true, _, _) => "the files on the disk now" + Besides(state),
            (_, _, { } from) => $"a candidate made from state {from}; no file was changed{Seen()}",
            (_, null, _) => "as you saw it before; its files were not read again, so a later change is not in it",
            _ => $"a candidate that you made before; no file was changed for it{Seen()}",
        };

        string Seen() => state.Seen is null ? string.Empty : ". The same files were on the disk when you asked for them before";
    }

    // What is said of the candidates where the state is the disk's.
    private static string Besides(CheckedState state) => $"{(state.Candidate is null ? string.Empty : ", the same as the candidate of this number")}{state.NotCandidates switch
    {
        null => string.Empty,
        [var one] => $"; they are not candidate {one}, which was made last",
        var all => $"; they are none of the candidates {string.Join(", ", all)}, which were made last",
    }}";

    private static string Of(UnitDifferenceItem unit, string since) => unit.NotCompared switch
    {
        null => Invariant($"{unit.Stayed} stayed, {unit.New} new, {unit.Gone} no longer reported.") +
            (unit.GoneMayBeHidden is null ? string.Empty : " What is no longer reported may be hidden behind an error that is there now.") +
            (unit.NewMayHaveBeenHidden is null ? string.Empty : $" What is new may have been there before, hidden behind an error of state {since}."),
        NotCompared.NoUnitBefore => $"not compared: state {since} has no {unit.Mode} unit for this target.",
        NotCompared.NoUnitNow => $"not compared: the state checked now has no {unit.Mode} unit for this target.",
        NotCompared.NotCompletedBefore => $"not compared: in state {since} it was not checked to its end.",
        _ => "not compared: it was not checked to its end now.",
    };

    // What kimi check prints of a record, in its order and nearly its form, with the places' ends and the facts.
    private static string Of(DiagnosticItem item)
    {
        var text = new StringBuilder(item.Severity == DiagnosticSeverity.Error ? "error" : "warning").Append($" {item.Code}, {item.Category}, in {string.Join(" and ", item.Units)}{Word("stayed", item.Stayed)}{Word("new", item.New)}");
        Line(item.At is { } place ? At(place) : null);
        Line(item.Message);
        foreach (var line in item.Excerpt ?? [])
        {
            Excerpt(text, line, item.Excerpt![^1].Line);
        }

        text.Append(item.Label is null ? string.Empty : item.Excerpt is { Length: > 0 } ? " " + item.Label : "\n" + item.Label);
        Line(item.Reason is { } reason ? "facts: " + Facts(reason) : null);
        foreach (var related in item.Related ?? [])
        {
            Line($"{related.Role}:{(related.At is { } at ? " " + At(at) : string.Empty)}{(related.Label is { } label ? ", " + label : string.Empty)}");
            if (related.Excerpt is { } line)
            {
                Excerpt(text, line, line.Line);
            }
        }

        foreach (var omission in item.Omissions ?? [])
        {
            Line(omission.ToString());
        }

        Line(item.Note is { } note ? "note: " + note : null);
        foreach (var repair in item.Repairs ?? [])
        {
            Line(Of(repair));
        }

        return text.ToString();

        string Word(string word, CheckMode[]? units) => units is null ? string.Empty : units.Length == item.Units.Length ? ", " + word : $", {word} in {string.Join(" and ", units)}";

        void Line(string? line) => text.Append(line is null ? string.Empty : "\n" + line);
    }

    // What kimi check prints of a repair, and the edit that asks for it.
    private static string Of(RepairItem repair)
        => string.Join("\n  ", [
            $"repair {repair.Kind}: {repair.Title}{(repair.Facts is { } facts ? $" ({Facts(facts)})" : string.Empty)}",
            .. repair.Edits.Select(static x => $"{At(x.At)}: {(x.Replaced is null ? $"insert '{Escape(x.Text)}'" : x.Text.Length == 0 ? $"delete '{Escape(x.Replaced)}'" : $"replace '{Escape(x.Replaced)}' with '{Escape(x.Text)}'")}"),
            .. repair.Verified.Length == 0 ? Array.Empty<string>() : [$"verified: {string.Join(", ", repair.Verified)}"],
            .. repair.Required.Select(static x => $"requires: {x.Condition}, {x.Phrase}"),
            .. repair.Repair is null ? Array.Empty<string>() : [$"as an edit: {{\"repair\":\"{repair.Repair}\"}}"]]);

    // A line of a source on a line of its own, with the marks below it; the number of the last one of its group gives the width.
    private static void Excerpt(StringBuilder text, DiagnosticExcerptLine line, int last)
    {
        var width = Invariant($"{last}").Length;
        text.Append($"\n{Invariant($"{line.Line}").PadLeft(width)} | {line.Text}\n{new string(' ', width)} | {new string(' ', line.Start)}{new string(Constants.CaretChar, line.Length)}");
    }

    // A change as a difference of texts shows it: the lines taken, then those given.
    private static string Of(EditedItem item)
    {
        var text = new StringBuilder(At(item.At)).Append(item.Change switch
        {
            DocumentChange.Edited => ": edited",
            DocumentChange.ReplacedWhole => ": replaced whole",
            DocumentChange.Created => ": created",
            DocumentChange.Deleted => ": deleted",
            _ => ": the edit leaves it as it is",
        }).Append(item.ShownFrom is { } line ? Invariant($", shown from line {line}") : string.Empty).Append(item.Since is { } state ? $", - lines as state {state} has them" : string.Empty);
        Lines('-', item.Taken);
        Lines('+', item.Given);
        foreach (var left in item.LeftAbove ?? [])
        {
            text.Append(Invariant($"\n\\ Edit {left.Edit} leaves the {(left.What == LeftKind.Comment ? "comment above it" : "#if above its text, which controls only the first item there")}: {At(left.At)}"));
            Excerpt(text, left.Excerpt, left.Excerpt.Line);
        }

        return text.Append(item is { Change: DocumentChange.Edited or DocumentChange.ReplacedWhole, Taken: null, Given: null } ? "\n\\ No line differs: only line ends or the byte order mark do" : string.Empty).ToString();

        // What is said of the lines, and is none of them, stands behind a backslash, as differences of texts are written.
        void Lines(char mark, ShownText? shown)
        {
            string[] lines = shown?.Text is { } known ? TextEdits.Lines(known) : [];
            var ended = lines is [] or [.., ""];
            foreach (var line in ended && lines.Length != 0 ? lines[..^1] : lines)
            {
                text.Append('\n').Append(mark).Append(line.Length == 0 ? string.Empty : " " + line);
            }

            text.Append(shown switch
            {
                null => string.Empty,
                { Text: null } => $"\n\\ {mark}: not shown: it is not UTF-8, or could not be read",
                { Text: "" } => $"\n\\ {mark}: an empty file",
                { LinesLeftOut: { } left } => $"\n\\ {mark}: {Number(left, "line")} left out or cut",
                _ => ended ? string.Empty : "\n\\ No newline at end of file",
            });
        }
    }

    private static string Of(AnswerPart part, int maximum, List<string> here, List<string> elsewhere)
        => $"{(part.From == new AnswerPlace(0, 1).ToString() ? "PART" : "NEXT PART")} of an answer, cut at {Number(maximum, "character")}. Here: {string.Join(", ", here)}. Not here: {string.Join(", ", elsewhere)}.\n" +
            (part.Next is { } next ? $"For the rest call {Request(next)}\n\n" : "This is the last part.\n\n");

    // Which entries of a list a part shows, and which it does not.
    private static void Tell<T>(string name, AnswerList<T>? list, List<string> here, List<string> elsewhere)
    {
        if (list is { Count: > 0 })
        {
            var first = list.First ?? 1;
            var behind = first + (list.Items?.Length ?? 0);
            Range(here, first, behind - 1);
            Range(elsewhere, 1, first - 1);
            Range(elsewhere, behind, list.Count);
        }

        void Range(List<string> ranges, int from, int to)
        {
            if (from <= to)
            {
                ranges.Add(from == 1 && to == list.Count ? Invariant($"{name} (all {list.Count})") : Invariant($"{name} ({from} to {to} of {list.Count})"));
            }
        }
    }

    // The project files that the walk met: found, for a client that chooses from them, or looked at, where those that use a project are told elsewhere.
    private static string Below(LookedBelow below, string met)
    {
        var stopped = below.StoppedBy switch
        {
            ProjectsBelow.Bound.Folders => $"; {Number(ProjectsBelow.MaximumFolders, "folder")} is the most that is looked into",
            ProjectsBelow.Bound.Projects => $"; {Number(ProjectsBelow.MaximumProjects, "project file")} is the most that is looked at",
            _ => string.Empty,
        };
        var unread = below.Unread is { } count ? Invariant($"; folders and project files that could not be read: {count}, the first {below.FirstUnread}") : string.Empty;
        return $"below {below.Folder} (without bin, obj, links and names that begin with '.'), {(below.ToTheEnd ? "to the end" : "not to the end")}: {Number(below.Projects, "project file")} {met}{stopped}{unread}";
    }

    // A document that could not be read whole, and what of it.
    private static string Of(GapItem gap)
        => $"{gap.File}: {(gap.Unread is not { } unread ? "no text that could be read" : unread == 0 ? "a syntax error" : $"syntax errors, and {Number(unread, "declaration")} without a name that could be read")}";

    // The name of a declaration as a place is asked for by it.
    private static string Name(string? document, string declaration) => $"{(document is null ? string.Empty : $"\"document\":\"{document}\",")}\"declaration\":\"{declaration}\"";

    private static string Facts(DiagnosticValue[] facts) => string.Join(", ", facts.Select(static x => $"{x.Name} = {x.Value}{(x.Origin is null ? string.Empty : $" ({x.Origin})")}"));

    private static string At(Place place) => place.Line is null ? place.File : Invariant($"{place.File}:{place.Line}:{place.Character} to {place.EndLine}:{place.EndCharacter}");

    private static string Request(ToolRequest next) => $"{next.Tool} with {JsonSerializer.Serialize(next, McpJsonContext.Plain.ToolRequest)}";

    private static string Request(ApplyArguments request) => JsonSerializer.Serialize(request, McpJsonContext.Plain.ApplyArguments);

    // An edit's text stands on one line.
    private static string Escape(string text)
        => text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
}
