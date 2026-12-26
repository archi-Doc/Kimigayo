// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// MirOrigins' answer for a callee that no one sees (SPEC 15.6.4; PLAN G3008): whether what this body and the bodies nested in it do may bring a Loan
// from one Origin to another. MirBorrows.Contracts.cs asks it for the group of nodes that such a callee has, and MirBorrows.Outliving.cs for the Loans that may stand at
// a slot: BeginReaches once per view, Reaches once per group and slot.
// Input: the body Judge last judged, whose class edges, atoms and kinds answer; what its nested bodies form (MirContracts.AddFormed).
// Output: the pairs of a group's members of which a Loan at the one may come to the other.
// Invariants: a Loan comes along the class's edges and the formed ones. All Fixed Origins of the body count as one, for no one here sees what relates them.
// A meet, or an atom with a value in the class, is as the longer end every operand and as the shorter end one of them, as Related reads it
// (MirOrigins.Flows.cs): it leads where each of its operands does, and where its own edges do, and a giver's choice of several Origins is their meet. A group takes
// one walk for each taker, up from it, and the view one more, up from all Fixed nodes. What a recorded failure leaves open is yes.
// Must not: judge, record, or prove: a pair is what may be, never what holds. AtStatic alone reads a proof, the premises' own.
internal sealed partial class MirOrigins
{
    private readonly List<(int Longer, int Next)> reachLinks = []; // Lists by node, from 1 on: the tail of a formed edge into it, a meet it is in.
    private readonly List<int> heldNodes = []; // What the members of the group stand for, one run after another.
    private readonly List<ReachEnd> reachEnds = []; // The members' choices.
    private readonly List<int> aboveFixed = []; // The nodes from which a chain leads to a Fixed one, itself among them.
    private readonly List<bool> staticNodes = []; // AtStatic's answers in the view of BeginReaches, by node, as far as it has asked.
    private int[] formedAt = []; // By node: its first link to a formed edge's tail, or 0.
    private int[] meetAt = []; // By node: its first link to a meet that it is an operand of, or 0.
    private int[] meetOperands = []; // By node: of a meet, how many operands it has beside itself.
    private int[] operandsLeft = []; // The same less those that the walk has met.
    private int nodesRead; // How many nodes ReadNodes has read.
    private int reachClass; // The class of the view that BeginReaches read.
    private long reachView;

    /// <summary>Gets how many walks Reaches has made, and the nodes that they met: what a scaling check reads.</summary>
    internal (int Count, long Nodes) ReachWalks { get; private set; }

    /// <summary>Reads what a view's groups are asked over: its class, what the nested bodies form, and what leads to the body's Fixed Origins.</summary>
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

        (this.reachClass, this.reachView) = (c, view);
        this.staticNodes.Clear();
        if (!this.IndexClass(c))
        {
            return; // The body's one OwnershipStorageLimit_Kd, which Judge recorded (JudgeClass, D20).
        }

        this.reachLinks.Clear();
        Array.Clear(this.formedAt);
        Array.Clear(this.meetAt);
        foreach (var (from, to) in formed)
        {
            this.Link(ref this.formedAt, this.NodeIn(to, site), this.NodeIn(from, site));
        }

        this.nodesRead = 0;
        this.aboveFixed.Clear();
        this.ReadNodes(site);
        this.BeginWalk();
        var count = 0;
        foreach (var node in this.aboveFixed)
        {
            count = this.Enter(node, count);
        }

