// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi.Checking;
using Kimi.Diagnostics;

namespace Kimi.Mcp;

/// <summary>The arguments of <c>try</c>, which are also how an answer names the request that goes on; <c>try.input.schema.json</c> describes them.</summary>
internal sealed record TryArguments(string? Project = null, string? Target = null, bool? Debug = null, CheckMode? Mode = null, string? Base = null, string? Start = null)
{
    /// <summary>Reads the arguments of a call.</summary>
    /// <param name="arguments">The object, or nothing.</param>
    /// <returns>The arguments.</returns>
    /// <exception cref="TryException">One is unknown or has no value that it can have.</exception>
    public static TryArguments Read(JsonElement arguments)
    {
        var read = new TryArguments();
        foreach (var argument in arguments.ValueKind == JsonValueKind.Undefined ? default : arguments.EnumerateObject())
        {
            var (name, value) = (argument.Name, argument.Value);
            read = name switch
            {
                "project" => read with { Project = Text() },
                "target" => read with { Target = Text() },
                "debug" => read with { Debug = value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Bad("true or false") } },
                "mode" => read with { Mode = Text() switch { "Product" => CheckMode.Product, "Test" => CheckMode.Test, _ => throw Bad("Product or Test") } },
                "base" => read with { Base = Text() is { Length: >= HeldStates.Digits and <= 64 } digits && !digits.AsSpan().ContainsAnyExcept("0123456789abcdef") ? digits : throw Bad("a number that an answer showed") },
                "start" => read with { Start = AnswerPlace.Read(Text()) is { } place ? place.ToString() : throw Bad("a place that an answer showed, such as diagnostics:41") },
                _ => throw TryException.Refuse(RefusalReason.UnknownArgument, name, $"try has no argument \"{DiagnosticText.Bound(name).Text}\"; it has project, target, debug, mode, base and start."),
            };

            string Text() => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Bad("a text");

            TryException Bad(string wanted) => TryException.Refuse(RefusalReason.BadArgument, name, $"The argument \"{name}\" needs {wanted}.");
        }

        return read is { Start: not null, Base: null } ? throw TryException.Refuse(RefusalReason.StartWithoutBase, "start", "\"start\" goes on in an earlier answer, so it needs that answer's \"base\".") : read;
    }
}
