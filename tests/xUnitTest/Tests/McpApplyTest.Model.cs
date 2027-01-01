// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The model of the settled design's 6.7 (two documents, a user, a client, a server) beside the tools: what a user and a client do, and a second computation on plain texts
// that says what an apply writes, what stands afterwards, what each answer names, and which request is handed out. What reached the client is read from the names in the
// answers alone, never from the server's record, and no document may be written of which the client did not know what stood there.
public sealed partial class McpApplyTest
{
    // Random users and clients, each in a project of its own, through `try` itself and the value of `apply`.
    [Fact]
    public void AnApplyDoesWhatTheModelSays()
    {
        var met = new int[Enum.GetValues<Met>().Length];
        Parallel.For(0, 400, new() { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var model = new Model(Path.Combine(this.directory, "m" + seed.ToString(CultureInfo.InvariantCulture)), new(seed), seed % 8 == 0, x => Interlocked.Increment(ref met[(int)x]));
            model.Ask(true);
            for (var i = 0; i < 24; i++)
            {
                model.Next();
            }
        });
        Assert.All(met.Select(static (x, i) => ((Met)i, x)), static x => Assert.True(x.x >= 5, $"{x.Item1}: {x.x}"));
    }

    // Every sequence of some events, behind each of two beginnings: a candidate that was written, and a chain of two that was not.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EverySequenceDoesWhatTheModelSays(bool written)
    {
        const int length = 3;
        Parallel.For(0, (int)Math.Pow(Model.Events, length), new() { MaxDegreeOfParallelism = 4 }, sequence =>
        {
            var model = new Model(Path.Combine(this.directory, "s" + sequence.ToString(CultureInfo.InvariantCulture)), new(0), false, static _ => { });
            model.Ask(true);
            model.Try(0, true);
            if (written)
            {
                model.Ask(true);
                model.Apply(0, true);
            }
            else
            {
                model.Try(1, true);
            }

            for (var (i, rest) = (0, sequence); i < length; i++, rest /= Model.Events)
            {
                model.Do(rest % Model.Events);
            }
        });
    }

    private enum Met
    {
        Whole,
        WholeButNotTheCandidate,
        Already,
        StoppedByTheHost,
        StoppedByTheUser,
        NothingWritten,
        ConflictByTheText,
        ConflictByWhatIsKnown,
        ConflictByTheNumber,
        NothingLoads,
        NeverStood,
        NotMadeFromIt,
        NoLongerKept,
        NotSent,
        NotNamed,
        HandedOut,
        HandedOutBesides,
        Otherwise,
        Nothing,
    }

    private sealed class Model
    {
        /// <summary>How many events <see cref="Do"/> has.</summary>
        public const int Events = 11;

        private static readonly string[] Names = ["A.kimi", "B.kimi"];

        private readonly string folder;
        private readonly Random random;
        private readonly bool checks;
        private readonly Action<Met> met;
        private readonly ClientStates client;
        private readonly TryTool tries;
        private readonly ApplyTool applies;

        // What is: the texts on the disk, null for no file. What the client was told of each document, or wrote, with the number of the answer.
        private readonly string?[] disk = ["// A0", "// B0"];
        private readonly List<(int Answer, string? Text, bool Own)>[] told = [[], []];

        // The states that it was shown, and which of them it made from which, the last time last.
        private readonly List<State> states = [];
        private readonly List<(State From, State To)> made = [];
        private readonly List<ApplyArguments> handed = [];

        // Whether the project loads, and whether the client was told that it does.
        private bool loads = true;
        private bool toldLoads = true;
        private int answers;
        private int writes;
        private int texts;

        public Model(string folder, Random random, bool checks, Action<Met> met)
        {
            (this.folder, this.random, this.checks, this.met) = (Directory.CreateDirectory(folder).FullName, random, checks, met);
            this.client = new(folder);
            (this.tries, this.applies) = (new(this.client), new(this.client));
            this.Load(true);
            File.WriteAllText(this.At(0), this.disk[0]);
            File.WriteAllText(this.At(1), this.disk[1]);
        }

