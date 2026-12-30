// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 23.3: `kimi check --Format json` checks one unit through the shared check entry and writes the kimi.check/2 document
// to standard output alone; its records equal the text form's, its inputs carry the hash of the bytes that were read, and a
// project that cannot be loaded is a Blocked document.
public sealed class CheckJsonOutputTest : IDisposable
{
    internal const string Broken = "struct Resource\n    public var value: i32\n    public init(value: i32) => self.value = value\n    drop => ()\nfunc consume(value: Resource) => ()\npublic func main()\n    let resource = Resource.init(1)\n    consume(resource)\n";

    // The options name the target that WriteProject's projects have, so an implicit unit (a .kimi input) loads on a host that has no target.
    private static readonly KimiOptions Windows = new() { Target = TargetProfile.Windows.Target };

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-check-json-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(this.directory))
        {
            Directory.Delete(this.directory, true);
        }
    }

    // SPEC 23.2.2: a selected project whose sources cannot be listed does not load, a Blocked document with the read's reason
    // (Project.TryCreate). Selection reads the disk (PLAN G1259); the input source supplies the project's reads.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceListingFailuresProduceBlockedDocuments(bool accessDenied)
    {
        var project = this.WriteProject("App", "main.kimi", "()");
        var failure = accessDenied ? (Exception)new UnauthorizedAccessException("Directory access denied.") : new IOException("Directory disappeared.");
        var document = CheckJsonOutput.Create(new KimiOptions(), [Path.GetDirectoryName(project)!], TestContext.Current.CancellationToken, new FailingDirectoryInput(failure));
        AssertBlockedInput(document, project, failure.Message);
    }

    // IMPL 20.3.1, SPEC 23.2.3 (PLAN G1259): the JSON form's input is every command's selection. A row writes the project `name` with
    // its extra files ("file=text", '|'-separated) and gives the inputs relative to the test directory. A failed selection, or one
    // holding other than one project, is Blocked with one ProjectLoadFailed_Kd per message ('|'-separated codes) on the unit, whose
    // project is "" (kimi.check/2; S1015's /3 moves it to the root); note i is in record i, and the last record holds the rest.
    // Fail-before: F2 checked C.kimiproj; F3, F3' and F5 were neither a project nor a source file; F10's project was the directory;
    // G1, R13 and A2 met R9-M17's one-input limit; J1 was the source read's SourceReadFailed_Kd (PLAN G1653). F11 and J1' are guards:
    // dev Blocked F11 too and checked J1'. F3' (PLAN G1253's solution file) checked A, the solution's top-level LangVersion unread.
    [Theory]
    [InlineData("F2: IMPL 20.3.1: a directory holding more than one .kimisln is an error naming them", "C", "A.kimisln=Projects={}|B.kimisln=Projects={}", "C", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "More than one solution file in directory: ", "A.kimisln", "B.kimisln")]
    [InlineData("F3: IMPL 20.3.1: a .kimisln selects its projects", "A", "S.kimisln=Projects={\"A.kimiproj\"}", "A/S.kimisln", "A/A.kimiproj", null)]
    [InlineData("F3': IMPL 20.2.2: a solution's LangVersion must be supported; an unsupported one is the selection's Input error", "A", "S.kimisln=Projects={\"A.kimiproj\"} LangVersion=\"9.9.9\"", "A/S.kimisln", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Invalid solution configuration '", "Unsupported language version '9.9.9'")]
    [InlineData("F5: IMPL 20.3.1: an input A with another extension selects A.kimiproj (PLAN G1274)", "foo.bar", "", "foo.bar/foo.bar", "foo.bar/foo.bar.kimiproj", null)]
    [InlineData("F10: SPEC 23.2.3: a directory's two projects are two units, which kimi.check/2 cannot hold", "D", "E.kimiproj=", "D", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "JSON output checks one project; the selection holds 2.")]
    [InlineData("F11: SPEC 23.2.3: an empty selection is an Input error", "A", "S.kimisln=Projects={}", "A/S.kimisln", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "JSON output checks one project; the selection holds 0.")]
    [InlineData("G1: IMPL 20.3.1: a solution must be the only input word", "P", "S.kimisln=Projects={\"P.kimiproj\"}|Q.kimiproj=", "P/S.kimisln|P/Q.kimiproj", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "A solution must be the only input: ", "S.kimisln")]
    [InlineData("R13: SPEC 23.1.2: each input's failure is its own record", "A", "", "absent|.", "", nameof(DiagnosticCode.ProjectLoadFailed_Kd) + "|" + nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Input not found", "No solution or project files found in directory: ")]
    [InlineData("A2: SPEC 23.2.3: repeated paths select one unit", "A", "", "A/A.kimiproj|A", "A/A.kimiproj", null)]
    [InlineData("J1: IMPL 20.3.1, SPEC 23.2.3: a solution's listed .kimi that does not exist is the unit's load failure", "A", "S.kimisln=Projects={\"absent.kimi\"}", "A/S.kimisln", "A/absent.kimi", nameof(DiagnosticCode.ProjectLoadFailed_Kd), "Source file not found: ")]
    [InlineData("J1': IMPL 20.3.1: a solution's listed .kimi that exists is its implicit unit", "A", "S.kimisln=Projects={\"main.kimi\"}", "A/S.kimisln", "A/main.kimi", null)]
    public void TheInputIsEveryCommandsSelection(string row, string name, string files, string inputs, string project, string? code, params string[] notes)
    {
        _ = row;
        this.WriteProject(name, "main.kimi", "::Kimi.Console.writeLine(\"Hello\")");
        foreach (var file in files.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = file.IndexOf('=', StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(this.directory, name, file[..separator]), file[(separator + 1)..]);
        }

        var document = CheckJsonOutput.Create(Windows, [.. inputs.Split('|').Select(x => Path.Combine(this.directory, x))], TestContext.Current.CancellationToken);
        Assert.Equal(project.Length == 0 ? string.Empty : Path.GetFullPath(Path.Combine(this.directory, project)), document.Unit.Project);
        Assert.Equal(code is null ? CheckOutcome.Completed : CheckOutcome.Blocked, document.Outcome);
        Assert.Equal(code is null, document.Accepted);
        string[] codes = code is null ? [] : code.Split('|');
        Assert.Equal(codes, document.Diagnostics.Select(static x => x.Code));
        for (var i = 0; i < notes.Length; i++)
        {
            Assert.Contains(notes[i], document.Diagnostics[Math.Min(i, codes.Length - 1)].Note, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InvalidPathsProduceBlockedDocuments()
    {
        var document = CheckJsonOutput.Create(new KimiOptions(), ["invalid\0.kimiproj"], TestContext.Current.CancellationToken);
        AssertBlockedInput(document, string.Empty, null);
    }

    // SPEC 23.2.2: a cancelled token ends the check without a document. Any other OperationCanceledException in a unit's load is the
    // unit's fault, never an Input failure (DECISIONS R9-M12, PLAN G1650: the token alone decides cancellation, and Project.Load observes
    // none): a Faulted document, one CheckFaulted_Kd at the project file. Fail-before: the listing's exception left the command.
    [Fact]
    public void CancellationDoesNotBecomeAnInputFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => CheckJsonOutput.Create(new KimiOptions(), [], cancellation.Token));
        var project = this.WriteProject("App", "main.kimi", "()");
        var document = CheckJsonOutput.Create(new KimiOptions(), [Path.GetDirectoryName(project)!], TestContext.Current.CancellationToken, new FailingDirectoryInput(new OperationCanceledException()));
        Assert.Equal(CheckOutcome.Faulted, document.Outcome);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), record.Code);
        Assert.Equal(project, Location(document, record));
    }

    private static void AssertBlockedInput(CheckDocument document, string path, string? reason)
    {
        Assert.Equal(CheckOutcome.Blocked, document.Outcome);
        Assert.False(document.Accepted);
        Assert.Equal(path, document.Unit.Project);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), record.Code);
        var json = JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal("Blocked", parsed.RootElement.GetProperty("outcome").GetString());
        if (reason is not null)
        {
            Assert.Contains(reason, json, StringComparison.Ordinal);
        }
    }

    // SPEC 23.2.3's publication (Tatara design A4 §2.2, C-427 B1 and r3): Publish holds the process's Ctrl+C action empty from the
    // token's last check to the flush. A cancellation before it writes no JSON (OperationCanceledException: the command's 130); a press
    // during the write calls the held action and changes nothing, the document whole; the action is restored after either. The row's
    // own action stands for the default, which no in-process test calls (r2); the class runs alone, as it replaces Program.CancelKey.
    [Collection<ConsoleIsolationCollection>]
    public sealed class Publication
    {
        [Fact]
        public void ThePublicationHoldsTheCtrlCAction()
        {
            var document = CheckJsonOutput.Create(new KimiOptions(), ["invalid\0.kimiproj"], TestContext.Current.CancellationToken);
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
                var output = new PressingWriter();
                CheckJsonOutput.Publish(output, document, TestContext.Current.CancellationToken);
                Assert.Equal(JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument) + Environment.NewLine, output.ToString());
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

        // Standard output whose line write presses Ctrl+C first.
        private sealed class PressingWriter : StringWriter
        {
            public override void WriteLine(string? value)
            {
                Program.CancelKey();
                base.WriteLine(value);
            }
        }
    }

    // The disk's file reads, and a listing that fails.
    private sealed class FailingDirectoryInput(Exception failure) : CheckInputSource
    {
        public override bool Exists(string path) => File.Exists(path);

        public override byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

        public override SourceContent ReadSource(string path) => throw new InvalidOperationException("No source should be read.");

        public override string[] GetFiles(string directory, string pattern) => throw failure;
    }

    // The disk, but one file's reads throw (its bytes and its source: the document reads a source through the bytes).
    private sealed class FailingReadInput(string failing, Exception failure) : CheckInputSource
    {
        public override bool Exists(string path) => Disk.Exists(path);

        public override byte[] ReadAllBytes(string path) => SourceIdentity.PathComparer.Equals(path, failing) ? throw failure : Disk.ReadAllBytes(path);

        public override SourceContent ReadSource(string path) => SourceIdentity.PathComparer.Equals(path, failing) ? throw failure : Disk.ReadSource(path);

        public override string[] GetFiles(string directory, string pattern) => Disk.GetFiles(directory, pattern);
    }

    [Fact]
    public void TheDocumentHoldsTheUnitItsSourcesAndTheRecords()
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var document = CheckJsonOutput.Create(new KimiOptions(), [project], TestContext.Current.CancellationToken);
        Assert.Equal(CheckDocument.SchemaName, document.Schema);
        Assert.Equal(Compilation.CompilerVersion, document.Compiler);
        Assert.Equal(new CheckUnitDescription(project, TargetProfile.Windows.Target, CheckMode.Product, false), document.Unit);
        Assert.Equal(CheckOutcome.Completed, document.Outcome);
        Assert.False(document.Accepted);
        Assert.Equal(TestPresence.No, document.TestPresence);

        // Every published input carries the hash of the bytes that were read; the project file is read but named by no record (SPEC 23.1.2).
        Assert.Equal([Path.Combine(Path.GetDirectoryName(project)!, "main.kimi")], document.Sources.Select(static x => x.Path));
        Assert.All(document.Sources, x => Assert.Equal(Hash(x.Path), x.Sha256));
        Assert.All(document.Sources, static x => Assert.True(x.IsInput));

        // The entry is shared, so the records are those the check service publishes for the same inputs.
        Assert.True(
            Project.TryCreate(Kimigayo.CreateSilent(), null, project, CheckInputSource.Disk, out var loaded, out var failures),
            string.Join(", ", failures));
        var expected = CheckService.Run(loaded, TargetProfile.Windows.Target, CheckMode.Product, false, CheckInputSource.Disk, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Diagnostics, document.Diagnostics);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.TransferRequired_Kd), record.Code);
        Assert.NotNull(record.Repairs);
    }

    // SPEC 23.2.3, IMPL 20.3 (PLAN G1364): the unit's target is the project's selection. Its failure (none configured, several without
    // --Target, a --Target the project does not configure) is the unit's one ProjectPreparationFailed_Kd record, Blocked, and unit.target
    // is the --Target value or the empty string. Fail-before: none and several without --Target were TargetSelectionRequired_Kd without a
    // note.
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
        var document = CheckJsonOutput.Create(new KimiOptions { Target = selected }, [project], TestContext.Current.CancellationToken);
        Assert.Equal(new CheckUnitDescription(project, target, CheckMode.Product, false), document.Unit);
        Assert.Equal(note is null ? CheckOutcome.Completed : CheckOutcome.Blocked, document.Outcome);
        Assert.Equal(note is null, document.Accepted);
        (string Code, string? Note)[] records = note is null ? [] : [(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), note)];
        Assert.Equal(records, document.Diagnostics.Select(static x => (x.Code, x.Note)));
    }

    [Fact]
    public void TheJsonFormFollowsTheSchemaAndRoundTrips()
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var document = CheckJsonOutput.Create(new KimiOptions(), [project], TestContext.Current.CancellationToken);
        var json = JsonSerializer.Serialize(document, DiagnosticJsonContext.Default.CheckDocument);
        Assert.StartsWith("{\"schema\":\"kimi.check/2\",\"compiler\":\"", json, StringComparison.Ordinal);
        Assert.Contains("\"unit\":{\"project\":", json, StringComparison.Ordinal);
        Assert.Contains("\"mode\":\"Product\",\"debug\":false}", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"Completed\",\"accepted\":false,\"testPresence\":\"No\",\"sources\":[{\"path\":", json, StringComparison.Ordinal);
        Assert.Contains("\"isInput\":true,\"sha256\":\"", json, StringComparison.Ordinal);
        Assert.Contains("\"diagnostics\":[{\"code\":\"TransferRequired_Kd\",\"severity\":\"Error\",\"category\":\"Language\",\"message\":", json, StringComparison.Ordinal);
        Assert.Contains("\"repairs\":[{\"kind\":\"Repair.Transfer\",", json, StringComparison.Ordinal);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(["schema", "compiler", "unit", "outcome", "accepted", "testPresence", "sources", "diagnostics"], parsed.RootElement.EnumerateObject().Select(static x => x.Name));
        Assert.Equal(document, JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.CheckDocument));
    }

    // SPEC 23.2.2: a project that cannot be found or loaded, and a directory without exactly one project, are Blocked documents.
    [Theory]
    [InlineData("missing", "App.kimiproj", "ProjectLoadFailed_Kd")]
    [InlineData("empty", "", "ProjectLoadFailed_Kd")]
    public void AnInputThatCannotBeCheckedIsBlocked(string folder, string file, string code)
    {
        var path = Path.Combine(this.directory, folder);
        Directory.CreateDirectory(path);
        var input = file.Length == 0 ? path : Path.Combine(path, file);
        var document = CheckJsonOutput.Create(new KimiOptions(), [input], TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Blocked, document.Outcome);
        Assert.False(document.Accepted);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal(code, record.Code);
        Assert.All(document.Sources, static x => Assert.Null(x.Sha256));
    }

    // SPEC 23.1.2: each independent configuration failure of a project that cannot be loaded is its own record.
    [Fact]
    public void EachConfigurationFailureOfAnUnloadedProjectIsReported()
    {
        var project = this.WriteProject("App", "main.kimi", "()");
        File.AppendAllText(project, " PackageId=\"Bad\" PackageVersion=\"1\" Alias={\" \"}");
        var document = CheckJsonOutput.Create(new KimiOptions(), [project], TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Blocked, document.Outcome);
        Assert.All(document.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), x.Code));
        Assert.Equal(2, document.Diagnostics.Length);
        const string identity = "PackageId and PackageVersion must both be supplied with valid exact identity spellings.";
        Assert.Single(document.Diagnostics, static x => x.Note!.EndsWith(identity, StringComparison.Ordinal));
        Assert.Single(document.Diagnostics, static x => x.Note!.EndsWith("Alias requires nonempty Container paths.", StringComparison.Ordinal));
    }

    // SPEC 23.2.3 (PLAN G1010): a project whose load fails is a Blocked document, its reason the record (its file's read; its
    // configuration's parse and an ill-typed value, IMPL 20.2), and one whose load ends by any other exception is a Faulted document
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
        var document = CheckJsonOutput.Create(new KimiOptions(), [project], TestContext.Current.CancellationToken, failure is null ? null : new FailingInputSource(project, failure));
        Assert.Equal(code == nameof(DiagnosticCode.CheckFaulted_Kd) ? CheckOutcome.Faulted : CheckOutcome.Blocked, document.Outcome);
        Assert.False(document.Accepted);
        Assert.Equal(notes.Length, document.Diagnostics.Length);
        Assert.All(document.Diagnostics, x => Assert.Equal(code, x.Code));
        Assert.All(notes, x => Assert.Single(document.Diagnostics, y => y.Note!.EndsWith(x, StringComparison.Ordinal)));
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
        CheckInputSource inputs = check ? new FailingReadInput(source, failure) : new FailingInputSource(source, failure);
        var document = CheckJsonOutput.Create(Windows, [source], TestContext.Current.CancellationToken, inputs);
        Assert.Equal(CheckOutcome.Faulted, document.Outcome);
        Assert.False(document.Accepted);
        var record = Assert.Single(document.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), record.Code);
        Assert.Equal("System.InvalidOperationException: outer ---> System.FormatException: inner", record.Note);
        Assert.Equal(source, Location(document, record));
    }

    // Standard output carries the document alone; the exit code follows acceptance as in the text form.
    [Fact]
    public async Task TheCommandWritesOnlyTheDocumentToStandardOutput()
    {
        var project = this.WriteProject("App", "main.kimi", Broken);
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = this.directory,
        };
        start.ArgumentList.Add("check");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("--Format");
        start.ArgumentList.Add("json");
        using var process = Process.Start(start)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, process.ExitCode);
        using var parsed = JsonDocument.Parse(stdout);
        Assert.Equal(CheckDocument.SchemaName, parsed.RootElement.GetProperty("schema").GetString());
        Assert.Equal("Completed", parsed.RootElement.GetProperty("outcome").GetString());
        Assert.DoesNotContain("TransferRequired_Kd", stderr, StringComparison.Ordinal);
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static string? Location(CheckDocument document, CheckDiagnostic record) => record.Source < 0 ? null : document.Sources[record.Source].Path;

    private string WriteProject(string name, string file, string text)
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".kimiproj");
        File.WriteAllText(path, $"OutputKind=\"Application\" Targets={{\"{TargetProfile.Windows.Target}\"}}");
        File.WriteAllText(Path.Combine(folder, file), text);
        return path;
    }
}
