// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// MirOrigins' answer for a callee that no one sees (SPEC 15.6.4; PLAN G3008): whether what this body and the bodies nested in it do may bring a Loan
// from one Origin to another. MirBorrows.Contracts.cs asks it for the group of nodes that such a callee has: BeginReaches once per view, Reaches once
// per group.
// Input: the body Judge last judged, whose class edges, atoms and kinds answer; what its nested bodies form (MirContracts.AddFormed).
// Output: the pairs of a group's members of which a Loan at the one may come to the other.
// Invariants: a Loan comes along the class's edges and the formed ones. All Fixed Origins of the body count as one, for no one here sees what relates them.
// A meet, or an atom with a value in the class, stands for any of its operands where a chain begins and where it ends, never in its middle: there it has
// only its edges. A group of n members takes one walk each, and the view one more, down from all Fixed nodes. What a recorded failure leaves open is yes.
// Must not: judge, record, or prove: a pair is what may be, never what holds.
internal sealed partial class MirOrigins
{
    private readonly List<(int Head, int Next)> formedEdges = []; // What the nested bodies form: an edge's head, and its tail's next edge, from 1 on.
    private readonly List<int> heldNodes = []; // What the members of the group stand for, one run after another.
    private readonly List<ReachEnd> reachEnds = []; // The members.
    private int[] formedAt = []; // By node: its first formed edge, from 1 on, or 0.
    private bool[] belowFixed = []; // By node: whether a chain leads there from a Fixed node.
    private int reachClass; // The class of the view that BeginReaches read.

    /// <summary>Gets how many walks Reaches has made, and the nodes that they met: what a scaling check reads.</summary>
    internal (int Count, long Nodes) ReachWalks { get; private set; }

    /// <summary>Reads what a view's groups are asked over: its class, what the nested bodies form, and what the body's Fixed Origins lead to.</summary>
    /// <param name="body">The body Judge last judged.</param>
    /// <param name="view">The view.</param>
    /// <param name="formed">What the nested bodies form, one Origin leading to the other each.</param>
    /// <param name="site">A site in the body, which locates a broken contract.</param>
    internal void BeginReaches(MirBody body, long view, ReadOnlySpan<(BoundOrigin From, BoundOrigin To)> formed, SourceRef site)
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

        this.reachClass = c;
        if (!this.IndexClass(c))
        {
            return; // The body's one OwnershipStorageLimit_Kd, which Judge recorded (JudgeClass, D20).
        }

        this.formedEdges.Clear();
        Array.Clear(this.formedAt);
        foreach (var (from, to) in formed)
        {
            var tail = this.NodeIn(from, site);
            var head = this.NodeIn(to, site);
            MirDataflow.Grow(ref this.formedAt, tail + 1);
            this.formedEdges.Add((head, this.formedAt[tail]));
            this.formedAt[tail] = this.formedEdges.Count;
        }

        this.BeginWalk();
        var count = 0;
        for (var node = 0; node < this.slice.Atoms.Count; node++)
        {
            count = this.ClassKind(node, c) == OriginAtomKind.Fixed ? this.Enter(node, count) : count;
        }

