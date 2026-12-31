// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// PLAN G273's acceptance rows (R4 notes g273\problem-draft.md with problem-check.md; WORKFLOW Full step 2, written before either
// candidate; they fail on dev by design where dev differs). A Closure value returned by a call of another Closure, its maker, is a value
// of the inner Closure Type with the Origin bindings its creation made in that call (SPEC 3.2.1, 7.7.2, 7.7.3, 15.8.2, 15.6.4): the
// maker's receiver ρ and its environment bindings stand for the receiver acquisition's Origin, its per-call input for the argument's
// Origin, and every later use reads the call signature with those bindings, in every Origin position, raw layers included (SPEC 5.7,
// 15.3.4). Each row states the MIR side exactly (MirTargetSide.MirSide: Binding's records and the MIR's) and a verdict Binding owns
// exactly as published (AssertSides).
public partial class ClosureResultOriginTest
{
    private const string Document = "Hello.kimi";

    private const string MainBody = "public func main()\n";

    private const string MainUnit = "public func main() => ()\n";

    private const string ReceiverMaker = "    let n: i32 = 4\n    let outer = func [n] () => func [n@ref] () => n\n";

    private const string InputOuter = "    let outer = func (x: ref/i32) => func [x] () => x\n";

    private const string InputMaker = "    var local: i32 = 1\n" + InputOuter;

    private const string ACall = "    let a = outer()\n    let r = a()\n";

    private const string Moved = "    let moved = outer@move\n";

    private const string InspectR = "    inspect(r)\n";

    private const string Keep = "func keep<T>(x: T) -> T => x@move\n";

    // A Closure whose maker relates its signature: InputCall by its input, SlotCall by a local of its body; CALL calls it or hands it on.
    private const string InputHead = "func hand(f: (ref{q}/i32) -> ref{q}/i32, b: ref{origin q}/i32) -> ref{q}/i32 => f(b)\n" + MainUnit +
        "func k(z: ref/i32, x: ref/i32, y: ref/i32) -> ref{z}/i32\n    x outlives z\n";

    private const string InputCall = "    let make = func [] (p: ref/i32)\n        return func [] (b: ref{p}/i32) -> ref{p}/i32 => b\n    let g = make(x)\n    return CALL\n";

    private const string SlotHead = "struct Inv {origin s}\n    public var f: Option<(ref{s}/i32) -> ref{s}/i32>\n    public init() => self.f = .None\n" + MainUnit +
        "func apply(f: (uniq/ref{q}/i32, uniq/ref{p}/i32) -> i32, c: uniq/ref{origin q}/i32, b: uniq/ref{origin p}/i32) -> i32 => f(c, b)\n" +
        "func k(z: ref/i32, x: ref/i32, y: ref/i32) -> ref{z}/i32\n    x outlives z\n";

    private const string SlotCall =
        "    let make = func [x] ()\n        var w: Option<Inv{origin v}> = .None\n        let e: Option<ref{x}/ref{v}/i32> = .None\n" +
        "        return func [w@move] (a: uniq/ref{v}/i32, c: uniq/ref{x}/i32) -> i32\n            c@follow = a@follow\n            return 0\n" +
        "    let g = make()\n    var c0: ref{x}/i32 = x\n    var y1 = y\n    let r = CALL\n    return c0\n";

    // A Closure that keeps its argument in a captured binding and gives the one before (PLAN G2664).
    private const string HeldRegion = "struct V {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc mv() -> V{origin q} => V.init()\n";

    private const string HeldHead = "func g() -> i32\n    let n: i32 = 9\n    let s0 = n@ref\n";

    private const string HeldInner = "func [var last] (w: ref{t.s and s0}/i32) -> Option<ref{t.s and s0}/i32>\n" +
        "            let old = last\n            last = .Some(w)\n            return old\n";

    private const string HeldMaker = "    let mk = func [s0] ()\n        var t = mv()\n        var last: Option<ref{t.s and s0}/i32> = .None\n        return " + HeldInner;

    private const string HeldTail = "    return 0\n" + MainUnit;

    private const string HeldCovariant =
        HeldHead + "    let mk = func (p: ref/i32)\n        let last: Option<ref{p}/i32> = .Some(p)\n" +
            "        return func [last] () -> Option<ref{p}/i32> => last\n    var c = mk(s0)\n    _ = c()\n" + HeldTail;

    private const string HeldParameters =
        HeldHead + "    let mk = func (p: ref/i32, q: ref/i32)\n        var a: Option<ref{p}/i32> = .None\n        var b: Option<ref{q}/i32> = .None\n" +
            "        return func [var b, var a] (v: ref{p}/i32, w: ref{q}/i32) -> (Option<ref{p}/i32>, Option<ref{q}/i32>)\n" +
            "            let old = (a, b)\n            a = .Some(v)\n            b = .Some(w)\n            return old\n    var c = mk(s0, s0)\n    _ = c(s0, s0)\n" + HeldTail;

    private const string HeldNested =
        HeldRegion + HeldHead + "    let mk = func [s0] ()\n        var t = mv()\n        var last: Option<ref{t.s and s0}/i32> = .None\n" +
            "        let inner = " + HeldInner + "        return func [var inner@move] (w: ref{t.s and s0}/i32) -> Option<ref{t.s and s0}/i32> => inner(w)\n" +
            "    var c = mk()\n    _ = c(s0)\n" + HeldTail;

    private const string HeldMethod =
        "struct H {origin h}\n    public let kept: ref{h}/i32\n    public init(kept: ref{h}/i32) => self.kept = kept\n    public func g(self: ref/Self) -> i32\n" +
            "        let s0 = self.kept\n        let mk = func (p: ref/i32)\n            var last: Option<ref{p and h}/i32> = .None\n" +
            "            return func [var last] (w: ref{p and h}/i32) -> Option<ref{p and h}/i32>\n                let old = last\n" +
            "                last = .Some(w)\n                return old\n        var c = mk(s0)\n        _ = c(s0)\n        return 0\n" + MainUnit;

