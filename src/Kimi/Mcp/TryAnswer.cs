// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The answer and its parts are one vocabulary.

namespace Kimi.Mcp;

/// <summary>What became of a file.</summary>
internal enum FileChange : byte
{
    Changed,
    Added,
    Removed,
}

/// <summary>The answer of <c>try</c> to a request that was checked, whole or a part of it (<see cref="AnswerPage"/>); <c>try.output.schema.json</c>
/// describes its members. A member that is null is left out: of one of several proposals also what <see cref="ProposalsAnswer"/> says once for all.</summary>
internal sealed record TryAnswer
{
    public AnswerPart? Part { get; init; }

    public required bool Accepted { get; init; }

    public required CheckOutcome Outcome { get; init; }

    public required int Errors { get; init; }

    public required int Warnings { get; init; }

    /// <summary>Gets the number of the answer (<see cref="ClientStates.Number"/>).</summary>
    public int? Answer { get; init; }

    public CheckedState State { get; init; }

    public required string? Project { get; init; }

    public string? Target { get; init; }

    public required bool? Debug { get; init; }

    public required UnitVerdict[] Units { get; init; }

    public DifferenceItem? Difference { get; init; }

    public TestPresence? Tests { get; init; }

    public StateName[]? Released { get; init; }

    public required AnswerList<NotCheckedItem>? NotChecked { get; init; }

    public LookedBelow? LookedBelow { get; init; }

    public AnswerList<EditedItem>? Edited { get; init; }

    public AnswerList<ChangedItem>? Changed { get; init; }

    public required AnswerList<DiagnosticItem> Diagnostics { get; init; }

    public AnswerList<DiagnosticItem>? Gone { get; init; }

    public AnswerList<RepairItem>? Repaired { get; init; }

    public required AnswerList<FileItem>? Files { get; init; }

    /// <summary>Gets, of one of several proposals, the request for its whole answer.</summary>
    public TryArguments? Next { get; init; }

    /// <summary>Gets, of an accepted candidate that may have tests, the request by which they are run.</summary>
    public RunArguments? Run { get; init; }

    /// <summary>Gets why there is none though they could be run.</summary>
    public string? NoRun { get; init; }

    /// <summary>Gets, of a candidate, the request by which it is written to the files.</summary>
    public ApplyArguments? Apply { get; init; }

    /// <summary>Gets why there is none.</summary>
    public string? NoApply { get; init; }

    /// <summary>Forms the whole answer of a check.</summary>
    /// <param name="check">The check.</param>
    /// <param name="number">The state's number, by which its repairs are asked for.</param>
    /// <param name="project">The project.</param>
    /// <param name="below">The other projects, or null where none can use this one.</param>
    /// <param name="changed">The files that are otherwise on the disk than the client last knew them; null for an answer that does not tell it.</param>
    /// <param name="compared">The state with whose records these are compared, its number and the difference of each unit; null for none.</param>
    /// <returns>The answer, without what the server's own state decides: what the state is, what is released and the requests that go on.</returns>
    public static TryAnswer Create(SnapshotCheck check, string number, SourceIdentity project, ProjectsBelow? below, (string File, bool Was, bool Is)[]? changed, (string Number, UnitDifference[] Units)? compared)
    {
        var units = check.Document.Units;
        var unit = units[0].Unit;
        var folder = Path.GetDirectoryName(project.Value)!;
        var diagnostics = Merge(units, compared?.Units, number, folder);
        var gone = Merge([.. (compared?.Units ?? []).Select(static x => x.Gone).OfType<CheckUnitResult>()], null, number, folder);
        return new()
        {
            Accepted = check.Document.Accepted,
            Outcome = check.Document.Outcome,
            Errors = Count(diagnostics.Select(static x => x.Severity), DiagnosticSeverity.Error),
            Warnings = Count(diagnostics.Select(static x => x.Severity), DiagnosticSeverity.Warning),
            Project = unit.Project,
            Target = unit.Target.Length == 0 ? null : unit.Target,
            Debug = unit.Debug,
            Units = Array.ConvertAll(units, static x => new UnitVerdict(x.Unit.Mode, x.Outcome, x.Accepted, Count(x.Diagnostics.Select(static y => y.Severity), DiagnosticSeverity.Error), Count(x.Diagnostics.Select(static y => y.Severity), DiagnosticSeverity.Warning))),
            Difference = compared is var (earlier, differences) ? new(earlier, Array.ConvertAll(differences, UnitDifferenceItem.Of)) : null,
            Tests = check.Tests == TestPresence.Yes ? null : check.Tests,
            NotChecked = AnswerList<NotCheckedItem>.Of(check.NotChecked(below?.UsersOf(project) ?? []).Select(static x => new NotCheckedItem(x.Kind, x.Kind == UncheckedKind.Project ? SourceIdentity.Spelling(x.Name!) : x.Name, x.Known ? null : false))),
            LookedBelow = LookedBelow.Of(below),
            Changed = changed is null ? null : ChangedItem.Of(changed, folder),
            Diagnostics = AnswerList<DiagnosticItem>.Of(diagnostics),
            Gone = gone is [] ? null : new(gone.Count, [.. gone], Since: compared?.Number),
            Files = AnswerList<FileItem>.Of(units.SelectMany(static x => x.Inputs.Select(y => (File: y, x.Unit.Mode))).GroupBy(static x => x.File.Path, SourceIdentity.PathComparer)
                .Select(x => new FileItem(Name(x.Key, folder), x.First().File.Sha256, [.. x.Select(static y => y.Mode)]))),
        };

        static int Count(IEnumerable<DiagnosticSeverity> all, DiagnosticSeverity severity) => all.Count(x => x == severity);
    }

