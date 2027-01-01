// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The model of the settled design's 6.7 (two documents, a user, a client, a server) beside the tools: what a user and a client do, and a second computation on plain texts
// that says what an apply writes, what stands afterwards, what each answer names, and which states are kept. What reached the client is read from the names in the answers
// alone, never from the server's record, and no document may be written of which the client did not know what stood there.
// From which state a candidate is to be written the model does not say by a rule of its own. The server names it, and what is asked of it is in the sequence of events:
// it stood, and the client came from there to the candidate; whoever edits what the last answer showed is handed a request from there; and no request writes a text again
// that stood in a state through which the client came to the candidate, once the user took it back and the client was told.
public sealed partial class McpApplyTest
{
    // Random users and clients, each in a folder of its own, through `try` itself and the value of `apply`.
    [Fact]
    public void AnApplyDoesWhatTheModelSays()
    {
        var met = new int[Enum.GetValues<Met>().Length];
        Parallel.For(0, 400, new() { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var model = new Model(Path.Combine(this.directory, "m" + seed.ToString(CultureInfo.InvariantCulture)), new(seed), seed % 8 == 0, x => Interlocked.Increment(ref met[(int)x]));
            model.Ask(true);
            for (var i = 0; i < 28; i++)
            {
                model.Next();
            }
        });
        Assert.All(met.Select(static (x, i) => ((Met)i, x)), static x => Assert.True(x.x >= 5, $"{x.Item1}: {x.x}"));
    }

