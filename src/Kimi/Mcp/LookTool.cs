// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Testing;

namespace Kimi.Mcp;

/// <summary>The tool <c>look</c>: shows what a project, a source or a declaration has, and its text, as it is written on one state of the files, and which tests the check of it
/// found. It decides nothing about the language: the core reads, finds and checks.</summary>
/// <param name="client">What the client's tools remember.</param>
internal sealed class LookTool(ClientStates client)
{
    public const string Name = "look";

    private const int LongestWhole = 18_000; // Of a section with those inside it, which then fits one answer with what stands around it.

    private const int MostEntries = AnswerPage.Maximum / 30; // Of an outline or of the tests in one answer: no entry is shorter in the data.

    private const int MostGaps = 10; // That an outline names.

    private const int MostModules = 10; // That an outline names, each with a request.

    private static readonly FailureWords Words = new("Nothing is shown.", "Send a state's \"project\" with its number as \"at\", or leave out \"at\" and \"start\" to look at the files as they are now.");

    /// <summary>Gets the JSON that describes the tool.</summary>
    public static string Description { get; } = $$"""
        {"name":"{{Name}}","title":"See what a Kimigayo project declares, and its text","description":{{McpProtocol.Json(
            "Shows what the sources of a Kimigayo project declare, and their text, in code with errors too: on the files as they are on the disk now, or with \"at\" in a state that an answer of look or try showed. Reads only and, but for the list of tests, checks nothing: whether the code is valid, try says.\n" +
            "Without \"place\" it lists the sources, each with its outermost declarations. With one it lists what a document, a group, a struct, an enum or a contract declares, and shows the text of any other declaration. \"want\":\"outline\" gives the comment, the signature and the Constraints of that one alone, and \"want\":\"text\" the text of any place. \"name\" finds the declarations whose Name contains a text, at every level, and counts those of the library and the dependencies: so ask where something is.\n" +
            "{\"place\":{\"module\":\"Kimi\"}} lists what the library offers your code; a dependency's name in place of Kimi lists what that does. Array.append as declaration finds the library's.\n" +
            "A declaration is shown as it is written: its lines, its comment, its signature and, deeper below, the lines of its body that belong to its contract, such as Constraints. Before that stand: " +
            "private, where it writes no access word; document-local, a function at the root, which only the root functions and statements of its own document can call; under ..., the condition without which it is not there; EXCLUDED, where #if or #switch leaves it out for this target and Debug setting.\n" +
            "The name behind \"declaration\" means this declaration alone. Send it as place, {\"place\":{\"declaration\":\"Shop.Order.total\"}}, or, of the project's own, as \"declaration\" in an edit of try. Where no name does, quote its text.\n" +
            "{\"want\":\"tests\"} lists the project's tests by their full names, each with its line, as the check of them finds them; nothing is built or run. Run takes such a name, or a part of it, as \"filter\".\n" +
            "How Kimigayo itself is written: {\"want\":\"guide\"} lists the sections of its guide and of its specification, SPEC; {\"want\":\"guide\",\"section\":\"7.5\"} gives one. The guide and the library need no project.\n" +
            "Not told yet: what a fixed array [N of T] has, what a type has from its Contracts and its base, and who uses a declaration.\n" +
            "An answer has at most 20,000 characters; one that is cut gives the request for its rest, which is of the same state whatever has changed since. look and try have the same states: each takes a number that the other showed.")}},"inputSchema":{{TryTool.Schema("input", Name)}},"outputSchema":{{TryTool.Schema("output", Name)}},"annotations":{"readOnlyHint":true,"openWorldHint":false} }
        """;

