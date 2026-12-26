// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

/// <summary>The rule that introduced a premise edge or reached a node (PLAN G74 catalog, proposal §3.3).</summary>
internal enum OriginPremiseRule : byte
{
    /// <summary>I1: the target itself.</summary>
    Target,

    /// <summary>I2: `static` outlives every target (a solver rule of SPEC 15.3.6), and so does the fixed Origin that a Closure's inferred result
    /// publishes, whose body holds at `static` (SPEC 15.8.2; Binding.FixedByResult).</summary>
    Top,

    /// <summary>I3: a raw-borrow anchor in its own body outlives every target, an exclusive borrow's every one not at `static`
    /// (<see cref="OriginPremiseClosure.TopOutlives"/>); in another body an anchor is a fixed Origin with no premise (Node). No solver rule
    /// of SPEC 15.3.6 gives it: the anchor's Origin is an inferred region (15.6.5, 5.2.2), above the Origins of its body only as a relation
    /// of that body, which a fit or a local's clause records as its row (DECISIONS R7-M312, R7-M318). So no proof rests on it: every
    /// request of a body excludes it (Binding.EntailsOrigin, Binding.OrderedInBody; PLAN G2377, G2477). A5's oracle and retention's closures
    /// read it.</summary>
    Anchor,

    /// <summary>I4: an operand outlives its meet.</summary>
    MeetOperand,

    /// <summary>I4: a meet outlives a target when every operand does.</summary>
    MeetCompletion,

    /// <summary>R1: a relation of an enclosing declaration's established contract (`==` adds both directions, I5).</summary>
    Declaration,

    /// <summary>R2: input well-formedness: a Type's own relations and its stored Origins outliving an outer borrow.</summary>
    Input,

    /// <summary>R3: result well-formedness of the enclosing named function: its Types' own relations and its stored Origins outliving an outer borrow.</summary>
    Result,

    /// <summary>R4: associated formation and requirement relations, and SPEC 15.2.3's two implications of an unresolved projection: what a
    /// Contract reference stores outlives its subject's owned atom (Binding.AddConstraintPremises), and a projection's atom outlives what its
    /// subject stores and its Origin arguments (Binding.AddProjectionPremises).</summary>
    Associated,

    /// <summary>SPEC 8.5.4, 15.6.1 (PLAN G2498, G2485): the domain of an associated Type that a written Type applies among a nested signature's
    /// inputs, counted as outside it: a signature's (Binding.StateDomains) or a container's Field's, published in its formation. A body assumes
    /// it and every reader of a retention follows it as it follows Associated, but it ties nothing (Binding.TieLeavesOut) and lends nothing to
    /// SPEC 15.5's lender (Binding.LendingLeavesOut, PLAN G2490): those two read a domain only where a Type that applies it outside every
    /// nested signature gives it (R2, R3), as before the domain was a relation. Every walk enters a domain under it (Binding.PremiseRule).</summary>
    Domain,

    /// <summary>R5: the stored Origins of a borrowed complete local Place outlive that Place, in the body that declares the local; in a
    /// comparison also the recorded bounds of a region of the body (J1) and what the comparison owes on a region of a call
    /// (Binding.AddComparisonPlaces); where a candidate orders its ends, the body's relations that order a raw Borrow's region
    /// (Binding.AddBodyRelations; PLAN G2477).</summary>
    LocalPlace,

    /// <summary>SPEC 15.4.3, 8.1.1: an input's unnamed pair Origin is `static` in each case where its binder, the edge's condition, is no
    /// borrow (Binding.AddOwnerCase): only a closure whose every case fixes it so follows it (a part of Entails, A5's class, AtStatic's).</summary>
    OwnerCase,

    /// <summary>R6: a Type identity's Origin image (SPEC 8.2.3, 15.2.3; Binding.IdentityPremises): every judgment follows it but identity's
    /// own Origin judgment (Binding.OriginOutlivesAt), which excludes it.</summary>
    Identity,

    /// <summary>SPEC 15.3.6, 15.6.5: a local region equals its value in a body's oracle that reads it so, its own or one carrying it
    /// (Binding.UniversalRelations; R7-O2 A1).</summary>
    Value,

    /// <summary>SPEC 15.6.4 (PLAN G2301): the relations of a callable that a contract hands its body (Binding.AddErasedSignature: its erased
    /// relations, its joined fixed Origins and its edges to a carrier's reached storage), which an erased callee's own relations, R2's
    /// `Input`, are not: a retention computation's Own closure leaves them out, its Whole closure follows them.</summary>
    Handed,

    /// <summary>SPEC 15.6.1, 8.6.1 (PLAN G2242): the Origin conditions of the conformances that the Types a definition assumes use as evidence: a
    /// function signature's, its own struct's or enum's formation's, a conformance's where it is verified (Binding.GivenEvidence). It ties
    /// and lends nothing, as Domain, and it discharges no remaining condition of a conformance path, since the declaration that assumes it
    /// publishes it for conformance evidence (15.6.1, "Conditions of a conformance path"; Binding.Remains).</summary>
    Evidence,

    /// <summary>SPEC 15.6, 15.2.3 (PLAN G3403): no premise, but a way of Loans alone: one at a slot of a Type goes to the part that the Type stores
    /// there, which says nothing of who outlives whom. A contract's graph alone has such edges (Binding.FormContract), among its rows
    /// (<see cref="ContractFlow.Rows"/>) and in no proof of it (<see cref="ContractFlow.Proven"/>, Binding.NotOfTypes).</summary>
    Way,
}

