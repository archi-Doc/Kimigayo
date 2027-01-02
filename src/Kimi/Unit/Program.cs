// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1208, SA1210 // Using directives should be ordered by namespace (the global ones come first)

global using Arc;
global using Arc.Threading;
global using Arc.Unit;
global using Kimi;
global using Microsoft.Extensions.DependencyInjection;
global using Tinyhand;
using System.Runtime.InteropServices;
using Kimi.Command;
using Kimi.Compiler;
using Kimi.Compiler.Target;
using Kimi.Unit;

namespace Kimi;

public partial class Program
{
    private static ExecutionRoot? root;

    // Whether the default action has run once (Tatara design A4 §2.2): set by its first call alone, never by Main's or AppCloseHandler's
    // own termination requests, and never reset.
    private static int pressed;

    public static bool SuppressConsoleOutput { get; private set; }

    /// <summary>Gets or sets what a Ctrl+C does: the process's one action. The default's first call requests the root's termination
    /// (the command's cancellation: 130); a later call ends the process at once with 130 (<see cref="EndProcess"/>; the owner's O-460
    /// (a)). A session of <c>kimi tatara</c> replaces it while it runs and restores it at its end (Tatara design A3 §2.4);
    /// <c>check --Format json</c> holds it empty while it publishes (SPEC 23.2.3).</summary>
    internal static Action CancelKey { get; set; } = static () =>
    {
        if (Interlocked.Exchange(ref pressed, 1) != 0)
        {
            EndProcess();
        }

        root?.RequestTermination();
    };

    public static async Task Main(string[] args)
    {
        if (args is ["library-image", var folder])
        {
            WriteLibraryImages(folder);
            return;
        }

        AppCloseHandler.Register(() =>
        {// Closing the console window or terminating the process.
            root?.RequestTermination(); // Send a termination signal to the root.
            root?.WaitForTerminationAsync(TimeSpan.FromSeconds(2)).Wait();
        });

        Console.CancelKeyPress += (s, e) =>
        {// Ctrl+C pressed.
            e.Cancel = true;
            CancelKey();
        };

        // The process's own words (IMPL 20.3): never joined into a text and split again, so each reaches its reader unchanged (PLAN
        // G1603); csp's when the first word names csp's Commands row, by the one lookup of a command's name (R9-M20).
        SuppressConsoleOutput = args is [var word, ..] && KimiOptions.CommandRow(word)?.Name == CspCommand.Name;
        var builder = new CommandUnit.Builder();
        var unit = builder.Build();
        root = unit.Context.ExecutionRoot;

        await unit.RunAsync(new(args));

        root.RequestTermination();
        await root.WaitForTerminationAsync(); // Wait for the termination infinitely.
        if (unit.Context.ServiceProvider.GetService<LogUnit>() is { } unitLogger)
        {
            await unitLogger.FlushAndTerminateAsync();
        }
    }

    // The publish's own run of the file that it has just linked, no command of kimi's (scripts/library-image.ps1): each target's image of the
    // library by the target's name, and a line of each that says whether this file froze the library or read it from the image that it carries.
    private static void WriteLibraryImages(string folder)
    {
        foreach (var row in TargetProfile.Rows)
        {
            var target = TargetTriple.Parse(row.Target);
            var image = CompilerThread.Run(target, static x => LibraryImage.Write(KimiLibrary.Of(x)));
            File.WriteAllBytes(Path.Combine(folder, row.Target), image);
            Console.WriteLine($"{row.Target}: {image.Length} bytes, {(LibraryImage.Carries(target) ? "read" : "frozen")}");
        }
    }

    /// <summary>Ends this process at once with 130, running no handler. On Windows TerminateProcess, not Environment.Exit, which would run
    /// tatara.dll's detach (it can wait on a lock a stuck thread holds) and the process-exit handler; off Windows libc's _exit, not
    /// Environment.Exit, which runs AppCloseHandler, and that requests the root's termination and waits up to two seconds.</summary>
    internal static void EndProcess()
    {
        if (OperatingSystem.IsWindows())
        {
            TerminateProcess(GetCurrentProcess(), 130);
        }
        else
        {
            Exit(130);
        }
    }

    [LibraryImport("libc", EntryPoint = "_exit")]
    private static partial void Exit(int status);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint process, uint exitCode);
}
