// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kimi;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.2.3, 23.3: `kimi check --Format json` checks every selected unit through the shared check entry and writes one kimi.check/3 document
// to standard output alone: each unit's records equal the text form's, its inputs carry the hash of the bytes that were read, a project
// that cannot be loaded is a Blocked unit, and a failed selection is the command's. Every document that a row makes follows the schema file.
public sealed class CheckJsonOutputTest : IDisposable
{
    internal const string Broken = "struct Resource\n    public var value: i32\n    public init(value: i32) => self.value = value\n    drop => ()\nfunc consume(value: Resource) => ()\npublic func main()\n    let resource = Resource.init(1)\n    consume(resource)\n";

    // The options name the target that WriteProject's projects have, so an implicit unit (a .kimi input) loads on a host that has no target.
    private static readonly KimiOptions Windows = new() { Target = TargetProfile.Windows.Target };

    private static readonly JsonSchema Schema = new(Repository.ReadText("docs", "spec", "schemas", "check-output.schema.json"));

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-check-json-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(this.directory))
        {
            Directory.Delete(this.directory, true);
        }
    }

    // SPEC 23.2.2: a selected project whose sources cannot be listed does not load, a Blocked unit with the read's reason
    // (Project.TryCreate). Selection reads the disk (PLAN G1259); the supplier gives the project's inputs.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceListingFailuresProduceBlockedUnits(bool accessDenied)
    {
        var project = this.WriteProject("App", "main.kimi", "()");
        var failure = accessDenied ? (Exception)new UnauthorizedAccessException("Directory access denied.") : new IOException("Directory disappeared.");
        var unit = Assert.Single(Create(new KimiOptions(), [Path.GetDirectoryName(project)!], FailingDirectory(project, failure)).Units);
        Assert.Equal(CheckOutcome.Blocked, unit.Outcome);
        Assert.False(unit.Accepted);
        Assert.Equal(Spelled(project), unit.Unit.Project);
        var record = Assert.Single(unit.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), record.Code);
        Assert.Contains(failure.Message, record.Note, StringComparison.Ordinal);
    }

    // IMPL 20.3.1, SPEC 23.2.3 (PLAN G1259): the JSON form's input is every command's selection. A row writes the project `name` with
    // its extra files ("file=text", '|'-separated) and gives the inputs relative to the test directory and the units' projects ('|'-separated).
    // A failed selection, an empty one among them, has no unit: the command is Blocked, one ProjectLoadFailed_Kd per message ('|'-separated
    // codes). Note i is in record i, and the last record holds the rest; J1's record is its unit's.
    [Theory]
    [InlineData("F2: IMPL 20.3.1: a directory holding more than one .kimisln is an error naming them", "C", "A.kimisln=Projects={}|B.kimisln=Projects={}", "C", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "More than one solution file in directory: ", "A.kimisln", "B.kimisln")]
    [InlineData("F3: IMPL 20.3.1: a .kimisln selects its projects", "A", "S.kimisln=Projects={\"A.kimiproj\"}", "A/S.kimisln", "A/A.kimiproj", null)]
    [InlineData("F3': IMPL 20.2.2: a solution's LangVersion must be supported; an unsupported one is the selection's Input error", "A", "S.kimisln=Projects={\"A.kimiproj\"} LangVersion=\"9.9.9\"", "A/S.kimisln", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Invalid solution configuration '", "Unsupported language version '9.9.9'")]
    [InlineData("F5: IMPL 20.3.1: an input A with another extension selects A.kimiproj (PLAN G1274)", "foo.bar", "", "foo.bar/foo.bar", "foo.bar/foo.bar.kimiproj", null)]
    [InlineData("F10: SPEC 23.2.3: a directory's two projects are two units", "D", "E.kimiproj=Targets={\"x86_64-pc-windows-msvc\"}", "D", "D/D.kimiproj|D/E.kimiproj", null)]
    [InlineData("F11: SPEC 23.2.3: an empty selection is an Input error", "A", "S.kimisln=Projects={}", "A/S.kimisln", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "The selection is empty: the solution's Projects lists no project.")]
    [InlineData("G1: IMPL 20.3.1: a solution must be the only input word", "P", "S.kimisln=Projects={\"P.kimiproj\"}|Q.kimiproj=", "P/S.kimisln|P/Q.kimiproj", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "A solution must be the only input: ", "S.kimisln")]
    [InlineData("R13: SPEC 23.1.2: each input's failure is its own record", "A", "", "absent|.", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd) + "|" + nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Input not found", "No solution or project files found in directory: ")]
    [InlineData("A2: SPEC 23.2.3: repeated paths select one unit", "A", "", "A/A.kimiproj|A", "A/A.kimiproj", null)]
    [InlineData("J1: IMPL 20.3.1, SPEC 23.2.3: a solution's listed .kimi that does not exist is the unit's load failure", "A", "S.kimisln=Projects={\"absent.kimi\"}", "A/S.kimisln", "A/absent.kimi", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Source file not found: ")]
    [InlineData("J1': IMPL 20.3.1: a solution's listed .kimi that exists is its implicit unit", "A", "S.kimisln=Projects={\"main.kimi\"}", "A/S.kimisln", "A/main.kimi", null)]
    public void TheInputIsEveryCommandsSelection(string row, string name, string files, string inputs, string projects, string? code, params string[] notes)
    {
        _ = row;
        this.WriteProject(name, "main.kimi", "::Kimi.Console.writeLine(\"Hello\")");
        foreach (var file in files.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = file.IndexOf('=', StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(this.directory, name, file[..separator]), file[(separator + 1)..]);
        }

        var document = Create(Windows, [.. inputs.Split('|').Select(this.Full)], DiskReader.Read);
        Assert.Equal(projects.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(x => Spelled(this.Full(x))), document.Units.Select(static x => x.Unit.Project));
        Assert.Equal(code is null ? CheckOutcome.Completed : CheckOutcome.Blocked, document.Outcome);
        Assert.Equal(code is null, document.Accepted);
        string[] codes = code is null ? [] : code.Split('|');
        CheckDiagnostic[] records = [.. document.Diagnostics, .. document.Units.SelectMany(static x => x.Diagnostics)];
        Assert.Equal(codes, records.Select(static x => x.Code));
        for (var i = 0; i < notes.Length; i++)
        {
            Assert.Contains(notes[i], records[Math.Min(i, codes.Length - 1)].Note, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnInvalidPathIsAFailedSelection()
    {
        var document = Create(new KimiOptions(), ["invalid\0.kimiproj"], DiskReader.Read);
        Assert.Equal(CheckOutcome.Blocked, document.Outcome);
        Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), Assert.Single(document.Diagnostics).Code);
    }

    // SPEC 23.2.3: an internal failure of the selection is the command's: Faulted, its one Internal error without a location, no unit. A list
    // of inputs that is none is the row's defect.
    [Fact]
    public void AnInternalFailureOfTheSelectionIsTheCommandsFault()
    {
        var document = Create(new KimiOptions(), null!, DiskReader.Read);
        Assert.Equal(CheckOutcome.Faulted, document.Outcome);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.CheckFaulted_Kd), DiagnosticCategory.Internal, -1), (record.Code, record.Category, record.Source));
        Assert.StartsWith("System.NullReferenceException: ", record.Note, StringComparison.Ordinal);
    }

    // SPEC 23.2.3: one unit for each path that the host tells apart, named by its absolute path with '/', in Unicode scalar order of these
    // names (A before A1, which the native '\' reverses), whatever order and spelling the inputs have.
    [Theory]
    [InlineData("B/B.kimiproj|A/A.kimiproj", "A/A.kimiproj|B/B.kimiproj")]
    [InlineData("B/B.kimiproj|A1/A1.kimiproj|A/A.kimiproj", "A/A.kimiproj|A1/A1.kimiproj|B/B.kimiproj")]
    [InlineData("B|A1/../A/./A.kimiproj|B/B|A", "A/A.kimiproj|B/B.kimiproj")]
    [InlineData("b/B.kimiproj|A/A.kimiproj|B/B.kimiproj|a/a.kimiproj", "A/A.kimiproj|B/B.kimiproj", true)]
    public void TheUnitsAreTheSelectedPathsInTheirOrder(string inputs, string projects, bool ignoresCase = false)
    {
        Assert.SkipUnless(!ignoresCase || SourceIdentity.PathComparer.Equals("a", "A"), "The host compares paths without case.");
        foreach (var name in new[] { "A", "A1", "B" })
        {
            this.WriteProject(name, "main.kimi", "()");
        }

        var document = Create(new KimiOptions(), [.. inputs.Split('|').Select(x => Path.Combine(this.directory, x))], DiskReader.Read);
        Assert.Equal(projects.Split('|').Select(x => Spelled(this.Full(x))), document.Units.Select(static x => x.Unit.Project));
        Assert.True(document.Accepted);
    }

    // SPEC 23.2.3: every selected unit is checked whatever another gives, with the result that it has alone, its source table and its inputs
    // included; the command is Faulted where a unit is, otherwise Blocked where one is, otherwise Completed, and accepted where every unit
    // is. A letter is a project: accepted, rejected, blocked by its configuration, or faulted while its source is read.
    [Theory]
    [InlineData("aa", CheckOutcome.Completed, true)]
    [InlineData("ra", CheckOutcome.Completed, false)]
    [InlineData("ar", CheckOutcome.Completed, false)]
    [InlineData("bar", CheckOutcome.Blocked, false)]
    [InlineData("ab", CheckOutcome.Blocked, false)]
    [InlineData("far", CheckOutcome.Faulted, false)]
    [InlineData("bfa", CheckOutcome.Faulted, false)]
    [InlineData("fb", CheckOutcome.Faulted, false)]
    public void EveryUnitIsCheckedAndTheCommandAggregatesTheirResults(string kinds, CheckOutcome outcome, bool accepted)
    {
        var projects = new string[kinds.Length];
        Func<InputKey, InputState> supply = DiskReader.Read;
        for (var i = 0; i < kinds.Length; i++)
        {
            projects[i] = this.WriteProject("P" + i, "main.kimi", kinds[i] == 'r' ? Broken : "()");
            if (kinds[i] == 'b')
            {
                File.AppendAllText(projects[i], " PackageId=\"Bad\"");
            }
            else if (kinds[i] == 'f')
            {
                var (before, source) = (supply, InputKey.File(Path.Combine(Path.GetDirectoryName(projects[i])!, "main.kimi")));
                supply = key => key == source ? throw new InvalidOperationException("defect") : before(key);
            }
        }

        var document = Create(new KimiOptions(), projects, supply);
        Assert.Equal((outcome, accepted), (document.Outcome, document.Accepted));
        Assert.Equal(kinds.Select(static x => x switch { 'f' => CheckOutcome.Faulted, 'b' => CheckOutcome.Blocked, _ => CheckOutcome.Completed }), document.Units.Select(static x => x.Outcome));
        Assert.Equal(kinds.Select(static x => x == 'a'), document.Units.Select(static x => x.Accepted));
        Assert.Equal(projects.Select(x => Json(Create(new KimiOptions(), [x], supply).Units)), document.Units.Select(static x => Json([x])));

        static string Json(CheckUnitResult[] units) => CheckJsonOutputTest.Json(CheckDocument.Create(units));
    }

    // SPEC 23.2.2: a cancelled token ends the check without a document. Any other OperationCanceledException in a unit's load is the
    // unit's fault, never an Input failure (DECISIONS R9-M12, PLAN G1650: the token alone decides cancellation, and Project.Load observes
    // none): a Faulted unit, one CheckFaulted_Kd at the project file.
    [Fact]
    public void CancellationDoesNotBecomeAnInputFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => CheckJsonOutput.Create(new KimiOptions(), [], DiskReader.Read, cancellation.Token));
        var project = this.WriteProject("App", "main.kimi", "()");
        var unit = Assert.Single(Create(new KimiOptions(), [Path.GetDirectoryName(project)!], FailingDirectory(project, new OperationCanceledException())).Units);
        Assert.Equal(CheckOutcome.Faulted, unit.Outcome);
        var record = Assert.Single(unit.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), record.Code);
        Assert.Equal(project, Location(unit, record));
    }

    // SPEC 23.2.3's publication (Tatara design A4 §2.2, C-427 B1 and r3): Publish holds the process's Ctrl+C action empty from the
    // token's last check to the flush. A cancellation before it writes no JSON (OperationCanceledException: the command's 130); a press
    // during the write, or a cancellation then, changes nothing, the document of all units whole; the action is restored after either. The
    // row's own action stands for the default, which no in-process test calls (r2); the class runs alone, as it replaces Program.CancelKey.
    [Collection<ConsoleIsolationCollection>]
    public sealed class Publication : IDisposable
    {
        private readonly CheckJsonOutputTest outer = new();

        public void Dispose() => this.outer.Dispose();

        // SPEC 23.2.3: a cancellation while a unit is checked, the first or the last, discards every unit's result: nothing is written.
        [Theory]
        [InlineData("A")]
        [InlineData("B")]
        public void ACancellationBeforePublicationDiscardsEveryResult(string during)
        {
            var projects = new[] { "A", "B" }.Select(x => this.outer.WriteProject(x, "main.kimi", "()")).ToArray();
            using var cancelled = new CancellationTokenSource();
            var output = new StringWriter();
            Assert.ThrowsAny<OperationCanceledException>(() => CheckJsonOutput.Publish(output, CheckJsonOutput.Create(new KimiOptions(), projects, Supply, cancelled.Token), cancelled.Token));
            Assert.True(cancelled.IsCancellationRequested);
            Assert.Equal(string.Empty, output.ToString());

            InputState Supply(InputKey key)
            {
                if (key == InputKey.File(this.outer.Full(during + "/main.kimi")))
                {
                    cancelled.Cancel();
                }

                return DiskReader.Read(key);
            }
        }

        // IMPL 20.3: the cancelled command returns 130 and leaves standard output empty.
        [Fact]
        public async Task TheCancelledCommandReturns130AndWritesNothing()
        {
            var project = this.outer.WriteProject("A", "main.kimi", "()");
            var kimigayo = Kimigayo.CreateSilent();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var output = Console.Out;
            using var stdout = new StringWriter();
            Console.SetOut(stdout);
            try
            {
                await new CheckCommand(null!, kimigayo, new Solution(kimigayo)).Execute([project, "--Format", "json"], cancelled.Token);
            }
            finally
            {
                Console.SetOut(output);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal((130, string.Empty), (exit, stdout.ToString()));
        }

        [Fact]
        public void ThePublicationHoldsTheCtrlCAction()
        {
            var document = Create(new KimiOptions(), [this.outer.WriteProject("A", "main.kimi", Broken), this.outer.WriteProject("B", "main.kimi", "()")], DiskReader.Read);
            var previous = Program.CancelKey;
            var pressed = 0;
            Action action = () => pressed++;
            Program.CancelKey = action;
            try
            {
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                var none = new PressingWriter();
                Assert.Throws<OperationCanceledException>(() => CheckJsonOutput.Publish(none, document, cancelled.Token));
                Assert.Equal(string.Empty, none.ToString());
                Assert.Same(action, Program.CancelKey);
                using var late = new CancellationTokenSource();
                var output = new PressingWriter { Pressed = late.Cancel };
                CheckJsonOutput.Publish(output, document, late.Token);
                Assert.True(late.IsCancellationRequested);
                Assert.Equal(Json(document) + Environment.NewLine, output.ToString());
                Assert.Equal(0, pressed);
                Assert.Same(action, Program.CancelKey);
                Program.CancelKey();
                Assert.Equal(1, pressed);
            }
            finally
            {
                Program.CancelKey = previous;
            }
        }

        // Standard output whose line write presses Ctrl+C first, beside any other cancellation of the command.
        private sealed class PressingWriter : StringWriter
        {
            public Action? Pressed { get; init; }

            public override void WriteLine(string? value)
            {
                Program.CancelKey();
                this.Pressed?.Invoke();
                base.WriteLine(value);
            }
        }
    }

    [Fact]
    public void TheDocumentHoldsTheUnitItsSourcesAndTheRecords()
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var document = Create(new KimiOptions(), [project], DiskReader.Read);
        Assert.Equal(CheckDocument.SchemaName, document.Schema);
        Assert.Equal(Compilation.CompilerVersion, document.Compiler);
        var unit = Assert.Single(document.Units);
        Assert.Equal(new CheckUnitDescription(Spelled(project), TargetProfile.Windows.Target, CheckMode.Product, false), unit.Unit);
        Assert.Equal(CheckOutcome.Completed, unit.Outcome);
        Assert.False(unit.Accepted);
        Assert.Equal(TestPresence.No, unit.TestPresence);

        // Every published source carries the hash of the bytes that were read; the project file is read but named by no record (SPEC 23.1.2).
        Assert.Equal([Path.Combine(Path.GetDirectoryName(project)!, "main.kimi")], unit.Sources.Select(static x => x.Path));
        Assert.All(unit.Sources, x => Assert.Equal(Hash(x.Path), x.Sha256));
        Assert.All(unit.Sources, static x => Assert.True(x.IsInput));

        // The entry is shared, so the records are those the check service publishes for the same inputs.
        Assert.True(
            Project.TryCreate(Kimigayo.CreateSilent(), null, project, TestInputs.Disk(), out var loaded, out var failures),
            string.Join(", ", failures));
        var expected = CheckService.Run(loaded, TargetProfile.Windows.Target, CheckMode.Product, false, TestInputs.Disk(), TestContext.Current.CancellationToken);
        Assert.Equal(expected.Diagnostics, unit.Diagnostics);
        var record = Assert.Single(unit.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.TransferRequired_Kd), record.Code);
        Assert.NotNull(record.Repairs);
    }

    // SPEC 23.2.3, IMPL 20.3 (PLAN G1364): the unit's target is the project's selection. Its failure (none configured, several without
    // --Target, a --Target the project does not configure) is the unit's one ProjectPreparationFailed_Kd record, Blocked, and unit.target
    // is the --Target value or the empty string. A second project beside it, for Linux, has the target of its own selection.
    [Theory]
    [InlineData("", "", "", "At least one compilation target must be configured.")]
    [InlineData("\"x86_64-pc-windows-msvc\"", "", "x86_64-pc-windows-msvc", null)]
    [InlineData("\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"", "", "", "One of the configured targets must be selected.")]
    [InlineData("\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"", "x86_64-pc-windows-msvc", "x86_64-pc-windows-msvc", null)]
    [InlineData("\"x86_64-pc-windows-msvc\"", "x86_64-unknown-linux-musl", "x86_64-unknown-linux-musl", "The selected target is not configured in this project.")]
    public void TheUnitsTargetIsTheProjectsSelection(string targets, string selected, string target, string? note)
    {
        var folder = Path.Combine(this.directory, "App");
        Directory.CreateDirectory(folder);
        var project = Path.Combine(folder, "App.kimiproj");
        File.WriteAllText(project, $"OutputKind=\"Application\" Targets={{{targets}}}");
        File.WriteAllText(Path.Combine(folder, "main.kimi"), "::Kimi.Console.writeLine(\"Hello\")");
        var other = this.WriteProject("Other", "main.kimi", "()");
        File.WriteAllText(other, "OutputKind=\"Library\" Targets={\"x86_64-unknown-linux-musl\"}");
        var document = Create(new KimiOptions { Target = selected }, [project, other], DiskReader.Read);
        var unit = document.Units[0];
        Assert.Equal(new CheckUnitDescription(Spelled(project), target, CheckMode.Product, false), unit.Unit);
        Assert.Equal(note is null ? CheckOutcome.Completed : CheckOutcome.Blocked, unit.Outcome);
        Assert.Equal(note is null, unit.Accepted);
        (string Code, string? Note)[] records = note is null ? [] : [(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), note)];
        Assert.Equal(records, unit.Diagnostics.Select(static x => (x.Code, x.Note)));
        Assert.Equal(selected.Length == 0 ? "x86_64-unknown-linux-musl" : selected, document.Units[1].Unit.Target);
    }

    [Fact]
    public void TheJsonFormFollowsTheSchemaAndRoundTrips()
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var json = Json(Create(new KimiOptions(), [project], DiskReader.Read));
        Assert.StartsWith("{\"schema\":\"kimi.check/3\",\"compiler\":\"", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"Completed\",\"accepted\":false,\"sources\":[],\"diagnostics\":[],\"units\":[{\"unit\":{\"project\":", json, StringComparison.Ordinal);
        Assert.Contains("\"mode\":\"Product\",\"debug\":false}", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"Completed\",\"accepted\":false,\"testPresence\":\"No\",\"sources\":[{\"path\":", json, StringComparison.Ordinal);
        Assert.Contains("\"isInput\":true,\"sha256\":\"", json, StringComparison.Ordinal);
        Assert.Contains("\"diagnostics\":[{\"code\":\"TransferRequired_Kd\",\"severity\":\"Error\",\"category\":\"Language\",\"message\":", json, StringComparison.Ordinal);
        Assert.Contains("\"repairs\":[{\"kind\":\"Repair.Transfer\",", json, StringComparison.Ordinal);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(["schema", "compiler", "outcome", "accepted", "sources", "diagnostics", "units"], parsed.RootElement.EnumerateObject().Select(static x => x.Name));
        Assert.Equal(["unit", "outcome", "accepted", "testPresence", "sources", "inputs", "diagnostics"], parsed.RootElement.GetProperty("units")[0].EnumerateObject().Select(static x => x.Name));
        Assert.Equal(json, Json(JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.CheckDocument)!));
    }

    // The schema of SPEC 23.3 is a contract, so it refuses what is no document of its version: a row sets (null removes) one member of a
    // rejected unit's document, given by its path. The last three are allowed.
    [Theory]
    [InlineData("schema", "\"kimi.check/2\"")]
    [InlineData("units", null)]
    [InlineData("unit", "{}")]
    [InlineData("accepted", "\"false\"")]
    [InlineData("units/0/testPresence", "\"Maybe\"")]
    [InlineData("units/0/unit/target", null)]
    [InlineData("units/0/sources/0/sha256", "\"AB\"")]
    [InlineData("units/0/inputs/0/sha256", null)]
    [InlineData("units/0/inputs/0/isInput", "true")]
    [InlineData("units/0/diagnostics/0/source", "-2")]
    [InlineData("units/0/diagnostics/0/source", "0.5")]
    [InlineData("units/0/diagnostics/0/repairs/0/edits", "[]")]
    [InlineData("units/0/diagnostics/0/reason", "[{\"name\":\"x\",\"kind\":\"Origin\",\"value\":\"a\"}]")]
    [InlineData("units/0/diagnostics/0/reason", "[{\"name\":\"x\",\"kind\":\"Text\",\"value\":\"a\",\"origin\":\"borrow\"}]")]
    [InlineData("units/0/diagnostics/0/reason", "[{\"name\":\"x\",\"kind\":\"Origin\",\"value\":\"a\",\"origin\":\"borrow\"}]", true)]
    [InlineData("units/0/inputs", null, true)]
    [InlineData("units/0/sources/0/sha256", null, true)]
    public void TheSchemaRefusesWhatIsNoDocument(string path, string? value, bool allowed = false)
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var document = JsonNode.Parse(Json(Create(new KimiOptions(), [project], DiskReader.Read)))!;
        var members = path.Split('/');
        var node = members[..^1].Aggregate(document, static (x, y) => int.TryParse(y, out var i) ? x[i]! : x[y]!).AsObject();
        if (value is null)
        {
            Assert.True(node.Remove(members[^1]));
        }
        else
        {
            node[members[^1]] = JsonNode.Parse(value);
        }

        Assert.Equal(allowed, Schema.Errors(document.ToJsonString()).Count == 0);
    }

    // The test's own reader passes no keyword over: one that it does not know, in a part that no document reaches, fails the load.
    [Fact]
    public void TheSchemaReaderRefusesAnUnknownKeyword()
        => Assert.Throws<NotSupportedException>(() => new JsonSchema("{\"type\":\"object\",\"$defs\":{\"part\":{\"properties\":{\"x\":{\"maxLength\":1}}}}}"));

    // SPEC 23.3: a unit's inputs are the files whose content its check read, each once with the hash of its bytes, in Unicode scalar order
    // (U+FF21 before U+20000), of an accepted unit too, which has no source entry. Two projects with one library: each lists the library and
    // none of the other's. A file that is absent (the library's, before it is written; the lock of a project without Dependencies) or
    // cannot be read, a listing among them, has no entry, and the unit's other files have theirs.
    [Fact]
    public void AUnitsInputsAreTheFilesThatItsCheckRead()
    {
        const string Dependency = "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}";
        string[] a = ["A/A.kimiproj", "A/main.kimi", "A/\uFF21.kimi", "A/\U00020000.kimi"];
        string[] b = ["B/B.kimiproj", "B/main.kimi"];
        string[] projects = [this.WriteProject("A", "main.kimi", string.Empty, Dependency), this.WriteProject("B", "main.kimi", string.Empty, Dependency)];
        this.WriteProject("A", "\uFF21.kimi", string.Empty, Dependency);
        this.WriteProject("A", "\U00020000.kimi", string.Empty, Dependency);
        var document = Create(new KimiOptions(), projects, DiskReader.Read);
        Assert.Equal([a, b], document.Units.Select(this.Inputs));
        var library = this.WriteProject("Lib", "main.kimi", "public group Api\n    public func value() -> i32 => 1", "PackageId=\"lib\" PackageVersion=\"1\"");
        foreach (var project in projects)
        {
            var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
            DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken);
        }

        document = Create(new KimiOptions(), [.. projects, library], new ObservedInputs(DiskReader.Read).Read);
        Assert.True(document.Accepted);
        Assert.All(document.Units, static x => Assert.Empty(x.Sources));
        string[] shared = ["Lib/Lib.kimiproj", "Lib/main.kimi"];
        Assert.Equal(
            [["A/A.kimi.lock.json", .. a, .. shared], ["B/B.kimi.lock.json", .. b, .. shared], shared],
            document.Units.Select(this.Inputs));

        document = Create(new KimiOptions(), [projects[1]], TestInputs.Failing(this.Full("B/main.kimi"), new UnauthorizedAccessException("held")));
        Assert.Equal(["B/B.kimi.lock.json", "B/B.kimiproj", .. shared], this.Inputs(Assert.Single(document.Units)));
        document = Create(new KimiOptions(), [projects[1]], TestInputs.Failing(this.Full("Lib"), new UnauthorizedAccessException("held")));
        Assert.Equal(["B/B.kimi.lock.json", .. b, "Lib/Lib.kimiproj"], this.Inputs(Assert.Single(document.Units)));
    }

    // SPEC 23.2.3, 23.3: a unit's paths are spelled as the unit asks for them, whatever another one of the command wrote: two projects name one
    // library in two cases, the library is a unit too, its error stands in all three, and each has the result that it has alone.
    [Fact]
    public void AUnitsPathsAreSpelledAsTheUnitAsksForThem()
    {
        Assert.SkipUnless(SourceIdentity.PathComparer.Equals("a", "A"), "The host compares paths without case.");
        var library = this.WriteProject("Lib", "main.kimi", "public group Api\n    public func value() -> i32 => true", "PackageId=\"lib\" PackageVersion=\"1\"");
        var projects = new[] { ("A", "../LIB/lib.kimiproj"), ("B", "../Lib/Lib.kimiproj") }
            .Select(x => this.WriteProject(x.Item1, "main.kimi", string.Empty, $"Dependencies={{Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"{x.Item2}\"}}}}")).ToArray();
        foreach (var project in projects)
        {
            var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
            DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken);
        }

        var document = Create(new KimiOptions(), [.. projects, library], new ObservedInputs(DiskReader.Read).Read);
        Assert.Equal([5, 5, 2], document.Units.Select(static x => x.Inputs.Length));
        foreach (var (unit, project, folder) in document.Units.Zip([.. projects, library], ["LIB", "Lib", "Lib"]))
        {
            var source = Assert.Single(unit.Sources);
            Assert.Equal(Path.Combine(this.directory, folder, "main.kimi"), source.Path);
            Assert.Contains(new CheckInputEntry(source.Path, source.Sha256!), unit.Inputs);
            Assert.Equal(Json(CheckDocument.Create([.. Create(new KimiOptions(), [project], new ObservedInputs(DiskReader.Read).Read).Units])), Json(CheckDocument.Create([unit])));
        }
    }

    // SPEC 23.2.3: a project that cannot be found, and a directory without a project, are failed selections.
    [Theory]
    [InlineData("missing", "App.kimiproj", "ProjectLoadFailed_Kd")]
    [InlineData("empty", "", "ProjectLoadFailed_Kd")]
    public void AnInputThatSelectsNothingIsBlocked(string folder, string file, string code)
    {
        var path = Path.Combine(this.directory, folder);
        Directory.CreateDirectory(path);
        var input = file.Length == 0 ? path : Path.Combine(path, file);
        var document = Create(new KimiOptions(), [input], DiskReader.Read);
        Assert.Equal(CheckOutcome.Blocked, document.Outcome);
        Assert.False(document.Accepted);
        Assert.Equal(code, Assert.Single(document.Diagnostics).Code);
    }

    // SPEC 23.1.2: each independent configuration failure of a project that cannot be loaded is its own record.
    [Fact]
    public void EachConfigurationFailureOfAnUnloadedProjectIsReported()
    {
        var project = this.WriteProject("App", "main.kimi", "()");
        File.AppendAllText(project, " PackageId=\"Bad\" PackageVersion=\"1\" Alias={\" \"}");
        var unit = Assert.Single(Create(new KimiOptions(), [project], DiskReader.Read).Units);
        Assert.Equal(CheckOutcome.Blocked, unit.Outcome);
        Assert.All(unit.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), x.Code));
        Assert.Equal(2, unit.Diagnostics.Length);
        const string identity = "PackageId and PackageVersion must both be supplied with valid exact identity spellings.";
        Assert.Single(unit.Diagnostics, static x => x.Note!.EndsWith(identity, StringComparison.Ordinal));
        Assert.Single(unit.Diagnostics, static x => x.Note!.EndsWith("Alias requires nonempty Container paths.", StringComparison.Ordinal));
    }

    // SPEC 23.2.3 (PLAN G1010): a project whose load fails is a Blocked unit, its reason the record (its file's read; its
    // configuration's parse and an ill-typed value, IMPL 20.2), and one whose load ends by any other exception is a Faulted unit
    // (DIAGNOSTICS rule 9). A key that is not a name is the configuration's own failure (IMPL 20.1), each failure its record.
    [Theory]
    [InlineData("OutputKind={}", null, nameof(DiagnosticCode.ProjectLoadFailed_Kd), "': OutputKind must be Application or Library.")]
    [InlineData("OutputKind=\"Foo\"", null, nameof(DiagnosticCode.ProjectLoadFailed_Kd), "': OutputKind must be Application or Library.")]
    [InlineData("Targets=5", null, nameof(DiagnosticCode.ProjectLoadFailed_Kd), "': Targets has an ill-typed value.")]
    [InlineData("2=\"a\"", null, nameof(DiagnosticCode.ProjectLoadFailed_Kd), "': A setting name in the project file must be a name.")]
    [InlineData("", "held", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "' could not be loaded: held")]
    [InlineData("", "defect", nameof(DiagnosticCode.CheckFaulted_Kd), "System.InvalidOperationException: defect")]
    public void AProjectThatDoesNotLoadIsBlockedByItsLoadAndFaultedByAnyOtherException(string settings, string? thrown, string code, params string[] notes)
    {
        var project = this.WriteProject("App", "main.kimi", "()");
        if (settings.Length != 0)
        {
            // A row's Targets replaces the default (IMPL 20.2: a setting written twice is an error).
            File.WriteAllText(project, settings.Contains("Targets=", StringComparison.Ordinal) ? settings : $"Targets={{\"{TargetProfile.Windows.Target}\"}} {settings}");
        }

        var failure = thrown is null ? null : thrown == "held" ? new IOException(thrown) : (Exception)new InvalidOperationException(thrown);
        var unit = Assert.Single(Create(new KimiOptions(), [project], failure is null ? DiskReader.Read : TestInputs.Failing(project, failure)).Units);
        Assert.Equal(code == nameof(DiagnosticCode.CheckFaulted_Kd) ? CheckOutcome.Faulted : CheckOutcome.Blocked, unit.Outcome);
        Assert.False(unit.Accepted);
        Assert.Equal(notes.Length, unit.Diagnostics.Length);
        Assert.All(unit.Diagnostics, x => Assert.Equal(code, x.Code));
        Assert.All(notes, x => Assert.Single(unit.Diagnostics, y => y.Note!.EndsWith(x, StringComparison.Ordinal)));
    }

    // SPEC 23.2.3, IMPL 20.3.1 (PLAN G1653, G1730): an implicit unit is loaded by the one loader (Project.Load) as a project file is, so
    // an internal failure in its load is the unit's fault at its input, one CheckFaulted_Kd at the .kimi; so is one in its check (the
    // source's read throws an exception no read classifies). Fail-before: the load's fault without a location (G1653), the check's too
    // (G1730: an implicit project has no project file).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnImplicitUnitsInternalLoadFailureIsFaultedAtItsInput(bool check)
    {
        Directory.CreateDirectory(this.directory);
        var source = Path.Combine(this.directory, "Single.kimi");
        File.WriteAllText(source, "()");
        var failure = new InvalidOperationException("outer", new FormatException("inner"));
        var failing = TestInputs.Failing(source, failure);
        var loaded = !check; // The load asks whether the source exists, the check then for its text.
        InputState Supply(InputKey key)
        {
            var state = loaded ? failing(key) : DiskReader.Read(key);
            loaded = true;
            return state;
        }

        var unit = Assert.Single(Create(Windows, [source], Supply).Units);
        Assert.Equal(CheckOutcome.Faulted, unit.Outcome);
        Assert.False(unit.Accepted);
        var record = Assert.Single(unit.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), record.Code);
        Assert.Equal("System.InvalidOperationException: outer ---> System.FormatException: inner", record.Note);
        Assert.Equal(source, Location(unit, record));
    }

    // Standard output carries the document alone; the exit code follows the command's acceptance as in the text form.
    [Theory]
    [InlineData(1, Broken)]
    [InlineData(0, "()", "()")]
    [InlineData(1, "()", Broken)]
    public async Task TheCommandWritesOnlyTheDocumentToStandardOutput(int exit, params string[] sources)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = this.directory,
        };
        start.ArgumentList.Add("check");
        for (var i = 0; i < sources.Length; i++)
        {
            start.ArgumentList.Add(this.WriteProject("P" + i, "main.kimi", sources[i]));
        }

        start.ArgumentList.Add("--Format");
        start.ArgumentList.Add("json");
        using var process = Process.Start(start)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(exit, process.ExitCode);
        Assert.Empty(Schema.Errors(stdout));
        using var parsed = JsonDocument.Parse(stdout);
        Assert.Equal(sources.Length, parsed.RootElement.GetProperty("units").GetArrayLength());
        Assert.Equal("Completed", parsed.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(exit == 0, parsed.RootElement.GetProperty("accepted").GetBoolean());
        Assert.DoesNotContain("TransferRequired_Kd", stderr, StringComparison.Ordinal);
    }

    // The document as the command makes it, which follows the schema and has records of its own exactly where it has no unit (SPEC 23.2.3).
    private static CheckDocument Create(KimiOptions options, string[] args, Func<InputKey, InputState> supply)
    {
        var document = CheckJsonOutput.Create(options, args, supply, TestContext.Current.CancellationToken);
        Assert.Empty(Schema.Errors(Json(document)));
        Assert.Equal(document.Units.Length == 0, document.Diagnostics.Length != 0);
        Assert.False(document.Units.Length == 0 && document.Accepted);
        return document;
    }

    private static string Json(CheckDocument document) => JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument);

    private static string Spelled(string path) => path.Replace('\\', '/');

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    // The disk's files, and a project directory whose listing fails, so that no source is read.
    private static Func<InputKey, InputState> FailingDirectory(string project, Exception failure)
    {
        var supply = TestInputs.Failing(Path.GetDirectoryName(project)!, failure);
        return key => key.Identity.Value.EndsWith(".kimi", StringComparison.Ordinal) ? throw new InvalidOperationException("No source should be read.") : supply(key);
    }

    private static string? Location(CheckUnitResult unit, CheckDiagnostic record) => record.Source < 0 ? null : unit.Sources[record.Source].Path;

    private string Full(string path) => Path.GetFullPath(Path.Combine(this.directory, path));

    // A unit's inputs relative to the test's directory, once their hashes are the files'.
    private string[] Inputs(CheckUnitResult unit)
    {
        Assert.All(unit.Inputs, static x => Assert.Equal(Hash(x.Path), x.Sha256));
        return Array.ConvertAll(unit.Inputs, x => Spelled(Path.GetRelativePath(this.directory, x.Path)));
    }

    private string WriteProject(string name, string file, string text, string settings = "")
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".kimiproj");
        File.WriteAllText(path, $"OutputKind=\"{(settings.Length == 0 ? "Application" : "Library")}\" Targets={{\"{TargetProfile.Windows.Target}\"}} {settings}");
        File.WriteAllText(Path.Combine(folder, file), text);
        return path;
    }
}
