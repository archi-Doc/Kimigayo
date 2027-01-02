// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using static System.FormattableString;

#pragma warning disable SA1402 // The cut and its places are one rule.

namespace Kimi.Mcp;

/// <summary>A place of an answer: a list and the number of an entry in it, counted from 1. A client reads it as <c>diagnostics:41</c>.</summary>
/// <param name="List">The list, by its position in an answer.</param>
/// <param name="Item">The entry.</param>
internal readonly record struct AnswerPlace(int List, int Item)
{
    public const int Changed = 2;

    public const int Diagnostics = 3;

    /// <summary>The position of the files read, which an answer shows only where it begins at them.</summary>
    public const int Files = 6;

    public const int Outline = 7;

    public const int Text = 8;

    public const int Sections = 9;

    public const int Tests = 10;

    public const int Cases = 11;

    public const int Stdout = 12;

    public const int Stderr = 13;

    /// <summary>The lists in an answer's order, named as in its JSON. No answer has all of them: those behind the files are of <c>look</c>, and the last three of <c>run</c>. The entries of a
    /// stream are its bytes.</summary>
    private static readonly string[] Lists = ["notChecked", "edited", "changed", "diagnostics", "gone", "repaired", "files", "outline", "text", "sections", "tests", "cases", "stdout", "stderr"];

    /// <summary>Gets the name of the list.</summary>
    public string Name => Lists[this.List];

    /// <summary>Reads a place.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The place, or null where the text is none.</returns>
    public static AnswerPlace? Read(string text)
        => text.Split(':') is [var list, var item] && Array.IndexOf(Lists, list) is >= 0 and var index && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? new(index, number) : null;

    /// <inheritdoc/>
    public override string ToString() => Invariant($"{this.Name}:{this.Item}");
}

/// <summary>The one size of an answer: both forms of it, each whole, have at most <see cref="Maximum"/> UTF-16 units, and are cut at the same entry.</summary>
internal static class AnswerPage
{
    /// <summary>The most UTF-16 units of each form.</summary>
    public const int Maximum = 20_000;

    /// <summary>Forms the part of an answer that begins at a place, with as many entries as fit.</summary>
    /// <param name="whole">The whole answer.</param>
    /// <param name="asked">The request, naming the project and the state, from which those that go on are made.</param>
    /// <param name="named">The changed files that the part names.</param>
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">The place is not in the answer, or its entry does not fit alone.</exception>
    public static (string Text, string Json) Cut(TryAnswer whole, TryArguments asked, out ChangedItem[] named, int maximum = Maximum)
    {
        int[] counts = [whole.NotChecked!.Count, whole.Edited?.Count ?? 0, whole.Changed?.Count ?? 0, whole.Diagnostics.Count, whole.Gone?.Count ?? 0, whole.Repaired?.Count ?? 0, whole.Files!.Count];
        var start = StartOf(asked.Start, x => x < counts.Length ? counts[x] : 0);
        var (shown, best) = PartFrom(start, counts[start.List..].Sum() - start.Item + 1, maximum, Form, static x => x.Next, At);
        named = shown.Page.Changed?.Items ?? [];
        return best;

        (string Text, string Json) Form((TryAnswer Page, TryArguments? Next) part) => (AnswerText.Of(part.Page, maximum), JsonSerializer.Serialize(part.Page, McpJsonContext.Plain.TryAnswer));

        (TryAnswer Page, TryArguments? Next) At(int taken)
        {
            var lists = new Taking(start, taken);
            var page = whole with
            {
                NotChecked = lists.From(0, whole.NotChecked),
                LookedBelow = start.List == 0 ? whole.LookedBelow : null,
                Edited = lists.From(1, whole.Edited),
                Changed = lists.From(AnswerPlace.Changed, whole.Changed),
                Diagnostics = lists.From(AnswerPlace.Diagnostics, whole.Diagnostics),
                Gone = lists.From(4, whole.Gone),
                Repaired = lists.From(5, whole.Repaired),
                Files = start.List == AnswerPlace.Files ? lists.From(AnswerPlace.Files, whole.Files) : whole.Files with { Items = null, Next = asked with { Start = new AnswerPlace(AnswerPlace.Files, 1).ToString() } },
            };
            var next = lists.Next is { } place ? asked with { Start = place.ToString() } : null;
            return (next is null && asked.Start is null ? page : page with { Part = new(start.ToString(), next) }, next);
        }
    }

