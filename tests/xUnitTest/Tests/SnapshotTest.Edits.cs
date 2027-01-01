// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Text;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.5: edits of a state, decided on it (ChangeSet) and made in memory (Session.Prepare): what a text becomes, what may be edited, and what is refused.
public sealed partial class SnapshotTest
{
    private const string Japanese = "// 日本 😀\nlet a = \"😀\"\n";

    // Only the place changes. It is found whatever the line ends of both are, never inside a CRLF; the new text's become the document's first, else LF; and what
    // stood there is told in whole lines.
    [Theory]
    [InlineData("a\nb\n", "b", "c", "a\nc\n", "1:0-1:1|b\\n|c\\n")]
    [InlineData("a\r\nb\r\nc\r\n", "a\nb", "x\ny", "x\r\ny\r\nc\r\n", "0:0-1:1|a\\r\\nb\\r\\n|x\\r\\ny\\r\\n")]
    [InlineData("a\rb\r", "a\r\nb", "x\ny", "x\ry\r", "0:0-1:1|a\\rb\\r|x\\ry\\r")]
    [InlineData("a\nb\r\nc\r", "b\nc", "x\r\ny", "a\nx\ny\r", "1:0-2:1|b\\r\\nc\\r|x\\ny\\r")]
    [InlineData("a\r\nb", "\nb", "\n\nb", "a\r\n\r\nb", "0:1-1:1||\\r\\n")]
    [InlineData("a\r\nb\r\n", "a\n", "", "b\r\n", "0:0-1:0|a\\r\\n|")]
    [InlineData("  a\nb\nc\n", "a\n", "", "  b\nc\n", "0:2-1:0|  a\\nb\\n|  b\\n")]
    [InlineData("  a\nb\nc\n", "a\n", "x", "  xb\nc\n", "0:2-1:0|  a\\nb\\n|  xb\\n")]
    [InlineData("  a\nb\nc\n", "a\n", "x\n", "  x\nb\nc\n", "0:2-1:0|  a\\n|  x\\n")]
    [InlineData("a\nb", "a\nb", "", "", "0:0-1:1|a\\nb|")]
    [InlineData("one", "one", "a\r\nb\rc\n", "a\nb\nc\n", "0:0-0:3|one|a\\nb\\nc\\n")]
    [InlineData("a\r\n\r\nb", "\n\n", "\n", "a\r\nb", "0:1-2:0|\\r\\n|")]
    [InlineData("a\r\n\r\nb", "\n\n", "", "ab", "0:1-2:0|a\\r\\n\\r\\nb|ab")]
    [InlineData(Japanese, "\"😀\"", "\"語\"", "// 日本 😀\nlet a = \"語\"\n", "1:8-1:12|let a = \"😀\"\\n|let a = \"語\"\\n")]
    [InlineData("a\u2028b\nc", "b\nc", "d", "a\u2028d", "0:2-1:1|a\u2028b\\nc|a\u2028d")]
    [InlineData("let a = 1", "a = 1", "a = 1", "let a = 1", "0:4-0:9||")]
    public void AQuotationIsReplacedInItsPlace(string text, string quotation, string given, string expected, string told)
    {
        foreach (var mark in (string[])[string.Empty, "\uFEFF"])
        {
            var (session, state) = this.Edited("main.kimi", Encoding.UTF8.GetBytes(mark + text));
            var (changes, candidate) = session.Prepare(state, [new DocumentEdit.Replace(this.In("main.kimi"), quotation, given)]);
            Assert.Empty(changes.Failures);
            Assert.Equal(Encoding.UTF8.GetBytes(mark + expected), candidate!.States[InputKey.File(this.In("main.kimi"))].Content!.GetBytes());
            var part = Assert.Single(Assert.Single(changes.Changes).Parts());
            Assert.Equal(told, $"{Ranged(part.At!.Value)}|{Shown(part.Taken?.Text)}|{Shown(part.Given?.Text)}");
            Assert.Equal(text == expected ? DocumentChange.Unchanged : DocumentChange.Edited, part.Change);
            Assert.Equal(text == expected, ReferenceEquals(state, candidate));
        }
    }