        count = this.Climb(count);
        this.aboveFixed.Clear();
        this.aboveFixed.AddRange(this.reachQueue.AsSpan(0, count));
    }

    /// <summary>Adds each giver and taker of a group of which a Loan at the first may come to the second in the view that <see cref="BeginReaches"/> read.</summary>
    /// <param name="group">What each member may stand for, by choices: one or more Origins, a choice's one after another; null for one that the call
    /// leaves its callee, which may be any. A taker's number is below 0.</param>
    /// <param name="site">A site in the body, which locates a broken contract.</param>
    /// <param name="pairs">What receives the pairs.</param>
    internal void Reaches(ReadOnlySpan<(int Member, int Choice, BoundOrigin? Origin)> group, SourceRef site, List<(int From, int To)> pairs)
    {
        this.heldNodes.Clear();
        this.reachEnds.Clear();
        var open = !this.IndexClass(this.reachClass);
        for (var i = 0; i < group.Length;)
        {
            var (member, choice, _) = group[i];
            var first = this.heldNodes.Count;
            var any = open;
            for (; i < group.Length && group[i].Member == member && (member < 0 || group[i].Choice == choice); i++)
            {
                any = any || group[i].Origin is null;
                if (!any)
                {
                    this.heldNodes.Add(this.NodeIn(group[i].Origin!, site));
                }
            }

            if (!any && this.heldNodes.Count > first + 1)
            {
                var whole = this.heldNodes[first];
                for (var j = first + 1; j < this.heldNodes.Count; j++)
                {
                    whole = types.MeetAtom(this.key, whole, this.heldNodes[j], site);
                }

                this.heldNodes.Insert(first, whole); // The body may relate the meet itself.
            }

            var own = this.heldNodes.Count;
            for (var j = first; !any && j < this.heldNodes.Count; j++)
            {
                any = this.Hold(this.heldNodes[j], first, site);
            }

            this.reachEnds.Add(new(member, first, own, this.heldNodes.Count, any));
        }

        this.ReadNodes(site);
        foreach (var taker in this.reachEnds)
        {
            if (taker.Member >= 0)
            {
                continue;
            }

            if (!taker.Any)
            {
                this.BeginWalk();
                var count = 0;
                for (var i = taker.First; i < taker.End; i++)
                {
                    count = this.Enter(this.heldNodes[i], count);
                }

                _ = this.Climb(count);
            }

            foreach (var giver in this.reachEnds)
            {
                if (giver.Member >= 0 && (giver.Any || taker.Any || this.Arrives(giver)))
                {
                    pairs.Add((giver.Member, taker.Member));
                }
            }
        }
    }

    /// <summary>Gets whether an Origin is at `static` in the view that <see cref="BeginReaches"/> read: a Fixed one that the premises of the view's own case prove to
    /// outlive it. A region of the body is none, whatever its bounds admit: that it can be there is no proof (<see cref="Outlives"/>). One closure answers for
    /// every node that there is.</summary>
    /// <param name="origin">The Origin, no callee's.</param>
    /// <param name="site">A site in the body, which locates a broken contract.</param>
    /// <returns>Whether it is.</returns>
    internal bool AtStatic(BoundOrigin origin, SourceRef site)
    {
        var node = this.NodeIn(origin, site);
        if (node >= this.staticNodes.Count)
        {
            using var oracle = types.UniversalRelations(this.key);
            oracle.Close(BoundOrigin.Static, this.viewBorrows[this.reachView], BorrowPattern.All);
            for (var i = this.staticNodes.Count; i < this.slice.Atoms.Count; i++)
            {
                this.staticNodes.Add(!this.slice.InLayer(i) && this.ClassKind(i, this.reachClass) == OriginAtomKind.Fixed && this.Derives(oracle, i));
            }
        }

        return this.staticNodes[node];
    }

    private int NodeIn(BoundOrigin origin, SourceRef site) => this.CaseRead(types.OriginAtom(this.key, origin, site), site, this.classes[this.reachClass].Borrows);

    // Adds the operands of a node to the member's run, which begins at `first`, each once; whether the node is Dependent, which may be any.
    private bool Hold(int node, int first, SourceRef site)
    {
        var read = this.ClassRead(node, this.reachClass);
        for (var i = 0; this.HeldBy(node, read.Value) is { } held && i < TyCtxt.HeldOperands(held); i++)
        {
            if (types.HeldAtom(this.key, TyCtxt.HeldOperand(held, i), site) is var operand && this.heldNodes.IndexOf(operand, first) < 0)
            {
                this.heldNodes.Add(operand);
            }
        }

        return read.Kind == OriginAtomKind.Dependent;
    }

    // Whether the last walk, up from a taker, met this giver: its one node, or of several their meet, which is the first, or each other one.
    private bool Arrives(in ReachEnd giver)
    {
        var met = giver.Own - 1;
        while (met > giver.First && this.reachStamps[this.heldNodes[met]] == this.reachStamp)
        {
            met--;
        }

        return (met == giver.First && giver.Own > giver.First + 1) || this.reachStamps[this.heldNodes[giver.First]] == this.reachStamp;
    }

    // Reads each node that is new since BeginReaches began, as a group's Origin or an operand may be: whether it is Fixed, and what it holds.
    private void ReadNodes(SourceRef site)
    {
        for (; this.nodesRead < this.slice.Atoms.Count; this.nodesRead++)
        {
            var node = this.nodesRead;
            var read = this.ClassRead(node, this.reachClass);
            MirDataflow.Grow(ref this.meetOperands, node + 1);
            this.meetOperands[node] = 0;
            for (var i = 0; this.HeldBy(node, read.Value) is { } held && i < TyCtxt.HeldOperands(held); i++)
            {
                if (types.HeldAtom(this.key, TyCtxt.HeldOperand(held, i), site) is var operand && operand != node)
                {
                    this.Link(ref this.meetAt, operand, node);
                    this.meetOperands[node]++;
                }
            }

            if (read.Kind == OriginAtomKind.Fixed)
            {
                this.aboveFixed.Add(node);
            }
        }
    }

    private void Link(ref int[] at, int node, int longer)
    {
        MirDataflow.Grow(ref at, node + 1);
        this.reachLinks.Add((longer, at[node]));
        at[node] = this.reachLinks.Count;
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

    // The walk up from the first `count` nodes queued, past Fixed nodes too; gives the count of nodes met, reachQueue's first. Work is Judge's alone.
    private int Climb(int count)
    {
        var judged = this.work;
        var past = false; // Whether the walk met a Fixed node.
        MirDataflow.Grow(ref this.operandsLeft, this.slice.Atoms.Count);
        Array.Copy(this.meetOperands, this.operandsLeft, this.slice.Atoms.Count);
        for (var head = 0; head < count; head++)
        {
            var node = this.reachQueue[head];
            if (!past && this.ClassKind(node, this.reachClass) == OriginAtomKind.Fixed)
            {
                past = true;
                foreach (var above in this.aboveFixed)
                {
                    count = this.Enter(above, count);
                }
            }

            count = this.Expand(node, count, this.queryInStart, this.queryIn, this.queryTails);
            for (var link = node < this.formedAt.Length ? this.formedAt[node] : 0; link != 0; link = this.reachLinks[link - 1].Next)
            {
                count = this.Enter(this.reachLinks[link - 1].Longer, count);
            }

            for (var link = node < this.meetAt.Length ? this.meetAt[node] : 0; link != 0; link = this.reachLinks[link - 1].Next)
            {
                var meet = this.reachLinks[link - 1].Longer;
                count = --this.operandsLeft[meet] == 0 ? this.Enter(meet, count) : count;
            }
        }

        this.work = judged;
        this.ReachWalks = (this.ReachWalks.Count + 1, this.ReachWalks.Nodes + count);
        return count;
    }

    // A choice of a member of a group: its run in heldNodes, its own nodes first, up to Own, then what they hold; and whether it may be any Origin.
    private readonly record struct ReachEnd(int Member, int First, int Own, int End, bool Any);
}
