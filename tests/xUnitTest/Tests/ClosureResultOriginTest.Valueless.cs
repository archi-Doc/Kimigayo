// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a Closure's inferred result publishes for a region of its body without a value: one fixed Origin with no premise, never `static` (SPEC
// 15.8.2, 15.3.6, 15.2.3; PLAN G1982; Binding.FixedResultOrigin).
public partial class ClosureResultOriginTest
{
    // Slots for a region: Inv, invariant; C, contravariant; D, two covariant ones, a outliving b. hold asks Owned.
    private const string ValuelessSlots = "struct Inv {origin s}\n    public var f: Option<(ref{s}/i32) -> (ref{s}/i32)>\n    public init() => self.f = .None\n" +
        "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
        "struct D {origin a, origin b}\n    Self is Copy\n    a outlives b\n    public let p: Option<ref{a}/i32>\n    public let q: Option<ref{b}/i32>\n" +
        "    public init(p: Option<ref{a}/i32>, q: Option<ref{b}/i32>)\n        self.p = p\n        self.q = q\n" +
        "func hold<T>(x: T)\n    T is Owned\n    return\nfunc peek<T>(x: ref/T) -> i32 => 1\n";

    // Below and InvBelow: a contravariant slot that a clause of the Type puts above a covariant, or an invariant, one.
    private const string RelatedSlots = "struct Below {origin s, origin t}\n    s outlives t\n    public let a: Option<(ref{s}/i32) -> i32>\n    public let b: Option<ref{t}/i32>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n" +
        "struct InvBelow {origin s, origin t}\n    s outlives t\n    public let a: Option<(ref{s}/i32) -> i32>\n    public let b: Option<Inv{t}>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n";

    // V, covariant, whose maker's result has a region without a source; run takes a maker as a Callable.
    private const string ValuelessMaker = "struct V {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc mv() -> V{origin q} => V.init()\n" +
        "func run<R, F>(f: F) -> R\n    F is Callable<() -> R>\n    return f()\n";

    // A static slot of the program that keeps a borrow of fixed data.
    private const string Shelf = "group Shelf\n    public var kept: Option<ref{static}/i32> = .None\n    public func show()\n        match Shelf.kept\n            .Some(let h) => Console.writeLine(\"\\(h@follow)\")\n" +
        "            .None => Console.writeLine(\"none\")\nfunc keep(x: Option<ref{static}/i32>) => Shelf.kept = x\n";

    private const string EmptyCell = "struct Cell<X>\n    public var x: X\n    public init(x: X) => self.x = x@move\n    public func place(self: uniq/Self) -> uniq{self}/X => self.x@uniq\n";

    private const string FixedOrNothing = Shelf + "group Fixed\n    public let limit: i32 = 41\npublic func main()\n    let s = Fixed.limit@ref\n    let find = func [s] (on: bool)\n        let nothing: Option<ref/i32> = .None\n" +
        "        if not on\n            return nothing\n        return .Some(s)\n    keep(find(true))\n    Shelf.show()\n    keep(find(false))\n    Shelf.show()\n";

    // z, solved from its lower bounds, above the region of a `let` without a candidate, which is above t.
    private const string LetBelow = "var zk: C{origin z} = hz@move|let u0: Option<V{origin u}> = .None|let b: Option<ref{u}/ref{z}/i32> = .None|let a: Option<ref{t}/ref{u}/i32> = .None";

    // PubCell, a region v of a body without a bound, with the signatures and the uses of a Closure that names it (TheOriginABodysResultPublishesIsNoBoundOfItsRegions):
    // PubLow, a sibling region with the lower bound hb.s; PubVal, one with the value x.
    private const string PubCell = "var vv: Option<Inv{origin v}> = .None";

    private const string PubOwes = "|let ow: Option<ref{hb.s}/ref{v}/i32> = .None";

    // v with one lower bound, a meet that each row ends.
    private const string PubMeet = "let ll: Option<V{origin l}> = .None|" + PubCell + "|let e: Option<ref{";

    private const string PubSig = "[vv@move] (a: uniq/ref{v}/i32, c: uniq/ref{hb.s}/i32) -> i32";

    private const string PubCall = "var g = f@move()|var c0: ref{hb.s}/i32 = x|var y1 = y|let r = g(y1@uniq, c0@uniq)|return c0";

    private const string PubNone = "let g = f@move()|return x";

    private const string PubLow = "|var uu: Option<Inv{origin u}> = .None|let ow: Option<ref{hb.s}/ref{u}/i32> = .None";

    private const string PubLowSig = "[vv@move, uu@move] (a: uniq/ref{v}/i32, c: uniq/ref{hb.s}/i32, w: uniq/ref{u}/i32) -> i32";

    private const string PubVal = "|let dd: D{a: origin dA, b: origin dB} = D.init(p: .Some(x), q: .Some(x))";

    private const string PubValSig = "[vv@move, x] (a: uniq/ref{v}/i32, c: uniq/ref{hb.s}/i32, w: ref{dA}/i32) -> i32";

    // PartBody, a body between hb.s and x; PartMaker, a Closure whose result is a Function value over a raw Borrow that it forms (AFunctionTypePartIsPublishedAsAnyOtherPart).
    private const string PartBody = "func k(z: ref/i32, x: ref/i32, y: ref/i32, hb: C) -> ref{z}/i32\n    x outlives hb.s\n    hb.s outlives z\n    let f = func [hb@move, x] ()\n        ";

    private const string PartMaker = "func id(v: ref{origin k}/i32) -> ref{k}/i32 => v\nfunc mk(v: ref{origin k}/i32) -> ((ref{k}/i32) -> ref{k}/i32) => id\n" +
        "func g(x: ref/i32, p: raw/i32) -> ref{x}/i32\n    let f = func [p] ()\n        unsafe\n            return mk((*p)@ref)\n";

    // LetHead, a caller of z that gives a Closure Borrows of a and of e (AnOwnResultsFitReadsALetRegionAsWhatItsDeclarationFixed); LetBoth returns
    // a Function value over the region of a `let` at both positions, LetOut one at the result alone.
    private const string LetHead = "func mk(v: ref{origin k}/i32) -> ((ref{k}/i32) -> ref{k}/i32) => func [] (y: ref{k}/i32) -> ref{k}/i32 => y\n" +
        "func none(v: ref{origin k}/i32) -> (() -> ref{k}/i32) => $abort(\"none\")\n" +
        "func k(x: ref/i32, z0: ref{origin z}/i32, t: ref{origin a}/i32, u: ref{origin e}/i32, c: bool) -> ref{z}/i32\n";

    private const string LetBoth = "        return func [p@move] (y: ref{b}/i32) -> ref{b}/i32 => p(y)\n    let g = f@move()\n    return g(x)\n";
    private const string LetOut = "        let p: () -> ref{b}/i32 = none(b)\n        return func [p@move] () -> ref{b}/i32 => p()\n    let g = f@move()\n    return g()\n";
    private const string LetBorrow = "    let f = func [t] ()\n        let b = t\n        let p: (ref{b}/i32) -> ref{b}/i32 = func [] (y: ref{b}/i32) -> ref{b}/i32 => y\n" + LetBoth;
    private const string LetMeet = "    let f = func [t, u, c] ()\n        let b = if c => t else => u\n        let p: (ref{b}/i32) -> ref{b}/i32 = mk(b)\n" + LetBoth;
    private const string LetDay = "    let f = func [t] ()\n        let b = t\n        let p: (ref{b}/i32) -> i32 = func [] (y: ref{b}/i32) -> i32 => y@follow\n" +
        "        return func [p@move] (y: ref{b}/i32) -> i32 => p(y)\n    let g = f@move()\n";

    // A ring a0, a1, a2, one variable (SPEC 15.3.6), whose member a1 a Type puts below v0's region m, which no value reaches.
    private const string MeetRing = "func g(p0: ref/i32)\n    p0 outlives static\n    let c = func (x0: ref{p0}/i32)\n        let mk = func [] () => Inv.init()\n" +
        "        let v0: Inv{origin m} = mk()\n        var a0 = x0\n        var a1 = x0\n        var a2 = x0\n        let e: Option<ref{a1}/ref{m}/i32> = .None\n";

