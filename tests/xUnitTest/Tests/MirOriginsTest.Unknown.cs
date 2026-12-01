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
    // candidate, h1.s or a, which reaches nothing), r5-192-i, r5-193-i and r5-exist-i (x.r is contravariant, SPEC 15.3.5, with the lower
    // bounds h1.r in every case and b where s is ref). tw-pair-v and tw-pair-i keep one record each, at z's fit of x.r (tw-pair-v's is
    // PLAN G1584's): r's region at `return r` holds (two before).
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
    [InlineData(Callback + "func f(b: ref/i32, h1: C, p: ref/i32 during static) -> i32\n    var h: C{x} = h1@move\n    let n = h.call(p)\n" + ContraParam, "y: Inference > in0")]
    [InlineData(Callback + "func f(a: ref/i32, b: ref/i32, g: (ref/i32 during a) -> i32) -> i32\n    let h0 = C.init(g@move)\n" + ContraLow, "y: Inference > in1")]
    [InlineData(R5Head + "    origin b outlives h1.r\n    origin t outlives h1.r\n" + R5Fit + R5Shorter, "y: in0 > Inference")]
    [InlineData(R5Head + "    origin b outlives h1.r\n    origin b outlives t\n" + R5Fit + R5Longer, "y: Inference > in0")]
    [InlineData(R5Head + "    origin h1.r outlives t\n" + R5Fit + R5Longer, "y: Inference > in0")]
    [InlineData(TwPairHead + "    origin b outlives h1.r\n    origin h1.r outlives a\n" + TwPair, "y: Inference > a")]
    [InlineData(TwPairHead + "    origin h1.r outlives a\n" + TwPair, "y: Inference > a")]
    public void AConditionalEntryIsJudgedUnderItsCondition(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // Kept apart (PLAN G1667's reproducer, not a row of LR-cyc's): SPEC 15.6.5, 15.3.6 :445, where s is owner k's `x.s outlives q` is
    // absent and a, on the reading cycle {a, x.s}, is no proven lower bound of x.s, so x.s has no candidate and `=> z` leaves
    // `x.s outlives t` unproven. The owner case's read answers that (RegionValue(x.s, {s}) is null by the cut), but A5's split proves the
    // failed source by its value in case 0 (q), so the program is accepted on dev and at LR-cyc's head alike. The row fails by design, so
    // it is Explicit until PLAN G1667 judges the source by its value in the class's case (its expectation unchanged; M's ruling 10). The
    // expectation is derived from SPEC, never observed (dev and the head give none), so G1667 may record it at another slot. Its V
    // twin n1v runs: g bounds x.s below by q in every case, so the owner case's read, the pass over the regions of x.s's mark, gives q.
    [Theory]
    [InlineData(Callback + N1Head + N1Tail, "z: Inference > in2", Explicit = true)] // n1-case: I (SPEC 15.6.5, 15.3.6): in the owner case a is no proven lower bound of x.s
    [InlineData(Callback + N1Head + "    let g: ref/i32 during q = z\n" + N1Tail)] // n1v: V (SPEC 15.2.3 :205, 15.3.6 :443, :445): in each case q, proven to outlive a, is x.s's strongest lower bound, so x.s = q outlives t
    public void AReadingCycleUnderAPairBinderIsJudgedInEachCasePendingG1667(string source, params string[] expected)
        => Assert.Equal(expected, Unknowns(MirBuildTest.Compile(source + Main)));

    // (s2) at a call's region (m-s2-cond's s3-a2, V, and s3-a2-i, I): t's region q is mk's call region, bounded by p's `static` and,
    // where s is ref, x's slot o; g reads it through t as its candidate against r, which w's well-formedness gives o where s is ref. Before,
    // o's fit is unproven under no borrow, so q is still forming and g's failing chain is the nested-body limit; s3-a2-i keeps it (no
    // premise names o).
    [Theory]
    [InlineData(PairMk + "func k<s/T>(w: ref/Option<s/T> during r, x: s/T, p: ref/i32 during static) -> i32\n" + S3A2)]
    [InlineData(PairMk + "func k<s/T>(w: ref/i32 during r, x: s/T, p: ref/i32 during static) -> i32\n" + S3A2, "Unsupported_Kd t")]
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
