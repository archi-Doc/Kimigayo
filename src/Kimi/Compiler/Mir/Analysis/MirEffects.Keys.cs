// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A4's static keys for A5 (SPEC 15.6.4, 16.3.3, 22.4.4; DECISIONS R4-M38, R4-M91, R4-M92, Z7): the mutable static Fields a Call or a Drop
// may access through what it runs, its first-access initializations included. Under the owner's P5 every key of one Field is one key, so
// keys are Fields, never substituted; an initialization is its slot's (TyCtxt.StaticSlot), which a call's substitution makes. A
// staticEnsure and a composed atom reach a slot by one member (Initialize): a node of the read graph after the bodies' nodes, one for a
// closed slot and one per definition, whose premises resolve its atoms, for one an instance makes another (Known), which the body's summary also
// keeps as an atom (Initializes) for its callers to map. A slot's node runs its initializer through the slot, once (Slots), after the fixed
// point of the bodies: no body's summary reads a slot's, so a node's classes are its own.
// What a node runs is stated once, as its successors in the read graph (Join): every body view and slot evaluated for it. Spread joins, once
// per Run, each node's own facts (Seed: its local accesses (AddKey, as Local walks the view) and its classes) with the rows of every node it
// reaches. A reader composes those rows (Join); a query that excludes slots (A5's second, MirBorrows.Effects) composes instead the own facts
// of every node the same graph reaches without them (Without), so with none excluded it is Spread's row. Keys answers a site of one
// view with its key row and classes; Summary gives a body view's row and classes; Items its classes and its atoms (what holds a published
// operation's body within its row, SPEC 4.9.6); Field numbers a Field's bits and Initialization a slot's.
// Invariants (SPEC 8.15.3, 15.6.4: a recursion that enlarges a key is valid and may reach a limit): a slot is at most
// TyCtxt.KeyHeightLimit high, and one evaluation of a body, or of a slot with the slots that its chain of initializers adds, meets at most
// TyCtxt.KeyCountLimit slots of one Field; past either it is Deep, so what no body calls limits no other. An open length adds no height of
// its own, and none grows without its Type: Binding forms no recursion whose length argument is a larger term (SPEC 4.4.2).
internal sealed partial class MirEffects
{
    private readonly Dictionary<BindingSymbol, int> fieldIds = new(ReferenceEqualityComparer.Instance); // Each mutable static Field's number (P5).
    private readonly Dictionary<(Subst Slot, BindingSymbol? Definition), int> slotIds = new(); // Each slot's number in the last Run, an open one's per definition.
    private readonly List<(Subst? Slot, BindingSymbol? Definition)> resolved = []; // The nodes after the bodies', whose atoms their definition's premises resolve: a slot's by its number, or a Callable obligation's (no slot).
    private readonly Dictionary<BindingSymbol, int> chain = new(ReferenceEqualityComparer.Instance); // The slots of each Field the evaluation met (Initialize).
    private int[] met = []; // By number: the evaluation that met the slot last,
    private int meeting; // and the current one, never reset.
    private ulong[] keys = []; // Each node's row after Spread, rowWords words: key bits (P5: of Fields, never substituted), then a word of its
    private ulong[] keyScratch = []; // classes; none where the program has no key and no slot; and the current query's row.
    private ulong[] excluding = []; // The slots the current query leaves out (Begin), by number;
    private bool excludes; // whether it leaves any out.
    private int[] reached = []; // Without's nodes: each node's query stamp, and the walk's stack.
    private int[] reaching = [];
    private int reachStamp;
    private int keyWords;
    private int rowWords;
    private int[] visits = []; // Spread's components: each node's visit number (int.MaxValue once finished),
    private int[] lows = []; // its lowest open visit it reaches,
    private int[] members = []; // the open nodes,
    private (int Node, int Edge)[] frames = []; // and the walk's path, each node with its next read.

    /// <summary>Gets the nodes the queries with exclusions walked since the last <see cref="Run"/>, each once per query: linear in their
    /// reach (V16).</summary>
    internal int Walked { get; private set; }

