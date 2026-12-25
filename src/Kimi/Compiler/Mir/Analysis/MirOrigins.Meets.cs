// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// MirOrigins' meet law at a shorter end (SPEC 15.3.6: `(a and b) outlives c` exactly when `a outlives c` and `b outlives c`), the last step
// of ClassEdges, so that Judge's chains and Outlives' walks both read its edges.
// - Responsibility: for each non-Fixed meet m = o1 and ... and on and each class edge u -> m whose tail is not one of m's operands, an edge
//   u -> (g1 and ... and gn) at that edge's site and row for each choice of one bound gi per operand, judged as any edge into a Fixed node;
//   first, the same in-edge into m read, m with each region it names read as its candidate in the class's case (TyCtxt.ReadMeet; SPEC
//   15.3.6, 15.6.5, the owner's O-728 (A); PLAN G1975), a Fixed node judged as any derived edge, a meet with a region left closed below,
//   none where one non-Fixed operand is left alone (what outlives a meet bounds no operand of it: SPEC 15.3.6, a variable left out of a
//   candidate "stays an operand of a meet that names it"; M's g2267 m-q13 8); and likewise each in-edge into a region whose value left a bound out
//   (ReadsShorter; PLAN G2297, G2267), a meet of one, but from a node with that same reading, whose own in-edges are related to it; and
//   before both, each relation that a nested body forms and may prove by the value of a region read by its lower bounds (Formed; SPEC
//   15.6.5; PLAN G3212), at the callable whose Type it belongs to, as no edge of the class leads from that value to the relation's head;
//   such an edge into a meet goes on to the meet read only where a reader takes one of the meet's regions (ReadsMeet), as no one else
//   reads both ends as their values.
// - Inputs: the class's row and containment edges (classEdges); the C1-F4 view's atoms, a meet's operands as the view holds them
//   (TyCtxt.MeetOperand), a choice's canonical meet by TyCtxt.MeetAtom (a Fixed atom of the body's table) and a read meet by
//   TyCtxt.ReadMeet, in the class's borrow binders.
// - Outputs: the derived edges, appended to classEdges by meet in the order the meets first keep a bound, then by in-edge and bound; and
//   meetWords, the words the choices and derived edges add to the class's arena (D20).
// - Invariants: an operand's bounds are the operand when it is Fixed, else each Fixed node its walk over the class's edges meets (never past
//   a Fixed node, never along an operand's edge into its own meet: `o outlives (o and ...)` bounds nothing) and each bound of another meet
//   the walk enters, but a meet that names every Origin of another of them, as what outlives that other one outlives it (Strongest; SPEC
//   15.3.6), so a chain of meets, each entered by the walks of the ones before it, has one choice per bound and not one per set of them
//   (PLAN G2695); each choice's canonical meet is kept once per meet (a per-close stamp; a choice that only another operand's bounds or a
//   later close make weaker stays, and its relation then holds wherever the stronger one's does); meets close in a worklist, and a meet
//   closes again when a meet one of its walks entered gains a bound; before a close enumerates, its product times m's in-edges that take
//   derived edges is added to meetWords, so over MirDataflow.Within the law stops, no choice skipped, and the body gets
//   OwnershipStorageLimit_Kd; storage is pooled and the view interns each canonical meet once, so a warm run allocates nothing.
// - Cost: a close is its operands' walks (stamped, each node once per walk), the comparison of each walk's bounds (Strongest: each Origin
//   that a meet among them names is read once by the stamp, and the meets that name no bound of one Origin are compared in pairs) plus its
//   choices (the product of its operands' bound counts), each one MeetAtom fold over its operands and one stamp, so it is linear in its
//   choices; a meet closes once, plus once per bound a meet it waits on gains. Work adds each walk step, each Origin and pair compared, each
//   choice's fold and stamp, and each kept bound's stamp at a close; the choices and derived edges count in the arena (meetWords).
// - Prohibitions: no cap on the choices; no edge to a non-Fixed node; no record (Join and Chains judge the derived edges).
internal sealed partial class MirOrigins
{
    private readonly List<(BoundOrigin Source, BoundOrigin Target, SourceRef Site)> formed = []; // What nested bodies form into the class's regions (Formed), reused.
    private readonly List<(int Tail, int Head, SourceRef Site)> owed = []; // Those not yet proven by a region's value, as nodes (OweFormed), reused.
    private int[] lawTails = []; // The class's edges before the law, by edge, indexed by tail and by head.
    private int[] lawHeads = [];
    private int[] lawOutStart = [];
    private int[] lawOut = [];
    private int[] lawInStart = [];
    private int[] lawIn = [];
    private bool[] lawShorter = []; // Per node before the law: whether its value in the class's case may be no end of its in-edges (TyCtxt.ReadsShorter).
    private bool[] lawLower = []; // Per node before the law: whether its value in the class's case is its strongest lower bound (TyCtxt.ReadsLower).
    private int lawNodes; // The nodes before the law; a canonical meet it adds is Fixed and on no edge it walks.
    private int[] operandAt = []; // Per meet: where its operand nodes start in operandNodes (-1: not named yet).
    private int[] operandNodes = [];
    private int operandCount;
    private int[] boundFirst = []; // Per meet: its kept bounds, a list through boundNext (-1: none) ending at boundLast.
    private int[] boundLast = [];
    private int[] boundNodes = [];
    private int[] boundNext = [];
    private int boundCount;
    private int[] boundMeets = []; // The meets in the order they first keep a bound.
    private int boundMeetCount;
    private int[] waitFirst = []; // Per meet: the meets whose walks entered it, in order, a list through waitNext (-1: none).
    private int[] waitNodes = [];
    private int[] waitNext = [];
    private int waitCount;
    private int[] lawQueue = []; // The worklist, a ring holding each meet once at a time.
    private bool[] lawQueued = [];
    private int[] choices = []; // A close's bounds, operand i's from choiceStart[i], and the digits of its current choice.
    private int[] choiceStart = [];
    private int[] digits = [];
    private int[] ledStamps = []; // Per node: the last walk of a region read from below that reached it (Formed; Lead).
    private long meetWords;

