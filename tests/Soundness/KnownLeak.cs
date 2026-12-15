// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>How a pair fails that a line of <c>known.tsv</c> is about.</summary>
internal enum Failure
{
    /// <summary>The compiler accepts the use of the open twin.</summary>
    Leak,

    /// <summary>A twin ends in <c>InternalInvariant_Kd</c>. A check that throws or does not end is in no family.</summary>
    Error,

    /// <summary>The compiler accepts the use of the closed twin alone of a combination that SPEC excludes, where both are invalid. The open
    /// one states no relation either, so its acceptance is another failure, a leak.</summary>
    Excluded,
}

/// <summary>A line of <c>known.tsv</c>: a family of failures that PLAN owns, so that a run ends with a finding only for one outside every family.</summary>
/// <param name="Row">The PLAN row.</param>
/// <param name="Kind">How the family fails. A line speaks of no other failure of the same rows, which would have another cause.</param>
/// <param name="Pattern">Conditions as <see cref="Condition.ParseAll"/> reads them, or <c>single:name,name</c>.</param>
/// <param name="Unit">The unit that closes the family; its commit removes the line.</param>
internal sealed record KnownLeak(string Row, Failure Kind, string Pattern, string Unit)
{
    private const string Single = "single:";

    private readonly Condition[] conditions = Pattern.StartsWith(Single, StringComparison.Ordinal) ? [] : Condition.ParseAll(Pattern);

    // The names of the pairs; one that no pair has would hide that the line is stale.
    private readonly string[] singles = Pattern.StartsWith(Single, StringComparison.Ordinal) ? Array.ConvertAll(Pattern[Single.Length..].Split(','), static x =>
        Singles.All.Any(y => y.Name == x) ? "single=" + x : throw new FormatException($"known.tsv: no single is named '{x}'.")) : [];

    /// <summary>Reads the file's text: a comment begins with <c>#</c>, and every other line has three columns. The second gives the kind before the
    /// pattern, <c>error</c> or <c>excluded</c>; a pattern alone is about leaks.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The lines.</returns>
    internal static KnownLeak[] Parse(string text)
        => [.. text.Split('\n').Select(static x => x.TrimEnd('\r')).Where(static x => x.Length != 0 && x[0] != '#')
            .Select(static x => x.Split('\t') is [var row, var failure, var unit] ? Of(row, failure, unit) : throw new FormatException($"known.tsv: '{x}' has not three columns."))];

    /// <summary>Gets whether the line's rows hold a combination.</summary>
    /// <param name="c">The combination; a single has none.</param>
    /// <returns>Whether they do.</returns>
    internal bool Covers(Combination c) => this.conditions.Length != 0 && Array.TrueForAll(this.conditions, x => x.Holds(c));

    /// <summary>Gets whether a pair is of the line's family.</summary>
    /// <param name="pair">The pair.</param>
    /// <returns>Whether it is.</returns>
    internal bool Describes(Pair pair)
        => this.IsAbout(pair) && this.Kind switch
        {
            Failure.Leak => pair.IsLeak,
            Failure.Error => pair.HasInternalError && !Array.Exists(pair.Twins, static x => Checker.IsFault(x.Verdict)),
            _ => pair.Closed.IsUseAccepted && !pair.Open.IsUseAccepted,
        };

    /// <summary>Counts the failures of the line's family.</summary>
    /// <param name="pairs">The pairs of a run that can fail in the line's way.</param>
    /// <param name="known">All lines.</param>
    /// <returns>Those that the line describes, those of them that no other line does, and the pairs that would have shown one: for a leak only where the
    /// closed twin is accepted. A line that is tested and alone for none is stale: its family is closed, or other lines name it.</returns>
    internal (int Failures, int Alone, int Tested) Count(IReadOnlyCollection<Pair> pairs, KnownLeak[] known)
    {
        Pair[] failures = [.. pairs.Where(this.Describes)];
        return (failures.Length, failures.Count(x => !Array.Exists(known, y => y != this && y.Kind == this.Kind && y.Describes(x))),
            pairs.Count(x => this.IsAbout(x) && (this.Kind != Failure.Leak || x.Closed.IsAccepted || x.IsLeak)));
    }

    private static KnownLeak Of(string row, string failure, string unit)
        => failure.Split(' ', 2) switch
        {
            ["error", var pattern] => new(row, Failure.Error, pattern, unit),
            ["excluded", var pattern] => new(row, Failure.Excluded, pattern, unit),
            _ => new(row, Failure.Leak, failure, unit),
        };

    private bool IsAbout(Pair pair) => this.singles.Contains(pair.Name) || this.Covers(pair.Rows);
}
