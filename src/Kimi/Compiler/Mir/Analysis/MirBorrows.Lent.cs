// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's lent positions (SPEC 15.6.3: a Reborrow carries its parent's Loans and lends a part of its referent; 15.6 Addresses and 5.7
// Reading a Field through a dereference: a read states the Origin of the last borrow or raw pointer dereferenced; Z5-F, the owner's O-482
// (a)): the storage a Place denotes, as its positions, each a root and a run of steps that passes no borrow or raw Deref, for a Place of
// the view (Lent). A Place that passes no borrow or raw Deref is its own position. Past one, its positions are the lent positions of the
// borrows whose reference the last such Deref may go through (Lender), each followed by the steps after that Deref; those borrows are
// found by the stores of the reference's root (MirBorrows.Loans' store record, the one writer of a local's stores), through whole Copies
// and Moves, a Tuple's or fixed array's operands and a Ref's Place past its Deref (`*(&P)` is P), a root stored more than once and a
// runtime Index's fixed array forking at a key (G1301, design Revision 2c B1: a Place Lender reaches with no step left; one branch per
// store or operand, its span listing other keys' by reference). A position whose root is a root of the view is closed: the body forms it
// exactly (LentClosed). Where a branch meets no one borrow (an argument's, a call's result, into a part or written through a pointer
// (ExposedHolder; an own-step entry's OwnerExposed is not read), a reference a Storage or PairAcquire stores met with steps left, or a
// Ref's with steps left that begin with no Deref, a Downcast, a Cast, an Adt or Fill aggregate, a fork met with steps left, a cycle of
// stores), the key is open: its position is opened at that Deref, its run the steps after it. Keys and borrows that reach one another
// (a cycle of stores, design §3 Store cycles) are found on one stack in Tarjan's order: where every member's steps after its Deref are
// none (a key's always), the members join one span, else each keeps its own, its lenders outside the cycle; either holds the cycle's
// open candidate, a cycle of borrows' Place-free (PlaceFree): it passes each Reborrow level and is opened at the read's own Deref.
// A position's steps keep their kinds, classes, arguments and prefixes; a resolved step's Prefix is its own Place's, whose Type it reads.
// Each step applies to a body Place (Applied; G1276, E-a): the Place the position's steps before it name from the position's root (for
// the first step, a closed root itself, an open one's Prefix row past its Deref; for a later step, its Prefix row where that row
// continues the previous step's Place, so named, by the previous step); else its Prefix row from the root of the walk that gave it: the
// position's root in the first segment, else the root of the walk past whose Deref the step follows (a lender's or the Place's own).
// A position is kept as its frontier (G1301, design Revision 2c B2, Revision 2d R1): what its readers read of its run and nothing more:
// its origin (the Loan the borrow its closed run starts from issues, loanAt; -1 for an open one or none); its root (a closed one's root,
// Projection 0; an open one's, Projection -1, the root of the walk past whose Deref it was opened); Owner's state at the run's end
// (MirBorrows.Addresses' Owner: the owner step's Place and its node, or none); and the run's last step with the Place it applies to
// (none for an empty run). A node is Binding's key of the owner's part (PlaceKey.Root of
// the owner Place's Type, then TyCtxt.Select of the part, for a Case then its first position, and of each inline step after it),
// interned by (part, key), since two parts may reach one key; it keeps the first path met to it within its part as its representative
// (its parent node and step), whose positions Owned reads: within one part any path to a node answers alike (TyCtxt.WrittenAt's
// contract, DECISIONS BU-58; R4-M157: a Type once, not its paths).
// Inputs: the view's body, the Loans' store record and Exposed, final once the Addresses pre-pass has run (it completes Exposed with the
// holders a direct address names), and MirSteps' walk. Precondition: no Lent before the view's Addresses pre-pass has walked its uses
// (its Place asks every position after the walk and before any own-step entry it makes).
// Cost: positions are made on demand, the first time a view asks (none in a view that asks none), and kept per view as spans: a read's by
// its Place, a borrow's by its location and a key's lenders by the key, so each store is followed once per view and each position
// composed once per Deref, from its lender's frontier and its own steps in their count (one Select per inline step), no run copied; a
// key whose one branch is another key takes its span, and Resolve reads each key span once per Deref (a stamp per span). Each store
// followed, each span entry read and each step composed is Work. Lent resolves in its own step buffer, so the one step walk may ask it.
// Readers: MirBorrows.Addresses' Place (R-C: each frontier's origin, owner Place and node, Representative, LentClosed); MirBorrows.Puns'
// PunRead (LentExactly: every position closed, R-c); the Lent rows (LentPositions, LentPath, LentClosed).
// Must not issue a Loan, carry a value, record a problem, intern projections or compare Types (a node's key is interned as Binding
// publishes it).
internal sealed partial class MirBorrows
{
    private const int Unmade = -2; // lentAt: not made yet.
    private const int Followed = -3; // lenderOf, lentAt: Followed - its index while on the cycle stack.
    private const int Open = int.MinValue; // Lender: a branch that lends no one borrow (the open candidate).
    private const int PlaceFree = 0; // A position: a cycle of borrows' open candidate (the first span holds it alone).

