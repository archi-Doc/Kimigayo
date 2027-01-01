// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.Versioning;
using System.Security.AccessControl;
using Kimi;
using Kimi.Build;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public sealed class SolutionInputTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-input-" + Guid.NewGuid().ToString("N"));

    public SolutionInputTest() => Directory.CreateDirectory(this.directory);

    // APathTheHostCannotMakeFullIsTheCommandsInputError's words: the empty word, which every host refuses to make full, and on Windows
    // a word of spaces (empty to Windows), a NUL in a UNC root (the root is no name, so the naming record does not judge it; GetFullPath
    // refuses it) and a name past Windows' length limit (its GetFullPathNameW refuses it).
    public static TheoryData<string> WordsTheHostCannotMakeFull => [string.Empty, "   ", "\\\\a\0b\\s\\x", new string('a', 40_000)];

    public void Dispose() => Directory.Delete(this.directory, true);

    // IMPL 20.3.1: any input not ending in .kimi, .kimiproj, .kimisln or .exe, with or without another extension (PLAN G1274), resolves
    // to the path A, else A.kimiproj, else A.kimi.
    [Theory]
    [InlineData("A")]
    [InlineData("A.other")]
    public void ResolvesExactPathThenProjectThenSource(string name)
    {
        var stem = Path.Combine(this.directory, name);
        var source = this.Write(name + ".kimi", "::Kimi.Console.writeLine(\"single\")");
        Assert.Equal(source, Solution.ResolveInputPath(stem));
        var project = this.Write(name + ".kimiproj", "invalid project contents");
        Assert.Equal(project, Solution.ResolveInputPath(stem));
        Assert.Equal(source, Solution.ResolveInputPath(source));
        Assert.Equal(project, Solution.ResolveInputPath(Path.GetRelativePath(Directory.GetCurrentDirectory(), stem)));
        Directory.CreateDirectory(stem);
        Assert.Equal(stem, Solution.ResolveInputPath(stem));
        Assert.Throws<CommandInputException>(() => this.Load(stem));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("A.other")]
    public void ExistingUnsupportedFileDoesNotFallBack(string name)
    {
        this.Write(name + ".kimiproj", "{}");
        this.Write(name + ".kimi", "()");
        var path = this.Write(name, "()");
        Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(path));
    }

    // IMPL 20.3.1: an input ending in one of the four extensions selects only that path, and its error names only that path.
    [Theory]
    [InlineData("A.kimi")]
    [InlineData("A.kimiproj")]
    [InlineData("A.kimisln")]
    [InlineData("A.EXE")]
    public void ExplicitExtensionIsNeverAppendedAgain(string name)
    {
        this.Write(name + ".kimiproj", "{}");
        this.Write(name + ".kimi", "()");
        var path = Path.Combine(this.directory, name);
        var exception = Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(path));
        Assert.Contains(path, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(path + Constants.KimiProjectExtension, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("absent.ext")]
    [InlineData("a,b")]
    public void MissingNameReportsAllCandidates(string name)
    {
        var path = Path.Combine(this.directory, name);
        var exception = Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(path));
        Assert.Contains(path, exception.Message);
        Assert.Contains(path + ".kimiproj", exception.Message);
        Assert.Contains(path + ".kimi", exception.Message);
    }

    // IMPL 20.3, 20.3.1 (DECISIONS R9-M12, R9-M32; PLAN G1735): a word holding a name no file on this host can have (a character of
    // Path.GetInvalidFileNameChars after its root, the separators aside) is the command's Input error naming the word, decided where
    // every path word is made full (Solution.FullPath: an input's, run's executable and each path option's) before any host call; an
    // input tries no candidate, and the host's text is not the record. A NUL is every host's. Fail-before, FullPath made the Windows
    // words full and gave the host's text for a NUL.
    [Theory]
    [InlineData("a|b")]
    [InlineData("a<b")]
    [InlineData("a\"b")]
    [InlineData("d\\a*b.kimi")]
    [InlineData("xy:z")]
    [InlineData("a\0b")]
    public void AWordNamingNoFileIsItsOwnInputError(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || name.Contains('\0', StringComparison.Ordinal), "The host's file names hold the character.");
        var path = Path.Combine(this.directory, name);
        var expected = $"Invalid path: '{path}' holds a name no file on this host can have.";
        Assert.Equal(expected, Assert.Throws<CommandInputException>(() => Solution.FullPath(path)).Message);
        Assert.Equal(expected, Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(path)).Message);
    }

    // IMPL 20.3 (SPEC 23.1.1; DECISIONS R9-M12; PLAN G1760): a path word the host cannot make full is the command's Input error
    // naming the word, with the host's text, where it is made full (Solution.FullPath, every path word's), never the host's
    // exception; an input's selection gives the same record. A NUL in a name is the naming record's (AWordNamingNoFileIsItsOwnInputError;
    // PLAN G1735). Fail-before: FullPath let the host's exception leave, and the selection's record was the host's text alone.
    [Theory]
    [MemberData(nameof(WordsTheHostCannotMakeFull))]
    public void APathTheHostCannotMakeFullIsTheCommandsInputError(string word)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || word.Length == 0, "Only Windows refuses a word of spaces, a NUL in a UNC root or a name past its length limit.");
        var expected = $"Invalid path: '{word}': {Assert.ThrowsAny<Exception>(() => Path.GetFullPath(word)).Message}";
        Assert.Equal(expected, Assert.Throws<CommandInputException>(() => Solution.FullPath(word)).Message);
        Assert.Equal(expected, Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(word)).Message);
    }

    [Fact]
    public async Task InvalidSelectedProjectDoesNotFallBackToValidSource()
    {
        this.Write("A.kimiproj", "OutputKind=\"Invalid\"");
        this.Write("A.kimi", "::Kimi.Console.writeLine(\"single\")");
        var solution = this.Load(Path.Combine(this.directory, "A"));
        Assert.Empty(solution.Projects);
        Assert.False(await solution.Generate(TestContext.Current.CancellationToken));
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
        Assert.False(await solution.Build(TestContext.Current.CancellationToken));
        Assert.False(solution.PrepareRun()); // A failed unit, not run's selection error: the count is 1 (IMPL 20.3.1; PLAN G1621).
        Assert.False(Directory.Exists(Path.Combine(this.directory, "bin")));
    }

    [Fact]
    public void InvalidDiscoveredSolutionDoesNotFallBackToProjects()
    {
        this.Write("A.kimisln", "Projects = true");
        this.Write("A.kimiproj", "Targets=\"x86_64-pc-windows-msvc\" OutputKind=\"Application\"");
        Assert.Throws<CommandInputException>(() => this.Load(this.directory));
    }

    [Fact]
    public void DirectoryKeepsSolutionDiscoveryAndNeverCollectsLooseSources()
    {
        var project = this.Write("A.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} OutputKind=\"Application\"");
        this.Write("B.kimiproj", "OutputKind=\"Invalid\"");
        this.Write("Single.kimi", "()");
        this.Write("Chosen.kimisln", "Projects={\"A.kimiproj\"}");
        var solution = this.Load(this.directory);
        Assert.Equal(project, Assert.Single(solution.Projects).Key);
    }

    // IMPL 20.3.1: a directory holding more than one .kimisln is an error naming them, before any project loads (one selects it:
    // DirectoryKeepsSolutionDiscoveryAndNeverCollectsLooseSources); a named .kimisln beside another selects that solution.
    [Fact]
    public void SeveralSolutionsInADirectoryAreAnErrorAndANamedOneIsSelected()
    {
        this.Write("A.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} OutputKind=\"Application\"");
        var project = this.Write("B.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} OutputKind=\"Application\"");
        var first = this.Write("A.kimisln", "Projects={\"A.kimiproj\"}");
        var second = this.Write("B.kimisln", "Projects={\"B.kimiproj\"}");
        var exception = Assert.Throws<CommandInputException>(() => this.Load(this.directory));
        Assert.Single(exception.Messages);
        Assert.Contains(first, exception.Message, StringComparison.Ordinal);
        Assert.Contains(second, exception.Message, StringComparison.Ordinal);
        Assert.Equal(project, Assert.Single(this.Load(second).Projects).Key);
    }

    [Fact]
    public async Task ImplicitProjectEmitsOnlyTheSelectedSourceAndUsesExplicitTarget()
    {
        var source = this.Write("Single.kimi", "::Kimi.Console.writeLine(\"single\")");
        this.Write("BrokenSibling.kimi", "let broken =");
        var solution = this.Load(Path.Combine(this.directory, "Single"));
        var project = Assert.Single(solution.Projects).Value;
        Assert.Equal(source, Assert.Single(solution.Projects).Key);
        Assert.Equal("Single", project.Name);
        Assert.Equal(this.directory, project.Directory);
        Assert.Equal(OutputKind.Application, project.ProjectFile.OutputKind);
        Assert.Equal("O2", project.ProjectFile.Optimization);
        Assert.Equal(TargetProfile.Windows.Target, Assert.Single(project.ProjectFile.Targets));
        Assert.True(await solution.Generate(TestContext.Current.CancellationToken));
        var paths = ArtifactPaths.Create(project, TargetProfile.Windows);
        Assert.True(File.Exists(paths.Ir));
        Assert.True(File.Exists(paths.Manifest));
        Assert.False(File.Exists(paths.Record));
        Assert.False(File.Exists(Path.ChangeExtension(source, ".kimiproj")));
        Assert.Equal(Path.Combine(this.directory, "bin", TargetProfile.Windows.Target, "Single.O2.exe"), paths.Executable);
    }

    // IMPL 20.3.1: an implicit project takes the host's target; on a host without one (the owner's fact, which
    // CoreModelTest.HostIsTheRowThatRunsOnThisHost pins on Windows x64) its unit cannot be established: a failed unit after the host's
    // note, not a selection error (SPEC 23.2.3; PLAN G1621).
    [Fact]
    public void ImplicitHostDefaultDoesNotChangeExplicitProjectSettings()
    {
        var source = this.Write("Single.kimi", "()");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var solution = new Solution(new Kimigayo(console));
        solution.LoadForBuild(null, new(), [source]);
        solution.PrepareProject(null, new(DiskReader.Read));
        if (TargetProfile.Host is { } host)
        {
            Assert.Equal(host.Target, Assert.Single(Assert.Single(solution.Projects).Value.ProjectFile.Targets));
        }
        else
        {
            Assert.Empty(solution.Projects);
            Assert.Contains("An implicit project takes the host's target, and this host (", console.Text, StringComparison.Ordinal);
        }

        var configured = this.Write("Configured.kimiproj", "Targets={\"aarch64-pc-windows-msvc\"} OutputKind=\"Library\" Optimization=\"O0\"");
        var project = Assert.Single(this.Load(configured).Projects).Value;
        Assert.Equal("aarch64-pc-windows-msvc", Assert.Single(project.ProjectFile.Targets));
        Assert.Equal(OutputKind.Library, project.ProjectFile.OutputKind);
        Assert.Equal("O0", project.ProjectFile.Optimization);
    }

    // IMPL 20.2, 20.3.1 (PLAN G4255): an implicit project's configuration passes a loaded one's rules, so a blank --Target fails the unit's
    // load with its note, beside the missing source's. Fail-before: it loaded, and its check ended in CheckFaulted_Kd.
    [Theory]
    [InlineData("Single.kimi", false)]
    [InlineData("Missing.kimi", true)]
    public void ABlankTargetFailsAnImplicitProjectsLoad(string name, bool missing)
    {
        this.Write("Single.kimi", "()");
        var input = Path.Combine(this.directory, name);
        var output = TestInputs.Load(Kimigayo.CreateSilent(), input, " ", out var project);
        Assert.Null(project);
        Assert.Equal(CheckOutcome.Blocked, output!.Outcome);
        string[] notes = missing ? ["Source file not found: " + input] : [];
        Assert.Equal([.. notes, "Targets requires nonempty, non-blank target names."], output.Diagnostics.Select(static x => x.Note));
        Assert.All(output.Diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.ProjectLoadFailed_Kd), x.Code));
    }

    // A run's later steps, on a host that runs its Windows target; on any other the host rule refuses it first, as
    // CommandExecutionTest.RunRefusesATargetThisHostDoesNotRunBeforeAnyBuild reads on every host (the Tatara plan's B7b8, C-575 B1).
    [Fact]
    public async Task RunPreparesImplicitSettingsWithoutDecodingOrCompilingSource()
    {
        Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
        var source = Path.Combine(this.directory, "Single.kimi");
        File.WriteAllBytes(source, [0xff]);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var solution = new Solution(new Kimigayo(console));
        solution.LoadForBuild(null, new() { Target = TargetProfile.Windows.Target }, [source]);
        solution.PrepareProject(null, new(DiskReader.Read));
        Assert.True(solution.PrepareRun());
        Assert.Equal(1, await solution.Run(TestContext.Current.CancellationToken)); // The toolchain's failure before launch (IMPL 20.3).
        Assert.Contains("Run 'kimi build' first", console.Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(this.directory, "bin")));
    }

    [Fact]
    public void MultipleSourcesRemainIndependentAndCannotBeRunAsOneApplication()
    {
        var first = this.Write("First.kimi", "()");
        var second = this.Write("Second.kimi", "()");
        var solution = this.Load(first, second, first);
        Assert.Equal(2, solution.Projects.Count);
        var projects = solution.Projects.Values.ToArray();
        Assert.NotSame(projects[0].ProjectFile, projects[1].ProjectFile);
        projects[0].ProjectFile.Optimization = "O0";
        Assert.Equal("O2", projects[1].ProjectFile.Optimization);
        Assert.Throws<CommandInputException>(() => solution.PrepareRun());
        Assert.Throws<CommandInputException>(() => this.Load(first, Path.Combine(this.directory, "missing")));
    }

    // SPEC 23.2.3 (IMPL 20.3.1, 20.3.2; PLAN G1621): a selected input that cannot be loaded is a failed unit, its record, and the remaining
    // units still load: a solution's missing source before another (L1), before a folder of a source's name, which is no source file, and before a
    // project file that does not load (L2).
    [Theory]
    [InlineData("Z.kimi", "Source file not found: ")]
    [InlineData("Folder.kimi", "Source file not found: ")]
    [InlineData("C.kimiproj", "Invalid project configuration '")]
    public void AFailedUnitDoesNotEndLoading(string second, string record)
    {
        this.Write("C.kimiproj", "OutputKind=\"Invalid\"");
        Directory.CreateDirectory(this.Full("Folder.kimi"));
        this.Write("S.kimisln", $"Projects={{\"A.kimi\" \"{second}\"}}");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var solution = this.Load(new Kimigayo(console), this.Full("S.kimisln"));
        Assert.Empty(solution.Projects);
        Assert.False(solution.Loaded);
        Assert.Contains("Source file not found: " + this.Full("A.kimi"), console.Text, StringComparison.Ordinal);
        Assert.Contains(record + this.Full(second), console.Text, StringComparison.Ordinal);
    }

    // SPEC 23.2.3 (PLAN G1654): an internal failure in a unit's load is a Faulted unit, its one CheckFaulted_Kd at the input, and the
    // remaining units still load: the host's console fails at a missing source's record, before V. Fail-before: the console's failure left
    // the load, and V never loaded. No production seam: the console is the host's.
    [Fact]
    public void AFaultedUnitDoesNotEndLoading()
    {
        this.Write("V.kimi", "()");
        this.Write("S.kimisln", "Projects={\"A.kimi\" \"V.kimi\"}");
        var console = new DiagnosticContractTest.DiagnosticConsole { LineAction = ("Source file not found: ", DiagnosticContractTest.DiagnosticConsole.Fail) };
        var solution = this.Load(new Kimigayo(console), this.Full("S.kimisln"));
        Assert.Equal([this.Full("V.kimi")], solution.Projects.Keys);
        Assert.False(solution.Loaded);
        var text = console.Text;
        Assert.Equal(1, text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
        Assert.Contains(" --> A.kimi\n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf(nameof(DiagnosticCode.CheckFaulted_Kd), StringComparison.Ordinal) < text.IndexOf("Project: V ", StringComparison.Ordinal), text);
    }

    // SPEC 23.2.3 (IMPL 20.3.2; PLAN G1621): a failed unit fails check, emit and build, and every loaded unit is still checked (C1: B's
    // syntax record), generated (C2: V's pair) or built (C3: Lib's record).
    [Theory]
    [InlineData("check", "B.kimi")]
    [InlineData("emit", "V.kimi")]
    [InlineData("build", "Lib/Lib.kimiproj")]
    public async Task EveryCommandContinuesPastAFailedUnit(string command, string second)
    {
        Directory.CreateDirectory(this.Full("Lib"));
        this.Write("B.kimi", "func f( => ()");
        this.Write("V.kimi", "::Kimi.Console.writeLine(\"single\")");
        this.Write("Lib/Lib.kimiproj", $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputKind=\"Library\"");
        this.Write("Lib/Lib.kimi", "public group Api\n    public func value() => ()");
        this.Write("S.kimisln", $"Projects={{\"A.kimi\" \"{second}\"}}");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var solution = this.Load(new Kimigayo(console), this.Full("S.kimisln"));
        var token = TestContext.Current.CancellationToken;
        Assert.False(command switch { "check" => await solution.Check(token), "emit" => await solution.Generate(token), _ => await solution.Build(token) });
        var paths = ArtifactPaths.Create(solution.Projects[this.Full(second)], TargetProfile.Windows);
        Assert.Contains("Source file not found: " + this.Full("A.kimi"), console.Text, StringComparison.Ordinal);
        Assert.Equal(command == "check", console.Text.Contains("B.kimi:1:", StringComparison.Ordinal));
        Assert.Equal(command == "emit", File.Exists(paths.Ir) && File.Exists(paths.Manifest));
        Assert.Equal(command == "build", File.Exists(paths.Record));
    }

    // IMPL 20.3.1 (PLAN G1621): run's one selected unit that does not load fails the run after its record, never run's selection error
    // (R1); a selection of two, one of which does not load, is run's selection error after the line (R2).
    [Theory]
    [InlineData("")]
    [InlineData(" \"V.kimi\"")]
    public void RunCountsTheSelectedUnitsAfterAFailedUnit(string second)
    {
        this.Write("V.kimi", "()");
        this.Write("S.kimisln", $"Projects={{\"A.kimi\"{second}}}");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var solution = this.Load(new Kimigayo(console), this.Full("S.kimisln"));
        if (second.Length == 0)
        {
            Assert.False(solution.PrepareRun());
        }
        else
        {
            Assert.StartsWith("Run requires exactly one selected project", Assert.Throws<CommandInputException>(() => solution.PrepareRun()).Message, StringComparison.Ordinal);
        }

        Assert.Contains("No projects loaded", console.Text, StringComparison.Ordinal);
    }

    // IMPL 20.2.2, 20.3 (PLAN G1631): a unit loaded for a selection carries the selection's settings from its load (Solution.Configure),
    // a project file's and an implicit one alike: the command's options and the solution's LangVersion, which applies where the
    // project omits its own. Fail-before: each command's step copied them, so after the load A held its own options and neither unit
    // the solution's LangVersion. The solution's LangVersion is a top-level setting (IMPL 20.1); an unsupported one is the selection's
    // Input error (ASolutionFilesSettingsAreReadByTheWalk w8).
    [Fact]
    public void ALoadedUnitCarriesItsSelectionsSettings()
    {
        this.Write("A.kimiproj", $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputKind=\"Application\"");
        this.Write("B.kimi", "()");
        this.Write("S.kimisln", "Projects={\"A.kimiproj\" \"B.kimi\"} LangVersion=\"0.0.2\"");
        var solution = new Solution(Compilation.CreateForTest().Kimigayo);
        solution.LoadForBuild(null, new() { Target = TargetProfile.Windows.Target, Debug = true }, [this.Full("S.kimisln")]);
        solution.PrepareProject(null, new(DiskReader.Read));
        Assert.Equal(2, solution.Projects.Count);
        foreach (var project in solution.Projects.Values)
        {
            Assert.Same(solution.KimiOptions, project.KimiOptions);
            Assert.Equal("0.0.2", project.SolutionLanguageVersion);
        }
    }

    // IMPL 20.3.1 (PLAN G1631): a selected directory whose listing is denied passes Resolve and Directory.Exists by its attributes;
    // its listing's failure (ListFiles' catch) is one Input error naming it, so its project search did not run. With the rule removed
    // the same directory selects its project, so the error was the denial's. A guard: without the catch the UnauthorizedAccessException
    // escapes the selection.
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ADirectoryThatCannotBeListedIsOneInputError()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Access rules are Windows'.");
        Directory.CreateDirectory(this.Full("D"));
        this.Write("D/A.kimiproj", "{}");
        var allow = TestFolder.Deny(new DirectoryInfo(this.Full("D")), FileSystemRights.ListDirectory);
        try
        {
            Assert.Contains(this.Full("D"), Assert.Single(Assert.Throws<CommandInputException>(() => this.Select("D")).Messages), StringComparison.Ordinal);
        }
        finally
        {
            allow();
        }

        Assert.Equal(this.Full("D/A.kimiproj"), Assert.Single(this.Select("D")));
    }

    // SPEC 23.2.3: repeated paths select one unit, compared as the host compares paths (SourceIdentity.PathComparer), under the smallest
    // spelling in Unicode scalar order; a solution's entries are selected paths too (PLAN G1289: a/A.kimi and a/A.KIMI).
    [Theory]
    [InlineData("A.kimi", "a.kimi", "A.kimi")]
    [InlineData("A.kimi", "A.kimi", "a.kimi")]
    [InlineData("a/A.KIMI", "S.kimisln")]
    public void RepeatedPathsSelectOneUnitUnderTheSmallestSpelling(string selected, params string[] inputs)
    {
        Assert.SkipUnless(SourceIdentity.PathComparer.Equals("a", "A"), "The host compares paths without case.");
        this.Write("a.kimi", "()");
        this.Write("S.kimisln", "Projects={\"a/A.kimi\" \"a/A.KIMI\"}");
        Assert.Equal(this.Full(selected), Assert.Single(this.Select(inputs)));
    }

    // The gate above reads the owner's published fact; pinning it on each host keeps a defect in the owner from turning those rows into a
    // skip.
    [Fact]
    public void TheHostPathComparisonIsPinned()
        => Assert.Equal(OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal, SourceIdentity.PathComparison);

    // SPEC 23.2.3: a solution's entry, fully qualified or not, is selected as an absolute path without '.' or '..' segments (links
    // unresolved), so two spellings of one project select one unit.
    [Fact]
    public void ASolutionsEntriesAreNormalizedBeforeTheyMerge()
    {
        this.Write("S.kimisln", $"Projects={{\"{this.directory.Replace('\\', '/')}/sub/../A.kimiproj\" \"A.kimiproj\"}}");
        Assert.Equal(this.Full("A.kimiproj"), Assert.Single(this.Select("S.kimisln")));
    }

    // SPEC 23.2.3: the retained paths are sorted in Unicode scalar order of their '/' spelling (UnicodeNameHelper.ScalarOrder): U+FF21
    // before U+1F600, which UTF-16 order reverses; a/x before a0, which the native '\' reverses; a solution's entries too.
    [Theory]
    [InlineData(new[] { "B.kimi", "A.kimi" }, new[] { "A.kimi", "B.kimi" })]
    [InlineData(new[] { "\U0001F600.kimi", "\uFF21.kimi" }, new[] { "\uFF21.kimi", "\U0001F600.kimi" })]
    [InlineData(new[] { "a0.kimi", "a/x.kimi" }, new[] { "a/x.kimi", "a0.kimi" })]
    [InlineData(new[] { "S.kimisln" }, new[] { "A.kimiproj", "B.kimiproj" })]
    public void TheRetainedPathsAreSortedInUnicodeScalarOrder(string[] inputs, string[] selected)
    {
        Directory.CreateDirectory(this.Full("a"));
        this.Write("S.kimisln", "Projects={\"B.kimiproj\" \"A.kimiproj\"}");
        foreach (var input in inputs.Where(x => x.EndsWith(Constants.KimiExtension, StringComparison.Ordinal)))
        {
            this.Write(input, "()");
        }

        Assert.Equal(selected.Select(this.Full), this.Select(inputs));
    }

    // SPEC 23.1.2: each independent failed requirement is reported: one message per input that cannot be resolved, per directory with
    // several solutions and per directory with neither a solution nor a project, in the selection's order (a solution that cannot be read
    // beside another input: ASolutionIsTheOnlyInput).
    [Theory]
    [InlineData("m1", "m2", "Input not found", "Input not found")]
    [InlineData("missing", "E", "Input not found", "No solution or project files found")]
    [InlineData("E1", "E2", "No solution or project files found", "No solution or project files found")]
    [InlineData("missing", "D", "Input not found", "More than one solution file in directory")]
    public void EachIndependentSelectionFailureIsReported(string first, string second, string firstText, string secondText)
    {
        foreach (var name in new[] { "E", "E1", "E2", "D" })
        {
            Directory.CreateDirectory(this.Full(name));
        }

        this.Write("D/A.kimisln", "Projects = {}");
        this.Write("D/B.kimisln", "Projects = {}");
        var failures = Assert.Throws<CommandInputException>(() => this.Select(first, second)).Messages;
        Assert.Equal(2, failures.Count);
        Assert.StartsWith(firstText, failures[0], StringComparison.Ordinal);
        Assert.Contains(this.Full(first), failures[0], StringComparison.Ordinal);
        Assert.StartsWith(secondText, failures[1], StringComparison.Ordinal);
        Assert.Contains(this.Full(second), failures[1], StringComparison.Ordinal);
    }

    // IMPL 20.3.1 (O-587 (a)): a solution, named or selected by a directory, must be the only input word; with any other, even the same
    // solution again or one that fails, it is one error naming every solution among the inputs. Every other requirement is still reported
    // (SPEC 23.1.2), in phase order: resolutions, each input's own records in input order, the rule, then each solution's read. A record
    // is written "kind:path,path" (Record), a selection "=path|path". V3 selects; every other row is an Input error.
    [Theory]
    [InlineData("1", "S.kimisln|B/B.kimiproj", "a:S.kimisln")]
    [InlineData("2", "B/B.kimiproj|S.kimisln", "a:S.kimisln")]
    [InlineData("3", "B/B.kimiproj|S.kimisln|C.kimi", "a:S.kimisln")]
    [InlineData("4", "D|B/B.kimiproj", "a:D/D.kimisln")]
    [InlineData("5", "B|D", "a:D/D.kimisln")]
    [InlineData("6", "D|T.kimisln", "a:D/D.kimisln,T.kimisln")]
    [InlineData("7", "S.kimisln|T.kimisln", "a:S.kimisln,T.kimisln")]
    [InlineData("8", "T.kimisln|S.kimisln", "a:T.kimisln,S.kimisln")]
    [InlineData("9", "S.kimisln|A/A.kimiproj", "a:S.kimisln")]
    [InlineData("10", "S.kimisln|C.kimi", "a:S.kimisln")]
    [InlineData("11", "S.kimisln|E", "e:E|a:S.kimisln")]
    [InlineData("12", "U.kimisln|B/B.kimiproj", "a:U.kimisln|r:U.kimisln")]
    [InlineData("13", "S.kimisln|missing", "m:missing|a:S.kimisln")]
    [InlineData("14: a failed input has no kind", "missing.kimisln|U.kimisln", "m:missing.kimisln|a:U.kimisln|r:U.kimisln")]
    [InlineData("15: the same solution again", "S.kimisln|S.kimisln", "a:S.kimisln,S.kimisln")]
    [InlineData("I4a", "X|S.kimisln", "x:X|a:S.kimisln")]
    [InlineData("I4b", "missing|F", "m:missing|a:F/F.kimisln|r:F/F.kimisln")]
    [InlineData("X1: X selects no solution", "X|B/B.kimiproj", "x:X")]
    [InlineData("X2", "X|E", "x:X|e:E")]
    [InlineData("V3", "A/A.kimiproj|B|C.kimi", "=A/A.kimiproj|B/B.kimiproj|C.kimi")]
    public void ASolutionIsTheOnlyInput(string row, string inputs, string expected)
    {
        _ = row;
        foreach (var name in new[] { "A", "B", "D", "E", "F", "X" })
        {
            Directory.CreateDirectory(this.Full(name));
        }

        this.Write("S.kimisln", "Projects = {\"A/A.kimiproj\"}");
        this.Write("T.kimisln", "Projects = {\"B/B.kimiproj\"}");
        this.Write("U.kimisln", "Projects = true");
        this.Write("A/A.kimiproj", "{}");
        this.Write("B/B.kimiproj", "{}");
        this.Write("C.kimi", "()");
        this.Write("D/D.kimisln", "Projects = {\"D.kimiproj\"}");
        this.Write("D/D.kimiproj", "{}");
        this.Write("F/F.kimisln", "Projects = true");
        this.Write("X/A.kimisln", "Projects = {}");
        this.Write("X/B.kimisln", "Projects = {}");
        var names = inputs.Split('|');
        if (expected.StartsWith('='))
        {
            Assert.Equal(expected[1..].Split('|').Select(this.Full), this.Select(names));
            return;
        }

        Assert.Equal(expected.Split('|').Select(this.Record), Assert.Throws<CommandInputException>(() => this.Select(names)).Messages);
    }

    // IMPL 20.1, 20.2, 20.2.2 (PLAN G1253's solution file): a solution file passes the configuration walk over its settings (Projects,
    // LangVersion; SolutionFile.Settings): an unknown or removed name, a repeated setting, an ill-typed value (a nil Projects element
    // among them, w9) and an unsupported LangVersion each fail the solution with its own Input error naming the file and its note (SPEC
    // 23.1.2, 23.2.3); a nil setting is not written (w9's LangVersion=null: R9-M31's nil step, one walk for both file kinds); a valid file
    // selects its projects. Fail-before: w1-w4, w7 and w8 selected A (w7 read no LangVersion); w5 and w6 were one "Cannot load solution";
    // w9 selected the solution's own directory (its nil element named it).
    [Theory]
    [InlineData("w1", "Projects={\"A/A.kimiproj\"} Foo=1 Bar={a=1}", "Unknown setting: Foo", "Unknown setting: Bar")]
    [InlineData("w2", "Projects={\"A/A.kimiproj\"} Configuration={LangVersion=\"0.0.2\"}", "Configuration was removed: LangVersion is a top-level solution setting. Write it beside Projects.")]
    [InlineData("w3", "Projects={\"A/A.kimiproj\"} Projects={\"A/A.kimiproj\"}", "Duplicate Projects setting.")]
    [InlineData("w4", "Projects={\"A/A.kimiproj\"} LangVersion=5", "LangVersion has an ill-typed value.")]
    [InlineData("w5", "Projects=true Foo=1", "Projects has an ill-typed value.", "Unknown setting: Foo")]
    [InlineData("w6", "Projects={5 \"A/A.kimiproj\"}", "Projects element 1 has an ill-typed value.")]
    [InlineData("w7", "Projects={\"A/A.kimiproj\"} LangVersion=\"0.0.2\"")]
    [InlineData("w8", "Projects={\"A/A.kimiproj\"} LangVersion=\"9.9.9\"", "Unsupported language version '9.9.9'; this compiler supports '0.0.2'")]
    [InlineData("w9", "Projects={null} LangVersion=null", "Projects element 1 has an ill-typed value.")]
    public void ASolutionFilesSettingsAreReadByTheWalk(string row, string text, params string[] notes)
    {
        _ = row;
        this.Write("S.kimisln", text);
        var solution = this.Full("S.kimisln");
        if (notes.Length == 0)
        {
            Assert.Equal([this.Full("A/A.kimiproj")], this.Select("S.kimisln"));
            return;
        }

        Assert.Equal(notes.Select(x => $"Invalid solution configuration '{solution}': {x}"), Assert.Throws<CommandInputException>(() => this.Select("S.kimisln")).Messages);
    }

    // IMPL 20.3.1, SPEC 23.1.2: a solution file that cannot be read, or whose text is no settings map (`null`), is one Input error with
    // its cause. Fail-before: each was one "Cannot load solution: <path>".
    [Fact]
    public void ASolutionThatCannotBeReadIsOneInputErrorWithItsReason()
    {
        this.Write("S.kimisln", "Projects={\"A/A.kimiproj\"}");
        var solution = this.Full("S.kimisln");
        using (new FileStream(solution, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.StartsWith($"The solution '{solution}' could not be loaded: ", Assert.Single(Assert.Throws<CommandInputException>(() => this.Select("S.kimisln")).Messages), StringComparison.Ordinal);
        }

        this.Write("S.kimisln", "null");
        Assert.Equal([$"Invalid solution configuration '{solution}': The solution file must be a map."], Assert.Throws<CommandInputException>(() => this.Select("S.kimisln")).Messages);
    }

    // IMPL 20.3.1, SPEC 23.1.2: a kept Projects entry the host cannot name is its own Input error beside the walk's notes, and no failed
    // entry is named. Fail-before: the solution was one "Cannot load solution: <path>".
    [Fact]
    public void ASolutionEntryTheHostCannotNameIsItsOwnInputError()
    {
        this.Write("S.kimisln", "Projects={\"A\\u0000.kimiproj\"} Foo=1");
        var solution = this.Full("S.kimisln");
        var named = Assert.Throws<ArgumentException>(() => Path.GetFullPath("A\0.kimiproj", this.directory)).Message;
        Assert.Equal(
            [$"Invalid solution configuration '{solution}': Unknown setting: Foo", $"Invalid solution configuration '{solution}': a Projects entry is not a path the host can name: {named}"],
            Assert.Throws<CommandInputException>(() => this.Select("S.kimisln")).Messages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CheckDoesNotReadTestOnlyFilesOrPublishArtifacts(bool testExists)
    {
        var path = this.Write("Check.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"Broken.kimi\"} TestDependencies={Missing={PackageId=\"example.missing\" PackageVersion=\"1\" Project=\"missing.kimiproj\"}}");
        this.Write("Main.kimi", "Console.writeLine(\"checked without running\")");
        if (testExists)
        {
            File.WriteAllBytes(Path.Combine(this.directory, "Broken.kimi"), [0xff]);
        }

        var solution = this.Load(path);
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.Combine(this.directory, "bin")));
        Assert.False(File.Exists(Path.ChangeExtension(path, "kimi.lock.json")));
    }

    [Fact]
    public async Task CheckRejectsDuplicateResolvedTestPaths()
    {
        var path = this.Write("Check.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} TestSources={\"tests/../Test.kimi\" \"Test.kimi\"}");
        this.Write("Main.kimi", "()");
        var solution = this.Load(path);
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
    }

    // SPEC 23.2.1: what an execution of a command observed of an input counts for each of its projects and each question about it, so a file and a
    // listing are read once, also where two projects use one library; and each project lists what it read alone.
    [Fact]
    public async Task OneExecutionObservesAnInputOnceForAllItsProjects()
    {
        const string Dependency = "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}";
        foreach (var (name, settings) in new[] { ("Lib", "PackageId=\"lib\" PackageVersion=\"1\""), ("A", Dependency), ("B", Dependency) })
        {
            Directory.CreateDirectory(this.Full(name));
            var project = this.Write($"{name}/{name}.kimiproj", $"OutputKind=\"Library\" Targets={{\"{TargetProfile.Windows.Target}\"}} {settings}");
            this.Write($"{name}/main.kimi", "public group Api\n    public func value() => ()");
            var resolution = DependencyResolver.Resolve(project, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
            DependencyLock.Update(DependencyLock.PathForProject(project), resolution, TestContext.Current.CancellationToken);
        }

        var reads = new List<string>();
        var solution = new Solution(Compilation.CreateForTest().Kimigayo);
        solution.LoadForBuild(null, new() { Target = TargetProfile.Windows.Target }, [this.Full("A/A.kimiproj"), this.Full("B/B.kimiproj")]);
        solution.PrepareProject(null, new(key =>
        {
            reads.Add(Relative(key));
            return DiskReader.Read(key);
        }));
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));

        string[] library = ["Lib/*.kimi", "Lib/Lib.kimiproj", "Lib/main.kimi"];
        string[] a = ["A/*.kimi", "A/A.kimi.lock.json", "A/A.kimiproj", "A/main.kimi"];
        string[] b = ["B/*.kimi", "B/B.kimi.lock.json", "B/B.kimiproj", "B/main.kimi"];
        Assert.Equal([.. a, .. b, .. library], reads.Order(StringComparer.Ordinal));
        Assert.Equal([.. a, .. library], Inputs("A/A.kimiproj"));
        Assert.Equal([.. b, .. library], Inputs("B/B.kimiproj"));

        string Relative(InputKey key) => Path.GetRelativePath(this.directory, key.ToString()).Replace('\\', '/');

        IEnumerable<string> Inputs(string project)
            => Assert.IsType<UnitInputs>(solution.Projects[this.Full(project)].InputSource).Recorded.Keys.Select(Relative).Order(StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyDependencyProjectsStillValidateExistingLocks(bool locked)
    {
        var path = this.Write("Check.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"}");
        this.Write("Main.kimi", "()");
        var lockPath = DependencyLock.PathForProject(path);
        File.WriteAllText(lockPath, "corrupt lock");
        var solution = this.Load(path);
        solution.KimiOptions.Locked = locked;
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
        Assert.False(await solution.Generate(TestContext.Current.CancellationToken));
        Assert.Equal("corrupt lock", File.ReadAllText(lockPath));
        var resolution = DependencyResolver.Resolve(path, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        DependencyLock.Update(lockPath, resolution, TestContext.Current.CancellationToken);
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));
        var bytes = File.ReadAllBytes(lockPath);
        this.Write("Main.kimi", "Console.writeLine(\"source edit\")");
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));
        Assert.Equal(bytes, File.ReadAllBytes(lockPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductGraphRequiresCurrentLockAndChecksLiveSources(bool locked)
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "Library"));
        var path = this.Write("Root.kimiproj", "Targets={\"x86_64-pc-windows-msvc\"} Dependencies={Lib={PackageId=\"example.library\" PackageVersion=\"1\" Project=\"Library/Library.kimiproj\"}} TestDependencies={Missing={PackageId=\"missing\" PackageVersion=\"1\" Project=\"missing.kimiproj\"}}");
        this.Write("Main.kimi", "public func main() => Lib.Api.value()");
        this.Write("Library/Library.kimiproj", "OutputKind=\"Library\" PackageId=\"example.library\" PackageVersion=\"1\" Targets={\"x86_64-pc-windows-msvc\"}");
        var librarySource = this.Write("Library/Library.kimi", "public group Api\n    public func value() => ()");
        var solution = this.Load(path);
        solution.KimiOptions.Locked = locked;
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
        var lockPath = DependencyLock.PathForProject(path);
        Assert.False(File.Exists(lockPath));
        var resolution = DependencyResolver.Resolve(path, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);
        Assert.True(resolution.Product.IsResolved);
        Assert.False(resolution.Test.IsResolved);
        DependencyLock.Update(lockPath, resolution, TestContext.Current.CancellationToken);
        var lockBytes = File.ReadAllBytes(lockPath);
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.Combine(this.directory, "bin")));
        Assert.True(await solution.Generate(TestContext.Current.CancellationToken));
        var ir = Path.Combine(this.directory, "bin", TargetProfile.Windows.Target, "Root.ll");
        Assert.True(File.Exists(ir));
        Assert.False(File.Exists(Path.ChangeExtension(ir, ".link.build.json")));
        File.AppendAllText(librarySource, "\npublic func unused() => missing()");
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
        Assert.Equal(lockBytes, File.ReadAllBytes(lockPath));
        File.WriteAllText(librarySource, "public group Api\n    public func value() => ()");
        Assert.True(await solution.Check(TestContext.Current.CancellationToken));
        File.WriteAllBytes(librarySource, [0xff]);
        Assert.False(await solution.Check(TestContext.Current.CancellationToken));
        Assert.Equal(lockBytes, File.ReadAllBytes(lockPath));
    }

    private string Write(string name, string contents)
    {
        var path = Path.Combine(this.directory, name);
        File.WriteAllText(path, contents);
        return path;
    }

    private Solution Load(params string[] paths) => this.Load(Compilation.CreateForTest().Kimigayo, paths);

    private Solution Load(Kimigayo kimigayo, params string[] paths)
    {
        var solution = new Solution(kimigayo);
        solution.LoadForBuild(null, new() { Target = TargetProfile.Windows.Target }, paths);
        solution.PrepareProject(null, new(DiskReader.Read));
        foreach (var project in solution.Projects.Values)
        {
            project.InputSource = TestInputs.Disk(); // A test may check the solution again after a change, which no command's execution does.
        }

        return solution;
    }

    private string Full(string name) => Path.GetFullPath(Path.Combine(this.directory, name));

    // A selection record "kind:path,path": a, the rule naming the solutions; r, a solution's read; x, a directory's several solutions (as
    // the directory lists them); e, a directory with neither; m, an input that cannot be resolved.
    private string Record(string expected)
    {
        var paths = expected[2..].Split(',').Select(this.Full).ToArray();
        return expected[0] switch
        {
            'a' => "A solution must be the only input: " + string.Join(", ", paths),
            'r' => $"Invalid solution configuration '{paths[0]}': Projects has an ill-typed value.",
            'x' => "More than one solution file in directory: " + string.Join(", ", Directory.GetFiles(paths[0], "*" + Constants.KimiSolutionExtension)),
            'e' => "No solution or project files found in directory: " + paths[0],
            'm' => Assert.Single(Assert.Throws<CommandInputException>(() => Solution.ResolveInputPath(paths[0])).Messages),
            _ => throw new ArgumentException("Unknown record kind: " + expected, nameof(expected)),
        };
    }

    // The selection alone (LoadForBuild): no project loads.
    private List<string> Select(params string[] names)
    {
        var solution = new Solution(Compilation.CreateForTest().Kimigayo);
        solution.LoadForBuild(null, new(), [.. names.Select(this.Full)]);
        return solution.SolutionFile.Projects;
    }
}
