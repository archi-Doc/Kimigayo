// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Csp;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// SPEC 23.5: the tool `try` with edits, as an AI client uses it: a state that it has seen, edited in memory, checked, and edited further. No file is written.
public sealed partial class McpEditTest : IDisposable
{
    private const string Main = "public group G\n    public func one() -> i32 => 1\n    public func two() -> i32 => 2\n";
    private const string Tests = "#Test\nfunc works()\n    $expect(G.one() == 1)\n";
    private const string Util = "public group U\n    public func three() -> i32 => 3\n";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-edit-" + Guid.NewGuid().ToString("N"));

    public McpEditTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    // The whole text of a candidate that is accepted, as an AI reads it, and what its JSON says of the edits.
    [Fact]
    public async Task AnAcceptedCandidateReadsSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", quote = "one() -> i32 => 1", @new = "one() -> i32 => 4 - 3" }, new { document = "Util.kimi", create = Util });
        Assert.Equal(
            Here("""
            ACCEPTED as far as it was checked, Product and Test: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at.
            Answer 2. State #2: a candidate made from state #1; no file was changed.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: accepted, 0 errors, 0 warnings.
            Test: accepted, 0 errors, 0 warnings.
            COMPARED with state #1:
            Product: 0 stayed, 0 new, 0 no longer reported.
            Test: 0 stayed, 0 new, 0 no longer reported.

            NOT CHECKED (1):
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            EDITED (2), places and - lines are those of state #1, + lines the candidate's:
            main.kimi:2:17 to 2:34: edited
            -     public func one() -> i32 => 1
            +     public func one() -> i32 => 4 - 3
            Util.kimi: created
            + public group U
            +     public func three() -> i32 => 3

            DIAGNOSTICS: none.

            FILES READ (4): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#2","from":"#1","start":"files:1"}

            To run its tests call run with {"project":"C:/work/App/App.kimiproj","kind":"test","target":"x86_64-pc-windows-msvc","at":"#2","documents":["Util.kimi","main.kimi"]}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["Util.kimi","main.kimi"],"delete":[]},"answer":2}

            """.ReplaceLineEndings("\n")),
            this.Neutral(text, state));
        Assert.Equal(
            """{"count":2,"items":[{"at":{"file":"main.kimi","line":2,"character":17,"endLine":2,"endCharacter":34},"change":"Edited","taken":{"text":"    public func one() -> i32 => 1\n"},"given":{"text":"    public func one() -> i32 => 4 - 3\n"}},{"at":{"file":"Util.kimi"},"change":"Created","given":{"text":"public group U\n    public func three() -> i32 => 3\n"}}],"since":"#1"}""",
            this.Neutral(json.GetProperty("edited").GetRawText(), state));
        Assert.Equal("""{"number":"#2","now":false,"candidate":true,"from":"#1"}""", this.Neutral(json.GetProperty("state").GetRawText(), state));
        Assert.Equal(["App.kimiproj", "main.kimi", "t.kimi"], this.Files());
        Assert.Equal(Main, File.ReadAllText(this.At("App/main.kimi")));
    }

    // The whole text of a candidate that is rejected: the edited lines beside the error that they make.
    [Fact]
    public async Task ARejectedCandidateReadsSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (_, text) = await Edit(client, state, new { document = "main.kimi", quote = "=> 2", @new = "=> none" });
        Assert.Equal(
            """
            REJECTED: 1 error, 0 warnings.
            Answer 2. State #2: a candidate made from state #1; no file was changed.
            Project C:/work/App/App.kimiproj, target x86_64-pc-windows-msvc, Debug false. Files are named from C:/work/App.
            Product: rejected, 1 error, 0 warnings.
            Test: rejected, 1 error, 0 warnings.
            COMPARED with state #1:
            Product: 0 stayed, 1 new, 0 no longer reported.
            Test: 0 stayed, 1 new, 0 no longer reported.

            NOT CHECKED (1):
            - Nothing was built or run.
            Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), to the end: 1 project file looked at.

            EDITED (1), places and - lines are those of state #1, + lines the candidate's:
            main.kimi:3:30 to 3:34: edited
            -     public func two() -> i32 => 2
            +     public func two() -> i32 => none

            DIAGNOSTICS (1), each once, with the units that gave it:
            1. error UnresolvedBinding_Kd, Language, in Product and Test, new
            main.kimi:3:33 to 3:37
            Required Name or Type information remains unresolved after final Binding
            3 |     public func two() -> i32 => none
              |                                 ^^^^

            FILES READ (3): not listed. For their names and SHA-256 call try with {"project":"C:/work/App/App.kimiproj","base":"#2","from":"#1","start":"files:1"}

            To write this candidate to the files call apply with {"project":"C:/work/App/App.kimiproj","from":"#1","candidate":"#2","documents":{"write":["main.kimi"],"delete":[]},"answer":2}

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state));
    }

    // The whole text and data of a quotation that is there three times: nothing is made, and each place has its line.
    [Fact]
    public async Task APlaceThatIsNotDecidedReadsSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", quote = "public ", @new = string.Empty });
        Assert.Equal(
            """
            FAILED, place not decided (argument "edits"): 1 of 1 edits cannot be made on state #1, so none was.
            Nothing was checked.
            Edit 1, place not decided (SeveralPlaces): main.kimi has this quotation 3 times, and it must stand there exactly once. Quote more of the text around the place that you mean.
            searched: main.kimi:1:1 to 4:1
            main.kimi:1:1 to 1:8
            1 | public group G
              | ^^^^^^^
            main.kimi:2:5 to 2:12
            2 |     public func one() -> i32 => 1
              |     ^^^^^^^
            main.kimi:3:5 to 3:12
            3 |     public func two() -> i32 => 2
              |     ^^^^^^^

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state));
        Assert.Equal(
            """{"failure":"PlaceNotDecided","message":"1 of 1 edits cannot be made on state #1, so none was.","argument":"edits","edits":{"count":1,"items":[{"edit":1,"failure":"PlaceNotDecided","reason":"SeveralPlaces","file":"main.kimi","message":"main.kimi has this quotation 3 times, and it must stand there exactly once. Quote more of the text around the place that you mean.","searched":{"file":"main.kimi","line":1,"character":1,"endLine":4,"endCharacter":1},"places":{"count":3,"items":[{"at":{"file":"main.kimi","line":1,"character":1,"endLine":1,"endCharacter":8},"excerpt":{"line":1,"text":"public group G","start":0,"length":7}},{"at":{"file":"main.kimi","line":2,"character":5,"endLine":2,"endCharacter":12},"excerpt":{"line":2,"text":"    public func one() -> i32 => 1","start":4,"length":7}},{"at":{"file":"main.kimi","line":3,"character":5,"endLine":3,"endCharacter":12},"excerpt":{"line":3,"text":"    public func two() -> i32 => 2","start":4,"length":7}}]}}]}}""",
            this.Neutral(json.GetRawText(), state));
    }

    // The whole text and data of a conflict: a new document whose name is taken. Every failed edit of the call is told, whatever its kind; none is made.
    [Fact]
    public async Task AConflictReadsSo()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { document = "main.kimi", create = Util }, new { document = "Util.kimi", create = Util }, new { document = "main.kimi", quote = "three", @new = "four" }, new { document = "App.kimiproj", delete = true });
        Assert.Equal(
            """
            FAILED, conflict (argument "edits"): 3 of 4 edits cannot be made on state #1, so none was.
            Nothing was checked.
            Edit 1, conflict (AlreadyThere): main.kimi is there already. "create" makes a new document; to replace this one whole send "content".
            Edit 3, place not decided (NoPlace): In state #1 main.kimi does not have this quotation. It must stand there character by character, blanks too; only the kinds of line ends count as one. No similar place was looked for.
            searched: main.kimi:1:1 to 4:1
            Edit 4, invalid edits (ProjectOrLockFile): App.kimiproj is no source, and only sources are edited here. Change it on the disk, then call try without "base".

            """.ReplaceLineEndings("\n"),
            this.Neutral(text, state));
        Assert.Equal("""{"edit":1,"failure":"Conflict","reason":"AlreadyThere","file":"main.kimi","message":"main.kimi is there already. \"create\" makes a new document; to replace this one whole send \"content\"."}""", json.GetProperty("edits").GetProperty("items")[0].GetRawText());

        // Nothing is remembered of it, and the state can be edited as before.
        Assert.Equal("NoLongerKept", (await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Json.GetProperty("failure").GetString());
        Assert.True((await Edit(client, state, new { document = "Util.kimi", create = Util })).Json.GetProperty("accepted").GetBoolean());
    }

    // Settled design 9.1: a place that is not decided, a state that is another than the edit needs, and an edit that may not be made are told apart, and each
    // reason has a sentence of its own.
    [Fact]
    public void EachReasonHasItsKindAndItsSentence()
    {
        var failures = Array.ConvertAll(Enum.GetValues<EditReason>(), x => FailedEdit.Create(new(1, x, SourceIdentity.FromPath(this.At("App/main.kimi")), 2) { Name = "G.one", Search = new(1, []), Parts = [] }, SourceIdentity.FromPath(this.At("App/App.kimiproj")), "0123456789ab", null));
        Assert.Equal(["NoPlace", "SeveralPlaces", "NoDeclaration", "SeveralDeclarations", "GivenByTheLanguage", "ModuleNotRead", "StartShared", "EndUnsure", "PartGuessed", "PartNotThere"], failures.Where(static x => x.Failure == TryFailureKind.PlaceNotDecided).Select(static x => x.Reason.ToString()));
        Assert.Equal(["AlreadyThere", "NotThere", "AnotherState", "NotRead"], failures.Where(static x => x.Failure == TryFailureKind.Conflict).Select(static x => x.Reason.ToString()));
        Assert.All(failures.Skip(14), static x => Assert.Equal(TryFailureKind.InvalidChangeSet, x.Failure));
        Assert.Equal(failures.Length, failures.Select(static x => x.Message).Distinct().Count());
    }

    // The shape of the edits is refused before anything is looked at, by the number of the edit, with what it should be; an unknown member by its name.
    [Theory]
    [InlineData("[]", "BadArgument", "needs 1 to 4 proposals")]
    [InlineData("[[]]", "BadArgument", "each a list of at least one edit")]
    [InlineData("{}", "BadArgument", "needs a list of proposals")]
    [InlineData("[{\"document\":\"a\",\"delete\":true}]", "BadArgument", "[[{\"document\":")]
    [InlineData("[[{\"document\":\"a\",\"delete\":true}],[{\"document\":\"a\",\"content\":\"\"}],[{\"document\":\"a\",\"delete\":true}],[{\"document\":\"a\",\"delete\":true}],[{\"document\":\"a\",\"delete\":true}]]", "BadArgument", "needs 1 to 4 proposals. Edits that belong together stand in one list, [[a,b]]")]
    [InlineData("[[{\"document\":\"a\",\"delete\":true}],[{\"document\":\"a\",\"delete\":true},{\"delete\":true}]]", "BadArgument", "Edit 2 of proposal 2 names no \"document\".")]
    [InlineData("[[{\"document\":\"a\",\"delete\":true}],[]]", "BadArgument", "each a list of at least one edit")]
    [InlineData("[[1]]", "BadArgument", "Edit 1 must be an object.")]
    [InlineData("[[{\"document\":\"a\",\"delete\":true},{\"delete\":true}]]", "BadArgument", "Edit 2 names no \"document\".")]
    [InlineData("[[{\"document\":\"\",\"delete\":true}]]", "BadArgument", "Edit 1 names no \"document\".")]
    [InlineData("[[{\"document\":\"a\"}]]", "BadArgument", "Edit 1 must do exactly one thing")]
    [InlineData("[[{\"document\":\"a\",\"content\":\"\",\"delete\":true}]]", "BadArgument", "must do exactly one thing")]
    [InlineData("[[{\"document\":\"a\",\"quote\":\"a\",\"new\":\"b\",\"content\":\"c\"}]]", "BadArgument", "must do exactly one thing")]
    [InlineData("[[{\"document\":\"a\",\"new\":\"b\",\"create\":\"c\"}]]", "BadArgument", "must do exactly one thing")]
    [InlineData("[[{\"document\":\"a\",\"new\":\"b\"}]]", "BadArgument", "To replace the whole document send \"content\".")]
    [InlineData("[[{\"document\":\"a\",\"quote\":\"b\"}]]", "BadArgument", "an empty text to delete it")]
    [InlineData("[[{\"document\":\"a\",\"quote\":\"\",\"new\":\"b\"}]]", "BadArgument", "has an empty \"quote\"")]
    [InlineData("[[{\"document\":\"a\",\"delete\":false}]]", "BadArgument", "Edit 1 has \"delete\":false: send \"delete\":true, or leave it out.")]
    [InlineData("[[{\"document\":\"a\",\"as\":\"1\"}]]", "BadArgument", "the number of a state")]
    [InlineData("[[{\"document\":1,\"delete\":true}]]", "BadArgument", "needs a text in \"document\"")]
    [InlineData("[[{\"document\":\"a\",\"name\":\"G.one\",\"new\":\"\"}]]", "UnknownArgument", "Edit 1 has a member \"name\", which try does not know; an edit has document with quote and new, content, create, delete or as; or declaration with new, and where they are wanted part, quote and document; or repair alone.")]
    [InlineData("[[{\"declaration\":\"\",\"new\":\"\"}]]", "BadArgument", "Edit 1 has an empty \"declaration\": name one from the outermost on, as in Group.Type.member.")]
    [InlineData("[[{\"declaration\":\"G.one\"}]]", "BadArgument", "Edit 1 has \"declaration\" without \"new\": say what takes its place, an empty text to delete it.")]
    [InlineData("[[{\"declaration\":\"G.one\",\"document\":\"\",\"new\":\"\"}]]", "BadArgument", "Edit 1 names no \"document\".")]
    [InlineData("[[{\"declaration\":\"G.one\",\"delete\":true}]]", "BadArgument", "Edit 1 has \"declaration\" with \"content\", \"create\", \"delete\" or \"as\", which are of a whole document: \"new\" takes the place of a declaration, and an empty one deletes it.")]
    [InlineData("[[{\"declaration\":\"G.one\",\"new\":\"\",\"content\":\"\"}]]", "BadArgument", "which are of a whole document")]
    [InlineData("[[{\"declaration\":\"G.one\",\"content\":\"\"}]]", "BadArgument", "which are of a whole document")]
    [InlineData("[[{\"declaration\":\"G.one\",\"new\":\"\",\"part\":\"Body\"}]]", "BadArgument", "Edit 1 needs in \"part\" one of whole, signature, body, before, after, end.")]
    [InlineData("[[{\"document\":\"a\",\"quote\":\"b\",\"new\":\"\",\"part\":\"body\"}]]", "BadArgument", "Edit 1 has \"part\" without \"declaration\", of which it is a part.")]
    [InlineData("[[{\"declaration\":\"G.one\",\"part\":\"before\",\"quote\":\"a\",\"new\":\"\"}]]", "BadArgument", "Edit 1 has \"quote\" with \"part\":\"before\", which is a place between lines, without a text.")]
    [InlineData("[[{\"declaration\":\"G.one\",\"part\":\"after\",\"quote\":\"a\",\"new\":\"\"}]]", "BadArgument", "\"part\":\"after\", which is a place between lines")]
    [InlineData("[[{\"declaration\":\"G.one\",\"part\":\"end\",\"quote\":\"a\",\"new\":\"\"}]]", "BadArgument", "\"part\":\"end\", which is a place between lines")]
    [InlineData("[[{\"declaration\":\"G.one\",\"quote\":\"\",\"new\":\"\"}]]", "BadArgument", "has an empty \"quote\"")]
    [InlineData("[[{\"repair\":\"0123456789ab:t:false:Product:1:1\",\"declaration\":\"G.one\"}]]", "BadArgument", "has \"repair\" with another member")]
    [InlineData("[[{\"document\":\"a\",\"start\":3}]]", "UnknownArgument", "has a member \"start\"")]
    [InlineData("[[{\"repair\":\"0123456789ab:t:false:Product:1:1\",\"document\":\"a\"}]]", "BadArgument", "Edit 1 has \"repair\" with another member: a repair holds its document, its places and its texts.")]
    [InlineData("[[{\"repair\":1}]]", "BadArgument", "Edit 1 needs a text in \"repair\".")]
    [InlineData("[[{\"repair\":\"Product:17:1\"}]]", "BadArgument", "Edit 1 needs in \"repair\" the text that an answer gives with a repair, such as 0570a0227154:x86_64-pc-windows-msvc:false:Product:17:1.")]
    public void AWrongEditIsRefusedByItsNumber(string edits, string reason, string said)
    {
        var failure = Assert.Throws<TryException>(() => TryArguments.Read(JsonElement.Parse($"{{\"base\":\"0123456789ab\",\"edits\":{edits}}}"))).Failure;
        Assert.Equal((TryFailureKind.InvalidRequest, reason, "edits"), (failure.Failure, failure.Reason.ToString(), failure.Argument));
        Assert.Contains(said, failure.Message, StringComparison.Ordinal);
    }

    // Settled design 2.4: edits name the state that was seen, never what the files are now; the rest of an answer is asked for on the candidate.
    [Fact]
    public async Task EditsNeedAStateAndNoPlaceToGoOn()
    {
        await using var client = this.Client();
        var state = await this.Take(client);
        object[][] edits = [[new { document = "main.kimi", delete = true }]];
        Assert.Equal("EditsWithoutBase", (await client.TryAsync(new { project = "App", edits })).Json.GetProperty("reason").GetString());
        Assert.Equal("EditsWithStart", (await client.TryAsync(new { project = "App", @base = state, edits, start = "diagnostics:1" })).Json.GetProperty("reason").GetString());
        foreach (var (document, reason) in new[] { ("compiler://Kimi/Array.kimi", "DependencyFile"), ("../Other/x.kimi", "OutsideTheProject"), (this.At("App/main.kimi"), null), ("./main.kimi", null) })
        {
            var (json, _) = await Edit(client, state, new { document, content = Main });
            Assert.Equal(reason, json.TryGetProperty("edits", out var failed) ? failed.GetProperty("items")[0].GetProperty("reason").GetString() : null);
            Assert.True(reason is not null || json.GetProperty("edited").GetProperty("items")[0].GetProperty("change").GetString() == "Unchanged");
        }

        Assert.Equal("BadArgument", (await Edit(client, state, new { document = "a\0.kimi", content = Main })).Json.GetProperty("reason").GetString());
        var gone = (await Edit(client, state, new { document = "main.kimi", @as = "0123456789ab" })).Json;
        Assert.Equal(("NoLongerKept", "as"), (gone.GetProperty("failure").GetString(), gone.GetProperty("argument").GetString()));
    }

    // A document with Japanese, characters outside the BMP and CRLF is edited by a quotation of several lines with LF; only the place changes, and the new lines end
    // as the others do. The same edits sent again are the same candidate.
    [Fact]
    public async Task ADocumentWithCrlfIsEditedByLinesWithLf()
    {
        var main = ("// 日本 😀\n" + Main).ReplaceLineEndings("\r\n");
        await using var client = this.Client();
        this.Write("App/main.kimi", "\uFEFF" + main);
        var state = await this.Take(client);
        object[] edits = [new { document = "main.kimi", quote = "😀\npublic group G\n    public func one()", @new = "😀 二\n// 三\npublic group G\n    public func one()" }];
        var (json, text) = await Edit(client, state, edits);
        Assert.True(json.GetProperty("accepted").GetBoolean(), text);
        Assert.Equal("// 日本 😀 二\r\n// 三\r\n", json.GetProperty("edited").GetProperty("items")[0].GetProperty("given").GetProperty("text").GetString());
        Assert.Contains("main.kimi:1:7 to 3:22: edited\n- // 日本 😀\n+ // 日本 😀 二\n+ // 三\n", text, StringComparison.Ordinal);
        Assert.Equal(Number(json), Number((await Edit(client, state, edits)).Json));

        this.Write("App/main.kimi", "\uFEFF" + main.Replace("😀", "😀 二\r\n// 三", StringComparison.Ordinal));
        Assert.Equal(Number(json), Number((await client.TryAsync(new { project = "App" })).Json));
    }

    // Edit after edit without a file: a rejected candidate is kept and can be mended, a later one makes what an earlier one deleted, and one that comes back to the
    // state in which it began is that state. What a user writes in between is in no candidate.
    [Fact]
    public async Task ACandidateIsEditedFurther()
    {
        await using var client = this.Client();
        var first = await this.Take(client);
        var rejected = await Edit(client, first, new { document = "t.kimi", delete = true });
        Assert.Contains("t.kimi", rejected.Text, StringComparison.Ordinal);
        Assert.False(rejected.Json.GetProperty("accepted").GetBoolean());
        this.Write("App/main.kimi", "the user writes");
        this.Write("App/App.kimiproj", "Targets={");
        var mended = await Edit(client, Number(rejected.Json), new { document = "t.kimi", create = Tests.Replace("one", "two", StringComparison.Ordinal).Replace("1", "2", StringComparison.Ordinal) });
        Assert.True(mended.Json.GetProperty("accepted").GetBoolean(), mended.Text);
        Assert.Contains("+     $expect(G.two() == 2)\n", mended.Text, StringComparison.Ordinal);
        var back = await Edit(client, Number(mended.Json), new { document = "t.kimi", @as = first });
        Assert.Equal(first, Number(back.Json));
        Assert.Contains($"State {first}: a candidate made from state {Number(mended.Json)}; no file was changed. The same files were on the disk when you asked for them before.", back.Text, StringComparison.Ordinal);

        // The last source may go; a state in which a document is not there takes it away.
        var none = await Edit(client, first, new { document = "main.kimi", delete = true });
        Assert.Contains("main.kimi: deleted\n- public group G\n", none.Text, StringComparison.Ordinal);
        var away = await Edit(client, first, new { document = "main.kimi", @as = Number(none.Json) });
        Assert.Equal(Number(none.Json), Number(away.Json));
    }

    // What a state is follows from the request: a candidate that somebody has written is the disk's state, too, and the answer says that both are the same.
    [Fact]
    public async Task ACandidateThatIsWrittenIsTheDisks()
    {
        await using var client = this.Client();
        var first = await this.Take(client);
        var (made, _) = await Edit(client, first, new { document = "main.kimi", content = Main + "// more\n" });
        var number = Number(made);
        Assert.Contains($"State {number}: a candidate that you made before; no file was changed for it.", (await client.TryAsync(new { project = "App", @base = number })).Text, StringComparison.Ordinal);
        Assert.Contains($"State {first}: as you saw it before; its files were not read again", (await client.TryAsync(new { project = "App", @base = first })).Text, StringComparison.Ordinal);

        this.Write("App/main.kimi", Main + "// more\n");
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.StartsWith($"ACCEPTED as far as it was checked, Product and Test: 0 errors, 0 warnings. What NOT CHECKED lists was not looked at.\nAnswer {json.GetProperty("answer")}. State {number}: the files on the disk now, the same as the candidate of this number. No editor was found.\n", text, StringComparison.Ordinal);
        Assert.Contains($"CHANGED (1) on the disk since you were last told of each:\nmain.kimi: changed\n", text, StringComparison.Ordinal);
        Assert.Equal((true, true), (json.GetProperty("state").GetProperty("now").GetBoolean(), json.GetProperty("state").GetProperty("candidate").GetBoolean()));
        Assert.False(json.TryGetProperty("edited", out _));
        (json, text) = await client.TryAsync(new { project = "App", @base = number });
        Assert.Contains("a candidate that you made before; no file was changed for it. The same files were on the disk when you asked for them before.", text, StringComparison.Ordinal);
        Assert.True(json.GetProperty("state").GetProperty("seen").GetBoolean());
        Assert.Contains($"State {number}: a candidate made from state {number}; no file was changed.", (await Edit(client, number, new { document = "main.kimi", quote = "// more", @new = "// more" })).Text, StringComparison.Ordinal);
    }

    // Settled design 2.4: where the disk is not the candidate that the client has not written yet, or has written otherwise, the answer says so.
    [Fact]
    public async Task ADiskThatIsNotTheCandidateSaysSo()
    {
        var main = Main.ReplaceLineEndings("\r\n");
        await using var client = this.Client();
        this.Write("App/main.kimi", main);
        var (first, _) = await client.TryAsync(new { project = "App" });
        Assert.False(first.GetProperty("state").TryGetProperty("notCandidates", out _));
        var number = Number((await Edit(client, Number(first), new { document = "main.kimi", quote = "=> 2", @new = "=> 3" })).Json);

        // Written with LF into a document with CRLF.
        this.Write("App/main.kimi", Main.Replace("=> 2", "=> 3", StringComparison.Ordinal));
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Contains($" State {Number(json)}: the files on the disk now; they are not candidate {number}, which was made last. No editor was found.\n", text, StringComparison.Ordinal);
        Assert.Equal(number, NotCandidate(json));
        Assert.False((await client.TryAsync(new { project = "App", @base = Number(json) })).Json.GetProperty("state").TryGetProperty("notCandidates", out _));

        // The newest one is named; and one that was on the disk has been written, whatever comes after it.
        var newest = Number((await Edit(client, number, new { document = "Util.kimi", create = Util })).Json);
        Assert.Equal(newest, NotCandidate((await client.TryAsync(new { project = "App" })).Json));
        this.Write("App/main.kimi", main.Replace("=> 2", "=> 3", StringComparison.Ordinal));
        Assert.Equal(number, Number((await client.TryAsync(new { project = "App" })).Json));
        this.Write("App/Util.kimi", Util);
        Assert.Equal(newest, Number((await client.TryAsync(new { project = "App" })).Json));
        this.Write("App/main.kimi", main);
        Assert.False((await client.TryAsync(new { project = "App" })).Json.GetProperty("state").TryGetProperty("notCandidates", out _));
    }

    // The disk is a candidate, too, but not the one made last: a client that forgot to write its last edit reads which it is not. It is said until the disk is that
    // one, whatever is asked for by its number meanwhile, and no more afterwards.
    [Fact]
    public async Task ADiskThatIsAnEarlierCandidateIsNotTheLast()
    {
        await using var client = this.Client();
        var first = await this.Take(client);
        var earlier = Number((await Edit(client, first, new { document = "main.kimi", quote = "=> 2", @new = "=> 3" })).Json);
        var last = Number((await Edit(client, earlier, new { document = "Util.kimi", create = Util })).Json);
        this.Write("App/main.kimi", Main.Replace("=> 2", "=> 3", StringComparison.Ordinal));
        foreach (var asked in (string[])[earlier, last])
        {
            var (json, text) = await client.TryAsync(new { project = "App" });
            Assert.Contains($" State {earlier}: the files on the disk now, the same as the candidate of this number; they are not candidate {last}, which was made last. No editor was found.\n", text, StringComparison.Ordinal);
            Assert.Equal($$$"""{"number":"{{{earlier}}}","now":true,"candidate":true,"notCandidates":["{{{last}}}"],"editor":{"found":false}}""", json.GetProperty("state").GetRawText());
            Assert.Null(NotCandidate((await client.TryAsync(new { project = "App", @base = asked })).Json));
        }

        Assert.Equal(last, NotCandidate((await client.TryAsync(new { project = "App" })).Json));
        this.Write("App/Util.kimi", Util);
        Assert.Contains($" State {last}: the files on the disk now, the same as the candidate of this number. No editor was found.\n", (await client.TryAsync(new { project = "App" })).Text, StringComparison.Ordinal);
        File.Delete(this.At("App/Util.kimi"));
        Assert.Contains($" State {earlier}: the files on the disk now, the same as the candidate of this number. No editor was found.\n", (await client.TryAsync(new { project = "App" })).Text, StringComparison.Ordinal);
    }

    // An edit is taken back by "as": the candidate is a state that was on the disk before, and is named where the disk is not it again.
    [Fact]
    public async Task AnUndoThatIsWrittenOtherwiseSaysSo()
    {
        await using var client = this.Client();
        var first = await this.Take(client);
        this.Write("App/main.kimi", Main + "// more\n");
        var second = await this.Take(client);
        Assert.Equal(first, Number((await Edit(client, second, new { document = "main.kimi", @as = first })).Json));
        this.Write("App/main.kimi", Main.ReplaceLineEndings("\r\n"));
        var (json, text) = await client.TryAsync(new { project = "App" });
        Assert.Contains($" State {Number(json)}: the files on the disk now; they are not candidate {first}, which was made last. No editor was found.\n", text, StringComparison.Ordinal);
        Assert.Equal(first, NotCandidate(json));
    }

    // A candidate that another one was made from is not meant any more, and once the later one was written, none is.
    [Fact]
    public async Task ARejectedCandidateIsForgottenWithItsMend()
    {
        await using var client = this.Client();
        var rejected = Number((await Edit(client, await this.Take(client), new { document = "main.kimi", quote = "=> 2", @new = "=> none" })).Json);
        var mended = Number((await Edit(client, rejected, new { document = "main.kimi", quote = "=> none", @new = "=> 3" })).Json);
        Assert.Equal(mended, NotCandidate((await client.TryAsync(new { project = "App" })).Json));
        this.Write("App/main.kimi", Main.Replace("=> 2", "=> 3", StringComparison.Ordinal));
        Assert.Equal(mended, await this.Take(client));
        this.Write("App/main.kimi", Main + "// by hand\n");
        Assert.Null(NotCandidate((await client.TryAsync(new { project = "App" })).Json));
        Assert.Contains($"state {rejected} of ", (await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Text, StringComparison.Ordinal); // It is still kept.
    }

    // A candidate is its project's, also where another one has the same files and so the same numbers; one that is not kept any more is not named.
    [Fact]
    public async Task ACandidateOfAnotherProjectIsNotNamed()
    {
        this.WriteApp("Copy/App");
        await using var client = this.Client();
        var first = await this.Take(client);
        var made = Number((await Edit(client, first, new { document = "main.kimi", content = Main + "// more\n" })).Json);
        var (copy, _) = await client.TryAsync(new { project = "Copy/App" });
        Assert.Equal((first, null), (Number(copy), NotCandidate(copy)));
        Assert.Equal(made, NotCandidate((await client.TryAsync(new { project = "App" })).Json));

        Assert.Equal(made, Number((await EditCopy(first, "// more\n")).Json));
        for (var i = 0; i < 4; i++)
        {
            Assert.False((await EditCopy(made, $"// {i}\n")).Json.TryGetProperty("released", out _));
        }

        var gone = Assert.Single((await EditCopy(made, "// 4\n")).Json.GetProperty("released").EnumerateArray());
        Assert.Equal((this.At("App/App.kimiproj").Replace('\\', '/'), made), (gone.GetProperty("project").GetString(), gone.GetProperty("number").GetString()));
        var (json, _) = await client.TryAsync(new { project = "App" });
        Assert.Equal((first, null), (Number(json), NotCandidate(json)));

        Task<(JsonElement Json, string Text)> EditCopy(string state, string more) => client.TryAsync(new { project = "Copy/App", @base = state, edits = new object[][] { [new { document = "main.kimi", content = Main + more }] } });
    }

    // A quotation or a whole text of many lines is told by the lines that differ, however many equal ones stand before them, with the line at which they begin.
    [Fact]
    public async Task ALongEditIsToldByTheLinesThatDiffer()
    {
        await using var client = this.Client();
        var text = string.Concat(Enumerable.Range(1, 40).Select(static i => $"// line {i}\n"));
        this.Write("App/long.kimi", text);
        this.Write("App/whole.kimi", text + "// end\n");
        this.Write("App/ends.kimi", "// 1\r\n// 2\n");
        var state = await this.Take(client);
        var quote = string.Concat(Enumerable.Range(11, 20).Select(static i => $"// line {i}\n"));
        var (json, answer) = await Edit(
            client,
            state,
            new { document = "long.kimi", quote, @new = quote.Replace("line 28", "row 28", StringComparison.Ordinal) },
            new { document = "whole.kimi", content = text.Replace("line 33\n", "row 33\n// more\n", StringComparison.Ordinal) + "// end\n" },
            new { document = "ends.kimi", content = "// 1\n// 2\n" });
        Assert.Contains("\nlong.kimi:11:1 to 31:1: edited, shown from line 28\n- // line 28\n+ // row 28\nwhole.kimi: replaced whole, shown from line 33\n- // line 33\n+ // row 33\n+ // more\nends.kimi: replaced whole\n\\ No line differs: only line ends or the byte order mark do\n", answer, StringComparison.Ordinal);
        Assert.Equal(
            """[{"at":{"file":"long.kimi","line":11,"character":1,"endLine":31,"endCharacter":1},"change":"Edited","shownFrom":28,"taken":{"text":"// line 28\n"},"given":{"text":"// row 28\n"}},{"at":{"file":"whole.kimi"},"change":"ReplacedWhole","shownFrom":33,"taken":{"text":"// line 33\n"},"given":{"text":"// row 33\n// more\n"}},{"at":{"file":"ends.kimi"},"change":"ReplacedWhole"}]""",
            json.GetProperty("edited").GetProperty("items").GetRawText());

        // The new text of a quotation takes the document's first line end.
        (_, answer) = await Edit(client, state, new { document = "ends.kimi", quote = "// 2\n", @new = "// 2\n" });
        Assert.Contains("\nends.kimi:2:1 to 3:1: edited\n\\ No line differs: only line ends or the byte order mark do\n", answer, StringComparison.Ordinal);
    }

    // Among the eight states a request keeps what it names: first the state from which the candidate is to be written, here its base, so one that was asked for longest ago
    // does not go; then the candidate, and the states from which documents are taken.
    [Fact]
    public async Task ACandidateDoesNotReleaseItsBase()
    {
        await using var client = this.Client();
        var states = new List<string> { await this.Take(client) };
        for (var i = 1; i < 8; i++)
        {
            this.Write("App/main.kimi", Main + $"// {i}\n");
            states.Add(await this.Take(client));
        }

        var (ninth, _) = await Edit(client, states[0], new { document = "main.kimi", content = Main + "// 9\n" });
        Assert.Equal([states[1]], ninth.GetProperty("released").EnumerateArray().Select(static x => x.GetProperty("number").GetString()));
        var (tenth, _) = await Edit(client, states[3], new { document = "main.kimi", @as = states[2] }, new { document = "Util.kimi", create = Util });
        Assert.Equal([states[4]], tenth.GetProperty("released").EnumerateArray().Select(static x => x.GetProperty("number").GetString()));
        var kept = (await client.TryAsync(new { project = "App", @base = states[1] })).Json.GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString());
        Assert.Equal([states[3], Number(tenth), states[2], states[0], Number(ninth), states[7], states[6], states[5]], kept);
    }

    // Settled design 3.6, 6.7: of a chain of candidates, each made from the one before, the state from which the last is to be written stays, here the first; those between
    // go. What goes and is made again by the same edits is known as it was.
    [Fact]
    public async Task TheBeginningOfAChainStays()
    {
        await using var client = this.Client();
        var first = await this.Take(client);
        var made = new List<string>();
        for (var i = 0; i < 50; i++)
        {
            made.Add(Number((await Edit(client, i == 0 ? first : made[^1], new { document = "main.kimi", content = Main + $"// {i}\n" })).Json));
        }

        var kept = (await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Json.GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString()!);
        Assert.Equal([first, .. made.AsEnumerable().Reverse().Take(7)], kept);

        // The disk was the last but one; asked for alone it is the one from which the last is to be written.
        this.Write("App/main.kimi", Main + "// 48\n");
        Assert.Equal(made[48], await this.Take(client));
        var (again, text) = await Edit(client, made[49], new { document = "main.kimi", content = Main + "// 1\n" });
        Assert.Equal(made[1], Number(again));
        Assert.Contains($"State {made[1]}: a candidate made from state {made[49]}; no file was changed.\n", text, StringComparison.Ordinal);
        kept = (await client.TryAsync(new { project = "App", @base = "0123456789ab" })).Json.GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString()!);
        Assert.Equal([made[48], made[1], made[49], first], kept.Take(4));
    }

    // A long text shows its first lines and a long line the part around the place; the number of what is left out stands behind them. Empty texts, a last line without
    // an end and what is no text are said in words that are none of the lines.
    [Fact]
    public async Task WhatIsEditedIsShownInBounds()
    {
        await using var client = this.Client();
        this.Write("App/long.kimi", string.Concat(Enumerable.Range(0, 1_500).Select(static i => $"// {i}\n")) + "// end");
        this.Write("App/wide.kimi", $"// {new string('a', 5_000)}here{new string('b', 5_000)}\n");
        File.WriteAllBytes(this.At("App/bytes.kimi"), [0x2F, 0x2F, 0xFF, 0x0A]);
        this.Write("App/empty.kimi", string.Empty);
        var state = await this.Take(client);
        var (json, text) = await Edit(
            client,
            state,
            new { document = "long.kimi", content = "// 1" },
            new { document = "wide.kimi", quote = "here", @new = "there" },
            new { document = "bytes.kimi", content = "// 2\n" },
            new { document = "empty.kimi", delete = true },
            new { document = "new.kimi", create = string.Empty });
        Assert.Contains($"long.kimi: replaced whole\n{string.Concat(Enumerable.Range(0, 12).Select(static i => $"- // {i}\n"))}\\ -: 1,489 lines left out or cut\n+ // 1\n\\ No newline at end of file\n", text, StringComparison.Ordinal);
        Assert.Contains($"wide.kimi:1:5004 to 1:5008: edited\n- …{new string('a', 40)}here{new string('b', 956)}…\n\\ -: 1 line left out or cut\n+ …{new string('a', 40)}there{new string('b', 955)}…\n\\ +: 1 line left out or cut\n", text, StringComparison.Ordinal);
        Assert.Contains("bytes.kimi: replaced whole\n\\ -: not shown: it is not UTF-8, or could not be read\n+ // 2\n", text, StringComparison.Ordinal);
        Assert.Contains("empty.kimi: deleted\n\\ -: an empty file\nnew.kimi: created\n\\ +: an empty file\n", text, StringComparison.Ordinal);
        Assert.Equal(1_489, json.GetProperty("edited").GetProperty("items")[0].GetProperty("taken").GetProperty("linesLeftOut").GetInt32());
        (_, text) = await Edit(client, Number(json), new { document = "bytes.kimi", @as = state });
        Assert.Contains("bytes.kimi: replaced whole\n- // 2\n\\ +: not shown: it is not UTF-8, or could not be read\n", text, StringComparison.Ordinal);
    }

    // An answer about many edits is cut as any other is, and goes on with the candidate's number; so are the failures of many edits.
    [Fact]
    public async Task ManyEditsAreShownInParts()
    {
        const int count = 200;
        await using var client = this.Client();
        this.Write("App/many.kimi", string.Concat(Enumerable.Range(0, count).Select(static i => $"// old {i:000}\n\n")));
        var state = await this.Take(client);
        object[] edits = [.. Enumerable.Range(0, count).Select(static i => new { document = "many.kimi", quote = $"// old {i:000}", @new = $"// new {i:000}" })];
        var (part, text) = await Edit(client, state, edits);
        Assert.StartsWith("PART of an answer, cut at 20,000 characters. Here: NOT CHECKED (all 1), EDITED (1 to ", text, StringComparison.Ordinal);
        var lines = new List<int>();
        while (true)
        {
            Assert.Equal(count, part.GetProperty("edited").GetProperty("count").GetInt32());
            lines.AddRange(part.GetProperty("edited").TryGetProperty("items", out var items) ? items.EnumerateArray().Select(static x => x.GetProperty("at").GetProperty("line").GetInt32()) : []);
            if (!part.GetProperty("part").TryGetProperty("next", out var next))
            {
                break;
            }

            Assert.False(next.TryGetProperty("edits", out _));
            (part, _) = await client.TryAsync(next);
        }

        Assert.Equal(Enumerable.Range(0, count).Select(static i => (2 * i) + 1), lines);

        var (failed, failedText) = await Edit(client, state, [.. Enumerable.Range(0, count).Select(static i => new { document = "many.kimi", quote = "old " + (i / 100), @new = "x" })]);
        var told = failed.GetProperty("edits").GetProperty("items").GetArrayLength();
        Assert.Equal(count, failed.GetProperty("edits").GetProperty("count").GetInt32());
        Assert.InRange(told, 10, count - 1);
        Assert.EndsWith($"99 more places.\n{count - told} more edits cannot be made.\n", failedText, StringComparison.Ordinal);
        var (one, oneText) = await Edit(client, state, new { document = "many.kimi", quote = "old", @new = "x" });
        Assert.Equal(count, one.GetProperty("edits").GetProperty("items")[0].GetProperty("places").GetProperty("count").GetInt32());
        Assert.InRange(one.GetProperty("edits").GetProperty("items")[0].GetProperty("places").GetProperty("items").GetArrayLength(), 50, 100);
        Assert.Matches("\n1[0-9][0-9] more places\\.\n$", oneText);
    }

    // A request that is cancelled while its candidate is made or checked leaves nothing: neither the candidate nor another order of what is kept.
    [Fact]
    public void ACancelledRequestLeavesNoCandidate()
    {
        this.WriteApp();
        var tool = new TryTool(new(this.directory));
        var (_, first, _, sent) = tool.Call(JsonElement.Parse("{\"project\":\"App\"}"), CancellationToken.None);
        sent!();
        var state = Number(JsonElement.Parse(first));
        var edit = JsonElement.Parse($"{{\"project\":\"App\",\"base\":\"{state}\",\"edits\":[[{{\"document\":\"main.kimi\",\"delete\":true}}]]}}");
        Assert.Throws<OperationCanceledException>(() => tool.Call(edit, new(true)));

        // Answered, but not sent: the same.
        var (_, candidate, failed, _) = tool.Call(edit, CancellationToken.None);
        Assert.False(failed);
        var (_, asked, _, _) = tool.Call(JsonElement.Parse($"{{\"project\":\"App\",\"base\":\"{Number(JsonElement.Parse(candidate))}\"}}"), CancellationToken.None);
        Assert.Equal([state], JsonElement.Parse(asked).GetProperty("states").EnumerateArray().Select(static x => x.GetProperty("number").GetString()));

        // Nor does it change which candidate was made last, or that the disk has been it.
        var (one, two) = (Made("1", true), Made("2", true));
        Assert.Equal(one, Made("1", false));
        Assert.Equal("PlaceNotDecided", JsonElement.Parse(Call($"\"project\":\"App\",\"base\":\"{one}\",\"edits\":[[{{\"document\":\"main.kimi\",\"quote\":\"2\",\"new\":\"\"}}]]", true)).GetProperty("failure").GetString());
        this.Write("App/main.kimi", "// 2");
        Assert.Equal(two, Number(JsonElement.Parse(Call("\"project\":\"App\"", false))));
        this.Write("App/main.kimi", Main);
        Assert.Equal((state, two), (Number(JsonElement.Parse(Call("\"project\":\"App\"", false))), NotCandidate(JsonElement.Parse(Call("\"project\":\"App\"", true)))));

        string Made(string text, bool send) => Number(JsonElement.Parse(Call($"\"project\":\"App\",\"base\":\"{state}\",\"edits\":[[{{\"document\":\"main.kimi\",\"content\":\"// {text}\"}}]]", send)));

        string Call(string arguments, bool send)
        {
            var (_, json, _, remember) = tool.Call(JsonElement.Parse($"{{{arguments}}}"), CancellationToken.None);
            (send ? remember : null)?.Invoke();
            return json;
        }
    }

    // A lone .kimi is edited, too, and is its project's only source.
    [Fact]
    public async Task ALoneSourceIsEdited()
    {
        this.Write("lone.kimi", "let x = 1\n_ = x\n");
        await using var client = new McpTestClient(this.directory);
        var (first, _) = await client.TryAsync(new { project = "lone.kimi", target = "x86_64-unknown-linux-musl" });
        var (json, text) = await client.TryAsync(new { project = "lone.kimi", target = "x86_64-unknown-linux-musl", @base = Number(first), edits = new object[][] { [new { document = "lone.kimi", quote = "= x", @new = "= y" }] } });
        Assert.Contains("- _ = x\n+ _ = y\n", text, StringComparison.Ordinal);
        Assert.False(json.GetProperty("accepted").GetBoolean());
        var (second, _) = await client.TryAsync(new { project = "lone.kimi", target = "x86_64-unknown-linux-musl", @base = Number(first), edits = new object[][] { [new { document = "other.kimi", create = string.Empty }] } });
        Assert.Equal("SecondFileOfALoneSource", second.GetProperty("edits").GetProperty("items")[0].GetProperty("reason").GetString());
    }

    // An answer as this machine gives it: only where it runs the target's programs the request to run the tests is handed out.
    private static string Here(string pinned) => TargetProfile.Host == TargetProfile.Windows ? pinned : Regex.Replace(pinned, "To run its tests[^\n]*\n\n|\"run\":\\{[^}]*\\},", string.Empty);

    private static string Number(JsonElement json) => json.GetProperty("state").GetProperty("number").GetString()!;

    private static string? NotCandidate(JsonElement json) => json.GetProperty("state").TryGetProperty("notCandidates", out var others) ? Assert.Single(others.EnumerateArray()).GetString() : null;

    private static Task<(JsonElement Json, string Text)> Edit(McpTestClient client, string state, params object[] edits) => client.TryAsync(new { project = "App", @base = state, edits = new[] { edits } });

    private McpTestClient Client()
    {
        this.WriteApp();
        return new(this.directory);
    }

    // App has a source and one of its tests.
    private void WriteApp(string folder = "App")
    {
        this.Write(folder + "/App.kimiproj", "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"t.kimi\"}");
        this.Write(folder + "/main.kimi", Main);
        this.Write(folder + "/t.kimi", Tests);
    }

    private async Task<string> Take(McpTestClient client) => Number((await client.TryAsync(new { project = "App" })).Json);

    private string[] Files() => [.. Directory.GetFiles(this.At("App")).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];

    // The folder as C:/work, the state that was edited as #1 and the candidate as #2.
    private string Neutral(string text, string state)
        => Regex.Replace(text.Replace(this.At(string.Empty).Replace('\\', '/').TrimEnd('/'), "C:/work", StringComparison.Ordinal).Replace(state, "#1", StringComparison.Ordinal), "\\b[0-9a-f]{12}\\b", "#2");

    private string At(string file) => Path.GetFullPath(Path.Combine(this.directory, file));

    private void Write(string file, string text)
    {
        var path = this.At(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
