// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// What the compiler holds of GUIDE and SPEC for a client that has not learned Kimigayo: their sections, which are the texts of this tree and nothing else.
public sealed partial class GuideTest
{
    // Every link that the two texts have. Another form fails here, until it is seen what becomes of it in an answer.
    [GeneratedRegex(@"\[([^\[\]]+)\]\((?:(?:\.\./)*(?:spec/|impl/|appendices/|schemas/)*[\w-]+(?:\.schema)?\.(?:md|json)(?:#[\w-]+)?|#[\w-]+)\)")]
    private static partial Regex Link { get; }

    [GeneratedRegex(@"^```kimi\n.*?^```$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Program { get; }

    // The sections in their order are the whole of both texts, each line once, and a link has become what it is written on.
    [Fact]
    public void TheSectionsAreTheTextsOfTheTree()
    {
        var spec = Directory.GetFiles(DiagnosticCorpus.RepositoryPath("docs", "spec"), "*.md", SearchOption.AllDirectories).OrderBy(static x => Path.GetFileName(x), StringComparer.Ordinal);
        Assert.Equal(Lines(Repository.ReadText("docs", "GUIDE.md")), Given("GUIDE"));
        Assert.Equal(spec.SelectMany(static x => Lines(Repository.ReadText(x))), Given("SPEC"));
        Assert.DoesNotContain(Guide.Sections.SelectMany(static x => x.Lines), static x => x.Contains("[§", StringComparison.Ordinal) || x.Contains(".md#", StringComparison.Ordinal) || x.Contains("](#", StringComparison.Ordinal));

        static IEnumerable<string> Lines(string text) => text.TrimEnd('\n').Split('\n').Select(static x => Link.Replace(x, "$1"));
        static IEnumerable<string> Given(string text) => Guide.Sections.Where(x => x.Name.StartsWith(text, StringComparison.Ordinal)).SelectMany(static x => x.Lines);
    }

    // The numbers and the programs, as the tests' own reader of SPEC finds them.
    [Fact]
    public void EverySectionIsThereByItsNumberWithItsPrograms()
    {
        Assert.Equal(DiagnosticCorpus.SpecSections.Concat(["D", "E", "F"]).Order(StringComparer.Ordinal), Guide.Sections.Where(static x => x.Name.StartsWith("SPEC ", StringComparison.Ordinal)).Select(static x => x.Name[5..]).Order(StringComparer.Ordinal));
        Assert.Equal(["GUIDE", .. Enumerable.Range(1, 10).Select(static x => $"GUIDE {x}")], Guide.Sections.Where(static x => x.Name.StartsWith("GUIDE", StringComparison.Ordinal)).Select(static x => x.Name));
        Assert.All(Guide.Sections, static x => Assert.Same(x, Guide.Find(x.Name).Found));
        Assert.All(DiagnosticCorpus.SpecBlocks, static x => Assert.Contains($"```kimi\n{x.Source}\n```", string.Join('\n', Guide.Find(x.Section).Found!.Lines), StringComparison.Ordinal));

        var guide = string.Join('\n', Guide.Find("GUIDE").Found!.Shown(int.MaxValue).Lines);
        var programs = Program.Matches(Repository.ReadText("docs", "GUIDE.md"));
        Assert.NotEmpty(programs);
        Assert.All(programs, x => Assert.Contains(x.Value, guide, StringComparison.Ordinal));
    }

    // A section is asked for by its number, as the texts write it, or by its heading. Where it is not there, or is not one, those that may be meant are given.
    [Theory]
    [InlineData("7.5", "SPEC 7.5")]
    [InlineData(" §7.5. ", "SPEC 7.5")]
    [InlineData("SPEC §7.5", "SPEC 7.5")]
    [InlineData("4", "SPEC 4")]
    [InlineData("GUIDE 4", "GUIDE 4")]
    [InlineData("guide", "GUIDE")]
    [InlineData("Appendix F", "SPEC F")]
    [InlineData("§F.3.1", "SPEC F.3.1")]
    [InlineData("functions and control flow", "GUIDE 4")]
    [InlineData("Excluded syntax", "SPEC 19.4")]
    [InlineData("7.12", "near SPEC 7.1, SPEC 7.2, SPEC 7.3, SPEC 7.4, SPEC 7.5, SPEC 7.6, SPEC 7.7")]
    [InlineData("7.5.3.1", "near SPEC 7.5")]
    [InlineData("GUIDE 12", "near GUIDE 1, GUIDE 2, GUIDE 3, GUIDE 4, GUIDE 5, GUIDE 6, GUIDE 7, GUIDE 8, GUIDE 9, GUIDE 10")]
    [InlineData("closure", "near SPEC 15.8.2, SPEC 16.4")]
    [InlineData("Number literals", "near SPEC 2.6, SPEC F.2.3")]
    [InlineData("20.2.1", "chapters")]
    [InlineData("SPEC", "chapters")]
    [InlineData("", "chapters")]
    [InlineData("if let", "chapters")]
    public void ASectionIsFoundByItsNumberOrItsHeading(string asked, string expected)
    {
        var (found, near) = Guide.Find(asked);
        var chapters = string.Join(", ", Guide.Sections.Where(static x => x.Level == 1).Select(static x => x.Name));
        Assert.StartsWith("GUIDE, SPEC 1, ", chapters, StringComparison.Ordinal);
        Assert.Equal(expected == "chapters" ? "near " + chapters : expected, found?.Name ?? "near " + string.Join(", ", near.Select(static x => x.Name)));
        Assert.Equal(found is null, near.Count != 0);
    }

    // What is inside a section is shown with it as long as all fits, and is else to be named; a section that has nothing inside is always shown.
    [Fact]
    public void ASectionIsShownWholeOrWithoutWhatIsInsideIt()
    {
        var section = Guide.Find("19").Found!;
        Assert.Equal(["SPEC 19.1", "SPEC 19.2", "SPEC 19.2.1", "SPEC 19.3", "SPEC 19.4"], section.Inside.Select(static x => x.Name));
        Assert.Equal(["SPEC 19.2.1"], Guide.Find("19.2").Found!.Inside.Select(static x => x.Name));
        string[] all = [.. section.Lines, .. section.Inside.SelectMany(static x => x.Lines)];
        var length = all.Sum(static x => x.Length + 1);
        AssertShown(all, true, section.Shown(length));
        AssertShown(section.Lines, false, section.Shown(length - 1));
        AssertShown(section.Inside[^1].Lines, true, section.Inside[^1].Shown(1));

        static void AssertShown(IReadOnlyList<string> lines, bool whole, (IReadOnlyList<string> Lines, bool Whole) shown)
        {
            Assert.Equal(lines, shown.Lines);
            Assert.Equal(whole, shown.Whole);
        }
    }
}
