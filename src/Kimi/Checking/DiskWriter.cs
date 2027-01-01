// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

#pragma warning disable SA1402 // The writer and what it tells are one vocabulary.

namespace Kimi.Checking;

/// <summary>What became of a document that was to be written. Missing: the writer moved it away, and no file has its name now. NotKnown: the host failed while the new text
/// was on its way, and what stands is unreadable or no whole text.</summary>
internal enum WriteOutcome : byte
{
    Written,
    NotWritten,
    Missing,
    NotKnown,
}

/// <summary>Why a document was not written, or not without a word. Changed: another program changed, made or deleted it. NoLinks: its volume, or the file, takes no hard
/// link, without which a name cannot be taken safely on this system. Failed: any other failure of the host.</summary>
internal enum WriteProblem : byte
{
    None,
    Changed,
    InUse,
    ReadOnly,
    NoLinks,
    Failed,
}

/// <summary>What a writer tells of its document.</summary>
/// <param name="Outcome">What became of it.</param>
/// <param name="Problem">Why it is not simply written.</param>
/// <param name="Standing">What stood there then; null where it was not looked at.</param>
/// <param name="Failure">What the host raised, if anything.</param>
/// <param name="Moved">The name to which the old file was moved and from which it did not come back; <see cref="DiskWriter.Kept"/> tells whether it is there.</param>
internal sealed record WriteResult(WriteOutcome Outcome, WriteProblem Problem = WriteProblem.None, InputState? Standing = null, Exception? Failure = null, string? Moved = null);

/// <summary>
/// Makes, replaces or deletes the file of one document, and only where it still is as it was (SPEC 23.5), so that no text of another program is overwritten or removed
/// unseen. Where the system has a handle that shuts others out, a file is replaced in place or deleted through the handle by which it was compared. Everything else is
/// done by moves that never overwrite: the old file goes to a name of the writer's and is compared there, and a new one comes in where the name is still free. File.Replace
/// is neither: what comes between its own two moves it overwrites, and the backup that it leaves compares as equal. Nor is a deletion by name on Windows: it takes the file
/// that it opened, also where another program has given that a new name meanwhile.
/// </summary>
/// <remarks>What stays open. In place: a program that reads just then is refused, and a process that is ended just then may leave half a text, with the old one in
/// <c>.old</c> beside it; a document that was deleted is still listed, and cannot be read, as long as a program has it open just to ask its attributes. By moves, a
/// replacement and a deletion on Unix: before the old file is compared no file has the name, so a program that looks just then, such as a git command, may take the document
/// for deleted and overwrite what is not committed; a process that is ended just then leaves the old text in <c>.old</c> and the new one in <c>.new.tmp</c>; and what
/// a program still writes into the old file, which it had open before, is removed with it.</remarks>
/// <param name="path">The full path, as the disk spells it.</param>
/// <param name="before">The state from which the change was made: a content or an absence, established.</param>
/// <param name="after">The state that it is to have: likewise, and another one.</param>
internal partial class DiskWriter(string path, InputState before, InputState after) : IDisposable
{
    // The total wait for a passing failure stays near half a second.
    private const int DelayLimitMilliseconds = 256;

    // Where the old text is while the document is written: a copy, or the old file itself. Git shows a name that ends so, and no listing of sources has it (IMPL 20.1).
    private readonly string old = $"{path}.{Guid.NewGuid():N}.old";
    private string? fresh; // The file with the new text, which is to be moved in.
    private FileStream? held;
    private bool begun;

    /// <summary>Gets the files of the writer's that are still there: the texts of a document that is missing or not known, an old text that has no other place, and what could
    /// not be removed.</summary>
    public string[] Kept => [.. new[] { this.old, this.fresh }.OfType<string>().Where(File.Exists)];

    /// <summary>Gets a value indicating whether an open file can be kept from every other program, as on Windows alone.</summary>
    [SupportedOSPlatformGuard("windows")]
    protected virtual bool Excludes => OperatingSystem.IsWindows();

    // Through one handle, from the comparison to the end; else by moves.
    [SupportedOSPlatformGuard("windows")]
    private bool ByHandle => this.Excludes && !before.Absent;

