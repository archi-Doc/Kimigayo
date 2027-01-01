// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// Settled design 4.5, 6.1: an edit of `try` whose place is a declaration's name or a part of it.
public sealed partial class McpEditTest
{
    // What of a declaration each part is, by the lines that the answer shows of its edit.
    [Fact]
    public async Task AnEditByNameReadsSo()
    {
        await using var client = this.Client();
        this.Write("App/Util.kimi", "public group U\n    // First.\n    public func f(a: i32)\n        g()\n    public func g() => ()\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "G.two", part = "body", @new = "one() + 1" });
        Assert.Contains(
            """
            EDITED (1), places and - lines are those of state #1, + lines the candidate's:
            main.kimi:3:33 to 3:34: edited
            -     public func two() -> i32 => 2
            +     public func two() -> i32 => one() + 1

            DIAGNOSTICS: none.
            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state),
            StringComparison.Ordinal);
        Assert.Equal(
            """{"count":1,"items":[{"at":{"file":"main.kimi","line":3,"character":33,"endLine":3,"endCharacter":34},"change":"Edited","taken":{"text":"    public func two() -> i32 => 2\n"},"given":{"text":"    public func two() -> i32 => one() + 1\n"}}],"since":"#1"}""",
            this.Neutral(json.GetProperty("edited").GetRawText(), state));

        foreach (var (part, edit, shown) in new[]
        {
            ("whole", "    func f() => ()", "3:1 to 5:1: edited\n-     public func f(a: i32)\n-         g()\n+     func f() => ()\n\\ Edit 1 leaves the comment above it: Util.kimi:2:1 to 3:1\n2 |     // First.\n  | ^^^^^^^^^^^^^\n"),
            ("signature", "func f()", "3:5 to 3:26: edited\n-     public func f(a: i32)\n+     func f()\n"),
            ("body", "        g(1)", "4:1 to 5:1: edited\n-         g()\n+         g(1)\n"),
            ("before", "    /// Calls.", "3:1 to 3:1: edited\n+     /// Calls.\n\\ Edit 1 leaves the comment above it: Util.kimi:2:1 to 3:1\n2 |     // First.\n  | ^^^^^^^^^^^^^\n"),
            ("after", "    // Second.", "5:1 to 5:1: edited\n+     // Second.\n"),
            ("end", "        g()", "5:1 to 5:1: edited\n+         g()\n"),
        })
        {
            (_, text) = await Edit(client, state, new { document = "Util.kimi", declaration = "U.f", part, @new = edit });
            Assert.Contains($"\nUtil.kimi:{shown}\n", text, StringComparison.Ordinal);
        }
    }

    // A name that several declarations have: each place has the name that means it alone, with the document where it needs one, and sent back as it stands there it
    // does. Where no name does, a quotation does.
    [Fact]
    public async Task ANameOfSeveralIsAnsweredByTheNamesThatDecide()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Main + "func total(x: i32) -> i32 => x\nfunc total(x: i64) -> i32 => 2\n");
        this.Write("App/Util.kimi", "func total(x: i32) -> i32 => 3\nfunc total(x: i32) -> i32 => 4\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "total", part = "body", @new = "0" });
        Assert.Equal(
            """
            FAILED, place not decided (argument "edits"): 1 of 1 edits cannot be made on state #1, so none was.
            Nothing was checked.
            Edit 1, place not decided (SeveralDeclarations): 4 declarations in the 3 sources of App.kimiproj have the name total. Send the name behind the place that you mean; where there is none, quote its text.
            Util.kimi:1:6 to 1:11, no name means it alone: quote its text
            1 | func total(x: i32) -> i32 => 3
              |      ^^^^^
            Util.kimi:2:6 to 2:11, no name means it alone: quote its text
            2 | func total(x: i32) -> i32 => 4
              |      ^^^^^
            main.kimi:4:6 to 4:11, "document":"main.kimi","declaration":"total(i32)"
            4 | func total(x: i32) -> i32 => x
              |      ^^^^^
            main.kimi:5:6 to 5:11, "declaration":"total(i64)"
            5 | func total(x: i64) -> i32 => 2
              |      ^^^^^

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state));
        var places = Assert.Single(json.GetProperty("edits").GetProperty("items").EnumerateArray()).GetProperty("places");
        Assert.Equal(4, places.GetProperty("count").GetInt32());
        Assert.Equal(
            """{"at":{"file":"main.kimi","line":4,"character":6,"endLine":4,"endCharacter":11},"excerpt":{"line":4,"text":"func total(x: i32) -> i32 => x","start":5,"length":5},"document":"main.kimi","declaration":"total(i32)"}""",
            places.GetProperty("items")[2].GetRawText());
        Assert.Equal(["at", "excerpt"], places.GetProperty("items")[0].EnumerateObject().Select(static x => x.Name));

        foreach (var place in places.GetProperty("items").EnumerateArray().Where(static x => x.TryGetProperty("declaration", out _)))
        {
            var (made, _) = await Edit(client, state, new Dictionary<string, object>(place.EnumerateObject().Where(static x => x.Name is "document" or "declaration").Select(static x => KeyValuePair.Create(x.Name, (object)x.Value))) { ["part"] = "body", ["new"] = "0" });
            Assert.Equal([$"main.kimi:{place.GetProperty("at").GetProperty("line").GetInt32()}"], Edited(made));
        }

        (json, _) = await Edit(client, state, new { document = "Util.kimi", quote = "=> 4", @new = "=> 0" });
        Assert.Equal(["Util.kimi:2"], Edited(json));
    }