    /// <summary>Gets the key row of a Call or a Drop of a body view, from the summaries of the last <see cref="Run"/>: its terminator's
    /// inputs, as <see cref="Local"/> records them, evaluated against them in the view, with every first-access initialization they may run
    /// composed but those excluded. Bit 2f is a read and bit 2f + 1 a write of the mutable static Field that <see cref="Field"/> numbers f;
    /// a read bit beside its write bit is the write. The classes tell apart what the site runs and A4 does not classify:
    /// <see cref="Unknown"/> (an unknown effect, or an atom left abstract under the body's premises), which may access any key,
    /// <see cref="Deep"/> (past the destruction walk's or a slot's bound) and <see cref="Derived"/> (a dependent of an error).</summary>
    /// <param name="body">A body of the last <see cref="Run"/>'s program, with which the dataflow is begun.</param>
    /// <param name="view">The view, which the case views select (a caller reselects its own afterwards).</param>
    /// <param name="block">The block whose terminator is the Call or the Drop.</param>
    /// <param name="excluded">The bits (<see cref="Initialization"/>) of the slots whose initializations the row leaves out; empty for
    /// none.</param>
    /// <param name="classes">The site's classes among <see cref="Unknown"/>, <see cref="Deep"/> and <see cref="Derived"/>.</param>
    /// <returns>The row, valid until the next query or <see cref="Run"/>; no bit for another terminator.</returns>
    internal ReadOnlySpan<ulong> Keys(MirBody body, long view, int block, ReadOnlySpan<ulong> excluded, out byte classes)
    {
        cases.Select(body, view);
        var (items, edges) = (this.writing.ItemCount, this.writing.EdgeCount);
        (this.definition, this.reader, this.found, this.scratchCount) = (body.Key.Decl, -1, 0, 0);
        this.glued.Clear();
        this.Begin(excluded);
        this.Terminator(this.program, body, block, view, body.Blocks[block].Terminator);
        this.Inputs(this.writing.Items[items..], this.writing.Edges[edges..]);
        this.writing.Truncate(items, edges); // The site's inputs are not the body's.
        classes = (byte)(this.Found & (Unknown | Derived | Deep)); // With no reader an atom left abstract is Unknown (AddAtom).
        return this.keyScratch.AsSpan(0, this.keyWords);
    }

    /// <summary>Gets the summary of a body view from the last <see cref="Run"/>: the key row of what the body may run (its local
    /// keys joined with every body it composes, its initializations included) and its classes. An atom the summary keeps is
    /// <see cref="Unknown"/> here, since a site that composes the body may resolve it so (R4-M92).</summary>
    /// <param name="body">A body of the last <see cref="Run"/>'s program.</param>
    /// <param name="view">The view.</param>
    /// <param name="classes">The summary's classes among <see cref="Unknown"/>, <see cref="Deep"/> and <see cref="Derived"/>.</param>
    /// <returns>The row, A4's storage, valid until the next <see cref="Run"/>.</returns>
    internal ReadOnlySpan<ulong> Summary(MirBody body, long view, out byte classes)
    {
        var node = this.Base(body.Ordinal) + (int)view;
        classes = (byte)(this.Classes(node) & (Unknown | Derived | Deep));
        if (this.atomCounts[node] > 0)
        {
            classes |= Unknown;
        }

        return this.keys.AsSpan(node * this.rowWords, this.keyWords);
    }

    /// <summary>Gets the solved summary of a body view from the last <see cref="Run"/> as A4 keeps it: its classes, an environment
    /// effect's, a static access's (<see cref="Static"/>) and its initializations' included, and its atoms over the definition's abstract
    /// Types (SPEC 15.6.4: its parameter-dependent effects).</summary>
    /// <param name="body">A body of the last <see cref="Run"/>'s program.</param>
    /// <param name="view">The view.</param>
    /// <param name="classes">The summary's classes.</param>
    /// <returns>The atoms, A4's storage, valid until the next <see cref="Run"/>.</returns>
    internal ReadOnlySpan<Atom> Items(MirBody body, long view, out byte classes)
    {
        var node = this.Base(body.Ordinal) + (int)view;
        classes = this.Classes(node);
        return this.atoms.AsSpan(this.atomStarts[node], this.atomCounts[node]);
    }

