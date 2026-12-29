// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns what a call allows (SPEC 15.6.4; PLAN G3008): stage 2 of a contract's graph, which Loans may go from one of its nodes to another by its
// declarations, by the callables that it hands its body, by what those hand theirs, and, of a definition nested in a body, by what its own
// body forms.
// Input: a contract's stage 1 (TyCtxt.Premises) with the callables it hands (TyCtxt.Handed); what a nested body forms (MirFormed), a graph of
// the same form; a validated program.
// Output: Flow, one row per stage-1 graph, by reference; Close, the closure of a graph's bit rows. The rows and what nested bodies form hold until an
// edit, as stage 1 does (TyCtxt.Edits): a version without one has the same bodies and judgments, so it composes and allocates nothing.
// Invariants: a handed callable is one more call: what is given to it at one place may come back at each place that its own row leads to; the
// rows that ask each other, or themselves, are their least fixed point, whichever is asked first (Row); what enters at a meet that a declared Type stores a part at
// enters each slot of that Type (Enter), which no other edge is closed over.
// Must not: judge a relation, read a body's relations or its Loans, write into TyCtxt or the program, or decide what a callable does whose
// contract it does not know: that is a group, which each call decides (ContractRow.Unseen).

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

/// <summary>What calls allow, for one program until an edit.</summary>
/// <param name="types">The Type context.</param>
internal sealed class MirContracts(TyCtxt types)
{
    private readonly Dictionary<ContractFlow, ContractRow> rows = new(ReferenceEqualityComparer.Instance);
    private readonly MirFormed formed = new(types, new MirCases(types));
    private readonly List<FlowPair> closurePairs = new(); // AddFormed's.

    // The rows being computed, in Tarjan's order, each with the lowest one that its computation reached and whether one asked for it open;
    // `asker` is the one whose computation asks (-1: none). Empty between questions.
    private readonly List<(ContractRow Row, int Low, bool Asked)> open = new();
    private readonly Dictionary<ContractFlow, int> openAt = new(ReferenceEqualityComparer.Instance);
    private int asker = -1;
    private MirProgram? program;
    private int edits; // TyCtxt.Edits.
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

    /// <summary>Adds the relations that the nested bodies form whose callables a body has in a view (<see cref="MirFormed.Named"/>), between two Origins of that
    /// body, and at each Type of a Closure those of its own Origins with the ones that they stand for in the Closure's body, where that one relates them.</summary>
    /// <param name="program">The program.</param>
    /// <param name="body">The body.</param>
    /// <param name="view">The view.</param>
    /// <param name="pairs">What receives them: a Loan at the first may come to the second.</param>
    internal void AddFormed(MirProgram program, MirBody body, long view, List<(BoundOrigin From, BoundOrigin To)> pairs)
    {
        this.Read(program);
        var (definitions, closures) = this.formed.Named(body, view);
        foreach (var definition in definitions)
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

        foreach (var (closure, environment) in closures)
        {
            var row = this.Formed(program, closure.Symbol!);
            types.Pair(closure, environment, OriginVariance.Covariant, this.closurePairs);
            foreach (var (own, named, at) in this.closurePairs)
            {
                if (!ReferenceEquals(own, named) && this.Shows(own, body) && this.Shows(named, body) && this.Relates(row, named, body))
                {
                    pairs.Add(at == OriginVariance.Contravariant ? (named, own) : (own, named));
                    if (at == OriginVariance.Invariant)
                    {
                        pairs.Add((named, own));
                    }
                }
            }
        }
    }

