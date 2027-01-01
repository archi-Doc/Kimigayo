// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The parts of an answer of `try` by themselves, over made-up checks: how records are merged, where an answer is cut, how states are numbered.
public sealed class McpAnswerTest
{
    private static readonly SourceIdentity App = SourceIdentity.FromPath(Path.Combine(Path.GetTempPath(), "App", "App.kimiproj"));
    private static readonly string Folder = Path.GetDirectoryName(App.Value)!;
    private static readonly CheckSourceEntry[] Sources = [new(Path.Combine(Folder, "main.kimi"), true, null), new("compiler://Kimi/Any.kimi", false, null)];

    // SPEC 23.2.3, settled design 2.4: a record is told once with its units only where both say everything alike; a unit's own number of equal ones stays.
    [Fact]
    public void RecordsAreMergedOnlyWhereTheySayTheSame()
    {
        var plain = Record("A");
        var here = Record("B") with { Related = [new("declaration", 0, new(1, 1), new(new(3, 0), new(3, 1)), "here")] };
        var there = Record("B") with { Related = [new("declaration", 1, new(1, 1), new(new(9, 0), new(9, 1)), "here")] };
        var labeled = Record("C") with { Label = "one" };
        var answer = Create(Unit(CheckMode.Product, plain, plain, here, labeled), Unit(CheckMode.Test, plain, there, Record("D"), labeled with { Label = "two" }));
        Assert.Equal(["A Product Test", "A Product", "B Product", "C Product", "B Test", "D Test", "C Test"], answer.Diagnostics.Items!.Select(static x => $"{x.Code} {string.Join(' ', x.Units)}"));
        Assert.Equal((7, 0), (answer.Errors, answer.Warnings));
        Assert.Equal([(4, 0), (4, 0)], answer.Units.Select(static x => (x.Errors, x.Warnings)));
        Assert.Equal("compiler://Kimi/Any.kimi", answer.Diagnostics.Items![4].Related![0].At!.File);
        AssertForms(answer);
    }

    // The text of a repair names it as its own unit counts, whatever the answer's own list does: the first unit that was checked to its end offers it, and one
    // that was not has none, though what it found is shown (SPEC 23.5). That the two units count differently keeps no two records apart.
    [Fact]
    public void ARepairIsNamedByTheFirstUnitThatWasCheckedToItsEnd()
    {
        var mended = Record("B") with { Repairs = [Mend("x"), Mend("y")] };
        Assert.Equal(["B Product Test Product:2:1 Product:2:2", "C Test Test:3:1"], Offered(Unit(CheckMode.Product, Record("A"), mended), Unit(CheckMode.Test, Record("A"), mended, Record("C") with { Repairs = [Mend("z")] })));
        Assert.Equal(["B Product Test Test:1:1 Test:1:2"], Offered(Unit(CheckMode.Product, Record("A"), mended) with { Outcome = CheckOutcome.Faulted }, Unit(CheckMode.Test, mended)));
        Assert.Equal(["B Product Product:2:1 Product:2:2", "B Product Product:3:1 Product:3:2"], Offered(Unit(CheckMode.Product, Record("A"), mended, mended)));
        Assert.Equal(["B Product - -"], Offered(Unit(CheckMode.Product, mended) with { Outcome = CheckOutcome.Blocked }));

        static RepairCandidate Mend(string text) => new("Repair.InsertToken", "Insert " + text, null, [new(0, new(0, 0), new(new(0, 0), new(0, 0)), text)], [], []);

        static IEnumerable<string> Offered(params CheckUnitResult[] units)
        {
            var answer = Create(units);
            AssertForms(answer);
            return answer.Diagnostics.Items!.Where(static x => x.Repairs is not null).Select(static x => $"{x.Code} {string.Join(' ', x.Units)} {string.Join(' ', x.Repairs!.Select(static y => y.Repair?.Replace("0123456789ab:target:false:", string.Empty, StringComparison.Ordinal) ?? "-"))}");
        }
    }