    /// <summary>Answers one call.</summary>
    /// <param name="arguments">The arguments, an object or nothing.</param>
    /// <param name="stop">Cancels the call.</param>
    /// <returns>The answer in both forms, whether it is a failure, and what is remembered once it is sent.</returns>
    /// <exception cref="OperationCanceledException">The call was cancelled.</exception>
    public (string Text, string Json, bool Failed, Action? Sent) Call(JsonElement arguments, CancellationToken stop)
    {
        var (number, sent, editor, next) = (default(int?), default(Action), default(EditorView), default(LookArguments));
        try
        {
            var asked = LookArguments.Read(arguments);
            if (asked.Want == LookArguments.Guide)
            {
                var (guide, guideJson) = AnswerPage.Cut(Look(asked.Section), new(Want: asked.Want, Section: asked.Section, Start: asked.Start));
                return (guide, guideJson, false, null);
            }

            // The library is this compiler's and of no state, so nothing is remembered of such an answer. What may be the library's gets the request that says so.
            if (asked is { At: null, Want: not LookArguments.Tests } and not { Place: null, Name: null } && asked.Project is null && ProjectSelection.Select(client.Folder, null).IsNothing)
            {
                if (asked.Place is { IsOfLibrary: true } place)
                {
                    var (library, libraryJson) = Library(asked, place, client.Folder);
                    return (library, libraryJson, false, null);
                }

                next = asked.Place is null ? asked with { Place = new(Module: WrittenProject.Library) } :
                    asked.Place is { Document: null, Declaration: { } name } && WrittenProject.LibraryAlone(string.Empty).Declares(WrittenModule.FirstOf(name)) ? asked with { Place = asked.Place with { Declaration = $"{WrittenProject.Library}.{name}" } } : null;
            }

            var (project, now) = (client.Select(asked.Project, asked.At, stop), asked.At is null);
            (var state, editor) = now ? client.Read(project, stop) : (client.Find(asked.At!, "at", project), null);
            var (target, debug) = (ClientStates.Target(asked.Target, project, state.Snapshot), asked.Debug == true);
            var kept = client.With([], state);
            sent = () => client.Keep(kept, state, now, [], number!.Value);
            var described = ClientStates.Describe(state, kept.Held, editor, null);
            var answer = new LookAnswer
            {
                State = described,
                Project = SourceIdentity.Spelling(project.Input.Value),
                Target = target.Length == 0 ? null : target,
                Debug = debug,
                Released = kept.Released is [] ? null : kept.Held.Names(kept.Released),
                Changed = now && client.Known.ChangedIn(state.Snapshot) is { } changed ? ChangedItem.Of(changed, Path.GetDirectoryName(project.Input.Value)!) : null,
            };

            // The request names all that it rests on, so the one that goes on is answered alike: the whole is not kept, but formed anew from the state.
            asked = asked with { Project = answer.Project, Target = answer.Target, Debug = debug, At = described.Number };
            (answer, asked) = asked.Want == LookArguments.Tests ? (Tests(answer, asked, state, stop), asked) : Look(answer, asked, project.Session.Written(state.Snapshot, target, debug, stop), state, stop);
            number = client.Number();
            var (text, json) = AnswerPage.Cut(answer with { Answer = number.Value }, asked, out var named);
            return (text, json, false, () => client.Keep(kept, state, now, named.Select(static x => x.File), number.Value));
        }
        catch (TryException ex)
        {
            // A failure that names the state is remembered as an answer is, since the client goes on from that; it tells of no change.
            var failure = ex.Failure with { Editor = editor, Next = ex.Failure.Next ?? (ex.Failure.Projects is { Count: > 0 } ? null : next) }; // Where projects lie further down, one of them is meant.
            failure = sent is null || failure is { Place: null, Next: null } ? failure : failure with { Answer = number ??= client.Number() };
            var (text, json) = AnswerPage.Cut(failure, Words);
            return (text, json, true, failure.Answer is null ? null : sent);
        }
    }

    // What the request asks for of the library, where no project is.
    private static (string Text, string Json) Library(LookArguments asked, LookPlace place, string folder)
    {
        var (targets, own) = WrittenProject.LibraryTargets;
        asked = asked with { Target = ClientStates.Target(asked.Target, "This compiler", targets, own) };
        var found = WrittenProject.LibraryAlone(asked.Target).Find(place.Document is { } source ? SourceIdentity.FromPath(source) : null, place.Declaration);
        var (answer, shown) = Show(new() { NoProjectIn = SourceIdentity.Spelling(folder), Target = asked.Target }, asked, found, WrittenProject.NoProject);
        return AnswerPage.Cut(answer, shown, out _);
    }

    // A section of the guide, with what is inside it or the names of that; else what there is, or what may be meant.
    private static GuideAnswer Look(string? section)
    {
        var (found, near) = section is null ? (null, Guide.Contents) : Guide.Find(section);
        var (lines, whole) = found?.Shown(LongestWhole) ?? ([], false);
        return new(Workspace.Version, found is null ? section : null, found is null ? null : Item(found), found is null ? null : AnswerList<string>.Of(lines), whole ? null : AnswerList<SectionItem>.Of((found?.Inside ?? near).Select(Item)));

        static SectionItem Item(GuideSection x) => new(x.Name, x.Heading, x.Inside.Count == 0 ? null : x.Inside.Count);
    }

