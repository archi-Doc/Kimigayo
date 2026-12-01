// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A5's exact lent positions (Z5-F; SPEC 15.6.3, 15.6 Addresses, 5.7 Reading a Field through a dereference; MirBorrows.Lent):
/// a read through a dereference denotes the storage the borrow that formed the reference lent, a root and steps past no dereference,
/// found through the reference's one store, whole Copies and a Tuple's or fixed array's operands, and none where no one borrow forms it.
/// No public layer reads the fact yet (Z5-R1 does), so the rows read it after A5's run of the body.</summary>
public sealed partial class MirBorrowsTest
{
    // F's Packet (data .0, pair .1, arr .2, nest .3), Cell (Some case 0, Two case 1), Outer and Duo, and Mixed2 (mix .0) and Arr2.
    private const string LentShapes = """
        func usep(p: raw/u8) => ()
        struct Packet
            internal var data: raw/u8 during self
            internal var pair: (raw/u8 during self, i32)
            internal var arr: [2 of raw/u8 during self]
            internal var nest: ((raw/u8 during self, i32), i32)
            public init()
                self.data = null
                self.pair = (null, 0)
                self.arr = [null, null]
                self.nest = ((null, 1), 2)
        enum Cell
            Some(raw/u8 during self)
            Two((raw/u8 during self, i32))
            None
        struct Mixed2
            internal var mix: (raw/u8 during self, raw/u8)
            public init() => self.mix = (null, null)
        struct Outer
            internal var inner: Packet
            public init() => self.inner = Packet.init()
        struct Duo
            internal var duo: (Packet, i32)
            public init() => self.duo = (Packet.init(), 1)
        struct Arr2
            internal var ps: [2 of Packet]
            public init() => self.ps = [Packet.init(), Packet.init()]

        """;

    // A call whose result keeps its argument's Origin, so a read through the result has no closed lent position (G1301's class 1).
    private const string PickR = "func pickR(r: ref/(raw/u8, i32)) -> ref/(raw/u8, i32) during r => r\n";

    // A loop condition the body cannot decide, for the store-cycle rows.
    private const string Cond = "func cond() -> bool => true\n";

    // A struct holding a `during self` layer that reaches itself through an owning handle (SPEC 6.2 permits it), for the store-cycle rows
    // whose cycle runs through a payload (G1301 U1d: cyo, cyov, cyw, cyoqr).
    private const string CycleNode = "struct Node\n    internal var data: raw/u8 during self\n    internal var next: obj/Node\n";