        Array.Clear(this.belowFixed);
        MirDataflow.Grow(ref this.belowFixed, this.slice.Atoms.Count);
        foreach (var node in this.reachQueue.AsSpan(0, this.Spread(count, out _)))
        {
            this.belowFixed[node] = true;
        }
    }

    /// <summary>Adds each two members of a group of which a Loan at the first may come to the second in the view that <see cref="BeginReaches"/> read.</summary>
    /// <param name="group">What each member stands for, one or more Origins, a member's one after another; null for one that the call leaves its
    /// callee, which may be any.</param>
    /// <param name="site">A site in the body, which locates a broken contract.</param>
    /// <param name="pairs">What receives the pairs.</param>
    internal void Reaches(ReadOnlySpan<(short Member, BoundOrigin? Origin)> group, SourceRef site, List<(short From, short To)> pairs)
    {
        this.heldNodes.Clear();
        this.reachEnds.Clear();
        var open = !this.IndexClass(this.reachClass);
        for (var i = 0; i < group.Length;)
        {
            var member = group[i].Member;
            var first = this.heldNodes.Count;
            var any = open;
            for (; i < group.Length && group[i].Member == member; i++)
            {
                any = any || group[i].Origin is not { } origin || this.Hold(this.NodeIn(origin, site), first, site);
            }

            this.reachEnds.Add(new(member, first, this.heldNodes.Count, any));
        }

        foreach (var giver in this.reachEnds)
        {
            var past = false; // Whether the walk met a Fixed node.
            if (!giver.Any)
            {
                this.BeginWalk();
                var count = 0;
                for (var i = giver.First; i < giver.End; i++)
                {
                    count = this.Enter(this.heldNodes[i], count);
                }

                _ = this.Spread(count, out past);
            }

            foreach (var taker in this.reachEnds)
            {
                if (giver.Member != taker.Member && (giver.Any || taker.Any || this.Arrives(taker, past)))
                {
                    pairs.Add((giver.Member, taker.Member));
                }
            }
        }
    }

    private int NodeIn(BoundOrigin origin, SourceRef site) => this.CaseRead(types.OriginAtom(this.key, origin, site), site, this.classes[this.reachClass].Borrows);

    // Adds a node and what it holds, each once in the member's run, which begins at `first`; whether one of them is Dependent, which may be any.
    private bool Hold(int node, int first, SourceRef site)
    {
        if (this.heldNodes.IndexOf(node, first) >= 0)
        {
            return false;
        }

        this.heldNodes.Add(node);
        var read = this.ClassRead(node, this.reachClass);
        var any = read.Kind == OriginAtomKind.Dependent;
        for (var i = 0; !any && this.HeldBy(node, read.Value) is { } held && i < TyCtxt.HeldOperands(held); i++)
        {
            any = this.Hold(types.HeldAtom(this.key, TyCtxt.HeldOperand(held, i), site), first, site);
        }

        return any;
    }

    // Whether the last walk met what a member stands for, or, where it met a Fixed node, a chain leads there from another one.
    private bool Arrives(in ReachEnd taker, bool past)
    {
        var arrives = false;
        for (var i = taker.First; !arrives && i < taker.End; i++)
        {
            var node = this.heldNodes[i];
            arrives = this.reachStamps[node] == this.reachStamp ||
                (past && ((node < this.belowFixed.Length && this.belowFixed[node]) || this.ClassKind(node, this.reachClass) == OriginAtomKind.Fixed));
        }

        return arrives;
    }

    private void BeginWalk()
    {
        MirDataflow.Grow(ref this.reachStamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, this.slice.Atoms.Count);
        this.reachStamp++;
    }

    // Queues a node that the walk has not met, at `count`; gives the count.
    private int Enter(int node, int count)
    {
        if (this.reachStamps[node] == this.reachStamp)
        {
            return count;
        }

        (this.reachStamps[node], this.reachQueue[count]) = (this.reachStamp, node);
        return count + 1;
    }

    // The walk down from the first `count` nodes queued, past Fixed nodes too; gives the count of nodes met, reachQueue's first. Work is Judge's alone.
    private int Spread(int count, out bool past)
    {
        var judged = this.work;
        past = false;
        for (var head = 0; head < count; head++)
        {
            var node = this.reachQueue[head];
            past |= this.ClassKind(node, this.reachClass) == OriginAtomKind.Fixed;
            count = this.Expand(node, count, this.queryOutStart, this.queryOut, this.queryHeads);
            for (var edge = node < this.formedAt.Length ? this.formedAt[node] : 0; edge != 0; edge = this.formedEdges[edge - 1].Next)
            {
                count = this.Enter(this.formedEdges[edge - 1].Head, count);
            }
        }

        this.work = judged;
        this.ReachWalks = (this.ReachWalks.Count + 1, this.ReachWalks.Nodes + count);
        return count;
    }

    // A member of a group: its run in heldNodes, and whether it may be any Origin.
    private readonly record struct ReachEnd(short Member, int First, int End, bool Any);
}
