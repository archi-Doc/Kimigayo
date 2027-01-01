// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

public partial class OriginProofScalingTest(ITestOutputHelper output)
{
    // The chain rows' View and Sink (LetChain; Sink is contravariant in input, SPEC 15.3.5's Callback).
    private const string ChainView = "struct View<T> {origin source}\n    public let data: ref{source}/T\n";

    // A Type whose clause relates its two Origins.
    private const string ClauseType = "struct D {origin a, origin b}\n    Self is Copy\n    a outlives b\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n" +
        "    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n";

    // AnInferredLocalStatesEachRelationOfItsTypeOnce's Types and the head of its body.
    private const string InferredTypes = "struct V {origin a}\n    Self is Copy\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n" +
        ClauseType + "func f<s/P> {origin k} (y: ref/i32, v: ref/V, d: D, u: V, a: ref/P, z: s{k}/P) -> ()\n    s is ref\n    var h = v\n    var g = u\n";

    // `t` with OwnerCasePart behind it is Copy where `t` is `owner` only while `q outlives x`, and in every other case that a Copy allows whatever they are (SPEC 3.5.2).
    private const string OwnerCasePart = "{m}/Q<P<ref{q}/i32>{x}>";
    private const string OwnerCaseTypes = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n" +
        "struct P<X> {origin z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref{z}/i32\n    public func mk(self: ref/Self) -> Option<ref{z}/X>\n        return .None\n" +
        "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Wc<T is Copy>\n    public let v: Option<T>\n";

    private const string SinkView = "struct Sink<T> {origin input}\n    public let call: (View<T>{input}) -> ()\n";

    public static TheoryData<string, string?> Families
    {
        get
        {
            var data = new TheoryData<string, string?>();
            foreach (var (family, code) in OriginProofWorkloads.Families)
            {
                data.Add(family, code);
            }

            return data;
        }
    }

    // SPEC 15.3.4-15.3.7, 15.6.1: a relation the visible premises prove is accepted and one they do not prove is an
    // UnprovenOriginRelation_Kd, one per unproven conjunct, at every size of the family.
    [Theory]
    [MemberData(nameof(Families))]
    public void FamiliesHaveTheirSpecifiedOutcome(string family, string? code)
    {
        foreach (var size in new[] { 1, 2, 8, 16, 32 })
        {
            var output = DiagnosticCorpus.Check(OriginProofWorkloads.Create(family, size));
            Assert.Equal(code?.Split(' ') ?? [], output.Diagnostics.Select(static x => x.Code));
        }
    }

    // PLAN G74 (proposal §3.7): each closure's work stays within its premise graph, with worklist insertions within its nodes,
    // edge activations within its edges and operand decrements within its meet incidences, and one environment's graph grows
    // with the contracts visible at the use: linearly in a family's Holder inputs or clause links.
    [Theory]
    [MemberData(nameof(Families))]
    public void ClosureWorkStaysWithinThePremiseGraph(string family, string? code)
    {
        var small = Measure(family, 8, code);
        var large = Measure(family, 32, code);
        Assert.True(large.MaxNodes <= (4 * small.MaxNodes) + 8, $"{family}: nodes {small.MaxNodes} at 8, {large.MaxNodes} at 32");
        Assert.True(large.MaxEdges <= (4 * small.MaxEdges) + 8, $"{family}: edges {small.MaxEdges} at 8, {large.MaxEdges} at 32");
    }

    // SPEC 15.3.6 (DECISIONS: G572 U1): nested Closures with two regions per level, each bound by both of the level above, read at a fixed
    // Origin at the bottom. The oracle walks each region once per target (UniversalRelations' memo): without it the reads double per level.
    // PLAN G647 (SPEC 15.6.1): x of n nested ref layers returned as its own Type (accepted) and as y's, whose innermost Origin alone
    // differs (c: d, unproven), past the 32 and 64 components the relation walks once counted. The walks' steps (TermWalkWork) do not grow with the
    // layers: the fit does not enter one Type, and where the Types differ in Origins alone it ends at the first layer, whose referents it relates whole
    // (ReachesReferent, SPEC 10.2). n nested Origins have n(n-1)/2 outlives premises by SPEC, so the premise graph's nodes at most double and its edges at
    // most quadruple (plus two a layer) per doubling; the summed proof work is not this row's (PLAN G647's design section 7).
    // PLAN G778: the same through pair layers (`x < x` under `s is value or valueborrow`, valid; its twin returns x as y's Type, which
    // needs c: d in the borrow cases) and through a call (returning first(x, y), valid; first(y, x) needs d: c). The declaration judge's
    // rows, one per Origin stored below a layer, and a call's well-formedness and inference requests share one premise environment per
    // anchor (a premise session), so the edges written grow with the premises, at most four times plus four a layer per doubling, and the
    // environments built at most double; each request still closes the graph from its target (R7-O1 e).
    [Theory]
    [InlineData("ref", true)]
    [InlineData("ref", false)]
    [InlineData("pair", true)]
    [InlineData("pair", false)]
    [InlineData("call", true)]
    [InlineData("call", false)]
    public void NestedLayerRelationsFollowTheOriginPairs(string form, bool valid)
    {
        var rows = new[] { 33, 65, 129 }.Select(layers =>
        {
            var named = form != "call" && !valid ? "d" : form == "pair" ? string.Empty : "c";
            var (x, y, origins) = (TypeDagScalingTest.RefLayers(layers, "i32", named == "c" ? named : string.Empty), TypeDagScalingTest.RefLayers(layers, "i32", named == "d" ? named : string.Empty), TypeDagScalingTest.LayerOrigins(layers, named));
            static string Of(string layer, string type) => layer + type[type.IndexOf('/')..]; // The outermost layer, which the inputs omit.
            var result = Of("ref{x and y}", named == "d" ? y : x);
            var (px, py, pd) = (valid ? Of("s", x) : Of("s{p}", x), valid ? Of("s", y) : Of("s{q}", y), Of("s{p and q}", y));
            (px, py, pd) = (px.Replace("ref", "s", StringComparison.Ordinal), py.Replace("ref", "s", StringComparison.Ordinal), pd.Replace("ref", "s", StringComparison.Ordinal));
            var source = form switch
            {
                "ref" => $"func f{origins}(x: {x}, y: {y}) -> {result}\n    return x\n",
                "pair" => $"func f<s/T>{(valid ? origins : TypeDagScalingTest.LayerOrigins(layers, named, "p", "q"))}(x: {px}, y: {py}, m: s/T) -> {(valid ? "bool" : pd)}\n    s is value or valueborrow\n    return {(valid ? "x < x" : "x")}\n",
                _ => $"func first{origins}(x: {x}, y: {y}) -> {result}\n    return x\nfunc f{origins}(x: {x}, y: {y}) -> {result}\n    return first({(valid ? "x, y" : "y, x")})\n",
            };
            var compilation = Compilation.CreateForTest();
            Assert.True(compilation.Prepare(TargetProfile.Windows.Target));
            compilation.Kotonoha.AddSource(new SourceDocument("nested.kimi", source + "public func main() => ()\n"));
            var metrics = new OriginProofMetrics();
            compilation.Binding.OriginProofMetrics = metrics;
            compilation.Bind();
            compilation.Binding.CheckStartup(OutputKind.Application);
            compilation.Analyze();
            var codes = compilation.Binding.Issues.Select(static x => x.Code.ToString()).Concat(compilation.Problems.Select(static x => x.Code.ToString()));
            Assert.Equal(valid ? [] : ["UnprovenOriginRelation_Kd"], codes.Distinct());
            return (Layers: layers, Work: (long)compilation.Binding.TermWalkWork, metrics.MaxNodes, metrics.MaxEdges, metrics.WrittenEdges, metrics.Environments);
        }).ToArray();
        Assert.True(form != "ref" || Array.TrueForAll(rows, x => x.Work == rows[0].Work), string.Join(' ', rows));
        Assert.True(rows[2].MaxNodes <= 2 * rows[1].MaxNodes && rows[2].MaxEdges <= (4 * rows[1].MaxEdges) + (2 * rows[2].Layers), string.Join(' ', rows));
        Assert.True(rows[2].WrittenEdges <= (4 * rows[1].WrittenEdges) + (4 * rows[2].Layers) && rows[2].Environments <= 2 * rows[1].Environments, string.Join(' ', rows));
    }

    // SPEC 15.3.6, 15.6.1 (R7-O2 A4-L; its implementation review's C1): one `let` of a Tuple of n `View<T>{origin r_i}` slots, each fit to
    // its own x_i, with the relations `r_{i+1} outlives r_i` written in reverse order (Links), so each slot's upper bounds name the next
    // slot: r_i is x_i and every later x. Each size is valid. The chain has no outlives cycle: each slot is its own variable, its bounds
    // read once by OutlivesCycles and once by its CaseValue (CandidateSteps 2n, G1504 design.md r2.8's C4). AssertLinearChain asserts it at
    // n = 16 to 128.
    [Fact]
    public void ALetsChainOfOmittedSlotsGrowsLinearly()
        => this.AssertLinearChain([16, 32, 64, 128], 2, static n => LetChain(ChainView, "View<T>", "View<T>", n, false));

    // SPEC 15.3.6, 15.3.5 (G1504 design.md r2.8's C4): the chain row in Sink form, each slot contravariant (a stored Function Type's
    // parameter, the Callback row) and fit to `Sink<T>{a}`: r_i outlives a, and r_{i+1} outlives r_i, with no outlives cycle, so
    // each r_i is its own variable whose candidate is its strongest lower bound, a. Each size is valid. A contravariant row reads no upper
    // bound (ReadsLowerBounds), so its bounds are read once by OutlivesCycles (n steps); a set a close forms is born waiting and stays
    // waiting until that close ends (the RS key), so each slot but the last also reads the next slot's row once on each side (2(n - 1)
    // steps; CandidateSteps n + 2(n - 1) = 3n - 2, linear, nothing repeats). AssertLinearChain asserts it at n = 8 to 64 with at most
    // three steps per slot, this row alone (the owner's O-1055 (A)).
    [Fact]
    public void ALetsContravariantChainOfOmittedSlotsGrowsLinearly()
        => this.AssertLinearChain([8, 16, 32, 64], 3, static n => LetChain(ChainView + SinkView, "Sink<T>{a}", "Sink<T>", n, false));

    // SPEC 15.3.6, chapter 15 :445 (G1502's ring, a4l-c1 S1; G1504 design.md r2.8's C4): the chain row closed into a ring by
    // `r0 outlives r{n-1}`, so the n slots are one outlives cycle, one covariant variable V, the meet of every
    // x_i.source: each fit holds and each relation is V outlives V. Each size is valid. The ring is read once by OutlivesCycles and once by
    // V's CaseValue over its n members (CandidateSteps 2n; a walk per read-through atom was cubic). AssertLinearChain asserts it at
    // n = 16 to 128.
    [Fact]
    public void ALetsRingOfOmittedSlotsGrowsLinearly()
        => this.AssertLinearChain([16, 32, 64, 128], 2, static n => LetChain(ChainView, "View<T>", "View<T>", n, true));

    // SPEC 15.3.6, 15.4.4 (PLAN G2813): the chain and the ring rows' twins over `Option`, each value written in the initializer (`Option<View<T>{origin r_i}>`, `.Some(x_i)`)
    // with the same relations: the same Type and contract, so the same regions in the same one close and the same steps (CandidateSteps 2n).
    // One walk of each written Type reads every region's row (OccurrenceWork). Each size is valid. AssertLinearChain asserts it at
    // n = 16 to 128.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitializersChainOfSlotsGrowsAsItsAnnotatedTwin(bool ring)
        => this.AssertLinearChain([16, 32, 64, 128], 2, n => InitializerChain(n, ring));

    // SPEC 15.4.4 (PLAN G2813): n written Types of an initializer, each leaving its Origin open: n regions of the `let`, and one walk of
    // those Types reads every region's row.
    [Fact]
    public void AnInitializersOpenTypesAreWalkedOnceForAllRegions()
        => this.AssertLinearChain([16, 32, 64, 128], 2, static n => ChainView + $"func f<T>({string.Join(", ", Enumerable.Range(0, n).Select(static i => $"x{i}: View<T>"))}) -> ()\n    let t = ({string.Join(", ", Enumerable.Range(0, n).Select(static i => $"Option<View<T>>.Some(x{i}@move)"))})\npublic func main() => ()\n");

