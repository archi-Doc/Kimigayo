// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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

// Owns stage 1 of a call's graph (ContractFlow; SPEC 15.6.4; PLAN G3008): which Origins of a contract outlive which by its declarations alone.
// Input: a contract instantiated by a numbered Subst (TyCtxt.Premises): its inputs and its result in one view, with the callee whose
// declarations state it (null: a Function value, whose signature is all of it) and the Type instance that holds the callee.
// Output: the graph. It asks no body and no MIR, so Binding may read it before one is built.
// Invariants: a node is an Origin at a position; the premises are the ones the callee's body may assume, formed by the members that call
// retention forms them by, in their order (Binding.Retains); each region that numbering leaves among the nodes is read at its value or its
// sources (AddRegionMeet). An edge holds in some Semantics case of the view; a node is placed at `static` by an edge of its own in every one.
// Must not: decide a verdict, read what a callable that is handed over may do (the graph of a call, stage 2, composes those), or relate the
// nodes of a callable that the call does not see: its signature's edges are here, what its body may do besides is the reader's.
public sealed partial class Binding
{
    internal ContractFlow FormContract(FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, RetentionView view)
    {
        var (index, origins, nodes, starts) = (new Dictionary<BoundOrigin, short>(ReferenceEqualityComparer.Instance), new List<BoundOrigin>(), new List<short>(), new int[inputs.Length + 2]);
        var exclusive = new List<(short Input, short Position)>();
        var (exits, symbol) = (new List<bool>(), callee is null ? null : HirTables.Symbol(callee));
        for (var i = 0; i <= inputs.Length; i++)
        {
            foreach (ref readonly var place in this.Positions(i < inputs.Length ? inputs[i] : result))
            {
                if (place.Exclusive)
                {
                    exclusive.Add(((short)(i < inputs.Length ? i : ContractFlow.Result), (short)(nodes.Count - starts[i])));
                }

                exits.Add(i == inputs.Length || (place.Written && !NoStore(symbol, i)));
                if (this.PlaceOrigin(place) is not { Kind: not OriginKind.Static } origin)
                {
                    nodes.Add(-1);
                    continue;
                }

                if (!index.TryGetValue(origin, out var node))
                {
                    index.Add(origin, node = (short)Math.Min(origins.Count, short.MaxValue));
                    origins.Add(origin);
                }

                nodes.Add(node);
            }

            starts[i + 1] = nodes.Count;
        }

        if (origins.Count > TyCtxt.FlowBound)
        {
            return ContractFlow.PastNodes;
        }

        var flow = new ContractFlow([.. origins], [.. nodes], [.. exits], starts, [.. exclusive]);
        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise is asked.
        }

        var use = callee is null ? view.Premises!.Owner : OriginBinder(callee);
        OriginPremiseEnvironment? environment = null;
        try
        {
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

            this.AddStoredForms(environment, inputs, result);
            this.OwnPremises(environment, callee, inputs, result, types?.Declaring);
            this.AddClausePremises(environment, callee is null ? null : use, types);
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
    }

    // The closure of the premises between the nodes `at`, into the graph's rows. A node that is above `static` outlives all: what it leads to is
    // read without that, by the closure that leaves `static` out of its seeds, unless the node is a seed itself (IsTop).
    private static void Relate(OriginPremiseClosure closure, ReadOnlySpan<int> at, ContractFlow flow)
    {
        var (some, all) = (CaseSet(BorrowPattern.All, BorrowPattern.None), CaseSet(BorrowPattern.None, BorrowPattern.None));
        var (end, top) = (closure.Node(BoundOrigin.Static, out _), OriginPremiseRules.Of(OriginPremiseRule.Top));
        var ended = new HashSet<int>();
        for (var edge = 0; edge < closure.EdgeCount; edge++)
        {
            if (closure.Edge(edge) is var (longer, shorter, _, cases) && shorter == end && cases == all)
            {
                ended.Add(longer);
            }
        }

        closure.Close(end, -1, some);
        var above = new bool[at.Length];
        for (var node = 0; node < at.Length; node++)
        {
            above[node] = closure.Reached(at[node]) && !IsTop(closure.Origin(at[node])!);
        }

        for (var to = 0; to < at.Length; to++)
        {
            closure.Close(at[to], -1, some);
            for (var from = 0; from < at.Length; from++)
            {
                if (closure.Reached(at[from]))
                {
                    flow.Relate(from, to, !above[from] && !ended.Contains(at[from]) && !ended.Contains(at[to]));
                }
            }

            if (!above.Contains(true) || ended.Contains(at[to]))
            {
                continue;
            }

            closure.Close(at[to], -1, some, top);
            for (var from = 0; from < at.Length; from++)
            {
                if (above[from] && !ended.Contains(at[from]) && closure.Reached(at[from]))
                {
                    flow.Relate(from, to, leads: true);
                }
            }
        }
    }

    // The Origin at a position: the one that stands there, or the owned atom of the abstract part; null where the Type names none.
    private BoundOrigin? PlaceOrigin(in OriginPlace place) => place.Origin ?? (place.Hidden is { } hidden ? this.OwnedOrigin(hidden) : null);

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
/// at the positions of its inputs and its result, which of them outlives which (<see cref="Proven"/>), and where, so, a Loan at one may stand
/// after the call (<see cref="Leads"/>).</summary>
internal sealed class ContractFlow
{
    /// <summary>The result, beside the inputs.</summary>
    internal const int Result = -1;

