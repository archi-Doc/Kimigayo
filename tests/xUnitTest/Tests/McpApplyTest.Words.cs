// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The answers of `apply` that no client can bring about through the protocol: of a value that is given to the words.
public sealed partial class McpApplyTest
{
    // The disk could not be read again: what was written is told, and that nothing is known of the rest. Nothing is said of a state, and the next answer is asked for.
    [Fact]
    public void AnApplyWithoutASecondReadingSaysSo()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", null));
        var asked = this.Ready(s3).Request!;
        var call = this.applies.Apply(asked, null, CancellationToken.None);
        call = call with { Done = call.Done! with { Standing = null, Failure = new IOException("The device is not ready.\r\nTry again.") } };
        var after = this.applies.Follow(call);
        var (text, json) = AnswerPage.Cut(ApplyAnswer.Create(asked, call, after, this.client), out var named);
        Assert.StartsWith($"APPLIED: 1 document written, 1 deleted. The files could not be read again (The device is not ready. Try again), so whether they are candidate {s3} is not known.\nAnswer 3.\nProject ", text, StringComparison.Ordinal);
        Assert.Empty(named);
        var parsed = JsonElement.Parse(json);
        McpTestClient.AssertForms(parsed, text, AnswerPage.Maximum, "apply");
        Assert.Equal((false, false, false), (parsed.TryGetProperty("state", out _), parsed.TryGetProperty("changed", out _), parsed.TryGetProperty("try", out _)));
        after.Sent(named);
        Assert.Equal((NoRequest.Nothing, s3), (this.Ready(s3).Why, this.Ready(s3).From));

