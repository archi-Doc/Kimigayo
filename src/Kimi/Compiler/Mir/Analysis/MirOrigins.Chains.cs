// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// MirOrigins' judgment of one class (2a0-D §6.2-§6.4; D15-D17, D19, D20), A5's adapter of R4-M118's chain judgment (TyCtxt.OriginChains, PLAN
// G318): its edges (each active row, Longer -> Shorter and back for an equality, a meet expanded by MeetNode's rule, a shorter meet's
// operand edges once per class; each containment edge; the meet law's, MirOrigins.Meets.cs); an edge between two Fixed Origins judged at
// once, one oracle test (an Equality row failing both ways is one problem); the chains through the inner nodes (OriginChains); and at each
// edge into a Fixed node a problem per finite source (Refuted) and
// per fixed source the oracle does not derive (Unknown; into an Origin that the body's result publishes per call, a source that own relations alone bring is none: Sources), the oracle
// closed once per target and part over the class's case set (its borrow
// binders B and the body's ValueBinders F, RS-6b). An edge of the layer's part (a layer row, or an edge between a Field initializer's atoms)
// is judged with the layer's oracle, the Type's public premises (DECISIONS R4-M101 E4, R4-M110 Q1 (a), R4-M114). A
// Dependent node, an end a Binding failure left Unbound or an unclassified Closure's pending atom (DECISIONS R4-M126 §2.5 (c)), an atom
// no row classes in an incomplete compilation (rows 1 and 9, BU-102's placeholder), or an enclosing body's region with such a value
// (row 6), related by its value's operands, is never a source or a judged target: it passes on
// what reaches it, so a chain through it is judged between its ends and one ending at it records nothing (SPEC 23.1.2; DECISIONS
// R4-M118). A failing chain with an end the view marks an enclosing body's call region, or a `let` region whose reading in the class is not
// published, is the located limit instead of its record (NestedLimit). A failed fixed source with a value in the class (an enclosing body's local region the body carries, row 6, or one of its
// own regions fixed at its call, row 5) is judged as that value over the class's case set where the oracle reads it so (Split,
// UniversalRelations.SplitValue; PLAN G492-a (ii), O-422 (a), G1667): that value's operands (TyCtxt.HeldOperand), or the source itself
// where the class's case set has none. A Ref's own Finite atom is Inferred in a class reaching each of its Refs through a borrow layer where another
// class does not (Promote; Z19's rule (A), staged).

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

internal sealed partial class MirOrigins
{
    private readonly TyCtxt.OriginChains chains = new();
    private readonly HashSet<(int Operand, bool InTurn)> splitNodes = []; // The operands one failed source's split has judged (Unproven), reused.
    private readonly List<int> leading = []; // The nodes from which relations lead to one target (Sources), and as a set; reused.
    private readonly HashSet<int> leads = [];
    private ulong classViews; // The judged class's views and the borrow binders they all share, the oracle's condition (SPEC 15.6.5).
    private BorrowPattern condition;
    private long arenaWords; // The last arena the chains asked for, with the meet law's words (D20).
    private (int Tail, int Head, int Row, int Pending) lastDirect; // The last failed direct edge and its problem's index.
    private ClassEdge[] classEdges = []; // A class's edges by MeetNode's rule, in order (ClassEdges), reused.
    private int[] reaching = []; // By Ref: the classes with a containment edge of it (Reaching, once per Judge).
    private int[] refsOf = []; // By own atom below anchorCount: its Refs (Reaching).
    private int[] unpromoted = []; // By own atom below anchorCount: its Refs the class ClassEdges last formed does not promote (Promote).
    private int formedClass; // The class ClassEdges last formed, whose kinds its edges and meet law read (ClassKind, KindOf).
    private int classEdgeCount;

