// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// What the compiler holds of GUIDE and SPEC for a client that has not learned Kimigayo: their sections, which are the texts of this tree and nothing else.
public sealed partial class GuideTest
{
    private const string Cart = """
        struct Cart
            public var total: i32
            public init(total: i32) => self.total = total


        """;

    private const string Use = "func use(n: i32) => Console.writeLine(\"\\(n)\")\n\n";

    // GUIDE's chapters, as many as its text has, numbered from 1 on: no test counts them, so that a new one changes none.
    internal static IReadOnlyList<string> Chapters => [.. Enumerable.Range(1, Regex.Count(Repository.ReadText("docs", "GUIDE.md"), "^## ", RegexOptions.Multiline)).Select(static x => $"GUIDE {x}")];

    // Every link that the two texts have. Another form fails here, until it is seen what becomes of it in an answer.
    [GeneratedRegex(@"\[([^\[\]]+)\]\((?:(?:\.\./)*(?:spec/|impl/|appendices/|schemas/)*[\w-]+(?:\.schema)?\.(?:md|json)(?:#[\w-]+)?|#[\w-]+)\)")]
    private static partial Regex Link { get; }

    [GeneratedRegex("^(.+?), not (.+?)(?:: a .+|, wh.+)?$")]
    private static partial Regex Pair { get; }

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

    // The numbers and the programs, as the tests' own reader of SPEC finds them. Guide looks at no fence, since no line of a code block reads as a heading, in a
    // program `#if` has no blank; one that did would be a section more here.
    [Fact]
    public void EverySectionIsThereByItsNumberWithItsPrograms()
    {
        string[] numbers = ["GUIDE", .. Chapters, .. DiagnosticCorpus.SpecSections.Concat(["D", "E", "F"]).Select(static x => "SPEC " + x)];
        Assert.Equal(numbers.Order(StringComparer.Ordinal), Guide.Sections.Select(static x => x.Name).Order(StringComparer.Ordinal));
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
    [InlineData("SPEC 19.4 Excluded syntax", "SPEC 19.4")]
    [InlineData("guide 4 Functions and control flow", "GUIDE 4")]
    [InlineData("19.4 Excluded syntax", "SPEC 19.4")]
    [InlineData("## 19.4. Excluded syntax", "SPEC 19.4")] // As SPEC writes it.
    [InlineData("19.4. excluded syntax", "SPEC 19.4")]
    [InlineData("## 4. Functions and control flow", "GUIDE 4")]
    [InlineData("# Appendix F. Grammar", "SPEC F")]
    [InlineData("# Kimigayo Coding Guide", "GUIDE")]
    [InlineData("9.4 Excluded syntax", "near SPEC 19.4")]
    [InlineData("## 2.5. Excluded syntax", "chapters")]
    [InlineData("section 7.5", "SPEC 7.5")]
    [InlineData("Chapter 15", "SPEC 15")]
    [InlineData("7.12", "near SPEC 7.1, SPEC 7.2, SPEC 7.3, SPEC 7.4, SPEC 7.5, SPEC 7.6, SPEC 7.7")]
    [InlineData("7.5.3.1", "near SPEC 7.5")]
    [InlineData("GUIDE 99", "GUIDE's")]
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
        Assert.Equal(expected switch { "chapters" => "near " + chapters, "GUIDE's" => "near " + string.Join(", ", Chapters), _ => expected }, found?.Name ?? "near " + string.Join(", ", near.Select(static x => x.Name)));
        Assert.Equal(found is null, near.Count != 0);
    }

    // What a client is told of what is not there: SPEC refers to these three alone outside itself, and both texts to these documents.
    [Fact]
    public void WhatSpecRefersToIsThereOrIsImpls()
    {
        var names = Guide.Sections.Select(static x => x.Name).ToHashSet();
        var missing = Guide.Sections.SelectMany(static x => x.Lines).SelectMany(static x => Regex.Matches(x, @"§((?:\d+|[A-Z])(?:\.\d+)*)").Select(static y => y.Groups[1].Value)).Where(x => !names.Contains("SPEC " + x)).ToArray();
        Assert.InRange(missing.Length, 20, 200);
        Assert.All(missing, static x => Assert.Contains(x.Split('.')[0], (string[])["20", "21", "A"]));
        Assert.Equal(["GUIDE", .. Chapters, .. Guide.Sections.Where(static x => x.Level == 1).Skip(1).Select(static x => x.Name)], Guide.Contents.Select(static x => x.Name));

        string[] texts = [DiagnosticCorpus.RepositoryPath("docs", "GUIDE.md"), .. Directory.GetFiles(DiagnosticCorpus.RepositoryPath("docs", "spec"), "*.md", SearchOption.AllDirectories)];
        var others = texts.SelectMany(static x => Link.Matches(Repository.ReadText(x))).Select(static x => x.Value.Contains("/impl/", StringComparison.Ordinal) ? "IMPL" : Regex.Match(x.Value, @"([\w-]+)\.md").Groups[1].Value).Where(x => x.Length != 0 && !Array.Exists(texts, y => Path.GetFileNameWithoutExtension(y) == x));
        Assert.Equal(["IMPL", "LIBRARY", "SPEC", "STATUS", "STYLE"], others.Distinct().Order(StringComparer.Ordinal));
    }