    /// <summary>Writes the text that the writing needs beside the document, and tries whether the volume has what the moves need. What can fail for a reason of the volume or
    /// of rights fails here, where nothing has been written.</summary>
    /// <returns>Null, or why it cannot be written.</returns>
    public WriteResult? Prepare()
    {
        if (new FileInfo(path) is { Exists: true, IsReadOnly: true })
        {
            return new(WriteOutcome.NotWritten, WriteProblem.ReadOnly);
        }

        if (Try(this.ByHandle && !after.Absent ? () => WriteFile(this.old, FileMode.Create, before) : this.WriteFresh) is { } failure)
        {
            return this.Told(WriteOutcome.NotWritten, Look(path), failure); // The copy of a document that is gone fails too.
        }

        // The old file itself, where there is one: it may have to be brought back.
        if (this.Excludes || Try(() =>
        {
            this.Link(before.Absent ? this.fresh! : path, this.old);
            File.Delete(this.old);
        }) is not { } none)
        {
            return null;
        }

        var standing = Look(path);
        return standing.SameDocument(before) ? new(WriteOutcome.NotWritten, WriteProblem.NoLinks, null, none) : this.Told(WriteOutcome.NotWritten, standing, none);
    }

    /// <summary>Compares the document with the state before, and keeps its file open until it is written, where a handle can, from everybody else.</summary>
    /// <returns>Null, or what stands there instead.</returns>
    public WriteResult? Hold()
    {
        var standing = before;
        var failure = Try(() =>
        {
            standing = DiskReader.Open(path, this.ByHandle ? this.OpenAlone : static x => new FileStream(x, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1), out this.held);
            if (!standing.Established)
            {
                throw standing.Failure!.Exception;
            }
        });
        return failure is null && standing.SameDocument(before) ? null : this.Told(WriteOutcome.NotWritten, standing, failure);
    }

    /// <summary>Writes the document. From here on nothing is thrown: what the host raises is told with what stands afterwards.</summary>
    /// <returns>The result.</returns>
    public WriteResult Write()
    {
        this.begun = true;
        if (!this.ByHandle)
        {
            return this.Move();
        }

        var failure = Try(after.Absent ? () => this.Delete(this.held!) : () => this.Put(after));
        var lost = failure is not null && !after.Absent && Try(() => this.Put(before)) is not null;
        this.held!.Dispose();
        if (lost)
        {
            return this.Told(WriteOutcome.NotKnown, null, failure);
        }

        Remove(this.old);
        return failure is null ? new(WriteOutcome.Written) : this.Told(WriteOutcome.NotWritten, before, failure);
    }

    /// <summary>Closes the file, and removes what was written beside a document whose writing was not begun.</summary>
    public void Dispose()
    {
        this.held?.Dispose();
        if (!this.begun)
        {
            Remove(this.old);
            Remove(this.fresh);
        }
    }

    /// <summary>Gives the open file a length.</summary>
    /// <param name="file">The file.</param>
    /// <param name="length">The length.</param>
    protected virtual void Resize(FileStream file, long length) => file.SetLength(length);

