// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// Settled design 2.4, 6.7: an answer on the disk's state tells every file that stands otherwise than the client was last told of it.
public sealed partial class McpTryTest
{
    // While the project file is broken no state speaks of a source: what changes then is told once it is mended, however many answers came between. One that loads and is
    // refused, here by a test source that it names twice, has the folder listed and no file of it read: a file that is gone is told then.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangeWhileTheProjectFileIsBrokenIsTold(bool loads)
    {
        var project = this.Project("App", string.Empty, ("a.kimi", "// 1\n"), ("b.kimi", "// 1\n"), ("c.kimi", "// 1\n"));
        var settings = File.ReadAllText(project);
        await using var client = new McpTestClient(this.directory);
        await Begin(client);

        this.Write("App/a.kimi", "// 2\n");
        File.Delete(this.At("App/b.kimi"));
        this.Write("App/App.kimiproj", Refused(settings, loads));
        string[] refused = loads ? ["App.kimiproj Changed", "b.kimi Removed"] : ["App.kimiproj Changed"];
        Assert.Equal(refused, await Told(client));
        this.Write("App/c.kimi", "// 2\n");
        this.Write("App/new.kimi", "// 1\n");
        Assert.Empty(await Told(client));

        this.Write("App/c.kimi", "// 1\n"); // Taken back before anybody was told.
        this.Write("App/App.kimiproj", settings);
        string[] mended = loads ? ["App.kimiproj Changed", "a.kimi Changed", "new.kimi Added"] : ["App.kimiproj Changed", "a.kimi Changed", "b.kimi Removed", "new.kimi Added"];
        Assert.Equal(mended, await Told(client));
        Assert.Empty(await Told(client));
    }

    // A file is known from the first answer that speaks of it, which has nothing to compare it with.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileIsKnownFromTheFirstAnswerThatSpeaksOfIt(bool loads)
    {
        var project = this.Project("App", string.Empty, ("a.kimi", "// 1\n"));
        var settings = File.ReadAllText(project);
        this.Write("App/App.kimiproj", Refused(settings, loads));
        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        this.Write("App/a.kimi", "// 2\n");
        this.Write("App/App.kimiproj", settings);
        Assert.Equal(["App.kimiproj Changed"], await Told(client));
        this.Write("App/a.kimi", "// 1\n");
        this.Write("App/b.kimi", "// 1\n");
        Assert.Equal(["a.kimi Changed", "b.kimi Added"], await Told(client));
    }

    // 300 changes do not fit one answer. What stands behind the cut is told by the rest of the answer, or else by the next ones, and each file once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatStandsBehindTheCutIsToldLater(bool rest)
    {
        var names = this.Many(300);
        foreach (var name in names[200..])
        {
            File.Delete(this.At("App/" + name));
        }

        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        for (var i = 0; i < names.Length; i++)
        {
            this.Write("App/" + names[i], i < 100 ? "// 2\n" : "// 1\n");
            if (i is >= 100 and < 200)
            {
                File.Delete(this.At("App/" + names[i]));
            }
        }

        string[] changes = [.. names.Select(static (x, i) => $"{x} {(i < 100 ? "Changed" : i < 200 ? "Removed" : "Added")}")];
        var told = new List<string>();
        object? next = new { project = "App" };
        for (var parts = 0; told.Count < changes.Length; parts++)
        {
            Assert.InRange(parts, 0, 9);
            var (json, _) = await client.TryAsync(next);
            Assert.Equal(rest ? 300 : 300 - told.Count, json.GetProperty("changed").GetProperty("count").GetInt32());
            Assert.InRange(Changed(json).Length, 1, 150);
            told.AddRange(Changed(json));
            next = rest ? Rest(json) : next;
        }

        Assert.Equal(changes, told);
        Assert.Empty(await Told(client));
    }

