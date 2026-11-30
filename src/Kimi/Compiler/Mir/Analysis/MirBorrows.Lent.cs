// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's exact lent positions (SPEC 15.6.3: a Reborrow carries its parent's Loans and lends a part of its referent; 15.6 Addresses and 5.7
// Reading a Field through a dereference: a read states the Origin of the last borrow or raw pointer dereferenced; Z5-F, the owner's O-482
// (a)): the storage a Place denotes, where the body forms it exactly, as a position, a root key (Key) and a run of steps that passes no
// borrow or raw Deref, for a Place of the view (Lent). A Place that passes no borrow or raw Deref is its own position. Past one, its
// position is the lent position of the borrow whose reference the last such Deref goes through (Lender), followed by the steps after
// that Deref; that borrow is found by the stores of the reference's root (MirBorrows.Loans' store
// record, the one writer of a local's stores): its one store, through whole Copies and Moves and a Tuple's or fixed array's operands.
// There is none (-1) where no one borrow forms the reference: an argument's, a call's result, a local stored twice, into a part or
// written through a pointer (ExposedHolder; an own-step entry's OwnerExposed is not read), a reference reached past a Deref, a runtime
// Index or a Downcast, a Cast, an Adt or Fill aggregate.
// A position's steps keep their kinds, classes, arguments and prefixes; a resolved step's Prefix is its own Place's, whose Type it reads.
// Each step applies to a body Place (Applied; G1276, E-a): the Place the position's steps before it name from the position's root (the
// root for the first step; for a later step, its Prefix row where that row continues the previous step's Place, so named, by the
// previous step); else its Prefix row from the root of the walk that gave it: the position's root in the first segment, else the root
// of the walk past whose Deref the step follows (a lender's or the Place's own).
// A position is kept as its frontier (G1301, design Revision 2c B2, Revision 2d R1): what its readers read of its run and nothing more:
// its root key; Owner's state at the run's end (MirBorrows.Addresses' Owner: the owner step's Place and its node, or none); and the
// run's last step with the Place it applies to (none for an empty run). A node is Binding's key of the owner's part (PlaceKey.Root of
// the owner Place's Type, then TyCtxt.Select of the part, for a Case then its first position, and of each inline step after it),
// interned by (part, key), since two parts may reach one key; it keeps the first path met to it within its part as its representative
// (its parent node and step), whose positions Owned reads: within one part any path to a node answers alike (TyCtxt.WrittenAt's
// contract, DECISIONS BU-58; R4-M157: a Type once, not its paths).
// Inputs: the view's body, the Loans' store record and Exposed, final once the Addresses pre-pass has run (it completes Exposed with the
// holders a direct address names), and MirSteps' walk. Precondition: no Lent before the view's Addresses pre-pass has walked its uses
// (its Place asks every position after the walk and before any own-step entry it makes).
// Cost: positions are made on demand, the first time a view asks (none in a view that asks none), and kept per view: a read's by its Place,
// a borrow's by its location and a whole local's lender by the local, so each store is followed once per view and each position composed
// once, from its lender's frontier and its own steps in their count (one Select per inline step), no run copied; the lender chain is
// a loop, not a recursion. Each store followed and each step composed is Work. Lent resolves in its own step buffer, so the one step
// walk may ask it. Readers: MirBorrows.Addresses' Place (R-C: a frontier's owner Place and node, Representative); MirBorrows.Puns'
// PunRead (LentExactly); the Lent rows (LentPath).
// Must not issue a Loan, carry a value, record a problem, intern projections or compare Types (a node's key is interned as Binding
// publishes it).
internal sealed partial class MirBorrows
{
    private const int Unmade = -2; // lentAt, lenderOf: not made yet.

