// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a nested body forms (SPEC 15.6.4, 15.6.5; PLAN G3008): which Loans the body of a nested function or a Closure may move from one
// Origin to another, those of the bodies around it among them, which no declaration of it says.
// Input: a validated program's bodies, read in every Semantics case and at every block that the case reaches; stage 1 of the contracts that
// their calls name (TyCtxt.Premises); the relations of a body (TyCtxt.OriginRows), and those that its own judgment refuses (MirProgram.Failed), at which
// nothing passes.
// Output: Of, one graph per definition, in the form that a contract has (ContractFlow), so that stage 2 composes it as it composes a contract's
// (MirContracts): its nodes are the Origins that MIR's Types name in the body, its rows what its values and borrows move, its Handed one call
// each per call, drop and conversion of a callable, and its Meets those of its values' Types; Proven has the body's own relations too, which
// answer its groups in the bodies around (MirContracts.AddRelated), as in the body itself at a call (MirOrigins.Reaches).
// Invariants: a node of a callee's row is a node of that one call, never one of all calls of the callee; an Origin that a signature chooses per
// call is a node of the one flow that shows it; an Origin around the body that only a definition named in it relates has a node too. The walk of
// a body asks no row, so it ends in every cycle of bodies.
// Must not: take a body's relation for what a flow moves, read its Loans, judge a relation, compare Origins as atoms (`let c = b` keeps two names), or decide what an
// unseen callable does: that is a group, which the body that owns the Origins decides.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

/// <summary>What the nested bodies of a program form, until an edit.</summary>
/// <param name="types">The Type context.</param>
/// <param name="cases">Case views of its own, since the analyses' are at the body they judge.</param>
internal sealed class MirFormed(TyCtxt types, MirCases cases)
{
    private readonly MirFlows flows = new(types, cases);
    private readonly MirSteps steps = new(cases);
    private readonly MirReach reach = new();
    private readonly Dictionary<BindingSymbol, Graph> walked = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingSymbol, ContractFlow> formed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BoundType, byte> entered = new(ReferenceEqualityComparer.Instance);
    private readonly List<FlowPair> pairs = new();
    private readonly List<PositionPair> placePairs = new(); // Upcast's.
    private readonly HashSet<NestedCallable> named = new(); // Named's answer.
    private MirStep[] path = [];

    /// <summary>Gets the bodies read so far, each once for every nested body that names it, at any depth.</summary>
    internal int Bodies { get; private set; }

    /// <summary>Forgets every graph: it is another program, or an edit was made.</summary>
    internal void Clear()
    {
        this.walked.Clear();
        this.formed.Clear();
    }

    /// <summary>Gets what a nested body forms.</summary>
    /// <param name="program">The program.</param>
    /// <param name="definition">The nested function or the Closure's definition.</param>
    /// <returns>The graph; one without a node where the body has a record of its own.</returns>
    internal ContractFlow Of(MirProgram program, BindingSymbol definition)
    {
        if (!this.formed.TryGetValue(definition, out var flow))
        {
            var graph = this.Walk(program, definition);
            var reached = new List<BindingSymbol> { definition };
            var known = new HashSet<BindingSymbol>(reached, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < reached.Count; i++)
            {
                this.Bodies++;
                var other = this.Walk(program, reached[i]);
                foreach (var origin in other.Origins.ToArray())
                {
                    graph.Around(origin);
                }

                foreach (var named in other.Named)
                {
                    if (known.Add(named.Definition))
                    {
                        reached.Add(named.Definition);
                    }
                }
            }

            this.formed.Add(definition, flow = graph.Close());
        }

        return flow;
    }

    /// <summary>Gets the nested callables that a body has in a view: the nested functions that it calls where the view reaches, those that are values in it
    /// (SPEC 7.7.4), and the Closures of its locals' Types at any depth but its own.</summary>
    /// <param name="body">The body.</param>
    /// <param name="view">The view.</param>
    /// <returns>The callables, until the next question.</returns>
    internal HashSet<NestedCallable> Named(MirBody body, long view)
    {
        this.named.Clear();
        this.Reach(body, view);
        this.AddNamed(body, this.named);
        return this.named;
    }

    private void Reach(MirBody body, long view)
    {
        _ = cases.Select(body, view);
        this.reach.Clear(body.Blocks.Length);
        this.reach.Walk(body, 0, checks: false, cases);
    }

