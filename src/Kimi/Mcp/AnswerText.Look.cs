// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Kimi.Csp;
using Kimi.Diagnostics;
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
            Tell("CHANGED", answer.Changed, here, elsewhere);
            Tell("DIAGNOSTICS", answer.Diagnostics, here, elsewhere);
            Tell("OUTLINE", answer.Outline, here, elsewhere);
            Tell("TEXT", answer.Text, here, elsewhere);
            text.Append(Of(part, maximum, here, elsewhere));
        }

        text.Append("NOT CHECKED: ").Append(answer.SourcesNotKnown switch
        {
            null => "read from the text alone, so nothing here says that the code is valid.\n",
            EditReason.ProjectNotLoaded => "the project does not load in this state, so which files are its sources is not known. DIAGNOSTICS says why.\n",
            _ => "the configuration of the project is refused in this state, so its sources were not read. DIAGNOSTICS says why.\n",
        });
        text.Append($"State {answer.State.Number}: {Of(answer.State)}.\n").Append(Named(answer.Project, answer.Target, answer.Debug)).Append(Of(answer.Released));
        text.Append(answer.ExcludedNotKnown is null ? string.Empty : "What #if and #switch exclude is not known for this target, so nothing is marked as excluded. DIAGNOSTICS says why.\n");
        if (answer.Changed is { } changed)
        {
            List(text, changed);
            text.Append(changed.Count == (changed.Items?.Length ?? 0) ? string.Empty : Invariant($"CHANGED: {changed.Count - (changed.Items?.Length ?? 0)} more, which the next answer on the files names.\n"));
        }

        if (answer.Diagnostics is { } found)
        {
            List(text, found, Invariant($"DIAGNOSTICS ({found.Count}), of a check that ended before it read a source:"), "DIAGNOSTICS: none.", Counted(found));
        }

        if (answer.Outline is { } outline)
        {
            // An entry names its source where the line above it is of another one, and everywhere where the entries are of any source.
            var (title, empty) = TitleOf(answer, outline.Count);
            var apart = answer.Name is not null || answer.Place?.Declaration is not null;
            List(text, outline, title, empty, (x, i) => Of(x, answer.Place is { Declaration: null } && answer.Name is null ? null : apart || i == (outline.First ?? 1)));
        }

        if (answer.Text is { } lines)
        {
            var width = Invariant($"{answer.Line + lines.Count - (lines.First ?? 1)}").Length;
            var what = $"{(answer.Place!.Quote is null ? string.Empty : "the lines of the quotation in ")}{(answer.Place.Part is { } of ? $"the {of} of " : string.Empty)}{(answer.Place.Declaration is { } name ? name + " in " : string.Empty)}{answer.Place.Document}{ForTests(answer.ForTests)}";
            List(
                text,
                lines,
                Invariant($"TEXT ({lines.Count}) of {what}, by lines.{(answer.Excluded is null ? string.Empty : $" EXCLUDED: {string.Join("; ", answer.Excluded.Select(static x => $"{Lines(x.Line, x.EndLine)} by {Of(x.By)}"))}.")}"),
                $"TEXT of {what}: it is empty.",
                (x, i) => $"{Invariant($"{answer.Line + i - (lines.First ?? 1)}").PadLeft(width)} |{(x.Length == 0 ? string.Empty : " " + x)}");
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
        }).Append("This compiler does not hold the other documents that they name: IMPL, which has chapters 20 and 21 and Appendix A, LIBRARY, STATUS and STYLE.\n");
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
        var missing = answer.SyntaxErrors is null ? string.Empty : $" {(place?.Declaration is null ? "It" : place.Document)} has syntax errors, so a declaration may be missing.";
        var told = missing + (answer.Detail == LookArguments.Minimal ? " Comments are not shown." : full && answer.Name is null ? " Every level is listed." : string.Empty);
        if (answer.Name is { } name)
        {
            var (found, searched) = (answer.Found == 0 ? "none" : Invariant($"{answer.Found}"), place is null ? $"the {Number(answer.Sources!.Value, "source")} of the project" : place.Declaration is null ? place.Document : $"{place.Declaration} in {place.Document}");
            var title = Invariant($"OUTLINE, Names that contain {DiagnosticText.Bound(name).Text} ({count}): {found} of the {Number(answer.Searched!.Value, "declaration")} that could be read in {searched}{tests}, excluded ones included.{told} Capital and small letters are different. Local variables and parameters have no entry; {(place is null ? "the library and the dependencies were not searched" : "nothing else was searched")}.");
            return (title, title);
        }

        return place switch
        {
            null => (Invariant($"OUTLINE ({count}) of the project: its sources, each with its {(full ? string.Empty : "outermost ")}declarations. What the library and the dependencies declare is not listed.{statements}{told}"), "OUTLINE of the project: it has no source."),
            { Declaration: null } => (Invariant($"OUTLINE ({count}) of {place.Document}{tests}.{statements}{told}"), $"OUTLINE of {place.Document}{tests}: no declaration {(missing.Length == 0 ? "stands there" : "could be read")}.{statements}{missing}"),
            _ => (Invariant($"OUTLINE ({count}) of {place.Declaration}{tests}: itself and what is declared in it. What a type has from its Contracts and its base is not listed.{told}"), string.Empty),
        };
    }

    private static string ForTests(bool? so) => so is null ? string.Empty : ", for tests alone";

    private static string Lines(int first, int last) => first == last ? Invariant($"{first}") : Invariant($"{first}-{last}");

    private static string Of(Exclusion x)
        => $"{x.Directive}, line {Invariant($"{x.Line}")}{(x.InError is null ? string.Empty : $", {(x.Directive.StartsWith("#case", StringComparison.Ordinal) ? "in a #switch with an error" : "whose condition has an error")}, which try shows")}";

    // An entry of an outline. Where it is a declaration's, its source is named, or only where the line above does not say it (false), or the title does (null).
    private static string Of(OutlineEntry x, bool? named)
    {
        if (x.Line is null)
        {
            var said = x switch
            {
                { Unread: UnreadReason.NotUtf8 } => "not read: it is no UTF-8 text",
                { Unread: not null } => "not read: it could not be read",
                { Declarations: null } => "it has syntax errors, so a declaration may be missing",
                _ => (x.Declarations == 0 ? "no declarations" : Number(x.Declarations.Value, "declaration")) + (x.SyntaxErrors is null ? string.Empty : ". It has syntax errors, so a declaration may be missing"),
            };
            return $"{x.File}{(x.Declarations is null ? string.Empty : ForTests(x.ForTests))}: {said}";
        }

        var text = new StringBuilder(named == true ? x.File + ":" : string.Empty).Append(Lines(x.Line.Value, x.EndLine!.Value)).Append(' ');
        text.Append(x.Declaration is null ? $"{x.Path}, no name means it alone: quote its text" : Name(x.Document, x.Declaration));
        text.Append(named == true ? ForTests(x.ForTests) : string.Empty).Append(x.Access is null ? string.Empty : ", " + x.Access);
        text.Append(x.Premise is null ? string.Empty : ", under " + x.Premise.Text.ReplaceLineEndings(" "));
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