    // The read's Place, as the row writes it (the body's local names, `_n` for a temp), and the positions A5 publishes for every Place of
    // that text the body's statements use ("none": an open one or none; `|` between, a local stored more than once forking at its key),
    // each body line indented under `func f(fresh: raw/u8)`, `|` separating lines.
    [Theory]
    [InlineData("t6a", "let b = Packet.init()|let e: (raw/u8, i32) = (null, 0)|let r = b@ref|let t = (e@ref, r@follow.pair@ref)|let x = t.1@follow.0", "", "(*t.1).0", "b.1.0")]
    [InlineData("t5a", "let b = Packet.init()|let d = Packet.init()|let rd = d@ref|let t = (b.pair@ref, rd@follow.pair@ref)|let x = t.1@follow.0", "", "(*t.1).0", "d.1.0")]
    [InlineData("t5c", "let b = Packet.init()|let d = Packet.init()|let t = (b.pair@ref, d.pair@ref)|let x = t.1@follow.0", "", "(*t.1).0", "d.1.0")]
    [InlineData("c3", "let b = Packet.init()|let d = Packet.init()|let t = (b.pair@ref, d.pair@ref)|let s = t.1|let x = s@follow.0", "", "(*s).0", "d.1.0")]
    [InlineData("a06t", "let c = Cell.Two((null, 1))|let p: raw/u8 = match c@ref|    Cell.Two(let t) => t@follow.0|    Cell.Some(let q) => q@follow|    Cell.None => null", "", "(*t).0", "(c as 1).0.0")]
    [InlineData("a06q", "let c = Cell.Two((null, 1))|let p: raw/u8 = match c@ref|    Cell.Two(let t) => t@follow.0|    Cell.Some(let q) => q@follow|    Cell.None => null", "", "(*q)", "(c as 0).0")]
    [InlineData("a14", "let b = Mixed2.init()|let r = b.mix@ref|let q = r@follow.1@ref|let y = q@follow", "", "(*q)", "b.0.1")]
    [InlineData("a02", "let b = Packet.init()|let r = b.pair@ref|let x = r@follow.0", "", "(*r).0", "b.1.0")]
    [InlineData("a20", "let b = Packet.init()|let r = b.pair@ref|let r2 = r|let x = r2@follow.0", "", "(*r2).0", "b.1.0")]
    [InlineData("a21", "let b = Packet.init()|let r = b.pair@ref|let q = r@follow@ref|let x = q@follow.0", "", "(*q).0", "b.1.0")]
    [InlineData("a17", "let b = Packet.init()|let p = b.pair@raw|unsafe|    let q = (*p).0@raw|    let x = *q|    usep(x)", "", "(*q)", "b.1.0")]
    [InlineData("t3a", "let b = Packet.init()|let r = b@ref|let p = r@follow.pair@raw|unsafe|    let x = (*p).0|    usep(x)", "", "(*p).0", "b.1.0")]
    [InlineData("t4b", "let b = Packet.init()|let n: i32 = 1|let t = (n@ref, b.pair@raw)|unsafe|    let x = (*t.1).0|    usep(x)", "", "(*t.1).0", "b.1.0")]
    [InlineData("t1a", "var b = Packet.init()|let r = b@uniq|let w = r.pair@uniq|let q = w@follow.0@uniq|let x = q@follow", "", "(*q)", "b.1.0")]
    [InlineData("a05", "let b = Packet.init()|let x: raw/u8 = match b.pair|    (let p, _) => p@follow", "", "(*p)", "b.1.0")]
    [InlineData("d6", "let n: i32 = 1|let m: i32 = 2|let a: [2 of ref/i32] = [n@ref, m@ref]|let x = a[1]@follow", "", "(*a[1])", "m")]
    [InlineData("d7", "let n: i32 = 1|let m: i32 = 2|let a: [2 of ref/i32] = [n@ref, m@ref]|var i: isize = 1|let x = a[i]@follow", "", "(*a[_])", "m|n")]
    [InlineData("d16", "let b = Packet.init()|let d = Packet.init()|let n: i32 = 1|var t = (n@ref, b.pair@raw)|let p = t@raw|unsafe|    (*p).1 = d.pair@raw|    let x = (*t.1).0|    usep(x)", "", "(*t.1).0", "none")]
    [InlineData("a04", "let b = Packet.init()|let s = b.arr.slice()|let x = s[0]", "", "s[_]", "none")]
    [InlineData("pa", "let b = Packet.init()|let x = g(b@ref)", "func g(r: ref/Packet) -> raw/u8 => r@follow.pair.0\n", "(*r).1.0", "none")]
    [InlineData("tw", "let b = Packet.init()|let d = Packet.init()|var r = b@ref|r = d@ref|let x = r@follow.pair.0", "", "(*r).1.0", "b.1.0|d.1.0")]
    [InlineData("pt", "let b = Packet.init()|let d = Packet.init()|var t = (b.pair@ref, d.pair@ref)|t.1 = b.pair@ref|let x = t.1@follow.0", "", "(*t.1).0", "none")]
    [InlineData("cy1e", "let b = Packet.init()|let d = Packet.init()|var r = b.pair@ref|var s = d.pair@ref|while cond()|    let t = r|    r = s|    s = t|let n = r@follow.0|usep(n)|let y = s@follow.0", Cond, "(*s).0", "b.1.0|d.1.0|none")]
    [InlineData("cy1f", "let b = Packet.init()|let d = Packet.init()|var r = b.pair@ref|var s = d.pair@ref|while cond()|    let t = r|    r = s|    s = t|let n = s@follow.0|usep(n)|let y = r@follow.0", Cond, "(*r).0", "b.1.0|d.1.0|none")]
    [InlineData("cyr", "let b = Packet.init()|let d = Packet.init()|var p = b.pair@ref|var q = d.pair@ref|while cond()|    let t1 = p@follow@ref|    let t2 = q@follow@ref|    let y2 = t2@follow.0|    usep(y2)|    let y1 = t1@follow.0|    usep(y1)|    p = t2|    q = t1", Cond, "(*t1).0", "b.1.0|d.1.0|none")]
    public void AReadThroughADereferenceIsPlacedByItsLender(string id, string lines, string declarations, string read, string position)
    {
        var function = id == "pa" ? "g" : "f";
        var source = LentShapes + declarations + "func f(fresh: raw/u8)\n" + string.Concat(lines.Split('|').Select(static x => "    " + x + "\n"));
        Assert.Equal(position, string.Join("|", LentPositions(source, function, read).Positions));
    }

