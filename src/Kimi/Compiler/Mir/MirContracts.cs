// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a call allows (SPEC 15.6.4; PLAN G3008): stage 2 of a contract's graph, which Loans may go from one of its nodes to another by its
// declarations, by the callables that it hands its body, and by what those hand theirs.
// Input: a contract's stage 1 (TyCtxt.Premises) with the callables it hands (TyCtxt.Handed); a validated program.
// Output: Flow, one row per stage-1 graph, by reference, for one version of the program; Close, the closure of a graph's bit rows.
// Invariants: a handed callable is one more call: what is given to it at one place may come back at each place that its own row leads to; the
// rows that ask each other are their least fixed point, whichever is asked first (Row); a node that is placed at `static` has no edge; what
// enters at a meet that a declared Type stores a part at enters each slot of that Type (Enter), which no other edge is closed over.
// Must not: judge a relation, read a body's relations or its Loans, write into TyCtxt or the program, or decide what a callable does whose
// contract it does not know: that is a group, which each call decides (ContractRow.Unseen).

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

/// <summary>What calls allow, for one version of a program.</summary>
/// <param name="types">The Type context.</param>
internal sealed class MirContracts(TyCtxt types)
{
    private readonly Dictionary<ContractFlow, ContractRow> rows = new(ReferenceEqualityComparer.Instance);

    // The rows being computed, in Tarjan's order, each with the lowest one that its computation reached and whether one asked for it open;
    // `asker` is the one whose computation asks (-1: none). Empty between questions.
    private readonly List<(ContractRow Row, int Low, bool Asked)> open = new();
    private readonly Dictionary<ContractFlow, int> openAt = new(ReferenceEqualityComparer.Instance);
    private int asker = -1;
    private MirProgram? program;
    private ulong version;

    /// <summary>Gets the handed calls composed so far, for the scaling tests.</summary>
    internal int Work { get; private set; }

    /// <summary>Closes the rows of a graph: what one node leads to, each that leads to it does.</summary>
    /// <param name="rows">The rows, one after another, a bit for each node.</param>
    /// <param name="count">The number of nodes.</param>
    internal static void Close(Span<ulong> rows, int count)
    {
        var words = (count + 63) >> 6;
        for (var by = 0; by < count; by++)
        {
            var word = by >> 6;
            var bit = 1UL << by;
            var through = rows.Slice(by * words, words);
            for (var from = 0; from < count; from++)
            {
                if (from != by && (rows[(from * words) + word] & bit) != 0)
                {
                    var row = rows.Slice(from * words, words);
                    for (var i = 0; i < words; i++)
                    {
                        row[i] |= through[i];
                    }
                }
            }
        }
    }

