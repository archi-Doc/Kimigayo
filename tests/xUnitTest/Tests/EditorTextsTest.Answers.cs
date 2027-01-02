// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Mcp;
using Kimi.Pipes;
using Xunit;

namespace XunitTest;

// The AI's side: what the answers on the files tell of an open editor, whose server is in this process, too, and is found over a real pipe.
public sealed partial class EditorTextsTest
{
    private const string Cart = "public group Cart\n    public func count() -> i32 => 2\n";
    private const string Order = "public group Order\n    public func total() -> i32 => Cart.count() * 3\n";
    private const string Target = "x86_64-pc-windows-msvc";
    private const string Accepted = "ACCEPTED as far as it was checked, Product: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at.";
    private const string AcceptedBut = "ACCEPTED as far as it was checked, Product: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at, nor what NOT SEEN tells.";
    private const string NotSeen = ": what an editor has otherwise than the disk, unsaved or not read again yet: ";
    private const string OfTheDisk = ". This answer is of the disk's text; once it is saved, closed or read again there, try sees it.";

    private SourceIdentity ShopFile => this.In("Shop/Shop.kimiproj");

    // Nobody is there; then an editor has the disk's text with other line ends; then the user types. Every answer on the files says so, and one on an earlier state nothing.
    [Fact]
    public async Task AnAnswerOnTheFilesTellsWhatAnEditorHas()
    {
        this.WriteShop();
        await using var ai = this.Client();
        var (json, text) = await ai.TryAsync();
        Assert.Equal([Accepted, "Answer 1. State #: the files on the disk now. No editor was found."], Head(text, 2));
        Assert.Equal("""{"found":false}""", Editor(json));
        var state = json.GetProperty("state").GetProperty("number").GetString();

        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order.Replace("\n", "\r\n", StringComparison.Ordinal)));
        (json, text) = await ai.TryAsync();
        Assert.Equal([Accepted, "Answer 2. State #: the files on the disk now. An editor has nothing otherwise."], Head(text, 2));
        Assert.Equal("""{"found":true}""", Editor(json));

        await Type(editor, this.Path("Shop/Order.kimi"), 2, Order.Replace("* 3", "* two", StringComparison.Ordinal));
        (json, text) = await ai.TryAsync();
        Assert.Equal([AcceptedBut, "Answer 3. State #: the files on the disk now.", "NOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk, $"Project {this.Spelled("Shop/Shop.kimiproj")}, target {Target}, Debug false. Files are named from {this.Spelled("Shop")}."], Head(text, 4));
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", Editor(json));

        (json, text) = await ai.LookAsync(new { place = new { document = "Cart.kimi" } });
        Assert.Equal(["NOT CHECKED: read from the text alone, so nothing here says that the code is valid.", "Answer 4. State #: the files on the disk now.", "NOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk], Head(text, 3));
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", Editor(json));
        (json, text) = await ai.LookAsync(new { place = new { declaration = "Order.two" } });
        Assert.Contains("\nNothing is shown.\nNOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk + "\nAnswer 5.\n", text, StringComparison.Ordinal);
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", json.GetProperty("editor").GetRawText());

        foreach (var (earlier, told) in new[] { await ai.TryAsync(new { project = "Shop.kimiproj", @base = state }), await ai.LookAsync(new { project = "Shop.kimiproj", at = state }) })
        {
            Assert.False(earlier.GetProperty("state").TryGetProperty("editor", out _));
            Assert.DoesNotContain("ditor", told.Split("\nProject ")[0], StringComparison.Ordinal);
        }
    }

    // The tool run tells it of the files that it read, and nothing of a state that is named: nothing is read for that.
    [Fact]
    public async Task ARunOfTheFilesTellsItToo()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The host runs the Windows target's executables.");
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order + "// mine\n"));
        var (json, text) = await Run(ai, new { kind = "test" });
        Assert.Equal("NoneSelected", json.GetProperty("outcome").GetString());
        Assert.Matches("\\. State [0-9a-f]{12}: the files\\.\nNOT SEEN \\(1\\)" + Regex.Escape(NotSeen + "Order.kimi" + OfTheDisk) + "\n", text);
        Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Order.kimi"}]}}""", Editor(json));
        (json, text) = await Run(ai, new { kind = "test", at = json.GetProperty("state").GetProperty("number").GetString(), debug = true });
        Assert.False(json.GetProperty("state").TryGetProperty("editor", out _));
        Assert.DoesNotContain("ditor", text.Split("\nProject ")[0], StringComparison.Ordinal);
    }

    // Every kind: a tab whose file is gone, a text that the editor's server lost, a project file, and a source of a dependency. Another project's document is none of the
    // state's; and of many the first ten are named.
    [Fact]
    public async Task EachKindOfDocumentIsTold()
    {
        var project = this.WriteShopWithLib();
        this.Write("Other/Other.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\"}}");
        this.Write("Other/other.kimi", "func o()\n    return\n");
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order), ("Shop/Old.kimi", "func old()\n    return\n"), ("Shop/Shop.kimiproj", File.ReadAllText(project) + "\n"), ("Lib/Lib.kimi", "// mine\n"), ("Other/other.kimi", "// mine\n"));
        await editor.ChangeAsync(this.Path("Shop/Order.kimi"), 2, LspTestClient.Range(90, 0, 90, 1, "x"));
        await Turn(editor, this.Path("Shop/Order.kimi"));
        var (json, text) = await ai.TryAsync();
        var lib = this.Spelled("Lib/Lib.kimi");
        Assert.Equal("NOT SEEN (4)" + NotSeen + $"Old.kimi (no such file on the disk), Order.kimi (its text there is not known), Shop.kimiproj, {lib}" + OfTheDisk, Head(text, 3)[2]);
        Assert.Equal($$$"""{"found":true,"otherwise":{"count":4,"items":[{"file":"Old.kimi","why":"NoFile"},{"file":"Order.kimi","why":"TextNotKnown"},{"file":"Shop.kimiproj"},{"file":"{{{lib}}}"}]}}""", Editor(json));

        for (var i = 0; i < 9; i++)
        {
            await editor.OpenAsync(this.Path($"Shop/n{i}.kimi"), "// new\n");
        }

        await Turn(editor, this.Path("Shop/Order.kimi"));
        (json, text) = await ai.TryAsync();
        Assert.Equal((13, 10), (json.GetProperty("state").GetProperty("editor").GetProperty("otherwise").GetProperty("count").GetInt32(), json.GetProperty("state").GetProperty("editor").GetProperty("otherwise").GetProperty("items").GetArrayLength()));
        Assert.Contains("n6.kimi (no such file on the disk), and 3 more. This answer", text, StringComparison.Ordinal);
    }

    // Two servers have a document, and each another text of it: it is told once.
    [Fact]
    public void WhatTwoEditorsHaveIsToldOnce()
    {
        this.WriteShop();
        var (state, order) = (new Session(this.ShopFile).Take(), this.In("Shop/Order.kimi"));
        var view = EditorView.Of(new(true, [(order, EditorTexts.DigestOf(Order)), (order, EditorTexts.DigestOf("// mine\n")), (order, null)]), state, []);
        Assert.Equal(1, view.Otherwise!.Count);
        Assert.Equal(new NotSeenItem("Order.kimi", null), Assert.Single(view.Otherwise.Items!));
    }

    // A project that does not load has no sources in the state, so nothing can be said of an open one: that is told, and of a dependency's too.
    [Theory]
    [InlineData("Shop", false)]
    [InlineData("Shop", true)] // A test's source, which stands elsewhere.
    [InlineData("Lib", false)]
    public async Task WhereAProjectDoesNotLoadItsSourcesAreNotKnown(string broken, bool test)
    {
        var project = this.WriteShopWithLib();
        this.Write("Shop/Shop.kimiproj", "TestSources={\"tests/T.kimi\"} " + File.ReadAllText(project));
        this.Write("Shop/tests/T.kimi", "#Test\nfunc t() => $expect(true)\n");
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(test ? [("Shop/tests/T.kimi", "// mine\n")] : [("Shop/Order.kimi", Order + "// mine\n"), ("Lib/Lib.kimi", "// mine\n")]);
        this.Write($"{broken}/{broken}.kimiproj", "OutputKind=\"Libr");
        var why = (broken == "Shop" ? "the project" : this.Spelled("Lib/Lib.kimiproj")) + " does not load, so what an editor has of its sources otherwise is not known";
        foreach (var (json, text) in new[] { await ai.TryAsync(), await ai.LookAsync(new { place = new { document = "Order.kimi" } }) })
        {
            Assert.Contains($"\nNOT SEEN: {why}. This answer is of the disk's text.\n", text, StringComparison.Ordinal);
            Assert.Equal(why, json.GetProperty("state").GetProperty("editor").GetProperty("notKnown").GetString());
        }
    }

    // A failure behind the reading of the files tells it, too: what is missed may stand in the editor alone.
    [Fact]
    public async Task AFailureOnTheFilesTellsItToo()
    {
        const string other = "x86_64-unknown-linux-musl";
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order), ("Shop/Shop.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\", \"{other}\"}}"));
        foreach (var (json, text) in new[] { await ai.TryAsync(new { target = other }), await ai.LookAsync(new { target = other }), await Run(ai, new { kind = "test", target = other }) })
        {
            Assert.Equal("UnknownTarget", json.GetProperty("reason").GetString());
            Assert.Contains("\nNOT SEEN (1)" + NotSeen + "Shop.kimiproj" + OfTheDisk + "\n", text, StringComparison.Ordinal);
            Assert.Equal("""{"found":true,"otherwise":{"count":1,"items":[{"file":"Shop.kimiproj"}]}}""", json.GetProperty("editor").GetRawText());
        }
    }

    // An editor spells the drive's letter small, a terminal writes it large: the two meet all the same, and the document is the state's.
    [Fact]
    public async Task ADriveSpelledAnotherWayIsTheSame()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // No drive has a letter here.
        }

        this.WriteShop();
        var (small, large) = (char.ToLowerInvariant(this.directory[0]) + this.directory[1..], char.ToUpperInvariant(this.directory[0]) + this.directory[1..]);
        await using var ai = new McpTestClient(new McpProtocol(System.IO.Path.Combine(large, "Shop"), clock: this.time).Answer);
        await using var editor = new LspTestClient(pipes: this.time);
        await editor.InitializeAsync();
        await editor.OpenUriAsync("file:///" + small.Replace('\\', '/') + "/Shop/Order.kimi", "// mine\n"); // As the extension of VS Code sends it.
        await this.Ready(this.ShopFile);
        Assert.Equal("NOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk, Head((await ai.TryAsync()).Text, 3)[2]);
    }

    // A file that was written just now is read again by an editor soon, so its server is asked until it has: nobody is told of a text that is the disk's in a moment. Where it
    // does not come, it is told after two seconds; and of a file that was written before nobody waits.
    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    public async Task AnEditorThatIsAboutToReadAgainIsWaitedFor(int pauses)
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", "// before\n"));
        Assert.Equal("NOT SEEN (1)" + NotSeen + "Order.kimi" + OfTheDisk, Head((await ai.TryAsync()).Text, 3)[2]);

        this.WriteNow("Shop/Order.kimi", Order);
        var answer = ai.TryAsync();
        for (var i = 1; i < pauses; i++)
        {
            await this.time.Pass(ClientStates.Pause);
        }

        await this.time.Awaited(ClientStates.Pause);
        Assert.False(answer.IsCompleted);
        if (pauses == 5)
        {
            await Type(editor, this.Path("Shop/Order.kimi"), 2, Order);
        }

        await this.time.Pass(ClientStates.Pause);
        Assert.Equal(pauses == 5 ? "Answer 2. State #: the files on the disk now. An editor has nothing otherwise." : "Answer 2. State #: the files on the disk now.", Head((await answer).Text, 2)[1]);
    }

    // The user saves an error and mends it while the question waits: the answer is of what stands then, and what stood between is told nowhere.
    [Fact]
    public async Task AnAnswerIsOfWhatStandsWhenTheWaitingEnds()
    {
        this.WriteShop();
        await using var ai = this.Client();
        await using var editor = await this.EditorAsync(("Shop/Order.kimi", Order));
        var before = (await ai.TryAsync()).Json.GetProperty("state").GetProperty("number").GetString();
        this.WriteNow("Shop/Order.kimi", Order.Replace("* 3", "* two", StringComparison.Ordinal));
        var answer = ai.TryAsync();
        await this.time.Awaited(ClientStates.Pause);
        this.WriteNow("Shop/Order.kimi", Order);
        await this.time.Pass(ClientStates.Pause);
        var (json, text) = await answer;
        Assert.Equal([Accepted, "Answer 2. State #: the files on the disk now. An editor has nothing otherwise."], Head(text, 2));
        Assert.Equal(before, json.GetProperty("state").GetProperty("number").GetString());
        Assert.DoesNotContain("Order.kimi", text, StringComparison.Ordinal);
    }

    // Who is there and does not say what it has, now or ever, is told, and the files are checked all the same.
    [Fact]
    public async Task WhatCannotBeKnownIsTold()
    {
        this.WriteShop();
        await using var ai = this.Client();
        using (var hangs = CancellationTokenSource.CreateLinkedTokenSource(this.end.Token))
        {
            this.HoldShop("{\"form\":1}\n", hangs.Token);
            var answer = ai.TryAsync();
            await this.time.Pass(ClientStates.Patience);
            var (json, text) = await answer;
            Assert.Equal([AcceptedBut, "Answer 1. State #: the files on the disk now.", "NOT SEEN: somebody has this project open, but did not say in time what is otherwise there. This answer is of the disk's text."], Head(text, 3));
            Assert.Equal("""{"found":true,"notKnown":"somebody has this project open, but did not say in time what is otherwise there"}""", Editor(json));
            await hangs.CancelAsync();
        }

        await this.Gone(this.ShopFile);
        this.HoldShop("{\"form\":2}\n", this.end.Token);
        Assert.Equal("NOT SEEN: an editor of this project could not be asked: the two Kimi speak different forms: one of them is newer. This answer is of the disk's text.", Head((await ai.TryAsync()).Text, 3)[2]);
    }

    private static string Editor(JsonElement json) => json.GetProperty("state").GetProperty("editor").GetRawText();

    // The first lines, with each state as #.
    private static string[] Head(string text, int lines) => [.. Regex.Replace(text, "\\b[0-9a-f]{12}\\b", "#").Split('\n').Take(lines)];

    // Behind the answer to a request the server has read all that was sent before it.
    private static async Task Turn(LspTestClient editor, string path) => await editor.HoverAsync(path, 0, 0);

    private static async Task Type(LspTestClient editor, string path, int version, string text)
    {
        await editor.ChangeAsync(path, version, LspTestClient.Full(text));
        await Turn(editor, path);
    }

    private static async Task<(JsonElement Json, string Text)> Run(McpTestClient ai, object arguments)
        => McpTestClient.Read(await ai.AskAsync("tools/call", $"\"name\":\"run\",\"arguments\":{JsonSerializer.Serialize(arguments)}"), "run");

    private McpTestClient Client() => new(new McpProtocol(this.Path("Shop"), clock: this.time));

    private string Spelled(string name) => this.Path(name).Replace('\\', '/');

    private void WriteShop()
    {
        this.Write("Shop/Shop.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\"}}");
        this.Write("Shop/Cart.kimi", Cart);
        this.Write("Shop/Order.kimi", Order);
    }

    // The shop with a dependency; gives its project file.
    private string WriteShopWithLib()
    {
        this.WriteShop();
        this.Write("Shop/Shop.kimiproj", $"OutputKind=\"Library\" Targets={{\"{Target}\"}} Dependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}}}");
        this.Write("Lib/Lib.kimiproj", $"PackageId=\"lib\" PackageVersion=\"1\" OutputKind=\"Library\" Targets={{\"{Target}\"}}");
        this.Write("Lib/Lib.kimi", "public group Shelf\n    public func one() -> i32 => 1\n");
        var project = this.Path("Shop/Shop.kimiproj");
        Kimi.DependencyLock.Update(Kimi.DependencyLock.PathForProject(project), Kimi.DependencyResolver.Resolve(project, TestInputs.Disk(), Target, Kimi.Compiler.Compilation.CurrentLanguageVersion, Token), Token);
        return project;
    }

    // An editor that has some documents of the shop open, once its server is found.
    private async Task<LspTestClient> EditorAsync(params (string File, string Text)[] open)
    {
        var editor = new LspTestClient(pipes: this.time);
        await editor.InitializeAsync();
        foreach (var (file, text) in open)
        {
            await editor.OpenAsync(this.Path(file), text);
        }

        await Turn(editor, this.Path(open[0].File));
        await this.Ready(this.ShopFile);
        return editor;
    }

    // A server that says its lines to a question and then nothing until it is stopped.
    private void HoldShop(string lines, CancellationToken stop) => this.Hold(
        async pipe =>
        {
            await EditorTexts.Read(PipeReader.Create(pipe), stop);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(lines), stop);
            await Task.Delay(Timeout.Infinite, stop);
        },
        this.ShopFile,
        stop);
}
