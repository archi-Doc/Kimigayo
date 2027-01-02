// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Testing;
using static System.FormattableString;

namespace Kimi.Mcp;

/// <content>The text form of an answer of <c>look</c>.</content>
internal static partial class AnswerText
{
    /// <summary>Writes an answer of <c>look</c> or a part of one.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="maximum">The most characters of an answer.</param>
    /// <returns>The text.</returns>
    public static string Of(LookAnswer answer, int maximum)
    {
        var text = new StringBuilder();
        if (answer.Part is { } part)
        {
            var (here, elsewhere) = (new List<string>(), new List<string>());
            Tell("NOT CHECKED", answer.NotChecked, here, elsewhere);
            Tell("CHANGED", answer.Changed, here, elsewhere);
            Tell("DIAGNOSTICS", answer.Diagnostics, here, elsewhere);
            Tell("OUTLINE", answer.Outline, here, elsewhere);
            Tell("TEXT", answer.Text, here, elsewhere);
            Tell("TESTS", answer.Tests, here, elsewhere);
            text.Append(Of(part, maximum, here, elsewhere));
        }

        text.Append((answer.Unit, answer.SourcesNotKnown) switch
        {
            ({ Accepted: true } unit, _) => $"CHECKED: the Test unit is accepted in this state{(unit.Warnings == 0 ? string.Empty : $" with {Number(unit.Warnings, "warning")}, which try shows")}, and these are its tests. Nothing was built or run.\n",
            ({ } unit, _) => $"NOT KNOWN which tests there are: the Test unit is {Verdict(unit)} in this state, {Number(unit.Errors, "error")}, {Number(unit.Warnings, "warning")}. DIAGNOSTICS says why.\n",
            (_, null) => "NOT CHECKED: read from the text alone, so nothing here says that the code is valid.\n",
            (_, EditReason.ProjectNotLoaded) => "NOT CHECKED: the project does not load in this state, so which files are its sources is not known. DIAGNOSTICS says why.\n",
            _ => "NOT CHECKED: the configuration of the project is refused in this state, so its sources were not read. DIAGNOSTICS says why.\n",
        });
        text.Append(answer.State is not { } state ? $"The library of this compiler, as a project for {answer.Target} sees it; no project stands in {answer.NoProjectIn} itself, and the folders below it were not searched.\n" :
            $"{Numbered(answer.Answer)}State {state.Number}: {Of(state)}.{Besides(state.Editor)}\n{Named(answer.Project!, answer.Target, answer.Debug == true)}{Of(answer.Released)}");
        text.Append(answer.ExcludedNotKnown is null ? string.Empty : "What #if and #switch exclude is not known for this target, so nothing is marked as excluded. DIAGNOSTICS says why.\n");
        if (answer.NotChecked is { } other)
        {
            List(text, other, Invariant($"NOT CHECKED, where other tests may stand ({other.Count}):"), string.Empty, static (x, _) => Of(x));
        }

        Changes(text, answer.Changed, answer.State?.Now == true);
        if (answer.Changed is { } changed)
        {
            text.Append(changed.Count == (changed.Items?.Length ?? 0) ? string.Empty : Invariant($"CHANGED: {changed.Count - (changed.Items?.Length ?? 0)} more, which the next answer on the files names.\n"));
        }

        if (answer.Diagnostics is { } found)
        {
            List(text, found, Invariant($"DIAGNOSTICS ({found.Count}), of {(answer.Unit is null ? "a check that ended before it read a source" : "the Test unit")}:"), "DIAGNOSTICS: none.", Counted(found));
        }

        if (answer.Outline is { } outline)
        {
            var (title, empty) = TitleOf(answer, outline.Count);
            List(text, outline, title, empty, static (x, _) => Of(x));
        }

        if (answer is { Name: not null, Modules: { Items: { } some } modules })
        {
            List(text, modules, Invariant($"MODULES ({modules.Count}{(some.Length == modules.Count ? string.Empty : $", of which {some.Length} are shown")}), how many declarations with such a Name your code can use of each:"), string.Empty, static (x, _) => Of(x));
        }

        if (answer.Text is { } lines)
        {
            var width = Invariant($"{answer.Line + lines.Count - (lines.First ?? 1)}").Length;
            var what = $"{(answer.Place!.Quote is null ? string.Empty : "the lines of the quotation in ")}{(answer.Place.Part is { } of ? $"the {of} of " : string.Empty)}{(answer.Place.Declaration is { } name ? name + " in " : string.Empty)}{answer.Place.Document}{ForTests(answer.ForTests)}";
            List(
                text,
                lines,
                Invariant($"TEXT ({lines.Count}) of {what}, by lines.{Whose(answer)}{(answer.Excluded is null ? string.Empty : $" EXCLUDED: {string.Join("; ", answer.Excluded.Select(static x => $"{Lines(x.Line, x.EndLine)} by {Of(x.By)}"))}.")}"),
                $"TEXT of {what}: it is empty.",
                (x, i) => $"{Invariant($"{answer.Line + i - (lines.First ?? 1)}").PadLeft(width)} |{(x.Length == 0 ? string.Empty : " " + x)}");
        }

        if (answer.Tests is { } tests)
        {
            var (caseId, filter) = TestChoice.Of(answer.Name);
            var named = (caseId, filter) switch
            {
                ({ }, _) => $" with the CaseId {caseId}",
                (_, { }) => $" whose full name contains {DiagnosticText.Bound(filter).Text}",
                _ => string.Empty,
            };
            List(
                text,
                tests,
                Invariant($"TESTS{named} ({tests.Count}{(answer.Searched is { } all ? Invariant($" of {all}") : string.Empty)}), by full name, each with the line of its func:"),
                answer.Searched is { } none ? Invariant($"TESTS{named}: none of {none}.") : "TESTS: none. The accepted Test unit has no #Test.",
                static (x, _) => Invariant($"{x.Name}, {x.File}:{x.Line}{(x.CaseId is null ? string.Empty : ", CaseId " + x.CaseId)}"));
        }

        return text.ToString();
    }

