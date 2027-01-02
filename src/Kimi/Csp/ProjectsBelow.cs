// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Command;

#pragma warning disable SA1402 // The selection and the walk answer one question: which project a client means.

namespace Kimi.Csp;

/// <summary>What <c>kimi check</c> selects in a folder (IMPL 20.3.1), with one input word or none.</summary>
/// <param name="Projects">The selected projects; none where the selection fails or is empty.</param>
/// <param name="Reasons">The selection's own words for selecting none.</param>
internal sealed record ProjectSelection(SourceIdentity[] Projects, IReadOnlyList<string> Reasons)
{
    /// <summary>Gets a value indicating whether the folder has neither a solution nor a project file, so that none is meant; not where there are several or one that fails.</summary>
    public bool IsNothing => this.Reasons is [var only] && only.StartsWith(Solution.NothingThere, StringComparison.Ordinal);

    /// <summary>Makes the selection of a command that is run in a folder.</summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <param name="word">The input word, or null for none.</param>
    /// <returns>The selection.</returns>
    public static ProjectSelection Select(string folder, string? word)
    {
        var solution = new Solution(Kimigayo.CreateSilent());
        try
        {
            solution.LoadForBuild(null, new(), [word is null ? folder : Path.Combine(folder, word)]);
        }
        catch (CommandInputException ex)
        {
            return new([], ex.Messages);
        }

        return solution.SolutionFile.Projects is { Count: > 0 } projects ? new([.. projects.Select(SourceIdentity.FromPath)], []) : new([], [Solution.EmptySelection]);
    }
}

/// <summary>The project files below a folder with the projects that they name as dependencies: which projects a client can name, and which use one.
/// The walk is breadth first, in ordinal order within a folder, without <c>bin</c>, <c>obj</c>, folders whose name begins with <c>.</c> and links to
/// folders, and has an end: it says whether it saw everything there.</summary>
internal sealed class ProjectsBelow
{
    /// <summary>The most folders that a walk reads.</summary>
    public const int MaximumFolders = 1_000;

    /// <summary>The most project files that a walk takes.</summary>
    public const int MaximumProjects = 200;

    private readonly List<(SourceIdentity Project, string[] Named)> projects = [];
    private readonly List<string> unread = [];

    private ProjectsBelow(string folder)
    {
        this.Folder = folder;
    }

    /// <summary>What ends a walk early: <see cref="MaximumFolders"/> or <see cref="MaximumProjects"/>.</summary>
    public enum Bound : byte
    {
        Folders,
        Projects,
    }

    /// <summary>Gets the folder.</summary>
    public string Folder { get; }

    /// <summary>Gets the project files, the nearest to the folder first.</summary>
    public IEnumerable<SourceIdentity> Projects => this.projects.Select(static x => x.Project);

    /// <summary>Gets the bound that ended the walk, or null.</summary>
    public Bound? Stopped { get; private set; }

    /// <summary>Gets the folders that could not be read and the project files whose dependencies cannot be told, in the walk's order.</summary>
    public IReadOnlyList<string> Unread => this.unread;

    /// <summary>Walks the folders.</summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>What was found.</returns>
    public static ProjectsBelow Look(string folder, CancellationToken cancellationToken)
    {
        var below = new ProjectsBelow(folder);
        var folders = new Queue<string>([folder]);
        for (var count = 0; below.Stopped is null && folders.TryDequeue(out var next); count++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count == MaximumFolders)
            {
                below.Stopped = Bound.Folders;
            }
            else
            {
                below.Read(next, folders);
            }
        }

        return below;
    }

    /// <summary>Gets the projects that name a project as a dependency of their Product or of their tests.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The projects, in the walk's order.</returns>
    public IEnumerable<SourceIdentity> UsersOf(SourceIdentity project)
        => this.projects.Where(x => x.Named.Contains(project.Value, SourceIdentity.PathComparer)).Select(static x => x.Project);

    // Whether a file or a folder is a link: it has a target. Not everything with the reparse attribute has one: a folder of OneDrive whose files are fetched on
    // demand has the attribute, too. What is not there is no link.
    internal static bool IsLink(FileSystemInfo entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0 && entry.LinkTarget is not null;

    private void Read(string folder, Queue<string> folders)
    {
        string[] files, inner;
        try
        {
            files = Directory.GetFiles(folder, InputKey.ProjectPattern);

            inner = [.. new DirectoryInfo(folder).EnumerateDirectories().Where(static x => !IsLink(x)).Select(static x => x.FullName)];
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            this.unread.Add(folder);
            return;
        }

        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (this.projects.Count == MaximumProjects)
            {
                this.Stopped = Bound.Projects;
                return;
            }

            this.projects.Add((SourceIdentity.FromPath(file), this.Named(file, folder)));
        }

        Array.Sort(inner, StringComparer.Ordinal);
        foreach (var x in inner)
        {
            var name = Path.GetFileName(x);
            if (!name.StartsWith('.') && !SourceIdentity.PathComparer.Equals(name, "bin") && !SourceIdentity.PathComparer.Equals(name, "obj"))
            {
                folders.Enqueue(x);
            }
        }
    }

    // The projects that a project file names. One that does not load, or whose test dependencies, which no load reads, name one that the configuration
    // does not accept, may name more than is told here.
    private string[] Named(string path, string folder)
    {
        try
        {
            var file = ProjectFile.Load(new UnitInputs(DiskReader.Read).ReadAllBytes(path));
            string[] named = [.. DependencyConfiguration.AcceptedProjects(file.Dependencies, folder), .. DependencyConfiguration.AcceptedProjects(file.TestDependencies, folder)];
            if (named.Length < file.Dependencies.Values.Concat(file.TestDependencies.Values).Count(static x => x.Project is not null))
            {
                this.unread.Add(path);
            }

            return named;
        }
        catch (Exception ex) when (ex is ProjectConfigurationException || CheckInputSource.IsReadFailure(ex))
        {
            this.unread.Add(path);
            return [];
        }
    }
}
