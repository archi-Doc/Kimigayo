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
// enters each slot of that Type (Enter), which no other edge is closed over; an entry goes on where what it leaves at a value of a nested body alone is
// taken by another, for whoever composes the row (ContractRow.Follow); what a nested body relates comes into the row of each nested body that has its callable, where its flows come (ContractRow.Relate),
// and answers groups alone: no Loan moves by it (SPEC 15.6.5).
// Must not: judge a relation, read a body's relations but as MirFormed gives them, or its Loans, write into TyCtxt or the program, or decide what a callable does whose
// contract it does not know: that is a group, which each call decides (ContractRow.Unseen).

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

/// <summary>What calls allow, for one program until an edit.</summary>
/// <param name="types">The Type context.</param>
internal sealed class MirContracts(TyCtxt types)
{
    private readonly Dictionary<ContractFlow, ContractRow> rows = new(ReferenceEqualityComparer.Instance);
    private readonly MirFormed formed = new(types, new MirCases(types));

    // The rows being computed, in Tarjan's order, each with the lowest one that its computation reached and whether one asked for it open;
    // `asker` is the one whose computation asks (-1: none). Empty between questions.
    private readonly List<(ContractRow Row, int Low, bool Asked)> open = new();
    private readonly Dictionary<ContractFlow, int> openAt = new(ReferenceEqualityComparer.Instance);
    private int asker = -1;
    private MirProgram? program;
    private int edits; // TyCtxt.Edits.
    private ulong[] decided = []; // Decide's rows, and the same with what enters at a meet.
    private ulong[] entered = [];

    /// <summary>Gets the names at which entries are asked, by number (<see cref="MirFormed.Names"/>).</summary>
    internal List<BoundOrigin> Names => this.formed.Names;

    /// <summary>Gets the handed calls composed so far, for the scaling tests.</summary>
    internal int Work { get; private set; }

    /// <summary>Gets the bodies read for what nested ones form so far, for the scaling tests.</summary>
    internal int Bodies => this.formed.Bodies;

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

        return callee.Symbol is { } function ? types.Premises(function, callee.Subst, body.Key.Decl, cases.View, Given(types, cases, body, call)) : null;

        // SPEC 15.6.4: the callable that a call gives each input of its callee at a Function Type, by its own Type (MirLocal.Given): a Function value's, or that of the Closure or the function item
        // that the call erases. A Tuple with Unit for every other input; null where the call gives none, or none whose Type names two Origins that it could relate or an abstract Type.
        static BoundType? Given(TyCtxt types, MirCases cases, MirBody body, in MirTerminator call)
        {
            BoundType[]? given = null;
            for (var i = 0; MirFlows.Template(call.Callee) < 0 && i < call.Count; i++)
            {
                ref readonly var operand = ref body.Operands[call.Start + i];
                if (cases.KnownTypeOf(operand) is { } type && Binding.CallableCore(type) is { Kind: BoundTypeKind.Function, Components: [var inputs, var result] } function &&
                    (function.HasAbstractPart || types.NamedOrigins(inputs).Length + types.NamedOrigins(result).Length > 1))
                {
                    given ??= Enumerable.Repeat(BoundType.Unit, call.Count).ToArray();
                    given[MirCallee.Slot(call.Callee.Symbol!, i)] = operand.Place.Root >= 0 && cases.KnownType(body.Locals[operand.Place.Root].Given) is { } own ? own : type;
                }
            }

            return given is null ? null : types.Tuple(given);
        }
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

