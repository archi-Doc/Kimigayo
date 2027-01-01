// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// Settled design 6.4, 6.7: an apply as a value, and what the client's tools remember of it. How the documents are written stands in SnapshotTest.Apply and DiskWriterTest.
public sealed partial class McpApplyTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-apply-" + Guid.NewGuid().ToString("N"));
    private readonly ClientStates client;
    private readonly TryTool tries;
    private readonly ApplyTool applies;

    public McpApplyTest()
    {
        this.client = new(Directory.CreateDirectory(this.directory).FullName);
        (this.tries, this.applies) = (new(this.client), new(this.client));
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
        this.Write("A.kimi", "// A0");
        this.Write("B.kimi", "// B0");
    }

    public void Dispose() => Directory.Delete(this.directory, true);

    // Once it is sent, an answer is remembered: the number, the state shown as the disk's, and the order of what is kept. What was written is recorded before.
    [Fact]
    public void WhatIsWrittenIsRecordedAndWhatIsSentIsRemembered()
    {
        var s0 = this.Take();
        var s3 = this.Edit(this.Edit(s0, ("A.kimi", "// A1")), ("C.kimi", "// C"), ("B.kimi", null));
        var ready = this.Ready(s3);
        Assert.Equal((this.directory.Replace('\\', '/') + "/App.kimiproj", s0, s3, 3), (ready.Request!.Project, ready.Request.From, ready.Request.Candidate, ready.Request.Answer));
        Assert.Equal(["A.kimi", "C.kimi"], ready.Request.Documents.Write);
        Assert.Equal(["B.kimi"], ready.Request.Documents.Delete);

        var call = this.applies.Apply(ready.Request, null, CancellationToken.None);
        Assert.Equal("A.kimi Written, B.kimi Written, C.kimi Written", Told(call));
        Assert.Equal("A.kimi=// A1, C.kimi=// C", this.Sources());
        var project = call.Candidate.Project;
        Assert.Equal((4, 4, 4, 1), (this.client.Known.NumberOf(this.In("A.kimi")), this.client.Known.NumberOf(this.In("B.kimi")), this.client.Known.NumberOf(this.In("C.kimi")), this.client.Known.NumberOf(this.In("App.kimiproj"))));
        Assert.Equal((true, false, 4), (project.Lineage.Stood(call.Candidate.Id), project.Lineage.WasShown(call.Candidate.Id), this.client.Answers));

        var after = this.applies.Follow(call);
        Assert.Same(call.Candidate, after.Standing);
        Assert.Empty(after.Changed!);
        Assert.Empty(after.Next);
        after.Sent([]);
        Assert.Equal((true, 4), (project.Lineage.WasShown(call.Candidate.Id), this.client.Answers));
        Assert.Equal(s3, this.Kept()[0]);
        Assert.Equal((NoRequest.Nothing, s3), (this.Ready(s3).Why, this.Ready(s3).From));
        Assert.Equal(s3, this.Take(out var changed));
        Assert.Empty(changed);
    }

    // Cancelled before the first write: nothing is written, and nothing is remembered; the same request passes afterwards.
    [Fact]
    public void WhatIsCancelledBeforeItWritesLeavesNothing()
    {
        var s0 = this.Take();
        var asked = this.Ready(this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", "// B1"))).Request!;
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => this.applies.Apply(asked, Writer, stop.Token));
        Assert.Equal("A.kimi=// A0, B.kimi=// B0", this.Sources());
        Assert.Equal((asked, 2), (this.Ready(asked.Candidate).Request! with { Documents = asked.Documents }, this.client.Answers));
        Assert.Equal("A.kimi Written, B.kimi Written", Told(this.Apply(asked)));

        DiskWriter Writer(string path, InputState before, InputState after)
        {
            stop.Cancel();
            return new(path, before, after);
        }
    }

    // Cancelled from the first write on: all is written, and that is recorded, though no answer tells it. An undo of the user is then told, and never written over unseen.
    [Fact]
    public void WhatIsCancelledAfterItWroteIsRecorded()
    {
        var s0 = this.Take();
        var asked = this.Ready(this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", "// B1"))).Request!;
        using var stop = new CancellationTokenSource();
        var call = this.applies.Apply(asked, (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { BeforeIn = _ => stop.Cancel(), BeforeResize = _ => stop.Cancel() }, stop.Token);
        Assert.True(stop.IsCancellationRequested);
        Assert.Equal("A.kimi Written, B.kimi Written", Told(call));
        Assert.Equal("A.kimi=// A1, B.kimi=// B1", this.Sources());
        _ = this.applies.Follow(call); // Formed, and not sent.

        this.Write("A.kimi", "// A0");
        Assert.Equal(3, this.client.Answers); // Nobody has the third.
        Assert.Equal("A.kimi Conflict, B.kimi Already", Told(this.Apply(asked, false)));
        Assert.Equal((NoRequest.Nothing, asked.Candidate), (this.Ready(asked.Candidate).Why, this.Ready(asked.Candidate).From));
        this.Take(out var changed);
        Assert.Equal(["A.kimi"], changed);
        Assert.Equal((NoRequest.Otherwise, asked.Candidate, "A.kimi"), (this.Ready(asked.Candidate).Why, this.Ready(asked.Candidate).From, Assert.Single(this.Ready(asked.Candidate).Documents).File));
        Assert.Equal("A.kimi Conflict, B.kimi Already", Told(this.Apply(asked)));
    }

    // Chapter 12: the user takes one of two documents back. The same request, and another candidate's, is a conflict, and the server hands out none; a client that means it
    // asks again with the number of the answer that told it.
    [Fact]
    public void AnUndoIsWrittenOverOnlyByOneWhoKnowsIt()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", "// B1"));
        var s6 = this.Edit(s0, ("A.kimi", "// A6"));
        var (asked, other) = (this.Ready(s3).Request!, this.Ready(s6).Request!);
        Assert.Equal((s0, 3), (other.From, other.Answer));
        this.Apply(asked);
        this.Write("A.kimi", "// A0");

        Assert.Equal("A.kimi Conflict", Told(this.Apply(other, false)));
        Assert.Equal("A.kimi Conflict, B.kimi Already", Told(this.Apply(asked))); // Its answer is the fifth, and names A.
        Assert.Equal("A.kimi Conflict, B.kimi Already", Told(this.Apply(asked)));
        Assert.Equal("A.kimi Conflict", Told(this.Apply(other)));
        Assert.Equal("A.kimi=// A0, B.kimi=// B1", this.Sources());
        Assert.Equal((NoRequest.Otherwise, s3), (this.Ready(s3).Why, this.Ready(s3).From));

        Assert.Equal("A.kimi Written, B.kimi Already", Told(this.Apply(asked with { Answer = 5 })));
        Assert.Equal("A.kimi=// A1, B.kimi=// B1", this.Sources());
    }

    // Two requests of one turn: the second was written before the answer to the first told the undo. What no answer told otherwise keeps its number, so a request does not age.
    [Fact]
    public void ARequestKnowsNothingThatALaterAnswerTold()
    {
        var s0 = this.Take();
        var asked = this.Ready(this.Edit(s0, ("A.kimi", "// A1"))).Request!;
        this.Apply(asked);
        this.Write("A.kimi", "// A0");
        this.Take(out var changed);
        Assert.Equal(["A.kimi"], changed);
        Assert.Equal("A.kimi Conflict", Told(this.Apply(asked with { Answer = 3 })));
        Assert.Equal("A.kimi Written", Told(this.Apply(asked with { Answer = 4 })));

        var s4 = this.Edit(asked.Candidate, ("B.kimi", "// B4"));
        var aged = this.Ready(s4).Request!;
        for (var i = 0; i < 3; i++)
        {
            this.Write("C.kimi", $"// {i}");
            this.Take();
        }

        Assert.Equal("B.kimi Written", Told(this.Apply(aged)));
    }

    // A request sent twice, and one behind which a document is left: what is the candidate's already is not written, and asked for before the number is.
    [Fact]
    public void WhatIsWrittenAlreadyIsNotAskedAgain()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", "// B1"));
        var asked = this.Ready(s3).Request!;
        var failed = false;
        var stopped = this.Apply(asked, writer: (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { BeforeResize = _ => Fail(path) });
        Assert.Equal(("A.kimi Written, B.kimi NotWritten", false), (Told(stopped), stopped.Done!.Whole));
        Assert.Equal(s0, this.Ready(s3).From);
        Assert.Equal(asked.Documents.Write, this.Ready(s3).Request!.Documents.Write);

        var rest = this.Apply(asked);
        Assert.Equal(("A.kimi Already, B.kimi Written", true), (Told(rest), rest.Done!.Whole));
        var again = this.Apply(asked);
        Assert.Equal(("A.kimi Already, B.kimi Already", true, false), (Told(again), again.Done!.Whole, again.Done.Begun));
        Assert.Equal(s3, this.Ready(s3).From);

        void Fail(string path)
        {
            if (!failed && Path.GetFileName(path) == "B.kimi")
            {
                failed = true;
                throw new IOException("The host fails once.");
            }
        }
    }

    // Settled design 6.4: a failure of the host is no success, also where the document has the candidate's text afterwards; that another program changed it once it was written
    // is none. So the one counts as written whole, and the other does not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailureIsNoSuccess(bool written)
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("C.kimi", "// C"));
        DiskWriter Meddled(string path, InputState before, InputState next) => new DiskWriterTest.MeddledWriter(path, before, next, false)
        {
            BeforeIn = _ => Come(!written, "// C"),
            AfterIn = () => Come(written, "// user"),
        };

        var call = this.applies.Apply(this.Ready(s3).Request!, Meddled, CancellationToken.None);
        Assert.Equal(("C.kimi Written", written), (Told(call), call.Done!.Whole));
        Assert.Equal(written, call.Candidate.Project.Lineage.Stood(call.Candidate.Id));
        var after = this.applies.Follow(call);
        Send(after, call);
        Assert.Equal(written ? "C.kimi" : string.Empty, Names(after.Changed));
        Assert.Equal((s3, written ? NoRequest.Otherwise : NoRequest.Nothing), (this.Ready(s3).From, this.Ready(s3).Why)); // By the answer the disk was S3.

        void Come(bool comes, string text)
        {
            if (comes)
            {
                this.Write("C.kimi", text);
            }
        }
    }

    // Chapter 12: S3 to S4 after another document changed; back to what S3 has; S0 to S3 once more where S4 stands.
    [Fact]
    public void ACandidateIsWrittenFromTheOneWrittenLast()
    {
        this.Write("Other.kimi", "// 0");
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A3"));
        var first = this.Ready(s3).Request!;
        var s4 = this.Edit(s3, ("A.kimi", "// A4"));
        var s7 = this.Edit(s3, ("B.kimi", "// B7"));
        Assert.Equal((s0, s0), (this.Ready(s4).From, this.Ready(s7).From));

        // Another document changed while it was tried, so the disk is not S3; what comes from S3 is written from there all the same, and the answer hands these requests out.
        this.Write("Other.kimi", "// 1");
        var call = this.Apply(first, out var after);
        Assert.Equal((true, false, "Other.kimi"), (call.Done!.Whole, after.Standing!.Id == call.Candidate.Id, Names(after.Changed)));
        Assert.Equal([(s7, s3, 5), (s4, s3, 5)], after.Next.Select(static x => (x.Ready.Request!.Candidate, x.Ready.Request.From, x.Ready.Request.Answer)));
        Assert.Equal("A.kimi Written", Told(this.Apply(after.Next[1].Ready.Request!)));
        Assert.Equal("A.kimi Conflict", Told(this.Apply(first)));
        Assert.Equal("B.kimi Written", Told(this.Apply(this.Ready(this.Edit(s4, ("B.kimi", "// B4"))).Request!)));

        // Only what the edits name goes back.
        var back = this.Ready(this.Edit(s4, ("A.kimi", "// A3"))).Request!;
        Assert.Equal((s4, s3, "A.kimi"), (back.From, back.Candidate, Assert.Single(back.Documents.Write)));
        Assert.Equal("A.kimi Written", Told(this.Apply(back)));
        Assert.Equal("A.kimi=// A3, B.kimi=// B4, Other.kimi=// 1", this.Sources());
        Assert.Equal("A.kimi Already", Told(this.Apply(first)));
    }

    // A candidate that the client wrote with its own editor stood as one that was applied did: what comes from it is written from there, and what the user takes back of it
    // is not written again from the older one that was applied.
    [Fact]
    public void WhatTheClientWroteItselfStoodToo()
    {
        this.Write("C.kimi", "// C0");
        var s3 = this.Edit(this.Take(), ("A.kimi", "// A3"));
        this.Apply(this.Ready(s3).Request!);
        var s4 = this.Edit(s3, ("B.kimi", "// B4"));
        this.Write("B.kimi", "// B4");
        Assert.Equal(s4, this.Take());
        var next = this.Ready(this.Edit(s4, ("B.kimi", "// B5")));
        Assert.Equal((s4, "B.kimi"), (next.Request!.From, Assert.Single(next.Request.Documents.Write)));

        this.Write("B.kimi", "// B0");
        Assert.Equal(s3, this.Take(out var changed));
        Assert.Equal(["B.kimi"], changed);
        Assert.Equal((NoRequest.Otherwise, s4, "B.kimi"), (this.Ready(s4).Why, this.Ready(s4).From, Assert.Single(this.Ready(s4).Documents).File));
        var other = this.Ready(this.Edit(s4, ("C.kimi", "// C1")));
        Assert.Equal((s4, "C.kimi"), (other.Request!.From, Assert.Single(other.Request.Documents.Write)));
        Assert.Equal("C.kimi Written", Told(this.Apply(other.Request)));
        Assert.Equal("A.kimi=// A3, B.kimi=// B0, C.kimi=// C1", this.Sources());
    }

    // A request that is sent twice writes nothing, and says nothing of what came behind it: S4 that stands is edited from there, and S4 that the user took back is not offered.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARequestThatIsSentTwiceGoesNowhere(bool send)
    {
        var s3 = this.Edit(this.Take(), ("A.kimi", "// A3"));
        var first = this.Ready(s3).Request!;
        this.Apply(first);
        var s4 = this.Edit(s3, ("B.kimi", "// B4"));
        this.Apply(this.Ready(s4).Request!);
        Assert.Equal("A.kimi Already", Told(this.Apply(first, send)));
        Assert.Equal(s4, this.Ready(this.Edit(s4, ("B.kimi", "// B5"))).Request!.From);

        this.Write("B.kimi", "// B0");
        Assert.Equal("A.kimi Already", Told(this.Apply(first, out var after)));
        Assert.Equal((s3, "B.kimi"), (after.Standing!.Id[..HeldStates.Digits], Names(after.Changed)));
        Assert.DoesNotContain(after.Next, static x => x.Ready.Request is not null);
        Assert.Equal((NoRequest.Otherwise, s4, "B.kimi"), (this.Ready(s4).Why, this.Ready(s4).From, Assert.Single(this.Ready(s4).Documents).File));
    }

    // Settled design 2.4: a disk that is not the candidate made last says so until this one was written, also where another document keeps the disk from being it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatWasWrittenIsNotMadeLastAnyMore(bool send)
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A3"));
        var asked = this.Ready(s3).Request!;
        this.Write("B.kimi", "// user");
        Assert.Equal([s3], NotCandidates());
        Assert.True(this.Apply(asked, send).Done!.Whole);
        Assert.Equal(send ? [] : [s3], NotCandidates()); // Who was not told that it is written reads that the disk is another.

        string[] NotCandidates() => this.Call("{\"project\":\"App.kimiproj\"}").GetProperty("state").TryGetProperty("notCandidates", out var others) ? [.. others.EnumerateArray().Select(static x => x.GetString()!)] : [];
    }

    // What an apply may not ask for is refused before the disk is asked, and nothing is remembered of it.
    [Fact]
    public void WhatNoAnswerHandedOutIsRefused()
    {
        var s0 = this.Take();
        var s2 = this.Edit(s0, ("A.kimi", "// A2"));
        var s3 = this.Edit(s2, ("B.kimi", null), ("C.kimi", "// C"));
        var asked = this.Ready(s3).Request!;
        var step = new ApplyDocuments(["C.kimi"], ["B.kimi"]);
        foreach (var (request, refused) in new (ApplyArguments Request, RefusalReason Refused)[]
        {
            (asked with { From = s2, Documents = step }, RefusalReason.NeverStood),
            (asked with { From = s0, Candidate = s0, Documents = new([], []) }, RefusalReason.NotMadeFromIt),
            (asked with { Documents = new(["A.kimi", "C.kimi"], []) }, RefusalReason.OtherDocuments),
            (asked with { Documents = new(["A.kimi", "C.kimi", "B.kimi"], []) }, RefusalReason.OtherDocuments),
            (asked with { Documents = new(["A.kimi", "C.kimi", "D.kimi"], ["B.kimi"]) }, RefusalReason.OtherDocuments),
            (asked with { Documents = new(["A.kimi", "C.kimi", "\0"], ["B.kimi"]) }, RefusalReason.OtherDocuments),
            (asked with { Documents = step }, RefusalReason.OtherDocuments),
            (asked with { Answer = 0 }, RefusalReason.NoSuchAnswer),
            (asked with { Answer = 4 }, RefusalReason.NoSuchAnswer),
        })
        {
            var call = this.applies.Apply(request, static (_, _, _) => throw new InvalidOperationException(), CancellationToken.None);
            Assert.Equal((refused, null), (call.Refused, call.Done));
        }

        Assert.Equal("NoLongerKept", Assert.Throws<TryException>(() => this.applies.Apply(asked with { Candidate = "0123456789ab" }, null, CancellationToken.None)).Failure.Failure.ToString());
        Assert.Equal((3, "A.kimi=// A0, B.kimi=// B0"), (this.client.Answers, this.Sources()));

        // The names in any order, and as this machine's file system compares them.
        string[] names = OperatingSystem.IsWindows() ? ["./c.KIMI", "a.kimi"] : ["./C.kimi", "A.kimi"];
        Assert.Equal("A.kimi Written, B.kimi Written, C.kimi Written", Told(this.Apply(asked with { Documents = new(names, ["B.kimi"]) })));

        // S3 was written, and the user edits; S0 does not come from there by the client's edits.
        this.Write("A.kimi", "// user");
        this.Take();
        Assert.Equal(RefusalReason.NotMadeFromIt, this.applies.Apply(new(asked.Project, s3, s0, new(["A.kimi", "B.kimi"], ["C.kimi"]), this.client.Answers), null, CancellationToken.None).Refused);
    }

    // Without the user the request that is handed out always passes, and what is not handed out has its reason.
    [Fact]
    public void ARequestIsHandedOutWhereItWouldPass()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A3"));

        // The user edits what it changes: told or not, the request is the server's last word until an answer tells it.
        this.Write("A.kimi", "// user");
        Assert.NotNull(this.Ready(s3).Request);
        var s5 = this.Take();
        Assert.Equal((null, NoRequest.Otherwise, s0), (this.Ready(s3).Request, this.Ready(s3).Why, this.Ready(s3).From));
        Assert.Equal([("A.kimi", this.client.Answers, null)], this.Ready(s3).Documents);
        Assert.NotNull(this.Ready(this.Edit(s0, ("B.kimi", "// B3"))).Request); // What it does not change is no matter.

        // The client wrote a candidate with its own editor.
        var s6 = this.Edit(s5, ("A.kimi", "// A6"));
        this.Write("A.kimi", "// A6");
        Assert.Equal(s6, this.Take());
        Assert.Equal((NoRequest.Nothing, s6), (this.Ready(s6).Why, this.Ready(s6).From));
        Assert.Equal(s6, this.Ready(this.Edit(s6, ("B.kimi", "// B6"))).Request!.From);
    }

    // The state from which a candidate is to be written was let go: possible only where an apply wrote it and its answer was not sent, so that it was not put first.
    [Fact]
    public void ACandidateWhoseBeginningIsGoneHasNoRequest()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A3"));
        var s4 = this.Edit(s3, ("B.kimi", "// B4"));
        this.Take();
        Assert.Equal([s0, s4, s3], this.Kept());
        Assert.True(this.Apply(this.Ready(s3).Request!, false).Done!.Whole);
        for (var i = 0; i < 6; i++)
        {
            this.Write("B.kimi", $"// {i}");
            this.Take();
        }

        Assert.DoesNotContain(s3, this.Kept());
        Assert.Contains(s4, this.Kept());
        Assert.Equal((null, NoRequest.NotKept, s3), (this.Ready(s4).Request, this.Ready(s4).Why, this.Ready(s4).From));
    }

    // The project file breaks while the documents are written: the state read last speaks of none of them, and what was written is known all the same.
    [Fact]
    public void AProjectThatBreaksMeanwhileForgetsNothing()
    {
        var s0 = this.Take();
        var asked = this.Ready(this.Edit(s0, ("A.kimi", "// A1"))).Request!;
        var settings = File.ReadAllText(this.In("App.kimiproj").Value);
        var call = this.Apply(asked, out var after, (path, before, next) => new DiskWriterTest.MeddledWriter(path, before, next, true) { BeforeResize = _ => this.Write("App.kimiproj", "Targets=") });
        Assert.Equal(("A.kimi Written", "App.kimiproj"), (Told(call), Names(after.Changed)));
        Assert.Equal("A.kimi Conflict", Told(this.Apply(asked)));
        this.Write("App.kimiproj", settings);
        this.Take(out var changed);
        Assert.Equal(["App.kimiproj"], changed);
        Assert.Equal("A.kimi Already", Told(this.Apply(asked)));
    }

    // The numbers go on over the projects of a client, so that one which was forgotten with its states does not begin with low ones again.
    [Fact]
    public void TheNumbersGoOnOverAllProjects()
    {
        var s0 = this.Take();
        var asked = this.Ready(this.Edit(s0, ("A.kimi", "// A1"))).Request!;
        for (var i = 0; i < 8; i++)
        {
            this.Write("other/lone.kimi", $"// {i}");
            this.Call("{\"project\":\"other/lone.kimi\",\"target\":\"x86_64-pc-windows-msvc\"}");
        }

        Assert.Throws<TryException>(() => this.applies.Apply(asked, null, CancellationToken.None));
        Assert.Equal(s0, this.Take());
        Assert.Equal(11, this.client.Answers);
        var project = Assert.Single(this.client.Held.States, static x => !x.Project.Input.Value.EndsWith("lone.kimi", StringComparison.Ordinal)).Project;
        Assert.Equal(11, this.client.Known.NumberOf(this.In("A.kimi")));
        Assert.False(project.Lineage.IsCandidate(asked.Candidate));
    }

    // Settled design 6.7: one client is one reader. What its apply wrote on the one project is known on the other, under another spelling too, so the user's undo is not written
    // over by the request of that one, and the answer tells it.
    [Theory]
    [InlineData("Lib.kimiproj", true)]
    [InlineData("Lib.kimiproj", false)]
    [InlineData("A.kimi", true)]
    [InlineData("A.kimi", false)]
    public void WhatIsWrittenIsKnownOnEveryProject(string other, bool send)
    {
        File.Copy(this.In("App.kimiproj").Value, this.In("Lib.kimiproj").Value);
        other = OperatingSystem.IsWindows() ? $"../{Path.GetFileName(this.directory).ToUpperInvariant()}/{other}" : other;
        var (one, two) = (this.Take(), this.Take(out _, other));
        var (first, second) = (this.Ready(this.Edit(one, ("A.kimi", "// A1"))).Request!, this.Ready(this.Edit(two, ("A.kimi", "// A1"))).Request!);
        Assert.Equal("A.kimi Written", Told(this.Apply(first, send)));
        Assert.Equal("A.kimi Already", Told(this.Apply(second, false)));
        this.Write("A.kimi", "// A0");
        Assert.Equal("A.kimi Conflict", Told(this.Apply(second, out var after)));
        Assert.Equal("A.kimi", Names(after.Changed));
        Assert.Equal("A.kimi=// A0, B.kimi=// B0", this.Sources());

        // Told once, it is known on both; who means it asks again.
        this.Take(out var changed);
        Assert.Empty(changed);
        Assert.Equal("A.kimi Conflict", Told(this.Apply(second)));
        Assert.Equal("A.kimi Written", Told(this.Apply(second with { Answer = this.client.Answers })));
    }

    // What an answer on the one project told, a request on the other that was formed before does not know: here the user's text, which went again before the request came.
    [Fact]
    public void WhatAnAnswerOnAnotherProjectToldCounts()
    {
        File.Copy(this.In("App.kimiproj").Value, this.In("Lib.kimiproj").Value);
        this.Take();
        var asked = this.Ready(this.Edit(this.Take(out _, "Lib.kimiproj"), ("A.kimi", "// A1"))).Request!;
        this.Write("A.kimi", "// user");
        this.Take(out var changed);
        Assert.Equal(["A.kimi"], changed);
        this.Write("A.kimi", "// A0");
        Assert.Equal("A.kimi Conflict", Told(this.Apply(asked)));
        Assert.Equal("A.kimi=// A0, B.kimi=// B0", this.Sources());
    }

    // With its last state a project goes, and no content of it is kept: not of the last state, here one that does not load, nor of what was known of its files before.
    [Fact]
    public void AForgottenProjectLeavesNoContent()
    {
        this.Write("other/lone.kimi", "// 0");
        var lone = this.Take(out _, "other/lone.kimi");
        var gone = Begin(this);
        for (var i = 1; i < 8; i++)
        {
            this.Call($"{{\"project\":\"other/lone.kimi\",\"base\":\"{lone}\",\"edits\":[[{{\"document\":\"lone.kimi\",\"content\":\"// {i}\"}}]]}}"); // No answer on the disk's state.
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Single(this.client.Held.States.Select(static x => x.Project).Distinct());
        Assert.Equal((null, 0), (this.client.Known.StateOf(this.In("A.kimi")), this.client.Known.NumberOf(this.In("A.kimi"))));
        Assert.DoesNotContain(gone, static x => x.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Begin(McpApplyTest test)
        {
            test.Take();
            var first = test.client.Held.States[0].Snapshot;
            test.Write("App.kimiproj", "Targets=");
            test.Take();
            return [new(first), new(first.StateOf(test.In("A.kimi"))), new(test.client.Held.States[0].Snapshot)];
        }
    }

    private static string Told(ApplyCall call)
        => string.Join(", ", call.Done!.Documents.Select(static x => $"{Path.GetFileName(x.File.Value)} {(x.Decision == ApplyDecision.Write && x.Result is { } result ? result.Outcome : x.Decision)}"));

    private static string Names((string File, bool Was, bool Is)[]? changed) => string.Join(", ", changed!.Select(static x => Path.GetFileName(x.File)));

    private static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

    // The answer names every file that changed.
    private static void Send(ApplySequel after, ApplyCall call)
    {
        Assert.Null(call.Refused);
        after.Sent((after.Changed ?? []).Select(static x => Path.GetFileName(x.File)));
    }

    private SourceIdentity In(string file) => SourceIdentity.FromPath(Path.Combine(this.directory, file));

    private string Sources() => string.Join(", ", Directory.GetFiles(this.directory, "*.kimi*").Where(static x => !x.EndsWith(".kimiproj", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(static x => $"{Path.GetFileName(x)}={File.ReadAllText(x)}"));

    private string[] Kept() => [.. this.client.Held.Names(this.client.Held.States).Select(static x => x.Number)];

    private ReadyRequest Ready(string candidate)
        => this.client.Request(Assert.Single(this.client.Held.States, x => x.Id.StartsWith(candidate, StringComparison.Ordinal)), this.client.Held, this.client.Answers, null, null);

    private string Take() => this.Take(out _);

    private string Take(out string[] changed, string project = "App.kimiproj")
    {
        var json = this.Call($"{{\"project\":\"{project}\"}}");
        changed = json.TryGetProperty("changed", out var list) ? [.. list.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!)] : [];
        return Number(json);
    }

    // A document without a text is deleted; one that is not in the state is made.
    private string Edit(string state, params (string Document, string? Text)[] edits)
    {
        var held = Assert.Single(this.client.Held.States, x => x.Id.StartsWith(state, StringComparison.Ordinal));
        return Number(this.Call(JsonSerializer.Serialize(new
        {
            project = held.Project.Input.Value,
            @base = state,
            edits = new[] { edits.Select(x => x.Text is null ? new { document = x.Document, delete = true } : held.Snapshot.StateOf(this.In(x.Document))!.Absent ? new { document = x.Document, create = x.Text } : (object)new { document = x.Document, content = x.Text }) },
        })));
    }

    private JsonElement Call(string arguments)
    {
        var (_, json, failed, sent) = this.tries.Call(JsonElement.Parse(arguments), TestContext.Current.CancellationToken);
        Assert.False(failed, json);
        sent!();
        return JsonElement.Parse(json);
    }

    private ApplyCall Apply(ApplyArguments asked, bool send = true, Func<string, InputState, InputState, DiskWriter>? writer = null)
    {
        var call = this.applies.Apply(asked, writer, TestContext.Current.CancellationToken);
        if (send)
        {
            Send(this.applies.Follow(call), call);
        }

        return call;
    }

    private ApplyCall Apply(ApplyArguments asked, out ApplySequel after, Func<string, InputState, InputState, DiskWriter>? writer = null)
    {
        var call = this.applies.Apply(asked, writer, TestContext.Current.CancellationToken);
        after = this.applies.Follow(call);
        Send(after, call);
        return call;
    }

    private void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.In(file).Value)!);
        File.WriteAllText(this.In(file).Value, text, new UTF8Encoding(false));
    }
}
