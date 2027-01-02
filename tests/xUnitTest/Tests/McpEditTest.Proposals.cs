// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// Settled design 2.4, 5.5: several proposals in one call of `try`, each made and checked by itself on one state.
public sealed partial class McpEditTest
{
    // The whole text of two proposals, one accepted and one rejected: what holds for both is said once, and that their edited lines are not shown.
    [Fact]
    public async Task TwoProposalsReadSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Propose(client, state, [[new { document = "main.kimi", quote = "=> 1", @new = "=> 4 - 3" }, new { document = "Util.kimi", create = Util }], [new { document = "main.kimi", quote = "=> 2", @new = "=> none" }]]);
        var proposals = json.GetProperty("proposals").EnumerateArray().ToArray();
        Assert.Equal(
            Here("""
            2 proposals, each made and checked by itself on state #1. Edits that belong together stand in one list: [[a,b]].
            Answer 2. Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.

            NOT CHECKED (1), of each proposal:
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            The edited lines, the repairs made and the diagnostics that are no longer reported are not shown here: the whole answer of each proposal shows them.

            PROPOSAL 1
            ACCEPTED as far as it was checked, Product and Test: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at.
            State #3: a candidate made from state #1; no file was changed.
            Product: accepted, 0 errors, 0 warnings.
            Test: accepted, 0 errors, 0 warnings.
            COMPARED with state #1:
            Product: 0 stayed, 0 new, 0 no longer reported.
            Test: 0 stayed, 0 new, 0 no longer reported.

            DIAGNOSTICS: none.

            For the whole answer call try with {"project":"C:/work/App/App.kimiproj","base":"#3","from":"#1","start":"notChecked:1"}

            To run its tests call run with {"project":"C:/work/App/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"#3","documents":["Util.kimi","main.kimi"]}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#3","documents":{"write":["Util.kimi","main.kimi"],"delete":[]},"answer":2}

            PROPOSAL 2
            REJECTED: 1 error, 0 warnings.
            State #2: a candidate made from state #1; no file was changed.
            Product: rejected, 1 error, 0 warnings.
            Test: rejected, 1 error, 0 warnings.
            COMPARED with state #1:
            Product: 0 stayed, 1 new, 0 no longer reported.
            Test: 0 stayed, 1 new, 0 no longer reported.

            DIAGNOSTICS (1), each once, with the units that gave it:
            1. error UnresolvedBinding_Kd, Language, in Product and Test, new
            main.kimi:3:33 to 3:37
            Required Name or Type information remains unresolved after final Binding
            3 |     public func two() -> i32 => none
              |                                 ^^^^

            For the whole answer call try with {"project":"C:/work/App/App.kimiproj","base":"#2","from":"#1","start":"notChecked:1"}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["main.kimi"],"delete":[]},"answer":2}

            """.ReplaceLineEndings("\n")),
            this.Neutral(text.Replace(Number(proposals[0]), "#3", StringComparison.Ordinal), state));
        Assert.Equal("answer from project target debug notChecked lookedBelow proposals editedNotShown", string.Join(' ', json.EnumerateObject().Select(static x => x.Name)));
        Assert.Equal(
            Here("""{"accepted":true,"outcome":"Completed","errors":0,"warnings":0,"state":{"number":"#3","now":false,"candidate":true,"from":"#1"},"units":[{"mode":"Product","outcome":"Completed","accepted":true,"errors":0,"warnings":0},{"mode":"Test","outcome":"Completed","accepted":true,"errors":0,"warnings":0}],"difference":{"since":"#1","units":[{"mode":"Product","stayed":0,"new":0,"gone":0},{"mode":"Test","stayed":0,"new":0,"gone":0}]},"diagnostics":{"count":0,"items":[]},"next":{"project":"C:/work/App/App.kimiproj","base":"#3","from":"#1","start":"notChecked:1"},"run":{"project":"C:/work/App/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"#3","documents":["Util.kimi","main.kimi"]},"apply":{"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#3","documents":{"write":["Util.kimi","main.kimi"],"delete":[]},"answer":2}}"""),
            this.Neutral(proposals[0].GetRawText().Replace(Number(proposals[0]), "#3", StringComparison.Ordinal), state));

        // Each is the candidate that it is alone, and its request shows the rest: the edited lines, too.
        foreach (var proposal in proposals)
        {
            var (whole, told) = await client.TryAsync(proposal.GetProperty("next"));
            Assert.StartsWith("PART of an answer, cut at 20,000 characters. Here: NOT CHECKED (all 1), EDITED (all ", told, StringComparison.Ordinal);
            Assert.Equal((Number(proposal), proposal.GetProperty("diagnostics").GetRawText()), (Number(whole), whole.GetProperty("diagnostics").GetRawText()));
        }

