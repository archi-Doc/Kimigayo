// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G272, the shared acceptance rows (problem statement r2 §3; the owner's 「G272: (1)」): a part past MirTypes' walk bound
/// of 32 gives one <c>OwnershipDepthLimit_Kd</c> record (an Error of category Resource, SPEC 23.1.1, IMPL 21.3.2) where a check's
/// verdict rests on it, no Language record, and no record where no check rests on it. One theory per rule, over A5's forms; the
/// TypeDagScalingTest and MirEffectsTest partials hold the rows of their own programs and A4's. Each row reads the MIR records of
/// module 0 as the first line of the subject and the code.</summary>
public sealed partial class MirBorrowsTest
{
    /// <summary>The owner's code of the limit record, by its text: dev declares no such code, so these rows compile there and fail.</summary>
    internal const string DepthLimit = "OwnershipDepthLimit_Kd";

    // The by-value stores of the at-return rows (problem r2's a6-own): a buffer with a drop (OwnStepShapes' Store), one beside a growing
    // Nest<i32>, whose destruction passes the walk's bound, one beside an Array, and one beside an integer.
    private const string DepthStores = """
        struct DeepStore
            internal var data: raw/i32 during self
            internal var n: Nest<i32>
            public init()
                unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)
                self.n = Nest<i32>.init(value: 1)
        struct ArrStore
            internal var data: raw/i32 during self
            internal var n: Array<i32> = []
            public init()
                unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)
        struct FlatStore
            internal var data: raw/i32 during self
            internal var n: i32
            public init()
                unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)
                self.n = 1
        func shallowAtReturn(s: Store) -> raw/i32 => s.data
        func flatAtReturn(s: FlatStore) -> raw/i32 => s.data
        func arrAtReturn(s: ArrStore) -> raw/i32 => s.data
        func deepAtReturn(s: DeepStore) -> raw/i32 => s.data

        """;

    // SPEC 8.15.3, IMPL 21.3.2 (R8-A1d): owning iteration's storage-height bound, one operation per program: the last accepted depth of an Array's
    // and a fixed array's nest, and one deeper A5's located OwnershipDepthLimit_Kd alone (R7-T1: the instance collector reads no storage
    // verdict, so its Unsupported_Kd beside it goes). An exceeded limit is no invalid program; the bound is where the compiler-supplied
    // boundary held it. A fixed array's owning iterator is its loop's (SPEC 22.1: its entry is no member; PLAN G776-b).
    [Theory]
    [InlineData("    for x in a@move\n        Console.writeLine(\"x\")\n", false, 61, 3)]
    [InlineData("    var it = a@move.intoIterator()\n    _ = it.next()\n", false, 61, 4)]
    [InlineData("    var it = a@move.intoIterator()\n    Console.writeLine(\"x\")\n", false, 62, 3)]
    [InlineData("    for x in a@move\n        Console.writeLine(\"x\")\n", true, 60, 3)]
    public void OwningIterationsBoundIsLocated(string operation, bool inline, int last, int line)
    {
        Assert.Empty(DiagnosticCorpus.Check(Program(last)).Diagnostics);
        var source = Program(last + 1);
        var rejected = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Contains(rejected, static x => x.Code == DepthLimit);
        Assert.DoesNotContain(rejected, static x => x.Code == nameof(DiagnosticCode.Unsupported_Kd));
        Assert.All(rejected, x => Assert.Equal(line, source.AsSpan(0, x.Span!.Value.Start).Count('\n') + 1));

        string Program(int depth)
        {
            var (type, value) = ("i32", "1");
            for (var i = 0; i < depth; i++)
            {
                (type, value) = inline ? ($"[1 of {type}]", $"[{value}]") : ($"Array<{type}>", "[]");
            }

            return $"public func main()\n    var a: {type} = {value}\n{operation}";
        }
    }

