// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's transfer over the slots (SPEC 15.6 rule R, 15.6.4; PLAN G3008): what each location does with the Loans that stand in them.
// Input: the state before the location, one set for each slot; what its values do by position (Reaching's SpotFlow, Webs) and what its bodies allow
// (Deliveries, CallFlow). It reads neither MirFlows nor a Type.
// Output: the location's entries, each a slot that ends or a set that enters one, in the order of the operation: read, move (what a call leaves in
// its operands' storage), end (the operands moved whole, the target stored whole, what is destroyed), begin (the target takes the value).
// Record and state: the entries are the record, what each step let in or ended, for the checks, and nothing is worked out from them. Now is the
// state while the location runs, each slot's set after what was planned so far; Settle writes it to the state that the dataflow carries.
// - A value takes the Loans that its spot's slots have. It enters where it goes at each position that is not exclusive in its own Type; what an
//   exclusive one leads to is in the taker's list already, with its Loans.
// - An exit takes what comes from ANOTHER place: a place's own Loans are in its storage, whichever of its slots that is.
// Invariants: Enter alone adds to a slot, End alone empties one; an operand is read before anything is written, but a second `drop` of a location
// reads what the one before it left. A warm view allocates nothing.
// Must not: judge a relation, or end a Loan by its Place (MirBorrows.Solve's End, E8).
internal sealed partial class MirBorrows
{
    private readonly List<int> settling = []; // The slots that the location's entries change (Put).
    private int[] now = []; // By slot: its set after the entries so far, where changed says so (Now).
    private bool[] changed = [];
    private int[] values = []; // By spot flow of the location, or by place of a graph: what is read there.
    private int[] before = []; // By place of a graph: what the places before it at its node have.
    private int[] got = []; // By node: what the operands bring there; empty between two graphs, as led and after are.
    private int[] led = []; // By node: what comes there along the edges.
    private int[] after = []; // By node: what the places after the one that is read have.
    private int[] results = []; // By position of a call's result: its value.

    // Plans a location on the state before it.
    private void Transfer(ulong[] state, int block, int index, int location)
    {
        (this.entryCount, this.planLocation) = (0, location);
        this.eStores[location] = 0;
        ref readonly var data = ref this.body.Blocks[block];
        if (index < data.Count)
        {
            ref readonly var statement = ref this.body.Statements[data.Start + index];
            switch (statement.Kind)
            {
                case MirStatementKind.Assign:
                    this.Assigned(state, statement, location);
                    break;
                case MirStatementKind.StorageLive or MirStatementKind.StorageDead or MirStatementKind.EndBorrow:
                    this.EndHolder(statement.Place);
                    break;
                case MirStatementKind.FakeRead:
                    break;
                default:
                    throw new InvalidOperationException($"The statement kind {statement.Kind} has no row here (InternalInvariant).");
            }

            return;
        }

        var terminator = data.Terminator;
        switch (terminator.Kind)
        {
            case MirTerminatorKind.Call:
                this.Delivered(state, terminator, location);
                break;
            case MirTerminatorKind.Drop:
                this.Deliver(state, this.deliveries[location], inputs: 1);
                this.EndHolder(terminator.Place);
                break;
            case MirTerminatorKind.Goto or MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch:
            case MirTerminatorKind.Return or MirTerminatorKind.Unreachable:
                break;
            default:
                throw new InvalidOperationException($"The terminator kind {terminator.Kind} has no row here (InternalInvariant).");
        }
    }

    // An Assign: its values are read, its operands moved whole and its target stored whole end, then each value enters where it goes.
    private void Assigned(ulong[] state, in MirStatement statement, int location)
    {
        var (first, count) = this.spotFlowsAt[location];
        MirDataflow.Grow(ref this.values, count);
        for (var f = 0; f < count; f++)
        {
            ref readonly var flow = ref this.spotFlows[first + f];
            this.values[f] = flow.Kind == SpotFlowKind.Value && flow.From != IssuedHere ? this.Held(state, flow.From) : 0;
        }

        var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
        this.EndMoved(rvalue.Start, rvalue.Count);
        this.EndHolder(statement.Place);
        for (var f = 0; f < count; f++)
        {
            ref readonly var flow = ref this.spotFlows[first + f];
            if (flow.Kind == SpotFlowKind.Value)
            {
                this.Enter(state, flow.To, this.values[f], flow.From == IssuedHere ? this.sets.Add(0, this.loanBase + this.loanAt[location]) : 0);
            }
        }

        this.Work += count;
    }

