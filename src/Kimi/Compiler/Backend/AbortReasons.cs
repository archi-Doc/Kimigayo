// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the closed table of runtime abort reasons (SPEC 22.5.2; DECISIONS R5-M15): each reason's index, its template name and its
// message text, and the text of their markers in a runtime template, which LlvmModuleText's one scan writes (the reason table with
// the message constants at `{{abort_reasons}}`, the reason count at `{{abort_reason_count}}` and the index at each
// `{{reason_<name>}}` call site).
// Input: a marker's name and the expanded text being written. Output: the marker's text appended; the reason index generated code
// passes to the Abort routine.
// Invariants: indices are module-local ABI values, contiguous from 0 in table order; message texts are printable ASCII without
// `"` or `\`, checked where the table is written, so they need no escaping.
// Must not take syntax, HIR, Binding internals or MIR types, or use LINQ.

using System.Globalization;
using System.Text;

namespace Kimi.Compiler.Backend;

/// <summary>The runtime abort reasons: their indices, names and messages.</summary>
internal static class AbortReasons
{
    internal const int Stdout = 0;
    internal const int AllocationSize = 1;
    internal const int Allocation = 2;
    internal const int Free = 3;
    internal const int StringRelease = 4;
    internal const int IntegerOverflow = 5;
    internal const int IntegerDivisionZero = 6;
    internal const int IntegerShiftCount = 7;
    internal const int IntegerConversion = 8;
    internal const int FloatingConversion = 10;
    internal const int IndexBounds = 9;
    internal const int ArgumentRange = 11;
    internal const int Format = 12;
    internal const int MissingKey = 13;
    internal const int DuplicateKey = 14;
    internal const int ReferenceCount = 15;
    internal const int StaticCycle = 16;
    internal const int Clock = 17;
    internal const int StaticShutdown = 18;

    // Indices are module-local ABI values. The template's table, lengths and call sites
    // are expanded once from these records; the warm writer only copies the resulting text.
    internal static ReadOnlySpan<AbortReason> All => Reasons;

    private static readonly AbortReason[] Reasons =
    [
        new(Stdout, "stdout", "KIMI_E_STDOUT: Failed to write to stdout"),
        new(AllocationSize, "size", "KIMI_E_ALLOC_SIZE: Allocation size exceeds limit"),
        new(Allocation, "alloc", "KIMI_E_ALLOC: Failed to allocate memory"),
        new(Free, "free", "KIMI_E_FREE: Failed to free memory"),
        new(StringRelease, "release", "KIMI_E_STRING_RELEASE: Invalid string release kind"),
        new(IntegerOverflow, "overflow", "KIMI_E_INT_OVERFLOW: Integer overflow"),
        new(IntegerDivisionZero, "division_zero", "KIMI_E_INT_DIV_ZERO: Integer division or remainder by zero"),
        new(IntegerShiftCount, "shift_count", "KIMI_E_INT_SHIFT_COUNT: Shift count out of range"),
        new(IntegerConversion, "conversion", "KIMI_E_INT_CONVERSION: Integer conversion out of range"),
        new(IndexBounds, "index_bounds", "KIMI_E_INDEX_BOUNDS: Index out of bounds"),
        new(FloatingConversion, "float_conversion", "KIMI_E_FLOAT_CONVERSION: Floating conversion out of range"),
        new(ArgumentRange, "argument_range", "KIMI_E_ARG_RANGE: Argument out of range"),
        new(Format, "format", "KIMI_E_FORMAT: Formatting failed"),
        new(MissingKey, "missing_key", "KIMI_E_MISSING_KEY: Dictionary key was not found"),
        new(DuplicateKey, "duplicate_key", "KIMI_E_DUPLICATE_KEY: Dictionary literal contains an equivalent key"),
        new(ReferenceCount, "ref_count", "KIMI_E_REF_COUNT: Reference count limit exceeded"),
        new(StaticCycle, "static_cycle", "KIMI_E_STATIC_CYCLE: Static initialization cycle"),
        new(Clock, "clock", "KIMI_E_CLOCK: Elapsed-time counter failed"),
        new(StaticShutdown, "static_shutdown", "KIMI_E_STATIC_SHUTDOWN: Static storage unavailable during shutdown"),
    ];

    // Appends the text of a runtime template's abort marker: the reason table and the message constants (`abort_reasons`), the
    // reason count (`abort_reason_count`) or a reason's index (`reason_<name>`); false for any other marker.
    internal static bool Expand(ReadOnlySpan<char> marker, StringBuilder runtime)
    {
        var count = Reasons.Length.ToString(CultureInfo.InvariantCulture);
        if (marker.SequenceEqual("abort_reasons"))
        {
            WriteTable(runtime, count);
            return true;
        }

        if (marker.SequenceEqual("abort_reason_count"))
        {
            runtime.Append(count);
            return true;
        }

        foreach (var reason in Reasons)
        {
            if (marker.StartsWith("reason_", StringComparison.Ordinal) && marker["reason_".Length..].SequenceEqual(reason.Name))
            {
                runtime.Append(reason.Id.ToString(CultureInfo.InvariantCulture));
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the reason of a fixed SPEC 22.5.2 code, whose text begins with the code and a colon.</summary>
    /// <param name="code">The code, such as KIMI_E_INDEX_BOUNDS.</param>
    /// <returns>The reason, or -1 for a code without one.</returns>
    internal static int Of(string code)
    {
        foreach (var reason in Reasons)
        {
            if (reason.Text.Length > code.Length && reason.Text[code.Length] == ':' && reason.Text.StartsWith(code, StringComparison.Ordinal))
            {
                return reason.Id;
            }
        }

        return -1;
    }

    // The reason table, then each reason's message constant; indices are contiguous and texts plain, or the template fails.
    private static void WriteTable(StringBuilder runtime, string count)
    {
        runtime.Append("@__kimi_reasons = private constant [").Append(count).Append(" x { ptr, i64 }] [\n");
        for (var i = 0; i < Reasons.Length; i++)
        {
            var reason = Reasons[i];
            if (reason.Id != i || !IsPlain(reason.Text))
            {
                throw new InvalidDataException("Abort reasons require contiguous indices and unescaped ASCII text.");
            }

            runtime.Append("  { ptr, i64 } { ptr @__kimi_").Append(reason.Name).Append("_reason, i64 ")
                .Append(reason.Text.Length.ToString(CultureInfo.InvariantCulture)).Append(" }").Append(i + 1 == Reasons.Length ? "\n" : ",\n");
        }

        runtime.Append("]\n");
        foreach (var reason in Reasons)
        {
            runtime.Append("@__kimi_").Append(reason.Name).Append("_reason = private constant [")
                .Append(reason.Text.Length.ToString(CultureInfo.InvariantCulture)).Append(" x i8] c\"").Append(reason.Text).Append("\"\n");
        }
    }

    // Whether the text is printable ASCII without " or \, so an LLVM c"..." constant holds it unescaped.
    private static bool IsPlain(string text)
    {
        foreach (var c in text)
        {
            if (c < ' ' || c > '~' || c is '"' or '\\')
            {
                return false;
            }
        }

        return true;
    }

    internal readonly record struct AbortReason(int Id, string Name, string Text);
}