    // A file is named from the project's folder, one outside it whole.
    internal static string Name(string path, string folder) => SourceIdentity.Spelling(path[SourceIdentity.Under(path, folder)..]);

    // Two units' records are one entry where everything that is said is equal; the k-th equal one of a unit meets the k-th of the other, so none is lost.
    private static List<DiagnosticItem> Merge(CheckUnitResult[] units, UnitDifference[]? differences, string number, string folder)
    {
        var merged = new List<DiagnosticItem>();
        var places = new Dictionary<(string Said, int Nth), int>();
        foreach (var unit in units)
        {
            var seen = new Dictionary<string, int>();
            for (var i = 0; i < unit.Diagnostics.Length; i++)
            {
                var item = DiagnosticItem.Create(unit.Diagnostics[i], unit.Sources, folder);
                var said = JsonSerializer.Serialize(item, McpJsonContext.Plain.DiagnosticItem);
                var nth = seen[said] = seen.GetValueOrDefault(said) + 1;
                if (places.TryAdd((said, nth), merged.Count))
                {
                    merged.Add(item);
                }

                var place = places[(said, nth)];
                merged[place] = merged[place] with { Units = [.. merged[place].Units, unit.Unit.Mode] };

                // The word is the unit's own.
                if (Array.Find(differences ?? [], x => x.Mode == unit.Unit.Mode)?.Stayed is { } stayed)
                {
                    merged[place] = stayed[i] ? merged[place] with { Stayed = [.. merged[place].Stayed ?? [], unit.Unit.Mode] } : merged[place] with { New = [.. merged[place].New ?? [], unit.Unit.Mode] };
                }

                // The first unit that was checked to its end offers the repairs; their names hold its own numbers, so they are not compared above.
                if (unit.Outcome == CheckOutcome.Completed && merged[place].Repairs is [{ Repair: null }, ..] repairs)
                {
                    var name = new RepairName(number, unit.Unit.Target, unit.Unit.Debug, unit.Unit.Mode, i + 1, 0);
                    merged[place] = merged[place] with { Repairs = [.. repairs.Select((x, nth) => x with { Repair = (name with { Repair = nth + 1 }).ToString() })] };
                }
            }
        }

        // What is new is what a comparison is asked for, and a part or a proposal's share may hold few.
        return [.. merged.OrderBy(static x => x.New is null)];
    }
}

