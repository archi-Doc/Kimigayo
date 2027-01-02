// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Kimi.Testing;

namespace Kimi.Checking;

/// <summary>The outcome of one check (SPEC 23.2.2).</summary>
/// <remarks>
/// A cancelled check has no output: the check entry lets <see cref="OperationCanceledException"/> propagate, so cancellation
/// is never published.
/// </remarks>
public enum CheckOutcome : byte
{
    /// <summary>Checked, with or without errors.</summary>
    Completed,

    /// <summary>An input or the effective configuration could not be established; an <c>Input</c> Error explains it.</summary>
    Blocked,

    /// <summary>An exception inside the compiler, or a violation of the diagnostic contract; one <c>CheckFaulted_Kd</c> Error explains it.</summary>
    Faulted,
}

/// <summary>The mode of a check unit (SPEC 23.2.1).</summary>
public enum CheckMode : byte
{
    /// <summary>The product inputs.</summary>
    Product,

    /// <summary>Test preparation without discovery or execution.</summary>
    Test,
}

/// <summary>Whether a product check found <c>#Test</c> functions in the project's own sources (SPEC 23.2.1).</summary>
public enum TestPresence : byte
{
    /// <summary>None was found, and every such source parsed without source errors.</summary>
    No,

    /// <summary>A marker was found.</summary>
    Yes,

    /// <summary>The scan could not decide.</summary>
    Unknown,
}

/// <summary>What one check produced, before the language server attaches its recorded inputs.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Accepted">Whether every selected target passed the front-end checks.</param>
/// <param name="Presence">The test presence of a product check.</param>
/// <param name="Diagnostics">The diagnostic records in result order (SPEC 23.1).</param>
/// <param name="Sources">The source table the records refer to (SPEC 23.1.2).</param>
public sealed record CheckOutput(CheckOutcome Outcome, bool Accepted, TestPresence Presence, CheckDiagnostic[] Diagnostics, DiagnosticSource[] Sources)
{
    /// <summary>Initializes a new instance of the <see cref="CheckOutput"/> class from finalized diagnostics.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="accepted">Whether every selected target passed the front-end checks.</param>
    /// <param name="presence">The test presence of a product check.</param>
    /// <param name="result">The finalized diagnostics.</param>
    public CheckOutput(CheckOutcome outcome, bool accepted, TestPresence presence, DiagnosticResult result)
        : this(outcome, accepted, presence, result.Diagnostics, result.Sources)
    {
    }

    /// <summary>Gets optional detached editor information, or null when not requested or unavailable.</summary>
    internal HoverSnapshot? Hover { get; init; }

    /// <summary>Gets an optional editor-generation failure for logging, without changing the check outcome.</summary>
    internal string? HoverFault { get; init; }

    /// <summary>Gets a value indicating whether a Condition named the unit's Debug setting (<see cref="Compiler.Compilation.ReadsDebug"/>), so that the
    /// unit with the other setting may select other source; null where the check parsed nothing or is not Completed.</summary>
    internal bool? ReadsDebug { get; init; }

    /// <summary>Gets the tests of an accepted Test unit, in the order of a listing; null for any other unit. They are plain data and hold no compilation.</summary>
    internal TestCase[]? Tests { get; init; }

    /// <summary>Creates the output of a check that an input or its configuration blocked before the check entry ran (SPEC 23.2.2).</summary>
    /// <param name="location">The input it concerns, such as the project file, or the default value for none.</param>
    /// <param name="reasons">The independent failures (SPEC 23.1.2), each its own record: the <c>Input</c> Error its classifier gives,
    /// with the environment-dependent text published as a bounded Note, or none.</param>
    /// <returns>The Blocked output: those records, without a range.</returns>
    public static CheckOutput Blocked(SourceIdentity location, params IReadOnlyList<(DiagnosticCode Code, string? Note)> reasons)
    {
        var owner = new DiagnosticOwner();
        foreach (var (code, note) in reasons)
        {
            owner.Report(DiagnosticPartition.Input, code, location.IsEmpty ? null : location.Value, note: note);
        }

        return new(CheckOutcome.Blocked, false, TestPresence.Unknown, owner.Finalize());
    }
}
