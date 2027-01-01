// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the runtime location text of a syntax site, the `path:line:column` an Abort reports (SPEC 22.5.1, IMPL 21.4.2).
// Input: a SourceRef of this compilation. Output: its source's logical name (CodeContext.SourceName, IMPL 20.1), escaped, with its
// line and column; and the parts of such a text again (Read), for whoever gets one from a program that ran. Texts are memoized per
// (document, offset) of the current program: the memo is cleared when the source analysis is revoked (an edit, a parse or a reload;
// Compilation.InvalidateSourceAnalysis) and when the root module's Base changes (by reference). Must not name a source
// itself (Kotonoha owns the name), key the memo by SourceRef (ids renumber on edit), decide which site an Abort reports (its
// generator's rule) or render the test manifest's location (TestCatalog, SPEC 20.6).

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kimi.Compiler;

/// <summary>The runtime location texts of one compilation (SPEC 22.5.1), memoized per source position of its current program.</summary>
/// <param name="compilation">The compilation whose syntax the sites name.</param>
internal sealed partial class SourceLocationTable(Compilation compilation)
{
    private readonly Dictionary<(SourceDocument Source, int Offset), string> texts = new();
    private readonly StringBuilder buffer = new();
    private string? root;

    /// <summary>Reads back what <see cref="Text"/> wrote.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The source's logical name and the site's line and column, or <see langword="null"/> for what <see cref="Text"/> never writes.</returns>
    internal static (string Source, int Line, int Column)? Read(string text)
    {
        var parts = Parts().Match(text); // The numbers are the last two parts, since a name may hold ':'.
        if (!int.TryParse(parts.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var line) ||
            !int.TryParse(parts.Groups[3].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var column))
        {
            return null;
        }

        // A wrong escape stays as it is, and a place has one text, so the comparison refuses it, as it refuses what should have been escaped.
        var source = Escape().Replace(
            parts.Groups[1].Value,
            static x => x.Length == 2 ? "\\" : Rune.TryCreate(Convert.ToInt32(x.Groups[1].Value, 16), out var rune) ? rune.ToString() : x.Value);
        return Write(new(), source, line, column) == text ? (source, line, column) : null;
    }

    /// <summary>Gets <c>path:line:column</c>: the logical name of the site's source (<c>Kotonoha.LogicalName</c>, IMPL 20.1), with
    /// non-ASCII and control characters escaped as <c>\u{HEX}</c> and backslash as <c>\\</c> (IMPL 21.4.2), then the site's line and
    /// column.</summary>
    /// <param name="site">The site.</param>
    /// <param name="offset">The location's offset in the site's document where it is not the site's start (a Drop's
    /// <c>MirTerminator.Offset</c>), else -1.</param>
    /// <returns>The text, or <see langword="null"/> when the site has no source document, a broken contract its reader reports.</returns>
    internal string? Text(SourceRef site, int offset = -1)
    {
        var root = compilation.Kotonoha.Base;
        if (!ReferenceEquals(this.root, root))
        {
            this.texts.Clear();
            this.root = root;
        }

        var node = compilation.SyntaxOf(site);
        var start = offset < 0 ? node.Span.Start : offset;
        if (node.CodeContext.SourceDocument is not { } source || (uint)start > (uint)source.SourceText.Length)
        {
            return null;
        }

        var key = (source, start);
        if (this.texts.TryGetValue(key, out var text))
        {
            return text;
        }

        var position = source.GetPosition(start);
        text = Write(this.buffer.Clear(), node.CodeContext.SourceName!, position.Line + 1, position.Character + 1);
        this.texts.Add(key, text);
        return text;
    }

    /// <summary>Forgets every text when the source analysis is revoked, so the memo holds only the current program's documents.</summary>
    internal void Clear() => this.texts.Clear();

    [GeneratedRegex(@"^(.+):([1-9][0-9]*):([1-9][0-9]*)\z", RegexOptions.Singleline)]
    private static partial Regex Parts();

    [GeneratedRegex(@"\\(?:\\|u\{([0-9A-F]{1,6})\})")]
    private static partial Regex Escape();

    private static string Write(StringBuilder builder, string source, int line, int column)
    {
        Span<char> hex = stackalloc char[8];
        foreach (var rune in source.EnumerateRunes())
        {
            if (rune.Value == '\\')
            {
                builder.Append("\\\\");
            }
            else if (rune.Value < 32 || rune.Value >= 127)
            {
                rune.Value.TryFormat(hex, out var count, "X", CultureInfo.InvariantCulture);
                builder.Append("\\u{").Append(hex[..count]).Append('}');
            }
            else
            {
                builder.Append((char)rune.Value);
            }
        }

        return builder.Append(':').Append(line).Append(':').Append(column).ToString();
    }
}
