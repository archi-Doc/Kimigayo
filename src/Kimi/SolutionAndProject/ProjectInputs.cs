// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi;

/// <summary>The inputs that a check of a project has for one target and mode (SPEC 23.2.1; IMPL 20.1, 20.5): its lock file, the graph of its
/// dependencies with their sources, its own sources and its TestSources. It decides which they are and gives each with its content or its
/// failure; the check judges them.</summary>
/// <remarks>
/// A part is read when it is asked for. A check asks for each where it judges it, so what ends the check ends its reading: a unit counts for
/// the documents whose sources it read (SPEC 23.4), and one that ends before its sources says nothing of them. Whoever asks for every part
/// (<see cref="ReadAll"/>) for every target in both modes, or without a target where the project has none, has read whatever a check of the
/// loaded project can ask for.
/// </remarks>
internal sealed class ProjectInputs
{
    private readonly Project project;
    private readonly string? target;
    private readonly bool test;
    private readonly CheckInputSource? source;
    private readonly CancellationToken cancellationToken;
    private readonly HashSet<string>? testSources;
    private DependencyResolution? resolution;

    /// <summary>Initializes a new instance of the <see cref="ProjectInputs"/> class; nothing is read.</summary>
    /// <param name="project">The loaded project.</param>
    /// <param name="target">The target, or null where the project's selection gives none; a check then reads the lock file alone.</param>
    /// <param name="mode">The mode.</param>
    /// <param name="source">The source that reads them, or null for a project made in memory, which has no input.</param>
    /// <param name="cancellationToken">Cancels the resolution of the graph.</param>
    public ProjectInputs(Project project, string? target, CheckMode mode, CheckInputSource? source, CancellationToken cancellationToken)
    {
        this.project = project;
        this.target = target;
        this.test = mode == CheckMode.Test;
        this.source = source;
        this.cancellationToken = cancellationToken;

        // IMPL 20.1: the TestSources are compared at the project directory; a project without one is the current directory's.
        var directory = Path.GetFullPath(project.Directory.Length == 0 ? "." : project.Directory);
        this.Invalid = DependencyConfiguration.Validate(project.ProjectFile, directory, out this.testSources);
    }

    /// <summary>Gets the configuration's failures, one note each (SPEC 23.1.2); with one, no input of the project is known.</summary>
    public IReadOnlyList<string> Invalid { get; }

    /// <summary>Gets the resolution of the project's graph (IMPL 20.5), whose nodes hold their sources; null where the check has no graph,
    /// without a target, in Product mode without <c>Dependencies</c> and for a project without a project file.</summary>
    public DependencyResolution? Resolution
        => this.resolution ??= this.target is { } target && this.project.FilePath is { } path && (this.test || this.project.ProjectFile.Dependencies.Count != 0)
            ? DependencyResolver.Resolve(path, this.Source, target, this.project.LanguageVersion, this.cancellationToken, this.project.ProjectFile, this.test)
            : null;

    /// <summary>Gets the graph of the mode, resolved or not; null where the check has none.</summary>
    public DependencyPartition? Graph
        => this.test ? this.Resolution?.Test : this.Resolution?.Product;

    private CheckInputSource Source => this.source ?? throw new InvalidOperationException("A project with input files is checked without a source that reads them.");

    /// <summary>Reads every part, whatever a check would find in the one before it: nothing with an invalid configuration, else the lock file
    /// where there is a project file, and the sources, for which the graph is resolved.</summary>
    public void ReadAll()
    {
        if (this.Invalid.Count == 0)
        {
            if (this.project.FilePath is not null)
            {
                this.ReadLock();
            }

            this.ReadSources();
        }
    }

    /// <summary>Reads the lock file beside the project file.</summary>
    /// <returns>The bytes or the failure; exactly one is set.</returns>
    public (byte[]? Content, Exception? Failure) ReadLock()
        => DependencyLock.Read(DependencyLock.PathForProject(this.project.FilePath!), this.Source);

    /// <summary>Gives every source of the check in command order, each with its content or its failure: the graph's, which its resolution
    /// read (DECISIONS R9-M33), or the project's own; then, in Test mode, its TestSources in ordinal order.</summary>
    /// <returns>The sources, each with the module it belongs to.</returns>
    public List<(string Path, SourceContent? Content, Exception? Failure, int Module, bool IsTestOnly)> ReadSources()
    {
        var reads = new List<(string Path, SourceContent? Content, Exception? Failure, int Module, bool IsTestOnly)>();
        if (this.Graph is { } graph)
        {
            for (var i = 0; i < graph.Nodes.Length; i++)
            {
                var input = graph.Nodes[i].Input;
                foreach (var item in input.Sources)
                {
                    reads.Add((Path.Combine(Path.GetDirectoryName(input.Path)!, item.LogicalPath), item.Content, item.Failure, i, false));
                }
            }
        }
        else
        {
            foreach (var path in this.project.KimiFiles)
            {
                if (this.testSources?.Contains(Path.GetFullPath(path)) != true)
                {
                    Add(path, false);
                }
            }
        }

        if (this.test && this.testSources is not null)
        {
            foreach (var path in this.testSources.Order(StringComparer.Ordinal))
            {
                Add(path, true);
            }
        }

        return reads;

        void Add(string path, bool isTestOnly)
        {
            var (content, failure) = this.Source.ReadSourceOrFailure(path);
            reads.Add((path, content, failure, 0, isTestOnly));
        }
    }
}
