// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// MirOrigins' relations as a value flow has them (SPEC 15.3.7, 15.6.5; PLAN G3008): in a Debug build, that every value flow of a judged body is
// related, and, for A5's calls, where a Loan may come to by them.
// - Responsibility (Covered, which MirAnalysis asks after Judge): for each class of views, at each location its first view reaches, for each
//   value or borrow flow (MirFlows.At) and each position the two Types share: the Origin the value has outlives the Origin of what takes it (a
//   covariant position), is outlived by it (a contravariant one), or both (an invariant one); of a call, whose signature names the callee's own
//   Origins, the Origins its arguments give one of them outlive those that its result and its written parameters take from it.
// - Responsibility (Reaches, which MirBorrows asks where a callee is not seen): whether what this body and the bodies nested in it do may bring a
//   Loan from one Origin to another. The body's Fixed Origins count as one, for no one here sees what relates them.
// - Inputs: the body Judge last judged, whose class edges, atoms, kinds and oracle answer (Related).
// - Outputs: none; a flow without a relation is a broken contract of the C1-F4 view, Binding's rows, and throws.
// - Invariants: a relation is an identity, a chain of the class's edges, or the premises' proof between two Fixed Origins the chains reach. No
//   accepted program rests on the answer (a Loan is moved by position, not by row), so a Release build does not ask. Work is Judge's alone.
// - Prohibitions: no record, no row and no exemption but these: a compilation or a body with a failure of its own, a Dependent end, a hidden
//   position, an Inlined scope, whose rows are its template's, an operand without a declared parameter, and a Never value, which arrives nowhere.
//   One gap is known, until plan-r9 9.1b: the row that Binding leaves out in a local's initializer (TyCtxt.LacksCaseRow, asked in Require alone).
//   A position that the view's case does not have (MirCases.Has) is none. Two ends with lists of different lengths are a broken contract too, of
//   MirFlows or Positions. Never Outlives, which asks what could hold.

using System.Diagnostics;
using System.Numerics;

namespace Kimi.Compiler.Mir;

internal sealed partial class MirOrigins
{
    private readonly MirFlows flows = new(types, cases);
    private readonly List<CalleeEnd> calleeEnds = []; // A call's positions at the callee's own Origins.
    private readonly List<int> descended = []; // Related's Fixed nodes at or below the longer end, and at or above the shorter one.
    private readonly List<int> ascended = [];
    private readonly HashSet<(int Longer, int Shorter)> asked = []; // The pairs one relation has asked (Joined), the ends that one question has read (Holds).
    private readonly List<(int Tail, int Head)> formedEdges = []; // What the nested bodies form, for one question of Reaches.

    /// <summary>Checks, in a Debug build, that the body <see cref="Judge"/> last judged has a relation for each of its value flows; the driver of a
    /// compiled body asks, whose rows and MIR are one Binding's.</summary>
    [Conditional("DEBUG")]
    internal void Covered()
    {
        if (!types.BindingComplete || this.body.HasFinding || this.body.HasConstructionRecord || this.pending.Count > 0)
        {
            return;
        }

        this.formedEdges.Clear();
        var judged = this.work;
        var chained = this.chains.Work;
        var blocks = this.body.Blocks;
        for (var c = 0; c < this.classCount && this.IndexClass(c); c++)
        {
            var view = BitOperations.TrailingZeroCount(this.classes[c].Views);
            _ = cases.Select(this.body, view);
            this.reach.Clear(blocks.Length);
            this.reach.Walk(this.body, 0, checks: true, cases);
            for (var b = 0; b < blocks.Length; b++)
            {
                for (var i = 0; this.reach[b] && i <= blocks[b].Count; i++)
                {
                    var source = i < blocks[b].Count ? this.body.Statements[blocks[b].Start + i].Source : blocks[b].Terminator.Source;
                    if (this.body.Inlining(source.Scope) < 0)
                    {
                        this.Covered(new(c, view, this.body.Subject(source), b, i));
                    }
                }
            }
        }

        (this.work, this.chains.Work) = (judged, chained);
    }

