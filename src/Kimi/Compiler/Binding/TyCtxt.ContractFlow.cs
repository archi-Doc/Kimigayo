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
// Invariants: Numbered(type, first) has type's positions, in their order; position i has, at each place where it stands, the placeholder `first + i`,
// one atom per number in this compilation, or `static` where type has it, or the hidden part itself. A placeholder is an Origin of the kind Input
// without a binder: no region, not rigid, not at the top, fixed in every body, of no declaration. A Closure's captures are places of its Type like any
// other (Binding.Positions). Its own graph reads them as its definition states them (ClosureEnvironment), in the Origins that its signature names,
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
    private readonly Dictionary<BoundType, List<(int[] At, BoundType Part)>> numberedParts = new(ReferenceEqualityComparer.Instance); // One Numbered's, by the numbers there.
    private readonly List<FlowPair> contractPairs = new(); // Meet's scratch.

    // Stage 1's graphs (Premises), with the lifetime of the retentions beside it (ResetRetentions), and each Subst's numbered one (null: past
    // FlowBound).
    private readonly Dictionary<RetentionKey, ContractFlow> contracts = new();
    private readonly Dictionary<Subst, Subst?> numberedInstances = new(ReferenceEqualityComparer.Instance);

    // Per declared Type's scope, and per conformance path's, the callables that its Constraints state, in the Type's own terms (null: one of them does not substitute).
    private readonly Dictionary<BindingScope, Binding.HandedCallable[]?> statedCallables = new(ReferenceEqualityComparer.Instance);

    // What stands for an own parameter in each further instance of its requirement (Renamed).
    private readonly Dictionary<(BindingSymbol Slot, Subst Member), BoundType> renamed = new();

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
            this.numberedParts.Clear();
            result = this.Number(type, Enumerable.Range(first, count).ToArray());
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
        if (flow.Unread is var (callables, unseen, view))
        {
            var handed = new HandedCall[callables.Length]; // No lambda: it would cost every later question.
            for (var i = 0; i < handed.Length; i++)
            {
                handed[i] = this.CallOf(flow, callables[i].Callable, callables[i].Places, view);
            }

            (flow.Handed, flow.Unread) = (handed, null);
            foreach (var (callable, places) in unseen)
            {
                foreach (var origin in places.Chosen)
                {
                    var (known, above, into) = this.ChosenAt(flow, callable, places.Own, origin, view);
                    if (known)
                    {
                        flow.AddUnseen(places.Nodes, above, into);
                    }
                    else
                    {
                        flow.AddUnseen(places.Nodes);
                    }
                }
            }
        }

        return flow.Handed;
    }

    /// <summary>Gets the Origins at each same place of two Types side by side (<see cref="Binding.Pair"/>).</summary>
    /// <param name="left">The one Type.</param>
    /// <param name="right">The other.</param>
    /// <param name="variance">The variance of the place that both stand at.</param>
    /// <param name="pairs">What receives them, emptied first.</param>
    internal void Pair(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        pairs.Clear();
        binding.Pair(left, right, variance, pairs);
    }

    /// <summary>Adds where a Type of one who calls a contract meets the contract's: an operand's its input's, the destination's its result's.</summary>
    /// <param name="type">The caller's Type.</param>
    /// <param name="own">The contract's.</param>
    /// <param name="variance">Covariant for what the call is given, contravariant for what it gives.</param>
    /// <param name="contract">The contract's graph.</param>
    /// <param name="node">The caller's node of an Origin, or -1.</param>
    /// <param name="places">What receives the places.</param>
    internal void Meet(BoundType type, BoundType own, OriginVariance variance, ContractFlow contract, Func<BoundOrigin, short> node, List<HandedPlace> places)
    {
        this.Pair(type, own, variance, this.contractPairs);
        foreach (var (left, right, at) in this.contractPairs)
        {
            if (node(left) is >= 0 and var from && contract.Node(right) is >= 0 and var to)
            {
                places.Add(new(from, (short)to, at != OriginVariance.Contravariant, at != OriginVariance.Covariant));
            }
        }

        this.contractPairs.Clear(); // No scratch holds an Origin of another layer (KimiLibraryShapeTest).
    }

    /// <summary>Gets the Origin at a position of a Type, an abstract part's owned atom among them (<see cref="Binding.PlaceOrigin(in OriginPlace)"/>).</summary>
    /// <param name="place">The position.</param>
    /// <returns>The Origin, or null where the Type names none.</returns>
    internal BoundOrigin? PlaceOrigin(in OriginPlace place) => binding.PlaceOrigin(place);

    /// <summary>Gets each Origin that a Type names at any depth.</summary>
    /// <param name="type">The Type; null for none.</param>
    /// <returns>The Origins, each once, a meet and its operands among them.</returns>
    internal ReadOnlySpan<BoundOrigin> NamedOrigins(BoundType? type) => binding.NamedOrigins(type);

    /// <summary>Adds the meets at which a Type and what it holds store a part (<see cref="Binding.AddStoredMeets"/>).</summary>
    /// <param name="type">The Type.</param>
    /// <param name="node">The node of an Origin, or -1.</param>
    /// <param name="meets">What receives them.</param>
    internal void StoredMeets(BoundType type, Func<BoundOrigin, short> node, List<StoredMeet> meets) => binding.AddStoredMeets(type, node, meets);

    /// <summary>Gets where an Origin that a contract's body names stands in the contract: at its own node, or, for an abstract part of the
    /// definition, at each place of what the contract's instance has there.</summary>
    /// <param name="flow">The contract's graph.</param>
    /// <param name="origin">The Origin, as the body names it.</param>
    /// <returns>The nodes; none where the contract does not show it.</returns>
    internal List<short> NodesOf(ContractFlow flow, BoundOrigin origin)
    {
        var nodes = new List<short>();
        if (flow.Node(origin) is >= 0 and var own)
        {
            nodes.Add((short)own);
        }
        else if (origin.OwnedType is { } hidden && flow.Instance is { } instance && this.Apply(hidden, instance).Type is { } part)
        {
            foreach (ref readonly var place in this.Positions(part))
            {
                if (binding.PlaceOrigin(place) is { } atom && flow.Node(atom) is >= 0 and var node)
                {
                    nodes.Add((short)node);
                }
            }
        }

        return nodes;
    }

    /// <summary>Gets what the nodes of a call's contract stand for at the call (<see cref="OriginBehind"/>): the Closure whose positions its
    /// placeholders count, or the Subst whose values they count, which maps the callee's own Origins too.</summary>
    /// <param name="function">The callee; null for a value.</param>
    /// <param name="subst">The call's Subst.</param>
    /// <param name="value">The Type of a callee that is a value, else null.</param>
    /// <param name="cases">The Semantics case that the call is read in.</param>
    /// <returns>Both, as the graph of the function that runs was asked for.</returns>
    internal (BoundType? Closure, Subst? Subst) BehindContract(BindingSymbol? function, Subst? subst, BoundType? value, ReadOnlySpan<PairCase> cases)
    {
        if (value is not null && Binding.CallableCore(value) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } itself } item)
        {
            (function, subst) = (itself, this.SubstOfItem(item));
        }
        else if (value is not null && Closure(value) is { } closure)
        {
            return (closure, null);
        }

        subst = subst is null ? null : this.HeldCase(subst, cases);
        if (function is not null && subst is not null && this.RequirementImplementation(function, subst) is { Kind: RequirementTargetKind.Body } runs)
        {
            subst = runs.Subst;
        }

        return (null, subst);
    }

    /// <summary>Gets the Origin of the calling body that a node of a contract stands for.</summary>
    /// <param name="origin">The node's Origin, no meet.</param>
    /// <param name="behind">What the call gives the contract (<see cref="BehindContract"/>).</param>
    /// <returns>The Origin; null for a hidden part.</returns>
    internal BoundOrigin? OriginBehind(BoundOrigin origin, in (BoundType? Closure, Subst? Subst) behind)
    {
        if (origin.OwnedType is not null)
        {
            return null;
        }

        if (!this.Numbers(origin))
        {
            return behind.Subst is { } subst ? binding.InstanceOrigin(origin, subst) : origin;
        }

        var number = origin.Slot;
        for (var i = 0; i < (behind.Subst is { } count ? count.Types.Length + 2 : 1); i++)
        {
            var places = this.Positions(behind.Subst is { } given ? this.NumberedValue(given, i) : behind.Closure);
            if (number < places.Length)
            {
                return places[number].Origin;
            }

            number -= places.Length;
        }

        throw new InvalidOperationException($"No value of the call has the position {origin.Slot} (InternalInvariant).");
    }

    /// <summary>Whether an Origin is the number of an instance's position (NumberedInstance).</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns><see langword="true"/> for one that stands for whatever a call has there.</returns>
    internal bool Numbers(BoundOrigin origin) => (uint)origin.Slot < (uint)this.placeholders.Count && ReferenceEquals(this.placeholders[origin.Slot], origin);

    private HandedCall CallOf(ContractFlow flow, Binding.HandedCallable callable, CallableFlow shown, Binding.RetentionView view)
    {
        var own = callable is { Row: Binding.HandedRow.Conformance, Function: { } member }
            ? this.Contract(member.Target, this.HeldCase(member, view.Cases), null, view.Premises!, view.Cases) : this.ValueContract(callable.Instance!, callable.Signature, view.Premises!, view.Cases);
        if (own.Origins.IsEmpty)
        {
            return new(own, [], []);
        }

        var places = new List<HandedPlace>();
        var chosen = new List<BoundOrigin>(); // By number after the contract's nodes.
        var inputs = Inputs(callable.Signature);
        for (var (i, first) = (0, inputs.Length - own.Inputs); i < own.Inputs; i++)
        {
            // An Item has no call receiver, which the signature of a bound has at 0 (RecordOf); a Closure's is in the layer of its own body.
            var there = i > 0 || callable.Instance is not { } value || Closure(value) is null ? inputs[i + first]
                : own.Type(0) is { Kind: BoundTypeKind.Semantics } layer ? this.Reference(layer.Semantics, value) : value;
            this.Meet(there, own.Type(i), OriginVariance.Covariant, own, Stated, places);
        }

        this.Meet(callable.Signature.Components[1], own.Type(ContractFlow.Result), OriginVariance.Contravariant, own, Stated, places);
        if (callable.Member is { Types.Length: > 0 } requirement && own.Instance is { } its)
        {
            // What a Constraint of a parameter of its own brings to its Self or to an argument of its Contract, no input shows (CallableNodes).
            this.Meet(requirement.Self!, its.Self!, OriginVariance.Invariant, own, Shown, places);
            for (var i = 0; i < (requirement.Declaring?.Components.Count ?? 0); i++)
            {
                this.Meet(requirement.Declaring!.Components[i], its.Declaring!.Components[i], OriginVariance.Invariant, own, Shown, places);
            }
        }

        this.TakeChosen(flow, callable, shown.Own, chosen, places, view);
        return new(own, [.. places], []);

        short Shown(BoundOrigin origin) => (short)(flow.Node(origin) is var node && Array.Exists(shown.Nodes, x => x == node) ? node : -1);

        short Stated(BoundOrigin origin)
        {
            if (!Binding.NamesPerCall(origin, callable.Binder))
            {
                return (short)flow.Node(origin);
            }

            chosen.Add(origin);
            return (short)(flow.Origins.Length + chosen.Count - 1);
        }
    }

    // SPEC 15.6.4, 15.3.7: the places at Origins that the asked signature chooses per call, numbered after the contract's nodes: what is left there comes to
    // each node that the body may choose (ChosenAt), and what is given there leads on by the signature's own premises alone, which the contract has.
    private void TakeChosen(ContractFlow flow, in Binding.HandedCallable callable, OwnParameters? own, List<BoundOrigin> chosen, List<HandedPlace> places, Binding.RetentionView view)
    {
        var count = flow.Origins.Length;
        var gives = places.Exists(x => x.Given && x.Node < count);
        for (var i = places.Count - 1; i >= 0; i--)
        {
            var place = places[i];
            if (place.Node >= count)
            {
                places.RemoveAt(i);
                foreach (var into in gives && place.Taken ? this.ChosenAt(flow, callable, own, chosen[place.Node - count], view).Into : [])
                {
                    places.Add(new(into, place.Own, Given: false, Taken: true));
                }
            }
        }
    }

    // SPEC 15.6.4, 15.3.7: what a callable leaves at an Origin that its signature chooses per call. Its contract was compared with the signature for every
    // choice, so a Loan comes there only from what outlives the meet of all that the signature has above it (Above, the contract's nodes; with none, nothing
    // does), and goes on to each node that the body may choose there, one that all of these outlive (Into: the first ones, which stand for all, since the rows
    // are closed). A requirement's signature has its own clauses, whose relations the contract has too; what its evidence owes the contract has not, so that
    // is not asked here. The contract that the callable is itself has a node for the Origin. What is above is not Known where a hidden part stands there that
    // names an Origin which the signature chooses, for the contract has no node for it, and what it stores may be what the contract relates (PLAN G3332 ends
    // this): a callable that no one sees then takes at each node of its group what leads there, and a known one leaves at Into, by those above that have a
    // node. A signature that chooses more Origins than a graph has nodes (FlowBound) has none, while the contract is whole without them: with none given
    // above, every node may be chosen and has every Loan.
    private (bool Known, short[] Above, short[] Into) ChosenAt(ContractFlow flow, in Binding.HandedCallable callable, OwnParameters? parameters, BoundOrigin origin, Binding.RetentionView view)
    {
        var signature = callable.Signature;
        var itself = flow.Node(origin) >= 0 && (callable.Member is not { } member || (ReferenceEquals(member.Target, flow.Callee) && ReferenceEquals(member.Self, flow.Instance?.Self) && ReferenceEquals(member.Declaring, flow.Instance?.Declaring)));
        var asked = itself ? flow : this.ValueContract(signature, signature, view.Premises!, view.Cases, callable.Function);
        var (at, above, over) = (asked.Node(origin), new List<short>(), new List<short[]>()); // Over: the names of each Origin above, of which one is proof enough.
        var whole = at >= 0 && asked.State == FlowState.Whole;
        for (var x = 0; whole && x < asked.Origins.Length; x++)
        {
            var own = Binding.NamesPerCall(asked.Origins[x], callable.Binder) || Binding.NamesPerCall(asked.Origins[x], signature.Binder);
            if (!own && asked.Proven(x, at))
            {
                over.Add([.. (parameters?.Of(asked.Origins[x]) ?? [asked.Origins[x]]).Select(y => (short)flow.Node(y))]);
                above.AddRange(over[^1]);
            }
        }

        var known = above.RemoveAll(static x => x < 0) == 0;
        if (whole && known && (itself || above.Count == 0))
        {
            return (known, [.. above], above.Count == 0 ? [] : [(short)at]);
        }

        var open = Enumerable.Range(0, flow.Origins.Length).Where(x => over.TrueForAll(names => Array.TrueForAll(names, static y => y < 0) || Array.Exists(names, y => y >= 0 && flow.Proven(y, x)))).ToArray();
        return (known, [.. above], [.. open.Where(x => !Array.Exists(open, y => y != x && flow.Proven(y, x) && (y < x || !flow.Proven(x, y)))).Select(static x => (short)x)]);
    }

    // The graph of a callable value under the premises its Types are read in (Premises, RecordOf's rule for one that is handed over); `member`: the
    // requirement that a signature is of, whose clauses it has, null for a value's.
    private ContractFlow ValueContract(BoundType callee, BoundType signature, BindingScope premises, ReadOnlySpan<PairCase> view, Subst? member = null)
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
        var key = this.ContractKey(null, signature, member, new(premises, this.CasesOf(callee, signature, view)), bounded: bounded);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            var inputs = this.InputsInView(bounded is null ? Inputs(signature) : [bounded, .. Inputs(signature)], key.View);
            var result = binding.InView(signature.Components[1], key.View);
            this.retentionBounds.Clear();
            this.retentionSubjects.Clear();
            flow = binding.FormContract(null, inputs, result, member, null, this.HandedBy(inputs, result, null, this.Unseen(inputs, result, signature.Binder, bounded is null ? signature : null), key.View), key.View);
            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The graph of the function that a call runs in a view: the witness of a requirement at a Self that is known (SPEC 8.15).
    private ContractFlow RunContract(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
        subst = subst is null ? null : this.HeldCase(subst, cases);
        return subst is not null && this.RequirementImplementation(callee, subst) is { Kind: RequirementTargetKind.Body } runs
            ? this.Contract(runs.Target!, runs.Subst, held, premises, cases) : this.Contract(callee, subst, held, premises, cases);
    }

    // A declared callee's graph under its Subst numbered (NumberedInstance), `held` the Type instance that holds an Item. The key's Signature is
    // that instance, which a direct call's lacks. What a requirement at an abstract Self runs, its call does not see: it hands its body what
    // its Types show and what its own Constraints state, which alone relate its own Type parameters to the rest, and is itself a group; every
    // other callee, a virtual and an open key's among them, is read as its declaration.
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
                var declaration = (FunctionKoto)callee.Declaration;
                var erased = this.ErasedCallee(callee, types) is { } unseen && (unseen.Relates || declaration.IsVirtual || declaration.IsOverride);
                this.retentionBounds.Clear();
                this.retentionSubjects.Clear();
                var stated = erased || binding.HandedSignatures(declaration, this.Declared(callee), this.retentionBounds, this.retentionSubjects, Binding.KeptCases(declaration, types, key.View.Cases));
                var view = this.InstanceView(declaration, declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : this.Declared(callee), types, key.View);
                if (stated && this.HandedInstances(types, view))
                {
                    (inputs, result) = (this.InputsInView(inputs, view), binding.InView(result, view));
                    if (declaration.IsRequirement && types is { Self.HasAbstractPart: false, Declaring: not null })
                    {
                        this.AddRunning(types, view);
                    }

                    var own = erased ? this.StatedIn(declaration, binding.ConstraintScope(declaration), types, view) : null; // Null: its own Type parameters are of its group.
                    own?.ForEach(this.AddBound);
                    var itself = this.Unseen(inputs, result, Binding.OriginBinder(declaration), value: null);
                    if (own is not null && types is { Types.Length: > 0 } && this.Reformed(itself, this.Quantified(callee, types.Self, types.Declaring), view, out var formed))
                    {
                        itself = formed; // What the call gives for its own parameters, its body does not see.
                    }

                    var handed = this.HandedBy(inputs, result, types?.Declaring, erased ? itself : null, view);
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
    // arguments (AddStated), and the callee itself where its call does not see what runs (Unseen): then what the list begins with, its own
    // Constraints, is read by the signatures they state, since its body alone sees what the call gives for them.
    private Binding.HandedCallable[] HandedBy(ReadOnlySpan<BoundType> inputs, BoundType result, BoundType? declaring, Binding.HandedCallable? callee, Binding.RetentionView view)
    {
        var handed = this.retentionBounds;
        var unseen = callee is null ? 0 : handed.Count;
        BoundType[] types = [.. inputs, result, .. declaring is null ? [] : (BoundType[])[declaring], .. handed.ConvertAll(static x => x.Signature)];
        this.InstanceParts(inputs, result, declaring, view.Cases);
        var bounded = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        Array.ForEach(types, type => this.AddBounded(type, bounded));
        foreach (var part in bounded)
        {
            this.AddStated(part, binding.ConstraintScope(part.Symbol!.Declaration), view);
        }

        if (callee is { } itself)
        {
            handed.Add(itself);
        }

        return [.. handed.Select((x, i) => i < unseen ? x : x with { Row = this.RowOf(x) })];
    }

    // The callee of a contract as one that it hands its body: its whole signature, whose per-call Origins `binder` binds; `value`: the Function Type that the
    // call shows for it, null for a requirement and for a value of an abstract Type.
    private Binding.HandedCallable Unseen(BoundType[] inputs, BoundType result, Koto? binder, BoundType? value)
        => new(null, this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.Length == 0 ? BoundType.Unit : this.Tuple(inputs), result]), binder, value, null, null);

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
    // may do through the Type's members and its destruction: its Callable bounds and its Contract facts' requirements at those arguments. `scope`: the
    // Type's own, or that of a path of its conformance.
    private void AddStated(BoundType type, BindingScope scope, Binding.RetentionView view)
    {
        if (!this.Positions(type).IsEmpty)
        {
            this.StatedIn(type, scope, view)?.ForEach(this.AddBound);
        }
    }

    private void AddBound(Binding.HandedCallable handed)
    {
        if (!this.retentionBounds.Exists(x => x with { Declared = null } == handed))
        {
            this.retentionBounds.Add(handed);
        }
    }

    // What `scope` states, at the arguments that the Type has; null where one of them does not substitute: then the Type is a subject.
    private List<Binding.HandedCallable>? StatedIn(BoundType type, BindingScope scope, Binding.RetentionView view)
    {
        var instance = this.Intern(type.Symbol!, null, null, (BoundType[])type.Components, type.LengthArguments, type.OriginArguments.ToArray(), []);
        var stated = this.StatedIn(type.Symbol!.Declaration, scope, instance, view);
        if (stated is null)
        {
            this.retentionSubjects.Add((type, view.Cases));
        }

        return stated;
    }

    // What `scope` states of the arguments that `instance` gives a declaration; null where one of them does not substitute.
    private List<Binding.HandedCallable>? StatedIn(Koto declaration, BindingScope scope, Subst? instance, Binding.RetentionView view)
    {
        var handed = this.Stated(declaration, scope) is { } stated ? Array.ConvertAll(stated, x => this.HandedInstance(x, instance, view)) : [null];
        return Array.Exists(handed, static x => x is null) ? null : [.. handed.Select(static x => x!.Value with { Declared = null })];
    }

    // SPEC 15.6.4, 8.15.1: what a requirement's own Constraints say of its own Type parameters, the only thing that its body knows of them: the callables that they
    // supply, and their names (Binding.OwnNames). A supplied requirement with parameters of its own is read in the same way, each instance once for each side that
    // calls it, over parameters of its own (Renamed), or over those of the nearest one on the way to it: a visitor's `accept` supplies its `visit`, which
    // supplies `accept` again, and reading the later as the earlier only makes more Types one. Null where one does not substitute, the names are not decided, or past
    // FlowBound, for a Contract may ask for a larger instance of itself at each step: then the graph is Deep (HandedSubjects).
    internal OwnParameters? OwnParametersOf(Subst requirement, Binding.RetentionView around)
    {
        var (members, callables) = (new List<(Subst Member, bool Called, int From)> { (requirement, false, -1) }, new List<(Binding.HandedCallable Callable, bool Called)>());
        var (premises, whole) = (new List<BoundConstraint>(), true);
        for (var i = 0; whole && i < members.Count; i++)
        {
            var (member, called, _) = members[i];
            var supplied = binding.AddOwnPremises(member, around.Premises!, premises) ? this.StatedIn(member.Target.Declaration, binding.ConstraintScope(member.Target.Declaration), member, around) : null;
            whole = supplied is not null && i < FlowBound;
            foreach (var entry in supplied ?? [])
            {
                var callable = entry;
                if (entry.Member is { Types.Length: > 0 } own)
                {
                    var at = i;
                    while (at >= 0 && !ReferenceEquals(members[at].Member.Target, own.Target))
                    {
                        at = members[at].From;
                    }

                    var renamed = at < 0 ? this.Renamed(own) : this.Intern(own.Target, own.Self, own.Declaring, members[at].Member.Types, own.Lengths, [], []);
                    whole &= this.Reformed(entry, renamed, around, out callable);
                    if (!members.Exists(x => ReferenceEquals(x.Member, renamed) && x.Called == !called))
                    {
                        members.Add((renamed, !called, i));
                    }
                }

                callables.Add((callable, !called));
            }
        }

        var parameters = members.SelectMany(static x => x.Member.Types.ToArray()).OfType<BoundType>().Select(static x => x.Symbol!).ToHashSet();
        List<BoundType> signatures = [.. this.Declared(requirement.Target).Select(x => this.Instance(x, requirement, around)!), .. callables.Select(static x => x.Callable.Signature)];
        if (whole && binding.OwnNames(premises, signatures, parameters, around) is { } names)
        {
            return new(parameters, [.. parameters.Where(static x => x.Pair is not null).Select(binding.PairOuterOrigin)], callables, names);
        }

        this.retentionSubjects.Add((null, around.Cases));
        return null;
    }

    // A requirement's Subst whose Self and Contract name none of its own parameters.
    private Subst Apart(Subst member)
    {
        HashSet<BindingSymbol> own = [.. member.Types.ToArray().OfType<BoundType>().Select(static x => x.Symbol!)];
        return own.Count > 0 && ((member.Self is { } self && OwnParameters.Names(own, self)) || (member.Declaring is { } reference && OwnParameters.Names(own, reference))) ? this.Renamed(member) : member;
    }

    // One more instance of a requirement's own parameters, the same for the same Subst. A pair's stays, for its Origin is its slot's (Binding.PairOuterOrigin).
    private Subst Renamed(Subst member)
    {
        var types = member.Types.ToArray();
        for (var i = 0; i < types.Length; i++)
        {
            if (types[i]?.Symbol is { Pair: null } slot)
            {
                if (!this.renamed.TryGetValue((slot, member), out var made))
                {
                    var symbol = new BindingSymbol(slot.Name, slot.Kind, slot.Declaration, slot.Scope) { Slot = -1, IsRenamed = true };
                    symbol.WholeType = symbol.Type = made = this.Parameter(slot.Name, BoundTypeKind.Parameter, symbol);
                    this.renamed.Add((slot, member), made);
                }

                types[i] = made;
            }
        }

        return this.Intern(member.Target, member.Self, member.Declaring, types, member.Lengths, [], []);
    }

    // A handed requirement over other parameters of its own; whether it substitutes.
    private bool Reformed(in Binding.HandedCallable entry, Subst member, Binding.RetentionView view, out Binding.HandedCallable formed)
    {
        var found = new List<Binding.HandedCallable>();
        formed = entry with { Member = member };
        if (!this.FunctionSignature(member.Target, member, view.Premises!, found) || this.Instance(found[0].Signature, null, view) is not { } signature)
        {
            return false;
        }

        formed = formed with { Signature = signature };
        return true;
    }

    // The callables that the premises of `scope` state (HandedSignatures), once per scope: a declared Type's, a path's of its conformance, or a
    // requirement's own, without those around it, which its Contract states of a Self that the call does not see.
    private Binding.HandedCallable[]? Stated(Koto declaration, BindingScope scope)
    {
        if (declaration is FunctionKoto && !ReferenceEquals(scope.Owner, declaration))
        {
            return []; // The scope is that of a declaration around it: it states nothing itself.
        }

        if (!this.statedCallables.TryGetValue(scope, out var stated))
        {
            var found = new List<Binding.HandedCallable>();
            var premises = declaration is FunctionKoto ? new(scope.Owner, scope.Declaration) { Constraints = scope.Constraints } : scope;
            stated = binding.HandedSignatures(declaration, premises, [], found, [], []) ? [.. found] : null;
            this.statedCallables.Add(scope, stated);
        }

        return stated;
    }

    // SPEC 15.6.4, 8.8.2: what runs for a requirement at a known Self was checked in the scope of its conformance, whose premises the requirement does not
    // state: the callables of the Type's Constraints and of the conditions of its paths. One member serves every path (8.9.2) and is bound once, so what a
    // condition states counts only where every path states it: a callable value, or the same requirement at the same Self, which an identity premise may
    // write as another Type.
    private void AddRunning(Subst requirement, Binding.RetentionView view)
    {
        foreach (var paths in binding.EvidencePaths(requirement))
        {
            var byPath = new List<List<Binding.HandedCallable>?>(); // Null: not known, past the height limit or where one does not substitute.
            var identity = false;
            foreach (var path in paths)
            {
                if (path.Type is { } type)
                {
                    this.AddStated(type, binding.ConstraintScope(type.Symbol!.Declaration), view);
                    byPath.Add(this.StatedIn(type, path.Scope, view));
                    identity |= Binding.HasTypeIdentity(path.Scope);
                }
                else
                {
                    this.retentionSubjects.Add((requirement.Self!, view.Cases));
                    byPath.Add(null);
                }
            }

            foreach (var stated in byPath)
            {
                stated?.FindAll(x => byPath.TrueForAll(other => other?.Exists(y => Same(x.Member, y.Member)) != false)).ForEach(this.AddBound);
            }

            bool Same(Subst? one, Subst? other)
                => ReferenceEquals(one?.Target, other?.Target) && (identity || ReferenceEquals(one?.Self, other?.Self));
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

        var (values, next) = (new BoundType?[subst.Types.Length + 2], 0);
        for (var i = 0; i < values.Length; i++)
        {
            var (type, first) = (this.NumberedValue(subst, i), next);
            next += this.Positions(type).Length;
            values[i] = type is null ? null : this.Numbered(type, first);
        }

        var declaring = this.EnclosingDeclaration(subst.Target) is null ? values[^1] : subst.Declaring;
        result = next > FlowBound ? null : this.Intern(subst.Target, values[^2], declaring, values.AsSpan(0, values.Length - 2), subst.Lengths, [], []);
        this.numberedInstances.Add(subst, result);
        return result is not null;
    }

    // The values of a Subst that its numbers count, one after another: its Types, its Self and the declaring Type that no frame holds.
    private BoundType? NumberedValue(Subst subst, int index) => (index - subst.Types.Length) switch
    {
        < 0 => subst.Types[index],
        0 => subst.Self,
        _ => this.EnclosingDeclaration(subst.Target) is null ? subst.Declaring : null,
    };

    // The Type part by part, `at` the number of each of its positions: the numbers of a component's are those of the positions that they stand for
    // (ComponentPositions), so two places that are one position have one number. A part that stands at the same numbers again is made once. A
    // Closure's Origin arguments are what its signature names, no places of the value.
    private BoundType Number(BoundType type, ReadOnlySpan<int> at)
    {
        var hidden = type.IsAbstract && !type.IsPairLayer;
        if (at.IsEmpty || (hidden && type.OriginArguments.Count == 0))
        {
            return type;
        }

        ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(this.numberedParts, type, out _);
        var made = slot ??= [];
        foreach (var (numbers, part) in made)
        {
            if (at.SequenceEqual(numbers))
            {
                return part;
            }
        }

        var closure = type.Kind == BoundTypeKind.Closure;
        var (origin, own) = (type.Origin, hidden ? 1 : 0); // The abstract part's own place is the first.
        if (!hidden && Binding.HasOwnPosition(type))
        {
            origin = this.Place(binding.OuterOrigin(type), at[this.OwnPosition(type, own++)]);
        }

        var origins = (BoundOrigin[])[.. type.OriginArguments];
        for (var i = 0; i < origins.Length && !closure; i++)
        {
            origins[i] = this.Place(origins[i], at[this.OwnPosition(type, own++)]);
        }

        // An abstract part's components are its subject and its Contract reference, no parts of its value: they hold no position.
        var components = (BoundType[])[.. type.Components];
        for (var i = 0; i < components.Length && !hidden; i++)
        {
            var map = this.ComponentPositions(type, i);
            var numbers = new int[map.Count];
            for (var p = 0; p < numbers.Length; p++)
            {
                numbers[p] = at[map.Of(p)[0]];
            }

            components[i] = this.Number(components[i], numbers);
        }

        var result = this.Rebuild(closure ? this.NumberContext(type, at) : type, components, origin, origins);
        made.Add((at.ToArray(), result));
        return result;
    }

    // A Closure under the numbered Type arguments of the function's instance that closed it, which its captures' Types name: an Origin of an argument
    // has the number of the position at which the captures have it. An argument with an Origin that no capture has stays as it is, and so does a
    // Type's instance (HeldType), which no capture names.
    private BoundType NumberContext(BoundType closure, ReadOnlySpan<int> at)
    {
        if (closure.InstanceContext is not { } context || HeldType(closure) is not null)
        {
            return closure;
        }

        var types = context.Types.ToArray();
        for (var i = 0; i < types.Length; i++)
        {
            var places = this.Positions(types[i]);
            var numbers = new int[places.Length];
            var shown = true;
            for (var p = 0; shown && p < places.Length; p++)
            {
                if (places[p].Origin is { Kind: not OriginKind.Static } origin)
                {
                    var held = this.HeldAt(closure, origin);
                    shown = held >= 0;
                    numbers[p] = shown ? at[held] : 0;
                }
            }

            types[i] = shown && types[i] is { } type ? this.Number(type, numbers) : types[i];
        }

        return binding.WithContext(closure, this.Intern(context.Target, context.Self, context.Declaring, types, context.Lengths, context.Origins, context.Inputs));
    }

    // The first position of a Closure's captures with an Origin, or -1.
    private int HeldAt(BoundType closure, BoundOrigin origin)
    {
        var places = this.Positions(closure);
        for (var i = 0; i < places.Length; i++)
        {
            if (ReferenceEquals(places[i].Origin, origin))
            {
                return i;
            }
        }

        return -1;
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