    /// <summary>Writes an answer on the guide or a part of one.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="maximum">The most characters of an answer.</param>
    /// <returns>The text.</returns>
    public static string Of(GuideAnswer answer, int maximum)
    {
        var text = new StringBuilder();
        if (answer.Part is { } part)
        {
            var (here, elsewhere) = (new List<string>(), new List<string>());
            Tell("LINES", answer.Text, here, elsewhere);
            Tell("SECTIONS", answer.Sections, here, elsewhere);
            text.Append(Of(part, maximum, here, elsewhere));
        }

        text.Append((answer.Section, answer.Asked) switch
        {
            ({ } section, _) => $"{section.Name} {section.Heading}{(section.Inside is null || answer.Sections is not null ? string.Empty : $", with the {Number(section.Inside.Value, "section")} inside it")}, of kimi {answer.Kimi}. Where GUIDE and SPEC differ, SPEC holds.\n",
            (_, { } asked) => $"\"{DiagnosticText.Bound(asked).Text}\" means no single section of GUIDE and SPEC, of kimi {answer.Kimi}.\n",
            _ => $"GUIDE AND SPEC of kimi {answer.Kimi}. GUIDE is an introduction and holds no rule; where it and SPEC differ, SPEC holds.\nFor a section call look with {{\"want\":\"guide\",\"section\":\"7.5\"}}, SPEC's by its number, or {{\"want\":\"guide\",\"section\":\"GUIDE 4\"}}.\n",
        }).Append("This compiler does not hold the other documents that they name: IMPL, which has chapters 20 and 21 and Appendix A, LIBRARY, STATUS and STYLE. What the library offers, look shows with {\"place\":{\"module\":\"Kimi\"}}.\n");
        if (answer.Text is { } lines)
        {
            List(text, lines, $"{Number(lines.Count, "line")}:", string.Empty, static (x, _) => x);
        }

        if (answer.Sections is { } sections)
        {
            var title = answer.Section is not null ? "SECTIONS inside it ({0}), not shown: ask for each by its name:" : answer.Asked is null ? "SECTIONS ({0}):" : "SECTIONS that may be meant ({0}):";
            List(text, sections, string.Format(CultureInfo.InvariantCulture, title, sections.Count), string.Empty, static (x, _) => $"{x.Name} {x.Heading}{(x.Inside is null ? string.Empty : Invariant($" ({x.Inside} inside)"))}");
        }

        return text.ToString();
    }

