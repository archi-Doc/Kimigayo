// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Arc.Unit;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 23.2: the shared check entry, compilation-owned diagnostics and immutable check output.
public sealed partial class CheckServiceTest : IDisposable
{
    private const string Valid = "func one() -> i32 => 1\n";
    private const string Broken = "func one() -> i32 => 1 +\n";
    private const string Several = "Targets={\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"}";
    private const string Unreadable = "<unreadable>"; // An OverlayInputSource text: the file exists and is listed, but its reads fail.

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-check-" + Guid.NewGuid().ToString("N"));

    public CheckServiceTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    [Fact]
    public void TextOnlyPreparationFailuresBecomeBlockedDiagnostics()
    {
        var project = this.WriteProject("App", settings: "Targets={}");
        var output = this.Run(project);

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), failure.Code);
        Assert.Contains("At least one compilation target", failure.Note);
        Assert.Equal(SourceIdentity.FromPath(project), Location(output, failure));
    }

    // SPEC 23.2.1, 23.2.2: an unsupported target is an Input problem of its own, Blocked in the check entry and reported by the
    // command, never an unexplained rejection.
    [Fact]
    public async Task AnUnsupportedTargetIsAnInputProblem()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "Targets={\"unknown-none-elf\"}");
        var output = this.Run(project, target: "unknown-none-elf");
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnsupportedTarget_Kd), failure.Code);
        Assert.Equal(DiagnosticCategory.Input, failure.Category);

        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), project, out var loaded));
        loaded.KimiOptions = new Kimi.Command.KimiOptions { Target = "unknown-none-elf" };
        Assert.False(await loaded.Check(TestContext.Current.CancellationToken));
        Assert.Contains(nameof(DiagnosticCode.UnsupportedTarget_Kd), console.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), console.Output, StringComparison.Ordinal);
    }

    // IMPL 20.1 (DECISIONS R5-M175): two source names equal under simple case folding are a project preparation failure, Blocked before
    // the front end: ASCII case, and U+1E9E/U+00DF and U+017F/s, which OrdinalIgnoreCase misses; ß and ss differ (simple, not full,
    // folding).
    [Theory]
    [InlineData("A.kimi", "a.kimi", true)]
    [InlineData("\u1E9E.kimi", "\u00DF.kimi", true)]
    [InlineData("\u017F.kimi", "s.kimi", true)]
    [InlineData("\u00DF.kimi", "ss.kimi", false)]
    public void SourceNamesAreUniqueUnderSimpleCaseFolding(string first, string second, bool equal)
    {
        var project = this.WriteProject("App");
        var folder = Path.GetDirectoryName(project)!;
        const string other = "func two() -> i32 => 2\n";
        var inputs = new OverlayInputSource(new() { [Path.Combine(folder, first)] = Valid, [Path.Combine(folder, second)] = other });
        var output = this.Run(project, inputs: inputs);
        if (!equal)
        {
            Assert.Equal(CheckOutcome.Completed, output.Outcome);
            Assert.Empty(output.Diagnostics);
            return;
        }

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), failure.Code);
        Assert.Contains("simple case folding", failure.Note, StringComparison.Ordinal);
        Assert.Contains(first, failure.Note, StringComparison.Ordinal);
        Assert.Contains(second, failure.Note, StringComparison.Ordinal);
    }

    // IMPL 20.1 (DECISIONS R5-M175): a source name not in NFC is a project preparation failure, checked before folding: a decomposed
    // letter, and U+037E (a non-identifier scalar whose canonical decomposition is ';'); a precomposed name and one whose marks are in
    // canonical order are accepted. A name that is not well-formed UTF-16 (<D800>, a lone surrogate) fails too, and its note names the
    // source by its position, never the name (G1624, O-593 (a)): every note is well-formed.
    [Theory]
    [InlineData("e\u0301.kimi", false)]
    [InlineData("\u037E.kimi", false)]
    [InlineData("q\u0307\u0323.kimi", false)]
    [InlineData("T<D800>.kimi", false)]
    [InlineData("\u00E9.kimi", true)]
    [InlineData("q\u0323\u0307.kimi", true)]
    public void SourceNamesAreInNfc(string file, bool normalized)
    {
        var project = this.WriteProject("App");
        file = file.Replace("<D800>", "\uD800", StringComparison.Ordinal);
        var output = this.Run(project, inputs: new OverlayInputSource(new() { [Path.Combine(Path.GetDirectoryName(project)!, file)] = Valid }));
        if (normalized)
        {
            Assert.Equal(CheckOutcome.Completed, output.Outcome);
            Assert.Empty(output.Diagnostics);
            return;
        }

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), failure.Code);
        Assert.Contains("Normalization Form C", failure.Note, StringComparison.Ordinal);
        Assert.False(failure.Note!.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'));
    }

    // SPEC 23.1.2, IMPL 20.1 (DECISIONS R5-M175): each independent failure of a module's names is its own record: a name not in NFC,
    // and each group of names equal under simple case folding, three names in one group naming them all; each name that is not
    // well-formed UTF-16, named by its position in logical declaration order (G1624: T and U after B and S), its own record.
    [Fact]
    public void EachIndependentNameFailureIsReported()
    {
        var project = this.WriteProject("App");
        var folder = Path.GetDirectoryName(project)!;
        var files = new[] { "S.kimi", "s.kimi", "\u017F.kimi", "e\u0301.kimi", "B.kimi", "b.kimi", "T\uD800.kimi", "U\uD800.kimi" };
        var output = this.Run(project, inputs: new OverlayInputSource(files.ToDictionary(x => Path.Combine(folder, x), static _ => Valid)));
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.All(output.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), x.Code));
        var notes = output.Diagnostics.Select(static x => x.Note!).ToArray();
        Assert.Equal(5, notes.Length);
        Assert.Single(notes, static x => x.Contains("source 3 in logical declaration order is not well-formed UTF-16", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.Contains("source 4 in logical declaration order is not well-formed UTF-16", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.Contains("e\u0301.kimi", StringComparison.Ordinal) && x.Contains("Normalization", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.Contains("'S.kimi', 's.kimi', '\u017F.kimi'", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.Contains("'B.kimi', 'b.kimi'", StringComparison.Ordinal));
    }

    // SPEC 23.2.2, 23.1.2, IMPL 20.1 (DECISIONS R9-M27): a source whose name fails is not established, so its name failure is the only
    // record naming it and no source table holds it (a name not in NFC, encodable or not well-formed, and a fold group, each over a
    // syntax error), while z.kimi keeps its own records; a read failure hides no name failure (z.kimi's encoding failure beside a name
    // not in NFC). Fail-before: each failing source was parsed (its syntax record, its path in Sources), and the encoding failure
    // returned before the names were checked.
    [Theory]
    [InlineData("é.kimi", false)]
    [InlineData("T<D800>.kimi", false)]
    [InlineData("A.kimi a.kimi", false)]
    [InlineData("é.kimi", true)]
    public void ASourceWhoseNameFailsIsNotConsumed(string files, bool encoding)
    {
        var project = this.WriteProject("App");
        var folder = Path.GetDirectoryName(project)!;
        var z = Path.Combine(folder, "z.kimi");
        var overlays = files.Replace("<D800>", "\uD800", StringComparison.Ordinal).Split(' ').ToDictionary(x => Path.Combine(folder, x), _ => encoding ? Valid : Broken);
        if (encoding)
        {
            File.WriteAllBytes(z, [0xff]);
        }
        else
        {
            overlays.Add(z, Broken);
        }

        var output = this.Run(project, inputs: new OverlayInputSource(overlays));
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), Assert.Single(output.Diagnostics, x => Location(output, x) != SourceIdentity.FromPath(z)).Code);
        Assert.Contains(output.Diagnostics, x => Location(output, x) == SourceIdentity.FromPath(z));
        Assert.Equal([SourceIdentity.FromPath(project), SourceIdentity.FromPath(z)], output.Sources.Select(static x => SourceIdentity.FromPath(x.Path)));
    }

    // SPEC 23.1.2, 23.2.2, IMPL 20.1 (DECISIONS R9-M27, R9-M33): in a graph (a Test-mode unit) the resolution keeps each source's read,
    // and the front end checks the module's names before it establishes any read, as outside a graph: a name not in NFC beside an
    // unreadable z.kimi gives both records, a name in NFC beside it z.kimi's read record alone, and an unreadable name that is not
    // well-formed only its name's record, which never echoes it. Fail-before: each row was one ProjectPreparationFailed_Kd at the
    // project file, the read's note naming its path (U+D800 included), and no name was checked.
    [Theory]
    [InlineData("e\u0301.kimi", "z.kimi", "'e\u0301.kimi' is not in Unicode Normalization Form C", true)]
    [InlineData("e.kimi", "z.kimi", null, true)]
    [InlineData("", "T<D800>.kimi", "source 1 in logical declaration order is not well-formed UTF-16", false)]
    public void AGraphChecksNamesBeforeItEstablishesItsReads(string readable, string unreadable, string? note, bool readRecord)
    {
        var project = this.WriteProject("App");
        var folder = Path.GetDirectoryName(project)!;
        var failing = Path.Combine(folder, unreadable.Replace("<D800>", "\uD800", StringComparison.Ordinal));
        var overlays = new Dictionary<string, string> { [failing] = Unreadable };
        if (readable.Length != 0)
        {
            overlays.Add(Path.Combine(folder, readable), Valid);
        }

        var output = this.Run(project, CheckMode.Test, inputs: new OverlayInputSource(overlays));
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var names = output.Diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.ProjectPreparationFailed_Kd)).ToArray();
        var reads = output.Diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.SourceReadFailed_Kd)).ToArray();
        Assert.Equal(names.Length + reads.Length, output.Diagnostics.Length);
        Assert.Equal(note is null ? 0 : 1, names.Length);
        Assert.All(names, x => Assert.Contains(note!, x.Note, StringComparison.Ordinal));
        Assert.All(output.Diagnostics, static x => Assert.False(x.Note!.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF')));
        Assert.Equal(readRecord ? 1 : 0, reads.Length);
        Assert.All(reads, x => Assert.Equal(SourceIdentity.FromPath(failing), Location(output, x)));
    }

    // SPEC 23.1.1, DIAGNOSTICS rule 3 and §4.1 (PLAN G1748): an implicit unit's own record about its whole input is at its input, the .kimi,
    // as its load's records and its fault are (DECISIONS R9-M30): its target (IMPL 20.2.1), its language version (IMPL 20.2.2), the
    // Unsupported test target (SPEC 22 ¶1) and its name (IMPL 20.1; the failing source is the input, which its unit names: DECISIONS
    // R9-M27's amendment). The project file's twins stay at the project file (TextOnlyPreparationFailuresBecomeBlockedDiagnostics,
    // ASourceWhoseNameFailsIsNotConsumed). Fail-before: each record had no source, and Sources was empty.
    [Theory]
    [InlineData("main.kimi", "unknown-none-elf", CheckMode.Product, null, nameof(DiagnosticCode.UnsupportedTarget_Kd))]
    [InlineData("main.kimi", "x86_64-pc-windows-msvc", CheckMode.Product, "9.9.9", nameof(DiagnosticCode.UnsupportedLanguageVersion_Kd))]
    [InlineData("main.kimi", "x86_64-unknown-linux-gnu", CheckMode.Test, null, nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("é.kimi", "x86_64-pc-windows-msvc", CheckMode.Product, null, nameof(DiagnosticCode.ProjectPreparationFailed_Kd))]
    public void AnImplicitUnitsOwnRecordIsAtItsInput(string file, string target, CheckMode mode, string? languageVersion, string code)
    {
        var input = this.PathOf(file);
        var inputs = new OverlayInputSource(new() { [input] = Valid });
        Assert.Null(Project.Load(Kimigayo.CreateSilent(), null, input, inputs, target, out var project));
        Assert.NotNull(project);
        project.SolutionLanguageVersion = languageVersion;
        var output = CheckService.Run(project, target, mode, false, inputs, TestContext.Current.CancellationToken);

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var record = Assert.Single(output.Diagnostics);
        Assert.Equal(code, record.Code);
        Assert.Equal(SourceIdentity.FromPath(input), Location(output, record));
        Assert.Equal([SourceIdentity.FromPath(input)], output.Sources.Select(static x => SourceIdentity.FromPath(x.Path)));
    }

    // SPEC 23.2.2: a check in its caller's context leaves there the compilation that an accepted unit is generated from.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void ACallersContextHoldsTheAcceptedCompilation(CheckMode mode)
    {
        var input = this.PathOf("main.kimi");
        var inputs = new OverlayInputSource(new() { [input] = "#Test\nfunc works() => $expect(true)\n" });
        Assert.Null(Project.Load(Kimigayo.CreateSilent(), null, input, inputs, TargetProfile.Windows.Target, out var project));
        var context = new CheckContext(inputs);
        var output = CheckService.Run(project!, TargetProfile.Windows.Target, mode, false, context, TestContext.Current.CancellationToken);
        Assert.Equal((CheckOutcome.Completed, mode == CheckMode.Test), (output.Outcome, output.Accepted));
        Assert.Equal(mode == CheckMode.Test ? 1 : 0, context.Compilation!.Tests.Cases.Count);
        Assert.Equal(output.Accepted, context.Compilation.Generate(TextWriter.Null));
    }

    // SPEC 23.1.2, 11.6 (DECISIONS G52-1; G812 ruling 174): a Property whose header query failed (its Type names it) still binds its accessor
    // bodies outside its frame, so a getter's own record is reported beside the cycle's and no later phase meets an unbound body.
    [Theory]
    [InlineData("group G\n    let n: [G.n of u8] = [0]\n        get()\n            return storage\n", false)]
    [InlineData("group G\n    let n: [G.n of u8] = [0]\n        get()\n            return nosuch\n", true)]
    public void APropertyInACycleKeepsItsAccessorBodiesBound(string source, bool getterRecord)
    {
        var output = this.Run(this.WriteProject("Cycle", ("main.kimi", source)));
        Assert.Contains(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.CyclicBinding_Kd));
        Assert.DoesNotContain(output.Diagnostics, static x => x.Category == DiagnosticCategory.Internal);
        Assert.Equal(getterRecord, output.Diagnostics.Any(static x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd)));
    }

    // SPEC 23.1.2, IMPL 20.1: TestSources entries are compared as resolved paths, and each duplicate is its own record, in a product and
    // a test check alike.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void EachDuplicateTestSourceIsReported(CheckMode mode)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "TestSources={\"tests/../a.kimi\" \"a.kimi\" \"b.kimi\" \"b.kimi\"}");
        var output = this.Run(project, mode);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.All(output.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), x.Code));
        Assert.Equal(
            ["Duplicate resolved TestSources path: a.kimi", "Duplicate resolved TestSources path: b.kimi"], output.Diagnostics.Select(static x => x.Note));
    }

    // SPEC 23.1.2, 23.2.2: each test setting and the test identity are independent records blocking test preparation; the product
    // check, which reads none of them, is accepted. Environment names that differ only in case are one of them: the load compares names
    // ordinally, as every map's, and keeps both (PLAN G1716; fail-before on Windows: the load's "Duplicate test environment name: x").
    // A negative budget's note names its rule alone (PLAN G1731: Environment's kind is the load's).
    [Fact]
    public void EachTestSettingFailureIsReported()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "TestProjectId=\" \" Test={Timeout=\"0s\" DiagnosticCount=-1 Environment={TMP=\"x\" X=\"a\" x=\"b\"}}");
        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.All(output.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), x.Code));
        Assert.Equal(5, output.Diagnostics.Length);
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("Test durations", StringComparison.Ordinal));
        Assert.Single(output.Diagnostics, static x => x.Note == "Test retention budgets must be nonnegative.");
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("environment name: TMP", StringComparison.Ordinal));
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("environment name: x", StringComparison.Ordinal));
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("TestProjectId", StringComparison.Ordinal));
        Assert.True(this.Run(project).Accepted);
    }

    // SPEC 23.1.2: each independent failure of the dependency graph is its own record, in a product and a test check alike.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void EachIndependentDependencyFailureIsReported(CheckMode mode)
    {
        var dependencies = "A={PackageId=\"a\" PackageVersion=\"1\" Project=\"../A/A.kimiproj\"} " +
            "B={PackageId=\"b\" PackageVersion=\"1\" Project=\"../B/B.kimiproj\"}";
        var project = this.WriteProject("App", ("main.kimi", Valid), dependencies: dependencies);
        var output = this.Run(project, mode);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(2, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), x.Code));
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("A.kimiproj", StringComparison.Ordinal));
        Assert.Single(output.Diagnostics, static x => x.Note!.Contains("B.kimiproj", StringComparison.Ordinal));
    }

    // SPEC 23.1.2: the root's language version (IMPL 20.2.2), target (IMPL 20.2.1) and settings (SPEC 19.2.1) read neither the graph nor
    // the lock, so each is reported beside a dependency that fails to load (IMPL 20.1: a glob TestSources entry; rows P1-P3) or beside a
    // missing lock over a resolved graph (IMPL 20.5; row L1), in a product and a test check; the check is Blocked (SPEC 23.2.2). A test
    // check of an unsupported target is refused at its target selection, so P2 is a product row.
    [Theory]
    [InlineData("LangVersion=\"9.9.9\"", "", nameof(DiagnosticCode.UnsupportedLanguageVersion_Kd), true, CheckMode.Product)]
    [InlineData("LangVersion=\"9.9.9\"", "", nameof(DiagnosticCode.UnsupportedLanguageVersion_Kd), true, CheckMode.Test)]
    [InlineData("Targets={\"unknown-none-elf\"}", "unknown-none-elf", nameof(DiagnosticCode.UnsupportedTarget_Kd), true, CheckMode.Product)]
    [InlineData("CompileTimeSettings={os={Bool=true}}", "", nameof(DiagnosticCode.InvalidCompileTimeSetting_Kd), true, CheckMode.Product)]
    [InlineData("CompileTimeSettings={os={Bool=true}}", "", nameof(DiagnosticCode.InvalidCompileTimeSetting_Kd), true, CheckMode.Test)]
    [InlineData("LangVersion=\"9.9.9\"", "", nameof(DiagnosticCode.UnsupportedLanguageVersion_Kd), false, CheckMode.Product)]
    [InlineData("LangVersion=\"9.9.9\"", "", nameof(DiagnosticCode.UnsupportedLanguageVersion_Kd), false, CheckMode.Test)]
    public void TheRootIsCheckedWhateverTheGraph(string settings, string target, string code, bool leafFails, CheckMode mode)
    {
        var project = this.WriteLeafUser(settings, leafFails);
        var output = this.Run(project, mode, target);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(2, output.Diagnostics.Length);
        Assert.Single(output.Diagnostics, x => x.Code == code);
        var graph = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ProjectPreparationFailed_Kd));
        Assert.Contains(leafFails ? "Leaf.kimiproj" : "Dependency lock is missing", graph.Note, StringComparison.Ordinal);
    }

    // SPEC 23.1.2: artifact production's target restriction reads the configured targets, the graph's resolution and the root's target
    // read their own inputs, so a build reports all three (row P2 of a build; the restriction a target without a row, the location-only
    // Unsupported_Kd, the Tatara plan's B7b8); no phase runs (SPEC 23.2.2).
    [Fact]
    public async Task ArtifactProductionReportsTheTargetsOwnRecords()
    {
        var path = this.WriteLeafUser("Targets={\"unknown-none-elf\"}", true);
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), path, out var project));
        Assert.False(await project.Generate(TestContext.Current.CancellationToken));
        Assert.Contains(nameof(DiagnosticCode.Unsupported_Kd), console.Output, StringComparison.Ordinal);
        Assert.Contains(nameof(DiagnosticCode.UnsupportedTarget_Kd), console.Output, StringComparison.Ordinal);
        Assert.Contains("Leaf.kimiproj", console.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), console.Output, StringComparison.Ordinal);
    }

    // The Tatara plan's B7b8 (IMPL 20.3, SPEC 22 ¶1; design rows 1 and 3): artifact production takes the one selected target with a row.
    // linux-x64's pair is published under bin\x86_64-unknown-linux-musl\ (row 1's emit half); a target without a row is the location-only
    // Unsupported_Kd at the project (row 3, D-1167 N6); several configured targets without --Target are the selection's record (PLAN
    // G1364); the check of each --Target accepts it. Fail-before: each is the gate's "Artifact production currently requires exactly one
    // configured Windows x64 target."; G1364's: several were "Artifact production requires one selected target; select one with --Target.".
    [Theory]
    [InlineData("\"x86_64-unknown-linux-musl\"", "", "", null)]
    [InlineData("\"x86_64-unknown-linux-gnu\"", "", nameof(DiagnosticCode.Unsupported_Kd), null)]
    [InlineData("\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"", "", nameof(DiagnosticCode.ProjectPreparationFailed_Kd), "One of the configured targets must be selected.")]
    public async Task ArtifactProductionTakesOneSelectedTargetWithARow(string targets, string check, string code, string? note)
    {
        var folder = this.PathOf("Hello");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Hello.kimiproj");
        File.WriteAllText(path, $"OutputKind=\"Application\" Targets={{{targets}}}");
        File.WriteAllText(Path.Combine(folder, "Hello.kimi"), LinuxPair.Program("Hello", "Hello.kimi"));
        foreach (var target in targets.Split(", ").Select(static x => x.Trim('"')))
        {
            // The check's errors as their code, source and span start.
            var output = this.Run(path, CheckMode.Product, target);
            var errors = output.Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error);
            Assert.Equal(check, string.Join(" | ", errors.Select(x => $"{x.Code} {Path.GetFileName(output.Sources[x.Source].Path)} {x.Span?.Start}")));
            Assert.Equal(check.Length == 0, output.Accepted);
        }

        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), path, out var project));
        Assert.Equal(code.Length == 0, await project.Generate(TestContext.Current.CancellationToken));
        var bin = Path.Combine(folder, "bin");
        if (code.Length == 0)
        {
            Assert.Equal("x86_64-unknown-linux-musl", Path.GetFileName(Assert.Single(Directory.GetDirectories(bin))));
            Assert.True(File.Exists(Path.Combine(bin, "x86_64-unknown-linux-musl", "Hello.ll")));
            Assert.True(File.Exists(Path.Combine(bin, "x86_64-unknown-linux-musl", "Hello.link.json")));
            return;
        }

        // The record at the project file, with its note or with none (the location-only form; C-575 N6).
        Assert.Contains($" : {code}\n --> Hello.kimiproj\n\n" + (note is null ? string.Empty : $"Note: {note}\n\n"), console.Output, StringComparison.Ordinal);
        Assert.Equal(note is not null, console.Output.Contains("Note: ", StringComparison.Ordinal));
        Assert.DoesNotContain("Artifact production currently requires", console.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(bin));
    }

    // The Tatara plan's B9g (SPEC 22 ¶1, IMPL 20.3.2; design §3.8, rows 1 and 3): x86_64-unknown-none is an artifact target. Kernel
    // (Hello.kimi and its platform, Board.kimi) publishes its pair under bin\x86_64-unknown-none\; Hello alone has no platform, so its
    // check and its generation record B9c1's located Unsupported_Kd at the startup form (SPEC 22.4.5) and publish nothing. Fail-before
    // (B9b's membership line, removed with TargetProfile.Staged as planned): each generation was the location-only Unsupported_Kd at the
    // project.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArtifactProductionPublishesTheFreestandingPair(bool platform)
    {
        var folder = this.PathOf("Kernel");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Kernel.kimiproj");
        File.WriteAllText(path, $"OutputKind=\"Application\" Targets={{\"{TargetProfile.None.Target}\"}}");
        File.WriteAllText(Path.Combine(folder, "Hello.kimi"), KernelSources.Hello);
        if (platform)
        {
            File.WriteAllText(Path.Combine(folder, "Board.kimi"), KernelSources.Board + KernelSources.BoardTerminate);
        }

        var output = this.Run(path, CheckMode.Product, TargetProfile.None.Target);
        var errors = output.Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(platform ? string.Empty : "Unsupported_Kd Hello.kimi 0", string.Join(" | ", errors.Select(x => $"{x.Code} {Path.GetFileName(output.Sources[x.Source].Path)} {x.Span?.Start}")));
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), path, out var project));
        Assert.Equal(platform, await project.Generate(TestContext.Current.CancellationToken));
        var bin = Path.Combine(folder, "bin");
        if (!platform)
        {
            Assert.Contains($" : {nameof(DiagnosticCode.Unsupported_Kd)}\n --> Hello.kimi:1:1", console.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("--> Kernel.kimiproj", console.Output, StringComparison.Ordinal);
            Assert.False(Directory.Exists(bin));
            return;
        }

        Assert.Equal(TargetProfile.None.Target, Path.GetFileName(Assert.Single(Directory.GetDirectories(bin))));
        Assert.True(File.Exists(Path.Combine(bin, TargetProfile.None.Target, "Kernel.ll")));
        Assert.True(File.Exists(Path.Combine(bin, TargetProfile.None.Target, "Kernel.link.json")));
    }

    // SPEC 23.1.2: preparation reports each configuration failure beside the TestSources comparison; a duplicate of an entry that breaks
    // the path syntax depends on that failure and is left out.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void PreparationReportsEachConfigurationFailure(CheckMode mode)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        Assert.True(
            Project.TryCreate(Kimigayo.CreateSilent(), null, project, TestInputs.Disk(), out var loaded, out var failures),
            string.Join(", ", failures));
        loaded.ProjectFile.Alias = [" "];
        loaded.ProjectFile.TestSources = ["*.kimi", "*.kimi"];
        var output = CheckService.Run(loaded, TargetProfile.Windows.Target, mode, false, TestInputs.Disk(), TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(
            ["Alias requires nonempty Container paths.", "TestSources requires explicit project-relative paths without globs."],
            output.Diagnostics.Select(static x => x.Note!).Order(StringComparer.Ordinal));
    }

    // SPEC 23.1.2, IMPL 20.1 (DECISIONS R5-M175): every module's names are checked, the root's and each dependency's, each failure naming
    // its module; names are compared only within one module, so a root Main.kimi beside a dependency's main.kimi is accepted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryModulesNamesAreCheckedWithinTheModule(bool invalid)
    {
        this.WriteLibrary("Lib", "lib", "func value() -> i32 => 2\n");
        const string dependency = "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}";
        var project = this.WriteProject("App", ("Main.kimi", Valid), dependencies: dependency);
        if (invalid)
        {
            File.WriteAllText(this.PathOf("App", "o\u0308.kimi"), "func app() -> i32 => 3\n");
            File.WriteAllText(this.PathOf("Lib", "e\u0301.kimi"), "func lib() -> i32 => 4\n");
        }

        var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken);
        var output = this.Run(project);
        if (!invalid)
        {
            Assert.Equal(CheckOutcome.Completed, output.Outcome);
            Assert.Empty(output.Diagnostics);
            return;
        }

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var notes = output.Diagnostics.Select(static x => x.Note!).ToArray();
        Assert.Equal(2, notes.Length);
        Assert.Single(notes, static x => x.Contains("o\u0308.kimi", StringComparison.Ordinal) && x.Contains("'App'", StringComparison.Ordinal));
        Assert.Single(notes, static x => x.Contains("e\u0301.kimi", StringComparison.Ordinal) && !x.Contains("'App'", StringComparison.Ordinal));
    }

    // SPEC 6.2.1, IMPL 20.1 (DECISIONS R5-M176): source names order as UTF-8 byte sequences over the whole name, `/` an ordinary byte
    // and a proper prefix first; UTF-16 order differs where a supplementary scalar meets U+E000–U+FFFF.
    [Theory]
    [InlineData("a.kimi", "b.kimi", -1)]
    [InlineData("a/b.kimi", "a-b.kimi", 1)]
    [InlineData("a.kimi", "a0.kimi", -1)]
    [InlineData("a", "a.kimi", -1)]
    [InlineData("\U0001F600.kimi", "\uFF21.kimi", 1)]
    [InlineData("\U0001F600.kimi", "\U0001F601.kimi", -1)]
    [InlineData("\U0001F600.kimi", "\U00020000.kimi", -1)]
    public void SourceNamesOrderAsUtf8Bytes(string first, string second, int order)
    {
        Assert.Equal(order, Math.Sign(UnicodeNameHelper.ScalarOrder.Compare(first, second)));
        Assert.Equal(-order, Math.Sign(UnicodeNameHelper.ScalarOrder.Compare(second, first)));
        Assert.Equal(order, Math.Sign(Encoding.UTF8.GetBytes(first).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(second))));
    }

    // IMPL 20.1 (DECISIONS R5-M176): a lone surrogate (a name not in NFC) orders by its code unit, so the order stays total and
    // deterministic: above U+E000, a high one before its own pair (a proper prefix), a low one after.
    [Fact]
    public void LoneSurrogatesOrderByTheirCodeUnits()
    {
        string[] names = ["\uDC00", "\U00010000", "\uE000", "\uD800"];
        Assert.Equal(["\uE000", "\uD800", "\U00010000", "\uDC00"], names.Order(UnicodeNameHelper.ScalarOrder));
    }

    // SPEC 6.2.1 (DECISIONS R5-M176): a module's sources are parsed in logical declaration order, whatever the read order: a TestSources
    // entry and an in-memory source between product sources, and a supplementary scalar after U+FF21, which UTF-16 orders first.
    [Fact]
    public void SourcesAreParsedInLogicalDeclarationOrder()
    {
        var project = this.WriteProject("App", ("c.kimi", "func c() -> i32 => 3\n"), settings: "TestSources={\"b.kimi\"}");
        File.WriteAllText(this.PathOf("App", "a.kimi"), "func a() -> i32 => 1\n");
        File.WriteAllText(this.PathOf("App", "b.kimi"), "#Test\nfunc check()\n    $expect(true)\n");
        File.WriteAllText(this.PathOf("App", "\U0001F600.kimi"), "func smile() -> i32 => 4\n");
        File.WriteAllText(this.PathOf("App", "\uFF21.kimi"), "func wide() -> i32 => 5\n");
        Assert.True(TestInputs.TryCreate(Kimigayo.CreateSilent(), project, out var loaded));
        loaded.AddSource(this.PathOf("App", "a0.kimi"), "func a0() -> i32 => 0\n");
        var module = Assert.IsType<Compilation>(loaded.PrepareTests(TestContext.Current.CancellationToken)).Kotonoha;
        Assert.Equal(["a.kimi", "a0.kimi", "b.kimi", "c.kimi", "\uFF21.kimi", "\U0001F600.kimi"], module.SourceDocuments.Select(module.LogicalName));
    }

    // IMPL 20.2 and 20.3 (PLAN G1605): a project's settings are its file's, loaded once with the project, and the unit a command prepares
    // reads that one configuration: dependency resolution takes it as the graph's root, so the test unit's compilation holds the project's
    // own ProjectFile. Fail-before: BuildTarget passed the settings' serialization to the resolver, which loaded it again, and compiled a
    // second Project over that copy, so the instances differ.
    [Fact]
    public void APreparedUnitReadsItsProjectsLoadedConfiguration()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        Assert.True(TestInputs.TryCreate(Kimigayo.CreateSilent(), project, out var loaded));
        var compilation = Assert.IsType<Compilation>(loaded.PrepareTests(TestContext.Current.CancellationToken));
        Assert.Same(loaded.ProjectFile, compilation.Project.ProjectFile);
    }

    // IMPL 20.1 (DECISIONS R5-M175): a name used twice in one module (an in-memory source beside the listed one) is the same failure.
    [Fact]
    public void ATwinSourceNameIsAPreparationFailure()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        Assert.True(
            Project.TryCreate(Kimigayo.CreateSilent(), null, project, TestInputs.Disk(), out var loaded, out var failures),
            string.Join(", ", failures));
        loaded.AddSource(Path.Combine(Path.GetDirectoryName(project)!, "main.kimi"), "func twin() -> i32 => 2\n");
        var output = CheckService.Run(loaded, TargetProfile.Windows.Target, CheckMode.Product, false, TestInputs.Disk(), TestContext.Current.CancellationToken);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), Assert.Single(output.Diagnostics).Code);
    }

    // SPEC 23.2.2: an invalid test configuration is not established, so test preparation is Blocked before the front end.
    [Fact]
    public void AnInvalidTestProjectIdBlocksTestPreparation()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "TestProjectId=\" \"");
        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), failure.Code);
        Assert.Contains("TestProjectId", failure.Note, StringComparison.Ordinal);
    }

    // IMPL 20.6.2 (DECISIONS R9-M27): the project identity is TestProjectId's text as given, so a well-formed noncharacter (U+FFFE,
    // which the host's normalization refuses) is an identity like any other. Fail-before: TryProjectIdOf normalized it with the host's
    // data, which threw, and test preparation faulted (CheckFaulted_Kd).
    [Fact]
    public void ATestProjectIdIsTakenAsGiven()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "TestProjectId=\"A\uFFFE\"");
        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Completed, output.Outcome);
        Assert.True(output.Accepted);
        Assert.Empty(output.Diagnostics);
    }

    [Fact]
    public async Task EarlierSyntaxErrorsSurviveALaterEncodingFailure()
    {
        var project = this.WriteProject("App", ("a.kimi", Broken));
        File.WriteAllBytes(this.PathOf("App", "b.kimi"), [0x66, 0xff, 0x0a]);
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), project, out var loaded));
        Assert.False(await loaded.Check(TestContext.Current.CancellationToken));

        var output = this.Run(project);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var encoding = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidSourceEncoding_Kd));
        Assert.Equal(SourceIdentity.FromPath(this.PathOf("App", "b.kimi")), Location(output, encoding));
        Assert.Null(encoding.Span);
        var syntax = output.Diagnostics.First(x => Location(output, x) == SourceIdentity.FromPath(this.PathOf("App", "a.kimi")));
        Assert.Contains(syntax.Code, console.Output);
        Assert.True(console.Output.IndexOf(syntax.Code, StringComparison.Ordinal) < console.Output.IndexOf(encoding.Code, StringComparison.Ordinal));
    }

    [Fact]
    public void UnreadableSourceIsBlockedUntilItCanBeRead()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        CheckOutput output;
        using (new FileStream(this.PathOf("App", "main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            output = this.Run(project);
        }

        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.SourceReadFailed_Kd));
        Assert.Equal(SourceIdentity.FromPath(this.PathOf("App", "main.kimi")), Location(output, failure));
        Assert.True(this.Run(project).Accepted);
    }

    // SPEC 23.1.2, 23.2.2: each failed read is its own record at its input, in a product check and in a graph (a Test-mode unit, whose
    // resolution reads the sources; DECISIONS R9-M33). Fail-before: the Test row was one ProjectPreparationFailed_Kd at the project
    // file, the first read's note.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void EveryFailedSourceReadIsExplainedAtItsOwnInput(CheckMode mode)
    {
        var project = this.WriteProject("ReadFailures", ("a.kimi", Valid));
        var first = this.PathOf("ReadFailures", "a.kimi");
        var second = this.PathOf("ReadFailures", "b.kimi");
        File.WriteAllText(second, "func two() -> i32 => 2\n");
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var output = this.Run(project, mode);
            Assert.Equal(CheckOutcome.Blocked, output.Outcome);
            Assert.False(output.Accepted);
            Assert.Equal([first, second], output.Diagnostics.Select(x => output.Sources[x.Source].Path));
            Assert.All(output.Diagnostics, static x =>
            {
                Assert.Equal(nameof(DiagnosticCode.SourceReadFailed_Kd), x.Code);
                Assert.Equal(DiagnosticCategory.Input, x.Category);
                Assert.Null(x.Span);
                Assert.NotEmpty(x.Note!);
            });
        }

        Assert.True(this.Run(project, mode).Accepted);
    }

    // SPEC 23.2.1, 23.2.2, DIAGNOSTICS rule 9 (DECISIONS R9-M12, R9-M33; PLAN G1746): a source read the front end establishes keeps
    // only an I/O or access failure as its input's failure, in a product check and in a graph (a Test-mode unit, whose resolution
    // reads the sources); any other exception is the caller's broken contract, the check's fault at the project file. Fail-before:
    // the Test row was Blocked, one SourceReadFailed_Kd at main.kimi.
    [Theory]
    [InlineData(CheckMode.Product)]
    [InlineData(CheckMode.Test)]
    public void AnySourceReadExceptionButIOOrAccessIsTheChecksFault(CheckMode mode)
    {
        var project = this.WriteProject("ReadFault", ("main.kimi", Valid));
        var main = this.PathOf("ReadFault", "main.kimi");
        var output = this.Run(project, mode, inputs: new UnitInputs(TestInputs.Failing(main, new ArgumentException("bad"))));

        Assert.Equal(CheckOutcome.Faulted, output.Outcome);
        var fault = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), fault.Code);
        Assert.Equal("System.ArgumentException: bad", fault.Note);
        Assert.Equal(SourceIdentity.FromPath(project), Location(output, fault));
    }

    // SPEC 23.1.2, 23.2.2 (DECISIONS R9-M33): a dependency's unreadable source leaves the graph resolved under a lock written while it
    // was readable, and the check reports it at its own path beside the root's records (main.kimi's syntax error). Fail-before: one
    // ProjectPreparationFailed_Kd at App.kimiproj, the read's note, and no syntax record.
    [Fact]
    public void ADependencysUnreadableSourceIsReportedAtItsPath()
    {
        this.WriteLibrary("Leaf", "leaf", Valid);
        var project = this.WriteProject("App", ("main.kimi", Broken), dependencies: "Leaf={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../Leaf/Leaf.kimiproj\"}");
        DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        var leaf = this.PathOf("Leaf", "main.kimi");
        var output = this.Run(project, inputs: new UnitInputs(TestInputs.Failing(leaf, new IOException($"The process cannot access the file '{leaf}'."))));
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var read = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.SourceReadFailed_Kd));
        Assert.Equal(SourceIdentity.FromPath(leaf), Location(output, read));
        Assert.Contains(output.Diagnostics, x => x.Category == DiagnosticCategory.Language && Location(output, x) == SourceIdentity.FromPath(this.PathOf("App", "main.kimi")));
        Assert.DoesNotContain(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.ProjectPreparationFailed_Kd));
    }

    [Fact]
    public async Task EncodingFailuresPreserveEveryConsumedInputsOwnExplanation()
    {
        var project = this.WriteProject("EncodingFailures", ("a.kimi", Valid));
        File.WriteAllBytes(this.PathOf("EncodingFailures", "a.kimi"), [0xff]);
        File.WriteAllText(this.PathOf("EncodingFailures", "b.kimi"), Broken);
        File.WriteAllBytes(this.PathOf("EncodingFailures", "c.kimi"), [0xfe]);
        var output = this.Run(project);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(["a.kimi", "c.kimi"], output.Diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.InvalidSourceEncoding_Kd)).Select(x => Path.GetFileName(output.Sources[x.Source].Path)));
        Assert.Contains(output.Diagnostics, x => Path.GetFileName(output.Sources[x.Source].Path) == "b.kimi" && x.Category == DiagnosticCategory.Language);
        Assert.DoesNotContain(output.Diagnostics, static x => x.Code is nameof(DiagnosticCode.CheckFaulted_Kd) or nameof(DiagnosticCode.ProjectPreparationFailed_Kd));
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), project, out var loaded));
        Assert.False(await loaded.Check(TestContext.Current.CancellationToken));
        Assert.Equal(2, console.Output.Split(nameof(DiagnosticCode.InvalidSourceEncoding_Kd), StringSplitOptions.None).Length - 1);
        Assert.Contains("a.kimi", console.Output, StringComparison.Ordinal);
        Assert.Contains("b.kimi", console.Output, StringComparison.Ordinal);
        Assert.Contains("c.kimi", console.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestSourceFailuresAreBlockedInputProblems(bool encoding)
    {
        var project = this.WriteProject("TestInput", ("main.kimi", Valid), settings: "TestSources={\"tests/one.kimi\"}");
        Directory.CreateDirectory(this.PathOf("TestInput", "tests"));
        var path = this.PathOf("TestInput", "tests", "one.kimi");
        if (encoding)
        {
            File.WriteAllBytes(path, [0xff]);
        }

        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        Assert.False(output.Accepted);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Equal(encoding ? nameof(DiagnosticCode.InvalidSourceEncoding_Kd) : nameof(DiagnosticCode.SourceReadFailed_Kd), failure.Code);
        Assert.Equal(DiagnosticCategory.Input, failure.Category);
        Assert.Equal(path, output.Sources[failure.Source].Path);
        Assert.Null(failure.Span);
        var identity = SourceIdentity.FromPath(path);
        var sent = Assert.Single(DiagnosticPlacement.Place(output, [], SourceIdentity.FromPath(project))[identity]);
        Assert.Equal(failure.Code, sent.Code);
        Assert.Equal(default, sent.Range);
        Assert.Contains(failure.Message, sent.Message, StringComparison.Ordinal);
        File.WriteAllText(path, "#Test\nfunc check()\n    $expect(true)\n");
        Assert.True(this.Run(project, CheckMode.Test).Accepted);
    }

    // SPEC 23.2.2, 23.4 (DECISIONS R9-M12, PLAN G1717): a failed product input does not swallow a later test read's pending input or the
    // check's cancellation, which propagate; any other OperationCanceledException there is the check's fault, a Faulted check with one
    // CheckFaulted_Kd at the project file. The cancelled row's token is cancelled at the read itself (a token cancelled earlier ends the
    // check at its first token read, before any source). Fail-before: "not cancelled" propagated by its type, which the row expected as
    // its cancelled row until G1717.
    [Theory]
    [InlineData("pending")]
    [InlineData("cancelled")]
    [InlineData("not cancelled")]
    public void ATestReadPassesOnlyAPendingInputOrTheChecksCancellation(string failure)
    {
        var project = this.WriteProject("PendingTest", ("main.kimi", Valid), settings: "TestSources={\"pending.kimi\"}");
        File.WriteAllBytes(this.PathOf("PendingTest", "main.kimi"), [0xff]);
        var path = this.PathOf("PendingTest", "pending.kimi");
        using var cancellation = new CancellationTokenSource();
        Exception exception = failure == "pending" ? new PendingInputException(path) : new OperationCanceledException();
        CheckInputSource inputs = failure == "cancelled" ? new CancellingInputSource(path, cancellation) : new UnitInputs(TestInputs.Failing(path, exception));
        Assert.True(Project.TryCreate(Kimigayo.CreateSilent(), null, project, inputs, out var loaded, out _));
        CheckOutput? output = null;
        var thrown = Record.Exception(() => output = CheckService.Run(loaded, TargetProfile.Windows.Target, CheckMode.Test, false, inputs, cancellation.Token));
        if (failure == "pending")
        {
            Assert.Same(exception, thrown);
            return;
        }

        if (failure == "cancelled")
        {
            Assert.Equal(cancellation.Token, Assert.IsType<OperationCanceledException>(thrown).CancellationToken);
            return;
        }

        Assert.Null(thrown);
        Assert.Equal(CheckOutcome.Faulted, output!.Outcome);
        var fault = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), fault.Code);
        Assert.Equal("System.OperationCanceledException: " + exception.Message, fault.Note);
        Assert.Equal(SourceIdentity.FromPath(project), Location(output, fault));
    }

    [Fact]
    public async Task ConflictingDependencyInputsUnderALockReportTheCommandMessage()
    {
        this.WriteLibrary("LeafA", "leaf", "func a() -> i32 => 1\n");
        this.WriteLibrary("LeafB", "leaf", "func b() -> i32 => 2\n");
        var project = this.WriteProject(
            "App",
            ("main.kimi", Valid),
            dependencies: "A={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../LeafA/LeafA.kimiproj\"} B={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../LeafB/LeafB.kimiproj\"}");
        DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), project, out var loaded));
        Assert.False(await loaded.Check(TestContext.Current.CancellationToken));

        var output = this.Run(project);
        Assert.Equal(CheckOutcome.Blocked, output.Outcome);
        var failure = Assert.Single(output.Diagnostics);
        Assert.Contains("Conflicting inputs for leaf@1", failure.Note);
        Assert.Contains("Conflicting inputs for leaf@1", console.Output);
    }

    [Fact]
    public void OverlaysReplaceDiskContentAndExistence()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var main = this.PathOf("App", "main.kimi");
        var added = this.PathOf("App", "added.kimi");
        var inputs = new OverlayInputSource(new() { [main] = Broken, [added] = "func two() -> i32 => 2\n" });
        var output = this.Run(project, inputs: inputs);

        Assert.Contains(output.Diagnostics, x => Location(output, x) == SourceIdentity.FromPath(main) && x.Severity == DiagnosticSeverity.Error);
        Assert.Contains(added, inputs.Listed);
        Assert.True(this.Run(project).Accepted);
    }

    [Fact]
    public void UnencodableOverlayTextIsAnEncodingDiagnostic()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var main = this.PathOf("App", "main.kimi");
        var output = this.Run(project, inputs: new OverlayInputSource(new() { [main] = "// \ud800\n" + Valid }));

        Assert.False(output.Accepted);
        var encoding = Assert.Single(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidSourceEncoding_Kd));
        Assert.Equal(SourceIdentity.FromPath(main), Location(output, encoding));
        Assert.NotNull(encoding.Span);
    }

    // SPEC 2.1: one leading U+FEFF is not part of the source text. An open text that begins with one, in a file without a byte order mark, is the
    // file with the mark: the same records at the same spans; a second one belongs to the text, which refuses it.
    [Theory]
    [InlineData(1, Valid, null)]
    [InlineData(1, "func one() -> i32 => true\n", nameof(DiagnosticCode.TypeMismatch_Kd))]
    [InlineData(2, Valid, nameof(DiagnosticCode.InvalidCharacter_Kd))]
    public void ALeadingMarkOfAnOpenTextIsTheFilesMark(int marks, string text, string? code)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid));
        var main = this.PathOf("App", "main.kimi");
        text = new string('\uFEFF', marks) + text;
        var open = this.Run(project, inputs: new OverlayInputSource(new() { [main] = text }));
        File.WriteAllText(main, text, new UTF8Encoding(false));
        Assert.Equal(this.Run(project).Diagnostics, open.Diagnostics);
        Assert.Equal(code is null, open.Accepted);
        Assert.Equal(code, open.Diagnostics.FirstOrDefault()?.Code);
    }

    // IMPL 21.3.2, SPEC 23.2.2 (G144x U3, design-u3 §5): a Compilation resting on a cut Condition's selection is Completed and
    // rejected by the cut's record alone; its TestPresence is Unknown (a syntax Error, no marker), and hover over its unbound syntax,
    // inside a function body, faults nothing. Fail-before: dev also published UnresolvedBinding_Kd at `missing`.
    [Fact]
    public void ACheckRestingOnASelectionIsCompletedWithItsCutAlone()
    {
        var source = $"#if {CompilationEntryTest.Ors(3000)}\nfunc f() -> i32 => missing\n\npublic func main() => ()\n";
        var output = this.Run(this.WriteProject("App", ("main.kimi", source)), collectHover: true);

        Assert.Equal((CheckOutcome.Completed, false, TestPresence.Unknown, (string?)null), (output.Outcome, output.Accepted, output.Presence, output.HoverFault));
        Assert.Equal(nameof(DiagnosticCode.NestingLimit_Kd), Assert.Single(output.Diagnostics, static x => x.Severity == DiagnosticSeverity.Error).Code);
    }

    [Theory]
    [InlineData(Valid, TestPresence.No)]
    [InlineData("#Test\nfunc check()\n    $expect(true)\n", TestPresence.Yes)]
    [InlineData("#Test\nfunc check()\n    Missing.call()\n", TestPresence.Yes)]
    [InlineData(Broken, TestPresence.Unknown)]
    public void ProductChecksReportTestPresence(string source, TestPresence presence)
    {
        var project = this.WriteProject("App", ("main.kimi", source));
        Assert.Equal(presence, this.Run(project).Presence);
    }

    // SPEC 23.4: a server checks the tests of a project with TestSources, and where the Product's check found a #Test or could not tell.
    [Theory]
    [InlineData(false, TestPresence.No, false)]
    [InlineData(false, TestPresence.Yes, true)]
    [InlineData(false, TestPresence.Unknown, true)]
    [InlineData(true, TestPresence.No, true)]
    public void TestsAreCheckedWhereTheyMayBe(bool testSources, TestPresence presence, bool tests)
        => Assert.Equal(tests, CheckService.ChecksTests(testSources, presence));

    // SPEC 23.4: a check that names no target takes the project's only one, whatever it is, else the host's among several, else none.
    [Fact]
    public void TheDefaultTargetIsTheOnlyOneOrTheHosts()
    {
        const string other = "unknown-none-elf";
        var host = TargetProfile.Host?.Target;
        Assert.Null(new ProjectFile().DefaultTarget());
        Assert.Equal(other, new ProjectFile { Targets = [other] }.DefaultTarget());
        Assert.Null(new ProjectFile { Targets = [other, "x86_64-unknown-none"] }.DefaultTarget());
        Assert.Equal(host, new ProjectFile { Targets = [other, TargetProfile.Windows.Target, "x86_64-unknown-linux-musl"] }.DefaultTarget());
    }

    // SPEC 19.2.1, 23.2.1: a check says whether a Condition named its Debug setting, in excluded syntax too and in a dependency's source, so that
    // the unit with the other setting may be another program; of a check that parsed nothing it says nothing.
    [Theory]
    [InlineData("#if debug\n    func two() -> i32 => 2\n", Valid, false, true)]
    [InlineData("#if false\n    #if not release\n        func two() -> i32 => 2\n", Valid, false, true)]
    [InlineData(Valid, "#if release\n    func two() -> i32 => 2\n", false, true)]
    [InlineData("#if windows and pointerWidth == 64\n    func debug() -> i32 => 2\n", Valid, false, false)]
    [InlineData("#if debug\n    func two() -> i32 => 2\n", Valid, true, null)]
    public void ACheckSaysWhetherItNamesItsDebugSetting(string source, string library, bool blocked, bool? named)
    {
        this.WriteLibrary("Lib", "lib", library);
        var project = this.WriteProject("App", ("main.kimi", source), dependencies: "Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}");
        if (!blocked)
        {
            DependencyLock.Update(DependencyLock.PathForProject(project), DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        }

        var output = this.Run(project);
        Assert.Equal(blocked ? CheckOutcome.Blocked : CheckOutcome.Completed, output.Outcome);
        Assert.Equal(named, output.ReadsDebug);
    }

    [Fact]
    public void TestModeChecksTestSources()
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: "TestSources={\"tests/one.kimi\"}");
        Directory.CreateDirectory(this.PathOf("App", "tests"));
        File.WriteAllText(this.PathOf("App", "tests", "one.kimi"), "#Test\nfunc returnsOne()\n    $expect(true)\n");

        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Completed, output.Outcome);
        Assert.True(output.Accepted, string.Join("; ", output.Diagnostics.Select(x => $"{x.Source}{x.Span}: {x.Message}")));
    }

    // IMPL 20.6.1, SPEC 22 ¶1 (the Tatara plan's B7b8): the test target is one with a row in the target table; one without is the
    // location-only Unsupported_Kd at the project (no note), and a linux-x64 or x86_64-unknown-none test unit is checked (front end only;
    // whether this host runs it is the runner's rule). Fail-before: each is "Testing requires a configured Windows x64 target."; the
    // x86_64-unknown-none row's (the Tatara plan's B9g; B9b's membership line, removed with TargetProfile.Staged as planned) was the
    // location-only Unsupported_Kd at the project.
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", false)]
    [InlineData("x86_64-unknown-none", true)]
    [InlineData("x86_64-unknown-linux-musl", true)]
    public void TestModeRejectsAnUntestableTarget(string target, bool checkedUnit)
    {
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: $"Targets={{\"{target}\"}}");
        var output = this.Run(project, CheckMode.Test, target);

        (string Code, string? Note)[] records = checkedUnit ? [] : [(nameof(DiagnosticCode.Unsupported_Kd), null)];
        Assert.Equal(checkedUnit ? CheckOutcome.Completed : CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(records, output.Diagnostics.Select(static x => (x.Code, x.Note)));
    }

    // IMPL 20.2, 20.3 and 20.6.1, DIAGNOSTICS §6 (PLAN G1011, G1364): a unit's target is the project's one selection, in either mode: no
    // target configured, a --Target the project does not configure, or several without --Target is one ProjectPreparationFailed_Kd
    // record through the preparation's owner and leaves no target to prepare: Blocked in the check entry, and rendered by a command,
    // whose check or preparation fails without an exception; the sole target is the unit's. The product's none is
    // TextOnlyPreparationFailuresBecomeBlockedDiagnostics. Fail-before (G1364): several without --Target were each checked in Product
    // mode, accepted, and Test mode's note was "Select --Target when a test project has more than one configured target.".
    [Theory]
    [InlineData("Targets={}", "", CheckMode.Test, "At least one compilation target must be configured.")]
    [InlineData(Several, "", CheckMode.Product, "One of the configured targets must be selected.")]
    [InlineData(Several, "", CheckMode.Test, "One of the configured targets must be selected.")]
    [InlineData("", "x86_64-unknown-linux-gnu", CheckMode.Product, "The selected target is not configured in this project.")]
    [InlineData("", "x86_64-unknown-linux-gnu", CheckMode.Test, "The selected target is not configured in this project.")]
    [InlineData("", "", CheckMode.Product, null)]
    [InlineData("", "", CheckMode.Test, null)]
    public async Task EachTargetSelectionIsOneTargetOrOnePreparationRecord(string settings, string target, CheckMode mode, string? note)
    {
        var ct = TestContext.Current.CancellationToken;
        var project = this.WriteProject("App", ("main.kimi", Valid), settings: settings);
        Assert.True(Project.TryCreate(Kimigayo.CreateSilent(), null, project, TestInputs.Disk(), out var loaded, out _));
        var output = CheckService.Run(loaded, target, mode, false, TestInputs.Disk(), ct);
        (string Code, string? Note)[] records = note is null ? [] : [(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), note)];
        Assert.Equal(note is null ? CheckOutcome.Completed : CheckOutcome.Blocked, output.Outcome);
        Assert.Equal(records, output.Diagnostics.Select(static x => (x.Code, x.Note)));

        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), project, out var command));
        command.KimiOptions = new Kimi.Command.KimiOptions { Target = target };
        Assert.Equal(note is null, mode == CheckMode.Product ? await command.Check(ct) : command.PrepareTests(ct) is not null);
        Assert.Equal(note is not null, console.Output.Contains(nameof(DiagnosticCode.ProjectPreparationFailed_Kd), StringComparison.Ordinal));
        Assert.Contains(note ?? string.Empty, console.Output, StringComparison.Ordinal);
    }

    // IMPL 20.3 (PLAN G1364): a check takes the one selected target, never each configured one. An Application without a startup body
    // that configures two targets is the selection's record without --Target, and its one target's MissingStartupBody_Kd with it.
    // Fail-before: without --Target, each target was checked and MissingStartupBody_Kd was reported twice.
    [Theory]
    [InlineData("", 0)]
    [InlineData("x86_64-pc-windows-msvc", 1)]
    public async Task ACheckTakesTheOneSelectedTarget(string target, int startup)
    {
        var folder = this.PathOf("App");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "App.kimiproj");
        File.WriteAllText(path, $"OutputKind=\"Application\" {Several}");
        File.WriteAllText(Path.Combine(folder, "main.kimi"), "group Example\n");
        var console = new CapturingConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), path, out var project));
        project.KimiOptions = new Kimi.Command.KimiOptions { Target = target };
        Assert.False(await project.Check(TestContext.Current.CancellationToken));
        Assert.Equal(startup, console.Output.Split(nameof(DiagnosticCode.MissingStartupBody_Kd)).Length - 1);
        Assert.Equal(startup == 0, console.Output.Contains("One of the configured targets must be selected.", StringComparison.Ordinal));
    }

    // SPEC 23.4: a pending input is the state owner's decision; loading a project never turns it into a load failure.
    [Fact]
    public void APendingProjectFileReadIsNotALoadFailure()
    {
        var project = this.WriteProject("Pending", ("main.kimi", Valid));
        var exception = new PendingInputException(project);
        var thrown = Record.Exception(() => Project.TryCreate(Kimigayo.CreateSilent(), null, project, new UnitInputs(TestInputs.Failing(project, exception)), out _, out _));
        Assert.Same(exception, thrown);
    }

    // SPEC 23.4: the dependency lock's read catches only its own failures, so a pending lock read propagates out of the check unchanged.
    [Fact]
    public void APendingLockFileReadPropagatesOutOfTheCheck()
    {
        var project = this.WriteProject("PendingLock", ("main.kimi", Valid));
        var path = DependencyLock.PathForProject(project);
        var exception = new PendingInputException(path);
        var thrown = Record.Exception(() => this.Run(project, inputs: new UnitInputs(TestInputs.Failing(path, exception))));
        Assert.Same(exception, thrown);
    }

    // SPEC 23.2.2, DIAGNOSTICS rule 9 and §6 (PLAN G1014, G1011): an exception before the front end that no read classifies (the lock's
    // read classifies only its own failures) is the check's fault at the project file, its Note the exception's chain, whatever its type:
    // an InvalidDataException is no longer a Blocked preparation record, in either mode.
    [Theory]
    [InlineData(CheckMode.Product, false)]
    [InlineData(CheckMode.Product, true)]
    [InlineData(CheckMode.Test, true)]
    public void AnExceptionBeforeTheFrontEndIsTheChecksFault(CheckMode mode, bool invalidData)
    {
        var project = this.WriteProject("Lock", ("main.kimi", Valid));
        var inner = new FormatException("inner");
        Exception exception = invalidData ? new InvalidDataException("outer", inner) : new InvalidOperationException("outer", inner);
        var output = this.Run(project, mode, inputs: new UnitInputs(TestInputs.Failing(DependencyLock.PathForProject(project), exception)));

        Assert.Equal(CheckOutcome.Faulted, output.Outcome);
        var fault = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd), fault.Code);
        Assert.Equal($"{exception.GetType().FullName}: outer ---> System.FormatException: inner", fault.Note);
        Assert.Equal(SourceIdentity.FromPath(project), Location(output, fault));
    }

    // SPEC 23.2.3, DIAGNOSTICS rule 9 (PLAN G1010): the load classifies only its own reads, the project file's and its source listing's,
    // so a read failure is the unit's Blocked load with its reason, and any other exception there is the unit's fault at the project file.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ALoadIsBlockedByItsReadsAndFaultedByAnyOtherException(bool listing, bool internalFailure)
    {
        var project = SourceIdentity.FromPath(this.WriteProject("Load", ("main.kimi", Valid)));
        Exception exception = internalFailure ? new InvalidOperationException("outer", new FormatException("inner")) :
            listing ? new UnauthorizedAccessException("denied") : new IOException("held");
        var inputs = new UnitInputs(TestInputs.Failing(listing ? Path.GetDirectoryName(project.Value)! : project.Value, exception));
        var output = Project.Load(Kimigayo.CreateSilent(), null, project.Value, inputs, null, out var loaded);

        Assert.Null(loaded);
        Assert.Equal(internalFailure ? CheckOutcome.Faulted : CheckOutcome.Blocked, output?.Outcome);
        var record = Assert.Single(output!.Diagnostics);
        Assert.Equal(internalFailure ? nameof(DiagnosticCode.CheckFaulted_Kd) : nameof(DiagnosticCode.ProjectLoadFailed_Kd), record.Code);
        Assert.Equal(
            internalFailure ? "System.InvalidOperationException: outer ---> System.FormatException: inner" : $"The project '{project.Value}' could not be loaded: {exception.Message}",
            record.Note);
        Assert.Equal(project, Location(output, record));
    }

    // SPEC 23.2.1: the scan is syntactic, so a marker on a local function is found; test preparation then explains the invalid definition.
    [Fact]
    public void ATestMarkerOnALocalFunctionIsFoundAndThenRejected()
    {
        const string Source = "func outer() -> ()\n    #Test\n    func inner() -> () => ()\n    inner()\n";
        var project = this.WriteProject("Local", ("main.kimi", Source));
        Assert.Equal(TestPresence.Yes, this.Run(project).Presence);
        var output = this.Run(project, CheckMode.Test);
        Assert.Equal(CheckOutcome.Completed, output.Outcome);
        Assert.False(output.Accepted);
        Assert.Contains(output.Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidTestDefinition_Kd));
    }

    // DECISIONS R4-M178 (PLAN G444): the LSP's and `check --json`'s path runs every phase on a compiler thread, so 200 nested calls,
    // which overflowed dev's 1.5 MB bind walk from about 138, are checked and accepted.
    [Fact]
    public void ADeepProgramIsCheckedOnACompilerThread()
    {
        var output = this.Run(this.WriteProject("Deep", ("main.kimi", CompilationEntryTest.Calls(200))));
        Assert.Equal(CheckOutcome.Completed, output.Outcome);
        Assert.True(output.Accepted);
    }

    // SPEC 19.2: the values that the root's directives are decided by are those of the unit's check, for its target and Debug setting, whatever its graph; where the
    // check ends before it has them, it says why.
    [Theory]
    [InlineData("CompileTimeSettings={fast={Bool=true} level={Integer=3}}", "", false, "fast=true level=3 windows=true linux=false debug=false")]
    [InlineData("", "", true, "windows=true debug=true")]
    [InlineData(Several, "x86_64-unknown-linux-musl", false, "windows=false linux=true")]
    [InlineData("LangVersion=\"9.9.9\"", "", false, null)]
    [InlineData("Targets={\"unknown-none-elf\"}", "unknown-none-elf", false, null)]
    [InlineData("CompileTimeSettings={os={Bool=true}}", "", false, null)]
    public void TheConditionsOfAUnitAreThoseOfItsCheck(string settings, string target, bool debug, string? expected)
    {
        target = target.Length == 0 ? TargetProfile.Windows.Target : target;
        foreach (var path in new[] { this.WriteProject("Alone", ("main.kimi", Valid), settings), this.WriteLeafUser(settings, leafFails: true) })
        {
            var inputs = TestInputs.Disk();
            Assert.True(Project.TryCreate(Kimigayo.CreateSilent(), null, path, inputs, out var project, out _));
            var values = CheckService.Conditions(project, target, debug, inputs, TestContext.Current.CancellationToken);
            var output = CheckService.Run(project, target, CheckMode.Product, debug, inputs, TestContext.Current.CancellationToken);
            Assert.Equal(expected is null, values is null);
            Assert.Equal(expected is null || !path.Contains("Alone", StringComparison.Ordinal), output.Outcome == CheckOutcome.Blocked);
            foreach (var pair in expected?.Split(' ') ?? [])
            {
                Assert.Equal(pair, $"{pair.Split('=')[0]}={values![pair.Split('=')[0]].ToString()!.ToLowerInvariant()}");
            }
        }
    }

    // SPEC 18.4.1, 19.2: the direct dependencies, each with the sources and the values that a check reads and prepares it with: its own settings and none of its user's. One of
    // the tests that cannot be resolved takes none of the product's away.
    [Theory]
    [InlineData("fast={Bool=true}", "Aid", "Aid, for tests: aid.kimi, debug=true own=7", "Use: a.kimi b.kimi, debug=true fast=true")]
    [InlineData("fast={Bool=true}", "Nowhere", "Use: a.kimi b.kimi, debug=true fast=true")]
    [InlineData("os={Bool=true}", "Aid", "Aid, for tests: aid.kimi, not prepared", "Use: a.kimi b.kimi, not prepared")]
    [InlineData("fast=true", "Aid")]
    public void TheDependenciesOfAUnitAreThoseOfItsCheck(string setting, string aid, params string[] expected)
    {
        Write("Leaf", "leaf", setting, "a.kimi", "b.kimi");
        Write("Aid", "aid", "own={Integer=7}", "aid.kimi");
        var path = this.WriteProject("App", ("main.kimi", Valid), $"CompileTimeSettings={{root={{Bool=true}}}} TestDependencies={{Aid={{PackageId=\"aid\" PackageVersion=\"1\" Project=\"../{aid}/Aid.kimiproj\"}}}}", "Use={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../Leaf/Leaf.kimiproj\"}");
        var inputs = TestInputs.Disk();
        Assert.True(Project.TryCreate(Kimigayo.CreateSilent(), null, path, inputs, out var project, out _));
        Assert.Equal(expected, CheckService.Dependencies(project, TargetProfile.Windows.Target, true, inputs, TestContext.Current.CancellationToken).Select(static x =>
            $"{x.Name}{(x.ForTests ? ", for tests" : string.Empty)}: {string.Join(' ', x.Sources.Select(static y => Path.GetFileName(y.Value)))}, " +
            (x.Conditions is null ? "not prepared" : string.Join(' ', x.Conditions.Where(static y => y.Key is "debug" or "root" or "own" or "fast").Select(static y => $"{y.Key}={y.Value.ToString()!.ToLowerInvariant()}")))));

        void Write(string name, string id, string settings, params string[] files)
        {
            Directory.CreateDirectory(this.PathOf(name));
            File.WriteAllText(Path.Combine(this.PathOf(name), name + ".kimiproj"), $"OutputKind=\"Library\" PackageId=\"{id}\" PackageVersion=\"1\" Targets={{\"{TargetProfile.Windows.Target}\"}} CompileTimeSettings={{{settings}}}");
            Array.ForEach(files, x => File.WriteAllText(Path.Combine(this.PathOf(name), x), Valid));
        }
    }

    // What one content excludes is kept for the values last asked for; equal values of another check are the same.
    [Fact]
    public void AContentKeepsWhatItsConditionsExclude()
    {
        var service = Kimigayo.CreateSilent();
        var plain = SourceContent.FromText(Valid, false);
        var content = SourceContent.FromText("#if linux\nfunc one() => 1\n", false);
        Assert.Same(ExcludedCode.None, plain.Excluded(service, Values("x86_64-pc-windows-msvc")));
        var windows = content.Excluded(service, Values("x86_64-pc-windows-msvc"));
        Assert.Single(windows.Parts);
        Assert.Same(windows, content.Excluded(service, Values("x86_64-pc-windows-msvc")));
        Assert.Empty(content.Excluded(service, Values("x86_64-unknown-linux-musl")).Parts);
        Assert.Single(content.Excluded(service, Values("x86_64-pc-windows-msvc")).Parts);

        IReadOnlyDictionary<string, Kimi.Compiler.Parsing.BasicValue> Values(string target)
        {
            var compilation = new Compilation(service, new Project(service));
            Assert.True(compilation.Prepare(target));
            return compilation.Variables;
        }
    }

    private static SourceIdentity Location(CheckOutput output, CheckDiagnostic diagnostic)
        => diagnostic.Source < 0 ? default : SourceIdentity.FromPath(output.Sources[diagnostic.Source].Path);

    private CheckOutput Run(string projectPath, CheckMode mode = CheckMode.Product, string target = "", CheckInputSource? inputs = null, bool collectHover = false)
    {
        inputs ??= TestInputs.Disk();
        Assert.True(
            Project.TryCreate(Kimigayo.CreateSilent(), null, projectPath, inputs, out var project, out var failures),
            string.Join(", ", failures));
        var context = new CheckContext(inputs, collectHover);
        var output = CheckService.Run(project, target.Length == 0 ? TargetProfile.Windows.Target : target, mode, false, context, TestContext.Current.CancellationToken);
        return collectHover && KeptAnalysis.Of(context, output)?.Index() is (var index, var fault) ? output with { Hover = index, HoverFault = fault } : output;
    }

    private string PathOf(params string[] parts)
        => Path.Combine([this.directory, .. parts]);

    private string WriteProject(string name, (string File, string Text)? source = null, string settings = "", string dependencies = "")
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".kimiproj");
        var targets = settings.Contains("Targets=", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{TargetProfile.Windows.Target}\"}} ";
        File.WriteAllText(path, $"OutputKind=\"Library\" {targets}Dependencies={{{dependencies}}} {settings}");
        if (source is var (file, text))
        {
            File.WriteAllText(Path.Combine(folder, file), text);
        }

        return path;
    }

    private void WriteLibrary(string name, string id, string source)
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".kimiproj"), $"OutputKind=\"Library\" PackageId=\"{id}\" PackageVersion=\"1\" Targets={{\"{TargetProfile.Windows.Target}\"}}");
        File.WriteAllText(Path.Combine(folder, "main.kimi"), source);
    }

    // A root App with the given settings and one dependency Leaf, whose configuration fails at load when asked (IMPL 20.1: a glob
    // TestSources entry); no lock is written.
    private string WriteLeafUser(string settings, bool leafFails)
    {
        var folder = this.PathOf("Leaf");
        Directory.CreateDirectory(folder);
        var tests = leafFails ? " TestSources={\"*.kimi\"}" : string.Empty;
        File.WriteAllText(Path.Combine(folder, "Leaf.kimiproj"), $"OutputKind=\"Library\" PackageId=\"leaf\" PackageVersion=\"1\" Targets={{\"{TargetProfile.Windows.Target}\"}}{tests}");
        File.WriteAllText(Path.Combine(folder, "main.kimi"), Valid);
        return this.WriteProject("App", ("main.kimi", Valid), settings, "Use={PackageId=\"leaf\" PackageVersion=\"1\" Project=\"../Leaf/Leaf.kimiproj\"}");
    }

    // The disk, but the read of one source cancels the check's token and throws its OperationCanceledException: a check cancelled at that
    // read and not before it.
    private sealed class CancellingInputSource(string cancelling, CancellationTokenSource cancellation) : CheckInputSource
    {
        private readonly UnitInputs disk = TestInputs.Disk();

        public override bool Exists(string path) => this.disk.Exists(path);

        public override byte[] ReadAllBytes(string path) => this.disk.ReadAllBytes(path);

        public override SourceContent ReadSource(string path)
        {
            if (SourceIdentity.PathComparer.Equals(path, cancelling))
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }

            return this.disk.ReadSource(path);
        }

        public override string[] GetFiles(string directory, string pattern) => this.disk.GetFiles(directory, pattern);
    }

    private sealed class OverlayInputSource(Dictionary<string, string> overlays) : CheckInputSource
    {
        private readonly UnitInputs disk = TestInputs.Disk();

        public List<string> Listed { get; } = [];

        public override bool Exists(string path)
            => overlays.ContainsKey(path) || this.disk.Exists(path);

        public override byte[] ReadAllBytes(string path)
            => overlays.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(Read(path, text)) : this.disk.ReadAllBytes(path);

        public override SourceContent ReadSource(string path)
            => overlays.TryGetValue(path, out var text) ? SourceContent.FromText(Read(path, text), false) : this.disk.ReadSource(path);

        public override string[] GetFiles(string directory, string pattern)
        {
            var files = new SortedSet<string>(this.disk.GetFiles(directory, pattern), StringComparer.Ordinal);
            foreach (var path in overlays.Keys)
            {
                if (SourceIdentity.PathComparer.Equals(Path.GetDirectoryName(path), directory) && path.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(path);
                }
            }

            this.Listed.AddRange(files);
            return files.ToArray();
        }

        // An Unreadable overlay's read fails as the disk's would, with a message naming its path.
        private static string Read(string path, string text)
            => text == Unreadable ? throw new IOException($"The process cannot access the file '{path}'.") : text;
    }

    private sealed class CapturingConsole : IConsoleService
    {
        private readonly StringBuilder output = new();

        public string Output => this.output.ToString();

        public bool KeyAvailable => false;

        public bool EnableColor { get; set; }

        public void Write(string? message, ConsoleColor color = ConsoleColor.Gray) => this.output.Append(message);

        public void Write(ReadOnlySpan<char> message, ConsoleColor color = ConsoleColor.Gray) => this.output.Append(message);

        public void WriteLine(string? message, ConsoleColor color = ConsoleColor.Gray) => this.output.Append(message).Append('\n');

        public void WriteLine(ReadOnlySpan<char> message, ConsoleColor color = ConsoleColor.Gray) => this.output.Append(message).Append('\n');

        public Task<InputResult> ReadLineAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public ConsoleKeyInfo ReadKey(bool intercept) => throw new NotSupportedException();
    }
}