    // The meet law over the class's edges formed so far (ClassEdges), in the class's borrow binders; false when its words are over the
    // limit (D20).
    private bool MeetLaw(BorrowPattern borrows)
    {
        (this.lawNodes, this.meetWords) = (0, 0);
        this.owed.Clear();
        if (!this.LawNodes(borrows, out var lower))
        {
            return true;
        }

        if (lower)
        {
            this.Formed(borrows);
            this.LawNodes(borrows, out _);
        }

        var (nodes, recorded) = (this.lawNodes, this.classEdgeCount);
        this.ResetLaw(nodes);
        if (this.owed.Count != 0)
        {
            this.OweFormed(nodes, borrows);
        }

        // A read meet is interned before the law takes its nodes, so one with a region left (none there) is closed below as any meet; a read
        // that is one of the meet's operands, not Fixed, relates nothing. What a derived edge brings into a meet reaches its read where a reader takes one.
        for (int e = 0, formed = this.classEdgeCount; e < formed; e++)
        {
            var edge = this.classEdges[e];
            var meet = this.IsMeet(edge.Head);
            if ((meet ? !this.OperandEdge(edge) && (e < recorded || types.ReadsMeet(this.slice.Atoms[edge.Head].Atom, borrows)) : this.lawShorter[edge.Head]) &&
                types.ReadMeet(this.key, edge.Head, borrows, this.valueBinders, edge.Site) is var read && read != edge.Head &&
                (meet ? this.ClassKind(read, this.formedClass) == OriginAtomKind.Fixed || !this.OperandOf(edge.Head, read, edge.Site)
                    : types.ReadMeet(this.key, edge.Tail, borrows, this.valueBinders, edge.Site) != read))
            {
                this.Related(edge with { Head = read });
            }
        }

        var count = this.classEdgeCount;
        (nodes, this.lawNodes) = (this.slice.Atoms.Count, this.slice.Atoms.Count);
        this.IndexLaw(count, nodes);
        this.ResetLaw(nodes);
        var (head, queued) = (0, 0);
        for (var m = 0; m < nodes; m++)
        {
            if (this.IsMeet(m) && this.DerivedIns(m, out _) > 0)
            {
                (this.lawQueue[queued++], this.lawQueued[m]) = (m, true);
            }
        }

        while (queued > 0)
        {
            var m = this.lawQueue[head];
            (head, queued, this.lawQueued[m]) = ((head + 1) % nodes, queued - 1, false);
            if (!this.Close(m, out var gained))
            {
                return false;
            }

            for (var w = gained ? this.waitFirst[m] : -1; w >= 0; w = this.waitNext[w])
            {
                if (this.waitNodes[w] is var waiting && !this.lawQueued[waiting])
                {
                    (this.lawQueue[(head + queued++) % nodes], this.lawQueued[waiting]) = (waiting, true);
                }
            }
        }

        for (var i = 0; i < this.boundMeetCount; i++)
        {
            var m = this.boundMeets[i];
            for (var j = this.lawInStart[m]; j < this.lawInStart[m + 1]; j++)
            {
                var edge = this.classEdges[this.lawIn[j]];
                for (var b = this.OperandEdge(edge) ? -1 : this.boundFirst[m]; b >= 0; b = this.boundNext[b])
                {
                    this.Related(edge with { Head = this.boundNodes[b] });
                }
            }
        }

        return true;
    }

