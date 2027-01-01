// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;

namespace Kimi;

#pragma warning disable SA1402, CS1591 // Internal graph records share one vocabulary.

/// <summary>One listed product source: its read content or its read failure, exactly one set; <c>Project.CheckFrontEnd</c>
/// establishes it.</summary>
internal sealed record DependencySource(string LogicalPath, SourceContent? Content, Exception? Failure);

internal sealed record DependencyInput(string Path, ProjectFile Configuration, DependencySource[] Sources);

internal sealed class DependencyNode(string key, DependencyInput input, int parent, string referenceName)
{
    internal string Key { get; } = key;

    internal DependencyInput Input { get; } = input;

    internal int Parent { get; } = parent;

    internal string ReferenceName { get; } = referenceName;

    internal SortedDictionary<string, string> Edges { get; } = new(StringComparer.Ordinal);
}

/// <summary>One partition: its nodes, or its independent failures (SPEC 23.1.2) when it is unresolved.</summary>
internal sealed record DependencyPartition(DependencyNode[] Nodes, ResolutionFailure[]? Failures = null)
{
    internal bool IsResolved => this.Failures is null;
}

/// <summary>One failure of a resolution: the reason code a lock records and its note.</summary>
internal readonly record struct ResolutionFailure(string Code, string Message);

internal sealed record DependencyResolution(DependencyPartition Product, DependencyPartition Test);

/// <summary>A dependency that the sources of a project can name (SPEC 18.4.1).</summary>
/// <param name="Name">Its reference name.</param>
/// <param name="ForTests">Whether the tests alone can.</param>
/// <param name="Sources">Its sources, in command order.</param>
/// <param name="Conditions">The values of its Conditions; null where preparation failed before it had them.</param>
internal sealed record DirectDependency(string Name, bool ForTests, SourceIdentity[] Sources, IReadOnlyDictionary<string, Compiler.Parsing.BasicValue>? Conditions);

/// <summary>Resolves exact Project graphs from one attempt's fixed local inputs; a given root is the project's loaded configuration.</summary>
internal sealed class DependencyResolver
{
    private readonly Dictionary<string, DependencyInput?> inputs = new(SourceIdentity.PathComparer); // null: the load failed
    private readonly string languageVersion;
    private readonly CancellationToken cancellationToken;
    private readonly CheckInputSource source;
    private string target;
    private string? rootPath;
    private ProjectFile? root;

    private DependencyResolver(string target, string languageVersion, CancellationToken cancellationToken, CheckInputSource source)
    {
        this.target = target;
        this.languageVersion = languageVersion;
        this.cancellationToken = cancellationToken;
        this.source = source;
    }

    internal static DependencyResolution Resolve(string projectPath, CheckInputSource source, string target, string languageVersion, CancellationToken cancellationToken = default, ProjectFile? root = null, bool includeTests = true)
    {
        var resolver = new DependencyResolver(target, languageVersion, cancellationToken, source);
        if (root is not null)
        {
            resolver.rootPath = Path.GetFullPath(projectPath);
            resolver.root = root;
        }

        var product = resolver.ResolvePartition(projectPath, false);
        var test = !product.IsResolved ? new DependencyPartition([], [new("ProductUnresolved", "The product dependency partition is unresolved.")]) :
            includeTests ? resolver.ResolvePartition(projectPath, true) : new([], [new("NotRequested", "Only product dependencies were requested.")]);
        return new(product, test);
    }

