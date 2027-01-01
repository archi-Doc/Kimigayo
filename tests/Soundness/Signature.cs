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
    public bool IsCopy => this.Type is "i32" or ['r', 'e', 'f', '/' or '{', ..];

    public override string ToString() => this.Default is null ? $"{this.Name}: {this.Type}" : $"{this.Name}: {this.Type} = {this.Default}";
}

/// <summary>The contract of a function: what its header writes. Its texts only name their Origins; <see cref="Headers"/> declares them.</summary>
internal sealed class Signature
{
    public List<string> Generics { get; } = [];

    public List<Input> Inputs { get; } = [];

    public string? Result { get; set; }

    /// <summary>Gets the clauses; one on a Type parameter of its own is written there (SPEC 8.2.1).</summary>
    public List<string> Constraints { get; } = [];

    /// <summary>Gets the Origin clauses.</summary>
    public List<string> Relations { get; } = [];

    public string GenericText => this.Generics.Count == 0 ? string.Empty : $"<{string.Join(", ", this.Generics.Select(x => this.ConstraintLines.FirstOrDefault(y => IsOn(x, y)) ?? x))}>";

    /// <summary>Gets the Type parameters as the declaration names them in its own Types.</summary>
    public string GenericNames => this.Generics.Count == 0 ? string.Empty : $"<{string.Join(", ", this.Generics)}>";

    /// <summary>Gets the inputs; those with a default stand last.</summary>
    public string InputText => string.Join(", ", this.Inputs.OrderBy(static x => x.Default is not null));

    /// <summary>Gets the inputs as a declaration writes them that inherits their defaults.</summary>
    public string PlainInputText => string.Join(", ", this.Inputs.OrderBy(static x => x.Default is not null).Select(static x => x with { Default = null }));

    public string InputTypes => string.Join(", ", this.Inputs.Select(static x => x.Type));

    public string ResultText => this.Result is null ? string.Empty : $" -> {this.Result}";

    public string ResultType => this.Result ?? "()";

    /// <summary>Gets the Constraints that no Type parameter holds.</summary>
    public string OwnConstraints => Template.Lines(this.ConstraintLines.Where(x => !this.Generics.Exists(y => IsOn(y, x))));

    public string Clauses => Template.Lines([this.OwnConstraints, .. this.Relations]);

    private IEnumerable<string> ConstraintLines => this.Constraints.SelectMany(static x => x.Split('\n'));

    /// <summary>Writes the arguments of a call, which passes nothing for an input with a default or with an empty argument.</summary>
    /// <param name="argument">Gives an input's argument.</param>
    /// <returns>The arguments.</returns>
    public string Arguments(Func<Input, string> argument) => string.Join(", ", this.Inputs.Where(static x => x.Default is null).Select(argument).Where(static x => x.Length != 0));

    public string Function(string name, string body)
        => $"func {name}{this.GenericText}({this.InputText}){this.ResultText}\n{Template.Indent(Template.Lines(this.Clauses, body))}";

    private static bool IsOn(string generic, string constraint) => constraint.StartsWith(generic + " is ", StringComparison.Ordinal);
}
