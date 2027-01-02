// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Compiler;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed class LspHoverTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-hover-" + Guid.NewGuid().ToString("N"));

    public LspHoverTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => TestFolder.DeleteOnceLeft(this.directory);

    [Fact]
    public async Task CompilerTypesPropertiesFunctionsAndLinksReachMarkdownResponses()
    {
        const string Text = "/// A [guide](guide.md#usage).\nstruct Sample\n    /// The count.\n    public var count: i32 = 0\n/// Returns the input.\nfunc value(x: i32) -> i32 => x\n";
        var path = this.Write(Text);
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: "{\"textDocument\":{\"hover\":{\"contentFormat\":[\"html\",\"markdown\",\"plaintext\"]}}}");
        await client.OpenAsync(path, Text);
        var type = await client.WaitForHoverAsync(path, 1, 7, "A ");
        Assert.Equal("markdown", type.GetProperty("contents").GetProperty("kind").GetString());
        var html = Markdig.Markdown.ToHtml(LspTestClient.HoverText(type));
        Assert.Contains("struct Sample", html);
        Assert.Contains("Copy: No", html);
        Assert.Contains("href=\"" + new Uri(Path.Combine(this.directory, "guide.md")).AbsoluteUri + "#usage\"", html);
        var property = Markdig.Markdown.ToHtml(LspTestClient.HoverText(await client.HoverAsync(path, 3, 15)));
        Assert.Contains("The count.", property);
        Assert.Contains("var count: i32", property);
        Assert.DoesNotContain("= 0", property);
        var function = Markdig.Markdown.ToHtml(LspTestClient.HoverText(await client.HoverAsync(path, 5, 6)));
        Assert.Contains("Returns the input.", function);
        Assert.Contains("func value", function);
        Assert.DoesNotContain("=&gt; x", function);
        Assert.Equal(JsonValueKind.Null, (await client.HoverAsync(path, 0, 6)).ValueKind);
    }

    // DECISIONS R5-M180: a link names a document the client opened as the client spelled it and any other by its file URI; opening
    // or closing the linked document respells a link already rendered, also when its unit's result is kept.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinksNameAnOpenDocumentAsTheClientSpelledIt(bool shortName)
    {
        const string Text = "/// See [peer](peer.kimi#top).\nstruct Sample\n";
        const string Peer = "struct Peer\n";
        var path = this.Write(Text);
        var peer = Path.Combine(this.directory, "peer.kimi");
        File.WriteAllText(peer, Peer);
        var spelling = LspTestClient.OtherSpelling(peer, shortName);
        Assert.SkipWhen(spelling is null, "The volume gives the test directory no 8.3 short name.");
        var canonical = $"[peer](<{LspTestClient.Uri(peer)}#top>)";
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: "{\"textDocument\":{\"hover\":{\"contentFormat\":[\"markdown\"]}}}");
        await client.OpenAsync(path, Text);
        await client.WaitForHoverAsync(path, 1, 7, canonical);
        await client.OpenUriAsync(spelling, Peer); // The disk text: the unit's result is kept.
        await client.WaitForHoverAsync(path, 1, 7, $"[peer](<{spelling}#top>)");
        await client.CloseUriAsync(spelling);
        await client.WaitForHoverAsync(path, 1, 7, canonical);
    }

    [Fact]
    public async Task HoverUsesTheDiagnosticQuietPeriodAndUpdatesWithUnchangedEmptyDiagnostics()
    {
        const string Text = "/// Original description.\nstruct Sample\n";
        var path = this.Write(Text);
        long now = 0;
        await using var client = new LspTestClient(clock: () => Interlocked.Read(ref now));
        await client.InitializeAsync("{\"checkQuietPeriodMs\":1000}");
        await client.OpenAsync(path, Text);
        Assert.Equal(JsonValueKind.Null, (await client.HoverAsync(path, 1, 8)).ValueKind);
        Interlocked.Exchange(ref now, 1000);
        await client.RequestAsync("custom/wake");
        var original = LspTestClient.HoverText(await client.WaitForHoverAsync(path, 1, 8, "Original description."));
        await client.ChangeAsync(path, 2, LspTestClient.Range(0, 4, 0, 12, "Updated"));
        Assert.Equal(HoverRenderer.PreviousNotice + "\n\n" + original, LspTestClient.HoverText(await client.HoverAsync(path, 1, 8)));
        Interlocked.Exchange(ref now, 1999);
        Assert.StartsWith(HoverRenderer.PreviousNotice, LspTestClient.HoverText(await client.HoverAsync(path, 1, 8)));
        Interlocked.Exchange(ref now, 2000);
        await client.RequestAsync("custom/wake");
        var updated = LspTestClient.HoverText(await client.WaitForHoverAsync(path, 1, 8, "Updated description."));
        Assert.DoesNotContain(HoverRenderer.PreviousNotice, updated);
        Assert.DoesNotContain(client.Received, x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"textDocument\":{\"hover\":{\"contentFormat\":[]}}}")]
    [InlineData("{\"textDocument\":{\"hover\":{\"contentFormat\":[\"html\"]}}}")]
    [InlineData("{\"textDocument\":{\"hover\":{\"contentFormat\":[\"plaintext\",\"markdown\"]}}}")]
    public async Task AbsentUnsupportedAndPreferredPlaintextFormatsUsePlaintext(string capabilities)
    {
        const string Text = "/// Description.\nstruct Sample\n";
        var path = this.Write(Text);
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: capabilities);
        await client.OpenAsync(path, Text);
        var result = await client.WaitForHoverAsync(path, 1, 8, "Description.");
        Assert.Equal("plaintext", result.GetProperty("contents").GetProperty("kind").GetString());
        Assert.DoesNotContain("```", LspTestClient.HoverText(result));
    }

    [Theory]
    [InlineData("markdown")]
    [InlineData("plaintext")]
    public async Task VariableCompositionAndOperationDescriptionsReachExactProtocolRanges(string format)
    {
        const string Text = "/// The counter.\nstruct Counter\nfunc use(counter: ref/Counter)\n    _ = counter@copy\n";
        var path = this.Write(Text);
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: "{\"textDocument\":{\"hover\":{\"contentFormat\":[\"" + format + "\"]}}}");
        await client.OpenAsync(path, Text);
        var parameter = await client.WaitForHoverAsync(path, 2, 10, "counter: ref{counter}/Counter");
        var body = format == "markdown" ? Markdig.Markdown.ToHtml(LspTestClient.HoverText(parameter)) : LspTestClient.HoverText(parameter);
        Assert.Contains("counter: ref{counter}/Counter", body);
        Assert.Contains("Core: Counter", body);
        Assert.Contains("The counter.", body);
        Assert.Equal(format, parameter.GetProperty("contents").GetProperty("kind").GetString());
        var at = await client.HoverAsync(path, 3, 15);
        var name = await client.HoverAsync(path, 3, 16);
        Assert.Equal(LspTestClient.HoverText(at), LspTestClient.HoverText(name));
        Assert.Contains("Copies the operand", LspTestClient.HoverText(at));
        Assert.Equal(15, at.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal(16, at.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32());
        Assert.Equal(16, name.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal(20, name.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32());
    }

    private string Write(string text)
    {
        File.WriteAllText(Path.Combine(this.directory, "App.kimiproj"), $"OutputKind=\"Library\" Targets={{\"{TargetProfile.Windows.Target}\"}}");
        var path = Path.Combine(this.directory, "main.kimi");
        File.WriteAllText(path, text);
        return path;
    }
}
