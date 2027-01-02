// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The model of what an AI knows (McpApplyTest.Model, McpApplyUsersTest) with runs that stand while everything else goes on: a user, an AI and a server with two documents, in the order in which the
// test lets them come, by the calls of the tools. An answer is formed and sent apart, since a run may answer between the two. What the AI was told is read from the names that it was given alone: so
// each answer on the files names exactly what stands otherwise, and a run's names that or says that it does not tell.
public sealed partial class McpRunTest
{
    private enum Met
    {
        Told,
        NotToldBehindAReading,
        NotToldBehindAnAnswer,
        NoneOfTheFiles,
        EndedFirst,
        AnotherAnswers,
        LetGo,
        Applied,
        NotWritten,
    }

    // Every sequence of three events out of twelve between the beginning of a run and its answer: behind a change that nobody told, and behind an answer that was cut, of which the user took back
    // what stood behind the cut.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task EveryOrderTellsWhatWasNotTold(int beginning)
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        int[] events = [0, 1, 2, 3, 4, 5, 7, 8, 9, 10, 12, 13];
        await Parallel.ForEachAsync(events.SelectMany(x => events.Select(y => (x, y))), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, async (two, _) =>
        {
            foreach (var third in events)
            {
                int[] all = [two.x, two.y, third];
                var model = new Model(this.Folder(string.Join(' ', all)), new(0), static _ => { });
                model.Begin(beginning);
                try
                {
                    var done = 0;
                    while (done < all.Length && await model.Do(all[done]))
                    {
                        done++;
                    }

                    if (done == all.Length)
                    {
                        await model.Finish();
                    }
                    else if (done < all.Length - 1)
                    {
                        return; // With nothing to do for one of the two it is a shorter sequence, whatever the third is.
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(string.Join(' ', all), ex);
                }
            }
        });
    }

