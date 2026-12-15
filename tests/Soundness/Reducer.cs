// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// Reduces leaks to the few rows that each family needs. A form is a partial combination: the rows that are not the simplest of their axis.
// A step takes an earlier row of one axis and is kept while the compiler accepts the use of the open twin. It never goes onto a combination that a
// known line or an already reported form covers: otherwise the leaks of a rare family slide into the most common one, and the report shows one
// family for ten.

/// <summary>The minimal forms of leaks.</summary>
/// <param name="areLeaks">Whether each given combination is a leak.</param>
/// <param name="isKnown">Whether a known line covers a combination.</param>
internal sealed class Reducer(Func<IReadOnlyList<Combination>, Task<bool[]>> areLeaks, Func<Combination, bool> isKnown)
{
    // So many leaks, those of the fewest rows, are reduced side by side for the next form; more would only cost checks.
    private const int Batch = 8;

    // The axes that say least about a family go first.
    private static readonly Axis[] Order = [Axis.Death, Axis.Caller, Axis.Layer, Axis.Parts, Axis.Evidence, Axis.Lent, Axis.Route, Axis.Source, Axis.Use, Axis.Position];

    private readonly Dictionary<Combination, bool> judged = [];
    private readonly List<Combination> forms = [];

    /// <summary>Gets how many rows of a combination or a form are not the simplest of their axis.</summary>
    /// <param name="c">The combination.</param>
    /// <returns>The number.</returns>
    internal static int Size(Combination c)
    {
        var form = FormOf(c);
        return Combination.Axes.Count(x => form[x] != 0);
    }

    /// <summary>Reduces leaks that no known line covers.</summary>
    /// <param name="leaks">The leaks.</param>
    /// <returns>Each form, the leak of the fewest rows that has it, and the given leaks that it covers.</returns>
    internal async Task<List<(Combination Form, Combination Example, Combination[] Leaks)>> Reduce(IEnumerable<Combination> leaks)
    {
        List<(Combination Form, Combination Example, Combination[] Leaks)> found = [];
        var left = leaks.OrderBy(Size).ToList();
        while (left.Count != 0)
        {
            // The form of the fewest rows, then of the most leaks. It covers the leaks that hold its rows; one that only came to it by other rows may
            // be of another family and goes on, now without this form, unless no leak holds them.
            var reduced = await this.Simplest(left.Take(Batch));
            var form = reduced.CountBy(FormOf).OrderBy(static x => Size(x.Key)).ThenByDescending(static x => x.Value).ThenBy(static x => x.Key.Bits).First().Key;
            this.forms.Add(form);
            Combination[] covered = [.. left.Where(x => Covers(form, x))];
            if (covered.Length == 0)
            {
                covered = [.. left.Take(Batch).Where((_, i) => FormOf(reduced[i]) == form)];
            }

            found.Add((form, reduced.First(x => FormOf(x) == form), covered));
            left.RemoveAll(covered.Contains);
        }

        return found;
    }

    private static bool Covers(Combination form, Combination c) => Array.TrueForAll(Combination.Axes, x => form[x] == 0 || form[x] == c[x]);

    private static Combination FormOf(Combination c) => c.Only([.. Combination.Axes.Where(x => c[x] > 1 && c.Row(x).Name != "-")]);

    // Another row of one axis; the row "-" comes and goes with the rows that it depends on.
    private static Combination? Step(Combination c, Axis axis, int row)
    {
        c = c.With(axis, row);
        foreach (var other in Combination.Axes.Where(x => x != axis && FrameP.Rows[(int)x][^1].Name == "-"))
        {
            var absent = 1ul << FrameP.Rows[(int)other].Length;
            c = (c.Row(other).Name == "-") == (Validity.Tables.Candidates(c, other) == absent) ? c : c.With(other, 0);
        }

        return Validity.Tables.IsValid(c) ? Validity.Tables.Completion(c) : null;
    }

    // Each leak's simplest combination by single steps, side by side so that their checks run together.
    private async Task<Combination[]> Simplest(IEnumerable<Combination> leaks)
    {
        var current = leaks.ToArray();
        for (var moved = true; moved;)
        {
            moved = false;
            var steps = Array.ConvertAll(current, x => this.Simpler(x).ToArray());
            var open = steps.SelectMany(static x => x).Distinct().Where(x => !this.judged.ContainsKey(x)).ToArray();
            foreach (var (c, isLeak) in open.Zip(await areLeaks(open)))
            {
                this.judged.Add(c, isLeak);
            }

            for (var i = 0; i < current.Length; i++)
            {
                if (Array.FindIndex(steps[i], x => this.judged[x]) is >= 0 and var step)
                {
                    current[i] = steps[i][step];
                    moved = true;
                }
            }
        }

        return current;
    }

    private IEnumerable<Combination> Simpler(Combination c)
        => from axis in Order
           where c.Row(axis).Name != "-"
           from row in Enumerable.Range(1, c[axis] - 1)
           let next = Step(c, axis, row)
           where next is { } x && !isKnown(x) && !this.forms.Exists(y => Covers(y, x))
           select next.Value;
}
