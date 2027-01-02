// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using Kimi.Compiler;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The request by which a candidate's tests are run, as an answer of `try` hands it out, and the documents that it names: who is asked to allow the call sees each document that the program has
// otherwise than the files (DECISIONS Q189).
public sealed class McpRunRequestTest : IAsyncLifetime
{
    private const string Works = "#Test\nfunc works() => $expect(true)\n";
    private const string Settings = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"}";
    private const string NotHere = "The host runs the Windows target's executables.";

    private readonly string directory = Directory.CreateTempSubdirectory("kimi-request-").FullName;
    private readonly McpTestClient client;

    public McpRunRequestTest()
    {
        this.client = new(this.directory);
        this.Write("App.kimiproj", Settings);
        this.Write("main.kimi", Works);
        this.Write("A.kimi", "// 0\n");
        this.Write("B.kimi", "// 0\n");
    }

    public ValueTask InitializeAsync() => default;

    public async ValueTask DisposeAsync()
    {
        await this.client.DisposeAsync();
        Directory.Delete(this.directory, true);
    }

    // It stands before the one to write the candidate, and only where the tests could run: on an accepted candidate, of a target of this machine.
    [Fact]
    public async Task AnAcceptedCandidateHandsItsRequestOut()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var s0 = await this.State();
        var (json, text) = await this.Edit(s0, [Change("B.kimi", 1), new { document = "new.kimi", create = "// 1\n" }, new { document = "A.kimi", delete = true }]);
        var request = $$"""{"project":"{{this.directory.Replace('\\', '/')}}/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"{{Number(json)}}","documents":["A.kimi","B.kimi","new.kimi"]}""";
        Assert.Equal(request, json.GetProperty("run").GetRawText());
        Assert.Contains($"\n\nTo run its tests call run with {request}\n\nTo write this candidate to the files call apply with {{", text, StringComparison.Ordinal);

