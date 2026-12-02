// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;
using Tinyhand.IO;

namespace Kimi;

/// <summary>
/// Represents a build solution containing one or more Kimigayo projects.
/// </summary>
/// <remarks>A solution is the Kimigayo equivalent of a C# solution.</remarks>
public class Solution
{
    private readonly Kimigayo kimigayo;

    /// <summary>Gets the deserialized solution-file settings.</summary>
    public SolutionFile SolutionFile { get; private set; } = new();

    /// <summary>Gets the command-line options shared by projects in this solution.</summary>
    public KimiOptions KimiOptions { get; private set; } = new();

    /// <summary>Gets the loaded projects keyed by project-file or implicit source-file path.</summary>
    public Dictionary<string, Project> Projects { get; private set; } = new();

    /// <summary>Gets a value indicating whether at least one unit is selected and every selected unit loaded (SPEC 23.2.3: a unit that fails
    /// to load is absent from <see cref="Projects"/> after its records; an empty selection is an Input error). A command reads it for its
    /// result only and never skips a loaded unit by it.</summary>
    public bool Loaded => this.Projects.Count != 0 && this.SolutionFile.Projects.All(this.Projects.ContainsKey);

    /// <summary>Initializes a new instance of the <see cref="Solution"/> class.</summary>
    /// <param name="kimigayo">The owning compiler service.</param>
    public Solution(Kimigayo kimigayo)
    {
        this.kimigayo = kimigayo;
    }

    /// <summary>Attempts to read a <c>.kimisln</c> file.</summary>
    /// <param name="path">The solution-file path.</param>
    /// <param name="logger">The optional load logger.</param>
    /// <returns><see langword="true"/> when the file was loaded.</returns>
    public bool TryReadFile(string path, ILogger? logger = default)
    {
        byte[] utf8;
        try
        {
            utf8 = File.ReadAllBytes(path);
            SolutionFile? file;
            var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
            try
            {
                ConfigurationText.ToBinary(utf8, ref writer);
                var reader = new TinyhandReader(writer);
                file = TinyhandSerializer.Deserialize<SolutionFile>(ref reader, TinyhandSerializerOptions.ConvertToString);
            }
            finally
            {
                writer.Dispose();
            }

            if (file is null)
            {
                logger?.GetWriter()?.Write(Hashed.Solution.NotLoaded, path);
                return false;
            }

            var baseDirectory = Path.GetDirectoryName(path);
            if (baseDirectory is not null)
            {// SPEC 23.2.3: every entry, fully qualified or not, is absolute without '.' or '..' segments (links unresolved).
                for (var i = 0; i < file.Projects.Count; i++)
                {
                    file.Projects[i] = Path.GetFullPath(file.Projects[i], baseDirectory);
                }
            }

            this.SolutionFile = file;
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex) || ex is TinyhandException)
        {
            // The solution file's read, its format and its project paths are the selection's input (IMPL 20.3.1); any other exception is
            // the compiler's and propagates.
            logger?.GetWriter()?.Write(Hashed.Solution.NotLoaded, path);
            return false;
        }

        logger?.GetWriter()?.Write(Hashed.Solution.Loaded, path);

