// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Text;
using Kimi.Checking;
using Kimi.Pipes;
using Xunit;

namespace XunitTest;

// Settled design 2.5, 3.5: an AI's server asks that of an open editor what it has otherwise than the disk. Here stand the two sides of the question by themselves; each test has
// a folder that no other has, so a pipe of its own, and a clock that it moves itself.
public sealed partial class EditorTextsTest : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    private readonly string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kimi-editor-" + Guid.NewGuid().ToString("N"));
    private readonly TestTime time = new();
    private readonly CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly List<Task> holders = [];

    public EditorTextsTest() => this.end.CancelAfter(LspTestClient.Patience);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SourceIdentity Shop => this.In("Shop.kimiproj");

    public async ValueTask DisposeAsync()
    {
        await this.end.CancelAsync();
        await Task.WhenAll(this.holders).WaitAsync(LspTestClient.Patience);
        this.end.Dispose();
        if (Directory.Exists(this.directory))
        {
            Directory.Delete(this.directory, true);
        }
    }

    // An editor keeps neither the byte order mark nor the kind of line ends apart, so the two sides compare without them. Nothing else is left out.
    [Theory]
    [InlineData("a\nb\n", "a\r\nb\r\n", true)]
    [InlineData("a\nb\n", "a\rb\r", true)]
    [InlineData("a\n\nb", "a\r\r\nb", true)]
    [InlineData("a\nb\n", "\uFEFFa\nb\n", true)]
    [InlineData("a\nb\n", "a\nb", false)]
    [InlineData("a\nb\n", "a\n b\n", false)]
    [InlineData("a", "a\uFEFF", false)]
    public void ADigestIsOfTheTextWithoutItsMarkAndItsKindOfLineEnds(string text, string other, bool same)
        => Assert.Equal(same, EditorTexts.DigestOf(text) == EditorTexts.DigestOf(other));

    // The digest and the lines are spoken between compilers of different versions, so they are fixed to the byte.
    [Fact]
    public async Task TheLinesAreFixed()
    {
        Assert.Equal("edeaaff3f1774ad2888673770c6d64097e391bc362d7d6fb34982ddf0efd18cb", EditorTexts.DigestOf("abc\n"));
        await using var offer = this.Offer((this.In("A.kimi"), "abc\r\n"), (this.In("B.kimi"), null));
        offer.Watch([this.Shop]);
        var path = this.directory.Replace("\\", "\\\\", StringComparison.Ordinal) + (OperatingSystem.IsWindows() ? "\\\\" : "/");
        Assert.Equal(
            [
                """{"form":1,"kimi":"1.2.3"}""",
                $$"""{"digest":"sha256-utf8-lf","texts":[{"file":"{{path}}A.kimi","is":"edeaaff3f1774ad2888673770c6d64097e391bc362d7d6fb34982ddf0efd18cb"},{"file":"{{path}}B.kimi","is":"unknown"}]}""",
            ],
            await this.Say("{\"form\":1,\"want\":\"texts\"}\n"));

        // What is not known is passed over, and who wants something else, or speaks another form, learns whom he met.
        Assert.Equal(2, (await this.Say("{\"want\":\"texts\",\"more\":{\"a\":[1]},\"form\":1}\r\n")).Length);
        Assert.Equal(["""{"form":1,"kimi":"1.2.3"}"""], await this.Say("{\"form\":1,\"want\":\"edits\"}\n"));
        Assert.Equal(["""{"form":1,"kimi":"1.2.3"}"""], await this.Say("{\"form\":2,\"want\":\"texts\"}\n"));
        Assert.Equal(["""{"form":1,"kimi":"1.2.3"}"""], await this.Say("no line of ours\n"));
    }

    // One server has both projects, another one a third, and nobody the fourth. Each says every text that it has open, and a file that two have stands there as each has it.
    [Fact]
    public async Task WhatEverybodyHasOpenComesTogether()
    {
        await using var first = this.Offer((this.In("A.kimi"), "a"), (this.In("C.kimi"), "c"));
        await using var second = this.Offer((this.In("A.kimi"), "b"), (this.In("B.kimi"), null));
        first.Watch([this.Shop, this.In("Lib.kimiproj")]);
        second.Watch([this.In("Other.kimiproj")]);
        await this.Ready(this.Shop, this.In("Lib.kimiproj"), this.In("Other.kimiproj"));
        var said = await this.Ask(this.Shop, this.In("Lib.kimiproj"), this.In("Nobody.kimiproj"), this.In("Other.kimiproj"));
        Assert.Equal((true, null, false), (said.Found, said.NotKnown, said.Late));
        Assert.Equal(
            [(this.In("A.kimi"), EditorTexts.DigestOf("a")), (this.In("A.kimi"), EditorTexts.DigestOf("b")), (this.In("B.kimi"), null), (this.In("C.kimi"), EditorTexts.DigestOf("c"))],
            said.Texts.OrderBy(static x => x.File).ThenBy(static x => x.Digest == EditorTexts.DigestOf("b")));
        said = await this.Ask(this.In("Nobody.kimiproj"));
        Assert.Equal((false, 0, null, false), (said.Found, said.Texts.Length, said.NotKnown, said.Late));
    }

    // A project that is watched no longer is nobody's. Who has the name keeps it, and another server, which tries again, has it behind him.
    [Fact]
    public async Task TheNamesFollowWhatIsWatched()
    {
        var (shop, lib) = (this.Shop, this.In("Lib.kimiproj"));
        await using var second = this.Offer((this.In("B.kimi"), "b"));
        await using (var first = this.Offer((this.In("A.kimi"), "a")))
        {
            first.Watch([shop]);
            await this.Ready(shop);
            second.Watch([shop]);
            await this.time.Awaited(TextsOffer.Again); // It was refused the name.
            Assert.Equal(this.In("A.kimi"), Assert.Single((await this.Ask(shop)).Texts).File);
            first.Watch([shop, lib]);
            await this.Ready(lib);
            first.Watch([lib]);
            await this.Gone(shop);
        }

        Assert.False((await this.Ask(lib)).Found);
        await this.time.Pass(TextsOffer.Again);
        await this.Ready(shop);
        Assert.Equal(this.In("B.kimi"), Assert.Single((await this.Ask(shop)).Texts).File);
    }

    // What the other side says is known, or never will be, or is asked for once more: a server that ends says nothing, or half a line.
    [Theory]
    [InlineData(1, true, null, "{\"form\":1,\"kimi\":\"9.9.9\",\"new\":[1]}\n{\"digest\":\"sha256-utf8-lf\",\"texts\":[],\"new\":{}}\n")]
    [InlineData(1, true, "different forms", "{\"form\":2}\n")]
    [InlineData(1, true, "different forms", "{\"kimi\":\"9.9.9\"}\n")]
    [InlineData(1, true, "different forms", "HTTP/1.1 400 Bad Request\n")]
    [InlineData(1, true, "different forms", "{\"form\":1}\n{\"digest\":\"md5\",\"texts\":[]}\n")]
    [InlineData(1, true, "different forms", "{\"form\":1}\n{\"digest\":\"sha256-utf8-lf\"}\n")]
    [InlineData(1, true, "different forms", "{\"form\":1}\n{\"digest\":\"sha256-utf8-lf\",\"texts\":[{\"file\":\"A.kimi\"}]}\n")]
    [InlineData(1, true, "different forms", "{\"form\":1}\n{\"digest\":\"sha256-utf8-lf\",\"texts\":[null]}\n")]
    [InlineData(2, false, null, "")]
    [InlineData(2, false, null, "{\"form\":1}\n")]
    [InlineData(2, false, null, "{\"form\":1}\n{\"digest\":\"sha256-utf8-lf\",\"texts\":[]}")]
    public async Task WhatIsNoAnswerSaysWhy(int asked, bool found, string? why, string lines)
    {
        var clients = 0;
        this.Hold(async pipe =>
        {
            Interlocked.Increment(ref clients);
            await EditorTexts.Read(System.IO.Pipelines.PipeReader.Create(pipe), this.end.Token);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(lines), this.end.Token);
        });
        var said = await this.Ask(this.Shop);
        Assert.Equal((found, false, asked), (said.Found, said.Late, clients));
        Assert.Empty(said.Texts);
        Assert.Equal(why is null ? null : "an editor of this project could not be asked: the two Kimi speak different forms: one of them is newer", said.NotKnown);
    }

    // Who is there and says nothing, or says only who he is, is waited for as long as the limit says, and no longer; a cancellation ends the wait at once.
    [Theory]
    [InlineData("")]
    [InlineData("{\"form\":1,\"kimi\":\"9.9.9\"}\n")]
    public async Task AServerThatHangsIsWaitedForUntilTheLimit(string hello)
    {
        this.Hold(async pipe =>
        {
            await (hello.Length == 0 ? ValueTask.CompletedTask : pipe.WriteAsync(Encoding.UTF8.GetBytes(hello), this.end.Token));
            await Task.Delay(Timeout.Infinite, this.end.Token);
        });
        var question = this.Ask(this.Shop);
        await this.time.Pass(Limit);
        var said = await question;
        Assert.Equal((true, "somebody has this project open, but did not say in time what is otherwise there", true), (said.Found, said.NotKnown, said.Late));

        using var stop = new CancellationTokenSource();
        question = EditorTexts.Ask([this.Shop], Limit, this.time, stop.Token);
        await this.time.Awaited(Limit);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => question);
    }

    // A client that says nothing, one that does not read, and a queue that does not come to the question hold nobody up but themselves, and that not for good.
    [Fact]
    public async Task AClientThatHangsIsLetGo()
    {
        var taken = new TaskCompletionSource<(SourceIdentity File, string? Text)[]>();
        var turns = new ConcurrentQueue<Task<(SourceIdentity File, string? Text)[]>>();
        await using var offer = new TextsOffer("1.2.3", () => turns.TryDequeue(out var turn) ? turn : Task.FromResult<(SourceIdentity File, string? Text)[]>([(this.In("A.kimi"), "a")]), this.time);
        offer.Watch([this.Shop]);
        await this.Ready(this.Shop);

        using (var silent = ProjectPipe.Connect(ProjectPipe.NameOf(this.Shop), Token, out _)!)
        {
            await this.time.Awaited(TextsOffer.Greeting);
            Assert.Single((await this.Ask(this.Shop)).Texts); // The other instance serves.
            await this.time.Pass(TextsOffer.Greeting);
            Assert.DoesNotContain("digest", await new StreamReader(silent).ReadToEndAsync(Token), StringComparison.Ordinal);
        }

        turns.Enqueue(taken.Task);
        using (var waiting = ProjectPipe.Connect(ProjectPipe.NameOf(this.Shop), Token, out _)!)
        {
            await waiting.WriteAsync("{\"form\":1,\"want\":\"texts\"}\n"u8.ToArray(), Token);
            var said = new StreamReader(waiting).ReadToEndAsync(Token);
            await this.time.Awaited(TextsOffer.Reading);
            while (!turns.IsEmpty)
            {
                this.end.Token.ThrowIfCancellationRequested();
                await Task.Yield(); // Its question has the turn that does not come.
            }

            Assert.Single((await this.Ask(this.Shop)).Texts);
            await this.time.Pass(TextsOffer.Reading);
            Assert.Equal("{\"form\":1,\"kimi\":\"1.2.3\"}\n", await said);
        }
    }

    private string Path(string name) => System.IO.Path.Combine(this.directory, name);

    private SourceIdentity In(string name) => SourceIdentity.FromPath(this.Path(name));

    private TextsOffer Offer(params (SourceIdentity File, string? Text)[] texts) => new("1.2.3", () => Task.FromResult(texts), this.time);

    private Task<EditorTexts> Ask(params SourceIdentity[] projects) => EditorTexts.Ask(projects, Limit, this.time, Token);

    // A server of the test's own at the pipe of a project, Shop where none is named, until the test or the token ends it.
    private void Hold(Func<Stream, Task> answer, SourceIdentity? project = null, CancellationToken? stop = null)
    {
        this.holders.Add(Held());

        async Task Held()
        {
            try
            {
                await ProjectPipe.Hold(ProjectPipe.NameOf(project ?? this.Shop), Answer, stop ?? this.end.Token);
            }
            catch (OperationCanceledException)
            {
            }
        }

        async Task Answer(Stream pipe)
        {
            using (pipe)
            {
                try
                {
                    await answer(pipe);
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException)
                {
                }
            }
        }
    }

    // A server takes its names on a thread of its own: until each is there.
    private async Task Ready(params SourceIdentity[] projects)
    {
        foreach (var project in projects)
        {
            while (!(await this.Ask(project)).Found)
            {
                this.end.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }
    }

    // Until nobody is there any more.
    private async Task Gone(SourceIdentity project)
    {
        while ((await this.Ask(project)).Found)
        {
            this.end.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    // What the holder of Shop answers to some bytes, by lines, until it closes.
    private async Task<string[]> Say(string what)
    {
        await this.Ready(this.Shop);
        using var pipe = ProjectPipe.Connect(ProjectPipe.NameOf(this.Shop), Token, out _)!;
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(what), Token);
        return (await new StreamReader(pipe).ReadToEndAsync(Token)) is [.. var lines, '\n'] ? lines.Split('\n') : ["half a line"];
    }
}
