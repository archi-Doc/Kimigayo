// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's door to what a callee's contract allows (SPEC 15.6.4, 8.13.2; PLAN G3008): the graph of each call and `drop` body that the view reaches
// (CallFlow), formed once in the pre-pass, and what a declared contract keeps for the implementation bound's markers (MirBorrows.Inputs).
// Input: the contract's row (MirContracts), the Types of the call's operands and result in the view, and, for a callee that the call does not
// see, this body's relations (MirOrigins.Reaches) with what its nested bodies form (MirContracts.AddFormed).
// Output: per graph its number for Flow; its spans are read until the next one is formed.
// Invariants: which position of an operand stands for which of the contract's input is AddEnd's alone.
// Must not: hold a Loan, or be asked for the graph of a call that is Broken.
internal sealed partial class MirBorrows
{
    private readonly MirContracts contracts = new(types);
    private readonly List<GraphEnd> graphEnds = [default]; // Where the parts of each graph end in the lists below; those of none first.
    private readonly List<int> graphStarts = [];
    private readonly List<short> graphNodes = [];
    private readonly List<bool> graphExits = [];
    private readonly List<(short From, short To)> graphEdges = [];
    private readonly List<FlowTie> graphTies = [];
    private readonly List<short> graphStands = [];
    private readonly List<int> graphStanding = [];
    private readonly List<(short From, short To)> unseenPairs = []; // What this body lets the callables of one graph relate that no one sees.
    private readonly List<short> meeting = []; // The nodes of one group, or of one graph, each once.
    private readonly List<FlowTie> ties = [];
    private readonly List<(BoundOrigin From, BoundOrigin To)> formedPairs = []; // What the nested bodies form, once a group asks (formedRead).
    private bool formedRead;

    // What the original's contract is worth to the implementation bound: past the depth limit it decides nothing (DECISIONS R7-M306).
    private FlowState BoundState => this.bound!.Abstract switch
    {
        { IsUnsupported: false, IsLimit: true } or { IsDeep: true } => FlowState.Deep,
        { IsLimit: true } => FlowState.Limited,
        _ => FlowState.Whole,
    };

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
        ReadOnlySpan<short> nodes = contract.Origins.IsEmpty ? [] : contract.Nodes(0)[1..]; // Behind the layer of `self: uniq/Self`.
        if (!nodes.IsEmpty && nodes.Length != places.Length)
        {
            throw Unlike(part, contract.Type(0), site);
        }

        this.graphStanding.Add(0);
        for (var p = 0; p < places.Length; p++)
        {
            var origin = types.PlaceOrigin(places[p]);
            var node = nodes.IsEmpty ? (short)-1 : nodes[p];
            node = drop is null ? this.FirstAt(places, origin) : node;
            this.graphNodes.Add(origin is not null && this.Stays(origin) ? node : (short)-1);
            this.graphExits.Add(places[p].Written);
            this.AddStanding(origin, whole);
        }

        this.graphStarts.Add(0);
        this.graphStarts.Add(places.Length);
        this.graphStarts.Add(places.Length); // No result.
        this.unseenPairs.Clear();
        for (var start = 0; start < row.Unseen.Length; start += contract.Words)
        {
            this.GatherGroup(row.Unseen.Slice(start, contract.Words));
            this.AddPairs(this.unseenPairs);
        }