        return true;
    }

    /// <summary>Checks every loaded project's front end without emitting artifacts.</summary>
    /// <returns>Whether every selected project loaded and passes front-end checks.</returns>
    public Task<bool> Check() => this.Check(default);

    /// <summary>Checks every loaded project's front end without emitting artifacts.</summary>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>Whether every selected project loaded and passes front-end checks.</returns>
    public async Task<bool> Check(CancellationToken cancellationToken)
    {
        var loaded = this.AllProjectsLoaded();
        return await this.BuildCore(false, cancellationToken).ConfigureAwait(false) && loaded;
    }

    /// <summary>Builds every loaded project according to its OutputKind.</summary>
    /// <param name="cancellationToken">Cancels generation and tool execution.</param>
    /// <returns>Whether all selected projects loaded and built successfully.</returns>
    public async Task<bool> Build(CancellationToken cancellationToken = default)
    {
        var success = this.AllProjectsLoaded();
        foreach (var project in this.Projects.Values)
        {
            success &= await project.Build(cancellationToken).ConfigureAwait(false);
        }

        return success;
    }

    /// <summary>Checks run's selection before any build or record write (IMPL 20.3), with or without --no-build: exactly one selected
    /// project, else a command input error (after the line for a unit that did not load), that project loaded, and its selected target the
    /// host's (the project's host rule, which records the selection's failure).</summary>
    /// <returns>Whether the project may be built and run; false after the failed unit's or the project's record.</returns>
    public bool PrepareRun()
    {
        var loaded = this.AllProjectsLoaded();
        if (this.SolutionFile.Projects.Count != 1)
        {
            throw new CommandInputException("Run requires exactly one selected project or an explicit .exe path.");
        }

        if (!loaded)
        {
            return false;
        }

        return this.Projects.Values.Single().RunsOnHost();
    }

    /// <summary>Runs the one project <see cref="PrepareRun"/> accepted without building it.</summary>
    /// <param name="cancellationToken">Cancels the child process.</param>
    /// <returns>The application's exit code.</returns>
    public Task<int> Run(CancellationToken cancellationToken = default)
        => this.Projects.Values.Single().Run(cancellationToken);

    /// <summary>Generates checked LLVM/manifest pairs for the loaded projects.</summary>
    /// <param name="cancellationToken">Cancels checking and generation.</param>
    /// <returns>Whether every selected project loaded and published its artifacts.</returns>
    public async Task<bool> Generate(CancellationToken cancellationToken = default)
    {
        var loaded = this.AllProjectsLoaded();
        return await this.BuildCore(true, cancellationToken).ConfigureAwait(false) && loaded;
    }

    /// <summary>Resolves shared build, emit and run inputs, including implicit single-source projects. Every independent selection
    /// failure is collected and thrown as one <see cref="CommandInputException"/> (SPEC 23.1.2), and no project loads after one.</summary>
    /// <param name="logger">The command logger.</param>
    /// <param name="options">The shared compiler options.</param>
    /// <param name="args">Command-line paths.</param>
    public void LoadForBuild(ILogger? logger, KimiOptions options, string[] args)
    {
        var projectList = new List<string>();
        var failures = new List<string>();
        this.SolutionFile = new();
        this.Projects.Clear();
        this.KimiOptions = options;

        // SPEC 23.1.2: each input's resolution is its own requirement; a failed input takes no further part.
        var inputs = new List<string>();
        for (var i = 0; i < Math.Max(1, args.Length); i++)
        {
            try
            {
                inputs.Add(ResolveInputPath(args.Length == 0 ? Directory.GetCurrentDirectory() : args[i]));
            }
            catch (CommandInputException ex)
            {
                failures.AddRange(ex.Messages);
            }
        }

        // Each input's own selection, in input order; no solution is read before the rule below.
        var solutions = new List<string>();
        foreach (var x in inputs)
        {
            if (!Directory.Exists(x))
            {
                // Resolve admits no file but a .kimisln, .kimiproj or .kimi.
                if (x.EndsWith(Constants.KimiSolutionExtension, StringComparison.OrdinalIgnoreCase))
                {
                    solutions.Add(x);
                }
                else
                {
                    projectList.Add(x);
                }

                continue;
            }

            try
            {
                // IMPL 20.3.1: exactly one .kimisln selects that solution, and more than one is one error naming them.
                switch (ListFiles(x, $"*{Constants.KimiSolutionExtension}"))
                {
                    case [var solution]:
                        solutions.Add(Path.GetFullPath(solution));
                        continue;
                    case { Length: > 1 } found:
                        failures.Add("More than one solution file in directory: " + string.Join(", ", found));
                        continue;
                }

                // Load project file in directory
                var previousCount = projectList.Count;
                foreach (var y in ListFiles(x, $"*{Constants.KimiProjectExtension}"))
                {
                    projectList.Add(Path.GetFullPath(y));
                }

                if (projectList.Count == previousCount)
                {
                    failures.Add("No solution or project files found in directory: " + x);
                }
            }
            catch (CommandInputException ex)
            {
                // The directory's listing failed: one error; its project search, which could fail only because of it, does not run.
                failures.AddRange(ex.Messages);
            }
        }

        // IMPL 20.3.1: a solution, named or selected by a directory, must be the only input word; with any other, even the same solution
        // again or one that fails, it is an error.
        if (solutions.Count != 0 && args.Length > 1)
        {
            failures.Add("A solution must be the only input: " + string.Join(", ", solutions));
        }

        // Each solution's read is its own requirement (SPEC 23.1.2); with the rule met there is one.
        foreach (var x in solutions)
        {
            if (!this.TryReadFile(x, logger))
            {
                failures.Add("Cannot load solution: " + x);
            }
        }

        this.SolutionFile.Projects.AddRange(projectList);
        if (failures.Count != 0)
        {
            // SPEC 23.2.3: a selection failure has no unit results.
            throw new CommandInputException(failures);
        }

        Retain(this.SolutionFile.Projects);
        if (this.SolutionFile.Projects.Count == 0)
        {
            logger?.GetWriter(LogLevel.Warning)?.Write(Hashed.Solution.NoProject);
            // this.kimigayo.GlobalDiagnostic.Add(default, Hashed.Solution.NoProject);
        }

        return;
    }

    /// <summary>Loads discovered project files or creates implicit single-source projects. A unit that cannot be loaded is a failed unit
    /// (SPEC 23.2.3): its records, no entry in <see cref="Projects"/>, and the remaining units still load.</summary>
    /// <param name="logger">The project-load logger.</param>
    public void PrepareProject(ILogger? logger)
    {
        foreach (var x in this.SolutionFile.Projects)
        {
            if (this.LoadProject(logger, x) is not { } loaded)
            {
                continue;
            }

            this.Projects[x] = loaded;
            var implicitLabel = x.EndsWith(Constants.KimiExtension, StringComparison.OrdinalIgnoreCase) ? ", implicit" : string.Empty;
            var selectedTarget = string.IsNullOrEmpty(this.KimiOptions.Target) ? string.Empty : " | Target: " + this.KimiOptions.Target;
            var settings = loaded.ProjectFile;
            this.kimigayo.WriteLine(
                DiagnosticSeverity.Information,
                $"Project: {loaded.Name} ({Path.GetFileName(x)}{implicitLabel}) | Targets: {string.Join(", ", settings.Targets)} | OutputKind: {settings.OutputKind} | Optimization: {settings.Optimization}{selectedTarget}");
        }
    }

    // IMPL 20.3.1: a selected input that cannot be named or read is the command's Input error, as a missing or unsupported one is.
    internal static string ResolveInputPath(string input)
    {
        try
        {
            return Resolve(input);
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            throw new CommandInputException(ex.Message);
        }
    }

    // A path made full from the invocation directory (IMPL 20.3.1). The words are well-formed (KimiOptions.Read), so an ill-formed
    // result comes from the invocation directory: the command's Input error (IMPL 20.3).
    internal static string FullPath(string path)
    {
        var full = Path.GetFullPath(path);
        return UnicodeNameHelper.IsWellFormed(full) ? full : throw new CommandInputException("Invalid path: the invocation directory is not well-formed UTF-16");
    }

    // One project input (IMPL 20.3.1), loaded as a build selects it and configured with this selection's settings (Configure): a .kimi
    // file's implicit single-source project (its target from this solution's options), else the project file; null after the unit's
    // load records, either kind (Project.ReportLoadFailure). It writes nothing else, except that an internal failure in the load, any
    // exception (no token is observed here), is a Faulted unit (SPEC 23.2.3; PLAN G1654): one CheckFaulted_Kd at the input, a violated
    // contract its own fault, as Project.Load states for the check entry's project files (one owner waits for PLAN G1653's one
    // Project loader), then the log's not-loaded line and null, so the remaining units load. Readers: PrepareProject and build --Native
    // (BuildCommand).
    internal Project? LoadProject(ILogger? logger, string input)
    {
        try
        {
            if (!input.EndsWith(Constants.KimiExtension, StringComparison.OrdinalIgnoreCase))
            {
                return Project.TryCreate(this.kimigayo, logger, input, out var project) ? this.Configure(project) : null;
            }

            if (!File.Exists(input))
            {
                Project.ReportLoadFailure(this.kimigayo, logger, input, [(DiagnosticCode.ProjectLoadFailed_Kd, "Source file not found: " + input)]);
                return null;
            }

            try
            {
                return this.Configure(Project.CreateFromSource(this.kimigayo, input, this.KimiOptions));
            }
            catch (PlatformNotSupportedException ex)
            {
                // IMPL 20.3.1: the implicit project's host target cannot be established. CheckJsonOutput and WorkspaceCheck classify it too
                // (PLAN G1653: one Project loader).
                Project.ReportLoadFailure(this.kimigayo, logger, input, [(DiagnosticCode.ProjectPreparationFailed_Kd, ex.Message)]);
                return null;
            }
        }
        catch (Exception ex)
        {
            this.kimigayo.Render(DiagnosticFaults.Create(ex is DiagnosticContractException contract ? contract.Fault : DiagnosticFault.Exception, ex, input), Path.GetDirectoryName(input)!);
            Project.ReportLoadFailure(this.kimigayo, logger, input, []);
            return null;
        }
    }

    // A selected unit's settings (IMPL 20.2.2, 20.3; PLAN G1631), set once when the unit is loaded for this selection: its options (the
    // command's --Target and --Debug; a solution LoadForBuild did not fill holds the defaults) and the solution's LangVersion, which
    // applies where the project omits its own. Callers: LoadProject, either kind, and the check entry's own load (CheckJsonOutput; PLAN
    // G1653's one loader). Readers (Compilation, BuildTarget's resolution, the project's target selection, TestCatalog) and every
    // command's step set neither; CheckService.Run sets a check unit's own target and Debug (SPEC 23.2.1).
    internal Project Configure(Project project)
    {
        project.KimiOptions = this.KimiOptions;
        project.SolutionLanguageVersion = this.SolutionFile.Configuration.LangVersion;
        return project;
    }

    private static string Resolve(string input)
    {
        var path = FullPath(input);
        var supported = path.EndsWith(Constants.KimiProjectExtension, StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(Constants.KimiSolutionExtension, StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(Constants.KimiExtension, StringComparison.OrdinalIgnoreCase);
        if (!TryGetAttributes(path, out var attributes))
        {
            // IMPL 20.3.1: an input ending in .kimi, .kimiproj, .kimisln or .exe selects only that path; any other input A, with or
            // without another extension, tries A.kimiproj, then A.kimi.
            if (!supported && !path.EndsWith(Constants.ExecutableExtension, StringComparison.OrdinalIgnoreCase))
            {
                var project = path + Constants.KimiProjectExtension;
                if (TryGetAttributes(project, out var projectAttributes) && (projectAttributes & FileAttributes.Directory) == 0)
                {
                    return project;
                }

                var source = path + Constants.KimiExtension;
                if (TryGetAttributes(source, out var sourceAttributes) && (sourceAttributes & FileAttributes.Directory) == 0)
                {
                    return source;
                }

                throw new CommandInputException($"Input not found. Tried '{path}', '{project}', and '{source}'.");
            }

            throw new CommandInputException("Input not found: " + path);
        }

        if ((attributes & FileAttributes.Directory) == 0 && !supported)
        {
            throw new CommandInputException("Unsupported input file: " + path + ". Expected .kimiproj, .kimisln, or .kimi.");
        }

        return path;
    }

    // A selected directory's listing (IMPL 20.3.1); its read failure, and a listed name that is not well-formed UTF-16 (IMPL 20.3), are
    // the command's Input error. The directory is FullPath's, so an ill-formed path is the name's.
    private static string[] ListFiles(string directory, string pattern)
    {
        string[] files;
        try
        {
            files = Directory.GetFiles(directory, pattern, SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            throw new CommandInputException(ex.Message);
        }

        return Array.TrueForAll(files, static x => UnicodeNameHelper.IsWellFormed(x)) ? files :
            throw new CommandInputException("Directory lists a file name that is not well-formed UTF-16: " + directory);
    }

    // SPEC 23.2.3 (IMPL 20.3.1): the selection's one retained set, after every branch. Paths are absolute without '.' or '..' segments
    // (links unresolved); paths the host compares equal (SourceIdentity.PathComparer) select one unit under the smallest '/' spelling
    // (Spelling) in Unicode scalar order (UnicodeNameHelper.ScalarOrder), and the retained paths are sorted in that order. The kept text
    // is the native spelling, which records, project names and reads use; the '/' spelling is only the key (S1015's /3 reads it for
    // unit.project). Unit order reaches Build through the Projects dictionary's insertion order, which .NET does not guarantee; a consumer
    // that depends on that order reads SolutionFile.Projects.
    private static void Retain(List<string> paths)
    {
        var kept = new Dictionary<string, string>(paths.Count, SourceIdentity.PathComparer);
        foreach (var path in paths)
        {
            if (!kept.TryGetValue(path, out var spelling) || UnicodeNameHelper.ScalarOrder.Compare(Spelling(path), Spelling(spelling)) < 0)
            {
                kept[path] = path;
            }
        }

        paths.Clear();
        paths.AddRange(kept.Values.OrderBy(Spelling, UnicodeNameHelper.ScalarOrder));
    }

    private static string Spelling(string path) => path.Replace(Path.DirectorySeparatorChar, '/');

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
    }

    private bool AllProjectsLoaded()
    {
        var loaded = this.Loaded;
        if (!loaded)
        {
            this.kimigayo.WriteLine(DiagnosticSeverity.Error, "No projects loaded, or a selected project could not be loaded.");
        }

        return loaded;
    }

    private async Task<bool> BuildCore(bool emit, CancellationToken cancellationToken = default)
    {
        var success = true;
        foreach (var x in this.Projects.Values)
        {
            success &= emit ? await x.Generate(cancellationToken) : await x.Check(cancellationToken);
        }

        return success;
    }
}
