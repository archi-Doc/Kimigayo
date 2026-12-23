// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a call allows (SPEC 15.6.4; PLAN G3008): stage 2 of a contract's graph, which Loans may go from one of its nodes to another by its
// declarations, by the callables that it hands its body, by what those hand theirs, and, of a definition nested in a body, by what its own
// body forms.
// Input: a contract's stage 1 (TyCtxt.Premises) with the callables it hands (TyCtxt.Handed); what a nested body forms (MirFormed), a graph of
// the same form; a validated program.
// Output: Flow, one row per stage-1 graph, by reference, for one version of the program; Close, the closure of a graph's bit rows. The rows of the last
// version are refilled in the order in which they are asked, so a warm version allocates nothing (as Binding.Positions' part maps), but for what nested
// bodies form.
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
    private readonly List<ContractRow> kept = new(); // Every row made so far; the first `taken` are this version's.
    private readonly MirFormed formed = new(types, new MirCases(types));

    // The rows being computed, in Tarjan's order, each with the lowest one that its computation reached and whether one asked for it open;
    // `asker` is the one whose computation asks (-1: none). Empty between questions.
    private readonly List<(ContractRow Row, int Low, bool Asked)> open = new();
    private readonly Dictionary<ContractFlow, int> openAt = new(ReferenceEqualityComparer.Instance);
    private int asker = -1;
    private int taken;
    private MirProgram? program;
    private ulong version;
    private ulong[] decided = []; // Decide's rows, and the same with what enters at a meet.
    private ulong[] entered = [];

    /// <summary>Gets the handed calls composed so far, for the scaling tests.</summary>
    internal int Work { get; private set; }

    /// <summary>Gets the bodies read for what nested ones form so far, for the scaling tests.</summary>
    internal int Bodies => this.formed.Bodies;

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

    /// <summary>Gets the contract that a call names, in the selected view.</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="cases">The case views, a view of the body selected.</param>
    /// <param name="body">The body.</param>
    /// <param name="call">The call.</param>
    /// <returns>What its declarations say; null for an intrinsic without a declaration, which relates nothing.</returns>
    internal static ContractFlow? Contract(TyCtxt types, MirCases cases, MirBody body, in MirTerminator call)
    {
        var callee = call.Callee;
        if (callee.Kind == MirCalleeKind.Value)
        {
            return types.Premises(cases.TypeOf(call.Operand), body.Consts[callee.Arg].Type, body.Key.Decl, cases.View);
        }

        return callee.Symbol is { } function ? types.Premises(function, callee.Subst, body.Key.Decl, cases.View) : null;
    }

    /// <summary>Gets the input of a contract that an operand of a call is given to.</summary>
    /// <param name="contract">The contract.</param>
    /// <param name="call">The call.</param>
    /// <param name="operand">The operand's index in the body, or -1 for a Value callee.</param>
    /// <returns>The input; null for a callee that is none, and where the contract has no node.</returns>
    internal static int? Input(ContractFlow contract, in MirTerminator call, int operand)
    {
        if (contract.Origins.IsEmpty)
        {
            return null;
        }

        var position = operand - call.Start;
        if (MirFlows.Template(call.Callee) >= 0)
        {
            return position;
        }

        if (call.Callee.Kind != MirCalleeKind.Value)
        {
            return MirCallee.Slot((contract.Callee ?? call.Callee.Symbol)!, position);
        }

        var receivers = contract.Inputs - call.Count;
        if (operand >= 0)
        {
            return position + receivers;
        }

        return receivers > 0 ? 0 : null;
    }

    /// <summary>Gets the operand of a call that an input of a contract is given, the inverse of <see cref="Input"/>.</summary>
    /// <param name="contract">The contract.</param>
    /// <param name="call">The call.</param>
    /// <param name="input">The input, or <see cref="ContractFlow.Result"/>.</param>
    /// <returns>The operand's position in the call, its Count for a Value callee; the result as it is.</returns>
    internal static short Operand(ContractFlow contract, in MirTerminator call, int input)
    {
        if (input < 0)
        {
            return (short)input;
        }

        if (call.Callee.Kind != MirCalleeKind.Value)
        {
            return (short)MirCallee.Position(contract.Callee ?? call.Callee.Symbol, input);
        }

        var receivers = contract.Inputs - call.Count;
        return (short)(input < receivers ? call.Count : input - receivers);
    }

    /// <summary>Gets what a call gives: its contract's result, or a default template's own parameter.</summary>
    /// <param name="call">The call.</param>
    /// <returns>The input, or <see cref="ContractFlow.Result"/>.</returns>
    internal static int Output(in MirTerminator call) => MirFlows.Template(call.Callee) is >= 0 and var slot ? slot : ContractFlow.Result;

    /// <summary>Gets the sequence that the Slice of a range retains beside its declaration (MirDescriptors.Retained; SPEC 5.6). An Origin of the sequence's
    /// elements stands at the same place of the Slice's, and the operand's own Origin at the Slice's own, never at an element's. Nothing is written below
    /// either one's shared layer, so an exclusive place is given this one way too.</summary>
    /// <param name="held">The operand's Type: a Slice, or a shared borrow of an array (MirTypes.SelectsByValue).</param>
    /// <returns>The sequence, whose first component is its element Type.</returns>
    internal static BoundType Retained(BoundType held) => held.Kind == BoundTypeKind.Slice ? held : held.Components[0];

    /// <summary>Gets what a call of a contract allows.</summary>
    /// <param name="program">The program whose calls ask.</param>
    /// <param name="premises">What the declarations say of the contract.</param>
    /// <returns>The row, final.</returns>
    internal ContractRow Flow(MirProgram program, ContractFlow premises)
    {
        this.Read(program);
        return this.Row(premises);
    }

    /// <summary>Gets what a nested body may move between the Origins of the bodies around it (SPEC 15.6.5), and its groups, which the body that
    /// owns the Origins decides.</summary>
    /// <param name="program">The program whose calls ask.</param>
    /// <param name="definition">The nested function or the Closure's definition.</param>
    /// <returns>The row, final, over the Origins that MIR's Types name in the body.</returns>
    internal ContractRow Formed(MirProgram program, BindingSymbol definition)
    {
        this.Read(program);
        return this.Row(this.formed.Of(program, definition));
    }

    /// <summary>Adds the relations that the nested bodies form which a body names where a view of it reaches, between two Origins of that body.</summary>
    /// <param name="program">The program.</param>
    /// <param name="body">The body.</param>
    /// <param name="view">The view.</param>
    /// <param name="pairs">What receives them: a Loan at the first may come to the second.</param>
    internal void AddFormed(MirProgram program, MirBody body, long view, List<(BoundOrigin From, BoundOrigin To)> pairs)
    {
        this.Read(program);
        foreach (var definition in this.formed.Named(body, view))
        {
            var row = this.Formed(program, definition);
            var origins = row.Premises.Origins;
            for (var from = 0; from < origins.Length; from++)
            {
                for (var to = 0; to < origins.Length && this.Shows(origins[from], body); to++)
                {
                    if (from != to && row.Edge(from, to) && this.Shows(origins[to], body))
                    {
                        pairs.Add((origins[from], origins[to]));
                    }
                }
            }
        }
    }

    /// <summary>Gets a row's rows with the pairs that the body of a call adds to them, closed, and with what enters at a stored meet.</summary>
    /// <param name="row">The contract's row, which stays as it is.</param>
    /// <param name="pairs">The pairs, one node leading to the other each; one at a node that is placed at `static` adds nothing.</param>
    /// <returns>The rows, valid until the next question.</returns>
    internal ReadOnlySpan<ulong> Decide(ContractRow row, List<(short From, short To)> pairs)
    {
        if (pairs.Count == 0)
        {
            return row.Rows;
        }

        var premises = row.Premises;
        MirDataflow.Grow(ref this.decided, row.Closed.Length);
        var rows = this.decided.AsSpan(0, row.Closed.Length);
        row.Closed.CopyTo(rows);
        foreach (var (from, to) in pairs)
        {
            if (premises.Leads(from, from) && premises.Leads(to, to))
            {
                rows[(from * premises.Words) + (to >> 6)] |= 1UL << to;
            }
        }

        Close(rows, premises.Origins.Length);
        if (premises.Meets.Length == 0)
        {
            return rows;
        }

        MirDataflow.Grow(ref this.entered, rows.Length);
        var entered = this.entered.AsSpan(0, rows.Length);
        Enter(rows, premises, entered);
        return entered;
    }

    // One round at one meet: each node that leads to it, but one that stands at a slot already, enters every slot; whether that changed a row.
    private static bool Enter(ReadOnlySpan<ulong> closed, ContractFlow premises, StoredMeet meet, Span<ulong> into)
    {
        var changed = false;
        for (var from = 0; from < premises.Origins.Length; from++)
        {
            if (!premises.Has(closed, from, meet.Node) || AtSlot(premises, meet, from))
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

    // Whether a node stands at a slot of a meet already.
    private static bool AtSlot(ContractFlow premises, StoredMeet meet, int from)
    {
        foreach (var slot in meet.Slots)
        {
            if (premises.Proven(from, slot))
            {
                return true;
            }
        }

        return false;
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

    // Whether an Origin is one of a body, not one that a signature in it chooses per call, nor a hidden part's.
    private bool Shows(BoundOrigin origin, MirBody body) => origin.OwnedType is null && !types.IsCalleeOrigin(origin, null, body.Key.Body);

    // Drops what was read of another program or of another version of it.
    private void Read(MirProgram program)
    {
        if (!ReferenceEquals(program, this.program) || program.Version != this.version)
        {
            (this.program, this.version) = (program, program.Version);
            this.rows.Clear();
            this.taken = 0;
            this.formed.Clear();
        }
    }

    // A row, computed once outside every cycle. One that is asked for while it is computed answers with what it has; the first row of a cycle
    // then grows every row of it in rounds, each from what it has, until a round changes none, before it answers its asker, and all of them are
    // final. A round begins at the row that was asked last, so what one learns goes down a chain of askers in it. Rows only grow, over finitely
    // many nodes, so the rounds end. A callee that is open at HandedBound instances hands a larger one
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

        var row = this.Take(premises);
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
            for (var i = stack.Count - 1; i >= index; i--)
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

    // A row with what the declarations say, in the storage of one that an earlier version took.
    private ContractRow Take(ContractFlow premises)
    {
        if (this.taken == this.kept.Count)
        {
            this.kept.Add(new());
        }

        var row = this.kept[this.taken++];
        row.Begin(premises);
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

    // The calls that a contract's body makes as far as its row knows them, beside those of the callables it is handed: what the nested bodies form that
    // it names, or that is its own; each of these meets it at the Origins that both have. One node relates to itself alone.
    private void AddNested(ContractRow row)
    {
        var premises = row.Premises;
        var definitions = premises.Callee is { } callee && MirFormed.IsNested(types, callee) ? [callee] : premises.Named;
        foreach (var definition in definitions.AsSpan(0, premises.Origins.Length < 2 ? 0 : definitions.Length))
        {
            var own = this.formed.Of(this.program!, definition);
            var places = new List<HandedPlace>();
            for (var i = 0; i < own.Origins.Length; i++)
            {
                foreach (var node in types.NodesOf(premises, own.Origins[i]))
                {
                    places.Add(new(node, (short)i, Given: true, Taken: true));
                }
            }

            row.Calls.Add(new(own, [.. places]));
        }
    }

    // Adds to a row what each callable that its contract hands may do, by the callable's own row, and closes it; whether that changed it.
    private bool Grow(ContractRow row)
    {
        var changed = false;
        if (!row.Read)
        {
            row.Read = true;
            row.Calls.AddRange(types.Handed(row.Premises));
            this.AddNested(row);
        }

        foreach (var (contract, places) in row.Calls)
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
    private readonly List<ulong> unseen = new();
    private readonly List<FlowTie> ties = new();
    private ulong[] edges = []; // Closed, of the declarations and the handed callables alone; as `entered`, longer than the rows where another contract had more.
    private ulong[] entered = []; // The same with what enters at a stored meet (MirContracts.Enter); only of a contract with one.
    private ulong[] group = []; // AddUnseen's.
    private bool tied;

    /// <summary>Gets what the declarations say of the contract: its nodes, their places and its exits.</summary>
    internal ContractFlow Premises { get; private set; } = ContractFlow.None;

    /// <summary>Gets the calls that the row composes, once it does (<see cref="Read"/>).</summary>
    internal List<HandedCall> Calls { get; } = new();

    /// <summary>Gets or sets a value indicating whether <see cref="Calls"/> has them.</summary>
    internal bool Read { get; set; }

    /// <summary>Gets what the row is worth: the least of what its own premises and the rows it composes are.</summary>
    internal FlowState State { get; private set; }

    /// <summary>Gets the rows that every reader is given, closed, with what enters at a stored meet.</summary>
    internal ReadOnlySpan<ulong> Rows => (this.Enters ? this.entered : this.edges).AsSpan(0, this.Premises.Rows.Length);

    /// <summary>Gets the rows without what enters at a stored meet, over which nothing is closed.</summary>
    internal ReadOnlySpan<ulong> Closed => this.edges.AsSpan(0, this.Premises.Rows.Length);

    /// <summary>Gets the groups of the callables whose own contract is not known, as <see cref="ContractFlow.StatedUnseen"/>, those that a handed
    /// callable is handed among them.</summary>
    internal ReadOnlySpan<ulong> Unseen => CollectionsMarshal.AsSpan(this.unseen);

    /// <summary>Gets what the call ties, where it has no group that adds an edge (<see cref="ContractFlow.Tie"/>).</summary>
    internal ReadOnlySpan<FlowTie> Tied
    {
        get
        {
            if (!this.tied)
            {
                this.tied = true;
                this.Premises.Tie(this.Rows, this.ties);
            }

            return CollectionsMarshal.AsSpan(this.ties);
        }
    }

    private bool Enters => this.Premises.Meets.Length > 0;

    /// <summary>Makes the row that of a contract, with what its declarations say; its storage stays.</summary>
    /// <param name="premises">What they say.</param>
    internal void Begin(ContractFlow premises)
    {
        (this.Premises, this.State, this.Read, this.tied) = (premises, premises.State, false, false);
        this.Calls.Clear();
        this.ties.Clear();
        this.unseen.Clear();
        this.unseen.AddRange(premises.StatedUnseen);
        MirDataflow.Grow(ref this.edges, premises.Rows.Length);
        premises.Rows.CopyTo(this.edges);
        this.Enter();
    }

    /// <summary>Gets whether a Loan at one node may stand at another after the call; each may at itself, unless it is placed at `static`.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <returns>Whether it may.</returns>
    internal bool Edge(int from, int to) => this.Premises.Has(this.Rows, from, to);

    /// <summary>Adds an edge, but none at a node that is placed at `static`, and none back from a stored meet to a slot of it: that one is entered
    /// after the closing (<see cref="MirContracts.Enter(ReadOnlySpan{ulong}, ContractFlow, Span{ulong})"/>), and none is closed over it.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <returns>Whether the row changed.</returns>
    internal bool Add(int from, int to)
    {
        if (this.Premises.Has(this.edges, from, to) || !this.Premises.Leads(from, from) || !this.Premises.Leads(to, to) || this.Premises.GivesBack(from, to))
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
        var changed = false;
        for (var start = 0; start < own.unseen.Count; start += own.Premises.GroupWords)
        {
            MirDataflow.Grow(ref this.group, this.Premises.GroupWords);
            var nodes = this.group.AsSpan(0, this.Premises.GroupWords);
            nodes.Clear();
            var (first, more, takes) = (-1, false, false);
            foreach (var place in places)
            {
                if ((own.unseen[start + (place.Own >> 6)] & (1UL << place.Own)) != 0)
                {
                    nodes[place.Node >> 6] |= 1UL << place.Node;
                    more |= first >= 0 && first != place.Node;
                    first = first < 0 ? place.Node : first;
                }

                if ((own.unseen[start + own.Premises.Words + (place.Own >> 6)] & (1UL << place.Own)) != 0)
                {
                    nodes[this.Premises.Words + (place.Node >> 6)] |= 1UL << place.Node;
                    takes = true;
                }
            }

            changed |= more && takes && ContractFlow.AddGroup(this.unseen, nodes);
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
        MirContracts.Close(this.edges.AsSpan(0, this.Premises.Rows.Length), this.Premises.Origins.Length);
        this.Enter();
    }

    private void Enter()
    {
        if (this.Enters)
        {
            MirDataflow.Grow(ref this.entered, this.Premises.Rows.Length);
            MirContracts.Enter(this.Closed, this.Premises, this.entered.AsSpan(0, this.Premises.Rows.Length));
        }
    }
}