    // Takes the atoms of the body's table that are no nodes of the law yet; whether the law reads one of them, and (`lower`) whether one of them reads its lower bounds.
    private bool LawNodes(BorrowPattern borrows, out bool lower)
    {
        var (first, any) = (this.lawNodes, false);
        this.lawNodes = this.slice.Atoms.Count;
        MirDataflow.Grow(ref this.lawShorter, this.lawNodes);
        MirDataflow.Grow(ref this.lawLower, this.lawNodes);
        lower = false;
        for (var v = first; v < this.lawNodes; v++)
        {
            var open = this.ClassKind(v, this.formedClass) != OriginAtomKind.Fixed;
            var atom = this.slice.Atoms[v].Atom;
            this.lawShorter[v] = open && types.ReadsShorter(atom, borrows);
            lower |= this.lawLower[v] = open && types.ReadsLower(atom, borrows);
            any |= this.lawShorter[v] || this.lawLower[v] || this.IsMeet(v);
        }

        return any;
    }

    // SPEC 15.6.5 ("A relation that a nested body forms between two Origins of the bodies around it, a region and its candidate included, .. belongs to the Type of its callable as an
    // `origin` clause"; PLAN G3212): each relation u -> t that a nested body forms (TyCtxt.FormedInto) and may prove by the value of a region of this body read by its lower bounds, once: u
    // outlives that value, in this case alone (a set of cases has one only where each of them has), and the region leads to t (LeadsTo). No edge of the class leads from the value to t. Formed
    // reads each as nodes, before the law takes its nodes; OweFormed draws those that a region proves.
    private void Formed(BorrowPattern borrows)
    {
        this.formed.Clear();
        types.FormedInto(this.key, borrows, this.formed);
        foreach (var (source, target, site) in this.formed)
        {
            var tail = this.CaseRead(types.OriginAtom(this.key, source, site), site, borrows);
            var head = this.CaseRead(types.OriginAtom(this.key, target, site), site, borrows);
            if (tail != head)
            {
                this.owed.Add((tail, head, site));
            }
        }
    }

