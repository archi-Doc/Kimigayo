// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Text;
using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Testing;
using Kimi.Unit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace XunitTest;

public sealed class CommandExecutionTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-command-" + Guid.NewGuid().ToString("N"));

    public CommandExecutionTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => TestFolder.DeleteOnceLeft(this.directory);

    // The command layer (PLAN G984): a command's own Input error (SPEC 23.2.3: a failure to select its inputs; IMPL 20.3: a usage error)
    // and a failure of a toolchain call (SPEC 23.2.2: a toolchain, output or launch failure) fail the command with their message and no
    // code, exit 1; an exception no result owns ends the command's own result as Faulted: one CheckFaulted_Kd (Exception), exit 1
    // (SPEC 23.2.3: an internal selection failure is Faulted; DIAGNOSTICS rule 9); cancellation returns 130. Rows, the expected record
    // first:
    // - The message, no code: a missing input (build, check, restore), a directory without projects, the reader step's usage checks
    //   (build, build --Native, restore's input count), an unknown command (the reader's input error: PLAN G1703), run's selection,
    //   the toolchain's calls (a missing manifest, run --no-build without a build on a host that runs its Windows target, a missing
    //   executable), restore's lock write (an output failure naming the lock, then the system's message, which is the host's: PLAN
    //   G1257), a malformed solution file and two files nested deeper than the configuration reader reads (the parse of a user's file
    //   is the file's failure), a project file check cannot read (the load's reason, PLAN G1010), build --Native's input that fails to
    //   load (its unit's record), and a path word the host cannot make full, Solution.FullPath's Input error naming the word (PLAN
    //   G1760): build --Native's empty pair beside an input that loads (fail-before one CheckFaulted_Kd) and an empty --Manifest
    //   (fail-before the host's text alone, as the toolchain's message); and a path word holding a name no file on this host can have,
    //   FullPath's naming record before any host call (PLAN G1735): toolchain verify's --Report and run's executable (fail-before the
    //   host's text for the NUL).
    // - CheckFaulted_Kd: the host's console throwing at the selected project's line (build with a type the toolchain's classification
    //   lists, which printed as a plain failure, and with one it does not, which escaped the command; check and emit), at the line after
    //   the projects (printed as a plain failure), at restore's lock line, and at the line that renders a toolchain failure (escaped).
    //   An OperationCanceledException the command's token did not cause (build's project line) is such an exception, not cancellation
    //   (IMPL 20.3: the command's token owns 130; PLAN G1650): fail-before 130 and "Command cancelled.".
    // - CheckFaulted_Kd, a failed write of a record the command's own result writes (PLAN G1744; DIAGNOSTICS §6): the reader's error
    //   (an unknown command; csp's unknown option, before any protocol stream), an Input error's message (a missing input) and the
    //   fault's record after the selected project's line failed; when the reader step's record fails as well, the fault arm records it
    //   once more, the reader step running inside the try. Fail-before, each exception left the command.
    // No production seam: the console is the host's.
    [Theory]
    [InlineData("missing input", null, false, "Input not found")]
    [InlineData("no project", null, false, "No solution or project files found")]
    [InlineData("build usage", null, false, "Use kimi build --Manifest <file>")]
    [InlineData("native usage", null, false, "is a native build's own child")]
    [InlineData("native pair", null, false, "Invalid path: '': ")]
    [InlineData("native unit", null, false, "Bad.kimiproj': ")]
    [InlineData("run selection", null, false, "Run requires exactly one")]
    [InlineData("manifest", null, false, "missing.link.json")]
    [InlineData("manifest path", null, false, "Invalid path: '': ")]
    [InlineData("report name", null, false, "Invalid path: 'a\0b.txt' holds a name no file on this host can have.")]
    [InlineData("no build", null, false, "No built Application is available.")]
    [InlineData("restore output", null, false, "Hello.kimi.lock.json. ")]
    [InlineData("malformed solution", null, false, "Projects has an ill-typed value.")]
    [InlineData("deep solution", null, false, "indentation depth")]
    [InlineData("deep project", null, false, "indentation depth")]
    [InlineData("check missing", null, false, "Input not found")]
    [InlineData("check unreadable", null, false, "' could not be loaded: ")]
    [InlineData("unknown command", null, false, "Unknown command 'bulid'. Use kimi help to list the commands.")]
    [InlineData("restore without input", null, false, "Restore requires one .kimiproj input.")]
    [InlineData("restore source", null, false, "Restore requires a .kimiproj input.")]
    [InlineData("restore missing", null, false, "Input not found")]
    [InlineData("missing executable", null, false, "Executable not found")]
    [InlineData("run name", null, false, "Invalid path: 'a\0b.exe' holds a name no file on this host can have.")]
    [InlineData("selection", "Project: ", true, null)]
    [InlineData("selection, unlisted", "Project: ", true, null)]
    [InlineData("selection, not cancelled", "Project: ", true, null)]
    [InlineData("after the projects", "No projects loaded", true, null)]
    [InlineData("toolchain's message", "Could not find file", true, null)]
    [InlineData("check selection", "Project: ", true, null)]
    [InlineData("emit selection", "Project: ", true, null)]
    [InlineData("restore lock line", "Dependency lock", true, null)]
    [InlineData("unknown command", "Unknown command", true, null)]
    [InlineData("unknown command, record", "Unknown command", true, null)]
    [InlineData("missing input", "Input not found", true, null)]
    [InlineData("selection, record", "Project: ", true, null)]
    [InlineData("csp", "Unknown option: ", true, null)]
    public async Task ACommandFailsByItsInputItsToolchainOrItsOwnFault(string origin, string? failingLine, bool faulted, string? message)
    {
        Assert.SkipUnless(origin != "no build" || TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        Action fail = origin switch
        {
            "selection, unlisted" => () => throw new FormatException("The host's console failed."),
            "selection, not cancelled" => () => throw new OperationCanceledException("The host's console failed."),
            "selection, record" or "unknown command, record" => () =>
            {
                console.LineAction = (nameof(DiagnosticCode.CheckFaulted_Kd), DiagnosticContractTest.DiagnosticConsole.Fail); // The fault's record.
                DiagnosticContractTest.DiagnosticConsole.Fail();
            },
            _ => DiagnosticContractTest.DiagnosticConsole.Fail,
        };
        console.LineAction = failingLine is null ? null : (failingLine, fail);
        var kimigayo = new Kimigayo(console);
        var project = Write(this.directory, "Hello");
        var exit = await this.Execute(origin, kimigayo, project);

        Assert.Equal(1, exit);
        Assert.Equal(faulted ? 1 : 0, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
        if (faulted)
        {
            Assert.Contains(DiagnosticFaults.Describe(DiagnosticFault.Exception), console.Text, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(message!, console.Text, StringComparison.Ordinal);
        }
    }

    // SPEC 23.1.2: each independent selection failure is its own Error record, one line each, then exit 1: build's two inputs, and
    // build --Native's pair and input, each the command's Input error collected before the load (PLAN G1769), after which no unit
    // loads (SPEC 23.2.3). The last failure starts its own line, so one line joining them fails on every host. Fail-before, "native
    // pair and input" gave the input's line alone and "native pair and unit" Bad's load records alone; "native input" is their twin
    // with a pair the host makes full ("native unit" the other's, a row of ACommandFailsByItsInputItsToolchainOrItsOwnFault).
    [Theory]
    [InlineData("two input failures")]
    [InlineData("native pair and input")]
    [InlineData("native input")]
    [InlineData("native pair and unit")]
    public async Task EachIndependentInputFailureIsItsOwnRecord(string origin)
    {
        var pair = $"Invalid path: '': {Assert.ThrowsAny<Exception>(() => Path.GetFullPath(string.Empty)).Message}";
        var missing = $"Input not found: {Path.Combine(this.directory, "missing.kimi")}";
        string[] expected = origin switch
        {
            "two input failures" => [missing, $"No solution or project files found in directory: {Path.Combine(this.directory, "empty")}"],
            "native pair and input" => [pair, missing],
            "native input" => [missing],
            _ => [pair],
        };
        var ownLine = false;
        var console = new DiagnosticContractTest.DiagnosticConsole { LineAction = (expected[^1], () => ownLine = true) };
        var exit = await this.Execute(origin, new Kimigayo(console), Write(this.directory, "Hello"));

        Assert.Equal(1, exit);
        Assert.True(ownLine);
        Assert.Equal(expected, console.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    // IMPL 20.3: a cancelled command returns 130 and says so. A failed write of that line is the command's fault (PLAN G1744): one
    // CheckFaulted_Kd, and the exit stays 130 (fail-before, the exception left the command).
    [Theory]
    [InlineData(null)]
    [InlineData("Command cancelled.")]
    public async Task ACancelledCommandReturns130(string? failingLine)
    {
        var console = new DiagnosticContractTest.DiagnosticConsole { LineAction = failingLine is null ? null : (failingLine, DiagnosticContractTest.DiagnosticConsole.Fail) };
        var kimigayo = new Kimigayo(console);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await new BuildCommand(null!, kimigayo, new Solution(kimigayo)).Execute([Write(this.directory, "Hello")], cancelled.Token);
        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        Assert.Equal(130, exit);
        Assert.Equal(failingLine is null, console.Text.Contains("Command cancelled.", StringComparison.Ordinal));
        Assert.Equal(failingLine is null ? 0 : 1, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
    }

    // Kimigayo.RunEnded (Tatara unit SP1) runs once per run attempt, also when no program ran: here the build fails.
    [Fact]
    public async Task ARunWhoseBuildFailsCallsRunEndedOnce()
    {
        var kimigayo = new Kimigayo(new DiagnosticContractTest.DiagnosticConsole());
        var calls = 0;
        kimigayo.RunEnded = () => calls++;
        var project = Write(this.directory, "Hello");
        File.WriteAllText(Path.ChangeExtension(project, ".kimi"), "func f( => ()");
        Environment.ExitCode = 0;
        await new RunCommand(null!, kimigayo, new Solution(kimigayo)).Execute([project], TestContext.Current.CancellationToken);
        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        Assert.Equal(1, exit);
        Assert.Equal(1, calls);
    }

    // The Tatara plan's B7b8 (IMPL 20.3, SPEC 22 ¶1, ruling 85; design row 19's run half): run of a target whose executables this host
    // does not run is refused before any build or record write, with or without --no-build: the location-only Unsupported_Kd at the
    // project, exit 1, no bin\ directory. Several configured targets without --Target are the selection's ProjectPreparationFailed_Kd
    // record, the same way (PLAN G1364). Every host: no host runs linux-x64's executables until B8, nor none-x64's. Fail-before: the
    // build's "Artifact production currently requires exactly one configured Windows x64 target." (a record under
    // bin\x86_64-pc-windows-msvc\), or with --no-build "Run requires the Windows x64 target."; G1364's: several were run's command input
    // error "Run requires one selected target; select one with --Target.".
    [Theory]
    [InlineData("\"x86_64-unknown-linux-musl\"", false, null)]
    [InlineData("\"x86_64-unknown-none\"", false, null)]
    [InlineData("\"x86_64-unknown-none\"", true, null)]
    [InlineData("\"x86_64-unknown-linux-musl\"", true, null)]
    [InlineData("\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"", true, "One of the configured targets must be selected.")]
    [InlineData("\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"", false, "One of the configured targets must be selected.")]
    public async Task RunRefusesATargetThisHostDoesNotRunBeforeAnyBuild(string targets, bool noBuild, string? message)
    {
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var kimigayo = new Kimigayo(console);
        var project = Path.Combine(this.directory, "Hello.kimiproj");
        File.WriteAllText(project, $"Targets={{{targets}}}");
        File.WriteAllText(Path.Combine(this.directory, "Hello.kimi"), "::Kimi.Console.writeLine(\"Hello\")");
        Environment.ExitCode = 0;
        await new RunCommand(null!, kimigayo, new Solution(kimigayo)).Execute(noBuild ? ["--no-build", project] : [project], TestContext.Current.CancellationToken);
        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        Assert.Equal(1, exit);
        Assert.Contains(message is null ? nameof(DiagnosticCode.Unsupported_Kd) : nameof(DiagnosticCode.ProjectPreparationFailed_Kd), console.Text, StringComparison.Ordinal);
        Assert.Contains(message ?? string.Empty, console.Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(this.directory, "bin")));
    }

    // The Tatara plan's B7b8 (IMPL 20.3.1, 20.3.2; design row 22): an implicit project builds for the host's target, and with --Target
    // for linux-x64 a static ELF under bin\x86_64-unknown-linux-musl\ (libc-free, entry __kimi_start). Fail-before: the linux-x64 half
    // is "Artifact production currently requires exactly one configured Windows x64 target.", exit 1.
    [Theory]
    [InlineData(null, "x86_64-pc-windows-msvc", "A.O2.exe")]
    [InlineData("x86_64-unknown-linux-musl", "x86_64-unknown-linux-musl", "A.O2")]
    public async Task AnImplicitProjectBuildsForItsSelectedTarget(string? target, string folder, string executable)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var kimigayo = new Kimigayo(console);
        var source = Path.Combine(this.directory, "A.kimi");
        File.WriteAllText(source, LinuxPair.Program("Hello", "Hello.kimi"));
        Environment.ExitCode = 0;
        await new BuildCommand(null!, kimigayo, new Solution(kimigayo)).Execute(target is null ? [source] : ["--Target", target, source], TestContext.Current.CancellationToken);
        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        Assert.True(exit == 0, console.Text);
        var built = Path.Combine(this.directory, "bin", folder, executable);
        Assert.Equal(folder, Path.GetFileName(Assert.Single(Directory.GetDirectories(Path.Combine(this.directory, "bin")))));
        if (target is not null)
        {
            ElfFile.Read(built).AssertStatic("__kimi_start");
        }
        else
        {
            Assert.True(File.Exists(built));
        }
    }

    // The Tatara plan's B9g (SPEC 22 ¶1, IMPL 20.3.2; design §5 rows 1 and 3): a Kernel project (Hello.kimi and its platform, Board.kimi)
    // selecting x86_64-unknown-none builds the kernel image, bin\x86_64-unknown-none\Kernel.O0 or Kernel.O2 (the row's ELF format, no
    // extension): ET_EXEC for EM_X86_64 entered at __kimi_start, at or above 0xFFFFFFFF80000000, and three PT_LOADs alone (no PT_INTERP or
    // PT_DYNAMIC), its record linked. Hello alone has no platform: B9c1's located Unsupported_Kd at its startup form, exit 1, no image.
    // Fail-before (B9b's membership line, removed with TargetProfile.Staged as planned): each build was the location-only Unsupported_Kd
    // at the project, exit 1, no record.
    [Theory]
    [InlineData("O0", true)]
    [InlineData("O2", true)]
    [InlineData("O2", false)]
    public async Task AKernelProjectBuildsTheFreestandingImage(string level, bool platform)
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        var kimigayo = new Kimigayo(console);
        var project = Path.Combine(this.directory, "Kernel.kimiproj");
        File.WriteAllText(project, $"Targets={{\"{TargetProfile.None.Target}\"}} Optimization=\"{level}\"");
        File.WriteAllText(Path.Combine(this.directory, "Hello.kimi"), KernelSources.Hello);
        if (platform)
        {
            File.WriteAllText(Path.Combine(this.directory, "Board.kimi"), KernelSources.Board + KernelSources.BoardTerminate);
        }

        Environment.ExitCode = 0;
        await new BuildCommand(null!, kimigayo, new Solution(kimigayo)).Execute([project], TestContext.Current.CancellationToken);
        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        var folder = Path.Combine(this.directory, "bin", TargetProfile.None.Target);
        if (!platform)
        {
            Assert.Equal(1, exit);
            Assert.Contains($" : {nameof(DiagnosticCode.Unsupported_Kd)}\n --> Hello.kimi:1:1", console.Text, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(folder, "Kernel." + level)));
            return;
        }

        Assert.True(exit == 0, console.Text);
        var elf = ElfFile.Read(Path.Combine(folder, "Kernel." + level));
        Assert.Equal((2, 62), (elf.Type, elf.Machine));
        Assert.Equal(elf.Symbols[TargetProfile.None.EntrySymbol], elf.Entry);
        Assert.True(elf.Entry >= 0xFFFFFFFF80000000, $"0x{elf.Entry:x}");
        Assert.Equal([1u, 1u, 1u], elf.Segments.Select(static x => x.Type));
        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Kernel.link.build.json")));
        Assert.Equal("linked", record.RootElement.GetProperty("status").GetString());
    }

    // The process's own words reach their command unchanged (IMPL 20.3, 20.3.1, 20.3.2; PLAN G1603): Kimi.exe started with the row's
    // words as its argument list reads each as delivered, never joined into a text and split again, so a word holding ',', a brace, an
    // apostrophe, a backslash before a quote or an apostrophe, or '|' is one word: a path the selection resolves, --Target's value, the
    // native build's pair and input (its failure on standard output by its protocol; a project, since an implicit one needs a host with a
    // target). <dir> is the test folder; a word ending in Lib.kimiproj names a library in its folder. Each row: the exit code and a text of
    // the process's output.
    [Theory]
    [InlineData(0, "Project: Lib (Lib.kimiproj)", "check", "<dir>/lib/Lib.kimiproj")]
    [InlineData(0, "Project: Lib (Lib.kimiproj)", "check", "<dir>/p,1/Lib.kimiproj")]
    [InlineData(0, "Project: Lib (Lib.kimiproj)", "check", "<dir>/a{b/Lib.kimiproj")]
    [InlineData(0, "Project: Lib (Lib.kimiproj)", "check", "<dir>/it's/Lib.kimiproj")]
    [InlineData(0, "Project: Lib (Lib.kimiproj)", "check", "<dir>/x\\'q/Lib.kimiproj")]
    [InlineData(1, "Target: a\\\"b", "check", "<dir>/lib/Lib.kimiproj", "--Target", "a\\\"b")]
    [InlineData(1, "Target: a|b", "check", "<dir>/lib/Lib.kimiproj", "--Target", "a|b")]
    [InlineData(1, "[\"Failure\",", "build", "--Native", "<dir>/n,1/missing.link.json", "<dir>/n,1/Lib.kimiproj")]
    public async Task TheProcesssWordsReachTheirCommandUnchanged(int exit, string text, params string[] words)
    {
        words = [.. words.Select(x => x.Replace("<dir>", this.directory, StringComparison.Ordinal))];
        foreach (var word in words)
        {
            if (word.EndsWith("Lib.kimiproj", StringComparison.Ordinal))
            {
                TataraCommandTest.WriteLibrary(Path.GetDirectoryName(word)!);
            }
        }

        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = this.directory,
        };

        foreach (var word in words)
        {
            start.ArgumentList.Add(word);
        }

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await stdout + stderr;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(exit == process.ExitCode, output);
        Assert.Contains(text, output, StringComparison.Ordinal);
    }

    private static string Write(string directory, string name)
    {
        var file = Path.Combine(directory, name + ".kimiproj");
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputPath=\"out/{name}.ll\"");
        File.WriteAllText(Path.Combine(directory, name + ".kimi"), "::Kimi.Console.writeLine(\"Hello\")");
        return file;
    }

    private async Task<int> Execute(string origin, Kimigayo kimigayo, string project)
    {
        var token = TestContext.Current.CancellationToken;
        var solution = new Solution(kimigayo);
        var build = new BuildCommand(null!, kimigayo, solution);
        Environment.ExitCode = 0;
        switch (origin)
        {
            case "missing input":
                await build.Execute([Path.Combine(this.directory, "missing.kimi")], token);
                break;
            case "no project":
                await build.Execute([Directory.CreateDirectory(Path.Combine(this.directory, "empty")).FullName], token);
                break;
            case "two input failures":
                await build.Execute([Path.Combine(this.directory, "missing.kimi"), Directory.CreateDirectory(Path.Combine(this.directory, "empty")).FullName], token);
                break;
            case "build usage":
                await build.Execute(["--Manifest", "app.link.json", project], token);
                break;
            case "native usage":
                await build.Execute(["--Native", "app.link.json"], token);
                break;
            case "native pair":
                await build.Execute(["--Native", string.Empty, project], token);
                break;
            case "native pair and input":
                await build.Execute(["--Native", string.Empty, Path.Combine(this.directory, "missing.kimi")], token);
                break;
            case "native input":
                await build.Execute(["--Native", "n.link.json", Path.Combine(this.directory, "missing.kimi")], token);
                break;
            case "native pair and unit":
            case "native unit":
                var bad = Path.Combine(this.directory, "Bad.kimiproj");
                File.WriteAllText(bad, "invalid project contents");
                await build.Execute(["--Native", origin == "native unit" ? "n.link.json" : string.Empty, bad], token);
                break;
            case "run selection":
                Write(this.directory, "Other");
                await new RunCommand(null!, kimigayo, solution).Execute(["--no-build", this.directory], token);
                break;
            case "manifest":
            case "toolchain's message":
                await build.Execute(["--Manifest", Path.Combine(this.directory, "missing.link.json")], token);
                break;
            case "manifest path":
                await build.Execute(["--Manifest", string.Empty], token);
                break;
            case "report name":
                await new ToolchainCommand(kimigayo).Execute(["verify", "--Report", "a\0b.txt"], token);
                break;
            case "no build":
                await new RunCommand(null!, kimigayo, solution).Execute(["--no-build", project], token);
                break;
            case "restore output":
                Directory.CreateDirectory(Path.ChangeExtension(project, "kimi.lock.json"));
                await new RestoreCommand(kimigayo).Execute([project], token);
                break;
            case "malformed solution":
                var solutionFile = Path.Combine(this.directory, "App.kimisln");
                File.WriteAllText(solutionFile, "Projects = true");
                await build.Execute([solutionFile], token);
                break;
            case "deep solution":
                var deep = Path.Combine(this.directory, "Deep.kimisln");
                File.WriteAllText(deep, "Projects = " + new string('{', 200) + new string('}', 200));
                await build.Execute([deep], token);
                break;
            case "deep project":
                var deepProject = Path.Combine(this.directory, "Deep.kimiproj");
                File.WriteAllText(deepProject, "Targets = " + new string('{', 200) + new string('}', 200));
                await new RestoreCommand(kimigayo).Execute([deepProject], token);
                break;
            case "check missing":
                await new CheckCommand(null!, kimigayo, solution).Execute([Path.Combine(this.directory, "missing.kimi")], token);
                break;
            case "check unreadable":
                using (new FileStream(project, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    await new CheckCommand(null!, kimigayo, solution).Execute([project], token);
                }

                break;
            case "unknown command":
            case "unknown command, record":
                await new DefaultCommand(kimigayo).Execute(["bulid"], token);
                break;
            case "csp":
                await new CspCommand(null!, kimigayo).Execute(["--bogus"], token);
                break;
            case "restore without input":
                await new RestoreCommand(kimigayo).Execute([], token);
                break;
            case "restore source":
                await new RestoreCommand(kimigayo).Execute([Path.ChangeExtension(project, ".kimi")], token);
                break;
            case "restore missing":
                await new RestoreCommand(kimigayo).Execute([Path.Combine(this.directory, "missing.kimiproj")], token);
                break;
            case "missing executable":
                await new RunCommand(null!, kimigayo, solution).Execute([Path.Combine(this.directory, "missing.exe")], token);
                break;
            case "run name":
                await new RunCommand(null!, kimigayo, solution).Execute(["a\0b.exe"], token);
                break;
            case "check selection":
                await new CheckCommand(null!, kimigayo, solution).Execute([project], token);
                break;
            case "emit selection":
                await new EmitCommand(null!, kimigayo, solution).Execute([project], token);
                break;
            case "restore lock line":
                await new RestoreCommand(kimigayo).Execute([project], token);
                break;
            case "after the projects":
                var broken = Path.Combine(this.directory, "broken");
                Directory.CreateDirectory(broken);
                File.WriteAllText(Path.Combine(broken, "Broken.kimiproj"), "invalid project contents");
                await build.Execute([broken], token);
                break;
            default:
                await build.Execute([project], token);
                break;
        }

        var exit = Environment.ExitCode;
        Environment.ExitCode = 0;
        return exit;
    }

    // Its rows replace the process-global Console.Out and Console.Error, so they run alone (ConsoleIsolationCollection).
    [Collection<ConsoleIsolationCollection>]
    public sealed class ConsoleTests : IDisposable
    {
        private const string Passes = "#Test\nfunc passes()\n    $require(1 == 1)\n";

        // IMPL 20.3: an implicit project takes the host's target; a host without one (linux x64 until B8) selects no implicit project.
        private const string NoHostTarget = "An implicit project takes the host's target, and this host has none.";

        // Three cases, of which `first` and `second` break their result channel through `breakChannel`, as TestProcessRecoveryTest's
        // "frame" does: it reads the channel's handle (KIMI_TEST_PIPE, TestProcess) through the runtime's own kernel32 imports and writes a
        // frame of length 1. `third` passes.
        private const string BrokenChannel = """
            group Native
                /// Reads an environment variable into a buffer.
                ///
                /// - safety: `name` points to a NUL-terminated byte string and `buffer` to `size` bytes, each holding a u8, which the call
                ///   may overwrite with the variable's NUL-terminated value; nothing is retained.
                #LibraryImport("kernel32", "GetEnvironmentVariableA")
                public unsafe func environment(name: raw/u8, buffer: raw/u8, size: u32) -> i32

                /// Writes bytes to a file handle.
                ///
                /// - safety: `handle` is a handle this process may write, `data` points to `length` bytes each holding a u8, `written` to
                ///   a u32, which the call overwrites, and `overlapped` is null; nothing is retained.
                #LibraryImport("kernel32", "WriteFile")
                public unsafe func write(handle: raw/u8, data: raw/u8, length: u32, written: raw/u32, overlapped: raw/u8) -> i32

            func breakChannel()
                let name = Raw.allocate<u8>(15)
                let value = Raw.allocate<u8>(32)
                let frame = Raw.allocate<u8>(4)
                let written = Raw.allocate<u32>(1)
                let text: [15 of u8] = [75, 73, 77, 73, 95, 84, 69, 83, 84, 95, 80, 73, 80, 69, 0]
                var handle: usize = 0
                var wrote: i32 = 0
                unsafe
                    var i: isize = 0
                    while i < 15
                        Raw.initialize(name + i, text[i])
                        i += 1
                    i = 0
                    while i < 32
                        Raw.initialize(value + i, 0)
                        i += 1
                    Raw.initialize(frame, 1)
                    Raw.initialize(frame + 1, 0)
                    Raw.initialize(frame + 2, 0)
                    Raw.initialize(frame + 3, 0)
                    Raw.initialize(written, 0)
                    _ = Native.environment(name, value, 32)
                    i = 0
                    while value[i] != 0
                        handle = handle * 10 + (value[i] - 48)@usize
                        i += 1
                    wrote = Native.write(handle@raw/u8, frame, 4, written, null)
                $require(wrote != 0)

            #Test
            func first()
                breakChannel()

            #Test
            func second()
                breakChannel()

            #Test
            func third()
                $require(1 == 1)
            """;

        // What a test can Abort in, and the tests that reach each (AnAbortedTestSaysWhere).
        private const string Aborting = """
            public group Numbers
                public func average(values: ref/Array<i32>) -> i32
                    var sum = 0
                    for value in values
                        sum += value
                    return sum / values.length@i32
            public struct Log
                public let id: i32
                public init(id: i32)
                    self.id = id
                drop => $abort("dropped")
            public group Late
                public let first: i32 = 1 / (Late.second - 1)
                public let second: i32 = 1
            """;

        private const string AbortingTests = """
            #Test
            func a_calls()
                let none: Array<i32> = []
                $expect(Numbers.average(none) == 0)
            #Test
            func b_drops()
                let log = Log.init(1)
                $expect(log.id == 1)
            #Test
            func c_initializes() => $expect(Late.first == 0)
            #Test
            func d_indexes()
                let none: Array<i32> = []
                $expect(none[3] == 0)
            #Test
            func e_tells() => $expect(1 == 2, message: $abort("told"))
            #Test
            func f_depends() => $expect(Lib.Api.share(1, parts: 0) == 1)
            #Test
            func g_requires() => $require(1 == 2)
            #Test
            func h_passes() => $expect(true)
            """;

        private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-command-" + Guid.NewGuid().ToString("N"));

        public ConsoleTests() => Directory.CreateDirectory(this.directory);

        public void Dispose() => TestFolder.DeleteOnceLeft(this.directory);

        // The removed options (Tatara B6b4, decision 20; design §5.2 rows 1, 2 and 4, C4, N4-2, N4-3; C-449 B1, N1): a command other than
        // test whose arguments name --ToolchainRoot or --LlvmBin, in any spelling the reader names an option by (KimiOptions.Read),
        // fails before its work as its input error (CommandExecution), toolchain verify included: each occurrence's text on the console
        // (standard error), nothing on standard output (check --Format json writes no document), no file written, exit 1. The reader
        // reads an option word after -- (an input word: no Kimi command forwards arguments after it, run takes no program arguments,
        // IMPL 20.3; the owner's O-526), and a | word is read like any other (the owner's O-627 (a)).
        [Theory]
        [InlineData("build <lib> --ToolchainRoot C:\\tc", "--ToolchainRoot")]
        [InlineData("toolchain verify --ToolchainRoot x", "--ToolchainRoot")]
        [InlineData("csp --ToolchainRoot x", "--ToolchainRoot")]
        [InlineData("csp --LlvmBin x --ToolchainRoot y", "--LlvmBin", "--ToolchainRoot")]
        [InlineData("run <lib> --LlvmBin x", "--LlvmBin")]
        [InlineData("build <lib> -ToolchainRoot x", "--ToolchainRoot")]
        [InlineData("build <lib> --TOOLCHAINROOT x", "--ToolchainRoot")]
        [InlineData("build <lib> --LlvmBin y --ToolchainRoot x", "--LlvmBin", "--ToolchainRoot")]
        [InlineData("check <lib> --Format json --ToolchainRoot y", "--ToolchainRoot")]
        [InlineData("build <lib> -- --ToolchainRoot", "--ToolchainRoot")]
        [InlineData("build <lib> | --ToolchainRoot x", "--ToolchainRoot")]
        public async Task ARemovedOptionFailsTheLineBeforeItsCommand(string line, params string[] removed)
        {
            var folder = Path.Combine(this.directory, "Lib");
            TataraCommandTest.WriteLibrary(folder);
            var files = TataraCommandTest.Files(this.directory);
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(TataraCommand.Words(line.Replace("<lib>", Path.Combine(folder, "Lib.kimiproj"), StringComparison.Ordinal)), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            var texts = console.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(x => x.Contains(" was removed: ", StringComparison.Ordinal));
            Assert.Equal(removed.Select(x => x + " was removed: Kimi carries its toolchain."), texts);
            Assert.Equal(1, exit);
            Assert.Equal(string.Empty, stdout.ToString() + stderr);
            Assert.DoesNotContain("Project: ", console.Text, StringComparison.Ordinal);
            Assert.Equal(files, TataraCommandTest.Files(this.directory));
        }

        // The removal names only the removed options (C-447 N8): toolchain verify --Report <path> binds its option and writes its report
        // (scripts/build-kimi.ps1 reads it).
        [Fact]
        public async Task ToolchainVerifyStillBindsItsReport()
        {
            Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
            var report = Path.Combine(this.directory, "verify report.json");
            var product = TataraCommandTest.Unit(new());
            Environment.ExitCode = 0;
            await product.Execute(["toolchain", "verify", "--Report", report], product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(0, exit);
            using var record = JsonDocument.Parse(File.ReadAllText(report));
            Assert.Equal("passed", record.RootElement.GetProperty("status").GetString());
        }

        // test reports a removed option as its invalid option (Tatara B6b4, C-449 B1; IMPL 20.6.4: 2 for invalid options; 20.6.2: the
        // result document under --Format json, read in any spelling): the removal's text where test reports its errors, on the console
        // (standard error) or in the document, and no file written. The word after it is an input, so the input count is its own error
        // (SPEC 23.1.2; the owner's O-623 (a)), as for every other command.
        [Theory]
        [InlineData("--LlvmBin x", false)]
        [InlineData("--format json -llvmbin x", true)]
        public async Task ARemovedOptionIsAnInvalidTestOption(string options, bool json)
        {
            var folder = Path.Combine(this.directory, "Lib");
            TataraCommandTest.WriteLibrary(folder);
            var files = TataraCommandTest.Files(this.directory);
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(["test", Path.Combine(folder, "Lib.kimiproj"), .. TataraCommand.Words(options)], product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(2, exit);
            const string text = "--LlvmBin was removed: Kimi carries its toolchain.";
            const string inputs = "Test accepts one project, source, solution or directory input.";
            if (json)
            {
                using var document = JsonDocument.Parse(stdout.ToString());
                Assert.Equal(new[] { text, inputs }, document.RootElement.GetProperty("errors").EnumerateArray().Select(static x => x.GetString()!));
                Assert.Equal(2, document.RootElement.GetProperty("exitCode").GetInt32());
                Assert.DoesNotContain(text, console.Text + stderr, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(text + "\n" + inputs, console.Text.Trim());
                Assert.Equal(string.Empty, stderr.ToString());
            }

            Assert.Equal(files, TataraCommandTest.Files(this.directory));
        }

        // The one option table (KimiOptions; IMPL 20.3, 20.3.2, 20.5, 20.6.2; the owner's O-525, O-526 and O-527; PLAN G1236, G1237) at the
        // command line, on a Windows x64 library project with one test case: each row's exit code and a text of the stream it writes. test
        // reads the table as every command does (names in any case, with any dashes); an invalid option (unknown, outside its command's
        // rows, repeated, without its value or with a value outside its listed set) is reported on the console (standard error) where it
        // is read, each, before the command's work: by test with 2, by every other command with 1; --filter takes no option word as its value;
        // the default command and tatara take no option; a word of dashes alone is an input and an option after it is read; a quoted option
        // word is an option (a line's words unquote it, TataraCommand.Words, as the C runtime does a shell's); command names ignore case
        // (the Middle's R4). Every word after a command's name is its reader's (R9-M20): --help is an option no command takes, help an
        // input, which the synopsis takes or reports (IMPL 20.3, 20.3.1). A | word is a word like any other, as a value, an input or the
        // command word (the owner's O-627 (a)), and csp takes no option (IMPL 20.3: --debugwait is unknown).
        // On kimi's own line the first word, an input, is an unknown command beside the invalid options (IMPL 20.3; PLAN G1703); lsp is
        // one, since csp alone names the server and has no second name (DECISIONS Q132).
        // A command's usage check (build's --Manifest and --Native forms, restore's one input) is reported beside the invalid options,
        // over every value (SPEC 23.1.2; DECISIONS R9-M12): a word an unknown option leaves is an input restore counts (the owner's
        // O-623 (a)), and a repeated --Debug's later true is a Debug option with --Manifest.
        // On a report row, the console is the row's whole text and standard output the row's output (test's summary line); standard
        // error is empty in every row, since the console is the host's.
        // A word that is not well-formed UTF-16 (<D800>, a lone surrogate; G1624, O-593 (a)) is an invalid option named by its position:
        // test's document still reads --Format, nothing is stored, and check writes no document.
        [Theory]
        [InlineData("test <lib> --Format json --list", 0, "stdout", "\"operation\": \"list\"")]
        [InlineData("test <lib> --Format JSON --list", 0, "stdout", "\"operation\": \"list\"")]
        [InlineData("test <lib> --target <win> --list", 0, "stdout", "Lib.kimiproj::passes")]
        [InlineData("test <lib> -list", 0, "stdout", "Lib.kimiproj::passes")]
        [InlineData("test <lib> --list true", 2, "report", "Test accepts one project, source, solution or directory input.", "Selected 0; exit 2.")]
        [InlineData("test <lib> --Formats json --list", 2, "report", "Unknown option: --Formats\nTest accepts one project, source, solution or directory input.", "Selected 0; exit 2.")]
        [InlineData("test <lib> --bogus", 2, "report", "Unknown option: --bogus", "Selected 0; exit 2.")]
        [InlineData("test <lib> --filter --LlvmBin --list", 2, "report", "Missing value: --filter\n--LlvmBin was removed: Kimi carries its toolchain.", "Selected 0; exit 2.")]
        [InlineData("check <lib> --bogus", 1, "report", "Unknown option: --bogus")]
        [InlineData("check <lib> --Target=x", 1, "report", "Unknown option: --Target=x")]
        [InlineData("check <lib> --Target <win> --Target <win>", 1, "report", "Repeated option: --Target")]
        [InlineData("check <lib> --Debug true --debug false", 1, "report", "Repeated option: --Debug")]
        [InlineData("build <lib> --Format json", 1, "report", "Unknown option: --Format")]
        [InlineData("restore <lib> --Format json", 1, "report", "Unknown option: --Format\nRestore requires one .kimiproj input.")]
        [InlineData("restore <lib> --Debug true", 1, "report", "Unknown option: --Debug\nRestore requires one .kimiproj input.")]
        [InlineData("restore <lib> --locked true", 1, "report", "Unknown option: --locked\nRestore requires one .kimiproj input.")]
        [InlineData("build --Manifest m.link.json --Debug false --Debug true", 1, "report", "Repeated option: --Debug\nUse kimi build --Manifest <file> without source, project, target, debug or lock options; generation settings come from the manifest.")]
        [InlineData("build --Native n.link.json --Debug true --bogus", 1, "report", "Unknown option: --bogus\nkimi build --Native <Name.link.json> <input> is a native build's own child; the compiler starts it.")]
        [InlineData("check <lib> --Target --LlvmBin", 1, "report", "Missing value: --Target\n--LlvmBin was removed: Kimi carries its toolchain.")]
        [InlineData("check <lib> --Debug", 1, "report", "Missing value: --Debug")]
        [InlineData("check <lib> --Debug yes", 1, "report", "Invalid value: --Debug yes")]
        [InlineData("--Target x", 1, "report", "Unknown option: --Target")]
        [InlineData("bulid --Target x", 1, "report", "Unknown option: --Target\nUnknown command 'bulid'. Use kimi help to list the commands.")]
        [InlineData("tatara --Target x", 1, "report", "Unknown option: --Target\nUnexpected input: x. Use kimi help tatara.")]
        [InlineData("run <lib> -- --no-build", 1, "console", "Input not found")]
        [InlineData("check <lib> \"--Target\" <win>", 0, "console", "")]
        [InlineData("CHECK <lib>", 0, "console", "")]
        [InlineData("build --help", 1, "report", "Unknown option: --help")]
        [InlineData("test --help", 2, "report", "Unknown option: --help", "Selected 0; exit 2.")]
        [InlineData("csp --help", 1, "report", "Unknown option: --help")]
        [InlineData("toolchain help", 1, "report", "Unexpected input: help. Use kimi help toolchain.")]
        [InlineData("tatara Help", 1, "report", "Unexpected input: Help. Use kimi help tatara.")]
        [InlineData("csp help", 1, "report", "Unexpected input: help. Use kimi help csp.")]
        [InlineData("build help", 1, "console", "Input not found")]
        [InlineData("Default", 1, "console", "Unknown command 'Default'. Use kimi help to list the commands.")]
        [InlineData("check <lib> --Format |", 1, "report", "Invalid value: --Format |")]
        [InlineData("| build <lib>", 1, "console", "Unknown command '|'. Use kimi help to list the commands.")]
        [InlineData("--Target x | --Debug true", 1, "report", "Unknown option: --Target\nUnknown option: --Debug")]
        [InlineData("csp --ToolchainRoot x | y", 1, "report", "--ToolchainRoot was removed: Kimi carries its toolchain.\nUnexpected input: x. Use kimi help csp.\nUnexpected input: |. Use kimi help csp.\nUnexpected input: y. Use kimi help csp.")]
        [InlineData("lsp", 1, "report", "Unknown command 'lsp'. Use kimi help to list the commands.")]
        [InlineData("csp --debugwait true --bogus", 1, "report", "Unknown option: --debugwait\nUnknown option: --bogus\nUnexpected input: true. Use kimi help csp.")]
        [InlineData("test <lib> --list --allow-empty --Format json --filter Arith<D800>", 2, "stdout", "\"Invalid argument 7: not well-formed UTF-16\"")]
        [InlineData("test <lib> --list --results-dir R<D800>", 2, "report", "Invalid argument 4: not well-formed UTF-16", "Selected 0; exit 2.")]
        [InlineData("check <lib> --Format json --Target x<D800>", 1, "report", "Invalid argument 5: not well-formed UTF-16")]
        public async Task AnOptionIsReadByTheOneTable(string line, int expected, string stream, string text, string standardOutput = "")
        {
            var project = WriteTests(Path.Combine(this.directory, "Lib", "Lib.kimiproj"), string.Empty);
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                line = line.Replace("<lib>", project, StringComparison.Ordinal).Replace("<win>", TargetProfile.Windows.Target, StringComparison.Ordinal).Replace("<D800>", "\uD800", StringComparison.Ordinal);
                await product.Execute(TataraCommand.Words(line), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(expected, exit);
            Assert.Equal(string.Empty, stderr.ToString());
            if (stream == "report")
            {
                Assert.Equal(text, console.Text.TrimEnd());
                Assert.Equal(standardOutput, stdout.ToString().ReplaceLineEndings("\n").TrimEnd());
            }
            else
            {
                Assert.Contains(text, (stream == "stdout" ? stdout.ToString() : console.Text).ReplaceLineEndings("\n"), StringComparison.Ordinal);
            }
        }

        // A help request at the command word (help, -help or --help in any case, then a command's name or none; IMPL 20.3; R9-M20,
        // R9-M28) is answered by kimi's own command from the tables: the named command's usage (KimiOptions.Usage, its name ignoring
        // case), or every command's for no name, a name no command has or an option word; the words after the name are not read.
        // Standard output is the usage and a line end, standard error and the console are empty, no named command runs and the exit
        // code is 0.
        [Theory]
        [InlineData("help", "")]
        [InlineData("help build", "build")]
        [InlineData("--help", "")]
        [InlineData("HELP Build", "build")]
        [InlineData("--help build", "build")]
        [InlineData("help bogus", "")]
        [InlineData("help build extra", "build")]
        [InlineData("help --Target x", "")]
        public async Task AHelpRequestWritesTheUsage(string line, string command)
        {
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(TataraCommand.Words(line), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(0, exit);
            Assert.Equal(KimiOptions.Usage(command).ReplaceLineEndings("\n") + "\n", stdout.ToString().ReplaceLineEndings("\n"));
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(string.Empty, console.Text);
        }

        // A request's answer at the command word is written by kimi's own command in CommandExecution.Execute, as kimi alone's version
        // line is (IMPL 20.3; R9-M12, R9-M28; PLAN G1705): a standard output that fails at the answer's line ends the command's own
        // result as Faulted, one CheckFaulted_Kd without a location on the console, exit 1. Before G1705 the failing write of a request
        // (r1-r4) left Execute, and the process ended with the runtime's unhandled-exception code; kimi alone (r0) was already the
        // command's fault. The words after a request are not read (r2: no reader record), and neither stream holds anything.
        [Theory]
        [InlineData("", "Kimi (")]
        [InlineData("version", "Kimi (")]
        [InlineData("--Version --Target x", "Kimi (")]
        [InlineData("help", "kimi ")]
        [InlineData("HELP Build", "kimi build")]
        public async Task ARequestsFailingWriteIsTheCommandsFault(string line, string failingLine)
        {
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new FailingOutput { FailingLine = failingLine };
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(TataraCommand.Words(line), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(1, exit);
            Assert.Equal(1, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
            Assert.Contains(DiagnosticFaults.Describe(DiagnosticFault.Exception), console.Text, StringComparison.Ordinal);
            Assert.Contains("The host's console failed.", console.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Unknown option", console.Text, StringComparison.Ordinal);
            Assert.Equal(string.Empty, stdout.ToString());
            Assert.Equal(string.Empty, stderr.ToString());
        }

        // Standard output carries only a command's product, written by its owner, and every report goes to standard error through the
        // CLI's one console (the owner's O-584 (b): SPEC 23.3's rule made general; IMPL 20.3; R9-M25), on the CLI's own unit with its
        // production console: a run's Input error (p1) and, after its "Project: " line, its missing build (p2, on a host that runs the
        // Windows target), an unknown command (p9, and an empty first word, which names none); test's Input error beside its summary
        // (p10); check --Format json's document (g1); the version line of kimi alone (v1) and of a version request at the command word
        // (v2; v3, a dashed spelling in another case whose later words are not read; IMPL 20.3, R9-M28); a native build's protocol line
        // (n1). Each row: the exit code, the text each stream holds (escapes surround a colored report only when standard error is a
        // console) and absent from the other stream; an empty text, an empty stream.
        [Theory]
        [InlineData("run <dir>/missing.kimi", 1, "Input not found", "")]
        [InlineData("run --no-build <hello>", 1, "No built Application is available.", "")]
        [InlineData("bulid", 1, "Unknown command 'bulid'. Use kimi help to list the commands.", "")]
        [InlineData("\"\"", 1, "Unknown command ''. Use kimi help to list the commands.", "")]
        [InlineData("test <dir>/missing.kimi", 2, "Input not found", "Selected 0; exit 2.")]
        [InlineData("check <dir>/missing.kimi --Format json", 1, "", nameof(DiagnosticCode.ProjectLoadFailed_Kd))]
        [InlineData("", 0, "", "Kimi (<version>) by archi-Doc")]
        [InlineData("version", 0, "", "Kimi (<version>) by archi-Doc")]
        [InlineData("--Version --Target x", 0, "", "Kimi (<version>) by archi-Doc")]
        [InlineData("build --Native <dir>/missing.link.json <hello>", 1, "", "[\"Failure\",")]
        public async Task AReportIsWrittenToStandardErrorAndAProductToStandardOutput(string line, int expected, string report, string product)
        {
            Assert.SkipUnless(!line.Contains("--no-build", StringComparison.Ordinal) || TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var hello = Write(this.directory, "Hello");
            var unit = (CommandUnit.Product)new CommandUnit.Builder().Build();
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                line = line.Replace("<hello>", hello, StringComparison.Ordinal).Replace("<dir>", this.directory, StringComparison.Ordinal);
                await unit.Execute(TataraCommand.Words(line), unit.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(expected, exit);
            product = product.Replace("<version>", CompilerRelease.Version, StringComparison.Ordinal);
            foreach (var (text, stream, other) in new[] { (report, stderr.ToString(), stdout.ToString()), (product, stdout.ToString(), stderr.ToString()) })
            {
                if (text.Length == 0)
                {
                    Assert.Equal(string.Empty, stream);
                }
                else
                {
                    Assert.Contains(text, stream, StringComparison.Ordinal);
                    Assert.DoesNotContain(text, other, StringComparison.Ordinal);
                }
            }
        }

        // A report is colored only when standard error is a console (IMPL 20.3; R9-M25 as amended; PLAN G1666). Kimi.exe checks
        // CheckJsonOutputTest's Broken program with standard error redirected, as a file, a pipe or CI holds it: exit 1, and no escape
        // (U+001B) on standard error, in particular neither in the line of the record's code, which StandardErrorConsole writes (p1, the
        // project; s1, a solution listing it), nor in the logger's line for the solution's load, which the log formatter writes (s1).
        // Fail-before: the code was red (ESC[1m ESC[31m), and the logger's level tag and message were colored.
        [Theory]
        [InlineData("A.kimiproj")]
        [InlineData("S.kimisln", "S.kimisln' loaded")]
        public async Task ARedirectedStandardErrorHoldsNoEscape(string input, params string[] logged)
        {
            Write(this.directory, "A");
            File.WriteAllText(Path.Combine(this.directory, "A.kimi"), CheckJsonOutputTest.Broken);
            File.WriteAllText(Path.Combine(this.directory, "S.kimisln"), "Projects={\"A.kimiproj\"}");
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Kimi.exe" : "Kimi"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = this.directory,
            };
            start.ArgumentList.Add("check");
            start.ArgumentList.Add(Path.Combine(this.directory, input));
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var stderr = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await stdout;
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, process.ExitCode);
            foreach (var text in logged.Prepend(nameof(DiagnosticCode.TransferRequired_Kd)))
            {
                Assert.DoesNotContain("\u001b", Assert.Single(stderr.Split('\n'), x => x.Contains(text, StringComparison.Ordinal)), StringComparison.Ordinal);
            }

            Assert.DoesNotContain("\u001b", stderr, StringComparison.Ordinal);
        }

        // The first word alone names the command (IMPL 20.3; R9-M28): with the environment variable Command (the one SimpleCommandLine's
        // parser read) naming check, a line without a command's name is kimi's, so its first word, a project check accepts, is an unknown
        // command (exit 1); check does not run.
        [Fact]
        public async Task NoEnvironmentVariableNamesTheCommand()
        {
            var project = WriteTests(Path.Combine(this.directory, "Lib", "Lib.kimiproj"), string.Empty);
            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            const string name = "Command";
            var command = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, "check");
            try
            {
                Environment.ExitCode = 0;
                await product.Execute([project], product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Environment.SetEnvironmentVariable(name, command);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(1, exit);
            Assert.Contains($"Unknown command '{project}'. Use kimi help to list the commands.", console.Text, StringComparison.Ordinal);
        }

        // kimi test's selection (IMPL 20.6.4: "2: invalid options, settings or selection"): a missing input and a solution file nested
        // deeper than the configuration reader reads (the file's failure, never the runner's 3).
        [Theory]
        [InlineData("missing input")]
        [InlineData("deep solution")]
        public async Task ATestSelectionFailureReturns2(string origin)
        {
            var kimigayo = new Kimigayo(new DiagnosticContractTest.DiagnosticConsole());
            var input = Path.Combine(this.directory, "missing.kimi");
            if (origin == "deep solution")
            {
                input = Path.Combine(this.directory, "Deep.kimisln");
                File.WriteAllText(input, "Projects = " + new string('{', 200) + new string('}', 200));
            }

            Environment.ExitCode = 0;
            await new TestCommand(kimigayo, new Solution(kimigayo)).Execute([input], TestContext.Current.CancellationToken);
            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(2, exit);
        }

        // SPEC 23.2.3 (IMPL 20.6.1, 20.6.4; PLAN G1621): a selected unit that does not load is a failed unit: its record and one errors
        // entry, exit 2, and every loaded project is still prepared (B's own entry); no case runs. The text report prints the errors
        // entries on the console (standard error) after every record, so they are its last lines, each once (R9-M25).
        [Fact]
        public async Task AFailedUnitDoesNotKeepTheOtherProjectsFromPreparation()
        {
            File.WriteAllText(Path.Combine(this.directory, "B.kimi"), "func f( => ()");
            var input = Path.Combine(this.directory, "S.kimisln");
            File.WriteAllText(input, "Projects={\"A.kimi\" \"B.kimi\"}");
            var console = new DiagnosticContractTest.DiagnosticConsole();
            var kimigayo = new Kimigayo(console);
            using var stdout = new StringWriter();
            var (exit, stderr) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), ["--Target", TargetProfile.Windows.Target, input], stdout, TestContext.Current.CancellationToken);
            Assert.Equal(2, exit);
            string[] entries = ["Every selected project must load successfully.", "Test semantic verification failed: B"];
            var lines = console.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(entries, lines[^2..]);
            Assert.All(entries, entry => Assert.Single(lines, x => x == entry));
            Assert.Equal(string.Empty, stderr);
            Assert.Contains("Source file not found: " + Path.Combine(this.directory, "A.kimi"), console.Text, StringComparison.Ordinal);
        }

        // kimi test's failures (IMPL 20.6.4; DECISIONS R9-M12; PLAN G1012), the expected outcome first. Exit 2 with its message: an empty
        // selection (O2); two projects with one identity, the later one's line, the loop going on to the next project, whose case is
        // listed (O3); an empty --results-dir, an option error at Parse before any project is prepared, also where no run follows (O5,
        // O5b); a project file the load cannot read, its reason through the service (L1, PLAN G1010). Exit 3 with its message: a results
        // directory that cannot be created, a file in its place (R1, the runner's storage), on a host that runs its Windows target, since
        // the host rule comes before the run directory (TestRefusesATargetThisHostDoesNotRunAfterListing).
        // Exit 2, the command's own fault (DIAGNOSTICS rule 9): one CheckFaulted_Kd rendered and its code and message as the result's one
        // errors entry, for the host's console throwing at the "Project: " line (F1, in text and in the document) and at the native
        // build's "Built: " report (F2). No production seam: the console is the host's. The text report prints its entries on the
        // console (standard error; Entries), and nothing reaches standard error past it.
        [Theory]
        [InlineData("project", 2, "No test cases match the selection.", "--list", "--filter", "zzz")]
        [InlineData("identity", 2, "B: Conflicting project identity; configure distinct TestProjectId values: Same", "--list")]
        [InlineData("project", 2, "Invalid path: '': ", "--results-dir", "")]
        [InlineData("project", 2, "Invalid path: '': ", "--list", "--results-dir", "")]
        [InlineData("project", 2, "Invalid path: '': ", "--allow-empty", "--filter", "zzz", "--results-dir", "")]
        [InlineData("unreadable", 2, "Every selected project must load successfully.", "--list")]
        [InlineData("results file", 3, null)]
        [InlineData("Project: ", 2, null, "--list")]
        [InlineData("Project: ", 2, null, "--list", "--format", "json")]
        [InlineData("Built: ", 2, null)]
        public async Task TestFailsByItsInputItsRunnerOrItsOwnFault(string origin, int expected, string? message, params string[] options)
        {
            Assert.SkipUnless(origin != "Built: " || Repository.NativeBuilds, Repository.NoNativeBuilds);
            Assert.SkipUnless(origin != "results file" || TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), origin == "identity" ? "TestProjectId = \"Same\"\n" : string.Empty);
            if (origin == "identity")
            {
                WriteTests(Path.Combine(this.directory, "B", "B.kimiproj"), "TestProjectId = \"Same\"\n");
                WriteTests(Path.Combine(this.directory, "C", "C.kimiproj"), string.Empty);
                input = Path.Combine(this.directory, "S.kimisln");
                File.WriteAllText(input, "Projects = { \"A/A.kimiproj\", \"B/B.kimiproj\", \"C/C.kimiproj\" }\n");
            }
            else if (origin == "results file")
            {
                options = ["--results-dir", Path.Combine(this.directory, "A", "tests.kimi")];
            }

            using var held = origin == "unreadable" ? new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            var console = new DiagnosticContractTest.DiagnosticConsole { LineAction = origin.EndsWith(": ", StringComparison.Ordinal) ? (origin, DiagnosticContractTest.DiagnosticConsole.Fail) : null };
            var kimigayo = new Kimigayo(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await new TestCommand(kimigayo, new Solution(kimigayo)).Execute([input, .. options], TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(expected, exit);
            using var document = options.Contains("json") ? JsonDocument.Parse(stdout.ToString()) : null;
            var errors = document?.RootElement.GetProperty("errors").EnumerateArray().Select(x => x.GetString()!).ToArray() ?? Entries(console.Text);
            Assert.Equal(string.Empty, stderr.ToString());
            if (origin.EndsWith(": ", StringComparison.Ordinal))
            {
                Assert.Equal(document is null ? 3 : 2, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length); // The record, and the text report's entry.
                Assert.Equal(nameof(DiagnosticCode.CheckFaulted_Kd) + ": " + DiagnosticFaults.MessagePrefix + DiagnosticFaults.Describe(DiagnosticFault.Exception), Assert.Single(errors));
            }
            else
            {
                Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), console.Text, StringComparison.Ordinal);
                Assert.StartsWith(message ?? string.Empty, errors[0], StringComparison.Ordinal);
                Assert.True(message is null || errors.Length == 1);
            }

            Assert.True(message?.StartsWith("Invalid path", StringComparison.Ordinal) != true || console.Text.Trim() == errors[0], console.Text);
            Assert.Equal(origin == "unreadable", console.Text.Contains("' could not be loaded: ", StringComparison.Ordinal));
            Assert.Equal(origin == "identity", stdout.ToString().Contains(" C.kimiproj::passes", StringComparison.Ordinal));
        }

        // kimi test's result step (IMPL 20.6.4; DECISIONS R9-M12; PLAN G1012) stores the result, the runner's step (3), and then reports
        // it; the report's fault is the command's (SPEC 23.2.2: Faulted; 2). Each independent fault adds its own CheckFaulted_Kd (SPEC
        // 23.1.2), and the code is IMPL 20.6.4's first applicable of 130, 3, 2, 1. The host's standard output fails at its line: the
        // listing's summary (r1); the JSON document (j1: the JSON report's own fault, 2, never storage's 3); a passing run's summary after
        // storage, whose result keeps the run's own exit code and errors (n1); after the host's console failed at the "Project: " line, a
        // second record (c1); a cancelled listing (t130); a results directory that names a file (t3). Each row: the exit, one record per
        // fault in the Kimigayo console and none on standard output, and the report's own errors entry printed nowhere, while the text
        // report prints the others (c1's first fault, t3's storage messages naming the results path) on the console (Entries), and
        // nothing on standard error. A failed record is its own fault (PLAN G1650): the console fails at the "Project: " line and again at
        // that fault's record, while standard output does not fail (f2: two entries, both printed, and the second fault's record rendered;
        // fail-before, the record's failure left the command). An OperationCanceledException the run's token did not cause is a fault as
        // any other (k2, c1's twin; fail-before 130). No production seam: the console is the host's, and the text report prints the other
        // entries there.
        [Theory]
        [InlineData("listing", "Selected ", 2, 1, "--list")]
        [InlineData("document", "{", 2, 1, "--list", "--format", "json")]
        [InlineData("run", "Selected ", 2, 1)]
        [InlineData("Project: ", "Selected ", 2, 2, "--list")]
        [InlineData("cancelled", "Selected ", 130, 1, "--list")]
        [InlineData("results file", "Selected ", 3, 1)]
        [InlineData("record", null, 2, 2, "--list")]
        [InlineData("not the token's", "Selected ", 2, 2, "--list")]
        public async Task TestRecordsEachIndependentFaultOfItsResultStep(string origin, string? failingLine, int expected, int faults, params string[] options)
        {
            Assert.SkipUnless(origin != "run" || Repository.NativeBuilds, Repository.NoNativeBuilds);
            Assert.SkipUnless(origin != "results file" || TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            if (origin == "results file")
            {
                options = ["--results-dir", Path.Combine(this.directory, "A", "tests.kimi")];
            }

            var console = new DiagnosticContractTest.DiagnosticConsole();
            console.LineAction = origin switch
            {
                "Project: " => (origin, DiagnosticContractTest.DiagnosticConsole.Fail),
                "record" => ("Project: ", () =>
                {
                    console.LineAction = (nameof(DiagnosticCode.CheckFaulted_Kd), DiagnosticContractTest.DiagnosticConsole.Fail); // The fault's record.
                    DiagnosticContractTest.DiagnosticConsole.Fail();
                }),
                "not the token's" => ("Project: ", () => throw new OperationCanceledException("The host's console failed.")),
                _ => null,
            };
            var kimigayo = new Kimigayo(console);
            using var stdout = new FailingOutput { FailingLine = failingLine };
            var (exit, stderr) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input, .. options], stdout, origin == "cancelled" ? new(true) : TestContext.Current.CancellationToken);

            Assert.Equal(expected, exit);
            Assert.Equal(string.Empty, stderr);
            Assert.Equal((2 * faults) - 1, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1); // Each rendered record, and each printed entry.
            Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), stdout.ToString(), StringComparison.Ordinal);
            var errors = Entries(console.Text);
            Assert.Equal(failingLine is null ? faults : faults - 1, errors.Count(x => x.StartsWith(nameof(DiagnosticCode.CheckFaulted_Kd), StringComparison.Ordinal)));
            Assert.Equal(origin is "Project: " or "results file" or "record" or "not the token's", errors.Length != 0);
            Assert.Equal(origin == "results file", console.Text.Contains(Path.Combine(this.directory, "A", "tests.kimi"), StringComparison.Ordinal));
            Assert.Equal(origin is "listing" or "run" or "results file", stdout.ToString().Contains(" A.kimiproj::passes", StringComparison.Ordinal));
            if (origin == "run")
            {
                Assert.StartsWith("PASS ", stdout.ToString(), StringComparison.Ordinal);
                var run = Assert.Single(Directory.GetDirectories(Path.Combine(this.directory, "A", "bin", "test-results")));
                using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(run, "result.json")));
                Assert.Equal(0, document.RootElement.GetProperty("exitCode").GetInt32());
                Assert.Equal(0, document.RootElement.GetProperty("errors").GetArrayLength());
                Assert.True(File.Exists(Path.Combine(run, ".kimi-test-run")));
                Assert.False(File.Exists(Path.Combine(run, ".active")));
                Assert.Empty(Directory.GetFiles(run, "*.std*")); // A passing case's logs are dropped.
            }
        }

        // Result retention's failure names the result root and the failure's type, never an entry it listed, which no read point checks
        // (DECISIONS R9-M12; O-593 (a); PLAN G1720): over 11 marked runs, the oldest holding `name`, Prune fails at its deletion (a
        // read-only file) or at its sizing (a subdirectory whose listing is denied) with one IOException, "<root>
        // (UnauthorizedAccessException)", and no inner exception; RunnerFailed prefixes it with "Result retention failed: " as every
        // runner step's. `Zq` is the well-formed twin. Fail-before: the runtime's UnauthorizedAccessException, which names `name` (the
        // file's name, the subdirectory's full path). No production seam.
        [Theory]
        [InlineData("Zq<D800>", "deletion")]
        [InlineData("Zq", "deletion")]
        [InlineData("Zq<D800>", "sizing")]
        [InlineData("Zq", "sizing")]
        [SupportedOSPlatform("windows")]
        public void RetentionNamesItsRootNeverAnEntryItListed(string name, string step)
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "A read-only file and an access rule fail a delete and a listing on Windows.");
            name = name.Replace("<D800>", "\uD800", StringComparison.Ordinal);
            var root = Path.Combine(this.directory, "results");
            Action? allow = null;
            try
            {
                for (var i = 0; i < 11; i++)
                {
                    var run = Directory.CreateDirectory(Path.Combine(root, "run-" + Guid.NewGuid().ToString("N")));
                    Store(run, DateTime.UtcNow.AddDays(i - 30));
                    if (i == 0 && step == "deletion")
                    {
                        File.WriteAllText(Path.Combine(run.FullName, name), "x");
                        File.SetAttributes(Path.Combine(run.FullName, name), FileAttributes.ReadOnly);
                    }
                    else if (i == 0)
                    {
                        allow = TestFolder.Deny(run.CreateSubdirectory(name), FileSystemRights.ListDirectory);
                    }
                }

                var failure = Assert.Throws<IOException>(() => TestResultStore.Prune(root));
                Assert.Equal(root + " (UnauthorizedAccessException)", failure.Message);
                Assert.DoesNotContain(name, failure.Message, StringComparison.Ordinal);
                Assert.Null(failure.InnerException);
            }
            finally
            {
                allow?.Invoke();
                foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(entry, FileAttributes.Normal);
                }
            }
        }

        // Retention goes by the time at which a run stored its result, the youngest stay (PLAN G4369): of eleven runs, the one that began first
        // and stored last stays, as the long run does that ten short ones passed, and the one that stored first goes, though its folder is the
        // youngest. Fail-before: the long run's folder, the oldest, was deleted, by that run itself, which then printed its path.
        [Fact]
        public void RetentionGoesByTheTimeOfStorage()
        {
            var root = Path.Combine(this.directory, "results");
            var now = DateTime.UtcNow;
            var runs = new DirectoryInfo[11];
            for (var i = 0; i < runs.Length; i++)
            {
                runs[i] = Directory.CreateDirectory(Path.Combine(root, "run-" + Guid.NewGuid().ToString("N")));
                Store(runs[i], now.AddMinutes(-i)); // The first stored last,
                runs[i].CreationTimeUtc = now.AddMinutes(i - 60); // and began first.
            }

            TestResultStore.Prune(root);
            Assert.Equal(runs[..^1].Select(static x => x.FullName).Order(StringComparer.Ordinal), Directory.GetDirectories(root).Order(StringComparer.Ordinal));
        }

        // Prune deletes the folder of a run that did not come to store its result, as it does a finished run's, and nothing else: each row is one
        // folder older than ten finished runs. A run holds `.active` while it runs (`held`; `held by an older kimi`, which shares nothing), and
        // its process's end lets it go: `killed` (by the mark, and by the name alone, as an older kimi leaves it: the mark comes last). Another
        // tool's folder may have an `.active` of its own, and one whose `.active` cannot be opened counts as a run's that goes on. Fail-before:
        // the two killed rows stayed, since the file's existence counted. No production seam.
        [Theory]
        [InlineData("killed, marked", false)]
        [InlineData("killed", false)]
        [InlineData("finished", false)]
        [InlineData("held", true)]
        [InlineData("held by an older kimi", true)]
        [InlineData("another tool's", true)]
        [InlineData("another tool's, 32 letters", true)]
        [InlineData("no mark and no .active", true)]
        [InlineData("read-only", true)]
        public void RetentionPrunesARunThatWasKilled(string origin, bool stays)
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Another handle's hold and a read-only file fail an open on Windows.");
            var root = Path.Combine(this.directory, "results");
            var name = origin switch { "another tool's" => "fold1", "another tool's, 32 letters" => new('x', 32), _ => Guid.NewGuid().ToString("N") };
            var folder = Directory.CreateDirectory(Path.Combine(root, "run-" + name));
            var active = Path.Combine(folder.FullName, ".active");
            if (origin is not ("finished" or "no mark and no .active"))
            {
                File.WriteAllText(active, string.Empty);
                File.SetLastWriteTimeUtc(active, DateTime.UtcNow.AddDays(-30));
            }

            if (origin is "finished" or "killed, marked" or "held" or "read-only")
            {
                Store(folder, DateTime.UtcNow.AddDays(-30));
            }

            if (origin == "read-only")
            {
                File.SetAttributes(active, FileAttributes.ReadOnly);
            }

            for (var i = 0; i < 10; i++)
            {
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "run-" + Guid.NewGuid().ToString("N"))).FullName, ".kimi-test-run"), "1");
            }

            using (origin.StartsWith("held", StringComparison.Ordinal) ? new FileStream(active, FileMode.Open, FileAccess.ReadWrite, origin == "held" ? FileShare.Delete : FileShare.None) : null)
            {
                TestResultStore.Prune(root);
            }

            Assert.Equal((stays, stays ? 11 : 10), (Directory.Exists(folder.FullName), Directory.GetDirectories(root).Length));
            if (origin == "read-only")
            {
                File.SetAttributes(active, FileAttributes.Normal);
            }
        }

        // A run that cannot store its result leaves its `.active`, held by nobody, and no mark, so that a later run prunes the folder as a killed
        // run's: a folder stands in the result file's place, made at the build's last line. Fail-before: no `.active` and no mark, so it stayed for
        // good. A run that stores it leaves the mark alone (TestRecordsEachIndependentFaultOfItsResultStep's run row). No production seam.
        [Fact]
        public async Task ARunThatCannotStoreItsResultLeavesItsActiveFile()
        {
            Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
            Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            var results = Path.Combine(this.directory, "A", "bin", "test-results");
            var console = new DiagnosticContractTest.DiagnosticConsole
            {
                LineAction = ("Built: ", () => Directory.CreateDirectory(Path.Combine(Assert.Single(Directory.GetDirectories(results)), "result.json"))),
            };
            var kimigayo = new Kimigayo(console);
            using var stdout = new StringWriter();
            var (exit, _) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input], stdout, TestContext.Current.CancellationToken);

            Assert.Equal(3, exit);
            Assert.StartsWith("Result persistence failed: ", Assert.Single(Entries(console.Text)), StringComparison.Ordinal);
            var run = Assert.Single(Directory.GetDirectories(results));
            Assert.False(File.Exists(Path.Combine(run, ".kimi-test-run")));
            Assert.True(File.Exists(Path.Combine(run, ".active")));
            Directory.SetCreationTimeUtc(run, DateTime.UtcNow.AddDays(-30));
            for (var i = 0; i < 10; i++)
            {
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(results, "run-" + Guid.NewGuid().ToString("N"))).FullName, ".kimi-test-run"), "1");
            }

            TestResultStore.Prune(results);
            Assert.False(Directory.Exists(run));
        }

        // IMPL 20.6.4: a cancelled run returns 130, the first applicable code, on every path, decided once by the result step before the
        // not-started reasons, so a selected case that did not start reads "cancelled" (DECISIONS R9-M12; PLAN G1650). Each row cancels
        // where nothing after it observes the token: at the host rule's record, which returns with 2 (h2); before an Input error, whose
        // catch gives 2 (i2); at a test source's Warning, the last project's preparation record, before a run directory that cannot be
        // made because a file holds its place, a return with 3 (r3, on a host that runs its Windows target). Each keeps its own errors
        // entry, in the document and the process alike. Fail-before: 2, 2 and 3, a not-started case reading verificationOrBuildFailed (h2)
        // or runnerStopped (r3). No production seam: the console is the host's.
        [Theory]
        [InlineData("host rule", "This host does not run the test target: A")]
        [InlineData("input", "Input not found: ")]
        [InlineData("results file", "")]
        public async Task TestReturns130WhenCancelledOnEveryExit(string origin, string entry)
        {
            Assert.SkipUnless(origin != "results file" || TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            var sources = Path.Combine(this.directory, "A", "tests.kimi");
            string[] options = ["--format", "json"];
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var console = new DiagnosticContractTest.DiagnosticConsole();
            switch (origin)
            {
                case "host rule":
                    File.WriteAllText(input, File.ReadAllText(input).Replace(TargetProfile.Windows.Target, "x86_64-unknown-linux-musl", StringComparison.Ordinal));
                    console.LineAction = (nameof(DiagnosticCode.Unsupported_Kd), cancellation.Cancel);
                    break;
                case "input":
                    input = Path.Combine(this.directory, "missing.kimi");
                    cancellation.Cancel();
                    break;
                default:
                    File.AppendAllText(sources, "func f() => 42\n");
                    options = [.. options, "--results-dir", sources];
                    console.LineAction = (nameof(DiagnosticCode.DiscardedValue_Kd), cancellation.Cancel);
                    break;
            }

            var kimigayo = new Kimigayo(console);
            using var stdout = new StringWriter();
            var (exit, stderr) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input, .. options], stdout, cancellation.Token);

            Assert.True(cancellation.IsCancellationRequested);
            Assert.Equal(130, exit);
            Assert.Equal(string.Empty, stderr);
            using var document = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(130, document.RootElement.GetProperty("exitCode").GetInt32());
            Assert.StartsWith(entry, document.RootElement.GetProperty("errors")[0].GetString()!, StringComparison.Ordinal);
            Assert.Equal(origin == "results file", document.RootElement.GetProperty("errors")[0].GetString()!.Contains(sources, StringComparison.Ordinal));
            string?[] reasons = origin == "input" ? [] : ["cancelled"];
            Assert.Equal(reasons, document.RootElement.GetProperty("cases").EnumerateArray().Select(static x => x.GetProperty("notStartedReason").GetString()));
        }

        // A runner failure ends only its case (IMPL 20.6.4; the owner's O-592; DECISIONS R9-M12; PLAN G1622): `first` and `second` each
        // break their result channel (BrokenChannel), each its own runner failure (IMPL 20.6.3: 3), and `third` still runs and passes,
        // whatever --jobs is: exit 3, no CheckFaulted_Kd and no errors entry. When the runner reads a frame decides its case's termination,
        // so it is not asserted. Fail-before, on every timing: the summary was (3, 0, 1) with --no-parallel and (3, 0, 2) with --jobs 2,
        // `third` notStarted with runnerStopped. No production seam.
        [Theory]
        [InlineData("--no-parallel")]
        [InlineData("--jobs", "2")]
        public async Task ARunnerFailureEndsOnlyItsCase(params string[] options)
        {
            Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
            Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            File.WriteAllText(Path.Combine(this.directory, "A", "tests.kimi"), BrokenChannel);
            var console = new DiagnosticContractTest.DiagnosticConsole();
            var kimigayo = new Kimigayo(console);
            using var stdout = new StringWriter();
            var (exit, stderr) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input, "--format", "json", .. options], stdout, TestContext.Current.CancellationToken);

            Assert.Equal(3, exit);
            Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), console.Text + stderr, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(0, document.RootElement.GetProperty("errors").GetArrayLength());
            var summary = document.RootElement.GetProperty("summary");
            Assert.Equal((3, 1, 2), (summary.GetProperty("selected").GetInt32(), summary.GetProperty("passed").GetInt32(), summary.GetProperty("failed").GetInt32()));
            var cases = document.RootElement.GetProperty("cases").EnumerateArray().ToDictionary(static x => x.GetProperty("name").GetString()!);
            foreach (var name in new[] { "first", "second" })
            {
                Assert.True(cases[name].GetProperty("started").GetBoolean());
                Assert.Contains("Invalid test frame length.", cases[name].GetProperty("managementErrors").EnumerateArray().Select(static x => x.GetString()));
            }

            var third = cases["third"];
            Assert.Equal(
                (true, "normal", JsonValueKind.Null, 0),
                (third.GetProperty("started").GetBoolean(), third.GetProperty("termination").GetString(), third.GetProperty("notStartedReason").ValueKind, third.GetProperty("managementErrors").GetArrayLength()));
        }

        // IMPL 20.6.3, SPEC 22.5.1: a test that Aborts says where, in the text and in the result, whatever Aborted: a division behind a call, a drop, a
        // static's first use, a Kimi operation (the user's call), a message (beside its failure), a dependency (its source named within its own
        // project). The place is the one in standard error, where a name outside ASCII stands escaped. A failed $require has its line among the
        // failures and its place in the result; a passing case has none.
        [Theory]
        [InlineData("O0")]
        [InlineData("O2")]
        public async Task AnAbortedTestSaysWhere(string optimization)
        {
            Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
            Assert.SkipUnless(TargetProfile.Host == TargetProfile.Windows, "The run needs a host that runs the Windows target.");
            var input = WriteTests(
                Path.Combine(this.directory, "Shop", "Shop.kimiproj"),
                $"Optimization = \"{optimization}\"\nDependencies = {{ Lib = {{ PackageId = \"lib\", PackageVersion = \"1\", Project = \"../Lib/Lib.kimiproj\" }} }}\nTest = {{ Timeout = \"10m\" }}\n"); // No case loops; a busy machine starts one late.
            File.WriteAllText(Path.Combine(this.directory, "Shop", "テスト.kimi"), Aborting);
            File.WriteAllText(Path.Combine(this.directory, "Shop", "tests.kimi"), AbortingTests);
            Directory.CreateDirectory(Path.Combine(this.directory, "Lib"));
            File.WriteAllText(Path.Combine(this.directory, "Lib", "Lib.kimiproj"), $"Targets = {{ \"{TargetProfile.Windows.Target}\" }}\nOutputKind = \"Library\"\nPackageId = \"lib\"\nPackageVersion = \"1\"\n");
            File.WriteAllText(Path.Combine(this.directory, "Lib", "tests.kimi"), "public group Api\n    public func share(value: i32, parts: i32) -> i32\n        return value / parts\n");
            var console = new DiagnosticContractTest.DiagnosticConsole();
            var kimigayo = new Kimigayo(console);
            await new RestoreCommand(kimigayo).Execute([input], TestContext.Current.CancellationToken);
            using var stdout = new StringWriter();
            var (exit, _) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input], stdout, TestContext.Current.CancellationToken);

            Assert.True(exit == 1, console.Text + stdout);
            var lines = stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(
                [
                    "FAIL Shop.kimiproj::a_calls (abort, failures=0)", "  テスト.kimi:6:16: Abort",
                    "FAIL Shop.kimiproj::b_drops (abort, failures=0)", "  テスト.kimi:11:13: Abort",
                    "FAIL Shop.kimiproj::c_initializes (abort, failures=0)", "  テスト.kimi:13:29: Abort",
                    "FAIL Shop.kimiproj::d_indexes (abort, failures=0)", "  tests.kimi:14:13: Abort",
                    "FAIL Shop.kimiproj::e_tells (abort, failures=1)", "  tests.kimi:16:19: 1 == 2", "  tests.kimi:16:44: Abort",
                    "FAIL Shop.kimiproj::f_depends (abort, failures=0)", "  tests.kimi:3:16: Abort",
                    "FAIL Shop.kimiproj::g_requires (requireAbort, failures=1)", "  tests.kimi:20:22: 1 == 2",
                    "PASS Shop.kimiproj::h_passes (normal, failures=0)",
                ],
                lines.Where(static x => x.StartsWith("FAIL", StringComparison.Ordinal) || x.StartsWith("PASS", StringComparison.Ordinal) || x.Contains(".kimi:", StringComparison.Ordinal)));
            using var document = JsonDocument.Parse(File.ReadAllText(lines.Single(static x => x.StartsWith("Results: ", StringComparison.Ordinal))["Results: ".Length..]));
            var cases = document.RootElement.GetProperty("cases").EnumerateArray().ToArray();
            (string?, int, int)?[] places = [("テスト.kimi", 6, 16), ("テスト.kimi", 11, 13), ("テスト.kimi", 13, 29), ("tests.kimi", 14, 13), ("tests.kimi", 16, 44), ("tests.kimi", 3, 16), ("tests.kimi", 20, 22), null];
            Assert.Equal(places, cases.Select(static x => x.GetProperty("terminationLocation") is { ValueKind: JsonValueKind.Object } place ? (place.GetProperty("file").GetString(), place.GetProperty("line").GetInt32(), place.GetProperty("column").GetInt32()) : ((string?, int, int)?)null));
            Assert.Equal(["body", "cleanup", "initialization", "body", "body", "body", "body", null], cases.Select(static x => x.GetProperty("terminationPhase").GetString()));
            Assert.Equal(places[..6], cases[..6].Select(static x => ((string?, int, int)?)SourceLocationTable.Read(File.ReadAllText(x.GetProperty("stderr").GetString()!).Split(": abort ")[0])));

            // Where no failure is kept, the place of a failed $require is told as any other.
            using var bare = new StringWriter();
            await Test(new TestCommand(kimigayo, new Solution(kimigayo)), [input, "--case-diagnostic-count", "0"], bare, TestContext.Current.CancellationToken);
            Assert.Contains($"g_requires (requireAbort, failures=1){Environment.NewLine}  tests.kimi:20:22: Abort{Environment.NewLine}", bare.ToString(), StringComparison.Ordinal);
        }

        // The result step's fault is rendered on standard error (DIAGNOSTICS §7; PLAN G1012) through the CLI's console,
        // StandardErrorConsole, which writes through Console.Error (s1; R9-M25): the console alone keeps the record off standard output.
        [Fact]
        public async Task TheResultStepRendersItsFaultOnStandardError()
        {
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            var kimigayo = new Kimigayo(new StandardErrorConsole());
            using var stdout = new FailingOutput { FailingLine = "Selected " };
            var (exit, stderr) = await Test(new TestCommand(kimigayo, new Solution(kimigayo)), ["--list", input], stdout, TestContext.Current.CancellationToken);

            Assert.Equal(2, exit);
            Assert.Equal(1, stderr.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
            Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), stdout.ToString(), StringComparison.Ordinal);
        }

        // The Tatara plan's B7b8 (IMPL 20.6.1, 20.6.4: 2; design row 19's test half, notes D1): a test project for a target this host does
        // not run is listed (nothing runs), and its run is refused after preparation, before the run directory and any generation or
        // native build: the location-only Unsupported_Kd at the project, one errors entry naming the project, exit 2, no bin\ directory.
        // Fail-before: both rows are preparation's "Testing requires a configured Windows x64 target.", exit 2; the errors entry, commit 2's
        // empty errors (C-575 N2). x86_64-unknown-none alike (the Tatara plan's B9g, design row 13; every host): fail-before (B9b's
        // membership line), both rows stopped at preparation, the location-only Unsupported_Kd at the project, nothing listed, exit 2.
        [Theory]
        [InlineData("x86_64-unknown-linux-musl", true)]
        [InlineData("x86_64-unknown-linux-musl", false)]
        [InlineData("x86_64-unknown-none", true)]
        [InlineData("x86_64-unknown-none", false)]
        public async Task TestRefusesATargetThisHostDoesNotRunAfterListing(string target, bool list)
        {
            var input = WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), string.Empty);
            File.WriteAllText(input, File.ReadAllText(input).Replace(TargetProfile.Windows.Target, target, StringComparison.Ordinal));
            var console = new DiagnosticContractTest.DiagnosticConsole();
            var kimigayo = new Kimigayo(console);
            var (output, error) = (Console.Out, Console.Error);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await new TestCommand(kimigayo, new Solution(kimigayo)).Execute(list ? ["--list", input] : [input], TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(list ? 0 : 2, exit);
            Assert.Contains("::passes", stdout.ToString(), StringComparison.Ordinal); // Listed, or reported NOT STARTED by the run.
            Assert.Equal(!list, stdout.ToString().Contains("NOT STARTED ", StringComparison.Ordinal));
            Assert.Equal(!list, console.Text.Contains(nameof(DiagnosticCode.Unsupported_Kd), StringComparison.Ordinal));
            const string entry = "This host does not run the test target: A"; // The result's one errors entry (C-575 N2), the console's last line.
            var lines = console.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(list ? 0 : 1, lines.Count(x => x == entry));
            Assert.True(list || lines[^1] == entry, console.Text);
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.False(Directory.Exists(Path.Combine(this.directory, "A", "bin")));
        }

        // Host text that is not well-formed UTF-16 (<D800>, a lone surrogate; G1624, O-593 (a); IMPL 20.3, 20.3.1, 20.6.4) fails where it
        // is read, on a host whose names hold one: a project or solution file name a selected directory lists is the selection's Input
        // error (check: Blocked, exit 1; test: its errors line, exit 2, where the test identity's normalization faulted); an existing
        // input path is an invalid option by its position; the invocation directory is the selection's Input error, and build --Native's
        // input and pair made full from it are the command's (IMPL 20.3; O-593 (a)'s third read point), and test's --results-dir made
        // full from it is collected with test's invalid options (SPEC 23.1.2; DECISIONS R9-M29); the temporary directory (TMP, TEMP) is
        // the runner's first step (3), before the run directory, so nothing is stored. Each row's twin without <D800> passes, except
        // build --Native's, which keeps the missing pair's failure ([Failure, ...], exit 1), and test --bogus's, which keeps its unknown
        // option (exit 2). Files ("|" between two): a .kimiproj is a library with one passing case, a .kimisln names P.kimiproj.
        [Theory]
        [InlineData("check --Format json <root>/P", "P/P<D800>.kimiproj", null, null, 1, "Directory lists a file name that is not well-formed UTF-16: ")]
        [InlineData("check --Format json <root>/P", "P/P.kimiproj", null, null, 0, null)]
        [InlineData("check --Format json <root>/P", "P/S<D800>.kimisln|P/P.kimiproj", null, null, 1, "Directory lists a file name that is not well-formed UTF-16: ")]
        [InlineData("check --Format json <root>/P", "P/S.kimisln|P/P.kimiproj", null, null, 0, null)]
        [InlineData("test --list --Format json <root>/P", "P/P<D800>.kimiproj", null, null, 2, "Directory lists a file name that is not well-formed UTF-16: ")]
        [InlineData("test --list --Format json <root>/P", "P/P.kimiproj", null, null, 0, null)]
        [InlineData("check --Format json <root>/P/P<D800>.kimiproj", "P/P<D800>.kimiproj", null, null, 1, "Invalid argument 3: not well-formed UTF-16")]
        [InlineData("check --Format json <root>/P/P.kimiproj", "P/P.kimiproj", null, null, 0, null)]
        [InlineData("check --Format json", "C<D800>/P.kimiproj", "C<D800>", null, 1, "Invalid path: the invocation directory is not well-formed UTF-16")]
        [InlineData("check --Format json", "C/P.kimiproj", "C", null, 0, null)]
        [InlineData("build --Native P.link.json P.kimiproj", "C<D800>/P.kimiproj", "C<D800>", null, 1, "Invalid path: the invocation directory is not well-formed UTF-16")]
        [InlineData("build --Native P.link.json P.kimiproj", "C/P.kimiproj", "C", null, 1, "[\"Failure\",")]
        [InlineData("test --list --bogus --results-dir R", "C<D800>/P.kimiproj", "C<D800>", null, 2, "Unknown option: --bogus\nInvalid path: the invocation directory is not well-formed UTF-16")]
        [InlineData("test --list --bogus --results-dir R", "C/P.kimiproj", "C", null, 2, "Unknown option: --bogus")]
        [InlineData("test --Format json <root>/P", "P/P.kimiproj", null, "T<D800>", 3, "Invalid temporary directory: not well-formed UTF-16")]
        [InlineData("test --Format json <root>/P", "P/P.kimiproj", null, "T", 0, null)]
        public async Task HostTextThatIsNotWellFormedFailsWhereItIsRead(string line, string files, string? current, string? temporary, int expected, string? text)
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The row needs a host whose names hold a lone surrogate.");
            Assert.SkipUnless(temporary != "T" || Repository.NativeBuilds, Repository.NoNativeBuilds);
            string Host(string path) => Path.Combine(this.directory, path.Replace("<D800>", "\uD800", StringComparison.Ordinal));
            foreach (var file in files.Split('|').Select(Host))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (file.EndsWith(".kimiproj", StringComparison.Ordinal))
                {
                    WriteTests(file, string.Empty);
                }
                else
                {
                    File.WriteAllText(file, "Projects = { \"P.kimiproj\" }\n");
                }
            }

            var console = new TataraCommandTest.SessionConsole();
            var product = TataraCommandTest.Unit(console);
            var (output, error, invocation) = (Console.Out, Console.Error, Directory.GetCurrentDirectory());
            var (tmp, temp) = (Environment.GetEnvironmentVariable("TMP"), Environment.GetEnvironmentVariable("TEMP"));
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                if (current is not null)
                {
                    Directory.SetCurrentDirectory(Host(current));
                }

                if (temporary is not null)
                {
                    Directory.CreateDirectory(Host(temporary));
                    Environment.SetEnvironmentVariable("TMP", Host(temporary));
                    Environment.SetEnvironmentVariable("TEMP", Host(temporary));
                }

                Environment.ExitCode = 0;
                line = line.Replace("<root>", this.directory, StringComparison.Ordinal).Replace("<D800>", "\uD800", StringComparison.Ordinal);
                await product.Execute(TataraCommand.Words(line), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
                Directory.SetCurrentDirectory(invocation);
                Environment.SetEnvironmentVariable("TMP", tmp);
                Environment.SetEnvironmentVariable("TEMP", temp);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            var all = stdout + "\n" + stderr + "\n" + console.Text;
            Assert.Equal(expected, exit);
            Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), all, StringComparison.Ordinal);
            Assert.Contains(text ?? string.Empty, all, StringComparison.Ordinal);
            Assert.True(text is null || Directory.GetDirectories(this.directory, "test-results", SearchOption.AllDirectories).Length == 0);
        }

        // kimi test takes its arguments from the command line as every command does (PLAN G1214): a line's words (TataraCommand.Words)
        // unwrap a quoted argument, so a quoted input, with a space or without, and a quoted option value arrive without their quotes, a bare
        // --locked means true and --locked false is the Boolean option's value, not the input (IMPL 20.3; KimiOptions.Read); an unquoted
        // input is unchanged. --list builds nothing natively.
        [Theory]
        [InlineData("test --list \"<input>\"", "with space")]
        [InlineData("test --list \"<input>\"", "nospace")]
        [InlineData("test --list <input>", "nospace")]
        [InlineData("test --list --filter \"passes\" --locked <input>", "nospace")]
        [InlineData("test --list --locked false <input>", "nospace")]
        public async Task TestTakesItsArgumentsFromTheCommandLineAsEveryCommand(string line, string folder)
        {
            var project = WriteTests(Path.Combine(this.directory, folder, "Tests.kimiproj"), string.Empty);
            var product = TataraCommandTest.Unit(new());
            var console = Console.Out;
            using var output = new StringWriter();
            Console.SetOut(output);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(TataraCommand.Words(line.Replace("<input>", project, StringComparison.Ordinal)), product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(console);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(0, exit);
            Assert.Contains("Tests.kimiproj::passes", output.ToString(), StringComparison.Ordinal);
        }

        // The project identity (IMPL 20.6.2: "the project file name with extension; an implicit project uses its source file name") is
        // the file name of the project's input as its path spells it, and the result document's path is that input (Project.Input; PLAN
        // G1273): an implicit A.KIMI is A.KIMI, never A.kimi, and its path the source file, never its folder; a project file unchanged.
        [Theory]
        [InlineData("A.KIMI")]
        [InlineData("A.kimi")]
        [InlineData("Tests.kimiproj")]
        public async Task TheProjectIdentityAndTheResultPathAreTheInputs(string file)
        {
            Assert.SkipUnless(file == "Tests.kimiproj" || TargetProfile.Host is not null, NoHostTarget);
            var input = Path.Combine(this.directory, file);
            File.WriteAllText(Path.Combine(this.directory, file == "Tests.kimiproj" ? "tests.kimi" : file), Passes);
            if (file == "Tests.kimiproj")
            {
                File.WriteAllText(input, $"Targets = {{ \"{TargetProfile.Windows.Target}\" }}\nOutputKind = \"Library\"\nTestSources = {{ \"tests.kimi\" }}\n");
            }

            var (exit, document) = await this.List(input);
            using (document)
            {
                Assert.Equal(0, exit);
                var project = Assert.Single(document.RootElement.GetProperty("projects").EnumerateArray());
                Assert.Equal((file, input), (project.GetProperty("identity").GetString(), project.GetProperty("path").GetString()));
                Assert.Equal(file, Assert.Single(document.RootElement.GetProperty("cases").EnumerateArray()).GetProperty("projectId").GetString());
            }
        }

        // IMPL 20.6.2 (DECISIONS R9-M27): a project identity is TestProjectId's text as given, so U+00E9 and e U+0301, which differ only
        // by normalization, are two identities, each case listed under its own. Fail-before: both were normalized to U+00E9 with the
        // host's data, and the later project conflicted (exit 2).
        [Fact]
        public async Task ProjectIdentitiesCompareAsGiven()
        {
            WriteTests(Path.Combine(this.directory, "A", "A.kimiproj"), "TestProjectId = \"é\"\n");
            WriteTests(Path.Combine(this.directory, "B", "B.kimiproj"), "TestProjectId = \"é\"\n");
            var solution = Path.Combine(this.directory, "S.kimisln");
            File.WriteAllText(solution, "Projects = { \"A/A.kimiproj\", \"B/B.kimiproj\" }\n");
            var (exit, document) = await this.List(solution);
            using (document)
            {
                Assert.Equal(0, exit);
                Assert.Equal(["é", "é"], document.RootElement.GetProperty("cases").EnumerateArray().Select(static x => x.GetProperty("projectId").GetString()).Order(StringComparer.Ordinal));
            }
        }

        // Two selected Projects with one identity are an error (IMPL 20.6.2; 20.6.4: 2), compared as the identities are spelled, and the
        // result document lists the projects in their inputs' order (PLAN G1273): a solution's implicit A.kimi and A.KIMI in two folders
        // are two identities (one folder's two spellings: OneFoldersTwoSpellingsFollowTheHostsPathComparison); two A.kimi are one;
        // b/A.kimi follows a/B.kimi; U+1F600 follows U+FF21, which UTF-16 order reverses (SPEC 23.2.3's Unicode scalar order, PLAN G1619).
        [Theory]
        [InlineData("a/A.kimi", "b/A.KIMI", 0, "A.kimi A.KIMI")]
        [InlineData("a/A.kimi", "b/A.kimi", 2, "A.kimi")]
        [InlineData("b/A.kimi", "a/B.kimi", 0, "B.kimi A.kimi")]
        [InlineData("\U0001F600.kimi", "Ａ.kimi", 0, "Ａ.kimi \U0001F600.kimi")]
        public async Task SolutionProjectsConflictByTheirSpelledIdentitiesAndFollowTheirInputs(string first, string second, int expected, string identities)
        {
            Assert.SkipUnless(TargetProfile.Host is not null, NoHostTarget);
            foreach (var source in new[] { first, second })
            {
                Directory.CreateDirectory(Path.Combine(this.directory, Path.GetDirectoryName(source)!));
                File.WriteAllText(Path.Combine(this.directory, source), Passes);
            }

            var solution = Path.Combine(this.directory, "S.kimisln");
            File.WriteAllText(solution, $"Projects = {{ \"{first}\", \"{second}\" }}\n");
            var (exit, document) = await this.List(solution);
            using (document)
            {
                Assert.Equal(expected, exit);
                Assert.Equal(identities, string.Join(' ', document.RootElement.GetProperty("projects").EnumerateArray().Select(x => x.GetProperty("identity").GetString())));
            }
        }

        // SPEC 23.2.3 (PLAN G1618, closing G1289): a solution's a/A.kimi and a/A.KIMI are one path where the host compares paths without
        // case (SourceIdentity.PathComparer), one project under the smallest spelling, whose identity is A.KIMI (G1273); on any other host
        // they are two files and two identities.
        [Fact]
        public async Task OneFoldersTwoSpellingsFollowTheHostsPathComparison()
        {
            Assert.SkipUnless(TargetProfile.Host is not null, NoHostTarget);
            Directory.CreateDirectory(Path.Combine(this.directory, "a"));
            File.WriteAllText(Path.Combine(this.directory, "a", "A.kimi"), Passes);
            File.WriteAllText(Path.Combine(this.directory, "a", "A.KIMI"), Passes);
            var solution = Path.Combine(this.directory, "S.kimisln");
            File.WriteAllText(solution, "Projects = { \"a/A.kimi\", \"a/A.KIMI\" }\n");
            var (exit, document) = await this.List(solution);
            using (document)
            {
                Assert.Equal(0, exit);
                var identities = string.Join(' ', document.RootElement.GetProperty("projects").EnumerateArray().Select(x => x.GetProperty("identity").GetString()));
                Assert.Equal(SourceIdentity.PathComparer.Equals("a", "A") ? "A.KIMI" : "A.KIMI A.kimi", identities);
            }
        }

        // Kimigayo.RunEnded (Tatara unit SP1): a cancelled run <file.exe> calls it once, after its program ended (RunExecutable kills the
        // tree and drains the output first) and before "Command cancelled.", and returns 130 (after a cancellation the outcome is the
        // cancellation). The program is the test apphost's sleeping probe (TestProcessRecoveryTest.ProcessProbe): run passes no argument,
        // so the row sets the probe's environment while the program starts (this collection runs alone).
        [Fact]
        public async Task ACancelledRunCallsRunEndedAfterItsProgramAndBeforeItsResult()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The probe runs on Windows.");
            var executable = Path.ChangeExtension(typeof(CommandExecutionTest).Assembly.Location, ".exe");
            var name = Path.GetFileNameWithoutExtension(executable);
            var before = Process.GetProcessesByName(name).Select(static x => x.Id).ToHashSet();
            var readyName = "kimi-run-ready-" + Guid.NewGuid().ToString("N");
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var console = new DiagnosticContractTest.DiagnosticConsole();
            var kimigayo = new Kimigayo(console);
            Process? program = null;
            bool? ended = null;
            kimigayo.RunEnded = () =>
            {
                ended = program?.HasExited;
                console.WriteLine("RunEnded");
            };

            Environment.SetEnvironmentVariable("KIMI_TEST_PROCESS_PROBE", "sleep");
            Environment.SetEnvironmentVariable("KIMI_TEST_PROCESS_READY", readyName);
            Environment.ExitCode = 0;
            var run = new RunCommand(null!, kimigayo, new Solution(kimigayo)).Execute([executable], cancel.Token);
            try
            {
                Assert.True(await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken), "The program did not start.");
                program = Assert.Single(Process.GetProcessesByName(name), x => !before.Contains(x.Id) && Runs(x, executable));
                _ = program.SafeHandle; // Held, so HasExited reads this process after it ends.
            }
            finally
            {
                Environment.SetEnvironmentVariable("KIMI_TEST_PROCESS_PROBE", null);
                Environment.SetEnvironmentVariable("KIMI_TEST_PROCESS_READY", null);
                cancel.Cancel();
                await run;
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            Assert.Equal(130, exit);
            Assert.True(ended);
            Assert.Equal("RunEnded\nCommand cancelled.\n", console.Text);
        }

        // A redirected kimi tatara session installs no Kimigayo.RunEnded (Tatara unit SP1: only a terminal session replaces it): its run
        // line calls the action installed before the session, which is still current at its end.
        [Fact]
        public async Task ARedirectedSessionLeavesRunEnded()
        {
            var provider = TataraCommandTest.Unit(new TataraCommandTest.SessionConsole()).Context.ServiceProvider;
            var kimigayo = provider.GetRequiredService<Kimigayo>();
            var calls = 0;
            Action action = () => calls++;
            kimigayo.RunEnded = action;
            var input = new MemoryStream(Encoding.UTF8.GetBytes($"run \"{this.directory.Replace('\\', '/')}/missing.exe\"\n"));
            Assert.Equal(1, await ActivatorUtilities.CreateInstance<TataraCommand>(provider).Run(input, TestContext.Current.CancellationToken));
            Assert.Equal(1, calls);
            Assert.Same(action, kimigayo.RunEnded);
        }

        // A Windows x64 library project with one passing test case, its own settings after the target's.
        private static string WriteTests(string project, string settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(project)!, "tests.kimi"), Passes);
            File.WriteAllText(project, $"Targets = {{ \"{TargetProfile.Windows.Target}\" }}\nOutputKind = \"Library\"\nTestSources = {{ \"tests.kimi\" }}\n" + settings);
            return project;
        }

        // A run's folder as one that stored its result at a time leaves it (IMPL 20.6.2).
        private static void Store(DirectoryInfo run, DateTime at)
        {
            var mark = Path.Combine(run.FullName, ".kimi-test-run");
            File.WriteAllText(mark, "1");
            File.SetLastWriteTimeUtc(mark, at);
        }

        // Whether the process runs the file; one that cannot be read (another user's, or one that ended) does not.
        private static bool Runs(Process process, string executable)
        {
            try
            {
                return string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return false;
            }
        }

        // kimi test in process with the host's standard output replaced: the exit code and the standard error's text.
        private static async Task<(int Exit, string Stderr)> Test(TestCommand command, string[] args, TextWriter stdout, CancellationToken cancellationToken)
        {
            var (output, error) = (Console.Out, Console.Error);
            using var stderr = new StringWriter();
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                Environment.ExitCode = 0;
                await command.Execute(args, cancellationToken);
            }
            finally
            {
                Console.SetOut(output);
                Console.SetError(error);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            return (exit, stderr.ToString());
        }

        // The errors entries a text report prints among a test run's console lines (R9-M25; review r2 O1): every non-empty line but a
        // status line this path writes ("Project: ", Solution; "Built: ", the native build's report), a record's line (its head ends with
        // its code, Kimigayo.Render; its Note) and a project's load reason (Project.Load). A line of anything else, Tatara's success
        // Warning or a record of another code, reads as an entry and fails its row.
        private static string[] Entries(string console)
            => console.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(static x => !x.StartsWith("Project: ", StringComparison.Ordinal) && !x.StartsWith("Built: ", StringComparison.Ordinal)
                    && !x.EndsWith(" : " + nameof(DiagnosticCode.CheckFaulted_Kd), StringComparison.Ordinal) && !x.StartsWith("Note: ", StringComparison.Ordinal)
                    && !x.Contains("' could not be loaded: ", StringComparison.Ordinal))
                .ToArray();

        // test --list --format json of the input (no native build): the exit code and the result document.
        private async Task<(int Exit, JsonDocument Document)> List(string input)
        {
            var product = TataraCommandTest.Unit(new());
            var console = Console.Out;
            using var output = new StringWriter();
            Console.SetOut(output);
            try
            {
                Environment.ExitCode = 0;
                await product.Execute(["test", "--list", "--format", "json", input], product.Context.ServiceProvider, TestContext.Current.CancellationToken);
            }
            finally
            {
                Console.SetOut(console);
            }

            var exit = Environment.ExitCode;
            Environment.ExitCode = 0;
            return (exit, JsonDocument.Parse(output.ToString()));
        }

        // The host's standard output failing at its line, as DiagnosticConsole.LineAction is the host's console failing at one: the first
        // line that starts with FailingLine throws DiagnosticConsole.Fail's exception before it is written, once.
        private sealed class FailingOutput : StringWriter
        {
            public string? FailingLine { get; set; }

            public override void WriteLine(string? value)
            {
                if (this.FailingLine is { } line && value?.StartsWith(line, StringComparison.Ordinal) == true)
                {
                    this.FailingLine = null;
                    DiagnosticContractTest.DiagnosticConsole.Fail();
                }

                base.WriteLine(value);
            }
        }
    }
}