    // What a client may send is the text as an answer writes it, and no other spelling of it.
    [Theory]
    [InlineData("0123456789ab:t:false:Product:17:1", true)]
    [InlineData("0123456789abcdef:x86_64-pc-windows-msvc:true:Test:1:20", true)]
    [InlineData("0123456789a:t:false:Product:17:1", false)]
    [InlineData("0123456789AB:t:false:Product:17:1", false)]
    [InlineData("0123456789ab:t:False:Product:17:1", false)]
    [InlineData("0123456789ab:t:false:product:17:1", false)]
    [InlineData("0123456789ab:t:false:Product:017:1", false)]
    [InlineData("0123456789ab:t:false:Product:0:1", false)]
    [InlineData("0123456789ab:t:false:Product:1:0", false)]
    [InlineData("0123456789ab:t:false:Product:-1:1", false)]
    [InlineData("0123456789ab:t:false:Product:99999999999:1", false)]
    [InlineData("0123456789ab:t:false:Product:17", false)]
    [InlineData("0123456789ab:t:false:Product:17:1:1", false)]
    [InlineData("", false)]
    public void ARepairsNameIsReadAsItIsWritten(string text, bool name)
    {
        Assert.Equal(name ? text : null, RepairName.Read(text)?.ToString());
        Assert.Equal(name || text.Contains("999", StringComparison.Ordinal), new JsonSchema(McpTestClient.Resource("input")).Errors($$"""{"base":"0123456789ab","edits":[[{"repair":"{{text}}"}]]}""").Count == 0); // The schema has no greatest number.
    }

    // SPEC 23.2.2: a failure of the compiler says nothing about the code of the unit that failed, nor does a missing input, and the first line says that of the
    // unit alone: what the other one says of the program holds.
    [Fact]
    public void AFaultSaysNothingAboutTheProgram()
    {
        var fault = DiagnosticFaults.Create(DiagnosticFault.Exception, new InvalidOperationException("x"), App.Value);
        var unit = new CheckUnitResult(Description(CheckMode.Product), CheckOutcome.Faulted, false, TestPresence.Unknown, [.. fault.Sources.Select(static x => new CheckSourceEntry(x.Path, x.IsInput, null))], [], fault.Diagnostics);
        var answer = Create(unit);
        var text = AssertForms(answer);
        Assert.StartsWith("NOT ACCEPTED (Faulted): for a unit marked Faulted below, the compiler itself failed, which says nothing about its code. 1 error, 0 warnings.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nProduct: Faulted, 1 error, 0 warnings.\n", text, StringComparison.Ordinal);
        Assert.StartsWith("NOT ACCEPTED (Faulted)", AssertForms(Create(Unit(CheckMode.Product), unit with { Unit = Description(CheckMode.Test) })), StringComparison.Ordinal);
        text = AssertForms(Create(Unit(CheckMode.Product, Record("A")), Unit(CheckMode.Test) with { Outcome = CheckOutcome.Blocked, Accepted = false }));
        Assert.StartsWith("NOT ACCEPTED (Blocked): for a unit marked Blocked below, an input or the configuration could not be established, so that unit was not checked. 1 error, 0 warnings.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nProduct: rejected, 1 error, 0 warnings.\nTest: Blocked, 0 errors, 0 warnings.\n", text, StringComparison.Ordinal);
    }

