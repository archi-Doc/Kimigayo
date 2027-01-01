// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// Settled design 6.7: the difference of two states as changes, each with the state that it is made from; and how two texts differ.
public sealed partial class SnapshotTest
{
    // For each block of changed lines, or each line of one that has as many as before, the range that is left without the common beginning and end: unchanged lines
    // between two changes are in none, a line that is added beside an equal one is that line alone, and neither a character nor a CRLF is divided. An unchanged line
    // whose end is of another kind is its end.
    [Theory]
    [InlineData("a\nb\n", "a\nb\n", "")]
    [InlineData("a\nb\nc\nd\ne\n", "x\nb\nc\nd\ny\n", "0+1=x 8+1=y")]
    [InlineData("f\ncount = 2\n", "f\ncode = 5\ncount = 2\n", "2+0=code = 5\\n")]
    [InlineData("f(1, true, 3)\n", "f(1, \"a\", 3)\n", "5+4=\"a\"")]
    [InlineData("a\n\nb\n\nc\n", "\na\n\nb\n\nc\n", "0+0=\\n")]
    [InlineData("1\n\n2\n\n3\n\n4", "\n1\n\n2\n\n3\n\n4", "0+0=\\n")]
    [InlineData("1\n\n2\n\n3\n\n4", "\n1\n\n2\n\n3\n\n5", "0+0=\\n 9+1=5")]
    [InlineData("c\nd\nc\n", "c\nc\nd\n", "2+2= 6+0=d\\n")]
    [InlineData("x\nr\n", "r\ny\nr\n", "0+1=r\\ny")]
    [InlineData("r\nr\ns\ns\n", "s\nr\nr\n", "0+0=s\\n 4+4=")]
    [InlineData("x\na\na\ny\n", "z\na\na\nw\n", "0+1=z 6+1=w")]
    [InlineData("s(x)\ns(1)\n", "s(x + 1)\ns(1 + x)\n", "3+0= + 1 8+0= + x")]
    [InlineData("s(x)\r\n\ns(1)", "s(y)\n1\ns(2)\n", "2+4=y)\\n 6+0=1 9+2=2)\\n")]
    [InlineData("s(x)\ns(1)\n", "s(y)\ns(2)\ns(3)\n", "2+6=y)\\ns(2)\\ns(3")]
    [InlineData("x\na\ny\n", "z\na\nv\na\nw\n", "0+1=z 4+1=v\\na\\nw")]
    [InlineData("a\nb\nc\nd\n", "c\nd\na\nb\n", "0+4= 8+0=a\\nb\\n")]
    [InlineData("s = \"😀\"", "s = \"😁\"", "5+2=😁")]
    [InlineData("s = \"😀\"", "s = \"🀀\"", "5+2=🀀")]
    [InlineData("a\r\nb\n", "a\nb\n", "1+2=\\n")]
    [InlineData("a\nb\n", "a\r\nb\r", "1+1=\\r\\n 3+1=\\r")]
    [InlineData("a\nb\r\n", "a\nx\n", "2+3=x\\n")]
    [InlineData("a\r\nb\r\n", "a\r\nx\n\r\n", "3+1=x\\n")]
    [InlineData("a", "a\r\n", "1+0=\\r\\n")]
    [InlineData("a\r\nb", "a\rb", "1+2=\\r")]
    [InlineData("", "a\n", "0+0=a\\n")]
    [InlineData("a\n", "", "0+2=")]
    public void TwoTextsDifferInBlocksOfLines(string before, string after, string told)
    {
        var edits = TextEdits.Between(new(string.Empty, before), new(string.Empty, after));
        Assert.Equal(after, TextEdits.Apply(before, edits));
        Assert.Equal(told, string.Join(' ', edits.Select(static x => $"{x.Start}+{x.Length}={Shown(x.Text)}")));
    }

