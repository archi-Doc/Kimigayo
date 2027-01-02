// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a nested body forms (SPEC 15.6.4, 15.6.5; PLAN G3008): which Loans the body of a nested function or a Closure may move from one
// Origin to another, those of the bodies around it among them, which no declaration of it says.
// Input: a validated program's bodies, read in every Semantics case and at every block that the case reaches; stage 1 of the contracts that
// their calls name (TyCtxt.Premises); the relations of a body (TyCtxt.OriginRows), and those that its own judgment refuses (MirProgram.Failed), at which
// nothing passes.
// Output: Of, one graph per definition, in the form that a contract has (ContractFlow), so that stage 2 composes it as it composes a contract's
// (MirContracts): its nodes are the Origins that MIR's Types name in the body, one for each value that has it, its rows what its values and
// borrows move, its Handed one call each per call and drop, with the names that the call gives the contract's Origins, its Meets those of its values' Types,
// and its Relations what the body itself relates; what the bodies in it relate its row has (ContractRow.Relate).
// Invariants: a node belongs to a value (Holder): two locals whose Types name one Origin have a node each, and only what the body moves relates the two;
// what the body is given, what it gives back and what stands around it are at the node of the name. A node of a callee's row is a node of that one call,
// never one of all calls of the callee; an Origin that a signature chooses per call is a node of the one flow that shows it; a name around the body that
// only a definition named in it has has a node too. The walk of a body asks no row, so it ends in every cycle of bodies.
// Must not: take a body's relation for what a flow moves, read its Loans, judge a relation, compare Origins as atoms (`let c = b` keeps two names), take a premise of the body for
// what it brings (SPEC 15.6.4), or decide what an unseen callable does: that is a group, asked at the names that the call gives both its ends by the body that has them.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

/// <summary>What the nested bodies of a program form, until an edit.</summary>
/// <param name="types">The Type context.</param>
/// <param name="cases">Case views of its own, since the analyses' are at the body they judge.</param>
internal sealed class MirFormed(TyCtxt types, MirCases cases)
{
    private const int Name = 0; // The holder of what a name of the body means: its inputs', its result's and the bodies' around it. A local's is the local.
    private const int Here = -1; // That of a value that no Place has, of its location alone.

    private readonly MirFlows flows = new(types, cases);
    private readonly MirSteps steps = new(cases);
    private readonly MirReach reach = new();
    private readonly Dictionary<BindingSymbol, Graph> walked = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingSymbol, ContractFlow> formed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BoundType, byte> entered = new(ReferenceEqualityComparer.Instance);
    private readonly List<PositionPair> placePairs = new();
    private readonly HashSet<NestedCallable> named = new(); // Named's answer.
    private readonly Dictionary<BoundOrigin, int> numbers = new(ReferenceEqualityComparer.Instance);
    private MirStep[] path = [];
    private int[] holders = []; // Of each local (Holder).

    /// <summary>Gets the bodies read so far, each once for every nested body that names it, at any depth.</summary>
    internal int Bodies { get; private set; }

    /// <summary>Gets the names that calls ask their groups at (<see cref="HandedCall.Names"/>), by number, from 1.</summary>
    internal List<BoundOrigin> Names { get; } = [BoundOrigin.Static];

