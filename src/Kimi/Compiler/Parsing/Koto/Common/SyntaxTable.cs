// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns module-local dense syntax identity and semantic-column capacity.
// Input: parsed children and Binding's synthetic nodes. Output: SyntaxIds, their capacity and each renumbering's previous ids.
// Parsed nodes use pre-order ids; zero means no node; a renumbering publishes each id's previous id in this table (PreviousIds), by
// which Binding moves only this module's semantic rows with their nodes (DECISIONS R7-M244).
// A module's ordinal is its position among the source modules; the Kimi library's is LibraryModule in every compilation, above them all,
// given when its table is created (ForLibrary), so its sources parse under the library mark (IsLibrary).
// A compilation has at most LibraryModule source modules (IMPL A.4): Compilation.PrepareModules refuses more before one is numbered.
// A frozen table (the library's from its freeze, PLAN G949 S1-1: Frozen) is never written again: every writer of its ids, numbering
// and HIR rows checks EnsureWritable at its entry and throws the internal-invariant form (InternalInvariant_Kd). Before it is frozen the
// library's nodes and documents fill every field a reader would fill on first read (CompleteLazyFields; PLAN G1072), so a frozen node
// holds no lazily filled field and no read after the freeze writes one (DECISIONS R8-M55).
// Must not decide Binding facts or let consumers assign independent ids.

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Numbers the syntax of one module with dense <see cref="Koto.SyntaxId"/> values, the keys of its semantic tables: the nodes
/// reachable from the module root hold 1 to <see cref="ParsedCount"/> in the pre-order of <see cref="Koto.VisitChildren"/>, and a
/// node outside that tree, such as one Binding synthesizes, takes the next id at its first semantic write (<see cref="EnsureId"/>).
/// Id 0 is no node.
/// </summary>
/// <remarks>
/// Binding numbers the tree at the start of a pass, and only when <see cref="Version"/> changed: parsing into the module and
/// every edit outside Binding change it, Binding's own normalization does not, so a warm rebind keeps every id. Renumbering keeps
/// the ids of nodes outside the tree after the reachable range in their relative order and clears the id of a parsed node that
/// left the tree; an id the table owns always names its node. Attachment clears foreign ids before numbering.
/// A row keyed by an id moves with its node within this table only, by <see cref="PreviousIds"/>; another module's facts and plans
/// are rebuilt by Binding.
/// </remarks>
public sealed class SyntaxTable
{
    /// <summary>The <see cref="Module"/> of the Kimi library in every compilation: a fixed ordinal above every source module's, so a
    /// library <see cref="SourceRef"/> does not depend on the program's module count (<see cref="SourceRef.IsLibrary"/>).</summary>
    public const ushort LibraryModule = ushort.MaxValue;

    private static readonly Koto?[] Unnumbered = new Koto?[1];
    private static readonly int[] NoPreviousIds = new int[1];
    private Koto?[] nodes = Unnumbered;
    private int[] previousIds = NoPreviousIds;
    private Numbering? numbering;
    private int numberedVersion;
    private int numberedCount;

    /// <summary>Initializes a new instance of the <see cref="SyntaxTable"/> class.</summary>
    /// <param name="kotonoha">The module whose syntax the table numbers.</param>
    internal SyntaxTable(Kotonoha kotonoha) => this.Kotonoha = kotonoha;

    /// <summary>Gets the version of the module's syntax; it changes with every parse into the module and every edit outside Binding.</summary>
    public int Version { get; private set; } = 1;

    /// <summary>Gets the number of nodes the latest numbering reached from the root; they hold ids 1 to this count.</summary>
    public int ParsedCount { get; private set; }

    /// <summary>Gets the number of ids in use, the ids of nodes outside the tree included.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the module's ordinal in its compilation, which a <see cref="SourceRef"/> names: a source module's position, or
    /// <see cref="LibraryModule"/>, which the library's table holds from its creation (<see cref="ForLibrary"/>), before it is parsed.</summary>
    public ushort Module { get; private set; }

    /// <summary>Gets the node of each id from 0 (no node) to <see cref="Count"/>. A node that another module took over keeps its
    /// entry here, but its <see cref="Koto.SyntaxOwner"/> names that module's table.</summary>
    public ReadOnlySpan<Koto?> Nodes => this.nodes.AsSpan(0, this.Count + 1);

    /// <summary>Gets a value indicating whether this is the Kimi library's table, the one syntax-side test of a library source
    /// (SPEC 6.7: the implementation Attributes are recognized only there). A source module's table never is.</summary>
    internal bool IsLibrary => this.Module == LibraryModule;