    [Fact]
    public async Task AnyOrderTellsWhatWasNotTold()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, NotHere);
        var met = new int[Enum.GetValues<Met>().Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, 90), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, async (seed, _) =>
        {
            int[] events = [.. Enumerable.Range(0, 17), 9, 9, 12, 12]; // The rest of an answer, and a run's own, are met before the next reading.
            var random = new Random(seed);
            var model = new Model(this.Folder("m" + seed.ToString(CultureInfo.InvariantCulture)), random, x => Interlocked.Increment(ref met[(int)x]));
            model.Begin(seed % 3);
            for (var i = 0; i < 60; i++)
            {
                await model.Do(events[random.Next(events.Length)]);
            }

            await model.Finish();
        });
        Assert.True(met.All(static x => x >= 5), string.Join(" ", met.Select(static (x, i) => $"{(Met)i}: {x}")));
    }

    private sealed class Model
    {
        private static readonly string[] Names = ["A.kimi", "B.kimi"];
        private static readonly string[] First = ["// A0", "// B0"];

        private readonly string folder;
        private readonly Random random;
        private readonly Action<Met> met;
        private readonly ClientStates client;
        private readonly StepHost host;
        private readonly Executions executions;
        private readonly RunTool tool;
        private readonly ApplyTool applies;
        private readonly string server;

        // What is, and what the AI was told of it or wrote.
        private readonly string[] disk = [.. First];
        private readonly string[] told = [.. First];
        private readonly Dictionary<string, string[]> texts = []; // Of each state.
        private readonly HashSet<string> handed = []; // The states that an answer showed.
        private readonly HashSet<string> gone = []; // Those that an answer named as let go, sent or not, and that none has shown since.
        private readonly List<(LateAnswer Late, RunExecution Run, string[] Texts, (int Read, int Told)? Moves)> waiting = [];
        private readonly List<RunExecution> running = []; // The first one stands.
        private Action? formed; // By the worker, and not sent yet.
        private HeldState? last; // Shown as the disk's.
        private Snapshot? shown; // The same, while no write came behind it.
        private (HeldState State, string[] Left)? rest;
        private HeldState? candidate;
        private ApplyArguments? request;
        private ApplyArguments? composed;
        private (int Read, int Told) moves; // How often the files were read or written, and how often an answer told a changed one.
        private int number; // That it read last.
        private int written;
        private int runs;

        public Model(string folder, Random random, Action<Met> met)
        {
            (this.folder, this.random, this.met, this.client) = (folder, random, met, new(folder));
            this.host = new(Directory.CreateDirectory(folder + ".runs").FullName) { Stands = static x => x == "building" };
            this.executions = new(this.host);
            (this.tool, this.applies) = (new(this.client, this.executions, static () => Task.CompletedTask), new(this.client));
            var first = this.executions.Open(default);
            this.executions.Stop(first);
            this.server = first.Number[..^1];
            File.WriteAllText(Path.Combine(folder, "App.kimiproj"), Settings);
            File.WriteAllText(Path.Combine(folder, "t.kimi"), Works);
            this.Write(First[0], First[1]);
        }

        public void Begin(int beginning)
        {
            this.Look(false, true);
            if (beginning == 2)
            {
                this.Edit(true);
                this.Run(this.candidate);
                return;
            }

            this.Write(this.Text(), this.Text());
            if (beginning == 1)
            {
                this.Look(true, true);
                this.Write(this.disk[0], First[1]);
            }

            this.Run(null);
        }

        // Whether there was something to do.
        public async Task<bool> Do(int what)
        {
            switch (what)
            {
                case 0:
                    this.Write(this.Text(), this.Text());
                    return true;
                case 1 when this.disk[0] != First[0]:
                    this.Write(First[0], this.disk[1]);
                    return true;
                case 2 or 3 or 4:
                    this.Look(what == 3, what != 4);
                    return true;
                case 5 or 6:
                    return this.Edit(what == 5);
                case 7 or 8 when this.request is not null:
                    return this.Apply(this.request, what == 7);
                case 9 when this.rest is not null:
                    return this.Rest();
                case 10:
                    return this.Run(null);
                case 11 when this.candidate is not null:
                    return this.Run(this.candidate);
                case 12 when this.waiting.Count != 0:
                    this.Answer();
                    return true;
                case 13 when this.running.Count != 0:
                    await this.End();
                    return true;
                case 14 when this.formed is not null:
                    this.formed = null; // The client cancels it.
                    return true;
                case 15 when this.request is not null:
                    this.composed = this.request with { Answer = this.number }; // By hand, as one who has read every answer that came.
                    return true;
                case 16 when this.composed is not null:
                    return this.Apply(this.composed, true);
                default:
                    return false;
            }
        }

        // All answers come; the files are told as they are then, and each state that an answer showed is there, or one named it as let go.
        public async Task Finish()
        {
            while (this.running.Count != 0)
            {
                await this.End();
            }

            while (this.waiting.Count != 0)
            {
                this.Answer();
            }

            await Task.WhenAll(this.client.Held.States.SelectMany(static x => x.Runs).Select(static x => x.End)).WaitAsync(LspTestClient.Patience); // Also those that another one answers.
            this.Look(false, true);
            Assert.Equal(this.disk, this.told);
            Assert.All(this.handed, x => Assert.True(this.gone.Contains(x) || Array.Exists(this.client.Held.States, y => y.Id == x)));
            Assert.InRange(this.client.Held.States.Length, 1, HeldStates.Maximum);
            await this.executions.DisposeAsync();
            Assert.Equal((0, true), (this.host.Inside, this.host.IsDisposed));
        }

        private string Text() => $"// {++this.written}";

        private void Write(string a, string b)
        {
            (this.disk[0], this.disk[1]) = (a, b);
            File.WriteAllText(Path.Combine(this.folder, Names[0]), a);
            File.WriteAllText(Path.Combine(this.folder, Names[1]), b);
        }

        // What stands otherwise in some texts than the AI was told.
        private string[] Others(string[] now) => [.. Names.Where((_, i) => this.told[i] != now[i])];

        private void Hear(string[] named, string[] now)
        {
            this.moves.Told += named.Length == 0 ? 0 : 1;
            foreach (var i in new[] { 0, 1 }.Where(i => named.Contains(Names[i])))
            {
                this.told[i] = now[i];
            }
        }

        private void Show(HeldState state)
        {
            this.handed.Add(state.Id);
            this.gone.Remove(state.Id);
        }

        private void Gone(IEnumerable<HeldState> released)
        {
            foreach (var state in released)
            {
                this.gone.Add(state.Id);
                this.met(Met.LetGo);
            }
        }

        // The worker goes on to the next request when it has sent the answer of the one before.
        private void Worker()
        {
            this.formed?.Invoke();
            this.formed = null;
            this.client.Settle();
        }

        private void Form(Action answer, bool send)
        {
            this.formed = answer;
            if (send)
            {
                this.formed();
                this.formed = null;
            }
        }

        // `try` on the files, as far as it is asked what changed; the answer may be cut before the last name.
        private void Look(bool cut, bool send)
        {
            this.Worker();
            var project = this.client.Select("App.kimiproj", null, CancellationToken.None);
            var state = this.client.StateOf(this.client.Read(project), project);
            this.moves.Read++;
            string[] now = this.texts[state.Id] = [.. this.disk];
            var (kept, number) = (this.client.With([], state), this.client.Number());
            string[] changed = [.. (this.client.Known.ChangedIn(state.Snapshot) ?? []).Select(static x => Path.GetFileName(x.File))];
            this.Gone(kept.Released);
            this.Form(Sent, send);

            void Sent()
            {
                Assert.Equal(this.Others(now), changed);
                var named = cut && changed.Length != 0 ? changed[..^1] : changed;
                this.client.Keep(kept, state, true, named, number);
                this.Hear(named, now);
                this.Show(state);
                (this.last, this.shown, this.number) = (state, state.Snapshot, number);
                this.rest = named.Length == changed.Length ? this.rest : (state, changed[^1..]);
            }
        }

        // The rest of an answer that was cut. It counts while no later one has shown the files.
        private bool Rest()
        {
            this.Worker();
            var (state, left) = this.rest!.Value;
            this.rest = null;
            if (!Array.Exists(this.client.Held.States, x => x == state))
            {
                return false;
            }

            var (kept, number) = (this.client.With([], state), this.client.Number());
            this.Gone(kept.Released);
            this.client.Keep(kept, state, false, left, number);
            this.Show(state);
            this.number = number;
            if (state.Snapshot == this.shown)
            {
                this.Hear(left, this.texts[state.Id]);
            }

            return true;
        }

        // `try` with an edit of the files that were shown last.
        private bool Edit(bool send)
        {
            this.Worker();
            var from = this.last!;
            if (!Array.Exists(this.client.Held.States, x => x == from))
            {
                return false;
            }

            var text = this.Text();
            var (_, made) = from.Project.Session.Prepare(from.Snapshot, [new DocumentEdit.Write(SourceIdentity.FromPath(Path.Combine(this.folder, Names[0])), text)]);
            var state = this.client.StateOf(made!, from.Project);
            this.texts[state.Id] = [text, this.texts[from.Id][1]];
            var (kept, number) = (this.client.With([state], from), this.client.Number());
            var (ready, documents) = (this.client.Request(state, kept.Held, number, from, null), this.client.DocumentsOf(state, kept.Held, from));
            this.Gone(kept.Released);
            this.Form(Sent, send);
            return true;

            void Sent()
            {
                this.client.Keep(kept, from, false, [], number, (state, documents));
                this.Show(state);
                this.Show(from);
                (this.candidate, this.request, this.number) = (state, ready.Request, number);
            }
        }

        private bool Apply(ApplyArguments asked, bool send)
        {
            this.Worker();
            ApplyCall call;
            try
            {
                call = this.applies.Apply(asked, null, CancellationToken.None);
            }
            catch (TryException)
            {
                return false; // A state of it is let go.
            }

            Assert.Null(call.Refused);
            this.moves.Read++;
            var to = this.texts[call.Candidate.Id];
            foreach (var i in new[] { 0, 1 }.Where(i => call.Done!.Documents.Any(x => x.Written && Path.GetFileName(x.File.Value) == Names[i])))
            {
                Assert.Equal(this.told[i], this.disk[i]); // The one promise: no text is written over that the AI was not told.
                (this.disk[i], this.told[i], this.shown) = (to[i], to[i], null);
            }

            this.met(call.Done!.Begun ? Met.Applied : Met.NotWritten);
            var after = this.applies.Follow(call);
            this.texts[after.Standing!.Id] = [.. this.disk];
            this.Gone(after.Released);
            if (!send)
            {
                return true;
            }

            string[] changed = [.. after.Changed!.Select(static x => Path.GetFileName(x.File))];
            Assert.Equal(this.Others(this.disk), changed);
            after.Sent(changed);
            this.Hear(changed, this.disk);
            Array.ForEach([call.From, call.Candidate, after.Standing], this.Show);
            (this.last, this.shown, this.number) = (after.Standing, after.Standing.Snapshot, after.Number);
            return true;
        }

        // A run on the files, or on a candidate, as far as its waiter: the worker's turn is over when it returns.
        private bool Run(HeldState? at)
        {
            this.Worker();
            if (at is not null && !Array.Exists(this.client.Held.States, x => x == at))
            {
                return false;
            }

            (LateAnswer Late, RunExecution Run, string[] Texts, (int Read, int Told)? Moves) one = default;
            var late = this.tool.Read(new() { Project = "App.kimiproj", At = at?.Id, Documents = at is null ? null : [.. this.client.DocumentsOf(at, this.client.Held, null).Select(static x => x.Value)] }, CancellationToken.None, x => this.Hear(x, one));
            late.Turn!();
            this.moves.Read += at is null ? 1 : 0;
            var run = this.executions.Find($"{this.server}{++this.runs + 1}")!;
            one = (late, run, at is null ? [.. this.disk] : this.texts[at.Id], at is null ? this.moves : null);
            this.waiting.Add(one);
            if (this.executions.ActualOf(run) == run)
            {
                this.running.Add(run);
            }
            else
            {
                this.met(Met.AnotherAnswers);
            }

            return true;
        }

        private void Answer()
        {
            var one = this.waiting[0];
            this.waiting.RemoveAt(0);
            one.Late.Form();
        }

        private (string Json, IEnumerable<string>? Named) Hear(RunStanding answer, (LateAnswer Late, RunExecution Run, string[] Texts, (int Read, int Told)? Moves) one)
        {
            var (run, head) = (answer.Run!, answer.Head!);
            this.met(run.End.IsCompleted ? Met.EndedFirst : one.Moves is not { } moves ? Met.NoneOfTheFiles : moves == this.moves ? Met.Told : moves.Read == this.moves.Read ? Met.NotToldBehindAnAnswer : Met.NotToldBehindAReading);
            Assert.Equal(!this.running.Contains(run), run.End.IsCompleted);
            Assert.Equal(one.Moves == this.moves, answer.TellsChanges);
            var state = Array.Find(this.client.Held.States, x => x.Id.StartsWith(head.State.Number, StringComparison.Ordinal));
            if (state is not null)
            {
                this.texts[state.Id] = one.Texts;
                this.Show(state);
            }

            foreach (var name in head.Released)
            {
                this.gone.UnionWith(this.handed.Where(x => x.StartsWith(name.Number, StringComparison.Ordinal)));
            }

            if (!answer.TellsChanges)
            {
                return (string.Empty, []);
            }

            string[] changed = [.. head.Changed!.Select(static x => Path.GetFileName(x.File))];
            Assert.Equal(this.Others(one.Texts), changed);
            var named = this.random.Next(4) == 1 && changed.Length != 0 ? changed[..^1] : changed;
            this.Hear(named, one.Texts);
            (this.last, this.shown) = (state ?? this.last, state?.Snapshot);
            return (string.Empty, named);
        }

        private async Task End()
        {
            (await this.host.At("building")).Go();
            await this.running[0].End.WaitAsync(LspTestClient.Patience);
            this.running.RemoveAt(0);
        }
    }
}