    private void AddNamed(MirBody body, HashSet<NestedCallable> named)
    {
        for (var local = 0; local < body.Locals.Length; local++)
        {
            foreach (var callable in cases.KnownTypeOf(new MirPlace(local)) is { } type ? types.HandedCallables(type, out _) : default)
            {
                if (callable is { Kind: BoundTypeKind.Closure, Symbol: { } closure } && !ReferenceEquals(closure, body.Key.Decl))
                {
                    // One without an environment has no contract either (TyCtxt.ClosurePremises), which each call that is given it tells.
                    named.Add(new(closure, callable, types.ClosureEnvironment(callable) is { } environment ? cases.Type(environment) : null));
                }
            }
        }

        foreach (var at in this.reach.Postorder)
        {
            ref readonly var block = ref body.Blocks[at];
            if (block.Terminator is { Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Fn, Symbol: { } called } } && types.IsNested(called))
            {
                named.Add(new(called, null, null));
            }
        }

        foreach (ref readonly var constant in body.Consts)
        {
            if (constant is { Kind: MirConstKind.FnItem, Type.Symbol: { } item } && types.IsNested(item))
            {
                named.Add(new(item, null, null));
            }
        }
    }

    private Graph Walk(MirProgram program, BindingSymbol definition)
    {
        if (this.walked.TryGetValue(definition, out var graph))
        {
            return graph;
        }

        var key = new MirDefKey(definition, definition.Declaration is FunctionKoto { IsAnonymous: true } ? MirBodyKind.Closure : MirBodyKind.Fn);
        var body = program[key];
        this.walked.Add(definition, graph = new Graph(types, key, body is null ? null : program.Failed.GetValueOrDefault(body.Ordinal)));
        if (body is not { HasFinding: false, HasConstructionRecord: false })
        {
            return graph; // Its record stands.
        }

        for (var view = 0L; view < MirCases.Count(body); view++)
        {
            this.Reach(body, view);
            this.AddNamed(body, graph.Named);
            this.AddRelations(graph);
            foreach (var block in this.reach.Postorder)
            {
                for (var i = 0; i <= body.Blocks[block].Count; i++)
                {
                    this.At(graph, body, view, block, i);
                }
            }

            for (var local = 0; local < body.Locals.Length; local++)
            {
                if (cases.KnownTypeOf(new MirPlace(local)) is { } type)
                {
                    types.StoredMeets(type, graph.Node, graph.Meets);
                }
            }
        }

        return graph;
    }

    // What the body relates in the selected view: the rows that its own judgment reads (MirOrigins).
    private void AddRelations(Graph graph)
    {
        var rows = types.OriginRows(graph.Key.Body);
        for (var i = 0; i < rows.Rows.Count; i++)
        {
            var row = rows.Rows[i];
            if (row.Cases.In(cases.Borrows()))
            {
                graph.Relate(rows.Atoms[row.Longer].Atom, rows.Atoms[row.Shorter].Atom, row.Equality);
            }
        }
    }

    // The edges of one location: what each of its flows moves.
    private void At(Graph graph, MirBody body, long view, int block, int index)
    {
        ref readonly var data = ref body.Blocks[block];
        graph.Begin(body, view, index < data.Count ? body.Statements[data.Start + index].Source : data.Terminator.Source);
        var flows = this.flows.At(block, index);
        if (index == data.Count && data.Terminator.Kind == MirTerminatorKind.Call)
        {
            this.Call(graph, body, data.Terminator, flows);
            return;
        }

        for (var i = 0; i < flows.Length; i++)
        {
            ref readonly var flow = ref flows[i];
            switch (flow)
            {
                case { Kind: MirFlowKind.Drop, From: { } destroyed }:
                    var visitor = new Destroyed(this, types, graph);
                    this.entered.Clear();
                    _ = MirTypes.Destruction(types, destroyed, cases.View, ref visitor);
                    break;
                case { From: null } or { To: null }:
                    break;
                case { Kind: MirFlowKind.Value, Base: not 0 }:
                    this.Upcast(graph, flow);
                    break;
                case { Kind: MirFlowKind.Value }:
                    this.Between(graph, flow.From, flow.To, OriginVariance.Covariant);
                    break;
                case { Kind: MirFlowKind.Borrow }: // Below an exclusive layer both ways: one node per Origin, though a pointer chosen of two joins them so.
                    this.Between(graph, flow.From, flow.To.Components[0], MirTypes.IsExclusive(flow.To) ? OriginVariance.Invariant : OriginVariance.Covariant);
                    this.Lend(graph, flow, flow.Operand >= 0 ? flows[i + 1].To : null);
                    break;
                case { Kind: MirFlowKind.Fit }:
                    this.Fit(graph, flow.From, flow.To);
                    break;
                default:
                    throw new InvalidOperationException($"No row for the flow {flow.Kind} of `{graph.Key}` (InternalInvariant).");
            }
        }
    }

    // What a Type gives and what one takes, place by place (TyCtxt.Pair).
    private void Between(Graph graph, BoundType from, BoundType to, OriginVariance variance)
    {
        types.Pair(from, to, variance, this.pairs);
        foreach (var (left, right, at) in this.pairs)
        {
            graph.Join(left, right, at);
        }
    }

    // An upcast's payload stands at the base that its target names (MirFlow.Base); its own layers stand where they stood (MirFlows.Pairs).
    private void Upcast(Graph graph, in MirFlow flow)
    {
        if (!this.flows.Pairs(flow, this.placePairs))
        {
            throw new InvalidOperationException($"`{flow.From}` and `{flow.To}` have not the same layers in `{graph.Key}` (InternalInvariant).");
        }

        var given = types.Positions(flow.From);
        var taken = types.Positions(flow.To);
        foreach (var (at, i) in this.placePairs)
        {
            if (at != PositionMap.Static && types.PlaceOrigin(given[at]) is { } from && types.PlaceOrigin(taken[i]) is { } to)
            {
                graph.Join(from, to, taken[i].Exclusive ? OriginVariance.Invariant : taken[i].Variance);
            }
        }
    }

    // SPEC 15.6.2: a borrow lends what each layer lends that its Place passes, from its end outward, to the first shared one, past which nothing
    // is lent again. A pair's value taken by case is lent at the Origin at which it arrives, `arrives`' own, for its Type here names the parent's, which
    // holds the child and gets nothing from it (SPEC 15.6.3); at the parent's where `arrives` shows none that is a node, else no one would have it.
    private void Lend(Graph graph, in MirFlow flow, BoundType? arrives)
    {
        if ((this.Lent(arrives) ?? this.Lent(flow.To)) is not { } lent)
        {
            return;
        }

        for (var i = this.steps.Walk(flow.Source, flow.Operand >= 0, ref this.path) - 1; i >= 0; i--)
        {
            var step = this.path[i];
            if (step.Class is not (MirStepClass.Shared or MirStepClass.Uniq))
            {
                continue;
            }

            if (types.Positions(cases.TypeOf(flow.Source with { Projection = step.Prefix })) is [{ Origin: { } layer }, ..])
            {
                graph.Join(layer, lent, OriginVariance.Covariant);
            }

            if (step.Class == MirStepClass.Shared)
            {
                return;
            }
        }
    }

    // The Origin of a Type's own outer layer; null where it shows none, or `static`, which is no node.
    private BoundOrigin? Lent(BoundType? type)
        => type is not null && types.Positions(type) is [{ Origin: { Kind: not OriginKind.Static } lent, Hidden: null }, ..] ? lent : null;

    // A callable taken as a Function Type is that callable called at the Function Type's inputs and result.
    private void Fit(Graph graph, BoundType callable, BoundType function)
    {
        var contract = types.Premises(callable, function, graph.Key.Decl, cases.View);
        var inputs = TyCtxt.Inputs(function);
        var places = new List<HandedPlace>();
        for (var i = 0; i < inputs.Length && !contract.Origins.IsEmpty; i++)
        {
            types.Meet(inputs[i], contract.Type(i + contract.Inputs - inputs.Length), OriginVariance.Covariant, contract, graph.Node, places);
        }

        if (!contract.Origins.IsEmpty)
        {
            types.Meet(function.Components[1], contract.Type(ContractFlow.Result), OriginVariance.Contravariant, contract, graph.Node, places);
        }

        graph.Add(contract, types.BehindContract(null, null, callable, cases.View), places, []);
    }

    private void Call(Graph graph, MirBody body, in MirTerminator call, ReadOnlySpan<MirFlow> flows)
    {
        if (MirContracts.Contract(types, cases, body, call) is not { } contract)
        {
            return;
        }

        var places = new List<HandedPlace>();
        var ran = false;
        foreach (ref readonly var flow in flows)
        {
            ran |= flow.Kind == MirFlowKind.Call;
            if (contract.Origins.IsEmpty || flow is not { From: { } from, To: { } to })
            {
                continue;
            }

            if (ran)
            {
                types.Meet(to, contract.Type(MirContracts.Output(call)), OriginVariance.Contravariant, contract, graph.Node, places);
            }
            else if (MirContracts.Input(contract, call, flow.Operand) is { } input)
            {
                types.Meet(from, contract.Type(input), OriginVariance.Covariant, contract, graph.Node, places);
            }
        }

        // SPEC 15.6: a call passes no Loan into a value of a hidden part that stands in an argument only behind a shared layer, as a body that the call is judged in reads it (MirBorrows.AddEnd).
        for (var i = 0; i < places.Count; i++)
        {
            places[i] = places[i] with { Taken = places[i].Taken && contract.Leaves(places[i].Own) };
        }

        var callable = call.Callee.Kind == MirCalleeKind.Value ? cases.TypeOf(call.Operand) : null;
        var behind = types.BehindContract(call.Callee.Symbol, call.Callee.Subst, callable, cases.View);
        graph.Add(contract, behind, places, graph.Refuses ? graph.Leave(contract, behind, places) : [], callable);

        // An operand that an intrinsic retains beside its declaration stands in its result (MirContracts.Retained).
        if (call.Callee is { Kind: MirCalleeKind.Intrinsic, Arg: var id } && MirDescriptors.Of((IntrinsicId)id).Retained is >= 0 and var retained &&
            cases.KnownTypeOf(body.Operands[call.Start + retained]) is { } held && cases.KnownTypeOf(call.Place) is { } result)
        {
            this.Between(graph, MirContracts.Retained(held).Components[0], result.Components[0], OriginVariance.Covariant);
            if (types.PlaceOrigin(types.Positions(held)[0]) is { } own && types.PlaceOrigin(types.Positions(result)[0]) is { } slice)
            {
                graph.Join(own, slice, OriginVariance.Covariant);
            }
        }
    }

    // One part of a destroyed value: whether the walk stops there. A library `drop` moves nothing between the Origins of what it destroys
    // (MirTypes.LibraryDrop).
    private bool Destroy(Graph graph, BoundType type, int depth)
    {
        var owner = graph.Key.Decl;
        if (!MirTypes.LibraryDrop(type) && AdtDef.DestructorSymbol(type) is { } destructor)
        {
            var subst = types.Synthesized(destructor, type, [], []);
            var contract = types.Premises(destructor, subst, owner, cases.View);
            var places = new List<HandedPlace>();
            if (!contract.Origins.IsEmpty)
            {
                types.Meet(type, contract.Type(0).Components[0], OriginVariance.Invariant, contract, graph.Node, places);
            }

            graph.Add(contract, types.BehindContract(destructor, subst, null, cases.View), places, []);
            var visitor = new Destroyed(this, types, graph);
            return MirTypes.Parts(types, type, cases.View, ref visitor, depth);
        }

        if (type.Kind == BoundTypeKind.Semantics && MirTypes.SealedPayload(type, types, owner) is { } payload)
        {
            var visitor = new Destroyed(this, types, graph);
            return MirTypes.Destruction(types, payload, cases.View, ref visitor, depth + 1);
        }

        var erased = type.Kind == BoundTypeKind.Semantics ? type.Components[0] : type;
        if (erased.IsAbstract && !types.Copies(owner).Copy(erased))
        {
            graph.Group(types.Positions(erased));
        }

        return false;
    }

    // One nested body's graph while it is made: each Origin that the view of the body classes is one node; any other, which a signature in one of
    // the flow's Types chooses per call, is a node of that one flow (Begin). A relation in `failed` (MirProgram.Failed) passes nothing.
    private sealed class Graph(TyCtxt types, MirDefKey key, Dictionary<(int Longer, int Shorter), ulong>? failed)
    {
        private readonly Dictionary<BoundOrigin, short> index = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<BoundOrigin, short> chosen = new(ReferenceEqualityComparer.Instance);
        private readonly List<(short From, short To)> edges = new();
        private readonly List<(short From, short To)> relations = new();
        private readonly List<short[]> groups = new();
        private ulong view; // The view that the location is read in, a bit.
        private SourceRef? site; // Where the location's relations are asked for; none where none of the body fails.

        internal MirDefKey Key => key;

        internal bool Refuses => this.site is not null;

        internal List<BoundOrigin> Origins { get; } = new();

        internal List<HandedCall> Calls { get; } = new();

        internal List<StoredMeet> Meets { get; } = new();

        internal HashSet<NestedCallable> Named { get; } = new();

        internal FlowState State { get; set; }

        // The next location. A default's copy has no relation of its own: they are its template's.
        internal void Begin(MirBody body, long view, SourceInfo source)
        {
            this.chosen.Clear();
            (this.view, this.site) = (1UL << (int)view, failed is null || body.Inlining(source.Scope) >= 0 ? null : body.Subject(source));
        }

        // The places of a call without those at which the relation between the caller's Origin and what the contract's stands for at the call fails, and
        // the pairs of the contract's own Origins between which it does.
        internal (short From, short To)[] Leave(ContractFlow contract, in (BoundType? Closure, Subst? Subst) behind, List<HandedPlace> places)
        {
            var stands = new BoundOrigin?[contract.Origins.Length];
            for (var own = 0; own < stands.Length; own++)
            {
                stands[own] = contract.Origins[own] is { Operands.Count: 0 } origin ? types.OriginBehind(origin, behind) : null;
            }

            for (var i = places.Count - 1; i >= 0; i--)
            {
                var (node, own, given, taken, _) = places[i];
                if (stands[own] is not { } there)
                {
                    continue;
                }

                var here = this.Origins[node];
                places[i] = new(node, own, given && this.Holds(here, there), taken && this.Holds(there, here));
                for (var o = 0; given && !places[i].Given && o < here.Operands.Count; o++)
                {
                    if (!this.Fails(here.Operands[o], there))
                    {
                        places.Add(new(this.Node(here.Operands[o]), own, Given: true, Taken: false));
                    }
                }

                if (taken && !places[i].Taken)
                {
                    this.Pass(there, here);
                }
            }

            var failed = new List<(short From, short To)>();
            for (var from = 0; from < stands.Length; from++)
            {
                for (var to = 0; to < stands.Length; to++)
                {
                    if (from != to && stands[from] is { } longer && stands[to] is { } shorter && !this.Holds(longer, shorter))
                    {
                        failed.Add(((short)from, (short)to));
                    }
                }
            }

            return [.. failed];
        }

        // A call: the places where its contract meets the Types of this body, and each Origin of this body or of one around it that one of the contract is or
        // stands for (TyCtxt.OriginBehind), which no operand and no result has to name (a callable's signature, a nested function's, a Type argument), and
        // which takes where ContractFlow.Leaves says.
        internal void Add(ContractFlow contract, in (BoundType? Closure, Subst? Subst) behind, List<HandedPlace> places, (short From, short To)[] failed, BoundType? callable = null)
        {
            for (var i = 0; i < contract.Origins.Length; i++)
            {
                var own = contract.Origins[i];
                var there = own.Operands.Count == 0 && types.OriginBehind(own, behind) is { } given ? given : own;
                if (this.Stays(there, ReferenceEquals(own, there) ? contract.Callee : null) && this.Node(there) is >= 0 and var node)
                {
                    places.Add(new(node, (short)i, Given: true, Taken: contract.Leaves(i)));
                }
            }

            this.Calls.Add(new(contract, [.. places], failed, ContractFlow.ParameterOf(callable)));
        }

        // An Origin of another definition's body, where it stands around this one.
        internal void Around(BoundOrigin origin)
        {
            if (this.Stays(origin, null))
            {
                _ = this.Node(origin);
            }
        }

        internal void Relate(BoundOrigin longer, BoundOrigin shorter, bool equality)
        {
            this.Around(longer);
            this.Around(shorter);
            if (this.index.TryGetValue(longer.Content, out var from) && this.index.TryGetValue(shorter.Content, out var to))
            {
                this.relations.Add((from, to));
                if (equality)
                {
                    this.relations.Add((to, from));
                }
            }
        }

        // No node for `static`: a relation into it that fails passes no Loan (SPEC 15.6.5), and none is judged here. One that a premise proves is not seen.
        internal short Node(BoundOrigin origin)
        {
            if (origin.Kind == OriginKind.Static)
            {
                return -1;
            }

            origin = origin.Content;
            var own = this.Stays(origin, null) ? this.index : this.chosen;
            if (own.TryGetValue(origin, out var node))
            {
                return node;
            }

            own.Add(origin, node = (short)Math.Min(this.Origins.Count, short.MaxValue));
            this.Origins.Add(origin);
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.Node(origin.Operands[i]) is >= 0 and var operand)
                {
                    this.edges.Add((operand, node)); // SPEC 15.3.6: what stands at an operand of a meet stands at the meet.
                }
            }

            return node;
        }

        internal void Join(BoundOrigin left, BoundOrigin right, OriginVariance variance)
        {
            var from = this.Node(left);
            var to = this.Node(right);
            if (from < 0 || to < 0 || from == to)
            {
                return;
            }

            if (variance != OriginVariance.Contravariant)
            {
                this.Pass(left, right);
            }

            if (variance != OriginVariance.Covariant)
            {
                this.Pass(right, left);
            }
        }

        // The places of a part that a body no one knows here is given.
        internal void Group(ReadOnlySpan<OriginPlace> places)
        {
            var nodes = new List<short>();
            foreach (ref readonly var place in places)
            {
                if (types.PlaceOrigin(place) is { } origin && this.Node(origin) is >= 0 and var node && !nodes.Contains(node))
                {
                    nodes.Add(node);
                }
            }

            if (nodes.Count > 1)
            {
                this.groups.Add([.. nodes]);
            }
        }

        internal ContractFlow Close()
        {
            var count = this.Origins.Count;
            if (count > TyCtxt.FlowBound)
            {
                return ContractFlow.PastNodes;
            }

            var words = (count + 63) >> 6;
            var rows = new ulong[count * words];
            var flow = new ContractFlow([], [.. this.Origins], this.index, [], [], [0, 0], [])
            {
                Former = key.Decl, Meets = [.. this.Meets], Named = [.. this.Named], Handed = [.. this.Calls], State = this.State,
            };
            Tell(this.edges, flow.Relate);
            Tell(this.relations, flow.Prove);
            this.groups.ForEach(flow.AddUnseen);
            return flow;

            void Tell(List<(short From, short To)> told, Action<int, int> say)
            {
                foreach (var (from, to) in told)
                {
                    rows[(from * words) + (to >> 6)] |= 1UL << to;
                }

                ContractFlow.Close(rows, count);
                for (var from = 0; from < count; from++)
                {
                    for (var to = 0; to < count; to++)
                    {
                        if (from == to || flow.Has(rows, from, to))
                        {
                            say(from, to);
                        }
                    }
                }
            }
        }

        // The edge of a relation; of one that fails for an operand of a meet, the edge of each other operand (SPEC 15.3.6).
        private void Pass(BoundOrigin longer, BoundOrigin shorter)
        {
            if (this.Holds(longer, shorter))
            {
                this.edges.Add((this.Node(longer), this.Node(shorter)));
                return;
            }

            for (var i = 0; i < longer.Operands.Count; i++)
            {
                if (!this.Fails(longer.Operands[i], shorter))
                {
                    this.edges.Add((this.Node(longer.Operands[i]), this.Node(shorter)));
                }
            }
        }

        // Whether nothing fails of the relation `longer outlives shorter`, for no operand of a meet either.
        private bool Holds(BoundOrigin longer, BoundOrigin shorter)
        {
            var holds = !this.Fails(longer, shorter);
            for (var i = 0; holds && this.Refuses && i < longer.Operands.Count; i++)
            {
                holds = !this.Fails(longer.Operands[i], shorter);
            }

            return holds;
        }

        // Whether the body's own judgment refuses that `longer` outlives `shorter` (SPEC 15.6.5). A hidden part's Origin, or one that a signature chooses
        // per call, is an end of no relation there.
        private bool Fails(BoundOrigin longer, BoundOrigin shorter)
            => this.site is { } at && this.IsEnd(longer) && this.IsEnd(shorter) &&
                (failed!.GetValueOrDefault((types.OriginAtom(key.Body, longer, at), types.OriginAtom(key.Body, shorter, at))) & this.view) != 0;

        private bool IsEnd(BoundOrigin origin) => origin.OwnedType is null && this.Stays(origin, null);

        // Whether an Origin is one of this body or of one around it, or a hidden part's, not one that a signature chooses per call.
        // A callee's own is none, also where the callee is this body's function.
        private bool Stays(BoundOrigin origin, BindingSymbol? callee) => origin.OwnedType is not null || !types.IsCalleeOrigin(origin, callee, key.Body);
    }

    // What a destruction runs (SPEC 16.3): each `drop` body is one call with the part as its receiver's referent; an erased one is not seen.
    private readonly ref struct Destroyed(MirFormed owner, TyCtxt types, Graph graph) : IMirDestruction
    {
        public bool First(BoundType type, int depth) => MirDepths.Enter(owner.entered, type, depth);

        public bool Visit(BoundType type, int depth) => owner.Destroy(graph, type, depth);

        public bool Deep(BoundType type)
        {
            MirDepths.Meet(owner.entered, type);
            graph.State = types.Positions(type).Length > 0 ? FlowState.Deep : graph.State; // A part without a position holds no Loan.
            return false;
        }
    }
}
