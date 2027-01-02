// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// The list of a project's tests: what the check of its Test unit found, or that it found none because it did not accept the unit.
public sealed partial class McpLookTest
{
    private const string Cart = "public group Cart\n    public func average(sum: i32, count: i32) -> i32 => sum / count\n";

    private const string CartTests = """
        group CartTests
            #Test
            func averageOfTwo() => $expect(Cart.average(4, 2) == 2)

            #Test
            func noDiscount()
                $expect(Cart.average(3, 1) == 3)

            #Test
            func averageOfNothing() => $expect(Cart.average(0, 1) == 0)

        """;

    // The whole text, as an AI reads it.
    [Fact]
    public async Task TheTestsReadSo()
    {
        this.WriteCart(CartTests);
        await using var client = new McpTestClient(this.directory);
        await client.LookAsync(new { project = "Cart" });
        var (json, text) = await client.LookAsync(new { project = "Cart", want = "tests" });
        Assert.Equal(
            """
            CHECKED: the Test unit is accepted in this state, and these are its tests. Nothing was built or run.
            Answer 2. State #: the files on the disk now. No editor was found.
            Project C:/work/Cart/Cart.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/Cart.

            CHANGED on the disk since you were last told: none.

            TESTS (3), by full name, each with the line of its func:
            CartTests.averageOfNothing, tests/cart.kimi:10
            CartTests.averageOfTwo, tests/cart.kimi:3
            CartTests.noDiscount, tests/cart.kimi:6

            """.ReplaceLineEndings("\n"),
            this.Neutral(text));
        Assert.Equal(
            """{"count":3,"items":[{"name":"CartTests.averageOfNothing","file":"tests/cart.kimi","line":10},{"name":"CartTests.averageOfTwo","file":"tests/cart.kimi","line":3},{"name":"CartTests.noDiscount","file":"tests/cart.kimi","line":6}]}""",
            json.GetProperty("tests").GetRawText());
        Assert.Equal(("""{"mode":"Test","outcome":"Completed","accepted":true,"errors":0,"warnings":0}""", true), (json.GetProperty("unit").GetRawText(), json.GetProperty("checked").GetBoolean()));
    }

    // `name` takes a test as `kimi test --filter` does, or as --case does; where the full name takes another one, too, the CaseId stands beside it, and takes it alone.
    [Fact]
    public async Task ATestIsFoundAsARunTakesIt()
    {
        this.WriteCart(CartTests + "\n#Test\nfunc noDiscount() => $expect(true)\n", ("more.kimi", "#Test\nfunc average() => $expect(true)\n\n#Test\nfunc works() => $expect(true)\n"), ("most.kimi", "#Test\nfunc works() => $expect(true)\n"));
        await using var client = new McpTestClient(this.At("Cart"));
        var (_, two) = await client.LookAsync(new { want = "tests", name = "averageOf" });
        Assert.EndsWith("\n\nTESTS whose full name contains averageOf (2 of 7), by full name, each with the line of its func:\nCartTests.averageOfNothing, tests/cart.kimi:10\nCartTests.averageOfTwo, tests/cart.kimi:3\n", two, StringComparison.Ordinal);
        var (_, none) = await client.LookAsync(new { want = "tests", name = "averige" });
        Assert.EndsWith("\n\nTESTS whose full name contains averige: none of 7.\n", none, StringComparison.Ordinal);
        Assert.EndsWith(": none of 7.\n", (await client.LookAsync(new { want = "tests", name = "averageof" })).Text, StringComparison.Ordinal);

        var items = (await client.LookAsync(new { want = "tests" })).Json.GetProperty("tests").GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["CartTests.averageOfNothing", "CartTests.averageOfTwo", "CartTests.noDiscount", "average+", "noDiscount+", "works+", "works+"], items.Select(static x => x.GetProperty("name").GetString() + (x.TryGetProperty("caseId", out _) ? "+" : string.Empty)));
        foreach (var item in items)
        {
            var (id, name) = (item.TryGetProperty("caseId", out var given) ? given.GetString()! : null, item.GetProperty("name").GetString()!);
            var (json, text) = await client.LookAsync(new { want = "tests", name = id ?? name });
            Assert.Equal(item.GetRawText(), Assert.Single(json.GetProperty("tests").GetProperty("items").EnumerateArray()).GetRawText());
            Assert.Contains(id is null ? $"\nTESTS whose full name contains {name} (1 of 7), " : $"\nTESTS with the CaseId {id} (1 of 7), ", text, StringComparison.Ordinal);
            Assert.Contains($"\n{name}, {item.GetProperty("file").GetString()}:{item.GetProperty("line").GetInt32()}{(id is null ? string.Empty : ", CaseId " + id)}\n", text, StringComparison.Ordinal);
        }