    // The tests that the check of the Test unit found, as many from the first one on as can have room; or what that check says, which then knows none.
    private static LookAnswer Tests(LookAnswer answer, LookArguments asked, HeldState state, CancellationToken stop)
    {
        var (session, target) = (state.Project.Session, answer.Target ?? string.Empty);
        var check = TryAnswer.Create(session.CheckUnits(state.Snapshot, target, CheckMode.Test, asked.Debug == true, stop), asked.At!, state.Project.Input, null, null, null);
        answer = answer with { Checked = true, Unit = check.Units[0] };
        if (!check.Accepted)
        {
            return answer with { Diagnostics = check.Diagnostics };
        }

        var all = session.Check(state.Snapshot, target, CheckMode.Test, asked.Debug == true, stop).Output.Tests!; // The result that stands.
        var choice = TestChoice.Of(asked.Name);
        var (taken, first, others) = (Array.FindAll(all, choice.Takes), FirstOf(asked, AnswerPlace.Tests), check.NotChecked!.Items!.Where(static x => x.What is UncheckedKind.Target or UncheckedKind.Debug).ToArray());
        return answer with
        {
            NotChecked = others is [] ? null : AnswerList<NotCheckedItem>.Of(others),
            Name = asked.Name,
            Searched = asked.Name is null ? null : all.Length,
            Tests = new(taken.Length, [.. taken.Skip(first - 1).Take(MostEntries).Select(x => new TestItem(x.Name, x.File, x.Line, all.Count(new TestChoice(null, x.Name).Takes) == 1 ? null : x.CaseId))], first == 1 ? null : first),
        };
    }

    // The number of the entry at which the request begins in a list.
    private static int FirstOf(LookArguments asked, int list) => asked.Start is { } start && AnswerPlace.Read(start) is var from && from?.List == list ? from.Value.Item : 1;