    // A place is there exactly once, or the edit fails with all of the places: overlapping ones, too, and none is near enough.
    [Theory]
    [InlineData("aaa", "aa", "0:0-0:2 0:1-0:3")]
    [InlineData("\r\n\r\n\r\n", "\n\n", "0:0-2:0 1:0-3:0")]
    [InlineData("i32\ri32\r\ni32", "i32", "0:0-0:3 1:0-1:3 2:0-2:3")]
    [InlineData("a b", "a  b", "")]
    [InlineData("a\u2028b", "a\nb", "")]
    [InlineData("A", "a", "")]
    [InlineData("", "a", "")]
    public void AQuotationThatIsNotThereOnceIsNoPlace(string text, string quotation, string places)
    {
        var (session, state) = this.Edited("main.kimi", Encoding.UTF8.GetBytes("\uFEFF" + text));
        var (changes, candidate) = session.Prepare(state, [new DocumentEdit.Replace(this.In("main.kimi"), quotation, "x")]);
        Assert.Null(candidate);
        Assert.Empty(changes.Changes);
        var failure = Assert.Single(changes.Failures);
        Assert.Equal(places.Length == 0 ? EditReason.NoPlace : EditReason.SeveralPlaces, failure.Reason);
        Assert.Equal(places, string.Join(' ', failure.Places!.Select(static x => Ranged(x.Range))));
        Assert.Equal((failure.Places!.Length, new SourcePosition(0, 0)), (failure.Found, failure.Searched!.Value.Start));
        Assert.All(failure.Places!, static x => Assert.Equal(x.Range.Start.Line + 1, x.Line.Line));
    }

    // The places found are those of a plain search in the text with one kind of line end, in random texts of few characters.
    [Fact]
    public void AQuotationIsFoundWhereAPlainSearchFindsIt()
    {
        string[] pieces = ["a", "b", "\r", "\n", "\r\n", "日", "😀", "\u2028", " "];
        var random = new Random(20270101);
        var found = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var (text, quotation) = (Random(random.Next(0, 14)), Random(random.Next(1, 4)));
            var expected = new List<(int Start, int End)>();
            var plain = Plain(text, out var offsets);
            var searched = Plain(quotation, out _);
            for (var at = 0; at + searched.Length <= plain.Length; at++)
            {
                if (plain.AsSpan(at, searched.Length).SequenceEqual(searched))
                {
                    expected.Add((offsets[at], offsets[at + searched.Length]));
                }
            }

            Assert.Equal(expected, TextEdits.Find(new(string.Empty, text), quotation).Select(static x => (x.Start, x.End)));
            found += expected.Count == 0 ? 0 : 1;
        }

        Assert.InRange(found, 5_000, 15_000);