    /// <summary>Adds to a graph's closed rows what enters at a meet at which a declared Type stores a part (SPEC 15.6): it enters each slot that the
    /// part stands at, where a reader of the part finds it. What stands at one of the slots is at the meet already and enters no other one.</summary>
    /// <param name="closed">The rows, closed, which stay so: no edge is closed over one that is added here.</param>
    /// <param name="premises">The graph.</param>
    /// <param name="into">What receives the rows with the edges back.</param>
    internal static void Enter(ReadOnlySpan<ulong> closed, ContractFlow premises, Span<ulong> into)
    {
        closed.CopyTo(into);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var meet in premises.Meets)
            {
                changed |= Enter(closed, premises, meet, into);
            }
        }
    }

    /// <summary>Gets what a call of a contract allows.</summary>
    /// <param name="program">The program whose calls ask.</param>
    /// <param name="premises">What the declarations say of the contract.</param>
    /// <returns>The row, final.</returns>
    internal ContractRow Flow(MirProgram program, ContractFlow premises)
    {
        if (!ReferenceEquals(program, this.program) || program.Version != this.version)
        {
            (this.program, this.version) = (program, program.Version);
            this.rows.Clear();
        }

        return this.Row(premises);
    }

    // One round at one meet: each node that leads to it, but one that stands at a slot already, enters every slot; whether that changed a row.
    private static bool Enter(ReadOnlySpan<ulong> closed, ContractFlow premises, StoredMeet meet, Span<ulong> into)
    {
        var changed = false;
        for (var from = 0; from < premises.Origins.Length; from++)
        {
            if (!premises.Has(closed, from, meet.Node) || Array.Exists(meet.Slots, slot => premises.Proven(from, slot)))
            {
                continue;
            }

            foreach (var slot in meet.Slots)
            {
                changed |= Join(into, from, slot, premises.Words);
            }
        }

        return changed;
    }

    // Adds one row to another; whether that changed it.
    private static bool Join(Span<ulong> rows, int into, int row, int words)
    {
        var changed = false;
        for (var i = 0; i < words; i++)
        {
            ref var word = ref rows[(into * words) + i];
            var joined = word | rows[(row * words) + i];
            changed |= joined != word;
            word = joined;
        }

        return changed;
    }

    // A row, computed once outside every cycle. One that is asked for while it is computed answers with what it has; the first row of a cycle
    // then grows every row of it in rounds, each from what it has, until a round changes none, before it answers its asker, and all of them are
    // final. Rows only grow, over finitely many nodes, so the rounds end. A callee that is open at HandedBound instances hands a larger one
    // each time: its row there is its declarations' alone, at the limit, and is not kept.
    private ContractRow Row(ContractFlow premises)
    {
        if (this.rows.TryGetValue(premises, out var known))
        {
            return known;
        }

        var stack = this.open;
        if (this.openAt.TryGetValue(premises, out var at))
        {
            CollectionsMarshal.AsSpan(stack)[at].Asked = true;
            this.Lower(at);
            return stack[at].Row;
        }

        var row = new ContractRow(premises);
        if (premises.Callee is { } callee && this.Recurrence(callee) >= TyCtxt.HandedBound)
        {
            row.Join(FlowState.Deep);
            return row;
        }

        var (index, before) = (stack.Count, this.asker);
        stack.Add((row, index, false));
        this.openAt.Add(premises, index);
        this.asker = index;
        this.Grow(row);
        this.asker = before;
        var (_, low, asked) = stack[index];
        if (low < index)
        {
            this.Lower(low); // A member of a cycle that begins below.
            return row;
        }

        for (var changed = asked || stack.Count > index + 1; changed;)
        {
            changed = false;
            for (var i = index; i < stack.Count; i++)
            {
                this.asker = i;
                changed |= this.Grow(stack[i].Row);
            }

            this.asker = before;
        }

        for (var i = index; i < stack.Count; i++)
        {
            this.rows.Add(stack[i].Row.Premises, stack[i].Row);
            this.openAt.Remove(stack[i].Row.Premises);
        }

        stack.RemoveRange(index, stack.Count - index);
        return row;
    }

    // How many of the rows being computed are a callee's, each at an instance of its own.
    private int Recurrence(BindingSymbol callee)
    {
        var count = 0;
        foreach (var (row, _, _) in this.open)
        {
            count += ReferenceEquals(row.Premises.Callee, callee) ? 1 : 0;
        }

        return count;
    }

    // The row that asks is in the cycle of the one at `at`.
    private void Lower(int at)
    {
        if (this.asker >= 0)
        {
            ref var row = ref CollectionsMarshal.AsSpan(this.open)[this.asker];
            row.Low = Math.Min(row.Low, at);
        }
    }

    // Adds to a row what each callable that its contract hands may do, by the callable's own row, and closes it; whether that changed it.
    private bool Grow(ContractRow row)
    {
        var changed = false;
        foreach (var (contract, places) in types.Handed(row.Premises))
        {
            this.Work++;
            var own = this.Row(contract);
            changed |= row.Join(own.State);
            foreach (var given in places)
            {
                foreach (var taken in places)
                {
                    changed |= given.Given && taken.Taken && own.Edge(given.Own, taken.Own) && row.Add(given.Node, taken.Node);
                }
            }

            changed |= row.AddUnseen(own, places);
        }

        if (changed)
        {
            row.Close();
        }

        return changed;
    }
}

