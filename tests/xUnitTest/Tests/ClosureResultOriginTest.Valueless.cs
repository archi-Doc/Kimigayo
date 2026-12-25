// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a Closure's inferred result publishes for a region of its body without a value: one fixed Origin with no premise, never `static` (SPEC
// 15.8.2, 15.3.6, 15.2.3; PLAN G1982; Binding.FixedResultOrigin).
public partial class ClosureResultOriginTest
{
    // Slots for a region: Inv, invariant; C, contravariant; D, two covariant ones, a outliving b. hold asks Owned.
    private const string ValuelessSlots = "struct Inv {s}\n    public var f: Option<(ref/i32 during s) -> (ref/i32 during s)>\n    public init() => self.f = .None\n" +
        "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
        "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n" +
        "func hold<T>(x: T)\n    T is Owned\n    return\nfunc peek<T>(x: ref/T) -> i32 => 1\n";

    // Below and InvBelow: a contravariant slot that a clause of the Type puts above a covariant, or an invariant, one.
    private const string RelatedSlots = "struct Below {s, t}\n    origin s outlives t\n    public let a: Option<(ref/i32 during s) -> i32>\n    public let b: Option<ref/i32 during t>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n" +
        "struct InvBelow {s, t}\n    origin s outlives t\n    public let a: Option<(ref/i32 during s) -> i32>\n    public let b: Option<Inv during t>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n";

    // V, covariant, whose maker's result has a region without a source; run takes a maker as a Callable.
    private const string ValuelessMaker = "struct V {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mv() -> V during q => V.init()\n" +
        "func run<R, F>(f: F) -> R\n    F is Callable<() -> R>\n    return f()\n";

    // z.s, solved from its lower bounds, above the region of a `let` without a candidate, which is above t.
    private const string LetBelow = "var zk: C{z} = hz@move|let u0: Option<V{u}> = .None|let b: Option<ref/(ref/i32 during z.s) during u.s> = .None|let a: Option<ref/(ref/i32 during u.s) during t> = .None";

    // PubCell, a region v.s of a body without a bound, with the signatures and the uses of a Closure that names it (TheOriginABodysResultPublishesIsNoBoundOfItsRegions):
    // PubLow, a sibling region with the lower bound hb.s; PubVal, one with the value x.
    private const string PubCell = "var vv: Option<Inv{v}> = .None";

    private const string PubOwes = "|    origin v.s outlives hb.s";

    // v.s with one lower bound, a meet that each row ends.
    private const string PubMeet = "let ll: Option<V{l}> = .None|" + PubCell + "|let e: Option<ref/(ref/i32 during v.s) during ";

    private const string PubSig = "[vv@move] (a: uniq/(ref/i32 during v.s), c: uniq/(ref/i32 during hb.s)) -> i32";

    private const string PubCall = "var g = f@move()|var c0: ref/i32 during hb.s = x|var y1 = y|let r = g(y1@uniq, c0@uniq)|return c0";

    private const string PubNone = "let g = f@move()|return x";

    private const string PubLow = "|var uu: Option<Inv{u}> = .None|    origin u.s outlives hb.s";

    private const string PubLowSig = "[vv@move, uu@move] (a: uniq/(ref/i32 during v.s), c: uniq/(ref/i32 during hb.s), w: uniq/(ref/i32 during u.s)) -> i32";

    private const string PubVal = "|let dd: D{d} = D.init(p: .Some(x), q: .Some(x))";

    private const string PubValSig = "[vv@move, x] (a: uniq/(ref/i32 during v.s), c: uniq/(ref/i32 during hb.s), w: ref/i32 during d.a) -> i32";

    // PartBody, a body between hb.s and x; PartMaker, a Closure whose result is a Function value over a raw Borrow that it forms (AFunctionTypePartIsPublishedAsAnyOtherPart).
    private const string PartBody = "func k(z: ref/i32, x: ref/i32, y: ref/i32, hb: C) -> ref/i32 during z\n    origin x outlives hb.s\n    origin hb.s outlives z\n    let f = func [hb@move, x] ()\n        ";

    private const string PartMaker = "func id(v: ref/i32 during k) -> ref/i32 during k => v\nfunc mk(v: ref/i32 during k) -> ((ref/i32 during k) -> ref/i32 during k) => id\n" +
        "func g(x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let f = func [p] ()\n        unsafe\n            return mk((*p)@ref)\n";

    // LetHead, a caller of z that gives a Closure Borrows of a and of e (AnOwnResultsFitReadsALetRegionAsWhatItsDeclarationFixed); LetBoth returns
    // a Function value over the region of a `let` at both positions, LetOut one at the result alone.
    private const string LetHead = "func mk(v: ref/i32 during k) -> ((ref/i32 during k) -> ref/i32 during k) => func [] (y: ref/i32 during k) -> ref/i32 during k => y\n" +
        "func none(v: ref/i32 during k) -> (() -> ref/i32 during k) => $abort(\"none\")\n" +
        "func k(x: ref/i32, z0: ref/i32 during z, t: ref/i32 during a, u: ref/i32 during e, c: bool) -> ref/i32 during z\n";

    private const string LetBoth = "        return func [p@move] (y: ref/i32 during b) -> ref/i32 during b => p(y)\n    let g = f@move()\n    return g(x)\n";
    private const string LetOut = "        let p: () -> ref/i32 during b = none(b)\n        return func [p@move] () -> ref/i32 during b => p()\n    let g = f@move()\n    return g()\n";
    private const string LetBorrow = "    let f = func [t] ()\n        let b = t\n        let p: (ref/i32 during b) -> ref/i32 during b = func [] (y: ref/i32 during b) -> ref/i32 during b => y\n" + LetBoth;
    private const string LetMeet = "    let f = func [t, u, c] ()\n        let b = if c => t else => u\n        let p: (ref/i32 during b) -> ref/i32 during b = mk(b)\n" + LetBoth;
    private const string LetDay = "    let f = func [t] ()\n        let b = t\n        let p: (ref/i32 during b) -> i32 = func [] (y: ref/i32 during b) -> i32 => y@follow\n" +
        "        return func [p@move] (y: ref/i32 during b) -> i32 => p(y)\n    let g = f@move()\n";

