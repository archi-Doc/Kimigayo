// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Kimi;
using Kimi.Checking;
using Xunit;

namespace XunitTest;

/// <summary>The disk as a test gives it to a load, a check or a build in place of a command: every question reads it anew, so a test may change a
/// file between two of them. A command's execution observes each input once (<see cref="ObservedInputs"/>).</summary>
internal static class TestInputs
{
    /// <summary>Creates a reader over the disk.</summary>
    /// <returns>The reader.</returns>
    public static UnitInputs Disk() => new(DiskReader.Read);

    /// <summary>Supplies the disk's states, but one path's file or listing fails with the given exception: as its state where the exception is a
    /// failure to read it, and otherwise as the supplier's own, which leaves the read, the tests' seam for an internal fault.</summary>
    /// <param name="failing">The file or the directory.</param>
    /// <param name="failure">The exception.</param>
    /// <returns>The supplier.</returns>
    public static Func<InputKey, InputState> Failing(string failing, Exception failure)
        => key => !SourceIdentity.PathComparer.Equals(key.Identity.Value, failing) ? DiskReader.Read(key) :
            CheckInputSource.IsReadFailure(failure) ? InputState.Unestablished(new(failure)) : throw failure;

    /// <summary>Makes a link to a folder: on Windows a junction, which needs no right that a symbolic link does.</summary>
    /// <param name="path">The link.</param>
    /// <param name="target">The folder.</param>
    public static void Link(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return;
        }

        using var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{path}\" \"{target}\"") { RedirectStandardOutput = true })!;
        link.WaitForExit();
        Assert.Equal(0, link.ExitCode);
    }

    /// <summary>Loads a project file, whose checks and builds then read the disk.</summary>
    /// <param name="kimigayo">The compiler service.</param>
    /// <param name="path">The project file.</param>
    /// <param name="project">The project.</param>
    /// <returns><see langword="true"/> when it loaded.</returns>
    public static bool TryCreate(Kimigayo kimigayo, string path, [MaybeNullWhen(false)] out Project project)
    {
        var inputs = Disk();
        var loaded = Project.TryCreate(kimigayo, null, path, inputs, out project, out _);
        project?.InputSource = inputs;
        return loaded;
    }

    /// <summary>Loads a selected input of either kind, whose checks and builds then read the disk.</summary>
    /// <param name="kimigayo">The compiler service.</param>
    /// <param name="input">The project file or the <c>.kimi</c> source.</param>
    /// <param name="target">The selected target, or null.</param>
    /// <param name="project">The project, or null.</param>
    /// <returns>The failed unit's output, or null when it loaded.</returns>
    public static CheckOutput? Load(Kimigayo kimigayo, string input, string? target, out Project? project)
    {
        var inputs = Disk();
        var output = Project.Load(kimigayo, null, input, inputs, target, out project);
        project?.InputSource = inputs;
        return output;
    }
}
