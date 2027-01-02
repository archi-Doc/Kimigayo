// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Diagnostics;
using static Kimi.Build.ArtifactFiles;

namespace Kimi.Build;

internal static partial class NativeToolchain
{
    // The staged inputs' facts for the dependency step (LinkAmbiguity, design §4): keyed by the staged copy's SHA-256, the hash staging
    // computes, so an entry states that content and never changes, whichever source filled it (ReadInputFacts: a program's input's
    // inspection or a compiler supply file's stored inspection, which NativeToolchainTest's facts row makes agree); never invalidated or
    // evicted, one per distinct staged input per process. A build of an input already kept reads no archive and no stored facts.
    internal static readonly ConcurrentDictionary<string, LinkInput> LinkInputs = new(StringComparer.Ordinal);

    // build --Native's failure kind: its last line's (BuildForCaller, Relay).
    private const string Failure = "Failure";

    // This compiler's own file, for a fresh process of it: Kimi.exe beside this assembly, as tatara.dll is (IMPL 20.3.2: PATH is never
    // searched; in tests this process is the test host, so not Environment.ProcessPath).
    internal static string CompilerPath => Path.Combine(AppContext.BaseDirectory, "Kimi.exe");

    // A project's native build, in a process whose Tatara is alive (IMPL 20.3.2, Fatal errors; PLAN G1411, DECISIONS T-M69): this one
    // until one of its calls returned 2 (Tatara.FirstRefusal; tatara.h: every later call returns 2), then a fresh compiler process per
    // build (InFreshProcess). The build whose call returned 2 failed as itself and is never retried. A build reads no toolchain root
    // and no LlvmBin: the options --ToolchainRoot and --LlvmBin (B6b4), a project's LlvmBin and a link manifest's toolchain member
    // (B6b5) are errors, and Kimi reads KIMI_TOOLCHAIN_ROOT nowhere (B6b3) (Tatara designs A4 §2.1, B6b1).
    internal static async Task Build(Project project, ArtifactPaths paths, Action<DiagnosticSeverity, string> report, CancellationToken cancellationToken)
    {
        if (Tatara.FirstRefusal() is not null)
        {
            await InFreshProcess(project, paths, report, cancellationToken);
            return;
        }

        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(paths.Manifest, cancellationToken));
        var row = ValidateManifest(document.RootElement);
        new NativeBuild(project, row, paths, document.RootElement, project.Directory, project.ProjectFile.Optimization, report, cancellationToken).Run();
    }

    // build --Native <Name.link.json> <input> (IMPL 20.3.2, Fatal errors; started only by InFreshProcess): the native build of a pair
    // that its caller generated and whose record's lock its caller holds. It takes no lock and runs Build on this process's fresh
    // Tatara, with the pair's paths named as BuildManifest names them (IMPL 20.3.2: the files of OutputPath Name.ll); its manifest is
    // full (BuildCommand, Solution.FullPath). Its standard output carries only its reports, each one line [severity, message]
    // (JsonArray's text, which escapes every non-ASCII character), and on failure the last line [Failure, message]. Returns 0, or 1
    // after a failure.
    internal static async Task<int> BuildForCaller(Project project, string manifest, CancellationToken cancellationToken)
    {
        static void Write(string kind, string message) => Console.Out.WriteLine(new JsonArray(kind, message).ToJsonString());
        try
        {
            using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(manifest, cancellationToken));
            var paths = ArtifactPaths.Create(ArtifactPaths.IrOf(manifest), project.ProjectFile.Optimization, ValidateManifest(document.RootElement));
            await Build(project, paths, (severity, message) => Write(severity.ToString(), message), cancellationToken);
            return 0;
        }
        catch (Exception ex) when (IsToolchainFailure(ex))
        {
            Write(Failure, ex.Message);
            return 1;
        }
    }

    // Both CLI entry points consume the same checked artifact pair and native pipeline. A standalone
    // manifest carries expanded user-library assertions; no project reload or compiler initialization is needed. It builds the pair as
    // emit writes it: every path is named from the manifest's own name (ArtifactPaths), so its IR is the Name.ll beside it (CheckPair).
    // It holds its record's lock (Begin) from its first write to its end. The path is full (its command made it so, Solution.FullPath).
    internal static async Task BuildManifest(string path, Action<DiagnosticSeverity, string> report, CancellationToken cancellationToken)
    {
        var ir = ArtifactPaths.IrOf(path);
        using var output = await Begin(ArtifactPaths.RecordOf(ir), report, cancellationToken);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(path, cancellationToken));
        var manifest = document.RootElement;
        var row = ValidateManifest(manifest);
        var optimization = LinkManifest.Text(manifest, "optimization");
        new NativeBuild(null, row, ArtifactPaths.Create(ir, optimization, row), manifest, Path.GetDirectoryName(path)!, optimization, report, cancellationToken).Run();
    }

    // The manifest a native build takes: the fixed head of the row its target names, as this compiler writes it (LinkManifest), then an
    // Application's output at O0 or O2 whose entry is the row's start's (IMPL 21.5.2: main when the libraries list the row's C runtime,
    // else the row's entry symbol) and whose subsystem is the row's (null on a row without one), whose external declarations each state
    // a nonempty symbol, once, naming a libraries entry (the declarations' one rule, checked before any tool). Every read is LinkManifest's,
    // so a malformed manifest fails here, naming its field. Returns the row.
    internal static TargetProfile ValidateManifest(JsonElement root)
    {
        var row = LinkManifest.CheckFixed(root);
        var main = false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var library in LinkManifest.Items(root, "libraries"))
        {
            var name = LinkManifest.Text(library, "libraries.name");
            main |= name == row.CRuntime;
            names.Add(name);
        }

        if (LinkManifest.Text(root, "optimization") is not ("O0" or "O2") || LinkManifest.Text(root, "outputKind") != "Application" ||
            LinkManifest.Text(root, "entry") != (main ? TargetProfile.MainSymbol : row.EntrySymbol) || LinkManifest.NullableText(root, "subsystem") != row.Subsystem)
        {
            throw new InvalidDataException($"Manifest does not describe the supported {row.Target} Application profile.");
        }

        var symbols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in LinkManifest.Items(root, "externalDeclarations"))
        {
            var symbol = LinkManifest.Text(declaration, "externalDeclarations.symbol");
            if (symbol.Length == 0 || !names.Contains(LinkManifest.Text(declaration, "externalDeclarations.library")))
            {
                throw new InvalidDataException("Invalid external declaration.");
            }

            if (!symbols.Add(symbol))
            {
                throw new InvalidDataException("Duplicate external declaration.");
            }
        }

        return row;
    }

    // IMPL 20.4: the linker receives a fixed snapshot named by its content hash, never the mutable original; a staged copy is reused
    // only when its bytes still have that hash (HoldStaged). A program's input is copied first and named by the copy's hash; a compiler's
    // supply's file is found by its catalog hash (StageSupply). The input is a stream (a program's file or the compiler's resource), which
    // the caller disposes; the folder is the build's staged inputs (ArtifactPaths.Native); the extension is the staged copy's (a program's
    // input: its row's InputExtension; a supply's file: its catalog name's). The result is the staged copy held (HoldStaged), which the
    // caller releases after the link; a copy this call moved into place and then finds changed or gone at its hold is an output failure
    // (StagedHold); a throw leaves nothing held: a copy this call held is released before the failure propagates (the temporary's delete
    // included).
    internal static FileStream StageInput(Stream input, string folder, string extension, out string hash)
    {
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        FileStream? held = null;
        try
        {
            using (var copy = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(copy);
            }

            hash = Hash(temporary);
            held = HoldStaged(folder, hash, extension, out var staged);
            if (held is null)
            {
                Replace(temporary, staged);
                held = HoldStaged(folder, hash, extension, out _) ?? throw new IOException($"The staged library changed before the build held it: {staged}.");
            }
        }
        finally
        {
            var deleted = false;
            try
            {
                File.Delete(temporary);
                deleted = true;
            }
            finally
            {
                if (!deleted)
                {
                    held?.Dispose(); // The call's own hold: a throw returns no copy for a caller to release.
                }
            }
        }

        return held;
    }

    // A compiler's supply's file staged (IMPL 20.4; LC3 S1): the copy its catalog hash names is reused, held, when its bytes, the whole
    // file hashed, still have that hash, and the resource is not opened; otherwise the resource is staged as an input is, named by the
    // copy's hash. The build compares nothing with the catalog: the catalog row test owns the resource's hash (DECISIONS T-M8); the
    // file's stored facts must name the staged hash, not the catalog's (SupplyFacts). The result is the held copy, as StageInput's.
    internal static FileStream StageSupply(SupplyFile file, string folder, out string hash)
    {
        var extension = Path.GetExtension(file.Name);
        if (HoldStaged(folder, file.Sha256, extension, out _) is { } held)
        {
            hash = file.Sha256;
            return held;
        }

        using var input = file.Open();
        return StageInput(input, folder, extension, out hash);
    }

    // ELF's line (ld.lld, the flavor the row's Format selects; T-M22): a static executable that loads no library a member names, its
    // unreferenced sections removed and no build id, reproducible as COFF's /Brepro is; the inputs by place around the object (design
    // §3.11): the files placed Start, the object, the program's libraries (no place) in the manifest's order, the files placed Library,
    // then the files placed End (the C path: crt1.o crti.o <obj> <program libraries> libc.a crtn.o). With no start file the process
    // starts at the manifest's entry (-e; the libc-free path); a start file defines it (_start, LLD's default). A row's linker script
    // (TargetProfile.LinkerScript, staged: script) is -T's argument, and a section it does not place is a link error
    // (--orphan-handling=error, never the linker's silent placement; the Tatara plan's B9f); a row without one links in the linker's
    // layout. The start path is one fact read three ways: the module frame decides it (a module requiring a library starts through the
    // row's CRuntime, entry main), ValidateManifest holds the manifest to it (the entry is main exactly when the CRuntime is listed), and
    // the line reads it as a file placed Start (only the CRuntime's files are). The line is order-free for the dependency check, which
    // runs before it (LinkAmbiguity); the object's definition of the entry is Inspect's. ld.lld reads no LINK variable and detects no
    // toolchain; it still reads LLD_REPRODUCE (LC3 §10). It runs LLD's parallel loops on its call's thread (--threads=1), as COFF's
    // line does (G2318).
    internal static string[] ElfLine(string entry, string? script, string obj, List<StagedLibrary> libraries, string executable)
    {
        List<string> link = ["ld.lld", "-m", "elf_x86_64", "-static", "--no-dependent-libraries", "--gc-sections", "--build-id=none", "--threads=1", "-o", executable];
        if (!libraries.Exists(static x => x.File?.Place == SupplyPlace.Start))
        {
            link.AddRange(["-e", entry]);
        }

        if (script is not null)
        {
            link.AddRange(["-T", script, "--orphan-handling=error"]);
        }

        Place(SupplyPlace.Start);
        link.Add(obj);
        Place(null);
        Place(SupplyPlace.Library);
        Place(SupplyPlace.End);
        return [.. link];

        void Place(SupplyPlace? place)
        {
            foreach (var library in libraries)
            {
                if (library.File?.Place == place)
                {
                    link.Add(library.Held.Name);
                }
            }
        }
    }

    // A staged input's facts for the dependency step, which fill LinkInputs on a miss (CheckDependencies): a program's input's are
    // Tatara's inspection of its staged copy; a compiler supply file's are its stored inspection (SupplyFacts), so no supply is inspected
    // at build time and nothing falls back to an inspection (SupplyFacts, design §4).
    internal static LinkInput ReadInputFacts(Tatara tatara, TataraContext context, TargetProfile row, StagedLibrary library)
        => library.File is { } file ? SupplyFacts(Subject(row, library.Name, file), file, library.Sha256) : LinkInput.Read(tatara.Inspect(context, library.Held.Name));

    // A compiler supply file's facts (SupplyFacts, design §4): its stored inspection (SupplyFile.OpenFacts, read at adoption), whose first
    // line must be the given SHA-256, the staged copy's (the build) or that of the bytes just hashed (toolchain verify), compared ordinally,
    // both lower-case hex, else the toolchain's InvalidDataException naming the facts; parsed by Tatara.Facts and derived by
    // LinkInput.Read. A malformed file is a fault (Tatara.Inspection.Read). It neither reads nor fills LinkInputs.
    internal static LinkInput SupplyFacts(string subject, SupplyFile file, string sha256)
    {
        (string Sha256, Tatara.Inspection Inspection) facts;
        using (var stream = file.OpenFacts())
        {
            facts = Tatara.Inspection.Read(stream);
        }

        return facts.Sha256 == sha256 ? LinkInput.Read(Tatara.Facts(facts.Inspection)) : throw new InvalidDataException($"The compiler's {subject} facts do not describe its bytes.");
    }

    // IMPL 20.4's reuse rule and the hold's start in one step (StagedHold; DECISIONS T-M17's structural start): the staged copy the hash
    // names, <stem>.native/<hash><extension>, is opened for reading with read sharing only and hashed from that handle; when its bytes still have
    // that hash it is returned open, held, so until the caller releases it no write, replacement or deletion of it, no rename of its
    // folder and no open without read sharing succeeds. LLD opens its inputs for reading and shares read, write and delete, so the hold
    // admits it (StagedHold's design §3). A missing copy or other bytes give null; a failed open or read propagates, the handle closed.
    // A server's host names and holds a finished test executable by this and by StageInput, in its program's folder (Execution).
    internal static FileStream? HoldStaged(string folder, string hash, string extension, out string staged)
    {
        staged = Path.Combine(folder, hash + extension);
        if (!File.Exists(staged))
        {
            return null;
        }

        var file = File.OpenRead(staged);
        var held = false;
        try
        {
            held = Hash(file) == hash;
            return held ? file : null;
        }
        finally
        {
            if (!held)
            {
                file.Dispose();
            }
        }
    }

    // Build in a fresh process of this compiler (IMPL 20.3.2, Fatal errors): CompilerPath, a JobProcess (DECISIONS
    // T-M12) running build --Native (BuildForCaller) in this process's directory under this caller's lock. It ends with this build: at
    // the cancellation (killed, its exit awaited, the cancellation rethrown) and when this process ends (kill-on-close); its hidden
    // console leaves Ctrl+C to this process. Its reports reach report in order after its exit; its failure is rethrown as the
    // toolchain's IOException with its message, which the caller renders once, as an in-process failure. A start's failure is
    // JobProcess's (a toolchain failure naming Kimi.exe, not this directory: PLAN G1652); any other exit, or a line outside the form,
    // is an InvalidOperationException (a fault).
    private static async Task InFreshProcess(Project project, ArtifactPaths paths, Action<DiagnosticSeverity, string> report, CancellationToken cancellationToken)
    {
        using var child = new JobProcess(CompilerPath, ["build", "--Native", paths.Manifest, project.Input!], Environment.CurrentDirectory, null, sharesInput: false);
        using var stdout = new StreamReader(child.Stdout);
        using var stderr = new StreamReader(child.Stderr);
        var output = stdout.ReadToEndAsync(CancellationToken.None);
        var errors = stderr.ReadToEndAsync(CancellationToken.None);
        try
        {
            await child.Exited.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            child.Kill();
            await child.Exited;
            await Task.WhenAll((Task)output, errors).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }

        child.Kill(); // The descendants it left end with the build, as RunExecutable's do.
        var text = await output;
        var all = text + await errors;
        string? failure = null;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (severity, message) = Relay(line, all);
            if (failure is not null)
            {
                throw new InvalidOperationException("The native build's child process wrote after its failure: " + all);
            }

            if (severity is { } reported)
            {
                report(reported, message);
            }
            else
            {
                failure = message;
            }
        }

        switch (child.ExitCode)
        {
            case 0 when failure is null:
                return;
            case 1 when failure is not null:
                throw new IOException(failure);
            default:
                throw new InvalidOperationException($"The native build's child process exited with {child.ExitCode}: {all}");
        }
    }

    // One line of build --Native's output: a JSON array of two strings [kind, message], the kind a DiagnosticSeverity's name (a report)
    // or Failure (null: the build's failure).
    private static (DiagnosticSeverity? Severity, string Message) Relay(string line, string output)
    {
        try
        {
            if (JsonNode.Parse(line) is JsonArray and [JsonValue kind, JsonValue message] && kind.TryGetValue(out string? name) && message.TryGetValue(out string? text))
            {
                if (name == Failure)
                {
                    return (null, text);
                }

                if (Enum.TryParse<DiagnosticSeverity>(name, out var severity))
                {
                    return (severity, text);
                }
            }
        }
        catch (JsonException)
        {
        }

        throw new InvalidOperationException("The native build's child process broke its output's form: " + output);
    }

    // The external functions the module declares, keyed by symbol, each with its providing library and the form the module references it
    // in, computed here only: __imp_ and the symbol for an import library, the symbol for a static one (SPEC 22.6; IMPL 21.2, dllimport
    // follows the library kind). They are the manifest's externalDeclarations, which publication writes from the generation result (R9-B1;
    // NamedProvider); ValidateManifest checked that each symbol is declared once and names a libraries entry, ResolveLibraries each
    // entry's kind. Run reads them once, for the object's inspection and the dependency step.
    private static Dictionary<string, (string Library, string Form)> ReadExternalDeclarations(JsonElement manifest)
    {
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var library in LinkManifest.Items(manifest, "libraries"))
        {
            kinds.Add(LinkManifest.Text(library, "libraries.name"), LinkManifest.Text(library, "libraries.kind"));
        }

        var declared = new Dictionary<string, (string Library, string Form)>(StringComparer.Ordinal);
        foreach (var declaration in LinkManifest.Items(manifest, "externalDeclarations"))
        {
            var symbol = LinkManifest.Text(declaration, "externalDeclarations.symbol");
            var library = LinkManifest.Text(declaration, "externalDeclarations.library");
            declared.Add(symbol, (library, kinds[library] == "import" ? "__imp_" + symbol : symbol));
        }

        return declared;
    }

    // A row's fixed runtime references: what any module of the row may reference besides the external declarations its manifest states,
    // the backend supply's symbols on a row that reserves it, which LLVM's code calls without a declaration (__chkstk; IMPL 21.4.7; Linux:
    // none, its functions probe the stack inline). The runtime's kernel32 imports are no second list here: the manifest's declarations
    // name them (publication writes them from the generation result; LinkAmbiguity, T's rulings 21 (ii) and 28).
    private static string[] RuntimeReferences(TargetProfile row) => row.Supply(ToolchainIdentity.Backend.Name)?.Symbols ?? [];

    // Change W2 (R3, Reading 6): whether a staged copy is a thin archive, whose members are files outside it, so the linker would not
    // receive the bytes the record names (IMPL 20.4); read from the held handle, which keeps its position.
    private static bool IsThin(FileStream held)
    {
        Span<byte> head = stackalloc byte[8];
        return RandomAccess.Read(held.SafeFileHandle, head, 0) == head.Length && head.SequenceEqual("!<thin>\n"u8);
    }

    [GeneratedRegex(@"(?m)^(?:; ModuleID = .*|source_filename = .*|!\d+ = .*!DIFile\(.*)$")]
    private static partial Regex ModulePathPattern();

    /// <summary>One native build of a checked IR/manifest pair: its inputs, its record and its LLVM and LLD work, which Tatara's calls do in
    /// process (no tool is launched). The constructor takes the build's fixed inputs: the project whose supplies it checks (none for a
    /// standalone manifest), the manifest's target row (its values, supplies, float marker and format's link writer), the pair, the root its records redact, the optimization and the host's report and cancellation, which Tatara's
    /// calls take with the target values (<see cref="TataraContext"/>). <see cref="Run"/> runs the steps once, in order: the pair's
    /// identity, with the input the manifest names, resolved as its other paths are (absent for a pair emitted from memory or by an
    /// earlier compiler), Tatara (the compiler's, <see cref="Tatara.Instance"/>, identified in the record's tools by its build, ABI and LLVM
    /// version), the libraries (each staged: the compiler's supplies found by their catalog hash or staged from their resources, a program's
    /// from its input), the object, its inspection, the dependency check (an ambiguous or unsupported native dependency, one
    /// inconsistent with its declared Kind, or an import its named library does not define, fails before the link, CheckDependencies,
    /// over the libraries' facts, a program's input's Tatara's inspection of its staged copy and a compiler supply file's its stored
    /// inspection, kept per process, LinkInputs), the link to a private file, the report and the commit;
    /// the steps fill the record and <see cref="Run"/> writes each of its states. The commit, after the report and the last cancellation
    /// point, writes the success record, which names the private file's hash, and then moves the file to the executable's path, so an Application publishes its executable
    /// only on success (IMPL 20.3.2; Tatara decision 18): a step that fails before the commit, the report included, throws and leaves the
    /// previous executable and the record at the last incomplete state written, and a failed move writes the invalidation again and rethrows
    /// the move's failure. The private file is deleted on every outcome. IMPL 20.3.2 states the two windows (the owner's decision 19, O-468
    /// (a)): should the process end between the success record and the move, or the move and the invalidation both fail (one IOException
    /// naming both, the move's as its inner exception), the attempt's success record stays, naming a hash no file at the path has. run
    /// --no-build runs only an executable whose hash the record names, so it refuses that one, and the next build invalidates the record.
    /// From the pair's hash to its end the build holds its IR open for reading only (G1202), each staged library from its check, released
    /// with the private file on every outcome (StagedHold), and its O2 text and object from their creation, which the build writes from
    /// Tatara's returned bytes, the text until emit has read it (Intermediates): a write, replacement or deletion of any of them fails
    /// meanwhile, so Tatara compiles and LLD links the bytes the record names and what the build derived from them.</summary>
    private sealed class NativeBuild
    {
        private readonly Project? project;
        private readonly TargetProfile row;
        private readonly ArtifactPaths paths;
        private readonly JsonElement manifest;
        private readonly string directory; // The root that published records and files redact.
        private readonly string outputDirectory;
        private readonly string optimization;
        private readonly TataraContext context; // The host's report and cancellation, with the target values.
        private readonly JsonObject record = CreateBuildRecord();

        internal NativeBuild(
            Project? project,
            TargetProfile row,
            ArtifactPaths paths,
            JsonElement manifest,
            string directory,
            string optimization,
            Action<DiagnosticSeverity, string> report,
            CancellationToken cancellationToken)
        {
            this.project = project;
            this.row = row;
            this.paths = paths;
            this.manifest = manifest;
            this.directory = directory;
            this.outputDirectory = Path.GetDirectoryName(paths.Manifest)!;
            this.optimization = optimization;
            this.context = new TataraContext(report, cancellationToken, row.Target, row.Cpu, row.Features, row.RelocationModel, row.CodeModel);
        }

        internal void Run()
        {
            // The pair's IR, held with read sharing only from its hash to the build's end: no writer changes or replaces it before Tatara
            // reads it, so Tatara compiles the bytes the record names (G1202). The platform is checked after the hash, so a mismatched pair
            // fails as itself on every platform.
            this.CheckPair();
            using var ir = File.OpenRead(this.paths.Ir);
            var irHash = Hash(ir);
            if (irHash != LinkManifest.Text(this.manifest, "irSha256"))
            {
                throw new InvalidDataException("IR/manifest SHA-256 mismatch.");
            }

            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Native build currently requires Windows.");
            }

            this.record["input"] = LinkManifest.OptionalText(this.manifest, "input") is { } input ? ResolvePath(input, this.outputDirectory) : null;
            var tools = new JsonObject();
            this.record["tools"] = tools;
            this.record["irSha256"] = irHash;
            this.record["optimization"] = this.optimization;
            WriteRecord(this.paths.Record, this.record);
            var tatara = Tatara.Instance;
            tools.Add("tatara", new JsonObject { ["build"] = tatara.Build, ["abi"] = tatara.Abi, ["llvmVersion"] = tatara.LlvmVersion });

            // The staged libraries, each with its manifest name and staged hash and held with read sharing only from its check to the
            // build's end, so the dependency step reads and LLD links the bytes the record names; the finally releases them with the
            // private file on every outcome (StagedHold). The object is held from its creation (Compile) to the build's end, so the
            // inspection and LLD read the object emit produced (Intermediates).
            var libraries = new List<StagedLibrary>();
            FileStream? script = null;
            var executable = this.paths.PrivateExecutable(); // Private until the commit.
            try
            {
                this.ResolveLibraries(libraries);
                script = this.StageScript();
                WriteRecord(this.paths.Record, this.record);
                var declared = ReadExternalDeclarations(this.manifest);
                using var obj = this.Compile(tatara);
                var (undefined, module) = this.Inspect(tatara, obj.Name, declared);
                this.CheckDependencies(tatara, module, libraries, declared);
                this.Link(tatara, obj.Name, script?.Name, libraries, undefined, executable);
                this.context.Report(DiagnosticSeverity.Information, "Built: " + this.paths.Executable);
                this.context.CancellationToken.ThrowIfCancellationRequested();
                WriteRecord(this.paths.Record, this.record);
                try
                {
                    Replace(executable, this.paths.Executable);
                }
                catch (Exception move) when (FileFailures.IsOutputFailure(move))
                {
                    // Two output failures are one output failure naming both. Invalidate raises only output failures (WriteRecord's
                    // file writes and Replace), so any other failure there comes from a defect and propagates as itself, a fault no
                    // catch classifies (C-433 c5; COMPILER_ARCHITECTURE's catch boundaries).
                    try
                    {
                        Invalidate(this.paths.Record);
                    }
                    catch (Exception invalidation) when (FileFailures.IsOutputFailure(invalidation))
                    {
                        throw new IOException($"{move.Message} The build record was not invalidated again: {invalidation.Message}", move);
                    }

                    throw;
                }
            }
            finally
            {
                script?.Dispose();
                foreach (var library in libraries)
                {
                    library.Held.Dispose();
                }

                File.Delete(executable);
            }
        }

        // SPEC 20.4-2: another supply must be this project's own, with its expanded Kind and the
        // requirement/supply hash assertions checked against the actual bytes that are linked.
        private static void CheckSupply(Project project, string target, string name, string? kind, string? hash)
        {
            var settings = project.ProjectFile;
            var supply = settings.NativeLibraries.TryGetValue(target, out var supplies) ? supplies.GetValueOrDefault(name) : null;
            var (expectedKind, expectedHash) = supply is null ? (null, null) : NativeConfiguration.Expand(settings, target, name, supply);
            if (supply is null || expectedKind != kind || (expectedHash is not null && !expectedHash.Equals(hash, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"Native library '{name}' does not match its NativeLibraries Kind or Sha256 assertion.");
            }
        }

        // An intermediate the build writes, held from its creation (Intermediates; DECISIONS T-M17's rule): created with write access and
        // read sharing only, written, flushed and returned open, so until the caller releases it no write, replacement or deletion of it,
        // no rename of its folder and no open without read sharing succeeds; a reader that does not share write is refused too. LLVM's and
        // LLD's opens for reading share read, write and delete, so emit, the inspection and LLD read the bytes written (Intermediates'
        // design §3, probed). A failure after the open closes the handle and propagates.
        private static FileStream Hold(string path, byte[] bytes)
        {
            var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            var held = false;
            try
            {
                file.Write(bytes);
                file.Flush();
                held = true;
                return file;
            }
            finally
            {
                if (!held)
                {
                    file.Dispose();
                }
            }
        }

        // The pair's names, checked before Run opens the IR: the manifest names this IR, the Name.ll beside its Name.link.json (paths
        // compared as Windows compares them), and this optimization. So a build's IR is never another output's or one of its own files
        // (G1203).
        private void CheckPair()
        {
            if (!ResolvePath(LinkManifest.Text(this.manifest, "irFile"), this.outputDirectory).Equals(this.paths.Ir, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("IR/manifest path mismatch: a link manifest Name.link.json names the IR Name.ll beside it.");
            }

            if (this.optimization != LinkManifest.Text(this.manifest, "optimization"))
            {
                throw new InvalidDataException("Project and manifest optimization differ; re-emit the inputs.");
            }
        }

        // The manifest's libraries in its order, each file staged (the file the linker receives) and added, held, with its library's name
        // and Kind, its staged hash and the compiler's supply file it stages (a program's input: none), to Run's list as soon as it is
        // staged, so Run releases it on every outcome; then each staged input is checked: not a thin archive (change W2), against its
        // assertions, and identified in the record by its staged path and hash, one row per input (IMPL 20.4; T's ruling 49). A name of
        // the row's reserved supply is the compiler's supply: its entry the one this compiler writes (LinkManifest) and its files the
        // compiler's (ToolchainIdentity.Supplies, keyed by the row's supply), each found by its catalog hash or staged from its resource
        // (StageSupply); any other is a program's, staged from its input with the row's InputExtension and checked against the project's
        // supply under the row's key. Every compiler's supply of the row but its C runtime is listed.
        private void ResolveLibraries(List<StagedLibrary> libraries)
        {
            var libraryIdentities = new JsonArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in LinkManifest.Items(this.manifest, "libraries"))
            {
                var name = LinkManifest.Text(item, "libraries.name");
                var kind = LinkManifest.Text(item, "libraries.kind");
                if (!seen.Add(name) || kind is not ("import" or "static"))
                {
                    throw new InvalidDataException("Invalid or duplicate native library.");
                }

                var supply = ToolchainIdentity.Of(this.row, name);
                var first = libraries.Count;
                if (supply is not null)
                {
                    LinkManifest.CheckCompilerSupply(item, supply);
                    foreach (var file in supply.Files)
                    {
                        var held = StageSupply(file, this.paths.Native, out var hash);
                        libraries.Add(new(name, kind, hash, held, file));
                    }
                }
                else
                {
                    using var input = File.OpenRead(ResolvePath(LinkManifest.Text(item, "libraries.input"), this.outputDirectory));
                    var held = StageInput(input, this.paths.Native, this.row.InputExtension, out var hash);
                    libraries.Add(new(name, kind, hash, held, null));
                }

                for (var i = first; i < libraries.Count; i++)
                {
                    var (_, _, hash, held, _) = libraries[i];
                    if (IsThin(held))
                    {
                        throw new InvalidDataException($"Native library '{name}' is a thin archive; its members are files outside the staged copy. Supply an archive that contains its members.");
                    }

                    if (supply is null && this.project is not null)
                    {
                        CheckSupply(this.project, this.row.Target, name, kind, hash);
                    }

                    if (LinkManifest.OptionalText(item, "libraries.sha256") is { } assertion &&
                        (assertion.Length != 64 || !assertion.Equals(hash, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new InvalidDataException($"Native library '{name}' does not match its manifest Sha256 assertion.");
                    }

                    libraryIdentities.Add((JsonNode)new JsonObject { ["name"] = name, ["path"] = Redact(held.Name, this.directory), ["sha256"] = hash });
                }
            }

            // The row's compiler supplies but its C runtime (which a module lists only when it requires a library), each named by its
            // own text.
            if (Array.Find(ToolchainIdentity.Supplies, x => x.Row == this.row && x.Supply.Name != this.row.CRuntime && !seen.Contains(x.Supply.Name)) is { } missing)
            {
                throw new InvalidDataException($"The manifest does not list the compiler supply '{missing.Supply.Name}'.");
            }

            this.record["libraries"] = libraryIdentities;
        }

        // The row's linker script (ToolchainIdentity.Script; the Tatara plan's decision 31), staged as a supply's file is (StageSupply),
        // held to the build's end and recorded as linkerScript (its path redacted as the libraries' are, its staged hash) only on a row
        // with one, so a hosted row's record is unchanged; null on a row linking in the linker's layout.
        private FileStream? StageScript()
        {
            if (ToolchainIdentity.Script(this.row) is not { } file)
            {
                return null;
            }

            var held = StageSupply(file, this.paths.Native, out var hash);
            this.record["linkerScript"] = new JsonObject { ["path"] = Redact(held.Name, this.directory), ["sha256"] = hash };
            return held;
        }

        // The object: the IR verified, for O2 optimized, its module paths redacted, written and verified again, then compiled and
        // written. Tatara returns each output and the build writes it through Hold: the O2 text is held until emit has read it, and the
        // object is returned held, for Run to release at the build's end.
        private FileStream Compile(Tatara tatara)
        {
            var obj = this.paths.Object;
            var level = this.optimization[1] - '0';
            if (this.optimization != "O2")
            {
                return Hold(obj, tatara.Emit(this.context, this.paths.Ir, obj, level));
            }

            var ir = ModulePathPattern().Replace(tatara.Optimize(this.context, this.paths.Ir), m => Redact(m.Value, this.directory));
            using var optimized = Hold(this.paths.OptimizedIr, Utf8.GetBytes(ir));
            return Hold(obj, tatara.Emit(this.context, optimized.Name, obj, level));
        }

        // The object's dependencies and shape: an undefined symbol is a fixed runtime reference of the row (RuntimeReferences) or an
        // external the module declares (the manifest's, the runtime's imports among them) in its declared form (ReadExternalDeclarations,
        // Run's one read); one definition of the row's float marker where the row has one, none counted elsewhere, and no default
        // library; the manifest's entry defined as an external function, on every format (ld.lld's -e meets an undefined entry with a
        // warning only; T's ruling 79). Unwind information is not judged here: IMPL 21.4's is the ABI's, which every definition's uwtable
        // attribute (the profile's UnwindTables) asks of LLVM, an entry for each function that allocates stack, saves a nonvolatile
        // register or calls, and none for a frameless leaf, so an object whose functions are all leaves has none. Returns the record's
        // form of the undefined symbols, llvm-nm's posix lines, in which an undefined symbol's value and size are 0, and the object's
        // facts, which the dependency step reads (one inspection).
        private (string Undefined, ObjectMember Module) Inspect(Tatara tatara, string obj, Dictionary<string, (string Library, string Form)> declared)
        {
            var facts = tatara.Inspect(this.context, obj);
            var module = facts.Members[0]; // Tatara's own object: one member
            var lines = new string[module.Undefined.Count];
            for (var i = 0; i < lines.Length; i++)
            {
                var symbol = module.Undefined[i].Name;
                lines[i] = symbol + " " + module.Undefined[i].Kind + " 0 0";
                if (Array.IndexOf(RuntimeReferences(this.row), symbol) >= 0)
                {
                    continue;
                }

                // SPEC 22.6: a foreign import is referenced through __imp_ when its library is an import library and directly otherwise.
                var imported = symbol.StartsWith("__imp_", StringComparison.Ordinal);
                if (!declared.TryGetValue(imported ? symbol[6..] : symbol, out var declaration) || declaration.Form != symbol)
                {
                    throw new InvalidDataException("Unsupported actual object dependency: " + lines[i]);
                }
            }

            // Each refusal in the row's own terms: the float marker only on a row that has one; a default library on every row (COFF's
            // /DEFAULTLIB directive, ELF's .deplibs section).
            if (this.row.FloatMarker is { } marker && module.DefinedExternal.Count(s => s.Name == marker && s.Kind is 'B' or 'D') != 1)
            {
                throw new InvalidDataException($"Invalid {marker} definition.");
            }

            if (facts.HasDefaultLibrary)
            {
                throw new InvalidDataException("The object names a default library, which the link would load hidden from the manifest.");
            }

            var entry = LinkManifest.Text(this.manifest, "entry");
            if (!module.DefinedExternal.Any(s => s.Name == entry && s.Kind == 'T'))
            {
                throw new InvalidDataException($"The object does not define the manifest's entry '{entry}' as an external function.");
            }

            return (string.Join('\n', lines), module);
        }

        // IMPL 20.4: an ambiguous or unsupported native dependency, or one inconsistent with its declared Kind, is an error, never
        // resolved by link order (LinkAmbiguity; design Revisions 0-3a, its §2 and §3; Kind, kind-design.md §2 and §3), and SPEC 22.6
        // and IMPL 21.2 resolve an import in the library it names (NamedProvider, provider-design.md §2 and §3). Each library's
        // facts are read once per process (LinkInputs, ReadInputFacts): a program's input's are Tatara's inspection of its staged copy, a
        // compiler supply file's its stored inspection (its catalog facts, read at adoption; SupplyFacts). The closure starts from the
        // module's declared references, the manifest's external declarations in their referenced form, the fixed RuntimeReferences and
        // the row's LoadConfigSymbol, the same at O0 and O2 (never the object's undefined symbols), and from the references of the
        // library files the link loads whole (DependencyClosure; a loaded unit references its strong undefined symbols and the names its
        // directives root, I); a symbol it references that two or more libraries define, a library input that is no library (no archive
        // and no object: a linked image or a bare import member, an unsupported native dependency whatever its Kind; T's rulings 24 and
        // 54), a library whose loaded unit carries a linker directive Tatara does not admit (D, /entry: among them) or is LLVM bitcode
        // (an unsupported native dependency; LinkRoots, T-M67), a unit it loads that its library's Kind does not admit and a declared
        // import that its named library does not define (P: an input of that library the link loads whole, or its pick, defines the
        // referenced form; NamedProvider, PLAN G1333), unless the library has an input reported as no library or as misindexed (an
        // archive whose symbol index does not agree with its members; T-M68), whose record P's would rest on (T's ruling 61), fail the
        // build before the link, every line in one failure: the native build's input failure, the record left incomplete.
        private void CheckDependencies(Tatara tatara, ObjectMember module, List<StagedLibrary> libraries, Dictionary<string, (string Library, string Form)> declared)
        {
            var inputs = new (string Name, LinkClass Admits, LinkInput Input)[libraries.Count];
            for (var i = 0; i < inputs.Length; i++)
            {
                var library = libraries[i];
                var facts = LinkInputs.GetOrAdd(
                    library.Sha256, static (_, read) => ReadInputFacts(read.Tatara, read.Context, read.Row, read.Library), (Tatara: tatara, Context: this.context, Row: this.row, Library: library));
                inputs[i] = (library.Name, library.Kind == "static" ? LinkClass.Code : LinkClass.Import, facts);
            }

            var closure = new DependencyClosure(inputs, module);
            foreach (var (symbol, (library, form)) in declared)
            {
                closure.Reference(form);
                closure.Provide(symbol, library, form);
            }

            foreach (var symbol in RuntimeReferences(this.row))
            {
                closure.Reference(symbol);
            }

            // The link's own root: lld-link loads a definition whenever an input defines it (LLD 22.1.8 Driver.cpp:2682-2685;
            // LinkRoots, R-L); a name nothing defines joins nothing.
            if (this.row.LoadConfigSymbol is { } root)
            {
                closure.Reference(root);
            }

            if (closure.Failures() is { Length: > 0 } lines)
            {
                throw new InvalidDataException(string.Join('\n', lines));
            }
        }

        // The executable: linked by the row's format's link writer (Format, mapped here to its writer, as ArtifactPaths maps it to the
        // executable's extension; another format is a broken contract) to Run's private file, so neither a failed link nor any failure
        // before the commit publishes it, then the record's linked state, naming the private file's hash, which Run's commit publishes
        // before the file. LLD opens the held object and each held library by its path, for reading, which the holds admit (StagedHold,
        // Intermediates). LLVM fills each '%' of an output's path with a digit when it names its temporary file, those of its folder too, so
        // LLD cannot write into a folder such as "100% done" (PLAN G4390). The image of such a folder, and of no other, is linked in the
        // system's temporary folder and copied, not moved, so that it has its own folder's access rights.
        private void Link(Tatara tatara, string obj, string? script, List<StagedLibrary> libraries, string undefined, string executable)
        {
            if (!Path.GetDirectoryName(executable)!.Contains('%'))
            {
                tatara.Link(this.context, Line(executable));
            }
            else
            {
                var image = Path.Combine(Directory.CreateDirectory(Path.GetTempPath()).FullName, Path.GetFileName(executable));
                try
                {
                    tatara.Link(this.context, Line(image));
                    File.Copy(image, executable);
                }
                finally
                {
                    Discard(image);
                }
            }

            this.context.CancellationToken.ThrowIfCancellationRequested();
            this.record["status"] = "linked";
            this.record["executable"] = Path.GetFileName(this.paths.Executable);
            this.record["executableSha256"] = Hash(executable);
            this.record["objectUndefinedSymbols"] = undefined;

            string[] Line(string output) => this.row.Format switch
            {
                "COFF" => this.CoffLine(obj, libraries, output),
                "ELF" => ElfLine(LinkManifest.Text(this.manifest, "entry"), script, obj, libraries, output),
                _ => throw new InvalidOperationException($"No link writer for the executable format '{this.row.Format}'."),
            };
        }

        // COFF's line (lld-link): the object, the libraries in the manifest's order, the row's entry and subsystem, and no import
        // library (/noimplib: lld-link writes none beside an image that exports a symbol; G1378). LLD reads no environment
        // (/lldignoreenv: no LINK or _LINK_) and detects no toolchain (/winsysroot: the build's own inputs folder, which holds no VC or
        // Windows Kits tree), so the link uses only its absolute inputs (IMPL 20.3.2, 20.4; LC3 D1). It runs LLD's parallel loops on
        // its call's thread (/threads:1; G2318): LLD's parallel executor, whose threads would outlive the call and whose static
        // destructor, run in tatara.dll's detach inside ExitProcess after the exit has ended every other thread, can wait for ever, is
        // never started.
        private string[] CoffLine(string obj, List<StagedLibrary> libraries, string executable)
        {
            var link = new string[libraries.Count + 11];
            link[0] = "lld-link";
            link[1] = obj;
            for (var i = 0; i < libraries.Count; i++)
            {
                link[i + 2] = libraries[i].Held.Name;
            }

            link[^9] = "/entry:" + this.row.EntrySymbol;
            link[^8] = "/subsystem:" + this.row.Subsystem;
            link[^7] = "/nodefaultlib";
            link[^6] = "/noimplib";
            link[^5] = "/Brepro";
            link[^4] = "/threads:1";
            link[^3] = "/lldignoreenv";
            link[^2] = "/winsysroot:" + this.paths.Native;
            link[^1] = "/out:" + executable;
            return link;
        }
    }

    /// <summary>One staged input of a build's link, in the manifest's order (a compiler's supply adds one per file): its library's
    /// manifest name and Kind, its staged hash, its staged copy, held to the build's end, and the compiler's supply file it stages (a
    /// program library's: null), whose place the ELF line reads and whose stored facts the dependency step reads (ReadInputFacts).</summary>
    /// <param name="Name">The library's manifest name.</param>
    /// <param name="Kind">The library's Kind.</param>
    /// <param name="Sha256">The staged copy's SHA-256.</param>
    /// <param name="Held">The staged copy, held.</param>
    /// <param name="File">The compiler's supply file staged, or null for a program library.</param>
    internal readonly record struct StagedLibrary(string Name, string Kind, string Sha256, FileStream Held, SupplyFile? File);

    /// <summary>A staged input's facts as the dependency step reads them (LinkAmbiguity, design §2): Tatara's inspection, live or stored
    /// (<c>Facts</c>; ReadInputFacts); an archive's <c>Picks</c>, for each symbol its index names, the member the first entry names, and whether that
    /// member's definition of it is a copy (text kind 5): one rule on every format, since lld-link loads the member the index names and
    /// ld.lld 22.1.8 the first member defining it, one member when the index agrees (Agrees; T-M68); <c>Whole</c>, an input that is no
    /// archive and of form o or b (LLVM bitcode), the forms either linker loads whole (lld-link refuses a short import file and a linked
    /// image given as inputs, ld.lld's static link a shared object; the step reports each as no library before the link; T's rulings 53,
    /// 54 and 56);
    /// <c>Classes</c>, each member's class (Kind, kind-design.md §2);
    /// <c>Misindexed</c>, an archive whose symbol index does not agree with its members (Agrees; an empty index while a member defines an
    /// external symbol among them), whose <c>Picks</c> are empty: the step has no pick while a linker may still load members (T's
    /// rulings 48 and 51; T-M68).</summary>
    internal sealed record LinkInput(ObjectFacts Facts, Dictionary<string, (int Member, bool Copy)> Picks, bool Whole, LinkClass[] Classes, bool Misindexed)
    {
        /// <summary>Reads an input's facts once.</summary>
        /// <param name="facts">Tatara's inspection of the staged input, live or stored.</param>
        /// <returns>The facts in the step's form.</returns>
        internal static LinkInput Read(ObjectFacts facts)
        {
            var picks = new Dictionary<string, (int Member, bool Copy)>(StringComparer.Ordinal);
            foreach (var (member, symbol) in facts.Index)
            {
                if (!picks.ContainsKey(symbol))
                {
                    picks.Add(symbol, (member, facts.Members[member].Comdats.Contains(symbol)));
                }
            }

            var classes = facts.Members.Select(static x => x.Form switch
            {
                'i' => LinkClass.Import,
                's' => LinkClass.Image,
                _ => x.DefinedExternal.Any(static s => s.Kind == 'I') ? LinkClass.Import : LinkClass.Code,
            });
            var misindexed = facts.IsArchive && !Agrees(facts, picks);
            if (misindexed)
            {
                picks.Clear();
            }

            return new(facts, picks, !facts.IsArchive && facts.Members[0].Form is 'o' or 'b', [.. classes], misindexed);
        }

        // Whether an archive's symbol index agrees with its members (IMPL 20.4; DECISIONS T-M68): for each external symbol a member defines
        // (text kind 2), the index's first entry for it (picks) names the first member in archive order that defines it, the member both
        // lld-link (the index's first entry) and ld.lld 22.1.8 (member order; it ignores the index) load for it, and every name the index
        // lists is one a member defines. The index's later entries for a name are not judged: for them neither linker loads a member the
        // step does not join. The verdict is the archive's, whatever names the program references.
        private static bool Agrees(ObjectFacts facts, Dictionary<string, (int Member, bool Copy)> picks)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            for (var member = 0; member < facts.Members.Count; member++)
            {
                var defined = facts.Members[member].DefinedExternal;
                for (var i = 0; i < defined.Count; i++)
                {
                    if (named.Add(defined[i].Name) && !(picks.TryGetValue(defined[i].Name, out var pick) && pick.Member == member))
                    {
                        return false;
                    }
                }
            }

            return picks.Count == named.Count;
        }
    }

    /// <summary>A unit's class, which a library's Kind admits or not (Kind, kind-design.md §2; IMPL 20.4, 21.2): <c>Code</c>, an object
    /// whose code the program contains (static); <c>Import</c>, an import member, a COFF short import member (form i) or an object defining
    /// a global in an <c>.idata</c> section (llvm-nm's letter I: import descriptors, long-format import members) (import); <c>Image</c>, a
    /// linked image (form s), which no Kind admits.</summary>
    internal enum LinkClass : byte
    {
        /// <summary>An object whose code the program contains.</summary>
        Code,

        /// <summary>An import member.</summary>
        Import,

        /// <summary>A linked image.</summary>
        Image,
    }

    // One build's dependency closure (LinkAmbiguity, design §2 "The closure"; DECISIONS T-M45), order-free across libraries: the units
    // are the files the link loads whole (the module's object, a whole library input) and the members it may load. A referenced symbol
    // (a unit's strong undefined symbol, U; a weak one loads nothing; or a name it roots, I: /include:'s, /export:'s) that no whole file
    // defines joins each library's pick for it, one member per library, and two or more libraries picking it are an ambiguous
    // dependency, the copies of one COMDAT symbol counting as one library. An /alternatename:A=B of a joined unit makes B referenced once
    // the references are done when A is referenced and neither a whole file nor any library defines A (then the references resume).
    // Each whole library input and each pick is judged against its library's Kind, which admits one class (Admits); an inconsistent
    // pick still joins, so every other failure is found (Kind, kind-design.md §2 with its corrections 1-3). A library input that is no
    // archive and not of form o or b is no library, whatever its Kind, and is reported before the link (T's rulings 24, 53 and 54). An
    // archive whose index does not agree with its members has a line of its own and no pick (T's ruling 48; T-M68). A joined unit of LLVM
    // bitcode (b) or carrying a directive Tatara does not admit (D; /entry: among them) gives its library a line (B, D; LinkRoots R-E,
    // T-M67) and still joins; an /entry: name is IMPL 20.4's reference, but its records would rest on that failed directive, so it is
    // not resolved (R-D). Each declared import's named library must define its referenced form in an input the link loads whole or in
    // its pick (P, Provide; NamedProvider), over every input staged under that name (T's ruling 62), unless one of them was reported
    // as no library or as misindexed (T's ruling 61; T-M68); a B or D line judges a loaded unit, not the input, so P still judges its
    // library (ruling 67a). P reads neither the object nor the closure, so its verdict is the same at every level and in any order.
    private sealed class DependencyClosure
    {
        private readonly (string Name, LinkClass Admits, LinkInput Input)[] inputs;
        private readonly HashSet<string> whole = new(StringComparer.Ordinal); // The symbols the whole files define.
        private readonly HashSet<string> referenced = new(StringComparer.Ordinal);
        private readonly Stack<string> pending = new();
        private readonly HashSet<(int Input, int Member)> joined = [];
        private readonly List<(string From, string To)> alternates = []; // The joined units' unused /alternatename: pairs.
        private readonly HashSet<string> failed = new(StringComparer.Ordinal); // The libraries with an input reported as no library or misindexed.
        private readonly List<(string Library, string Head, string? Symbol)> libraryLines = []; // K's, the index's, D's and B's: head, symbols.
        private readonly List<(string Symbol, string Line)> symbols = []; // The ambiguous symbols' and P's lines.

        // The whole files: their definitions first, then their references; each whole library input judged (K). A library input that
        // is no archive and not of form o or b is no library, IMPL 20.4's unsupported native dependency, whatever its Kind: one line before
        // the link, on both formats. For a linked image (s) that is T's ruling 24 (LLD refuses it with an ordinary error and Tatara runs
        // again: lld-link a DLL, "unknown file type"; ld.lld's static link a shared object, "attempted static link of dynamic object",
        // T's ruling 56); a bare import member (i, COFF's only) must never reach LLD, which refuses it with a fatal() that ends Tatara
        // for the process (T's rulings 53 and 54). Each misindexed archive is recorded (Agrees; ruling 48, T-M68).
        internal DependencyClosure((string Name, LinkClass Admits, LinkInput Input)[] inputs, ObjectMember module)
        {
            this.inputs = inputs;
            this.whole.UnionWith(module.DefinedExternal.Select(static x => x.Name));
            for (var i = 0; i < inputs.Length; i++)
            {
                if (inputs[i].Input.Whole)
                {
                    this.whole.UnionWith(inputs[i].Input.Facts.Members[0].DefinedExternal.Select(static x => x.Name));
                }
            }

            for (var i = 0; i < inputs.Length; i++)
            {
                var (name, admits, input) = inputs[i];
                if (input.Whole)
                {
                    this.Join(i, 0);
                    this.Judge(i, 0, null);
                }
                else if (!input.Facts.IsArchive)
                {
                    var form = input.Facts.Members[0].Form == 'i' ? "a bare import member" : "a linked image (a DLL or shared object)";
                    this.libraryLines.Add((name, Declared(name, admits) + $"its input is {form}, not a library", null));
                    this.failed.Add(name);
                }
                else if (input.Misindexed)
                {
                    this.libraryLines.Add((name, $"Native library '{name}' is an archive whose symbol index does not agree with its members, which is not supported", null));
                    this.failed.Add(name);
                }
            }
        }

        // A reference of the module's.
        internal void Reference(string symbol) => this.pending.Push(symbol);

        // P (NamedProvider; SPEC 22.6, IMPL 21.2): a declared import's named library defines its referenced form (Defines); otherwise
        // one line, keyed by the symbol, naming the libraries that define the form and, for an import form, those that define the
        // symbol. A library with an input reported as no library or as misindexed is not judged: P would read that failed input, so its
        // line would rest on that record (T's ruling 61).
        internal void Provide(string symbol, string library, string form)
        {
            if (this.failed.Contains(library) || this.Defines(library, form))
            {
                return;
            }

            string[] clauses = [.. new[] { form, symbol }.Distinct().Select(this.Definers).Where(static x => x.Length > 0)];
            var clause = clauses.Length == 0 ? string.Empty : "; " + string.Join(", and ", clauses);
            this.symbols.Add((symbol, $"Native function '{symbol}' is imported from {library}, which does not define '{form}'{clause}."));
        }

        // The closure, then every line (design §3; Kind §3; NamedProvider §3; LinkRoots §3): the libraries' (K's, the index's, D's and
        // B's) in Ordinal library order, each line's symbols in Ordinal order, then the ambiguous symbols' and P's in Ordinal symbol
        // order (for one symbol the ambiguity line first), libraries in Ordinal order.
        internal string[] Failures()
        {
            do
            {
                while (this.pending.TryPop(out var symbol))
                {
                    this.Resolve(symbol);
                }
            }
            while (this.UseAlternates());

            var kind = this.libraryLines.OrderBy(static x => x.Library, StringComparer.Ordinal).ThenBy(static x => x.Head, StringComparer.Ordinal).GroupBy(static x => x.Head).Select(
                static x => x.Key + (x.First().Symbol is null ? "." : $" for {Names(x.Select(static s => s.Symbol!).Order(StringComparer.Ordinal).Select(static s => $"'{s}'"))}."));
            return [.. kind, .. this.symbols.OrderBy(static x => x.Symbol, StringComparer.Ordinal).ThenBy(static x => x.Line, StringComparer.Ordinal).Select(static x => x.Line)];
        }

        // "a", "a and b", "a, b and c", in the given order.
        private static string Names(IEnumerable<string> names)
        {
            var list = names.ToList();
            return list.Count == 1 ? list[0] : string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1];
        }

        // The head of K's lines: "Native library '<name>' is declared static|import, but ".
        private static string Declared(string name, LinkClass admits) => $"Native library '{name}' is declared {(admits == LinkClass.Code ? "static" : "import")}, but ";

        // A referenced symbol, once: unless a whole file defines it, each library's pick joins and is judged (K), and two or more
        // candidates are recorded.
        private void Resolve(string symbol)
        {
            if (!this.referenced.Add(symbol) || this.whole.Contains(symbol))
            {
                return;
            }

            List<string>? libraries = null;
            var (candidates, copies) = (0, false);
            for (var i = 0; i < this.inputs.Length; i++)
            {
                if (this.inputs[i].Input.Picks.TryGetValue(symbol, out var pick))
                {
                    candidates += pick.Copy && copies ? 0 : 1;
                    copies |= pick.Copy;
                    (libraries ??= []).Add(this.inputs[i].Name);
                    this.Join(i, pick.Member);
                    this.Judge(i, pick.Member, symbol);
                }
            }

            if (candidates > 1)
            {
                this.symbols.Add((symbol, $"Ambiguous native symbol '{symbol}': defined by the libraries {Names(libraries!.Order(StringComparer.Ordinal))}."));
            }
        }

        // K: a whole library input (symbol null) or the library's pick for the symbol, recorded under its library when its class is not
        // the one the library's Kind admits; a linked image as an archive member has its own line (T's ruling 24).
        private void Judge(int input, int member, string? symbol)
        {
            var (name, admits, facts) = this.inputs[input];
            var unit = facts.Classes[member];
            if (unit == admits)
            {
                return;
            }

            var declared = Declared(name, admits);
            var head = (symbol, unit) switch
            {
                (null, _) => declared + $"its input is {(unit == LinkClass.Import ? "an import member" : "an object")}, which the link loads whole",
                (_, LinkClass.Image) => $"Native library '{name}' holds a linked image (a DLL or shared object) as an archive member",
                _ => declared + $"the link would load {(unit == LinkClass.Import ? "import members" : "code")} from it",
            };
            this.libraryLines.Add((name, head, unit == LinkClass.Image ? null : symbol));
        }

        // Whether the library defines the symbol where the link can take it (P): an input staged under its name, of every one (T's ruling
        // 62), that the link loads whole defines it, or one picks it (its index names it; T's ruling 48). The module's definitions are no
        // library's.
        private bool Defines(string library, string symbol) => Array.Exists(
            this.inputs,
            x => x.Name == library && (x.Input.Picks.ContainsKey(symbol) || (x.Input.Whole && x.Input.Facts.Members[0].DefinedExternal.Any(s => s.Name == symbol))));

        // "<names> defines|define '<symbol>'" for the libraries that define the symbol (Defines), each once in Ordinal order; empty for
        // none.
        private string Definers(string symbol)
        {
            var names = this.inputs.Select(static x => x.Name).Distinct().Where(x => this.Defines(x, symbol)).Order(StringComparer.Ordinal).ToList();
            var verb = names.Count == 1 ? "defines" : "define";
            return names.Count == 0 ? string.Empty : $"{Names(names)} {verb} '{symbol}'";
        }

        // A unit joins once: its strong references and rooted names (I) are referenced, its /alternatename: pairs kept, and a bitcode
        // unit or a directive Tatara does not admit gives its library's line (B, D: an unsupported native dependency; LinkRoots R-E and
        // design 2.4; T-M67). The unit still joins, so its own references are resolved; an /entry: name is not, since its records would
        // rest on that failed directive (R-D).
        private void Join(int input, int member)
        {
            if (!this.joined.Add((input, member)))
            {
                return;
            }

            var name = this.inputs[input].Name;
            var unit = this.inputs[input].Input.Facts.Members[member];
            if (unit.Form == 'b')
            {
                this.libraryLines.Add((name, $"Native library '{name}' holds LLVM bitcode that the link would load, which is not supported", null));
            }

            foreach (var symbol in unit.Undefined)
            {
                if (symbol.Kind == 'U')
                {
                    this.pending.Push(symbol.Name);
                }
            }

            foreach (var directive in unit.Directives)
            {
                switch (directive.Kind)
                {
                    case 'I':
                        this.pending.Push(directive.Name);
                        break;
                    case 'A':
                        this.alternates.Add((directive.Name, directive.Target!));
                        break;
                    case 'D':
                        this.libraryLines.Add((name, $"Native library '{name}' holds the linker directive '{directive.Name}' in an object that the link would load, which is not supported", null));
                        break;
                    default:
                        throw new InvalidOperationException($"No directive kind '{directive.Kind}': Tatara publishes I, A and D.");
                }
            }
        }

        // The pairs whose source is referenced and stays undefined (no whole file defines it, no library picks it) reference their
        // target, each once; whether any did.
        private bool UseAlternates()
        {
            var used = false;
            for (var k = this.alternates.Count - 1; k >= 0; k--)
            {
                var (from, to) = this.alternates[k];
                if (this.referenced.Contains(from) && !this.whole.Contains(from) && !Array.Exists(this.inputs, x => x.Input.Picks.ContainsKey(from)))
                {
                    this.pending.Push(to);
                    this.alternates.RemoveAt(k);
                    used = true;
                }
            }

            return used;
        }
    }
}