    private readonly MirTable<(int Root, int Projection)> lentOf = new(); // By a Place asked: its exact lent position, -1 for none.
    private readonly List<(int Root, MirPlace Owner, int Node, MirStep Last, MirPlace At)> frontiers = []; // The view's positions (Node -1: no owner; At's Projection -1: an empty run).
    private readonly List<(int Part, PlaceKey Key, int Parent, MirStep Step)> lentNodes = []; // The frontiers' nodes, each with its representative's parent (-1 at its part's own node) and step.
    private readonly Dictionary<(int Part, PlaceKey Key), int> lentNodeOf = []; // A node by its part and key.
    private readonly List<(int Start, int Count, int Location, int Root)> lending = []; // Resolve: each Deref passed, its suffix, its lender to keep and the suffix's root.
    private readonly List<int> lenderSteps = []; // Lender: the projections still to take from the Place followed, the next one last.
    private readonly List<int> lenderLocals = []; // Lender: the whole locals passed with no step left, whose lender the walk's is.
    private MirStep[] lentWalk = []; // Lent's own step buffer (Resolved).
    private MirStep[] suffixes = []; // Resolve: the steps after each Deref passed.
    private MirStep[] composed = []; // Exact: a frontier's last step, then the steps composed with it.
    private int[] lentAt = []; // By location: a borrow's exact lent position, -1 for none, or Unmade.
    private int[] lenderOf = []; // By local: the borrow its whole reference holds (Lender), -1 for none, or Unmade.
    private bool lentBegun; // Whether the view's positions are begun (Lend), at its first Lent.

    /// <summary>Gets a Place's exact lent position (see <see cref="LentPath"/>), -1 for none; after the view's Addresses pre-pass.</summary>
    /// <param name="place">A Place of the view's body.</param>
    /// <returns>The position.</returns>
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