    private void OweFormed(int nodes, BorrowPattern borrows)
    {
        this.IndexLaw(this.classEdgeCount, nodes);
        for (var k = 0; k < nodes && this.owed.Count > 0; k++)
        {
            if (!this.lawLower[k])
            {
                continue;
            }

            var value = types.ReadMeet(this.key, k, borrows, BorrowPattern.All, this.owed[0].Site);
            var stamp = this.Lead(k, nodes, ref this.ledStamps);
            for (var i = this.owed.Count - 1; i >= 0; i--)
            {
                var (tail, head, site) = this.owed[i];
                if (tail != k && this.LeadsTo(head, stamp, site) && this.OutlivesValue(tail, value, nodes, borrows, site))
                {
                    this.Owe(tail, head, nodes, borrows, site);
                    this.owed[i] = this.owed[^1];
                    this.owed.RemoveAt(this.owed.Count - 1);
                }
            }
        }
    }

    // Whether the walk stamped `stamp` (Lead) reaches `head`, itself or, a meet, by one of its operands, as each of them outlives it (SPEC 15.2.2).
    private bool LeadsTo(int head, int stamp, SourceRef site)
    {
        if (this.ledStamps[head] == stamp || !this.IsMeet(head))
        {
            return this.ledStamps[head] == stamp;
        }

        var at = this.Operands(head, site);
        foreach (var operand in this.operandNodes.AsSpan(at, this.MeetOperands(head)))
        {
            if (operand < this.lawNodes && this.ledStamps[operand] == stamp)
            {
                return true;
            }
        }

        return false;
    }

    // The edges of one relation that a region proves (Formed): `tail` -> `head`, but for a head whose value, read by its lower bounds, is `tail` what it leads to, in turn, stands for it, so
    // that no region becomes its value by the law's own edges (MirOrigins.Causes' Pin).
    private void Owe(int tail, int head, int nodes, BorrowPattern borrows, SourceRef site)
    {
        var judge = new ChainJudge(this, site, -1, back: false);
        MirDataflow.Grow(ref this.reachStamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, nodes);
        var stamp = ++this.reachStamp;
        var depth = 0;
        (this.reachStamps[head], this.reachQueue[depth++]) = (stamp, head);
        while (depth > 0)
        {
            var v = this.reachQueue[--depth];
            var stands = this.lawLower[v] && types.ReadMeet(this.key, v, borrows, BorrowPattern.All, site) == tail;
            if (!stands && v != tail)
            {
                this.chains.Relate(ref judge, tail, v);
            }

            for (var i = this.lawOutStart[v]; stands && i < this.lawOutStart[v + 1]; i++)
            {
                this.work++;
                var edge = this.classEdges[this.lawOut[i]];
                if (this.reachStamps[edge.Head] != stamp && !this.OperandEdge(edge))
                {
                    (this.reachStamps[edge.Head], this.reachQueue[depth++]) = (stamp, edge.Head);
                }
            }
        }
    }

    // The class's first `count` edges by tail and by head.
    private void IndexLaw(int count, int nodes)
    {
        MirDataflow.Grow(ref this.lawTails, count);
        MirDataflow.Grow(ref this.lawHeads, count);
        for (var e = 0; e < count; e++)
        {
            (this.lawTails[e], this.lawHeads[e]) = (this.classEdges[e].Tail, this.classEdges[e].Head);
        }

        TyCtxt.OriginChains.Index(this.lawTails.AsSpan(0, count), nodes, ref this.lawOutStart, ref this.lawOut, ref this.cursors);
        TyCtxt.OriginChains.Index(this.lawHeads.AsSpan(0, count), nodes, ref this.lawInStart, ref this.lawIn, ref this.cursors);
    }

    // Stamps `from` and each node that the indexed edges lead to from it in `stamps`; returns the stamp.
    private int Lead(int from, int nodes, ref int[] stamps)
    {
        MirDataflow.Grow(ref stamps, this.slice.Atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, nodes);
        var stamp = ++this.reachStamp;
        var depth = 0;
        (stamps[from], this.reachQueue[depth++]) = (stamp, from);
        while (depth > 0)
        {
            var v = this.reachQueue[--depth];
            for (var i = this.lawOutStart[v]; i < this.lawOutStart[v + 1]; i++)
            {
                this.work++;
                if (this.classEdges[this.lawOut[i]].Head is var head && stamps[head] != stamp)
                {
                    (stamps[head], this.reachQueue[depth++]) = (stamp, head);
                }
            }
        }

        return stamp;
    }