/// <summary>What a call of a contract allows (SPEC 15.6.4): where a Loan at one node may stand after it.</summary>
internal sealed class ContractRow
{
    private readonly ulong[] edges; // Closed, of the declarations and the handed callables alone.
    private readonly ulong[] entered; // The same with what enters at a stored meet (MirContracts.Enter), which every reader is given.
    private readonly List<ulong> unseen;
    private FlowTie[]? tied;

    /// <summary>Initializes a new instance of the <see cref="ContractRow"/> class with what the declarations say.</summary>
    /// <param name="premises">What they say.</param>
    internal ContractRow(ContractFlow premises)
    {
        (this.Premises, this.edges, this.unseen, this.State) = (premises, premises.Rows.ToArray(), [.. premises.StatedUnseen], premises.State);
        this.entered = premises.Meets.Length == 0 ? this.edges : new ulong[this.edges.Length];
        this.Enter();
    }

    /// <summary>Gets what the declarations say of the contract: its nodes, their places and its exits.</summary>
    internal ContractFlow Premises { get; }

    /// <summary>Gets what the row is worth: the least of what its own premises and the rows it composes are.</summary>
    internal FlowState State { get; private set; }

    /// <summary>Gets the groups of the callables whose own contract is not known, as <see cref="ContractFlow.StatedUnseen"/>, those that a handed
    /// callable is handed among them.</summary>
    internal ReadOnlySpan<ulong> Unseen => CollectionsMarshal.AsSpan(this.unseen);

    /// <summary>Gets what the call ties, where it has no group that adds an edge (<see cref="ContractFlow.Tie"/>).</summary>
    internal ReadOnlySpan<FlowTie> Tied
    {
        get
        {
            if (this.tied is null)
            {
                var ties = new List<FlowTie>();
                this.Premises.Tie(this.entered, ties);
                this.tied = [.. ties];
            }

            return this.tied;
        }
    }

    /// <summary>Gets whether a Loan at one node may stand at another after the call; each may at itself, unless it is placed at `static`.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <returns>Whether it may.</returns>
    internal bool Edge(int from, int to) => this.Premises.Has(this.entered, from, to);

    /// <summary>Adds an edge, but none at a node that is placed at `static`.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <returns>Whether the row changed.</returns>
    internal bool Add(int from, int to)
    {
        if (this.Premises.Has(this.edges, from, to) || !this.Premises.Leads(from, from) || !this.Premises.Leads(to, to))
        {
            return false;
        }

        this.edges[(from * this.Premises.Words) + (to >> 6)] |= 1UL << to;
        return true;
    }

    /// <summary>Adds the groups of a handed callable's row at the nodes that it meets this contract at.</summary>
    /// <param name="own">The callable's row.</param>
    /// <param name="places">Where the two meet.</param>
    /// <returns>Whether the row changed.</returns>
    internal bool AddUnseen(ContractRow own, HandedPlace[] places)
    {
        var (changed, words) = (false, own.Premises.Words);
        for (var start = 0; start < own.unseen.Count; start += words)
        {
            var group = new ulong[this.Premises.Words];
            var (first, more) = (-1, false);
            foreach (var place in places)
            {
                if ((own.unseen[start + (place.Own >> 6)] & (1UL << place.Own)) != 0)
                {
                    group[place.Node >> 6] |= 1UL << place.Node;
                    more |= first >= 0 && first != place.Node;
                    first = first < 0 ? place.Node : first;
                }
            }

            changed |= more && ContractFlow.AddGroup(this.unseen, group);
        }

        return changed;
    }

    /// <summary>Takes the worth of another row that this one composes.</summary>
    /// <param name="state">Its worth.</param>
    /// <returns>Whether this one's changed.</returns>
    internal bool Join(FlowState state)
    {
        var changed = state > this.State;
        this.State = changed ? state : this.State;
        return changed;
    }

    /// <summary>Closes the edges (<see cref="MirContracts.Close"/>), and adds what enters at a stored meet.</summary>
    internal void Close()
    {
        MirContracts.Close(this.edges, this.Premises.Origins.Length);
        this.Enter();
    }

    private void Enter()
    {
        if (!ReferenceEquals(this.entered, this.edges))
        {
            MirContracts.Enter(this.edges, this.Premises, this.entered);
        }
    }
}
