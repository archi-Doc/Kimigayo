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
    // Valid programs: accepted. Rejected by J2's head 3bdcde1ab (a regression against G913) or by G913 too (an acceptance move
    // toward the label), as the design's coverage table names each.
    [Theory]
    // A Type's declared relation over the variable (D3a): at a call's input, in a slot's solution, at a result, through a later use, a pattern, a function reference, a conformance or Constraint subject.
    // t7cs
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, st())\n")]
    // t7c0
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g0(.None)\n")]
    // tt3v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc h<U>(x: Option<ref/U during c>, y: ref/U during c) -> i32\n    return 0\nfunc k(p: ref/i32, t: T during p) -> i32\n    origin p outlives static\n    return h(.None, t@ref)\n")]
    // rt2v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g2(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q>\n    origin q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = g2(.None, p)\n    return 0\n")]
    // use1v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q\n    origin q outlives static\n    return T.init(x: y)\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk(.None, p)\n    let z = t.x\n    return 0\n")]
    // rk1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gr(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q>\n    origin q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n")]
    // dc1v
    [InlineData("func g(x: Option<ref/i32 during q>, y: ref/i32 during q) -> i32\n    origin q outlives static\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    return g(.None, p)\n")]
    // fr1v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>) -> i32\n    return 0\nfunc k() -> i32\n    let f = g0\n    return f(.None)\n")]
    // fr2v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let f = g\n    return f(.None, p)\n")]
    // cs1v
    [InlineData("contract Mk\n    associate Tag(a) is i32\nstruct T {a}\n    Self is Mk\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q\n    origin q outlives static\n    return T.init(x: y)\nfunc need<U>(x: ref/U during c) -> i32\n    U is Mk\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk(.None, p)\n    return need(t@ref)\n")]
    // rf7
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    var a = p\n    return g(.None, a)\n")]
    // rf13
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>, y: Option<ref/i32 during q>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    return g0(.None, .Some(p))\n")]
    // bx2v
    [InlineData("struct Bx<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc keepB<T>(x: Option<Bx<T>>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use() -> i32\n    return keepB(.None, one())\n")]
    // bxk1v
    [InlineData("struct Bx<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc keepK(x: Option<Bx<ref/i32 during k>>, y: ref/i32 during k) -> i32\n    origin k outlives static\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use() -> i32\n    return keepK(.None, one())\n")]
    // ow1v
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    origin p outlives static\n    return keepO(.Some(p), p)\n")]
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
    [InlineData("struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc g() -> i32\n    let x = Gc.init(one(), .Some(one()))\n    return 0\n")]
    // rk5
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nstruct Gc<U>\n    public let t: U\n    public let o: Option<U>\n    public init(x: U, o: Option<U>)\n        self.t = x@move\n        self.o = o@move\nfunc k(p: ref/i32, t1: T during p, t2: T during p) -> i32\n    let g = Gc.init(t1@ref, .Some(t2@ref))\n    return 0\n")]
    // rf9
    [InlineData("struct W {a}\n    public let x: ref/i32 during a\n    public let o: Option<ref/i32 during a>\n    public init(x: ref/i32 during a, o: Option<ref/i32 during a>)\n        self.x = x\n        self.o = o@move\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let w = W.init(st(), .Some(st()))\n    return 0\n")]
    // rf10
    [InlineData("struct W {a}\n    public let x: ref/i32 during a\n    public let o: Option<ref/i32 during a>\n    public init(x: ref/i32 during a, o: Option<ref/i32 during a>)\n        self.x = x\n        self.o = o@move\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k(q: ref/i32) -> i32\n    let w = W.init(q, .Some(q))\n    return 0\n")]
    // gco1v
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc g() -> i32\n    let x = Go.init(one(), .Some(one()))\n    return 0\n")]
    // ap1v
    [InlineData("struct Ap<V, F>\n    F is Callable<() -> V>\n    public let f: F\n    public let y: V\n    public let o: Option<V>\n    public init(f: F, y: V, x: Option<V>)\n        self.f = f@move\n        self.y = y@move\n        self.o = x@move\nfunc use(q: ref/i32) -> i32\n    let a = Ap.init(func [q] () => q, q, .Some(q))\n    return 0\n")]
    // rc1v
    [InlineData("struct T3 {a}\n    origin a outlives static\n    public let o: Option<ref/i32 during a>\n    public init(o: Option<ref/i32 during a>) => self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let t = T3.init(o: .Some(st()))\n    return 0\n")]
    // rc2v
    [InlineData("struct T3 {a}\n    origin a outlives static\n    public let o: Option<ref/i32 during a>\n    public init(o: Option<ref/i32 during a>) => self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = T3.init(o: .Some(p))\n    return 0\n")]
    // rc3v
    [InlineData("struct T4 {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public let o: Option<ref/i32 during a>\n    public init(x: ref/i32 during a, o: Option<ref/i32 during a>)\n        self.x = x\n        self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let t = T4.init(x: st(), o: .Some(st()))\n    return 0\n")]
    // ec1v
    [InlineData("enum E2 {a}\n    origin a outlives static\n    One(ref/i32 during a)\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let e = E2.One(st())\n    return 0\n")]
    // ec2v
    [InlineData("enum E3 {a}\n    origin a outlives static\n    Two(Option<ref/i32 during a>)\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let e = E3.Two(.Some(st()))\n    return 0\n")]
    // rc1v's waiting part with its `let` region read in a Closure (PLAN G1544 2a, design d5 §D5.3; fail-before on 27ce27522e: Q-879's
    // UnprovenOriginRelation_Kd at `t`): the waiting fit's `static` or `p`, proven by k's premises, is the call region's candidate (SPEC
    // 15.3.6), which the Closure reads (15.6.5's Closure sentence).
    // rc1r-cap
    [InlineData("func mk1r(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let t = mk1r(.Some(st()))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n")]
    // c3b3r-cap
    [InlineData("func mk3r(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk3r(.Some(p))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n")]
    // h-p-pre
    [InlineData("func mk3r(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk3r(.Some(p))\n    let g = func () -> ref/i32 during p => t\n    return 0\n\n")]
    // h-static-param
    [InlineData("func mk3r(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32 during static) -> i32\n    let t = mk3r(.Some(p))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n")]
    // h-var-pre (G1544-12 B2's twin): the call region's bound is `a`'s `var` region, followed to `p` (SPEC 15.3.6); the premise that
    // proves the fit adds no bound and removes none.
    [InlineData("func mk3r(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    var a = p\n    let t = mk3r(.Some(a))\n    let g = func () -> ref/i32 during p => t\n    return 0\n\n")]
    // hole6_ok
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, s, s, s, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (v2, c3) => 0))\n")]
    // The solve of the callee's other variables (D1's Origin half): a clause that bounds another variable through the waited one (reading RF7), an invariant end, an equality, an associate.
    // as1v
    [InlineData("contract C\n    associate Item(a, b) is ref/(ref/i32 during a) during b\nstruct S\n    Self is C\nfunc f(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> S.Item(q, c)\n    origin q outlives c\n    $abort(\"unused\")\nfunc k(p: ref/i32, d: ref/i32) -> i32\n    origin p outlives d\n    let r = f(.None, p, d)\n    return 0\n")]
    // as1i
    [InlineData("contract C\n    associate Item(a, b) is ref/(ref/i32 during a) during b\nstruct S\n    Self is C\nfunc f(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> S.Item(q, c)\n    origin q outlives c\n    $abort(\"unused\")\nfunc k(p: ref/i32, d: ref/i32) -> i32\n    let r = f(.None, p, d)\n    return 0\n")]
    // as2v
    [InlineData("func f2(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> i32\n    origin q outlives c\n    return 0\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    origin p outlives d\n    return f2(.None, p, ud)\n")]
    // as3v
    [InlineData("contract C\n    associate Item(a, b)\n        origin a outlives b\nstruct S\n    Self is C\n    associate C.Item(a, b) is i32\nfunc f3(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> S.Item(q, c)\n    origin q outlives c\n    return 42\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    origin p outlives d\n    let r = f3(.None, p, ud)\n    return 0\n")]
    // t5v
    [InlineData("func f5(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> i32\n    origin q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f5(.Some(w), p, d)\n")]
    // t6v
    [InlineData("func f2(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> i32\n    origin q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    origin p outlives d\n    origin w outlives d\n    return f2(.Some(w), p, ud)\n")]
    // t7v
    [InlineData("func f7(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> ref/i32 during c\n    origin q outlives c\n    $abort(\"no\")\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> ref/i32 during (d and p and w)\n    return f7(.Some(w), p, d)\n")]
    // eq1v
    [InlineData("func f6(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> i32\n    origin q == c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f6(.None, p, d)\n")]
    // eq2v
    [InlineData("func f6(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> i32\n    origin q == c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    return f6(.Some(w), p, d)\n")]
    // adv2-cyc-v (PLAN G1801 (13); R7-M266): two waited variables equal by a clause read each other in turn, written from one state
    [InlineData("func f2e(x: Option<ref/i32 during q>, y: ref/i32 during q, x2: Option<ref/i32 during r>, y2: ref/i32 during r) -> ref/i32 during r\n    origin q == r\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32) -> i32\n    let t = f2e(.Some(w1), p, .Some(w2), p)\n    let u: ref/i32 during (w1 and w2 and p) = t\n    return 0\n\n")]
    // The region keeps its recorded bounds (D1c): Owned over the result of either half, through a local and in place.
    // cs2v
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k() -> i32\n    let r = keep(.Some(one()), one())\n    return needO(r)\n")]
    // cs3v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let r = keep(.Some(p), p)\n    return needO(r)\n")]
    // cs4v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let r = keep(.None, p)\n    return needO(r)\n")]
    // rq1
    [InlineData("func keepk(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) -> ref/i32 during k => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    origin p outlives static\n    let r = keepk(.Some(p@ref), p@ref)\n    return needO(r)\n")]
    // rq2
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    origin p outlives static\n    let r = keep(.Some(p@ref), p@ref)\n    return needO(r)\n")]
    // r2v
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc pin(x: uniq/(ref/i32 during a), y: ref/i32 during a) -> i32 => 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    var r = keep(.Some(p), p)\n    let n = pin(r@uniq, q)\n    return needO(r)\n")]
    // rr1v
    [InlineData("func keep<T>(x: Option<T>, y: T) -> T => $abort(\"no\")\nfunc set<U>(x: uniq/U, v: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    return set(keep(.Some(p), p)@uniq, q)\n")]
    // A Closure that captures the result (C2): r's call region is fixed by its `let`, so it is no call region still forming
    // (FormingCallRegion) and the Closure reads it as its value, in turn included.
    // cap11
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32 => r@follow\n    return g()\n")]
    // cap14
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> ref/i32 during r\n        return r\n    return g()@follow\n")]
    // cap14d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] () -> ref/i32 during r\n        return r\n    return g()@follow\n")]
    // cap15d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] () -> ref/i32 during b\n        return r\n    return g()@follow\n")]
    // cap15 (FCR's F1): r's value is the meet of b's region and keep's call region; b's region is carried in turn with its value p,
    // and the call region's source p reaches b's region through that Value edge, so `during b` holds (SPEC 15.3.6, 15.6.5).
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> ref/i32 during b\n        return r\n    return g()@follow\n")]
    // Two overloads (10.1 Unknown applicability, 10.4): the selected candidate shows at `let z: i32 = r`.
    // tr1v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32 => 0\nfunc g(x: Option<T during q>, y: ref/i32 during q, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n")]
    // tr2v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc h(x: Option<ref/T during c>, y: ref/T during c) -> i32 => 0\nfunc h<U>(x: Option<ref/U during c>, y: ref/U during c) -> bool => true\nfunc k(p: ref/i32, t: T during p) -> i32\n    origin p outlives static\n    let r = h(.None, t@ref)\n    let z: i32 = r\n    return z\n")]
    // tr3v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc h<U>(x: Option<ref/U during c>, y: ref/U during c) -> i32 => 0\nfunc h<U>(x: Option<ref/U during c>, y: ref/U during c, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32, t: T during p) -> i32\n    origin p outlives static\n    let r = h(.None, t@ref)\n    let z: i32 = r\n    return z\n")]
    // tr5v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>) -> i32 => 0\nfunc g0(x: Option<T during q>, n: i32 = 0) -> bool => true\nfunc k() -> i32\n    let r = g0(.None)\n    let z: i32 = r\n    return z\n")]
    // A call's result Type's declared relation over the call's region (revision 3): the result row at the call, which every derived place (a later call, a pattern, a field, a returned value, a default) rests on.
    // c3e1v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k() -> i32\n    let t = mk(.None, st())\n    return 0\n")]
    // c3e3v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk(.None, p)\n    return 0\n")]
    // c3b3v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk3(x: Option<ref/i32 during q>) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let t = mk3(.Some(p))\n    return 0\n")]
    // d4e3v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gr(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q> => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n")]
    // ff2bv
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nstruct S2 {b}\n    origin b outlives static\n    public let t: Option<T during b>\n    public init(t: Option<T during b>) => self.t = t@move\nfunc mks(x: Option<ref/i32 during q>, y: ref/i32 during q) -> S2 during q => $abort(\"no\")\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let s = mks(.None, st())\n    let o = s.t@ref\n    return 0\n")]
    // da1v
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gd(y: ref/i32 during q, x: Option<T during q> = .None) -> i32\n    return 0\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    return gd(st())\n")]
    // PLAN G492-a (ii) Revision 5 (design-ii.md §13.18.9-11; labels rev5\labels-b1.md, labels-var.md, r2's): in a nested body an enclosing
    // local region at a longer end reads as its solved value, a `let` region's value or a `var` region's meet of its recorded bounds (the
    // owner's O-422 (a)): two and three bodies down (q1-q3), a `var` capture over an enclosing `let` (q2v, q2w, q2wl), pk7vv, cap15dvar
    // and f4v (valid programs dev rejects), and definition cycles (s1v-s3v).
    // q1
    [InlineData("func f(p: ref/i64) -> i64\n    let a = p\n    let g = func [a] () -> i64\n        let b = a\n        let h = func [b] () -> ref/i64 during p => b\n        return 0\n    return 0\n")]
    // q2
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        let b = a\n        let h = func [b] () -> ref/i32 during r => b\n        return 0\n    return 0\n")]
    // q3
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        let h = func [a] () -> ref/i32 during r => a\n        return 0\n    return 0\n")]
    // q2v
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    let a = r\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref/i32 during r => b\n        return 0\n    return 0\n")]
    // q2w
    [InlineData("func f(p: ref/i32) -> i32\n    var r = p\n    let a = r\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref/i32 during r => b\n        return 0\n    return 0\n")]
    // q2wl
    [InlineData("func f(p: ref/i32) -> i32\n    let a = p\n    let g = func [a] () -> i32\n        var b = a\n        let h = func [b] () -> ref/i32 during p => b\n        return 0\n    return 0\n")]
    // pk7vv
    [InlineData("func f() -> i32\n    let n = 1\n    var r = n@ref\n    var a = r\n    let k = func [a] () -> ref/i32 during r => a\n    return 0\n")]
    // cap15dvar
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = b\n    let g = func [r] () -> ref/i32 during b\n        return r\n    return g()@follow\n")]
    // s1v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let c = q\n    let g = func [a, c] () -> i32\n        var b = a\n        b = c\n        let h = func [b] () -> ref/i32 during (a and c) => b\n        return 0\n    return 0\n")]
    // s2v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var r = p\n    let g = func [r] () -> i32\n        var b = r\n        let h = func [b] () -> ref/i32 during r => b\n        return 0\n    return 0\n")]
    // s3v
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var x = p\n    var w = x\n    x = w\n    let h = func [x] () -> ref/i32 during p => x\n    return 0\n")]
    // f4v
    [InlineData("func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    var s = b@ref\n    var r = s\n    let c = func [r] () -> ref/i32 during s => r\n    let v = c()\n    see(v)\n")]
    // jc1 (PLAN G1379, B's ruling 10; DECISIONS BU-223 as amended): rc3v's `same3` with the per-call `b` for the written `c` (SPEC
    // 15.3.4): J2 opens the input as it opens an Origin parameter, so `b` is the meet of `c` and k's `b` (O at `c` before).
    [InlineData("func h(x: Option<ref/i32 during b>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    return h(.Some(c), b)\n")]
    // tw-r5-or, tw-r6-not (PLAN G1834; R7-M256's c-case guards): a Constraint that holds whatever its Contract argument's Origin is (`or
    // Copy` under a Copy premise, `not` at a primitive) reads the waited variable only through its Contract reference, which J2's
    // `blocked` misses (G1834), so it opens; d2's case test leaves J2's openings as they are.
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc keepE<U>(x: Option<ref/i32 during c>, y: ref/i32 during c, u: ref/U) -> i32\n    U is Eats<ref/i32 during c> or Copy\n    return 0\nfunc use<V>(p1: ref/i32 during a, p2: ref/i32 during b, v: ref/V) -> i32\n    V is Copy\n    return keepE(.Some(p2), p1, v)\n")]
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc keepN<U>(x: Option<ref/i32 during c>, y: ref/i32 during c, u: ref/U) -> i32\n    U is not Eats<ref/i32 during c>\n    return 0\nfunc use(p1: ref/i32 during a, p2: ref/i32 during b, v: ref/i32) -> i32\n    return keepN(.Some(p2), p1, v)\n")]
    // The solution has one spelling in a candidate's evaluation, its first solve's (SPEC 10.5.4, 15.3.6; PLAN G2043; DECISIONS R7-M327):
    // the completed waiting part's fit and its inner slot's relation are recorded on that spelling's row and are the region's bounds.
    // ref-clo-v (a borrow of a value that holds one)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eP(x: Option<ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    origin h outlives k\n    let r = eP(.Some(h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n")]
    // second-clo-v (the waiting argument second)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eS(y: ref/i32 during c, x: Option<ref/D during c>) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    origin h outlives k\n    let r = eS(k, .Some(h))\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n")]
    // uniq-clo-v (an exclusive borrow)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eU(x: Option<uniq/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: uniq/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    origin h outlives k\n    let r = eU(.Some(h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n")]
    // twod-clo-v (a Case with two payloads)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nenum Two<T, W>\n    Both(T, W)\n    Neither\nfunc e2d(x: Two<ref/D during c, ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    origin h outlives k\n    let r = e2d(.Both(h, h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n")]
    // nest-clo-v (a nested Case)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eN(x: Option<Option<ref/D during c>>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    origin h outlives k\n    let r = eN(.Some(.Some(h)), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n")]
    // xtw-v (two opened variables related by a clause)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tw(x: Option<ref/D during c>, z: Option<ref/D during d>, y: ref/i32 during c, w: ref/i32 during d) -> ref/i32 during d\n    origin c outlives d\n    return w\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref/i32 during k\n    origin h.s outlives k\n    origin g.s outlives k\n    origin h outlives k\n    origin g outlives k\n    let r = tw(.Some(h), .Some(g), k, k)\n    let g9 = func [r] () -> ref/i32 during k => r\n    return g9()\n")]
    // xtwo-v (the call inside the call)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eP(x: Option<ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref/i32 during k\n    origin h.s outlives k\n    origin g.s outlives k\n    origin h outlives k\n    origin g outlives k\n    let r = eP(.Some(h), eP(.Some(g), k))\n    let g9 = func [r] () -> ref/i32 during k => r\n    return g9()\n")]
    // r-thr-v (a clause beside case limits; rejected before)
    [InlineData("func g3<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: s2/U during r) -> ref/i32 during q\n    s2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, z2: s/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = g3<s/i32>(.Some(p), z@move, z2@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n")]
    // r-clb2-v (a clause from evidence beside a case limit; rejected before)
    [InlineData("func gq<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: ref/i32 during r) -> ref/i32 during q\n    s2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = gq<s/i32>(.Some(p), z@move, d)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n")]
    // e-wfp2-v (a nested borrow beside a case limit; rejected before)
    [InlineData("func keepn<s2/U>(x: Option<ref/(ref/i32 during i) during c>, y: s2/U during c) -> i32\n    s2 is owner or ref\n    return 0\nfunc k<s/T>(p: ref/(ref/i32 during pi) during po, z: s/T) -> i32\n    s is owner or ref\n    let r = keepn<s/T>(.Some(p), z@move)\n    return 0\n")]
    // A region opened for its case limits is fixed after the call's last relation, so a clause bounds it as any other (SPEC 15.3.6, 8.15.2;
    // PLAN G2043; DECISIONS R7-M327).
    // ltwo-ref-lim-use-v (a clause over a variable only the completed part solves, beside case limits on both readers)
    [InlineData("func use1(y: ref/i32) -> i32 => 0\nfunc cv<s2/U>(x: Option<ref/i32 during v>, y: s2/U during c, y2: s2/U during d, w: ref/i32 during c, e: ref/i32 during d) -> ref/i32 during c\n    s2 is owner or ref\n    origin v outlives c\n    origin v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/i32, z: s/i32 during m, z2: s/i32 during m2, p: ref/i32, e: ref/i32) -> i32\n    s is owner or ref\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    return use1(r)\n")]
    // ltwo-ref-one-use-v (beside one case limit)
    [InlineData("func use1(y: ref/i32) -> i32 => 0\nfunc cv<s2/U>(x: Option<ref/i32 during v>, y: s2/U during c, w: ref/i32 during c, e: ref/i32 during d) -> ref/i32 during c\n    s2 is owner or ref\n    origin v outlives c\n    origin v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/i32, z: s/i32 during m, z2: s/i32 during m2, p: ref/i32, e: ref/i32) -> i32\n    s is owner or ref\n    let r = cv<s/i32>(.Some(h), z@move, p, e)\n    return use1(r)\n")]
    // ltwo-refd-lim-clo-v (read through a Closure)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc cv<s2/U>(x: Option<ref/D during v>, y: s2/U during c, y2: s2/U during d, w: ref/i32 during c, e: ref/i32 during d) -> ref/i32 during c\n    s2 is owner or ref\n    origin v outlives c\n    origin v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/D, z: s/i32 during m, z2: s/i32 during m2, p: ref/i32, e: ref/i32) -> ref/i32 during p\n    s is owner or ref\n    origin m outlives p\n    origin m2 outlives p\n    origin e outlives p\n    origin h outlives p\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    let g = func [r] () -> ref/i32 during p => r\n    return g()\n")]
    // An Origin that a waiting part names and that no evidence names, bounded by a premise or a clause alone, opens as one that evidence
    // bounds does (SPEC 10.5.1, 10.8, 15.3.6: the meet of every upper bound; PLAN G441): k = the payload's bound and the premise's.
    // op-prem-v (T's premise alone bounds k)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q) -> Option<ref/(ref/i32 during s) during q>\n    return f(a, .Some(b))\n")]
    // op-let-v (the region is fixed at its call, then read)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q) -> Option<ref/(ref/i32 during s) during q>\n    let r = f(a, .Some(b))\n    return r\n")]
    // op-written-v (both layers written)
    [InlineData("func f(t: ref/(ref/i32 during s), x: Option<ref/(ref/i32 during s) during k>) -> Option<ref/(ref/i32 during s) during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q) -> Option<ref/(ref/i32 during s) during q>\n    return f(a, .Some(b))\n")]
    // op-if-v (a join of waiting sources)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q, n: bool) -> Option<ref/(ref/i32 during s) during q>\n    return f(a, if n => .Some(b) else => .None)\n")]
    // op-clause-v (a clause alone bounds k)
    [InlineData("func h(t: ref/i32 during m, x: Option<ref/i32 during k>) -> Option<ref/i32 during k>\n    origin m outlives k\n    return x\nfunc use(a: ref/i32 during a1, b: ref/i32 during q) -> Option<ref/i32 during q>\n    origin a1 outlives q\n    return h(a, .Some(b))\n")]
    // op-value-v (a value call of a Function Item)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q) -> Option<ref/(ref/i32 during s) during q>\n    let v = f<ref/i32 during s>\n    return v(a, .Some(b))\n")]
    // op-pair-v (the premise holds in the ref case alone)
    [InlineData("func g<T>(t: ref/T, x: Option<ref/T during k>, y: Option<ref/i32 during k>) -> Option<ref/i32 during k> => y\nfunc use<t/T>(a: ref/(t/T during o), c: ref/i32 during q) -> Option<ref/i32 during q>\n    t is owner or ref\n    T is Owned\n    origin o outlives q\n    return g(a, .None, .Some(c))\n")]
    // op-slot-v (T opens too: the trial's second solve reads k through it)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s2) during q, z: ref/(ref/i32 during e) during g) -> Option<ref/(ref/i32 during e) during g>\n    origin s outlives e\n    origin s2 outlives e\n    origin q outlives g\n    return f(a, .Some(b))\n")]
    // op-loop-v (an ordinary loop: the element's own Borrow)
    [InlineData("func pick<T>(xs: ref/Array<T>, seed: Option<ref/T during k>) -> i32 => 0\nfunc use(names: ref/Array<ref/string during v>) -> i32\n    var c = 0\n    for x in names => c += pick(names, .Some(x))\n    return c\n")]
    // op-loan-v (r is last read before the write)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc keep<T>(x: Option<T>) -> i32 => 0\nfunc use(a: ref/(ref/i32 during s)) -> i32\n    var v = a@follow\n    let w = v\n    let r = f(a, .Some(v@ref))\n    let c = keep(r)\n    v = w\n    return c\n")]
    // A pair's outer Origin, which SPEC 15.4.3 rule 1 completes a result from, is a fixed Origin of the callee read through the pair's Type
    // argument (SPEC 8.1.1), never a variable of the call solve: an expected result Type beside it, opened or not (PLAN G2758; CheckFaulted_Kd before).
    // bref1-qref-v (q is ref; T waits for make())
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: V, code: i32) -> (q/V, s/T)\n    s is owner\n    q is ref\n    return $abort(\"no\")\nfunc call<U>(x: ref/i32, w: U) -> ()\n    U is Owned\n    let v: (ref/U, i32) = h(1, x, make(), w@move, 0)\n")]
    // res-own-exp-v (q = owner: the result is static, SPEC 15.4.3 rule 2)
    [InlineData("func f<q/R>(n: q/R) -> ref/i32\n    return $abort(\"no\")\nfunc call() -> ()\n    let r: ref/i32 = f(1)\n")]
    // res-own-make-v (q is ref; the call opens for T)
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc f<q/R, T>(n: q/R, t: T) -> (ref/i32, T)\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32) -> ()\n    let r: (ref/i32, i64) = f(x, make())\n")]
    // r6-ref-slot (the pair's Type argument read through another input `q/V`; T waits for make())
    [InlineData("func make<U>() -> U => $abort(\"no value\")\nfunc h<s/Q, q/R, T, V>(m: s/Q, n: q/R, value: T, other: q/V) -> (q/V, s/T)\n    s is owner\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32, y: ref/i64) -> ()\n    let v: (ref/i64, i32) = h(1, x, make(), y)\n")]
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
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g2(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q>\n    origin q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    let t = g2(.None, p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // rk1i (two independent declared relations, the callee's clause and its result Type's, coincide after substitution: each its row; F's J2 ruling 27 (i))
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gr(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q>\n    origin q outlives static\n    return .None\nfunc k(p: ref/i32) -> i32\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n", "UnprovenOriginRelation_Kd@p)")]
    // dc1i
    [InlineData("func g(x: Option<ref/i32 during q>, y: ref/i32 during q) -> i32\n    origin q outlives static\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // fr1i
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g1(x: Option<T during q>, y: Option<ref/i32 during q>) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    let f = g1\n    return f(.None, .Some(v@ref))\n", "UnsatisfiedOriginRelation_Kd@.None, .Some(v@ref))")]
    // fr2i
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    let f = g\n    return f(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // w166 (R7-O1 b1; the Middle's ruling of 2026-11-19): fr2i's direct-call twin, one record, the call's row at `.None`; a value call
    // follows the direct call's rule (J2, SlotSolution.OpenWaited), so `.None` is completed over the call's region and T's clause is the
    // call's row alone (fail-before on 002d32cb0: fr2i gave a second record, Binding's UnprovenConstraint_Kd at `.None`).
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g(.None, p)\n", "UnprovenOriginRelation_Kd@p)")]
    // n4gv, n4gw (R7-O1 b1, the Front's N4): a generic callee's value call opens Origin parameters only, its Type slots fixed at the
    // callee's reference (SPEC 10.8; SlotSolution.OpenWaited's FixedSlot). n4gv: fr2i over a generic callee, the same one record; n4gw
    // (valid): V is `ref/i32 during static` at the reference, so the result returned for static holds, where an opened V would meet its
    // Origin with the call's region.
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gv<V>(x: Option<T during q>, y: ref/i32 during q, v: V) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    let f = gv<i32>\n    return f(.None, p, 1)\n", "UnprovenOriginRelation_Kd@p, 1)")]
    [InlineData("func gw<V>(x: Option<V>, y: V, z: ref/i32 during q) -> V => y@move\nfunc k(p: ref/i32 during static, r: ref/i32) -> ref/i32 during static\n    let f = gw<ref/i32 during static>\n    return f(.None, p, r)\n", "")]
    // rf5
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return g(.None, v@ref)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // rf6
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    var a = p\n    return g(.None, a)\n", "UnprovenOriginRelation_Kd@a)")]
    // rf11
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>, y: Option<ref/i32 during q>) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return g0(.None, .Some(v@ref))\n", "UnsatisfiedOriginRelation_Kd@v@ref))")]
    // rf12
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g0(x: Option<T during q>, y: Option<ref/i32 during q>) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n    return g0(.None, .Some(p))\n", "UnprovenOriginRelation_Kd@p))")]
    // ko2i
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use(q: ref/i32) -> i32\n    return keepO(.Some(q), one())\n", "UnprovenOriginRelation_Kd@q), one())")]
    // A construction: one value for the fixed-binding re-check (D1, D2), the owner Type's declared relation as the call's row (D3b) or the proof's, the owner's Constraints (D4).
    // gco1i
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc g(q: ref/i32) -> i32\n    let x = Go.init(q, .Some(q))\n    return 0\n", "UnprovenConstraint_Kd@Go.init(q, .Some(q))")] // gco1i: the construction judges the Type it inferred; `let x` and `x` carry it, so their restating records go (G1278-A, Q13; F's G1278-3)
    // gco2i
    [InlineData("struct Go<T>\n    T is Owned\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc g(q: ref/i32) -> i32\n    let x = Go.init(one(), .Some(q))\n    return 0\n", "UnprovenOriginRelation_Kd@q))")]
    // rc1i
    [InlineData("struct T3 {a}\n    origin a outlives static\n    public let o: Option<ref/i32 during a>\n    public init(o: Option<ref/i32 during a>) => self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T3.init(o: .Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")]
    // rc2i
    [InlineData("struct T3 {a}\n    origin a outlives static\n    public let o: Option<ref/i32 during a>\n    public init(o: Option<ref/i32 during a>) => self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = T3.init(o: .Some(p))\n    return 0\n", "UnprovenOriginRelation_Kd@p))")]
    // rc3i
    [InlineData("struct T4 {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public let o: Option<ref/i32 during a>\n    public init(x: ref/i32 during a, o: Option<ref/i32 during a>)\n        self.x = x\n        self.o = o\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T4.init(x: st(), o: .Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")] // One record (R7-O1 H: the twin went with Binding's).
    // rf1, rf2, rf8, ec1i: the Type's clause over a local's Borrow or a `var`'s region is the construction's row, judged by A5 with the
    // body's rows (SPEC 15.6.1, 15.6.5; DECISIONS R7-M318): its record replaces the formation proof's UnprovenConstraint_Kd, once (rf8).
    // rf3's ends are fixed in the body, so the proof keeps it.
    // rf1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc k() -> i32\n    let v: i32 = 5\n    let t = T.init(x: v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // rf2
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let t = T.init(x: a)\n    return 0\n", "UnprovenOriginRelation_Kd@a)")]
    // rf3
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    let t = T.init(x: p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // rf8
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let o = Option.Some(T.init(x: a))\n    return 0\n", "UnprovenOriginRelation_Kd@a))")]
    // ec1i
    [InlineData("enum E2 {a}\n    origin a outlives static\n    One(ref/i32 during a)\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let e = E2.One(v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // ec2i
    [InlineData("enum E3 {a}\n    origin a outlives static\n    Two(Option<ref/i32 during a>)\n\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let e = E3.Two(.Some(v@ref))\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref))")] // One record (R7-O1 H: the twin went with Binding's).
    // The solve of the callee's other variables (D1's Origin half): a clause that bounds another variable through the waited one (reading RF7), an invariant end, an equality, an associate.
    // as2i
    [InlineData("func f2(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> i32\n    origin q outlives c\n    return 0\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    return f2(.None, p, ud)\n", "UnprovenOriginRelation_Kd@.None, p, ud)")]
    // as3i
    [InlineData("contract C\n    associate Item(a, b)\n        origin a outlives b\nstruct S\n    Self is C\n    associate C.Item(a, b) is i32\nfunc f3(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> S.Item(q, c)\n    origin q outlives c\n    return 42\nfunc k(p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    let r = f3(.None, p, ud)\n    return 0\n", "UnprovenOriginRelation_Kd@.None, p, ud)")]
    // t6i: one failure, `w outlives d`, recorded once at `.Some(w)` (the clause row `(p and q) outlives d`, whole for MeetNode, R7-O1 H's
    // F-H-13); its second record at `w` went with PLAN G1921 (a dependent record of one failure, DECISIONS Q13). t7i: one failure,
    // `w outlives (d and p)`, recorded once at the returned call (its records at `.Some(w)` and `w` went with PLAN G1921).
    [InlineData("func f2(x: Option<ref/i32 during q>, y: ref/i32 during q, z: uniq/(ref/i32 during c)) -> i32\n    origin q outlives c\n    return 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, ud: uniq/(ref/i32 during d)) -> i32\n    origin p outlives d\n    return f2(.Some(w), p, ud)\n", "UnprovenOriginRelation_Kd@.Some(w), p, ud)")]
    // t7i
    [InlineData("func f7(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> ref/i32 during c\n    origin q outlives c\n    $abort(\"no\")\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32) -> ref/i32 during (d and p)\n    return f7(.Some(w), p, d)\n", "UnprovenOriginRelation_Kd@f7(.Some(w), p, d)")]
    // Two waited variables on an `outlives` cycle through variables not opened (PLAN G1801 (13); R7-M266): each reads the other's
    // value in turn, and its own region, come back through the cycle, is read at its kept E (OriginInference.Open), so SPEC's record
    // at `v` (`t` here) stands, alone: the call records at `.Some(w2)` and the waiting parts, which SPEC does not give, went with R7-M266
    // and PLAN G1921 (adv4-cyc3n -2, adv3-cyc3 and adv4-share -1 each: one failure, one record; DECISIONS Q13).
    // adv3-cyc3
    [InlineData("func f3c(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c, x2: Option<ref/i32 during u>, y2: ref/i32 during u) -> ref/i32 during u\n    origin q outlives c\n    origin c outlives u\n    origin u outlives q\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f3c(.Some(w1), p, d, .Some(w2), p)\n    let v: ref/i32 during (p and d and w2) = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // adv4-cyc3n
    [InlineData("func f4c(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c, z2: ref/i32 during e, x2: Option<ref/i32 during u>, y2: ref/i32 during u) -> ref/i32 during q\n    origin q outlives c\n    origin c outlives e\n    origin e outlives q\n    origin u outlives e\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f4c(.Some(w1), p, d, p, .Some(w2), p)\n    let v: ref/i32 during (p and d and w1) = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // adv4-share
    [InlineData("func f4s(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c, x2: Option<ref/i32 during u>, y2: ref/i32 during u) -> ref/i32 during q\n    origin q outlives c\n    origin c outlives q\n    origin u outlives c\n    origin c outlives u\n    return $abort(\"no\")\nfunc k(w1: ref/i32, w2: ref/i32, p: ref/i32, d: ref/i32) -> i32\n    let t = f4s(.Some(w1), p, d, .Some(w2), p)\n    let v: ref/i32 during (p and d and w1) = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // The region keeps its recorded bounds (D1c): Owned over the result of either half, through a local and in place.
    // cs3i
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc k(p: ref/i32) -> i32\n    let r = keep(.Some(p), p)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // rq1i
    [InlineData("func keepk(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) -> ref/i32 during k => $abort(\"no\")\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32) -> i32\n    let r = keepk(.Some(p@ref), p@ref)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // r2i
    [InlineData("func keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc needO<U>(x: U) -> i32\n    U is Owned\n    return 0\nfunc pin(x: uniq/(ref/i32 during a), y: ref/i32 during a) -> i32 => 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    var r = keep(.Some(p), p)\n    let n = pin(r@uniq, q)\n    return needO(r)\n", "UnprovenConstraint_Kd@needO(r)")]
    // rr1i
    [InlineData("func keep<T>(x: Option<T>, y: T) -> T => $abort(\"no\")\nfunc set<U>(x: uniq/U, v: U) -> i32\n    U is Owned\n    return 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    return set(keep(.Some(p), p)@uniq, q)\n", "UnprovenOriginRelation_Kd@q)")]
    // A Closure that captures the result (C2): r's call region is fixed by its `let`, so it is no call region still forming
    // (FormingCallRegion) and the Closure reads it as its value, in turn included: a record for each of its operands that fails.
    // cap7
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // cap8
    [InlineData("func keepk(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keepk(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // cap9
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // cap10
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (out: uniq/(ref/i32)) -> ()\n        out@follow = r\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // cap7d
    [InlineData("func use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = b\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap15e
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let o: Option<ref/(ref/i32)> = .Some(a@ref)\n    let r = keep(o, b@ref)\n    let g = func [r] () -> ref/i32 during b\n        return r\n    return g()@follow\n", "")] // cap15e, R7-O2 A1: valid (r's candidate (o's inner and b), each read in turn to p; O-466 (b))
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let n: i32 = 1\n    a = n@ref\n    var b = p\n    let o: Option<ref/(ref/i32)> = .Some(a@ref)\n    let r = keep(o, b@ref)\n    let g = func [r] () -> ref/i32 during b\n        return r\n    return g()@follow\n", "UnprovenOriginRelation_Kd@r")] // cap15e's invalid twin: a's candidate (p and n@ref) read in turn, n@ref does not outlive p
    // cap12
    [InlineData("func keep0(x: Option<ref/(ref/i32 during k) during c>) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r")]
    // cap12v, cap12's valid twin (G1544): k's candidate is a's region, read in turn to p, so the Closure's result holds (SPEC 15.3.6,
    // 15.6.5); the waiting part's fit is a bound recorded on k's region, which the `let` fixes, so it is no call region still forming.
    [InlineData("func keep0(x: Option<ref/(ref/i32 during k) during c>) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] () -> ref/i32 during p => r\n    return 0\n", "")]
    // g239-jo4n (G1544; jo4z's form under a let): hb's per-call input b is named only by the waiting .None and by a Never argument, so
    // it has no bound and no candidate (SPEC 15.3.6), and the Closure, checked on the assumed path (14.10.3), reads k's region as a fixed
    // Origin with no premise: Unknown at k (15.6.5).
    [InlineData("func hb(x: Option<ref/i32 during b>, b: ref/i32) -> ref/i32 during b => $abort(\"no\")\nfunc use() -> i32\n    let k = hb(.None, $abort(\"x\"))\n    let g = func () -> ref/i32 during static => k\n    return 0\n", "UnprovenOriginRelation_Kd@k")]
    // c5-pair-i (G1544 2a; the Middle's C5 twin): in the ref case the waiting fit gives q the bound b, which outlives static; in the
    // owner case `during q` binds a borrow-only slot, so q has no bound and no candidate, a local region of k's body (SPEC 15.3.6), and
    // `t outlives static` is not proven. A definition is valid only when every case is (8.15.2). The waiting fit at the local region q is
    // a row (FitsValueAt's RegionalAt, PLAN G1526 P2a), whose bound the region graph records with its Condition (t4d-j3 R1); the `let`
    // fixes q, so it is no call region still forming (FormingCallRegion) and the failing chain is its own record, as c5-pair-ws's (FCR's
    // F1 returns G1526-26's Q13 record move to the located limit).
    [InlineData("// c5-pair-i\nfunc mk<s2/U>(x: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b) -> i32\n    s is owner or ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // g1629-i1 to -i3 (PLAN G1629's gate removal; c5-pair-i's label, SPEC 8.15.2, 15.3.6, 15.6.5): a second pair binder before s
    // (x's Condition is k's binders' one numbering, InBody), a proof from the ref case's slot edge alone (o outlives r by w), and
    // two waiting parts (no every-case evidence). Where s is owner, q has no bound and no candidate, so `t outlives static` is not proven.
    [InlineData("// g1629-i1\nfunc mk<s2/U>(x: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<u/V, s/T>(v: u/V, x: s/T during b) -> i32\n    u is owner or ref\n    s is owner or ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    [InlineData("// g1629-i2\nfunc mk<s2/U>(x: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(w: ref/Option<s/T> during r, x: s/T) -> i32\n    s is owner or ref\n    origin r outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    [InlineData("// g1629-i3\nfunc mk<s2/U>(x: Option<s2/U during q>, y: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b) -> i32\n    s is owner or ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move), .None)\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // c5-pair-vs (G1544 2a r3; dev at 27ce27522e or later: UnprovenOriginRelation_Kd at `t`): x's fit at q, proven in the ref case
    // alone, is a row whose bound b the region graph records under {s} (P2a; t4d-j3 R1), and b outlives `static` by k's clause there;
    // y's records `static` in every case (SPEC 15.3.6, 8.15.2).
    [InlineData("// c5-pair-vs\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc mk<s2/U>(x: Option<s2/U during q>, y: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b) -> i32\n    s is owner or ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move), .Some(st()))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "")]
    // c5-pair-v (G1544-20; dev at d3d7f1c08: UnprovenOriginRelation_Kd at `t`): c5-pair-i's ref case alone. Every admitted case of
    // s is a borrow, so x's fit has Condition 0 and records b on q, which outlives `static` by k's clause (SPEC 15.3.6, 8.15.2).
    [InlineData("// c5-pair-v\nfunc mk<s2/U>(x: Option<s2/U during q>) -> ref/i32 during q\n    s2 is ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b) -> i32\n    s is ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "")]
    // c5-pair-ws (vs without the clause): x's unproven fit is a row, so b bounds q beside `static` and does not outlive it in the ref
    // case; the `let` fixes q, so it is no call region still forming and the failing chain is its own record (FCR's F1).
    [InlineData("// c5-pair-ws\nfunc st() -> ref/i32 during static => $abort(\"no\")\nfunc mk<s2/U>(x: Option<s2/U during q>, y: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b) -> i32\n    s is owner or ref\n    let t = mk<s/T>(.Some(x@move), .Some(st()))\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // With y a `static` parameter: c5-pair-vw's clause proves x's ref-case fit; c5-pair-w and c5-pair-wr (`s is ref` alone) leave it a
    // row, so b bounds q beside `static`: the failing chain's own record, as c5-pair-ws's.
    // c5-pair-vw
    [InlineData("// c5-pair-vw\nfunc mk<s2/U>(x: Option<s2/U during q>, y: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b, p: ref/i32 during static) -> i32\n    s is owner or ref\n    origin b outlives static\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "")]
    // c5-pair-w
    [InlineData("// c5-pair-w\nfunc mk<s2/U>(x: Option<s2/U during q>, y: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b, p: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // c5-pair-wr; with the owned atom (PLAN G2134; o757 ruling 9.2, an added genuine record on a rejected program) t also carries s/T's
    // omitted Origin, which nothing proves to outlive static: its own record at t.
    [InlineData("// c5-pair-wr\nfunc mk<s2/U>(x: Option<s2/U during q>, y: ref/i32 during q) -> ref/i32 during q\n    s2 is ref\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during b, p: ref/i32 during static) -> i32\n    s is ref\n    let t = mk<s/T>(.Some(x@move), p)\n    let g = func () -> ref/i32 during static => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t|UnprovenOriginRelation_Kd@t")]
    // Two overloads (10.1 Unknown applicability, 10.4): the selected candidate shows at `let z: i32 = r`.
    // tr1i
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q) -> i32 => 0\nfunc g(x: Option<T during q>, y: ref/i32 during q, n: i32 = 0) -> bool => true\nfunc k(p: ref/i32) -> i32\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n", "UnprovenOriginRelation_Kd@p)")]
    // tr4i
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc g(x: Option<T during q>, y: ref/i32 during q, n: i32 = 0) -> i32 => 0\nfunc g(x: Option<T during q>, y: ref/i32 during q, m: bool = false) -> bool => true\nfunc k(p: ref/i32) -> i32\n    origin p outlives static\n    let r = g(.None, p)\n    let z: i32 = r\n    return z\n", "AmbiguousBinding_Kd@g(.None, p)")]
    // A call's result Type's declared relation over the call's region (revision 3): the result row at the call, which every derived place (a later call, a pattern, a field, a returned value, a default) rests on.
    // c3e1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mk(.None, v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // c3e2
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    var a = p\n    let t = mk(.None, a)\n    return 0\n", "UnprovenOriginRelation_Kd@a)")]
    // c3e3
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk(.None, p)\n    return 0\n", "UnprovenOriginRelation_Kd@p)")]
    // c3e4
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc keep<V>(x: Option<V>, y: V) -> V => y@move\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk(.None, keep(.None, p))\n    return 0\n", "UnprovenOriginRelation_Kd@keep(.None, p))")]
    // c3b3: the result's clause bounds the call's solve (SPEC 15.3.6, 15.6.4 step 3; PLAN G990's D2, DECISIONS R7-M318), so the call is
    // well formed and the argument `p`, which must outlive `static`, has the record: T's clause fixes q at `static` (SPEC 15.3.6,
    // O-835 (A)), so q does not open.
    // c3b3
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk3(x: Option<ref/i32 during q>) -> T during q => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    let t = mk3(.Some(p))\n    return 0\n", "UnprovenOriginRelation_Kd@p))")]
    // c3t1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mkt<U>(x: Option<ref/U during q>, y: ref/U during q) -> T during q => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mkt(.None, v@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // c3p1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mkp(x: Option<ref/i32 during q>, y: ref/i32 during q, t: T during static) -> T during q => t@move\nfunc k(t0: T during static) -> i32\n    let v: i32 = 5\n    let t = mkp(.None, v@ref, t0@move)\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref, t0@move)")]
    // c3u1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc use1(t: T during s) -> i32 => 0\nfunc k() -> i32\n    let v: i32 = 5\n    let t = mk(.None, v@ref)\n    return use1(t@move)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // d4e1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gr(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q> => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    return match gr(.None, v@ref)\n        .Some(_) => 0\n        .None => 1\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // d4e3
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gr(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Option<T during q> => $abort(\"no\")\nfunc k(p: ref/i32) -> i32\n    return match gr(.None, p)\n        .Some(_) => 0\n        .None => 1\n", "UnprovenOriginRelation_Kd@p)")]
    // ff2b
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nstruct S2 {b}\n    origin b outlives static\n    public let t: Option<T during b>\n    public init(t: Option<T during b>) => self.t = t@move\nfunc mks(x: Option<ref/i32 during q>, y: ref/i32 during q) -> S2 during q => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let s = mks(.None, v@ref)\n    let o = s.t@ref\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // ff1b: S2's Field condition `b outlives static` is S2's formation (SPEC 15.3.2, 15.3.3; O-757 (A)), so the declaration's records leave
    // for its use: the call's result `S2 during q`, q at the local v, is unsatisfied at its argument, as ff2b's (o757 ruling 9.1, group A, counted).
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nstruct S2 {b}\n    public let t: Option<T during b>\n    public init(t: Option<T during b>) => self.t = t@move\nfunc mks(x: Option<ref/i32 during q>, y: ref/i32 during q) -> S2 during q => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let s = mks(.None, v@ref)\n    let o = s.t@ref\n    return 0\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // cc1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc mk(x: Option<ref/i32 during q>, y: ref/i32 during q) -> T during q => $abort(\"no\")\nfunc k() -> i32\n    let v: i32 = 5\n    let r = v@ref\n    let f = func [r] () -> i32\n        let t = mk(.None, r)\n        return 0\n    return f()\n", "UnprovenOriginRelation_Kd@r)")]
    // da1
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\nfunc gd(y: ref/i32 during q, x: Option<T during q> = .None) -> i32\n    return 0\nfunc k() -> i32\n    let v: i32 = 5\n    return gd(v@ref)\n", "UnsatisfiedOriginRelation_Kd@v@ref)")]
    // The Middle's W-249 A5 oracle row (`g216a-oracle` s11w_bare_someshort), valid: the waited `c` takes the meet of the two inputs,
    // the local `short`'s region, and nothing escapes it (SPEC 15.3.6; the owner's O-362 (a)); J2 accepts it (dev before J2:
    // UnsatisfiedOriginRelation_Kd twice). PLAN G962 moved cl2 (an anonymous callee) to ResultPremiseTest's
    // ANestedResultIsJudgedWhereItIsWritten: its rule is the written result's formation, not the call's.
    // s11w_bare_someshort
    [InlineData("func sw<T>(x: Option<uniq/T during c>, y: uniq/T during c) => ()\nfunc bad(p: uniq/i32, c: bool, d: bool) -> i32\n    var short = 2\n    sw(.Some(short@uniq), p)\n    return 0\n", "")]
    // The same reading where a bound fails: one Closure level deeper than cap7 (q4, cap7's two records), cap7's `var` twin (cap7var: a
    // `var` candidate names keep's call region, which its call fixes (PLAN G1921), so a second UnprovenOriginRelation_Kd at the same place
    // takes J2's located limit there: a limit replaced by a Language record on an invalid program, counted, DECISIONS Q13) and the cycles'
    // invalid twins (s1i-s3i), each record naming the value's failing operand.
    // q4
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        let s = r\n        let h = func [s] (q: ref/i32) -> ref/i32 during q\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s|UnprovenOriginRelation_Kd@s")]
    // q4 with `var s`, `var r` or both (R7-O2 A1): h carries S, whose candidate R it carries in turn, read where a reader asks
    // (CarriedRegion's walk). With `let r` (q4vs) R's value names keep's region, fixed by that `let`, so q4's two records; with `var r`
    // (q4vr, q4vv) R's candidate names keep's call region, which its call fixes (PLAN G1921), so a second record at the same place takes
    // J2's located limit there (DECISIONS Q13).
    // q4vs
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        var s = r\n        let h = func [s] (q: ref/i32) -> ref/i32 during q\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s|UnprovenOriginRelation_Kd@s")]
    // q4vr
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        let s = r\n        let h = func [s] (q: ref/i32) -> ref/i32 during q\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s|UnprovenOriginRelation_Kd@s")]
    // q4vv
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] () -> i32\n        var s = r\n        let h = func [s] (q: ref/i32) -> ref/i32 during q\n            return s\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@s|UnprovenOriginRelation_Kd@s")]
    // cap7var
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var r = keep(.Some(a@ref), b@ref)\n    let g = func [r] (q: ref/i32) -> ref/i32 during q\n        return r\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // s1i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let c = q\n    let g = func [a, c] () -> i32\n        var b = a\n        b = c\n        let h = func [b] () -> ref/i32 during a => b\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@b")]
    // s2i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var r = p\n    let g = func [r] () -> i32\n        var b = r\n        let h = func [b] () -> ref/i32 during q => b\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@b")]
    // s3i
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    var x = p\n    var w = x\n    x = w\n    let h = func [x] () -> ref/i32 during q => x\n    return 0\n", "UnprovenOriginRelation_Kd@x")]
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
    [InlineData("func h(x: Option<ref/i32 during static>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    return h(.Some(c), b)\n", "UnprovenOriginRelation_Kd@c), b)")]
    // jc1i
    [InlineData("func h(x: Option<uniq/(ref/i32 during b) during u>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: uniq/(ref/i32 during p) during r) -> i32\n    return h(.Some(c@move), b)\n", "UnprovenOriginRelation_Kd@c@move), b)")]
    // jc1w
    [InlineData("func k(b: ref/i32, c: ref/i32, e: ref/i32) -> i32\n    origin b outlives c\n    func h(x: Option<ref/i32 during bb>, bb: ref/i32) -> i32\n        origin bb outlives c\n        return 0\n    return h(.Some(e), b)\n", "UnprovenOriginRelation_Kd@.Some(e), b)")]
    // jc1f
    [InlineData("func h(x: Option<(ref/i32 during b) -> i32>, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(.Some(cl@move), b)\n", "UnprovenOriginContract_Kd@cl@move), b)")]
    // PLAN G2043 (class 1): a Closure over the result reads the region's recorded bounds, the completed argument's own borrow among them
    // (SPEC 15.3.6, 15.6.1; DECISIONS R7-M327).
    // ref-clo-i (accepted before)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eP(x: Option<ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    let r = eP(.Some(h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // second-clo-i (accepted before)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eS(y: ref/i32 during c, x: Option<ref/D during c>) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    let r = eS(k, .Some(h))\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // uniq-clo-i (accepted before)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eU(x: Option<uniq/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: uniq/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    let r = eU(.Some(h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // twod-clo-i (accepted before)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nenum Two<T, W>\n    Both(T, W)\n    Neither\nfunc e2d(x: Two<ref/D during c, ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    let r = e2d(.Both(h, h), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // nest-clo-i (accepted before)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eN(x: Option<Option<ref/D during c>>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    let r = eN(.Some(.Some(h)), k)\n    let g = func [r] () -> ref/i32 during k => r\n    return g()\n", "UnprovenOriginRelation_Kd@r")]
    // xtw-3-i (accepted before: g outlives k is missing)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tw(x: Option<ref/D during c>, z: Option<ref/D during d>, y: ref/i32 during c, w: ref/i32 during d) -> ref/i32 during d\n    origin c outlives d\n    return w\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref/i32 during k\n    origin h.s outlives k\n    origin g.s outlives k\n    origin h outlives k\n    let r = tw(.Some(h), .Some(g), k, k)\n    let g9 = func [r] () -> ref/i32 during k => r\n    return g9()\n", "UnprovenOriginRelation_Kd@r")]
    // xtwo-2-i (accepted before: h outlives k is missing)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eP(x: Option<ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32, g: ref/D, b: bool) -> ref/i32 during k\n    origin h.s outlives k\n    origin g.s outlives k\n    origin g outlives k\n    let r = eP(.Some(h), eP(.Some(g), k))\n    let g9 = func [r] () -> ref/i32 during k => r\n    return g9()\n", "UnprovenOriginRelation_Kd@r")]
    // ref-ret-i (the first run's solution judged against the last one's gave a third record before: -1)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc eP(x: Option<ref/D during c>, y: ref/i32 during c) -> ref/i32 during c => y\nfunc f(h: ref/D, k: ref/i32) -> ref/i32 during k\n    origin h.s outlives k\n    return eP(.Some(h), k)\n", "UnprovenOriginRelation_Kd@eP(.Some(h), k)")]
    // A region opened for its case limits is fixed after the call's last relation, so a clause bounds it as any other (SPEC 15.3.6, 8.15.2;
    // PLAN G2043; DECISIONS R7-M327).
    // ltwo-refd-lim-clo-i (h outlives p is missing: the clause gives c the payload's own borrow, and its inner slot's region, one record each)
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc cv<s2/U>(x: Option<ref/D during v>, y: s2/U during c, y2: s2/U during d, w: ref/i32 during c, e: ref/i32 during d) -> ref/i32 during c\n    s2 is owner or ref\n    origin v outlives c\n    origin v outlives d\n    return $abort(\"no\")\nfunc k<s/T>(h: ref/D, z: s/i32 during m, z2: s/i32 during m2, p: ref/i32, e: ref/i32) -> ref/i32 during p\n    s is owner or ref\n    origin m outlives p\n    origin m2 outlives p\n    origin e outlives p\n    let r = cv<s/i32>(.Some(h), z@move, z2@move, p, e)\n    let g = func [r] () -> ref/i32 during p => r\n    return g()\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@r")]
    // f4-ncase-i (m bounds t only where s is a borrow, so n need not outlive t in the other case)
    [InlineData("func g7<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g7<s/i32>(.Some(p), z@move, d)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // The invalid twins of PLAN G441's rows: the region keeps every bound, and the record stands at the use that fails.
    // op-prem-i (q outlives e is missing)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q, z: ref/(ref/i32 during s) during e) -> Option<ref/(ref/i32 during s) during e>\n    return f(a, .Some(b))\n", "UnprovenOriginRelation_Kd@f(a, .Some(b))")]
    // op-let-i (the same, at the region's use)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q, z: ref/(ref/i32 during s) during e) -> Option<ref/(ref/i32 during s) during e>\n    let r = f(a, .Some(b))\n    return r\n", "UnprovenOriginRelation_Kd@r")]
    // op-clause-i (b1 outlives q is missing)
    [InlineData("func h(t: ref/i32 during m, x: Option<ref/i32 during k>) -> Option<ref/i32 during k>\n    origin m outlives k\n    return x\nfunc use(a: ref/i32 during a1, b: ref/i32 during b1, z: ref/i32 during q) -> Option<ref/i32 during q>\n    origin a1 outlives q\n    return h(a, .Some(b))\n", "UnprovenOriginRelation_Kd@h(a, .Some(b))")]
    // op-clause2-i (a1 outlives q is missing: the clause's bound stays)
    [InlineData("func h(t: ref/i32 during m, x: Option<ref/i32 during k>) -> Option<ref/i32 during k>\n    origin m outlives k\n    return x\nfunc use(a: ref/i32 during a1, b: ref/i32 during q) -> Option<ref/i32 during q>\n    return h(a, .Some(b))\n", "UnprovenOriginRelation_Kd@h(a, .Some(b))")]
    // op-value-i (q outlives e is missing)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s) during q, z: ref/(ref/i32 during s) during e) -> Option<ref/(ref/i32 during s) during e>\n    let v = f<ref/i32 during s>\n    return v(a, .Some(b))\n", "UnprovenOriginRelation_Kd@v(a, .Some(b))")]
    // op-pair-i (o outlives q is missing, in the ref case)
    [InlineData("func g<T>(t: ref/T, x: Option<ref/T during k>, y: Option<ref/i32 during k>) -> Option<ref/i32 during k> => y\nfunc use<t/T>(a: ref/(t/T during o), c: ref/i32 during q) -> Option<ref/i32 during q>\n    t is owner or ref\n    T is Owned\n    return g(a, .None, .Some(c))\n", "UnprovenOriginRelation_Kd@g(a, .None, .Some(c)")]
    // op-slot-i (s2 outlives e is missing, through T's region)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc use(a: ref/(ref/i32 during s), b: ref/(ref/i32 during s2) during q, z: ref/(ref/i32 during e) during g) -> Option<ref/(ref/i32 during e) during g>\n    origin s outlives e\n    origin q outlives g\n    return f(a, .Some(b))\n", "UnprovenOriginRelation_Kd@f(a, .Some(b))")]
    // op-loan-i (v is written while r, its Borrow through k, lives)
    [InlineData("func f<T>(t: ref/T, x: Option<ref/T during k>) -> Option<ref/T during k> => x\nfunc keep<T>(x: Option<T>) -> i32 => 0\nfunc use(a: ref/(ref/i32 during s)) -> i32\n    var v = a@follow\n    let w = v\n    let r = f(a, .Some(v@ref))\n    v = w\n    return keep(r)\n", "ComparisonLoanConflict_Kd@v = w")]
    // op-evid-i (k written by an invariant position is fixed there, so it does not open)
    [InlineData("func f<T>(t: ref/T, w: uniq/Option<ref/T during k>, x: Option<ref/T during k>) -> i32 => 0\nfunc use(a: ref/(ref/i32 during s), w: uniq/Option<ref/(ref/i32 during s) during q>, b: ref/(ref/i32 during s) during e) -> i32\n    return f(a, w, .Some(b))\n", "UnprovenOriginRelation_Kd@b))")]
    // The invalid twins of PLAN G2758's rows. A result completed from a pair's outer Origin `o` is x's Origin at the call, which does not
    // outlive `static` (SPEC 15.4.3 rule 1, 15.6.5).
    // res-ref-short-i
    [InlineData("func f<q/R>(n: q/R) -> ref/i32\n    q is ref\n    return $abort(\"no\")\nfunc call(x: ref/i32) -> ref/i32 during static\n    let r: ref/i32 during static = f(x)\n    return r\n", "UnprovenOriginRelation_Kd@f(x)")]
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
    // region with no candidate does. Before, jw's q read m alone there, and `n outlives m` was Unknown (w-chain-v; j0 over two waiting
    // inputs, w-chain0-v; through a pair layer, w2-chain-v; the call nested in the argument, wc-direct-v). A case where p1's q has a value
    // keeps its record (w-chain-i: where s is owner and u is ref, t is o), and a nested body reads p1's q as a fixed Origin with no premise
    // (15.6.5's Closure sentence; earlierLetInClosure): wc-clo-i, and rv-clo-let-i, where t on the left needs `p1's q outlives n` in the
    // Closure (accepted before: jw's q read m alone there, which `m outlives n` proved).
    [Theory]
    [InlineData("w-chain-v", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("w-chain0-v", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc j0(x: Option<ref/i32 during q>, y: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<u/V>(p: ref/i32, y: u/i32 during o, n: ref/i32) -> i32\n    u is owner or ref\n    origin n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = j0(.Some(p), .Some(a))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("w2-chain-v", "func pw<s1/U1>(a: Option<s1/U1 during q>) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives o\n    let a = pw<u/i32>(.Some(y@move))\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("wc-direct-v", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives o\n    let t = jw<s/i32>(.Some(p1<u/i32>(y@move)), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("w-chain-i", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives m\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    // G2760 (F's ruling, K 12-21 17:33): since the RS land chain met c1b-3 (W-623), a Closure's or nested body's chain at a `let` region
    // whose value differs by Semantics case is the located Unsupported_Kd (view row 6, R7-M500/R7-M508) where this row's record was
    // UnprovenOriginRelation_Kd; RS-7f c2 (G2760's per-case reading) brings the Language record back.
    [InlineData("wc-clo-i", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives o\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let d = func [t] (v: ref/i32 during n) -> i32\n        let w: ref/i32 during t = v\n        return 0\n    return 0\n", "Unsupported_Kd: let w: ref/i32 during t = v")]
    [InlineData("rv-clo-let-i", "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc jw<s2/U2>(x: Option<ref/i32 during q>, b: s2/U2 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is ref\n    u is owner or ref\n    origin m outlives n\n    origin o outlives n\n    let a = p1<u/i32>(y@move)\n    let t = jw<s/i32>(.Some(a), z@move)\n    let d = func [t] () -> i32\n        let w: ref/i32 during n = t\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let w: ref/i32 during n = t")]
    public void AnOpenedRegionWithNoValueInACaseOffersNoChoiceInItsOwnBody(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 8.15.2, 15.3.6, 15.6.5 (PLAN G1957 C2): a call variable whose only upper bound is a case limit (z's `m` at `s2/U`, present where s is
    // ref) opens as the call's region, fixed at its call with that bound recorded under its case, and is read in each case: where s is owner
    // t's region has no upper bound, and in the Closure that carries it it is a fixed Origin with no premise, so `n outlives t` is Unknown
    // (decl-i, its `var` twin ob-i, and decl-o-i where no case has the slot). Before, the fold took the limit itself for every case. Valid
    // twins: the fit in t's own body (decl-own-v), a binder with the slot in every case (decl-ref-v), `static` (decl-static-v), and a
    // Constraint read at the result (idown-v).
    [Theory]
    // G2760 (F's ruling, K 12-21 17:33): since the RS land chain met c1b-3 (W-623), a Closure's or nested body's chain at a `let` region
    // whose value differs by Semantics case is the located Unsupported_Kd (view row 6, R7-M500/R7-M508) where this row's record was
    // UnprovenOriginRelation_Kd; RS-7f c2 (G2760's per-case reading) brings the Language record back.
    [InlineData("decl-i", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "Unsupported_Kd: let u: ref/i32 during t = v")]
    [InlineData("ob-i", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    var t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let u: ref/i32 during t = v")]
    [InlineData("decl-o-i", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is owner\n    origin n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd: let u: ref/i32 during t = v")]
    [InlineData("decl-own-v", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g5c<s/i32>(z@move)\n    let u: ref/i32 during t = n\n    return 0\n", "")]
    [InlineData("decl-ref-v", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is ref\n    origin n outlives m\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "")]
    [InlineData("decl-static-v", "func g5c<s2/U>(y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(z: s/i32 during m) -> i32\n    s is owner or ref\n    let t = g5c<s/i32>(z@move)\n    let d = func [t] (v: ref/i32 during static) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "")]
    [InlineData("idown-v", "func idp<s2/U>(a: s2/U during q) -> s2/U during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(z: s/i32 during static) -> i32\n    s is owner or ref\n    let t = idp<s/i32>(z@move)\n    return own(t@move)\n", "")]
    // A Case construction is a call (SPEC 15.6.4, 10.8.1; PLAN G2808 piece 3, G943): its one solve opens as every call's (SolveCallOrigins),
    // its judgment records the openings and fixes its regions, so each case reads its own bounds, not one fold for every case (c1b-3's
    // F3 exemption). Where both binders are owner, t.r has no bound, so `need(m)` (Owned) is unproven (E-ab-*-O-i); where s is owner, t.r
    // is p alone, which `c outlives a` (E-pa-m-a-let-C-i, in the Closure) and `n outlives m` (g-case-i; g-caseq-i through `rd`) do not reach.
    // Valid twins: the every-case bound proven (g-case-v, g-caseq-v, E-pab-mm-p-let-C-v) or the region read in its own body
    // (E-ab-ox-b-let-L-v, -F-v); E-ab-ox-a-let-F-i keeps its record: a region its call fixed is read as its value (SPEC 15.6.5).
    [InlineData("E-ab-ox-b-let-O-i", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner\n    t is owner or ref\n    origin b outlives static\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref/i32 during t.r> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-ox-b-var-O-i", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner\n    t is owner or ref\n    origin b outlives static\n    var t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref/i32 during t.r> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-xo-a-let-O-i", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    t is owner\n    origin a outlives static\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref/i32 during t.r> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    [InlineData("E-ab-xo-a-var-O-i", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    t is owner\n    origin a outlives static\n    var t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref/i32 during t.r> = .None\n    need(m)\n    return 0\n", "UnprovenConstraint_Kd: need(m)")]
    // G2760 (F's ruling, K 12-21 17:33): since the RS land chain met c1b-3 (W-623), a Closure's or nested body's chain at a `let` region
    // whose value differs by Semantics case is the located Unsupported_Kd (view row 6, R7-M500/R7-M508) where this row's record was
    // UnprovenOriginRelation_Kd; RS-7f c2 (G2760's per-case reading) brings the Language record back.
    [InlineData("E-pa-m-a-let-C-i", "enum Both<s2/U> {r}\n    s2 is owner or uniq\n    Pair(ref/i32 during r, s2/U during r)\n    Nil\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or uniq\n    origin c outlives a\n    let t = Both<s/i32>.Pair(wp, wa@move)\n    let h = func [t@move] (z: ref/i32 during c) -> ref/i32 during t.r => z\n    return 0\n", "Unsupported_Kd: let h = func [t@move] (z: ref/i32 during c) -> ref/i32 during t.r => z")]
    [InlineData("g-case-i", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = Both<s/i32>.Pair(z@move, p)\n    let h: (ref/i32 during t.c) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-caseq-i", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc rd<s3/W>(b: ref/Both<s3/W>{v}) -> ref/i32 during v.c\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let b = Both<s/i32>.Pair(z@move, p)\n    let t = rd<s/i32>(b@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("g-case-v", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = Both<s/i32>.Pair(z@move, p)\n    let h: (ref/i32 during t.c) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("g-caseq-v", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nfunc rd<s3/W>(b: ref/Both<s3/W>{v}) -> ref/i32 during v.c\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let b = Both<s/i32>.Pair(z@move, p)\n    let t = rd<s/i32>(b@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("E-ab-ox-b-let-L-v", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner\n    t is owner or ref\n    origin b outlives c\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let m: Option<ref/i32 during t.r> = .None\n    let e: Option<ref/i32 during c> = m\n    return 0\n", "")]
    [InlineData("E-ab-ox-b-let-F-v", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner\n    t is owner or ref\n    origin c outlives b\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let e: Option<ref/i32 during t.r> = .Some(x)\n    return 0\n", "")]
    [InlineData("E-ab-ox-a-let-F-i", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or ref\n    t2 is owner or ref\n    Pair(s2/U during r, t2/V during r)\n    Nil\nfunc f<s/T, t/W>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner\n    t is owner or ref\n    origin c outlives a\n    let t = Both<s/i32, t/i32>.Pair(wa@move, wb@move)\n    let e: Option<ref/i32 during t.r> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t.r> = .Some(x)")]
    [InlineData("E-pab-mm-p-let-C-v", "enum Both<s2/U, t2/V> {r}\n    s2 is owner or uniq\n    t2 is owner or uniq\n    Pair(ref/i32 during r, s2/U during r, t2/V during r)\n    Nil\nfunc f<s/T, t/W>(wp: ref/i32 during p, wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or uniq\n    t is owner or uniq\n    origin c outlives p\n    let t = Both<s/i32, t/i32>.Pair(wp, wa@move, wb@move)\n    let h = func [t@move] (z: ref/i32 during c) -> ref/i32 during t.r => z\n    return 0\n", "")]
    // The Case's waited Origin opens as a call's, its first solve writing `(E and region)` (BU-223 D1; review C1, C3): a waiting `.Some(r)`
    // payload beside p bounds q by both, so the construction holds (wait-o-v) and the record stands at the reader that needs more
    // (wait-o-rd-i; -v with `b outlives a`); the Case nested as a payload of a generic Case keeps its own opening (nest-case-i, -v).
    [InlineData("wait-o-v", "enum E5 {q}\n    Two(Option<ref/i32 during q>, ref/i32 during q)\n    Nil\nfunc k(p: ref/i32 during a, r: ref/i32 during b) -> i32\n    let e = E5.Two(.Some(r), p)\n    return 0\n", "")]
    [InlineData("wait-o-rd-i", "enum E5 {q}\n    Two(Option<ref/i32 during q>, ref/i32 during q)\n    Nil\nfunc get(e: ref/E5{v}) -> ref/i32 during v.q => $abort(\"no\")\nfunc k(p: ref/i32 during a, r: ref/i32 during b) -> i32\n    let e = E5.Two(.Some(r), p)\n    let w: ref/i32 during a = get(e@ref)\n    return 0\n", "UnprovenOriginRelation_Kd: let w: ref/i32 during a = get(e@ref)")]
    [InlineData("wait-o-rd-v", "enum E5 {q}\n    Two(Option<ref/i32 during q>, ref/i32 during q)\n    Nil\nfunc get(e: ref/E5{v}) -> ref/i32 during v.q => $abort(\"no\")\nfunc k(p: ref/i32 during a, r: ref/i32 during b) -> i32\n    origin b outlives a\n    let e = E5.Two(.Some(r), p)\n    let w: ref/i32 during a = get(e@ref)\n    return 0\n", "")]
    [InlineData("nest-case-i", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nenum Wrap<T>\n    W(T)\n    Nada\nfunc rdw<s3/W>(w: ref/Wrap<Both<s3/W>{v}>) -> ref/i32 during v.c\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let w = Wrap.W(Both<s/i32>.Pair(z@move, p))\n    let t = rdw<s/i32>(w@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd: return h(n)")]
    [InlineData("nest-case-v", "enum Both<s2/U> {c}\n    s2 is owner or ref\n    Pair(s2/i32 during c, ref/i32 during c)\n    Nil\nfunc use1(y: ref/i32) -> i32 => 0\nenum Wrap<T>\n    W(T)\n    Nada\nfunc rdw<s3/W>(w: ref/Wrap<Both<s3/W>{v}>) -> ref/i32 during v.c\n    s3 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let w = Wrap.W(Both<s/i32>.Pair(z@move, p))\n    let t = rdw<s/i32>(w@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // J2's Type slots' half for a Case (review C2; G943): T, bound by p and named by the waiting `.Some(q)`, opens over its solution, so
    // the construction holds as the same contract as a function call does (wait-t-v; its function twin `twoT<T>` is accepted), and a
    // reader that needs more than the opened T keeps its record there, as the function twin's does (wait-t-i).
    [InlineData("wait-t-v", "enum Duo<T>\n    Two(Option<T>, T)\n    Nil\nfunc k(p: ref/i32 during a, q: ref/i32 during b) -> i32\n    let t = Duo.Two(.Some(q), p)\n    return 0\n", "")]
    [InlineData("wait-t-i", "enum Duo<T>\n    Two(Option<T>, T)\n    Nil\nfunc k(p: ref/i32 during a, q: ref/i32 during b) -> i32\n    let t = Duo.Two(.Some(q), p)\n    let u: Duo<ref/i32 during a> = t@move\n    return 0\n", "UnprovenOriginRelation_Kd: let u: Duo<ref/i32 during a> = t@move")]
    public void AVariableBoundOnlyInSomeCasesOpens(string form, string program, string records)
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
    [Theory]
    [InlineData("K-pa-x-a-let-F-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let t = join<s/i32>(wp, wa@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t> = .Some(x)")]
    [InlineData("k7-d-pa-x-a-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let t = join<s/i32>(wp, wa@move)\n    let e: ref/i32 during t = x\n    return 0\n", "UnprovenOriginRelation_Kd: let e: ref/i32 during t = x")]
    [InlineData("k7-1b-pab-s-a-F-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wb: s2/U during b0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    origin b0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, wb: s/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let t = join<s/i32>(wp, wa@move, wb@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t> = .Some(x)")]
    [InlineData("vc-pa-x-a-F-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t> = .Some(x)")]
    [InlineData("k7-mix-pa-x-a-F-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wz: ref/i32 during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, wz: ref/i32 during z, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let t = join<s/i32>(wp, wa@move, wz)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t> = .Some(x)")]
    [InlineData("rm-k1res-i", "func j2<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during a0\n    s2 is owner or ref\n    origin p0 outlives a0\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    let t = j2<s/i32>(wp, wa@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "UnprovenOriginRelation_Kd: let e: Option<ref/i32 during t> = .Some(x)")]
    [InlineData("K-pab-xx-pab-let-O-v", "func join<s2/U, t2/V>(wp: ref/i32 during p0, wa: s2/U during a0, wb: t2/V during b0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    origin b0 outlives q\n    return $abort(\"no\")\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T, t/W>(wp: ref/i32 during p, wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives static\n    origin a outlives static\n    origin b outlives static\n    let t = join<s/i32, t/i32>(wp, wa@move, wb@move)\n    let m: Option<ref/i32 during t> = .None\n    need(m)\n    return 0\n", "")]
    [InlineData("k7-1b-pab-s-pab-O-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wb: s2/U during b0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    origin b0 outlives q\n    return $abort(\"no\")\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, wb: s/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin p outlives static\n    origin a outlives static\n    origin b outlives static\n    let t = join<s/i32>(wp, wa@move, wb@move)\n    let m: Option<ref/i32 during t> = .None\n    need(m)\n    return 0\n", "")]
    [InlineData("vc-pa-x-a-F-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    origin c outlives p\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "")]
    [InlineData("k7-mix-pa-x-az-F-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wz: ref/i32 during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, wz: ref/i32 during z, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    origin c outlives z\n    let t = join<s/i32>(wp, wa@move, wz)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "")]
    [InlineData("rm-k1res-v", "func j2<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during a0\n    s2 is owner or ref\n    origin p0 outlives a0\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives p\n    let t = j2<s/i32>(wp, wa@move)\n    let e: Option<ref/i32 during t> = .Some(x)\n    return 0\n", "")]
    [InlineData("fclo-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, r: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives r\n    origin a outlives r\n    let t = join<s/i32>(wp, wa@move)\n    let cl = func [t] () -> ref/i32 during r => t\n    return 0\n", "")]
    [InlineData("fclo-u-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or uniq\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, r: ref/i32) -> i32\n    s is owner or uniq\n    origin p outlives r\n    origin a outlives r\n    let t = join<s/i32>(wp, wa@move)\n    let cl = func [t] () -> ref/i32 during r => t\n    return 0\n", "")]
    [InlineData("fclo-n-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc id1(x: ref/i32 during r1) -> ref/i32 during r1 => x\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, r: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives r\n    origin a outlives r\n    let t = id1(join<s/i32>(wp, wa@move))\n    let cl = func [t] () -> ref/i32 during r => t\n    return 0\n", "")]
    [InlineData("fclo-vc-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, r: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives r\n    origin a outlives r\n    let g = join<s/i32>\n    let t = g(wp, wa@move)\n    let cl = func [t] () -> ref/i32 during r => t\n    return 0\n", "")]
    [InlineData("d-clo-v", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a) -> ref/i32 during p\n    s is owner or ref\n    origin a outlives p\n    let t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref/i32 during p => t\n    return k()\n", "")]
    [InlineData("d-clo-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a) -> ref/i32 during p\n    s is owner or ref\n    let t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref/i32 during p => t\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during p => t")]
    [InlineData("d-ovx-i", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, h: ref/i32 during z) -> ref/i32 during z\n    s is owner or ref\n    origin p outlives z\n    let t = join<s/i32>(wp, wa@move)\n    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("d-clo-var", "func join<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    s2 is owner or ref\n    origin p0 outlives q\n    origin a0 outlives q\n    return wp\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a) -> ref/i32 during p\n    s is owner or ref\n    origin a outlives p\n    var t = join<s/i32>(wp, wa@move)\n    let k = func [t] () -> ref/i32 during p => t\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during p => t")]
    public void ACallsOwnRegionTakesPartInAnotherOnlyInTheCasesItReaches(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);
}
