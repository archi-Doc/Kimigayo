// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The tool and what it remembers are one unit.

namespace Kimi.Mcp;

/// <summary>A project with a held state.</summary>
/// <param name="input">The project file, or the lone <c>.kimi</c>.</param>
internal sealed class OpenedProject(SourceIdentity input)
{
    public SourceIdentity Input { get; } = input;

    public Session Session { get; } = new(input);

    /// <summary>Gets or sets the state that an answer last showed as the disk's, with which the next one compares.</summary>
    public Snapshot? Shown { get; set; }

    /// <summary>Gets or sets the identities of the candidates that the last call with edits made, until an answer shows one of them as the disk's state.</summary>
    public string[] Made { get; set; } = [];
}

/// <summary>A state that an answer is about.</summary>
/// <param name="State">The state.</param>
/// <param name="Changes">The changes that made it, where this request did.</param>
/// <param name="Repaired">The repairs among its edits.</param>
internal sealed record AskedState(HeldState State, ChangeSet? Changes, List<RepairItem> Repaired);

/// <summary>A state that a client can name by its number.</summary>
/// <param name="Project">The project.</param>
/// <param name="Id">The state's identity.</param>
/// <param name="Snapshot">The state.</param>
internal sealed record HeldState(OpenedProject Project, string Id, Snapshot Snapshot)
{
    /// <summary>Gets the whole answers that were begun on the state: a continuation shows more of one.</summary>
    public Dictionary<(string Target, CheckMode? Mode, bool Debug, string? From), TryAnswer> Begun { get; } = [];

    /// <summary>Gets or sets a value indicating whether an answer showed the state as made by edits.</summary>
    public bool Candidate { get; set; }

    /// <summary>Gets or sets a value indicating whether an answer showed the state as the disk's. A candidate that somebody wrote is both.</summary>
    public bool Seen { get; set; }
}

/// <summary>The states that are held, over all projects.</summary>
/// <param name="States">The states, the one last asked for first.</param>
internal sealed record HeldStates(HeldState[] States)
{
    /// <summary>How many states are held.</summary>
    public const int Maximum = 8;

    /// <summary>How many digits of a state's identity a client sees at least.</summary>
    public const int Digits = 12;

    /// <summary>Puts states first.</summary>
    /// <param name="states">The states that a request asks for, held or new, in the order in which they are kept longest.</param>
    /// <returns>What is held then, and what no longer is.</returns>
    public (HeldStates Held, HeldState[] Released) With(params HeldState[] states)
    {
        HeldState[] all = [.. states.Union(this.States)];
        return (new([.. all.Take(Maximum)]), [.. all.Skip(Maximum)]);
    }

    /// <summary>Gets a state's number: the first digits of its identity, as many as tell it from every held state of its project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="id">The state's identity.</param>
    /// <returns>The number.</returns>
    public string Number(OpenedProject project, string id)
        => id[..this.States.Where(x => x.Project == project && x.Id != id).Select(x => x.Id.AsSpan().CommonPrefixLength(id) + 1).Append(Digits).Max()];

    /// <summary>Names states as an answer does.</summary>
    /// <param name="states">The states.</param>
    /// <returns>Each one's project and number.</returns>
    public StateName[] Names(IEnumerable<HeldState> states)
        => [.. states.Select(x => new StateName(SourceIdentity.Spelling(x.Project.Input.Value), this.Number(x.Project, x.Id)))];
}

/// <summary>
/// The tool <c>try</c>: checks a project on the files as they are now, or as an earlier answer showed them, and says what it found, what it did not
/// look at, and what changed. It decides nothing about the language: the core selects, reads and checks. A request that fails or is cancelled leaves
/// what is remembered as it was.
/// </summary>
/// <param name="folder">The folder in which a project's name is read and below which others are looked for.</param>
internal sealed class TryTool(string folder)
{
    public const string Name = "try";