        // The same where nothing was written, which is no more than it says.
        var none = call with { Done = call.Done! with { Documents = [call.Done.Documents[0] with { Result = new(WriteOutcome.NotWritten, WriteProblem.Failed, null, new IOException("The disk is full.")) }] } };
        Assert.StartsWith($"NOTHING WRITTEN: A.kimi could not be written: the system reported: The disk is full. The files could not be read again (The device is not ready. Try again), so whether", AnswerText.Of(ApplyAnswer.Create(asked, none, after, this.client)), StringComparison.Ordinal);
    }

    // A fault of ours while the answer is formed hides nothing of what was written: what was done is told without the rest, in the same words.
    [Fact]
    public void AnAnswerThatIsNotWholeTellsWhatWasWritten()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A1"), ("B.kimi", null));
        var asked = this.Ready(s3).Request!;
        var call = this.applies.Apply(asked, null, CancellationToken.None);
        var (text, json) = AnswerPage.Cut(ApplyAnswer.Create(asked, call, null, this.client), out _);
        Assert.Equal($"APPLIED: 1 document written, 1 deleted. The files are candidate {s3} now, which was ACCEPTED as far as it was checked, Product.\nProject {asked.Project}. Files are named from {asked.Project[..^"/App.kimiproj".Length]}.\n\nDOCUMENTS (2) that candidate {s3} changes:\nA.kimi: written\nB.kimi: deleted\n", text);
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum, "apply");
        Assert.Equal((3, 3), (this.client.Answers, this.client.Known.NumberOf(this.In("A.kimi"))));

        // A text that was moved away and is not there any more: it is said where it was, and not that it lies there.
        var moved = this.In("B.kimi").Value + ".1.old";
        var lost = call with { Done = call.Done! with { Documents = [call.Done.Documents[0], call.Done.Documents[1] with { Result = new(WriteOutcome.Missing, WriteProblem.Changed, null, null) { Moved = moved } }] } };
        Assert.StartsWith("B.kimi is MISSING: its text was moved to, and is gone from, B.kimi.1.old. ", ApplyAnswer.Create(asked, lost, null, this.client).Message, StringComparison.Ordinal);

        // What could not be removed behind a writing is named, and whose text it is.
        string[] left = [this.In("A.kimi").Value + ".1.old", this.In("A.kimi").Value + ".1.new.tmp"];
        var kept = call with { Done = call.Done! with { Documents = [call.Done.Documents[0] with { Kept = left }] } };
        Assert.Contains("\nA.kimi: written, and its old text lies in A.kimi.1.old, and its new text lies in A.kimi.1.new.tmp\n", AnswerText.Of(ApplyAnswer.Create(asked, kept, null, this.client)), StringComparison.Ordinal);

        // A state that only an apply has shown since it was let go has no check of its own.
        call.Candidate.Begun.Clear();
        Assert.Equal($"APPLIED: 1 document written, 1 deleted. The files are candidate {s3} now, which was not checked.", ApplyAnswer.Create(asked, call, null, this.client).Message);
    }

    // Chapter 12: a text that UTF-8 cannot hold is refused before anything is written. No entry of a window takes one, so the candidate is made by hand.
    [Fact]
    public void ATextThatIsNoUtf8IsRefused()
    {
        var s0 = this.Take();
        var project = this.client.Held.States[0].Project;
        var before = this.client.Held.States[0].Snapshot;
        var candidate = Snapshot.Close(Kimi.Kimigayo.CreateSilent(), project.Input, x => x == InputKey.File(this.In("A.kimi")) ? new() { Content = SourceContent.FromText("// A\ud800", false) } : before.Read(x));
        var state = this.client.StateOf(candidate, project);
        this.client.Keep(this.client.With([state], this.client.Held.States[0]), this.client.Held.States[0], false, [], this.client.Number(), (state, []));
        var (text, json, failed, sent) = this.applies.Call(JsonSerializer.SerializeToElement(new { project = "App.kimiproj", from = s0, candidate = state.Id, documents = new { write = (string[])["A.kimi"], delete = (string[])[] }, answer = 2 }), null, CancellationToken.None);
        Assert.Equal("FAILED, invalid edits (argument \"candidate\"): The edit of A.kimi would divide a character that is two UTF-16 units.\nNothing was written.\n", text);
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum, "apply");
        Assert.Equal((true, null), (failed, sent));
        Assert.Equal("A.kimi=// A0, B.kimi=// B0", this.Sources());
    }

    // The sentence follows what was decided on the state read last: a document that stood otherwise for a moment alone keeps nobody from sending the request again.
    [Fact]
    public void WhatChangedForAMomentCanBeSentAgain()
    {
        var s0 = this.Take();
        var s3 = this.Edit(s0, ("A.kimi", "// A1"));
        var asked = this.Ready(s3).Request!;
        ApplyCall call;
        using (new FileStream(this.In("A.kimi").Value, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            call = this.applies.Apply(asked, static (path, before, next) => new DiskWriterTest.MeddledWriter(path, before, next, true), CancellationToken.None);
        }

        call = call with { Done = call.Done! with { Documents = [call.Done.Documents[0] with { Result = new(WriteOutcome.NotWritten, WriteProblem.Changed) }] } };
        var answer = ApplyAnswer.Create(asked, call, this.applies.Follow(call), this.client);
        Assert.Equal(("CONFLICT, nothing was written: A.kimi changed for a moment and is as before: send the request again.", "The same request, sent again, writes them.", null), (answer.Message, answer.Again, answer.Try));
    }

    // The two facts behind "no request" (3a's review, F3), and the sentences of the other reasons.
    [Fact]
    public void TheReasonForNoRequestSaysWhatHolds()
    {
        var request = new ApplyArguments("C:/App.kimiproj", "0123456789ab", "ba9876543210", new(["A.kimi"], []), 6);
        Assert.Equal((request, null), new ReadyRequest(request, null, request.From, []).For(request.Candidate));
        Says("Nothing to write: when you were last told of the files, they had what this candidate has.", NoRequest.Nothing);
        Says("No request to write it: state 0123456789ab, from which it would be written, is no longer kept.", NoRequest.NotKept);
        Says("No request to write it: when you were last told, A.kimi (answer 5) and B.kimi were otherwise than in state 0123456789ab, from which it would be written. Make your edits again on the files as they are now.", NoRequest.Otherwise, ("A.kimi", 5, null), ("B.kimi", 0, null));
        Says("No request to write it: A.kimi and B.kimi stand otherwise than in state 0123456789ab, from which it would be written; C.kimi is as in state 0123456789ab again, which is not what you last knew. Make your edits again on the files as they are now.", NoRequest.Otherwise, ("A.kimi", 5, false), ("B.kimi", 5, false), ("C.kimi", 5, true));
        Assert.Equal("No request to write it: it was on the disk before, and when you were last told, A.kimi (answer 5) was otherwise. Make your edits again on the files as they are now.", new ReadyRequest(null, NoRequest.Otherwise, request.Candidate, [("A.kimi", 5, null)]).For(request.Candidate).None);

        Says("No request to write it: C.kimi is as in state 0123456789ab again, which is not what you last knew.", NoRequest.Otherwise, ("C.kimi", 5, true));

        // One that is too long is written by the client itself: what it needs for it stands in the sentence.
        var all = Enumerable.Range(0, 240).Select(static i => $"file{i:000}.kimi").ToArray();
        var (none, sentence) = new ReadyRequest(request with { Documents = new(all[..200], all[200..]) }, null, request.From, []).For(request.Candidate);
        Assert.Null(none);
        Assert.Equal("The request to write it names 240 documents, which is too long for an answer. Write it yourself: call apply with \"from\":\"0123456789ab\", \"candidate\":\"ba9876543210\", \"answer\":6 and all 240 of them in \"documents\". Where these do not match, its answer says what is missing.", sentence);

        void Says(string expected, NoRequest why, params (string, int, bool?)[] documents) => Assert.Equal((null, expected), new ReadyRequest(null, why, request.From, documents).For(request.Candidate));
    }
}