    // What the request asks for of a project.
    private static (LookAnswer Answer, LookArguments Asked) Look(LookAnswer answer, LookArguments asked, WrittenProject written, HeldState state, CancellationToken stop)
    {
        var (input, folder) = (state.Project.Input, Path.GetDirectoryName(state.Project.Input.Value)!);
        if (written.Unknown is { } unknown)
        {
            return (answer with { Diagnostics = Reasons(CheckMode.Product), SourcesNotKnown = unknown }, asked);
        }

        if (asked.Place?.Module is { } module && !written.Modules.Any(x => x.Name == module))
        {
            throw TryException.Refuse(RefusalReason.BadArgument, "place", $"The project can name no module \"{DiagnosticText.Bound(module).Text}\"; it has {string.Join(", ", written.Modules.Select(static x => x.Name))}.");
        }

        var found = asked.Place?.Module is { } other ? written.Find(other, null, null) : written.Find(asked.Place?.Document is { } named ? IdentityOf(named) : null, asked.Place?.Declaration);
        if (found.Place is { Module: { KnowsConditions: false } unsure })
        {
            answer = answer with { Diagnostics = Reasons(unsure.Name is null ? CheckMode.Product : null), ExcludedNotKnown = true };
        }

        return Show(answer with { Modules = asked.Place is null ? ModulesOf() : null }, asked, found, input);

        // Such a check ends before it reads a source, by the same preparation, so its records are the reason.
        AnswerList<DiagnosticItem> Reasons(CheckMode? mode)
            => TryAnswer.Create(state.Project.Session.CheckUnits(state.Snapshot, answer.Target ?? string.Empty, mode, asked.Debug == true, stop), asked.At!, input, null, null, null).Diagnostics;

        // The other modules by their names; where a Name is looked for, those that have it first, each with the request that shows it.
        AnswerList<ModuleItem> ModulesOf()
        {
            var all = written.Modules.Select(static x => new ModuleItem(x.Name, x.ForTests ? true : null)).Select(x => asked.Name is null ? x : Searched(x)).ToArray();
            return new(all.Length, [.. all.OrderBy(static x => x.Count == 0).Take(MostModules)]);
        }

        ModuleItem Searched(ModuleItem x)
        {
            if (written.Find(x.Name, null, null).Place is not { } whole)
            {
                return x with { Unread = true };
            }

            var (count, gaps) = (new Outline(whole, OutlineDetail.Minimal, asked.Name).Count, DeclarationPlaces.GapsOf(whole.In).Length);
            return x with { Count = count, Gaps = gaps == 0 ? null : gaps, Next = count == 0 ? null : asked with { Place = new(Module: x.Name), Start = null } };
        }

        SourceIdentity IdentityOf(string document)
            => SourceIdentity.TryFromPath(document.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) ? document : Path.Combine(folder, document), out var path) ? path :
                throw TryException.Refuse(RefusalReason.BadArgument, "place", $"\"{DiagnosticText.Bound(document).Text}\" can be no document's name.");
    }

    // The place that was found: the answer with it, and the request with its place and its want as they were understood.
    private static (LookAnswer Answer, LookArguments Asked) Show(LookAnswer answer, LookArguments asked, (EditFailure? Failure, WrittenPlace? Place) found, SourceIdentity input)
    {
        var (failure, folder) = (found.Failure, Path.GetDirectoryName(input.Value)!);
        if (found.Place is not { } place)
        {
            throw NoPlace(failure!);
        }

        var want = asked.Want ?? (place.IsOutlined ? LookArguments.Outline : LookArguments.Text);
        var source = place.Document is { } document ? TryAnswer.Name(document.Value, folder) : null;
        asked = asked with { Want = want, Place = asked.Place is null ? null : asked.Place with { Document = source, Declaration = place.Asked is null ? asked.Place.Declaration : $"{WrittenProject.Library}.{place.Asked}" } };
        answer = answer with { Place = asked.Place, ForTests = asked.Place is not null && place.Module.IsForTests(place.Document ?? default) ? true : null, Asked = place.Asked, Unusable = place.Declaration is { } declared && !place.Module.Reaches(declared) ? true : null };
        if (want == LookArguments.Text)
        {
            (failure, var text) = place.Module.Text(place, asked.Place!.PartOf, asked.Place.Quote);
            return text is null ? throw NoPlace(failure!) : (answer with { Text = AnswerList<string>.Of(text.Lines), Line = text.Line, Excluded = text.Excluded }, asked);
        }

        // As many entries from the first one on as can have room.
        var outline = new Outline(place, asked.DetailOf, asked.Name);
        var gaps = place.Document is null && asked.Name is null && place.Module.Name is null ? [] : DeclarationPlaces.GapsOf(place.In); // In the outline of the project each source says it.
        var first = FirstOf(asked, AnswerPlace.Outline);
        var entries = Enumerable.Range(first - 1, Math.Clamp(outline.Count - first + 1, 0, MostEntries)).Select(x => outline[x]);
        answer = answer with
        {
            Gaps = gaps is [] ? null : new(gaps.Length, [.. gaps.Take(MostGaps).Select(x => new GapItem(TryAnswer.Name(x.File.Value, folder), x.Unread))]),
            Name = asked.Name,
            Detail = asked.Detail,
            Searched = asked.Name is null ? null : outline.Searched,
            Sources = asked.Name is null ? null : place.In.Length,
            OutOfReach = outline.OutOfReach == 0 ? null : outline.OutOfReach,
            Outline = new(outline.Count, [.. entries.Select(x => x with { File = TryAnswer.Name(x.File, folder), Document = x.Document is null ? null : TryAnswer.Name(x.Document, folder) })], first == 1 ? null : first),
        };
        return (answer, asked);

        // By an edit's rules and words, but for those that speak of an edit.
        TryException NoPlace(EditFailure x)
        {
            var item = FailedEdit.Create(x with { Parts = x.Parts is null ? null : [.. x.Parts.Where(static y => LookPlace.Parts.Contains(WrittenEdit.Parts[(int)y]))] }, input, asked.At, null);
            var message = x.Reason switch
            {
                EditReason.NotThere => $"{item.File} is not there.",
                EditReason.NotRead => $"{item.File} could not be read in this state, so what stands there is not known.",
                EditReason.NotUtf8 => $"{item.File} is no UTF-8 text in this state, so nothing of it can be shown.",
                EditReason.ProjectOrLockFile or EditReason.OutsideTheProject or EditReason.DependencyFile => $"{item.File} is no source of the project or of a module that it can name, and only these are shown.",
                _ => item.Message,
            };
            return new(new(TryFailureKind.PlaceNotDecided, $"{(asked.At is null ? "The library" : $"State {asked.At}")} gives no single place that can be shown.", null, "place") { Place = item with { Failure = TryFailureKind.PlaceNotDecided, Message = message }, Released = answer.Released });
        }
    }
}
