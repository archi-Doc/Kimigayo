// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Checking;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// SPEC 23.5: the documents that differ between two states are brought to the disk (Session.Apply): which are written, which are not, and what is told of each.
public sealed partial class SnapshotTest
{
    private const string Twofold = "\uFEFF// one\r\n// two\r\n";

    private string Folder => Path.Combine(this.directory, "App");

    // Every document has the candidate's bytes afterwards, mark and line ends included; the same request again writes nothing.
    [Fact]
    public void TheDiskBecomesTheCandidate()
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        List<string> order = [];
        var done = session.Apply(from, candidate, from.StateOf, Recorded(order), TestContext.Current.CancellationToken);
        Assert.True(done.Begun);
        Assert.Same(candidate, done.Standing);
        Assert.Equal("gone.kimi Written, late.kimi Written, main.kimi Written, sub/t.kimi Written", this.Told(done));
        Assert.Equal(["late.kimi", "t.kimi", "main.kimi", "gone.kimi"], order);
        Assert.Equal("late.kimi=// late, main.kimi=\uFEFF// one\r\n// 2\r\n, other.kimi=// other, sub/t.kimi=// t", this.Sources());

        var again = session.Apply(from, candidate, _ => null, static (_, _, _) => throw new InvalidOperationException(), TestContext.Current.CancellationToken);
        Assert.False(again.Begun);
        Assert.Same(candidate, again.Standing);
        Assert.Equal("gone.kimi Already, late.kimi Already, main.kimi Already, sub/t.kimi Already", this.Told(again));
    }

    // One document that stands otherwise than both states, or otherwise than the client knew it, or of which a state says nothing: none is written.
    [Theory]
    [InlineData("another text", "gone.kimi Write, late.kimi Write, main.kimi Conflict, sub/t.kimi Write")]
    [InlineData("deleted", "gone.kimi Write, late.kimi Write, main.kimi Conflict, sub/t.kimi Write")]
    [InlineData("made", "gone.kimi Write, late.kimi Conflict, main.kimi Write, sub/t.kimi Write")]
    [InlineData("the client knew another", "gone.kimi Write, late.kimi Write, main.kimi Conflict, sub/t.kimi Write")]
    [InlineData("the client knew another absence", "gone.kimi Write, late.kimi Conflict, main.kimi Write, sub/t.kimi Write")]
    [InlineData("the client knew nothing", "gone.kimi Write, late.kimi Write, main.kimi Conflict, sub/t.kimi Write")]
    [InlineData("the candidate's text and another one", "gone.kimi Conflict, late.kimi Already, main.kimi Write, sub/t.kimi Write")]
    [InlineData("the project does not load", "gone.kimi Conflict, late.kimi Conflict, main.kimi Conflict, sub/t.kimi Conflict")]
    [InlineData("a folder", "gone.kimi Write, late.kimi Write, main.kimi Conflict, sub/t.kimi Write")]
    public void OneConflictKeepsAllFromBeingWritten(string change, string told)
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        Func<SourceIdentity, InputState?> known = from.StateOf;
        switch (change)
        {
            case "another text":
                this.Write("App/main.kimi", "// user");
                break;
            case "deleted" or "a folder":
                File.Delete(this.In("main.kimi").Value);
                if (change == "a folder")
                {
                    Directory.CreateDirectory(this.In("main.kimi").Value);
                }

                break;
            case "made":
                this.Write("App/late.kimi", string.Empty);
                break;
            case "the client knew another":
                known = x => (x == this.In("main.kimi") ? candidate : from).StateOf(x);
                break;
            case "the client knew another absence":
                known = x => x == this.In("late.kimi") ? new() { Content = SourceContent.FromText(string.Empty, false) } : from.StateOf(x);
                break;
            case "the client knew nothing":
                known = x => x == this.In("main.kimi") ? null : from.StateOf(x);
                break;
            case "the candidate's text and another one":
                this.Write("App/late.kimi", "// late");
                this.Write("App/gone.kimi", "// user");
                break;
            default:
                this.Write("App/App.kimiproj", "Targets=");
                break;
        }

        var sources = this.Sources();
        var refused = session.Apply(from, candidate, known, null, TestContext.Current.CancellationToken);
        Assert.False(refused.Begun);
        Assert.Equal(told, this.Told(refused));
        Assert.Equal(sources, this.Sources());
        Assert.Same(session.Take(), refused.Standing);
    }

    // A state that does not speak of a document, the first or the candidate: a conflict, unless the document has the candidate's text already.
    [Theory]
    [InlineData(true, "late.kimi Conflict, main.kimi Conflict, other.kimi Already, sub/t.kimi Conflict")]
    [InlineData(false, "gone.kimi Conflict, main.kimi Conflict, other.kimi Conflict, sub/t.kimi Conflict")]
    public void AStateThatDoesNotSpeakOfADocumentIsNoConsent(bool first, string told)
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        this.Write("App/App.kimiproj", "Targets=");
        var silent = session.Take();
        var plan = first ? ApplyPlan.Decide(silent, candidate, from.StateOf, from.StateOf) : ApplyPlan.Decide(from, silent, from.StateOf, from.StateOf);
        Assert.Equal(told, string.Join(", ", plan.Documents.Where(static x => x.File.Value.EndsWith(".kimi", StringComparison.Ordinal)).Select(x =>
            $"{Path.GetRelativePath(this.Folder, x.File.Value).Replace('\\', '/')} {x.Decision}")));
    }

    // What could not be read is the same as nothing, also where it fails the same way again: in the first state, which needs a new base, and now.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatCannotBeReadIsAConflict(bool first)
    {
        var (session, state) = this.Applied();
        FileStream? held = Hold();
        var unread = session.Take();
        Assert.False(unread.StateOf(this.In("main.kimi"))!.Established);

        // A file that no edit touches may be unreadable in both.
        var elsewhere = this.Made(session, unread, new DocumentEdit.Write(this.In("other.kimi"), "// 2"));
        Assert.Equal("other.kimi Written", this.Told(session.Apply(unread, elsewhere, unread.StateOf, null, TestContext.Current.CancellationToken)));

        var from = first ? session.Take() : state;
        var candidate = this.Made(session, from, new DocumentEdit.Write(this.In("main.kimi"), "// 2"));
        for (var i = 0; i < 2; i++)
        {
            var refused = session.Apply(from, candidate, from.StateOf, null, TestContext.Current.CancellationToken);
            Assert.Equal(i == 1 && !first ? "main.kimi Written" : "main.kimi Conflict", this.Told(refused));
            held?.Dispose();
            held = null;
        }

        FileStream Hold() => new(this.In("main.kimi").Value, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    // What may be written is asked of the project as it stands now.
    [Theory]
    [InlineData("a link", nameof(EditReason.BehindALink))]
    [InlineData("a dependency's file", nameof(EditReason.DependencyFile))]
    [InlineData("a lone surrogate", nameof(EditReason.SplitCharacter))]
    public void WhatMayNoLongerBeEditedIsRefused(string change, string reason)
    {
        var (session, from) = this.Applied();
        this.Write("App/sub/t.kimi", "// t1");
        from = session.Take();
        var candidate = this.Made(session, from, new DocumentEdit.Write(this.In("other.kimi"), "// 2"), new DocumentEdit.Write(this.In("sub/t.kimi"), "// t2"));
        switch (change)
        {
            case "a link":
                Directory.Move(Path.Combine(this.Folder, "sub"), Path.Combine(this.directory, "Else"));
                TestInputs.Link(Path.Combine(this.Folder, "sub"), Path.Combine(this.directory, "Else"));
                break;
            case "a dependency's file":
                this.Write("App/sub/Sub.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\"}} {LibIdentity}");
                this.Write("App/App.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\"}} Dependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"sub/Sub.kimiproj\"}}}}");
                break;
            default:
                var states = candidate;
                candidate = Close(this.In("App.kimiproj").Value, x => x == InputKey.File(this.In("sub/t.kimi")) ? new() { Content = SourceContent.FromText("// \uD800", false) } : states.Read(x));
                break;
        }

        var sources = this.Sources();
        var refused = session.Apply(from, candidate, from.StateOf, null, TestContext.Current.CancellationToken);
        Assert.False(refused.Begun);
        Assert.Equal($"other.kimi Write, sub/t.kimi {reason}", this.Told(refused));
        Assert.Equal(sources, this.Sources());
        if (change == "a link")
        {
            Directory.Delete(Path.Combine(this.Folder, "sub"));
        }
    }

    // Before the first document is written every one is prepared and compared on the disk once more. What is met there is told with what stands now, of every document: the
    // user has changed the one that is to be deleted, too, which was prepared but not compared any more.
    [Theory]
    [InlineData("changed", "gone.kimi Conflict, late.kimi Write, main.kimi Conflict Changed, t.kimi Write")]
    [InlineData("read-only", "gone.kimi Write, late.kimi Write, main.kimi Write ReadOnly, t.kimi Write")]
    [InlineData("in use", "gone.kimi Write, late.kimi Write, main.kimi Conflict InUse, t.kimi Write")]
    [InlineData("a folder takes the new name", "gone.kimi Write, late.kimi Write Failed, main.kimi Write, t.kimi Write")]
    public void WhatIsMetBeforeTheFirstWriteKeepsAllFromBeingWritten(string change, string told)
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        FileStream? held = null;
        var path = this.In(change.StartsWith("a folder", StringComparison.Ordinal) ? "late.kimi" : "main.kimi").Value;
        var written = false;
        try
        {
            var refused = session.Apply(from, candidate, from.StateOf, Writer, TestContext.Current.CancellationToken);
            Assert.False(refused.Begun);
            Assert.Equal(told, string.Join(", ", refused.Documents.Select(static x => $"{Path.GetFileName(x.File.Value)} {x.Decision} {x.Result?.Problem}".TrimEnd())));
            Assert.All(refused.Documents, static x => Assert.Empty(x.Kept));
            Assert.Same(session.Take(), refused.Standing);
        }
        finally
        {
            held?.Dispose();
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        Assert.Equal(change == "changed" ? "gone.kimi=// user, main.kimi=// user, other.kimi=// other" : $"gone.kimi=// gone, main.kimi={Twofold}, other.kimi=// other", this.Sources());

        // The writers are made after the state was read.
        DiskWriter Writer(string file, InputState before, InputState after)
        {
            if (!written)
            {
                written = true;
                switch (change)
                {
                    case "changed":
                        File.WriteAllText(path, "// user");
                        File.WriteAllText(this.In("gone.kimi").Value, "// user");
                        break;
                    case "read-only":
                        File.SetAttributes(path, FileAttributes.ReadOnly);
                        Assert.SkipUnless(new FileInfo(path).IsReadOnly, "This user may write everything.");
                        break;
                    case "in use":
                        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' sharing.");
                        held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                        break;
                    default:
                        Directory.CreateDirectory(path);
                        break;
                }
            }

            return new DiskWriter(file, before, after);
        }
    }

    // A document that is not simply written ends it: the deletion of the old place does not follow where the new one failed. What was written stays and is told.
    [Theory]
    [InlineData("late.kimi", "gone.kimi Write, late.kimi NotWritten, main.kimi Write, sub/t.kimi Write")]
    [InlineData("t.kimi", "gone.kimi Write, late.kimi Written, main.kimi Write, sub/t.kimi NotWritten")]
    [InlineData("main.kimi", "gone.kimi Write, late.kimi Written, main.kimi NotWritten, sub/t.kimi Written")]
    [InlineData("gone.kimi", "gone.kimi NotWritten, late.kimi Written, main.kimi Written, sub/t.kimi Written")]
    public void AFailureEndsIt(string file, string told)
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        using var cancelled = new CancellationTokenSource();
        var failed = false;
        var stopped = session.Apply(from, candidate, from.StateOf, Writer, cancelled.Token);
        Assert.True(stopped.Begun);
        Assert.Equal(told, this.Told(stopped));
        Assert.All(stopped.Documents, static x => Assert.Empty(x.Kept));
        Assert.DoesNotContain(".tmp", string.Concat(Directory.GetFiles(this.Folder, "*", SearchOption.AllDirectories)), StringComparison.Ordinal);

        // The rest is written by the same request, by one who knows what was written.
        var rest = session.Apply(from, candidate, x => stopped.Standing!.StateOf(x), null, TestContext.Current.CancellationToken);
        Assert.Same(candidate, rest.Standing);
        Assert.All(stopped.Documents.Zip(rest.Documents), static x => Assert.Equal(x.First.Result?.Outcome == WriteOutcome.Written, x.Second.Decision == ApplyDecision.Already));

        DiskWriter Writer(string path, InputState before, InputState after)
        {
            var writer = new DiskWriterTest.MeddledWriter(path, before, after, OperatingSystem.IsWindows());
            writer.BeforeAway = Come;
            writer.BeforeIn = _ => Come();
            writer.BeforeResize = _ => Come();
            return writer;

            void Come()
            {
                // From the first write on nobody asks whether it is cancelled.
                cancelled.Cancel();
                if (Path.GetFileName(path) == file && !failed)
                {
                    failed = true;
                    throw new IOException("The host fails.");
                }
            }
        }
    }

    // A fault of ours between two documents is told like one of the host's, and nothing that was written is lost with it.
    [Fact]
    public void WhatNobodyExpectedEndsItToo()
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        var begun = false;
        var stopped = session.Apply(from, candidate, from.StateOf, Writer, TestContext.Current.CancellationToken);
        Assert.Equal("gone.kimi Write, late.kimi Written, main.kimi NotKnown, sub/t.kimi Written", this.Told(stopped));
        var failed = Assert.Single(stopped.Documents, static x => x.Result?.Outcome == WriteOutcome.NotKnown);
        Assert.IsType<InvalidOperationException>(failed.Result!.Failure);
        Assert.Single(failed.Kept);
        Assert.NotNull(stopped.Standing);

        DiskWriter Writer(string path, InputState before, InputState after) => new DiskWriterTest.MeddledWriter(path, before, after, OperatingSystem.IsWindows())
        {
            BeforeIn = _ => begun = true,
            Asked = () => _ = begun && Path.GetFileName(path) == "main.kimi" ? throw new InvalidOperationException() : false,
        };
    }

    // Cancelled before the first write, while the first or the last document is prepared or the last one is held: nothing is written, and no file of ours is left.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void ACancelledApplyWritesNothing(int step)
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        using var cancelled = new CancellationTokenSource();
        var steps = 0;
        if (step == 0)
        {
            cancelled.Cancel();
        }

        var sources = this.Sources();
        Assert.Throws<OperationCanceledException>(() => session.Apply(from, candidate, from.StateOf, (path, before, after) => new CountedWriter(path, before, after, x => Count(Path.GetFileName(path), x)), cancelled.Token));
        Assert.Equal(Math.Min(step, 4), steps);
        Assert.Equal(sources, this.Sources());
        Assert.Equal(4, Directory.GetFiles(this.Folder).Length);

        // A writer is asked which way it goes first when it is prepared, one that deletes twice; then when it is held.
        void Count(string file, int asked)
        {
            steps += asked == 1 ? 1 : 0;
            if ((asked == 1 && steps == step) || (step == 5 && file == "gone.kimi" && asked == 3))
            {
                cancelled.Cancel();
            }
        }
    }

    // Where the folder spells the document in another case it is written under that name, and the folder is not the candidate.
    [Fact]
    public void ADocumentKeepsTheNameThatTheDiskHas()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Names of two cases are one on Windows.");
        var (session, from) = this.Applied();
        var candidate = this.Made(session, from, new DocumentEdit.Write(this.In("other.kimi"), "// 2"));
        File.Move(this.In("other.kimi").Value, this.In("Other.kimi").Value);
        var done = session.Apply(from, candidate, from.StateOf, null, TestContext.Current.CancellationToken);
        Assert.Equal("Other.kimi Written", this.Told(done));
        Assert.Equal($"gone.kimi=// gone, main.kimi={Twofold}, Other.kimi=// 2", this.Sources());
        Assert.NotEqual(candidate.Id, done.Standing!.Id);
        Assert.Empty(done.Standing.ChangedSince(candidate.States));
    }

    // Another document that changed meanwhile does not refuse it; the state read afterwards says so.
    [Fact]
    public void AnotherDocumentMayChangeMeanwhile()
    {
        var (session, from) = this.Applied();
        var candidate = this.Candidate(session, from);
        this.Write("App/other.kimi", "// user");
        var done = session.Apply(from, candidate, from.StateOf, null, TestContext.Current.CancellationToken);
        Assert.All(done.Documents, static x => Assert.Equal(new(WriteOutcome.Written), x.Result));
        Assert.NotEqual(candidate.Id, done.Standing!.Id);
        Assert.Equal([(this.In("other.kimi").Value, true, true)], done.Standing.ChangedSince(candidate.States));
    }

    private static Func<string, InputState, InputState, DiskWriter> Recorded(List<string> order) => (path, before, after) =>
    {
        var writer = new DiskWriterTest.MeddledWriter(path, before, after, OperatingSystem.IsWindows());
        writer.BeforeAway = Add;
        writer.BeforeIn = _ => Add();
        writer.BeforeResize = _ => Add();
        return writer;

        void Add()
        {
            if (!order.Contains(Path.GetFileName(path)))
            {
                order.Add(Path.GetFileName(path));
            }
        }
    };

    // main.kimi with a mark and CRLF, one that will go, one that nobody touches; and a test source whose folder is not there.
    private (Session Session, Snapshot State) Applied()
    {
        this.WriteProject("App", "TestSources={\"sub/t.kimi\"}", ("main.kimi", Twofold), ("gone.kimi", "// gone"), ("other.kimi", "// other"));
        var session = new Session(this.In("App.kimiproj"));
        var state = session.Take();
        session.Hold(state);
        return (session, state);
    }

    private Snapshot Candidate(Session session, Snapshot from) => this.Made(
        session,
        from,
        new DocumentEdit.Replace(this.In("main.kimi"), "two", "2"),
        new DocumentEdit.Delete(this.In("gone.kimi")),
        new DocumentEdit.Create(this.In("late.kimi"), "// late"),
        new DocumentEdit.Create(this.In("sub/t.kimi"), "// t"));

    private Snapshot Made(Session session, Snapshot from, params DocumentEdit[] edits)
    {
        var (changes, candidate) = session.Prepare(from, edits);
        Assert.Empty(changes.Failures);
        session.Hold(candidate!);
        return candidate!;
    }

    private string Told(Application done) => string.Join(", ", done.Documents.Select(x =>
        $"{Path.GetRelativePath(this.Folder, x.File.Value).Replace('\\', '/')} {x.Refused?.ToString() ?? x.Result?.Outcome.ToString() ?? x.Decision.ToString()}"));

    // Every source below the project's folder with its bytes, and whatever else is there but the project file.
    private string Sources()
    {
        return string.Join(", ", Directory.GetFiles(this.Folder, "*", SearchOption.AllDirectories).Where(static x => !x.EndsWith("proj", StringComparison.Ordinal))
            .Select(x => $"{Path.GetRelativePath(this.Folder, x).Replace('\\', '/')}={Encoding.UTF8.GetString(File.ReadAllBytes(x))}").Order(StringComparer.OrdinalIgnoreCase));
    }

    private sealed class CountedWriter(string path, InputState before, InputState after, Action<int> ask) : DiskWriter(path, before, after)
    {
        private int asked;

        protected override bool Excludes
        {
            get
            {
                ask(++this.asked);
                return base.Excludes;
            }
        }

        protected override void MoveAway() => throw new InvalidOperationException("It was cancelled.");

        protected override void MoveIn(string file) => throw new InvalidOperationException("It was cancelled.");

        protected override void Resize(FileStream file, long length) => throw new InvalidOperationException("It was cancelled.");
    }
}
