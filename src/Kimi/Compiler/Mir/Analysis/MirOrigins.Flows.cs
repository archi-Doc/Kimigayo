// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// MirOrigins' check of its own view in a Debug build (SPEC 15.3.7, 15.6.5; PLAN G3008): every value flow of a judged body is related.
// - Responsibility (Covered, which MirAnalysis asks after Judge): for each view, over its class's edges, at each location it reaches, for each
//   value or borrow flow (MirFlows.At) and each position the two Types share: the Origin the value has outlives the Origin of what takes it (a
//   covariant position), is outlived by it (a contravariant one), or both (an invariant one); of a call, whose signature names the callee's own
//   Origins, the Origins its arguments give one of them outlive those that its result and its written parameters take from it.
// - Inputs: the body Judge last judged, whose class edges, atoms, kinds and oracle answer (Related).
// - Outputs: none; a flow without a relation is a broken contract of the C1-F4 view, Binding's rows, and throws.
// - Invariants: a relation is an identity, a chain of the class's edges, or the premises' proof between two Fixed Origins the chains reach. No
//   accepted program rests on the answer (a Loan is moved by position, not by row), so a Release build does not ask. Work is Judge's alone.
// - Prohibitions: no record, no row and no exemption but these: a compilation or a body with a failure of its own, a Dependent end, a hidden
//   position, an Inlined scope, whose rows are its template's, an operand without a declared parameter, a Never value, which arrives nowhere, and,
//   of a called Closure whose literal this body has, a captured binding's position at an Origin of this body, which is asked only with those the
//   call's arguments and result have there (CalleeEnd.Held): the flow into the literal relates two captured bindings.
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
    private readonly List<int> met = []; // The meets that the last walk down met below its start.
    private readonly Dictionary<(int Longer, int Shorter), bool> asked = []; // The pairs one relation has asked, each with whether it holds (Joined).

    /// <summary>Checks, in a Debug build, that the body <see cref="Judge"/> last judged has a relation for each of its value flows; the driver of a
    /// compiled body asks, whose rows and MIR are one Binding's.</summary>
    [Conditional("DEBUG")]
    internal void Covered()
    {
        if (!types.BindingComplete || this.body.HasFinding || this.body.HasConstructionRecord || this.pending.Count > 0)
        {
            return;
        }

        var judged = this.work;
        var chained = this.chains.Work;
        for (var c = 0; c < this.classCount && this.IndexClass(c); c++)
        {
            for (var views = this.classes[c].Views; views != 0; views &= views - 1)
            {
                this.Covered(c, BitOperations.TrailingZeroCount(views));
            }
        }

        (this.work, this.chains.Work) = (judged, chained);
    }

    private static OriginVariance Reversed(OriginVariance variance) => variance switch
    {
        OriginVariance.Covariant => OriginVariance.Contravariant,
        OriginVariance.Contravariant => OriginVariance.Covariant,
        _ => variance,
    };

    // Whether `origin` is `atom`, or a meet of it.
    private static bool Names(BoundOrigin origin, BoundOrigin atom)
    {
        var named = ReferenceEquals(origin, atom);
        for (var i = 0; !named && i < origin.Operands.Count; i++)
        {
            named = ReferenceEquals(origin.Operands[i], atom);
        }

        return named;
    }

    // The positions a borrow's reference has behind its own layer, each with its variance in the whole reference.
    private static ReadOnlySpan<OriginPlace> Behind(TyCtxt types, BoundType reference)
    {
        var map = types.ComponentPositions(reference, 0);
        return map.Count == 0 ? [] : types.Positions(reference).Slice(map.Of(0)[0], map.Count);
    }

    // One view of class `c`, with its own positions and forms: a class joins the views that have the same edges, whatever a case of them lacks.
    private void Covered(int c, int view)
    {
        var blocks = this.body.Blocks;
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
            if (flow is not { From: { } from, To: { } to } || ReferenceEquals(from, BoundType.Never) ||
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
                var held = !ran && flow.Operand < 0; // The callee itself, whose captured bindings its definition states.
                for (var i = 0; i < taken.Length; i++)
                {
                    if (cases.Has(taken[i]) && given[i].Origin is { } value && taken[i].Origin is { } place)
                    {
                        this.AtCallee(at, callee, ran ? new(value, place, Reversed(taken[i].Variance), held) : new(place, value, taken[i].Variance, held));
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
                if (giver.Gives && taker.Takes && Names(taker.Node, giver.Node) && (giver.Held != taker.Held || types.IsCalleeOrigin(giver.Node, callee, this.key)))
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
    // covariant inputs are not related. The call's other positions at the node join it (Covered); one of this body is related here too, unless a
    // captured binding has it. A meet that is taken from is every operand.
    private void AtCallee(in FlowSite at, BindingSymbol? callee, in CalleeEnd end)
    {
        this.calleeEnds.Add(end);
        var own = types.IsCalleeOrigin(end.Node, callee, this.key);
        if (end.Gives && !end.Held && !own)
        {
            this.Require(at, end.Origin, end.Node);
        }

        for (var i = 0; end.Takes && !end.Held && i < (own ? end.Node.Operands.Count : 1); i++)
        {
            var node = own ? end.Node.Operands[i] : end.Node;
            if (!own || !types.IsCalleeOrigin(node, callee, this.key))
            {
                this.Require(at, node, end.Origin);
            }
        }
    }

    private void Require(in FlowSite at, BoundOrigin longer, BoundOrigin shorter)
    {
        // The one known gap, removed with plan-r9 9.1b: a case's bound of an Origin that an annotation omits has no row in the initializer.
        if (!this.Related(at, longer, shorter) && !types.LacksCaseRow(this.key, longer, shorter, at.Site, this.viewBorrows[at.View]))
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

        var borrows = this.classes[at.Class].Borrows;
        this.asked.Clear();
        return this.Joined(
            at,
            this.CaseRead(types.OriginAtom(this.key, longer, at.Site), at.Site, borrows),
            this.CaseRead(types.OriginAtom(this.key, shorter, at.Site), at.Site, borrows));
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

        if (!this.asked.TryAdd((longer, shorter), value: false))
        {
            return this.asked[(longer, shorter)]; // Still being asked, a value that names itself proves nothing of itself.
        }

        return this.asked[(longer, shorter)] = this.Chained(at, longer, shorter) || this.Split(at, longer, shorter, from.Value, to.Value);
    }

    // A meet or a value at either end by its operands (Joined), then each meet that the walk down from the longer end (Chained's) met, as a longer
    // end of its own: the class has no edge from a meet to what each of its operands outlives.
    private bool Split(in FlowSite at, int longer, int shorter, BoundOrigin? from, BoundOrigin? to)
    {
        var below = this.met.ToArray();
        if (this.HeldBy(longer, from) is { } values)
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

        if (this.HeldBy(shorter, to) is { } bounds)
        {
            for (var i = 0; i < TyCtxt.HeldOperands(bounds); i++)
            {
                if (this.Joined(at, longer, types.HeldAtom(this.key, TyCtxt.HeldOperand(bounds, i), at.Site)))
                {
                    return true;
                }
            }
        }

        for (var i = 0; i < below.Length; i++)
        {
            if (this.Joined(at, below[i], shorter))
            {
                return true;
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

    // Whether a walk over the class's edges from `start`, down to shorter Origins or up, past Fixed nodes too, meets `end`; the Fixed nodes it
    // met, `start` included, in `descended` or `ascended`, and down, the meets below it in `met`.
    private bool Follow(int start, int end, int c, bool down)
    {
        var found = down ? this.descended : this.ascended;
        MirDataflow.Grow(ref this.reachStamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, this.slice.Atoms.Count);
        (this.reachStamps[start], this.reachQueue[0]) = (++this.reachStamp, start);
        found.Clear();
        if (down)
        {
            this.met.Clear();
        }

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

            if (down && node != start && this.slice.Atoms[node].Atom.Kind == OriginKind.Intersection)
            {
                this.met.Add(node);
            }

            tail = down ? this.Expand(node, tail, this.queryOutStart, this.queryOut, this.queryHeads) : this.Expand(node, tail, this.queryInStart, this.queryIn, this.queryTails);
        }

        return false;
    }

    // Where Covered asks: a class, one of its views, and a location with its site.
    private readonly record struct FlowSite(int Class, int View, SourceRef Site, int Block, int Index);

    // A position of a call at an Origin of its callee's signature: the Origin at the call, and the position's variance as an input's, a
    // result's reversed; it gives the node a bound unless it is contravariant, and takes one unless it is covariant. Held: of the callee itself.
    private readonly record struct CalleeEnd(BoundOrigin Node, BoundOrigin Origin, OriginVariance Variance, bool Held)
    {
        internal bool Gives => this.Variance != OriginVariance.Contravariant;

        internal bool Takes => this.Variance != OriginVariance.Covariant;
    }
}
