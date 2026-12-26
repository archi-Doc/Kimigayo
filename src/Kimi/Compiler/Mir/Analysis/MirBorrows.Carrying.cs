// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's transfer over the slots (SPEC 15.6 rule R, 15.6.4; PLAN G3008): what each location does with the Loans that stand in them.
// Input: the state before the location, one set for each slot; what its values do by position (Reaching's SpotFlow, Webs) and what its bodies allow
// (Deliveries, CallFlow). It reads neither MirFlows nor a Type.
// Output: the location's entries, each a slot that ends or a set that enters one, in the order of the operation: read, move (what a call leaves in
// its operands' storage), relate (what lasts of it), end (the operands moved whole, the target stored whole, what is destroyed), begin (the target takes the value).
// Record and state: the entries are the record, what each step let in or ended, for the checks, and nothing is worked out from them. Word is the
// state while the location runs, each slot's set after what was planned so far; Settle writes it to the state that the dataflow carries.
// - A value takes the Loans that its spot's slots have. It enters where it goes at each position that is not exclusive in its own Type; what an
//   exclusive one leads to is in the taker's list already, with its Loans.
// - An exit takes what comes from ANOTHER place: a place's own Loans are in its storage, whichever of its slots that is.
// - What enters a slot goes on to the slots that it leads to (MirBorrows.Relations), one step, each an entry of its own.
// - In the naming run no slot takes a Loan whose own Origin outlives none of the slot's (MirBorrows.Outliving).
// - What a node, an exit or a result takes of a graph is united in one step (Unite), so no set of a part of it is made.
// Invariants: Enter alone adds to a slot, EndSlot alone empties one; an operand is read before anything is written, but a second `drop` of a location
// reads what the one before it left, and so does a part of a store (Assigned). A warm view allocates nothing.
// Must not: judge a relation, or end a Loan by its Place (MirBorrows.Solve's End, E8).
internal sealed partial class MirBorrows
{
    private readonly List<int> settling = []; // The slots that the location's entries change (Put).
    private readonly List<int> uniting = []; // What one receiver of a graph takes, until Unite.
    private readonly List<int> delivering = []; // The same of an input's storage: what its exits take.
    private Entry[] entries = []; // What the location puts into slots, in order.
    private int entryCount;
    private int planLocation; // The location that is planned.
    private bool joins; // Whether what it puts into a slot is not, or need not be, the value of one Place (MirBorrows.Inputs' Loose).

    // E's stores by location (SPEC 7.2.3's stores into storage the body does not own; DIAGNOSTICS' `Store`): the union of what its entries put into
    // E, from its last plan. A location's last plan in the forward solve is on its converged state, as the replay's is, so from the solve's end
    // every reached location holds the replay's sets. Read by R26-borrow's place (MirBorrows.Defaults) and by the Store witness of what a check
    // found in E (MirBorrows.Witnesses' EStore).
    private int[] eStores = [];
    private ulong[] now = []; // By slot: its word after the entries so far, where changed says so (Word).
    private bool[] changed = [];
    private int[] values = []; // By spot flow of the location, or by place of a graph: what is read there.
    private int[] got = []; // By node: what the operands bring there; empty between two graphs, as led and placeAt are.
    private int[] led = []; // By node: what comes there along the edges.
    private int[] placeAt = []; // By node: the first of its places, plus one; the next one is nextAt's.
    private int[] nextAt = []; // By place of a graph: the next one at its node, plus one.
    private int[] results = []; // By position of a call's result: its value.

    // A slot's word in the state: its Loans in the lower half, where it leads to in the upper one (Onward).
    private static int Placed(ulong word) => (int)(uint)word;

    private static ulong State(int placed, int onward) => (uint)placed | ((ulong)(uint)onward << 32);

