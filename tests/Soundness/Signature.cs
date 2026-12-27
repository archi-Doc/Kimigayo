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

/// <summary>The contract of a function: what its header writes.</summary>
internal sealed class Signature
{
    public List<string> Generics { get; } = [];

    public List<Input> Inputs { get; } = [];

    public string? Result { get; set; }

    public List<string> Constraints { get; } = [];

    /// <summary>Gets the Origin clauses.</summary>
    public List<string> Relations { get; } = [];

    /// <summary>Gets the Origins that stand around the declaration: it names them and declares the others of its inputs.</summary>
    public List<string> Visible { get; } = [];

    /// <summary>Gets the Origins that the inputs name.</summary>
    public IEnumerable<string> Named => this.Inputs.SelectMany(static x => Origins.NamesOf(x.Type));

    public string GenericText => this.Generics.Count == 0 ? string.Empty : $"<{string.Join(", ", this.Generics)}>";

    /// <summary>Gets the inputs, which declare their Origins; those with a default stand last.</summary>
    public string InputText
    {
        get
        {
            HashSet<string> known = [Origins.Static, .. this.Visible, .. this.Inputs.Select(static x => x.Name)];
            return string.Join(", ", this.Inputs.OrderBy(static x => x.Default is not null).Select(x => x with { Type = Origins.Declare(x.Type, known) }));
        }
    }

    /// <summary>Gets the inputs as a declaration writes them that inherits their Origins and defaults.</summary>
    public string PlainInputText => string.Join(", ", this.Inputs.OrderBy(static x => x.Default is not null).Select(static x => x with { Default = null }));

    public string InputTypes => string.Join(", ", this.Inputs.Select(static x => x.Type));

    public string ResultText => this.Result is null ? string.Empty : $" -> {this.Result}";

    public string ResultType => this.Result ?? "()";

    public string Clauses => Template.Lines([.. this.Constraints, .. this.Relations]);

    /// <summary>Writes the arguments of a call, which passes nothing for an input with a default or with an empty argument.</summary>
    /// <param name="argument">Gives an input's argument.</param>
    /// <returns>The arguments.</returns>
    public string Arguments(Func<Input, string> argument) => string.Join(", ", this.Inputs.Where(static x => x.Default is null).Select(argument).Where(static x => x.Length != 0));

    public string Function(string name, string body)
        => $"func {name}{this.GenericText}({this.InputText}){this.ResultText}\n{Template.Indent(Template.Lines(this.Clauses, body))}";
}