/// <summary>The answer to several proposals: what is the same for all, once, and each with its state, its verdict and its counts, and its diagnostics, the new ones first
/// (<see cref="AnswerPage"/>).</summary>
/// <param name="Answer">The number of the answer.</param>
/// <param name="From">The state on which each was made, by itself.</param>
/// <param name="NotChecked">What no check looked at; what only some left out stands with them.</param>
/// <param name="Proposals">The proposals in the order of the request.</param>
internal sealed record ProposalsAnswer(int Answer, string From, string Project, string? Target, bool Debug, StateName[]? Released, AnswerList<NotCheckedItem> NotChecked, LookedBelow? LookedBelow, TryAnswer[] Proposals)
{
    /// <summary>Gets a value indicating whether what the edits changed, and which records are gone, stands in each proposal's whole answer alone, so that its absence is
    /// not read as "nothing".</summary>
    public bool EditedNotShown { get; } = true;

    /// <summary>Forms the answer of whole answers on one state.</summary>
    /// <param name="wholes">The whole answer of each proposal.</param>
    /// <param name="asked">The request, naming the project.</param>
    /// <returns>The answer, with every diagnostic.</returns>
    public static ProposalsAnswer Of(TryAnswer[] wholes, TryArguments asked)
    {
        var (first, common) = (wholes[0], wholes.Select(static x => x.NotChecked!.Items!).Aggregate(static (x, y) => [.. x.Intersect(y)]));
        return new(first.Answer!.Value, first.State.From!, first.Project!, first.Target, first.Debug == true, first.Released, AnswerList<NotCheckedItem>.Of(common), first.LookedBelow, Array.ConvertAll(wholes, x =>
        {
            var own = AnswerList<NotCheckedItem>.Of(x.NotChecked!.Items!.Except(common));
            return x with { Answer = null, Project = null, Target = null, Debug = null, Released = null, NotChecked = own.Count == 0 ? null : own, LookedBelow = null, Edited = null, Gone = null, Repaired = null, Files = null, Next = asked with { Base = x.State.Number, Start = new AnswerPlace(0, 1).ToString() } };
        }));
    }
}

internal sealed record AnswerPart(string From, ToolRequest? Next);

/// <summary>The state that was checked: what the request makes of it, and what is known of it besides.</summary>
/// <param name="Number">The state's number.</param>
/// <param name="Now">Whether it was read from the disk for this answer.</param>
/// <param name="Candidate">Whether it was made by edits, by this request or by an earlier one; null for no.</param>
/// <param name="From">The state that this request edited; null without edits.</param>
/// <param name="Seen">Of a candidate, whether an earlier answer showed it as the disk's; null for no.</param>
/// <param name="NotCandidates">Of the disk's state, the candidates made last, of which no answer has shown one as the disk's since; null for none.</param>
/// <param name="Editor">Of the disk's state, what the open editors have beside it; null for another one.</param>
internal readonly record struct CheckedState(string Number, bool Now, bool? Candidate = null, string? From = null, bool? Seen = null, string[]? NotCandidates = null, EditorView? Editor = null);

internal readonly record struct StateName(string Project, string Number);

/// <summary>How many of each unit's records stayed, are new and are no longer reported, since an earlier state.</summary>
/// <param name="Since">The state.</param>
/// <param name="Units">The units that one of the two states has.</param>
internal sealed record DifferenceItem(string Since, UnitDifferenceItem[] Units);

internal sealed record UnitDifferenceItem(CheckMode Mode, NotCompared? NotCompared, int? Stayed, int? New, int? Gone, bool? GoneMayBeHidden, bool? NewMayHaveBeenHidden)
{
    public static UnitDifferenceItem Of(UnitDifference x)
        => new(x.Mode, x.Reason, x.Stayed?.Count(static y => y), x.Stayed?.Count(static y => !y), x.Gone?.Diagnostics.Length, x.GoneMayBeHidden ? true : null, x.NewMayHaveBeenHidden ? true : null);
}

internal readonly record struct UnitVerdict(CheckMode Mode, CheckOutcome Outcome, bool Accepted, int Errors, int Warnings);