    // A name that none has. Where every source was read whole, there is none; else the answer lists what could not be read, each by what is missing of it.
    [Fact]
    public async Task ANameThatNoneHasIsToldByWhatWasRead()
    {
        const string rule = " A name begins at the outermost declaration, as in Group.Type.member. Similar names, the library and the dependencies were not searched: call look with {\"name\":\"three\"} to find Names in the project.";
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "G.three", @new = string.Empty }, new { document = "main.kimi", declaration = "three", part = "end", @new = string.Empty });
        Assert.EndsWith($"\nEdit 1, place not decided (NoDeclaration): No declaration G.three stands in the 2 sources of App.kimiproj.{rule}\nEdit 2, place not decided (NoDeclaration): No declaration three stands in main.kimi.{rule}\n", text, StringComparison.Ordinal);
        Assert.All(json.GetProperty("edits").GetProperty("items").EnumerateArray(), static x => Assert.Equal("edit failure reason file message", string.Join(' ', x.EnumerateObject().Select(static y => y.Name))));

        File.WriteAllBytes(this.At("App/a.kimi"), [0x66, 0xff, 0x0a]);
        this.Write("App/b.kimi", "func f() => (\n");
        this.Write("App/c.kimi", "func 5() => 0\nfunc k() => 1\n");
        state = await this.Take(client);
        (json, text) = await Edit(client, state, new { declaration = "G.three", @new = string.Empty }, new { document = "c.kimi", declaration = "three", part = "end", @new = string.Empty });
        Assert.EndsWith(
            $"""

            Edit 1, place not decided (NoDeclaration): No declaration G.three could be read in the 5 sources of App.kimiproj. That does not say that there is none: 3 sources could not be read whole.{rule}
            a.kimi: no text that could be read
            b.kimi: a syntax error
            c.kimi: syntax errors, and 1 declaration without a name that could be read
            Edit 2, place not decided (NoDeclaration): No declaration three could be read in c.kimi. That does not say that there is none: 1 source could not be read whole.{rule}
            c.kimi: syntax errors, and 1 declaration without a name that could be read

            """.ReplaceLineEndings("\n"),
            text,
            StringComparison.Ordinal);
        Assert.Equal("""{"count":3,"items":[{"file":"a.kimi"},{"file":"b.kimi","unread":0},{"file":"c.kimi","unread":1}]}""", json.GetProperty("edits").GetProperty("items")[0].GetProperty("gaps").GetRawText());

        // The declaration whose Name could not be read has the name that an edit of it asks for, and is shown.
        (_, text) = await Edit(client, state, new { declaration = "k", @new = string.Empty });
        Assert.Contains("\nc.kimi:2:1 to 3:1: edited\n- func k() => 1\n", text, StringComparison.Ordinal);
    }

    // A part that is not surely there is refused with the parts that are, and exactly these can be used.
    [Theory]
    [InlineData(
        "struct Box\n    func total(self -> i32\n        return 1\n    func other(self) -> i32 => 1\n",
        "Box.total",
        "PartGuessed): The header of Box.total has a syntax error, so where its signature ends and its body begins is a guess. Its \"whole\", \"before\" and \"after\" can be used; else quote the text that you mean, without \"declaration\".\nUtil.kimi:2:10 to 2:15\n2 |     func total(self -> i32\n  |          ^^^^^\n")]
    [InlineData(
        "struct S\n    let x: i32\n",
        "S.x",
        "PartNotThere): S.x does not have this part: \"body\" needs a body, and \"end\" one that stands on lines of its own. Its \"whole\", \"signature\", \"before\" and \"after\" can be used; else quote the text that you mean, without \"declaration\".\nUtil.kimi:2:9 to 2:10\n2 |     let x: i32\n  |         ^\n")]
    [InlineData(
        "func f() => 1;\n",
        "f",
        "EndUnsure): Where f ends is not sure: the line shown, or what stands at its end, may be part of it or not. Its \"before\" can be used; else quote the text that you mean, without \"declaration\".\nUtil.kimi:1:1 to 1:15\n1 | func f() => 1;\n  | ^^^^^^^^^^^^^^\n")]
    [InlineData(
        "struct S\n    /* c */ func y()\n        a()\n    let x: i32\n",
        "S.y",
        "StartShared): Something else stands in front of S.y on its first line, so it has no whole lines of its own. Its \"signature\", \"body\", \"after\" and \"end\" can be used; else quote the text that you mean, without \"declaration\".\nUtil.kimi:2:5 to 2:21\n2 |     /* c */ func y()\n  |     ^^^^^^^^^^^^^^^^\n")]
    public async Task APartThatIsNotSureIsRefusedWithThoseThatAre(string document, string name, string told)
    {
        await using var client = this.Client();
        this.Write("App/Util.kimi", document);
        var state = await this.Take(client);
        var usable = new HashSet<string>();
        foreach (var part in WrittenEdit.Parts)
        {
            var (json, text) = await Edit(client, state, new { declaration = name, part, @new = "// x" });
            if (json.TryGetProperty("edits", out var edits))
            {
                Assert.EndsWith($"\nEdit 1, place not decided ({told}", text, StringComparison.Ordinal);
                usable.UnionWith(Assert.Single(edits.GetProperty("items").EnumerateArray()).GetProperty("parts").EnumerateArray().Select(static x => x.GetString()!));
            }
            else
            {
                Assert.Single(Edited(json));
                usable.Add(part);
            }
        }

        // What was refused never offered itself: the set is what the sentence names.
        Assert.Equal(WrittenEdit.Parts.Where(x => told.Split(" can be used")[0].Split("Its ")[^1].Contains($"\"{x}\"", StringComparison.Ordinal)), WrittenEdit.Parts.Where(usable.Contains));
    }

    // A quotation beside a name is looked for in the part alone, and a failure tells where that was.
    [Fact]
    public async Task AQuotationIsLookedForInThePart()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", "public group G\n    public func one() -> i32 => 1 + 1\n    public func two() -> i32 => 1\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "G.one", part = "body", quote = "1", @new = "2" }, new { declaration = "G.two", quote = "one", @new = "2" }, new { declaration = "G.two", part = "body", quote = "1", @new = "2" });
        Assert.EndsWith(
            """

            Edit 1, place not decided (SeveralPlaces): main.kimi, in the part of G.one that was searched, has this quotation 2 times, and it must stand there exactly once. Quote more of the text around the place that you mean.
            searched: main.kimi:2:33 to 2:38
            main.kimi:2:33 to 2:34
            2 |     public func one() -> i32 => 1 + 1
              |                                 ^
            main.kimi:2:37 to 2:38
            2 |     public func one() -> i32 => 1 + 1
              |                                     ^
            Edit 2, place not decided (NoPlace): In state #1 main.kimi, in the part of G.two that was searched, does not have this quotation. It must stand there character by character, blanks too; only the kinds of line ends count as one. No similar place was looked for.
            searched: main.kimi:3:1 to 4:1

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state),
            StringComparison.Ordinal);
        Assert.Equal("""{"file":"main.kimi","line":2,"character":33,"endLine":2,"endCharacter":38}""", json.GetProperty("edits").GetProperty("items")[0].GetProperty("searched").GetRawText());
        (json, _) = await Edit(client, state, new { declaration = "G.two", part = "body", quote = "1", @new = "2" });
        Assert.Equal(["main.kimi:3"], Edited(json));
    }

    // Long lists of places and of documents are cut by one number, so that the answer fits, and each says how many more there are.
    [Fact]
    public async Task LongListsOfAFailureAreCut()
    {
        const int count = 300;
        await using var client = this.Client();
        this.Write("App/main.kimi", Main + string.Concat(Enumerable.Range(1, count).Select(static i => $"func total(x: [{i} of i32]) -> i32 => {i}\n")));
        foreach (var i in Enumerable.Range(1, count))
        {
            this.Write($"App/a source of a project that has many, each of them with a syntax error {i:d3}.kimi", "func f() => (\n");
        }

        var state = await this.Take(client);
        foreach (var edit in new object[] { new { declaration = "total", @new = string.Empty }, new { declaration = "G.three", @new = string.Empty } })
        {
            var (json, text) = await Edit(client, state, edit);
            var failed = Assert.Single(json.GetProperty("edits").GetProperty("items").EnumerateArray());
            var (list, more) = failed.TryGetProperty("places", out var places) ? (places, "place") : (failed.GetProperty("gaps"), "document");
            Assert.Equal(count, list.GetProperty("count").GetInt32());
            Assert.InRange(list.GetProperty("items").GetArrayLength(), 20, count - 1);
            Assert.EndsWith($"\n{count - list.GetProperty("items").GetArrayLength()} more {more}s.\n", text, StringComparison.Ordinal);
        }

        var (both, told) = await Edit(client, state, new { declaration = "total", @new = string.Empty }, new { declaration = "G.three", @new = string.Empty });
        Assert.Equal(2, both.GetProperty("edits").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty(x.TryGetProperty("places", out _) ? "places" : "gaps").GetProperty("items").GetArrayLength()).Distinct().Count() + 1);
        Assert.Equal(2, told.Split(" more place").Length + told.Split(" more document").Length - 2);
    }

    // Of several proposals a failed edit says which one's it is; and what stays above a deletion is shown by the whole answer, as the edited lines are.
    [Fact]
    public async Task ProposalsNameDeclarationsToo()
    {
        await using var client = this.Client();
        this.Write("App/Util.kimi", "// one\nfunc a() => ()\nfunc b() => ()\n");
        var state = await this.Take(client);
        var (json, text) = await Propose(client, state, [[new { declaration = "a", @new = string.Empty }], [new { declaration = "b", @new = string.Empty }, new { declaration = "c", @new = string.Empty }]]);
        Assert.Contains("\nEdit 2 of proposal 2, place not decided (NoDeclaration): No declaration c stands in the 3 sources of App.kimiproj.", text, StringComparison.Ordinal);
        Assert.Equal(2, Assert.Single(json.GetProperty("edits").GetProperty("items").EnumerateArray()).GetProperty("proposal").GetInt32());

        (json, text) = await Propose(client, state, [[new { declaration = "a", @new = string.Empty }], [new { declaration = "b", @new = string.Empty }]]);
        Assert.DoesNotContain("leaves the comment", text, StringComparison.Ordinal);
        Assert.DoesNotContain("leftAbove", json.GetRawText(), StringComparison.Ordinal);
        (json, text) = await client.TryAsync(json.GetProperty("proposals")[0].GetProperty("next"));
        Assert.Contains("\n\\ Edit 1 leaves the comment above it: Util.kimi:1:1 to 2:1\n", text, StringComparison.Ordinal);
    }

    // An edit by name among others: what it leaves is told by the client's number of it, also behind a repair of several edits; two insertions at one place stand in
    // the order of the call; and a part and what stands in it are one place, whose second edit is refused.
    [Fact]
    public async Task AnEditByNameIsOneAmongOthers()
    {
        this.Write("lone.kimi", Warned + "// old\nfunc gone() => ()\nrun()\n");
        await using var client = new McpTestClient(this.directory);
        var (json, _) = await client.TryAsync(new { project = "lone.kimi", target = Linux });
        var (state, repair) = (Number(json), Offered(json).ElementAt(0));
        var (_, text) = await Try(new { repair }, new { declaration = "gone", @new = string.Empty });
        Assert.Contains("\n- func gone() => ()\n\\ Edit 2 leaves the comment above it: lone.kimi:11:1 to 12:1\n", text, StringComparison.Ordinal);

        foreach (var first in (string[])["after", "before"])
        {
            (_, text) = await Try(new { declaration = first == "after" ? "run" : "source", part = first, @new = "// 1" }, new { declaration = first == "after" ? "source" : "run", part = first == "after" ? "before" : "after", @new = "// 2" });
            Assert.Contains("\nlone.kimi:7:1 to 7:1: edited\n+ // 1\n+ // 2\n", text, StringComparison.Ordinal);
        }

        (_, text) = await Try(new { declaration = "go", part = "body", @new = "    source()" }, new { declaration = "go", part = "end", @new = "    // c" }, new { declaration = "go", @new = string.Empty });
        Assert.StartsWith("FAILED, invalid edits (argument \"edits\"): 1 of 3 edits", text, StringComparison.Ordinal);
        Assert.Contains("\nEdit 1, invalid edits (Overlap): Its place in lone.kimi overlaps that of edit 3.", text, StringComparison.Ordinal);

        Task<(JsonElement Json, string Text)> Try(params object[] edits) => client.TryAsync(new { project = "lone.kimi", target = Linux, @base = state, edits = new[] { edits } });
    }

    // An #if before the declaration stays above its new text and controls the first item of it alone, which the answer says: of two functions sent for one the second
    // is every target's.
    [Fact]
    public async Task AnIfThatStaysAboveANewTextIsNamed()
    {
        await using var client = this.Client();
        this.Write("App/Util.kimi", "// one\n#if linux\n// two\nfunc a() => 1\nfunc g() => 3\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "a", @new = "func a() => help()\nfunc help() => 1" });
        Assert.Contains(
            """
            Util.kimi:4:1 to 5:1: edited
            - func a() => 1
            + func a() => help()
            + func help() => 1
            \ Edit 1 leaves the #if above its text, which controls only the first item there: Util.kimi:2:1 to 4:1
            2 | #if linux
              | ^^^^^^^^^

            """.ReplaceLineEndings("\n"),
            text,
            StringComparison.Ordinal);
        Assert.Equal(
            """[{"edit":1,"what":"Directive","at":{"file":"Util.kimi","line":2,"character":1,"endLine":4,"endCharacter":1},"excerpt":{"line":2,"text":"#if linux","start":0,"length":9}}]""",
            Assert.Single(json.GetProperty("edited").GetProperty("items").EnumerateArray()).GetProperty("leftAbove").GetRawText());

        // Deleted, it takes the #if with it, and the comment above that is named.
        (json, text) = await Edit(client, state, new { declaration = "G.one", part = "body", @new = "2" }, new { document = "Util.kimi", declaration = "a", @new = string.Empty });
        Assert.Contains("- #if linux\n- // two\n- func a() => 1\n\\ Edit 2 leaves the comment above it: Util.kimi:1:1 to 2:1\n1 | // one\n  | ^^^^^^\n", text, StringComparison.Ordinal);
        Assert.Equal("Comment", json.GetProperty("edited").GetProperty("items")[1].GetProperty("leftAbove")[0].GetProperty("what").GetString());
        Assert.False(json.GetProperty("edited").GetProperty("items")[0].TryGetProperty("leftAbove", out _));

        // So it is above a new text, and above one that is put before the declaration, between it and its comment.
        this.Write("App/Util.kimi", "// one\nfunc a() => 1\n");
        state = await this.Take(client);
        foreach (var part in (string[])["whole", "before"])
        {
            (_, text) = await Edit(client, state, new { declaration = "a", part, @new = "func z() => 2\n" });
            Assert.Contains("+ func z() => 2\n\\ Edit 1 leaves the comment above it: Util.kimi:1:1 to 2:1\n", text, StringComparison.Ordinal);
        }

        // Of an edit that is shown in two pieces the first alone tells it.
        string Long(int first, int last) => $"func a()\n    b({first})\n{string.Concat(Enumerable.Range(0, 30).Select(static i => $"    c({i})\n"))}    b({last})\n";
        this.Write("App/Util.kimi", "#if windows\n" + Long(1, 1));
        state = await this.Take(client);
        (json, text) = await Edit(client, state, new { declaration = "a", @new = Long(2, 2) });
        Assert.Equal(2, json.GetProperty("edited").GetProperty("items").GetArrayLength());
        Assert.Single(Regex.Matches(text, "leaves the #if above its text"));

        // Each stands in the entry of its own change, and in no other of the file, nor of another file at the same lines.
        this.Write("App/Util.kimi", "// one\nfunc a() => 1\nfunc b() => 1\nfunc c() => 1\nfunc d() => 1\nfunc e() => 1\n// two\nfunc f() => 1\n");
        state = await this.Take(client);
        (json, _) = await Edit(client, state, new { declaration = "a", @new = string.Empty }, new { declaration = "G.one", @new = string.Empty }, new { declaration = "f", @new = string.Empty });
        Assert.Equal(
            ["Util.kimi:2 1:1", "Util.kimi:8 3:7", "main.kimi:2 "],
            json.GetProperty("edited").GetProperty("items").EnumerateArray().Select(static x => $"{x.GetProperty("at").GetProperty("file")}:{x.GetProperty("at").GetProperty("line")} {(x.TryGetProperty("leftAbove", out var left) ? string.Join(" ", left.EnumerateArray().Select(static y => $"{y.GetProperty("edit")}:{y.GetProperty("at").GetProperty("line")}")) : string.Empty)}").Order(StringComparer.Ordinal));
    }
}