    /// <summary>The graph of a contract whose signature did not form, or is past a storage limit: it has no node.</summary>
    internal static readonly ContractFlow PastStorage = new([], [], [], [], []) { State = FlowState.Deep };

    /// <summary>The graph of a contract with more than <see cref="TyCtxt.FlowBound"/> nodes: it has none of them.</summary>
    internal static readonly ContractFlow PastNodes = new([], [], [], [], []) { State = FlowState.Limited };

    private readonly BoundOrigin[] origins;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly ulong[] outlives;
    private readonly ulong[] leads;
    private readonly (short Input, short Position)[] exclusive;

    /// <summary>Initializes a new instance of the <see cref="ContractFlow"/> class, whose nodes relate to none but themselves.</summary>
    /// <param name="origins">Each node's Origin.</param>
    /// <param name="nodes">The node at each position of the inputs, then of the result; -1 for none.</param>
    /// <param name="exits">Whether the call may leave a Loan there, for each of them.</param>
    /// <param name="starts">Where each input's positions begin, the result's last, and their number.</param>
    /// <param name="exclusive">The exclusive positions, the inputs' first, in order.</param>
    internal ContractFlow(BoundOrigin[] origins, short[] nodes, bool[] exits, int[] starts, (short Input, short Position)[] exclusive)
    {
        (this.origins, this.nodes, this.exits, this.starts, this.exclusive) = (origins, nodes, exits, starts, exclusive);
        this.words = (origins.Length + 63) >> 6;
        (this.outlives, this.leads) = (new ulong[this.words * origins.Length], new ulong[this.words * origins.Length]);
        for (var node = 0; node < origins.Length; node++)
        {
            this.Relate(node, node, leads: true);
        }
    }

    /// <summary>Gets each node's Origin: a placeholder, an Origin of the callee, or an abstract part's owned atom.</summary>
    internal ReadOnlySpan<BoundOrigin> Origins => this.origins;

    /// <summary>Gets the number of inputs.</summary>
    internal int Inputs => Math.Max(this.starts.Length - 2, 0);

    /// <summary>Gets the rows of <see cref="Leads"/>, for <see cref="Tie"/>.</summary>
    internal ReadOnlySpan<ulong> Rows => this.leads;

    /// <summary>Gets or sets what the graph is worth.</summary>
    internal FlowState State { get; set; }

    /// <summary>Gets the node at each position of an input's Type or the result's, in <see cref="Binding.Positions"/>' order.</summary>
    /// <param name="input">The input, a Closure's or a bounded value's call receiver the first; <see cref="Result"/> for the result.</param>
    /// <returns>The nodes; -1 where no Loan that ends stands: at `static`, or where the Type names no Origin. None for a graph without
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

    /// <summary>Gets whether a call may leave a Loan at a position (SPEC 15.6.4): each one of the result, and of an input an exclusive one that the
    /// contract stores through, below a shared layer only an open one (<see cref="OriginPlace.Written"/>).</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it may.</returns>
    internal bool Exit(int input, int position) => this.exits[this.starts[this.Run(input)] + position];

    /// <summary>Gets whether the declarations prove that one node outlives another; each does itself.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    /// <returns>Whether they do.</returns>
    internal bool Proven(int from, int to) => this.Has(this.outlives, from, to);

    /// <summary>Gets whether a Loan at one node may stand at another by the declarations: the first outlives the second, and neither is placed
    /// at `static`, which outlives everything and where no Loan that ends stands, nor is the relation by such a place.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node; the same one, unless it is placed at `static`.</param>
    /// <returns>Whether it may.</returns>
    internal bool Leads(int from, int to) => this.Has(this.leads, from, to);

    /// <summary>Relates one node to another: it outlives it.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    /// <param name="leads">Whether a Loan may go from one to the other so.</param>
    internal void Relate(int from, int to, bool leads)
    {
        ref var row = ref this.leads[(from * this.words) + (to >> 6)];
        row = leads ? row | (1UL << to) : row & ~(1UL << to);
        this.outlives[(from * this.words) + (to >> 6)] |= 1UL << to;
    }

    /// <summary>Finds the relations of a call that last (SPEC 15.6): each edge of its graph from one exclusive position of an input or of the result
    /// to another one where the call may leave a Loan (<see cref="Exit"/>). Two places that it makes equal are a pair each way. At a covariant
    /// position the call has a value or a Borrow of its own, so nothing lasts there.</summary>
    /// <param name="rows">Where a Loan may go by the whole graph, closed, in the form of <see cref="Rows"/>.</param>
    /// <param name="ties">What receives the pairs, each once.</param>
    internal void Tie(ReadOnlySpan<ulong> rows, List<FlowTie> ties)
    {
        foreach (var (input, position) in this.exclusive)
        {
            foreach (var (other, at) in this.exclusive)
            {
                if ((input, position) != (other, at) && this.Exit(other, at) && this.Nodes(input)[position] is >= 0 and var from && this.Nodes(other)[at] is >= 0 and var to && this.Has(rows, from, to))
                {
                    ties.Add(new(input, position, other, at));
                }
            }
        }
    }

    private int Run(int input) => input < 0 ? this.Inputs : input;

    private bool Has(ReadOnlySpan<ulong> rows, int from, int to) => (rows[(from * this.words) + (to >> 6)] & (1UL << to)) != 0;
}
