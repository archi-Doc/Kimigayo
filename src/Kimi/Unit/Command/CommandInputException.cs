// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Command;

/// <summary>The command's own Input error: its inputs cannot be selected or its options do not fit (SPEC 23.2.3, IMPL 20.3, 20.3.1). Only
/// the command layer throws it, where it decides the failure (a selection read classifies its own failure there). It carries one message
/// per independent failure (SPEC 23.1.2), never none; <see cref="CommandExecution"/> prints each as its own record and fails the command.
/// Renderers read <see cref="Messages"/>, never <see cref="Exception.Message"/>, which joins them for any other reader.</summary>
/// <param name="messages">The errors, one per independent failure; nonempty.</param>
internal sealed class CommandInputException(params IReadOnlyList<string> messages) : Exception(string.Join(Environment.NewLine, messages))
{
    /// <summary>Gets the errors, one per independent failure (SPEC 23.1.2); never empty.</summary>
    public IReadOnlyList<string> Messages { get; } = messages;
}