    private readonly MirTable<(int Root, int Projection)> lentOf = new(); // By a Place asked: its span of lent positions.
    private readonly MirTable<(int Root, int Projection)> lenderOf = new(); // By key (a Place Lender reaches with no step left): its span.
    private readonly List<(MirPlace Key, int Span)> cycle = []; // Lender's keys and Resolve's frames (location, the steps after its Deref) being made, with their own spans.
    private readonly List<(int Start, int Count, bool Open)> lenderSpans = []; // The keys' spans (the first: the open one alone) over lenderEntries, with their open bit.
    private readonly List<int> lenderEntries = []; // A key span's entries: a lender location, or another key's span (~span), by reference.
    private readonly List<int> branches = []; // Lender: the branches of the keys being followed; Lenders: the spans still to read.
    private readonly List<int> lenders = []; // Resolve: the lender locations of the Derefs being resolved.
    private readonly List<(int Start, int Count)> lentSpans = []; // The positions' spans over lentPositions.
    private readonly List<int> lentPositions = [];
    private readonly List<int> resolved = []; // Resolve: the positions of the spans being made.
    private readonly List<(int Origin, MirPlace Root, MirPlace Owner, int Node, MirStep Last, MirPlace At)> frontiers = []; // The view's positions (Root's Projection -1: open; Node -1: no owner; At's Projection -1: an empty run).
    private readonly List<(int Part, PlaceKey Key, int Parent, MirStep Step)> lentNodes = []; // The frontiers' nodes, each with its representative's parent (-1 at its part's own node) and step.
    private readonly Dictionary<(int Part, PlaceKey Key), int> lentNodeOf = []; // A node by its part and key.
    private readonly List<int> lenderSteps = []; // Lender: the projections still to take from the Place followed, the next one last.
    private readonly Dictionary<(int Origin, MirPlace Root, MirPlace Owner, int Node, MirStep Last, MirPlace At), int> frontierOf = []; // A position by its frontier (Exact interns them).
    private MirStep[] lentWalk = []; // Lent's own step buffer (Resolved).
    private MirStep[] suffixes = []; // Resolve: the steps after each Deref being resolved.
    private MirStep[] composed = []; // Exact: a frontier's last step, then the steps composed with it.
    private int[] lentAt = []; // By location: a borrow's span of lent positions, or Unmade.
    private int[] spanStamps = []; // By key span: the last enumeration that read it (Lenders).
    private int[] positionStamps = []; // By position: the last span made that holds it (Resolve).
    private int suffixed; // Resolve: the steps in suffixes.
    private int spanStamp; // Lenders' enumeration's stamp, and Resolve's span's.
    private int lowest; // The key's or frame's mark being made: the lowest cycle stack index it has met (Tarjan's order).
    private bool lentBegun; // Whether the view's positions are begun (Lend), at its first Lent.

