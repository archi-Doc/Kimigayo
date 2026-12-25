// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>What the graph of a contract is worth to its reader.</summary>
internal enum FlowState : byte
{
    /// <summary>It has every edge.</summary>
    Whole,

    /// <summary>A walk of it stopped at the depth limit: its edges are a lower bound, and its reader reports the limit.</summary>
    Deep,

    /// <summary>It has no edge that a reader may rest on: its reader reports the form as unsupported.</summary>
    Limited,
}

/// <summary>A relation of a call that lasts (SPEC 15.6): a Loan that comes to the left place later comes to the right one too.</summary>
/// <param name="LeftInput">The left place's input, or <see cref="ContractFlow.Result"/>.</param>
/// <param name="LeftPosition">The left place's position in that input.</param>
/// <param name="RightInput">The right place's input, or <see cref="ContractFlow.Result"/>.</param>
/// <param name="RightPosition">The right place's position in that input.</param>
internal readonly record struct FlowTie(short LeftInput, short LeftPosition, short RightInput, short RightPosition);

/// <summary>Two Origins at one place of two Types side by side (<see cref="Binding.Pair"/>).</summary>
/// <param name="Left">The one's Origin.</param>
/// <param name="Right">The other's.</param>
/// <param name="Variance">The place's variance: what stands at Left may come to Right where it is covariant, the reverse where it is
/// contravariant, both where it is invariant or written through.</param>
internal readonly record struct FlowPair(BoundOrigin Left, BoundOrigin Right, OriginVariance Variance);

/// <summary>A place where a contract meets the one of a callable that it hands its body.</summary>
/// <param name="Node">The node of the contract.</param>
/// <param name="Own">The node of the callable's contract.</param>
/// <param name="Given">Whether a Loan at the node may be given to the callable there.</param>
/// <param name="Taken">Whether a Loan in the callable's contract may come to the node there.</param>
internal readonly record struct HandedPlace(short Node, short Own, bool Given, bool Taken);

/// <summary>A callable that a contract hands its body, one more call whose own contract is known (SPEC 15.6.4).</summary>
/// <param name="Contract">What the declarations say of the callable's contract.</param>
/// <param name="Places">Where the two meet.</param>
/// <param name="Failed">The pairs of the callable's nodes whose relation fails at the call and passes no Loan there (SPEC 15.6.5); a relation that
/// the callable's contract has through a third node is not among them.</param>
internal readonly record struct HandedCall(ContractFlow Contract, HandedPlace[] Places, (short From, short To)[] Failed);

/// <summary>A meet, or a projection's owned atom, at which a declared Type of a contract stores a part (SPEC 15.6): no position of the whole shows it,
/// so a Loan that enters there enters each slot of the Type that the part stands at.</summary>
/// <param name="Node">The meet's or the atom's node.</param>
/// <param name="Slots">The slots' nodes, two or more of a meet.</param>
internal readonly record struct StoredMeet(short Node, short[] Slots);

/// <summary>What a contract shows of a callable (SPEC 15.6.4).</summary>
/// <param name="Nodes">The contract's nodes that its signature names.</param>
/// <param name="Takers">Where it may leave a Loan: what comes to the meet of the first nodes comes to the others; with none of the first, all of it does.</param>
/// <param name="Chosen">The Origins that its signature chooses per call and at which it may leave one.</param>
/// <param name="Own">What its own Constraints say of the Type parameters that it quantifies; null for one without any.</param>
internal readonly record struct CallableFlow(short[] Nodes, List<(short[] Above, short[] Into)> Takers, List<BoundOrigin> Chosen, OwnParameters? Own);

/// <summary>What a requirement's body knows of the requirement's own Type parameters, which are its own Constraints and nothing else (SPEC 8.15.1, 15.6.4),
/// and so on of the own parameters of each requirement that these supply.</summary>
/// <param name="own">What stands for each own parameter of the requirement and of each one supplied (<see cref="TyCtxt.OwnParametersOf"/>).</param>
/// <param name="outer">The outer Origins of those that are pairs.</param>
/// <param name="callables">The callables that the Constraints of all these supply; Called: the body may call it, else what the body calls may, which the
/// body then gives it.</param>
/// <param name="names">An Origin of a Type with an own part, and one at the same place of a Type that these Constraints make the same (Binding.OwnNames).</param>
internal sealed class OwnParameters(HashSet<BindingSymbol> own, HashSet<BoundOrigin> outer, List<(Binding.HandedCallable Callable, bool Called)> callables, List<FlowPair> names)
{
    private readonly ILookup<BoundOrigin, BoundOrigin> names = names.ToLookup(static x => x.Left, static x => x.Right);

    internal List<(Binding.HandedCallable Callable, bool Called)> Callables { get; } = callables;

    /// <summary>Whether a Type names an own parameter.</summary>
    /// <param name="own">The own parameters.</param>
    /// <param name="type">The Type.</param>
    /// <returns><see langword="true"/> for one with such a part, a subject or an argument of a projection among them.</returns>
    internal static bool Names(HashSet<BindingSymbol> own, BoundType type)
        => (type.Symbol is { } symbol && own.Contains(symbol.Root)) || type.Components.Any(x => Names(own, x));

    /// <summary>Whether an Origin of such a signature stands there for a Type that names an own parameter.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns><see langword="true"/> for one that no contract has a node for.</returns>
    internal bool Has(BoundOrigin origin) => origin.OwnedType is { } part ? Names(own, part) : outer.Contains(origin);

    /// <summary>Gets what an Origin of such a signature is where a requirement quantifies its own parameters: itself, or, for a Type that names one, each
    /// Origin that the Constraints give it there. A Type without such a name has none: only the body that is handed the requirement chooses what stands
    /// there, so whatever relates it, that body's own contract has.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>The Origins. Two may be one only where a call has the same at two places, so no reader may rest a proof on more than one of them.</returns>
    internal List<BoundOrigin> Of(BoundOrigin origin)
    {
        var met = new List<BoundOrigin> { origin };
        for (var i = 0; i < met.Count; i++)
        {
            met.AddRange(this.Has(met[i]) ? this.names[met[i]].Except(met).ToArray() : []);
        }

        return met.FindAll(x => !this.Has(x));
    }
}

