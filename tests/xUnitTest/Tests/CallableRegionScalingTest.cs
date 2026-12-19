// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

public class CallableRegionScalingTest(ITestOutputHelper output)
{
    // AMeetsValuelessPartsAreReadWithinTheirCases' two premises that make `b == d` (i3-na2-inv-v's w1 and w2).
    private const string Premises = "w1: ref/(ref/i32 during b) during d, w2: ref/(ref/i32 during d) during b";

    public static TheoryData<string, int> Workloads => new()
    {
        { "candidates", 4 }, { "candidates", 8 }, { "candidates", 16 },
        { "results", 4 }, { "results", 8 }, { "results", 16 },
        { "regions", 4 }, { "regions", 8 }, { "regions", 16 },
        { "fixed-calls", 4 }, { "fixed-calls", 8 }, { "fixed-calls", 16 },
        { "fixed-roots", 4 }, { "fixed-roots", 8 }, { "fixed-roots", 16 },
        { "fixed-joins", 4 }, { "fixed-joins", 8 }, { "fixed-joins", 16 },
    };

    [Theory]
    [MemberData(nameof(Workloads))]
    public void GrowingPlansPreserveBehavior(string axis, int count)
        => ScalarEmissionTest.EmitFixture($"CallableRegionScaling{axis}{count}", VerificationWorkloads.CallableRegions(axis, count), string.Empty);