    /// <summary>Deletes the open file: it goes when its last handle is closed, which is the writer's.</summary>
    /// <param name="file">The file.</param>
    protected virtual void Delete(FileStream file)
    {
        const int dispositionInfo = 4;
        if (!SetFileInformationByHandle(file.SafeFileHandle, dispositionInfo, 1, sizeof(byte)))
        {
            throw Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error())!;
        }
    }

    /// <summary>Gives a file a second name, and fails where the name is taken.</summary>
    /// <param name="file">The file.</param>
    /// <param name="name">The name.</param>
    protected virtual void Link(string file, string name) => File.CreateHardLink(name, file);

    /// <summary>Moves the document to the writer's name for it, which no other program knows.</summary>
    protected virtual void MoveAway() => File.Move(path, this.old);

    /// <summary>Moves a file of the writer's to the document's name, and fails where another program has taken it. A move that does not overwrite is one step on Windows;
    /// elsewhere it overwrites what came between its question and itself, and a hard link does not.</summary>
    /// <param name="file">The file.</param>
    protected virtual void MoveIn(string file)
    {
        if (this.Excludes)
        {
            File.Move(file, path);
        }
        else
        {
            this.Link(file, path);
            Remove(file);
        }
    }

    // Does what a scanner or an indexer may hold up for a moment; gives what the host raised at last, or null.
    private static Exception? Try(Action act)
    {
        for (var delay = 1; ; delay *= 2)
        {
            try
            {
                act();
                return null;
            }
            catch (Exception ex) when (delay <= DelayLimitMilliseconds && FileFailures.IsTransientReplaceFailure(ex))
            {
                Thread.Sleep(delay);
            }
            catch (Exception ex)
            {
                return ex;
            }
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int kind, in byte information, int size);

    // What cannot be removed stays, and Kept names it.
    private static Exception? Remove(string? file) => file is null ? null : Try(() => File.Delete(file));

    // Without sharing writing: a file that another program has open to write is not established, and so equal to nothing.
    private static InputState Look(string file) => DiskReader.Read(InputKey.File(file));

    private static void WriteFile(string file, FileMode mode, InputState state)
    {
        using var stream = new FileStream(file, mode, FileAccess.Write, FileShare.None);
        stream.Write(state.Content!.GetBytes());
        stream.Flush(true);
    }

    // The text to move in: in the nearest folder that is there, and in a copy of the old file where there is one, which brings its mode.
    private void WriteFresh()
    {
        if (after.Absent)
        {
            return;
        }

        var folder = Path.GetDirectoryName(path)!;
        while (!Directory.Exists(folder) && Path.GetDirectoryName(folder) is { } above)
        {
            folder = above; // Up to the root, which may be gone too.
        }

        this.fresh ??= Path.Combine(folder, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.new.tmp");
        if (!before.Absent)
        {
            File.Copy(path, this.fresh, true);
        }

        WriteFile(this.fresh, before.Absent ? FileMode.Create : FileMode.Truncate, after);
    }

    // With the right to do what is to be done: a deletion has one of its own, which no FileAccess names.
    [SupportedOSPlatform("windows")]
    private FileStream OpenAlone(string file)
        => new FileInfo(file).Create(FileMode.Open, FileSystemRights.Read | (after.Absent ? FileSystemRights.Delete : FileSystemRights.Write), FileShare.None, 1, FileOptions.None, null);

    // A longer text takes its place first, so that a full disk is met before a byte is changed.
    private void Put(InputState state)
    {
        var bytes = state.Content!.GetBytes();
        if (bytes.Length > this.held!.Length)
        {
            this.Resize(this.held, bytes.Length);
        }

        this.held.Position = 0;
        this.held.Write(bytes);
        this.Resize(this.held, bytes.Length);
        this.held.Flush(true);
    }

    private WriteResult Move()
    {
        this.held?.Dispose(); // Where a deletion waits for the last handle, as on a share, ours would hold up another program's and our own.
        var failure = before.Absent ? null : Try(this.MoveAway);
        var away = !before.Absent && failure is null;
        var was = away ? Look(this.old) : before;
        var equal = was.SameDocument(before);
        if (failure is null)
        {
            failure = !equal ? was.Failure?.Exception : this.fresh is null ? null : Try(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                this.MoveIn(this.fresh);
            });
        }

        var done = equal && failure is null;
        if (away && !done)
        {
            var left = Try(() => this.MoveIn(this.old));
            away = left is not null;
            failure ??= left;
        }

        // The old text is thrown away only where it is the one from which the change was made, and the change is what stands now. Another program may have found no file
        // in between, and so have overwritten what it would not have touched.
        var standing = Look(path);
        if (away && equal && standing.SameDocument(after))
        {
            Remove(this.old);
            away = false;
        }

        if (done)
        {
            return standing.SameDocument(after) ? new(WriteOutcome.Written) : this.Told(WriteOutcome.Written, standing, null, away);
        }

        if (away && standing.Absent)
        {
            return this.Told(WriteOutcome.Missing, standing, failure, true);
        }

        var moved = this.fresh is not null && !File.Exists(this.fresh);
        Remove(this.fresh);
        return this.Told(
            !after.Absent && standing.SameDocument(after) ? WriteOutcome.Written : moved && !standing.Established ? WriteOutcome.NotKnown : WriteOutcome.NotWritten,
            standing,
            failure,
            away);
    }

    private WriteResult Told(WriteOutcome outcome, InputState? standing, Exception? failure, bool away = false)
    {
        // What keeps the file from being read says more than that its name was taken.
        var cause = standing is { Established: false } ? standing.Failure!.Exception : failure;
        var changed = cause is null || (outcome == WriteOutcome.NotWritten && standing?.Established == true && !standing.SameDocument(before));
        return new(outcome, changed ? WriteProblem.Changed : FileFailures.IsSharingFailure(cause!) ? WriteProblem.InUse : WriteProblem.Failed, standing, failure, away ? this.old : null);
    }
}
