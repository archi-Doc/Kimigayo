// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Mcp;
using Kimi.Pipes;
using Xunit;

namespace XunitTest;

// Settled design 6.4: an apply writes no document that an open editor has otherwise, and says whose turn it is.
public sealed partial class EditorTextsTest
{
    // Refused, with nothing changed on the disk and nothing remembered: once the user has undone it the same request writes, and once he has saved it it meets the conflict that
    // shows his text. Neither that nor the same request once more waits, since the editor has what the disk has.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAnEditorHasOtherwiseIsNotWrittenUnder(bool saves)
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order));
        var request = await RequestAsync(ai, null, Change("Cart.kimi", "=> 2", "=> 3"), Change("Order.kimi", "* 3", "* 4"));
        await Type(editor, this.Path("Shop/Order.kimi"), 2, Order + "// mine\n");
        var files = this.Files();
        var (json, text) = await ai.ApplyAsync(request);
        Assert.Equal(
            "FAILED, held by an editor: of the 2 documents of candidate # an editor has Order.kimi otherwise than the disk, unsaved or not read again yet. Save, undo or close it there, or read it again from the disk; then send the same request.\nNothing was written.\n",
            Regex.Replace(text, "\\b[0-9a-f]{12}\\b", "#"));
        Assert.Equal("HeldByEditor", json.GetProperty("failure").GetString());
        Assert.Equal(files, this.Files());

        if (saves)
        {
            this.WriteNow("Shop/Order.kimi", Order + "// mine\n");
            (json, text) = await ai.ApplyAsync(request);
            Assert.StartsWith("CONFLICT, nothing was written: Order.kimi ", text, StringComparison.Ordinal);
            Assert.Contains("\n+ // mine\n", text, StringComparison.Ordinal);
            Assert.Equal("""{"found":true}""", Editor(json));
            return;
        }

        await Type(editor, this.Path("Shop/Order.kimi"), 3, Order);
        (json, text) = await ai.ApplyAsync(request);
        Assert.StartsWith("APPLIED: 2 documents written.", text, StringComparison.Ordinal);
        Assert.Equal("""{"found":true}""", Editor(json)); // What was written just now is not told, though the editor has not read it again.
        var written = Order.Replace("* 3", "* 4", StringComparison.Ordinal);
        Assert.Equal(written, File.ReadAllText(this.Path("Shop/Order.kimi")));

        this.WriteNow("Shop/Order.kimi", written);
        await Type(editor, this.Path("Shop/Order.kimi"), 4, written);
        Assert.StartsWith("ALREADY APPLIED", (await ai.ApplyAsync(request)).Text, StringComparison.Ordinal);
    }

    // What the editor has otherwise and the candidate leaves as it is keeps nothing from being written, and is told.
    [Fact]
    public async Task AnotherDocumentIsWrittenAndTheUnsavedOneTold()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order + "// mine\n"));
        var (json, text) = await ai.ApplyAsync(await RequestAsync(ai, null, Change("Cart.kimi", "=> 2", "=> 3")));
        Assert.Equal(
            [
                "APPLIED: 1 document written. The files are candidate # now, which was ACCEPTED as far as it was checked, Product.",
                "Answer 3. State #: the files on the disk now, the same as the candidate of this number.",
                "NOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk,
            ],
            Head(text, 3));
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", Editor(json));
    }

    // A document that stands as the candidate has it already is not written, so what the editor has of it keeps nothing from being written.
    [Fact]
    public async Task WhatStandsAlreadyIsNotAskedFor()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order + "// mine\n"));
        var request = await RequestAsync(ai, null, Change("Cart.kimi", "=> 2", "=> 3"), Change("Order.kimi", "* 3", "* 4"));
        this.Write("Shop/Order.kimi", Order.Replace("* 3", "* 4", StringComparison.Ordinal));
        var (json, text) = await ai.ApplyAsync(request);
        Assert.StartsWith("APPLIED: 1 document written", text, StringComparison.Ordinal);
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", Editor(json));
    }

    // A text that the editor's server has lost may be anybody's work.
    [Fact]
    public async Task NothingIsWrittenUnderATextThatIsNotKnown()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order));
        var request = await RequestAsync(ai, null, Change("Order.kimi", "* 3", "* 4"));
        await editor.ChangeAsync(this.Path("Shop/Order.kimi"), 2, LspTestClient.Range(90, 0, 90, 1, "x")); // No such line.
        await Turn(editor, this.Path("Shop/Order.kimi"));
        var files = this.Files();
        Assert.StartsWith("FAILED, held by an editor: of the 1 document of candidate ", (await ai.ApplyAsync(request)).Text, StringComparison.Ordinal);
        Assert.Equal(files, this.Files());
    }

    // The user types while the apply prepares its files: the last question, behind which nothing but the writing comes, sees it.
    [Fact]
    public async Task ALetterTypedMeanwhileIsSeen()
    {
        this.WriteShop();
        var (editor, typed) = (default(LspTestClient), false);
        await using var ai = new McpTestClient(new McpProtocol(this.Path("Shop"), Writer, clock: this.time).Answer);
        await using (editor = await this.EditorAsync(("Shop/Order.kimi", Order)))
        {
            var request = await RequestAsync(ai, null, Change("Order.kimi", "* 3", "* 4"));
            var files = this.Files();
            Assert.StartsWith("FAILED, held by an editor: of the 1 document of candidate ", (await ai.ApplyAsync(request)).Text, StringComparison.Ordinal);
            Assert.Equal((true, files), (typed, this.Files()));
            await Type(editor, this.Path("Shop/Order.kimi"), 3, Order);
            Assert.StartsWith("APPLIED: 1 document written.", (await ai.ApplyAsync(request)).Text, StringComparison.Ordinal);
        }

        DiskWriter Writer(string path, InputState before, InputState after)
        {
            if (!typed)
            {
                typed = true;
                Type(editor!, path, 2, Order + "// mine\n").GetAwaiter().GetResult();
            }

            return new(path, before, after);
        }
    }

    // Two applies one behind the other: the second one waits until the editor has read again what the first one wrote, and nobody is refused.
    [Fact]
    public async Task TheNextApplyWaitsUntilTheEditorHasReadAgain()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order));
        var first = await RequestAsync(ai, null, Change("Order.kimi", "* 3", "* 4"));
        Assert.StartsWith("APPLIED: ", (await ai.ApplyAsync(first)).Text, StringComparison.Ordinal);
        var second = await RequestAsync(ai, first.GetProperty("candidate").GetString(), Change("Order.kimi", "* 4", "* 5"));
        this.WriteNow("Shop/Order.kimi", File.ReadAllText(this.Path("Shop/Order.kimi")));
        var answer = ai.ApplyAsync(second);
        await this.time.Pass(ClientStates.Pause);
        await this.time.Awaited(ClientStates.Pause);
        await Type(editor, this.Path("Shop/Order.kimi"), 2, Order.Replace("* 3", "* 4", StringComparison.Ordinal));
        await this.time.Pass(ClientStates.Pause);
        Assert.StartsWith("APPLIED: ", (await answer).Text, StringComparison.Ordinal);
        Assert.Equal(Order.Replace("* 3", "* 5", StringComparison.Ordinal), File.ReadAllText(this.Path("Shop/Order.kimi")));
    }

    // Where somebody is there and says nothing, nothing is written: behind ten seconds at the beginning, while no file is held, and behind two at the end.
    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 2)]
    public async Task NothingIsWrittenWhereAnEditorSaysNothing(int answers, int seconds)
    {
        this.WriteShop();
        await using var ai = this.Client();
        var request = await RequestAsync(ai, null, Change("Order.kimi", "* 3", "* 4"));
        var files = this.Files();
        this.Hold(
            async pipe =>
            {
                await EditorTexts.Read(PipeReader.Create(pipe), this.end.Token);
                await pipe.WriteAsync(Encoding.UTF8.GetBytes("{\"form\":1}\n" + (answers-- > 0 ? "{\"digest\":\"sha256-utf8-lf\",\"texts\":[]}\n" : string.Empty)), this.end.Token);
                await Task.Delay(Timeout.Infinite, this.end.Token);
            },
            this.ShopFile);
        var answer = ai.ApplyAsync(request);
        await this.time.Pass(TimeSpan.FromSeconds(seconds));
        Assert.Equal(
            "FAILED, held by an editor: somebody has this project open, but did not say in time what is otherwise there. Send the same request again; where that stays so, restart Kimi's server in the editor, or close the editor.\nNothing was written.\n",
            (await answer).Text);
        Assert.Equal(files, this.Files());
    }

    // Who can never be asked does not keep everything from being written for good.
    [Fact]
    public async Task WhereNobodyCanBeAskedItIsWrittenAndTold()
    {
        this.WriteShop();
        await using var ai = this.Client();
        var request = await RequestAsync(ai, null, Change("Order.kimi", "* 3", "* 4"));
        this.HoldShop("{\"form\":2}\n", this.end.Token);
        var text = (await ai.ApplyAsync(request)).Text;
        Assert.StartsWith("APPLIED: 1 document written.", text, StringComparison.Ordinal);
        Assert.Equal("NOT SEEN: an editor of this project could not be asked: the two Kimi speak different forms: one of them is newer. This answer is of the disk's text.", Head(text, 3)[2]);
    }

    // A file that was deleted keeps its tab: it comes back with the text that the tab has, and with another one only when the tab is closed.
    [Fact]
    public async Task ADeletedFileComesBackUnderItsOldTab()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order));
        var gone = await RequestAsync(ai, null, new { document = "Order.kimi", delete = true });
        var (json, text) = await ai.ApplyAsync(gone);
        Assert.StartsWith("APPLIED: 1 document deleted.", text, StringComparison.Ordinal);
        var without = gone.GetProperty("candidate").GetString();
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi","why":"NoFile"}]}}""", Editor((await ai.TryAsync()).Json));

        var other = await RequestAsync(ai, without, new { document = "Order.kimi", create = Order + "// more\n" });
        Assert.StartsWith("FAILED, held by an editor: of the 1 document of candidate ", (await ai.ApplyAsync(other)).Text, StringComparison.Ordinal);
        Assert.False(File.Exists(this.Path("Shop/Order.kimi")));
        var same = await RequestAsync(ai, without, new { document = "Order.kimi", create = Order });
        Assert.StartsWith("APPLIED: 1 document made.", (await ai.ApplyAsync(same)).Text, StringComparison.Ordinal);
    }

    private static object Change(string document, string quote, string text) => new { document, quote, @new = text };

    // The request by which edits of the files, or of a state, are written.
    private static async Task<JsonElement> RequestAsync(McpTestClient ai, string? state, params object[] edits)
    {
        state ??= (await ai.TryAsync()).Json.GetProperty("state").GetProperty("number").GetString();
        return (await ai.TryAsync(new { project = "Shop.kimiproj", @base = state, edits = new[] { edits } })).Json.GetProperty("apply");
    }

    // The files of the shop, those of a writer too, with their bytes.
    private string Files() => string.Join('\n', Directory.GetFiles(this.Path("Shop")).Order(StringComparer.Ordinal).Select(static x => $"{x} {Convert.ToHexString(File.ReadAllBytes(x))}"));
}
