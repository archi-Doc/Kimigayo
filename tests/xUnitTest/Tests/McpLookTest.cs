// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.5: the tool `look`, as an AI client uses it: what a project declares and its text, read alone, on a state that it can name. What an entry says of its declaration is
// OutlineTest's.
public sealed partial class McpLookTest : IDisposable
{
    private const string Box = """
        public contract Describe
            func describe(self) -> string

        /// One value, shared by its readers.
        /// It gives it back as it was.
        public struct Box<T is Copy>
            // A reader gets a copy.
            public var value: T
                private set
            public init(value: T)
                self.value = value
            Self is Describe when T is Describe
                /// What the value says of itself.
                public func describe(self: ref/Self) -> string => self.value.describe()
            func reset(self: uniq/Self, value: T)
                self.value = value

        """;

    private const string Paths = """
        #if linux
        func home() -> string => "/home"

        func join(a: string, b) -> string
            "\(a)/\(b)"

        #if widnows
        /// Where a program may leave a file.
        func temp() -> string => "C:/temp"

        """;

    private const string Start = """
        alias Kimi.Console

        let n = 3
        Console.writeLine("\(n)")

        """;

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-look-" + Guid.NewGuid().ToString("N"));

    public McpLookTest()
    {
        this.Write("Shop/Shop.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"tests/BoxTest.kimi\"}");
        this.Write("Shop/Box.kimi", "// Of boxes.\n");
        this.Write("Shop/Notes.kimi", "// Nothing yet.\n");
        File.WriteAllBytes(this.At("Shop/Old.kimi"), [.. "func f() => \""u8, 0xFF, .. "\"\n"u8]);
        this.Write("Shop/tests/BoxTest.kimi", "#Test\nfunc readsItsValue()\n    $expect(Box<i32>.init(3).value == 3)\n");
    }

    // The other questions, and what each is answered from its list on.
    public static TheoryData<string, string> Questions { get; } = new()
    {
        {
            """{"place":{"declaration":"Box"}}""",
            """
            OUTLINE (5) of Box: itself and what is declared in it. What a type has from its Contracts and its base is not listed.
            Box.kimi:4-16 "declaration":"Box"
              /// One value, shared by its readers. (1 more line)
              public struct Box<T is Copy>
                  Self is Describe when T is Describe
            Box.kimi:8-9 "declaration":"Box.value"
              public var value: T
                  private set
            Box.kimi:10-11 "declaration":"Box.init"
              public init(value: T)
            Box.kimi:13-14 "declaration":"Box.describe", under Self is Describe when T is Describe
              /// What the value says of itself.
              public func describe(self: ref/Self) -> string
            Box.kimi:15-16 "declaration":"Box.reset", private
              func reset(self: uniq/Self, value: T)

            """
        },
        {
            """{"name":"Tax"}""",
            """
            OUTLINE, Names that contain Tax: none of the 8 declarations that could be read in the 4 sources of the project, excluded ones included. Capital and small letters are different. Local variables and parameters have no entry; MODULES has those of the library and the dependencies. 1 source could not be read whole, so a declaration may be missing. Old.kimi: no text that could be read.

            MODULES (1), how many declarations with such a Name your code can use of each:
            Kimi: none.

            """
        },
        {
            """{"name":"value","place":{"document":"Box.kimi"},"detail":"minimal"}""",
            """
            OUTLINE, Names that contain value: 1 of the 7 declarations that could be read in Box.kimi, excluded ones included. Comments are not shown. Capital and small letters are different. Local variables and parameters have no entry; nothing else was searched.
            Box.kimi:8-9 "declaration":"Box.value"
              public var value: T
                  private set

            """
        },
        {
            """{"place":{"document":"Paths.kimi"}}""",
            """
            OUTLINE (3) of Paths.kimi. Statements and variables at the root, and aliases without a Name, are not listed: ask for the text. 1 source could not be read whole, so a declaration may be missing. Paths.kimi: a syntax error.
            Paths.kimi:1-2 "declaration":"home", document-local, EXCLUDED by #if linux, line 1
              func home() -> string
            Paths.kimi:4-5 "declaration":"join", document-local; its header has a syntax error, so what is shown of it is a guess
              func join(a: string, b) -> string
            Paths.kimi:7-9 "declaration":"temp", document-local, EXCLUDED by #if widnows, line 7, whose condition has an error, which try shows
              /// Where a program may leave a file.
              func temp() -> string

            """
        },
        {
            """{"place":{"document":"Paths.kimi"},"want":"text"}""",
            """
            TEXT (9) of Paths.kimi, by lines. EXCLUDED: 2 by #if linux, line 1; 8-9 by #if widnows, line 7, whose condition has an error, which try shows.
            1 | #if linux
            2 | func home() -> string => "/home"
            3 |
            4 | func join(a: string, b) -> string
            5 |     "\(a)/\(b)"
            6 |
            7 | #if widnows
            8 | /// Where a program may leave a file.
            9 | func temp() -> string => "C:/temp"

            """
        },
        {
            """{"place":{"declaration":"Box.describe"}}""",
            """
            TEXT (2) of Box.describe in Box.kimi, by lines.
            13 |         /// What the value says of itself.
            14 |         public func describe(self: ref/Self) -> string => self.value.describe()

            """
        },
        {
            """{"place":{"declaration":"Box.reset","part":"body","quote":"value = v"}}""",
            """
            TEXT (1) of the lines of the quotation in the body of Box.reset in Box.kimi, by lines.
            16 |         self.value = value

            """
        },
        {
            """{"name":"readsIt"}""",
            """
            OUTLINE, Names that contain readsIt: 1 of the 8 declarations that could be read in the 4 sources of the project, excluded ones included. Capital and small letters are different. Local variables and parameters have no entry; MODULES has those of the library and the dependencies. 1 source could not be read whole, so a declaration may be missing. Old.kimi: no text that could be read.
            tests/BoxTest.kimi:1-3 "declaration":"readsItsValue", for tests alone, document-local
              #Test
              func readsItsValue()

            MODULES (1), how many declarations with such a Name your code can use of each:
            Kimi: none.

            """
        },
        {
            """{"name":"value","place":{"declaration":"Box.reset"}}""",
            "OUTLINE, Names that contain value: none of the 1 declaration that could be read in Box.reset in Box.kimi, excluded ones included. Capital and small letters are different. Local variables and parameters have no entry; nothing else was searched.\n"
        },
        {
            """{"name":"Box.reset","place":{"document":"Box.kimi"}}""",
            "OUTLINE, Names that contain Box.reset: none of the 7 declarations that could be read in Box.kimi, excluded ones included. Capital and small letters are different. A Name is looked for alone: send the whole as declaration in \"place\". Local variables and parameters have no entry; nothing else was searched.\n"
        },
        {
            """{"place":{"declaration":"Box.describe"},"want":"outline"}""",
            """
            OUTLINE (1) of Box.describe: itself and what is declared in it. What a type has from its Contracts and its base is not listed.
            Box.kimi:13-14 "declaration":"Box.describe", under Self is Describe when T is Describe
              /// What the value says of itself.
              public func describe(self: ref/Self) -> string

            """
        },
        { """{"place":{"document":"Start.kimi"}}""", "OUTLINE of Start.kimi: no declaration stands there. Statements and variables at the root, and aliases without a Name, are not listed: ask for the text.\n" },
        { """{"place":{"document":"Empty.kimi"},"want":"text"}""", "TEXT of Empty.kimi: it is empty.\n" },
    };

    public void Dispose() => Directory.Delete(this.directory, true);

