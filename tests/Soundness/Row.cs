// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The rows of the tables (FrameP): a name, tags, and text with the holes that FrameP.cs lists. A row holds no code.

/// <summary>A row of an axis.</summary>
/// <param name="Name">The name, unique in its axis.</param>
/// <param name="Tags">Words that a condition reads as <c>#word</c> and the writer as a fact of the row; <c>key=value</c> gives a value.</param>
internal record Row(string Name, string Tags = "")
{
    private readonly string[] tags = Tags.Split(' ');

    public bool Is(string tag) => this.tags.Contains(tag);

    /// <summary>Reads a variance: 1 covariant (also where the tags say nothing), -1 contravariant, 0 invariant.</summary>
    /// <param name="tags">The tags.</param>
    /// <param name="key">The key of the tag.</param>
    /// <returns>The variance.</returns>
    protected static int VarianceOf(string tags, string key) => tags.Contains(key + "=-") ? -1 : tags.Contains(key + "=0") ? 0 : 1;
}

/// <summary>A Source. One over a Type parameter T has the tag <c>generic</c> and the texts from <see cref="Generic"/> on; with the tag <c>lentT</c> the
/// lent value is a T, or a Type made of T.</summary>
internal sealed record SourceRow(string Name, string Tags) : Row(Name, Tags)
{
    /// <summary>Gets the kind of fact that states the relation, by which the covering set counts some tuples.</summary>
    public string Group { get; } = Tags.Split(' ').First(static x => x.StartsWith("group=", StringComparison.Ordinal));

    /// <summary>Gets the Type's variance in the short Origin.</summary>
    public int Variance { get; } = VarianceOf(Tags, "var");

    public string Declarations { get; init; } = string.Empty;

    /// <summary>Gets the Type that a Layer borrows.</summary>
    public string? Stored { get; init; }

    /// <summary>Gets <see cref="Stored"/>, and the lent value's Type, over the concrete T.</summary>
    public string? StoredConcrete { get; init; }

    /// <summary>Gets the whole Type, layer included, of a Source without <see cref="Stored"/>.</summary>
    public string? Whole { get; init; }

    /// <summary>Gets <see cref="Whole"/> over the concrete T.</summary>
    public string? WholeConcrete { get; init; }

    /// <summary>Gets the clauses of the set {h} that the Type names.</summary>
    public string SetClauses { get; init; } = string.Empty;

    public string? Generic { get; init; }

    public string Constraints { get; init; } = string.Empty;

    /// <summary>Gets the lent value's Type.</summary>
    public string? Lent { get; init; }

    /// <summary>Gets the lent value, made of the short borrow {ov}.</summary>
    public string LentArgument { get; init; } = "o";

    /// <summary>Gets the expression by which the lent value {v} gives its borrow.</summary>
    public string? Lending { get; init; }

    /// <summary>Gets the concrete Type argument.</summary>
    public string? Instance { get; init; }

    /// <summary>Gets the Type argument as the frame writes it, where <see cref="Instance"/> names a Type parameter of the caller's.</summary>
    public string? FrameInstance { get; init; }

    /// <summary>Gets the abstract caller's own Type parameter, its Constraints and the lent value's Type over it, where they are not the Source's.</summary>
    public string? CallerGeneric { get; init; }

    public string? CallerConstraints { get; init; }

    public string? CallerLent { get; init; }

    /// <summary>Gets an input that an abstract caller needs to fix its Type parameter, with its argument and the local that the argument reads.</summary>
    public string? CallerInput { get; init; }

    public string CallerArgument { get; init; } = string.Empty;

    public string CallerLocal { get; init; } = string.Empty;
}

/// <summary>A Layer over the stored Type {V}.</summary>
internal sealed record LayerRow(string Name, string Tags = "") : Row(Name, Tags)
{
    /// <summary>Gets the variance in the stored Type; every Layer is covariant in its own Origin, the long one.</summary>
    public int TargetVariance { get; } = VarianceOf(Tags, "target");

    public string Declarations { get; init; } = string.Empty;

    public string Type { get; init; } = "{V}";

    /// <summary>Gets the Type with the pair layer's Semantics fixed.</summary>
    public string? TypeConcrete { get; init; }

    public string? Generic { get; init; }

    public string Constraints { get; init; } = string.Empty;

    public string? Instance { get; init; }
}

/// <summary>The Parts around the layered Type {W}.</summary>
internal sealed record PartsRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public int Variance { get; } = VarianceOf(Tags, "var");

    public string Declarations { get; init; } = string.Empty;

    public string Type { get; init; } = "{W}";

    /// <summary>Gets a value of the Type that holds no borrow.</summary>
    public string? Literal { get; init; }
}