        public void Next()
        {
            switch (this.random.Next(16))
            {
                case 0 or 1 or 2:
                    this.UserWrites(this.random.Next(2), this.random.Next(5) switch { 0 => null, 1 or 2 => this.states[this.random.Next(this.states.Count)].Texts[this.random.Next(2)], _ => this.Text("u") });
                    break;
                case 3:
                    this.Load(!this.loads || this.random.Next(3) != 0);
                    break;
                case 4 or 5 or 6:
                    this.Ask(this.Sends());
                    break;
                case <= 10:
                    this.Try(this.random.Next(2), this.Sends());
                    break;
                case 11 or 12 or 13 when this.handed.Count != 0:
                    this.Apply(this.random.Next(3) == 0 ? this.random.Next(this.handed.Count) : this.handed.Count - 1, this.Sends());
                    break;
                default:
                    this.ApplyByHand();
                    break;
            }
        }

        public void Do(int @event)
        {
            switch (@event)
            {
                case 0:
                    this.UserWrites(0, this.states[0].Texts[0]); // As it was in the beginning.
                    break;
                case 1:
                    this.UserWrites(0, this.Text("u"));
                    break;
                case 2:
                    this.UserWrites(1, this.Text("u"));
                    break;
                case 3 or 4:
                    this.Ask(@event == 3);
                    break;
                case 5:
                    this.Try(0, true);
                    break;
                case 6 or 7 when this.handed.Count != 0:
                    this.Apply(this.handed.Count - 1, @event == 6);
                    break;
                case 8 when this.handed.Count != 0:
                    this.Apply(0, true); // The oldest request, as it stood.
                    break;
                case 9 when this.handed.Count != 0:
                    this.Apply(this.handed[0] with { Answer = this.answers }, true); // The same by one who read every answer.
                    break;
                case 10:
                    this.Load(!this.loads);
                    break;
            }
        }

        // The client asks for the files as they are now.
        public void Ask(bool send)
        {
            var (number, changed, released, sent) = this.checks ? this.Call("{\"project\":\"App.kimiproj\"}") : this.Show();
            var others = this.Others();
            Assert.Equal(this.told[0].Count == 0 && this.told[1].Count == 0 ? [] : others, changed.Where(static x => x != "App.kimiproj"));
            if (send)
            {
                sent();
                this.Receive(this.loads ? number : null, changed, released);
            }
            else
            {
                this.met(Met.NotSent);
            }
        }

        // The client edits a document, or both, of a state that it holds, mostly the last one.
        public void Try(int document, bool send)
        {
            var from = this.random.Next(4) != 0 ? this.states.FindLast(static x => x.Kept)! : this.Some(static x => x.Kept)!;
            string?[] later = [.. from.Texts];
            foreach (var i in this.random.Next(4) == 0 ? (int[])[0, 1] : [document])
            {
                later[i] = this.random.Next(6) switch { 0 when from.Texts[i] is not null => null, 1 => this.states[this.random.Next(this.states.Count)].Texts[i] ?? this.Text("a"), _ => this.Text("a") };
            }

            var (number, changed, released, sent) = this.Edit(from, later);
            Assert.Empty(changed);
            if (!send)
            {
                this.met(Met.NotSent);
                return;
            }

            sent();
            var state = this.Receive(number, [], released, later)!;
            this.made.Remove((from, state));
            this.made.Add((from, state));
            if (this.Ready(state, this.client.Request(this.Held(state), this.client.Held, this.answers, null, null), this.told.Select(static x => x[^1].Text).ToArray()) is { } request)
            {
                this.handed.Add(request);
            }
        }

        public void Apply(int handed, bool send) => this.Apply(this.handed[handed], send);

        private static bool Same(string?[] one, string?[] other) => one.AsSpan().SequenceEqual(other);

        private static int[] Between(State from, State to) => [.. new[] { 0, 1 }.Where(i => from.Texts[i] != to.Texts[i])];

        private bool Sends() => this.random.Next(5) != 0;

        private string Text(string who) => $"// {who}{++this.texts}";

        private string At(int document) => Path.Combine(this.folder, Names[document]);

        private State? Some(Func<State, bool> where) => this.states.Where(where).ToArray() is { Length: > 0 } some ? some[this.random.Next(some.Length)] : null;