    // A class's judgment: its edges, then its chains; false when its arena is over the limit, so the stratum skips the body.
    private bool JudgeClass(int c)
    {
        ref readonly var known = ref this.classes[c];
        (this.classViews, this.condition, this.lastDirect) = (known.Views, known.Borrows, (-1, -1, -1, -1));
        if (!this.ClassEdges(c))
        {
            this.StorageLimit(this.meetWords);
            return false;
        }

        var atoms = this.slice.Atoms;
        for (var i = 0; i < this.classEdgeCount; i++)
        {
            var edge = this.classEdges[i];
            if (!this.chains.Joins(edge.Tail, this.ClassKind(edge.Tail, c), edge.Head, this.ClassKind(edge.Head, c), i))
            {
                this.Direct(edge);
            }
        }

        var judge = new ChainJudge(this, default, -1, back: false);
        if (this.chains.Chains(ref judge, atoms.Count))
        {
            return true;
        }

        this.StorageLimit(this.arenaWords);
        return false;
    }

    // A class's edges, in order (classEdges), after its promoted atoms (Promote), which its judge and queries read (KindOf): each active
    // row's, Longer -> Shorter and back for an equality, then each containment edge's (row -1), by MeetNode's rule (OriginChains.Relate);
    // then the meet law's (MirOrigins.Meets.cs). False when the law's words are over the limit (D20).
    private bool ClassEdges(int c)
    {
        ref readonly var known = ref this.classes[c];
        this.formedClass = c;
        this.Promote(c);
        this.classEdgeCount = 0;
        this.chains.Begin();
        var rows = this.slice.Rows;
        var bits = this.rowBits.AsSpan(c * this.rowWords, this.rowWords);
        for (var r = 0; r < rows.Count; r++)
        {
            if ((bits[r >> 6] & (1UL << r)) == 0)
            {
                continue;
            }

            var row = rows[r];
            var judge = new ChainJudge(this, row.Site, r, back: false);
            var longer = this.CaseRead(row.Longer, row.Site, known.Borrows);
            var shorter = this.CaseRead(row.Shorter, row.Site, known.Borrows);
            if (longer == shorter)
            {
                continue; // the case reads one Origin at both ends
            }

            this.chains.Relate(ref judge, longer, shorter);
            if (row.Equality)
            {
                judge = new(this, row.Site, r, back: true);
                this.chains.Relate(ref judge, shorter, longer);
            }
        }

        foreach (var edge in this.contained.AsSpan(known.Start, known.Count))
        {
            var judge = new ChainJudge(this, this.refs[edge.Ref].Site, -1, back: false);
            var site = this.refs[edge.Ref].Site;
            this.chains.Relate(ref judge, this.CaseRead(edge.Tail, site, known.Borrows), this.CaseRead(edge.Head, site, known.Borrows));
        }

        return this.MeetLaw(known.Borrows);
    }

    // SPEC 15.6.5, 8.15.2: an end that names a `let` region with a value per case is that value in the class; a place's region that a row keeps stays itself (NestedLimit).
    private int CaseRead(int end, SourceRef site, BorrowPattern borrows)
        => this.slice.Atoms[end].ByValue && !types.AsksPlace(this.slice.Atoms[end].Atom) ? types.ReadCase(this.key, end, borrows, site) : end;

    private void Related(in ClassEdge edge)
    {
        MirDataflow.Grow(ref this.classEdges, this.classEdgeCount + 1);
        this.classEdges[this.classEdgeCount++] = edge;
    }

    // Once per Judge, before its classes are judged: per Ref, the classes reaching it through a borrow layer (with a containment edge of
    // it; a class's edges are in Ref order, Classify), and per own atom, its Refs (Promote's start).
    private void Reaching()
    {
        MirDataflow.Grow(ref this.reaching, this.refCount);
        MirDataflow.Grow(ref this.refsOf, this.anchorCount);
        Array.Clear(this.reaching, 0, this.refCount);
        Array.Clear(this.refsOf, 0, this.anchorCount);
        for (var r = 0; r < this.refCount; r++)
        {
            this.refsOf[this.refs[r].Own]++;
        }

        for (var c = 0; c < this.classCount; c++)
        {
            var previous = -1;
            foreach (var edge in this.contained.AsSpan(this.classes[c].Start, this.classes[c].Count))
            {
                this.reaching[edge.Ref] += edge.Ref != previous ? 1 : 0;
                previous = edge.Ref;
            }
        }

        this.work += this.refCount + this.containedCount;
    }