    // SPEC 15.4.4 (PLAN G2813): one Origin `y` of a local, named by n - 1 Types written in the initializer of a later `let`. Its first Type
    // leaves its Origin open, so the initializer infers that one region and walks each written Type once for it. Each size is valid. AssertLinearChain asserts it at n = 16 to 128.
    [Fact]
    public void ManyWrittenTypesOfOneSetAreWalkedOnceEach()
        => this.AssertLinearChain([16, 32, 64, 128], 2, static n =>
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f(z: ref/i32) -> i32\n    let h: Option<D{origin y}> = .None\n    let b = (Option<D>.Some(D.init(z))" +
            string.Concat(Enumerable.Repeat(", Option<ref{y}/i32>.None", n - 1)) + ")\n    return 0\npublic func main() => ()\n");

    // SPEC 15.3.6 (PLAN G2813): n slots of a `let`'s annotation, each outliving the next by its initializer (ChainSlots), bounded at the far end alone.
    // `above`: q bounds y0 from above, and every slot is q. Below: a value bounds the last slot from below, which gives no slot a candidate, for each reads
    // its upper side up to y0, and y0 reads y1 back; so every question runs to the chain's end and finds nothing. Whether a region has a candidate is one
    // kept answer per region (HasUpperCandidate), so no region walks the chain again to ask whether a bound takes part (CandidateSteps at most 4n; without
    // the kept answers and their walk 12,480 and 8,382 at n = 128). Both rows ask the upper side; the lower one is `lowers`'
    // (RegionsOverOwnRelationsAreAskedOncePerRegion). Each size is valid. AssertLinearChain asserts it at n = 16 to 128.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInitializersChainBoundedAtItsFarEndGrowsLinearly(bool above)
        => this.AssertLinearChain([16, 32, 64, 128], 4, n =>
            $"{ChainLink}func f(q: ref/i32, c: (ref{{q}}/i32) -> i32) -> i32\n    let b: ({(above ? $"(ref{{q}}/i32) -> ref{{origin y0}}/i32, {ChainSlots(n, "y0")}" : $"{ChainSlots(n)}, (ref{{y{n - 1}}}/i32) -> i32")}) = " +
            $"({string.Concat(Enumerable.Repeat("id, ", n - 1))}{(above ? "id" : "c@move")})\n    return 0\npublic func main() => ()\n");

    // SPEC 15.3.6, chapter 15 :445 (LR-cyc's l9-chain): a `var a` over `p: ref{static}/i32` and n - 1 contravariant slots, each
    // fit to the one before it, a fit to the last: a -> x1 -> ... -> x{n-1} -> a is one outlives cycle, one invariant variable of n
    // members whose covariant candidate is `static`, so keep(z1) holds. Each size is valid. The ring is read once by OutlivesCycles and once
    // by its CaseValue (CandidateSteps 2n), and A5 asks each member, which keep's proof takes as `static`, once whether that leaves out one of its bounds
    // (SPEC 15.3.6, 15.6.5, as revised for O-1106; LeavesOut), 3n: whether the member has an upper candidate, what its bound gives by its own position, and by
    // the chains of its lower bounds. No row is read twice for one of them. AssertLinearChain asserts it at n = 16 to 128.
    [Fact]
    public void AVarRingThroughContravariantSlotsGrowsLinearly()
        => this.AssertLinearChain([16, 32, 64, 128], 5, static n => VarRing(n, 0, 1));

    // SPEC 15.3.6, 15.4.4, 15.6.1 (the owner's O-799 (P); PLAN G2188): a `let` slot that waits for its body's end, in five forms of size n,
    // each valid: one waiting slot over a `var` chain of n, n slots each over its own `var`, one slot over a `var` ring of n, n equality
    // comparisons over one waiting slot (each is decided at the close by one find of its other direction, ComparedRowHolds), and a chain
    // of n slots, each equal to the one before and bounding a further slot (each reads the waiting slot in one step, WaitingValue); and, in two more,
    // n locals that assignments in two branches initialize, each by itself (given) or each from the one before (given-chain; 15.4.4). Each
    // region is published once (CloseMembers), and the steps and region reads grow linearly (n = 16 to 128, asserted).
    [Theory]
    [InlineData("chain")]
    [InlineData("own")]
    [InlineData("ring")]
    [InlineData("compared")]
    [InlineData("equal")]
    [InlineData("given")]
    [InlineData("given-chain")]
    public void AWaitingCloseGrowsLinearly(string form)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(Waiting(form, n));
            return (metrics.CandidateSteps, metrics.RegionReads, metrics.CloseMembers, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"{form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.CandidateSteps).ToArray(), rows.Select(static x => x.RegionReads).ToArray(), rows.Select(static x => x.CloseMembers).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }
    }

    // SPEC 15.8.2, 15.3.6: n slots, each asked to be one with the next, the last with one of `static`: relations that only check, which lead from the first region to `static` (LowersLead). Where the
    // result names the first (one), the walk reads each region once (CheckedSteps, linear); where it names every region (all), it is asked once for each, so at most quadratically. None without
    // such a relation. n = 25 to 100, asserted.
    [Theory]
    [InlineData("one", 2.2)]
    [InlineData("all", 4.5)]
    public void RelationsThatOnlyCheckAreWalkedOncePerRegion(string form, double growth)
    {
        int[] sizes = [25, 50, 100];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                "func same<T is U, U>(x: ref/T, y: ref/U)\n    return\npublic func main()\n    let mk = func [] ()\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"        var n{i}: Option<C{{origin r{i}}}> = .None\n")) + "        let s: Option<C{static}> = .None\n" +
                string.Concat(Enumerable.Range(0, n).Select(i => $"        same(n{i}@ref, {(i + 1 < n ? $"n{i + 1}" : "s")}@ref)\n")) +
                $"        return {(form == "one" ? "n0@move" : $"({string.Join(", ", Enumerable.Range(0, n / 5).Select(static i => $"({string.Join(", ", Enumerable.Range(i * 5, 5).Select(static k => $"n{k}@move"))})"))})")}\n    let r = mk()\n");
            return (metrics.CheckedSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"{form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.True(rows[0].CheckedSteps >= sizes[0] && MirBorrowsTest.Grows(rows.Select(static x => x.CheckedSteps).ToArray(), growth), string.Join(' ', rows));
    }

    // SPEC 15.3.6, 15.4.4 (PLAN G3240): n calls against their reading order, each waiting for a `let` slot of its own that waits for the next one's result through a `var`,
    // so that a body's end has 2n waits and the last alone reads an Origin of the caller. Each call is solved once at its place and once more after the closes, whatever n is
    // (CallCaseSteps, linear), and that solve reads the chain ahead of it, whose regions have no value yet, so the steps grow at most quadratically (n = 25 to 200, asserted).
    [Fact]
    public void WaitingCallsBehindWaitingClosesAreSolvedOnceMoreEach()
    {
        int[] sizes = [25, 50, 100, 200];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                "func same {origin x0} (x: Option<C{x0}>) -> Option<C{x0}> => x@move\nfunc f(p: C) -> i32\n    var v0: Option<C{origin h}> = .None\n" + string.Concat(Enumerable.Range(0, n).Select(static i =>
                $"    var v{i + 1}: Option<C{{origin h{i}}}> = .None\n    let e{i}: Option<C{{origin l{i}}}> = v{i + 1}@move\n    let m{i} = same(e{i}@move)\n    v{i} = m{i}@move\n")) +
                $"    v{n} = .Some(p@move)\n    return 0\npublic func main() => ()\n");
            return (metrics.CallCaseSteps, metrics.CloseMembers, metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows.Zip(sizes), x => Assert.Equal((rows[0].CallCaseSteps / sizes[0] * x.Second, x.Second), (x.First.CallCaseSteps, x.First.CloseMembers)));
        var steps = rows.Select(static x => x.CandidateSteps).ToArray();
        Assert.True(MirBorrowsTest.Grows(steps[..3], 4.5) && MirBorrowsTest.Grows(steps[1..], 4.5), string.Join(' ', rows));
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5 (PLAN G3240): n calls, each waiting for a `var` of its own (each) or for one (one), and a `let` chain over their results, whose i-th slot names
    // i of the calls' regions in one meet: the slot's value is read again once, when the last of these has its value, so the steps grow at most quadratically (n = 5 to 40,
    // asserted; `each`: 257, 947, 3,602, 14,012). Read again for each of them it took 363, 1,733 and 9,473 steps at n = 5, 10, 20. Each size is valid.
    [Theory]
    [InlineData("each", "")]
    [InlineData("each", ": Option<ref/i32>")]
    [InlineData("one", "")]
    public void AValueOfManyWaitedRegionsIsReadAgainOnce(string form, string written)
    {
        int[] sizes = [5, 10, 20, 40];
        var rows = sizes.Select(n => Measured("struct K {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func pt {origin x0} (we: Option<ref{x0}/i32>, wd: Option<K{x0}>) -> (Option<ref{x0}/i32>, Option<K{x0}>) => (we, wd@move)\n" +
            "func dupk(p: ref/i32) -> Option<K{p}>\n    return .None\nfunc un {origin g} (e: Option<ref{g}/i32>) -> ref{g}/i32 => $abort(\"none\")\n" +
            "func f(n: i32, d: ref/i32, d2: ref/i32, ec: ref/i32) -> ref{d}/i32\n    d2 outlives ec\n    d2 outlives d\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    var b{i}: Option<ref/i32> = .None\n")) +
            string.Concat(Enumerable.Range(0, n).Select(i => $"    let l{i} = pt(b{(form == "one" ? 0 : i)}, dupk(ec))\n")) + "    let m0 = l0.0\n" +
            string.Concat(Enumerable.Range(1, n - 1).Select(i => $"    let m{i}{written} = if n == {i} => m{i - 1} else => l{i}.0\n")) + $"    let t = un(m{n - 1})\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    b{i} = .Some(d2)\n")) + "    return t\npublic func main() => ()\n")).ToArray();
        output.WriteLine($"{form}{written}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.5, static x => x.CandidateSteps);
    }

    // SPEC 15.3.4, 15.6.5 (PLAN G2918): n nested signatures, each with a result over a `var` region that its input proves at the region's value, z:
    // each region's own (own), or one of a chain (chain). Their rows wait for the body's end, where one round asks each (SettleSignatureRows). Each size
    // is valid. The premise requests, the region reads and the candidate steps grow linearly (n = 16 to 128, asserted; every counter and the time are
    // printed).
    [Theory]
    [InlineData("own")]
    [InlineData("chain")]
    public void NestedSignaturesRowsAreSettledLinearly(string form)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured("func f<T>(z: ref/i32) -> ref{z}/i32\n    var r0 = z\n" + string.Concat(Enumerable.Range(1, n).Select(i =>
            $"    var r{i} = {(form == "own" ? "z" : $"r{i - 1}")}\n    let d{i} = func [] (w: ref{{z}}/T) -> Option<ref{{r{i}}}/T> => .None\n" +
            (form == "own" ? $"    let e{i}: Option<ref{{z}}/ref{{r{i}}}/i32> = .None\n" : string.Empty))) +
            $"    return r{n}\npublic func main() => ()\n")).ToArray();
        output.WriteLine($"{form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.Requests, static x => x.RegionReads, static x => x.CandidateSteps);
    }

    // RS-0b3 (RegionSolution's baseline: the `var` ring at b = 1; DECISIONS R7-M222, PLAN G1584; SPEC 15.2.3, 15.3.6, 8.15.2): the ring
    // above under b = 0 or 1 `owner or ref` binders, Owned judged over z1 alone or over every slot z1 .. z{n-1}. Each size is valid: in
    // each borrow pattern the ring is one outlives variable whose candidate is `static`. A slot's read reads the slots after it in turn.
    // At b = 0 each is read once per version (ValueIn's memo), so the counters grow linearly. At b = 1 a pattern's read is a row of the
    // region table (ValueIn's reads per case, each case variable's meet harvested into its members' request rows), so one slot's judgment
    // and every slot's grow linearly too (n = 16 to 128, asserted; every counter and the time are printed). RS-3 c1 tightened every slot's
    // from its parent's quadratic candidate steps (factor 4.5).
    [Theory]
    [InlineData(0, true, 2.5)]
    [InlineData(1, false, 2.5)]
    [InlineData(1, true, 2.5)]
    public void AVarRingIsReadAnewInEachBorrowPattern(int binders, bool every, double factor)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(VarRing(n, binders, every ? n - 1 : 1))).ToArray();
        output.WriteLine($"var ring b {binders}, {(every ? "every slot" : "z1")}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrows(rows, factor);
    }

    // SPEC 15.3.6 (PLAN G2420): a ring of n `var` regions v_i, one variable, each over its own later `let` region h_i without a candidate,
    // which reaches only w, one more without a candidate, and x: each h_i is left out of the ring's candidate z and checked against it,
    // x -> w -> h_i -> z, which `x outlives z` proves, so each size is valid. A5 asks the check at every member (ReadsShorter); the
    // first ask in a case reads the ring once and answers every member (RegionTable's leftRows), so the exclusion's walks (CandidateSteps)
    // grow linearly with n = 16 to 128 (asserted; every counter and the time are printed). Asked member by member, each ask read the whole
    // ring: quadratic (G2420's p1, `artifacts/units/g2420/design/scale/`: n = 1,600 took 80 s against dev's 7 s).
    [Fact]
    public void ARingsLeftOutBoundsAreCheckedOncePerCase()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(static n => Measured(LeftOutRing(n))).ToArray();
        output.WriteLine($"left-out ring, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps);
    }

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G3045): what a nested body supplies at h, a region of the body around it, read through the nested bodies' own
    // regions, each once in a reading (ReadAbove), so the steps grow linearly in n; each program is valid as b outlives o. `bodies`: n bodies, each inside
    // the last, whose variable takes the next one's inferred result; `locals`: a chain of n variables of one body; `ring`: that chain closed (n = 25 to
    // 200, asserted; every counter and the time are printed).
    [Theory]
    [InlineData("bodies")]
    [InlineData("locals")]
    [InlineData("ring")]
    public void WhatNestedBodiesSupplyIsReadLinearly(string form)
    {
        int[] sizes = [25, 50, 100, 200];
        var rows = sizes.Select(n => Measured(NestedSupplies(form, n))).ToArray();
        output.WriteLine($"nested supplies, {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);
    }

    // SPEC 15.8.2, 15.6.4 (PLAN G3093): a call in a nested body supplies what its callee may store by each premise of a parameter, those that an argument's own Type
    // proves included, so each premise is recorded once more at the call (RecordContractSupply), and the walks grow linearly in the n parameters: all of them
    // proving one relation (`one`), or each its own at a region of its own (`each`); also where the callee is handed to a Callable Constraint with n inputs
    // (`handed`), or n times to one with a region of its own each time (`hand-overs`; AddHandedBy), which compares its contract once more, or given n times by `=` to a place of its own (`stored`; PLAN G3445). So are the clauses inside the subjects of a callee's Constraints (PLAN G3920): n calls
    // with one each (`constrained`), or one call with n (`constraints`). Each program is valid as b outlives o (n = 5 to 40, asserted).
    [Theory]
    [InlineData("one")]
    [InlineData("each")]
    [InlineData("handed")]
    [InlineData("hand-overs")]
    [InlineData("stored")]
    [InlineData("constrained")]
    [InlineData("constraints")]
    public void WhatACallSuppliesByProvenPremisesIsRecordedLinearly(string form)
    {
        int[] sizes = [5, 10, 20, 40];
        var sources = sizes.Select(n => ProvenPremises(form, n)).ToArray();
        var rows = sources.Select(static x => Measured(x)).ToArray();
        var parts = sources.Select(static x => CarriedMetrics(x).WellFormedParts).ToArray();
        output.WriteLine($"proven premises, {form}, n {string.Join(", ", sizes)}: parts {string.Join(", ", parts)}; {string.Join(' ', rows)}");
        Assert.True(MirBorrowsTest.Grows(parts[..3], 2.5) && MirBorrowsTest.Grows(parts[1..], 2.5), string.Join(", ", parts));
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);

        static string ProvenPremises(string form, int n)
        {
            string Each(string separator, Func<int, string> text) => string.Join(separator, Enumerable.Range(0, n).Select(text));
            var (header, inputs, locals, arguments) = form is "one" or "handed"
                ? ("origin p, origin q", $"x: ref{{p}}/i32, s: uniq/ref{{q}}/i32, {Each(", ", static i => $"w{i}: Option<ref{{q}}/ref{{p}}/i32>")}",
                    "            var t: Option<C{origin r}> = .None\n            var y0: ref{r}/i32 = o\n            let g: Option<ref{r}/ref{b}/i32> = .None\n", $"z, y0@uniq, {Each(", ", static _ => "g")}")
                : (Each(", ", static i => $"origin p{i}, origin q{i}"),
                    Each(", ", static i => $"x{i}: ref{{p{i}}}/i32, s{i}: uniq/ref{{q{i}}}/i32, w{i}: Option<ref{{q{i}}}/ref{{p{i}}}/i32>"),
                    Each(string.Empty, static i => $"            var t{i}: Option<C{{origin r{i}}}> = .None\n            var y{i}: ref{{r{i}}}/i32 = o\n            let g{i}: Option<ref{{r{i}}}/ref{{b}}/i32> = .None\n"),
                    Each(", ", static i => $"z, y{i}@uniq, g{i}"));
            var (app, call) = form is "one" or "each" ? (string.Empty, $"take({arguments})")
                : form == "stored" ? ("func made(a: ref/i32, c: ref/i32) -> ((ref{a}/i32, uniq/ref{c}/i32, Option<ref{c}/ref{a}/i32>) -> ()) => one\nfunc one {origin p, origin q} (x: ref{p}/i32, s: uniq/ref{q}/i32, w: Option<ref{q}/ref{p}/i32>) => ()\n",
                    Each("\n            ", static i => $"let h{i}: (ref{{b}}/i32, uniq/ref{{r{i}}}/i32, Option<ref{{r{i}}}/ref{{b}}/i32>) -> ()\n            h{i} = made(z, y{i})"))
                : form is "constrained" or "constraints" ? ("contract Gs<A, Q>\n    func gs(x: A, s: uniq/Q)\nstruct Two {origin p, origin q}\n    p outlives q\n    Self is Gs<ref{p}/i32, ref{q}/i32>\n    public init() => ()\n" +
                    "    public func gs(x: ref{p}/i32, s: uniq/ref{q}/i32) => s@follow = x\nfunc runs<T is Gs<A, Q>, A, Q>(x: A, s: uniq/Q)\n    T.gs(x@move, s)\n" +
                    $"func all<A, {Each(", ", static i => $"T{i} is Gs<A, Q{i}>, Q{i}")}>(x: A, {Each(", ", static i => $"s{i}: uniq/Q{i}")})\n    return\n",
                    form == "constrained" ? Each("\n            ", static i => $"runs<Two{{p: b, q: r{i}}}, ref{{b}}/i32, ref{{r{i}}}/i32>(z, y{i}@uniq)")
                        : $"all<ref{{b}}/i32, {Each(", ", static i => $"Two{{p: b, q: r{i}}}, ref{{r{i}}}/i32")}>(z, {Each(", ", static i => $"y{i}@uniq")})")
                : form == "hand-overs" ? ("func one {origin p, origin q} (x: ref{p}/i32, s: uniq/ref{q}/i32, w: Option<ref{q}/ref{p}/i32>) => ()\nfunc app<F is Callable<(A, B, W) -> ()>, A, B, W>(f: ref/F, x: A, s: B, w: W)\n    f(x@move, s@move, w@move)\n",
                    $"let h = one\n            {Each("\n            ", static i => $"app(h@ref, z, y{i}@uniq, g{i})")}")
                : ($"func app<F is Callable<(A, B, {Each(", ", static _ => "W")}) -> ()>, A, B, W>(f: ref/F, x: A, s: B, {Each(", ", static i => $"w{i}: W")})\n    f(x@move, s@move, {Each(", ", static i => $"w{i}@move")})\n", $"let h = take\n            app(h@ref, {arguments})");
            return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                $"func take {{{header}}} ({inputs}) => ()\n{app}func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n    b outlives o\n    let f = func [o, b] ()\n        var hh: Option<C{{origin h}}> = .None\n" +
                "        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
                $"        let w = func [e, o] (z: ref{{b}}/i32) -> ref{{h and o}}/i32\n{locals}            {call}\n            return y0\n        return w(b)\n    return f@move()\npublic func main() => ()\n";
        }
    }

    // SPEC 15.3.6, 15.4.4 (PLAN G3166): a bound of a meet is read again when a region that the meet names is published (Binding.HandUnread), once per publication: n meets that name one region of
    // their declaration, each with a bound of its own (`meets`); one meet over n regions of it (`regions`); a chain of n calls, each with a meet of its own two regions (`calls`). The walks grow
    // linearly (n = 16 to 128, asserted; every counter and the time are printed). Each program is valid as n outlives e.
    [Theory]
    [InlineData("meets")]
    [InlineData("regions")]
    [InlineData("calls")]
    public void ABoundOfAMeetIsReadAgainOncePerPublication(string form)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(MeetsReadAgain(form, n))).ToArray();
        output.WriteLine($"meets read again, {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);

        static string MeetsReadAgain(string form, int n)
        {
            string Each(string separator, Func<int, string> text) => string.Join(separator, Enumerable.Range(0, n).Select(text));
            var body = form switch
            {
                "meets" => $"    let x: (Option<D{{origin m}}>, Option<ref{{m}}/i32>, {Each(", ", static _ => "Option<ref{d and m}/i32>")}) = (.None, a0, {Each(", ", static _ => ".Some(n)")})\n",
                "regions" => $"    let x: ({Each(", ", static i => $"Option<D{{origin m{i}}}>, Option<ref{{m{i}}}/i32>")}, Option<ref{{d and {Each(" and ", static i => $"m{i}")}}}/i32>) = ({Each(", ", static _ => ".None, a0")}, .Some(n))\n",
                _ => Each(string.Empty, static i => $"    let r{i} = tri(a0, a0, {(i == 0 ? ".Some(n)" : $"r{i - 1}")})\n"),
            };
            return "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
                "func tri {origin a, origin b} (x: Option<ref{a}/i32>, y: Option<ref{b}/i32>, z: Option<ref{a and b}/i32>) -> Option<ref{a and b}/i32> => z\n" +
                "func k(p: ref/i32, n: ref/i32, e0: ref/i32) -> ref{e0}/i32\n    p outlives e0\n    n outlives e0\n    var d = p\n    let a0: Option<ref{d}/i32> = .None\n" + body +
                "    let q: Option<ref{d}/i32> = .None\n    let c = func [q] (z: ref{d}/i32) -> ref{e0}/i32 => z\n    return c(d)\npublic func main() => ()\n";
        }
    }

    // RS-4b R1 (SPEC 15.3.6's reading-cycle sentence, 15.6.5's choices; design §6's ring row): a ring of n `var` regions joined by meet
    // ends, r_i outlives (r_{i+1} and t), or (r_{i-1} and t) where `reverse`, closed at the last, each over its own h_i.s (which outlives
    // t), with d carrying r0 and judging `r0 outlives t`. Each size is valid: each region's meet end reads its ring operand through that
    // operand's chain end h_i.s (EndsIn), on one partition of the ring per case, so the candidate steps, requests and case solves grow
    // linearly in n (n = 16 to 128, asserted; NamesInTurn's walk per operand per ask was quadratic); every counter and the time are
    // printed. The proofs' insertions are CaseSolves x (2n + 8) less 2: each solve's premise closure inserts the body graph over the n
    // signature premises, the proof engine's cost per solve, not the ring read's (dev's: about twice, with 2n + 1 solves).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMeetRingIsReadThroughOnePartitionPerCase(bool reverse)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(MeetRing(n, reverse))).ToArray();
        output.WriteLine($"meet ring{(reverse ? ", reversed" : string.Empty)}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests, static x => x.CaseSolves);
    }

    // RS-4b R1's class (M's rs-4b ruling 4 C2; SPEC 15.6.5: "for each choice of one fixed or finite Origin per operand"): r outlives a
    // meet of m regions a_j, each on r's reading cycle (a_j outlives (r and t)) and over c unrelated fixed h_j_k, so EndsIn reads the
    // meet as c^m ends, one per combination; hr outlives each h_0_k and t, so r's candidate is hr and d's `r outlives t` holds. Each size
    // is valid. The class, asserted at each size against its bound: the requests linear in c, at most 6m(c + 2) (each region read once);
    // the proofs' insertions at most 5 c^m times the program's (2m + 1)c + m + 3 relations (one proof per combination, each closing over
    // the relations: SPEC 15.3.6's lower bounds, "a meet once for each choice of its operands"; M's rs-4b rulings 4 C2, 22.2). m = 1:
    // c = 1 to 8; m = 2: c = 1 to 4, as 8 x 8 combinations reach the ownership storage limit, as on dev. The time is the less of two runs,
    // printed and bounded (10 s).
    [Theory]
    [InlineData(1, new[] { 1, 2, 4, 8 })]
    [InlineData(2, new[] { 1, 2, 3, 4 })]
    public void AMeetOfRingOperandsIsReadOncePerCombinationOfTheirChoices(int m, int[] sizes)
    {
        var rows = sizes.Select(c => RingChoices(m, c)).Select(static x => (First: Measured(x), Second: Measured(x))).Select(static x => x.First with { Ms = Math.Min(x.First.Ms, x.Second.Ms) }).ToArray();
        var text = $"ring choices m {m}, c {string.Join(", ", sizes)}: {string.Join(' ', rows)}";
        output.WriteLine(text);
        for (var i = 0; i < sizes.Length; i++)
        {
            var (c, relations) = (sizes[i], (((2 * m) + 1) * sizes[i]) + m + 3);
            Assert.True(rows[i].Requests <= 6 * m * (c + 2) && rows[i].Insertions <= 5 * Math.Pow(c, m) * relations, text);
            Assert.InRange(rows[i].Ms, 0, 10_000);
        }
    }

    // PLAN G2458 (SPEC 15.3.6: "a meet once for each choice of its operands"): where the ends of a meet's operands are meets that are read on,
    // the work follows the ends that remain, not the orders they are reached in. `ladder`: x over n regions, each over two meets of the
    // next, over a or b, so 2^n paths lead to the two ends a and b of each rung: each rung is read over those below it, so the steps are
    // quadratic in n and the requests linear. `ends`: two operands on x's cycle, each over n meets, so n^2 ends remain. Each size is valid;
    // the time is printed.
    [Theory]
    [InlineData("ladder", new[] { 8, 16, 32, 64 })]
    [InlineData("ends", new[] { 1, 2, 4 })]
    public void AMeetOfMeetsIsReadByTheEndsThatRemain(string form, int[] sizes)
    {
        var rows = sizes.Select(n => Measured(form == "ladder" ? MeetLadder(n) : MeetEnds(n))).ToArray();
        output.WriteLine($"meet {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.True(form == "ladder" ? MirBorrowsTest.Grows([.. rows.Select(static x => x.Requests)], 2.5) : rows[^1].Requests <= 5 * rows[^2].Requests, string.Join(' ', rows));
        Assert.True(MirBorrowsTest.Grows([.. rows.Select(static x => x.CandidateSteps)], 4.5), string.Join(' ', rows));
    }

    // PLAN G2458 (SPEC 15.3.6, 15.6.5): AMeetRingIsReadThroughOnePartitionPerCase's ring, each r_i outliving a `let` region v_i without a
    // candidate (which outlives h_i, which outlives t): v_i is no lower bound of r_i (SPEC 15.3.6 as revised for O-1110 4; the form that takes v0 is
    // ring1-i, MirOriginsTest), so h_i is r_i's candidate, and a choice of each meet that names r_i. (h_j and t) is t (SPEC
    // 15.2.2), in which each (v_j and t) lies, so a region keeps three bounds, and each such candidate is read once: the steps
    // and the requests are linear in n. Each size is valid; the largest is timed, the less of two runs.
    [Fact]
    public void ARegionThatStandsOnAMeetRingIsReadOncePerRegion()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(StandingRing(n))).ToArray();
        var last = Measured(StandingRing(sizes[^1]));
        var text = $"ring of regions that stand, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}";
        output.WriteLine(text);
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);
        Assert.True(Math.Min(rows[^1].Ms, last.Ms) <= 10_000, text);
    }

    // PLAN G2458 (SPEC 15.3.6; design-k0k3 section 8's fan): x over z and n `let` regions without a candidate, each over the first of n `var`
    // regions in a chain that every one's way shares and that reaches nothing: none takes part in x's candidate, and the exclusion follows
    // the chain once for all of them (LeadsToOrigin's exclusionOpen), so the steps are linear in n. Where the first is over each `let` region and
    // each is over a meet with the next (`meets`), the last without a choice, none gives one (ReachWalk; SPEC 15.6.5), and the candidate reads a
    // choice per meet, each over the cycle partition while the body is being bound: at most quadratic. Each size is valid (x = z; labels: `units/g2199/review-final/labels.md` fan-v-sN).
    [Theory]
    [InlineData(false, 2.5)]
    [InlineData(true, 4.1)]
    public void LetEndsWithNoCandidateAreReadOnce(bool meets, double factor)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n => Measured(LetEndsOverAChain(n, meets))).ToArray();
        output.WriteLine($"let ends over one chain, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, factor, static x => x.CandidateSteps);
    }

    // PLAN G2199 (SPEC 15.6.5: "a meet with an operand that has no choice gives none"): n `var` regions xa_i, each over z and over a meet with va0,
    // which lies under a chain of n variables that names no end: each asker reads the chain while the body is being bound, where no table keeps it,
    // each region of it once (HasCandidateBy's answer, kept while the rows stand), so the steps are at most quadratic in n. Each size is valid (xa_i = z).
    [Fact]
    public void AnOperandWithoutACandidateIsReadOncePerAsker()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(AskersOfOneOperand(n))).ToArray();
        output.WriteLine($"askers of one operand under a chain, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.1, static x => x.CandidateSteps);
    }

    // PLAN G2654 (SPEC 15.3.6: "equal and solved as one"): n nodes in one array literal, each omitting its argument's Origin over a Borrow of its own:
    // each Origin is a region whose value its declaration's one close forms, never a meet for each Borrow read so far, so the meets are linear in n.
    // Each size is valid; the largest is timed, the less of two runs.
    [Fact]
    public void OmittedOriginsFormOneMeetEach()
    {
        int[] sizes = [16, 32, 64];
        var rows = sizes.Select(static n => CarriedMetrics(NodesInOneLiteral(n)).Unions).ToArray();
        var ms = Math.Min(Measured(NodesInOneLiteral(sizes[^1])).Ms, Measured(NodesInOneLiteral(sizes[^1])).Ms);
        var text = $"nodes in one literal, n {string.Join(", ", sizes)}: unions {string.Join(' ', rows)}, {ms} ms";
        output.WriteLine(text);
        Assert.True(MirBorrowsTest.Grows(rows, 2.5) && ms <= 10_000, text);
    }

    // SPEC 15.4.2 (row 1), 8.2.3, 15.2.2: a signature whose inputs omit n Origins, restated by a header, by a function and by a local, and one whose Type names n of
    // them again in one meet: each is found among its signature's own, and compared by its number. The largest is timed, the less of two runs.
    [Theory]
    [InlineData("inputs")]
    [InlineData("meet")]
    public void ASignatureOfManyOmittedOriginsIsReadInTime(string form)
    {
        int[] sizes = [32, 64, 128];
        var ms = sizes.Select(n => Math.Min(Time(ManyOmitted(form, n)), Time(ManyOmitted(form, n)))).ToArray();
        var text = $"omitted Origins of one signature, {form}, n {string.Join(", ", sizes)}: {string.Join(' ', ms)} ms";
        output.WriteLine(text);
        Assert.True(ms[^1] <= 10_000, text);

        static long Time(string source)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = MinimalEmissionTest.Analyze(source);
            var ms = watch.ElapsedMilliseconds;
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return ms;
        }

        static string ManyOmitted(string form, int n)
        {
            string Each(string separator, Func<int, string> text) => string.Join(separator, Enumerable.Range(0, n).Select(text));
            if (form == "inputs")
            {
                var (types, header) = (Each(", ", static _ => "Option<ref/i32>"), Each(", ", static i => $"a{i}: Option<ref/i32>"));
                return $"func use(on: ({types}) -> i32) -> i32 => on({Each(", ", static _ => ".None")})\nfunc each({header}) -> i32 => 1\n" +
                    $"func go() -> i32\n    let f: ({types}) -> i32 = each\n    return use(f@move) + use(func [] ({header}) -> i32 => 2)\npublic func main() => ()\n";
            }

            return $"struct Many {{{Each(", ", static i => $"origin s{i}")}, origin m}}\n    public let v: (Option<ref{{m}}/i32>, {Each(", ", static i => $"Option<ref{{s{i}}}/i32>")})\ncontract K\n    associate A\n" +
                $"struct Src {{{Each(", ", static i => $"origin o{i}")}}}\n    Self is K\n    associate K.A is Many{{{Each(", ", i => $"s{i}: o{n - 1 - i}")}, m: {Each(" and ", static i => $"o{i}")}}}\n" +
                "func use(on: (Src.(K).A) -> i32) => ()\nfunc go(f: (Src.(K).A) -> i32)\n    let g: (Src.(K).A) -> i32 = f@move\n    use(g@move)\npublic func main() => ()\n";
        }
    }

    // PLAN G2199 (SPEC 15.3.6: "without passing that other", in each case the case variable that the bound is recorded on): n `var` regions that are one
    // variable where s is a borrow and n where it is an owner, each under a `let` region without a candidate that leads on into one chain of n
    // that reaches nothing: the chain is followed once where they are one and once for each where they are apart, as each passes another "that
    // other", so the steps are at most quadratic in n. Each size is valid (a0 = z).
    [Fact]
    public void ABoundIsFollowedOncePerCaseVariableItIsRecordedOn()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(BoundsOfASplitVariable(n))).ToArray();
        output.WriteLine($"bounds of a split variable, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.1, static x => x.CandidateSteps);
    }

    // PLAN G2199 U4 (SPEC 15.3.6: "at each variable reached, only the bounds of the variable's own row"): x over u and z, t0 over t1 over ..
    // over tn over u and a1, each t_i an invariant `var` region: from u each is read by its upper bounds, as its cycle has one that
    // names none of it (Bounded), up to t0, which reaches nothing. Bounded reads the regions above each t_i, once per cycle and case, so
    // the steps are at most n^2 / 2 (design section 3's named bound). Each size is valid (x = z); the time is printed.
    [Fact]
    public void AnInvariantChainIsReadUpwardOncePerRegion()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(InvariantChain(n))).ToArray();
        output.WriteLine($"invariant chain, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.1, static x => x.CandidateSteps);
    }

    // PLAN G2199 U3 (SPEC 15.3.6: "the body's Proven relations ... also prove the one they lead from to outlive the other"): x over u and
    // y, u over q0 over ... over q(n-1) over z, each q_i a `var` region (an inner node), `z outlives y`; a comparison reads the way down
    // from its longer end once per request (AddBodyRelations), each inner node once: the steps and the requests are linear in n. Each size is
    // valid: u has no candidate, so it is no lower bound of x, whose ends are z and y (SPEC 15.3.6 as revised for O-1110 4): x = z, which the Closure
    // takes. The form that takes u, as this row did, is way0-i (MirOriginsTest's AVarRegionsLowerBoundsAreWhatItsRelationsLeadTo). The time is printed.
    [Fact]
    public void ABodysRelationsAreReadOnceAlongTheirWay()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(BodyWay(n))).ToArray();
        output.WriteLine($"body way, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);
    }

    private const string ChainLink = "func id(z: ref/i32) -> ref{z}/i32 => z\n";

    // PLAN G2483 (SPEC 15.3.6: "determined without own relations"): whether a region has a candidate is asked once per region, side and case and kept while
    // the rows stand (HasCandidateBy), so n regions, each over its own relation and the next one alone, cost steps linear in n: `lets`, n slots of one `let`
    // in a chain of its initializer's relations (ChainSlots), each below q; `plain`, the same with no own relation, whose publication searched every earlier
    // slot (quadratic); `lowers`, n contravariant `var` regions, each read by a Closure; `ring`, n slots of one `var` that outlive each other in a ring.
    // Nothing is reached, so each is followed to its end. Each size is valid; the time is printed.
    [Theory]
    [InlineData("lets")]
    [InlineData("plain")]
    [InlineData("lowers")]
    [InlineData("ring")]
    public void RegionsOverOwnRelationsAreAskedOncePerRegion(string form)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n => Measured(OwnRelations(form, n))).ToArray();
        output.WriteLine($"own relations, {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps);
    }

    // PLAN G2483, G2514 (SPEC 15.3.6: "an equality that follows from ... the Origin conditions that the declared Types ... publish ..., taken together";
    // 15.2.2; the owner's O-1042 (A)): a `let` and a `var` of a Type of n slots, each published to outlive the next (chain), in `ring` the last the first,
    // which makes the n one, in `eq` each outlived by the next too, so equal to it, with the `var`'s last fixed to p by a Type of its annotation, and in `meet` the ring fixed so to
    // (p and q) (the meet's laws), the fixed slot read in a nested signature: the clauses are read once for the Type, not once per slot,
    // and closed in one pass (CloseEqualities; a second round for the meet), so the arcs read and the steps are linear in n. Each size is valid; the time
    // is printed.
    [Theory]
    [InlineData("chain")]
    [InlineData("ring")]
    [InlineData("eq")]
    [InlineData("meet")]
    public void PublishedRelationsAreClosedInOnePass(string form)
    {
        int[] sizes = [25, 50, 100, 200];
        var rows = sizes.Select(n => Measured(LocalOriginClauseTest.EqlType + $"struct L {{{string.Join(", ", Enumerable.Range(0, n).Select(static k => $"origin a{k}"))}}}\n" +
            string.Concat(Enumerable.Range(1, n - 1).Select(i => $"    a{i - 1} outlives a{i}\n" + (form == "eq" ? $"    a{i} outlives a{i - 1}\n" : string.Empty))) +
            (form is "ring" or "meet" ? $"    a{n - 1} outlives a0\n" : string.Empty) +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    public let p{i}: Option<ref{{a{i}}}/i32>\n")) +
            $"func f(p: ref/i32, q: ref/i32) -> i32\n    let k: Option<L{{{Slots("y", n)}}}> = .None\n    var j: {Slot(form, n)}" +
            "    return 0\npublic func main() => ()\n")).ToArray();
        output.WriteLine($"published {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.EqualityClauses);

        static string Slots(string name, int n) => string.Join(", ", Enumerable.Range(0, n).Select(i => $"a{i}: origin {name}{i}"));

        static string Slot(string form, int n) => form switch
        {
            "eq" => $"(Option<L{{{Slots("z", n)}}}>, Option<Eql{{a: z{n - 1}, b: p}}>) = (.None, .None)\n    let lift = func [] (v: ref{{z0}}/i32) -> ref{{p}}/i32 => v\n",
            "meet" => $"(Option<L{{{Slots("z", n)}}}>, Option<Eql{{a: z0, b: p and q}}>) = (.None, .None)\n    let lift = func [] (v: ref{{z{n - 1}}}/i32) -> ref{{p and q}}/i32 => v\n",
            _ => $"Option<L{{{Slots("z", n)}}}> = .None\n",
        };
    }

    // PLAN G2483 (SPEC 15.3.6, 8.15.2): y over its own relation, asked for in the cases alone that a binder met by the question makes (TakenBounds). `let`:
    // none is met, so it is asked once however many binders are in scope, also beyond the case bound (n = 24), where the definition has its CaseLimit
    // record and its body is still bound. `var`: y also over n regions without a candidate, the i-th where the i-th binder is a borrow, so each of the
    // 2^n cases within the bound reads the row and those regions, at most twice. The counts are printed.
    [Theory]
    [InlineData("let", new[] { 2, 6, 24 })]
    [InlineData("var", new[] { 2, 4, 6 })]
    public void AnOwnRelationIsAskedForInTheCasesThatCanChangeItAlone(string form, int[] binders)
    {
        var steps = binders.Select(n =>
        {
            var each = Enumerable.Range(0, n).ToArray();
            var c = Carried("struct D {origin s}\n    Self is Copy\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
                $"func f<{string.Join(", ", each.Select(static i => $"s{i}/T{i}"))}>(q: ref/i32) -> i32\n" + string.Concat(each.Select(static i => $"    s{i} is owner or ref\n")) +
                $"    {form} b: (Option<D{{origin y}}>, Option<ref{{y}}/ref{{q}}/i32>) = (.None, .None)\n" +
                (form == "let" ? "    let e: Option<ref{y}/i32> = .None\n" : string.Concat(each.Select(static i => $"    var v{i}: Option<D{{origin x{i}}}> = .None\n    let e{i}: Option<s{i}{{y}}/ref{{x{i}}}/i32> = .None\n")) +
                    "    let d = func [b@move] (w: ref{y}/i32) -> i32 => 0\n") + "    return 0\npublic func main() => ()\n");
            var metrics = new OriginProofMetrics();
            c.Binding.OriginProofMetrics = metrics;
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            Assert.Equal(n > 6 ? [DiagnosticCode.OwnershipCaseLimit_Kd] : [], c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)).Distinct());
            return metrics.CandidateSteps;
        }).ToArray();
        output.WriteLine($"own relation of a {form}, binders {string.Join(", ", binders)}: {string.Join(' ', steps)}");
        Assert.True(form == "let" ? steps[0] > 0 && steps.Distinct().Count() == 1 : steps.Zip(binders).All(static x => x.First <= 2 * (x.Second + 2) * (1L << x.Second)), string.Join(' ', steps));
    }

    // PLAN G2458 (the owner's O-940 (A); SPEC 15.3.6): n `var` copies of a raw Borrow, or of a fixed one in a body that has a raw one: each
    // copy reads its source's answer, so the steps are linear in n.
    [Theory]
    [InlineData("(*p)@ref")]
    [InlineData("y")]
    public void ACopyOfARawBorrowReadsItsSourcesAnswer(string source)
    {
        int[] sizes = [25, 50, 100, 200];
        var rows = sizes.Select(n => Measured($"func f(y: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let r = (*p)@ref\n        var v0 = {source}\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => $"        var v{i} = v{i - 1}\n")) + "    return 0\npublic func main() => ()\n")).ToArray();
        output.WriteLine($"copies of {source}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps);
    }

    // SPEC 8.2.3, 15.2.3: n projections of n Types in one class, each named beside one Type (star) or beside the next one (chain): the graph joins
    // each with the class's key alone, by two edges, never with one another, so its nodes and edges grow linearly in n.
    [Theory]
    [InlineData("star")]
    [InlineData("chain")]
    public void TheProjectionsOfAClassAreJoinedWithItsKeyAlone(string shape)
    {
        int[] sizes = [25, 50, 100, 200];
        var rows = sizes.Select(n =>
        {
            var each = Enumerable.Range(0, n).ToArray();
            return CarriedMetrics(Carried("contract Tree\n    associate N\ncontract OTree: Tree\n    Self.(Tree).N is Owned\ncontract P\n    associate X\nfunc need<X> {origin o} (b: ref{o}/i32, w: Option<ref{o}/X>) -> i32 => 0\n" +
                $"func f<{string.Join(", ", each.Select(static i => $"T{i} is P"))}, U is OTree, V>(b: ref/i32) -> i32\n" +
                string.Concat(each.Select(i => $"    T{i}.(P).X is {(shape == "star" || i == n - 1 ? "V" : $"T{i + 1}.(P).X")}\n")) +
                "    T0.(P).X is U\n    return need<V.(Tree).N>(b, .None)\npublic func main() => ()\n"));
        }).ToArray();
        output.WriteLine($"a class's projections ({shape}), n {string.Join(", ", sizes)}: {string.Join(' ', rows.Select(static x => $"{x.MaxNodes}/{x.MaxEdges}"))}");
        foreach (var work in new long[][] { [.. rows.Select(static x => (long)x.MaxNodes)], [.. rows.Select(static x => (long)x.MaxEdges)] })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', work));
        }
    }

    // PLAN G2722 (SPEC 15.8.2, 15.3.6; the Front's review B1): c over m0 over .. over m(n-1), each a `var` region, an input at c, and a
    // Closure's result that names every m_i at a covariant position, from the top (down) or from the bottom (up): what stands above each region
    // (SourcesAbove) is read once per root and case, and a region's reading is composed of the one above it, so the requests grow linearly in n in
    // both orders, and the steps keep dev's own n^2 term of the chain's other reads (7eed499a4: 4,840, 17,304, 65,272, 253,368 at n = 16 to 128;
    // with a walk per region, 10,962, 57,698, 356,994: cubic). Each size is valid.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APublishedChainsSourcesAreReadOncePerRegion(bool up)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(PublishedChain(n, up))).ToArray();
        output.WriteLine($"published chain (up {up}), n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.1, static x => x.CandidateSteps);
        AssertGrowsIn(rows, 2.5, static x => x.Requests);
    }

    // PLAN G2722 (SPEC 15.8.2; the Front's review B1 of round 3): n raw anchors a0 .. a(n-1) that a Closure's body forms, each a(i+1) above a(i) by a
    // later bound, recorded from the bottom or from the top (`down`), and a result that reads a0, so every anchor stands above it. A formed anchor
    // gives the published Origin no bound and is no end of SourcesAbove's output, so no reader walks each anchor again: each is read once per root,
    // and the steps grow linearly in n in both orders (round 3's first head kept every anchor as an end and AnchorSources walked each: n^2/2 steps,
    // s1-1600 113 s). Each size is valid.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChainOfAnchorsIsReadOncePerAnchor(bool down)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(AnchorChain(n, down))).ToArray();
        output.WriteLine($"anchor chain (down {down}), n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);
    }

    // PLAN G1904 (RS-F1a; SPEC 15.3.6, 8.15.2): q3-v's cycle as a ring of n `var` regions, r_i over r_{i-1} and w's layer closing
    // r0 over r{n-1} where s is ref, so the ring is one outlives variable only there; d reads r0 (near) or r{n-1} (far, F's N1: where s
    // is owner every member is read in turn), or w closes the ring where t is ref and w1 closes {r0, r1} where s is ref (partial, the
    // owner's O-715 point 1: one cycle over all cases, only {r0, r1} where s alone is ref), d reading r{n-1}, or the far ring on a reading
    // cycle (pass, F's N7: k reads r{n-1} through e1, so RegionValue's reading-cycle pass reads each member at the owner-case request).
    // Each size is valid. A request partitions each case once (CaseSet) and reads each case variable once per joined Condition
    // (UpperEntries), and a reading-cycle pass reads each case variable's meet once (CaseValue), so
    // the candidate steps, term walks and insertions grow linearly with n = 16 to 128 (asserted; the steps and time are printed).
    [Theory]
    [InlineData("near")]
    [InlineData("far")]
    [InlineData("partial")]
    [InlineData("pass")]
    public void ARingClosedInSomeCasesIsReadLinearly(string form)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = Carried(CaseRing(n, form));
            var metrics = CarriedMetrics(c);
            return (Slots: n, Walks: (long)c.Binding.TermWalkWork, Steps: metrics.CandidateSteps, metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"case ring {form} {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Walks).ToArray(), rows.Select(static x => x.Steps).ToArray(), rows.Select(static x => x.Insertions).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }
    }

    // PLAN G1975 (SPEC 15.3.6, 15.6.5): A5's meet law relates each in-edge of a meet also to the meet read, each region it names read as
    // its candidate in turn, each region once per read (Binding.ReadMeetIn): n `var` regions in a chain, r{i} over r{i-1}, the last an
    // operand of the meet a Closure's parameter is at (chain), n regions over n Origins, all operands of that one meet (fan), the same
    // n regions each also with a chain end of its own (ends: the read meet is one node beside the meet's choice of ends), two operands
    // that each also bound n reassigned locals, whose own candidates are no choice (spread), and n levels of two `var` regions, each over
    // both of the level below (tw: 2^n paths of reading in turn, each region read once; valid by `n outlives g`, which the candidate (p
    // and q) of a{n} met with g needs). Each size is valid. A5's Origin work and the candidate steps grow linearly with n = 8 to
    // 64 (asserted; the time is printed); ends to 32 alone, since from n = 64 its class's chains take a second bitset word, a step that
    // dev's law shows alike without the read (ruling 8.3; both builds' 64 and 128 are in the commit).
    [Theory]
    [InlineData("chain", new[] { 8, 16, 32, 64 })]
    [InlineData("fan", new[] { 8, 16, 32, 64 })]
    [InlineData("ends", new[] { 8, 16, 32 })]
    [InlineData("spread", new[] { 8, 16, 32, 64 })]
    [InlineData("tw", new[] { 8, 16, 32, 64 })]
    public void AMeetsInferredOperandsAreReadOncePerClass(string form, int[] sizes)
    {
        var rows = sizes.Select(n =>
        {
            var source = InferredOperands(form, n);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(source);
            return (Regions: n, Steps: metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds, Work: OriginWork(source));
        }).ToArray();
        output.WriteLine($"inferred operands {form} {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Steps).ToArray(), rows.Select(static x => x.Work).ToArray() })
        {
            Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[^3..], 2.5), string.Join(' ', rows));
        }
    }

    // PLAN G3087 (SPEC 15.3.6, 8.15.2): a ring of n regions under x that closes through the `let` slot m, which is x alone where every binder is owner, so it is
    // one variable in that case and its closing bound leaves with any borrow. Valid. The walks, steps and insertions grow linearly with the ring (one binder), and
    // at most 2.5 times with each binder, as a request reads the cases above its own (asserted; the time is printed). So too where the region that leaves x
    // is contravariant, with a lower bound of its own: its row takes one entry for each case where it is alone (LowRing).
    [Fact]
    public void ARingWhoseClosingBoundLeavesIsReadOncePerCase()
    {
        var rings = new[] { 64, 128, 256 }.Select(static n => Row(n, 1, LeavingRing(n, 1))).ToArray();
        var binders = new[] { 1, 2, 3, 4, 5 }.Select(static l => Row(16, l, LeavingRing(16, l))).ToArray();
        var lows = new[] { 1, 2, 3, 4, 5 }.Select(static l => Row(1, l, LowRing(l))).ToArray();
        output.WriteLine($"leaving ring, one binder: {string.Join(' ', rings)}; n 16, 1 to 5 binders: {string.Join(' ', binders)}; lower bound, 1 to 5 binders: {string.Join(' ', lows)}");
        foreach (var read in new Func<(int N, int Binders, long Walks, long Steps, long Insertions, long Ms), long>[] { static x => x.Walks, static x => x.Steps, static x => x.Insertions })
        {
            Assert.True(MirBorrowsTest.Grows([.. rings.Select(read)], 2.5), string.Join(' ', rings));
            Assert.All(binders.Zip(binders.Skip(1)).Concat(lows.Zip(lows.Skip(1))), x => Assert.True(read(x.Second) <= (2.5 * read(x.First)) + 64, $"{x.First} {x.Second}"));
        }

        static (int N, int Binders, long Walks, long Steps, long Insertions, long Ms) Row(int n, int binders, string source)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = Carried(source);
            var metrics = CarriedMetrics(c);
            return (n, binders, c.Binding.TermWalkWork, metrics.CandidateSteps, metrics.Insertions, watch.ElapsedMilliseconds);
        }
    }

    // SPEC 15.3.6, 8.15.2 (the owner's O-730 (A)): rc2-own-v's reading-cycle set with w as a chain w0 .. w{n-1} (y over w0 in every case,
    // w{i} under w{i-1}, x over w{n-1} where t is ref, y over x where s is ref), read by need(yk@move) in each borrow pattern. The walk
    // closes the set's relations once per case (ChainsOf), so the candidate steps grow linearly with n = 16 to 128 (asserted; the steps and
    // time are printed). Each size is valid.
    [Fact]
    public void AReadingCycleSetsChainsAreClosedOncePerCase()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (c, metrics) = (Carried(ReadingSet(n)), new OriginProofMetrics());
            c.Binding.OriginProofMetrics = metrics;
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            var records = string.Join(" | ", c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
            return (Slots: n, Steps: metrics.CandidateSteps, Records: records, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"reading set {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows, static x => Assert.Equal(string.Empty, x.Records));
        long[] steps = [.. rows.Select(static x => x.Steps)];
        Assert.True(MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), string.Join(' ', rows));
    }

    // PLAN G1904 (SPEC 15.3.6, 8.15.2; F's C1): a reading-cycle set of n lower readers, rc2's e2 shape as a ladder: y{i} over w{i} and
    // y{i+1} over w{i} in every case and y0 over w{n-1} where t is ref, so y{i} reads its lower bounds w{i}, w{i-1} and w{i} its
    // upper bounds y{i}, y{i+1} (one set, no outlives cycle), read by d capturing yk0. Each y{i} waits at the set's close with its
    // Targets in the set. The set is walked once per close and case (ReadingCycle's partition, kept for the close), each member reading its
    // own variable's set there, so the candidate steps grow linearly with n = 16 to 128 (asserted; the steps and time are printed). Each
    // size is valid.
    [Fact]
    public void AReadingCycleSetIsPartitionedOncePerCloseAndCase()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (c, metrics) = (Carried(ReadingLadder(n)), new OriginProofMetrics());
            c.Binding.OriginProofMetrics = metrics;
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            var records = string.Join(" | ", c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
            return (Slots: n, Steps: metrics.CandidateSteps, Records: records, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"reading ladder {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows, static x => Assert.Equal(string.Empty, x.Records));
        long[] steps = [.. rows.Select(static x => x.Steps)];
        Assert.True(MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), string.Join(' ', rows));
    }

    // RS-0b3 (RegionSolution's baseline: reading-cycle size m and kept members K; DECISIONS BU-301, PLAN G1669, G1584; SPEC 15.2.3,
    // 15.3.6, 8.15.2): the ladder above with each h{i}.s `static` by its premise, Owned judged over K independent `var` regions of
    // `static` parameters, then every yk{i}. Each size is valid: y{i}'s lower bounds besides h{i}.s are its reading-cycle partners w{i}
    // and w{i-1}, which are not compared, so its value is h{i}.s in each borrow pattern. With the region table each strongest end is solved
    // once per (region, case) (StrongestEnd's rows): the candidate steps, the ValueIn reads and the strongest-end solves grow linearly in m
    // (m = 16 to 128, K = 0) and in K (K = 16 to 128, m = 16) (asserted), the solves two per member where RS-3's parent solved four; the
    // proofs' insertions stay quadratic in m, each proof closing the body's m premises (printed with every counter and the time). RS-4b
    // removes the kept prefix.
    [Theory]
    [InlineData("m", 2.5)]
    [InlineData("K", 2.5)]
    public void AReadingCycleSetsCaseReadsGrowWithItsSizeAndTheKeptMembers(string axis, double factor)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n => Measured(axis == "m" ? OwnedLadder(n, 0) : OwnedLadder(16, n))).ToArray();
        output.WriteLine($"reading set {axis} {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrows(rows, factor);
        var solves = rows.Select(static x => x.CaseSolves).ToArray();
        Assert.True(solves[0] != 0 && MirBorrowsTest.Grows(solves[..3], factor) && MirBorrowsTest.Grows(solves[1..], factor), string.Join(' ', rows));
    }

    // PLAN G1961 (SPEC 15.3.6, 15.6.5): z reads hz.s, and d, which carries it, reads its upper end against its chain ends (ChainsOf):
    // hops, n `var` regions from z to the one end t, ends, n ends t{i} behind one, and lets (PLAN G2255), n unannotated Closures over z,
    // each compared with a Function Type whose result is a region of its own. A request reads each region from z
    // once (CandidateSteps) and proves each end once, so the steps and the proofs' requests grow linearly with n = 8 to 64 (asserted; the
    // counts and time are printed). Each size is valid.
    [Theory]
    [InlineData("hops")]
    [InlineData("ends")]
    [InlineData("lets")]
    public void ARegionsChainEndsAreReadOncePerRequest(string form)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(ChainEnds(form, n));
            return (Slots: n, Steps: metrics.CandidateSteps, metrics.Entries, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"chain ends ({form}) {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Steps).ToArray(), rows.Select(static x => x.Entries).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }
    }

    // RS-6b c2a rv4 R2 (M's rs-6b rulings 17.2 and 17.4; SPEC 15.3.6, 15.6.5, 8.15.2): RegionTable.Binders is a row per region per key,
    // filled by one walk of the regions read in turn. The upper chain (rs-6a/impl-c3-1/upc, V): a_i outlives p in every case and a_{i+1}
    // where s is ref, g0 above the last, a Closure carrying a_0; each a_i reads a_{i+1} .. a_{n-1} in turn. RowBinders, and PremiseCases
    // with it, runs once per region (BinderRows = n at n and 2n), where a closure per read ran 1.5 n(n + 1).
    [Fact]
    public void AnUpperChainsBindersAreFilledOncePerRegion()
    {
        foreach (var n in new[] { 40, 80 })
        {
            Assert.Equal(n, CarriedMetrics(UpperChain(n)).BinderRows);
        }
    }

    // SPEC 15.3.6, 15.8.2: a published region's end is read in turn over a diamond: n pairs of sinks, each above the meet of the next pair
    // (x0 outlives (x1 and y1)), x0 published. Each region is read once, so 40 levels end at once. Valid.
    // The strongest ends solved (CaseSolves) are those of the values read: at most 176 and 546 at n = 5 and 10. A floor filled for each region
    // as well, which no published position needs of a row that reads its lower bounds (FloorEnd), made them 824 and 4,434.
    [Fact(Timeout = 120000)]
    public async Task APublishedDiamondOfRegionsIsReadOnce()
    {
        var records = await Task.Run(static () => CompilationTestHelper.RecordsAtLines(PublishedDiamond(40)), TestContext.Current.CancellationToken);
        Assert.Empty(records);
        var solves = new[] { 5, 10 }.Select(static n => CarriedMetrics(PublishedDiamond(n)).CaseSolves).ToArray();
        Assert.True(solves is [<= 176, <= 546], string.Join(' ', solves));
    }

    // SPEC 15.3.6, 15.6.5 (RS-4b c3b; the owner's O-799 (P)): the diamond of n pairs below one `let` slot, z outlives (x0 and y0), that its
    // body's end closes: the close reads the rows of the region table at its own key, and a candidate for its `let` members alone. The case
    // solves and the candidate steps grow linearly with n = 8 to 64 (asserted; every counter and the time are printed). Each size is valid.
    [Fact(Timeout = 120000)]
    public async Task ADiamondReadInACloseIsReadOnce()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = await Task.Run(() => sizes.Select(static n => Measured(CloseDiamond(n))).ToArray(), TestContext.Current.CancellationToken);
        output.WriteLine($"close diamond, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CaseSolves, static x => x.CandidateSteps);
    }

    // SPEC 15.8.2, 15.3.6 (RS-4b c3b): n Closures of one body, each publishing a diamond of three pairs of its own regions, while that body is being
    // bound and records each result's relation: a Closure's rows are read at one key, so the case solves grow linearly with n = 8 to 64 (asserted;
    // every counter and the time are printed). Each size is valid.
    [Fact]
    public void EachPublishedClosureReadsItsOwnRowsOnce()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static n => Measured(PublishedClosures(n))).ToArray();
        output.WriteLine($"published closures, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CaseSolves, static x => x.CandidateSteps);
    }

    // PLAN G1974 (SPEC 15.3.6, 15.4.4): a `let` region's declaration follows its bounds through its initializer's calls once, stopping at
    // an Origin or another local's region (PublishRegionValue): calls, one `let` over n nested calls, each waiting for the next, whose innermost
    // region nothing bounds, lets, n `let` locals each a waiting call over the last, the first with no candidate, and slots, one `let` whose
    // n slots are one call region of n waiting inputs, none bounded (one region: ValuedRegion). The regions read (CandidateSteps) are
    // `perSlot` for each of the n and `flat` beside them (asserted; the counts and time are printed): none for a `let` over a call of lets,
    // whose region is the last local's from the call on (PLAN G3167), and none for the `let` over calls: each call's solve asks once whether the innermost region,
    // which it reads through its argument, gives it anything, and its own region then says that it gives nothing (PublishCallValue; GivesNothing).
    [Theory]
    [InlineData("calls", new[] { 2, 4, 8, 16 }, 1, 0)]
    [InlineData("lets", new[] { 8, 16, 32, 64 }, 0, 1)]
    [InlineData("slots", new[] { 8, 16, 32 }, 2, 0)]
    public void ALetOverNestedCallsIsFollowedOnce(string form, int[] sizes, int perSlot, int flat)
    {
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(NoCandidate(form, n));
            return (Slots: n, Steps: metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"no candidate ({form}): {string.Join(' ', rows)}");
        Assert.All(rows, x => Assert.Equal((perSlot * x.Slots) + flat, x.Steps));
    }

    // DECISIONS R7-M305 (SPEC 15.3.6): n `let` locals over one `let` region with no candidate, each publish reading that region's Targets
    // for an earlier slot of its own declaration (PublishRegionValue). The Type walks (OccurrenceWork) and the regions and Targets read
    // (CandidateSteps) grow linearly with n = 8 to 64 (asserted; the counts and time are printed).
    [Fact]
    public void ALetsTargetsAreReadLinearly()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = Carried(LetFan(n));
            var metrics = CarriedMetrics(c);
            return (Lets: n, Walks: (long)c.Binding.OccurrenceWork, Steps: metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"let fan: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Walks).ToArray(), rows.Select(static x => x.Steps).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }
    }

    // PLAN G1974 (SPEC 15.3.6, 14.8.3; FormBindingTypes): nested, n held match Subjects, each a waiting call over the previous binding (`match
    // Option.Some(wait(.Some(t{i-1})))`), and arms, n guarded arms binding one held Subject. Each `let`-bound variable is one region of its
    // construct, published once (the CandidateSteps that PublishRegionValue takes for it): one step for all the arms of one, and
    // one for all the nested constructs, as a call over the previous binding has that binding's region as its value from the call on (PLAN
    // G3167); `perMatch` steps for each construct and `flat` beside them, at n = 8 to 64 (asserted; the counts and time are printed).
    [Theory]
    [InlineData("nested", 0, 1)]
    [InlineData("arms", 0, 1)]
    public void AHeldSubjectsRegionIsPublishedOnce(string form, int perMatch, int flat)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(Carried(HeldMatches(form, n)));
            return (Matches: n, Steps: metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"held subjects ({form}): {string.Join(' ', rows)}");
        Assert.All(rows, x => Assert.Equal((perMatch * x.Matches) + flat, x.Steps));
    }

    // PLAN G1997 (SPEC 15.6.5): x held through n raw borrows in turn, m{i} at raw{i} = m{i-1}, the last returned at t. Each borrow adds
    // two rows to the body, its own at raw{i} and m{i}'s fit, so A5's work grows linearly with n = 8 to 64 (asserted; the counts are
    // printed). Each size is valid, by `x outlives t`.
    [Fact]
    public void AChainOfRawBorrowsHasItsRowsOnce()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n =>
        {
            var c = Carried(RawChain(n));
            _ = CarriedMetrics(c);
            return (Borrows: n, Rows: c.Binding.Obligations.Count(static x => x.Kind == BindingObligationKind.OriginOutlives && x.Body.IsBody), Work: OriginWork(RawChain(n)));
        }).ToArray();
        output.WriteLine($"raw borrows {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows, x => Assert.Equal(2 * (x.Borrows - rows[0].Borrows), x.Rows - rows[0].Rows));
        Assert.True(MirBorrowsTest.Grows(rows.Select(static x => x.Work).ToArray(), 2.5), string.Join(' ', rows));
    }

    // SPEC 15.3.6, 15.6.5: rc2-v's d over a diamond ladder, b{i} and c{i} each pick(b{i-1}, c{i-1}) from z (y, carried, which reads its
    // lower bounds), b{n} returned at t0. The oracle's memo answers each region once per Close and condition, so the region reads grow at
    // most linearly with n = 16 to 128 and the check ends (asserted; the reads and time are printed). Each size is valid.
    [Fact(Timeout = 120000)]
    public async Task ADiamondLadderOverACarriedLowerRegionIsReadOncePerClose()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = await Task.Run(
            () => sizes.Select(n =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var (c, metrics) = (Carried(CarriedLadder(n)), new OriginProofMetrics());
                c.Binding.OriginProofMetrics = metrics;
                c.Bind();
                c.Binding.CheckStartup(OutputKind.Application);
                c.Analyze();
                var records = string.Join(" | ", c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
                return (Slots: n, Reads: metrics.RegionReads, Records: records, Ms: watch.ElapsedMilliseconds);
            }).ToArray(),
            TestContext.Current.CancellationToken);
        output.WriteLine($"carried ladder {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows, static x => Assert.Equal(string.Empty, x.Records));
        long[] reads = [.. rows.Select(static x => x.Reads)];
        Assert.True(MirBorrowsTest.Grows(reads[..3], 2.5) && MirBorrowsTest.Grows(reads[1..], 2.5), string.Join(' ', rows));
    }

    // PLAN G492-a (ii), the owner's O-426 (a): a diamond chain of 40 `var` definitions (x{i} and y{i} each bounded by x{i-1} and y{i-1},
    // so each solved value is a meet of the two regions one level up) read through a Closure: A5's split of a failed source (df, invalid:
    // `p outlives q` is Unknown, one record; SPEC 15.6.5) and the retention of a Closure call whose contract names x{N} (dr, valid) read
    // each region once per judgement and per retention computation, and a region's value once per pass, so the check ends at once. Without
    // the visited sets every path through the diamond was walked again (24 levels: 8.5 s -> 83 s). df's split is A5's, so its
    // MirOrigins.Work (each operand Split judges counted) grows linearly from 10 to 40 levels; retention (dr) has no counter.
    [Theory(Timeout = 120000)]
    [InlineData("dr", false)]
    [InlineData("df", true)]
    public async Task ADiamondChainOfVarDefinitionsIsReadOnce(string form, bool invalid)
    {
        var records = await Task.Run(() => CompilationTestHelper.RecordsAtLines(DiamondChain(form, 40)), TestContext.Current.CancellationToken);
        Assert.True(
            invalid ? records.Length == 1 && records[0].StartsWith("UnprovenOriginRelation_Kd", StringComparison.Ordinal) : records.Length == 0,
            $"{form}: [{string.Join(" | ", records)}]");
        if (invalid)
        {
            long[] work = [.. new[] { 10, 20, 40 }.Select(n => OriginWork(DiamondChain(form, n)))];
            output.WriteLine($"{form} N 10, 20, 40: origins {string.Join(", ", work)}");
            Assert.True(MirBorrowsTest.Grows(work, 2.5), $"{form}: origins {string.Join(", ", work)}");
        }
    }

    // SPEC 14.9.2 step 2, 15.3.6 (PLAN G2947): n joins, each over the last one's local and a nested join of it and a waiting `.Some(a{i}@ref)`. The nested
    // join's Origins are its candidates in the place's Type (Binding's CandidateOfPart), so both joins have one meet and A5 judges what it judges for the
    // typed twin, whose payload writes its Type. With the nested join's own regions named there, each meet closed again over every later one's.
    [Fact]
    public void AChainOfWaitedJoinsCostsWhatItsTypedTwinDoes()
    {
        int[] sizes = [10, 20, 40];
        var rows = sizes.Select(static n => (Waited: OriginWork(Chain(n, ".Some")), Typed: OriginWork(Chain(n, "Option<ref/i32>.Some")))).ToArray();
        output.WriteLine($"waited joins N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.All(rows, static x => Assert.True(x.Typed != 0 && x.Waited <= x.Typed * 1.1, x.ToString()));

        static string Chain(int n, string some)
            => "func use(p: Option<ref/i32>) -> i32\n    match p\n        .Some(let r) => return r@follow\n        .None => return 0\n" +
                "func f(c: bool, c2: bool, p: Option<ref/i32>) -> i32\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    let a{i}: i32 = {i}\n")) + "    let d0 = p\n" +
                string.Concat(Enumerable.Range(0, n).Select(i => $"    let d{i + 1} = if c => d{i} else => (if c2 => d{i} else => {some}(a{i}@ref))\n")) +
                $"    return use(d{n})\npublic func main() => ()\n";
    }

    // SPEC 15.3.6, 15.6.5 (DECISIONS R7-M185 R2, r2.4): a chain of n two-entry diamonds. r{i} is bounded by p, then by m{i} where
    // s is ref (mk's result fit into c{i}'s header, the conditional bound stored first), then by n{i} in every case, and m{i} and n{i}
    // are each bounded by r{i-1}: LocalRegionSources reaches r{i-1} first under {s} and again under no Condition, which replaces it and
    // expands it again, at most twice per node. d returns r{n} against the written a. Each size is valid, by g's `T is Owned` (o757 ruling
    // 10.2, O-764 (A)); the region reads and candidate steps grow linearly with n = 16 to 128 (asserted; the time is printed).
    [Fact]
    public void AChainOfConditionalDiamondsIsWalkedLinearly()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(static n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(ConditionalDiamonds(n, "    T is Owned\n"));
            return (Reads: metrics.RegionReads, Steps: metrics.CandidateSteps, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"conditional diamonds N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Reads).ToArray(), rows.Select(static x => x.Steps).ToArray() })
        {
            Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }
    }

    // SPEC 15.6.1, 15.6.4 (o757 ruling 10, O-764 (A); PLAN G2134): without `T is Owned` the diamonds' chain is I where s is ref: mk's result
    // `ref{q{i}}/T` needs T's owned Origins to outlive q{i}, which reaches d's result `{a}`, an input Origin g states nothing
    // about. One record, at d's return (records growing with n would be duplicates).
    [Fact]
    public void AChainOfConditionalDiamondsWithoutOwnedTRecordsItsAtomOnce()
    {
        var source = ConditionalDiamonds(16, string.Empty);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(
            (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), source.LastIndexOf("=> r16", StringComparison.Ordinal) + 3,
                "requires the omitted Origin of s/T outlives w, which is not proven"),
            (error.Code, error.Span!.Value.Start, error.Label));
    }

    // SPEC 8.15.2, 15.3.6 (PLAN G1801 (13); DECISIONS R7-M256): n calls in one generic body, each callee's `q` with a bound
    // that only some cases have (`x_i: s{o}/T` where s is ref, beside `p` in every case), so each is a region of its call
    // whose value is `static` where s is owner and `o` where s is ref; `w` needs `o` (valid). Each call's solve reads its own bounds
    // once in each case (SolveCall), so the proofs' closure insertions grow linearly with n = 16 to 128 (asserted; the
    // time is printed; these programs read no region in a proof and take no candidate step). With `pick2` the result's `r`, bounded
    // through `q` (`q outlives r`), reads q's value in turn (R7-M266): still linear.
    [Theory]
    [InlineData("pick", "q", "")]
    [InlineData("pick2", "r", "    q outlives r\n")]
    public void CallsWithAValueByCaseGrowLinearly(string callee, string result, string clause)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CaseOpenedCalls(n, callee, result, clause));
            return (Insertions: metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"case-opened calls ({callee}) N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        var work = rows.Select(static x => x.Insertions).ToArray();
        Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
    }

    // SPEC 8.15.2, 15.3.6 (PLAN G1801 (13); DECISIONS R7-M256's Cost): a chain of n such calls, each given the value of the one
    // before (`t_i = pick<s/T>(x_i@move, t_{i-1})`), so call i's bound in every case is that value
    // and its own may name i regions: the stated bound is quadratic (the value is kept whole for the proofs that read its operands,
    // tw-chain-short-v). The proofs' closure insertions grow at most 4.5x per doubling, n = 16 to 128 (asserted; the time is printed;
    // no region is read in a proof and no candidate step taken). The independent calls above stay linear. A chain of `pick2` calls,
    // whose `r` reads q's value in turn, joins this class (R7-M266).
    [Theory]
    [InlineData("pick", "q", "")]
    [InlineData("pick2", "r", "    q outlives r\n")]
    public void ACallChainWithAValueByCaseGrowsAtMostQuadratically(string callee, string result, string clause)
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CaseOpenedChain(n, callee, result, clause));
            return (Insertions: metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"case-opened chain ({callee}) N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        var work = rows.Select(static x => x.Insertions).ToArray();
        Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 4.5) && MirBorrowsTest.Grows(work[1..], 4.5), string.Join(' ', rows));
    }

    // SPEC 8.15.2, 15.3.6 (PLAN G1957 C2; RS-7f c1b-3 commit 2): a chain of n calls whose q has no bound in every case, only a's Origin
    // where s is ref (x's o, then the region of the call before: `t_i = pc<s/T>(t_{i-1}@move)`), so each call's q
    // has a value in that case alone. No earlier value is kept whole, so unlike the chain above the
    // proofs' closure insertions grow linearly: at most 2.5x per doubling, n = 16 to 128 (asserted; the time is printed).
    [Fact]
    public void ACallChainBoundInOneCaseAloneGrowsLinearly()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CaseLimitChain(n));
            return (Insertions: metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"case-limit chain N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        var work = rows.Select(static x => x.Insertions).ToArray();
        Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
    }

    // SPEC 15.3.6, 8.15.2 (the owner's O-1048 (D′)): one call whose callee declares b relations `a_i outlives q` between its own regions, a_i at binder s_i's pair slot, so
    // each stands only where s_i is a borrow. The call is solved once in each Semantics case of the binders in its substitution, so its steps (OriginProofMetrics.CallCaseSteps,
    // one for each bound that a case reads) grow by the cases and the relations of one: at most 4x for a binder of two kinds (b = 2 to 6, within the case bound) and at most 6x
    // for one of three (b = 1 to 3, up to 27 cases). Beyond the bound (b = 8, 16, 32, the review's scb-n) the definition has failed (OwnershipCaseLimit_Kd) and the call is read
    // once: at most 4.5x per doubling, which cubic growth and the 2^b cases fail.
    [Fact]
    public void ACallsOwnRelationsAreAskedPerCaseOverItsDefinitionsCases()
    {
        foreach (var (admitted, binders, factor) in new (string, int[], int)[] { ("owner or ref", [2, 3, 4, 5, 6], 4), ("owner or ref or raw", [1, 2, 3], 6) })
        {
            long[] within = [.. binders.Select(b => Measured(b, admitted))];
            output.WriteLine($"own-region binders of {admitted} {string.Join(", ", binders)}: {string.Join(' ', within)}");
            Assert.True(within[0] != 0 && within.Zip(within.Skip(1)).All(x => x.Second <= factor * x.First), $"{admitted}: {string.Join(' ', within)}");
        }

        long[] beyond = [.. new[] { 8, 16, 32 }.Select(static b => Measured(b, "owner or ref"))];
        output.WriteLine($"beyond the case bound 8, 16, 32: {string.Join(' ', beyond)}");
        Assert.True(beyond[0] != 0 && MirBorrowsTest.Grows(beyond, 4.5), "beyond the case bound " + string.Join(' ', beyond));

        static long Measured(int b, string admitted)
        {
            var (c, metrics) = (Carried(OwnRegionBinders(b, admitted)), new OriginProofMetrics());
            c.Binding.OriginProofMetrics = metrics;
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            Assert.Equal(b > 6 ? [DiagnosticCode.OwnershipCaseLimit_Kd] : [], c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)).Distinct());
            return metrics.CallCaseSteps;
        }
    }

    // SPEC 8.15.2, 15.3.6: a call has the Semantics cases of the binders that its own substitution names, not of its definition's. n calls that name none of six binders are
    // solved once each, whether their arguments share an Origin or not: linear in n, and as many steps as in a definition without a binder.
    [Theory]
    [InlineData("p")]
    [InlineData("r")]
    public void ACallHasNoCaseOfABinderItDoesNotName(string second)
    {
        int[] sizes = [8, 16, 32, 64];
        var (six, none) = (Steps(6), Steps(0));
        output.WriteLine($"calls N {string.Join(", ", sizes)} of p and {second} beside six binders: {string.Join(' ', six)}; without: {string.Join(' ', none)}");
        Assert.Equal(none, six);
        Assert.True(six[0] != 0 && MirBorrowsTest.Grows(six[..3], 2.5) && MirBorrowsTest.Grows(six[1..], 2.5), string.Join(' ', six));

        long[] Steps(int binders) => [.. sizes.Select(n => CarriedMetrics(CallsBesideBinders(binders, n, second)).CallCaseSteps)];
    }

    // SPEC 15.3.6 ("each case keeps its own bounds and the premises of its proofs"; "a lower bound proven to outlive every other lower bound"), 8.15.2: a call that names no
    // binder still has the cases of a premise that orders two of its ends. e (c in the measured call) outlives q and m; `w: s{m}/ref{q}/i32` proves that q outlives m where s is a borrow, so e is
    // q there and outlives m but not p (invalid at p). `w` at p orders no two ends of the call, which is solved once then, in half the steps.
    [Fact]
    public void ACallHasTheCasesOfAPremiseThatOrdersItsEnds()
    {
        const string Slot = "func strong {origin e} (n: Option<F{e}>, f: F, g: F) -> F{e}\n    e outlives f.s\n    e outlives g.s\n";
        const string Variable = "func strong {origin c} (n: Option<ref{c}/i32>, f: F, g: F) -> F{c}\n    c outlives f.s\n    c outlives g.s\n";
        var (once, cases) = (Steps("p"), Steps("m"));
        output.WriteLine($"steps of the call: {once}, in the two cases {cases}");
        Assert.Equal(2 * once, cases);
        Assert.Equal(["UnprovenOriginRelation_Kd: let z: Option<s{p}/ref{u}/i32> = .None"], CompilationTestHelper.RecordsAtLines(OrderedEnds(Slot, "m", "p")));

        // PLAN G3236: owed, the record at z's Type; a `let`'s region also has the lower bounds that its declaration's relations lead to through a region without a candidate (SPEC 15.3.6).
        Assert.Empty(CompilationTestHelper.RecordsAtLines(OrderedEnds(Variable, "m", "p")));

        static long Steps(string at) => CarriedMetrics(Carried(OrderedEnds(Variable, at, "m"))).CallCaseSteps;

        static string OrderedEnds(string strong, string at, string outlived)
            => "public func main() => ()\nstruct F {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                strong + "    return $abort(\"no\")\n" +
                $"func f<s/T>(p: ref/i32, q: ref/i32, m: ref/i32, w: s{{{at}}}/ref{{q}}/i32, kq: F, km: F) -> i32\n" +
                "    s is owner or ref\n    kq.s outlives q\n    q outlives kq.s\n    km.s outlives m\n    m outlives km.s\n    let t: F{origin u} = strong(.None, kq@move, km@move)\n" +
                $"    let z: Option<s{{{outlived}}}/ref{{u}}/i32> = .None\n    return 0\n";
    }

    // SPEC 15.3.6 (the invariant row; "a bound that is another variable stays that variable, whose own candidate is read in turn"): x0, at an invariant place with a lower end
    // of its own, takes the upper candidate, which only the fixed end at the foot of a chain of n relations gives. Each relation is read once: linear.
    [Fact]
    public void AnInvariantRegionOverAChainOfRelationsReadsEachOnce()
    {
        int[] sizes = [8, 16, 32, 64];
        long[] work = [.. sizes.Select(static n => CarriedMetrics(InvariantOverChain(n)).CallCaseSteps)];
        output.WriteLine($"invariant over a chain N {string.Join(", ", sizes)}: {string.Join(' ', work)}");
        Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', work));
    }

    // SPEC 15.3.6, 15.4.4: n calls whose region waits for the body's end, as one of its lower ends is the region of a `var` n0, are solved once at the call and once there, over what each has recorded
    // itself: linear in n, whether each call reads n0 (beside) or the one before (chained: t_i takes the value of t_(i-1), which waits too).
    [Fact]
    public void ACallThatWaitsForItsBodysEndIsSolvedThereOnce()
    {
        int[] sizes = [8, 16, 32, 64];
        foreach (var chained in new[] { false, true })
        {
            var rows = sizes.Select(n => CarriedMetrics(WaitedCalls(n, chained))).ToArray();
            output.WriteLine($"waited calls, chained: {chained}, N {string.Join(", ", sizes)}: {string.Join(' ', rows.Select(static x => (x.CallCaseSteps, x.Insertions)))}");
            foreach (var work in new[] { rows.Select(static x => x.CallCaseSteps).ToArray(), rows.Select(static x => x.Insertions).ToArray() })
            {
                Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), $"chained: {chained}: {string.Join(' ', work)}");
            }
        }
    }

    // SPEC 15.6.5, 8.15.2, 3.5.2 (PLAN G2957): a struct with n binders that admit `owner` and `raw`, each below a Type that its owner case alone needs a relation for, and a
    // method that narrows them all to `owner`: requests and closures are linear. Each of the n parts is judged among the n rows, each of its own case, so edges and steps are
    // quadratic, as they are for binders of `owner` and `ref`, which have one number too.
    // A relation that an implementation owes in every case of its requirement is asked in 2 * 3^n of them, n binders of three kinds beside one of two: at most three times
    // per binder, though each has two numbers (four patterns, one of which is no case and is skipped), and beyond the case bound (n = 4) in none.
    [Fact]
    public void AnOwnerCasesRelationIsAskedInTheCasesOfItsBinder()
    {
        int[] sizes = [4, 8, 16, 32];
        foreach (var admitted in new[] { "owner or raw", "owner or ref" })
        {
            var rows = sizes.Select(n => CarriedMetrics(OwnerCaseColumn(n, admitted))).ToArray();
            output.WriteLine($"{admitted} {string.Join(", ", sizes)}: {string.Join(' ', rows.Select(static x => (x.Requests, x.Closures, x.WrittenEdges, x.Insertions)))}");
            foreach (var (counter, factor) in new (Func<OriginProofMetrics, long>, double)[] { (static x => x.Requests, 2.5), (static x => x.Closures, 2.5), (static x => x.WrittenEdges, 4.5), (static x => x.Insertions, 4.5) })
            {
                var work = rows.Select(counter).ToArray();
                Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], factor) && MirBorrowsTest.Grows(work[1..], factor), $"{admitted}: {string.Join(' ', work)}");
            }
        }

        long[] split = [.. new[] { 1, 2, 3 }.Select(static n => CarriedMetrics(OwnerCaseComparison(n)).Closures)];
        var (beyond, c) = (new OriginProofMetrics(), Carried(OwnerCaseComparison(4)));
        c.Binding.OriginProofMetrics = beyond;
        c.Bind();
        output.WriteLine($"every case of 1, 2, 3 and one more: {string.Join(' ', split)}; of 4, beyond the case bound: {beyond.Closures}");
        Assert.True(split[1] > split[0] && split[2] > split[1] && split[1] <= 3 * split[0] && split[2] <= 3 * split[1] && beyond.Closures < split[2], $"{string.Join(' ', split)}; {beyond.Closures}");
    }

    // SPEC 15.3.6, 8.15.2 (O-1048 (D′)): one call whose callee declares a chain of n relations between its own regions (`a_i outlives a_(i+1)`, then `a_n outlives q`), each a_i
    // at its own pair slot of one binder. In the case where the binder is a borrow the value of the i-th region is a meet of up to i operands. The steps (CallCaseSteps) are 4 (n + 2),
    // linear: the call's one candidate is solved twice, the second time after its literals are fitted, and each solve forms the value of each of the n + 2 classes (p0, each a_i,
    // q) once in each of the two cases, from the values of the classes above it. The class, and a ratchet at the first counts, whose bounds may fall, never rise.
    [Fact]
    public void ACallsOwnRelationChainIsAskedPerCase()
    {
        int[] sizes = [8, 16, 32, 64];
        long[] ratchet = [40, 72, 136, 264];
        long[] steps = [.. sizes.Select(static n => CarriedMetrics(OwnRegionChain(n)).CallCaseSteps)];
        output.WriteLine($"own-region chain N {string.Join(", ", sizes)}: {string.Join(' ', steps)}");
        Assert.True(steps[0] != 0 && MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), "the class " + string.Join(' ', steps));
        Assert.True(ratchet.Length == steps.Length && steps.Zip(ratchet).All(static x => x.First <= x.Second), "the ratchet " + string.Join(' ', steps));
    }

    // SPEC 15.3.6, 10.5.1 (PLAN G1801 (13); DECISIONS BU-223, R7-M266's Cost): a chain of n J2 calls of a clause reader
    // (`t_i = f7(.Some(w), t_{i-1}, d)`, `q outlives c`), so call i's `c` reads its waited `q`, `(E and region_i)`, in turn, and
    // its value names i regions; `u` needs `d` (valid). The stated bound is quadratic on both heads (before R7-M266 the last run read
    // the region through the completed `.Some(w)`): the proofs' closure insertions grow at most 4.5x per doubling, n = 16 to 128
    // (asserted; the time is printed).
    [Fact]
    public void AJ2ChainOfClauseReaderCallsGrowsAtMostQuadratically()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(static n =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(ClauseReaderChain(n));
            return (Insertions: metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"J2 clause-reader chain N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        var work = rows.Select(static x => x.Insertions).ToArray();
        Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 4.5) && MirBorrowsTest.Grows(work[1..], 4.5), string.Join(' ', rows));
    }

    // SPEC 15.3.6 (PLAN G1801 (13)): one call opening m waited variables q_1 … q_m. `q_j outlives q_(j+1)`: q_(j+1)'s E reads q_j's `(E and region)` in turn, so its value
    // names j + 1 regions. `q_j outlives (q_(j+1) and q_(j+2))`: a shorter meet, which bounds neither operand. The variables are solved in one pass, each after those that
    // bound it, so the proofs' closure insertions and the steps (CallCaseSteps) grow at most 4.5x per doubling, m = 4 to 32 (both valid; the time is printed).
    [Fact]
    public void AChainOfOpenedVariablesInOneCallSettlesInItsLength()
    {
        int[] sizes = [4, 8, 16, 32];
        foreach (var (form, program) in new (string, Func<int, string>)[] { ("a chain", OpenedChainCall), ("a shorter meet at each link", OpenedMeetCall) })
        {
            var rows = sizes.Select(m =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var metrics = CarriedMetrics(program(m));
                return (Insertions: metrics.Insertions, Steps: metrics.CallCaseSteps, Ms: watch.ElapsedMilliseconds);
            }).ToArray();
            output.WriteLine($"opened variables in one call, {form}, M {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
            foreach (var work in new[] { rows.Select(static x => x.Insertions).ToArray(), rows.Select(static x => x.Steps).ToArray() })
            {
                Assert.True(work[0] != 0 && MirBorrowsTest.Grows(work[..3], 4.5) && MirBorrowsTest.Grows(work[1..], 4.5), $"{form}: {string.Join(' ', rows)}");
            }
        }
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G1584's LowerEnds): a `let` of a Tuple declaring x, which has n lower bounds p_j in every case, equal
    // to h1.r by premise, and one b_i where s_i is ref for each of u pair binders (each a parameter slot of its own annotation): no premise
    // proves b_i's fit without its case, so its bound is conditional (u binders in the Targets), and a borrow-case premise makes b_i equal
    // to h1.r there, so each case has its strongest and the two ends are one Origin. Each size is valid. The per-case pass reads the 2^u
    // cases of the binders its Targets name, so the proof requests grow linearly in n with no binder (n = 8 to 64) and at most threefold
    // per binder (u = 1 to 6 with n = 4; design §5: at most 3^u reads per region over a body's requests).
    [Fact]
    public void ALowerBoundRowsCasesGrowWithItsBinders()
    {
        int[] sizes = [8, 16, 32, 64];
        var counts = sizes.Select(static n => Measured(PerCaseLowerBounds(0, n, "let"))).ToArray();
        var bits = Enumerable.Range(1, 6).Select(static u => Measured(PerCaseLowerBounds(u, 4, "let"))).ToArray();
        output.WriteLine($"lower bounds n {string.Join(", ", sizes)} at u 0: {string.Join(' ', counts)}; u 1 to 6 at n 4: {string.Join(' ', bits)}");
        var (linear, binders) = (counts.Select(static x => x.Requests).ToArray(), bits.Select(static x => x.Requests).ToArray());
        Assert.True(MirBorrowsTest.Grows(linear[..3], 2.5) && MirBorrowsTest.Grows(linear[1..], 2.5), string.Join(' ', linear));
        Assert.True(binders.Zip(binders.Skip(1)).All(static x => x.Second <= 3 * x.First), string.Join(' ', binders));
    }

    // RS-0b3 (RegionSolution's baseline: the lower floor at u condition bits; PLAN G1584's LowerEnds; SPEC 15.2.3, 15.3.6, 8.15.2): the row
    // above with x1 a `var`, e `static` by a premise and each T_i Owned, Owned judged over x1 (var), and the same with `var wz`, a
    // reading-cycle partner of x (partner). Each size is valid: each case's strongest lower bound is e, the partner not compared. A
    // borrow pattern's read solves every case above it (ChainCandidate), each over x's n + u + 1 lower bounds, and x1 has as many
    // components. With the region table each of the 2^u cases is solved once (StrongestEnd's rows): the strongest-end solves
    // (OriginProofMetrics.CaseSolves) at most double per bit, the proof requests (3^u pairs of EndOutlives at most) at most triple, and
    // ValueInReads and CandidateSteps grow at most 2.5-fold (u = 1 to 6 at n = 4, asserted; every counter and the time are printed). RS-3 c1
    // tightened the solves and requests from its parent's 3.5-fold (3^u solves). RS-4b's floor gives a row with partners one entry per
    // enumerated case.
    [Theory]
    [InlineData("var")]
    [InlineData("partner")]
    public void ALowerFloorSolvesTheCasesAboveEachBorrowPattern(string form)
    {
        var rows = Enumerable.Range(1, 6).Select(u => Measured(PerCaseLowerBounds(u, 4, form))).ToArray();
        output.WriteLine($"lower floor ({form}) u 1 to 6 at n 4: {string.Join(' ', rows)}");
        Assert.All(rows.Zip(rows.Skip(1)), x => Assert.True(
            x.Second.ValueInReads <= 2.5 * x.First.ValueInReads && x.Second.CandidateSteps <= 2.5 * x.First.CandidateSteps &&
            x.Second.CaseSolves <= 2 * x.First.CaseSolves && x.Second.Requests <= 3 * x.First.Requests,
            string.Join(' ', rows)));
    }

    // RS-3 c0 (design N1: the lower floor's every search; SPEC 15.3.6, 15.6.5, 8.15.2): x, of `var x1`, is told to outlive e in every
    // case (C{x}, contravariant) and, where s_i is ref, is outlived by q_i (Option<s_i{x}/T_i>, covariant), and d carries x1 and
    // returns at t0 what is `{x}`. Each size is valid: where every s_i is owner x reads its lower bound e; where some s_i is ref it
    // is invariant with an upper bound present, so its value is the meet of the q_i present; e outlives t0 and each q_i outlives e, so
    // each case's value outlives t0. The request of the case with no borrow is not exact (e does not outlive a meet of q_i), so it has no other
    // end, and no case's end is compared with another case's (RS-6a c3-3 removed that search, which added a comparison per case). The proof requests
    // are one per case beside a part linear in u, 2^u + 4u + 7, the candidate steps stay at dev's count and from u = 2 on grow at most 2-fold plus
    // one per bit, and the strongest-end solves do not grow (u = 1 to 6, asserted; every counter and the time are printed).
    [Fact]
    public void ALowerFloorThatIsNotExactComparesEachCaseOnce()
    {
        var rows = Enumerable.Range(1, 6).Select(static u => Measured(EveryFloor(u))).ToArray();
        output.WriteLine($"lower floor (every) u 1 to 6: {string.Join(' ', rows)}");

        // The owner's O-790 (A): each size is capped at dev's count, 4 * 2^u + u(u + 1) / 2, and the ratio is read from u = 2 on. The steps are
        // 4 * (2^u - 1) over the members of the case variables (CaseAtoms), 1 + 2 + ... + u where x1's declaration publishes its u slots' values,
        // each compared with the slots of that declaration before it (PublishRegionValue: the u-part), and 3 in the chain walk and BoundAtoms;
        // dev has one more, the read of the body's oracle gate that PLAN G2678 removes.
        int[] cap = [9, 19, 38, 74, 143, 277];
        Assert.All(rows.Index(), x => Assert.True(
            x.Item.CandidateSteps <= cap[x.Index] && x.Item.Requests <= (2 << x.Index) + (4 * (x.Index + 1)) + 7, string.Join(' ', rows)));
        Assert.All(rows.Zip(rows.Skip(1)), x => Assert.True(x.Second.CaseSolves <= x.First.CaseSolves, string.Join(' ', rows)));
        Assert.All(rows.Skip(1).Zip(rows.Skip(2)), x => Assert.True(x.Second.CandidateSteps <= (2 * x.First.CandidateSteps) + 1, string.Join(' ', rows)));
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G1667): n `var` regions under one pair binder, each a Callback's contravariant slot bounded below by the
    // one before in every case and the first by q where s is ref, read through a Closure returning the last against t (I: where s is owner
    // the first has no lower bound, so none has a value; one record). A5's split reads each failed carried source once, in the class's
    // case: MirOrigins.Work and the oracle's region reads grow linearly with n = 10, 20, 40 (asserted).
    [Fact]
    public void AFailedLowerReadingChainIsSplitOnceInTheClasssCase()
    {
        int[] sizes = [10, 20, 40];
        var rows = sizes.Select(static n =>
        {
            var c = MirBuildTest.Compile(LowerChain(n));
            var program = c.BuildMir();
            Assert.Single(program.Problems.All.ToArray(), static x => !x.IsRecord && x.Subject.Module == 0 && x.Code == DiagnosticCode.UnprovenOriginRelation_Kd);
            var (origins, metrics, work) = (new MirOrigins(c.Types, new MirCases(c.Types)), new OriginProofMetrics(), 0L);
            c.Binding.OriginProofMetrics = metrics;
            foreach (var body in program.Bodies.ToArray())
            {
                origins.Judge(body, MirCases.Count(body));
                work += origins.Work;
            }

            return (Work: work, Reads: metrics.RegionReads);
        }).ToArray();
        output.WriteLine($"lower chain N {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.True(MirBorrowsTest.Grows([.. rows.Select(static x => x.Work)], 2.5) && MirBorrowsTest.Grows([.. rows.Select(static x => x.Reads)], 2.5), string.Join(' ', rows));
    }

    // SPEC 15.3.6 (`a outlives (a and b)`), 15.6.5 (PLAN G2695): n calls in a chain through `var` locals, each with a second argument, so that
    // the region of a call is below the meet of that argument and the call's own value, and so below the meets of every later call. A choice
    // of such a later meet that names every Origin of a bound that the operand reaches itself is no choice of its own: one meet per call is
    // left to judge, where there was one per set of calls, 2^n - 1. The result in a `let` local, one Semantics case and two arguments per
    // call change nothing in that; with `held`, each result is also held at a fixed Origin of its own, which no other outlives, so there is
    // one meet per call and later held Origin. So the oracle's closures grow linearly, `held` quadratically, and A5's work at most cubically
    // (each call's walk reads the Origins that every later call's value names). Both are asserted, at sizes that are all valid.
    [Theory]
    [InlineData("var", 2.5)]
    [InlineData("let", 2.5)]
    [InlineData("one", 2.5)]
    [InlineData("two", 2.5)]
    [InlineData("held", 4.5)]
    public void AChainOfCallsThroughLocalsIsJudgedOncePerCall(string form, double factor)
    {
        int[] sizes = [3, 6, 12];
        var rows = sizes.Select(n => (Closures: CarriedMetrics(CallChain(form, n)).OracleClosures, Work: OriginWork(CallChain(form, n)))).ToArray();
        output.WriteLine($"call chain ({form}) N {string.Join(", ", sizes)}: closures, work {string.Join(' ', rows)}");
        Assert.True(MirBorrowsTest.Grows([.. rows.Select(static x => x.Closures)], factor) && MirBorrowsTest.Grows([.. rows.Select(static x => x.Work)], 8), string.Join(' ', rows));
    }

    // The same chains at a user's size (PLAN G2695): both are valid, and OwnershipStorageLimit_Kd refused each while the law kept one choice per
    // set of calls.
    [Theory]
    [InlineData("var", 25)]
    [InlineData("two", 12)]
    public void ALongChainOfCallsThroughLocalsIsAccepted(string form, int calls)
        => Assert.Empty(DiagnosticCorpus.Check(CallChain(form, calls)).Diagnostics.Select(static x => x.Code));

    // SPEC 15.2.2, 15.2.3 (PLAN G2080; DECISIONS R7-M312): n declaration Origins t{i}, each `static` by its own premise, each met with a
    // `var` region u at a fit, `let m{i}: ref{u and t{i}}/i32 = x`, where t{i} leaves the meet. Which Origins the premises prove
    // `static` is their fact, formed with a closure once per signature and BindDeclarations run whose premises end at `static`, not per
    // meet read: at every size f's alone, the one such signature the program reads a meet in, so its closure's insertions grow linearly
    // with n = 16 to 128 (asserted; the counts are printed). Each size is valid, by `x outlives static` (CarriedMetrics asserts no record).
    // f's is the one fact at every size. The library's Storage.sliceUniq<E, R> formed a second (o757 ruling 18, trace-s5) by reading its
    // formation meet `OwnedOrigins(E) and source` at `UniqRemainder<E>.init`; since O-757 C1 and PLAN G2334, that call's region has
    // `OwnedOrigins(E)` as its one complete bound, published as its value, so the meet is that atom (SPEC 15.3.6) and no meet is read.
    [Fact]
    public void TheOriginsPremisesProveStaticAreFormedOncePerSignature()
    {
        int[] sizes = [16, 32, 64, 128];
        var rows = sizes.Select(static n => CarriedMetrics(StaticMeets(n)).StaticPremises).ToArray();
        output.WriteLine($"static meets N {string.Join(", ", sizes)}: facts, insertions {string.Join(' ', rows)}");
        long[] work = [.. rows.Select(static x => x.Insertions)];
        Assert.True(rows.All(static x => x.Facts == 1) && MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));

        static string StaticMeets(int n)
            => $"func f(x: ref/i32, s: ref{{static}}/i32, {string.Join(", ", Enumerable.Range(0, n).Select(static i => $"t{i}: ref/i32"))})\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    t{i} outlives static\n")) + "    x outlives static\n    var u: ref/i32 = s\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    let m{i}: ref{{u and t{i}}}/i32 = x\n")) + "public func main() => ()\n";
    }

    // PLAN G2000 (SPEC 10.8, 15.3.6): in a chain `let k1 = pickw(k0, n, .None)`, ... each call opens its own region for the waiting part, so
    // the i-th result is a meet with i regions, as in a chain over an Origin parameter (`j1(k0, .None)`, ...). The slot step's walks and the
    // relations' steps grow linearly with n = 10, 20, 40, and A5's work is the other chain's plus pickw's own second argument: at most
    // j1's + 4n, and j1's grows at most 4.5x when n doubles (the owner's O-749 (A), 12-13). Since PLAN G1921 fixes each J2 region at its
    // call, both chains are quadratic: j1 n^2 + 3n + 5 (135, 465, 1,725), pickw exactly 4n more (175, 545, 1,885), about 7.5x less than
    // before at n = 10 and 67x at 100, where both grew about eightfold per doubling (PLAN G2009; dev e0b8753bb at n = 50, 100, 200: j1
    // 95,080, 712,655 and 5,515,305 steps, pickw 95,381, 713,256 and 5,516,506).
    [Fact]
    public void AGenericCallChainsRegionsCostWhatAnOriginParameterChainsCost()
    {
        int[] sizes = [10, 20, 40];
        var rows = sizes.Select(static n =>
        {
            var c = MirBuildTest.Compile(Chain(n, "pickw", ", n"));
            return (Walks: c.Binding.SlotWalkWork, Relation: c.Binding.RelationVisitWork, Work: OriginWork(c), Twin: OriginWork(Chain(n, "j1", string.Empty)));
        }).ToArray();
        output.WriteLine(string.Join(' ', rows));
        Assert.Equal(2 * (rows[1].Walks - rows[0].Walks), rows[2].Walks - rows[1].Walks);
        Assert.Equal(2 * (rows[1].Relation - rows[0].Relation), rows[2].Relation - rows[1].Relation);
        Assert.All(Enumerable.Range(0, sizes.Length), i => Assert.True(rows[i].Walks > 0 && rows[i].Work <= rows[i].Twin + (4 * sizes[i]), rows[i].ToString()));
        Assert.All(Enumerable.Range(1, sizes.Length - 1), i => Assert.True(rows[i].Twin <= 4.5 * rows[i - 1].Twin, $"{rows[i - 1]} {rows[i]}"));
    }

    // PLAN G2113 (SPEC 15.6.5; DECISIONS R7-M278): in the same pickw chain each call's region is fixed at its call (PLAN G1921), so A5
    // judges each edge between two fixed Origins by the body's oracle (MirOrigins.Direct), n(n + 5) / 2 of them, a meet's operands one
    // after another at one head. The oracle closes once per head while its graph stands (UniversalRelations.Close), so its closures grow
    // linearly with n = 10, 20, 40; one per edge before (fail-first on f8d659ca9: 4.7x the time of `check` at n = 800, s800-v).
    [Fact]
    public void AChainOfRegionsFixedAtTheirCallsClosesTheOracleOncePerHead()
    {
        int[] sizes = [10, 20, 40];
        var closures = sizes.Select(static n => CarriedMetrics(Chain(n, "pickw", ", n")).OracleClosures).ToArray();
        output.WriteLine($"oracle closures N {string.Join(", ", sizes)}: {string.Join(' ', closures)}");
        Assert.Equal(2 * (closures[1] - closures[0]), closures[2] - closures[1]);
    }

    // PLAN G2334 (SPEC 15.3.6, 15.4.4): a chain `let k1 = j1(k0, .None)`, ... whose first value is a parameter: each call's region has one
    // bound, the value of the one before, so it is read as that parameter's Origin at its call's end and A5's work grows linearly with
    // n = 10, 20, 40. The same chain from a `var`, whose region the body still bounds, is decided once per region and keeps the cost it had:
    // each value names the regions before it, at most 4.5x per doubling.
    [Fact]
    public void AChainOfCallsWithCompleteBoundsCostsItsLength()
    {
        int[] sizes = [10, 20, 40];
        var work = sizes.Select(static n => OriginWork(Chain(n, "j1", string.Empty))).ToArray();
        var waits = sizes.Select(static n => OriginWork(Chain(n, "j1", string.Empty).Replace("let k0", "var k0", StringComparison.Ordinal))).ToArray();
        output.WriteLine($"call chain N {string.Join(", ", sizes)}: {string.Join(' ', work)}; from a var: {string.Join(' ', waits)}");
        Assert.Equal(2 * (work[1] - work[0]), work[2] - work[1]);
        Assert.All(Enumerable.Range(1, sizes.Length - 1), i => Assert.True(waits[i] <= 4.5 * waits[i - 1], $"{waits[i - 1]} {waits[i]}"));
    }

    // SPEC 15.2.3, 8.15.2, 15.6.5 (PLAN G1667 (2), N3): `T is Owned` over a Tuple of four `var` regions whose values are `static`
    // parameters, under b = 0 to 6 `owner or ref` binders (each a parameter's), and once with one more binder that admits only `ref`: the
    // Owned judgment reads the regions once per borrow pattern of its varying binders, so ValueInReads doubles exactly with each varying
    // binder from b = 1 (b = 0 reads the case-free value, memoized; a pattern's case is read anew, until PLAN G1584's per-(region, cases)
    // memo), and a `ref`-only binder varies no pattern (the reads of b = 0). Each is valid.
    [Fact]
    public void AnOwnedJudgmentReadsEachBorrowPatternOnce()
    {
        var reads = Enumerable.Range(0, 7).Select(static b => CarriedMetrics(OwnedPatterns(b, false)).ValueInReads).ToArray();
        var refOnly = CarriedMetrics(OwnedPatterns(0, true)).ValueInReads;
        output.WriteLine($"ValueIn reads b 0 to 6: {string.Join(' ', reads)}; ref-only {refOnly}");
        Assert.NotEqual(0, reads[0]);
        Assert.All(Enumerable.Range(1, 6), b => Assert.Equal(reads[1] << (b - 1), reads[b]));
        Assert.Equal(reads[0], refOnly);
    }

    [Fact]
    public void AFixedReadWalksEachRegionOnce()
    {
        var small = RegionReads(8);
        var large = RegionReads(24);
        Assert.True(large <= (4 * small) + 8, $"region reads {small} at depth 8, {large} at depth 24");
    }

    // SPEC 15.6.5 (PLAN G2514, G1209; the owner's O-948 (3)): PLAN G1209's own program, the dag of `let` bindings: each `let a{i}` is, in
    // every nested Closure, a fixed Origin equal to p, so each node of a premise graph is a completed value, interned once (EqualRaw in
    // OriginPremiseClosure.Node, meet operands included), and the graphs' nodes grow linearly with n = 15, 30, 60. Each program is valid.
    // Before R7-M500 the region was read through its bounds and the time doubled per level from about 27 (over 141 s at 40 on c0f914716).
    [Fact]
    public void ALetDagIsReadAsItsValuesLinearly()
    {
        int[] depths = [15, 30, 60];
        var (nodes, meets, times) = (new long[3], new long[3], new long[3]);
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CarriedDag(depths[i], "let"));
            (nodes[i], meets[i], times[i]) = (metrics.Nodes, metrics.MeetIncidences, watch.ElapsedMilliseconds);
            Assert.NotEqual(0, nodes[i]);
        }

        output.WriteLine($"let dag N {string.Join(", ", depths)}: nodes {string.Join(", ", nodes)}; meet incidences {string.Join(", ", meets)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(nodes, 2.5), $"nodes {string.Join(", ", nodes)}");
    }

    // SPEC 15.6.5 (PLAN G2514; the owner's O-948 (3); artifacts/units/g2514/d41/land5/fix-eq): n nested Closures, each capturing the `let`
    // binding of the level above's capture (CarriedChain over `let`). Each `let x{i}`'s value is x{i-1}'s region, an enclosing `let` region
    // with a value, so in each nested body it is read in turn to p (EqualRaw, i steps at level i): no carried region is read, and the graphs'
    // nodes grow linearly with n = 15, 30, 60. Before EqualRaw read the chain to its end it stopped one step short, and the oracle read the
    // carried regions through. Each program is valid.
    [Fact]
    public void ALetChainIsReadInTurnToItsEnd()
    {
        int[] depths = [15, 30, 60];
        var (nodes, times) = (new long[3], new long[3]);
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CarriedChain(depths[i], "let"));
            (nodes[i], times[i]) = (metrics.Nodes, watch.ElapsedMilliseconds);
            Assert.Equal(0, metrics.RegionReads);
            Assert.NotEqual(0, nodes[i]);
        }

        output.WriteLine($"let chain N {string.Join(", ", depths)}: nodes {string.Join(", ", nodes)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(nodes, 2.5), $"nodes {string.Join(", ", nodes)}");
    }

    // SPEC 15.6.5's Closure sentence (R7-O2 A1; the Front's T4): n nested Closures, each capturing the `var` binding of the level above's
    // capture, the innermost returning it at p (chain); and each capturing two `var` bindings, whose values at the next level are both meets
    // of the two above (dag: two carried paths per level, 2^n paths in all; the code review's N5). Both are `var`: a `let` binding is p in
    // each nested body under the owner's O-948 (3), PLAN G2514, read in turn (ALetChainIsReadInTurnToItsEnd,
    // ALetDagIsReadAsItsValuesLinearly). Each body's oracle reads each region once, in turn included: the region
    // reads grow linearly with n (the row asserts them; the time is printed). n is 15, 30, 60 for the chain and 5, 10, 20 for the dag; the
    // `var` dag has no knee (base c0f914716: 3.6 s at 40, 4.4 s at 80, CLI CPU time with about 2.6 s of start-up).
    [Theory]
    [InlineData("chain", 15)]
    [InlineData("dag", 5)]
    public void ACarriedRegionChainReadsEachRegionOnce(string shape, int depth)
    {
        var reads = new long[3];
        var times = new long[3];
        int[] depths = [depth, 2 * depth, 4 * depth];
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            reads[i] = CarriedMetrics(shape == "dag" ? CarriedDag(depths[i], "var") : CarriedChain(depths[i], "var")).RegionReads;
            times[i] = watch.ElapsedMilliseconds;
            Assert.NotEqual(0, reads[i]);
        }

        output.WriteLine($"carried {shape} N {string.Join(", ", depths)}: region reads {string.Join(", ", reads)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(reads, 2.5), $"region reads {string.Join(", ", reads)}");
    }

    // SPEC 15.6.5, 8.15.2 (PLAN G1951): a nested body reads each region around it once per borrow pattern. n `var` regions, each
    // bounded by the one before and the first by p, the last named by a captured pair layer and related to p in its cases (chain): the
    // candidate reads (CandidateSteps) grow linearly with n = 8, 16, 32, 64 under one varying binder, and each further binder at most
    // doubles them (v = 0 to 6 at n = 4). n such regions, each in an outlives cycle with a contravariant slot that the next one's bounds name,
    // are one reading cycle, a solution set that each case read of a member passes over whole (RegionValue's contract; PLAN G1584's memo):
    // its reads grow at most as n^2 (cycle). n nested Closures that each forward the layer read it once each (nested). Each is valid.
    [Theory]
    [InlineData("chain", 2.5)]
    [InlineData("cycle", 4.5)]
    [InlineData("nested", 2.5)]
    public void ACarriedSetIsWalkedOncePerCase(string shape, double growth)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n => CarriedMetrics(CarriedCases(shape, n, 1))).ToArray();
        long[][] counts = [[.. rows.Select(static x => x.CandidateSteps)], [.. rows.Select(static x => x.RegionReads)]];
        var binders = Enumerable.Range(0, 7).Select(v => CarriedMetrics(CarriedCases(shape, 4, v)).CandidateSteps).ToArray();
        output.WriteLine($"{shape} n 8 to 64 at v 1: steps, region reads {string.Join("; ", counts.Select(static x => string.Join(' ', x)))}; steps at v 0 to 6, n 4: {string.Join(' ', binders)}");
        Assert.All(counts, x => Assert.True(MirBorrowsTest.Grows(x[..3], growth) && MirBorrowsTest.Grows(x[1..], growth), string.Join(' ', x)));
        Assert.True(binders.Zip(binders.Skip(1)).All(static x => x.Second <= 2 * x.First), string.Join(' ', binders));
    }

    // SPEC 15.6.5, 15.4.3 rule 4 (R7-O2 O2-H): n nested Closures, each capturing the `let` binding r of the outer body, the innermost a
    // literal whose header names r's region, which it reads as its value while its body is bound too: the reads of a region in a body grow
    // linearly with n (asserted; the time is printed). Each is valid (MissingOriginBinding_Kd at the header before O2-H). n is 15, 30, 60.
    [Fact]
    public void AHeadersOuterRegionIsReadOnceInEachBody()
    {
        var (reads, times) = (new long[3], new long[3]);
        int[] depths = [15, 30, 60];
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            reads[i] = CarriedMetrics(CarriedHeader(depths[i])).ValueInReads;
            times[i] = watch.ElapsedMilliseconds;
            Assert.NotEqual(0, reads[i]);
        }

        output.WriteLine($"carried header N {string.Join(", ", depths)}: ValueIn reads {string.Join(", ", reads)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(reads, 2.5), $"ValueIn reads {string.Join(", ", reads)}");
    }

    // SPEC 15.2.3, 15.3.6, 15.6.5 (R7-O2 A1+A2; the owner's O-471 (a), O-481 (b); the Front's D6): n nested Closures, each declaring a `var`
    // bound by the captured `var` of the level above (chain), or two, each bound by both above (diamond: two carried paths per level), and
    // the erasure of a Closure over the innermost region, whose Owned is read through each candidate in turn to `static` at Final
    // (JudgeErasedOwned): the region reads in a body (one per
    // region and body per version, ValueIn) grow linearly with n (asserted; the time is printed). Each is valid. n is 15, 30, 60 for the
    // chain and 10, 20, 40 for the diamond.
    [Theory]
    [InlineData("chain", 15)]
    [InlineData("diamond", 10)]
    public void AnErasuresOwnedReadsEachCarriedCandidateOnce(string shape, int depth)
    {
        var (values, times) = (new long[3], new long[3]);
        int[] depths = [depth, 2 * depth, 4 * depth];
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(ErasedCarried(shape == "diamond", depths[i]));
            (values[i], times[i]) = (metrics.ValueInReads, watch.ElapsedMilliseconds);
            Assert.NotEqual(0, metrics.ValueInReads);
        }

        output.WriteLine($"erased {shape} N {string.Join(", ", depths)}: ValueIn reads {string.Join(", ", values)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(values, 2.5), $"ValueIn reads {string.Join(", ", values)}");
    }

    // SPEC 15.8.2, 15.6.5 (PLAN G922 envr R1.6): d nested Closures (d = 1 to 4), each capturing the n `let` bindings of the level above
    // and the innermost Borrowing each, under borrowed receivers: each Borrow's atom reads as its Closure's receiver Origin by one row
    // (the receiver resolution's Closure row, after SuppliedAtUse; DECISIONS R4-M133), and each classification moves the region-graph
    // version once whatever n is, so the premise closures' work, the MIR's Origin work and the Closure-row reads grow linearly with n =
    // 10, 20, 40 at each depth (asserted; the counts and the time are printed). Each is valid.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EnvironmentBorrowsReadByTheirReceiverLinearly(int depth)
    {
        var (work, mir, rows, moves, times) = (new long[3], new long[3], new long[3], new long[3], new long[3]);
        int[] sizes = [10, 20, 40];
        for (var i = 0; i < sizes.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(EnvironmentBorrows(sizes[i], depth));
            var (receiver, toStatic, unchanged) = metrics.ClosureRows;
            (work[i], rows[i], moves[i], times[i]) = (metrics.Insertions + metrics.Activations + metrics.Decrements, receiver + toStatic + unchanged, metrics.ClassifyMoves, watch.ElapsedMilliseconds);
            mir[i] = OriginWork(EnvironmentBorrows(sizes[i], depth));
            Assert.NotEqual(0, receiver);
        }

        var series = $"closure work {string.Join(", ", work)}; MIR work {string.Join(", ", mir)}; Closure rows {string.Join(", ", rows)}; version moves {string.Join(", ", moves)}";
        output.WriteLine($"environment Borrows d {depth}, n 10, 20, 40: {series}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(work, 2.5) && MirBorrowsTest.Grows(mir, 2.5) && MirBorrowsTest.Grows(rows, 2.5), series);
        Assert.True(moves[0] == moves[2], series);
    }

    // SPEC 15.6.3, 15.6.5 (PLAN G1526 P2a, G1526-27, G672; RC-F76 2): n nested Closures, each capturing in turn a raw Borrow past a stored
    // borrow, `(*p).r.x@ref` with `p: raw/X{origin a}` (ClosureEnvironmentOriginTest's rwsb), and relating it to `a`: the borrow takes the
    // stored borrow's Origin `a`, no anchor, which each body that carries it reads as a fixed Origin, so the premise closures' work grows
    // linearly with n = 15, 30, 60 (asserted; the time is printed). Each is valid.
    [Fact]
    public void ACarriedBorrowPastAStoredBorrowIsReadOncePerEnvironment()
    {
        var (work, times) = (new long[3], new long[3]);
        int[] depths = [15, 30, 60];
        for (var i = 0; i < depths.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var metrics = CarriedMetrics(CarriedPastStoredBorrow(depths[i]));
            (work[i], times[i]) = (metrics.Insertions + metrics.Activations + metrics.Decrements, watch.ElapsedMilliseconds);
            Assert.NotEqual(0, work[i]);
        }

        output.WriteLine($"carried anchor N {string.Join(", ", depths)}: closure work {string.Join(", ", work)}; ms {string.Join(", ", times)}");
        Assert.True(MirBorrowsTest.Grows(work, 2.5), $"closure work {string.Join(", ", work)}");
    }

    // R7-N5 B8a (R7-O2's ValueIn memo, one run's): a second Bind of the same compilation, warm (the edit counter moved or not), reads every
    // carried candidate again (as many ValueIn reads as the first run, never the first run's entries at an equal region-graph version).
    [Theory]
    [InlineData("chain", false)]
    [InlineData("diamond", false)]
    [InlineData("chain", true)]
    [InlineData("diamond", true)]
    public void ASecondRunReadsEveryCarriedCandidateAgain(string shape, bool invalidate)
    {
        var c = Carried(ErasedCarried(shape == "diamond", 4));
        var first = CarriedMetrics(c);
        if (invalidate)
        {
            c.InvalidateSourceAnalysis();
        }

        Assert.Equal(first.ValueInReads, CarriedMetrics(c).ValueInReads);
    }

    // R7-N5 B8a: after an edit that parses every node again, the memo holds the second run's entries alone, as many as the first run's,
    // none keyed by a removed body or its Origins.
    [Theory]
    [InlineData("chain")]
    [InlineData("diamond")]
    public void AnEditLeavesNoEarlierRunInTheValueInMemo(string shape)
    {
        var source = ErasedCarried(shape == "diamond", 4);
        var c = Carried(source);
        CarriedMetrics(c);
        var entries = ValueInMemo(c).Count;
        c.Kotonoha.RootKoto.Clear();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source.Replace("func f(", "func h(", StringComparison.Ordinal));
        CarriedMetrics(c);
        Assert.Equal(entries, ValueInMemo(c).Count);
    }

    // RS-0b3 (RegionSolution's baseline: V independent `var` bodies under the one region-graph version; SPEC 15.2.3, 15.3.6, 15.6.5): V
    // bodies in one compilation, each a chain of three `var` regions from a `static` parameter, read once no body is being bound by the
    // Owned judgments of two erased Closures and by one returning the last at `static`. Each size is valid. Every body's bounds and
    // Closures move the one version, which discards every body's memo; a read per move would make the counters quadratic in V. These
    // reads all come after the last move, so the counters grow linearly with V = 8 to 64 (asserted; every counter and the time are
    // printed), as with a version per body: RS-3's choice of its table's version.
    [Fact]
    public void IndependentBodiesRegionsAreReadLinearlyUnderOneVersion()
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(static v => Measured(IndependentBodies(v))).ToArray();
        output.WriteLine($"independent bodies V {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        Assert.NotEqual(0, rows[0].RegionReads);
        AssertGrows(rows, 2.5);
    }

    // SPEC 15.6.5, 23.1.2 (DECISIONS BU-62; PLAN G318): k Semantics binders and k declaration rows b >= x, each in one binder's borrow
    // cases, reach the last edge x >= a through x, which a failed clause leaves Unbound: the declaration judge's chain work grows with
    // the rows, never with the combinations of their conditions. Every size is invalid by the clause (15.3.3) and the chain (15.6.5).
    [Fact]
    public void DeclarationChainWorkGrowsWithTheRows()
    {
        var small = DeclarationChainWork(3);
        var large = DeclarationChainWork(12);
        Assert.True(large <= (4 * small) + 8, $"declaration chain work {small} at 3 binders, {large} at 12");
    }

    // PLAN G824 (SPEC 15.6.1, 15.6.5; its design review's B1): rule W reads a slot the body's relations make equal to a fixed Origin as
    // Fixed. N slots reborrow p's referent (each equal to a by uniq's invariance) and each receives a copy of the one before, from a
    // local's borrow (a covariant chain: each slot reaches the chain's start), in a body whose one run covers two classes (a pair binder's
    // masked row; m and w lie behind references, so no Drop has a Type a case substitutes, PLAN G1507). Each size is invalid with one
    // conflict, derived. MirOrigins.Work, with the classes' edges re-formed and indexed for its
    // queries, grows linearly at N = 32 to 256: a walk per slot and a re-index per slot and class made it quadratic.
    [Fact]
    public void RuleWsEqualityIsLinearInTheChainAndItsClasses()
    {
        var rows = new[] { 32, 64, 128, 256 }.Select(static n => MirBorrowsTest.RuleW(
            "func shape<s/T> {origin u, origin a} (p: uniq{u}/ref{a}/i32, m: ref/(s/T), o: ref/(Option<s{u}/ref{a}/i32>))\n" +
            "    s is owner or ref\n    let w: ref/(Option<s{u}/ref{a}/i32>) = o\n    var x = 0\n    var t0 = x@ref\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    var t{i + 1} = t{i}\n    var r{i} = p@follow@uniq\n    r{i}@follow = t{i + 1}\n")))).ToArray();
        var work = rows.Select(static x => x.Origins).ToArray();
        output.WriteLine($"N 32, 64, 128, 256: origins {string.Join(", ", work)}");
        Assert.All(rows, static x => Assert.Equal((2, true, 1), (x.Classes, x.OneRun, x.Derived)));
        Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), $"origins {string.Join(", ", work)}");
    }

    // PLAN G824 (its re-review's R1): Fixed's equality costs per class (1 + F') x (E + N), F' the class's Fixed nodes with in- and
    // out-edges, each walked both ways up to the next Fixed node; so it is linear in the body at a fixed signature and in separate cycles,
    // not in F' (P Fixed Origins sharing a chain of 4P copies grow as P x 4P). Here MirOrigins.Work is linear in K, 16 Fixed Origins
    // joined through one covariant chain of K copies (K = 64 to 512), and in P, each of P Fixed Origins on a cycle of its own (P = 4 to
    // 32: past 64 Fixed sources Judge's own fixed pass, components x their words (TyCtxt.OriginChains), takes a second word). Each program
    // is invalid with one conflict, derived: a local's borrow stored through p's reborrowed referent, equal to a0 (SPEC 15.6.1, 15.6.5);
    // the premises z{i} make every a{i} equal, so no other relation fails.
    [Theory]
    [InlineData(new[] { 16, 16, 16, 16 }, new[] { 64, 128, 256, 512 })]
    [InlineData(new[] { 4, 8, 16, 32 }, new[] { 0, 0, 0, 0 })]
    public void RuleWsEqualityIsLinearInTheBodyAndInSeparateCycles(int[] fixedCounts, int[] chains)
    {
        var rows = fixedCounts.Select((p, i) => MirBorrowsTest.RuleW(FixedNodes(p, chains[i]))).ToArray();
        var work = rows.Select(static x => x.Origins).ToArray();
        output.WriteLine($"P {string.Join(", ", fixedCounts)}, K {string.Join(", ", chains)}: origins {string.Join(", ", work)}");
        Assert.All(rows, static x => Assert.Equal((1, true, 1), (x.Classes, x.OneRun, x.Derived)));
        Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), $"origins {string.Join(", ", work)}");
    }

    // SPEC 15.3.7, 15.6.4 step 3 (R7-O1 d; its design review's C2): a signature part's well-formedness premises over a Type that shares
    // its parts. n locals each pair the one before, a Tuple DAG of 2^n paths over `ref{t}/i32`; `see` takes the last by reference
    // (its instantiated input: the selection's bounds and the selected call's obligations) and `pick` returns it again (a result that
    // carries premises: the inference's bounds and the call's obligations). Each walk visits a distinct part once per query beside the
    // same argument and substituted parts (DECISIONS BU-132), so its visits grow linearly in n (32, 64, 128); a walk per path meets 2^128.
    // Binding is the walk's phase, so the row binds only: the Tuple's 2^n leaves are past every generation limit.
    [Fact]
    public void WellFormedPremisesVisitEachSharedPartOnce()
    {
        var visits = new[] { 32, 64, 128 }.Select(static n => WellFormedParts(n)).ToArray();
        output.WriteLine($"n 32, 64, 128: well-formed parts {string.Join(", ", visits)}");
        Assert.True(visits[1] > visits[0] && MirBorrowsTest.Grows(visits, 2), $"well-formed parts {string.Join(", ", visits)}");
    }

    // SPEC 15.2.3 (PLAN G2264, its design section 8): a chain of n nested projections `P.(C<ref{y}/i32>).N` ... `.N` below a layer, in
    // an input, in the result, in a `var` whose omitted layer Origin is a region, whose row keeps the atom whole (PLAN G2422), and at a call
    // whose pattern names the chain's subject, whose bounds ask it part by part. One atom per distinct
    // projection (OwnedOrigin's one atom per abstract Type, O-757 C1: the projection atoms interned at the program's binders), beside a
    // constant of the callee's own (8, 16, 32); the well-formed parts the same at every size, as a projection is its atom alone and no
    // level's parts are asked (O-757 C1; one per level before); and the rows the same at every size (a level's parts are rows already
    // formed). Each size is valid, by `y outlives b`: the whole analysis records nothing (CarriedMetrics; at size 8 this is
    // chain8-v, which C1's merge rejected at `return r` when `var r`'s row was split over P's owned atom, O-757 C1 round 2).
    [Fact]
    public void AChainOfNestedProjectionsHasOneAtomPerProjection()
    {
        var rows = new[] { 8, 16, 32 }.Select(static n =>
        {
            var inner = "P" + string.Concat(Enumerable.Repeat(".(C<ref{y}/i32>).N", n - 1));
            var chain = inner + ".(C<ref{y}/i32>).N";
            var c = Carried(ContractChain.Expand($"contract C[{n + 1}]<A>\n    associate N is C<A>\n" + "func see<Q is C[0]<ref{z}/i32>>(x: ref/(Q.(C<ref{z}/i32>).N), z: ref/i32) -> ()\n    return\n" +
                $"func f<P is C<ref{{y}}/i32>>(t: ref/({chain}), y: ref/i32) -> ref{{t}}/({chain})\n    y outlives t\n" +
                $"    see<{inner}>(t, y)\n    var r: ref/({chain}) = t\n    return r\npublic func main() => ()\n"));
            var parts = CarriedMetrics(c).WellFormedParts;
            var atoms = KotoTree.Walk(c.Kotonoha.RootKoto).Sum(static x => HirTables.Of(x).Families.OriginAtoms.Get(x.SyntaxId)?.Count(static a => a?.Projection is not null) ?? 0);
            return (Size: n, Atoms: atoms, Parts: parts, Rows: (long)c.Binding.Obligations.Count);
        }).ToArray();
        output.WriteLine($"chain 8, 16, 32: (size, atoms, well-formed parts, rows) {string.Join(' ', rows)}");
        Assert.All(rows, x => Assert.True(x.Atoms - x.Size == rows[0].Atoms - rows[0].Size && x.Parts == rows[0].Parts && x.Rows == rows[0].Rows, string.Join(' ', rows)));
    }

    // SPEC 15.3.5, Input premises (PLAN G2213): a Field whose Function Type takes a chain of n borrow layers: the variance scan reads each
    // layer's relation to the next layer, whose own walk reads the rest (RelatedBelow), so its premises grow linearly in n; a layer read
    // against everything below it meets n of them per layer. The layers name one slot, two in turn, or end in a Type slot.
    [Theory]
    [InlineData("struct C {origin a, origin b}", "ref{a}/i32", "a", "a")]
    [InlineData("struct C {origin a, origin b}", "ref{a}/i32", "b", "a")]
    [InlineData("struct C<T> {origin a, origin b}", "ref{a}/T", "b", "a")]
    public void AnInputsChainOfLayersIsScannedOncePerLayer(string head, string inner, string odd, string even)
    {
        var premises = new[] { 32, 64, 128 }.Select(Scanned).ToArray();
        output.WriteLine($"layers 32, 64, 128: scanned premises {string.Join(", ", premises)}");
        Assert.True(premises[1] > premises[0] && MirBorrowsTest.Grows(premises, 2), $"scanned premises {string.Join(", ", premises)}");

        long Scanned(int layers)
        {
            var type = new StringBuilder(inner);
            for (var i = 1; i < layers; i++)
            {
                type.Insert(0, $"ref{{{(i % 2 == 1 ? odd : even)}}}/");
            }

            var (c, _) = WellFormedParts($"{head}\n    let call: ({type}) -> i32\npublic func main() => ()\n");
            return c.Binding.OriginProofMetrics!.ScannedPremises;
        }
    }

    // SPEC 15.3.5 (R7-D3 A; PLAN G144): a chain of Closures, each taking the one before it, the first naming y's Origin, so each has that Origin as
    // its argument through all those before it. A definition's slots are formed once, each from the slots of the one before: the walks and the
    // scanned premises grow linearly in the links. Read again at each ask, 400 links took 86 s to check (dev 87519cc6e2).
    [Fact]
    public void AClosureChainsSlotsAreFormedOnceEach()
    {
        var rows = new[] { 40, 80, 160 }.Select(static n =>
        {
            var source = new StringBuilder("func pass<F, G is Callable<(ref/F) -> i32>>(f: ref/F, g: G) -> G\n    return g@move\npublic func main()\n");
            source.Append("    let outer = func [] (y: ref/i32) -> i32\n        let c0 = func [] (z: ref/ref{y}/i32) -> i32 => 0\n");
            for (var i = 1; i <= n; i++)
            {
                source.Append($"        let c{i} = pass(c{i - 1}@ref, func [] (x) -> i32 => 1)\n");
            }

            var (c, _) = WellFormedParts(source.Append("        return 0\n    let v = 1\n    let n = outer(v@ref)\n").ToString());
            return (Links: n, Walks: (long)c.Binding.OccurrenceWork, Premises: c.Binding.OriginProofMetrics!.ScannedPremises);
        }).ToArray();
        output.WriteLine($"closure chain: {string.Join(' ', rows)}");
        Assert.True(rows[1].Walks > rows[0].Walks && MirBorrowsTest.Grows(rows.Select(static x => x.Walks).ToArray(), 2), string.Join(' ', rows));
        Assert.True(MirBorrowsTest.Grows(rows.Select(static x => x.Premises).ToArray(), 2), string.Join(' ', rows));
    }

    // SPEC 15.6.1 (PLAN G1995; DECISIONS R7-M310): what each of n unannotated locals adds to a body, the parts of its Type that are walked
    // and the relations that it states as rows: nothing for a Type that relates nothing (BoundType.FormsRelation), one row per relation of a
    // `var`'s own regions, and for a `let` one per relation between two regions of its value and none over fixed Origins or a local's Borrow.
    // An abstract Type's owned atom, under `ref/P` or a pair's `s{k}/P` alike (PLAN G2134), is walked, and stated by the initializer alone.
    [Theory]
    [InlineData("view", "    var r# = y\n", 0, 0)]
    [InlineData("layer", "    var r# = v\n", 3, 1)]
    [InlineData("abstract", "    var r# = a\n", 3, 0)]
    [InlineData("pair", "    var r# = z\n", 3, 0)]
    [InlineData("clause", "    var r# = d\n", 1, 1)]
    [InlineData("let", "    let r# = h\n", 3, 1)]
    [InlineData("borrow", "    let r# = g@ref\n", 3, 0)]
    [InlineData("fixed", "    let r# = v\n", 3, 0)]
    public void AnInferredLocalStatesEachRelationOfItsTypeOnce(string form, string local, int parts, int rows)
    {
        var small = Cost(16);
        var large = Cost(32);
        Assert.Equal((form, parts, rows), (form, (int)(large.Parts - small.Parts) / 16, (large.Rows - small.Rows) / 16));

        (long Parts, int Rows) Cost(int locals)
        {
            var source = new StringBuilder(InferredTypes);
            for (var i = 0; i < locals; i++)
            {
                source.Append(local.Replace("#", i.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
            }

            var (c, visits) = WellFormedParts(source.Append("public func main() => ()\n").ToString());
            return (visits, c.Binding.Obligations.Count(static x => x.WellFormed || x.Clause is not null));
        }
    }

    // The same for one `let`: a borrow of the last of n locals that pair the one before (2^n paths over two regions), and a value of 2n slots,
    // every other one without a candidate, whose clauses relate each slot to the next.
    [Theory]
    [InlineData("shared")]
    [InlineData("slots")]
    public void AnInferredTypesRelationsAreReadLinearly(string form)
    {
        var visits = new[] { 16, 32, 64 }.Select(n => WellFormedParts(form == "shared" ? SharedBorrow(n) : OpenSlotChain(n)).Parts).ToArray();
        output.WriteLine($"{form}, n 16, 32, 64: well-formed parts {string.Join(", ", visits)}");
        Assert.True(visits[1] > visits[0] && MirBorrowsTest.Grows(visits, 2), $"{form}: well-formed parts {string.Join(", ", visits)}");
    }

    // SPEC 15.6.4 step 3, 15.3.6 (PLAN G2055; DECISIONS R7-M321): n `var`s built from t's parts in one loop, and t from each, of a Type whose
    // clause bounds b by a, so the value of the cycle of b regions meets the n + 2 regions of a's cycle; each call's retention resolves it
    // at its use (PremiseNode). The meets formed grow linearly with n = 16, 32, 64: no use meets such a value's operands again.
    [Fact]
    public void AValueOfMeetsIsResolvedWithoutMeetingItAgain()
    {
        var unions = new[] { 16, 32, 64 }.Select(static n => CarriedMetrics(ClauseLoop(n)).Unions).ToArray();
        output.WriteLine($"n 16, 32, 64: meets formed {string.Join(", ", unions)}");
        Assert.True(MirBorrowsTest.Grows(unions, 2), $"meets formed {string.Join(", ", unions)}");

        static string ClauseLoop(int n)
            => ClauseType + "func f(x: ref/i32, y: ref/i32) -> i32\n    var t = D.init(p: x, q: y)\n    var i = 0\n    while i < 3\n        i += 1\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"        var a{i} = D.init(p: t.p, q: t.q)\n        t = D.init(p: a{i}.p, q: a{i}.q)\n")) +
                "    return x@follow\npublic func main() => ()\n";
    }

    // SPEC 15.3.6 (PLAN G2066): a meet none of whose operands' images differs is its own image (Binding.MeetImage), so reading it costs no
    // meet: the case-free value of G2208's cycle of 16 `var` regions, a meet of 16 fixed atoms, read r = 1, 4 and 16 times by LowerInTurn,
    // which rebuilt every meet operand by operand before (G2208 D), forms as many meets at every r (OriginProofMetrics.Unions).
    [Fact]
    public void AnUnchangedMeetCostsNoMeet()
    {
        var c = Carried(Cycle(16));
        _ = CarriedMetrics(c);
        var b = c.Binding;
        var meet = RegionTableTest.Regions(b).Select(x => RegionTableTest.CaseFreeValue(b, x))
            .First(x => x is { Kind: OriginKind.Intersection, Operands.Count: >= 16 } && ReferenceEquals(b.LowerInTurn(x, BorrowPattern.None), x))!;
        var unions = new[] { 1, 4, 16 }.Select(r =>
        {
            var metrics = new OriginProofMetrics();
            b.OriginProofMetrics = metrics;
            for (var i = 0; i < r; i++)
            {
                Assert.Same(meet, b.LowerInTurn(meet, BorrowPattern.None));
            }

            return metrics.Unions;
        }).ToArray();
        output.WriteLine($"a meet of {meet.Operands.Count} read 1, 4, 16 times: meets formed {string.Join(", ", unions)}");
        Assert.Equal(unions[0], unions[2]);

        // G2208's program (meet form): n `var` regions a{i} on one `outlives` cycle, each also over its own p{i}, read as one meet end.
        static string Cycle(int n)
        {
            var all = Enumerable.Range(0, n);
            return new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n")
                .Append("func f(t: ref/i32").AppendJoin(string.Empty, all.Select(static i => $", p{i}: ref/i32")).Append(") -> i32\n")
                .AppendJoin(string.Empty, all.Select(static i => $"    p{i} outlives t\n"))
                .AppendJoin(string.Empty, all.Select(static i => i == 0 ? "    var a0 = p0\n" : $"    var a{i} = a{i - 1}\n    a{i} = p{i}\n"))
                .Append(CultureInfo.InvariantCulture, $"    a0 = a{n - 1}\n    var rk: Option<C{{origin r}}> = .None\n")
                .Append("    let e: Option<ref{").AppendJoin(" and ", all.Select(static i => $"a{i}")).Append(" and t}/ref{r}/i32> = .None\n")
                .Append("    let d = func [rk@move] (z: ref{r}/i32) -> ref{t}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
        }
    }

    // SPEC 15.2.2, 15.6.1 (PLAN G2485; M's review r3, condition 1): u's call of g owes the chain p{k-1} outlives p{k} through the domains of
    // n applications `X.(KV).View{p{k-1}, p{k}}` among a nested signature's inputs (g2485/rv1/scale/s-call<n>), which u's clauses give.
    // The call's solve reads each domain as an input's well-formedness, so each p{k}'s value meets the values before it, and Conditional
    // asks each operand of such a meet once in the solve (OriginInference.Proofs). Asked whole, each new meet was one more node that every
    // later closure walked: n = 128 took 457 s. From n = 32 to 64 the proof requests and their closures grow as n^2, the meets formed as
    // about n^2.4, as the check's time does past 64 (PLAN G2485's open growth: 7.9 s at 128, the clause spelling 3.9 s).
    [Fact]
    public void ACallOwingDomainsAsksEachOperandOnce()
    {
        var rows = new[] { 32, 64 }.Select(static n => CarriedMetrics(DomainCall(n))).Select(static x => (x.Requests, x.Closures, x.Unions)).ToArray();
        var text = $"n 32, 64: requests, closures, meets formed {string.Join(' ', rows)}";
        output.WriteLine(text);
        Assert.True(rows[1].Requests <= (4 * rows[0].Requests) + 64 && rows[1].Closures <= (4 * rows[0].Closures) + 64 && rows[1].Unions <= 6 * rows[0].Unions, text);

        static string DomainCall(int n)
        {
            var inputs = string.Concat(Enumerable.Range(0, n + 1).Select(static k => $"x{k}: ref/i32, "));
            var nested = string.Concat(Enumerable.Repeat("(", n)) + string.Join(", ", Enumerable.Range(1, n).Select(static k => $"Option<X.(KV).View{{x{k - 1}, x{k}}}>) -> i32"));
            return "contract KV\n    associate View{origin a, origin b}\n        a outlives b\nstruct S0\n    Self is Copy\n    Self is KV\n    associate View{_, _} is i32\n" +
                $"    public init() => ()\nfunc g<X is KV>({inputs}o: X, f: Option<{nested}>) -> i32\n    return 0\nfunc u<Y is KV and Copy>({inputs}o: Y) -> i32\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"    x{k - 1} outlives x{k}\n")) +
                $"    return g({string.Concat(Enumerable.Range(0, n + 1).Select(static k => $"x{k}, "))}o, .None)\npublic func main() => ()\n";
        }
    }

    // SPEC 15.3.6, 15.6.5 (RegionTable's partition rule; RS-6g, PLAN G2208): n `var` regions a{i} in one outlives cycle, each also over its own
    // p{i}, read by r's chain-end comparisons (StrongestEnd's LongerRead) as the operands of one meet end (meet) or as n ends beside t (ends).
    // The cycle's value, the meet of the n p{i}, is a function of its least case alone, so each read takes the one meet formed there, whatever its
    // other cases: the meets formed grow linearly with n = 16, 32, 64, not as n^2 (once per member). meet guards the floor that the body's oracle
    // equates each member by (FloorOf's harvest), ends the read of each end's value, met whole (OperandsAt); both the readers before them.
    [Theory]
    [InlineData("meet")]
    [InlineData("ends")]
    public void AnUpperCyclesMeetIsFormedOncePerLeastCase(string form)
    {
        var unions = new[] { 16, 32, 64 }.Select(n => CarriedMetrics(CycleEnds(form, n)).Unions).ToArray();
        output.WriteLine($"{form}, n 16, 32, 64: meets formed {string.Join(", ", unions)}");
        Assert.True(MirBorrowsTest.Grows(unions, 2), $"{form}: meets formed {string.Join(", ", unions)}");

        static string CycleEnds(string form, int n)
        {
            var all = Enumerable.Range(0, n);
            var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n")
                .Append("func f(t: ref/i32").AppendJoin(string.Empty, all.Select(static i => $", p{i}: ref/i32")).Append(") -> i32\n")
                .AppendJoin(string.Empty, all.Select(static i => $"    p{i} outlives t\n"))
                .AppendJoin(string.Empty, all.Select(static i => i == 0 ? "    var a0 = p0\n" : $"    var a{i} = a{i - 1}\n    a{i} = p{i}\n"))
                .Append(CultureInfo.InvariantCulture, $"    a0 = a{n - 1}\n    var rk: Option<C{{origin r}}> = .None\n");
            source = form == "meet" ? source.Append("    let e: Option<ref{").AppendJoin(" and ", all.Select(static i => $"a{i}")).Append(" and t}/ref{r}/i32> = .None\n")
                : source.AppendJoin(string.Empty, all.Select(static i => $"    let e{i}: Option<ref{{a{i} and t}}/ref{{r}}/i32> = .None\n"));
            return source.Append("    let d = func [rk@move] (z: ref{r}/i32) -> ref{t}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
        }
    }

    // A chain of n borrows, each of the one before: each local's Type has as many layers as its place in the chain and each layer one relation,
    // to the nearest layer below it (NextStored), so the parts of n locals grow as n^2. A `let` states no row, since its layers are a
    // local's Borrows; a `var` one for each pair of its own regions. The form withdrawn before R7-M310 took n^4 steps here. Rows counts the
    // program's own rows: the library's Types publish their formations (O-757 (A); o757 ruling 16.3), rows that are no layer of the chain.
    [Theory]
    [InlineData("let")]
    [InlineData("var")]
    public void AChainOfBorrowsStatesOneRelationPerLayer(string binding)
    {
        var sizes = new[] { 16, 32, 64 }.Select(Chain).ToArray();
        var text = string.Join(", ", sizes.Select(static x => $"{x.Parts} parts {x.Rows} rows"));
        output.WriteLine($"{binding}, n 16, 32, 64: {text}");
        Assert.True(sizes[2].Parts <= (4 * sizes[1].Parts) + 64 && sizes[2].Rows <= (4 * sizes[1].Rows) + 64, text);
        Assert.Equal(binding == "let", sizes[2].Rows == 0);

        (long Parts, int Rows) Chain(int n)
        {
            var source = new StringBuilder("func f(x: ref/i32) -> ()\n    ").Append(binding).Append(" a0 = x\n");
            for (var i = 1; i < n; i++)
            {
                source.Append(CultureInfo.InvariantCulture, $"    {binding} a{i} = a{i - 1}@ref\n");
            }

            var (c, visits) = WellFormedParts(source.Append("public func main() => ()\n").ToString());
            return (visits, c.Binding.Obligations.Count(static x => (x.WellFormed || x.Clause is not null) && !x.Use.Kotonoha.Syntax.IsLibrary));
        }
    }

    // SPEC 15.8.2, 15.3.6, 8.15.2 (PLAN G3045): the dag of ALetDagIsReadAsItsValuesLinearly with a value per case: each level's two slots are the meet of
    // the level above's two where s is a borrow and have no value where it is none, and the innermost body supplies p at the last one. The ways down are
    // 2^n; what is supplied is read once per region and case (RecordSupply), so the meets formed grow as n^2 at most over n = 10, 20, 40. Each is valid.
    // PLAN G2973: what the slot is in turn (EndsByCase) is read once per region too; one more level doubled the time before, so the last depth did not end.
    [Fact]
    public void ASupplyAtADagOfSlotsWithAValuePerCaseIsReadOncePerRegion()
    {
        int[] depths = [10, 20, 40];
        var unions = depths.Select(static n => CarriedMetrics(SlotDag(n)).Unions).ToArray();
        var text = $"slot dag N {string.Join(", ", depths)}: meets formed {string.Join(", ", unions)}";
        output.WriteLine(text);
        Assert.True(MirBorrowsTest.Grows(unions, 4.5), text);

        static string SlotDag(int depth)
        {
            static string Slots(string indent, int i, string left, string right)
                => string.Concat(new[] { $"x{i}", $"t{i}" }.Select(x => $"{indent}let {x}: Option<s{{{left}}}/i32> = .None\n")) +
                    string.Concat(new[] { $"y{i}", $"v{i}" }.Select(x => $"{indent}let {x}: Option<s{{{right}}}/i32> = .None\n")) +
                    $"{indent}let a{i}: (Option<D{{origin m{i}}}>, Option<s{{m{i}}}/i32>, Option<s{{m{i}}}/i32>) = (.None, x{i}@move, y{i}@move)\n" +
                    $"{indent}let b{i}: (Option<D{{origin n{i}}}>, Option<s{{n{i}}}/i32>, Option<s{{n{i}}}/i32>) = (.None, v{i}@move, t{i}@move)\n";
            var source = new StringBuilder("struct D {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n")
                .Append("func f<s/T>(p: ref/i32, w: s{p}/T)\n    s is owner or ref\n").Append(Slots("    ", 0, "p", "p"));
            var indent = "    ";
            for (var i = 1; i <= depth; i++)
            {
                source.Append($"{indent}let c{i} = func [] ()\n");
                indent += "    ";
                source.Append(Slots(indent, i, $"m{i - 1}", $"n{i - 1}"));
            }

            source.Append($"{indent}let c{depth + 1} = func [] ()\n{indent}    let e: Option<s{{m{depth}}}/ref{{p}}/i32> = .None\n");
            return Called(source, indent + "    ", depth + 1);
        }
    }

    // SPEC 15.8.2 ("one supplied at a meet that meet"; PLAN G3045): b, supplied at r0, asked of the input that names r<n>, over n steps, each by `width`
    // regions with a parameter of their own beside each. The ways to r0 are width^n; the walk asked for b (SuppliedEnds) reads each region once, so the
    // steps grow linearly in n. b outlives the first step's parameters alone, so the walk goes back to them and b is not asked: each program is valid.
    // Wider steps grow as width^n without a supply too (Choices; PLAN G2194), so they show nothing here.
    [Theory]
    [InlineData(1)]
    public void ASupplyIsAskedOncePerRegionOnEveryWay(int width)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n => Measured(SuppliedSteps(width, n))).ToArray();
        output.WriteLine($"supplied steps, width {width}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 2.5, static x => x.CandidateSteps, static x => x.Requests);
    }

    // SPEC 15.6.5 (Binding.LedBelow; PLAN G3429): a region of an outer body that is still being bound is ordered by the bounds recorded there. `writes`: n Closures over one captured `var`
    // with n writes, of which b outlives the last alone, so each Closure asks each write, once: four times the work at a doubling, as the two grow together. `chain`: n locals, each of the
    // one before, all captured by one Closure whose input leads to each: the longest is compared with every other, over the locals between them, each read once.
    [Theory]
    [InlineData("writes")]
    [InlineData("chain")]
    public void AnOpenOuterRegionIsOrderedByEachBoundOnce(string form)
    {
        int[] sizes = [8, 16, 32, 64];
        var rows = sizes.Select(n => Measured(OpenOuterRegions(form, n))).ToArray();
        output.WriteLine($"open outer regions, {form}, n {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        AssertGrowsIn(rows, 4.2, static x => x.CandidateSteps, static x => x.Requests);
    }

    // SPEC 15.3.4, 7.5: a clause names the last of n inputs, whose layers name the ones before: two each (valid), or the one before beside `a`, where the first names no Origin. A written Origin is
    // bound once for its node, so the declared Origins read do not grow with n; where it failed, the Type of each input asks the ones before it again, so they grow quadratically. A chain that is read
    // again at each input would double them.
    [Theory]
    [InlineData("v#", "a", null, 1)]
    [InlineData("a", "nosuch", "MissingOriginBinding_Kd", 4.2)]
    public void TheLayersThatAClauseReachesAreBoundOnce(string second, string first, string? record, double factor)
    {
        int[] sizes = [4, 8, 16];
        var work = sizes.Select(n =>
        {
            var inputs = string.Concat(Enumerable.Range(2, n).Select(i => $", v{i}: ref{{v{i - 1} and {second.Replace("#", $"{i - 2}")}}}/i32"));
            var c = CompilationTestHelper.ParseSuccess($"func h<F is Callable<(ref{{v{n + 1}}}/i32) -> U>, U>(f: F, a: ref/i32, v0: ref/i32, v1: ref{{{first}}}/i32{inputs}) -> U\n    return $abort(\"x\")\n");
            _ = c.Bind();
            Assert.Equal(record is null ? [] : [record], c.Binding.Issues.Select(static x => x.Code.ToString()));
            return c.Binding.OriginRowWork;
        }).ToArray();
        output.WriteLine(string.Join(' ', work));
        Assert.True(work[0] > 0 && MirBorrowsTest.Grows(work, factor), string.Join(' ', work));
    }

    // A chain of n calls through locals, `var l_i = z_i`, `var t_i = g(.Some(t_(i-1)), l_i)`, from the parameter p. By form: `let`, each t_i a
    // `let` local; `one`, the arguments' one Semantics case; `two`, two arguments per call; `held`, each t_i also held at a fixed Origin w_i;
    // and invalid, `unheld`, `held` without the last `p outlives w_n`, and `short`, from a borrow of a local and t_n held at a fixed Origin w1.
    internal static string CallChain(string form, int n)
    {
        var (held, local) = (form is "held" or "unheld", form == "short");
        var (cases, move) = form == "one" ? ("ref", string.Empty) : ("owner or ref", "@move");
        string[] arguments = form == "two" ? ["l", "k"] : ["l"];
        string Each(Func<string, string> one, string separator = ", ") => string.Join(separator, arguments.Select(one));
        var source = new StringBuilder($"func g<{Each(static a => $"s{a}/T{a}")}> {{origin q}} (x: Option<ref{{q}}/i32>, {Each(static a => $"{a}: s{a}{{q}}/T{a}")}) -> ref{{q}}/i32\n");
        source.Append(Each(a => $"    s{a} is {cases}\n", string.Empty)).Append("    return $abort(\"no\")\nfunc f<s/T>");
        source.Append(held ? $" {{{string.Join(", ", Enumerable.Range(1, n).Select(static i => $"origin ml{i}"))}}} " : string.Empty).Append("(p: ref/i32");
        for (var i = 1; i <= n; i++)
        {
            source.Append($", {Each(x => $"z{x}{i}: s{(held ? $"{{m{x}{i}}}" : string.Empty)}/i32")}").Append(held || (local && i == 1) ? $", w{i}: ref/i32" : string.Empty);
        }

        source.Append($") -> i32\n    s is {cases}\n");
        for (var i = 1; held && i <= n; i++)
        {
            source.Append(form == "held" || i < n ? $"    p outlives w{i}\n" : string.Empty);
            source.Append(string.Concat(Enumerable.Range(1, i).Select(j => $"    ml{j} outlives w{i}\n")));
        }

        source.Append(local ? "    let here = 1\n    var t0 = here@ref\n" : "    var t0 = p\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(Each(a => $"    var {a}{i}: s/i32 = z{a}{i}{move}\n", string.Empty));
            source.Append($"    {(form == "let" ? "let" : "var")} t{i} = g<{Each(static _ => "s/i32")}>(.Some(t{i - 1}), {Each(a => $"{a}{i}{move}")})\n");
            source.Append(held ? $"    let h{i}: ref{{w{i}}}/i32 = t{i}\n" : string.Empty);
        }

        return source.Append(local ? $"    let h: ref{{w1}}/i32 = t{n}\n" : string.Empty).Append("    return 0\npublic func main() => ()\n").ToString();
    }

    // P Fixed Origins a{i}, equal by the premises z{i} (SPEC 15.3.3), each with an in- and an out-edge: all joined through one covariant
    // chain of K copies (each q{i} into t0, t{K} into each o{i}.*), or, at K = 0, each through a copy of its own; before them, a local's
    // borrow stored through p's reborrowed referent (a Refuted relation, rule W's query).
    private static string FixedNodes(int fixedCount, int chain)
    {
        var text = new StringBuilder("func shape {").AppendJoin(", ", Enumerable.Range(0, fixedCount).Select(static i => $"origin a{i}")).Append("} (p: uniq/ref{a0}/i32");
        for (var i = 0; i < fixedCount; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $", q{i}: ref{{a{i}}}/i32, o{i}: uniq/ref{{a{i}}}/i32");
            text.Append(CultureInfo.InvariantCulture, $", z{i}: ref{{a{(i + 1) % fixedCount}}}/ref{{a{i}}}/i32");
        }

        text.Append(")\n    var x = 0\n    var r = p@move\n    r@follow = x@ref\n");
        for (var i = 0; i < fixedCount; i++)
        {
            if (chain == 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"    var s{i} = q{i}\n    o{i}@follow = s{i}\n");
            }
            else
            {
                text.Append(CultureInfo.InvariantCulture, $"    {(i == 0 ? "var " : string.Empty)}t0 = q{i}\n");
            }
        }

        for (var k = 0; k < chain; k++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    var t{k + 1} = t{k}\n");
        }

        for (var i = 0; chain > 0 && i < fixedCount; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    o{i}@follow = t{chain}\n");
        }

        return text.ToString();
    }

    private static long DeclarationChainWork(int binders)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n");
        source.Append("contract K\n    func f<").AppendJoin(", ", Enumerable.Range(1, binders).Select(static i => $"s{i}/T{i}")).Append("> {origin a, origin b, origin x} (pa: ref{a}/i32, pb: ref{b}/i32, ");
        source.AppendJoin(string.Empty, Enumerable.Range(1, binders).Select(static i => $"p{i}: ref{{b}}/T{i}, ")).Append("mk: () -> Option<(C{x}, ");
        source.AppendJoin(", ", Enumerable.Range(1, binders).Select(static i => $"ref{{x}}/s{i}{{b}}/T{i}")).Append(", ref{a}/ref{x}/i32)>) -> Option<C{x}>\n");
        source.AppendJoin(string.Empty, Enumerable.Range(1, binders).Select(static i => $"        s{i} is owner or ref\n        T{i} is Copy\n"));
        source.Append("        x outlives zz\npublic func main() => ()\n");
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("chains.kimi", source.ToString()));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        var codes = c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString()));
        Assert.Equal(["MissingOriginBinding_Kd", .. Enumerable.Repeat("UnprovenOriginRelation_Kd", binders + 1)], codes.Order());
        Assert.NotEqual(0, metrics.ChainWork);

        // Each at its place: the last edge's own relation and one for each binder's omitted Origin, related to the binder, at the one Type.
        var text = source.ToString();
        var edge = text.IndexOf("ref{a}/ref{x}/i32", StringComparison.Ordinal);
        Assert.Equal(
            [("UnprovenOriginRelation_Kd", edge, -1), .. Enumerable.Range(1, binders).Select(i => ("UnprovenOriginRelation_Kd", edge, text.IndexOf($"s{i}/T{i}", StringComparison.Ordinal))), ("MissingOriginBinding_Kd", text.IndexOf("zz", StringComparison.Ordinal), -1)],
            DiagnosticCorpus.Check(text).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start, x.Related is [var related] ? related.Span!.Value.Start : -1)));
        return metrics.ChainWork;
    }

    // AMeetsInferredOperandsAreReadOncePerClass' programs.
    private static string InferredOperands(string form, int n)
    {
        var regions = Enumerable.Range(1, n).ToArray();
        if (form == "spread")
        {
            return $"func f(q: ref/i32, a: ref/i32, p1: ref/i32, p2: ref/i32, {string.Join(", ", regions.Select(static i => $"b{i}: ref/i32"))}) -> ref{{q}}/i32\n" +
                "    p1 outlives q\n    p2 outlives q\n    a outlives p1\n    var r1 = p1\n    var r2 = p2\n" +
                string.Concat(regions.Select(static i => $"    var s{i} = r1\n    s{i} = r2\n    s{i} = b{i}\n")) +
                "    let d = func [r1, r2] (w: ref{r1 and r2}/i32) -> ref{q}/i32 => w\n    return d(a)\npublic func main() => ()\n";
        }

        if (form == "tw")
        {
            return "func f(p: ref/i32, q: ref/i32, n: ref/i32, g: ref/i32) -> i32\n    p outlives g\n    q outlives g\n    n outlives g\n    var a0 = p\n    var b0 = q\n" +
                string.Concat(regions.Select(static k => $"    var a{k} = a{k - 1}\n    a{k} = b{k - 1}\n    var b{k} = b{k - 1}\n    b{k} = a{k - 1}\n")) +
                $"    let u: ref{{a{n} and g}}/i32 = n\n    return 0\npublic func main() => ()\n";
        }

        var (chain, meet) = (form == "chain", string.Join(" and ", regions.Select(static i => $"r{i}")));
        var ends = form == "ends" ? string.Concat(regions.Select(static i => $", g{i}: ref/i32")) : string.Empty;
        return $"func f(q: ref/i32, a: ref/i32, {string.Join(", ", regions.Select(static i => $"p{i}: ref/i32"))}{ends}) -> ref{{q}}/i32\n" +
            string.Concat(regions.Select(i => $"    p{i} outlives q\n" + (form == "ends" ? $"    p{i} outlives g{i}\n" : string.Empty))) + "    a outlives p1\n" +
            string.Concat(regions.Select(i => $"    var r{i} = {(chain && i > 1 ? $"r{i - 1}" : $"p{i}")}\n")) +
            (form == "ends" ? string.Concat(regions.Select(static i => $"    let e{i}: ref{{g{i}}}/i32 = r{i}\n")) : string.Empty) +
            $"    let d = func [{(chain ? $"r{n}" : string.Join(", ", regions.Select(static i => $"r{i}")))}] (w: ref{{{(chain ? $"r{n} and q" : meet)}}}/i32) -> ref{{q}}/i32 => w\n" +
            "    return d(a)\npublic func main() => ()\n";
    }

    // The chain of AGenericCallChainsRegionsCostWhatAnOriginParameterChainsCost: `let k{i} = call(k{i - 1}{argument}, .None)`, i = 1 to n.
    private static string Chain(int n, string call, string argument)
        => "func j1 {origin q} (x: ref{q}/i32, y: Option<ref{q}/i32>) -> ref{q}/i32 => x\nfunc pickw<T>(x: T, y: T, z: Option<T>) -> T => y@move\n" +
            "func f(p: ref/i32, n: ref/i32, m: ref/i32) -> ref{m}/i32\n    p outlives m\n    n outlives m\n    let k0 = p\n" +
            string.Concat(Enumerable.Range(1, n).Select(i => $"    let k{i} = {call}(k{i - 1}{argument}, .None)\n")) +
            $"    let g = func [k{n}] () -> ref{{m}}/i32 => k{n}\n    return g()\npublic func main() => ()\n";

    // A5's Origin work over a program's bodies, each body's Judge summed (MirOriginsTest.AShorterMeetsOperandEdgesFormOncePerClass).
    private static long OriginWork(string source) => OriginWork(MirBuildTest.Compile(source));

    private static long OriginWork(Compilation c)
    {
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        var total = 0L;
        foreach (var body in c.BuildMir().Bodies.ToArray())
        {
            origins.Judge(body, MirCases.Count(body));
            total += origins.Work;
        }

        return total;
    }

    // The reviewer's diamond (`rev5\dc2\gen_diamond.py`): dr returns x{n} through a Closure's call (retention), df relates it to q (A5).
    private static string DiamondChain(string form, int n)
    {
        var source = new StringBuilder(form == "dr" ? "func see(p: ref/i32) => ()\nfunc t(k: bool, p: ref/i32, q: ref/i32)\n" : "func t(k: bool, p: ref/i32, q: ref/i32) -> i32\n");
        source.Append("    var x0 = p\n    var y0 = q\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append($"    var x{i} = x{i - 1}\n    if k\n        x{i} = y{i - 1}\n    var y{i} = y{i - 1}\n    if k\n        y{i} = x{i - 1}\n");
        }

        return source.Append(form == "dr"
            ? $"    let c = func [x{n}] () -> ref{{x{n}}}/i32 => x{n}\n    let v = c()\n    see(v)\n"
            : $"    let c = func [x{n}] () -> ref{{q}}/i32 => x{n}\n    return 0\n").Append("public func main() => ()\n").ToString();
    }

    // AChainOfConditionalDiamondsIsWalkedLinearly's program at `n` levels.
    // AnUpperChainsBindersAreFilledOncePerRegion's chain of n mixed regions (rs-6a/impl-c3-1/upc/gen.py).
    private static string UpperChain(int n)
    {
        var source = new StringBuilder("struct E {origin s}\n    public let v: ref{s}/i32\n    public let call: (ref{s}/i32) -> i32\n" +
            "    public init(v: ref{s}/i32, call: (ref{s}/i32) -> i32)\n        self.v = v\n        self.call = call@move\n" +
            "func f<s/T>(p: ref/i32, g0: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    g0 outlives p\n    p outlives w\n");
        for (var i = 0; i < n; i++)
        {
            source.Append($"    var va{i}: Option<E{{origin a{i}}}> = .None\n");
        }

        for (var i = 0; i < n; i++)
        {
            source.Append($"    let p{i}: Option<ref{{p}}/ref{{a{i}}}/i32> = .None\n");
            source.Append($"    let up{i}: Option<s{{a{i}}}/ref{{{(i + 1 < n ? $"a{i + 1}" : "g0")}}}/i32> = .None\n");
        }

        return source.Append("    let g = func [va0@move] (zz: ref{a0}/i32) -> ref{w}/i32 => zz\n    return 0\npublic func main() => ()\n").ToString();
    }

    // The chain of n diamonds, g stating `clauses` after its Semantics bound.
    private static string ConditionalDiamonds(int n, string clauses)
    {
        var source = new StringBuilder("public func main() => ()\nfunc mk<s2/U>(y: ref/i32) -> s2{y}/U\n    s2 is owner or ref\n    return $abort(\"no\")\n");
        source.Append("func g<s/T>(w: ref/i32, p: ref{static}/i32) -> i32\n    s is owner or ref\n").Append(clauses).Append("    var r0 = p\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var m{i} = r{i - 1}\n    var n{i} = r{i - 1}\n    var r{i} = p\n    let c{i} = func [r{i}] (y: s{{r{i}}}/T) -> i32 => 0\n");
            source.Append(CultureInfo.InvariantCulture, $"    let e{i} = c{i}(mk<s/T>(m{i}))\n    r{i} = n{i}\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let d = func [r{n}] () -> ref{{w}}/i32 => r{n}\n    return 0\n").ToString();
    }

    // CallsWithAValueByCaseGrowLinearly's program with `n` calls of `callee` (its result at `result`, with `clause`).
    private static string CaseOpenedCalls(int n, string callee, string result, string clause)
    {
        var source = CaseOpenedHead(n, callee, result, clause);
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let t{i} = {callee}<s/T>(x{i}@move, p)\n    let w{i}: ref{{o}}/i32 = t{i}\n");
        }

        return source.Append("    return 0\n").ToString();
    }

    // ACallChainWithAValueByCaseGrowsAtMostQuadratically's program with `n` calls of `callee`.
    private static string CaseOpenedChain(int n, string callee, string result, string clause)
    {
        var source = CaseOpenedHead(n, callee, result, clause);
        for (var i = 1; i <= n; i++)
        {
            var previous = i == 1 ? "p" : $"t{i - 1}";
            source.Append(CultureInfo.InvariantCulture, $"    let t{i} = {callee}<s/T>(x{i}@move, {previous})\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let w: ref{{o}}/i32 = t{n}\n    return 0\n").ToString();
    }

    // ACallsOwnRelationChainIsAskedPerCase's chain: jc's n relations between its own regions, each a_i at its own slot.
    private static string OwnRegionChain(int n)
    {
        var source = new StringBuilder("public func main() => ()\nfunc jc<s2/U> {").AppendJoin(string.Empty, Enumerable.Range(1, n).Select(static k => $"origin a{k}, "))
            .Append("origin q} (wp: ref/i32, ").AppendJoin(", ", Enumerable.Range(1, n).Select(static k => $"w{k}: s2{{a{k}}}/U"))
            .Append(") -> ref{q}/i32\n    s2 is owner or ref\n    wp outlives q\n");
        source.AppendJoin(string.Empty, Enumerable.Range(1, n).Select(i => i < n ? $"    a{i} outlives a{i + 1}\n" : $"    a{i} outlives q\n"));
        source.Append("    return $abort(\"no\")\nfunc f<s/T> {").AppendJoin(", ", Enumerable.Range(1, n).Select(static k => $"origin m{k}"))
            .Append("} (wp: ref/i32, ").AppendJoin(", ", Enumerable.Range(1, n).Select(static k => $"w{k}: s{{m{k}}}/T"));
        source.Append(") -> i32\n    s is owner or ref\n    let t = jc<s/T>(wp, ").AppendJoin(", ", Enumerable.Range(1, n).Select(static i => $"w{i}@move"));
        return source.Append(")\n    return 0\n").ToString();
    }

    // ACallsOwnRelationsAreAskedPerCaseOverItsDefinitionsCases' program (the review's scb-n): jb's b relations `a_i outlives q`, a_i at
    // binder s_i's slot, called from a definition of b binders, each of the kinds `admitted`.
    private static string OwnRegionBinders(int b, string admitted)
    {
        var range = Enumerable.Range(1, b).ToArray();
        var source = new StringBuilder("public func main() => ()\nfunc jb<").AppendJoin(", ", range.Select(static i => $"s{i}/U{i}"))
            .Append("> {").AppendJoin(string.Empty, range.Select(static k => $"origin a{k}, ")).Append("origin q} (wp: ref/i32, ").AppendJoin(", ", range.Select(static k => $"w{k}: s{k}{{a{k}}}/U{k}")).Append(") -> ref{q}/i32\n")
            .AppendJoin(string.Empty, range.Select(i => $"    s{i} is {admitted}\n")).Append("    wp outlives q\n")
            .AppendJoin(string.Empty, range.Select(static i => $"    a{i} outlives q\n"))
            .Append("    return $abort(\"no\")\nfunc f<").AppendJoin(", ", range.Select(static i => $"s{i}/T{i}"))
            .Append("> {").AppendJoin(", ", range.Select(static k => $"origin m{k}")).Append("} (wp: ref/i32, ").AppendJoin(", ", range.Select(static k => $"w{k}: s{k}{{m{k}}}/T{k}")).Append(") -> i32\n")
            .AppendJoin(string.Empty, range.Select(i => $"    s{i} is {admitted}\n"))
            .Append("    let t = jb<").AppendJoin(", ", range.Select(static i => $"s{i}/T{i}")).Append(">(wp, ").AppendJoin(", ", range.Select(static i => $"w{i}@move"));
        return source.Append(")\n    return 0\n").ToString();
    }

    // ACallHasNoCaseOfABinderItDoesNotName's program: n calls of `gc` with p and `second` in a definition of `binders` binders, none of them in a Type of the call.
    private static string CallsBesideBinders(int binders, int n, string second)
    {
        var range = Enumerable.Range(1, binders).ToArray();
        var source = new StringBuilder("public func main() => ()\nfunc gc {origin q} (a: ref/i32, b: ref/i32) -> ref{q}/i32\n    a outlives q\n    b outlives q\n    return a\nfunc f")
            .Append(binders == 0 ? string.Empty : $"<{string.Join(", ", range.Select(static i => $"s{i}/T{i}"))}>").Append("(p: ref/i32, r: ref/i32").AppendJoin(string.Empty, range.Select(static i => $", w{i}: s{i}/T{i}")).Append(") -> i32\n")
            .AppendJoin(string.Empty, range.Select(static i => $"    s{i} is owner or ref\n"));
        return source.AppendJoin(string.Empty, Enumerable.Range(1, n).Select(i => $"    let t{i} = gc(p, {second})\n")).Append("    return 0\n").ToString();
    }

    // AnInvariantRegionOverAChainOfRelationsReadsEachOnce's program: x0 is at wx, whose argument e has a region without a candidate, and below h's input; a_n alone has an argument.
    private static string InvariantOverChain(int n)
    {
        string A(int i) => i < n ? $"a{i}" : "w";
        var source = new StringBuilder("public func main() => ()\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc deep {origin x0")
            .AppendJoin(string.Empty, Enumerable.Range(1, n - 1).Select(static i => $", origin a{i}")).Append("} (wx: Option<ref{x0}/i32>, h: (ref{x0}/i32) -> i32, w: ref/i32) -> (")
            .AppendJoin(", ", Enumerable.Range(1, n).Select(i => $"Option<ref{{{A(i)}}}/i32>")).Append(CultureInfo.InvariantCulture, $")\n    {A(1)} outlives x0\n")
            .AppendJoin(string.Empty, Enumerable.Range(1, n - 1).Select(i => $"    {A(i + 1)} outlives a{i}\n"));
        return source.Append("    return $abort(\"no\")\nfunc f(w: ref/i32, c: ref/i32, h: (ref{c}/i32) -> i32) -> i32\n    w outlives c\n    let b: Option<D{origin q}> = .None\n    let e: Option<ref{q}/i32> = .None\n    let t = deep(e, h@move, w)\n    return 0\n").ToString();
    }

    // ACallThatWaitsForItsBodysEndIsSolvedThereOnce's program.
    private static string WaitedCalls(int n, bool chained)
    {
        var source = new StringBuilder("public func main() => ()\nstruct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init() => self.call = .None\n")
            .Append("func low {origin b} (v: ref/i32, u: ref/i32) -> C{b}\n    b outlives v\n    b outlives u\n    return C.init()\n")
            .Append("func next {origin b} (e: C, u: ref/i32) -> C{b}\n    b outlives e.s\n    b outlives u\n    return C.init()\nfunc f(p: ref/i32) -> i32\n    var n0 = p\n    let r0 = low(n0, p)\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let r{i} = {(chained ? $"next(r{i - 1}@move, p)" : "low(n0, p)")}\n");
        }

        return source.Append("    return 0\n").ToString();
    }

    // ACallChainBoundInOneCaseAloneGrowsLinearly's program: n calls of `pc`, each given the one before (x first).
    private static string CaseLimitChain(int n)
    {
        var source = new StringBuilder("public func main() => ()\nfunc pc<s2/U> {origin q} (a: s2{q}/U) -> s2{q}/U\n    s2 is owner or ref\n    return $abort(\"no\")\n")
            .Append("func k<s/T> {origin o} (x: s{o}/T) -> i32\n    s is owner or ref\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let t{i} = pc<s/T>({(i == 1 ? "x" : $"t{i - 1}")}@move)\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let w: s{{o}}/T = t{n}@move\n    return 0\n").ToString();
    }

    // The case-opened programs' callee and the head of `k`, whose `x_i` are `o` only where s is ref.
    private static StringBuilder CaseOpenedHead(int n, string callee, string result, string clause)
    {
        var source = new StringBuilder("public func main() => ()\n")
            .Append(CultureInfo.InvariantCulture, $"func {callee}<s2/U> {{origin q{(result == "r" ? ", origin r" : string.Empty)}}} (a: s2{{q}}/U, b: ref{{q}}/i32) -> ref{{{result}}}/i32\n    s2 is owner or ref\n{clause}    return $abort(\"no\")\n");
        return source.Append("func k<s/T> {origin o} (p: ref{static}/i32").AppendJoin(string.Empty, Enumerable.Range(1, n).Select(static i => $", x{i}: s{{o}}/T")).Append(") -> i32\n    s is owner or ref\n");
    }

    // AJ2ChainOfClauseReaderCallsGrowsAtMostQuadratically's program with `n` calls.
    private static string ClauseReaderChain(int n)
    {
        var source = new StringBuilder("public func main() => ()\nfunc f7 {origin q} (x: Option<ref{q}/i32>, y: ref{q}/i32, z: ref/i32) -> ref{z}/i32\n    q outlives z\n    $abort(\"no\")\n");
        source.Append("func k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    p outlives d\n    w outlives d\n");
        for (var i = 1; i <= n; i++)
        {
            var previous = i == 1 ? "p" : $"t{i - 1}";
            source.Append(CultureInfo.InvariantCulture, $"    let t{i} = f7(.Some(w), {previous}, d)\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let u: ref{{d}}/i32 = t{n}\n    return 0\n").ToString();
    }

    // AChainOfOpenedVariablesInOneCallSettlesInItsLength's program with `m` waited variables.
    private static string OpenedChainCall(int m)
    {
        var source = new StringBuilder("public func main() => ()\nfunc chain(");
        source.AppendJoin(", ", Enumerable.Range(1, m).Select(static k => $"x{k}: Option<ref{{y{k}}}/i32>, y{k}: ref/i32")).Append(") -> i32\n");
        for (var j = 1; j < m; j++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    y{j} outlives y{j + 1}\n");
        }

        source.Append("    return 0\nfunc k(p: ref/i32").AppendJoin(string.Empty, Enumerable.Range(1, m).Select(static j => $", w{j}: ref/i32")).Append(") -> i32\n");
        return source.Append("    return chain(").AppendJoin(", ", Enumerable.Range(1, m).Select(static j => $".Some(w{j}), p")).Append(")\n").ToString();
    }

    // The same with a shorter meet at each link but the last; every argument names p.
    private static string OpenedMeetCall(int m)
    {
        var source = new StringBuilder("public func main() => ()\nfunc chain(");
        source.AppendJoin(", ", Enumerable.Range(1, m).Select(static k => $"x{k}: Option<ref{{y{k}}}/i32>, y{k}: ref/i32")).Append(") -> i32\n")
            .AppendJoin(string.Empty, Enumerable.Range(1, m - 2).Select(static j => $"    y{j} outlives (y{j + 1} and y{j + 2})\n"));
        return source.Append(CultureInfo.InvariantCulture, $"    y{m - 1} outlives y{m}\n    return 0\nfunc k(p: ref/i32) -> i32\n    return chain(").AppendJoin(", ", Enumerable.Repeat(".Some(p), p", m)).Append(")\n").ToString();
    }

    // ALowerFloorThatIsNotExactComparesEachCaseOnce's program at u binders.
    private static string EveryFloor(int u)
    {
        var binders = Enumerable.Range(0, u);
        return new StringBuilder("public func main() => ()\nstruct C {origin r}\n    public let keep: (ref{r}/i32) -> i32\n")
            .Append("    public init(keep: (ref{r}/i32) -> i32) => self.keep = keep@move\nfunc f<").AppendJoin(", ", binders.Select(static i => $"s{i}/T{i}"))
            .Append("> {origin e} (t0: ref/i32, h1: C{e}").AppendJoin(string.Empty, binders.Select(static i => $", q{i}: ref/i32, g{i}: Option<s{i}{{q{i}}}/i32>")).Append(", h2: C{e}) -> i32\n")
            .AppendJoin(string.Empty, binders.Select(static i => $"    s{i} is owner or ref\n")).Append("    e outlives t0\n")
            .AppendJoin(string.Empty, binders.Select(static i => $"    q{i} outlives e\n"))
            .Append("    var x1: (C{origin x}").AppendJoin(string.Empty, binders.Select(static i => $", Option<s{i}{{x}}/i32>")).Append(") = (h1@move")
            .AppendJoin(string.Empty, binders.Select(static i => $", g{i}@move")).Append(")\n")
            .Append("    let d = func [x1@move] (z: ref{x}/i32) -> ref{t0}/i32 => z\n    return 0\n").ToString();
    }

    // ALowerBoundRowsCasesGrowWithItsBinders' program: x's lower bounds h1.r (e) and p_j in every case, each p_j equal to e by a
    // clause, and b_i where s_i is ref, which only `b_i outlives e` bounds in every case and o_i's borrow-case premise makes e there.
    // ALowerFloorSolvesTheCasesAboveEachBorrowPattern's forms: x1 is a `var`, e `static`, each T_i Owned, and need reads x1; partner
    // adds `var wz`, whose upper bound is x.
    private static string PerCaseLowerBounds(int u, int n, string form)
    {
        var (binders, bounds, read) = (Enumerable.Range(0, u), Enumerable.Range(0, n), form != "let");
        var e = u > 0 ? "e" : "h1.r";
        var source = new StringBuilder("public func main() => ()\nstruct C {origin r}\n    public let keep: (ref{r}/i32) -> i32\n")
            .Append("    public init(keep: (ref{r}/i32) -> i32) => self.keep = keep@move\n").Append(read ? "func need<V is Owned>(v: V) -> () => ()\n" : string.Empty).Append("func f");
        if (u > 0)
        {
            source.Append('<').AppendJoin(", ", binders.Select(static i => $"s{i}/T{i}")).Append('>');
        }

        source.Append(u > 0 ? " {origin e} (h1: C{e}" : "(h1: C")
            .AppendJoin(string.Empty, binders.Select(static x => $", b{x}: ref/i32, w{x}: (s{x}{{b{x}}}/T{x}) -> i32, o{x}: ref{{b{x}}}/Option<s{x}{{e}}/T{x}>"))
            .AppendJoin(string.Empty, bounds.Select(static j => $", p{j}: ref/i32, k{j}: (ref{{p{j}}}/i32) -> i32")).Append(form == "partner" ? ", z: ref/i32" : string.Empty).Append(") -> i32\n")
            .AppendJoin(string.Empty, binders.Select(i => $"    s{i} is owner or ref\n" + (read ? $"    T{i} is Owned\n" : string.Empty))).Append(read ? $"    {e} outlives static\n" : string.Empty)
            .AppendJoin(string.Empty, binders.Select(static i => $"    b{i} outlives e\n"))
            .AppendJoin(string.Empty, bounds.Select(j => $"    p{j} outlives {e}\n    {e} outlives p{j}\n"))
            .Append(read ? "    var x1: (C{origin x}" : "    let x1: (C{origin x}").AppendJoin(string.Empty, binders.Select(static i => $", (s{i}{{x}}/T{i}) -> i32"))
            .AppendJoin(string.Empty, bounds.Select(static _ => ", (ref{x}/i32) -> i32")).Append(") = (h1@move")
            .AppendJoin(string.Empty, binders.Select(static i => $", w{i}@move")).AppendJoin(string.Empty, bounds.Select(static j => $", k{j}@move"))
            .Append(")\n").Append(form == "partner" ? "    var wz: ref/i32 = z\n    let az: Option<ref{wz}/ref{x}/i32> = .None\n" : string.Empty)
            .Append(read ? "    need(x1@move)\n" : string.Empty).Append("    return 0\n");
        return source.ToString();
    }

    private static string LowerChain(int n)
    {
        var source = new StringBuilder("public func main() => ()\nstruct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n");
        source.Append("    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n");
        source.Append("func f<s/T>(p: ref{static}/i32, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    q outlives static\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var h{i}: Option<C{{origin x{i}}}> = .None\n");
        }

        source.Append("    let k1: Option<s{q}/ref{x1}/i32> = .None\n");
        for (var i = 2; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let k{i}: Option<ref{{x{i - 1}}}/ref{{x{i}}}/i32> = .None\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let z: ref{{x{n}}}/i32 = p\n    let d = func [z] () -> ref{{t}}/i32 => z\n    return 0\n").ToString();
    }

    // AnOwnedJudgmentReadsEachBorrowPatternOnce's program: b `owner or ref` binders (and one `ref`-only binder), four `var` regions of
    // `static` parameters, and `need` over a Tuple of them.
    private static string OwnedPatterns(int b, bool refOnly)
    {
        var binders = Enumerable.Range(0, b).Select(static i => (Name: $"s{i}", Type: $"T{i}", Admits: "owner or ref"))
            .Concat(refOnly ? [("r", "R", "ref")] : []).ToArray();
        var source = new StringBuilder("public func main() => ()\nfunc need<U is Owned>(u: U) -> () => ()\nfunc f");
        if (binders.Length > 0)
        {
            source.Append('<').AppendJoin(", ", binders.Select(static x => $"{x.Name}/{x.Type}")).Append('>');
        }

        source.Append("(p0: ref{static}/i32, p1: ref{static}/i32, p2: ref{static}/i32, p3: ref{static}/i32")
            .AppendJoin(string.Empty, binders.Select(static x => $", x{x.Name}: {x.Name}/{x.Type}")).Append(") -> i32\n")
            .AppendJoin(string.Empty, binders.Select(static x => $"    {x.Name} is {x.Admits}\n"))
            .Append("    var a0 = p0\n    var a1 = p1\n    var a2 = p2\n    var a3 = p3\n")
            .Append("    need((a0, a1, a2, a3))\n    return 0\n");
        return source.ToString();
    }

    // ACarriedSetIsWalkedOncePerCase's program: v `owner or ref` binders, the first one's layer over the last region (`ref/i32` at v = 0).
    private static string CarriedCases(string shape, int n, int v)
    {
        var (binders, nested) = (Enumerable.Range(0, v), shape == "nested" ? n : 0);
        var (layer, region) = (v == 0 ? "ref" : "s0", nested > 0 ? "a0" : $"a{n}");
        var source = new StringBuilder("public func main() => ()\nstruct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f")
            .Append(v > 0 ? $"<{string.Join(", ", binders.Select(static i => $"s{i}/T{i}"))}>" : string.Empty)
            .Append("(p: ref/i32) -> i32\n").AppendJoin(string.Empty, binders.Select(static i => $"    s{i} is owner or ref\n")).Append("    var a0 = p\n")
            .AppendJoin(string.Empty, Enumerable.Range(1, nested > 0 ? 0 : n).Select(i => shape == "chain" ? $"    var a{i} = a{i - 1}\n"
                : $"    var a{i}: ref/i32 = p\n    var h{i}: Option<C{{origin x{i}}}> = .None\n    let z{i}: ref{{x{i}}}/i32 = a{i}\n    a{i} = z{i}\n" + (i > 1 ? $"    a{i} = z{i - 1}\n" : string.Empty)))
            .Append($"    var b: Option<{layer}{{{region}}}/i32> = .None\n");
        var indent = "    ";
        for (var i = 0; i < nested; i++, indent += "    ")
        {
            source.Append($"{indent}let d{i} = func [b@move] () -> i32\n");
        }

        source.Append($"{indent}let d = func [b@move] (w: Option<{layer}{{{region}}}/i32>) -> Option<{layer}{{p}}/i32> => w@move\n");
        for (var i = 0; i <= nested; i++)
        {
            source.Append($"{indent[(4 * i)..]}return 0\n");
        }

        return source.ToString();
    }

    // The chain of ACarriedRegionChainReadsEachRegionOnce (`var`) and of ALetChainIsReadInTurnToItsEnd (`let`) at `depth`, its locals
    // declared by `binding`.
    private static string CarriedChain(int depth, string binding)
    {
        var source = new StringBuilder($"func see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    {binding} x0 = p\n");
        var indent = "    ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append($"{indent}let c{i} = func [x{i - 1}] ()\n");
            indent += "    ";
            source.Append($"{indent}{binding} x{i} = x{i - 1}\n");
        }

        source.Append($"{indent}let w: ref{{p}}/i32 = x{depth}\n{indent}see(w)\n");
        return Called(source, indent, depth);
    }

    // The dag of ACarriedRegionChainReadsEachRegionOnce (`var`) and of ALetDagIsReadAsItsValuesLinearly (`let`, PLAN G1209's program) at
    // `depth`, its locals declared by `binding`.
    private static string CarriedDag(int depth, string binding)
    {
        var source = new StringBuilder($"func see(p: ref/i32) => ()\nfunc f(p: ref/i32, k: bool)\n    {binding} a0 = p\n    {binding} b0 = p\n");
        var indent = "    ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append($"{indent}let c{i} = func [a{i - 1}, b{i - 1}, k] ()\n");
            indent += "    ";
            source.Append($"{indent}{binding} a{i} = if k => a{i - 1} else => b{i - 1}\n{indent}{binding} b{i} = if k => b{i - 1} else => a{i - 1}\n");
        }

        source.Append($"{indent}let w: ref{{p}}/i32 = a{depth}\n{indent}see(w)\n");
        return Called(source, indent, depth);
    }

    // AHeadersOuterRegionIsReadOnceInEachBody's program at `depth` (the h1v twin, n levels deep).
    private static string CarriedHeader(int depth)
    {
        var source = new StringBuilder("struct Box {origin a}\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n");
        source.Append("public func main() => ()\nfunc f(p: ref{static}/i32) -> i32\n    let r = p\n");
        var indent = "    ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append($"{indent}let c{i} = func [r] () -> i32\n");
            indent += "    ";
        }

        source.Append($"{indent}let h = func [r] (k: Option<ref{{r}}/i32>) -> Box => $abort(\"no\")\n{indent}return 1\n");
        for (var i = depth; i >= 1; i--)
        {
            indent = indent[4..];
            source.Append($"{indent}return c{i}()\n");
        }

        return source.ToString();
    }

    // The Front's vco (chain) and dvo (diamond) rows at `depth`: the innermost body erases a Closure over its `var` to `() -> i32`.
    private static string ErasedCarried(bool diamond, int depth)
    {
        var source = new StringBuilder("public func main() => ()\nfunc f(s: ref{static}/i32) -> i32\n    var a0 = s\n");
        source.Append(diamond ? "    var b0 = s\n" : string.Empty);
        var indent = "    ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"{indent}let c{i} = func [a{i - 1}{(diamond ? $", b{i - 1}" : string.Empty)}] () -> i32\n");
            indent += "    ";
            source.Append(CultureInfo.InvariantCulture, $"{indent}var a{i} = a{i - 1}\n");
            if (diamond)
            {
                source.Append(CultureInfo.InvariantCulture, $"{indent}a{i} = b{i - 1}\n{indent}var b{i} = b{i - 1}\n{indent}b{i} = a{i - 1}\n");
            }
        }

        source.Append(CultureInfo.InvariantCulture, $"{indent}let g: () -> i32 = func [a{depth}] () -> i32 => a{depth}@follow\n{indent}return g()\n");
        for (var i = depth; i > 0; i--)
        {
            indent = indent[..^4];
            source.Append(CultureInfo.InvariantCulture, $"{indent}return c{i}()\n");
        }

        return source.ToString();
    }

    // The calls of the nested Closures c1..c{depth}, innermost first, and the entry point.
    private static string Called(StringBuilder source, string indent, int depth)
    {
        for (var i = depth; i > 0; i--)
        {
            indent = indent[..^4];
            source.Append($"{indent}c{i}()\n");
        }

        return source.Append("public func main() => ()\n").ToString();
    }

    // EnvironmentBorrowsReadByTheirReceiverLinearly's program: c1 ... c{depth} nested, each capturing t1 ... t{n}, the innermost
    // Borrowing each.
    private static string EnvironmentBorrows(int n, int depth)
    {
        var names = string.Join(", ", Enumerable.Range(1, n).Select(static i => $"t{i}"));
        var source = new StringBuilder("func see<T>(x: ref/T) => ()\nfunc f(p: ref/i32) -> i32\n");
        source.Append(string.Concat(Enumerable.Range(1, n).Select(static i => $"    let t{i} = p\n")));
        var indent = "    ";
        for (var level = 1; level <= depth; level++)
        {
            source.Append(CultureInfo.InvariantCulture, $"{indent}let c{level} = func [{names}] () -> i32\n");
            indent += "    ";
        }

        source.Append(string.Concat(Enumerable.Range(1, n).Select(i => $"{indent}see(t{i}@ref)\n"))).Append(CultureInfo.InvariantCulture, $"{indent}return 0\n");
        for (var level = depth; level > 0; level--)
        {
            indent = indent[..^4];
            source.Append(CultureInfo.InvariantCulture, $"{indent}return c{level}()\n");
        }

        return source.Append("public func main() => ()\n").ToString();
    }

    // ACarriedBorrowPastAStoredBorrowIsReadOncePerEnvironment's program: c1 ... c{depth} nested, each capturing x0, a raw Borrow past the
    // stored borrow `r` of the X a pointer addresses, and relating it to `a`, r's Origin.
    private static string CarriedPastStoredBorrow(int depth)
    {
        var source = new StringBuilder("struct Y\n    public let x: i32\n    public init(x: i32) => self.x = x\nstruct X {origin s}\n" +
            "    public let r: ref{s}/Y\n    public init(r: ref{s}/Y) => self.r = r\nfunc see(p: ref/i32) => ()\n" +
            "func f {origin a} (p: raw/X{a})\n    unsafe\n        let x0 = (*p).r.x@ref\n");
        var indent = "        ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"{indent}let c{i} = func [x0] ()\n");
            indent += "    ";
            source.Append(CultureInfo.InvariantCulture, $"{indent}let w{i}: ref{{a}}/i32 = x0\n{indent}see(w{i})\n");
        }

        return Called(source, indent, depth);
    }

    // AWaitingCloseGrowsLinearly's program of `form` at size n: p == y outlives w, q == p.
    private static string Waiting(string form, int n)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" + LocalOriginClauseTest.EqlType +
            "func f(p: ref/i32, y: ref/i32, w: ref/i32, q: ref/i32) -> i32\n    p outlives y\n    y outlives p\n    y outlives w\n    q outlives p\n    p outlives q\n");
        for (var i = 0; i < (form is "chain" or "own" or "ring" ? n : 1); i++)
        {
            source.Append($"    var c{i} = y\n");
        }

        for (var i = 0; i < (form == "own" ? n : 1); i++)
        {
            source.Append($"    let a{i}: Option<C{{c{(form == "chain" ? n - 1 : i)}}}> = .None\n    let b{i}: Option<C{{p}}> = .None\n    let g{i}: (Option<C{{origin x{i}}}>, Option<C{{x{i}}}>) = (a{i}@move, b{i}@move)\n");
        }

        for (var i = 0; i < n; i++)
        {
            source.Append(form switch
            {
                "chain" => i == 0 ? string.Empty : $"    c{i} = c{i - 1}\n",
                "own" => $"    c{i} = y\n    let d{i} = func [g{i}@move] (z: ref{{x{i}}}/i32) -> ref{{w}}/i32 => z\n",
                "ring" => $"    c{i} = c{(i + 1) % n}\n",
                "compared" => $"    let d{i} = func [] (z: uniq/ref{{x0}}/i32) -> i32 => 0\n    let k{i}: (uniq/ref{{q}}/i32) -> i32 = d{i}@move\n",
                "given" => $"    let v{i}: ref/i32\n    if p@follow > {i}\n        v{i} = p\n    else\n        v{i} = q\n",
                "given-chain" => $"    let v{i}: ref/i32\n    if p@follow > {i}\n        v{i} = {(i == 0 ? "p" : $"v{i - 1}")}\n    else\n        v{i} = q\n",
                _ => $"    let h{i}: (Option<D{{origin v{i}}}>, Option<Eql{{a: v{i}, b: {(i == 0 ? "x0" : "v" + (i - 1))}}}>) = (.None, .None)\n    let m{i}: Option<C{{v{i}}}> = .None\n    let k{i}: Option<C{{origin t{i}}}> = m{i}@move\n",
            });
        }

        return source.Append("    return 0\npublic func main() => ()\n").ToString();
    }

    // A struct whose n pair binders admit `admitted`, each below a Type whose Copy needs `q outlives x` in its owner case (OwnerCaseTypes), and a method that reads the
    // relation where each is `owner`.
    private static string OwnerCaseColumn(int n, string admitted)
        => OwnerCaseTypes + $"struct S<{string.Join(", ", Enumerable.Range(0, n).Select(static i => $"t{i}/T{i}"))}> {{origin q, origin x, origin m}}\n" +
            string.Concat(Enumerable.Range(0, n).Select(i => $"    t{i} is {admitted}\n    public let p{i}: Option<Wc<t{i}{OwnerCasePart}>>\n")) +
            "    public let r: ref{q}/i32\n    public func mt(self: ref/Self) -> ref{x}/i32\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"        t{i} is owner\n")) + "        return self.r\npublic func main() => ()\n";

    // A requirement with n binders of three kinds, each below such a Type, and one of `owner or ref` that gives the relation in both its cases, by such a Type and by a layer;
    // its implementation owes the relation in every case, for its longer result.
    private static string OwnerCaseComparison(int n)
    {
        var inputs = string.Concat(Enumerable.Range(0, n).Select(static i => $"p{i}: Option<Wc<t{i}{OwnerCasePart}>>, "));
        var clauses = string.Concat(Enumerable.Range(0, n).Select(static i => $"        t{i} is owner or ref or raw\n"));
        string Signature(string result) => $"func sh<{string.Concat(Enumerable.Range(0, n).Select(static i => $"t{i}/T{i}, "))}w/W> {{origin q, origin x, origin m}} (self: ref/Self, {inputs}y: Option<Wc<w{OwnerCasePart}>>, " +
            $"b: Option<w{{x}}/ref{{q}}/i32>, d: ref{{q}}/i32, e: ref{{x}}/i32, j: ref{{m}}/i32) -> ref{{{result}}}/i32\n{clauses}        w is owner or ref\n";
        return OwnerCaseTypes + $"contract Sh\n    {Signature("x")}struct Cx\n    Self is Sh\n    public let n: i32\n    public {Signature("q")}        return d\npublic func main() => ()\n";
    }

    private static OriginProofMetrics CarriedMetrics(string source) => CarriedMetrics(Carried(source));

    private static string SuppliedSteps(int width, int n)
    {
        var steps = Enumerable.Range(0, n).SelectMany(i => Enumerable.Range(0, width).Select(j => (From: i, Name: $"{i}x{j}"))).ToArray();
        var body = new System.Text.StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
            $"func k(b: ref/i32, o: ref/i32{string.Concat(steps.Select(static x => $", p{x.Name}: ref/i32"))}) -> ref{{o}}/i32\n    b outlives o\n" +
            $"{string.Concat(steps.Take(width).Select(static x => $"    b outlives p{x.Name}\n"))}    let f = func [b] ()\n        var cc: Option<C{{origin c}}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        var x0: Option<D{origin r0}> = .None\n        let e: Option<ref{r0}/ref{c}/i32> = .None\n" +
            "        let w = func [e] (z: ref{b}/i32) -> ref{r0}/i32 => z\n");
        for (var i = 1; i <= n; i++)
        {
            body.Append($"        var x{i}: Option<D{{origin r{i}}}> = .None\n");
        }

        foreach (var (from, name) in steps)
        {
            body.Append($"        var y{name}: Option<D{{origin m{name}}}> = .None\n        let ea{name}: Option<ref{{m{name} and p{name}}}/ref{{r{from}}}/i32> = .None\n")
                .Append($"        let eb{name}: Option<ref{{r{from + 1}}}/ref{{m{name}}}/i32> = .None\n")
                .Append($"        let fa{name} = func [ea{name}] (z: ref{{r{from}}}/i32) -> ref{{m{name} and p{name}}}/i32 => z\n")
                .Append($"        let fb{name} = func [eb{name}] (z: ref{{m{name}}}/i32) -> ref{{r{from + 1}}}/i32 => z\n");
        }

        return body.Append($"        return func (y: ref{{r{n}}}/i32) => ()\n    let g = f@move()\n    return o\npublic func main() => ()\n").ToString();
    }

    private static string OpenOuterRegions(string form, int n)
    {
        var (index, writes) = (Enumerable.Range(0, n).ToArray(), form == "writes");
        string Each(Func<int, string> one) => string.Concat(index.Select(one));
        var above = "let e: Option<ref{b}/ref{h}/i32> = .None";
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            $"func k(b: ref/i32, o: ref/i32{Each(static i => $", w{i}: ref/i32")}) -> ref{{o}}/i32\n    b outlives {(writes ? $"w{n - 1}" : "o")}\n    let f = func [b, o{Each(static i => $", w{i}")}] ()\n        var q0 = o\n" +
            (writes
                ? Each(static i => $"        q0 = w{i}\n") +
                    Each(i => $"        let g{i} = func [q0, b] ()\n            var hh: Option<C{{origin h}}> = .None\n            {above}\n            let e0: Option<ref{{q0}}/ref{{h}}/i32> = .None\n" +
                        "            return func [e, e0] (z: ref{h}/i32) -> i32 => z@follow\n")
                : $"{Each(static i => $"        var q{i + 1} = q{i}\n")}        let g = func [b{Each(static i => $", q{i}")}] ()\n            var hh: Option<C{{origin h}}> = .None\n            {above}\n" +
                    Each(static i => $"            let e{i}: Option<ref{{q{i}}}/ref{{h}}/i32> = .None\n") + $"            return func [e{Each(static i => $", e{i}")}] (z: ref{{h}}/i32) -> i32 => z@follow\n") +
            "    return o\npublic func main() => ()\n";
    }

    private static string NestedSupplies(string form, int n)
    {
        var body = new System.Text.StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func k(b: ref/i32, o: ref/i32) -> ref{o}/i32\n    b outlives o\n    let f = func [o, b] ()\n        var hh: Option<C{origin h}> = .None\n        var cc: Option<C{origin c}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
            "        let w0 = func [e, b] () -> ref{h and o}/i32\n            var y0 = b\n");
        void Line(int depth, string text) => body.Append(' ', 12 + (4 * depth)).Append(text).Append('\n');
        for (var i = 1; i < n; i++)
        {
            if (form == "bodies")
            {
                Line(i - 1, $"let w{i} = func [b] ()");
                Line(i, $"var y{i} = b");
            }
            else
            {
                Line(0, $"var y{i} = y{i - 1}");
            }
        }

        for (var i = n - 1; form == "bodies" && i > 0; i--)
        {
            Line(i, $"return y{i}");
            Line(i - 1, $"y{i - 1} = w{i}()");
        }

        if (form == "ring")
        {
            Line(0, $"y0 = y{n - 1}");
        }

        Line(0, form == "locals" ? $"return y{n - 1}" : "return y0");
        return body.Append("        return w0()\n    return f@move()\npublic func main() => ()\n").ToString();
    }

    // One Bind, CheckStartup and Analyze of a valid program (RecordsAtLines reads its syntax records too), measured.
    private static Work Measured(string source)
    {
        Assert.Empty(CompilationTestHelper.RecordsAtLines(source));
        var c = Carried(source);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var metrics = CarriedMetrics(c);
        return new(metrics.CandidateSteps, metrics.RegionReads, metrics.ValueInReads, metrics.Requests, metrics.Insertions, metrics.CaseSolves, metrics.EqualityClauses, watch.ElapsedMilliseconds);
    }

    // Each counter `selectors` reads grows by at most `factor` per doubling over four sizes.
    private static void AssertGrowsIn(Work[] rows, double factor, params Func<Work, long>[] selectors)
    {
        foreach (var selector in selectors)
        {
            var work = rows.Select(selector).ToArray();
            Assert.True(MirBorrowsTest.Grows(work[..3], factor) && MirBorrowsTest.Grows(work[1..], factor), string.Join(' ', rows));
        }
    }

    // CandidateSteps, RegionReads and ValueInReads, the last not 0, grow by at most `factor` per doubling over four sizes.
    private static void AssertGrows(Work[] rows, double factor)
    {
        Assert.All(rows, static x => Assert.NotEqual(0, x.ValueInReads));
        foreach (var work in new[] { rows.Select(static x => x.CandidateSteps).ToArray(), rows.Select(static x => x.RegionReads).ToArray(), rows.Select(static x => x.ValueInReads).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], factor) && MirBorrowsTest.Grows(work[1..], factor), string.Join(' ', rows));
        }
    }

    private static Compilation Carried(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("carried.kimi", source));
        return c;
    }

    // ValueIn's memo (Binding's private valueInReads), read by reflection: its entries outlive a run only through a defect.
    private static System.Collections.ICollection ValueInMemo(Compilation c)
        => (System.Collections.ICollection)typeof(Binding).GetField("valueInReads", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c.Binding)!;

    // One Bind, CheckStartup and Analyze of c, measured; every record fails the test.
    private static OriginProofMetrics CarriedMetrics(Compilation c)
    {
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.Empty(c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
        return metrics;
    }

    private static long RegionReads(int depth)
    {
        var source = new StringBuilder("func see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    var a0 = p\n    var b0 = p\n");
        var indent = "    ";
        for (var i = 1; i <= depth; i++)
        {
            source.Append($"{indent}let c{i} = func [a{i - 1}, b{i - 1}] ()\n");
            indent += "    ";
            source.Append($"{indent}var a{i} = a{i - 1}\n{indent}a{i} = b{i - 1}\n{indent}var b{i} = b{i - 1}\n{indent}b{i} = a{i - 1}\n");
        }

        source.Append($"{indent}let w: ref{{p}}/i32 = a{depth}\n{indent}see(w)\n");
        for (var i = depth; i > 0; i--)
        {
            indent = indent[..^4];
            source.Append($"{indent}c{i}()\n");
        }

        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("regions.kimi", source.Append("public func main() => ()\n").ToString()));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        Assert.Empty(c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
        Assert.NotEqual(0, metrics.RegionReads);
        return metrics.RegionReads;
    }

    private static long WellFormedParts(int locals)
    {
        var source = new StringBuilder("func see<T>(x: ref/T) -> () => ()\nfunc pick<T>(x: ref/T) -> ref/T => x\nfunc f(t: ref/i32) -> ()\n    let a0 = (t, t)\n");
        for (var i = 1; i < locals; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let a{i} = (a{i - 1}, a{i - 1})\n");
        }

        source.Append(CultureInfo.InvariantCulture, $"    see(a{locals - 1}@ref)\n    let r = pick(a{locals - 1}@ref)\n    return\n");
        var parts = WellFormedParts(source.Append("public func main() -> ()\n    let x = 1\n    f(x@ref)\n    return\n").ToString()).Parts;
        Assert.NotEqual(0, parts);
        return parts;
    }

    private static (Compilation Compilation, long Parts) WellFormedParts(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("shared.kimi", source));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        return (c, metrics.WellFormedParts);
    }

    // AnInferredTypesRelationsAreReadLinearly's `let` of a borrow of a Tuple DAG over two `var` regions.
    private static string SharedBorrow(int n)
    {
        var source = new StringBuilder("func f(x: ref/i32, y: ref/i32) -> ()\n    var v = x\n    var w = y\n    let a0 = (v, w)\n");
        for (var i = 1; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let a{i} = (a{i - 1}, a{i - 1})\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let r = a{n - 1}@ref\npublic func main() => ()\n").ToString();
    }

    // Its `let` of a value with 2n slots, the even ones `.None` and the odd ones borrows of locals, each slot outliving the next.
    private static string OpenSlotChain(int n)
    {
        var slots = Enumerable.Range(0, 2 * n).ToArray();
        var source = new StringBuilder("struct S {").AppendJoin(", ", slots.Select(static i => $"origin s{i}")).Append("}\n");
        foreach (var i in slots.SkipLast(1).Reverse())
        {
            source.Append(CultureInfo.InvariantCulture, $"    s{i} outlives s{i + 1}\n");
        }

        source.AppendJoin(string.Empty, slots.Select(static i => $"    public let p{i}: Option<ref{{s{i}}}/i32>\n")).Append("    public init(");
        source.AppendJoin(", ", slots.Select(static i => $"p{i}: Option<ref{{s{i}}}/i32>")).Append(")\n");
        source.AppendJoin(string.Empty, slots.Select(static i => $"        self.p{i} = p{i}\n")).Append("func f() -> ()\n    let x: i32 = 1\n    let t = S.init(");
        return source.AppendJoin(", ", slots.Select(static i => i % 2 == 0 ? $"p{i}: .None" : $"p{i}: .Some(x@ref)")).Append(")\npublic func main() => ()\n").ToString();
    }

    private static OriginProofMetrics Measure(string family, int size, string? code)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("origin-proof.kimi", OriginProofWorkloads.Create(family, size)));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        var codes = c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString()));
        Assert.Equal(code?.Split(' ').Distinct() ?? [], codes.Distinct());
        Assert.NotEqual(0, metrics.Closures);
        Assert.Equal(0, metrics.BoundViolations);
        return metrics;
    }

    // RegionsOverOwnRelationsAreAskedOncePerRegion's program: D's slot is covariant, C's contravariant, q a parameter.
    private static string OwnRelations(string form, int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        static string Tuple(params string[] slots) => $"({string.Join(", ", slots)}) = ({string.Join(", ", Enumerable.Repeat(".None", slots.Length))})\n";
        var body = form switch
        {
            "plain" => $"    let b: ({ChainSlots(n)}) = ({string.Join(", ", each[1..].Select(static _ => "id"))})\n",
            "lets" => $"    let b: ({ChainSlots(n)}, {string.Join(", ", each.Select(static i => $"Option<ref{{y{i}}}/ref{{q}}/i32>"))}) = ({string.Join(", ", each[1..].Select(static _ => "id").Concat(each.Select(static _ => ".None")))})\n",
            "ring" => "    var b: " + Tuple([.. each.Select(static i => $"Option<D{{origin y{i}}}>"), .. each.Select(i => $"Option<ref{{y{(i + 1) % n}}}/ref{{y{i}}}/i32>")]) + "    let d = func [b@move] (w: ref{y0}/i32) -> ref{y1}/i32 => w\n",
            _ => string.Concat(each.Select(static i => $"    var b{i}: (Option<C{{origin x{i}}}>, Option<ref{{q}}/ref{{x{i}}}/i32>) = (.None, .None)\n")) + string.Concat(each[1..].Select(static i => $"    let e{i}: Option<ref{{x{i - 1}}}/ref{{x{i}}}/i32> = .None\n")) +
                string.Concat(each.Select(static i => $"    let d{i} = func [b{i}@move] (w: ref{{x{i}}}/i32) -> ref{{x{i}}}/i32 => w\n")),
        };
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" + ChainLink + "func f(q: ref/i32) -> i32\n" + body + "    return 0\npublic func main() => ()\n";
    }

    // The n - 1 elements of a `let`'s Tuple Type that chain its slots y0 to y{n - 1}, y0 named as `first` says: ChainLink's `id` fit to `(ref{y0}/i32) -> ref{y1}/i32`
    // makes y0 outlive y1 through its Origin a. A value's bounds are ordinary ones; a relation that the annotation itself states is an own relation, which
    // gives no slot a candidate and which no question follows (SPEC 15.3.6), and a callee's chain is fixed at the call, before the slots ask.
    private static string ChainSlots(int n, string first = "origin y0")
        => string.Join(", ", Enumerable.Range(1, n - 1).Select(i => $"(ref{{{(i == 1 ? first : $"y{i - 1}")}}}/i32) -> ref{{origin y{i}}}/i32"));

    // The chain rows' program after `head`: one `let` of a Tuple of n `slot{origin r_i}` slots, each fit to its own parameter x_i of Type
    // `parameter`, whose Origin `{a}` the header declares, with the Links of the slots behind them.
    private static string LetChain(string head, string parameter, string slot, int n, bool ring)
    {
        var (source, links) = (new StringBuilder(head).Append(Relating(slot.Replace("<T>", "<i32>", StringComparison.Ordinal))).Append("func f<T>"), Links(n, ring));
        source.Append(parameter.Contains("{a}", StringComparison.Ordinal) ? " {origin a} (" : "(").AppendJoin(", ", Enumerable.Range(0, n).Select(i => $"x{i}: {parameter}"));
        source.Append(") -> ()\n    let t: (").AppendJoin(", ", Enumerable.Range(0, n).Select(i => $"{slot}{{origin r{i}}}").Concat(links));
        return source.Append(") = (").AppendJoin(", ", Enumerable.Range(0, n).Select(static i => $"x{i}@move").Concat(links.Select(static _ => ".None"))).Append(")\npublic func main() => ()\n").ToString();
    }

    // The relations `r_{i+1} outlives r_i` of n slots, in reverse order, and `r_0 outlives r_{n-1}`, which makes them a ring.
    private static string[] Links(int n, bool ring)
        => [.. Enumerable.Range(1, n - 1).Reverse().Select(static i => Related($"r{i}", $"r{i - 1}")), .. ring ? new[] { Related("r0", $"r{n - 1}") } : []];

    // The Type of Related over two values of `slot`, so that a slot of that Type keeps its variance: without a Field Over's Origins are Phantom, so invariant
    // (SPEC 15.3.5). In a `let`'s own Tuple Related is an own relation (LocalOriginClauseTest.OverType): each slot of these chains has its candidate from
    // its value.
    private static string Relating(string slot) => $"{LocalOriginClauseTest.OverType}    public let l: {slot}{{a}}\n    public let s: {slot}{{b}}\n";

    // A relation that a local's annotation states: an element of its Tuple, whose value is `.None`.
    private static string Related(string longer, string shorter) => $"Option<Over{{a: {longer}, b: {shorter}}}>";

    // LetChain's View form over Option: the annotation declares the slots, since an initializer declares no Origin, and the initializer writes their values.
    private static string InitializerChain(int n, bool ring)
    {
        var (source, links) = (new StringBuilder(ChainView).Append(Relating("View<i32>")).Append("func f<T>("), Links(n, ring));
        source.AppendJoin(", ", Enumerable.Range(0, n).Select(static i => $"x{i}: View<T>")).Append(") -> ()\n    let t: (");
        source.AppendJoin(", ", Enumerable.Range(0, n).Select(static i => $"Option<View<T>{{origin r{i}}}>").Concat(links)).Append(") = (");
        return source.AppendJoin(", ", Enumerable.Range(0, n).Select(static i => $".Some(x{i}@move)").Concat(links.Select(static _ => ".None"))).Append(")\npublic func main() => ()\n").ToString();
    }

    // ARingClosedInSomeCasesIsReadLinearly's program at n: r0 over y, r_i over p and r_{i-1}, w's layer (under t for the partial form,
    // whose w1 closes {r0, r1} under s), and d reading r0 (near) or r{n-1}; the pass form adds e1, r{n-1} over the contravariant k
    // whose lower bound is y.
    private static string CaseRing(int n, string form)
    {
        var (partial, pass, reader) = (form == "partial", form == "pass", form == "near" ? 0 : n - 1);
        var source = new StringBuilder(pass ? "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" : string.Empty);
        source.Append(partial ? "func f<s/T, t/U>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" : "func f<s/T>(x: ref/i32, p: ref/i32, y: ref/i32" + (pass ? ", g: (ref{y}/i32) -> i32" : string.Empty) + ") -> i32\n    s is owner or ref\n");
        source.Append("    x outlives p\n    x outlives y\n    var r0: ref/i32 = y\n");
        for (var i = 1; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var r{i}: ref/i32 = p\n    r{i} = r{i - 1}\n");
        }

        source.Append(partial ? "    let w1: Option<s{r0}/ref{r1}/i32> = .None\n" : string.Empty);
        if (pass)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let h0 = C.init(g@move)\n    var kk: C{{origin k}} = h0@move\n    let e1: Option<ref{{r{n - 1}}}/ref{{k}}/i32> = .None\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let w: Option<{(partial ? 't' : 's')}{{r0}}/ref{{r{n - 1}}}/i32> = .None\n    let d = func [r{reader}@move] (z: ref{{x}}/i32) -> ref{{r{reader}}}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
    }

    // ARingWhoseClosingBoundLeavesIsReadOncePerCase's program: x over r1, r{i} over r{i+1}, r{n-1} over m, m the slot of (x0, v0 .. v{binders-1}).
    private static string LeavingRing(int n, int binders)
    {
        var source = new StringBuilder("struct S {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n");
        string Each(Func<int, string> text) => string.Concat(Enumerable.Range(0, binders).Select(text));
        source.Append(CultureInfo.InvariantCulture, $"func f<{string.Join(", ", Enumerable.Range(0, binders).Select(static i => $"s{i}/T{i}"))}> {{origin nn}} (p: ref/i32, n: Option<s0{{nn}}/i32>) -> Option<s0{{p}}/i32>\n");
        source.Append(CultureInfo.InvariantCulture, $"{Each(static i => $"    s{i} is owner or ref\n")}    nn outlives p\n    var x0: Option<S{{origin x}}> = .Some(S.init(.Some(p)))\n    var r1: ref/i32 = p\n");
        for (var i = 2; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var r{i}: ref/i32 = p\n    r{i} = r{i - 1}\n");
        }

        source.Append(CultureInfo.InvariantCulture, $"{Each(static i => $"    let v{i}: Option<s{i}{{nn}}/i32> = .None\n")}    let t0: (Option<S{{origin m}}>{Each(static i => $", Option<s{i}{{m}}/i32>")}) = (x0{Each(static i => $", v{i}@move")})\n");
        source.Append(CultureInfo.InvariantCulture, $"    let e1: Option<ref{{m}}/ref{{r{n - 1}}}/i32> = .None\n    let e2: Option<ref{{r1}}/ref{{x}}/i32> = .None\n");
        source.Append(CultureInfo.InvariantCulture, $"    let y: Option<s0{{r{n - 1}}}/i32> = n@move\n    let g = func [x0, r{n - 1}] (k: Option<s0{{r{n - 1}}}/i32>) -> Option<s0{{x}}/i32> => k@move\n    return g(y@move)\npublic func main() => ()\n");
        return source.ToString();
    }

    // The same with r alone on the ring and contravariant, over lo: r is x's variable where every binder is owner, and lo in each other case.
    private static string LowRing(int binders)
    {
        string Each(Func<int, string> text) => string.Concat(Enumerable.Range(0, binders).Select(text));
        return "struct S {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n" +
            "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
            $"func f<{string.Join(", ", Enumerable.Range(0, binders).Select(static i => $"s{i}/T{i}"))}>(p: ref/i32, n: ref/i32, l: ref/i32) -> i32\n{Each(static i => $"    s{i} is owner or ref\n")}" +
            "    l outlives n\n    p outlives l\n    var x0: Option<S{origin x}> = .Some(S.init(.Some(p)))\n    var r0: Option<C{origin r}> = .None\n" +
            $"{Each(static i => $"    let v{i}: Option<s{i}{{n}}/i32> = .None\n")}    let t0: (Option<S{{origin m}}>{Each(static i => $", Option<s{i}{{m}}/i32>")}) = (x0{Each(static i => $", v{i}@move")})\n" +
            "    let e1: Option<ref{m}/ref{r}/i32> = .None\n    let e2: Option<ref{r}/ref{x}/i32> = .None\n    let e3: Option<ref{l}/ref{r}/i32> = .None\n" +
            "    let g = func [r0@move] (k: ref{r}/i32) -> ref{l}/i32 => k\n    return 1\npublic func main() => ()\n";
    }

    // AReadingCycleSetsChainsAreClosedOncePerCase's program at n: rc2-own-v with w as the chain w0 .. w{n-1}.
    private static string ReadingSet(int n)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func need<T is Owned>(t: T) -> () => ()\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
            "    hq.s outlives t0\n    hq.s outlives hr.s\n    hq.s outlives static\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n");
        for (var i = 0; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var w{i}: ref/i32 = z0\n");
        }

        source.Append("    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w0}/ref{y}/i32> = .None\n");
        for (var i = 1; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let c{i}: Option<ref{{w{i}}}/ref{{w{i - 1}}}/i32> = .None\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let e3: Option<t{{w{n - 1}}}/ref{{x}}/i32> = .None\n    need(yk@move)\n    return 0\npublic func main() => ()\n").ToString();
    }

    // AReadingCycleSetIsPartitionedOncePerCloseAndCase's program at n: rc2's e2 shape as a ladder of n lower readers y{i} and n w{i}.
    private static string ReadingLadder(int n)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func f<t/U>(t0: ref/i32, z0: ref/i32").AppendJoin(string.Empty, Enumerable.Range(0, n).Select(static i => $", h{i}: C")).Append(") -> i32\n    t is owner or ref\n    h0.s outlives t0\n");
        return Rungs(source, n).Append("    let d = func [yk0@move] (z: ref{y0}/i32) -> ref{t0}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
    }

    // AReadingCycleSetsCaseReadsGrowWithItsSizeAndTheKeptMembers' program: the ladder of m lower readers with each h{i}.s `static`, and
    // need over the Tuple of `kept` independent `var` regions q{j} of `static` parameters, then every yk{i}.
    private static string OwnedLadder(int m, int kept)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func need<T is Owned>(t: T) -> () => ()\nfunc f<t/U>(z0: ref/i32").AppendJoin(string.Empty, Enumerable.Range(0, m).Select(static i => $", h{i}: C"))
            .AppendJoin(string.Empty, Enumerable.Range(0, kept).Select(static j => $", p{j}: ref{{static}}/i32")).Append(") -> i32\n    t is owner or ref\n")
            .AppendJoin(string.Empty, Enumerable.Range(0, m).Select(static i => $"    h{i}.s outlives static\n"))
            .AppendJoin(string.Empty, Enumerable.Range(0, kept).Select(static j => $"    var q{j} = p{j}\n"));
        var read = Enumerable.Range(0, kept).Select(static j => $"q{j}").Concat(Enumerable.Range(0, m).Select(static i => $"yk{i}@move"));
        return Rungs(source, m).Append("    need((").AppendJoin(", ", read).Append("))\n    return 0\npublic func main() => ()\n").ToString();
    }

    // The ladders' n lower readers y{i}, over w{i} and w{i-1} in every case and y0 over w{n-1} where t is ref.
    private static StringBuilder Rungs(StringBuilder source, int n)
    {
        for (var i = 0; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var yk{i}: C{{origin y{i}}} = h{i}@move\n    var w{i}: ref/i32 = z0\n");
        }

        for (var i = 0; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let a{i}: Option<ref{{w{i}}}/ref{{y{i}}}/i32> = .None\n");
            source.Append(i + 1 < n ? $"    let b{i}: Option<ref{{w{i}}}/ref{{y{i + 1}}}/i32> = .None\n" : string.Empty);
        }

        return source.Append(CultureInfo.InvariantCulture, $"    let e: Option<t{{w{n - 1}}}/ref{{y0}}/i32> = .None\n");
    }

    // ARegionsChainEndsAreReadOncePerRequest's program at n.
    private static string ChainEnds(string form, int n)
    {
        var ends = Enumerable.Range(0, form == "ends" ? n : 1);
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func f(x: ref/i32, hz: C").AppendJoin(string.Empty, ends.Select(static i => $", t{i}: ref/i32")).Append(") -> ref{t0}/i32\n    x outlives hz.s\n")
            .AppendJoin(string.Empty, ends.Select(static i => $"    hz.s outlives t{i}\n"))
            .Append("    var zk: C{origin z} = hz@move\n    let d = func [zk@move] (y: ref{x}/i32) -> ref{z}/i32 => y\n    var r0 = d(x)\n")
            .AppendJoin(string.Empty, Enumerable.Range(1, n - 1).Select(i => form switch
            {
                "hops" => $"    var r{i} = r{i - 1}\n",
                "ends" => $"    let e{i}: Option<ref{{t{i}}}/ref{{r0}}/i32> = .None\n",
                _ => $"    var r{i} = r0\n    let c{i} = func [] (w: ref{{z}}/i32) -> ref{{z}}/i32 => w\n    let p{i}: (ref{{z}}/i32) -> ref{{r{i}}}/i32 = c{i}@move\n",
            }));
        return source.Append(CultureInfo.InvariantCulture, $"    return r{(form == "hops" ? n - 1 : 0)}\npublic func main() => ()\n").ToString();
    }

    // APublishedDiamondOfRegionsIsReadOnce's program at n.
    private static string PublishedDiamond(int n)
    {
        var source = new StringBuilder(LocalOriginClauseTest.OverType + "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func k(h: C, t: ref/i32) -> i32\n    h.s outlives t\n    let f = func [h@move] ()\n");
        return Pairs(source, n, "h.s", "        ")
            .Append("        let o: Option<ref{x0}/i32> = .None\n        return o\n    let g = f@move()\n    let e: Option<ref{t}/i32> = g\n    return 0\npublic func main() => ()\n").ToString();
    }

    // n + 1 pairs of sinks x{i}, y{i}, each above the meet of the next pair, the last above `below`.
    private static StringBuilder Pairs(StringBuilder source, int n, string below, string indent)
    {
        for (var i = n; i >= 0; i--)
        {
            var next = i == n ? below : $"x{i + 1} and y{i + 1}";
            source.Append(CultureInfo.InvariantCulture, $"{indent}var k{i}: (Option<C{{origin x{i}}}>, Option<C{{origin y{i}}}>) = (.None, .None)\n{indent}let o{i}: ({Related($"x{i}", next)}, {Related($"y{i}", next)}) = (.None, .None)\n");
        }

        return source;
    }

    // ADiamondReadInACloseIsReadOnce's program at n.
    private static string CloseDiamond(int n)
    {
        var source = new StringBuilder(LocalOriginClauseTest.OverType + "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func f(h: C, t: ref/i32) -> i32\n    h.s outlives t\n    var zk: C{origin zv} = h@move\n");
        return Pairs(source, n, "zv", "    ")
            .Append("    let b: Option<C{x0 and y0}> = .None\n    let g: Option<C{origin z}> = b@move\n    let d = func [g@move] (a: ref{z}/i32) -> ref{t}/i32 => a\n    return 0\npublic func main() => ()\n").ToString();
    }

    // EachPublishedClosureReadsItsOwnRowsOnce's program at n.
    private static string PublishedClosures(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        var source = new StringBuilder(LocalOriginClauseTest.OverType + "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc k(")
            .AppendJoin(", ", each.Select(static j => $"h{j}: C")).Append(", t: ref/i32) -> i32\n").AppendJoin(string.Empty, each.Select(static j => $"    h{j}.s outlives t\n")).Append("    var w: ref/i32 = t\n");
        foreach (var j in each)
        {
            Pairs(source.Append(CultureInfo.InvariantCulture, $"    let fn{j} = func [h{j}@move] ()\n"), 3, $"h{j}.s", "        ")
                .Append(CultureInfo.InvariantCulture, $"        let o: Option<ref{{x0}}/i32> = .None\n        return o\n    let g{j} = fn{j}@move()\n    let e{j}: Option<ref{{w}}/i32> = g{j}\n");
        }

        return source.Append("    return 0\npublic func main() => ()\n").ToString();
    }

    // ALetOverNestedCallsIsFollowedOnce's program at n.
    private static string NoCandidate(string form, int n)
    {
        if (form == "slots")
        {
            string Each(string separator, Func<int, string> at) => string.Join(separator, Enumerable.Range(0, n).Select(at));
            return "func nn {origin q} () -> ref{q}/i32 => $abort(\"no\")\nstruct S {" + Each(", ", static i => $"origin a{i}") + "}\n" + Each(string.Empty, static i => $"    public let v{i}: Option<ref{{a{i}}}/i32>\n") +
                "    public init()\n" + Each(string.Empty, static i => $"        self.v{i} = .None\n") + "func mk {origin s, " + Each(", ", static i => $"origin d{i}") + "} (" + Each(", ", static i => $"x{i}: Option<ref{{s}}/i32>") + ") -> S{" + Each(", ", static i => $"a{i}: d{i}") + "}\n" +
                Each(string.Empty, static i => $"    d{i} outlives s\n    s outlives d{i}\n") + "    return $abort(\"no\")\nfunc f() -> i32\n    let t = mk(" + Each(", ", static _ => ".Some(nn())") + ")\n    return 0\npublic func main() => ()\n";
        }

        var source = new StringBuilder("func nn {origin q} () -> ref{q}/i32 => $abort(\"no\")\nfunc wait {origin q} (x: Option<ref{q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc f() -> i32\n    let t0 = ");
        source = form == "calls" ? source.Insert(source.Length, "wait(.Some(", n).Append("nn()").Insert(source.Length, "))", n).Append('\n')
            : source.Append("nn()\n").AppendJoin(string.Empty, Enumerable.Range(1, n).Select(static i => $"    let t{i} = wait(.Some(t{i - 1}))\n"));
        return source.Append("    return 0\npublic func main() => ()\n").ToString();
    }

    // ALetsTargetsAreReadLinearly's program at n.
    private static string LetFan(int n)
        => "func nn {origin q} () -> ref{q}/i32 => $abort(\"no\")\nfunc f() -> i32\n    let r = nn()\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    let t{i} = r\n")) + "    return 0\npublic func main() => ()\n";

    // AHeldSubjectsRegionIsPublishedOnce's program at n.
    private static string HeldMatches(string form, int n)
    {
        var source = new StringBuilder("func nn {origin q} () -> ref{q}/i32 => $abort(\"no\")\nfunc wait {origin q} (x: Option<ref{q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc f(p: ref/i32) -> i32\n    var count: i32 = 0\n");
        if (form == "arms")
        {
            source.Append("    match Option.Some(nn())\n");
            for (var i = 0; i < n; i++)
            {
                source.Append(CultureInfo.InvariantCulture, $"        .Some(let t{i}) if p@follow > {i}\n            count = count + t{i}@follow\n");
            }

            source.Append("        _ => ()\n");
        }
        else
        {
            var indent = "    ";
            for (var i = 0; i < n; i++)
            {
                source.Append(CultureInfo.InvariantCulture, $"{indent}match Option.Some({(i == 0 ? "nn()" : $"wait(.Some(t{i - 1}))")})\n{indent}    .Some(let t{i})\n");
                indent += "        ";
            }

            source.Append(CultureInfo.InvariantCulture, $"{indent}count = count + t{n - 1}@follow\n");
            for (var i = 0; i < n; i++)
            {
                indent = indent[8..];
                source.Append(CultureInfo.InvariantCulture, $"{indent}    .None => ()\n");
            }
        }

        return source.Append("    return count\npublic func main() => ()\n").ToString();
    }

    // AChainOfRawBorrowsHasItsRowsOnce's program at n.
    private static string RawChain(int n)
        => new StringBuilder("func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref{t}/i32\n    x outlives t\n    unsafe\n        let m0 = x\n")
            .AppendJoin(string.Empty, Enumerable.Range(1, n).Select(static i => $"        let raw{i} = (*p)@ref\n        let m{i}: ref{{raw{i}}}/i32 = m{i - 1}\n"))
            .Append(CultureInfo.InvariantCulture, $"        return m{n}\npublic func main() => ()\n").ToString();

    // ADiamondLaddersLambdaReadsAreNamedOncePerClose's program at n: rc2-v with d returning a diamond ladder of n levels over z.
    private static string CarriedLadder(int n)
    {
        var source = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func pick(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
            "    hq.s outlives t0\n    hq.s outlives hr.s\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n" +
            "    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n" +
            "    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] (z: ref{y}/i32) -> ref{t0}/i32\n        let b0 = z\n        let c0 = z\n");
        for (var i = 1; i <= n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"        let b{i} = pick(b{i - 1}, c{i - 1})\n        let c{i} = pick(c{i - 1}, b{i - 1})\n");
        }

        return source.Append(CultureInfo.InvariantCulture, $"        return b{n}\n    return 0\npublic func main() => ()\n").ToString();
    }

    // AMeetOfMeetsIsReadByTheEndsThatRemain's ladder: r0 over n rungs, each two meets of the next, the last over a and on r0's cycle.
    private static string MeetLadder(int n)
    {
        var (regions, rows) = (new StringBuilder(), new StringBuilder("    let x0: Option<ref{z}/ref{r0}/i32> = .None\n    let x1: Option<ref{r1 and y}/ref{r0}/i32> = .None\n"));
        for (var i = 0; i <= n; i++)
        {
            regions.Append(CultureInfo.InvariantCulture, $"    var h{i}: Option<C{{origin r{i}}}> = .None\n");
            rows.Append(i == 0 ? string.Empty : i == n ? $"    let l{i}: Option<ref{{a}}/ref{{r{i}}}/i32> = .None\n    let m{i}: Option<ref{{r0 and b}}/ref{{r{i}}}/i32> = .None\n"
                : $"    let l{i}: Option<ref{{r{i + 1} and a}}/ref{{r{i}}}/i32> = .None\n    let m{i}: Option<ref{{r{i + 1} and b}}/ref{{r{i}}}/i32> = .None\n");
        }

        return MeetBody("a: ref/i32, b: ref/i32", regions, rows);
    }

    // AMeetOfMeetsIsReadByTheEndsThatRemain's two operands a and b of r0's end, each on r0's cycle and over n meets.
    private static string MeetEnds(int n)
    {
        var (parameters, regions, rows) = (new StringBuilder("t: ref/i32"), new StringBuilder("    var h0: Option<C{origin r0}> = .None\n"), new StringBuilder("    let x0: Option<ref{z}/ref{r0}/i32> = .None\n"));
        foreach (var operand in "ab")
        {
            regions.Append($"    var h{operand}: Option<C{{origin {operand}}}> = .None\n");
            rows.Append($"    let c{operand}: Option<ref{{r0 and t}}/ref{{{operand}}}/i32> = .None\n");
            for (var i = 0; i < n; i++)
            {
                parameters.Append(CultureInfo.InvariantCulture, $", {operand}{i}: ref/i32");
                rows.Append(CultureInfo.InvariantCulture, $"    let l{operand}{i}: Option<ref{{{operand}{i} and t}}/ref{{{operand}}}/i32> = .None\n");
            }
        }

        return MeetBody(parameters.ToString(), regions, rows.Append("    let x1: Option<ref{a and b and y}/ref{r0}/i32> = .None\n"));
    }

    private static string MeetBody(string parameters, StringBuilder regions, StringBuilder rows)
        => $"struct C {{origin s}}\n    public let call: (ref{{s}}/i32) -> i32\n    public init(call: (ref{{s}}/i32) -> i32) => self.call = call@move\nfunc f(y: ref/i32, z: ref/i32, {parameters}) -> i32\n    z outlives y\n" +
            $"{regions}{rows}    let d = func [h0@move] (w: ref{{z}}/i32) -> ref{{r0}}/i32 => w\n    return 0\npublic func main() => ()\n";

    // AMeetOfRingOperandsIsReadOncePerCombinationOfTheirChoices' meet of m ring operands with c choices each.
    private static string RingChoices(int m, int c)
    {
        var text = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f(t: ref/i32, hr: ref/i32");
        for (var j = 0; j < m; j++)
        {
            for (var k = 0; k < c; k++)
            {
                text.Append(CultureInfo.InvariantCulture, $", h{j}_{k}: ref/i32");
            }
        }

        text.Append(") -> i32\n    hr outlives t\n");
        for (var j = 0; j < m; j++)
        {
            for (var k = 0; k < c; k++)
            {
                text.Append(CultureInfo.InvariantCulture, $"    h{j}_{k} outlives t\n");
            }
        }

        for (var k = 0; k < c; k++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    hr outlives h0_{k}\n");
        }

        text.Append("    var rk: Option<C{origin r}> = .None\n    let er: Option<ref{hr}/ref{r}/i32> = .None\n");
        for (var j = 0; j < m; j++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    var ak{j}: Option<C{{origin a{j}}}> = .None\n    let m{j}: Option<ref{{r and t}}/ref{{a{j}}}/i32> = .None\n");
            for (var k = 0; k < c; k++)
            {
                text.Append(CultureInfo.InvariantCulture, $"    let l{j}_{k}: Option<ref{{h{j}_{k}}}/ref{{a{j}}}/i32> = .None\n");
            }
        }

        var meet = string.Join(" and ", Enumerable.Range(0, m).Select(static j => $"a{j}"));
        text.Append(CultureInfo.InvariantCulture, $"    let e: Option<ref{{{meet} and t}}/ref{{r}}/i32> = .None\n");
        return text.Append("    let d = func [rk@move] (z: ref{r}/i32) -> ref{t}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
    }

    // ABodysRelationsAreReadOnceAlongTheirWay's chain (units/g2199/u1/b-p6/bwq-*): x over u and y, u over q0, q_i over q_{i+1}, the
    // last over z.
    private static string BodyWay(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f(y: ref/i32, z: ref/i32) -> i32\n    z outlives y\n" +
            "    var h: Option<C{origin x}> = .None\n    let b: Option<D{origin u}> = .None\n" + string.Concat(each.Select(static i => $"    var g{i}: Option<C{{origin q{i}}}> = .None\n")) +
            "    let c: Option<ref{q0}/ref{u}/i32> = .None\n" +
            string.Concat(each.Select(i => $"    let c{i}: Option<ref{{{(i + 1 < n ? $"q{i + 1}" : "z")}}}/ref{{q{i}}}/i32> = .None\n")) +
            "    let e0: Option<ref{u}/ref{x}/i32> = .None\n    let e1: Option<ref{y}/ref{x}/i32> = .None\n" +
            "    let d = func [h@move] (w: ref{z}/i32) -> ref{x}/i32 => w\n    return 0\npublic func main() => ()\n";
    }

    // APublishedChainsSourcesAreReadOncePerRegion's chain (the Front's gen3.py): r_i names m_{i-1} above m_i, the result names r_0 .. r_{n-1}, or
    // r_{n-1} .. r_0 (`up`).
    private static string PublishedChain(int n, bool up)
    {
        var each = Enumerable.Range(0, n).ToArray();
        var named = up ? each.Reverse() : each;
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func k(b: ref/i32) -> i32\n    let f = func [] ()\n        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n" +
            string.Concat(each.Select(static i => $"        var q{i}: Option<C{{origin m{i}}}> = .None\n        let r{i}: Option<ref{{m{i}}}/ref{{{(i == 0 ? "c" : $"m{i - 1}")}}}/i32> = .None\n")) +
            "        let w = func [] (z: ref{c}/i32) -> i32 => 0\n" +
            $"        return (w@move, {string.Join(", ", named.Select(static i => $"r{i}"))})\n    let g = f@move()\n    return 0\npublic func main() => ()\n";
    }

    // AChainOfAnchorsIsReadOncePerAnchor's chain (the Front's review's s1): a(i+1) above a(i), the bounds recorded from a0 up or from a(n-1) down.
    private static string AnchorChain(int n, bool down)
    {
        var each = Enumerable.Range(0, n - 1).ToArray();
        var bounds = down ? each.Reverse() : each;
        return "func f(w: ref/i32, y: ref/i32, p: raw/i32) -> ref{y}/i32\n    y outlives w\n    let c = func ()\n        unsafe\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"            let a{i} = (*p)@ref\n")) +
            string.Concat(bounds.Select(static i => $"            let b{i}: Option<ref{{a{i}}}/ref{{a{i + 1}}}/i32> = .None\n")) +
            "            var m: ref/i32 = a0\n            return m\n    let r: ref{y}/i32 = c()\n    return r\npublic func main() => ()\n";
    }

    // ARegionThatStandsOnAMeetRingIsReadOncePerRegion's ring: each r_i over v_i, a `let` region without a candidate declared before it.
    private static string StandingRing(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            $"struct D {{origin s}}\n    public let v: ref{{s}}/i32\n    public init(v: ref{{s}}/i32) => self.v = v\nfunc f(t: ref/i32{string.Concat(each.Select(static i => $", h{i}: ref/i32"))}) -> i32\n" +
            string.Concat(each.Select(static i => $"    h{i} outlives t\n")) +
            string.Concat(each.Select(static i => $"    let b{i}: Option<D{{origin v{i}}}> = .None\n    let a{i}: Option<ref{{h{i}}}/ref{{v{i}}}/i32> = .None\n")) +
            string.Concat(each.Select(static i => $"    var k{i}: Option<C{{origin r{i}}}> = .None\n")) +
            string.Concat(each.Select(i => $"    let c{i}: Option<ref{{v{i}}}/ref{{r{i}}}/i32> = .None\n    let m{i}: Option<ref{{r{(i + 1) % n} and t}}/ref{{r{i}}}/i32> = .None\n")) +
            "    let d = func [k0@move] (w: ref{h0}/i32) -> ref{r0}/i32 => w\n    return 0\npublic func main() => ()\n";
    }

    // LetEndsWithNoCandidateAreReadOnce's fan: x over z and each ya_i, which is over va0, and va_i over va_(i+1);
    // with `meets`, va0 over each ya_i and va_i over (va_(i+1) and z).
    private static string LetEndsOverAChain(int n, bool meets)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f(z: ref/i32) -> i32\n    var h: Option<C{origin x}> = .None\n" +
            string.Concat(each.Select(static i => $"    let b{i}: Option<D{{origin ya{i}}}> = .None\n")) + string.Concat(each.Select(static i => $"    var m{i}: Option<C{{origin va{i}}}> = .None\n")) +
            string.Concat(each.Select(static i => $"    let r{i}: Option<ref{{ya{i}}}/ref{{x}}/i32> = .None\n")) +
            string.Concat(each.Select(i => $"    let q{i}: Option<ref{{{(meets ? $"ya{i}}}/ref{{va0" : $"va0}}/ref{{ya{i}")}}}/i32> = .None\n")) +
            string.Concat(each[1..].Select(i => $"    let p{i - 1}: Option<ref{{{(meets ? $"va{i} and z" : $"va{i}")}}}/ref{{va{i - 1}}}/i32> = .None\n")) +
            "    let g0: Option<ref{z}/ref{x}/i32> = .None\n    let d = func [h@move] (w: ref{z}/i32) -> ref{x}/i32 => w\n    return 0\npublic func main() => ()\n";
    }

    // AnOperandWithoutACandidateIsReadOncePerAsker's chain va_(n-1) over .. over va0, and each xa_i over (va0 and a2) and z.
    private static string AskersOfOneOperand(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f(z: ref/i32, a2: ref/i32) -> i32\n" +
            string.Concat(each.Select(static i => $"    var m{i}: Option<D{{origin va{i}}}> = .None\n    var h{i}: Option<C{{origin xa{i}}}> = .None\n")) +
            string.Concat(each[1..].Select(static i => $"    let p{i}: Option<ref{{va{i - 1}}}/ref{{va{i}}}/i32> = .None\n")) +
            string.Concat(each.Select(static i => $"    let q{i}: Option<ref{{va0 and a2}}/ref{{xa{i}}}/i32> = .None\n    let r{i}: Option<ref{{z}}/ref{{xa{i}}}/i32> = .None\n")) +
            string.Concat(each.Select(static i => $"    let d{i} = func [h{i}@move] (w: ref{{z}}/i32) -> ref{{xa{i}}}/i32 => w\n")) +
            "    return 0\npublic func main() => ()\n";
    }

    // OmittedOriginsFormOneMeetEach's literal of n nodes over n locals.
    private static string NodesInOneLiteral(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "func see<T>(t: ref/T) => ()\nstruct B<T>\n    public let p: Option<obj/B<T>>\n    public let q: T\n    public init(p: Option<obj/B<T>>, q: T)\n        self.p = p@move\n        self.q = q@move\npublic func main()\n" +
            string.Concat(each.Select(static i => $"    let x{i}: i32 = {i}\n")) + $"    let a = [{string.Join(", ", each.Select(static i => $"B<ref/i32>.init(.None, x{i}@ref)@obj"))}]\n    see(a@ref)\n";
    }

    // ABoundIsFollowedOncePerCaseVariableItIsRecordedOn's ring of n `var` regions in s's borrow case, a `let` region over each and the chain below them.
    private static string BoundsOfASplitVariable(int n)
    {
        var each = Enumerable.Range(0, n).ToArray();
        return "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T>(z: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n" +
            string.Concat(each.Select(static i => $"    var m{i}: Option<D{{origin a{i}}}> = .None\n")) + string.Concat(each.Select(static i => $"    let b{i}: Option<D{{origin ya{i}}}> = .None\n")) +
            string.Concat(each.Select(static i => $"    var k{i}: Option<D{{origin va{i}}}> = .None\n")) +
            string.Concat(each.Select(i => $"    let c{i}: Option<s{{a{(i + 1) % n}}}/ref{{a{i}}}/i32> = .None\n    let q{i}: Option<ref{{a{i}}}/ref{{ya{i}}}/i32> = .None\n")) +
            string.Concat(each.Select(static i => $"    let p{i}: Option<ref{{ya{i}}}/ref{{va0}}/i32> = .None\n")) +
            string.Concat(each[1..].Select(static i => $"    let w{i}: Option<ref{{va{i - 1}}}/ref{{va{i}}}/i32> = .None\n")) +
            "    let g0: Option<ref{a0}/ref{z}/i32> = .None\n    let d = func [m0@move] (w: ref{a0}/i32) -> ref{z}/i32 => w\n    return 0\npublic func main() => ()\n";
    }

    // AnInvariantChainIsReadUpwardOncePerRegion's chain of n invariant regions between t0 and u, a1 below the last.
    private static string InvariantChain(int n)
        => "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct V {origin s}\n    public let both: (ref{s}/i32) -> ref{s}/i32\n" +
            "    public init(both: (ref{s}/i32) -> ref{s}/i32) => self.both = both@move\nfunc f(z: ref/i32, a1: ref/i32) -> i32\n" +
            "    var h: Option<C{origin x}> = .None\n    let b0: Option<D{origin t0}> = .None\n    let b: Option<D{origin u}> = .None\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => $"    var m{i}: Option<V{{origin t{i}}}> = .None\n")) +
            string.Concat(Enumerable.Range(1, n).Select(static i => $"    let g{i}: Option<ref{{t{i}}}/ref{{t{i - 1}}}/i32> = .None\n")) +
            $"    let gu: Option<ref{{u}}/ref{{t{n}}}/i32> = .None\n    let ga: Option<ref{{a1}}/ref{{t{n}}}/i32> = .None\n" +
            "    let e1: Option<ref{u}/ref{x}/i32> = .None\n    let ez: Option<ref{z}/ref{x}/i32> = .None\n" +
            "    let d = func [h@move] (w: ref{z}/i32) -> ref{x}/i32 => w\n    return 0\npublic func main() => ()\n";

    // AMeetRingIsReadThroughOnePartitionPerCase's ring of n regions joined by meet ends.
    private static string MeetRing(int n, bool reverse)
    {
        var text = new StringBuilder("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f(t: ref/i32");
        for (var i = 0; i < n; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $", h{i}: C");
        }

        text.Append(") -> i32\n");
        for (var i = 0; i < n; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    h{i}.s outlives t\n");
        }

        for (var i = 0; i < n; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    var k{i}: C{{origin r{i}}} = h{i}@move\n");
        }

        for (var i = 0; i < n; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    let e{i}: Option<ref{{r{(reverse ? i + n - 1 : i + 1) % n} and t}}/ref{{r{i}}}/i32> = .None\n");
        }

        return text.Append("    let d = func [k0@move] (z: ref{r0}/i32) -> ref{t}/i32 => z\n    return 0\npublic func main() => ()\n").ToString();
    }

    // l9-chain's program at n: `var a` and the n - 1 slots x{i} of its outlives cycle, then keep(z1), or keep over the Tuple of
    // z1 .. z{kept}, under b `owner or ref` binders, each a parameter's.
    private static string VarRing(int n, int binders, int kept)
    {
        var names = Enumerable.Range(0, binders).Select(static b => $"t{b}/U{b}").ToArray();
        var source = new StringBuilder("func keep<T is Owned>(value: T) -> isize\n    return 1\nstruct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n" +
            "    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f").Append(binders == 0 ? string.Empty : $"<{string.Join(", ", names)}>")
            .Append("(p: ref{static}/i32").AppendJoin(string.Empty, names.Select(static (x, b) => $", v{b}: {x}")).Append(") -> i32\n")
            .AppendJoin(string.Empty, Enumerable.Range(0, binders).Select(static b => $"    t{b} is owner or ref\n")).Append("    var a: ref/i32 = p\n");
        for (var i = 1; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    var h{i}: Option<C{{origin x{i}}}> = .None\n");
        }

        source.Append("    let z1: ref{x1}/i32 = a\n");
        for (var i = 2; i < n; i++)
        {
            source.Append(CultureInfo.InvariantCulture, $"    let z{i}: ref{{x{i}}}/i32 = z{i - 1}\n");
        }

        var value = kept == 1 ? "z1" : $"({string.Join(", ", Enumerable.Range(1, kept).Select(static i => $"z{i}"))})";
        return source.Append(CultureInfo.InvariantCulture, $"    a = z{n - 1}\n    let k = keep({value})\n    return 0\npublic func main() => ()\n").ToString();
    }

    // ARingsLeftOutBoundsAreCheckedOncePerCase's program (`artifacts/units/g2420/design/scale/gen.py`'s ring-v): v0 .. v{n-1} assign
    // each other in a ring, and each v_i its own y_i, of h_i.
    private static string LeftOutRing(int n)
        => "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
            "func g(z: ref/i32, x: ref/i32) -> ref{z}/i32\n    x outlives z\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    var v{i} = z\n")) +
            "    let ew: Option<D{origin w}> = .None\n    let y: ref{w}/i32 = x\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    let e{i}: Option<D{{origin h{i}}}> = .None\n    let y{i}: ref{{h{i}}}/i32 = y\n")) +
            string.Concat(Enumerable.Range(0, n).Select(i => $"    v{i} = v{(i + 1) % n}\n")) +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    v{i} = y{i}\n")) +
            "    let d = func [v0] () -> ref{z}/i32 => v0\n    return d()\npublic func main() => ()\n";

    // IndependentBodiesRegionsAreReadLinearlyUnderOneVersion's program: v bodies body{i}, each with the `var` chain a0, a1, a2 from s, two
    // Closures erased to `() -> i32` (JudgeErasedOwned) and one returning a2 at `static`.
    private static string IndependentBodies(int v)
        => "public func main() => ()\n" + string.Concat(Enumerable.Range(0, v).Select(static i =>
            $"func body{i}(s: ref{{static}}/i32) -> i32\n    var a0 = s\n    var a1 = a0\n    var a2 = a1\n    let g: () -> i32 = func [a2] () -> i32 => a2@follow\n" +
            "    let h: () -> i32 = func [a1] () -> i32 => a1@follow\n    let d = func [a2] () -> ref{static}/i32 => a2\n    return g()\n"));

    // A chain row's term walks (TermWalkWork), walks of a Type's Origin positions (OccurrenceWork), candidate steps (CandidateSteps) and the
    // proof's worklist insertions at each size, each growing linearly, and the steps at most stepsPerSlot per slot (two, G1504 design.md
    // r2.8's C4; three for the contravariant chain, O-1055 (A)); the time is printed.
    private void AssertLinearChain(int[] sizes, int stepsPerSlot, Func<int, string> program)
    {
        var rows = sizes.Select(n =>
        {
            var source = program(n);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = Carried(source);
            var metrics = CarriedMetrics(c);
            return (Slots: n, Walks: (long)c.Binding.TermWalkWork, Occurrences: (long)c.Binding.OccurrenceWork, Steps: metrics.CandidateSteps, metrics.Insertions, Ms: watch.ElapsedMilliseconds);
        }).ToArray();
        output.WriteLine($"slots {string.Join(", ", sizes)}: {string.Join(' ', rows)}");
        foreach (var work in new[] { rows.Select(static x => x.Walks).ToArray(), rows.Select(static x => x.Occurrences).ToArray(), rows.Select(static x => x.Steps).ToArray(), rows.Select(static x => x.Insertions).ToArray() })
        {
            Assert.True(MirBorrowsTest.Grows(work[..3], 2.5) && MirBorrowsTest.Grows(work[1..], 2.5), string.Join(' ', rows));
        }

        Assert.True(rows.All(x => x.Steps <= stepsPerSlot * x.Slots), string.Join(' ', rows));
    }

    // One run's work (Measured): the counters RegionSolution's measurement reads, and the time.
    private readonly record struct Work(long CandidateSteps, long RegionReads, long ValueInReads, long Requests, long Insertions, long CaseSolves, long EqualityClauses, long Ms);

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests(ITestOutputHelper output)
    {
        // SPEC 15.6.5, 15.3.6 (PLAN G922 tms; the twin of ADiamondChainOfVarDefinitionsIsReadOnce): n Borrows of one local `t` holding k
        // references, each its own finite Origin, met into one `var` that a Closure returns at its region, a fixed Origin equal to its
        // candidate (one, valid); the baseline borrows n locals once each (distinct, valid). A first Bind's allocation at n = 10, 20, 40, 80
        // is gated against the baseline's (G922-15 C5), because Meet is already quadratic on the baseline: at each doubling the one-local
        // form's total grows by no more than the baseline's, at each n it is at most the baseline's, and per doubling it is at most 3x.
        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        public void BorrowsOfOneLocalMeetLikeBorrowsOfDistinctLocals(int k)
        {
            foreach (var one in new[] { true, false })
            {
                Assert.Empty(CompilationTestHelper.RecordsAtLines(BorrowMeet(k, 80, one)));
            }

            var (same, distinct) = (ColdBytes(k, true), ColdBytes(k, false));
            var series = $"one {string.Join(", ", same)}; distinct {string.Join(", ", distinct)}";
            output.WriteLine($"k {k}, n 10, 20, 40, 80: {series}; one/distinct at 80 {100 * same[3] / distinct[3]}%");
            for (var i = 0; i < same.Length; i++)
            {
                Assert.True(same[i] <= distinct[i], series);
                Assert.True(i == 0 || (same[i] * distinct[i - 1] <= distinct[i] * same[i - 1] && same[i] <= 3 * same[i - 1]), series);
            }
        }

        // SPEC 15.3.6, 15.6.5 (PLAN G2214, G2220): A5 reads the Binders of the regions a body's view reads by value (Binding.ValueBinders: a
        // call's region fixed at its call, a region a Closure carries); a rebind's new key empties the region table's rows, so its first reads
        // solve again, and every per-call scratch of the solver is Binding's nested scratch, kept across calls and runs, so a warm rebind, its
        // MIR build and A5 allocate nothing (G2214's walk: 608 B per rebind before; G2220's fills: lr-inv-v 704 B). Labels (V):
        // - call: T's region at `pickw(p, n, .None)` has the upper bounds p and n in every case (covariant, 15.3.6) and is fixed at its call
        //   (10.8, `.None` waiting), its value `(p and n)`, which outlives m by f's premises;
        // - carried: the Closure carries v's region, whose value is a, and `v@follow` reads it while g's call holds a;
        // - lr-inv-v (RegionTableTest's, rs-6b/c1b/labels.md): the Closure carries x, whose end k reads its lower bound ha where s is owner
        //   and its upper bound u2 where s is ref (15.3.6, 8.15.2); `q0 outlives u2` proves the result (LeadsUp's meet arm, ShorterRead);
        // - lr-chain-v: x's end is u (e1) and u's is w (e2); u, a `var` region read in turn, takes w (15.3.6), so x's value is w,
        //   which q0 outlives (GatheredEnds' link);
        // - ring-c2-v (RingChoices(1, 2)): a0 lies on r's reading cycle, and its ends h0_0 and h0_1 make r's meet end read once per
        //   choice (15.3.6, 15.6.5; Choices).
        [Theory]
        [InlineData("func pickw<T>(x: T, y: T, z: Option<T>) -> T => y@move\nfunc f(p: ref/i32, n: ref/i32, m: ref/i32) -> ref{m}/i32\n    p outlives m\n    n outlives m\n    let k = pickw(p, n, .None)\n    return k\n")]
        [InlineData("func g(a: ref/i32) -> i32\n    var v = a\n    let c = func [v] () -> i32 => v@follow\n    return c()\n")]
        [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct E {origin s}\n    public let v: ref{s}/i32\n    public let call: (ref{s}/i32) -> i32\n    public init(v: ref{s}/i32, call: (ref{s}/i32) -> i32)\n        self.v = v\n        self.call = call@move\nfunc f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, y: ref/i32, u2: ref/i32) -> i32\n    s is owner or ref\n    w outlives ha\n    u2 outlives w\n    y outlives w\n    q0 outlives w\n    q0 outlives u2\n    var kk: Option<E{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let b1: Option<s{k}/ref{u2}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let d = func [h@move] (z: ref{q0}/i32) -> ref{x}/i32 => z\n    return 0\n")]
        [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f(q0: ref/i32, w: ref/i32) -> i32\n    q0 outlives w\n    var h: Option<C{origin x}> = .None\n    var hu: Option<C{origin u}> = .None\n    let e1: Option<ref{u}/ref{x}/i32> = .None\n    let e2: Option<ref{w}/ref{u}/i32> = .None\n    let d = func [h@move] (z: ref{q0}/i32) -> ref{x}/i32 => z\n    return 0\n")]
        [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f(t: ref/i32, hr: ref/i32, h0_0: ref/i32, h0_1: ref/i32) -> i32\n    hr outlives t\n    h0_0 outlives t\n    h0_1 outlives t\n    hr outlives h0_0\n    hr outlives h0_1\n    var rk: Option<C{origin r}> = .None\n    let er: Option<ref{hr}/ref{r}/i32> = .None\n    var ak0: Option<C{origin a0}> = .None\n    let m0: Option<ref{r and t}/ref{a0}/i32> = .None\n    let l0_0: Option<ref{h0_0}/ref{a0}/i32> = .None\n    let l0_1: Option<ref{h0_1}/ref{a0}/i32> = .None\n    let e: Option<ref{a0 and t}/ref{r}/i32> = .None\n    let d = func [rk@move] (z: ref{r}/i32) -> ref{t}/i32 => z\n    return 0\n")]
        public void AWarmRebindSolvesItsRegionsWithoutAllocating(string program)
        {
            var c = Carried(program + "public func main() => ()\n");
            _ = CarriedMetrics(c);
            _ = c.BuildMir();
            var metrics = c.Binding.OriginProofMetrics = new OriginProofMetrics();
            c.Binding.Bind(BindingMode.Final);
            _ = c.BuildMir();
            Assert.NotEqual(0, metrics.BinderRows);
            c.Binding.OriginProofMetrics = null;
            Assert.Equal(0, AllocationMeasurement.Measure(() =>
            {
                c.Binding.Bind(BindingMode.Final);
                _ = c.BuildMir();
            }));
        }

        // SPEC 15.3.4: a signature that declares n Origins and names each once more. A first Bind's allocation grows linearly in n, and a warm rebind, which
        // declares them again, allocates nothing.
        [Fact]
        public void TheOriginsOfOneSignatureGrowLinearly()
        {
            int[] sizes = [250, 500, 1_000];
            var compilations = new Compilation[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                var c = compilations[i] = CompilationTestHelper.Parse($"func f {{{string.Join(", ", Enumerable.Range(0, sizes[i]).Select(static x => $"origin a{x}"))}}} ({string.Join(", ", Enumerable.Range(0, sizes[i]).Select(static x => $"x{x}: ref{{a{x}}}/i32, y{x}: ref{{a{x}}}/i32"))}) -> i32 => 0\n");
                return () => c.Bind();
            });
            Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
            Assert.True(MirBorrowsTest.Grows(bytes, 2.5), string.Join(", ", bytes));
            Assert.Equal(0, AllocationMeasurement.Measure(() => compilations[0].Binding.Bind(BindingMode.Final)));
        }

        // SPEC 15.3.4: a header of 3n Names that the signature needs: n named by two inputs, n by an input's Type argument and the body, n by the result
        // alone. Whether it needs them is read in one walk of each part, so a first Bind's allocation grows linearly in n, and a warm rebind allocates nothing.
        [Fact]
        public void TheNamesOfOneHeaderGrowLinearly()
        {
            int[] sizes = [250, 500, 1_000];
            var compilations = new Compilation[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                string Each(string separator, Func<int, string> text) => string.Join(separator, Enumerable.Range(0, sizes[i]).Select(text));
                var c = compilations[i] = CompilationTestHelper.Parse($"func f {{{Each(", ", static x => $"origin a{x}, origin b{x}, origin c{x}")}}} (" +
                    $"{Each(", ", static x => $"x{x}: ref{{a{x}}}/i32, y{x}: ref{{a{x}}}/i32, z{x}: Option<ref{{b{x}}}/i32>")}) -> ({Each(", ", static x => $"Option<ref{{c{x}}}/i32>")})\n" +
                    $"{Each(string.Empty, static x => $"    let w{x}: Option<ref{{b{x}}}/i32> = .None\n")}    return $abort(\"no\")\n");
                return () => c.Bind();
            });
            Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
            Assert.True(MirBorrowsTest.Grows(bytes, 2.5), string.Join(", ", bytes));
            Assert.Equal(0, AllocationMeasurement.Measure(() => compilations[0].Binding.Bind(BindingMode.Final)));
        }

        // SPEC 15.3.4: a function whose n Constraints and body name n Origins of its signature, and one that n Constraints and the body
        // name. A first Bind's allocation grows linearly in n, and a warm rebind allocates nothing.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheOriginsOfConstraintsGrowLinearly(bool one)
        {
            int[] sizes = [50, 100, 200];
            var compilations = new Compilation[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                string Lines(Func<int, string> line) => string.Concat(Enumerable.Range(0, sizes[i]).Select(line));
                var c = compilations[i] = CompilationTestHelper.Parse(one
                    ? $"func f<T is ref{{y}}/i32{Lines(static x => $", T{x} is ref{{y}}/i32")}>(y: ref/i32) -> i32\n{Lines(static x => $"    let z{x}: ref{{y}}/i32 = y\n")}    return 0\n"
                    : $"func f<T{Lines(static x => $", T{x} is ref{{y{x}}}/i32")}>(y: i32{Lines(static x => $", y{x}: ref/i32")}) -> i32\n{Lines(static x => $"    let z{x}: ref{{y{x}}}/i32 = y{x}\n")}    return 0\n");
                return () => c.Bind();
            });
            Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
            Assert.True(MirBorrowsTest.Grows(bytes, 2.5), string.Join(", ", bytes));
            Assert.Equal(0, AllocationMeasurement.Measure(() => compilations[0].Binding.Bind(BindingMode.Final)));
        }

        // SPEC 15.2.2, 15.3.4 (DECISIONS Q49 (b)): a function with n Constraints that name an Origin which its lines make another (two Origins, or a cycle of n
        // that names each once): the one step that gives the declaration's Types and Constraints the value (RewriteDeclaredTypes). A first Bind's allocation
        // grows linearly in n, and a warm rebind allocates nothing.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheConstraintsOfEqualOriginsGrowLinearly(bool cycle)
        {
            int[] sizes = [50, 100, 200];
            var compilations = new Compilation[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                string Each(Func<int, string> text) => string.Concat(Enumerable.Range(0, sizes[i]).Select(text));
                var c = compilations[i] = CompilationTestHelper.Parse(cycle
                    ? $"func f<T{Each(static x => $", T{x} is ref{{y{x}}}/i32")}>(t: T{Each(static x => $", y{x}: ref/i32")}) -> i32\n{Each(x => $"    y{x} outlives y{(x + 1) % sizes[i]}\n")}    return 0\n"
                    : $"func f<T{Each(static x => $", T{x} is ref{{z}}/i32")}>(t: T, y: ref/i32, z: ref/i32) -> i32\n    y outlives z\n    z outlives y\n    return 0\n");
                return () => c.Bind();
            });
            Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
            Assert.True(MirBorrowsTest.Grows(bytes, 2.5), string.Join(", ", bytes));
            Assert.Equal(0, AllocationMeasurement.Measure(() => compilations[0].Binding.Bind(BindingMode.Final)));
        }

        // SPEC 15.3.6, 8.15.2: jb's call is solved in each of the eight Semantics cases of its three binders (OwnRegionBinders; valid); a warm rebind solves it again and allocates nothing.
        [Fact]
        public void AWarmRebindOfACallSolvedByCaseAllocatesNothing()
        {
            var c = Carried(OwnRegionBinders(3, "owner or ref"));
            Assert.NotEqual(0, CarriedMetrics(c).Requests);
            Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        }

        // SPEC 14.9.2 steps 2-3, 15.3.6: j's region over those of a waited Case and of the join in it, each valued at its own place's end, and one more bound of
        // a place's region (Binding.AsksPlace), which its value proves; a warm rebind and its MIR build allocate nothing.
        [Fact]
        public void AWarmRebindOfPlacesRegionsAllocatesNothing()
        {
            var c = Carried("struct E {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
                "func tell {origin m} (e: Option<E{m}>, x: ref{m}/i32) -> i32 => 1\nfunc swe {origin m} (o: uniq/E{m}, g: E{m}) -> i32 => 1\n" +
                "func f {origin p} (o: Option<E{p}>, b: E, d: E, x: ref/i32, c: bool) -> i32\n    x outlives p\n    x outlives b.s\n    x outlives d.s\n" +
                "    let j = if c => o@move else => .Some(if c => b@move else => d@move)\n    return tell(j@move, x)\n" +
                "func g(a: E, b: E, h: E, c: bool) -> i32\n    a.s outlives b.s\n    a.s outlives h.s\n" +
                "    return swe((if c => a@move else => b@move)@uniq, h@move)\npublic func main() => ()\n");
            Assert.NotEqual(0, CarriedMetrics(c).Requests);
            _ = c.BuildMir();
            Assert.Equal(0, AllocationMeasurement.Measure(() =>
            {
                c.Binding.Bind(BindingMode.Final);
                _ = c.BuildMir();
            }));
        }

        // A first Bind's allocation of BorrowMeet at n = 10, 20, 40, 80.
        private static long[] ColdBytes(int k, bool one)
        {
            int[] sizes = [10, 20, 40, 80];
            var compilations = new Compilation[sizes.Length];
            var bytes = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                var c = compilations[i] = CompilationTestHelper.Parse(BorrowMeet(k, sizes[i], one));
                return () => c.Bind();
            });
            Assert.All(compilations, static c => Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c)));
            return bytes;
        }

        // `u` met over n Borrows, of `t` n times (one) or of t1 ... tn once each, each local p or a k-tuple of p, returned by a Closure
        // whose result writes the stored layers at p (omitted, a Closure's shared result layer would be `static`, SPEC 15.4.3).
        private static string BorrowMeet(int k, int n, bool one)
        {
            var result = $"ref{{u}}/({string.Join(", ", Enumerable.Repeat("ref{p}/i32", k))})";
            var value = k == 1 ? "p" : $"({string.Join(", ", Enumerable.Repeat("p", k))})";
            string Name(int i) => one ? "t" : $"t{i}";
            var locals = one ? $"    let t = {value}\n" : string.Concat(Enumerable.Range(1, n).Select(i => $"    let t{i} = {value}\n"));
            return "func f(p: ref/i32)\n" + locals + $"    var u = {Name(1)}@ref\n" +
                string.Concat(Enumerable.Range(2, n - 1).Select(i => $"    u = {Name(i)}@ref\n")) +
                $"    let c = func [u] () -> {result} => u\n    let v = c()\npublic func main() => ()\n";
        }
    }
}
