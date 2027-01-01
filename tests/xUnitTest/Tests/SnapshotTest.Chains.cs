// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Kimi.Checking;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// Random chains of what a user, a client and the host do to two documents, beside a second computation on plain texts: the texts on the disk, the documents named
// and what is told of each come from it alone.
public sealed partial class SnapshotTest
{
    [Fact]
    public void AnApplyDoesWhatAPlainComputationSays()
    {
        var met = new int[Enum.GetValues<Met>().Length];
        Parallel.For(0, 700, new() { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var chain = new AppliedChain(Path.Combine(this.directory, "apply" + seed.ToString(CultureInfo.InvariantCulture)), new(seed), x => Interlocked.Increment(ref met[(int)x]));
            for (var i = 0; i < 20; i++)
            {
                chain.Next();
            }
        });

        Assert.All(met[..(int)(OperatingSystem.IsWindows() ? Met.ShutOut + 1 : Met.InPlace)].Select(static (x, i) => ((Met)i, x)), static x => Assert.True(x.x >= 5, $"{x.Item1}: {x.x}"));
    }

    private enum Met
    {
        Conflict,
        ConflictOnlyByKnown,
        NothingLoads,
        AllAlready,
        SomeAlready,
        Whole,
        WholeButNotTheCandidate,
        Stopped,
        StoppedAfterAWrite,
        NameTaken,
        PutBack,
        PutBackInVain,
        Missing,
        GoneMeanwhile,
        SameTextMeanwhile,
        InPlace,
        InPlaceFails,
        ShutOut,
    }

    private sealed class AppliedChain
    {
        private static readonly string[] Names = ["A.kimi", "B.kimi"];

        private readonly string folder;
        private readonly string project;
        private readonly Random random;
        private readonly Action<Met> met;
        private readonly Session session;
        private readonly List<(Snapshot State, string?[] Texts)> states = [];

        // What the plain computation has: the texts on the disk, the ones the client last knew ("?" is none), and whether the project loads. No text is null.
        private readonly string?[] disk = ["// A", null];
        private readonly string?[] known = ["?", "?"];
        private bool loads = true;
        private int made; // The state that the client tried last.
        private int texts;

        public AppliedChain(string root, Random random, Action<Met> met)
        {
            (this.folder, this.random, this.met) = (root, random, met);
            Directory.CreateDirectory(root);
            this.project = Path.Combine(root, "App.kimiproj");
            this.session = new(SourceIdentity.FromPath(this.project));
            this.Load(true);
            File.WriteAllText(this.At(0), this.disk[0]);
            this.Show(this.session.Take());
        }

        public void Next()
        {
            switch (this.random.Next(12))
            {
                case 0 or 1 or 2:
                    this.UserWrites(this.random.Next(2), this.UserText());
                    if (this.random.Next(2) == 0)
                    {
                        goto case 3;
                    }

                    break;
                case 3:
                    this.Show(this.session.Take());
                    break;
                case 4:
                    this.Load(!this.loads || this.random.Next(3) != 0);
                    break;
                case <= 7:
                    this.Try();
                    break;
                default:
                    this.Apply();
                    break;
            }

            Assert.Equal(this.disk, Names.Select(x => TextAt(Path.Combine(this.folder, x))));
        }

        private static string? TextAt(string path) => File.Exists(path) ? Encoding.UTF8.GetString(File.ReadAllBytes(path)) : null;

        private string At(int document) => Path.Combine(this.folder, Names[document]);

        private void Load(bool loads)
        {
            this.loads = loads;
            File.WriteAllText(this.project, loads ? $"OutputKind=\"Library\" Targets={{\"{Target}\"}}" : "Targets=");
        }

        // A new text, none, or one that a state has.
        private string? UserText() => this.random.Next(4) switch
        {
            0 => null,
            1 => this.states[this.random.Next(this.states.Count)].Texts[this.random.Next(2)],
            _ => $"{(this.random.Next(2) == 0 ? "\uFEFF" : string.Empty)}// u{++this.texts}{(this.random.Next(2) == 0 ? "\r\n" : string.Empty)}",
        };

        private void UserWrites(int document, string? text)
        {
            // As git does: the old file is deleted, and another one made.
            File.Delete(this.At(document));
            if (text is not null)
            {
                File.WriteAllBytes(this.At(document), Encoding.UTF8.GetBytes(text));
            }

            this.disk[document] = text;
        }

        // An answer about the disk reaches the client. A project that does not load says nothing of its sources.
        private void Show(Snapshot state)
        {
            if (this.loads)
            {
                this.disk.CopyTo(this.known, 0);
                this.Keep(state, this.disk);
            }
        }

        private void Keep(Snapshot state, string?[] texts)
        {
            this.session.Hold(state);
            this.states.Add((state, [.. texts]));
        }

        // Mostly a state that is the disk's; one time in so many, or where there is none, another.
        private (Snapshot State, string?[] Texts) Standing(int others)
        {
            var standing = this.states.FindLastIndex(x => x.Texts.AsSpan().SequenceEqual(this.disk));
            return this.states[standing < 0 || this.random.Next(others) == 0 ? this.random.Next(this.states.Count) : standing];
        }

