// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.4, 23.5: the tool `try` as an AI client uses it: which project, which state, what it says of the check, of what was not checked and of what changed.
public sealed class McpTryTest : IDisposable
{
    private const string Target = "x86_64-pc-windows-msvc";
    private const string Linux = "x86_64-unknown-linux-musl";
    private const string Both = "Targets={\"" + Target + "\" \"" + Linux + "\"}";
    private const string Tested = "TestSources={\"t.kimi\"}";
    private const string Valid = "public group G\n    public func one() -> i32 => 1\n";
    private const string Broken = "func two() -> i32 => none\n";
    private const string Tests = "#Test\nfunc works()\n    $expect(G.one() == 1)\n";
    private const string Lent = "func f()\n    var total = 1\n    let read = total@ref\n    total = 2\n    let again = read@copy\n    _ = again\n";
    private const string Lib = "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-try-" + Guid.NewGuid().ToString("N"));

    public McpTryTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    // SPEC 23.2.3, 23.3: the Product's verdict and records are those of `kimi check --Format json` for the target that the answer names, whatever kind of
    // problem it is and whosever source it stands in; and the files that were read are the same.
    [Theory]
    [InlineData("valid", "", Valid)]
    [InlineData("a Binding error", "", Broken)]
    [InlineData("a syntax error", "", "func two() -> i32 => 2 +\n")]
    [InlineData("Binding is clean and a borrow fails, with related places", "", Lent)]
    [InlineData("a repair", "", "func f()\n    let s = \"a\"\n    let t = s\n    _ = t@move\n")]
    [InlineData("a library's source", "OutputKind=\"Application\"", "::Kimi.Console.writeLine(1, 2, 3)\n")]
    [InlineData("no source", "OutputKind=\"Application\"", Valid)]
    [InlineData("a warning", "", "func f(x: i32) -> i32\n    return match x\n        _ => 1\n        1 => 2\n")]
    [InlineData("several lines", "", "func f() -> bool => 1 +\n    2 +\n    3 +\n    4 +\n    5 +\n    6\n")]
    [InlineData("no target", "Targets={}", Valid)]
    [InlineData("no lock", "Dependencies={" + Lib + "}", Valid)]
    [InlineData("an invalid configuration", "Alias={\"\"}", Valid)]
    [InlineData("a target without a profile", "Targets={\"none\"}", Valid)]
    [InlineData("two targets", Both, Broken)]
    public async Task TheProductsVerdictIsKimiChecks(string what, string settings, string main)
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Valid));
        var project = this.Project("App", settings, ("main.kimi", main));
        await using var client = new McpTestClient(this.directory);
        var (json, _) = await client.TryAsync(new { project = "App" });
        var document = Check(project, json);
        var unit = McpAgainstCheck.AssertSame(json, document);
        Assert.Equal(what is "valid" or "a warning", unit.GetProperty("accepted").GetBoolean());
        var (files, _) = await client.TryAsync(Next(json.GetProperty("files")));
        McpAgainstCheck.AssertSameFiles(files, unit);
        Assert.Equal(json.GetProperty("files").GetProperty("count").GetInt32(), files.GetProperty("files").GetProperty("items").GetArrayLength());
    }

    // The same through a dependency whose own source is wrong: its file is named whole, with its line; the dependent's own from its folder.
    [Fact]
    public async Task ADependencysSourceIsNamedWhole()
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Broken));
        var project = this.Project("App", "Dependencies={" + Lib + "}", ("main.kimi", Broken));
        DependencyLock(project);
        await using var client = new McpTestClient(this.directory);
        var (json, text) = await client.TryAsync(new { project = "App/App.kimiproj" });
        McpAgainstCheck.AssertSame(json, Check(project, json));
        var places = Items(json, "diagnostics").Select(static x => x.GetProperty("at").GetProperty("file").GetString()!).ToArray();
        Assert.Equal([this.Spelled("Lib/lib.kimi"), "main.kimi"], places.Order(StringComparer.Ordinal).Order(Comparer<string>.Create(static (x, y) => y.Length.CompareTo(x.Length))));
        Assert.Contains("1 | func two() -> i32 => none", text, StringComparison.Ordinal);
    }

    // What IMPL 20.3.1 selects is the project, by a command's words; several and none are refused with those that can be named.
    [Fact]
    public async Task TheProjectIsWhatTheCommandSelects()
    {
        this.Project("App", string.Empty, ("main.kimi", Valid));
        this.Project("Other", string.Empty, ("main.kimi", Valid));
        this.Write("Bad/Bad.kimiproj", "Targets={");
        this.Write("One/One.kimisln", "Projects={\"../App/App.kimiproj\"}");
        this.Write("Two/Two.kimisln", "Projects={\"../App/App.kimiproj\" \"../Other/Other.kimiproj\"}");
        var outside = this.Project("Outside/Far", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.At("Inside"));
        Directory.CreateDirectory(this.At("Inside"));
        foreach (var (word, expected) in new (string, string)[] { ("../App", "App/App.kimiproj"), ("../App/App", "App/App.kimiproj"), ("../One/One.kimisln", "App/App.kimiproj"), ("../One", "App/App.kimiproj"), (outside, "Outside/Far/Far.kimiproj"), ("../App/main.kimi", "App/main.kimi") })
        {
            var (json, text) = await client.TryAsync(new { project = word });
            Assert.Equal(this.Spelled(expected), json.GetProperty("project").GetString());
            Assert.Equal(word != "../App/main.kimi", json.TryGetProperty("lookedBelow", out var below)); // No project names a lone .kimi.
            Assert.True(below.ValueKind == JsonValueKind.Undefined || below.GetProperty("folder").GetString() == this.Spelled("Inside"), text);
        }

        var (several, _) = await client.TryAsync(new { project = "../Two" });
        Assert.Equal("SeveralProjects", Refusal(several, "project"));
        Assert.Equal([this.Spelled("App/App.kimiproj"), this.Spelled("Other/Other.kimiproj")], several.GetProperty("projects").GetProperty("items").EnumerateArray().Select(static x => x.GetString()));
        Assert.False(several.TryGetProperty("lookedBelow", out _));

        var (none, _) = await client.TryAsync();
        Assert.Equal("NoProject", Refusal(none, "project"));
        Assert.Equal("No solution or project files found in directory: " + this.At("Inside"), none.GetProperty("message").GetString());
        Assert.Equal(0, none.GetProperty("projects").GetProperty("count").GetInt32());

        await using var above = new McpTestClient(this.directory);
        var (listed, listedText) = await above.TryAsync(new { project = "Missing.kimiproj" });
        Assert.Equal("Input not found: " + this.At("Missing.kimiproj"), listed.GetProperty("message").GetString());
        Assert.Equal(["App/App.kimiproj", "Bad/Bad.kimiproj", "Other/Other.kimiproj", "Outside/Far/Far.kimiproj"], listed.GetProperty("projects").GetProperty("items").EnumerateArray().Select(x => Path.GetRelativePath(this.directory, x.GetString()!).Replace('\\', '/')));
        Assert.Contains($"not to the end: 4 project files found; folders and project files that could not be read: 1, the first {this.Spelled("Bad/Bad.kimiproj")}.", listedText, StringComparison.Ordinal);
    }

    // The target is the project's one, else this machine's; what the project does not name is refused with what it does, and case counts.
    [Fact]
    public async Task TheTargetIsTheProjectsOrItsListIsGiven()
    {
        this.Project("Both", Both, ("main.kimi", "#if linux\n    " + Broken));
        this.Project("None", "Targets={\"a\" \"b\"}", ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        var (needed, _) = await client.TryAsync(new { project = "None" });
        Assert.Equal("TargetNeeded", Refusal(needed, "target"));
        Assert.Equal(["a", "b"], needed.GetProperty("targets").EnumerateArray().Select(static x => x.GetString()));

        var (unknown, text) = await client.TryAsync(new { project = "Both", target = Target.ToUpperInvariant() });
        Assert.Equal("UnknownTarget", Refusal(unknown, "target"));
        Assert.Contains($"\"{Target.ToUpperInvariant()}\"; names are compared with their case.", text, StringComparison.Ordinal);
        Assert.Contains($"Its targets: {Target}, {Linux}.", text, StringComparison.Ordinal);

        var (linux, _) = await client.TryAsync(new { project = "Both", target = Linux });
        Assert.False(linux.GetProperty("accepted").GetBoolean());
        Assert.Equal(["Target " + Target, "Execution "], NotChecked(linux));
        if (TargetProfile.Host == TargetProfile.Windows)
        {
            var (host, _) = await client.TryAsync(new { project = "Both" });
            Assert.True(host.GetProperty("accepted").GetBoolean());
            Assert.Equal(["Target " + Linux, "Execution "], NotChecked(host));
            Assert.Equal(["Execution "], NotChecked((await client.TryAsync(new { project = this.Write("Lone/lone.kimi", "let x = 1\n_ = x\n") })).Json));
        }

        Assert.True((await client.TryAsync(new { project = "Lone/lone.kimi", target = Linux })).Json.GetProperty("accepted").GetBoolean() || TargetProfile.Host != TargetProfile.Windows);
    }

    // An argument that try does not have, or a value that one cannot have, is refused by its name, before anything is read; so no argument is passed over.
    [Theory]
    [InlineData("{\"since\":\"0123456789ab\"}", "UnknownArgument", "since")]
    [InlineData("{\"from\":\"0123456789a\"}", "BadArgument", "from")]
    [InlineData("{\"edits\":[]}", "BadArgument", "edits")]
    [InlineData("{\"Project\":\"App\"}", "UnknownArgument", "Project")]
    [InlineData("{\"project\":1}", "BadArgument", "project")]
    [InlineData("{\"project\":null}", "BadArgument", "project")]
    [InlineData("{\"target\":[]}", "BadArgument", "target")]
    [InlineData("{\"debug\":\"true\"}", "BadArgument", "debug")]
    [InlineData("{\"mode\":\"product\"}", "BadArgument", "mode")]
    [InlineData("{\"base\":\"0123456789a\"}", "BadArgument", "base")]
    [InlineData("{\"base\":\"0123456789AB\"}", "BadArgument", "base")]
    [InlineData("{\"base\":\"0123456789ab\",\"start\":\"diagnostics:0\"}", "BadArgument", "start")]
    [InlineData("{\"base\":\"0123456789ab\",\"start\":\"diagnostics\"}", "BadArgument", "start")]
    [InlineData("{\"base\":\"0123456789ab\",\"start\":\"errors:1\"}", "BadArgument", "start")]
    [InlineData("{\"base\":\"0123456789ab\",\"start\":\"diagnostics:99999999999\"}", "BadArgument", "start")]
    [InlineData("{\"start\":\"diagnostics:1\"}", "StartWithoutBase", "start")]
    public async Task AWrongArgumentIsRefusedByItsName(string arguments, string reason, string argument)
    {
        await using var client = new McpTestClient(this.At("nowhere"));
        var (json, _) = McpTestClient.Read(await client.AskAsync("tools/call", "\"name\":\"try\",\"arguments\":" + arguments));
        Assert.Equal(reason, Refusal(json, argument));
    }

    // Right after the client wrote, without a watch: each answer reads the files anew, says what differs from the one before it that did, and that nothing does.
    [Fact]
    public async Task EachAnswerSaysWhatChangedSinceTheLast()
    {
        this.Project("App", Tested, ("main.kimi", Valid), ("t.kimi", Tests));
        await using var client = new McpTestClient(this.directory);
        var (first, firstText) = await client.TryAsync(new { project = "App" });
        Assert.True(first.GetProperty("accepted").GetBoolean());
        Assert.False(first.TryGetProperty("changed", out _));
        Assert.DoesNotContain("CHANGED", firstText, StringComparison.Ordinal);

        this.Write("App/main.kimi", Broken + Valid);
        this.Write("App/new.kimi", "func three() -> i32 => 3\n");
        var (second, _) = await client.TryAsync(new { project = "App" });
        Assert.False(second.GetProperty("accepted").GetBoolean());
        Assert.Equal((Number(first), 2), (second.GetProperty("changed").GetProperty("since").GetString(), second.GetProperty("changed").GetProperty("count").GetInt32()));
        Assert.Equal(["main.kimi Changed", "new.kimi Added"], Changed(second));

        var (third, thirdText) = await client.TryAsync(new { project = "App" });
        Assert.Equal(Number(second), Number(third));
        Assert.Empty(Changed(third));
        Assert.Contains($"\nCHANGED since state {Number(second)}, the last one shown as the disk's now: none.\n", thirdText, StringComparison.Ordinal);

        // An earlier state is what it was, and what was asked for in between is no state of the disk to compare with.
        var (old, oldText) = await client.TryAsync(new { project = "App", @base = Number(first) });
        Assert.True(old.GetProperty("accepted").GetBoolean());
        Assert.False(old.TryGetProperty("changed", out _));
        Assert.Contains("as you saw it before; its files were not read again, so a later change is not in it.", oldText, StringComparison.Ordinal);
        this.Write("App/main.kimi", Valid);
        File.Delete(this.At("App/new.kimi"));
        var (back, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal((Number(first), Number(second)), (Number(back), back.GetProperty("changed").GetProperty("since").GetString()));
        Assert.Equal(["main.kimi Changed", "new.kimi Removed"], Changed(back));
        Assert.True(back.GetProperty("accepted").GetBoolean());
    }

    // The same files with the other setting, whatever changed since; and where the code asks for it, the answer says that the other side was not checked.
    [Fact]
    public async Task ASettingIsCheckedOnTheSameState()
    {
        this.Project("App", string.Empty, ("main.kimi", "#if debug\n    " + Broken));
        await using var client = new McpTestClient(this.directory);
        await client.TryAsync(new { project = "App" });
        var (release, _) = await client.TryAsync(new { project = "App" }); // Asked twice, it is one state, which its number names alone.
        Assert.True(release.GetProperty("accepted").GetBoolean());
        Assert.Equal(["Debug true", "Execution "], NotChecked(release));
        this.Write("App/main.kimi", Valid);
        var (debug, _) = await client.TryAsync(new { project = "App", @base = Number(release), debug = true });
        Assert.False(debug.GetProperty("accepted").GetBoolean());
        Assert.Equal(["Debug false", "Execution "], NotChecked(debug));
        Assert.Equal((Number(release), false), (Number(debug), debug.GetProperty("state").GetProperty("now").GetBoolean()));
        Assert.Equal(["Execution "], NotChecked((await client.TryAsync(new { project = "App", debug = true })).Json));
    }

    // SPEC 23.2.3: accepted only if every unit is; a record that both units give is one entry with both, and the numbers are of entries.
    [Fact]
    public async Task TheTestsAreCheckedBesideTheProduct()
    {
        this.Project("App", Tested, ("main.kimi", Valid), ("t.kimi", Tests + Broken));
        await using var client = new McpTestClient(this.directory);
        var (tests, _) = await client.TryAsync(new { project = "App" });
        Assert.False(tests.GetProperty("accepted").GetBoolean());
        Assert.Equal(["Product True 0", "Test False 1"], Units(tests));
        Assert.Equal(["Product True 0"], Units((await client.TryAsync(new { project = "App", mode = "Product" })).Json));
        Assert.Equal(["Mode Test", "Execution "], NotChecked((await client.TryAsync(new { project = "App", mode = "Product" })).Json));
        Assert.Equal(["Mode Product", "Execution "], NotChecked((await client.TryAsync(new { project = "App", mode = "Test" })).Json));

        this.Write("App/main.kimi", Valid + Broken.Replace("two", "three", StringComparison.Ordinal));
        var (both, text) = await client.TryAsync(new { project = "App" });
        Assert.Equal((2, 2), (both.GetProperty("errors").GetInt32(), both.GetProperty("diagnostics").GetProperty("count").GetInt32()));
        Assert.Equal(["main.kimi Product Test", "t.kimi Test"], Items(both, "diagnostics").Select(static x => $"{x.GetProperty("at").GetProperty("file")} {string.Join(' ', x.GetProperty("units").EnumerateArray())}"));
        Assert.Contains("REJECTED: 2 errors, 0 warnings.", text, StringComparison.Ordinal);

        File.Delete(this.At("App/t.kimi"));
        this.Project("App", string.Empty, ("main.kimi", Valid));
        var (none, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal("No", none.GetProperty("tests").GetString());
        Assert.False(tests.TryGetProperty("tests", out _));

        // Only the Product's check looks for a #Test, so a Test unit alone that was accepted may have had none.
        var (alone, aloneText) = await client.TryAsync(new { project = "App", mode = "Test" });
        Assert.Equal((true, "Unknown"), (alone.GetProperty("accepted").GetBoolean(), alone.GetProperty("tests").GetString()));
        Assert.Contains("\nTests: whether the project has any is not known.\n", aloneText, StringComparison.Ordinal);
        Assert.Equal(["Execution "], NotChecked(none));
    }

    // The projects that use this one are looked for by each answer that begins at its beginning, so one that is new is named; a project file that cannot be
    // read makes the list not whole.
    [Fact]
    public async Task ProjectsThatUseThisOneAreNamed()
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        var (alone, text) = await client.TryAsync(new { project = "Lib" });
        Assert.Equal(["Execution "], NotChecked(alone));
        Assert.Contains($"below {this.Spelled(string.Empty)} (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.", text, StringComparison.Ordinal);

        var app = this.Project("App", "Dependencies={" + Lib + "}", ("main.kimi", Valid));
        this.Write("Bad/Bad.kimiproj", "Targets={");
        var (used, _) = await client.TryAsync(new { project = "Lib", @base = Number(alone) });
        Assert.Equal(["Project " + this.Spelled("App/App.kimiproj"), "Execution "], NotChecked(used));
        Assert.False(used.GetProperty("lookedBelow").GetProperty("toTheEnd").GetBoolean());
        Assert.Equal((1, this.Spelled("Bad/Bad.kimiproj")), (used.GetProperty("lookedBelow").GetProperty("unread").GetInt32(), used.GetProperty("lookedBelow").GetProperty("firstUnread").GetString()));

        // A continuation shows more of the answer that was begun, so it does not say otherwise.
        File.Delete(app);
        var (more, _) = await client.TryAsync(new { project = "Lib", @base = Number(alone), start = "notChecked:1" });
        Assert.Equal(NotChecked(used), NotChecked(more));
    }

    // Eight states over all projects, by the order of the requests: the ninth releases the one that was asked for longest ago and says so.
    [Fact]
    public async Task EightStatesAreKept()
    {
        this.Project("A", string.Empty, ("main.kimi", Valid));
        this.Project("B", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        var numbers = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            this.Write($"{(i < 7 ? "A" : "B")}/main.kimi", $"func f() -> i32 => {i}\n");
            var (json, _) = await client.TryAsync(new { project = i < 7 ? "A" : "B" });
            Assert.False(json.TryGetProperty("released", out _));
            numbers.Add(Number(json));
        }

        await client.TryAsync(new { project = "A", @base = numbers[0] }); // Now the second is the one asked for longest ago.
        this.Write("A/main.kimi", "func f() -> i32 => 8\n");
        var (ninth, text) = await client.TryAsync(new { project = "A" });
        var gone = Assert.Single(ninth.GetProperty("released").EnumerateArray());
        Assert.Equal((this.Spelled("A/A.kimiproj"), numbers[1]), (gone.GetProperty("project").GetString(), gone.GetProperty("number").GetString()));
        Assert.Contains($"No longer kept: state {numbers[1]} of {this.Spelled("A/A.kimiproj")}.", text, StringComparison.Ordinal);

        // A number that is not kept says so, for a continuation too, and what is; a failure changes nothing that is kept.
        foreach (var arguments in new object[] { new { project = "A", @base = numbers[1] }, new { project = "A", @base = numbers[1], start = "diagnostics:1" } })
        {
            var (kept, _) = await client.TryAsync(arguments);
            Assert.Equal("NoLongerKept", kept.GetProperty("failure").GetString());
            Assert.Equal([Number(ninth), numbers[0], numbers[6], numbers[5], numbers[4], numbers[3], numbers[2]], kept.GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString()));
        }

        Assert.True((await client.TryAsync(new { project = "A", @base = numbers[0] })).Json.GetProperty("accepted").GetBoolean());

        // Another project's state is told with its project, also where no project was named.
        foreach (var arguments in new object[] { new { project = "A", @base = numbers[7] }, new { @base = numbers[7] } })
        {
            var (other, _) = await client.TryAsync(arguments);
            Assert.Contains(other.GetProperty("states").EnumerateArray(), x => x.GetProperty("project").GetString() == this.Spelled("B/B.kimiproj") && x.GetProperty("number").GetString() == numbers[7]);
        }
    }

    // With its last state a project is forgotten, so its next answer has nothing to compare with.
    [Fact]
    public async Task AProjectIsForgottenWithItsLastState()
    {
        this.Project("A", string.Empty, ("main.kimi", Valid));
        this.Project("B", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "A" });
        for (var i = 0; i < 8; i++)
        {
            this.Write("B/main.kimi", $"func f() -> i32 => {i}\n");
            Assert.Equal(i == 7, (await client.TryAsync(new { project = "B" })).Json.TryGetProperty("released", out _));
        }

        var (again, _) = await client.TryAsync(new { project = "A" });
        Assert.Equal(Number(first), Number(again));
        Assert.False(again.TryGetProperty("changed", out _));
    }

    // A state outlives its files: its answers go on, by the request that an answer named, when the folder is gone.
    [Fact]
    public async Task AStateOutlivesItsFolder()
    {
        this.Project("App", string.Empty, ("main.kimi", Broken));
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "App" });
        Directory.Delete(this.At("App"), true);
        var (files, _) = await client.TryAsync(Next(first.GetProperty("files")));
        Assert.Equal(2, files.GetProperty("files").GetProperty("items").GetArrayLength());
        var (debug, _) = await client.TryAsync(new { project = first.GetProperty("project").GetString(), @base = Number(first), debug = true });
        Assert.False(debug.GetProperty("accepted").GetBoolean());
        Assert.Equal("NoProject", Refusal((await client.TryAsync(new { project = "App" })).Json, "project"));
    }

    // A place that the answer does not have is refused, never answered with an empty list.
    [Theory]
    [InlineData("diagnostics:2")]
    [InlineData("notChecked:2")]
    [InlineData("changed:1")]
    [InlineData("files:3")]
    public async Task APlaceBehindTheEndIsRefused(string start)
    {
        this.Project("App", string.Empty, ("main.kimi", Broken));
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal("StartPastTheEnd", Refusal((await client.TryAsync(new { project = "App", @base = Number(first), start })).Json, "start"));
    }

    // A long answer is cut at an entry, the same in both forms, and its continuations give the rest: every entry once, in the order of the whole. The state may
    // have changed on the disk since, and the comparison that the answer began with stays.
    [Fact]
    public async Task ALongAnswerIsCutAndGoesOn()
    {
        const int errors = 130;
        this.Project("App", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        await client.TryAsync(new { project = "App" });
        this.Write("App/main.kimi", string.Concat(Enumerable.Range(0, errors).Select(static i => $"func f{i}(value: i32) -> bool => value + {i}\n")));
        var (part, text) = await client.TryAsync(new { project = "App" });
        Assert.StartsWith("PART of an answer, cut at 20,000 characters. Here: NOT CHECKED (all 1), DIAGNOSTICS (1 to ", text, StringComparison.Ordinal);
        this.Write("App/main.kimi", Valid);
        var lines = new List<int>();
        var changed = new List<string>();
        for (var parts = 1; ; parts++)
        {
            Assert.Equal(errors, part.GetProperty("diagnostics").GetProperty("count").GetInt32());
            lines.AddRange(Items(part, "diagnostics").Select(static x => x.GetProperty("at").GetProperty("line").GetInt32()));
            changed.AddRange(Changed(part));
            if (!part.GetProperty("part").TryGetProperty("next", out var next))
            {
                Assert.InRange(parts, 3, 9);
                Assert.Contains("This is the last part.", text, StringComparison.Ordinal);
                break;
            }

            (part, text) = await client.TryAsync(next);
            Assert.StartsWith("NEXT PART", text, StringComparison.Ordinal);
            Assert.False(part.GetProperty("notChecked").TryGetProperty("items", out _));
        }

        Assert.Equal(Enumerable.Range(1, errors), lines);
        Assert.Equal(["main.kimi Changed"], changed);
    }

    // A line of 100,000 characters is shown around its place, in a related place too.
    [Fact]
    public async Task ALongLineIsShownAroundItsPlace()
    {
        var blank = new string(' ', 50_000);
        this.Project("App", string.Empty, ("main.kimi", Lent.Replace("total = 2", $"total{blank}= 2{blank}", StringComparison.Ordinal).Replace("let read = ", $"let read ={blank}", StringComparison.Ordinal)));
        await using var client = new McpTestClient(this.directory);
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Contains("…                                        total@ref", text, StringComparison.Ordinal);
        Assert.InRange(text.Length, 500, 3_000);
        Assert.All(Items(json, "diagnostics"), static x => Assert.Equal(["borrow", "loan"], x.GetProperty("related").EnumerateArray().Select(static y => y.GetProperty("role").GetString())));
    }

    // The whole text of a rejected project after a change, as an AI reads it.
    [Fact]
    public async Task ARejectedProjectReadsSo()
    {
        this.Project("App", Tested, ("main.kimi", Lent.Replace("f()", "f(name: string)", StringComparison.Ordinal) + "    let kept = name\n    _ = kept@move\n"), ("t.kimi", "#Test\nfunc works()\n    $expect(1 == true)\n"));
        await using var client = new McpTestClient(this.directory);
        await client.TryAsync(new { project = "App" });
        this.Write("App/App.kimiproj", $"OutputKind=\"Library\" {Both} {Tested}");
        var (_, text) = await client.TryAsync(new { project = "App", target = Target });
        Assert.Equal(
            """
            REJECTED: 3 errors, 0 warnings.
            State #2: the files on the disk now.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: rejected, 2 errors, 0 warnings.
            Test: rejected, 3 errors, 0 warnings.

            NOT CHECKED (2):
            - Target x86_64-unknown-linux-musl.
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            DIAGNOSTICS (3), each once, with the units that gave it:
            1. error ComparisonLoanConflict_Kd, Language, in Product and Test
            main.kimi:4:5 to 4:14
            This operation conflicts with an active loan
            4 |     total = 2
              |     ^^^^^^^^^
            borrow: main.kimi:3:16 to 3:25, borrow that created the loan
            3 |     let read = total@ref
              |                ^^^^^^^^^
            loan: main.kimi:5:17 to 5:21, later use of the value retaining the conflicting loan
            5 |     let again = read@copy
              |                 ^^^^

            2. error TransferRequired_Kd, Language, in Product and Test
            main.kimi:7:16 to 7:20
            A bare Place is never moved; @move is the only spelling that transfers it
            7 |     let kept = name
              |                ^^^^ name cannot be read as a Copy value
            facts: target = name
            repair Repair.Transfer: Append @move to transfer name to the binding kept (place = name, target = the binding kept)
              main.kimi:7:20 to 7:20: insert '@move'
              verified: Take
              requires: UsageLegality, the edited operation and every later use of name satisfy the initialization, Loan and lifetime conditions
              as an edit: {"repair":"#2:x86_64-pc-windows-msvc:false:Product:2:1"}

            3. error TypeMismatch_Kd, Language, in Test
            t.kimi:3:13 to 3:14
            Values must be of the same type
            3 |     $expect(1 == true)
              |             ^ expected bool, found integer literal
            facts: actual = integer literal, expected = bool

            CHANGED (1) since state #1, the last one shown as the disk's now:
            App.kimiproj: changed

            FILES READ (3): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","target":"x86_64-pc-windows-msvc","base":"#2","start":"files:1"}

            """.ReplaceLineEndings("\n"),
            this.Neutral(text));
    }

    // A lone .kimi and a Blocked project, whose tests stand in no unit; the files are listed with the bytes' own hashes.
    [Fact]
    public async Task ABlockedProjectReadsSo()
    {
        var project = this.Project("App", "Targets={}", ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Equal(
            """
            NOT ACCEPTED (Blocked): for a unit marked Blocked below, an input or the configuration could not be established, so that unit was not checked. 1 error, 0 warnings.
            State #1: the files on the disk now.
            Project C:/work/App/App.kimiproj, no target, Debug false. Files are named from C:/work/App.
            Product: Blocked, 1 error, 0 warnings.
            Tests: whether the project has any is not known.

            NOT CHECKED (3):
            - Test: whether the project has tests is not known.
            - Debug true. Whether it selects other code is not known.
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            DIAGNOSTICS (1):
            1. error ProjectPreparationFailed_Kd, Input, in Product
            App.kimiproj
            Project preparation failed
            note: At least one compilation target must be configured.

            FILES READ (1): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#1","start":"files:1"}

            """.ReplaceLineEndings("\n"),
            this.Neutral(text));
        var file = Assert.Single(Items((await client.TryAsync(Next(json.GetProperty("files")))).Json, "files"));
        Assert.Equal(("App.kimiproj", Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(project)))), (file.GetProperty("file").GetString(), file.GetProperty("sha256").GetString()));
    }

    private static JsonElement Next(JsonElement list) => list.GetProperty("next");

    private static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

    private static IEnumerable<JsonElement> Items(JsonElement json, string list) => json.TryGetProperty(list, out var found) && found.TryGetProperty("items", out var items) ? items.EnumerateArray() : [];

    private static string[] Changed(JsonElement json) => [.. Items(json, "changed").Select(static x => $"{x.GetProperty("file")} {x.GetProperty("change")}")];

    private static string[] NotChecked(JsonElement json) => [.. Items(json, "notChecked").Select(static x => $"{x.GetProperty("what")} {(x.TryGetProperty("name", out var name) ? name : null)}")];

    private static string[] Units(JsonElement json) => [.. json.GetProperty("units").EnumerateArray().Select(static x => $"{x.GetProperty("mode")} {x.GetProperty("accepted")} {x.GetProperty("errors")}")];

    private static string? Refusal(JsonElement json, string argument)
    {
        Assert.Equal(("InvalidRequest", argument), (json.GetProperty("failure").GetString(), json.GetProperty("argument").GetString()));
        return json.GetProperty("reason").GetString();
    }

    private static JsonElement Check(string project, JsonElement answer)
        => JsonSerializer.SerializeToElement(
            CheckJsonOutput.Create(new() { Target = answer.TryGetProperty("target", out var target) ? target.GetString()! : string.Empty }, [project], DiskReader.Read, TestContext.Current.CancellationToken),
            DiagnosticJsonContext.Default.CheckDocument);

    private static void DependencyLock(string project)
        => Kimi.DependencyLock.Update(Kimi.DependencyLock.PathForProject(project), Kimi.DependencyResolver.Resolve(project, TestInputs.Disk(), Target, Compilation.CurrentLanguageVersion), TestContext.Current.CancellationToken);

    // The folder as C:/work, and each state by the order in which the text's client met it.
    private string Neutral(string text)
    {
        var numbers = Regex.Matches(text, "\\b[0-9a-f]{12}\\b").Select(static x => x.Value).Distinct().ToList();
        numbers.Sort((x, y) => text.LastIndexOf(x, StringComparison.Ordinal).CompareTo(text.LastIndexOf(y, StringComparison.Ordinal))); // The state compared with stands above the last request.
        return numbers.Select(static (x, i) => (x, i)).Aggregate(text.Replace(this.Spelled(string.Empty), "C:/work", StringComparison.Ordinal), static (x, y) => x.Replace(y.x, "#" + (y.i + 1), StringComparison.Ordinal));
    }

    private string At(string file) => Path.GetFullPath(Path.Combine(this.directory, file));

    private string Spelled(string file) => this.At(file).Replace('\\', '/');

    private string Project(string name, string settings, params (string File, string Text)[] sources)
    {
        foreach (var (file, text) in sources)
        {
            this.Write($"{name}/{file}", text);
        }

        var kind = settings.Contains("OutputKind=", StringComparison.Ordinal) ? string.Empty : "OutputKind=\"Library\" ";
        var targets = settings.Contains("Targets=", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{Target}\"}} ";
        return this.Write($"{name}/{Path.GetFileName(name)}.kimiproj", kind + targets + settings);
    }

    private string Write(string file, string text)
    {
        var path = this.At(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }
}
