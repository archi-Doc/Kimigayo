// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;

namespace Soundness;

// Which combinations exist: those that neither SPEC (FrameP.Invalid) nor the writer (TwinWriter.Refused) excludes, and the one rule computed from the
// rows' variances. Input: the tables. Output: the valid completions of a partial combination. It never asks the compiler, so every revision has the
// same ones.

/// <summary>Rows that no combination holds together.</summary>
/// <param name="Pattern">Their conditions, as <see cref="Condition.ParseAll"/> reads them.</param>
/// <param name="Reason">Why.</param>
internal sealed record Exclusion(string Pattern, string Reason);

/// <summary>The valid combinations.</summary>
internal sealed class Validity
{
    /// <summary>Those of the tables: what neither SPEC nor the writer excludes.</summary>
    internal static readonly Validity Tables = new([.. FrameP.Invalid, .. TwinWriter.Refused]);

    private static readonly Condition Comparison = Condition.Parse("use:#compare");
    private static readonly Condition PerCall = Condition.Parse("lent:perCall");
    private static readonly Condition Place = Condition.Parse("evidence:place");

    private readonly (Exclusion Rule, Condition[] Conditions)[] exclusions;
    private readonly Condition[][] wider;

    // [a, i, b]: the rows of axis b that the exclusions of two axes admit beside row i of axis a; an open axis (i = 0) admits each row.
    private readonly ulong[,,] admitted;

    private Validity(IEnumerable<Exclusion> rules)
    {
        this.exclusions = [.. rules.Select(static x => (x, Condition.ParseAll(x.Pattern)))];
        this.wider = [.. this.exclusions.Select(static x => x.Conditions).Where(static x => x.Length != 2)];
        this.admitted = Compile(this.exclusions.Select(static x => x.Conditions).Where(static x => x.Length == 2));
    }

    /// <summary>Draws combinations that one exclusion alone keeps out, the same ones for the same tables.</summary>
    /// <param name="rule">The exclusion.</param>
    /// <param name="count">How many to draw.</param>
    /// <returns>The distinct ones drawn: none where the other exclusions leave the rule nothing.</returns>
    internal static Combination[] ExcludedBy(Exclusion rule, int count)
    {
        var others = new Validity(Tables.exclusions.Select(static x => x.Rule).Where(x => x != rule));
        IEnumerable<Combination> choices = [default];
        foreach (var condition in Condition.ParseAll(rule.Pattern))
        {
            choices = from c in choices from row in Enumerable.Range(1, FrameP.Rows[(int)condition.Axis].Length) let next = c.With(condition.Axis, row) where condition.Holds(next) select next;
        }

        Combination[] alone = [.. choices.Where(x => others.IsValid(x) && others.Completion(x) is not null)];
        var random = new Random(1);
        return alone.Length == 0 ? [] : [.. Enumerable.Range(0, count).Select(i => others.Completion(alone[i * alone.Length / count], random)!.Value).Distinct()];
    }

    /// <summary>Gets the rows of an open axis that every chosen row admits, one bit at each row's number.</summary>
    /// <param name="c">The combination.</param>
    /// <param name="axis">The axis.</param>
    /// <returns>The rows.</returns>
    internal ulong Candidates(Combination c, Axis axis)
    {
        var rows = ulong.MaxValue;
        foreach (var other in Combination.Axes)
        {
            rows &= this.admitted[(int)other, c[other], (int)axis];
        }

        return rows;
    }

    /// <summary>Chooses a row for each open axis: the simplest that fits or, with a generator, any.</summary>
    /// <param name="c">A combination whose rows admit each other.</param>
    /// <param name="random">The generator.</param>
    /// <returns>The completed combination, or null where no valid one holds the given rows.</returns>
    internal Combination? Completion(Combination c, Random? random = null)
    {
        if (!this.HoldsTogether(c))
        {
            return null;
        }

        var open = Array.FindIndex(Combination.Axes, x => c[x] == 0);
        if (open < 0)
        {
            return c;
        }

        for (var rows = this.Candidates(c, Combination.Axes[open]); rows != 0;)
        {
            var pick = rows;
            for (var skip = random?.Next(BitOperations.PopCount(rows)) ?? 0; skip > 0; skip--)
            {
                pick &= pick - 1;
            }

            var row = BitOperations.TrailingZeroCount(pick);
            if (this.Completion(c.With(Combination.Axes[open], row), random) is { } found)
            {
                return found;
            }

            rows &= ~(1ul << row);
        }

        return null;
    }

    /// <summary>Chooses the simplest row for each open axis.</summary>
    /// <param name="c">Some rows.</param>
    /// <returns>The combination.</returns>
    /// <exception cref="FormatException">No valid combination holds the rows.</exception>
    internal Combination Complete(Combination c)
        => (this.IsValid(c) ? this.Completion(c) : null) ?? throw new FormatException(Array.Find(this.exclusions, x => Holds(x.Conditions, c)).Rule is { } rule
            ? $"'{c}' is excluded by '{rule.Pattern}': {rule.Reason}." : $"No valid combination holds '{c}'.");

    /// <summary>Gets whether every two of the chosen rows, and all of them together, admit each other.</summary>
    /// <param name="c">The combination; an open axis excludes nothing.</param>
    /// <returns>Whether they do.</returns>
    internal bool IsValid(Combination c)
        => Array.TrueForAll(Combination.Axes, x => c[x] == 0 || (this.Candidates(c, x) >> c[x] & 1) != 0) && this.HoldsTogether(c);

    private static bool Holds(Condition[] conditions, Combination c) => Array.TrueForAll(conditions, x => x.Holds(c));

    private static ulong[,,] Compile(IEnumerable<Condition[]> pairs)
    {
        var axes = Combination.Axes.Length;
        var admitted = new ulong[axes, FrameP.Rows.Max(static x => x.Length) + 1, axes];
        foreach (var a in Combination.Axes)
        {
            foreach (var b in Combination.Axes)
            {
                for (var i = 0; i < admitted.GetLength(1); i++)
                {
                    admitted[(int)a, i, (int)b] = (1ul << (FrameP.Rows[(int)b].Length + 1)) - 2;
                }
            }
        }

        foreach (var pair in pairs)
        {
            Exclude(pair[0], pair[1]);
            Exclude(pair[1], pair[0]);
        }

        return admitted;

        void Exclude(Condition first, Condition second)
        {
            for (var i = 1; i < admitted.GetLength(1); i++)
            {
                admitted[(int)first.Axis, i, (int)second.Axis] &= (first.Rows >> i & 1) != 0 ? ~second.Rows : ulong.MaxValue;
            }
        }
    }

    // The rules over more than two axes. A comparison's required side and the argument "place" hold the Type at weakened Origins: where none
    // exists, every fitting Type already proves the relation and the combination asks nothing. A per-call Origin has no relation to a fixed
    // one, so there the weakened short end must be static.
    private bool HoldsTogether(Combination c)
    {
        if (Array.Exists(this.wider, x => Holds(x, c)))
        {
            return false;
        }

        if (c[Axis.Source] == 0 || c[Axis.Position] == 0 || c[Axis.Layer] == 0 || c[Axis.Parts] == 0 || c.Parts.Name == "-")
        {
            return true;
        }

        if (Comparison.Holds(c) && (Weakening.Of(c, c.Position.IsResult) is not { } required || (PerCall.Holds(c) && required.Short != Origins.Static)))
        {
            return false;
        }

        return !Place.Holds(c) || Weakening.Of(c, isResult: false) is not null;
    }
}