    /// <summary>Gets whether a Loan at one Origin may come to another by what the body <see cref="Judge"/> last judged and the bodies nested in it do,
    /// in a view (SPEC 15.6.4): a chain of relations leads there, all Fixed Origins of the body taken as one.</summary>
    /// <param name="body">The body Judge last judged.</param>
    /// <param name="view">The view.</param>
    /// <param name="from">The Origin with the Loan.</param>
    /// <param name="to">The other Origin.</param>
    /// <param name="formed">What the nested bodies form (<see cref="MirContracts.AddFormed"/>), one leading to the other each.</param>
    /// <param name="site">A site in the body, where a `let` with one value is read as that value.</param>
    /// <returns>Whether it may; true where a recorded failure leaves it open.</returns>
    internal bool Reaches(MirBody body, long view, BoundOrigin from, BoundOrigin to, ReadOnlySpan<(BoundOrigin From, BoundOrigin To)> formed, SourceRef site)
    {
        if (!ReferenceEquals(body, this.body))
        {
            throw new InvalidOperationException("MirOrigins.Reaches reads the body Judge last judged.");
        }

        var c = 0;
        while (c < this.classCount && (this.classes[c].Views & (1UL << (int)view)) == 0)
        {
            c++;
        }

        if (c == this.classCount)
        {
            throw new InvalidOperationException($"MirOrigins.Reaches reads view {view}, which Judge did not classify (InternalInvariant).");
        }

        if (!this.IndexClass(c))
        {
            return true; // The body's one OwnershipStorageLimit_Kd, which Judge recorded (JudgeClass, D20).
        }

        this.formedEdges.Clear();
        foreach (var (longer, shorter) in formed)
        {
            this.formedEdges.Add((this.NodeIn(c, longer, site), this.NodeIn(c, shorter, site)));
        }

        this.asked.Clear();
        return this.Comes(new(c, (int)view, site, -1, -1), this.NodeIn(c, from, site), this.NodeIn(c, to, site));
    }

    private static OriginVariance Reversed(OriginVariance variance) => variance switch
    {
        OriginVariance.Covariant => OriginVariance.Contravariant,
        OriginVariance.Contravariant => OriginVariance.Covariant,
        _ => variance,
    };

    // The positions a borrow's reference has behind its own layer, each with its variance in the whole reference.
    private static ReadOnlySpan<OriginPlace> Behind(TyCtxt types, BoundType reference)
    {
        var map = types.ComponentPositions(reference, 0);
        return map.Count == 0 ? [] : types.Positions(reference).Slice(map.Of(0)[0], map.Count);
    }