    // Plans a location on the state before it.
    private void Transfer(ulong[] state, int block, int index, int location)
    {
        (this.entryCount, this.planLocation, this.joins) = (0, location, true);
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
                    this.EndHolder(state, statement.Place);
                    break;
                case MirStatementKind.Deliver or MirStatementKind.FakeRead:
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
                this.Deliver(state, this.deliveries[location], null);
                this.EndHolder(state, terminator.Place);
                break;
            case MirTerminatorKind.Goto or MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch:
            case MirTerminatorKind.Return or MirTerminatorKind.Unreachable:
                break;
            default:
                throw new InvalidOperationException($"The terminator kind {terminator.Kind} has no row here (InternalInvariant).");
        }
    }

    // An Assign: its values are read, its operands moved whole and its target stored whole end, then each value enters where it goes. A storage whose
    // Origins stay (Stays) takes the value's Loans, and so does all that it leads to by now, also where the value stood in that slot before the
    // storage led there. One that was not of the value's group is equal to it from then on (IsPart): what the value leads to takes the storage's own.
    // Each flow is read with what those before it brought and related, so the order of a value's parts decides nothing.
    private void Assigned(ulong[] state, in MirStatement statement, int location)
    {
        var (first, count) = this.spotFlowsAt[location];
        MirDataflow.Grow(ref this.values, count);
        for (var f = 0; f < count; f++)
        {
            ref readonly var flow = ref this.spotFlows[first + f];
            this.values[f] = flow.Kind == SpotFlowKind.Value && flow.From != IssuedHere ? this.Held(state, flow.From) : 0;
            if (this.classCount > 0 && this.IsPart(flow))
            {
                var own = this.sets.Add(0, this.OwnSlot(flow.To));
                this.GrowPlaces(2 * count);
                this.placeSlots[f] = this.sets.Remove(this.SlotSet([flow.From]), own);
                this.placeSlots[count + f] = own;
                this.Keep(state, f);
            }
        }

        var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
        var guard = statement.Place is { Projection: 0, Root: >= 0 and var root } && this.MarkerOf(root) == Marker.Guard ? this.sets.Add(0, Markers + root) : 0;
        this.joins = rvalue.Kind == MirRvalueKind.Aggregate || statement.Place.Projection != 0;
        this.Given(state, statement.Place, rvalue);
        this.EndMoved(state, rvalue.Start, rvalue.Count);
        this.EndHolder(state, statement.Place);
        for (var f = 0; f < count; f++)
        {
            ref readonly var flow = ref this.spotFlows[first + f];
            if (flow.Kind == SpotFlowKind.Value)
            {
                var own = flow.To == this.spotFirst[Math.Max(this.spots[flow.To].Web, 0)] ? guard : 0; // E7: what a guard candidate borrows carries its γ_H.
                this.Enter(state, flow.To, this.values[f], flow.From == IssuedHere ? this.sets.Add(own, this.loanBase + this.loanAt[location]) : own);
            }
        }

        for (var f = 0; f < count; f++)
        {
            ref readonly var flow = ref this.spotFlows[first + f];
            if (!this.Stays(flow, statement.Place))
            {
                continue;
            }

            var own = Placed(this.Word(state, this.OwnSlot(flow.To)));
            this.Enter(state, ~flow.To, this.Held(state, flow.From), 0);
            if (this.IsPart(flow))
            {
                foreach (var slot in this.sets.Elements(this.SideAt(state, f).To))
                {
                    this.EnterSlot(state, slot, own, 0);
                }

                this.Relate(state, f, count + f, both: true);
            }
        }

        this.Work += count;
    }

    // A call: its bodies, then its operands moved whole and its target stored whole end, and its result enters where it goes.
    private void Delivered(ulong[] state, in MirTerminator call, int location)
    {
        ref readonly var delivery = ref this.deliveries[location];
        var callee = call.Callee.Kind == MirCalleeKind.Value;
        this.Deliver(state, delivery, call);
        var tied = delivery.Count > 0 && call.Target >= 0 && this.Ties(delivery.Graph);
        if (tied)
        {
            this.KeepOperands(state, delivery.Graph);
        }

        if (delivery.Count > 0 && call.Target >= 0)
        {
            this.Given(state, call.Place, this.results.AsSpan(0, this.Flow(delivery.Graph).Nodes(ContractFlow.Result).Length));
        }

        this.EndMoved(state, call.Start, call.Count);
        if (callee && call.Operand.Kind == MirOperandKind.Move)
        {
            this.EndHolder(state, call.Operand.Place);
        }

        if (call.Target < 0)
        {
            return;
        }

        this.EndHolder(state, call.Place);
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

        if (tied)
        {
            this.Related(state, delivery.Graph, results: 1);
            this.Related(state, delivery.Graph, results: 2);
        }
    }

    // The bodies of a location one after another, each on what the one before it left: a call's callee first, else each a `drop`.
    private void Deliver(ulong[] state, in Delivery delivery, MirTerminator? call)
    {
        for (var graph = delivery.Graph; graph < delivery.Graph + delivery.Count; graph++)
        {
            this.Deliver(state, graph, graph == delivery.Graph ? call : null);
        }
    }

    // One body, the callee of `call` or a `drop`: what stands at each place of its inputs goes along the edges of its graph; an exit's storage takes
    // what comes there and what the other places at its node have. Its result's value, for the call to store.
    private void Deliver(ulong[] state, int graph, MirTerminator? call)
    {
        var flow = this.Flow(graph);
        this.deep |= this.replaying && flow.State == FlowState.Deep;
        this.limit |= this.replaying && flow.State == FlowState.Limited;
        var first = this.graphEnds[graph].Nodes;
        var nodes = CollectionsMarshal.AsSpan(this.graphNodes)[first..this.graphEnds[graph + 1].Nodes];
        MirDataflow.Grow(ref this.values, nodes.Length);
        MirDataflow.Grow(ref this.nextAt, nodes.Length);
        foreach (var node in nodes)
        {
            MirDataflow.Grow(ref this.got, node + 1);
            MirDataflow.Grow(ref this.led, node + 1);
            MirDataflow.Grow(ref this.placeAt, node + 1);
        }

        var outputs = flow.Nodes(ContractFlow.Result);
        var given = nodes.Length - outputs.Length;
        for (var at = given - 1; at >= 0; at--)
        {
            if (nodes[at] is >= 0 and var node)
            {
                foreach (var spot in this.SpotsAt(first + at))
                {
                    this.uniting.Add(this.Held(state, spot));
                }

                this.values[at] = this.Unite(this.uniting);
                (this.nextAt[at], this.placeAt[node]) = (this.placeAt[node], at + 1);
            }
        }

        for (var at = 0; at < given; at++)
        {
            if (nodes[at] is >= 0 and var node && this.placeAt[node] == at + 1)
            {
                this.GatherPlaces(node, -1);
                this.got[node] = this.Unite(this.uniting);
            }
        }

        for (var e = 0; e < flow.Edges.Length;)
        {
            var to = flow.Edges[e].To;
            this.uniting.Add(this.led[to]);
            for (; e < flow.Edges.Length && flow.Edges[e].To == to; e++)
            {
                this.uniting.Add(this.got[flow.Edges[e].From]);
            }

            this.led[to] = this.Unite(this.uniting);
        }

        var place = given;
        for (var input = (call?.Count ?? 0) - (call is { Callee.Kind: not MirCalleeKind.Value } ? 1 : 0); input >= 0; input--)
        {
            this.written = 0;
            for (var at = place - flow.Nodes(input).Length; this.carried > 0 && at < place; at++)
            {
                this.uniting.Add(nodes[at] >= 0 ? this.values[at] : 0);
            }

            var through = this.Unite(this.uniting);

            for (var p = flow.Nodes(input).Length - 1; p >= 0; p--)
            {
                if (nodes[--place] is >= 0 and var node && flow.Exit(input, p))
                {
                    this.uniting.Add(this.led[node]);
                    this.GatherPlaces(node, flow.Many(input, p) ? -1 : place); // One that is many is another place to itself.
                    this.Work += this.uniting.Count;
                    var arriving = this.Handed(call, flow, input, this.Unite(this.uniting));
                    this.Reached(state, this.SpotsAt(first + place), through);
                    this.delivering.Add(arriving);
                    foreach (var spot in this.SpotsAt(first + place))
                    {
                        this.Enter(state, spot, arriving, 0);
                    }
                }
            }

            this.Delivered(call, input, this.Unite(this.delivering));
        }

        MirDataflow.Grow(ref this.results, outputs.Length);
        for (var p = 0; p < outputs.Length; p++)
        {
            this.results[p] = outputs[p] is >= 0 and var node ? this.Handed(call, flow, ContractFlow.Result, this.sets.Union(this.led[node], this.got[node])) : 0;
        }

        foreach (var node in nodes)
        {
            if (node >= 0)
            {
                (this.got[node], this.led[node], this.placeAt[node]) = (0, 0, 0);
            }
        }

        this.Work += nodes.Length + flow.Edges.Length;
        if (this.Ties(graph))
        {
            this.Related(state, graph, results: 0);
        }
    }

    // What was gathered for one receiver, as one set.
    private int Unite(List<int> parts)
    {
        var set = this.sets.Union(CollectionsMarshal.AsSpan(parts));
        parts.Clear();
        return set;
    }

    // Gathers what the places at a node have, without that of one of them (-1: of each).
    private void GatherPlaces(int node, int without)
    {
        for (var at = this.placeAt[node] - 1; at >= 0; at = this.nextAt[at] - 1)
        {
            if (at != without)
            {
                this.uniting.Add(this.values[at]);
            }
        }
    }

    // Each local that an operand moves whole ends.
    private void EndMoved(ulong[] state, int start, int count)
    {
        for (var o = start; o < start + count; o++)
        {
            if (this.body.Operands[o] is { Kind: MirOperandKind.Move, Place: var moved })
            {
                this.EndHolder(state, moved);
            }
        }
    }

    // A whole local's web ends: its own slots, its groups' own and the other groups' own that its lists have, but those that last without it.
    private void EndHolder(ulong[] state, MirPlace place)
    {
        if (place is not { Root: >= 0 and var local, Projection: 0 })
        {
            return;
        }

        var web = this.current[local];
        for (var spot = this.spotFirst[web]; spot < this.spotCount && this.spots[spot].Web == web; spot++)
        {
            var own = this.spots[this.Root(spot)].Slot;
            foreach (var slot in this.SlotsOf(spot))
            {
                if ((slot == own || this.HasOthers(slot)) && ((this.spots[spot].Kind & SpotKind.Group) == 0 || !this.Lasts(slot, web)))
                {
                    this.EndSlot(state, slot);
                }
            }

            this.Work += this.runs[spot].Count;
        }
    }

    // Whether a group's own slot lasts past a web that ends: another web has it in a list and its holder is live after the location, if only for its
    // `drop` past the bound; or the location's own value takes the list that has it along.
    private bool Lasts(int slot, int ended)
    {
        for (var entry = this.leaders[slot]; entry >= 0; entry = this.leaderEntries[(2 * entry) + 1])
        {
            var web = this.leaderEntries[2 * entry];
            var local = this.webLocal[web];
            this.Work++;
            if (web != ended && (this.IsLive(this.holders[local]) || (this.drops.Count > 0 && this.dropHolders[local] is >= 0 and var drop && this.IsLive(drop))) &&
                this.WebAfter(local) == web)
            {
                return true;
            }
        }

        var (first, count) = this.spotFlowsAt[this.planLocation];
        for (var f = first; f < first + count; f++)
        {
            if (this.spotFlows[f].Kind is SpotFlowKind.Bring or SpotFlowKind.Group && this.SlotsOf(this.spotFlows[f].From).Contains(slot))
            {
                return true;
            }
        }

        return false;
    }

    // What stands at a spot: the Loans of each slot that it leads to.
    private int Held(ulong[] state, int spot)
    {
        var held = 0;
        foreach (var slot in this.SlotsOf(spot))
        {
            held = this.sets.Union(held, Placed(this.Word(state, slot)));
        }

        return held;
    }

    // A set, and a Loan that the location issues with it, enter a spot's slots and those that these lead to; ~spot: the storage of its group alone, E
    // where the group has it.
    private void Enter(ulong[] state, int spot, int set, int own)
    {
        if ((set | own) == 0)
        {
            return;
        }

        if (spot < 0)
        {
            this.EnterOnward(state, this.OwnSlot(~spot), set, own);
            return;
        }

        foreach (var slot in this.SlotsOf(spot))
        {
            this.EnterOnward(state, slot, set, own);
        }
    }

    private void EnterOnward(ulong[] state, int slot, int set, int own)
    {
        this.EnterSlot(state, slot, set, own);
        foreach (var other in this.sets.Elements(Onward(this.Word(state, slot))))
        {
            if (other != slot)
            {
                this.EnterSlot(state, other, set, own);
            }
        }
    }

    private void EnterSlot(ulong[] state, int slot, int set, int own)
    {
        if (slot > Escaped && slot <= this.carried)
        {
            return; // It has what its input had at the entry; what comes to that storage now, E has too.
        }

        set = this.Outliving(slot, this.Marking(slot, set));
        var word = this.Word(state, slot);
        this.Put(slot, State(this.sets.Union(this.sets.Union(Placed(word), set), own), Onward(word)));
        MirDataflow.Grow(ref this.entries, this.entryCount + 1);
        this.entries[this.entryCount++] = new(slot, set, own);
        this.Work++;
        if (slot == Escaped)
        {
            this.eStores[this.planLocation] = this.sets.Union(this.sets.Union(this.eStores[this.planLocation], set), own);
        }
    }

    private ulong Word(ulong[] state, int slot) => this.changed[slot] ? this.now[slot] : state[slot];

    private void Put(int slot, ulong word)
    {
        if (!this.changed[slot])
        {
            this.changed[slot] = true;
            this.settling.Add(slot);
        }

        this.now[slot] = word;
    }

    // The location's entries become the state.
    private void Settle(ulong[] state)
    {
        foreach (var slot in this.settling)
        {
            (state[slot], this.changed[slot]) = (this.now[slot], false);
            this.Hold(state, slot);
        }

        this.settling.Clear();
        this.Forget();
    }

    // One union for each slot, of its Loans and of where it leads: neither is closed.
    private bool JoinSlots(Span<ulong> target, ReadOnlySpan<ulong> incoming)
    {
        var grew = false;
        for (var s = 0; s < target.Length; s++)
        {
            var union = State(this.sets.Union(Placed(target[s]), Placed(incoming[s])), this.sets.Union(Onward(target[s]), Onward(incoming[s])));
            grew |= union != target[s];
            target[s] = union;
        }

        this.Work += target.Length;
        return grew;
    }

    /// <summary>What a location puts into a slot: a value's Loans, and what the location issues with it, a Loan or a guard's marker.</summary>
    private readonly record struct Entry(int Slot, int Value, int Own);
}