    // SPEC 8.15.3, IMPL 21.3.2 (R8-K1a, PLAN G1466): a Dictionary nest's owning iteration is bounded by the owned remainder's storage height.
    // The remainder holds the consumed Dictionary's storage whole, its Handle's words with `buffer: raw/(K, V) during self`, which reaches K
    // and V one raw layer and one tuple level above the Handle: 60 levels accepted, one deeper A5's resource record alone (R7-T1: no
    // collector record). The owner's O-599 (a) moved the bound from 62 to 60: 61 and 62 levels gain OwnershipDepthLimit_Kd.
    [Fact]
    public void ADictionaryOwningIterationsBoundIsSixtyLevels()
    {
        Assert.Empty(DiagnosticCorpus.Check(Program(60)).Diagnostics);
        var rejected = DiagnosticCorpus.Check(Program(61)).Diagnostics;
        Assert.Contains(rejected, static x => x.Code == DepthLimit);
        Assert.DoesNotContain(rejected, static x => x.Code == nameof(DiagnosticCode.Unsupported_Kd));

        static string Program(int depth)
        {
            var type = "i32";
            for (var i = 0; i < depth; i++)
            {
                type = $"Dictionary<i32, {type}>";
            }

            return $"public func main()\n    var d: {type} = [:]\n    for (k, v) in d@move\n        Console.writeLine(\"x\")\n";
        }
    }

    // The program of AnUnclassifiedDestructionOrCallIsUnsupported.
    private const string UnclassifiedPin = "func deep(n: Nest<ref/i32 during a>)\n    let r = n@ref\nfunc unborrowed(n: Nest<ref/i32 during a>)\n    let r = 1\n" +
        "func made()\n    var y = 1\n    let n = Nest<ref/i32>.init(value: y@ref)\nfunc unlent(x: ref/i32)\n    let n = Nest<ref/i32>.init(value: x)\n";

    // The own-step rows' program (problem r2's a6-own): views whose only Loan-free input is an own-step entry (ownLimit, ownLimitLocal,
    // ownDeep, ownWriteThrough), and DeepBuf's init.
    private const string OwnStepPin = """
        struct DeepBuf
            internal var data: raw/i32 during self
            internal var n: Nest<i32>
            public init()
                unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)
                self.n = Nest<i32>.init(value: 1)
        func ownLimit(b: uniq/Buf<i32>, x: ref/i32)
            let p = b.data
            let n = Nest<ref/i32>.init(value: x)
            usep(p)
        func ownLimitLocal(x: ref/i32)
            var b = Buf<i32>.init(4)
            let p = b.data
            let n = Nest<ref/i32>.init(value: x)
            usep(p)
        func ownDeep(d: uniq/DeepBuf)
            let p = d.data
            d.n = Nest<i32>.init(value: 2)
            usep(p)
        func ownWriteThrough(b: uniq/Buf<i32>)
            let p = b.data
            b@follow = Buf<i32>.init(1)
            usep(p)

        """;

    // Problem r2 §1, §3 a5-w: d = (x@ref, r@ref, z) with z's referent a 40-deep Tuple; the guard of d passes the bound, and rule W
    // from it reached r, giving three Language conflicts (dev). None remains.
    [Theory]
    [InlineData("a5-w-40")]
    public void APartPastTheBoundGivesNoLanguageRecord(string form)
        => Assert.Empty(DepthRows(form).Where(static x => IsLanguage(x.Code)).Select(static x => $"{x.Line} {x.Code}"));

    // Problem r2 §3 a5-w: rule W's verdict at the store rests on the guard past the bound, so one limit record; where it lies is left to
    // the design (TheLimitRecordsLocationLeftToTheDesign).
    [Theory]
    [InlineData("a5-w-40")]
    public void ACheckRestingOnAPartPastTheBoundGivesOneLimitRecord(string form)
    {
        var rows = DepthRows(form);
        Assert.True(rows.Count(static x => x.Code.ToString() == DepthLimit) == 1, string.Join("\n", rows.Select(static x => $"{x.Line} {x.Code}")));
        AssertTheDepthLimitIsAResourceError();
    }

