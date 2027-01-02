// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Csp;
using Kimi.Pipes;
using Xunit;

namespace XunitTest;

// The editors' side: a server whose client is the test, which plays the editor.
public sealed partial class EditorTextsTest
{
    // The server is found as soon as it watches a project, tells each open text as it is in the question's turn, and is found no longer once it watches the project no more
    // or ends. What a question costs it is a turn: nothing is checked anew, and nothing is told the editor.
    [Fact]
    public async Task AnEditorTellsWhatItHasOpen()
    {
        this.Write("Shop.kimiproj", "OutputKind=\"Library\"");
        this.Write("A.kimi", "func a()\n    return\n");
        var editor = new LspTestClient(pipes: this.time);
        await using (editor)
        {
            await editor.InitializeAsync();
            Assert.False((await this.Ask(this.Shop)).Found); // Nothing is watched yet.
            await editor.OpenAsync(this.Path("A.kimi"), "func a()\r\n    return\r\n");
            await editor.OpenAsync(this.Path("Shop.kimiproj"), "OutputKind=\"Library\" ");
            await this.Ready(this.Shop);
            Assert.Equal([("A.kimi", "func a()\n    return\n"), ("Shop.kimiproj", "OutputKind=\"Library\" ")], await Told("func a()\n    return\n", "OutputKind=\"Library\" "));

            await editor.ChangeAsync(this.Path("A.kimi"), 2, LspTestClient.Range(1, 4, 1, 10, "()"));
            await editor.ChangeAsync(this.Path("Shop.kimiproj"), 2, LspTestClient.Range(90, 0, 90, 1, "x")); // No such line, so its text is not known there any more.
            await Turn();
            Assert.Equal([("A.kimi", "func a()\n    ()\n"), ("Shop.kimiproj", null)], await Told("func a()\n    ()\n"));

            await editor.CloseAsync(this.Path("Shop.kimiproj"));
            await Turn();
            var sent = editor.Received.Count;
            Assert.Equal([("A.kimi", "func a()\n    ()\n")], await Told("func a()\n    ()\n"));
            await Turn();
            Assert.DoesNotContain(editor.Received[sent..], static x => x.TryGetProperty("method", out var method) && method.GetString() is not ("textDocument/publishDiagnostics" or "window/logMessage"));

            await editor.CloseAsync(this.Path("A.kimi"));
            await this.Gone(this.Shop);
            await editor.OpenAsync(this.Path("A.kimi"), "func a()\n    return\n");
            await this.Ready(this.Shop);
        }

        Assert.False((await this.Ask(this.Shop)).Found); // The name went before the server had ended.

        // Behind the answer to a request the server has read all that was sent before it.
        async Task Turn() => await editor.HoverAsync(this.Path("A.kimi"), 0, 0);

        async Task<(string File, string? Text)[]> Told(params string[] texts)
            => [.. (await this.Ask(this.Shop)).Texts.Select(x => (System.IO.Path.GetFileName(x.File.Value), x.Digest is null ? null : Array.Find(texts, y => EditorTexts.DigestOf(y) == x.Digest) ?? "another text")).Order()];
    }

    // What an editor pays whom no AI asks: behind each item of its queue the server looks whether other projects are watched, which allocates nothing while no unit comes or goes.
    [Fact]
    public async Task WhoIsNeverAskedAllocatesNothing()
    {
        this.Write("Shop.kimiproj", "OutputKind=\"Library\"");
        this.Write("A.kimi", "func a()\n    return\n");
        Workspace? workspace = null;
        await using var editor = new LspTestClient(configure: x => workspace = x, pipes: this.time);
        await editor.InitializeAsync();
        await editor.OpenAsync(this.Path("A.kimi"), "func a()\n    return\n");
        await this.Ready(this.Shop);
        await using var offer = this.Offer();
        Assert.Equal(this.Shop, Assert.Single(workspace!.Owners));
        Assert.Equal(0, AllocationMeasurement.Measure(() => offer.Watch(workspace.Owners)));
    }

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(this.Path(name))!);
        File.WriteAllText(this.Path(name), text);
    }

    // Writes it just now, by the test's clock: an editor may not have read it again yet.
    private void WriteNow(string name, string text)
    {
        this.Write(name, text);
        File.SetLastWriteTimeUtc(this.Path(name), this.time.GetUtcNow().UtcDateTime);
    }
}
