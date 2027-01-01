// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the folder in which one server builds and runs: <root>/<12 hexadecimal digits>, in it `.server`, which the server holds open and shares with nobody,
// p<n> for each program and r<n> for each run.
// Input: the root. Output: the folder of a program or a run, and its end.
// Invariants: a folder whose `.server` somebody holds is a living server's, and no other touches it; the system lets the file go with the process, however
// that ends. Who makes a folder first deletes those of the dead, holding their `.server`, which goes only where nothing else is left, so that a folder that
// could not be deleted whole is found again. So one without the file is being made, or is an empty rest. One function deletes, and it follows no link.
// What cannot be deleted stays for the next server, and nobody fails for it.
// Must not: know what a program or a run is, or touch a name of another form.

using System.Security.Cryptography;
using Kimi.Testing;

namespace Kimi.Execution;

internal sealed class ServerFolder : IDisposable
{
    private const string Mark = ".server";
    private const int NameLength = 12;

    private readonly string path;
    private readonly FileStream mark;
    private int programs;
    private int runs;

    /// <summary>Initializes a new instance of the <see cref="ServerFolder"/> class: deletes what dead servers left, and makes its own folder.</summary>
    /// <param name="root">The directory of all servers' folders, as a full path.</param>
    internal ServerFolder(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var other in new DirectoryInfo(root).EnumerateDirectories())
        {
            Sweep(other);
        }

        this.path = Path.Combine(root, RandomNumberGenerator.GetHexString(NameLength, lowercase: true));
        Directory.CreateDirectory(this.path);
        this.mark = new(Path.Combine(this.path, Mark), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Deletes the folder. Its programs and runs have ended.</summary>
    public void Dispose()
    {
        // The image of a process that has just ended may be held for a moment, by a scanner, so the deletion is tried for a second.
        var cleared = SpinWait.SpinUntil(() => Clear(this.path), TimeSpan.FromSeconds(1));
        this.mark.Dispose();
        if (cleared)
        {
            Delete(this.path, recursive: true);
        }
    }

    /// <summary>Deletes the folder of a program or a run.</summary>
    /// <param name="folder">The folder.</param>
    internal static void Drop(string folder) => Delete(folder, recursive: true);

    /// <summary>Measures the folder of a program or a run.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The bytes of its files; where a part of it is gone or cannot be read, of those that were read before.</returns>
    internal static long Size(string folder)
    {
        var size = 0L;
        try
        {
            TestResultStore.Measure(new(folder), ref size);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            // A case's folder may still be on its way out, behind a case that was stopped.
        }

        return size;
    }

    /// <summary>Makes the folder of a program.</summary>
    /// <returns>Its full path.</returns>
    internal string NewProgram() => Directory.CreateDirectory(Path.Combine(this.path, $"p{Interlocked.Increment(ref this.programs)}")).FullName;

    /// <summary>Makes the folder of a run.</summary>
    /// <returns>Its full path.</returns>
    internal string NewRun() => Directory.CreateDirectory(Path.Combine(this.path, $"r{Interlocked.Increment(ref this.runs)}")).FullName;

    private static void Sweep(DirectoryInfo other)
    {
        if (other.Name.Length != NameLength || !other.Name.All(char.IsAsciiHexDigitLower) || (other.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return;
        }

        try
        {
            // Shared for deletion, or the file could not be deleted while it is held here; a second sweeper is refused all the same.
            using var held = new FileStream(Path.Combine(other.FullName, Mark), FileMode.Open, FileAccess.ReadWrite, FileShare.Delete);
            if (Clear(other.FullName))
            {
                Delete(other.FullName, recursive: true);
            }
        }
        catch (FileNotFoundException)
        {
            if (DateTime.UtcNow - other.CreationTimeUtc > TimeSpan.FromDays(1))
            {
                Delete(other.FullName, recursive: false);
            }
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            // A living server's, another user's, or one that another server deletes.
        }
    }

    // Deletes the programs and runs of a server's folder, and says whether its mark alone is left.
    private static bool Clear(string folder)
    {
        foreach (var inner in Directory.GetDirectories(folder))
        {
            Delete(inner, recursive: true);
        }

        return Directory.GetFileSystemEntries(folder).Length == 1;
    }

    // The one deletion. Of a link, the folder itself or one in it, Directory.Delete takes the link alone.
    private static void Delete(string folder, bool recursive)
    {
        try
        {
            Directory.Delete(folder, recursive);
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            // Somebody holds a part of it, or it is gone.
        }
    }
}