    /// <summary>Gets a Place's lent positions (<see cref="LentPositions"/>), each closed where the body forms it exactly
    /// (<see cref="LentClosed"/>), else open; after the view's Addresses pre-pass.</summary>
    /// <param name="place">A Place of the view's body.</param>
    /// <returns>The span of its positions.</returns>
    internal int Lent(MirPlace place)
    {
        this.Lend();
        if (this.lentOf.TryGetValue((place.Root, place.Projection), out var known))
        {
            return known;
        }

        var lent = this.Resolved(place, reborrow: false);
        this.lentOf.Add((place.Root, place.Projection), lent);
        return lent;
    }

    /// <summary>Gets the positions of a span (<see cref="Lent"/>).</summary>
    /// <param name="span">A span of the view.</param>
    /// <returns>Its positions.</returns>
    internal ReadOnlySpan<int> LentPositions(int span)
        => CollectionsMarshal.AsSpan(this.lentPositions).Slice(this.lentSpans[span].Start, this.lentSpans[span].Count);

    /// <summary>Gets the path a position's frontier names, as the Lent rows print it: with an owner, the owner step's Place and its
    /// node's representative steps from the part on; with none, the last step's Place and that step; for an empty run, the root.</summary>
    /// <param name="position">A position of the view (<see cref="LentPositions"/>).</param>
    /// <param name="steps">Receives the steps, the first first.</param>
    /// <returns>The Place they start from.</returns>
    internal MirPlace LentPath(int position, List<MirStep> steps)
    {
        var (_, root, owner, node, last, at) = this.frontiers[position];
        steps.Clear();
        for (var i = node; i >= 0; i = this.lentNodes[i].Parent)
        {
            steps.Add(this.lentNodes[i].Step);
        }

        steps.Reverse();
        if (node < 0 && at.Projection >= 0)
        {
            steps.Add(last);
        }

        return node >= 0 ? owner : at.Projection >= 0 ? at : root;
    }

    /// <summary>Gets whether a position is closed: its root is a root of the view, so the body forms the storage exactly.</summary>
    /// <param name="position">A position of the view (<see cref="LentPositions"/>).</param>
    /// <returns>Whether it is closed.</returns>
    internal bool LentClosed(int position) => this.frontiers[position].Root.Projection == 0;

    // Forgets the view's positions, at the start of its Loans.
    private void Unlend() => this.lentBegun = false;

    // Begins the view's positions at its first Lent.
    private void Lend()
    {
        if (this.lentBegun)
        {
            return;
        }

        var locals = this.body.Locals.Length;
        var locations = this.body.Statements.Length + this.body.Blocks.Length;
        MirDataflow.Grow(ref this.lentAt, locations);
        Array.Fill(this.lentAt, Unmade, 0, locations);
        this.lentOf.Clear();
        this.lenderOf.Clear();
        this.lenderSpans.Clear();
        this.lenderSpans.Add((0, 0, true));
        this.lenderEntries.Clear();
        this.lentSpans.Clear();
        this.lentSpans.Add((0, 1));
        this.lentPositions.Clear();
        this.lentPositions.Add(PlaceFree);
        this.frontiers.Clear();
        this.frontiers.Add((-1, new(-1, -1), default, -1, default, new(0, -1))); // PlaceFree's, never composed nor read.
        this.frontierOf.Clear();
        this.lentNodes.Clear();
        this.lentNodeOf.Clear();
        this.lentBegun = true;
        this.Work += locals + locations;
    }

