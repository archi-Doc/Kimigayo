// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns A5's Origin stratum (SPEC 15.6.1, 15.6.3, 15.6.5; 2a0-D §6, D13-D20; DECISIONS R4-M94, R4-M113, R4-M114, R4-M118), per body and per
// class of its views: the graph of the body's rows (the C1-F4 view) with its Refs' containment edges and the meet law's edges (SPEC
// 15.3.6: a non-Fixed meet at a shorter end outlives the canonical meet of each choice of one bound per operand, at its in-edge's site
// and row, at the cost of its operands' walks plus its choices, in Work and the arena; MirOrigins.Meets.cs, BU-104), the Refuted and
// Unknown chains through it and the relations between two fixed Origins (MirOrigins.Chains.cs), and the located limit at a failing chain
// with an enclosing body's call region (the nested-body limit); and, for the Loan stratum's rule W, each Ref's causes and whether a
// receiving Type's Origins are Fixed, an Inferred one where every class of the run's views makes it equal to a Fixed one
// (MirOrigins.Causes.cs, R4-M132; PLAN G824).
// - Inputs: a validated body and the views A1 and A2 completed (MirDropTable.ViewsOf); MirCases (a view's borrow binders and case Types);
//   MirSteps (a Ref's classed steps); the C1-F4 view (TyCtxt.OriginRows, OriginAtom, MeetAtom, ReadMeet, MeetOperand, the operands of a
//   held Origin, a value in a class, HeldOperands and HeldOperand, interned by HeldAtom, an atom's part,
//   whether it is an enclosing body's call region, and an atom's kind and value in a class, TyCtxt.ClassKind, for an atom read by value:
//   Binding's Table.At over the class's case set, BU-127, the owner's O-422 (a), RS-6b rule 7; the binders those values and
//   the body's premises depend on, TyCtxt.ValueBinders, RS-6b rule 1), keyed by MirDefKey.Body, its
//   fixed-fixed oracles (TyCtxt.UniversalRelations: the body's, and its layer's for the layer's part; a layer body's is its layer's,
//   DECISIONS R7-M115); the view throws at a broken contract (DECISIONS BU-102); after Judge,
//   its queries (Outlives, Fixed) re-form a class's edges from these (IndexClass).
// - Outputs, which Record adds with each class's views at the body's turn, before its Loan stratum (R4-M132): UnsatisfiedOriginRelation_Kd
//   (Ownership.UnprovenOrigin) at a chain's last edge's site (a row's Site, or the Ref's statement for a containment edge), with Reason
//   (finite source, fixed end, false) of the view's
//   canonical atoms and the facts Relation (the edge's row, -1 for a containment edge) and Anchor (the first Ref whose Origin is the
//   source); UnprovenOriginRelation_Kd (Ownership.UnprovenOrigin) where the oracle does not derive a chain or edge between fixed Origins,
//   at its last edge's site with Reason (fixed source, fixed target, false), or (Longer, Shorter, true) for an Equality row failing both
//   ways, and the fact Relation, where a failed fixed source with a value in the class (TyCtxt.ClassKind; off Direct's Equality row) is
//   recorded as each failing operand of that value (UniversalRelations.SplitValue, TyCtxt.HeldOperand), each read once per judgement, or
//   as itself where the class's case set has none (the nested-body limit reached through such an operand too; PLAN G492-a (ii), G1667);
//   Unsupported_Kd (Ownership.Unsupported) in place of either record above at a failing chain with an end the view marks an enclosing
//   body's call region (the nested-body limit) or that stands in the class for want of a published reading (TyCtxt.StandsUnread, SPEC
//   15.3.6), while a Dependent node, an end a Binding failure left Unbound, an unclassified Closure's
//   pending atom (R4-M126 §2.5 (c)), an atom no row classes in an incomplete compilation (BU-102's placeholder) or an enclosing body's
//   region with such a value, is never a source or a
//   judged target, so only a chain through it is judged, between its ends (SPEC 23.1.2, R4-M118); OwnershipStorageLimit_Kd once at a
//   body whose arena MirDataflow.Within refuses, through MirDataflow.StorageLimit with its arguments (G213), which the stratum then
//   skips (D20). Of a nested body Publish gives the relations with one of the first two records to the bodies that name it (MirProgram.Failed).
// - Invariants: no liveness, CFG order, Loan set or syntax is read; every Origin comes through the view, a row's ends by index and a Ref's
//   or a dereferenced layer's through OriginAtom at the Ref's site, a meet's operands as the view holds them (MeetOperand) and a value's
//   by Binding's read of a held Origin (HeldOperand); a chain's
//   verdict does not depend on reachability; views whose active rows, containment edges and borrows on the body's ValueBinders are equal
//   form one class with the case set (B, F): the cases above B, the borrow binders all its views share, that agree with B on
//   F = ValueBinders, as every view does (SPEC 15.6.5; RS-6b rules 1 and 2). A class reads its values over (B, F) (TyCtxt.ClassKind), and
//   its oracle Closes follow the value edges read over, and stamped with, the class's own case set (B, F) (no edge is followed outside its
//   set, rule 4), the premises in its cases and the absence of entries outside them (RS-6b c2a, M's rs-6b ruling 24), where it is the
//   first class at its B in the oracle's Open or, for a region equated later, the class that equated it (Binding's walk is keyed by B: a
//   later class at that B follows only the stamps it lies within, which can lose a V, never accept an I); a cover of the binders the
//   values and premises depend on splits views that read the same ones,
//   and each class stays exact, but for the one exception that a
//   split class can gain a premise, so a record moves only toward SPEC; a Ref's own Finite atom is Inferred in a class, for its judgment and queries,
//   exactly when each Ref whose own atom it is has a containment edge in the class and lacks one in some class of the body (a class whose
//   views do not reach the Ref's statement has none), SPEC 15.6.5's Borrow reached through a borrow where the case decides the layer
//   (Z19's rule (A), staged until PLAN's open issue for design (B)); an edge of the layer's part is judged with the layer's oracle
//   (R4-M101 E4); a Ref inside an Inlined scope adds no containment (a default's rows are its template's, R4-M101 (b)); storage is pooled,
//   so a warm run allocates nothing.
// - Must not: judge a relation Binding judged directly (it forms no row, D1); decode a slot or read a binder or forming body (only the view
//   does); port the preserves-results skip or the top-like Anchor (PD9); or drop a problem (MirReport's).