    private readonly Dictionary<SourceIdentity, OpenedProject> opened = [];
    private HeldStates held = new([]);

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"Check a Kimigayo project, or edits of it before they are written","description":{{McpProtocol.Json(
            "Checks a Kimigayo project as `kimi check` does, and its tests where it has any, on the files as they are on the disk now. Reads only; changes, builds and runs nothing. " +
            "The answer gives the verdict, what was not checked, each diagnostic with its place and source line, and a state number. " +
            "Send that number as \"base\" to check the same files again with another target, mode or debug setting, whatever changed since. " +
            "With \"base\" and \"edits\" it checks edits before they are written: they are made in memory, no file is changed, and the answer shows the edited lines and the number of the candidate, which you can edit further. " +
            "An edit takes the place of a text that you quote or, without a quotation, of a declaration that you name, such as Type.init, or of a part of it. " +
            "A repair that a diagnostic offers is such an edit: send the text that the answer gives with it. " +
            "Alternatives can be sent in one call: each proposal is checked by itself. " +
            "The diagnostics of a candidate are compared with those of its base, or of the state named by \"from\": stayed, new, or no longer reported. That one stayed does not say that its cause did, and that one is no longer reported not that it is mended. While a unit has an error, others may be hidden behind it, those of your edits too. " +
            "When you have written a candidate with your own editor, a call without \"base\" tells whether the disk is the same as it. " +
            Invariant($"The {HeldStates.Maximum} states last asked for are kept, over all projects."))}},"inputSchema":{{Schema("input")}},"outputSchema":{{Schema("output")}},"annotations":{"readOnlyHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="stop">Cancels the call.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, CancellationToken stop)
    {
        try
        {
            var asked = TryArguments.Read(arguments);
            var project = this.Select(asked, stop);
            var session = project.Session;
            var from = asked.Base is null ? null : this.Find(asked.Base, "base", project);
            var basis = from ?? this.StateOf(session.Take(), project);
            var compared = asked.From is { } other ? this.Find(other, "from", project) : asked.Edits is null ? null : basis;

            // Edits change no project file, so a candidate has the targets of its base.
            var key = (Target: Target(asked, project, session.TargetsOf(basis.Snapshot)), asked.Mode, Debug: asked.Debug == true, From: compared?.Id);
            var (states, now) = (asked.Edits is { } edits ? this.Prepare(edits, basis, key.Target, key.Debug, stop) : [new(basis, null, [])], from is null);

            // A state that the request names is asked for, too: a candidate does not release its own base.
            var (after, released) = this.held.With([.. states.Select(static x => x.State), basis, .. compared is null ? Array.Empty<HeldState>() : [compared], .. (asked.Edits ?? []).SelectMany(static x => x).Where(static x => x.As is not null).Select(x => this.Find(x.As!, "as", project))]);

            // One who mends a candidate must not take the disk's verdict for the candidate's.
            string[] unwritten = !now || project.Made.Contains(basis.Id) ? [] : [.. project.Made.Where(x => Array.Exists(after.States, y => y.Project == project && y.Id == x)).Select(x => after.Number(project, x))];
            var (below, earlier) = ((ProjectsBelow?)null, (CheckUnitResult[]?)null);
            var answers = states.ConvertAll(Answer);
            asked = asked with { Project = answers[0].Project, From = compared is null ? null : after.Number(project, compared.Id) };
            var (text, json) = answers is [var one] ? AnswerPage.Cut(one, asked with { Base = one.State.Number }) : AnswerPage.Cut(ProposalsAnswer.Of([.. answers], asked));
            return (text, json, false, () =>
            {
                this.held = after;
                this.opened[project.Input] = project;
                foreach (var ((state, changes, _), whole) in states.Zip(answers))
                {
                    session.Hold(state.Snapshot);
                    state.Begun[key] = whole;
                    (state.Candidate, state.Seen) = (state.Candidate || changes is not null, state.Seen || now);
                }

                project.Shown = now ? basis.Snapshot : project.Shown;
                project.Made = asked.Edits is not null ? [.. states.Select(static x => x.State.Id)] : now && project.Made.Contains(basis.Id) ? [] : project.Made;
                foreach (var gone in released)
                {
                    gone.Project.Session.Release(gone.Snapshot);
                    if (!Array.Exists(after.States, x => x.Project == gone.Project))
                    {
                        this.opened.Remove(gone.Project.Input);
                    }
                }
            });

            // The whole answer on a state. A continuation shows more of the one that was begun, which is not made again. Only an answer about the disk's state
            // tells what changed: since the one that was last shown as the disk's, also where it is the same.
            TryAnswer Answer(AskedState x)
            {
                var (state, number, edited) = (x.State, after.Number(project, x.State.Id), x.Changes is null ? null : after.Number(project, basis.Id));
                if (asked.Start is null || !state.Begun.TryGetValue(key, out var whole))
                {
                    var check = session.CheckUnits(state.Snapshot, key.Target, asked.Mode, key.Debug, stop);
                    whole = TryAnswer.Create(
                        check,
                        number,
                        project.Input,
                        session.IsProjectFile ? below ??= ProjectsBelow.Look(folder, stop) : null,
                        now && project.Shown is { } shown ? (after.Number(project, shown.Id), state.Snapshot.ChangedSince(shown)) : null,
                        compared is null ? null : (after.Number(project, compared.Id), UnitDifference.Of(compared.Snapshot, earlier ??= Earlier(compared.Snapshot), state.Snapshot, check.Document.Units, compared == basis ? x.Changes?.Changes : null))) with
                    {
                        Edited = x.Changes is null ? null : AnswerList<EditedItem>.Of(EditedItem.Of(x.Changes, Path.GetDirectoryName(project.Input.Value)!)) with { Since = edited },
                        Repaired = x.Repaired is [] ? null : new(x.Repaired.Count, [.. x.Repaired], Since: edited),
                    };
                }

                var candidate = state.Candidate || x.Changes is not null;
                return whole with
                {
                    State = new(number, now, candidate ? true : null, edited, candidate && !now && state.Seen ? true : null, unwritten is [] ? null : unwritten),
                    Released = released.Length == 0 ? null : after.Names(released),
                };
            }

            // The units of the state compared with; one whose project does not have the target has none.
            CheckUnitResult[] Earlier(Snapshot snapshot)
                => session.TargetsOf(snapshot).Configured is { Length: > 0 } targets && !targets.Contains(key.Target) ? [] : session.CheckUnits(snapshot, key.Target, asked.Mode, key.Debug, stop).Document.Units;
        }
        catch (TryException ex)
        {
            var (text, json) = AnswerPage.Cut(ex.Failure);
            return (text, json, true, null);
        }
    }

    // Without the file's line breaks.
    private static string Schema(string name)
    {
        using var stream = typeof(TryTool).Assembly.GetManifestResourceStream($"Kimi.Mcp.try.{name}.schema.json")!;
        using var schema = JsonDocument.Parse(stream);
        return JsonSerializer.Serialize(schema.RootElement, McpJsonContext.Plain.JsonElement);
    }

    // Without a configured target the check says why, as kimi check does, and a lone .kimi takes any.
    private static string Target(TryArguments asked, OpenedProject project, (string[] Configured, string? Default) targets)
    {
        var chosen = asked.Target ?? targets.Default;
        if (targets.Configured.Length == 0 || (chosen is not null && targets.Configured.Contains(chosen)))
        {
            return chosen ?? string.Empty;
        }

        var name = SourceIdentity.Spelling(project.Input.Value);
        throw TryException.Refuse(
            chosen is null ? RefusalReason.TargetNeeded : RefusalReason.UnknownTarget,
            "target",
            chosen is null ? $"{name} has several targets and none is this machine's: name one." : $"{name} has no target \"{DiagnosticText.Bound(chosen).Text}\"; names are compared with their case.",
            x => x with { Targets = targets.Configured });
    }

    // The project that is named, else what kimi check selects in the folder. The disk is not asked where the request names a held state and its
    // project as the answer named it, so a state outlives its files.
    private OpenedProject Select(TryArguments asked, CancellationToken stop)
    {
        if (asked.Base is not null && asked.Project is { } word && SourceIdentity.TryFromPath(Path.Combine(folder, word), out var path) && this.opened.TryGetValue(path, out var known))
        {
            return known;
        }

        var selection = ProjectSelection.Select(folder, asked.Project);
        if (selection.Projects is [var one])
        {
            return this.opened.GetValueOrDefault(one) ?? new(one);
        }

        // A state of the number tells the project; else the client chooses from those that are there.
        var holders = this.Holders(asked.Base);
        var several = selection.Projects.Length != 0;
        var below = several || holders.Length != 0 ? null : ProjectsBelow.Look(folder, stop);
        throw TryException.Refuse(
            several ? RefusalReason.SeveralProjects : RefusalReason.NoProject,
            "project",
            several ? "Several projects are selected: name one." : string.Join(' ', selection.Reasons),
            x => holders.Length != 0 ? x with { States = this.held.Names(holders) } :
                x with { Projects = AnswerList<string>.Of((below?.Projects ?? selection.Projects).Select(static y => SourceIdentity.Spelling(y.Value))), LookedBelow = LookedBelow.Of(below) });
    }

    // The state that a request names by a number, among the held ones of the project.
    private HeldState Find(string number, string argument, OpenedProject project)
    {
        var holders = this.Holders(number);
        return Array.FindAll(holders, x => x.Project == project) switch
        {
            [var one] => one,
            [] => throw new TryException(new(TryFailureKind.NoLongerKept, $"State {number} of {SourceIdentity.Spelling(project.Input.Value)} is not kept.", null, argument) { States = this.held.Names(this.held.States.Where(x => x.Project == project).Union(holders)) }),
            var more => throw TryException.Refuse(RefusalReason.AmbiguousBase, argument, Invariant($"{more.Length} states of the project begin with {number}: send more digits."), x => x with { States = this.held.Names(more) }),
        };
    }

    // The held states, of any project, whose identity begins with a number.
    private HeldState[] Holders(string? number)
        => number is null ? [] : Array.FindAll(this.held.States, x => x.Id.StartsWith(number, StringComparison.Ordinal));

    private HeldState StateOf(Snapshot snapshot, OpenedProject project)
        => Array.Find(this.held.States, x => x.Snapshot == snapshot) ?? new(project, snapshot.Id, snapshot);

    // The candidates that proposals make of a state, each by itself; two that make the same are one state. Where one edit cannot be made, no proposal is, and the
    // failed edits of all are told.
    private List<AskedState> Prepare(WrittenEdit[][] proposals, HeldState from, string target, bool debug, CancellationToken stop)
    {
        var (made, failed) = (new List<AskedState>(), new List<FailedEdit>());
        for (var i = 0; i < proposals.Length; i++)
        {
            var (candidate, changes, repaired, failures) = this.Prepare(proposals[i], proposals.Length == 1 ? null : i + 1, from, target, debug, stop);
            failed.AddRange(failures);
            if (candidate is not null)
            {
                var state = this.StateOf(candidate, from.Project);
                made.Add(new(made.Find(x => x.State.Id == state.Id)?.State ?? state, changes, repaired));
            }
        }

        return failed.Count == 0 ? made : throw new TryException(new([.. failed], Array.ConvertAll(proposals, static x => x.Length), this.held.Number(from.Project, from.Id)));
    }

    // The candidate that one proposal makes, with its changes and the repairs among them as the answer tells them; or its failed edits.
    private (Snapshot? Candidate, ChangeSet Changes, List<RepairItem> Repaired, IEnumerable<FailedEdit> Failed) Prepare(WrittenEdit[] edits, int? proposal, HeldState from, string target, bool debug, CancellationToken stop)
    {
        var (folder, number, repaired) = (Path.GetDirectoryName(from.Project.Input.Value)!, this.held.Number(from.Project, from.Id), new List<RepairItem>());

        // The edits of a repair have one number, the client's, and fail as one.
        (int Number, DocumentEdit Edit)[] made = [.. edits.SelectMany((x, i) => (x.Repair is { } repair ? Repair(repair, i + 1) : [Edit(x)]).Select(y => (i + 1, y)))];
        var (changes, candidate) = from.Project.Session.Prepare(from.Snapshot, Array.ConvertAll(made, static x => x.Edit));
        var failed = changes.Failures.Select(x => x with { Edit = made[x.Edit - 1].Number, Other = x.Other == 0 ? 0 : made[x.Other - 1].Number }).DistinctBy(static x => x.Edit);
        return (candidate, changes with { CommentsLeft = [.. changes.CommentsLeft.Select(x => (made[x.Edit - 1].Number, x.Comment))] }, repaired, failed.Select(x => FailedEdit.Create(x, from.Project.Input, number, proposal)));

        // No inference looks for the repair: the unit's result on the state has it, and is made again only where it is not kept.
        DocumentEdit[] Repair(RepairName x, int edit)
        {
            if (this.Find(x.State, "edits", from.Project) != from || x.Target != target || x.Debug != debug)
            {
                throw Refuse(
                    RefusalReason.RepairOfAnotherCheck,
                    $" is a repair for state {x.State}, target {x.Target}, Debug {Word(x.Debug)}; this call edits state {number}, target {target}, Debug {Word(debug)}. Take the repair from an answer about what this call edits; or send the repair's own as \"base\", \"target\" and \"debug\", which leaves out what was made since.");
            }

            if (Array.FindIndex(edits, y => y.Repair is { } z && (z.Unit, z.Record) == (x.Unit, x.Record)) + 1 is var first && first != edit)
            {
                throw Refuse(RefusalReason.BadArgument, Invariant($" is a repair of the same diagnostic as edit {first}. The repairs of one diagnostic are alternatives: send one of them."));
            }

            var unit = from.Project.Session.CheckUnits(from.Snapshot, target, x.Unit, debug, stop).Document.Units[0];
            var record = unit.Outcome == CheckOutcome.Completed ? unit.Diagnostics.ElementAtOrDefault(x.Record - 1) : null;
            if (record?.Repairs?.ElementAtOrDefault(x.Repair - 1) is not { } repair)
            {
                var wanting = unit.Outcome != CheckOutcome.Completed ? $": the {x.Unit} unit of state {number} is {unit.Outcome}, and only a unit that was checked to its end offers repairs." :
                    record is null ? Invariant($": the {x.Unit} unit of state {number} has {AnswerText.Number(unit.Diagnostics.Length, "diagnostic")}, and no number {x.Record}.") :
                    Invariant($": diagnostic {x.Record} of the {x.Unit} unit of state {number} has {AnswerText.Number(record.Repairs?.Length ?? 0, "repair")}, and no number {x.Repair}.");
                throw Refuse(RefusalReason.NoSuchRepair, wanting);
            }

            repaired.Add(RepairItem.Create(repair, unit.Sources, folder) with { Repair = x.ToString() });
            return DocumentEdit.Of(repair, unit.Sources);

            TryException Refuse(RefusalReason reason, string what) => TryException.Refuse(reason, "edits", TryArguments.EditName(edit, proposal) + what);

            static string Word(bool value) => value ? "true" : "false";
        }

        DocumentEdit Edit(WrittenEdit x)
        {
            // A declaration without a document stands in any source of the project.
            var file = x.Document is null ? from.Project.Input :
                SourceIdentity.TryFromPath(x.Document.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) ? x.Document : Path.Combine(folder, x.Document), out var path) ? path :
                throw TryException.Refuse(RefusalReason.BadArgument, "edits", $"\"{DiagnosticText.Bound(x.Document).Text}\" can be no document's name.");
            return x switch
            {
                { Declaration: { } name } => new DocumentEdit.Declared(file, name, x.Part ?? DeclarationPart.Whole, x.Quote, x.New!),
                { Quote: { } quotation } => new DocumentEdit.Replace(file, quotation, x.New!),
                { Content: { } text } => new DocumentEdit.Write(file, text),
                { Create: { } text } => new DocumentEdit.Create(file, text),
                { As: { } state } => new DocumentEdit.Restore(file, this.Find(state, "as", from.Project).Snapshot),
                _ => new DocumentEdit.Delete(file),
            };
        }
    }
}