        private void Try()
        {
            var (from, texts) = this.Standing(4);
            string?[] later = [.. texts];
            List<DocumentEdit> edits = [];
            foreach (var i in this.random.Next(3) switch { 0 => (int[])[0], 1 => [1], _ => [0, 1] })
            {
                var file = SourceIdentity.FromPath(this.At(i));
                var text = $"// a{++this.texts}";
                var (other, otherTexts) = this.states[this.random.Next(this.states.Count)];
                switch (this.random.Next(4))
                {
                    case 0:
                        edits.Add(new DocumentEdit.Restore(file, other));
                        later[i] = otherTexts[i];
                        break;
                    case 1 when texts[i] is not null:
                        edits.Add(new DocumentEdit.Delete(file));
                        later[i] = null;
                        break;
                    default:
                        edits.Add(texts[i] is null ? new DocumentEdit.Create(file, text) : new DocumentEdit.Write(file, text));
                        later[i] = (texts[i] is ['\uFEFF', ..] ? "\uFEFF" : string.Empty) + text;
                        break;
                }
            }

            var (changes, candidate) = this.session.Prepare(from, edits);
            Assert.Empty(changes.Failures);
            this.Keep(candidate!, later);
            this.made = this.states.Count - 1;
        }

        private void Apply()
        {
            var (from, before) = this.Standing(6);
            var (candidate, after) = this.states[this.random.Next(4) == 0 ? this.random.Next(this.states.Count) : this.made];
            int[] touched = [.. new[] { 0, 1 }.Where(i => before[i] != after[i])];

            // At each of the two moves of one document somebody may come: the user writes a document, this one or the other, or the host fails, once.
            var at = this.random.Next(2);
            (bool Comes, bool Fails, int Document, string? Text)[] events = [.. new[] { false, true }.Select(_ =>
                (this.random.Next(2) == 0, this.random.Next(4) == 0, this.random.Next(3) == 0 ? 1 - at : at, this.random.Next(5) == 0 ? after[at] : this.UserText()))];
            var excludes = this.random.Next(3) != 0 && OperatingSystem.IsWindows();
            string?[] start = [.. this.disk];
            var came = new bool[2];
            var done = this.session.Apply(from, candidate, this.Known, Writer, CancellationToken.None);

            // The second computation.
            var computed = new bool[2];
            start.CopyTo(this.disk, 0);
            var decided = touched.ToDictionary(static i => i, Decide);
            Assert.Equal(touched.Select(this.At), done.Documents.Select(static x => x.File.Value));
            var refused = decided.ContainsValue(ApplyDecision.Conflict);
            int[] written = refused ? [] : [.. touched.Where(i => decided[i] == ApplyDecision.Write).OrderBy(i => before[i] is null ? 0 : after[i] is null ? 2 : 1)];
            Assert.Equal(written.Length != 0, done.Begun);
            var results = new Dictionary<int, (WriteOutcome Outcome, bool Simply, string?[] Kept)>();

            // Every file that is replaced or deleted through a handle is held from before the first write to its own end.
            bool ByHandle(int i) => excludes && before[i] is not null;
            bool ShutOut(int i) => written.Contains(i) && ByHandle(i) && !results.ContainsKey(i);
            foreach (var i in written)
            {
                results[i] = ByHandle(i) ? this.WriteByHandle(i, after[i], Comes) : this.Move(i, before[i], after[i], Comes);
                if (results[i].Outcome == WriteOutcome.Written)
                {
                    this.known[i] = after[i];
                }

                if (!results[i].Simply)
                {
                    break;
                }
            }

            // Where nothing was written it is decided again, on what stands then.
            Assert.Equal(results.Count != 0 && results.Values.All(static x => x.Outcome == WriteOutcome.NotWritten) ? touched.Select(Decide) : decided.Values, done.Documents.Select(static x => x.Decision));
            foreach (var (i, told) in touched.Zip(done.Documents))
            {
                Assert.Equal(results.TryGetValue(i, out var result) ? result.Outcome : null, told.Result?.Outcome);
                Assert.Equal(result.Simply, told.Result is { Outcome: WriteOutcome.Written, Problem: WriteProblem.None });
                Assert.Equal(result.Kept ?? [], told.Kept.Select(TextAt));
                Array.ForEach(told.Kept, File.Delete);
            }

            Assert.Equal(this.disk, Names.Select(x => TextAt(Path.Combine(this.folder, x))));
            Assert.Equal(this.loads && this.disk.AsSpan().SequenceEqual(after), done.Standing!.Id == candidate.Id);
            Assert.Equal(1 + this.disk.Count(static x => x is not null), Directory.GetFiles(this.folder).Length);
            this.Count(decided, results, done.Standing.Id == candidate.Id, before);
            if (this.random.Next(4) != 0)
            {
                this.Show(done.Standing);
            }

            ApplyDecision Decide(int i) => !this.loads ? ApplyDecision.Conflict : this.disk[i] == after[i] ? ApplyDecision.Already :
                this.disk[i] == before[i] && this.known[i] == before[i] ? ApplyDecision.Write : ApplyDecision.Conflict;

            DiskWriter Writer(string path, InputState was, InputState next)
            {
                var writer = new DiskWriterTest.MeddledWriter(path, was, next, excludes);
                writer.BeforeAway = () => Come(path, 0);
                writer.BeforeIn = _ => Come(path, 1);
                writer.BeforeResize = _ => Come(path, 1);
                return writer;
            }

            void Come(string path, int move)
            {
                var (comes, fails, document, text) = events[move];
                if (comes && !came[move] && path == this.At(at))
                {
                    came[move] = true;
                    if (fails)
                    {
                        throw new IOException("The host fails.");
                    }

                    try
                    {
                        this.UserWrites(document, text);
                    }
                    catch (IOException)
                    {
                        // Shut out, as the second computation has to say: else the texts on the disk differ from its.
                    }
                }
            }

            // The same on the texts alone; gives whether the host fails.
            bool Comes(int i, int move)
            {
                var (comes, fails, document, text) = events[move];
                if (!comes || computed[move] || i != at)
                {
                    return false;
                }

                computed[move] = true;
                if (!fails && ShutOut(document))
                {
                    this.met(Met.ShutOut);
                }
                else if (!fails)
                {
                    this.disk[document] = text;
                }

                return fails;
            }
        }