using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

/// <summary>A5's Origin stratum (2a0-D §6): <see cref="Judge"/> judges a body's classes of views, <see cref="Record"/> adds their problems.</summary>
/// <param name="types">The Type context, whose C1-F4 view gives the rows and the atoms.</param>
/// <param name="cases">The Semantics case views.</param>
internal sealed partial class MirOrigins(TyCtxt types, MirCases cases)
{
    private readonly MirSteps steps = new(cases);
    private readonly List<Pending> pending = []; // The problems Judge found, in order, with their class's views.
    private readonly List<ProblemFact> pendingFacts = [];
    private readonly Dictionary<(int Longer, int Shorter), ulong> failed = []; // The relations Judge refused, by view (Fail).
    private readonly MirReach reach = new(); // In a body with a case branch, the blocks the view being classified reaches.
    private BorrowPattern[] viewBorrows = []; // Per view: its borrow binders (Classify).
    private MirStep[] walk = [];
    private Ref[] refs = []; // The body's Refs with an Origin outside every Inlined scope, in body order.
    private int[] blockOf = []; // In a body with a case branch, each statement's block.
    private int[] anchors = []; // Per table index below anchorCount: the first of those Refs whose Origin it is, or -1.
    private ulong[] rowBits = []; // Per class: its active rows, rowWords words each.
    private Edge[] contained = []; // Per class: its containment edges, from the class's start.
    private Class[] classes = [];
    private int refCount;
    // One past the largest of the Refs' own table indices, the same in every pass (the table grows as A5 reads atoms, so its size is not);
    // a larger index (a layer's or meet operand's Origin) has none.
    private int anchorCount;
    private int classCount;
    private int containedCount;
    private int rowWords;
    private long work; // The stratum's own work; the chains' is TyCtxt.OriginChains.Work.
    private long limitWords; // The arena over the byte limit that ended the judgment (D20), or 0.
    private ulong allViews;
    private BorrowPattern valueBinders; // The body's ValueBinders: the class key beside rows and edges, and every class's F (Classify).
    private Binding.UniversalRelations? ownOracle; // The body's oracle and its layer's, opened on first use and disposed after Judge.
    private Binding.UniversalRelations? layerOracle;
    private bool layerFirst; // Whether the layer's oracle was opened first; premise environments are returned in reverse order.
    private MirBody body = null!;
    private ExecutableBody key;
    private Binding.OriginRowSet slice = null!;