    /// <summary>Gets a row's rows with the pairs that the body of a call adds to them and without those that it bars, closed, and with what enters at a stored meet.</summary>
    /// <param name="row">The contract's row, which stays as it is.</param>
    /// <param name="pairs">The pairs, one node leading to the other each.</param>
    /// <param name="barred">The pairs of which the first does not lead to the other by itself.</param>
    /// <returns>The rows, valid until the next question.</returns>
    internal ReadOnlySpan<ulong> Decide(ContractRow row, List<(short From, short To)> pairs, List<(short From, short To)> barred)
    {
        if (pairs.Count == 0 && barred.Count == 0)
        {
            return row.Rows;
        }

        var premises = row.Premises;
        MirDataflow.Grow(ref this.decided, row.Closed.Length);
        var rows = this.decided.AsSpan(0, row.Closed.Length);
        row.Closed.CopyTo(rows);
        foreach (var (from, to) in pairs)
        {
            rows[(from * premises.Words) + (to >> 6)] |= 1UL << to;
        }

        foreach (var (from, to) in barred)
        {
            rows[(from * premises.Words) + (to >> 6)] &= ~(1UL << to);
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

    // Whether a Loan at a node stands at a slot of a meet already.
    private static bool AtSlot(ContractFlow premises, StoredMeet meet, int from)
    {
        foreach (var slot in meet.Slots)
        {
            if (premises.Has(premises.Rows, from, slot))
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

    // Whether an Origin is one of a body, not `static`, nor one that a signature in it chooses per call, nor a hidden part's.
    private bool Shows(BoundOrigin origin, MirBody body) => origin is { OwnedType: null, Kind: not OriginKind.Static } && !types.IsCalleeOrigin(origin, null, body.Key.Body);

    // Whether a nested body forms a relation of an Origin with another one of the bodies around it, a hidden part's among them, or leaves that to a body that it does not
    // see: only such a relation belongs to the Type of its callable (SPEC 15.6.5), where a named Origin alone bounds the value's own one and passes no Loan (SPEC 15.6).
    private bool Relates(ContractRow row, BoundOrigin origin, MirBody body)
    {
        var node = row.Premises.Node(origin);
        for (var i = 0; node >= 0 && i < row.Premises.Origins.Length; i++)
        {
            var other = row.Premises.Origins[i];
            if (i != node && (row.Edge(node, i) || row.Edge(i, node)) && (other.OwnedType is not null || this.Shows(other, body)))
            {
                return true;
            }
        }

        for (var group = 0; node >= 0 && group < row.Unseen.Length; group += row.Premises.GroupWords)
        {
            if ((row.Unseen[group + (node >> 6)] & (1UL << node)) != 0)
            {
                return true;
            }
        }

        return false;
    }

    // Drops what was read of another program, or before an edit: without one, each version has the same bodies, judgments and stage 1.
    private void Read(MirProgram program)
    {
        if (!ReferenceEquals(program, this.program) || types.Edits != this.edits)
        {
            (this.program, this.edits) = (program, types.Edits);
            this.rows.Clear();
            this.formed.Clear();
        }
    }

    // A row, computed once where it reads no row that still grows. One that is asked for while it is computed answers with what it has, and one that
    // a call leaves to itself reads its own (LeavesToItself); the first row of a cycle, or that one alone,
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

        for (var changed = asked || stack.Count > index + 1 || row.LeavesToItself; changed;)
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
    // it names, or that is its own; each of these meets it at the Origins that both have, a Closure's at those of its Type, one call for each of these. One node relates to itself alone.
    private void AddNested(ContractRow row)
    {
        var premises = row.Premises;
        var definitions = premises.Callee is { } callee && MirFormed.IsNested(types, callee) ? [callee] : premises.Named;
        foreach (var definition in definitions.AsSpan(0, premises.Origins.Length < 2 ? 0 : definitions.Length))
        {
            var own = this.formed.Of(this.program!, definition);
            var calls = row.Calls.Count;
            foreach (var at in premises.Closures)
            {
                if (ReferenceEquals(at.Key.Symbol, definition))
                {
                    row.Calls.Add(new(own, this.Meets(premises, own, at), []));
                }
            }

            if (row.Calls.Count == calls)
            {
                row.Calls.Add(new(own, this.Meets(premises, own, null), []));
            }
        }
    }

    // Where what a nested body forms meets a contract that has its callable, at a Type of the Closure or, without one, by the Origins that both have.
    private HandedPlace[] Meets(ContractFlow premises, ContractFlow own, KeyValuePair<BoundType, BoundType>? closure)
    {
        var places = new List<HandedPlace>();
        if (closure is var (type, environment))
        {
            types.Meet(type, environment, OriginVariance.Covariant, own, origin => (short)premises.Node(origin), places);
        }

        for (var i = 0; i < own.Origins.Length; i++)
        {
            foreach (var node in types.NodesOf(premises, own.Origins[i]))
            {
                if (!places.Exists(x => x.Own == i && x.Node != node))
                {
                    places.Add(new(node, (short)i, Given: true, Taken: true));
                }
            }
        }

        return [.. places];
    }

    // Adds to a row what each callable that its contract hands may do, by the callable's own row, and closes it; whether that changed it.
    private bool Grow(ContractRow row)
    {
        var changed = false;
        if (!row.Read)
        {
            row.Read = true;
            row.Calls.AddRange(types.Handed(row.Premises));
            row.TakeStated();
            this.AddNested(row);
        }

        foreach (var (contract, places, failed) in row.Calls)
        {
            this.Work++;
            var own = this.Row(contract);
            changed |= row.Join(own.State);
            foreach (var given in places)
            {
                foreach (var taken in places)
                {
                    changed |= own.Gives(given) && own.Takes(taken) && own.Passes(given.Own, taken.Own, failed) && row.Add(given.Node, taken.Node);
                }
            }

            changed |= row.AddUnseen(own, places, failed);
        }

        changed |= row.AddClauses();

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
    private readonly List<ulong> unseen;
    private readonly List<ulong> handed = []; // `unseen` without what the requirement itself may do (AddClauses).
    private readonly List<FlowTie> ties = new();
    private readonly ulong[] edges; // Closed, of the declarations and the handed callables alone.
    private readonly ulong[] entered; // The same with what enters at a stored meet (MirContracts.Enter); `edges` itself of a contract without one.
    // Of a requirement with clauses: ContractFlow.Links with what the handed callables add. It is `edges` without what the clauses' evidence owes: that bounds a region, so a Loan that is
    // given follows it, but a clause passes none on by it (SPEC 15.6.4: only as far as what the reference gives relates its Types).
    private readonly ulong[]? links;
    private ulong[] group = []; // AddUnseen's.
    private ulong[]? linked; // Links' rows: `links` with what each group may do, closed; null until it is asked, and after a change.
    private bool tied;

    /// <summary>Initializes a new instance of the <see cref="ContractRow"/> class with what the declarations of a contract say.</summary>
    /// <param name="premises">What they say.</param>
    internal ContractRow(ContractFlow premises)
    {
        (this.Premises, this.State, this.unseen, this.edges) = (premises, premises.State, [.. premises.StatedUnseen], premises.Rows.ToArray());
        this.links = premises.Links?.AsSpan().ToArray();
        this.entered = premises.Meets.Length > 0 ? new ulong[this.edges.Length] : this.edges;
        this.Enter();
    }

    /// <summary>Gets what the declarations say of the contract: its nodes, their places and its exits.</summary>
    internal ContractFlow Premises { get; }

    /// <summary>Gets the calls that the row composes, once it does (<see cref="Read"/>).</summary>
    internal List<HandedCall> Calls { get; } = new();

    /// <summary>Gets or sets a value indicating whether <see cref="Calls"/> has them.</summary>
    internal bool Read { get; set; }

    /// <summary>Gets a value indicating whether what one of the calls leaves is told by the row itself (<see cref="HandedPlace.Node"/>), so by what every other call adds to it, in whichever order.</summary>
    internal bool LeavesToItself => this.Calls.Exists(static x => Array.Exists(x.Places, static at => at.Node < 0));

    /// <summary>Gets what the row is worth: the least of what its own premises and the rows it composes are.</summary>
    internal FlowState State { get; private set; }

    /// <summary>Gets the rows that every reader is given, closed, with what enters at a stored meet.</summary>
    internal ReadOnlySpan<ulong> Rows => this.entered;

    /// <summary>Gets the rows without what enters at a stored meet, over which nothing is closed.</summary>
    internal ReadOnlySpan<ulong> Closed => this.edges;

    /// <summary>Gets what the callables may do whose own contract is not known, as <see cref="ContractFlow.StatedUnseen"/>, those that a handed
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

    /// <summary>Gets whether a Loan at one node may stand at another after the call; each may at itself.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <returns>Whether it may.</returns>
    internal bool Edge(int from, int to) => this.Premises.Has(this.Rows, from, to);

    /// <summary>Gets the same at one call of the contract.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    /// <param name="failed">The relations that fail there (<see cref="HandedCall.Failed"/>).</param>
    /// <returns>Whether it may.</returns>
    internal bool Passes(int from, int to, (short From, short To)[] failed) => !failed.Contains(((short)from, (short)to)) && this.Edge(from, to);

    /// <summary>Gets whether a Loan may be given to the callable at a place, one of its clauses where it leads there (<see cref="HandedPlace.Through"/>).</summary>
    /// <param name="place">The place.</param>
    /// <returns>Whether it may.</returns>
    internal bool Gives(in HandedPlace place) => place.Given && (place.Through < 0 || this.Links(place.Through, place.Own));

    /// <summary>Gets whether a Loan may be taken from the callable at a place, one of its clauses where that leads to what it gives there.</summary>
    /// <param name="place">The place.</param>
    /// <returns>Whether it may.</returns>
    internal bool Takes(in HandedPlace place) => place.Taken && (place.Through < 0 || this.Links(place.Own, place.Through));

    /// <summary>Adds an edge, but none back from a stored meet to a slot of it: that one is entered
    /// after the closing (<see cref="MirContracts.Enter(ReadOnlySpan{ulong}, ContractFlow, Span{ulong})"/>), and none is closed over it.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node; -1 for one that the groups tell (<see cref="AddUnseen"/>).</param>
    /// <returns>Whether the row changed.</returns>
    internal bool Add(int from, int to)
    {
        if (to < 0 || this.Premises.GivesBack(from, to) || (this.Premises.Has(this.edges, from, to) && (this.links is null || this.Premises.Has(this.links, from, to))))
        {
            return false;
        }

        var word = (from * this.Premises.Words) + (to >> 6);
        this.edges[word] |= 1UL << to;
        if (this.links is not null)
        {
            this.links[word] |= 1UL << to;
            this.linked = null;
        }

        return true;
    }

    /// <summary>Takes what the declarations leave to the calls, which has all of it once the handed callables are read (<see cref="TyCtxt.Handed(ContractFlow)"/>).</summary>
    internal void TakeStated()
    {
        this.unseen.Clear();
        this.unseen.AddRange(this.Premises.StatedUnseen);
        this.handed.AddRange(this.Premises.StatedUnseen);
        this.linked = null;
    }

    /// <summary>Adds what a requirement itself may do, whose body no one sees (<see cref="ContractFlow.Itself"/>): it takes what its signature gives it and what comes from there to where its
    /// clauses meet the body, and leaves at each Origin that a call chooses what it can bring to where one leads to it (<see cref="ContractFlow.ClausePlaces"/>).</summary>
    /// <returns>Whether the row changed.</returns>
    internal bool AddClauses()
    {
        var changed = false;
        if (this.Premises.Itself is { } own)
        {
            var nodes = own.Nodes.Union(this.Premises.ClausePlaces.Where(x => this.Gives(x)).Select(static x => x.Node)).ToArray();
            foreach (var (above, into) in own.Takers.Concat(this.Premises.ClausePlaces.Where(x => this.Takes(x)).Select(static x => (new[] { x.Node }, new[] { x.Through }))).ToArray())
            {
                changed |= ContractFlow.AddGroup(this.unseen, this.Premises.GroupOf(nodes, above, into));
            }
        }

        return changed;
    }

    /// <summary>Adds what a handed callable's row leaves to the calls (<see cref="ContractFlow.StatedUnseen"/>), at the nodes that it meets this contract
    /// at: its group is what is given to it that comes to the group, by its own row; the nodes above are those that stand at its own, none where one
    /// stands at no node here; what a Loan comes to is what is taken from it that its own leads to, and for an Origin that the callable chooses each node to which those above lead
    /// (<see cref="HandedPlace.Node"/>), any where one of them stands at none: where nothing but that Origin itself stands above, this contract leads there itself.</summary>
    /// <param name="own">The callable's row.</param>
    /// <param name="places">Where the two meet.</param>
    /// <param name="failed">The callable's relations that fail there (<see cref="HandedCall.Failed"/>).</param>
    /// <returns>Whether the row changed.</returns>
    internal bool AddUnseen(ContractRow own, HandedPlace[] places, (short From, short To)[] failed)
    {
        var (changed, words, its) = (false, this.Premises.Words, own.Premises.Words);
        for (var start = 0; start < own.unseen.Count; start += own.Premises.GroupWords)
        {
            MirDataflow.Grow(ref this.group, this.Premises.GroupWords);
            var group = this.group.AsSpan(0, this.Premises.GroupWords);
            group.Clear();
            var (shown, chooses, stands) = (true, false, false);
            for (var node = 0; node < own.Premises.Origins.Length; node++)
            {
                var gives = Has(0, node);
                var above = Has(1, node);
                var into = Has(2, node);
                stands |= above && !Array.Exists(places, x => x.Own == node && x.Node < 0);
                foreach (var place in gives || above || into ? places : [])
                {
                    if (place.Node < 0)
                    {
                        chooses |= into && place.Own == node;
                        continue;
                    }

                    var bit = 1UL << place.Node;
                    group[place.Node >> 6] |= gives && own.Gives(place) && own.Passes(place.Own, node, failed) ? bit : 0;
                    group[words + (place.Node >> 6)] |= above && place.Own == node ? bit : 0;
                    group[(2 * words) + (place.Node >> 6)] |= into && own.Takes(place) && own.Passes(node, place.Own, failed) ? bit : 0;
                }

                shown &= !above || Array.Exists(places, x => x.Own == node);
            }

            if (!shown)
            {
                group.Slice(words, words).Clear();
            }

            for (var x = 0; chooses && stands && x < this.Premises.Origins.Length; x++)
            {
                group[(2 * words) + (x >> 6)] |= this.Premises.Origins[x].OwnedType is null && LeadsTo(x) ? 1UL << x : 0;
            }

            changed |= ContractFlow.AddGroup(this.handed, group) | ContractFlow.AddGroup(this.unseen, group);

            bool Has(int part, int node) => (own.unseen[start + (part * its) + (node >> 6)] & (1UL << node)) != 0;

            bool LeadsTo(int x) => !Enumerable.Range(0, this.Premises.Origins.Length).Any(y => (this.group[words + (y >> 6)] & (1UL << y)) != 0 && y != x && !this.Links(y, x));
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
        this.linked = null;
        this.Enter();
    }

    // Whether one node leads to another by the edges and by what the callables may do that the contract hands its body, whatever a call decides of them.
    private bool Links(int from, int to)
    {
        if (this.linked is null)
        {
            var rows = (this.links ?? this.edges).AsSpan().ToArray();
            var words = this.Premises.Words;
            for (var start = 0; start < this.handed.Count; start += 3 * words)
            {
                for (var node = 0; node < this.Premises.Origins.Length; node++)
                {
                    for (var i = 0; (this.handed[start + (node >> 6)] & (1UL << node)) != 0 && i < words; i++)
                    {
                        rows[(node * words) + i] |= this.handed[start + (2 * words) + i];
                    }
                }
            }

            MirContracts.Close(rows, this.Premises.Origins.Length);
            this.linked = rows;
        }

        return this.Premises.Has(this.linked, from, to);
    }

    private void Enter()
    {
        if (!ReferenceEquals(this.entered, this.edges))
        {
            MirContracts.Enter(this.edges, this.Premises, this.entered);
        }
    }
}