    /// <summary>Forms the part of an answer on the guide that begins at a place, with as many lines and sections as fit.</summary>
    /// <param name="whole">The answer.</param>
    /// <param name="asked">The request, from which the one that goes on is made.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">The place is not in the answer, or its entry does not fit alone.</exception>
    public static (string Text, string Json) Cut(GuideAnswer whole, LookArguments asked)
    {
        var (lines, sections) = (whole.Text?.Count ?? 0, whole.Sections?.Count ?? 0);
        var start = StartOf(asked.Start, x => x switch { AnswerPlace.Text => lines, AnswerPlace.Sections => sections, _ => 0 });
        return PartFrom(start, lines + sections, Maximum, static x => (AnswerText.Of(x, Maximum), JsonSerializer.Serialize(x, McpJsonContext.Plain.GuideAnswer)), static x => x.Part?.Next, At).Best;

        GuideAnswer At(int most)
        {
            var lists = new Taking(start, most);
            var page = whole with { Text = lists.From(AnswerPlace.Text, whole.Text), Sections = lists.From(AnswerPlace.Sections, whole.Sections) };
            return lists.Next is null && asked.Start is null ? page : page with { Part = new(start.ToString(), lists.Next is { } next ? asked with { Start = next.ToString() } : null) };
        }
    }

    /// <summary>Forms the part of an answer of <c>look</c> that begins at a place, with as many entries as fit. Of what changed a part shows what fits, and no part goes on in
    /// it: what it does not name stays to be told by the next answer on the files.</summary>
    /// <param name="whole">The answer, with its entries from that place on, as many as an answer can hold.</param>
    /// <param name="asked">The request, naming the project and the state, from which the one that goes on is made.</param>
    /// <param name="named">The changed files that the part names.</param>
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">The place is not in the answer, or its entry does not fit alone.</exception>
    public static (string Text, string Json) Cut(LookAnswer whole, LookArguments asked, out ChangedItem[] named, int maximum = Maximum)
    {
        var start = StartOf(asked.Start, x => x switch { AnswerPlace.Diagnostics => whole.Diagnostics?.Count, AnswerPlace.Outline => whole.Outline?.Count, AnswerPlace.Text => whole.Text?.Count, AnswerPlace.Tests => whole.Tests?.Count, _ => null } ?? 0);
        var (shown, best) = PartFrom(start, At(int.MaxValue).Taken, maximum, Form, static x => x.Next, At);
        named = shown.Page.Changed?.Items ?? [];
        return best;

        (string Text, string Json) Form((LookAnswer Page, LookArguments? Next, int Taken) part) => (AnswerText.Of(part.Page, maximum), JsonSerializer.Serialize(part.Page, McpJsonContext.Plain.LookAnswer));

        (LookAnswer Page, LookArguments? Next, int Taken) At(int most)
        {
            var lists = new Taking(start, most);
            var notChecked = lists.From(0, whole.NotChecked);
            var changed = lists.From(AnswerPlace.Changed, whole.Changed);
            lists.Next = null;
            var text = lists.From(AnswerPlace.Text, whole.Text);
            var first = (whole.Line + (text?.First ?? 1)) - 1;
            var page = whole with
            {
                NotChecked = notChecked,
                Changed = changed,
                Diagnostics = lists.From(AnswerPlace.Diagnostics, whole.Diagnostics),
                Outline = lists.From(AnswerPlace.Outline, whole.Outline),
                Text = text,
                Line = text?.Items is { Length: > 0 } ? first : null,
                Excluded = whole.Excluded?.Where(x => text?.Items is { } lines && x.Line < first + lines.Length && x.EndLine >= first).ToArray() is { Length: > 0 } excluded ? excluded : null,
                Tests = lists.From(AnswerPlace.Tests, whole.Tests),
            };
            var next = lists.Next is { } place ? asked with { Start = place.ToString() } : null;
            return (next is null && asked.Start is null ? page : page with { Part = new(start.ToString(), next) }, next, lists.Taken);
        }
    }

    /// <summary>Forms the part of an answer of <c>run</c> that begins at a place, with as many entries as fit. Of what changed a part shows what fits, as an answer of <c>look</c> does.</summary>
    /// <param name="whole">The answer, with its entries from that place on, as many as an answer can hold; a part of a stream is whole.</param>
    /// <param name="asked">The request.</param>
    /// <param name="named">The changed files that the part names.</param>
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">The place is not in the answer, or its entry does not fit alone.</exception>
    public static (string Text, string Json) Cut(RunAnswer whole, RunArguments asked, out ChangedItem[] named, int maximum = Maximum)
    {
        var start = StartOf(asked.Start, x => x switch { AnswerPlace.Diagnostics => whole.Diagnostics?.Count, AnswerPlace.Cases => whole.Cases?.Count, AnswerPlace.Stdout or AnswerPlace.Stderr => int.MaxValue, _ => null } ?? 0);
        var (shown, best) = PartFrom(start, At(int.MaxValue).Taken, maximum, static x => (AnswerText.Of(x.Page, Maximum), JsonSerializer.Serialize(x.Page, McpJsonContext.Plain.RunAnswer)), static x => x.Next, At);
        named = shown.Page.Changed?.Items ?? [];
        return best;

        (RunAnswer Page, RunArguments? Next, int Taken) At(int most)
        {
            var lists = new Taking(start, most);
            var changed = lists.From(AnswerPlace.Changed, whole.Changed);
            lists.Next = null;
            var page = whole with { Changed = changed, Diagnostics = lists.From(AnswerPlace.Diagnostics, whole.Diagnostics), Cases = lists.From(AnswerPlace.Cases, whole.Cases) };
            var next = lists.Next is { } place ? new RunArguments(Execution: whole.Execution, Detail: asked.Detail, Start: place.ToString()) : null;
            return (whole.Part is not null || (next is null && asked.Start is null) ? page : page with { Part = new(start.ToString(), next) }, next, lists.Taken);
        }
    }

