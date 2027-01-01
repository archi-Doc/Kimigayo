// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

#pragma warning disable SA1402 // A section and where it is found are one unit.

namespace Kimi.Csp;

/// <summary>A section of GUIDE or of SPEC.</summary>
/// <param name="Name">What it is asked for by: the text and the number, such as <c>SPEC 7.5</c>. <c>GUIDE</c> alone is the whole guide.</param>
/// <param name="Heading">The heading, without its number.</param>
/// <param name="Level">The level of the heading, 1 for a chapter.</param>
/// <param name="Lines">The lines from the heading to the next one of any level, so that all sections together are the text, once.</param>
/// <param name="Inside">The sections inside it, at every depth, in the order of the text.</param>
internal sealed record GuideSection(string Name, string Heading, int Level, IReadOnlyList<string> Lines, IReadOnlyList<GuideSection> Inside)
{
    /// <summary>Gets what an answer shows of the section: all of it, or its own lines where that is too long; the sections inside are then to be named.</summary>
    /// <param name="most">The most characters, each line with its end.</param>
    /// <returns>The lines, and whether those of the sections inside are among them.</returns>
    public (IReadOnlyList<string> Lines, bool Whole) Shown(int most)
    {
        string[] whole = [.. this.Lines, .. this.Inside.SelectMany(static x => x.Lines)];
        return whole.Sum(static x => x.Length + 1) <= most ? (whole, true) : (this.Lines, this.Inside.Count == 0);
    }
}

/// <summary>
/// How Kimigayo is written, for a client that has not learned it: <c>docs/GUIDE.md</c> and the chapters of SPEC, as they were when this compiler was
/// built. It gives their sections and has no rule of its own.
/// </summary>
internal static partial class Guide
{
    /// <summary>What a tool's description says of the language: the errors that were met most in what AIs wrote. Each line has the right form and the wrong one; the
    /// rules are in the texts.</summary>
    public const string OftenWrong = """
        Kimigayo resembles other languages, but these lines are often written wrongly:
        if n > 0 => add(n), not if n > 0 { add(n) }, where the body is one expression; a longer one stands on indented lines
        Console.writeLine("hi"), not print("hi")
        var cart = Cart.init(3), not var cart = Cart(3)
        self.name = name@move, not self.name = name: a string, an Array and a struct that is not Copy move only with it, also in return text@move and keep(name@move)
        fill(cart@uniq), not fill(cart), where cart is a var and fill takes uniq/Cart
        .Ok(let n) => use(n), not .Ok(n) => use(n), when it stands in a match
        if found as n => use(n), not if let n = found, where found is an Option
        return .None, not return nil
        not a and (b or c), not !a && (b || c)
        "\(n) of \(all)", not $"{n} of {all}"
        public func main(), not func main()
        let n: i64 = names.length@i64, not let n: i64 = names.length, which is an isize
        """;

    private const string Resources = "Kimi.Guide.";

    /// <summary>Gets what a client chooses from that names no section: GUIDE's sections and SPEC's chapters. Those that SPEC leaves out, 20, 21 and Appendix A, are IMPL's.</summary>
    public static IReadOnlyList<GuideSection> Contents => [.. Sections.Where(static x => x.Level == 1 || x.Name.StartsWith("GUIDE", StringComparison.Ordinal))];

    /// <summary>Gets every section, GUIDE's first, in the order of the texts. They are read when they are first asked for, and kept.</summary>
    public static IReadOnlyList<GuideSection> Sections => field ??= Read();

