// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace Soundness;

/// <summary>The two Origins at which a Type of frame P is written, the short and the long one of the relation "short outlives long".</summary>
/// <param name="Short">The Origin that must outlive.</param>
/// <param name="Long">The Origin that must be outlived.</param>
internal readonly partial record struct Origins(string Short, string Long)
{
    internal const string Static = "static";

    /// <summary>The Origin that a frame adds where a weakened Type needs one that both others outlive.</summary>
    internal const string Meet = "q";

    /// <summary>Gets the clause that states the relation.</summary>
    public string Clause => $"origin {this.Short} outlives {this.Long}";

    /// <summary>Writes a text's holes $(b) and $(e).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text at these Origins.</returns>
    public string Write(string text) => text.Replace("$(b)", this.Short).Replace("$(e)", this.Long);

    /// <summary>Writes <c>origin</c> where a signature's Type first names an Origin that nothing else gives.</summary>
    /// <param name="type">The Type, which only names its Origins.</param>
    /// <param name="known">The names that need no declaration; those that the Type declares are added.</param>
    /// <returns>The Type.</returns>
    internal static string Declare(string type, HashSet<string> known) => Entry().Replace(type, x => known.Add(x.Value) ? "origin " + x.Value : x.Value);

    /// <summary>Gets the names in a text's Origin braces.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The names.</returns>
    internal static IEnumerable<string> NamesOf(string text) => Entry().Matches(text).Select(static x => x.Value);

    /// <summary>Gets the names that the headers and signatures of a text declare.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The names.</returns>
    internal static IEnumerable<string> DeclaredIn(string text) => Declaration().Matches(text).Select(static x => x.Value);

    [GeneratedRegex(@"(?<=\{([^{}]*: )?)\w+(?=[,}])")]
    private static partial Regex Entry();

    [GeneratedRegex(@"(?<=[{ ]origin )\w+(?=[,}])")]
    private static partial Regex Declaration();
}

/// <summary>The weakened Type: the same Type at other Origins, which still fits where the contract's Type stands and states nothing about them.</summary>
internal static class Weakening
{
    /// <summary>Computes the weakened Type's Origins from the variance of the whole carrier Type.</summary>
    /// <param name="c">A combination with its Source, Layer and Parts.</param>
    /// <param name="isResult">Whether the Type is a result, which must fit the weakened one; else an input, which the weakened one must fit.</param>
    /// <param name="at">The contract's Origins.</param>
    /// <returns>The Origins, or null where every fitting Type states the relation.</returns>
    internal static Origins? Of(Combination c, bool isResult, Origins at = default)
    {
        var longEnd = c.Parts.Variance * (isResult ? -1 : 1);
        return (c.Source.Variance * c.Layer.TargetVariance * longEnd) switch
        {
            1 => new(Origins.Static, at.Long),
            var shortEnd when longEnd == -1 => new(isResult && shortEnd == -1 ? Origins.Meet : at.Short, Origins.Meet),
            _ => null,
        };
    }
}
