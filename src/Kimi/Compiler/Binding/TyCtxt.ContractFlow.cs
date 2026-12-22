// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns what a call's contract is asked in (SPEC 15.6.4, 15.2.3; PLAN G3008): the numbering of a Type's positions by placeholders, so that an
// answer is one per place, not one per Origin that stands there; the doors to what the declarations say of a contract so numbered (Premises,
// formed by Binding.FormContract) with their memo; and the one question whether a Loan can stand at a hidden position.
// Input: an interned Type and its positions (TyCtxt.Positions); a call's Subst or a callee's Type, the definition that asks and its Semantics
// case. Output: the same Type with a placeholder at each position; the graph, one per callee, numbered Subst, premise scope, case and retention
// state (RetentionKey), so a Loan's Origin is in no key; a proof's answer.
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

    // Stage 1's graphs (Premises), with the lifetime of the retentions beside it (ResetRetentions), and each Subst's numbered one (null: past
    // FlowBound).
    private readonly Dictionary<RetentionKey, ContractFlow> contracts = new();
    private readonly Dictionary<Subst, Subst?> numberedInstances = new(ReferenceEqualityComparer.Instance);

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

    /// <summary>Gets what the declarations say of a call's contract (<see cref="ContractFlow"/>): a direct call's, or a function's own where
    /// it has no Subst. A requirement at a Self that is known is read as the function that its call runs (SPEC 8.15).</summary>
    /// <param name="function">The callee, which the Subst targets.</param>
    /// <param name="subst">The call's Subst; null for none.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <returns>The graph, over the callee's Origins and the placeholders of the Subst's positions.</returns>
    internal ContractFlow Premises(BindingSymbol function, Subst? subst, BindingSymbol? owner, ReadOnlySpan<PairCase> view)
        => this.Premises(function, subst, null, binding.EffectPremises(owner), view);

    /// <summary>Gets what the declarations say of the contract of a callable value (<see cref="ContractFlow"/>): a Closure's, whose call
    /// receiver is input 0; an Item's, its function's; a Function value's or a bounded value's, its signature's, whose own Origins are the
    /// nodes.</summary>
    /// <param name="callee">The callee's Type, with the layer that the call acquires it in.</param>
    /// <param name="signature">The signature that the call names.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <returns>The graph.</returns>
    internal ContractFlow Premises(BoundType callee, BoundType signature, BindingSymbol? owner, ReadOnlySpan<PairCase> view)
    {
        var premises = binding.EffectPremises(owner);
        if (Binding.CallableCore(callee) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } function } item)
        {
            return this.Premises(function, this.SubstOfItem(item), HeldType(item), premises, view);
        }

        if (Closure(callee) is { } closure)
        {
            return this.Positions(closure).Length > FlowBound ? ContractFlow.PastNodes : this.ClosurePremises(this.Numbered(closure), premises, view);
        }

        var bounded = this.BoundedReceiver(callee);
        var key = this.ContractKey(null, signature, null, new(premises, this.CasesOf(callee, signature, view)), bounded: bounded);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            flow = binding.FormContract(
                null, this.InputsInView(bounded is null ? Inputs(signature) : [bounded, .. Inputs(signature)], key.View), binding.InView(signature.Components[1], key.View), null, null, key.View);
            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // A declared callee's graph under its Subst numbered (NumberedInstance), `held` the Type instance that holds an Item. The key's Signature is
    // that instance, which a direct call's lacks.
    private ContractFlow Premises(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
        if (subst is not null && this.RequirementImplementation(callee, subst) is { Kind: RequirementTargetKind.Body } runs)
        {
            (callee, subst) = (runs.Target!, runs.Subst);
        }

        if (!this.NumberedInstance(subst, out var types))
        {
            return ContractFlow.PastNodes;
        }

        var key = this.ContractKey(callee, held, types, new(this.InstanceScope(types, callee.Declaration, premises), types is null ? [] : this.CasesOf(types, cases)));
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            flow = ContractFlow.PastStorage;
            if (this.Instances(callee, types, out var inputs) is { } result)
            {
                var declaration = (FunctionKoto)callee.Declaration;
                this.retentionBounds.Clear();
                var view = this.InstanceView(declaration, declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : this.Declared(callee), types, key.View);
                flow = binding.FormContract(declaration, this.InputsInView(inputs, view), binding.InView(result, view), types, held, view);
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // A numbered Closure's graph: its definition's signature and environment under the context, its call receiver at input 0.
    private ContractFlow ClosurePremises(BoundType closure, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
        var (definition, instance, receiver) = ((FunctionKoto)closure.Symbol!.Declaration!, closure.InstanceContext, this.ClosureReceiverIn(closure));
        var key = this.ContractKey(null, closure, instance, new(this.InstanceScope(instance, definition, premises), this.CasesOf(closure, cases)), closure.Symbol, receiver);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            flow = ContractFlow.PastStorage;
            if (this.SignatureFormed(closure.Symbol!) && binding.ClosureDefinitionSignature(closure) is { } signature)
            {
                this.retentionBounds.Clear();
                var view = this.InstanceView(definition, [.. this.Declared(closure.Symbol!), .. this.DefinitionEnvironment(definition)], instance, key.View);
                BoundType[] inputs = [binding.ClosureReceiver(definition, receiver, closure), .. Inputs(signature)];
                flow = binding.FormContract(definition, this.InputsInView(inputs, view), binding.InView(signature.Components[1], view), instance, HeldType(closure), view);
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // A Subst whose values are numbered one after another, its Types, its Self and its declaring Type, without its Origins: those stay the
    // callee's own. Two values that a premise relates are related by it, not by a number. False past FlowBound.
    private bool NumberedInstance(Subst? subst, out Subst? result)
    {
        result = null;
        if (subst is null || this.numberedInstances.TryGetValue(subst, out result))
        {
            return subst is null || result is not null;
        }

        var (types, next) = (subst.Types.ToArray(), 0);
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = Number(types[i])!;
        }

        var (self, declaring) = (Number(subst.Self), Number(subst.Declaring));
        result = next > FlowBound ? null : this.Intern(subst.Target, self, declaring, types, subst.Lengths, [], []);
        this.numberedInstances.Add(subst, result);
        return result is not null;

        BoundType? Number(BoundType? type)
        {
            var first = next;
            next += this.Positions(type).Length;
            return type is null ? null : this.Numbered(type, first);
        }
    }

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
