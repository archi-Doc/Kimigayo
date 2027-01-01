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
    /// <summary>The position of the files read, which an answer shows only where it begins at them.</summary>
    public const int Files = 6;

    /// <summary>The lists in an answer's order, named as in its JSON.</summary>
    private static readonly string[] Lists = ["notChecked", "edited", "changed", "diagnostics", "gone", "repaired", "files"];

    /// <summary>Reads a place.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The place, or null where the text is none.</returns>
    public static AnswerPlace? Read(string text)
        => text.Split(':') is [var list, var item] && Array.IndexOf(Lists, list) is >= 0 and var index && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? new(index, number) : null;

    /// <inheritdoc/>
    public override string ToString() => Invariant($"{Lists[this.List]}:{this.Item}");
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
        var start = asked.Start is { } text ? AnswerPlace.Read(text)!.Value : new(0, 1);
        int[] counts = [whole.NotChecked!.Count, whole.Edited?.Count ?? 0, whole.Changed?.Count ?? 0, whole.Diagnostics.Count, whole.Gone?.Count ?? 0, whole.Repaired?.Count ?? 0, whole.Files!.Count];
        if (start.Item > counts[start.List])
        {
            throw TryException.Refuse(RefusalReason.StartPastTheEnd, "start", Invariant($"The answer has no place {start}: that list has {counts[start.List]} entries."));
        }

        var (shown, best) = Fill(1, counts[start.List..].Sum() - start.Item + 1, (maximum, maximum), Form) ?? throw new TryException(new(TryFailureKind.TooLarge, Invariant($"The entry {start} alone makes an answer longer than {maximum} characters.")) { Next = At(1).Next });
        named = At(shown).Page.Changed?.Items ?? [];
        return best;

        (string Text, string Json) Form(int taken)
        {
            var part = At(taken).Page;
            return (AnswerText.Of(part, maximum), JsonSerializer.Serialize(part, McpJsonContext.Plain.TryAnswer));
        }

        (TryAnswer Page, TryArguments? Next) At(int taken)
        {
            TryArguments? next = null;
            var page = whole with
            {
                NotChecked = Slice(0, whole.NotChecked)!,
                LookedBelow = start.List == 0 ? whole.LookedBelow : null,
                Edited = Slice(1, whole.Edited),
                Changed = Slice(2, whole.Changed),
                Diagnostics = Slice(3, whole.Diagnostics)!,
                Gone = Slice(4, whole.Gone),
                Repaired = Slice(5, whole.Repaired),
                Files = start.List == AnswerPlace.Files ? Slice(AnswerPlace.Files, whole.Files) : whole.Files with { Items = null, Next = asked with { Start = new AnswerPlace(AnswerPlace.Files, 1).ToString() } },
            };
            return (next is null && asked.Start is null ? page : page with { Part = new(start.ToString(), next) }, next);

            // The entries of a list from the place on, as long as any may be taken; a list of which none is shown has its number alone.
            AnswerList<T>? Slice<T>(int index, AnswerList<T>? list)
            {
                if (list is null)
                {
                    return null;
                }

                var first = index == start.List ? start.Item : 1;
                var count = index < start.List ? 0 : Math.Min(taken, list.Count - first + 1);
                taken -= count;
                if (index >= start.List && first + count <= list.Count)
                {
                    next ??= asked with { Start = new AnswerPlace(index, first + count).ToString() };
                }

                return index < start.List || (count == 0 && list.Count != 0) ? new(list.Count, null) : list with { First = first == 1 ? null : first, Items = list.Items![(first - 1)..(first - 1 + count)] };
            }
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
        var edits = failure.Edits?.Items ?? [];
        var most = Math.Max(failure.Projects?.Items!.Length ?? 0, edits.Max(static x => x.Places?.Items!.Length ?? x.Gaps?.Items!.Length) ?? 0);
        return Fill(1, most, (Maximum, Maximum), taken => Form(failure with { Projects = First(failure.Projects, taken), Edits = Shown(edits.Length, taken) }))?.Best ??
            Fill(1, edits.Length, (Maximum, Maximum), taken => Form(failure with { Projects = null, Edits = Shown(taken, 1) }))?.Best ??
            Form(new(failure.Failure, failure.Message, failure.Reason, failure.Argument));

        AnswerList<FailedEdit>? Shown(int count, int places) => failure.Edits is null ? null : failure.Edits with { Items = Array.ConvertAll(edits[..count], x => x with { Places = First(x.Places, places), Gaps = First(x.Gaps, places) }) };

        (string Text, string Json) Form(TryFailure part) => (AnswerText.Of(part, words), JsonSerializer.Serialize(part, McpJsonContext.Plain.TryFailure));
    }

    // A list with its first entries alone; of which none is shown, its number.
    [return: NotNullIfNotNull(nameof(list))]
    private static AnswerList<T>? First<T>(AnswerList<T>? list, int taken) => list is null ? null : list with { Items = taken == 0 && list.Count != 0 ? null : list.Items![..Math.Min(taken, list.Items!.Length)] };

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
}
