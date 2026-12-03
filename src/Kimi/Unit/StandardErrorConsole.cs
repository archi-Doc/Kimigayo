// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers;
using System.Runtime.InteropServices;

namespace Kimi;

// The CLI's report console (the owner's O-584 (b): SPEC 23.3's rule made general; IMPL 20.3; DECISIONS R9-M25).
// Responsibility: every report of a command reaches standard error here: diagnostics, Input errors, toolchain failures, faults,
// "Command cancelled.", status lines, test's errors entries and logger lines. KimiUnit.ConfigureBase registers it, and Kimigayo and
// the logger's console output write through it (no command-line parser writes: CommandUnit.Product.Execute reads the command word).
// Inputs: a text and its color. Outputs: the current Console.Error, read at each call (a test's Console.SetError is observed), in one
// write per call of one buffer: the color's escape and reset (when EnableColor is set, the color is not the default and the text is not
// empty), the text and, for WriteLine, the line end. Standard input is ConsoleService's.
// Invariants: standard output carries only a command's product, written by its owner; no command chooses a stream, and no bool or mode
// does. A report is colored only when standard error is a console (IMPL 20.3; PLAN G1666): Colors decides it once per process, and
// EnableColor starts as it and CommandUnit gives it to the log formatter, so nothing else decides color.
// Prohibitions: no product goes through it; it catches nothing, so a failing write is the command's fault (R9-M12).
internal sealed partial class StandardErrorConsole : IConsoleService
{
    private readonly ConsoleService standardInput = new();

    // Whether standard error shows color: on Windows, whether its handle is a console that accepts virtual terminal processing, which
    // this sets; elsewhere, whether it is not redirected.
    public static bool Colors { get; } = OperatingSystem.IsWindows() ? EnableVirtualTerminal() : !Console.IsErrorRedirected;

    public bool KeyAvailable => this.standardInput.KeyAvailable;

    public bool EnableColor { get; set; } = Colors;

    public void Write(string? message = default, ConsoleColor color = ConsoleHelper.DefaultColor)
        => this.Write(message.AsSpan(), color, default);

    public void Write(ReadOnlySpan<char> message, ConsoleColor color = ConsoleHelper.DefaultColor)
        => this.Write(message, color, default);

    public void WriteLine(string? message = default, ConsoleColor color = ConsoleHelper.DefaultColor)
        => this.Write(message.AsSpan(), color, Environment.NewLine);

    public void WriteLine(ReadOnlySpan<char> message, ConsoleColor color = ConsoleHelper.DefaultColor)
        => this.Write(message, color, Environment.NewLine);

    public Task<InputResult> ReadLineAsync(CancellationToken cancellationToken = default)
        => this.standardInput.ReadLineAsync(cancellationToken);

    public ConsoleKeyInfo ReadKey(bool intercept)
        => this.standardInput.ReadKey(intercept);

    // A file or a pipe has no console mode, and a console without virtual terminal processing refuses the flag.
    private static bool EnableVirtualTerminal()
    {
        var handle = GetStdHandle(-12); // STD_ERROR_HANDLE
        return GetConsoleMode(handle, out var mode) && SetConsoleMode(handle, mode | 0x0004); // ENABLE_VIRTUAL_TERMINAL_PROCESSING
    }

    [LibraryImport("kernel32")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);

    private void Write(ReadOnlySpan<char> text, ConsoleColor color, ReadOnlySpan<char> end)
    {
        var colored = this.EnableColor && color != ConsoleHelper.DefaultColor && !text.IsEmpty;
        var prefix = colored ? ConsoleHelper.GetForegroundColorEscapeCode(color).AsSpan() : default;
        var suffix = colored ? ConsoleHelper.ResetAttributesSpan : default;
        var length = prefix.Length + text.Length + suffix.Length + end.Length;

        char[]? rent = null;
        Span<char> buffer = length <= BaseHelper.StackallocThreshold ?
            stackalloc char[length] : (rent = ArrayPool<char>.Shared.Rent(length));
        buffer = buffer.Slice(0, length); // ArrayPool may return a larger array.

        prefix.CopyTo(buffer);
        text.CopyTo(buffer.Slice(prefix.Length));
        suffix.CopyTo(buffer.Slice(prefix.Length + text.Length));
        end.CopyTo(buffer.Slice(length - end.Length));

        try
        {
            Console.Error.Write(buffer);
        }
        finally
        {
            if (rent is not null)
            {
                ArrayPool<char>.Shared.Return(rent);
            }
        }
    }
}
