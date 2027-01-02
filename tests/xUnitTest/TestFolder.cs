// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace XunitTest;

/// <summary>A test folder's operating-system state: its removal when it may hold executables the test started (directly, or through
/// a run of Kimi's), and the one access rule a test denies itself on it. A test whose folder holds an executable it started removes the
/// folder with <see cref="Delete"/>, one whose folder is read by a check that an ended server left running, or was the folder of a process
/// that has just exited, with <see cref="DeleteOnceLeft"/>, every other test with <c>Directory.Delete</c>. An image of a just-run
/// executable can stay mapped by another process after the test awaited its exit, and <c>Directory.Delete</c> then fails with <c>UnauthorizedAccessException</c> (W-321;
/// RunImage design §3). A rule set with <see cref="Deny"/> is removed by the action it returns before the folder's removal, since either
/// removal lists the folder and a denied listing or deletion fails it.
/// <para>Input: the folder, and for <see cref="Deny"/> the rights. Output: the folder removed, or the first failure; the rule set, and the
/// action that removes exactly it. Invariants: it never swallows a failure, deletes nothing outside the folder, and with no executable in
/// the folder <see cref="Delete"/> is exactly <c>Directory.Delete(path, true)</c>; the rule is the current user's, on the folder alone (its
/// files and subfolders do not inherit it). Prohibitions: it does not decide when a test's processes end (the test awaits them) and waits
/// for nothing but each executable's exclusive open and, in <see cref="DeleteOnceLeft"/>, a file's or folder's last reader.</para></summary>
internal static class TestFolder
{
    /// <summary>Gets how long one removal waits for who holds something of it, from its start, for the whole folder. A hold this long after a test's
    /// end is a leak worth a failure, not a wait.</summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private const int SharingViolation = unchecked((int)0x80070020); // ERROR_SHARING_VIOLATION.

    /// <summary>Removes a test's folder: each executable (<c>*.exe</c>, every subfolder, listed once before any delete) is opened for
    /// reading and writing sharing only deletion, which waits out every other open and every mapped image of it, and is deleted under
    /// that handle, so no new holder can arrive between the wait and the delete; then the folder.</summary>
    /// <param name="path">The test's folder.</param>
    /// <exception cref="IOException">An executable was still held past <see cref="Bound"/>; the last sharing violation is its inner
    /// exception. Every other failure of the open, of the file's delete or of the folder's delete propagates at once, unchanged.</exception>
    internal static void Delete(string path)
    {
        var start = Stopwatch.GetTimestamp();
        foreach (var executable in Directory.GetFiles(path, "*.exe", SearchOption.AllDirectories))
        {
            using var hold = Hold(executable, start);
            File.Delete(executable);
        }

        Directory.Delete(path, true);
    }

    /// <summary>Removes a test's folder, if it is there, once what reads it or stands in it has left: an ended server does not wait for its running check, and a process's own folder
    /// is held a moment behind its exit.</summary>
    /// <param name="path">The test's folder.</param>
    /// <exception cref="IOException">It was still held past <see cref="Bound"/>.</exception>
    internal static void DeleteOnceLeft(string path)
    {
        for (var start = Stopwatch.GetTimestamp(); Directory.Exists(path);)
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException) when (Stopwatch.GetElapsedTime(start) < Bound)
            {
                Thread.Sleep(10);
            }
        }
    }

    /// <summary>Denies the current user <paramref name="rights"/> on the folder, by a rule its files and subfolders do not inherit.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="rights">The rights denied.</param>
    /// <returns>The action that removes the rule; the test runs it, in a <c>finally</c>, before the folder's removal.</returns>
    [SupportedOSPlatform("windows")]
    internal static Action Deny(DirectoryInfo folder, FileSystemRights rights)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!, rights, AccessControlType.Deny);
        var security = folder.GetAccessControl();
        security.AddAccessRule(rule);
        folder.SetAccessControl(security);
        return () =>
        {
            security.RemoveAccessRule(rule);
            folder.SetAccessControl(security);
        };
    }

    // The exclusive open, retried only on its sharing violation every 10 ms until the bound.
    private static FileStream Hold(string executable, long start)
    {
        while (true)
        {
            try
            {
                return new FileStream(executable, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete);
            }
            catch (IOException held) when (held.HResult == SharingViolation)
            {
                var waited = Stopwatch.GetElapsedTime(start);
                if (waited >= Bound)
                {
                    throw new IOException($"{executable} was still held after {waited.TotalSeconds:0.0} s: no test may leave an executable of its folder open.", held);
                }

                Thread.Sleep(10);
            }
        }
    }
}