    // Z19's rule (A), staged (SPEC 15.6.5: the Origin of a Borrow reached through a borrow has no bound of its own, an inferred region):
    // a class promotes a Ref it reaches through a borrow layer where another class of the body does not, the case deciding the layer
    // (MirSteps), a class whose views do not reach the Ref's statement counting as not reaching it; per own atom, the class's Refs it
    // does not promote. A Ref every class reaches keeps its atom's kind until PLAN's open issue for design (B) states the rule for every
    // class, which removes this condition.
    private void Promote(int c)
    {
        ref readonly var known = ref this.classes[c];
        MirDataflow.Grow(ref this.unpromoted, this.anchorCount);
        this.refsOf.AsSpan(0, this.anchorCount).CopyTo(this.unpromoted);
        var previous = -1;
        foreach (var edge in this.contained.AsSpan(known.Start, known.Count))
        {
            if (edge.Ref != previous && this.reaching[edge.Ref] < this.classCount)
            {
                this.unpromoted[edge.Head]--; // The Ref's own atom.
            }

            previous = edge.Ref;
        }

        this.work += this.anchorCount + known.Count;
    }

    // A node's kind in the class ClassEdges last formed, its class kind (ClassKind) with Promote's one move: a Ref's own Finite atom whose
    // every Ref the class promotes is Inferred. Only Finite moves, so a reader of Fixed alone reads ClassKind.
    private OriginAtomKind KindOf(int node)
    {
        var kind = this.ClassKind(node, this.formedClass);
        return kind is OriginAtomKind.Finite && node < this.anchorCount && this.anchors[node] >= 0 && this.unpromoted[node] == 0 ? OriginAtomKind.Inferred : kind;
    }

    // RS-6b (C4, rule 7): a node's kind in class `c`, the one read of an atom's kind in A5 (but OriginRowSet.InLayer, an E4 part, case-free);
    // KindOf adds Promote's move. An atom read by value has Binding's kind in the class's case (TyCtxt.ClassKind), any other its view's.
    private OriginAtomKind ClassKind(int node, int c) => this.ClassRead(node, c).Kind;

    // A node's kind and value in class `c` (TyCtxt.ClassKind) over its case set: its least case and the body's ValueBinders (Classify).
    private (OriginAtomKind Kind, BoundOrigin? Value) ClassRead(int node, int c)
    {
        System.Diagnostics.Debug.Assert((uint)c < (uint)this.classCount, "A class kind is read in a class of the judged body (RS-6b).");
        return types.ClassKind(this.key, node, this.classes[c].Borrows, this.valueBinders);
    }

    // An edge's part (DECISIONS R4-M101 E4, R4-M114): a row's by its index, a containment edge's by its atoms, the layer's when either is the
    // layer's (a Field initializer's Ref); Fixed atoms are shared.
    private bool InLayer(int tail, int head, int row) => row >= 0 ? row >= this.slice.LayerStart : this.slice.InLayer(tail) || this.slice.InLayer(head);

    // A meet's operand count and its operand's node, as the view holds it (TyCtxt.MeetOperand; OriginChains.Relate, MeetNode's rule), and
    // for a non-Fixed node with a value in the formed class (an enclosing body's region whose carried value is Dependent there, row 6) its
    // value's, by Binding's one read of a held Origin's operands (TyCtxt.HeldOperands, HeldOperand, interned by HeldAtom).
    private int MeetOperands(int node)
    {
        var atom = this.slice.Atoms[node].Atom;
        if (atom.Kind == OriginKind.Intersection)
        {
            return TyCtxt.HeldOperands(atom);
        }

        return this.ClassRead(node, this.formedClass) is (not OriginAtomKind.Fixed, { } value) ? TyCtxt.HeldOperands(value) : 0;
    }

