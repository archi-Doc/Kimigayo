// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>SyntaxIds: each module numbers the nodes reachable from its root densely in pre-order at the start of
/// a pass that follows a parse or an edit, and a node outside the tree takes the next id at its first semantic write.</summary>
public partial class SyntaxIdTest
{
    // A struct with a synthesized constructor and formatting, so Binding synthesizes nodes, and a try over an Option, which synthesizes none.
    private const string Source =
        "struct Point\n    public var x: i32 = 1\n    public let y: i32 = 2\n" +
        "func source() -> i32? => .Some(1)\nfunc run() -> bool?\n    let n = try source()\n    return .Some(n == 1)\n" +
        "let p = Point.init()\nConsole.writeLine(\"\\(p.x) \\(p.y)\")\n_ = run()\n";

    // A computed Property, each use of which calls an accessor through nodes outside the tree.
    private const string Meter =
        "struct Meter\n    public var n: i32 = 1\n    public init() => ()\n    public computed doubled: i32\n" +
        "        get(self: ref/Self) -> i32 => self.n + self.n\n";

    [Fact]
    public void ReachableNodesAreNumberedDenselyInPreOrderAndDeterministically()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var again = MinimalEmissionTest.Analyze(Source);
        foreach (var (module, other) in new[] { (c.Kotonoha, again.Kotonoha), (c.Library.Kotonoha, again.Library.Kotonoha) })
        {
            var table = module.Syntax;
            AssertConsistent(table);
            Assert.Same(module.RootKoto, table.Nodes[1]);
            Assert.True(table.Count > table.ParsedCount, "Binding synthesized nodes outside the tree.");

            // Binding's own normalization may attach or detach nodes after numbering; every numbered node it leaves in place keeps its
            // pre-order position, and every id names a distinct node.
            var previous = 0;
            foreach (var node in PreOrder(module.RootKoto))
            {
                if (ReferenceEquals(node.SyntaxOwner, table) && node.SyntaxId <= table.ParsedCount)
                {
                    Assert.True(node.SyntaxId > previous);
                    previous = node.SyntaxId;
                }
            }

            Assert.Equal(table.Count, table.Nodes[1..].ToArray().Distinct(ReferenceEqualityComparer.Instance).Count());
            Assert.Equal(Shape(table), Shape(other.Syntax));
        }
    }

    [Fact]
    public void AWarmRebindKeepsEveryIdAndBindingsOwnEditsAreNoEdits()
    {
        var c = CompilationTestHelper.Parse(Source, "Program.kimi");
        var version = c.Kotonoha.Syntax.Version;
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));

        var table = c.Kotonoha.Syntax;
        Assert.Equal(version, table.Version);

        var ids = table.Nodes.ToArray();
        var library = c.Library.Kotonoha.Syntax.Nodes.ToArray();
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(version, table.Version);
        Assert.Equal(ids, table.Nodes.ToArray());
        Assert.Equal(library, c.Library.Kotonoha.Syntax.Nodes.ToArray());
        AssertConsistent(table);
    }

    [Fact]
    public void AnEditRenumbersItsModuleAndKeepsTheOrderOfNodesOutsideTheTree()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var table = c.Kotonoha.Syntax;
        var (version, libraryVersion) = (table.Version, c.Library.Kotonoha.Syntax.Version);
        var synthetic = table.Nodes[(table.ParsedCount + 1)..].ToArray();
        var statement = Statement(c, "p");
        var removed = PreOrder(statement);
        var replacement = Statement(CompilationTestHelper.Parse(Source, "Program.kimi"), "p");
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.All(PreOrder(replacement), x => Assert.True(x.SyntaxOwner is null && x.SyntaxId == 0));
        Assert.True(KotoHelper.Replace(statement.Parent!, statement, replacement));
        Assert.NotEqual(version, table.Version);
        Assert.Equal(libraryVersion, c.Library.Kotonoha.Syntax.Version);

        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        AssertConsistent(table);
        Assert.Equal(Enumerable.Range(1, table.ParsedCount), PreOrder(c.Kotonoha.RootKoto).Select(x => x.SyntaxId));
        Assert.All(removed, x => Assert.True(x.SyntaxOwner is null && x.SyntaxId == 0));

        // A node outside the tree keeps its id after the reachable range, in its earlier order; a derived node the walk now reaches,
        // such as the synthesized constructor, is numbered with the tree.
        var kept = synthetic.Where(x => x!.SyntaxId > table.ParsedCount).ToArray();
        Assert.NotEmpty(kept);
        Assert.True(kept.Length < synthetic.Length);
        Assert.All(synthetic, x => Assert.Same(table, x!.SyntaxOwner));
        Assert.Equal(Enumerable.Range(table.ParsedCount + 1, kept.Length), kept.Select(x => x!.SyntaxId));
    }

    [Fact]
    public void RemovingAnAttributeOrClearingAContainerIsAnEdit()
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var a: i32 = 1\n");
        var table = c.Kotonoha.Syntax;
        var version = table.Version;
        var structure = Assert.Single(c.Kotonoha.RootKoto.NestedContainers);
        var attribute = Assert.IsType<AttributeKoto>(structure.AttributeChain);
        Assert.Same(table, attribute.SyntaxOwner);
        Assert.True(structure.RemoveAttribute(attribute));
        Assert.Equal(version + 1, table.Version);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(attribute.SyntaxOwner is null && attribute.SyntaxId == 0);
        Assert.Equal(Enumerable.Range(1, table.ParsedCount), PreOrder(c.Kotonoha.RootKoto).Select(x => x.SyntaxId));

        c.Kotonoha.RootKoto.Clear();
        Assert.Equal(version + 2, table.Version);
        c.Bind();
        Assert.True(structure.SyntaxOwner is null && structure.SyntaxId == 0);
        Assert.Equal(Enumerable.Range(1, table.ParsedCount), PreOrder(c.Kotonoha.RootKoto).Select(x => x.SyntaxId));
    }

    [Fact]
    public void RenumberingMovesEachRowWithItsNode()
    {
        // A larger statement from the same module replaces one: the nodes after it take new ids and keep their rows; a parsed
        // node that left the tree loses its row. Renumbering drops its plan row, so
        // the plan rows are exactly those of the nodes that stay (the HIR publisher's rows, such as a number literal's Folded, included).
        var c = MinimalEmissionTest.Analyze(Source + "let replacement = (1 + 2) * 3\n");
        var table = c.Kotonoha.Syntax;
        var statement = Statement(c, "p");
        var removed = new HashSet<Koto>(PreOrder(statement), ReferenceEqualityComparer.Instance);
        var donor = Statement(c, "replacement");
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        Assert.True(KotoHelper.Replace(statement.Parent!, statement, donor));
        var nodes = table.Nodes[1..].ToArray().Select(x => x!).ToArray();
        var (facts, ids) = (nodes.Select(Facts).ToArray(), nodes.Select(x => x.SyntaxId).ToArray());
        Assert.NotEqual(default, Facts(statement));
        Assert.NotEqual(default, Facts(donor));
        Assert.Contains(removed, x => !HirTables.PlanOf(x).Equals(default(PlanRow)));
        Assert.Contains(Enumerable.Range(0, nodes.Length), i => !facts[i].Plan.Equals(default(PlanRow)) && !removed.Contains(nodes[i]));
        var rows = nodes.Select(static x => HirTables.In(x.SyntaxOwner!).PlanIndexes[x.SyntaxId] != 0).ToArray();

        Assert.True(table.Number(c.Kotonoha.RootKoto, table.Module)); // Syntax publishes the renumbering; HirTables moves the rows.
        HirTables.Renumber(table);
        AssertConsistent(table);
        var reachable = new HashSet<Koto>(PreOrder(c.Kotonoha.RootKoto), ReferenceEqualityComparer.Instance);
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].SyntaxOwner is null)
            {
                Assert.DoesNotContain(nodes[i], reachable);
                Assert.Equal(default, Facts(nodes[i]));
            }
            else
            {
                Assert.Same(table, nodes[i].SyntaxOwner);
                Assert.Equal(facts[i], Facts(nodes[i]));
            }
        }

        Assert.All(removed, x => Assert.Null(x.SyntaxOwner));
        var transplanted = PreOrder(donor);
        Assert.All(transplanted, x => Assert.Same(table, x.SyntaxOwner));
        Assert.Contains(Enumerable.Range(0, nodes.Length), i => reachable.Contains(nodes[i]) && !transplanted.Contains(nodes[i]) && nodes[i].SyntaxId != ids[i]);
        Assert.Equal(Enumerable.Range(0, nodes.Length).Count(i => rows[i] && !removed.Contains(nodes[i])), HirTables.In(table).PlanCount);
    }

    // Review B4 (R7-Y4 s2; F's Y4-3): an id a table gives outside a numbering comes with its row, SourceRef.Of's too, so nodes synthesized
    // after numbering and given only a SourceRef read the default row, past the table's capacity at the numbering as well.
    [Fact]
    public void ANodeGivenOnlyASourceRefReadsTheDefaultRow()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var table = c.Kotonoha.Syntax;
        var capacity = table.Capacity;
        var nodes = Enumerable.Range(0, capacity - table.Count + 1).Select(_ => new CodeBlockKoto(c.Kotonoha.RootKoto.CodeContext)).ToArray();
        Assert.All(nodes, x => Assert.Equal(table.Module, SourceRef.Of(x).Module));
        Assert.True(table.Capacity > capacity);
        Assert.All(nodes, x => Assert.Equal((default(BindingState), true), (HirTables.State(x), HirTables.PlanOf(x).Equals(default(PlanRow)))));
    }

    // A numbering leaves room beside the tree for an eighth as many nodes, so the few that a Bind gives an id outside the tree (here a
    // Property's accessor call) grow no column: each keeps the length the numbering gave it.
    [Fact]
    public void ANumberingLeavesRoomForAnEighthOfItsNodesOutsideTheTree()
    {
        var c = CompilationTestHelper.Parse(
            Meter + "func read(m: ref/Meter) -> i32 => m.doubled\n" +
            "func sum(a: i32, b: i32, c: i32) -> i32\n    let x = a + b\n    let y = b + c\n    let z = a + c\n    return x + y + z\n",
            "Hello.kimi");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var table = c.Kotonoha.Syntax;
        var room = table.ParsedCount >> 3;
        Assert.InRange(table.Count - table.ParsedCount, 1, room);
        Assert.Equal(table.ParsedCount + room + 1, table.Capacity);
        Assert.Equal(table.Capacity, HirTables.In(table).States.Length);
    }

    // Nodes beyond that room grow the table and its columns by a quarter of the ids, here twice in one pass (each `m.doubled += 1`
    // makes several); every id still names its node, and a warm rebind takes no id and allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ABindThatOutgrowsItsRoomTwiceKeepsEveryId()
    {
        var c = CompilationTestHelper.Parse(
            Meter + "        set(self: uniq/Self, value: i32) -> () => self.n = value\nfunc run()\n    var m = Meter.init()\n" +
            string.Concat(Enumerable.Repeat("    m.doubled += 1\n", 24)),
            "Hello.kimi");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var table = c.Kotonoha.Syntax;
        var first = table.ParsedCount + (table.ParsedCount >> 3) + 1;
        var second = first + (first >> 2);
        Assert.InRange(table.Count, second, second + (second >> 2) - 1);
        Assert.Equal(second + (second >> 2), table.Capacity);
        Assert.Equal(table.Capacity, HirTables.In(table).States.Length);
        AssertConsistent(table);
        var count = table.Count;
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.Equal(count, table.Count);
    }

    // Review B1 (R7-Y4 s2; F's Y4-3): a module's HIR store lives exactly as long as its SyntaxTable, and so do the table's ids: a
    // deserialized module starts an empty table and store, a node kept across it (as a configured alias is) loses its old id and
    // takes one in the new table with the default row, and the module binds as a fresh compilation of the same source.
    [Fact]
    public void ADeserializedModuleEndsItsTablesIdsAndRows()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var kept = new CodeBlockKoto(c.Kotonoha.RootKoto.CodeContext);
        _ = SourceRef.Of(kept);
        var (old, oldCount) = (c.Kotonoha.Syntax, c.Kotonoha.Syntax.Count);
        c.Kotonoha.OnDeserialized(c);
        Assert.True(kept.SyntaxOwner is null && kept.SyntaxId == 0);
        Assert.Equal(oldCount, old.Count);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        _ = SourceRef.Of(kept);
        Assert.Same(c.Kotonoha.Syntax, kept.SyntaxOwner);
        Assert.Equal(default, HirTables.State(kept));
        var fresh = MinimalEmissionTest.Analyze(Source);
        Assert.Equal(fresh.Kotonoha.Syntax.ParsedCount, c.Kotonoha.Syntax.ParsedCount);
        Assert.Equal(PreOrder(fresh.Kotonoha.RootKoto).Select(HirTables.State), PreOrder(c.Kotonoha.RootKoto).Select(HirTables.State));
    }

    [Fact]
    public void ATransplantedSubtreeIsRehomedToTheModuleThatHoldsIt()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var donorCompilation = MinimalEmissionTest.Analyze(Source);
        var donorTable = donorCompilation.Kotonoha.Syntax;
        var donor = Statement(donorCompilation, "p");
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        var donorIds = PreOrder(donor).Select(x => x.SyntaxId).ToArray();
        Assert.All(PreOrder(donor), x => Assert.Same(donorTable, x.SyntaxOwner));

        var statement = Statement(c, "p");
        Assert.True(KotoHelper.Replace(statement.Parent!, statement, donor));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));

        // The tree that holds the subtree numbers it as one pre-order range; the donor's table keeps an entry that no longer names
        // its owner.
        var table = c.Kotonoha.Syntax;
        AssertConsistent(table);
        var subtree = PreOrder(donor);
        Assert.All(subtree, x => Assert.Same(table, x.SyntaxOwner));
        Assert.Equal(Enumerable.Range(donor.SyntaxId, subtree.Count), subtree.Select(x => x.SyntaxId));
        Assert.True(donor.SyntaxId + subtree.Count - 1 <= table.ParsedCount);
        Assert.Same(donor, donorTable.Nodes[donorIds[0]]);
        AssertConsistent(donorTable);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        var (count, libraryCount) = (c.Kotonoha.Syntax.Count, c.Library.Kotonoha.Syntax.Count);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.Equal((count, libraryCount), (c.Kotonoha.Syntax.Count, c.Library.Kotonoha.Syntax.Count));
    }

    // Every id of the table names a node the table owns under that id; a node another table took over keeps a stale entry.
    private static void AssertConsistent(SyntaxTable table)
    {
        Assert.True(table.ParsedCount <= table.Count);
        Assert.Null(table.Nodes[0]);
        for (var id = 1; id <= table.Count; id++)
        {
            var node = table.Nodes[id];
            Assert.NotNull(node);
            Assert.True(!ReferenceEquals(node.SyntaxOwner, table) || node.SyntaxId == id, $"Id {id} names a node numbered {node.SyntaxId}.");
        }
    }

    private static (BindingState State, BindingRequirement Failure, object? Meaning, BindingSymbol? Symbol, BoundType? Erased, PlanRow Plan) Facts(Koto node)
        => (node.StateOf(), node.FailureOf(), (object?)node.TypeOf() ?? node.OriginOf(), node.SymbolOf(), node.ErasedTypeOf(), HirTables.PlanOf(node));

    private static string[] Shape(SyntaxTable table)
    {
        var shape = new string[table.Count + 1];
        for (var id = 1; id <= table.Count; id++)
        {
            var node = table.Nodes[id]!;
            shape[id] = $"{node.Akind} {node.Span.Start}+{node.Span.Length} {node.Parent?.SyntaxId}";
        }

        return shape;
    }

    private static FieldKoto Statement(Compilation c, string name)
        => c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FieldKoto>().Single(x => x.NameKoto.IdentifierName == name);

    private static List<Koto> PreOrder(Koto root)
    {
        var walk = new Walk();
        walk.Visit(root);
        return walk.Nodes;
    }

    private sealed class Walk : KotoVisitor
    {
        public List<Koto> Nodes { get; } = new();

        public override void Visit(Koto node)
        {
            this.Nodes.Add(node);
            base.Visit(node);
        }
    }
}