/// <summary>A set of premise rules: those a request may not rest on, as an edge or as a top seed (OriginPremiseClosure.Close's `excluded`;
/// DECISIONS R7-M413). The empty set excludes none; a body's request excludes Anchor, Type identity's Origin attribute Identity too, a definition's
/// set-aside Result (WellFormedPremises.DefinitionProves), retention's untie test Associated, under which a reading of a contract also
/// enters the Types its where clause names, the Origins that a Type identity makes equal and what the scope that wrote an instance's abstract
/// parts states of them (Binding.TieLeavesOut, AddWherePremises, AddFormPremises, AddInstancePremises), Domain and Evidence, which
/// SPEC 15.5's fact leaves out too (Binding.LendingLeavesOut); Binding.Remains Evidence; what a contract's declarations prove Way.</summary>
/// <param name="Bits">One bit for each rule, at the rule's value.</param>
internal readonly record struct OriginPremiseRules(uint Bits)
{
    /// <summary>The set of one rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The set.</returns>
    internal static OriginPremiseRules Of(OriginPremiseRule rule) => new(1u << (int)rule);

    /// <summary>This set and one more rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The set.</returns>
    internal OriginPremiseRules With(OriginPremiseRule rule) => new(this.Bits | (1u << (int)rule));

    /// <summary>Whether the set holds a rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>Whether it does.</returns>
    internal bool Contains(OriginPremiseRule rule) => (this.Bits & (1u << (int)rule)) != 0;
}

/// <summary>The answer of a request over the premise graph (OriginPremiseClosure.Entails), in the order a conjunction takes the least of and a
/// disjunction the greatest.</summary>
internal enum OriginEntailment : byte
{
    /// <summary>Some required case's edges do not prove the relation.</summary>
    Unproven,

    /// <summary>The closure over every case does not prove it, and its cases are more than PairBinder.CaseBound, or a premise of a binder without a
    /// number (PairBinder.Bit All) would (SPEC 8.15.2, 23.1.1): a limit, never a failure of the relation (Binding.LimitRelation).</summary>
    Undecided,

    /// <summary>Each required case's edges prove it.</summary>
    Proven,
}

/// <summary>
/// SPEC 15.3.6: a finite premise graph over Origin expressions and its single-target closure (PLAN G74, proposal §3.5). Nodes are interned
/// expressions, or unnamed nodes a caller adds for Origins no expression names (the Origins an abstract Type hides, for call retention); an
/// edge `A >= B` is stored in B's incoming list, and every meet keeps its operands. `Outlivers(S)` seeds S and the top-like nodes, follows
/// incoming edges, adds the operands of a reached meet, and adds a meet once all of its operands are reached. Each node is inserted once,
/// each edge activated once and each operand incidence decremented once per closure, so a closure is linear in nodes, edges and meet
/// incidences. Storage is reused across environments and allocates nothing when warm. An edge holds on a set of Semantics cases (SPEC 15.6.5;
/// <see cref="RegionCases"/>): a premise of the catalog on the cases its Condition's binders borrow, an OwnerCase
/// edge on those where its binder is no borrow, an Identity edge on those of one pattern of its slots' binders; a closure stands for a case
/// set too, and follows only the edges whose case set contains its own (<see cref="RegionCases.Within"/>, the one test), and none of the rules the request excludes
/// (OriginPremiseRules; the empty set excludes none). A request over several cases is proven where each case's edges prove it (SPEC 8.15.2,
/// 15.6.1; M's o757 ruling 47): <see cref="Entails"/> is the one owner of that question, and <see cref="Close"/> answers one case set by the
/// edges that hold in all of it. It owns one further question, whether an Origin is at `static` (<see cref="AtStatic"/>; SPEC 5.2.2, 15.2.3,
/// 15.6.5), which bars an exclusive raw borrow's anchor and which no reader answers by itself.
/// </summary>
internal sealed class OriginPremiseClosure
{
    private readonly Dictionary<BoundOrigin, int> index = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> again = new(); // Close's nodes to expand once more: reached past a fixed node, then by a chain through none.
    private BoundOrigin?[] nodes = new BoundOrigin?[32];
    private int[] firstIncoming = new int[32];
    private int[] firstMeet = new int[32];
    private int[] operandCount = new int[32];
    private int[] operandStart = new int[32];
    private int[] operandNodes = new int[64];
    private int[] reachedStamp = new int[32];
    private int[] unmetStamp = new int[32];
    private int[] unmet = new int[32];
    private int[] reachedBy = new int[32];
    private int[] reachedFrom = new int[32];
    private int[] queue = new int[32];
    private bool[] beyond = new bool[32]; // Whether the last closure reached the node by chains through a fixed node alone (Bar).
    private bool[] places = new bool[32];
    private int[] edgeLonger = new int[64];
    private int[] edgeNext = new int[64];
    private int[] edgeShorter = new int[64];
    private int[] firstOutgoing = []; // CasesBetween's own: each node's edges as the longer end, linked by edgeAfter.
    private int[] edgeAfter = [];
    private OriginPremiseRule[] edgeRule = new OriginPremiseRule[64];
    private RegionCases[] edgeCases = new RegionCases[64];
    private int[] meetLink = new int[64];
    private int[] meetNext = new int[64];
    private int[] meetOperand = new int[64];
    private int[] topNodes = new int[8];
    private int nodeCount;
    private int edgeCount;
    private int meetLinkCount;
    private int operandNodeCount;
    private int topCount;
    private int stamp;
    private BorrowPattern borrowCases; // The binders an edge's cases borrow (AddEdge); after Truncate possibly more, which only asks more.
    private uint edgeRules; // The rules an edge was added under (AddEdge, a bit per rule); after Truncate possibly more, which only keys more closures.
    private BorrowPattern ownerCases; // The numbers an edge's cases fix as absent.
    private bool unnumbered; // Whether an edge is of a binder without a number (AddEdge); after Truncate possibly without one, which only asks more.
    private OriginAtomKind[] kinds = []; // By node, to kindCount (Bar).
    private int kindCount;