    private int MeetOperand(int node, int index, SourceRef site)
        => this.slice.Atoms[node].Atom.Kind == OriginKind.Intersection ? types.MeetOperand(this.key, node, index, site)
            : types.HeldAtom(this.key, TyCtxt.HeldOperand(this.ClassRead(node, this.formedClass).Value!, index), site);

    // SPEC 15.6.5: a relation between two fixed Origins is Proven only when the premises derive it, one oracle test over the class's
    // case set; an Equality row failing in both directions is one problem with Equality set, the second direction failing right after the
    // first (2a0-D §6.3).
    private void Direct(in ClassEdge edge)
    {
        var (tail, head, _, row, _) = edge;
        var atoms = this.slice.Atoms;
        var oracle = this.Oracle(this.InLayer(tail, head, row));
        oracle.Close(atoms[head].Atom, this.condition, this.valueBinders);
        this.work += 2;
        if (this.Derives(oracle, tail))
        {
            return;
        }

        if (row >= 0 && this.lastDirect == (head, tail, row, this.pending.Count - 1))
        {
            var first = this.pending[^1];
            this.pending[^1] = first with { Reason = first.Reason with { Equality = true } };
            this.Fail(edge);
            this.lastDirect = (-1, -1, -1, -1);
            return;
        }

        // An Equality row's edge relates the row's ends themselves, each the other direction's shorter end (BU-28): one problem (2a0-D
        // §6.3), never its value's operands; any other failed tail as Unproven(oracle, ...) splits it (the Middle's C-350 C2 (a)).
        var equality = row >= 0 && this.slice.Rows[row].Equality;
        var unproven = equality ? this.Unproven(tail, edge) : this.Unproven(oracle, tail, edge);
        this.lastDirect = unproven
            ? (tail, head, row, this.pending.Count - 1)
            : (-1, -1, -1, -1);
    }

    // D20: whether the class's arena and the meet law's words are within the analyses' byte limit (JudgeClass records the limit).
    private bool Admits(long words)
    {
        this.arenaWords = words + this.meetWords;
        return MirDataflow.Within(this.arenaWords);
    }

    // SPEC 15.6.5 (2a0-D D17): the fixed sources reaching the tails of g's in-edges of one part, each tested once with that part's oracle
    // closed at g over the class's case set (the mask over the sources, computed for those that reach g); each edge reports the failing
    // sources its tail carries, Reason (source, g, false). Every tail is inner: an edge between Fixed ends was judged when formed.
    private void Unknown(int g, bool layer)
    {
        var failing = this.chains.Failing();
        var words = failing.Length;
        failing.Clear();
        foreach (var e in this.chains.InEdges(g))
        {
            if (this.InLayer(this.chains.Tail(e), g, this.classEdges[this.chains.Label(e)].Row) == layer)
            {
                MirDataflow.Union(failing, this.chains.Carried(e));
                this.work += words;
            }
        }

        if (failing.IndexOfAnyExcept(0UL) < 0)
        {
            return;
        }

        var atoms = this.slice.Atoms;
        var oracle = this.Oracle(layer);
        oracle.Close(atoms[g].Atom, this.condition, this.valueBinders);
        this.work += words + 1;
        for (var w = 0; w < words; w++)
        {
            for (var word = failing[w]; word != 0; word &= word - 1)
            {
                var bit = BitOperations.TrailingZeroCount(word);
                this.work++;
                if (this.Derives(oracle, this.chains.FixedNode((w << 6) + bit)))
                {
                    failing[w] &= ~(1UL << bit);
                }
            }
        }

        if (TyCtxt.PublishedPerCall(atoms[g].Atom, this.slice.Body) && failing.IndexOfAnyExcept(0UL) >= 0)
        {
            this.Sources(g, failing);
        }

        foreach (var e in this.chains.InEdges(g))
        {
            var edge = this.classEdges[this.chains.Label(e)];
            if (this.InLayer(this.chains.Tail(e), g, edge.Row) != layer)
            {
                continue;
            }

            var carried = this.chains.Carried(e);
            this.work += words;
            for (var w = 0; w < words; w++)
            {
                for (var word = carried[w] & failing[w]; word != 0; word &= word - 1)
                {
                    this.Unproven(oracle, this.chains.FixedNode((w << 6) + BitOperations.TrailingZeroCount(word)), edge);
                }
            }
        }
    }