    /// <summary>Gets a value indicating whether the table is frozen: the library's from its freeze (PLAN G949 S1-1, FreezeLibrary), after
    /// which no step writes it; a fact a later pass makes at one of its nodes is that pass's (Binding's OriginAtomRows).</summary>
    internal bool Frozen { get; private set; }

    /// <summary>Gets the module whose syntax the table numbers, which holds the module's rows keyed by its ids
    /// (<see cref="Kotonoha.Hir"/>).</summary>
    internal Kotonoha Kotonoha { get; }

    /// <summary>Gets the number of ids the table has room for, id 0 included: a holder of rows keyed by id sizes its columns to it
    /// when an id is beyond them.</summary>
    internal int Capacity => this.nodes.Length;

    /// <summary>Gets the previous id of each id from 0 to <see cref="Count"/> at the latest numbering: the id its node held in this table
    /// before that numbering, or 0 when it held none here (a node new here or taken over from another module). It is the renumbering a
    /// holder of rows keyed by id applies (Binding, to its HIR rows), valid until the next numbering.</summary>
    internal ReadOnlySpan<int> PreviousIds => this.previousIds.AsSpan(0, this.numberedCount + 1);

    /// <summary>Creates the Kimi library's table, numbered <see cref="LibraryModule"/> before its sources are parsed
    /// (<see cref="Kotonoha.ForKimiLibrary"/>).</summary>
    /// <param name="kotonoha">The library's module.</param>
    /// <returns>The table.</returns>
    internal static SyntaxTable ForLibrary(Kotonoha kotonoha) => new(kotonoha) { Module = LibraryModule };

    /// <summary>Gets the id of a node, giving a node without one the next id of its module's table.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The id in <see cref="Koto.SyntaxOwner"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int EnsureId(Koto node)
    {
        if (!ReferenceEquals(node.SyntaxOwner, node.Kotonoha.Syntax))
        {
            node.Kotonoha.Syntax.Allocate(node);
        }

        return node.SyntaxId;
    }

    /// <summary>Freezes the table (PLAN G949 S1-1: the library's, at its freeze).</summary>
    internal void Freeze() => this.Frozen = true;

    /// <summary>Fills every lazily filled field of the table's nodes and of the documents they name (PLAN G1072: the library's, at the end
    /// of its pass, before the freeze counts its records), each by its owner (<see cref="Koto.CompleteLazyFields"/>,
    /// <see cref="SourceDocument.CompleteLazyFields"/>), so no reader after the freeze writes a frozen node or document.</summary>
    internal void CompleteLazyFields()
    {
        foreach (var node in this.Nodes)
        {
            if (node is not null)
            {
                node.CompleteLazyFields();
                node.CodeContext.SourceDocument?.CompleteLazyFields();
            }
        }
    }

    /// <summary>Refuses a write to a frozen table (PLAN G949 S1-1, s11-design 3.1): every writer of the table, its ids, its numbering
    /// and its HIR rows, checks it at its entry, so a write after the freeze is the internal-invariant form, which the compilation reports
    /// as InternalInvariant_Kd; no recovery.</summary>
    /// <param name="writer">The writer, which the message names.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EnsureWritable(string writer)
    {
        if (this.Frozen)
        {
            Refuse(writer);
        }
    }

    /// <summary>Records that the module's syntax changed, so the next pass renumbers it. A frozen table refuses it, so it is never
    /// renumbered again (<see cref="Number"/> returns at its unchanged version).</summary>
    internal void Edit()
    {
        this.EnsureWritable(nameof(this.Edit));
        this.Version++;
    }

    /// <summary>Clears the id of every node the table holds and owns, when its module replaces it
    /// (<see cref="Kotonoha.OnDeserialized"/>): the table's ids, and the rows keyed by them, end with it, so a node kept across the replacement
    /// (a configured alias) takes an id in the new table at its next semantic write or reference (<see cref="EnsureId"/>), as a node another module held does.</summary>
    internal void ClearIds()
    {
        this.EnsureWritable(nameof(this.ClearIds));
        foreach (var node in this.Nodes)
        {
            if (node is not null && ReferenceEquals(node.SyntaxOwner, this))
            {
                node.SyntaxOwner = null;
                node.SyntaxId = 0;
            }
        }
    }