    // What an outline is of, and what it does not say.
    private static (string Title, string Empty) TitleOf(LookAnswer answer, int count)
    {
        const string statements = " Statements and variables at the root, and aliases without a Name, are not listed: ask for the text.";
        var (place, tests, full) = (answer.Place, ForTests(answer.ForTests), answer.Detail == LookArguments.Full);
        var missing = answer.Gaps is not { Items: { } gaps } all ? string.Empty :
            $" {Number(all.Count, "source")} could not be read whole, so a declaration may be missing. {string.Join("; ", gaps.Select(Of))}{(gaps.Length == all.Count ? string.Empty : Invariant($"; and {all.Count - gaps.Length} more{(place?.Module is null ? ", which the outline of the project marks" : string.Empty)}"))}.";
        var told = answer.Detail == LookArguments.Minimal ? " Comments are not shown." : full && answer.Name is null ? " Every level is listed." : string.Empty;
        var reach = (answer.OutOfReach is null ? string.Empty : $" Not listed: {Number(answer.OutOfReach.Value, "declaration")} that only the code of this module can use.") + Whose(answer);
        if (answer.Name is { } name)
        {
            var (found, searched) = (count == 0 ? "none" : Invariant($"{count}"), place is null or { Module: not null } ? $"the {Number(answer.Sources!.Value, "source")} of {place?.Module ?? "the project"}" : place.Declaration is null ? place.Document : $"{place.Declaration} in {place.Document}");
            var title = Invariant($"OUTLINE, Names that contain {DiagnosticText.Bound(name).Text}: {found} of the {Number(answer.Searched!.Value, "declaration")} that could be read in {searched}{tests}, excluded ones included.{reach}{told} Capital and small letters are different.{(count == 0 && name.Contains('.', StringComparison.Ordinal) ? " A Name is looked for alone: send the whole as declaration in \"place\"." : string.Empty)} Local variables and parameters have no entry; {(place is null ? "MODULES has those of the library and the dependencies" : "nothing else was searched")}.{missing}");
            return (title, title);
        }