    /// <summary>Gets the nodes of the current graph.</summary>
    internal int NodeCount => this.nodeCount;

    /// <summary>Gets the binders the graph's edges hold in some Semantics cases only: those a proof's answer may vary by (AddEdge).</summary>
    internal BorrowPattern Cases => this.borrowCases | this.ownerCases;

    /// <summary>Gets the numbers an edge fixes as absent (a binder that is no borrow lacks one, one that is `owner` both): those a proof in every case is split over (Entails), and the premise half of
    /// A5's class key and F (Binding.ValueBinders). An edge that needs a number absent holds in no case set that leaves it free,
    /// though the owner case proves by it; one that needs a borrow loses nothing there, as the case without the borrow proves the relation
    /// too.</summary>
    internal BorrowPattern OwnerCases => this.ownerCases;

    /// <summary>Gets the number of the last closure (Close, AtStatic): a reader that kept its own closure's number finds it still live.</summary>
    internal int Stamp => this.stamp;

    /// <summary>Gets the premise edges of the current graph.</summary>
    internal int EdgeCount => this.edgeCount;

    /// <summary>Gets the operand incidences of the current graph's meets.</summary>
    internal int MeetIncidences => this.meetLinkCount;

    /// <summary>Gets the retained node and edge capacity, the largest graph since this storage was created.</summary>
    internal (int Nodes, int Edges) Capacity => (this.nodes.Length, this.edgeLonger.Length);

