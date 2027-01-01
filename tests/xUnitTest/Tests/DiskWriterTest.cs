// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Kimi;
using Kimi.Checking;
using Xunit;

namespace XunitTest;

// SPEC 23.5: a source is written only while it still is what the change was made from, and no text of another program is lost over it.
public sealed class DiskWriterTest : IDisposable
{
    private const string Old = "OLD\r\n";
    private const string New = "\uFEFFNEW\r\nlast";
    private const string User = "USER";
    private const string Third = "THIRD";
    private const string Shared = "No handle keeps another program from a file on Unix.";

    private static readonly string[] Ways = ["move over", "replace", "delete and make", "move away and make", "in place"];

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-disk-writer-" + Guid.NewGuid().ToString("N"));

    public DiskWriterTest() => Directory.CreateDirectory(this.directory);

    // Where another program comes, as the writer's moves let it: before the old file is moved away, before it is compared, between the two moves, after them; and what the
    // host fails.
    public enum Event
    {
        None,
        ReplacesBefore,
        DeletesAndMakesBefore,
        DeletesBefore,
        MakesOnceItIsAway,
        DeletesWhatWasTaken,
        MakesBetween,
        MakesTheSameBetween,
        ReplacesBeforeAndMakesBetween,
        SavesAfter,
        TheMoveAwayFails,
        TheMoveInFails,
        BothMovesInFail,
        ReplacesBeforeAndTheMoveBackFails,
        TheMoveInFailsAndAnotherMakes,
        TheMoveInIsDoneAndFails,
        AnUnexpectedFailure,
    }

    // Every way in which moves end: what stands afterwards, what is told, and which texts stay beside it. "-" is no file.
    public static TheoryData<string, Event, string, string, string, string, bool> Rows
    {
        get
        {
            (string Kind, Event Event, string Outcome, string Problem, string Text, string Kept)[] rows =
            [
                ("replace", Event.None, "Written", "None", New, string.Empty),
                ("replace", Event.ReplacesBefore, "NotWritten", "Changed", User, string.Empty),
                ("replace", Event.DeletesAndMakesBefore, "NotWritten", "Changed", User, string.Empty),
                ("replace", Event.DeletesBefore, "NotWritten", "Changed", "-", string.Empty),
                ("replace", Event.DeletesWhatWasTaken, "Missing", "Failed", "-", New),
                ("replace", Event.MakesBetween, "NotWritten", "Changed", User, Old), // git switch, git stash, touch: they found no file, and so protected none.
                ("replace", Event.MakesTheSameBetween, "Written", "Failed", New, string.Empty),
                ("replace", Event.ReplacesBeforeAndMakesBetween, "NotWritten", "Changed", Third, User),
                ("replace", Event.SavesAfter, "Written", "Changed", User, Old),
                ("replace", Event.TheMoveAwayFails, "NotWritten", "Failed", Old, string.Empty),
                ("replace", Event.TheMoveInFails, "NotWritten", "Failed", Old, string.Empty),
                ("replace", Event.BothMovesInFail, "Missing", "Failed", "-", Old + "|" + New),
                ("replace", Event.ReplacesBeforeAndTheMoveBackFails, "Missing", "Failed", "-", User + "|" + New),
                ("replace", Event.TheMoveInFailsAndAnotherMakes, "NotWritten", "Changed", User, Old),
                ("replace", Event.TheMoveInIsDoneAndFails, "Written", "Failed", New, string.Empty),
                ("replace", Event.AnUnexpectedFailure, "NotWritten", "Failed", Old, string.Empty),
                ("delete", Event.None, "Written", "None", "-", string.Empty),
                ("delete", Event.ReplacesBefore, "NotWritten", "Changed", User, string.Empty),
                ("delete", Event.DeletesBefore, "NotWritten", "Changed", "-", string.Empty),
                ("delete", Event.DeletesWhatWasTaken, "Missing", "Failed", "-", string.Empty),
                ("delete", Event.MakesOnceItIsAway, "Written", "Changed", User, Old),
                ("delete", Event.ReplacesBeforeAndMakesBetween, "NotWritten", "Changed", Third, User),
                ("delete", Event.ReplacesBeforeAndTheMoveBackFails, "Missing", "Failed", "-", User),
                ("delete", Event.TheMoveAwayFails, "NotWritten", "Failed", Old, string.Empty),
                ("make", Event.None, "Written", "None", New, string.Empty),
                ("make", Event.MakesBetween, "NotWritten", "Changed", User, string.Empty),
                ("make", Event.MakesTheSameBetween, "Written", "Failed", New, string.Empty),
                ("make", Event.SavesAfter, "Written", "Changed", User, string.Empty),
                ("make", Event.TheMoveInFails, "NotWritten", "Failed", "-", string.Empty),
            ];
            var data = new TheoryData<string, Event, string, string, string, string, bool>();
            foreach (var (kind, act, outcome, problem, text, kept) in rows)
            {
                // The way of Unix does here what it does there, with real files. On Windows what is there is replaced and deleted through a handle.
                data.Add(kind, act, outcome, problem, text, kept, false);
                if (kind == "make" || (kind == "delete" && act is Event.None or Event.TheMoveAwayFails))
                {
                    data.Add(kind, act, outcome, problem, text, kept, true);
                }
            }

            return data;
        }
    }