    /// <summary>Gets A4's number of a mutable static Field in the program version of the last <see cref="Run"/>, whose bits in a key row
    /// are 2f and 2f + 1 (<see cref="Keys"/>). Every Field a body of the version accesses has one, so a borrowed one always does.</summary>
    /// <param name="field">The Field.</param>
    /// <returns>The number; -1 for a Field no body of the version accesses or one that is not mutable.</returns>
    internal int Field(BindingSymbol field) => this.fieldIds.TryGetValue(field, out var id) ? id : -1;

    /// <summary>Gets A4's number of the slot of a static of a body in the selected view, in the program version of the last
    /// <see cref="Run"/>: the bit an excluded row of <see cref="Keys"/> sets to leave its first-access initialization out.</summary>
    /// <param name="body">The body, whose view is selected.</param>
    /// <param name="slot">The static's index in <see cref="MirBody.Statics"/>.</param>
    /// <returns>The bit; -1 for a slot the body does not ensure or one past a bound.</returns>
    internal int Initialization(MirBody body, int slot)
        => this.slotIds.TryGetValue(this.Known(body.Statics[slot].Slot, body.Key.Decl), out var id) ? id : -1;

    // A local access to a mutable static Field: its key, numbered by Field once per program version.
    private void AddKey(BindingSymbol field, bool write)
    {
        if (!this.fieldIds.TryGetValue(field, out var id))
        {
            this.fieldIds[field] = id = this.fieldIds.Count;
            this.writing.Fields.Add(field);
        }

        this.writing.AddKey((2 * id) + (write ? 1 : 0));
    }

    // SPEC 22.4.4, 8.15.2, 8.2, 8.4: a slot as the selected view and a definition's premises make it, settled again (a projection they close has
    // the slot of its Item), with the definition whose node it is: none for a closed slot, which every definition shares. A slot is open while
    // an instance may make its container another, by a Type or by a length alone (BoundType.VariesByInstance).
    private (Subst Slot, BindingSymbol? Definition) Known(Subst slot, BindingSymbol? definition)
    {
        if (slot.Declaring is { VariesByInstance: true } container)
        {
            var viewed = cases.Type(container);
            slot = types.StaticSlot(slot.Target, definition is null ? viewed : types.Premised(definition, viewed));
        }

        return (slot, slot.Declaring is { VariesByInstance: true } ? definition : null);
    }

    // SPEC 15.6.4, 22.4.3, 22.4.4: the first-access initialization of a slot, a staticEnsure's or a composed atom's (null where the call's
    // substitution does not form it): an atom of a body's summary while the slot is open, for its callers to map, else what its node runs
    // (Join). The first evaluation that meets a slot makes its node, which Slots evaluates; one a reader after Run does not find, or one past
    // a bound (the class header), is Deep.
    private void Initialize(Subst? formed)
    {
        if (formed is null)
        {
            this.found |= Deep;
            return;
        }

        var slot = this.Known(formed, this.definition);
        var known = this.slotIds.TryGetValue(slot, out var id);
        if (!known || this.met[id] != this.meeting)
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(this.chain, slot.Slot.Target, out _);
            if (count >= TyCtxt.KeyCountLimit || (!known && (this.reader < 0 || slot.Slot.Height > TyCtxt.KeyHeightLimit)))
            {
                this.found |= Deep;
                return;
            }

            count++;
            id = known ? id : this.Resolved(slot);
            this.met[id] = this.meeting;
            if (slot.Definition is not null && this.Keeps)
            {
                this.Keep(new(null, Initializes, null, Call: slot.Slot));
            }
        }