        string Random(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => pieces[random.Next(pieces.Length)]));

        static string Plain(string text, out List<int> offsets)
        {
            var plain = new StringBuilder();
            offsets = [];
            for (var i = 0; i < text.Length; i++)
            {
                offsets.Add(i);
                plain.Append(text[i] == '\r' ? '\n' : text[i]);
                i += text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 1 : 0;
            }

            offsets.Add(text.Length);
            return plain.ToString();
        }
    }

    // Settled design 6.1: places are the base's, whatever the order of the edits; insertions at one place stand in the order in which they are asked for; and edits
    // of neighboring lines are told as one part, others by themselves.
    [Fact]
    public void EditsOfOneDocumentAreMadeAtTheBasesPlaces()
    {
        var (session, state) = this.Edited("main.kimi", "one\ntwo\nthree\nfour\nfive\n"u8.ToArray());
        var main = this.In("main.kimi");
        DocumentEdit[] edits =
        [
            new DocumentEdit.Replace(main, "five", "5"),
            new DocumentEdit.Splice(main, new(4, 3), "2"),
            new DocumentEdit.Splice(main, new(4, 0), "a"),
            new DocumentEdit.Splice(main, new(7, 0), "c"),
            new DocumentEdit.Splice(main, new(4, 0), "b"),
            new DocumentEdit.Splice(main, new(8, 0), "x\r\n"),
        ];
        var (changes, candidate) = session.Prepare(state, edits);
        Assert.Equal("one\nab2c\nx\nthree\nfour\n5\n", Encoding.UTF8.GetString(candidate!.States[InputKey.File(main)].Content!.GetBytes()));
        Assert.Equal(["1:0-2:0|two\\n|ab2c\\nx\\n", "4:0-4:4|five\\n|5\\n"], Assert.Single(changes.Changes).Parts().Select(static x => $"{Ranged(x.At!.Value)}|{Shown(x.Taken?.Text)}|{Shown(x.Given?.Text)}"));

        // A line that is only added takes none.
        Assert.Equal("0:0-0:0|-|x\\n", Told(new DocumentEdit.Splice(main, new(0, 0), "x\n")));
        Assert.Equal("5:0-5:0|-|x", Told(new DocumentEdit.Splice(main, new(24, 0), "x")));

        string Told(DocumentEdit edit) => string.Join(' ', Assert.Single(session.Prepare(state, [edit]).Changes.Changes).Parts().Select(static x => $"{Ranged(x.At!.Value)}|{(x.Taken is null ? "-" : Shown(x.Taken.Text))}|{(x.Given is null ? "-" : Shown(x.Given.Text))}"));
    }

    // A repair may edit several documents and several places of one, each by the number that its own unit's table has for the document, whatever another table
    // says there; the texts take the document's line ends, as any edit's do.
    [Fact]
    public void ARepairsEditsAreThoseOfItsUnitsSources()
    {
        var (session, state) = this.Edited("main.kimi", "one\r\ntwo\r\n"u8.ToArray());
        var (main, more) = (this.In("main.kimi"), this.In("more.kimi"));
        state = session.Prepare(state, [new DocumentEdit.Create(more, "1\n2\n")]).Candidate!;
        var repair = new RepairCandidate("Repair.InsertToken", "x", null, [new(1, new(0, 1), null, "("), new(0, new(0, 0), null, "a\n"), new(0, new(5, 3), null, "b")], [], []);
        Assert.Equal(("a\r\none\r\nb\r\n", "(\n2\n"), Made([new(main.Value, true, null), new(more.Value, true, null)]));
        Assert.Equal([EditReason.DependencyFile], session.Prepare(state, DocumentEdit.Of(repair, [new(main.Value, true, null), new("compiler://Kimi/Array.kimi", true, null)])).Changes.Failures.Select(static x => x.Reason));

        (string, string) Made(CheckSourceEntry[] sources)
        {
            var candidate = session.Prepare(state, DocumentEdit.Of(repair, sources)).Candidate!;
            return (Text(main), Text(more));

            string Text(SourceIdentity file) => Encoding.UTF8.GetString(candidate.States[InputKey.File(file)].Content!.GetBytes());
        }
    }

    // Told are the lines that differ, from the line of the base at which they begin; the equal ones at both ends are not. An empty document is told as one, and
    // where only the kind of line ends or the mark differs, no line is.
    [Theory]
    [InlineData("1\n2\n3\n", "1\nx\n3\n", "1|2\\n|x\\n")]
    [InlineData("1\n2\n", "1\n2\nx\n", "2|-|x\\n")]
    [InlineData("1\n1\n1\n", "1\n1\n", "2|1\\n|-")]
    [InlineData("1\n1\n", "1\n1\n1\n", "2|-|1\\n")]
    [InlineData("1\n2", "1\n2\n", "1|2|2\\n")]
    [InlineData("1\r\n2\n3\r\n", "1\n2\nx\n", "2|3\\r\\n|x\\r\\n")]
    [InlineData("1\r\n2\n", "1\n2\n", "2|-|-")]
    [InlineData("", "1", "0||1")]
    [InlineData("1\n", "", "0|1\\n|")]
    public void TheEqualLinesAtBothEndsAreNotTold(string text, string written, string told)
    {
        var (session, state) = this.Edited("main.kimi", Encoding.UTF8.GetBytes("\uFEFF" + text));
        session.Hold(state);
        var main = this.In("main.kimi");
        Assert.Equal(told, Told(session.Prepare(state, [new DocumentEdit.Write(main, written)])));

        // The same document without its mark.
        var other = session.Prepare(session.Prepare(state, [new DocumentEdit.Delete(main)]).Candidate!, [new DocumentEdit.Create(main, text)]).Candidate!;
        Assert.EndsWith("|-|-", Told(session.Prepare(other, [new DocumentEdit.Restore(main, state)])), StringComparison.Ordinal);

        static string Told((ChangeSet Changes, Snapshot? Candidate) made)
        {
            var part = Assert.Single(Assert.Single(made.Changes.Changes).Parts());
            Assert.Equal(DocumentChange.ReplacedWhole, part.Change);
            return $"{part.Line}|{(part.Taken is null ? "-" : Shown(part.Taken.Text))}|{(part.Given is null ? "-" : Shown(part.Given.Text))}";
        }
    }

    // Edits that do not go together, and a text that no file can hold, are no change; each is told with the edit with which it collides.
    [Fact]
    public void EditsThatDoNotGoTogetherAreRefused()
    {
        var (session, state) = this.Edited("main.kimi", "a😀bcd"u8.ToArray());
        var main = this.In("main.kimi");
        Assert.Equal("2 Overlap 1", Failed(new DocumentEdit.Replace(main, "bc", "x"), new DocumentEdit.Replace(main, "cd", "y")));
        Assert.Equal("1 Overlap 2", Failed(new DocumentEdit.Replace(main, "cd", "x"), new DocumentEdit.Replace(main, "bc", "y")));
        Assert.Equal("2 Overlap 1, 3 Overlap 1", Failed(new DocumentEdit.Replace(main, "bcd", "x"), new DocumentEdit.Replace(main, "b", "y"), new DocumentEdit.Replace(main, "d", "z")));
        Assert.Equal("2 Overlap 1", Failed(new DocumentEdit.Replace(main, "bcd", "x"), new DocumentEdit.Splice(main, new(4, 0), "y")));
        Assert.Equal("2 Overlap 1", Failed(new DocumentEdit.Replace(main, "b", "x"), new DocumentEdit.Replace(main, "b", "x")));
        Assert.Equal("2 EditedTwice 1", Failed(new DocumentEdit.Write(main, "x"), new DocumentEdit.Replace(main, "b", "y")));
        Assert.Equal("3 EditedTwice 1", Failed(new DocumentEdit.Replace(main, "b", "y"), new DocumentEdit.Replace(main, "c", "y"), new DocumentEdit.Delete(main)));
        Assert.Equal("2 EditedTwice 1", Failed(new DocumentEdit.Delete(main), new DocumentEdit.Restore(main, state)));
        Assert.Equal("1 SplitCharacter 0", Failed(new DocumentEdit.Splice(main, new(1, 1), "x")));
        Assert.Equal("1 SplitCharacter 0", Failed(new DocumentEdit.Splice(main, new(2, 1), "x")));
        Assert.Equal("1 SplitCharacter 0", Failed(new DocumentEdit.Write(main, "\uD83D")));
        Assert.Equal("2 SplitCharacter 0", Failed(new DocumentEdit.Replace(main, "b", "x"), new DocumentEdit.Create(this.In("new.kimi"), "\uDE00")));

        // Every edit that fails by itself is told, and what the others do together is not asked then.
        Assert.Equal("1 NoPlace 0, 3 NotThere 0, 4 AlreadyThere 0", Failed(new DocumentEdit.Replace(main, "z", string.Empty), new DocumentEdit.Delete(main), new DocumentEdit.Delete(this.In("new.kimi")), new DocumentEdit.Create(main, string.Empty)));

        string Failed(params DocumentEdit[] edits)
        {
            var (changes, candidate) = session.Prepare(state, edits);
            Assert.Null(candidate);
            Assert.Empty(changes.Changes);
            return string.Join(", ", changes.Failures.Select(static x => $"{x.Edit} {x.Reason} {x.Other}"));
        }
    }

    // A whole text takes the mark and the first line end of what stood there; U+FEFF at its beginning is the mark, which the document has or not. A new one, and
    // one over what cannot be read, is as written. What is no UTF-8 takes no edit of a part, and says nothing of its line ends.
    [Theory]
    [InlineData("b:x\r\ny", "a\nb\rc\r\n", "a\r\nb\r\nc\r\n")]
    [InlineData("b:\uFEFFx\ny", "\uFEFFa\r\nb", "\uFEFFa\nb")]
    [InlineData("b:\uFEFFx", "a\r\nb", "\uFEFFa\nb")]
    [InlineData("b:x", "\uFEFFa", "a")]
    [InlineData("b:", "a\r\n", "a\n")]
    [InlineData("utf16", "a\nb\r\n", "a\nb\r\n")]
    [InlineData("marked", "a\n", "\uFEFFa\n")]
    [InlineData("unread", "\uFEFFa\r\n\nb", "\uFEFFa\r\n\nb")]
    public void AWholeTextKeepsTheDocumentsMarkAndLineEnd(string before, string written, string expected)
    {
        byte[] bytes = before switch { "utf16" => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\nb")], "marked" => [0xEF, 0xBB, 0xBF, 0xFF], "unread" => [], _ => Encoding.UTF8.GetBytes(before[2..]) };
        var (session, state) = this.Edited("main.kimi", bytes);
        var main = this.In("main.kimi");
        state = before == "unread" ? Close(state.Input.Value, TestInputs.Failing(main.Value, new UnauthorizedAccessException("denied"))) : state;
        var (changes, candidate) = session.Prepare(state, [new DocumentEdit.Write(main, written)]);
        Assert.Equal(Encoding.UTF8.GetBytes(expected), candidate!.States[InputKey.File(main)].Content!.GetBytes());
        var part = Assert.Single(Assert.Single(changes.Changes).Parts());
        Assert.Equal((DocumentChange.ReplacedWhole, null, before.StartsWith("b:", StringComparison.Ordinal)), (part.Change, part.At, part.Taken!.Text is not null));

        Assert.Equal(before switch { "unread" => "NotRead", "utf16" or "marked" => "NotUtf8", "b:" => "NoPlace", _ => null }, Refused(session, state, new DocumentEdit.Replace(main, "x", "y"))?.ToString());
        if (before == "unread")
        {
            Assert.Equal(EditReason.AlreadyThere, Refused(session, state, new DocumentEdit.Create(main, "x")));
            Assert.Equal(EditReason.NotRead, Refused(session, state, new DocumentEdit.Delete(main)));
            Assert.Equal(EditReason.NotReadThere, Refused(session, candidate, new DocumentEdit.Restore(main, state)));
        }
    }

    // What may be edited: the project's own sources in its folder, by the state and not by the disk; each other thing is refused by what it is.
    [Theory]
    [InlineData("main.kimi", null)]
    [InlineData("sub/in.kimi", null)]
    [InlineData("App.kimiproj", "ProjectOrLockFile")]
    [InlineData("App.kimi.lock.json", "ProjectOrLockFile")]
    [InlineData("../Lib/lib.kimi", "DependencyFile")]
    [InlineData("../Lib/Lib.kimiproj", "DependencyFile")]
    [InlineData("../Lib/new.kimi", "DependencyFile")]
    [InlineData("../out.kimi", "OutsideTheProject")]
    [InlineData("../Other/x.kimi", "OutsideTheProject")]
    [InlineData("sub/other.kimi", "NoSource")]
    [InlineData("notes.txt", "NoSource")]
    [InlineData("Other.kimiproj", "NoSource")]
    [InlineData(".", "OutsideTheProject")]
    public void OnlyTheProjectsOwnSourcesAreEdited(string file, string? reason)
    {
        this.WriteProject("Lib", LibIdentity, ("lib.kimi", Valid));
        var project = this.WriteProject("App", $"Dependencies={{{Lib}}} TestSources={{\"sub/in.kimi\" \"../out.kimi\"}}", ("main.kimi", Valid), ("sub/in.kimi", Tests), ("sub/other.kimi", Valid), ("notes.txt", "x"), ("Other.kimiproj", "x"));
        this.Write("out.kimi", Tests);
        this.WriteLock(project);
        var session = new Session(SourceIdentity.FromPath(project));
        var state = session.Take();
        Directory.Delete(this.directory, true);
        Directory.CreateDirectory(this.directory);
        Assert.Equal(reason, Refused(session, state, new DocumentEdit.Write(this.In(file), Valid))?.ToString());
        Assert.Equal(EditReason.DependencyFile, Refused(session, state, new DocumentEdit.Delete(SourceIdentity.FromPath("compiler://Kimi/Array.kimi"))));
    }

    // Where what belongs to the project is not known, or was not read, nothing may be edited, a new file neither. A lone .kimi is its project's only source, also
    // where it is gone.
    [Fact]
    public void WithoutTheProjectsConfigurationNothingIsEdited()
    {
        foreach (var (settings, reason) in new (string, EditReason?)[] { ("Targets={", EditReason.ProjectNotLoaded), ("TestSources={\"t.kimi\" \"t.kimi\"}", EditReason.ConfigurationRefused), ("Alias={\"\"}", EditReason.ProjectNotLoaded), ("Targets={}", null) })
        {
            var project = this.WriteProject("App", settings, ("main.kimi", Valid));
            var session = new Session(SourceIdentity.FromPath(project));
            var state = session.Take();
            foreach (var edit in new DocumentEdit[] { new DocumentEdit.Write(this.In("main.kimi"), Broken), new DocumentEdit.Create(this.In("new.kimi"), Valid) })
            {
                Assert.Equal(reason, Refused(session, state, edit));
            }
        }

        var lone = new Session(this.In("main.kimi"));
        var there = lone.Take();
        var gone = lone.Prepare(there, [new DocumentEdit.Delete(this.In("main.kimi"))]).Candidate!;
        Assert.Equal(EditReason.SecondFileOfALoneSource, Refused(lone, there, new DocumentEdit.Create(this.In("new.kimi"), Valid)));
        Assert.Contains(lone.CheckUnits(gone, Target, null, false, TestContext.Current.CancellationToken).Document.Units[0].Diagnostics, static x => x.Note!.StartsWith("Source file not found", StringComparison.Ordinal));
        Assert.Same(there, Prepared(lone, there, gone, new DocumentEdit.Create(this.In("main.kimi"), Valid)));
        File.Delete(this.In("main.kimi").Value);
        Assert.Equal(gone.Id, new Session(this.In("main.kimi")).Take().Id);

        static Snapshot Prepared(Session session, Snapshot kept, Snapshot state, DocumentEdit edit)
        {
            session.Hold(kept);
            return session.Prepare(state, [edit]).Candidate!;
        }
    }

    // A file behind a link is elsewhere, and so is one that is a link; the project's own folder may be reached by one.
    [Fact]
    public void AFileBehindALinkIsNotEdited()
    {
        var project = this.WriteProject("App", "TestSources={\"sub/t.kimi\"}", ("main.kimi", Valid));
        this.Write("Else/t.kimi", Tests);
        TestInputs.Link(Path.Combine(this.directory, "App", "sub"), Path.Combine(this.directory, "Else"));
        TestInputs.Link(Path.Combine(this.directory, "Linked"), Path.Combine(this.directory, "App"));
        foreach (var folder in (string[])["App", "Linked"])
        {
            var session = new Session(SourceIdentity.FromPath(Path.Combine(this.directory, folder, "App.kimiproj")));
            var state = session.Take();
            Assert.Equal(EditReason.BehindALink, Refused(session, state, new DocumentEdit.Write(SourceIdentity.FromPath(Path.Combine(this.directory, folder, "sub/t.kimi")), Tests)));
            Assert.Null(Refused(session, state, new DocumentEdit.Write(SourceIdentity.FromPath(Path.Combine(this.directory, folder, "main.kimi")), Broken)));
        }

        Directory.Delete(Path.Combine(this.directory, "App", "sub"));
        Directory.Delete(Path.Combine(this.directory, "Linked"));
        Assert.True(File.Exists(project));
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(this.In("linked.kimi").Value, Path.Combine(this.directory, "Else", "t.kimi"));
            var session = new Session(SourceIdentity.FromPath(project));
            Assert.Equal(EditReason.BehindALink, Refused(session, session.Take(), new DocumentEdit.Write(this.In("linked.kimi"), Valid)));
        }
    }

    // A name is the host's: on Windows two spellings are one file, which is taken, and some names no file can have.
    [Fact]
    public void ANameIsTheHosts()
    {
        this.WriteProject("App", string.Empty, ("Foo.kimi", Valid));
        var session = new Session(this.In("App.kimiproj"));
        var state = session.Take();
        var other = new DocumentEdit.Create(this.In("foo.kimi"), Valid);
        Assert.Equal(OperatingSystem.IsWindows() ? EditReason.AlreadyThere : null, Refused(session, state, other));
        if (OperatingSystem.IsWindows())
        {
            foreach (var name in (string[])["a?.kimi", "aa:b.kimi", "a|.kimi"])
            {
                Assert.Equal((name, EditReason.NoFileName), (name, Refused(session, state, new DocumentEdit.Create(this.In(name), Valid))));
            }

            // The change is told, and the later listing has it, as the folder spells it; a name that is free again is taken as it is written.
            var (changes, edited) = session.Prepare(state, [new DocumentEdit.Write(this.In("FOO.kimi"), Broken)]);
            Assert.Equal("Foo.kimi", Path.GetFileName(Assert.Single(changes.Changes).File.Value));
            var gone = session.Prepare(edited!, [new DocumentEdit.Delete(this.In("fOO.kimi"))]).Candidate!;
            Assert.Equal([this.In("foo.kimi").Value], session.Prepare(gone, [other]).Candidate!.States[InputKey.Listing(Path.GetDirectoryName(this.In("x").Value)!, InputKey.SourcePattern)].Names!);
        }
    }

    // What is not there, never or no more, has no text that could be replaced: it can only be made.
    [Fact]
    public void WhatIsNotThereIsOnlyMade()
    {
        var (session, state) = this.Edited("main.kimi", Encoding.UTF8.GetBytes(Valid));
        var main = this.In("main.kimi");
        foreach (var (without, file) in new[] { (state, this.In("new.kimi")), (session.Prepare(state, [new DocumentEdit.Delete(main)]).Candidate!, main) })
        {
            foreach (var edit in new DocumentEdit[] { new DocumentEdit.Write(file, Valid), new DocumentEdit.Replace(file, "f", "g"), new DocumentEdit.Splice(file, default, "f"), new DocumentEdit.Delete(file) })
            {
                Assert.Equal((edit, EditReason.NotThere), (edit, Refused(session, without, edit)));
            }

            Assert.Null(Refused(session, without, new DocumentEdit.Create(file, Valid)));
        }
    }

    // A document may take what another state of the project has, a content or an absence; not what that state could not read or does not know.
    [Fact]
    public void ADocumentTakesWhatAnotherStateHas()
    {
        var project = this.WriteProject("App", string.Empty, ("main.kimi", Valid));
        var session = new Session(SourceIdentity.FromPath(project));
        var first = session.Take();
        session.Hold(first);
        var (main, more) = (this.In("main.kimi"), this.In("more.kimi"));
        var second = session.Prepare(first, [new DocumentEdit.Write(main, Broken), new DocumentEdit.Create(more, Broken)]).Candidate!;
        var (changes, back) = session.Prepare(second, [new DocumentEdit.Restore(main, first), new DocumentEdit.Restore(more, first)]);
        Assert.Same(first, back);
        Assert.Equal([DocumentChange.ReplacedWhole, DocumentChange.Deleted], changes.Changes.SelectMany(static x => x.Parts()).Select(static x => x.Change));
        Assert.Equal([DocumentChange.Created, DocumentChange.Unchanged], session.Prepare(first, [new DocumentEdit.Restore(more, second), new DocumentEdit.Restore(main, first)]).Changes.Changes.SelectMany(static x => x.Parts()).Select(static x => x.Change));
        var none = session.Prepare(first, [new DocumentEdit.Restore(more, first)]);
        Assert.Equal(DocumentChange.Unchanged, Assert.Single(Assert.Single(none.Changes.Changes).Parts()).Change);
        Assert.Same(first, none.Candidate);

        // A project file that named no tests says nothing of a file in another folder.
        this.WriteProject("App", "TestSources={\"sub/t.kimi\"}", ("sub/t.kimi", Tests));
        var third = session.Take();
        Assert.Equal(EditReason.NotKnownThere, Refused(session, third, new DocumentEdit.Restore(this.In("sub/t.kimi"), first)));

        // What is absent before, too, stays as it was read: here its folder is not there.
        Directory.Delete(Path.GetDirectoryName(this.In("sub/t.kimi").Value)!, true);
        var fourth = session.Take();
        Assert.Same(fourth, session.Prepare(fourth, [new DocumentEdit.Restore(this.In("sub/t.kimi"), fourth)]).Candidate);

        // Of one in its own folder it says by the listing that it is absent; the candidate, whose project names the file, has the absence that a read finds.
        var tests = this.In("t.kimi");
        this.WriteProject("App", "TestSources={\"t.kimi\"}", ("t.kimi", Tests));
        var without = session.Prepare(session.Take(), [new DocumentEdit.Restore(tests, first)]).Candidate!;
        File.Delete(tests.Value);
        Assert.Equal(DiskReader.Read(InputKey.File(tests)).Failure!.Exception.Message, without.States[InputKey.File(tests)].Failure?.Exception.Message);
        Assert.Equal(new Session(SourceIdentity.FromPath(project)).Take().Id, without.Id);
    }

    // SPEC 23.2.2: what a fault of the compiler left out of the base is left out of a candidate, too: its unit is Faulted, never accepted, and what stands there
    // is not known.
    [Fact]
    public void ACandidateOfAFaultedBaseIsFaulted()
    {
        var project = this.WriteProject("App", Tested, ("main.kimi", Broken), ("t.kimi", Tests));
        var state = Close(project, TestInputs.Failing(this.In("t.kimi").Value, new InvalidOperationException("supplier")));
        var session = new Session(state.Input);
        var candidate = session.Prepare(state, [new DocumentEdit.Write(this.In("main.kimi"), Valid)]).Candidate!;
        var document = session.CheckUnits(candidate, Target, null, false, TestContext.Current.CancellationToken).Document;
        Assert.Equal((CheckOutcome.Faulted, false), (document.Outcome, document.Accepted));
        Assert.Equal([(CheckOutcome.Completed, true), (CheckOutcome.Faulted, false)], document.Units.Select(static x => (x.Outcome, x.Accepted)));
        Assert.Equal(EditReason.NotRead, Refused(session, state, new DocumentEdit.Write(this.In("t.kimi"), Tests)));
        Assert.Equal(EditReason.NotRead, Refused(session, state, new DocumentEdit.Create(this.In("t.kimi"), Tests)));
    }

    // SPEC 23.5: a candidate shares every state that it does not change and keeps none that it does: fifty in a chain keep no ancestor and no text of one.
    [Fact]
    public void AChainOfCandidatesKeepsNoAncestor()
    {
        this.WriteProject("App", Tested, ("main.kimi", Valid), ("other.kimi", Valid.Replace("one", "two", StringComparison.Ordinal)), ("t.kimi", Tests));
        var session = new Session(this.In("App.kimiproj"));
        var gone = Chain(session, this.In("main.kimi"), out var last);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Equal(100, gone.Count);
        Assert.DoesNotContain(gone, static x => x.IsAlive);
        Assert.True(session.CheckUnits(last, Target, null, false, TestContext.Current.CancellationToken).Document.Accepted);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<WeakReference> Chain(Session session, SourceIdentity main, out Snapshot last)
        {
            var gone = new List<WeakReference>();
            last = session.Take();
            var other = last.States[InputKey.File(last.Input)];
            for (var i = 0; i < 51; i++)
            {
                var next = session.Prepare(last, [new DocumentEdit.Write(main, $"func one() -> i32 => {i + 2}\n")]).Candidate!;
                Assert.Same(other, next.States[InputKey.File(next.Input)]);
                Assert.True(i % 10 != 0 || session.CheckUnits(next, Target, null, false, TestContext.Current.CancellationToken).Document.Accepted);
                session.Hold(next);
                if (i > 0)
                {
                    gone.Add(new(last));
                    gone.Add(new(last.States[InputKey.File(main)]));
                    session.Release(last);
                }

                last = next;
            }

            return gone;
        }
    }

    private static string Ranged(SourceRange x) => $"{x.Start.Line}:{x.Start.Character}-{x.End.Line}:{x.End.Character}";

    private static string? Shown(string? text) => text?.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    private static EditReason? Refused(Session session, Snapshot state, DocumentEdit edit) => session.Prepare(state, [edit]).Changes.Failures is [var one] ? one.Reason : null;

    // App with one source of these bytes, taken.
    private (Session Session, Snapshot State) Edited(string file, byte[] bytes)
    {
        this.WriteProject("App", string.Empty);
        File.WriteAllBytes(this.In(file).Value, bytes);
        var session = new Session(this.In("App.kimiproj"));
        return (session, session.Take());
    }

    private SourceIdentity In(string file) => SourceIdentity.FromPath(Path.Combine(this.directory, "App", file));
}
