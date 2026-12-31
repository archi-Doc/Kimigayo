// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

#pragma warning disable SA1402 // A failure and what carries it are one unit.

namespace Kimi.Mcp;

/// <summary>Why <c>try</c> gives no check.</summary>
internal enum TryFailureKind : byte
{
    InvalidRequest,
    NoLongerKept,
    TooLarge,
}

/// <summary>What is wrong with an invalid request.</summary>
internal enum RefusalReason : byte
{
    UnknownArgument,
    BadArgument,
    NoProject,
    SeveralProjects,
    UnknownTarget,
    TargetNeeded,
    AmbiguousBase,
    StartWithoutBase,
    StartPastTheEnd,
}

/// <summary>The answer of a call that gives no check; <c>try.output.schema.json</c> describes its members.</summary>
internal sealed record TryFailure(TryFailureKind Failure, string Message, RefusalReason? Reason = null, string? Argument = null)
{
    public string[]? Targets { get; init; }

    public StateName[]? States { get; init; }

    public AnswerList<string>? Projects { get; init; }

    public LookedBelow? LookedBelow { get; init; }

    public TryArguments? Next { get; init; }
}

/// <summary>Ends a call with a failure.</summary>
/// <param name="failure">The failure.</param>
internal sealed class TryException(TryFailure failure) : Exception(failure.Message)
{
    /// <summary>Gets the failure.</summary>
    public TryFailure Failure { get; } = failure;

    /// <summary>Refuses an invalid request.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="argument">The argument.</param>
    /// <param name="message">The message, bounded here, since it may hold the client's words.</param>
    /// <param name="more">Adds what the client can choose from.</param>
    /// <returns>The exception.</returns>
    public static TryException Refuse(RefusalReason reason, string argument, string message, Func<TryFailure, TryFailure>? more = null)
    {
        var failure = new TryFailure(TryFailureKind.InvalidRequest, DiagnosticText.Bound(message, 2_000).Text, reason, DiagnosticText.Bound(argument).Text);
        return new(more is null ? failure : more(failure));
    }
}