    /// <summary>Gets the work of the last <see cref="Judge"/> (2a0-D §6.4): node visits, edge steps, bitset and mask words, and the
    /// oracle's Close and Outlives calls, summed over its classes; and, of the queries on its body since (Outlives, Fixed), the rows, edges
    /// and nodes of the classes they re-form and index and their walks' node visits and edge steps.</summary>
    internal long Work => this.work + this.chains.Work;

    /// <summary>Gets the classes of views the last <see cref="Judge"/> formed (V16's 64-view body).</summary>
    internal int Classes => this.classCount;

    /// <summary>Gets the containment edges the last <see cref="Judge"/> formed, over its classes (V16's "F4 containment").</summary>
    internal int ContainmentEdges => this.containedCount;

    /// <summary>Judges a body over the views A1 and A2 completed (step 4, before MirBorrows): forms its classes of views and finds each
    /// class's problems (R4-M132), which <see cref="Record"/> adds.</summary>
    /// <param name="body">The validated body.</param>
    /// <param name="views">The number of views judged, from view 0 (MirDropTable.ViewsOf).</param>
    internal void Judge(MirBody body, long views)
    {
        (this.body, this.classCount, this.containedCount, this.work, this.refCount, this.causeCount, this.limitWords) = (body, 0, 0, 0, 0, 0, 0);
        this.chains.Work = 0;
        (this.edgesClass, this.pinnedClasses, this.pinnedNodes) = (-1, 0, 0);
        this.pending.Clear();
        this.pendingFacts.Clear();
        this.failed.Clear();
        if (views == 0)
        {
            return;
        }

        try
        {
            this.FormClasses(views);
            for (var c = 0; c < this.classCount; c++)
            {
                if (!this.JudgeClass(c))
                {
                    break; // D20: the stratum skips a body over the limit.
                }
            }
        }
        finally
        {
            var (first, second) = this.layerFirst ? (this.layerOracle, this.ownOracle) : (this.ownOracle, this.layerOracle);
            second?.Dispose();
            first?.Dispose();
            (this.ownOracle, this.layerOracle, this.layerFirst) = (null, null, false);
        }
    }

    /// <summary>Publishes the relations that <see cref="Judge"/> refused in a nested body (<see cref="MirProgram.Failed"/>), before any Loan is asked.</summary>
    /// <param name="program">The program.</param>
    internal void Publish(MirProgram program)
    {
        if (this.failed.Count > 0)
        {
            program.Failed.Add(this.body.Ordinal, new(this.failed));
        }
    }

    /// <summary>Adds the problems <see cref="Judge"/> found to the program's with their facts, at the body's turn, before its Loan stratum
    /// (R4-M132): the records stand in the order of the bodies, not of their judgments.</summary>
    /// <param name="report">The program's problems.</param>
    internal void Record(MirReport report)
    {
        if (this.limitWords > 0)
        {
            MirDataflow.StorageLimit(report, this.body, this.allViews, MirStorageTable.Origins, this.limitWords);
        }

        this.recorded.Clear();
        var facts = CollectionsMarshal.AsSpan(this.pendingFacts);
        foreach (var found in CollectionsMarshal.AsSpan(this.pending))
        {
            var problem = new MirProblem(found.Code, found.Requirement, found.Subject, this.body.Ordinal, found.Views, found.Reason);
            this.recorded.Add(report.Add(problem, facts.Slice(found.FactStart, found.FactCount)));
        }

        this.IndexCauses();
    }