        private HeldState Held(State state) => Assert.Single(this.client.Held.States, x => x.Id.StartsWith(state.Number, StringComparison.Ordinal));

        private string?[] OnDisk() => [.. Names.Select(x => Path.Combine(this.folder, x)).Select(static x => File.Exists(x) ? File.ReadAllText(x) : null)];

        // The documents that stand otherwise than the client was last told; a project that does not load says nothing of them.
        private string[] Others() => !this.loads ? [] : [.. new[] { 0, 1 }.Where(i => this.told[i] is [.., var last] && last.Text != this.disk[i]).Select(static i => Names[i])];

        private void Load(bool loads)
        {
            this.loads = loads;
            File.WriteAllText(Path.Combine(this.folder, "App.kimiproj"), loads ? "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}" : "Targets=");
        }

        private void UserWrites(int document, string? text)
        {
            File.Delete(this.At(document));
            if (text is not null)
            {
                File.WriteAllText(this.At(document), text);
            }

            this.disk[document] = text;
        }

        // An answer reached the client: it names what changed, and shows a state, the disk's where no texts are given.
        private State? Receive(string? number, IEnumerable<string> named, IEnumerable<string> released, string?[]? made = null)
        {
            this.answers++;
            State? state = null;
            if (number is not null)
            {
                state = this.states.Find(x => x.Number == number);
                Assert.Equal(this.states.Find(x => Same(x.Texts, made ?? this.disk)), state); // One number for the same texts, and for no others.
                if (state is null)
                {
                    this.states.Add(state = new(number, [.. made ?? this.disk]));
                }

                (state.Kept, state.Shown) = (true, state.Shown || made is null);
            }

            foreach (var x in this.states.Where(x => released.Contains(x.Number)))
            {
                x.Kept = false;
            }

            if (made is null)
            {
                for (var i = 0; i < 2 && this.loads; i++)
                {
                    if (named.Contains(Names[i]) || this.told[i].Count == 0)
                    {
                        this.told[i].Add((this.answers, this.disk[i], false));
                    }
                }

                this.toldLoads = named.Contains("App.kimiproj") || this.answers == 1 ? this.loads : this.toldLoads;
            }

            return state;
        }

        private bool Leads(State from, State to)
        {
            var reached = new HashSet<State> { from };
            while (this.made.Any(x => reached.Contains(x.From) && reached.Add(x.To)))
            {
            }

            return from != to && reached.Contains(to);
        }

        // From where a candidate is to be written: the one of its chain that was written last, else the nearest that was the disk's.
        private State[] Beginnings(State candidate)
        {
            List<State[]> steps = [[candidate]];
            for (var all = new HashSet<State> { candidate }; steps[^1].Length != 0;)
            {
                steps.Add([.. this.made.Where(x => steps[^1].Contains(x.To)).Select(static x => x.From).Distinct().Where(all.Add)]);
            }

            return steps.SelectMany(static x => x).Where(static x => x.Written != 0).MaxBy(static x => x.Written) is { } last ? [last] :
                steps.Select(static x => x.Where(static y => y.Shown).ToArray()).First(static x => x.Length != 0);
        }

        // What the server hands out for a candidate, where the documents stand as the answer knows them; gives the request.
        private ApplyArguments? Ready(State candidate, ReadyRequest ready, string?[] standing, bool next = false)
        {
            var from = Assert.Single(this.Beginnings(candidate), x => x.Number == ready.From);
            if (!from.Kept)
            {
                Assert.Equal((null, NoRequest.NotKept), (ready.Request, ready.Why));
                return null;
            }

            var between = Between(from, candidate);
            string[] others = from == candidate ? [.. this.toldLoads ? [] : (string[])["App.kimiproj"], .. new[] { 0, 1 }.Where(i => this.told[i][^1].Text != candidate.Texts[i]).Select(static i => Names[i])] :
                [.. between.Where(i => standing[i] != candidate.Texts[i] && (standing[i] != from.Texts[i] || this.told[i][^1].Text != from.Texts[i])).Select(static i => Names[i])];
            Assert.Equal(others.Order(StringComparer.Ordinal), ready.Documents.Select(static x => x.File).Order(StringComparer.Ordinal));
            var nothing = between.All(i => standing[i] == candidate.Texts[i]);
            Assert.Equal(others.Length != 0 ? NoRequest.Otherwise : nothing ? NoRequest.Nothing : null, ready.Why);
            this.met(ready.Why switch { NoRequest.Otherwise => Met.Otherwise, NoRequest.Nothing => Met.Nothing, _ => next ? Met.HandedOutBesides : Met.HandedOut });
            if (ready.Request is { } request)
            {
                Assert.Equal((from.Number, candidate.Number), (request.From, request.Candidate));
                this.AssertNames(from, candidate, request.Documents);
            }

            return ready.Request;
        }

