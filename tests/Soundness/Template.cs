// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace Soundness;

/// <summary>Text with holes: <c>{name}</c> in a line, and <c>{+name}</c> alone on a line for a block at that line's indentation, where an empty block
/// leaves no line. Braces around another word are the program's own.</summary>
internal static partial class Template
{
    internal static string Fill(string text, Dictionary<string, string> holes)
        => Hole().Replace(text, x => x.Groups["block"] is { Success: true } block
            ? holes[block.Value] is { Length: > 0 } lines ? x.Groups["start"].Value + Indent(lines, x.Groups["indent"].Value) : string.Empty
            : holes.GetValueOrDefault(x.Groups["name"].Value, x.Value));

    internal static string Indent(string lines, string indent = "    ") => indent + lines.Replace("\n", "\n" + indent);

    /// <summary>Joins texts by line breaks; an empty text leaves no line.</summary>
    /// <param name="texts">The texts.</param>
    /// <returns>The joined text.</returns>
    internal static string Lines(params IEnumerable<string> texts) => string.Join('\n', texts.Where(static x => x.Length != 0));

    [GeneratedRegex(@"(?<start>^|\n)(?<indent> *)\{\+(?<block>\w+)\}|\{(?<name>\w+)\}")]
    private static partial Regex Hole();
}