    public void Dispose() => Directory.Delete(this.directory, true);

    [Theory]
    [MemberData(nameof(Rows))]
    public void MovesTellWhatStandsAndLoseNoText(string kind, Event act, string outcome, string problem, string text, string kept, bool excludes)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || !excludes, Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, kind == "make" ? null : Old, kind == "delete" ? null : New, excludes);
        var moves = 0;
        writer.BeforeAway = () =>
        {
            switch (act)
            {
                case Event.ReplacesBefore or Event.ReplacesBeforeAndMakesBetween or Event.ReplacesBeforeAndTheMoveBackFails:
                    File.WriteAllText(path + ".own", User);
                    File.Move(path + ".own", path, true);
                    break;
                case Event.DeletesAndMakesBefore:
                    File.Delete(path);
                    File.WriteAllText(path, User);
                    break;
                case Event.DeletesBefore:
                    File.Delete(path);
                    break;
                case Event.TheMoveAwayFails:
                    throw new IOException("The host fails.");
            }
        };
        writer.AfterAway = () =>
        {
            if (act == Event.MakesOnceItIsAway)
            {
                File.WriteAllText(path, User);
            }
            else if (act == Event.DeletesWhatWasTaken)
            {
                Array.ForEach(Directory.GetFiles(this.directory, "*.old"), File.Delete);
            }
        };
        writer.BeforeIn = _ =>
        {
            moves++;
            switch (act)
            {
                case Event.MakesBetween or Event.ReplacesBeforeAndMakesBetween when moves == 1:
                    File.WriteAllText(path, act == Event.MakesBetween ? User : Third);
                    break;
                case Event.MakesTheSameBetween when moves == 1:
                    File.WriteAllText(path, New);
                    break;
                case Event.TheMoveInFails when moves == 1:
                case Event.BothMovesInFail or Event.ReplacesBeforeAndTheMoveBackFails:
                    throw new IOException("The host fails.");
                case Event.TheMoveInFailsAndAnotherMakes:
                    File.WriteAllText(path, User);
                    throw new IOException("The host fails.");
                case Event.AnUnexpectedFailure when moves == 1:
                    throw new InvalidOperationException("Nobody expected it.");
            }
        };
        writer.AfterIn = () =>
        {
            if (act == Event.SavesAfter)
            {
                File.WriteAllText(path, User);
            }
            else if (act == Event.TheMoveInIsDoneAndFails && moves == 1)
            {
                throw new IOException("The host fails.");
            }
        };

        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        var result = writer.Write();
        Assert.Equal((outcome, problem), (result.Outcome.ToString(), result.Problem.ToString()));
        Assert.Equal(text, TextOf(path));
        Assert.Equal(kept.Length == 0 ? [] : kept.Split('|'), writer.Kept.Select(TextOf));
        Assert.Equal(result is not { Outcome: WriteOutcome.Written, Problem: WriteProblem.None }, result.Standing is not null);

        // Where the old file went, whether it is still there or not.
        Assert.Equal(outcome == "Missing" || writer.Kept.Any(static x => x.EndsWith(".old", StringComparison.Ordinal)), result.Moved is not null);
        Assert.Equal(writer.Kept.Where(static x => x.EndsWith(".old", StringComparison.Ordinal)), new[] { result.Moved! }.Where(File.Exists));
        writer.Dispose();
        Assert.Equal(writer.Kept.Length + (text == "-" ? 0 : 1), Directory.GetFiles(this.directory).Length);
    }

    // In place: only the text changes. Meanwhile nobody else reads, writes, moves or deletes the file, and the old text lies beside it, whole.
    [Theory]
    [InlineData(New)]
    [InlineData("N")]
    [InlineData("")]
    public void AReplacementInPlaceChangesTheTextAlone(string text)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text, true);
        File.CreateHardLink(path + ".link", path);
        File.WriteAllText(path + ":note", "kept");
        File.SetCreationTimeUtc(path, new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.Archive);
        var own = new FileSecurity(path, AccessControlSections.Access);
        own.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Read, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(own);
        var was = Facts();
        var resized = 0;
        writer.BeforeResize = file =>
        {
            resized++;
            Assert.True(FileFailures.IsSharingFailure(DiskReader.Read(InputKey.File(path)).Failure!.Exception));
            Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            Assert.Equal(Old, TextOf(Assert.Single(Directory.GetFiles(this.directory, "*.old"))));
            Assert.All(Ways, x => Assert.False(Save(path, x, false, out _)));
        };
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        Assert.Equal(new(WriteOutcome.Written), writer.Write());
        Assert.Equal(text.Length > Old.Length ? 2 : 1, resized);
        Assert.Equal((text, text, was), (TextOf(path), TextOf(path + ".link"), Facts()));
        Assert.Empty(writer.Kept);

        string Facts() => $"{File.GetCreationTimeUtc(path):O} {File.GetAttributes(path)} {File.ReadAllText(path + ":note")} {new FileSecurity(path, AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access)}";
    }

    // Through the handle by which it was compared a file is deleted, which until then nobody else reads, writes, moves or deletes; another name of it keeps the text.
    [Fact]
    public void ADeletionIsOfTheFileThatWasCompared()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, null, true);
        File.CreateHardLink(path + ".link", path);
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        Assert.Throws<IOException>(() => File.Move(path, path + ".renamed"));
        Assert.All(Ways, x => Assert.False(Save(path, x, false, out _)));
        Array.ForEach(Directory.GetFiles(this.directory, "*.own"), File.Delete);
        Assert.Equal(new(WriteOutcome.Written), writer.Write());
        Assert.Equal(("-", Old), (TextOf(path), TextOf(path + ".link")));
        Assert.Equal([path + ".link"], Directory.GetFiles(this.directory));
        Assert.Empty(writer.Kept);
    }

    // What the host refuses to delete stands as it was. A file can become read-only while others are shut out of it.
    [Fact]
    public void WhatIsNotDeletedStandsAsItWas()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, null, true);
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var result = writer.Write();
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.Failed), (result.Outcome, result.Problem));
        Assert.Equal(Old, TextOf(path));
        Assert.Equal([path], Directory.GetFiles(this.directory));
    }

    // The user gives the document another name while it is deleted: either the deletion finds it gone, or the user is refused. A move by name took the file that it had
    // opened, under its new name too, in three rounds of a hundred.
    [Fact]
    public void ARenamedDocumentIsNotDeleted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var random = new Random(1945);
        for (var round = 0; round < 150; round++)
        {
            var path = Path.Combine(this.directory, $"{round}.kimi");
            using var writer = Writer(path, Old, null, true);
            var (theirs, ready, go, renamed) = (random.Next(3000), false, false, false);
            var user = new Thread(() =>
            {
                Volatile.Write(ref ready, true);
                SpinWait.SpinUntil(() => Volatile.Read(ref go));
                Thread.SpinWait(theirs);
                try
                {
                    File.Move(path, path + ".renamed");
                    renamed = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            });
            user.Start();
            SpinWait.SpinUntil(() => Volatile.Read(ref ready));
            Assert.Null(writer.Prepare());
            Volatile.Write(ref go, true);
            var result = writer.Hold() ?? writer.Write();
            user.Join();
            Assert.Equal(renamed ? (WriteOutcome.NotWritten, Old) : (WriteOutcome.Written, "-"), (result.Outcome, TextOf(path + ".renamed")));
        }
    }

    // A comparison that did not come to its end says nothing of the document, which is then not written.
    [Theory]
    [InlineData(New)]
    [InlineData(null)]
    public void AComparisonThatFailsIsNotAsItWas(string? text)
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text, OperatingSystem.IsWindows());
        Assert.Null(writer.Prepare());
        writer.Asked = static () => throw new InvalidOperationException();
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.Failed), writer.Hold() is { } told ? (told.Outcome, told.Problem) : default);
        writer.Asked = null;
        Assert.Equal(Old, TextOf(path));
    }

    // The drive of a new document is gone: its folder is sought up to the root, and no further.
    [Fact]
    public void ANewDocumentOnAMissingDriveIsNotBegun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Another system has one root.");
        var letter = Enumerable.Range('D', 23).Select(static x => $"{(char)x}:\\").First(static x => !Directory.Exists(x) && !DriveInfo.GetDrives().Any(y => y.Name == x));
        using var writer = new DiskWriter(letter + "App\\A.kimi", DiskReader.Absent(letter + "App\\A.kimi"), StateOf(letter + "App\\A.kimi", New));
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.Failed), writer.Prepare() is { } told ? (told.Outcome, told.Problem) : default);
    }

    // A failure of the host while a file is written in place: the old text goes back through the same handle, and where that fails too it stays beside the document.
    [Theory]
    [InlineData(New, 1, "NotWritten")]
    [InlineData(New, 2, "NotWritten")]
    [InlineData("N", 1, "NotWritten")]
    [InlineData(New, -2, "NotKnown")]
    [InlineData("N", -1, "NotKnown")]
    public void WhatFailsInPlaceIsWrittenBack(string text, int call, string outcome)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text, true);
        var calls = 0;
        writer.BeforeResize = file =>
        {
            calls++;
            if (calls == 1 && text.Length > Old.Length)
            {
                // A full disk is met before a byte is changed.
                var there = new byte[file.Length];
                file.Position = 0;
                file.ReadExactly(there);
                Assert.Equal(Old, Encoding.UTF8.GetString(there));
            }

            if (calls == call || (call < 0 && calls >= -call))
            {
                throw new IOException("There is not enough space on the disk.");
            }
        };
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        var result = writer.Write();
        Assert.Equal((outcome, WriteProblem.Failed), (result.Outcome.ToString(), result.Problem));
        Assert.Equal(outcome == "NotKnown" ? [Old] : [], writer.Kept.Select(TextOf));
        Assert.True(outcome == "NotKnown" || TextOf(path) == Old);
    }

    // The move is done, but the host tells a failure and the file cannot be read: that is not known, and the old text stays.
    [Fact]
    public void WhatCannotBeReadAfterAFailureIsNotKnown()
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, New, false);
        FileStream? held = null;
        writer.AfterIn = () =>
        {
            held = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
            throw new IOException("The host fails.");
        };
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        var result = writer.Write();
        held!.Dispose();
        Assert.Equal((WriteOutcome.NotKnown, WriteProblem.InUse), (result.Outcome, result.Problem));
        Assert.Equal(New, TextOf(path));
        Assert.Equal([Old], writer.Kept.Select(TextOf));
    }

    // Another program has taken the name between the two moves and is still writing: its file is left, and the old text stays under the writer's name for it, since
    // nobody can say yet what has taken its place.
    [Fact]
    public void AFileThatIsBeingWrittenIsLeftAndTheOldTextKept()
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, New, false);
        FileStream? user = null;
        writer.BeforeIn = _ => user ??= new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        var result = writer.Write();
        user!.Write(Encoding.UTF8.GetBytes(User));
        user.Dispose();
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.InUse), (result.Outcome, result.Problem));
        Assert.Equal(User, TextOf(path));
        Assert.Equal([Old], writer.Kept.Select(TextOf));
        Assert.EndsWith(".old", Assert.Single(writer.Kept), StringComparison.Ordinal);
    }

    // Before anything is written: what stands instead, and no file of the writer's afterwards.
    [Theory]
    [InlineData("another text", "Changed")]
    [InlineData("the same text at another time", null)]
    [InlineData("gone", "Changed")]
    [InlineData("a folder", "Failed")]
    [InlineData("made meanwhile", "Changed")]
    [InlineData("a folder has the new name", "Failed")]
    public void WhatIsNotAsItWasIsNotBegun(string change, string? problem)
    {
        var path = Path.Combine(this.directory, "A.kimi");
        var make = change is "made meanwhile" or "a folder has the new name";
        var writer = Writer(path, make ? null : Old, New);
        Assert.Null(writer.Prepare());
        switch (change)
        {
            case "another text" or "made meanwhile":
                File.WriteAllText(path, User);
                break;
            case "the same text at another time":
                File.WriteAllText(path, Old);
                break;
            default:
                File.Delete(path);
                if (change != "gone")
                {
                    Directory.CreateDirectory(path);
                }

                break;
        }

        Assert.Equal(problem, writer.Hold()?.Problem.ToString());
        writer.Dispose();
        Assert.Equal(change is "gone" or "a folder" or "a folder has the new name" ? 0 : 1, Directory.GetFiles(this.directory).Length);
    }

    // On the way by moves a document that is gone when it is prepared has nothing to copy and nothing to link: that is no failure of its volume.
    [Theory]
    [InlineData(New)]
    [InlineData(null)]
    public void ADocumentThatIsGoneBeforeItIsPreparedHasChanged(string? text)
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text, false);
        File.Delete(path);
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.Changed), writer.Prepare() is { } told ? (told.Outcome, told.Problem) : default);
        writer.Dispose();
        Assert.Empty(Directory.GetFiles(this.directory));
    }

    // A read-only file would be moved like any other.
    [Theory]
    [InlineData(New)]
    [InlineData(null)]
    public void AReadOnlyDocumentIsNotBegun(string? text)
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            Assert.SkipUnless(new FileInfo(path).IsReadOnly, "This user may write everything.");
            Assert.Equal((WriteOutcome.NotWritten, WriteProblem.ReadOnly), (writer.Prepare()!.Outcome, writer.Prepare()!.Problem));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // A volume without hard links says so before anything is written.
    [Theory]
    [InlineData("replaced", Old, New)]
    [InlineData("made", null, New)]
    [InlineData("deleted, for the way back of its file", Old, null)]
    public void AVolumeWithoutLinksIsFoundFirst(string document, string? before, string? after)
    {
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, before, after, false);
        string? linked = null;
        writer.BeforeLink = file =>
        {
            linked = file;
            throw new IOException("Operation not supported");
        };
        Assert.Equal((document, WriteProblem.NoLinks), (document, writer.Prepare()!.Problem));
        Assert.Equal(before is not null, linked == path); // The file that may have to be brought back is the one that has to take a link.
        writer.Dispose();
        Assert.Equal(before is null ? [] : [path], Directory.GetFiles(this.directory));
    }

    // The folder of a new document is made with it, and not before; its text waits in the nearest folder that is there.
    [Fact]
    public void AMissingFolderIsMadeWithItsDocument()
    {
        var path = Path.Combine(this.directory, "one", "two", "A.kimi");
        using var writer = Writer(path, null, New);
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        Assert.Empty(Directory.GetDirectories(this.directory));
        Assert.Equal(new(WriteOutcome.Written), writer.Write());
        Assert.Equal(New, TextOf(path));
        Assert.Empty(Directory.GetFiles(this.directory));
    }

    // The copy that is moved in has the mode of the old file, which Unix alone has; another hard link keeps the old text.
    [Fact]
    public void AReplacementByMovesKeepsTheMode()
    {
        const UnixFileMode own = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, New, false);
        File.CreateHardLink(path + ".link", path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, own);
        }

        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        Assert.Equal(new(WriteOutcome.Written), writer.Write());
        Assert.Equal((New, Old), (TextOf(path), TextOf(path + ".link")));
        Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(path) == own);
    }

    // A program that shares all, deletion too, and has the document open to write: its writing goes on in the very file, before, during and after the move.
    [Theory]
    [InlineData(New)]
    [InlineData(null)]
    public void AProgramThatIsWritingKeepsItsFile(string? text)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using (var early = Open())
        using (var refused = Writer(path, null, text, false, Old))
        {
            // Open before the comparison of all documents: nothing is begun.
            Assert.Equal(WriteProblem.InUse, (refused.Prepare() ?? refused.Hold())!.Problem);
        }

        using var writer = Writer(path, Old, text, false);
        FileStream? user = null;
        writer.BeforeAway = () =>
        {
            user ??= Open();
            Say("1");
        };
        writer.AfterAway = () => Say("2");
        writer.BeforeIn = _ => Say("3");
        Assert.Null(writer.Prepare());
        Assert.Null(writer.Hold());
        var result = writer.Write();
        Say("4");
        user!.Dispose();
        Assert.Equal((WriteOutcome.NotWritten, WriteProblem.InUse), (result.Outcome, result.Problem));
        Assert.Equal(Old + "1234", TextOf(path));
        Assert.Equal([path], Directory.GetFiles(this.directory));

        FileStream Open()
        {
            var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            file.Position = file.Length;
            return file;
        }

        void Say(string word)
        {
            user!.Write(Encoding.UTF8.GetBytes(word));
            user.Flush();
        }
    }

    // A program that has the file open, even only to read and sharing all: waited for while it is short, and told when it is not, before anything is written or deleted.
    [Theory]
    [InlineData(New, true)]
    [InlineData(New, false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public void AFileInUseIsTriedAgain(string? text, bool released)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Shared);
        var path = Path.Combine(this.directory, "A.kimi");
        using var writer = Writer(path, Old, text, true);
        Assert.Null(writer.Prepare());
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var tries = 0;

        // Each try to open the file asks which way it goes.
        writer.Asked = () =>
        {
            if (++tries == 3 && released)
            {
                reader.Dispose();
            }
        };
        var held = writer.Hold();
        writer.Asked = null;
        var result = held ?? writer.Write();
        writer.Dispose();
        reader.Dispose();
        Assert.Equal(released ? (WriteOutcome.Written, WriteProblem.None) : (WriteOutcome.NotWritten, WriteProblem.InUse), (result.Outcome, result.Problem));
        Assert.Equal(released ? 3 : 10, tries);
        Assert.Equal(!released ? Old : text ?? "-", TextOf(path));
        Assert.Equal(released && text is null ? [] : [path], Directory.GetFiles(this.directory));
    }

    // The user saves once, at any moment around the writing and in each way in which programs save. However the two meet, the user's text is the document's
    // afterwards, or in a file that the writer names. File.Replace with a backup lost it in about one round of ten.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoTextOfAnotherProgramIsLost(bool excludes)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || !excludes, Shared);
        var ways = OperatingSystem.IsWindows() ? Ways : Ways[..^1];
        var random = new Random(1945);
        for (var round = 0; round < 100; round++)
        {
            var folder = Directory.CreateDirectory(Path.Combine(this.directory, $"{round}")).FullName;
            var path = Path.Combine(folder, "A.kimi");
            var way = ways[round % ways.Length];
            using var writer = Writer(path, Old, round % 7 == 6 ? null : New, excludes);
            var (theirs, ours, ready, ended, tries) = (random.Next(20000), random.Next(5000), false, false, 0);
            Exception? last = null;
            var user = new Thread(() =>
            {
                Volatile.Write(ref ready, true);
                Thread.SpinWait(theirs);

                // Once the writer has ended nothing is in the user's way for long.
                while (tries < 1000 && !Save(path, way, round % 7 == 6, out last))
                {
                    if (Volatile.Read(ref ended))
                    {
                        tries++;
                        Thread.Sleep(1);
                    }
                }
            });
            user.Start();
            SpinWait.SpinUntil(() => Volatile.Read(ref ready));
            Thread.SpinWait(ours);
            var result = writer.Prepare() ?? writer.Hold() ?? writer.Write();
            writer.Dispose();
            Volatile.Write(ref ended, true);
            user.Join();
            Assert.True(tries < 1000, $"{round}, {way}: the user could not save: {last}");
            Assert.True(
                TextOf(path) == User || writer.Kept.Any(static x => TextOf(x) == User),
                $"{round}, {way}: lost after {result}; {string.Join(", ", Directory.GetFiles(folder).Select(static x => $"{Path.GetFileName(x)} '{TextOf(x)}'"))}");
        }
    }

    private static bool Save(string path, string way, bool deleted, out Exception? failure)
    {
        var own = path + ".own";
        try
        {
            switch (way)
            {
                case "move over":
                    File.WriteAllText(own, User);
                    File.Move(own, path, true);
                    break;
                case "replace" when !deleted:
                    File.WriteAllText(own, User);
                    File.Replace(own, path, null);
                    break;
                case "move away and make":
                    File.Delete(path + "~");
                    if (File.Exists(path))
                    {
                        File.Move(path, path + "~");
                    }

                    Make();
                    break;
                case "in place" when !deleted:
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    {
                        file.SetLength(0);
                        file.Write(Encoding.UTF8.GetBytes(User));
                    }

                    break;
                default:
                    File.Delete(path);
                    Make();
                    break;
            }

            failure = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failure = ex;
            return false;
        }

        void Make()
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            file.Write(Encoding.UTF8.GetBytes(User));
        }
    }

    private static string TextOf(string path) => File.Exists(path) ? Encoding.UTF8.GetString(File.ReadAllBytes(path)) : "-";

    // The document as the disk has it, and a writer that brings it to another state.
    private static MeddledWriter Writer(string path, string? old, string? text, bool? excludes = null, string? before = null)
    {
        if (old is not null)
        {
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(old));
        }

        return new(path, StateOf(path, before ?? old), StateOf(path, text), excludes ?? OperatingSystem.IsWindows());
    }

    private static InputState StateOf(string path, string? text)
        => text is null ? DiskReader.Absent(path) : new() { Content = text.StartsWith('\uFEFF') ? SourceContent.FromText(text[1..], true) : SourceContent.FromText(text, false) };

    // A writer among whose steps another program, or a failure of the host, comes.
    internal sealed class MeddledWriter(string path, InputState before, InputState after, bool excludes) : DiskWriter(path, before, after)
    {
        public Action? Asked { get; set; }

        public Action<string>? BeforeLink { get; set; }

        public Action? BeforeAway { get; set; }

        public Action? AfterAway { get; set; }

        public Action<string>? BeforeIn { get; set; }

        public Action? AfterIn { get; set; }

        public Action<FileStream>? BeforeResize { get; set; }

        protected override bool Excludes
        {
            get
            {
                this.Asked?.Invoke();
                return excludes;
            }
        }

        protected override void Resize(FileStream file, long length)
        {
            this.BeforeResize?.Invoke(file);
            base.Resize(file, length);
        }

        protected override void Delete(FileStream file)
        {
            this.BeforeAway?.Invoke();
            base.Delete(file);
        }

        protected override void Link(string file, string name)
        {
            this.BeforeLink?.Invoke(file);
            base.Link(file, name);
        }

        protected override void MoveAway()
        {
            this.BeforeAway?.Invoke();
            base.MoveAway();
            this.AfterAway?.Invoke();
        }

        protected override void MoveIn(string file)
        {
            this.BeforeIn?.Invoke(file);
            base.MoveIn(file);
            this.AfterIn?.Invoke();
        }
    }
}
