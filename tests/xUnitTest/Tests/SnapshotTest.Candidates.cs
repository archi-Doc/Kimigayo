// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.5: a candidate is checked as the disk would be.
public sealed partial class SnapshotTest
{
    // Chains of edits, each on the candidate before it or on an earlier one, in memory; beside them a plain computation of the bytes writes the same into the
    // project's folder. After each step a new session on the disk has the candidate's identity and gives its results with every word and path, and so does
    // `kimi check --Format json` for the Product. The sources: the Product's, one of the tests in the folder and one below it, each there or not, with marks and all
    // kinds of line ends, one of no UTF-8 and one that cannot be read until it is replaced. And settled design 6.7: whatever lies between two states, the difference of
    // them makes the one from the other.
    [Fact]
    public void ACandidateIsCheckedAsTheDiskWouldBe()
    {
        var steps = new int[Enum.GetValues<Step>().Length];
        Parallel.For(0, 100, new() { MaxDegreeOfParallelism = 4 }, seed =>
        {
            using var chain = new Chain(Path.Combine(this.directory, "chain" + seed), new(seed));
            for (var i = 0; i < 7; i++)
            {
                foreach (var step in chain.Next())
                {
                    Interlocked.Increment(ref steps[(int)step]);
                }
            }
        });

        Assert.All(steps, static x => Assert.InRange(x, 40, int.MaxValue));
        Assert.Equal(4 * 700, steps[(int)Step.Diff] + steps[(int)Step.DiffToUnread]);
    }

    private enum Step
    {
        Replace,
        ReplaceTwice,
        Write,
        WriteUnread,
        Create,
        Delete,
        DeleteTestSource,
        Restore,
        RestoreAbsent,
        Refused,
        Diff,
        DiffToUnread,
    }

    private sealed class Chain : IDisposable
    {
        private const string Unread = "held.kimi";
        private static readonly string[] Files = ["main.kimi", "more.kimi", "late.kimi", "t.kimi", "sub/u.kimi", "sub/v.kimi", Unread];
        private static readonly string[] Texts =
        [
            "public group G~\n    public func one() -> i32 => 1\n    public func two() -> i32 => 2\n",
            "public func f~() -> i32 => none\n// 日本 😀\n",
            "#Test\nfunc works~()\n    $expect(true)\n    $expect(1 + 1 == 2)\n",
            "func g~()\n    let s = \"😀\"\n    let t = s\n    _ = t@move\n",
            "func h~() -> i32 => 3 +",
            string.Empty,
        ];

        // The bytes of the file that cannot be read, told from any others by the object.
        private static readonly byte[] Held = [1];

        private static readonly string[] Snippets = ["3", "none", "\n", " // 語\r\n", string.Empty, "true", "x\ry", "\"😀\""];

        private readonly Random random;
        private readonly string folder;
        private readonly Session session;
        private readonly List<(Snapshot State, Dictionary<string, byte[]?> Bytes)> states = [];
        private FileStream? held;
        private int names;

        public Chain(string root, Random random)
        {
            this.random = random;
            this.folder = Path.Combine(root, "App");
            Directory.CreateDirectory(Path.Combine(this.folder, "sub"));
            File.WriteAllText(Path.Combine(this.folder, "App.kimiproj"), $"OutputKind=\"Library\" Targets={{\"{Target}\"}} TestSources={{\"t.kimi\" \"sub/u.kimi\" \"sub/v.kimi\"}}");
            var first = new Dictionary<string, byte[]?>();
            foreach (var file in Files)
            {
                first[file] = file == Unread ? Held : file is "late.kimi" or "sub/v.kimi" ? null : random.Next(6) == 0 ? [.. "// "u8, 0x83, 0x65, 13, 10] : this.Text();
            }

            this.Write(new(), first);
            this.session = new(SourceIdentity.FromPath(Path.Combine(this.folder, "App.kimiproj")));
            var state = this.session.Take();
            Assert.False(state.StateOf(this.At(Unread))!.Established);
            this.session.Hold(state);
            this.states.Add((state, first));
        }

        public void Dispose() => this.held?.Dispose();