    // ItemMaker, a body with three nested functions over its region u.s: h reads one Borrow, m an Option of one, o gives one back.
    private const string ItemMaker = "func k(y: ref/i32, n: ref/i32) -> ref/i32 during y\n    let f = func [] ()\n        let b: Option<V{u}> = .None\n" +
        "        func h(a: ref/i32 during u.s) -> i32\n            return 0\n        func m(a: Option<ref/i32 during u.s>) -> i32\n            return 0\n" +
        "        func o() -> Option<ref/i32 during u.s>\n            return .None\n";

    // A ring a0, a1, a2, one variable (SPEC 15.3.6), whose member a1 has v0's region m.s above it: the fixed Origin of mk's result.
    private const string MeetRing = "func g(p0: ref/i32)\n    origin p0 outlives static\n    let c = func (x0: ref/i32 during p0)\n        let mk = func [] () => Inv.init()\n" +
        "        let v0: Inv{m} = mk()\n        var a0 = x0\n        var a1 = x0\n        var a2 = x0\n        let e: Option<ref/(ref/i32 during m.s) during a1> = .None\n";

    // SPEC 15.3.6 ("never replaced by `static`"), 15.2.3 (M's g1982 ruling 8): no value whose Type names such a region is Owned, whatever its
    // variance (none, no; rel: two slots; inv: APerCallRegionOfOneVarianceIsSolvedAtTheCall), also through a second Closure (nest), as a Callable's result (body), in a meet with an Origin
    // equal to `static` (meet), whatever the order in which its operands are met (each member of a ring, ring-0 to ring-2; two bounds in either
    // order, two, two-rev; PLAN G2748), held in an environment (env, 7.7.4; own-cap) and with a lower end, fixed, finite or of some Semantics
    // cases alone (end, fin, case; 15.3.6, 8.15.2). Each was accepted through the `static` published before, ring-0, ring-1, two and two-rev
    // through a meet that dropped the fixed Origin in one order.
    [Theory]
    [InlineData("none-i", "func g()\n    let f = func [] ()\n        let o: Option<ref/i32> = .None\n        return o\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("rel-i", "func g()\n    let f = func [] () => D.init(p: .None, q: .None)\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("no-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("nest-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k())\n", "UnprovenConstraint_Kd: hold(k())")]
    [InlineData("meet-i", "func g(q: ref/i32)\n    origin q outlives static\n    let f = func [q] ()\n        var mm: Option<C{m}> = .None\n        let r: Option<C during (m.s and q)> = .None\n        return r@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("env-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [mm@move] () -> i32 => 0\n    let h: () -> i32 = f()\n", "UnprovenConstraint_Kd: let h: () -> i32 = f()")]
    [InlineData("ring-0-i", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a0\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("ring-1-i", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a1\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("ring-2-i", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a2\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("two-i", MeetRing + "        a0 = a1\n        a0 = a2\n        return a0\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("two-rev-i", MeetRing + "        a0 = a2\n        a0 = a1\n        return a0\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("own-cap-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let v = f()\n    let k = func [v@move] () => v@move\n    hold(k@move)\n", "UnprovenConstraint_Kd: hold(k@move)")]
    [InlineData("body-i", "func g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv during t.s> = .None\n        let b: Option<Inv during w.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during w.s> = .None\n        return (a@move, b@move)\n    hold(run(f))\n", "UnprovenConstraint_Kd: hold(run(f))")]
    [InlineData("end-i", "func g(n: ref/i32)\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during n> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("fin-i", "func g()\n    let f = func [] ()\n        let w: i32 = 1\n        let p = w@ref\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during p> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("case-i", "func g<s/T>(x: s/T during o)\n    s is owner or ref\n    let f = func [] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<s/(ref/i32 during t.s) during o> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    public void AResultWithARegionWithoutAValueIsNeverOwned(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.3.6 ("never replaced by `static`"): an Origin at `static` (q) that the body puts above a region without a candidate is no
    // value of it, so the result is not Owned at a contravariant or an invariant position (in, both, inv), over a `let` region or a raw
    // Borrow's below (raw), through one more region (hop), and for the `let` region itself (self), nor is it converted to a Function Type at `static` (fn,
    // blind I .88, set 1225-m-xh); an argument at `static` holds (arg), and a region that is `static` by a clause is (eq).
    [Theory]
    [InlineData("in-i", LetBelow, "func [] (y: ref/i32 during z.s) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("both-i", LetBelow, "func [] (y: ref/i32 during z.s) -> ref/i32 during z.s => y", "hold(f@move())", false)]
    [InlineData("inv-i", LetBelow, "func [] (y: uniq/(ref/i32 during z.s)) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("raw-i", "var zk: C{z} = hz@move|unsafe|    let u = (*p)@ref|    let b: Option<ref/(ref/i32 during z.s) during u> = .None|    let a: Option<ref/(ref/i32 during u) during t> = .None", "func [] (y: ref/i32 during z.s) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("hop-i", LetBelow + "|var w0: Option<V{w}> = .None|let d: Option<ref/(ref/i32 during q) during w.s> = .None|let d2: Option<ref/(ref/i32 during w.s) during z.s> = .None", "func [] (y: ref/i32 during z.s) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("self-i", "let zk: Option<C{z}> = .None", "func [] (y: ref/i32 during z.s) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("arg-v", LetBelow, "func [] (y: ref/i32 during z.s) -> i32 => 0", "return f@move()(q)", true)]
    [InlineData("fn-i", LetBelow, "func [] (y: ref/i32 during z.s) -> ref/i32 during z.s => y", "let n: (ref/i32 during static) -> ref/i32 = f@move()", false, "UnprovenOriginContract_Kd")]
    [InlineData("eq-v", "var zk: C{z} = hz@move|    origin z.s == q", "func [] (y: ref/i32 during z.s) -> i32 => 0", "hold(f@move())", true)]
    public void AStaticBoundAboveARegionWithoutACandidateIsNoValueOfIt(string form, string body, string result, string use, bool valid, string code = "UnprovenConstraint_Kd")
    {
        var head = ValuelessSlots + ValuelessMaker + "func g(hz: C, t: ref/i32, q: ref/i32, p: raw/i32) -> i32\n    origin t outlives hz.s\n    origin q outlives static\n    let f = func [hz@move, t, q, p] ()\n        ";
        var tail = "\n        let e: Option<ref/(ref/i32 during q) during z.s> = .None\n        return " + result + "\n    " + use + (valid && use[0] == 'r' ? "\n" : "\n    return 0\n") + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, head + body.Replace("|", "\n        ") + tail, valid ? string.Empty : $"{code}: {use}");
    }

    // SPEC 15.8.2, 15.3.5 (M's g1982 rulings 19, 20): the body holds with the fixed Origin at `static`, so it outlives every Origin, as `static`
    // does: a covariant slot is taken at the Origin the caller needs (one, two, nest, make, rel; ring, in a meet), any slot at `static` (st,
    // ret, fn, era, arg-st), and a clause of the Type holds wherever its shorter slot is taken (clause, at x; clause-st, stay) or the maker is handed on
    // (body), whatever lower ends the region has (end, fin, case). No argument but one at `static` is proven to outlive it, whatever lower ends
    // the argument outlives ("proving that an argument's Origin outlives each of those lower bounds does not establish that it outlives the
    // region itself"), and it is asked where it is given (clause-arg), never at the call that makes the value; a region with no bound at all
    // is a per-call Origin instead (APerCallRegionOfOneVarianceIsSolvedAtTheCall).
    [Theory]
    [InlineData("one-v", "func g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    return f()\n", "")]
    [InlineData("two-v", "func g(x: ref/i32, y: ref/i32) -> (V during x, V during y)\n    let f = func [] () => (V.init(), V.init())\n    return f()\n", "")]
    [InlineData("nest-v", "func g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    let k = func [f@move] () => f()\n    return k()\n", "")]
    [InlineData("make-v", "func make<T>(action: () -> T) -> T => action()\nfunc g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    let s = make(f)\n    let h: () -> V during x = f\n    return make(f)\n", "")]
    [InlineData("rel-v", "func g(x: ref/i32, y: ref/i32) -> (Option<ref/i32 during x>, Option<ref/i32 during y>)\n    let f = func [] () => D.init(p: .None, q: .None)\n    let d = f()\n    return (d.p, d.q)\n", "")]
    [InlineData("peek-v", "func g() -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let v = f()\n    return peek(v@ref) + peek(f()@ref)\n", "")]
    [InlineData("st-v", "func g() -> Inv during static\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("ret-v", "func g() -> Option<C during static>\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    return f()\n", "")]
    [InlineData("fn-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let h: () -> Option<C during static> = f@move\n", "")]
    [InlineData("era-v", "func g(z: ref/i32 during static) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h: (ref/i32 during static) -> i32 = f()\n    return h(z)\n", "")]
    [InlineData("arg-st-v", "func g(z: ref/i32 during static) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h = f()\n    return h(z)\n", "")]
    [InlineData("clause-v", "func g(x: ref/i32) -> Option<ref/i32 during x>\n    let f = func [] () => Below.init()\n    let v = f()\n    return v.b\n", "")]
    [InlineData("clause-st-v", "func g() -> Option<ref/i32 during static>\n    let f = func [] () => Below.init()\n    return f().b\n", "")]
    [InlineData("stay-v", "func g()\n    let f = func [] () => InvBelow.init()\n    let v = f()\n", "")]
    [InlineData("body-v", "func g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv during t.s> = .None\n        let b: Option<Inv during w.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during w.s> = .None\n        return (a@move, b@move)\n    let v = run(f)\n", "")]
    [InlineData("end-v", "func g(n: ref/i32)\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during n> = .None\n        return u@move\n    let v = f()\n", "")]
    [InlineData("fin-v", "func g() -> Option<Inv during static>\n    let f = func [] ()\n        let w: i32 = 1\n        let p = w@ref\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during p> = .None\n        return u@move\n    return f()\n", "")]
    [InlineData("case-v", "func g<s/T>(x: s/T during o)\n    s is owner or ref\n    let f = func [] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<s/(ref/i32 during t.s) during o> = .None\n        return u@move\n    let v = f()\n", "")]
    [InlineData("low-v", "func g(z: ref/i32 during static, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{l}> = .None\n        let e: Option<ref/(ref/i32 during l.s) during hy.s> = .None\n        return func [] (x: ref/i32 during l.s) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "")]
    [InlineData("ring-v", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a0\n    let k: ref/i32 during p0 = c(p0)\n", "")]
    [InlineData("clause-arg-i", "func ap(c: ref/Below{k}, r: ref/i32 during k.s) -> i32 => 1\nfunc g(x: ref/i32) -> i32\n    let f = func [] () => Below.init()\n    let v = f()\n    return ap(v@ref, x)\n", "UnprovenOriginRelation_Kd: return ap(v@ref, x)")]
    [InlineData("fown-v", "func g(a: ref/i32) -> ref/i32 during a\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "")]
    [InlineData("fown-i", "func g(a: ref/i32) -> ref/i32 during static\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "UnprovenOriginRelation_Kd: return h(a)")]
    public void TheFixedOriginOfAResultRelatesAsStaticDoes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + RelatedSlots + program + "public func main() => ()\n", records);

    // Temporary (M's g1982 rulings 22, 24, 25; removal: PLAN G1982, once PLAN G2433 and PLAN G2664 have landed): valid programs that keep the
    // record they had, or lose Owned. By SPEC 15.8.2 each call solves a region at an invariant position too (since PLAN G2772 where its positions
    // are invariant alone: APerCallRegionOfOneVarianceIsSolvedAtTheCall); with a fixed lower end n it is n (end; 15.3.6), not yet. Where the
    // positions have two variances the fit as written proves the value at `static` (mixed; PLAN G2769's per-call fit keeps that boundary). A Closure that is
    // handed on is called at the Type that its reader has, which names the fixed Origin (else: by or_make).
    // Refused in any case is a Closure that such a result gives, through which a callee stores a borrow of a, and then a write to a (keep; keep-end, with a
    // lower end): the comparison of its signature with the one asked for passes a's Loan to it (SPEC 15.6.4). mixed-i leaves the Origin of last out: that
    // region has t.s as its one bound and is read as t.s in the inner body, so the body owes nothing (blind VALID .82).
    [Theory]
    [InlineData("end-v", "func g(n: ref/i32) -> Option<Inv during n>\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during n> = .None\n        return u@move\n    return f()\n", "UnprovenOriginRelation_Kd: return f()")]
    [InlineData("else-v", "func or_make<T>(o: Option<T>, f: () -> T) -> T => match o@move\n    .Some(let v) => v@move\n    .None => f()\nfunc g(o: Option<V during static>)\n    let mk = func [] () => V.init()\n    let v = or_make(o@move, mk)\n    hold(v@move)\n", "UnprovenConstraint_Kd: hold(v@move)")]
    [InlineData("mixed-v", "func g() -> i32\n    var a: Array<i32> = [7, 8]\n    let z: i32 = 5\n    let mk = func [] ()\n        var t = mv()\n        let q0: Option<ref/i32 during t.s> = .None\n        var last: Option<ref/i32 during t.s> = q0\n        return func [var last] (w: ref/i32 during t.s) -> Option<ref/i32 during t.s>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    _ = c(a[0]@ref)\n    let r = match c(z@ref)\n        .Some(let o) => o@follow\n        .None => 0\n    return r\n", "UnsatisfiedOriginRelation_Kd: var c = mk()")]
    [InlineData("mixed-i", "func g() -> i32\n    var a: Array<i32> = [7, 8]\n    let z: i32 = 5\n    let mk = func [] ()\n        var t = mv()\n        let q0: Option<ref/i32 during t.s> = .None\n        var last: Option<ref/i32> = q0\n        return func [var last] (w: ref/i32 during t.s) -> Option<ref/i32 during t.s>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    _ = c(a[0]@ref)\n    let r = match c(z@ref)\n        .Some(let o) => o@follow\n        .None => 0\n    return r\n", "UnsatisfiedOriginRelation_Kd: var c = mk()")]
    [InlineData("keep-i", "func feed<F, A>(c: uniq/F, x: A)\n    F is Callable<uniq, (A) -> Option<A>>\n    _ = c(x@move)\nfunc g(n: ref/i32 during static)\n    let mk = func [] ()\n        var t = mv()\n        var last: Option<ref/i32 during t.s> = .None\n        return func [var last] (w: ref/i32 during t.s) -> Option<ref/i32 during t.s>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    var a: Array<i32> = [7, 8]\n    feed(c@uniq, a[0]@ref)\n    a = [1, 2, 3, 4]\n    _ = c(n)\n", "UnsatisfiedOriginRelation_Kd: var c = mk() | ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
    [InlineData("keep-end-i", "func feed<F, A>(c: uniq/F, x: A)\n    F is Callable<uniq, (A) -> Option<A>>\n    _ = c(x@move)\nfunc g(n: ref/i32 during static)\n    let l: i32 = 9\n    let m = l@ref\n    let mk = func [m] ()\n        var t = mv()\n        let e: Option<ref/(ref/i32 during t.s) during m> = .None\n        var last: Option<ref/i32 during t.s> = .None\n        return func [var last] (w: ref/i32 during t.s) -> Option<ref/i32 during t.s>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    var a: Array<i32> = [7, 8]\n    feed(c@uniq, a[0]@ref)\n    a = [1, 2, 3, 4]\n    _ = c(n)\n", "UnsatisfiedOriginRelation_Kd: var c = mk() | ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
    public void ARegionOfAResultIsNoPerCallOriginYet(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2 (the owner's O-1024 (B), O-1028 (B)), 15.6.4 step 1 (PLAN G2772; DECISIONS R7-M529): a call of the Closure solves the fixed Origin
    // where its positions in the result's Type have one variance and the per-call table admits every region it stands for (PerCallRows): at a
    // contravariant position a region with no source and no bound (ret-pc, arg-pc; arg-pre, an input whose premise names it, which is no
    // position), at an invariant one a region with no source and no lower bound (x, SPEC's emptySink; inv-if, whose local then has `static`
    // alone), and at either one with lower bounds that lead to no fixed or finite Origin, as through a `var` local's region (lead, lead-con) or a
    // `let` local's that is read as one (lead-let). A lower bound that leads to a fixed Origin keeps it fixed (low, lead-fix), a source at an
    // invariant position too (src-inv: `e5` writes rb there), and a call region with no candidate gives no Owned (inv).
    [Theory]
    [InlineData("ret-pc-v", "func g(a: ref/i32) -> Option<C during a>\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    return f()\n", "")]
    [InlineData("arg-pc-v", "func g(a: ref/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h = f()\n    return h(a)\n", "")]
    [InlineData("arg-pre-v", "func g(a: ref/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/(ref/i32 during m.s)) -> i32 => 0\n    let h = f()\n    return h(a@ref)\n", "")]
    [InlineData("x-v", "func g(x: ref/i32) -> Inv during x\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("inv-if-v", "func g(s: Inv during static, t: bool)\n    let mk = func [] () => Inv.init()\n    let v: Inv{m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("lead-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        var oo: Option<C{x}> = .None\n        let e: Option<ref/(ref/i32 during x.s) during cc> = .None\n        return func [] (q: uniq/(ref/i32 during x.s)) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "")]
    [InlineData("lead-let-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        let t = cc\n        var oo: Option<C{x}> = .None\n        let e: Option<ref/(ref/i32 during x.s) during t> = .None\n        return func [] (q: uniq/(ref/i32 during x.s)) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "")]
    [InlineData("lead-con-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        var oo: Option<C{x}> = .None\n        let e: Option<ref/(ref/i32 during x.s) during cc> = .None\n        return func [] (q: ref/i32 during x.s) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(y)\n", "")]
    [InlineData("lead-fix-i", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        let cc = y\n        var oo: Option<C{x}> = .None\n        let e: Option<ref/(ref/i32 during x.s) during n> = .None\n        return func [] (q: uniq/(ref/i32 during x.s)) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "UnprovenOriginRelation_Kd: return h(m@uniq)")]
    [InlineData("low-i", "func g(z: ref/i32, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{l}> = .None\n        let e: Option<ref/(ref/i32 during l.s) during hy.s> = .None\n        return func [] (x: ref/i32 during l.s) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "UnprovenOriginRelation_Kd: return h(z)")]
    [InlineData("inv-i", "func g()\n    let f = func [] () => Inv.init()\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("src-inv-i", "struct Dv {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(rb: ref/i32 during b, ro: ref/i32 during o) -> ref/i32 during o\n    origin b outlives o\n    let f = func [ro, rb] ()\n        let kk: Option<Dv{k}> = .None\n        let e5: Option<ref/i32 during k.s> = .Some(rb)\n        return func [] (w: uniq/(ref/i32 during k.s)) -> () => ()\n    let g = f@move()\n    var m: ref/i32 during o = ro\n    g(m@uniq)\n    return m\n", "UnprovenOriginRelation_Kd: g(m@uniq)")]
    public void APerCallRegionOfOneVarianceIsSolvedAtTheCall(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + RelatedSlots + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G2896; DECISIONS R7-M550): the fixed Origin that a body's own result publishes for its regions is no bound of them, so a
    // nested body reads a captured region without a candidate as a fixed Origin with no premise, whether the call solves the published one or not:
    // written out or returned from an invariant position (inv, ret), through a contravariant slot alone (con), as a call's region (call), at
    // several variances (sev), below a covariant result (cov), as an operand of a written meet (meet), beside a second region without a candidate
    // (two), one with a lower bound (low, cross) or one with a value (val), and in a nested literal that the result does not name (one). Each was
    // accepted through the published Origin, which outlives every Origin; inv, ret, con and call, and low and val once called, read freed storage.
    // So did a region published as a meet, from its one lower bound (x and l.s) with l.s a `let` region without a candidate (own-con, own-inv): x there
    // is part of its own value, never an upper bound of it. Valid beside them: a region that needs no relation (swap), one with a clause (clause; con-v, cov-v, meet-v), a
    // sibling with a value or a lower bound (val-own, low-own), a meet that proves the relation (own-con-v, own-inv-v), and a region that a nested
    // literal relates to another returned value (fit).
    [Theory]
    [InlineData("inv-i", PubCell, PubSig, "c@follow = a@follow", "return 0", PubCall, false)]
    [InlineData("ret-i", PubCell, "[vv@move] (a: uniq/(ref/i32 during v.s)) -> ref/i32 during hb.s", "return a@follow", "", "let g = f@move()|var y1 = y|return g(y1@uniq)", false)]
    [InlineData("con-i", PubCell + "|var cc: Option<C during v.s> = .None", "[cc@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s", "return a", "", "let g = f@move()|return g(y)", false)]
    [InlineData("call-i", "let mk = func [] () => Inv.init()|var vv: Inv{v} = mk()", PubSig, "c@follow = a@follow", "return 0", PubCall, false)]
    [InlineData("sev-i", "var vv: Option<V{v}> = .None", "[vv@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s", "return a", "", PubNone, false)]
    [InlineData("cov-i", PubCell + "|var dd: Option<V during v.s> = .None|let e: Option<ref/i32 during v.s> = .None", "[dd@move, e] (c: uniq/Option<ref/i32 during hb.s>) -> Option<ref/i32 during v.s>", "c@follow = e", "return .None", PubNone, false)]
    [InlineData("meet-i", PubCell, "[vv@move] (a: uniq/(ref/i32 during (v.s and hb.s)), c: uniq/(ref/i32 during hb.s)) -> i32", "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("two-i", PubCell + "|var uu: Option<Inv{u}> = .None", "[vv@move] (a: uniq/(ref/i32 during v.s), c: uniq/(ref/i32 during hb.s), w: uniq/(ref/i32 during u.s)) -> i32", "c@follow = a@follow", "return 0", "var g = f@move()|var c0: ref/i32 during hb.s = x|var y1 = y|var y2 = y|let r = g(y1@uniq, c0@uniq, y2@uniq)|return c0", false)]
    [InlineData("low-i", PubCell + PubLow, PubLowSig, "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("cross-i", PubCell + PubLow, PubLowSig, "w@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("val-i", PubCell + PubVal, PubValSig, "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("one-i", PubCell + "|let q = func [vv@ref] (a: ref/i32 during v.s) -> ref/i32 during hb.s => a", "[vv@move] () -> i32", "return 0", "", PubNone, false, "let q = func [vv@ref] (a: ref/i32 during v.s) -> ref/i32 during hb.s => a")]
    [InlineData("own-con-i", PubMeet + "(x and l.s)> = .None|var cc: Option<C during v.s> = .None", "[cc@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s", "return a", "", "let g = f@move()|return g(y)", false, "return a | UnprovenOriginRelation_Kd: return g(y)")]
    [InlineData("own-inv-i", PubMeet + "(x and l.s)> = .None", PubSig, "c@follow = a@follow", "return 0", PubCall, false, "c@follow = a@follow | UnprovenOriginRelation_Kd: var g = f@move()")]
    [InlineData("own-con-v", PubMeet + "(x and hb.s)> = .None|var cc: Option<C during v.s> = .None", "[cc@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s", "return a", "", "let g = f@move()|return g(x)", true)]
    [InlineData("own-inv-v", PubMeet + "(x and hb.s)> = .None", PubSig, "c@follow = a@follow", "return 0", "var g = f@move()|var c0: ref/i32 during hb.s = x|var x1 = x|let r = g(x1@uniq, c0@uniq)|return c0", true)]
    [InlineData("swap-v", PubCell, "[vv@move] (a: uniq/(ref/i32 during v.s), c: uniq/(ref/i32 during v.s)) -> i32", "c@follow = a@follow", "return 0", "let g = f@move()|var c0 = x|var x1 = x|let r = g(x1@uniq, c0@uniq)|return c0", true)]
    [InlineData("clause-v", PubCell + PubOwes, PubSig, "c@follow = a@follow", "return 0", PubNone, true)]
    [InlineData("con-v", PubCell + PubOwes + "|var cc: Option<C during v.s> = .None", "[cc@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s", "return a", "", PubNone, true)]
    [InlineData("cov-v", PubCell + PubOwes + "|var dd: Option<V during v.s> = .None|let e: Option<ref/i32 during v.s> = .None", "[dd@move, e] (c: uniq/Option<ref/i32 during hb.s>) -> Option<ref/i32 during v.s>", "c@follow = e", "return .None", PubNone, true)]
    [InlineData("meet-v", PubCell + PubOwes, "[vv@move] (a: uniq/(ref/i32 during (v.s and hb.s)), c: uniq/(ref/i32 during hb.s)) -> i32", "c@follow = a@follow", "return 0", PubNone, true)]
    [InlineData("low-own-v", PubCell + PubLow, PubLowSig, "c@follow = w@follow", "return 0", PubNone, true)]
    [InlineData("val-own-v", PubCell + PubVal, PubValSig, "c@follow = w", "return 0", PubNone, true)]
    [InlineData("fit-v", PubCell + "|var pp: Option<Inv during hb.s> = .None|let q = func [vv@ref] (a: ref/i32 during v.s) -> ref/i32 during hb.s => a|if true|    return pp@move", "", "", "", PubNone, true)]
    public void TheOriginABodysResultPublishesIsNoBoundOfItsRegions(string form, string locals, string signature, string statement, string rest, string use, bool valid, string at = "")
    {
        var literal = signature.Length == 0 ? "vv@move" : "func " + signature + "\n            " + statement + (rest.Length == 0 ? string.Empty : "\n            " + rest);
        var program = "func k(z: ref/i32, x: ref/i32, y: ref/i32, hb: C) -> ref/i32 during z\n    origin x outlives hb.s\n    origin hb.s outlives z\n    let f = func [hb@move, x] ()\n        " +
            locals.Replace("|", "\n        ") + "\n        return " + literal + "\n    " + use.Replace("|", "\n    ") + "\n";
        CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", valid ? string.Empty : "UnprovenOriginRelation_Kd: " + (at.Length == 0 ? statement : at));
    }

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G1971 (1), G1797, G2005; DECISIONS R7-M598): an inferred result publishes a Function Type part as every other part, so its
    // Type names no region of the body: one without a bound (free), one that a raw Borrow forms in the body, its result called or left (raw,
    // raw-idle), and one that a converted literal names beside an Origin of the caller (own). The fit of the returned values to that Type bounds
    // no region of the body: in leak, x beside a Function value over v.s is no upper bound of v.s, which the nested literal asks. Each but
    // raw-idle and leak ended in CheckFaulted_Kd or in the compiler's own stack; raw-idle and leak guard the rule.
    [Theory]
    [InlineData("free-v", "func g(t: ref/i32) -> i32\n    let f = func [t] ()\n        var n: ref/i32 = t\n        let p: (ref/i32 during n) -> i32 = func [] (y: ref/i32) -> i32 => 0\n        return p@move\n    let h = f@move()\n    return h(t)\n", "")]
    [InlineData("raw-v", PartMaker + "    let c = f()\n    return c(x)\n", "")]
    [InlineData("raw-idle-v", PartMaker + "    let c = f()\n    return x\n", "")]
    [InlineData("own-i", PartBody + PubCell + "\n        let t: (uniq/(ref/i32 during v.s), uniq/(ref/i32 during hb.s)) -> i32 = func " + PubSig + "\n            c@follow = a@follow\n            return 0\n        return t@move\n    var g = f@move()\n    var c0: ref/i32 during hb.s = x\n    var y1 = y\n    let r = g(y1@uniq, c0@uniq)\n    return c0\n", "UnprovenConstraint_Kd: let t: (uniq/(ref/i32 during v.s), uniq/(ref/i32 during hb.s)) -> i32 = func " + PubSig + " | UnprovenOriginRelation_Kd: c@follow = a@follow")]
    [InlineData("leak-i", PartBody + "let ll: Option<V{l}> = .None\n        " + PubCell + "\n        let e: Option<ref/(ref/i32 during v.s) during (x and l.s)> = .None\n        var cc: Option<C during v.s> = .None\n        let t: (ref/i32 during v.s) -> i32 = func [] (a: ref/i32) -> i32 => 1\n        let h = func [cc@move] (a: ref/i32 during v.s) -> ref/i32 during hb.s\n            return a\n        return (h@move, t@move)\n    var p = f@move()\n    let g = p.0@move\n    return g(y)\n", "UnprovenOriginRelation_Kd: return a | UnprovenOriginRelation_Kd: var p = f@move()")]
    public void AFunctionTypePartIsPublishedAsAnyOtherPart(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G1971 (1), G1100; DECISIONS R7-M598): the fit of a Closure's own result constrains no region of its body and
    // no use of the body follows it, so it reads the region of a `let` as the Origin that its declaration fixed, at every position of the
    // result: at a contravariant one (day), at both (both) and as the meet of two sources (meet). Each valid one was the located limit of
    // PLAN G1100. What the caller may give is unchanged (the invalid twins), and so is a Borrow of the body's own storage that leaves it (own, store).
    [Theory]
    [InlineData("day-v", LetHead + LetDay + "    let r = g(t)\n    return z0\n", "")]
    [InlineData("day-i", LetHead + LetDay + "    let r = g(x)\n    return z0\n", "UnprovenOriginRelation_Kd: let r = g(x)")]
    [InlineData("both-v", LetHead + "    origin x outlives a\n    origin a outlives z\n" + LetBorrow, "")]
    [InlineData("both-i", LetHead + "    origin a outlives z\n" + LetBorrow, "UnprovenOriginRelation_Kd: return g(x)")]
    [InlineData("meet-v", LetHead + "    origin x outlives a\n    origin x outlives e\n    origin a outlives z\n    origin e outlives z\n" + LetMeet, "")]
    [InlineData("meet-i", LetHead + "    origin x outlives a\n    origin x outlives e\n    origin e outlives z\n" + LetMeet, "UnprovenOriginRelation_Kd: return g(x)")]
    [InlineData("own-i", LetHead + "    origin a outlives z\n    let f = func [] ()\n        let one: i32 = 1\n        let b = one@ref\n" + LetOut, "UnprovenOriginContract_Kd: return func [p@move] () -> ref/i32 during b => p() | UnsatisfiedOriginRelation_Kd: return func [p@move] () -> ref/i32 during b => p()")]
    [InlineData("store-i", LetHead + "    origin a outlives z\n    let f = func [t] ()\n        let one: i32 = 1\n        var v = t\n        let b = v\n        v = one@ref\n" + LetOut, "UnsatisfiedOriginRelation_Kd: return func [p@move] () -> ref/i32 during b => p()")]
    public void AnOwnResultsFitReadsALetRegionAsWhatItsDeclarationFixed(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.3.4, 15.8.2 (PLAN G2954; DECISIONS R7-M598): a Function Item's Type does not list the Origins around its declaration, so one that a Closure returns
    // names regions of that Closure's body in its signature. A call whose relations name one is the located limit (call, held in a Tuple: tup),
    // beside every record of the program (uor); a call that leaves no such relation is none (res, none), nor is the Item alone (idle). Each limit was CheckFaulted_Kd.
    [Theory]
    [InlineData("call-lim", ItemMaker + "        return h\n    let g = f@move()\n    let r = g(y)\n    return y\n", "Unsupported_Kd: let r = g(y)")]
    [InlineData("tup-lim", ItemMaker + "        return (h, 1)\n    let g = f@move()\n    let r = g.0(y)\n    return y\n", "Unsupported_Kd: let r = g.0(y)")]
    [InlineData("uor-lim", ItemMaker + "        return h\n    let g = f@move()\n    let r = g(y)\n    return n\n", "Unsupported_Kd: let r = g(y) | UnprovenOriginRelation_Kd: return n")]
    [InlineData("none-v", ItemMaker + "        return m\n    let g = f@move()\n    let r = g(.None)\n    return y\n", "")]
    [InlineData("res-v", ItemMaker + "        return o\n    let g = f@move()\n    let r = g()\n    return y\n", "")]
    [InlineData("idle-v", ItemMaker + "        return h\n    let g = f@move()\n    return y\n", "")]
    public void ACalledItemThatLeftItsBodyIsTheLimitWhereARelationNamesItsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.4 step 1, 15.3.5, 15.3.6 (M's g1982 ruling 27): a call of the Closure solves a region that its result names at covariant
    // positions alone, as a named callee's. So it is no candidate of a local that also takes `static` data, in a join (if, match, var-if), by a
    // later store (set, first), behind a generic call (gen) or in a job's environment (job), and an argument bounds it (arg). With no such data
    // (only, call) there is no candidate at all, so nothing is Owned. A `var` local whose Type is not written names that region itself, for which an
    // inner body has no answer yet, as for a named callee's: a located limit (inner-lim; PLAN G1982), and none with the Type written (inner).
    [Theory]
    [InlineData("if-v", "func g(s: V during static, t: bool)\n    let mk = func [] () => V.init()\n    let v: V{m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("match-v", "func g(s: Option<V during static>)\n    let mk = func [] () => V.init()\n    let v: V{m} = match s@move\n        .Some(let w) => w@move\n        .None => mk()\n    hold(v@move)\n", "")]
    [InlineData("var-if-v", "func g(s: V during static, t: bool)\n    let mk = func [] () => V.init()\n    var v: V{m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("set-v", "func g(s: V during static)\n    let mk = func [] () => V.init()\n    var v: V{m} = mk()\n    v = s@move\n    hold(v@move)\n", "")]
    [InlineData("first-v", "func g(s: V during static)\n    let mk = func [] () => V.init()\n    var v: V{m} = s@move\n    v = mk()\n    hold(v@move)\n", "")]
    [InlineData("gen-v", "func pickv<T>(t: bool, x: T, y: T) -> T => if t => x@move else => y@move\nfunc g(s: V during static)\n    let mk = func [] () => V.init()\n    let v = pickv(true, s@move, mk())\n    hold(v@move)\n", "")]
    [InlineData("job-v", "func g(s: Option<Array<ref/i32 during static>>) -> () -> isize\n    let empty = func [] ()\n        let xs: Array<ref/i32> = []\n        return xs@move\n    let xs: Array<ref/i32> = match s@move\n        .Some(let v) => v@move\n        .None => empty()\n    let job: () -> isize = func [xs@move] () -> isize => xs.length\n    return job@move\n", "")]
    [InlineData("arg-v", "func g(a: ref/i32, x: ref/i32) -> ref/i32 during x\n    origin a outlives x\n    let mk = func [x] ()\n        let n: Option<ref/i32> = .None\n        return D.init(p: n, q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "")]
    [InlineData("inner-v", "func g(x: ref/i32 during a) -> ref/i32 during a\n    let mk = func [] ()\n        let e: Array<ref/i32> = []\n        return e@move\n    var r: Array<ref/i32> = mk()\n    let ks: Array<i32> = [1, 2]\n    for i in ks => r.append(x)\n    let k = func [r@move] (i: isize) -> ref/i32 during a => r[i]\n    return k(1)\n", "")]
    [InlineData("inner-lim", "func g(x: ref/i32 during a) -> ref/i32 during a\n    let mk = func [] ()\n        let e: Array<ref/i32> = []\n        return e@move\n    var r = mk()\n    let ks: Array<i32> = [1, 2]\n    for i in ks => r.append(x)\n    let k = func [r@move] (i: isize) -> ref/i32 during a => r[i]\n    return k(1)\n", "")]
    [InlineData("only-i", "func g()\n    let mk = func [] () => V.init()\n    var v: V{m} = mk()\n    hold(v@move)\n", "UnprovenConstraint_Kd: hold(v@move)")]
    [InlineData("call-i", "func g()\n    let mk = func [] () => V.init()\n    hold(mk())\n", "UnprovenConstraint_Kd: hold(mk())")]
    public void ACallSolvesTheRegionOfACovariantResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.6.4, 15.8.2 (M's g1982 ruling 27): no Loan is held at the fixed Origin, so what a callee gives back over a callback's empty result
    // keeps none of the callback's input (opt, tup), nor over one of a raw Place (raw); a callback that gives its input back does (src), in one
    // branch too (mix), and one of two that share R (two), which then is a meet that names the fixed Origin beside the input's.
    [Theory]
    [InlineData("opt-v", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "")]
    [InlineData("tup-v", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return (1, o)\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "")]
    [InlineData("src-i", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .Some(x)\n        return o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("mix-i", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R) -> R => f(x)\nfunc g(b: bool)\n    var n: i32 = 1\n    let f = func [b] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return if b => .Some(x) else => o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("raw-v", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R) -> R => f(x)\nfunc g(p: raw/i32)\n    var n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y)\n", "")]
    [InlineData("two-i", "func app<T, R>(x: ref/T during q, f: (ref/T during q) -> R, h: (ref/T during q) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return o\n    let h = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .Some(x)\n        return o\n    let y = app(n@ref, f, h)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    public void NoLoanIsHeldAtTheFixedOriginOfAResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 15.8.2 (M's g1982 ruling 19): a Closure's own signature is Owned with each of its per-call Origins at `static`, those that its
    // inferred result publishes, or names from another Closure's, with those of its inputs (own, in, in-raw, fwd, fwd2), while what it captures
    // (in-cap), what its call gives (fwd2-res) and a region of the body that makes it, which its own header names (of, of-res), are still asked.
    // A group's Field that holds such a Closure keeps its located limits (field).
    [Theory]
    [InlineData("own-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    hold(f)\n", "")]
    [InlineData("in-v", "func g()\n    let f = func [] (x: ref/i32) => (Inv.init(), V.init())\n    hold(f)\n", "")]
    [InlineData("in-raw-v", "func g()\n    let f = func [] (p: raw/i32, x: ref/i32)\n        unsafe => return (*p)@ref\n    hold(f)\n", "")]
    [InlineData("in-cap-i", "func g(n: ref/i32)\n    let f = func [n] (x: ref/i32)\n        let z = n\n        return Inv.init()\n    hold(f)\n", "UnprovenConstraint_Kd: hold(f)")]
    [InlineData("fwd-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k)\n", "")]
    [InlineData("fwd2-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j)\n", "")]
    [InlineData("fwd2-res-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j())\n", "UnprovenConstraint_Kd: hold(j())")]
    [InlineData("of-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let o = f()\n    hold(o@move)\n", "UnprovenConstraint_Kd: hold(o@move)")]
    [InlineData("of-res-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] () -> Option<C during m.s> => .None\n    let o = f()\n    hold(o@move)\n", "UnprovenConstraint_Kd: hold(o@move)")]
    public void AClosuresOwnSignatureIsOwnedWhateverItsResultPublishes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);
}