    // Problem r2 §3 (design review 1, B3 and N3): no record where no check rests on a part past the bound: a5-w's twin at depth 10; p5,
    // whose deep-Typed d no Loan flows into; p6, a deep Tuple of i32 beside a borrow; a by-value store's destruction at return, shallow
    // (Store's drop, an Array, or an integer's storage end, PLAN G1549) or past the bound (deepAtReturn). A view whose only Loan-free
    // input is an own-step entry produces nothing, so no check rests on the bound in it (raw-c A1, M3: ownLimitLocal's call, ownLimit's
    // with the owner a parameter, ownDeep's write and call, DeepBuf's init's call `Nest<i32>.init(value: 1)`; SPEC 5.2.1 gives the view
    // no Loan), and a write through the owner's reference replacing it while the view is used records nothing (ownWriteThrough, M2).
    [Theory]
    [InlineData("a5-w-10", "")]
    [InlineData("p5", "")]
    [InlineData("p6", "")]
    [InlineData("shallowAtReturn", "")]
    [InlineData("arrAtReturn", "")]
    [InlineData("flatAtReturn", "")]
    [InlineData("deepAtReturn", "")]
    [InlineData("ownLimit", "")]
    [InlineData("ownLimitLocal", "")]
    [InlineData("ownDeep", "")]
    [InlineData("ownWriteThrough", "")]
    [InlineData("init", "")]
    public void NoCheckRestingOnTheBoundGivesNoRecord(string form, string expected)
        => Assert.Equal(Rows(expected), DepthRows(form).Select(static x => $"{x.Line} {x.Code}"));

    // Problem r2 §3 p4 and the existing pins: the bound's located Unsupported_Kd becomes the limit record at the same subject, and every
    // other record stays: p4's borrowed deep root d at its `let d` (dev: Unsupported_Kd there; its twin is p5);
    // AnUnclassifiedDestructionOrCallIsUnsupported's made (`let n`'s call) and deep (p4's form on a parameter, at its function, located at
    // its Type occurrence: BU-48's locations, settled (a)).
    [Theory]
    [InlineData("p4", "let d = mk(value@ref) OwnershipDepthLimit_Kd")]
    [InlineData("made", "Nest<ref/i32>.init(value: y@ref) OwnershipDepthLimit_Kd")]
    [InlineData("deep", "Nest<ref/i32 during a> OwnershipDepthLimit_Kd")]
    public void TheBoundsLocatedRecordsBecomeTheLimitRecord(string form, string expected)
    {
        Assert.Equal(Rows(expected), DepthRows(form).Select(static x => $"{x.Line} {x.Code}"));
        AssertTheDepthLimitIsAResourceError();
    }