        private InputState? Known(SourceIdentity file)
        {
            var text = this.known[Array.IndexOf(Names, Path.GetFileName(file.Value))];
            return text == "?" ? null : text is null ? DiskReader.Absent(file.Value) : new() { Content = SourceContent.FromBytes(Encoding.UTF8.GetBytes(text)) };
        }

        // One document through its handle: nobody comes between, and where the host fails once the old text stands.
        private (WriteOutcome Outcome, bool Simply, string?[] Kept) WriteByHandle(int i, string? after, Func<int, int, bool> comes)
        {
            if (comes(i, after is null ? 0 : 1))
            {
                this.met(Met.InPlaceFails);
                return (WriteOutcome.NotWritten, false, []);
            }

            this.met(Met.InPlace);
            this.disk[i] = after;
            return (WriteOutcome.Written, true, []);
        }

        // One document by moves, by the sentences of the design: away, compared, in, and back where that fails; nothing is overwritten, and an old text is thrown away only
        // for the new one.
        private (WriteOutcome Outcome, bool Simply, string?[] Kept) Move(int i, string? before, string? after, Func<int, int, bool> comes)
        {
            string? taken = null;
            if (before is not null)
            {
                if (comes(i, 0))
                {
                    return (WriteOutcome.NotWritten, false, []);
                }

                if (this.disk[i] is null)
                {
                    this.met(Met.GoneMeanwhile);
                    return (WriteOutcome.NotWritten, false, []);
                }

                (taken, this.disk[i]) = (this.disk[i], null);
                if (taken == before && after is null)
                {
                    return (WriteOutcome.Written, true, []);
                }
            }

            var equal = taken == before;
            var failed = comes(i, 1);
            var same = after is not null && this.disk[i] == after;
            if (this.disk[i] is not null)
            {
                this.met(same ? Met.SameTextMeanwhile : equal ? Met.NameTaken : Met.PutBackInVain);
                return (same ? WriteOutcome.Written : WriteOutcome.NotWritten, false, taken is null || (equal && same) ? [] : [taken]);
            }

            if (!failed)
            {
                this.disk[i] = equal ? after : taken;
                if (!equal)
                {
                    this.met(Met.PutBack);
                }

                return (this.disk[i] == after ? WriteOutcome.Written : WriteOutcome.NotWritten, equal, []);
            }

            if (!equal)
            {
                this.met(Met.Missing);
                return (WriteOutcome.Missing, false, after is null ? [taken] : [taken, after]);
            }

            this.disk[i] = taken; // The host failed once.
            return (WriteOutcome.NotWritten, false, []);
        }

        private void Count(Dictionary<int, ApplyDecision> decided, Dictionary<int, (WriteOutcome Outcome, bool Simply, string?[] Kept)> results, bool same, string?[] before)
        {
            if (decided.ContainsValue(ApplyDecision.Conflict))
            {
                this.met(!this.loads ? Met.NothingLoads : decided.All(x => x.Value != ApplyDecision.Conflict || this.disk[x.Key] == before[x.Key]) ? Met.ConflictOnlyByKnown : Met.Conflict);
            }
            else if (results.Count == 0)
            {
                if (decided.Count != 0)
                {
                    this.met(Met.AllAlready);
                }
            }
            else if (results.Values.All(static x => x.Simply))
            {
                this.met(same ? decided.ContainsValue(ApplyDecision.Already) ? Met.SomeAlready : Met.Whole : Met.WholeButNotTheCandidate);
            }
            else
            {
                this.met(results.Count == 1 ? Met.Stopped : Met.StoppedAfterAWrite);
            }
        }
    }
}
