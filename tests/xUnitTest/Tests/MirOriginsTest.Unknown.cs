// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// A5's Origin stratum, Unknown part (2a0-D §6.3, §6.4; docs/dev/DECISIONS.md R4-M114): a chain or edge between fixed Origins the body's
// premises do not derive is UnprovenOriginRelation_Kd at its last edge's site, judged with its part's oracle under the borrow binders its
// class's views share; a class's arena is admitted by MirDataflow.Within.
public sealed partial class MirOriginsTest
{
    // audit-origins row 7 (r7-inv): an invariant `==` at a local's annotation whose one direction the clause proves. The annotation's
    // well-formedness bounds its omitted outer Origin, whose candidate satisfies it (SPEC 15.3.6, 15.6.1; R7-O2 A4-L).
    private const string R7Inv = "func f(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during b)) -> ()\n    origin b outlives a\n" +
        "    let z: uniq/(ref/i32 during a) = y\n";

    // A Phantom slot is invariant (SPEC 15.3.5, S1015 item 28): passing `Tag{p}` as `Tag{q}` needs `a == b`.
    private const string Phantom = "struct Tag {s}\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
        "func f(a: ref/i32, b: ref/i32, x: Tag{p}, k: (Tag{q}) -> i32) -> i32\n    origin p.s == a\n    origin q.s == b\n    return k(x@move)\n";

    // The ledger's e3312717bde0: two well-formedness rows of one call's result.
    private const string TwoRows = "func pk(p: ref/i32, q: ref/i32, r: ref/i32, keep: uniq/(ref/i32 during p)) -> " +
        "(Option<ref/(ref/i32 during q) during p>, Option<ref/(ref/i32 during r) during p>)\n    return (.None, .None)\n" +
        "func caller(x: ref/i32, y: ref/i32, h: ref/i32 during s, keep: uniq/(ref/i32 during s)) -> i32\n    let r = pk(h, x, y, keep)\n    return 0\n";

    // A local's Type stored through a callable Field (the ledger's cd1535825466, 597510880fb0 and cab8c776076f).
    private const string Holder = "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n";

    private const string Callback = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    // A reading cycle across two variables (LR-cyc's L6): a's upper bound x.s, a contravariant slot whose sole lower bound is a.
    private const string L6Body = "    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    a = z\n";

    private const string L6 = "func f(t: ref/i32, p: ref/i32) -> i32\n" + L6Body;

    // n1-case: L6 under a pair binder, x.s bounded below by q only where s is ref (k's layer); d carries z and a. n1v adds g, which bounds
    // x.s below by q in every case.
    private const string N1Head = "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n" +
        "    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n";

    private const string N1Tail = "    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    a = z\n    let d = func [z, a@move] () -> ref/i32 during t => z\n" +
        "    return 0\n";

    // The body of the rows s2-chain-v and s2-chain-i: r's region bounded by p and, where u is ref, z's slot; r2's by r's and, where s is
    // ref, x's slot; d carries r2's region.
    private const string S2Chain = "    s is owner or ref\n    u is owner or ref\n    var r = p\n    let c = func [r] (y2: u/U during r) -> i32 => 0\n" +
        "    r = p\n    let n = c(z@move)\n    var r2 = r\n    let e = func [r2] (y: s/T during r2) -> i32 => 0\n    r2 = r\n    let m = e(x@move)\n" +
        "    let d = func [r2] () -> ref/i32 during a => r2\n    return 0\n";

    // The bodies of (s2)'s other rows (m-s2-cond probes): r's region bounded by p and, where s is ref, x's slot o (y's fit), carried by
    // c, which returns it (s3-a1), by d (s2-capture) or by a call region of mk (s2-never); with a second binder u, z's slot too (s2-two).
    private const string S3A1 = "    s is owner or ref\n    var r = p\n    let c = func [r] (y: s/T during r) -> ref/i32 during a => r\n" +
        "    r = p\n    let b = c(x@move)\n    return 0\n";

    private const string S2Capture = "    s is owner or ref\n    var r = p\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    r = p\n" +
        "    let b = c(x@move)\n    let d = func [r] () -> ref/i32 during a => r\n    return 0\n";

    private const string S2Two = "    s is owner or ref\n    u is owner or ref\n    var r = p\n" +
        "    let c = func [r] (y: s/T during r, y2: u/U during r) -> ref/i32 during a => r\n    r = p\n    let b = c(x@move, z@move)\n    return 0\n";

    private const string PairMk = "func mk<s2/U>(x: Option<s2/U during q>, y: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n" +
        "    return $abort(\"no\")\n";

    private const string S2Never = "    s is owner or ref\n    var r = p\n    let c = func [r] (y: s/T during r) -> ref/i32 during a => mk<s/T>(.Some(y@move), r)\n" +
        "    r = p\n    let b = c(x@move)\n    return 0\n";

    private const string S3A2 = "    s is owner or ref\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref/i32 during r => t\n    return 0\n";

    // s2-g1577's head and tail: c's line is the row's.
    private const string G1577Head = "func g<s/T>(w: ref/Option<s/T during q> during a, p: ref/i32 during static, q: ref/i32, x: s/T during q) -> i32\n" +
        "    s is owner or ref\n    T is Owned\n    var r = p\n";

    private const string G1577Tail = "    r = p\n    let b = c(x@move)\n    let d = func [r] () -> ref/i32 during a => r\n    return 0\n";

    // A Type whose slot r is contravariant (the inputs of stored functions, SPEC 15.3.5), with a pair binder of its own; the rows r5-* fit
    // h1's view into h after g is stored, and d captures h.
    private const string PairCallback = "struct C<s2/U> {r}\n    s2 is owner or ref\n    public var call: (s2/U during r) -> i32\n" +
        "    public let keep: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, keep: (ref/i32 during r) -> i32)\n" +
        "        self.call = call@move\n        self.keep = keep@move\n";

    private const string R5Head = PairCallback + "func f<s/T>(t: ref/i32, b: ref/i32, h1: C<s/T>, g: (s/T during b) -> i32) -> i32\n    s is owner or ref\n";

    private const string R5Fit = "    var h: C<s/T>{x} = h1@move\n    h.call = g@move\n";

    private const string R5Shorter = "    let d = func [h@move] (y: ref/i32 during t) -> ref/i32 during x.r => y\n    return 0\n";

    private const string R5Longer = "    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n";

    // PLAN G1584's rows: C with one stored Function Type, its slot r contravariant, and the `let` of a Tuple declaring x whose second
    // element names x.r in a pair slot (c11, c12).
    private const string LetCallback = "struct C<s2/U> {r}\n    s2 is owner or ref\n    public var call: (s2/U during r) -> i32\n" +
        "    public init(call: (s2/U during r) -> i32) => self.call = call@move\n";

    private const string LetTuple = "    let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n";

    // d-contra-param's and dv-low2-i's tails: d carries h and reads Callback's contravariant slot x.s at its longer end.
    private const string ContraParam = "    let d = func [h@move] (y: ref/i32 during x.s) -> ref/i32 during b => y\n    return n\n";

    private const string ContraLow = "    var h: C{x} = h0@move\n    let d = func [h@move] (y: ref/i32 during x.s) -> ref/i32 during b => y\n    return 0\n";

    // tw-pair's head and body: d carries r's region (s3-a1's) and reads x.r at z's annotation.
    private const string TwPairHead = PairCallback + "func f<s/T>(w: ref/Option<s/T> during a, p: ref/i32 during static, x0: s/T, h1: C<s/T>, b: ref/i32, " +
        "g: (s/T during b) -> i32) -> i32\n    s is owner or ref\n";

    private const string TwPair = "    var r = p\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    r = p\n    let n = c(x0@move)\n" + R5Fit +
        "    let d = func [r, h@move] (y: ref/i32 during x.r) -> ref/i32 during a\n        let z: ref/i32 during a = y\n        return r\n    return n\n";

    // A function whose Constraint names the set k that no relation relates: its slot is OriginKind.ConstraintSet, fixed in every body
    // (SPEC 15.3.4; DECISIONS BU-100); x and y reach the result through the local region of r, rows the stratum judges.
    private const string ConstraintSet = "contract Source\n    associate Item\nstruct Cursor {at}\n    Self is Source\n    associate Item is ref/i32 during at\n" +
        "    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\n" +
        "func f<T>(v: ref/T, x: ref/i32 during k.at, y: ref/i32";

    private const string ConstraintSetBody = ") -> ref/i32 during k.at\n    T is Source\n    T.(Source).Item is (Cursor{k}).Item\n    var r = x\n    r = y\n    return r\n";

    // A meet at the longer end of a well-formedness row (the ledger's bc801917a239).
    private const string Meet = "func g(a: ref/i32, b: ref/i32, x: ref/i32) -> i32\n    let k: Option<ref/(ref/i32 during (a and b)) during x> = .None\n    return 0\n";

    // A local Closure's parameter stored into its `var` capture of another Closure (the ledger's 8e4cca7290b1).
    private const string Closures = "func use(x: ref/i32) -> ref/i32 during x\n    let start: ref/i32 = x\n" +
        "    var inner = func [var start] (n: ref/i32 during x) -> ref/i32 during x\n        let old = start\n        start = n\n        return old\n" +
        "    var outer = func [var inner] (a: ref/i32) -> i32\n        let got = inner(a)\n        return got@follow\n    return inner(x)\n";

    // A clause bound of a local's contravariant slot (the ledger's cab8c776076f).
    private const string ClauseBound = Callback + "func f(a: ref/i32, b: ref/i32, c: ref/i32, g: (ref/i32 during a) -> i32) -> i32\n    origin c outlives a\n" +
        "    let h0 = C.init(g@move)\n    let h: C{x} = h0@move\n        origin x.s outlives b\n    return h.call(c)\n";

    // A nested function's result naming the enclosing function's fixed Origins (n-pass).
    private const string NestedPass = "func use(source: uniq/i32, bound: ref/i32) -> i32\n    origin source outlives bound\n" +
        "    func pass(value: uniq/i32 during bound) -> uniq/i32 during source\n        return value\n    return 0\n";

    // An Iterator's item Reborrowed through `self` from an exclusive Field (x-skip).
    private const string IteratorItem = "struct Cursor {source}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during source\n" +
        "    let value: uniq/i32 during source\n    public func next(self: uniq/Self) -> Option<ref/i32 during source> => .Some(self.value)\n";

    // PLAN G65's g65a: a Closure capturing a local of a function whose parameter Origin its body's Borrow of the capture is related to.
    private const string PendingHead = "func use(p: ref/i32) -> i32\n    let n: i32 = 1\n";

    // A call's substituted relation (r7-subst).
    private const string Substituted = "func keep(x: uniq/(ref/i32 during a), y: ref/i32 during b) -> ()\n    origin b outlives a\n    x@follow = y\n" +
        "func use(p: uniq/(ref/i32 during c), q: ref/i32 during d) -> ()\n    keep(p, q)\n";

    // A Field initializer's written Type argument relates the struct's Origins, which only its constructor's clause orders (SPEC 6.3.3), and
    // the same relation in the constructor's own body.
    private const string LayerHead = "group Util\n    public func count<T>() -> i32 => 0\n    public func none<T>() -> Option<T> => .None\n" +
        "struct S {a, b}\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n";

    private const string LayerInit = "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        origin a outlives b\n        self.x = x\n        self.y = y\n";

    private const string LayerCount = LayerHead + "    public let k: i32 = Util.count<ref/(ref/i32 during a) during b>()\n" + LayerInit;

    private const string LayerBody = LayerHead + LayerInit + "        let k: Option<ref/(ref/i32 during a) during b> = Util.none()\n";

    // PLAN G216 (b)'s r3 and r6: a Closure's and a local Function Type's result relating the enclosing `q` and `r`, after a head with or
    // without the clause ordering them.
    private const string EnclosingHead = "func k(q: ref/i32, r: ref/i32) -> i32\n";

    private const string EnclosingClosure = "    let h = func [] () -> Option<ref/(ref/i32 during q) during r> => Option.None\n    let o = h()\n    return 0\n";

    private const string EnclosingFunctionType = "    var h: () -> Option<ref/(ref/i32 during q) during r> = func () => Option.None\n    let o = h()\n    return 0\n";

    // Q3's rows (PLAN G1904, RS-F1a): b over y, a over p, `a = b`, and w's layer closing the cycle {a, b} where s is ref (Q3CycleS) or in
    // every case (Q3CycleAll); d then reads b at a ceiling (Q3Ceiling, `x outlives b`) or a floor (Q3Floor, `b outlives x`).
    private const string Q3Head = "func f<s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n";

    private const string Q3CycleS = "    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<s/(ref/i32 during a) during b> = .None\n";

    private const string Q3CycleAll = "    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<ref/(ref/i32 during a) during b> = .None\n";

    private const string Q3CycleR = "    var b: ref/i32 = y\n    var a: ref/i32 = p\n    b = a\n    let w: Option<s/(ref/i32 during b) during a> = .None\n";

    private const string Q3Ceiling = "    let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n    return 0\n";

    private const string Q3Floor = "    let d = func [b@move] () -> ref/i32 during x => b\n    return 0\n";

    private const string Q3Struct = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    private const string Q3LoHead = Q3Struct + "func f<s/T>(t0: ref/i32, hr: C, hq: C) -> i32\n    s is owner or ref\n    origin hq.s outlives hr.s\n";

    // b over y and k.s (e1, every case); k.s, a contravariant row whose lower bound is g's region, reads b: a reading cycle in every case.
    private const string Q3ContraNoCycle = "    var b: ref/i32 = y\n    let h0 = C.init(g@move)\n    var kk: C{k} = h0@move\n    let e1: Option<ref/(ref/i32 during k.s) during b> = .None\n";

    // Q3ContraNoCycle with k.s over b where s is ref (e2): an outlives cycle only there.
    private const string Q3Contra = Q3ContraNoCycle + "    let e2: Option<s/(ref/i32 during b) during k.s> = .None\n";

    // The owner's O-715 point 1: a over p and b, b over y, c over q and a; w1 bounds b by a where s is ref, w2 by c where t is ref.
    private const string Q3Ring = "    var a: ref/i32 = p\n    var b: ref/i32 = y\n    var c: ref/i32 = q\n    a = b\n    c = a\n    let w1: Option<s/(ref/i32 during a) during b> = .None\n    let w2: Option<t/(ref/i32 during c) during b> = .None\n";

    private const string Q3RingHead = "func f<s/T, t/U>(x: ref/i32, p: ref/i32, y: ref/i32, q: ref/i32, h: Option<t/(ref/i32 during q) during x>";

    // The owner's O-715 point 2: a's only upper bound is t's region q, which mk's pair slot bounds by p only where s is ref.
    private const string Q3Open = "func mk<s2/U>(v: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(x: ref/i32, y: ref/i32, x0: s/T during p) -> i32\n    s is owner or ref\n";

    private const string Q3OpenBody = "    let t = mk<s/T>(.Some(x0@move))\n    var b: ref/i32 = y\n    var a: ref/i32 = t\n    b = a\n    let w: Option<s/(ref/i32 during b) during a> = .None\n";

    // The owner's O-715 point 2 with no upper bound: b over y and k.s (e1, every case), k.s a covariant slot of a `.None` local, so no
    // upper bound in any case.
    private const string Q3NoBound = "struct C {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    origin y outlives x\n    var b: ref/i32 = y\n    var kk: Option<C{k}> = .None\n    let e1: Option<ref/(ref/i32 during k.s) during b> = .None\n";

    private const string Q3LoBody = "    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    let e1: Option<ref/(ref/i32 during x.s) during y.s> = .None\n    let e2: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let d = func [xk@move] () -> i32\n        let e4: Option<ref/(ref/i32 during x.s) during t0> = .None\n        return 0\n    return 0\n";