        Assert.Equal(Number(proposals[1]), Number((await Edit(client, state, new { document = "main.kimi", quote = "=> 2", @new = "=> none" })).Json));
        Assert.Equal(["App.kimiproj", "main.kimi", "t.kimi"], this.Files());
    }

    // One edit that cannot be made fails the call: no proposal is made, and every failed edit is told with its proposal; that each stands alone is said, since a
    // client may have meant its two lists as one.
    [Fact]
    public async Task AFailedEditFailsEveryProposal()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Propose(client, state, [[new { document = "Util.kimi", create = Util }], [new { document = "Util.kimi", quote = "three", @new = "four" }, new { document = "main.kimi", quote = "=> 1", @new = "=> 2" }], [new { document = "main.kimi", quote = "=> 1", @new = "=> 2" }, new { document = "main.kimi", quote = "public", @new = "x" }]]);
        Assert.StartsWith($"FAILED, conflict (argument \"edits\"): 2 of 5 edits cannot be made on state {state}, so none was. Each proposal is made on that state by itself, without the edits of the others.\nNothing was checked.\nEdit 1 of proposal 2, conflict (NotThere): Util.kimi is not there.", text, StringComparison.Ordinal);
        Assert.Contains("\nEdit 2 of proposal 3, place not decided (SeveralPlaces): main.kimi has this quotation 3 times", text, StringComparison.Ordinal);
        Assert.Equal(["2 1 NotThere", "3 2 SeveralPlaces"], json.GetProperty("edits").GetProperty("items").EnumerateArray().Select(static x => $"{x.GetProperty("proposal")} {x.GetProperty("edit")} {x.GetProperty("reason")}"));
        var (_, kept) = await client.TryAsync(new { project = "App", @base = "0123456789ab" });
        Assert.Contains($"Kept, and perhaps meant:\nstate {state} of ", kept, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(kept, "\nstate [0-9a-f]{12} of "));
    }

    // Two that make the same are one state. Four, their base and the state of an "as" are kept first, the proposals in their order.
    [Fact]
    public async Task ProposalsAndTheirBaseAreKept()
    {
        await using var client = this.Client();
        var states = new List<string> { await this.Take(client) };
        for (var i = 1; i < 8; i++)
        {
            this.Write("App/main.kimi", Main + $"// {i}\n");
            states.Add(await this.Take(client));
        }

        var (json, text) = await Propose(client, states[0], [[Content("a")], [Content("b")], [Content("a")], [new { document = "main.kimi", @as = states[2] }, new { document = "Util.kimi", create = Util }]]);
        var made = json.GetProperty("proposals").EnumerateArray().Select(Number).ToArray();
        Assert.Equal((4, 3, made[0]), (made.Length, made.Distinct().Count(), made[2]));
        Assert.StartsWith("4 proposals, each ", text, StringComparison.Ordinal);
        Assert.Equal([states[4], states[3], states[1]], Listed(json.GetProperty("released")));
        Assert.Equal([states[0], made[0], made[1], made[3], states[2], states[7], states[6], states[5]], Listed((await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Json.GetProperty("states")));

        static object Content(string more) => new { document = "main.kimi", content = Main + "// " + more };

        static string[] Listed(JsonElement states) => [.. states.EnumerateArray().Select(static x => x.GetProperty("number").GetString()!)];
    }

    // What one proposal's check did not look at stands with it: tests that it adds are checked with it alone, and so is code for the other Debug setting.
    [Fact]
    public async Task WhatOneProposalLeavesOutStandsWithIt()
    {
        await using var client = this.Client();
        this.Write("App/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}");
        File.Delete(this.At("App/t.kimi"));
        var state = await this.Take(client);
        var (json, text) = await Propose(client, state, [[new { document = "a.kimi", create = "#if debug\n    func a() -> i32 => 1\n" }], [new { document = "a.kimi", create = Tests }]]);
        Assert.Contains("\nNOT CHECKED (2), of each proposal:\n- Target x86_64-unknown-linux-musl.\n- Nothing was built or run.\n", text, StringComparison.Ordinal);
        var parts = text.Split("\nPROPOSAL ")[1..];
        Assert.Equal(["Product", "Product Test"], json.GetProperty("proposals").EnumerateArray().Select(static x => string.Join(' ', x.GetProperty("units").EnumerateArray().Select(static y => y.GetProperty("mode").GetString()))));
        Assert.DoesNotContain("NOT CHECKED, besides,", parts[1], StringComparison.Ordinal);
        Assert.Contains("\nTests: the project has none.\n\nNOT CHECKED, besides, (1):\n- Debug true. The code asks for `debug` or `release`, so other code is selected there.\n", parts[0], StringComparison.Ordinal);
    }

    // The candidates made last are those of one call: a client that writes one of them has written what it wanted, and one that writes something else reads that it is
    // none of them.
    [Fact]
    public async Task ADiskThatIsNoneOfTheProposalsSaysSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var made = (await Propose(client, state, [.. Enumerable.Range(3, 3).Select(static i => new object[] { new { document = "main.kimi", quote = "=> 2", @new = $"=> {i}" } })])).Json.GetProperty("proposals").EnumerateArray().Select(Number).ToArray();
        this.Write("App/main.kimi", Main + "// more\n");
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Contains($": the files on the disk now; they are none of the candidates {string.Join(", ", made)}, which were made last. No editor was found.\n", text, StringComparison.Ordinal);
        Assert.Equal(made, json.GetProperty("state").GetProperty("notCandidates").EnumerateArray().Select(static x => x.GetString()));
        this.Write("App/main.kimi", Main.Replace("=> 2", "=> 4", StringComparison.Ordinal));
        (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Contains($" State {made[1]}: the files on the disk now, the same as the candidate of this number. No editor was found.\n", text, StringComparison.Ordinal);
        this.Write("App/main.kimi", Main);
        Assert.False((await client.TryAsync(new { project = "App" })).Json.GetProperty("state").TryGetProperty("notCandidates", out _));
    }

    // The repairs of one diagnostic are alternatives: each can be a proposal. What is wrong with one is told by its proposal.
    [Fact]
    public async Task TheRepairsOfADiagnosticAreProposals()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Warned);
        this.Write("App/t.kimi", string.Empty);
        var (first, _) = await client.TryAsync(new { project = "App" });
        var repairs = first.GetProperty("diagnostics").GetProperty("items").EnumerateArray().Select(static x => x.TryGetProperty("repairs", out var all) ? all.EnumerateArray().Select(static y => y.GetProperty("repair").GetString()!).ToArray() : []).First(static x => x.Length > 1);
        var (json, _) = await Propose(client, Number(first), [.. repairs.Select(static x => new object[] { new { repair = x } })]);
        Assert.Equal(repairs.Length, json.GetProperty("proposals").GetArrayLength());
        foreach (var (repair, proposal) in repairs.Zip(json.GetProperty("proposals").EnumerateArray()))
        {
            Assert.Equal(repair, Assert.Single((await client.TryAsync(proposal.GetProperty("next"))).Json.GetProperty("repaired").GetProperty("items").EnumerateArray()).GetProperty("repair").GetString());
        }

        (json, _) = await Propose(client, Number(first), [[new { repair = repairs[0] }], [new { document = "main.kimi", delete = true }, new { repair = repairs[0][..^1] + "9" }]]);
        Assert.StartsWith("Edit 2 of proposal 2: diagnostic ", json.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    // A whole text with two changes far apart shows both; near ones, with three lines between them, are one piece, and a text that is written anew ends after four.
    [Fact]
    public async Task ChangesFarApartAreAllShown()
    {
        await using var client = this.Client();
        var lines = Enumerable.Range(1, 60).Select(static i => $"// line {i}\n").ToArray();
        this.Write("App/long.kimi", string.Concat(lines));
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "long.kimi", content = Changed(5, 40, 44) });
        Assert.Contains("\nEDITED (2), ", text, StringComparison.Ordinal);
        Assert.Contains("\nlong.kimi: replaced whole, shown from line 5\n- // line 5\n+ // row 5\nlong.kimi: replaced whole, shown from line 40\n- // line 40\n- // line 41\n- // line 42\n- // line 43\n- // line 44\n+ // row 40\n+ // line 41\n+ // line 42\n+ // line 43\n+ // row 44\n\n", text, StringComparison.Ordinal);
        Assert.Equal([5, 40], json.GetProperty("edited").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("shownFrom").GetInt32()));
        (json, text) = await Edit(client, state, new { document = "long.kimi", content = Changed(5, 10, 25, 35, 45, 55) });
        Assert.Equal([5, 10, 25, 35], json.GetProperty("edited").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("shownFrom").GetInt32()));
        Assert.Contains("+ // line 46\n\\ +: 9 lines left out or cut\n", text, StringComparison.Ordinal);

        string Changed(params int[] rows) => string.Concat(lines.Select((x, i) => rows.Contains(i + 1) ? x.Replace("line", "row", StringComparison.Ordinal) : x));
    }

    private static Task<(JsonElement Json, string Text)> Propose(McpTestClient client, string state, object[][] edits) => client.TryAsync(new { project = "App", @base = state, edits });
}