    // In random texts of few lines and all kinds of line ends: the edits make the later text, stand apart, divide nothing in either text, and leave no common
    // beginning or end; and no block has a line that is on both of its sides.
    [Fact]
    public void TheEditsBetweenTwoTextsMakeTheLaterOne()
    {
        string[] pieces = ["a", "b", "c", "😀", "😁", "a😀", string.Empty, "  b", "ab"];
        string[] ends = ["\n", "\n", "\n", "\r\n", "\r"];
        var random = new Random(20270102);
        var blocks = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var (before, after) = (new SourceDocument(string.Empty, Random(random.Next(0, 9))), new SourceDocument(string.Empty, Random(random.Next(0, 9))));
            var (edits, done, shift) = (TextEdits.Between(before, after), 0, 0);
            Assert.Equal(after.SourceText, TextEdits.Apply(before.SourceText, edits));
            foreach (var edit in edits)
            {
                Assert.True(edit.Start >= done && !(edit.Length == 0 && edit.Text.Length == 0));
                var given = (Start: edit.Start + shift, End: edit.Start + shift + edit.Text.Length);
                shift += edit.Text.Length - edit.Length;
                done = edit.End;
                Assert.DoesNotContain(true, (bool[])[Divided(before, edit.Start), Divided(before, edit.End), Divided(after, given.Start), Divided(after, given.End)]);
                var taken = before.SourceText[edit.Start..edit.End];
                Assert.True(taken.Length == 0 || edit.Text.Length == 0 || ((taken[0] != edit.Text[0] || Inside(taken, 1) || Inside(edit.Text, 1)) && (taken[^1] != edit.Text[^1] || Inside(taken, taken.Length - 1) || Inside(edit.Text, edit.Text.Length - 1))));
            }

            foreach (var block in TextEdits.Blocks(before, after))
            {
                blocks++;
                Assert.Empty(Lines(before, block.Line, block.Count).Intersect(Lines(after, block.Later, block.LaterCount)));
            }
        }

        Assert.InRange(blocks, 20_000, 60_000);

        string Random(int lines) => string.Concat(Enumerable.Range(0, lines).Select(_ => pieces[random.Next(pieces.Length)] + ends[random.Next(ends.Length)])) + pieces[random.Next(pieces.Length)];

        static bool Divided(SourceDocument text, int offset) => Inside(text.SourceText, offset);

        static bool Inside(string text, int offset) => offset > 0 && offset < text.Length && ((text[offset - 1] == '\r' && text[offset] == '\n') || char.IsSurrogatePair(text[offset - 1], text[offset]));

