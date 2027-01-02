// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kimi;
using Kimi.Build;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public sealed class EmissionArtifactsTest : IDisposable
{
    // A program that requires a library of its own.
    private const string Foreign =
        "group Native\n    #LibraryImport(\"codec\", \"f\")\n    public unsafe func f() -> i32\n" +
        "public func main()\n    var x: i32 = 0\n    unsafe => x = Native.f()\n";

    // The product runtime's kernel32 imports, in the Windows row's order (WindowsPlatform.ll.in's declarations).
    private static readonly string[] ProductRuntime = ["GetStdHandle", "WriteFile", "GetLastError", "ExitProcess", "VirtualAlloc", "VirtualFree"];

    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-emission-" + Guid.NewGuid().ToString("N"));

    public EmissionArtifactsTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    [Fact]
    public void PublishesTheMatchedPair()
    {
        var c = this.Create();
        c.Project.ProjectFile.NativeLibraries[TargetProfile.Windows.Target] = new()
        {
            ["unused"] = new() { Kind = "import", Input = "unused.lib" },
            Packaged = [new() { Name = "codec", Package = new() { PackageId = "example.codec", PackageVersion = "1" }, Input = "native/codec.lib" }],
        };
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        Assert.Equal(Path.Combine(this.directory, "out", "Hello.ll"), paths.Ir);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        var root = manifest.RootElement;
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(paths.Ir))), root.GetProperty("irSha256").GetString());
        Assert.Equal("Hello.ll", root.GetProperty("irFile").GetString());
        using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/backend/windows-x64/profile.json"))));
        Assert.Equal(catalog.RootElement.GetProperty("llvmVersion").GetString(), ToolchainIdentity.LlvmVersion);
        Assert.Equal(ToolchainIdentity.LlvmVersion, root.GetProperty("codegen").GetProperty("llvmVersion").GetString());
        Assert.Equal(ToolchainIdentity.BackendSha256, root.GetProperty("backendSupport").GetProperty("artifactSha256").GetString());
        var libraries = root.GetProperty("libraries");
        Assert.Equal(2, libraries.GetArrayLength());
        Assert.Equal("kernel32", libraries[0].GetProperty("name").GetString());
        Assert.Equal(6, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("llvm-dlltool", libraries[0].GetProperty("generator").GetString());
        Assert.Equal(ToolchainIdentity.Kernel32DefinitionSha256, libraries[0].GetProperty("definitionSha256").GetString());
        Assert.False(libraries[0].TryGetProperty("input", out _));
        Assert.Equal("kimi_backend", libraries[1].GetProperty("name").GetString());
        Assert.Equal("toolchain", libraries[1].GetProperty("resolution").GetString());
        Assert.False(libraries[1].TryGetProperty("input", out _));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(paths.Ir)!, "*.tmp"));
    }

    // SPEC 21.4.7 (C-597 N1; the Tatara plan's B9f): the none row's manifest head states its own backend package, not Windows':
    // its package id and ABI version, and its archive hash the none catalog's kimi_backend file (ToolchainIdentity.Packages).
    [Fact]
    public void ANoneManifestHeadStatesItsRowsPackage()
    {
        var paths = LinuxPair.Publish(TargetProfile.None, this.directory, KernelSources.Hello + KernelSources.Board + KernelSources.BoardTerminate, "O2");
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        using var catalog = JsonDocument.Parse(Repository.ReadText("src", "backend", "none-x64", "profile.json"));
        var head = manifest.RootElement.GetProperty("backendSupport");
        Assert.Equal(
            $"kimi-backend-none-x64 1 {Assert.Single(catalog.RootElement.GetProperty("files").EnumerateArray()).GetProperty("sha256").GetString()}",
            $"{head.GetProperty("packageId").GetString()} {head.GetProperty("abiVersion").GetInt32()} {head.GetProperty("artifactSha256").GetString()}");
    }

    // IMPL 20.2, 20.4 (PLAN G4364): the configuration's rules state what an Optimization, an OutputPath and a supply's Input may be
    // (DependencyConfiguration, NativeConfiguration), for a project made in memory at its preparation, as at a project file's load; what
    // is published was prepared, so publication asks for none of them again.
    [Theory]
    [InlineData("O3", "out/Hello.ll")]
    [InlineData("o2", "out/Hello.ll")]
    [InlineData("O2", "out/Hello.exe")]
    [InlineData("O2", "")]
    [InlineData("O2", "-out.ll")]
    [InlineData("O2", "out/\0.ll")]
    public void InvalidSettingsCannotPrepare(string optimization, string outputPath)
        => AssertPreparation(
            optimization == "O2" ? "OutputPath must be a .ll path without linker options." : "Optimization must be O0 or O2.",
            TargetProfile.Windows,
            settings => (settings.Optimization, settings.OutputPath) = (optimization, outputPath));

    [Theory]
    [InlineData("kimi_backend", "static", "backend.dll")]
    [InlineData("kernel32", "import", "kernel32.dll")]
    [InlineData("kernel32", "import", "/DEFAULTLIB:evil.lib")]
    [InlineData("kernel32", "import", "kernel32.lib\0")]
    [InlineData("kernel32", "import", "")]
    public void InvalidNativeInputsAreRejectedEvenWhenUnused(string name, string? kind, string input)
        => AssertPreparation(
            InputNote(name, TargetProfile.Windows),
            TargetProfile.Windows,
            settings => settings.NativeLibraries[TargetProfile.Windows.Target] = new() { [name] = new() { Kind = kind, Input = input } });

    // The Tatara plan's B7b7 (IMPL 20.4; design §5 row 18; O8): a program library's input has its row's extension, checked under each
    // key even when unused, one text per row: Linux takes native/codec.a and refuses native/codec.lib; Windows' text names its triple and
    // .lib.
    [Theory]
    [InlineData("x86_64-unknown-linux-musl", "native/codec.a", true)]
    [InlineData("x86_64-unknown-linux-musl", "native/codec.lib", false)]
    [InlineData("x86_64-pc-windows-msvc", "native/codec.a", false)]
    public void ANativeInputHasItsRowsExtension(string target, string input, bool valid)
    {
        var row = TargetProfile.Find(target)!;
        AssertPreparation(
            valid ? null : InputNote("codec", row),
            row,
            settings => settings.NativeLibraries[target] = new() { ["codec"] = new() { Kind = "static", Input = input } });
    }

    // The Tatara plan's B7b7 (design §3.7, §3.11; T's rulings D4, D5, O7 and 10): a Linux pair's manifest is the row's: its head without
    // backendSupport, its entry the generation result's (main on the C path, __kimi_start without a library) and no subsystem, and its
    // libraries in Ordinal order with c, the row's C runtime, listed only when the module requires it, its entry the compiler's
    // (resolution toolchain, no input): Ffi's lists c before codec, Hello's none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinuxManifestIsTheRows(bool ffi)
    {
        var source = ffi ? LinuxPair.Program("Ffi", "Ffi.kimi") : LinuxPair.Program("Hello", "Hello.kimi");
        var paths = LinuxPair.Publish(TargetProfile.Linux, this.directory, source, "O2", ffi ? [("codec", "static", "codec.a")] : []);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        var root = manifest.RootElement;
        Assert.Same(TargetProfile.Linux, NativeToolchain.ValidateManifest(root));
        Assert.False(root.TryGetProperty("backendSupport", out _));
        Assert.Equal((ffi ? "main" : "__kimi_start", JsonValueKind.Null), (root.GetProperty("entry").GetString(), root.GetProperty("subsystem").ValueKind));
        Assert.Equal(
            ffi ? ["c static resolution=toolchain", "codec static input=" + Path.Combine("..", "native", "codec.a")] : [],
            root.GetProperty("libraries").EnumerateArray().Select(static x => string.Join(' ', x.EnumerateObject().Skip(1).Select(static y => y.Name == "kind" ? y.Value.GetString() : $"{y.Name}={y.Value.GetString()}")).Insert(0, x.GetProperty("name").GetString() + " ")));
    }

    [Theory]
    [InlineData(null, "codec.dll")]
    [InlineData(null, "/DEFAULTLIB:evil.lib")]
    [InlineData(null, "/defaultlib:evil.lib")]
    [InlineData(null, "/WHOLEARCHIVE:evil.lib")]
    public void InvalidPackageTargetedSuppliesAreRejectedEvenWhenUnused(string? kind, string input)
        => AssertPreparation(
            InputNote("codec", TargetProfile.Windows),
            TargetProfile.Windows,
            settings => settings.NativeLibraries[TargetProfile.Windows.Target] = new() { Packaged = [new() { Name = "codec", Package = new() { PackageId = "example.codec", PackageVersion = "1" }, Kind = kind, Input = input }] });

    [Fact]
    public void FullyQualifiedNativePathsRemainValid()
    {
        ArtifactFiles.CheckPath(Path.Combine(this.directory, "codec.lib"));
    }

    // IMPL 20.4 (Tatara B6a, decision 20): kimi_backend is the compiler's supply, so a project's own entry fails at preparation as
    // InvalidDependencyConfiguration_Kd with the load's note (NativeConfiguration); the rule's rows are DependencyConfigurationTest's.
    [Fact]
    public void AProjectsOwnBackendEntryCannotPrepare()
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.NativeLibraries[TargetProfile.Windows.Target] = new() { ["kimi_backend"] = new() { Kind = "static", Input = "vendor/kimi_backend.lib" } };
        Assert.False(c.Prepare(TargetProfile.Windows.Target));
        Assert.Contains(
            TestDiagnostics.Of(c),
            static x => x.Code == nameof(DiagnosticCode.InvalidDependencyConfiguration_Kd) &&
                x.Note == "kimi_backend is supplied by the compiler. Remove the kimi_backend entry from NativeLibraries.");
    }

    [Fact]
    public void DefaultManifestNeedsNoToolchainAndRejectsOldSchema()
    {
        var c = this.Create();
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        var json = File.ReadAllText(paths.Manifest);
        using var manifest = JsonDocument.Parse(json);
        Assert.False(manifest.RootElement.TryGetProperty("toolchain", out _));
        NativeToolchain.ValidateManifest(manifest.RootElement);
        using var oldManifest = JsonDocument.Parse(json.Replace("\"schemaVersion\": 6", "\"schemaVersion\": 5", StringComparison.Ordinal));
        Assert.Contains("'schemaVersion' is not this compiler's", Assert.Throws<InvalidDataException>(() => NativeToolchain.ValidateManifest(oldManifest.RootElement)).Message);
    }

    [Fact]
    public void ManifestPublicationFailureDoesNotClaimSuccessOrLeaveTemporaryFiles()
    {
        var c = this.Create();
        var output = Path.Combine(this.directory, "out");
        Directory.CreateDirectory(Path.Combine(output, "Hello.link.json"));
        File.WriteAllText(Path.Combine(output, "Hello.ll"), "old IR");
        Assert.False(EmissionArtifacts.Publish(c, null));
        Assert.NotEmpty(PublicationFailure(c));
        Assert.Empty(Directory.EnumerateFiles(output, "*.tmp"));
    }

    [Fact]
    public void ReplaceWaitsOutATransientHoldOnTheDestination()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows rename semantics test.");
        var destination = Path.Combine(this.directory, "Hello.link.build.json");
        var source = destination + ".tmp";
        File.WriteAllText(destination, "old");
        File.WriteAllText(source, "new");

        // A scanner's handle on a just-published record denies an immediate replacement (verify native parallel runs).
        using var hold = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        Assert.Throws<UnauthorizedAccessException>(() => File.Move(source, destination, true));
        // Releasing the hold must not depend on the test runner's available thread-pool workers.
        var release = new Thread(() =>
        {
            Thread.Sleep(30);
            hold.Dispose();
        });
        release.Start();
        try
        {
            ArtifactFiles.Replace(source, destination);
        }
        finally
        {
            release.Join();
        }

        Assert.Equal("new", File.ReadAllText(destination));
        Assert.False(File.Exists(source));
    }

    // A file of no further use (ArtifactFiles.Discard; PLAN G4390) is deleted once a hold on it has passed, and left where the hold stays,
    // with no failure; one that is not there is none either.
    [Theory]
    [InlineData("passes")]
    [InlineData("stays")]
    [InlineData("no file")]
    public void DiscardWaitsOutATransientHoldAndLeavesAFileThatStaysHeld(string hold)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows deletion semantics test.");
        var path = Path.Combine(this.directory, "Hello.exe");
        if (hold == "no file")
        {
            ArtifactFiles.Discard(path);
            return;
        }

        File.WriteAllText(path, "image");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Assert.Throws<IOException>(() => File.Delete(path));
        var release = new Thread(() =>
        {
            Thread.Sleep(30);
            held.Dispose();
        });
        if (hold == "passes")
        {
            release.Start();
        }

        ArtifactFiles.Discard(path);
        Assert.Equal(hold == "stays", File.Exists(path));
        if (hold == "passes")
        {
            release.Join();
        }
    }

    // A replacement that keeps failing (ArtifactFiles.Replace; PLAN G1257) is one IOException naming its destination once, with the
    // system's message and the move's failure inside, and keeps both files: a destination held with or without delete sharing, read-only,
    // a directory, or in a missing directory (the move names no path on Windows, so every caller's message gains it here).
    [Theory]
    [InlineData("held", typeof(UnauthorizedAccessException))]
    [InlineData("held without delete sharing", typeof(UnauthorizedAccessException))]
    [InlineData("read-only", typeof(UnauthorizedAccessException))]
    [InlineData("a directory", typeof(UnauthorizedAccessException))]
    [InlineData("in a missing directory", typeof(DirectoryNotFoundException))]
    public void ReplaceReportsAPersistentFailureNamingItsDestinationAndKeepsBothFiles(string row, Type failure)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows rename semantics test.");
        var destination = Path.Combine(this.directory, row == "in a missing directory" ? "missing" : string.Empty, "Hello.link.build.json");
        var source = Path.Combine(this.directory, "Hello.link.build.json.tmp");
        var old = row is "a directory" or "in a missing directory" ? null : "old";
        File.WriteAllText(source, "new");
        if (old is not null)
        {
            File.WriteAllText(destination, old);
        }
        else if (row == "a directory")
        {
            Directory.CreateDirectory(destination);
        }

        var sharing = row == "held" ? FileShare.Read | FileShare.Delete : FileShare.Read;
        using var held = row.StartsWith("held", StringComparison.Ordinal) ? new FileStream(destination, FileMode.Open, FileAccess.Read, sharing) : null;
        if (row == "read-only")
        {
            File.SetAttributes(destination, FileAttributes.ReadOnly);
        }

        IOException ex;
        try
        {
            ex = Assert.Throws<IOException>(() => ArtifactFiles.Replace(source, destination));
        }
        finally
        {
            held?.Dispose();
            if (row == "read-only")
            {
                File.SetAttributes(destination, FileAttributes.Normal); // Before Dispose deletes the directory.
            }
        }

        Assert.IsType(failure, ex.InnerException);
        Assert.Equal($"The file could not be replaced: {destination}. {ex.InnerException!.Message}", ex.Message);
        Assert.Equal("new", File.ReadAllText(source));
        Assert.Equal(old, File.Exists(destination) ? File.ReadAllText(destination) : null);
    }

    [Fact]
    public void FailedSemanticGatePreservesOldOutputsWithoutClaimingThem()
    {
        var c = this.Create();
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        var previous = File.ReadAllBytes(paths.Ir);
        c.Bind(); // The earlier analysis and startup check cannot authorize another publication.
        Assert.False(EmissionArtifacts.Publish(c, null));
        Assert.Equal(previous, File.ReadAllBytes(paths.Ir));
    }

    [Fact]
    public async Task GenerateConnectsProjectLoadingAnalysisAndPublication()
    {
        var c = this.Create();
        c.Project.AddSource("Hello.kimi", "::Kimi.Console.writeLine(\"Hello, world!\")");
        Assert.True(await c.Project.Generate(TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(this.directory, "out", "Hello.link.json")));
    }

    [Fact]
    public async Task CorrectingSettingsAllowsANewGenerationAttempt()
    {
        var c = this.Create();
        c.Project.AddSource("Hello.kimi", "::Kimi.Console.writeLine(\"Hello, world!\")");
        c.Project.ProjectFile.Optimization = "O3";
        Assert.False(await c.Project.Generate(TestContext.Current.CancellationToken));
        c.Project.ProjectFile.Optimization = "O2";
        Assert.True(await c.Project.Generate(TestContext.Current.CancellationToken));
    }

    // DECISIONS R5-M165: a publication failure, here an output directory a file blocks, is ArtifactPublicationFailed_Kd (Input) in the
    // Emission partition, its cause the note, at the unit's input: the project file, or an implicit unit's .kimi (PLAN G1748); kimi build
    // renders it there and publishes nothing. Fail-before (the implicit unit, its bin/<target>/ blocked): the record had no location.
    [Fact]
    public async Task APublicationFailureIsAnInputRecordAtTheProject()
    {
        var c = this.Create();
        var blocker = Path.Combine(this.directory, "out");
        File.WriteAllText(blocker, "a file where the output directory goes");
        Assert.False(EmissionArtifacts.Publish(c, null));
        var record = Assert.Single(c.Diagnostics.Finalize(DiagnosticPartition.Emission, DiagnosticPartition.Emission).Diagnostics);
        Assert.Equal(("ArtifactPublicationFailed_Kd", DiagnosticCategory.Input, DiagnosticSeverity.Error), (record.Code, record.Category, record.Severity));
        Assert.NotEmpty(PublicationFailure(c));

        var file = Path.Combine(this.directory, "Hello.kimiproj");
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputPath=\"out/Hello.ll\"");
        File.WriteAllText(Path.Combine(this.directory, "Hello.kimi"), "::Kimi.Console.writeLine(\"Hello, world!\")");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), file, out var project));
        Assert.False(await project.Generate(TestContext.Current.CancellationToken));
        Assert.Contains("ArtifactPublicationFailed_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("The build artifacts cannot be published", console.Text, StringComparison.Ordinal);
        Assert.Contains("Hello.kimiproj", console.Text, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(this.directory, "*.ll", SearchOption.AllDirectories));

        File.WriteAllText(Path.Combine(this.directory, "bin"), "a file where the output directory goes");
        var implicitConsole = new DiagnosticContractTest.DiagnosticConsole();
        Assert.Null(TestInputs.Load(new Kimigayo(implicitConsole), Path.Combine(this.directory, "Hello.kimi"), TargetProfile.Windows.Target, out var unit));
        Assert.NotNull(unit);
        Assert.False(await unit.Generate(TestContext.Current.CancellationToken));
        Assert.Contains($" : {nameof(DiagnosticCode.ArtifactPublicationFailed_Kd)}\n --> Hello.kimi\n", implicitConsole.Text, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(this.directory, "*.ll", SearchOption.AllDirectories));
    }

    // DECISIONS R5-M169 (G330): while code generation writes the publication's output, only the output's I/O failure is publication's
    // (ArtifactPublicationFailed_Kd with its cause); every other exception is left unclassified, the same instance, with no record, for the
    // command's fault path. A writer throws each kind: no test input makes code generation's own checks throw.
    [Theory]
    [InlineData(typeof(IOException), true)]
    [InlineData(typeof(UnauthorizedAccessException), true)]
    [InlineData(typeof(InvalidOperationException), false)]
    [InlineData(typeof(KeyNotFoundException), false)]
    [InlineData(typeof(IndexOutOfRangeException), false)]
    [InlineData(typeof(ArgumentException), false)]
    [InlineData(typeof(InvalidDataException), false)]
    public void GenerationIntoTheOutputRecordsOnlyTheOutputsFailure(Type kind, bool output)
    {
        var c = this.Create();
        var failure = (Exception)Activator.CreateInstance(kind, "failure")!;
        using var writer = new FailingWriter(failure);
        if (output)
        {
            Assert.False(EmissionArtifacts.GenerateInto(c, writer));
            var record = Assert.Single(c.Diagnostics.Finalize(DiagnosticPartition.Emission, DiagnosticPartition.Emission).Diagnostics);
            Assert.Equal((nameof(DiagnosticCode.ArtifactPublicationFailed_Kd), DiagnosticCategory.Input), (record.Code, record.Category));
            Assert.Equal("failure", PublicationFailure(c));
            return;
        }

        Assert.Same(failure, Assert.Throws(kind, () => EmissionArtifacts.GenerateInto(c, writer)));
        Assert.Empty(c.Diagnostics.Finalize(DiagnosticPartition.Emission, DiagnosticPartition.Emission).Diagnostics);
    }

    // PLAN G157 (7), DECISIONS R5-M181: code generation never reads the place of the output, so a publication's failure before it (a file
    // stands where the output directory goes) and a generation failure (a runtime Drop without a verdict, InternalInvariant_Kd at the
    // Drop) are independent, and both are reported.
    [Fact]
    public void AFailureOfTheOutputLeavesGenerationsRecords()
    {
        var c = this.Create();
        var blocker = Path.Combine(this.directory, "out");
        File.WriteAllText(blocker, "a file where the output directory goes");
        FunctionCodegenTest.RemoveTheDropVerdict(c);
        Assert.False(EmissionArtifacts.Publish(c, null));
        Assert.Equal(
            [("ArtifactPublicationFailed_Kd", (string?)null), ("InternalInvariant_Kd", "\"Hello, world!\"")],
            TestDiagnostics.Of(c).Select(static x => (x.Code, x.Text)).Order());
        Assert.Contains(blocker, PublicationFailure(c), StringComparison.Ordinal);
        Assert.Equal([blocker], Directory.EnumerateFiles(this.directory, "*", SearchOption.AllDirectories));
    }

    // DECISIONS R5-M169: a command ends a result that an exception ends as Faulted (Project.Faults): one CheckFaulted_Kd (Exception) at
    // the project file, and the command fails and publishes nothing. No production seam: the front end reads a null source path, a caller
    // contract no command input reaches (BuildTarget's fault); publication reads a null map of supplies for a library that the program
    // requires, a caller contract too (ResolveForeignSupplies, PublishArtifacts' fault). Code generation's row, a source path with an
    // embedded NUL, left with G346's fix (DECISIONS R5-M175: naming a source never throws); generation runs outside Publish's classifying catches (R5-M169's amendment),
    // and no program makes it throw without a production seam.
    // The toolchain boundary (R9-B2): the project's own result (Project.OwnResult) has the same fault path, one CheckFaulted_Kd, in
    // check and emit alike: its checks read a null target list (it escaped Check and Generate), and the host's console throws
    // InvalidOperationException at the report of the published pair (it escaped Generate; the pair stays, published before the report).
    // The test unit's own result (PrepareTests through Project.OwnResult, PLAN G1011) has the same fault path: its checks read a null
    // target list (it escaped the preparation; kimi test printed "Internal test runner error", 3).
    // An OperationCanceledException is such an exception unless the command's token is cancelled (DECISIONS R9-M12, PLAN G1717): the
    // report's line throws one under a live token (it escaped Generate by its type). A fault is at the unit's input (SPEC 23.2.3, IMPL
    // 20.3.1; PLAN G1730): an implicit unit's at its .kimi (it had no location).
    [Theory]
    [InlineData("check: project checks", 0)]
    [InlineData("test: project checks", 0)]
    [InlineData("project checks", 0)]
    [InlineData("front end", 0)]
    [InlineData("report", 2)]
    [InlineData("report, not cancelled", 2)]
    [InlineData("implicit report", 2)]
    [InlineData("publication", 0)]
    public async Task AnExceptionEndsTheCommandsResultAsFaulted(string phase, int published)
    {
        var file = Path.Combine(this.directory, "Hello.kimiproj");
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputPath=\"out/Hello.ll\"");
        File.WriteAllText(Path.Combine(this.directory, "main.kimi"), "::Kimi.Console.writeLine(\"Hello\")");
        Action fail = phase == "report, not cancelled" ? static () => throw new OperationCanceledException() : DiagnosticContractTest.DiagnosticConsole.Fail;
        var console = new DiagnosticContractTest.DiagnosticConsole { LineAction = phase.Contains("report", StringComparison.Ordinal) ? ("Generated LLVM inputs", fail) : null };
        var input = phase == "implicit report" ? Path.Combine(this.directory, "main.kimi") : file;
        Assert.Null(TestInputs.Load(new Kimigayo(console), input, TargetProfile.Windows.Target, out var project));
        Assert.NotNull(project);
        if (phase.EndsWith("project checks", StringComparison.Ordinal))
        {
            project.ProjectFile.Targets = null!;
        }
        else if (phase == "front end")
        {
            project.AddKimiFile(null!);
        }

        var ct = TestContext.Current.CancellationToken;
        if (phase == "publication")
        {
            var c = this.CreateForeign(Foreign, Supply);
            c.Project.ProjectFile.NativeLibraries = null!;
            Assert.NotNull(project.PublishArtifacts(c, null));
        }
        else if (phase.StartsWith("test", StringComparison.Ordinal))
        {
            Assert.Null(project.PrepareTests(ct));
        }
        else
        {
            Assert.False(await (phase.StartsWith("check", StringComparison.Ordinal) ? project.Check(ct) : project.Generate(ct)));
        }

        Assert.Equal(1, console.Text.Split(nameof(DiagnosticCode.CheckFaulted_Kd)).Length - 1);
        Assert.Contains(DiagnosticFaults.Describe(DiagnosticFault.Exception), console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(DiagnosticCode.ArtifactPublicationFailed_Kd), console.Text, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(input), console.Text, StringComparison.Ordinal);
        Assert.Equal(published, Directory.EnumerateFiles(this.directory, "*.l*", SearchOption.AllDirectories).Count());
    }

    // SPEC 23.2.2: who asks without a console is given why nothing was published: publication's record, or the fault that ended it.
    [Theory]
    [InlineData(false, nameof(DiagnosticCode.ArtifactPublicationFailed_Kd))]
    [InlineData(true, nameof(DiagnosticCode.CheckFaulted_Kd))]
    public void ASilentServiceIsGivenWhyNothingWasPublished(bool faults, string code)
    {
        var (c, file) = (this.CreateForeign(Foreign, Supply), Path.Combine(this.directory, "Hello.kimiproj"));
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}}");
        Assert.Null(TestInputs.Load(Kimigayo.CreateSilent(), file, null, out var project));
        Assert.Null(project!.PublishArtifacts(c, null));
        c.Project.ProjectFile.NativeLibraries = faults ? null! : new(); // A required library without a supply is publication's failure.
        Assert.Equal(code, Assert.Single(project.PublishArtifacts(c, null)!.Diagnostics).Code);
    }

    // PLAN G346 (DECISIONS R5-M175): a source path with an embedded NUL inside the project is published, its location escaped (IMPL
    // 21.4.2), where its location text faulted the command before.
    [Fact]
    public void ANulInsideTheProjectIsPublished()
    {
        var file = Path.Combine(this.directory, "Hello.kimiproj");
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputPath=\"out/Hello.ll\"");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        Assert.True(TestInputs.TryCreate(new Kimigayo(console), file, out var project));
        var c = this.Create("var x: i32 = 1\nx = x + 1\nrequire x == 2 else => $abort(\"two\")\n", Path.Combine(this.directory, "He\0llo.kimi"));
        Assert.True(project.PublishArtifacts(c, null) is null, console.Text);
        Assert.Equal("He\\u{0}llo.kimi:3:24", c.Locations.Text(SourceRef.Of(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MacroKoto>().Single())));
        Assert.DoesNotContain(nameof(DiagnosticCode.CheckFaulted_Kd), console.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(ArtifactPaths.Create(c.Project, TargetProfile.Windows).Ir));
    }

    [Fact]
    public void LogicalSourcePathsAreIndependentOfCheckoutDirectory()
    {
        string Emit(string checkout)
        {
            var c = MinimalEmissionTest.Analyze("Console.writeLine(\"日本語\")", Path.Combine(checkout, "Hello.kimi"));
            c.Project.Directory = checkout;
            using var writer = new StringWriter();
            Assert.True(c.Generate(writer), MinimalEmissionTest.Describe(c));
            return writer.ToString();
        }

        Assert.Equal(Emit(Path.Combine(this.directory, "first")), Emit(Path.Combine(this.directory, "second")));
    }

    [Fact]
    public void DiagnosticErrorStateFollowsPartitionsNotDisplay()
    {
        var c = Compilation.CreateForTest();
        var diagnostics = c.Diagnostics;
        Assert.False(diagnostics.HasErrors);
        diagnostics.Report(DiagnosticPartition.Emission, DiagnosticCode.ArtifactPublicationFailed_Kd, null, note: "test");
        Assert.True(diagnostics.HasErrorsIn(DiagnosticPartition.Emission));
        Assert.False(diagnostics.HasErrorsThrough(DiagnosticPartition.Ownership));
        diagnostics.Invalidate(DiagnosticPartition.Emission);
        Assert.False(diagnostics.HasErrors);

        // SPEC 23.1.2: two problems at one offset are both published, and a repeated report of one merges.
        var document = new SourceDocument("main.kimi", "x");
        c.Kotonoha.DiagnosticCollection.Add(new(0, 1), DiagnosticCode.TypeMismatch_Kd, sourceDocument: document);
        c.Kotonoha.DiagnosticCollection.Add(new(0, 1), DiagnosticCode.InvalidCharacter_Kd, "x", sourceDocument: document);
        c.Kotonoha.DiagnosticCollection.Add(new(0, 1), DiagnosticCode.InvalidCharacter_Kd, "x", sourceDocument: document);
        Assert.Equal(["InvalidCharacter_Kd", "TypeMismatch_Kd"], TestDiagnostics.Of(c).Select(static x => x.Code));
        Assert.True(diagnostics.HasSyntaxErrors(c.Kotonoha));
        diagnostics.InvalidateSyntax(c.Kotonoha);
        Assert.False(diagnostics.HasErrors);
    }

    [Fact]
    public void ImportedSuppliesAreListedInOrdinalOrder()
    {
        var c = this.CreateForeign(
            "group Native\n    #LibraryImport(\"zlib\", \"inflate\")\n    public unsafe func inflate(value: i32) -> i32\n" +
            "    #LibraryImport(\"codec\", \"encode\")\n    public unsafe func encode(value: i32) -> i32\n    #LibraryImport(\"codec\", \"decode\")\n    public unsafe func decode(value: i32) -> i32\n" +
            "public func main()\n    var v: i32 = 0\n    unsafe => v = Native.inflate(Native.encode(Native.decode(1)))",
            settings => settings.NativeLibraries[TargetProfile.Windows.Target] = new()
            {
                ["zlib"] = new() { Kind = "import", Input = "zlib.lib" },
                ["codec"] = new() { Kind = "static", Input = "native/codec.lib", Sha256 = new string('a', 64) },
                ["unused"] = new() { Kind = "static", Input = "unused.lib" },
            });
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        var libraries = manifest.RootElement.GetProperty("libraries");
        Assert.Equal(["codec", "kernel32", "kimi_backend", "zlib"], libraries.EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(("static", Path.Combine("..", "native", "codec.lib")), (libraries[0].GetProperty("kind").GetString(), libraries[0].GetProperty("input").GetString()));
        Assert.Equal(("import", Path.Combine("..", "zlib.lib")), (libraries[3].GetProperty("kind").GetString(), libraries[3].GetProperty("input").GetString()));
        Assert.Equal(new string('a', 64), libraries[0].GetProperty("sha256").GetString());
        Assert.False(libraries[3].TryGetProperty("sha256", out _));
        Assert.Contains("declare dllimport i32 @inflate(i32)\n", File.ReadAllText(paths.Ir));
    }

    // R9-B1: the manifest states the generation result's external declarations, which the native build's object inspection reads in
    // place of the IR, each with its providing library (NamedProvider; SPEC 22.6: an import is referenced through __imp_ when its library
    // is an import library), in declaration order, then the runtime's imports no external names, each kernel32's (LinkAmbiguity, T's
    // rulings 21 (ii) and 28: kernel32's GetLastError once); an uncalled import's library is still required and listed (SPEC 22.6, IMPL
    // 20.4; RequiredNameWithoutSupplyCannotPublish: it needs its supply), and it has no declaration.
    [Fact]
    public void TheManifestStatesTheModulesExternalDeclarations()
    {
        var c = this.CreateForeign(
            "group Native\n    #LibraryImport(\"codec\", \"encode\")\n    public unsafe func encode(value: i32) -> i32\n" +
            "    #LibraryImport(\"zlib\", \"inflate\")\n    public unsafe func inflate(value: i32) -> i32\n" +
            "    #LibraryImport(\"kernel32\", \"GetLastError\")\n    public unsafe func lastError() -> u32\n" +
            "public func main()\n    var v: i32 = 0\n    var e: u32 = 0\n    unsafe => v = Native.encode(1)\n    unsafe => e = Native.lastError()",
            settings => settings.NativeLibraries[TargetProfile.Windows.Target] = new()
            {
                ["codec"] = new() { Kind = "static", Input = "codec.lib" },
                ["zlib"] = new() { Kind = "import", Input = "zlib.lib" },
            });
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        var root = manifest.RootElement;
        Assert.Equal(
            [("encode", "codec"), ("GetLastError", "kernel32"), .. ProductRuntime.Where(static x => x != "GetLastError").Select(static x => (x, "kernel32"))],
            Declarations(root));
        Assert.Equal(["codec", "kernel32", "kimi_backend", "zlib"], root.GetProperty("libraries").EnumerateArray().Select(static x => x.GetProperty("name").GetString()));
        NativeToolchain.ValidateManifest(root);
    }

    // LinkAmbiguity (T's rulings 21 (ii) and 28, the Back's conditions on C-514): the manifest's external declarations name the imports
    // of the runtime the build links, the product runtime's for an Application and the test runtime's for kimi test's build (published
    // as TestCommand publishes it), each once and kernel32's: the program's own import of a runtime symbol, kernel32's GetLastError, is
    // one entry with one library. Fail-before: the manifest named the program's import alone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheManifestNamesTheLinkedRuntimesImportsOnce(bool test)
    {
        var file = Path.Combine(this.directory, "Hello.kimiproj");
        File.WriteAllText(file, $"Targets={{\"{TargetProfile.Windows.Target}\"}} OutputPath=\"out/Hello.ll\" TestSources={{\"t.kimi\"}}");
        const string Call = "    var e: u32 = 0\n    unsafe => e = Native.lastError()\n";
        File.WriteAllText(Path.Combine(this.directory, "main.kimi"), "group Native\n    #LibraryImport(\"kernel32\", \"GetLastError\")\n    public unsafe func lastError() -> u32\npublic func main()\n" + Call);
        File.WriteAllText(Path.Combine(this.directory, "t.kimi"), "#Test\nfunc lastErrorIsRead()\n" + Call + "    $expect(true)\n");
        Assert.True(TestInputs.TryCreate(Kimigayo.CreateSilent(), file, out var project));
        var paths = ArtifactPaths.Create(Path.Combine(this.directory, "out", "tests.ll"), project.ProjectFile.Optimization, TargetProfile.Windows);
        Assert.True(test
            ? project.PublishArtifacts(Assert.IsType<Compilation>(project.PrepareTests(TestContext.Current.CancellationToken)), paths) is null
            : await project.Generate(TestContext.Current.CancellationToken));
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(test ? paths.Manifest : ArtifactPaths.Create(project, TargetProfile.Windows).Manifest));
        string[] runtime = test ? [.. ProductRuntime[..4], "GetEnvironmentVariableA", "SetHandleInformation", .. ProductRuntime[4..]] : ProductRuntime;
        Assert.Equal([("GetLastError", "kernel32"), .. runtime.Where(static x => x != "GetLastError").Select(static x => (x, "kernel32"))], Declarations(manifest.RootElement));
        NativeToolchain.ValidateManifest(manifest.RootElement);
    }

    // R9-B1: a dependency module's called import (Kimi.Time's Windows counter functions, SPEC 22.8.3) is one of the generation result's
    // external declarations and the manifest's, so the object inspection allows its __imp_ reference.
    [Fact]
    public void ADependencysCalledImportIsDeclared()
    {
        var c = this.Create("var watch = Kimi.Time.Stopwatch.init()\nwatch.start()\nwatch.stop()");
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
        var declared = Declarations(manifest.RootElement);
        string[] externals = [.. c.Generated.Externals.Select(static x => x.Symbol)];
        Assert.Equal([.. c.Generated.Externals.Select(static x => (x.Symbol, x.Library)), .. ProductRuntime.Where(x => !externals.Contains(x)).Select(static x => (x, "kernel32"))], declared);
        Assert.Contains(("QueryPerformanceCounter", "kernel32"), declared);
        Assert.Contains(("QueryPerformanceFrequency", "kernel32"), declared);
    }

    // R9-B1, NamedProvider: a manifest whose external declarations are not each a nonempty symbol, declared once, naming a libraries
    // entry (a Hello manifest's: kernel32 and kimi_backend; codec is none) is rejected before any tool.
    [Theory]
    [InlineData("[{\"symbol\": \"\", \"library\": \"kernel32\"}]", "Invalid external declaration")]
    [InlineData("[{\"symbol\": \"encode\", \"library\": true}]", "'externalDeclarations.library' is missing or not a JSON String")]
    [InlineData("[{\"symbol\": \"encode\", \"library\": \"codec\"}]", "Invalid external declaration")]
    [InlineData("[{\"symbol\": \"encode\", \"library\": \"kernel32\"}, {\"symbol\": \"encode\", \"library\": \"kernel32\"}]", "Duplicate external declaration")]
    public void AMalformedExternalDeclarationIsRejected(string declarations, string failure)
    {
        var c = this.Create();
        Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
        var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
        var manifest = JsonNode.Parse(File.ReadAllBytes(paths.Manifest))!;
        manifest["externalDeclarations"] = JsonNode.Parse(declarations);
        using var malformed = JsonDocument.Parse(manifest.ToJsonString());
        Assert.Contains(failure, Assert.Throws<InvalidDataException>(() => NativeToolchain.ValidateManifest(malformed.RootElement)).Message);
    }

    [Fact]
    public void RequiredNameWithoutSupplyCannotPublish()
    {
        var c = this.CreateForeign(
            "group Native\n    #LibraryImport(\"codec\", \"encode\")\n    public unsafe func encode(value: i32) -> i32\npublic func main() => ()",
            settings => settings.NativeRequirements[TargetProfile.Windows.Target] = new(StringComparer.Ordinal) { ["codec"] = new() { Kind = "static" } });
        Assert.False(EmissionArtifacts.Publish(c, null));
        Assert.Contains("has no NativeLibraries supply", PublicationFailure(c));
        Assert.Empty(Directory.EnumerateFiles(this.directory, "*", SearchOption.AllDirectories));
    }

    // DECISIONS R5-M165: a publication failure is one ArtifactPublicationFailed_Kd record at the project; its cause is the note.
    private static string PublicationFailure(Compilation c)
        => Assert.Single(TestDiagnostics.Of(c), static x => x.Code == nameof(DiagnosticCode.ArtifactPublicationFailed_Kd)).Note!;

    // A manifest's external declarations, each its symbol and providing library, in its order.
    private static (string Symbol, string Library)[] Declarations(JsonElement root)
        => [.. root.GetProperty("externalDeclarations").EnumerateArray().Select(static x => (x.GetProperty("symbol").GetString()!, x.GetProperty("library").GetString()!))];

    // The preparation of a project in memory with these settings: it succeeds, or fails with the configuration's note, if one is given.
    private static void AssertPreparation(string? note, TargetProfile row, Action<ProjectFile> configure)
    {
        var c = Compilation.CreateForTest();
        configure(c.Project.ProjectFile);
        Assert.Equal(note is null, c.Prepare(row.Target));
        Assert.True(
            note is null || TestDiagnostics.Of(c).Any(x => x.Code == nameof(DiagnosticCode.InvalidDependencyConfiguration_Kd) && x.Note == note),
            string.Join('\n', TestDiagnostics.Of(c).Select(static x => x.Note)));
    }

    private static string InputNote(string name, TargetProfile row)
        => $"NativeLibraries entry '{name}' for {row.Target} requires an Input that is a {row.InputExtension} path without linker options.";

    private static void Supply(ProjectFile settings)
        => settings.NativeLibraries[TargetProfile.Windows.Target] = new() { ["codec"] = new() { Kind = "static", Input = "codec.lib" } };

    private Compilation CreateForeign(string source, Action<ProjectFile> configure)
    {
        var c = Compilation.CreateForTest();
        configure(c.Project.ProjectFile);
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Hello.kimi", source));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        c.Project.Directory = this.directory;
        c.Project.Name = "Hello";
        c.Project.ProjectFile.OutputPath = "out/Hello.ll";
        return c;
    }

    private Compilation Create(string source = "::Kimi.Console.writeLine(\"Hello, world!\")", string path = "Hello.kimi")
    {
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Project.Directory = this.directory;
        c.Project.Name = "Hello";
        c.Project.ProjectFile.OutputPath = "out/Hello.ll";
        return c;
    }

    // A writer whose every write fails with the given exception.
    private sealed class FailingWriter(Exception failure) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => throw failure;
    }
}
