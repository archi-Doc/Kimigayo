// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler.Helper;
using Kimi.Compiler.Lexing;

namespace Kimi;

/// <summary>The one owner of a project configuration's rules (IMPL 20.1, 20.2, SPEC 18.4), TestSources included.</summary>
/// <remarks>
/// Input: a <see cref="ProjectFile"/>, and for the TestSources comparison the project directory. Output: one note per
/// independent failure (SPEC 23.1.2), empty and allocation-free when valid; a failure only another causes is left out.
/// Callers report each note as its own record of their code and never re-check a rule; the notes' texts are written here.
/// A configuration holds no null map, array, entry or element (<see cref="ProjectFile"/>'s load, DECISIONS R9-M31); a C#
/// caller's null is its defect (Faulted).
/// </remarks>
internal static class DependencyConfiguration
{
    internal static bool ValidPackageId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] is < 'a' or > 'z')
        {
            return false;
        }

        var separator = false;
        foreach (var c in value)
        {
            if (c is '.' or '-')
            {
                if (separator)
                {
                    return false;
                }

                separator = true;
            }
            else if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                separator = false;
            }
            else
            {
                return false;
            }
        }

        return !separator;
    }

    internal static bool ValidPackageVersion(string? value)
    {
        if (string.IsNullOrEmpty(value) || !char.IsAsciiLetterOrDigit(value[0]))
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '+'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a text names a file or directory, of the extension if one is asked for, and is no linker option: the one rule for
    /// OutputPath, a NativeLibraries Input (IMPL 20.2, 20.4) and a link manifest's paths (Build's ArtifactFiles.CheckPath).</summary>
    /// <param name="path">The text.</param>
    /// <param name="extension">The extension with its dot, or null for any.</param>
    /// <returns>Whether it is such a path.</returns>
    internal static bool ValidPath(string path, string? extension)
    {
        // An option: a leading '-', or a slash, a name and a colon. Any other leading slash begins an absolute Unix path, as another target's
        // library may have on this host; no text reaches a link line as written (GetFullPath; a library by its staged copy, StageInput).
        var colon = path.IndexOf(':');
        var option = path.StartsWith('-') || (path.StartsWith('/') && colon > 0 && path.AsSpan(1, colon - 1).IndexOfAny('/', '\\') < 0);
        return !string.IsNullOrWhiteSpace(path) && path.AsSpan().IndexOfAny("\0\r\n\"") < 0 && !option &&
            (extension is null || Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Gets every independent failure of the directory-free configuration rules, empty when valid (SPEC 23.1.2).</summary>
    /// <param name="file">The configuration.</param>
    /// <returns>One note per failure; a failure that only another causes is left out.</returns>
    internal static IReadOnlyList<string> Validate(ProjectFile file)
    {
        List<string>? failures = null;
        Collect(file, ref failures);
        return (IReadOnlyList<string>?)failures ?? [];
    }

    /// <summary>Gets every independent configuration failure at the project directory, with the TestSources entries compared as
    /// resolved paths (IMPL 20.1), and the resolved TestSources.</summary>
    /// <param name="file">The configuration.</param>
    /// <param name="directory">The full path of the project directory.</param>
    /// <param name="testSources">The resolved TestSources, or null when none is listed.</param>
    /// <returns>One note per failure, empty when valid.</returns>
    internal static IReadOnlyList<string> Validate(ProjectFile file, string directory, out HashSet<string>? testSources)
    {
        List<string>? failures = null;
        Collect(file, ref failures);
        testSources = null;
        foreach (var source in file.TestSources)
        {
            // An entry that breaks the path syntax is reported above; comparing it would depend on that failure.
            if (!ValidTestSource(source))
            {
                continue;
            }

            try
            {
                if (!(testSources ??= new(SourceIdentity.PathComparer)).Add(Path.GetFullPath(source, directory)))
                {
                    (failures ??= []).Add($"Duplicate resolved TestSources path: {source}");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                (failures ??= []).Add($"Invalid TestSources path: {ex.Message}");
            }
        }

        return (IReadOnlyList<string>?)failures ?? [];
    }

    /// <summary>Gives a project's own sources in command order (IMPL 20.1): the listed files that TestSources does not name, then for a test the
    /// TestSources in ordinal order.</summary>
    /// <param name="listed">The regular <c>*.kimi</c> files of the project directory.</param>
    /// <param name="testSources">The resolved TestSources, or null when none is listed.</param>
    /// <param name="test">Whether the tests' sources are asked for too.</param>
    /// <returns>Each source, and whether it belongs to the tests alone.</returns>
    internal static IEnumerable<(string Path, bool IsTestOnly)> OwnSources(IEnumerable<string> listed, HashSet<string>? testSources, bool test)
        => listed.Where(x => testSources?.Contains(Path.GetFullPath(x)) != true).Select(static x => (x, false))
            .Concat(test && testSources is not null ? testSources.Order(StringComparer.Ordinal).Select(static x => (x, true)) : []);

    // One reference's name, identity and source are independent.
    internal static void ValidateReference(string name, DependencyReference reference, ref List<string>? failures)
    {
        if (!IdentifierHelper.IsValidIdentifier(name) || !TokenHelper.GetKeywordOrIdentifierKind(name).IsIdentifierOrContextualKeyword() || name == "Kimi")
        {
            (failures ??= []).Add($"Invalid or reserved dependency reference name: {name}");
        }

        if (!ValidPackageId(reference.PackageId) || !ValidPackageVersion(reference.PackageVersion))
        {
            (failures ??= []).Add($"Dependency '{name}' requires a valid PackageId and exact PackageVersion.");
        }

        if ((reference.Project is not null && reference.Package is not null) ||
            (reference.Project is { } project && (string.IsNullOrWhiteSpace(project) || !project.EndsWith(".kimiproj", StringComparison.OrdinalIgnoreCase))) ||
            (reference.Package is { } package && (string.IsNullOrWhiteSpace(package) || !package.EndsWith(".kimipkg", StringComparison.OrdinalIgnoreCase))))
        {
            (failures ??= []).Add($"Dependency '{name}' must specify at most one Project (.kimiproj) or Package (.kimipkg) path.");
        }
    }

    // The project files that references name, as full paths: only those that the configuration accepts (ValidateReference, which the load applies to
    // Dependencies and test resolution to TestDependencies), so each is a project file. Readers: the watch's discovery (WorkspaceCheck), which loads
    // them, and the walk for a project's users (ProjectsBelow).
    internal static string[] AcceptedProjects(Dictionary<string, DependencyReference> references, string directory)
    {
        var paths = new List<string>(references.Count);
        foreach (var (name, reference) in references)
        {
            List<string>? invalid = null;
            ValidateReference(name, reference, ref invalid);
            if (invalid is null && reference.Project is { } project)
            {
                try
                {
                    paths.Add(Path.GetFullPath(project, directory));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // The check reports the invalid reference.
                }
            }
        }

        return paths.ToArray();
    }

    private static bool ValidTestSource(string? path)
        => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && path.AsSpan().IndexOfAny('\0', '*', '?') < 0;

    // Each check below is independent of the others.
    private static void Collect(ProjectFile file, ref List<string>? failures)
    {
        if ((file.PackageId is not null || file.PackageVersion is not null) && (!ValidPackageId(file.PackageId) || !ValidPackageVersion(file.PackageVersion)))
        {
            (failures ??= []).Add("PackageId and PackageVersion must both be supplied with valid exact identity spellings.");
        }

        foreach (var (name, reference) in file.Dependencies)
        {
            ValidateReference(name, reference, ref failures);
        }

        NativeConfiguration.Validate(file, ref failures);
        foreach (var target in file.Targets)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                (failures ??= []).Add("Targets requires nonempty, non-blank target names.");
            }
        }

        foreach (var alias in file.Alias)
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                (failures ??= []).Add("Alias requires nonempty Container paths.");
            }
        }

        foreach (var source in file.PackageSources)
        {
            if (source.Store is { } store
                ? string.IsNullOrWhiteSpace(store) || source.PackageId is not null || source.PackageVersion is not null || source.Package is not null
                : !ValidPackageId(source.PackageId) || !ValidPackageVersion(source.PackageVersion) || string.IsNullOrWhiteSpace(source.Package))
            {
                (failures ??= []).Add("PackageSources entries require either Store or PackageId, PackageVersion and Package.");
            }
        }

        if (file.Optimization is not ("O0" or "O2"))
        {
            (failures ??= []).Add("Optimization must be O0 or O2.");
        }

        if (file.OutputPath is { } output && !ValidPath(output, ".ll"))
        {
            (failures ??= []).Add("OutputPath must be a .ll path without linker options.");
        }

        // Test dependency resolution belongs to the test partition; the TestSources syntax is checked without reading those files.
        foreach (var path in file.TestSources)
        {
            if (!ValidTestSource(path))
            {
                (failures ??= []).Add("TestSources requires explicit project-relative paths without globs.");
            }
        }
    }
}