// Owns stage 1 of a call's graph (ContractFlow; SPEC 15.6.4; PLAN G3008): which Origins of a contract outlive which by its declarations alone.
// Input: a contract instantiated by a numbered Subst (TyCtxt.Premises): its inputs and its result in one view, with the callee whose
// declarations state it (null: a Function value, whose signature is all of it), the Type instance that holds the callee, and the callables
// that it hands its body, itself among them where its call does not see what runs.
// Output: the graph; the callables whose own contract is known, as they are (TyCtxt.Handed reads them), and the nodes of each other one, a
// group; the meets at which its Types store a part, whose edges back are stage 2's (MirContracts.Enter). It asks no body and no MIR, so Binding
// may read it before one is built.
// Invariants: a node is an Origin at a position; the premises are the ones the callee's body may assume, formed by the members that call
// retention forms them by, in their order (Binding.Retains); each region that numbering leaves among the nodes is read at its value or its
// sources (AddRegionMeet). An Origin that only a handed callable names has a node besides: two of them may relate the contract's through it.
// An edge holds in some Semantics case of the view. `static` is a node like any other (SPEC 15.6): a premise may place an Origin of the caller there.
// Must not: decide a verdict, read what a callable that is handed over may do (the graph of a call, stage 2, composes those), or relate the
// nodes of a callable that the call does not see: its signature's edges are here, what its body may do besides is the reader's.
public sealed partial class Binding
{
    private readonly List<PositionPair> placePairs = []; // PairPlaces' pairs.
    private readonly HashSet<(int Left, int Right, OriginVariance Variance)> metCallables = []; // The parts that Pair has walked to Function parts, by Id.

    internal ContractFlow FormContract(
        FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, ReadOnlySpan<HandedCallable> handed, RetentionView view)
    {
        var (index, origins, nodes, starts) = (new Dictionary<BoundOrigin, short>(ReferenceEqualityComparer.Instance), new List<BoundOrigin>(), new List<short>(), new int[inputs.Length + 2]);
        var (exclusive, exits, symbol) = (new List<(short Input, short Position, bool Many)>(), new List<bool>(), callee is null ? null : HirTables.Symbol(callee));
        var (meets, lent) = (new List<StoredMeet>(), new List<StoredMeet>());
        for (var i = 0; i <= inputs.Length; i++)
        {
            var type = i < inputs.Length ? inputs[i] : result;
            foreach (ref readonly var place in this.Positions(type))
            {
                if (place.Exclusive)
                {
                    exclusive.Add(((short)(i < inputs.Length ? i : ContractFlow.Result), (short)(nodes.Count - starts[i]), place.Many));
                }

                exits.Add(i == inputs.Length || place.Written);
                nodes.Add(this.PlaceOrigin(place) is { } origin ? Node(origin, adds: true) : (short)-1);
            }

            starts[i + 1] = nodes.Count;
            var exit = exits.IndexOf(true, starts[i]) >= 0;
            if (exit || type.HasAbstractPart)
            {
                this.AddStoredMeets(type, origin => Node(origin, adds: true), exit ? meets : lent);
            }
        }

        var callables = Array.ConvertAll(handed.ToArray(), callable => this.CallableNodes(callable, Node, meets, view));
        if (origins.Count > TyCtxt.FlowBound)
        {
            return ContractFlow.PastNodes;
        }

        var flow = new ContractFlow([.. inputs, result], [.. origins], index, [.. nodes], [.. exits], starts, [.. exclusive]) { Callee = symbol, Instance = types, Meets = [.. meets] };
        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise and no callable is asked.
        }

        var known = new List<(HandedCallable Callable, CallableFlow Places)>();
        var unseen = new List<(HandedCallable Callable, CallableFlow Places)>();
        for (var i = 0; i < callables.Length; i++)
        {
            if (callables[i].Nodes.Length >= 2 && handed[i].Row == HandedRow.Erased)
            {
                callables[i].Takers.ForEach(taker => flow.AddUnseen(callables[i].Nodes, taker.Above, taker.Into));
                unseen.Add((handed[i], callables[i]));
            }
            else if (callables[i].Nodes.Length >= 2)
            {
                known.Add((handed[i], callables[i]));
            }
        }

        flow.Unread = known.Count == 0 && !unseen.Exists(x => x.Places.Chosen.Count > 0) ? null : ([.. known], [.. unseen], view);
        var use = callee is null ? view.Premises!.Owner : OriginBinder(callee);
        OriginPremiseEnvironment? environment = null;
        try
        {
            // SPEC 15.6.4: a call that may leave no Loan anywhere rests on no part past the bound.
            if (exits.Contains(true))
            {
                this.retentionPast.AddRange(this.types.HandedSubjects);
            }

            this.retentionViews = (callee is null ? default : new(this.ConstraintScope(callee), KeptCases(callee, types, view.Cases), ShownTypes.Kept), view);
            this.ResetRetention(callee, view.Premises);
            environment = this.RentRetention(use);
            if (callee is not null)
            {
                this.CollectOriginResolvers(environment);
            }

            var at = new int[origins.Count];
            for (var i = 0; i < at.Length; i++)
            {
                at[i] = this.PremiseNode(environment, origins[i]);
            }

            // SPEC 15.6: a part that a Type stores is read with the Loans of each slot that it stands at, also where a call only reads the Type (lent). A meet
            // has them by its own relations; a projection outlives its slots, which says the reverse.
            lent.AddRange(meets);
            foreach (var (part, slots) in lent)
            {
                for (var i = 0; i < slots.Length && origins[part].Projection is not null; i++)
                {
                    AddPremiseEdge(environment.Closure, at[slots[i]], at[part], OriginPremiseRule.Associated, RegionCases.Every);
                }
            }

            this.AddStoredForms(environment, inputs, result);

            // SPEC 15.3.4, 15.6.1: a nested signature's result is judged where it occurs and is no premise: it holds by the inputs', or passes nothing.
            this.OwnPremises(environment, callee, inputs, callee is null ? null : result, types?.Declaring);
            this.AddClausePremises(environment, callee is null ? types?.Target.Declaration : use, types); // A signature's too, asked as a requirement's (TyCtxt.ChosenAt).
            this.AddInstancePremises(environment, callee, types);
            if (callee is { IsRequirement: true } && types is { Self.HasAbstractPart: false, Declaring: not null })
            {
                this.AddEvidence(environment, types, OriginPremiseRule.Evidence);
            }

            if (callee is not null)
            {
                this.ExtractHeldPremises(environment, use.Parent, held);
            }

            this.AddFormPremises(environment);
            for (var edge = 0; edge < environment.Closure.EdgeCount; edge++)
            {
                // SPEC 15.2.3 (rule R, T1): what a projection that is placed at `static` stores is no Borrow at any Origin it names, so none of
                // them is placed there with it.
                if (environment.Closure.Origin(environment.Closure.Edge(edge).Shorter) is not { Kind: OriginKind.Static })
                {
                    this.AddOwnedPart(environment, edge);
                }
            }

            for (var node = 0; node < environment.Closure.NodeCount; node++)
            {
                this.AddRegionMeet(environment, environment.Closure.Origin(node));
            }

            var deep = this.AnyCarries(this.retentionPast) || this.retentionLimit;
            flow.State = this.retentionUnsupported ? FlowState.Limited : deep ? FlowState.Deep : FlowState.Whole;
            Relate(environment.Closure, at, flow);
            return flow;
        }
        finally
        {
            this.EndRetention(environment);
        }