    // Whether a node, as a reader of its value takes it, outlives `value` in the case: by the body's premises, or, a region without a value, by the edges that lead from it.
    private bool OutlivesValue(int node, int value, int nodes, BorrowPattern borrows, SourceRef site)
    {
        var read = types.ReadMeet(this.key, node, borrows, BorrowPattern.All, site);
        if (read == value)
        {
            return true;
        }

        if (this.ClassKind(read, this.formedClass) != OriginAtomKind.Fixed)
        {
            return read < nodes && this.Lead(read, nodes, ref this.reachStamps) is var stamp && value < nodes && this.reachStamps[value] == stamp;
        }

        var oracle = this.Oracle(this.InLayer(read, value, -1));
        oracle.Close(this.slice.Atoms[value].Atom, borrows, this.valueBinders);
        this.work++;
        return this.Derives(oracle, read);
    }

    private void ResetLaw(int nodes)
    {
        MirDataflow.Grow(ref this.operandAt, nodes);
        MirDataflow.Grow(ref this.boundFirst, nodes);
        MirDataflow.Grow(ref this.boundLast, nodes);
        MirDataflow.Grow(ref this.waitFirst, nodes);
        MirDataflow.Grow(ref this.lawQueue, nodes);
        MirDataflow.Grow(ref this.lawQueued, nodes);
        this.operandAt.AsSpan(0, nodes).Fill(-1);
        this.boundFirst.AsSpan(0, nodes).Fill(-1);
        this.waitFirst.AsSpan(0, nodes).Fill(-1);
        this.lawQueued.AsSpan(0, nodes).Clear();
        (this.operandCount, this.boundCount, this.boundMeetCount, this.waitCount) = (0, 0, 0, 0);
    }

    // One close of meet m: every operand's bounds, then each choice of one bound per operand, whose canonical meet is kept once; none while
    // an operand has no bound; false when the choices' words are over the limit (D20).
    private bool Close(int m, out bool gained)
    {
        gained = false;
        var ins = this.DerivedIns(m, out var site);
        var at = this.Operands(m, site);
        var operands = this.MeetOperands(m);
        MirDataflow.Grow(ref this.choiceStart, operands + 1);
        MirDataflow.Grow(ref this.digits, operands);
        var (found, product) = (0, 1L);
        for (var i = 0; i < operands; i++)
        {
            this.choiceStart[i] = found;
            found = this.Strongest(found, this.Walk(this.operandNodes[at + i], m, found), site);
            product = Math.Min(product * (found - this.choiceStart[i]), 1L << 32);
        }

        this.choiceStart[operands] = found;
        if (product == 0)
        {
            return true;
        }

        this.meetWords += product * ins; // C-49 N1: counted before the choices are formed, so none is skipped.
        if (!MirDataflow.Within(this.meetWords))
        {
            return false;
        }

        var kept = ++this.reachStamp; // The walks are done: this close's stamp marks m's kept bounds and each choice it keeps.
        for (var b = this.boundFirst[m]; b >= 0; b = this.boundNext[b])
        {
            this.reachStamps[this.boundNodes[b]] = kept;
            this.work++;
        }

        this.digits.AsSpan(0, operands).Clear();
        for (var k = 0; k < operands;)
        {
            var choice = this.choices[this.choiceStart[0] + this.digits[0]];
            for (var i = 1; i < operands; i++)
            {
                choice = types.MeetAtom(this.key, choice, this.choices[this.choiceStart[i] + this.digits[i]], site);
            }

            this.work += operands; // The fold (operands - 1 MeetAtom calls) and the stamp.
            gained |= this.Keep(m, choice, kept);
            for (k = 0; k < operands && ++this.digits[k] == this.choiceStart[k + 1] - this.choiceStart[k]; k++)
            {
                this.digits[k] = 0;
            }
        }

        return true;
    }