    // A call: its bodies, then its operands moved whole and its target stored whole end, and its result enters where it goes.
    private void Delivered(ulong[] state, in MirTerminator call, int location)
    {
        ref readonly var delivery = ref this.deliveries[location];
        var callee = call.Callee.Kind == MirCalleeKind.Value;
        this.Deliver(state, delivery, callee ? call.Count + 1 : call.Count);
        this.EndMoved(call.Start, call.Count);
        if (callee && call.Operand.Kind == MirOperandKind.Move)
        {
            this.EndHolder(call.Operand.Place);
        }

        if (call.Target < 0)
        {
            return;
        }

        this.EndHolder(call.Place);
        if (delivery.Count == 0)
        {
            return; // Broken: the location records it.
        }

        var end = this.graphEnds[delivery.Graph + 1].Nodes;
        var count = this.Flow(delivery.Graph).Nodes(ContractFlow.Result).Length;
        for (var p = 0; p < count; p++)
        {
            foreach (var spot in this.SpotsAt(end - count + p))
            {
                this.Enter(state, spot, this.results[p], 0);
            }
        }
    }

    // The bodies of a location one after another, each on what the one before it left: the first has `inputs`, a `drop` one.
    private void Deliver(ulong[] state, in Delivery delivery, int inputs)
    {
        for (var graph = delivery.Graph; graph < delivery.Graph + delivery.Count; graph++)
        {
            this.Deliver(state, graph, graph == delivery.Graph ? inputs : 1);
        }
    }

    // One body: what stands at each place of its inputs goes along the edges of its graph; an exit's storage takes what comes there and what the
    // other places at its node have. Its result's value, for the call to store.
    private void Deliver(ulong[] state, int graph, int inputs)
    {
        var flow = this.Flow(graph);
        var first = this.graphEnds[graph].Nodes;
        var nodes = CollectionsMarshal.AsSpan(this.graphNodes)[first..this.graphEnds[graph + 1].Nodes];
        MirDataflow.Grow(ref this.values, nodes.Length);
        MirDataflow.Grow(ref this.before, nodes.Length);
        foreach (var node in nodes)
        {
            MirDataflow.Grow(ref this.got, node + 1);
            MirDataflow.Grow(ref this.led, node + 1);
            MirDataflow.Grow(ref this.after, node + 1);
        }

        var outputs = flow.Nodes(ContractFlow.Result);
        var given = nodes.Length - outputs.Length;
        for (var at = 0; at < given; at++)
        {
            if (nodes[at] is >= 0 and var node)
            {
                this.values[at] = 0;
                foreach (var spot in this.SpotsAt(first + at))
                {
                    this.values[at] = this.sets.Union(this.values[at], this.Held(state, spot));
                }

                this.before[at] = this.got[node];
                this.got[node] = this.sets.Union(this.got[node], this.values[at]);
            }
        }

        foreach (var (from, to) in flow.Edges)
        {
            this.led[to] = this.sets.Union(this.led[to], this.got[from]);
        }

        var place = given;
        for (var input = inputs - 1; input >= 0; input--)
        {
            for (var p = flow.Nodes(input).Length - 1; p >= 0; p--)
            {
                if (nodes[--place] is not (>= 0 and var node))
                {
                    continue;
                }

                if (flow.Exit(input, p))
                {
                    var arriving = this.sets.Union(this.led[node], this.sets.Union(this.before[place], this.after[node]));
                    foreach (var spot in this.SpotsAt(first + place))
                    {
                        this.Enter(state, spot, arriving, 0);
                    }
                }

                this.after[node] = this.sets.Union(this.after[node], this.values[place]);
            }
        }

        MirDataflow.Grow(ref this.results, outputs.Length);
        for (var p = 0; p < outputs.Length; p++)
        {
            this.results[p] = outputs[p] is >= 0 and var node ? this.sets.Union(this.led[node], this.got[node]) : 0;
        }

        foreach (var node in nodes)
        {
            if (node >= 0)
            {
                (this.got[node], this.led[node], this.after[node]) = (0, 0, 0);
            }
        }

        this.Work += nodes.Length + flow.Edges.Length;
    }

