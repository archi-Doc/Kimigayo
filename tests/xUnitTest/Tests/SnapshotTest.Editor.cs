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

    // What is known of an open document beside its file, by which it is told who made the two differ: the text that the file held when a run last read it ("-" for none), and
    // whether the open text is the one in which the two were last the same. Each step is the editor's, somebody's on the disk ("quiet": nobody tells of it; "held": nobody can
    // read the file any more), or a run ("late": one in which the step comes before its commit). A text is a letter, with CRLF (r), with mixed line ends (m) or with a mark (b).
    [Theory]
    [InlineData("open A, run", "A", true)]
    [InlineData("run, held, open A, run", "A", true)]
    [InlineData("disk Am, open Ar, run", "A", true)]
    [InlineData("disk Ab, open A, run", "A", true)]
    [InlineData("open Ab, run", "A", true)]
    [InlineData("open A, run, held, edit B, run", "A", false)]
    [InlineData("open A, run, edit B, run, edit A, run", "A", true)]
    [InlineData("open A, run, edit B, disk B, run", "B", true)]
    [InlineData("open A, run, disk B, run", "B", true)]
    [InlineData("open A, run, disk B, edit C, run", "B", false)]
    [InlineData("open A, run, edit Ar, run, disk B, run", "B", false)]
    [InlineData("open A, run, disk B, run, edit B, disk C, run", "C", true)]
    [InlineData("open A, run, disk B, late edit B, disk C, run", "C", true)]
    [InlineData("open A, run, disk B, run, edit B, run, edit A, run", "B", false)]
    [InlineData("open A, run, gone, run", "-", true)]
    [InlineData("gone, open A, run", "-", false)]
    [InlineData("open A, run, bytes, run", "-", true)]
    [InlineData("bytes, open A, run", "-", false)]
    [InlineData("open A, run, lost, run", "A", false)]
    [InlineData("open A, run, lost, run, edit A, run", "A", true)]
    [InlineData("open A, run, disk B, run, close, open A, run", "B", true)]
    [InlineData("open A, run, disk B, run, close, late open A, run", "B", true)]
    [InlineData("open A, run, disk B, run, close, run", "-", false)]
    [InlineData("open A, run, disk B, run, close, run, open A, run", "B", false)]
    [InlineData("open A", "-", false)]
    [InlineData("open A, run, edit B, quiet B, disk C, run", "C", false)] // The limits: written twice, by whomever, and saved and taken back, before a run looked.
    [InlineData("open A, run, edit B, disk B, edit A, run", "B", true)]
    public async Task AnOpenDocumentStandsAsItsEditorHasIt(string steps, string file, bool files)
    {
        this.WriteProject("App", string.Empty, ("main.kimi", TextOf("A")!), ("other.kimi", Valid));
        var (main, version, written, open) = (this.In("main.kimi").Value, 1, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), default(string));
        File.SetLastWriteTimeUtc(main, written);
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(this.In("other.kimi").Value, Valid);
        FileStream? holder = null;
        foreach (var step in steps.Split(", "))
        {
            if (step == "run" || step.StartsWith("late ", StringComparison.Ordinal))
            {
                harness.At(harness.Now + 250);
                await harness.RunCheckAsync(beforeCommit: step == "run" ? null : () => Happen(step[5..]));
            }
            else
            {
                Happen(step);
            }
        }

        holder?.Dispose();
        var entry = harness.Workspace.Store.Find(InputKey.File(main))!;
        Assert.Equal((TextOf(file), files), (entry.File is null ? null : SourceContent.LinesOf(entry.File), entry.IsFiles(open)));
        Assert.Equal(SourceContent.SameLines(open, entry.File), open is not null && open == entry.File && ReferenceEquals(entry.File, entry.Agreed)); // Then one text is kept.

        void Happen(string step)
        {
            var (what, text) = (step.Split(' ')[0], TextOf(step.Split(' ')[^1]));
            switch (what)
            {
                case "open":
                    harness.Open(main, open = text!);
                    break;
                case "edit":
                    harness.Change(main, ++version, open = text!);
                    break;
                case "lost":
                    harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(main)}\",\"version\":{++version}}},\"contentChanges\":[{LspTestClient.Range(10, 0, 10, 0, "x")}]}}}}");
                    open = null;
                    break;
                case "close":
                    harness.Close(main);
                    open = null;
                    break;
                case "held":
                    holder = new(main, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    break;
                case "gone":
                    File.Delete(main);
                    harness.Watched(main);
                    break;
                default:
                    File.WriteAllBytes(main, what == "bytes" ? [0xFF, 0xFE, (byte)'A', 0] : Encoding.UTF8.GetBytes(text!));
                    File.SetLastWriteTimeUtc(main, written = written.AddSeconds(1));
                    if (what != "quiet")
                    {
                        harness.Watched(main);
                    }

                    break;
            }
        }

        static string? TextOf(string word) => word[1..] switch
        {
            _ when word[0] is < 'A' or > 'Z' => null,
            "r" => $"// {word[0]}\r\n// 2\r\n",
            "m" => $"// {word[0]}\r\n// 2\n",
            "b" => $"\uFEFF// {word[0]}\n// 2\n",
            _ => $"// {word[0]}\n// 2\n",
        };
    }
}