    /// <summary>Gives a node the next id, growing the table's <see cref="Capacity"/> when the id reaches it.</summary>
    /// <param name="node">A node without an id, or one the current numbering has not reached.</param>
    internal void Allocate(Koto node)
    {
        this.EnsureWritable(nameof(this.Allocate));
        var id = ++this.Count;
        if (id == this.nodes.Length)
        {
            Array.Resize(ref this.nodes, Math.Max(64, id + (id >> 2)));
        }

        this.nodes[id] = node;
        node.SyntaxOwner = this;
        node.SyntaxId = id;
    }

    /// <summary>Numbers the tree under the module root when the syntax changed since the latest numbering, and publishes each id's
    /// previous id (<see cref="PreviousIds"/>).</summary>
    /// <param name="root">The module root.</param>
    /// <param name="module">The module's ordinal; the library's table is numbered only as <see cref="LibraryModule"/>.</param>
    /// <returns>Whether the table was renumbered.</returns>
    internal bool Number(Koto root, ushort module)
    {
        if (this.IsLibrary != (module == LibraryModule))
        {
            throw new InvalidOperationException($"A table marked {this.Module} was numbered as module {module} (InternalInvariant; R8-G1).");
        }

        this.Module = module;
        if (this.numberedVersion == this.Version)
        {
            return false;
        }

        this.numberedVersion = this.Version;
        var (previous, previousCount, previousParsed) = (this.nodes, this.Count, this.ParsedCount);
        var count = (this.numbering ??= new(this)).Run(root, previousCount, previousCount - previousParsed);
        this.Count = this.ParsedCount = count;
        for (var id = 1; id <= previousCount; id++)
        {
            var node = previous[id]!;
            if (!ReferenceEquals(node.SyntaxOwner, this) || (node.SyntaxId <= count && ReferenceEquals(this.nodes[node.SyntaxId], node)))
            {
                continue; // Taken over by another module, or reached by the walk.
            }

            if (id > previousParsed)
            {
                this.Allocate(node);
                this.previousIds[node.SyntaxId] = id;
            }
            else
            {
                node.SyntaxOwner = null; // Its row is dropped.
                node.SyntaxId = 0;
            }
        }

        this.numberedCount = this.Count;
        return true;
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Refuse(string writer) => throw new InvalidOperationException($"{writer} wrote the frozen library table (InternalInvariant; PLAN G949 S1-1).");

    private readonly record struct Walked(Koto Node, SyntaxTable? Owner, int Id);

    private sealed class Numbering(SyntaxTable table) : KotoVisitor
    {
        private Walked[] walked = [];
        private int count;

        public override void Visit(Koto node)
        {
            if (ReferenceEquals(node.SyntaxOwner, table) && node.SyntaxId <= this.count && ReferenceEquals(this.walked[node.SyntaxId].Node, node))
            {
                return; // A node that two slots hold keeps the id of its first visit.
            }

            if (++this.count == this.walked.Length)
            {
                var larger = ArrayPool<Walked>.Shared.Rent(this.count * 2);
                this.walked.CopyTo(larger, 0);
                this.Release();
                this.walked = larger;
            }

            this.walked[this.count] = new(node, node.SyntaxOwner, node.SyntaxId);
            node.SyntaxOwner = table;
            node.SyntaxId = this.count;
            node.VisitChildren(this);
        }

        // The walk fills a pooled buffer, so the table keeps one array of nodes: the tree, then room for the nodes outside it (as many as
        // before, and at least an eighth of the tree, so that the first ones do not grow every column keyed by an id), and
        // one of previous ids, reused while it is large enough. A node's previous id is kept only within this table: foreign semantic
        // state cannot cross a module boundary.
        internal int Run(Koto root, int previousCount, int room)
        {
            this.walked = ArrayPool<Walked>.Shared.Rent(Math.Max(256, previousCount + 1));
            this.count = 0;
            this.Visit(root);
            var nodes = new Koto?[this.count + Math.Max(room, this.count >> 3) + 1];
            if (table.previousIds.Length < nodes.Length)
            {
                table.previousIds = new int[nodes.Length];
            }

            for (var id = 1; id <= this.count; id++)
            {
                var (node, owner, previous) = this.walked[id];
                nodes[id] = node;
                table.previousIds[id] = ReferenceEquals(owner, table) ? previous : 0;
            }

            table.nodes = nodes;
            this.Release();
            this.walked = [];
            return this.count;
        }

        private void Release()
        {
            this.walked.AsSpan(0, Math.Min(this.count + 1, this.walked.Length)).Clear();
            ArrayPool<Walked>.Shared.Return(this.walked);
        }
    }
}