    // Each local that an operand moves whole ends.
    private void EndMoved(int start, int count)
    {
        for (var o = start; o < start + count; o++)
        {
            if (this.body.Operands[o] is { Kind: MirOperandKind.Move, Place: var moved })
            {
                this.EndHolder(moved);
            }
        }
    }

    // A whole local's web ends: its own slots, and its groups' own that no other holder leads to.
    private void EndHolder(MirPlace place)
    {
        if (place is not { Root: >= 0 and var local, Projection: 0 })
        {
            return;
        }

        var web = this.current[local];
        for (var spot = this.spotFirst[web]; spot < this.spotCount && this.spots[spot].Web == web; spot++)
        {
            if (this.spots[this.Root(spot)].Slot is > Escaped and var slot && !this.others[slot])
            {
                this.Put(slot, 0);
                this.AddEntry(new(slot, 0, 0, Cleared, Issue: false));
            }
        }
    }

    // What stands at a spot: the Loans of each slot that it leads to.
    private int Held(ulong[] state, int spot)
    {
        var held = 0;
        foreach (var slot in this.SlotsOf(spot))
        {
            held = this.sets.Union(held, this.Now(state, slot));
        }

        return held;
    }

    // A set, and a Loan that the location issues with it, enter a spot's slots; ~spot: the storage of its group alone, E where the group has it.
    private void Enter(ulong[] state, int spot, int set, int own)
    {
        if ((set | own) == 0)
        {
            return;
        }

        if (spot < 0)
        {
            this.EnterSlot(state, Math.Max(this.spots[this.Root(~spot)].Slot, Escaped), set, own);
            return;
        }

        foreach (var slot in this.SlotsOf(spot))
        {
            this.EnterSlot(state, slot, set, own);
        }
    }

    private void EnterSlot(ulong[] state, int slot, int set, int own)
    {
        this.Put(slot, this.sets.Union(this.sets.Union(this.Now(state, slot), set), own));
        this.AddEntry(new(slot, set, own, Joined, Issue: own != 0));
        if (slot == Escaped)
        {
            this.eStores[this.planLocation] = this.sets.Union(this.sets.Union(this.eStores[this.planLocation], set), own);
        }
    }

    private void AddEntry(in Entry entry)
    {
        MirDataflow.Grow(ref this.entries, this.entryCount + 1);
        this.entries[this.entryCount++] = entry;
        this.Work++;
    }

    private int Now(ulong[] state, int slot) => this.changed[slot] ? this.now[slot] : (int)state[slot];

    private void Put(int slot, int set)
    {
        if (!this.changed[slot])
        {
            this.changed[slot] = true;
            this.settling.Add(slot);
        }

        this.now[slot] = set;
    }

    // The location's entries become the state.
    private void Settle(ulong[] state)
    {
        foreach (var slot in this.settling)
        {
            (state[slot], this.changed[slot]) = ((uint)this.now[slot], false);
        }

        this.settling.Clear();
    }

    // One union for each slot.
    private bool JoinSlots(Span<ulong> target, ReadOnlySpan<ulong> incoming)
    {
        var grew = false;
        for (var s = 0; s < target.Length; s++)
        {
            var union = (ulong)this.sets.Union((int)target[s], (int)incoming[s]);
            grew |= union != target[s];
            target[s] = union;
        }

        this.Work += target.Length;
        return grew;
    }
}