    // SPEC 15.6.5: a chain or edge between fixed Origins that the premises do not derive is Unknown at its last edge's site, Reason (fixed
    // source, fixed target): r7-inv's fit (one direction of its `==`; R7-M113, R7-O2 A4-L's Q-B), a chain through a local region (the j-f chain), a meet at the
    // longer end split per operand (bc801917a239), two well-formedness rows of one call (e3312717bde0), a Phantom slot's `==` failing both
    // ways (one problem with Equality set), a local's callable store (cd1535825466, 597510880fb0, cab8c776076f), a Closure's parameter fit
    // (8e4cca7290b1; the inner Closure's store of its parameter into its `var` capture of the `let` local `start` holds: the body carries
    // start's region, a fixed Origin equal to its candidate x, R7-O2 A1 with SPEC 15.6.5's Closure sentence, O-443 (a)), a Reborrow through a local's layers, which Binding names by their meet (p1: one problem at the return; rejected
    // since G226, DECISIONS BU-27, closing PLAN G192), and a Field initializer's relation that only the constructor's clause would
    // prove: the layer's part is judged under the Type's public premises (SPEC 6.3.3; DECISIONS R4-M101 E4, R4-M110, R4-M114), also where
    // its written Type is a local's (PLAN G215's twin), with a constructor and in a constructorless layer's body (DECISIONS R7-M115); a nested result's relation among enclosing Origins, the containing declaration's,
    // judged by the body's oracle (PLAN G216 (b)'s r3 and r6, SPEC 15.3.4), p4's value call without its clause (SPEC 15.6.4), and an
    // unrelated Constraint set's slot, fixed in the body, reached from an input no premise relates to it (DECISIONS BU-100).
    [Theory]
    [InlineData(R7Inv, "y: a > b")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    var r = x\n    r = y\n    return r\n", "r: in0 > in1")]
    [InlineData(Meet, "ref/(ref/i32 during (a and b)) during x: in0 > in2", "ref/(ref/i32 during (a and b)) during x: in1 > in2")]
    [InlineData(TwoRows, "pk(h, x, y, keep): in0 > s", "pk(h, x, y, keep): in1 > s")]
    [InlineData(Phantom, "x@move: in0 == in1")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h: H{x} = H.init(a)\n        origin x.s == b\n    return 0\n", "H.init(a): in0 > in1")]
    [InlineData(Holder + "func use(a: ref/i32, b: ref/i32, h0: H{p}, k: (H{q}) -> i32) -> i32\n    origin p.s == a\n    origin q.s == b\n    return k(h0@move)\n", "h0@move: in0 > in1")]
    [InlineData(ClauseBound, "h0@move: in2 > in1")]
    [InlineData(Closures, "a: closure.in0 > in0")]
    [InlineData("func f(p: uniq/(uniq/i32 during a) during b) -> uniq/i32 during a\n    var q = p\n    return q@follow@follow@uniq\n", "q@follow@follow@uniq: b > a")]
    [InlineData(LayerCount, "ref/(ref/i32 during a) during b: a > b")]
    [InlineData("struct Pair {a, b}\n" + PairInit + InitP, "ref/(ref/i32 during b) during a: b > a")]
    [InlineData("struct Pair {a, b}\n" + PairInit, "ref/(ref/i32 during b) during a: b > a")]
    [InlineData(EnclosingHead + EnclosingClosure, "ref/(ref/i32 during q) during r: in0 > in1")]
    [InlineData(EnclosingHead + EnclosingFunctionType, "ref/(ref/i32 during q) during r: in0 > in1")]
    [InlineData("func call(a: ref/i32, s: ref/(ref/i32 during b)) -> i32\n" + ValueCall, "s: b > in0")]
    [InlineData(ConstraintSet + ConstraintSetBody, "r: in2 > k")]
    [InlineData(Callback + L6 + "    let d = func [a@move] (y: ref/i32 during t) -> ref/i32 during a => y\n    return 0\n", "y: in0 > Inference")] // l6-i: I (SPEC 15.6.5): a = (p and x.s), and no premise gives `t outlives p`
    [InlineData(Callback + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin p outlives t\n" + L6Body + "    let d = func [a@move] () -> ref/i32 during t => a\n    return 0\n", "a: Inference > in0")] // l6-n4p: I (SPEC 15.3.6, 15.6.5): a is no proven lower bound of x.s, a fixed Origin with no premise against t
    public void AChainBetweenFixedOriginsThePremisesDoNotDeriveIsUnknown(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // SPEC 15.6.5's valid counterparts: the clause proves both directions of the `==` (r7-inv-eq), the result names the meet of the
    // region's sources, a meet's operands outlive the target, a Reborrow's containment in the layers its name meets (c-cut, SPEC 15.6.3's
    // cut), a pair layer's well-formedness under its premise, the constructor's own body judged under its clause, and a nested result's
    // relation among enclosing Origins under the containing declaration's clause (PLAN G216 (b)'s r3 and r6), and an unrelated
    // Constraint set's slot reached only from inputs of that slot (DECISIONS BU-100).
    [Theory]
    [InlineData("func f(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during b)) -> ()\n    origin a == b\n    let z: uniq/(ref/i32 during a) = y\n")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during (x and y)\n    var r = x\n    r = y\n    return r\n")]
    [InlineData("func g(a: ref/i32, b: ref/i32, x: ref/i32) -> i32\n    origin a outlives x\n    origin b outlives x\n" +
        "    let k: Option<ref/(ref/i32 during (a and b)) during x> = .None\n    return 0\n")]
    [InlineData("func cut(r: uniq/(ref/(uniq/i32 during a) during b) during c) -> ref/i32 during b\n    return r@follow@follow@follow@ref\n")]
    [InlineData("func f<s/T>(x: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    origin x outlives y\n    let k: Option<s/(ref/i32 during x) during y> = .None\n    return 0\n")]
    [InlineData(LayerBody)]
    [InlineData(EnclosingHead + "    origin q outlives r\n" + EnclosingClosure)]
    [InlineData(EnclosingHead + "    origin q outlives r\n" + EnclosingFunctionType)]
    [InlineData(ConstraintSet + " during k.at" + ConstraintSetBody)]
    [InlineData(Callback + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin t outlives p\n" + L6Body + "    let d = func [a@move] (y: ref/i32 during t) -> ref/i32 during a => y\n    return 0\n")] // l6-v: V (SPEC 15.6.5): a = (p and x.s), and t outlives p by the premise
    public void ARelationThePremisesDeriveHasNoUnknown(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.Empty(Origins(c));
    }

    // SPEC 15.6.5 (R7-O1 H; DECISIONS draft "A body's Origin relations are judged by A5 alone", superseding 2a0-D D1's fixed-fixed clause):
    // a relation whose ends are fixed where Binding forms it is a row of the body that the stratum judges, at the value, and never
    // Binding's record (fail-before: Binding's UnprovenOriginRelation_Kd and no problem of the stratum): j-f, j-pick (each case), c-detach
    // (SPEC 15.5), c-box, c-peekU, c-pair (each case), n-pass, x-skip (an Iterator's item Reborrowed through `self`), p1's direct form; so
    // is a relation formed over a Closure's pending receiver atoms, a row like any other (rv/env-store; g65a annotated, its record at the
    // initializer by D5, and returned; g6b).
    [Theory]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let r = x\n    return r\n", "r")]
    [InlineData("struct Box<E>\n    public let item: E\nfunc pick<s/T>(b: ref/Box<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n    s is owner or ref\n    return x\n", "x")]
    [InlineData("struct UniqView<T> {source}\n    let data: uniq/T during source\n    func detach(self: uniq/Self) -> uniq/T during self.source\n        return self.data\n", "self.data")]
    [InlineData("struct Box<E>\n    public let item: E\nfunc f(b: uniq/Box<uniq/i32 during a> during c) -> uniq/i32 during a\n    return b.item@follow@uniq\n", "b.item@follow@uniq")]
    [InlineData("func peekU(r: ref/(uniq/i32 during a) during b) -> ref/i32 during a\n    return r@follow@follow@ref\n", "r@follow@follow@ref")]
    [InlineData("func pd<s/T>(p: s/(uniq/i32 during a) during b) -> uniq/i32 during a\n    s is owner or uniq\n    return p@follow@follow@uniq\n", "p@follow@follow@uniq")]
    [InlineData(NestedPass, "value")]
    [InlineData(IteratorItem, "self.value")]
    [InlineData("func f(p: uniq/(uniq/i32 during a) during b) -> uniq/i32 during a\n    return p@follow@follow@uniq\n", "p@follow@follow@uniq")]
    [InlineData(EnvStore, "x@ref")]
    [InlineData(PendingHead + "    let c = func [n] () -> i32\n        let r: ref/i32 during p = n@ref\n        return 0\n    return 0\n", "n@ref")]
    [InlineData(PendingHead + "    let c = func [n] () -> ref/i32 during p => n@ref\n    return 0\n", "n@ref")]
    [InlineData("func use(p: uniq/i32, q: uniq/(uniq/i32 during p)) -> i32\n    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n", "p")]
    public void ARelationBetweenFixedOriginsIsTheStratums(string source, string site)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Failure == BindingFailure.OriginRelation);
        Assert.Contains(Found(c.BuildMir()), x => x.Problem.Code == DiagnosticCode.UnprovenOriginRelation_Kd && c.SyntaxOf(x.Problem.Subject).ToString()!.Split('\n')[0].Trim() == site);
    }

    // SPEC 15.6.1, 15.6.4 step 3, 15.6.5 (R7-O1 b1; DECISIONS draft "A body's Origin relations are judged by A5 alone"): a selected call's
    // relation, an argument's fit, a substituted clause or a fresh Origin's `==`, is a row of the body that the stratum judges, Binding's
    // record never (fail-before: Binding's UnprovenOriginRelation_Kd and no problem of the stratum): r7-subst's call, c1b's pinned clause,
    // c2's argument, c22's `==`, and E2's case (a), a Closure's argument over an enclosing call's result resolved to a fixed Origin; E2's case
    // (b), a Closure's argument over an enclosing call's unsolved region (the Front's r2f_call), is the nested-body limit (DECISIONS BU-51's
    // twelfth amendment, the owner's (i)): Unsupported_Kd, the call's own UnprovenConstraint_Kd beside it.
    [Theory]
    [InlineData(Substituted, "q", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func need(x: uniq/(ref/i32 during a), y: ref/i32 during b)\n    origin b outlives a\n    return\nfunc f(q: ref/i32, p: ref/i32, slot: uniq/(ref/i32 during q))\n    need(slot, p)\n", "p", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func put(slot: uniq/(ref/i32 during a), value: ref/i32 during a)\n    slot@follow = value\nfunc f(q: ref/i32, p: ref/i32, slot: uniq/(ref/i32 during q))\n    put(slot, p)\n", "p", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func eq(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during a))\n    return\nfunc f(p: ref/i32, q: ref/i32, s1: uniq/(ref/i32 during p), s2: uniq/(ref/i32 during q))\n    eq(s1, s2)\n", "s2", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func put(slot: uniq/(ref/i32 during a), value: ref/i32 during a)\n    slot@follow = value\nfunc id(x: ref/i32 during a) -> ref/i32 during a => x\nfunc g(p: ref/i32, q: ref/i32) -> ()\n    let r = id(p)\n    let k = func [r] (s: uniq/(ref/i32 during q)) => put(s, r)\n", "r", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData("func put(slot: uniq/(ref/i32 during a), value: ref/i32 during a) -> i32 => 0\nfunc mk4(p: Option<ref/(ref/i32 during a) during b>, y: ref/i32 during b, f: (uniq/(ref/i32 during a)) -> i32) -> i32 => 0\nfunc k(t: ref/i32, u: ref/i32) -> i32\n    return mk4(.None, t, func [u] (s) => put(s, u))\n", "u", DiagnosticCode.Unsupported_Kd)]
    public void ACallPositionsRelationIsTheStratums(string source, string site, DiagnosticCode code)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Failure == BindingFailure.OriginRelation);
        Assert.Contains(Found(c.BuildMir()), x => x.Problem.Code == code && c.SyntaxOf(x.Problem.Subject).ToString()!.Split('\n')[0].Trim() == site);
    }

    // SPEC 15.3.6, 15.6.1, 15.6.5, 23.1.2 ((s2); DECISIONS R7-M186): an entry of a carried region present only under its Condition is
    // judged under the class's borrows joined with that Condition. s2-chain-v (V): d carries r2's region, whose upper entries are r's
    // region (every case) and s's slot o_s (where s is ref), and in turn r's, whose entries are `static` and o_u (where u is ref); w's and
    // v's slots give o_s and o_u outliving a in the cases that hold them, so nothing is Unknown (two before: both read under no borrow).
    // s2-chain-i (I; w: ref/i32): where s is ref o_s has no premise, the label's one Unknown; o_u's goes, since r's region outlives a in
    // both cases of u. It guards the reading's range: r's entry precedes o_s's in source order, so a nested reading of r's region that
    // overwrote r2's entries would read o_u in place of o_s and accept it.
    // The other rows (m-s2-cond r2.6, r3.6, r4.6). V, each Unknown before (read under no borrow): s3-a1 (c returns r's region against
    // a; where s is ref, o outlives a by w's well-formedness), s2-two (o_s and o_u, each under its own binder), s2-capture (d captures r
    // without naming it), s2-g1577-v (c returns r against q, d against a; x's slot a_q outlives both where s is ref) and s2-never (c's own
    // call fits y under s's case, so its views split; the owner class reads o's entry as the ref class does). Their I twins name no
    // premise for the slot (w or v: ref/i32): one Unknown each, s2-two-i's o_u beside o_s's (A5's split on B), s2-g1577's c's, at q,
    // where s is owner (R5; d's goes). Guards that (s2) leaves: d-contra-param and dv-low2-i (x.s is contravariant and d reads its
    // candidate, h1.s or a, which reaches nothing; each failed source is its value, h1.s or a, LowerEnds' L_0 split, PLAN G1667),
    // r5-192-i, r5-193-i and r5-exist-i (x.r is contravariant, SPEC 15.3.5, with the lower bounds h1.r in every case and b where s is
    // ref; r5-193-i's failed source is split as L_0, h1.r, never as case 0's b). tw-pair-i keeps one record, at z's fit of x.r; tw-pair-v
    // is accepted (PLAN G1584: x.r's lower bound in each case). r's region at `return r` holds (two before).
    [Theory]
    [InlineData("func k<s/T, u/U>(w: ref/Option<s/T> during a, v: ref/Option<u/U> during a, p: ref/i32 during static, x: s/T, z: u/U) -> i32\n" + S2Chain)]
    [InlineData("func k<s/T, u/U>(w: ref/i32 during a, v: ref/Option<u/U> during a, p: ref/i32 during static, x: s/T, z: u/U) -> i32\n" + S2Chain, "r2: s > a")]
    [InlineData("func k<s/T>(w: ref/Option<s/T> during a, p: ref/i32 during static, x: s/T) -> i32\n" + S3A1)]
    [InlineData("func k<s/T>(w: ref/i32 during a, p: ref/i32 during static, x: s/T) -> i32\n" + S3A1, "r: s > a")]
    [InlineData("func k<s/T, u/U>(w: ref/Option<s/T> during a, v: ref/Option<u/U> during a, p: ref/i32 during static, x: s/T, z: u/U) -> i32\n" + S2Two)]
    [InlineData("func k<s/T, u/U>(w: ref/Option<s/T> during a, v: ref/i32 during a, p: ref/i32 during static, x: s/T, z: u/U) -> i32\n" + S2Two, "r: u > a", "r: s > a")]
    [InlineData("func k<s/T>(w: ref/Option<s/T> during a, p: ref/i32 during static, x: s/T) -> i32\n" + S2Capture)]
    [InlineData("func k<s/T>(w: ref/i32 during a, p: ref/i32 during static, x: s/T) -> i32\n" + S2Capture, "r: s > a")]
    [InlineData(G1577Head + "    let c = func [r] (y: s/T during r) -> ref/i32 during q => r\n" + G1577Tail)]
    [InlineData(G1577Head + "    let c = func [r, q] (y: s/T during r) -> ref/i32 during r => q\n" + G1577Tail, "q: in2 > Inference")]
    [InlineData(PairMk + "func k<s/T>(w: ref/Option<s/T> during a, p: ref/i32 during static, x: s/T) -> i32\n" + S2Never)]
    [InlineData(PairMk + "func k<s/T>(w: ref/i32 during a, p: ref/i32 during static, x: s/T) -> i32\n" + S2Never, "mk<s/T>(.Some(y@move), r): s > a")]
    [InlineData(Callback + "func f(b: ref/i32, h1: C, p: ref/i32 during static) -> i32\n    var h: C{x} = h1@move\n    let n = h.call(p)\n" + ContraParam, "y: in1 > in0")]
    [InlineData(Callback + "func f(a: ref/i32, b: ref/i32, g: (ref/i32 during a) -> i32) -> i32\n    let h0 = C.init(g@move)\n" + ContraLow, "y: in0 > in1")]
    [InlineData(R5Head + "    origin b outlives h1.r\n    origin t outlives h1.r\n" + R5Fit + R5Shorter, "y: in0 > Inference")]
    [InlineData(R5Head + "    origin b outlives h1.r\n    origin b outlives t\n" + R5Fit + R5Longer, "y: in2 > in0")]
    [InlineData(R5Head + "    origin h1.r outlives t\n" + R5Fit + R5Longer, "y: Inference > in0")]
    [InlineData(TwPairHead + "    origin b outlives h1.r\n    origin h1.r outlives a\n" + TwPair)]
    [InlineData(TwPairHead + "    origin h1.r outlives a\n" + TwPair, "y: Inference > a")]
    public void AConditionalEntryIsJudgedUnderItsCondition(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // PLAN G1667 (SPEC 15.6.5, 15.3.6 :445): where s is owner k's `x.s outlives q` is absent and a, on the reading cycle {a, x.s}, is no
    // proven lower bound of x.s, so x.s has no candidate there and `=> z` leaves `x.s outlives t` unproven: x.s's lower bounds are read
    // in each case (LowerEnds), so its value with no pair binder named (L_0) and in the case with every binder a borrow differ, and A5's
    // split reads L_0, none (accepted before through case 0's q). Its V twin n1v: g bounds x.s below by q in every case, so the owner
    // case's read, the pass over the regions of x.s's mark, gives q.
    [Theory]
    [InlineData(Callback + N1Head + N1Tail, "z: Inference > in2")] // n1-case: I (SPEC 15.6.5, 15.3.6): in the owner case a is no proven lower bound of x.s
    [InlineData(Callback + N1Head + "    let g: ref/i32 during q = z\n" + N1Tail)] // n1v: V (SPEC 15.2.3 :205, 15.3.6 :443, :445): in each case q, proven to outlive a, is x.s's strongest lower bound, so x.s = q outlives t
    public void AReadingCycleUnderAPairBinderIsJudgedInEachCase(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // PLAN G1904 (RS-F1a, Q3; SPEC 15.3.6, 8.15.2): two regions are one variable in a case only where they lie on one outlives cycle of
    // that case's edges; a member off the cycle there is read in turn where its bound holds. Where s is owner, {a, b} is no
    // cycle, so b = y and `x outlives b` needs `x outlives y`: q3-i and q3-2b-i (d's well-formedness under t) were accepted through the
    // joined cycle's `p and y` (fail-first, Q3's class 1), with their V twins (`origin x outlives y`). A cycle in every case keeps the
    // joined reading (q3-every-v; q3f-every-i keeps `requires p outlives x`, q3f-every-v), and so do the floors (q3f-i keeps
    // `requires p outlives x`, q3f-v). q3f-case-v (V: `p outlives x` from h's Type where s is ref) was rejected through the joined cycle.
    // The reversed orientation reads a in turn at the case (q3r-v: b = `y and p` where s is owner; q3r-i), and so does a contravariant
    // fellow (q3c2-fix-v). The owner's O-715 point 1, a cycle {a, b, c} whose {a, b} alone closes where only s is ref (pc-v, which the
    // joined cycle rejected; pc-i: b = `p and y` there); point 2, a fellow with no fixed upper bound stays in b's value (nub-i, nub-v),
    // a covariant fellow with no upper bound in the open case drops out of it as on dev (p2a-none-i (I) stays accepted), and a
    // contravariant fellow is read through its upper bounds as on dev, not its candidate: cv-i (I) stays accepted and cv-v (V)
    // rejected, dev's cells, each a class 1 until RS-4a (PLAN G1929, the owner's O-717 (a)); without the cycle, dev's reading-cycle path
    // gives SPEC's cells (p2a-none-nocyc-i, cv-nocyc-i, cv-nocyc-v). Lower rows keep the joined membership (q3lo-i, q3lo-v: rejected for C2 and PLAN G1777). Twins
    // `artifacts/units/rs-f1a/twins/` and `region-solution/review-r7-probes/`, without their LABEL line.
    [Theory]
    [InlineData(Q3Head + "    origin x outlives p\n" + Q3CycleS + Q3Ceiling, "UnprovenOriginRelation_Kd 8:72")] // q3-i: I
    [InlineData(Q3Head + "    origin x outlives p\n    origin x outlives y\n" + Q3CycleS + Q3Ceiling, "")] // q3-v: V
    [InlineData("func f<s/T, t/U>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin x outlives p\n" + Q3CycleS + "    let d = func [b@move] () -> i32\n        let e: Option<t/(ref/i32 during x) during b> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 10:23")] // q3-2b-i: I
    [InlineData("func f<s/T, t/U>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin x outlives p\n    origin x outlives y\n" + Q3CycleS + "    let d = func [b@move] () -> i32\n        let e: Option<t/(ref/i32 during x) during b> = .None\n        return 0\n    return 0\n", "")] // q3-2b-v: V
    [InlineData(Q3Head + "    origin x outlives p\n" + Q3CycleAll + Q3Ceiling, "")] // q3-every-v: V
    [InlineData(Q3Head + "    origin y outlives x\n" + Q3CycleS + Q3Floor, "UnprovenOriginRelation_Kd 8:53")] // q3f-i: I
    [InlineData(Q3Head + "    origin y outlives x\n    origin p outlives x\n" + Q3CycleS + Q3Floor, "")] // q3f-v: V
    [InlineData(Q3Head + "    origin y outlives x\n" + Q3CycleAll + Q3Floor, "UnprovenOriginRelation_Kd 8:53")] // q3f-every-i: I
    [InlineData(Q3Head + "    origin y outlives x\n    origin p outlives x\n" + Q3CycleAll + Q3Floor, "")] // q3f-every-v: V
    [InlineData("func f<s/T>(x: ref/i32, p: ref/i32, y: ref/i32, h: Option<s/(ref/i32 during p) during x>) -> i32\n    s is owner or ref\n    origin y outlives x\n" + Q3CycleS + Q3Floor, "")] // q3f-case-v: V
    [InlineData(Q3Head + "    origin x outlives p\n" + Q3CycleR + Q3Ceiling, "")] // q3r-v: V
    [InlineData(Q3Head + Q3CycleR + Q3Ceiling, "UnprovenOriginRelation_Kd 7:72")] // q3r-i: I
    [InlineData(Q3Struct + "func f<s/T>(x: ref/i32, y: ref/i32, g: (ref/i32 during y) -> i32) -> i32\n    s is owner or ref\n    origin x outlives y\n" + Q3Contra + Q3Ceiling, "")] // q3c2-fix-v: V
    [InlineData(Q3RingHead + ") -> i32\n    s is owner or ref\n    t is owner or ref\n    origin y outlives x\n    origin p outlives x\n" + Q3Ring + Q3Floor, "")] // pc-v: V
    [InlineData(Q3RingHead + ", hp: Option<t/(ref/i32 during p) during x>) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin y outlives x\n" + Q3Ring + Q3Floor, "UnprovenOriginRelation_Kd 12:53 | UnprovenOriginRelation_Kd 12:53")] // pc-i: I; the second record (`q outlives x`) is A5's split of value(0), as on dev (PLAN G1935)
    [InlineData(Q3Open + "    origin y outlives x\n    origin p outlives x\n" + Q3OpenBody + Q3Floor, "UnprovenOriginRelation_Kd 13:53")] // nub-i: I
    [InlineData(Q3Open + "    origin x outlives y\n" + Q3OpenBody + Q3Ceiling, "")] // nub-v: V
    [InlineData(Q3NoBound + "    let w: Option<s/(ref/i32 during b) during k.s> = .None\n" + Q3Floor, "")] // p2a-none-i: I, accepted as on dev (k.s, with no upper bound where s is owner, drops out of b's value): a class 1 until RS-4a (PLAN G1929)
    [InlineData(Q3NoBound + Q3Floor, "UnprovenOriginRelation_Kd 10:53")] // p2a-none-nocyc-i: I
    [InlineData(Q3Struct + "func f<s/T>(x: ref/i32, y: ref/i32, l: ref/i32, g: (ref/i32 during l) -> i32) -> i32\n    s is owner or ref\n    origin y outlives x\n    origin y outlives l\n" + Q3Contra + Q3Floor, "")] // cv-i: I, accepted as on dev (the candidate l is not read): a class 1 until RS-4a (PLAN G1929)
    [InlineData(Q3Struct + "func f<s/T>(x: ref/i32, y: ref/i32, l: ref/i32, g: (ref/i32 during l) -> i32) -> i32\n    s is owner or ref\n    origin y outlives x\n    origin y outlives l\n" + Q3ContraNoCycle + Q3Floor, "UnprovenOriginRelation_Kd 12:53")] // cv-nocyc-i: I
    [InlineData(Q3Struct + "func f<s/T>(x: ref/i32, y: ref/i32, u: ref/i32, l: ref/i32, g: (ref/i32 during l) -> i32, h: Option<s/(ref/i32 during x) during u>) -> i32\n    s is owner or ref\n    origin u outlives l\n    origin y outlives l\n    origin x outlives l\n" + Q3Contra + "    let e3: Option<ref/(ref/i32 during u) during k.s> = .None\n" + Q3Ceiling, "UnprovenOriginRelation_Kd 15:72")] // cv-v: V, rejected as on dev (u, not l) until RS-4a and RS-6's carried walk (PLAN G1929)
    [InlineData(Q3Struct + "func f<s/T>(x: ref/i32, y: ref/i32, u: ref/i32, l: ref/i32, g: (ref/i32 during l) -> i32) -> i32\n    s is owner or ref\n    origin u outlives l\n    origin y outlives l\n    origin x outlives l\n" + Q3ContraNoCycle + "    let e3: Option<ref/(ref/i32 during u) during k.s> = .None\n" + Q3Ceiling, "")] // cv-nocyc-v: V
    [InlineData(Q3LoHead + Q3LoBody, "UnprovenOriginRelation_Kd 12:24")] // q3lo-i: I
    [InlineData(Q3LoHead + "    origin hq.s outlives t0\n" + Q3LoBody, "UnprovenOriginRelation_Kd 13:24")] // q3lo-v: V, rejected for C2 and G1777 (RS-5, RS-4b)
    public void AnOutlivesCycleIsOneVariableOnlyInTheCasesWithItsEdges(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // SPEC 15.3.6 (the owner's O-721), 8.1.2, 15.3.5, 8.15.2 (RS-F5a; DECISIONS R7-M<n>): a region's positions are those its Semantics
    // cases have (RegionRow): a pair layer's outer Origin is one only in its binder's borrow cases, none where the binder admits only
    // owners (q15-none-i), while a declared Type's slot is one in every case. The guards: positions that vary by case, read with every
    // borrow until RS-F5b, a pair layer's target, and local inputs (SPEC 15.3.4). Lines count main last.
    [Theory]
    [InlineData(Q3Struct + "func f<s/T>(hr: C, z: ref/i32, t0: ref/i32) -> i32\n    s is owner\n    origin z outlives hr.s\n    origin z outlives t0\n    var b: (C{x}, Option<s/(ref/i32 during z) during x.s>) = (hr@move, .None)\n        origin z outlives x.s\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during t0 => w\n    return 0\n", "UnprovenOriginRelation_Kd 10:75")] // q15-none-i: I, accepted before: s is owner, so x.s is hr.s, and `hr.s outlives t0` is unproven
    [InlineData(Q3Struct + "func f<s/T>(hr: C, z: ref/i32, t0: ref/i32) -> i32\n    s is owner\n    origin z outlives hr.s\n    origin z outlives t0\n    origin hr.s outlives t0\n    var b: (C{x}, Option<s/(ref/i32 during z) during x.s>) = (hr@move, .None)\n        origin z outlives x.s\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during t0 => w\n    return 0\n", "")] // q15-none-v: V: `hr.s outlives t0` given
    [InlineData(Q3Struct + "func f<s/T>(hr: C, z: ref/i32, t0: ref/i32) -> i32\n    s is owner or ref\n    origin z outlives hr.s\n    origin z outlives t0\n    origin hr.s outlives t0\n    let b: (C{x}, Option<s/(ref/i32 during z) during x.s>) = (hr@move, .None)\n        origin z outlives x.s\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during t0 => w\n    return 0\n", "")] // q15-pair-v: V: `let`, positions that vary by case
    [InlineData("struct H<s2/U> {a}\n    s2 is owner or ref\n    public let v: s2/U during a\n    public init(v: s2/U during a) => self.v = v@move\nfunc f<s/T>(u: ref/i32, hc: (ref/i32 during u) -> i32, z: ref/i32, t0: ref/i32) -> i32\n    s is owner or ref\n    origin z outlives u\n    origin z outlives t0\n    var b: (Option<H<s/i32>{x}>, (ref/i32 during x.a) -> i32) = (.None, hc@move)\n        origin z outlives x.a\n    let d = func [b@move] (w: ref/i32 during x.a) -> ref/i32 during t0 => w\n    return 0\n", "")] // q15-nom-v: V: H's slot is a position in every case, so x.a is z
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(q: ref/i32, t0: ref/i32) -> i32\n    s is ref or uniq\n    origin q outlives t0\n    var b: (Option<D{y}>, Option<s/(ref/i32 during y.s)>) = (.None, .None)\n        origin y.s outlives q\n    let d = func [b@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "")] // target-v: V: the layer is a borrow in every case, so its target position is too
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(q: ref/i32, t0: ref/i32) -> i32\n    s is ref or uniq\n    var b: (Option<D{y}>, Option<s/(ref/i32 during y.s)>) = (.None, .None)\n        origin y.s outlives q\n    let d = func [b@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "UnprovenOriginRelation_Kd 8:75")] // target-i: I
    [InlineData("func f<s/T>(t: ref/i32, q: ref/i32, k0: ((Option<ref/i32 during q>, Option<s/i32 during q>) -> i32) -> i32, k1: ((Option<ref/i32 during t>, Option<s/i32 during q>) -> i32) -> i32) -> i32\n    s is owner or ref\n    origin t outlives q\n    var g: ((Option<ref/i32>, Option<s/i32 during q>) -> i32) -> i32 = k0@move\n    g = k1@move\n    let z: ((Option<ref/i32 during q>, Option<s/i32 during q>) -> i32) -> i32 = g@move\n    return 0\n", "")] // li-fn-v: V: a local input at one position
    [InlineData("func f<s/T>(t: ref/i32, q: ref/i32, k0: ((Option<ref/i32 during q>, Option<s/i32 during q>) -> i32) -> i32, k1: ((Option<ref/i32 during t>, Option<s/i32 during q>) -> i32) -> i32) -> i32\n    s is owner or ref\n    var g: ((Option<ref/i32>, Option<s/i32 during q>) -> i32) -> i32 = k0@move\n    g = k1@move\n    let z: ((Option<ref/i32 during q>, Option<s/i32 during q>) -> i32) -> i32 = g@move\n    return 0\n", "UnprovenOriginRelation_Kd 5:81")] // li-fn-i: I: `t outlives q` is unproven
    [InlineData("struct View<T> {source}\n    public let data: ref/T during source\nstruct Sink<T> {input}\n    public let call: (View<T> during input) -> ()\nfunc demo<T, p/U>(x: View<T>, anchor: ref/i32 during s, sink: Sink<T> during s) -> Sink<T> during s\n    p is owner\n    origin x.source outlives s\n    origin s outlives x.source\n    let pair: (View<T>{w}, Sink<T>{k}, Option<p/i32 during k.input>) = (x@move, sink@move, .None)\n        origin k.input outlives w.source\n        origin w.source outlives k.input\n    return pair.1@move\n", "")] // own-cyc-v: V: k.input is contravariant alone and `s == x.source`; its twin own-cyc-i is RS-F3's row
    [InlineData(Q3Struct + "func f<s/T>(hr: C, z: ref/i32, t0: ref/i32) -> i32\n    s is owner or ref\n    let d = func [] (a: C{k}, b: Option<s/i32 during k.s>) -> i32 => 0\n    return 0\n", "")] // in2-decl-v: V: a local input named again in another parameter, at a pair layer's slot
    public void ARegionsPositionsAreThoseItsCasesHave(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // PLAN G1667 with G1584's per-case contract (SPEC 15.3.6, 15.6.1, 15.6.5): a contravariant carried region's lower bounds are read in
    // each case of a request (LowerEnds): its value exists under the borrows k only where every case containing k has a strongest lower
    // bound, and the request's every-case end outlives the region there (`every_k outlives r`). A region's lower bounds are its own body's
    // relations (A1: a nested body's relation over it is judged, never a bound), and a bound naming the region itself is none (A2). The
    // oracle's gate reads the case with every pair binder a borrow; A5 splits a failed source as its value with no pair binder named
    // (L_0). Accepted before, each I row is now rejected (diag-f to a1-nest-i, Q17 class 1); rejected before, each V row from pq-ref to
    // dv-rev-v is now accepted (PLAN G1699; G1584's witnesses). The rest are guards, each at its cell before. Under the owner's O-643 (A)
    // (PLAN G1756), a lower bound on the region's reading cycle is not compared: rt-weak2's source moves to w, and rt-weak2-v is accepted.
    [Theory]
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // diag-f: I: where s is owner x.s has no lower bound, so `x.s outlives t` is unproven
    [InlineData(Callback + "func f<s/T, u/U>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(u/(ref/i32 during x.s) during q) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // adv-nest: I: no value where s and u are both owner
    [InlineData(Callback + "func f<s/T, u/U>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<u/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // adv-u: I: k's layer is u's, so no value where u is owner
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, q] () -> ref/i32 during t\n        let k3: Option<s/(ref/i32 during q) during x.s> = .None\n        return z\n    return 0\n", "z: Inference > in2")] // rt-two: I: the owner class only (k3 splits the views)
    [InlineData(Callback + "func outer(p: ref/i32 during static) -> i32\n    func g<s/T>(p2: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n        s is owner or ref\n        origin q outlives static\n        var h: Option<C{x}> = .None\n        let z: ref/i32 during x.s = p2\n        let k: Option<s/(ref/i32 during x.s) during q> = .None\n        let d = func [z] () -> ref/i32 during t => z\n        return 0\n    return 0\n", "z: Inference > in2")] // rt-gen: I: the binder is a named nested function's
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: in3 > in2")] // adv-weak: I: the owner case's value is w, which does not outlive t
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    var a: ref/i32 = z\n    let d = func [a@move] () -> ref/i32 during t => a\n    return 0\n", "a: Inference > in2")] // adv-turn: I: a's value x.s, read in turn, has none in the owner case
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    var a: ref/i32 = z\n    let d = func [a@move] () -> ref/i32 during t => a\n    return 0\n", "a: in3 > in2")] // rt-weak2: I: a in turn; a, on x.s's reading cycle, is not compared (O-643 (A)), so the owner case's value is w (as adv-weak), which does not outlive t
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    var a: ref/i32 = z\n    let d = func [a@move] () -> ref/i32 during t => a\n    return 0\n")] // rt-weak2-v: label owed (S9: M's blind label under O-643 (A); I by G1667's ruling 5 before): a, on the reading cycle {x.s, a}, is not compared, so x.s = w in the owner case and `w outlives t` is the premise
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // diagf-discard: I: diag-f with `_ =`; d's own relation bounds no enclosing region (A1)
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in3")] // a2-mid-discard: I: case {s} has w and q, unordered, so no value at {} (LowerEnds)
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in3 > Inference")] // a3-mid-discard: I: the shorter end, with no every-case end
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z] () -> i32\n        let k4: Option<s/(ref/i32 during x.s) during t> = .None\n        return 0\n    return 0\n", "s/(ref/i32 during x.s) during t: Inference > in3")] // nar-i: I: required where s is a borrow; case {s} has no candidate
    [InlineData(Callback + "func f(p: ref/i32 during static) -> i32\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let d = func [z] () -> ref/i32 during static => z\n    return 0\n", "z: Inference > static")] // t1-static: I: f's body gives x.s no lower bound (A1)
    [InlineData(Callback + "func f(p: ref/i32 during static, t: ref/i32, w: ref/i32) -> i32\n    origin t outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: in2 > in1")] // t1-nopair: I: x.s = w, and `w outlives t` is underived (A1)
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is owner or ref\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    _ = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in2 > Inference")] // su-i: I: the shorter end in every case; the owner case has no candidate
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z, u] () -> i32\n        let g: Option<s/(ref/i32 during u) during x.s> = .None\n        return 0\n    return 0\n", "s/(ref/i32 during u) during x.s: in3 > Inference")] // sc-mid-i: I: required where s is a borrow; case {s} has no candidate
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    _ = func [z] () -> i32\n        _ = func [z] () -> ref/i32 during t => z\n        return 0\n    return 0\n", "z: Inference > in2")] // a1-nest-i: I: two Closures deep; the inner relation is judged, never a bound (A1)
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is ref\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, q] () -> i32\n        let g: ref/i32 during x.s = q\n        return 0\n    return 0\n")] // pq-ref: V (PLAN G1699): x.s = q, so `q outlives x.s` is reflexive
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is ref\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n")] // short-u-ref: V (PLAN G1699): x.s = q, the clause gives `u outlives q`
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives w\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n")] // short-w-v: V (PLAN G1699): x.s = q or w, each outlived by u
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n")] // wonly: V: x.s's one lower bound is w, which outlives t
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is ref\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> i32 => 0\n    _ = func [z, q] () -> i32\n        let g: ref/i32 during x.s = q\n        return 0\n    return 0\n")] // pq-two: V: an unrelated `let d` reads x.s back, which is no bound (A2)
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    origin q outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n")] // a2-mid-v: V: every case has a value, each outliving t
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    origin q outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let y: ref/i32 = z\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n")] // a2-mid-let-v: V: as a2-mid-v, with a plain `let` reading x.s back
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    origin q outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n")] // a3-mid-v: V: u outlives m outlives q and w
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    origin q outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<v/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<s/(ref/i32 during x.s) during m> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n")] // a3-mid-swap-v: V: a3-mid-v with the binders exchanged
    [InlineData(Callback + "func f(b: ref/i32, h1: C, p: ref/i32 during static) -> i32\n    origin h1.s outlives b\n    var h: C{x} = h1@move\n    let n = h.call(p)\n    let d = func [h@move] (y: ref/i32 during x.s) -> ref/i32 during b => y\n    return n\n")] // d-contra-param-v: V (PLAN G1584): x.s = h1.s, and the clause gives `h1.s outlives b`
    [InlineData(Callback + "func f(b: ref/i32, h1: C) -> i32\n    origin h1.s outlives b\n    var h: C{x} = h1@move\n    let d = func [h@move] (y: ref/i32 during x.s) -> ref/i32 during b => y\n    return 0\n")] // dv-nocall-param-v: V (PLAN G1584): as d-contra-param-v without the call
    [InlineData(Callback + "func f(b: ref/i32, h1: C) -> i32\n    origin b outlives h1.s\n    var h: C{x} = h1@move\n    let d = func [h@move] (y: ref/i32 during b) -> ref/i32 during x.s => y\n    return 0\n")] // dv-rev-v: V (PLAN G1584): d's relation reversed, `b outlives h1.s` by the clause
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in3")] // a2-mid: I guard: case {s} has no strongest lower bound
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let y: ref/i32 = z\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in3")] // a2-mid-let: I guard
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in3 > Inference")] // a3-mid: I guard
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<v/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<s/(ref/i32 during x.s) during m> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in3 > Inference")] // a3-mid-swap: I guard
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is owner or ref\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in2 > Inference")] // short-u: I guard: the owner case has no candidate
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is owner\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in2 > Inference")] // short-u-own: I guard
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // diag-g: I guard: s admits only owner
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc look(v: ref/(Option<D during static>)) -> i32 => 0\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner\n    origin q outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let d = func [h@move] () -> i32 => look(h@ref)\n    return 0\n", "h@ref: Inference > static")] // upper-own: I guard: s admits only owner
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n", "z: Inference > in2")] // a1-pin-i: I guard: d's own `x.s outlives t` is no bound (A1)
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin m outlives w\n    origin u outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k: Option<s/(ref/i32 during x.s) during m> = .None\n    _ = func [z, u] () -> i32\n        let g: ref/i32 during x.s = u\n        return 0\n    return 0\n", "u: in2 > Inference")] // p-every-i: I guard: the lower arm's Opposite is LowerEnds' `every`, never L_0
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is owner or ref\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    _ = func [z, u] () -> i32\n        let g: Option<s/(ref/i32 during u) during x.s> = .None\n        return 0\n    return 0\n", "s/(ref/i32 during u) during x.s: in2 > Inference")] // sc-i: I guard: where s is a borrow x.s = q, and `u outlives q` is underived
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, u: ref/i32) -> i32\n    s is owner or ref\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    a = z\n    a = u\n    _ = func [z, u, a@move] () -> i32\n        let g: Option<s/(ref/i32 during u) during x.s> = .None\n        return 0\n    return 0\n", "s/(ref/i32 during u) during x.s: in1 > Inference")] // adm-cyc-i: I guard (ruling 9): x.s's one lower bound a is on the reading cycle {a, x.s}, so x.s has no candidate where s is a borrow; the case read re-reads the stored cycle by its mark (Admits)
    [InlineData("struct E {s}\n    public let v: ref/i32 during s\n    public let call: (ref/i32 during s) -> i32\n    public init(v: ref/i32 during s, call: (ref/i32 during s) -> i32)\n        self.v = v\n        self.call = call@move\nfunc look(v: ref/(Option<E during static>)) -> i32 => 0\nfunc f<s/T>(q: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    origin w outlives static\n    var h: Option<E{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [h@move] () -> i32 => look(h@ref)\n    return 0\n", "h@ref: Inference > static")] // inv-v: V rejected on dev, its cell kept (the located Unsupported_Kd is owed, PLAN G1584's Nb)
    [InlineData("struct E {s}\n    public let v: ref/i32 during s\n    public let call: (ref/i32 during s) -> i32\n    public init(v: ref/i32 during s, call: (ref/i32 during s) -> i32)\n        self.v = v\n        self.call = call@move\nfunc look(v: ref/(Option<E during static>)) -> i32 => 0\nfunc f<s/T>(q: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<E{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [h@move] () -> i32 => look(h@ref)\n    return 0\n", "h@ref: Inference > static")] // inv-i: I, its cell kept
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z] () -> i32\n        let k4: Option<v/(ref/i32 during x.s) during t> = .None\n        return 0\n    return 0\n")] // nar-v: V guard: required only where v is a borrow, where x.s = m (the gate reads case 0)
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n")] // v-own: V guard: the owner case's value w outlives t by the clause
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> ref/i32 during t => z\n    return 0\n")] // v-ref: V guard: s admits only ref
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc look(v: ref/(Option<D during static>)) -> i32 => 0\nfunc f<s/T>(q: ref/i32) -> i32\n    s is ref\n    origin q outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let d = func [h@move] () -> i32 => look(h@ref)\n    return 0\n")] // upper-ref: V guard: s admits only ref, x.s = q
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z, q] () -> i32\n        let g: ref/i32 during x.s = q\n        return 0\n    return 0\n")] // rt-short: V guard: q outlives static outlives x.s
    [InlineData(Callback + "func f(p: ref/i32 during static) -> i32\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during static> = .None\n    let d = func [z] () -> ref/i32 during static => z\n    return 0\n")] // t1-static-v: V guard: x.s = static
    [InlineData(Callback + "func f(p: ref/i32 during static, t: ref/i32, w: ref/i32) -> i32\n    origin w outlives t\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    _ = func [z] () -> ref/i32 during t => z\n    return 0\n")] // t1-nopair-v: V guard: x.s = w, and the clause gives `w outlives t`
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, u: ref/i32) -> i32\n    s is owner or ref\n    origin u outlives q\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    _ = func [z, u] () -> i32\n        let g: Option<s/(ref/i32 during u) during x.s> = .None\n        return 0\n    return 0\n")] // sc-v: V guard: x.s = q where s is a borrow (`every_k outlives x.s`, B1)
    [InlineData(Callback + "func f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, u: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    origin u outlives m\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    _ = func [z, u] () -> i32\n        let g: Option<v/(ref/i32 during u) during x.s> = .None\n        return 0\n    return 0\n")] // sc-mid-v: V guard: x.s = m where v is a borrow (B1)
    public void ACarriedLowerRowIsReadInEachCaseOfItsRequest(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // PLAN G1667 (1) (SPEC 15.3.6, 15.6.5): A5's split judges a failed carried source as the oracle reads it in the class's case
    // (SplitValue), never by its case-free value: a row reading its upper bounds with none present under the class's borrows has no
    // candidate (Nb), so the source itself is unproven (rt-upper, accepted before, Q17 class 1); a class with borrows splits it as its
    // value in that case, not the case-free one (ck-i: q where s is ref, beside the owner class's w; one record, w, before). Its
    // guards, upper-own and upper-ref, are ACarriedLowerRowIsReadInEachCaseOfItsRequest's.
    [Theory]
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc look(v: ref/(Option<D during static>)) -> i32 => 0\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let d = func [h@move] () -> i32 => look(h@ref)\n    return 0\n", "h@ref: Inference > static")] // rt-upper: I (Nb): a covariant row with no upper entry where s is owner has no candidate
    [InlineData(Callback + "func f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives w\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [z, q] () -> ref/i32 during t\n        let k3: Option<s/(ref/i32 during q) during x.s> = .None\n        return z\n    return 0\n", "z: in3 > in2", "z: in1 > in2")] // ck-i: I: k3 splits d's views by s; x.s is w where s is owner and q where s is ref, and neither outlives t
    public void AFailedCarriedSourceIsJudgedInTheClasssCase(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // PLAN G1667 (SPEC 15.2.3, 15.3.6, 15.6.5): `T is Owned` over a type naming a carried region reads its value in each borrow case,
    // so where a case has no candidate the constraint is unproven (diag-i, adv-clo-owned; accepted before); t1-owned's two records are
    // independent (SPEC 23.1.2). Owned is proven in each borrow pattern from its own premises (PLAN G1667 (2)): upper-need-i's
    // covariant x.s has no upper bound where s is owner (accepted before). v-owned and t1-owned-v are V guards. Lines count main last.
    // A judgment varies by case only through a region whose candidate its read takes (PLAN G1667, D; SPEC 8.15.2, 15.3.6, 8.3.3 Limits,
    // 23.1.2). Beyond the case bound one that reads a `var` region of the definition rests on its OwnershipCaseLimit_Kd (var-limit;
    // clo-limit, through a carried region), or on the first failure the definition keeps (dup-var: Duplicate, its first failure; the
    // CaseLimit beside it is its own record); each was a cause-less InvalidConstraint_Kd before. A read that is one Origin in every case (a
    // parameter's, `static`, a `let` region's value, a Type's or a signature's) has the one case-free judgment, which holds in every
    // admitted binding (SPEC 8.1.2), in a body beyond the bound too: its record is independent of the limit (23.1.2). cl-need, cl-sig and
    // pG (a caller's trial of f's signature) keep only the limit's record, dup-limit Duplicate's and each f's limit, and box-keep, box-big
    // (128 borrow patterns) and req-sig are V, each an InvalidConstraint_Kd before; sig-i, sig-need, sig-local and let-limit keep their
    // UnprovenConstraint_Kd beside the limit (sig-* InvalidConstraint_Kd before). A slot over the binder is judged in its case's Type
    // (8.1.2): field-s-i and cond-i are I in the `ref` case (field-s-i at its Field too), field-s-v and cond-v V, and cond-prem I, as a
    // premise of the `ref` case alone proves no Owned (15.2.3). A pattern that holds only through a resting end (P1's limit at `let b`,
    // PLAN G1584) makes the judgment an Error carrying that limit unless another pattern is unproven (SPEC 23.1.2, DECISIONS Q13 rule W,
    // the owner's O-708 (a)): rs-p1-own-v (V) and rs-p1-own-i and ol-neg-i (I, dependents) keep the limit alone; a meet's operand that
    // does not rest (rs-p1-own-meet-i) and a later pattern's own failure (ol-order-i) keep their UnprovenConstraint_Kd. The cross-part
    // guard: a sibling part's independent record stays through the conjunction join beside the resting part's Error (ol-part-i, I; its
    // V twin tup-v keeps the limit alone; G1928, DECISIONS R7-M286).
    [Theory]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    need(z)\n    return 0\n", "UnprovenConstraint_Kd 12:5")] // diag-i: I: where s is owner x.s has no candidate, so `x.s outlives static` is unproven
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let d = func [z] () -> () => need(z)\n    return 0\n", "UnprovenConstraint_Kd 12:34")] // adv-clo-owned: I: in d's body, as diag-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(p: ref/i32 during static) -> i32\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let d = func [z] () -> ref/i32 during static => z\n    need(z)\n    return 0\n", "UnprovenOriginRelation_Kd 9:53 | UnprovenConstraint_Kd 10:5")] // t1-owned: I: two independent records (A1)
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(p: ref/i32 during static, q: ref/i32, t: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    origin w outlives static\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    need(z)\n    return 0\n", "")] // v-owned: V guard: x.s = w or q, each outliving static
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(p: ref/i32 during static) -> i32\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k2: Option<ref/(ref/i32 during x.s) during static> = .None\n    let d = func [z] () -> ref/i32 during static => z\n    need(z)\n    return 0\n", "")] // t1-owned-v: V guard: x.s = static
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd 11:5")] // upper-need-i: I: x.s is covariant; where s is owner it has no upper bound, so no candidate, and Option<D{x}> is not Owned
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32 during static) -> i32\n    need(p)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6")] // cl-need: 81 cases; the call reads `static`, one Origin, which is Owned: only f's limit
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T, q/U>(k: Keep<ref/i32 during static>) -> i32\n    return 0\n", "OwnershipCaseLimit_Kd 3:6")] // cl-sig: f's own parameter Type is well-formed; only f's limit
    [InlineData("struct Keep<E>\n    E is Owned\nstruct Box<s/T, q/U>\n    public var k: Keep<ref/i32 during static>\n", "")] // box-keep: V: the Field reads `static`, one Origin
    [InlineData("struct Keep<E>\n    E is Owned\ncontract K\n    func f<s/T, q/U>(k: Keep<ref/i32 during static>) -> i32\n", "")] // req-sig: V: the requirement's signature reads `static`, one Origin
    [InlineData("struct Keep<E>\n    E is Owned\nstruct Big<a/A, b/B, c/C, d/D, e/W, f/F, g/G>\n    a is owner or ref\n    b is owner or ref\n    c is owner or ref\n    d is owner or ref\n    e is owner or ref\n    f is owner or ref\n    g is owner or ref\n    public var k: Keep<ref/i32 during static>\n", "")] // box-big: V: as box-keep, with seven varying binders
    [InlineData("struct Keep<E>\n    E is Owned\nstruct Box<s/T> {q}\n    s is owner or ref\n    public var k: Keep<s/i32 during q>\n", "UnprovenConstraint_Kd 5:12 | UnprovenConstraint_Kd 5:19")] // field-s-i: I: in the `ref` case q is in OwnedOrigins and unproven
    [InlineData("struct Keep<E>\n    E is Owned\nstruct Box<s/T> {q}\n    s is owner or ref\n    public var k: Keep<s/i32 during static>\n", "")] // field-s-v: V: `i32` or `ref/i32 during static` in each case
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32 during static) -> i32\n    need(p)\n    return 0\nfunc f<s/T, q/U>(p: ref/i32 during static) -> i32\n    need(p)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | DuplicateBinding_Kd 6:6 | OwnershipCaseLimit_Kd 6:6")] // dup-limit: each call reads `static`, which is Owned: Duplicate, and each f's own limit (R7-E5 b2-case)
    [InlineData("struct Keep<E>\n    E is Owned\nfunc g(k: Keep<ref/i32 during static>) -> i32 => f<i32, i32>(k@move)\nfunc f<s/T, q/U>(k: Keep<ref/i32 during static>) -> i32\n    return 0\n", "OwnershipCaseLimit_Kd 4:6")] // pG: V but for f's limit: g's trial of f's signature reads `static`, one Origin, so it is checked normally
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T, q/U>(p: ref/i32, k: Keep<ref/i32 during p>) -> i32\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 3:33")] // sig-i: I: f's signature, judged once: `p outlives static` is unproven, independent of the limit
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct Keep<E>\n    E is Owned\nfunc f<s/T, q/U>(p: ref/i32, k: Keep<ref/i32 during p>) -> i32\n    need(p)\n    return 0\n", "OwnershipCaseLimit_Kd 5:6 | UnprovenConstraint_Kd 5:33 | UnprovenConstraint_Kd 6:5")] // sig-need: I: need(p) reads p, fixed, so its record is independent of the limit
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T, q/U>(p: ref/i32, k: Keep<ref/i32 during p>) -> i32\n    let z: Option<Keep<ref/i32 during p>> = .None\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 3:33 | UnprovenConstraint_Kd 4:19")] // sig-local: I: the local's Type reads p, as sig-need
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32) -> i32\n    var r = p\n    need(r)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6")] // var-limit: need(r) reads r's candidate, which f's per-case analysis decides: it rests on the limit
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32) -> i32\n    var r = p\n    let d = func [r] () -> () => need(r)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6")] // clo-limit: as var-limit in d's body, which carries r's region
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32, w: ref/i32) -> i32\n    var r = p\n    let e: Option<(ref/i32 during r, ref/i32 during w)> = .None\n    need(e@move)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 6:5")] // nc-part-i: I (PLAN G1928, O-711 (A)): `w outlives static` is unproven and reads no resting input, so r's part, an Error on f's limit (NoCaseCause), does not hide it in the parts' conjunction (lost on dev)
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32, w: ref/i32) -> i32\n    var r = p\n    need((r, w))\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 5:5")] // nc-val-i: I: nc-part-i's parts as a Tuple value (lost on dev)
    [InlineData("func notBoth<T>(t: T) -> ()\n    T is not Owned and Copy\nfunc f<s/T, q/U, V>(p: ref/i32, v: V) -> i32\n    V is Owned\n    var r = p\n    let e: Option<(ref/i32 during r, V)> = .None\n    notBoth(e@move)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 7:5")] // nc-not-i: I: Owned rests on f's limit (Error) and Copy is Unknown (V's), so `Owned and Copy` is Unknown and so is its negation: the UnprovenConstraint_Kd is a dependent record (were Owned Refuted the negation would hold), O-711 (A)'s accepted cost (Q13, counted)
    [InlineData("func notBoth<T>(t: T) -> ()\n    T is not Owned and Copy\nfunc f<s/T, q/U, V>(p: ref/i32, v: V) -> i32\n    V is Owned and Copy\n    var r = p\n    let e: Option<(ref/i32 during r, V)> = .None\n    notBoth(e@move)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6")] // nc-not-ctl-i: I: Copy is Proven, so `Owned and Copy` keeps Owned's Error and its negation rests on f's limit
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T, q/U>(p: ref/i32) -> i32\n    let z = p\n    let k: Option<Keep<ref/i32 during z>> = .None\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | UnprovenConstraint_Kd 5:19")] // let-limit: I: z's region is fixed to p's Origin, so k's Type is judged once, beside the limit
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, q/U>(p: ref/i32) -> i32\n    var r = p\n    need(r)\n    return 0\nfunc f<s/T, q/U>(p: ref/i32) -> i32\n    var r = p\n    need(r)\n    return 0\n", "OwnershipCaseLimit_Kd 3:6 | DuplicateBinding_Kd 7:6 | OwnershipCaseLimit_Kd 7:6")] // dup-var: each need(r) rests on its f's Duplicate, its first failure; each f's limit is its own record
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T>(p: ref/i32) -> i32\n    s is owner or ref\n    let k: Option<Keep<s/i32 during p>> = .None\n    return 0\n", "UnprovenConstraint_Kd 5:19")] // cond-i: I: in the `ref` case p is in OwnedOrigins and unproven
    [InlineData("struct Keep<E>\n    E is Owned\nfunc f<s/T>(p: ref/i32) -> i32\n    s is owner or ref\n    let k: Option<Keep<s/i32 during static>> = .None\n    return 0\n", "")] // cond-v: V: `i32` or `ref/i32 during static` in each case
    [InlineData("struct Keep<E>\n    E is Owned\nstruct Box<E>\n    public var item: E\nfunc f<s/T>(b: ref/Box<s/T during a> during static) -> i32\n    s is owner or ref\n    let k: Option<Keep<s/i32 during a>> = .None\n    return 0\n", "UnprovenConstraint_Kd 7:19")] // cond-prem: I: `a outlives static` holds in the `ref` case only, from b's Type, a premise no Owned proof reads
    [InlineData(LetCallback + "func need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, q: ref/i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin t outlives static\n    origin q outlives static\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<s/(ref/i32 during q) during x.r> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 13:9")] // rs-p1-own-v: V: x.r is t, which outlives static, where e's outer Origin is in OwnedOrigins; P1's limit at `let b` alone, no UnprovenConstraint_Kd at need (the O-708 (a) leaf)
    [InlineData(LetCallback + "func need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<ref/i32 during x.r> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 11:9")] // rs-p1-own-i: I: need reads x.r's value, which rests on the limit: its UnprovenConstraint_Kd is a dependent (Q13 rule W)
    [InlineData(LetCallback + "func need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, h: ref/i32 during a) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin t outlives static\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<ref/i32 during (x.r and a)> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 12:9 | UnprovenConstraint_Kd 14:9")] // rs-p1-own-meet-i: I: the conjunct `a outlives static` reads no resting input and fails on its own (HoldsResting's split)
    [InlineData(LetCallback + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, h2: D, m: s/T during a2) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin t outlives static\n    origin h2.s outlives static\n    let f = func [h1@move, w@move, h2@move, m@move] ()\n        var c: (D{y}, s/T during y.s) = (h2@move, m@move)\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<ref/i32 during (x.r and y.s)> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 17:9 | UnprovenConstraint_Kd 19:9")] // ol-order-i: I: the owner case, read first, holds by x.r's rest (y.s = h2.s); where s is ref y.s = (h2.s and a2) fails on its own, so the record stays whatever the order
    [InlineData(LetCallback + "func need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, q: ref/i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<(ref/i32 during x.r, ref/i32 during q)> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 11:9 | UnprovenConstraint_Kd 13:9")] // ol-part-i: I: `q outlives static` is unproven in every pattern and reads no resting input; the x.r part's rest does not hide it
    [InlineData(LetCallback + "func need<T>(t: T) -> ()\n    T is Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, q: ref/i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin q outlives static\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<(ref/i32 during x.r, ref/i32 during q)> = .None\n        need(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 12:9")] // tup-v: V but for P1's limit: ol-part-i with `origin q outlives static`, so only the resting x.r part remains and the limit is its one record
    [InlineData(LetCallback + "func notOwned<T>(t: T) -> ()\n    T is not Owned\n" + "func k<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    let f = func [h1@move, w@move] ()\n        let b: (C<s/T>{x}, (s/T during x.r) -> i32) = (h1@move, w@move)\n        let e: Option<ref/i32 during x.r> = .None\n        notOwned(e@move)\n        return 0\n    return 0\n", "Unsupported_Kd 11:9")] // ol-neg-i: I: the resting Owned judgment is an Error carrying the limit, so `T is not Owned` rests on it too (Proven would refute it)
    public void AnOwnedJudgmentIsProvenInEachBorrowPattern(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // RS-F1b c1 (PLAN G1904, Q3r; SPEC 15.3.6 with D-1641, 8.15.2, 8.3's Owned, 23.1.2): in a case a lower row's request enumerates, a
    // waiting member of its reading-cycle set is a partner only on the reader's reading cycle over that case's read edges; otherwise the
    // case is limited (LowerEnds' Limited) until RS-4b. rc2's set {x.s, w, y.s}: where s is ref and t owner, y.s's lower bound x.s waits
    // off y.s's cycle (x.s outlives w only where t is ref). Owned judges each borrow pattern at its case: a limited pattern is not judged,
    // and where every other pattern holds it is the located limit at `var yk` (RegionLimit), the judgment resting on it; a failing pattern
    // that is not limited keeps its own record. The cells the oracle's λ (c2) decides are not rows here.
    [Theory]
    [InlineData("// rc2-own-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    need(yk@move)\n    return 0\n", "UnprovenConstraint_Kd 17:5")] // rc2-own-i: I: fails at (s owner, t owner), a case that is not limited: its own record, no limit
    [InlineData("// rc2-own-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    need(yk@move)\n    return 0\n", "Unsupported_Kd 14:5")] // rc2-own-v: V: (s ref, t owner) is limited: the located limit, narrowed (O-678 (A))
    [InlineData("// rc2-own-lim-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32, v: ref/i32, g1: Option<t/(ref/i32 during v) during hq.s>, g2: Option<t/(ref/i32 during v) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let e5: Option<s/(ref/i32 during y.s) during v> = .None\n    need(yk@move)\n    return 0\n", "Unsupported_Kd 13:5")] // rc2-own-lim-i: I: only (s ref, t owner) fails, and it is limited: Owned's located limit (class 1 fixed; F's N3)
    [InlineData("// rc2-own-a5-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<ref/(ref/i32 during y.s) during t0> = .None\n        need(yk@move)\n        return 0\n    return 0\n", "Unsupported_Kd 14:5")] // rc2-own-a5-v: V: Owned's limit at yk, once
    [InlineData("// rc2-let-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    let yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<ref/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "")] // rc2-let-v: V: a `let` member reads no waiting Target (the `let` pass admits no `var` region): no limited case
    [InlineData("// rc2-ti\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 15:24")] // rc2-ti: I: y.s read only where t is ref: kept
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "")] // rc2-tv: V: kept
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv: V: kept
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hr.s outlives hq.s\n    origin hr.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 16:24")] // rf-i: I: kept, no limit (D4)
    [InlineData("// rf-ns-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hr.s outlives hq.s\n    origin hr.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let e5: Option<t/(ref/i32 during y.s) during z0> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 18:24")] // rf-ns-i: I: kept
    [InlineData("// rf-tp-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32, q: ref/i32, g: Option<t/(ref/i32 during q) during t0>) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin q outlives hq.s\n    origin hr.s outlives q\n    origin hr.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let e5: Option<ref/(ref/i32 during y.s) during q> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 19:24")] // rf-tp-v: V: kept (class 3, RS-4b)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let d = func [yk@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "UnprovenOriginRelation_Kd 13:76")] // rc2-ctl-i: I: guard: kept
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<s/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "UnprovenOriginRelation_Kd 14:76")] // rc-i: I: guard: kept
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(t0: ref/i32, hr: C, hq: C) -> i32\n    s is owner or ref\n    origin hr.s outlives hq.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 11:24")] // x-atom-i: I: guard: kept
    public void AWaitingLowerBoundOffTheReadersCycleInACaseIsTheLocatedLimitOfTheJudgmentThatReadsIt(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // RS-F1b (PLAN G1904, Q3r; M's ruling 12, F's C4; SPEC 23.1.2, Binding.Check's contract): a judgment after the pass that reads a
    // limited case fails no node (RegionLimit's after-pass rule): with no record the pass made at the binder it answers Unknown. 17.5.3's
    // discard lint asks Copy of `E.A(..)`, whose opt-in asks Owned of its payload's Type over y.s: w-ss-lint-v (a call's region read
    // through to y.s, c1's arm) and w-own-lint-v (o itself); w-ss-copy-v: the editor's Copy of `let h` (HoverBuilder's query). Accepted on
    // dev and before, where the read failed `var yk` with no record (fail-first: yk's failure). Twins: `artifacts/units/rs-f1b/twins/`.
    [Theory]
    [InlineData("// w-ss-lint-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nenum E<T>\n    Self is Copy when T is Copy, T is Owned\n    A(T)\n    B\nfunc pickAny<U>(u: U, v: U) -> U\n    return u@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let o: Option<ref/i32 during y.s> = .None\n        E.A(pickAny(o, o))\n        return 0\n    return 0\n", null)] // w-ss-lint-v: V: the lint walk's Copy
    [InlineData("// w-own-lint-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nenum E<T>\n    Self is Copy when T is Copy, T is Owned\n    A(T)\n    B\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let o: Option<ref/i32 during y.s> = .None\n        E.A(o)\n        return 0\n    return 0\n", null)] // w-own-lint-v: V: the lint walk's Copy over o
    [InlineData("// w-ss-copy-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct W<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\n    Self is Copy when T is Copy, T is Owned\nfunc pickAny<U>(u: U, v: U) -> U\n    return u@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin hq.s outlives static\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let o: Option<ref/i32 during y.s> = .None\n        let h = W.init(v: pickAny(o, o))\n        return 0\n    return 0\n", "h")] // w-ss-copy-v: V: the editor's Copy of h, Unknown
    public void AJudgmentAfterThePassThatReadsALimitedCaseFailsNoNode(string source, string? copied)
    {
        var c = MinimalEmissionTest.Check(source + Main);
        Assert.Empty(c.Diagnostics.Finalize(Kimi.Diagnostics.DiagnosticPartition.Input, Kimi.Diagnostics.DiagnosticPartition.Emission).Diagnostics);
        var variables = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().ToArray();
        if (copied is not null)
        {
            var h = variables.Single(x => x.NameKoto.IdentifierName == copied);
            Assert.Equal(ConstraintProof.Unknown, c.Binding.ProveCopy(h.TypeOf()!, h));
        }

        Assert.Equal(BindingFailure.None, variables.Single(static x => x.NameKoto.IdentifierName == "yk").FailureOf());
    }

    // RS-F1b c2 (PLAN G1904, Q3r; SPEC 15.3.6, 8.15.2, 15.6.4, 15.6.5, 23.1.1, 23.1.2; design-p1 §3.4, design-c2rec): the oracle reads a
    // limited case's value edges and carried entry under the condition bit λ; a judgment that holds under B|λ and not under B is the
    // located limit at the region's binder, recorded once by A5 (Derives; a call retention pair, which holds as Derives reads it, through
    // Judge's report: M's ruling 12 §2, w-ret-mv2-*, a pair no Judge row derives), never a Language record, and resting on a Binding
    // failure there. Every row was accepted before c2 (fail-first) but rc2-asg-i, rc2-own-a5-i, rc2-ret-i and w-ret-mv2-i, which lacked
    // the limit; the V rows narrow (O-678 (A), named). Twins: `artifacts/units/rs-f1b/twins/`, LABEL line replaced.
    [Theory]
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "Unsupported_Kd 9:5")] // rc2-i: I: the located limit, no longer accepted (class 1 fixed)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n", "Unsupported_Kd 10:5")] // rc2-v: V: narrowed (O-678 (A))
    [InlineData("// rc2-zp-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (g: Option<ref/(ref/i32 during z0) during y.s>) -> i32\n        let e9: Option<ref/(ref/i32 during z0) during t0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 10:5")] // rc2-zp-i: I: an inner chain through y.s (D2): the limit, no longer accepted
    [InlineData("// rc2-zp-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (g: Option<ref/(ref/i32 during z0) during y.s>) -> i32\n        let e9: Option<ref/(ref/i32 during z0) during t0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 11:5")] // rc2-zp-v: V: narrowed, no Language record (D2)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hr.s outlives hq.s\n    origin hr.s outlives t0\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 11:5")] // rf-v: V: narrowed
    [InlineData("// rf-cp-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32, q: ref/i32, p: ref/i32, g: Option<t/(ref/i32 during p) during q>) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin q outlives hq.s\n    origin q outlives t0\n    origin hr.s outlives q\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let e5: Option<ref/(ref/i32 during y.s) during q> = .None\n    let e6: Option<t/(ref/i32 during y.s) during p> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 12:5")] // rf-cp-v: V: narrowed, no Language record (D1)
    [InlineData("// rf-v2-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hr.s outlives hq.s\n    origin hr.s outlives t0\n    origin hq.s outlives t0\n    origin hq.s outlives z0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<s/(ref/i32 during y.s) during t0> = .None\n        let e5: Option<s/(ref/i32 during y.s) during z0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 13:5")] // rf-v2-v: V: two A5 judgments, one record at the binder
    [InlineData("// rc2-asg-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (o0: C) -> i32\n        var o: C{u} = o0@move\n        o = yk@move\n        let v = yk@move\n        let e4: Option<ref/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "Unsupported_Kd 11:5 | MovedPlace_Kd 19:17")] // rc2-asg-i: I: its own record and the limit (Q13, counted)
    [InlineData("// rc2-own-a5-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<ref/(ref/i32 during y.s) during t0> = .None\n        need(yk@move)\n        return 0\n    return 0\n", "Unsupported_Kd 12:5 | UnprovenConstraint_Kd 19:9")] // rc2-own-a5-i: I: Owned fails at the call, A5 records the limit: both
    [InlineData("// rc2-ret-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc pickAny<U>(u: U, v: U) -> U\n    return u@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (z: uniq/i32 during y.s, u: ref/i32 during t0) -> ref/i32 during t0\n        let h = pickAny(u, z@follow@ref)\n        return h\n    return 0\n", "Unsupported_Kd 13:5")] // rc2-ret-v: V: a call retention in d over y.s: the limit once
    [InlineData("// rc2-ret-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc pickAny<U>(u: U, v: U) -> U\n    return u@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (z: uniq/i32 during y.s, u: ref/i32 during t0) -> ref/i32 during t0\n        let h = pickAny(u, z@follow@ref)\n        z@follow = 5\n        return h\n    return 0\n", "Unsupported_Kd 13:5 | ComparisonLoanConflict_Kd 20:9")] // rc2-ret-i: I: the conflict stays beside the limit
    [InlineData("// w-ret-mv2-i\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct HeldBox<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin t0 outlives hr.s\n    origin t0 outlives hq.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (value: uniq/i32 during t0, other: uniq/(uniq/i32 during t0) during y.s, x: i32) -> ()\n        var v = value@move\n        var slot = other@move\n        var box = HeldBox<uniq/(uniq/i32 during t0) during y.s>.init(item: slot@move)\n        let child = v\n        box.item@follow = child@move\n        v@follow = x\n    return 0\n", "Unsupported_Kd 16:5 | ComparisonLoanConflict_Kd 27:9")] // w-ret-mv2-i: I: the retention pair (y.s, t0): the limit once, the conflict kept
    [InlineData("// w-ret-mv2-v\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct HeldBox<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\nfunc f<s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    origin hq.s outlives hr.s\n    origin t0 outlives hr.s\n    origin t0 outlives hq.s\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] (value: uniq/i32 during t0, other: uniq/(uniq/i32 during t0) during y.s, x: i32) -> ()\n        var v = value@move\n        var slot = other@move\n        var box = HeldBox<uniq/(uniq/i32 during t0) during y.s>.init(item: slot@move)\n        let child = v\n        box.item@follow = child@move\n    return 0\n", "Unsupported_Kd 16:5")] // w-ret-mv2-v: V: the limit once (ruling 12 §3's narrowing)
    public void AJudgmentHeldOnlyByALimitedCaseIsTheLocatedLimitAtTheRegionsBinder(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // PLAN G1584 (SPEC 15.3.6, 15.4.4, 15.6.5, 23.1.2): a contravariant region's candidate is read per case (LowerEnds), and a `let`
    // region is fixed at one value only where its every-case end is its all-borrows end. c11 and c12: a `let` whose annotation names its
    // declared x.r in a pair slot `s/T during x.r` of its own Tuple, so x.r is h1.r in every case and t where s is ref. Where the two
    // ends differ (c11-tup-v, c11-use-v, c12-own-v: V; c12-own-i, c12-own-p-i: I, accepted before at t) the `let` is the located
    // Unsupported_Kd (P1, until PLAN P2's per-case `let` value), and later reads of x.r's value rest on it, in a Closure that carries x.r
    // too, where x.r is Dependent like its value (c12-ctl-i loses its UnprovenOriginRelation_Kd, c11-use-v's d adds none, c12-sh-v reads
    // the shorter end); c12-own-nc-i's d captures nothing, so its UnprovenOriginRelation_Kd reads no value and stays. A carried `var`
    // whose value names x.r keeps its other operand's conjunct, in turn too (c13-var-i, c13-var2-i), and a value loop through a
    // lower bound keeps RegionValue's contract (c15-v, c15-i; LR-cyc). c15-v (V, PLAN G1584's form, rejected before FCR) is accepted:
    // a's candidate is (p and G), G g's omitted input; G, on a's reading cycle with no proven lower bound, has no candidate, so in d it
    // is a fixed Origin with no premise (SPEC 15.3.6, 15.6.5), and `t outlives p` proves `t outlives (p and G)`. tw-let-v (V, rejected
    // before) is accepted: x2.r is fixed at x.r, read in each case (tw-let-i keeps its record).
    // Guards: ends equal by premise (h7-eq-v) or by a borrow-case premise (h7-cond-v, h7-cond2-v), no candidate in one case (c11-tup-i,
    // its accepted cell PLAN's open issue; h8-use-i keeps the use's limit; c11-use-i's d has x.r, with no candidate where s is ref, at
    // its comparison's shorter end, so its row is the body's (PLAN G1476), and A5's chains p -> x.r -> t and p -> x.r -> h1.r give the
    // records at x.r's own rows, the `let`), a `let` that failed first (c11-use-g-i, its records as before), an equality (c11-tup-fix),
    // the declaration's Condition-0 bounds (c1-*, tw-letprem-i), the oracle's gate in the case with every pair binder a borrow (tw-nar-v,
    // rejected before, accepted now: each entry and edge reads its own case; tw-nar-i), the named V row tw-prem-v (PLAN's open issue),
    // and 2b's rows tw-two-i, tw-two-rev-i and tw-three-i.
    // A row reading its upper bounds (DECISIONS R7-M290; PLAN G1882, G1801 (7)) is published at its value at `common`, the Conditions
    // its entries and its slot's own cases share, where each other entry is proven in its case to outlive that value (i7-body2-v; q3c-v,
    // an entry at 0; q3c2-own-v, through `static`), and is the located limit otherwise: i7-body, i7-wf and i7-wf-inv (`a` where s is
    // owner, `(a and o)` where s is ref) and q3c2-i (I, accepted before, fail-first; i7-body2 gets its record at `v`, y being `a` in
    // every case), and q3c-i and q3c-two-i (no entry at `common`: y.s exists where s is owner and has no entry there). A check reading
    // the limit's image rests on it (23.1.2, rule W), as `need`'s `T is Owned` does (StaticOrigin, PLAN G<leaf>) and i7-ret-v's and
    // i7-wf-inv's Closures do (PLAN G1920). The named V rows i7-body-v, i7-ret-v, q3c2-v and q3c-nouse-v keep the limit until P2 (O-678 (A)).
    // Its entries are read where every pair binder is an owner, so a cycle splitting its variable below the case with every borrow is read
    // as one membership: c4-split-o-i (I, fail-first: y.s was published `p`, and `r`'s record moved to b's cycle edge), c4-split-i and
    // c4-split-nt-i (the limit beside `r`'s record) and the V guards c4-split-v and c4-split-o-v.
    // Lines count main.
    [Theory]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin h1.r outlives t\n" + LetTuple + "    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>{e}, w: (s/T during t) -> i32, k: ref/Option<s/T during e.r> during t) -> i32\n    s is owner or ref\n    origin t outlives e.r\n" + LetTuple + "    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>{e}, w: (s/T during t) -> i32, k: ref/Option<s/T during e.r> during t, k2: ref/Option<s/T during t> during e.r) -> i32\n    s is owner or ref\n" + LetTuple + "    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, q: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, g: (ref/i32 during q) -> i32) -> i32\n    s is owner or ref\n    let b: (C<s/T>{x}, (s/T during x.r) -> i32, (ref/i32 during p) -> i32) = (h1@move, w@move, g@move)\n    let d: (s/T during p) -> i32 = b.1@move\n    return 0\n", "UnprovenOriginContract_Kd 8:96 | Unsupported_Kd 9:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, q: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32, g: (ref/i32 during q) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin p outlives t\n    let b: (C<s/T>{x}, (s/T during x.r) -> i32, (ref/i32 during p) -> i32) = (h1@move, w@move, g@move)\n    let d: (s/T during p) -> i32 = b.1@move\n    return 0\n", "UnprovenOriginContract_Kd 10:96 | Unsupported_Kd 11:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    return 0\n", "Unsupported_Kd 9:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n" + LetTuple + "    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "        origin x.r == h1.r\n    return 0\n", "UnprovenOriginContract_Kd 9:61")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n" + LetTuple + "    let d: (s/T during p) -> i32 = b.1@move\n    return 0\n", "UnprovenOriginRelation_Kd 8:5 | UnprovenOriginRelation_Kd 8:51")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin p outlives t\n" + LetTuple + "    let d: (s/T during p) -> i32 = b.1@move\n    return 0\n", "Unsupported_Kd 10:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    let d = func [b@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "Unsupported_Kd 9:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin t outlives p\n" + LetTuple + "    let d = func [b@move] (y: ref/i32 during x.r) -> ref/i32 during p => y\n    return 0\n", "Unsupported_Kd 10:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    let d = func (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "Unsupported_Kd 9:5 | UnprovenOriginRelation_Kd 10:65")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin h1.r outlives p\n" + LetTuple + "    let d = func [b@move] (y: ref/i32 during x.r) -> ref/i32 during p => y\n    return 0\n", "Unsupported_Kd 10:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    let d = func [b@move] (y: ref/i32 during x.r) -> ref/i32 during p => y\n    return 0\n", "Unsupported_Kd 9:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    let d = func [b@move] (y: ref/i32 during t) -> ref/i32 during x.r => y\n    return 0\n", "Unsupported_Kd 9:5")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n" + LetTuple + "    let e: ref/i32 during x.r = t\n    var a: ref/i32 = p\n    a = e\n    let d = func [a@move] () -> ref/i32 during t => a\n    return 0\n", "Unsupported_Kd 9:5 | UnprovenOriginRelation_Kd 13:53")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, q: ref/i32, h1: C<s/T>, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin t outlives h1.r\n    origin q outlives t\n" + LetTuple + "    let e: ref/i32 during x.r = t\n    var a: ref/i32 = p\n    a = e\n    var a2: ref/i32 = q\n    a2 = a\n    let d = func [a2@move] () -> ref/i32 during t => a2\n    return 0\n", "Unsupported_Kd 10:5 | UnprovenOriginRelation_Kd 16:54")]
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin t outlives p\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    let d = func [a@move] (y: ref/i32 during t) -> ref/i32 during a => y\n    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32) -> i32\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    let d = func [a@move] (y: ref/i32 during t) -> ref/i32 during a => y\n    return 0\n", "UnprovenOriginRelation_Kd 9:72")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin h1.r outlives t\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: (s/T during t) -> i32) -> (s/T during x.r) -> i32 => y@move\n    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin h1.r outlives t\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: (ref/i32 during t) -> i32) -> (ref/i32 during x.r) -> i32 => y@move\n    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin t outlives h1.r\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: ref/i32 during t) -> ref/i32 during x.r => y\n    return 0\n", "")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin t outlives h1.r\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: ref/i32 during p) -> ref/i32 during x.r => y\n    return 0\n", "UnprovenOriginRelation_Kd 12:74")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin t outlives h1.r\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: (s/T during t) -> i32) -> (s/T during x.r) -> i32 => y@move\n    return 0\n", "UnprovenOriginRelation_Kd 12:84")]
    [InlineData(Main + LetCallback + "func f<s/T>(t: ref/i32, p: ref/i32, h1: C<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives p\n    origin t outlives p\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives p\n    let d = func [h@move] (y: (s/T during t) -> i32) -> (s/T during x.r) -> i32 => y@move\n    return 0\n", "UnprovenOriginRelation_Kd 12:84")]
    [InlineData(Main + "func f<s/T>(t: ref/i32, p: ref/i32, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    let b = w@move\n    return 0\n", "")]
    [InlineData(Main + "func f<s/T>(t: ref/i32, p: ref/i32, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    let b = w@move\n    let d: (s/T during p) -> i32 = b@move\n    return 0\n", "UnprovenOriginContract_Kd 5:36")]
    [InlineData(Main + "func f<s/T>(t: ref/i32, p: ref/i32, w: (s/T during t) -> i32) -> i32\n    s is owner or ref\n    origin p outlives t\n    let b = w@move\n    let d: (s/T during p) -> i32 = b@move\n    return 0\n", "")]
    [InlineData(Main + PairCallback + "func f<s/T>(t: ref/i32, b: ref/i32, h1: C<s/T>{e}, w: ref/Option<s/T during b> during e.r) -> i32\n    s is owner or ref\n    origin b outlives t\n    let h: C<s/T>{x} = h1@move\n        origin x.r outlives b\n    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd 14:74")]
    [InlineData(Main + "struct C<s2/U> {r}\n    s2 is owner or ref\n    public var call: (s2/U during r) -> i32\n    public let keep: (ref/i32 during r) -> i32\n    public var keep2: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, keep: (ref/i32 during r) -> i32, keep2: (ref/i32 during r) -> i32)\n        self.call = call@move\n        self.keep = keep@move\n        self.keep2 = keep2@move\nfunc f<s/T>(t: ref/i32, b: ref/i32, p: ref/i32, h1: C<s/T>, g: (s/T during b) -> i32, k: (ref/i32 during p) -> i32) -> i32\n    s is owner or ref\n    origin b outlives h1.r\n    origin b outlives p\n    origin b outlives t\n    var h: C<s/T>{x} = h1@move\n    h.call = g@move\n    h.keep2 = k@move\n    let d = func [h@move] (y: (s/T during t) -> i32) -> (s/T during x.r) -> i32 => y@move\n    return 0\n", "")]
    [InlineData(Main + "struct C<s2/U> {r}\n    s2 is owner or ref\n    public var call: (s2/U during r) -> i32\n    public let keep: (ref/i32 during r) -> i32\n    public var keep2: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, keep: (ref/i32 during r) -> i32, keep2: (ref/i32 during r) -> i32)\n        self.call = call@move\n        self.keep = keep@move\n        self.keep2 = keep2@move\nfunc f<s/T>(t: ref/i32, b: ref/i32, p: ref/i32, h1: C<s/T>, g: (s/T during b) -> i32, k: (ref/i32 during p) -> i32) -> i32\n    s is owner or ref\n    origin b outlives h1.r\n    origin b outlives p\n    origin b outlives t\n    var h: C<s/T>{x} = h1@move\n    h.call = g@move\n    h.keep2 = k@move\n    let d = func [h@move] (y: (ref/i32 during t) -> i32) -> (ref/i32 during x.r) -> i32 => y@move\n    return 0\n", "UnprovenOriginRelation_Kd 19:92")]
    [InlineData(Main + PairCallback + "func f<s/T>(t: ref/i32, b: ref/i32, h1: C<s/T>{e}, w: ref/Option<s/T during b> during e.r, g: (s/T during b) -> i32) -> i32\n    s is owner or ref\n    origin t outlives b\n    origin t outlives e.r\n    var h: C<s/T>{x} = h1@move\n    h.call = g@move\n    let d = func [h@move] (y: ref/i32 during t) -> ref/i32 during x.r => y\n    return 0\n", "UnprovenOriginRelation_Kd 15:74")]
    [InlineData(Main + PairCallback + "func f<s/T>(t: ref/i32, b: ref/i32, h1: C<s/T>, g: (s/T during b) -> i32) -> i32\n    s is owner or ref\n    origin b outlives h1.r\n    origin h1.r outlives t\n    var h: C<s/T>{x} = h1@move\n    h.call = g@move\n    let h2: C<s/T>{x2} = h@move\n    let d = func [h2@move] (y: ref/i32 during x2.r) -> ref/i32 during t => y\n    return 0\n", "")]
    [InlineData(Main + "struct C2<s2/U, u2/V> {r}\n    s2 is owner or ref\n    u2 is owner or ref\n    public var call: (s2/U during r) -> i32\n    public var call2: (u2/V during r) -> i32\n    public let keep: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, call2: (u2/V during r) -> i32, keep: (ref/i32 during r) -> i32)\n        self.call = call@move\n        self.call2 = call2@move\n        self.keep = keep@move\nfunc f<s/T, u/U>(t: ref/i32, b: ref/i32, c: ref/i32, h1: C2<s/T, u/U>, g: (s/T during b) -> i32, g2: (u/U during c) -> i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin c outlives h1.r\n    origin c outlives b\n    origin t outlives c\n    var h: C2<s/T, u/U>{x} = h1@move\n    h.call = g@move\n    h.call2 = g2@move\n    let d = func [h@move] (y: ref/i32 during t) -> ref/i32 during x.r => y\n    return 0\n", "UnprovenOriginRelation_Kd 21:74")]
    [InlineData(Main + "struct C2<s2/U, u2/V> {r}\n    s2 is owner or ref\n    u2 is owner or ref\n    public var call: (s2/U during r) -> i32\n    public var call2: (u2/V during r) -> i32\n    public let keep: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, call2: (u2/V during r) -> i32, keep: (ref/i32 during r) -> i32)\n        self.call = call@move\n        self.call2 = call2@move\n        self.keep = keep@move\nfunc f<s/T, u/U>(t: ref/i32, b: ref/i32, c: ref/i32, h1: C2<s/T, u/U>, g: (s/T during b) -> i32, g2: (u/U during c) -> i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin c outlives h1.r\n    origin c outlives b\n    origin h1.r outlives t\n    var h: C2<s/T, u/U>{x} = h1@move\n    h.call = g@move\n    h.call2 = g2@move\n    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd 21:74")]
    [InlineData(Main + "struct C3<s2/U, u2/V, w2/W> {r}\n    s2 is owner or ref\n    u2 is owner or ref\n    w2 is owner or ref\n    public var call: (s2/U during r) -> i32\n    public var call2: (u2/V during r) -> i32\n    public var call3: (w2/W during r) -> i32\n    public let keep: (ref/i32 during r) -> i32\n    public init(call: (s2/U during r) -> i32, call2: (u2/V during r) -> i32, call3: (w2/W during r) -> i32, keep: (ref/i32 during r) -> i32)\n        self.call = call@move\n        self.call2 = call2@move\n        self.call3 = call3@move\n        self.keep = keep@move\nfunc f<s/T, u/U, v/V>(t: ref/i32, b: ref/i32, c: ref/i32, e: ref/i32, h1: C3<s/T, u/U, v/V>, g: (s/T during b) -> i32, g2: (u/U during c) -> i32, g3: (v/V during e) -> i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    v is owner or ref\n    origin b outlives h1.r\n    origin c outlives h1.r\n    origin e outlives b\n    origin e outlives c\n    origin h1.r outlives t\n    origin b outlives t\n    origin c outlives t\n    var h: C3<s/T, u/U, v/V>{x} = h1@move\n    h.call = g@move\n    h.call2 = g2@move\n    h.call3 = g3@move\n    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd 30:74")]
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o2) during a, u: ref/(ref/i32 during o2) during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let y: ref/(s/T during o) = w\n    let t: ref/i32 during y = v\n    return 0\n", "Unsupported_Kd 4:5")] // i7-body: I, accepted before: y is `a` where s is owner, `(a and o)` where s is ref
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o2) during a, u: ref/(ref/i32 during o2) during o, v: ref/i32 during a) -> i32\n    s is owner or ref\n    let y: ref/(s/T during o) = w\n    let t: ref/i32 during y = v\n    return 0\n", "Unsupported_Kd 4:5")] // i7-body-v: V named (O-678 (A)'s kind, until P2)
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o) during a, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let y: ref/(s/T during o) = w\n    let t: ref/i32 during y = v\n    return 0\n", "UnprovenOriginRelation_Kd 5:31")] // i7-body2: I, accepted before: y published `a`, its value in every case
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o) during a, v: ref/i32 during a) -> i32\n    s is owner or ref\n    let y: ref/(s/T during o) = w\n    let t: ref/i32 during y = v\n    return 0\n", "")] // i7-body2-v: V guard
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o2) during a, u: ref/(ref/i32 during o2) during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let f = func [w] ()\n        let y: ref/(s/T during o) = w\n        return func [] (z: ref/i32 during y) -> i32 => 0\n    let g = f()\n    return g(v)\n", "Unsupported_Kd 5:9")] // i7-wf: I, accepted before: as i7-body inside f
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o2) during a, u: ref/(ref/i32 during o2) during o, u2: uniq/(ref/i32 during (a and o))) -> i32\n    s is owner or ref\n    let f = func [w] ()\n        let y: ref/(s/T during o) = w\n        return func [] (z: uniq/(ref/i32 during y)) -> i32 => 0\n    let g = f()\n    return g(u2@move)\n", "Unsupported_Kd 5:9")] // i7-wf-inv: I, accepted before: g(u2@move) rests on the limit (with PLAN G1920's image)
    [InlineData(Main + "func k<s/T>(w: ref/(s/T during o2) during a, u: ref/(ref/i32 during o2) during o) -> i32\n    s is owner or ref\n    let f = func [w] ()\n        let y: ref/(s/T during o) = w\n        return y\n    let g = f()\n    return 0\n", "Unsupported_Kd 5:9")] // i7-ret-v: V named (O-678 (A)'s kind): the limit alone, `return y` reads the image (PLAN G1920)
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n    need(b@move)\n    return 0\n", "Unsupported_Kd 10:5")] // q3c-i: I, accepted before: y.s exists in every case, its one entry only where s is ref; need rests on the limit (PLAN G<leaf>)
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>, Option<t/(ref/i32 during q) during y.s>) = (.None, .None, .None)\n    need(b@move)\n    return 0\n", "Unsupported_Kd 11:5")] // q3c-two-i: I, accepted before: entries under two binders, none at `common`; need rests on the limit
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n    return 0\n", "Unsupported_Kd 10:5")] // q3c-nouse-v: V named (O-678 (A)'s kind, until P2): q3c-i without need
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>, Option<ref/(ref/i32 during q) during y.s>) = (.None, .None, .None)\n    need(b@move)\n    return 0\n", "")] // q3c-v: V guard: an entry at 0 (`q`) is the value in every case
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(p: ref/i32, q: ref/i32, x: ref/i32) -> i32\n    s is owner or ref\n    origin x outlives q\n    origin x outlives p\n    origin p outlives static\n    origin q outlives static\n    let b: (Option<D{y}>, Option<ref/(ref/i32 during p) during y.s>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None, .None)\n    need(b@move)\n    return 0\n", "")] // q3c2-own-v: V guard: `q outlives p` through `static`
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(p: ref/i32, q: ref/i32, x: ref/i32) -> i32\n    s is owner or ref\n    origin x outlives q\n    let b: (Option<D{y}>, Option<ref/(ref/i32 during p) during y.s>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None, .None)\n    let e: Option<ref/(ref/i32 during x) during y.s> = .None\n    return 0\n", "Unsupported_Kd 8:5")] // q3c2-i: I, accepted before: `q outlives p` unproven where s is ref
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(p: ref/i32, q: ref/i32, x: ref/i32) -> i32\n    s is owner or ref\n    origin x outlives q\n    origin x outlives p\n    let b: (Option<D{y}>, Option<ref/(ref/i32 during p) during y.s>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None, .None)\n    let e: Option<ref/(ref/i32 during x) during y.s> = .None\n    return 0\n", "Unsupported_Kd 9:5")] // q3c2-v: V named (O-678 (A)'s kind, until P2)
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T, t/U>(p: ref/i32, q: ref/i32, o: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives q\n    origin o outlives p\n    let b: (D{y}, D{z}, Option<t/(ref/i32 during o) during y.s>, Option<ref/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during z.s) during y.s>) = (D.init(v: p), D.init(v: q), .None, .None, .None)\n    let r: ref/i32 during p = b.0.v\n    return 0\n", "Unsupported_Kd 10:5 | UnprovenOriginRelation_Kd 11:31")] // c4-split-o-i: I, fail-first (y.s published `p`, `r`'s record moved to 10:118): {y.s, z.s} one variable only where s is ref
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T, t/U>(p: ref/i32, q: ref/i32, o: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives q\n    origin o outlives p\n    origin q outlives p\n    let b: (D{y}, D{z}, Option<t/(ref/i32 during o) during y.s>, Option<ref/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during z.s) during y.s>) = (D.init(v: p), D.init(v: q), .None, .None, .None)\n    let r: ref/i32 during p = b.0.v\n    return 0\n", "")] // c4-split-o-v: V guard: `q outlives p`
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives q\n    let b: (D{y}, D{z}, Option<t/(ref/i32 during p) during y.s>, Option<ref/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during z.s) during y.s>) = (D.init(v: p), D.init(v: q), .None, .None, .None)\n    let r: ref/i32 during p = b.0.v\n    return 0\n", "Unsupported_Kd 9:5 | UnprovenOriginRelation_Kd 10:31")] // c4-split-i: I: the t entry on p, the limit beside `r`'s record
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives q\n    let b: (D{y}, D{z}, Option<ref/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during z.s) during y.s>) = (D.init(v: p), D.init(v: q), .None, .None)\n    let r: ref/i32 during p = b.0.v\n    return 0\n", "Unsupported_Kd 9:5 | UnprovenOriginRelation_Kd 10:31")] // c4-split-nt-i: I: c4-split-i without the t entry
    [InlineData(Main + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives q\n    origin q outlives p\n    let b: (D{y}, D{z}, Option<t/(ref/i32 during p) during y.s>, Option<ref/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during z.s) during y.s>) = (D.init(v: p), D.init(v: q), .None, .None, .None)\n    let r: ref/i32 during p = b.0.v\n    return 0\n", "")] // c4-split-v: V guard: `q outlives p`
    public void ALetRegionIsFixedWhereItsTwoEndsAgree(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // PLAN G1756 (SPEC 15.3.4, 15.3.5, 15.3.6, 15.6.5): a local input, the omitted Origin G of a nested borrow layer in a local's
    // initialized Function Type or in an anonymous function's parameter, is a region variable as a slot is: its row is its position's
    // (contravariant under a parameter), its candidate RegionValue's, and a body nested in its body reads it only as that value, where
    // the body carries it, or with no premise; never through its recorded upper bounds. Accepted before, now rejected (I): o1-par-v and
    // o1-par-let-i (G's only lower bound a is on a's reading cycle, so G has no candidate; d carries a = (p and G), and `G outlives t` is
    // Unknown; q, G's upper bound, is never read), anon-in-i and anon-own-i (h captures nothing, so in h w gives no premise). o1-par
    // records both conjuncts of `(p and G) outlives t`. Rejected before, now accepted (V): o1-lp-v0, o1-lp-tr-v and o1-lp-tr-i (a, on
    // G's reading cycle, is not compared among G's lower bounds (the owner's O-643 (A)), so G = p) and g-let-v (d carries G through g's
    // Type, G = p, and `t outlives p` is the premise). Guards: o1-lp-v (V, accepted before through q), g-let-i (I), cyc-var (V: the
    // call's `b outlives G` closes {b, G}, so b = G = p). PLAN G1480 (DECISIONS R7-M252; SPEC 15.3.7, 15.6.1's exception): the
    // comparison that bounds G from above, with G at its shorter end, is the body's row, never judged from premises. Rejected before, now
    // accepted (V): o1-cov-v (G2 = q, read in d as q), g2-cov-v (G2 = q against the argument's lower bound t) and n1-encl-in-v (c
    // carries G2 = q, so `t outlives G2` in c follows from the premise). Record moves (I): o1-cov-i keeps d's record alone, g2-cov-i's
    // and n1-encl-in-i's contract records become A5's chain record. Only the body's own and an enclosing body's are in its set (SPEC
    // 15.3.4): a nested body's (tw-esc-i, tw-esc-v: c's L, in c's omitted result) keeps the premises alone, the located limit, never a
    // row the view cannot class. A row's every end is one the body's view classes (ClassedIn; R4-M222, board C-400), so a nested body's
    // region at either end keeps the premises alone: at the longer end sec5-cov (I, c's G2: the comparison's record) and sec5-v (V), also
    // against f's own solved W (sec5-biv, V); at the shorter end against f's own `var` x (mixed-x-i, I; mixed-x-v, V). A row naming c's
    // region in f was an internal fault (mixed-x also on dev). PLAN G1476 (DECISIONS R7-M257) widens the shorter end to f's own and
    // an enclosing body's regions and keeps the class: c's G2 at the longer end against f's own `var` x stays no row (sec5-var-v, V;
    // sec5-var-i, I). The V forms stay the located limit: c's inferred result keeps its body's region (PLAN G1809). Lines count main.
    [Theory]
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin q outlives t\n    origin p outlives t\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    let n = g(.Some(q))\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "UnprovenOriginRelation_Kd 12:72")] // o1-par-v: I
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin q outlives t\n    origin p outlives t\n    var a: ref/i32 = p\n    let g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    let n = g(.Some(q))\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "UnprovenOriginRelation_Kd 12:72")] // o1-par-let-i: I
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin q outlives t\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    let n = g(.Some(q))\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "UnprovenOriginRelation_Kd 11:72 | UnprovenOriginRelation_Kd 11:72")] // o1-par: I
    [InlineData(Main + "func f(t: ref/i32, q: ref/i32) -> i32\n    origin q outlives t\n    let h = func [] (o: Option<ref/i32>) -> i32\n        let z: Option<ref/i32 during t> = o\n        return 0\n    return h(.Some(q))\n", "UnprovenOriginRelation_Kd 5:43")] // anon-in-i: I
    [InlineData(Main + "func need<T>(t: T) -> ()\n    T is Owned\nfunc f(q: ref/i32 during static) -> i32\n    let h = func [] (o: Option<ref/i32>) -> i32\n        need(o)\n        return 0\n    return h(.Some(q))\n", "UnprovenConstraint_Kd 6:9")] // anon-own-i: I
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin p outlives t\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    g = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return 0\n", "")] // o1-lp-v0: V
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives t\n    var a: ref/i32 = r\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    g = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return 0\n", "")] // o1-lp-tr-v: V
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, r: ref/i32) -> i32\n    origin p outlives t\n    origin r outlives t\n    var a: ref/i32 = r\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    g = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return 0\n", "")] // o1-lp-tr-i: V (O-643 (A))
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin t outlives p\n    let g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [g@move] (y: ref/i32 during t) -> i32 => g(.Some(y))\n    return d(t)\n", "")] // g-let-v: V
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin q outlives p\n    origin p outlives t\n    var a: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during a>) -> i32 => 0\n    g = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let n = g(.Some(q))\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "")] // o1-lp-v: V
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    let g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [g@move] (y: ref/i32 during t) -> i32 => g(.Some(y))\n    return d(t)\n", "UnprovenOriginRelation_Kd 4:67")] // g-let-i: I
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin p outlives t\n    var b: ref/i32 = p\n    var g: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during b>) -> i32 => 0\n    let n = g(.Some(b))\n    let d = func [b@move] (y: ref/i32 during b) -> ref/i32 during t => y\n    return n\n", "")] // cyc-var: V
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin p outlives t\n    origin q outlives t\n    var a: ref/i32 = p\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    let n = g(func (o: Option<ref/i32 during a>) -> i32 => 0)\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "")] // o1-cov-v: V
    [InlineData(Main + LetCallback + "func f(t: ref/i32, p: ref/i32, q: ref/i32) -> i32\n    origin p outlives t\n    var a: ref/i32 = p\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    let n = g(func (o: Option<ref/i32 during a>) -> i32 => 0)\n    let d = func [a@move] (y: ref/i32 during a) -> ref/i32 during t => y\n    return n\n", "UnprovenOriginRelation_Kd 11:72")] // o1-cov-i: I (`q outlives t`)
    [InlineData(Main + "func f(t: ref/i32, q: ref/i32) -> i32\n    origin q outlives t\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    return g(func (o: Option<ref/i32 during t>) -> i32 => 0)\n", "")] // g2-cov-v: V
    [InlineData(Main + "func f(t: ref/i32, q: ref/i32) -> i32\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    return g(func (o: Option<ref/i32 during t>) -> i32 => 0)\n", "UnprovenOriginRelation_Kd 4:14")] // g2-cov-i: I (the chain q -> G2 -> t)
    [InlineData(Main + "func f(t: ref/i32, q: ref/i32) -> i32\n    origin t outlives q\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    var c = func [var g@move] () -> i32\n        g = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return 0\n    return c()\n", "")] // n1-encl-in-v: V (an enclosing body's G2 at the shorter end in c)
    [InlineData(Main + "func f(t: ref/i32, q: ref/i32) -> i32\n    var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during q>) -> i32) -> i32 => 0\n    var c = func [var g@move] () -> i32\n        g = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return 0\n    return c()\n", "UnprovenOriginRelation_Kd 5:13")] // n1-encl-in-i: I (`t outlives q` in c)
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    let c = func [] ()\n        var l: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during t>) -> i32 => 0\n        return l@move\n    let k: (Option<ref/i32 during p>) -> i32 = c()\n    return 0\n", "Unsupported_Kd 6:5")] // tw-esc-i: I (`p outlives t`); c's L at the shorter end of f's `p outlives L` is a nested body's, not in f's set: the located limit, no internal fault
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin p outlives t\n    let c = func [] ()\n        var l: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during t>) -> i32 => 0\n        return l@move\n    let k: (Option<ref/i32 during p>) -> i32 = c()\n    return 0\n", "Unsupported_Kd 7:5")] // tw-esc-v: V, the same limit
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    let c = func [] ()\n        var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return g@move\n    let k: ((Option<ref/i32 during p>) -> i32) -> i32 = c()\n    return 0\n", "UnprovenOriginContract_Kd 6:57")] // sec5-cov: I (`t outlives p`); c's G2 at the longer end of f's `G2 outlives p` is a nested body's region, not f's or an enclosing body's (R4-M222): no row, the comparison's record at c(), no internal fault
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin t outlives p\n    let c = func [] ()\n        var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return g@move\n    let k: ((Option<ref/i32 during p>) -> i32) -> i32 = c()\n    return 0\n", "Unsupported_Kd 7:5")] // sec5-v: V, no row: the located limit
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    let c = func [] ()\n        var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return g@move\n    let k: ((Option<ref/i32>) -> i32) -> i32 = c()\n    return 0\n", "Unsupported_Kd 6:5")] // sec5-biv: V; f's own W at the shorter end is solved, but c's G2 at the longer end is no end of f's view: no row
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    var x = p\n    let c = func [] ()\n        var l: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during t>) -> i32 => 0\n        return l@move\n    let k: (Option<ref/i32 during x>) -> i32 = c()\n    return 0\n", "Unsupported_Kd 7:5")] // mixed-x-i: I (`p outlives t`); f's x at the longer end, c's L at the shorter end: no row
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    origin p outlives t\n    var x = p\n    let c = func [] ()\n        var l: (Option<ref/i32>) -> i32 = func (o: Option<ref/i32 during t>) -> i32 => 0\n        return l@move\n    let k: (Option<ref/i32 during x>) -> i32 = c()\n    return 0\n", "Unsupported_Kd 8:5")] // mixed-x-v: V, the same
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> i32\n    var x = p\n    let c = func [] ()\n        var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return g@move\n    let k: ((Option<ref/i32 during x>) -> i32) -> i32 = c()\n    return 0\n", "Unsupported_Kd 7:5")] // sec5-var-v: V (c's G2 is t, so `t outlives x` bounds x); PLAN G1476 admits f's own `var` x at the shorter end, but c's G2 at the longer end is no end of f's view: no row
    [InlineData(Main + "func f(t: ref/i32, p: ref/i32) -> ref/i32 during p\n    var x = p\n    let c = func [] ()\n        var g: ((Option<ref/i32>) -> i32) -> i32 = func (k: (Option<ref/i32 during t>) -> i32) -> i32 => 0\n        return g@move\n    let k: ((Option<ref/i32 during x>) -> i32) -> i32 = c()\n    return x\n", "Unsupported_Kd 7:5")] // sec5-var-i: I (the return makes x equal to p: `t outlives p`), the same
    public void ALocalInputIsReadOnlyAsItsValue(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // (s2) at a call's region (m-s2-cond's s3-a2, V, and s3-a2-i, I): t's region q is mk's call region, bounded by p's `static` and,
    // where s is ref, x's slot o; g reads it through t as its candidate against r, which w's well-formedness gives o where s is ref. The
    // `let` fixes q, so it is no call region still forming (Binding.FormingCallRegion; FCR's F1): s3-a2-i's failing chain at it is its
    // own record (no premise names o).
    [Theory]
    [InlineData(PairMk + "func k<s/T>(w: ref/Option<s/T> during r, x: s/T, p: ref/i32 during static) -> i32\n" + S3A2)]
    [InlineData(PairMk + "func k<s/T>(w: ref/i32 during r, x: s/T, p: ref/i32 during static) -> i32\n" + S3A2, "UnprovenOriginRelation_Kd t")]
    public void AConditionalEntryOfACallRegionIsJudgedUnderItsCondition(string source, params string[] problems)
        => Assert.Equal(problems, Origins(MirBuildTest.Compile(source + Main)));

    // SPEC 15.6.5 (with pairs, S1015 item 25): a pair borrow layer's well-formedness is required only in the case with an outer Origin, so
    // its Unknown carries that view alone; views with equal rows form one class (2 here).
    [Fact]
    public void APairLayersWellFormednessIsUnknownOnlyInItsCase()
    {
        var (origins, _, c) = Judged("func f<s/T>(x: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    let k: Option<s/(ref/i32 during x) during y> = .None\n    return 0\n", "f");
        var found = Assert.Single(Found(c.BuildMir()));
        Assert.Equal((DiagnosticCode.UnprovenOriginRelation_Kd, 2UL), (found.Problem.Code, found.Problem.Views));
        Assert.Equal(2, origins.Classes);
    }

    // SPEC 15.6.3 and 13.5.5 (a pair layer is absent for `s = owner`): a Reborrow through a local's pair layer is contained in the
    // layer's Origin only in the case that makes it a borrow, so returning it `during x` needs the parameter's outer Origin to outlive x
    // in the `uniq` case alone; in the owner case the layer forms no Deref step and the Reborrow is contained in x only.
    [Fact]
    public void APairLayersContainmentIsItsBorrowCasesOnly()
    {
        var c = MirBuildTest.Compile("func pd<s/T>(x: ref/i32, v: s/(uniq/i32 during x)) -> ref/i32 during x\n    s is owner or uniq\n    var w = v\n" +
            "    let q = w@follow@follow@ref\n    return q\n" + Main);
        var found = Assert.Single(Found(c.BuildMir()));
        Assert.Equal((DiagnosticCode.UnprovenOriginRelation_Kd, "q", 2UL), (found.Problem.Code, Line(c, found.Problem.Subject), found.Problem.Views));
    }

    // j-bits: 70 fixed sources through one local region into one target take two bitset words; each source the premises do not order
    // is its own problem at the one subject, the target's own source none.
    [Fact]
    public void SeventyFixedSourcesAreSixtyNineProblems()
    {
        var text = new StringBuilder("func bits(").AppendJoin(", ", Enumerable.Range(0, 70).Select(static i => $"p{i}: ref/i32")).Append(") -> ref/i32 during p0\n    var v = p0\n");
        for (var i = 1; i < 70; i++)
        {
            text.Append($"    v = p{i}\n");
        }

        var unknowns = Unknowns(MirBuildTest.Compile(text.Append("    return v\n").Append(Main).ToString()));
        Assert.Equal(Enumerable.Range(1, 69).Select(static i => $"v: in{i} > in0").Order(StringComparer.Ordinal), unknowns.Order(StringComparer.Ordinal));
    }

    // R4-M114 (E4 for MIR atoms): a Field initializer's Ref, evaluated in the constructor's body, is the layer's part, its constructor
    // body's own Ref is not, so containment edges are judged with their part's oracle.
    [Fact]
    public void AFieldInitializersRefIsTheLayersPart()
    {
        var c = MirBuildTest.Compile("group Util\n    public func first(r: ref/i32) -> i32 => r@follow\nstruct S {a}\n    public let r: ref/i32 during a\n" +
            "    public let n: i32 = Util.first((5@ref@ref)@follow@ref)\n    public init(r: ref/i32 during a)\n        self.r = r\n" +
            "        let m = (6@ref@ref)@follow@ref\n        _ = m\n" + Main);
        var program = c.BuildMir();
        var body = program.Bodies.ToArray().Single(x => x.Key.Decl?.Name == "init" && x.Source.Module == 0);
        var key = body.Key.Body;
        var parts = new List<string>();
        foreach (var statement in body.Statements)
        {
            if (statement is { Kind: MirStatementKind.Assign, Rvalue: { Kind: MirRvalueKind.Ref, Type.Origin: { } origin } } && body.Subject(statement.Source) is var site)
            {
                parts.Add($"{Line(c, site)} {c.Types.OriginRows(key).InLayer(c.Types.OriginAtom(key, origin, site))}");
            }
        }

        Assert.Contains("(5@ref@ref)@follow@ref True", parts);
        Assert.DoesNotContain(parts, static x => x.StartsWith("(6@ref", StringComparison.Ordinal) && x.EndsWith("True", StringComparison.Ordinal));
    }

    // D20 (R4-M15a): the arena's words are admitted by the analyses' one byte limit, 6/5 of 64 MiB (A1's sixth lane, the owner's O-342
    // Q2 (a)); at the counts of the smallest body over it (78,643 inner components and 8,192 fixed sources) the stratum would skip the body with OwnershipStorageLimit_Kd. The largest test body
    // here needs about a thousand words (V16 (9) at N = 128), so no body binds within the test budget (2a0-D §10's shortfall).
    [Fact]
    public void TheArenaIsAdmittedByTheAnalysesLimit()
    {
        Assert.True(MirDataflow.Within(64L * 1024 * 1024 * 6 / 5 / 8));
        Assert.False(MirDataflow.Within((64L * 1024 * 1024 * 6 / 5 / 8) + 1));
        Assert.True(MirDataflow.Within(TyCtxt.OriginChains.ArenaWords(78_642, 0, 8_192)));
        Assert.False(MirDataflow.Within(TyCtxt.OriginChains.ArenaWords(78_643, 0, 8_192)));
        Assert.Equal(4, TyCtxt.OriginChains.ArenaWords(1, 3, 70));
    }

    // V16 A3 (9) (2a0-D §6.4): N chained locals and N signature Origins into one fixed target, with premises ordering them, keep the work
    // within c·(N_o + E_o·⌈F/64⌉ + Ft·(Pm + ⌈F/64⌉)) at N, 2N and 4N.
    [Fact]
    public void TheUnknownWorkScalesWithTheChain()
    {
        var sizes = new[] { 32, 64, 128 };
        var ratios = new double[sizes.Length];
        for (var i = 0; i < sizes.Length; i++)
        {
            var (origins, _, c) = Judged(Chained(sizes[i], string.Empty), "f");
            Assert.Empty(Origins(c));
            var n = sizes[i];
            ratios[i] = origins.Work / (double)((4 * n) + (2 * n * ((n + 63) / 64)));
        }

        Assert.All(ratios, static x => Assert.InRange(x, 0.1, 8));
    }

    // V16 "a 64-view pair body": six pair binders and one row masked by the first form two classes, and the work stays within c of the
    // body with one view.
    [Fact]
    public void SixtyFourViewsFormTwoClasses()
    {
        var binders = string.Join(", ", Enumerable.Range(0, 6).Select(static i => $"s{i}/T{i}"));
        var (one, _, _) = Judged(Chained(32, "    let w: Option<s0/(ref/i32 during p1) during p2> = .None\n", "<s0/T0>", "    s0 is ref\n"), "f");
        var cases = string.Concat(Enumerable.Range(0, 6).Select(static i => $"    s{i} is owner or ref\n"));
        var (many, _, _) = Judged(Chained(32, "    let w: Option<s0/(ref/i32 during p1) during p2> = .None\n", $"<{binders}>", cases), "f");
        Assert.Equal((1, 2), (one.Classes, many.Classes));
        Assert.True(many.Work <= (4 * one.Work) + 1024, $"work {one.Work}, {many.Work}");
    }

    // The Unknown problems of a program's own bodies: subject, ends and whether an Equality row failed both ways.
    private static List<string> Unknowns(Compilation c)
    {
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return [.. Found(program).Where(static x => x.Problem.Code == DiagnosticCode.UnprovenOriginRelation_Kd).Select(x =>
            $"{Line(c, x.Problem.Subject)}: {Name(x.Problem.Reason.Longer!)} {(x.Problem.Reason.Equality ? "==" : ">")} {Name(x.Problem.Reason.Shorter!)}")];
    }

    // An end as the tests write it: a named Origin by its name, an omitted input Origin by its index (a Closure's prefixed), a meet by its
    // operands.
    private static string Name(BoundOrigin origin) => origin.Kind switch
    {
        OriginKind.Intersection => "(" + string.Join(" and ", origin.Operands.Select(Name)) + ")",
        OriginKind.Input => (origin.Binder is FunctionKoto { IsAnonymous: true } ? "closure.in" : "in") + origin.InputIndex,
        _ => origin.Name,
    };

    // N parameters whose Origins outlive p0, chained through N locals into the result during p0.
    private static string Chained(int n, string extra, string generics = "", string clauses = "")
    {
        var text = new StringBuilder($"func f{generics}(").AppendJoin(", ", Enumerable.Range(0, n + 1).Select(static i => $"p{i}: ref/i32")).Append(") -> ref/i32 during p0\n");
        text.Append(clauses);
        for (var i = 1; i <= n; i++)
        {
            text.Append($"    origin p{i} outlives p0\n");
        }

        text.Append(extra).Append("    var v1 = p0\n    v1 = p1\n");
        for (var i = 2; i <= n; i++)
        {
            text.Append($"    var v{i} = v{i - 1}\n    v{i} = p{i}\n");
        }

        return text.Append($"    return v{n}\n").ToString();
    }
}