    private void Covered(in FlowSite at)
    {
        ref readonly var block = ref this.body.Blocks[at.Block];
        var calls = at.Index == block.Count && block.Terminator.Kind == MirTerminatorKind.Call;
        var callee = calls ? this.Called(block.Terminator) : null;
        var ran = false; // Whether the callee's body has run, after which its result flows.
        this.calleeEnds.Clear();
        foreach (ref readonly var flow in this.flows.At(at.Block, at.Index))
        {
            ran |= flow.Kind == MirFlowKind.Call;
            if (flow is not { Kind: MirFlowKind.Value or MirFlowKind.Borrow, From: { } from, To: { } to } || ReferenceEquals(from, BoundType.Never) ||
                (flow.Source.Root >= 0 && this.body.Inlining(this.body.Locals[flow.Source.Root].Source.Scope) >= 0))
            {
                continue;
            }

            var given = types.Positions(from);
            var taken = flow.Kind == MirFlowKind.Borrow ? Behind(types, to) : types.Positions(to);

            // An upcast's payload is read at the base its target names (MirFlow.Base).
            var own = flow.Base == 0 ? given.Length : given.Length - types.Positions(from.Components[0]).Length;
            var bases = flow.Base == 0 ? default : this.flows.PartPositions(from.Components[0], MirProjectionKind.Base, flow.Base, to.Components[0]);
            if (own + bases.Count != taken.Length)
            {
                throw this.Broken(at, $"`{from}` gives {own + bases.Count} positions and `{to}` takes {taken.Length}");
            }

            if (calls)
            {
                // The callee itself: where its definition's Origin is one of this body, the environment it states is the value's own.
                var itself = !ran && flow.Operand < 0;
                for (var i = 0; i < taken.Length; i++)
                {
                    if (cases.Has(taken[i]) && given[i].Origin is { } value && taken[i].Origin is { } place && !(itself && !types.IsCalleeOrigin(place, callee, this.key)))
                    {
                        this.AtCallee(at, callee, ran ? new(value, place, Reversed(taken[i].Variance)) : new(place, value, taken[i].Variance));
                    }
                }

                continue;
            }

            for (var i = 0; i < taken.Length; i++)
            {
                var run = i < own ? new ReadOnlySpan<int>(in i) : bases.Of(i - own);
                this.Flows(at, given[(i < own ? 0 : own)..], run, taken[i]);
            }
        }

        foreach (var giver in this.calleeEnds)
        {
            foreach (var taker in this.calleeEnds)
            {
                if (giver.Gives && taker.Takes && ReferenceEquals(giver.Node, taker.Node))
                {
                    this.Require(at, giver.Origin, taker.Origin);
                }
            }
        }
    }