    // SPEC 18.4.2: one release has one content. A difference in its configuration, its listing or the bytes of a pair both inputs read
    // decides it (false); with none, a pair holding a failed read leaves it undecided: false, with unread the first input whose read
    // failed (DECISIONS R9-M33).
    private static bool SameInput(DependencyInput a, DependencyInput b, string languageVersion, out DependencyInput? unread)
    {
        unread = null;
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        var x = a.Configuration;
        var y = b.Configuration;
        if ((x.LangVersion ?? languageVersion) != (y.LangVersion ?? languageVersion) || x.OutputKind != y.OutputKind ||
            x.CompileTimeSettings.Count != y.CompileTimeSettings.Count || x.Dependencies.Count != y.Dependencies.Count || a.Sources.Length != b.Sources.Length ||
            !new HashSet<string>(Compiler.Compilation.EffectiveAliases(x.Alias), StringComparer.Ordinal).SetEquals(Compiler.Compilation.EffectiveAliases(y.Alias)))
        {
            return false;
        }

        foreach (var (name, value) in x.CompileTimeSettings)
        {
            if (!y.CompileTimeSettings.TryGetValue(name, out var other) || value != other)
            {
                return false;
            }
        }

        foreach (var (name, reference) in x.Dependencies)
        {
            if (!y.Dependencies.TryGetValue(name, out var other) || reference.PackageId != other.PackageId || reference.PackageVersion != other.PackageVersion || (reference.Project is null) != (other.Project is null))
            {
                return false;
            }
        }

        DependencyInput? undecided = null;
        for (var i = 0; i < a.Sources.Length; i++)
        {
            var (first, second) = (a.Sources[i].Content, b.Sources[i].Content);
            if (a.Sources[i].LogicalPath != b.Sources[i].LogicalPath || (first is not null && second is not null && !first.SameBytes(second)))
            {
                return false;
            }

            undecided ??= first is null ? a : second is null ? b : null;
        }

        unread = undecided;
        return undecided is null;
    }

    private static void ValidateAcyclic(List<DependencyNode> nodes, List<ResolutionFailure> failures)
    {
        var indices = new Dictionary<string, int>(nodes.Count, StringComparer.Ordinal);
        var incoming = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            indices.Add(nodes[i].Key, i);
        }

        foreach (var node in nodes)
        {
            foreach (var key in node.Edges.Values)
            {
                incoming[indices[key]]++;
            }
        }

        var ready = new Queue<int>();
        for (var i = 0; i < incoming.Length; i++)
        {
            if (incoming[i] == 0)
            {
                ready.Enqueue(i);
            }
        }

        var visited = 0;
        while (ready.TryDequeue(out var index))
        {
            visited++;
            foreach (var key in nodes[index].Edges.Values)
            {
                var child = indices[key];
                if (--incoming[child] == 0)
                {
                    ready.Enqueue(child);
                }
            }
        }

