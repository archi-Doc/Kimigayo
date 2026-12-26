// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns what a call's contract is asked in (SPEC 15.6.4, 15.2.3; PLAN G3008): the numbering of a Type's positions by placeholders, so that an
// answer is one per place, not one per Origin that stands there; the doors to what the declarations say of a contract so numbered (Premises,
// formed by Binding.FormContract) with their memo; what a contract hands its body (Handed), each callable with its own graph, and the atoms of
// what such a callable chooses (Choice); and the one question whether a Loan can stand at a hidden position.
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
    private readonly List<BoundOrigin> choices = [BoundOrigin.Static]; // By number, from 1: `static` itself is none.
    private readonly Dictionary<BoundType, List<(int[] At, BoundType Part)>> numberedParts = new(ReferenceEqualityComparer.Instance); // One Numbered's, by the numbers there.
    private readonly List<FlowPair> contractPairs = new(); // Meet's scratch.
    private readonly HashSet<(BoundOrigin Left, BoundOrigin Right)> placed = new(); // ClosurePlaces' scratch.

    // Stage 1's graphs (Premises), with the lifetime of the retentions beside it (ResetRetentions), and each Subst's numbered one (null: past
    // FlowBound).
    private readonly Dictionary<RetentionKey, ContractFlow> contracts = new();
    private readonly Dictionary<Subst, Subst?> numberedInstances = new(ReferenceEqualityComparer.Instance);

    // Per declared Type's scope, and per conformance path's, the callables that its Constraints state, in the Type's own terms (null: one of them does not substitute).
    private readonly Dictionary<BindingScope, Binding.HandedCallable[]?> statedCallables = new(ReferenceEqualityComparer.Instance);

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

    /// <summary>Gets what the destruction of a part whose `drop` no one sees may move from one of its places to another (SPEC 15.6.4, 8.5.4): what the
    /// well-formedness of an unresolved projection states, its family's `origin` clauses and formation Type among it, for no binding may add to that.</summary>
    /// <param name="part">The part; a handle for its payload.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <param name="pairs">What receives the pairs of the part's positions, emptied first, those that lead to one of them one after another.</param>
    /// <returns>What the pairs are worth; null, without a pair, where the places are one group or one place: a Type parameter, a Function value, and a
    /// handle's payload, whose own Type may be a derived one.</returns>
    internal FlowState? Destroyed(BoundType part, BindingSymbol? owner, ReadOnlySpan<PairCase> view, List<(short From, short To)> pairs)
    {
        pairs.Clear();
        if (part.Kind != BoundTypeKind.AssociatedProjection || this.Positions(part).Length < 2)
        {
            return null;
        }

        var type = this.Numbered(part);
        var key = this.ContractKey(null, type, null, new(binding.EffectPremises(owner), this.CasesOf(type, view)));
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            this.retentionSubjects.Clear();
            var formation = binding.AppliedFormation(type, key.View.Premises!);
            flow = binding.FormContract(null, formation is null ? [type] : [type, formation], BoundType.Unit, null, null, [], null, key.View);
            this.contracts.Add(key, flow);
        }

        var nodes = flow.Origins.IsEmpty ? default : flow.Nodes(0);
        for (short to = 0; to < nodes.Length; to++)
        {
            for (short from = 0; from < nodes.Length; from++)
            {
                if (from != to && flow.Proven(nodes[from], nodes[to]))
                {
                    pairs.Add((from, to));
                }
            }
        }

        return flow.State;
    }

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
                handed[i] = this.CallOf(flow, callables[i], view);
            }

            (flow.Handed, flow.Unread) = (handed, null);
            foreach (var (callable, places) in unseen)
            {
                foreach (var origin in places.Chosen)
                {
                    var (above, into) = this.ChosenAt(flow, callable, origin, view);
                    flow.AddUnseen(places, above, into);
                    places.Takers.Add((above, into)); // The requirement's own ones take what its clauses give too (ContractRow.AddClauses).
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

    /// <summary>Gets the Origins of a Closure's Type, each with the one that its definition's body names there (SPEC 15.6.5).</summary>
    /// <param name="closure">The Closure's Type.</param>
    /// <param name="places">What receives each two of them once, emptied first.</param>
    /// <returns>Whether two of them differ: else the Type says what the body names.</returns>
    internal bool ClosurePlaces(BoundType closure, List<FlowPair> places)
    {
        places.Clear();
        if (ClosureDef.Of(closure)?.EnvironmentType is not { } definition || ReferenceEquals(closure, definition))
        {
            return false;
        }

        this.Pair(closure, definition, OriginVariance.Covariant, places);
        this.placed.Clear();
        var (count, differs) = (0, false);
        for (var i = 0; i < places.Count; i++)
        {
            var place = places[i];
            if (this.placed.Add((place.Left, place.Right)))
            {
                places[count++] = place;
                differs |= !ReferenceEquals(place.Left, place.Right);
            }
        }

        places.RemoveRange(count, places.Count - count);
        return differs;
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

        if (origin.Slot >= this.placeholders.Count || origin.Slot < 0 || !ReferenceEquals(this.placeholders[origin.Slot], origin))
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

    /// <summary>Gets what stands in a part of a callable's signature for an Origin that each call of it chooses (<see cref="BoundOrigin.IsChoice"/>).</summary>
    /// <param name="number">The number of that Origin in the part, from 1.</param>
    /// <returns>Its atom.</returns>
    internal BoundOrigin Choice(int number) => Atom(this.choices, OriginKind.Static, "some", number);

    // Whether an input of a member has a Function part, by which its contract may relate Origins that no premise does, as by a clause.
    internal bool HandsFunctions(Subst? member)
        => member is { Target.Declaration: FunctionKoto } && Array.Exists(this.Declared(member.Target)[..^1], type => !this.HandedCallables(type, out _).IsEmpty);

    // SPEC 15.6.4, 8.6.4: a member with clauses, or with a Function part, that a contract hands its body, whose own Type parameters no call has given: each call chooses them,
    // so each stands for itself, and a clause or a part that names one is read. The contract's own instance is told by it too (Binding.FormContract, Itself).
    internal Subst? Open(Subst? member)
    {
        if (member is null || !member.Types.IsEmpty || member.Target.Schema is not { GenericSlots.Count: > 0 } || !(Binding.StatesClauses(member) || this.HandsFunctions(member)))
        {
            return member;
        }

        return this.AsDeclared(member.Target, member.Self, member.Declaring);
    }

    // The signature of a requirement as its Contract states it at a Self (AsDeclared), before a view gives its parts a form; null for a Property's accessor,
    // which has none of its own, and where it does not form.
    internal BoundType? StatedSignature(Subst requirement)
        => requirement.Target.Property is null && this.Instances(requirement.Target, requirement, out var inputs) is { } result ? this.Unseen(inputs, result, null, null).Signature : null;

    // The atom of a number: one per compilation, so two Types numbered alike are one Type.
    private static BoundOrigin Atom(List<BoundOrigin> atoms, OriginKind kind, string name, int number)
    {
        while (atoms.Count <= number)
        {
            atoms.Add(new(kind, slot: atoms.Count, name: $"{name}{atoms.Count}"));
        }

        return atoms[number];
    }

    private HandedCall CallOf(ContractFlow flow, Binding.HandedCallable callable, Binding.RetentionView view)
    {
        var own = callable.Function is { } member && (callable.Row != Binding.HandedRow.Visible || Binding.StatesClauses(member))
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
        var clauses = this.MeetClauses(flow, callable, own, places, view);
        this.TakeChosen(flow, callable, chosen, places, view);
        places.AddRange(clauses);
        places.AddRange([.. from place in places where place.Given && place.Node >= 0 from one in flow.Givers([place.Node]) where one != place.Node select place with { Node = one, Taken = false },
            .. from place in places where place.Taken && place.Node >= 0 from one in flow.Takers([place.Node]) where one != place.Node select place with { Node = one, Given = false }]);
        return new(own, [.. places], []);

        short Stated(BoundOrigin origin)
        {
            if (!Binding.NamesPerCall(origin, callable.Binder))
            {
                return this.NodeOf(flow, callable, origin);
            }

            chosen.Add(origin);
            return (short)(flow.Origins.Length + chosen.Count - 1);
        }
    }

    // SPEC 15.6.4, 15.3.4: where a requirement's clauses, and no input or result of it, name an Origin of the contract that hands it: they meet there by each
    // Origin that the requirement chooses per call, as far as its own contract leads from the one to the other (HandedPlace.Through). The meet of a known subject's
    // Origins is no position of its Type, so it is met by itself (WholeMeet).
    private List<HandedPlace> MeetClauses(ContractFlow flow, Binding.HandedCallable callable, ContractFlow own, List<HandedPlace> places, Binding.RetentionView view)
    {
        var (met, meets) = (new List<HandedPlace>(), new List<HandedPlace>());
        var types = own.Clauses.Length == 0 ? [] : binding.ClauseTypes(callable.Member, view) ?? []; // Null: the contract that hands it has no graph (FormContract).
        for (var i = 0; i < types.Count; i++)
        {
            this.Meet(types[i], own.Clauses[i], OriginVariance.Invariant, own, origin => this.NodeOf(flow, callable, origin), met);
            if (Binding.IsSubject(types, i) && binding.WholeMeet(types[i]) is { } whole && flow.Node(whole) is >= 0 and var from && binding.WholeMeet(own.Clauses[i]) is { } its && own.Node(its) is >= 0 and var to)
            {
                met.Add(new((short)from, (short)to, Given: true, Taken: true));
            }
        }

        foreach (var (node, at, _, _, _) in met.Distinct().ToArray())
        {
            foreach (var chosen in places)
            {
                if (chosen.Node >= flow.Origins.Length)
                {
                    meets.Add(new(node, at, chosen.Given, chosen.Taken, chosen.Own));
                }
            }
        }

        return meets;
    }

    // SPEC 15.6.4, 15.3.7: the places at Origins that the asked signature chooses per call, numbered after the contract's nodes: what is left there comes to
    // each node that the body may choose (ChosenAt; with none above, what the callable's own row leads there tells it: HandedPlace.Node), and what is given there
    // leads on by the signature's own premises alone, which the contract has.
    private void TakeChosen(ContractFlow flow, in Binding.HandedCallable callable, List<BoundOrigin> chosen, List<HandedPlace> places, Binding.RetentionView view)
    {
        var count = flow.Origins.Length;
        var gives = places.Exists(x => x.Given && x.Node < count);
        for (var i = places.Count - 1; i >= 0; i--)
        {
            var place = places[i];
            if (place.Node >= count)
            {
                places.RemoveAt(i);
                short[] into = !gives || !place.Taken ? [] : this.ChosenAt(flow, callable, chosen[place.Node - count], view).Into is { Length: > 0 } nodes ? nodes : [-1];
                foreach (var node in into)
                {
                    places.Add(new(node, place.Own, Given: false, Taken: true));
                }
            }
        }
    }

    // SPEC 15.6.4, 15.3.7: what a callable leaves at an Origin that its signature chooses per call. Its contract was compared with the signature for every
    // choice, so a Loan comes there only from what outlives the meet of all that the signature has above it (Above, the contract's nodes; with none,
    // nothing does), and goes on to each node that the body may choose there, one that all of these outlive (Into: the first ones, which stand for all,
    // since the rows are closed); a hidden part is none, for a place of it holds a value of its own Type alone. A hidden part that names an Origin which
    // the signature chooses stands above at some choice (NodeOf). A Type parameter of the requirement itself is chosen like its Origins, so it is none of
    // those above. A requirement's signature has its own clauses, whose relations the contract has too; what its evidence owes the contract has not, so
    // that is not asked here. The contract that the callable is itself has a node for the Origin. A signature that chooses more Origins than a graph has
    // nodes (FlowBound) has none, while the contract is whole without them: with none given above, every node may be chosen and has every Loan.
    private (short[] Above, short[] Into) ChosenAt(ContractFlow flow, in Binding.HandedCallable callable, BoundOrigin origin, Binding.RetentionView view)
    {
        var signature = callable.Signature;
        var itself = flow.Shows(origin) && (callable.Member is null || ReferenceEquals(callable.Member, flow.Instance));
        var asked = itself ? flow : this.ValueContract(signature, signature, view.Premises!, view.Cases, callable.Function);
        var (at, above) = (asked.Node(origin), new List<short>());
        var whole = at >= 0 && asked.State == FlowState.Whole;
        var quantified = binding.Quantified(callable.Member, view);
        for (var x = 0; whole && x < asked.Shown; x++)
        {
            var from = asked.Origins[x];
            var own = Binding.NamesPerCall(from, callable.Binder) || Binding.NamesPerCall(from, signature.Binder);
            if (!own && asked.Proven(x, at) && this.NodeOf(flow, callable, from) is var node && ((node >= 0 && ReferenceEquals(from, origin)) || !quantified.Contains(from)))
            {
                above.Add(node >= 0 ? node : throw new InvalidOperationException($"`{from.Name}` of a handed signature has no node in its contract (InternalInvariant)."));
            }
        }

        if (whole && (itself || above.Count == 0))
        {
            return ([.. above], above.Count == 0 ? [] : [(short)at]);
        }

        var open = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x].OwnedType is null && above.TrueForAll(y => flow.Proven(y, x))).ToArray();
        return ([.. above], [.. open.Where(x => !Array.Exists(open, y => y != x && flow.Proven(y, x) && (y < x || !flow.Proven(x, y)))).Select(static x => (short)x)]);
    }

    // The node by which a contract shows an Origin of a callable's signature, one that no call of it chooses (Binding.ChoiceOf); -1 for none.
    private short NodeOf(ContractFlow flow, in Binding.HandedCallable callable, BoundOrigin origin)
        => (short)flow.Node(flow.Shows(origin) ? origin : binding.ChoiceOf(origin, callable.Binder, callable.Signature.Binder));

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
            flow = binding.FormContract(null, inputs, result, member, null, this.HandedBy(inputs, result, null, this.Unseen(inputs, result, signature.Binder, bounded is null ? signature : null), key.View), null, key.View);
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
    // its Types show and what the Constraints in its scope state, which alone relate its own Type parameters to the rest, and is itself a group; every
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
                var unseenHands = erased ? this.HandedTypes(this.Stated(declaration, binding.ConstraintScope(declaration)) ?? []) : [];
                var view = this.InstanceView(declaration, [.. declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : this.Declared(callee), .. unseenHands], types, key.View);
                if (stated && this.HandedInstances(types, view))
                {
                    var unformed = types is null ? null : this.Unseen(inputs, result, null, null).Signature; // As the instance alone gives it, before the view gives its parts a form.
                    (inputs, result) = (this.InputsInView(inputs, view), binding.InView(result, view));
                    if (declaration.IsRequirement && types is { Self.HasAbstractPart: false, Declaring: not null })
                    {
                        this.AddRunning(types, view);
                    }

                    var own = erased ? this.StatedIn(declaration, binding.ConstraintScope(declaration), types, view) : null; // Null: what its clauses hand is not known, so its own Type parameters, and each Origin that they name (FormContract), are of its group.
                    own?.ForEach(this.AddBound);
                    var handed = this.HandedBy(inputs, result, types?.Declaring, erased ? this.Unseen(inputs, result, Binding.OriginBinder(declaration), value: null) with { Member = own is null ? null : types } : null, view);
                    flow = binding.FormContract(declaration, inputs, result, types, held, handed, unformed, view);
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
                    flow = binding.FormContract(definition, inputs, result, instance, HeldType(closure), this.HandedBy(inputs, result, null, null, view), null, view);
                }
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The list of what a contract hands its body, each with the reading that its row takes: what Binding.HandedSignatures found, instantiated
    // (retentionBounds), the Function parts of the instance's Types (InstanceParts), what the declared Types among them state of their own
    // arguments (AddStated), and the callee itself where its call does not see what runs (Unseen): then what the list begins with, the
    // Constraints in its scope, is read by the signatures they state, since its body alone sees what the call gives for them. The Type parameters of its own
    // that a requirement's clauses name stand for themselves there (Open).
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

        return [.. handed.Select((x, i) => (i < unseen ? x : x with { Row = this.RowOf(x) }) with { Member = this.Open(x.Member) })];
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

    // The callables that the premises of `scope` state (HandedSignatures), those around it among them, once per scope: a declared Type's, a path's of its
    // conformance, or that of a callee whose body its call does not see. The walk begins with the Types that the clauses name, for all three: a Type may have a
    // bound by an identity alone, of which no fact speaks (SPEC 8.2.3).
    private Binding.HandedCallable[]? Stated(Koto declaration, BindingScope scope)
    {
        if (!this.statedCallables.TryGetValue(scope, out var stated))
        {
            var found = new List<Binding.HandedCallable>();
            stated = binding.HandedSignatures(declaration, scope, [], binding.NamedTypes(scope), found, [], []) ? [.. found] : null;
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
        if (at.IsEmpty || (hidden && binding.ShownOrigins(type).IsEmpty))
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
        var (origin, own) = (type.Origin, 0);
        if (!hidden && Binding.HasOwnPosition(type))
        {
            origin = this.Place(binding.OuterOrigin(type), at[this.OwnPosition(type, own++)]);
        }

        var origins = (BoundOrigin[])[.. type.OriginArguments];
        for (var i = 0; i < origins.Length && !closure && !hidden; i++)
        {
            origins[i] = this.Place(origins[i], at[this.OwnPosition(type, own++)]);
        }

        // An abstract part's components are its subject and its Contract reference, no parts of its value.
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

        var result = hidden ? this.NumberShown(type, type, 1, at) : this.Rebuild(closure ? this.NumberContext(type, at) : type, components, origin, origins);
        made.Add((at.ToArray(), result));
        return result;
    }

    // An abstract part, or a projection in its subject, whose Origins the whole part shows from its own place `own` on (Binding.ShownOrigins).
    private BoundType NumberShown(BoundType whole, BoundType part, int own, ReadOnlySpan<int> at)
    {
        var (components, origins) = ((BoundType[])[.. part.Components], (BoundOrigin[])[.. part.OriginArguments]);
        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] = this.Place(origins[i], at[this.OwnPosition(whole, own + i)]);
        }

        if (binding.ShownOrigins(part).Length > origins.Length)
        {
            components[0] = this.NumberShown(whole, components[0], own + origins.Length, at);
        }

        return this.Rebuild(part, components, part.Origin, origins);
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

    private BoundOrigin Placeholder(int number) => Atom(this.placeholders, OriginKind.Input, "#", number);
}
