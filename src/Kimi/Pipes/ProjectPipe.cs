// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the local pipe at which a server for editors waits for one project, so that another server of the same user finds it: its name, its holder and the way to it.
// Input: a project, or the name made of it. Output: to the holder each client's stream; to a client the stream, nobody, or why it can never be let in.
// Invariants: one process has a name at a time, and as long as it has it a client finds somebody; the same user alone is let in, at both ends. On Windows the name is the system's.
// Elsewhere it is a socket in a folder of the user's own, and a file beside it that the holder keeps locked says that he lives: who has the lock makes the socket anew.
// Every version of the compiler makes the name alike: kimi-csp- and 32 digits of the SHA-256 of domain, user and path, a line feed between them, on Windows in capitals.
// Must not: know what is said over the pipe.

using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Kimi.Checking;

namespace Kimi.Pipes;

internal static partial class ProjectPipe
{
    private const string Prefix = "kimi-csp-";
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private const UnixFileMode Own = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Gets the folder of the sockets and their locks, which each process of the user finds, whatever its environment names as the temporary folder.</summary>
    internal static string Folder { get; } = $"/tmp/{Prefix}{Digits(Environment.UserName, 12)}";

    /// <summary>Gets the name of a project's pipe.</summary>
    /// <param name="project">The project file, or the lone <c>.kimi</c>.</param>
    /// <returns>The name.</returns>
    public static string NameOf(SourceIdentity project)
    {
        var named = $"{Environment.UserDomainName}\n{Environment.UserName}\n{project.Value}";
        return Prefix + Digits(OperatingSystem.IsWindows() ? named.ToUpperInvariant() : named, 32);
    }

    /// <summary>Holds a name until it is stopped: two instances wait all the time, and a client is given away once the next one is there. It ends by itself where somebody has the
    /// name, or it or an instance cannot be made. Behind its end nobody has the name; elsewhere than on Windows its empty lock file stays.</summary>
    /// <param name="name">The name.</param>
    /// <param name="answer">Answers a client and closes its stream; it throws nothing, and ends when it is stopped.</param>
    /// <param name="stop">Ends it.</param>
    /// <returns>The holding.</returns>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public static async Task Hold(string name, Func<Stream, Task> answer, CancellationToken stop)
    {
        var (path, mark, answers, waiting) = (name, default(FileStream), new List<Task>(), new List<NamedPipeServerStream>());
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(Folder, Own);
                if (!IsOurs())
                {
                    return;
                }

                path = Path.Combine(Folder, name);
                mark = new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                File.Delete(path); // A dead holder's.
            }

            waiting.Add(Instance(PipeOptions.FirstPipeInstance));
            waiting.Add(Instance(PipeOptions.None));
            var connected = waiting.ConvertAll(x => x.WaitForConnectionAsync(stop));
            while (true)
            {
                var i = connected.IndexOf(await Task.WhenAny(connected).ConfigureAwait(false));
                stop.ThrowIfCancellationRequested();
                var (client, came) = (waiting[i], connected[i].IsCompletedSuccessfully);
                waiting[i] = Instance(PipeOptions.None);
                connected[i] = waiting[i].WaitForConnectionAsync(stop);
                answers.RemoveAll(static x => x.IsCompleted);
                if (came)
                {
                    answers.Add(answer(client));
                }
                else
                {
                    client.Dispose(); // Who came was gone again.
                }
            }
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex) || ex is SocketException)
        {
            // Who wants the name tries again later.
        }
        finally
        {
            waiting.ForEach(static x => x.Dispose());
            await Task.WhenAll(answers).ConfigureAwait(false);
            mark?.Dispose(); // Behind the last instance, which takes the socket with it.
        }

        NamedPipeServerStream Instance(PipeOptions first) => new(path, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, Options | first);
    }

    /// <summary>Goes to the holder of a name. Where nobody has it that is known at once; a holder who takes no client now is tried until the caller stops it,
    /// and that blocks the caller's thread.</summary>
    /// <param name="name">The name.</param>
    /// <param name="stop">Ends it.</param>
    /// <param name="never">Why the holder can never be asked; null where that is not so.</param>
    /// <returns>The stream to the holder, or null.</returns>
    /// <exception cref="OperationCanceledException">It was stopped, and somebody has the name.</exception>
    public static Stream? Connect(string name, CancellationToken stop, out string? never)
    {
        never = OperatingSystem.IsWindows() || !Directory.Exists(Folder) || IsOurs() ? null : $"the folder {Folder} belongs to another user";
        var path = OperatingSystem.IsWindows() ? name : Path.Combine(Folder, name);
        while (never is null && IsFree(path) is { } free)
        {
            stop.ThrowIfCancellationRequested();
            var pipe = new NamedPipeClientStream(".", path, PipeDirection.InOut, Options);
            try
            {
                if (free)
                {
                    pipe.Connect(0);
                    return pipe;
                }
            }
            catch (UnauthorizedAccessException)
            {
                never = "access was refused, so one of the two runs as administrator, or another user holds its name";
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or SocketException)
            {
                Thread.Sleep(1); // Another client was quicker, the holder is gone, or its socket is not there yet.
            }

            pipe.Dispose();
        }

        return null;
    }

    private static string Digits(string text, int count) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..count];

    // Whether the holder takes a client now, as far as is known, or null where nobody has the name: a connection that fails does not tell the two apart.
    private static bool? IsFree(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            const int noSuchFile = 2;
            return WaitNamedPipe(@"\\.\pipe\" + path, 1) ? true : Marshal.GetLastPInvokeError() == noSuchFile ? null : false;
        }

        try
        {
            using var left = new FileStream(path + ".lock", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return null;
        }
        catch (Exception ex) when (FileFailures.IsOutputFailure(ex))
        {
            return ex is FileNotFoundException or DirectoryNotFoundException ? null : true; // Locked.
        }
    }

    // The owner of the folder alone may set its mode. A link there is somebody else's doing.
    [UnsupportedOSPlatform("windows")]
    private static bool IsOurs()
    {
        try
        {
            if (new DirectoryInfo(Folder).LinkTarget is not null)
            {
                return false;
            }

            File.SetUnixFileMode(Folder, Own);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WaitNamedPipe(string path, uint milliseconds);
}