        if (visited != nodes.Count)
        {
            // Every residual node has a residual predecessor. Following one per node
            // finds a closed cycle, including when the first residual node is downstream.
            var predecessor = new int[nodes.Count];
            for (var i = 0; i < nodes.Count; i++)
            {
                if (incoming[i] != 0)
                {
                    foreach (var key in nodes[i].Edges.Values)
                    {
                        var child = indices[key];
                        if (incoming[child] != 0)
                        {
                            predecessor[child] = i;
                        }
                    }
                }
            }

            var current = Array.FindIndex(incoming, static x => x != 0);
            var positions = new Dictionary<int, int>();
            var chain = new List<int>();
            while (positions.TryAdd(current, chain.Count))
            {
                chain.Add(current);
                current = predecessor[current];
            }

            var names = new List<string>();
            for (var i = chain.Count - 1; i >= positions[current]; i--)
            {
                names.Add(nodes[chain[i]].Key);
            }

            names.Add(names[0]);
            failures.Add(new("Cycle", $"Dependency cycle {string.Join(" -> ", names)}; reachable through {DependencyPath(nodes, current)}."));
        }
    }

    private static string DependencyPath(List<DependencyNode> nodes, int index, string? last = null)
    {
        var names = new List<string>();
        if (last is not null)
        {
            names.Add(last);
        }

        while (index > 0)
        {
            names.Add(nodes[index].ReferenceName);
            index = nodes[index].Parent;
        }

        names.Add("root");
        names.Reverse();
        return string.Join(" -> ", names);
    }

    private static KeyValuePair<string, DependencyReference>[] Sorted(IEnumerable<KeyValuePair<string, DependencyReference>> references)
    {
        var sorted = references.ToArray();
        Array.Sort(sorted, static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        return sorted;
    }

    // The root's test references belong to the test partition, which validates them here; an invalid one is recorded, not resolved.
    private static List<KeyValuePair<string, DependencyReference>> ValidTestReferences(
        Dictionary<string, DependencyReference> references, List<ResolutionFailure> failures)
    {
        var valid = new List<KeyValuePair<string, DependencyReference>>(references.Count);
        foreach (var pair in references)
        {
            List<string>? invalid = null;
            DependencyConfiguration.ValidateReference(pair.Key, pair.Value, ref invalid);
            if (invalid is null)
            {
                valid.Add(pair);
                continue;
            }

            foreach (var note in invalid)
            {
                failures.Add(new("InvalidTestDependencies", note));
            }
        }

        return valid;
    }

    // SPEC 23.1.2: each independent failure of the graph is recorded. A node that fails to load adds no children, a failed reference
    // adds no edge, and without the root or its target nothing else resolves: those dependents are left out.
    private DependencyPartition ResolvePartition(string projectPath, bool includeTests)
    {
        var failures = new List<ResolutionFailure>();
        if (this.Load(projectPath, failures) is not { } root)
        {
            return new([], [.. failures]);
        }

        // IMPL 20.3: the root's target is its selection (ProjectFile.SelectTarget), whose failure is the partition's.
        var (target, failure) = root.Configuration.SelectTarget(this.target);
        if (failure is not null)
        {
            return new([], [new("TargetSelection", failure)]);
        }

        this.target = target!;

        var identities = new Dictionary<(string Id, string Version), int>();
        var paths = new HashSet<string>(this.inputs.Comparer) { root.Path };
        var pending = new List<(DependencyInput Input, int Index)> { (root, 0) };
        var nodes = new List<DependencyNode> { new("root", root, -1, string.Empty) };
        if (root.Configuration.PackageId is { } rootId)
        {
            identities.Add((rootId, root.Configuration.PackageVersion!), 0);
        }

        for (var next = 0; next < pending.Count; next++)
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            var (input, index) = pending[next];
            this.ValidateEnvironment(input, failures);
            AddReferences(Sorted(input.Configuration.Dependencies));
            if (includeTests && index == 0)
            {
                AddReferences(Sorted(ValidTestReferences(input.Configuration.TestDependencies, failures)));
            }

            void AddReferences(KeyValuePair<string, DependencyReference>[] references)
            {
                foreach (var (name, reference) in references)
                {
                    this.cancellationToken.ThrowIfCancellationRequested();
                    if (this.Reference(nodes, input, index, name, reference, failures) is not { } child)
                    {
                        continue;
                    }

                    var identity = (reference.PackageId, reference.PackageVersion);
                    if (!identities.TryGetValue(identity, out var childIndex))
                    {
                        childIndex = nodes.Count;
                        identities.Add(identity, childIndex);
                        nodes.Add(new(reference.PackageId + "@" + reference.PackageVersion, child, index, name));
                    }
                    else if (!SameInput(nodes[childIndex].Input, child, this.languageVersion, out var unread))
                    {
                        var release = $"{reference.PackageId}@{reference.PackageVersion}";
                        var pair = $"{DependencyPath(nodes, childIndex)} ('{nodes[childIndex].Input.Path}') and " +
                            $"{DependencyPath(nodes, index, name)} ('{child.Path}')";
                        failures.Add(unread is null ? new("ConflictingInput", $"Conflicting inputs for {release}: {pair}.") :
                            new("InvalidProjectInput", $"Inputs for {release} cannot be compared: {pair}; a source of '{unread.Path}' could not be read."));
                        continue;
                    }

                    var key = nodes[childIndex].Key;
                    if (nodes[index].Edges.TryGetValue(name, out var previous) && previous != key)
                    {
                        failures.Add(new("ReferenceReassignment", $"Test dependencies cannot reassign product reference '{name}'."));
                        continue;
                    }

                    nodes[index].Edges[name] = key;
                    if (paths.Add(child.Path))
                    {
                        pending.Add((child, childIndex));
                    }
                }
            }
        }

        ValidateAcyclic(nodes, failures);
        return failures.Count == 0 ? new(nodes.ToArray()) : new([], [.. failures]);
    }

    // Loads one reference's project; a failure of the reference is recorded and returns null, so no edge is added.
    private DependencyInput? Reference(
        List<DependencyNode> nodes, DependencyInput input, int index, string name, DependencyReference reference, List<ResolutionFailure> failures)
    {
        if (reference.Project is null)
        {
            failures.Add(new("UnsupportedPackage", $"Source Package loading remains unimplemented: {DependencyPath(nodes, index, name)}."));
            return null;
        }

        if (this.Load(Path.Combine(Path.GetDirectoryName(input.Path)!, reference.Project), failures) is not { } child)
        {
            return null;
        }

        if (child.Configuration.PackageId != reference.PackageId || child.Configuration.PackageVersion != reference.PackageVersion)
        {
            var message = $"Requested {reference.PackageId}@{reference.PackageVersion} at {DependencyPath(nodes, index, name)}; " +
                $"'{child.Path}' declares {child.Configuration.PackageId}@{child.Configuration.PackageVersion}.";
            failures.Add(new("IdentityMismatch", message));
            return null;
        }

        if (this.inputs.Comparer.Equals(child.Path, nodes[0].Input.Path))
        {
            failures.Add(new("Cycle", $"Dependency cycle returns to the root: {DependencyPath(nodes, index, name)}."));
            return null;
        }

        if (child.Configuration.OutputKind != OutputKind.Library)
        {
            failures.Add(new("NotLibrary", $"Dependency {DependencyPath(nodes, index, name)} must name a Library Project: '{child.Path}'."));
            return null;
        }

        return child;
    }

    // Loads one project; each failure of its path, project file, configuration or listing is recorded and the node is not created (its
    // children depend on it). Each product source's read, its content or its failure, is kept in its DependencySource and the node is
    // created; the front end establishes it (DECISIONS R9-M33). A failed load is remembered, so a project that several references
    // reach is reported once (SPEC 23.1.2). Only the load's own calls are classified, each where it reads (SPEC 23.2.3, PLAN G1010): the
    // path's naming, the project file's read and the listing (CheckInputSource.IsReadFailure), each source's read as the front end's
    // other reads (CheckInputSource.ReadSourceOrFailure, DECISIONS R9-M33), and the configuration's parse and rules (ProjectFile.Load's
    // one type); any other exception is the compiler's and ends the project's own result. A project's root is its loaded configuration
    // (Project.ProjectFile, given by Project.BuildTarget), neither read nor parsed again; restore's root is loaded here as every other
    // node is. The configuration's rules below run for every node.
    private DependencyInput? Load(string path, List<ResolutionFailure> failures)
    {
        this.cancellationToken.ThrowIfCancellationRequested();
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            return Unloaded(ex);
        }

        if (this.inputs.TryGetValue(path, out var input))
        {
            return input;
        }

        var file = this.root is not null && this.inputs.Comparer.Equals(path, this.rootPath) ? this.root : null;
        if (file is null)
        {
            byte[] bytes;
            try
            {
                bytes = this.source.ReadAllBytes(path);
            }
            catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
            {
                return Unloaded(ex);
            }

            try
            {
                file = ProjectFile.Load(bytes);
            }
            catch (ProjectConfigurationException ex)
            {
                Invalid(path, ex.Failures, failures);
                return this.inputs[path] = null;
            }
        }

        var directory = Path.GetDirectoryName(path)!;
        if (Invalid(path, DependencyConfiguration.Validate(file, directory, out var tests), failures))
        {
            return this.inputs[path] = null;
        }

        string[] listed;
        try
        {
            listed = this.source.GetFiles(directory, "*.kimi");
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            return Unloaded(ex);
        }

        var sources = new List<DependencySource>(listed.Length);
        foreach (var (source, _) in DependencyConfiguration.OwnSources(listed, tests, false))
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            var (content, failure) = this.source.ReadSourceOrFailure(source);
            sources.Add(new(Path.GetFileName(source), content, failure));
        }

        input = new(path, file, sources.ToArray());
        this.inputs.Add(path, input);
        return input;

        DependencyInput? Unloaded(Exception ex)
        {
            failures.Add(new("InvalidProjectInput", ex.Message));
            return this.inputs[path] = null;
        }

        static bool Invalid(string path, IReadOnlyList<string> notes, List<ResolutionFailure> failures)
        {
            foreach (var note in notes)
            {
                failures.Add(new("InvalidConfiguration", $"Invalid project configuration '{path}': {note}"));
            }

            return notes.Count != 0;
        }
    }

    private void ValidateEnvironment(DependencyInput input, List<ResolutionFailure> failures)
    {
        if (!input.Configuration.Targets.Contains(this.target, StringComparer.Ordinal))
        {
            failures.Add(new("TargetMismatch", $"Project '{input.Path}' does not allow target '{this.target}'."));
        }

        if ((input.Configuration.LangVersion ?? this.languageVersion) != this.languageVersion)
        {
            failures.Add(new("LanguageMismatch", $"Project '{input.Path}' requires a different language version."));
        }
    }
}
