// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // Property contracts share their identity vocabulary.
#pragma warning disable CS1591 // Metadata members are named for their semantic roles.

/// <summary>Retained Property semantics; standard access is a Place permission, not a function.</summary>
public sealed class BoundProperty
{
    internal BoundProperty(BindingSymbol symbol)
    {
        this.Symbol = symbol;
        this.Getter = new(this, PropertyAccessorKind.Get);
        this.Setter = new(this, PropertyAccessorKind.Set);
    }

    public BindingSymbol Symbol { get; }

    public PropertyKoto Declaration => (PropertyKoto)this.Symbol.Declaration;

    public BoundType? Type => this.Symbol.Type;

    public bool IsStored => this.Declaration.DeclarationKind is PropertyDeclarationKind.Let or PropertyDeclarationKind.Var;

    public BoundAccessor Getter { get; }

    public BoundAccessor Setter { get; }

    public bool IsVerified { get; internal set; }

    // SPEC 11.6, 10.5, 10.5.4 (G812 ruling 174): the functions of its inferred initializer its header left without a body: a literal it
    // typed (Binding.TypedByHeader), with its fixed expectation, and a named function, left whole (Binding.BindNamedFunction); cleared by
    // BindPropertyHeader each pass, bound and cleared by the variable binding with its parts (Binding.BindLeftBodies). The list is kept
    // across passes, cleared, not dropped: one per Property with such a function.
    internal List<(FunctionKoto Function, BoundType? Expected)>? LeftBodies { get; set; }
}

/// <summary>A reusable operation signature, including implicit inputs without synthetic syntax.</summary>
public sealed class BoundAccessor
{
    private BoundType? input;
    private BoundType? result;

    internal BoundAccessor(BoundProperty property, PropertyAccessorKind kind)
    {
        this.Property = property;
        this.Kind = kind;
    }

    public BoundProperty Property { get; }

    public PropertyAccessorKind Kind { get; }

    public PropertyAccessorKoto? Declaration { get; internal set; }

    public bool IsPresent { get; internal set; }

    public bool IsStandard => this.IsPresent && this.Property.IsStored && this.Declaration?.Body is null;

    public ModifierKind Access { get; internal set; }

    public BoundType? Receiver { get; internal set; }

    // SPEC 11.3, 11.4 (O-639 (e) A4-2): a standard accessor's signature is its Property's Type, one fact held once: a `get` results in it
    // and a `set` takes it (and results in Unit), read from the Property wherever its Type is published (its header's or its
    // initializer's, Binding.BindPropertyHeader and the variable binding), never copied, so a header bound while its initializer's Type
    // is not yet formed (a re-entered header) holds no stale signature. A written accessor's are its bound header's (BindAccessorSignature).
    public BoundType? Input
    {
        get => this.IsStandard ? (this.Kind == PropertyAccessorKind.Set ? this.Property.Type : null) : this.input;
        internal set => this.input = value;
    }

    public BoundType? Result
    {
        get => this.IsStandard ? (this.Kind == PropertyAccessorKind.Get ? this.Property.Type : BoundType.Unit) : this.result;
        internal set => this.result = value;
    }

    internal Koto Binder => (Koto?)this.Declaration ?? this.Property.Declaration;

    internal BindingSymbol? SelfSymbol { get; set; }

    internal BindingSymbol? ValueSymbol { get; set; }

    internal BindingSymbol? StorageSymbol { get; set; }

    internal BindingSymbol? SignatureSymbol { get; set; }

    internal FunctionKoto? ExecutionFunction { get; set; }

    // SPEC 11.3, 11.4: whether the Type a use takes differs, both formed, from the Property's (Binding.AccessorTypeMismatch); judged once
    // per pass, null until then.
    internal bool? TypeMismatch { get; set; }
}

/// <summary>The limited implementations of a required Property operation.</summary>
public enum PropertyWitnessKind : byte
{
    AccessorCall,
    StorageCopy,
    StorageBorrow,
    StorageSet,
}

/// <summary>A verified operation mapping. Calls retain the requirement's function boundary.</summary>
public readonly record struct BoundPropertyWitness(
    BoundAccessor Requirement,
    BoundAccessor Implementation,
    PropertyWitnessKind Kind,
    BoundType ReceiverType,
    BoundType? InputType,
    BoundType ResultType,
    BoundType ImplementationType,
    IReadOnlyList<BoundOrigin?> InputOrigins,
    BoundMemberPath? BasePath,
    ConstraintProof ObjectCompatibility = ConstraintProof.Proven)
{
    public BindingSymbol Contract { get; init; } = null!;

    public BoundRequirement Identity => new(this.Requirement.Property.Symbol, this.Contract);

    internal IReadOnlyList<BoundOrigin?> Origins { get; init; } = [];
}

/// <summary>An interned base projection; traversal never acquires an intermediate base.</summary>
public sealed class BoundMemberPath
{
    internal BoundMemberPath(BoundMemberPath? parent, Koto declaration, BoundType type)
    {
        this.Parent = parent;
        this.Declaration = declaration;
        this.Type = type;
    }

    public BoundMemberPath? Parent { get; }

    public Koto Declaration { get; }

    public BoundType Type { get; }
}