    // An operand's bounds, appended to choices from `found`, each once: the operand when it is Fixed, else each Fixed node its walk meets and
    // each bound of another meet it enters, m waiting on that meet; returns their end.
    private int Walk(int start, int m, int found)
    {
        var atoms = this.slice.Atoms;
        MirDataflow.Grow(ref this.reachStamps, atoms.Count);
        MirDataflow.Grow(ref this.reachQueue, this.lawNodes);
        var stamp = ++this.reachStamp;
        var depth = 0;
        if (this.ClassKind(start, this.formedClass) == OriginAtomKind.Fixed)
        {
            return this.Found(start, stamp, found);
        }

        (this.reachStamps[start], this.reachQueue[depth++]) = (stamp, start);
        while (depth > 0)
        {
            var v = this.reachQueue[--depth];
            for (var i = v < this.lawNodes ? this.lawOutStart[v] : 0; v < this.lawNodes && i < this.lawOutStart[v + 1]; i++)
            {
                var edge = this.classEdges[this.lawOut[i]];
                this.work++;
                if (this.OperandEdge(edge))
                {
                    continue;
                }

                if (this.ClassKind(edge.Head, this.formedClass) == OriginAtomKind.Fixed)
                {
                    found = this.Found(edge.Head, stamp, found);
                    continue;
                }

                if (this.reachStamps[edge.Head] == stamp)
                {
                    continue;
                }

                this.reachStamps[edge.Head] = stamp;
                if (edge.Head != m && this.IsMeet(edge.Head))
                {
                    this.Wait(edge.Head, m);
                    for (var b = this.boundFirst[edge.Head]; b >= 0; b = this.boundNext[b])
                    {
                        found = this.Found(this.boundNodes[b], stamp, found);
                    }
                }

                this.reachQueue[depth++] = edge.Head;
            }
        }

        return found;
    }

    // SPEC 15.3.6 (`(a and b) outlives c` exactly when each does, `a outlives (a and b)`): the last walk's bounds, choices from `from` to
    // `found`, without each meet that names every Origin of another of them, in their order; returns their end. That other bound outlives
    // the meet, so with the same choices of the other operands what outlives its choice outlives the meet's: the relation to the meet's
    // choice (SPEC 15.6.5) follows from the one that stays, and fails only where that one fails. The walk's stamp tells a bound that is one
    // Origin, and the meets that name none of those are compared in pairs.
    private int Strongest(int from, int found, SourceRef site)
    {
        var atoms = this.slice.Atoms;
        var kept = from;
        for (var i = from; i < found; i++)
        {
            this.choices[kept] = this.choices[i];
            kept += NamesBound(this.choices[i]) ? 0 : 1;
        }

        (found, kept) = (kept, from);
        for (var i = from; i < found; i++)
        {
            var bound = atoms[this.choices[i]].Atom;
            var weaker = false;
            for (var j = from; bound.Kind == OriginKind.Intersection && !weaker && j < found; j++)
            {
                this.work++;
                weaker = (j < kept || j > i) && NamesEach(bound, atoms[this.choices[j]].Atom); // Between them: `bound` and slots already moved.
            }

            this.choices[kept] = this.choices[i];
            kept += weaker ? 0 : 1;
        }

        return kept;

        bool NamesBound(int bound)
        {
            var names = false;
            for (var o = 0; !names && o < atoms[bound].Atom.Operands.Count; o++)
            {
                this.work++;
                var origin = types.MeetOperand(this.key, bound, o, site);
                names = origin < this.reachStamps.Length && this.reachStamps[origin] == this.reachStamp;
            }

            return names;
        }

        // Both hold their Origins in Meet's order.
        static bool NamesEach(BoundOrigin meet, BoundOrigin other)
        {
            var named = 0;
            for (var i = 0; named < TyCtxt.HeldOperands(other) && i < meet.Operands.Count; i++)
            {
                named += ReferenceEquals(meet.Operands[i], TyCtxt.HeldOperand(other, named)) ? 1 : 0;
            }

            return named == TyCtxt.HeldOperands(other);
        }
    }