        public List<Step> Next()
        {
            // Mostly the last state is edited, now and then an earlier one, whose files are then written back.
            var (state, bytes) = this.random.Next(4) == 0 ? this.states[this.random.Next(this.states.Count)] : this.states[^1];
            var later = new Dictionary<string, byte[]?>(bytes);
            var steps = new List<Step>();
            var edits = new List<DocumentEdit>();
            foreach (var file in Files.OrderBy(_ => this.random.Next()).Take(this.random.Next(1, 4)))
            {
                steps.AddRange(this.Edit(file, state, later, edits));
            }

            if (this.random.Next(5) == 0)
            {
                // One edit that fails leaves nothing of the others.
                var kept = this.session.Prepare(state, [.. edits, new DocumentEdit.Create(this.At("App.kimiproj"), string.Empty)]);
                Assert.Null(kept.Candidate);
                Assert.Equal(edits.Count + 1, Assert.Single(kept.Changes.Failures).Edit);
                steps.Add(Step.Refused);
            }

            var (changes, candidate) = this.session.Prepare(state, edits);
            Assert.Empty(changes.Failures);
            this.Write(this.states[^1].Bytes, later);
            this.session.Hold(candidate!);
            this.states.Add((candidate!, later));
            this.Compare(candidate!);
            foreach (var (from, to) in new[] { (this.states[0].State, candidate!), (this.Any(), candidate!), (candidate!, this.Any()), (this.Any(), this.Any()) })
            {
                steps.Add(this.Diff(from, to));
            }

            return steps;
        }

        private static string Ends(string text, string end) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", end, StringComparison.Ordinal);

        private static string End(string text) => text.IndexOfAny(['\r', '\n']) is >= 0 and var i ? text[i] == '\n' ? "\n" : i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\r" : "\n";

        private static bool Marked(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..];

        private static byte[] Encoded(string text, bool marked) => [.. marked ? [0xEF, 0xBB, 0xBF] : Array.Empty<byte>(), .. Encoding.UTF8.GetBytes(text)];

        private static string? Decoded(byte[] bytes) => bytes.AsSpan().IndexOf((byte)0x83) == 3 && bytes[4] == 0x65 ? null : Encoding.UTF8.GetString(Marked(bytes) ? bytes[3..] : bytes);

        private void Compare(Snapshot candidate)
        {
            var disk = new Session(candidate.Input);
            var taken = disk.Take();
            Assert.Equal(taken.Id, candidate.Id);
            Assert.True(taken.States.Keys.ToHashSet().SetEquals(candidate.States.Keys) && taken.Gives(candidate.States!));
            Assert.Same(candidate, this.session.Take()); // The disk's state is the candidate that is held.
            var expected = disk.CheckUnits(taken, Target, null, false, TestContext.Current.CancellationToken);
            var actual = this.session.CheckUnits(candidate, Target, null, false, TestContext.Current.CancellationToken);
            Assert.Equal(Json(expected.Document), Json(actual.Document));
            Assert.Equal((expected.Tests, expected.ReadsDebug), (actual.Tests, actual.ReadsDebug));
            Assert.Equal(2, actual.Document.Units.Length);
            var command = CheckJsonOutput.Create(new() { Target = Target }, [candidate.Input.Value], DiskReader.Read, TestContext.Current.CancellationToken);
            Assert.Equal(Json(command), Json(CheckDocument.Create([actual.Document.Units[0]])));

            static string Json(CheckDocument document) => JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument);
        }

        private Snapshot Any() => this.states[this.random.Next(this.states.Count)].State;

        // The later state by the difference from the earlier one; another session, which holds nothing, makes it anew. Edits that are found in two texts make the one
        // from the other. Where the later state could not read the file, which the earlier one has, there is no difference.
        private Step Diff(Snapshot from, Snapshot to)
        {
            var other = new Session(from.Input);
            var changes = other.Diff(from, to);
            if (!to.StateOf(this.At(Unread))!.Established && from.StateOf(this.At(Unread))!.Established)
            {
                Assert.Empty(changes.Changes);
                Assert.Equal((EditReason.NotReadThere, this.At(Unread)), (Assert.Single(changes.Failures).Reason, changes.Failures[0].File));
                return Step.DiffToUnread;
            }

            Assert.Empty(changes.Failures);
            Assert.All(changes.Changes, static x => Assert.Equal(x.Edits is not null, PathChange.TextOf(x.Before.Content) is not null && PathChange.TextOf(x.After.Content) is not null));
            Assert.All(changes.Changes.Where(static x => x.Edits is not null), static x => Assert.Equal(PathChange.TextOf(x.After.Content)!.SourceText, TextEdits.Apply(PathChange.TextOf(x.Before.Content)!.SourceText, x.Edits!)));
            var (made, candidate) = other.Prepare(from, [.. changes.Changes.Select(static x => new DocumentEdit.Put(x))]);
            Assert.Empty(made.Failures);
            Assert.Equal(to.Id, candidate!.Id);
            Assert.True(to.Gives(candidate.States!));
            return Step.Diff;
        }

