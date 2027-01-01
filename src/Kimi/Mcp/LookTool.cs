// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;

namespace Kimi.Mcp;

/// <summary>The tool <c>look</c>: shows what a project, a source or a declaration has, and its text, as it is written on one state of the files. It checks nothing and decides
/// nothing about the language: the core reads and finds.</summary>
/// <param name="client">What the client's tools remember.</param>
internal sealed class LookTool(ClientStates client)
{
    public const string Name = "look";

    private const int LongestWhole = 18_000; // Of a section with those inside it, which then fits one answer with what stands around it.

    private const int MostEntries = AnswerPage.Maximum / 30; // Of an outline in one answer: no entry is shorter in the data.

    private const int MostGaps = 10; // That an outline names.

    private static readonly FailureWords Words = new("Nothing is shown.", "Send a state's \"project\" with its number as \"at\", or leave out \"at\" and \"start\" to look at the files as they are now.");

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"See what a Kimigayo project declares, and its text","description":{{McpProtocol.Json(
            "Shows what the sources of a Kimigayo project declare, and their text, in code with errors too: on the files as they are on the disk now, or with \"at\" in a state that an answer of look or try showed. Reads only and checks nothing: whether the code is valid, try says.\n" +
            "Without \"place\" it lists the sources, each with its outermost declarations. With one it lists what a document, a group, a struct, an enum or a contract declares, and shows the text of any other declaration. \"want\":\"outline\" gives the comment, the signature and the Constraints of that one alone, and \"want\":\"text\" the text of any place. \"name\" finds the declarations whose Name contains a text, at every level: so ask where something is.\n" +
            "A declaration is shown as it is written: its lines, its comment, its signature and, deeper below, the lines of its body that belong to its contract, such as Constraints. Before that stand: " +
            "private, where it writes no access word; document-local, a function at the root, which only the root functions and statements of its own document can call; under ..., the condition without which it is not there; EXCLUDED, where #if or #switch leaves it out for this target and Debug setting.\n" +
            "The name behind \"declaration\" means this declaration alone. Send it as place, {\"place\":{\"declaration\":\"Shop.Order.total\"}}, or as the place of an edit of try. Where no name does, quote its text.\n" +
            "How Kimigayo itself is written: {\"want\":\"guide\"} lists the sections of its guide and of its specification, SPEC; {\"want\":\"guide\",\"section\":\"7.5\"} gives one. That needs no project.\n" +
            "Not told yet: what the library (Kimi) and the dependencies declare, what a type has from its Contracts and its base, and who uses a declaration.\n" +
            "An answer has at most 20,000 characters; one that is cut gives the request for its rest, which is of the same state whatever has changed since. look and try have the same states: each takes a number that the other showed.")}},"inputSchema":{{TryTool.Schema("input", Name)}},"outputSchema":{{TryTool.Schema("output", Name)}},"annotations":{"readOnlyHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="stop">Cancels the call.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, CancellationToken stop)
    {
        Action? sent = null;
        try
        {
            var asked = LookArguments.Read(arguments);
            if (asked.Want == LookArguments.Guide)
            {
                var (guide, guideJson) = AnswerPage.Cut(Look(asked.Section), new(Want: asked.Want, Section: asked.Section, Start: asked.Start));
                return (guide, guideJson, false, null);
            }

            var (project, now) = (client.Select(asked.Project, asked.At, stop), asked.At is null);
            var state = now ? client.StateOf(project.Session.Take(), project) : client.Find(asked.At!, "at", project);
            var (target, debug) = (ClientStates.Target(asked.Target, project, state.Snapshot), asked.Debug == true);
            var (kept, number) = (client.With([], state), client.Answers + 1);
            sent = () => client.Keep(kept, state, now, []);
            var answer = new LookAnswer
            {
                Answer = number,
                State = ClientStates.Describe(state, kept.Held, now, null),
                Project = SourceIdentity.Spelling(project.Input.Value),
                Target = target.Length == 0 ? null : target,
                Debug = debug,
                Released = kept.Released is [] ? null : kept.Held.Names(kept.Released),
                Changed = now && client.Known.ChangedIn(state.Snapshot) is { } changed ? ChangedItem.Of(changed, Path.GetDirectoryName(project.Input.Value)!) : null,
            };

            // The request names all that it rests on, so the one that goes on is answered alike: the whole is not kept, but formed anew from the state.
            asked = asked with { Project = answer.Project, Target = answer.Target, Debug = debug, At = answer.State.Number };
            (answer, asked) = Look(answer, asked, project.Session.Written(state.Snapshot, target, debug, stop), state, stop);
            var (text, json) = AnswerPage.Cut(answer, asked, out var named);
            return (text, json, false, () => client.Keep(kept, state, now, named.Select(static x => x.File)));
        }
        catch (TryException ex)
        {
            // A failure that names the state is remembered as an answer is, since the client goes on from that; it tells of no change.
            var failure = sent is null || ex.Failure is { Place: null, Next: null } ? ex.Failure : ex.Failure with { Answer = client.Answers + 1 };
            var (text, json) = AnswerPage.Cut(failure, Words);
            return (text, json, true, failure.Answer is null ? null : sent);
        }
    }

    // A section of the guide, with what is inside it or the names of that; else what there is, or what may be meant.
    private static GuideAnswer Look(string? section)
    {
        var (found, near) = section is null ? (null, Guide.Contents) : Guide.Find(section);
        var (lines, whole) = found?.Shown(LongestWhole) ?? ([], false);
        return new(Workspace.Version, found is null ? section : null, found is null ? null : Item(found), found is null ? null : AnswerList<string>.Of(lines), whole ? null : AnswerList<SectionItem>.Of((found?.Inside ?? near).Select(Item)));

        static SectionItem Item(GuideSection x) => new(x.Name, x.Heading, x.Inside.Count == 0 ? null : x.Inside.Count);
    }

    // What the request asks for: the answer with it, and the request with its place and its want as they were understood.
    private static (LookAnswer Answer, LookArguments Asked) Look(LookAnswer answer, LookArguments asked, WrittenProject written, HeldState state, CancellationToken stop)
    {
        var (input, folder) = (state.Project.Input, Path.GetDirectoryName(state.Project.Input.Value)!);
        if (!written.Own.KnowsConditions)
        {
            // Such a check ends before it reads a source, by the same preparation, so its records are the reason.
            var check = state.Project.Session.CheckUnits(state.Snapshot, answer.Target ?? string.Empty, CheckMode.Product, answer.Debug, stop);
            answer = answer with { Diagnostics = TryAnswer.Create(check, answer.State.Number, input, null, null, null).Diagnostics, ExcludedNotKnown = written.Unknown is null ? true : null, SourcesNotKnown = written.Unknown };
            if (written.Unknown is not null)
            {
                return (answer, asked);
            }
        }

        var (failure, place) = written.Find(asked.Place?.Document is { } named ? IdentityOf(named) : null, asked.Place?.Declaration);
        if (place?.Module.Name is not null || place is null)
        {
            throw NoPlace(failure ?? new(0, EditReason.DependencyFile, input));
        }

        var want = asked.Want ?? (place.IsOutlined ? LookArguments.Outline : LookArguments.Text);
        var source = place.Document is { } document ? TryAnswer.Name(document.Value, folder) : null;
        asked = asked with { Want = want, Place = asked.Place is null ? null : asked.Place with { Document = source } };
        answer = answer with { Place = asked.Place, ForTests = place.Document is { } one && place.Module.IsForTests(one) ? true : null };
        if (want == LookArguments.Text)
        {
            (failure, var text) = place.Module.Text(place, asked.Place!.PartOf, asked.Place.Quote);
            return text is null ? throw NoPlace(failure!) : (answer with { Text = AnswerList<string>.Of(text.Lines), Line = text.Line, Excluded = text.Excluded }, asked);
        }

        // As many entries from the first one on as can have room.
        var outline = new Outline(place, asked.DetailOf, asked.Name);
        var gaps = place.Document is null && asked.Name is null ? [] : DeclarationPlaces.GapsOf(place.In); // In the outline of the project each source says it.
        var first = asked.Start is { } start && AnswerPlace.Read(start) is { List: AnswerPlace.Outline } from ? from.Item : 1;
        var entries = Enumerable.Range(first - 1, Math.Clamp(outline.Count - first + 1, 0, MostEntries)).Select(x => outline[x]);
        answer = answer with
        {
            Gaps = gaps is [] ? null : new(gaps.Length, [.. gaps.Take(MostGaps).Select(x => new GapItem(TryAnswer.Name(x.File.Value, folder), x.Unread))]),
            Name = asked.Name,
            Detail = asked.Detail,
            Searched = asked.Name is null ? null : outline.Searched,
            Sources = asked.Name is null ? null : place.In.Length,
            Outline = new(outline.Count, [.. entries.Select(x => x with { File = TryAnswer.Name(x.File, folder), Document = x.Document is null ? null : TryAnswer.Name(x.Document, folder) })], first == 1 ? null : first),
        };
        return (answer, asked);

        SourceIdentity IdentityOf(string document)
            => SourceIdentity.TryFromPath(document.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) ? document : Path.Combine(folder, document), out var path) ? path :
                throw TryException.Refuse(RefusalReason.BadArgument, "place", $"\"{DiagnosticText.Bound(document).Text}\" can be no document's name.");

        // By an edit's rules and words, but for those that speak of an edit.
        TryException NoPlace(EditFailure x)
        {
            if (x.Reason == EditReason.DependencyFile || x.Module is not null || x.Reason == EditReason.ModuleNotRead || x.File.IsBuiltIn)
            {
                return TryException.Refuse(RefusalReason.NotToldYet, "place", "look does not tell yet what the library or a dependency declares. Of the library SPEC tells much: {\"section\":\"4\"} of arrays, slices, ranges and dictionaries, {\"section\":\"22\"} of more. Name a place of the project's own sources.");
            }

            var item = FailedEdit.Create(x with { Parts = x.Parts is null ? null : [.. x.Parts.Where(static y => LookPlace.Parts.Contains(WrittenEdit.Parts[(int)y]))] }, input, answer.State.Number, null);
            var message = x.Reason switch
            {
                EditReason.NotThere => $"{item.File} is not there.",
                EditReason.NotRead => $"{item.File} could not be read in this state, so what stands there is not known.",
                EditReason.NotUtf8 => $"{item.File} is no UTF-8 text in this state, so nothing of it can be shown.",
                EditReason.ProjectOrLockFile or EditReason.OutsideTheProject => $"{item.File} is no source of the project, and only its sources are shown.",
                _ => item.Message,
            };
            return new(new(TryFailureKind.PlaceNotDecided, $"State {answer.State.Number} gives no single place that can be shown.", null, "place") { Place = item with { Failure = TryFailureKind.PlaceNotDecided, Message = message }, Released = answer.Released });
        }
    }
}