    /// <summary>Forms the answer to several proposals. What they have in common takes at most one of equal shares, and the rest is divided among them: so the verdict and
    /// the counts of each always stand, with as many of its diagnostics as its share holds, which may be none.</summary>
    /// <param name="whole">The answer with every diagnostic.</param>
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">What always stands does not fit.</exception>
    public static (string Text, string Json) Cut(ProposalsAnswer whole, int maximum = Maximum)
    {
        var (all, count) = (whole.Proposals, whole.Proposals.Length);
        var (used, common) = Filled(whole.NotChecked.Count, (maximum / (count + 1), maximum / (count + 1)), x => whole with { NotChecked = First(whole.NotChecked, x), Proposals = [] });
        var bounds = (WithShare(used.Text), WithShare(used.Json)); // Each form by itself: what they have in common is not of one length in both.
        return Form(common with { Proposals = Array.ConvertAll(all, x => Filled(x.Diagnostics.Count, bounds, y => common with { Proposals = [x with { Diagnostics = First(x.Diagnostics, y) }] }).Part.Proposals[0]) });

        int WithShare(int length) => length + ((maximum - length) / count) - 1;

        ((int Text, int Json) Lengths, ProposalsAnswer Part) Filled(int most, (int Text, int Json) bounds, Func<int, ProposalsAnswer> part)
            => Fill(0, most, bounds, x => Form(part(x))) is var (taken, (text, json)) ? ((text.Length, json.Length), part(taken)) :
                throw new TryException(new(TryFailureKind.TooLarge, Invariant($"What an answer says of {count} proposals in any case is longer than {maximum} characters: send fewer in one call.")));

        static (string Text, string Json) Form(ProposalsAnswer part) => (AnswerText.Of(part), JsonSerializer.Serialize(part, McpJsonContext.Plain.ProposalsAnswer));
    }

    /// <summary>Forms the answer of an apply. Nothing continues it, so each list that does not fit says how many it has, and shows its first entries.</summary>
    /// <param name="whole">The whole answer.</param>
    /// <param name="named">The files of which it tells that they stand otherwise than the client knew them.</param>
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">What always stands does not fit.</exception>
    public static (string Text, string Json) Cut(ApplyAnswer whole, out string[] named, int maximum = Maximum)
    {
        int[] counts = [whole.Checked?.Count ?? 0, whole.Candidates?.Count ?? 0, whole.Documents.Count, whole.Changed?.Count ?? 0, whole.Standing?.Count ?? 0, whole.NotChecked?.Count ?? 0];
        var (shown, best) = Fill(0, counts.Sum(), (maximum, maximum), x => Form(Page(x))) ?? throw new TryException(new(TryFailureKind.TooLarge, Invariant($"What an answer says of an apply in any case is longer than {maximum} characters.")));
        var page = Page(shown);
        named = [.. (page.Changed?.Items ?? []).Select(static x => x.File), .. (page.Documents.Items ?? []).Where(static x => x.Outcome == DocumentOutcome.Conflict).Select(static x => x.File)];
        return best;

        static (string Text, string Json) Form(ApplyAnswer part) => (AnswerText.Of(part), JsonSerializer.Serialize(part, McpJsonContext.Plain.ApplyAnswer));

        // What is needed most gets its room first.
        ApplyAnswer Page(int taken)
        {
            return whole with { Checked = Next(whole.Checked), Candidates = Next(whole.Candidates), Documents = Next(whole.Documents), Changed = Next(whole.Changed), Standing = Next(whole.Standing), NotChecked = Next(whole.NotChecked) };

            [return: NotNullIfNotNull(nameof(list))]
            AnswerList<T>? Next<T>(AnswerList<T>? list)
            {
                var own = Math.Min(taken, list?.Count ?? 0);
                taken -= own;
                return First(list, own);
            }
        }
    }

