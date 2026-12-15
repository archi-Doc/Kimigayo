// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>A line of <c>known.tsv</c>: a family of failures that PLAN owns, so that a run ends with a finding only for one outside every family.</summary>
/// <param name="Row">The PLAN row.</param>
/// <param name="Pattern">Conditions as <see cref="Condition.ParseAll"/> reads them, or <c>single:name,name</c>, for open twins that are accepted;
/// after <c>error </c> for twins that end in an internal error.</param>
/// <param name="Unit">The unit that closes the family; its commit removes the line.</param>
internal sealed record KnownLeak(string Row, string Pattern, string Unit)
{
    private const string Error = "error ";
    private const string Single = "single:";

    private readonly Condition[]? conditions = Pattern.StartsWith(Single, StringComparison.Ordinal) ? null
        : Condition.ParseAll(Pattern.StartsWith(Error, StringComparison.Ordinal) ? Pattern[Error.Length..] : Pattern);

    // The names of the pairs; one that no pair has would hide that the line is stale.
    private readonly string[] singles = Pattern.StartsWith(Single, StringComparison.Ordinal) ? Array.ConvertAll(Pattern[Single.Length..].Split(','), static x =>
        Singles.All.Any(y => y.Name == x) ? "single=" + x : throw new FormatException($"known.tsv: no single is named '{x}'.")) : [];

    /// <summary>Gets a value indicating whether the line is about internal errors and not about leaks.</summary>
    internal bool IsError => this.Pattern.StartsWith(Error, StringComparison.Ordinal);

    /// <summary>Reads the file's text: a comment begins with <c>#</c>, and every other line has three columns.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The lines.</returns>
    internal static KnownLeak[] Parse(string text)
        => [.. text.Split('\n').Select(static x => x.TrimEnd('\r')).Where(static x => x.Length != 0 && x[0] != '#')
            .Select(static x => x.Split('\t') is [var row, var pattern, var unit] ? new KnownLeak(row, pattern, unit) : throw new FormatException($"known.tsv: '{x}' has not three columns."))];

    /// <summary>Gets whether the line is about a combination's leak.</summary>
    /// <param name="c">The combination.</param>
    /// <returns>Whether it is.</returns>
    internal bool Covers(Combination c) => !this.IsError && this.conditions is { } conditions && Array.TrueForAll(conditions, x => x.Holds(c));

    /// <summary>Gets whether the line is about a pair: one of its singles, or its combination.</summary>
    /// <param name="pair">The pair.</param>
    /// <returns>Whether it is.</returns>
    internal bool IsAbout(Pair pair)
        => this.conditions is { } conditions ? Array.TrueForAll(conditions, x => x.Holds(pair.Rows)) : this.singles.Contains(pair.Name);

    /// <summary>Gets whether a pair that the line is about fails in the line's way.</summary>
    /// <param name="pair">The pair.</param>
    /// <returns>Whether it does.</returns>
    internal bool Describes(Pair pair) => this.IsAbout(pair) && (this.IsError ? pair.HasInternalError : pair.IsLeak);

    /// <summary>Gets whether a run could have shown the failure: an error in any twin, a leak only beside an accepted closed one.</summary>
    /// <param name="pair">The pair.</param>
    /// <returns>Whether it could.</returns>
    internal bool IsTestedBy(Pair pair) => this.IsAbout(pair) && (this.IsError || pair.Closed.IsAccepted);

    /// <summary>Counts the failures of the line's family.</summary>
    /// <param name="pairs">The run's pairs.</param>
    /// <param name="known">All lines.</param>
    /// <returns>Those that the line describes, those of them that no other line does, and the pairs that could have shown one. A line that could have
    /// and is alone for none is stale: its family is closed, or other lines name it.</returns>
    internal (int Failures, int Alone, int Tested) Count(IReadOnlyCollection<Pair> pairs, KnownLeak[] known)
    {
        Pair[] failures = [.. pairs.Where(this.Describes)];
        return (failures.Length, failures.Count(x => !Array.Exists(known, y => y != this && y.IsError == this.IsError && y.Describes(x))), pairs.Count(this.IsTestedBy));
    }
}