    // Forms the classes of the body's views. A body with more than one opens its oracle here, whose premises are half of the class key
    // (ValueBinders); Judge's end disposes it.
    private void FormClasses(long views)
    {
        var body = this.body;
        (this.key, this.allViews) = (body.Key.Body, MirCases.Every(body));
        this.slice = types.OriginRows(this.key);
        this.valueBinders = types.ValueBinders(this.key, this.allViews > 1 ? this.Oracle(layer: false) : null);
        this.CollectRefs();
        this.rowWords = (this.slice.Rows.Count + 63) >> 6;
        if (body.CaseSwitches > 0)
        {
            MirDataflow.Grow(ref this.blockOf, body.Statements.Length);
            for (var b = 0; b < body.Blocks.Length; b++)
            {
                this.blockOf.AsSpan(body.Blocks[b].Start, body.Blocks[b].Count).Fill(b);
            }
        }

        MirDataflow.Grow(ref this.viewBorrows, (int)views);
        for (var view = 0L; view < views; view++)
        {
            cases.Select(body, view);
            if (body.CaseSwitches > 0)
            {
                this.reach.Clear(body.Blocks.Length);
                this.reach.Walk(body, 0, checks: true, cases);
            }

            this.Classify(view, cases.Borrows());
        }

        this.Reaching();
    }

    // A part's fixed-fixed oracle (2a0-D §4, D8): the body's, or the layer's for the layer's part (the Type's public premises, SPEC 6.3.3;
    // R4-M101 E4, R4-M110 Q1 (a)), opened on first use.
    private Binding.UniversalRelations Oracle(bool layer)
    {
        if (!layer)
        {
            return this.ownOracle ??= types.UniversalRelations(this.key);
        }

        if (this.layerOracle is null)
        {
            (this.layerOracle, this.layerFirst) = (types.UniversalRelations(this.slice.Layer), this.ownOracle is null);
        }

        return this.layerOracle;
    }

    // The body's Refs that issue a borrow with an Origin (SPEC 15.6.3): a non-raw Ref outside every Inlined scope, its own Origin its
    // Type's outer Origin classed at its statement; and per table index the first of them in body order whose Origin it is (the Anchor).
    private void CollectRefs()
    {
        (this.refCount, this.anchorCount) = (0, 0);
        var statements = this.body.Statements;
        for (var s = 0; s < statements.Length; s++)
        {
            ref readonly var statement = ref statements[s];
            if (statement is not { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Ref, Type.Origin: { } origin } rvalue } ||
                (MirRefKind)rvalue.Op == MirRefKind.Raw || this.body.Inlining(statement.Source.Scope) >= 0)
            {
                continue;
            }

            var site = this.body.Subject(statement.Source);
            MirDataflow.Grow(ref this.refs, this.refCount + 1);
            this.refs[this.refCount] = new(s, types.OriginAtom(this.key, origin, site), site);
            this.anchorCount = Math.Max(this.anchorCount, this.refs[this.refCount++].Own + 1);
        }