    /// <summary>Forms a failure, with as many of the projects that it lists as fit, or of the places or documents that it lists for each edit; where the edits do not fit with
    /// one place each, with as many edits as do.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="words">What its text says for its tool.</param>
    /// <returns>Both forms.</returns>
    public static (string Text, string Json) Cut(TryFailure failure, FailureWords words)
    {
        var edits = failure.Place is { } none ? [none] : failure.Edits?.Items ?? [];
        var most = Math.Max(failure.Projects?.Items!.Length ?? 0, edits.Max(static x => x.Places?.Items!.Length ?? x.Gaps?.Items!.Length) ?? 0);
        return Fill(1, most, (Maximum, Maximum), taken => Form(Shown(edits.Length, taken) with { Projects = First(failure.Projects, taken) }))?.Best ??
            Fill(1, edits.Length, (Maximum, Maximum), taken => Form(Shown(taken, 1) with { Projects = null }))?.Best ??
            Form(new(failure.Failure, failure.Message, failure.Reason, failure.Argument) { Answer = failure.Answer, Editor = failure.Editor });

        TryFailure Shown(int count, int places)
        {
            var shown = Array.ConvertAll(edits[..count], x => x with { Places = First(x.Places, places), Gaps = First(x.Gaps, places) });
            return failure with { Edits = failure.Edits is null ? null : failure.Edits with { Items = shown }, Place = failure.Place is null ? null : shown[0] };
        }

        (string Text, string Json) Form(TryFailure part) => (AnswerText.Of(part, words), JsonSerializer.Serialize(part, McpJsonContext.Plain.TryFailure));
    }

    // A list with its first entries alone; of which none is shown, its number.
    [return: NotNullIfNotNull(nameof(list))]
    private static AnswerList<T>? First<T>(AnswerList<T>? list, int taken) => list is null ? null : list with { Items = taken == 0 && list.Count != 0 ? null : list.Items![..Math.Min(taken, list.Items!.Length)] };

    // Where a part begins: at the beginning, or at a place that the answer has.
    private static AnswerPlace StartOf(string? asked, Func<int, int> count)
    {
        var start = asked is null ? new(0, 1) : AnswerPlace.Read(asked)!.Value;
        return asked is null || start.Item <= count(start.List) ? start :
            throw TryException.Refuse(RefusalReason.StartPastTheEnd, "start", Invariant($"The answer has no place {start}: that list has {count(start.List)} entries."));
    }

    // The part from a place on with the most entries that fits; or the failure that names what stands behind the first entry, which no answer can hold.
    private static (T Shown, (string Text, string Json) Best) PartFrom<T>(AnswerPlace start, int most, int maximum, Func<T, (string Text, string Json)> form, Func<T, ToolRequest?> next, Func<int, T> part)
        => Fill(1, most, (maximum, maximum), x => form(part(x))) is var (taken, best) ? (part(taken), best) :
            throw new TryException(new(TryFailureKind.TooLarge, Invariant($"The entry {start} alone makes an answer longer than {maximum} characters.")) { Next = next(part(1)) });

    // The form with the most entries that fits, and their number, or null where not even the least does. Whole forms are measured: what is behind a cut decides how
    // the cut is told, so no sum of the entries' sizes is the size of the answer.
    private static (int Taken, (string Text, string Json) Best)? Fill(int least, int most, (int Text, int Json) maximum, Func<int, (string Text, string Json)> form)
    {
        var best = form(most);
        if (Fits(best))
        {
            return (most, best);
        }

        var (fitting, exceeding) = (least - 1, most);
        while (exceeding - fitting > 1)
        {
            var middle = (fitting + exceeding) / 2;
            var tried = form(middle);
            if (Fits(tried))
            {
                (fitting, best) = (middle, tried);
            }
            else
            {
                exceeding = middle;
            }
        }

        return fitting < least ? null : (fitting, best);

        bool Fits((string Text, string Json) x) => x.Text.Length <= maximum.Text && x.Json.Length <= maximum.Json;
    }

    // Gives of the lists of an answer, asked in their order, the entries that a part shows: those from a place on, as many as it is to hold. A list may have been formed from
    // some entry on alone.
    private sealed class Taking(AnswerPlace start, int most)
    {
        public int Taken { get; private set; }

        public AnswerPlace? Next { get; set; } // The first entry behind them.

        // A list of which none is shown has its number alone.
        [return: NotNullIfNotNull(nameof(list))]
        public AnswerList<T>? From<T>(int index, AnswerList<T>? list)
        {
            if (list is null || index < start.List)
            {
                return list is null ? null : new(list.Count, null);
            }

            var (first, formed) = (index == start.List ? start.Item : 1, list.First ?? 1);
            var count = Math.Min(most - this.Taken, list.Items!.Length + formed - first);
            this.Taken += count;
            if (first + count <= list.Count)
            {
                this.Next ??= new(index, first + count);
            }

            return count == 0 && list.Count != 0 ? new(list.Count, null) : list with { First = first == 1 ? null : first, Items = list.Items[(first - formed)..(first - formed + count)] };
        }
    }
}
