// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns what a call's contract is asked in (SPEC 15.6.4, 15.2.3; PLAN G3008): the numbering of a Type's positions by placeholders, so that an
// answer is one per place, not one per Origin that stands there; the doors to what the declarations say of a contract so numbered (Premises,
// formed by Binding.FormContract) with their memo; what a contract hands its body (Handed), each callable with its own graph; and the one
// question whether a Loan can stand at a hidden position.
// Input: an interned Type and its positions (TyCtxt.Positions); a call's Subst or a callee's Type, the definition that asks and its Semantics
// case. Output: the same Type with a placeholder at each position; the graph, one per callee, numbered Subst, premise scope, case and retention
// state (RetentionKey), so a Loan's Origin is in no key; a proof's answer.
// Invariants: Numbered(type, first) has type's positions, in their order; position i has the placeholder `first + i`, one atom per number in
// this compilation, or `static` where type has it, or the hidden part itself. A placeholder is an Origin of the kind Input without a binder:
// no region, not rigid, not at the top, fixed in every body, of no declaration. A Closure's captures are places of its Type like any other
// (Binding.Positions). Its own graph reads them as its definition states them (ClosureEnvironment), in the Origins that its signature names,
// where only the Type arguments of the instance that closed it are numbered.
// A handed callable's graph is asked for by its reader alone, one level at a time (Handed): a requirement's scope hands the requirement itself,
// and an instance that hands a larger one has no last graph, so its reader ends the walk.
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

    // Per declared Type, the callables that its Constraints state, in its own terms (null: one of them does not substitute).
    private readonly Dictionary<BindingSymbol, Binding.HandedCallable[]?> statedCallables = new(ReferenceEqualityComparer.Instance);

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
        => this.RunContract(function, subst, null, binding.EffectPremises(owner), view);

    /// <summary>Gets what the declarations say of the contract of a callable value (<see cref="ContractFlow"/>): a Closure's, whose call
    /// receiver is input 0; an Item's, its function's; a Function value's or a bounded value's, its signature's, whose own Origins are the
    /// nodes.</summary>
    /// <param name="callee">The callee's Type, with the layer that the call acquires it in.</param>
    /// <param name="signature">The signature that the call names.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <returns>The graph.</returns>
    internal ContractFlow Premises(BoundType callee, BoundType signature, BindingSymbol? owner, ReadOnlySpan<PairCase> view)
        => this.ValueContract(callee, signature, binding.EffectPremises(owner), view);

    /// <summary>Gets the callables that a contract hands its body whose own contract is known, each with what its declarations say of it: a
    /// Closure, an Item, and a requirement at a Self that is known, which is read by the Contract's signature with what the conformance owes,
    /// never by the member that runs. The others are groups (<see cref="ContractFlow.StatedUnseen"/>).</summary>
    /// <param name="flow">The contract's graph.</param>
    /// <returns>The calls that its body may make of them; one through which two of its nodes cannot meet is left out.</returns>
    internal ReadOnlySpan<HandedCall> Handed(ContractFlow flow)
    {
        if (flow.Unread is var (callables, view))
        {
            flow.Handed = Array.ConvertAll(callables, callable => this.CallOf(flow, callable, view));
            flow.Unread = null;
        }

        return flow.Handed;
    }

    private HandedCall CallOf(ContractFlow flow, Binding.HandedCallable callable, Binding.RetentionView view)
    {
        var own = callable is { Row: Binding.HandedRow.Conformance, Function: { } member }
            ? this.Contract(member.Target, member, null, view.Premises!, view.Cases) : this.ValueContract(callable.Instance!, callable.Signature, view.Premises!, view.Cases);
        if (own.Origins.IsEmpty)
        {
            return new(own, []);
        }

        var pairs = new List<FlowPair>();
        var inputs = Inputs(callable.Signature);
        for (var (i, first) = (0, inputs.Length - own.Inputs); i < own.Inputs; i++)
        {
            // An Item has no call receiver, which the signature of a bound has at 0 (RecordOf); a Closure's is in the layer of its own body.
            var there = i > 0 || callable.Instance is not { } value || Closure(value) is null ? inputs[i + first]
                : own.Type(0) is { Kind: BoundTypeKind.Semantics } layer ? this.Reference(layer.Semantics, value) : value;
            binding.Pair(there, own.Type(i), OriginVariance.Covariant, pairs);
        }

        binding.Pair(callable.Signature.Components[1], own.Type(ContractFlow.Result), OriginVariance.Contravariant, pairs);
        var places = new List<HandedPlace>();
        foreach (var (left, right, variance) in pairs)
        {
            if (!Binding.NamesPerCall(left, callable.Binder) && flow.Node(left) is >= 0 and var node && own.Node(right) is >= 0 and var at)
            {
                places.Add(new((short)node, (short)at, variance != OriginVariance.Contravariant, variance != OriginVariance.Covariant));
            }
        }

        return new(own, [.. places]);
    }

    // The graph of a callable value under the premises its Types are read in (Premises, RecordOf's rule for one that is handed over).
    private ContractFlow ValueContract(BoundType callee, BoundType signature, BindingScope premises, ReadOnlySpan<PairCase> view)
    {
        if (Binding.CallableCore(callee) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } function } item)
        {
            return this.RunContract(function, this.SubstOfItem(item), HeldType(item), premises, view);
        }

        if (Closure(callee) is { } closure)
        {
            return this.Positions(closure).Length > FlowBound ? ContractFlow.PastNodes : this.ClosurePremises(this.Numbered(closure), premises, view);
        }

        var bounded = this.BoundedReceiver(callee);
        var key = this.ContractKey(null, signature, null, new(premises, this.CasesOf(callee, signature, view)), bounded: bounded);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            var inputs = this.InputsInView(bounded is null ? Inputs(signature) : [bounded, .. Inputs(signature)], key.View);
            var result = binding.InView(signature.Components[1], key.View);
            this.retentionBounds.Clear();
            this.retentionSubjects.Clear();
            flow = binding.FormContract(null, inputs, result, null, null, this.HandedBy(inputs, result, null, this.Unseen(inputs, result, signature.Binder), key.View), key.View);
            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The graph of the function that a call runs: the witness of a requirement at a Self that is known (SPEC 8.15).
    private ContractFlow RunContract(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases)
        => subst is not null && this.RequirementImplementation(callee, subst) is { Kind: RequirementTargetKind.Body } runs
            ? this.Contract(runs.Target!, runs.Subst, held, premises, cases) : this.Contract(callee, subst, held, premises, cases);

    // A declared callee's graph under its Subst numbered (NumberedInstance), `held` the Type instance that holds an Item. The key's Signature is
    // that instance, which a direct call's lacks. What a requirement at an abstract Self runs, its call does not see: it hands its body what
    // its Types show, and is itself a group; every other callee, a virtual and an open key's among them, is read as its declaration.
    private ContractFlow Contract(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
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
                var (declaration, erased) = ((FunctionKoto)callee.Declaration, this.ErasedCallee(callee, types) is { Relates: true });
                this.retentionBounds.Clear();
                this.retentionSubjects.Clear();
                var stated = erased || binding.HandedSignatures(declaration, this.Declared(callee), this.retentionBounds, this.retentionSubjects, Binding.KeptCases(declaration, types, key.View.Cases));
                var view = this.InstanceView(declaration, declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : this.Declared(callee), types, key.View);
                if (stated && this.HandedInstances(types, view))
                {
                    (inputs, result) = (this.InputsInView(inputs, view), binding.InView(result, view));
                    var handed = this.HandedBy(inputs, result, types?.Declaring, erased ? this.Unseen(inputs, result, Binding.OriginBinder(declaration)) : null, view);
                    flow = binding.FormContract(declaration, inputs, result, types, held, handed, view);
                }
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
            if (this.SignatureFormed(closure.Symbol!) && binding.ClosureDefinitionSignature(closure) is { } signature &&
                this.ClosureEnvironment(closure) is { } environment &&
                binding.HandedSignatures(definition, this.Declared(closure.Symbol!), this.retentionBounds, this.retentionSubjects, Binding.KeptCases(definition, instance, key.View.Cases)))
            {
                var view = this.InstanceView(definition, [.. this.Declared(closure.Symbol!), .. this.DefinitionEnvironment(definition)], instance, key.View);
                if (this.HandedInstances(instance, view))
                {
                    var (inputs, result) = (this.InputsInView([binding.ClosureReceiver(definition, receiver, environment), .. Inputs(signature)], view), binding.InView(signature.Components[1], view));
                    flow = binding.FormContract(definition, inputs, result, instance, HeldType(closure), this.HandedBy(inputs, result, null, null, view), view);
                }
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The list of what a contract hands its body, each with the reading that its row takes: what Binding.HandedSignatures found, instantiated
    // (retentionBounds), the Function parts of the instance's Types (InstanceParts), what the declared Types among them state of their own
    // arguments (AddStated), and the callee itself where its call does not see what runs (Unseen).
    private Binding.HandedCallable[] HandedBy(ReadOnlySpan<BoundType> inputs, BoundType result, BoundType? declaring, Binding.HandedCallable? callee, Binding.RetentionView view)
    {
        var handed = this.retentionBounds;
        BoundType[] types = [.. inputs, result, .. declaring is null ? [] : (BoundType[])[declaring], .. handed.ConvertAll(static x => x.Signature)];
        this.InstanceParts(inputs, result, declaring, view.Cases);
        var bounded = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        Array.ForEach(types, type => this.AddBounded(type, bounded));
        foreach (var part in bounded)
        {
            this.AddStated(part, view);
        }

        if (callee is { } itself)
        {
            handed.Add(itself);
        }

        return [.. handed.ConvertAll(x => x with { Row = this.RowOf(x) })];
    }

    // The callee of a contract as one that it hands its body: its whole signature, whose per-call Origins `binder` binds.
    private Binding.HandedCallable Unseen(BoundType[] inputs, BoundType result, Koto? binder)
        => new(null, this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.Length == 0 ? BoundType.Unit : this.Tuple(inputs), result]), binder, null, null, null);

    // The declared Types that a Type holds at any depth (HandedCallables), in the environments of the Closures it holds too, each once.
    private void AddBounded(BoundType type, HashSet<BoundType> bounded)
    {
        this.HandedFunctions(type, [], []);
        bounded.UnionWith(this.handedCallables[type].Bounded);
        foreach (var closure in this.handedHeld)
        {
            var environment = this.ClosureEnvironment(closure);
            for (var i = 0; environment is not null && i < environment.Components.Count; i++)
            {
                bounded.UnionWith(this.handedCallables[environment.Components[i]].Bounded);
            }
        }
    }

    // SPEC 15.6.4 (rule R, the law of a Type): what a declared Type's own Constraints state of its arguments, a body that is given a value of it
    // may do through the Type's members and its destruction: its Callable bounds and its Contract facts' requirements at those arguments.
    private void AddStated(BoundType type, Binding.RetentionView view)
    {
        if (this.Positions(type).IsEmpty)
        {
            return;
        }

        if (!this.statedCallables.TryGetValue(type.Symbol!, out var stated))
        {
            var found = new List<Binding.HandedCallable>();
            stated = binding.HandedSignatures(type.Symbol!.Declaration, [], found, [], []) ? [.. found] : null;
            this.statedCallables.Add(type.Symbol!, stated);
        }

        var instance = this.Intern(type.Symbol!, null, null, (BoundType[])type.Components, type.LengthArguments, type.OriginArguments.ToArray(), []);
        foreach (var callable in stated ?? [])
        {
            if (this.HandedInstance(callable, instance, view) is not { } handed)
            {
                stated = null;
                break;
            }

            handed = handed with { Declared = null };
            if (!this.retentionBounds.Exists(x => x with { Declared = null } == handed))
            {
                this.retentionBounds.Add(handed);
            }
        }

        if (stated is null)
        {
            this.retentionSubjects.Add((type, view.Cases));
        }
    }

    // A Subst whose values are numbered one after another, its Types, its Self and its declaring Type, without its Origins: those stay the
    // callee's own. Two values that a premise relates are related by it, not by a number. The Type instance that holds a nested definition stays,
    // as a Closure's does (NumberContext): it is of the frames around the definition, whose regions relate its Origins. False past FlowBound.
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

        var (self, declaring) = (Number(subst.Self), this.EnclosingDeclaration(subst.Target) is null ? Number(subst.Declaring) : subst.Declaring);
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
    // the Origin arguments, then the components. A Closure's Origin arguments are what its signature names, no places of the value.
    private BoundType Number(BoundType type, int first)
    {
        var count = this.Positions(type).Length;
        if (count == 0)
        {
            return type;
        }

        var closure = type.Kind == BoundTypeKind.Closure;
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

        var origins = (BoundOrigin[])[.. type.OriginArguments];
        for (var i = 0; i < origins.Length && !closure; i++)
        {
            origins[i] = this.Place(origins[i], next++);
        }

        // An abstract part's components are its subject and its Contract reference, no parts of its value: they hold no position.
        var components = (BoundType[])[.. type.Components];
        for (var i = 0; i < components.Length && !hidden; i++)
        {
            components[i] = this.Number(components[i], next);
            next += this.Positions(components[i]).Length;
        }

        return this.Rebuild(closure ? this.NumberContext(type, first, count) : type, components, origin, origins);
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