        return place switch
        {
            null => (Invariant($"OUTLINE ({count}, sources included) of the project: its sources, each with its {(full ? string.Empty : "outermost ")}declarations. What its modules ({answer.Modules!.Count}) declare is not listed: {string.Join("; ", answer.Modules.Items!.Select(static x => x.Name + (x.Name == WrittenProject.Library ? ", the library" : ForTests(x.ForTests))))}{(answer.Modules.Items!.Length == answer.Modules.Count ? string.Empty : Invariant($" and {answer.Modules.Count - answer.Modules.Items.Length} more"))}. Ask for each as {{\"place\":{{\"module\":\"Kimi\"}}}}.{statements}{told}"), "OUTLINE of the project: it has no source."),
            { Module: { } module } when (module == WrittenProject.Library ? $"{module}, the library of this compiler" : $"{module}, a dependency{tests}") is var of =>
                (Invariant($"OUTLINE ({count}) of {of}: its {(full ? string.Empty : "outermost ")}declarations that your code can use.{reach}{(module == WrittenProject.Library ? " Code can leave out \"Kimi.\" where neither a declaration nor a dependency of yours has the name." : string.Empty)}{told}{missing}"), $"OUTLINE of {of}: no declaration that your code can use {(missing.Length == 0 ? "stands there" : "could be read")}.{reach}{missing}"),
            { Declaration: null } => (Invariant($"OUTLINE ({count}) of {place.Document}{tests}.{reach}{statements}{told}{missing}"), $"OUTLINE of {place.Document}{tests}: no declaration {(answer.OutOfReach is null ? string.Empty : "that your code can use ")}{(missing.Length == 0 ? "stands there" : "could be read")}.{reach}{statements}{missing}"),
            _ => (Invariant($"OUTLINE ({count}) of {place.Declaration}{tests}: itself and what is declared in it. What a type has from its Contracts and its base is not listed.{reach}{told}{missing}"), string.Empty),
        };
    }

    // What a declaration of another module is to the project.
    private static string Whose(LookAnswer x)
        => (x.Asked is null ? string.Empty : $" The project has no {DiagnosticText.Bound(x.Asked).Text} that could be read: this is the library's.") + (x.Unusable is null ? string.Empty : " Only the code of its module can use it.");

    private static string Of(ModuleItem x)
        => $"{x.Name}{ForTests(x.ForTests)}: " + (x.Count is not { } count ? "not known, since a check does not get as far as its sources. Call try, which says why." :
            $"{(count == 0 ? "none" : Invariant($"{count}"))}{(x.Gaps is null ? string.Empty : $", but {Number(x.Gaps.Value, "source")} of it could not be read whole")}.{(x.Next is null ? string.Empty : $" Call {Request(x.Next)}")}");

    private static string ForTests(bool? so) => so is null ? string.Empty : ", for tests alone";

    private static string Lines(int first, int last) => first == last ? Invariant($"{first}") : Invariant($"{first}-{last}");

    private static string Of(Exclusion x)
        => $"{x.Directive}, line {Invariant($"{x.Line}")}{(x.InError is null ? string.Empty : $", {(x.Directive.StartsWith("#case", StringComparison.Ordinal) ? "in a #switch with an error" : "whose condition has an error")}, which try shows")}";

    private static string Of(OutlineEntry x)
    {
        if (x.Line is null)
        {
            var said = x.Unread switch
            {
                UnreadReason.NotUtf8 => "not read: it is no UTF-8 text",
                null => (x.Declarations == 0 ? "no declarations" : Number(x.Declarations!.Value, "declaration")) + (x.SyntaxErrors is null ? string.Empty : ". It has syntax errors, so a declaration may be missing"),
                _ => "not read: it could not be read",
            };
            return $"{x.File}{ForTests(x.ForTests)}: {said}";
        }

        var text = new StringBuilder($"{x.File}:{Lines(x.Line.Value, x.EndLine!.Value)} ");
        text.Append(x.Declaration is null ? $"{x.Path}, no name means it alone: quote its text" : Name(x.Document, x.Declaration));
        text.Append(ForTests(x.ForTests)).Append(x.Access is null ? string.Empty : ", " + x.Access);
        text.Append(x.Premise is null ? string.Empty : ", under " + x.Premise.ReplaceLineEndings(" "));
        text.Append(x.Inside is null ? string.Empty : $", {Number(x.Inside.Value, "declaration")} inside");
        text.Append(x.NoInit is null ? string.Empty : ", without a written init: it may have an implicit one");
        text.Append(x.Excluded is null ? string.Empty : ", EXCLUDED by " + Of(x.Excluded));
        text.Append(x.Guessed is null ? string.Empty : "; its header has a syntax error, so what is shown of it is a guess");
        Block("  ", "/// ", x.Comment, x.CommentLinesLeftOut);
        foreach (var attribute in x.Attributes ?? [])
        {
            Block("  ", string.Empty, attribute, null);
        }

        Block("  ", string.Empty, x.Signature, x.SignatureLinesLeftOut);
        foreach (var clause in x.Clauses ?? [])
        {
            Block("      ", string.Empty, clause, null);
        }

        text.Append(x.Given is null ? string.Empty : "\n      given by the language: " + string.Join("; ", x.Given));

        return text.ToString();

        void Block(string indent, string mark, string? lines, int? left)
        {
            foreach (var line in lines?.Split('\n') ?? [])
            {
                text.Append('\n').Append((indent + mark + line).TrimEnd());
            }

            text.Append(left is null ? string.Empty : $" ({Number(left.Value, "more line")})");
        }
    }
}
