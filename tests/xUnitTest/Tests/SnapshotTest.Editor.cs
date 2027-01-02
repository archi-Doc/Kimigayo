// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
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

    // What an open document is beside its file, who made the two differ, and whose text counts (settled design 2.5). The watch knows what the file held when a run last read it
    // ("-" for no text). Each step is the editor's, somebody's on the disk ("quiet": nobody tells of it; "held": no run can read the file any more), or a run ("late": one in
    // which the step comes before its commit); behind them one taking reads the disk. A text is a letter, with CRLF (r), with mixed line ends (m) or with a mark (b).
    [Theory]
    [InlineData("open A, run", "A", OpenStanding.AsFile)]
    [InlineData("run, held, open A, run", "A", OpenStanding.AsFile)]
    [InlineData("disk Am, open Ar, run", "A", OpenStanding.AsFile)]
    [InlineData("disk Ab, open A, run", "A", OpenStanding.AsFile)]
    [InlineData("open Ab, run", "A", OpenStanding.AsFile)]
    [InlineData("open A", "-", OpenStanding.AsFile)]
    [InlineData("disk B, open A", "-", OpenStanding.Unsaved)]
    [InlineData("open A, run, held, edit B, run", "A", OpenStanding.Unsaved)]
    [InlineData("open A, run, edit B", "A", OpenStanding.Unsaved)]
    [InlineData("open A, run, edit B, run, edit A, run", "A", OpenStanding.AsFile)]
    [InlineData("open A, run, edit B, disk B, run", "B", OpenStanding.AsFile)]
    [InlineData("open A, run, disk B, run", "B", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B", "A", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, edit C, run", "B", OpenStanding.UnsavedAndWritten)]
    [InlineData("open A, run, edit C, run, disk B", "A", OpenStanding.UnsavedAndWritten)]
    [InlineData("open A, run, edit Ar, run, disk B, run", "B", OpenStanding.UnsavedAndWritten)]
    [InlineData("open A, run, disk B, run, edit B, disk C, run", "C", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, run, edit B, disk C", "B", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, late edit B, disk C, run", "C", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, run, edit B, run, edit A, run", "B", OpenStanding.Unsaved)]
    [InlineData("open A, run, gone, run", "-", OpenStanding.Deleted)]
    [InlineData("open A, run, gone", "A", OpenStanding.Deleted)]
    [InlineData("open A, run, gone, edit B, run", "-", OpenStanding.NoFile)]
    [InlineData("gone, open A, run", "-", OpenStanding.NoFile)]
    [InlineData("open A, run, bytes, run", "-", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, bytes, edit B, run", "-", OpenStanding.NotUtf8)]
    [InlineData("bytes, open A, run", "-", OpenStanding.NotUtf8)]
    [InlineData("open A, run, lost, run", "A", OpenStanding.TextNotKnown)]
    [InlineData("open A, run, lost, run, edit A, run", "A", OpenStanding.AsFile)]
    [InlineData("open A, run, disk B, run, close, open A, run", "B", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, run, close, late open A, run", "B", OpenStanding.NotReadAgain)]
    [InlineData("open A, run, disk B, run, close, run", "-", null)]
    [InlineData("open A, run, disk B, run, close, run, open A, run", "B", OpenStanding.Unsaved)]
    [InlineData("open A, run, edit B, quiet B, disk C, run", "C", OpenStanding.UnsavedAndWritten)] // From here on the limit: what happens before a run looked is not known. Written twice.
    [InlineData("open A, run, edit B, disk B, edit A, run", "B", OpenStanding.NotReadAgain)] // Saved, and taken back, typed on, or moved. Stage 4b's landing 3 turns these three (didSave).
    [InlineData("open A, run, edit B, disk B, edit C, run", "B", OpenStanding.UnsavedAndWritten)]
    [InlineData("open A, run, edit B, disk B, gone, run", "-", OpenStanding.NoFile)]
    [InlineData("open A, run, disk B, edit B, edit C, run", "B", OpenStanding.UnsavedAndWritten)] // Written by somebody else and read again, and typed on or moved. These two stay.
    [InlineData("open A, run, disk B, edit B, gone, run", "-", OpenStanding.NoFile)]
    public async Task AnOpenDocumentStandsAsItsEditorHasIt(string steps, string file, object? standing)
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
        var given = harness.Workspace.Give(this.In("App.kimiproj"))!;
        var entry = harness.Workspace.Store.Find(InputKey.File(main))!;
        Assert.Equal(TextOf(file), entry.File is null ? null : SourceContent.LinesOf(entry.File));
        Assert.Equal(SourceContent.SameLines(open, entry.File), open is not null && open == entry.File && ReferenceEquals(entry.File, entry.Agreed)); // Then one text is kept.

        var inputs = new EditorInputs(given);
        var taken = new Session(given.Project).Take(inputs.Read);
        Assert.Equal(standing, inputs.Standings.TryGetValue(this.In("main.kimi"), out var found) ? found : null);
        var (state, own) = (taken.StateOf(this.In("main.kimi"))!, DiskReader.Read(InputKey.File(main)));
        Assert.Equal(standing is > OpenStanding.Deleted || !own.Absent, taken.States[InputKey.Listing(Path.GetDirectoryName(main)!, InputKey.SourcePattern)].Names!.Contains(main));
        if (standing is null or <= OpenStanding.Deleted)
        {
            Assert.True(own.SameDocument(state)); // Nobody typed, so the file counts.
        }
        else
        {
            Assert.Equal((open, own.Content?.HasBom == true && open is not null), (state.Content?.Text, state.Content?.HasBom == true));
            Assert.Equal(open is null, state.Failure?.Exception is DesynchronizedInputException);
        }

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

    // A taking is one version of all texts, that of the turn in which they were given, whatever the editor sends while the disk is read; an open document of another project is none
    // of its. Who asks a server that has stopped gets nothing, and does not take the disk for the editor.
    [Fact]
    public async Task ATakingIsOneVersion()
    {
        this.WriteProject("App", string.Empty, ("main.kimi", Valid), ("other.kimi", Valid));
        var (main, other) = (this.In("main.kimi"), this.In("other.kimi"));
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main.Value, "// main 1\n");
        harness.Open(other.Value, "// other 1\n");
        harness.Open(this.Write("Lone/lone.kimi", Valid), Valid);
        var inputs = new EditorInputs(harness.Workspace.Give(this.In("App.kimiproj"))!);
        harness.Change(main.Value, 2, "// main 2\n");
        harness.Close(other.Value);
        var taken = new Session(this.In("App.kimiproj")).Take(inputs.Read);
        Assert.Equal(("// main 1\n", "// other 1\n"), (taken.StateOf(main)!.Content!.Text, taken.StateOf(other)!.Content!.Text));
        Assert.Equal([main, other], inputs.Standings.Keys.Order());
        harness.Workspace.Stop();
        Assert.Null(harness.Workspace.Give(this.In("App.kimiproj")));
    }

    // Random walks of an editor and of others who write its files, a run behind each step: a taking has of each document the text that counts by the model, where nobody typed the
    // file's. At rest, when the editor has read again what others wrote and has closed what they deleted, it is the state on which the watch checks. In every other walk the
    // editor spells the drive with the other letter, as VS Code does.
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(45)]
    public async Task ATakingIsWhatTheWatchChecks(int first)
    {
        for (var seed = first; seed < first + 15; seed++)
        {
            var random = new Random(seed);
            var folder = Path.GetDirectoryName(this.WriteProject($"w{seed}", string.Empty, ("f0.kimi", Valid), ("f1.kimi", "// one\n"), ("f2.kimi", "// two\n")))!;
            var disk = Directory.GetFiles(folder, "*.kimi").ToDictionary(static x => Path.GetFileName(x), static x => (Text: File.ReadAllText(x), Mark: false));
            var open = new Dictionary<string, (string Text, string? Clean)>();
            await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
            var watch = seed % 2 == 0 ? folder : OtherDrive(folder);
            Open("f0.kimi", Valid);
            for (var step = 0; step < 8; step++)
            {
                await RunAsync();
                Assert.Equal(Modelled().Id, Taken().Id);
                var (name, text) = ($"f{random.Next(4)}.kimi", $"// {random.Next(3)}\n");
                switch (random.Next(6))
                {
                    case 0 when open.ContainsKey(name):
                        harness.Close(At(name));
                        open.Remove(name);
                        break;
                    case 1 when open.TryGetValue(name, out var saved):
                        Write(name, saved.Text, disk.GetValueOrDefault(name).Mark);
                        break;
                    case 2:
                        Write(name, text, random.Next(2) == 0);
                        break;
                    case 3 when disk.Remove(name):
                        File.Delete(Path.Combine(folder, name));
                        harness.Watched(At(name));
                        break;
                    case 4 when !open.ContainsKey(name):
                        Open(name, disk.TryGetValue(name, out var file) ? file.Text : text);
                        break;
                    default:
                        Type(open.ContainsKey(name) ? name : "f0.kimi", text);
                        break;
                }
            }

            foreach (var (name, _) in open.Where(static x => x.Value.Text == x.Value.Clean).ToArray())
            {
                if (disk.TryGetValue(name, out var file))
                {
                    Type(name, file.Text);
                }
                else
                {
                    harness.Close(At(name));
                    open.Remove(name);
                }
            }

            Type("f0.kimi", "// rest\n");
            await RunAsync();
            var taken = Taken();
            Assert.Equal(Modelled().Id, taken.Id);
            Assert.Equal(Close(taken.Input.Value, x => harness.Workspace.Store.Find(x)?.State ?? DiskReader.Read(x)).Id, taken.Id);

            async Task RunAsync()
            {
                harness.At(harness.Now + 250);
                await harness.RunCheckAsync();
                foreach (var (name, document) in open.ToArray())
                {
                    open[name] = document with { Clean = disk.TryGetValue(name, out var file) && file.Text == document.Text ? document.Text : document.Clean };
                }
            }

            Snapshot Taken()
            {
                var given = harness.Workspace.Give(SourceIdentity.FromPath(Path.Combine(folder, $"w{seed}.kimiproj")))!;
                Assert.Equal(open.Count == 0 ? folder : watch, Path.GetDirectoryName(given.Project.Value));
                return new Session(given.Project).Take(new EditorInputs(given).Read);
            }

            Snapshot Modelled() => new Session(SourceIdentity.FromPath(Path.Combine(watch, $"w{seed}.kimiproj"))).Take(key =>
            {
                var typed = open.Where(static x => x.Value.Text != x.Value.Clean).ToDictionary(static x => x.Key, static x => x.Value.Text);
                return key.Kind == InputKind.Listing ? new() { Names = [.. disk.Keys.Union(typed.Keys).Select(x => Path.Combine(watch, x)).Order(StringComparer.Ordinal)] } :
                    typed.TryGetValue(Path.GetFileName(key.Identity.Value), out var text) ? new() { Content = SourceContent.FromText(text, disk.GetValueOrDefault(Path.GetFileName(key.Identity.Value)).Mark) } : DiskReader.Read(key);
            });

            string At(string name) => Path.Combine(watch, name);

            void Open(string name, string text)
            {
                harness.Open(At(name), text);
                open[name] = (text, disk.TryGetValue(name, out var file) && file.Text == text ? text : null);
            }

            void Type(string name, string text)
            {
                if (!open.ContainsKey(name))
                {
                    Open(name, text);
                }

                harness.Change(At(name), 2, text);
                open[name] = open[name] with { Text = text };
            }

            void Write(string name, string text, bool mark)
            {
                disk[name] = (text, mark);
                File.WriteAllText(Path.Combine(folder, name), text, new UTF8Encoding(mark));
                harness.Watched(At(name));
            }
        }
    }

    // What the watch has checked is the answer, without a second check: its very result, and written as a session of its own writes it, files and digests included. It is none
    // where anything that the unit read is otherwise now, where nobody typed in an open document that is otherwise than its file, and for another target or Debug setting.
    [Theory]
    [InlineData("nothing", true, true)]
    [InlineData("the other drive letter", true, true)]
    [InlineData("typed and checked", true, true)]
    [InlineData("the tests typed and checked", true, true)] // The Product's result names an older state, and stands.
    [InlineData("typed since", false, false)]
    [InlineData("the tests typed since", true, false)]
    [InlineData("a file written since", false, false)]
    [InlineData("a new file since", false, false)]
    [InlineData("a project that does not load", true, null)]
    [InlineData("a project that loads no longer", false, null)]
    [InlineData("not read again", false, false)]
    [InlineData("mixed line ends", false, false)]
    [InlineData("deleted under its tab", false, false)]
    [InlineData("faulted", false, false)]
    [InlineData("another setting", false, false)]
    [InlineData("another target", false, false)]
    [InlineData("not watched", false, null)]
    public async Task TheWatchsResultIsTheAnswer(string what, bool product, bool? test)
    {
        var project = this.WriteProject("App", $"Targets={{\"{Target}\" \"{Linux}\"}} {Tested}", ("main.kimi", Valid), ("other.kimi", what == "mixed line ends" ? "// a\r\n// b\n" : "// a\n// b\n"), ("t.kimi", Tests));
        var at = what == "the other drive letter" ? OtherDrive(this.In("x").Value)[..^1] : this.In("x").Value[..^1];
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        if (what == "faulted")
        {
            harness.Workspace.Runner = (_, _, plan, _, token) => WorkspaceCheck.RunCheck(Kimigayo.CreateSilent(), plan, false, new UnitInputs(TestInputs.Failing(at + "main.kimi", new InvalidOperationException("supplier"))), token);
        }

        if (what == "a project that does not load")
        {
            File.WriteAllText(project, "OutputKind=");
        }

        harness.At(0).Open(at + "main.kimi", Valid);
        harness.Open(at + "other.kimi", "// a\n// b\n");
        harness.Open(at + "t.kimi", Tests);
        await CheckedAsync(what switch
        {
            "typed and checked" => () => harness.Change(at + "main.kimi", 2, Broken),
            "the tests typed and checked" => () => harness.Change(at + "t.kimi", 2, Tests + Broken),
            "a project that loads no longer" => () => Written("App.kimiproj", "OutputKind="),
            "not read again" => () => Written("main.kimi", Broken),
            _ => null,
        });
        switch (what)
        {
            case "typed since":
                harness.Change(at + "main.kimi", 3, Broken);
                break;
            case "the tests typed since":
                harness.Change(at + "t.kimi", 3, Tests + Broken);
                break;
            case "a file written since":
                Written("other.kimi", Broken);
                break;
            case "a new file since":
                Written("new.kimi", Broken);
                break;
            case "deleted under its tab":
                File.Delete(at + "other.kimi");
                break;
        }

        var input = SourceIdentity.FromPath(what == "not watched" ? this.WriteProject("Else", string.Empty, ("main.kimi", Valid)) : project);
        var given = harness.Workspace.Give(input)!;
        var (target, debug) = (what switch { "another target" => Linux, "a project that does not load" or "a project that loads no longer" => string.Empty, _ => Target }, what == "another setting");
        var (session, alone) = (new Session(given.Project), new Session(given.Project));
        var state = session.Take(new EditorInputs(given).Read);
        session.TakeOver(given.Results);
        var check = session.CheckUnits(state, target, null, debug, TestContext.Current.CancellationToken).Document;
        Assert.Equal(JsonSerializer.Serialize(alone.CheckUnits(alone.Take(new EditorInputs(given).Read), target, null, debug, TestContext.Current.CancellationToken).Document), JsonSerializer.Serialize(check));
        Assert.Equal((product, test), (Is(CheckMode.Product), test is null ? null : Is(CheckMode.Test)));
        Assert.Equal(what is "nothing" or "the other drive letter" or "mixed line ends" or "deleted under its tab" or "faulted" or "another setting" or "another target" or "not watched", check.Accepted);
        Assert.Equal(what == "not watched" ? 0 : what == "a project that does not load" ? 1 : 2, given.Results.Length);
        Assert.All(given.Results, x => Assert.Null(x.Checked.Output.Hover)); // The editors' index stays the editors'.

        bool Is(CheckMode mode) => given.Results.Any(x => x.Checked.Mode == mode && ReferenceEquals(x.Checked, session.Check(state, target, mode, debug, TestContext.Current.CancellationToken)));

        void Written(string file, string text)
        {
            File.WriteAllText(at + file, text);
            harness.Watched(at + file);
        }

        async Task CheckedAsync(Action? then)
        {
            harness.At(harness.Now + 250);
            await harness.RunCheckAsync();
            if (then is not null)
            {
                then();
                await CheckedAsync(null);
            }
        }
    }

    // A taking reads the file of an open document also while somebody writes it, and keeps nobody from that. A text that UTF-8 cannot hold is checked as the editor has it: its
    // record names it, and the files that the check read, each with its digest, leave it out.
    [Fact]
    public async Task AFileThatIsBeingWrittenIsRead()
    {
        this.WriteProject("App", string.Empty, ("half.kimi", "// \uFFFD\n"), ("main.kimi", Valid));
        var (half, main) = (this.In("half.kimi"), this.In("main.kimi"));
        await using var harness = new CheckSchedulerTest.SchedulerHarness();
        harness.At(0).Open(main.Value, Valid);
        harness.Message($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":\"{LspTestClient.Uri(half.Value)}\",\"languageId\":\"kimi\",\"version\":1,\"text\":\"// \\ud800\\n\"}}}}}}");
        using var writer = new FileStream(main.Value, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var inputs = new EditorInputs(harness.Workspace.Give(this.In("App.kimiproj"))!);
        var session = new Session(this.In("App.kimiproj"));
        var unit = Assert.Single(session.CheckUnits(session.Take(inputs.Read), Target, CheckMode.Product, false, TestContext.Current.CancellationToken).Document.Units);
        Assert.Equal((OpenStanding.AsFile, OpenStanding.Unsaved), (inputs.Standings[main], inputs.Standings[half]));
        Assert.True(Session.Stands(main, session.Current!.StateOf(main)));
        Assert.Equal([nameof(DiagnosticCode.InvalidSourceEncoding_Kd)], unit.Diagnostics.Select(static x => x.Code));
        Assert.Equal(["App.kimiproj", "main.kimi"], unit.Inputs.Select(static x => Path.GetFileName(x.Path)));
    }

    // A client that holds a state with the watch's result keeps that result, and not the editors' index, which goes with the unit's next one. The result goes with the state.
    [Fact]
    public async Task AClientKeepsNoIndexOfTheEditors()
    {
        this.WriteProject("App", string.Empty, ("main.kimi", Valid));
        var main = this.In("main.kimi").Value;
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        harness.At(0).Open(main, Valid);
        await CheckedAsync(harness);
        var session = new Session(this.In("App.kimiproj"));
        var (index, unit, state) = TakenOver();
        harness.Change(main, 2, Valid + "\n");
        await CheckedAsync(harness);
        Collect();
        Assert.Equal((false, true), (index.IsAlive, unit.IsAlive));
        session.Take(new EditorInputs(harness.Workspace.Give(this.In("App.kimiproj"))!).Read);
        session.Release(state);
        Collect();
        Assert.False(unit.IsAlive);
        GC.KeepAlive(state);

        [MethodImpl(MethodImplOptions.NoInlining)]
        (WeakReference Index, WeakReference Unit, Snapshot State) TakenOver()
        {
            var given = harness.Workspace.Give(this.In("App.kimiproj"))!;
            var state = session.Take(new EditorInputs(given).Read);
            session.Hold(state);
            session.TakeOver(given.Results);
            return (new(Assert.Single(given.Results).Output.Hover!), new(session.Check(state, Target, CheckMode.Product, false, TestContext.Current.CancellationToken)), state);
        }
    }

    // A state that a client holds gets the watch's result though another is Current: the user typed the client's candidate himself, and typed on behind its check. Where the client
    // has checked it already, the watch's is not kept beside that result, or the list would grow with each request.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHeldStateHasOneResult(bool own)
    {
        this.WriteProject("App", string.Empty, ("main.kimi", Valid));
        var main = this.In("main.kimi");
        await using var harness = new CheckSchedulerTest.SchedulerHarness() { Workspace = { Runner = null } };
        var session = new Session(this.In("App.kimiproj"));
        var candidate = session.Prepare(session.Take(), [new DocumentEdit.Write(main, Valid + "// more\n")]).Candidate!;
        session.Hold(candidate);
        if (own)
        {
            session.Check(candidate, Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        }

        harness.At(0).Open(main.Value, Valid + "// more\n");
        await CheckedAsync(harness);
        harness.Change(main.Value, 2, "// on\n");
        var unit = TakenOver();
        await CheckedAsync(harness);
        Collect();
        Assert.Equal(!own, unit.IsAlive);
        GC.KeepAlive(session);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference TakenOver()
        {
            var given = harness.Workspace.Give(this.In("App.kimiproj"))!;
            Assert.NotSame(candidate, session.Take(new EditorInputs(given).Read));
            session.TakeOver(given.Results);
            var unit = Assert.Single(given.Results).Checked;
            Assert.Equal(!own, ReferenceEquals(unit, session.Check(candidate, Target, CheckMode.Product, false, TestContext.Current.CancellationToken)));
            return new(unit);
        }
    }

    private static async Task CheckedAsync(CheckSchedulerTest.SchedulerHarness harness)
    {
        harness.At(harness.Now + 250);
        await harness.RunCheckAsync();
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // The path with the drive's letter in the other case, by which VS Code names what a terminal names in capitals; elsewhere the path as it is.
    private static string OtherDrive(string path) => OperatingSystem.IsWindows() ? char.ToLowerInvariant(path[0]) + path[1..] : path;
}
