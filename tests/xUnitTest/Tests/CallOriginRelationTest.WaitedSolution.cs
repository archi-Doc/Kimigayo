// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// J2's fix for the Middle's NO CONSENT on C-373 (PLAN G936; design `J2\design-fix.md` revision 3; the owner's O-358 (a), O-362 (a),
// O-368 (a); SPEC 10.1, 10.4, 10.8, 10.8.1, 15.3.3, 15.3.6, 15.6.1, 15.6.5, 15.8.2; DECISIONS BU-104). A waited variable's solution
// is one value for every reader, `(E and region)`: the evidence candidate met with the call's region. Each row is labelled from SPEC
// before any build's output; its id is the design's.
public partial class CallOriginRelationTest
{
    // gc's region leads p down to a0 and x0, and each is a or b in its binder's borrow case alone.
    internal const string ChainOfCases = ResultPremiseTest.Convs +
        "func sink<s2/U, t2/X>(wp: ref{origin p0}/V, wa: s2{origin a0}/U, wc: t2{origin x0}/X, wb: Conv{i: origin h, o: a0}) -> i32\n    s2 is owner or ref\n    t2 is owner or ref\n    p0 outlives h\n    a0 outlives x0\n    return 7\n" +
        "func f<s/T, t/X>(wp: ref{origin p}/V, wm: Option<s{origin a}/ref{p}/V>, wa: s{a}/i32, wc: t{origin b}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    p outlives b\n    let gc = idc()\n    return sink(wp, wa@move, wc@move, gc@move)\n";

    // xx has b where s is a borrow and d's region in every case, so n is stored in d where s is an owner.
    private const string SlotOverD = "struct D {origin s}\n    Self is Copy\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc leak<s/T>(p: ref/i32, m0: s/T, n: ref/i32, b0: ref{origin b}/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n    n outlives b\n    var d = p\n#    let a: Option<s{b}/i32> = .None\n    let w: (Option<D{origin m}>, Option<s{m}/i32>) = (.None, a@move)\n    let dd: Option<D{d}> = .None\n    let x6: (Option<D{origin xx}>, Option<D{xx}>) = (w.0, dd)\n    let y: Option<ref{xx}/i32> = .Some(n)\n";

    // n is invariant: m in every case, b1 where s is a borrow; m waits for its argument and is p.
    private const string LowAndCases = Takes +
        "struct I {origin s}\n    public let call: Option<(ref{s}/i32) -> ref{s}/i32>\nfunc low<s2/U>(e: C{origin m}, v: Option<s2{origin n}/U>, l: ref{origin g}/i32) -> I{n}\n    s2 is owner or ref\n    m outlives n\n    n outlives g\n    return $abort(\"no\")\n" +
        "func f<s/T>(a: C{origin p}, b: C{origin q}, v: s{origin b1}/i32, z: ref{origin z0}/i32, y: ref{origin y0}/i32, c: bool) -> i32\n    s is owner or ref\n    p outlives q\n    b1 outlives p\n#    p outlives y0\n";

    private const string ReadsK = "    let u: Option<ref{k}/i32> = .None\n    let w: Option<ref{z0}/i32> = u\n    return 0\n";

    private const string LendTwo = ResultPremiseTest.MarkedV +
        "func lend2(wa: ref{origin a0}/V, wb: ref{origin b0}/V, wm: Option<ref{origin m0}/V>) -> ref{origin x0}/V\n    a0 outlives m0\n    b0 outlives m0\n    m0 outlives x0\n    return wa\nfunc f(wa: ref{origin a}/V) -> i32\n    let v0 = V.init(7)\n    let t = lend2(v0@ref, wa, .None)\n";

    private const string LendCase = ResultPremiseTest.MarkedV +
        "func pick2<s2/U>(wa: s2{origin x0}/U, wb: ref{x0}/V, wm: Option<ref{x0}/V>) -> ref{x0}/V\n    s2 is owner or ref\n    return wb\nfunc f<s/T>(wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    let v0 = V.init(7)\n    let t = pick2(wa@move, v0@ref, .None)\n";