    // A bound of the walk stamped `stamp`, appended once (a Fixed node is never walked past, so its stamp marks it found).
    private int Found(int node, int stamp, int found)
    {
        if (this.reachStamps[node] == stamp)
        {
            return found;
        }

        this.reachStamps[node] = stamp;
        MirDataflow.Grow(ref this.choices, found + 1);
        this.choices[found] = node;
        return found + 1;
    }

    // Keeps a choice as m's bound unless the close's stamp marks it kept (the same interned canonical meet); true when kept.
    private bool Keep(int m, int choice, int stamp)
    {
        MirDataflow.Grow(ref this.reachStamps, choice + 1);
        if (this.reachStamps[choice] == stamp)
        {
            return false;
        }

        this.reachStamps[choice] = stamp;
        var n = this.boundCount++;
        MirDataflow.Grow(ref this.boundNodes, this.boundCount);
        MirDataflow.Grow(ref this.boundNext, this.boundCount);
        (this.boundNodes[n], this.boundNext[n]) = (choice, -1);
        if (this.boundFirst[m] < 0)
        {
            this.boundFirst[m] = n;
            MirDataflow.Grow(ref this.boundMeets, this.boundMeetCount + 1);
            this.boundMeets[this.boundMeetCount++] = m;
        }
        else
        {
            this.boundNext[this.boundLast[m]] = n;
        }

        this.boundLast[m] = n;
        return true;
    }

    // m waits on meet h: a bound h gains closes m again; each waiter once, in order.
    private void Wait(int h, int m)
    {
        var last = -1;
        for (var w = this.waitFirst[h]; w >= 0; (last, w) = (w, this.waitNext[w]))
        {
            if (this.waitNodes[w] == m)
            {
                return;
            }
        }

        var n = this.waitCount++;
        MirDataflow.Grow(ref this.waitNodes, this.waitCount);
        MirDataflow.Grow(ref this.waitNext, this.waitCount);
        (this.waitNodes[n], this.waitNext[n]) = (m, -1);
        if (last < 0)
        {
            this.waitFirst[h] = n;
        }
        else
        {
            this.waitNext[last] = n;
        }
    }

    // m's in-edges that take derived edges (their tails not its operands), and the first one's site.
    private int DerivedIns(int m, out SourceRef site)
    {
        site = default;
        var count = 0;
        for (var j = this.lawInStart[m]; j < this.lawInStart[m + 1]; j++)
        {
            var edge = this.classEdges[this.lawIn[j]];
            if (!this.OperandEdge(edge))
            {
                site = count++ == 0 ? edge.Site : site;
            }
        }

        return count;
    }

    // Whether an edge is an operand's into its own meet (`o outlives (o and ...)`, a fact that bounds nothing).
    private bool OperandEdge(in ClassEdge edge) => this.IsMeet(edge.Head) && this.OperandOf(edge.Head, edge.Tail, edge.Site);

    // Whether `node` is an operand of the meet m (Operands first: it may grow operandNodes).
    private bool OperandOf(int m, int node, SourceRef site)
    {
        var at = this.Operands(m, site);
        return this.operandNodes.AsSpan(at, this.MeetOperands(m)).Contains(node);
    }

    // A meet's operand nodes, named once (as the view holds them, TyCtxt.MeetOperand); where they start in operandNodes.
    private int Operands(int m, SourceRef site)
    {
        if (this.operandAt[m] < 0)
        {
            var operands = this.MeetOperands(m);
            this.operandAt[m] = this.operandCount;
            MirDataflow.Grow(ref this.operandNodes, this.operandCount + operands);
            for (var i = 0; i < operands; i++)
            {
                this.operandNodes[this.operandCount++] = this.MeetOperand(m, i, site);
            }
        }

        return this.operandAt[m];
    }

    // A non-Fixed meet the law closes: an Inferred or Dependent meet node before the law.
    private bool IsMeet(int v)
        => v < this.lawNodes && this.slice.Atoms[v].Atom.Kind == OriginKind.Intersection && this.ClassKind(v, this.formedClass) != OriginAtomKind.Fixed;
}