    /// <summary>Forgets every graph: it is another program, or an edit was made.</summary>
    internal void Clear()
    {
        this.walked.Clear();
        this.formed.Clear();
        this.numbers.Clear();
        this.Names.RemoveRange(1, this.Names.Count - 1);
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
                graph.Around(other);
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
        this.ReadHolders(body);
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
                    named.Add(new(closure, callable, types.ClosureEnvironment(callable) is { } environment ? cases.Type(environment) : null, this.Holder(new MirPlace(local))));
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
        this.walked.Add(definition, graph = new Graph(types, this.NumberOf, key, body is null ? null : program.Failed.GetValueOrDefault(body.Ordinal)));
        if (body is not { HasFinding: false, HasConstructionRecord: false })
        {
            return graph; // Its record stands.
        }

        this.ReadHolders(body);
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
                    types.StoredMeets(type, graph.In(this.Holder(new MirPlace(local))), graph.Meets);
                }
            }

            if (this.reach.Postorder is [var last, ..])
            {
                graph.Read(body.Subject(body.Blocks[last].Terminator.Source)); // Where the initializer of no local is around.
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

        var taker = index < data.Count ? this.Holder(body.Statements[data.Start + index].Place) : Here; // Of what an rvalue makes on its way there too.
        for (var i = 0; i < flows.Length; i++)
        {
            ref readonly var flow = ref flows[i];
            var from = flow.Operand < 0 && flow.Kind == MirFlowKind.Value ? taker : this.Giver(body, flow);
            switch (flow)
            {
                case { Kind: MirFlowKind.Drop, From: { } destroyed }:
                    var visitor = new Destroyed(this, types, graph, from);
                    this.entered.Clear();
                    _ = MirTypes.Destruction(types, destroyed, cases.View, ref visitor);
                    break;
                case { From: null } or { To: null }:
                    break;
                case { Kind: MirFlowKind.Value }:
                    this.Between(graph, flow, from, taker);
                    break;
                case { Kind: MirFlowKind.Borrow }:
                    this.Between(graph, flow, from, taker);
                    this.Lend(graph, flow, taker, flow.Operand >= 0 ? flows[i + 1].To : null);
                    break;
                case { Kind: MirFlowKind.Fit }:
                    break; // The callable is one that the body has (Named), and a call of the Function value is a group's.
                default:
                    throw new InvalidOperationException($"No row for the flow {flow.Kind} of `{graph.Key}` (InternalInvariant).");
            }
        }
    }

    // A flow whose two ends are not one form would lose a Loan without a word, as in a body that is judged (MirBorrows.Agree); a Never value arrives nowhere.
    private void Between(Graph graph, in MirFlow flow, int giver, int taker)
    {
        if (!this.flows.Pairs(flow, this.placePairs) && !ReferenceEquals(flow.From, BoundType.Never))
        {
            throw new InvalidOperationException($"A flow of {graph.Key} from `{flow.From}` to `{flow.To}` is no flow of one form (InternalInvariant).");
        }

        this.Between(graph, flow.From!, giver, flow.To!, taker);
    }

    // What a Type gives and what one takes, by the pairs of positions: both ways where others can write, as a body that is judged reads it (MirBorrows.Reaching).
    private void Between(Graph graph, BoundType from, int giver, BoundType to, int taker)
    {
        var given = types.Positions(from);
        var taken = types.Positions(to);
        foreach (var (at, i) in this.placePairs)
        {
            if (at != PositionMap.Static && types.PlaceOrigin(given[at]) is { } left && types.PlaceOrigin(taken[i]) is { } right)
            {
                graph.Join(left, giver, right, taker, this.Exclusive(graph, taken[i]) ? OriginVariance.Invariant : OriginVariance.Covariant);
            }
        }
    }

    private bool Exclusive(Graph graph, in OriginPlace at) => graph.Copies.Exclusive(at);

    // Where a Type of the body meets a contract's input or its result, position by position.
    private void Meet(Graph graph, BoundType type, int holder, ContractFlow contract, int input, List<HandedPlace> places)
    {
        this.placePairs.Clear();
        _ = types.PairPositions(contract.Type(input), type, behind: false, this.placePairs);
        var there = types.Positions(type);
        foreach (var (own, at) in this.placePairs)
        {
            if (contract.Nodes(input)[own] is >= 0 and var node && types.PlaceOrigin(there[at]) is { } origin && graph.Node(origin, holder) is >= 0 and var here)
            {
                places.Add(new(here, node, Given: input >= 0 || this.Exclusive(graph, there[at]), Taken: contract.Exit(input, own)));
            }
        }
    }

    // Whose the Origins of a Place's Type are: a local's, or, of an input, the result and a `static`, the ones that their names mean.
    private int Holder(MirPlace place) => place.Root < 0 ? Name : this.holders[place.Root];

    // A temporary that is a reference on its way has the holder of what it is first read from, so that a long body keeps few nodes: two that share one are only read as one.
    private void ReadHolders(MirBody body)
    {
        MirDataflow.Grow(ref this.holders, body.Locals.Length);
        for (var i = 0; i < body.Locals.Length; i++)
        {
            this.holders[i] = body.Locals[i].Kind is MirLocalKind.Return or MirLocalKind.Arg ? Name : i;
        }

        foreach (ref readonly var statement in body.Statements)
        {
            if (statement is { Kind: MirStatementKind.Assign, Place: { Root: > 0 and var made, Projection: 0 } } && this.holders[made] == made && body.Locals[made] is { Kind: MirLocalKind.Temp, Type.Kind: BoundTypeKind.Semantics })
            {
                this.holders[made] = statement.Rvalue.Kind switch
                {
                    MirRvalueKind.Ref => this.Holder(statement.Rvalue.Place),
                    MirRvalueKind.Use when body.Operands[statement.Rvalue.Start] is { Kind: not MirOperandKind.Const } operand => this.Holder(operand.Place),
                    _ => made,
                };
            }
        }
    }

    private int Giver(MirBody body, in MirFlow flow)
        => flow.Operand >= 0 && body.Operands[flow.Operand].Kind == MirOperandKind.Const ? Here : this.Holder(flow.Source);

    // SPEC 15.6.2: a borrow lends what each layer lends that its Place passes, from its end outward, to the first shared one, past which nothing
    // is lent again. A pair's value taken by case is lent at the Origin at which it arrives, `arrives`' own, for its Type here names the parent's, which
    // holds the child and gets nothing from it (SPEC 15.6.3); at the parent's where `arrives` shows none that is a node, else no one would have it.
    private void Lend(Graph graph, in MirFlow flow, int taker, BoundType? arrives)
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
                graph.Join(layer, this.Holder(flow.Source), lent, taker, OriginVariance.Covariant);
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
                this.Meet(graph, to, this.Holder(call.Place), contract, MirContracts.Output(call), places);
            }
            else if (MirContracts.Input(contract, call, flow.Operand) is { } input)
            {
                this.Meet(graph, from, this.Giver(body, flow), contract, input, places);
            }
        }

        var callable = call.Callee.Kind == MirCalleeKind.Value ? cases.TypeOf(call.Operand) : null;
        var behind = types.BehindContract(call.Callee.Symbol, call.Callee.Subst, callable, cases.View);
        graph.Add(contract, behind, places, graph.Refuses ? graph.Leave(contract, behind, places) : [], callable);

        // An operand that an intrinsic retains beside its declaration stands in its result (MirContracts.Retained).
        if (call.Callee is { Kind: MirCalleeKind.Intrinsic, Arg: var id } && MirDescriptors.Of((IntrinsicId)id).Retained is >= 0 and var retained &&
            cases.KnownTypeOf(body.Operands[call.Start + retained]) is { } held && cases.KnownTypeOf(call.Place) is { } result)
        {
            var giver = this.Holder(body.Operands[call.Start + retained].Place);
            var taker = this.Holder(call.Place);
            var elements = MirContracts.Retained(held).Components[0];
            var slots = result.Components[0];
            this.placePairs.Clear();
            _ = types.PairPositions(elements, slots, behind: false, this.placePairs);
            this.Between(graph, elements, giver, slots, taker);
            if (types.PlaceOrigin(types.Positions(held)[0]) is { } own && types.PlaceOrigin(types.Positions(result)[0]) is { } slice)
            {
                graph.Join(own, giver, slice, taker, OriginVariance.Covariant);
            }
        }
    }

    // One part of a destroyed value: whether the walk stops there. A library `drop` moves nothing between the Origins of what it destroys
    // (MirTypes.LibraryDrop).
    private bool Destroy(Graph graph, BoundType type, int holder, int depth)
    {
        var owner = graph.Key.Decl;
        var visitor = new Destroyed(this, types, graph, holder);
        if (!MirTypes.LibraryDrop(type) && AdtDef.DestructorSymbol(type) is { } destructor)
        {
            var subst = types.Synthesized(destructor, type, [], []);
            var contract = types.Premises(destructor, subst, owner, cases.View);
            var places = new List<HandedPlace>();
            if (!contract.Origins.IsEmpty)
            {
                types.Meet(type, contract.Type(0).Components[0], OriginVariance.Invariant, contract, graph.In(holder), places);
            }

            graph.Add(contract, types.BehindContract(destructor, subst, null, cases.View), places, []);
            return MirTypes.Parts(types, type, cases.View, ref visitor, depth);
        }

        if (type.Kind == BoundTypeKind.Semantics && MirTypes.SealedPayload(type, types, owner) is { } payload)
        {
            return MirTypes.Destruction(types, payload, cases.View, ref visitor, depth + 1);
        }

        return false; // A `drop` that no one sees moves what stands in the part, and that stands at each Origin which the part names (SPEC 15.2.3); to what the part is made of the callable leads that made it.
    }

    private int NumberOf(BoundOrigin origin)
    {
        if (!this.numbers.TryGetValue(origin, out var number))
        {
            this.numbers.Add(origin, number = this.Names.Count);
            this.Names.Add(origin);
        }

        return number;
    }

    // One nested body's graph while it is made: each Origin that the view of the body classes is one node; any other, which a signature in one of
    // the flow's Types chooses per call, is a node of that one flow (Begin). A relation in `failed` (MirProgram.Failed) passes nothing.
    private sealed class Graph(TyCtxt types, Func<BoundOrigin, int> number, MirDefKey key, Dictionary<(int Longer, int Shorter), ulong>? failed)
    {
        private readonly Dictionary<(BoundOrigin Origin, int Holder), short> index = new();
        private readonly List<(short From, short To)> edges = new();
        private readonly Dictionary<BoundOrigin, int> atoms = new(ReferenceEqualityComparer.Instance);
        private readonly List<(int From, int To)> relations = new();
        private ulong view; // The view that the location is read in, a bit.
        private int here; // The holder of what the location alone has, below 0.
        private SourceRef? site; // Where the location's relations are asked for; none where none of the body fails.

        internal MirDefKey Key => key;

        internal TyCtxt.CopyFacts Copies { get; } = types.Copies(key.Decl);

        internal bool Refuses => this.site is not null;

        internal List<BoundOrigin> Origins { get; } = new();

        internal List<int> Holders { get; } = new();

        internal List<HandedCall> Calls { get; } = new();

        internal List<StoredMeet> Meets { get; } = new();

        internal HashSet<NestedCallable> Named { get; } = new();

        internal FlowState State { get; set; }

        // The next location. A default's copy has no relation of its own: they are its template's.
        internal void Begin(MirBody body, long view, SourceInfo source)
        {
            this.here--;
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
                var (node, own, given, taken) = places[i];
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
                        places.Add(new(this.Node(here.Operands[o], this.Holders[node]), own, Given: true, Taken: false));
                    }
                }

                if (taken && !places[i].Taken)
                {
                    this.Pass(there, this.Holders[node], here, this.Holders[node]);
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
        // stands for (TyCtxt.OriginBehind), which no operand and no result has to name (a callable's signature, a nested function's, a Type argument). What comes to
        // a named Origin the body that owns it decides, wherever the contract has it; a hidden part takes only where the call may leave a Loan in a value of it.
        internal void Add(ContractFlow contract, in (BoundType? Closure, Subst? Subst) behind, List<HandedPlace> places, (short From, short To)[] failed, BoundType? callable = null)
        {
            var names = new short[contract.Origins.Length];
            Array.Fill(names, (short)-1);
            var by = ContractFlow.ParameterOf(callable);
            var handed = ContractFlow.IsOwn(key.Decl, by); // This body's contract hands it the callable and has a node for each Origin of its signature: what it does there is done there (SPEC 15.6.4).
            for (var i = 0; i < names.Length; i++)
            {
                var own = contract.Origins[i];
                if (own.Operands.Count > 0 || (types.OriginBehind(own, behind) ?? own) is not { Kind: not OriginKind.Static } there || !this.Stays(there, ReferenceEquals(own, there) ? contract.Callee : null))
                {
                    continue;
                }

                names[i] = handed || types.IsAround(there, key.Decl!) || (own.OwnedType is null && !Binding.IsLocalRegion(there)) ? this.Node(there, Name) : (short)-1;
                if (handed)
                {
                    places.Add(new(names[i], (short)i, Given: true, Taken: true));
                }
            }

            this.Calls.Add(new(contract, [.. places], failed, by, names));
        }

        // An Origin of another definition's body, where it stands around this one.
        internal void Around(Graph other)
        {
            foreach (var (origin, holder) in other.index.Keys.ToArray())
            {
                if (holder == Name && this.Stays(origin, null))
                {
                    _ = this.Node(origin, Name);
                }
            }
        }

        internal Func<BoundOrigin, short> In(int holder) => origin => this.Node(origin, holder);

        // No node for `static`: a relation into it that fails passes no Loan (SPEC 15.6.5), and none is judged here. One that a premise proves is not seen.
        internal short Node(BoundOrigin origin, int holder)
        {
            if (origin.Kind == OriginKind.Static)
            {
                return -1;
            }

            origin = origin.Content;
            holder = this.Stays(origin, null) && holder != Here ? holder : this.here;
            if (this.index.TryGetValue((origin, holder), out var node))
            {
                return node;
            }

            this.index.Add((origin, holder), node = this.Add(origin, holder));
            return node;
        }

        internal void Join(BoundOrigin left, int giver, BoundOrigin right, int taker, OriginVariance variance)
        {
            var from = this.Node(left, giver);
            var to = this.Node(right, taker);
            if (from < 0 || to < 0 || from == to)
            {
                return;
            }

            if (variance != OriginVariance.Contravariant)
            {
                this.Pass(left, giver, right, taker);
            }

            if (variance != OriginVariance.Covariant)
            {
                this.Pass(right, taker, left, giver);
            }
        }

        // A relation of the body between what two Origins mean: no Loan moves by it (ContractFlow.Relations). A name around the body that it alone has is a node too, here and in each body around (Around).
        internal void Relate(BoundOrigin longer, BoundOrigin shorter, bool equality)
        {
            foreach (var origin in new[] { longer, shorter })
            {
                _ = types.IsAround(origin, key.Decl!) ? this.Node(origin, Name) : -1;
            }

            foreach (var (from, to) in equality ? [(longer, shorter), (shorter, longer)] : new[] { (longer, shorter) })
            {
                if (from.Kind != OriginKind.Static && to.Kind != OriginKind.Static)
                {
                    this.relations.Add((this.Atom(from), this.Atom(to)));
                }
            }
        }

        // One name for one Origin: a region of the body is what the body's own judgment reads for it (MirOrigins), which its rows name in its place.
        internal void Read(SourceRef site)
        {
            var body = this.Key.Body;
            foreach (var origin in this.Origins.Where(x => Binding.IsLocalRegion(x) && x.Body == body).Distinct(ReferenceEqualityComparer.Instance).Cast<BoundOrigin>().ToArray())
            {
                this.Relate(origin, types.OriginRows(body).Atoms[types.OriginAtom(body, origin, site)].Atom, equality: true);
            }
        }

        internal ContractFlow Close()
        {
            var relations = this.Related();
            var count = this.Origins.Count;
            if (count > TyCtxt.FlowBound)
            {
                return ContractFlow.PastNodes;
            }

            var words = (count + 63) >> 6;
            var rows = new ulong[count * words];
            foreach (var (from, to) in this.edges)
            {
                rows[(from * words) + (to >> 6)] |= 1UL << to;
            }

            for (var meet = 0; meet < count; meet++)
            {
                foreach (var operand in (BoundOrigin[])this.Origins[meet].Operands)
                {
                    if (this.index.TryGetValue((operand, this.Holders[meet]), out var from))
                    {
                        rows[(from * words) + (meet >> 6)] |= 1UL << meet; // SPEC 15.3.6: what stands at an operand of a meet stands at the meet.
                    }
                }
            }

            ContractFlow.Close(rows, count);
            var flow = new ContractFlow([], [.. this.Origins], this.index, [], [], [0, 0], [])
            {
                Former = key.Decl, Numbers = [.. this.Origins.Select((x, i) => this.Holders[i] == Name && x.OwnedType is null && types.IsAround(x, key.Decl!) ? number(x) : 0)], Meets = [.. this.Meets], Named = [.. this.Named], Handed = [.. this.Calls], State = this.State, Relations = [.. relations],
            };
            for (var from = 0; from < count; from++)
            {
                for (var to = 0; to < count; to++)
                {
                    if (flow.Has(rows, from, to))
                    {
                        flow.Relate(from, to);
                    }
                }
            }

            return flow;
        }

        // The relations closed over the body's own regions, which may have no node: from each node to each name of a node that its Origin outlives. One walk up from each name.
        private List<(short From, short To)> Related()
        {
            var origins = new List<BoundOrigin>(this.atoms.Keys);
            var operands = new List<(int From, int To)>(); // SPEC 15.3.6: an operand outlives the meet that it is in.
            for (var meet = 0; meet < origins.Count; meet++)
            {
                foreach (var operand in Array.FindAll((BoundOrigin[])origins[meet].Operands, static x => x.Kind != OriginKind.Static))
                {
                    operands.Add((this.Atom(operand), meet));
                    if (this.atoms.Count > origins.Count)
                    {
                        origins.Add(operand.Content);
                    }
                }
            }

            List<int>[] above = [.. origins.Select(static _ => new List<int>())]; // What outlives each.
            List<int>[] meets = [.. origins.Select(static _ => new List<int>())]; // The meets that each is in.
            operands.ForEach(x => meets[x.From].Add(x.To));
            this.relations.Concat(operands).ToList().ForEach(x => above[x.To].Add(x.From));
            var related = new List<(short From, short To)>();
            for (var name = 0; name < origins.Count; name++)
            {
                if (!this.index.TryGetValue((origins[name], Name), out var at))
                {
                    continue;
                }

                var walk = new List<int> { name };
                var met = new HashSet<int> { name };
                var left = new Dictionary<int, int>(); // Of a meet, its operands that do not lead to the name yet.
                for (var i = 0; i < walk.Count; i++)
                {
                    walk.AddRange(above[walk[i]].Where(met.Add));
                    foreach (var meet in meets[walk[i]])
                    {
                        left[meet] = left.GetValueOrDefault(meet, origins[meet].Operands.Count(static x => x.Kind != OriginKind.Static)) - 1;
                        if (left[meet] == 0 && met.Add(meet))
                        {
                            walk.Add(meet); // SPEC 15.3.6: a meet outlives what each of its operands does.
                        }
                    }
                }

                for (var node = 0; node < this.Origins.Count; node++)
                {
                    if (this.atoms.TryGetValue(this.Origins[node], out var own) && met.Contains(own))
                    {
                        related.Add(((short)node, at));
                    }
                }
            }

            return related;
        }

        private int Atom(BoundOrigin origin)
        {
            origin = origin.Content;
            if (!this.atoms.TryGetValue(origin, out var atom))
            {
                this.atoms.Add(origin, atom = this.atoms.Count);
            }

            return atom;
        }

        private short Add(BoundOrigin origin, int holder)
        {
            this.Origins.Add(origin);
            this.Holders.Add(holder);
            return (short)Math.Min(this.Origins.Count - 1, short.MaxValue);
        }

        // The edge of a relation; of one that fails for an operand of a meet, the edge of each other operand (SPEC 15.3.6).
        private void Pass(BoundOrigin longer, int giver, BoundOrigin shorter, int taker)
        {
            if (this.Holds(longer, shorter))
            {
                this.edges.Add((this.Node(longer, giver), this.Node(shorter, taker)));
                return;
            }

            for (var i = 0; i < longer.Operands.Count; i++)
            {
                if (!this.Fails(longer.Operands[i], shorter))
                {
                    this.edges.Add((this.Node(longer.Operands[i], giver), this.Node(shorter, taker)));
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
    private readonly ref struct Destroyed(MirFormed owner, TyCtxt types, Graph graph, int holder) : IMirDestruction
    {
        public bool First(BoundType type, int depth) => MirDepths.Enter(owner.entered, type, depth);

        public bool Visit(BoundType type, int depth) => owner.Destroy(graph, type, holder, depth);

        public bool Deep(BoundType type)
        {
            MirDepths.Meet(owner.entered, type);
            graph.State = types.Positions(type).Length > 0 ? FlowState.Deep : graph.State; // A part without a position holds no Loan.
            return false;
        }
    }
}
