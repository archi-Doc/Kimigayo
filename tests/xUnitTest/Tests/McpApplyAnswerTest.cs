// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.5, settled design 6.4, 6.7 and 9.1: what an AI reads of an `apply`, through the protocol. Every answer is held against the published schema, its size and its other form by the client.
public sealed class McpApplyAnswerTest : IAsyncLifetime
{
    private const string Main = "public group G\n    public func one() -> i32 => 1\n    public func two() -> i32 => 2\n";
    private const string Old = "public group O\n    public func old() -> i32 => 0\n";
    private const string Cart = "public group C\n    public func three() -> i32 => 3\n";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-shop-" + Guid.NewGuid().ToString("N"));
    private readonly McpTestClient client;
    private readonly List<string> numbers = [];

    // What comes between the steps of a document's writer; null for the disk's own.
    private Func<string, InputState, InputState, DiskWriter>? writer;
    private int answers;

    public McpApplyAnswerTest()
    {
        this.client = new(new McpProtocol(Directory.CreateDirectory(this.directory).FullName, (path, before, after) => this.writer?.Invoke(path, before, after) ?? new DiskWriter(path, before, after)).Answer);
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"t.kimi\"}");
        this.Write("main.kimi", Main);
        this.Write("Old.kimi", Old);
        this.Write("t.kimi", "#Test\nfunc works()\n    $expect(G.one() == 1)\n");
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await this.client.DisposeAsync();
        Directory.Delete(this.directory, true);
    }

    // All written: what was done to each, that the files are the candidate, what its checks said, and the request for the candidate that was made from it.
    [Fact]
    public async Task AWholeApplyReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart }, new { document = "Old.kimi", delete = true });
        await this.Edit(s3, new { document = "main.kimi", quote = "=> 1", @new = "=> 2 - 1" });
        Assert.Equal(
            """
            APPLIED: 1 document written, 1 made, 1 deleted. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.
            Answer 4. State #1: the files on the disk now, the same as the candidate of this number; they are not candidate #2, which was made last. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            DOCUMENTS (3) that candidate #1 changes:
            Cart.kimi: made
            Old.kimi: deleted
            main.kimi: written

            CHANGED on the disk since you were last told: none.

            CHECKED (2), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: accepted, 0 errors, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: accepted, 0 errors, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            Candidate #2 was made from it. To write #2 to the files call apply with {"project":"C:/shop/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["main.kimi"],"delete":[]},"answer":4}

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], ["Old.kimi"])).Text));
        Assert.Equal(
            """
            ALREADY APPLIED: nothing was written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.
            Answer 5. State #1: the files on the disk now, the same as the candidate of this number; they are not candidate #2, which was made last. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            DOCUMENTS (3) that candidate #1 changes:
            Cart.kimi had what the candidate has
            Old.kimi had what the candidate has
            main.kimi had what the candidate has

            CHANGED on the disk since you were last told: none.

            CHECKED (2), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: accepted, 0 errors, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: accepted, 0 errors, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            Candidate #2 was made from it. To write #2 to the files call apply with {"project":"C:/shop/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["main.kimi"],"delete":[]},"answer":5}

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], ["Old.kimi"])).Text));
    }

    [Fact]
    public async Task AnApplyBesideAChangeReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> none" });
        this.Write("Old.kimi", Old + "// more\n");
        Assert.Equal(
            """
            APPLIED: 1 document written. But the files are NOT candidate #1: Old.kimi differs. This answer did not check them.
            Answer 3. State #2: the files on the disk now; they are not candidate #1, which was made last. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            DOCUMENTS (1) that candidate #1 changes:
            main.kimi: written

            CHANGED (1) on the disk since you were last told of each:
            Old.kimi: changed

            CHECKED (2), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: rejected, 1 error, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: rejected, 1 error, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            To check the files as they are now call try with {"project":"C:/shop/App.kimiproj"}

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["main.kimi"], [])).Text));
    }

    [Fact]
    public async Task APartlyWrittenOneReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "t.kimi", quote = "== 1", @new = "== 2 - 1" }, new { document = "Old.kimi", delete = true });
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { BeforeResize = path.EndsWith("t.kimi", StringComparison.Ordinal) ? Once(static () => throw new IOException("The disk is full.")) : null };
        Assert.Equal(
            """
            PARTLY APPLIED: main.kimi written, t.kimi NOT written: the system reported: The disk is full; Old.kimi NOT deleted: the writing did not come to it. But the files are NOT candidate #1: Old.kimi and t.kimi differ. This answer did not check them.
            Answer 3. State #2: the files on the disk now; they are not candidate #1, which was made last. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            DOCUMENTS (3) that candidate #1 changes:
            t.kimi: NOT written: the system reported: The disk is full
            Old.kimi: NOT deleted: the writing did not come to it
            main.kimi: written

            CHANGED on the disk since you were last told: none.

            CHECKED (2), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: accepted, 0 errors, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: accepted, 0 errors, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            The same request, sent again, writes what is left.
            To check the files as they are now call try with {"project":"C:/shop/App.kimiproj"}

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["main.kimi", "t.kimi"], ["Old.kimi"])).Text));
    }

    [Fact]
    public async Task AMissingDocumentReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Old.kimi", delete = true });
        this.writer = (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, !after.Absent)
        {
            BeforeAway = () => File.AppendAllText(path, "// more\n"),
            BeforeIn = static _ => throw new UnauthorizedAccessException("Access is denied."),
        };
        Assert.Equal(
            """
            Old.kimi is MISSING: its text is in Old.kimi.*.old. PARTLY APPLIED: main.kimi written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.
            Answer 3. State #1: the files on the disk now, the same as the candidate of this number. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            DOCUMENTS (2) that candidate #1 changes:
            Old.kimi: MISSING: its text is in Old.kimi.*.old
            main.kimi: written

            CHANGED (1) on the disk since you were last told of each:
            Old.kimi: gone

            CHECKED (2), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: accepted, 0 errors, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: accepted, 0 errors, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["main.kimi"], ["Old.kimi"])).Text));
    }

    [Fact]
    public async Task AConflictReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart });
        await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], []);
        this.Write("main.kimi", Main);
        this.Write("Cart.kimi", Cart.Replace("=> 3", "=> 3 // mine", StringComparison.Ordinal));
        Assert.Equal(
            """
            CONFLICT, nothing was written: Cart.kimi is neither what state #1 nor what candidate #2 has. main.kimi has the text of state #1 again; you last knew it as in candidate #2.
            Answer 4. State #3: the files on the disk now. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            IN CONFLICT (2), of the documents that candidate #2 changes:
            Cart.kimi is neither what state #1 nor what candidate #2 has
            main.kimi has the text of state #1 again; you last knew it as in candidate #2

            WHAT STANDS (2), - lines as you last knew them or as the entry says, + lines as they are now:
            Cart.kimi: edited, shown from line 2
            -     public func three() -> i32 => 3
            +     public func three() -> i32 => 3 // mine
            main.kimi: edited, shown from line 3
            -     public func two() -> i32 => 4 - 2
            +     public func two() -> i32 => 2

            CHANGED (2) on the disk since you were last told of each:
            Cart.kimi: changed
            main.kimi: changed

            To go on call try with {"project":"C:/shop/App.kimiproj","base":"#3"} and your edits.

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], [])).Text));
    }

    [Fact]
    public async Task ARequestOfAnOlderAnswerReadsSo()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        this.Write("main.kimi", Main + "// mine\n");
        await this.Take();
        Assert.Equal(
            """
            CONFLICT, nothing was written: main.kimi changed, and answer 3 told it, after answer 2, from which this request comes.
            Answer 4. State #1: the files on the disk now; they are not candidate #2, which was made last. No editor was found.
            Project C:/shop/App.kimiproj. Files are named from C:/shop.

            IN CONFLICT (1), of the documents that candidate #2 changes:
            main.kimi changed, and answer 3 told it, after answer 2, from which this request comes

            WHAT STANDS (1), - lines as you last knew them or as the entry says, + lines as they are now:
            main.kimi: edited, shown from line 4, - lines as state #3 has them
            + // mine

            CHANGED on the disk since you were last told: none.

            To go on call try with {"project":"C:/shop/App.kimiproj","base":"#1"} and your edits.

            """.ReplaceLineEndings("\n"),
            this.Neutral((await this.Apply(s0, s3, ["main.kimi"], [], 2)).Text));
    }

    // The other first lines of a call that wrote, or could have, in the order in which they are asked; each with what the files are.
    [Fact]
    public async Task EveryOutcomeHasItsFirstLine()
    {
        // The only document is missing; what the other program put there has no name either.
        var s0 = await this.Take();
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, false) { BeforeAway = () => File.AppendAllText(path, "// more\n"), BeforeIn = static _ => throw new UnauthorizedAccessException("Access is denied.") };
        var gone = await this.Edit(s0, new { document = "Old.kimi", delete = true });
        Assert.Equal("Old.kimi is MISSING: its text is in Old.kimi.*.old. Nothing else was written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.", this.Line(await this.Apply(s0, gone, [], ["Old.kimi"])));
        foreach (var file in Directory.GetFiles(this.directory, "*.old"))
        {
            File.Delete(file);
        }

        // The host fails before anything is written; the same request passes once it does not.
        this.Write("Old.kimi", Old);
        s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart });
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { BeforeIn = static _ => throw new UnauthorizedAccessException("Access is denied.") };
        var (json, text) = await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], []);
        Assert.Equal("NOTHING WRITTEN: Cart.kimi could not be made: the system reported: Access is denied.", this.Line((json, text)));
        Assert.Contains("\nThe same request, sent again, writes them.\n", text, StringComparison.Ordinal);
        Assert.Equal(Main, this.Text("main.kimi"));

        // In place, though the system reported a failure: that is not called written.
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { AfterIn = static () => throw new IOException("The volume is gone.") };
        Assert.Equal("PARTLY APPLIED: Cart.kimi has the candidate's text, though the system reported: The volume is gone; main.kimi NOT written: the writing did not come to it. But the files are NOT candidate #2: main.kimi differs. This answer did not check them.", this.Line(await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], [])));

        // The rest of it: what is there already is counted.
        this.writer = null;
        Assert.Equal("APPLIED: 1 document written, 1 had what the candidate has. The files are candidate #2 now, which was ACCEPTED as far as it was checked, Product and Test.", this.Line(await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], [])));

        // The host fails half way and could not bring the old text back.
        var s4 = await this.Edit(s3, new { document = "main.kimi", quote = "=> 1", @new = "=> 2 - 1" });
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { BeforeResize = static _ => throw new IOException("The disk is full.") };
        Assert.Equal("PARTLY APPLIED: main.kimi is in a state that is NOT KNOWN: the system reported: The disk is full, and its old text lies in main.kimi.*.old. But the files are NOT candidate #3: main.kimi differs. This answer did not check them.", this.Line(await this.Apply(s3, s4, ["main.kimi"], [])));
    }

    // One document stands against the writing, one would fit and one is the candidate's already: it is a conflict, which names what hinders and counts the others.
    [Fact]
    public async Task WhatHindersIsNamedAlone()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart }, new { document = "Old.kimi", delete = true });
        this.Write("main.kimi", Main + "// mine\n");
        this.Write("Cart.kimi", Cart);
        var (json, text) = await this.Apply(s0, s3, ["Cart.kimi", "main.kimi"], ["Old.kimi"]);
        Assert.Equal(("Conflict", "CONFLICT, nothing was written: main.kimi is neither what state #1 nor what candidate #2 has. The 2 others were not written either."), (json.GetProperty("failure").GetString(), this.Line((json, text))));
        Assert.Equal(["main.kimi Conflict"], json.GetProperty("documents").GetProperty("items").EnumerateArray().Select(static x => $"{x.GetProperty("file").GetString()} {x.GetProperty("outcome").GetString()}"));
    }

    // A source that cannot be read keeps the tests from being checked, and a candidate that leaves it so is not ACCEPTED.
    [Fact]
    public async Task ACheckThatDidNotEndIsTold()
    {
        using var held = new FileStream(this.At("t.kimi"), FileMode.Open, FileAccess.Read, FileShare.None);
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        Assert.Equal("APPLIED: 1 document written. The files are candidate #1 now, whose Test unit was Blocked.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));

        // One that could be read when the candidate was made, and cannot now, is not said to be another one.
        held.Dispose();
        s0 = await this.Take();
        s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 4 - 2", @new = "=> 2" });
        using var later = new FileStream(this.At("t.kimi"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal("APPLIED: 1 document written. But the files are NOT candidate #2: t.kimi could not be read. This answer did not check them.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));
    }

    // Written, and changed by another program before the files were read again: it is told of that document, and the files are not the candidate.
    [Fact]
    public async Task WhatIsChangedBehindTheWritingIsTold()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "Cart.kimi", create = Cart });
        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { AfterIn = () => File.AppendAllText(path, "// mine\n") };
        var (_, text) = await this.Apply(s0, s3, ["Cart.kimi"], []);
        Assert.StartsWith("APPLIED: 1 document made. But the files are NOT candidate #1: Cart.kimi differs. This answer did not check them.\n", this.Neutral(text), StringComparison.Ordinal);
        Assert.Contains("\nCart.kimi: made, and another program has changed it since\n", text, StringComparison.Ordinal);
        Assert.Contains("\nCHANGED (1) on the disk since you were last told of each:\nCart.kimi: changed\n", text, StringComparison.Ordinal);
        Assert.Equal(0, (await this.client.TryAsync(new { project = "App.kimiproj" })).Json.GetProperty("changed").GetProperty("count").GetInt32());
    }

    // What this machine cannot do is a failure that remembers nothing: it has no number, and no state.
    [Fact]
    public async Task WhatCannotBeWrittenHereIsAFailure()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        File.SetAttributes(this.At("main.kimi"), FileAttributes.ReadOnly);
        try
        {
            Assert.Equal("FAILED, unsupported capability: main.kimi is read-only.\nNothing was written.\n", await this.Failed(s0, s3, "UnsupportedCapability"));
        }
        finally
        {
            File.SetAttributes(this.At("main.kimi"), FileAttributes.Normal);
        }

        this.writer = static (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, false) { BeforeLink = static _ => throw new IOException("No links here.") };
        Assert.Equal("FAILED, unsupported capability: The volume of main.kimi, or the file, takes no hard link, without which it cannot be written safely here.\nNothing was written.\n", await this.Failed(s0, s3, "UnsupportedCapability"));
        this.writer = null;
        Assert.Equal("APPLIED: 1 document written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));

        // A file that is elsewhere by now is not written there.
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"sub/t.kimi\"}");
        Directory.CreateDirectory(this.At("sub"));
        this.Write("sub/t.kimi", "// t\n");
        s0 = await this.Take();
        s3 = await this.Edit(s0, new { document = "sub/t.kimi", content = "// more\n" });
        Directory.Move(this.At("sub"), this.At("else"));
        TestInputs.Link(this.At("sub"), this.At("else"));
        var (_, text) = await this.Apply(s0, s3, ["sub/t.kimi"], []);
        Assert.Equal("FAILED, invalid edits (argument \"candidate\"): sub/t.kimi is a link or lies behind one, so the file itself is elsewhere; it is not edited here.\nNothing was written.\n", text);
        Assert.Equal("// t\n", this.Text("else/t.kimi"));
        Directory.Delete(this.At("sub"));
        Assert.Equal(Main.Replace("=> 2", "=> 4 - 2", StringComparison.Ordinal), this.Text("main.kimi"));
    }

    // Each way in which a document stands against the writing has a sentence of its own, and the answer says what holds of the same request.
    [Fact]
    public async Task EachConflictHasItsSentence()
    {
        var s0 = await this.Take();
        var s2 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 8" });
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });

        // Another program keeps it open: nothing of it is otherwise, so the same request can be sent again.
        using (new FileStream(this.At("main.kimi"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (json, text) = await this.Apply(s0, s3, ["main.kimi"], []);
            Assert.Equal("CONFLICT, nothing was written: main.kimi is used by another program.", this.Line((json, text)));
            Assert.Equal(("The same request, sent again, writes them.", false, false), (json.GetProperty("again").GetString(), json.TryGetProperty("standing", out _), json.TryGetProperty("try", out _)));
        }

        // It cannot even be read.
        using (new FileStream(this.At("main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("CONFLICT, nothing was written: main.kimi could not be read now.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));
        }

        // The text of another kept state; then none, and none as it was.
        await this.Take();
        this.Write("main.kimi", Main.Replace("=> 2", "=> 8", StringComparison.Ordinal));
        Assert.Equal($"CONFLICT, nothing was written: main.kimi has the text of state {s2}.", (await this.Apply(s0, s3, ["main.kimi"], [])).Text.Split('\n')[0]);
        File.Delete(this.At("main.kimi"));
        var (gone, deleted) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Equal($"CONFLICT, nothing was written: main.kimi is gone, and neither state {s0} nor candidate {s3} has it so.", deleted.Split('\n')[0]);
        Assert.Contains("\nmain.kimi: deleted\n- public group G\n", deleted, StringComparison.Ordinal);
        Assert.False(gone.TryGetProperty("again", out _));

        // As it was, but not as the client knew it: one that knows it now may write.
        this.Write("main.kimi", Main);
        var (back, text2) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Equal($"CONFLICT, nothing was written: main.kimi has the text of state {s0} again; you last knew it as in state {gone.GetProperty("state").GetProperty("number")}.", text2.Split('\n')[0]);
        Assert.Equal($"To write candidate {s3} all the same, over what you were just told, the request needs \"answer\":{this.answers}.", back.GetProperty("again").GetString());
        Assert.True((await this.Apply(s0, s3, ["main.kimi"], [])).Json.TryGetProperty("applied", out _));

        // A project that does not load says nothing of its documents.
        var s5 = await this.Edit(s3, new { document = "main.kimi", quote = "=> 1", @new = "=> 2 - 1" });
        this.Write("App.kimiproj", "Targets=");
        Assert.Equal("CONFLICT, nothing was written: main.kimi could not be looked at, since the project as it stands now does not say which files it has.", this.Line(await this.Apply(s3, s5, ["main.kimi"], [])));
    }

    // A document that could not be read in the state from which the candidate was made is compared with nothing (chapter 12); and one that was absent is there again.
    [Fact]
    public async Task WhatWasNotReadNeedsANewBase()
    {
        string s0;
        using (new FileStream(this.At("main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            s0 = await this.Take();
        }

        var s3 = await this.Edit(s0, new { document = "main.kimi", content = Main.Replace("=> 2", "=> 4 - 2", StringComparison.Ordinal) });
        await this.Take();
        Assert.Equal("CONFLICT, nothing was written: main.kimi could not be read in state #1: make the candidate on a new base.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));
        Assert.Equal(Main, this.Text("main.kimi"));

        s0 = await this.Take();
        s3 = await this.Edit(s0, new { document = "Cart.kimi", create = Cart });
        await this.Apply(s0, s3, ["Cart.kimi"], []);
        File.Delete(this.At("Cart.kimi"));
        Assert.Equal($"CONFLICT, nothing was written: Cart.kimi is gone again, as in state {s0}; you last knew it as in candidate {s3}.", (await this.Apply(s0, s3, ["Cart.kimi"], [])).Text.Split('\n')[0]);
    }

    // A change of line ends or of the mark alone differs in no line, and is told of all the same: by name, and below what stands.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangeThatNoLineShowsIsTold(bool mark)
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        File.WriteAllText(this.At("main.kimi"), mark ? Main : Main.ReplaceLineEndings("\r\n"), new UTF8Encoding(mark));
        var (json, text) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Contains("\nmain.kimi: edited\n\\ No line differs: only line ends or the byte order mark do\n", text, StringComparison.Ordinal);
        Assert.Contains("\nCHANGED (1) on the disk since you were last told of each:\nmain.kimi: changed\n", text, StringComparison.Ordinal);
        Assert.Equal("Conflict", json.GetProperty("failure").GetString());

        // And a candidate that changes nothing else names what it writes.
        this.Write("main.kimi", Main);
        s0 = await this.Take();
        s3 = await this.Edit(s0, new { document = "main.kimi", @as = json.GetProperty("state").GetProperty("number").GetString() });
        (_, text) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Equal(mark ? [0xEF, 0xBB, 0xBF] : "pub"u8.ToArray(), File.ReadAllBytes(this.At("main.kimi"))[..3]);
        Assert.StartsWith("APPLIED: 1 document written.", text, StringComparison.Ordinal);
        Assert.Contains("\nmain.kimi: written\n", text, StringComparison.Ordinal);
    }

    // What a conflict tells of a document that stands as the client knew it already is no news: a request that was handed out meanwhile stays good, also for one that is still not there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsToldAgainDoesNotAge(bool gone)
    {
        var s0 = await this.Take();
        var s1 = await this.Edit(s0, new { document = "Old.kimi", content = "// one\n" });
        if (gone)
        {
            File.Delete(this.At("Old.kimi"));
        }
        else
        {
            this.Write("Old.kimi", "// mine\n");
        }

        var s2 = await this.Take();
        var (json, _) = await this.Try(s2, gone ? new { document = "Old.kimi", create = "// two\n" } : new { document = "Old.kimi", content = "// two\n" });
        Assert.Equal("Conflict", (await this.Apply(s0, s1, ["Old.kimi"], [], 2)).Json.GetProperty("failure").GetString());
        Assert.Equal("Applied", (await this.Send(json.GetProperty("apply"))).Json.GetProperty("applied").GetString());
        Assert.Equal("// two\n", this.Text("Old.kimi"));
    }

    // At most three are named in a sentence; the lists have them all.
    [Fact]
    public async Task ASentenceNamesThreeAndCountsTheOthers()
    {
        for (var i = 0; i < 5; i++)
        {
            this.Write($"d{i}.kimi", $"// {i}\n");
        }

        var s0 = await this.Take();
        var s3 = await this.Edit(s0, [.. Enumerable.Range(0, 5).Select(static i => new { document = $"d{i}.kimi", content = $"// {i} {i}\n" })]);
        string[] write = [.. Enumerable.Range(0, 5).Select(static i => $"d{i}.kimi")];
        Assert.Equal("APPLIED: 5 documents written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.", this.Line(await this.Apply(s0, s3, write, [])));
        for (var i = 0; i < 5; i++)
        {
            this.Write($"d{i}.kimi", $"// {i} mine\n");
        }

        var (json, text) = await this.Apply(s0, s3, write, []);
        Assert.Equal($"CONFLICT, nothing was written: {string.Join(". ", write[..3].Select(x => $"{x} is neither what state {s0} nor what candidate {s3} has"))}. And 2 more.", text.Split('\n')[0]);
        Assert.Equal(write, json.GetProperty("documents").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()));

        // The state that was read is the base of what goes on; what this apply brings stands beside three files that are no candidate's.
        var s5 = json.GetProperty("state").GetProperty("number").GetString()!;
        var s6 = await this.Edit(s5, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        for (var i = 0; i < 5; i++)
        {
            this.Write($"d{i}.kimi", $"// {i} again\n");
        }

        Assert.Equal($"APPLIED: 1 document written. But the files are NOT candidate {s6}: d0.kimi, d1.kimi, d2.kimi and 2 more differ. This answer did not check them.", (await this.Apply(s5, s6, ["main.kimi"], [])).Text.Split('\n')[0]);
    }

    // The folder can be another one though no document is: by the spelling of a name, and by why a file is not there.
    [Fact]
    public async Task AFolderThatIsSpelledOtherwiseIsNotTheCandidate()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Names that differ in case alone are two files here.");
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        File.Move(this.At("Old.kimi"), this.At("OLD.kimi"));
        Assert.Equal("APPLIED: 1 document written. But the files are NOT candidate #1, though no document has another text: the folder spells a name as OLD.kimi. This answer did not check them.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));
    }

    [Theory]
    [InlineData(true, "here")]
    [InlineData(false, "there")]
    public async Task AFileThatIsAbsentForAnotherReasonIsNamed(bool before, string where)
    {
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"sub/t.kimi\"}");
        if (before)
        {
            Directory.CreateDirectory(this.At("sub"));
        }

        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        if (before)
        {
            Directory.Delete(this.At("sub"));
        }
        else
        {
            Directory.CreateDirectory(this.At("sub"));
        }

        Assert.Equal($"APPLIED: 1 document written. But the files are NOT candidate #1, though no document has another text: sub/t.kimi is absent in both, {where} because its folder is missing. This answer did not check them.", this.Line(await this.Apply(s0, s3, ["main.kimi"], [])));
    }

    // What the checks of a candidate said stands beside what was written: each unit of each check once, and as not checked what none looked at (chapter 12).
    [Fact]
    public async Task TheChecksOfACandidateAreToldUnitByUnit()
    {
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"} TestSources={\"t.kimi\"}");
        var s0 = await this.Take();
        this.answers += 2;
        var s3 = Number((await this.client.TryAsync(new { project = "App.kimiproj", @base = s0, target = "x86_64-pc-windows-msvc", edits = new[] { new[] { new { document = "main.kimi", quote = "two() -> i32 => 2", @new = "two() -> i32 => 2\n    #if windows\n        public func bad() -> i32 => none" } } } })).Json);
        this.answers++;
        await this.client.TryAsync(new { project = "App.kimiproj", @base = s3, target = "x86_64-pc-windows-msvc", mode = "Product" });
        await this.client.TryAsync(new { project = "App.kimiproj", @base = s3, target = "x86_64-unknown-linux-musl", mode = "Product" });
        var (json, text) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Equal("APPLIED: 1 document written. The files are candidate #1 now, which was REJECTED: 1 error.", this.Line((json, text)));
        Assert.Contains(
            """

            CHECKED (3), what the checks of candidate #1 said:
            x86_64-pc-windows-msvc, Debug false, Product: rejected, 1 error, 0 warnings.
            x86_64-pc-windows-msvc, Debug false, Test: rejected, 1 error, 0 warnings.
            x86_64-unknown-linux-musl, Debug false, Product: accepted, 0 errors, 0 warnings.

            NOT CHECKED (1):
            - Nothing was built or run.

            """.ReplaceLineEndings("\n"),
            this.Neutral(text),
            StringComparison.Ordinal);
    }

    // Settled design 6.7, chapter 12: what `try` hands out is sent as it is. The chain S0, S1, S2, S3 is written at once; what was tried in turn on S3 gets its new request from the answer
    // of the apply; what the user takes back is not offered again; and a text that stands already, or a state that is not kept, has no request.
    [Fact]
    public async Task TheRequestThatIsHandedOutIsSentAsItIs()
    {
        var s0 = await this.Take();
        var s1 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> none" });
        var s2 = await this.Edit(s1, new { document = "Cart.kimi", create = Cart });
        var (third, text) = await this.Try(s2, new { document = "main.kimi", quote = "=> none", @new = "=> 4 - 2" });
        var s3 = Number(third);
        var request = $$"""{"project":"{{this.directory.Replace('\\', '/')}}/App.kimiproj","from":"{{s0}}","candidate":"{{s3}}","documents":{"write":["Cart.kimi","main.kimi"],"delete":[]},"answer":4}""";
        Assert.EndsWith($"\n\nTo write this candidate to the files call apply with {request}\n", text, StringComparison.Ordinal);
        Assert.Equal(Main, this.Text("main.kimi"));

        // A part has it too, with its own number, and so has the candidate asked for by its number.
        var part = (await this.client.TryAsync(third.GetProperty("files").GetProperty("next"))).Json.GetProperty("apply");
        var asked = (await this.client.TryAsync(new { project = "App.kimiproj", @base = s3 })).Json.GetProperty("apply");
        Assert.Equal((5, 6), (part.GetProperty("answer").GetInt32(), asked.GetProperty("answer").GetInt32()));
        this.answers = 6;
        Assert.False((await this.client.TryAsync(new { project = "App.kimiproj", @base = s0 })).Json.TryGetProperty("apply", out _)); // The disk's own state is no candidate.
        this.answers++;

        // Two go on from it in turn, and the apply of the first says how the other is written now.
        var s4 = await this.Edit(s3, new { document = "Cart.kimi", quote = "=> 3", @new = "=> 1 + 2" });
        var (applied, _) = await this.Send(part);
        Assert.Equal("Applied", applied.GetProperty("applied").GetString());
        Assert.Equal((Main.Replace("=> 2", "=> 4 - 2", StringComparison.Ordinal), Cart), (this.Text("main.kimi"), this.Text("Cart.kimi")));
        var next = Assert.Single(applied.GetProperty("candidates").GetProperty("items").EnumerateArray());
        Assert.Equal((s4, s3), (next.GetProperty("candidate").GetString(), next.GetProperty("apply").GetProperty("from").GetString()));
        Assert.Equal("Nothing to write: when you were last told of the files, they had what this candidate has.", (await this.client.TryAsync(new { project = "App.kimiproj", @base = s3 })).Json.GetProperty("noApply").GetString());
        this.answers++;

        // The user takes one text back: what would write it again is not handed out, neither for the state that stood nor for one that changes the same document.
        this.Write("Cart.kimi", Cart + "// mine\n");
        await this.Take();
        var told = this.answers;
        Assert.Equal($"No request to write it: when you were last told, Cart.kimi (answer {told}) was otherwise than in state {s3}, from which it would be written. Make your edits again on the files as they are now.", (await this.client.TryAsync(new { project = "App.kimiproj", @base = s4 })).Json.GetProperty("noApply").GetString());
        Assert.Equal($"No request to write it: it was on the disk before, and when you were last told, Cart.kimi (answer {told}) was otherwise. Make your edits again on the files as they are now.", (await this.client.TryAsync(new { project = "App.kimiproj", @base = s3 })).Json.GetProperty("noApply").GetString());
        this.answers += 2;
        Assert.Equal("Conflict", (await this.Send(next.GetProperty("apply"))).Json.GetProperty("failure").GetString());

        // Another document of the same state is none of the user's business.
        var (fifth, _) = await this.Try(s3, new { document = "Old.kimi", delete = true });
        Assert.Equal(("Applied", Cart + "// mine\n"), ((await this.Send(fifth.GetProperty("apply"))).Json.GetProperty("applied").GetString(), this.Text("Cart.kimi")));
    }

    // Two projects share a document. The first answer on the second has nothing to compare with, so what the client was told of the document on the first still stands for it: no request
    // is handed out on a text that it was not told had changed. The next answer names the change, and then there is one.
    [Fact]
    public async Task WhatAnotherProjectToldCountsHereToo()
    {
        var s0 = await this.Take();
        this.Write("Bpp.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"}");
        this.Write("Old.kimi", "// mine\n");
        var (first, text) = await this.client.TryAsync(new { project = "Bpp.kimiproj" });
        Assert.False(first.TryGetProperty("changed", out _));
        Assert.Contains("\nCHANGED on the disk: not known, since no earlier answer about this project is remembered to compare with.\n", text, StringComparison.Ordinal);
        Assert.Equal($"No request to write it: when you were last told, Old.kimi (answer 1) was otherwise than in state {Number(first)}, from which it would be written. Make your edits again on the files as they are now.", (await Edit()).GetProperty("noApply").GetString());

        // A state of the other project has no name here.
        var s3 = Number((await this.client.TryAsync(new { project = "App.kimiproj", @base = s0, edits = new[] { new[] { new { document = "Old.kimi", content = "// more\n" } } } })).Json);
        this.answers = 4;
        Assert.StartsWith("CONFLICT, nothing was written: Old.kimi is neither what state #1 nor what candidate #2 has.", this.Line(await this.Apply(s0, s3, ["Old.kimi"], [])), StringComparison.Ordinal);
        Assert.Empty((await this.client.TryAsync(new { project = "Bpp.kimiproj" })).Json.GetProperty("changed").GetProperty("items").EnumerateArray());
        this.Write("Old.kimi", "// mine too\n");
        first = (await this.client.TryAsync(new { project = "Bpp.kimiproj" })).Json;
        var changed = first.GetProperty("changed").GetProperty("items");
        Assert.Equal("Old.kimi", Assert.Single(changed.EnumerateArray()).GetProperty("file").GetString());
        Assert.Equal("Applied", (await this.Send((await Edit()).GetProperty("apply"))).Json.GetProperty("applied").GetString());
        Assert.Equal("// ours\n", this.Text("Old.kimi"));

        async Task<JsonElement> Edit() => (await this.client.TryAsync(new { project = "Bpp.kimiproj", @base = Number(first), edits = new[] { new[] { new { document = "Old.kimi", content = "// ours\n" } } } })).Json;
    }

    // A request that names many documents is not handed out; the sentence says what the client needs to write it, and a request with a wrong list is told the right one.
    [Fact]
    public async Task ARequestThatIsTooLongIsWrittenByTheClient()
    {
        string[] files = [.. Enumerable.Range(0, 120).Select(static i => $"document{i:000}.kimi")];
        Array.ForEach(files, x => this.Write(x, "// 0\n"));
        var s0 = await this.Take();
        var (json, text) = await this.Try(s0, [.. files.Select(static x => new { document = x, content = "// 1\n" })]);
        Assert.Equal(json.GetProperty("noApply").GetString(), text.TrimEnd().Split('\n')[^1]);
        Assert.StartsWith($"The request to write it names 120 documents, which is too long for an answer. Write it yourself: call apply with \"from\":\"{s0}\", \"candidate\":\"{Number(json)}\", \"answer\":2 and all 120 of them in \"documents\".", json.GetProperty("noApply").GetString(), StringComparison.Ordinal);
        var right = (await this.Apply(s0, Number(json), [], [])).Json.GetProperty("documents");
        Assert.Equal(files, right.GetProperty("write").EnumerateArray().Select(static x => x.GetString()));
        Assert.Equal("Applied", (await this.client.ApplyAsync(new { project = "App.kimiproj", from = s0, candidate = Number(json), documents = right, answer = 2 })).Json.GetProperty("applied").GetString());
    }

    // Four proposals, each with a request at its longest: every one has it, and both forms keep the bound.
    [Fact]
    public async Task EachOfFourProposalsHasItsRequest()
    {
        string[] files = [.. Enumerable.Range(0, 90).Select(static i => $"document{i:000}.kimi")];
        Array.ForEach(files, x => this.Write(x, "// 0\n"));
        var s0 = await this.Take();
        var (json, text) = await this.client.TryAsync(new { project = "App.kimiproj", @base = s0, edits = Enumerable.Range(1, 4).Select(i => files.Select(x => new { document = x, content = $"// {i}\nfunc f{x[8..11]}() -> i32 => none\n" })) });
        var requests = json.GetProperty("proposals").EnumerateArray().Select(static x => x.GetProperty("apply")).ToArray();
        Assert.Equal(4, requests.Length);
        Assert.All(requests, x => Assert.InRange(x.GetRawText().Length, 1_850, ReadyRequest.MaximumLength));
        Assert.InRange(Math.Max(json.GetRawText().Length, text.Length), 15_000, AnswerPage.Maximum);
        Assert.All(json.GetProperty("proposals").EnumerateArray(), static x => Assert.NotEqual(0, x.GetProperty("diagnostics").GetProperty("items").GetArrayLength()));
        Assert.Equal("Applied", (await this.Send(requests[2])).Json.GetProperty("applied").GetString());
        Assert.StartsWith("// 3\n", this.Text(files[89]), StringComparison.Ordinal);
    }

    // SPEC 23.2.3: once the first document is written the rest is, whatever becomes of the client; the server ends behind it. Until then nothing is, and the files of ours are gone.
    [Theory]
    [InlineData("input", 0)]
    [InlineData("token", 130)]
    [InlineData("cancelled", 0)]
    public async Task WhatIsBegunIsWrittenToItsEnd(string end, int exit)
    {
        var s0 = await this.Take();
        var (json, _) = await this.Try(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart }, new { document = "Old.kimi", delete = true });
        using var come = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        this.writer = (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { AfterIn = Hold }; // Cart.kimi is there, and nothing else is done.
        await this.client.SendAsync(this.client.Apply(json.GetProperty("apply")));
        Assert.True(await come.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        switch (end)
        {
            case "input":
                this.client.EndInput();
                break;
            case "token":
                this.client.Cancel();
                break;
            default:
                await this.client.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":3}}");
                break;
        }

        Assert.True(SpinWait.SpinUntil(() => this.client.Begun.IsCancellationRequested, LspTestClient.Patience));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var (ended, done) = (this.client.Server.IsCompleted, File.Exists(this.At("Cart.kimi")) && File.Exists(this.At("Old.kimi")));
        go.Release();
        Assert.Equal((false, true), (ended, done));
        if (end == "cancelled")
        {
            // It is not answered, but what it wrote is known, and so is that it wrote all: the next answer tells no change, and the candidate is the disk's.
            var (next, _) = await this.client.TryAsync(new { project = "App.kimiproj" });
            Assert.Equal((Number(json), 0, 4), (Number(next), next.GetProperty("changed").GetProperty("count").GetInt32(), next.GetProperty("answer").GetInt32()));
            this.client.EndInput();
        }

        Assert.Equal(exit, await this.client.Server.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        Assert.Equal((Cart, Main.Replace("=> 2", "=> 4 - 2", StringComparison.Ordinal)), (this.Text("Cart.kimi"), this.Text("main.kimi")));
        Assert.Equal(["App.kimiproj", "Cart.kimi", "main.kimi", "t.kimi"], Directory.GetFiles(this.directory).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal));

        void Hold()
        {
            come.Release();
            go.Wait(LspTestClient.Patience);
        }
    }

    [Theory]
    [InlineData("input", 0)]
    [InlineData("token", 130)]
    [InlineData("cancelled", 0)]
    public async Task WhatHasNotBegunWritesNothing(string end, int exit)
    {
        var s0 = await this.Take();
        var (json, _) = await this.Try(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" }, new { document = "Cart.kimi", create = Cart });
        using var come = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var held = false;
        this.writer = (path, before, after) => new DiskWriterTest.MeddledWriter(path, before, after, true) { Asked = Hold }; // Nothing is prepared yet.
        await this.client.SendAsync(this.client.Apply(json.GetProperty("apply")), this.client.Apply(json.GetProperty("apply"))); // The second waits behind the first.
        Assert.True(await come.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        switch (end)
        {
            case "input":
                this.client.EndInput();
                break;
            case "token":
                this.client.Cancel();
                break;
            default:
                await this.client.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":4}}", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":3}}");
                break;
        }

        Assert.True(SpinWait.SpinUntil(() => this.client.Begun.IsCancellationRequested, LspTestClient.Patience));
        go.Release();
        if (end == "cancelled")
        {
            Assert.Equal((s0, 3), ((await this.client.TryAsync(new { project = "App.kimiproj" })).Json is var next ? Number(next) : null, next.GetProperty("answer").GetInt32()));
            this.client.EndInput();
        }

        Assert.Equal(exit, await this.client.Server.WaitAsync(LspTestClient.Patience, TestContext.Current.CancellationToken));
        Assert.Equal(Main, this.Text("main.kimi"));
        Assert.Equal(["App.kimiproj", "Old.kimi", "main.kimi", "t.kimi"], Directory.GetFiles(this.directory).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal));

        void Hold()
        {
            if (!held)
            {
                held = true;
                come.Release();
                go.Wait(LspTestClient.Patience);
            }
        }
    }

    // What is refused before the disk is asked: each with its reason, and with what can be sent instead.
    [Fact]
    public async Task AnInvalidRequestSaysWhatIsWrong()
    {
        var s0 = await this.Take();
        var s1 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> none" });
        var s2 = await this.Edit(s1, new { document = "main.kimi", quote = "=> none", @new = "=> 4 - 2" }, new { document = "Old.kimi", delete = true });
        Assert.Equal($"FAILED, invalid request (NeverStood, argument \"from\"): State {s1} never stood in the folder, so what was changed before it would be left out. It is written from state {s0}.\nNothing was written.\n", (await this.Apply(s1, s2, ["main.kimi"], ["Old.kimi"])).Text);
        Assert.Equal($"FAILED, invalid request (NotMadeFromIt, argument \"candidate\"): Candidate {s0} was not made from state {s0} by your edits, so what others may have changed between the two would be undone.\nNothing was written.\n", (await this.Apply(s0, s0, [], [])).Text);
        var (json, text) = await this.Apply(s0, s2, ["main.kimi", "Old.kimi"], []);
        Assert.Equal($"FAILED, invalid request (OtherDocuments, argument \"documents\"): The documents that differ between state {s0} and candidate {s2} are others than \"documents\" names. \"write\" names Old.kimi wrongly. \"delete\" leaves out Old.kimi.\nNothing was written.\nThey are {{\"write\":[\"main.kimi\"],\"delete\":[\"Old.kimi\"]}}\n", text);
        Assert.Equal("""{"write":["main.kimi"],"delete":["Old.kimi"]}""", json.GetProperty("documents").GetRawText());
        Assert.Equal("FAILED, invalid request (NoSuchAnswer, argument \"answer\"): No answer had the number 4; the last one has the number 3.\nNothing was written.\n", (await this.Apply(s0, s2, ["main.kimi"], ["Old.kimi"], 4)).Text);
        Assert.Contains("no longer kept (argument \"candidate\"): State 0123456789ab of ", (await this.Apply(s0, "0123456789ab", ["main.kimi"], [])).Text, StringComparison.Ordinal);
        Assert.EndsWith("\nThe 8 states last asked for are kept, over all projects. A candidate that is not kept is made again by the same edits with try, whose answer hands its request out anew.\n", (await this.Apply("0123456789ab", s2, ["main.kimi"], [])).Text, StringComparison.Ordinal);

        // What stood once and was taken back is not written from an older state unasked; the refusal says so.
        await this.Apply(s0, s2, ["main.kimi"], ["Old.kimi"]);
        Assert.Contains($" State {s2} itself was on the disk before: to go back to it, give the documents their text of state {s2} with try (\"as\") and apply that.\n", (await this.Apply(s1, s2, ["main.kimi"], ["Old.kimi"])).Text, StringComparison.Ordinal);
    }

    // However many documents there are, both forms keep the bound, the first line and what is not simply done stand, and what an answer does not name stays untold: the next one names it.
    [Fact]
    public async Task ALongAnswerKeepsItsBound()
    {
        string[] files = [.. Enumerable.Range(0, 300).Select(static i => $"{i:000}{new string('n', 100)}.kimi")];
        Array.ForEach(files, x => this.Write(x, "// 0\n"));
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, [.. files.Select(static x => new { document = x, content = "// 1\n" })]);
        var (json, text) = await this.Apply(s0, s3, files, []);
        Assert.StartsWith("APPLIED: 300 documents written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product and Test.\n", this.Neutral(text), StringComparison.Ordinal);
        var shown = json.GetProperty("documents").GetProperty("items").GetArrayLength();
        Assert.InRange(shown, 80, 170);
        Assert.Contains($"\nDOCUMENTS (300, the first {shown}) that candidate {s3} changes:\n", text, StringComparison.Ordinal);
        Assert.Contains("\nCHECKED (2), what", text, StringComparison.Ordinal);
        Assert.Contains("\nNOT CHECKED (1): none is listed, for lack of room.\n", text, StringComparison.Ordinal);
        Assert.Equal(0, (await this.client.TryAsync(new { project = "App.kimiproj" })).Json.GetProperty("changed").GetProperty("count").GetInt32()); // What the apply wrote is known, listed or not.

        // All are changed: the conflict names those that it lists, and not one of the others counts as told.
        Array.ForEach(files, x => this.Write(x, "// mine\n"));
        (json, text) = await this.Apply(s0, s3, files, []);
        Assert.Contains(" And 297 more.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nCHANGED (300): none is listed, for lack of room.\nThe next answer on the files names those that this one does not.\n", text, StringComparison.Ordinal);
        string[] told = [.. json.GetProperty("documents").GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()!)];
        Assert.InRange(told.Length, 40, 100);
        var rest = (await this.client.TryAsync(new { project = "App.kimiproj", mode = "Product" })).Json.GetProperty("changed");
        Assert.Equal(files.Except(told).Take(5), rest.GetProperty("items").EnumerateArray().Select(static x => x.GetProperty("file").GetString()).Take(5));
        Assert.Equal(300 - told.Length, rest.GetProperty("count").GetInt32());
    }

    // Of many documents one is changed: the answer shows that one, whatever the others are; and a request by hand that is too long to be corrected whole is told what is wrong in it.
    [Fact]
    public async Task OneConflictAmongManyIsShown()
    {
        string[] files = [.. Enumerable.Range(0, 300).Select(static i => $"{i:000}{new string('n', 100)}.kimi")];
        Array.ForEach(files, x => this.Write(x, "// 0\n"));
        var s0 = await this.Take();
        var (json, text) = await this.Try(s0, [.. files.Select(static x => new { document = x, content = "// 1\n" })]);
        var s3 = Number(json);
        Assert.Contains("its answer says what is missing.\n", text, StringComparison.Ordinal);
        (json, text) = await this.Apply(s0, s3, files[..^1], ["main.kimi"]);
        Assert.Contains($" are others than \"documents\" names. \"write\" leaves out {files[^1]}. \"delete\" names main.kimi wrongly.\n", text, StringComparison.Ordinal);
        Assert.False(json.TryGetProperty("documents", out _));

        this.Write(files[7], "// mine\n");
        (json, text) = await this.Apply(s0, s3, files, []);
        Assert.Equal($"CONFLICT, nothing was written: {files[7]} is neither what state #1 nor what candidate #2 has. The 299 others were not written either.", this.Line((json, text)));
        Assert.Contains($"\n\nWHAT STANDS (1), - lines as you last knew them or as the entry says, + lines as they are now:\n{files[7]}: edited\n- // 0\n+ // mine\n\nCHANGED (1) on the disk since you were last told of each:\n{files[7]}: changed\n\nTo go on", text, StringComparison.Ordinal);
    }

    // The checks of a candidate go as far as they were asked: what no check looked at is not called accepted.
    [Fact]
    public async Task ACandidateIsAcceptedAsFarAsItWasChecked()
    {
        var s0 = await this.Take();
        this.answers++;
        var s3 = Number((await this.client.TryAsync(new { project = "App.kimiproj", @base = s0, mode = "Product", edits = new[] { new[] { new { document = "main.kimi", quote = "one", @new = "first" } } } })).Json);
        var (json, text) = await this.Apply(s0, s3, ["main.kimi"], []);
        Assert.Equal("APPLIED: 1 document written. The files are candidate #1 now, which was ACCEPTED as far as it was checked, Product.", this.Line((json, text)));
        Assert.Contains("\n- Test: no check of the candidate looked at it.\n", text, StringComparison.Ordinal);
    }

    // A file that a candidate makes is absent, first by the folder's listing, then, where the project names it meanwhile, by its own name. That is no change that anybody made.
    [Fact]
    public async Task AFileThatNeverWasThereIsNoConflict()
    {
        var s0 = await this.Take();
        var (json, _) = await this.Try(s0, new { document = "More.kimi", create = Cart });
        this.Write("App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"t.kimi\" \"More.kimi\"}");
        await this.Take();
        Assert.StartsWith("APPLIED: 1 document made.", (await this.Send(json.GetProperty("apply"))).Text, StringComparison.Ordinal);
    }

    // The user takes back what was applied, and wants it after all. It is not handed out unasked, but the sentence has what the client needs to write it; and behind another apply what stood and
    // was taken back is not offered as the next step.
    [Fact]
    public async Task WhatWasTakenBackIsWrittenOnlyByHand()
    {
        var s0 = await this.Take();
        var s3 = await this.Edit(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        await this.Apply(s0, s3, ["main.kimi"], []);
        this.Write("main.kimi", Main);
        Assert.Equal(s0, await this.Take());
        var (json, _) = await this.Try(s0, new { document = "main.kimi", quote = "=> 2", @new = "=> 4 - 2" });
        Assert.Equal((s3, $"No request to write it: it was on the disk before, and when you were last told, main.kimi (answer 4) was otherwise. To write it all the same, call apply with \"from\":\"{s0}\", \"candidate\":\"{s3}\", \"answer\":5 and the documents that differ between the two."), (Number(json), json.GetProperty("noApply").GetString()));

        var s4 = await this.Edit(s0, new { document = "Old.kimi", delete = true });
        await this.Apply(s0, s4, [], ["Old.kimi"]);
        var back = await this.Edit(s4, new { document = "Old.kimi", @as = s0 });
        Assert.Equal(s0, back);
        (json, _) = await this.Apply(s4, s0, ["Old.kimi"], []);
        Assert.Equal("Applied", json.GetProperty("applied").GetString());
        Assert.False(json.TryGetProperty("candidates", out _));
        Assert.Equal("Applied", (await this.Apply(s0, s3, ["main.kimi"], [])).Json.GetProperty("applied").GetString());

        // Two written one after the other, and the first taken back: the sentence names the state from which that one is written again, not the one that has it. Where only another file
        // stands otherwise, nothing is left to write.
        var s5 = await this.Edit(s3, new { document = "Old.kimi", @new = "=> 1 - 1", quote = "=> 0" });
        await this.Apply(s3, s5, ["Old.kimi"], []);
        this.Write("main.kimi", Main);
        await this.Take();
        Assert.Contains($"call apply with \"from\":\"{s0}\", \"candidate\":\"{s5}\"", await Asked(), StringComparison.Ordinal);
        Assert.Equal("Applied", (await this.Apply(s0, s5, ["Old.kimi", "main.kimi"], [])).Json.GetProperty("applied").GetString());
        this.Write("t.kimi", "// mine\n");
        await this.Take();
        Assert.Equal("Nothing to write: when you were last told of the files, they had what this candidate has.", await Asked());

        async Task<string> Asked()
        {
            this.answers++;
            return (await this.client.TryAsync(new { project = "App.kimiproj", @base = s5, debug = true })).Json.GetProperty("noApply").GetString()!;
        }
    }

    [Theory]
    [InlineData("""{}""", "project", "apply needs \"project\": send the request as an answer of try handed it out.")]
    [InlineData("""{"project":"App.kimiproj","from":"0123456789ab","candidate":"0123456789ab","documents":{"write":[],"delete":[]}}""", "answer", "apply needs \"answer\"")]
    [InlineData("""{"project":1}""", "project", "needs a text")]
    [InlineData("""{"from":"S0"}""", "from", "needs the number of a state that an answer showed")]
    [InlineData("""{"candidate":12}""", "candidate", "needs the number of a state that an answer showed")]
    [InlineData("""{"documents":["main.kimi"]}""", "documents", "needs the documents that are written and those that are deleted")]
    [InlineData("""{"documents":{"write":["main.kimi"]}}""", "documents", "{\"write\":[\"main.kimi\"],\"delete\":[]}")]
    [InlineData("""{"documents":{"write":["main.kimi"],"delete":[],"make":[]}}""", "documents", "needs the documents")]
    [InlineData("""{"documents":{"write":["main.kimi"],"delete":[1]}}""", "documents", "needs the documents")]
    [InlineData("""{"answer":"5"}""", "answer", "needs the number of an answer")]
    [InlineData("""{"answer":5.5}""", "answer", "needs the number of an answer")]
    [InlineData("""{"base":"0123456789ab"}""", "base", "apply has no argument \"base\"; it has project, from, candidate, documents and answer.")]
    public async Task AnArgumentThatIsNoneIsRefused(string arguments, string argument, string message)
    {
        var (json, text) = await this.client.ApplyAsync(JsonElement.Parse(arguments));
        Assert.Equal((argument, argument == "base" ? "UnknownArgument" : "BadArgument"), (json.GetProperty("argument").GetString(), json.GetProperty("reason").GetString()));
        Assert.Contains(message, json.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("\nNothing was written.\n", text, StringComparison.Ordinal);
    }

    private static Action<FileStream> Once(Action act)
    {
        var done = false;
        return _ =>
        {
            if (!done)
            {
                done = true;
                act();
            }
        };
    }

    private static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

    private async Task<string> Take()
    {
        this.answers++;
        return Number((await this.client.TryAsync(new { project = "App.kimiproj" })).Json);
    }

    private async Task<string> Edit(string state, params object[] edits) => Number((await this.Try(state, edits)).Json);

    private async Task<(JsonElement Json, string Text)> Try(string state, params object[] edits)
    {
        this.answers++;
        return await this.client.TryAsync(new { project = "App.kimiproj", @base = state, edits = new[] { edits } });
    }

    private async Task<(JsonElement Json, string Text)> Send(JsonElement request)
    {
        var (json, text) = await this.client.ApplyAsync(request);
        this.answers += json.TryGetProperty("answer", out _) ? 1 : 0;
        return (json, text);
    }

    private async Task<(JsonElement Json, string Text)> Apply(string from, string candidate, string[] write, string[] delete, int? answer = null)
    {
        return await this.Send(JsonSerializer.SerializeToElement(new { project = "App.kimiproj", from, candidate, documents = new { write, delete }, answer = answer ?? this.answers }));
    }

    private async Task<string> Failed(string from, string candidate, string failure)
    {
        var (json, text) = await this.Apply(from, candidate, ["main.kimi"], []);
        Assert.Equal((failure, false), (json.GetProperty("failure").GetString(), json.TryGetProperty("answer", out _)));
        return text;
    }

    private string Line((JsonElement Json, string Text) answer) => this.Neutral(answer.Text.Split('\n')[0]);

    private string At(string file) => Path.Combine(this.directory, file);

    private string Text(string file) => File.ReadAllText(this.At(file));

    // The folder as C:/shop, and the states as #1, #2, ... in the order in which the test reads them.
    private string Neutral(string text) => Regex.Replace(Regex.Replace(text.Replace(this.directory.Replace('\\', '/'), "C:/shop", StringComparison.Ordinal), "\\b[0-9a-f]{32}\\b", "*"), "\\b[0-9a-f]{12}\\b", x =>
    {
        if (!this.numbers.Contains(x.Value))
        {
            this.numbers.Add(x.Value);
        }

        return $"#{this.numbers.IndexOf(x.Value) + 1}";
    });

    private void Write(string file, string text) => File.WriteAllText(this.At(file), text, new UTF8Encoding(false));
}