    // SPEC 15.8.2 ("only the sources and the lower bounds are judged against it", "a relation that a Type .. only states bounds the region"), 15.3.6: keeps, of `failing`, what reaches
    // `g`, the Origin that the body's inferred result publishes per call, the fixed Origins that reach it by a chain without an own relation (OriginRow.Own). What an own relation asks of the
    // result's region, each call asks of its own result (Binding.FormResultPremises).
    private void Sources(int g, Span<ulong> failing)
    {
        this.leading.Clear();
        this.leads.Clear();
        this.leading.Add(g);
        for (var i = 0; i < this.leading.Count; i++)
        {
            foreach (var e in this.chains.InEdges(this.leading[i]))
            {
                this.work++;
                var (tail, row) = (this.chains.Tail(e), this.classEdges[this.chains.Label(e)].Row);
                if ((row < 0 || !this.slice.Rows[row].Own) && this.leads.Add(tail) && this.KindOf(tail) != OriginAtomKind.Fixed)
                {
                    this.leading.Add(tail);
                }
            }
        }

        for (var w = 0; w < failing.Length; w++)
        {
            for (var word = failing[w]; word != 0; word &= word - 1)
            {
                var bit = BitOperations.TrailingZeroCount(word);
                failing[w] &= this.leads.Contains(this.chains.FixedNode((w << 6) + bit)) ? ulong.MaxValue : ~(1UL << bit);
            }
        }
    }

    // An edge into a Fixed node with the finite sources reaching its tail: one problem per source, at the edge's site, with its facts.
    private void Refuted(int e, ReadOnlySpan<ulong> reached)
    {
        var atoms = this.slice.Atoms;
        var edge = this.classEdges[this.chains.Label(e)];
        var head = this.chains.Head(e);
        var requirement = DiagnosticRequirement.Ownership(OwnershipRequirement.UnprovenOrigin);
        for (var w = 0; w < reached.Length; w++)
        {
            for (var word = reached[w]; word != 0; word &= word - 1)
            {
                var source = this.chains.FiniteNode((w << 6) + BitOperations.TrailingZeroCount(word));
                if (this.NestedLimit(source, head, edge.Site))
                {
                    continue;
                }

                this.Fail(edge);
                var start = this.pendingFacts.Count;
                this.pendingFacts.Add(new(ProblemFactKind.Relation, edge.Site, edge.Row));
                if (source < this.anchorCount && this.anchors[source] >= 0)
                {
                    this.pendingFacts.Add(new(ProblemFactKind.Anchor, this.refs[this.anchors[source]].Site));
                }

                var reason = new MirReason(atoms[source].Atom, atoms[head].Atom, Equality: false);
                var count = this.pendingFacts.Count - start;
                this.pending.Add(new(DiagnosticCode.UnsatisfiedOriginRelation_Kd, requirement, edge.Site, reason, this.classViews, start, count));
            }
        }
    }