        // One document's edits, with what they make of its bytes by a second, plain computation.
        private Step[] Edit(string file, Snapshot state, Dictionary<string, byte[]?> later, List<DocumentEdit> edits)
        {
            var (at, before) = (this.At(file), later[file]);
            var unread = state.StateOf(at)!.Established == false;
            var other = this.states[this.random.Next(this.states.Count)];
            var known = other.State.StateOf(at)!.Established;
            var written = Encoding.UTF8.GetString(this.Text());
            var text = before is null || unread ? null : Decoded(before);
            switch (this.random.Next(8))
            {
                case 0 when before is not null && !unread:
                    edits.Add(new DocumentEdit.Delete(at));
                    later[file] = null;
                    return [file.Contains('u') || file == "t.kimi" ? Step.DeleteTestSource : Step.Delete];
                case 1 or 2 when known:
                    edits.Add(new DocumentEdit.Restore(at, other.State));
                    later[file] = other.Bytes[file];
                    return [other.Bytes[file] is null ? Step.RestoreAbsent : Step.Restore];
                case <= 5 when text is not null && this.Quote(text) is var (first, quotation):
                    var (given, end) = (Snippets[this.random.Next(Snippets.Length)], End(text));
                    edits.Add(new DocumentEdit.Replace(at, Ends(quotation, this.random.Next(2) == 0 ? "\n" : "\r\n"), given));
                    var edited = text[..first] + Ends(given, end) + text[(first + quotation.Length)..];
                    var twice = false;
                    if (this.Quote(text) is var (second, more) && second >= first + quotation.Length)
                    {
                        edits.Insert(edits.Count - 1, new DocumentEdit.Replace(at, more, "9"));
                        edited = text[..first] + Ends(given, end) + text[(first + quotation.Length)..second] + "9" + text[(second + more.Length)..];
                        twice = true;
                    }

                    later[file] = Encoded(edited, Marked(before!));
                    return [twice ? Step.ReplaceTwice : Step.Replace];
                case var _ when before is null:
                    edits.Add(new DocumentEdit.Create(at, written));
                    later[file] = Encoding.UTF8.GetBytes(written);
                    return [Step.Create];
                default:
                    edits.Add(new DocumentEdit.Write(at, written));
                    later[file] = unread ? Encoding.UTF8.GetBytes(written) : Encoded(text is null ? written.TrimStart('\uFEFF') : Ends(written.TrimStart('\uFEFF'), End(text)), Marked(before));
                    return [unread ? Step.WriteUnread : Step.Write];
            }
        }

        // A part of a text that is there once: it grows until it is. No part begins or ends inside a CRLF or a character.
        private (int Start, string Quotation)? Quote(string text)
        {
            int[] borders = [.. Enumerable.Range(0, text.Length + 1).Where(x => x == 0 || x == text.Length || !((text[x - 1] == '\r' && text[x] == '\n') || char.IsLowSurrogate(text[x])))];
            var start = this.random.Next(borders.Length);
            var plain = Ends(text, "\n");
            for (var end = Math.Min(start + this.random.Next(1, 9), borders.Length - 1); start < end; end++)
            {
                var part = text[borders[start]..borders[end]];
                var sought = Ends(part, "\n");
                if (Enumerable.Range(0, plain.Length).Count(x => plain.AsSpan(x).StartsWith(sought, StringComparison.Ordinal)) == 1)
                {
                    return (borders[start], part);
                }

                if (end == borders.Length - 1)
                {
                    break;
                }
            }

            return null;
        }

        private byte[] Text()
        {
            var text = Texts[this.random.Next(Texts.Length)].Replace("~", (++this.names).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            text = this.random.Next(4) switch { 0 => Ends(text, "\r\n"), 1 => Ends(text, "\r"), 2 => string.Concat(text.Split('\n').Select(x => x + (this.random.Next(2) == 0 ? "\r\n" : "\n"))), _ => text };
            return Encoded(text, this.random.Next(4) == 0);
        }

        private SourceIdentity At(string file) => SourceIdentity.FromPath(Path.Combine(this.folder, file));

        private void Write(Dictionary<string, byte[]?> before, Dictionary<string, byte[]?> after)
        {
            foreach (var (file, bytes) in after)
            {
                var path = Path.Combine(this.folder, file);
                if (file == Unread)
                {
                    // It is held as long as no edit has replaced it.
                    this.held?.Dispose();
                    this.held = null;
                }

                if (bytes is null)
                {
                    File.Delete(path);
                }
                else if (!before.TryGetValue(file, out var old) || old is null || !old.AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(path, bytes);
                }

                if (ReferenceEquals(bytes, Held))
                {
                    this.held = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
                }
            }
        }
    }
}
