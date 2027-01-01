// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's door to what a callee's contract allows (SPEC 15.6.4, 8.13.2; PLAN G3008): the graph of each call and `drop` body that the view reaches
// (CallFlow), formed once in the pre-pass, and what a declared contract keeps for the implementation bound's markers (MirBorrows.Inputs).
// Input: the contract's row (MirContracts), the Types of the call's operands and result in the view, and, for a callee that the call does not
// see, this body's relations (MirOrigins.Reaches) with what its nested bodies form (MirContracts.AddFormed).
// Output: per graph its number for Flow; its spans are read until the next one is formed.
// Invariants: a graph's positions are those of the contract's numbered Types, or of a destroyed part's; which of the operand's stand there is
// AddStands' and AddStanding's alone.
// Must not: hold a Loan, or be asked for the graph of a call that is Broken.
internal sealed partial class MirBorrows
{
    private readonly MirContracts contracts = new(types);
    private readonly List<GraphEnd> graphEnds = [default]; // Where the parts of each graph end in the lists below; those of none first.
    private readonly List<int> graphStarts = [];
    private readonly List<short> graphNodes = [];
    private readonly List<(bool Exit, bool Many)> graphBits = [];
    private readonly List<(short From, short To)> graphEdges = [];
    private readonly List<FlowTie> graphTies = [];
    private readonly List<short> graphStands = [];
    private readonly List<int> graphStanding = [];
    private readonly List<(short From, short To)> unseenPairs = []; // What this body lets the callables of one graph relate that no one sees.
    private readonly List<(short From, short To)> barredPairs = []; // What no Loan of this body does at the call (AddBarred).
    private readonly List<(short Node, bool Open)> barring = []; // The atoms that AddBarred asks of, each once for every Origin that its Type names; Open: one that takes.
    private readonly List<short> meeting = []; // The nodes of one group, or of one graph, each once.
    private readonly List<FlowTie> ties = [];
    private readonly List<PositionPair> standPairs = []; // AddStands' and AddRetained's.
    private readonly List<(int Member, int Choice, BoundOrigin? Origin)> groupEnds = []; // What the nodes of a group stand for in this body, then ~n for its entry n, whose nodes above do.
    private readonly List<(int From, int To)> groupPairs = []; // Which of them bring a Loan to which entry.
    private readonly List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)> formedPairs = []; // What the nested bodies form, once a group asks (formedRead).
    private bool formedRead;

    // What the original's contract is worth to the implementation bound: past the depth limit it decides nothing (DECISIONS R7-M306).
    private FlowState BoundState => this.bound!.Abstract switch
    {
        { IsUnsupported: false, IsLimit: true } or { IsDeep: true } => FlowState.Deep,
        { IsLimit: true } => FlowState.Limited,
        _ => FlowState.Whole,
    };

    /// <summary>Forgets the graphs of the last view, before one of this view is formed; their storage stays.</summary>
    internal void BeginGraphs()
    {
        this.graphEnds.RemoveRange(1, this.graphEnds.Count - 1);
        this.graphStarts.Clear();
        this.graphNodes.Clear();
        this.graphBits.Clear();
        this.graphEdges.Clear();
        this.graphTies.Clear();
        this.graphStands.Clear();
        this.graphStanding.Clear();
        this.formedPairs.Clear();
        this.formedRead = false;
        (this.namingAt, this.slotsRead) = (null, false);
    }

    /// <summary>Forms the graph of one `drop` body that a destruction runs, or of an erased one. No one sees what an erased one does, so the part's
    /// places are one group; a group of a known one is decided so too, for a number says nothing of this body.</summary>
    /// <param name="drop">The `drop`; null for an erased destruction.</param>
    /// <param name="part">The part of the destroyed Place's Type that it destroys, numbered with it.</param>
    /// <param name="whole">The Place's Type, numbered (<see cref="TyCtxt.Numbered"/>).</param>
    /// <param name="site">The Drop's site.</param>
    /// <returns>The graph's number, for <see cref="Flow(int)"/>.</returns>
    internal int FormFlow(BindingSymbol? drop, BoundType part, BoundType whole, SourceRef site)
    {
        var contract = drop is null ? ContractFlow.None : types.Premises(drop, types.Synthesized(drop, part, [], []), this.body.Key.Decl, cases.View);
        var row = this.contracts.Flow(this.program, contract);
        var first = this.graphNodes.Count;
        var places = types.Positions(part);
        var behind = contract.Origins.IsEmpty ? default : types.ComponentPositions(contract.Type(0), 0); // Behind the layer of `self: uniq/Self`.
        if (!contract.Origins.IsEmpty && behind.Count != places.Length)
        {
            throw Unlike(part, contract.Type(0), site);
        }

        this.graphStanding.Add(0);
        for (var p = 0; p < places.Length; p++)
        {
            var origin = types.PlaceOrigin(places[p]);
            var node = drop is null ? this.FirstAt(places, origin) : (short)-1;
            if (!contract.Origins.IsEmpty)
            {
                node = contract.Nodes(0)[behind.Of(p)[0]];
            }

            this.graphNodes.Add(origin is not null && this.Stays(origin) ? node : (short)-1);
            this.graphBits.Add((places[p].Takes, places[p].Many));
            this.AddStanding(origin, whole);
        }

        this.graphStarts.Add(0);
        this.graphStarts.Add(places.Length);
        this.graphStarts.Add(places.Length); // No result.
        this.barredPairs.Clear();
        this.unseenPairs.Clear();
        for (var start = 0; start < row.Unseen.Length; start += contract.GroupWords)
        {
            this.GatherGroup(row.Unseen.Slice(start, contract.Words));
            foreach (var from in this.meeting)
            {
                this.AddUnseenPairs(from, row, start);
            }
        }

        if (drop is null)
        {
            this.GatherNodes(first);
            this.AddPairs(this.graphEdges);
        }
        else
        {
            this.AddEdges(contract, this.contracts.Decide(row, this.unseenPairs, this.barredPairs), first);
        }

        // No tie: a `drop` relates by its Type's premises alone, which each call that gives such a value has too and ties at its result.
        return this.EndGraph(row.State);
    }

    /// <summary>Forms the graph of a call, which is not Broken. A default copy borrows what its contract is given and ties none of it: the call that
    /// it is a copy for does.</summary>
    /// <param name="call">The call.</param>
    /// <param name="site">Its site.</param>
    /// <returns>The graph's number, for <see cref="Flow(int)"/>.</returns>
    internal int FormFlow(in MirTerminator call, SourceRef site)
    {
        var contract = MirContracts.Contract(types, cases, this.body, call) ?? ContractFlow.None;
        var row = this.contracts.Flow(this.program, contract);
        var lent = MirFlows.Template(call.Callee) >= 0;
        var first = this.graphNodes.Count;
        var starts = this.graphStarts.Count;
        this.graphStarts.Add(0);
        this.graphStanding.Add(0);
        for (var i = call.Start; i < call.Start + call.Count; i++)
        {
            this.AddEnd(contract, MirContracts.Input(contract, call, i), cases.KnownTypeOf(this.body.Operands[i]), lent);
        }

        if (call.Callee.Kind == MirCalleeKind.Value)
        {
            this.AddEnd(contract, MirContracts.Input(contract, call, -1), cases.KnownTypeOf(call.Operand), lent: false);
        }

        this.AddEnd(contract, MirContracts.Output(call), call.Target >= 0 ? cases.KnownTypeOf(call.Place) : null, lent: false);
        this.unseenPairs.Clear();
        this.AddUnseen(row, call, site);
        this.barredPairs.Clear();
        if (!lent)
        {
            this.AddBarred(row, call, site);
        }

        var rows = this.contracts.Decide(row, this.unseenPairs, this.barredPairs);
        this.AddEdges(contract, rows, first);
        if (!lent)
        {
            this.AddTies(row, call, rows, starts);
        }

        this.AddRetained(contract, call, first, starts);
        return this.EndGraph(row.State);
    }

    /// <summary>Gets a graph by its number; its spans are read until the next one is formed.</summary>
    /// <param name="index">The number.</param>
    /// <returns>The graph.</returns>
    internal CallFlow Flow(int index)
    {
        var from = this.graphEnds[index];
        var to = this.graphEnds[index + 1];
        return new(
            to.State,
            CollectionsMarshal.AsSpan(this.graphStarts)[from.Starts..to.Starts],
            CollectionsMarshal.AsSpan(this.graphNodes)[from.Nodes..to.Nodes],
            CollectionsMarshal.AsSpan(this.graphBits)[from.Nodes..to.Nodes],
            CollectionsMarshal.AsSpan(this.graphEdges)[from.Edges..to.Edges],
            CollectionsMarshal.AsSpan(this.graphTies)[from.Ties..to.Ties],
            CollectionsMarshal.AsSpan(this.graphStands)[from.Stands..to.Stands],
            CollectionsMarshal.AsSpan(this.graphStanding)[from.Standing..to.Standing]);
    }

    // Whether an Origin of a part stands at one of the whole: it is that one, or an operand of it is.
    private static bool StandsAt(BoundOrigin there, BoundOrigin origin)
    {
        var stands = ReferenceEquals(there, origin);
        for (var i = 0; !stands && i < origin.Operands.Count; i++)
        {
            stands = ReferenceEquals(there, origin.Operands[i]);
        }

        return stands;
    }

    private static InvalidOperationException Unlike(BoundType? type, BoundType input, SourceRef site)
        => new($"`{type}` stands for the contract's `{input}` at {site} with positions of another number (InternalInvariant).");

    private int EndGraph(FlowState state)
    {
        this.graphEnds.Add(new(state, this.graphStarts.Count, this.graphNodes.Count, this.graphEdges.Count, this.graphTies.Count, this.graphStands.Count, this.graphStanding.Count));
        return this.graphEnds.Count - 2;
    }

    // One end of a call: at each position of the contract's input or result its node, -1 where no Loan can stand, and what of the caller's Type stands
    // there. A default copy borrows what its contract is given (`lent`), and writes nothing through that. An operand that the contract does not name has the
    // positions of its own Type, for AddRetained.
    private void AddEnd(ContractFlow contract, int? input, BoundType? type, bool lent)
    {
        if (type is not null && input is { } at && !contract.Origins.IsEmpty)
        {
            var named = at < contract.Inputs;
            var own = named ? contract.Type(at) : type;
            var places = types.Positions(own);
            for (var p = 0; p < places.Length; p++)
            {
                var node = named ? contract.Nodes(at)[p] : (short)-1;
                this.graphNodes.Add(node >= 0 && this.Stays(types.PlaceOrigin(places[p])!) ? node : (short)-1); // Of one content, a part that is Owned has no place.
                this.graphBits.Add((named && !lent && contract.Exit(at, p), places[p].Many));
            }

            this.AddStands(own, type, lent);
        }

        this.graphStarts.Add(this.graphNodes.Count - this.graphEnds[^1].Nodes);
    }

    // The positions of a caller's Type, or of what it is a reference to (`lent`), that stand at each one of the contract's (Binding.PairPositions).
    private void AddStands(BoundType own, BoundType type, bool lent)
    {
        this.standPairs.Clear();
        _ = types.PairPositions(own, type, lent, this.standPairs);
        this.standPairs.Sort(static (a, b) => a.Given != b.Given ? a.Given.CompareTo(b.Given) : a.Taken.CompareTo(b.Taken));
        var next = 0;
        for (var p = 0; p < types.Positions(own).Length; p++)
        {
            for (; next < this.standPairs.Count && this.standPairs[next].Given == p; next++)
            {
                if (next == 0 || this.standPairs[next] != this.standPairs[next - 1])
                {
                    this.graphStands.Add((short)this.standPairs[next].Taken);
                }
            }

            this.EndStanding(null);
        }
    }

    // Ends the run of what stands at one position of a graph; with every position of `whole` where nothing shows which.
    private void EndStanding(BoundType? whole)
    {
        for (var q = 0; q < types.Positions(whole).Length; q++)
        {
            this.graphStands.Add((short)q);
        }

        this.graphStanding.Add(this.graphStands.Count - this.graphEnds[^1].Stands);
    }

    // Whether a Loan that ends can stand at an Origin in this body: not at an abstract part that its premises prove Owned (TyCtxt.Carries).
    private bool Stays(BoundOrigin origin) => origin.OwnedType is not { } hidden || types.Carries(hidden, this.body.Key.Decl);

    // The first of the places at an Origin, which stands for them all; -1 for none.
    private short FirstAt(ReadOnlySpan<OriginPlace> places, BoundOrigin? origin)
    {
        for (var p = 0; origin is { Kind: not OriginKind.Static } && p < places.Length; p++)
        {
            if (ReferenceEquals(types.PlaceOrigin(places[p]), origin))
            {
                return (short)p;
            }
        }

        return -1;
    }

    // The positions of a destroyed Place at which an Origin of the part stands (StandsAt); all of them where the whole shows none, so that no Loan is
    // missed.
    private void AddStanding(BoundOrigin? origin, BoundType whole)
    {
        var places = types.Positions(whole);
        var first = this.graphStands.Count;
        for (var q = 0; origin is not null && q < places.Length; q++)
        {
            if (types.PlaceOrigin(places[q]) is { } there && StandsAt(there, origin))
            {
                this.graphStands.Add((short)q);
            }
        }

        this.EndStanding(this.graphStands.Count > first || origin is null or { Kind: OriginKind.Static } ? null : whole);
    }

    // SPEC 15.6.4, a body that the call does not see: what this body lets each group of the call's contract relate, one node to another each.
    private void AddUnseen(ContractRow row, in MirTerminator call, SourceRef site)
    {
        if (row.Unseen.IsEmpty)
        {
            return;
        }

        var behind = this.BeginGroups(call, site);
        var nodes = row.Premises.Origins;
        foreach (var node in nodes)
        {
            this.namingAt = types.NamedOrigins(node.OwnedType).IsEmpty ? this.namingAt : site;
        }

        var (words, size) = (row.Premises.Words, row.Premises.GroupWords);
        for (var start = 0; start < row.Unseen.Length;)
        {
            var group = row.Unseen.Slice(start, words);
            var name = row.Unseen[start + size - 1];
            this.groupEnds.Clear();
            this.GatherGroup(group);
            for (var i = 0; name == 0 && i < this.meeting.Count; i++)
            {
                this.AddGroupEnds(this.meeting[i], this.groupEnds.Count, nodes[this.meeting[i]], behind);
            }

            if (name > 0)
            {
                // One answer for all that lead to the name; any, where it is none of this body nor of one around it.
                var asked = this.contracts.Names[(int)name];
                if (types.IsCalleeOrigin(asked, null, this.body.Key.Body))
                {
                    this.groupEnds.Add((this.meeting[0], 0, null));
                }
                else
                {
                    this.AddGiven(this.meeting[0], 0, asked);
                }
            }

            var first = start;
            for (; start < row.Unseen.Length && row.Unseen.Slice(start, words).SequenceEqual(group) && row.Unseen[start + size - 1] == name; start += size)
            {
                var taker = (short)~((start - first) / size);
                this.GatherGroup(row.Unseen.Slice(start + words, words));
                foreach (var node in this.meeting)
                {
                    // None comes to a part that is Owned here, nor to `static`; what the name of a part has it for may hold one.
                    if (this.Stays(nodes[node]) && (types.OriginBehind(nodes[node], behind) is not { Kind: OriginKind.Static } || Named(nodes, nodes[node])))
                    {
                        this.AddGroupEnds(taker, 0, nodes[node], behind);
                    }
                }

                if (this.meeting.Count == 0)
                {
                    this.groupEnds.Add((taker, 0, null));
                }
            }

            this.groupPairs.Clear();
            this.origins.Reaches(CollectionsMarshal.AsSpan(this.groupEnds), site, this.groupPairs);
            foreach (var (from, to) in this.groupPairs)
            {
                this.GatherGroup(group);
                for (var i = 0; i < (name == 0 ? 1 : this.meeting.Count); i++)
                {
                    this.AddUnseenPairs(name == 0 ? (short)from : this.meeting[i], row, first + (~to * size));
                }
            }
        }

        // SPEC 15.2.3: whether a part of the contract has the Origin in its name, for which it may store what has another one.
        bool Named(ReadOnlySpan<BoundOrigin> nodes, BoundOrigin origin)
        {
            foreach (var part in nodes)
            {
                if (types.NamedOrigins(part.OwnedType).Contains(origin))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // What a call gives its contract, once Reaches answers for this view.
    private (BoundType? Closure, Subst? Subst) BeginGroups(in MirTerminator call, SourceRef site)
    {
        if (!this.formedRead)
        {
            this.formedRead = true;
            this.contracts.AddFormed(this.program, this.body, this.view, this.formedPairs);
            this.origins.BeginReaches(this.body, this.view, CollectionsMarshal.AsSpan(this.formedPairs), site);
        }

        var callable = call.Callee.Kind == MirCalleeKind.Value ? cases.TypeOf(call.Operand) : null;
        return types.BehindContract(call.Callee.Symbol, call.Callee.Subst, callable, cases.View);
    }

    // SPEC 15.3.6, 15.6.5: the caller chose each abstract Type of this body before a region of the body began, so what stands at a region does not come to such a Type's own atom, unless the
    // region leads to some fixed Origin of the body. A Type whose name holds a region that leads to none takes itself (SPEC 15.2.3), and so does each whose name the call leaves its callee.
    private void AddBarred(ContractRow row, in MirTerminator call, SourceRef site)
    {
        var contract = row.Premises;
        var nodes = contract.Origins;
        this.barring.Clear();
        this.groupEnds.Clear();
        (BoundType? Closure, Subst? Subst) behind = default;
        for (short from = 0; from < nodes.Length; from++)
        {
            for (short to = 0; nodes[from] is { OwnedType: null, Kind: not OriginKind.Static } && to < nodes.Length; to++)
            {
                if (nodes[to].OwnedType is not null && (contract.Has(row.Closed, from, to) || this.unseenPairs.Contains((from, to))))
                {
                    behind = this.groupEnds.Count == 0 ? this.BeginGroups(call, site) : behind;
                    this.AddRegionEnds(from, nodes[from], behind, call);
                    break;
                }
            }
        }

        if (this.groupEnds.Count == 0)
        {
            return;
        }

        for (short to = 0; to < nodes.Length; to++)
        {
            foreach (var named in types.NamedOrigins(nodes[to].OwnedType))
            {
                var at = this.groupEnds.Count;
                this.AddGroupEnds((short)(nodes.Length + this.barring.Count), at, named, behind);
                this.barring.Add((to, this.groupEnds.FindIndex(at, static x => x.Origin is null) >= 0));
            }
        }

        this.groupEnds.Add((-1, 0, BoundOrigin.Static)); // Each fixed Origin of the body is one with it (MirOrigins.Reaches).
        this.groupPairs.Clear();
        this.origins.Reaches(CollectionsMarshal.AsSpan(this.groupEnds), site, this.groupPairs);
        for (short from = 0; from < nodes.Length; from++)
        {
            for (short to = 0; this.Asked(from) && !this.Leads(from) && to < nodes.Length; to++)
            {
                if (nodes[to].OwnedType is not null && this.Bars(to, nodes.Length))
                {
                    this.barredPairs.Add((from, to));
                }
            }
        }
    }

    // Whether an abstract Type's atom takes nothing from a region: every Origin that its name holds leads to a fixed one.
    private bool Bars(short node, int nodes)
    {
        var bars = true;
        for (var i = 0; bars && i < this.barring.Count; i++)
        {
            bars = this.barring[i].Node != node || (!this.barring[i].Open && this.Leads(nodes + i));
        }

        return bars;
    }

    // Whether AddBarred asked of a member, and whether the answer leads it to a fixed Origin.
    private bool Asked(int member)
    {
        var asked = false;
        for (var i = 0; !asked && i < this.groupEnds.Count; i++)
        {
            asked = this.groupEnds[i].Member == member;
        }

        return asked;
    }

    private bool Leads(int member)
    {
        var leads = false;
        for (var i = 0; !leads && i < this.groupPairs.Count; i++)
        {
            leads = this.groupPairs[i].From == member;
        }

        return leads;
    }

    // What a node of a contract stands for in this body, as AddGroupEnds has it; for an Origin that the call leaves its callee, what the call's operands have at each place of it, each a
    // choice, and any Origin where none is shown.
    private void AddRegionEnds(short node, BoundOrigin origin, in (BoundType? Closure, Subst? Subst) behind, in MirTerminator call)
    {
        var first = this.groupEnds.Count;
        this.AddGroupEnds(node, first, origin, behind);
        if (this.groupEnds.FindIndex(first, static x => x.Origin is null) < 0 && this.groupEnds.Count > first)
        {
            return;
        }

        this.groupEnds.RemoveRange(first, this.groupEnds.Count - first);
        var end = this.graphEnds[^1];
        for (var run = 0; run < this.graphStarts.Count - end.Starts - 2; run++)
        {
            var places = types.Positions(cases.KnownTypeOf(run < call.Count ? this.body.Operands[call.Start + run] : call.Operand));
            for (var p = this.graphStarts[end.Starts + run]; p < this.graphStarts[end.Starts + run + 1]; p++)
            {
                for (var s = this.graphStanding[end.Standing + p]; this.graphNodes[end.Nodes + p] == node && s < this.graphStanding[end.Standing + p + 1]; s++)
                {
                    if (types.PlaceOrigin(places[this.graphStands[end.Stands + s]]) is not { } there)
                    {
                        continue;
                    }

                    var at = this.groupEnds.Count;
                    this.AddGiven(node, at, there.OwnedType is null ? there : BoundOrigin.Static); // A hidden part's own is fixed here.
                    if (this.groupEnds.Count == at)
                    {
                        this.groupEnds.Add((node, at, null)); // It names an Origin of another callable alone: any one, or a region would be read as fixed.
                    }
                }
            }
        }

        if (this.groupEnds.Count == first)
        {
            this.groupEnds.Add((node, first, null));
        }
    }

    // A node of a group with each other node that a Loan comes to by the entry that begins at `start` (ContractFlow.StatedUnseen).
    private void AddUnseenPairs(short from, ContractRow row, int start)
    {
        var into = row.Unseen.Slice(start + (2 * row.Premises.Words), row.Premises.Words);
        for (short to = 0; to < into.Length << 6; to++)
        {
            if (from != to && (into[to >> 6] & (1UL << to)) != 0)
            {
                this.unseenPairs.Add((from, to));
            }
        }
    }

    // What a node of a contract stands for in this body: each operand of a meet; a hidden part's Origins are fixed here, as `static` is; null for an
    // Origin that the call leaves its callee, which may be any: one for which the call gives nothing, so that the node stands for itself. A hidden
    // part's Origins may also be any of those that its Type names, a projection's subject and arguments (SPEC 15.2.3): in the naming run each of them is
    // another choice.
    private void AddGroupEnds(short node, int choice, BoundOrigin origin, in (BoundType? Closure, Subst? Subst) behind)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.AddGroupEnds(node, choice, origin.Operands[i], behind);
        }

        if (origin.Operands.Count == 0)
        {
            var given = types.OriginBehind(origin, behind) ?? BoundOrigin.Static;
            if (ReferenceEquals(given, origin) && types.IsCalleeOrigin(given, null, this.body.Key.Body))
            {
                this.groupEnds.Add((node, choice, null));
            }
            else
            {
                this.AddGiven(node, choice, given);
            }
        }

        foreach (var named in this.naming ? types.NamedOrigins(origin.OwnedType) : default)
        {
            this.AddGroupEnds(node, this.groupEnds.Count, named, behind);
        }
    }

    // What the call gives a node. An Origin there that another callable chooses at each call of its own, as for a result without a source (SPEC 15.8.2),
    // is none of this body: no relation here leads to it (15.6.4), so it is no end, and a meet that names one has its other operands as its ends.
    private void AddGiven(short node, int choice, BoundOrigin given)
    {
        if (!types.IsCalleeOrigin(given, null, this.body.Key.Body))
        {
            this.groupEnds.Add((node, choice, given));
            return;
        }

        for (var i = 0; i < given.Operands.Count; i++)
        {
            this.AddGiven(node, choice, given.Operands[i]);
        }
    }

    // The nodes of a group, a bit for each.
    private void GatherGroup(ReadOnlySpan<ulong> group)
    {
        this.meeting.Clear();
        for (var node = 0; node < group.Length << 6; node++)
        {
            if ((group[node >> 6] & (1UL << node)) != 0)
            {
                this.meeting.Add((short)node);
            }
        }
    }

    // The nodes at the positions of a graph from `first` on.
    private void GatherNodes(int first)
    {
        this.meeting.Clear();
        foreach (var node in CollectionsMarshal.AsSpan(this.graphNodes)[first..])
        {
            if (node >= 0 && !this.meeting.Contains(node))
            {
                this.meeting.Add(node);
            }
        }
    }

    private void AddPairs(List<(short From, short To)> pairs)
    {
        foreach (var to in this.meeting)
        {
            foreach (var from in this.meeting)
            {
                if (from != to)
                {
                    pairs.Add((from, to));
                }
            }
        }
    }

    // The edges between the nodes that stand in the graph whose positions begin at `first`, those that lead to one node one after another.
    private void AddEdges(ContractFlow contract, ReadOnlySpan<ulong> rows, int first)
    {
        this.GatherNodes(first);
        foreach (var to in this.meeting)
        {
            foreach (var from in this.meeting)
            {
                if (from != to && contract.Has(rows, from, to))
                {
                    this.graphEdges.Add((from, to));
                }
            }
        }
    }

    // What the call ties, by its operands: the row's own where no group added a pair; none at a position without a node, as a part has that the caller
    // proves Owned (Stays).
    private void AddTies(ContractRow row, in MirTerminator call, ReadOnlySpan<ulong> rows, int startsAt)
    {
        var tied = row.Tied;
        if (this.unseenPairs.Count > 0 || this.barredPairs.Count > 0)
        {
            this.ties.Clear();
            row.Premises.Tie(rows, this.ties);
            tied = CollectionsMarshal.AsSpan(this.ties);
        }

        foreach (var tie in tied)
        {
            var left = MirContracts.Operand(row.Premises, call, tie.LeftInput);
            var right = MirContracts.Operand(row.Premises, call, tie.RightInput);
            if (this.HasNode(startsAt, left, tie.LeftPosition) && this.HasNode(startsAt, right, tie.RightPosition))
            {
                this.graphTies.Add(tie with { LeftInput = left, RightInput = right });
            }
        }
    }

    // Whether the graph being formed, whose runs begin at `startsAt`, has a node at a position of an input or of the result, which come last.
    private bool HasNode(int startsAt, int input, int position)
    {
        var starts = CollectionsMarshal.AsSpan(this.graphStarts)[startsAt..];
        var run = input < 0 ? starts.Length - 2 : input;
        var at = starts[run] + position;
        return at < starts[run + 1] && this.graphNodes[this.graphEnds[^1].Nodes + at] >= 0;
    }

    // An operand that an intrinsic's result retains beside its declaration (MirDescriptors.Retained): each of its places is a node of its own, which
    // leads where MirContracts.Retained puts it in the result, and on from there.
    private void AddRetained(ContractFlow contract, in MirTerminator call, int first, int startsAt)
    {
        if (call.Callee.Kind != MirCalleeKind.Intrinsic || MirDescriptors.Of((IntrinsicId)call.Callee.Arg).Retained is not (>= 0 and var retained))
        {
            return;
        }

        var starts = CollectionsMarshal.AsSpan(this.graphStarts)[startsAt..];
        var nodes = CollectionsMarshal.AsSpan(this.graphNodes)[first..];
        var given = nodes[starts[retained]..starts[retained + 1]];
        var taken = nodes[starts[^2]..];
        if (given.IsEmpty || taken.IsEmpty || cases.KnownTypeOf(this.body.Operands[call.Start + retained]) is not { } held)
        {
            return;
        }

        for (var p = 0; p < given.Length; p++)
        {
            given[p] = (short)(contract.Origins.Length + p);
        }

        var slice = contract.Type(ContractFlow.Result);
        var sequence = MirContracts.Retained(held);
        var closed = this.graphEdges.Count;
        this.Lead(given[0], taken[0], closed);
        this.standPairs.Clear();
        _ = types.PairPositions(sequence.Components[0], slice.Components[0], behind: false, this.standPairs);
        var elements = types.ComponentPositions(sequence, 0);
        var behind = ReferenceEquals(sequence, held) ? types.OwnPositions(held) : types.ComponentPositions(held, 0);
        var slots = types.ComponentPositions(slice, 0);
        foreach (var (one, other) in this.standPairs)
        {
            this.Lead(given[behind.Of(elements.Of(one)[0])[0]], taken[slots.Of(other)[0]], closed);
        }
    }

    // Adds an edge to a node, and to each one that the graph's edges below `closed` lead to from there, each once.
    private void Lead(short from, short to, int closed)
    {
        if (to < 0 || this.graphEdges.IndexOf((from, to), closed) >= 0)
        {
            return;
        }

        this.graphEdges.Add((from, to));
        for (var i = this.graphEnds[^1].Edges; i < closed; i++)
        {
            if (this.graphEdges[i].From == to)
            {
                this.Lead(from, this.graphEdges[i].To, closed);
            }
        }
    }

    // How a function's declared contract, its slots abstract, keeps an input at an output (SPEC 8.13.2): Permitted as a value, Refused nowhere; both
    // where it depends on a pair or a limit, or is what a read through the input carries, which the record does not tell from an Origin alone.
    private byte Kept(BindingSymbol function, int slot, int output)
    {
        var record = types.OwnRetains(function);
        var (kinds, paired) = record.IsLimit || record.IsDeep ? (RetentionKind.None, true) : record.At(slot, output);
        var read = (kinds & RetentionKind.Content) != 0 && !(types.StatedSignature(function, slot) is { Kind: BoundTypeKind.Semantics, Components: [var to, ..] } && Binding.HoldsNoLoan(to));
        if ((kinds & (RetentionKind.Value | RetentionKind.Chain)) != 0)
        {
            return Permitted;
        }

        return paired || read ? Undecided : Refused;
    }

    // What a graph is worth, and where its parts end.
    private readonly record struct GraphEnd(FlowState State, int Starts, int Nodes, int Edges, int Ties, int Stands, int Standing);
}