        var count = this.anchorCount;
        MirDataflow.Grow(ref this.anchors, count);
        Array.Fill(this.anchors, -1, 0, count);
        for (var r = this.refCount - 1; r >= 0; r--)
        {
            this.anchors[this.refs[r].Own] = r;
        }
    }

    // A view's class (2a0-D §6.2): its active rows (a row's case mask within the view's borrow binders), its Refs' containment edges and its
    // borrows on the body's ValueBinders (RS-6b rule 1); a view equal to an earlier one joins that class, whose condition keeps the borrow
    // binders every view of it has (SPEC 15.6.5), so it agrees with each of them on ValueBinders (the class's F), the binders the values and
    // the premises its view reads depend on. A premise that needs a borrow loses nothing there, since the view without the borrow proves the
    // row too; one that needs a binder to be no borrow is followed only where every view of the class has that case (M's o757 ruling 47).
    private void Classify(long view, BorrowPattern borrows)
    {
        this.viewBorrows[view] = borrows;
        var words = this.rowWords;
        MirDataflow.Grow(ref this.rowBits, (this.classCount + 1) * words);
        MirDataflow.Grow(ref this.classes, this.classCount + 1);
        var bits = this.rowBits.AsSpan(this.classCount * words, words);
        bits.Clear();
        var rows = this.slice.Rows;
        for (var r = 0; r < rows.Count; r++)
        {
            if (rows[r].Condition.PresentIn(borrows) && (rows[r].FixedBinders & borrows).IsNone)
            {
                bits[r >> 6] |= 1UL << r;
            }
        }

        var start = this.containedCount;
        for (var r = 0; r < this.refCount; r++)
        {
            // A Ref on a case branch's side the view does not take is in no instance of the view: the view's class has no edge of it.
            if (this.body.CaseSwitches == 0 || this.reach[this.blockOf[this.refs[r].Statement]])
            {
                this.Contain(r);
            }
        }

        var edges = this.contained.AsSpan(start, this.containedCount - start);
        var valued = borrows & this.valueBinders;
        for (var c = 0; c < this.classCount; c++)
        {
            ref var known = ref this.classes[c];
            if ((known.Borrows & this.valueBinders) == valued && this.rowBits.AsSpan(c * words, words).SequenceEqual(bits) &&
                this.contained.AsSpan(known.Start, known.Count).SequenceEqual(edges))
            {
                (known.Views, known.Borrows) = (known.Views | (1UL << (int)view), known.Borrows & borrows);
                this.containedCount = start;
                return;
            }
        }

        this.classes[this.classCount++] = new(1UL << (int)view, borrows, start, edges.Length);
    }

    // A Ref's containment edges under the view (SPEC 15.6.3; 2a0-D D14): from its last step outward, a uniq layer's Origin outlives the
    // Ref's and the walk continues, a shared one's too and the walk stops (a Slice's Index is a shared one, E6), an own or inline step adds
    // no edge, and a raw Deref stops. MirSteps gives a pair layer its case's step (none in the owner case) and a PreparedInput Deref Inline.
    private void Contain(int r)
    {
        ref readonly var found = ref this.refs[r];
        var place = this.body.Statements[found.Statement].Rvalue.Place;
        var count = this.steps.Walk(place, reborrow: false, ref this.walk);
        for (var i = count - 1; i >= 0; i--)
        {
            var step = this.walk[i];
            if (step.Class == MirStepClass.Raw)
            {
                return;
            }

            if (step.Class is not (MirStepClass.Uniq or MirStepClass.Shared))
            {
                continue;
            }

            if (cases.TypeOf(place with { Projection = step.Prefix }).Origin is { } layer)
            {
                MirDataflow.Grow(ref this.contained, this.containedCount + 1);
                this.contained[this.containedCount++] = new(types.OriginAtom(this.key, layer, found.Site), found.Own, r);
            }

            if (step.Class == MirStepClass.Shared)
            {
                return;
            }
        }
    }

    // A problem Judge found: its code, requirement, subject, Reason, its class's views and its facts.
    private readonly record struct Pending(
        DiagnosticCode Code,
        DiagnosticRequirement Requirement,
        SourceRef Subject,
        MirReason Reason,
        ulong Views,
        int FactStart,
        int FactCount);

    // A Ref that issues a borrow: its statement, its own Origin's table index and its site.
    private readonly record struct Ref(int Statement, int Own, SourceRef Site);

    // A containment edge: the layer's Origin outlives the Ref's (both table indices), at Ref.
    private readonly record struct Edge(int Tail, int Head, int Ref);

    // An edge of a class's graph (ClassEdges): its ends, site and row (-1: a containment edge), and whether it is an equality's second direction.
    private readonly record struct ClassEdge(int Tail, int Head, SourceRef Site, int Row, bool Back);

    // A class of views: their bits, the borrow binders they all share and its containment edges in `contained`.
    private record struct Class(ulong Views, BorrowPattern Borrows, int Start, int Count);
}