    // G1301 U1d (its design section 3, Store cycles; Revision 2d R2, Revision 2e C2): borrows stored from one another round a loop through
    // an owning handle's payload keep their own spans, so y, read through q, lists q's store outside the cycle and the open candidates (p's
    // store from the parameter, and the paths round the cycle), not the store p's own span lists, which one span shared by the cycle would
    // add (cyoqr, V: nothing moves or writes).
    [Fact]
    public void ACycleOfBorrowsThroughAPayloadKeepsEachMembersOwnLenders()
    {
        var source = LentShapes + CycleNode + """
            func cyoqr(c: bool, r: ref/Node, k: obj/Node)
                var p = r
                var q = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = p@follow.next@follow@ref
                let x = p@follow.data
                let y = q@follow.data
                usep(x)
                usep(y)

            """;
        Assert.Equal("(*k).0|none", string.Join("|", LentPositions(source, "cyoqr", "(*q).0").Positions));
    }

    // G1301 U1 (its design section 5): A5's keys, forks, rows and their index allocate nothing on a program it checked before: a local
    // stored twice and read after the join, and a Tuple replaced whole and read through its element.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRunOverForkedKeysAllocatesNothing()
    {
        var c = MirBuildTest.Compile(LentShapes + "func f(fresh: raw/u8, c: bool)\n    let b = Packet.init()\n    let d = Packet.init()\n" +
            "    var r = b.pair@ref\n    if c\n        r = d.pair@ref\n    usep(r@follow.0)\n    var t = (b.pair@ref, d.pair@ref)\n" +
            "    t = (d.pair@ref, b.pair@ref)\n    usep(t.1@follow.0)\n");
        var program = c.BuildMir();
        var stratum = new Stratum(c.Types);
        Assert.Equal(0, AllocationMeasurement.Measure(() => stratum.Run(program)));
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Subject.Module == 0);
    }

    // A program whose body Copies a borrow of b.pair n times, each Copy from the one before and read through right after it is made
    // (CallableRegionScalingTest.PlacedReadsAreLinearInACopyChain).
    internal static string LentChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    let r0 = b.pair@ref\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let r{i} = r{i - 1}\n    usep(r{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body stores a borrow of b.pair in r n + 1 times and reads through r after each later store: r's key forks n + 1
    // ways (CallableRegionScalingTest.StoredReadsScaleWithTheDenseTerm).
    internal static string StoredChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    var r = b.pair@ref\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append("    r = b.pair@ref\n    usep(r@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body borrows b as r0 and Copies r_(k-1) to r_k for k < n, then round a loop stores each r_k from r_(k+1) and the
    // last from r0's old value, and reads through each after the loop: an n-member store cycle read at each member
    // (CallableRegionScalingTest.StoreCyclesScaleWithTheDenseTerm).
    internal static string StoredCycle(int n)
    {
        var text = new StringBuilder(LentShapes).Append(Cond).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    var r0 = b@ref\n");
        for (var i = 1; i < n; i++)
        {
            text.Append($"    var r{i} = r{i - 1}\n");
        }

        text.Append("    while cond()\n        let t = r0\n");
        for (var i = 0; i < n - 1; i++)
        {
            text.Append($"        r{i} = r{i + 1}\n");
        }

        text.Append($"        r{n - 1} = t\n");
        for (var i = 0; i < n; i++)
        {
            text.Append($"    usep(r{i}@follow.pair.0)\n");
        }

        return text.ToString();
    }

    // A program whose body stores a borrow of b.pair in h n times, then n times Copies h to a local that a branch may store a borrow of
    // e.pair in, read through after the join: each local's key forks to h's key, a hub of n stores
    // (CallableRegionScalingTest.ForksThroughAHubScaleWithTheDenseTerm).
    internal static string StoredHub(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, c: bool)\n    let b = Packet.init()\n    let e = Packet.init()\n")
            .Append("    var h = b.pair@ref\n").Append(string.Concat(Enumerable.Repeat("    h = b.pair@ref\n", n - 1)));
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    var y{i} = h\n    if c\n        y{i} = e.pair@ref\n    usep(y{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body borrows b.pair as p0, then n times borrows p_(k-1) as q_k and Copies p_k out of q_k's referent, each read
    // through right after it is made: p_k's key continues past q_k's Deref to p_(k-1)'s
    // (CallableRegionScalingTest.RefDerefChainsScaleWithTheDenseTerm).
    internal static string RefDerefChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n    let p0 = b.pair@ref\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    let q{k} = p{k - 1}@ref\n    let p{k} = q{k}@follow\n    usep(p{k}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body makes a0 the borrows of b.pair and d.pair, then n times a_k of a_(k-1)'s element at a runtime index twice,
    // read through a_n's element at that index: each key forks over its operands, one key
    // (CallableRegionScalingTest.IndexChainsScaleWithTheDenseTerm).
    internal static string IndexChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, i: isize)\n    let b = Packet.init()\n    let d = Packet.init()\n")
            .Append("    let a0: [2 of ref/(raw/u8, i32)] = [b.pair@ref, d.pair@ref]\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    let a{k}: [2 of ref/(raw/u8, i32)] = [a{k - 1}[i], a{k - 1}[i]]\n");
        }

        return text.Append($"    usep(a{n}[i]@follow.0)\n").ToString();
    }

    // A program whose body makes t0 a Tuple of a borrow of b.pair, then n times stores in t_k a Tuple of t_(k-1)'s element, again on a
    // branch, read through t_n's element: each key forks over its two stores to one key
    // (CallableRegionScalingTest.TupleChainsScaleWithTheDenseTerm).
    internal static string TupleChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8, c: bool)\n    let b = Packet.init()\n    let t0 = (b.pair@ref, 0)\n");
        for (var k = 1; k <= n; k++)
        {
            text.Append($"    var t{k} = (t{k - 1}.0, {k})\n    if c\n        t{k} = (t{k - 1}.0, {k})\n");
        }

        return text.Append($"    usep(t{n}.0@follow.0)\n").ToString();
    }

    // A program over n structs S_k, each with fields a and b of S_(k+1) and the last with a Packet p, whose body borrows S1's value as p1,
    // then stores in p_k a Reborrow of p_(k-1)'s a, or on a branch its b, read through p_n's Packet: each span holds at most two
    // candidates, where whole runs would be 2^n (CallableRegionScalingTest.NestedStructReborrowsScaleWithTheDenseTerm).
    internal static string NestedStructs(int n)
    {
        var text = new StringBuilder(LentShapes);
        for (var k = 1; k < n; k++)
        {
            text.Append($"struct S{k}\n    internal var a: S{k + 1}\n    internal var b: S{k + 1}\n    public init()\n        self.a = S{k + 1}.init()\n")
                .Append($"        self.b = S{k + 1}.init()\n");
        }

        text.Append($"struct S{n}\n    internal var p: Packet\n    public init() => self.p = Packet.init()\n")
            .Append("func f(fresh: raw/u8, c: bool)\n    let s = S1.init()\n    let p1 = s@ref\n");
        for (var k = 2; k <= n; k++)
        {
            text.Append($"    var p{k} = p{k - 1}@follow.a@ref\n    if c\n        p{k} = p{k - 1}@follow.b@ref\n");
        }

        return text.Append($"    usep(p{n}@follow.p.pair.0)\n").ToString();
    }

    // A program whose body reads b.pair's layer n times, each through a call's result made from a borrow of b.pair right before it: an
    // Unplaced read in a `tabling` view (CallableRegionScalingTest.UnplacedReadsScaleWithTheDenseTerm).
    internal static string UnplacedChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append(PickR).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let q{i} = pickR(b.pair@ref)\n    usep(q{i}@follow.0)\n");
        }

        return text.ToString();
    }

    // A program whose body Copies b.pair, a Tuple enclosing a `during self` layer, n times through no dereference, each Copy used right
    // after it is made (CallableRegionScalingTest.EnclosingCopiesScaleWithTheDenseTerm).
    internal static string EnclosingCopyChain(int n)
    {
        var text = new StringBuilder(LentShapes).Append("func f(fresh: raw/u8)\n    let b = Packet.init()\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    let t{i} = b.pair\n    usep(t{i}.0)\n");
        }

        return text.ToString();
    }

    // A program whose body reads whole a Field enclosing a `during self` layer k Tuples deep and uses the layer through the Copy's k steps
    // (CallableRegionScalingTest.ADeepEnclosingReadIsWithinItsWalk).
    internal static string DeepEnclosingRead(int k)
        => LentShapes + $"struct Deep\n    internal var t: {new string('(', k)}raw/u8 during self{string.Concat(Enumerable.Repeat(", i32)", k))}\n" +
            $"    public init() => self.t = {new string('(', k)}null{string.Concat(Enumerable.Repeat(", 1)", k))}\n" +
            $"func f(fresh: raw/u8)\n    let b = Deep.init()\n    let t = b.t\n    usep(t{string.Concat(Enumerable.Repeat(".0", k))})\n";

    // The distinct positions A5 publishes for the Places of the body's statements whose text is the read (every Place where it is null),
    // after A5's run of the body, and the Work those positions took.
    private static (string[] Positions, long Work) LentPositions(string source, string function, string? read)
    {
        var c = MirBuildTest.Compile(source);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = Body(program, function);
        var stratum = new Stratum(c.Types);
        stratum.Run(program, body);
        var (borrows, work, found, seen, path) = (stratum.Borrows, stratum.Borrows.Work, new SortedSet<string>(StringComparer.Ordinal), new List<string>(), new List<MirStep>());
        foreach (var statement in body.Statements)
        {
            if (statement.Kind != MirStatementKind.Assign)
            {
                continue;
            }

            var (rvalue, places) = (statement.Rvalue, new List<MirPlace> { statement.Place });
            places.AddRange(Enumerable.Range(rvalue.Start, rvalue.Kind is MirRvalueKind.Use or MirRvalueKind.Aggregate ? rvalue.Count : 0)
                .Where(x => body.Operands[x].Kind != MirOperandKind.Const).Select(x => body.Operands[x].Place));
            if (rvalue.Kind is MirRvalueKind.Ref or MirRvalueKind.Storage)
            {
                places.Add(rvalue.Place);
            }

            seen.AddRange(places.Select(x => PlaceText(body, x)));
            foreach (var place in places.Where(x => read is null || PlaceText(body, x) == read))
            {
                var positions = borrows.LentPositions(borrows.Lent(place));
                foreach (var position in positions)
                {
                    found.Add(borrows.LentClosed(position) ? PositionText(body, borrows.LentPath(position, path), path) : "none");
                }

                found.UnionWith(positions.IsEmpty ? ["none"] : []);
            }
        }

        Assert.True(read is null || found.Count > 0, $"no Place {read} among {string.Join(", ", seen)}");
        return ([.. found], stratum.Borrows.Work - work);
    }

    // A Place's text: its root's name (a temp `_n`), `(*p)` for a Deref, `.k` for a Field, `[k]` for a constant index, `[_]` for a
    // runtime index, `(p as k)` for a Downcast.
    private static string PlaceText(MirBody body, MirPlace place)
    {
        var rows = new List<MirProjection>();
        for (var id = place.Projection; id > 0; id = body.Projections[id].Prefix)
        {
            rows.Add(body.Projections[id]);
        }

        var text = RootText(body, place.Root);
        foreach (var row in Enumerable.Reverse(rows))
        {
            var constant = row.Kind != MirProjectionKind.Index || row.Position >= 0;
            text = Step(text, row.Kind, row.Kind == MirProjectionKind.Index ? row.Position : row.Arg, constant);
        }

        return text;
    }

    // A position's text, as PlaceText writes a Place (a constant index as `[k]`): the Place its frontier's path starts from, then the path's
    // steps (MirBorrows.LentPath: with an owner, the owner Place, its part and its node's representative steps).
    private static string PositionText(MirBody body, MirPlace from, List<MirStep> steps)
    {
        var text = PlaceText(body, from);
        foreach (var step in steps)
        {
            text = Step(text, step.Kind, step.Arg, step.Kind != MirProjectionKind.Index);
        }

        return text;
    }

    private static string RootText(MirBody body, int root) => root < 0 ? $"static{~root}" : body.Locals[root].Name ?? $"_{root}";

    private static string Step(string text, MirProjectionKind kind, int arg, bool constant) => kind switch
    {
        MirProjectionKind.Deref or MirProjectionKind.PairLayer => $"(*{text})",
        MirProjectionKind.Field => $"{text}.{arg}",
        MirProjectionKind.Downcast => $"({text} as {arg})",
        _ => constant ? $"{text}[{arg}]" : $"{text}[_]",
    };
}