        private void AssertNames(State from, State to, ApplyDocuments documents)
        {
            Assert.Equal(Between(from, to).Where(i => to.Texts[i] is not null).Select(static i => Names[i]), documents.Write);
            Assert.Equal(Between(from, to).Where(i => to.Texts[i] is null).Select(static i => Names[i]), documents.Delete);
        }

        // A request that the client writes itself, of two states that it was shown and with the number of an answer that it read.
        private void ApplyByHand()
        {
            var (from, to) = (this.Some(static x => x.Shown || x.Written != 0)!, this.Some(static _ => true)!);
            if (this.random.Next(4) == 0)
            {
                from = this.Some(static _ => true)!;
            }

            this.Apply(
                new ApplyArguments("App.kimiproj", from.Number, to.Number, new([.. Between(from, to).Where(i => to.Texts[i] is not null).Select(static i => Names[i])], [.. Between(from, to).Where(i => to.Texts[i] is null).Select(static i => Names[i])]), this.random.Next(3) == 0 ? this.random.Next(this.answers) + 1 : this.answers),
                this.Sends());
        }

        private void Apply(ApplyArguments asked, bool send)
        {
            var (from, to) = (this.states.Find(x => x.Number == asked.From)!, this.states.Find(x => x.Number == asked.Candidate)!);
            if (!from.Kept || !to.Kept)
            {
                Assert.Equal(TryFailureKind.NoLongerKept, Assert.Throws<TryException>(() => this.applies.Apply(asked, null, CancellationToken.None)).Failure.Failure);
                this.met(Met.NoLongerKept);
                return;
            }

            // What is to be written, by the rules; and in which order.
            RefusalReason? refused = !from.Shown && from.Written == 0 ? RefusalReason.NeverStood : !this.Leads(from, to) ? RefusalReason.NotMadeFromIt : null;
            var between = Between(from, to);
            var decided = Decide();
            int[] order = refused is not null || decided.Contains(ApplyDecision.Conflict) ? [] : [.. between.Where((_, x) => decided[x] == ApplyDecision.Write).OrderBy(i => from.Texts[i] is null ? 0 : to.Texts[i] is null ? 2 : 1)];

            // The host fails at one of them, or the user changes the second while the first is written.
            var fails = this.random.Next(5) == 0 ? this.random.Next(2) : -1;
            var comes = fails < 0 && order.Length == 2 && this.random.Next(3) == 0;
            var excludes = !comes && OperatingSystem.IsWindows() && this.random.Next(3) != 0;
            var (text, came) = (this.random.Next(2) == 0 && order is [_, var later] && from.Texts[later] is not null ? null : this.Text("u"), false);
            string?[] start = [.. this.disk];
            using var stop = new CancellationTokenSource();
            var call = this.applies.Apply(asked, Writer, stop.Token);
            start.CopyTo(this.disk, 0);
            Assert.Equal(refused, call.Refused);
            this.AssertNames(from, to, call.Documents);
            if (refused is not null)
            {
                this.met(refused == RefusalReason.NeverStood ? Met.NeverStood : Met.NotMadeFromIt);
                return;
            }

            var results = new Dictionary<int, WriteOutcome>();
            foreach (var (nth, i) in order.Index())
            {
                if (nth == 1 && comes)
                {
                    this.disk[i] = text;
                }

                results[i] = nth == fails || (nth == 1 && comes) ? WriteOutcome.NotWritten : WriteOutcome.Written;
                if (results[i] == WriteOutcome.NotWritten)
                {
                    this.met(comes ? Met.StoppedByTheUser : Met.StoppedByTheHost);
                    break;
                }

                // The one promise: the client knew what stood there when it wrote the request, and made the new text from it.
                Assert.Equal(this.disk[i], this.told[i].FindLast(x => x.Own || x.Answer <= asked.Answer).Text);
                Assert.Contains(this.made, x => x.From.Texts[i] == this.disk[i] && x.To.Texts[i] != this.disk[i]);
                this.disk[i] = to.Texts[i];
                this.told[i].Add((this.answers + 1, to.Texts[i], true));
            }

            // Where nothing was written it is decided again, on what stands then.
            if (results.Count != 0 && !results.ContainsValue(WriteOutcome.Written))
            {
                this.met(Met.NothingWritten);
                decided = Decide();
            }

            Assert.Equal(this.disk, this.OnDisk());
            Assert.Equal(decided, call.Done!.Documents.Select(static x => x.Decision));
            Assert.Equal(between.Select(i => results.TryGetValue(i, out var result) ? result : default(WriteOutcome?)), call.Done.Documents.Select(static x => x.Result?.Outcome));
            var whole = !decided.Contains(ApplyDecision.Conflict) && order.All(i => results.GetValueOrDefault(i, WriteOutcome.NotWritten) == WriteOutcome.Written);
            Assert.Equal(whole, call.Done.Whole);
            to.Written = whole ? ++this.writes : to.Written;
            this.Count(whole, decided, order.Length, to, between, asked.Answer);

            // What its answer tells.
            var after = this.applies.Follow(call);
            Assert.Equal(this.loads && Same(this.disk, to.Texts), after.Standing!.Id == call.Candidate.Id);
            string[] changed = [.. after.Changed!.Select(static x => Path.GetFileName(x.File))];
            Assert.Equal(this.Others(), changed.Where(static x => x != "App.kimiproj"));
            var held = after.Held.Names(after.Held.States).Select(static x => x.Number).ToArray();
            var coming = this.states.Where(x => x != to && held.Contains(x.Number) && whole && this.Beginnings(x) is [var one] && one == to).ToArray();
            Assert.Equal(coming.Select(static x => x.Number).Order(StringComparer.Ordinal), after.Next.Select(x => after.Held.Number(x.Candidate.Project, x.Candidate.Id)).Order(StringComparer.Ordinal));
            var requests = this.loads ? coming.Select(x => this.Ready(x, after.Next.Single(y => y.Candidate.Id.StartsWith(x.Number, StringComparison.Ordinal)).Ready, this.disk, true)).OfType<ApplyArguments>().ToArray() : [];
            if (!send)
            {
                this.met(Met.NotSent);
                return;
            }

            // A long answer does not name all.
            var named = this.random.Next(4) == 0 && changed.Length != 0 ? changed[..^1] : changed;
            if (named != changed)
            {
                this.met(Met.NotNamed);
            }

            after.Sent(named);
            this.Receive(this.loads ? after.Held.Number(call.Candidate.Project, after.Standing.Id) : null, named, [.. after.Released.Select(static x => x.Id[..HeldStates.Digits])]);
            this.handed.AddRange(requests);

            ApplyDecision[] Decide() => [.. between.Select(i => !this.loads ? ApplyDecision.Conflict : this.disk[i] == to.Texts[i] ? ApplyDecision.Already :
                this.disk[i] == from.Texts[i] && this.told[i] is [.., var last] && last.Text == from.Texts[i] && last.Answer <= asked.Answer ? ApplyDecision.Write : ApplyDecision.Conflict)];

            DiskWriter Writer(string path, InputState before, InputState next)
            {
                var writer = new DiskWriterTest.MeddledWriter(path, before, next, excludes);
                var nth = Array.IndexOf(order, Array.IndexOf(Names, Path.GetFileName(path)));
                writer.BeforeAway = Come;
                writer.BeforeIn = _ => Come();
                writer.BeforeResize = _ => Come();
                return writer;

                void Come()
                {
                    if (!send)
                    {
                        stop.Cancel(); // Cancelled from the first write on, which changes nothing.
                    }

                    if (!came && nth == fails)
                    {
                        came = true;
                        throw new IOException("The host fails.");
                    }

                    if (!came && comes)
                    {
                        came = true;
                        this.UserWrites(order[1], text);
                    }
                }
            }
        }