    // Whatever the bound is, both forms are at most that long and end at the same entry, one more would be longer, and the parts give every entry once.
    [Theory]
    [InlineData(1_500)]
    [InlineData(2_000)]
    [InlineData(3_777)]
    [InlineData(20_000)]
    public void TheCutIsAtAnEntryThatBothFormsHave(int maximum)
    {
        var records = Enumerable.Range(0, 40).Select(static i => Record("E" + i) with { Note = new string('n', (i * 7) % 200) }).ToArray();
        var changed = Enumerable.Range(0, 30).Select(static i => (Path.Combine(Folder, $"changed{i:00}.kimi"), true, i % 2 == 0)).ToArray();
        var whole = Create(Unit(CheckMode.Product, records)) with { Changed = TryAnswer.Create(Check(Unit(CheckMode.Product)), "0123456789ab", App, null, changed, null).Changed };
        List<string> codes = [], files = [];
        TryArguments? next = new(whole.Project, Base: "0123456789ab");
        for (var parts = 0; next is not null; parts++)
        {
            Assert.InRange(parts, 0, 60);
            var (text, json) = AnswerPage.Cut(whole with { State = new("0123456789ab", true) }, next, out _, maximum);
            var read = JsonNode.Parse(json)!.AsObject();
            next = read["part"]?["next"].Deserialize(McpJsonContext.Plain.TryArguments); // An answer names a request of any tool, so it is read by itself.
            read.Remove("part");
            var part = read.Deserialize(McpJsonContext.Plain.TryAnswer)!;
            McpTestClient.AssertForms(JsonElement.Parse(json), text, maximum);
            codes.AddRange((part.Diagnostics.Items ?? []).Select(static x => x.Code));
            files.AddRange((part.Changed?.Items ?? []).Select(static x => x.File));
            Assert.Equal((40, 30), (part.Diagnostics.Count, part.Changed!.Count));
            Assert.DoesNotContain(0, new[] { part.Diagnostics.Items?.Length, part.Changed.Items?.Length }); // Of a list that begins behind the cut only the number is told.
            Assert.True(next is null || text.Length > maximum / 3, text);
        }

        Assert.Equal(records.Select(static x => x.Code), codes);
        Assert.Equal(changed.Select(static x => Path.GetFileName(x.Item1)), files);
    }