        Assert.Contains($"\nTESTS with the CaseId c1-{new string('0', 64)}: none of 7.\n", (await client.LookAsync(new { want = "tests", name = "c1-" + new string('0', 64) })).Text, StringComparison.Ordinal);
    }

    // Where the unit is not accepted the answer never says "none": which tests there are is not known then, with what its check said.
    [Theory]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"}", "#Test\nfunc f() => $expect(1)\n", "rejected", "1 error, 0 warnings")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"t.kimi\" \"t.kimi\"}", "", "Blocked", "1 error, 0 warnings")]
    [InlineData("Targets=", "", "Blocked", "1 error, 0 warnings")]
    [InlineData("OutputKind=\"Library\"", "", "Blocked", "1 error, 0 warnings")]
    public async Task WhichTestsThereAreIsNotKnown(string settings, string source, string verdict, string counts)
    {
        this.Write("App/App.kimiproj", settings);
        this.Write("App/main.kimi", source);
        await using var client = new McpTestClient(this.At("App"));
        var (json, text) = await client.LookAsync(new { want = "tests" });
        Assert.StartsWith($"NOT KNOWN which tests there are: the Test unit is {verdict} in this state, {counts}. DIAGNOSTICS says why.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nDIAGNOSTICS (1), of the Test unit:\n1. error ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TESTS", text, StringComparison.Ordinal);
        Assert.False(json.TryGetProperty("tests", out _));
        Assert.Equal((verdict == "Blocked" ? "Blocked" : "Completed", false, true), (json.GetProperty("unit").GetProperty("outcome").GetString(), json.GetProperty("unit").GetProperty("accepted").GetBoolean(), json.GetProperty("checked").GetBoolean()));
    }

    // No test at all, a warning, and a test that the other Debug setting has: each is said.
    [Fact]
    public async Task WhatIsNotInTheListIsSaid()
    {
        this.WriteCart(string.Empty);
        await using var client = new McpTestClient(this.At("Cart"));
        Assert.EndsWith("\n\nTESTS: none. The accepted Test unit has no #Test.\n", (await client.LookAsync(new { want = "tests" })).Text, StringComparison.Ordinal);

        this.WriteCart("#if debug\n    #Test\n    func onlyInDebug() => $expect(true)\n\n#Test\nfunc always() => $expect(Values.n == 1)\n\ngroup Values\n    func one() -> i32 => 1\n    public let n: i32 = one()\n");
        var (json, text) = await client.LookAsync(new { want = "tests" });
        Assert.StartsWith("CHECKED: the Test unit is accepted in this state with 1 warning, which try shows, and these are its tests. Nothing was built or run.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nNOT CHECKED, where other tests may stand (1):\n- Debug true. The code asks for `debug` or `release`, so other code is selected there.\n", text, StringComparison.Ordinal);
        Assert.Equal(["always"], Names(json));
        Assert.Equal(["always", "onlyInDebug"], Names((await client.LookAsync(new { want = "tests", debug = true })).Json));

        // Under another target of the project, too, whether the code asks for one or not.
        this.Write("Two/Two.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}");
        this.Write("Two/main.kimi", "#if linux\n    #Test\n    func root() => $expect(true)\n\n#Test\nfunc always() => $expect(true)\n");
        (json, text) = await client.LookAsync(new { project = "../Two/Two.kimiproj", want = "tests", target = "x86_64-pc-windows-msvc" });
        Assert.Contains("\nNOT CHECKED, where other tests may stand (1):\n- Target x86_64-unknown-linux-musl.\n", text, StringComparison.Ordinal);
        Assert.Equal(["always"], Names(json));
        Assert.Equal(["always", "root"], Names((await client.LookAsync(new { project = "../Two/Two.kimiproj", want = "tests", target = "x86_64-unknown-linux-musl" })).Json));
    }

    // A dependency's tests are its own; a source of the tests may lie elsewhere, and is named as every file of an answer is.
    [Fact]
    public async Task TheTestsAreTheProjectsOwn()
    {
        this.Write("Lib/Lib.kimiproj", "OutputKind=\"Library\" PackageId=\"lib\" PackageVersion=\"1\" Targets={\"x86_64-pc-windows-msvc\"}");
        this.Write("Lib/lib.kimi", "public group Of\n    public func three() -> i32 => 3\n\n#Test\nfunc ofTheLibrary() => $expect(Of.three() == 3)\n");
        this.Write("App/Shared/shared.kimi", "#Test\nfunc shared() => $expect(Lib.Of.three() == 3)\n");
        this.Write("App/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}} TestSources={\"Shared/shared.kimi\"}");
        this.Write("App/main.kimi", "#Test\nfunc own() => $expect(true)\n");
        var project = this.At("App/App.kimiproj");
        DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        await using var client = new McpTestClient(this.At("App"));
        var (json, text) = await client.LookAsync(new { want = "tests" });
        Assert.Equal(["own", "shared"], Names(json));
        Assert.Equal("own, main.kimi:2\nshared, Shared/shared.kimi:2\n", text.Split(" of its func:\n")[1]);
    }

    // The list of a candidate while the files have another one.
    [Fact]
    public async Task TheListIsOfTheStateThatIsNamed()
    {
        this.WriteCart(CartTests);
        await using var client = new McpTestClient(this.At("Cart"));
        var (files, _) = await client.TryAsync();
        var (project, number) = (files.GetProperty("project").GetString(), files.GetProperty("state").GetProperty("number").GetString());
        var (tried, _) = await client.TryAsync(new { project, @base = number, edits = new[] { new[] { new { declaration = "CartTests.noDiscount", part = "after", @new = "\n    #Test\n    func another() => $expect(true)\n" } } } });
        Assert.True(tried.GetProperty("accepted").GetBoolean());
        var candidate = tried.GetProperty("state").GetProperty("number").GetString()!;
        var (json, text) = await client.LookAsync(new { project, at = candidate, want = "tests" });
        Assert.Equal(["CartTests.another", "CartTests.averageOfNothing", "CartTests.averageOfTwo", "CartTests.noDiscount"], Names(json));
        Assert.Contains($"State {candidate}: a candidate that you made before; no file was changed for it.\n", text, StringComparison.Ordinal);
        Assert.False(json.TryGetProperty("changed", out _));
        Assert.Equal(3, Names((await client.LookAsync(new { want = "tests" })).Json).Length);
    }

    // Many tests stand in parts that join to the whole, each in one of them, whatever has changed since.
    [Fact]
    public async Task ManyTestsGoOnInTheSameState()
    {
        const int count = 800; // More than one answer could hold at the least length of each.
        this.WriteCart(string.Concat(Enumerable.Range(0, count).Select(static i => $"#Test\nfunc t{i:000}() => $expect(true)\n")));
        await using var client = new McpTestClient(this.At("Cart"));
        var (first, text) = await client.LookAsync(new { want = "tests", name = "t" });
        Assert.StartsWith("PART of an answer, cut at 20,000 characters. Here: TESTS (1 to ", text, StringComparison.Ordinal);
        this.WriteCart(string.Empty);
        var parts = await Parts(client, first);
        Assert.InRange(parts.Count, 2, 4);
        Assert.Equal(Enumerable.Range(0, count).Select(static i => $"t{i:000}"), parts.SelectMany(Names));
        Assert.Matches("^tests:[0-9]+$", parts[^1].GetProperty("part").GetProperty("from").GetString());
        Assert.All(parts, static x => Assert.Equal(count, x.GetProperty("tests").GetProperty("count").GetInt32()));
    }

    private static string[] Names(JsonElement json) => [.. json.GetProperty("tests").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("name").GetString()!)];

    // A project with one group and its tests, which the product does not have.
    private void WriteCart(string tests, params (string File, string Text)[] more)
    {
        this.Write("Cart/Cart.kimiproj", $"OutputKind=\"Library\" Targets={{\"x86_64-pc-windows-msvc\"}} TestSources={{\"tests/cart.kimi\" {string.Join(' ', more.Select(static x => $"\"{x.File}\""))}}}");
        this.Write("Cart/Cart.kimi", Cart);
        this.Write("Cart/tests/cart.kimi", tests);
        Array.ForEach(more, x => this.Write("Cart/" + x.File, x.Text));
    }
}