    // The rest of an answer tells nothing of the disk once a later answer has shown another state of it: that one's silence about a file says that it stands as it was
    // last told. So what the older rest names is told again, and a file that changes once more is not passed over.
    [Fact]
    public async Task TheRestOfAnOlderAnswerIsNotTheLastWord()
    {
        var names = this.Many(200);
        await using var client = new McpTestClient(this.directory);
        await client.TryAsync(new { project = "App" });
        Array.ForEach(names, x => this.Write("App/" + x, "// 2\n"));
        var (older, _) = await client.TryAsync(new { project = "App" });
        this.Write("App/" + names[^1], "// 1\n");
        var (later, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal(200 - Changed(older).Length - 1, later.GetProperty("changed").GetProperty("count").GetInt32());

        Assert.Contains(names[^1] + " Changed", await this.ToldByTheRest(client, older));
        this.Write("App/" + names[^1], "// 2\n");
        var further = new List<string>();
        while (await Told(client) is { Length: > 0 } some)
        {
            further.AddRange(some);
        }

        Assert.Equal(names[(Changed(older).Length + Changed(later).Length)..].Select(static x => x + " Changed"), further);
    }

    // While the disk was shown in no other state its rest counts, whatever was asked for in between.
    [Fact]
    public async Task TheRestCountsWhileItsStateIsTheLastShown()
    {
        var names = this.Many(300);
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "App" });
        Array.ForEach(names, x => this.Write("App/" + x, "// 2\n"));
        var (part, _) = await client.TryAsync(new { project = "App" });
        await client.TryAsync(new { project = "App", @base = Number(first) });
        var (debug, _) = await client.TryAsync(new { project = "App", debug = true });
        Assert.Equal(names.Skip(Changed(part).Length).Take(Changed(debug).Length).Select(static x => x + " Changed"), Changed(debug));
        Assert.Equal(names.Skip(Changed(part).Length).Select(static x => x + " Changed"), await this.ToldByTheRest(client, part));
        Assert.Empty(await Told(client));
    }

    // Only the disk's state tells what changed on the disk, and only an answer that was sent: a kept state, a candidate, several of them and a failure leave it to be told.
    [Fact]
    public async Task OnlyAnAnswerOnTheDisksStateTellsWhatChanged()
    {
        this.Project("App", string.Empty, ("main.kimi", Valid));
        using var entered = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var (protocol, held, id, token) = (new McpProtocol(this.directory), false, 0L, TestContext.Current.CancellationToken);
        await using var client = new McpTestClient(request =>
        {
            var answer = protocol.Answer(request);
            if (held)
            {
                id = request.Id.Number;
                entered.Release();
                go.Wait(token);
            }

            return answer;
        });
        var state = Number((await client.TryAsync(new { project = "App" })).Json);
        this.Write("App/main.kimi", Valid + "// 2\n");
        this.Write("App/new.kimi", "// 1\n");
        object[] one = [new { document = "main.kimi", content = Valid + "// 2\n" }, new { document = "new.kimi", create = "// 1\n" }];
        object[] two = [new { document = "main.kimi", content = Broken }];
        foreach (var arguments in new object[]
        {
            new { project = "App", @base = state },
            new { project = "App", @base = state, edits = new[] { two } },
            new { project = "App", @base = state, edits = new[] { two, one } },
            new { project = "App", @base = state, edits = new[] { one } }, // What stands on the disk now.
            new { project = "App", target = "none" },
        })
        {
            Assert.False((await client.TryAsync(arguments)).Json.TryGetProperty("changed", out _));
        }

        // Checked, and cancelled before the answer is sent.
        held = true;
        await client.SendAsync(client.Try(new { project = "App" }));
        Assert.True(await entered.WaitAsync(LspTestClient.Patience, token));
        await client.SendAsync($"{{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{{\"requestId\":{id}}}}}", "{\"jsonrpc\":\"2.0\",\"id\":\"ping\",\"method\":\"ping\"}");
        await client.ReceiveAsync(); // The ping's, so the cancellation was read, too.
        held = false;
        go.Release();

        Assert.Equal(["main.kimi Changed", "new.kimi Added"], await Told(client));
        Assert.Empty(await Told(client));
    }

    // A file that comes and goes is told each time it stands otherwise than it was last told, and not where it came back to that.
    [Fact]
    public async Task AFileThatComesAndGoesIsTold()
    {
        this.Project("App", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        foreach (var (texts, told) in new (string?[] Texts, string? Told)[]
        {
            (["// 1\n", null], null), (["// 1\n"], "Added"), ([null, "// 1\n"], null), (["// 2\n", "// 1\n"], null), ([null], "Removed"), (["// 1\n", null], null), (["// 2\n"], "Added"), (["// 1\n"], "Changed"),
        })
        {
            foreach (var text in texts)
            {
                if (text is null)
                {
                    File.Delete(this.At("App/new.kimi"));
                }
                else
                {
                    this.Write("App/new.kimi", text);
                }
            }

            string[] expected = told is null ? [] : ["new.kimi " + told];
            Assert.Equal(expected, await Told(client));
        }
    }

    // That a file is missing and that its folder is are two states of the project, and one of the file: it is not there.
    [Fact]
    public async Task TwoAbsencesAreNoChange()
    {
        this.Project("App", "TestSources={\"sub/t.kimi\"}", ("main.kimi", Valid));
        var folder = Directory.CreateDirectory(this.At("App/sub"));
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "App" });
        folder.Delete();
        var (second, _) = await client.TryAsync(new { project = "App" });
        Assert.NotEqual(Number(first), Number(second));
        Assert.Empty(Changed(second));
        this.Write("App/sub/t.kimi", Tests);
        Assert.Equal(["sub/t.kimi Added"], await Told(client));
    }

    // A file that cannot be read stands otherwise than it was told, and so does the same text once it can be read again.
    [Fact]
    public async Task AFileThatCannotBeReadIsTold()
    {
        this.Project("App", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        using (new FileStream(this.At("App/main.kimi"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(["main.kimi Changed"], await Told(client));
            Assert.Empty(await Told(client));
        }

        Assert.Equal(["main.kimi Changed"], await Told(client));
        Assert.Empty(await Told(client));
    }

    // One client is one reader: a file that two of its projects read, and a project file, is told by the answer that comes first, on whichever of them. The first answer
    // on the second project compares with nothing yet; what it does not name is not lost by that.
    [Fact]
    public async Task AFileOfTwoProjectsIsToldOnce()
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Valid));
        foreach (var name in (string[])["App", "Bpp"])
        {
            DependencyLock(this.Project(name, "Dependencies={" + Lib + "}", ("main.kimi", "// 1\n")));
        }

        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        this.Write("Lib/lib.kimi", Valid + "// 1\n");
        await Begin(client, "Bpp");
        Assert.Equal([this.Spelled("Lib/lib.kimi") + " Changed"], await Told(client, "Bpp"));
        this.Write("Lib/lib.kimi", Valid + "// 2\n");
        this.Write("App/main.kimi", "// 2\n");
        Assert.Equal([this.Spelled("Lib/lib.kimi") + " Changed"], await Told(client, "Bpp"));
        Assert.Equal(["main.kimi Changed"], await Told(client));
        File.AppendAllText(this.At("Lib/Lib.kimiproj"), " ");
        Assert.Equal([this.Spelled("Lib/Lib.kimiproj") + " Changed"], await Told(client));
        Assert.Empty(await Told(client, "Bpp"));
    }

    // The first answer on a project that shares a file with another one lets that one go with its last state. It names no change, so what the client knew of the file is
    // not lost: the next answer names it.
    [Fact]
    public async Task AFileOfAProjectThatIsLetGoIsStillTold()
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Valid));
        foreach (var name in (string[])["App", "Bpp"])
        {
            DependencyLock(this.Project(name, "Dependencies={" + Lib + "}", ("main.kimi", "// 1\n")));
        }

        this.Project("Other", string.Empty, ("main.kimi", "// 0\n"));
        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        var @base = Number((await client.TryAsync(new { project = "Other" })).Json);
        for (var i = 1; i < 7; i++)
        {
            await client.TryAsync(new { project = "Other", @base, edits = new[] { new[] { new { document = "main.kimi", content = $"// {i}\n" } } } });
        }

        this.Write("Lib/lib.kimi", Valid + "// 1\n");
        var (first, _) = await client.TryAsync(new { project = "Bpp" });
        Assert.EndsWith("App.kimiproj", Assert.Single(first.GetProperty("released").EnumerateArray()).GetProperty("project").GetString(), StringComparison.Ordinal);
        Assert.False(first.TryGetProperty("changed", out _));
        Assert.Equal([this.Spelled("Lib/lib.kimi") + " Changed"], await Told(client, "Bpp"));
    }

    // A project that was forgotten is told anew, though the client knows a file of it through another one: a list would say "none" of a file of which nothing is known.
    [Fact]
    public async Task AProjectToldAnewComparesWithNothing()
    {
        this.Project("Lib", "PackageId=\"lib\" PackageVersion=\"1\"", ("lib.kimi", Valid));
        foreach (var name in (string[])["App", "Bpp"])
        {
            DependencyLock(this.Project(name, "Dependencies={" + Lib + "}", ("main.kimi", "// 1\n")));
        }

        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        var @base = (await client.TryAsync(new { project = "Bpp" })).Json.GetProperty("state").GetProperty("number").GetString();
        for (var i = 2; i < 10; i++)
        {
            await client.TryAsync(new { project = "Bpp", @base, edits = new[] { new[] { new { document = "main.kimi", content = $"// {i}\n" } } } });
        }

        this.Write("App/main.kimi", "// 2\n");
        await Begin(client);
        Assert.Empty(await Told(client));
    }

    // The rest of an answer is not the last word behind an answer on another project either: that one may have told a file of both. So what the rest names is told again.
    [Fact]
    public async Task AnAnswerOnAnotherProjectEndsTheRest()
    {
        var names = this.Many(200);
        this.Project("Other", string.Empty, ("main.kimi", Valid));
        await using var client = new McpTestClient(this.directory);
        await Begin(client);
        Array.ForEach(names, x => this.Write("App/" + x, "// 2\n"));
        var (older, _) = await client.TryAsync(new { project = "App" });
        await Begin(client, "Other");
        Assert.Equal(names[Changed(older).Length..].Select(static x => x + " Changed"), await this.ToldByTheRest(client, older));
        var (later, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal(200 - Changed(older).Length, later.GetProperty("changed").GetProperty("count").GetInt32());
    }

    // Random users and clients beside a second computation that knows no record: what a client was told of a file is read from the names in the answers that were sent,
    // and an answer on the disk's state must name, or count behind its cut, exactly the files that stand otherwise than that. At the end every one of them is named.
    [Fact]
    public void WhatStandsOtherwiseThanItWasToldIsTold()
    {
        const int users = 32;
        var names = this.Many(100);
        var settings = File.ReadAllText(this.At("App/App.kimiproj"));
        var stands = names.ToDictionary(static x => x, static _ => "// 1\n");
        stands["App.kimiproj"] = settings;
        var seen = new Dictionary<string, int>();
        for (var seed = 0; seed < users; seed++)
        {
            var random = new Random(seed);
            var tool = new TryTool(new(this.directory));
            var told = new Dictionary<string, string?>(); // Of each file of which an answer spoke: its text when it was last told, null for none.
            var shown = new Dictionary<string, Dictionary<string, string>>(); // Of each state that an answer showed as the disk's, its files.
            var (rests, last, numbers) = (new List<string>(), default(string), new HashSet<int>());
            for (var i = 0; i < 24; i++)
            {
                var text = random.Next(3) is > 0 and var version ? $"// {version}\n" : null;
                switch (random.Next(16))
                {
                    case 0 or 1 or 2:
                        Set(names[random.Next(names.Length)], text);
                        break;
                    case 3 or 4 or 5: // Another branch.
                        Array.ForEach(names, x => Set(x, text));
                        break;
                    case 6:
                        Set("App.kimiproj", stands["App.kimiproj"] == settings ? Refused(settings, random.Next(2) == 0) : settings);
                        break;
                    case 7 or 8 or 9 or 10:
                        Ask("{\"project\":\"App\"}", random.Next(4) != 0);
                        break;
                    case 11 or 12 or 13 or 14 when rests.Count != 0:
                        Ask(rests[random.Next(rests.Count)], random.Next(4) != 0);
                        break;
                    case 15 when last is not null:
                        Ask($"{{\"project\":\"App\",\"base\":\"{last}\",\"edits\":[[{{\"document\":\"{names[0]}\",\"content\":\"{text?.TrimEnd()}\\n\"}}]]}}", true);
                        break;
                }
            }

            Set("App.kimiproj", settings);
            var (answer, expected) = (Ask("{\"project\":\"App\"}", true), new List<string>());
            for (expected.AddRange(Changed(answer)); expected.Count < Count(answer); expected.AddRange(Changed(answer)))
            {
                answer = Ask(Rest(answer)!.Value.GetRawText(), true);
            }

            Assert.All(names, x => Assert.Equal(stands.GetValueOrDefault(x), told[x]));
            Assert.Equal(0, Count(Ask("{\"project\":\"App\"}", true)));

            JsonElement Ask(string arguments, bool send)
            {
                var (_, form, failed, sent) = tool.Call(JsonElement.Parse(arguments), TestContext.Current.CancellationToken);
                var json = JsonElement.Parse(form);
                if (failed)
                {
                    See(json.GetProperty("failure").GetString()!); // A state that is not kept, a place of a list that is shorter now, or an edit where the project does not load.
                    return json;
                }

                Assert.True(numbers.Add(json.GetProperty("answer").GetInt32())); // Sent or not, each has its own.
                (send ? sent : null)?.Invoke();
                var (number, now, changed) = (Number(json), json.GetProperty("state").GetProperty("now").GetBoolean(), Changed(json));
                if (now)
                {
                    string[] spoken = ["App.kimiproj", .. stands["App.kimiproj"] == settings ? names : stands["App.kimiproj"].StartsWith(settings, StringComparison.Ordinal) ? names.Where(x => !stands.ContainsKey(x)) : []];
                    string[] other = [.. spoken.Where(x => told.TryGetValue(x, out var was) && was != stands.GetValueOrDefault(x)).Select(x => $"{x} {(told[x] is null ? "Added" : stands.ContainsKey(x) ? "Changed" : "Removed")}")];
                    Assert.Equal(told.Count == 0 ? null : other.Length, Count(json));
                    Assert.Equal(other[..changed.Length], changed);
                    See(!send ? "not sent" : changed.Length == other.Length ? "whole" : "cut");
                    if (send)
                    {
                        (last, shown[number]) = (number, new(stands));
                        Array.ForEach(spoken, x => told.TryAdd(x, stands.GetValueOrDefault(x)));
                    }
                }

                if (send)
                {
                    // An older state is not the last word on the disk.
                    See(now ? "now" : changed.Length == 0 ? "nothing" : number == last ? "rest" : "older rest");
                    Array.ForEach(number == last ? changed : [], x => told[x[..x.LastIndexOf(' ')]] = shown[number].GetValueOrDefault(x[..x.LastIndexOf(' ')]));
                    if (Rest(json) is { } next)
                    {
                        rests.Add(next.GetRawText());
                    }
                }

                return json;
            }
        }

        Assert.All((string[])["whole", "cut", "not sent", "rest", "older rest", "nothing"], x => Assert.True(seen.GetValueOrDefault(x) >= 5, string.Join(", ", seen)));

        void See(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        static int? Count(JsonElement json) => json.TryGetProperty("changed", out var changed) ? changed.GetProperty("count").GetInt32() : null;

        void Set(string name, string? text)
        {
            if (text is null)
            {
                File.Delete(this.At("App/" + name));
                stands.Remove(name);
            }
            else
            {
                this.Write("App/" + name, text);
                stands[name] = text;
            }
        }
    }

    // A project file that does not load, or one that loads and is refused.
    private static string Refused(string settings, bool loads) => loads ? settings + " TestSources={\"twice.kimi\", \"twice.kimi\"}" : "Targets={";

    // The first answer on a project, which compares with nothing.
    private static async Task Begin(McpTestClient client, string project = "App")
        => Assert.False((await client.TryAsync(new { project })).Json.TryGetProperty("changed", out _));

    // The files that an answer on the disk's state lists as changed, as far as it shows them.
    private static async Task<string[]> Told(McpTestClient client, string project = "App")
    {
        var (json, _) = await client.TryAsync(new { project });
        Assert.True(json.TryGetProperty("changed", out _));
        return Changed(json);
    }

    private static JsonElement? Rest(JsonElement json) => json.TryGetProperty("part", out var part) && part.TryGetProperty("next", out var next) ? next : null;

    // What the parts behind an answer list as changed.
    private async Task<string[]> ToldByTheRest(McpTestClient client, JsonElement json)
    {
        var told = new List<string>();
        while (Rest(json) is { } next)
        {
            (json, _) = await client.TryAsync(next);
            told.AddRange(Changed(json));
        }

        return [.. told];
    }

    // App with sources whose names are so long that an answer holds fewer than a hundred of them.
    private string[] Many(int count)
    {
        string[] names = [.. Enumerable.Range(0, count).Select(static i => $"f{i:000}{new string('x', 196)}.kimi")];
        this.Project("App", string.Empty, Array.ConvertAll(names, static x => (x, "// 1\n")));
        return names;
    }
}