    /// <summary>Gets a value indicating whether the storage still references an Origin expression.</summary>
    internal bool RetainsOrigins
    {
        get
        {
            if (this.index.Count != 0)
            {
                return true;
            }

            for (var i = 0; i < this.nodes.Length; i++)
            {
                if (this.nodes[i] is not null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the work of the last closure, or of every closure of the last request (Entails), with their count: node insertions, edge
    /// activations and operand decrements.</summary>
    internal (int Closes, int Insertions, int Activations, int Decrements) LastWork { get; private set; }

    /// <summary>Gets or sets the body the graph's requests are made in (Binding.BeginRequest, RentPremises); no body for a declaration's
    /// request.</summary>
    internal ExecutableBody Body { get; set; }

    /// <summary>Gets or sets the Binding whose equal fixed Origins share one node (Binding.EqualRaw; SPEC 15.6.5): a premise, a request's ends and
    /// a meet's operands then name one node for them; null in a graph of no body.</summary>
    internal Binding? Regions { get; set; }

    /// <summary>I2 and I3 against a target (SPEC 15.2.3, 15.6.5, 5.2.2): whether a top-like Origin, I2's or an anchor of the body,
    /// outlives a target that is at `static` where <paramref name="atStatic"/> (<see cref="AtStatic"/>): every one does but an exclusive
    /// anchor over a target at `static`. Close seeds by it, and the body's oracle reads an anchor its graph does not name by it.</summary>
    /// <param name="top">The top-like Origin.</param>
    /// <param name="atStatic">Whether the target is at `static`.</param>
    /// <returns>Whether it outlives the target.</returns>
    internal static bool TopOutlives(BoundOrigin top, bool atStatic) => !top.Exclusive || !atStatic;

    /// <summary>Clears the graph, keeping storage; old object references are released.</summary>
    internal void Clear()
    {
        Array.Clear(this.nodes, 0, this.nodeCount);
        this.index.Clear();
        this.nodeCount = 0;
        this.edgeCount = 0;
        this.meetLinkCount = 0;
        this.operandNodeCount = 0;
        this.topCount = 0;
        (this.borrowCases, this.ownerCases) = (BorrowPattern.None, BorrowPattern.None);
        this.unnumbered = false;
        this.edgeRules = 0;
        this.Body = default;
        this.kindCount = 0;
    }

    /// <summary>Gives the graph's nodes their kinds in one body until <see cref="Clear"/>. Close then reaches a finite node by no chain through a
    /// fixed one, whichever edges make it: that chain requires a finite Origin to outlive a fixed one, which is Refuted (SPEC 15.6.5). A
    /// meet that every operand outlives is no such chain, though a fixed operand completes it: it is at most each of them.</summary>
    /// <param name="kinds">The kinds by node; a node that is neither Fixed nor Finite bars nothing and is not barred.</param>
    /// <param name="count">The nodes they were read for; one added later is neither.</param>
    internal void Bar(OriginAtomKind[] kinds, int count) => (this.kinds, this.kindCount) = (kinds, count);

    /// <summary>Whether an edge of a rule in <paramref name="rules"/> may be in the graph (Binding's retention Closure: without one, a closure
    /// that leaves the rules out reaches what the whole closure reaches; design-t 13.5's F8).</summary>
    /// <param name="rules">The catalog rules.</param>
    /// <returns>False where no edge of the rules was added since the last Clear.</returns>
    internal bool HasEdges(OriginPremiseRules rules) => (this.edgeRules & rules.Bits) != 0;

    /// <summary>Gets the current graph's size: its nodes, edges, meet incidences, meet operands and top-like nodes (PLAN G1082).</summary>
    internal (int Nodes, int Edges, int Links, int Operands, int Tops) Mark => (this.nodeCount, this.edgeCount, this.meetLinkCount, this.operandNodeCount, this.topCount);

    /// <summary>Restores the graph to <paramref name="mark"/>: the nodes, edges and meet incidences added since are removed, newest
    /// first, so each is its list's head when unlinked, and the local-place marks of <paramref name="places"/> are cleared (PLAN G1082).</summary>
    /// <param name="mark">A mark of this graph.</param>
    /// <param name="places">The local-place start set added since the mark.</param>
    internal void Truncate((int Nodes, int Edges, int Links, int Operands, int Tops) mark, List<int> places)
    {
        for (var edge = this.edgeCount - 1; edge >= mark.Edges; edge--)
        {
            this.firstIncoming[this.edgeShorter[edge]] = this.edgeNext[edge];
        }

        for (var link = this.meetLinkCount - 1; link >= mark.Links; link--)
        {
            this.firstMeet[this.meetOperand[link]] = this.meetNext[link];
        }

        for (var i = 0; i < places.Count; i++)
        {
            this.places[places[i]] = false;
        }

        for (var node = mark.Nodes; node < this.nodeCount; node++)
        {
            if (this.nodes[node] is { } origin)
            {
                this.index.Remove(origin);
                this.nodes[node] = null;
            }
        }

        (this.nodeCount, this.edgeCount, this.meetLinkCount, this.operandNodeCount, this.topCount) = mark;
    }

    /// <summary>Gets an expression's node, interning it with its meet operands; <paramref name="added"/> tells a new node.</summary>
    /// <param name="origin">The expression.</param>
    /// <param name="added">Whether the node is new.</param>
    /// <returns>The node.</returns>
    internal int Node(BoundOrigin origin, out bool added)
    {
        origin = this.Regions?.EqualRaw(origin, this.Body) ?? origin;
        if (this.index.TryGetValue(origin, out var node))
        {
            added = false;
            return node;
        }

        added = true;
        node = this.Node();
        this.nodes[node] = origin;
        this.index.Add(origin, node);
        if (Binding.IsTop(origin) || (origin.Kind == OriginKind.Anchor && Binding.AnchorsTopIn(origin, this.Body)))
        {
            Grow(ref this.topNodes, this.topCount + 1);
            this.topNodes[this.topCount++] = node;
            if (origin.Exclusive)
            {
                this.Node(BoundOrigin.Static, out _); // AtStatic's target, so a closure adds no node.
            }
        }
        else if (origin.Kind == OriginKind.Intersection)
        {
            this.operandCount[node] = origin.Operands.Count;
            var start = this.operandNodeCount;
            this.operandNodeCount += origin.Operands.Count;
            Grow(ref this.operandNodes, this.operandNodeCount);
            this.operandStart[node] = start;
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                var operand = this.Node(origin.Operands[i], out _);
                this.operandNodes[start + i] = operand;
                Grow(ref this.meetLink, this.meetLinkCount + 1);
                Grow(ref this.meetNext, this.meetLinkCount + 1);
                Grow(ref this.meetOperand, this.meetLinkCount + 1);
                this.meetLink[this.meetLinkCount] = node;
                this.meetOperand[this.meetLinkCount] = operand;
                this.meetNext[this.meetLinkCount] = this.firstMeet[operand];
                this.firstMeet[operand] = this.meetLinkCount++;
            }
        }

        this.Regions?.AddRegionPairs(this, origin, node); // R-7 at interning (RS-7f c2, design r6 §3)
        return node;
    }

    /// <summary>Gets an expression's node without interning it.</summary>
    /// <param name="origin">The expression.</param>
    /// <param name="node">The node, when the graph names the expression.</param>
    /// <returns>Whether the graph names it.</returns>
    internal bool TryNode(BoundOrigin origin, out int node) => this.index.TryGetValue(this.Regions?.EqualRaw(origin, this.Body) ?? origin, out node);

    /// <summary>Whether the last closure reached a node: it is entailed to outlive that closure's target (a body's oracle, 2a0-D §4).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it was reached.</returns>
    internal bool Reached(int node) => this.reachedStamp[node] == this.stamp;

    /// <summary>
    /// Whether a node outlives the target of an earlier closure (SPEC 15.3.6), the one question every reader of a copied closure asks
    /// (Binding's retention: Lasts, Fitted and Conjunction read a position's marks; PLAN G2519).
    /// <para>Inputs: the node; <paramref name="marks"/>, the nodes that closure reached, which the reader copied at
    /// <paramref name="stamp"/>, shorter than the graph where the reader interned nodes after it. Output: whether the node was reached, is
    /// top by I2, or is a meet each of whose operands outlives the target (I4, "`(a and b) outlives c` exactly when `a outlives c` and
    /// `b outlives c`").</para>
    /// <para>Invariants: these two are the only rules that reach a node without an edge. A node interned after the closure has no premise
    /// edge (every premise is entered before the first closure), but a late paired `let` region gets R-7's pairs at its interning
    /// (Binding.AddRegionPairs, RS-7f c2): the marks do not hold it, so a reader answers "not reached" for it unless these two rules reach
    /// it, which gives fewer facts only, never a wrong one. They suffice for any other late node, which composes Origins that the inputs'
    /// Types state, interned with their edges and top seeds before that closure: an anchor (I3) and a local region (R5) arrive early, so
    /// such a node is a meet of early nodes or I2's. For a node the closure saw, the answer is the closure's own, since no reader of marks
    /// excludes Top or MeetCompletion.</para>
    /// <para>Prohibitions: it never writes <paramref name="marks"/> or the closure's own reached set, never closes and never adds a
    /// node.</para>
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="marks">The reached nodes' marks.</param>
    /// <param name="stamp">The closure's mark.</param>
    /// <returns>Whether it outlives the closure's target.</returns>
    internal bool Outlives(int node, ReadOnlySpan<int> marks, int stamp)
    {
        if ((node < marks.Length && marks[node] == stamp) || (this.nodes[node] is { } origin && Binding.IsTop(origin)))
        {
            return true;
        }

        for (int i = this.operandStart[node], end = i + this.operandCount[node]; i < end; i++)
        {
            if (!this.Outlives(this.operandNodes[i], marks, stamp))
            {
                return false;
            }
        }

        return this.operandCount[node] > 0;
    }

    /// <summary>Adds an unnamed node, neither top-like nor a meet: Origins no expression names, which only its edges relate.</summary>
    /// <returns>The node.</returns>
    internal int Node()
    {
        var node = this.nodeCount++;
        Grow(ref this.nodes, this.nodeCount);
        Grow(ref this.firstIncoming, this.nodeCount);
        Grow(ref this.firstMeet, this.nodeCount);
        Grow(ref this.operandCount, this.nodeCount);
        Grow(ref this.operandStart, this.nodeCount);
        Grow(ref this.reachedStamp, this.nodeCount);
        Grow(ref this.unmetStamp, this.nodeCount);
        Grow(ref this.unmet, this.nodeCount);
        Grow(ref this.reachedBy, this.nodeCount);
        Grow(ref this.reachedFrom, this.nodeCount);
        Grow(ref this.queue, this.nodeCount);
        Grow(ref this.beyond, this.nodeCount);
        Grow(ref this.places, this.nodeCount);
        this.firstIncoming[node] = -1;
        this.firstMeet[node] = -1;
        this.operandCount[node] = 0;
        this.reachedStamp[node] = 0;
        this.unmetStamp[node] = 0;
        this.places[node] = false;
        return node;
    }

    /// <summary>Adds a node to the local-place start set (R5's Places, SPEC 15.6.1; PLAN G491) once, by the node's own mark.</summary>
    /// <param name="node">The node.</param>
    /// <param name="nodes">The start set's nodes in the order added.</param>
    internal void AddPlace(int node, List<int> nodes)
    {
        if (!this.places[node])
        {
            this.places[node] = true;
            nodes.Add(node);
        }
    }

    /// <summary>Whether a node is in the local-place start set (AddPlace).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it was added.</returns>
    internal bool IsPlace(int node) => this.places[node];

    /// <summary>Gets the expression of a node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The expression, or null for an unnamed node.</returns>
    internal BoundOrigin? Origin(int node) => this.nodes[node];

    /// <summary>Adds the premise edge `longer >= shorter`.</summary>
    /// <param name="longer">The longer node.</param>
    /// <param name="shorter">The shorter node.</param>
    /// <param name="rule">The catalog rule that introduced it.</param>
    /// <param name="cases">The Semantics cases it holds in.</param>
    internal void AddEdge(int longer, int shorter, OriginPremiseRule rule, RegionCases cases)
    {
        if (longer == shorter)
        {
            return;
        }

        Grow(ref this.edgeLonger, this.edgeCount + 1);
        Grow(ref this.edgeNext, this.edgeCount + 1);
        Grow(ref this.edgeRule, this.edgeCount + 1);
        Grow(ref this.edgeCases, this.edgeCount + 1);
        Grow(ref this.edgeShorter, this.edgeCount + 1);
        this.edgeLonger[this.edgeCount] = longer;
        this.edgeShorter[this.edgeCount] = shorter;
        this.edgeRule[this.edgeCount] = rule;
        this.edgeCases[this.edgeCount] = cases;
        this.edgeNext[this.edgeCount] = this.firstIncoming[shorter];
        this.firstIncoming[shorter] = this.edgeCount++;
        this.borrowCases |= cases.Fixed;
        this.ownerCases |= cases.Absent;
        this.unnumbered |= cases.Fixed == BorrowPattern.All;
        this.edgeRules |= 1u << (int)rule;
    }

    /// <summary>Adds to the local-place start set (AddPlace) each longer end of an edge of <paramref name="rule"/> into
    /// <paramref name="shorter"/>.</summary>
    /// <param name="shorter">The shorter node.</param>
    /// <param name="rule">The catalog rule.</param>
    /// <param name="nodes">The start set's nodes.</param>
    internal void AddLongerEnds(int shorter, OriginPremiseRule rule, List<int> nodes)
    {
        for (var edge = this.firstIncoming[shorter]; edge >= 0; edge = this.edgeNext[edge])
        {
            if (this.edgeRule[edge] == rule)
            {
                this.AddPlace(this.edgeLonger[edge], nodes);
            }
        }
    }

    /// <summary>Whether the edge `longer >= shorter` was added under <paramref name="rule"/> for every Semantics case.</summary>
    /// <param name="longer">The longer node.</param>
    /// <param name="shorter">The shorter node, whose incoming edges are read.</param>
    /// <param name="rule">The catalog rule.</param>
    /// <returns>Whether such an edge exists.</returns>
    internal bool HasEdge(int longer, int shorter, OriginPremiseRule rule)
    {
        var edge = this.firstIncoming[shorter];
        while (edge >= 0 && !(this.edgeLonger[edge] == longer && this.edgeRule[edge] == rule && this.edgeCases[edge].IsEvery))
        {
            edge = this.edgeNext[edge];
        }

        return edge >= 0;
    }

    /// <summary>Whether an edge of every Semantics case (no condition) has <paramref name="node"/> at its shorter end, so a closure from
    /// it under no condition reaches past it: the node's in-degree in that closure.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether such an edge exists.</returns>
    internal bool Bounded(int node)
    {
        for (var edge = this.firstIncoming[node]; edge >= 0; edge = this.edgeNext[edge])
        {
            if (this.edgeCases[edge].IsEvery)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether an edge holds only in some Semantics cases, each of which <paramref name="borrows"/> is: its cases fix no binder as no
    /// borrow and borrow binders present in that case (BorrowPattern.PresentIn, the one presence test), so a closure under <paramref
    /// name="borrows"/> follows it and one under no condition does not (Close); none such means the two closures are one (G944, the owner's
    /// O-677 (A)).</summary>
    /// <param name="borrows">The pair binders that are borrows in a Semantics case.</param>
    /// <returns>Whether such an edge exists.</returns>
    internal bool HoldsCaseEdge(BorrowPattern borrows)
    {
        for (var edge = 0; edge < this.edgeCount; edge++)
        {
            if (this.edgeCases[edge] is { IsEvery: false, Absent.IsNone: true, Fixed: var needed } && needed.PresentIn(borrows))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the numbers of the cases that the edges on a way from one of <paramref name="ends"/> up to one of them hold in: those that an answer about two of
    /// them may vary by. A way goes as <see cref="Close"/> goes in any case, from a top-like node too (whether a target is at `static`, AtStatic, is one), but passes a meet from any
    /// of its operands: it asks less than a closure, so none is missed. An edge that no way holds, as a premise between Origins that lead to no end, changes no answer. The
    /// nodes that the ends lead up to are found first, then those of them that lead up to an end, so it is linear in nodes, edges and meet incidences.</summary>
    /// <param name="ends">Expressions of the graph.</param>
    /// <returns>The numbers, some of <see cref="Cases"/>.</returns>
    internal BorrowPattern CasesBetween(List<BoundOrigin> ends)
    {
        var numbers = BorrowPattern.None;
        if (this.Cases.IsNone)
        {
            return numbers;
        }

        Grow(ref this.firstOutgoing, this.nodeCount);
        Grow(ref this.edgeAfter, this.edgeCount);
        Array.Fill(this.firstOutgoing, -1, 0, this.nodeCount);
        for (var edge = 0; edge < this.edgeCount; edge++)
        {
            (this.edgeAfter[edge], this.firstOutgoing[this.edgeLonger[edge]]) = (this.firstOutgoing[this.edgeLonger[edge]], edge);
        }

        this.NextStamp();
        var tail = 0;
        for (var i = 0; i < this.topCount; i++)
        {
            Mark(this.topNodes[i], false);
        }

        Pass(false);
        Pass(true);
        return numbers;

        // Every node that the ends and the top-like nodes lead up to; then, down from the ends, those of them that lead up to one, with the edges between.
        void Pass(bool down)
        {
            foreach (var end in ends)
            {
                if (this.TryNode(end, out var node))
                {
                    Mark(node, down);
                }
            }

            for (var head = 0; head < tail; head++)
            {
                var node = this.queue[head];
                for (var edge = down ? this.firstOutgoing[node] : this.firstIncoming[node]; edge >= 0; edge = down ? this.edgeAfter[edge] : this.edgeNext[edge])
                {
                    var next = down ? this.edgeShorter[edge] : this.edgeLonger[edge];
                    Mark(next, down);
                    numbers |= down && this.reachedStamp[next] == -this.stamp ? this.edgeCases[edge].Numbers : BorrowPattern.None;
                }

                for (int i = this.operandStart[node], end = i + this.operandCount[node]; i < end; i++)
                {
                    Mark(this.operandNodes[i], down);
                }

                for (var link = this.firstMeet[node]; link >= 0; link = this.meetNext[link])
                {
                    Mark(this.meetLink[link], down);
                }
            }

            tail = 0;
        }

        // A node once per pass: its mark is the stamp, then its negative, which no closure reads.
        void Mark(int node, bool down)
        {
            if ((this.reachedStamp[node] == this.stamp) == down)
            {
                this.reachedStamp[node] = down ? -this.stamp : this.stamp;
                this.queue[tail++] = node;
            }
        }
    }

    /// <summary>Whether an edge of <paramref name="rule"/> states `longer >= shorter` in every Semantics case: the catalog's rule
    /// relates the two directly.</summary>
    /// <param name="longer">The longer node.</param>
    /// <param name="shorter">The shorter node.</param>
    /// <param name="rule">The catalog rule.</param>
    /// <returns>Whether such an edge exists.</returns>
    internal bool States(int longer, int shorter, OriginPremiseRule rule)
    {
        for (var edge = this.firstIncoming[shorter]; edge >= 0; edge = this.edgeNext[edge])
        {
            if (this.edgeLonger[edge] == longer && this.edgeRule[edge] == rule && this.edgeCases[edge].IsEvery)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether `longer >= shorter` is entailed in every case of <paramref name="cases"/>: whether the closure from <paramref
    /// name="shorter"/> over all of them reaches it, else whether, for each pattern of the numbers an edge fixes as absent (OwnerCases) that
    /// the cases leave free, the one over the pattern's cases does. No edge fixes any other number so, so each part's least case follows the
    /// fewest edges and decides the rest: the answer is each case's own. Beyond PairBinder.CaseBound cases no part is asked, and the answer
    /// is Undecided. (Merging, in one closure, an edge that fixes a number as absent with one that needs its borrow would lift that limit.) It is
    /// Undecided too where a case's edges prove it with those of the binders without a number, whose cases no request names.
    /// </summary>
    /// <param name="longer">The longer node.</param>
    /// <param name="shorter">The target node.</param>
    /// <param name="cases">The Semantics cases the relation is required in.</param>
    /// <param name="excluded">The rules the relation may not rest on, in any part, as an edge or as a top seed.</param>
    /// <returns>The answer.</returns>
    internal OriginEntailment Entails(int longer, int shorter, RegionCases cases, OriginPremiseRules excluded = default)
    {
        var entailed = this.Close(shorter, longer, cases, excluded);
        var (split, varying) = (this.ownerCases.Less(cases.Numbers), cases.Beside(this.ownerCases)); // split: each number that an edge may ask as absent and the cases do not spell so
        if (entailed || split.IsNone || !varying.WithinCaseBound)
        {
            return entailed ? OriginEntailment.Proven : split.IsNone ? Unproven(cases) : OriginEntailment.Undecided;
        }

        var (pattern, work) = (BorrowPattern.None, this.LastWork);
        do
        {
            entailed = this.Close(shorter, longer, cases.And(RegionCases.Exact(pattern, split)), excluded);
            var part = this.LastWork;
            work = (work.Closes + 1, work.Insertions + part.Insertions, work.Activations + part.Activations, work.Decrements + part.Decrements);
        }
        while (entailed && !(pattern = pattern.Next(varying)).IsNone);
        this.LastWork = work;
        return entailed ? OriginEntailment.Proven : Unproven(cases.And(RegionCases.Exact(pattern, split)));

        OriginEntailment Unproven(RegionCases part)
            => this.unnumbered && this.Close(shorter, longer, part, excluded, unnumbered: true) ? OriginEntailment.Undecided : OriginEntailment.Unproven;
    }

    /// <summary>The closure from <paramref name="shorter"/>, stopped once it reaches <paramref name="longer"/> (-1: never): each node
    /// it reaches is entailed to outlive the target, and each one entailed to is reached but a finite one that only a Refuted chain gives
    /// (<see cref="Bar"/>). It expands a node at most twice, the second time where a chain through no fixed node reaches it late.</summary>
    /// <param name="shorter">The target node.</param>
    /// <param name="longer">The node that stops the closure, or -1.</param>
    /// <param name="cases">The Semantics cases the closure stands for.</param>
    /// <param name="excluded">The rules by which the closure reaches no node, as an edge or as a top seed (the empty set excludes
    /// none).</param>
    /// <param name="unnumbered">Whether it also follows the edges of the binders without a number, which hold in no case set.</param>
    /// <returns>Whether <paramref name="longer"/> was reached.</returns>
    internal bool Close(int shorter, int longer, RegionCases cases, OriginPremiseRules excluded = default, bool unnumbered = false)
    {
        var exclusive = false;
        for (var i = 0; i < this.topCount; i++)
        {
            exclusive |= this.nodes[this.topNodes[i]]!.Exclusive;
        }

        var atStatic = exclusive && !excluded.Contains(OriginPremiseRule.Anchor) && this.AtStatic(shorter, cases.Fixed);
        this.NextStamp();
        this.again.Clear();
        var head = 0;
        var tail = 0;
        var next = 0;
        var activations = 0;
        var decrements = 0;
        this.Reach(shorter, -1 - (int)OriginPremiseRule.Target, -1, false, ref tail);
        for (var i = 0; i < this.topCount; i++)
        {
            var top = this.nodes[this.topNodes[i]]!;
            var rule = top.Kind == OriginKind.Anchor ? OriginPremiseRule.Anchor : OriginPremiseRule.Top;
            if (!excluded.Contains(rule) && TopOutlives(top, atStatic))
            {
                this.Reach(this.topNodes[i], -1 - (int)rule, -1, false, ref tail);
            }
        }

        var entailed = false;
        while (head < tail || next < this.again.Count)
        {
            var first = head < tail;
            var node = first ? this.queue[head++] : this.again[next++];
            if (node == longer)
            {
                entailed = true;
                break;
            }

            var past = this.beyond[node] || this.Kind(node) == OriginAtomKind.Fixed;
            for (var edge = this.firstIncoming[node]; edge >= 0; edge = this.edgeNext[edge])
            {
                if (!(cases.Within(this.edgeCases[edge]) || (unnumbered && this.edgeCases[edge].Fixed == BorrowPattern.All)) || excluded.Contains(this.edgeRule[edge]))
                {
                    continue; // A premise of a case the relation is not required in, or one it may not rest on.
                }

                activations++;
                this.Reach(this.edgeLonger[edge], edge, node, past, ref tail);
            }

            for (int i = this.operandStart[node], end = i + this.operandCount[node]; i < end; i++)
            {
                this.Reach(this.operandNodes[i], -1 - (int)OriginPremiseRule.MeetOperand, node, past, ref tail);
            }

            for (var link = first ? this.firstMeet[node] : -1; link >= 0; link = this.meetNext[link])
            {
                var meet = this.meetLink[link];
                if (this.unmetStamp[meet] != this.stamp)
                {
                    this.unmetStamp[meet] = this.stamp;
                    this.unmet[meet] = this.operandCount[meet];
                }

                decrements++;
                if (--this.unmet[meet] == 0)
                {
                    this.Reach(meet, -1 - (int)OriginPremiseRule.MeetCompletion, node, false, ref tail);
                }
            }
        }

        this.LastWork = (1, tail, activations, decrements);
        return entailed;
    }

    /// <summary>Whether a node is at `static` (SPEC 5.2.2, 15.2.3, 15.6.5) in some Semantics case a relation is required in, where no
    /// exclusive raw anchor outlives it: it is `static`, or the closure from `static` reaches it in one of those cases. A closure only grows
    /// with its edges, so a binder outside <paramref name="condition"/> that edges name on one side alone, as a borrow or as none
    /// (OwnerCase), is taken on that side, and only one named on both is tried both ways: never as both at once, since what its layer stores
    /// outlives its Origin in the borrow case and that Origin is `static` in the other. At most PairBinder.CaseBound cases are asked; a
    /// definition with more has its own limit (Binding.CheckCaseBound). A5 asks through its oracle in each view's own case, the same cases:
    /// a refusal where some view has it (MirOrigins.AtStatic), call retention in the view it answers for (MirOrigins.Outlives). It replaces
    /// the last closure.</summary>
    /// <param name="node">The node.</param>
    /// <param name="condition">The pair binders that are borrows in every case the relation is required in.</param>
    /// <returns>Whether it is at `static`.</returns>
    internal bool AtStatic(int node, BorrowPattern condition)
    {
        // The cases of `both` in descending order (BorrowPattern.Before); a closure reads only the binders edges name, so the binders no
        // OwnerCase edge names are those of borrowCases, each present but where it has both numbers there, one of them in a case.
        var target = this.Node(BoundOrigin.Static, out _);
        var named = condition.Beside(this.borrowCases);
        var both = named & (this.ownerCases | named.Pairs);
        var (reached, taken, left) = (node == target, BorrowPattern.None, true);
        for (var cases = 0; !reached && left && cases < PairBinder.CaseBound; cases++)
        {
            taken = taken.Before(both);
            reached = this.Entails(node, target, RegionCases.Exact(condition | named.Less(both) | taken, BorrowPattern.All)) == OriginEntailment.Proven;
            left = !taken.IsNone;
        }

        return reached;
    }

    /// <summary>Gets a node the last closure reached, in the order it reached them: the first <see cref="LastWork"/> insertions.</summary>
    /// <param name="index">The position, below the last closure's insertions.</param>
    /// <returns>The node.</returns>
    internal int ReachedNode(int index) => this.queue[index];

    /// <summary>The node whose processing first reached a node in the last closure, or -1 for a seed; following it from an
    /// entailed node back to the target gives the witness of the entailment (proposal §3.6).</summary>
    /// <param name="node">A reached node.</param>
    /// <returns>The predecessor node, or -1.</returns>
    internal int ReachedFrom(int node) => this.reachedFrom[node];

    /// <summary>Gets the rule that first reached a node in the last closure.</summary>
    /// <param name="node">A reached node.</param>
    /// <returns>The rule.</returns>
    internal OriginPremiseRule ReachedRule(int node) => this.reachedBy[node] is var by && by >= 0 ? this.edgeRule[by] : (OriginPremiseRule)(-1 - by);

    /// <summary>Gets the rule of an edge.</summary>
    /// <param name="edge">The edge.</param>
    /// <returns>The rule.</returns>
    internal OriginPremiseRule EdgeRule(int edge) => this.edgeRule[edge];

    /// <summary>Gets a premise edge as its writer added it.</summary>
    /// <param name="edge">The edge, in the order added.</param>
    /// <returns>Its ends, its rule and its cases.</returns>
    internal (int Longer, int Shorter, OriginPremiseRule Rule, RegionCases Cases) Edge(int edge)
        => (this.edgeLonger[edge], this.edgeShorter[edge], this.edgeRule[edge], this.edgeCases[edge]);

    /// <summary>Whether an edge added before <paramref name="edge"/> is the same edge.</summary>
    /// <param name="edge">The edge.</param>
    /// <returns>Whether one is.</returns>
    internal bool Repeats(int edge)
    {
        for (var earlier = this.edgeNext[edge]; earlier >= 0; earlier = this.edgeNext[earlier])
        {
            if (this.Edge(earlier) == this.Edge(edge))
            {
                return true;
            }
        }

        return false;
    }

    private static void Grow<T>(ref T[] array, int count)
    {
        if (count > array.Length)
        {
            Array.Resize(ref array, Math.Max(count, array.Length * 2));
        }
    }

    // The number of a new closure (Stamp), which no node has as its mark yet.
    private void NextStamp()
    {
        if (++this.stamp == int.MaxValue)
        {
            Array.Clear(this.reachedStamp);
            Array.Clear(this.unmetStamp);
            this.stamp = 1;
        }
    }

    private OriginAtomKind Kind(int node) => node < this.kindCount ? this.kinds[node] : OriginAtomKind.Inferred;

    // Reaches a node, once; `past`: by a chain through a fixed node, which reaches no finite one (Bar).
    private void Reach(int node, int by, int from, bool past, ref int tail)
    {
        if (this.reachedStamp[node] == this.stamp)
        {
            if (!past && this.beyond[node])
            {
                this.beyond[node] = false;
                this.again.Add(node);
            }

            return;
        }

        if (past && this.Kind(node) == OriginAtomKind.Finite)
        {
            return;
        }

        this.reachedStamp[node] = this.stamp;
        this.beyond[node] = past;
        this.reachedBy[node] = by;
        this.reachedFrom[node] = from;
        this.queue[tail++] = node;
    }
}
