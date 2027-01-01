// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Checking;

#pragma warning disable SA1600 // The one writer of the texts that Hover's facts carry (HoverFacts.cs).

internal static class HoverText
{
    internal static string Details(string? note, HoverSlot? slot, string? implicitResult, HoverInference[] inferred)
        => Join(
        [
            note,
            slot switch
            {
                null => null,
                { Name: null } => "Override correspondence: unavailable",
                { IsOverride: true } => "Inherited public contract: " + slot.Name,
                _ => "Public virtual slot: " + slot.Name,
            },
            Line("Implicit result: ", implicitResult),
            Line("Binding checks: ", slot?.Binding),
            Line("Ownership checks: ", slot?.Ownership),
            .. inferred.Select(static x => $"Inferred associate {x.Contract}.{x.Name} is {x.Type}; source: {x.Source} declared result"),
        ]);

    internal static string Call(string? result, string[] staticArguments, HoverDispatch? dispatch)
        => Join(
        [
            Line("Result: ", result),
            staticArguments.Length == 0 ? null : "Static arguments: " + string.Join(", ", staticArguments),
            dispatch is null ? null : "Dispatch: " + (dispatch.IsDirect ? "direct base" : "dynamic"),
            Line("Bound slot: ", dispatch?.Slot),
            Line("Base lookup: ", dispatch?.BaseLookup),
            Line("Implementation: ", dispatch?.Implementation),
            dispatch?.Receiver is { } receiver ? $"Receiver: {receiver.Source} -> {receiver.Target}" : null,
            Line("Receiver compatibility: ", dispatch?.Receiver?.Compatibility),
            Line("Base-view erasure: ", dispatch?.Erasure),
        ]);

    internal static string Bound(string call, string role, string of, bool isConfined, HoverEvidence[] evidence)
        => Join(
        [
            "Call: " + call,
            role + ": " + of,
            "Available bound: " + (isConfined ? Constants.ConfinedKeyword : "none"),
            .. evidence.SelectMany(static x => new[]
            {
                "Declared by: " + x.DeclaredBy,
                x.Premise is null ? $"Public guarantee: {x.Where} effect {Constants.ConfinedKeyword}" : $"Premise: {x.Premise} effect {Constants.ConfinedKeyword} (in {x.Where})",
            }),
        ]);

    private static string? Line(string title, string? fact) => fact is null ? null : title + fact;

    private static string Join(string?[] lines) => string.Join(Environment.NewLine, lines.Where(static x => x is not null));
}
