// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;

namespace Kimi.Csp;

/// <summary>The project's own sources on one state of it, those that are there and those that can come, and which of them may be edited (settled design 6.1): those in its
/// folder. A lone <c>.kimi</c> is its project's only one.</summary>
internal sealed class EditableSources
{
    private readonly Snapshot snapshot;
    private readonly string folder;
    private readonly bool lone;
    private readonly HashSet<string>? testSources;
    private readonly Project? project;

    /// <summary>Initializes a new instance of the <see cref="EditableSources"/> class.</summary>
    /// <param name="snapshot">The state.</param>
    /// <param name="lone">Whether the input is a lone <c>.kimi</c>.</param>
    /// <param name="project">The project as the state loads it, or null where it does not; not asked for a lone <c>.kimi</c>.</param>
    public EditableSources(Snapshot snapshot, bool lone, Project? project)
    {
        this.snapshot = snapshot;
        this.folder = Path.GetDirectoryName(snapshot.Input.Value)!;
        this.lone = lone;
        this.project = project;
        this.None = lone ? null : project is null ? EditReason.ProjectNotLoaded :
            DependencyConfiguration.Validate(project.ProjectFile, this.folder, out this.testSources).Count != 0 ? EditReason.ConfigurationRefused : null;
    }

    /// <summary>Gets why no source of the project is known; null where they are.</summary>
    public EditReason? None { get; }

    /// <summary>Gets the project's own sources that are there, in command order; none where no source is known.</summary>
    /// <returns>The documents, those outside the project's folder among them.</returns>
    public SourceIdentity[] All()
        => this.None is not null ? [] : this.lone ? [this.snapshot.Input] : [.. DependencyConfiguration.OwnSources(this.snapshot.Read(InputKey.Listing(this.folder, InputKey.SourcePattern)).Names!, this.testSources, true)
            .Select(static x => SourceIdentity.FromPath(x.Path)).Where(x => this.snapshot.StateOf(x)?.Absent != true)];

    /// <summary>Tells whether a source belongs to the tests alone.</summary>
    /// <param name="file">The source, as the project spells it.</param>
    /// <returns><see langword="true"/> for one of <c>TestSources</c>.</returns>
    public bool IsForTests(SourceIdentity file) => this.testSources?.Contains(file.Value) == true;

    /// <summary>Gets the names of the other modules that the project's sources can name: the library and the dependencies (SPEC 18.4.1), each with whether the tests alone can.</summary>
    public IEnumerable<(string Name, bool ForTests)> Modules
        => this.project?.ProjectFile is not { } file ? [(WrittenProject.Library, false)] : [(WrittenProject.Library, false), .. file.Dependencies.Keys.Select(static x => (x, false)), .. file.TestDependencies.Keys.Except(file.Dependencies.Keys).Select(static x => (x, true))];

    /// <summary>Tells why a file may not be edited.</summary>
    /// <param name="file">The file.</param>
    /// <param name="own">The file as the project spells it, where it is one of its sources.</param>
    /// <returns>The reason, or null where it may.</returns>
    public EditReason? Refuse(SourceIdentity file, out SourceIdentity own)
        => this.Seek(file, out own) ?? (this.lone ? this.Behind(own.Value) :
            SourceIdentity.Under(own.Value, this.folder) == 0 ? EditReason.OutsideTheProject : Solution.HasNoFileName(own.Value) ? EditReason.NoFileName : this.Behind(own.Value));

    /// <summary>Tells why a file is no source of the project. One that may not be edited, since it lies elsewhere, can be a source all the same.</summary>
    /// <param name="file">The file.</param>
    /// <param name="own">The file as the project spells it, where it is one of its sources.</param>
    /// <returns>The reason, or null where it is or can be one.</returns>
    public EditReason? Seek(SourceIdentity file, out SourceIdentity own)
    {
        own = file;
        if (this.None is { } reason)
        {
            return reason;
        }

        if (this.lone)
        {
            return file != this.snapshot.Input ? EditReason.SecondFileOfALoneSource : null;
        }

        // A new file is one that the folder's listing would have.
        var listing = InputKey.Listing(this.folder, InputKey.SourcePattern);
        IEnumerable<string> listed = this.snapshot.Read(listing).Names!;
        var sources = DependencyConfiguration.OwnSources(InputKey.TryGetListing(file, out var shown) && shown == listing ? listed.Append(file.Value) : listed, this.testSources, true);
        var source = sources.Select(static x => x.Path).FirstOrDefault(x => SourceIdentity.PathComparer.Equals(x, file.Value));
        if (source is null)
        {
            return file == this.snapshot.Input || file == SourceIdentity.FromPath(DependencyLock.PathForProject(this.snapshot.Input.Value)) ? EditReason.ProjectOrLockFile :
                file.IsBuiltIn || this.snapshot.StateOf(file) is not null ? EditReason.DependencyFile :
                SourceIdentity.Under(file.Value, this.folder) == 0 ? EditReason.OutsideTheProject : EditReason.NoSource;
        }

        own = SourceIdentity.FromPath(source);
        return null;
    }

    // Whether the file, or a folder between the project's and it, is a link now: then the file is elsewhere. The project's folder itself may be one.
    private EditReason? Behind(string source)
    {
        try
        {
            for (var path = source; path.Length > this.folder.Length; path = Path.GetDirectoryName(path)!)
            {
                if (ProjectsBelow.IsLink(path == source ? new FileInfo(path) : new DirectoryInfo(path)))
                {
                    return EditReason.BehindALink;
                }
            }

            return null;
        }
        catch (Exception ex) when (CheckInputSource.IsReadFailure(ex))
        {
            return EditReason.DiskNotAsked;
        }
    }
}
