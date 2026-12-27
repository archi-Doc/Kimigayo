// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace Soundness;

/// <summary>Text with holes: <c>$(name)</c> in a line, and <c>$(+name)</c> alone on a line for a block at that line's indentation, where an empty block
/// leaves no line. No program holds that spelling: after its <c>$</c> stands the name of an operation (SPEC F.2.1).</summary>
internal static partial class Template
{
    /// <summary>Fills every hole of a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="holes">What stands in each hole.</param>
    /// <returns>The text without holes.</returns>
    /// <exception cref="InvalidOperationException">A hole of the text is not among them.</exception>
    internal static string Fill(string text, Dictionary<string, string> holes)
    {
        return Hole().Replace(text, x => x.Groups["block"] is { Success: true } block
            ? In(block.Value) is { Length: > 0 } lines ? x.Groups["start"].Value + Indent(lines, x.Groups["indent"].Value) : string.Empty
            : In(x.Groups["name"].Value));

        string In(string name) => holes.TryGetValue(name, out var filling) ? filling : throw new InvalidOperationException($"Nothing fills the hole '{name}' of this text:\n{text}");
    }

    internal static string Indent(string lines, string indent = "    ") => indent + lines.Replace("\n", "\n" + indent);

    /// <summary>Joins texts by line breaks; an empty text leaves no line.</summary>
    /// <param name="texts">The texts.</param>
    /// <returns>The joined text.</returns>
    internal static string Lines(params IEnumerable<string> texts) => string.Join('\n', texts.Where(static x => x.Length != 0));

    [GeneratedRegex(@"(?<start>^|\n)(?<indent> *)\$\(\+(?<block>\w+)\)|\$\((?<name>\+?\w+)\)")]
    private static partial Regex Hole();
}