    // As these texts write a section, with what a client copies along: GUIDE 4, SPEC 7.5, §7.5, Appendix F, Chapter 7, 7.5. Blanks are taken whole, or each of many could
    // belong to any of the five places.
    [GeneratedRegex(@"^(?>\s*)(?:(GUIDE)|SPEC)?(?>\s*)(?:§|(?:Appendix|Section|Chapter)\s)?(?>\s*)((?:\d+|[A-Z])(?:\.\d+)*)?(?>\s*)\.?(?>\s*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Number { get; }

    [GeneratedRegex(@"^(#+) (?:(?:Appendix )?((?:\d+|[A-Z])(?:\.\d+)*)\. )?(.*)$")]
    private static partial Regex Heading { get; }

    // A link of these texts leads to a file that an answer does not have. What it is written on names the section.
    [GeneratedRegex(@"\[([^\[\]]+)\]\((?:[^()\s]+\.(?:md|json))?(?:#[^()\s]+)?(?<!\()\)")]
    private static partial Regex Link { get; }

    /// <summary>Finds a section.</summary>
    /// <param name="asked">Its number, which is SPEC's unless it says <c>GUIDE</c>, or its heading, or both as an answer names it or as the text writes it; case does not
    /// count.</param>
    /// <returns>The section alone; or none, and those that may be meant: what lies directly below the longest part of the number that is there, or
    /// every section whose name and heading hold the words; else the chapters.</returns>
    public static (GuideSection? Found, IReadOnlyList<GuideSection> Near) Find(string asked)
    {
        if (Number.Match(asked) is { Success: true } number)
        {
            var whole = $"{(number.Groups[1].Success ? "GUIDE" : "SPEC")} {number.Groups[2].Value.ToUpperInvariant()}".TrimEnd();
            for (var end = whole.Length; end > 0; end = whole.LastIndexOfAny(['.', ' '], end - 1))
            {
                if (Sections.FirstOrDefault(x => x.Name == whole[..end]) is { } section)
                {
                    GuideSection[] below = [.. section.Inside.Where(x => x.Level == section.Level + 1)];
                    return end == whole.Length ? (section, []) : (null, below is [] ? [section] : below);
                }
            }
        }
        else
        {
            var words = asked.Trim();
            words = Heading.Match(words is ['#', ..] ? words : "# " + words) is { Success: true } written ? $"{written.Groups[2].Value} {written.Groups[3].Value}".TrimStart() : words;
            GuideSection[] holding = [.. Sections.Where(x => Spellings(x)[0].Contains(words, StringComparison.OrdinalIgnoreCase))];
            GuideSection[] equal = [.. holding.Where(x => Spellings(x).Contains(words, StringComparer.OrdinalIgnoreCase))];
            if (holding.Length != 0)
            {
                return equal is [var only] ? (only, []) : (null, holding);
            }
        }

        return (null, [.. Sections.Where(static x => x.Level == 1)]);

        static string[] Spellings(GuideSection x) => [$"{x.Name} {x.Heading}", $"{x.Name[(x.Name.IndexOf(' ') + 1)..]} {x.Heading}", x.Heading];
    }

    private static List<GuideSection> Read()
    {
        var assembly = typeof(Guide).Assembly;
        List<GuideSection> sections = [];
        foreach (var file in assembly.GetManifestResourceNames().Where(static x => x.StartsWith(Resources, StringComparison.Ordinal)).OrderBy(static x => x != Resources + "GUIDE.md").ThenBy(static x => x, StringComparer.Ordinal))
        {
            var text = file == Resources + "GUIDE.md" ? "GUIDE" : "SPEC";
            List<(GuideSection Section, List<GuideSection> Inside)> open = [];
            List<string> lines = [];
            using var reader = new StreamReader(assembly.GetManifestResourceStream(file)!);
            while (reader.ReadLine() is { } line)
            {
                if (Heading.Match(line) is { Success: true } heading)
                {
                    List<GuideSection> inside = [];
                    lines = [];
                    GuideSection section = new($"{text} {heading.Groups[2].Value}".TrimEnd(), heading.Groups[3].Value, heading.Groups[1].Length, lines, inside);
                    open.RemoveAll(x => x.Section.Level >= section.Level);
                    open.ForEach(x => x.Inside.Add(section));
                    open.Add((section, inside));
                    sections.Add(section);
                }

                lines.Add(Link.Replace(line, "$1"));
            }
        }

        return sections;
    }
}