        if (drop is null)
        {
            this.GatherNodes(first);
            this.AddPairs(this.graphEdges);
        }
        else
        {
            this.AddEdges(contract, this.contracts.Decide(row, this.unseenPairs), first);
        }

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
            CollectionsMarshal.AsSpan(this.graphExits)[from.Nodes..to.Nodes],
            CollectionsMarshal.AsSpan(this.graphEdges)[from.Edges..to.Edges],
            CollectionsMarshal.AsSpan(this.graphTies)[from.Ties..to.Ties],
            CollectionsMarshal.AsSpan(this.graphStands)[from.Stands..to.Stands],
            CollectionsMarshal.AsSpan(this.graphStanding)[from.Standing..to.Standing]);
    }

    // Whether an Origin of a part stands at one of the whole: it is that one, or an operand of it is. A hidden part stands wherever the whole has its
    // root, or a part of that root: the fact by which Positions gives a projection all the positions of its argument.
    private static bool StandsAt(BoundOrigin there, BoundOrigin origin)
    {
        var stands = ReferenceEquals(there, origin) || (origin.OwnedType?.AtomRoot is { } root && ReferenceEquals(there.OwnedType?.AtomRoot, root));
        for (var i = 0; !stands && i < origin.Operands.Count; i++)
        {
            stands = ReferenceEquals(there, origin.Operands[i]);
        }

        return stands;
    }

    private static InvalidOperationException Unlike(BoundType? type, BoundType input, SourceRef site)
        => new($"`{type}` stands for the contract's `{input}` at {site} with positions of another number (InternalInvariant).");

    // Forgets the graphs of the last view: Run asks before it forms one.
    private void BeginGraphs()
    {
        this.graphEnds.RemoveRange(1, this.graphEnds.Count - 1);
        this.graphStarts.Clear();
        this.graphNodes.Clear();
        this.graphExits.Clear();
        this.graphEdges.Clear();
        this.graphTies.Clear();
        this.graphStands.Clear();
        this.graphStanding.Clear();
        this.formedPairs.Clear();
        this.formedRead = false;
    }

    // The graph of a call, by its number for Flow; the call is not Broken. A default copy borrows what its contract is given and ties none of it:
    // the call that it is a copy for does.
    private int FormFlow(in MirTerminator call, SourceRef site)
    {
        var contract = MirContracts.Contract(types, cases, this.body, call) ?? ContractFlow.None;
        var row = this.contracts.Flow(this.program, contract);
        var layer = MirFlows.Template(call.Callee) >= 0 ? 1 : 0;
        var first = this.graphNodes.Count;
        var starts = this.graphStarts.Count;
        this.graphStarts.Add(0);
        for (var i = call.Start; i < call.Start + call.Count; i++)
        {
            this.AddEnd(contract, MirContracts.Input(contract, call, i), cases.KnownTypeOf(this.body.Operands[i]), layer, site);
        }

        if (call.Callee.Kind == MirCalleeKind.Value)
        {
            this.AddEnd(contract, MirContracts.Input(contract, call, -1), cases.KnownTypeOf(call.Operand), 0, site);
        }

        var result = this.graphExits.Count;
        this.AddEnd(contract, MirContracts.Output(call), call.Target >= 0 ? cases.KnownTypeOf(call.Place) : null, 0, site);
        CollectionsMarshal.AsSpan(this.graphExits)[result..].Fill(value: true);
        this.unseenPairs.Clear();
        this.AddUnseen(row, call, site);
        var rows = this.contracts.Decide(row, this.unseenPairs);
        this.AddEdges(contract, rows, first);
        if (layer == 0)
        {
            this.AddTies(row, call, rows);
        }

        this.AddRetained(call, contract.Origins.Length, first, starts);
        var ends = CollectionsMarshal.AsSpan(this.graphStarts)[starts..];
        for (var run = 1; run < ends.Length; run++)
        {
            for (var p = this.graphStands.Count - this.graphEnds[^1].Stands; p < ends[run] - ends[run - 1]; p++)
            {
                this.graphStands.Add((short)p);
            }
        }

        return this.EndGraph(row.State);
    }

    private int EndGraph(FlowState state)
    {
        this.graphEnds.Add(new(state, this.graphStarts.Count, this.graphNodes.Count, this.graphEdges.Count, this.graphTies.Count, this.graphStands.Count, this.graphStanding.Count));
        return this.graphEnds.Count - 2;
    }

    // One end of a call: the node of the contract's input at each position of the Type that stands there, -1 where no Loan can; `layer` positions
    // stand before the input's own, a default copy's borrow, through which it writes nothing.
    private void AddEnd(ContractFlow contract, int? input, BoundType? type, int layer, SourceRef site)
    {
        var places = types.Positions(type);
        ReadOnlySpan<short> nodes = input is { } at && at < contract.Inputs ? contract.Nodes(at) : [];
        if (!nodes.IsEmpty && !places.IsEmpty && nodes.Length + layer != places.Length)
        {
            throw Unlike(type, contract.Type(input!.Value), site);
        }

        for (var p = 0; p < places.Length; p++)
        {
            var node = nodes.IsEmpty || p < layer ? (short)-1 : nodes[p - layer];
            this.graphNodes.Add(node >= 0 && this.Stays(contract.Origins[node]) ? node : (short)-1);
            this.graphExits.Add(node >= 0 && layer == 0 && contract.Exit(input!.Value, p));
        }

        this.graphStarts.Add(this.graphStarts[^1] + places.Length);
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

        var shown = this.graphStands.Count > first || origin is null or { Kind: OriginKind.Static };
        for (var q = 0; !shown && q < places.Length; q++)
        {
            this.graphStands.Add((short)q);
        }

        this.graphStanding.Add(this.graphStands.Count - this.graphEnds[^1].Stands);
    }

    // SPEC 15.6.4, a body that the call does not see: what this body lets each group of the call's contract relate, one node to another each.
    private void AddUnseen(ContractRow row, in MirTerminator call, SourceRef site)
    {
        if (row.Unseen.IsEmpty)
        {
            return;
        }

        if (!this.formedRead)
        {
            this.formedRead = true;
            this.contracts.AddFormed(this.program, this.body, this.view, this.formedPairs);
        }

        var behind = types.BehindContract(call.Callee.Symbol, call.Callee.Subst, call.Callee.Kind == MirCalleeKind.Value ? cases.TypeOf(call.Operand) : null);
        var nodes = row.Premises.Origins;
        for (var start = 0; start < row.Unseen.Length; start += row.Premises.Words)
        {
            this.GatherGroup(row.Unseen.Slice(start, row.Premises.Words));
            foreach (var from in this.meeting)
            {
                foreach (var to in this.meeting)
                {
                    if (from != to && this.Comes(nodes[from], nodes[to], behind, site))
                    {
                        this.unseenPairs.Add((from, to));
                    }
                }
            }
        }
    }

    // Whether what one node stands for in this body may come to what another one does: of a meet, by any operand; a hidden part's Origins are fixed
    // here, as `static` is; an Origin that the call leaves its callee may be any.
    private bool Comes(BoundOrigin from, BoundOrigin to, in (BoundType? Closure, Subst? Subst) behind, SourceRef site)
    {
        for (var i = 0; i < from.Operands.Count; i++)
        {
            if (this.Comes(from.Operands[i], to, behind, site))
            {
                return true;
            }
        }

        for (var i = 0; i < to.Operands.Count; i++)
        {
            if (this.Comes(from, to.Operands[i], behind, site))
            {
                return true;
            }
        }

        if (from.Operands.Count + to.Operands.Count > 0)
        {
            return false;
        }

        var given = types.OriginBehind(from, behind) ?? BoundOrigin.Static;
        var taken = types.OriginBehind(to, behind) ?? BoundOrigin.Static;
        return types.IsCalleeOrigin(given, null, this.body.Key.Body) || types.IsCalleeOrigin(taken, null, this.body.Key.Body) ||
            origins.Reaches(this.body, this.view, given, taken, CollectionsMarshal.AsSpan(this.formedPairs), site);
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
        foreach (var from in this.meeting)
        {
            foreach (var to in this.meeting)
            {
                if (from != to)
                {
                    pairs.Add((from, to));
                }
            }
        }
    }

    // The edges between the nodes that stand in the graph whose positions begin at `first`.
    private void AddEdges(ContractFlow contract, ReadOnlySpan<ulong> rows, int first)
    {
        this.GatherNodes(first);
        foreach (var from in this.meeting)
        {
            foreach (var to in this.meeting)
            {
                if (from != to && contract.Has(rows, from, to))
                {
                    this.graphEdges.Add((from, to));
                }
            }
        }
    }

    // What the call ties, by its operands: the row's own where no group added a pair.
    private void AddTies(ContractRow row, in MirTerminator call, ReadOnlySpan<ulong> rows)
    {
        var tied = row.Tied;
        if (this.unseenPairs.Count > 0)
        {
            this.ties.Clear();
            row.Premises.Tie(rows, this.ties);
            tied = CollectionsMarshal.AsSpan(this.ties);
        }

        foreach (var tie in tied)
        {
            this.graphTies.Add(tie with { LeftInput = MirContracts.Operand(row.Premises, call, tie.LeftInput), RightInput = MirContracts.Operand(row.Premises, call, tie.RightInput) });
        }
    }

    // An operand that an intrinsic's result retains beside its declaration (MirDescriptors.Retained): each of its places is a node of its own, which
    // leads to the whole result.
    private void AddRetained(in MirTerminator call, int next, int first, int startsAt)
    {
        if (call.Callee.Kind != MirCalleeKind.Intrinsic || MirDescriptors.Of((IntrinsicId)call.Callee.Arg).Retained is not (>= 0 and var retained))
        {
            return;
        }

        var nodes = CollectionsMarshal.AsSpan(this.graphNodes)[first..];
        var starts = CollectionsMarshal.AsSpan(this.graphStarts)[startsAt..];
        for (var p = starts[retained]; p < starts[retained + 1]; p++)
        {
            nodes[p] = (short)next++;
            foreach (var to in nodes[starts[^2]..])
            {
                if (to >= 0)
                {
                    this.graphEdges.Add((nodes[p], to));
                }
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