    // Every sequence of some events, behind each of three beginnings: a chain of two candidates that were not written; one that was; and one behind it that the client wrote
    // with its own editor.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EverySequenceDoesWhatTheModelSays(int beginning)
    {
        const int length = 3;
        Parallel.For(0, (int)Math.Pow(Model.Events, length), new() { MaxDegreeOfParallelism = 4 }, sequence =>
        {
            var model = new Model(Path.Combine(this.directory, "s" + sequence.ToString(CultureInfo.InvariantCulture)), new(0), false, static _ => { });
            model.Begin(beginning);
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
        LetGo,
        NotSent,
        NotNamed,
        EditedWhatStands,
        HandedOut,
        HandedOutBesides,
        TakenBack,
        Otherwise,
        Nothing,
    }

    private sealed class Model
    {
        /// <summary>How many events <see cref="Do"/> has.</summary>
        public const int Events = 12;

        private const string Settings = "App.kimiproj";

        private static readonly string[] Names = ["A.kimi", "B.kimi"];
        private static readonly string[] First = ["// A0", "// B0"];

        private readonly string folder;
        private readonly Random random;
        private readonly bool checks;
        private readonly Action<Met> met;
        private readonly ClientStates client;
        private readonly TryTool tries;
        private readonly ApplyTool applies;

        // What is: the texts on the disk, null for no file. What the client was told of each document, or wrote, with the number of the answer. And the texts that the user
        // took back: each stood there, the client was told that it does not any more, and has neither gone from it itself since nor made it again by an edit.
        private readonly string?[] disk = [.. First];
        private readonly List<(int Answer, string? Text, bool Own)>[] told = [[], []];
        private readonly HashSet<string?>[] taken = [[], []];
        private readonly (bool Is, string? Text)[] own = new (bool, string?)[2]; // The text that the client brought there itself, until it was told of the document.

        // The states that it was shown, and which of them it made from which; and those that are kept, the one asked for last first.
        private readonly List<State> states = [];
        private readonly List<(State From, State To)> made = [];
        private readonly List<ApplyArguments> handed = [];
        private State[] kept = [];
        private State? shown; // By the last answer on the disk's state, and nothing was written since.

        // Whether the project loads, and whether the client was told that it does.
        private bool loads = true;
        private bool toldLoads = true;
        private int answers;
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

        public void Begin(int beginning)
        {
            this.Ask(true);
            this.Try(this.kept[0], [beginning == 2 ? First[0] : this.Text("a"), beginning == 2 ? this.Text("a") : First[1]], true);
            if (beginning == 0)
            {
                this.Try(this.kept[0], [this.kept[0].Texts![0], this.Text("a")], true);
                return;
            }

            this.Ask(true);
            this.Apply(0, true);
            if (beginning == 2)
            {
                this.Try(this.kept[0], [this.Text("a"), this.kept[0].Texts![1]], true);
                this.WriteItself(this.states[^1]);
            }
        }

        public void Next()
        {
            if (!Array.Exists(this.kept, static x => x.Loads))
            {
                this.Load(true);
                this.Ask(true); // What does not load is no beginning of anything.
            }

            switch (this.random.Next(19))
            {
                case 0 or 1 or 2:
                    this.UserWrites(this.random.Next(2), this.random.Next(5) switch { 0 => null, 1 or 2 => this.Some(static x => x.Loads).Texts![this.random.Next(2)], _ => this.Text("u") });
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
                case 11:
                    this.WriteItself(this.states.FindLast(static x => x.Loads)!);
                    break;
                case 12:
                    this.Again(this.Some(x => x.Loads && this.kept.Contains(x)), this.Sends());
                    break;
                case <= 15 when this.handed.Count != 0:
                    this.Apply(this.random.Next(3) == 0 ? this.random.Next(this.handed.Count) : this.handed.Count - 1, this.Sends());
                    break;
                default:
                    this.ApplyByHand();
                    break;
            }

            Array.ForEach(this.kept, x => this.Question(x));
        }

        public void Do(int @event)
        {
            switch (@event)
            {
                case 0:
                    this.UserWrites(0, First[0]);
                    break;
                case 1 or 2:
                    this.UserWrites(@event - 1, this.Text("u"));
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
                case 11:
                    this.WriteItself(this.states.FindLast(static x => x.Loads)!);
                    break;
            }

            Array.ForEach(this.kept, x => this.Question(x));
        }

        // The client asks for the files as they are now.
        public void Ask(bool send)
        {
            var before = this.Beginning(this.Find(this.loads ? this.disk : null));
            var (number, changed, released, sent) = this.checks ? this.Call("{\"project\":\"App.kimiproj\"}") : this.Show();
            Assert.Equal(this.Others(), changed.Where(static x => x != Settings));
            if (!send)
            {
                this.met(Met.NotSent);
                return;
            }

            sent();
            this.Receive(number, changed, released, before);
        }

        // The client edits a document, or both, of a state that is kept, mostly the last one.
        public void Try(int document, bool send)
        {
            var from = this.random.Next(4) != 0 ? this.states.FindLast(x => x.Loads && this.kept.Contains(x))! : this.Some(x => x.Loads && this.kept.Contains(x));
            string?[] later = [.. from.Texts!];
            foreach (var i in this.random.Next(4) == 0 ? (int[])[0, 1] : [document])
            {
                later[i] = this.random.Next(6) switch { 0 when from.Texts![i] is not null => null, 1 => this.Some(static x => x.Loads).Texts![i] ?? this.Text("a"), _ => this.Text("a") };
            }

            this.Try(from, later, send);
        }

        public void Apply(int handed, bool send) => this.Apply(this.handed[handed], send);

        private static int[] Between(State from, State to) => [.. new[] { 0, 1 }.Where(i => from.Texts![i] != to.Texts![i])];

        private bool Sends() => this.random.Next(5) != 0;

        private string Text(string who) => $"// {who}{++this.texts}";

        private string At(int document) => Path.Combine(this.folder, Names[document]);

        private State Some(Func<State, bool> where) => this.states.Where(where).ToArray() is var some ? some[this.random.Next(some.Length)] : null!;

        private HeldState Held(State state) => Assert.Single(this.client.Held.States, x => x.Id == state.Id);

        private State? Find(string?[]? texts) => this.states.Find(x => texts is null ? !x.Loads : x.Texts.AsSpan().SequenceEqual(texts));

        private string?[] OnDisk() => [.. Names.Select(x => Path.Combine(this.folder, x)).Select(static x => File.Exists(x) ? File.ReadAllText(x) : null)];

        // The documents that stand otherwise than the client was last told; a project that does not load says nothing of them.
        private string[] Others() => !this.loads ? [] : [.. new[] { 0, 1 }.Where(i => this.told[i] is [.., var last] && last.Text != this.disk[i]).Select(static i => Names[i])];

        private void Load(bool loads)
        {
            (this.loads, this.shown) = (loads, null);
            File.WriteAllText(Path.Combine(this.folder, Settings), loads ? "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}" : "Targets=");
        }

        private void UserWrites(int document, string? text)
        {
            File.Delete(this.At(document));
            if (text is not null)
            {
                File.WriteAllText(this.At(document), text);
            }

            (this.disk[document], this.shown) = (text, null);
        }

        // The client writes a state with its own editor, and asks for the files as they are then.
        private void WriteItself(State state)
        {
            for (var i = 0; i < 2; i++)
            {
                this.UserWrites(i, state.Texts![i]);
                this.own[i] = (true, state.Texts[i]);
            }

            this.Ask(true);
        }

        private void Try(State from, string?[] later, bool send)
        {
            var (number, changed, released, sent) = this.Edit(from, later);
            Assert.Empty(changed);
            if (!send)
            {
                this.met(Met.NotSent);
                return;
            }

            sent();
            var state = this.Remember(number, later);
            this.made.Remove((from, state));
            this.made.Add((from, state));
            Array.ForEach(Between(from, state), i => this.taken[i].Remove(later[i]));
            this.Keep(released, this.Beginning(state), state, this.Beginning(from), from);
            var ready = this.Question(state)!;

            // Whoever edits what the last answer showed can write it, whatever was written before and by whom; what was there once itself may have been taken back.
            if (from == this.shown && !state.Stood && this.told.Index().All(x => x.Item[^1].Text == this.disk[x.Index]))
            {
                this.met(Met.EditedWhatStands);
                Assert.Equal((from.Number, null), (ready.From, ready.Why));
            }

            if (ready.Request is { } request)
            {
                this.handed.Add(request);
            }
        }

        // The client asks for a kept state by its number, and so for the request to write it.
        private void Again(State state, bool send)
        {
            var (_, changed, released, sent) = this.checks ? this.Call($"{{\"project\":\"App.kimiproj\",\"base\":\"{state.Number}\"}}") : this.Name(state);
            Assert.Empty(changed);
            if (!send)
            {
                this.met(Met.NotSent);
                return;
            }

            sent();
            this.Keep(released, this.Beginning(state), state);
            if (this.Question(state)?.Request is { } request)
            {
                this.handed.Add(request);
            }
        }

        // The state of a number that an answer shows; null for the texts of a project that does not load. One number for the same texts, and for no others.
        private State Remember(string number, string?[]? texts)
        {
            var state = this.states.Find(x => x.Number == number);
            Assert.Equal(this.Find(texts), state);
            if (state is null)
            {
                this.states.Add(state = new(number, Assert.Single(this.client.Held.States, x => x.Id.StartsWith(number, StringComparison.Ordinal)).Id, [.. texts ?? []]));
            }

            return state;
        }

        // An answer was sent: these states are kept first, each once, then the others as before, eight in all.
        private void Keep(IEnumerable<string> released, params State?[] first)
        {
            State[] all = [.. first.OfType<State>().Union(this.kept)];
            this.kept = [.. all.Take(8)];
            Assert.Equal(all.Skip(8).Select(static x => x.Number), released);
            Assert.Equal(this.kept.Select(static x => x.Number), this.client.Held.Names(this.client.Held.States).Select(static x => x.Number));
            if (all.Length > 8)
            {
                this.met(Met.LetGo);
            }

            this.answers++;
        }

        // An answer on the disk's state was sent: it names what changed, and shows the state.
        private void Receive(string number, IEnumerable<string> named, IEnumerable<string> released, params State?[] first)
        {
            var state = this.Remember(number, this.loads ? this.disk : null);
            this.Keep(released, [.. first, state]);
            for (var i = 0; i < 2 && this.loads; i++)
            {
                if (this.told[i].Count == 0 || named.Contains(Names[i]))
                {
                    if (this.told[i] is [.., var last] && this.own[i] != (true, this.disk[i]))
                    {
                        this.taken[i].Add(last.Text);
                    }

                    this.own[i] = default;
                    this.taken[i].Remove(this.disk[i]);
                    this.told[i].Add((this.answers, this.disk[i], false));
                }
            }

            this.toldLoads = named.Contains(Settings) || this.answers == 1 ? this.loads : this.toldLoads;
            (state.Stood, this.shown) = (true, state);
        }

        // Whether the client's edits lead from one state to another, and do so without a state of some kind behind the first.
        private bool Leads(State from, State to, Func<State, bool>? without = null)
        {
            var reached = new HashSet<State> { from };
            while (this.made.Any(x => reached.Contains(x.From) && without?.Invoke(x.To) != true && reached.Add(x.To)))
            {
            }

            return from != to && reached.Contains(to);
        }

        // The state from which the server writes another one, as it says itself; null where nothing of it stood.
        private State? From(State state)
        {
            var from = this.client.Held.States[0].Project.Lineage.From(state.Id, null) is { } id ? Assert.Single(this.states, x => x.Id == id) : null;
            Assert.True(from is null ? !state.Loads : from.Stood && (from == state || this.Leads(from, state)));
            return from;
        }

        // That state where it is kept, so that it is kept before the other.
        private State? Beginning(State? state) => state is not null && this.From(state) is { } from && this.kept.Contains(from) ? from : null;

        // What the server hands out for a state, asked behind the last answer.
        private ReadyRequest? Question(State state)
        {
            if (!state.Loads)
            {
                return null;
            }

            var ready = this.client.Request(this.Held(state), this.client.Held, this.answers, null, null);
            this.Check(state, ready, [.. this.told.Select(static x => x[^1].Text)]);
            return ready;
        }

        // What the server hands out for a candidate, where the documents stand as the answer knows them.
        private void Check(State candidate, ReadyRequest ready, string?[] standing, bool besides = false)
        {
            var from = this.From(candidate)!;
            Assert.Equal(from.Number, ready.From);
            if (!this.kept.Contains(from))
            {
                Assert.Equal((null, NoRequest.NotKept), (ready.Request, ready.Why));
                return;
            }

            var between = Between(from, candidate);
            string[] others = from == candidate ? [.. this.toldLoads ? [] : (string[])[Settings], .. new[] { 0, 1 }.Where(i => this.told[i][^1].Text != candidate.Texts![i]).Select(static i => Names[i])] :
                [.. between.Where(i => standing[i] != candidate.Texts![i] && (standing[i] != from.Texts![i] || this.told[i][^1].Text != from.Texts[i])).Select(static i => Names[i])];
            Assert.Equal(others.Order(StringComparer.Ordinal), ready.Documents.Order(StringComparer.Ordinal));
            var nothing = between.All(i => standing[i] == candidate.Texts![i]);
            Assert.Equal(others.Length != 0 ? NoRequest.Otherwise : nothing ? NoRequest.Nothing : null, ready.Why);

            // What the user took back: no request leaves out a state that had it there.
            int[] back = [.. new[] { 0, 1 }.Where(i => this.taken[i].Contains(candidate.Texts![i]) && standing[i] != candidate.Texts[i])];
            this.met(ready.Why == NoRequest.Nothing ? Met.Nothing : back.Length != 0 ? Met.TakenBack : ready.Request is null ? Met.Otherwise : besides ? Met.HandedOutBesides : Met.HandedOut);
            if (ready.Request is { } request)
            {
                Assert.DoesNotContain(between, i => back.Contains(i) && !this.Leads(from, candidate, x => x.Stood && x.Texts![i] == candidate.Texts![i]));
                Assert.Equal((from.Number, candidate.Number), (request.From, request.Candidate));
                this.AssertNames(from, candidate, request.Documents);
            }
        }

        private void AssertNames(State from, State to, ApplyDocuments documents)
        {
            Assert.Equal(Between(from, to).Where(i => to.Texts![i] is not null).Select(static i => Names[i]), documents.Write);
            Assert.Equal(Between(from, to).Where(i => to.Texts![i] is null).Select(static i => Names[i]), documents.Delete);
        }

        // A request that the client writes itself, of two states that it was shown and with the number of an answer that it read.
        private void ApplyByHand()
        {
            var (from, to) = (this.Some(x => x.Loads && (x.Stood || this.random.Next(8) == 0)), this.Some(static x => x.Loads));
            this.Apply(
                new ApplyArguments("App.kimiproj", from.Number, to.Number, new([.. Between(from, to).Where(i => to.Texts![i] is not null).Select(static i => Names[i])], [.. Between(from, to).Where(i => to.Texts![i] is null).Select(static i => Names[i])]), this.random.Next(3) == 0 ? this.random.Next(this.answers) + 1 : this.answers),
                this.Sends());
        }

        private void Apply(ApplyArguments asked, bool send)
        {
            var (from, to) = (this.states.Find(x => x.Number == asked.From)!, this.states.Find(x => x.Number == asked.Candidate)!);
            if (!this.kept.Contains(from) || !this.kept.Contains(to))
            {
                Assert.Equal(TryFailureKind.NoLongerKept, Assert.Throws<TryException>(() => this.applies.Apply(asked, null, CancellationToken.None)).Failure.Failure);
                this.met(Met.NoLongerKept);
                return;
            }

            // What is to be written, by the rules; and in which order.
            ApplyRefusal? refused = !from.Stood ? ApplyRefusal.NeverStood : !this.Leads(from, to) ? ApplyRefusal.NotMadeFromIt : null;
            var between = Between(from, to);
            var decided = Decide();
            int[] order = refused is not null || decided.Contains(ApplyDecision.Conflict) ? [] : [.. between.Where((_, x) => decided[x] == ApplyDecision.Write).OrderBy(i => from.Texts![i] is null ? 0 : to.Texts![i] is null ? 2 : 1)];

            // The host fails at one of them, or the user changes the second while the first is written.
            var fails = this.random.Next(5) == 0 ? this.random.Next(2) : -1;
            var comes = fails < 0 && order.Length == 2 && this.random.Next(3) == 0;
            var excludes = !comes && OperatingSystem.IsWindows() && this.random.Next(3) != 0;
            var (text, came) = (this.random.Next(2) == 0 && order is [_, var later] && from.Texts![later] is not null ? null : this.Text("u"), false);
            string?[] start = [.. this.disk];
            using var stop = new CancellationTokenSource();
            var call = this.applies.Apply(asked, Writer, stop.Token);
            start.CopyTo(this.disk, 0);
            Assert.Equal(refused, call.Refused);
            this.AssertNames(from, to, call.Documents);
            if (refused is not null)
            {
                this.met(refused == ApplyRefusal.NeverStood ? Met.NeverStood : Met.NotMadeFromIt);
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
                Assert.Contains(this.made, x => x.From.Texts![i] == this.disk[i] && x.To.Texts![i] != this.disk[i]);
                this.disk[i] = to.Texts![i];
                this.told[i].Add((this.answers + 1, to.Texts[i], true));
                this.taken[i].Remove(to.Texts[i]);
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
            var wrote = results.ContainsValue(WriteOutcome.Written);
            this.shown = wrote ? null : this.shown;
            to.Stood |= whole;
            if (whole && wrote)
            {
                Array.ForEach([0, 1], i => this.taken[i].RemoveWhere(x => x != to.Texts![i])); // The client has gone from there itself; who sends a request twice has not.
                Array.ForEach(between, i => this.own[i] = (true, to.Texts![i]));
            }

            this.Count(whole, decided, order.Length, to, between, asked.Answer);

            // What its answer tells. All that the client made from a candidate that is written now is written from there.
            var after = this.applies.Follow(call);
            Assert.Equal(this.loads && this.disk.AsSpan().SequenceEqual(to.Texts), after.Standing!.Id == call.Candidate.Id);
            string[] changed = [.. after.Changed!.Select(static x => Path.GetFileName(x.File))];
            Assert.Equal(this.Others(), changed.Where(static x => x != Settings));
            var made = this.states.Where(x => whole && this.Leads(to, x) && Array.Exists(after.Held.States, y => y.Id == x.Id)).ToArray();
            var coming = Array.FindAll(made, x => wrote || this.From(x) == to);
            Assert.Equal(coming.Select(static x => x.Id).Order(StringComparer.Ordinal), after.Next.Select(static x => x.Candidate.Id).Order(StringComparer.Ordinal));
            if (this.loads)
            {
                Array.ForEach(coming, x => this.Check(x, after.Next.Single(y => y.Candidate.Id == x.Id).Ready, this.disk, true));
            }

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

            State?[] first = [this.Beginning(to), to, this.Beginning(from), from, this.Beginning(this.Find(this.loads ? this.disk : null))];
            after.Sent(named);
            this.Receive(after.Held.Number(call.Candidate.Project, after.Standing.Id), named, after.Released.Select(static x => x.Id[..HeldStates.Digits]), first);
            this.handed.AddRange(this.loads ? after.Next.Select(static x => x.Ready.Request).OfType<ApplyArguments>() : []);

            ApplyDecision[] Decide() => [.. between.Select(i => !this.loads ? ApplyDecision.Conflict : this.disk[i] == to.Texts![i] ? ApplyDecision.Already :
                this.disk[i] == from.Texts![i] && this.told[i] is [.., var last] && last.Text == from.Texts[i] && last.Answer <= asked.Answer ? ApplyDecision.Write : ApplyDecision.Conflict)];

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
                this.met(toWrite == 0 ? Met.Already : this.disk.AsSpan().SequenceEqual(to.Texts) ? Met.Whole : Met.WholeButNotTheCandidate);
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

        private (string Number, string[] Changed, string[] Released, Action Sent) Name(State state)
        {
            var (held, kept) = (this.Held(state), this.client.With([], this.Held(state)));
            return (state.Number, [], [.. kept.Released.Select(static x => x.Id[..HeldStates.Digits])], () => this.client.Keep(kept, held, false, []));
        }

        private (string Number, string[] Changed, string[] Released, Action Sent) Edit(State from, string?[] later)
        {
            int[] edited = [.. new[] { 0, 1 }.Where(i => later[i] != from.Texts![i] || later[i] is not null)];
            if (this.checks)
            {
                return this.Call(JsonSerializer.Serialize(new
                {
                    project = "App.kimiproj",
                    @base = from.Number,
                    edits = new[] { edited.Select(i => later[i] is null ? new { document = Names[i], delete = true } : from.Texts![i] is null ? new { document = Names[i], create = later[i] } : (object)new { document = Names[i], content = later[i] }) },
                }));
            }

            var held = this.Held(from);
            var (changes, candidate) = held.Project.Session.Prepare(held.Snapshot, [.. edited.Select(i => (File: SourceIdentity.FromPath(this.At(i)), Text: later[i], Was: from.Texts![i])).Select(static x =>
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

        // A state by its texts, which one of a project that does not load has none of.
        private sealed class State(string number, string id, string?[] texts)
        {
            public string Number { get; } = number;

            public string Id { get; } = id;

            public string?[]? Texts { get; } = texts;

            public bool Loads { get; } = texts.Length != 0;

            /// <summary>Gets or sets a value indicating whether it stood: an answer showed it as the disk's, or an apply brought all of it there.</summary>
            public bool Stood { get; set; }
        }
    }
}