    // The positions of the walk buffer's first `count` steps from a root, as a span: closed where they pass no borrow or raw Deref, from
    // `origin`; else, past the last one, each lent position of each borrow its reference's key reaches (Lender), with the Loan that borrow
    // issues for an origin where it reaches its root's Place, then the steps after the Deref, and where the key is open, the open one:
    // opened at that Deref, the steps after it composed. Each borrow's span is kept by its location (Frame); a cycle of borrows' open
    // candidate passes unchanged, and the read's own Resolve (the one no frame runs) opens it at its Deref, as the key's open one.
    private int Resolve(int root, int count, int origin)
    {
        var deref = this.LastDeref(count);
        var (start, from, at, length) = (this.resolved.Count, this.lenders.Count, this.suffixed, count - deref - 1);
        var open = deref < 0 || this.Lenders(this.Lender(new(root, this.walk[deref].Prefix)));
        MirDataflow.Grow(ref this.suffixes, at + length);
        this.walk.AsSpan(deref + 1, length).CopyTo(this.suffixes.AsSpan(at));
        this.suffixed += length;
        var (end, read) = (this.lenders.Count, this.cycle.Count == 0);
        for (var i = from; i < end; i++)
        {
            var location = this.lenders[i];
            foreach (var position in this.LentPositions(this.Edge(this.lentAt[location] == Unmade ? this.Frame(location) : this.lentAt[location])))
            {
                open |= read && position == PlaceFree;
                if (!read || position != PlaceFree)
                {
                    this.resolved.Add(length == 0 || position == PlaceFree ? position : this.Exact(this.frontiers[position], this.suffixes.AsSpan(at, length), root));
                }
            }
        }

        if (open)
        {
            // Closed where no Deref is left, else open at this Deref: an empty run from the root, then the steps.
            var rooted = (deref < 0 ? origin : -1, new MirPlace(root, deref < 0 ? 0 : -1), default(MirPlace), -1, default(MirStep), new MirPlace(0, -1));
            this.resolved.Add(this.Exact(rooted, this.suffixes.AsSpan(at, length), root));
        }

        this.lenders.RemoveRange(from, end - from);
        this.suffixed = at;
        return this.Positions(start);
    }

    // A borrow's span, made as a frame on the cycle stack (Tarjan's order): its Place's Resolve from the Loan it issues. A frame that
    // meets one still on the stack is in its cycle; the first-entered member completes it: where every member's Place ends at its Deref,
    // the members join one span, every position any member's own lists, else each keeps its own (its lenders outside the cycle composed
    // with its steps); both hold PlaceFree, from the edges within the cycle. A member left on the stack is an edge within it (Edge).
    private int Frame(int location)
    {
        var (index, outer, steps) = (this.cycle.Count, this.lowest, this.Borrowed(location, out var lender));
        this.lentAt[location] = Followed - index;
        this.cycle.Add((new(location, steps - this.LastDeref(steps) - 1), 0));
        this.lowest = index;
        if (!this.Completes(index, this.Resolve(lender, steps, this.loanAt[location]), outer))
        {
            return this.lentAt[location];
        }

        var members = CollectionsMarshal.AsSpan(this.cycle)[index..];
        var (joins, start) = (members.Length > 1, this.resolved.Count);
        foreach (var (frame, _) in members)
        {
            joins &= frame.Projection == 0;
        }

        foreach (var (_, own) in joins ? members : default)
        {
            this.resolved.AddRange(this.LentPositions(own));
        }

        var joined = joins ? this.Positions(start) : -1;
        foreach (var (frame, own) in members)
        {
            this.lentAt[frame.Root] = joins ? joined : own;
        }

        this.cycle.RemoveRange(index, members.Length);
        return this.lentAt[location];
    }

    // Completes a key's or frame's walk at its cycle stack index with its own span: whether its mark is still its index, so it is its
    // cycle's first-entered member (the members are the stack from it on); else it stays on the stack, its mark its caller's too.
    private bool Completes(int index, int span, int outer)
    {
        var mark = this.lowest;
        this.lowest = Math.Min(outer, mark);
        this.cycle[index] = (this.cycle[index].Key, span);
        return mark == index;
    }

    // A key's or borrow's span, else (on the cycle stack: an edge within a cycle) the first, the open candidate's alone; the mark being
    // made is lowered to its index.
    private int Edge(int known)
    {
        this.lowest = known <= Followed ? Math.Min(this.lowest, Followed - known) : this.lowest;
        return Math.Max(known, 0);
    }

