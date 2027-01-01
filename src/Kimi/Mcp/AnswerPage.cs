// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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
    public const int Files = 5;

    /// <summary>The lists in an answer's order, named as in its JSON.</summary>
    private static readonly string[] Lists = ["notChecked", "edited", "repaired", "diagnostics", "changed", "files"];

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
    /// <param name="maximum">The most UTF-16 units of each form.</param>
    /// <returns>Both forms.</returns>
    /// <exception cref="TryException">The place is not in the answer, or its entry does not fit alone.</exception>
    public static (string Text, string Json) Cut(TryAnswer whole, TryArguments asked, int maximum = Maximum)
    {
        var start = asked.Start is { } text ? AnswerPlace.Read(text)!.Value : new(0, 1);
        int[] counts = [whole.NotChecked.Count, whole.Edited?.Count ?? 0, whole.Repaired?.Count ?? 0, whole.Diagnostics.Count, whole.Changed?.Count ?? 0, whole.Files.Count];
        if (start.Item > counts[start.List])
        {
            throw TryException.Refuse(RefusalReason.StartPastTheEnd, "start", Invariant($"The answer has no place {start}: that list has {counts[start.List]} entries."));
        }

        return Fill(counts[start.List..].Sum() - start.Item + 1, maximum, Form) ?? throw new TryException(new(TryFailureKind.TooLarge, Invariant($"The entry {start} alone makes an answer longer than {maximum} characters.")) { Next = At(1).Next });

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
                Repaired = Slice(2, whole.Repaired),
                Diagnostics = Slice(3, whole.Diagnostics)!,
                Changed = Slice(4, whole.Changed),
                Files = start.List == AnswerPlace.Files ? Slice(AnswerPlace.Files, whole.Files)! : whole.Files with { Items = null, Next = asked with { Start = new AnswerPlace(AnswerPlace.Files, 1).ToString() } },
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

    /// <summary>Forms a failure, with as many of the projects that it lists as fit, or of the places that it lists for each edit; where the edits do not fit with
    /// one place each, with as many edits as do.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>Both forms.</returns>
    public static (string Text, string Json) Cut(TryFailure failure)
    {
        var edits = failure.Edits?.Items ?? [];
        var most = Math.Max(failure.Projects?.Items!.Length ?? 0, edits.Max(static x => x.Places?.Items!.Length) ?? 0);
        return Fill(most, Maximum, taken => Form(failure with { Projects = First(failure.Projects, taken), Edits = Shown(edits.Length, taken) })) ??
            Fill(edits.Length, Maximum, taken => Form(failure with { Projects = null, Edits = Shown(taken, 1) })) ??
            Form(new(failure.Failure, failure.Message, failure.Reason, failure.Argument));

        AnswerList<FailedEdit>? Shown(int count, int places) => failure.Edits is null ? null : failure.Edits with { Items = Array.ConvertAll(edits[..count], x => x with { Places = First(x.Places, places) }) };

        static AnswerList<T>? First<T>(AnswerList<T>? list, int taken) => list is null ? null : list with { Items = list.Items![..Math.Min(taken, list.Items!.Length)] };

        static (string Text, string Json) Form(TryFailure part) => (AnswerText.Of(part), JsonSerializer.Serialize(part, McpJsonContext.Plain.TryFailure));
    }

    // The form with the most entries that fits, or null where not even one does. Whole forms are measured: what is behind a cut decides how the
    // cut is told, so no sum of the entries' sizes is the size of the answer.
    private static (string Text, string Json)? Fill(int most, int maximum, Func<int, (string Text, string Json)> form)
    {
        var best = form(most);
        if (Fits(best))
        {
            return best;
        }

        var (fitting, exceeding, found) = (0, most, false);
        while (exceeding - fitting > 1)
        {
            var middle = (fitting + exceeding) / 2;
            var tried = form(middle);
            if (Fits(tried))
            {
                (fitting, best, found) = (middle, tried, true);
            }
            else
            {
                exceeding = middle;
            }
        }

        return found ? best : null;

        bool Fits((string Text, string Json) x) => x.Text.Length <= maximum && x.Json.Length <= maximum;
    }
}
