// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The model of the settled design's 6.7 beside the tools as an AI has them: users who write, delete and take back, and an AI that tries, edits and applies, through the protocol and through
// `kimi csp --Mcp`. What the AI knows is read from its answers alone: a document is told by its name in one. A second computation on plain texts says what an apply writes, what stands
// afterwards and what each answer names. McpApplyTest has the same beside the value, where the host fails too.
public sealed class McpApplyUsersTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-users-" + Guid.NewGuid().ToString("N"));

    private enum Met
    {
        Applied,
        AppliedBesideAChange,
        AlreadyApplied,
        ConflictByTheText,
        ConflictByWhatIsKnown,
        ConflictByTheNumber,
        NeverStood,
        NotMadeFromIt,
        NoLongerKept,
        HandedOut,
        HandedOutByAnApply,
        NothingToWrite,
        NoRequest,
    }

    public McpApplyUsersTest() => Directory.CreateDirectory(this.directory);

    public void Dispose()
    {
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(this.directory, true);
                return;
            }
            catch (IOException) when (i < 100)
            {
                Thread.Sleep(20); // The process that has just ended may hold its folder a moment longer.
            }
        }
    }

    [Fact]
    public async Task AnAiReadsWhatTheModelSays()
    {
        var met = new int[Enum.GetValues<Met>().Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, 120), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, async (seed, _) =>
        {
            await using var client = new McpTestClient(Directory.CreateDirectory(Path.Combine(this.directory, seed.ToString(CultureInfo.InvariantCulture))).FullName);
            await Play(Path.Combine(this.directory, seed.ToString(CultureInfo.InvariantCulture), "App"), seed, 40, x => Interlocked.Increment(ref met[(int)x]), async (tool, arguments) =>
            {
                await client.SendAsync(client.Request("tools/call", $"\"name\":\"{tool}\",\"arguments\":{arguments}"));
                return McpTestClient.Read(await client.ReceiveAsync(), tool);
            });
        });
        Assert.All(met.Select(static (x, i) => ((Met)i, x)), static x => Assert.True(x.x >= 5, $"{x.Item1}: {x.x}"));
    }

    // One process for several users, each with a project of its own: the numbers of the answers and the eight states are common to all.
    [Fact]
    public async Task TheProcessAnswersWhatTheModelSays()
    {
        using var server = this.Start();
        for (var seed = 1000; seed < 1012; seed++)
        {
            await Play(Path.Combine(this.directory, "P" + seed.ToString(CultureInfo.InvariantCulture)), seed, 40, static _ => { }, (tool, arguments) => Ask(server, tool, arguments));
        }

        await End(server);
    }

    // The settled design's chapter 12, each of its cases of stage 4a that needs no failing host, one after another in one process, as an AI goes from answer to answer.
    [Fact]
    public async Task TheProcessDoesWhatChapter12Says()
    {
        const string a = "func one() -> i32 => 1\n", b = "func two() -> i32 => 6\n";
        using var server = this.Start();
        var (folder, count) = (string.Empty, 0);

        // S0 to S3 in three steps, and written at once; the same request once more writes nothing.
        var s0 = await Begin();
        var s1 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') });
        var s2 = await Edit(Number(s1), new { document = "B.kimi", content = b.Replace('6', '3') });
        var s3 = await Edit(Number(s2), new { document = "A.kimi", content = a.Replace('1', '4') });
        Assert.Equal((a, b), (Text("A.kimi"), Text("B.kimi")));
        Assert.Equal("NeverStood", (await Apply(Number(s2), s3, ["A.kimi"])).GetProperty("reason").GetString());
        var first = s3.GetProperty("apply");
        Assert.StartsWith($"APPLIED: 2 documents written. The files are candidate {Number(s3)} now, which was ACCEPTED as far as it was checked, Product.", Said(await Send(first)), StringComparison.Ordinal);
        Assert.StartsWith($"ALREADY APPLIED: nothing was written. The files are candidate {Number(s3)} now, ", Said(await Send(first)), StringComparison.Ordinal);
        Assert.Equal((a.Replace('1', '4'), b.Replace('6', '3')), (Text("A.kimi"), Text("B.kimi")));

        // S3 to S4 passes though another document changed meanwhile, and the answer says that the files are not S4.
        Write("C.kimi", "// mine\n");
        var s4 = await Edit(Number(s3), new { document = "A.kimi", content = a.Replace('1', '5') });
        Assert.Equal($"APPLIED: 1 document written. But the files are NOT candidate {Number(s4)}: C.kimi differs. This answer did not check them.", Said(await Send(s4.GetProperty("apply"))));

        // The old S0 to S3, where S4 has another text of the same document: a conflict, and nothing of B, which would fit, is said to be written.
        Assert.Equal(("Conflict", "A.kimi"), Hindered(await Send(first)));
        Assert.Equal(a.Replace('1', '5'), Text("A.kimi"));

        // Back to what S3 has in one document, by an edit on S4.
        var back = await Edit(Number(s4), new { document = "A.kimi", @as = Number(s3) });
        Assert.Equal("Applied", (await Send(back.GetProperty("apply"))).GetProperty("applied").GetString());
        Assert.Equal((a.Replace('1', '4'), "// mine\n"), (Text("A.kimi"), Text("C.kimi")));

        // The user mends B, and the AI sees it: no request goes back to S0 over it.
        Write("B.kimi", b.Replace('6', '9'));
        await Ask("try", new { project = folder });
        Assert.Equal("NotMadeFromIt", (await Apply(Number(back), s0, ["A.kimi", "B.kimi"])).GetProperty("reason").GetString());
        Assert.Equal(b.Replace('6', '9'), Text("B.kimi"));

        // S3 changes A alone and S4 B alone: S0 to S3 once more is ALREADY APPLIED, and the files are another candidate.
        s0 = await Begin();
        s3 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') });
        await Send(s3.GetProperty("apply"));
        s4 = await Edit(Number(s3), new { document = "B.kimi", content = b.Replace('6', '3') });
        await Send(s4.GetProperty("apply"));
        Assert.Equal($"ALREADY APPLIED: nothing was written. But the files are NOT candidate {Number(s3)}: B.kimi differs. This answer did not check them.", Said(await Send(s3.GetProperty("apply"))));

        // The user takes one of two documents back. The same request, and another candidate's from S0, is a conflict; who knows of it and asks again is served.
        s0 = await Begin();
        s3 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') }, new { document = "B.kimi", content = b.Replace('6', '3') });
        var other = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '7') });
        await Send(s3.GetProperty("apply"));
        Write("A.kimi", a);
        var answer = await Send(s3.GetProperty("apply"));
        Assert.Equal(("Conflict", "A.kimi"), Hindered(answer));
        Assert.Equal(("Conflict", "A.kimi"), Hindered(await Send(other.GetProperty("apply"))));
        Assert.Equal((a, b.Replace('6', '3')), (Text("A.kimi"), Text("B.kimi")));
        var again = JsonSerializer.Deserialize<Dictionary<string, object>>(s3.GetProperty("apply"))!;
        again["answer"] = answer.GetProperty("answer").GetInt32();
        Assert.StartsWith($"APPLIED: 1 document written, 1 had what the candidate has. The files are candidate {Number(s3)} now, ", Said(await Send(JsonSerializer.SerializeToElement(again))), StringComparison.Ordinal);

        // What the user edits meanwhile stays, also where neither the length nor the time of the file tells it; and a text that came back as it was is no change, though the AI never knew of it.
        s0 = await Begin();
        s3 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') });
        var time = File.GetLastWriteTimeUtc(Path.Combine(folder, "A.kimi"));
        Write("A.kimi", a.Replace('1', '8'));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "A.kimi"), time);
        answer = await Send(s3.GetProperty("apply"));
        Assert.Equal(("Conflict", "A.kimi"), Hindered(answer));
        Assert.Contains("=> 8", answer.GetProperty("standing").GetProperty("items")[0].GetProperty("given").GetRawText(), StringComparison.Ordinal);
        Assert.Equal(a.Replace('1', '8'), Text("A.kimi"));
        s0 = await Begin();
        s3 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') });
        Write("A.kimi", a.Replace('1', '8'));
        Write("A.kimi", a);
        Assert.Equal("Applied", (await Send(s3.GetProperty("apply"))).GetProperty("applied").GetString());

        // A file that could not be read is mended in a candidate, which is checked; but what stood there nobody knows, so it is not written over.
        if (OperatingSystem.IsWindows())
        {
            await Begin();
            var held = new FileStream(Path.Combine(folder, "A.kimi"), FileMode.Open, FileAccess.Read, FileShare.None);
            s0 = Number(await Ask("try", new { project = folder }));
            s3 = await Edit(s0, new { document = "A.kimi", content = a.Replace('1', '3') });
            held.Dispose();
            answer = await Apply(s0, s3, ["A.kimi"]);
            Assert.Equal(("Conflict", $"CONFLICT, nothing was written: A.kimi could not be read in state {s0}: make the candidate on a new base."), (answer.GetProperty("failure").GetString(), Said(answer)));
            Assert.Equal(a, Text("A.kimi"));
        }

        await End(server);

        static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

        static string Said(JsonElement json) => json.GetProperty("message").GetString()!;

        static (string?, string) Hindered(JsonElement json) => (json.GetProperty("failure").GetString(), string.Join(' ', json.GetProperty("documents").GetProperty("items").EnumerateArray().Where(static x => x.GetProperty("outcome").GetString() == "Conflict").Select(static x => x.GetProperty("file").GetString())));

        string Text(string name) => File.ReadAllText(Path.Combine(folder, name));

        void Write(string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);

        async Task<JsonElement> Ask(string tool, object arguments) => (await McpApplyUsersTest.Ask(server, tool, JsonSerializer.Serialize(arguments))).Json;

        Task<JsonElement> Edit(string from, params object[] edits) => Ask("try", new { project = folder, @base = from, edits = new[] { edits } });

        Task<JsonElement> Send(JsonElement request) => Ask("apply", request);

        // As no answer hands it out.
        Task<JsonElement> Apply(string from, object to, string[] write)
            => Ask("apply", new { project = folder, from, candidate = to as string ?? Number((JsonElement)to), documents = new { write, delete = Array.Empty<string>() }, answer = 1 });

        // A project of two documents, and the number of its state.
        async Task<string> Begin()
        {
            folder = Directory.CreateDirectory(Path.Combine(this.directory, $"Q{++count}")).FullName;
            Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
            Write("A.kimi", a);
            Write("B.kimi", b);
            return Number(await Ask("try", new { project = folder }));
        }
    }

    private static async Task<(JsonElement Json, string Text)> Ask(Process server, string tool, string arguments)
    {
        await server.StandardInput.WriteLineAsync($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{{{McpTestClient.Meta},\"name\":\"{tool}\",\"arguments\":{arguments}}}}}");
        await server.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
        return McpTestClient.Read(JsonElement.Parse((await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken))!), tool);
    }

    private static async Task End(Process server)
    {
        server.StandardInput.Close();
        await server.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken);
        Assert.Equal(0, server.ExitCode);
    }

    private static async Task Play(string folder, int seed, int events, Action<Met> met, Func<string, string, Task<(JsonElement Json, string Text)>> ask)
    {
        var user = new User(folder, new(seed), met, ask);
        await user.Look();
        for (var i = 0; i < events; i++)
        {
            await user.Next();
        }
    }

    private Process Start() => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"), ["csp", "--Mcp"])
    {
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        WorkingDirectory = this.directory,
    })!;

    private sealed class User
    {
        private static readonly string[] Names = ["A.kimi", "B.kimi", "C.kimi"];

        private readonly string folder;
        private readonly Random random;
        private readonly Action<Met> met;
        private readonly Func<string, string, Task<(JsonElement Json, string Text)>> ask;

        // What is, and what the AI knows of it: of each document the text that it was told last or wrote, with the number of the answer.
        private readonly string?[] disk = ["// A0", "// B0", null];
        private readonly (string? Text, int Answer)[] told = new (string?, int)[3];
        private readonly List<State> states = [];
        private readonly List<(State From, State To)> made = [];
        private readonly List<JsonElement> handed = [];
        private State? last; // The disk's state, where the last answer showed it and nobody changed anything since.
        private int answers;
        private int texts;

        public User(string folder, Random random, Action<Met> met, Func<string, string, Task<(JsonElement Json, string Text)>> ask)
        {
            (this.folder, this.random, this.met, this.ask) = (Directory.CreateDirectory(folder).FullName, random, met, ask);
            File.WriteAllText(Path.Combine(folder, "App.kimiproj"), "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
            this.Store();
        }

        private string Project => Path.Combine(this.folder, "App.kimiproj").Replace('\\', '/');

        public async Task Next()
        {
            switch (this.random.Next(14))
            {
                case 0 or 1 or 2:
                    var i = this.random.Next(3);
                    this.disk[i] = this.random.Next(6) switch { 0 => null, 1 or 2 => this.states[this.random.Next(this.states.Count)].Texts[i], _ => this.Text("user") };
                    this.last = null;
                    this.Store();
                    break;
                case 3 or 4:
                    await this.Look();
                    break;
                case 5 or 6 or 7 or 8:
                    await this.Edit();
                    break;
                case 9:
                    this.states[this.random.Next(this.states.Count)].Texts.CopyTo(this.disk, 0); // By the AI's own editor, or a git command.
                    this.last = null;
                    this.Store();
                    await this.Look();
                    break;
                case 10:
                    await this.AskAgain();
                    break;
                case 11 or 12 when this.handed.Count != 0:
                    await this.Apply(this.handed[this.random.Next(3) == 0 ? this.random.Next(this.handed.Count) : ^1]);
                    break;
                default:
                    await this.ApplyByHand();
                    break;
            }
        }

        // The AI asks for the files as they are now.
        public async Task Look()
        {
            var first = this.answers == 0 || !this.states.Any(static x => x.Kept);
            var json = await this.Ask("try", new { project = this.Project });
            if (first)
            {
                Assert.False(json.TryGetProperty("changed", out _));
            }

            this.Receive(json, this.disk, first);
        }

        private static bool Same(string?[] one, string?[] other) => one.AsSpan().SequenceEqual(other);

        private static string[] Files(JsonElement list) => [.. list.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!)];

        private static int[] Between(State from, State to) => [.. Enumerable.Range(0, 3).Where(i => from.Texts[i] != to.Texts[i])];

        private string Text(string who) => $"// {who}{++this.texts}";

        private void Store()
        {
            for (var i = 0; i < 3; i++)
            {
                File.Delete(Path.Combine(this.folder, Names[i]));
                if (this.disk[i] is { } text)
                {
                    File.WriteAllText(Path.Combine(this.folder, Names[i]), text);
                }
            }
        }

        private async Task<JsonElement> Ask(string tool, object arguments)
        {
            var (json, _) = await this.ask(tool, JsonSerializer.Serialize(arguments));
            if (json.TryGetProperty("answer", out var answer))
            {
                Assert.True(answer.GetInt32() > this.answers);
                this.answers = answer.GetInt32();
            }

            foreach (var released in json.TryGetProperty("released", out var gone) ? gone.EnumerateArray().Where(x => x.GetProperty("project").GetString() == this.Project) : [])
            {
                this.states.Single(x => x.Number == released.GetProperty("number").GetString()).Kept = false;
            }

            return json;
        }

        // An answer shows a state. Of the disk's it names what stands otherwise than the AI was told, no more and no less; from then on that is known.
        private State Receive(JsonElement json, string?[] texts, bool first = false)
        {
            var number = json.GetProperty("state").GetProperty("number").GetString()!;
            var state = this.states.Find(x => x.Number == number);
            Assert.Equal(this.states.Find(x => Same(x.Texts, texts)), state); // One number for the same texts, and for no others.
            if (state is null)
            {
                this.states.Add(state = new(number, [.. texts]));
            }

            state.Kept = true;
            if (json.GetProperty("state").GetProperty("now").GetBoolean())
            {
                Assert.False(json.TryGetProperty("apply", out _) || json.TryGetProperty("noApply", out _)); // What stands on the disk is not to be written.
                string[] named = first ? Names : Files(json.GetProperty("changed"));
                Assert.Equal(first ? Names : Enumerable.Range(0, 3).Where(i => this.told[i].Text != this.disk[i]).Select(static i => Names[i]), named);
                foreach (var i in Enumerable.Range(0, 3).Where(i => named.Contains(Names[i])))
                {
                    this.told[i] = (this.disk[i], this.answers);
                }

                (state.Stood, this.last) = (true, state);
            }

            return state;
        }

        // It edits a state that it holds, mostly the one before, and is handed a request, or told why not.
        private async Task Edit()
        {
            var kept = this.states.Where(static x => x.Kept).ToArray();
            if (kept.Length == 0)
            {
                await this.Look();
                return;
            }

            var from = this.random.Next(3) != 0 ? kept[^1] : kept[this.random.Next(kept.Length)];
            string?[] later = [.. from.Texts];
            foreach (var i in this.random.Next(3) == 0 ? (int[])[0, 1, 2] : [this.random.Next(3)])
            {
                later[i] = this.random.Next(5) == 0 && from.Texts[i] is not null ? null : this.Text("ai");
            }

            var edits = Enumerable.Range(0, 3).Where(i => later[i] != from.Texts[i]).Select(i => later[i] is null ? new { document = Names[i], delete = true } : from.Texts[i] is null ? new { document = Names[i], create = later[i] } : (object)new { document = Names[i], content = later[i] });
            var json = await this.Ask("try", new { project = this.Project, @base = from.Number, edits = new[] { edits } });
            var state = this.Receive(json, later);
            if (!this.made.Contains((from, state)))
            {
                this.made.Add((from, state));
            }

            // Who edits the state that the last answer showed as the disk's, and no other, is never left without one; but for what stood already, and was taken back.
            Assert.True(this.Offered(json) || from != this.last || state.Stood || Same(later, this.disk), json.GetRawText());
        }

        // It asks for a candidate that it holds by its number.
        private async Task AskAgain()
        {
            if (this.states.Where(x => x.Kept && this.made.Any(y => y.To == x)).ToArray() is { Length: > 0 } candidates)
            {
                var about = candidates[this.random.Next(candidates.Length)];
                var json = await this.Ask("try", new { project = this.Project, @base = about.Number });
                this.Receive(json, about.Texts);
                this.Offered(json);
            }
        }

        private bool Offered(JsonElement json)
        {
            if (json.TryGetProperty("apply", out var request))
            {
                this.met(Met.HandedOut);
                this.Take(request);
                return true;
            }

            this.met(json.GetProperty("noApply").GetString()!.StartsWith("Nothing to write: ", StringComparison.Ordinal) ? Met.NothingToWrite : Met.NoRequest);
            return false;
        }

        // A request that is handed out names exactly what differs, goes from a state that stood, and would pass as far as the AI knows.
        private void Take(JsonElement request)
        {
            var (from, to) = (this.states.Single(x => x.Number == request.GetProperty("from").GetString()), this.states.Single(x => x.Number == request.GetProperty("candidate").GetString()));
            Assert.Equal((this.answers, true, true, true), (request.GetProperty("answer").GetInt32(), from.Stood, from.Kept, this.Leads(from, to)));
            Assert.Equal(Between(from, to).Where(i => to.Texts[i] is not null).Select(static i => Names[i]), request.GetProperty("documents").GetProperty("write").EnumerateArray().Select(static x => x.GetString()));
            Assert.Equal(Between(from, to).Where(i => to.Texts[i] is null).Select(static i => Names[i]), request.GetProperty("documents").GetProperty("delete").EnumerateArray().Select(static x => x.GetString()));
            Assert.All(Between(from, to), i => Assert.Contains(this.told[i].Text, new[] { from.Texts[i], to.Texts[i] }));
            this.handed.Add(request);
        }

        private bool Leads(State from, State to)
        {
            var reached = new HashSet<State> { from };
            while (this.made.Any(x => reached.Contains(x.From) && reached.Add(x.To)))
            {
            }

            return from != to && reached.Contains(to);
        }

        private Task ApplyByHand()
        {
            var (from, to) = (this.states[this.random.Next(this.states.Count)], this.states[this.random.Next(this.states.Count)]);
            return this.Apply(JsonSerializer.SerializeToElement(new
            {
                project = this.Project,
                from = from.Number,
                candidate = to.Number,
                documents = new { write = Between(from, to).Where(i => to.Texts[i] is not null).Select(static i => Names[i]), delete = Between(from, to).Where(i => to.Texts[i] is null).Select(static i => Names[i]) },
                answer = this.answers,
            }));
        }

        private async Task Apply(JsonElement request)
        {
            var (from, to, answer) = (this.states.Single(x => x.Number == request.GetProperty("from").GetString()), this.states.Single(x => x.Number == request.GetProperty("candidate").GetString()), request.GetProperty("answer").GetInt32());
            var between = Between(from, to);
            var (kept, leads) = (from.Kept && to.Kept, this.Leads(from, to));
            Met? Against(int i) => this.disk[i] == to.Texts[i] ? null : this.disk[i] != from.Texts[i] ? Met.ConflictByTheText : this.told[i].Text != from.Texts[i] ? Met.ConflictByWhatIsKnown : this.told[i].Answer > answer ? Met.ConflictByTheNumber : null;
            Met[] against = [.. between.Select(Against).OfType<Met>()];
            var before = this.disk.ToArray();
            var json = await this.Ask("apply", request);
            if (!kept || !from.Stood || !leads)
            {
                Assert.Equal(kept ? from.Stood ? "NotMadeFromIt" : "NeverStood" : "NoLongerKept", json.GetProperty(kept ? "reason" : "failure").GetString());
                this.met(!kept ? Met.NoLongerKept : from.Stood ? Met.NotMadeFromIt : Met.NeverStood);
                this.AssertDisk();
                return;
            }

            if (against.Length != 0)
            {
                Assert.Equal("Conflict", json.GetProperty("failure").GetString());
                Assert.Equal(between.Where(i => Against(i) is not null).Select(static i => Names[i]), json.GetProperty("documents").GetProperty("items").EnumerateArray().Where(static x => x.GetProperty("outcome").GetString() == "Conflict").Select(static x => x.GetProperty("file").GetString()));
                Array.ForEach(against, this.met);
                this.AssertDisk();
                this.Receive(json, this.disk);
                return;
            }

            Assert.True(json.TryGetProperty("applied", out var applied), json.GetRawText());

            // The one promise: what is written over is a text that the AI was told, and from which it made the new one.
            foreach (var i in between.Where(i => this.disk[i] != to.Texts[i]))
            {
                Assert.Equal((from.Texts[i], true), (this.disk[i], this.told[i].Text == this.disk[i] && this.told[i].Answer <= answer));
                (this.disk[i], this.told[i]) = (to.Texts[i], (to.Texts[i], this.answers));
            }

            this.AssertDisk();
            to.Stood = true;
            var written = !Same(before, this.disk);
            Assert.Equal(written ? "Applied" : "AlreadyApplied", applied.GetString());
            Assert.Contains(Same(this.disk, to.Texts) ? $"The files are candidate {to.Number} now, " : $"But the files are NOT candidate {to.Number}: ", json.GetProperty("message").GetString(), StringComparison.Ordinal);
            this.met(!written ? Met.AlreadyApplied : Same(this.disk, to.Texts) ? Met.Applied : Met.AppliedBesideAChange);
            this.Receive(json, this.disk);
            foreach (var next in json.TryGetProperty("candidates", out var candidates) ? candidates.GetProperty("items").EnumerateArray().Where(static x => x.TryGetProperty("apply", out _)) : [])
            {
                this.met(Met.HandedOutByAnApply);
                this.Take(next.GetProperty("apply"));
            }
        }

        private void AssertDisk() => Assert.Equal(this.disk, Names.Select(x => Path.Combine(this.folder, x)).Select(static x => File.Exists(x) ? File.ReadAllText(x) : null));

        private sealed class State(string number, string?[] texts)
        {
            public string Number { get; } = number;

            public string?[] Texts { get; } = texts;

            public bool Kept { get; set; }

            /// <summary>Gets or sets a value indicating whether an answer showed it as the disk's, or an apply brought its documents there.</summary>
            public bool Stood { get; set; }
        }
    }
}
