// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// The index of a class's edges and the walk along them, which MirOrigins' queries share: Fixed's equality (Pin, MirOrigins.Causes.cs), a group's walks
// (MirOrigins.Reaches.cs) and the flow check's (MirOrigins.Flows.cs).
// - Inputs: the body Judge last judged; its class's edges (ClassEdges: its active rows by MeetNode's rule, each a relation the body's
//   problems check, and its containment edges) and the kinds of its atoms there (ClassKind).
// - Invariants: one class's edges are indexed at a time, once until the next class or body; a query records no problem and changes no state
//   Judge's problems read.
// - Prohibitions: no Loan set, liveness or CFG order read; no fact of a body other than the one judged.
internal sealed partial class MirOrigins
{
    private int[] reachStamps = []; // The walks' and the meet law's stamps by node, and the walks' queue (the law's stack).
    private int[] reachQueue = [];
    private int reachStamp;
    private int[] queryTails = []; // The indexed class's edges (every one but a self edge, Fixed ones included), by tail and by head.
    private int[] queryHeads = [];
    private int[] queryOutStart = [];
    private int[] queryOut = [];
    private int[] queryInStart = [];
    private int[] queryIn = [];
    private int queryCount;
    private int edgesClass = -1; // The class whose edges the query arrays hold (-1: none; Judge re-forms classEdges).
    private int edgesNodes; // The node count they were indexed for.

    // The nodes a walk from a Fixed node's edges in one direction meets (Walk), never the node itself, which is stamped before the walk:
    // Pin's walks (MirOrigins.Causes.cs). Returns their count, reachQueue's first.
    private int Reach(int start, int[] index, int[] edges, int[] ends)
    {
        MirDataflow.Grow(ref this.reachStamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, this.slice.Atoms.Count);
        this.reachStamps[start] = ++this.reachStamp;
        return this.Walk(this.Expand(start, 0, index, edges, ends), index, edges, ends);
    }

    // A walk over one direction's edges from the nodes queued below `tail` (stamped reachStamp), not walking past a Fixed node: it walks
    // the edges of each node it meets that is not Fixed. Returns the count of nodes met, reachQueue's first; its node visits and edge steps
    // count in Work.
    private int Walk(int tail, int[] index, int[] edges, int[] ends)
    {
        for (var head = 0; head < tail; head++)
        {
            var node = this.reachQueue[head];
            tail = this.ClassKind(node, this.edgesClass) == OriginAtomKind.Fixed ? tail : this.Expand(node, tail, index, edges, ends);
        }

        this.work += tail;
        return tail;
    }

    // A node's edges in one direction (none at or past the indexed nodes): each end the walk has not met joins its queue at `tail`.
    private int Expand(int node, int tail, int[] index, int[] edges, int[] ends)
    {
        var (first, end) = node < this.edgesNodes ? (index[node], index[node + 1]) : (0, 0);
        this.work += end - first;
        for (var e = first; e < end; e++)
        {
            if (ends[edges[e]] is var next && this.reachStamps[next] != this.reachStamp)
            {
                (this.reachStamps[next], this.reachQueue[tail++]) = (this.reachStamp, next);
            }
        }

        return tail;
    }

    // A class's edges (ClassEdges) indexed by tail and by head, once until another class's or the next body's, their rows, edges and
    // nodes counted in Work; false when its meet law is over the storage limit (D20). It fails exactly when
    // ClassEdges fails for the class (the law's words restart per law), and Judge has then recorded the body's one OwnershipStorageLimit_Kd
    // from the same class edges (JudgeClass, MirDataflow.StorageLimit, table Origins) and stopped there, at this class or an earlier one: a
    // false answer always rests on that record. No source body reaches the limit within the test budget (MirOriginsTest.Unknown's
    // TheArenaIsAdmittedByTheAnalysesLimit note), so this argument, not a row, states it.
    private bool IndexClass(int c)
    {
        if (this.edgesClass == c)
        {
            return true;
        }

        (this.queryCount, this.edgesClass) = (0, -1);
        var formed = this.ClassEdges(c);
        this.work += this.slice.Rows.Count + this.classEdgeCount + this.slice.Atoms.Count;
        if (!formed)
        {
            return false;
        }

        foreach (var edge in this.classEdges.AsSpan(0, this.classEdgeCount))
        {
            if (edge.Tail != edge.Head)
            {
                MirDataflow.Grow(ref this.queryTails, this.queryCount + 1);
                MirDataflow.Grow(ref this.queryHeads, this.queryCount + 1);
                (this.queryTails[this.queryCount], this.queryHeads[this.queryCount++]) = (edge.Tail, edge.Head);
            }
        }

        (this.edgesClass, this.edgesNodes) = (c, this.slice.Atoms.Count);
        TyCtxt.OriginChains.Index(this.queryTails.AsSpan(0, this.queryCount), this.edgesNodes, ref this.queryOutStart, ref this.queryOut, ref this.cursors);
        TyCtxt.OriginChains.Index(this.queryHeads.AsSpan(0, this.queryCount), this.edgesNodes, ref this.queryInStart, ref this.queryIn, ref this.cursors);
        return true;
    }
}