    // R7-T1 c4 (the Middle's RP17 P3; SPEC 23.1.2, IMPL 21.3.2, DECISIONS R4-M51, R4-M153, R7-M54): a tuple operator over a leaf past
    // Binding's bound (Wrap^80<i32>) in a closed body builds its Requirement call, so a body holding a Loan meets A5's own limit at each
    // call whose store check rests on the part: the init() call's and the operator's (compared), two independent failures, neither reading
    // the other's verdict, so both are recorded (fail-before: the builder's Unsupported_Kd at the operator alone, whose unbuilt call left f
    // no Loan, so A5 checked nothing); with no comparison, the init() call's alone in a body holding another local's Loan (the Middle's
    // c-init-loan; the same before c4).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClosedTupleOperatorPastTheBoundMeetsA5sLimitAtEachCall(bool compared)
    {
        var wrap = string.Concat(Enumerable.Repeat("Wrap<", 80)) + "i32" + new string('>', 80);
        var c = CompileDepthForm("struct Wrap<V>\n    Self is Equatable\n    public init() => ()\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
            $"func see(r: ref/i32) => ()\nfunc f() -> bool\n    let w = ({wrap}.init(), 1)\n" +
            (compared ? "    return w == w\n" : "    var b: i32 = 1\n    let r = b@ref\n    see(r)\n    return true\n"));
        Assert.Equal(
            Rows($"{wrap}.init() {DepthLimit}" + (compared ? $"|w == w {DepthLimit}" : string.Empty)),
            DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }

    // Problem r2 §3, a row a design may decide (scored apart): a5-w's limit record at the call whose rule W reads the guard past the bound
    // (IMPL 21.3.2: the affected call).
    [Theory]
    [InlineData("a5-w-40", "store(d@uniq, value@ref) OwnershipDepthLimit_Kd")]
    public void TheLimitRecordsLocationLeftToTheDesign(string form, string expected)
        => Assert.Equal(Rows(expected), DepthRows(form).Where(static x => x.Code.ToString() == DepthLimit).Select(static x => $"{x.Line} {x.Code}"));

    // IMPL 21.3.2, SPEC 23.1.1 (R4-M153's rule W read through R4-M154's ways, `MirBorrows.Changes`): W leaves out the step past a holder
    // whose guard is Deep, and the call records the depth limit exactly where that step would change what W writes. It would where it
    // reaches a holder W reaches only at its first step (first: the argument names g and the deep h, and h holds g.1@uniq), one W reaches
    // past a holder by another Place's Type (otherPlace: t holds r.0@uniq and the deep d, and d holds r.1@uniq, of Type i32), or E where W
    // does not reach it (escapedUniq: d holds an exclusive parameter, which reaches E writable). A step that changes nothing decides
    // nothing: each holder it reaches is reached past at the same Place Type (samePlace: r.1 of Type ref/i32 as r.0), E is reached by
    // either way, past t (escapedReached: t holds a parameter too) or at the first step (escapedFirst: the argument holds it), or the
    // step would read E for reads only (escaped: d holds a `ref/` parameter, which reaches E through a shared layer only, SPEC 15.6.4
    // item 1 and 5.2.1 condition 3; DECISIONS R4-M249, G415-N3 P1). otherPlace's and samePlace's d holds r.1's Loan innermost,
    // past the bound at 40, so d's guard is Deep for both Types (an exclusive reference to ref/i32 beside the nested part would give the
    // write fact) and the two differ only in the Place Type. A shared Loan names no holder the step writes (SPEC 15.6.4 item 1, DECISIONS
    // R4-M177): first, otherPlace and samePlace holding g.1@ref and r.1@ref (Ref) record no limit. The write after the call conflicts
    // where a holder the store reached is read after it (Bad), with the record beside it; at depth 10 no guard is Deep. The rows read the
    // call's and the write's records (the holders' own drop-tier and borrow records are other rules'). In the Raw forms t holds r.0@raw
    // and d holds r.1@raw. Their write conflicts with nothing: t.0, a `raw/(ref/i32 during a)`, is a raw layer without an Origin in
    // storage st writes, which retains nothing st stores through it (S2-h2/h3; V, FIRST B1a). From B1b raw forms record no limit, because
    // nothing is retained past the stop: W's step past t.0 and the left-out step past d's innermost raw layer, which states no Origin
    // either, read the same Address stop and give r no record, whatever the Places' Types (M's raw-c rulings 63 item 1 and 65;
    // otherPlaceRaw's limit, recorded from G667a until B1b because its two Places differ in Type, goes as a class 4 move). From A3b the
    // raw forms at 40 record the limit again, by another step: t.0, a raw layer, carries no Loan (SPEC 15.6, S2-h13), so it no longer
    // decides t's guard, which is Deep by t.1's referent past the bound, and the step W leaves out from t would reach d, which W reaches
    // only at its first step (the first rows' rule). The raw-free twin (t.0 an i32) records the same limit on A3b's base; V programs at
    // an implementation limit (raw-c ruling 83 item 2; IMPL 21.3.2). From B1b a
    // form whose deep keys have no writable past layer records no limit either, since past such a layer nothing is retained (SPEC 15.6
    // Holders; M's raw-c ruling 66 item 2, a class 4 move; the existing non-raw rows keep their cells): layerless's deep h holds r.1@uniq,
    // but st holds only a uniq borrow of h.0, whose `ref/i32` holds nothing writable, so h's left-out step gives r no record (until B1b
    // it recorded the limit, the step giving r.1's Place Type i32 where W, past k's uniq layer, gives ref/i32). A key mixing the stop
    // with a writable layer keeps the step's Place Type: mixedKey's d holds, innermost, a raw layer stating no Origin beside mm.1@uniq,
    // so the limit stays, and it alone rejects mixedKeyBad (st may store v into mm.1, read after the write), whose write conflicts with
    // nothing because W reaches mm only past t.0's stop.
    [Theory]
    [InlineData("first", 40, "st((g.0@uniq, h.0@uniq), value@ref) OwnershipDepthLimit_Kd")]
    [InlineData("firstBad", 40, "st((g.0@uniq, h.0@uniq), value@ref) OwnershipDepthLimit_Kd|value = 99 ComparisonLoanConflict_Kd")]
    [InlineData("first", 10, "")]
    [InlineData("firstRef", 40, "")]
    [InlineData("firstRefBad", 40, "value = 99 ComparisonLoanConflict_Kd")]
    [InlineData("layerless", 40, "")] // V by SPEC 15.6 Holders (st holds only a uniq borrow of h.0, so it cannot reach r.1 through h; r is read before the write): the call's limit goes with B1b (M's raw-c ruling 66 item 2, class 4).
    [InlineData("otherPlace", 40, "st(t@uniq, value@ref) OwnershipDepthLimit_Kd")]
    [InlineData("otherPlaceBad", 40, "st(t@uniq, value@ref) OwnershipDepthLimit_Kd|value = 99 ComparisonLoanConflict_Kd")]
    [InlineData("otherPlace", 10, "")]
    [InlineData("otherPlaceRef", 40, "")]
    [InlineData("otherPlaceRefBad", 40, "value = 99 ComparisonLoanConflict_Kd")]
    [InlineData("samePlace", 40, "")]
    [InlineData("samePlaceBad", 40, "value = 99 ComparisonLoanConflict_Kd")]
    [InlineData("samePlace", 10, "")]
    [InlineData("samePlaceRef", 40, "")]
    [InlineData("otherPlaceRaw", 40, "st(t@uniq, value@ref) OwnershipDepthLimit_Kd")] // V by S2-h2/h3: `value = 99` went at B1a, and B1b's A5 reader fix took d's step's limit (ruling 63 item 1). A named move at A3b (raw-c ruling 83 item 2): t's own guard is Deep, the limit the raw-free twin (t.0 an i32) records on A3b's base.
    [InlineData("otherPlaceRaw", 10, "")] // V by S2-h2/h3 (a raw layer without an Origin or an owning mark retains nothing a call stores through it), FIRST B1a.
    [InlineData("samePlaceRaw", 40, "st(t@uniq, value@ref) OwnershipDepthLimit_Kd")] // V from B1a (S2-h3). A named move at A3b (raw-c ruling 83 item 2), as otherPlaceRaw at 40.
    [InlineData("mixedKeyBad", 40, "st(t@uniq, value@ref) OwnershipDepthLimit_Kd")] // I by SPEC 15.6 Holders (st may store v through d's innermost uniq layer into mm.1, and mm is read after the write): the limit alone rejects it, the guard of M's raw-c ruling 66 item 2 against a step reading the stop at a key mixing it with a borrow.
    [InlineData("escaped", 40, "")]
    [InlineData("escaped", 10, "")]
    [InlineData("escapedUniq", 40, "st(t@uniq) OwnershipDepthLimit_Kd")]
    [InlineData("escapedUniq", 10, "")]
    [InlineData("escapedReached", 40, "")]
    [InlineData("escapedFirst", 40, "")]
    public void ADeepHoldersStepRecordsTheLimitWhereItWouldChangeWhatWWrites(string form, int depth, string expected)
    {
        var bad = form.EndsWith("Bad", StringComparison.Ordinal);
        var name = bad ? form[..^3] : form;
        var loan = name.EndsWith("Ref", StringComparison.Ordinal) ? "ref" : name.EndsWith("Raw", StringComparison.Ordinal) ? "raw" : "uniq"; // The deep holder's.
        var source = (loan == "uniq" ? name : name[..^3]) switch
        {
            "first" => "func st(t: (uniq/(ref/i32 during a) during b, uniq/(ref/i32 during a) during e), v: ref/i32 during a) => ()\n" +
                $"func f() -> ()\n    var value = 42\n    var x = 1\n    let rx = x@ref\n    var g = (rx, 5)\n" +
                $"    var h = (rx, g.1@{loan}, {Nested("0", depth)})\n    st((g.0@uniq, h.0@uniq), value@ref)\n" + Tail("g"),
            "layerless" => "func st(t: (uniq/(ref/i32 during a) during b, uniq/((uniq/(ref/i32 during a) during g, i32)) during c), v: ref/i32 during a) => ()\n" +
                "func f() -> ()\n    var value = 42\n    var x = 1\n    let rx = x@ref\n    var r = (rx, 5)\n    var k = (r.0@uniq, 0)\n" +
                $"    var h = (rx, r.1@uniq, {Nested("0", depth)})\n    st((h.0@uniq, k@uniq), value@ref)\n" + Tail("r"),
            "mixedKey" => $"func st(t: uniq/((raw/(ref/i64 during k), uniq/({NestedType("(raw/(ref/i64 during k), uniq/(ref/i32 during a) during g)", depth)}) during c, " +
                "uniq/(ref/i32 during a) during b)) during e, v: ref/i32 during a) => ()\nfunc f() -> ()\n    var value = 42\n    var z: i32 = 1\n    var q: i64 = 3\n" +
                "    var mm: (ref/i64, ref/i32) = (q@ref, z@ref)\n    var w: ref/i32 = z@ref\n    var nr: raw/(ref/i64) = null\n" +
                $"    var d = {Nested("(nr, mm.1@uniq)", depth)}\n    var t = (mm.0@raw, d@uniq, w@uniq)\n    st(t@uniq, value@ref)\n" + Tail("mm"),
            "otherPlace" => Placed("i32", "5", loan),
            "samePlace" => Placed("ref/i32 during a", "y@ref", loan),
            "escaped" => Escaped("ref", borrowed: true, EscapedBody),
            "escapedUniq" => Escaped("uniq", borrowed: true, EscapedBody),
            "escapedReached" => Escaped("ref", borrowed: true, "    var t = (q, d@uniq)\n    st(t@uniq)\n"),
            "escapedFirst" => Escaped("ref", borrowed: false, "    st((q, d@uniq))\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };
        var c = CompileDepthForm(Prelude + source + "    return\n");
        Assert.Equal(
            Rows(expected),
            DepthRecords(c, Analyze(c), "f").Where(static x => x.Line.StartsWith("st(", StringComparison.Ordinal) || x.Line == "value = 99")
                .Select(static x => $"{x.Line} {x.Code}"));

        string Tail(string read) => bad ? $"    value = 99\n    inspect({read}@ref)\n" : $"    inspect({read}@ref)\n    value = 99\n";

        // t holds r.0's Loan, or its address where d holds r.1's (a raw layer states no Origin).
        string Placed(string slot, string held, string mode)
        {
            var (first, part) = mode == "raw" ? ("raw", $"raw/(ref/i32 during a), uniq/({NestedType($"raw/({slot})", depth)})") :
                ("uniq", $"uniq/(ref/i32 during a) during b, uniq/({NestedType($"{mode}/({slot}) during g", depth)})");
            return $"func st(t: uniq/(({part} during c)) during e, v: ref/i32 during a) => ()\nfunc f() -> ()\n    var value = 42\n    var x = 1\n" +
                $"    var y = 2\n    var r = (x@ref, {held})\n    var d = {Nested($"r.1@{mode}", depth)}\n    var t = (r.0@{first}, d@uniq)\n" +
                "    st(t@uniq, value@ref)\n" + Tail("r");
        }

        // A store through t (borrowed: an exclusive reference to the Tuple, else the Tuple of exclusive references itself), d holding p, a
        // parameter of the slot's mode.
        string Escaped(string slot, bool borrowed, string body)
        {
            var tuple = $"(uniq/(ref/i32 during a) during b, uniq/(({slot}/i32 during g, {NestedType("i32", depth)})) during c)";
            return $"func st(t: {(borrowed ? $"uniq/({tuple}) during e" : tuple)}) => ()\n" +
                $"func f(p: {slot}/i32 during a, q: uniq/(ref/i32 during a) during b) -> ()\n    var d = (p, {Nested("0", depth)})\n" + body;
        }
    }

    // SPEC 15.6.4 (the Middle's G408-B A5 ruling C5, twin (d)): st's input d holds an i64 34 entries down, past StorageBound, and t's
    // written storage and d can each carry a Loan or an address, so st's own contract is Deep (G408B-17); each call's Deep contract is
    // the depth limit at the call, its record. V from B1a (S2-h3: a raw argument retains nothing): st's raw layer states no Origin, so
    // its write retains no argument and x's Loan does not live in t's referent past x; `var x = 1` and `var y = 2` are valid. st's own
    // store records nothing (raw-c A1, M1: SPEC 5.2.1 has no storing rule).
    [Fact]
    public void ACallOfABodyWhoseByValueInputPassesTheBoundRecordsAtEachCaller()
    {
        var nest = string.Concat(Enumerable.Repeat("(i32, ", 33)) + "i64" + new string(')', 33);
        var source = $"func make(x: ref/i32 during q) -> (ref/i32 during q, {nest}) => $abort(\"x\")\n" +
            $"func st(t: uniq/(uniq/(raw/u8) during a), d: (ref/i32 during q, {nest}))\n    t@follow@follow = t@follow@raw@raw/u8\n" +
            "func g(t: uniq/(uniq/(raw/u8) during a))\n    var x = 1\n    st(t, make(x@ref))\n" +
            "func h(u: uniq/(uniq/(raw/u8) during b))\n    var y = 2\n    st(u, make(y@ref))\n" +
            "public func main() => ()\n";
        Assert.StartsWith("deep", RetentionTest.Declared(MirBuildTest.Compile(source), "st"), StringComparison.Ordinal);
        Assert.Equal(
            "OwnershipDepthLimit_Kd st(t, make(x@ref)); OwnershipDepthLimit_Kd st(u, make(y@ref))",
            Records(source));
    }

    // The escaped rows' store through t, which holds r.0's exclusive Loan beside d.
    private const string EscapedBody = "    var x = 1\n    var r = (x@ref, 5)\n    var t = (r.0@uniq, d@uniq)\n    st(t@uniq)\n";

    /// <summary>Compiles a program of the depth-limit rows as the MIR tests do, after checking that it has no parse diagnostic.</summary>
    /// <param name="source">The program.</param>
    /// <returns>The compilation, which Binding accepted without a record.</returns>
    internal static Compilation CompileDepthForm(string source)
    {
        ParseTestHelper.ParseSuccess(source);
        var c = MirBuildTest.Compile(source);
        Assert.Empty(c.Binding.Issues);
        return c;
    }

    /// <summary>Gets the MIR records of module 0, of one function or of any, as the first line of the subject and the code, ordered by both
    /// (the order the analyses record them in is no part of these rules).</summary>
    /// <param name="c">The compilation.</param>
    /// <param name="program">Its analyzed program.</param>
    /// <param name="function">The enclosing function's name, or null for every record of module 0.</param>
    /// <returns>The records.</returns>
    internal static (string Line, DiagnosticCode Code)[] DepthRecords(Compilation c, MirProgram program, string? function)
        => [.. program.Problems.All.ToArray().Where(x => !x.IsRecord && x.Subject.Module == 0 && (function is null || Function(c.SyntaxOf(x.Subject)) == function))
            .Select(x => (Line(c, x.Subject), x.Code)).OrderBy(static x => $"{x.Item1} {x.Code}", StringComparer.Ordinal)];

    /// <summary>Gets whether a code's catalog category is Language (SPEC 23.1.1), Warnings included.</summary>
    /// <param name="code">The code.</param>
    /// <returns>Whether it is.</returns>
    internal static bool IsLanguage(DiagnosticCode code) => DiagnosticEntries.TryGet(code, out var entry) && entry.Category == DiagnosticCategory.Language;

    /// <summary>Asserts the owner's answer on the record: one catalog code, an Error of category Resource.</summary>
    internal static void AssertTheDepthLimitIsAResourceError()
    {
        Assert.True(Enum.TryParse<DiagnosticCode>(DepthLimit, out var code), $"{DepthLimit} is not a code");
        Assert.True(DiagnosticEntries.TryGet(code, out var entry), $"{DepthLimit} is not in the catalog");
        Assert.Equal((DiagnosticCategory.Resource, DiagnosticSeverity.Error), (entry.Category, entry.Severity));
    }

    /// <summary>Gets the expected rows of a '|'-separated text, ordered as <see cref="DepthRecords"/> orders.</summary>
    /// <param name="expected">The text; empty for none.</param>
    /// <returns>The rows.</returns>
    internal static string[] Rows(string expected) => expected.Length == 0 ? [] : [.. expected.Split('|').Order(StringComparer.Ordinal)];

    // A form's records after A5 over every view (Analyze), in its function.
    private static (string Line, DiagnosticCode Code)[] DepthRows(string form)
    {
        var (source, function) = DepthForm(form);
        var c = CompileDepthForm(source);
        return DepthRecords(c, Analyze(c), function);
    }

    // The programs of problem r2's A5 forms (from its probes in-a; the pins' programs) and the function a row reads.
    private static (string Source, string Function) DepthForm(string form) => form switch
    {
        "a5-w-10" => (GuardForm(10), "f"),
        "a5-w-40" => (GuardForm(40), "f"),
        "p4" => (MadeForm("    let r = d@ref\n"), "f"),
        "p5" => (MadeForm(string.Empty), "f"),
        "p6" => ($"func f() -> i32\n    var value = 42\n    let r = value@ref\n    let d = {Nested("0", 40)}\n    value = 99\n    return 0\n", "f"),
        "shallowAtReturn" or "flatAtReturn" or "arrAtReturn" or "deepAtReturn" => (Prelude + RawShapes + OwnStepShapes + DepthStores, form),
        "made" or "deep" => (Prelude + UnclassifiedPin, form),
        "ownLimit" or "ownLimitLocal" or "ownDeep" or "ownWriteThrough" or "init" => (Prelude + RawShapes + OwnStepShapes + OwnStepPin, form),
        _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
    };

    // a5-w at a depth: rule W's guard of d = (x@ref, r@ref, z), z's referent a Tuple nested that deep; the stored Loan of value lands in
    // the holders the guard reaches, and r is read after the write.
    private static string GuardForm(int depth)
    {
        var deep = NestedType("i32", depth);
        return "func inspect<T>(value: ref/T) => ()\n" +
            $"func store(t: uniq/((ref/i32 during a, ref/(ref/i32 during b) during c, uniq/{deep} during e)), v: ref/i32 during a) => ()\n" +
            $"func f(z: uniq/{deep}) -> ()\n    var value = 42\n    var x = 1\n    var r = x@ref\n    var d = (x@ref, r@ref, z)\n" +
            "    store(d@uniq, value@ref)\n    value = 99\n    inspect(r@ref)\n    return\nfunc main() => ()\n";
    }

    // p4 and p5: d, a 40-deep Tuple a call makes from a borrow it does not keep, then a write of the borrowed local.
    private static string MadeForm(string borrow)
        => $"func mk(r: ref/i32) -> {NestedType("i32", 40)} => {Nested("0", 40)}\nfunc f() -> ()\n    var value = 42\n    let d = mk(value@ref)\n" +
            borrow + "    value = 99\n    return\n";

    // A value nested in Tuples to a depth, paired with the levels' indices, and its Type (the innermost one's given), paired with i32.
    private static string Nested(string inner, int levels) => new string('(', levels) + inner + string.Concat(Enumerable.Range(0, levels).Select(static i => $", {i})"));

    private static string NestedType(string inner, int levels) => new string('(', levels) + inner + string.Concat(Enumerable.Repeat(", i32)", levels));
}