    // The span of the positions resolved from `start` on, taken off `resolved`, each once: the frontiers are interned (Exact), so a span
    // holds one per (origin, frontier).
    private int Positions(int start)
    {
        var kept = start;
        MirDataflow.Grow(ref this.positionStamps, this.frontiers.Count);
        this.spanStamp++;
        for (var i = start; i < this.resolved.Count; i++)
        {
            this.Work++;
            if (this.positionStamps[this.resolved[i]] != this.spanStamp)
            {
                this.positionStamps[this.resolved[i]] = this.spanStamp;
                this.resolved[kept++] = this.resolved[i];
            }
        }

        this.lentSpans.Add((this.lentPositions.Count, kept - start));
        this.lentPositions.AddRange(CollectionsMarshal.AsSpan(this.resolved)[start..kept]);
        this.resolved.RemoveRange(start, this.resolved.Count - start);
        return this.lentSpans.Count - 1;
    }

    // Whether every Place a reference may refer to has a closed lent position (R-c, G1301): its Deref's positions, each closed. Closed,
    // it is a Place the body forms by Type-keeping steps alone (Lender follows no Cast, call or Adt), which its own Type designates
    // (MirBorrows.Puns' PunRead); an open position never is.
    private bool LentExactly(MirPlace reference)
    {
        this.Lend();
        foreach (var position in this.LentPositions(this.Resolved(reference, reborrow: true)))
        {
            if (!this.LentClosed(position))
            {
                return false;
            }
        }

        return true;
    }

    // Resolve over a Place's walk in Lent's own step buffer, so that the one step walk's buffer stays as it is (PunRead asks inside it).
    private int Resolved(MirPlace place, bool reborrow)
    {
        (this.walk, this.lentWalk) = (this.lentWalk, this.walk);
        var lent = this.Resolve(place.Root, this.placeSteps.Walk(place, reborrow, ref this.walk), -1);
        (this.walk, this.lentWalk) = (this.lentWalk, this.walk);
        return lent;
    }

    // A borrow's Place, by its location, into the walk buffer: its Ref's or Storage's (a Storage's with its element step, AddressWalk), or
    // the Place a Reborrow acquires with its referent's Deref; the step count, and its root.
    private int Borrowed(int location, out int root)
    {
        ref readonly var statement = ref this.body.Statements[location];
        var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
        var reborrow = this.Reborrowing(statement) != MirRefKind.Raw;
        var place = reborrow ? this.body.Operands[rvalue.Start].Place : rvalue.Place;
        root = place.Root;
        return reborrow ? this.placeSteps.Walk(place, reborrow: true, ref this.walk) : this.AddressWalk(place, location);
    }

    // A key's span (SPEC 15.6.3; 15.6 Holders: a read through the Place states the Origin of a borrow its reference may hold; 5.7 Reading
    // a Field): a key is a Place Lender reaches with no step left, the Deref's Prefix Resolve starts from or a Place a branch reaches.
    // Its root's stores (MirBorrows.Loans' store record) fork: one branch per store, each from the store with the key's steps (Branch);
    // open where its root is Refused. A key whose one branch is another key's span takes that span, so a Copy chain shares one; else its
    // span lists its branches by reference. Keys are followed on the cycle stack (Tarjan's order): a branch to a key still on it is open
    // and adds nothing else (Edge), and the first-entered member of a cycle of stores completes it: the members join one span, their own
    // by reference, open (a cycle of stores lends nothing exactly), and each takes it.
    private int Lender(MirPlace key)
    {
        if (this.lenderOf.TryGetValue((key.Root, key.Projection), out var known))
        {
            return this.Edge(known);
        }

        var (start, first, index, outer) = (this.branches.Count, key.Root >= 0 ? this.referFirst[key.Root] : -1, this.cycle.Count, this.lowest);
        this.lenderOf.Add((key.Root, key.Projection), Followed - index);
        this.cycle.Add((key, 0));
        this.lowest = index;
        var refused = this.Refused(key.Root);
        this.branches.Add(refused ? Open : this.Branch(key, this.referStores[2 * first]));
        for (var store = refused ? -1 : this.referStores[(2 * first) + 1]; store >= 0; store = this.referStores[(2 * store) + 1])
        {
            this.branches.Add(this.Branch(key, this.referStores[2 * store]));
        }

        if (!this.Completes(index, this.Spanned(start), outer))
        {
            return 0;
        }

        var span = this.cycle[index].Span;
        var members = CollectionsMarshal.AsSpan(this.cycle)[index..];
        if (members.Length > 1)
        {
            var entries = this.lenderEntries.Count;
            foreach (var (_, own) in members)
            {
                if (this.lenderSpans[own].Count > 0)
                {
                    this.lenderEntries.Add(~own); // A member's own span lending nothing is not read.
                }
            }

            span = this.lenderSpans.Count;
            this.lenderSpans.Add((entries, this.lenderEntries.Count - entries, true));
        }

        foreach (var (member, _) in members)
        {
            this.lenderOf.Entry((member.Root, member.Projection), out _) = span;
        }

        this.cycle.RemoveRange(index, members.Length);
        return span;
    }