    private const string HeldContra =
        HeldRegion + HeldHead + "    let mk = func [s0] ()\n        var t = mv()\n        var last: Option<ref{t.s and s0}/i32> = .None\n" +
            "        return func [var last] (w: ref{t.s and s0}/i32) -> i32\n            last = .Some(w)\n            return 0\n    var c = mk()\n    _ = c(s0)\n" + HeldTail;

    private const string TwoEnv = "    let m: i32 = 3\n    let n: i32 = 4\n    let outer = func [m, n] () => func [m@ref, n@ref] () => (m, n)\n";

    private const string Wrap = "    let wrap = func [outer] () => outer()()\n    let r = wrap()\n";

    private const string N1 = "    var x: i32 = 1\n    let u = x@uniq\n    var outer = func [u] () => func [u] () => u@move\n";

    private const string Texts = "func makeText() -> string => \"a\"\nfunc consumeText(value: string) => ()\n";

    private const string ConsumingMaker = "    let outer = func [u, t@move] ()\n        consumeText(t@move)\n        return func [u] () => u@move\n";

    private const string F1i = Texts + MainBody + "    var x: i32 = 1\n    let u = x@uniq\n    let t = makeText()\n" + ConsumingMaker +
        "    let a = outer@move()\n    let pa = a@move()\n";

    private const string FieldHolder = "struct Holder<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n";

    private const string OptionCall = "    let o = Option.Some(outer())\n    match o\n        .Some(let c)\n            let r = c()\n";

    private const string CopyMaker = "    var local: i32 = 1\n    let p = local@ref\n    let outer = func [p] () => func [p@move] () => p\n";

    private const string CopyInputMaker = "    var local: i32 = 1\n    let other: i32 = 2\n    let p = other@ref\n" +
        "    let outer = func [p] (x: ref/i32) => func [p@move, x] () => x\n    let a = outer(local@ref)\n    let r = a()\n";

    private const string ReturnH = "func h(p: ref/i32) -> ref{p}/i32\n";

    private const string Mixed = "    var local: i32 = 1\n    let n: i32 = 4\n    let outer = func [n] (x: ref/i32) => func [n@ref, x] () => (n, x)\n" +
        "    let a = outer(local@ref)\n    let r = a()\n";

    private const string NoOrigin = "func use() -> i32\n    var local: i32 = 1\n    let outer = func (x: ref/i32) => func [x] () -> i32 => x@follow\n" +
        "    let a = outer(local@ref)\n";

    private const string Mk2Receiver = "    let n: i32 = 4\n    let mk2 = func [n] () => func [n@ref] () => func [n] () => n\n";

    private const string Mk2Mid = "    let n: i32 = 4\n    let mk2 = func [n] () => func [n] () => func [n@ref] () => n\n    let b = mk2()\n    let a = b()\n" +
        "    let r = a()\n";

    private const string Mk2Input = "    var local: i32 = 1\n    let mk2 = func (x: ref/i32) => func [x] () => func [x] () => x\n    let r = mk2(local@ref)()()\n";

    private const string TwoMakers = "    let m: i32 = 3\n    let n: i32 = 4\n" +
        "    let mk = func [m, n] () => func [m@ref, n] () => func [m, n@ref] () => (m, n)\n    let b = mk()\n    let a = b()\n    let r = a()\n";

    private const string CallableRef = "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    return 0\n";

    private const string CallableI32 = "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return 0\n";

    private const string ApplyRef = "    let r = apply(a@ref)\n";

    private const string RawInput = "    let outer = func (x: ref/i32) => func [x] () => x@follow@raw\n";

    private const string RawReceiver = "    let n: i32 = 1\n    let outer = func [n] () => func [n@ref] () => n@follow@raw\n";

    private const string RawReturnH = "func h(q: ref/i32) -> raw{q}/i32\n";

    private const string RawOut = "func h(q: ref/i32, out: uniq/raw{q}/i32)\n";

    private const string RawRetain = "func usep(p: raw/i32) => ()\n" + MainBody + "    var local: i32 = 1\n    let lr = local@ref\n" +
        "    let outer = func (x: ref/i32) => func [x] (slot: uniq/raw{x}/i32) => slot@follow = x@follow@raw\n    let a = outer(lr)\n" +
        "    var t: raw{lr}/i32 = null\n    a(t@uniq)\n";

    private const string InnerInMaker = MainBody + "    var x: i32 = 1\n    let u = x@uniq\n    var outer = func [u] () -> i32\n        let i = func [u] () => u@move\n" +
        "        let p = i@move()\n        p@follow = 2\n        return 0\n    _ = outer()\n";

    private const string MakerBody = Inspect + MainBody + "    var local: i32 = 1\n    let outer = func (x: ref/i32) -> i32\n        let inner = func [x] () => x\n" +
        "        return inner()@follow\n    inspect(outer(local@ref)@ref)\n";

    private const string MidInOuter = "func use(p: ref/i32) -> i32\n    let outer = func (x: ref/i32) -> i32\n        let mid = func [x] () => func [x] () => x\n" +
        "        let a = mid()\n        return a()@follow\n    return outer(p)\n" + MainUnit;

    private const string InputResult = "func apply<F>(f: ref/F, v: ref/i32) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return 0\n" + Use +
        "    let n: i32 = 1\n    let k: i32 = 2\n    let outer = func [n] () => func [n@ref] (y: ref/i32) => y\n    let a = outer()\n    let r = apply(a@ref, k@ref)\n" + MainUnit;

    private const string RawStore = "struct Holder\n    var p: raw/i32\n    public init(p: raw/i32) => unsafe => self.p = p\nfunc use() -> i32\n    var local: i32 = 1\n" +
        RawInput + "    let a = outer(local@ref)\n    let h = Holder.init(a())\n    local = 2\n    return 0\n" + MainUnit;

    private const string RawStoreGeneric = "struct Holder<T>\n    var p: T\n    public init(p: T) => self.p = p@move\nfunc use() -> i32\n" +
        "    var local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    let h = Holder<raw/i32>.init(a())\n    local = 2\n    return 0\n" +
        MainUnit;