    // The whole text of the first question, as an AI reads it, behind a change of a file that it was told of.
    [Fact]
    public async Task AProjectReadsSo()
    {
        await using var client = new McpTestClient(this.directory);
        await client.LookAsync(new { project = "Shop" });
        this.Write("Shop/Box.kimi", Box);
        var (json, text) = await client.LookAsync(new { project = "Shop" });
        Assert.Equal(
            """
            NOT CHECKED: read from the text alone, so nothing here says that the code is valid.
            Answer 2. State #: the files on the disk now. No editor was found.
            Project C:/work/Shop/Shop.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/Shop.

            CHANGED (1) on the disk since you were last told of each:
            Box.kimi: changed

            OUTLINE (7, sources included) of the project: its sources, each with its outermost declarations. What its modules (1) declare is not listed: Kimi, the library. Ask for each as {"place":{"module":"Kimi"}}. Statements and variables at the root, and aliases without a Name, are not listed: ask for the text.
            Box.kimi: 2 declarations
            Box.kimi:1-2 "declaration":"Describe", 1 declaration inside
              public contract Describe
            Box.kimi:4-16 "declaration":"Box", 4 declarations inside
              /// One value, shared by its readers. (1 more line)
              public struct Box<T is Copy>
                  Self is Describe when T is Describe
            Notes.kimi: no declarations
            Old.kimi: not read: it is no UTF-8 text
            tests/BoxTest.kimi, for tests alone: 1 declaration
            tests/BoxTest.kimi:1-3 "declaration":"readsItsValue", for tests alone, document-local
              #Test
              func readsItsValue()

            """.ReplaceLineEndings("\n"),
            this.Neutral(text));
        Assert.Equal(
            """{"count":7,"items":[{"file":"Box.kimi","declarations":2},{"file":"Box.kimi","line":1,"endLine":2,"declaration":"Describe","inside":1,"signature":"public contract Describe"},{"file":"Box.kimi","line":4,"endLine":16,"declaration":"Box","inside":4,"comment":"One value, shared by its readers.","commentLinesLeftOut":1,"signature":"public struct Box\u003CT is Copy\u003E","clauses":["Self is Describe when T is Describe"]},{"file":"Notes.kimi","declarations":0},{"file":"Old.kimi","unread":"NotUtf8"},{"file":"tests/BoxTest.kimi","declarations":1,"forTests":true},{"file":"tests/BoxTest.kimi","forTests":true,"line":1,"endLine":3,"declaration":"readsItsValue","access":"document-local","attributes":["#Test"],"signature":"func readsItsValue()"}]}"""
                .Replace("\\u003C", "<", StringComparison.Ordinal).Replace("\\u003E", ">", StringComparison.Ordinal),
            json.GetProperty("outline").GetRawText());
        Assert.False(json.GetProperty("checked").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(Questions))]
    public async Task AQuestionIsAnsweredSo(string asked, string expected)
    {
        this.Write("Shop/Box.kimi", Box);
        foreach (var (name, text) in new[] { ("Paths.kimi", Paths), ("Empty.kimi", string.Empty), ("Start.kimi", Start) })
        {
            if (asked.Contains(name, StringComparison.Ordinal))
            {
                this.Write("Shop/" + name, text);
            }
        }

        await using var client = new McpTestClient(this.At("Shop"));
        var (_, answer) = await client.LookAsync(JsonElement.Parse(asked));
        Assert.Equal(expected.ReplaceLineEndings("\n"), Below(answer));
    }