    // Whether a root's stores are not followed, so a key or a branch at it is open: it has none (an argument's), a pointer the body formed
    // may write it (ExposedHolder; an own-step entry's OwnerExposed is not read: it exposes its owner's storage, a struct's or Case's value
    // or a handle's payload, which no store followed here passes) or a store writes a part of it (PartStore).
    private bool Refused(int root) => root < 0 || this.referFirst[root] < 0 || (this.named[root] & (ExposedHolder | PartStore)) != 0;

    // The span of the branches from `start` on, taken off `branches`: the one branch's where that is another key's span, the open one
    // where it is the open candidate alone, else a new span listing its lending branches by reference, open where any is.
    private int Spanned(int start)
    {
        var span = this.branches.Count - start == 1 && this.branches[start] != Open ? ~this.branches[start] : 0;
        if (this.branches.Count - start > 1 || span < 0)
        {
            var (entries, open) = (this.lenderEntries.Count, false);
            foreach (var branch in CollectionsMarshal.AsSpan(this.branches)[start..])
            {
                var lends = branch != Open && branch != ~0; // ~0: the open span.
                open |= !lends;
                if (lends)
                {
                    this.lenderEntries.Add(branch);
                }
            }

            span = this.lenderSpans.Count;
            this.lenderSpans.Add((entries, this.lenderEntries.Count - entries, open));
        }

        this.branches.RemoveRange(start, this.branches.Count - start);
        return span;
    }

