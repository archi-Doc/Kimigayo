// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>Some rows of one axis, the form in which the pair rules and <c>known.tsv</c> name them: <c>axis:row,row</c>, where <c>#tag</c> stands for
/// the rows with that tag, <c>*</c> for every row, and a leading <c>!</c> for all rows but those named. An open axis, and the row "-" of an axis
/// that does not apply, is in no condition.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Rows">The rows, one bit at each row's number.</param>
internal readonly record struct Condition(Axis Axis, ulong Rows)
{
    public bool Holds(Combination c) => (this.Rows >> c[this.Axis] & 1) != 0;

    public static Condition Parse(string text)
    {
        var (axis, names) = Split(text, ':');
        var every = Select(axis, static x => x.Name != "-");
        var named = 0ul;
        foreach (var name in names.TrimStart('!').Split(','))
        {
            named |= name == "*" ? every : name.StartsWith('#') ? Select(axis, x => x.Is(name[1..])) : 1ul << Number(axis, name);
        }

        return new(axis, names.StartsWith('!') ? every & ~named : named);
    }

    /// <summary>Gets the number of a row in a <see cref="Combination"/>.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="name">The row's name.</param>
    /// <returns>The number, from 1.</returns>
    internal static int Number(Axis axis, string name)
        => Array.FindIndex(FrameP.Rows[(int)axis], x => x.Name == name) is >= 0 and var index ? index + 1 : throw new FormatException($"The axis {axis} has no row '{name}'.");

    internal static (Axis Axis, string Names) Split(string text, char separator)
        => text.Split(separator) is [var name, var names] && Enum.TryParse<Axis>(name, ignoreCase: true, out var axis) ? (axis, names) : throw new FormatException($"'{text}' names no axis and its rows.");

    private static ulong Select(Axis axis, Func<Row, bool> predicate)
    {
        var rows = 0ul;
        for (var i = 0; i < FrameP.Rows[(int)axis].Length; i++)
        {
            rows |= predicate(FrameP.Rows[(int)axis][i]) ? 2ul << i : 0;
        }

        return rows;
    }
}