    // An entry that no answer can hold ends no walk through the answer: the failure names what stands behind it.
    [Fact]
    public void AnEntryThatDoesNotFitIsPassedByName()
    {
        var whole = Create(Unit(CheckMode.Product, Record("A"), Record("B") with { Note = new string('n', 5_000) }, Record("C"))) with { State = new("0123456789ab", true) };
        var asked = new TryArguments(whole.Project, Base: "0123456789ab");
        Assert.Contains("\"start\":\"diagnostics:2\"", AnswerPage.Cut(whole, asked, out _, 2_000).Json, StringComparison.Ordinal);
        var failure = Assert.Throws<TryException>(() => AnswerPage.Cut(whole, asked with { Start = "diagnostics:2" }, out _, 2_000)).Failure;
        Assert.Equal((TryFailureKind.TooLarge, "diagnostics:3"), (failure.Failure, ((TryArguments)failure.Next!).Start));
        var (text, json) = AnswerPage.Cut(failure, new("Nothing was checked.", string.Empty));
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum);
        Assert.Contains("\"code\":\"C\"", AnswerPage.Cut(whole, (TryArguments)failure.Next, out _, 2_000).Json, StringComparison.Ordinal);
    }

    // Of several proposals every one shows its verdict, its counts and its request, and as many diagnostics as its share holds: one that is too large leaves the
    // others theirs. What they have in common takes no more than a share, and what only some left out stands with them.
    [Theory]
    [InlineData(2, 5_000, "0 6")]
    [InlineData(2, 2_500, "0 2")]
    [InlineData(2, 20_000, "2 30")]
    [InlineData(4, 20_000, "0 16 16 0")]
    [InlineData(4, 9_000, "0 6 6 0")]
    public void ProposalsShareAnAnswer(int count, int maximum, string shown)
    {
        var large = Unit(CheckMode.Product, Record("L") with { Note = new string('n', 4_000) }, Record("M"));
        var small = Unit(CheckMode.Product, [.. Enumerable.Range(0, 40).Select(static i => Record("E" + i))]);
        var wholes = new[] { large, small, Unit(CheckMode.Product, [.. Enumerable.Range(0, 40).Select(static i => Record("E" + i))]), large }.Take(count).Select((x, i) => Create(x) with { State = new($"0123456789a{i}", false, true, "0123456789ab") }).ToArray();
        var users = Enumerable.Range(0, 200).Select(static i => new NotCheckedItem(UncheckedKind.Project, $"C:/{i:000}.kimiproj", null)).ToArray();
        wholes = Array.ConvertAll(wholes, x => x with { NotChecked = AnswerList<NotCheckedItem>.Of(x == wholes[1] ? [new(UncheckedKind.Debug, "true", null), .. users] : users) });
        var (text, json) = AnswerPage.Cut(ProposalsAnswer.Of(wholes, new(wholes[0].Project)), maximum);
        McpTestClient.AssertForms(JsonElement.Parse(json), text, maximum);
        var (answer, proposals) = (JsonElement.Parse(json), JsonElement.Parse(json).GetProperty("proposals").EnumerateArray().ToArray());
        Assert.Equal(shown, string.Join(' ', proposals.Select(static x => Items(x.GetProperty("diagnostics")))));
        Assert.Equal(shown.Split(' ').Count(static x => x != "0"), Regex.Count(text, "\nDIAGNOSTICS \\(")); // A list of which none is shown has no heading.
        Assert.Equal(wholes.Select(static x => $"{x.State.Number} {x.Errors} {x.Diagnostics.Count} {x.State.Number} notChecked:1"), proposals.Select(static x => $"{x.GetProperty("state").GetProperty("number")} {x.GetProperty("errors")} {x.GetProperty("diagnostics").GetProperty("count")} {x.GetProperty("next").GetProperty("base")} {x.GetProperty("next").GetProperty("start")}"));
        Assert.Equal([false, true], proposals[..2].Select(static x => x.TryGetProperty("notChecked", out _)));
        var told = Items(answer.GetProperty("notChecked"));
        Assert.Equal(200, answer.GetProperty("notChecked").GetProperty("count").GetInt32());
        Assert.InRange(told, 1, 199);
        Assert.Contains($"\nNOT CHECKED: {200 - told} more, which the whole answer of each proposal lists.\n", text, StringComparison.Ordinal);
        Assert.Equal(shown[0] == '0', text.Contains("\n2 more diagnostics. For the whole answer call try with {", StringComparison.Ordinal));
        Assert.Throws<TryException>(() => AnswerPage.Cut(ProposalsAnswer.Of(wholes, new(wholes[0].Project)), 1_000));

        static int Items(JsonElement list) => list.TryGetProperty("items", out var items) ? items.GetArrayLength() : 0;
    }

    // The bound is each form's: where many projects use this one, the text is the longer form.
    [Fact]
    public void TheLongerFormDecides()
    {
        var users = Enumerable.Range(0, 190).Select(static i => new NotCheckedItem(UncheckedKind.Project, $"C:/{new string('u', 50)}/{i:000}.kimiproj", null));
        var whole = Create(Unit(CheckMode.Product)) with { State = new("0123456789ab", true), NotChecked = AnswerList<NotCheckedItem>.Of(users) };
        var (text, json) = AnswerPage.Cut(whole, new(whole.Project, Base: "0123456789ab"), out _);
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum);
        Assert.InRange(text.Length, AnswerPage.Maximum - 200, AnswerPage.Maximum);
    }

    // What ended a walk early is told, beside what it could not read.
    [Theory]
    [InlineData("Folders", null, "not to the end: 12 project files looked at; 1,000 folders is the most that is looked into.")]
    [InlineData("Projects", 2, "not to the end: 12 project files looked at; 200 project files is the most that is looked at; folders and project files that could not be read: 2, the first C:/x.")]
    [InlineData(null, null, "to the end: 12 project files looked at.")]
    public void AWalkThatEndedEarlySaysSo(string? stopped, int? unread, string told)
        => Assert.Contains($"Looked for projects that use this one below C:/work (without bin, obj, links and names that begin with '.'), {told}\n", AssertForms(Create(Unit(CheckMode.Product)) with { LookedBelow = new("C:/work", 12, stopped is null, stopped is null ? null : Enum.Parse<ProjectsBelow.Bound>(stopped), unread, unread is null ? null : "C:/x") }), StringComparison.Ordinal);

    // A refusal keeps the bound too: a list of projects shows its first ones and its whole number, and a client's own words are shortened.
    [Fact]
    public void ARefusalIsBounded()
    {
        var projects = Enumerable.Range(0, 200).Select(static i => $"C:/{new string('p', 150)}/{i:000}.kimiproj").ToArray();
        var (text, json) = AnswerPage.Cut(TryException.Refuse(RefusalReason.SeveralProjects, "project", new string('m', 100_000), x => x with { Projects = AnswerList<string>.Of(projects) }).Failure, new("Nothing was checked.", string.Empty));
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum);
        var list = JsonElement.Parse(json).GetProperty("projects");
        var shown = list.GetProperty("items").EnumerateArray().Select(static x => x.GetString()!).ToArray();
        Assert.Equal(200, list.GetProperty("count").GetInt32());
        Assert.InRange(shown.Length, 90, 130);
        Assert.Equal(projects[..shown.Length], shown);
        Assert.Contains($"Selected: 200 projects, of which the first {shown.Length} are listed.", text, StringComparison.Ordinal);

        // Where nothing but the message fits, the message stands alone.
        (text, json) = AnswerPage.Cut(TryException.Refuse(RefusalReason.UnknownTarget, "target", "m", static x => x with { Targets = [new string('t', 30_000)] }).Failure, new("Nothing was checked.", string.Empty));
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum);
        Assert.False(JsonElement.Parse(json).TryGetProperty("targets", out _));
    }

    // Two states of one project whose identities begin alike are told apart by more digits; those of two projects are told apart by the project.
    [Fact]
    public void ANumberHasAsManyDigitsAsItNeeds()
    {
        const string twelve = "0123456789ab";
        var (a, b) = (new OpenedProject(App), new OpenedProject(SourceIdentity.FromPath(App.Value + "2")));
        var (first, second, other) = (State(a, twelve + "c0"), State(a, twelve + "c1"), State(b, twelve + "c0"));
        var held = new HeldStates([first, other]);
        Assert.Equal(twelve, held.Number(a, first.Id));
        var (both, released) = held.With(second);
        Assert.Empty(released);
        Assert.Equal([second.Id[..14], first.Id[..14], twelve], both.Names([second, first, other]).Select(static x => x.Number));
        Assert.Equal([second, first, other], both.States);
        Assert.Equal([other, second, first], both.With(other).Held.States);

        var full = new HeldStates([.. Enumerable.Range(0, HeldStates.Maximum).Select(i => State(a, $"{i:x}".PadRight(64, '0')))]);
        var (after, gone) = full.With(first);
        Assert.Equal(HeldStates.Maximum, after.States.Length);
        Assert.Equal([full.States[^1]], gone);
        Assert.Empty(full.With(full.States[^1]).Released);

        static HeldState State(OpenedProject project, string id) => new(project, id.PadRight(64, '0'), null!);
    }

    // The published schema of the arguments and what the tool reads name the same arguments, and a place that an answer names is one that it reads.
    [Fact]
    public void TheArgumentsAreTheSchemas()
    {
        var schema = JsonElement.Parse(McpTestClient.Resource("input"));
        var names = schema.GetProperty("properties").EnumerateObject().Select(static x => x.Name).ToArray();
        var every = new TryArguments("p", "t", true, CheckMode.Test, new string('a', 64), new string('b', 64), "changed:12");
        var json = JsonSerializer.Serialize(every, McpJsonContext.Plain.TryArguments);
        Assert.Equal(names.Except(["edits"]), JsonElement.Parse(json).EnumerateObject().Select(static x => x.Name)); // No answer names a request with edits.
        Assert.Empty(new JsonSchema(schema.GetRawText()).Errors(json));
        Assert.Equal(every, TryArguments.Read(JsonElement.Parse(json)));

        const string edits = """{"base":"0123456789ab","edits":[[{"document":"a","quote":"b","new":"c"},{"document":"a","content":"b"},{"document":"a","create":"b"},{"document":"a","delete":true},{"document":"a","as":"0123456789ab"},{"repair":"0123456789ab:t:true:Test:17:1"},{"declaration":"G.a","new":"b"},{"declaration":"G.a","document":"c","part":"body","quote":"d","new":""}]]}""";
        Assert.Empty(new JsonSchema(schema.GetRawText()).Errors(edits));
        Assert.Equal([new("a", "b", "c"), new("a", Content: "b"), new("a", Create: "b"), new("a", Delete: true), new("a", As: "0123456789ab"), new(Repair: new("0123456789ab", "t", true, CheckMode.Test, 17, 1)), new(New: "b", Declaration: "G.a"), new("c", "d", string.Empty, Declaration: "G.a", Part: DeclarationPart.Body)], Assert.Single(TryArguments.Read(JsonElement.Parse(edits)).Edits!));
        Assert.Equal(TryArguments.MaximumProposals, schema.GetProperty("properties").GetProperty("edits").GetProperty("maxItems").GetInt32());
        Assert.Equal(["document", "declaration", "part", "quote", "new", "content", "create", "delete", "as", "repair"], schema.GetProperty("properties").GetProperty("edits").GetProperty("items").GetProperty("items").GetProperty("properties").EnumerateObject().Select(static x => x.Name));
        Assert.Equal(WrittenEdit.Parts, schema.GetProperty("properties").GetProperty("edits").GetProperty("items").GetProperty("items").GetProperty("properties").GetProperty("part").GetProperty("enum").EnumerateArray().Select(static x => x.GetString()));
        Assert.Single(Regex.Matches(TryTool.Description, $"The {HeldStates.Maximum} states last asked for are kept, over all projects\\.")); // Said once, where a client reads first.
        var told = JsonElement.Parse(TryTool.Description).GetProperty("description").GetString()!;
        Assert.EndsWith("\n\n" + Guide.OftenWrong, told, StringComparison.Ordinal);
        Assert.InRange(told.Length, 1, 4000); // A client cuts there.
        foreach (var list in (string[])["notChecked", "edited", "changed", "diagnostics", "gone", "repaired", "files"])
        {
            Assert.Equal(list + ":7", AnswerPlace.Read(list + ":7").ToString());
        }
    }

    private static CheckDiagnostic Record(string code)
        => new(code, DiagnosticSeverity.Error, DiagnosticCategory.Language, "message of " + code, 0, new(0, 1)) { Display = new(new(new(0, 0), new(0, 1)), [new(1, "text", 0, 1)]) };

    private static CheckUnitDescription Description(CheckMode mode) => new(SourceIdentity.Spelling(App.Value), "target", mode, false);

    private static CheckUnitResult Unit(CheckMode mode, params CheckDiagnostic[] records)
        => new(Description(mode), CheckOutcome.Completed, records.Length == 0, TestPresence.Yes, Sources, [new(Sources[0].Path, new string('0', 64))], records);

    private static SnapshotCheck Check(params CheckUnitResult[] units) => new(CheckDocument.Create(units), ["target"], TestPresence.Yes, false);

    private static TryAnswer Create(params CheckUnitResult[] units) => TryAnswer.Create(Check(units), "0123456789ab", App, null, null, null) with { Answer = 1 };

    private static string AssertForms(TryAnswer answer)
    {
        var (text, json) = AnswerPage.Cut(answer with { State = new("0123456789ab", true) }, new(answer.Project, Base: "0123456789ab"), out _);
        McpTestClient.AssertForms(JsonElement.Parse(json), text, AnswerPage.Maximum);
        return text;
    }
}