    // A key's branch from one store of its root, with the key's steps: the borrow at the store (its location) where it is a Ref or
    // Storage (raw ones included) or a PairAcquire the view makes a Reborrow and no step is left; followed where it Copies or Moves a
    // Place (that Place, then the steps left), is a Ref whose steps left begin with a Deref (the Ref-Deref continuation, `*(&P)` is P:
    // the Ref's Place, then the steps after that Deref) or is a Tuple's or fixed array's aggregate (the operand at the next step's
    // position: a Tuple element, or a fixed array's constant index, MirSteps' ConstIndex reading of an Index row's Position; then the
    // steps after it), to that Place's key span (~span) where no step is left, else to its root's one store; a runtime Index with no step
    // after it forks, one branch per operand (15.6 Holders: every element), each a key, in a span of its own (~span). Open for any other
    // store (a call's result, a Cast, an Adt or Fill aggregate, a constant, a terminator's), for a Refused root or one stored more than
    // once, and for a runtime Index with steps after it (a fork met with steps left, B1's limit).
    private int Branch(MirPlace key, int location)
    {
        var stores = this.body.Statements.Length;
        this.lenderSteps.Clear();
        for (var id = key.Projection; id > 0; id = this.body.Projections[id].Prefix)
        {
            this.lenderSteps.Add(id);
        }

        for (var hops = 0; hops <= stores && location < stores; hops++)
        {
            ref readonly var statement = ref this.body.Statements[location];
            var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
            MirPlace place;
            if (rvalue.Kind is MirRvalueKind.Ref or MirRvalueKind.Storage || this.Reborrowing(statement) != MirRefKind.Raw)
            {
                if (this.lenderSteps.Count == 0 || rvalue.Kind != MirRvalueKind.Ref || this.body.Projections[this.lenderSteps[^1]].Kind != MirProjectionKind.Deref)
                {
                    return this.lenderSteps.Count == 0 ? location : Open;
                }

                this.lenderSteps.RemoveAt(this.lenderSteps.Count - 1);
                place = rvalue.Place;
            }
            else
            {
                var index = rvalue.Kind == MirRvalueKind.Use ? 0 : -1;
                if (rvalue.Kind == MirRvalueKind.Aggregate && (MirAggregateKind)rvalue.Op is MirAggregateKind.Tuple or MirAggregateKind.FixedArray && this.lenderSteps.Count > 0)
                {
                    var step = this.body.Projections[this.lenderSteps[^1]];
                    this.lenderSteps.RemoveAt(this.lenderSteps.Count - 1);
                    if (step.Kind == MirProjectionKind.Index && step.Position < 0 && this.lenderSteps.Count == 0)
                    {
                        var from = this.branches.Count;
                        for (var i = rvalue.Start; i < rvalue.Start + rvalue.Count; i++)
                        {
                            this.Work++;
                            this.branches.Add(this.body.Operands[i] is { Kind: not MirOperandKind.Const } element ? ~this.Lender(element.Place) : Open);
                        }

                        return ~this.Spanned(from);
                    }

                    var at = step.Kind switch
                    {
                        MirProjectionKind.Index => step.Position,
                        MirProjectionKind.Field or MirProjectionKind.ConstIndex => step.Arg,
                        _ => -1,
                    };
                    index = at < rvalue.Count ? at : -1;
                }

                if (index < 0 || this.body.Operands[rvalue.Start + index] is not { Kind: not MirOperandKind.Const } operand)
                {
                    return Open;
                }

                place = operand.Place;
            }

            if (this.lenderSteps.Count == 0)
            {
                return ~this.Lender(place);
            }

            for (var id = place.Projection; id > 0; id = this.body.Projections[id].Prefix)
            {
                this.lenderSteps.Add(id);
            }

            var first = place.Root >= 0 ? this.referFirst[place.Root] : -1;
            this.Work++;
            if (this.Refused(place.Root) || this.referStores[(2 * first) + 1] >= 0)
            {
                return Open;
            }

            location = this.referStores[2 * first];
        }

        return Open;
    }

    // Lists the lender locations a key's span reaches, its own and other keys' by reference, each span read once (a stamp per span), in
    // `lenders`; whether any is open.
    private bool Lenders(int span)
    {
        var open = false;
        MirDataflow.Grow(ref this.spanStamps, this.lenderSpans.Count);
        this.spanStamp++;
        this.branches.Add(span);
        while (this.branches.Count > 0)
        {
            var at = this.branches[^1];
            this.branches.RemoveAt(this.branches.Count - 1);
            if (this.spanStamps[at] != this.spanStamp)
            {
                this.spanStamps[at] = this.spanStamp;
                open |= this.lenderSpans[at].Open;
                for (var i = this.lenderSpans[at].Start; i < this.lenderSpans[at].Start + this.lenderSpans[at].Count; i++)
                {
                    this.Work++;
                    (this.lenderEntries[i] >= 0 ? this.lenders : this.branches).Add(this.lenderEntries[i] >= 0 ? this.lenderEntries[i] : ~this.lenderEntries[i]);
                }
            }
        }

        return open;
    }

