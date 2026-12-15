// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The combinations that a run checks: few enough to run, and every tuple of rows that the strength names stands in one of them.
// Input: the tables and the seed, never the compiler, so head and base run the same programs and compare line by line.
// Only the redraw of masked tuples, which a run asks for, depends on what the compiler answers.

/// <summary>The covering set of frame P.</summary>
internal sealed class CoveringSet
{
    private const int Seed = 1;

    // Each combination is the best of so many draws.
    private const int Draws = 8;

    // The strength: every three axes, and the four that G2223 and G2226 need together. To cut the run, change one entry of this list.
    private static readonly AxisSet[] Strength = [.. Threes(), new([Axis.Source, Axis.Position, Axis.Use, Axis.Route], ByGroup: true)];

    private readonly Random random = new(Seed);

    // Each reachable tuple, in table order, with the rows from which a combination that holds it can be completed.
    private readonly OrderedDictionary<Combination, Combination> tuples = [];

    internal CoveringSet()
    {
        foreach (var set in Strength)
        {
            this.AddTuples(set, default, 0);
        }
    }

    /// <summary>Gets the tuples to cover: those that some valid combination holds.</summary>
    internal IReadOnlyCollection<Combination> Tuples => this.tuples.Keys;

    /// <summary>Gets the tuples that a combination holds.</summary>
    /// <param name="c">The combination.</param>
    /// <returns>The tuples, one for each entry of the strength.</returns>
    internal static IEnumerable<Combination> TuplesOf(Combination c) => Strength.Select(x => x.Project(c));

    /// <summary>Draws combinations until each given tuple stands in one.</summary>
    /// <param name="wanted">Some of <see cref="Tuples"/>.</param>
    /// <returns>The combinations.</returns>
    internal List<Combination> Cover(IEnumerable<Combination> wanted)
    {
        var order = wanted.ToArray();
        var open = order.ToHashSet();
        List<Combination> drawn = [];
        foreach (var tuple in order)
        {
            if (!open.Contains(tuple))
            {
                continue;
            }

            var (best, gain) = (default(Combination), 0);
            for (var i = 0; i < Draws; i++)
            {
                var c = this.tuples[tuple];
                Validity.TryComplete(ref c, this.random);
                var covered = TuplesOf(c).Count(open.Contains);
                (best, gain) = covered > gain ? (c, covered) : (best, gain);
            }

            drawn.Add(best);
            open.ExceptWith(TuplesOf(best));
        }

        return drawn;
    }

    private static IEnumerable<AxisSet> Threes()
        => from a in Combination.Axes from b in Combination.Axes where b > a from c in Combination.Axes where c > b select new AxisSet([a, b, c]);

    private void AddTuples(AxisSet set, Combination chosen, int depth)
    {
        if (depth < set.Axes.Length)
        {
            var axis = set.Axes[depth];
            for (var row = 1; row <= FrameP.Rows[(int)axis].Length; row++)
            {
                if ((Validity.Candidates(chosen, axis) >> row & 1) != 0)
                {
                    this.AddTuples(set, chosen.With(axis, row), depth + 1);
                }
            }
        }
        else if (!this.tuples.ContainsKey(set.Project(chosen)))
        {
            var c = chosen;
            if (Validity.TryComplete(ref c))
            {
                this.tuples.Add(set.Project(chosen), chosen);
            }
        }
    }

    // Axes whose rows are covered together. With ByGroup a Source stands for its group: the tuple holds the group's first Source.
    private sealed record AxisSet(Axis[] Axes, bool ByGroup = false)
    {
        private static readonly int[] FirstOfGroup = [0, .. FrameP.Sources.Select(static x => Array.FindIndex(FrameP.Sources, y => y.Group == x.Group) + 1)];

        internal Combination Project(Combination c)
        {
            var tuple = c.Only(this.Axes);
            return this.ByGroup ? tuple.With(Axis.Source, FirstOfGroup[c[Axis.Source]]) : tuple;
        }
    }
}