    // A fixed source the target's premises do not derive (oracle closed at the target), judged as the Origin it stands for at a longer end:
    // a region with a value in the class (TyCtxt.ClassKind: an enclosing body's local region the body carries, row 6, its SPEC 15.3.6 value
    // in the class's case; R7-O2 A1) as its value's operands, as MeetNode's rule splits a Fixed meet, each operand the oracle does
    // not derive judged the same way, so an operand that is itself a carried region reads as its value too, and every other one, a region
    // the body does not carry included, is its own problem or the nested-body limit (PLAN G492-a (ii); SPEC 15.4.4; at a shorter end, in
    // an identity and in a meet's operand edge the oracle's equality reads the value, DECISIONS R7-O2 A1); any other source itself. In
    // Unknown a source is an inner chain's fixed source, never an end of the in-edge's row, so an Equality row there splits it too (the
    // Middle's C-350 C2 (a): eqw is accepted like eqwp); only Direct's Equality row relates its ends themselves (Direct). The recursion
    // ends: one judgement visits each operand once per reading (splitNodes, Split's `inTurn`; the owner's O-426 (a)), so values that
    // share a region (a diamond of definitions) judge it once. False when no single problem stands for the source (a limit, or a split
    // region).
    private bool Unproven(Binding.UniversalRelations oracle, int source, in ClassEdge edge)
    {
        this.splitNodes.Clear();
        return this.Split(oracle, source, inTurn: false, edge);
    }

    // One failed source of a judgement (Unproven(oracle, ...)): with no value in the class (ClassRead), or one the oracle does not read it as
    // (SplitValue), or a place's region (NestedLimit), its own problem; else each operand of that value (TyCtxt.HeldOperand) the oracle does not
    // derive, judged once per judgement and reading through this step (PLAN G1667): in turn (`inTurn`: SPEC 15.6.5, carried in the cases that reach it) where `source` was read as a
    // carried region, and as `source` was reached where it is a call's region of this body (SplitValue).
    private bool Split(Binding.UniversalRelations oracle, int source, bool inTurn, in ClassEdge edge)
    {
        if (types.AsksPlace(this.slice.Atoms[source].Atom) || this.ClassRead(source, this.formedClass).Value is not { } read || oracle.SplitValue(this.slice.Atoms[source].Atom, read, ref inTurn) is not { } value)
        {
            return this.Unproven(source, edge);
        }

        var operands = TyCtxt.HeldOperands(value);
        this.work += operands;
        for (var i = 0; i < operands; i++)
        {
            var operand = types.HeldAtom(this.key, TyCtxt.HeldOperand(value, i), edge.Site);
            if (this.splitNodes.Add((operand, inTurn)) && !this.Derives(oracle, operand, inTurn))
            {
                _ = this.Split(oracle, operand, inTurn, edge);
            }
        }

        return false;
    }

    // A fixed source the target's premises do not derive, at the last edge's site with its row (SPEC 15.6.5, 23.1.2; 2a0-D D18); false
    // when it is the nested-body limit instead.
    private bool Unproven(int source, in ClassEdge edge)
    {
        if (this.NestedLimit(source, edge.Head, edge.Site))
        {
            return false;
        }

        this.Fail(edge);
        var atoms = this.slice.Atoms;
        var start = this.pendingFacts.Count;
        this.pendingFacts.Add(new(ProblemFactKind.Relation, edge.Site, edge.Row));
        var reason = new MirReason(atoms[source].Atom, atoms[edge.Head].Atom, Equality: false);
        var requirement = DiagnosticRequirement.Ownership(OwnershipRequirement.UnprovenOrigin);
        this.pending.Add(new(DiagnosticCode.UnprovenOriginRelation_Kd, requirement, edge.Site, reason, this.classViews, start, 1));
        return true;
    }