    /// <summary>Gets the path a position's frontier names, as the Lent rows print it: with an owner, the owner step's Place and its
    /// node's representative steps from the part on; with none, the last step's Place and that step; for an empty run, the root.</summary>
    /// <param name="position">A position of the view (<see cref="Lent"/>).</param>
    /// <param name="steps">Receives the steps, the first first.</param>
    /// <returns>The Place they start from.</returns>
    internal MirPlace LentPath(int position, List<MirStep> steps)
    {
        var (root, owner, node, last, at) = this.frontiers[position];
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

        return node >= 0 ? owner : at.Projection >= 0 ? at : new MirPlace(this.RootOf(root));
    }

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
        MirDataflow.Grow(ref this.lenderOf, locals);
        Array.Fill(this.lentAt, Unmade, 0, locations);
        Array.Fill(this.lenderOf, Unmade, 0, locals);
        this.lentOf.Clear();
        this.frontiers.Clear();
        this.lentNodes.Clear();
        this.lentNodeOf.Clear();
        this.lentBegun = true;
        this.Work += locals + locations;
    }

    // The exact position of the walk buffer's first `count` steps from a root, after the lenders `lending` lists: its root and steps where
    // they pass no borrow or raw Deref; else the lent position of the borrow whose reference the last one goes through, then the steps after
    // it; -1 for none. Each borrow passed is kept by its location, the deepest first.
    private int Resolve(int root, int count)
    {
        var (lent, suffixed) = (-1, 0);
        while (true)
        {
            var deref = this.LastDeref(count);
            if (deref < 0)
            {
                lent = this.Exact(this.Key(root), -1, this.walk.AsSpan(0, count), root);
                break;
            }

            var length = count - deref - 1;
            MirDataflow.Grow(ref this.suffixes, suffixed + length);
            this.walk.AsSpan(deref + 1, length).CopyTo(this.suffixes.AsSpan(suffixed));
            var location = this.Lender(new(root, this.walk[deref].Prefix));
            if (location < 0 || this.lentAt[location] != Unmade)
            {
                this.lending.Add((suffixed, length, -1, root));
                lent = location < 0 ? -1 : this.lentAt[location];
                break;
            }

            this.lending.Add((suffixed, length, location, root));
            (this.lentAt[location], suffixed) = (-1, suffixed + length); // Being made: a cycle of stores lends nothing exactly.
            count = this.Borrowed(location, out root);
        }

        for (var i = this.lending.Count - 1; i >= 0; i--)
        {
            var (start, length, location, from) = this.lending[i];
            if (location >= 0)
            {
                this.lentAt[location] = lent;
            }

            lent = lent < 0 || length == 0 ? lent : this.Exact(this.frontiers[lent].Root, lent, this.suffixes.AsSpan(start, length), from);
        }

        return lent;
    }

    // Whether every Place a reference may refer to has an exact lent position: the Place the borrow it holds lends (Lender), as a
    // Reborrow of it lends, or, for a whole local stored more than once (not an argument: its initial value is the caller's), each
    // referring store's (MirBorrows.Loans' Referring): a Ref's Place, or the referent of the reference a Reborrow, Copy or Move reads.
    // Exact, it is a Place the body forms by Type-keeping steps alone (Lender follows no Cast, call or Adt), which its own Type
    // designates (MirBorrows.Puns' PunRead).
    private bool LentExactly(MirPlace reference)
    {
        this.Lend();
        if (this.Resolved(reference, reborrow: true) >= 0)
        {
            return true;
        }

        if (reference is not { Root: >= 0, Projection: 0 } || this.body.Locals[reference.Root].Kind == MirLocalKind.Arg ||
            !this.Referring(reference.Root, out var store) || store < 0)
        {
            return false;
        }

        for (; store >= 0; store = this.referStores[(2 * store) + 1])
        {
            ref readonly var statement = ref this.body.Statements[this.referStores[2 * store]];
            var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
            var lent = rvalue.Kind == MirRvalueKind.Ref
                ? this.Resolved(rvalue.Place, reborrow: false) : this.Resolved(this.body.Operands[rvalue.Start].Place, reborrow: true);
            if (lent < 0)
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
        this.lending.Clear();
        var lent = this.Resolve(place.Root, this.placeSteps.Walk(place, reborrow, ref this.walk));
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

    // The borrow whose reference a Place holds, by its location (SPEC 15.6.3; 5.7 Reading a Field: a read through the Place states that
    // borrow's Origin): the Place's root has one store, into its whole Place, none into a part, and no pointer the body formed may write it
    // (ExposedHolder; an own-step entry's OwnerExposed is not read: it exposes its owner's storage, a struct's or Case's value or a
    // handle's payload, which no store followed here passes); that store is the borrow where it is a Ref or Storage (raw ones included) or a PairAcquire the view makes
    // a Reborrow and no step is left, and is followed where it Copies or Moves a Place (that Place, then the steps left) or is a Tuple's or
    // fixed array's aggregate (the operand at the next step's position: a Tuple element, or a fixed array's constant index, MirSteps'
    // ConstIndex reading of an Index row's Position; then the steps after it); -1 for any other store (a call's result, a Cast, an Adt or
    // Fill aggregate, a constant), for none (an argument's), or past the body's statements. A whole local passed with no step left keeps
    // the result.
    private int Lender(MirPlace place)
    {
        var (lender, stores) = (-1, this.body.Statements.Length);
        this.lenderSteps.Clear();
        this.lenderLocals.Clear();
        for (var hops = 0; hops <= stores; hops++)
        {
            if (place is { Root: >= 0, Projection: 0 } && this.lenderSteps.Count == 0)
            {
                if (this.lenderOf[place.Root] != Unmade)
                {
                    lender = this.lenderOf[place.Root];
                    break;
                }

                this.lenderOf[place.Root] = -1; // Being followed: a cycle of stores lends nothing exactly.
                this.lenderLocals.Add(place.Root);
            }

            for (var id = place.Projection; id > 0; id = this.body.Projections[id].Prefix)
            {
                this.lenderSteps.Add(id);
            }

            var first = place.Root >= 0 ? this.referFirst[place.Root] : -1;
            this.Work++;
            if (first < 0 || (this.named[place.Root] & (ExposedHolder | PartStore)) != 0 || this.referStores[(2 * first) + 1] >= 0 ||
                this.referStores[2 * first] >= stores)
            {
                break;
            }

            var location = this.referStores[2 * first];
            ref readonly var statement = ref this.body.Statements[location];
            var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
            if (rvalue.Kind is MirRvalueKind.Ref or MirRvalueKind.Storage || this.Reborrowing(statement) != MirRefKind.Raw)
            {
                lender = this.lenderSteps.Count == 0 ? location : -1;
                break;
            }

            var index = rvalue.Kind == MirRvalueKind.Use ? 0 : -1;
            if (rvalue.Kind == MirRvalueKind.Aggregate && (MirAggregateKind)rvalue.Op is MirAggregateKind.Tuple or MirAggregateKind.FixedArray && this.lenderSteps.Count > 0)
            {
                var step = this.body.Projections[this.lenderSteps[^1]];
                this.lenderSteps.RemoveAt(this.lenderSteps.Count - 1);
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
                break;
            }

            place = operand.Place;
        }

        foreach (var local in this.lenderLocals)
        {
            this.lenderOf[local] = lender;
        }

        return lender;
    }

    // A new position: the frontier of a root key's run, a position's (-1: an empty run) then the given steps, walked from the Place root
    // `from`, composed in their count: each given step takes its Place by Applied, from the position's last step; Owner walks that last
    // step and the given steps, an owner among them making its part's node, which each inline step after it moves by one Select; past
    // inline steps alone, the position's own owner stays and its node moves; any other step leaves none (as Owner over the whole run).
    private int Exact(int root, int lent, ReadOnlySpan<MirStep> steps, int from)
    {
        var (_, owner, node, last, at) = lent >= 0 ? this.frontiers[lent] : (root, default, -1, default, new MirPlace(0, -1));
        var (named, head) = (this.RootOf(root), at.Projection < 0 ? 0 : 1);
        MirDataflow.Grow(ref this.composed, steps.Length + 1);
        this.composed[0] = last;
        steps.CopyTo(this.composed.AsSpan(head));
        var run = this.composed.AsSpan(0, head + steps.Length);
        var found = this.Owner(named, run, out _, out var inline);
        owner = found >= 0 && found < head ? at : owner;
        for (var i = head; i < run.Length; i++)
        {
            (at, last) = (this.Applied(named, from, at, last, run[i].Prefix), run[i]);
            owner = i == found ? at : owner;
        }

        if (found >= 0)
        {
            node = cases.KnownTypeOf(new MirPlace(named, run[found].Prefix)) is { } instance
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
        this.frontiers.Add((root, node < 0 ? default : owner, node, last, at));
        return this.frontiers.Count - 1;
    }

    // The body Place a position's step applies to, after the Place `before` (Projection -1: none, the first step) of the step `last`:
    // the Place the steps before it name from the position's root `named`, which passes no borrow or raw Deref (R4-M234), where the body
    // has its row: the root itself for the first step; for a later one its Prefix row where that row continues the previous step's Place,
    // so named, by the previous step (rows are independent of their roots, so a lender's row may name it: `*r` where r lends a handle's
    // payload `*h`). Else the Prefix row from `from`, the root of the walk that gave the step: the position's root in the first segment
    // (after a ConstIndex step), else past that walk's Deref.
    private MirPlace Applied(int named, int from, MirPlace before, MirStep last, int prefix)
    {
        if (before.Projection < 0)
        {
            return new(named, 0);
        }

        var row = this.body.Projections[prefix];
        return before.Root == named && row.Prefix == before.Projection && row.Kind == last.Kind && row.Arg == last.Arg
            ? new(named, prefix) : new(from, prefix);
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
