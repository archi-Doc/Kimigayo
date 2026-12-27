// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>Some rows of one axis, the form in which the exclusions and <c>known.tsv</c> name them: <c>axis:row,row</c>, where <c>#tag</c> stands for
/// the rows with that tag, <c>$(hole)</c> for those whose texts have that hole, <c>*</c> for every row, and a leading <c>!</c> for all rows but those
/// named. An open axis is in no condition, and the row "-" of an axis that does not apply only in one that names it.</summary>
/// <param name="Axis">The axis.</param>
/// <param name="Rows">The rows, one bit at each row's number.</param>
internal readonly record struct Condition(Axis Axis, ulong Rows)
{
    public bool Holds(Combination c) => (this.Rows >> c[this.Axis] & 1) != 0;

    public static Condition Parse(string text)
    {
        var (axis, names) = Split(text, ':');
        var every = Select(axis, "*", static x => x.Name != "-");
        var named = 0ul;
        foreach (var name in names.TrimStart('!').Split(','))
        {
            named |= name switch
            {
                "*" => every,
                ['#', .. var tag] => Select(axis, name, x => x.Is(tag)),
                ['$', '(', .. var hole, ')'] => Select(axis, name, x => x.Has(hole)),
                _ => 1ul << Number(axis, name),
            };
        }

        return new(axis, names.StartsWith('!') ? every & ~named : named);
    }

    /// <summary>Reads conditions joined by spaces, which hold together; two on one axis are one.</summary>
    /// <param name="pattern">The conditions.</param>
    /// <returns>One condition for each axis named.</returns>
    /// <exception cref="FormatException">No row meets the conditions on an axis.</exception>
    public static Condition[] ParseAll(string pattern)
    {
        Condition[] conditions = [.. pattern.Split(' ').Select(Parse).GroupBy(static x => x.Axis, static (axis, same) => new Condition(axis, same.Aggregate(ulong.MaxValue, static (rows, x) => rows & x.Rows)))];
        return Array.TrueForAll(conditions, static x => x.Rows != 0) ? conditions : throw new FormatException($"'{pattern}' holds for no row.");
    }

    /// <summary>Gets the number of a row in a <see cref="Combination"/>.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="name">The row's name.</param>
    /// <returns>The number, from 1.</returns>
    internal static int Number(Axis axis, string name)
        => Array.FindIndex(FrameP.Rows[(int)axis], x => x.Name == name) is >= 0 and var index ? index + 1 : throw new FormatException($"The axis {axis} has no row '{name}'.");

    internal static (Axis Axis, string Names) Split(string text, char separator)
        => text.Split(separator) is [var name, var names] && Enum.TryParse<Axis>(name, ignoreCase: true, out var axis) ? (axis, names) : throw new FormatException($"'{text}' names no axis and its rows.");

    private static ulong Select(Axis axis, string name, Func<Row, bool> predicate)
    {
        var rows = FrameP.Rows[(int)axis].Index().Where(x => predicate(x.Item)).Aggregate(0ul, static (rows, x) => rows | (2ul << x.Index));
        return rows != 0 ? rows : throw new FormatException($"'{name}' stands for no row of the axis {axis}.");
    }
}