        if (slot.Definition is null || !this.Keeps)
        {
            this.Join(this.NodeCount + id);
        }
    }

    // A node after the bodies' for a slot, or for a Callable obligation (no slot): its number, with nothing evaluated and no reads.
    private int Resolved((Subst? Slot, BindingSymbol? Definition) entry)
    {
        var id = this.resolved.Count;
        var node = this.NodeCount + id;
        this.resolved.Add(entry);
        if (entry.Slot is { } slot)
        {
            this.slotIds.Add((slot, entry.Definition), id);
        }

        MirDataflow.Grow(ref this.met, id + 1);
        MirDataflow.Grow(ref this.classes, node + 1);
        MirDataflow.Grow(ref this.readers, node + 1);
        MirDataflow.Grow(ref this.dependentHeads, node + 1);
        MirDataflow.Grow(ref this.readHeads, node + 1);
        (this.met[id], this.classes[node], this.readers[node], this.dependentHeads[node], this.readHeads[node]) = (0, 0, -1, -1, -1);
        return id;
    }

    // Each slot the bodies and the Callable obligations met, then each that its chain of initializers adds, once: its initializer's
    // summaries through the slot, whose atoms its definition's premises resolve, in the initializer's body site.
    private void Slots(ref (int Owner, OwnerState Parent) run)
    {
        cases.Deselect();
        var roots = this.resolved.Count;
        for (int root = 0, next = roots; root < roots; root++)
        {
            this.Meet();
            this.Slot(root, ref run);
            for (; next < this.resolved.Count; next++)
            {
                this.Slot(next, ref run);
            }
        }
    }

    private void Slot(int id, ref (int Owner, OwnerState Parent) run)
    {
        if (this.resolved[id] is not ({ } slot, var definition))
        {
            return; // A Callable obligation's (Callables).
        }

        var initializer = this.program[new(slot.Target, MirBodyKind.StaticInit)]!; // The validator checks it has one (G191).
        this.Sited(initializer.Ordinal, ref run);
        this.Evaluations++;
        (this.definition, this.reader, this.found, this.scratchCount) = (definition, this.NodeCount + id, 0, 0);
        this.glued.Clear();
        this.Compose(initializer.Ordinal, this.Views(initializer, slot), slot);
        this.classes[this.reader] = this.Found;
    }

    // Begins an evaluation: no slot met.
    private void Meet()
    {
        this.meeting++;
        this.chain.Clear();
    }

    // Begins a reader's composition (Keys, the obligations): an empty row and, where it excludes a slot A4 numbered, those excluded
    // (excluding, read only while excludes holds, which needs a slot and so a row) and a new stamp for Without.
    private void Begin(ReadOnlySpan<ulong> excluded)
    {
        this.Meet();
        this.keyScratch.AsSpan(0, this.rowWords).Clear();
        var excluding = this.excluding.AsSpan(0, (this.resolved.Count + 63) >> 6);
        excluded = excluded[..Math.Min(excluded.Length, excluding.Length)];
        this.excludes = excluded.ContainsAnyExcept(0UL);
        if (this.excludes)
        {
            excluding.Clear();
            excluded.CopyTo(excluding);
            this.reachStamp++;
        }
    }

    // A node's classes with its initializations: its row's word, else (no key and no slot) the fixed point's.
    private byte Classes(int node) => this.rowWords > 0 ? (byte)this.keys[(node * this.rowWords) + this.rowWords - 1] : this.classes[node];

    // Whether the current query leaves a node out: an excluded slot's.
    private bool Excluded(int node) => node - this.NodeCount is >= 0 and var id && (this.excluding[id >> 6] & (1UL << id)) != 0;

    // A query with exclusions (A5's second, MirBorrows.Effects): the own facts (Seed) of every node the read graph reaches from a node but
    // through a slot the query excludes, each once per query, the classes joining the query's; with none excluded, Spread's row. Θ(nodes
    // reached + their reads and keys).
    private void Without(int start)
    {
        var row = this.keyScratch.AsSpan(0, this.rowWords);
        var depth = 0;
        Enter(start);
        while (depth > 0)
        {
            var node = this.reaching[--depth];
            this.Seed(node, row);
            this.Walked++;
            for (var r = this.readHeads[node]; r >= 0; r = this.reads[r].Next)
            {
                Enter(this.reads[r].Node);
            }
        }

        this.found |= (byte)row[^1];

        void Enter(int node)
        {
            if (this.reached[node] != this.reachStamp && !this.Excluded(node))
            {
                this.reached[node] = this.reachStamp;
                this.reaching[depth++] = node;
            }
        }
    }

    // P5's keys after the fixed point (R4-M38), which neither classes nor atoms read: each node's own facts (Seed) joined with the rows of
    // every node its read graph reaches (read sets only grow, so the last reads are all of them), once per strongly connected component of
    // that graph (Tarjan's, iterative), a component after every component it reads, so Θ((nodes + reads) × rowWords).
    private void Spread(int count)
    {
        MirDataflow.Grow(ref this.visits, count);
        MirDataflow.Grow(ref this.lows, count);
        MirDataflow.Grow(ref this.members, count);
        MirDataflow.Grow(ref this.frames, count);
        this.visits.AsSpan(0, count).Fill(-1);
        var row = this.rowWords;
        for (var node = 0; node < count; node++)
        {
            this.Seed(node, this.keys.AsSpan(node * row, row));
        }

        var (visited, open) = (0, 0);
        for (var root = 0; root < count; root++)
        {
            if (this.visits[root] < 0)
            {
                this.Walk(root, ref visited, ref open);
            }
        }
    }

    // A node's own facts in a row of rowWords words (Spread's seed, and each node a query with exclusions reaches, Without): a body view's local
    // keys and its classes as the solve left them, which hold those of every body it read, never a slot's.
    private void Seed(int node, Span<ulong> row)
    {
        if (node < this.NodeCount)
        {
            var store = this.Of(node);
            foreach (var key in store.Keys[this.Start(store, node).Keys..store[node].Keys])
            {
                row[key >> 6] |= 1UL << key;
            }
        }

        row[^1] |= this.classes[node];
    }

    // The depth-first walk of Spread from an unvisited root along the read graph, finishing each component once every component it reads
    // is finished.
    private void Walk(int root, ref int visited, ref int open)
    {
        var depth = 0;
        for (var next = root; next >= 0;)
        {
            this.visits[next] = this.lows[next] = visited++;
            this.members[open++] = next;
            this.frames[depth++] = (next, this.readHeads[next]);
            next = -1;
            while (depth > 0 && next < 0)
            {
                ref var frame = ref this.frames[depth - 1];
                if (frame.Edge < 0)
                {
                    this.Finish(frame.Node, --depth, ref open);
                    continue;
                }

                var read = this.reads[frame.Edge].Node;
                frame.Edge = this.reads[frame.Edge].Next;
                if (this.visits[read] < 0)
                {
                    next = read;
                }
                else if (this.visits[read] != int.MaxValue)
                {
                    this.lows[frame.Node] = Math.Min(this.lows[frame.Node], this.visits[read]); // Open: on this path's component.
                }
            }
        }
    }

    // A node whose reads are all walked: its parent's low lowered to its own and, at its component's root, the component's row, the union of
    // its members' seeds and of the row of each node they read (a finished component's, or a member's seed), written to every member.
    private void Finish(int node, int depth, ref int open)
    {
        if (depth > 0)
        {
            ref var parent = ref this.lows[this.frames[depth - 1].Node];
            parent = Math.Min(parent, this.lows[node]);
        }

        if (this.lows[node] != this.visits[node])
        {
            return;
        }

        var (row, end) = (this.rowWords, open);
        var union = this.keyScratch.AsSpan(0, row);
        union.Clear();
        int member;
        do
        {
            member = this.members[--open];
            _ = MirDataflow.Union(union, this.keys.AsSpan(member * row, row));
            for (var r = this.readHeads[member]; r >= 0; r = this.reads[r].Next)
            {
                _ = MirDataflow.Union(union, this.keys.AsSpan(this.reads[r].Node * row, row));
            }
        }
        while (member != node);

        foreach (var finished in this.members.AsSpan(open, end - open))
        {
            union.CopyTo(this.keys.AsSpan(finished * row, row));
            this.visits[finished] = int.MaxValue;
        }
    }
}