    private const string RawInRefStore = "struct Holder {origin s}\n    var p: ref{s}/raw{s}/i32\n    public init(p: ref{s}/raw{s}/i32) => self.p = p\n" +
        "func use() -> i32\n    var local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    let p = a()\n    let h = Holder.init(p@ref)\n    return 0\n" + MainUnit;

    private const string Conflict = nameof(DiagnosticCode.ComparisonLoanConflict_Kd);

    private const string Unsatisfied = nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd);

    private const string Invalid = nameof(DiagnosticCode.InvalidOriginBinding_Kd);

    // RawRetain's records from raw C C1b-2b: its two stated layers, and the dependent UnresolvedBinding_Kd at `var t`'s `= null` over the
    // failed layer Type (raw-c ruling 89 X1).
    private const string RawRetainRecords = Invalid + " let outer = func (x: ref/i32) => func [x] (slot: uniq/raw{x}/i32) => slot@follow = x@follow@raw; " +
        Invalid + " var t: raw{lr}/i32 = null; " + nameof(DiagnosticCode.UnresolvedBinding_Kd) + " var t: raw{lr}/i32 = null";

    private const string NoApplicable = nameof(DiagnosticCode.NoApplicableOverload_Kd);

    private const string UnprovenOwned = nameof(DiagnosticCode.UnprovenConstraint_Kd);

    // A maker whose result Tuple holds a Closure part first, then a part over its second input (G353's review B1).
    private const string TwoParts = "    let outer = func (r: ref/i32, s: ref/i32) => func () => (func () => r, func () => s)\n";

    private const string RefPart = "    let outer = func (r: ref/i32, s: ref/i32) => func () => (func () => r, s)\n";

    private const string SignaturePart = "    let outer = func (r: ref/i32, s: ref/i32) => func () => (func () => r, func (w: ref{s}/i32) => ())\n";

    private const string LastPart = "    let outer = func (r: ref/i32, s: ref/i32) => func () => (r, func (w: ref{s}/i32) => ())\n";

    // The chains of the scaling rows (problem-draft §4.3): each shape at each depth D.
    public static TheoryData<string, int> Chains
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (var shape in (string[])["s_recv", "s_recv_bad", "s_in", "s_in_bad"])
            {
                foreach (var depth in (int[])[2, 4, 8, 16, 32])
                {
                    data.Add(shape, depth);
                }
            }

            return data;
        }
    }

    // The maker's receiver (problem-draft §4.1; SPEC 7.7.3, 15.8.2 rows 1-3, 15.6.6): ρ and the environment bindings that resolve to it
    // stand for the maker call's receiver acquisition, so the returned Closure's call binds and its result keeps the maker's receiver Loan:
    // a later Move of the maker conflicts at the moved Place while the result lives, whether the Closure is kept in a local, called at once,
    // called inside another Closure (f1h), through a `ref/F` (Reborrowed), through a generic `T`, from a struct Field or an Option payload;
    // n1's second Exclusive call conflicts at its callee (R4-M123 F3: the meet with ρ), as does a second call through a `uniq/F` (x1); a
    // Consuming maker (f1a, f1i: 15.8.2's `take`) keeps the captured reference's Origin; a Consuming maker that is Copy is called through a
    // Copy, its receiver owned (c1). r6_bad is the test author's twin of r6.
    [Theory]
    [InlineData("r1_local", MainBody + ReceiverMaker + ACall + "    let s = r@follow\n", "")]
    [InlineData("r1_local_bad", Inspect + MainBody + ReceiverMaker + ACall + Moved + InspectR, Conflict + " let moved = outer@move")]
    [InlineData("r5_moved_closure_bad", Inspect + MainBody + ReceiverMaker + "    let a = outer()\n" + Moved + "    let r = a()\n" + InspectR, Conflict + " let moved = outer@move")]
    [InlineData("r2_once", MainBody + ReceiverMaker + "    let r = outer()()\n    let s = r@follow\n", "")]
    [InlineData("r2_once_bad", Inspect + MainBody + ReceiverMaker + "    let r = outer()()\n" + Moved + InspectR, Conflict + " let moved = outer@move")]
    [InlineData("r3_wrap", MainBody + ReceiverMaker + Wrap, "")]
    [InlineData("r3_wrap_bad", Inspect + MainBody + ReceiverMaker + Wrap + "    let moved = wrap@move\n" + InspectR, Conflict + " let moved = wrap@move")]
    [InlineData("r4_ret", "func make(p: ref/i32) -> i32\n    let n: i32 = p@follow\n    let outer = func [n] () => func [n@ref] () => n\n    let a = outer()\n    return a()@follow\n" + MainUnit, "")]
    [InlineData("r6_two_env", Inspect + MainBody + TwoEnv + ACall + "    inspect(r.0)\n    inspect(r.1)\n", "")]
    [InlineData("r6_two_env_bad", Inspect + MainBody + TwoEnv + ACall + Moved + "    inspect(r.1)\n", Conflict + " let moved = outer@move")]
    [InlineData("r10_through_ref", Inspect + MainBody + ReceiverMaker + "    let ro = outer@ref\n    let a = ro()\n    let r = a()\n" + InspectR, "")]
    [InlineData("r10_through_ref_bad", Inspect + MainBody + ReceiverMaker + "    let ro = outer@ref\n    let a = ro()\n    let r = a()\n" + Moved + InspectR, Conflict + " let moved = outer@move")]
    [InlineData("g1_generic", Keep + MainBody + ReceiverMaker + "    let a = keep(outer())\n    let r = a()\n    let s = r@follow\n", "")]
    [InlineData("g1_generic_bad", Inspect + Keep + MainBody + ReceiverMaker + "    let a = keep(outer())\n    let r = a()\n" + Moved + InspectR, Conflict + " let moved = outer@move")]
    [InlineData(
        "r7_n1",
        MainBody + N1 + "    let a = outer()\n    let b = outer()\n    let pa = a@move()\n    let pb = b@move()\n    pa@follow = 1\n    pb@follow = 2\n",
        Conflict + " let b = outer()")]
    [InlineData("r7_n1ok", MainBody + N1 + "    let a = outer()\n    let pa = a@move()\n    pa@follow = 1\n", "")]
    [InlineData("r7_n1ok_bad", MainBody + N1 + "    let a = outer()\n    let pa = a@move()\n    let m = outer@move\n    pa@follow = 1\n", Conflict + " let m = outer@move")]
    [InlineData("x1_uniq", MainBody + N1 + "    let uo = outer@uniq\n    let a = uo()\n    let pa = a@move()\n    pa@follow = 1\n", "")]
    [InlineData(
        "x1_uniq_bad",
        MainBody + N1 + "    let uo = outer@uniq\n    let a = uo()\n    let b = uo()\n    let pa = a@move()\n    let pb = b@move()\n    pa@follow = 1\n    pb@follow = 2\n",
        Conflict + " let b = uo()")]
    [InlineData(
        "r8_f1a",
        Texts + "func f(u: uniq/i32) -> uniq{u}/i32\n    let t = makeText()\n" + ConsumingMaker + "    let a = outer@move()\n    return a@move()\n" + MainUnit,
        "")]
    [InlineData("r8_f1i", F1i + "    pa@follow = 2\n", "")]
    [InlineData("r8_f1i_bad", F1i + "    x = 5\n    pa@follow = 2\n", Conflict + " x = 5")]
    [InlineData("c1_copy", Inspect + MainBody + CopyMaker + ACall + Moved + InspectR + "    local = 2\n", "")]
    [InlineData("c1_copy_bad", Inspect + MainBody + CopyMaker + ACall + "    local = 2\n" + InspectR, Conflict + " local = 2")]
    [InlineData("s1_field", FieldHolder + Inspect + MainBody + ReceiverMaker + "    let h = Holder.init(f: outer())\n    let r = h.f()\n" + InspectR, "")]
    [InlineData(
        "s1_field_bad",
        FieldHolder + Inspect + MainBody + ReceiverMaker + "    let h = Holder.init(f: outer())\n    let r = h.f()\n" + Moved + InspectR,
        Conflict + " let moved = outer@move")]
    [InlineData("s2_option", Inspect + MainBody + ReceiverMaker + OptionCall + "            inspect(r)\n        .None => ()\n", "")]
    [InlineData(
        "s2_option_bad",
        Inspect + MainBody + ReceiverMaker + OptionCall + "            let moved = outer@move\n            inspect(r)\n        .None => ()\n",
        Conflict + " let moved = outer@move")]
    [InlineData("r9_inner_in_maker", InnerInMaker, "")]
    public void AReturnedClosuresCallReadsItsMakersReceiverImage(string form, string source, string mir)
        => AssertSides(form, source, mir, null);

    // The maker's per-call input (problem-draft §4.2; SPEC 15.6.4, 15.6.5, 15.8.2 row 2): the input stands for the argument's Origin, so
    // the returned Closure's result keeps the argument's Loan (f1in, f1inok, f1inbad, through a temporary maker literal, beside ρ, through
    // a generic `T`, and under a Consuming maker called through a Copy, c2), a result over a local is Refuted at the returned value against
    // a fixed input (i1_bad, the test author's i5_bad), and the maker's own calls and a result with no Origin are unchanged counterparts.
    [Theory]
    [InlineData("i1_f1in", ReturnH + InputOuter + "    let a = outer(p)\n    return a()\n" + MainUnit, "", null)]
    [InlineData(
        "i1_f1in_bad",
        ReturnH + "    let local: i32 = 1\n" + InputOuter + "    let a = outer(local@ref)\n    return a()\n" + MainUnit,
        Conflict + " let local: i32 = 1; " + Unsatisfied + " return a()",
        Unsatisfied + " a()")]
    [InlineData("i2_f1inok", Inspect + MainBody + InputMaker + "    let a = outer(local@ref)\n    let r = a()\n" + InspectR + "    local = 2\n", "", null)]
    [InlineData("i2_f1inbad", Inspect + MainBody + InputMaker + "    let a = outer(local@ref)\n    let r = a()\n    local = 2\n" + InspectR, Conflict + " local = 2", null)]
    [InlineData("i3_once_ok", Inspect + MainBody + InputMaker + "    let r = outer(local@ref)()\n" + InspectR + "    local = 2\n", "", null)]
    [InlineData("i3_once_bad", Inspect + MainBody + InputMaker + "    let r = outer(local@ref)()\n    local = 2\n" + InspectR, Conflict + " local = 2", null)]
    [InlineData("i4_closure_kept_bad", Inspect + MainBody + InputMaker + "    let a = outer(local@ref)\n    local = 2\n    let r = a()\n" + InspectR, Conflict + " local = 2", null)]
    [InlineData("i5_literal_outer", ReturnH + "    return (func (x: ref/i32) => func [x] () => x)(p)()\n" + MainUnit, "", null)]
    [InlineData(
        "i5_literal_outer_bad",
        ReturnH + "    let local: i32 = 1\n    return (func (x: ref/i32) => func [x] () => x)(local@ref)()\n" + MainUnit,
        Conflict + " let local: i32 = 1; " + Unsatisfied + " return (func (x: ref/i32) => func [x] () => x)(local@ref)()",
        Unsatisfied + " (func (x: ref/i32) => func [x] () => x)(local@ref)()")]
    [InlineData("i6_maker_body", MakerBody, "", null)]
    [InlineData("i7_mid_in_outer", MidInOuter, "", null)]
    [InlineData("i8_mixed", Inspect + MainBody + Mixed + "    inspect(r.0)\n    inspect(r.1)\n    local = 2\n", "", null)]
    [InlineData("i8_mixed_bad", Inspect + MainBody + Mixed + "    local = 2\n    inspect(r.1)\n", Conflict + " local = 2", null)]
    [InlineData("i9_noorigin", NoOrigin + "    return a()\n" + MainUnit, "", null)]
    [InlineData("i9_noorigin_bad", NoOrigin + "    local = 2\n    return a()\n" + MainUnit, Conflict + " local = 2", null)]
    [InlineData("g2_generic_input", Inspect + Keep + MainBody + InputMaker + "    let a = keep(outer(local@ref))\n    let r = a()\n" + InspectR + "    local = 2\n", "", null)]
    [InlineData(
        "g2_generic_input_bad",
        Inspect + Keep + MainBody + InputMaker + "    let a = keep(outer(local@ref))\n    let r = a()\n    local = 2\n" + InspectR,
        Conflict + " local = 2",
        null)]
    [InlineData("c2_copy_input", Inspect + MainBody + CopyInputMaker + InspectR + "    local = 2\n", "", null)]
    [InlineData("c2_copy_input_bad", Inspect + MainBody + CopyInputMaker + "    local = 2\n" + InspectR, Conflict + " local = 2", null)]
    [InlineData(
        "p8_param_ok",
        Use + "    let outer = func (x: i32) => func (y: i32) => func [y] () => y\n    let m = outer(3)\n    let a = m(4)\n    let r = a()\n" + MainUnit,
        "",
        null)]
    public void AReturnedClosuresCallReadsItsMakersInputImage(string form, string source, string mir, string? published)
        => AssertSides(form, source, mir, published);

    // Depth two or more (problem-draft §4.3): a maker returning a maker; the innermost result names the outermost receiver (d2_receiver),
    // the middle one (d2_mid_receiver), the outermost input (d2_input) or two makers' receivers (d3), and each image is its own call's.
    [Theory]
    [InlineData("d2_receiver", Inspect + MainBody + Mk2Receiver + "    let b = mk2()\n    let a = b()\n    let r = a()\n" + InspectR, "")]
    [InlineData("d2_receiver_bad", Inspect + MainBody + Mk2Receiver + "    let r = mk2()()()\n    let moved = mk2@move\n" + InspectR, Conflict + " let moved = mk2@move")]
    [InlineData("d2_mid_receiver", Inspect + MainBody + Mk2Mid + InspectR, "")]
    [InlineData("d2_mid_receiver_bad", Inspect + MainBody + Mk2Mid + "    let moved = b@move\n" + InspectR, Conflict + " let moved = b@move")]
    [InlineData("d2_input", Inspect + MainBody + Mk2Input + InspectR + "    local = 2\n", "")]
    [InlineData("d2_input_bad", Inspect + MainBody + Mk2Input + "    local = 2\n" + InspectR, Conflict + " local = 2")]
    [InlineData("d3_two_makers", Inspect + MainBody + TwoMakers + "    inspect(r.0)\n    inspect(r.1)\n", "")]
    [InlineData("d3_two_makers_bad", Inspect + MainBody + TwoMakers + "    let moved = b@move\n    inspect(r.1)\n", Conflict + " let moved = b@move")]
    [InlineData("d3_two_makers_bad0", Inspect + MainBody + TwoMakers + "    let moved = mk@move\n    inspect(r.0)\n", Conflict + " let moved = mk@move")]
    public void AReturnedClosuresCallReadsEachMakersImageAtAnyDepth(string form, string source, string mir)
        => AssertSides(form, source, mir, null);

    // The scaling rows' verdicts (problem-draft §4.3; A5's work: MirBorrowsTest.AMakerChainsWorkStaysLinearInItsDepth): D + 1 makers
    // called D + 1 times, the innermost result naming the outermost receiver (s_recv) or input (s_in); one record for each invalid twin.
    [Theory]
    [MemberData(nameof(Chains))]
    public void AMakerChainReadsTheOutermostImageAtEachDepth(string shape, int depth)
    {
        var receiver = shape.StartsWith("s_recv", StringComparison.Ordinal);
        var nested = string.Concat(Enumerable.Repeat(receiver ? "func [n] () => " : "func [x] () => ", depth - 1));
        var calls = string.Concat(Enumerable.Repeat("()", depth));
        var chain = Inspect + MainBody + (receiver
            ? $"    let n: i32 = 4\n    let mk = func [n] () => func [n@ref] () => {nested}n\n    let r = mk(){calls}\n"
            : $"    var local: i32 = 1\n    let mk = func (x: ref/i32) => func [x] () => {nested}x\n    let r = mk(local@ref){calls}\n");
        var (tail, mir) = shape switch
        {
            "s_recv" => (InspectR, string.Empty),
            "s_recv_bad" => ("    let moved = mk@move\n" + InspectR, Conflict + " let moved = mk@move"),
            "s_in" => (InspectR + "    local = 2\n", string.Empty),
            _ => ("    local = 2\n" + InspectR, Conflict + " local = 2"),
        };
        AssertSides($"{shape}_d{depth}", chain + tail, mir, null);
    }

    // SPEC 15.8.2, 15.3.5, 15.3.6, 15.4.4 (PLAN G2664): the Type of a `var` local that states none, over a returned Closure: at each place where
    // the definition of the Closure names one Origin in its environment and in its signature, the local's Type has one Origin, the regions it opens
    // for the Closure's Origin arguments and the Origins of its own body (A, B, ... in the order of the signature, then the environment); a `let`
    // local's regions have their values, which are one there. A Closure in the environment has the Type of the value that was captured, "its Origins
    // included" (SPEC 7.7.2), whatever local held it, so its arguments are what the outer signature names too (nested: B is t.s in both). A place of the environment that the signature reads at another
    // variance alone (contra) is a region of its own: the signature gives nothing of the cell away, and the argument may outlive it.
    [Theory]
    [InlineData("var", HeldRegion + HeldHead + HeldMaker + "    var c = mk()\n    _ = c(s0)\n" + HeldTail, "A&B A&B | A&B")]
    [InlineData("reassigned", HeldRegion + HeldHead + HeldMaker + "    var c = mk()\n    c = mk()\n    _ = c(s0)\n" + HeldTail, "A&B A&B | A&B")]
    [InlineData("tuple", HeldRegion + HeldHead + HeldMaker + "    var c = (1, mk())\n    _ = c.1(s0)\n" + HeldTail, "A&B A&B | A&B")]
    [InlineData("covariant", HeldCovariant, "A | A")]
    [InlineData("parameters", HeldParameters, "A B A B | B A")]
    [InlineData("nested", HeldNested, "A&B A&B | B A&B")]
    [InlineData("method", HeldMethod, "A&B A&B | A&B")]
    [InlineData("contra", HeldContra, "A&B | C")]
    public void AReturnedClosuresEnvironmentAndSignatureReadOneOrigin(string form, string source, string places)
    {
        var c = Compilation.CreateForTest();
        c.Prepare(TargetProfile.Windows.Target);
        c.Kotonoha.AddSource(new SourceDocument(Document, source));
        c.Bind();
        Assert.True(c.Binding.Result.IsComplete, $"{form}: {string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}"))}");
        var type = c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "g").Locals.ToArray().Single(static x => x.Name == "c").Type!;
        while (type.Kind != BoundTypeKind.Closure)
        {
            type = type.Components[^1];
        }

        List<BoundOrigin> atoms = [];
        Assert.Equal(places, $"{Places(c.Binding.ClosureSignature(type)!)} | {Places(type)}");

        string Places(BoundType closure) => string.Join(' ', closure.Components.SelectMany(Origins).Select(x => string.Join('&', Atoms(x).Select(Letter).Order())));

        IEnumerable<BoundOrigin> Origins(BoundType part)
            => (part.Origin is { } own ? new[] { own } : []).Concat(part.OriginArguments).Concat(part.Components.SelectMany(Origins));

        char Letter(BoundOrigin atom)
        {
            if (!atoms.Contains(atom))
            {
                atoms.Add(atom);
            }

            return (char)('A' + atoms.IndexOf(atom));
        }

        static IReadOnlyList<BoundOrigin> Atoms(BoundOrigin origin) => origin.Operands.Count == 0 ? [origin] : origin.Operands;
    }

    // The returned Closure at a Callable proof or an erasure (problem-draft §4.4; SPEC 8.10, 10.7, 15.4.3 rule 3, 7.7.4): its result keeps
    // its own input or no Origin (valid); a result over the maker's ρ or input is Unknown (...AtACallableProof below). An erasure needs an Owned
    // environment, which only Origins decide, so selection does not read it (SPEC 10.1, O-1228 (A)): a result borrowing the local maker's capture is
    // the argument's own record at the selected `apply` (q10; SPEC 7.7.4, 15.6.5).
    [Theory]
    [InlineData(
        "q1_noorigin",
        CallableI32 + Use + "    var local: i32 = 1\n    let outer = func (x: ref/i32) => func [x] () => x@follow\n    let a = outer(local@ref)\n" + ApplyRef + MainUnit,
        "",
        null)]
    [InlineData(
        "q6_follow",
        CallableI32 + Use + "    let n: i32 = 1\n    let outer = func [n] () => func [n@ref] () => n@follow\n    let a = outer()\n" + ApplyRef + MainUnit,
        "",
        null)]
    [InlineData("q6_input_result", InputResult, "", null)]
    [InlineData("q4_erased", Apply + Use + "    let outer = func (x: i32) => func [x] () => x\n    let a = outer(3)\n    let r = apply(a)\n" + MainUnit, "", null)]
    [InlineData(
        "q10_erased_receiver",
        Apply + Use + "    let n: i32 = 1\n    let outer = func [n] () => func [n@ref] () => n@follow\n    let a = outer()\n    let r = apply(a)\n" + MainUnit,
        "UnsatisfiedConstraint_Kd let r = apply(a)",
        "UnsatisfiedConstraint_Kd a")]
    public void AReturnedClosureKeepsItsImagesAtACallableProofOrAnErasure(string form, string source, string mir, string? published)
        => AssertSides(form, source, mir, published);

    // SPEC 7.7.4, 15.3.4, 15.8.2 (DECISIONS R4-M159): a returned Closure that is handed to a Function Type input gives it the signature that its call has here, whose Origins
    // are its maker's call's, never those of its maker's body: the arguments beside it are judged as those of the direct call. The capture of SlotCall is not Owned,
    // which the Function Type alone needs.
    [Theory]
    [InlineData(InputHead + "    y outlives x\n" + InputCall, "hand(g@move, y)", "g(y)", "", "")]
    [InlineData(InputHead + InputCall, "hand(g@move, y)", "g(y)", "", "UnprovenOriginRelation_Kd y")]
    [InlineData(SlotHead + "    y outlives x\n" + SlotCall, "apply(g@move, y1@uniq, c0@uniq)", "g(y1@uniq, c0@uniq)", "UnprovenConstraint_Kd g@move", "")]
    [InlineData(SlotHead + SlotCall, "apply(g@move, y1@uniq, c0@uniq)", "g(y1@uniq, c0@uniq)", "UnprovenConstraint_Kd g@move; ", "UnprovenOriginRelation_Kd y1@uniq")]
    public void AReturnedClosureHandedToAFunctionTypeIsReadAsItIsCalled(string source, string handed, string called, string captured, string records)
        => Assert.Equal((captured + records, records), (Records(source.Replace("CALL", handed)), Records(source.Replace("CALL", called))));

    // SPEC 15.8.2, 15.6.4 (PLAN G3872, G4188): a maker that a Callable clause calls gives its Closure, or a function's item, with the Origin that its result
    // publishes for a borrow of its body's local at an input: only `static` outlives it, and p does, as where the maker is called directly. (The located limit
    // before, since the signature named an Origin that no call of the maker had imaged.) The item has a record of its own where it is written, since its Type
    // argument is not `static`.
    [Theory]
    [InlineData("func [] (x: ref{r}/i32) -> i32 => 0", "run(mk@move)", "")]
    [InlineData("sink<ref{r}/i32>", "run(mk@move)", "UnsatisfiedOriginRelation_Kd sink<ref{r}/i32>")]
    [InlineData("func [] (x: ref{r}/i32) -> i32 => 0", "mk()", "")]
    [InlineData("func [] (x: ref/i32) -> i32 => 0", "run(mk@move)", "")]
    public void ARuleThatACallableClauseFetchesIsCalled(string rule, string fetch, string records)
        => Assert.Equal(records, Records("func sink<T>(x: T) -> i32 => 0\nfunc run<F, R>(f: F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc k(p: ref{static}/i32) -> i32\n" +
            $"    let mk = func [] ()\n        let n: i32 = 1\n        let r = n@ref\n        return {rule}\n    let h = {fetch}\n    return h(p)\n" + MainUnit));

    // SPEC 15.4.3 rule 3, 15.6.1, 10.7: `Callable<() -> ref/i32>` has no borrowed input, so its omitted result Origin is `static`, and a
    // result over the maker's ρ (q2, q6) or input (q3, q9) would have to outlive it. The Origin part of that Callable compatibility is
    // judged from premises alone, so it is Proven or Unknown (SPEC 15.6.1), and Unknown is a Constraint failure inside a Callable
    // Constraint: UnprovenConstraint_Kd at the argument, dev's verdict. Counted rows since the owner's answer to PLAN G326 (2026-10-31,
    // verbatim 「すべて推奨の内容でお願いします」: SPEC 15.6.1 governs, G326 is no defect), which replaces K4's PendingG326 and K1's Refuted
    // reading (UnsatisfiedConstraint_Kd).
    [Theory]
    [InlineData("q2_nested", CallableRef + Use + "    let outer = func (x: i32) => func [x] () => func [x@ref] () => x\n    let m = outer(3)\n    let a = m()\n" + ApplyRef + MainUnit)]
    [InlineData("q3_input", CallableRef + Use + InputMaker + "    let a = outer(local@ref)\n" + ApplyRef + MainUnit)]
    [InlineData("q6_receiver", CallableRef + Use + "    let n: i32 = 1\n    let outer = func [n] () => func [n@ref] () => n\n    let a = outer()\n" + ApplyRef + MainUnit)]
    [InlineData(
        "q9_called",
        "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    _ = f()\n    return 0\n" + Use + InputMaker + "    let a = outer(local@ref)\n" + ApplyRef + MainUnit)]
    public void AReturnedClosureKeepsItsImagesAtACallableProof(string form, string source)
        => Assert.Equal((form, $"{nameof(DiagnosticCode.UnprovenConstraint_Kd)} a@ref"), (form, Records(source)));

    // Raw-layer positions (problem-draft §4.5; SPEC 5.7, 15.6.5): a raw layer's image of the maker's input or receiver is returned or
    // stored; with no Origin stated every image fits (a16, a18_gen, a19), and a stated one is the layer's own error (below).
    // a18_gen stores the image through the Type argument raw/i32 the result's Type expression writes, bounded by its pointee i32;
    // a18_raw_input_store, its filed form, stores it in Holder.p, a raw Field, which retains
    // nothing (S2-h2), and no call stores through a pointer of its own there (S2-h3; S1-h16 removes 5.7 Calls), so `local = 2` is
    // valid: V, FIRST A2 (O-609's S2 supersedes O-528 (a)).
    // The returned or stored image is a raw pointer, which carries no Loan (S2-h13), so the bad rows' Loan conflict at the local's (a20:
    // the outer Closure's) declaration went, FIRST A3b (raw-c ruling 90). From raw C C1b-2b a raw layer states no Origin but the owning
    // mark (S1-h44): each stated layer is one InvalidOriginBinding_Kd at its declaration, the Refuted relations resting on the failed Type
    // go (record selection; a17_bad, a17_static_bad, a18_bad, a20), and `var t`'s `= null` over its failed layer Type is the dependent
    // UnresolvedBinding_Kd (raw-c ruling 89 X1), so w1_raw_retain_bad, V from A3b, is I again (V -> I, RC-F76 6).
    [Theory]
    [InlineData("a16_raw_input", "func use() -> i32\n    var local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    let p = a()\n    return 0\n" + MainUnit, "", null)]
    [InlineData("a17_raw_input_ret", RawReturnH + RawInput + "    let a = outer(q)\n    return a()\n" + MainUnit, Invalid + " func h(q: ref/i32) -> raw{q}/i32", null)]
    [InlineData(
        "a17_bad",
        RawReturnH + "    let local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    return a()\n" + MainUnit,
        Invalid + " func h(q: ref/i32) -> raw{q}/i32",
        Invalid + " raw{q}/i32")] // I by its stated layer, published as its record (record selection: the Refuted relation goes), FIRST C1b-2b.
    [InlineData(
        "a17_static_bad",
        "func h() -> raw{static}/i32\n    let local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    return a()\n" + MainUnit,
        Invalid + " func h() -> raw{static}/i32",
        Invalid + " raw{static}/i32")] // I by its stated layer, published as its record (record selection: the Refuted relation goes), FIRST C1b-2b.
    [InlineData("a18_raw_input_store", RawStore, "", null)]
    [InlineData("a18_gen", RawStoreGeneric, "", null)]
    [InlineData("a18_ok", RawOut + RawInput + "    let a = outer(q)\n    out@follow = a()\n" + MainUnit, Invalid + " func h(q: ref/i32, out: uniq/raw{q}/i32)", null)]
    [InlineData(
        "a18_bad",
        RawOut + "    let local: i32 = 1\n" + RawInput + "    let a = outer(local@ref)\n    out@follow = a()\n" + MainUnit,
        Invalid + " func h(q: ref/i32, out: uniq/raw{q}/i32)",
        Invalid + " raw{q}/i32")] // I by its stated layer, published as its record (record selection: the Refuted relation goes), FIRST C1b-2b.
    [InlineData("a19_raw_receiver", "func use() -> i32\n" + RawReceiver + "    let a = outer()\n    let p = a()\n    return 0\n" + MainUnit, "", null)]
    [InlineData(
        "a20_raw_receiver_ret_bad",
        RawReturnH + RawReceiver + "    let a = outer()\n    return a()\n" + MainUnit,
        Invalid + " func h(q: ref/i32) -> raw{q}/i32",
        Invalid + " raw{q}/i32")] // I by its stated layer, published as its record (record selection: the Refuted relation goes), FIRST C1b-2b.
    [InlineData("a21_raw_in_ref_store", RawInRefStore, Invalid + " var p: ref{s}/raw{s}/i32; " + Invalid + " public init(p: ref{s}/raw{s}/i32) => self.p = p", null)]
    [InlineData("w1_raw_retain", RawRetain + "    usep(t)\n    local = 2\n", RawRetainRecords, null)]
    [InlineData("w1_raw_retain_bad", RawRetain + "    local = 2\n    usep(t)\n", RawRetainRecords, null)] // I (V -> I, RC-F76 6): its stated layers, FIRST C1b-2b; V from A3b (S2-h13, S2-h2, S1-h16).
    public void AReturnedClosureKeepsItsImagesInARawLayer(string form, string source, string mir, string? published)
        => AssertSides(form, source, mir, published);

    // SPEC 3.2.1, 15.3.4 (DECISIONS R4-M159, BU-73; G353's review B1): a Closure Type's Origin arguments are every enclosing atom its
    // signature names, also in a part after a Closure part of a Tuple result (`(func () => r, func () => s)`), so each later use reads
    // its maker's image of `s`: a1-a3 keep dev's records, a2 and a3 without the conflict that rests on theirs (15.6.5), the valid a5, a6,
    // a8 and a9 keep dev's verdicts (the old analysis' stop on the default side), and a10, its Closure part last, is the control.
    [Theory]
    [InlineData("a1", "func f(a: ref{static}/i32, b: ref/i32) -> i32\n" + TwoParts + "    let mk = outer(a, b)\n    return need(mk().1)\n", UnprovenOwned + " return need(mk().1)", UnprovenOwned + " need(mk().1)")]
    [InlineData("a2", "func f(a: ref{static}/i32) -> ref{static}/i32\n    let x = 5\n" + TwoParts + "    let mk = outer(a, x@ref)\n    return mk().1()\n", Conflict + " let x = 5; " + Unsatisfied + " return mk().1()", Unsatisfied + " mk().1()")]
    [InlineData("a3", "func f(a: ref{static}/i32) -> ref{static}/i32\n    let x = 5\n" + RefPart + "    let mk = outer(a, x@ref)\n    return mk().1\n", Conflict + " let x = 5; " + Unsatisfied + " return mk().1", Unsatisfied + " mk().1")]
    [InlineData("a5", "func f(a: ref{static}/i32) -> ref{static}/i32\n" + TwoParts + "    let mk = outer(a, a)\n    return mk().1()\n", "", null)]
    [InlineData("a6", "func f(a: ref/i32, b: ref/i32) -> i32\n" + TwoParts + "    let mk = outer(a, b)\n    let p = mk()\n    return 1\n", "", null)]
    [InlineData("a8", "func f(a: ref{static}/i32) -> ref{static}/i32\n" + RefPart + "    let mk = outer(a, a)\n    return mk().1\n", "", null)]
    [InlineData("a9", "func f(a: ref{static}/i32, b: ref{static}/i32) -> i32\n" + SignaturePart + "    let mk = outer(a, b)\n    return need(mk@move)\n", "", null)]
    [InlineData("a10", "func f(a: ref{static}/i32, b: ref{static}/i32) -> i32\n" + LastPart + "    let mk = outer(a, b)\n    return need(mk@move)\n", "", null)]
    public void AClosuresImagesReachEveryPartAfterAClosurePart(string form, string source, string mir, string? published)
        => AssertSides(form, ConcreteClosureTest.NeedOwned + source + MainUnit, mir, published);

    // A program's MIR side after Binding and the analysis, each program parse-clean: the MIR side (MirTargetSide.MirSide), Binding's
    // records and the MIR's, is exactly `mir`: each Error record as its code and the trimmed source line its subject starts on, in source
    // order. A verdict Binding owns, an Origin relation at a returned or stored value or a Callable or erasure constraint, is published
    // as well: the published records are exactly `published`, code and span (an Origin relation's record is A5's one at the value, R7-O1
    // H; its twin at the statement, H0b §5.4, R4-M108, went with Binding's record). A returned or stored image of a local's Borrow also
    // shows the Loan conflict at that storage's end, on the MIR side alone: the failed relation passes no Loan (SPEC 15.6.5's `store`),
    // so the conflict derived from it is listed there and one record is published (i1, i5, a2, a3).
    private static void AssertSides(string form, string source, string mir, string? published)
    {
        var c = VerifiedSpecExampleTest.Bind(source);
        var side = MirTargetSide.MirSide(c).Select(static x => (x.Code, x.Node)).ToArray();
        Assert.True(mir == Lines(source, side), $"{form}: MIR side\n  expected: {mir}\n  observed: {Lines(source, side)}");
        if (published is not null)
        {
            Assert.True(published == Records(source), $"{form}: published\n  expected: {published}\n  observed: {Records(source)}");
        }
    }

    // A side's Error records as their codes and the trimmed source lines their subjects start on (a record outside the program as its
    // location), in source order.
    private static string Lines(string source, IEnumerable<(DiagnosticCode Code, Koto Node)> side)
        => string.Join("; ", Errors(side).OrderBy(static x => x.Node.Span.Start).Select(x => x.Node.CodeContext?.SourceDocument?.Path == Document
            ? $"{x.Code} {Line(source, x.Node.Span.Start)}" : $"{x.Code} {CompilationTestHelper.Location(x.Node)}"));

    private static (DiagnosticCode Code, Koto Node)[] Errors(IEnumerable<(DiagnosticCode Code, Koto Node)> side)
        => [.. side.Where(static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Severity == DiagnosticSeverity.Error)];

    // The trimmed text of the source line holding an offset.
    private static string Line(string source, int offset)
    {
        var start = offset == 0 ? 0 : source.LastIndexOf('\n', offset - 1) + 1;
        var end = source.IndexOf('\n', offset);
        return source[start..(end < 0 ? source.Length : end)].Trim();
    }
}
