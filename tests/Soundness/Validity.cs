// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;

namespace Soundness;

// Which combinations exist: the pair rules of FrameP, the axes that do not always apply, and the one rule computed from the rows' variances.
// Input: the tables. Output: the valid completions of a partial combination. It never asks the compiler, so every revision has the same ones.

/// <summary>An axis that applies only under a condition; elsewhere its row is the last one, "-".</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Condition">The condition, in <see cref="Soundness.Condition"/>'s form.</param>
internal sealed record Application(Axis Axis, string Condition);

/// <summary>Rows that exclude each other.</summary>
/// <param name="Number">The number, never used again after a withdrawal.</param>
/// <param name="First">A condition.</param>
/// <param name="Second">A condition on another axis.</param>
/// <param name="Reason">Why no combination holds both.</param>
internal sealed record PairRule(int Number, string First, string Second, string Reason)
{
    /// <summary>Gets a third condition, without which the pair is valid.</summary>
    public string? Third { get; init; }
}

/// <summary>The valid combinations.</summary>
internal static class Validity
{
    private static readonly Condition Comparison = Condition.Parse("use:#compare");
    private static readonly Condition PerCall = Condition.Parse("lent:perCall");
    private static readonly Condition Place = Condition.Parse("evidence:place");
    private static readonly Condition[][] Triples = [.. FrameP.Pairs.Where(static x => x.Third is not null).Select(static x => new[] { Condition.Parse(x.First), Condition.Parse(x.Second), Condition.Parse(x.Third!) })];

    // [a, i, b]: the rows of axis b that the pair rules admit beside row i of axis a; an open axis (i = 0) admits each row.
    private static readonly ulong[,,] Admitted = Compile();

    /// <summary>Gets the rows of an open axis that every chosen row admits, one bit at each row's number.</summary>
    /// <param name="c">The combination.</param>
    /// <param name="axis">The axis.</param>
    /// <returns>The rows.</returns>
    internal static ulong Candidates(Combination c, Axis axis)
    {
        var rows = ulong.MaxValue;
        foreach (var other in Combination.Axes)
        {
            rows &= Admitted[(int)other, c[other], (int)axis];
        }

        return rows;
    }

    /// <summary>Chooses a row for each open axis: the simplest that fits or, with a generator, any.</summary>
    /// <param name="c">A combination whose rows admit each other; the completed one.</param>
    /// <param name="random">The generator.</param>
    /// <returns>Whether a valid combination holds the given rows.</returns>
    internal static bool TryComplete(ref Combination c, Random? random = null)
    {
        if (!HoldsTogether(c))
        {
            return false;
        }

        foreach (var axis in Combination.Axes)
        {
            if (c[axis] != 0)
            {
                continue;
            }

            for (var rows = Candidates(c, axis); rows != 0;)
            {
                var pick = rows;
                for (var skip = random?.Next(BitOperations.PopCount(rows)) ?? 0; skip > 0; skip--)
                {
                    pick &= pick - 1;
                }

                var row = BitOperations.TrailingZeroCount(pick);
                var next = c.With(axis, row);
                if (TryComplete(ref next, random))
                {
                    c = next;
                    return true;
                }

                rows &= ~(1ul << row);
            }

            return false;
        }

        return true;
    }

    /// <summary>Chooses the simplest row for each open axis.</summary>
    /// <param name="c">Some rows.</param>
    /// <returns>The combination.</returns>
    /// <exception cref="FormatException">No valid combination holds the rows.</exception>
    internal static Combination Complete(Combination c)
        => IsValid(c) && TryComplete(ref c) ? c : throw new FormatException($"No valid combination holds '{c}'.");

    /// <summary>Gets whether every two of the chosen rows, and all of them together, admit each other.</summary>
    /// <param name="c">The combination; an open axis excludes nothing.</param>
    /// <returns>Whether they do.</returns>
    internal static bool IsValid(Combination c)
        => Array.TrueForAll(Combination.Axes, x => c[x] == 0 || (Candidates(c, x) >> c[x] & 1) != 0) && HoldsTogether(c);

    // The rules over more than two axes. A comparison's required side and the argument "place" hold the Type at weakened Origins: where none
    // exists, every fitting Type already proves the relation and the combination asks nothing. A per-call Origin has no relation to a fixed
    // one, so there the weakened short end must be static.
    private static bool HoldsTogether(Combination c)
    {
        foreach (var triple in Triples)
        {
            if (triple[0].Holds(c) && triple[1].Holds(c) && triple[2].Holds(c))
            {
                return false;
            }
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

    private static ulong[,,] Compile()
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

        foreach (var pair in FrameP.Pairs.Where(static x => x.Third is null))
        {
            Exclude(Condition.Parse(pair.First), Condition.Parse(pair.Second));
        }

        foreach (var (axis, text) in FrameP.Applications)
        {
            var applies = Condition.Parse(text);
            var absent = 1ul << Condition.Number(axis, "-");
            Exclude(applies, new(axis, absent));
            Exclude(applies with { Rows = ~applies.Rows }, new(axis, ~absent));
        }

        return admitted;

        void Exclude(Condition first, Condition second)
        {
            for (var i = 1; i < admitted.GetLength(1); i++)
            {
                admitted[(int)first.Axis, i, (int)second.Axis] &= (first.Rows >> i & 1) != 0 ? ~second.Rows : ulong.MaxValue;
                admitted[(int)second.Axis, i, (int)first.Axis] &= (second.Rows >> i & 1) != 0 ? ~first.Rows : ulong.MaxValue;
            }
        }
    }
}
