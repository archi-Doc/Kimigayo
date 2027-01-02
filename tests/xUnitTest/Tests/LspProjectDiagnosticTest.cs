// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 23.4 to 23.4 end to end: documents, discovery, units and publication through the real check entry.
public sealed class LspProjectDiagnosticTest : IDisposable
{
    private const string Valid = "func one() -> i32 => 1\n";
    private const string Broken = "func one() -> i32 => 1 +\n";
    private const string Related = "{\"textDocument\":{\"publishDiagnostics\":{\"relatedInformation\":true},\"hover\":{\"contentFormat\":[\"markdown\"]}}}";

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-lsp-" + Guid.NewGuid().ToString("N"));

    public LspProjectDiagnosticTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => TestFolder.DeleteOnceLeft(this.directory);

    [Fact]
    public async Task ImplicitSourcePublishesErrorsAndClearsThem()
    {
        var path = Path.Combine(this.directory, "Hello.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{TargetProfile.Windows.Target}\"}}");
        await client.OpenAsync(path, "::Kimi.Console.writeLine(\"Hello\" +\n");
        var publish = await client.ReceiveAsync(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)));
        Assert.Equal(1, publish.GetProperty("params").GetProperty("version").GetInt32());
        var diagnostic = publish.GetProperty("params").GetProperty("diagnostics")[0];
        Assert.Equal(1, diagnostic.GetProperty("severity").GetInt32());
        Assert.Equal("kimigayo", diagnostic.GetProperty("source").GetString());
        Assert.EndsWith("_Kd", diagnostic.GetProperty("code").GetString(), StringComparison.Ordinal);

        await client.ChangeAsync(path, 2, LspTestClient.Full("::Kimi.Console.writeLine(\"Hello\")\n"));
        publish = await client.ReceiveAsync(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)));
        Assert.Equal(2, publish.GetProperty("params").GetProperty("version").GetInt32());
        Assert.Equal(0, publish.GetProperty("params").GetProperty("diagnostics").GetArrayLength());
    }

    // DECISIONS R7-M160, its guard: a changed document is parsed again (CodeContext.Parse), so no change reaches an edit entry or
    // HirTables.Revoke; after the open, a change to a second text and the change back, each text's diagnostics are a fresh session's.
    [Theory]
    [InlineData(Broken, "func one() -> i32 => true\n")]
    [InlineData("func one() -> i32 => true\n#if linux\nstruct Handle\n    let value: i32\n#if macos\nstruct Handle\n    let state: i32\n", "func one() -> i32 => true\n#if linux\nstruct Handle\n    let value: i32\n#if macos\nenum Handle\n    Closed\n")]
    public async Task EachChangeIsCheckedAsAFreshSessionChecksItsText(string first, string second)
    {
        var path = Path.Combine(this.directory, "Hello.kimi");
        string[] texts = [first, second, first];
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{TargetProfile.Windows.Target}\"}}");
        await client.OpenAsync(path, texts[0]);
        for (var version = 1; version <= texts.Length; version++)
        {
            if (version > 1)
            {
                await client.ChangeAsync(path, version, LspTestClient.Full(texts[version - 1]));
            }

            var publish = (await client.ReceiveAsync(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)))).GetProperty("params");
            Assert.Equal(version, publish.GetProperty("version").GetInt32());
            Assert.Equal(await Fresh(texts[version - 1]), publish.GetProperty("diagnostics").ToString());
        }

        async Task<string> Fresh(string text)
        {
            await using var fresh = new LspTestClient();
            await fresh.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{TargetProfile.Windows.Target}\"}}");
            await fresh.OpenAsync(path, text);
            var diagnostics = (await fresh.ReceiveAsync(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)))).GetProperty("params").GetProperty("diagnostics");
            Assert.Equal(2, diagnostics.GetArrayLength());
            return diagnostics.ToString();
        }
    }

    // DECISIONS R5-M180: a document opened under another spelling of its file gets its diagnostics and related locations under that
    // spelling; closed, its list is cleared under that spelling, where the client holds it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADocumentOpenedUnderAnotherSpellingGetsItsLocationsUnderThatSpelling(bool shortName)
    {
        const string Source = "let x = 1\nlet x = 2\n";
        var path = Path.Combine(this.directory, "Hello.kimi");
        File.WriteAllText(path, Source);
        var spelling = LspTestClient.OtherSpelling(path, shortName);
        Assert.SkipWhen(spelling is null, "The volume gives the test directory no 8.3 short name.");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{TargetProfile.Windows.Target}\"}}", Related);
        await client.OpenUriAsync(spelling, Source);
        var publish = (await client.ReceiveAsync(LspTestClient.IsPublish)).GetProperty("params");
        Assert.Equal(spelling, publish.GetProperty("uri").GetString());
        var related = Assert.Single(Assert.Single(publish.GetProperty("diagnostics").EnumerateArray()).GetProperty("relatedInformation").EnumerateArray());
        Assert.Equal(spelling, related.GetProperty("location").GetProperty("uri").GetString());
        Assert.Equal(0, related.GetProperty("location").GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());

        await client.CloseUriAsync(spelling);
        var cleared = (await client.ReceiveAsync(LspTestClient.IsPublish)).GetProperty("params");
        Assert.Equal(spelling, cleared.GetProperty("uri").GetString());
        Assert.Equal(0, cleared.GetProperty("diagnostics").GetArrayLength());
    }

    // DECISIONS R5-M180: a related location into another document is resent under the client's spelling once the client opens that
    // document, also while the payload placed for the reporting document is unchanged.
    [Fact]
    public async Task ARelatedLocationIsRespelledWhenItsDocumentOpens()
    {
        const string Text = "public struct Sample\n    public var x: i32 = 0\n"; // b.kimi's x is declared again, related to a.kimi's.
        this.WriteProject("App", ("a.kimi", Text));
        File.WriteAllText(this.PathOf("App", "b.kimi"), Text);
        var first = this.PathOf("App", "a.kimi");
        var second = this.PathOf("App", "b.kimi");
        var spelling = LspTestClient.OtherSpelling(first, shortName: false)!;
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: Related);
        await client.OpenAsync(second, Text);
        var related = (await client.PublishAsync(second))[0].GetProperty("relatedInformation")[0].GetProperty("location");
        Assert.Equal(LspTestClient.Uri(first), related.GetProperty("uri").GetString());

        await client.OpenUriAsync(spelling, Text); // The disk text: the placed payload is unchanged.
        related = (await client.PublishAsync(second))[0].GetProperty("relatedInformation")[0].GetProperty("location");
        Assert.Equal(spelling, related.GetProperty("uri").GetString());
    }

    // DECISIONS R5-M180: a document the client never named is sent under its path's file URI (SourceIdentity.ToUri), the same in a
    // publication and in a hover link, also when its name holds a percent sign that a URI would read as an escape.
    [Theory]
    [InlineData("a%41.kimi", "a%2541.kimi")]
    [InlineData("a%2e%2e.kimi", "a%252e%252e.kimi")]
    public async Task ANeverNamedDocumentIsSentUnderItsPathsUri(string name, string link)
    {
        var text = $"/// See [it]({link}).\npublic struct Sample\n";
        this.WriteProject("App", ("main.kimi", text));
        File.WriteAllText(this.PathOf("App", name), Broken);
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: Related);
        await client.OpenAsync(main, text);
        var uri = (await client.ReceiveAsync(Reported)).GetProperty("params").GetProperty("uri").GetString()!;
        Assert.Equal(this.PathOf("App", name), new Uri(uri).LocalPath);
        var hover = LspTestClient.HoverText(await client.WaitForHoverAsync(main, 1, 15, "[it](<"));
        Assert.Contains($"[it](<{uri}>)", hover, StringComparison.Ordinal);

        static bool Reported(JsonElement message)
            => LspTestClient.IsPublish(message) && message.GetProperty("params").GetProperty("diagnostics").GetArrayLength() != 0;
    }

    [Fact]
    public async Task IncrementalChangesAreCheckedAgainstTheEditedText()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Valid);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, project + " (Product"));

        await client.ChangeAsync(main, 2, LspTestClient.Range(0, 22, 0, 22, " +"));
        var diagnostics = await client.PublishAsync(main);
        Assert.NotEqual(0, diagnostics.GetArrayLength());
        Assert.Equal(1, diagnostics[0].GetProperty("severity").GetInt32());

        await client.ChangeAsync(main, 3, LspTestClient.Range(0, 22, 0, 24, string.Empty));
        Assert.Equal(0, (await client.PublishAsync(main)).GetArrayLength());
    }

    [Theory]
    [MemberData(nameof(ContextualLabelTest.DiagnosticCases), MemberType = typeof(ContextualLabelTest))]
    public async Task ContextualSyntaxPublishesItsRangeAndClearsAfterRepair(string source, string valid, string code, string token)
    {
        var path = Path.Combine(this.directory, "Labels.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{TargetProfile.Windows.Target}\"}}");
        await client.OpenAsync(path, source);
        var diagnostics = await client.PublishAsync(path);
        var error = Assert.Single(diagnostics.EnumerateArray(), x => x.GetProperty("severity").GetInt32() == 1);
        Assert.Equal(code, error.GetProperty("code").GetString());
        var start = token.Length == 0 ? source.Length : source.LastIndexOf(token, StringComparison.Ordinal);
        var range = error.GetProperty("range");
        Assert.Equal(0, range.GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(start, range.GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal(start + token.Length, range.GetProperty("end").GetProperty("character").GetInt32());
        await client.ChangeAsync(path, 2, LspTestClient.Full(valid));
        Assert.DoesNotContain((await client.PublishAsync(path)).EnumerateArray(), x => x.GetProperty("severity").GetInt32() == 1);
    }

    // SPEC 23.4 (DECISIONS R9-M33): a desynchronized open document is DocumentDesynchronized_Kd at the document until it is
    // resynchronized, in a graph too (a unit with a dependency, whose lock was written while the document was in sync). Fail-before:
    // the dependency row's read was a ProjectPreparationFailed_Kd note at App.kimiproj, so main.kimi was sent no list.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesynchronizedDocumentsBlockTheirChecksUntilResynchronized(bool dependency)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), string.Empty, dependency ? "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}" : string.Empty);
        if (dependency)
        {
            this.WriteProject("Lib", ("main.kimi", Valid), "PackageId=\"lib\" PackageVersion=\"1\"");
            var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
            DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken); // A check never restores.
        }

        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Valid);
        await client.ChangeAsync(main, 2, LspTestClient.Range(9, 0, 9, 0, "x"));
        await client.ReceiveAsync(static x => LspTestClient.IsLog(x, "out of sync"));
        var diagnostics = await client.PublishAsync(main);
        Assert.Contains(diagnostics.EnumerateArray(), static x => x.GetProperty("code").GetString() == "DocumentDesynchronized_Kd");

        await client.ChangeAsync(main, 3, LspTestClient.Full(Valid));
        Assert.Equal(0, (await client.PublishAsync(main)).GetArrayLength());
    }

    [Fact]
    public async Task LoneSurrogatesInDocumentTextAreEncodingDiagnostics()
    {
        // JSON escapes a lone surrogate; the change applies and the source reports it instead of dropping the change.
        this.WriteProject("App", ("main.kimi", Valid));
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Valid);
        await client.ChangeAsync(main, 2, "{\"range\":{\"start\":{\"line\":0,\"character\":0},\"end\":{\"line\":0,\"character\":0}},\"text\":\"// \\" + "ud800\\n\"}");
        var diagnostics = await client.PublishAsync(main);
        Assert.Contains(diagnostics.EnumerateArray(), static x => x.GetProperty("code").GetString() == "InvalidSourceEncoding_Kd");

        await client.ChangeAsync(main, 3, LspTestClient.Range(0, 0, 1, 0, string.Empty));
        Assert.Equal(0, (await client.PublishAsync(main)).GetArrayLength());
    }

    // SPEC 23.4: a diagnostic is the one that kimi check gives for the same inputs, its Note included where an input cannot be read: a
    // source, a project file, a dependency's project file and a lock that another program holds, and a dependency whose file or whose folder
    // is missing, which the host words differently.
    [Theory]
    [InlineData("App/main.kimi", true)]
    [InlineData("App/App.kimiproj", true)]
    [InlineData("Lib/Lib.kimiproj", true)]
    [InlineData("App/App.kimi.lock.json", true)]
    [InlineData("Lib/Lib.kimiproj", false)]
    [InlineData("Lib", false)]
    public async Task AnUnreadableInputHasTheNoteOfTheCommand(string input, bool held)
    {
        this.WriteProject("Lib", ("main.kimi", Valid), "PackageId=\"lib\" PackageVersion=\"1\"");
        var project = this.WriteProject("App", ("main.kimi", Valid), string.Empty, "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}");
        var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken);
        var path = this.PathOf(input.Split('/'));
        using var hold = held ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        if (!held)
        {
            Directory.Delete(this.PathOf("Lib"), true);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        var record = Assert.Single(Assert.Single(CheckJsonOutput.Create(new KimiOptions(), [project], DiskReader.Read, TestContext.Current.CancellationToken).Units).Diagnostics);
        Assert.NotNull(record.Note);
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"selectedProjects\":[{JsonSerializer.Serialize(project)}]}}");
        var sent = Assert.Single((await client.PublishAsync(input.EndsWith(".kimi", StringComparison.Ordinal) ? path : project)).EnumerateArray());
        Assert.Equal(record.Code, sent.GetProperty("code").GetString());
        Assert.Equal($"{record.Message}\nnote: {record.Note}", sent.GetProperty("message").GetString());
    }

    [Fact]
    public async Task IgnoredDocumentsAndUnopenedChangesDoNothing()
    {
        var path = Path.Combine(this.directory, "notes.txt");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.NotifyAsync("textDocument/didOpen", "{\"textDocument\":{\"uri\":\"untitled:Untitled-1\",\"languageId\":\"kimi\",\"version\":1,\"text\":\"x +\"}}");
        await client.OpenAsync(path, "x +");
        await client.ChangeAsync(Path.Combine(this.directory, "Closed.kimi"), 2, LspTestClient.Full("x +"));
        await client.ReceiveAsync(static x => LspTestClient.IsLog(x, "not open"));
        var response = await client.RequestAsync("shutdown");
        Assert.Equal(JsonValueKind.Null, response.GetProperty("result").ValueKind);
        Assert.DoesNotContain(client.Received, static x => x.TryGetProperty("method", out var method) && method.GetString() == "textDocument/publishDiagnostics");
    }

    [Fact]
    public async Task ProjectChecksReportToEveryCheckedSourceAndFollowWatchedChanges()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var other = this.PathOf("App", "other.kimi");
        File.WriteAllText(other, "func two() -> i32 => 2 +\n");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid);
        Assert.NotEqual(0, (await client.PublishAsync(other)).GetArrayLength());
        Assert.Contains(client.Received, x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target})"));

        File.WriteAllText(other, "func two() -> i32 => 2\n");
        await client.NotifyAsync("workspace/didChangeWatchedFiles", $"{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(other)}\",\"type\":2}}]}}");
        Assert.Equal(0, (await client.PublishAsync(other)).GetArrayLength());
    }

    [Fact]
    public async Task UnsavedNewFilesJoinTheirProject()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var added = this.PathOf("App", "Added.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(added, Broken.Replace("one", "added", StringComparison.Ordinal));
        Assert.NotEqual(0, (await client.PublishAsync(added)).GetArrayLength());
        Assert.Contains(client.Received, x => LspTestClient.IsLog(x, project + " (Product"));
        Assert.DoesNotContain(client.Received, x => LspTestClient.IsLog(x, added + " (Product"));
    }

    [Fact]
    public async Task SelectedProjectsReportLoadFailuresWithoutOpenDocuments()
    {
        var folder = this.PathOf("Bad");
        Directory.CreateDirectory(folder);
        var project = Path.Combine(folder, "Bad.kimiproj");
        File.WriteAllText(project, "OutputKind=\"Unknown\" Targets={");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"selectedProjects\":[{JsonSerializer.Serialize(project)}]}}");
        var diagnostics = await client.PublishAsync(project);
        Assert.Equal("ProjectLoadFailed_Kd", diagnostics[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task TheDebugSettingReachesTheCheck()
    {
        const string Source = "#if debug\n    func one() -> i32 => true\n";
        var project = this.WriteProject("App", ("main.kimi", Source));
        await using var client = new LspTestClient();
        await client.InitializeAsync("{\"checkQuietPeriodMs\":0,\"debug\":true}");
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Source);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target}): Completed"));
        Assert.Equal([[1]], await ListsAsync(client, this.PathOf("App", "main.kimi")));
    }

    [Fact]
    public async Task ProjectsWithTestsGetATestUnit()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid + "#Test\nfunc check()\n    $expect(true)\n"));
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid + "#Test\nfunc check()\n    $expect(true)\n");
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {TargetProfile.Windows.Target}): Completed"));
    }

    // IMPL 20.6.1 (the Tatara plan's B7b8): the test unit's target is the first product target with a row in the target table, so a
    // linux-x64 or x86_64-unknown-none project's test unit is checked; a target without a row stays the unit's target, and test
    // preparation records the location-only Unsupported_Kd at the project, as `kimi test` does (SPEC 23.4, PLAN G1617). Fail-before:
    // the linux-x64 row was TestTargetUnavailable_Kd too (the Windows x64 comparison); the x86_64-unknown-none row (the Tatara plan's
    // B9g; B9b's membership line, removed with TargetProfile.Staged as planned) recorded the location-only Unsupported_Kd at the
    // project; the x86_64-unknown-linux-gnu row (G1617) was TestTargetUnavailable_Kd, logged "(Test): Blocked".
    [Theory]
    [InlineData("x86_64-unknown-linux-musl", null)]
    [InlineData("x86_64-unknown-linux-gnu", "Unsupported_Kd")]
    [InlineData("x86_64-unknown-none", null)]
    public async Task ATestUnitTakesATargetWithARow(string target, string? code)
    {
        var source = Valid + "#Test\nfunc check()\n    $expect(true)\n";
        var project = this.WriteProject("App", ("main.kimi", source), $"Targets={{\"{target}\"}}");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(this.PathOf("App", "main.kimi"), source);
        if (code is null)
        {
            await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {target}): Completed"));
            return;
        }

        var diagnostics = await client.PublishAsync(project);
        Assert.Contains(diagnostics.EnumerateArray(), x => x.GetProperty("code").GetString() == code);
        Assert.Contains(client.Received, x => LspTestClient.IsLog(x, $"{project} (Test {target}): Blocked"));
    }

    // SPEC 23.4 (PLAN G1617): of several product targets, the Test unit takes the first with a row in the target table, not the first.
    [Fact]
    public async Task ATestUnitPassesOverATargetWithoutARow()
    {
        var source = Valid + "#Test\nfunc check()\n    $expect(true)\n";
        var project = this.WriteProject("App", ("main.kimi", source), $"Targets={{\"x86_64-unknown-linux-gnu\", \"{TargetProfile.Windows.Target}\"}}");
        await using var client = new LspTestClient();
        await client.InitializeAsync("{\"checkQuietPeriodMs\":0,\"allTargets\":true}");
        await client.OpenAsync(this.PathOf("App", "main.kimi"), source);
        var log = await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test"));
        Assert.Equal($"{project} (Test {TargetProfile.Windows.Target}): Completed", log.GetProperty("params").GetProperty("message").GetString());
    }

    // SPEC 23.4, IMPL 20.3 and 20.6.1 (PLAN G1617): a Test unit is test preparation of its target, the session's or the first product
    // target, as `kimi test --Target` is: a target the project does not configure is the selection's ProjectPreparationFailed_Kd, sent
    // once with the Product unit's equal record, and a configured target without a row is the location-only Unsupported_Kd, at the
    // project or the implicit source (targets null), an Application given its startup body (SPEC 22.4.1) so that only the Test unit
    // records. The shutdown response follows every publication the Test unit's adoption made.
    // Fail-before: each Test unit was TestTargetUnavailable_Kd, logged "(Test): Blocked".
    [Theory]
    [InlineData("\"target\":\"x86_64-unknown-linux-gnu\"", "\"x86_64-pc-windows-msvc\"", "ProjectPreparationFailed_Kd", "The selected target is not configured in this project.")]
    [InlineData("\"allTargets\":true", "\"x86_64-unknown-linux-gnu\", \"aarch64-unknown-linux-gnu\"", "Unsupported_Kd", null)]
    [InlineData("\"target\":\"x86_64-unknown-linux-gnu\"", null, "Unsupported_Kd", null)]
    [InlineData("\"target\":\"x86_64-unknown-linux-gnu\"", "\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-gnu\"", "Unsupported_Kd", null)]
    public async Task ATestUnitIsTestPreparationOfItsTarget(string settings, string? targets, string code, string? note)
    {
        var source = Valid + (targets is null ? "::Kimi.Console.writeLine(\"Hello\")\n" : string.Empty) + "#Test\nfunc check()\n    $expect(true)\n";
        var owner = targets is null ? this.PathOf("Hello.kimi") : this.WriteProject("App", ("main.kimi", source), $"Targets={{{targets}}}");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,{settings}}}");
        await client.OpenAsync(targets is null ? owner : this.PathOf("App", "main.kimi"), source);
        var log = await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{owner} (Test"));
        Assert.Equal($"{owner} (Test x86_64-unknown-linux-gnu): Blocked", log.GetProperty("params").GetProperty("message").GetString());

        await client.RequestAsync("shutdown");
        var publication = Assert.Single(client.Received, x => LspTestClient.IsPublish(x, LspTestClient.Uri(owner)));
        var record = Assert.Single(publication.GetProperty("params").GetProperty("diagnostics").EnumerateArray());
        Assert.Equal(code, record.GetProperty("code").GetString());
        var message = record.GetProperty("message").GetString();
        if (note is null)
        {
            Assert.DoesNotContain("\nnote: ", message, StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith("\nnote: " + note, message, StringComparison.Ordinal);
        }
    }

    // SPEC 23.4, IMPL 20.3 (PLAN G1364): without a session target, a project's Product unit takes the project's sole target, the host's
    // among several, and otherwise is checked as `kimi check` without --Target: the selection's ProjectPreparationFailed_Kd record (no
    // target configured, or several without the host's). Fail-before: TargetSelectionRequired_Kd for both, without a note.
    [Theory]
    [InlineData("\"x86_64-unknown-linux-gnu\"", null)]
    [InlineData("", "At least one compilation target must be configured.")]
    [InlineData("\"x86_64-unknown-linux-gnu\", \"aarch64-unknown-linux-gnu\"", "One of the configured targets must be selected.")]
    public async Task AProductUnitTakesTheProjectsSelection(string targets, string? note)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), $"Targets={{{targets}}}");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid);
        if (note is null)
        {
            await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product x86_64-unknown-linux-gnu): Completed"));
            return;
        }

        var diagnostics = await client.PublishAsync(project);
        var record = Assert.Single(diagnostics.EnumerateArray(), static x => x.GetProperty("code").GetString() == "ProjectPreparationFailed_Kd");
        Assert.EndsWith("\nnote: " + note, record.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionTargetsSelectTheProductUnits()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), $"Targets={{\"{TargetProfile.Windows.Target}\", \"x86_64-unknown-linux-gnu\"}}");
        await using (var client = new LspTestClient())
        {
            await client.InitializeAsync("{\"checkQuietPeriodMs\":0,\"allTargets\":true}");
            await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid);
            await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target}): Completed"));
            await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product x86_64-unknown-linux-gnu): Completed"));
        }

        await using (var client = new LspTestClient())
        {
            await client.InitializeAsync("{\"checkQuietPeriodMs\":0,\"target\":\"x86_64-unknown-linux-gnu\"}");
            await client.OpenAsync(this.PathOf("App", "main.kimi"), Broken);
            Assert.NotEqual(0, (await client.PublishAsync(this.PathOf("App", "main.kimi"))).GetArrayLength());
            Assert.Contains(client.Received, x => LspTestClient.IsLog(x, $"{project} (Product x86_64-unknown-linux-gnu)"));
            Assert.DoesNotContain(client.Received, x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target})"));
        }
    }

    // PLAN G1653 (its design review's B1): discovery follows only a reference DependencyConfiguration.ValidateReference accepts, as
    // test resolution does, so a test reference naming a .kimi is never loaded as a project (Project.Load would form its implicit
    // project, with the host's target): the open source stays its own implicit unit, checked for the session's target. A guard: dev
    // never loaded it (TryCreate failed); without the rule the unit is Blocked by its project's target selection.
    [Fact]
    public async Task ATestReferenceToASourceIsNotLoadedAsAUnit()
    {
        const string Other = "x86_64-unknown-linux-gnu";
        Directory.CreateDirectory(this.PathOf("Lib"));
        var source = this.PathOf("Lib", "lib.kimi");
        this.WriteProject("App", ("main.kimi", Valid), $"Targets={{\"{TargetProfile.Windows.Target}\", \"{Other}\"}} TestDependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/lib.kimi\"}}}}");
        await using var client = new LspTestClient();
        await client.InitializeAsync($"{{\"checkQuietPeriodMs\":0,\"target\":\"{Other}\"}}");
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid);
        await client.OpenAsync(source, Valid);
        var log = await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{source} (Product {Other}): "));
        Assert.EndsWith(": Completed", log.GetProperty("params").GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DependencyDiagnosticsAreReportedByTheirConsumers()
    {
        var library = this.WriteProject("Lib", ("main.kimi", "func two() -> i32 => 2 +\n"), "PackageId=\"lib\" PackageVersion=\"1\"");
        var project = this.WriteProject("App", ("main.kimi", Valid), string.Empty, "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}");
        var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken); // A check never restores.
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(this.PathOf("App", "main.kimi"), Valid);
        Assert.NotEqual(0, (await client.PublishAsync(this.PathOf("Lib", "main.kimi"))).GetArrayLength());
        Assert.Contains(client.Received, x => LspTestClient.IsLog(x, $"{project} (Product"));
        Assert.DoesNotContain(client.Received, x => LspTestClient.IsLog(x, $"{library} (Product"));
    }

    // SPEC 17.5.5, 23.4: a static whose `drop` the end of the program does not run is warned about with that `drop` as its related location: in a file
    // alone, in a project, once for its Product and its Test unit, and in a dependency built from its sources, by its consumer's check.
    [Fact]
    public async Task AStaticThatIsNotDestroyedIsWarnedAboutOnce()
    {
        const string Source = "public struct Log\n    public init() => ()\n    drop => ()\npublic group Held\n    public let log: Log = Log.init()\n";
        const string Tested = Source + "#Test\nfunc check()\n    _ = Held.log@ref\n    $expect(true)\n";
        this.WriteProject("Lib", ("lib.kimi", Source), "PackageId=\"lib\" PackageVersion=\"1\"");
        var project = this.WriteProject("App", ("main.kimi", Tested), string.Empty, "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}");
        var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken); // A check never restores.
        var (alone, main, library) = (this.PathOf("Alone.kimi"), this.PathOf("App", "main.kimi"), this.PathOf("Lib", "lib.kimi"));
        await using var client = new LspTestClient();
        await client.InitializeAsync(capabilities: Related);
        await client.OpenAsync(alone, Source + "public func main() => ()\n");
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{alone} (Product {TargetProfile.Windows.Target}): Completed"));
        await client.OpenAsync(main, Tested);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {TargetProfile.Windows.Target}): Completed"));
        await client.HoverAsync(main, 0, 0); // Its answer follows every list of the results adopted before it.
        foreach (var path in new[] { alone, main, library })
        {
            var list = client.Received.Last(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path))).GetProperty("params").GetProperty("diagnostics");
            var record = Assert.Single(list.EnumerateArray());
            Assert.Equal((nameof(DiagnosticCode.StaticNotDestroyed_Kd), 2), (record.GetProperty("code").GetString(), record.GetProperty("severity").GetInt32()));
            Assert.Equal(4, record.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
            var related = Assert.Single(record.GetProperty("relatedInformation").EnumerateArray());
            Assert.Equal("declaration: this `drop` does not run", related.GetProperty("message").GetString());
            Assert.Equal(2, related.GetProperty("location").GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        }
    }

    // SPEC 23.4: a document of two projects has one list, in which an error of both stands once beside an error of one; when a project goes,
    // the other's list stays.
    [Fact]
    public async Task ADocumentOfTwoProjectsHasOneMergedList()
    {
        const string Linux = "x86_64-unknown-linux-musl";
        const string Source = "func one() -> i32 => true\n#if linux\n    func two() -> i32 => true\n";
        var project = this.WriteProject("App", ("main.kimi", Source));
        var other = this.PathOf("App", "Other.kimiproj");
        File.WriteAllText(other, $"OutputKind=\"Library\" Targets={{\"{Linux}\"}}");
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Source);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target}): Completed"));
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{other} (Product {Linux}): Completed"));
        var lists = await ListsAsync(client, main);
        Assert.Equal([0, 2], lists[^1]);

        File.Delete(other);
        await client.NotifyAsync("workspace/didChangeWatchedFiles", $"{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(other)}\",\"type\":3}}]}}");
        await client.PublishAsync(main);
        lists = await ListsAsync(client, main);
        Assert.Equal([0], lists[^1]);
    }

    // SPEC 23.4: when the project file names another target, the unit of the former target goes, and its list with it.
    [Fact]
    public async Task ARewrittenTargetRetiresItsUnitAndItsList()
    {
        const string Linux = "x86_64-unknown-linux-musl";
        const string Source = "#if windows\n    func one() -> i32 => true\n";
        var project = this.WriteProject("App", ("main.kimi", Source));
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Source);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product {TargetProfile.Windows.Target}): Completed"));

        this.WriteProject("App", ("main.kimi", Source), $"Targets={{\"{Linux}\"}}");
        await client.NotifyAsync("workspace/didChangeWatchedFiles", $"{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(project)}\",\"type\":2}}]}}");
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product {Linux}): Completed"));
        var lists = await ListsAsync(client, main);
        Assert.Equal([[1], []], lists);
    }

    // SPEC 23.4: the former target's Test unit stays until the new target's Product unit has reported, so an error of both is not sent anew.
    [Fact]
    public async Task AnErrorOfBothUnitsIsNotSentAgainWhenTheTargetIsReplaced()
    {
        const string Linux = "x86_64-unknown-linux-musl";
        const string Source = "func one() -> i32 => true\n\n#Test\nfunc checks()\n    $expect(one() == 1)\n";
        var project = this.WriteProject("App", ("main.kimi", Source));
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Source);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {TargetProfile.Windows.Target}): Completed"));

        this.WriteProject("App", ("main.kimi", Source), $"Targets={{\"{Linux}\"}}");
        await client.NotifyAsync("workspace/didChangeWatchedFiles", $"{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(project)}\",\"type\":2}}]}}");
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {Linux}): "));
        Assert.Equal([[0]], await ListsAsync(client, main));
    }

    // SPEC 23.4 (PLAN G4187): when the project file names no target any more, its Test unit goes as its Product unit does, and their list with
    // them: without a target nothing decides later whether the Test unit stays.
    [Fact]
    public async Task AProjectWithoutATargetRetiresItsTestUnitAndItsList()
    {
        const string Source = "func one( -> i32\n";
        var project = this.WriteProject("App", ("main.kimi", Source));
        var main = this.PathOf("App", "main.kimi");
        await using var client = new LspTestClient();
        await client.InitializeAsync();
        await client.OpenAsync(main, Source);
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Test {TargetProfile.Windows.Target}): Completed"));

        this.WriteProject("App", ("main.kimi", Source), "Targets={}");
        await client.NotifyAsync("workspace/didChangeWatchedFiles", $"{{\"changes\":[{{\"uri\":\"{LspTestClient.Uri(project)}\",\"type\":2}}]}}");
        await client.ReceiveAsync(x => LspTestClient.IsLog(x, $"{project} (Product): Blocked"));
        var lists = await ListsAsync(client, main);
        Assert.Equal([[0, 0], []], lists);
    }

    // The start lines of each list sent for a document so far; the answer to a request follows every list of the results adopted before it.
    private static async Task<int[][]> ListsAsync(LspTestClient client, string path)
    {
        await client.HoverAsync(path, 0, 0);
        return client.Received.Where(x => LspTestClient.IsPublish(x, LspTestClient.Uri(path)))
            .Select(static x => x.GetProperty("params").GetProperty("diagnostics").EnumerateArray()
                .Select(static y => y.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32()).ToArray()).ToArray();
    }

    private string PathOf(params string[] parts) => Path.Combine([this.directory, .. parts]);

    private string WriteProject(string name, (string File, string Text) source, string settings = "", string dependencies = "")
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".kimiproj");
        var targets = settings.Contains("Targets=", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{TargetProfile.Windows.Target}\"}} ";
        File.WriteAllText(path, $"OutputKind=\"Library\" {targets}Dependencies={{{dependencies}}} {settings}");
        File.WriteAllText(Path.Combine(folder, source.File), source.Text);
        return path;
    }
}
