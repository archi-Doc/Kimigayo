// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.1.3, 23.5: a repair that a diagnostic offers is an edit of `try`, asked for by the text that the answer gives with it.
public sealed partial class McpEditTest
{
    private const string Windows = "x86_64-pc-windows-msvc";
    private const string Linux = "x86_64-unknown-linux-musl";
    private const string Kept = "func keep(name: string)\n    let kept = name\n    _ = kept@move\n";
    private const string Taken = "#Test\nfunc works()\n    let s = \"a\"\n    let t = s\n    _ = t@move\n";

    // Two blocks without a use, of which one holds the other, and a Result that is discarded.
    private const string Warned = "func run() -> i32\n    var number: i32 = 1\n    unsafe\n        unsafe\n            number += 1\n    return number\nfunc source() -> Result<i32, i32> => .Ok(1)\nfunc go() -> Result<(), i32>\n    source()\n    return .Ok(())\n";

    // Programs that are offered repairs of every kind; those of tokens are in the syntax corpus.
    private static readonly string[] Mendable =
    [
        Kept,
        Warned,
        "func apply<T>(f: (T) -> T, v: T) -> T => f(v)\n",
        "struct Resource\n    public var value: i32\n    public init(value: i32) => self.value = value\n    drop => ()\nfunc consume(value: Resource) => ()\nfunc f(pointer: raw/Resource)\n    unsafe => consume(*pointer)\n",
        "struct Item\n    var count: i32 = 1\n    func read(self: ref/Self) -> i32 => count\n",
        "open struct Base\n    public var count: i32 = 1\nstruct Derived: Base\n    func read(self: ref/Self) -> i32 => count\n",
        "func f()\n    let text = \"日本😀\"\n    let read = func[text]() -> () => Console.writeLine(text)\n    read()\n",
        "func add(values: uniq/Array<i32>) => values.push(1)\nfunc f()\n    var 値: Array<i32> = [1]\n    add(値)\n",
    ];