        Assert.True((await this.Edit(s0, [Change("B.kimi", 1)], debug: true)).Json.GetProperty("run").GetProperty("debug").GetBoolean());
        Assert.False((await this.client.TryAsync()).Json.TryGetProperty("run", out _)); // The files.
        Assert.False((await this.Edit(s0, [Change("B.kimi", 0)])).Json.GetProperty("run").TryGetProperty("documents", out _)); // Nothing is otherwise.
        Assert.False((await this.Edit(s0, [new { document = "B.kimi", content = "func f() -> i32 => none\n" }])).Json.TryGetProperty("run", out _)); // Rejected.
        Assert.False((await this.Edit(s0, [Change("B.kimi", 1)], "x86_64-unknown-linux-musl")).Json.TryGetProperty("run", out _));
        Assert.False((await this.Edit(s0, [new { document = "main.kimi", content = string.Empty }])).Json.TryGetProperty("run", out _)); // No tests.
    }

    // Without tests the program is handed out, where the project has one that this machine runs; with tests these are.
    [Fact]
    public async Task ACandidateWithoutTestsHandsItsProgramOut()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        this.Write("App.kimiproj", Settings.Replace("Library", "Application", StringComparison.Ordinal));
        this.Write("main.kimi", "Console.writeLine(\"here\")\n");
        var s0 = await this.State();
        var (json, text) = await this.Edit(s0, [Change("B.kimi", 1)]);
        var request = $$"""{"project":"{{this.directory.Replace('\\', '/')}}/App.kimiproj","kind":"program","target":"x86_64-pc-windows-msvc","at":"{{Number(json)}}","documents":["B.kimi"]}""";
        Assert.Equal(request, json.GetProperty("run").GetRawText());
        Assert.Contains($"\n\nTo run its program call run with {request}\n\nTo write this candidate to the files call apply with {{", text, StringComparison.Ordinal);
        Assert.False((await this.Edit(s0, [Change("B.kimi", 1)], "x86_64-unknown-linux-musl")).Json.TryGetProperty("run", out _));
        Assert.Equal("test", (await this.Edit(s0, [new { document = "B.kimi", content = Works }])).Json.GetProperty("run").GetProperty("kind").GetString());
    }

    // A candidate that is made once more in another way keeps what it had and gets what is otherwise now: behind an apply, which the user took back, both documents are otherwise, and both are named.
    [Fact]
    public async Task ACandidateThatIsMadeAgainNamesAllThatIsOtherwise()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var s0 = await this.State();
        var (first, _) = await this.Edit(s0, [Change("A.kimi", 1)]);
        Assert.Equal(["A.kimi"], Documents(first));
        Assert.Equal("Applied", (await this.client.ApplyAsync(first.GetProperty("apply"))).Json.GetProperty("applied").GetString());
        JsonElement second;
        using (File.Open(Path.Combine(this.directory, "A.kimi"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) // An editor that is saving is not in the way.
        {
            (second, _) = await this.Edit(Number(first), [Change("B.kimi", 1)]);
        }

        Assert.Equal(["B.kimi"], Documents(second));
        this.Write("A.kimi", "// 0\n"); // The user takes it back.
        Assert.Equal(s0, await this.State());
        var (again, _) = await this.Edit(s0, [Change("A.kimi", 1), Change("B.kimi", 1)]);
        Assert.Equal((Number(second), "A.kimi B.kimi"), (Number(again), string.Join(' ', Documents(again))));
        Assert.Equal(["A.kimi", "B.kimi"], Documents((await this.client.TryAsync(new { project = "App.kimiproj", @base = Number(second) })).Json)); // Without edits.

        // The other way round: what the shorter way to it does not show stays named.
        (again, _) = await this.Edit(s0, [Change("A.kimi", 2)]);
        var (both, _) = await this.Edit(s0, [Change("A.kimi", 2), Change("B.kimi", 2)]);
        Assert.Equal("Applied", (await this.client.ApplyAsync(again.GetProperty("apply"))).Json.GetProperty("applied").GetString());
        (second, _) = await this.Edit(Number(again), [Change("B.kimi", 2)]);
        Assert.Equal((Number(both), "A.kimi B.kimi"), (Number(second), string.Join(' ', Documents(second))));
    }

    // A text that the user took back, or changed, before a candidate is made with it runs by its name alone: where an answer has shown that, where none has, and where the edits go on from a state of
    // the files. What was only looked at is not told, so the next answer on the files names it.
    [Theory]
    [InlineData("changed and shown")]
    [InlineData("taken back and shown")]
    [InlineData("taken back")]
    [InlineData("taken back behind a state of the files")]
    public async Task WhatStandsInNoFileIsNamed(string way)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var @base = await this.State();
        var s0 = @base;
        if (way == "changed and shown")
        {
            this.Write("A.kimi", "// The user's.\n");
        }
        else
        {
            var (first, _) = await this.Edit(@base, [Change("A.kimi", 1)]);
            Assert.Equal("Applied", (await this.client.ApplyAsync(first.GetProperty("apply"))).Json.GetProperty("applied").GetString());
            @base = Number(first);
            if (way.EndsWith("files", StringComparison.Ordinal))
            {
                this.Write("C.kimi", "// The user's.\n");
                @base = await this.State();
            }

            this.Write("A.kimi", "// 0\n");
        }

        if (way.EndsWith("shown", StringComparison.Ordinal))
        {
            Assert.Equal(way != "changed and shown", s0 == await this.State());
        }

        Assert.Equal(["A.kimi", "B.kimi"], Documents((await this.Edit(@base, [Change("B.kimi", 1)])).Json));
        var changed = (await this.client.TryAsync(new { project = "App.kimiproj" })).Json.GetProperty("changed");
        Assert.Equal(way.EndsWith("shown", StringComparison.Ordinal) ? 0 : 1, changed.GetProperty("count").GetInt32());
    }

    // The files as they were last read speak of no source where their project file does not load: what stands on the disk as the candidate has it is not named for that.
    [Fact]
    public async Task BehindAProjectFileThatDoesNotLoadOnlyWhatIsOtherwiseIsNamed()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var s0 = await this.State();
        this.Write("App.kimiproj", Settings + " Alias={\"\"}");
        await this.State();
        Assert.Equal(["App.kimiproj", "B.kimi"], Documents((await this.Edit(s0, [Change("B.kimi", 1)])).Json));
    }

    // The same request stays right behind an apply of the candidate and the user's edit of another file; what a later step undoes is no more otherwise.
    [Fact]
    public async Task AChainNamesWhatItHasOtherwiseThanItsBeginning()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var s0 = await this.State();
        var (first, _) = await this.Edit(s0, [Change("A.kimi", 1)]);
        var (second, _) = await this.Edit(Number(first), [Change("B.kimi", 1)]);
        Assert.Equal(["A.kimi", "B.kimi"], Documents(second));
        var (third, _) = await this.Edit(Number(second), [Change("A.kimi", 0)]);
        Assert.Equal(["B.kimi"], Documents(third));
        this.Write("C.kimi", "// The user's.\n");
        Assert.NotEqual(s0, await this.State());
        Assert.Equal("Applied", (await this.client.ApplyAsync(second.GetProperty("apply"))).Json.GetProperty("applied").GetString());
        Assert.Equal(["A.kimi", "B.kimi"], Documents((await this.client.TryAsync(new { project = "App.kimiproj", @base = Number(second) })).Json));
    }

    // A candidate that gives back what stood before, and what is made of it: the files were C, the user made S1 of them, and the edits on S1 come to C again. The program has the document otherwise than the files, so it is
    // named, until the files have it again.
    [Fact]
    public async Task ACandidateThatStoodBeforeNamesWhatItGivesBack()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var stood = await this.State();
        this.Write("A.kimi", "// 1\n");
        var s1 = await this.State();
        var (back, _) = await this.Edit(s1, [Change("A.kimi", 0)]);
        Assert.Equal((stood, "A.kimi"), (Number(back), string.Join(' ', Documents(back))));
        Assert.Equal(["A.kimi"], Documents((await this.client.TryAsync(new { project = "App.kimiproj", @base = stood })).Json));
        Assert.Equal(["A.kimi", "B.kimi"], Documents((await this.Edit(stood, [Change("B.kimi", 1)])).Json));
        this.Write("A.kimi", "// 0\n"); // The user gives it back: from here on the files have it.
        Assert.Equal(stood, await this.State());
        Assert.Equal(["B.kimi"], Documents((await this.Edit(stood, [Change("B.kimi", 2)])).Json));
    }

    // Where the state from which the edits began is let go, the list goes on from what the base had: the candidate was made from S0 first, which is gone, and now it comes from S1, where the user has
    // changed two other documents, which the edits give back one after the other.
    [Fact]
    public async Task AChainWhoseBeginningIsGoneKeepsItsNames()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        this.Write("D.kimi", "// 0\n");
        var s0 = await this.State();
        var (first, _) = await this.Edit(s0, [Change("A.kimi", 1)]);
        this.Write("D.kimi", "// 1\n");
        this.Write("B.kimi", "// 1\n");
        var s1 = await this.State();
        var other = this.Other();
        for (var i = 0; i < 7; i++)
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(other)!, "main.kimi"), $"// {i}\n");
            await this.client.TryAsync(new { project = other });
        }

        Assert.Equal("NoLongerKept", (await this.client.TryAsync(new { project = "App.kimiproj", @base = s0 })).Json.GetProperty("failure").GetString());
        var (back, _) = await this.Edit(s1, [Change("D.kimi", 0)]);
        var (second, _) = await this.Edit(Number(back), [Change("A.kimi", 1), Change("B.kimi", 0)]);
        Assert.Equal((Number(first), "A.kimi B.kimi D.kimi"), (Number(second), string.Join(' ', Documents(second))));
    }

    // Four proposals, each with both requests at their longest, fit one answer; a longer list is told by its number.
    [Theory]
    [InlineData(40, true)]
    [InlineData(90, false)]
    public async Task EachOfFourProposalsHasItsRequest(int count, bool fits)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        string[] files = [.. Enumerable.Range(0, count).Select(static i => $"document{i:000}.kimi")];
        Array.ForEach(files, x => this.Write(x, "// 0\n"));
        var s0 = await this.State();
        var (json, text) = await this.client.TryAsync(new { project = "App.kimiproj", @base = s0, edits = Enumerable.Range(1, 4).Select(i => files.Select(x => Change(x, i))) });
        var proposals = json.GetProperty("proposals").EnumerateArray().ToArray();
        Assert.Equal(4, proposals.Length);
        Assert.All(proposals, x => Assert.Equal((fits, !fits, true), (x.TryGetProperty("run", out _), x.TryGetProperty("noRun", out _), x.TryGetProperty("apply", out _))));
        Assert.All(proposals, x => Assert.Contains(fits ? $"\n\nTo run its tests call run with {x.GetProperty("run").GetRawText()}\n" : $"\n\nThe request to run its tests names {count} documents, which is too long for an answer. Write it yourself: call run with \"kind\":\"test\", \"at\":\"{Number(x)}\" and all {count} of them in \"documents\".", text, StringComparison.Ordinal));
        Assert.All(proposals.Where(_ => fits), static x => Assert.InRange(x.GetProperty("run").GetRawText().Length, 850, RunArguments.MaximumLength));
    }

    private static object Change(string document, int version) => new { document, content = $"// {version}\n" };

    private static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

    private static string[] Documents(JsonElement json) => [.. json.GetProperty("run").GetProperty("documents").EnumerateArray().Select(static x => x.GetString()!)];

    private async Task<string> State() => Number((await this.client.TryAsync(new { project = "App.kimiproj" })).Json);

    private Task<(JsonElement Json, string Text)> Edit(string @base, object[] edits, string? target = null, bool debug = false)
        => this.client.TryAsync(target is null ? new { project = "App.kimiproj", @base, edits = new[] { edits }, debug } : new { project = "App.kimiproj", @base, edits = new[] { edits }, target });

    // A project of its own, whose states let those of the first one go.
    private string Other()
    {
        var project = Path.Combine(Directory.CreateDirectory(Path.Combine(this.directory, "Other")).FullName, "Other.kimiproj");
        File.WriteAllText(project, Settings);
        return project;
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(this.directory, file), text, new UTF8Encoding(false));
}