    // A position, interned by its frontier: the frontier of a position's run (an empty run's, for a new root) then the given steps, walked from the Place root
    // `from`, composed in their count: each given step takes its Place by Applied, from the position's last step; Owner walks that last
    // step and the given steps, an owner among them making its part's node, which each inline step after it moves by one Select; past
    // inline steps alone, the position's own owner stays and its node moves; any other step leaves none (as Owner over the whole run).
    // The origin and root stay the position's.
    private int Exact((int Origin, MirPlace Root, MirPlace Owner, int Node, MirStep Last, MirPlace At) position, ReadOnlySpan<MirStep> steps, int from)
    {
        var (origin, root, owner, node, last, at) = position;
        var head = at.Projection < 0 ? 0 : 1;
        MirDataflow.Grow(ref this.composed, steps.Length + 1);
        this.composed[0] = last;
        steps.CopyTo(this.composed.AsSpan(head));
        var run = this.composed.AsSpan(0, head + steps.Length);
        var found = this.Owner(root.Root, run, out _, out var inline);
        owner = found >= 0 && found < head ? at : owner;
        for (var i = head; i < run.Length; i++)
        {
            (at, last) = (this.Applied(root, from, at, last, run[i].Prefix), run[i]);
            owner = i == found ? at : owner;
        }

        if (found >= 0)
        {
            node = cases.KnownTypeOf(new MirPlace(root.Root, run[found].Prefix)) is { } instance
                ? this.LentNode(run[found].Arg, types.Select(PlaceKey.Root(instance), run[found].Arg, []), -1, run[found]) : -1;
        }
        else if (inline < steps.Length)
        {
            node = -1; // A given step is neither inline nor an owner's; past them all, the walk goes on as the position's own did.
        }

        for (var i = found < 0 ? head : found + 1; node >= 0 && i < run.Length; i++)
        {
            var (part, key, _, _) = this.lentNodes[node];
            node = this.LentNode(part, types.Select(key, InlinePosition(run[i]), []), node, run[i]);
        }

        this.Work += steps.Length;
        var frontier = (origin, root, node < 0 ? default : owner, node, last, at);
        ref var known = ref CollectionsMarshal.GetValueRefOrAddDefault(this.frontierOf, frontier, out var exists);
        if (!exists)
        {
            known = this.frontiers.Count;
            this.frontiers.Add(frontier);
        }

        return known;
    }

    // The body Place a position's step applies to, after the Place `before` (Projection -1: none, the first step) of the step `last`:
    // the Place the steps before it name from the position's root, which passes no borrow or raw Deref (R4-M234), where the body has its
    // row: for the first step, a closed root itself, and an open root's step its Prefix row from `from`, past the Deref it was opened at
    // (or, after an empty run, the Deref the step follows); for a later one its Prefix row where that row continues the previous step's
    // Place, so named, by the previous step (rows are independent of their roots, so a lender's row may name it: `*r` where r lends a
    // handle's payload `*h`). Else the Prefix row from `from`, the root of the walk that gave the step: the position's root in the first
    // segment (after a ConstIndex step), else past that walk's Deref.
    private MirPlace Applied(MirPlace root, int from, MirPlace before, MirStep last, int prefix)
    {
        if (before.Projection < 0)
        {
            return root.Projection < 0 ? new(from, prefix) : root;
        }

        var row = this.body.Projections[prefix];
        return before.Root == root.Root && row.Prefix == before.Projection && row.Kind == last.Kind && row.Arg == last.Arg
            ? new(root.Root, prefix) : new(from, prefix);
    }

    // A node: a part's key (Select's), interned by (part, key); a new one keeps its representative's parent node and step.
    private int LentNode(int part, in PlaceKey key, int parent, MirStep step)
    {
        if (!this.lentNodeOf.TryGetValue((part, key), out var node))
        {
            node = this.lentNodes.Count;
            this.lentNodeOf.Add((part, key), node);
            this.lentNodes.Add((part, key, parent, step));
        }

        return node;
    }

    // The positions of a node's representative path from its part on (Owner's: a Tuple's component, a fixed array's 0, a Case's first
    // position), into MirBorrows.Addresses' scratch; their count.
    private int Representative(int node)
    {
        var length = 0;
        for (var at = node; this.lentNodes[at].Parent >= 0; at = this.lentNodes[at].Parent)
        {
            MirDataflow.Grow(ref this.positions, length + 1);
            this.positions[length++] = InlinePosition(this.lentNodes[at].Step);
        }

        this.positions.AsSpan(0, length).Reverse();
        return length;
    }
}