    // A text of many blanks has its answer at once: without the rule that they are taken whole, this test does not end.
    [Fact]
    public void ManyBlanksAreTakenWhole()
    {
        var blanks = new string(' ', 4000);
        Assert.Null(Guide.Find(blanks + "if let").Found);
        Assert.Null(Guide.Find($"GUIDE{blanks}if let").Found);
        Assert.Equal("GUIDE 4", Guide.Find($"{blanks}GUIDE{blanks}4{blanks}.{blanks}").Found!.Name);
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

    // Each line that a tool's description has of the language, in a whole program (§): as it says that it is written the program has no record, and as it says that it
    // is not, the code that the line was chosen for. What line 4 says of a return and of a call stands in its program, too.
    [Theory]
    [InlineData(1, "1*ExpectedSyntax_Kd", "func add(n: i32) => Console.writeLine(\"\\(n)\")\n\npublic func main()\n    let n = 1\n    §\n")]
    [InlineData(2, "1*UnresolvedBinding_Kd", "public func main()\n    §\n")]
    [InlineData(3, "1*UnresolvedBinding_Kd", Cart + "public func main()\n    §\n    Console.writeLine(\"\\(cart.total)\")\n")]
    [InlineData(4, "1*TransferRequired_Kd", "struct Item\n    public let name: string\n    public init(name: string)\n        §\n\nfunc keep(name: string) -> string\n    let text = \"the \\(name)\"\n    return text@move\n\npublic func main()\n    let name = \"pen\"\n    let item = Item.init(keep(name@move))\n")]
    [InlineData(5, "1*ExclusiveBorrowRequired_Kd", Cart + "func fill(cart: uniq/Cart) => cart.total += 1\n\npublic func main()\n    var cart = Cart.init(3)\n    §\n")]
    [InlineData(6, "1*ExpectedSyntax_Kd 1*UnresolvedBinding_Kd", Use + "func read(n: i32) -> Result<i32, string>\n    if n < 0 => return .Err(\"below zero\")\n    return .Ok(n)\n\npublic func main()\n    match read(1)\n        §\n        .Err(_) => ()\n")]
    [InlineData(7, "2*ExpectedSyntax_Kd", Use + "public func main()\n    let found: i32? = .Some(1)\n    §\n", Use + "public func main()\n    let found: i32? = .Some(1)\n    § => use(n)\n")]
    [InlineData(8, "1*UnresolvedBinding_Kd", "func half(n: i32) -> i32?\n    if n % 2 == 0 => return .Some(n / 2)\n    §\n\npublic func main()\n    _ = half(3)\n")]
    [InlineData(9, "1*ExpectedSyntax_Kd", "public func main()\n    let a = false\n    let b = true\n    let c = false\n    if § => Console.writeLine(\"yes\")\n")]
    [InlineData(10, "1*ExpectedSyntax_Kd", "public func main()\n    let n = 1\n    let all = 2\n    Console.writeLine(§)\n")]
    [InlineData(11, "1*MissingStartupBody_Kd", "§\n    Console.writeLine(\"Hello\")\n")]
    [InlineData(12, "1*TypeMismatch_Kd", "public func main()\n    let names = [\"Ann\"]\n    §\n    Console.writeLine(\"\\(n)\")\n")]
    public void EachLineIsRightAndItsOtherFormIsWrong(int line, string codes, string program, string? other = null)
    {
        var lines = Guide.OftenWrong.Split('\n');
        Assert.Equal(13, lines.Length);
        var pair = Pair.Match(lines[line]);
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(program.Replace("§", pair.Groups[1].Value, StringComparison.Ordinal), "Application"));
        Assert.Equal(codes, DiagnosticCorpus.RecordProfile((other ?? program).Replace("§", pair.Groups[2].Value, StringComparison.Ordinal), "Application"));
    }
}
