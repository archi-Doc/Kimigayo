// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Owns the numbering of a Type's positions by placeholders and the one question whether a Loan can stand at a hidden position (SPEC 15.6.4,
// 15.2.3; PLAN G3008): what a call's contract is asked in, so that its answer is one per place, not one per Origin that stands there.
// Input: an interned Type and its positions (TyCtxt.Positions). Output: the same Type with a placeholder at each position; a proof's answer.
// Invariants: Numbered(type, first) has type's positions, in their order; position i has the placeholder `first + i`, one atom per number in
// this compilation, or `static` where type has it, or the hidden part itself. A placeholder is an Origin of the kind Input without a binder:
// no region, not rigid, not at the top, fixed in every body, of no declaration. A Closure keeps its definition's Origins, which its positions
// are read from (Binding.Positions): only the Type arguments of the instance that closed it are numbered.
// Must not: decide a relation, or give a placeholder to a reader that relates the Origins of a body: a row or a record never names one.
internal sealed partial class TyCtxt
{
    /// <summary>The most positions a contract's graph is asked over: its rows grow with the square. A Type past it is not numbered.</summary>
    internal const int FlowBound = 1024;

    private readonly Dictionary<(BoundType Type, int First), BoundType> numbered = new();
    private readonly List<BoundOrigin> placeholders = new();

    /// <summary>Gets a Type with a placeholder at each of its positions: the same shape, whose positions are told apart by their Origins.</summary>
    /// <param name="type">A Type after Bind.</param>
    /// <param name="first">The number of its first position.</param>
    /// <returns>The numbered Type; the Type itself where it has no position, or one past <see cref="FlowBound"/>.</returns>
    internal BoundType Numbered(BoundType type, int first = 0)
    {
        var count = this.Positions(type).Length;
        if (count == 0 || first + count > FlowBound)
        {
            return type;
        }

        if (!this.numbered.TryGetValue((type, first), out var result))
        {
            result = this.Number(type, first);
            this.numbered.Add((type, first), result);
        }

        return result;
    }

    /// <summary>Gets whether a Loan that ends can stand at a hidden position (SPEC 15.2.3, 15.3.4): not where the abstract part is proven Owned
    /// under the premises of the definition that asks, which a block of it may state and the declared Type does not.</summary>
    /// <param name="hidden">The abstract part.</param>
    /// <param name="definition">The definition whose body asks; null for a module's top-level statements.</param>
    /// <returns>Whether one can.</returns>
    internal bool Carries(BoundType hidden, BindingSymbol? definition)
        => binding.ProveOwned(hidden, binding.EffectPremises(definition), Binding.QuerySite.AfterPass) != ConstraintProof.Proven;

    // The Type part by part, in the order its positions are in (Binding.Positions): a layer's own Origin or an abstract part's hidden position,
    // the Origin arguments, then the components.
    private BoundType Number(BoundType type, int first)
    {
        var count = this.Positions(type).Length;
        if (count == 0)
        {
            return type;
        }

        if (type.Kind == BoundTypeKind.Closure)
        {
            return this.NumberContext(type, first, count);
        }

        var hidden = type.IsAbstract && !type.IsPairLayer;
        if (hidden && type.OriginArguments.Count == 0)
        {
            return type;
        }

        var (origin, next) = (type.Origin, hidden ? first + 1 : first);
        if (!hidden && Binding.HasOwnPosition(type))
        {
            origin = this.Place(binding.OuterOrigin(type), next++);
        }

        var origins = new BoundOrigin[type.OriginArguments.Count];
        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] = this.Place(type.OriginArguments[i], next++);
        }

        // An abstract part's components are its subject and its Contract reference, no parts of its value: they hold no position.
        var components = (BoundType[])[.. type.Components];
        for (var i = 0; i < components.Length && !hidden; i++)
        {
            components[i] = this.Number(components[i], next);
            next += this.Positions(components[i]).Length;
        }

        return this.Rebuild(type, components, origin, origins);
    }

    // A Closure under the numbered Type arguments of the function's instance that closed it, which its captures' Types name. Its numbers are of
    // the Closure's own range, so an instance with more positions than its captures have, which would leave it, is not numbered; nor is a Type's
    // instance (HeldType), which no capture names.
    private BoundType NumberContext(BoundType closure, int first, int count)
    {
        if (closure.InstanceContext is not { } context || HeldType(closure) is not null)
        {
            return closure;
        }

        var (types, next) = (context.Types.ToArray(), first);
        for (var i = 0; i < types.Length && next <= first + count; i++)
        {
            if (types[i] is { } type)
            {
                types[i] = this.Number(type, next);
                next += this.Positions(type).Length;
            }
        }

        return next == first || next > first + count ? closure
            : binding.WithContext(closure, this.Intern(context.Target, context.Self, context.Declaring, types, context.Lengths, context.Origins, context.Inputs));
    }

    private BoundOrigin Place(BoundOrigin? origin, int number) => origin is { Kind: OriginKind.Static } ? origin : this.Placeholder(number);

    // The atom of a number: one per compilation, so two Types numbered alike are one Type.
    private BoundOrigin Placeholder(int number)
    {
        while (this.placeholders.Count <= number)
        {
            this.placeholders.Add(new(OriginKind.Input, slot: this.placeholders.Count, name: $"#{this.placeholders.Count}"));
        }

        return this.placeholders[number];
    }
}
