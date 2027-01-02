// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The tool and the state that it is asked about are one unit.

namespace Kimi.Mcp;

/// <summary>A state that an answer is about.</summary>
/// <param name="State">The state.</param>
/// <param name="Changes">The changes that made it, where this request did.</param>
/// <param name="Repaired">The repairs among its edits.</param>
/// <param name="Documents">Its documents (<see cref="ClientStates.DocumentsOf"/>).</param>
internal sealed record AskedState(HeldState State, ChangeSet? Changes, List<RepairItem> Repaired, SourceIdentity[] Documents);

/// <summary>
/// The tool <c>try</c>: checks a project on the files as they are now, or as an earlier answer showed them, and says what it found, what it did not
/// look at, and what changed. It decides nothing about the language: the core selects, reads and checks. A request that fails or is cancelled leaves
/// what is remembered as it was.
/// </summary>
/// <param name="client">What the client's tools remember.</param>
internal sealed class TryTool(ClientStates client)
{
    public const string Name = "try";

    private static readonly FailureWords Words = new("Nothing was checked.", "Send a state's \"project\" with its number as \"base\", or in \"as\" of an edit, or leave out \"base\" and \"start\" to check the files as they are now.");

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"Check a Kimigayo project, or edits of it before they are written","description":{{McpProtocol.Json(
            "Checks a Kimigayo project as `kimi check` does, and its tests where it has any, on the files as they are on the disk now. Reads only; changes, builds and runs nothing. " +
            "The answer gives the verdict, what was not checked, each diagnostic with its place and source line, and a state number. " +
            "Send that number as \"base\" to check the same files again with another target, mode or debug setting, whatever changed since. " +
            "With \"base\" and \"edits\" it checks edits before they are written: they are made in memory, no file is changed, and the answer shows the edited lines and the number of the candidate, which you can edit further. " +
            "The answer on a candidate ends with the requests by which `run` runs its tests, where it is accepted, and `apply` writes it to the files. " +
            "An edit takes the place of a text that you quote or, without a quotation, of a declaration that you name, such as Type.init, or of a part of it. " +
            "A repair that a diagnostic offers is such an edit: send the text that the answer gives with it. " +
            "Alternatives can be sent in one call: each proposal is checked by itself. " +
            "The diagnostics of a candidate are compared with those of its base, or of the state named by \"from\": stayed, new, or no longer reported. That one stayed does not say that its cause did, and that one is no longer reported not that it is mended. While a unit has an error, others may be hidden behind it, those of your edits too. " +
            "When you have written a candidate with your own editor, a call without \"base\" tells whether the disk is the same as it. " +
            Invariant($"The {HeldStates.Maximum} states last asked for are kept, over all projects.\n\nFor the guide to Kimigayo, and for a section of its specification, call look with {{\"want\":\"guide\"}}.\n\n{Guide.OftenWrong}"))}},"inputSchema":{{Schema("input")}},"outputSchema":{{Schema("output")}},"annotations":{"readOnlyHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="stop">Cancels the call.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, CancellationToken stop)
    {
        var editor = default(EditorView);
        try
        {
            var asked = TryArguments.Read(arguments);
            var project = client.Select(asked.Project, asked.Base, stop);
            var session = project.Session;
            var from = asked.Base is null ? null : client.Find(asked.Base, "base", project);
            (var basis, editor) = from is null ? client.Read(project, stop) : (from, null);
            var compared = asked.From is { } other ? client.Find(other, "from", project) : asked.Edits is null ? null : basis;

            // Edits change no project file, so a candidate has the targets of its base.
            var key = (Target: ClientStates.Target(asked.Target, project, basis.Snapshot), asked.Mode, Debug: asked.Debug == true, From: compared?.Id);
            var (states, now) = (asked.Edits is { } edits ? this.Prepare(edits, basis, key.Target, key.Debug, stop) : [new(basis, null, [], [])], from is null);

            // A state that the request names is asked for, too: a candidate does not release its own base.
            HeldState[] made = asked.Edits is null ? [] : [.. states.Select(static x => x.State)];
            var (after, released) = client.With(made, basis, [.. compared is null ? Array.Empty<HeldState>() : [compared], .. (asked.Edits ?? []).SelectMany(static x => x).Where(static x => x.As is not null).Select(x => client.Find(x.As!, "as", project))]);
            states = states.ConvertAll(x => x with { Documents = client.DocumentsOf(x.State, after, x.Changes is null ? null : basis) }); // Once, since it looks at the disk: what is handed out is what is remembered.

            var (below, earlier) = ((ProjectsBelow?)null, (CheckUnitResult[]?)null);
            var wholes = states.ConvertAll(Whole);
            var answer = client.Number(); // Behind the checks, and before it is asked what the client knows.
            var answers = states.Zip(wholes, Answer).ToList();
            asked = asked with { Project = answers[0].Project, From = compared is null ? null : after.Number(project, compared.Id) };
            ChangedItem[] named = [];
            var (text, json) = answers is [var one] ? AnswerPage.Cut(one, asked with { Base = one.State.Number }, out named) : AnswerPage.Cut(ProposalsAnswer.Of([.. answers], asked));
            return (text, json, false, () =>
            {
                client.Keep((after, released), basis, now, named.Select(static x => x.File), answer, [.. states.Where(static x => x.Changes is not null).Select(static x => (x.State, x.Documents))]);
                foreach (var (state, whole) in states.Zip(answers))
                {
                    state.State.Begun[key] = whole;
                }
            });

            // The whole answer on a state. A continuation shows more of the one that was begun, which is not made again. Only an answer about the disk's state
            // tells what changed: what is otherwise than the client last knew it, also where that is nothing.
            TryAnswer Whole(AskedState x)
            {
                var (state, number, edited) = (x.State, after.Number(project, x.State.Id), x.Changes is null ? null : after.Number(project, basis.Id));
                if (asked.Start is null || !state.Begun.TryGetValue(key, out var whole))
                {
                    var check = session.CheckUnits(state.Snapshot, key.Target, asked.Mode, key.Debug, stop);
                    whole = TryAnswer.Create(
                        check,
                        number,
                        project.Input,
                        session.IsProjectFile ? below ??= ProjectsBelow.Look(client.Folder, stop) : null,
                        now ? client.Known.ChangedIn(state.Snapshot) : null,
                        compared is null ? null : (after.Number(project, compared.Id), UnitDifference.Of(compared.Snapshot, earlier ??= Earlier(compared.Snapshot), state.Snapshot, check.Document.Units, compared == basis ? x.Changes?.Changes : null))) with
                    {
                        Edited = x.Changes is null ? null : AnswerList<EditedItem>.Of(EditedItem.Of(x.Changes, Path.GetDirectoryName(project.Input.Value)!)) with { Since = edited },
                        Repaired = x.Repaired is [] ? null : new(x.Repaired.Count, [.. x.Repaired], Since: edited),
                    };
                }

                return whole;
            }

            TryAnswer Answer(AskedState x, TryAnswer whole)
            {
                var (state, number) = (x.State, after.Number(project, x.State.Id));
                var described = ClientStates.Describe(state, after, editor, x.Changes is null ? null : basis);
                var (edited, offered) = (x.Changes is null ? null : basis, described is { Candidate: true, Now: false });
                var (request, none) = offered ? client.Request(state, after, answer, edited, null).For(number) : default;
                var kind = whole.Tests == TestPresence.No ? RunArguments.Program : RunArguments.Test; // Without tests its program, where it has one.
                var (run, noRun) = offered && whole.Accepted && session.Refusal(state.Snapshot, key.Target, new RunArguments(Kind: kind).Call) is null ? client.RunRequest(state, after, x.Documents, key.Target, key.Debug, kind) : default;
                return whole with
                {
                    Answer = answer,
                    State = described,
                    Run = run,
                    NoRun = noRun,
                    Apply = request,
                    NoApply = none,
                    Released = released.Length == 0 ? null : after.Names(released),
                };
            }

            // The units of the state compared with; one whose project does not have the target has none.
            CheckUnitResult[] Earlier(Snapshot snapshot)
                => session.TargetsOf(snapshot).Configured is { Length: > 0 } targets && !targets.Contains(key.Target) ? [] : session.CheckUnits(snapshot, key.Target, asked.Mode, key.Debug, stop).Document.Units;
        }
        catch (TryException ex)
        {
            var (text, json) = AnswerPage.Cut(ex.Failure with { Editor = editor }, Words);
            return (text, json, true, null);
        }
    }

    /// <summary>Gets a schema without the file's line breaks. What another tool's refers to and does not define is defined as in that of <c>try</c>.</summary>
    /// <param name="name">What it describes: input or output.</param>
    /// <param name="tool">The tool.</param>
    /// <returns>The JSON.</returns>
    internal static string Schema(string name, string tool = Name)
    {
        var (schema, added) = (Read(tool), tool != Name);
        while (added)
        {
            added = false;
            foreach (Match reference in Regex.Matches(schema.ToJsonString(), @"#/\$defs/(\w+)"))
            {
                added |= schema["$defs"]!.AsObject().TryAdd(reference.Groups[1].Value, Read(Name)["$defs"]![reference.Groups[1].Value]?.DeepClone());
            }
        }

        return schema.ToJsonString(McpJsonContext.Plain.Options);

        JsonNode Read(string of)
        {
            using var stream = typeof(TryTool).Assembly.GetManifestResourceStream($"Kimi.Mcp.{of}.{name}.schema.json")!;
            return JsonNode.Parse(stream)!;
        }
    }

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
                var state = client.StateOf(candidate, from.Project);
                made.Add(new(made.Find(x => x.State.Id == state.Id)?.State ?? state, changes, repaired, []));
            }
        }

        return failed.Count == 0 ? made : throw new TryException(new([.. failed], Array.ConvertAll(proposals, static x => x.Length), client.Held.Number(from.Project, from.Id)));
    }

    // The candidate that one proposal makes, with its changes and the repairs among them as the answer tells them; or its failed edits.
    private (Snapshot? Candidate, ChangeSet Changes, List<RepairItem> Repaired, IEnumerable<FailedEdit> Failed) Prepare(WrittenEdit[] edits, int? proposal, HeldState from, string target, bool debug, CancellationToken stop)
    {
        var (folder, number, repaired) = (Path.GetDirectoryName(from.Project.Input.Value)!, client.Held.Number(from.Project, from.Id), new List<RepairItem>());

        // The edits of a repair have one number, the client's, and fail as one.
        (int Number, DocumentEdit Edit)[] made = [.. edits.SelectMany((x, i) => (x.Repair is { } repair ? Repair(repair, i + 1) : [Edit(x)]).Select(y => (i + 1, y)))];
        var (changes, candidate) = from.Project.Session.Prepare(from.Snapshot, Array.ConvertAll(made, static x => x.Edit));
        var failed = changes.Failures.Select(x => x with { Edit = made[x.Edit - 1].Number, Other = x.Other == 0 ? 0 : made[x.Other - 1].Number }).DistinctBy(static x => x.Edit);
        return (candidate, changes with { LeftAbove = [.. changes.LeftAbove.Select(x => x with { Edit = made[x.Edit - 1].Number })] }, repaired, failed.Select(x => FailedEdit.Create(x, from.Project.Input, number, proposal)));

        // No inference looks for the repair: the unit's result on the state has it, and is made again only where it is not kept.
        DocumentEdit[] Repair(RepairName x, int edit)
        {
            if (client.Find(x.State, "edits", from.Project) != from || x.Target != target || x.Debug != debug)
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
                { As: { } state } => new DocumentEdit.Restore(file, client.Find(state, "as", from.Project).Snapshot),
                _ => new DocumentEdit.Delete(file),
            };
        }
    }
}