    // What the parser leaves without an entry, behind an #else and behind a Property on one line, is an Error, so each answer says that something may be missing.
    [Theory]
    [InlineData("#if windows\n    func f() => 1\n#else\n    func lost() => 2\n")]
    [InlineData("struct S<T>\n    let a: T let lost: T\n")]
    public async Task WhatHasNoEntryMayBeMissing(string source)
    {
        this.Write("Shop/Box.kimi", source);
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, text) = await client.LookAsync(new { name = "lost" });
        Assert.Equal(0, json.GetProperty("outline").GetProperty("count").GetInt32());
        Assert.Contains(", so a declaration may be missing. Box.kimi: ", text, StringComparison.Ordinal);
        foreach (var (asked, said) in new (object, string)[] { (new { }, "\nBox.kimi: 1 declaration. It has syntax errors, so a declaration may be missing\n"), (new { place = new { document = "Box.kimi" } }, " ask for the text. 1 source could not be read whole, so a declaration may be missing. Box.kimi: "), (new { name = "lost", place = new { document = "Box.kimi" } }, "none of the ") })
        {
            (json, text) = await client.LookAsync(asked);
            Assert.DoesNotContain("lost()", text, StringComparison.Ordinal);
            Assert.Contains(said, text, StringComparison.Ordinal);
            Assert.Contains("a declaration may be missing", text, StringComparison.Ordinal);
        }
    }

    // A member in a conditional block, in the data.
    [Fact]
    public async Task AMemberUnderAPremiseSaysIt()
    {
        this.Write("Shop/Box.kimi", Box);
        await using var client = new McpTestClient(this.directory);
        var (json, _) = await client.LookAsync(new { project = "Shop", place = new { declaration = "Box" } });
        Assert.Equal(
            """{"file":"Box.kimi","line":13,"endLine":14,"declaration":"Box.describe","premise":"Self is Describe when T is Describe","comment":"What the value says of itself.","signature":"public func describe(self: ref/Self) -> string"}""",
            json.GetProperty("outline").GetProperty("items")[3].GetRawText());
    }

    // A text that is cut: the first part says what is not in it, and each next request, sent as it is, gives the next lines of the same state, whatever was written since.
    [Fact]
    public async Task ACutTextGoesOnInTheSameState()
    {
        string[] lines = [.. Enumerable.Range(1, 1260).Select(static i => i is 29 ? "#if debug" : i is 30 ? "func hidden()" : i is > 30 and < 42 ? $"    step({i})" : i is 1250 ? "#if debug" : i is 1251 ? "func late() => ()" : $"// The accounts of shop number {i}, \"written\" by hand.")];
        this.Write("Shop/Big.kimi", string.Join('\n', lines));
        await using var client = new McpTestClient(this.directory);
        var (json, text) = await client.LookAsync(new { project = "Shop", place = new { document = "Big.kimi" }, want = "text" });
        var shown = json.GetProperty("text").GetProperty("items").GetArrayLength();
        Assert.Equal(
            $$"""
            PART of an answer, cut at 20,000 characters. Here: TEXT (1 to {{shown}} of 1260). Not here: TEXT ({{shown + 1}} to 1260 of 1260).
            For the rest call look with {"project":"C:/work/Shop/Shop.kimiproj","target":"x86_64-pc-windows-msvc","debug":false,"at":"#","place":{"document":"Big.kimi"},"want":"text","start":"text:{{shown + 1}}"}

            NOT CHECKED: read from the text alone, so nothing here says that the code is valid.
            Answer 1. State #: the files on the disk now. No editor was found.
            Project C:/work/Shop/Shop.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/Shop.

            CHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.

            TEXT (1260) of Big.kimi, by lines. EXCLUDED: 30-41 by #if debug, line 29.
               1 | // The accounts of shop number 1, "written" by hand.
               2 |
            """.ReplaceLineEndings("\n"),
            this.Neutral(text[..text.IndexOf(" // The accounts of shop number 2,", StringComparison.Ordinal)]));

        this.Write("Shop/Big.kimi", "// Another text.\n");
        var parts = await Parts(client, json);
        Assert.Equal(lines, parts.SelectMany(static x => x.GetProperty("text").GetProperty("items").EnumerateArray().Select(static y => y.GetString()!)));
        Assert.Equal([1, .. parts.Skip(1).Select(static x => x.GetProperty("text").GetProperty("first").GetInt32())], parts.Select(static x => x.GetProperty("line").GetInt32()));
        Assert.Equal(["0:30", $"{parts.Count - 1}:1251"], parts.SelectMany(static (x, i) => x.TryGetProperty("excluded", out var excluded) ? excluded.EnumerateArray().Select(y => $"{i}:{y.GetProperty("line")}") : []));
        Assert.False(parts[^1].GetProperty("state").GetProperty("now").GetBoolean());
    }

    // The answers of all tools are counted together, one that names no place, too, since it looked at the disk; a refused question is none.
    [Fact]
    public async Task ItsAnswersAreCountedWithTheOthers()
    {
        await using var client = new McpTestClient(this.At("Shop"));
        Assert.Contains("\nAnswer 1. State ", (await client.LookAsync(new { })).Text, StringComparison.Ordinal);
        Assert.False((await client.LookAsync(new { project = "No.kimiproj" })).Json.TryGetProperty("answer", out _));
        var (json, text) = await client.LookAsync(new { section = new string('x', 18_500) });
        Assert.Equal(("TooLarge", false), (json.GetProperty("failure").GetString(), json.TryGetProperty("answer", out _))); // Of no state.
        (json, text) = await client.LookAsync(new { place = new { declaration = "Nothing" } });
        Assert.Equal(2, json.GetProperty("answer").GetInt32());
        Assert.Contains("\nNothing is shown. No editor was found.\nAnswer 2.\n", text, StringComparison.Ordinal);
        this.Write("Shop/Long.kimi", $"// {new string('x', 19_900)}\n");
        (json, _) = await client.LookAsync(new { place = new { document = "Long.kimi", quote = new string('x', 19_900) } });
        Assert.Equal(("TooLarge", 3), (json.GetProperty("failure").GetString(), json.GetProperty("answer").GetInt32()));
        Assert.Equal(4, (await client.TryAsync(new { })).Json.GetProperty("answer").GetInt32());
    }

    // Of many sources that could not be read whole the first are named, and the rest is counted.
    [Fact]
    public async Task ManyGapsAreCounted()
    {
        Array.ForEach([.. Enumerable.Range(0, 30)], x => this.Write($"Shop/Gap{x:00}.kimi", "func (\n"));
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, text) = await client.LookAsync(new { name = "nix" });
        var gaps = json.GetProperty("gaps");
        Assert.Equal((31, "Gap00.kimi", 0), (gaps.GetProperty("count").GetInt32(), gaps.GetProperty("items")[0].GetProperty("file").GetString(), gaps.GetProperty("items")[0].GetProperty("unread").GetInt32()));
        Assert.Contains($" 31 sources could not be read whole, so a declaration may be missing. {string.Join("; ", Enumerable.Range(0, 10).Select(static x => $"Gap{x:00}.kimi: a syntax error"))}; and 21 more, which the outline of the project marks.\n", text, StringComparison.Ordinal);
    }

    // 3,000 declarations: the parts of the outline, of a Name and of every level hold each entry once, in the order of the text.
    [Theory]
    [InlineData("""{"place":{"document":"Many.kimi"}}""", 3000)]
    [InlineData("""{"name":"f"}""", 2250)]
    [InlineData("""{"detail":"full"}""", 3006)]
    public async Task ACutOutlineHoldsEachEntryOnce(string asked, int count)
    {
        this.Write("Shop/Many.kimi", string.Concat(Enumerable.Range(0, 750).Select(static i => $"/// Group {i}.\ngroup p{i}\n    func fa() => {i}\n    func fb(a: i32,\n        b: i32) => ()\n    let fc: i32 = {i}\n")) + "func (\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var (first, _) = await client.LookAsync(JsonElement.Parse(asked));
        var parts = await Parts(client, first);
        Assert.InRange(parts.Count, 10, 40);
        Assert.All(parts, x => Assert.Equal(count, x.GetProperty("outline").GetProperty("count").GetInt32()));
        var items = parts.SelectMany(static x => x.GetProperty("outline").GetProperty("items").EnumerateArray()).ToArray();
        Assert.Equal(count, items.Length);
        Assert.Equal(count, items.Select(static x => x.GetRawText()).Distinct().Count());
        var many = items.Where(static x => x.GetProperty("file").GetString() == "Many.kimi" && x.TryGetProperty("line", out _)).ToArray();
        Assert.Equal(asked.Contains("name", StringComparison.Ordinal) ? 2250 : 3000, many.Length);
        Assert.Equal(many.Select(static x => x.GetProperty("line").GetInt32()).Order(), many.Select(static x => x.GetProperty("line").GetInt32()));
    }

    // One entry that is as long as an entry can be fits, in both forms: a comment, a signature and clauses at their bounds, of letters that JSON and the text write longer.
    [Fact]
    public async Task TheLongestEntryFits()
    {
        var comment = string.Concat(Enumerable.Repeat("/// \"\\\t\\\" \"\\\" \"\\\" \"\\\" \"\\\"\n", 1000));
        var table = string.Concat(Enumerable.Repeat("        \"\\\\\", \"\\\\\",\n", 1000));
        this.Write("Shop/Long.kimi", $"{comment}group G\n    let table: [2000 of string] = [\n{table}    ]\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, _) = await client.LookAsync(new { place = new { document = "Long.kimi" }, detail = "full" });
        var (group, entry) = (await Parts(client, json)).SelectMany(static x => x.GetProperty("outline").GetProperty("items").EnumerateArray()).ToArray() is [var one, var other] ? (one, other) : default;
        Assert.Equal(1000, group.GetProperty("comment").GetString()!.Split('\n').Length + group.GetProperty("commentLinesLeftOut").GetInt32());
        Assert.Equal(1002, entry.GetProperty("signature").GetString()!.Split('\n').Length + entry.GetProperty("signatureLinesLeftOut").GetInt32());
    }

    // What is asked in a wrong way is refused by its argument, and what can be asked in its place is said.
    [Theory]
    [InlineData("""{"want":"nix"}""", "BadArgument", "want", "one of outline, text, guide")]
    [InlineData("""{"place":{"module":"Nix"}}""", "BadArgument", "place", "no module \"Nix\"; it has Kimi.")]
    [InlineData("""{"place":{"module":"Kimi","declaration":"Array"}}""", "BadArgument", "place", "{\"declaration\":\"Kimi.Array\"}")]
    [InlineData("""{"place":{"module":"Kimi"},"want":"text"}""", "BadArgument", "want", "\"place\"")]
    [InlineData("""{"place":{}}""", "BadArgument", "place", "without \"place\" the whole project is looked at")]
    [InlineData("""{"place":{"document":"Box.kimi","part":"body"}}""", "BadArgument", "place", "\"declaration\"")]
    [InlineData("""{"place":{"declaration":"Box","part":"end"}}""", "BadArgument", "place", "one of whole, signature, body")]
    [InlineData("""{"place":{"quote":"Box"}}""", "BadArgument", "place", "\"document\"")]
    [InlineData("""{"place":{"declaration":"Box","quote":""}}""", "BadArgument", "place", "\"quote\"")]
    [InlineData("""{"place":{"document":"Box.kimi","quote":"value"},"want":"outline"}""", "BadArgument", "want", "text")]
    [InlineData("""{"place":{"declaration":"Box","part":"body"},"want":"outline"}""", "BadArgument", "want", "text")]
    [InlineData("""{"place":{"documents":"Box.kimi"}}""", "UnknownArgument", "place", "\"documents\"; it has document, declaration, part, quote and module.")]
    [InlineData("""{"want":"text"}""", "BadArgument", "want", "\"place\"")]
    [InlineData("""{"name":""}""", "BadArgument", "name", "name")]
    [InlineData("""{"name":"x","want":"text"}""", "BadArgument", "want", "\"place\"")]
    [InlineData("""{"name":"x","want":"text","place":{"declaration":"Box"}}""", "BadArgument", "name", "leave out \"want\"")]
    [InlineData("""{"detail":"all"}""", "BadArgument", "detail", "one of minimal, normal, full")]
    [InlineData("""{"start":"outline:3"}""", "BadArgument", "start", "\"at\"")]
    [InlineData("""{"at":"#","start":"files:1"}""", "StartPastTheEnd", "start", "files")]
    [InlineData("""{"at":"#","start":"outline:0"}""", "BadArgument", "start", "a place that an answer showed, such as")]
    [InlineData("""{"at":"#","start":"outline:8"}""", "StartPastTheEnd", "start", "outline")]
    [InlineData("""{"at":"#","start":"text:1"}""", "StartPastTheEnd", "start", "text")]
    [InlineData("""{"target":"nix"}""", "UnknownTarget", "target", "nix")]
    [InlineData("""{"projects":"Shop"}""", "UnknownArgument", "projects", "project, target, debug, at, place, want, name, detail, section and start")]
    [InlineData("""{"want":"guide","name":"x"}""", "BadArgument", "name", "without \"place\", \"name\" and \"detail\"")]
    [InlineData("""{"want":"guide","detail":"full","place":{"declaration":"Box"}}""", "BadArgument", "place", "of no project")]
    [InlineData("""{"want":"guide","detail":"full"}""", "BadArgument", "detail", "of no project")]
    [InlineData("""{"section":"7.5","want":"outline"}""", "BadArgument", "section", "\"section\" goes with \"want\":\"guide\"")]
    [InlineData("""{"section":"7.5","place":{"declaration":"Box"}}""", "BadArgument", "place", "of no project")]
    [InlineData("""{"want":"guide","start":"outline:1"}""", "StartPastTheEnd", "start", "outline")]
    [InlineData("""{"want":"guide","start":"sections:99"}""", "StartPastTheEnd", "start", "§ entries")]
    [InlineData("""{"want":"tests","place":{"declaration":"Box"}}""", "BadArgument", "place", "The list of tests is of the whole project: narrow it with \"name\".")]
    [InlineData("""{"want":"tests","detail":"full"}""", "BadArgument", "detail", "of the whole project")]
    [InlineData("""{"want":"tests","section":"7.5","name":"x"}""", "BadArgument", "section", "of the whole project")]
    [InlineData("""{"want":"tests","start":"tests:2"}""", "BadArgument", "start", "\"at\"")]
    [InlineData("""{"want":"tests","at":"#","start":"outline:1"}""", "StartPastTheEnd", "start", "outline")]
    [InlineData("""{"at":"#","start":"tests:1"}""", "StartPastTheEnd", "start", "tests")]
    public async Task AWrongQuestionIsRefused(string asked, string reason, string argument, string said)
    {
        this.Write("Shop/Box.kimi", Box);
        await using var client = new McpTestClient(this.At("Shop"));
        var number = (await client.LookAsync()).Json.GetProperty("state").GetProperty("number").GetString()!;
        var (json, text) = await client.LookAsync(JsonElement.Parse(asked.Replace("#", number, StringComparison.Ordinal)));
        Assert.Equal(("InvalidRequest", reason, argument), (json.GetProperty("failure").GetString(), json.GetProperty("reason").GetString(), json.GetProperty("argument").GetString()));
        Assert.Contains(said.Replace("§", $"{Guide.Contents.Count}", StringComparison.Ordinal), json.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("Nothing is shown.", text, StringComparison.Ordinal);
    }

    // A place that is none says why, by an edit's reasons and lists, and in words that speak of no edit.
    [Theory]
    [InlineData("""{"declaration":"Box.nix"}""", "NoDeclaration", "No declaration Box.nix could be read in the 5 sources of Shop.kimiproj. That does not say that there is none: 1 source could not be read whole. A name begins at the outermost declaration, as in Group.Type.member. Similar names were not searched: call look with {\"name\":\"nix\"} to find Names in the project, the library and the dependencies.")]
    [InlineData("""{"document":"Twice.kimi","declaration":"Twice<A, B>.add(Array<i32>, Twice.T)"}""", "NoDeclaration", "Similar names were not searched: call look with {\"name\":\"add\"} to find Names in the project, the library and the dependencies.")]
    [InlineData("""{"declaration":"Box.nix<Array<i32>>"}""", "NoDeclaration", "call look with {\"name\":\"nix\"} to find")]
    [InlineData("""{"declaration":"sort<F is Callable<(ref/T) -> i32>>"}""", "NoDeclaration", "call look with {\"name\":\"sort\"} to find")]
    [InlineData("""{"declaration":"Twice"}""", "SeveralDeclarations", "Twice")]
    [InlineData("""{"declaration":"Describe.describe","part":"body"}""", "PartNotThere", "does not have this part: \"body\" needs a body. Its \"whole\" and \"signature\" can be used; else ask for the text of its document: {\"want\":\"text\",\"place\":{\"document\":\"Box.kimi\"}}.")]
    [InlineData("""{"declaration":"ends"}""", "EndUnsure", "may be part of it or not. Ask for the text of its document: {\"want\":\"text\",\"place\":{\"document\":\"Ends.kimi\"}}.")]
    [InlineData("""{"declaration":"shares"}""", "StartShared", "no whole lines of its own. Its \"signature\" and \"body\" can be used; else ask for the text of its document: {\"want\":\"text\",\"place\":{\"document\":\"Shares.kimi\"}}.")]
    [InlineData("""{"document":"Box.kimi","quote":"self.value = value"}""", "SeveralPlaces", "2 times")]
    [InlineData("""{"document":"Box.kimi","quote":"nix"}""", "NoPlace", "Box.kimi")]
    [InlineData("""{"document":"Nix.kimi"}""", "NotThere", "Nix.kimi is not there.")]
    [InlineData("""{"document":"Old.kimi"}""", "NotUtf8", "Old.kimi is no UTF-8 text in this state, so nothing of it can be shown.")]
    [InlineData("""{"document":"Shop.kimiproj"}""", "ProjectOrLockFile", "Shop.kimiproj is no source of the project or of a module that it can name, and only these are shown.")]
    [InlineData("""{"document":"readme.md"}""", "NoSource", "readme.md")]
    [InlineData("""{"document":"../Other/a.kimi"}""", "OutsideTheProject", "/Other/a.kimi is no source of the project or of a module that it can name, and only these are shown.")]
    [InlineData("""{"declaration":"Array.length"}""", "GivenByTheLanguage", "No text declares Kimi.Array.length: the language gives it, as length: isize.")]
    [InlineData("""{"declaration":"Array.push"}""", "NoDeclaration", "No declaration Kimi.Array.push stands in the 24 sources of Kimi.")]
    [InlineData("""{"declaration":"Kimi"}""", "NoDeclaration", "Kimi is a module: call look with {\"place\":{\"module\":\"Kimi\"}} for what it declares.")]
    [InlineData("""{"declaration":"Kimi.Array.nix"}""", "NoDeclaration", " in the 24 sources of Kimi. A name begins at the outermost declaration, as in Group.Type.member. Similar names were not searched: call look with {\"name\":\"nix\",\"place\":{\"module\":\"Kimi\"}} to find Names in Kimi.")]
    [InlineData("""{"document":"compiler://Kimi/0.0.1/Array.kimi"}""", "NotThere", "compiler://Kimi/0.0.1/Array.kimi is not there.")]
    public async Task APlaceThatIsNoneSaysWhy(string place, string reason, string said)
    {
        this.Write("Shop/Box.kimi", Box);
        this.Write("Shop/Twice.kimi", "struct Twice<T>\nstruct Twice<A, B>\n");
        this.Write("Other/a.kimi", string.Empty);
        if (reason is "EndUnsure" or "StartShared")
        {
            this.Write(reason == "EndUnsure" ? "Shop/Ends.kimi" : "Shop/Shares.kimi", reason == "EndUnsure" ? "func ends() => 1;\n" : "/* c */ func shares() => 1\n");
        }

        await using var client = new McpTestClient(this.At("Shop"));
        var (json, text) = await client.LookAsync(new { place = JsonElement.Parse(place) });
        Assert.Equal(("PlaceNotDecided", "place"), (json.GetProperty("failure").GetString(), json.GetProperty("argument").GetString()));
        var why = json.GetProperty("place");
        Assert.Equal(reason, why.GetProperty("reason").GetString());
        Assert.Contains(said, why.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.DoesNotMatch("(?i)\\bedit(?!or )|whole files|[Nn]ew file|insert|uote the text", text);
        Assert.Equal(reason switch { "PartNotThere" => ["whole", "signature"], "StartShared" => ["signature", "body"], _ => [] }, why.TryGetProperty("parts", out var parts) ? parts.EnumerateArray().Select(static x => x.GetString()) : []);
        if (Regex.Match(why.GetProperty("message").GetString()!, "\\{\"want\".*\\}") is { Success: true } request)
        {
            Assert.Equal(why.GetProperty("file").GetString(), (await client.LookAsync(JsonElement.Parse(request.Value))).Json.GetProperty("place").GetProperty("document").GetString());
        }

        if (reason == "SeveralDeclarations")
        {
            // Each name that is offered means one.
            foreach (var one in why.GetProperty("places").GetProperty("items").EnumerateArray())
            {
                var (shown, _) = await client.LookAsync(new { place = new { declaration = one.GetProperty("declaration").GetString() }, want = "text" });
                Assert.Equal(one.GetProperty("at").GetProperty("line").GetInt32(), shown.GetProperty("line").GetInt32());
            }
        }
    }

    // A source outside the project's folder can be looked at, though no edit may change it; a lone source is its project's only one.
    [Fact]
    public async Task ASourceElsewhereIsShown()
    {
        this.Write("Shop/Shop.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"../Far/Far.kimi\"}");
        this.Write("Far/Far.kimi", "#Test\nfunc far() => ()\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, text) = await client.LookAsync(new { place = new { document = "../Far/Far.kimi" } });
        Assert.Equal(this.At("Far/Far.kimi").Replace('\\', '/'), json.GetProperty("place").GetProperty("document").GetString());
        Assert.Contains(", for tests alone", text, StringComparison.Ordinal);
        (json, _) = await client.LookAsync(new { place = new { declaration = "far" } });
        Assert.Equal(2, json.GetProperty("text").GetProperty("count").GetInt32());

        (json, _) = await client.LookAsync(new { project = "../Far/Far.kimi" });
        Assert.Equal(["Far.kimi", "Far.kimi"], json.GetProperty("outline").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()));
        (json, _) = await client.LookAsync(new { project = "../Far/Far.kimi", place = new { document = "Other.kimi" } });
        Assert.Equal("SecondFileOfALoneSource", json.GetProperty("place").GetProperty("reason").GetString());
    }

    // What the library, a dependency and one of the tests alone offer, each by the words that tell it from the project: what is found in them, what is not listed, and whose it is.
    [Fact]
    public async Task AModuleIsToldAsItsUserSeesIt()
    {
        const string library = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} ";
        this.Write("Shop/Shop.kimiproj", library + "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}} TestDependencies={Aid={PackageId=\"aid\" PackageVersion=\"1\" Project=\"../Aid/Aid.kimiproj\"}}");
        this.Write("Shop/Lib.kimi", "group Lib\n    func own() => 1\n");
        this.Write("Lib/Lib.kimiproj", library + "PackageId=\"lib\" PackageVersion=\"1\"");
        this.Write("Lib/lib.kimi", "func far() => 1\npublic struct Pair\n    let swapRemoved: i32 = 1\n    public init() => ()\ngroup Inner\n    public func helper() => 1\n");
        await using var client = new McpTestClient(this.At("Shop"));
        Assert.Equal(1, (await client.LookAsync(new { place = new { declaration = "Lib.own" } })).Json.GetProperty("text").GetProperty("count").GetInt32());
        Assert.Equal("ModuleNotRead", (await client.LookAsync(new { place = new { declaration = "Aid.far" } })).Json.GetProperty("place").GetProperty("reason").GetString());

        this.Write("Aid/Aid.kimiproj", library + "PackageId=\"aid\" PackageVersion=\"1\"");
        this.Write("Aid/aid.kimi", "public group Help\n    public func swapRemoveAll() => 1\nfunc (\n");
        Assert.Contains(": Kimi, the library; Lib; Aid, for tests alone. Ask for each as {\"place\":{\"module\":\"Kimi\"}}.", (await client.LookAsync()).Text, StringComparison.Ordinal);
        var (json, text) = await client.LookAsync(new { name = "swapRemove" });
        Assert.Contains("\n\nMODULES (3), how many declarations with such a Name your code can use of each:\nKimi: 1. Call look with {", text, StringComparison.Ordinal);
        Assert.Contains("\nAid, for tests alone: 1, but 1 source of it could not be read whole. Call look with {", text, StringComparison.Ordinal);
        Assert.EndsWith("\nLib: none.\n", text, StringComparison.Ordinal);

        // The request that an item gives shows as many as it says.
        foreach (var item in json.GetProperty("modules").GetProperty("items").EnumerateArray().Where(static x => x.TryGetProperty("next", out _)))
        {
            Assert.Equal(item.GetProperty("count").GetInt32(), (await client.LookAsync(item.GetProperty("next"))).Json.GetProperty("outline").GetProperty("count").GetInt32());
        }

        text = (await client.LookAsync(new { place = new { module = "Lib" } })).Text;
        Assert.Contains("OUTLINE (1) of Lib, a dependency: its outermost declarations that your code can use. Not listed: 4 declarations that only the code of this module can use.\n", text, StringComparison.Ordinal);
        Assert.Contains("/Lib/lib.kimi:2-4 \"declaration\":\"Lib.Pair\", 1 declaration inside\n", text, StringComparison.Ordinal);
        text = (await client.LookAsync(new { place = new { module = "Aid" } })).Text;
        Assert.Contains(" of Aid, a dependency, for tests alone: ", text, StringComparison.Ordinal);
        Assert.Contains(" 1 source could not be read whole, so a declaration may be missing. ", text, StringComparison.Ordinal);

        // A public member of what is not public is shown by its name, and is not for the project.
        Assert.Contains("/Lib/lib.kimi, by lines. Only the code of its module can use it.\n", (await client.LookAsync(new { place = new { declaration = "Lib.Inner.helper" } })).Text, StringComparison.Ordinal);
        Assert.Contains("OUTLINE (1) of Lib.Inner: itself and what is declared in it. What a type has from its Contracts and its base is not listed. Not listed: 1 declaration that only the code of this module can use. Only the code of its module can use it.\n", (await client.LookAsync(new { place = new { declaration = "Lib.Inner" } })).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Only the code of its module", (await client.LookAsync(new { place = new { declaration = "Lib.Pair" } })).Text, StringComparison.Ordinal);

        // How a Dictionary is made, which has no init: by a literal.
        Assert.Contains("\n  /// A literal makes one: `[\"id\": 5]`; `[:]` needs its Type.\n  public struct Dictionary<", (await client.LookAsync(new { place = new { declaration = "Dictionary" } })).Text, StringComparison.Ordinal);

        // An edit of a module's declaration is refused as one, by its name as by its document.
        foreach (var name in new[] { "Kimi.Array.append", "Lib.Pair" })
        {
            (json, text) = await client.TryAsync(new { @base = json.GetProperty("state").GetProperty("number").GetString(), edits = new[] { new[] { new { declaration = name, @new = string.Empty } } } });
            Assert.Equal("DependencyFile", json.GetProperty("edits").GetProperty("items")[0].GetProperty("reason").GetString());
            Assert.Contains($"(DependencyFile): {name} is of a dependency or of the library, not of Shop.kimiproj, so it is only read here.\n", text, StringComparison.Ordinal);
            (json, _) = await client.LookAsync();
        }

        // The library is asked for without its name, and what the language gives stands at its Type.
        (json, text) = await client.LookAsync(new { place = new { declaration = "Array.append" } });
        Assert.Matches("\nTEXT \\(\\d+\\) of Kimi\\.Array\\.append in compiler://Kimi/0\\.0\\.2/Array\\.kimi, by lines\\. The project has no Array\\.append that could be read: this is the library's\\.\n", text);
        Assert.Equal(("Array.append", "Kimi.Array.append"), (json.GetProperty("asked").GetString(), json.GetProperty("place").GetProperty("declaration").GetString()));
        text = (await client.LookAsync(new { place = new { declaration = "Array" }, detail = "minimal" })).Text;
        Assert.Contains("\n      given by the language: length: isize; isEmpty: bool; indices: ResolvedRange; capacity: isize\ncompiler://Kimi/0.0.2/Array.kimi:", text, StringComparison.Ordinal);
    }

    // Whether it is known what directives exclude is a question of the module that is looked at, and the reason is told with its answer alone (SPEC 19.2).
    [Theory]
    [InlineData("os={Bool=true}", "own={Bool=true}", ",Lib")] // No graph is prepared.
    [InlineData("own={Bool=true}", "os={Bool=true}", "Lib")]
    public async Task WhatAModuleExcludesIsKnownByItself(string own, string other, string unknown)
    {
        const string library = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} ";
        this.Write("Shop/Shop.kimiproj", library + $"CompileTimeSettings={{{own}}} Dependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}}}");
        this.Write("Lib/Lib.kimiproj", library + $"CompileTimeSettings={{{other}}} PackageId=\"lib\" PackageVersion=\"1\"");
        this.Write("Lib/lib.kimi", "#if own\npublic struct Pair\n");
        await using var client = new McpTestClient(this.At("Shop"));
        foreach (var module in new[] { string.Empty, "Kimi", "Lib" })
        {
            var (json, _) = await client.LookAsync(module.Length == 0 ? null : new { place = new { module } });
            Assert.Equal(unknown.Split(',').Contains(module), json.TryGetProperty("excludedNotKnown", out _));
            Assert.Equal(unknown.Split(',').Contains(module), json.TryGetProperty("diagnostics", out var reasons) && reasons.GetProperty("count").GetInt32() != 0);
        }
    }

    // The whole library fits one answer by its outermost declarations, and in parts it holds each that can be used once.
    [Fact]
    public async Task TheLibraryIsToldInOneAnswerAndInParts()
    {
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, text) = await client.LookAsync(new { place = new { module = "Kimi" } });
        Assert.False(json.TryGetProperty("part", out _));
        Assert.Contains(" of Kimi, the library of this compiler: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain(this.directory.Replace('\\', '/'), text[text.IndexOf("OUTLINE", StringComparison.Ordinal)..], StringComparison.OrdinalIgnoreCase);
        var parts = await Parts(client, (await client.LookAsync(new { place = new { module = "Kimi" }, detail = "full" })).Json);
        var items = parts.SelectMany(static x => x.GetProperty("outline").GetProperty("items").EnumerateArray()).ToArray();
        Assert.Equal(parts[0].GetProperty("outline").GetProperty("count").GetInt32(), items.Length);
        Assert.Equal(items.Length, items.Select(static x => x.GetProperty("declaration").GetString()).Distinct().Count());
    }

    // Where no project is, the library is told as a project sees it, with one line in place of all that is of a state, and nothing is remembered of it (the owner's O-1461).
    [Fact]
    public async Task TheLibraryIsToldWhereNoProjectIs()
    {
        Directory.CreateDirectory(this.At("Empty"));
        await using var client = new McpTestClient(this.At("Empty"));
        var (json, text) = await client.LookAsync(new { place = new { module = "Kimi" } });
        var head = $"NOT CHECKED: read from the text alone, so nothing here says that the code is valid.\nThe library of this compiler, as a project for {TargetProfile.Host!.Target} sees it; no project stands in C:/work/Empty itself, and the folders below it were not searched.\n\nOUTLINE (";
        Assert.StartsWith(head, this.Neutral(text), StringComparison.Ordinal);
        Assert.Equal(["checked", "noProjectIn", "target", "place", "outOfReach", "outline"], json.EnumerateObject().Select(static x => x.Name));

        var (known, whole) = await client.LookAsync(new { project = "../Shop", target = TargetProfile.Host.Target, place = new { module = "Kimi" } });
        Assert.Equal(Library(whole), Library(text));
        Assert.Equal(known.GetProperty("outline").GetRawText(), json.GetProperty("outline").GetRawText());
        Assert.Equal(1, known.GetProperty("answer").GetInt32());
        Assert.False(known.TryGetProperty("changed", out _));
    }

    // Each question about the library has one answer, with a project or without.
    [Theory]
    [InlineData("""{"place":{"module":"Kimi"},"name":"append"}""", "4 of the ")]
    [InlineData("""{"place":{"module":"Kimi"},"name":"nix"}""", ": none of the ")]
    [InlineData("""{"place":{"declaration":"Kimi.Array.append"}}""", " of Kimi.Array.append in compiler://Kimi/0.0.2/Array.kimi, by lines.")]
    [InlineData("""{"place":{"declaration":"Kimi.Array.append","part":"signature","quote":"uniq/Self"}}""", " of the lines of the quotation in the signature of Kimi.Array.append")]
    [InlineData("""{"place":{"declaration":"Kimi.Array"},"detail":"minimal"}""", "given by the language: length: isize")]
    [InlineData("""{"place":{"document":"compiler://Kimi/0.0.2/Windows.kimi"},"target":"x86_64-pc-windows-msvc"}""", " \"declaration\":\"Kimi.Windows\"\n")]
    [InlineData("""{"place":{"document":"compiler://Kimi/0.0.2/Windows.kimi"},"target":"x86_64-unknown-linux-musl"}""", " \"declaration\":\"Kimi.Windows\", EXCLUDED by #if windows, line 1\n")]
    [InlineData("""{"place":{"module":"Kimi"},"start":"outline:60"}""", "Here: OUTLINE (60 to ")]
    [InlineData("""{"place":{"declaration":"Kimi.Array.push"}}""", "call look with {\"name\":\"push\",\"place\":{\"module\":\"Kimi\"}} to find")]
    [InlineData("""{"place":{"declaration":"Kimi.Array.length"}}""", "the language gives it, as length: isize.")]
    [InlineData("""{"place":{"declaration":"Kimi.Array.append","quote":"nix"}}""", "compiler://Kimi/0.0.2/Array.kimi, in the part of Kimi.Array<T>.append(uniq/Self, T) that was searched, does not have this quotation.")]
    [InlineData("""{"place":{"document":"compiler://Kimi/0.0.1/Array.kimi"}}""", "compiler://Kimi/0.0.1/Array.kimi is not there.")]
    [InlineData("""{"place":{"declaration":"Kimi"}}""", "Kimi is a module: call look with {\"place\":{\"module\":\"Kimi\"}}")]
    public async Task TheLibraryHasOneAnswerWithAProjectOrWithout(string asked, string said)
    {
        this.Write("Shop/Shop.kimiproj", $"OutputKind=\"Library\" Targets={{\"{TargetProfile.Windows.Target}\" \"{TargetProfile.Linux.Target}\"}}");
        Directory.CreateDirectory(this.At("Empty"));
        await using var client = new McpTestClient(this.At("Empty"));
        var (json, text) = await client.LookAsync(JsonElement.Parse(asked));
        var (known, whole) = await client.LookAsync(JsonElement.Parse(asked.Insert(1, "\"project\":\"../Shop\",")));
        Assert.Contains(said, text, StringComparison.Ordinal);
        if (json.TryGetProperty("failure", out _))
        {
            var number = known.GetProperty("message").GetString()!.Split(' ')[1];
            Assert.Equal("The library gives no single place that can be shown.", json.GetProperty("message").GetString());
            Assert.Equal(known.GetProperty("place").GetRawText().Replace($"In state {number} ", string.Empty, StringComparison.Ordinal), json.GetProperty("place").GetRawText());
            Assert.False(json.TryGetProperty("answer", out _));
            return;
        }

        Assert.Equal(Library(whole), Library(text));
        Assert.Equal(JsonElement.Parse(asked).TryGetProperty("target", out var target) ? target.GetString() : TargetProfile.Host!.Target, json.GetProperty("target").GetString());
    }

    // The request for the rest is of no state, so it is answered also where a project has come in between.
    [Fact]
    public async Task TheLibraryGoesOnWithoutAState()
    {
        Directory.CreateDirectory(this.At("Empty"));
        await using var client = new McpTestClient(this.At("Empty"));
        var (first, _) = await client.LookAsync(new { place = new { module = "Kimi" }, detail = "full", target = TargetProfile.Windows.Target });
        var next = first.GetProperty("part").GetProperty("next");
        Assert.Equal(["target", "place", "want", "detail", "start"], next.EnumerateObject().Select(static x => x.Name));
        var parts = await Parts(client, first);
        Assert.Equal(first.GetProperty("outline").GetProperty("count").GetInt32(), parts.Sum(static x => x.GetProperty("outline").GetProperty("items").GetArrayLength()));
        this.Write("Empty/App.kimiproj", $"Targets={{\"{TargetProfile.Windows.Target}\"}}");
        var (known, _) = await client.LookAsync(next);
        Assert.Equal(1, known.GetProperty("answer").GetInt32());
        Assert.All(Entries(known).Zip(Entries(parts[1])), static x => Assert.Equal(x.Second, x.First)); // A head of another length leaves room for another number of them.

        static IEnumerable<string> Entries(JsonElement part) => part.GetProperty("outline").GetProperty("items").EnumerateArray().Select(static x => x.GetRawText());
    }

    // Only where no project is: where several are, or one that cannot be read or is not there, a project is meant; so is one where the name does not say that it is the library's, but
    // then the failure gives the request that does. A lone source is no project before it is named.
    [Theory]
    [InlineData("A.kimiproj,B.kimiproj", """{"place":{"module":"Kimi"}}""", "SeveralProjects")]
    [InlineData("A.kimisln,B.kimisln", """{"place":{"module":"Kimi"}}""", "NoProject")]
    [InlineData("A.kimisln", """{"place":{"module":"Kimi"}}""", "NoProject")]
    [InlineData("", """{"place":{"module":"Kimi"},"project":"App.kimiproj"}""", "NoProject")]
    [InlineData("", """{"place":{"module":"Kimi"},"at":"0123456789ab"}""", "NoProject")]
    [InlineData("", """{"place":{"module":"Kimi"},"target":"nix"}""", "UnknownTarget")]
    [InlineData("", """{"place":{"module":"Geometry"}}""", "NoProject")]
    [InlineData("", """{"place":{"declaration":"Shop.Order"}}""", "NoProject")]
    [InlineData("", """{"place":{"document":"main.kimi","declaration":"Array"}}""", "NoProject")]
    [InlineData("", """{"name":"append"}""", "NoProject", """{"place":{"module":"Kimi"},"want":"outline","name":"append"}""")]
    [InlineData("", """{"want":"tests","name":"append"}""", "NoProject")]
    [InlineData("app/App.kimiproj", """{"place":{"module":"Kimi"}}""", null)]
    [InlineData("app/App.kimiproj", """{"name":"append"}""", "NoProject")]
    [InlineData("", """{"place":{"declaration":"Array.append"}}""", "NoProject", """{"place":{"declaration":"Kimi.Array.append"}}""")]
    [InlineData("A.kimiproj,B.kimiproj", """{"place":{"declaration":"Array.append"}}""", "SeveralProjects")]
    [InlineData("main.kimi", """{"place":{"declaration":"Array.append"}}""", "NoProject", """{"place":{"declaration":"Kimi.Array.append"}}""")]
    [InlineData("main.kimi", """{"place":{"module":"Kimi"}}""", null)]
    [InlineData("main.kimi", """{"place":{"module":"Kimi"},"project":"main.kimi"}""", null)]
    public async Task OnlyTheLibraryNeedsNoProject(string files, string asked, string? reason, string? next = null)
    {
        Directory.CreateDirectory(this.At("Empty"));
        Array.ForEach(files.Split(',', StringSplitOptions.RemoveEmptyEntries), x => this.Write("Empty/" + x, x.EndsWith("sln", StringComparison.Ordinal) ? "Projects={" : string.Empty));
        await using var client = new McpTestClient(this.At("Empty"));
        var (json, text) = await client.LookAsync(JsonElement.Parse(asked));
        Assert.Equal(reason, json.TryGetProperty("reason", out var why) ? why.GetString() : null);
        Assert.Equal(reason is null && !asked.Contains("project", StringComparison.Ordinal), json.TryGetProperty("noProjectIn", out _));
        Assert.Equal(next, json.TryGetProperty("next", out var offered) ? offered.GetRawText() : null);
        if (next is not null)
        {
            Assert.EndsWith($"\nInstead call look with {next}\n", text, StringComparison.Ordinal);
            Assert.Contains("Kimi.Array.append", (await client.LookAsync(offered)).Text, StringComparison.Ordinal);
        }

        if (reason == "UnknownTarget")
        {
            Assert.Contains($"This compiler has no target \"nix\"; names are compared with their case.\nNothing is shown.\nIts targets: {string.Join(", ", TargetProfile.Rows.Select(static x => x.Target))}.\n", text, StringComparison.Ordinal);
        }
    }

    // Where the project does not load or its configuration is refused, what try says of it is the whole answer; where only the target cannot be selected, the text is told.
    [Theory]
    [InlineData("Targets={", "ProjectNotLoaded", "the project does not load in this state")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"t.kimi\" \"t.kimi\"}", "ConfigurationRefused", "the configuration of the project is refused in this state")]
    [InlineData("OutputKind=\"Library\"", null, "What #if and #switch exclude is not known for this target")]
    public async Task AProjectThatDoesNotLoadSaysWhy(string settings, string? unknown, string said)
    {
        this.Write("Shop/Shop.kimiproj", settings);
        this.Write("Shop/Box.kimi", "#if nix\nfunc f() => 1\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var asked = unknown is null ? "\"target\":\"aarch64-apple-darwin\"" : "\"debug\":true";
        var (json, text) = await client.LookAsync(JsonElement.Parse($"{{{asked},\"place\":{{\"document\":\"Box.kimi\"}}}}"));
        Assert.Contains(said, text, StringComparison.Ordinal);
        Assert.Equal(unknown, json.TryGetProperty("sourcesNotKnown", out var why) ? why.GetString() : null);
        Assert.Equal(unknown is null, json.TryGetProperty("outline", out var outline) && !outline.GetProperty("items")[0].TryGetProperty("excluded", out _));
        Assert.NotEqual(0, json.GetProperty("diagnostics").GetProperty("count").GetInt32());
        var (tried, _) = await client.TryAsync(JsonElement.Parse($"{{{asked}}}"));
        Assert.Equal(tried.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("code").GetString(), json.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("code").GetString());
    }

    // Both tools have the same states: what one showed the other takes, a candidate among them, and what one told of a file the other does not tell again.
    [Fact]
    public async Task TheStatesAreThoseOfTry()
    {
        this.Write("Shop/Box.kimi", Box);
        await using var client = new McpTestClient(this.At("Shop"));
        var (shown, _) = await client.LookAsync();
        var number = shown.GetProperty("state").GetProperty("number").GetString();
        var (candidate, _) = await client.TryAsync(new { @base = number, edits = new[] { new[] { new { declaration = "Box.reset", part = "signature", @new = "func put(self: uniq/Self, value: T)" } } } });
        var made = candidate.GetProperty("state").GetProperty("number").GetString();
        var (json, text) = await client.LookAsync(new { at = made, place = new { declaration = "Box.put" } });
        Assert.Contains($"State {made}: a candidate that you made before; no file was changed for it.", text, StringComparison.Ordinal);
        Assert.Equal("    func put(self: uniq/Self, value: T)", json.GetProperty("text").GetProperty("items")[0].GetString());
        Assert.False(json.TryGetProperty("changed", out _));
        Assert.Equal("NoDeclaration", (await client.LookAsync(new { place = new { declaration = "Box.put" } })).Json.GetProperty("place").GetProperty("reason").GetString());

        this.Write("Shop/Box.kimi", "// 2\n");
        Assert.Equal(1, (await client.LookAsync(new { place = new { document = "Notes.kimi" } })).Json.GetProperty("changed").GetProperty("count").GetInt32());
        Assert.Equal(0, (await client.TryAsync()).Json.GetProperty("changed").GetProperty("count").GetInt32());

        var (gone, lost) = await client.LookAsync(new { at = "0123456789ab" });
        Assert.Equal(("NoLongerKept", "at"), (gone.GetProperty("failure").GetString(), gone.GetProperty("argument").GetString()));
        Assert.Contains("or leave out \"at\" and \"start\" to look at the files as they are now", lost, StringComparison.Ordinal);
    }

    // A place that is none is told of a state that both tools then take, with the name that was offered; what changed stays to be told, and a state that goes for it is named.
    [Fact]
    public async Task APlaceThatIsNoneIsOfAStateThatIsKept()
    {
        this.Write("Shop/Twice.kimi", "struct Twice<T>\n    func f() => 1\nstruct Twice<A, B>\n");
        await using var client = new McpTestClient(this.At("Shop"));
        await client.LookAsync();
        this.Write("Shop/Box.kimi", Box);
        var (json, _) = await client.LookAsync(new { place = new { declaration = "Twice" } });
        var number = Regex.Match(json.GetProperty("message").GetString()!, "^State ([0-9a-f]{12}) ").Groups[1].Value;
        var declaration = json.GetProperty("place").GetProperty("places").GetProperty("items")[0].GetProperty("declaration").GetString();
        (json, _) = await client.LookAsync(new { at = number, place = new { declaration } });
        Assert.Equal((number, 2), (json.GetProperty("state").GetProperty("number").GetString(), json.GetProperty("outline").GetProperty("count").GetInt32()));
        (json, _) = await client.TryAsync(new { @base = number, edits = new[] { new[] { new { declaration, part = "signature", @new = "struct Once<T>" } } } });
        Assert.Equal(number, json.GetProperty("state").GetProperty("from").GetString());
        Assert.Equal("Box.kimi", Assert.Single((await client.LookAsync()).Json.GetProperty("changed").GetProperty("items").EnumerateArray()).GetProperty("file").GetString());

        for (var i = 0; i < 8; i++)
        {
            this.Write("Shop/Box.kimi", $"// {i}\n");
            (json, _) = await client.LookAsync(i == 7 ? new { place = new { declaration = "Twice" } } : null);
        }

        Assert.Equal("PlaceNotDecided", json.GetProperty("failure").GetString());
        Assert.Equal(1, json.GetProperty("released").GetArrayLength());
    }

    // What changed and does not fit is counted, and the next answer on the files names it; the parts of one answer do not go on in it.
    [Fact]
    public async Task ManyChangesAreToldByTheNextAnswers()
    {
        string[] names = [.. Enumerable.Range(0, 400).Select(static i => $"{new string('n', 40)}{i:000}.kimi")];
        await using var client = new McpTestClient(this.At("Shop"));
        await client.LookAsync();
        Array.ForEach(names, x => this.Write("Shop/" + x, "func f() => 1\n"));
        var told = new List<string>();
        for (var answers = 0; told.Count < names.Length; answers++)
        {
            Assert.InRange(answers, 0, 5);
            var (json, text) = await client.LookAsync(new { place = new { document = "Notes.kimi" }, want = "text" });
            var changed = json.GetProperty("changed");
            Assert.Equal(names.Length - told.Count, changed.GetProperty("count").GetInt32());
            told.AddRange(changed.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!));
            Assert.Equal(told.Count < names.Length, text.Contains($"CHANGED: {names.Length - told.Count} more, which the next answer on the files names.", StringComparison.Ordinal));
            Assert.Equal("text:1", json.TryGetProperty("part", out var part) ? part.GetProperty("next").GetProperty("start").GetString() : "text:1");
        }

        Assert.Equal(names, told.Order(StringComparer.Ordinal));
        Assert.Equal(0, (await client.LookAsync()).Json.GetProperty("changed").GetProperty("count").GetInt32());
    }

    // Each name that an entry gives, sent as the entry gives it, means this entry for look and for an edit of try; where there is none, its text does.
    [Fact]
    public async Task ANameOfAnEntryIsAPlaceForBothTools()
    {
        this.Write("Shop/Box.kimi", Box);
        this.Write("Shop/Box2.kimi", "struct Box<T>\n    func other(a: i32) => ()\n    func other(a: i64) => ()\nfunc twin() => 1\n#if nix\nfunc twin() => 2\nspecialize func g<i32>(a: i32) => ()\nfunc g<T>(a: T) => ()\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var (json, _) = await client.LookAsync(new { detail = "full" });
        var number = json.GetProperty("state").GetProperty("number").GetString();
        var (named, without) = (0, 0);
        foreach (var entry in json.GetProperty("outline").GetProperty("items").EnumerateArray().Where(static x => x.TryGetProperty("line", out _)))
        {
            if (!entry.TryGetProperty("declaration", out var declaration))
            {
                without++;
                continue;
            }

            named++;
            var place = new Dictionary<string, object> { ["declaration"] = declaration.GetString()! };
            if (entry.TryGetProperty("document", out var document))
            {
                place["document"] = document.GetString()!;
            }

            var (text, _) = await client.LookAsync(new { at = number, place, want = "text" });
            Assert.Equal((entry.GetProperty("file").GetString(), entry.GetProperty("line").GetInt32(), entry.GetProperty("endLine").GetInt32()), (text.GetProperty("place").GetProperty("document").GetString(), text.GetProperty("line").GetInt32(), text.GetProperty("line").GetInt32() + text.GetProperty("text").GetProperty("count").GetInt32() - 1));
            (place["part"], place["new"]) = ("whole", string.Empty);
            var (tried, _) = await client.TryAsync(new { @base = number, edits = new[] { new[] { place } } });
            var at = tried.GetProperty("edited").GetProperty("items")[0].GetProperty("at");
            Assert.Equal((entry.GetProperty("file").GetString(), entry.GetProperty("line").GetInt32()), (at.GetProperty("file").GetString(), at.GetProperty("line").GetInt32()));
        }

        Assert.Equal((13, 2), (named, without));
    }

    // What the client is told of the tool: no more than it reads at once, every argument and word that it can send, and examples that can be sent.
    [Fact]
    public async Task TheDescriptionFitsAndHoldsWhatCanBeSent()
    {
        this.Write("Shop/Box.kimi", "group Shop\n    struct Order\n        let total: i32 = 1\n");
        await using var client = new McpTestClient(this.At("Shop"));
        var tools = (await client.AskAsync("tools/list")).GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(static x => x.GetProperty("name").GetString()!);
        var told = tools.ToDictionary(static x => x.Key, static x => x.Value.GetProperty("description").GetString()!);
        Assert.All(told, static x => Assert.InRange(x.Value.Length, 400, 4_000));
        Assert.InRange(told.Sum(static x => x.Value.Length), 0, 8_800);
        var sent = tools["look"].GetProperty("inputSchema").GetProperty("properties");
        Assert.Equal(["project", "target", "debug", "at", "place", "want", "name", "detail", "section", "start"], sent.EnumerateObject().Select(static x => x.Name));
        Assert.Equal(LookArguments.Wants, sent.GetProperty("want").GetProperty("enum").EnumerateArray().Select(static x => x.GetString()));
        Assert.Equal(LookArguments.Details, sent.GetProperty("detail").GetProperty("enum").EnumerateArray().Select(static x => x.GetString()));
        Assert.Equal(LookPlace.Parts, sent.GetProperty("place").GetProperty("properties").GetProperty("part").GetProperty("enum").EnumerateArray().Select(static x => x.GetString()));
        Assert.Contains("without its comment and its Constraints", sent.GetProperty("place").GetProperty("properties").GetProperty("part").GetProperty("description").GetString(), StringComparison.Ordinal);
        var examples = Regex.Matches(told["look"], "\\{\"place\".*?\\}\\}").Select(static x => JsonElement.Parse(x.Value)).ToArray();
        Assert.Equal(2, examples.Length);
        Assert.Contains(", the library of this compiler: ", (await client.LookAsync(examples[0])).Text, StringComparison.Ordinal);
        Assert.Equal(1, (await client.LookAsync(examples[1])).Json.GetProperty("text").GetProperty("count").GetInt32());
    }

    // How Kimigayo is written, asked where no project is: what there is, a section, and what may be meant.
    [Fact]
    public async Task TheGuideIsToldOfNoProject()
    {
        await using var client = new McpTestClient(this.directory);
        var (json, text) = await client.LookAsync(new { want = "guide" });
        Assert.StartsWith(
            $$$"""
            GUIDE AND SPEC of kimi {{{Workspace.Version}}}. GUIDE is an introduction and holds no rule; where it and SPEC differ, SPEC holds.
            For a section call look with {"want":"guide","section":"7.5"}, SPEC's by its number, or {"want":"guide","section":"GUIDE 4"}.
            This compiler does not hold the other documents that they name: IMPL, which has chapters 20 and 21 and Appendix A, LIBRARY, STATUS and STYLE. What the library offers, look shows with {"place":{"module":"Kimi"}}.

            SECTIONS ({{{Guide.Contents.Count}}}):
            GUIDE Kimigayo Coding Guide ({{{GuideTest.Chapters.Count}}} inside)
            GUIDE 1 Source and programs

            """.ReplaceLineEndings("\n"),
            text);
        Assert.Equal(Guide.Contents.Select(static x => x.Name), json.GetProperty("sections").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("name").GetString()));

        (_, text) = await client.LookAsync(new { want = "guide", section = "GUIDE 4" });
        Assert.Matches($"^GUIDE 4 Functions and control flow, of kimi {Regex.Escape(Workspace.Version)}\\. Where GUIDE and SPEC differ, SPEC holds\\.\nThis compiler does not hold .*\n\n\\d+ lines:\n## 4\\. Functions and control flow\n", text);
        (json, text) = await client.LookAsync(new { section = "20.2.1" });
        Assert.StartsWith($"\"20.2.1\" means no single section of GUIDE and SPEC, of kimi {Workspace.Version}.\nThis compiler does not hold the other documents that they name: IMPL, which has chapters 20 and 21 and Appendix A, LIBRARY, STATUS and STYLE. What the library offers, look shows with {{\"place\":{{\"module\":\"Kimi\"}}}}.\n\nSECTIONS that may be meant (", text, StringComparison.Ordinal);
        Assert.False(json.TryGetProperty("section", out _));
        (_, text) = await client.LookAsync(new { section = "## 19.4. Excluded syntax" });
        Assert.StartsWith("SPEC 19.4 Excluded syntax, ", text, StringComparison.Ordinal);
    }

    // Each section by its name, in as many parts as it needs, is its lines with those inside it, or its own with the names of those.
    [Fact]
    public async Task EverySectionOfTheGuideIsTold()
    {
        await using var client = new McpTestClient(this.directory);
        var (cut, named) = (0, 0);
        foreach (var section in Guide.Sections)
        {
            var parts = await Parts(client, (await client.LookAsync(new { want = "guide", section = section.Name })).Json);
            var sections = Items(parts, "sections");
            (cut, named) = (cut + (parts.Count == 1 ? 0 : 1), named + (sections.Length == 0 ? 0 : 1));
            Assert.Equal(sections.Length == 0 ? [.. section.Lines, .. section.Inside.SelectMany(static x => x.Lines)] : section.Lines, Items(parts, "text").Select(static x => x.GetString()!));
            Assert.Equal(sections.Length == 0 ? [] : section.Inside.Select(static x => (x.Name, x.Heading, x.Inside.Count)), sections.Select(static x => (x.GetProperty("name").GetString()!, x.GetProperty("heading").GetString()!, x.TryGetProperty("inside", out var inside) ? inside.GetInt32() : 0)));
        }

        Assert.True(cut is >= 3 and < 10 && named is > 15 and < 40, $"{cut} in parts, {named} without what is inside");

        var near = await Parts(client, (await client.LookAsync(new { section = "PEC" })).Json);
        Assert.InRange(near.Count, 2, 9);
        Assert.Equal(Guide.Find("PEC").Near.Select(static x => x.Name), Items(near, "sections").Select(static x => x.GetProperty("name").GetString()));

        static JsonElement[] Items(List<JsonElement> parts, string name) => [.. parts.SelectMany(x => x.TryGetProperty(name, out var list) && list.TryGetProperty("items", out var items) ? items.EnumerateArray() : default)];
    }

    private static async Task<List<JsonElement>> Parts(McpTestClient client, JsonElement first)
    {
        var parts = new List<JsonElement> { first };
        while (parts[^1].TryGetProperty("part", out var part) && part.TryGetProperty("next", out var next))
        {
            Assert.NotEqual(part.GetProperty("from").GetString(), next.GetProperty("start").GetString()); // Else it would have no end.
            var (json, text) = await client.LookAsync(next);
            Assert.Equal(next.GetProperty("start").GetString(), json.GetProperty("part").GetProperty("from").GetString());
            Assert.StartsWith("NEXT PART of an answer, ", text, StringComparison.Ordinal);
            parts.Add(json);
        }

        return parts;
    }

    // What an answer says of the library, without the request for its rest, which names a state where there is one.
    private static string Library(string text) => text[Regex.Match(text, "\n\n(?:OUTLINE|TEXT)").Index..];

    // Below the lines that every first answer begins with.
    private static string Below(string text) => text.Split(" to compare with.\n\n", 2)[1];

    private string Neutral(string text) => Regex.Replace(text.Replace(this.At(string.Empty).Replace('\\', '/').TrimEnd('/'), "C:/work", StringComparison.Ordinal), "\\b[0-9a-f]{12}\\b", "#");

    private string At(string file) => Path.GetFullPath(Path.Combine(this.directory, file));

    private void Write(string file, string text)
    {
        var path = this.At(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"), new UTF8Encoding(false));
    }
}
