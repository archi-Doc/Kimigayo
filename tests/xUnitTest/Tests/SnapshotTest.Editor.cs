// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Checking;
using Xunit;

namespace XunitTest;

// SPEC 23.4: a document that is open in an editor beside its file on the disk.
public sealed partial class SnapshotTest
{
    // An open document counts with its editor's text and its file's byte order mark, however the file came to it: written before an edit, with the client's word, though
    // neither its time nor its length tells it, or without one, or while somebody writes it. Where the editor's text is not known, that is the state, and never the file's text.
    [Theory]
    [InlineData("typed", Broken)]
    [InlineData("watched", Valid)]
    [InlineData("unwatched", Valid)]
    [InlineData("held", Valid)]
    [InlineData("not followed", null)]
    public async Task AnOpenTextHasItsFilesMark(string what, string? text)
    {
        var (main, other) = (this.Write("main.kimi", Valid), this.Write("other/other.kimi", Valid));
        var written = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(main, written);
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main, Valid);
        Assert.Equal((Valid, false), await CheckedAsync());

        File.WriteAllText(main, Valid[3..], new UTF8Encoding(true));
        File.SetLastWriteTimeUtc(main, what == "watched" ? written : written.AddSeconds(1));
        using var writer = what == "held" ? new FileStream(main, FileMode.Open, FileAccess.Write, FileShare.ReadWrite) : null;
        switch (what)
        {
            case "typed":
                harness.Change(main, 2, Broken);
                break;
            case "unwatched":
                harness.Open(other, Valid);
                break;
            case "not followed":
                harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(main)}\",\"version\":2}},\"contentChanges\":[{LspTestClient.Range(10, 0, 10, 0, "x")}]}}}}");
                break;
            default:
                harness.Watched(main);
                break;
        }

        Assert.Equal((text, text is not null), await CheckedAsync());

        async Task<(string? Text, bool Marked)> CheckedAsync()
        {
            harness.At(harness.Now + 250);
            await harness.RunCheckAsync();
            var state = harness.Workspace.Store.Find(InputKey.File(main))!.State!;
            Assert.Equal((true, state.Content is null), (state.Overlay, state.Failure?.Exception is DesynchronizedInputException));
            return (state.Content?.Text, state.Content?.HasBom == true);
        }
    }
}
