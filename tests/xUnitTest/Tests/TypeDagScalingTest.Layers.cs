// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G647: a walk of one Type's parts (a layer walk, or a recursive walk of its components) ends where the Type ends and has
/// no count of its own, so a program is judged alike at any number of layers up to IMPL A.4's Type height H = 8,192. This file owns the
/// layered forms the acceptance rows of the owning classes share (<see cref="LayeredForm"/>), the walks' scaling rows and the stack row.
/// A named Origin on each of n nested layers costs Origin-proof work that grows faster than the layers (PLAN G647's design section 7: the
/// premise environment and the proof's closure, not a layer walk), which keeps the written sizes small.</summary>
public partial class TypeDagScalingTest
{
    private const string LayerTypes =
        "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\n    public func load(self: ref/Self) -> i32 => self.weight\n" +
        "struct Point\n    Self is Equatable\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => self.x == other.x\n" +
        "struct Q\n    public var v: i32\n    public init(v: i32) => self.v = v\n" +
        "struct Cells\n    Self is Indexable<isize>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n" +
        "    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref\n" +
        "func g(v: ref/i32) -> i32 => 0\nfunc h(v: i32) -> i32 => v\n";

    private const string LayerMain = "public func main()\n    Console.writeLine(\"p\")\n";

    // SPEC 3.4.3, 13.5.5: a Field read, a receiver call, a shared-reference argument, arithmetic, comparisons, a `for`, a `match` and a
    // range key through n layers. Each walk's work grows with the layers: Binding's layer walks and the component walks of the fits
    // (TermWalkWork), the layers HIR publishes (HirPlace.Layers: one step of its loop each) and the MIR builder's layer walks
    // (MirProgram.LayerWalkWork: their steps and a targeted walk's agreement tests), the counted walk (the Field read, the
    // `for` Subject, the `match` Subject), the targeted walk (the receiver's lent referent, the argument's referent, the terminals `==`
    // compares on Point) and the walk to the value (the range key, through ref layers in both rows), and a built-in sequence's element and
    // length below the layers (y[0], y.length). The sizes pass every count the walks had (8, 16, 32, 64) where the
    // proof cost of the named Origins allows.
    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 10)]
    public void LayerWalksAreLinearInTheLayers(bool pair, int size)
    {
        var work = new[] { size, 2 * size, 4 * size }.Select(n => Work(pair, n)).ToArray();
        foreach (var measure in new Func<(long Terms, long Layers, long Walks), long>[] { static x => x.Terms, static x => x.Layers, static x => x.Walks })
        {
            var steps = work.Select(measure).ToArray();
            Assert.True(steps[1] > steps[0] && MirBorrowsTest.Grows(steps, 2), string.Join(' ', work));
        }

        static (long Terms, long Layers, long Walks) Work(bool pair, int layers)
        {
            var layered = pair ? (Func<int, string, bool, string>)PairLayers : static (n, terminal, declared) => RefLayers(n, terminal, null, declared);
            var c = MirBuildTest.Compile(LayerTypes +
                $"func f{(pair ? "<s/T>" : string.Empty)}(x: {layered(layers, "Node", false)}, y: {layered(layers, "Array<i32>", true)}, z: {layered(layers, "i32", true)}, " +
                $"p: {layered(layers, "Point", true)}, o: {layered(layers, "Option<i32>", true)}, v: ref/Array<i32>, r: {RefLayers(layers, "Range<isize, End>", null, true)}{(pair ? ", m: s/T" : string.Empty)}) -> i32\n" +
                (pair ? "    s is value or valueborrow\n" : string.Empty) +
                "    var total: i32 = x.weight + x.load() + g(z) + (z + 1)\n    for e in y\n        total += e\n    total += y[0]\n    let n = v[r].length + y.length\n    let less = z < z\n" +
                "    let same = p == p\n    match o\n        .Some(let w) => return w\n        .None => return if same => total else => total + 1\n" + LayerMain);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var terms = c.Binding.TermWalkWork;
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(program.Records(MirRecordClass.Construction));
            return (terms, HirColumnsTest.Reachable(c.Kotonoha).Sum(static x => (long)HirTables.PlaceOf(x).Layers), program.LayerWalkWork);
        }
    }

    // SPEC 8.1.1, 8.2.3 Structure (PLAN G2467): under `t is owner` a pair slot's argument is read below its layer where the Type is formed, once for
    // each of n inputs and of n pair slots of one Type (ContractPartWork), and a comparison reads each distinct part of a Type once (ReadLayers,
    // SameLayers: LayerReadWork): n bindings, each of a Type that names the binding above twice, over one layer, cost at most n parts each, never
    // a read per path (2^17 at the last size).
    [Theory]
    [InlineData("inputs", 8, 2)]
    [InlineData("slots", 8, 2)]
    [InlineData("parts", 4, 4)]
    public void AnOwnerLayerIsReadOncePerDistinctPart(string shape, int size, int factor)
    {
        var work = new[] { size, 2 * size, 4 * size }.Select(n => Work(shape, n)).ToArray();
        Assert.True(work[1] > work[0] && MirBorrowsTest.Grows(work, factor), string.Join(' ', work));

        static long Work(string shape, int count)
        {
            string Each(string separator, Func<int, string> part) => string.Join(separator, Enumerable.Range(0, count).Select(part));
            var source = shape switch
            {
                "inputs" => "struct F<s/T> {origin a}\n    s is owner or ref\n    public let v: s{a}/T\n    public init(v: s{a}/T) => self.v = v@move\n" +
                    $"func f<t/Y>({Each(", ", static i => $"p{i}: ref/F<t/(ref{{origin c{i}}}/i32)>{{origin x{i}}}")}, k: t/Y) -> i32\n    t is owner\n    var n: i32 = 0\n" +
                    Each(string.Empty, static i => $"    n += p{i}.v@follow\n") + "    return n\n",
                "slots" => $"enum S<{Each(", ", static i => $"s{i}/T{i}")}> {{origin a}}\n{Each(string.Empty, static i => $"    s{i} is ref\n")}" +
                    Each(string.Empty, static i => $"    C{i}(s{i}{{a}}/T{i})\n") + $"func g(p: ref/S<{Each(", ", static i => i == 0 ? "ref{origin c}/i32" : "ref{c}/i32")}>{{origin x}}) -> i32 => 1\n" +
                    $"func f<t/Y>(p: ref/S<{Each(", ", static i => i == 0 ? "t/(ref{origin c}/i32)" : "t/(ref{c}/i32)")}>{{origin x}}, k: t/Y) -> i32\n    t is owner\n    return g(p)\n",
                _ => "func two<T>(v: T, w: T) -> i32 => 1\nfunc f<t/Y>(v: t/i32, w: i32, k: t/Y) -> i32\n    t is owner\n    let d0 = (v@ref, v@ref)\n    let e0 = (w@ref, w@ref)\n" +
                    Each(string.Empty, static i => $"    let d{i + 1} = (d{i}, d{i})\n    let e{i + 1} = (e{i}, e{i})\n") + $"    return two(d{count}, e{count})\n",
            };
            var c = MinimalEmissionTest.Analyze(source + LayerMain);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return shape == "parts" ? c.Binding.LayerReadWork : c.Binding.ContractPartWork;
        }
    }

    // PLAN G2593: a walk through n owned pairs identical with the next Tuple's element ends at each target, one form a step, so it is linear in
    // the pairs (it did not end at the first before).
    [Fact]
    public void AWalkThroughOwnedPairsIsLinearInThePairs()
    {
        var work = new[] { 8, 16, 32 }.Select(Work).ToArray();
        Assert.True(MirBorrowsTest.Grows(work, 2), string.Join(' ', work));

        static long Work(int pairs)
        {
            var slots = string.Join(", ", Enumerable.Range(0, pairs).Select(static i => $"s{i}/T{i}, W{i}"));
            var premises = string.Concat(Enumerable.Range(0, pairs).Select(i =>
                $"    s{i} is owner\n    W{i} is s{i}/T{i}\n" + (i + 1 < pairs ? $"    T{i} is (W{i + 1}, i32)\n" : $"    T{i} is Give\n")));
            var c = MirBuildTest.Compile("contract Give\n    func give(self: ref/Self) -> i32\n" +
                $"func f<{slots}>(v: ref/W0) -> i32\n{premises}    return v{string.Concat(Enumerable.Repeat(".0", pairs - 1))}.give()\n" + LayerMain);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Empty(program.Records(MirRecordClass.Construction));
            return program.LayerWalkWork + c.Binding.TermWalkWork;
        }
    }

    // R7-D3 C (PLAN G348, DECISIONS BU-73, BU-135; the capability engine's guard): Owned through n captured Closures, an
    // erasure's (ErasureOwnedDiagnosticTest.OwnChain), and through n Closure signatures, a Type's own (SignedChain), is judged on the
    // engine's queue, a form one work read, never a frame, so its evaluations grow linearly with the links (100, 200, 400).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnedThroughClosuresIsLinearInTheLinks(bool signed)
    {
        var work = new[] { 100, 200, 400 }.Select(links =>
        {
            var c = CompilationTestHelper.ParseSuccess(signed ? ErasureOwnedDiagnosticTest.SignedChain(links, capture: true) : ErasureOwnedDiagnosticTest.OwnChain(links, capture: true));
            Assert.False(c.Bind().IsComplete);
            return (long)c.Binding.CapabilityEvaluationWork;
        }).ToArray();
        Assert.True(MirBorrowsTest.Grows(work, 2), string.Join(' ', work));
    }

    // PLAN G348, DECISIONS BU-134: the recursive walks of a Type's components recurse once per level, so at most H deep, inside the
    // compile stack's margin. D13<i32>.Item has height H = 8,192 (TypeHeightLimitTest's doubling declarations) and D12<i32>.Item half
    // of it, which a borrow or a Function Type of it stays under: an annotated local (AddTypeClauseObligations), calls that take one by
    // value and by reference (JudgeCallFit's walk, FormCallFitRows), a generic call that infers it and returns it (MentionsSlots, the
    // fit's FailedOriginRelation) and a function reference with it written (SameExceptOmittedOrigins, SolveOmittedOrigins, InputOrigins)
    // are judged with no stack failure, and the counted walks went the Type's height; one doubling higher is the height record at each
    // Type over the limit, and p's body, published beside its failed result, keeps its own generation limit record.
    [Fact]
    public void TheComponentWalksReachTheHeightLimitWithoutAStackFailure()
    {
        const string Uses = "func id<T>(v: T) -> T => v@move\nfunc take(v: {0}) -> {0} => v@move\nfunc near(v: ref/{1}) -> i32 => 0\n" +
            "func p(x: {0}, w: {1}) -> {0}\n    let y: {0} = x@move\n    let n = near(w@ref)\n    let h = id<{1}>\n    return id(take(y@move))\n";
        var c = MinimalEmissionTest.Analyze(TypeHeightLimitTest.Doubling(13) + string.Format(Uses, "D13<i32>.Item", "D12<i32>.Item") + LayerMain);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.TermWalkWork >= 2 * 8192, $"{c.Binding.TermWalkWork}");

        var source = TypeHeightLimitTest.Doubling(14) + string.Format(Uses, "D14<i32>.Item", "D13<i32>.Item") + LayerMain;
        var over = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.NotEmpty(over);

        // p's body is published beside its failed result (a failed slot, SPEC 23.1.2), so its parameter w of D13<i32>.Item reaches the
        // generation limit, as p's w does within the limit; every other record is the height record.
        var generation = Assert.Single(over, static x => x.Code != nameof(DiagnosticCode.TypeHeightLimit_Kd));
        Assert.Equal(nameof(DiagnosticCode.GenerationResourceLimit_Kd), generation.Code);
        var at = source.IndexOf("func p(x: D14<i32>.Item, w: ", StringComparison.Ordinal) + "func p(x: D14<i32>.Item, w: ".Length;
        var span = Assert.NotNull(generation.Span);
        Assert.Equal(at, span.Start);
        Assert.Equal("D13<i32>.Item", source.Substring(span.Start, span.Length));
    }

    // SPEC 15.6, 15.6.4 ("A value carries the Loans in the Origins of its Type"; PLAN G408, G408B-9 R1, R2): where a Loan can stand in a call's
    // result is listed from its Type (Binding.Positions) at any number of levels up to H. make's result is a Tuple chain over `ref{q}/i32`
    // (D_n's chains: a written one is past the syntax depth), and the call has two such Types, its result's and d's. Their lists take each part once:
    // at most 2n + 4 steps (the call's PositionWork, AssertOneCallsWork) at n = 0, 1,024 and 8,190 levels (4, 2,052, 16,384; with the leaf's ref and
    // i32, H = 8,192), with no stack failure. A list that walks down from each level anew takes about n^2 / 2, 33.6 million at 8,190 (measured on
    // 3e0bff488d). The two are paired by a second walk, no part of that number: at most n + 3 pairs of parts (PairingWork: 3, 1,027, 8,193). The
    // call's relation steps (RelationVisitWork) are at most 2n + 5 (5, 2,053, 16,385): the call fit's walk enters the relation once at its root (R7-T3
    // R4; the owner's decision O-644 (A), 12-04). TermWalkWork, which counted a question for each position (Holds) up to 2n + 4, asks none: 2 at each n.
    [Fact]
    public void TheHoldFitsOfOneCallAreLinearInTheLevels()
        => AssertOneCallsWork(
            static (levels, call) => TypeHeightLimitTest.Doubling(12) +
                $"func make(x: ref{{origin q}}/i32) -> {TypeHeightLimitTest.Chain(levels, "ref{q}/i32")} => $abort(\"x\")\n" +
                "func g()\n    var x = 1\n" + call + LayerMain,
            "    var d = make(x@ref)\n",
            2,
            4,
            5);

    // SPEC 15.6, 15.6.4 (PLAN G408, G408B-11, G408B-12): the same chain where x's own Type, `uniq{q}/(i64, i32)`, fits no level. Whether a level can be a
    // borrow formed through x's layer is not asked (15.6: only the Origins say where Loans go), so the lists take what they take above, and x's three
    // parts: 2n + 7 steps at n = 0, 1,024 and 8,190 (7, 2,055, 16,387), at most the row's 4n + 14, and the pairing is the same. TermWalkWork is 0.
    [Fact]
    public void TheBorrowFitsOfOneCallAreLinearInTheLevels()
        => AssertOneCallsWork(
            static (levels, call) => TypeHeightLimitTest.Doubling(12) +
                $"func make(x: uniq{{origin q}}/(i64, i32)) -> {TypeHeightLimitTest.Chain(levels, "ref{q}/i32")} => $abort(\"x\")\n" +
                "func g(v: (i64, i32))\n    var x = v@move\n" + call + LayerMain,
            "    var d = make(x@uniq)\n",
            4,
            14,
            14);

    // SPEC 15.6 ("A value carries the Loans in the Origins of its Type"), 15.6.4, PLAN G408 (G408B-17; design section 4's s1, s2): what a call's input
    // can carry is read once from the list of its Type's positions, however many bodies and calls ask. f's input d is an n-level Tuple chain past
    // HandedBound, beside r: over i32 (s1) its list is empty, and over `ref{q}/i32` (s2) it has the one position below n levels. At n = 64, 128,
    // 256 and 512 the parts that the lists' walks take (PositionWork) and TermWalkWork, which over i32 is the same at every n, together grow linearly,
    // and do grow; a list formed anew at each level grows with the square (134,427 parts for 1,548 at 512 on 3e0bff488d). The time is printed.
    [Theory]
    [InlineData("i32")]
    [InlineData("ref{q}/i32")]
    public void ARetentionSubjectIsAskedOnceAcrossTheLevels(string leaf)
    {
        int[] levels = [64, 128, 256, 512];
        var (steps, times) = (new long[levels.Length], new long[levels.Length]);
        for (var i = 0; i < levels.Length; i++)
        {
            var chain = TypeHeightLimitTest.Chain(levels[i], leaf);
            (var work, _, var listed, _, times[i]) = RetentionWork(TypeHeightLimitTest.Doubling(9) +
                $"func make(x: ref{{origin q}}/i32) -> {chain} => $abort(\"x\")\nfunc f(d: {chain}, r: ref{{origin q}}/i32) -> ref{{q}}/i32 => $abort(\"x\")\n" +
                "func g()\n    var x = 1\n    var d = make(x@ref)\n    var k = f(d@move, x@ref)\n" + LayerMain);
            steps[i] = work + listed;
        }

        var text = $"leaf {leaf} n {string.Join(", ", levels)}: work {string.Join(", ", steps)}; ms {string.Join(", ", times)}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(steps[0] < steps[1] && MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), text);
    }

    // SPEC 15.6.4, PLAN G408 (G408B-17; design section 4's s3): a Handed frontier. f's input h refers to k structs S_j, each storing a
    // 33-level Tuple chain over its own `[j of i32]` (distinct Types, so no part is shared), whose last levels lie past HandedBound: the
    // walk publishes them as the call's subjects, and the one query walks each once. At k = 16, 32, 64 and 128 the Binding's work grows
    // linearly; the time is printed.
    [Fact]
    public void AHandedFrontierIsAskedOnceAcrossItsParts()
    {
        int[] counts = [16, 32, 64, 128];
        var (steps, times) = (new long[counts.Length], new long[counts.Length]);
        for (var i = 0; i < counts.Length; i++)
        {
            var structs = new System.Text.StringBuilder();
            for (var j = 1; j <= counts[i]; j++)
            {
                structs.Append($"struct S{j}\n    public var a: {string.Concat(Enumerable.Repeat("(i32, ", 33))}[{j} of i32]{new string(')', 33)}\n");
            }

            var tuple = "(" + string.Join(", ", Enumerable.Range(1, counts[i]).Select(static j => $"S{j}")) + ")";
            (steps[i], _, _, _, times[i]) = RetentionWork(structs.ToString() +
                $"func f(h: uniq{{origin q}}/{tuple}, r: ref{{q}}/i32) -> ref{{q}}/i32 => $abort(\"x\")\n" +
                $"func g(v: {tuple})\n    var x = 1\n    var t = v@move\n    var k = f(t@uniq, x@ref)\n" + LayerMain);
        }

        var text = $"k {string.Join(", ", counts)}: work {string.Join(", ", steps)}; ms {string.Join(", ", times)}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), text);
    }

    // SPEC 15.6.4, PLAN G2311: a held Closure is one part of the handed-callable walk (TyCtxt.HandedStep), and a contract's list reads its
    // captures once (HandedFunctions). c_k captures p = (c_(k-1)@ref, c_(k-1)@ref), so a second reading of a held Closure would double the
    // work at each of 50, 100 and 200 levels, past HandedBound. The work (HandedWork) of the last one's call is the program's less that of
    // the same program without the call: it grows linearly in the levels, over one Function Type that every level captures (`same`) and over
    // a distinct one per level.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChainOfHeldClosuresIsReadOnceAtEachLevel(bool same)
    {
        int[] levels = [50, 100, 200];
        var steps = levels.Select(n => Work(n, $"    take(c{n}(k0))\n") - Work(n, string.Empty)).ToArray();
        var text = $"same {same} n {string.Join(", ", levels)}: work {string.Join(", ", steps)}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(steps[0] >= levels[0] && MirBorrowsTest.Grows(steps, 2), text);

        long Work(int n, string call)
        {
            var c = MirBuildTest.Compile(HeldChain(n, same, "p", call));
            c.Analyze(); // The call's contract is read there.
            Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
            return c.Types.HandedWork;
        }
    }

    // The same chain by Move, each level called (the probes chain-same-50 and chain-dist-50): valid, and where the innermost Closure keeps y,
    // each level holds its Loan, so the write before the last call is invalid.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChainOfHeldClosuresKeepsWhatTheInnermostHolds(bool same)
    {
        const string Write = "    y = [4]\n";
        Assert.Equal(string.Empty, MirBorrowsTest.Records(HeldChain(50, same, "move", $"    take(c50(k0))\n    take(c50@move)\n{Write}")));
        Assert.Equal("ComparisonLoanConflict_Kd y = [4]", MirBorrowsTest.Records(HeldChain(50, same, "move", $"{Write}    take(c50(k0))\n")));
    }

    // PLAN G348, R7-D3: a Closure's call signature is an edge BoundType.Height does not count (BU-71), so the walk of the enclosing
    // anonymous functions' atoms at each Closure's formation (FixedAtoms) does not descend it. In a chain of closures each taking the
    // previous (G348-d's `sclo`), the walks grow linearly in the links; descending each signature walked the whole chain at every link.
    [Fact]
    public void AClosureChainsFormationWalksAreLinearInTheLinks()
    {
        var steps = new[] { 100, 200, 400 }.Select(static n => Work(n)).ToArray();
        Assert.True(steps[1] > steps[0] && MirBorrowsTest.Grows(steps, 2), string.Join(' ', steps));

        static long Work(int links)
        {
            var source = new System.Text.StringBuilder("func pass<F, G>(f: ref/F, g: G) -> G\n    G is Callable<(ref/F) -> i32>\n    return g@move\n");
            source.Append("public func main()\n    let c0 = func [] () -> i32 => 1\n");
            for (var i = 1; i <= links; i++)
            {
                source.Append($"    let c{i} = pass(c{i - 1}@ref, func [] (x) -> i32 => 1)\n");
            }

            var c = MirBuildTest.Compile(source.ToString());
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.TermWalkWork;
        }
    }

    // SPEC 8.15.2, 15.6.3 (G254b, G254c): each use of `h@follow` whose owner case Reborrows a nested layer beside an invariant case plans
    // its owner case and walks its reach under that case, then is judged again at its selected input (each owner-case level counted), so
    // a body's work grows linearly in its uses; each use is one located limit beside its Resolved Place.
    [Fact]
    public void OwnerCaseReborrowsAreLinearInTheUses()
    {
        var steps = new[] { 128, 256, 512 }.Select(static n => Work(n)).ToArray();
        Assert.True(steps[1] > steps[0] && MirBorrowsTest.Grows(steps, 2), string.Join(' ', steps));

        static long Work(int uses)
        {
            var source = new System.Text.StringBuilder("func take<V>(x: V) -> () => ()\n");
            source.Append("func f<s/T, U>(m: s/T, h: uniq{origin c}/s{origin a}/uniq{origin b}/U) -> ()\n    s is owner or uniq\n");
            for (var i = 0; i < uses; i++)
            {
                source.Append("    take(h@follow)\n");
            }

            var c = MirBuildTest.Compile(source.Append(LayerMain).ToString());
            Assert.Equal((0, 0, uses), (c.Binding.Result.UnresolvedCount, c.Binding.Result.InvalidCount, c.Binding.Result.LimitedCount));
            return c.Binding.TermWalkWork;
        }
    }

    // SPEC 15.4.2: a borrow layer nested in an input names its Origin, so each layer below the outermost one names a_k, the innermost one
    // `innermost` where given; a text after the first one of a signature (`declared`) declares none of the names.
    internal static string RefLayers(int layers, string terminal, string? innermost = null, bool declared = false)
    {
        var inner = terminal;
        for (var k = layers; k > 1; k--)
        {
            inner = $"ref{{{(declared ? string.Empty : "origin ")}{(k == layers && innermost is not null ? innermost : "a" + k)}}}/{inner}";
        }

        return "ref/" + inner;
    }

    // SPEC 13.5.5: n qualifying pair layers of one selector s (`s is value or valueborrow`); `declared` as above.
    internal static string PairLayers(int layers, string terminal, bool declared = false)
    {
        var inner = terminal;
        for (var k = layers; k > 1; k--)
        {
            inner = $"s{{{(declared ? string.Empty : "origin ")}a{k}}}/{inner}";
        }

        return "s/" + inner;
    }

    // One operation on x through `layers` ref or qualifying pair layers, valid or its invalid twin, whose terminal lacks the operation.
    // The forms and their SPEC rules: a Field read and a receiver below the layers (3.4.3, 7.3; Q has neither); a `for` Subject (14.6.2,
    // 15.1.6; i32 is not iterable); built-in arithmetic and comparison of the terminals (3.5.3, 13.1, 13.4; bool is not numeric or
    // ordered, Q not Equatable); a Case Pattern (14.8.1; i32 has no Case); the shared-reference row at an argument (10.2: layers ending
    // in i32 give one ref/i32; bool does not); a string comparison through safe reference layers (13.4; i32 is no string); a member
    // Borrow below the layers (15.6.3, PLAN G813: the containment walk meets every layer, one recursion each; Q has no Field); a user
    // index below the layers (3.4.3, 4.7.1, PLAN G179: the prelude's Cells conforms to Indexable<isize>; Q has no conformance); a built-in
    // sequence's element and length below the layers (3.4.3, 4.7, 4.7.1, PLAN G179 (1), (2); Q has neither).
    internal static string LayeredForm(string form, bool pair, int layers, bool valid)
    {
        var (good, bad, result, body) = form switch
        {
            "field" => ("Node", "Q", "i32", "    return x.weight\n"),
            "recv" => ("Node", "Q", "i32", "    return x.load()\n"),
            "borrow" => ("Node", "Q", "i32", "    let b = x.weight@ref\n    return b + 0\n"),
            "for" => ("Array<i32>", "i32", "i32", "    var total: i32 = 0\n    for v in x\n        total += v\n    return total\n"),
            "arith" => ("i32", "bool", "i32", "    return x + 1\n"),
            "match" => ("Option<i32>", "i32", "i32", "    match x\n        .Some(let v) => return v\n        .None => return 0\n"),
            "eq" => ("Point", "Q", "bool", "    return x == x\n"),
            "lt" => ("i32", "bool", "bool", "    return x < x\n"),
            "argref" => ("i32", "bool", "i32", "    return g(x)\n"),
            "let" => ("i32", "bool", "i32", "    let v: i32 = x\n    return v\n"),
            "argval" => ("i32", "bool", "i32", "    return h(x)\n"),
            "streq" => ("string", "i32", "bool", "    return x == \"a\"\n"),
            "index" => ("Cells", "Q", "i32", "    let y = x[0]\n    return y\n"),
            "seq" => ("Array<i32>", "Q", "i32", "    let y = x[0]\n    return y\n"),
            "length" => ("Array<i32>", "Q", "isize", "    return x.length\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        var terminal = valid ? good : bad;
        return LayerTypes + (pair ? $"func f<s/T>(x: {PairLayers(layers, terminal)}, m: s/T) -> {result}\n    s is value or valueborrow\n"
            : $"func f(x: {RefLayers(layers, terminal)}) -> {result}\n") + body + LayerMain;
    }

    // The acceptance rows' one assertion: the valid form has no record, and its invalid twin the records it has through 2 layers.
    internal static void AssertLayeredTwins(string form, bool pair, int layers)
    {
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(LayeredForm(form, pair, layers, true), "Application"));
        var shallow = DiagnosticCorpus.RecordProfile(LayeredForm(form, pair, 2, false), "Application");
        Assert.NotEqual("clean", shallow);
        Assert.Equal(shallow, DiagnosticCorpus.RecordProfile(LayeredForm(form, pair, layers, false), "Application"));
    }

    // `levels` nested Closures c1..cn of outer, the first capturing y, a local Array, by shared borrow, each other one the Closure before it
    // (twice by shared borrow through a Tuple: `p`; by Move, called before it is captured: `move`) and each a Function value of one Type
    // (`same`) or of its own; then `end`.
    private static string HeldChain(int levels, bool same, string form, string end)
    {
        var parameters = string.Join(", ", Enumerable.Range(1, levels).Select(k => same ? $"h{k}: (ref{{s}}/Q) -> T" : $"h{k}: (ref{{s}}/Q, [{k} of i32]) -> T"));
        var source = new System.Text.StringBuilder($"func take<X>(x: X) => ()\nstruct Q\n    let h: i32\nfunc outer<T>(k0: ref{{origin s}}/Q, {parameters})\n    var y: Array<i32> = [1]\n");
        for (var k = 1; k <= levels; k++)
        {
            var held = k == 1 ? "y@ref" : form == "p" ? $"p{k}" : $"c{k - 1}@move";
            source.Append(k > 1 && form == "p" ? $"    let p{k} = (c{k - 1}@ref, c{k - 1}@ref)\n" : string.Empty);
            source.Append(k > 1 && form == "move" ? $"    take(c{k - 1}(k0))\n" : string.Empty);
            source.Append($"    let c{k} = func [{held}, h{k}@move] (k: ref{{s}}/Q) -> T => $abort(\"x\")\n");
        }

        return source.Append(end).Append(LayerMain).ToString();
    }

    // The Binding's work (TermWalkWork), the relation's walks (RelationVisitWork), the parts that the position lists' walks take (PositionWork), the
    // pairs of parts that the pairings' take (PairingWork) and the milliseconds of one compilation and its analysis, which records no internal failure.
    private static LayerWork RetentionWork(string source)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        c.Analyze();
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
        return new(c.Binding.TermWalkWork, c.Binding.RelationVisitWork, c.Binding.PositionWork, c.Binding.PairingWork, watch.ElapsedMilliseconds);
    }

    // PLAN G408 (G408B-21): one call's steps are its program's PositionWork less its twin's, the same program without the call's
    // statement, at n = 0, 1,024 and 8,190 levels. The twin holds the rest of the run, which is not the call's: the prelude's
    // declarations, among them the declaration judge's clause walk at each written Type's root (Q-823: 6 + 12 x 10 entries over
    // Doubling(12)). The twin's work is equal at every n, so no work that grows with n hides in it; the call's grows from n = 0 to 1,024
    // and is at most perLevel * n + fixedSteps. The call's relation steps (RelationVisitWork, the fits' walks) keep the same per-level
    // bound, with their own fixed steps (relationFixedSteps). Its pairs of parts (PairingWork) are at most n + 3, and its TermWalkWork is the same at every n:
    // no question is asked at each level. PositionWork counts the walks that form a list, so a list that is there already costs none.
    private static void AssertOneCallsWork(Func<int, string, string> program, string call, long perLevel, long fixedSteps, long relationFixedSteps)
    {
        int[] levels = [0, 1024, 8190];
        var twins = levels.Select(n => RetentionWork(program(n, string.Empty))).ToArray();
        var runs = levels.Select(n => RetentionWork(program(n, call))).ToArray();
        Check(static x => x.Listed, perLevel, fixedSteps);
        Check(static x => x.Relation, perLevel, relationFixedSteps);
        Check(static x => x.Paired, 1, 3);
        Assert.Single(runs.Select((x, i) => x.Work - twins[i].Work).Distinct());

        void Check(Func<LayerWork, long> counter, long perLevel, long bound)
        {
            var steps = runs.Select((x, i) => counter(x) - counter(twins[i])).ToArray();
            var text = $"{string.Join(' ', steps)}; twin {string.Join(' ', twins.Select(counter))}";
            TestContext.Current.TestOutputHelper?.WriteLine(text);
            Assert.True(twins.All(x => counter(x) == counter(twins[0])), text);
            Assert.True(steps[1] > steps[0] && steps.Zip(levels).All(x => x.First <= (perLevel * x.Second) + bound), text);
        }
    }

    private readonly record struct LayerWork(long Work, long Relation, long Listed, long Paired, long Ms);
}
