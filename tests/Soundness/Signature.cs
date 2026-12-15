// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>An input of a function that the writer composes.</summary>
/// <param name="Name">The name.</param>
/// <param name="Type">The Type.</param>
/// <param name="Argument">What the function's own caller passes, where that caller is composed with it.</param>
/// <param name="Default">The default.</param>
internal readonly record struct Input(string Name, string Type, string Argument = "", string? Default = null)
{
    /// <summary>Gets a value indicating whether the Type is Copy, so that the name alone passes the value on.</summary>
    public bool IsCopy => this.Type == "i32" || this.Type.StartsWith("ref/", StringComparison.Ordinal);

    /// <summary>Reads <c>name: Type</c> or <c>name: Type = default</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="argument">The argument.</param>
    /// <returns>The input.</returns>
    public static Input Parse(string text, string argument)
    {
        var halves = text.Split(" = ", 2);
        var (name, type) = halves[0].Split(": ", 2) is [var x, var y] ? (x, y) : throw new FormatException($"'{text}' is no input.");
        return new(name, type, argument, halves.Length == 2 ? halves[1] : null);
    }

    public override string ToString() => this.Default is null ? $"{this.Name}: {this.Type}" : $"{this.Name}: {this.Type} = {this.Default}";
}

/// <summary>The contract of a function: what its header writes.</summary>
internal sealed class Signature
{
    public List<string> Generics { get; } = [];

    public List<Input> Inputs { get; } = [];

    public string? Result { get; set; }

    public List<string> Constraints { get; } = [];

    /// <summary>Gets the clauses that bind the Origin sets of the Types written here.</summary>
    public List<string> Sets { get; } = [];

    /// <summary>Gets the other Origin clauses.</summary>
    public List<string> Relations { get; } = [];

    public string GenericText => this.Generics.Count == 0 ? string.Empty : $"<{string.Join(", ", this.Generics)}>";

    /// <summary>Gets the inputs; those with a default stand last.</summary>
    public string InputText => string.Join(", ", this.Inputs.OrderBy(static x => x.Default is not null));

    public string InputTypes => string.Join(", ", this.Inputs.Select(static x => x.Type));

    public string ResultText => this.Result is null ? string.Empty : $" -> {this.Result}";

    public string ResultType => this.Result ?? "()";

    public string Clauses => Template.Lines([.. this.Constraints, .. this.Sets, .. this.Relations]);

    /// <summary>Writes the arguments of a call, which passes nothing for an input with a default.</summary>
    /// <param name="argument">Gives an input's argument.</param>
    /// <returns>The arguments.</returns>
    public string Arguments(Func<Input, string> argument) => string.Join(", ", this.Inputs.Where(static x => x.Default is null).Select(argument));

    public string Function(string name, string body)
        => $"func {name}{this.GenericText}({this.InputText}){this.ResultText}\n{Template.Indent(Template.Lines(this.Clauses, body))}";
}