        static string[] Lines(SourceDocument text, int first, int count) => [.. Enumerable.Range(first, count).Select(x => text.GetLineSpan(x).ToString() + (x + 1 < text.LineCount ? "\n" : string.Empty))];
    }

    // No change is a difference of the project's own sources where something else differs, too: its configuration, its lock, a dependency's source, or the name by
    // which the folder spells a file.
    [Theory]
    [InlineData("App/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}", "ProjectOrLockFile")]
    [InlineData("App/App.kimi.lock.json", "no lock", "ProjectOrLockFile")]
    [InlineData("Lib/lib.kimi", Broken, "DependencyFile")]
    [InlineData("Lib/more.kimi", Valid, "DependencyFile")]
    [InlineData("App/main.kimi", Broken, null)]
    [InlineData("App/more.kimi", Valid, null)]
    [InlineData("App/notes.txt", "x", null)]
    public void ADifferenceIsOneOfSourcesAlone(string file, string text, string? reason)
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", $"Dependencies={{{Lib}}}", ("main.kimi", Valid))));
        this.WriteLock(session.Take().Input.Value);
        var before = session.Take();
        this.Write(file, text);
        this.Write("App/main.kimi", Valid + Broken);
        var changes = session.Diff(before, session.Take());
        Assert.Equal(reason, changes.Failures.Count == 0 ? null : Assert.Single(changes.Failures).Reason.ToString());
        Assert.Equal(reason is null ? file == "App/more.kimi" ? 2 : 1 : 0, changes.Changes.Count);
        Assert.Empty(session.Diff(before, before).Changes);
    }

    // On Windows one file can be spelled anew: the listing has another name then, and the identity is another; no change of a content makes it.
    [Fact]
    public void AFileThatIsSpelledAnewIsNoDifferenceOfSources()
    {
        if (OperatingSystem.IsWindows())
        {
            var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", string.Empty, ("main.kimi", Valid))));
            var before = session.Take();
            File.Move(this.In("main.kimi").Value, this.In("Main.kimi").Value);
            var changes = session.Diff(before, session.Take());
            Assert.Empty(changes.Changes);
            Assert.Equal((EditReason.AnotherState, SourceIdentity.FromPath(Path.GetDirectoryName(before.Input.Value)!)), (Assert.Single(changes.Failures).Reason, changes.Failures[0].File));
        }
    }

    // SPEC 23.2.1: that a file is missing, or its folder, are two failures, so two identities: the difference has it, though no file was changed.
    [Fact]
    public void AnAbsenceOfAnotherKindIsADifference()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", "TestSources={\"sub/t.kimi\"}", ("main.kimi", Valid))));
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(this.In("sub/t.kimi").Value)!);
        var before = session.Take();
        folder.Delete();
        var after = session.Take();
        Assert.NotEqual(before.Id, after.Id);
        Assert.Empty(after.ChangedSince(before.States));
        var change = Assert.Single(session.Diff(before, after).Changes);
        Assert.Equal((this.In("sub/t.kimi"), DocumentChange.Unchanged), (change.File, Assert.Single(change.Parts()).Change));
        Assert.Equal(after.Id, session.Prepare(before, [new DocumentEdit.Put(change)]).Candidate!.Id);
    }

    // A file that is not there, and a folder of its name, which cannot be read as one, are two states of it: where the folder is, the file is not made.
    [Fact]
    public void AFolderOfTheNameIsNoAbsence()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", "TestSources={\"sub/t.kimi\"}", ("main.kimi", Valid))));
        var file = this.In("sub/t.kimi");
        var before = session.Take();
        var change = Assert.Single(session.Diff(before, session.Prepare(before, [new DocumentEdit.Create(file, Tests)]).Candidate!).Changes);
        Directory.CreateDirectory(file.Value);
        var now = session.Take();
        Assert.Equal((true, false), (now.StateOf(file)!.Absent, now.StateOf(file)!.Established));
        Assert.Equal(EditReason.AnotherState, Refused(session, now, new DocumentEdit.Put(change)));
    }

    // A ready change is made where the document has the state that the change was made from, and is a conflict where it has another one.
    [Fact]
    public void AReadyChangeNeedsTheStateThatItWasMadeFrom()
    {
        var session = new Session(SourceIdentity.FromPath(this.WriteProject("App", string.Empty, ("main.kimi", Valid))));
        var (main, more, first) = (this.In("main.kimi"), this.In("more.kimi"), session.Take());
        session.Hold(first);
        var edited = Made(first, new DocumentEdit.Write(main, Broken));
        var created = Made(first, new DocumentEdit.Create(more, Valid));
        var deleted = Made(first, new DocumentEdit.Delete(main));
        var other = Made(first, new DocumentEdit.Write(main, Tests));
        Assert.Equal((null, EditReason.AnotherState, EditReason.NotThere), (On(first, edited), On(other, edited), On(deleted, edited)));
        Assert.Equal((null, EditReason.AlreadyThere, EditReason.AlreadyThere), (On(first, created), On(created, created), On(Made(created, new DocumentEdit.Write(more, Tests)), created)));
        Assert.Equal((null, EditReason.AnotherState, EditReason.NotThere), (On(first, deleted), On(other, deleted), On(deleted, deleted)));
        var unread = Close(first.Input.Value, TestInputs.Failing(main.Value, new UnauthorizedAccessException("denied")));
        Assert.Equal(EditReason.AnotherState, On(unread, edited));
        Assert.Equal(EditReason.NotReadThere, Refused(session, first, new DocumentEdit.Put(new(main, first.StateOf(main)!, unread.StateOf(main)!, null))));
        Assert.Equal(edited.Id, session.Prepare(unread, [.. session.Diff(unread, edited).Changes.Select(static x => new DocumentEdit.Put(x))]).Candidate!.Id);

        // It is an edit as any other: what is none of the project's sources is refused, and so are two of one document.
        Assert.Equal(EditReason.ProjectOrLockFile, Refused(session, first, new DocumentEdit.Put(new(first.Input, first.StateOf(first.Input)!, first.StateOf(main)!, null))));
        var twice = new DocumentEdit.Put(session.Diff(first, edited).Changes[0]);
        Assert.Equal((EditReason.EditedTwice, 2), session.Prepare(first, [twice, twice]).Changes.Failures is [var one] ? (one.Reason, one.Edit) : default);

        Snapshot Made(Snapshot state, DocumentEdit edit) => session.Prepare(state, [edit]).Candidate!;

        EditReason? On(Snapshot state, Snapshot later) => Refused(session, state, new DocumentEdit.Put(Assert.Single(session.Diff(first, later).Changes)));
    }
}