    // The function whose own Origins a call's signature names (TyCtxt.IsCalleeOrigin): the callee, or the definition of the function item that a
    // value callee is; none for a Closure or a value of a Function Type.
    private BindingSymbol? Called(in MirTerminator call)
        => call.Callee.Symbol ?? (call.Callee.Kind == MirCalleeKind.Value &&
            Binding.CallableCore(cases.KnownTypeOf(call.Operand)) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } item } ? item : null);

    // One position of a place, and the value's positions it stands for, the operands of a meet where they are several: as the longer end all of
    // them, as the shorter end one. A hidden operand is not asked: as the shorter end it may be the one.
    private void Flows(in FlowSite at, ReadOnlySpan<OriginPlace> given, ReadOnlySpan<int> run, in OriginPlace taken)
    {
        if (taken.Origin is not { } place || !cases.Has(taken))
        {
            return;
        }

        var held = run.IsEmpty;
        BoundOrigin? shown = null;
        foreach (var i in run)
        {
            if (Given(given, i) is not { } value)
            {
                held = true;
                continue;
            }

            shown ??= value;
            if (taken.Variance != OriginVariance.Contravariant)
            {
                this.Require(at, value, place);
            }

            held |= taken.Variance == OriginVariance.Covariant || this.Related(at, place, value);
        }

        if (!held)
        {
            this.Require(at, place, shown!);
        }

        static BoundOrigin? Given(ReadOnlySpan<OriginPlace> given, int i) => i == PositionMap.Static ? BoundOrigin.Static : given[i].Origin;
    }

    // A position at `node`, an Origin of a callee's signature: the Origin at the call gives the node a bound (an input's covariant position:
    // it outlives the node), takes one (the result's: the node outlives it), or both (an invariant position). So an input outlives an
    // invariant position at its node, an invariant one outlives the result there, only two invariant ones outlive each other, and two
    // covariant inputs are not related. The callee's own Origin joins the call's other positions at it; one of this body is related here. A
    // meet that is taken from is every operand.
    private void AtCallee(in FlowSite at, BindingSymbol? callee, in CalleeEnd end)
    {
        if (types.IsCalleeOrigin(end.Node, callee, this.key))
        {
            this.calleeEnds.Add(end);
            for (var i = 0; end.Takes && i < end.Node.Operands.Count; i++)
            {
                this.AtCallee(at, callee, new(end.Node.Operands[i], end.Origin, OriginVariance.Contravariant));
            }

            return;
        }

        if (end.Gives)
        {
            this.Require(at, end.Origin, end.Node);
        }

        if (end.Takes)
        {
            this.Require(at, end.Node, end.Origin);
        }
    }

    private void Require(in FlowSite at, BoundOrigin longer, BoundOrigin shorter)
    {
        // The one known gap, removed with plan-r9 9.1b: a case's bound of an Origin that an annotation omits has no row in the initializer.
        if (!this.Related(at, longer, shorter) && !types.LacksCaseRow(longer, shorter, at.Site, this.viewBorrows[at.View]))
        {
            throw this.Broken(at, $"the C1-F4 view has no relation `{longer.Name}` ({longer.Kind}) outlives `{shorter.Name}` ({shorter.Kind})");
        }
    }

    private InvalidOperationException Broken(in FlowSite at, string contract)
        => new($"A flow at b{at.Block}.{at.Index} (`{at.Site}`, view {at.View}) in {this.body.Key}: {contract} (InternalInvariant).");

    // Whether the class proves `longer outlives shorter` at the site: by a walk down from `longer` over the class's edges, or between two
    // Fixed ends by the oracle.
    private bool Related(in FlowSite at, BoundOrigin longer, BoundOrigin shorter)
    {
        if (ReferenceEquals(longer, shorter) || longer.Kind == OriginKind.Static)
        {
            return true;
        }

        this.asked.Clear();
        return this.Joined(at, this.NodeIn(at.Class, longer, at.Site), this.NodeIn(at.Class, shorter, at.Site));
    }

    private int NodeIn(int c, BoundOrigin origin, SourceRef site) => this.CaseRead(types.OriginAtom(this.key, origin, site), site, this.classes[c].Borrows);

    // Reaches over nodes: a chain, or one to a Fixed node and one from a Fixed node, over the class's edges and formedEdges, with what either
    // end holds as edges of the question, so each node is walked once.
    private bool Comes(in FlowSite at, int from, int to)
    {
        if (this.Holds(at, from, gives: true) || this.Holds(at, to, gives: false) || this.Follow(from, to, at.Class, down: true))
        {
            return true;
        }

        _ = this.Follow(to, from, at.Class, down: false);
        return this.descended.Count > 0 && this.ascended.Count > 0;
    }

    // Adds to formedEdges that a meet, or an atom with a value in the class, stands at either end for any of its operands, and each of those so:
    // a Loan that stands at one of them may be the one that is asked for. Whether one is Dependent, which may be any.
    private bool Holds(in FlowSite at, int node, bool gives)
    {
        if (!this.asked.Add(gives ? (node, -1) : (-1, node)))
        {
            return false;
        }

        var read = this.ClassRead(node, at.Class);
        var dependent = read.Kind == OriginAtomKind.Dependent;
        for (var i = 0; !dependent && this.HeldBy(node, read.Value) is { } held && i < TyCtxt.HeldOperands(held); i++)
        {
            var operand = types.HeldAtom(this.key, TyCtxt.HeldOperand(held, i), at.Site);
            this.formedEdges.Add(gives ? (node, operand) : (operand, node));
            dependent = this.Holds(at, operand, gives);
        }

        return dependent;
    }

    // Related over nodes: a meet, or an atom with a value in the class, is as the longer end every operand and as the shorter end one of them
    // (MeetNode's rule; TyCtxt.HeldOperand).
    private bool Joined(in FlowSite at, int longer, int shorter)
    {
        var from = this.ClassRead(longer, at.Class);
        var to = this.ClassRead(shorter, at.Class);
        if (longer == shorter || this.slice.Atoms[longer].Atom.Kind == OriginKind.Static || from.Kind == OriginAtomKind.Dependent || to.Kind == OriginAtomKind.Dependent)
        {
            return true;
        }

        if (!this.asked.Add((longer, shorter)))
        {
            return false; // Asked above: a value that names itself proves nothing of itself.
        }

        if (this.Chained(at, longer, shorter))
        {
            return true;
        }

        if (this.HeldBy(longer, from.Value) is { } values)
        {
            var every = true;
            for (var i = 0; every && i < TyCtxt.HeldOperands(values); i++)
            {
                every = this.Joined(at, types.HeldAtom(this.key, TyCtxt.HeldOperand(values, i), at.Site), shorter);
            }

            if (every)
            {
                return true;
            }
        }

        if (this.HeldBy(shorter, to.Value) is { } bounds)
        {
            for (var i = 0; i < TyCtxt.HeldOperands(bounds); i++)
            {
                if (this.Joined(at, longer, types.HeldAtom(this.key, TyCtxt.HeldOperand(bounds, i), at.Site)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private BoundOrigin? HeldBy(int node, BoundOrigin? value) => this.slice.Atoms[node].Atom is { Kind: OriginKind.Intersection } meet ? meet : value;

    // A chain of the class's edges from the longer end to the shorter one, past every node, or to a Fixed node that the premises prove longer
    // than a Fixed node with a chain to the shorter end, asked in the view's own case as Outlives asks them.
    private bool Chained(in FlowSite at, int longer, int shorter)
    {
        if (this.Follow(longer, shorter, at.Class, down: true))
        {
            return true;
        }

        _ = this.Follow(shorter, longer, at.Class, down: false);
        if (this.descended.Count == 0 || this.ascended.Count == 0)
        {
            return false;
        }

        using var oracle = types.UniversalRelations(this.slice.InLayer(longer) || this.slice.InLayer(shorter) ? this.slice.Layer : this.key);
        foreach (var lower in this.ascended)
        {
            oracle.Close(this.slice.Atoms[lower].Atom, this.viewBorrows[at.View], BorrowPattern.All);
            foreach (var upper in this.descended)
            {
                if (oracle.Outlives(this.slice.Atoms[upper].Atom))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether a walk over the class's edges, and formedEdges, from `start`, down to shorter Origins or up, past Fixed nodes too, meets `end`; the
    // Fixed nodes it met, `start` included, in `descended` or `ascended`.
    private bool Follow(int start, int end, int c, bool down)
    {
        var found = down ? this.descended : this.ascended;
        MirDataflow.Grow(ref this.reachStamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, this.slice.Atoms.Count);
        (this.reachStamps[start], this.reachQueue[0]) = (++this.reachStamp, start);
        found.Clear();
        var tail = 1;
        for (var head = 0; head < tail; head++)
        {
            var node = this.reachQueue[head];
            if (node == end)
            {
                return true;
            }

            if (this.ClassKind(node, c) == OriginAtomKind.Fixed)
            {
                found.Add(node);
            }

            tail = down ? this.Expand(node, tail, this.queryOutStart, this.queryOut, this.queryHeads) : this.Expand(node, tail, this.queryInStart, this.queryIn, this.queryTails);
            foreach (var (longer, shorter) in this.formedEdges)
            {
                var next = down ? shorter : longer;
                if ((down ? longer : shorter) == node && this.reachStamps[next] != this.reachStamp)
                {
                    (this.reachStamps[next], this.reachQueue[tail++]) = (this.reachStamp, next);
                }
            }
        }

        return false;
    }

    // Where Covered asks: a class, its first view, and a location with its site.
    private readonly record struct FlowSite(int Class, int View, SourceRef Site, int Block, int Index);

    // A position of a call at an Origin of its callee's signature: the Origin at the call, and the position's variance as an input's, a
    // result's reversed; it gives the node a bound unless it is contravariant, and takes one unless it is covariant.
    private readonly record struct CalleeEnd(BoundOrigin Node, BoundOrigin Origin, OriginVariance Variance)
    {
        internal bool Gives => this.Variance != OriginVariance.Contravariant;

        internal bool Takes => this.Variance != OriginVariance.Covariant;
    }
}