        short Node(BoundOrigin origin, bool adds)
        {
            if (!index.TryGetValue(origin, out var node))
            {
                if (!adds)
                {
                    return -1;
                }

                index.Add(origin, node = (short)Math.Min(origins.Count, short.MaxValue));
                origins.Add(origin);
            }

            return node;
        }
    }

    // The one walk of two Types side by side (SPEC 15.6.4): the Origins at each same place, a hidden part's owned atom among them, and those of
    // the signatures of the Function parts at a same place, which no position shows. Two parts of unequal shape, one of which a premise gives a
    // form that the other does not have, meet everywhere.
    internal void Pair(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        this.metCallables.Clear();
        this.PairPlaces(left, right, variance, pairs);
    }

    // SPEC 15.6: the meets and projections of a Type (StoredMeet), and of what its parts and its Closures' captures store, each Type once at its shallowest
    // depth (Enters). One without a position has none, nor has what it stores, nor has one with a single one, unless it is abstract. Past HandedBound the graph is Deep by what the same Type hands
    // (TyCtxt.HandedSubjects).
    internal void AddStoredMeets(BoundType whole, Func<BoundOrigin, short> node, List<StoredMeet> meets)
    {
        if (Few(whole))
        {
            return;
        }

        var walked = new Dictionary<BoundType, int>(ReferenceEqualityComparer.Instance);
        Walk(whole, 0);

        void Walk(BoundType type, int depth)
        {
            if (Few(type) || !Enters(ref CollectionsMarshal.GetValueRefOrAddDefault(walked, type, out var met), ref met, depth, TyCtxt.HandedBound))
            {
                return;
            }

            var below = type.Kind == BoundTypeKind.Closure ? 0 : depth + 1;
            for (var i = 0; i < type.Components.Count; i++)
            {
                Walk(type.Components[i], below);
            }

            var cases = AdtDef.CaseTypes(this.types, type);
            for (var i = 0; i < (cases?.Length ?? AdtDef.Count(type)); i++)
            {
                Part(type, cases is null ? OwnPart.Field : OwnPart.Case, i, below);
            }

            Part(type, OwnPart.Base, 1, below);
        }

        void Part(BoundType type, OwnPart own, int index, int depth)
        {
            if (this.OwnPartOf(type, own, index) is not { } part)
            {
                return;
            }

            for (var i = 0; i < this.Positions(part).Length; i++)
            {
                if (this.PlaceOrigin(this.Positions(part)[i]) is not { } meet || (meet.Operands.Count < 2 && meet.Projection is null))
                {
                    continue;
                }

                var slots = new List<short>();
                foreach (var slot in this.StoredPositions(type, own, index, part, []).Of(i))
                {
                    if (slot >= 0 && this.PlaceOrigin(this.Positions(type)[slot]) is { Kind: not OriginKind.Static } origin && node(origin) is >= 0 and var at && !slots.Contains(at))
                    {
                        slots.Add(at);
                    }
                }

                if (slots.Count > (meet.Projection is null ? 1 : 0) && node(meet) is >= 0 and var stored && !slots.Contains(stored))
                {
                    meets.Add(new(stored, [.. slots]));
                }
            }

            Walk(part, depth);
        }

        bool Few(BoundType type) => this.Positions(type).Length < (type.HasAbstractPart ? 1 : 2);
    }

    // The Origin at a position: the one that stands there, or the owned atom of the abstract part; null where the Type names none.
    internal BoundOrigin? PlaceOrigin(in OriginPlace place) => place.Origin ?? (place.Hidden is { } hidden ? this.OwnedOrigin(hidden) : null);

    // An Origin that a callee declares, as a call's Subst gives it.
    internal BoundOrigin InstanceOrigin(BoundOrigin origin, Subst subst) => this.Substitute(origin, this.SubstitutionOf(subst));

    // The closure of the premises between the nodes `at`, into the graph's rows.
    private static void Relate(OriginPremiseClosure closure, ReadOnlySpan<int> at, ContractFlow flow)
    {
        var some = new RegionCases(BorrowPattern.All);
        for (var to = 0; to < at.Length; to++)
        {
            closure.Close(at[to], -1, some);
            for (var from = 0; from < at.Length; from++)
            {
                if (closure.Reached(at[from]))
                {
                    flow.Relate(from, to);
                }
            }
        }
    }

    private static bool Chosen(BoundOrigin? origin, Koto? binder, Koto? inner) => NamesPerCall(origin, binder) || NamesPerCall(origin, inner);

    // Whether what a callable is given at a position of its signature may come out of a call of it there: by the result, or by what it may write in an input.
    private static bool Leaves(in OriginPlace place, bool result) => place.Held && (result || place.Written);

    // Pair by the places that the two Types share (PairPositions): a position of either may be with several of the other.
    private void PairPlaces(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        this.placePairs.Clear();
        var agree = this.PairPositions(left, right, behind: false, this.placePairs);
        if (!agree)
        {
            this.placePairs.Clear();
            for (var i = 0; i < this.Positions(left).Length * this.Positions(right).Length; i++)
            {
                this.placePairs.Add(new(i / this.Positions(right).Length, i % this.Positions(right).Length));
            }
        }

        foreach (var (given, taken) in this.placePairs)
        {
            var (a, b) = (this.Positions(left)[given], this.Positions(right)[taken]);
            if (this.PlaceOrigin(a) is { } from && this.PlaceOrigin(b) is { } to)
            {
                pairs.Add(new(from, to, a.Exclusive || b.Exclusive || !agree ? OriginVariance.Invariant : ComposeVariance(variance, a.Variance)));
            }
        }

        this.PairCallables(left, right, variance, pairs);
    }

    // Pair's walk to the Function parts, each two at one variance once, which stand in a Type as its components do; a declared Type's own are at its
    // arguments' positions.
    private void PairCallables(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        if ((!this.HandsFunction(left) && !this.HandsFunction(right)) || !this.metCallables.Add((left.Id, right.Id, variance)))
        {
            return;
        }

        if (left.Kind == BoundTypeKind.Closure && right.Kind == BoundTypeKind.Closure && this.types.ClosureEnvironment(left) is { } own && this.types.ClosureEnvironment(right) is { } its)
        {
            (left, right) = (own, its);
        }

        if (left.Kind == BoundTypeKind.Function && right.Kind == BoundTypeKind.Function && TyCtxt.Inputs(left).Length == TyCtxt.Inputs(right).Length)
        {
            for (var i = 0; i < TyCtxt.Inputs(left).Length; i++)
            {
                this.PairPlaces(TyCtxt.Inputs(left)[i], TyCtxt.Inputs(right)[i], ComposeVariance(variance, OriginVariance.Contravariant), pairs);
            }

            this.PairPlaces(left.Components[1], right.Components[1], variance, pairs);
        }
        else if (left.Kind == right.Kind && ReferenceEquals(left.Symbol, right.Symbol) && left.Components.Count == right.Components.Count)
        {
            for (var i = 0; i < left.Components.Count; i++)
            {
                this.PairCallables(left.Components[i], right.Components[i], ComposeVariance(variance, this.PartVariance(left, i, this, null, default)), pairs);
            }
        }
        else
        {
            foreach (var from in this.CallableOrigins(left))
            {
                foreach (var to in this.CallableOrigins(right))
                {
                    pairs.Add(new(from, to, OriginVariance.Invariant));
                }
            }
        }
    }

    // Whether a Type has a Function part (TyCtxt.HandedCallables).
    private bool HandsFunction(BoundType type)
    {
        foreach (var callable in this.types.HandedCallables(type, out _))
        {
            if (callable.Kind == BoundTypeKind.Function)
            {
                return true;
            }
        }

        return false;
    }

    // Every Origin of a Type and of the signatures of its Function parts.
    private List<BoundOrigin> CallableOrigins(BoundType type)
    {
        var origins = new List<BoundOrigin>();
        Add(type);
        foreach (var callable in this.types.HandedCallables(type, out _))
        {
            if (callable.Kind == BoundTypeKind.Function)
            {
                Array.ForEach(TyCtxt.Inputs(callable), Add);
                Add(callable.Components[1]);
            }
        }

        return origins;

        void Add(BoundType part)
        {
            foreach (ref readonly var place in this.Positions(part))
            {
                if (this.PlaceOrigin(place) is { } origin)
                {
                    origins.Add(origin);
                }
            }
        }
    }

    // SPEC 15.6.4, a body that the call does not see: the nodes of a callable's whole signature, the signatures inside it included, without the
    // Origins that it chooses per call. Where it is a requirement that quantifies Type parameters of its own, an Origin that stands for these alone is
    // each name that the requirement's own Constraints give it, wherever it stands, and no node without one (OwnParameters.Of); and each callable that
    // these Constraints supply is read by the same walk from the other side: the body has what it gives, and leaves a Loan in what it takes. A supplied
    // one that has parameters of its own is such a requirement again: what its Constraints supply, the body gives to it.
    // An Origin of the signature that is no node becomes one; an abstract part that names a per-call Origin is one only where the contract names
    // it. What the body gives the callable may have a part at a meet too. Takers: where a Loan may be left. SPEC 15.6: the
    // environment of a Function Type is Owned (7.7.4), so its signature is no place of its own, and what it takes comes out again only by its result or by what it
    // may write; what a callable inside the signature gives goes to the function called and is neither. Any other callable may keep what it is given, but nothing
    // past a shared layer. At a meet that a Type stores a part at it takes where it does at a slot of the meet, for the part stands where the slots do;
    // the slot may be such a meet itself, of the part around it. A signature past the position limit shows no place, so each node takes what any has.
    private CallableFlow CallableNodes(HandedCallable callable, Func<BoundOrigin, bool, short> node, List<StoredMeet> meets, RetentionView view)
    {
        var (nodes, takers, chosen, past) = (new List<short>(), new List<(short[] Above, short[] Into)>(), new List<BoundOrigin>(), false);
        var keeps = callable.Instance is not { Kind: BoundTypeKind.Function };
        var own = callable.Member is { Types.Length: > 0 } member ? this.types.OwnParametersOf(member, view) : null;
        Show(callable, supplied: false, called: false);
        own?.Callables.ForEach(x => Show(x.Callable, supplied: true, x.Called));
        takers.AddRange(past ? [([], [.. nodes])] : []);
        return new([.. nodes], takers, chosen, own);

        void Show(HandedCallable shown, bool supplied, bool called)
        {
            var functions = this.types.HandedCallables(shown.Signature, out _);
            for (var f = 0; f < functions.Length; f++)
            {
                var (function, inner) = (functions[f], f > 0); // The signature itself is the first.
                if (function.Kind != BoundTypeKind.Function)
                {
                    continue;
                }

                var inputs = TyCtxt.Inputs(function);
                for (var i = 0; i <= inputs.Length; i++)
                {
                    var type = i < inputs.Length ? inputs[i] : function.Components[1];
                    var (first, ends, takes) = (meets.Count, new List<short>(), false);
                    past |= !inner && this.PastPositionLimit(type);
                    foreach (ref readonly var place in this.Positions(type))
                    {
                        if (this.PlaceOrigin(place) is not { } named)
                        {
                            continue;
                        }

                        var leaves = !inner && Leaves(place, i < inputs.Length == called);
                        var taken = inner ? keeps : leaves || (!supplied && keeps && !place.PastShared);
                        takes |= taken;
                        foreach (var origin in own?.Of(named) ?? [named])
                        {
                            if (leaves && !supplied && this.Chooses(origin, callable.Binder, function.Binder) && !chosen.Contains(origin))
                            {
                                chosen.Add(origin);
                            }

                            Add(Stated(origin), taken, ends);
                        }
                    }

                    foreach (var part in own is null ? [] : this.StoredParts(type))
                    {
                        // A part that a Type stores and that names an own parameter: at each of its names, taken where any place of the Type is.
                        foreach (var origin in this.CallableOrigins(part).Where(own.Has).SelectMany(own.Of))
                        {
                            Add(Stated(origin), takes, ends);
                        }
                    }

                    this.AddStoredMeets(type, origin => own?.Has(origin) == true ? (short)-1 : Stated(origin), meets);
                    var stored = meets[first..];
                    takers.AddRange(ends.Select(static x => (new[] { x }, new[] { x })));
                    for (var end = 0; end < ends.Count; end++)
                    {
                        ends.AddRange(stored.Where(x => x.Slots.Contains(ends[end])).Select(static x => x.Node).Except(ends).ToArray());
                    }

                    takers.AddRange(stored.Where(x => Array.Exists(x.Slots, ends.Contains)).Select(static x => (x.Slots, new[] { x.Node })));
                }

                short Stated(BoundOrigin origin)
                {
                    var chosen = this.Chooses(origin, callable.Binder, function.Binder) || (supplied && this.Chooses(origin, shown.Binder, null));
                    return chosen && origin.OwnedType is null ? (short)-1 : node(origin, !chosen);
                }
            }
        }

        void Add(short at, bool taken, List<short> ends)
        {
            if (at >= 0 && !nodes.Contains(at))
            {
                nodes.Add(at);
            }

            if (at >= 0 && taken && !ends.Contains(at))
            {
                ends.Add(at);
            }
        }
    }

    // SPEC 15.6: whether a callable gives a value at an Origin that each call of it chooses. What a callable inside its signature gives goes to the function
    // called and is none. A signature past the position limit is read as one that does.
    private bool Gives(BoundType signature, Koto? binder, Subst? member)
    {
        var inputs = TyCtxt.Inputs(signature);
        for (var i = 0; i <= inputs.Length; i++)
        {
            var type = i < inputs.Length ? inputs[i] : signature.Components[1];
            if (this.PastPositionLimit(type))
            {
                return true;
            }

            foreach (ref readonly var place in this.Positions(type))
            {
                if (Leaves(place, i == inputs.Length) && this.PlaceOrigin(place) is { } origin && !Quantifies(member, origin) && this.Chooses(origin, binder, signature.Binder))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether an Origin of a member's signature stands there for a Type that names one of the member's own Type parameters.
    private static bool Quantifies(Subst? member, BoundOrigin origin)
        => member is not null && origin.OwnedType is { } part && OwnParameters.Names([.. member.Types.ToArray().OfType<BoundType>().Select(static x => x.Symbol!)], part);

    // SPEC 8.2.3, 8.15.1, 15.6.4: the names that `premises`, those of an instance, give the Types which name one of the parameters `own`, over what `signatures`
    // state: an Origin of such a Type, and one at the same place of each Type of its class. They are read from one table (StatedClasses) of the instance, for an
    // argument that it gives may show what no declaration does. Null where the table is not decided, or a stored part is past its bound.
    // - A Type of a class is stated in the view that the contract is read in, and over the class members that name no own parameter: `V is S.Nx.T` and
    //   `S.Nx is N` say `V is N.T`, which no premise need write. Each is one more for a Type, so it ends with the classes; one that grows meets the budget.
    // - The numbers of an instance (TyCtxt.NumberedInstance) keep apart two arguments that a call may have as one, so a projection is also stated over its
    //   Contract without Origins (`alike`), which is no name itself. That is exact: a Type has no two conformances whose references differ in Origins alone
    //   (SPEC 8.9.1, step 4).
    internal List<FlowPair>? OwnNames(List<BoundConstraint> premises, List<BoundType> signatures, HashSet<BindingSymbol> own, RetentionView view)
    {
        var (past, alike, members, names) = (new List<BoundType>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance), new List<BoundType>(), new List<FlowPair>());
        var (stated, classes, read) = (new StatedTypes(this, past), (IdentityClasses?)null, 0);
        premises.ForEach(x => Array.ForEach([x.Subject, x.RequiredType, x.Contract?.Type], type => stated.State(type)));
        signatures.ForEach(x => stated.State(x));
        for (stated.AddParts(); read < stated.Types.Count; stated.AddParts())
        {
            for (; read < stated.Types.Count; read++)
            {
                var (type, depth) = stated.Types[read];
                if (type.IsAbstractType && this.InView(type, view) is var formed && !ReferenceEquals(formed, type))
                {
                    Identify(type, formed);
                    stated.State(formed, depth);
                }

                if (type.Kind == BoundTypeKind.AssociatedProjection && this.types.Rebuild(type, [type.Components[0], .. type.Components.Skip(1).Select(this.types.Erase)], type.Origin, [.. type.OriginArguments]) is var plain && !ReferenceEquals(plain, type))
                {
                    Identify(type, plain);
                    alike.Add(plain);
                }
            }

            classes = read > OriginsAsideBudget || past.Exists(x => OwnParameters.Names(own, x)) ? null : this.StatedClasses(view.Premises!, [.. stated.Types.Select(static x => x.Type).Where(static x => x.IsAbstractType)], premises);
            if (classes is null || (classes.Worst != IdentityClasses.One && !this.IdentityRecorded(view.Premises!)))
            {
                return null; // Premises that only the instance makes contradict each other name nothing. An error of the scope has its record and needs no limit.
            }

            for (var i = 0; i < read; i++)
            {
                if (!stated.Types[i].Type.IsAbstractType)
                {
                    continue; // It is what its parts make it (SPEC 8.2.3, replacement).
                }

                stated.State(Outside(stated.Types[i].Type), stated.Types[i].Depth);
                Members(stated.Types[i].Type).ForEach(x => stated.State(x.IsAbstractType && OwnParameters.Names(own, x) ? null : x, stated.Types[i].Depth));
            }
        }

        foreach (var (type, _) in stated.Types)
        {
            foreach (var member in OwnParameters.Names(own, type) ? Members(type) : [])
            {
                if (type.IsAbstractType)
                {
                    // What stands for a Type stands for all that it stores or its signature says.
                    var held = new List<BoundType>(this.StoredParts(member)) { member }.SelectMany(this.CallableOrigins);
                    names.AddRange(this.CallableOrigins(type).SelectMany(_ => held, static (from, to) => new FlowPair(from, to, OriginVariance.Invariant)));
                }
                else
                {
                    this.Pair(type, member, OriginVariance.Invariant, names);
                }
            }
        }

        return names;

        void Identify(BoundType type, BoundType same) => premises.Add(this.InternConstraint(new(ConstraintKind.TypeIdentity, type, same)));

        // The others of a class, without those that only join two projections.
        List<BoundType> Members(BoundType type)
        {
            members = [];
            classes!.Members(type, members);
            members.RemoveAll(x => ReferenceEquals(x, type) || (alike.Contains(x) && !stated.Seen.Contains(x)));
            return members;
        }

        // A Type over members that name no own parameter, as far as its classes have one.
        BoundType Outside(BoundType type)
        {
            if (!OwnParameters.Names(own, type))
            {
                return type;
            }

            var same = Members(type);
            var form = same.Find(x => !OwnParameters.Names(own, x)) ?? same.Find(static x => !x.IsAbstractType) ?? type;
            var parts = OwnParameters.Names(own, form) ? [.. form.Components.Select(Outside)] : (BoundType[])[.. form.Components];
            return parts.SequenceEqual(form.Components) ? form : this.types.Rebuild(form, parts, form.Origin, [.. form.OriginArguments]);
        }
    }

    // The own Constraints of a requirement as its Subst instantiates them in `scope`, and that its Self conforms to its Contract, which supplies that Contract's.
    internal bool AddOwnPremises(Subst requirement, BindingScope scope, List<BoundConstraint> premises)
    {
        var (own, start) = (this.ConstraintScope(requirement.Target.Declaration), premises.Count);
        var substitution = this.SubstitutionOf(requirement) with { Self = requirement.Self };
        foreach (var fact in ReferenceEquals(own.Owner, requirement.Target.Declaration) && own.Constraints is { } stated ? stated.DeclaredFacts : [])
        {
            premises.Add(this.ContractConstraint(this.SubstituteConstraint(fact, substitution), scope, null));
        }

        premises.AddRange(requirement.Declaring is { Symbol.IsContract: true } contract ? [this.InternConstraint(new(ConstraintKind.Contract, requirement.Self, contract: this.BoundContractReference(contract)))] : []);
        return !premises.Exists(static x => x.HasUnresolved || x.Kind == ConstraintKind.Error);
    }

    // What a Type stores at any depth and a part of it that names no argument, with an abstract part (StatedTypes).
    private IEnumerable<BoundType> StoredParts(BoundType type)
    {
        var stated = new StatedTypes(this, []);
        stated.State(type);
        stated.AddParts();
        return stated.Types.Where(static x => x.Depth > 0).Select(static x => x.Type);
    }

    // Whether each call of a callable chooses an Origin of its signature: one that `binder` or the Function Type `inner` binds, or an abstract part that names one.
    private bool Chooses(BoundOrigin origin, Koto? binder, Koto? inner)
        => origin.OwnedType is { } hidden ? this.ChoosesIn(hidden, binder, inner) : Chosen(origin, binder, inner);

    private bool ChoosesIn(BoundType hidden, Koto? binder, Koto? inner)
    {
        foreach (var origin in this.SummaryOf(hidden).Nodes)
        {
            if (Chosen(origin, binder, inner))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.2.3, 15.2.3 (PLAN G2447): the stored parts of the contract's Types that the view gives a form, for AddFormPremises, with the node of
    // each position of the form: no position of the whole shows an Origin that only the form of a part names.
    private void AddStoredForms(OriginPremiseEnvironment environment, ReadOnlySpan<BoundType> inputs, BoundType result)
    {
        if (!GivesForms(this.retentionViews.Instantiated))
        {
            return;
        }

        this.retentionReached.Clear();
        foreach (var input in inputs)
        {
            this.AddStoredForm(environment, input, 0);
        }

        this.AddStoredForm(environment, result, 0);
    }

    // AddStoredForms' walk: each part of a Type once, those that a declared Type stores besides, to StorageBound of them in a row.
    private void AddStoredForm(OriginPremiseEnvironment environment, BoundType type, int depth)
    {
        if (type.Kind == BoundTypeKind.Closure)
        {
            type = this.ClosureEnvironment(type);
        }

        if (!type.HasAbstractPart || IsCallable(type) || !this.retentionReached.Add(type))
        {
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddStoredForm(environment, type.Components[i], depth);
        }

        if (!AdtDef.IsStruct(type) && !AdtDef.IsEnum(type))
        {
            return;
        }

        if (depth == StorageBound)
        {
            this.retentionPast.Add((type, this.retentionViews.Instantiated.Cases));
            return;
        }

        var start = this.retentionHeld.Count;
        this.StoredHoldings(type, null, this.retentionHeld);
        for (var i = start; i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is not { Step: not HoldStep.Loan, Part: { HasAbstractPart: true } part })
            {
                continue;
            }

            var form = this.InView(part, this.retentionViews.Instantiated);
            if (!ReferenceEquals(form, part))
            {
                this.retentionStoredParts.Add(part);
                foreach (ref readonly var place in this.Positions(form))
                {
                    if (this.PlaceOrigin(place) is { } origin)
                    {
                        this.PremiseNode(environment, origin);
                    }
                }
            }

            this.AddStoredForm(environment, form, depth + 1);
        }

        this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
    }
}

/// <summary>What the declarations alone say of a call's contract (SPEC 15.6.4, stage 1 of a call's graph; PLAN G3008): its nodes, the Origins
/// at the positions of its inputs and its result, `static` among them, and which of them outlives which, so that a Loan at the one may stand at the
/// other after the call (<see cref="Proven"/>).</summary>
internal sealed class ContractFlow
{
    /// <summary>The result, beside the inputs.</summary>
    internal const int Result = -1;

    /// <summary>The graph of a contract whose signature did not form, or is past a storage limit: it has no node.</summary>
    internal static readonly ContractFlow PastStorage = new([], [], new(), [], [], [], []) { State = FlowState.Deep };

    /// <summary>The graph of a contract with more than <see cref="TyCtxt.FlowBound"/> nodes: it has none of them.</summary>
    internal static readonly ContractFlow PastNodes = new([], [], new(), [], [], [], []) { State = FlowState.Limited };

    /// <summary>The graph of a callee without a declaration, which relates nothing: it has no node.</summary>
    internal static readonly ContractFlow None = new([], [], new(), [], [], [], []);

    private readonly BoundType[] types;
    private readonly BoundOrigin[] origins;
    private readonly Dictionary<BoundOrigin, short> index;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly ulong[] outlives;
    private readonly (short Input, short Position, bool Many)[] exclusive;
    private readonly List<ulong> unseen = new(); // StatedUnseen.

    /// <summary>Initializes a new instance of the <see cref="ContractFlow"/> class, whose nodes relate to none but themselves.</summary>
    /// <param name="types">The Type of each input, then the result's.</param>
    /// <param name="origins">Each node's Origin.</param>
    /// <param name="index">Each Origin's node.</param>
    /// <param name="nodes">The node at each position of the inputs, then of the result; -1 for none.</param>
    /// <param name="exits">Whether the call may leave a Loan there, for each of them.</param>
    /// <param name="starts">Where each input's positions begin, the result's last, and their number.</param>
    /// <param name="exclusive">The exclusive positions, the inputs' first, in order, and whether each stands more than once (<see cref="OriginPlace.Many"/>).</param>
    internal ContractFlow(
        BoundType[] types, BoundOrigin[] origins, Dictionary<BoundOrigin, short> index, short[] nodes, bool[] exits, int[] starts, (short Input, short Position, bool Many)[] exclusive)
    {
        (this.types, this.origins, this.index, this.nodes, this.exits, this.starts, this.exclusive) = (types, origins, index, nodes, exits, starts, exclusive);
        this.words = (origins.Length + 63) >> 6;
        this.outlives = new ulong[this.words * origins.Length];
        for (var node = 0; node < origins.Length; node++)
        {
            this.Relate(node, node);
        }
    }

    /// <summary>Gets each node's Origin: a placeholder, an Origin of the callee, or an abstract part's owned atom.</summary>
    internal ReadOnlySpan<BoundOrigin> Origins => this.origins;

    /// <summary>Gets the number of inputs.</summary>
    internal int Inputs => Math.Max(this.starts.Length - 2, 0);

    /// <summary>Gets the rows of <see cref="Proven"/>, for <see cref="Tie"/>.</summary>
    internal ReadOnlySpan<ulong> Rows => this.outlives;

    /// <summary>Gets the number of words that an entry of <see cref="StatedUnseen"/> has, three times a bit for each node.</summary>
    internal int GroupWords => 3 * this.words;

    /// <summary>Gets the number of words that a row of <see cref="Rows"/> has, a bit for each node.</summary>
    internal int Words => this.words;

    /// <summary>Gets what the callables may do that the contract hands its body, or the callee itself, whose own contract no one knows here (SPEC 15.6.4): entries,
    /// each the nodes of one, its group; the nodes to whose meet a Loan must come, none where these are not known; and the nodes that it comes to then. Which
    /// of the group lead to the meet is decided per call.</summary>
    internal ReadOnlySpan<ulong> StatedUnseen => CollectionsMarshal.AsSpan(this.unseen);

    /// <summary>Gets the function, or the Closure's definition, whose contract it is; null for a Function value's.</summary>
    internal BindingSymbol? Callee { get; init; }

    /// <summary>Gets or sets the callables that the contract hands its body, as its Types name them, those whose own contract is known apart, with the
    /// reading they are in, until they are asked for (<see cref="TyCtxt.Handed(ContractFlow)"/>).</summary>
    internal ((Binding.HandedCallable Callable, CallableFlow Places)[] Known, (Binding.HandedCallable Callable, CallableFlow Places)[] Unseen, Binding.RetentionView View)? Unread { get; set; }

    /// <summary>Gets or sets the same, once asked for.</summary>
    internal HandedCall[] Handed { get; set; } = [];

    /// <summary>Gets the Subst the contract is read under, whose arguments stand for the abstract parts that its body names; null for none.</summary>
    internal Subst? Instance { get; init; }

    /// <summary>Gets the nested definitions that a body names, of the graph of what that body forms (<see cref="Mir.MirFormed"/>); none of a contract.</summary>
    internal BindingSymbol[] Named { get; init; } = [];

    /// <summary>Gets the meets at which its Types store a part.</summary>
    internal StoredMeet[] Meets { get; init; } = [];

    /// <summary>Gets or sets what the graph is worth.</summary>
    internal FlowState State { get; set; }

    /// <summary>Adds an entry to a list of them (<see cref="StatedUnseen"/>), unless it brings no node to another, or one of the list says as much.</summary>
    /// <param name="groups">The entries, one after another.</param>
    /// <param name="group">The entry.</param>
    /// <returns>Whether it was added.</returns>
    internal static bool AddGroup(List<ulong> groups, ReadOnlySpan<ulong> group)
    {
        var words = group.Length / 3;
        var (from, to, all) = (0, 0, 0);
        for (var word = 0; word < words; word++)
        {
            from += BitOperations.PopCount(group[word]);
            to += BitOperations.PopCount(group[(2 * words) + word]);
            all += BitOperations.PopCount(group[word] | group[(2 * words) + word]);
        }

        if (from == 0 || to == 0 || all < 2)
        {
            return false;
        }

        for (var start = 0; start < groups.Count; start += group.Length)
        {
            var has = CollectionsMarshal.AsSpan(groups).Slice(start, group.Length);
            var word = 0;
            while (word < group.Length && (word / words == 1 ? group[word] == has[word] : (group[word] & ~has[word]) == 0))
            {
                word++;
            }

            if (word == group.Length)
            {
                return false;
            }
        }

        groups.AddRange(group);
        return true;
    }

    /// <summary>Gets the Type of an input, or the result's; none for a graph without nodes that is past a limit.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <returns>The Type, in the terms of the nodes.</returns>
    internal BoundType Type(int input) => this.types[this.Run(input)];

    /// <summary>Gets an Origin's node.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>The node, or -1.</returns>
    internal int Node(BoundOrigin origin) => this.index.TryGetValue(origin, out var node) ? node : -1;

    /// <summary>Gets the node at each position of an input's Type or the result's, in <see cref="Binding.Positions"/>' order.</summary>
    /// <param name="input">The input, a Closure's or a bounded value's call receiver the first; <see cref="Result"/> for the result.</param>
    /// <returns>The nodes; -1 where the Type names no Origin, so that no Loan stands there. None for a graph without
    /// nodes (<see cref="PastStorage"/>, <see cref="PastNodes"/>), whose <see cref="State"/> its reader asks first.</returns>
    internal ReadOnlySpan<short> Nodes(int input)
    {
        if (this.starts.Length == 0)
        {
            return [];
        }

        var run = this.Run(input);
        return this.nodes.AsSpan(this.starts[run]..this.starts[run + 1]);
    }

    /// <summary>Gets whether a call may leave a Loan at a position (SPEC 15.6.4): each one of the result, and of an input an exclusive one that a
    /// write through the input reaches (<see cref="OriginPlace.Written"/>). What the callee's operation or body stores is not asked: an Array's `append`
    /// makes its value's Origins the elements', so the value has their Loans too.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it may.</returns>
    internal bool Exit(int input, int position) => this.exits[this.starts[this.Run(input)] + position];

    /// <summary>Gets whether the declarations prove that one node outlives another, so that a Loan at the first may stand at the second; each does
    /// itself.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    /// <returns>Whether they do.</returns>
    internal bool Proven(int from, int to) => this.Has(this.outlives, from, to);

    /// <summary>Gets whether an edge is one that a stored meet gives back to a slot of it (<see cref="Meets"/>).</summary>
    /// <param name="from">The node it begins at.</param>
    /// <param name="to">The node it ends at.</param>
    /// <returns>Whether it is.</returns>
    internal bool GivesBack(int from, int to)
    {
        var back = false;
        foreach (var meet in this.Meets)
        {
            back |= meet.Node == from && Array.IndexOf(meet.Slots, (short)to) >= 0;
        }

        return back;
    }

    /// <summary>Gets whether a graph's rows have an edge.</summary>
    /// <param name="rows">The rows, in the form of <see cref="Rows"/>.</param>
    /// <param name="from">The node it begins at.</param>
    /// <param name="to">The node it ends at.</param>
    /// <returns>Whether they have it.</returns>
    internal bool Has(ReadOnlySpan<ulong> rows, int from, int to) => (rows[(from * this.words) + (to >> 6)] & (1UL << to)) != 0;

    /// <summary>Relates one node to another: it outlives it.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    internal void Relate(int from, int to) => this.outlives[(from * this.words) + (to >> 6)] |= 1UL << to;

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>), where each node of its group takes what leads to it.</summary>
    /// <param name="nodes">Its group.</param>
    internal void AddUnseen(short[] nodes) => Array.ForEach(nodes, node => this.AddUnseen(nodes, [node], [node]));

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>).</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    internal void AddUnseen(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into)
    {
        Span<ulong> group = new ulong[this.GroupWords];
        Fill(nodes, group);
        Fill(above, group[this.words..]);
        Fill(into, group[(2 * this.words)..]);
        AddGroup(this.unseen, group);

        static void Fill(ReadOnlySpan<short> nodes, Span<ulong> bits)
        {
            foreach (var node in nodes)
            {
                bits[node >> 6] |= 1UL << node;
            }
        }
    }

    /// <summary>Finds the relations of a call that last (SPEC 15.6): each edge of its graph from one exclusive position of an input or of the result
    /// to another one that is an exit (<see cref="Exit"/>): what stands at the first goes there at the call, and what enters it later goes there too.
    /// Two places that it makes equal are a pair each way, and a position that stands at two places
    /// (<see cref="OriginPlace.Many"/>) is a pair with itself. At a covariant position the call has a value or a Borrow of its own, so nothing
    /// lasts there.</summary>
    /// <param name="rows">Where a Loan may go by the whole graph, closed, in the form of <see cref="Rows"/>.</param>
    /// <param name="ties">What receives the pairs, each once.</param>
    internal void Tie(ReadOnlySpan<ulong> rows, List<FlowTie> ties)
    {
        foreach (var (input, position, many) in this.exclusive)
        {
            foreach (var (other, at, _) in this.exclusive)
            {
                if (this.Exit(other, at) && (many || (input, position) != (other, at)) && this.Nodes(input)[position] is >= 0 and var from && this.Nodes(other)[at] is >= 0 and var to && this.Has(rows, from, to))
                {
                    ties.Add(new(input, position, other, at));
                }
            }
        }
    }

    private int Run(int input) => input < 0 ? this.Inputs : input;
}