/// <summary>A list of an answer: always its whole number, and the entries that this part shows.</summary>
/// <param name="Count">The whole number.</param>
/// <param name="Items">The shown entries; null where this part does not show the list.</param>
/// <param name="First">The number of the first shown entry, counted from 1; null for 1.</param>
/// <param name="Since">The earlier state from which a list of edits, of repairs or of records that are no longer reported is told; null for another list.</param>
/// <param name="Next">The request that shows the list, where no part shows it unasked.</param>
/// <typeparam name="T">The entries' type.</typeparam>
internal sealed record AnswerList<T>(int Count, T[]? Items, int? First = null, string? Since = null, TryArguments? Next = null)
{
    public static AnswerList<T> Of(IEnumerable<T> items)
    {
        T[] all = [.. items];
        return new(all.Length, all);
    }
}

/// <summary>A change that edits made: of a document as a whole, or of the lines that edits touch.</summary>
/// <param name="At">The place in the base.</param>
/// <param name="Change">What became of it.</param>
/// <param name="ShownFrom">The base's line at which the lines shown begin; null where it is the first one of the place.</param>
/// <param name="Taken">The base's lines that differ; null for none.</param>
/// <param name="Given">The candidate's lines that differ; null for none.</param>
/// <param name="LeftAbove">What stays directly above the places of its edits by name; null for none.</param>
/// <param name="Since">The state whose lines are taken, where it is not the one that the list names.</param>
internal sealed record EditedItem(Place At, DocumentChange Change, int? ShownFrom, ShownText? Taken, ShownText? Given, LeftItem[]? LeftAbove, string? Since = null)
{
    /// <summary>Forms the entries of the changes.</summary>
    /// <param name="changes">The changes.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>The entries.</returns>
    public static IEnumerable<EditedItem> Of(ChangeSet changes, string folder)
        => changes.Changes.Select(static x => (Change: x, Parts: x.Parts().ToArray())).SelectMany(z => z.Parts.Select((y, i) =>
        {
            var x = z.Change;

            // A line that is too long is shown around the first difference.
            var place = y.Taken?.Text.AsSpan().CommonPrefixLength(y.Given?.Text) ?? 0;
            var from = (y.Taken ?? y.Given) is null || y.Line == (y.At?.Start.Line ?? 0) ? (int?)null : y.Line + 1;
            var file = TryAnswer.Name(x.File.Value, folder);

            // It ends where the place of its edit begins, or within it; told by the first piece of that edit.
            var told = i != 0 && z.Parts[i - 1].At == y.At;
            LeftItem[] left = [.. changes.LeftAbove.Where(v => !told && v.Place.File == x.File && y.At?.Start.CompareTo(v.Place.Range.End) <= 0 && y.At?.End.CompareTo(v.Place.Range.End) >= 0).Select(v => new LeftItem(v.Edit, v.Kind, Place.Of(file, v.Place.Range), v.Place.Line))];
            return new EditedItem(Place.Of(file, y.At), y.Change, from, ShownText.Of(y.Taken, place), ShownText.Of(y.Given, place), left is [] ? null : left);
        }));
}

/// <summary>Lines that stay directly above the place of an edit by name.</summary>
/// <param name="Edit">The edit's number.</param>
/// <param name="What">What they are.</param>
/// <param name="At">The lines.</param>
/// <param name="Excerpt">The first one.</param>
internal readonly record struct LeftItem(int Edit, LeftKind What, Place At, DiagnosticExcerptLine Excerpt);

/// <summary>A text of an answer, as many of its first lines as an entry shows.</summary>
/// <param name="Text">The lines with their ends; null for what is not UTF-8 or could not be read.</param>
/// <param name="LinesLeftOut">How many lines are left out or cut; null for none.</param>
internal sealed record ShownText(string? Text, int? LinesLeftOut)
{
    private const int MaximumLines = 12;
    private const int MaximumLength = 1_000;

    public static ShownText? Of(ChangedLines? lines, int place)
    {
        if (lines?.Text is not { } text)
        {
            return lines is null ? null : new(null, null);
        }

        var (shown, left) = TextEdits.FirstLines(text, MaximumLines, MaximumLength, place);
        return new(shown, left == 0 ? null : left);
    }
}

internal readonly record struct NotCheckedItem(UncheckedKind What, string? Name, bool? Known);