    // Valid programs: accepted. Rejected by J2's head 3bdcde1ab (a regression against G913) or by G913 too (an acceptance move
    // toward the label), as the design's coverage table names each.
    [Theory]
    // A Type's declared relation over the variable (D3a): at a call's input, in a slot's solution, at a result, through a later use, a pattern, a function reference, a conformance or Constraint subject.
    // t7cs
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, st())\n")]
    // t7c0
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g0(x: Option<T{origin q}>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g0(.None)\n")]
    // tt3v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc h<U>(x: Option<ref{origin c}/U>, y: ref{c}/U) -> i32\n    return 0\nfunc k(p: ref/i32, t: T{p}) -> i32\n    p outlives static\n    return h(.None, t@ref)\n")]
    // rt2v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g2(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}>\n    q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = g2(.None, p)\n    return 0\n")]
    // use1v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q}\n    q outlives static\n    return T.init(x: y)\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk(.None, p)\n    let z = t.x\n    return 0\n")]
    // rk1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gr(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}>\n    q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n")]
    // dc1v
    [InlineData("func g(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> i32\n    q outlives static\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    return g(.None, p)\n")]
    // fr1v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g0(x: Option<T{origin q}>) -> i32\n    return 0\nfunc k() -> i32\n    let f = g0\n    return f(.None)\n")]
    // fr2v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let f = g\n    return f(.None, p)\n")]
    // cs1v
    [InlineData("contract Mk\n    associate Tag{origin a} is i32\nstruct T {origin a}\n    Self is Mk\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q}\n    q outlives static\n    return T.init(x: y)\nfunc need<U>(x: ref{origin c}/U) -> i32\n    U is Mk\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk(.None, p)\n    return need(t@ref)\n")]
    // rf7
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    var a = p\n    return g(.None, a)\n")]
    // rf13
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g0(x: Option<T{origin q}>, y: Option<ref{q}/i32>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    return g0(.None, .Some(p))\n")]
    // bx2v
    [InlineData("struct Bx<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc keepB<T>(x: Option<Bx<T>>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc use() -> i32\n    return keepB(.None, one())\n")]
    // bxk1v
    [InlineData("struct Bx<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc keepK(x: Option<Bx<ref{origin k}/i32>>, y: ref{k}/i32) -> i32\n    k outlives static\n    return 0\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc use() -> i32\n    return keepK(.None, one())\n")]
    // ow1v
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    p outlives static\n    return keepO(.Some(p), p)\n")]
    // A construction: one value for the fixed-binding re-check (D1, D2), the owner Type's declared relation as the call's row (D3b) or the proof's, the owner's Constraints (D4).
    // gc2c
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc g(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        let x = Gc.init(b, .Some(a))\n    f()\n    return 0\n")]
    // gc2e
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc g(q: ref/i32) -> i32\n    let s: Option<ref/i32> = .Some(q)\n    let x = Gc.init(q, s)\n    return 0\n")]
    // gc3v
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc g(q: ref/i32) -> i32\n    let x = Gc.init(q, .None)\n    return 0\n")]
    // gc4v
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\n    public init(x: T, o: Option<T>, n: i32)\n        self.t = x@move\n        self.o = o@move\nfunc g(q: ref/i32) -> i32\n    let x = Gc.init(q, .Some(q))\n    return 0\n")]
    // gcs1v
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc g() -> i32\n    let x = Gc.init(one(), .Some(one()))\n    return 0\n")]
    // rk5
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nstruct Gc<U>\n    public let t: U\n    public let o: Option<U>\n    public init(x: U, o: Option<U>)\n        self.t = x@move\n        self.o = o@move\nfunc k(p: ref/i32, t1: T{p}, t2: T{p}) -> i32\n    let g = Gc.init(t1@ref, .Some(t2@ref))\n    return 0\n")]
    // rf9
    [InlineData("struct W {origin a}\n    public let x: ref{a}/i32\n    public let o: Option<ref{a}/i32>\n    public init(x: ref{a}/i32, o: Option<ref{a}/i32>)\n        self.x = x\n        self.o = o@move\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let w = W.init(st(), .Some(st()))\n    return 0\n")]
    // rf10
    [InlineData("struct W {origin a}\n    public let x: ref{a}/i32\n    public let o: Option<ref{a}/i32>\n    public init(x: ref{a}/i32, o: Option<ref{a}/i32>)\n        self.x = x\n        self.o = o@move\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k(q: ref/i32) -> i32\n    let w = W.init(q, .Some(q))\n    return 0\n")]
    // gco1v
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc g() -> i32\n    let x = Go.init(one(), .Some(one()))\n    return 0\n")]
    // ap1v
    [InlineData("struct Ap<V, F>\n    F is Callable<() -> V>\n    public let f: F\n    public let y: V\n    public let o: Option<V>\n    public init(f: F, y: V, x: Option<V>)\n        self.f = f@move\n        self.y = y@move\n        self.o = x@move\nfunc use(q: ref/i32) -> i32\n    let a = Ap.init(func [q] () => q, q, .Some(q))\n    return 0\n")]
    // rc1v
    [InlineData("struct T3 {origin a}\n    a outlives static\n    public let o: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let t = T3.init(o: .Some(st()))\n    return 0\n")]
    // rc2v
    [InlineData("struct T3 {origin a}\n    a outlives static\n    public let o: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = T3.init(o: .Some(p))\n    return 0\n")]
    // rc3v
    [InlineData("struct T4 {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public let o: Option<ref{a}/i32>\n    public init(x: ref{a}/i32, o: Option<ref{a}/i32>)\n        self.x = x\n        self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let t = T4.init(x: st(), o: .Some(st()))\n    return 0\n")]
    // ec1v
    [InlineData("enum E2 {origin a}\n    a outlives static\n    One(ref{a}/i32)\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let e = E2.One(st())\n    return 0\n")]
    // ec2v
    [InlineData("enum E3 {origin a}\n    a outlives static\n    Two(Option<ref{a}/i32>)\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let e = E3.Two(.Some(st()))\n    return 0\n")]
    // rc1v's waiting part with its `let` region read in a Closure (PLAN G1544 2a, design d5 §D5.3; fail-before on 27ce27522e: Q-879's
    // UnprovenOriginRelation_Kd at `t`): the waiting fit's `static` or `p`, proven by k's premises, is the call region's candidate (SPEC
    // 15.3.6), which the Closure reads (15.6.5's Closure sentence).
    // rc1r-cap
    [InlineData("func mk1r(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let t = mk1r(.Some(st()))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n")]
    // c3b3r-cap
    [InlineData("func mk3r(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk3r(.Some(p))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n")]
    // h-p-pre
    [InlineData("func mk3r(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk3r(.Some(p))\n    let g = func () -> ref{p}/i32 => t\n    return 0\n\n")]
    // h-static-param
    [InlineData("func mk3r(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc k(p: ref{static}/i32) -> i32\n    let t = mk3r(.Some(p))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n")]
    // h-var-pre (G1544-12 B2's twin): the call region's bound is `a`'s `var` region, followed to `p` (SPEC 15.3.6); the premise that
    // proves the fit adds no bound and removes none.
    [InlineData("func mk3r(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    var a = p\n    let t = mk3r(.Some(a))\n    let g = func () -> ref{p}/i32 => t\n    return 0\n\n")]
    // hole6_ok
    [InlineData("func mk(p: Option<ref{origin b}/ref{origin a}/i32>, u: Option<ref{a}/ref{origin e}/i32>, w: Option<ref{b}/ref{origin d}/i32>, y: ref{b}/i32, z: ref{e}/i32, x: ref{a and d}/i32, f: (ref{a}/i32, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref{static}/i32) -> i32\n    let short = 2\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, s, s, s, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (v2, c3) => 0))\n")]
    // The solve of the callee's other variables (D1's Origin half): a clause that bounds another variable through the waited one (reading RF7), an invariant end, an equality, an associate.
    // as1v
    [InlineData("contract C\n    associate Item{origin a, origin b} is ref{b}/ref{a}/i32\nstruct S\n    Self is C\nfunc f(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> S.Item{q, c}\n    q outlives c\n    $abort(\"unused\")\nfunc k(p: ref/i32, d: ref/i32) -> i32\n    p outlives d\n    let r = f(.None, p, d)\n    return 0\n")]
    // as1i
    [InlineData("contract C\n    associate Item{origin a, origin b} is ref{b}/ref{a}/i32\nstruct S\n    Self is C\nfunc f(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> S.Item{q, c}\n    q outlives c\n    $abort(\"unused\")\nfunc k(p: ref/i32, d: ref/i32) -> i32\n    let r = f(.None, p, d)\n    return 0\n")]
    // as2v
    [InlineData("func f2(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> i32\n    q outlives c\n    return 0\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    p outlives d\n    return f2(.None, p, ud)\n")]
    // as3v
    [InlineData("contract C\n    associate Item{origin a, origin b}\n        a outlives b\nstruct S\n    Self is C\n    associate C.Item{_, _} is i32\nfunc f3(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> S.Item{q, c}\n    q outlives c\n    return 42\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    p outlives d\n    let r = f3(.None, p, ud)\n    return 0\n")]
    // t5v
    [InlineData("func f5(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> i32\n    q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f5(.Some(w), p, d)\n")]
    // t6v
    [InlineData("func f2(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> i32\n    q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    p outlives d\n    w outlives d\n    return f2(.Some(w), p, ud)\n")]
    // t7v
    [InlineData("func f7(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> ref{c}/i32\n    q outlives c\n    $abort(\"no\")\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> ref{d and p and w}/i32\n    return f7(.Some(w), p, d)\n")]
    // eq1v
    [InlineData("func f6(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> i32\n    q outlives c\n    c outlives q\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f6(.None, p, d)\n")]
    // eq2v
    [InlineData("func f6(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> i32\n    q outlives c\n    c outlives q\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f6(.Some(w), p, d)\n")]
    // adv2-cyc-v (PLAN G1801 (13); R7-M266): two waited variables equal by a clause read each other in turn, written from one state
    [InlineData("func f2e(x: Option<ref{origin q}/i32>, y: ref{q}/i32, x2: Option<ref{origin r}/i32>, y2: ref{r}/i32) -> ref{r}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32) -> i32\n    let t = f2e(.Some(w1), p, .Some(w2), p)\n    let u: ref{w1 and w2 and p}/i32 = t\n    return 0\n\n")]
    // The region keeps its recorded bounds (D1c): Owned over the result of either half, through a local and in place.
    // cs2v
    [InlineData("func one() -> ref{static}/i32 => $abort(\"no\")\nfunc keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k() -> i32\n    let r = keep(.Some(one()), one())\n    return needO(r)\n")]
    // cs3v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let r = keep(.Some(p), p)\n    return needO(r)\n")]
    // cs4v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let r = keep(.None, p)\n    return needO(r)\n")]
    // rq1
    [InlineData("func keepk(x: Option<ref{origin c}/ref{origin k}/i32>, y: ref{c}/ref{k}/i32) -> ref{k}/i32 => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    p outlives static\n    let r = keepk(.Some(p@ref), p@ref)\n    return needO(r)\n")]
    // rq2
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    p outlives static\n    let r = keep(.Some(p@ref), p@ref)\n    return needO(r)\n")]
    // r2v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc pin(x: uniq/ref{origin a}/i32, y: ref{a}/i32) -> i32 => 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    var r = keep(.Some(p), p)\n    let n = pin(r@uniq, q)\n    return needO(r)\n")]
    // rr1v
    [InlineData("func keep<T>(x: Option<T>, y: T) -> T => $abort(\"no\")\nfunc set<U>(x: uniq/U, v: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    return set(keep(.Some(p), p)@uniq, q)\n")]
    // A Closure that captures the result (C2): r's call region is fixed by its `let`, so it is no call region still forming
    // (FormingCallRegion) and the Closure reads it as its value, in turn included.
    // cap11
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32 => r@follow\n    return g()\n")]
    // cap14
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> ref{r}/i32\n        return r\n    return g()@follow\n")]
    // cap14d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] () -> ref{r}/i32\n        return r\n    return g()@follow\n")]
    // cap15d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] () -> ref{b}/i32\n        return r\n    return g()@follow\n")]
    // cap15 (FCR's F1): r's value is the meet of b's region and keep's call region; b's region is carried in turn with its value p,
    // and the call region's source p reaches b's region through that Value edge, so `{b}` holds (SPEC 15.3.6, 15.6.5).
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> ref{b}/i32\n        return r\n    return g()@follow\n")]
    // Two overloads (10.1 Unknown applicability, 10.4): the selected candidate shows at `let z: i32 = r`.
    // tr1v
    [InlineData("alias One\nalias Two\nstruct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\ninternal group One\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32 => 0\ninternal group Two\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n")]
    // tr2v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc h(x: Option<ref{origin c}/T>, y: ref{c}/T) -> i32 => 0\nfunc h<U>(x: Option<ref{origin c}/U>, y: ref{c}/U) -> bool => true\nfunc k(p: ref/i32, t: T{p}) -> i32\n    p outlives static\n    let r = h(.None, t@ref)\n    let z: i32 = r\n    return z\n")]
    // tr3v
    [InlineData("alias One\nalias Two\nstruct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\ninternal group One\n    internal func h<U>(x: Option<ref{origin c}/U>, y: ref{c}/U) -> i32 => 0\ninternal group Two\n    internal func h<U>(x: Option<ref{origin c}/U>, y: ref{c}/U, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32, t: T{p}) -> i32\n    p outlives static\n    let r = h(.None, t@ref)\n    let z: i32 = r\n    return z\n")]
    // tr5v
    [InlineData("alias One\nalias Two\nstruct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\ninternal group One\n    internal func g0(x: Option<T{origin q}>) -> i32 => 0\ninternal group Two\n    internal func g0(x: Option<T{origin q}>, n: i32 = 0) -> bool => true\nfunc k() -> i32\n    let r = g0(.None)\n    let z: i32 = r\n    return z\n")]
    // A call's result Type's declared relation over the call's region (revision 3): the result row at the call, which every derived place (a later call, a pattern, a field, a returned value, a default) rests on.
    // c3e1v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k() -> i32\n    let t = mk(.None, st())\n    return 0\n")]
    // c3e3v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk(.None, p)\n    return 0\n")]
    // c3b3v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk3(x: Option<ref{origin q}/i32>) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let t = mk3(.Some(p))\n    return 0\n")]
    // d4e3v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gr(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}> => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n")]
    // ff2bv
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nstruct S2 {origin b}\n    b outlives static\n    public let t: Option<T{b}>\n    public init(t: Option<T{b}>) => self.t = t@move\nfunc mks(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> S2{q} => $abort(\"no\")\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let s = mks(.None, st())\n    let o = s.t@ref\n    return 0\n")]
    // da1v
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gd(y: ref{origin q}/i32, x: Option<T{q}> = .None) -> i32\n    return 0\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    return gd(st())\n")]
    // PLAN G492-a (ii) Revision 5 (design-ii.md §13.18.9-11; labels rev5\labels-b1.md, labels-var.md, r2's): in a nested body an enclosing
    // local region at a longer end reads as its solved value, a `let` region's value or a `var` region's meet of its recorded bounds (the
    // owner's O-422 (a)): two and three bodies down (q1-q3), a `var` capture over an enclosing `let` (q2v, q2w, q2wl), pk7vv, cap15dvar
    // and f4v (valid programs dev rejects), and definition cycles (s1v-s3v).
    // q1
    [InlineData("func f(p: ref/i64) -> i64\n    let a = p\n    let g = func [a] () -> i64\n        let b = a\n        let h = func [b] () -> ref{p}/i64 => b\n        return 0\n    return 0\n")]
    // q2
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        let b = a\n        let h = func [b] () -> ref{r}/i32 => b\n        return 0\n    return 0\n")]
    // q3
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        let h = func [a] () -> ref{r}/i32 => a\n        return 0\n    return 0\n")]
    // q2v
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref{r}/i32 => b\n        return 0\n    return 0\n")]
    // q2w
    [InlineData("func f(p: ref/i32) -> i32\n    var r = p\n    let a = r\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref{r}/i32 => b\n        return 0\n    return 0\n")]
    // q2wl
    [InlineData("func f(p: ref/i32) -> i32\n    let a = p\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref{p}/i32 => b\n        return 0\n    return 0\n")]
    // pk7vv
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    var a = r\n    let k = func [a] () -> ref{r}/i32 => a\n    return 0\n")]
    // cap15dvar
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = b\n    let g = func [r] () -> ref{b}/i32\n        return r\n    return g()@follow\n")]
    // s1v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let c = q\n    let g = func [a, c] () -> i32\n        var b = a\n        b = c\n        let h = func [b] () -> ref{a and c}/i32 => b\n        return 0\n    return 0\n")]
    // s2v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var r = p\n    let g = func [r] () -> i32\n        var b = r\n        let h = func [b] () -> ref{r}/i32 => b\n        return 0\n    return 0\n")]
    // s3v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var x = p\n    var w = x\n    x = w\n    let h = func [x] () -> ref{p}/i32 => x\n    return 0\n")]
    // f4v
    [InlineData("func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    var s = b@ref\n    var r = s\n    let c = func [r] () -> ref{s}/i32 => r\n    let v = c()\n    see(v)\n")]
    // jc1 (PLAN G1379, B's ruling 10; DECISIONS BU-223 as amended): rc3v's `same3` with the per-call `b` for the written `c` (SPEC
    // 15.3.4): J2 opens the input as it opens an Origin parameter, so `b` is the meet of `c` and k's `b` (O at `c` before).
    [InlineData("func h(x: Option<ref{b}/i32>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    return h(.Some(c), b)\n")]
    // tw-r5-or, tw-r6-not (PLAN G1834; R7-M256's c-case guards): a Constraint that holds whatever its Contract argument's Origin is (`or
    // Copy` under a Copy premise, `not` at a primitive) reads the waited variable only through its Contract reference, which J2's
    // `blocked` misses (G1834), so it opens; d2's case test leaves J2's openings as they are.
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc keepE<U>(x: Option<ref{origin c}/i32>, y: ref{c}/i32, u: ref/U) -> i32\n    U is Eats<ref{c}/i32> or Copy\n    return 0\nfunc use<V>(p1: ref{origin a}/i32, p2: ref{origin b}/i32, v: ref/V) -> i32\n    V is Copy\n    return keepE(.Some(p2), p1, v)\n")]
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc keepN<U>(x: Option<ref{origin c}/i32>, y: ref{c}/i32, u: ref/U) -> i32\n    U is not Eats<ref{c}/i32>\n    return 0\nfunc use(p1: ref{origin a}/i32, p2: ref{origin b}/i32, v: ref/i32) -> i32\n    return keepN(.Some(p2), p1, v)\n")]
    // The solution has one spelling in a candidate's evaluation, its first solve's (SPEC 10.5.4, 15.3.6; PLAN G2043; DECISIONS R7-M327):
    // the completed waiting part's fit and its inner slot's relation are recorded on that spelling's row and are the region's bounds.
    // ref-clo-v (a borrow of a value that holds one)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eP(x: Option<ref{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    h outlives k\n    let r = eP(.Some(h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n")]
    // second-clo-v (the waiting argument second)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eS(y: ref{origin c}/i32, x: Option<ref{c}/D>) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    h outlives k\n    let r = eS(k, .Some(h))\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n")]
    // uniq-clo-v (an exclusive borrow)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eU(x: Option<uniq{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: uniq/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    h outlives k\n    let r = eU(.Some(h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n")]
    // twod-clo-v (a Case with two payloads)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nenum Two<T, W>\n    Both(T, W)\n    Neither\nfunc e2d(x: Two<ref{origin c}/D, ref{c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    h outlives k\n    let r = e2d(.Both(h, h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n")]
    // nest-clo-v (a nested Case)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eN(x: Option<Option<ref{origin c}/D>>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    h outlives k\n    let r = eN(.Some(.Some(h)), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n")]
    // xtw-v (two opened variables related by a clause)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc tw(x: Option<ref{origin c}/D>, z: Option<ref{origin d}/D>, y: ref{c}/i32, w: ref{d}/i32) -> ref{d}/i32\n    c outlives d\n    return w\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref{k}/i32\n    h.s outlives k\n    g.s outlives k\n    h outlives k\n    g outlives k\n    let r = tw(.Some(h), .Some(g), k, k)\n    let g9 = func [r] () -> ref{k}/i32 => r\n    return g9()\n")]
    // xtwo-v (the call inside the call)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eP(x: Option<ref{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref{k}/i32\n    h.s outlives k\n    g.s outlives k\n    h outlives k\n    g outlives k\n    let r = eP(.Some(h), eP(.Some(g), k))\n    let g9 = func [r] () -> ref{k}/i32 => r\n    return g9()\n")]
    // r-thr-v (a clause beside case limits; rejected before)
    [InlineData("func g3<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U, w: s2{origin r}/U) -> ref{q}/i32\n    s2 is owner or ref\n    r outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, z2: s{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let t = g3<s/i32>(.Some(p), z@move, z2@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n")]
    // r-clb2-v (a clause from evidence beside a case limit; rejected before)
    [InlineData("func gq<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U, w: ref{origin r}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    r outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let t = gq<s/i32>(.Some(p), z@move, d)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n")]
    // e-wfp2-v (a nested borrow beside a case limit; rejected before)
    [InlineData("func keepn<s2/U>(x: Option<ref{origin c}/ref{origin i}/i32>, y: s2{c}/U) -> i32\n    s2 is owner or ref\n    return 0\nfunc k<s/T>(p: ref{origin po}/ref{origin pi}/i32, z: s/T) -> i32\n    s is owner or ref\n    let r = keepn<s/T>(.Some(p), z@move)\n    return 0\n")]
    // A region with a value by case is fixed after the call's last relation, so a clause bounds it as any other (SPEC 15.3.6, 8.15.2;
    // PLAN G2043; DECISIONS R7-M327).
    // ltwo-ref-lim-use-v (a clause over a variable only the completed part solves, beside case limits on both readers)
    [InlineData("func use1(y: ref/i32) -> i32 => 0\nfunc cv<s2/U>(x: Option<ref{origin v}/i32>, y: s2{origin c}/U, y2: s2{origin d}/U, w: ref{c}/i32, e: ref{d}/i32) -> ref{c}/i32\n    s2 is owner or ref\n    v outlives c\n    v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/i32, z: s{origin m}/i32, z2: s{origin m2}/i32, p: ref/i32, e: ref/i32) -> i32\n    s is owner or ref\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    return use1(r)\n")]
    // ltwo-ref-one-use-v (beside one case limit)
    [InlineData("func use1(y: ref/i32) -> i32 => 0\nfunc cv<s2/U>(x: Option<ref{origin v}/i32>, y: s2{origin c}/U, w: ref{c}/i32, e: ref{origin d}/i32) -> ref{c}/i32\n    s2 is owner or ref\n    v outlives c\n    v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/i32, z: s{origin m}/i32, z2: s{origin m2}/i32, p: ref/i32, e: ref/i32) -> i32\n    s is owner or ref\n    let r = cv<s/i32>(.Some(h), z@move, p, e)\n    return use1(r)\n")]
    // ltwo-refd-lim-clo-v (read through a Closure)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc cv<s2/U>(x: Option<ref{origin v}/D>, y: s2{origin c}/U, y2: s2{origin d}/U, w: ref{c}/i32, e: ref{d}/i32) -> ref{c}/i32\n    s2 is owner or ref\n    v outlives c\n    v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/D, z: s{origin m}/i32, z2: s{origin m2}/i32, p: ref/i32, e: ref/i32) -> ref{p}/i32\n    s is owner or ref\n    m outlives p\n    m2 outlives p\n    e outlives p\n    h outlives p\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    let g = func [r] () -> ref{p}/i32 => r\n    return g()\n")]
    // An Origin that a waiting part names and that no evidence names, bounded by a premise or a clause alone, opens as one that evidence
    // bounds does (SPEC 10.5.1, 10.8, 15.3.6: the meet of every upper bound; PLAN G441): k = the payload's bound and the premise's.
    // op-prem-v (T's premise alone bounds k)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32) -> Option<ref{q}/ref{s}/i32>\n    return f(a, .Some(b))\n")]
    // op-let-v (the region is fixed at its call, then read)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32) -> Option<ref{q}/ref{s}/i32>\n    let r = f(a, .Some(b))\n    return r\n")]
    // op-written-v (both layers written)
    [InlineData("func f(t: ref/ref{origin s}/i32, x: Option<ref{origin k}/ref{s}/i32>) -> Option<ref{k}/ref{s}/i32> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32) -> Option<ref{q}/ref{s}/i32>\n    return f(a, .Some(b))\n")]
    // op-if-v (a join of waiting sources)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32, n: bool) -> Option<ref{q}/ref{s}/i32>\n    return f(a, if n => .Some(b) else => .None)\n")]
    // op-clause-v (a clause alone bounds k)
    [InlineData("func h(t: ref{origin m}/i32, x: Option<ref{origin k}/i32>) -> Option<ref{k}/i32>\n    m outlives k\n    return x\nfunc use(a: ref{origin a1}/i32, b: ref{origin q}/i32) -> Option<ref{q}/i32>\n    a1 outlives q\n    return h(a, .Some(b))\n")]
    // op-value-v (a value call of a Function Item)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32) -> Option<ref{q}/ref{s}/i32>\n    let v = f<ref{s}/i32>\n    return v(a, .Some(b))\n")]
    // op-pair-v (the premise holds in the ref case alone)
    [InlineData("func g<T>(t: ref/T, x: Option<ref{origin k}/T>, y: Option<ref{k}/i32>) -> Option<ref{k}/i32> => y\nfunc use<t/T>(a: ref/t{origin o}/T, c: ref{origin q}/i32) -> Option<ref{q}/i32>\n    t is owner or ref\n    T is Owned\n    o outlives q\n    return g(a, .None, .Some(c))\n")]
    // op-slot-v (T opens too: the trial's second solve reads k through it)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{origin s2}/i32, z: ref{origin g}/ref{origin e}/i32) -> Option<ref{g}/ref{e}/i32>\n    s outlives e\n    s2 outlives e\n    q outlives g\n    return f(a, .Some(b))\n")]
    // op-loop-v (an ordinary loop: the element's own Borrow)
    [InlineData("func pick<T>(xs: ref/Array<T>, seed: Option<ref{origin k}/T>) -> i32 => 0\nfunc use(names: ref/Array<ref{origin v}/string>) -> i32\n    var c = 0\n    for x in names => c += pick(names, .Some(x))\n    return c\n")]
    // op-loan-v (r is last read before the write)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc keep<T>(x: Option<T>) -> i32 => 0\nfunc use(a: ref/ref{origin s}/i32) -> i32\n    var v = a@follow\n    let w = v\n    let r = f(a, .Some(v@ref))\n    let c = keep(r)\n    v = w\n    return c\n")]
    // A pair's outer Origin, which SPEC 15.4.3 rule 2 completes a result from, is a fixed Origin of the callee read through the pair's Type
    // argument (SPEC 8.1.1), never a variable of the call solve: an expected result Type beside it, opened or not (PLAN G2758; CheckFaulted_Kd before).
    // bref1-qref-v (q is ref; T waits for make())
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: V, code: i32) -> (q/V, s/T)\n    s is owner\n    q is ref\n    return $abort(\"no\")\nfunc call<U>(x: ref/i32, w: U) -> ()\n    U is Owned\n    let v: (ref/U, i32) = h(1, x, make(), w@move, 0)\n")]
    // res-own-exp-v (q = owner: the result is static, SPEC 15.4.3 rule 3)
    [InlineData("func f<q/R>(n: q/R) -> ref/i32\n    return $abort(\"no\")\nfunc call() -> ()\n    let r: ref/i32 = f(1)\n")]
    // res-own-make-v (q is ref; the call opens for T)
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc f<q/R, T>(n: q/R, t: T) -> (ref/i32, T)\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32) -> ()\n    let r: (ref/i32, i64) = f(x, make())\n")]
    // r6-one-v (the pair's Type argument read through another input `Option<q/V>`, which lends nothing; T waits for make())
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: Option<q/V>) -> (q/V, s/T)\n    s is owner\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32, y: Option<ref/i64>) -> ()\n    let v: (ref/i64, i32) = h(1, x, make(), y)\n")]
    public void AWaitedVariablesSolutionIsOneValueForEveryReader(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // Invalid twins: each Error record, its code and the source at its span, sorted. A relation over the variable is judged once,
    // as an Origin relation at its own site; a relation between Origins fixed in the body stays the formation proof's. The owner's O-835
    // (A) (SPEC 15.3.6): a clause `outlives static` of the callee or of a Type makes the call's region or the construction's slot
    // `static`, so the record is the fitted argument's (the call's or the construction's before, 30 rows; T.init(x: p) was
    // UnprovenConstraint_Kd). rt2i and rk1i: their two declared relations now fix q and do not fail, so their one failure is p's fit
    // (-1 each, DECISIONS Q13). A call's or a construction's fit relates the clause (CallFitRow); a Case payload's relates none yet
    // (E2.One, the `.Some(..)` parts: class 4, PLAN row pending).
    [Theory]
    // A Type's declared relation over the variable (D3a): at a call's input, in a slot's solution, at a result, through a later use, a pattern, a function reference, a conformance or Constraint subject.
    // rt2i (two independent declared relations, the callee's clause and its result Type's, coincide after substitution: each its row; F's J2 ruling 27 (i))
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g2(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}>\n    q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    let t = g2(.None, p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // rk1i (two independent declared relations, the callee's clause and its result Type's, coincide after substitution: each its row; F's J2 ruling 27 (i))
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gr(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}>\n    q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n", "UnprovenOriginRelation_Kd@p)")]
    // dc1i
    [InlineData("func g(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> i32\n    q outlives static\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // fr1i
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g1(x: Option<T{origin q}>, y: Option<ref{q}/i32>) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    let f = g1\n    return f(.None, .Some(v@ref))\n", "UnsatisfiedOriginRelation_Kd@.None, .Some(v@ref))")]
    // fr2i
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    let f = g\n    return f(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // w166 (R7-O1 b1; the Middle's ruling of 2026-11-19): fr2i's direct-call twin, one record, the call's row at `.None`; a value call
    // follows the direct call's rule (J2, SlotSolution.OpenWaited), so `.None` is completed over the call's region and T's clause is the
    // call's row alone (fail-before on 002d32cb0: fr2i gave a second record, Binding's UnprovenConstraint_Kd at `.None`).
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // n4gv, n4gw (R7-O1 b1, the Front's N4): a generic callee's value call opens Origin parameters only, its Type slots fixed at the
    // callee's reference (SPEC 10.8; SlotSolution.OpenWaited's FixedSlot). n4gv: fr2i over a generic callee, the same one record; n4gw
    // (valid): V is `ref{static}/i32` at the reference, so the result returned for static holds, where an opened V would meet its
    // Origin with the call's region.
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gv<V>(x: Option<T{origin q}>, y: ref{q}/i32, v: V) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    let f = gv<i32>\n    return f(.None, p, 1)\n", "UnprovenOriginRelation_Kd@p, 1)")]
    [InlineData("func gw<V>(x: Option<V>, y: V, z: ref{origin q}/i32) -> V => y@move\nfunc k(p: ref{static}/i32, r: ref/i32) -> ref{static}/i32\n    let f = gw<ref{static}/i32>\n    return f(.None, p, r)\n", "")]
    // rf5
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return g(.None, v@ref)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // rf6
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    var a = p\n    return g(.None, a)\n", "UnprovenOriginRelation_Kd@a)")]
    // rf11
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g0(x: Option<T{origin q}>, y: Option<ref{q}/i32>) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return g0(.None, .Some(v@ref))\n", "UnsatisfiedOriginRelation_Kd@v@ref))")]
    // rf12
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc g0(x: Option<T{origin q}>, y: Option<ref{q}/i32>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g0(.None, .Some(p))\n", "UnprovenOriginRelation_Kd@p))")]
    // ko2i
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc use(q: ref/i32) -> i32\n    return keepO(.Some(q), one())\n", "UnprovenOriginRelation_Kd@q), one())")]
    // A construction: one value for the fixed-binding re-check (D1, D2), the owner Type's declared relation as the call's row (D3b) or the proof's, the owner's Constraints (D4).
    // gco1i
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc g(q: ref/i32) -> i32\n    let x = Go.init(q, .Some(q))\n    return 0\n", "UnprovenConstraint_Kd@Go.init(q, .Some(q))")] // gco1i: the construction judges the Type it inferred; `let x` and `x` carry it, so their restating records go (G1278-A, Q13; F's G1278-3)
    // gco2i
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref{static}/i32 => $abort(\"no\")\nfunc g(q: ref/i32) -> i32\n    let x = Go.init(one(), .Some(q))\n    return 0\n", "UnprovenOriginRelation_Kd@q))")]
    // rc1i
    [InlineData("struct T3 {origin a}\n    a outlives static\n    public let o: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T3.init(o: .Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")]
    // rc2i
    [InlineData("struct T3 {origin a}\n    a outlives static\n    public let o: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = T3.init(o: .Some(p))\n    return 0\n", "UnprovenOriginRelation_Kd@p))")]
    // rc3i
    [InlineData("struct T4 {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public let o: Option<ref{a}/i32>\n    public init(x: ref{a}/i32, o: Option<ref{a}/i32>)\n        self.x = x\n        self.o = o\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T4.init(x: st(), o: .Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")] // One record (R7-O1 H: the twin went with Binding's).
    // rf1, rf2, rf8, ec1i: the Type's clause over a local's Borrow or a `var`'s region is the construction's row, judged by A5 with the
    // body's rows (SPEC 15.6.1, 15.6.5; DECISIONS R7-M318): its record replaces the formation proof's UnprovenConstraint_Kd, once (rf8).
    // rf3's ends are fixed in the body, so the proof keeps it.
    // rf1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T.init(x: v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // rf2
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let t = T.init(x: a)\n    return 0\n", "UnprovenOriginRelation_Kd@a)")]
    // rf3
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    let t = T.init(x: p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // rf8
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let o = Option.Some(T.init(x: a))\n    return 0\n", "UnprovenOriginRelation_Kd@a))")]
    // ec1i
    [InlineData("enum E2 {origin a}\n    a outlives static\n    One(ref{a}/i32)\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let e = E2.One(v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // ec2i
    [InlineData("enum E3 {origin a}\n    a outlives static\n    Two(Option<ref{a}/i32>)\n\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let e = E3.Two(.Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")] // One record (R7-O1 H: the twin went with Binding's).
    // The solve of the callee's other variables (D1's Origin half): a clause that bounds another variable through the waited one (reading RF7), an invariant end, an equality, an associate.
    // as2i
    [InlineData("func f2(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> i32\n    q outlives c\n    return 0\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    return f2(.None, p, ud)\n", "UnprovenOriginRelation_Kd@.None, p, ud)")]
    // as3i
    [InlineData("contract C\n    associate Item{origin a, origin b}\n        a outlives b\nstruct S\n    Self is C\n    associate C.Item{_, _} is i32\nfunc f3(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> S.Item{q, c}\n    q outlives c\n    return 42\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    let r = f3(.None, p, ud)\n    return 0\n", "UnprovenOriginRelation_Kd@.None, p, ud)")]
    // t6i: one failure, `w outlives d`, recorded once at `.Some(w)` (the clause row `(p and q) outlives d`, whole for MeetNode, R7-O1 H's
    // F-H-13); its second record at `w` went with PLAN G1921 (a dependent record of one failure, DECISIONS Q13). t7i: one failure,
    // `w outlives (d and p)`, recorded once at the returned call (its records at `.Some(w)` and `w` went with PLAN G1921).
    [InlineData("func f2(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: uniq/ref{origin c}/i32) -> i32\n    q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, ud: uniq/ref{d}/i32) -> i32\n    p outlives d\n    return f2(.Some(w), p, ud)\n", "UnprovenOriginRelation_Kd@.Some(w), p, ud)")]
    // t7i
    [InlineData("func f7(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32) -> ref{c}/i32\n    q outlives c\n    $abort(\"no\")\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> ref{d and p}/i32\n    return f7(.Some(w), p, d)\n", "UnprovenOriginRelation_Kd@f7(.Some(w), p, d)")]
    // Two waited variables on an `outlives` cycle through variables not opened (PLAN G1801 (13); R7-M266): each reads the other's
    // value in turn, and its own region, come back through the cycle, is read at its kept E (OriginInference.Open), so SPEC's record
    // at `v` (`t` here) stands, alone: the call records at `.Some(w2)` and the waiting parts, which SPEC does not give, went with R7-M266
    // and PLAN G1921 (adv4-cyc3n -2, adv3-cyc3 and adv4-share -1 each: one failure, one record; DECISIONS Q13).
    // adv3-cyc3
    [InlineData("func f3c(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32, x2: Option<ref{origin u}/i32>, y2: ref{u}/i32) -> ref{u}/i32\n    q outlives c\n    c outlives u\n    u outlives q\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f3c(.Some(w1), p, d, .Some(w2), p)\n    let v: ref{p and d and w2}/i32 = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // adv4-cyc3n
    [InlineData("func f4c(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32, z2: ref{origin e}/i32, x2: Option<ref{origin u}/i32>, y2: ref{u}/i32) -> ref{q}/i32\n    q outlives c\n    c outlives e\n    e outlives q\n    u outlives e\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f4c(.Some(w1), p, d, p, .Some(w2), p)\n    let v: ref{p and d and w1}/i32 = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // adv4-share
    [InlineData("func f4s(x: Option<ref{origin q}/i32>, y: ref{q}/i32, z: ref{origin c}/i32, x2: Option<ref{origin u}/i32>, y2: ref{u}/i32) -> ref{q}/i32\n    q outlives c\n    c outlives q\n    u outlives c\n    c outlives u\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f4s(.Some(w1), p, d, .Some(w2), p)\n    let v: ref{p and d and w1}/i32 = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // The region keeps its recorded bounds (D1c): Owned over the result of either half, through a local and in place.
    // cs3i
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    let r = keep(.Some(p), p)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // rq1i
    [InlineData("func keepk(x: Option<ref{origin c}/ref{origin k}/i32>, y: ref{c}/ref{k}/i32) -> ref{k}/i32 => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    let r = keepk(.Some(p@ref), p@ref)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // r2i
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc pin(x: uniq/ref{origin a}/i32, y: ref{a}/i32) -> i32 => 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    var r = keep(.Some(p), p)\n    let n = pin(r@uniq, q)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // rr1i
    [InlineData("func keep<T>(x: Option<T>, y: T) -> T => $abort(\"no\")\nfunc set<U>(x: uniq/U, v: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    return set(keep(.Some(p), p)@uniq, q)\n", "UnprovenOriginRelation_Kd@q)")]
    // A Closure that captures the result (C2): r's call region is fixed by its `let`, so it is no call region still forming
    // (FormingCallRegion) and the Closure reads it as its value, in turn included: keep's region is its one
    // bound at the body's end (SPEC 15.3.6, 15.6.5), so both of r's operands ask `p outlives q` at one place, one relation and one record (SPEC 23.1.2; PLAN G3240).
    // cap7
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap8
    [InlineData("func keepk(x: Option<ref{origin c}/ref{origin k}/i32>, y: ref{c}/ref{k}/i32) -> ref{k}/i32 => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keepk(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")] // SPEC 15.3.6: the regions of a and b both read as p, so one relation, `p outlives q` (blind .96, 1225ef)
    // cap9
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")] // SPEC 15.3.6: the regions of a and b both read as p, so one relation, `p outlives q` (blind .95, 1225ef)
    // cap10
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (out: uniq/(ref/i32)) -> ()\n        out@follow = r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap7d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap15e
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let o: Option<ref/(ref/i32)> = .Some(a@ref)\n    let r = keep(o, b@ref)\n    let g = func [r] () -> ref{b}/i32\n        return r\n    return g()@follow\n", "")] // cap15e, R7-O2 A1: valid (r's candidate (o's inner and b), each read in turn to p; O-466 (b))
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let n: i32 = 1\n    a = n@ref\n    var b = p\n    let o: Option<ref/(ref/i32)> = .Some(a@ref)\n    let r = keep(o, b@ref)\n    let g = func [r] () -> ref{b}/i32\n        return r\n    return g()@follow\n", "UnprovenOriginRelation_Kd@r")] // cap15e's invalid twin: a's candidate (p and n@ref) read in turn, n@ref does not outlive p
    // cap12
    [InlineData("func keep0(x: Option<ref{origin c}/ref{origin k}/i32>) -> ref{k}/i32 => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap12v, cap12's valid twin (G1544): k's candidate is a's region, read in turn to p, so the Closure's result holds (SPEC 15.3.6,
    // 15.6.5); the waiting part's fit is a bound recorded on k's region, which the `let` fixes, so it is no call region still forming.
    [InlineData("func keep0(x: Option<ref{origin c}/ref{origin k}/i32>) -> ref{k}/i32 => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] () -> ref{p}/i32 => r\n    return 0\n", "")]
    // g239-jo4n (G1544; jo4z's form under a let): hb's per-call input b is named only by the waiting .None and by a Never argument, so
    // it has no bound and no candidate (SPEC 15.3.6), and the Closure, checked on the assumed path (14.10.3), reads k's region as a fixed
    // Origin with no premise: Unknown at k (15.6.5).
    [InlineData("func hb(x: Option<ref{b}/i32>, b: ref/i32) -> ref{b}/i32 => $abort(\"no\")\nfunc use() -> i32\n    let k = hb(.None, $abort(\"x\"))\n    let g = func () -> ref{static}/i32 => k\n    return 0\n", "UnprovenOriginRelation_Kd@k")]
    // c5-pair-i (G1544 2a; the Middle's C5 twin): in the ref case the waiting fit gives q the bound b, which outlives static; in the
    // owner case `{q}` binds a borrow-only slot, so q has no bound and no candidate, a local region of k's body (SPEC 15.3.6), and
    // `t outlives static` is not proven. A definition is valid only when every case is (8.15.2). The waiting fit at the local region q is
    // a row (FitsValueAt's RegionalAt, PLAN G1526 P2a), whose bound the region graph records with its Condition (t4d-j3 R1); the `let`
    // fixes q, so it is no call region still forming (FormingCallRegion) and the failing chain is its own record, as c5-pair-ws's (FCR's
    // F1 returns G1526-26's Q13 record move to the located limit).
    [InlineData("// c5-pair-i\nfunc mk<s2/U>(x: Option<s2{origin q}/U>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T) -> i32\n    s is owner or ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // g1629-i1 to -i3 (PLAN G1629's gate removal; c5-pair-i's label, SPEC 8.15.2, 15.3.6, 15.6.5): a second pair binder before s
    // (x's Condition is k's binders' one numbering, InBody), a proof from the ref case's slot edge alone (o outlives r by w), and
    // two waiting parts (no every-case evidence). Where s is owner, q has no bound and no candidate, so `t outlives static` is not proven.
    [InlineData("// g1629-i1\nfunc mk<s2/U>(x: Option<s2{origin q}/U>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<u/V, s/T>(v: u/V, x: s{origin b}/T) -> i32\n    u is owner or ref\n    s is owner or ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    [InlineData("// g1629-i2\nfunc mk<s2/U>(x: Option<s2{origin q}/U>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(w: ref{origin r}/Option<s/T>, x: s/T) -> i32\n    s is owner or ref\n    r outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    [InlineData("// g1629-i3\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: Option<ref{q}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T) -> i32\n    s is owner or ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move), .None)\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // c5-pair-vs (G1544 2a r3; dev at 27ce27522e or later: UnprovenOriginRelation_Kd at `t`): x's fit at q, proven in the ref case
    // alone, is a row whose bound b the region graph records under {s} (P2a; t4d-j3 R1), and b outlives `static` by k's clause there;
    // y's records `static` in every case (SPEC 15.3.6, 8.15.2).
    [InlineData("// c5-pair-vs\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: Option<ref{q}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T) -> i32\n    s is owner or ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move), .Some(st()))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "")]
    // c5-pair-v (G1544-20; dev at d3d7f1c08: UnprovenOriginRelation_Kd at `t`): c5-pair-i's ref case alone. Every admitted case of
    // s is a borrow, so x's fit has Condition 0 and records b on q, which outlives `static` by k's clause (SPEC 15.3.6, 8.15.2).
    [InlineData("// c5-pair-v\nfunc mk<s2/U>(x: Option<s2{origin q}/U>) -> ref{q}/i32\n    s2 is ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T) -> i32\n    s is ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "")]
    // c5-pair-ws (vs without the clause): x's unproven fit is a row, so b bounds q beside `static` and does not outlive it in the ref
    // case; the `let` fixes q, so it is no call region still forming and the failing chain is its own record (FCR's F1).
    [InlineData("// c5-pair-ws\nfunc st() -> ref{static}/i32 => $abort(\"no\")\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: Option<ref{q}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T) -> i32\n    s is owner or ref\n    let t = mk<s/T>(.Some(x@move), .Some(st()))\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // With y a `static` parameter: c5-pair-vw's clause proves x's ref-case fit; c5-pair-w and c5-pair-wr (`s is ref` alone) leave it a
    // row, so b bounds q beside `static`: the failing chain's own record, as c5-pair-ws's.
    // c5-pair-vw
    [InlineData("// c5-pair-vw\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: ref{q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T, p: ref{static}/i32) -> i32\n    s is owner or ref\n    b outlives static\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "")]
    // c5-pair-w
    [InlineData("// c5-pair-w\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: ref{q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T, p: ref{static}/i32) -> i32\n    s is owner or ref\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // c5-pair-wr; with the owned atom (PLAN G2134; o757 ruling 9.2, an added genuine record on a rejected program) t also carries s/T's
    // omitted Origin, which nothing proves to outlive static: its own record at t.
    [InlineData("// c5-pair-wr\nfunc mk<s2/U>(x: Option<s2{origin q}/U>, y: ref{q}/i32) -> ref{q}/i32\n    s2 is ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s{origin b}/T, p: ref{static}/i32) -> i32\n    s is ref\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref{static}/i32 => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t|UnprovenOriginRelation_Kd@t")]
    // Two overloads (10.1 Unknown applicability, 10.4): the selected candidate shows at `let z: i32 = r`.
    // tr1i
    [InlineData("alias One\nalias Two\nstruct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\ninternal group One\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32) -> i32 => 0\ninternal group Two\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32) -> i32\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n", "UnprovenOriginRelation_Kd@p)")]
    // tr4i
    [InlineData("alias One\nalias Two\nstruct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\ninternal group One\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32, n: i32 = 0) -> i32 => 0\ninternal group Two\n    internal func g(x: Option<T{origin q}>, y: ref{q}/i32, m: bool = false) -> bool => true\nfunc k(p: ref/i32) -> i32\n    p outlives static\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n", "AmbiguousBinding_Kd@g(.None, p)")]
    // A call's result Type's declared relation over the call's region (revision 3): the result row at the call, which every derived place (a later call, a pattern, a field, a returned value, a default) rests on.
    // c3e1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mk(.None, v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // c3e2
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let t = mk(.None, a)\n    return 0\n", "UnprovenOriginRelation_Kd@a)")]
    // c3e3
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk(.None, p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // c3e4
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk(.None, keep(.None, p))\n    return 0\n", "UnprovenOriginRelation_Kd@keep(.None, p))")]
    // c3b3: the result's clause bounds the call's solve (SPEC 15.3.6, 15.6.4 step 3; PLAN G990's D2, DECISIONS R7-M318), so the call is
    // well formed and the argument `p`, which must outlive `static`, has the record: T's clause fixes q at `static` (SPEC 15.3.6,
    // O-835 (A)), so q does not open.
    // c3b3
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk3(x: Option<ref{origin q}/i32>) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk3(.Some(p))\n    return 0\n", "UnprovenOriginRelation_Kd@p))")]
    // c3t1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mkt<U>(x: Option<ref{origin q}/U>, y: ref{q}/U) -> T{q} => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mkt(.None, v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // c3p1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mkp(x: Option<ref{origin q}/i32>, y: ref{q}/i32, t: T{static}) -> T{q} => t@move\nfunc k(t0: T{static}) -> i32\n    let v: i32 = 5\n    let t = mkp(.None, v@ref, t0@move)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref, t0@move)")]
    // c3u1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc use1(t: T{origin s}) -> i32 => 0\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mk(.None, v@ref)\n    return use1(t@move)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // d4e1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gr(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}> => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    return match gr(.None, v@ref)\n        .Some(_) => 0\n        .None => 1\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // d4e3
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gr(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> Option<T{q}> => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n", "UnprovenOriginRelation_Kd@p)")]
    // ff2b
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nstruct S2 {origin b}\n    b outlives static\n    public let t: Option<T{b}>\n    public init(t: Option<T{b}>) => self.t = t@move\nfunc mks(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> S2{q} => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let s = mks(.None, v@ref)\n    let o = s.t@ref\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // ff1b: S2's Field condition `b outlives static` is S2's formation (SPEC 15.3.2, 15.3.3; O-757 (A)), so the declaration's records leave
    // for its use: the call's result `S2{q}`, q at the local v, is unsatisfied at its argument, as ff2b's (o757 ruling 9.1, group A, counted).
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nstruct S2 {origin b}\n    public let t: Option<T{b}>\n    public init(t: Option<T{b}>) => self.t = t@move\nfunc mks(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> S2{q} => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let s = mks(.None, v@ref)\n    let o = s.t@ref\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // cc1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let r = v@ref\n    let f = func [r] () -> i32\n        let t = mk(.None, r)\n        return 0\n    return f()\n", "UnprovenOriginRelation_Kd@r)")]
    // da1
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\nfunc gd(y: ref{origin q}/i32, x: Option<T{q}> = .None) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return gd(v@ref)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // The Middle's W-249 A5 oracle row (`g216a-oracle` s11w_bare_someshort), valid: the waited `c` takes the meet of the two inputs,
    // the local `short`'s region, and nothing escapes it (SPEC 15.3.6; the owner's O-362 (a)); J2 accepts it (dev before J2:
    // UnsatisfiedOriginRelation_Kd twice). PLAN G962 moved cl2 (an anonymous callee) to ResultPremiseTest's
    // ANestedResultIsJudgedWhereItIsWritten: its rule is the written result's formation, not the call's.
    // s11w_bare_someshort
    [InlineData("func sw<T>(x: Option<uniq{origin c}/T>, y: uniq{c}/T) => ()\nfunc bad(p: uniq/i32, c: bool, d: bool) -> i32\n    var short = 2\n    sw(.Some(short@uniq), p)\n    return 0\n", "")]
    // The same reading where a bound fails: one Closure level deeper than cap7 (q4), cap7's `var` twin (cap7var), each with cap7's one
    // record, and the cycles' invalid twins (s1i-s3i), each record naming the value's failing operand.
    // q4
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        let s = r\n        let h = func [s] (q: ref/i32) -> ref{q}/i32\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s")]
    // q4 with `var s`, `var r` or both (R7-O2 A1): h carries S, whose candidate R it carries in turn, read where a reader asks
    // (CarriedRegion's walk). With `let r` (q4vs) as with `var r` (q4vr, q4vv) R's value names keep's region, which is read as its one bound
    // at the body's end, so each has q4's one record (SPEC 15.3.6, 15.6.5; PLAN G3240).
    // q4vs
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        var s = r\n        let h = func [s] (q: ref/i32) -> ref{q}/i32\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s")]
    // q4vr
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        let s = r\n        let h = func [s] (q: ref/i32) -> ref{q}/i32\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s")]
    // q4vv
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        var s = r\n        let h = func [s] (q: ref/i32) -> ref{q}/i32\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s")]
    // cap7var
    [InlineData("func keep<T>(x: Option<ref{origin c}/T>, y: ref{c}/T) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref{q}/i32\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // s1i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let c = q\n    let g = func [a, c] () -> i32\n        var b = a\n        b = c\n        let h = func [b] () -> ref{a}/i32 => b\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@b")]
    // s2i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var r = p\n    let g = func [r] () -> i32\n        var b = r\n        let h = func [b] () -> ref{q}/i32 => b\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@b")]
    // s3i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var x = p\n    var w = x\n    x = w\n    let h = func [x] () -> ref{q}/i32 => x\n    return 0\n", "UnprovenOriginRelation_Kd@x")]
    // jc1's invalid twins (PLAN G1379; the Front's C-567 C1): a fixed `static` (jc1s), the input at an invariant position (jc1i), a written
    // clause on the input that the Case's payload breaks (jc1w, h's `c` the enclosing fixed `c`, SPEC 15.3.4), and an input named only
    // inside a Function Type (jc1f: opened since PLAN G942, where the Closure's fixed input still needs `b outlives c`): jc1s and jc1f
    // one record each. jc1i and jc1w each still record SPEC's one failure (jc1i: `b outlives p`, as `b` takes its equality partner p,
    // SPEC 15.3.6; jc1w: `e outlives c` at the Case). Their further records are relations SPEC does not give (PLAN G1422), counted under
    // DECISIONS Q13:
    // - jc1i: none since PLAN G441 on G2334's reading (DECISIONS R7-M392, R7-M395); before, one more, `r outlives p` named through the
    //   call's region that its call fixes (PLAN G1921: `r outlives (p and b)` and `r outlives p` before that);
    // - jc1w: none since PLAN G1921 (`e outlives (b and c)` at the waited element before: PLAN G1379, B's ruling 11).
    // jc1s
    [InlineData("func h(x: Option<ref{static}/i32>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    return h(.Some(c), b)\n", "UnprovenOriginRelation_Kd@c), b)")]
    // jc1i
    [InlineData("func h(x: Option<uniq{origin u}/ref{b}/i32>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: uniq{origin r}/ref{origin p}/i32) -> i32\n    return h(.Some(c@move), b)\n", "UnprovenOriginRelation_Kd@c@move), b)")]
    // jc1w
    [InlineData("func k(b: ref/i32, c: ref/i32, e: ref/i32) -> i32\n    b outlives c\n    func h(x: Option<ref{bb}/i32>, bb: ref/i32) -> i32\n        bb outlives c\n        return 0\n    return h(.Some(e), b)\n", "UnprovenOriginRelation_Kd@.Some(e), b)")]
    // jc1f
    [InlineData("func h(x: Option<(ref{b}/i32) -> i32>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    let cl = func [] (x: ref{c}/i32) -> i32 => 0\n    return h(.Some(cl@move), b)\n", "UnprovenOriginContract_Kd@cl@move), b)")]
    // PLAN G2043 (class 1): a Closure over the result reads the region's recorded bounds, the completed argument's own borrow among them
    // (SPEC 15.3.6, 15.6.1; DECISIONS R7-M327).
    // ref-clo-i (accepted before)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eP(x: Option<ref{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    let r = eP(.Some(h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // second-clo-i (accepted before)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eS(y: ref{origin c}/i32, x: Option<ref{c}/D>) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    let r = eS(k, .Some(h))\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // uniq-clo-i (accepted before)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eU(x: Option<uniq{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: uniq/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    let r = eU(.Some(h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // twod-clo-i (accepted before)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nenum Two<T, W>\n    Both(T, W)\n    Neither\nfunc e2d(x: Two<ref{origin c}/D, ref{c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    let r = e2d(.Both(h, h), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // nest-clo-i (accepted before)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eN(x: Option<Option<ref{origin c}/D>>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    let r = eN(.Some(.Some(h)), k)\n    let g = func [r] () -> ref{k}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // xtw-3-i (accepted before: g outlives k is missing)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc tw(x: Option<ref{origin c}/D>, z: Option<ref{origin d}/D>, y: ref{c}/i32, w: ref{d}/i32) -> ref{d}/i32\n    c outlives d\n    return w\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref{k}/i32\n    h.s outlives k\n    g.s outlives k\n    h outlives k\n    let r = tw(.Some(h), .Some(g), k, k)\n    let g9 = func [r] () -> ref{k}/i32 => r\n    return g9()\n", "UnprovenOriginRelation_Kd@r")]
    // xtwo-2-i (accepted before: h outlives k is missing)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eP(x: Option<ref{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref{k}/i32\n    h.s outlives k\n    g.s outlives k\n    g outlives k\n    let r = eP(.Some(h), eP(.Some(g), k))\n    let g9 = func [r] () -> ref{k}/i32 => r\n    return g9()\n", "UnprovenOriginRelation_Kd@r")]
    // ref-ret-i (the first run's solution judged against the last one's gave a third record before: -1)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc eP(x: Option<ref{origin c}/D>, y: ref{c}/i32) -> ref{c}/i32 => y\nfunc f(h: ref/D, k: ref/i32) -> ref{k}/i32\n    h.s outlives k\n    return eP(.Some(h), k)\n", "UnprovenOriginRelation_Kd@eP(.Some(h), k)")]
    // A region with a value by case is fixed after the call's last relation, so a clause bounds it as any other (SPEC 15.3.6, 8.15.2;
    // PLAN G2043; DECISIONS R7-M327).
    // ltwo-refd-lim-clo-i (h outlives p is missing: the clause gives c the payload's own borrow, and its inner slot's region, one record each)
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc cv<s2/U>(x: Option<ref{origin v}/D>, y: s2{origin c}/U, y2: s2{origin d}/U, w: ref{c}/i32, e: ref{d}/i32) -> ref{c}/i32\n    s2 is owner or ref\n    v outlives c\n    v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/D, z: s{origin m}/i32, z2: s{origin m2}/i32, p: ref/i32, e: ref/i32) -> ref{p}/i32\n    s is owner or ref\n    m outlives p\n    m2 outlives p\n    e outlives p\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    let g = func [r] () -> ref{p}/i32 => r\n    return g()\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // f4-ncase-i (m bounds t only where s is a borrow, so n need not outlive t in the other case)
    [InlineData("func g7<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U, w: ref{q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let t = g7<s/i32>(.Some(p), z@move, d)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // The invalid twins of PLAN G441's rows: the region keeps every bound, and the record stands at the use that fails.
    // op-prem-i (q outlives e is missing)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32, z: ref{origin e}/ref{s}/i32) -> Option<ref{e}/ref{s}/i32>\n    return f(a, .Some(b))\n", "UnprovenOriginRelation_Kd@f(a, .Some(b))")]
    // op-let-i (the same, at the region's use)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32, z: ref{origin e}/ref{s}/i32) -> Option<ref{e}/ref{s}/i32>\n    let r = f(a, .Some(b))\n    return r\n", "UnprovenOriginRelation_Kd@r")]
    // op-clause-i (b1 outlives q is missing)
    [InlineData("func h(t: ref{origin m}/i32, x: Option<ref{origin k}/i32>) -> Option<ref{k}/i32>\n    m outlives k\n    return x\nfunc use(a: ref{origin a1}/i32, b: ref{origin b1}/i32, z: ref{origin q}/i32) -> Option<ref{q}/i32>\n    a1 outlives q\n    return h(a, .Some(b))\n", "UnprovenOriginRelation_Kd@h(a, .Some(b))")]
    // op-clause2-i (a1 outlives q is missing: the clause's bound stays)
    [InlineData("func h(t: ref{origin m}/i32, x: Option<ref{origin k}/i32>) -> Option<ref{k}/i32>\n    m outlives k\n    return x\nfunc use(a: ref{origin a1}/i32, b: ref{origin q}/i32) -> Option<ref{q}/i32>\n    return h(a, .Some(b))\n", "UnprovenOriginRelation_Kd@h(a, .Some(b))")]
    // op-value-i (q outlives e is missing)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{s}/i32, z: ref{origin e}/ref{s}/i32) -> Option<ref{e}/ref{s}/i32>\n    let v = f<ref{s}/i32>\n    return v(a, .Some(b))\n", "UnprovenOriginRelation_Kd@v(a, .Some(b))")]
    // op-pair-i (o outlives q is missing, in the ref case)
    [InlineData("func g<T>(t: ref/T, x: Option<ref{origin k}/T>, y: Option<ref{k}/i32>) -> Option<ref{k}/i32> => y\nfunc use<t/T>(a: ref/t{origin o}/T, c: ref{origin q}/i32) -> Option<ref{q}/i32>\n    t is owner or ref\n    T is Owned\n    return g(a, .None, .Some(c))\n", "UnprovenOriginRelation_Kd@g(a, .None, .Some(c)")]
    // op-slot-i (s2 outlives e is missing, through T's region)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc use(a: ref/ref{origin s}/i32, b: ref{origin q}/ref{origin s2}/i32, z: ref{origin g}/ref{origin e}/i32) -> Option<ref{g}/ref{e}/i32>\n    s outlives e\n    q outlives g\n    return f(a, .Some(b))\n", "UnprovenOriginRelation_Kd@f(a, .Some(b))")]
    // op-loan-i (v is written while r, its Borrow through k, lives)
    [InlineData("func f<T>(t: ref/T, x: Option<ref{origin k}/T>) -> Option<ref{k}/T> => x\nfunc keep<T>(x: Option<T>) -> i32 => 0\nfunc use(a: ref/ref{origin s}/i32) -> i32\n    var v = a@follow\n    let w = v\n    let r = f(a, .Some(v@ref))\n    v = w\n    return keep(r)\n", "ComparisonLoanConflict_Kd@v = w")]
    // op-evid-i (k written by an invariant position is fixed there, so it does not open)
    [InlineData("func f<T>(t: ref/T, w: uniq/Option<ref{origin k}/T>, x: Option<ref{k}/T>) -> i32 => 0\nfunc use(a: ref/ref{origin s}/i32, w: uniq/Option<ref{origin q}/ref{s}/i32>, b: ref{origin e}/ref{s}/i32) -> i32\n    return f(a, w, .Some(b))\n", "UnprovenOriginRelation_Kd@b))")]
    // The invalid twins of PLAN G2758's rows. A result completed from a pair's outer Origin `o` is x's Origin at the call, which does not
    // outlive `static` (SPEC 15.4.3 rule 2, 15.6.5).
    // res-ref-short-i
    [InlineData("func f<q/R>(n: q/R) -> ref/i32\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32) -> ref{static}/i32\n    let r: ref{static}/i32 = f(x)\n    return r\n", "UnprovenOriginRelation_Kd@f(x)")]
    // An unconstrained pair binder applied to another target (SPEC 8.1.1), at each declaration.
    // bref1-qs-mk
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: V, code: i32) -> (q/V, s/T)\n    s is owner\n    return $abort(\"no\")\nfunc call<U>(x: ref/i32, w: U) -> ()\n    U is Owned\n    let v: (ref/U, i32) = h(1, x, make(), w@move, 0)\n", "UnprovenConstraint_Kd@q/V, s/T)")]
    // bref2-qs-mk (two overloads)
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: V, code: i32) -> (q/V, s/T)\n    s is owner\n    return $abort(\"no\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: V, name: string) -> (q/V, s/T)\n    s is owner\n    return $abort(\"no\")\nfunc call<U>(x: ref/i32, w: U) -> ()\n    U is Owned\n    let v: (ref/U, i32) = h(1, x, make(), w@move, 0)\n", "UnprovenConstraint_Kd@q/V, s/T)|UnprovenConstraint_Kd@q/V, s/T)")]
    public void AWaitedVariablesReadersKeepTheirRecords(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        var shown = check.Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error).Select(x => x.Code + "@" + At(source, x.Span)).Order(StringComparer.Ordinal);
        Assert.Equal(records, string.Join("|", shown));
    }

    // SPEC 15.3.6, 15.6.5, 15.6.4 step 3 (rs-7 c1b-3 ruling C; amends rs-6g ruling B2 for the own body): a call's region fixed at its call
    // with no bound in a case (p1's q where u is owner) is, in its own body, the local region 15.3.6 makes it: a bound of jw's q that counts
    // as reached, so jw's q is `(p1's q and m)` where s is ref, and as a meet operand p1's q offers no choice (SPEC's earlierLet), as a `let`
    // region with no candidate does. Before, jw's q read m alone there, and `n outlives m` was Unknown (w-chain2-i; j0 over two waiting
    // inputs, w-chain0-i; through a pair layer, w2-chain-i; the call nested in the argument, wc-direct-i). A case where p1's q has a value
    // keeps its record (w-chain-i: where s is owner and u is ref, t is o), and a nested body reads p1's q as a fixed Origin with no premise
    // (15.6.5's Closure sentence; earlierLetInClosure): wc-clo-i, and rv-clo-let-v, where t on the left needs `p1's q outlives n` in the
    // Closure (accepted before: jw's q read m alone there, which `m outlives n` proved).
    [Theory]
    [InlineData("w-chain2-i", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("w-chain0-i", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc j0(x: Option<ref{origin q}/i32>, y: Option<ref{q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<u/V>(p: ref/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    u is owner or ref\n    n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = j0(.Some(p), .Some(a))\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("w2-chain-i", "func pw<s1/U1>(a: Option<s1{origin q}/U1>) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    n outlives o\n    let a = pw<u/i32>(.Some(y@move))\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("wc-direct-i", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    n outlives o\n    let t = jw<s/i32>(.Some(p1<u/i32>(y@move)), z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("w-chain-i", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    n outlives m\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("wc-clo-i", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let d = func [t] (v: ref{n}/i32) -> i32\n        let w: ref{t}/i32 = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let w: ref{t}/i32 = v")]
    [InlineData("rv-clo-let-v", "func p1<s1/U1>(a: s1{origin q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref{origin q}/i32>, b: s2{q}/U2) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(z: s{origin m}/i32, y: u{origin o}/i32, n: ref/i32) -> i32\n    s is ref\n    u is owner or ref\n    m outlives n\n    o outlives n\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    public void AnOpenedRegionWithNoValueInACaseOffersNoChoiceInItsOwnBody(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 8.15.2, 15.3.6, 15.6.5 (PLAN G1957 C2): a call variable whose only upper bound stands in some cases (z's `m` at `s2/U`, present where s is
    // ref) is the call's region, fixed at its call with that bound recorded under its case, and is read in each case: where s is owner
    // t's region has no upper bound, and in the Closure that carries it it is a fixed Origin with no premise, so `n outlives t` is Unknown
    // (decl-i, its `var` twin ob-i, and decl-o-i where no case has the slot). Before, every case had the bound. Valid
    // twins: the fit in t's own body (decl-own-v), a binder with the slot in every case (decl-ref-v), `static` (decl-static-v), and a
    // Constraint read at the result (idown-v).
    [Theory]
    [InlineData("decl-i", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref{n}/i32) -> i32\n        let u: ref{t}/i32 = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let u: ref{t}/i32 = v")]
    [InlineData("ob-i", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    var t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref{n}/i32) -> i32\n        let u: ref{t}/i32 = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let u: ref{t}/i32 = v")]
    [InlineData("decl-o-i", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner\n    n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref{n}/i32) -> i32\n        let u: ref{t}/i32 = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let u: ref{t}/i32 = v")]
    [InlineData("decl-own-v", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let t = g5c<s/i32>(z@move)\n    let u: ref{t}/i32 = n\n    return 0\n", "")]
    [InlineData("decl-ref-v", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32, n: ref/i32) -> i32\n    s is ref\n    n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref{n}/i32) -> i32\n        let u: ref{t}/i32 = v\n        return 0\n    return 0\n", "")]
    [InlineData("decl-static-v", "func g5c<s2/U>(y: s2{origin q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s{origin m}/i32) -> i32\n    s is owner or ref\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref{static}/i32) -> i32\n        let u: ref{t}/i32 = v\n        return 0\n    return 0\n", "")]
    [InlineData("idown-v", "func idp<s2/U>(a: s2{origin q}/U) -> s2{q}/U\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(z: s{static}/i32) -> i32\n    s is owner or ref\n    let t = idp<s/i32>(z@move)\n    return own(t@move)\n", "")]
    // A Case construction is a call (SPEC 15.6.4, 10.8.1; PLAN G2808 piece 3, G943): its one solve opens as every call's (SolveCallOrigins),
    // its judgment records the openings and fixes its regions, so each case reads its own bounds, not one fold for every case (c1b-3's
    // F3 exemption). Where both binders are owner, t.r has no bound, so `need(m)` (Owned) is unproven (E-ab-*-O-i); where s is owner, t.r
    // is p alone, which `c outlives a` (E-pa-m-a-let-C-i, in the Closure) and `n outlives m` (g-case-i; g-caseq-i through `rd`) do not reach.
    // Valid twins: the every-case bound proven (g-case-v, g-caseq-v, E-pab-mm-p-let-C-v) or the region read in its own body
    // (E-ab-ox-b-let-L-v, -F-v); E-ab-ox-a-let-F-i keeps its record: a region its call fixed is read as its value (SPEC 15.6.5).
    [InlineData("E-ab-ox-b-let-O-i", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner\n    t is owner or ref\n    b outlives static\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref{t.r}/i32> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-ox-b-var-O-i", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner\n    t is owner or ref\n    b outlives static\n    var t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref{t.r}/i32> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-xo-a-let-O-i", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner\n    a outlives static\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref{t.r}/i32> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-xo-a-var-O-i", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner\n    a outlives static\n    var t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref{t.r}/i32> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-pa-m-a-let-C-i", "enum Both<s2/U> {origin r}\n    s2 is owner or uniq\n    Pair(ref{r}/i32, s2{r}/U)\n    Nil\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or uniq\n    c outlives a\n    let t = Both<s/i32>.Pair(wp, wa@move)\n    let h = func [t@move] (z: ref{c}/i32) -> ref{t.r}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd: let h = func [t@move] (z: ref{c}/i32) -> ref{t.r}/i32 => z")]
    [InlineData("g-case-i", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let t = Both<s/i32>.Pair(z@move, p)\n    let h: (ref{t.c}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-caseq-i", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc rd<s3/W>(b: ref/Both<s3/W>{origin v}) -> ref{v}/i32\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let b = Both<s/i32>.Pair(z@move, p)\n    let t = rd<s/i32>(b@ref)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-case-v", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let t = Both<s/i32>.Pair(z@move, p)\n    let h: (ref{t.c}/i32) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("g-caseq-v", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc rd<s3/W>(b: ref/Both<s3/W>{origin v}) -> ref{v}/i32\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let b = Both<s/i32>.Pair(z@move, p)\n    let t = rd<s/i32>(b@ref)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("E-ab-ox-b-let-L-v", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner\n    t is owner or ref\n    b outlives c\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref{t.r}/i32> = .None\n    let e: Option<ref{c}/i32> = m\n    return 0\n", "")]
    [InlineData("E-ab-ox-b-let-F-v", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner\n    t is owner or ref\n    c outlives b\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let e: Option<ref{t.r}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("E-ab-ox-a-let-F-i", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2{r}/U, t2{r}/V)\n    Nil\nfunc f<s/T, t/W>(wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner\n    t is owner or ref\n    c outlives a\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let e: Option<ref{t.r}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t.r}/i32> = .Some(x)")]
    [InlineData("E-pab-mm-p-let-C-v", "enum Both<s2/U, t2/V> {origin r}\n    s2 is owner or uniq\n    t2 is owner or uniq\n    Pair(ref{r}/i32, s2{r}/U, t2{r}/V)\n    Nil\nfunc f<s/T, t/W>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or uniq\n    t is owner or uniq\n    c outlives p\n    let t = Both<s/i32, t/i32>.Pair(wp, wa@move, wb@move)\n    let h = func [t@move] (z: ref{c}/i32) -> ref{t.r}/i32 => z\n    return 0\n", "")]
    // The Case's waited Origin opens as a call's, its first solve writing `(E and region)` (BU-223 D1; review C1, C3): a waiting `.Some(r)`
    // payload beside p bounds q by both, so the construction holds (wait-o-v) and the record stands at the reader that needs more
    // (wait-o-rd-i; -v with `b outlives a`); the Case nested as a payload of a generic Case keeps its own opening (nest-case-i, -v).
    [InlineData("wait-o-v", "enum E5 {origin q}\n    Two(Option<ref{q}/i32>, ref{q}/i32)\n    Nil\nfunc k(p: ref{origin a}/i32, r: ref{origin b}/i32) -> i32\n    let e = E5.Two(.Some(r), p)\n    return 0\n", "")]
    [InlineData("wait-o-rd-i", "enum E5 {origin q}\n    Two(Option<ref{q}/i32>, ref{q}/i32)\n    Nil\nfunc get(e: ref/E5{origin v}) -> ref{v}/i32 => $abort(\"no\")\nfunc k(p: ref{origin a}/i32, r: ref{origin b}/i32) -> i32\n    let e = E5.Two(.Some(r), p)\n    let w: ref{a}/i32 = get(e@ref)\n    return 0\n", "UnprovenOriginRelation_Kd: let w: ref{a}/i32 = get(e@ref)")]
    [InlineData("wait-o-rd-v", "enum E5 {origin q}\n    Two(Option<ref{q}/i32>, ref{q}/i32)\n    Nil\nfunc get(e: ref/E5{origin v}) -> ref{v}/i32 => $abort(\"no\")\nfunc k(p: ref{origin a}/i32, r: ref{origin b}/i32) -> i32\n    b outlives a\n    let e = E5.Two(.Some(r), p)\n    let w: ref{a}/i32 = get(e@ref)\n    return 0\n", "")]
    [InlineData("nest-case-i", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nenum Wrap<T>\n    W(T)\n    Nada\nfunc rdw<s3/W>(w: ref/Wrap<Both<s3/W>{origin v}>) -> ref{v}/i32\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives m\n    let w = Wrap.W(Both<s/i32>.Pair(z@move, p))\n    let t = rdw<s/i32>(w@ref)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("nest-case-v", "enum Both<s2/U> {origin c}\n    s2 is owner or ref\n    Pair(s2{c}/i32, ref{c}/i32)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nenum Wrap<T>\n    W(T)\n    Nada\nfunc rdw<s3/W>(w: ref/Wrap<Both<s3/W>{origin v}>) -> ref{v}/i32\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let w = Wrap.W(Both<s/i32>.Pair(z@move, p))\n    let t = rdw<s/i32>(w@ref)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")]
    // J2's Type slots' half for a Case (review C2; G943): T, bound by p and named by the waiting `.Some(q)`, opens over its solution, so
    // the construction holds as the same contract as a function call does (wait-t-v; its function twin `twoT<T>` is accepted), and a
    // reader that needs more than the opened T keeps its record there, as the function twin's does (wait-t-i).
    [InlineData("wait-t-v", "enum Duo<T>\n    Two(Option<T>, T)\n    Nil\nfunc k(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    let t = Duo.Two(.Some(q), p)\n    return 0\n", "")]
    [InlineData("wait-t-i", "enum Duo<T>\n    Two(Option<T>, T)\n    Nil\nfunc k(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    let t = Duo.Two(.Some(q), p)\n    let u: Duo<ref{a}/i32> = t@move\n    return 0\n", "UnprovenOriginRelation_Kd: let u: Duo<ref{a}/i32> = t@move")]
    public void AVariableBoundOnlyInSomeCasesIsReadInEach(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 8.15.2, 15.6.5 (the owner's O-1048 (D′); M's ruling 12-21 points 1-3; PLAN G2456 K1, K2): where a `let` declaration's call
    // forms the candidate of one of its own regions (join's q), a bound that is another of its regions (a0, by `a0 outlives q`) takes part
    // only in the Semantics cases where a0's own bounds reach an Origin of the body: where s is owner a0 is at no position and has no bound,
    // so t's region is p alone, and `c outlives p` has no premise (K-pa-x-a-let-F-i; a direct fit, k7-d-pa-x-a-i; two cased slots of one
    // binder, k7-1b-pab-s-a-F-i; a value call of the Function Item, vc-pa-x-a-F-i). An Origin that reaches in every case keeps the clause in
    // every case: a0 also at an input (k7-mix-pa-x-a-F-i) or at the result (rm-k1res-i). Valid twins: each case's bounds outlive `static`
    // (K-pab-xx-pab-let-O-v, k7-1b-pab-s-pab-O-v), `c` outlives what each case has (vc-pa-x-a-F-v, k7-mix-pa-x-az-F-v, rm-k1res-v), and f_clo's
    // form, t read in a Closure on the longer side where s is owner as p (fclo-v; uniq, fclo-u-v; nested in id1's argument, fclo-n-v; a value
    // call, fclo-vc-v; d-clo-v), refused before as `(p and a0)`. The exclusion stays in its own case (d-clo-i, d-ovx-i: where s is ref a0
    // reaches a and takes part) and within its scope, a `let` declaration's call (d-clo-var, a `var`'s: R7-M409).
    // Where a0's own row reaches only regions without a candidate (an earlier `let` of `.None`, own-let; of a call's region with no bound,
    // own-call; a `let` of one, own-chain; an `if` of two `.None`s, own-if; at two inputs, own-two), it takes no part where s is owner; a
    // lower bound that reaches (own-low: `a0 outlives b0`) is off a0's covariant row; the V twins stay accepted. own-low-v: VALID (blind .86, .91,
    // 1225-m-qm, -zo) by 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"): where s is owner a0 has no value and owes nothing.
    // The I twins (own-*-i) are PLAN G2848's rows (accepted on dev and commit 4). dir2: where s is owner x0
    // has no position and no upper bound; read as the solve reads it (its every-borrow variance), it reaches nothing. A side alone
    // (low-side-v): `c outlives x`, where c's own row reaches nothing (a Function Type's own Origin, SPEC 10.8) and x's reaches a only
    // where s is ref, is c's lower side in that case alone and never x's upper bound.
    [Theory]
    [InlineData("K-pa-x-a-let-F-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let t = join<s/i32>(wp, wa@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t}/i32> = .Some(x)")]
    [InlineData("k7-d-pa-x-a-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let t = join<s/i32>(wp, wa@move)\n    let e: ref{t}/i32 = x\n    return 0\n", "UnprovenOriginRelation_Kd: let e: ref{t}/i32 = x")]
    [InlineData("k7-1b-pab-s-a-F-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wb: s2{origin b0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    b0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wb: s{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let t = join<s/i32>(wp, wa@move, wb@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t}/i32> = .Some(x)")]
    [InlineData("vc-pa-x-a-F-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t}/i32> = .Some(x)")]
    [InlineData("k7-mix-pa-x-a-F-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wz: ref{a0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wz: ref{origin z}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let t = join<s/i32>(wp, wa@move, wz)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t}/i32> = .Some(x)")]
    [InlineData("rm-k1res-i", "func j2<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{a0}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    let t = j2<s/i32>(wp, wa@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref{t}/i32> = .Some(x)")]
    [InlineData("K-pab-xx-pab-let-O-v", "func join<s2/U, t2/V>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wb: t2{origin b0}/V) -> ref{origin q}/i32\n    s2 is owner or ref\n    t2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    b0 outlives q\n    return $abort(\"no\")\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wb: t{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    p outlives static\n    a outlives static\n    b outlives static\n    let t = join<s/i32, t/i32>(wp, wa@move, wb@move)\n    let m: Option<ref{t}/i32> = .None\n    need(m)\n    return 0\n", "")]
    [InlineData("k7-1b-pab-s-pab-O-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wb: s2{origin b0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    b0 outlives q\n    return $abort(\"no\")\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wb: s{origin b}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    a outlives static\n    b outlives static\n    let t = join<s/i32>(wp, wa@move, wb@move)\n    let m: Option<ref{t}/i32> = .None\n    need(m)\n    return 0\n", "")]
    [InlineData("vc-pa-x-a-F-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("k7-mix-pa-x-az-F-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wz: ref{a0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wz: ref{origin z}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives z\n    let t = join<s/i32>(wp, wa@move, wz)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("rm-k1res-v", "func j2<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{a0}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives p\n    let t = j2<s/i32>(wp, wa@move)\n    let e: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("fclo-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    let t = join<s/i32>(wp, wa@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("fclo-u-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or uniq\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, r: ref/i32) -> i32\n    s is owner or uniq\n    p outlives r\n    a outlives r\n    let t = join<s/i32>(wp, wa@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("fclo-n-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc id1(x: ref{origin r1}/i32) -> ref{r1}/i32 => x\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    let t = id1(join<s/i32>(wp, wa@move))\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("fclo-vc-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("d-clo-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> ref{p}/i32\n    s is owner or ref\n    a outlives p\n    let t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref{p}/i32 => t\n    return k()\n", "")]
    [InlineData("d-clo-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> ref{p}/i32\n    s is owner or ref\n    let t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref{p}/i32 => t\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{p}/i32 => t")]
    [InlineData("d-ovx-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, h: ref{origin z}/i32) -> ref{z}/i32\n    s is owner or ref\n    p outlives z\n    let t = join<s/i32>(wp, wa@move)\n    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("d-clo-var", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> ref{p}/i32\n    s is owner or ref\n    a outlives p\n    var t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref{p}/i32 => t\n    return k()\n", "")]
    [InlineData("own-let-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e: Option<ref/i32> = .None\n    let t = join<s/i32>(wp, wa@move, e)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("own-call-v", "func nothing() -> Option<ref{origin n}/i32>\n    return .None\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32, b: bool) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e = nothing()\n    let t = join<s/i32>(wp, wa@move, e)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("own-chain-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32, b: bool) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e: Option<ref/i32> = .None\n    let e2 = e\n    let t = join<s/i32>(wp, wa@move, e2)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("own-if-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32, b: bool) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e: Option<ref/i32> = if b => .None else => .None\n    let t = join<s/i32>(wp, wa@move, e)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("own-two-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>, we2: Option<ref{a0}/i32>) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32, b: bool) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e: Option<ref/i32> = .None\n    let t = join<s/i32>(wp, wa@move, e, e)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("own-low-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>, wb: ref{origin b0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, x: ref{origin c}/i32, wb: ref{origin z}/i32) -> i32\n    s is owner or ref\n    c outlives a\n    c outlives p\n    let e: Option<ref/i32> = .None\n    let t = join<s/i32>(wp, wa@move, e, wb)\n    let g: Option<ref{t}/i32> = .Some(x)\n    return 0\n", "")]
    [InlineData("dir2-i", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: ref{origin b0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives b0\n    return $abort(\"no\")\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, wb: ref{origin z}/i32, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives z\n    let t = join<s/i32>(wp, wa@move, wx@move, wb)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")] // dir2-i: split (blind 0.55, C4; K's revision-candidate list, M p-4447): no verdict claimed, the row pins today's record
    [InlineData("dir2-v", "func join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: ref{origin b0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives b0\n    return $abort(\"no\")\n\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, wb: ref{origin z}/i32, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives z\n    z outlives r\n    let t = join<s/i32>(wp, wa@move, wx@move, wb)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("low-side-v", "enum En<s2/U> {origin c, origin x, origin q}\n    s2 is owner or ref\n    c outlives x\n    A(ref{q}/((ref{c}/i32) -> i32), s2{x}/U)\n    B\nfunc k<s/T>(h: ref{origin e}/((ref/i32) -> i32), w: s{origin a}/i32) -> i32\n    s is owner or ref\n    a outlives e\n    let z = En<s/i32>.A(h, w@move)\n    match z\n        .A(_, _) => return 0\n        .B => return 1\n", "")]
    public void ACallsOwnRegionTakesPartInAnotherOnlyInTheCasesItReaches(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 10.8, 15.6.1, 15.3.6, 8.15.2 (PLAN G2456: c1b-3 commit 2's class-1 leak; `artifacts/units/rs-7/c1b3/land/leak-gen1/`): a call variable
    // that a waiting position names (Ph.init(), whose Type slot only the expected parameter Type binds) and that an argument bounds in every case
    // (E, p's e) is solved in each case like any other (SolveCall): the instantiated parameter Type `Ph<ref{z}/Sp<s/U>.(Sr).Item>`
    // publishes `s/U outlives z`, the pair's borrow only where s is ref, so z's value there is `e and s'` and the result's
    // `z outlives e` is Unknown in that case. No fit records an input premise's bound, so J2's region alone lost it (accepted, and natively a
    // read of dead storage). The generated route (a001, the finding; a method, a004; a Type function, a005), its use in an anonymous function
    // (h09) and in a Closure (h10), other binders (h16 owner or uniq, w23 owner or ref or uniq), an Item that is a tuple (h20), the waiting
    // argument wrapped in `.Some` (h23), and E beside a waiting `.Some(p)` (x02). Valid twins: carry states `w8: Option<ref{e}/s/U>`.
    [Theory]
    [InlineData("a001-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), o@move, p)")]
    [InlineData("a001-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("a004-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    struct M\n        public init() => ()\n        public func pick<T>(self: ref/Self, w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n            T is Sr\n            return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return M.init().pick<Sp<s/U>>(Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return M.init().pick<Sp<s/U>>(Ph.init(), o@move, p)")]
    [InlineData("a004-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    struct M\n        public init() => ()\n        public func pick<T>(self: ref/Self, w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n            T is Sr\n            return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return M.init().pick<Sp<s/U>>(Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("a005-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    struct M\n        public func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n            T is Sr\n            return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return M.pick<Sp<s/U>>(Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return M.pick<Sp<s/U>>(Ph.init(), o@move, p)")]
    [InlineData("a005-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    struct M\n        public func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n            T is Sr\n            return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return M.pick<Sp<s/U>>(Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("h09-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        let f = func (q: s/U, r: ref{e}/i32) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, r)\n        return f(o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: let f = func (q: s/U, r: ref{e}/i32) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, r)")]
    [InlineData("h09-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        let f = func (q: s/U, r: ref{e}/i32) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, r)\n        return f(o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("h10-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        let f = func [p] (q: s/U) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, p)\n        return f(o@move)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: let f = func [p] (q: s/U) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, p)")]
    [InlineData("h10-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        let f = func [p] (q: s/U) -> ref{e}/i32 => pick<Sp<s/U>>(Ph.init(), q@move, p)\n        return f(o@move)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("h16-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or uniq\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or uniq\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), o@move, p)")]
    [InlineData("h16-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or uniq\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or uniq\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("h20-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is (s/U, i32)\n        public func low(x: (s/U, i32), w: Option<ref{origin k}/((s/U, i32))>) -> ref{k}/i32 => x.0.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), (o@move, 1), p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), (o@move, 1), p)")]
    [InlineData("h20-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is (s/U, i32)\n        public func low(x: (s/U, i32), w: Option<ref{origin k}/((s/U, i32))>) -> ref{k}/i32 => x.0.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), (o@move, 1), p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("h23-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Option<Ph<ref{origin z}/(T.(Sr).Item)>>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(.Some(Ph.init()), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(.Some(Ph.init()), o@move, p)")]
    [InlineData("h23-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Option<Ph<ref{origin z}/(T.(Sr).Item)>>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(.Some(Ph.init()), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("w23-i", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref or uniq\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref or uniq\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), o@move, p)")]
    [InlineData("w23-v", "group P0h\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref or uniq\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref or uniq\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("x02-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32, q: Option<ref{z}/i32>) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p, .Some(p))\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), o@move, p, .Some(p))")]
    [InlineData("x02-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, v: T.(Sr).Item, p: ref{z}/i32, q: Option<ref{z}/i32>) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), o@move, p, .Some(p))\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    // Kept rows, the same verdict before the fix: a z whose E is another waiting position's premise (x04; its region takes the ref case's
    // bound), and a q that is waited too and given E (k2r: `a0 outlives q` through the clause, where s is ref q is (p and a)).
    [InlineData("x04-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, w2: Ph<ref{z}/ref{origin m}/i32>, v: T.(Sr).Item, p: ref{m}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), Ph.init(), o@move, p)\n    func outer(p: ref{origin e}/i32) -> ref{e}/i32\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return pick<Sp<s/U>>(Ph.init(), Ph.init(), o@move, p)")]
    [InlineData("x04-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32\n    struct Vv {origin a}\n        Self is Lend\n        public let r: ref{a}/i32\n        public init(r: ref{a}/i32) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref{origin x}/Self>) -> ref{x}/i32 => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref{origin k}/Self.Item>) -> ref{k}/i32\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref{origin k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref{origin z}/(T.(Sr).Item)>, w2: Ph<ref{z}/ref{origin m}/i32>, v: T.(Sr).Item, p: ref{m}/i32) -> ref{z}/i32\n        T is Sr\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref{origin e}/i32, w8: Option<ref{e}/(s/U)>) -> ref{e}/i32\n        s is owner or ref\n        U is Lend\n        return pick<Sp<s/U>>(Ph.init(), Ph.init(), o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("k2r-i", "struct Ph<T>\n    public init() => ()\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, w: Ph<ref{origin q}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> ref{p}/i32\n    s is owner or ref\n    return join(wp, wa@move, Ph.init())\n", "UnprovenOriginRelation_Kd: return join(wp, wa@move, Ph.init())")]
    [InlineData("k2r-v", "struct Ph<T>\n    public init() => ()\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, w: Ph<ref{origin q}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> ref{p}/i32\n    s is owner or ref\n    a outlives p\n    return join(wp, wa@move, Ph.init())\n", "")]
    public void AWaitedVariableWithEvidenceTakesItsInputPremisesBoundInItsCases(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 (O-1048 (D′); PLAN G2842; M's rulings 12-21 13:4x): a case-free call is asked in its one case, as a call with Semantics cases
    // in each: a declared relation `v outlives w` between two of the call's own regions, where v's own row reaches nothing (mq()'s source-less
    // cycle, an argument call solved first), leaves w's candidate, so t is m. The V rows read t in a nested body (`m outlives n` holds), the
    // I rows in t's own body (`n outlives m` Unknown); before G2842 every V was refused and every I accepted. Spelled through each call
    // form: direct (n-cyc, and s-out2 over a set's two `outlives`), a generic callee (g-gen), the call in a Closure body (g-clo), a method
    // (g-meth), a Function value (g-fnv) and a body with a pair binder (g-pb). The start rule:
    // v's own row, never its lower bound z0, which reaches o (st-low). Labels: blind (`artifacts/units/m-blind-1221g`, 1221k).
    [Theory]
    [InlineData("n-cyc-arg-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let t = jw(mq(), m)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("s-out2arg-x", "struct P {origin a, origin b}\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\nfunc mp() -> P{a: origin dA, b: origin dB}\n    dA outlives dB\n    dB outlives dA\n    return P.init()\nfunc jw(x: P{a: origin e}, b: ref{origin q}/i32) -> ref{q}/i32\n    e outlives q\n    return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let t = jw(mp(), m)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("n-cyc-own-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let t = jw(mq(), m)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("s-out2own-i", "struct P {origin a, origin b}\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\nfunc mp() -> P{a: origin dA, b: origin dB}\n    dA outlives dB\n    dB outlives dA\n    return P.init()\nfunc jw(x: P{a: origin e}, b: ref{origin q}/i32) -> ref{q}/i32\n    e outlives q\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let t = jw(mp(), m)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-gen-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw<T>(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32, g: T) -> ref{w}/i32\n    v outlives w\n    return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let t = jw<i32>(mq(), m, 0)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("g-gen-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw<T>(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32, g: T) -> ref{w}/i32\n    v outlives w\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let t = jw<i32>(mq(), m, 0)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-clo-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let c = func [m] () -> i32\n        let t = jw(mq(), m)\n        let d = func [t] () -> i32\n            let w: ref{n}/i32 = t\n            return 0\n        return 0\n    return c()\n", "")]
    [InlineData("g-clo-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let c = func [m, n] () -> i32\n        let t = jw(mq(), m)\n        let h: (ref{t}/i32) -> i32 = use1\n        return h(n)\n    return c()\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-meth-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nstruct H\n    public init() => ()\n    public func jw(self: ref/Self, x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n        v outlives w\n        return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let hh = H.init()\n    let t = hh.jw(mq(), m)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("g-meth-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nstruct H\n    public init() => ()\n    public func jw(self: ref/Self, x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n        v outlives w\n        return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let hh = H.init()\n    let t = hh.jw(mq(), m)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-fnv-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    m outlives n\n    let f = jw\n    let t = f(mq(), m)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("g-fnv-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32) -> i32\n    let f = jw\n    let t = f(mq(), m)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-pb-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc k<s/T>(m: ref/i32, n: ref/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    m outlives n\n    let t = jw(mq(), m)\n    let d = func [t] () -> i32\n        let w: ref{n}/i32 = t\n        return 0\n    return 0\n", "")]
    [InlineData("g-pb-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jw(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32) -> ref{w}/i32\n    v outlives w\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(m: ref/i32, n: ref/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    let t = jw(mq(), m)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("st-low-v", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jl(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32, c: ref{origin z0}/i32) -> ref{w}/i32\n    v outlives w\n    v outlives z0\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32, o: ref/i32) -> i32\n    n outlives m\n    let t = jl(mq(), m, o)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("st-low-i", "func mq() -> ref{origin r}/ref{origin q}/i32\n    q outlives r\n    r outlives q\n    return $abort(\"no\")\nfunc jl(x: ref{origin v}/ref{origin u}/i32, b: ref{origin w}/i32, c: ref{origin z0}/i32) -> ref{w}/i32\n    v outlives w\n    v outlives z0\n    return b\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(m: ref/i32, n: ref/i32, o: ref/i32) -> i32\n    let t = jl(mq(), m, o)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    public void ACaseFreeCallsOwnRegionTakesPartInAnotherOnlyWhereItReaches(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 15.6.4 (O-1048 (D′); PLAN G2842; R7-M536): a call's own regions are read at their positions in each case
    // (OriginInference.Positions) in every call form, so one contract gets one verdict: a value call (vc: the direct twins are
    // `artifacts/units/g2842/onewalk/rv/p/dir4-v`, `dir5-v`, `solve-attack/p/n4c-i`, blind `m-blind-1221p`, `1221q`) and a Case construction
    // (en), beside a function over the same inputs (fn). Read as unplaced, x0 leaves a0's candidate, and a0 leaves q's, wherever another
    // lower or upper bound of theirs stands, and the V rows would be refused at `cl`.
    // vc-n4c: where s2 is owner x0 has no position, so it "takes the covariant candidate, else the contravariant candidate" (15.3.6, Positions): that of its
    // lower bound h, k. a0's upper bound x0 gives it k in turn, and t is (p and k), so `cl` needs `k outlives r` too.
    // ref-only: a0 is at a contravariant position where s is ref and at none where s is owner, so it is p there (its covariant candidate) and q is (z and p);
    // read by its other case's row it gave q nothing and p outlives z was asked (PLAN G2973; blind V .88, set 1225-m-xt).
    // later: a0 is h, whose lower bounds lead to g's region, without a candidate, and to q, where t's Type is inferred for what takes the result: "neither the
    // result nor a later use of it gives them a bound" (15.3.6, Equalities of a local declaration or call). So a0 has no candidate and gives q nothing, and q is z. Yet
    // "each relation that names a region still bounds that region's own candidate and must hold" (What is only checked): p0 outlives a0 and a0 outlives q ask
    // `p outlives z` at the call (later-v), which `p outlives r` does not give (later-r-i).
    [Theory]
    [InlineData("vc-dir4-v", "struct Hook {origin input}\n    public let call: (ref{input}/i32) -> i32\n    public init(call: (ref{input}/i32) -> i32) => self.call = call@move\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: Hook{origin h}) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives h\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, g: Hook{origin k}, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives k\n    k outlives r\n    let fv1 = join<s/i32>\n    let t = fv1(wp, wa@move, wx@move, g@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("vc-dir5-v", "struct Marker<T>\n    let count: i32\nstruct Tagged {origin input}\n    let marker: Marker<ref{input}/i32>\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: Tagged{origin h}) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives h\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, g: Tagged{origin k}, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives k\n    k outlives r\n    let fv1 = join<s/i32>\n    let t = fv1(wp, wa@move, wx@move, g@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return 0\n", "")]
    [InlineData("vc-n4c-i", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: Hook{origin h}) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives h\n    return wp\nfunc f(wp: ref{origin p}/i32, wa: i32, wx: i32, g: Hook, r: ref/i32) -> ref{r}/i32\n    p outlives r\n    let fv1 = join<i32>\n    let t = fv1(wp, wa@move, wx@move, g@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return cl()\n", "UnprovenOriginRelation_Kd: let cl = func [t] () -> ref{r}/i32 => t")]
    [InlineData("vc-n4c-v", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: Hook{origin h}) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives h\n    return wp\nfunc f(wp: ref{origin p}/i32, wa: i32, wx: i32, g: Hook{origin k}, r: ref/i32) -> ref{r}/i32\n    p outlives r\n    k outlives r\n    let fv1 = join<i32>\n    let t = fv1(wp, wa@move, wx@move, g@move)\n    let cl = func [t] () -> ref{r}/i32 => t\n    return cl()\n", "")]
    [InlineData("en-mk-v", "struct Marker<T>\n    let count: i32\nenum J<s2/U> {origin p0, origin a0, origin x0, origin hi, origin q}\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives hi\n    M(ref{p0}/i32, s2{a0}/U, s2{x0}/U, Marker<ref{hi}/i32>, Option<ref{q}/i32>)\n    N\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, g: Marker<ref{origin k}/i32>, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives k\n    k outlives r\n    let t = J<s/i32>.M(wp, wa@move, wx@move, g@move, .None)\n    let m: Option<ref{t.q}/i32> = .None\n    let cl = func [m] () -> Option<ref{r}/i32> => m\n    return 0\n", "")]
    [InlineData("fn-mk-v", "struct Marker<T>\n    let count: i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wx: s2{origin x0}/U, wb: Marker<ref{origin hi}/i32>, z: Option<ref{origin q}/i32>) -> Option<ref{q}/i32>\n    s2 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    x0 outlives a0\n    x0 outlives hi\n    return z\nfunc f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wx: s{origin y}/i32, g: Marker<ref{origin k}/i32>, r: ref/i32) -> i32\n    s is owner or ref\n    p outlives r\n    a outlives r\n    y outlives r\n    y outlives k\n    k outlives r\n    let m = join<s/i32>(wp, wa@move, wx@move, g@move, .None)\n    let cl = func [m] () -> Option<ref{r}/i32> => m\n    return 0\n", "")]
    [InlineData("ref-only-v", "struct Co<W>\n    let call: (W) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: Option<Co<s2{origin a0}/U>>, wz: ref{origin q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    a0 outlives q\n    return wp\nfunc f<s/T>(wp: ref{origin p}/i32, wm: Option<s{r}/ref{origin a}/i32>, wa: Option<Co<s{a}/i32>>, wz: ref{origin z}/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    z outlives r\n    p outlives a\n    p outlives r\n    a outlives r\n    var t = join(wp, wa@move, wz)\n    return t\n", "")]
    [InlineData("ref-only-i", "struct Co<W>\n    let call: (W) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: Option<Co<s2{origin a0}/U>>, wz: ref{origin q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    a0 outlives q\n    return wp\nfunc f<s/T>(wp: ref{origin p}/i32, wm: Option<s{r}/ref{origin a}/i32>, wa: Option<Co<s{a}/i32>>, wz: ref{origin z}/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    z outlives r\n    p outlives a\n    var t = join(wp, wa@move, wz)\n    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("later-v", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wf: Option<Hook{a0}>, wz: ref{origin z0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    a0 outlives q\n    z0 outlives q\n    return wp\nfunc f(wp: ref{origin p}/i32, wa: i32, wz: ref{origin z}/i32, r: ref/i32) -> ref{r}/i32\n    z outlives r\n    p outlives z\n    let g: Option<Hook> = .None\n    var t = join(wp, wa@move, g@move, wz)\n    return t\n", "")]
    [InlineData("later-r-i", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wf: Option<Hook{a0}>, wz: ref{origin z0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    a0 outlives q\n    z0 outlives q\n    return wp\nfunc f(wp: ref{origin p}/i32, wa: i32, wz: ref{origin z}/i32, r: ref/i32) -> ref{r}/i32\n    z outlives r\n    p outlives r\n    let g: Option<Hook> = .None\n    var t = join(wp, wa@move, g@move, wz)\n    return t\n", "UnprovenOriginRelation_Kd: var t = join(wp, wa@move, g@move, wz)")]
    [InlineData("later-i", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc join<s2/U>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wf: Option<Hook{a0}>, wz: ref{origin z0}/i32) -> ref{origin q}/i32\n    s2 is owner or ref\n    p0 outlives a0\n    a0 outlives q\n    z0 outlives q\n    return wp\nfunc f(wp: ref{origin p}/i32, wa: i32, wz: ref{origin z}/i32, r: ref/i32) -> ref{r}/i32\n    z outlives r\n    let g: Option<Hook> = .None\n    var t = join(wp, wa@move, g@move, wz)\n    return t\nfunc put(keep: ref/i32) -> ref{keep}/i32\n    let v: Array<i32> = [5, 5, 5]\n    return f(v[0]@ref, 3, keep, keep)\n", "UnprovenOriginRelation_Kd: var t = join(wp, wa@move, g@move, wz)")]
    public void ACallsOwnRegionsAreReadAtTheirPositionsInEveryCallForm(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 ("What a bound gives"), 15.4.4, 15.6.5 (PLAN G2932, G2917, G2973): an argument whose region has no candidate, in every case (`e` is `.None`) or where
    // s is owner alone, gives the call's region nothing there, so t is y in that case, and what the argument's region is told to outlive, before the call (rb) or
    // after it (rl), or what is held at `{t}` (use), must outlive y (recorded at the call); a value call the same (s3-vc). Every row blind, set 1225-m-xj: I .86 to .93, V .88 to .90.
    [Theory]
    [InlineData("rb-n-i", "", "let e: Option<D{origin u}> = .None\n    let m1: Option<ref{u}/i32> = .Some(w)\n    let t = mkd1(e, y)", "UnprovenOriginRelation_Kd: let t = mkd1(e, y)")]
    [InlineData("rb-n-v", "w outlives y", "let e: Option<D{origin u}> = .None\n    let m1: Option<ref{u}/i32> = .Some(w)\n    let t = mkd1(e, y)", "")]
    [InlineData("rb-c-i", "w outlives m", "let e: Option<D{origin u}> = partd<s/i32>(z@move)\n    let m1: Option<ref{u}/i32> = .Some(w)\n    let t = mkd1(e, y)", "UnprovenOriginRelation_Kd: let t = mkd1(e, y)")]
    [InlineData("rl-n-i", "", "let e: Option<D{origin u}> = .None\n    let t = mkd1(e, y)\n    let m1: Option<ref{u}/i32> = .Some(w)", "UnprovenOriginRelation_Kd: let t = mkd1(e, y)")]
    [InlineData("rl-n-v", "w outlives y", "let e: Option<D{origin u}> = .None\n    let t = mkd1(e, y)\n    let m1: Option<ref{u}/i32> = .Some(w)", "")]
    [InlineData("rl-c-i", "w outlives m", "let e: Option<D{origin u}> = partd<s/i32>(z@move)\n    let t = mkd1(e, y)\n    let m1: Option<ref{u}/i32> = .Some(w)", "UnprovenOriginRelation_Kd: let t = mkd1(e, y)")]
    [InlineData("s3-vc-use-i", "w outlives m", "let e = part<s/i32>(z@move)\n    let g = mk\n    let t = g(e, y)\n    let u: Option<ref{t}/i32> = .Some(w)", "UnprovenOriginRelation_Kd: let u: Option<ref{t}/i32> = .Some(w)")]
    [InlineData("s3-vc-use-v", "w outlives y", "let e = part<s/i32>(z@move)\n    let g = mk\n    let t = g(e, y)\n    let u: Option<ref{t}/i32> = .Some(w)", "")]
    [InlineData("s3-vc-clo-i", "", "let e = part<s/i32>(z@move)\n    let g = mk\n    let t = g(e, y)\n    let k = func [t] () -> ref{y}/i32 => t", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{y}/i32 => t")]
    [InlineData("s3-vc-clo-v", "m outlives y", "let e = part<s/i32>(z@move)\n    let g = mk\n    let t = g(e, y)\n    let k = func [t] () -> ref{y}/i32 => t", "")]
    public void AnArgumentWithoutACandidateLeavesTheCallsRegionAtItsOtherBounds(string form, string premise, string lines, string records)
    {
        const string Callees =
            "struct D {origin s}\n    Self is Copy\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\n" +
            "func part<s2/U>(y: s2{origin q}/U) -> Option<ref{q}/i32>\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func partd<s2/U>(y: s2{origin q}/U) -> Option<D{q}>\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func mk(p: Option<ref{origin a}/i32>, q: ref{origin b}/i32) -> ref{b}/i32\n    a outlives b\n    return q\n" +
            "func mkd1(p: Option<D{origin h}>, q: ref{origin b}/i32) -> ref{b}/i32\n    h outlives b\n    return q\n";
        var body = $"func f<s/T>(y: ref/i32, z: s{{origin m}}/i32, w: ref/i32) -> i32\n    s is owner or ref\n{(premise.Length == 0 ? string.Empty : $"    {premise}\n")}    {lines}\n    return 0\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Callees + body + Main, records);
    }

    // SPEC 15.3.6, 8.15.2, 15.6.1 (DECISIONS R7-M358; PLAN G2842): a bound through another variable of the call that only some cases have
    // (`i outlives q` where s2 is ref) bounds q there alone, whatever i's value and whoever states it. A result premise: i is a finite Origin (k2-or-resfin;
    // resbfin, the pair inside the layer) or a region without a candidate, `e` a `let` of `.None` (rp-free; -vc, its value call). A declared
    // relation: a finite Origin (finq; fin-two, a second relation of another binder) or a fixed one beside such a region (freeq). One
    // relation stated both ways (rp-both). So where s is owner q is p, and `h(n)` needs `n outlives p`: one value of q for
    // every case accepted every I row. A declared relation bounds q in the cases that have its other end and holds there, so no row has a
    // record at the call (the four pairs; labels, blind: .90 to .94, 1225dx).
    [Theory]
    [InlineData("k2-or-resfin-call-i", "func g<s2/U>(b: ref{origin q}/i32, d: ref{origin i}/i32) -> (ref{q}/i32, Option<s2{q}/ref{i}/i32>)\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let x: i32 = 1\n    let t = g<s/i32>(p, x@ref)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("k2-or-resbfin-call-i", "func g<s2/U>(b: ref{origin q}/i32, d: ref{origin o}/i32) -> (ref{q}/i32, Option<ref{q}/s2{o}/i32>)\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let x: i32 = 1\n    let t = g<s/i32>(p, x@ref)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("rp-free-i", "func g<s2/U>(b: ref{origin q}/i32, d: Option<ref{origin i}/i32>) -> (ref{q}/i32, Option<s2{q}/ref{i}/i32>)\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<ref/i32> = .None\n    let t = g<s/i32>(p, e)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("rp-free-v", "func g<s2/U>(b: ref{origin q}/i32, d: Option<ref{origin i}/i32>) -> (ref{q}/i32, Option<s2{q}/ref{i}/i32>)\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<ref/i32> = .None\n    let t = g<s/i32>(p, e)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(p)\n", "")]
    [InlineData("rp-free-vc-i", "func g<s2/U>(b: ref{origin q}/i32, d: Option<ref{origin i}/i32>) -> (ref{q}/i32, Option<s2{q}/ref{i}/i32>)\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<ref/i32> = .None\n    let f = g<s/i32>\n    let t = f(p, e)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("finq-i", "func joinq<s2/U>(b: ref{origin q}/i32, wa: s2{origin a0}/U) -> ref{q}/i32\n    s2 is owner or ref\n    a0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let x: i32 = 1\n    let t = joinq<s/i32>(p, x@s)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")] // SPEC 15.3.6, "Each case keeps its own bounds": a0 bounds q where s is a borrow, and `a0 outlives q` holds there
    [InlineData("finq-v", "func joinq<s2/U>(b: ref{origin q}/i32, wa: s2{origin a0}/U) -> ref{q}/i32\n    s2 is owner or ref\n    a0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let x: i32 = 1\n    let t = joinq<s/i32>(p, x@s)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")] // SPEC 15.3.6, "Each case keeps its own bounds": a0 bounds q where s is a borrow, and `a0 outlives q` holds there
    [InlineData("freeq-i", "func joinf<s2/U>(b: ref{origin q}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    a0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, y: s{origin c}/i32, p: ref/i32, n: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    n outlives c\n    let e: Option<ref/i32> = .None\n    let t = joinf<s/i32>(p, y@move, e)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")] // SPEC 15.3.6, "Each case keeps its own bounds": c bounds q where s is a borrow, and `c outlives q` holds there
    [InlineData("freeq-v", "func joinf<s2/U>(b: ref{origin q}/i32, wa: s2{origin a0}/U, we: Option<ref{a0}/i32>) -> ref{q}/i32\n    s2 is owner or ref\n    a0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, y: s{origin c}/i32, p: ref/i32, n: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    n outlives c\n    n outlives p\n    let e: Option<ref/i32> = .None\n    let t = joinf<s/i32>(p, y@move, e)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")] // SPEC 15.3.6, "Each case keeps its own bounds": c bounds q where s is a borrow, and `c outlives q` holds there
    [InlineData("fin-two-i", "func join2<s2/U, s3/V>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wb: s3{origin b0}/V) -> ref{origin q}/i32\n    s2 is owner or ref\n    s3 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    b0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, r/W>(z: s/T, y: r{origin c}/i32, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    r is owner or ref\n    let x: i32 = 1\n    let t = join2<s/i32, r/i32>(p, x@s, y@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")] // SPEC 15.3.6, "Each case keeps its own bounds": a0 and b0 bound q each in the cases that have it
    [InlineData("fin-two-v", "func join2<s2/U, s3/V>(wp: ref{origin p0}/i32, wa: s2{origin a0}/U, wb: s3{origin b0}/V) -> ref{origin q}/i32\n    s2 is owner or ref\n    s3 is owner or ref\n    p0 outlives q\n    a0 outlives q\n    b0 outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, r/W>(z: s/T, y: r{origin c}/i32, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    r is owner or ref\n    n outlives p\n    let x: i32 = 1\n    let t = join2<s/i32, r/i32>(p, x@s, y@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    return h(n)\n", "")] // SPEC 15.3.6, "Each case keeps its own bounds": a0 and b0 bound q each in the cases that have it
    [InlineData("rp-both-i", "func g<s2/U>(b: ref{origin q}/i32, d: s2{origin o}/U) -> (ref{q}/i32, Option<ref{q}/s2{o}/i32>)\n    s2 is owner or ref\n    o outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    let x: i32 = 1\n    let t = g<s/i32>(p, x@s)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")] // SPEC 15.3.6, "Each case keeps its own bounds": o bounds q where s is a borrow, however the relation is stated
    [InlineData("rp-both-v", "func g<s2/U>(b: ref{origin q}/i32, d: s2{origin o}/U) -> (ref{q}/i32, Option<ref{q}/s2{o}/i32>)\n    s2 is owner or ref\n    o outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(z: s/T, p: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    n outlives p\n    let x: i32 = 1\n    let t = g<s/i32>(p, x@s)\n    let r = t.0\n    let h: (ref{r}/i32) -> i32 = use1\n    return h(n)\n", "")] // SPEC 15.3.6, "Each case keeps its own bounds": o bounds q where s is a borrow, however the relation is stated
    public void ABoundThroughAnotherVariableHoldsInItsCasesAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 8.15.2 ("Cases are never merged"): t's value is m where s is a borrow and p where it is not, so `h(n)` needs n to outlive m and p, each in its cases. A
    // binder with raw beside owner and ref has two numbers: no entry of t stands in a case above both, and yet the bound on t is a bound on each of its entries.
    [Theory]
    [InlineData("threer-v", "    n outlives e\n", "")]
    [InlineData("threer-i", "", "UnprovenOriginRelation_Kd: let c = func [b] () -> ref{e}/i32 => b")] // blind .92 (1225-m-rw): where s is no borrow, h(n) stores n in b
    public void ABoundOnASlotReachesTheEntriesOfItsValueInEachCase(string form, string stated, string records)
    {
        var program =
            "func g5<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U) -> ref{q}/i32\n    s2 is owner or ref or raw\n    return $abort(\"no\")\n" +
            "func use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n" +
            $"    s is owner or ref or raw\n    p outlives e\n    n outlives m\n{stated}    var b = p\n    let t = g5<s/i32>(.Some(b), z@move)\n" +
            "    let h: (ref{t}/i32) -> i32 = use1\n    let r = h(n)\n    let c = func [b] () -> ref{e}/i32 => b\n    return c()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"), 8.15.2, 15.6.4 step 3: a call is solved in each case alone, and what waits for an argument stands by its name there.
    [Theory]
    // p leads by gc's region down to a0 and x0: a and b, each where its own binder is a borrow, never both in the others. Labels, blind: .86 to .92 (1225-m-zm, -zn, -zo).
    [InlineData("chain-v", ChainOfCases, "", "")]
    [InlineData("chain-two-v", ResultPremiseTest.Convs + "func sink<s2/U, t2/X>(wp: ref{origin p0}/V, wa: s2{origin a0}/U, wc: t2{origin x0}/X, wd: t2{origin y0}/X, wb: Conv{i: origin h, o: a0}) -> i32\n    s2 is owner or ref\n    t2 is owner or ref\n    p0 outlives h\n    a0 outlives x0\n    x0 outlives y0\n    return 7\nfunc f<s/T, t/X>(wp: ref{origin p}/V, wm: Option<s{origin a}/ref{p}/V>, wa: s{a}/i32, wc: t{origin b}/i32, wd: t{b}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    p outlives b\n    let gc = idc()\n    return sink(wp, wa@move, wc@move, wd@move, gc@move)\n", "", "")]
    [InlineData("chain-three-v", ResultPremiseTest.Convs + "func sink<s2/U, t2/X, r2/Y>(wp: ref{origin p0}/V, wa: s2{origin a0}/U, wc: t2{origin x0}/X, wd: r2{a0}/Y, wb: Conv{i: origin h, o: a0}) -> i32\n    s2 is owner or ref\n    t2 is owner or ref\n    r2 is owner or ref\n    p0 outlives h\n    a0 outlives x0\n    return 7\nfunc f<s/T, t/X, r/Y>(wp: ref{origin p}/V, wm: Option<s{origin a}/ref{p}/V>, wa: s{a}/i32, wc: t{origin b}/i32, wd: r{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    r is owner or ref\n    p outlives b\n    p outlives c\n    let gc = idc()\n    return sink(wp, wa@move, wc@move, wd@move, gc@move)\n", "", "")]
    // A result Origin that meets the pair's with b's is z's and p's together where s is a borrow, p's where not. Labels, blind: .88 (1225ds) / .93 (1224-m-zo).
    [InlineData("meet-v", "func pk<s2/U>(a: s2{origin aOrigin}/U, b: ref/i32) -> ref{aOrigin and b}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + CallG5 + "#    let t = pk<s/i32>(z@move, p)\n" + NeedsT, "    n outlives p\n", "")]
    [InlineData("meet-i", "func pk<s2/U>(a: s2{origin aOrigin}/U, b: ref/i32) -> ref{aOrigin and b}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + CallG5 + "#    let t = pk<s/i32>(z@move, p)\n" + NeedsT, "    n outlives m\n", "UnprovenOriginRelation_Kd: return h(n)")]
    // n is stored in d where s is an owner, and may not leave at e. Labels, blind: .78, .78 (1225-m-rg).
    [InlineData("var-i", SlotOverD + "    let c = func () -> (ref{e}/i32, ref{e}/i32) => (d, d)\n    return c().0\n", "", "UnprovenOriginRelation_Kd: let c = func () -> (ref{e}/i32, ref{e}/i32) => (d, d)")]
    [InlineData("var-two-i", SlotOverD + "    let c = func () -> (ref{e}/i32, ref{e}/i32) => (d, d2)\n    return c().0\n", "    var d2 = d\n    d = d2\n", "UnprovenOriginRelation_Kd: let c = func () -> (ref{e}/i32, ref{e}/i32) => (d, d2)")]
    // What hangs on a variable that waits is solved with its value, in each case. Labels, blind: .84 / .83, .86 (f-1225dp).
    [InlineData("hangs-v", LowAndCases + "    let r: I{origin k} = low<s/i32>(if c => a@move else => b@move, .Some(v@move), y)\n" + ReadsK, "    p outlives z0\n", "")]
    [InlineData("hangs-i", LowAndCases + "    let r: I{origin k} = low<s/i32>(if c => a@move else => b@move, .Some(v@move), y)\n" + ReadsK, "", "UnprovenOriginRelation_Kd: let w: Option<ref{z0}/i32> = u")]
    [InlineData("hangs-not-v", LowAndCases + "    let r: I{origin k} = low<s/i32>(a@move, .Some(v@move), y)\n" + ReadsK, "    p outlives z0\n", "")]
    // A waiting variable's own bounds (mixed: nul's region gives nothing; above: `n outlives m`): p. Labels, blind: .86, .89 (1225-m-qo, -qv).
    [InlineData("mixed-i", Takes + "func mix(e: C{origin m}, v: Option<ref{m}/i32>) -> Option<ref{m}/i32>\n    return .None\nfunc nul() -> Option<ref{origin z}/i32> => .None\nfunc f(a: C{origin p}, b: C{origin q}, w: ref/i32, c: bool) -> i32\n    p outlives q\n    let r = mix(if c => a@move else => b@move, nul())\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    [InlineData("above-i", Takes + "func low(e: C{origin m}) -> Option<ref{origin n}/i32>\n    n outlives m\n    return .None\nfunc f(a: C{origin p}, b: C{origin q}, w: ref/i32, c: bool) -> i32\n    p outlives q\n    let r = low(if c => a@move else => b@move)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    // SPEC 15.6: t carries v0's Loan in every case. Labels, blind: .92 / .95 (1225-m-rv), .88 / .93 (1225ds).
    [InlineData("loan-v", LendTwo + "    let n = t.n\n    _ = v0@move\n    return n\n", "", "")]
    [InlineData("loan-i", LendTwo + "    _ = v0@move\n    return t.n\n", "", "ComparisonLoanConflict_Kd: _ = v0@move")]
    [InlineData("loan-case-v", LendCase + "    let n = t.n\n    _ = v0@move\n    return n\n", "", "")]
    [InlineData("loan-case-i", LendCase + "    _ = v0@move\n    return t.n\n", "", "ComparisonLoanConflict_Kd: _ = v0@move")]
    // A Callable reads a region as its value in the case, and its premises as the region: y0 where s is a borrow, p where not (SPEC 15.6.4 step 3).
    [InlineData("callable-v", Takes + "func c2<s2/U>(e: C{origin m}, v: Option<(s2{m}/U) -> i32>) -> Option<ref{m}/i32>\n    s2 is owner or ref\n    return .None\nfunc f<s/T>(a: C{origin p}, v0: Option<(s{y0}/T) -> i32>, o0: ref{origin y0}/i32, w: ref/i32) -> i32\n    s is owner or ref\n    y0 outlives p\n#    let r = c2(a@move, v0@move)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "    p outlives w\n", "")]
    [InlineData("callable-i", Takes + "func c2<s2/U>(e: C{origin m}, v: Option<(s2{m}/U) -> i32>) -> Option<ref{m}/i32>\n    s2 is owner or ref\n    return .None\nfunc f<s/T>(a: C{origin p}, v0: Option<(s{y0}/T) -> i32>, o0: ref{origin y0}/i32, w: ref/i32) -> i32\n    s is owner or ref\n    y0 outlives p\n#    let r = c2(a@move, v0@move)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "    y0 outlives w\n", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    // A part that waits is bound at the call's region n, which is p then too.
    [InlineData("bound-at-v", Takes + "func ch(e: C{origin m}, v: Option<(ref{n}/i32) -> i32>) -> Option<ref{origin n}/i32>\n    n outlives m\n    return .None\nfunc f(a: C{origin p}, w: ref/i32) -> i32\n#    let r = ch(a@move, .None)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "    p outlives w\n", "")]
    [InlineData("bound-at-i", Takes + "func ch(e: C{origin m}, v: Option<(ref{n}/i32) -> i32>) -> Option<ref{origin n}/i32>\n    n outlives m\n    return .None\nfunc f(a: C, w: ref/i32) -> i32\n#    let r = ch(a@move, .None)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    public void ACallsRegionIsSolvedInEachCaseAlone(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // SPEC 15.3.6, 15.4.4, 15.6.5 ("with each region that value names read in turn"), 8.15.2: t's value names the region of the `var` b alone in the cases where the pair is no borrow,
    // and beside m where it is one. So `n outlives t` is one more bound of b in the first cases, whatever states it: a call's input, an equality of two `var`s, a Type's
    // well-formedness, in a loop before the call too. What takes b at the end, a Closure or a result, then needs n to outlive its Origin: refused there without `stated`.
    // The value's cases are one pair's, those of two pairs, or those of a pair that admits `uniq` too; b waits, stands in a pair's argument, or is given as it is.
    [Theory]
    [InlineData("two-pairs", G5 + Use1 + "func k<s/T, u/V>(p: ref/i32, q0: ref/i32, q1: ref/i32, z: s{origin m}/i32, d0: u/V, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    u is owner or ref\n    p outlives e\n    q0 outlives e\n    q0 outlives m\n    q1 outlives m\n", "q1 outlives e", "    var b = p\n    var c0 = q0\n    let e5: Option<u{c0}/ref{q1}/i32> = .None\n    let t = g5<s/i32>(.Some(b), z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    let r = h(c0)\n", GivesB)]
    [InlineData("pair-argument", "func pz<s2/U, u2/W>(a: Option<u2{origin q}/W>, y: s2{q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    u2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T, u/V>(p: ref/i32, z: s{origin m}/i32, d0: u/V, n: ref/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    u is owner or ref\n    p outlives e\n    n outlives m\n", "n outlives e", "    var b = p\n    let a0: Option<u{b}/i32> = .None\n    let t = pz<s/i32, u/i32>(a0@move, z@move)\n    let h: (ref{t}/i32) -> i32 = use1\n    let r = h(n)\n", GivesB)]
    [InlineData("uniq", "func g5<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U) -> ref{q}/i32\n    s2 is owner or ref or uniq\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref or uniq\n    p outlives e\n    n outlives m\n", "n outlives e", LaterCall, GivesB)]
    [InlineData("equality", G5 + "func same(a: uniq/ref{origin q}/i32, b: uniq/ref{q}/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, q0: ref/i32, z: s{origin m}/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n    q0 outlives m\n", "q0 outlives e", "    var b = p\n    var c0 = q0\n    let t = g5<s/i32>(.Some(b), z@move)\n    var w: ref{t}/i32 = t\n    let r = same(w@uniq, c0@uniq)\n", GivesB)]
    [InlineData("closure-body", CasedB, "n outlives e", "    let f = func [p, z@move, n] ()\n        var b = p\n        let t = g5<s/i32>(.Some(b), z@move)\n        let h: (ref{t}/i32) -> i32 = use1\n        let r = h(n)\n        return b\n    let got = f@move()\n", "return got")]
    [InlineData("loop", "func g5<s2/U>(x: Option<ref{origin q}/i32>, y: Option<s2{q}/U>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, m0: s{origin m}/i32, n: ref/i32, i0: i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n    p outlives m\n    n outlives m\n", "n outlives e", "    var b = p\n    var c0 = p\n    var i = i0\n    while i > 0\n        let z0: Option<s{m}/i32> = .None\n        let t = g5<s/i32>(.Some(b), z0@move)\n        let h: (ref{t}/i32) -> i32 = use1\n        let r = h(c0)\n        c0 = n\n        i = i - 1\n", GivesB)]
    [InlineData("well-formed", CasedB, "n outlives e", "    var b = p\n    let t = g5<s/i32>(.Some(b), z@move)\n    let w: Option<ref{t}/ref{n}/i32> = .None\n", GivesB)]
    [InlineData("plain-argument", "func pick<s2/U>(a: s2{origin q}/U, b: ref{q}/i32) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32, e: ref/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n    n outlives m\n", "n outlives e", "    var b = p\n    let t = pick<s/i32>(z@move, b)\n    let h: (ref{t}/i32) -> i32 = use1\n    let r = h(n)\n", "return b")]
    [InlineData("result", G5 + Use1 + "func k<s/T>(p: ref/i32, z: s{origin m}/i32, n: ref/i32) -> ref{p}/i32\n    s is owner or ref\n    n outlives m\n", "n outlives p", LaterCall, "return b")]
    public void ALaterBoundOfACallsValueIsOneOfTheVarItNamesAloneInACase(string form, string head, string stated, string body, string gives)
    {
        var uses = body + "    " + gives + (gives == GivesB ? "\n    return c()\n" : "\n") + Main;
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", head + uses, "UnprovenOriginRelation_Kd: " + gives);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", head + $"    {stated}\n" + uses, string.Empty);
    }

    // The same, where each of two such values names its own `var` and each is lent at the other: where the pair is a borrow t1 is (b and m) and t2 (c0 and m), so `h1(t2)` needs q0 to
    // outlive (p and m), which nothing states, also where both leave b's body alive; and where it is none, b and c0 are one variable, so b's Closure needs q0 to outlive e as well.
    [Theory]
    [InlineData("neither", "")]
    [InlineData("second-outlives-e", "    q0 outlives e\n")]
    public void TwoCallsValuesLentAtEachOtherRelateTheirVarsInEachCase(string form, string stated)
    {
        var program =
            G5 + Use1 + "func k<s/T>(p: ref/i32, q0: ref/i32, z1: s{origin m}/i32, z2: s{m}/i32, e0: ref{origin e}/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n" + stated +
            "    var b = p\n    var c0 = q0\n    let t1 = g5<s/i32>(.Some(b), z1@move)\n    let t2 = g5<s/i32>(.Some(c0), z2@move)\n    let h1: (ref{t1}/i32) -> i32 = use1\n    let r1 = h1(t2)\n" +
            "    let h2: (ref{t2}/i32) -> i32 = use1\n    let r2 = h2(t1)\n    " + GivesB + "\n    return c()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, "UnprovenOriginRelation_Kd: let r1 = h1(t2) | ...");
    }

    // SPEC 15.3.6, 15.6.5: q of `lim` is k, the slot of a `var`, and lies over y, so y is k's strongest lower end and what the Closure lends at k has to outlive it: what the call
    // recorded on its own region is recorded on k as well (HandBounds).
    [Fact]
    public void WhatACallsRegionOutlivesIsOutlivedByTheVarItIs()
    {
        var program =
            "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init() => self.call = .None\nfunc need(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\n" +
            "func lim(x: Option<ref{origin q}/i32>, y: ref{origin y0}/i32) -> i32\n    q outlives y0\n    return 0\nfunc put(c: ref/C{origin k}, u: ref{k}/i32) -> i32 => 0\n" +
            "func f(y: ref/i32, w: ref/i32) -> i32\n    var c: C{origin k} = C.init()\n    let v: Option<ref{k}/i32> = .None\n    let r = lim(.Some(need(v)), y)\n" +
            "    let g = func [c@move, w] () -> i32 => put(c@ref, w)\n    return g()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("hand-low-i", program, "UnprovenOriginRelation_Kd: let g = func [c@move, w] () -> i32 => put(c@ref, w)");
    }

    // SPEC 15.3.6, 15.4.4: a call's region that waits, as one of its lower ends is a `var`'s region, is solved at the body's end over what the call recorded. later-store: b is the stronger of n's
    // region and p, and n holds q too. The others: m is the stronger of v.s, which is a's p, and q, so the Closure's z, which is given p, is lent where r takes it.
    // later-use (8.15.2): where s is owner, t's one source is the call's region, which has no value before the body's end: t is hh.s there, and q0 is read against it.
    [Theory]
    [InlineData("later-store", LowOfTwoInputs + "func f(p: ref/i32, q: ref/i32, w: ref/i32) -> i32\n    p outlives q\n", "q outlives w", "    var n = p\n    let r = low(n, p)\n    let k0: Option<ref{r.s}/i32> = .None\n    let m0: Option<ref{w}/i32> = k0\n    n = q\n    return 0\n", "let m0: Option<ref{w}/i32> = k0")]
    [InlineData("two-inputs", PicksE, "p outlives q", "    var v = a@move\n    let r: C = pick2(v@move, b@move)\n" + TellsR, "let h = func [r@move] (z: ref{w}/i32) -> i32 => tell(r@move, z)")]
    [InlineData("two-branches", PicksE, "p outlives q", "    var v = a@move\n    let r: C = pick1(if c => v@move else => b@move)\n" + TellsR, "let h = func [r@move] (z: ref{w}/i32) -> i32 => tell(r@move, z)")]
    [InlineData("later-use", InvariantOrLent, "q outlives h", "    var b0: Option<ref/i32> = .None\n    let t = inv<s/i32>(v@move, b0, hh@move)\n    let k1: ref{t}/i32 = q0\n    return 0\n", "let k1: ref{t}/i32 = q0")]
    public void ACallsRegionThatWaitsIsSolvedAtItsBodysEnd(string form, string head, string stated, string body, string record)
    {
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", head + body + Main, "UnprovenOriginRelation_Kd: " + record);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", head + $"    {stated}\n" + body + Main, string.Empty);
    }

    // SPEC 10.8 ("each binding places it at the polarity of its position", "That fit bounds the solution's Origins as a binding does"), 15.3.6 (PLAN G4065): an argument that is typed at its
    // parameter alone, as `.Some(m)`, bounds the Origins of the slot's Type at its own places, whatever else binds the slot: a function that takes what it holds, a value of the same Type.
    // So what the call gives back of that slot has m's Origin and no other argument's: each program needs the relations that it states, and without any one of them it is refused where it gives the value back.
    [Theory]
    [InlineData("name", "", "both(.Some(m), nameOf, .Some(d))", "om")] // looks a log's name up, with a spare name, and gives the log back
    [InlineData("spare-first", "", "both(last: .Some(d), first: .Some(m), f: nameOf)", "om")] // the same, the spare name written first
    [InlineData("closure", "", "both(.Some(m), " + ReadsName + ", .Some(d))", "om")] // the same, the name read by a closure
    [InlineData("closure-beside", KeepOne, "keepOne(m, .Some(n), " + ReadsName + ", .Some(d))", "om on")] // keeps one of two logs, its name read by a closure
    [InlineData("closure-alone", KeepOne, "keepOne(m, .None, " + ReadsName + ", .Some(d))", "om")] // the same without the second log
    [InlineData("closure-declared", "func lookUp<R>(first: Option<ref{origin o}/Log>, f: (ref{o}/Log) -> R, last: Option<R>) -> (ref{o}/Log, R) => $abort(\"no\")\n", "lookUp(.Some(m), " + ReadsName + ", .Some(d))", "om")] // the same where the callee names the log's Origin
    [InlineData("branches", "", "both(if k => .Some(m) else => .Some(n), nameOf, .Some(d))", "om on")] // the same of one of two logs, chosen by a switch
    [InlineData("handed", "func hand<U>(value: Option<U>) -> Option<U> => value@move\n", "both(hand(.Some(m)), nameOf, .Some(d))", "om")] // the same of a log that another call hands on
    [InlineData("two-readers", "func pick<T, R>(first: Option<T>, f: (T) -> R, g: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n", "pick(.Some(m), nameOf, near, .Some(d))", "om")] // looks a log's name up in two ways
    [InlineData("two-steps", "func chain<T, U, R>(first: Option<T>, f: (T) -> U, g: (U) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n", "chain(.Some(m), nameOf, same, .Some(d))", "om")] // takes a log's name through two steps
    [InlineData("reader-first", "func read<T, R>(f: (T) -> R, last: Option<R>, first: Option<T>) -> (T, R) => $abort(\"no\")\n", "read(nameOf, .Some(d), .Some(m))", "om")] // names the reader before the log
    [InlineData("numbered", "func numbered<T, R>(first: (Option<T>, i32), f: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n", "numbered((.Some(m), 1), nameOf, .Some(d))", "om")] // looks a numbered log up
    [InlineData("list", "func among<T, R>(all: Array<Option<T>>, f: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n", "among([.Some(m), .Some(n)], nameOf, .Some(d))", "om on")] // finds one of two logs in a list
    [InlineData("beside", "func join<T, R>(one: T, other: Option<T>, f: (T) -> R) -> (T, R) => $abort(\"no\")\n", "join(m, .Some(n), nameOf)", "om on")] // keeps one of two logs beside its name
    [InlineData("given-name", "func orElse<T, R>(first: Option<T>, f: (T) -> R, other: R) -> (T, R) => $abort(\"no\")\n", "orElse(.Some(m), nameOf, d)", "om")] // looks a log's name up, else takes a given name
    [InlineData("method", "struct Shelf\n    public let size: i32\n    public init(size: i32) => self.size = size\n    public func find<T, R>(self: ref/Self, first: Option<T>, f: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n", "Shelf.init(1).find(.Some(m), nameOf, .Some(d))", "om")] // asks a shelf for a log
    public void APartTypedAtItsParameterBoundsItsPlacesBesideAFunctionOfTheSlot(string form, string callee, string call, string outlive)
    {
        AssertEachIsNeeded(form, callee + LogReaders, call, "r.0", outlive);
    }

    // Each place alone: of a pair whose two logs one function reads together, the first one comes back with its own Origin, as the log of an entry made of a log and its name does; and the name
    // that the function gives has both the log's Origin and the spare name's.
    [Theory]
    [InlineData("first-of-pair", "func eitherName(p: (ref{origin o}/Log, ref{o}/Log)) -> ref{o}/i32 => p.0.name@ref\n", "both(.Some((m, n)), eitherName, .Some(d))", "r.0.0", "om")]
    [InlineData("entry", "struct Entry<T, R>\n    public let log: T\n    public let name: R\n    public init(first: Option<T>, f: (T) -> R, last: Option<R>)\n        self.log = $abort(\"no\")\n        self.name = $abort(\"no\")\n", "Entry.init(.Some(m), nameOf, .Some(d))", "r.log", "om")]
    [InlineData("name-given", "", "both(.Some(m), nameOf, .Some(d))", "r.1", "om od")]
    [InlineData("name-by-closure", "", "both(.Some(m), " + ReadsName + ", .Some(d))", "r.1", "om od")]
    [InlineData("name-by-closure-beside", KeepOne, "keepOne(m, .Some(n), " + ReadsName + ", .Some(d))", "r.1", "om on od")]
    public void EachPlaceOfASlotThatAPartFillsHasItsOwnBounds(string form, string callee, string call, string gives, string outlive)
    {
        AssertEachIsNeeded(form, callee + LogReaders, call, gives, outlive);
    }

    // SPEC 10.8, 15.3.6, 15.6 (blind .90): the log that comes back holds the Loans of the logs alone, the name that a closure reads of it that of the spare name too. So the spare name is
    // written again while the log is still to be read, and not while the name is.
    [Theory]
    [InlineData("waits", "<T, R>(first: Option<T>, f: (T) -> R, last: Option<R>)", "T", ".Some(m@ref)")]
    [InlineData("beside", "<T, R>(one: T, first: Option<T>, f: (T) -> R, last: Option<R>)", "T", "n@ref, .Some(m@ref)")]
    [InlineData("declared", "<R>(first: Option<ref{origin o}/Log>, f: (ref{o}/Log) -> R, last: Option<R>)", "ref{o}/Log", ".Some(m@ref)")]
    public void ASpareNameIsLentToTheNameAlone(string form, string parameters, string log, string given)
    {
        foreach (var (gives, read, records) in new[] { (log, "r.name", string.Empty), ("R", "r@follow", "ComparisonLoanConflict_Kd: d = 1") })
        {
            var program = LogReaders + $"func find{parameters} -> {gives} => $abort(\"no\")\npublic func main()\n    let m = Log.init(7)\n    let n = Log.init(8)\n    var d: i32 = 9\n" +
                $"    let r = find({given}, {ReadsName}, .Some(d@ref))\n    d = 1\n    Console.writeLine(\"\\({read})\")\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form} {read}", program, records);
        }
    }

    // The same as it runs (`closure`, `closure-beside`): the log that comes back outlives the spare name, which bounds the name read of it alone.
    [Fact]
    public void ALogFoundBesideASpareNameOutlivesIt()
    {
        const string Source = """
            struct Log
                public let name: i32
                public init(name: i32) => self.name = name
            func keepLog<T, R>(first: Option<T>, f: (T) -> R, last: Option<R>) -> T
                match first@move
                    .Some(let t) => return t@move
                    .None => return $abort("no log")
            func keepOne<T, R>(one: T, other: Option<T>, f: (T) -> R, last: Option<R>) -> T
                match other@move
                    .Some(let t) => return t@move
                    .None => return one@move
            func log(m: ref{origin om}/Log, spare: ref/i32) -> ref{om}/Log
                let r = keepLog(.Some(m), func [] (log: ref/Log) -> ref/i32 => log.name@ref, .Some(spare))
                return r
            func one(m: ref{origin om}/Log, n: ref{om}/Log, spare: ref/i32) -> ref{om}/Log
                let r = keepOne(m, .Some(n), func [] (log: ref/Log) -> ref/i32 => log.name@ref, .Some(spare))
                return r
            public func main()
                let m = Log.init(7)
                let n = Log.init(8)
                var kept = n@ref
                do
                    let spare: i32 = 9
                    kept = log(m@ref, spare@ref)
                Console.writeLine("\(kept.name)")
                do
                    let spare: i32 = 9
                    kept = one(m@ref, n@ref, spare@ref)
                Console.writeLine("\(kept.name)")
            """;
        ScalarEmissionTest.EmitFixture("CallOriginRelationWaitingReader", Source, "7\n8\n");
    }

    // SPEC 10.8, 15.3.5, 15.3.6 (PLAN G4065; blind .85): `.Some(m)` places T's Origin at a covariant position, as a binding does, so T is m's Origin beside a reader handed in that asks for a shorter one,
    // and the kept reader reads that alone, whether the sample waits or stands in a local with its Type. A result kept with its Type written bounds T from below as well and gives the shorter one back.
    // `waits` was accepted before, at the reader's Origin; the others guard.
    [Theory]
    [InlineData("waits", "    let r = keepReader(.Some(m), f@move)\n    return r@move\n", "UnprovenOriginRelation_Kd: return r@move")]
    [InlineData("typed", "    let o: Option<ref{om}/Log> = .Some(m)\n    let r = keepReader(o, f@move)\n    return r@move\n", "UnprovenOriginRelation_Kd: return r@move")]
    [InlineData("written", "    let r: Reader<ref{s}/Log> = keepReader(.Some(m), f@move)\n    return r@move\n", "")]
    [InlineData("direct", "    return keepReader(.Some(m), f@move)\n", "")]
    public void AReaderKeptWithASampleReadsWhatTheSampleGives(string form, string body, string records)
    {
        var program = "struct Log\n    public let name: i32\nstruct Reader<T>\n    public let run: (T) -> i32\n    public init(run: (T) -> i32) => self.run = run@move\n" +
            "func keepReader<T>(sample: Option<T>, run: (T) -> i32) -> Reader<T> => Reader.init(run@move)\n" +
            "func back(m: ref{origin om}/Log, y: ref{origin s}/i32, f: (ref{s}/Log) -> i32) -> Reader<ref{s}/Log>\n    om outlives s\n" + body + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 10.8, 15.3.6 (PLAN G4065; "No candidate"): a part that waited and gives nothing leaves the call as it is without that part. An empty shelf for views, made with a function that reads one, leaves the
    // outer Origin of its T open, for only that function's input places it: the view that is put on the shelf gives it, or a use that asks one. That T's own layer needs b to outlive it is no evidence for it.
    // Fail-before (`none`, `nested`, `choice`): the Origin was b, so both valid uses were refused.
    [Theory]
    [InlineData("without", "", "")]
    [InlineData("none", "last: Option<T>, ", ".None, ")]
    [InlineData("nested", "last: Option<Option<T>>, ", ".Some(.None), ")]
    [InlineData("list", "last: Array<T>, ", "[], ")]
    [InlineData("choice", "last: Option<T>, ", "if 1 > 0 => .None else => .None, ")]
    public void APartThatGivesNothingLeavesTheCallAsItIsWithoutIt(string form, string parameter, string argument)
    {
        const string Asked = "func want(s: ref/Shelf<ref{origin x}/View{origin y}>, k: uniq/ref{x}/View{y}) => ()\n";
        var shelf = "struct View {origin a}\n    public let name: ref{a}/string\nstruct Shelf<T>\n    public var last: Option<T>\n    let fits: (T) -> bool\n    public init(fits: (T) -> bool)\n        self.last = .None\n        self.fits = fits@move\n" +
            "    public func put(self: uniq/Self, x: T) => self.last = .Some(x@move)\nfunc any(x: ref/View) -> bool => true\n" + $"func shelf<T>({parameter}fits: (T) -> bool) -> Shelf<T> => Shelf.init(fits@move)\n" + Asked;
        foreach (var (outer, record) in new[] { ("e", string.Empty), ("o", "UnprovenOriginRelation_Kd: return s@move") })
        {
            var made = $"func make(k: ref{{origin e}}/View{{origin b}}, other: ref{{origin o}}/i32) -> Shelf<ref{{{outer}}}/View{{b}}>\n    b outlives e\n    b outlives o\n    var s = shelf({argument}any)\n    s@uniq.put(k)\n    return s@move\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form}: put, {outer}", shelf + made + Main, record);
        }

        var asked = $"func use(k: uniq/ref{{origin e}}/View{{origin b}})\n    b outlives e\n    let s = shelf({argument}any)\n    want(s@ref, k)\n";
        CompilationTestHelper.AssertRecordsAtLines($"{form}: asked", shelf + asked + Main, string.Empty);
    }

    // SPEC 10.8, 15.3.6, 7.7.1: the same where the shelf's reader is a closure whose header writes the view's own Origin b. Its input is T, so T's outer Origin is the closure's too, and that the header needs b to outlive it
    // is no evidence for it either: a use asks one Origin, any that b outlives, for the whole shelf, so not two that nothing proves equal. The part that gives nothing stands before the reader, behind it, or beside another reader.
    // Fail-before (all but `without`, `list`, `known`): T's outer Origin was b, so the one use was refused.
    [Theory]
    [InlineData("without", "fits: (T) -> bool", ReadsView)]
    [InlineData("none", "last: Option<T>, fits: (T) -> bool", ".None, " + ReadsView)]
    [InlineData("behind", "fits: (T) -> bool, last: Option<T>", ReadsView + ", .None")]
    [InlineData("nested", "last: Option<Option<T>>, fits: (T) -> bool", ".Some(.None), " + ReadsView)]
    [InlineData("list", "last: Array<T>, fits: (T) -> bool", "[], " + ReadsView)]
    [InlineData("two", "last: Option<T>, more: (T) -> bool, fits: (T) -> bool", ".None, " + ReadsView + ", " + ReadsView)]
    [InlineData("inferred", "last: Option<T>, more: (T) -> bool, fits: (T) -> bool", ".None, " + ReadsView + ", func [] (v) => true")]
    [InlineData("known", "last: Option<T>, fits: (T) -> bool", ".None, known@move")]
    [InlineData("known-first", "last: Option<T>, more: (T) -> bool, fits: (T) -> bool", ".None, known@move, " + ReadsView)]
    [InlineData("known-last", "last: Option<T>, more: (T) -> bool, fits: (T) -> bool", ".None, " + ReadsView + ", known@move")]
    public void WhatAReadersHeaderNeedsGivesItsSlotNoOrigin(string form, string parameters, string arguments)
    {
        var program = Views + $"func shelf<T>({parameters}) -> Shelf<T> => Shelf.init(fits@move)\nfunc use(x: ref{{origin b}}/i32, y: uniq/ref{{origin e}}/i32, z: uniq/ref{{origin o}}/i32, known: (ref/View{{b}}) -> bool)\n    b outlives e\n    b outlives o\n";
        var made = $"    let s = shelf({arguments})\n    want(s@ref, y)\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program + made + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, two Origins", program + made + "    want(s@ref, z)\n" + Main, "UnprovenOriginRelation_Kd: want(s@ref, y) | UnprovenOriginRelation_Kd: want(s@ref, z)");
        CompilationTestHelper.AssertRecordsAtLines($"{form}, longer", program.Replace("    b outlives e\n", string.Empty, StringComparison.Ordinal) + made + Main, "UnprovenOriginRelation_Kd: want(s@ref, y)");
    }

    // SPEC 15.6: a view that is put on such a shelf later is lent as long as the shelf is read: its holder is written again behind the last read, not before it. Fail-before: the shelf's T had b, so no local's view fitted.
    [Theory]
    [InlineData("none", "last: Option<T>, fits: (T) -> bool", ".None, " + ReadsView)]
    [InlineData("behind", "fits: (T) -> bool, last: Option<T>", ReadsView + ", .None")]
    public void AViewPutOnAShelfWhoseReadersHeaderNamesItIsLent(string form, string parameters, string arguments)
    {
        var program = Views + $"func shelf<T>({parameters}) -> Shelf<T> => Shelf.init(fits@move)\nfunc put(s: uniq/Shelf<ref{{origin z}}/View{{origin c}}>, v: ref{{z}}/View{{c}}) => ()\nfunc count(s: ref/Shelf<ref/View>) -> i32 => s.size\n" +
            $"func use(one: View{{origin b}}, two: View{{b}}) -> i32\n    var v = one@move\n    var s = shelf({arguments})\n    put(s@uniq, v@ref)\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program + "    let n = count(s@ref)\n    v = two@move\n    return n\n" + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, written again", program + "    v = two@move\n    return count(s@ref)\n" + Main, "ComparisonLoanConflict_Kd: v = two@move");
    }

    // SPEC 10.8, 15.3.6, 15.6.1: the same of what a declared Type needs of itself: by a borrow that it stores, itself, in a Case or in its base, or by a clause that it writes. A Type of a local's borrow that is put on such a
    // shelf later is lent: its holder is not written again before a use of the shelf; the shelf's size is used alone (15.6) and is none. Fail-before: the row that the comparison left did not say that a clause asks it, so it was read as evidence and T's outer Origin was b.
    [Theory]
    [InlineData("struct", "Box<ref{b}/i32>", "Box<ref{origin c}/i32>{origin z}", "Box.init(q@ref)")]
    [InlineData("clause", "Pair{far: b}", "Pair{near: origin z, far: origin c}", "Pair.init(q@ref)")]
    [InlineData("Case", "Pick<ref{b}/i32>", "Pick<ref{origin c}/i32>{origin z}", ".One(q@ref)")]
    [InlineData("base", "Crate<ref{b}/i32>", "Crate<ref{origin c}/i32>{origin z}", "Crate.init(q@ref)")]
    [InlineData("Tuple", "(Box<ref{b}/i32>, i32)", "(Box<ref{origin c}/i32>{origin z}, i32)", "(Box.init(q@ref), 1)")]
    public void WhatADeclaredTypeInAHeaderNeedsGivesItsSlotNoOrigin(string form, string read, string held, string value)
    {
        var reader = $"func [] (v: {read}) -> bool => true";
        var holders = Views + Holders + $"func asks(s: ref/Shelf<{held}>, y: uniq/ref{{z}}/i32) => ()\nfunc put(s: uniq/Shelf<{held}>, v: {held.Replace("origin ", string.Empty, StringComparison.Ordinal)}) => ()\n";
        foreach (var (parameters, arguments, maker) in (ReadOnlySpan<(string, string, string)>)[
            ("last: Option<T>, fits: (T) -> bool", $".None, {reader}", string.Empty), ("fits: (T) -> bool, last: Option<T>", $"{reader}, .None", string.Empty),
            ("last: Option<T>, more: (T) -> bool, fits: (T) -> bool", $".None, {reader}, {reader}", string.Empty), ("self: ref/Self, last: Option<T>, fits: (T) -> bool", $".None, {reader}", "Maker.init().")])
        {
            var name = $"{form}: {maker}{arguments}";
            var program = holders + (maker.Length == 0 ? string.Empty : "struct Maker\n    public init() => ()\n    public ") + $"func shelf<T>({parameters}) -> Shelf<T> => Shelf.init(fits@move)\n";
            var asked = $"    let s = {maker}shelf({arguments})\n    asks(s@ref, y)\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(name, program + "func use(x: ref{origin b}/i32, y: uniq/ref{origin e}/i32)\n    b outlives e\n" + asked, string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{name}, longer", program + "func use(x: ref{origin b}/i32, y: uniq/ref{origin e}/i32)\n" + asked, "UnprovenOriginRelation_Kd: asks(s@ref, y)");
            var lent = $"func use(one: ref{{origin b}}/i32, two: ref{{b}}/i32) -> i32\n    var q = one\n    var s = {maker}shelf({arguments})\n    put(s@uniq, {value})\n";
            CompilationTestHelper.AssertRecordsAtLines($"{name}, lent", program + lent + "    let n = s.size\n    q = two\n    return n\n" + Main, string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{name}, its size alone", program + lent + "    q = two\n    return s.size\n" + Main, string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{name}, written again", program + lent + "    q = two\n    let whole = s@ref\n    return whole.size\n" + Main, "ComparisonLoanConflict_Kd: q = two");
        }
    }

    // SPEC 15.3.6 ("the meet of all upper bounds"), 10.8: what the header needs shortens what evidence gives, and gives way to it. `given`: the view on the shelf has T's outer Origin m, and the reader's header
    // needs its own b to outlive that, which nothing else proves; `chosen`: a function that gives a view of its own back, at b, makes T's outer Origin b, though b is what its header needs too.
    [Theory]
    [InlineData("given", "func use(m: ref{origin om}/View{origin c}, x: ref{origin b}/i32, y: uniq/ref{origin e}/i32) -> i32\n    c outlives b\n    return shelf(.Some(m), " + ReadsView + ").size\n", "")]
    [InlineData("chosen", "func use(x: ref{origin b}/i32, y: uniq/ref{origin e}/i32)\n    b outlives e\n    e outlives b\n    let s = turned(.None, " + TurnsView + ")\n    want(s@ref, y)\n", "")]
    [InlineData("chosen-longer", "func use(x: ref{origin b}/i32, y: uniq/ref{origin e}/i32)\n    b outlives e\n    let s = turned(.None, " + TurnsView + ")\n    want(s@ref, y)\n", "UnprovenOriginRelation_Kd: want(s@ref, y)")]
    public void WhatAReadersHeaderNeedsShortensWhatEvidenceGives(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Views + "func shelf<T>(last: Option<T>, fits: (T) -> bool) -> Shelf<T> => Shelf.init(fits@move)\nfunc turned<T>(last: Option<T>, turn: (T) -> T) -> Shelf<T> => $abort(\"no\")\n" + body + Main, records);

    // SPEC 23.1.2: a call that fails for a reason of its own (nothing binds S) has that one record; the closure that reads the slot, which no solution of the call ever fixes, adds none: neither a limit
    // nor, where it gives its input's name at an Origin of the body, a relation, though the body states what m would owe. Fail-before (the second): UnprovenOriginRelation_Kd in the closure beside it.
    [Theory]
    [InlineData("func (x) => x.name@ref", "m: ref/Log, d: ref/i32) -> i32\n")]
    [InlineData("func (x) -> ref{w}/i32 => x.name@ref", "m: ref{origin om}/Log, d: ref/i32, near: ref{origin w}/i32) -> i32\n    om outlives w\n")]
    public void ACallThatFailsLeavesNoRecordAtAClosureOfItsWaitingSlot(string closure, string header)
    {
        var call = "    let r = pick(.Some(m), " + closure + ", nameOf, .Some(d), .None)";
        var program = "func pick<S, T, R>(first: Option<T>, f: (T) -> R, g: (T) -> R, other: Option<R>, p: Option<S>) -> R => $abort(\"no\")\n" + LogReaders +
            "func use(" + header + call + "\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(closure, program, "UnboundTypeArgument_Kd: " + call.Trim());
    }

    // SPEC 23.1.2, 7.7.4: so where the closure itself fails the call, as one that keeps a borrow is no common Function value: what it gives at the call's region, which no solution ever fixes, has no record of
    // its own. dev had the located limit there too, which told of no failure: with a `static` u, which mends the one, the program is valid.
    [Theory]
    [InlineData("(ref{a}/i32) -> ref{a}/i32", "func [u] (v) => u")]
    [InlineData("(uniq/ref{a}/i32) -> i32", "func [u] (s) => put(s, u)")]
    public void AClosureThatFailsItsCallHasOneRecord(string taken, string closure)
    {
        var call = $"return mk(.None, t, {closure})";
        var program = "func put(slot: uniq/ref{origin a}/i32, value: ref{a}/i32) -> i32 => 0\n" + $"func mk(p: Option<ref{{origin b}}/ref{{origin a}}/i32>, y: ref{{b}}/i32, f: {taken}) -> i32 => 0\n" +
            $"func k(t: ref/i32, u: ref/i32) -> i32\n    {call}\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(closure, program, "UnprovenConstraint_Kd: " + call);
        CompilationTestHelper.AssertRecordsAtLines($"{closure}, static", program.Replace("u: ref/i32", "u: ref{static}/i32", StringComparison.Ordinal), string.Empty);
    }

    private const string KeepOne = "func keepOne<T, R>(one: T, other: Option<T>, f: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n";

    private const string ReadsName = "func [] (log: ref/Log) -> ref/i32 => log.name@ref";

    private const string Views = "struct View {origin a}\n    public let name: ref{a}/i32\nstruct Shelf<T>\n    public let size: i32\n    public var last: Option<T>\n    let fits: (T) -> bool\n" +
        "    public init(fits: (T) -> bool)\n        self.size = 0\n        self.last = .None\n        self.fits = fits@move\nfunc want(s: ref/Shelf<ref{origin z}/View{origin c}>, y: uniq/ref{z}/i32) => ()\n";

    private const string Holders = "struct Box<T> {origin a}\n    public let x: ref{a}/T\n    public init(x: ref{a}/T) => self.x = x\nstruct Pair {origin near, origin far}\n    far outlives near\n    public let x: Option<ref{near}/i32>\n    public let y: Option<ref{far}/i32>\n" +
        "    public init(x: ref{near}/ref{far}/i32)\n        self.x = .None\n        self.y = .None\nenum Pick<T> {origin a}\n    One(ref{a}/T)\n    No\nopen struct Base<T> {origin a}\n    public let x: ref{a}/T\n    public init(x: ref{a}/T) => self.x = x\n" +
        "struct Crate<T> {origin a} : Base<T>{a}\n    public init(x: ref{a}/T) : base(x) => ()\n";

    private const string ReadsView = "func [] (v: ref/View{b}) -> bool => true";

    private const string TurnsView = "func [] (v: ref/View{b}) -> ref{b}/View{b} => $abort(\"no\")";

    private const string LogReaders = "struct Log\n    public let name: i32\n    public init(name: i32) => self.name = name\nfunc nameOf(log: ref/Log) -> ref/i32 => log.name@ref\nfunc near(log: ref/Log) -> ref/i32 => log.name@ref\n" +
        "func same(name: ref/i32) -> ref/i32 => name\nfunc both<T, R>(first: Option<T>, f: (T) -> R, last: Option<R>) -> (T, R) => $abort(\"no\")\n";

    // `call` over the logs m and n and the name d, whose part `gives` leaves as `ref{w}/..`: valid where each Origin of `outlive` is stated to outlive w, refused there without any one of them.
    private static void AssertEachIsNeeded(string form, string declarations, string call, string gives, string outlive)
    {
        var names = outlive.Split(' ');
        for (var without = -1; without < names.Length; without++)
        {
            var stated = string.Concat(names.Where((_, i) => i != without).Select(static x => $"    {x} outlives w\n"));
            var program = declarations + $"func use(k: bool, m: ref{{origin om}}/Log, n: ref{{origin on}}/Log, d: ref{{origin od}}/i32, x: ref{{origin w}}/i32) -> ref{{w}}/{(gives == "r.1" ? "i32" : "Log")}\n{stated}" +
                $"    let r = {call}\n    return {gives}\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(without < 0 ? form : $"{form} without {names[without]}", program, without < 0 ? string.Empty : $"UnprovenOriginRelation_Kd: return {gives}");
        }
    }
}
