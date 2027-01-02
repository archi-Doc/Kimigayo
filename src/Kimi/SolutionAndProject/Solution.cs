// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using Kimi.Checking;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Diagnostics;

namespace Kimi;

/// <summary>
/// Represents a build solution containing one or more Kimigayo projects.
/// </summary>
/// <remarks>A solution is the Kimigayo equivalent of a C# solution.</remarks>
public class Solution
{
    /// <summary>What an entry says where the selection is empty and it needs a project (IMPL 20.3.1).</summary>
    internal const string EmptySelection = "The selection is empty: the solution's Projects lists no project.";

    // The host's file-name rule, read once (IMPL 20.3.1): the characters no file name holds (Path.GetInvalidFileNameChars: NUL on every
    // host; on Windows also " < > | : * ? and U+0001-U+001F), without the separators, which divide the names.
    private static readonly SearchValues<char> NotInNames = SearchValues.Create([.. Path.GetInvalidFileNameChars().Except([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])]);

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

    /// <summary>Gets a value indicating whether an input folder of <see cref="LoadForBuild"/> has neither a solution nor a project file, which fails it.</summary>
    internal bool IsNothingThere { get; private set; }

    /// <summary>Initializes a new instance of the <see cref="Solution"/> class.</summary>
    /// <param name="kimigayo">The owning compiler service.</param>
    public Solution(Kimigayo kimigayo)
    {
        this.kimigayo = kimigayo;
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
        this.IsNothingThere = false;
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
                    this.IsNothingThere = true;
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

        // Each solution's read is its own requirement and each of its failures its own record (SPEC 23.1.2); with the rule met there is
        // one.
        foreach (var x in solutions)
        {
            this.ReadFile(x, failures, logger);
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

    // IMPL 20.3.1: a selected input that cannot be read is the command's Input error, as a missing or unsupported one is, and a word
    // holding a name no file can have (FullPath).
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

    // Whether a name of a path is one that no file on this host can have; the root is no name.
    internal static bool HasNoFileName(string path) => path.AsSpan(Path.GetPathRoot(path.AsSpan()).Length).ContainsAny(NotInNames);

    // A path made full from the invocation directory (IMPL 20.3, 20.3.1), every path word's: an input's (Resolve, run's executable)
    // and each path option's. Each failure is the command's Input error (DECISIONS R9-M12, R9-M32): a word holding a name no file on
    // this host can have, named as written and decided before any host call, which would refuse it with the host's text (GetFullPath a
    // NUL, the work's use the rest; the root, a drive, a UNC share or a device prefix, is no name); the host's refusal to make the word
    // full (CheckInputSource.IsReadFailure: the empty word, a word of spaces on Windows, a NUL in the root, a name past the host's
    // limit), naming the word with the host's text; and an ill-formed result, which only the invocation directory gives (the words are
    // well-formed, KimiOptions.Read).
    internal static string FullPath(string path)
    {
        if (HasNoFileName(path))
        {
            throw new CommandInputException($"Invalid path: '{path}' holds a name no file on this host can have.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            throw new CommandInputException($"Invalid path: '{path}': {ex.Message}");
        }

        return UnicodeNameHelper.IsWellFormed(full) ? full : throw new CommandInputException("Invalid path: the invocation directory is not well-formed UTF-16");
    }

    /// <summary>Loads discovered project files or creates implicit single-source projects. A unit that cannot be loaded is a failed unit
    /// (SPEC 23.2.3): its records, no entry in <see cref="Projects"/>, and the remaining units still load.</summary>
    /// <param name="logger">The project-load logger.</param>
    /// <param name="observed">What the command's execution observes: each input once for all its projects, each of which reads by its own reader.</param>
    internal void PrepareProject(ILogger? logger, ObservedInputs observed)
    {
        foreach (var x in this.SolutionFile.Projects)
        {
            _ = this.LoadProject(logger, x, new UnitInputs(observed.Read), out var loaded);
            if (loaded is null)
            {
                continue;
            }

            this.Projects[x] = loaded;
            var implicitLabel = loaded.FilePath is null ? ", implicit" : string.Empty;
            var selectedTarget = string.IsNullOrEmpty(this.KimiOptions.Target) ? string.Empty : " | Target: " + this.KimiOptions.Target;
            var settings = loaded.ProjectFile;
            this.kimigayo.WriteLine(
                DiagnosticSeverity.Information,
                $"Project: {loaded.Name} ({Path.GetFileName(x)}{implicitLabel}) | Targets: {string.Join(", ", settings.Targets)} | OutputKind: {settings.OutputKind} | Optimization: {settings.Optimization}{selectedTarget}");
        }
    }

    // One selected input's load (IMPL 20.3.1): the one loader's (Project.Load: either kind, its records and its fault written through
    // this solution's service), then this selection's settings on the loaded unit (Configure); otherwise the failed unit's output, which
    // the JSON form publishes and the text entries read only as a unit that did not load. Readers: PrepareProject, build --Native
    // (BuildCommand) and the JSON form (CheckJsonOutput).
    internal CheckOutput? LoadProject(ILogger? logger, string input, CheckInputSource inputs, out Project? project)
    {
        var failed = Project.Load(this.kimigayo, logger, input, inputs, this.KimiOptions.Target, out project);
        if (project is not null)
        {
            this.Configure(project, inputs);
        }

        return failed;
    }

    private static string Resolve(string input)
    {
        // A word holding a name no file on this host can have is an invalid input (IMPL 20.3.1: an error, never a reason to try the next
        // candidate): FullPath's record, before any attribute read.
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
    // is the native spelling, which records, project names and reads use; the '/' spelling is only the key. Unit order reaches Build
    // through the Projects dictionary's insertion order, which .NET does not guarantee; a consumer that depends on that order reads
    // SolutionFile.Projects.
    private static void Retain(List<string> paths)
    {
        var kept = new Dictionary<string, string>(paths.Count, SourceIdentity.PathComparer);
        foreach (var path in paths)
        {
            if (!kept.TryGetValue(path, out var spelling) || UnicodeNameHelper.ScalarOrder.Compare(SourceIdentity.Spelling(path), SourceIdentity.Spelling(spelling)) < 0)
            {
                kept[path] = path;
            }
        }

        paths.Clear();
        paths.AddRange(kept.Values.OrderBy(SourceIdentity.Spelling, UnicodeNameHelper.ScalarOrder));
    }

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

    // A selected solution file's read (IMPL 20.1, 20.2, 20.3.1): the file's bytes, the configuration walk over SolutionFile.Settings, a
    // present LangVersion checked by the project's one predicate (IMPL 20.2.2), then each entry made absolute without '.' or '..'
    // segments (SPEC 23.2.3; links unresolved). Each failure is one of the selection's Input errors naming the file and its cause (SPEC
    // 23.1.2), added to failures; the solution is kept only without one. Only the two host calls are classified
    // (CheckInputSource.IsReadFailure); the walk classifies its own, and any other exception is the compiler's. The checks read the
    // constructed file, so a failed element, which Keep leaves out, is neither checked again nor named.
    private void ReadFile(string path, List<string> failures, ILogger? logger)
    {
        var count = failures.Count;
        byte[] utf8;
        try
        {
            utf8 = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            failures.Add($"The solution '{path}' could not be loaded: {ex.Message}");
            logger?.GetWriter()?.Write(Hashed.Solution.NotLoaded, path);
            return;
        }

        List<string>? notes = null;
        var file = ConfigurationText.Read<SolutionFile>(utf8, SolutionFile.Settings, "solution file", ref notes);
        if (file?.LangVersion is { } version && !Compilation.IsSupportedLanguageVersion(version))
        {
            (notes ??= []).Add(DiagnosticEntries.TryGet(DiagnosticCode.UnsupportedLanguageVersion_Kd, out var entry) ?
                entry.FormatMessage(version, Compilation.CurrentLanguageVersion) : throw new InvalidOperationException("The catalog has no UnsupportedLanguageVersion_Kd."));
        }

        if (notes is not null)
        {
            foreach (var note in notes)
            {
                failures.Add($"Invalid solution configuration '{path}': {note}");
            }
        }

        // A selected file's full path has a directory.
        var directory = Path.GetDirectoryName(path)!;
        for (var i = 0; file is not null && i < file.Projects.Count; i++)
        {
            try
            {
                file.Projects[i] = Path.GetFullPath(file.Projects[i], directory);
            }
            catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
            {
                failures.Add($"Invalid solution configuration '{path}': a Projects entry is not a path the host can name: {ex.Message}");
            }
        }

        if (failures.Count != count)
        {
            logger?.GetWriter()?.Write(Hashed.Solution.NotLoaded, path);
            return;
        }

        this.SolutionFile = file!;
        logger?.GetWriter()?.Write(Hashed.Solution.Loaded, path);
    }

    // A selected unit's settings (IMPL 20.2.2, 20.3; PLAN G1631), set once when the unit is loaded for this selection: its options (the
    // command's --Target and --Debug; a solution LoadForBuild did not fill holds the defaults), the solution's LangVersion, which
    // applies where the project omits its own, and the reader that loaded it, which its checks and builds go on asking. Caller:
    // LoadProject, every entry's load of either kind. Readers (Compilation, ProjectInputs, the project's target selection, TestCatalog)
    // and every command's step set none of them; CheckService.Run sets a check unit's own target and Debug (SPEC 23.2.1).
    private void Configure(Project project, CheckInputSource inputs)
    {
        project.InputSource = inputs;
        project.KimiOptions = this.KimiOptions;
        project.SolutionLanguageVersion = this.SolutionFile.LangVersion;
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