    [Theory]
    [MemberData(nameof(Workloads))]
    [Trait("Purpose", "Allocation")]
    public void GrowingPlansReuseBoundedStorage(string axis, int count)
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.CallableRegions(axis, count));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // R6-check H8c D8 (H8a OQ2): A5's work and Loan-set bytes (A3 6.2's ν) on each axis at N = 16, 32, 64 grow within the axis's bound.
    // Work: A3 6.3's dense terms "(ended points) × holders" (over E8's held slots, MirBorrows.Solve) and "accesses × live nodes" with
    // the factor 5 of the dense rows of MirBorrowsTest.TheWorkScalesWithTheProgram, where N holders live across N writes, StorageLives
    // and StorageDeads or N references are read at the end; linear (2) on results. Bytes: linear on every axis. candidates has no MIR
    // term and no row: its N Callable constraints are Binding's, and A5's work and bytes, the MIR size and the cold analysis are constant
    // over N.
    [Theory]
    [InlineData("results", 2)]
    [InlineData("regions", 5)]
    [InlineData("fixed-calls", 5)]
    [InlineData("fixed-roots", 5)]
    [InlineData("fixed-joins", 5)]
    public void EachAxisScalesWithinItsBound(string axis, double factor)
        => WorkScales(output, Sizes(axis), factor);

    // Z5-F and Z5-R1 (Z5-F's review N3, Z5-R1's design section 7): A5's work and Loan-set bytes on a chain of n Copies of a borrow of a
    // layer's enclosing Place, each read through right after it is made, at n = 64, 128, 256 (the read carries its layer only since raw C
    // A3a): linear.
    [Fact]
    public void PlacedReadsAreLinearInACopyChain()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.LentChain)], 2);

    // G1301 U1 (its design section 5, scaling row 1; the Middle's ruling U2 item 15): A5's work and Loan-set bytes on a local stored
    // n + 1 times, read through after each later store, at n = 64, 128, 256. The key's span is made once (Lender's memo) and the
    // Place's row once, and each read selects its entries by walking its parents, the smaller side (one Loan: a complete replacement
    // ends the old ones). The program's n Loans of b.pair give the work a dense term, so it keeps the factor 5 of the dense rows
    // (measured: 17,798, 34,121, 67,151; on U1b1, every read Unplaced, 16,384, 31,299, 61,513: the same n²/64 term, so the forks and
    // rows add about 22 work per read, linear); the bytes are linear.
    [Fact]
    public void StoredReadsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.StoredChain)], 5);

    // G1301 U1 (its design section 5, scaling row 7): A5's work and Loan-set bytes on n locals, each a Copy of a hub stored n times that
    // a branch may replace, read after the join, at n = 64, 128, 256: each local's key shares the hub's span by reference, and its
    // Place's row lists the hub's n candidates, a dense term, so it keeps the factor 5 of the dense rows.
    [Fact]
    public void ForksThroughAHubScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.StoredHub)], 5);

    // G1301 U1d (its design section 5, scaling row 3; Revision 2b N2; ruling U2 item 17): A5's work and Loan-set bytes on an n-member
    // store cycle read at each member, at n = 64, 128, 256: the members join one span (b's store and the cycle's open candidate), made
    // once on the cycle stack, so each read reads it once, where unmemoized members are quadratic. The work carries the base's dense term
    // (measured: 57,632, 176,146, 601,334; on 7b27dcb193, 59,457, 187,955, 657,687: U1d's growth at or under the base's), so it keeps
    // the factor 5 of the dense rows; the bytes are linear (the cycle stack's frames add a linear term).
    [Fact]
    public void StoreCyclesScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.StoredCycle)], 5);

    // G1301 U1c (its design section 5, scaling row 2; the Middle's ruling U2 item 16): A5's work and Loan-set bytes on an n-long
    // Ref-Deref chain read at each depth, at n = 64, 128, 256: each p_k's key continues past q_k's Deref (`*(&P)` is P) to p_(k-1)'s and
    // takes its span, so each read reads one. The work carries the base's dense term (measured: 50,561, 166,084, 596,810; on be3e000848,
    // every read open, 50,294, 165,561, 595,775: the same growth within 1%), so it keeps the factor 5 of the dense rows; U1c adds a
    // linear term; the bytes are linear.
    [Fact]
    public void RefDerefChainsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.RefDerefChain)], 5);

    // G1301 U1c (its design section 5, scaling row 4; Revision 2c B1; ruling U2 item 16): A5's work and Loan-set bytes on an n-long chain
    // of fixed arrays, each of its predecessor's element at a runtime index, at n = 64, 128, 256: each element key forks over its operands
    // once (a key), where walks without keys are 2^n. The work carries the base's dense term (measured: 57,958, 157,199, 486,241; on
    // be3e000848, the read open, 57,111, 155,584, 483,090), so it keeps the factor 5 of the dense rows; U1c adds a linear term.
    [Fact]
    public void IndexChainsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.IndexChain)], 5);

    // G1301 U1c (its design section 5, scaling row 5; Revision 2c B1; ruling U2 item 16): A5's work and Loan-set bytes on an n-long chain
    // of Tuples, each stored twice from its predecessor's element, at n = 64, 128, 256: each element key forks over its stores once, where
    // walks without keys are 2^n. It guards U1b2's forks, which U1c leaves unchanged (measured: 30,773, 69,372, 175,370 on both), and
    // keeps the factor 5 of the dense rows for the base's dense term.
    [Fact]
    public void TupleChainsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.TupleChain)], 5);

    // G1301 U1c (its design section 5, scaling row 6; Revision 2c B2; ruling U2 item 16): A5's work and Loan-set bytes on n nested structs,
    // each level a Reborrow of one of two fields, at n = 4, 8, 16 (S1 holds 2^(n-1) Packets): each span holds at most two frontiers, where
    // whole runs are 2^n. It guards U1b2's frontiers, which U1c leaves unchanged (measured: 3,153, 5,001, 8,793 on both), and keeps the
    // factor 5 of the dense rows for the base's dense term.
    [Fact]
    public void NestedStructReborrowsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 4, 8, 16 }.Select(MirBorrowsTest.NestedStructs)], 5);

    // G1301 C (its design section 7; the review's N3): A5's work and Loan-set bytes on n reads, each through a call's result made from a
    // borrow of b.pair right before it, at n = 64, 128, 256 (the read carries its layer only since raw C A3a). The chain's n Loans of
    // b.pair give the work a dense term, so it keeps the factor 5 of the dense rows; the bytes are linear.
    [Fact]
    public void UnplacedReadsScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.UnplacedChain)], 5);

    // Z5-R2 (its design section 6): A5's work and Loan-set bytes on a chain of n Copies of a layer's enclosing Place through no
    // dereference, each used right after it is made, at n = 64, 128, 256 (each Copy carries its layer only since raw C A3a): the work has
    // a dense term, so it keeps the factor 5 of the dense rows; the bytes are linear.
    [Fact]
    public void EnclosingCopiesScaleWithTheDenseTerm()
        => WorkScales(output, [.. new[] { 64, 128, 256 }.Select(MirBorrowsTest.EnclosingCopyChain)], 5);

    // Z5-R2 (its design section 6): A5's work and Loan-set bytes on a Field enclosing a layer k Tuples deep, read whole and used through
    // its k steps, at k = 16, 32, 64: within O(k²), the base's order (the per-prefix own-step walk went with raw C A3a).
    [Fact]
    public void ADeepEnclosingReadIsWithinItsWalk()
        => WorkScales(output, [.. new[] { 16, 32, 64 }.Select(MirBorrowsTest.DeepEnclosingRead)], 4);

    // RP8 (PLAN G492-a (iii); J1, the owner's O-264 Q5 (a), O-286 (a)): a comparison's proof reads the recorded bounds of each region it
    // names, each node and bound once (O(N + B) per request), so k chained `var` locals, each with a later store, and m comparisons over
    // the last one bind with premise work linear in m * k: (8, 8), (64, 8), (8, 64), (64, 64), within 1.5 times linear.
    [Fact]
    public void ComparisonsOverChainedRegionsScaleLinearly()
    {
        long[] work = [.. new[] { (8, 8), (64, 8), (8, 64), (64, 64) }.Select(static x => PremiseWork(ChainedComparisons(x.Item1, x.Item2)))];
        output.WriteLine($"premise work {string.Join(", ", work)}");
        Assert.True(work[1] <= 12 * work[0] && work[2] <= 12 * work[0] && work[3] <= 96 * work[0], $"premise work {string.Join(", ", work)}");
    }

    // PLAN G1082 (R7-O1 e; SPEC 15.3.7, 15.6.1): an anonymous function compared with a required signature of n inputs `ref/U` proves
    // each input well formed from that signature's own well-formedness; the comparison's requests share one premise environment of its
    // use and comparison, built once, so the premise work done (edges written, closure insertions and activations) grows linearly in n
    // at n = 32, 64, 128 (within 2.25x per doubling) with one environment, where each request rebuilt all 2n premises (4,224, 16,640,
    // 66,048). OriginProofMetrics' Nodes and Edges sum each closure's whole graph, so they are not this measure.
    [Fact]
    public void ALiteralsComparisonOverManyInputsScales()
    {
        var measured = new[] { 32, 64, 128 }.Select(static n =>
        {
            var inputs = string.Join(", ", Enumerable.Repeat("ref/U", n));
            var named = string.Join(", ", Enumerable.Range(1, n).Select(static i => $"y{i}: ref/U"));
            var metrics = Metrics("struct U {a}\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n" +
                $"    let c: ({inputs}) -> i32 = func [] ({named}) -> i32 => 0\n    return 0\npublic func main() => ()\n");
            return (Work: metrics.WrittenEdges + metrics.Insertions + metrics.Activations, metrics.Environments);
        }).ToArray();
        output.WriteLine($"premise work {string.Join(", ", measured)}");
        Assert.True(measured[1].Work <= 2.25 * measured[0].Work && measured[2].Work <= 2.25 * measured[1].Work, $"premise work {string.Join(", ", measured)}");
        Assert.All(measured, x => Assert.Equal(measured[0].Environments, x.Environments));
    }

    // PLAN G1082 (C-519 IC1; SPEC 15.3.7): an input of Function Type is compared in a nested comparison, whose requests also assume the
    // enclosing required signature's well-formedness; nested comparisons at one use with the same required signature and the same
    // enclosing ones level by level share one environment, so on n inputs alternating `ref/U` and a Function Type (nested once, or twice)
    // the premise work grows linearly at n = 8, 16, 32 (within 2.25x per doubling) with the environments built constant, where each
    // nested comparison rebuilt the enclosing signature's n/2 premises.
    [Theory]
    [InlineData("(ref/(ref/i64 during p) during z) -> i32")]
    [InlineData("((ref/(ref/i64 during p) during z) -> i32) -> i32")]
    public void NestedComparisonsOverManyInputsScale(string function)
    {
        var measured = new[] { 8, 16, 32 }.Select(n =>
        {
            var inputs = string.Join(", ", Enumerable.Repeat($"ref/U, {function}", n / 2));
            var named = string.Join(", ", Enumerable.Range(1, n / 2).Select(i => $"y{i}: ref/U, f{i}: {function}"));
            var metrics = Metrics("struct U {a}\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\n" +
                $"func k(p: ref/i64) -> i32\n    let x = p\n    let z = x@ref\n    let c: ({inputs}) -> i32 = func [] ({named}) -> i32 => 0\n    return 0\npublic func main() => ()\n");
            return (Work: metrics.WrittenEdges + metrics.Insertions + metrics.Activations, metrics.Environments);
        }).ToArray();
        output.WriteLine($"premise work {string.Join(", ", measured)}");
        Assert.True(measured[1].Work <= 2.25 * measured[0].Work && measured[2].Work <= 2.25 * measured[1].Work, $"premise work {string.Join(", ", measured)}");
        Assert.All(measured, x => Assert.Equal(measured[0].Environments, x.Environments));
    }

    // PLAN G1801 (DECISIONS R7-M249, R7-M251): a pair-binder Closure's omitted result is a Tuple of m Closures, each naming the body's
    // `var` region r at its input in a distinct part (`ref/[k of i32] during r`, or invariantly `uniq/(ref/[k of i32] during r)`), at m =
    // 16, 32, 64 (V: under `origin o outlives static` r is `static` in every case, its value at its weakest case, so the published input
    // Origin is `static`; g is unused; without the premise r is `static` or `o` by case, the located limit since R7-M251). Resolve reads
    // r's position once per root (PositionOf's memo: one OccurrenceOf walk of the root), so OccurrenceWork grows linearly in m, where a
    // walk per part is quadratic. PositionValue's memo of the weakest values and OneValueAbove's proofs has no counter, so this row does
    // not guard it. With `(r and o)` at every input, the m occurrences join one meet's group (MeetPosition.Join; R7-M254). A body with no
    // pair binder (`pair` false) is read the same way: its one case can have two ends (PLAN G1961).
    [Theory]
    [InlineData("ref/[{0} of i32] during r", true)]
    [InlineData("uniq/(ref/[{0} of i32] during r)", true)]
    [InlineData("ref/[{0} of i32] during (r and o)", true)]
    [InlineData("ref/[{0} of i32] during r", false)]
    [InlineData("uniq/(ref/[{0} of i32] during r)", false)]
    public void APublishedRegionsPositionIsWalkedOncePerRoot(string slot, bool pair)
    {
        var work = new[] { 16, 32, 64 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        output.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= 2.3 * (work[1] - work[0]), text);

        int Work(int m)
        {
            var closures = string.Join(", ", Enumerable.Range(1, m).Select(k => $"func [] (z: {string.Format(slot, k)}) -> i32 => 0"));
            var c = MirBuildTest.Compile(!pair
                ? $"func k(p: ref/i32 during static) -> i32\n    let f = func [p] ()\n        var r = p\n        return ({closures})\n    let g = f()\n    return 0\n\npublic func main() => ()\n"
                : "func k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    origin o outlives static\n" +
                "    let f = func [p] (x2: s/T during o)\n        var r = p\n        let c = func [r] (y: s/T during r) -> i32 => 0\n" +
                $"        r = p\n        let e = c(x2@move)\n        return ({closures})\n    let g = f(x@move)\n    return 0\n\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete && c.Binding.Issues.Count == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OccurrenceWork;
        }
    }

    // PLAN G1982 (SPEC 15.8.2): a Closure's omitted result is a Tuple of m Options, at m = 16, 32, 64, that name regions of the body without a
    // value: one region at every part, or m of them, related in a chain, so that they share one parameter (V: `s` is covariant; g is unused).
    // The publication reads a region's variance once, whatever parts name it (NameResultRegions: one walk of the root each), so OccurrenceWork
    // grows linearly in m for one region, and as the m walks of a root of m parts, which a value's position reads too, for m.
    [Theory]
    [InlineData(false, 2.3)]
    [InlineData(true, 4.6)]
    public void APublishedRegionWithoutAValueIsReadOncePerRoot(bool many, double factor)
    {
        var work = new[] { 16, 32, 64 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        output.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= factor * (work[1] - work[0]), text);

        int Work(int m)
        {
            var regions = string.Concat(Enumerable.Range(0, many ? m : 1).Select(k => $"        var t{k} = mv()\n" +
                (k == 0 ? string.Empty : $"        let e{k}: Option<ref/(ref/i32 during t{k - 1}.s) during t{k}.s> = .None\n")));
            var values = string.Concat(Enumerable.Range(0, m).Select(k => $"        let o{k}: Option<ref/[{k + 1} of i32] during t{(many ? k : 0)}.s> = .None\n"));
            var c = MirBuildTest.Compile(
                "struct V {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mv() -> V during q => V.init()\nfunc k() -> i32\n" +
                $"    let f = func [] ()\n{regions}{values}        return ({string.Join(", ", Enumerable.Range(0, m).Select(static k => $"o{k}"))})\n    let g = f()\n    return 0\n\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete && c.Binding.Issues.Count == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OccurrenceWork;
        }
    }

    // PLAN G1801 (14) (DECISIONS R7-M254): one callback input whose Origin is the meet of n `var` regions, at n = 16, 32, 64 (V: under
    // `origin o outlives static` each region is `static` in every case, so the meet is one Origin; g is unused). Each region's position is
    // one walk of the root, its Closure argument through the signature (one meet group), so OccurrenceWork grows linearly in n. MeetAt's
    // n reads of the meet share one memoized PositionValue (positionReads: the meet and its weakest cases), but each first checks the n
    // regions for an answer (NoAnswer, before the memo): O(n^2), which has no counter, so this row does not guard it.
    [Fact]
    public void AMeetOfManyRegionsIsWalkedOncePerRegion()
    {
        var work = new[] { 16, 32, 64 }.Select(Work).ToArray();
        var text = string.Join(' ', work);
        output.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= 2.3 * (work[1] - work[0]), text);

        int Work(int n)
        {
            var regions = string.Concat(Enumerable.Range(1, n).Select(k => $"        var r{k} = p\n        r{k} = p\n"));
            var meet = string.Join(" and ", Enumerable.Range(1, n).Select(k => $"r{k}"));
            var c = MirBuildTest.Compile("func k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    origin o outlives static\n" +
                $"    let f = func [p] (x2: s/T during o)\n{regions}        let c = func [r1] (y: s/T during r1) -> i32 => 0\n        let e = c(x2@move)\n" +
                $"        return func [] (z: ref/i32 during ({meet})) -> i32 => 0\n    let g = f(x@move)\n" +
                "    return 0\n\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete && c.Binding.Issues.Count == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OccurrenceWork;
        }
    }

    // PLAN G1801 (3) (DECISIONS R7-M280): a callback input naming a call's open region r of n sources, half under the binder s, during
    // b1..bh, and half under t, during d1..dh, at n = 8, 16, 32, 64 (V: each is `b1` by the clauses, so r is one Origin in every case that
    // gives it a value; g is unused). r has no value in its weakest case, where neither borrows, so PositionValue reads the two cases above
    // it (AboveCases), each proving the n/2 entries absent there once (OneValueAbove): k = 2 at every n, so the proof requests grow
    // linearly in n. O-757 C1's owned atom adds a second conditional entry to r, so its `let` is the located limit (F-C's kind): a named
    // loss, owner O-877 (4), regained by RegionSolution's per-case value; the counters are read beside it.
    [Fact]
    public void AValuelessCasesEntriesAreProvenOncePerCaseAbove()
    {
        var work = new[] { 8, 16, 32, 64 }.Select(static n => Metrics(Sources(n / 2), 1).Entries).ToArray();
        var text = string.Join(' ', work);
        output.WriteLine(text);
        Assert.True(work[0] < work[1] && work[2] - work[1] <= 2.3 * (work[1] - work[0]) && work[3] - work[2] <= 2.3 * (work[2] - work[1]), text);

        static string Sources(int h)
        {
            string Each(Func<int, string> s, Func<int, string> t) => string.Join(", ", Enumerable.Range(1, h).Select(s).Concat(Enumerable.Range(1, h).Select(t)));
            return $"func mk<s2/U, t2/V>({Each(static i => $"x{i}: Option<s2/U during q>", static i => $"y{i}: Option<t2/V during q>")}) -> ref/i32 during q\n" +
                "    s2 is owner or ref\n    t2 is owner or ref\n    return $abort(\"no\")\n" +
                $"func k<s/T, t/U>({Each(static i => $"x{i}: s/T during b{i}", static i => $"y{i}: t/U during d{i}")}) -> i32\n    s is owner or ref\n" +
                $"    t is owner or ref\n{string.Concat(Enumerable.Range(1, h).Select(static i => (i > 1 ? $"    origin b{i} == b1\n" : string.Empty) + $"    origin d{i} == b1\n"))}" +
                $"    let c = func ({Each(static i => $"a{i}: s/T during b{i}", static i => $"c{i}: t/U during d{i}")})\n" +
                $"        let r = mk<s/T, t/U>({Each(static i => $".Some(a{i}@move)", static i => $".Some(c{i}@move)")})\n" +
                $"        return func [] (z: ref/i32 during r) -> i32 => 0\n    let g = c({Each(static i => $"x{i}@move", static i => $"y{i}@move")})\n" +
                "    return 0\n\npublic func main() => ()\n";
        }
    }

    // PLAN G1801 (3) (DECISIONS R7-M280; design C1's meet axis): a callback input naming `(r1 and r2)`, two call regions whose sources lie
    // under disjoint binders, r1's under s1..sm during b and r2's under t1..tm during d, at m = 1, 2, 3 (2m binders, within CaseBound; V:
    // w1 and w2 make `b == d`). Above expands only the part with no value at a case, so PositionValue reads
    // k = (m + 1)^2 cases (the weakest, the m cases of each part above it, and the m^2 above those), each proving at most 2m entries absent
    // once; SameIn runs at most k^2 times. So the proof requests grow at most as k^2 from one m to the next: within (16 / 9)^2 from m = 2
    // to 3. From m = 2, O-757 C1's owned atom makes r1's and r2's `let` the located limit (F-C's kind): a named loss, owner O-877 (4),
    // regained by RegionSolution's per-case value; the counters are read beside them.
    [Fact]
    public void AMeetsValuelessPartsAreReadWithinTheirCases()
    {
        var work = new[] { 1, 2, 3 }.Select(static m => Metrics(Source(m), m == 1 ? 0 : 2).Entries).ToArray();
        var text = string.Join(' ', work);
        output.WriteLine(text);
        Assert.True(work[0] < work[1] && work[1] < work[2] && work[2] <= (16.0 / 9) * (16.0 / 9) * work[1], text);

        static string Source(int m)
        {
            string Each(Func<int, string> s) => string.Join(", ", Enumerable.Range(1, m).Select(s));
            var binders = $"{Each(static i => $"s{i}/T{i}")}, {Each(static i => $"t{i}/U{i}")}";
            var clauses = string.Concat(Enumerable.Range(1, m).Select(static i => $"    s{i} is owner or ref\n    t{i} is owner or ref\n"));
            return $"func mk<{Each(static i => $"s{i}/V{i}")}>({Each(static i => $"x{i}: Option<s{i}/V{i} during q>")}) -> ref/i32 during q\n" +
                string.Concat(Enumerable.Range(1, m).Select(static i => $"    s{i} is owner or ref\n")) + "    return $abort(\"no\")\n" +
                $"func k<{binders}>({Premises}, {Each(static i => $"x{i}: s{i}/T{i} during b")}, {Each(static i => $"y{i}: t{i}/U{i} during d")}) -> i32\n{clauses}" +
                $"    let c = func ({Each(static i => $"a{i}: s{i}/T{i} during b")}, {Each(static i => $"c{i}: t{i}/U{i} during d")})\n" +
                $"        let r1 = mk<{Each(static i => $"s{i}/T{i}")}>({Each(static i => $".Some(a{i}@move)")})\n" +
                $"        let r2 = mk<{Each(static i => $"t{i}/U{i}")}>({Each(static i => $".Some(c{i}@move)")})\n" +
                $"        return func [] (z: ref/i32 during (r1 and r2)) -> i32 => 0\n" +
                $"    let g = c({Each(static i => $"x{i}@move")}, {Each(static i => $"y{i}@move")})\n    return 0\n\npublic func main() => ()\n";
        }
    }

    // A5's work and Loan-set bytes on three sizes of a workload, each double the one before, without a Loan problem
    // (MirBorrowsTest.Measured): the work grows within the factor, the bytes linearly (MirBorrowsTest.Grows).
    internal static void WorkScales(ITestOutputHelper output, string[] sources, double factor)
    {
        var measured = sources.Select(MirBorrowsTest.Measured).ToArray();
        long[] work = [.. measured.Select(static x => x.Work)];
        long[] bytes = [.. measured.Select(static x => x.Bytes)];
        output.WriteLine($"work {string.Join(", ", work)}; bytes {string.Join(", ", bytes)}");
        Assert.True(MirBorrowsTest.Grows(work, factor), $"work {string.Join(", ", work)}");
        Assert.True(MirBorrowsTest.Grows(bytes, 2), $"bytes {string.Join(", ", bytes)}");
    }

    // The cold Analyze of three sizes of a workload, each double the one before, bound with its startup checked outside the window:
    // each verifies, and the allocation grows within the factor (V16: a[2] - a[1] <= factor (a[1] - a[0]); 3 is linear).
    internal static void ColdAnalysisScales(ITestOutputHelper output, string[] sources, double factor)
    {
        var compilations = new Compilation[sources.Length];
        var allocated = AllocationMeasurement.MeasureSeries(sources.Length, i =>
        {
            var c = compilations[i] = MirBuildTest.Compile(sources[i]);
            return () => c.Analyze();
        });
        output.WriteLine($"cold analysis allocation {string.Join(", ", allocated)}");
        Assert.All(compilations, static c => Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c)));
        Assert.True(allocated[2] - allocated[1] <= factor * (allocated[1] - allocated[0]), $"cold analysis allocation {string.Join(", ", allocated)}");
    }

    // The valid workload: `var x1 = p`, `x1 = q`, `var x2 = x1`, `x2 = q`, ..., then m comparisons `(ref/i64 during xk) -> ref/i64 during p`
    // of a Function Item, each the body's rows (SPEC 15.6.1, 15.6.5), under `origin q outlives p`.
    internal static string ChainedComparisons(int k, int m)
        => "func idf(w: ref/i64 during a) -> ref/i64 during a => w\nfunc outer(p: ref/i64, q: ref/i64) -> i32\n    origin q outlives p\n    var x1 = p\n    x1 = q\n" +
            string.Concat(Enumerable.Range(2, k - 1).Select(static i => $"    var x{i} = x{i - 1}\n    x{i} = q\n")) +
            string.Concat(Enumerable.Range(1, m).Select(i => $"    let f{i}: (ref/i64 during x{k}) -> ref/i64 during p = idf\n")) + "    return 0\npublic func main() => ()\n";

    private static string[] Sizes(string axis) => [.. new[] { 16, 32, 64 }.Select(n => VerificationWorkloads.CallableRegions(axis, n))];

    // The premise closures' nodes, edges and worklist insertions of one binding of a valid source.
    private static long PremiseWork(string source)
    {
        var metrics = Metrics(source);
        return metrics.Nodes + metrics.Edges + metrics.Insertions;
    }

    // The Origin proof counters of one binding of a source, valid but for `limits` located limits (Unsupported_Kd).
    private static OriginProofMetrics Metrics(string source, int limits = 0)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", source));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        Assert.Equal(Enumerable.Repeat(DiagnosticCode.Unsupported_Kd, limits), c.Binding.Issues.Select(static x => x.Code));
        return metrics;
    }

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests(ITestOutputHelper output)
    {
        // V16: the cold analysis's allocation on each axis at N = 16, 32, 64 grows linearly (3), fixed-roots since a shorter meet's operand
        // edges form once per class (MirOrigins.Relate), fixed-joins since its ended sets lie apart from every holder's, so their Removes
        // make no memo entry (MirLoanSets.Remove, PLAN G768), and an ending visits only E8's held slots (MirBorrows.Solve), so its Work
        // keeps (ended points) × held slots, not A3 6.3's "(ended points) × holders".
        [Theory]
        [InlineData("results", 3)]
        [InlineData("regions", 3)]
        [InlineData("fixed-calls", 3)]
        [InlineData("fixed-roots", 3)]
        [InlineData("fixed-joins", 3)]
        public void TheColdAnalysisScalesWithinItsBound(string axis, double factor)
            => ColdAnalysisScales(output, Sizes(axis), factor);

        // PLAN G768 (V16): N chained borrows (`let a_k = a_(k-1)@ref`) end each borrowed local's Loan at its StorageLive, write and
        // StorageDead in every held slot (E8's, MirBorrows.Solve: each a_k holds a Loan, so all of them), whose sets all lie apart from it,
        // so an apart Remove makes no memo entry (MirLoanSets.Remove) and the cold analysis allocates linearly in N (the memo held one entry
        // per distinct holder set and ended set, N(N + 1)/2).
        [Fact]
        public void TheColdAnalysisOfABorrowChainAllocatesLinearly()
            => ColdAnalysisScales(output, [.. new[] { 128, 256, 512 }.Select(BorrowChain)], 3);

        // RP8 (PLAN G492-a (iii)): a warm rebind of comparisons over chained regions allocates nothing (the row sink is one reused list).
        [Fact]
        public void WarmComparisonsOverChainedRegionsAllocateNothing()
        {
            var c = MinimalEmissionTest.Analyze(ChainedComparisons(8, 8));
            Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
            var valid = true;
            Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
            Assert.True(valid, MinimalEmissionTest.Describe(c));
        }

        // A body of N chained borrows, each a reference to the one before: a_k is ref^k/i32 (SPEC 10.2's explicit acquisition of a
        // reference slot).
        private static string BorrowChain(int n)
            => "func f() -> i32\n    let a0: i32 = 1\n" + string.Concat(Enumerable.Range(1, n).Select(static k => $"    let a{k} = a{k - 1}@ref\n")) +
                "    return 0\npublic func main() => ()\n";
    }
}