/// <summary>A Position. The texts serve the rows whose relation stands in a declaration of their own.</summary>
internal sealed record PositionRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public bool IsResult { get; } = Tags.Contains("result");

    public string Declarations { get; init; } = string.Empty;

    /// <summary>Gets the lender's declaration and the call, in place of the Use's.</summary>
    public string? Lender { get; init; }

    public string? Call { get; init; }

    /// <summary>Gets the caller's input that the call needs, its argument and the locals that the argument reads.</summary>
    public string? CallerInput { get; init; }

    public string CallerArgument { get; init; } = string.Empty;

    public string Locals { get; init; } = string.Empty;
}

/// <summary>A Use: the lender's declaration and the operation that reaches it.</summary>
internal sealed record UseRow(string Name, string Tags = "") : Row(Name, Tags)
{
    /// <summary>Gets the lender's declaration; none where the lender is an anonymous function or the Source's own requirement.</summary>
    public string Lender { get; init; } = string.Empty;

    /// <summary>Gets a function between the caller and the lender.</summary>
    public string Helper { get; init; } = string.Empty;

    /// <summary>Gets the statements before the call.</summary>
    public string Before { get; init; } = string.Empty;

    public string Call { get; init; } = string.Empty;

    public string? CallerGeneric { get; init; }

    public string? CallerInput { get; init; }

    public string CallerArgument { get; init; } = string.Empty;

    public string CallerConstraints { get; init; } = string.Empty;

    public string CallerSets { get; init; } = string.Empty;
}

/// <summary>A form of the short borrow's input.</summary>
internal sealed record LentRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public string Type { get; init; } = string.Empty;

    /// <summary>Gets the Type as a Field's of a struct {b, e, s}.</summary>
    public string? FieldType { get; init; }

    public string Lending { get; init; } = "{v}";
}

/// <summary>An Evidence row with the tag <c>slot</c> has texts: a function whose Type slot only a signature with the layered Type {w} binds.</summary>
internal sealed record EvidenceRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public string Declarations { get; init; } = string.Empty;

    public string Before { get; init; } = string.Empty;

    /// <summary>Gets the caller's inputs that hold the signature, one a line, and their arguments.</summary>
    public string? CallerInput { get; init; }

    public string CallerArgument { get; init; } = string.Empty;

    /// <summary>Gets the function that such an argument names, and its names for the two Origins.</summary>
    public string Function { get; init; } = string.Empty;

    public Origins FunctionOrigins { get; init; } = new("a", "z");
}

/// <summary>A Route. A row without <see cref="Result"/> stores the borrow through its target.</summary>
internal sealed record RouteRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public string Declarations { get; init; } = string.Empty;

    /// <summary>Gets the Type of the input that fixes the long Origin, and the same as a Field's of a struct {b, e, s}.</summary>
    public string Target { get; init; } = string.Empty;

    public string TargetField { get; init; } = string.Empty;

    /// <summary>Gets the lender's input for a function value that passes the borrow on, its argument and its use.</summary>
    public string? HelperInput { get; init; }

    public string HelperArgument { get; init; } = string.Empty;

    public string HelperUse { get; init; } = string.Empty;

    public string? Result { get; init; }

    /// <summary>Gets the lender's statements, {u} being the lent borrow: before the rest, the returned value, the store.</summary>
    public string Before { get; init; } = string.Empty;

    public string Returned { get; init; } = string.Empty;

    public string Store { get; init; } = string.Empty;

    /// <summary>Gets a long borrow reached from the input p.</summary>
    public string LongValue { get; init; } = "p";

    /// <summary>Gets the long storage, the argument over it, a first value of the result and the expression that reads the borrow.</summary>
    public string Locals { get; init; } = string.Empty;

    public string Long { get; init; } = string.Empty;

    public string Initial { get; init; } = string.Empty;

    public string Read { get; init; } = string.Empty;
}

/// <summary>A Caller, with the Type parameter, the input and the argument that make it generic.</summary>
internal sealed record CallerRow(string Name, string Tags = "") : Row(Name, Tags)
{
    public string? Generic { get; init; }

    public string? Input { get; init; }

    public string Argument { get; init; } = string.Empty;
}

/// <summary>A Death: the text of the function that holds both storages. The first row has none: there the function that holds the short storage returns.</summary>
internal sealed record DeathRow(string Name) : Row(Name)
{
    /// <summary>Gets a borrow of the short storage.</summary>
    public string Short { get; init; } = "short@ref";

    public string? Text { get; init; }
}
