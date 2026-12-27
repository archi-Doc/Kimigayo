// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The rows of the tables (FrameP): a name, tags, and texts with the holes that FrameP.cs lists. A row holds no code.

/// <summary>A row of an axis.</summary>
/// <param name="Name">The name, unique in its axis.</param>
/// <param name="Tags">Words that a condition reads as <c>#word</c> and the writer as a fact of the row; <c>key=value</c> gives a value.</param>
internal record Row(string Name, string Tags = "")
{
    private readonly string[] tags = Tags.Split(' ');

    /// <summary>Gets the texts into which the writer puts the parts of a contract; a condition reads their holes as <c>$(hole)</c>.</summary>
    protected virtual string Texts => string.Empty;

    public bool Is(string word) => this.Name == word || this.tags.Contains(word);

    public bool Has(string hole) => this.Texts.Contains($"$({hole})") || this.Texts.Contains($"$(+{hole})");

    /// <summary>Reads a variance: 1 covariant, where the tags say nothing, -1 contravariant, 0 invariant.</summary>
    /// <param name="key">The key of the tag.</param>
    /// <returns>The variance.</returns>
    protected int VarianceOf(string key) => this.Is(key + "=-") ? -1 : this.Is(key + "=0") ? 0 : 1;
}

/// <summary>A Source. One over a Type parameter T has the tag <c>generic</c>; with <c>lentT</c> the lent value is a T, or a Type made of T, that holds
/// the short borrow and lends it through the Contract Lend.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The declarations that its Types need.</param>
/// <param name="Stored">The Type that a Layer borrows.</param>
/// <param name="StoredConcrete"><paramref name="Stored"/>, and the lent value's Type, over the concrete T.</param>
/// <param name="Whole">The whole Type, layer included, of a Source without <paramref name="Stored"/>.</param>
/// <param name="WholeConcrete"><paramref name="Whole"/> over the concrete T.</param>
/// <param name="SetClauses">The clauses of the set $(h) that the Type names.</param>
/// <param name="Generic">The Type parameter.</param>
/// <param name="Constraints">Its Constraints.</param>
/// <param name="Lent">The lent value's Type.</param>
/// <param name="Lending">How the lent value $(v) gives its borrow, where not through Lend.</param>
/// <param name="Instance">The concrete Type argument.</param>
/// <param name="FrameInstance">The same as the frame writes it, where <paramref name="Instance"/> names a Type parameter of the caller's.</param>
/// <param name="CallerGeneric">The abstract caller's own Type parameter, where it is not the Source's.</param>
/// <param name="CallerConstraints">The Constraints of <paramref name="CallerGeneric"/>.</param>
/// <param name="CallerLent">The lent value's Type over it.</param>
/// <param name="CallerInputs">Inputs that an abstract caller needs to fix its Type parameter.</param>
/// <param name="CallerLocal">The local that their arguments read.</param>
internal sealed record SourceRow(string Name, string Tags, string Declarations = "", string? Stored = null, string? StoredConcrete = null, string? Whole = null, string? WholeConcrete = null, string SetClauses = "", string? Generic = null, string Constraints = "", string? Lent = null, string? Lending = null, string? Instance = null, string? FrameInstance = null, string? CallerGeneric = null, string? CallerConstraints = null, string? CallerLent = null, Input[]? CallerInputs = null, string CallerLocal = "") : Row(Name, Tags)
{
    /// <summary>Gets the kind of fact that states the relation, by which the covering set counts some tuples.</summary>
    public string Group { get; } = Tags.Split(' ').First(static x => x.StartsWith("group=", StringComparison.Ordinal));

    /// <summary>Gets the Type's variance in the short Origin.</summary>
    public int Variance => this.VarianceOf("var");
}

/// <summary>A Position. The texts serve the rows whose relation stands in a declaration of their own.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The declarations that its Types need.</param>
/// <param name="Lender">The lender's declaration, in place of the Use's.</param>
/// <param name="Pick">The lender's name at the use, $(pick).</param>
/// <param name="Call">The call, in place of the Use's.</param>
/// <param name="CallerInputs">The caller's input that the call needs.</param>
/// <param name="Locals">The locals that its argument reads.</param>
internal sealed record PositionRow(string Name, string Tags = "", string Declarations = "", string? Lender = null, string Pick = "pick", string? Call = null, Input[]? CallerInputs = null, string Locals = "") : Row(Name, Tags)
{
    public bool IsResult => this.Is("result");

    protected override string Texts => this.Lender ?? string.Empty;
}

