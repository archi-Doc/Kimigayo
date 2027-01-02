// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Testing;

// Result retention (IMPL 20.6.2: implementation-defined), result storage's last part: Prune deletes the oldest runs under the result root
// until at most ten remain within 1 GiB, never an active run or a junction. A run's folder has its mark, `.kimi-test-run`, once its result
// is stored; one whose run did not come to that, killed or unable to store, has the name that Kimi gives and the run's `.active`. A run is as
// old as its mark, so the one that has just stored is the youngest, however long it ran (PLAN G4369); without one, as its `.active`. Its output
// failure names the root and the exception's type, never an entry it listed, which no read point checks (DECISIONS R9-M12; PLAN G1720);
// any other exception propagates.
internal static class TestResultStore
{
    internal static void Prune(string root)
    {
        // Serialize pruning across invocations. An in-use lock is an ordinary concurrent run.
        FileStream gate;
        try
        {
            gate = new(Path.Combine(root, ".retention.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when (FileFailures.IsSharingFailure(ex))
        {
            return;
        }

        using (gate)
        {
            try
            {
                var runs = new List<(DirectoryInfo Directory, DateTime Stored, long Size)>();
                long total = 0;
                foreach (var directory in new DirectoryInfo(root).EnumerateDirectories("run-*"))
                {
                    var active = Path.Combine(directory.FullName, ".active");
                    var mark = Path.Combine(directory.FullName, ".kimi-test-run");
                    var marked = File.Exists(mark);
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 || IsActive(active) ||
                        !(marked || (File.Exists(active) && Guid.TryParseExact(directory.Name.AsSpan("run-".Length), "N", out _))))
                    {
                        continue;
                    }

                    var size = 0L;
                    Measure(directory, ref size);
                    runs.Add((directory, File.GetLastWriteTimeUtc(marked ? mark : active), size));
                    total = checked(total + size);
                }

                runs.Sort(static (a, b) => a.Stored.CompareTo(b.Stored));
                for (var i = 0; i < runs.Count && (runs.Count - i > 10 || total > 1073741824); i++)
                {
                    // Enumerated immediate child, recognized as a run's, no active run or root junction.
                    runs[i].Directory.Delete(true);
                    total -= runs[i].Size;
                }
            }
            catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
            {
                throw new IOException($"{root} ({ex.GetType().Name})");
            }
        }
    }

    /// <summary>Adds the sizes of the files below a folder, without what is linked into it.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="size">The bytes; where it throws, with those that were read before.</param>
    internal static void Measure(DirectoryInfo directory, ref long size)
    {
        foreach (var item in directory.EnumerateFileSystemInfos().Where(static x => (x.Attributes & FileAttributes.ReparsePoint) == 0))
        {
            if (item is FileInfo file)
            {
                size = checked(size + file.Length);
            }
            else
            {
                Measure((DirectoryInfo)item, ref size);
            }
        }
    }

    // Whether a run holds its `.active`, as it does from the folder's making until its result is stored; the system lets it go with the process,
    // however that ends. One that cannot be opened for another reason counts as held. It shares all, so it never keeps a run from its own file.
    private static bool IsActive(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            return true;
        }
    }
}