    // SPEC 15.6.5: the relation with a record, Refuted or Unknown, in the judged class's views (MirProgram.Failed): a row's by the ends that the row has,
    // the other way round in the second direction of an equality; of a containment edge the two atoms. A meet outlives what each of its operands does
    // (15.3.6), so at the longer end it is the operand that fails.
    private void Fail(in ClassEdge edge)
    {
        var (longer, shorter) = edge.Row < 0 ? (edge.Tail, edge.Head) : (this.slice.Rows[edge.Row].Longer, this.slice.Rows[edge.Row].Shorter);
        (longer, shorter) = edge.Back ? (shorter, longer) : (longer, shorter);
        longer = this.slice.Atoms[longer].Atom.Kind == OriginKind.Intersection ? edge.Tail : longer;
        CollectionsMarshal.GetValueRefOrAddDefault(this.failed, (longer, shorter), out _) |= this.classViews;
    }

    // The nested-body limit (U3-design twelfth amendment, N4): a failing chain with an end the view marks an enclosing body's region whose
    // value only that body decides, or a handed-on Closure's Origin that no call solved (EnclosingUnread), is the located limit at the chain's site, never a Language record. So is one with an end
    // that is, or has in the class the value, a `let` region standing there without its reading (Binding.StandsUnread; SPEC 15.3.6), and one from a
    // place's region, which that relation asks one more bound (Binding.AsksPlace), or from a quantified Origin that a call took as a bound (Binding.BoundByQuantified).
    // One with an end that is a failed call's region has the call's record alone (Binding.RestsOnCall; SPEC 23.1.2).
    private bool NestedLimit(int source, int target, SourceRef site)
    {
        var from = this.slice.Atoms[source].Atom;
        if (types.RestsOnCall(from) || types.RestsOnCall(this.slice.Atoms[target].Atom))
        {
            return true;
        }

        if (!types.AsksPlace(from) && !types.BoundByQuantified(from, this.slice.Body) && !this.Unread(source) && !this.Unread(target))
        {
            return false;
        }

        this.Limit(site);
        return true;
    }

    private bool Unread(int node) => this.slice.Atoms[node] is var entry &&
        (entry.EnclosingUnread || types.StandsUnread(this.ClassRead(node, this.formedClass).Value ?? entry.Atom, this.classes[this.formedClass].Borrows));

    // Whether the oracle derives a fixed source.
    private bool Derives(Binding.UniversalRelations oracle, int node, bool inTurn = false) => oracle.Outlives(this.slice.Atoms[node].Atom, inTurn);

    // A5's one writer of its location-only row (MirOrigins' Outputs: Unsupported_Kd, Ownership.Unsupported): the located limit at `site`,
    // never a Language record.
    private void Limit(SourceRef site)
    {
        var requirement = DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported);
        this.pending.Add(new(DiagnosticCode.Unsupported_Kd, requirement, site, default, this.classViews, this.pendingFacts.Count, 0));
    }

    // D20 (R4-M15a): a class's arena over the analyses' byte limit is OwnershipStorageLimit_Kd once at the body in every view, with its
    // arguments (Record), and the stratum skips the body, its other Origin problems dropped.
    private void StorageLimit(long words)
    {
        this.pending.Clear();
        this.pendingFacts.Clear();
        this.limitWords = words;
    }

    // A5's judge of a class's graph (OriginChains): the view's atoms as nodes, of the class's kinds (KindOf), a relation's edges into
    // classEdges at its site and row, and the class's verdicts.
    private readonly struct ChainJudge(MirOrigins owner, SourceRef site, int row, bool back) : TyCtxt.IOriginChainRelation, TyCtxt.IOriginChainJudge
    {
        public OriginAtomKind Kind(int node) => owner.KindOf(node);

        public int Operands(int node) => owner.MeetOperands(node);

        public int Operand(int node, int index) => owner.MeetOperand(node, index, site);

        public void Related(int tail, int head) => owner.Related(new(tail, head, site, row, back));

        public bool Admits(long words) => owner.Admits(words);

        public void Refuted(int edge, ReadOnlySpan<ulong> sources) => owner.Refuted(edge, sources);

        public void Unknown(int target)
        {
            owner.Unknown(target, layer: false);
            owner.Unknown(target, layer: true);
        }
    }
}