    // The whole text of a rejected project whose diagnostic offers a repair, and the repair's data: the text to send stands last.
    [Fact]
    public async Task ARepairReadsSo()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Kept);
        this.Write("App/t.kimi", "#Test\nfunc works()\n    $expect(1 == 1)\n");
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Equal(
            """
            REJECTED: 1 error, 0 warnings.
            Answer 1. State #1: the files on the disk now. No editor was found.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: rejected, 1 error, 0 warnings.
            Test: rejected, 1 error, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            CHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.

            DIAGNOSTICS (1), each once, with the units that gave it:
            1. error TransferRequired_Kd, Language, in Product and Test
            main.kimi:2:16 to 2:20
            A bare Place is never moved; @move is the only spelling that transfers it
            2 |     let kept = name
              |                ^^^^ name cannot be read as a Copy value
            facts: target = name
            repair Repair.Transfer: Append @move to transfer name to the binding kept (place = name, target = the binding kept)
              main.kimi:2:20 to 2:20: insert '@move'
              verified: Take
              requires: UsageLegality, the edited operation and every later use of name satisfy the initialization, Loan and lifetime conditions
              as an edit: {"repair":"#1:x86_64-pc-windows-msvc:false:Product:1:1"}

            FILES READ (3): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#1","start":"files:1"}

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, Number(json)));
        Assert.Equal(
            """[{"kind":"Repair.Transfer","title":"Append @move to transfer name to the binding kept","facts":[{"name":"place","kind":"Text","value":"name","elided":false},{"name":"target","kind":"Text","value":"the binding kept","elided":false}],"edits":[{"at":{"file":"main.kimi","line":2,"character":20,"endLine":2,"endCharacter":20},"text":"@move"}],"verified":["Take"],"required":[{"condition":"UsageLegality","phrase":"the edited operation and every later use of name satisfy the initialization, Loan and lifetime conditions"}],"repair":"#1:x86_64-pc-windows-msvc:false:Product:1:1"}]""",
            this.Neutral(json.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("repairs").GetRawText(), Number(json)));
    }

    // The whole text of the candidate that the same repair makes: what it required stands beside the verdict, and is not called confirmed.
    [Fact]
    public async Task TheCandidateOfARepairReadsSo()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Kept);
        this.Write("App/t.kimi", "#Test\nfunc works()\n    $expect(1 == 1)\n");
        var (base_, _) = await client.TryAsync(new { project = "App" });
        var (json, text) = await Edit(client, Number(base_), new { repair = Assert.Single(Offered(base_)) });
        Assert.Equal(
            Here("""
            ACCEPTED as far as it was checked, Product and Test: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at.
            Answer 2. State #2: a candidate made from state #1; no file was changed.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: accepted, 0 errors, 0 warnings.
            Test: accepted, 0 errors, 0 warnings.
            COMPARED with state #1:
            Product: 0 stayed, 0 new, 1 no longer reported.
            Test: 0 stayed, 0 new, 1 no longer reported.

            NOT CHECKED (1):
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            EDITED (1), places and - lines are those of state #1, + lines the candidate's:
            main.kimi:2:20 to 2:20: edited
            -     let kept = name
            +     let kept = name@move

            DIAGNOSTICS: none.

            NO LONGER REPORTED (1), as state #1 has them, at their places there, without repairs, notes and related places:
            1. error TransferRequired_Kd, Language, in Product and Test
            main.kimi:2:16 to 2:20
            A bare Place is never moved; @move is the only spelling that transfers it
            2 |     let kept = name
              |                ^^^^ name cannot be read as a Copy value
            facts: target = name

            REPAIRED (1), each as state #1 offers it; what it requires was open there, and the check above is its only proof:
            repair Repair.Transfer: Append @move to transfer name to the binding kept (place = name, target = the binding kept)
              main.kimi:2:20 to 2:20: insert '@move'
              verified: Take
              requires: UsageLegality, the edited operation and every later use of name satisfy the initialization, Loan and lifetime conditions
              as an edit: {"repair":"#1:x86_64-pc-windows-msvc:false:Product:1:1"}

            FILES READ (3): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#2","from":"#1","start":"files:1"}

            To run its tests call run with {"project":"C:/work/App/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"#2","documents":["main.kimi"]}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["main.kimi"],"delete":[]},"answer":2}

            """.ReplaceLineEndings("\n")),
            this.Neutral(text, Number(base_)));
        var repaired = json.GetProperty("repaired");
        Assert.Equal((1, Number(base_)), (repaired.GetProperty("count").GetInt32(), repaired.GetProperty("since").GetString()));
        Assert.Equal(base_.GetProperty("diagnostics").GetProperty("items")[0].GetProperty("repairs").GetRawText(), repaired.GetProperty("items").GetRawText());
        Assert.Equal(Kept, File.ReadAllText(this.At("App/main.kimi")));
    }

    // Settled design 6.3: a repair of a test's file, which the Product has not, is found in the Test unit's own result: there the second source and the second record
    // are the test's, in the Product those of a file with two startups too many. The Test unit's own number for a record of both makes the same.
    [Fact]
    public async Task ARepairIsOfTheUnitThatOffersIt()
    {
        await using var client = this.Client();
        this.Write("App/App.kimiproj", $"OutputKind=\"Application\" Targets={{\"{Windows}\"}} TestSources={{\"a.kimi\"}}");
        this.Write("App/a.kimi", Taken);
        this.Write("App/main.kimi", "::Kimi.Console.writeLine(\"x\")\n" + Kept);
        this.Write("App/more.kimi", "::Kimi.Console.writeLine(\"y\")\n");
        File.Delete(this.At("App/t.kimi"));
        var (json, _) = await client.TryAsync(new { project = "App" });
        var state = Number(json);
        Assert.Equal(["TransferRequired_Kd main.kimi", "MultipleStartupSources_Kd more.kimi", "TransferRequired_Kd a.kimi"], json.GetProperty("diagnostics").GetProperty("items").EnumerateArray().Select(static x => $"{x.GetProperty("code").GetString()} {x.GetProperty("at").GetProperty("file").GetString()}"));
        Assert.Equal([$"{state}:{Windows}:false:Product:1:1", $"{state}:{Windows}:false:Test:2:1"], Offered(json));
        Assert.Equal(["a.kimi:4"], Edited((await Edit(client, state, new { repair = Offered(json)[1] })).Json));
        var (product, _) = await Edit(client, state, new { repair = Offered(json)[0] });
        Assert.Equal(["main.kimi:3"], Edited(product));
        Assert.Equal(Number(product), Number((await Edit(client, state, new { repair = $"{state}:{Windows}:false:Test:1:1" })).Json));
        var (both, _) = await Edit(client, state, [.. Offered(json).Select(static x => new { repair = x })]);
        Assert.Equal((2, 2), (both.GetProperty("edited").GetProperty("count").GetInt32(), both.GetProperty("repaired").GetProperty("count").GetInt32()));
        Assert.Equal([1, 0], both.GetProperty("units").EnumerateArray().Select(static x => x.GetProperty("errors").GetInt32()));

        // The call's mode is not the repair's: what it leaves unchecked is said.
        var (alone, _) = await client.TryAsync(new { project = "App", mode = "Product", @base = state, edits = new object[][] { [new { repair = Offered(json)[1] }] } });
        Assert.Equal(("Mode", "Test"), (alone.GetProperty("notChecked").GetProperty("items")[0].GetProperty("what").GetString(), alone.GetProperty("notChecked").GetProperty("items")[0].GetProperty("name").GetString()));
    }

    // A repair of several edits is one edit of the client: beside a quotation and another repair it is made whole, and where its lines overlap those of another
    // edit at several places it fails once, by its own number. The repairs of one diagnostic are alternatives (SPEC 23.1.3).
    [Fact]
    public async Task ARepairIsOneEditAmongOthers()
    {
        this.Write("lone.kimi", (Warned + "run()\n").ReplaceLineEndings("\r\n"));
        await using var client = new McpTestClient(this.directory);
        var (json, _) = await client.TryAsync(new { project = "lone.kimi", target = Linux });
        var state = Number(json);
        var offered = Offered(json);
        Assert.Equal(["1:1", "2:1", "3:1", "3:2"], offered.Select(static x => x[(x.IndexOf("Product:", StringComparison.Ordinal) + 8)..]));

        var (made, text) = await Try(new { document = "lone.kimi", quote = ".Ok(1)", @new = ".Ok(2)" }, new { repair = offered[2] }, new { repair = offered[1] });
        Assert.Contains("-         unsafe\n-             number += 1\n+         number += 1\n", text, StringComparison.Ordinal);
        Assert.Contains("-     source()\n+     _ = try source()\n", text, StringComparison.Ordinal);
        Assert.Contains("+ func source() -> Result<i32, i32> => .Ok(2)\n", text, StringComparison.Ordinal);
        Assert.Equal([offered[2], offered[1]], made.GetProperty("repaired").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("repair").GetString()));

        // On the candidate the block that is left is offered again, and its repair is the candidate's.
        var left = Assert.Single(Offered(made));
        Assert.StartsWith(Number(made), left, StringComparison.Ordinal);
        var (last, _) = await client.TryAsync(new { project = "lone.kimi", target = Linux, @base = Number(made), edits = new object[][] { [new { repair = left }] } });
        Assert.Equal((true, 0), (last.GetProperty("accepted").GetBoolean(), last.GetProperty("warnings").GetInt32()));
        Assert.DoesNotContain("unsafe", last.GetRawText()[last.GetRawText().IndexOf("\"given\"", StringComparison.Ordinal)..last.GetRawText().IndexOf("\"diagnostics\"", StringComparison.Ordinal)], StringComparison.Ordinal);

        Assert.Equal("1 of 2 edits cannot be made on state #1, so none was. 2 Overlap 1", Failed(await Try(new { repair = offered[0] }, new { repair = offered[1] })));
        Assert.Equal("1 of 4 edits cannot be made on state #1, so none was. 4 Overlap 2", Failed(await Try(
            new { document = "lone.kimi", quote = ".Ok(1)", @new = ".Ok(2)" },
            new { document = "lone.kimi", quote = "    unsafe\n        unsafe", @new = "    ()" },
            new { document = "lone.kimi", quote = "            number += 1", @new = "    number += 2" },
            new { repair = offered[0] })));
        foreach (var second in (string[])[offered[3], offered[2]])
        {
            Assert.Equal("BadArgument: Edit 3 is a repair of the same diagnostic as edit 2. The repairs of one diagnostic are alternatives: send one of them.", Refused(await Try(new { repair = offered[0] }, new { repair = offered[2] }, new { repair = second })));
        }

        Task<(JsonElement Json, string Text)> Try(params object[] edits) => client.TryAsync(new { project = "lone.kimi", target = Linux, @base = state, edits = new[] { edits } });

        string Failed((JsonElement Json, string Text) x)
        {
            var failed = Assert.Single(x.Json.GetProperty("edits").GetProperty("items").EnumerateArray());
            var told = failed.GetProperty("message").GetString()!.Split("that of edit ")[1];
            Assert.Equal(". All places are those of the base: send one edit for what both change, or make one of them and edit its candidate.", told[1..]);
            return $"{x.Json.GetProperty("message").GetString()!.Replace(state, "#1", StringComparison.Ordinal)} {failed.GetProperty("edit").GetInt32()} {failed.GetProperty("reason").GetString()} {told[0]}";
        }
    }

    // Settled design 2.4: a repair is the edit of the state, the target and the Debug setting for which it was shown. With any other, or with a default in its
    // place, it is refused, and never another list's record is taken; a state is compared and not its digits.
    [Fact]
    public async Task ARepairOfAnotherCheckIsRefused()
    {
        await using var client = this.Client();
        this.Write("App/App.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Windows}\" \"{Linux}\"}} TestSources={{\"t.kimi\"}}");
        this.Write("App/main.kimi", Kept);
        var (json, _) = await client.TryAsync(new { project = "App" });
        var (state, own) = (Number(json), json.GetProperty("target").GetString()!);
        var other = own == Windows ? Linux : Windows;
        var repair = Offered(json)[0];
        this.Write("App/main.kimi", Kept + Kept.Replace("keep", "keep2", StringComparison.Ordinal));
        var later = await this.Take(client);
        foreach (var (at, target, debug) in new[] { (later, (string?)null, (bool?)null), (state, other, null), (state, null, true) })
        {
            Assert.Equal(
                $"RepairOfAnotherCheck: Edit 1 is a repair for state {state}, target {own}, Debug false; this call edits state {at}, target {target ?? own}, Debug {(debug == true ? "true" : "false")}. Take the repair from an answer about what this call edits; or send the repair's own as \"base\", \"target\" and \"debug\", which leaves out what was made since.",
                Refused(await Try(at, target, debug, repair)));
        }

        // The same with the other target: left out in the call, it is the default, never the text's.
        var (there, _) = await client.TryAsync(new { project = "App", target = other, debug = true, @base = state });
        var text = Offered(there)[0];
        Assert.Equal($"{state}:{other}:true:Product:1:1", text);
        Assert.StartsWith("RepairOfAnotherCheck: ", Refused(await Try(state, null, true, text)), StringComparison.Ordinal);
        Assert.StartsWith("RepairOfAnotherCheck: ", Refused(await Try(state, other, null, text)), StringComparison.Ordinal);
        Assert.Equal(["main.kimi:2"], Edited((await Try(state, other, true, text)).Json));

        // The number of the state in all its digits, in the call or in the text.
        this.Write("App/main.kimi", Kept);
        var whole = new Session(SourceIdentity.FromPath(this.At("App/App.kimiproj"))).Take().Id;
        Assert.StartsWith(state, whole, StringComparison.Ordinal);
        var made = Number((await Try(state, null, null, repair)).Json);
        Assert.Equal(made, Number((await Try(whole, null, null, repair)).Json));
        Assert.Equal(made, Number((await Try(state, null, null, repair.Replace(state, whole, StringComparison.Ordinal))).Json));

        // A state that is not kept, and the numbers that no list has.
        var gone = (await Try(state, null, null, repair.Replace(state, "0123456789ab", StringComparison.Ordinal))).Json;
        Assert.Equal(("NoLongerKept", "edits"), (gone.GetProperty("failure").GetString(), gone.GetProperty("argument").GetString()));
        Assert.Equal($"NoSuchRepair: Edit 1: the Product unit of state {state} has 1 diagnostic, and no number 2.", Refused(await Try(state, null, null, repair.Replace(":1:1", ":2:1", StringComparison.Ordinal))));
        Assert.Equal($"NoSuchRepair: Edit 1: diagnostic 1 of the Product unit of state {state} has 1 repair, and no number 2.", Refused(await Try(state, null, null, repair.Replace(":1:1", ":1:2", StringComparison.Ordinal))));

        Task<(JsonElement Json, string Text)> Try(string state, string? target, bool? debug, string repair)
        {
            var arguments = new Dictionary<string, object> { ["project"] = "App", ["base"] = state, ["edits"] = new object[][] { [new { repair }] } };
            if (target is not null)
            {
                arguments["target"] = target;
            }

            if (debug is not null)
            {
                arguments["debug"] = debug;
            }

            return client.TryAsync(arguments);
        }
    }

    // A unit that was not checked to its end offers nothing and takes nothing; the other unit's repairs stand.
    [Fact]
    public async Task AUnitThatWasNotCheckedOffersNoRepair()
    {
        await using var client = this.Client();
        this.Write("App/main.kimi", Kept);
        File.Delete(this.At("App/t.kimi"));
        var (json, _) = await client.TryAsync(new { project = "App" });
        var repair = Assert.Single(Offered(json));
        Assert.EndsWith(":Product:1:1", repair, StringComparison.Ordinal);
        Assert.Equal($"NoSuchRepair: Edit 1: the Test unit of state {Number(json)} is Blocked, and only a unit that was checked to its end offers repairs.", Refused(await Edit(client, Number(json), new { repair = repair.Replace("Product", "Test", StringComparison.Ordinal) })));
        Assert.Equal(["main.kimi:2"], Edited((await Edit(client, Number(json), new { repair })).Json));
    }

    // A dependency is only read, also where its diagnostic offers a repair.
    [Fact]
    public async Task ARepairOfADependencyIsNotMade()
    {
        this.Write("Lib/Lib.kimiproj", $"PackageId=\"lib\" PackageVersion=\"1\" OutputKind=\"Library\" Targets={{\"{Windows}\"}}");
        this.Write("Lib/lib.kimi", Kept);
        this.Write("App/App.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Windows}\"}} Dependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}}}");
        this.Write("App/main.kimi", Kept);
        var project = this.At("App/App.kimiproj");
        Kimi.DependencyLock.Update(Kimi.DependencyLock.PathForProject(project), Kimi.DependencyResolver.Resolve(project, TestInputs.Disk(), Windows, Kimi.Compiler.Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        await using var client = new McpTestClient(this.directory);
        var (json, _) = await client.TryAsync(new { project = "App" });
        var offered = Offered(json);
        Assert.Equal(2, offered.Length);
        var (failed, _) = await Edit(client, Number(json), [.. offered.Select(static x => new { repair = x })]);
        var edit = Assert.Single(failed.GetProperty("edits").GetProperty("items").EnumerateArray());
        Assert.Equal(("InvalidChangeSet", "DependencyFile", this.At("Lib/lib.kimi").Replace('\\', '/')), (edit.GetProperty("failure").GetString(), edit.GetProperty("reason").GetString(), edit.GetProperty("file").GetString()));
        Assert.EndsWith("lib.kimi", json.GetProperty("diagnostics").GetProperty("items")[edit.GetProperty("edit").GetInt32() - 1].GetProperty("at").GetProperty("file").GetString(), StringComparison.Ordinal);
    }

    // A record has its number of the whole answer in every part of a cut one. Its text is good as long as the state is kept: after an answer on the same state for
    // another target; and where the state was let go and is the disk's again, and nobody has checked that unit on it since.
    [Fact]
    public async Task ARepairOfACutAnswerIsMadeLater()
    {
        const int count = 60;
        await using var client = this.Client();
        this.Write("App/App.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Windows}\" \"{Linux}\"}} TestSources={{\"t.kimi\"}}");
        this.Write("App/main.kimi", string.Concat(Enumerable.Range(1, count).Select(static i => Kept.Replace("keep", "keep" + i, StringComparison.Ordinal))));
        this.Write("App/t.kimi", Taken);
        var (part, text) = await client.TryAsync(new { project = "App", target = Linux });
        var state = Number(part);
        Assert.StartsWith("PART of an answer", text, StringComparison.Ordinal);
        var offered = Offered(part).ToList();
        for (var parts = 1; part.GetProperty("part").TryGetProperty("next", out var next); parts++)
        {
            Assert.InRange(parts, 1, 20);
            (part, _) = await client.TryAsync(next);
            offered.AddRange(Offered(part));
        }

        Assert.Equal([.. Enumerable.Range(1, count).Select(x => $"{state}:{Linux}:false:Product:{x}:1"), $"{state}:{Linux}:false:Test:{count + 1}:1"], offered);
        await client.TryAsync(new { project = "App", target = Windows, @base = state });
        foreach (var (repair, place) in new[] { (offered[49], "main.kimi:149"), (offered[count], "t.kimi:4") })
        {
            Assert.Equal([place], Edited((await client.TryAsync(new { project = "App", target = Linux, @base = state, edits = new object[][] { [new { repair }] } })).Json));
        }

        // All of them at once: what was made is told in parts, behind what was found, and goes on with the candidate's number.
        (part, text) = await client.TryAsync(new { project = "App", target = Linux, @base = state, edits = new object[][] { [.. offered.Select(static x => new { repair = x })] } });
        Assert.Contains($"EDITED (all {count + 1}), NO LONGER REPORTED (1 to ", text, StringComparison.Ordinal);
        Assert.True(part.GetProperty("accepted").GetBoolean());
        var made = Repaired(part).ToList();
        Assert.Empty(made);
        for (var parts = 1; part.GetProperty("part").TryGetProperty("next", out var next); parts++)
        {
            Assert.InRange(parts, 1, 20);
            (part, _) = await client.TryAsync(next);
            made.AddRange(Repaired(part));
        }

        Assert.Equal(offered, made);

        for (var i = 0; i < 8; i++)
        {
            this.Write("App/t.kimi", $"// {i}\n");
            await client.TryAsync(new { project = "App", target = Linux, mode = "Product" });
        }

        this.Write("App/t.kimi", Taken);
        Assert.Equal("NoLongerKept", (await client.TryAsync(new { project = "App", @base = state })).Json.GetProperty("failure").GetString());
        Assert.Equal(state, Number((await client.TryAsync(new { project = "App", target = Linux, mode = "Product" })).Json));
        Assert.Equal(["t.kimi:4"], Edited((await client.TryAsync(new { project = "App", target = Linux, @base = state, edits = new object[][] { [new { repair = offered[count] }] } })).Json));

        static IEnumerable<string> Repaired(JsonElement part) => part.GetProperty("repaired").TryGetProperty("items", out var items) ? items.EnumerateArray().Select(static x => x.GetProperty("repair").GetString()!) : [];
    }

    // Every repair that stored programs are offered: the candidate has the number and the answer of a folder into which the same edits were written by a plain second
    // application; and sent to another state, target or Debug setting it is refused.
    [Fact]
    public void ARepairMakesWhatItShows()
    {
        string[] programs = [.. Mendable, .. DiagnosticCorpus.SyntaxCases.Where(static x => Array.Exists(x.Records, static y => y.Repairs is not null)).Select(static x => x.Source)];
        var (kinds, made) = (new HashSet<string>(), 0);
        Directory.CreateDirectory(this.At("there"));
        this.Write("other.kimi", string.Empty);
        var (here, there) = (new TryTool(new(this.directory)), new TryTool(new(this.At("there"))));
        for (var i = 0; i < programs.Length; i++)
        {
            var name = $"p{i}.kimi";
            this.Write(name, programs[i]);
            var (json, _) = Call(here, new { project = name, target = Windows });
            var state = Number(json);
            foreach (var repair in json.GetProperty("diagnostics").GetProperty("items").EnumerateArray().SelectMany(static x => x.TryGetProperty("repairs", out var all) ? all.EnumerateArray() : default))
            {
                var text = repair.GetProperty("repair").GetString()!;
                this.Write("there/" + name, Apply(programs[i], repair.GetProperty("edits")));
                var (candidate, said) = Call(here, new { project = name, target = Windows, @base = state, edits = new object[][] { [new { repair = text }] } });
                var (written, _) = Call(there, new { project = name, target = Windows });
                Assert.Equal((Number(written), written.GetProperty("units").GetRawText(), Listed(written)), (Number(candidate), candidate.GetProperty("units").GetRawText(), Listed(candidate)));
                Assert.Equal(repair.GetRawText(), Assert.Single(candidate.GetProperty("repaired").GetProperty("items").EnumerateArray()).GetRawText());
                Assert.Contains($"\n  as an edit: {{\"repair\":\"{text}\"}}\n", said, StringComparison.Ordinal);
                Assert.StartsWith("RepairOfAnotherCheck: ", Refused(Call(here, new { project = name, target = Linux, @base = state, edits = new object[][] { [new { repair = text }] } })), StringComparison.Ordinal);
                Assert.StartsWith("RepairOfAnotherCheck: ", Refused(Call(here, new { project = name, target = Windows, debug = true, @base = state, edits = new object[][] { [new { repair = text }] } })), StringComparison.Ordinal);
                Assert.StartsWith("RepairOfAnotherCheck: ", Refused(Call(here, new { project = name, target = Windows, @base = Number(candidate), edits = new object[][] { [new { repair = text }] } })), StringComparison.Ordinal);
                kinds.Add(repair.GetProperty("kind").GetString()!);
                made++;
            }
        }

        Assert.Equal(Enum.GetNames<Kimi.Diagnostics.RepairKind>().Where(static x => x != "Count").Select(static x => "Repair." + x).Order(StringComparer.Ordinal), kinds.Order(StringComparer.Ordinal));
        Assert.InRange(made, 35, int.MaxValue);

        static (JsonElement Json, string Text) Call(TryTool tool, object arguments)
        {
            var (text, json, _, sent) = tool.Call(JsonSerializer.SerializeToElement(arguments), TestContext.Current.CancellationToken);
            sent?.Invoke();
            return (JsonElement.Parse(json), text);
        }

        // Every diagnostic in full, without the words of a comparison and without the order that they give.
        static string Listed(JsonElement json) => json.GetProperty("diagnostics").GetProperty("count").GetRawText() +
            (json.GetProperty("diagnostics").TryGetProperty("items", out var items) ? string.Join('\n', items.EnumerateArray().Select(static x => Regex.Replace(x.GetRawText(), "\"(stayed|new)\":\\[[^]]*\\],", string.Empty)).Order(StringComparer.Ordinal)) : string.Empty);

        // The places are lines and characters of the program; the edits stand in their order.
        static string Apply(string program, JsonElement edits)
        {
            foreach (var edit in edits.EnumerateArray().Reverse())
            {
                var at = edit.GetProperty("at");
                var (start, end) = (Offset("line", "character"), Offset("endLine", "endCharacter"));
                program = program[..start] + edit.GetProperty("text").GetString() + program[end..];

                int Offset(string line, string character)
                {
                    var offset = 0;
                    for (var i = 1; i < at.GetProperty(line).GetInt32(); i++)
                    {
                        offset = program.IndexOf('\n', offset) + 1;
                    }

                    return offset + at.GetProperty(character).GetInt32() - 1;
                }
            }

            return program;
        }
    }

    private static string[] Offered(JsonElement json)
        => json.GetProperty("diagnostics").TryGetProperty("items", out var items) ? [.. items.EnumerateArray().SelectMany(static x => x.TryGetProperty("repairs", out var all) ? all.EnumerateArray() : default).Select(static x => x.GetProperty("repair").GetString()!)] : [];

    private static string[] Edited(JsonElement json)
        => [.. json.GetProperty("edited").GetProperty("items").EnumerateArray().Select(static x => $"{x.GetProperty("at").GetProperty("file").GetString()}:{x.GetProperty("at").GetProperty("line").GetInt32()}")];

    private static string Refused((JsonElement Json, string Text) x)
    {
        Assert.Equal(("InvalidRequest", "edits"), (x.Json.GetProperty("failure").GetString(), x.Json.GetProperty("argument").GetString()));
        return $"{x.Json.GetProperty("reason").GetString()}: {x.Json.GetProperty("message").GetString()}";
    }
}