        private void Count(bool whole, ApplyDecision[] decided, int toWrite, State to, int[] between, int answer)
        {
            if (whole)
            {
                this.met(toWrite == 0 ? Met.Already : Same(this.disk, to.Texts) ? Met.Whole : Met.WholeButNotTheCandidate);
            }

            foreach (var i in between.Where((_, x) => decided[x] == ApplyDecision.Conflict))
            {
                this.met(!this.loads ? Met.NothingLoads : this.told[i][^1].Text != this.disk[i] ? Met.ConflictByWhatIsKnown : this.told[i][^1].Answer > answer ? Met.ConflictByTheNumber : Met.ConflictByTheText);
            }
        }

        // `try` without its checks: the same states, by the same calls.
        private (string Number, string[] Changed, string[] Released, Action Sent) Show()
        {
            var project = this.client.Select("App.kimiproj", null, CancellationToken.None);
            var state = this.client.StateOf(project.Session.Take(), project);
            var kept = this.client.With([], state);
            string[] changed = [.. (project.Known.ChangedIn(state.Snapshot) ?? []).Select(static x => Path.GetFileName(x.File))];
            return (kept.Held.Number(project, state.Id), changed, [.. kept.Released.Select(static x => x.Id[..HeldStates.Digits])], () => this.client.Keep(kept, state, true, changed));
        }