    // SPEC 15.3.6 ("never replaced by `static`"), 15.2.3 (M's g1982 ruling 8): a result that names such a region is not Owned, whatever its
    // variance (none, no; rel: two slots; inv: APerCallRegionOfOneVarianceIsSolvedAtTheCall), also through a second Closure (nest), as a Callable's result (body), in a meet with an Origin
    // equal to `static` at which an argument enters (meet), held in an environment (env, 7.7.4; own-cap) and with a lower end, fixed, finite or of some Semantics
    // cases alone (end, fin, case; 15.3.6, 8.15.2). Beside a source it is none, so the result does not name it (15.8.2; DECISIONS Q110) and is Owned with that source, x0,
    // which is `static`, whatever the order (each member of a ring, ring-0 to ring-2; two bounds in either order, two, two-rev; PLAN G2748), until a value comes at it (two-value).
    [Theory]
    [InlineData("none-i", "func g()\n    let f = func [] ()\n        let o: Option<ref/i32> = .None\n        return o\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("rel-i", "func g()\n    let f = func [] () => D.init(p: .None, q: .None)\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("no-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("nest-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k())\n", "UnprovenConstraint_Kd: hold(k())")]
    [InlineData("meet-i", "func g(q: ref/i32)\n    q outlives static\n    let f = func [q] ()\n        var mm: Option<C{origin m}> = .None\n        let r: Option<C{m and q}> = .None\n        return r@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("env-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [mm@move] () -> i32 => 0\n    let h: () -> i32 = f()\n", "UnprovenConstraint_Kd: let h: () -> i32 = f()")]
    [InlineData("ring-0-v", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a0\n    hold(c(p0))\n", "")]
    [InlineData("ring-1-v", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a1\n    hold(c(p0))\n", "")]
    [InlineData("ring-2-v", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a2\n    hold(c(p0))\n", "")]
    [InlineData("two-v", MeetRing + "        a0 = a1\n        a0 = a2\n        return a0\n    hold(c(p0))\n", "")]
    [InlineData("two-rev-v", MeetRing + "        a0 = a2\n        a0 = a1\n        return a0\n    hold(c(p0))\n", "")]
    [InlineData("two-value-i", "func g(p0: ref/i32, near: ref/i32)\n    p0 outlives static\n    let c = func [near] (x0: ref{p0}/i32)\n        let mk = func [] () => Inv.init()\n        let v0: Inv{origin m} = mk()\n        let w: ref{m}/i32 = near\n        var a0 = x0\n        let e: Option<ref{a0}/ref{m}/i32> = .None\n        a0 = w\n        return a0\n    hold(c(p0))\n", "UnprovenConstraint_Kd: hold(c(p0))")]
    [InlineData("own-cap-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let v = f()\n    let k = func [v@move] () => v@move\n    hold(k@move)\n", "UnprovenConstraint_Kd: hold(k@move)")]
    [InlineData("body-i", "func g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv{t.s}> = .None\n        let b: Option<Inv{w.s}> = .None\n        let e: Option<ref{w.s}/ref{t.s}/i32> = .None\n        return (a@move, b@move)\n    hold(run(f))\n", "UnprovenConstraint_Kd: hold(run(f))")]
    [InlineData("end-i", "func g(n: ref/i32)\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<ref{n}/ref{t.s}/i32> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("fin-i", "func g()\n    let f = func [] ()\n        let w: i32 = 1\n        let p = w@ref\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<ref{p}/ref{t.s}/i32> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("case-i", "func g<s/T>(x: s{origin o}/T)\n    s is owner or ref\n    let f = func [] ()\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<s{o}/ref{t.s}/i32> = .None\n        return u@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    public void AResultIsOwnedByItsSourcesAndNeverByARegionWithoutAValue(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.3.6 ("never replaced by `static`"): an Origin at `static` (q) that the body puts above a region without a candidate is no
    // value of it, so the result is not Owned at a contravariant or an invariant position (in, both, inv), over a `let` region or a raw
    // Borrow's below (raw), through one more region (hop), and for the `let` region itself (self), nor is it converted to a Function Type at `static` (fn,
    // blind I .88, set 1225-m-xh); an argument at `static` holds (arg), and a region that a Type holds at `static` is (eq).
    [Theory]
    [InlineData("in-i", LetBelow, "func [] (y: ref{z}/i32) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("both-i", LetBelow, "func [] (y: ref{z}/i32) -> ref{z}/i32 => y", "hold(f@move())", false)]
    [InlineData("inv-i", LetBelow, "func [] (y: uniq/ref{z}/i32) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("raw-i", "var zk: C{origin z} = hz@move|unsafe|    let u = (*p)@ref|    let b: Option<ref{u}/ref{z}/i32> = .None|    let a: Option<ref{t}/ref{u}/i32> = .None", "func [] (y: ref{z}/i32) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("hop-i", LetBelow + "|var w0: Option<V{origin w}> = .None|let d: Option<ref{w}/ref{q}/i32> = .None|let d2: Option<ref{z}/ref{w}/i32> = .None", "func [] (y: ref{z}/i32) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("self-i", "let zk: Option<C{origin z}> = .None", "func [] (y: ref{z}/i32) -> i32 => 0", "hold(f@move())", false)]
    [InlineData("arg-v", LetBelow, "func [] (y: ref{z}/i32) -> i32 => 0", "return f@move()(q)", true)]
    [InlineData("fn-i", LetBelow, "func [] (y: ref{z}/i32) -> ref{z}/i32 => y", "let n: (ref{static}/i32) -> ref/i32 = f@move()", false, "UnprovenOriginContract_Kd")]
    [InlineData("eq-v", "var zk: (C{origin z}, Option<Eql{a: z, b: q}>) = (hz@move, .None)", "func [] (y: ref{z}/i32) -> i32 => 0", "hold(f@move())", true)]
    public void AStaticBoundAboveARegionWithoutACandidateIsNoValueOfIt(string form, string body, string result, string use, bool valid, string code = "UnprovenConstraint_Kd")
    {
        var head = ValuelessSlots + LocalOriginClauseTest.EqlType + ValuelessMaker + "func g(hz: C, t: ref/i32, q: ref/i32, p: raw/i32) -> i32\n    t outlives hz.s\n    q outlives static\n    let f = func [hz@move, t, q, p] ()\n        ";
        var tail = "\n        let e: Option<ref{z}/ref{q}/i32> = .None\n        return " + result + "\n    " + use + (valid && use[0] == 'r' ? "\n" : "\n    return 0\n") + "public func main() => ()\n";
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
    [InlineData("one-v", "func g(x: ref/i32) -> V{x}\n    let f = func [] () => V.init()\n    return f()\n", "")]
    [InlineData("two-v", "func g(x: ref/i32, y: ref/i32) -> (V{x}, V{y})\n    let f = func [] () => (V.init(), V.init())\n    return f()\n", "")]
    [InlineData("nest-v", "func g(x: ref/i32) -> V{x}\n    let f = func [] () => V.init()\n    let k = func [f@move] () => f()\n    return k()\n", "")]
    [InlineData("make-v", "func make<T>(action: () -> T) -> T => action()\nfunc g(x: ref/i32) -> V{x}\n    let f = func [] () => V.init()\n    let s = make(f)\n    let h: () -> V{x} = f\n    return make(f)\n", "")]
    [InlineData("rel-v", "func g(x: ref/i32, y: ref/i32) -> (Option<ref{x}/i32>, Option<ref{y}/i32>)\n    let f = func [] () => D.init(p: .None, q: .None)\n    let d = f()\n    return (d.p, d.q)\n", "")]
    [InlineData("peek-v", "func g() -> i32\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let v = f()\n    return peek(v@ref) + peek(f()@ref)\n", "")]
    [InlineData("st-v", "func g() -> Inv{static}\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("ret-v", "func g() -> Option<C{static}>\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    return f()\n", "")]
    [InlineData("fn-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let h: () -> Option<C{static}> = f@move\n", "")]
    [InlineData("era-v", "func g(z: ref{static}/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] (x: ref{m}/i32) -> i32 => 0\n    let h: (ref{static}/i32) -> i32 = f()\n    return h(z)\n", "")]
    [InlineData("arg-st-v", "func g(z: ref{static}/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] (x: ref{m}/i32) -> i32 => 0\n    let h = f()\n    return h(z)\n", "")]
    [InlineData("clause-v", "func g(x: ref/i32) -> Option<ref{x}/i32>\n    let f = func [] () => Below.init()\n    let v = f()\n    return v.b\n", "")]
    [InlineData("clause-st-v", "func g() -> Option<ref{static}/i32>\n    let f = func [] () => Below.init()\n    return f().b\n", "")]
    [InlineData("stay-v", "func g()\n    let f = func [] () => InvBelow.init()\n    let v = f()\n", "")]
    [InlineData("body-v", "func g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv{t.s}> = .None\n        let b: Option<Inv{w.s}> = .None\n        let e: Option<ref{w.s}/ref{t.s}/i32> = .None\n        return (a@move, b@move)\n    let v = run(f)\n", "")]
    [InlineData("end-v", "func g(n: ref/i32)\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<ref{n}/ref{t.s}/i32> = .None\n        return u@move\n    let v = f()\n", "")]
    [InlineData("fin-v", "func g() -> Option<Inv{static}>\n    let f = func [] ()\n        let w: i32 = 1\n        let p = w@ref\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<ref{p}/ref{t.s}/i32> = .None\n        return u@move\n    return f()\n", "")]
    [InlineData("case-v", "func g<s/T>(x: s{origin o}/T)\n    s is owner or ref\n    let f = func [] ()\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<s{o}/ref{t.s}/i32> = .None\n        return u@move\n    let v = f()\n", "")]
    [InlineData("low-v", "func g(z: ref{static}/i32, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{origin l}> = .None\n        let e: Option<ref{hy.s}/ref{l}/i32> = .None\n        return func [] (x: ref{l}/i32) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "")]
    [InlineData("ring-v", MeetRing + "        a0 = a1\n        a1 = a2\n        a2 = a0\n        return a0\n    let k: ref{p0}/i32 = c(p0)\n", "")]
    [InlineData("clause-arg-i", "func ap(c: ref/Below{s: origin k}, r: ref{k}/i32) -> i32 => 1\nfunc g(x: ref/i32) -> i32\n    let f = func [] () => Below.init()\n    let v = f()\n    return ap(v@ref, x)\n", "UnprovenOriginRelation_Kd: return ap(v@ref, x)")]
    [InlineData("fown-v", "func g(a: ref/i32) -> ref{a}/i32\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "")]
    [InlineData("fown-i", "func g(a: ref/i32) -> ref{static}/i32\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "UnprovenOriginRelation_Kd: return h(a)")]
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
    [InlineData("end-v", "func g(n: ref/i32) -> Option<Inv{n}>\n    let f = func [n] ()\n        var t = mv()\n        let u: Option<Inv{t.s}> = .None\n        let e: Option<ref{n}/ref{t.s}/i32> = .None\n        return u@move\n    return f()\n", "UnprovenOriginRelation_Kd: return f()")]
    [InlineData("else-v", "func or_make<T>(o: Option<T>, f: () -> T) -> T => match o@move\n    .Some(let v) => v@move\n    .None => f()\nfunc g(o: Option<V{static}>)\n    let mk = func [] () => V.init()\n    let v = or_make(o@move, mk)\n    hold(v@move)\n", "UnprovenConstraint_Kd: hold(v@move)")]
    [InlineData("mixed-v", "func g() -> i32\n    var a: Array<i32> = [7, 8]\n    let z: i32 = 5\n    let mk = func [] ()\n        var t = mv()\n        let q0: Option<ref{t.s}/i32> = .None\n        var last: Option<ref{t.s}/i32> = q0\n        return func [var last] (w: ref{t.s}/i32) -> Option<ref{t.s}/i32>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    _ = c(a[0]@ref)\n    let r = match c(z@ref)\n        .Some(let o) => o@follow\n        .None => 0\n    return r\n", "UnsatisfiedOriginRelation_Kd: var c = mk()")]
    [InlineData("mixed-i", "func g() -> i32\n    var a: Array<i32> = [7, 8]\n    let z: i32 = 5\n    let mk = func [] ()\n        var t = mv()\n        let q0: Option<ref{t.s}/i32> = .None\n        var last: Option<ref/i32> = q0\n        return func [var last] (w: ref{t.s}/i32) -> Option<ref{t.s}/i32>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    _ = c(a[0]@ref)\n    let r = match c(z@ref)\n        .Some(let o) => o@follow\n        .None => 0\n    return r\n", "UnsatisfiedOriginRelation_Kd: var c = mk()")]
    [InlineData("keep-i", "func feed<F, A>(c: uniq/F, x: A)\n    F is Callable<uniq, (A) -> Option<A>>\n    _ = c(x@move)\nfunc g(n: ref{static}/i32)\n    let mk = func [] ()\n        var t = mv()\n        var last: Option<ref{t.s}/i32> = .None\n        return func [var last] (w: ref{t.s}/i32) -> Option<ref{t.s}/i32>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    var a: Array<i32> = [7, 8]\n    feed(c@uniq, a[0]@ref)\n    a = [1, 2, 3, 4]\n    _ = c(n)\n", "UnsatisfiedOriginRelation_Kd: var c = mk() | ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
    [InlineData("keep-end-i", "func feed<F, A>(c: uniq/F, x: A)\n    F is Callable<uniq, (A) -> Option<A>>\n    _ = c(x@move)\nfunc g(n: ref{static}/i32)\n    let l: i32 = 9\n    let m = l@ref\n    let mk = func [m] ()\n        var t = mv()\n        let e: Option<ref{m}/ref{t.s}/i32> = .None\n        var last: Option<ref{t.s}/i32> = .None\n        return func [var last] (w: ref{t.s}/i32) -> Option<ref{t.s}/i32>\n            let old = last\n            last = .Some(w)\n            return old\n    var c = mk()\n    var a: Array<i32> = [7, 8]\n    feed(c@uniq, a[0]@ref)\n    a = [1, 2, 3, 4]\n    _ = c(n)\n", "UnsatisfiedOriginRelation_Kd: var c = mk() | ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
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
    [InlineData("ret-pc-v", "func g(a: ref/i32) -> Option<C{a}>\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    return f()\n", "")]
    [InlineData("arg-pc-v", "func g(a: ref/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] (x: ref{m}/i32) -> i32 => 0\n    let h = f()\n    return h(a)\n", "")]
    [InlineData("arg-pre-v", "func g(a: ref/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] (x: ref/ref{m}/i32) -> i32 => 0\n    let h = f()\n    return h(a@ref)\n", "")]
    [InlineData("x-v", "func g(x: ref/i32) -> Inv{x}\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("inv-if-v", "func g(s: Inv{static}, t: bool)\n    let mk = func [] () => Inv.init()\n    let v: Inv{origin m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("lead-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        var oo: Option<C{origin x}> = .None\n        let e: Option<ref{cc}/ref{x}/i32> = .None\n        return func [] (q: uniq/ref{x}/i32) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "")]
    [InlineData("lead-let-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        let t = cc\n        var oo: Option<C{origin x}> = .None\n        let e: Option<ref{t}/ref{x}/i32> = .None\n        return func [] (q: uniq/ref{x}/i32) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "")]
    [InlineData("lead-con-v", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        var cc = y\n        var oo: Option<C{origin x}> = .None\n        let e: Option<ref{cc}/ref{x}/i32> = .None\n        return func [] (q: ref{x}/i32) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(y)\n", "")]
    [InlineData("lead-fix-i", "func g(n: ref/i32, y: ref/i32) -> i32\n    let f = func [n, y] ()\n        let cc = y\n        var oo: Option<C{origin x}> = .None\n        let e: Option<ref{n}/ref{x}/i32> = .None\n        return func [] (q: uniq/ref{x}/i32) -> i32 => 0\n    let h = f()\n    var m: ref/i32 = y\n    return h(m@uniq)\n", "UnprovenOriginRelation_Kd: return h(m@uniq)")]
    [InlineData("low-i", "func g(z: ref/i32, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{origin l}> = .None\n        let e: Option<ref{hy.s}/ref{l}/i32> = .None\n        return func [] (x: ref{l}/i32) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "UnprovenOriginRelation_Kd: return h(z)")]
    [InlineData("inv-i", "func g()\n    let f = func [] () => Inv.init()\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("src-inv-i", "struct Dv {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc k(rb: ref{origin b}/i32, ro: ref{origin o}/i32) -> ref{o}/i32\n    b outlives o\n    let f = func [ro, rb] ()\n        let kk: Option<Dv{origin k}> = .None\n        let e5: Option<ref{k}/i32> = .Some(rb)\n        return func [] (w: uniq/ref{k}/i32) -> () => ()\n    let g = f@move()\n    var m: ref{o}/i32 = ro\n    g(m@uniq)\n    return m\n", "UnprovenOriginRelation_Kd: g(m@uniq)")]
    public void APerCallRegionOfOneVarianceIsSolvedAtTheCall(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + RelatedSlots + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 5.2.2 (PLAN G4188): a body that hands a Closure on calls nothing, so it names the Origin that the result publishes for what the Closure's body
    // formed itself, a fixed one in every body, and relates it; each of these that does so in a `var`, a second local, at an Origin of its own or by a Callable clause
    // was an internal error. A function that gives out a Borrow of its own local has its record (helper-i). Two such ends leave a valid program: a Borrow of the
    // body's local at an input of the function that comes back, where it "gives nothing" (helper-v, which tried its function on a number of its own; in-var), and a
    // raw Borrow, "no source at its own Origin" (raw-var, raw-let, raw-ret, raw-call), which bounds nothing that a local around leaves out (raw-init). A caller may
    // take a raw Borrow's at `static` (raw-conv; refused before), but it is not Owned (raw-own). A finite Origin that leads to the input "counts for nothing", so each
    // call takes what stands there anew (in-static, in-called; sample, a Function value; the owner's O-1430); a Closure that is handed on is not called by its Type's
    // reader, for whom only `static` outlives it: any other argument is the located limit (in-handed; none-handed, a region that nothing was given to, and own-handed, at an
    // invariant position; valid: temporary, PLAN G1982).
    [Theory]
    [InlineData("helper-i", "func run<R>(f: () -> R) -> R => f()\nfunc g()\n    let make = func [] ()\n        let k: i32 = 5\n        return k@ref\n    var best = run(make)\n    _ = peek(best)\n", "UnsatisfiedOriginRelation_Kd: return k@ref")]
    [InlineData("helper-v", "func run<R>(f: () -> R) -> R => f()\nfunc five() -> ref{static}/i32 => $abort(\"none\")\nfunc g()\n    let make = func [] ()\n        let f = C.init(func [] (w) => 1)\n        let probe: i32 = 2\n        _ = f.call(probe@ref)\n        return f@move\n    var r = run(make)\n    _ = r.call(five())\n", "")]
    [InlineData("raw-init-v", "struct Same {origin s}\n    public let f: (ref{s}/i32) -> ref{s}/i32\n    public init(f: (ref{s}/i32) -> ref{s}/i32) => self.f = f@move\nfunc run<R>(f: () -> R) -> R => f()\nfunc g(p: raw/i32)\n    let n: i32 = 1\n    let t = run<Same>(func [p] ()\n        unsafe\n            let u = (*p)@ref\n            return Same.init(func [] (w: ref{u}/i32) -> ref{u}/i32 => w)\n    )\n    let z = t.f(n@ref)\n    _ = peek(z)\n", "")]
    [InlineData("raw-var-v", "func g(p: raw/i32)\n    let n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    var y = app(n@ref, f)\n    _ = peek(y)\n", "")]
    [InlineData("raw-let-v", "func g(p: raw/i32)\n    let n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    let y = app(n@ref, f)\n    var z = y\n    _ = peek(z)\n", "")]
    [InlineData("raw-ret-v", "func g(p: raw/i32, a: ref/i32) -> ref{a}/i32\n    let n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    let y: ref{a}/i32 = app(n@ref, f)\n    return y\n", "")]
    [InlineData("raw-call-v", "func ask<R, F>(f: F, x: ref{origin q}/i32) -> R\n    F is Callable<(ref{q}/i32) -> R>\n    return f(x)\nfunc g(p: raw/i32)\n    let n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    var y = ask(f, n@ref)\n    _ = peek(y)\n", "")]
    [InlineData("raw-conv-v", "func g(p: raw/i32)\n    let f = func [p] ()\n        unsafe => return (*p)@ref\n    let h: () -> ref/i32 = f\n", "")]
    [InlineData("raw-own-i", "func g(p: raw/i32)\n    let n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    hold(app(n@ref, f))\n", "UnprovenConstraint_Kd: hold(app(n@ref, f))")]
    [InlineData("in-var-v", "func g()\n    let n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let k: i32 = 5\n        let u = k@ref\n        return func [] (w: ref{u}/i32) -> i32 => 1\n    var y = app(n@ref, f)\n    _ = peek(y)\n", "")]
    [InlineData("in-static-v", "func five() -> ref{static}/i32 => $abort(\"none\")\nfunc g()\n    let n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let k: i32 = 5\n        let u = k@ref\n        return func [] (w: ref{u}/i32) -> i32 => 1\n    let y = app(n@ref, f)\n    _ = y(five())\n    let z = f(n@ref)\n    _ = z(five())\n", "")]
    [InlineData("in-handed-limit", "func g()\n    let n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let k: i32 = 5\n        let u = k@ref\n        return func [] (w: ref{u}/i32) -> i32 => 1\n    let y = app(n@ref, f)\n    _ = y(n@ref)\n", "Unsupported_Kd: _ = y(n@ref)")]
    [InlineData("none-handed-limit", "func g(a: ref/i32)\n    let f = func [] (x: ref/i32)\n        let none: Option<C{origin m}> = .None\n        return func [] (w: ref{m}/i32) -> i32 => 1\n    let y = app(a, f)\n    _ = y(a)\n", "Unsupported_Kd: _ = y(a)")]
    [InlineData("own-handed-limit", "func g(a: ref/i32)\n    let f = func [] (x: ref/i32)\n        let none: Option<C{origin m}> = .None\n        return func [] (w: uniq/ref{m}/i32) -> i32 => 1\n    let y = app(a, f)\n    var b = a\n    _ = y(b@uniq)\n", "Unsupported_Kd: _ = y(b@uniq)")]
    [InlineData("in-called-v", "func g()\n    let n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let k: i32 = 5\n        let u = k@ref\n        return func [] (w: ref{u}/i32) -> i32 => 1\n    let y = f(n@ref)\n    _ = y(n@ref)\n", "")]
    [InlineData("sample-v", "func sizer<T>(sample: T) -> (T) -> i32 => func [] (w: T) -> i32 => 1\nfunc g(n: ref/i32) -> i32\n    let make = func [] ()\n        let k: i32 = 5\n        return sizer(k@ref)\n    let f = make()\n    return f(n)\n", "")]
    public void WhatABodyFormedItselfIsAFixedOriginWhereTheClosureIsHandedOn(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            form, ValuelessSlots + "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\n" + program + "public func main() => ()\n", records);

    // SPEC 15.8.2: two parts of a result are two Origins, so what one of them depends on, a Borrow of the Closure's own capture (name, slot), of a local of the maker
    // (tried) or of a raw Place (raw), leaves the region without a source beside it one that each call takes anew: at an input (name, tried, raw) and at an invariant
    // slot (slot). Each call takes the input of the function that was tried on the maker's local anew too, as nobody keeps that Borrow (tried-own), but not where the
    // function gives it back (echo), or it stands beside the function (pair) or in what the function captured (kept): a place that is no input is Refuted in the maker,
    // also where the Borrow comes there from the input alone, by the relation of a method (recorder; its twin keeps numbers).
    [Theory]
    [InlineData("name-v", "func g(n: ref/i32) -> bool\n    let name = \"big\"\n    let make = func [name@move] ()\n        let f = Filter.init(func [] (w) => w@follow > 3)\n        return (name@ref, f@move)\n    let r = make()\n    return r.1.test(n)\n", "")]
    [InlineData("slot-v", "func g(n: ref/i32)\n    let word = \"sink\"\n    let make = func [word@move] () => (word@ref, Inv.init())\n    var r = make()\n    r.1.f = .Some(func [] (w) => w)\n    match r.1.f@ref\n        .Some(let h) => _ = h(n)\n        .None => return\n", "")]
    [InlineData("tried-v", "func g(n: ref/i32) -> bool\n    let make = func [] ()\n        let probe: i32 = 2\n        let small = Filter.init(func [] (w) => w@follow < 3)\n        _ = small.test(probe@ref)\n        let big = Filter.init(func [] (w) => w@follow > 3)\n        return (small@move, big@move)\n    let r = make()\n    return r.1.test(n)\n", "")]
    [InlineData("tried-own-v", "func g(n: ref/i32) -> bool\n    let make = func [] ()\n        let probe: i32 = 2\n        let small = Filter.init(func [] (w) => w@follow < 3)\n        _ = small.test(probe@ref)\n        let big = Filter.init(func [] (w) => w@follow > 3)\n        return (small@move, big@move)\n    let r = make()\n    return r.0.test(n)\n", "")]
    [InlineData("echo-i", "func g()\n    let make = func [] ()\n        let e = Echo.init(func [] (w) => w)\n        let probe: i32 = 2\n        _ = e.same(probe@ref)\n        return e@move\n    _ = make()\n", "UnsatisfiedOriginRelation_Kd: _ = e.same(probe@ref)")]
    [InlineData("pair-i", "func g()\n    let make = func [] ()\n        let k: i32 = 5\n        let u = k@ref\n        return (u, func [] (w: ref{u}/i32) -> i32 => 1)\n    _ = make()\n", "UnsatisfiedOriginRelation_Kd: return (u, func [] (w: ref{u}/i32) -> i32 => 1)")]
    [InlineData("kept-i", "func g()\n    let make = func [] ()\n        let k: i32 = 5\n        let u = k@ref\n        var last: Option<ref{u}/i32> = .None\n        return func [var last] (w: ref{u}/i32) => last = .Some(w)\n    _ = make()\n", "UnsatisfiedOriginRelation_Kd: return func [var last] (w: ref{u}/i32) => last = .Some(w)")]
    [InlineData("recorder-i", "struct Recorder {origin given, origin kept}\n    given outlives kept\n    public let test: (ref{given}/i32) -> bool\n    public var seen: Array<ref{kept}/i32>\n    public init(test: (ref{given}/i32) -> bool)\n        self.test = test@move\n        self.seen = []\n    public func note(self: uniq/Self, w: ref{given}/i32)\n        if self.test(w) => self.seen.append(w)\nfunc g()\n    let make = func [] ()\n        var r = Recorder.init(func [] (w) => w@follow > 3)\n        let probe: i32 = 77\n        r.note(probe@ref)\n        return r@move\n    _ = make()\n", "UnsatisfiedOriginRelation_Kd: return r@move")]
    [InlineData("recorder-v", "struct Recorder {origin given}\n    public let test: (ref{given}/i32) -> bool\n    public var seen: Array<i32>\n    public init(test: (ref{given}/i32) -> bool)\n        self.test = test@move\n        self.seen = []\n    public func note(self: uniq/Self, w: ref{given}/i32)\n        if self.test(w) => self.seen.append(w@follow)\nfunc g(n: ref/i32) -> bool\n    let make = func [] ()\n        var r = Recorder.init(func [] (w) => w@follow > 3)\n        let probe: i32 = 77\n        r.note(probe@ref)\n        return r@move\n    let got = make()\n    return got.test(n)\n", "")]
    [InlineData("raw-v", "func g(n: ref/i32, p: raw/i32) -> bool\n    let make = func [p] ()\n        let f = Filter.init(func [] (w) => w@follow > 3)\n        unsafe => return ((*p)@ref, f@move)\n    let r = make()\n    return r.1.test(n)\n", "")]
    public void APartOfAResultLeavesAnotherPartsOriginAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + "struct Filter {origin s}\n    public let test: (ref{s}/i32) -> bool\n    public init(test: (ref{s}/i32) -> bool) => self.test = test@move\nstruct Echo {origin s}\n    public let same: (ref{s}/i32) -> ref{s}/i32\n    public init(same: (ref{s}/i32) -> ref{s}/i32) => self.same = same@move\n" + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G2896; DECISIONS R7-M550): the fixed Origin that a body's own result publishes for its regions is no bound of them, so a
    // nested body reads a captured region without a candidate as a fixed Origin with no premise, whether the call solves the published one or not:
    // written out or returned from an invariant position (inv, ret), through a contravariant slot alone (con), as a call's region (call), at
    // several variances (sev), below a covariant result (cov), as an operand of a written meet (meet), beside a second region without a candidate
    // (two), one with a lower bound (low, cross) or one with a value (val), and in a nested literal that the result does not name (one). Each was
    // accepted through the published Origin, which outlives every Origin; inv, ret, con and call, and low and val once called, read freed storage.
    // So did a region published as a meet, from its one lower bound (x and l) with l a `let` region without a candidate (own-con, own-inv): x there
    // is part of its own value, never an upper bound of it. Valid beside them: a region that needs no relation (swap), one with a bound of its own (bound; con-v, cov-v, meet-v), a
    // sibling with a value or a lower bound (val-own, low-own), a meet that proves the relation (own-con-v, own-inv-v), and a region that a nested
    // literal relates to another returned value (fit).
    [Theory]
    [InlineData("inv-i", PubCell, PubSig, "c@follow = a@follow", "return 0", PubCall, false)]
    [InlineData("ret-i", PubCell, "[vv@move] (a: uniq/ref{v}/i32) -> ref{hb.s}/i32", "return a@follow", "", "let g = f@move()|var y1 = y|return g(y1@uniq)", false)]
    [InlineData("con-i", PubCell + "|var cc: Option<C{v}> = .None", "[cc@move] (a: ref{v}/i32) -> ref{hb.s}/i32", "return a", "", "let g = f@move()|return g(y)", false)]
    [InlineData("call-i", "let mk = func [] () => Inv.init()|var vv: Inv{origin v} = mk()", PubSig, "c@follow = a@follow", "return 0", PubCall, false)]
    [InlineData("sev-i", "var vv: Option<V{origin v}> = .None", "[vv@move] (a: ref{v}/i32) -> ref{hb.s}/i32", "return a", "", PubNone, false)]
    [InlineData("cov-i", PubCell + "|var dd: Option<V{v}> = .None|let e: Option<ref{v}/i32> = .None", "[dd@move, e] (c: uniq/Option<ref{hb.s}/i32>) -> Option<ref{v}/i32>", "c@follow = e", "return .None", PubNone, false)]
    [InlineData("meet-i", PubCell, "[vv@move] (a: uniq/ref{v and hb.s}/i32, c: uniq/ref{hb.s}/i32) -> i32", "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("two-i", PubCell + "|var uu: Option<Inv{origin u}> = .None", "[vv@move] (a: uniq/ref{v}/i32, c: uniq/ref{hb.s}/i32, w: uniq/ref{u}/i32) -> i32", "c@follow = a@follow", "return 0", "var g = f@move()|var c0: ref{hb.s}/i32 = x|var y1 = y|var y2 = y|let r = g(y1@uniq, c0@uniq, y2@uniq)|return c0", false)]
    [InlineData("low-i", PubCell + PubLow, PubLowSig, "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("cross-i", PubCell + PubLow, PubLowSig, "w@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("val-i", PubCell + PubVal, PubValSig, "c@follow = a@follow", "return 0", PubNone, false)]
    [InlineData("one-i", PubCell + "|let q = func [vv@ref] (a: ref{v}/i32) -> ref{hb.s}/i32 => a", "[vv@move] () -> i32", "return 0", "", PubNone, false, "let q = func [vv@ref] (a: ref{v}/i32) -> ref{hb.s}/i32 => a")]
    [InlineData("own-con-i", PubMeet + "x and l}/ref{v}/i32> = .None|var cc: Option<C{v}> = .None", "[cc@move] (a: ref{v}/i32) -> ref{hb.s}/i32", "return a", "", "let g = f@move()|return g(y)", false, "return a | UnprovenOriginRelation_Kd: return g(y)")]
    [InlineData("own-inv-i", PubMeet + "x and l}/ref{v}/i32> = .None", PubSig, "c@follow = a@follow", "return 0", PubCall, false, "c@follow = a@follow | UnprovenOriginRelation_Kd: var g = f@move()")]
    [InlineData("own-con-v", PubMeet + "x and hb.s}/ref{v}/i32> = .None|var cc: Option<C{v}> = .None", "[cc@move] (a: ref{v}/i32) -> ref{hb.s}/i32", "return a", "", "let g = f@move()|return g(x)", true)]
    [InlineData("own-inv-v", PubMeet + "x and hb.s}/ref{v}/i32> = .None", PubSig, "c@follow = a@follow", "return 0", "var g = f@move()|var c0: ref{hb.s}/i32 = x|var x1 = x|let r = g(x1@uniq, c0@uniq)|return c0", true)]
    [InlineData("swap-v", PubCell, "[vv@move] (a: uniq/ref{v}/i32, c: uniq/ref{v}/i32) -> i32", "c@follow = a@follow", "return 0", "let g = f@move()|var c0 = x|var x1 = x|let r = g(x1@uniq, c0@uniq)|return c0", true)]
    [InlineData("bound-v", PubCell + PubOwes, PubSig, "c@follow = a@follow", "return 0", PubNone, true)]
    [InlineData("con-v", PubCell + PubOwes + "|var cc: Option<C{v}> = .None", "[cc@move] (a: ref{v}/i32) -> ref{hb.s}/i32", "return a", "", PubNone, true)]
    [InlineData("cov-v", PubCell + PubOwes + "|var dd: Option<V{v}> = .None|let e: Option<ref{v}/i32> = .None", "[dd@move, e] (c: uniq/Option<ref{hb.s}/i32>) -> Option<ref{v}/i32>", "c@follow = e", "return .None", PubNone, true)]
    [InlineData("meet-v", PubCell + PubOwes, "[vv@move] (a: uniq/ref{v and hb.s}/i32, c: uniq/ref{hb.s}/i32) -> i32", "c@follow = a@follow", "return 0", PubNone, true)]
    [InlineData("low-own-v", PubCell + PubLow, PubLowSig, "c@follow = w@follow", "return 0", PubNone, true)]
    [InlineData("val-own-v", PubCell + PubVal, PubValSig, "c@follow = w", "return 0", PubNone, true)]
    [InlineData("fit-v", PubCell + "|var pp: Option<Inv{hb.s}> = .None|let q = func [vv@ref] (a: ref{v}/i32) -> ref{hb.s}/i32 => a|if true|    return pp@move", "", "", "", PubNone, true)]
    public void TheOriginABodysResultPublishesIsNoBoundOfItsRegions(string form, string locals, string signature, string statement, string rest, string use, bool valid, string at = "")
    {
        var literal = signature.Length == 0 ? "vv@move" : "func " + signature + "\n            " + statement + (rest.Length == 0 ? string.Empty : "\n            " + rest);
        var program = "func k(z: ref/i32, x: ref/i32, y: ref/i32, hb: C) -> ref{z}/i32\n    x outlives hb.s\n    hb.s outlives z\n    let f = func [hb@move, x] ()\n        " +
            locals.Replace("|", "\n        ") + "\n        return " + literal + "\n    " + use.Replace("|", "\n    ") + "\n";
        CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", valid ? string.Empty : "UnprovenOriginRelation_Kd: " + (at.Length == 0 ? statement : at));
    }

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G1971 (1), G1797, G2005; DECISIONS R7-M598): an inferred result publishes a Function Type part as every other part, so its
    // Type names no region of the body: one without a bound (free), one that a raw Borrow forms in the body, its result called or left (raw,
    // raw-idle), and one that a converted literal names beside an Origin of the caller (own). The fit of the returned values to that Type bounds
    // no region of the body: in leak, x beside a Function value over v is no upper bound of v, which the nested literal asks. Each but
    // raw-idle and leak ended in CheckFaulted_Kd or in the compiler's own stack; raw-idle and leak guard the rule.
    [Theory]
    [InlineData("free-v", "func g(t: ref/i32) -> i32\n    let f = func [t] ()\n        var n: ref/i32 = t\n        let p: (ref{n}/i32) -> i32 = func [] (y: ref/i32) -> i32 => 0\n        return p@move\n    let h = f@move()\n    return h(t)\n", "")]
    [InlineData("raw-v", PartMaker + "    let c = f()\n    return c(x)\n", "")]
    [InlineData("raw-idle-v", PartMaker + "    let c = f()\n    return x\n", "")]
    [InlineData("own-i", PartBody + PubCell + "\n        let t: (uniq/ref{v}/i32, uniq/ref{hb.s}/i32) -> i32 = func " + PubSig + "\n            c@follow = a@follow\n            return 0\n        return t@move\n    var g = f@move()\n    var c0: ref{hb.s}/i32 = x\n    var y1 = y\n    let r = g(y1@uniq, c0@uniq)\n    return c0\n", "UnprovenConstraint_Kd: let t: (uniq/ref{v}/i32, uniq/ref{hb.s}/i32) -> i32 = func " + PubSig + " | UnprovenOriginRelation_Kd: c@follow = a@follow")]
    [InlineData("leak-i", PartBody + "let ll: Option<V{origin l}> = .None\n        " + PubCell + "\n        let e: Option<ref{x and l}/ref{v}/i32> = .None\n        var cc: Option<C{v}> = .None\n        let t: (ref{v}/i32) -> i32 = func [] (a: ref/i32) -> i32 => 1\n        let h = func [cc@move] (a: ref{v}/i32) -> ref{hb.s}/i32\n            return a\n        return (h@move, t@move)\n    var p = f@move()\n    let g = p.0@move\n    return g(y)\n", "UnprovenOriginRelation_Kd: return a | UnprovenOriginRelation_Kd: var p = f@move()")]
    public void AFunctionTypePartIsPublishedAsAnyOtherPart(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.5, 15.3.6 (PLAN G1971 (1), G1100; DECISIONS R7-M598): the fit of a Closure's own result constrains no region of its body and
    // no use of the body follows it, so it reads the region of a `let` as the Origin that its declaration fixed, at every position of the
    // result: at a contravariant one (day), at both (both) and as the meet of two sources (meet). Each valid one was the located limit of
    // PLAN G1100. What the caller may give is unchanged (the invalid twins), and so is a Borrow of the body's own storage that leaves it (own, store).
    [Theory]
    [InlineData("day-v", LetHead + LetDay + "    let r = g(t)\n    return z0\n", "")]
    [InlineData("day-i", LetHead + LetDay + "    let r = g(x)\n    return z0\n", "UnprovenOriginRelation_Kd: let r = g(x)")]
    [InlineData("both-v", LetHead + "    x outlives a\n    a outlives z\n" + LetBorrow, "")]
    [InlineData("both-i", LetHead + "    a outlives z\n" + LetBorrow, "UnprovenOriginRelation_Kd: return g(x)")]
    [InlineData("meet-v", LetHead + "    x outlives a\n    x outlives e\n    a outlives z\n    e outlives z\n" + LetMeet, "")]
    [InlineData("meet-i", LetHead + "    x outlives a\n    x outlives e\n    e outlives z\n" + LetMeet, "UnprovenOriginRelation_Kd: return g(x)")]
    [InlineData("own-i", LetHead + "    a outlives z\n    let f = func [] ()\n        let one: i32 = 1\n        let b = one@ref\n" + LetOut, "UnprovenOriginContract_Kd: return func [p@move] () -> ref{b}/i32 => p() | UnsatisfiedOriginRelation_Kd: return func [p@move] () -> ref{b}/i32 => p()")]
    [InlineData("store-i", LetHead + "    a outlives z\n    let f = func [t] ()\n        let one: i32 = 1\n        var v = t\n        let b = v\n        v = one@ref\n" + LetOut, "UnsatisfiedOriginRelation_Kd: return func [p@move] () -> ref{b}/i32 => p()")]
    public void AnOwnResultsFitReadsALetRegionAsWhatItsDeclarationFixed(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.6.4 step 1, 15.3.5, 15.3.6 (M's g1982 ruling 27): a call of the Closure solves a region that its result names at covariant
    // positions alone, as a named callee's. So it is no candidate of a local that also takes `static` data, in a join (if, match, var-if), by a
    // later store (set, first), behind a generic call (gen) or in a job's environment (job), and an argument bounds it (arg). With no such data
    // (only, call) there is no candidate at all, so nothing is Owned. A `var` local whose Type is not written names that region itself, for which an
    // inner body has no answer yet, as for a named callee's: a located limit (inner-lim; PLAN G1982), and none with the Type written (inner).
    [Theory]
    [InlineData("if-v", "func g(s: V{static}, t: bool)\n    let mk = func [] () => V.init()\n    let v: V{origin m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("match-v", "func g(s: Option<V{static}>)\n    let mk = func [] () => V.init()\n    let v: V{origin m} = match s@move\n        .Some(let w) => w@move\n        .None => mk()\n    hold(v@move)\n", "")]
    [InlineData("var-if-v", "func g(s: V{static}, t: bool)\n    let mk = func [] () => V.init()\n    var v: V{origin m} = if t => s@move else => mk()\n    hold(v@move)\n", "")]
    [InlineData("set-v", "func g(s: V{static})\n    let mk = func [] () => V.init()\n    var v: V{origin m} = mk()\n    v = s@move\n    hold(v@move)\n", "")]
    [InlineData("first-v", "func g(s: V{static})\n    let mk = func [] () => V.init()\n    var v: V{origin m} = s@move\n    v = mk()\n    hold(v@move)\n", "")]
    [InlineData("gen-v", "func pickv<T>(t: bool, x: T, y: T) -> T => if t => x@move else => y@move\nfunc g(s: V{static})\n    let mk = func [] () => V.init()\n    let v = pickv(true, s@move, mk())\n    hold(v@move)\n", "")]
    [InlineData("job-v", "func g(s: Option<Array<ref{static}/i32>>) -> () -> isize\n    let empty = func [] ()\n        let xs: Array<ref/i32> = []\n        return xs@move\n    let xs: Array<ref/i32> = match s@move\n        .Some(let v) => v@move\n        .None => empty()\n    let job: () -> isize = func [xs@move] () -> isize => xs.length\n    return job@move\n", "")]
    [InlineData("arg-v", "func g(a: ref/i32, x: ref/i32) -> ref{x}/i32\n    a outlives x\n    let mk = func [x] ()\n        let n: Option<ref/i32> = .None\n        return D.init(p: n, q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref{t.a}/i32) -> ref{t.b}/i32 => z\n    return k(a)\n", "")]
    [InlineData("inner-v", "func g(x: ref{origin a}/i32) -> ref{a}/i32\n    let mk = func [] ()\n        let e: Array<ref/i32> = []\n        return e@move\n    var r: Array<ref/i32> = mk()\n    let ks: Array<i32> = [1, 2]\n    for i in ks => r.append(x)\n    let k = func [r@move] (i: isize) -> ref{a}/i32 => r[i]\n    return k(1)\n", "")]
    [InlineData("inner-lim", "func g(x: ref{origin a}/i32) -> ref{a}/i32\n    let mk = func [] ()\n        let e: Array<ref/i32> = []\n        return e@move\n    var r = mk()\n    let ks: Array<i32> = [1, 2]\n    for i in ks => r.append(x)\n    let k = func [r@move] (i: isize) -> ref{a}/i32 => r[i]\n    return k(1)\n", "")]
    [InlineData("only-i", "func g()\n    let mk = func [] () => V.init()\n    var v: V{origin m} = mk()\n    hold(v@move)\n", "UnprovenConstraint_Kd: hold(v@move)")]
    [InlineData("call-i", "func g()\n    let mk = func [] () => V.init()\n    hold(mk())\n", "UnprovenConstraint_Kd: hold(mk())")]
    public void ACallSolvesTheRegionOfACovariantResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.8.2 (the owner's O-1361; DECISIONS Q110; PLAN G2663): a region without a value is no source of a result, so what a callback gives from
    // fixed data, or as nothing, is kept.
    [Fact]
    public void ARegionWithoutAValueIsNoSourceOfAResult()
        => ScalarEmissionTest.EmitFixture("ClosureResultOriginNoSource", FixedOrNothing, "41\nnone\n");

    // SPEC 15.8.2 (DECISIONS Q110; PLAN G3966, G4053): so it is beside a value that does come out: a list or an Option that is empty at first, in a cell or in a
    // local, filled in place, replaced, exchanged or returned beside the other. The result is as long as that value: `static` (-v), or near's (-i).
    [Theory]
    [InlineData("cell-v", "    let f = func [s] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        z.x.append(s)\n        return z.x[0]\n    hold(f())\n", "")]
    [InlineData("cell-i", "    let f = func [near] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        z.x.append(near)\n        return z.x[0]\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("place-v", "    let f = func [s] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        let p = z.place()\n        p.append(s)\n        let e = z.x[0]\n        return e\n    hold(f())\n", "")]
    [InlineData("place-i", "    let f = func [near] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        let p = z.place()\n        p.append(near)\n        let e = z.x[0]\n        return e\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("input-v", "    let f = func [] (x: ref/i32)\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        z.x.append(x)\n        return z.x[0]\n    hold(f(s))\n", "")]
    [InlineData("input-i", "    let f = func [] (x: ref/i32)\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        z.x.append(x)\n        return z.x[0]\n    hold(f(near))\n", "UnprovenConstraint_Kd: hold(f(near))")]
    [InlineData("cleared-v", "    let f = func [s, t] ()\n        let none: Option<ref/i32> = .None\n        var r: Option<ref/i32> = .Some(s)\n        if t => r = none\n        return r\n    hold(f())\n", "")]
    [InlineData("cleared-i", "    let f = func [near, t] ()\n        let none: Option<ref/i32> = .None\n        var r: Option<ref/i32> = .Some(near)\n        if t => r = none\n        return r\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("assigned-v", "    let f = func [s, t] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([s])\n        let e: Cell<Array<ref/i32>> = Cell.init([])\n        if t => z = e@move\n        return z@move\n    hold(f())\n", "")]
    [InlineData("assigned-i", "    let f = func [near, t] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([near])\n        let e: Cell<Array<ref/i32>> = Cell.init([])\n        if t => z = e@move\n        return z@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("either-v", "    let f = func [s, t] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        if t => return z@move\n        var w: Cell<Array<ref/i32>> = Cell.init([])\n        w.x.append(s)\n        return w@move\n    hold(f())\n", "")]
    [InlineData("either-i", "    let f = func [near, t] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([])\n        if t => return z@move\n        var w: Cell<Array<ref/i32>> = Cell.init([])\n        w.x.append(near)\n        return w@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("swapped-v", "    let f = func [s, t] ()\n        var a: Option<ref/i32> = .None\n        var b: Option<ref/i32> = .None\n        if t\n            let c = a\n            a = b\n            b = c\n            return a\n        return .Some(s)\n    hold(f())\n", "")]
    [InlineData("swapped-i", "    let f = func [near, t] ()\n        var a: Option<ref/i32> = .None\n        var b: Option<ref/i32> = .None\n        if t\n            let c = a\n            a = b\n            b = c\n            return a\n        return .Some(near)\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("list-v", "    let f = func [s] ()\n        var z: Array<ref/i32> = []\n        z.append(s)\n        return z[0]\n    hold(f())\n", "")]
    [InlineData("list-i", "    let f = func [near] ()\n        var z: Array<ref/i32> = []\n        z.append(near)\n        return z[0]\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("option-v", "    let f = func [s] ()\n        var z: Cell<Option<ref/i32>> = Cell.init(.None)\n        z.x = .Some(s)\n        return z.x\n    hold(f())\n", "")]
    [InlineData("option-i", "    let f = func [near] ()\n        var z: Cell<Option<ref/i32>> = Cell.init(.None)\n        z.x = .Some(near)\n        return z.x\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("filled-v", "    let f = func [s] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([s])\n        return z.x[0]\n    hold(f())\n", "")]
    [InlineData("filled-i", "    let f = func [near] ()\n        var z: Cell<Array<ref/i32>> = Cell.init([near])\n        return z.x[0]\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    public void AnEmptyValueIsNoSourceBesideAValueThatComesOut(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + EmptyCell + "func g(s: ref{static}/i32, near: ref{origin p}/i32, t: bool)\n" + body + "public func main() => ()\n", records);

    // SPEC 15.8.2 ("unless an argument enters at it or at a meet that names it"; DECISIONS Q110, PLAN G3966): u, a region without a value, is a source of what the
    // returned Closure gives where its argument at u comes out: directly, through a local, at a region that is u in turn, at a meet that names u, and
    // behind an exclusive borrow. Where it does not come out (not-returned), u is none. A borrow of fixed data that enters there fits `static` (-static-v), as a relation is
    // judged by its chain; `Owned` reads the candidate, which the region of `let g` has not (-static-i; 15.2.3, 15.3.6).
    [Theory]
    [InlineData("returned-i", "    let m = func [s] ()\n        let e: Option<C{origin u}> = .None\n        return func [s] (y: ref{u}/i32, t: bool)\n            if t => return .Some(y)\n            let o: Option<ref/i32> = .Some(s)\n            return o\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(near, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("returned-cell-i", "    let m = func [s] ()\n        let z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (y: ref{u}/i32, t: bool)\n            if t => return .Some(y)\n            let o: Option<ref/i32> = .Some(s)\n            return o\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(near, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("kept-i", "    let m = func [s] ()\n        let z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (y: ref{u}/i32, t: bool)\n            var r: Option<ref/i32> = .Some(s)\n            if t => r = .Some(y)\n            return r\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(near, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("turn-i", "    let m = func [s] ()\n        let e0: Option<C{origin u0}> = .None\n        let e: Option<C{origin u}> = e0@move\n        return func [s] (y: ref{u}/i32, t: bool)\n            if t => return .Some(y)\n            let o: Option<ref/i32> = .Some(s)\n            return o\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(near, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("meet-i", "    let m = func [s] ()\n        let e: Option<C{origin u}> = .None\n        return func [s] (y: ref{u and s}/i32, t: bool)\n            if t => return .Some(y)\n            let o: Option<ref/i32> = .Some(s)\n            return o\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(near, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("lent-i", "    let m = func [s] ()\n        var z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (w: uniq/Cell<ref{u}/i32>, t: bool)\n            if t => return w.x\n            return s\n    let g = m()\n    var c = Cell.init(near)\n    let k = g(c@uniq, t)\n    hold(k)\n", "UnprovenOriginRelation_Kd: let k = g(c@uniq, t) | UnprovenConstraint_Kd: hold(k)")]
    [InlineData("lent-static-v", "    let m = func [s] ()\n        var z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (w: uniq/Cell<ref{u}/i32>, t: bool)\n            if t => return w.x\n            return s\n    let g = m()\n    var c = Cell.init(s)\n    let k = g(c@uniq, t)\n    let o: ref{static}/i32 = k\n", "")]
    [InlineData("lent-static-i", "    let m = func [s] ()\n        var z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (w: uniq/Cell<ref{u}/i32>, t: bool)\n            if t => return w.x\n            return s\n    let g = m()\n    var c = Cell.init(s)\n    let k = g(c@uniq, t)\n    hold(k)\n", "UnprovenConstraint_Kd: hold(k)")]
    [InlineData("kept-static-v", "    let m = func [s] ()\n        let z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (y: ref{u}/i32, t: bool)\n            var r: Option<ref/i32> = .Some(s)\n            if t => r = .Some(y)\n            return r\n    let g = m()\n    let k = g(s, t)\n    let o: Option<ref{static}/i32> = k\n", "")]
    [InlineData("kept-static-i", "    let m = func [s] ()\n        let z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (y: ref{u}/i32, t: bool)\n            var r: Option<ref/i32> = .Some(s)\n            if t => r = .Some(y)\n            return r\n    let g = m()\n    let k = g(s, t)\n    hold(k)\n", "UnprovenConstraint_Kd: hold(k)")]
    [InlineData("not-returned-v", "    let m = func [s] ()\n        let z: Cell<Array<ref{origin u}/i32>> = Cell.init([])\n        return func [s] (y: ref{u}/i32, t: bool)\n            let none: Option<ref/i32> = .None\n            var r: Option<ref/i32> = .Some(s)\n            if t => r = none\n            return r\n    let g = m()\n    let k = g(near, t)\n    hold(k)\n", "")]
    public void AnArgumentAtARegionWithoutAValueIsASourceOfAResult(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + EmptyCell + "func g(s: ref{static}/i32, near: ref{origin p}/i32, t: bool)\n" + body + "public func main() => ()\n", records);

    // Neighbours of the first program, in each of which near may come out beside s: stored in a later turn (turn) or given by a callee (call).
    [Theory]
    [InlineData("turn-i", "    let f = func [s, near] (t: bool)\n        var n: Option<ref/i32> = .None\n        var r: Option<ref/i32> = .Some(s)\n        var i = 0\n        while i < 3\n            let m: Option<ref/i32> = .Some(s)\n            r = if t => m else => n\n            n = .Some(near)\n            i += 1\n        return r\n    keep(f(t))\n", "keep(f(t))")]
    [InlineData("call-i", "    let f = func [s, near] (t: bool)\n        let n = some(near)\n        let m: Option<ref/i32> = .Some(s)\n        return if t => m else => n\n    keep(f(t))\n", "keep(f(t))")]
    public void AValueThatMayComeOutIsASourceOfAResult(string form, string body, string at)
        => CompilationTestHelper.AssertRecordsAtLines(form, Shelf + "func some(x: ref{origin q}/i32) -> Option<ref{q}/i32> => .Some(x)\nfunc g(t: bool, s: ref{static}/i32, near: ref{origin p}/i32)\n" + body + "public func main() => ()\n", "UnprovenOriginRelation_Kd: " + at);

    // SPEC 15.6.4, 15.8.2 (M's g1982 ruling 27): no Loan is held at the fixed Origin, so what a callee gives back over a callback's empty result
    // keeps none of the callback's input (opt, tup), nor over one of a raw Place (raw); a callback that gives its input back does (src), in one
    // branch too (mix), and one of two that share R (two), which then is a meet that names the fixed Origin beside the input's.
    [Theory]
    [InlineData("opt-v", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "")]
    [InlineData("tup-v", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return (1, o)\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "")]
    [InlineData("src-i", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .Some(x)\n        return o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("mix-i", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\nfunc g(b: bool)\n    var n: i32 = 1\n    let f = func [b] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return if b => .Some(x) else => o\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("raw-v", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R) -> R => f(x)\nfunc g(p: raw/i32)\n    var n: i32 = 1\n    let f = func [p] (x: ref/i32)\n        unsafe => return (*p)@ref\n    let y = app(n@ref, f)\n    n = 2\n    _ = peek(y)\n", "")]
    [InlineData("two-i", "func app<T, R>(x: ref{origin q}/T, f: (ref{q}/T) -> R, h: (ref{q}/T) -> R) -> R => f(x)\nfunc g()\n    var n: i32 = 1\n    let f = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .None\n        return o\n    let h = func [] (x: ref/i32)\n        let o: Option<ref/i32> = .Some(x)\n        return o\n    let y = app(n@ref, f, h)\n    n = 2\n    _ = peek(y@ref)\n", "ComparisonLoanConflict_Kd: n = 2")]
    public void NoLoanIsHeldAtTheFixedOriginOfAResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 15.8.2 (M's g1982 ruling 19): a Closure's own signature is Owned with each of its per-call Origins at `static`, those that its
    // inferred result publishes, or names from another Closure's, with those of its inputs (own, in, in-raw, fwd, fwd2), while what it captures
    // (in-cap), what its call gives (fwd2-res) and a region of the body that makes it, which its own header names (of, of-res), are still asked.
    [Theory]
    [InlineData("own-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    hold(f)\n", "")]
    [InlineData("in-v", "func g()\n    let f = func [] (x: ref/i32) => (Inv.init(), V.init())\n    hold(f)\n", "")]
    [InlineData("in-raw-v", "func g()\n    let f = func [] (p: raw/i32, x: ref/i32)\n        unsafe => return (*p)@ref\n    hold(f)\n", "")]
    [InlineData("in-cap-i", "func g(n: ref/i32)\n    let f = func [n] (x: ref/i32)\n        let z = n\n        return Inv.init()\n    hold(f)\n", "UnprovenConstraint_Kd: hold(f)")]
    [InlineData("fwd-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k)\n", "")]
    [InlineData("fwd2-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j)\n", "")]
    [InlineData("fwd2-res-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j())\n", "UnprovenConstraint_Kd: hold(j())")]
    [InlineData("of-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] (x: ref{m}/i32) -> i32 => 0\n    let o = f()\n    hold(o@move)\n", "UnprovenConstraint_Kd: hold(o@move)")]
    [InlineData("of-res-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{origin m}> = .None\n        return func [] () -> Option<C{m}> => .None\n    let o = f()\n    hold(o@move)\n", "UnprovenConstraint_Kd: hold(o@move)")]
    public void AClosuresOwnSignatureIsOwnedWhateverItsResultPublishes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);
}