/// <summary>A Use: the lender's declaration and the operation that reaches it.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Lender">The lender's declaration; none where the lender is an anonymous function or the Source's own requirement.</param>
/// <param name="Helper">A function between the caller and the lender.</param>
/// <param name="Before">The statements before the call.</param>
/// <param name="Call">The call.</param>
/// <param name="CallerGeneric">A Type parameter of the caller.</param>
/// <param name="CallerInputs">The caller's inputs.</param>
/// <param name="CallerConstraints">The caller's Constraints.</param>
/// <param name="CallerSets">The clauses of the Origin sets that the caller's inputs name.</param>
internal sealed record UseRow(string Name, string Tags = "", string Lender = "", string Helper = "", string Before = "", string Call = "", string? CallerGeneric = null, Input[]? CallerInputs = null, string CallerConstraints = "", string CallerSets = "") : Row(Name, Tags)
{
    protected override string Texts => string.Concat([this.Lender, this.Helper, this.Before, this.Call, .. (this.CallerInputs ?? []).Select(static x => x.Type + x.Argument + x.Default)]);
}

/// <summary>A Route. A row without a result, tag <c>store</c>, stores the borrow through its target. $(u) is the lent borrow.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The declarations that its Types need.</param>
/// <param name="Target">The Type of the input p that fixes the long Origin.</param>
/// <param name="TargetField">The same as a Field's of a struct {b, e, s}.</param>
/// <param name="Helper">The lender's input for a function value that passes the borrow on.</param>
/// <param name="HelperUse">Its argument where the caller passes its own on.</param>
/// <param name="Result">The lender's result.</param>
/// <param name="Before">The lender's statements before the rest.</param>
/// <param name="Returned">The returned value.</param>
/// <param name="Store">The store.</param>
/// <param name="LongValue">A long borrow reached from the input p.</param>
/// <param name="Locals">The long storage.</param>
/// <param name="Long">The argument over it.</param>
/// <param name="Initial">A first value of the result.</param>
/// <param name="Read">The expression that reads the borrow.</param>
internal sealed record RouteRow(string Name, string Tags = "", string Declarations = "", string Target = "", string TargetField = "", Input? Helper = null, string HelperUse = "", string? Result = null, string Before = "", string Returned = "", string Store = "", string LongValue = "p", string Locals = "", string Long = "", string Initial = "", string Read = "") : Row(Name, Tags);

/// <summary>A Layer over the stored Type $(V). Every Layer is covariant in its own Origin, the long one.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The declarations that its Type needs.</param>
/// <param name="Type">The Type.</param>
/// <param name="TypeConcrete">The Type with the pair layer's Semantics fixed.</param>
/// <param name="Generic">The pair parameter.</param>
/// <param name="Constraints">Its Constraints.</param>
/// <param name="Instance">Its argument.</param>
internal sealed record LayerRow(string Name, string Tags = "", string Declarations = "", string Type = "$(V)", string? TypeConcrete = null, string? Generic = null, string Constraints = "", string? Instance = null) : Row(Name, Tags)
{
    /// <summary>Gets the variance in the stored Type.</summary>
    public int TargetVariance => this.VarianceOf("target");
}

/// <summary>The Parts around the layered Type $(W).</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The declarations that its Type needs.</param>
/// <param name="Type">The Type.</param>
/// <param name="Literal">A value of the Type that holds no borrow.</param>
internal sealed record PartsRow(string Name, string Tags = "", string Declarations = "", string Type = "$(W)", string Literal = "") : Row(Name, Tags)
{
    public int Variance => this.VarianceOf("var");
}

/// <summary>A form of the short borrow's input.</summary>
/// <param name="Name">The name.</param>
/// <param name="Type">The Type.</param>
/// <param name="FieldType">The Type as a Field's of a struct {b, e, s}, where it differs.</param>
/// <param name="Lending">How the input $(v) gives the borrow.</param>
internal sealed record LentRow(string Name, string Type, string? FieldType = null, string Lending = "$(v)") : Row(Name);

/// <summary>An Evidence. A row with the tag <c>slot</c> has texts: a function whose Type slot only a signature with the layered Type $(w) binds.</summary>
/// <param name="Name">The name.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Declarations">The function.</param>
/// <param name="Before">The statements that bind the slot and give the argument w1.</param>
/// <param name="CallerInputs">The caller's inputs that hold the signature.</param>
/// <param name="Function">The function that such an argument names.</param>
/// <param name="FunctionOrigins">Its names for the two Origins.</param>
internal sealed record EvidenceRow(string Name, string Tags = "", string Declarations = "", string Before = "", Input[]? CallerInputs = null, string Function = "", Origins? FunctionOrigins = null) : Row(Name, Tags)
{
    protected override string Texts => this.Before + this.Function;
}

/// <summary>A Caller, with the Type parameter and the input that make it generic.</summary>
/// <param name="Name">The name.</param>
/// <param name="Generic">The Type parameter.</param>
/// <param name="First">The input.</param>
internal sealed record CallerRow(string Name, string? Generic = null, Input? First = null) : Row(Name);

/// <summary>A Death: the text of the function that holds both storages. The first row has none: there the function that holds the short storage returns.</summary>
/// <param name="Name">The name.</param>
/// <param name="Short">A borrow of the short storage.</param>
/// <param name="Text">The text.</param>
internal sealed record DeathRow(string Name, string Short = "short@ref", string? Text = null) : Row(Name);
