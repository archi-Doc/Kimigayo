// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Testing;

// Result retention (IMPL 20.6.2: implementation-defined), result storage's last part: Prune deletes the oldest runs under the result root
// until at most ten remain within 1 GiB, never an active run or a junction. A run's folder has its mark, `.kimi-test-run`, once its result
// is stored; one whose run did not come to that, killed or unable to store, has the name that Kimi gives and the run's `.active`. Its output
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
                var runs = new List<(DirectoryInfo Directory, long Size)>();
                long total = 0;
                foreach (var directory in new DirectoryInfo(root).EnumerateDirectories("run-*"))
                {
                    var active = Path.Combine(directory.FullName, ".active");
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 || IsActive(active) ||
                        !(File.Exists(Path.Combine(directory.FullName, ".kimi-test-run")) ||
                            (File.Exists(active) && Guid.TryParseExact(directory.Name.AsSpan("run-".Length), "N", out _))))
                    {
                        continue;
                    }

                    var size = Size(directory);
                    runs.Add((directory, size));
                    total = checked(total + size);
                }

                runs.Sort(static (a, b) => a.Directory.CreationTimeUtc.CompareTo(b.Directory.CreationTimeUtc));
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

    // How many bytes the files of a folder have, what lies behind a link left out.
    internal static long Size(DirectoryInfo directory)
    {
        long length = 0;
        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            length = checked(length + (item is FileInfo file ? file.Length : Size((DirectoryInfo)item)));
        }

        return length;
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