        private (string Number, string[] Changed, string[] Released, Action Sent) Edit(State from, string?[] later)
        {
            int[] edited = [.. new[] { 0, 1 }.Where(i => later[i] != from.Texts[i] || later[i] is not null)];
            if (this.checks)
            {
                return this.Call(JsonSerializer.Serialize(new
                {
                    project = "App.kimiproj",
                    @base = from.Number,
                    edits = new[] { edited.Select(i => later[i] is null ? new { document = Names[i], delete = true } : from.Texts[i] is null ? new { document = Names[i], create = later[i] } : (object)new { document = Names[i], content = later[i] }) },
                }));
            }

            var held = this.Held(from);
            var (changes, candidate) = held.Project.Session.Prepare(held.Snapshot, [.. edited.Select(i => (File: SourceIdentity.FromPath(this.At(i)), Text: later[i], Was: from.Texts[i])).Select(static x =>
                x.Text is null ? new DocumentEdit.Delete(x.File) : x.Was is null ? new DocumentEdit.Create(x.File, x.Text) : (DocumentEdit)new DocumentEdit.Write(x.File, x.Text))]);
            Assert.Empty(changes.Failures);
            var state = this.client.StateOf(candidate!, held.Project);
            var kept = this.client.With([state], held);
            return (kept.Held.Number(held.Project, state.Id), [], [.. kept.Released.Select(static x => x.Id[..HeldStates.Digits])], () => this.client.Keep(kept, held, false, [], state));
        }

        private (string Number, string[] Changed, string[] Released, Action Sent) Call(string arguments)
        {
            var (_, form, failed, sent) = this.tries.Call(JsonElement.Parse(arguments), CancellationToken.None);
            Assert.False(failed, form);
            var json = JsonElement.Parse(form);
            return (
                json.GetProperty("state").GetProperty("number").GetString()!,
                json.TryGetProperty("changed", out var changed) ? [.. changed.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!)] : [],
                json.TryGetProperty("released", out var released) ? [.. released.EnumerateArray().Select(static x => x.GetProperty("number").GetString()!)] : [],
                sent!);
        }

        private sealed class State(string number, string?[] texts)
        {
            public string Number { get; } = number;

            public string?[] Texts { get; } = texts;

            public bool Kept { get; set; }

            public bool Shown { get; set; }

            /// <summary>Gets or sets which of the whole applies was its last; 0 for none.</summary>
            public int Written { get; set; }
        }
    }
}
