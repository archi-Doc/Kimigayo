// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// Settled design 5.6: how the diagnostics of an answer stand to those of an earlier state, which is the one that was edited, or the one that the request names.
public sealed partial class McpEditTest
{
    // The whole text of a candidate with one error that stayed and was moved, one that is new, in a file that stands before its own, and one that is no longer reported, each with the same words; and its data.
    [Fact]
    public async Task ADifferenceReadsSo()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Main.Replace("=> 1", "=> none", StringComparison.Ordinal).Replace("=> 2", "=> none", StringComparison.Ordinal));
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", quote = "group G\n", @new = "group G\n    // 一\n" }, new { document = "main.kimi", quote = "two() -> i32 => none", @new = "two() -> i32 => 2" }, new { document = "first.kimi", create = "func three() -> i32 => none\n" });
        Assert.Equal(
            """
            REJECTED: 2 errors, 0 warnings.
            Answer 2. State #2: a candidate made from state #1; no file was changed.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: rejected, 2 errors, 0 warnings.
            Test: rejected, 2 errors, 0 warnings.
            COMPARED with state #1:
            Product: 1 stayed, 1 new, 1 no longer reported. What is no longer reported may be hidden behind an error that is there now. What is new may have been there before, hidden behind an error of state #1.
            Test: 1 stayed, 1 new, 1 no longer reported. What is no longer reported may be hidden behind an error that is there now. What is new may have been there before, hidden behind an error of state #1.

            NOT CHECKED (1):
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            EDITED (3), places and - lines are those of state #1, + lines the candidate's:
            main.kimi:1:8 to 2:1: edited, shown from line 2
            +     // 一
            main.kimi:3:17 to 3:37: edited
            -     public func two() -> i32 => none
            +     public func two() -> i32 => 2
            first.kimi: created
            + func three() -> i32 => none

            DIAGNOSTICS (2), each once, with the units that gave it:
            1. error UnresolvedBinding_Kd, Language, in Product and Test, new
            first.kimi:1:24 to 1:28
            Required Name or Type information remains unresolved after final Binding
            1 | func three() -> i32 => none
              |                        ^^^^

            2. error UnresolvedBinding_Kd, Language, in Product and Test, stayed
            main.kimi:3:33 to 3:37
            Required Name or Type information remains unresolved after final Binding
            3 |     public func one() -> i32 => none
              |                                 ^^^^

            NO LONGER REPORTED (1), as state #1 has them, at their places there, without repairs, notes and related places:
            1. error UnresolvedBinding_Kd, Language, in Product and Test
            main.kimi:3:33 to 3:37
            Required Name or Type information remains unresolved after final Binding
            3 |     public func two() -> i32 => none
              |                                 ^^^^

            FILES READ (4): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#2","from":"#1","start":"files:1"}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["first.kimi","main.kimi"],"delete":[]},"answer":2}

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state));
        Assert.Equal(
            """{"since":"#1","units":[{"mode":"Product","stayed":1,"new":1,"gone":1,"goneMayBeHidden":true,"newMayHaveBeenHidden":true},{"mode":"Test","stayed":1,"new":1,"gone":1,"goneMayBeHidden":true,"newMayHaveBeenHidden":true}]}""",
            this.Neutral(json.GetProperty("difference").GetRawText(), state));
        Assert.Equal(
            """{"count":2,"items":[{"code":"UnresolvedBinding_Kd","severity":"Error","category":"Language","units":["Product","Test"],"new":["Product","Test"],"at":{"file":"first.kimi","line":1,"character":24,"endLine":1,"endCharacter":28},"message":"Required Name or Type information remains unresolved after final Binding","excerpt":[{"line":1,"text":"func three() -> i32 => none","start":23,"length":4}]},{"code":"UnresolvedBinding_Kd","severity":"Error","category":"Language","units":["Product","Test"],"stayed":["Product","Test"],"at":{"file":"main.kimi","line":3,"character":33,"endLine":3,"endCharacter":37},"message":"Required Name or Type information remains unresolved after final Binding","excerpt":[{"line":3,"text":"    public func one() -> i32 => none","start":32,"length":4}]}]}{"count":1,"items":[{"code":"UnresolvedBinding_Kd","severity":"Error","category":"Language","units":["Product","Test"],"at":{"file":"main.kimi","line":3,"character":33,"endLine":3,"endCharacter":37},"message":"Required Name or Type information remains unresolved after final Binding","excerpt":[{"line":3,"text":"    public func two() -> i32 => none","start":32,"length":4}]}],"since":"#1"}""",
            this.Neutral(json.GetProperty("diagnostics").GetRawText() + json.GetProperty("gone").GetRawText(), state));
    }

    // One record of both units may have stayed in the one and be new in the other, as in a test that becomes a function of the Product; what is gone names the units that
    // had it.
    [Fact]
    public async Task TheWordIsTheUnits()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", "#Test\nfunc works()\n    let n: i32 = none\n    _ = n\n");
        this.Write("App/t.kimi", string.Empty);
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", quote = "#Test\n", @new = string.Empty });
        Assert.Contains("\nProduct: 0 stayed, 1 new, 0 no longer reported.\nTest: 1 stayed, 0 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        Assert.Contains("\n1. error UnresolvedBinding_Kd, Language, in Product and Test, stayed in Test, new in Product\nmain.kimi:2:", text, StringComparison.Ordinal);
        Assert.Equal("""["Test"]["Product"]""", json.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("stayed").GetRawText() + json.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("new").GetRawText());
        Assert.False(json.TryGetProperty("gone", out _));
        (json, text) = await Edit(client, Number(json), new { document = "main.kimi", @as = state });
        Assert.Contains("\nProduct: 0 stayed, 0 new, 1 no longer reported.\nTest: 1 stayed, 0 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        Assert.Contains("\n1. error UnresolvedBinding_Kd, Language, in Test, stayed\nmain.kimi:3:", text, StringComparison.Ordinal);
        Assert.Contains($"\nNO LONGER REPORTED (1), as state {json.GetProperty("difference").GetProperty("since").GetString()} has them, at their places there, without repairs, notes and related places:\n1. error UnresolvedBinding_Kd, Language, in Product\nmain.kimi:2:", text, StringComparison.Ordinal);
    }

    // A quotation has lines around what it changes, so that it stands there once: an error in them, or in the line that changes behind it, stayed; so it is with the whole
    // text, and with edits in between.
    [Fact]
    public async Task WhatAQuotationLeavesAsItIsIsNotEdited()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", "func a() -> i32 => none\nfunc b() -> i32 => 1\nfunc c() -> i32 => none\nfunc d() -> i32 => none + 1\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", quote = "func a() -> i32 => none\nfunc b() -> i32 => 1\nfunc c() -> i32 => none\nfunc d() -> i32 => none + 1", @new = "func a() -> i32 => none\nfunc b() -> i32\n    return 1\nfunc c() -> i32 => none\nfunc d() -> i32 => none + 2" });
        Assert.Contains("\nProduct: 3 stayed, 0 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        (json, _) = await Edit(client, Number(json), new { document = "main.kimi", quote = "none + 2", @new = "3" });
        Assert.Equal("2 0 1", Counts(json));
        (json, _) = await client.TryAsync(new { project = "App", @base = Number(json), @from = state });
        Assert.Equal("2 0 1", Counts(json));

        // Two changed lines side by side, in one quotation: what stands in each and stays is in neither change.
        this.Write("App/main.kimi", "func a() -> i32 => none\nfunc b() -> i32 => none\n");
        state = await this.Take(client);
        (json, _) = await Edit(client, state, new { document = "main.kimi", quote = "func a() -> i32 => none\nfunc b() -> i32 => none", @new = "func a() -> i32 => none + 1\nfunc b() -> i32 => none + 2" });
        Assert.Equal("2 0 0", Counts(json));

        static string Counts(JsonElement json) => json.GetProperty("difference").GetProperty("units")[0] is var unit ? $"{unit.GetProperty("stayed")} {unit.GetProperty("new")} {unit.GetProperty("gone")}" : string.Empty;
    }

    // A unit that one of the two states does not have, or that was not checked to its end in one, is not compared, and the other one is.
    [Fact]
    public async Task WhatIsNotComparedIsSaid()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "t.kimi", delete = true });
        Assert.Contains($"\nCOMPARED with state {state}:\nProduct: 0 stayed, 0 new, 0 no longer reported.\nTest: not compared: it was not checked to its end now.\n", text, StringComparison.Ordinal);
        Assert.False(json.GetProperty("diagnostics").GetProperty("items")[0].TryGetProperty("new", out _));
        var without = Number(json);
        (json, text) = await Edit(client, without, new { document = "t.kimi", create = Tests });
        Assert.Contains($"\nTest: not compared: in state {without} it was not checked to its end.\n", text, StringComparison.Ordinal);
        Assert.Equal("""{"mode":"Test","notCompared":"NotCompletedBefore"}""", json.GetProperty("difference").GetProperty("units")[1].GetRawText());

        // Without test sources of its own the project has a Test unit where a source has tests.
        this.Write("App/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
        File.Delete(this.At("App/t.kimi"));
        state = await this.Take(client);
        (json, text) = await Edit(client, state, new { document = "a.kimi", create = Tests });
        Assert.Contains($"\nTest: not compared: state {state} has no Test unit for this target.\n", text, StringComparison.Ordinal);
        (json, text) = await Edit(client, Number(json), new { document = "a.kimi", delete = true });
        Assert.Contains("\nTest: not compared: the state checked now has no Test unit for this target.\n", text, StringComparison.Ordinal);
        Assert.Equal(["Product"], json.GetProperty("units").EnumerateArray().Select(static x => x.GetProperty("mode").GetString()));
    }

    // "from" names any kept state of the project: for the disk's state, for a kept one, for edits of another one, and for the state itself.
    [Fact]
    public async Task AnyKeptStateIsComparedWith()
    {
        await using var client = this.Client();
        var clean = await this.Take(client);
        Assert.False((await client.TryAsync(new { project = "App" })).Json.TryGetProperty("difference", out _));
        this.Write("App/main.kimi", "// 一\n" + Main.Replace("=> 2", "=> none", StringComparison.Ordinal));
        var (json, text) = await client.TryAsync(new { project = "App", @from = clean });
        var broken = Number(json);
        Assert.Contains($"\nCOMPARED with state {clean}:\nProduct: 0 stayed, 1 new, 0 no longer reported.\nTest: 0 stayed, 1 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        Assert.True(json.GetProperty("state").GetProperty("now").GetBoolean());
        Assert.Equal(1, json.GetProperty("changed").GetProperty("count").GetInt32());

        // An error behind which it may be hidden was there before, but not now.
        (json, text) = await client.TryAsync(new { project = "App", @base = clean, @from = broken });
        Assert.Contains($"\nCOMPARED with state {broken}:\nProduct: 0 stayed, 0 new, 1 no longer reported.\nTest: 0 stayed, 0 new, 1 no longer reported.\n", text, StringComparison.Ordinal);
        Assert.Equal(4, Assert.Single(json.GetProperty("gone").GetProperty("items").EnumerateArray()).GetProperty("at").GetProperty("line").GetInt32());
        (json, text) = await client.TryAsync(new { project = "App", @base = broken, @from = broken });
        Assert.Contains($"\nCOMPARED with state {broken}:\nProduct: 1 stayed, 0 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        (json, text) = await client.TryAsync(new { project = "App", @base = broken, @from = clean, edits = new object[][] { [new { document = "main.kimi", quote = "// 一\n", @new = string.Empty }] } });
        Assert.Contains($"\nCOMPARED with state {clean}:\nProduct: 0 stayed, 1 new, 0 no longer reported.\n", text, StringComparison.Ordinal);
        Assert.Contains($"\"from\":\"{clean}\",\"start\":\"files:1\"}}\n", text, StringComparison.Ordinal);

        // Of several proposals each is compared with it.
        (json, text) = await client.TryAsync(new { project = "App", @base = clean, @from = broken, edits = new object[][] { [new { document = "main.kimi", quote = "=> 2", @new = "=> none" }], [new { document = "t.kimi", content = string.Empty }] } });
        Assert.Equal(["1 0 0", "0 0 1"], json.GetProperty("proposals").EnumerateArray().Select(static x => x.GetProperty("difference").GetProperty("units")[0]).Select(static x => $"{x.GetProperty("stayed")} {x.GetProperty("new")} {x.GetProperty("gone")}"));
        Assert.Equal(2, text.Split($"\nCOMPARED with state {broken}:\n").Length - 1);
    }

    // A state of another project, one that is not kept and a word that is no number are refused; one whose project did not have the target has no unit to compare with.
    [Fact]
    public async Task AStateThatCannotBeComparedWithIsSaid()
    {
        await using var client = this.Client();
        this.WriteApp("Other");
        this.Write("Other/main.kimi", Main + "// other\n");
        var (other, state) = (Number((await client.TryAsync(new { project = "Other" })).Json), await this.Take(client));
        foreach (var (from, failure) in new[] { (other, "NoLongerKept from"), ("0123456789ab", "NoLongerKept from"), ("x", "InvalidRequest from") })
        {
            var (refused, _) = await client.TryAsync(new { project = "App", @from });
            Assert.Equal(failure, $"{refused.GetProperty("failure").GetString()} {refused.GetProperty("argument").GetString()}");
        }

        this.Write("App/App.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Linux}\"}} TestSources={{\"t.kimi\"}}");
        var (_, text) = await client.TryAsync(new { project = "App", @from = state });
        Assert.Contains($"\nProduct: not compared: state {state} has no Product unit for this target.\nTest: not compared: state {state} has no Test unit for this target.\n", text, StringComparison.Ordinal);

        // Where the project file does not load now, that is the reason, and not that the earlier state had no unit.
        this.Write("App/App.kimiproj", "OutputKind=\"Library\" Targets={");
        (_, text) = await client.TryAsync(new { project = "App", @from = state });
        Assert.Contains("\nProduct: not compared: it was not checked to its end now.\n", text, StringComparison.Ordinal);
    }

    // What is new stands first, in an answer and in a proposal's share of one, which may hold few of many; the others keep their order.
    [Fact]
    public async Task WhatIsNewStandsFirst()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", string.Concat(Enumerable.Range(0, 60).Select(static i => $"func f{i:00}() -> i32 => none\n")) + "func last() -> i32 => 1\n");
        this.Write("App/t.kimi", string.Empty);
        var state = await this.Take(client);
        object[] wrong = [new { document = "main.kimi", quote = "last() -> i32 => 1", @new = "last() -> i32 => none" }], right = [new { document = "main.kimi", quote = "last() -> i32 => 1", @new = "last() -> i32 => 2" }];
        var (json, _) = await client.TryAsync(new { project = "App", @base = state, edits = new[] { wrong } });
        Assert.Equal("61 new, 1 stayed, 2 stayed", First(json));
        (json, _) = await client.TryAsync(new { project = "App", @base = state, edits = new[] { right, wrong, wrong, right } });
        Assert.Equal(["1 stayed, 2 stayed, 3 stayed", "61 new, 1 stayed, 2 stayed", "61 new, 1 stayed, 2 stayed", "1 stayed, 2 stayed, 3 stayed"], json.GetProperty("proposals").EnumerateArray().Select(First));

        static string First(JsonElement json) => string.Join(", ", json.GetProperty("diagnostics").GetProperty("items").EnumerateArray().Take(3).Select(static x => $"{x.GetProperty("at").GetProperty("line")} {(x.TryGetProperty("new", out _) ? "new" : "stayed")}"));
    }

    // The state compared with is kept as the base is, next behind the candidate; and "from" stands in the requests that go on.
    [Fact]
    public async Task TheStateComparedWithIsKept()
    {
        await using var client = this.Client();
        var states = new List<string> { await this.Take(client) };
        for (var i = 1; i < 8; i++)
        {
            this.Write("App/main.kimi", Main + $"// {i}\n");
            states.Add(await this.Take(client));
        }

        var (json, _) = await client.TryAsync(new { project = "App", @base = states[1], @from = states[0], edits = new object[][] { [new { document = "main.kimi", @as = states[2] }, new { document = "more.kimi", create = Util }] } });
        var kept = (await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Json.GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString()!);
        Assert.Equal([states[1], Number(json), states[0], states[2], states[7], states[6], states[5], states[4]], kept);
    }

    // A cut answer: every part says how the units stand, its diagnostics have their words, and those that are gone follow them, before the repairs made. The same
    // state has one answer for each that it is compared with.
    [Fact]
    public async Task ACutAnswerKeepsTheWords()
    {
        const int count = 120;
        await using var client = this.Client();
        this.Write("App/main.kimi", string.Concat(Enumerable.Range(0, count).Select(static i => $"func f{i:000}() -> i32 => none\n")));
        this.Write("App/t.kimi", string.Empty);
        var state = await this.Take(client);
        object[] edits = [new { document = "main.kimi", quote = "func f000", @new = "// 一\nfunc f000" }, .. Enumerable.Range(1, count / 2).Select(static i => new { document = "main.kimi", quote = $"f{i:000}() -> i32 => none", @new = $"f{i:000}() -> i32 => 1" }), new { document = "more.kimi", create = "func more() -> i32 => none\n" }];
        var (part, text) = await Edit(client, state, edits);
        var next = part.GetProperty("part").GetProperty("next");
        var (difference, words, gone, order) = (part.GetProperty("difference").GetRawText(), new List<string>(), new List<int>(), new List<string>());
        for (var parts = 1; ; parts++)
        {
            Assert.InRange(parts, 1, 20);
            Assert.Equal(difference, part.GetProperty("difference").GetRawText());
            Assert.Equal(count / 2, part.GetProperty("gone").GetProperty("count").GetInt32());
            order.AddRange(part.EnumerateObject().Where(static x => x.Name is "diagnostics" or "gone" && x.Value.TryGetProperty("items", out var items) && items.GetArrayLength() != 0).Select(static x => x.Name));
            words.AddRange(Items(part, "diagnostics").Select(static x => $"{x.GetProperty("at").GetProperty("line")} {(x.TryGetProperty("stayed", out var units) ? "stayed" : "new")}{(x.TryGetProperty("new", out _) ? " new" : string.Empty)} {x.GetProperty("units").GetArrayLength()}"));
            gone.AddRange(Items(part, "gone").Select(static x => x.GetProperty("at").GetProperty("line").GetInt32()));
            if (!part.GetProperty("part").TryGetProperty("next", out var request))
            {
                break;
            }

            Assert.Equal(state, request.GetProperty("from").GetString());
            (part, _) = await client.TryAsync(request);
        }

        Assert.Equal(["2 stayed 2", .. Enumerable.Range((count / 2) + 2, (count / 2) - 1).Select(static x => $"{x + 1} stayed 2")], words.Where(static x => !x.Contains("new", StringComparison.Ordinal)).Select(static x => x));
        Assert.Equal(["1 new new 2"], words.Where(static x => x.Contains("new", StringComparison.Ordinal)));
        Assert.Equal(Enumerable.Range(2, count / 2), gone);
        Assert.Equal(["diagnostics", "gone"], order.Distinct());

        // The one that was begun without a comparison has no words.
        var (plain, _) = await client.TryAsync(new { project = "App", @base = next.GetProperty("base").GetString(), start = "diagnostics:1" });
        Assert.False(plain.TryGetProperty("difference", out _) || Items(plain, "diagnostics").First().TryGetProperty("stayed", out _));
        Assert.Equal(difference, (await client.TryAsync(next)).Json.GetProperty("difference").GetRawText());

        static IEnumerable<JsonElement> Items(JsonElement part, string list) => part.GetProperty(list).TryGetProperty("items", out var items) ? items.EnumerateArray() : [];
    }
}