internal readonly record struct ChangedItem(string File, FileChange Change)
{
    public static AnswerList<ChangedItem> Of((string File, bool Was, bool Is)[] changed, string folder)
        => AnswerList<ChangedItem>.Of(changed.Select(x => new ChangedItem(TryAnswer.Name(x.File, folder), !x.Was ? FileChange.Added : x.Is ? FileChange.Changed : FileChange.Removed)));
}

internal readonly record struct FileItem(string File, string Sha256, CheckMode[] Units);

internal sealed record LookedBelow(string Folder, int Projects, bool ToTheEnd, ProjectsBelow.Bound? StoppedBy, int? Unread, string? FirstUnread)
{
    public static LookedBelow? Of(ProjectsBelow? below)
        => below is null ? null : below.Unread is [var first, ..]
            ? new(SourceIdentity.Spelling(below.Folder), below.Projects.Count(), false, below.Stopped, below.Unread.Count, SourceIdentity.Spelling(first))
            : new(SourceIdentity.Spelling(below.Folder), below.Projects.Count(), below.Stopped is null, below.Stopped, null, null);
}

internal sealed record Place(string File, int? Line, int? Character, int? EndLine, int? EndCharacter)
{
    public static Place Of(string file, SourceRange? range)
        => new(file, range?.Start.Line + 1, range?.Start.Character + 1, range?.End.Line + 1, range?.End.Character + 1);

    public static Place? Of(CheckSourceEntry[] sources, int source, SourceRange? range, string folder)
        => source < 0 ? null : Of(TryAnswer.Name(sources[source].Path, folder), range);
}

internal sealed record RelatedItem(string Role, Place? At, string? Label, DiagnosticExcerptLine? Excerpt);

internal sealed record EditItem(Place At, string Text, string? Replaced);

/// <summary>A repair, on the diagnostic that offers it and, once it was made, on the candidate.</summary>
/// <param name="Repair">The text by which it is asked for (<see cref="RepairName"/>); null where its unit was not checked to its end.</param>
internal sealed record RepairItem(string Kind, string Title, DiagnosticValue[]? Facts, EditItem[] Edits, RepairCondition[] Verified, RequiredCondition[] Required, string? Repair = null)
{
    public static RepairItem Create(RepairCandidate x, CheckSourceEntry[] sources, string folder)
        => new(x.Kind, x.Title, x.Facts, Array.ConvertAll(x.Edits, y => new EditItem(Place.Of(sources, y.Source, y.Range, folder)!, y.Text, y.Replaced)), x.Verified, x.Required);
}

/// <summary>A diagnostic, with everything that <c>kimi.check</c> says of it: places in files, counted from 1, instead of numbers of a table.</summary>
/// <param name="Stayed">Of its units, those whose earlier result has it, too; null for none, or where nothing is compared.</param>
/// <param name="New">Those whose earlier result does not have it.</param>
internal sealed record DiagnosticItem(string Code, DiagnosticSeverity Severity, DiagnosticCategory Category, CheckMode[] Units, CheckMode[]? Stayed, CheckMode[]? New, Place? At, string Message, string? Label, DiagnosticValue[]? Reason, DiagnosticExcerptLine[]? Excerpt, RelatedItem[]? Related, DiagnosticOmission[]? Omissions, string? Note, RepairItem[]? Repairs)
{
    /// <summary>Forms the entry of a record.</summary>
    /// <param name="x">The record.</param>
    /// <param name="sources">Its unit's source table.</param>
    /// <param name="folder">The project's folder.</param>
    /// <returns>The entry, without its units.</returns>
    public static DiagnosticItem Create(CheckDiagnostic x, CheckSourceEntry[] sources, string folder)
        => new(
            x.Code,
            x.Severity,
            x.Category,
            [],
            null,
            null,
            Place.Of(sources, x.Source, x.Display?.Range, folder),
            x.Message,
            x.Label,
            x.Reason,
            x.Display?.Excerpt,
            x.Related?.Select((y, i) => new RelatedItem(y.Role, Place.Of(sources, y.Source, y.Range, folder), y.Label, x.RelatedLines?[i])).ToArray(),
            x.Omissions,
            x.Note,
            x.Repairs?.Select(y => RepairItem.Create(y, sources, folder)).ToArray());
}