    /// <summary>Adds the relations that the nested bodies form whose callables a body has in a view (<see cref="MirFormed.Named"/>), between that body's Origins.</summary>
    /// <param name="program">The program.</param>
    /// <param name="body">The body.</param>
    /// <param name="view">The view.</param>
    /// <param name="pairs">What receives them: a Loan at the first may come to the second where the third leads there.</param>
    internal void AddFormed(MirProgram program, MirBody body, long view, List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)> pairs)
    {
        this.Read(program);
        foreach (var callable in this.formed.Named(body, view))
        {
            this.AddFormed(this.Formed(program, callable.Definition), callable, body.Key, pairs);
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

        ContractFlow.Close(rows, premises.Origins.Length);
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

    // One callable's. What it relates the body relates too (SPEC 15.6.4: "and so do two Origins that a nested body relates"). What a group does is asked as at a call of the body's own, so at the name by
    // which the nested body has the group's member, and at each that this outlives there (ContractRow.Relates), as the body itself asks its relations at a call (MirOrigins.Reaches). One node at two places is two Origins that the
    // nested body reads as one, the region of its capture and the Origin that lends it: a premise of that body (SPEC 15.6.5), for its own groups alone.
    private void AddFormed(ContractRow row, in NestedCallable callable, MirDefKey key, List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)> pairs)
    {
        var ends = new List<BoundOrigin>();
        var places = this.Meets(row.Premises, callable, End, origin => End(origin) is >= 0 and var end ? [end] : []);
        foreach (var given in places)
        {
            foreach (var taken in places)
            {
                if (given.Node != taken.Node && ((given.Given && taken.Taken && row.Edge(given.Own, taken.Own)) || (given.Own != taken.Own && row.Relates(given, taken))))
                {
                    pairs.Add((ends[given.Node], ends[taken.Node], ends[taken.Node]));
                }
            }
        }

        for (var entry = 0; entry < row.Unseen.Length; entry += row.Premises.GroupWords)
        {
            var takers = places.FindAll(x => x.Taken && row.Brings(entry, x.Own));
            foreach (var given in takers.Count > 0 ? places : [])
            {
                foreach (var (node, number) in given.Given ? row.Asked(entry, given.Own) : [])
                {
                    var name = End(number > 0 ? this.Names[number] : row.Premises.Origins[node]);
                    foreach (var taken in name >= 0 ? takers : [])
                    {
                        pairs.Add((ends[given.Node], ends[taken.Node], ends[name]));
                    }
                }
            }
        }

        // An end of this body, as MirBorrows.AddGiven reads one: a hidden part's own is fixed here, and what a signature chooses per call is none.
        short End(BoundOrigin origin)
        {
            var none = origin.OwnedType is { } hidden ? !types.Carries(hidden, key.Decl) : origin.Kind == OriginKind.Static || types.IsCalleeOrigin(origin, null, key.Body);
            var end = origin.OwnedType is null ? origin : BoundOrigin.Static;
            if (!none && !ends.Contains(end))
            {
                ends.Add(end);
            }

            return (short)(none ? -1 : ends.IndexOf(end));
        }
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
    // it has the callables of, or that is its own. One node relates to itself alone.
    private void AddNested(ContractRow row)
    {
        var premises = row.Premises;
        NestedCallable[] callables = premises.Callee is { } callee && types.IsNested(callee) ? [new(callee, null, null)] : premises.Named;
        foreach (ref readonly var callable in callables.AsSpan(0, premises.Origins.Length < 2 ? 0 : callables.Length))
        {
            var own = this.formed.Of(this.program!, callable.Definition);
            var holder = callable.Holder;
            row.Calls.Add(new(own, [.. this.Meets(own, callable, origin => (short)premises.Node(origin, holder), origin => types.NodesOf(premises, origin))], []));
        }
    }

    // Where what a nested body forms meets a body that has its callable (SPEC 15.6.5): at the Origins of the callable's Type, and at the names of all, which
    // give there too, but take only what the Type has nowhere else.
    private List<HandedPlace> Meets(ContractFlow own, in NestedCallable callable, Func<BoundOrigin, short> node, Func<BoundOrigin, List<short>> named)
    {
        var places = new List<HandedPlace>();
        if (callable is { Type: { } type, Environment: { } environment })
        {
            types.Meet(type, environment, OriginVariance.Covariant, own, node, places);
        }

        var typed = places.Count;
        for (var i = 0; i < own.Origins.Length; i++)
        {
            foreach (var at in own.IsInner(i) ? [] : named(own.Origins[i]))
            {
                places.Add(new(at, (short)i, Given: true, Taken: places.FindIndex(0, typed, x => x.Own == i && x.Node != at) < 0) { IsName = true });
            }
        }

        return places;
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

        foreach (var call in row.Calls)
        {
            this.Work++;
            var own = this.Row(call.Contract);
            changed |= row.Join(own.State);
            foreach (var given in call.Places)
            {
                foreach (var taken in call.Places)
                {
                    changed |= own.Gives(given) && own.Takes(taken) && own.Passes(given.Own, taken.Own, call.Failed) && row.Add(given.Node, taken.Node);
                }
            }

            changed |= row.Relate(own, call.Places);

            changed |= row.AddUnseen(own, call, this.Names);
        }

        changed |= row.AddClauses();

        if (changed)
        {
            row.Close();
        }

        row.Follow();
        return changed;
    }
}

/// <summary>What a call of a contract allows (SPEC 15.6.4): where a Loan at one node may stand after it.</summary>
internal sealed class ContractRow
{
    private readonly List<ulong> unseen;
    private readonly List<ulong> followed = []; // `unseen` as one who composes the row reads it (Follow).
    private readonly List<ulong> handed = []; // `unseen` without what the requirement itself may do (AddClauses).
    private readonly List<FlowTie> ties = new();
    private readonly ulong[] edges; // Closed, of the declarations and the handed callables alone.
    private readonly ulong[] entered; // The same with what enters at a stored meet (MirContracts.Enter); `edges` itself of a contract without one.
    // Of a requirement with clauses: ContractFlow.Links with what the handed callables add. It is `edges` without what the clauses' evidence owes: that bounds a region, so a Loan that is
    // given follows it, but a clause passes none on by it (SPEC 15.6.4: only as far as what the reference gives relates its Types).
    private readonly ulong[]? links;
    private readonly ulong[] relations = []; // Relates', closed; none of a declared contract.
    private readonly List<(int Node, int Number)> asked = []; // Asked's.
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
        if (premises.Former is not null)
        {
            this.relations = premises.Rows.ToArray();
            foreach (var (from, to) in premises.Relations)
            {
                this.relations[(from * premises.Words) + (to >> 6)] |= 1UL << to;
            }

            ContractFlow.Close(this.relations, premises.Origins.Length);
        }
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

    /// <summary>Gets whether one node of what a nested body forms outlives another by the relations of that body and of those in it, or by its flows; each does itself. No Loan moves by it (SPEC 15.6.5).</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    /// <returns>Whether it does.</returns>
    internal bool Relates(int from, int to) => this.Premises.Has(this.relations, from, to);

    /// <summary>Gets the same for whoever has the callable, where the two meet: a relation of a nested body is its callable's, as an Origin clause is a declared Type's (SPEC 15.6.5).</summary>
    /// <param name="given">The place of the one that outlives.</param>
    /// <param name="taken">The place of the one outlived.</param>
    /// <returns>Whether it does.</returns>
    internal bool Relates(in HandedPlace given, in HandedPlace taken) => given.Given && (taken.Taken || taken.IsName) && this.Relates(given.Own, taken.Own);

    /// <summary>Takes what a nested body relates whose callable this one's body has.</summary>
    /// <param name="own">The nested body's row.</param>
    /// <param name="places">Where the two meet.</param>
    /// <returns>Whether the row changed.</returns>
    internal bool Relate(ContractRow own, HandedPlace[] places)
    {
        var changed = false;
        foreach (var given in own.relations.Length > 0 && this.relations.Length > 0 ? places : [])
        {
            foreach (var taken in places)
            {
                if (own.Relates(given, taken) && !this.Relates(given.Node, taken.Node))
                {
                    this.relations[(given.Node * this.Premises.Words) + (taken.Node >> 6)] |= 1UL << taken.Node;
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>Gets whether an entry of <see cref="Unseen"/> may bring a Loan to a node, as one who composes the row reads it.</summary>
    /// <param name="entry">Where it begins.</param>
    /// <param name="to">The node.</param>
    /// <returns>Whether it may.</returns>
    internal bool Brings(int entry, int to)
    {
        var brings = false;
        foreach (var into in new NodeBits(CollectionsMarshal.AsSpan(this.followed).Slice(entry + (2 * this.Premises.Words), this.Premises.Words)))
        {
            brings |= this.Edge(into, to);
        }

        return brings && this.Premises.Tells(this.unseen[entry + this.Premises.GroupWords - 2]);
    }

    /// <summary>Gets by what an entry may bring a Loan on from a node, where the body that owns the Origins relates the two.</summary>
    /// <param name="entry">Where it begins.</param>
    /// <param name="from">The node with the Loan.</param>
    /// <returns>For each member of its group to which the node leads, where it is asked: at each node that the member outlives (<see cref="Relates(int, int)"/>), itself among them, with 0, or at the name of the number.</returns>
    internal List<(int Node, int Number)> Asked(int entry, int from)
    {
        var words = this.Premises.Words;
        var number = (int)this.unseen[entry + this.Premises.GroupWords - 1];
        this.asked.Clear();
        foreach (var member in new NodeBits(this.Unseen.Slice(entry, words)))
        {
            if (number > 0 && this.Edge(from, member))
            {
                this.asked.Add((member, number));
            }

            foreach (var node in number == 0 && this.Edge(from, member) ? new NodeBits(this.relations.AsSpan(member * words, words)) : default)
            {
                this.asked.Add((node, 0));
            }
        }

        return this.asked;
    }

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

    /// <summary>Adds what a requirement itself may do (<see cref="ContractFlow.AddItself"/>).</summary>
    /// <returns>Whether the row changed.</returns>
    internal bool AddClauses() => this.Premises.AddItself(this.unseen, this.Links);

    /// <summary>Adds what a handed callable's row leaves to the calls (<see cref="ContractFlow.StatedUnseen"/>), at the nodes that it meets this contract
    /// at: its group is what is given to it that comes to the group, by its own row; the nodes above are those that stand at its own, none where one
    /// stands at no node here; what a Loan comes to is what is taken from it that its own leads to, and for an Origin that the callable chooses each node to which those above lead
    /// (<see cref="HandedPlace.Node"/>), any where one of them stands at none: where nothing but that Origin itself stands above, this contract leads there itself. An entry stands once as it is, and once more for each member
    /// that the call gives a name, asked at that name; what takes is asked by its name too.</summary>
    /// <param name="own">The callable's row.</param>
    /// <param name="call">Where the two meet, with the callable's relations that fail there, whose value it is, and what the call calls its nodes.</param>
    /// <param name="named">The names by their numbers (<see cref="MirFormed.Names"/>).</param>
    /// <returns>Whether the row changed.</returns>
    internal bool AddUnseen(ContractRow own, HandedCall call, List<BoundOrigin> named)
    {
        var changed = false;
        for (var start = 0; start < own.followed.Count; start += own.Premises.GroupWords)
        {
            for (var member = -1; member < own.Premises.Origins.Length; member++)
            {
                if (member < 0 || (own.unseen[start + own.Premises.GroupWords - 1] == 0 && call.Names?[member] >= 0 && own.Premises.Has(own.Unseen[start..], 0, member)))
                {
                    changed |= this.AddEntry(own, start, member, call, named);
                }
            }
        }

        return changed;
    }

    /// <summary>Reads where each entry leads for one who composes this row (SPEC 15.6.4, 15.6.5): what it brings to a node that no one who asks has a place for (<see cref="ContractFlow.IsInner"/>) goes where another
    /// entry takes it from there. The two would lead nowhere each for itself; a call that decides the row has them both (<see cref="Unseen"/>).</summary>
    internal void Follow()
    {
        var (premises, words, size) = (this.Premises, this.Premises.Words, this.Premises.GroupWords);
        this.followed.Clear();
        this.followed.AddRange(this.unseen);
        var entries = CollectionsMarshal.AsSpan(this.followed);
        var inner = new ulong[words];
        for (var node = 0; node < premises.Origins.Length; node++)
        {
            inner[node >> 6] |= premises.IsInner(node) ? 1UL << node : 0;
        }

        var there = new ulong[words]; // Where an entry leads, of the inner ones.
        for (var more = entries.Length > size && inner.AsSpan().ContainsAnyExcept(0UL); more;)
        {
            more = false;
            for (var start = 0; start < entries.Length; start += size)
            {
                there.AsSpan().Clear();
                for (var node = 0; node < premises.Origins.Length; node++)
                {
                    if (premises.Has(inner, 0, node) && premises.Has(entries[start..], 2, node))
                    {
                        there[node >> 6] |= 1UL << node;
                        Join(there, this.Rows.Slice(node * words, words));
                    }
                }

                for (var next = 0; next < entries.Length; next += size)
                {
                    var takes = false;
                    for (var word = 0; next != start && word < words; word++)
                    {
                        takes |= (there[word] & inner[word] & entries[next + word]) != 0;
                    }

                    more |= takes && premises.Tells(entries[next + size - 2]) && Join(entries.Slice(start + (2 * words), words), entries.Slice(next + (2 * words), words));
                }
            }
        }

        static bool Join(Span<ulong> nodes, ReadOnlySpan<ulong> more)
        {
            var joins = false;
            for (var word = 0; word < nodes.Length; word++)
            {
                joins |= (more[word] & ~nodes[word]) != 0;
                nodes[word] |= more[word];
            }

            return joins;
        }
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

    /// <summary>Closes the edges (<see cref="ContractFlow.Close(Span{ulong}, int)"/>), and adds what enters at a stored meet.</summary>
    internal void Close()
    {
        ContractFlow.Close(this.edges, this.Premises.Origins.Length);
        if (this.relations.Length > 0)
        {
            ContractFlow.Close(this.relations, this.Premises.Origins.Length);
        }

        this.linked = null;
        this.Enter();
    }

    // One entry of `own` as it is (`member` below 0), or what leads to a member of its group that the call gives a name: that is asked of the name, by whoever has it.
    private bool AddEntry(ContractRow own, int start, int member, HandedCall call, List<BoundOrigin> named)
    {
        var (places, names) = (call.Places, call.Names);
        var (changed, words, its) = (false, this.Premises.Words, own.Premises.Words);
        MirDataflow.Grow(ref this.group, this.Premises.GroupWords);
        var group = this.group.AsSpan(0, this.Premises.GroupWords);
        group.Clear();
        group[^2] = own.unseen[start + own.Premises.GroupWords - 2] is > 0 and var whose ? whose : call.By;
        group[^1] = member < 0 ? own.unseen[start + own.Premises.GroupWords - 1] : (ulong)Number(member);
        if (!own.Premises.Tells(group[^2]))
        {
            return false;
        }

        var (shown, chooses, stands) = (true, false, false);
        for (var node = 0; node < own.Premises.Origins.Length; node++)
        {
            var gives = member < 0 ? Has(0, node) : node == member;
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
                group[place.Node >> 6] |= gives && own.Gives(place) && own.Passes(place.Own, node, call.Failed) && !Stays(place) ? bit : 0;
                group[words + (place.Node >> 6)] |= above && place.Own == node && !(names?[node] >= 0) ? bit : 0;
                group[(2 * words) + (place.Node >> 6)] |= into && own.Takes(place) && own.Passes(node, place.Own, call.Failed) ? bit : 0;
            }

            if (above && names?[node] is >= 0 and var name)
            {
                group[words + (name >> 6)] |= 1UL << name; // The one that takes is asked by its name too.
            }

            shown &= !above || names?[node] >= 0 || Array.Exists(places, x => x.Own == node);
        }

        if (member >= 0 && !group[..words].ContainsAnyExcept(0UL) && Array.Exists(places, x => x.Own == member && Stays(x)))
        {
            return false;
        }

        if (!shown)
        {
            group.Slice(words, words).Clear();
        }

        for (var x = 0; chooses && stands && x < this.Premises.Origins.Length; x++)
        {
            group[(2 * words) + (x >> 6)] |= this.Premises.Origins[x].OwnedType is null && LeadsTo(x) ? 1UL << x : 0;
        }

        if (member >= 0 && this.Premises.Has(group[words..], 0, names![member]))
        {
            // One name at both ends: no question.
            for (var giver = 0; giver < this.Premises.Origins.Length; giver++)
            {
                for (var into = 0; this.Premises.Has(group, 0, giver) && into < this.Premises.Origins.Length; into++)
                {
                    changed |= this.Premises.Has(group[(2 * words)..], 0, into) && this.Add(giver, into);
                }
            }

            return changed;
        }

        if (member >= 0 && Number(member) == 0)
        {
            return false; // The body's own name: each giver asks for itself, as the entry has it.
        }

        if (group[^1] > 0 && this.Premises.Former is not null && this.Premises.Node(named[(int)group[^1]]) is >= 0 and var at && this.Premises.Numbers[at] == 0)
        {
            group[^1] = 0; // The body's own name, for which each call of it gives an Origin.
            group[at >> 6] |= 1UL << at;
        }

        // What the declarations of a nested body prove of the two that an entry asks for is no question: it is so at each call (SPEC 15.6.5).
        for (var giver = 0; own.Premises.Former is not null && this.Premises.Former is null && giver < this.Premises.Origins.Length; giver++)
        {
            var proven = false;
            for (var taker = 0; !proven && this.Premises.Has(group, 0, giver) && taker < this.Premises.Origins.Length; taker++)
            {
                proven = taker != giver && this.Premises.Has(group[words..], 0, taker) && this.Premises.Proven(giver, taker);
            }

            for (var into = 0; proven && into < this.Premises.Origins.Length; into++)
            {
                changed |= this.Premises.Has(group[(2 * words)..], 0, into) && this.Add(giver, into);
            }
        }

        return changed | (group[..words].ContainsAnyExcept(0UL) && (ContractFlow.AddGroup(this.handed, group) | ContractFlow.AddGroup(this.unseen, group)));

        int Number(int node) => names?[node] is >= 0 and var name ? this.Premises.Numbers[name] : 0;

        bool Has(int part, int node) => (own.followed[start + (part * its) + (node >> 6)] & (1UL << node)) != 0;

        // What an unseen part is made of, the borrow `a` of a guard `M.G{a}`, is in it already: an entry that leads into the part alone brings no more there. What takes the part from there takes that borrow at its own place.
        bool Stays(HandedPlace place)
            => place.Naming is { } part && Enumerable.Range(0, own.Premises.Origins.Length).All(x => !Has(2, x) || x == place.Own || ReferenceEquals(own.Premises.Origins[x].OwnedType, part));

        bool LeadsTo(int x) => !Enumerable.Range(0, this.Premises.Origins.Length).Any(y => (this.group[words + (y >> 6)] & (1UL << y)) != 0 && y != x && !this.Links(y, x));
    }

    // Whether one node leads to another by the edges and by what the callables may do that the contract hands its body, whatever a call decides of them.
    private bool Links(int from, int to)
    {
        this.linked ??= this.Premises.Closed(this.links ?? this.edges, CollectionsMarshal.AsSpan(this.handed));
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

/// <summary>The nodes of a row of bits, in order.</summary>
/// <param name="row">The row.</param>
internal ref struct NodeBits(ReadOnlySpan<ulong> row)
{
    private readonly ReadOnlySpan<ulong> row = row;
    private ulong bits = 0;
    private int next = 0;

    /// <summary>Gets the node.</summary>
    public int Current { get; private set; } = -1;

    /// <summary>Gets itself.</summary>
    /// <returns>The value.</returns>
    public readonly NodeBits GetEnumerator() => this;

    /// <summary>Goes to the next node.</summary>
    /// <returns>Whether there is one.</returns>
    public bool MoveNext()
    {
        while (this.bits == 0 && this.next < this.row.Length)
        {
            this.bits = this.row[this.next++];
        }

        var more = this.bits != 0;
        this.Current = ((this.next - 1) << 6) + BitOperations.TrailingZeroCount(this.bits);
        this.bits &= this.bits - 1;
        return more;
    }
}
