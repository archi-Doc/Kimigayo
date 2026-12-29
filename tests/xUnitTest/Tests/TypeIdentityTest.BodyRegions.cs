// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.6, 15.6.5 (DECISIONS Q72; PLAN G3956): where one of two Origins that an identity or a Contract's argument compares at a use is, or holds, a region that the
// body infers, their equality is a relation of that body and is judged with all the others, those of later statements too; it takes no part in a candidate. Two finite Origins and
// two raw Borrows agree by the premises alone (TwoRawBorrowsNeverAgreeByBeingAnchors).
public partial class TypeIdentityTest
{
    private const string Boxes = "contract Hold<E>\n    func put(self: uniq/Self, e: E)\nstruct Box {origin c}\n    Self is Hold<ref{c}/i32>\n    public var v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func put(self: uniq/Self, e: ref{c}/i32) => self.v = e\nfunc store<B, E>(b: uniq/B, e: E)\n    B is Hold<E>\n    b.put(e@move)\ncontract Sink<E>\n    func take(self: uniq/Self, e: E) -> ()\nstruct Last {origin a, origin o}\n    a outlives o\n    Self is Sink<ref{a}/i32>\n    let s: uniq{o}/ref{a}/i32\n    public init(s: uniq{o}/ref{a}/i32) => self.s = s\n    public func take(self: uniq/Self, e: ref{a}/i32) -> () => self.s@follow = e\nfunc each<F>(x: ref{origin p}/i32, cb: uniq/F) -> ()\n    F is Sink<ref{p}/i32>\n    cb.take(x)\nfunc latest<T, U>(old: T, new: U) -> U\n    T is U\n    return old@move\nstruct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n    public func put<U>(self: uniq/Self, u: U)\n        U is T\n        self.v = u@move\ncontract Same<E>\n    func same(self: ref/Self, e: E) -> bool\nstruct Key {origin c}\n    Self is Same<ref{c}/i32>\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func same(self: ref/Self, e: ref{c}/i32) -> bool => self.v@follow == e@follow\nfunc ask<B, E>(b: ref/B, e: E) -> bool\n    B is Same<E>\n    return b.same(e@move)\n";

    private const string Opts = "group Fixed\n    public let ten: i32 = 10\ncontract Has\n    associate Item\nstruct Opt {origin d}\n    Self is Has\n    associate Item is Option<ref{d}/i32>\n    public init() => ()\nfunc put<J>(h: ref/J, cell: uniq/J.(Has).Item, y: Option<ref{origin b}/i32>) -> ()\n    J is Has\n    J.(Has).Item is Option<ref{b}/i32>\n    cell@follow = y\nfunc st<T>(v: T) -> Option<ref{static}/i32>\n    T is Option<ref{static}/i32>\n    return v@move\ncontract Conv<X>\n    func conv(self: ref/Self, x: X) -> Option<ref{static}/i32>\nstruct Cs\n    Self is Conv<Option<ref{static}/i32>>\n    public init() => ()\n    public func conv(self: ref/Self, x: Option<ref{static}/i32>) -> Option<ref{static}/i32> => x\nfunc sc<K, T>(k: K, v: T) -> Option<ref{static}/i32>\n    K is Conv<T>\n    return k.conv(v@move)\nfunc pair<T, U>(v: T, w: U) -> i32\n    T is Option<ref{static}/i32>\n    T is U\n    return 1\nfunc fill(c: uniq/Option<ref{origin a}/i32>, x: ref{a}/i32) -> () => c@follow = .Some(x)\nstruct S\n    public var x: i32\n    public init() => self.x = 7\n";

    private const string Meets = "contract Has\n    associate Item\nstruct One {origin d}\n    Self is Has\n    associate Item is ref{d}/i32\n    public init() => ()\nfunc one<J>(h: ref/J, y: ref{origin b}/i32) -> ref{b}/i32\n    J is Has\n    J.(Has).Item is ref{b}/i32\n    return y\nfunc or2<J>(h: ref/J, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    J is Has\n    J.(Has).Item is ref{b}/i32 or ref{c}/i32\n    return y@follow\nfunc apart<J, K>(h: ref/J, g: ref/K, y: ref{origin b}/i32) -> i32\n    J is Has\n    K is Has\n    J.(Has).Item is ref{b}/i32\n    K.(Has).Item is not ref{b}/i32\n    return 1\nfunc pick<J>(h: ref/J, y: ref{origin b}/i32) -> i32\n    J is Has\n    J.(Has).Item is ref{b}/i32\n    return 1\nfunc pick<J>(h: ref/J, y: ref{origin b}/i32, z: i32 = 0) -> i32\n    J is Has\n    return 2\nstruct Cw<T> {origin d}\n    public let g: Option<ref{d}/i32>\n    public init() => self.g = .None\n    Self is Has when T is ref{d}/i32\n        associate Item is ref{d}/i32\n";

    [Theory]
    // Valid: the holder is a `var`, whose Origin the body infers.
    [InlineData("box-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    return b.v@follow\n", "")]
    [InlineData("his-v", "func at(r: ref{origin w}/i32, s: uniq/ref{w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\n", "")]
    [InlineData("two-v", "func at(a: ref{origin e}/i32, b: ref{e}/i32) -> ref{e}/i32\n    var x = a\n    x = b\n    let y: ref{e}/i32 = b\n    return latest(x, y)\n", "")]
    [InlineData("mth-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    var c = Cell.init(one@ref)\n    c.put(two@ref)\n    return c.v@follow\n", "")]
    [InlineData("rsv-v", "func at(p: raw/i32, q: raw/i32, x: ref{origin k}/i32) -> ref{k}/i32\n    unsafe\n        var u = (*p)@ref\n        u = (*q)@ref\n        return latest(u, x)\n", "")]
    // Invalid: what comes in through the holder ends too early, is written, or belongs to another Origin of the caller.
    [InlineData("box-i", "func at() -> i32\n    let one: i32 = 1\n    var two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    two = 5\n    return b.v@follow\n", "ComparisonLoanConflict_Kd: two = 5")]
    [InlineData("box2-i", "func at() -> i32\n    let one: i32 = 1\n    var b = Box.init(one@ref)\n    if one == 1\n        let two: i32 = 2\n        store(b@uniq, two@ref)\n    return b.v@follow\n", "ComparisonLoanConflict_Kd: let two: i32 = 2")]
    [InlineData("his-i", "func at(r: ref{origin q}/i32, s: uniq/ref{origin w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\n", "UnprovenOriginRelation_Kd: var f = Last.init(s) | UnprovenOriginRelation_Kd: each(r, f@uniq)")]
    [InlineData("rsv-i", "func at(p: raw/i32, x: ref{origin k}/i32) -> ref{k}/i32\n    let l: i32 = 7\n    unsafe\n        var u = (*p)@ref\n        u = l@ref\n        return latest(u, x)\n", "UnsatisfiedOriginRelation_Kd: return latest(u, x)")]
    [InlineData("env-var-v", "func at() -> i32\n    let one: i32 = 1\n    let two: i32 = 2\n    let g = func [one, two] () -> i32\n        var v = one@ref\n        return latest(v, two@ref)@follow\n    return g()\n", "")]
    // Two finite Origins, and two raw Borrows, agree by the premises alone (DECISIONS Q72).
    [InlineData("let-v", "func at() -> bool\n    let one: i32 = 1\n    let two: i32 = 2\n    let b = Key.init(one@ref)\n    return ask(b@ref, two@ref)\n", "UnprovenConstraint_Kd: return ask(b@ref, two@ref)")]
    [InlineData("env-own", "struct R\n    public var n: i32\n    public init() => self.n = 1\nfunc eat(r: R) -> i32 => r.n\nfunc at() -> i32\n    let r = R.init()\n    let one: i32 = 1\n    let two: i32 = 2\n    let g = func [r@move, one, two] () -> i32\n        let n = latest(one@ref, two@ref)@follow\n        return n + eat(r@move)\n    return g@move()\n", "UnprovenConstraint_Kd: let n = latest(one@ref, two@ref)@follow")]
    [InlineData("two-r", "func at(p: raw/i32, q: raw/i32) -> ()\n    unsafe\n        var b = Box.init((*p)@ref)\n        let c = (*p)@ref\n        let d = (*q)@ref\n        let r = latest(c, d)\n", "UnprovenConstraint_Kd: let r = latest(c, d)")]
    public void AHolderTakesWhatItsRegionHolds(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Boxes + body + "public func main() => ()\n", records);

    [Theory]
    // One region of the body, and every relation on it: a chain through it from k to static, wherever its two halves stand.
    [InlineData("two-ids-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return st(c)\n", "UnprovenOriginRelation_Kd: return st(c)")]
    [InlineData("two-lop-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    var r: Option<ref{static}/i32> = .None\n    var i: i32 = 0\n    while i < 2\n        r = st(c)\n        put(Opt.init()@ref, c@uniq, .Some(x))\n        i = i + 1\n    return r\n", "UnprovenOriginRelation_Kd: r = st(c)")]
    [InlineData("con-arg-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return sc(Cs.init(), c)\n", "UnprovenOriginRelation_Kd: return sc(Cs.init(), c)")]
    // INVALID, reported as a limit of a region that a nested body reads by its value.
    [InlineData("nst-get-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    let g = func [c] () => st(c)\n    return g()\n", "Unsupported_Kd: let g = func [c] () => st(c)")]
    [InlineData("nst-put-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var c: Option<ref/i32> = .None\n    var w = func [c@uniq, x] () => put(Opt.init()@ref, c, .Some(x))\n    w()\n    return st(c)\n", "UnprovenOriginRelation_Kd: var w = func [c@uniq, x] () => put(Opt.init()@ref, c, .Some(x))")]
    [InlineData("chn-k-v", "func at(x: ref{origin k}/i32) -> Option<ref{k}/i32>\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(x))\n    return c\n", "")]
    [InlineData("lon-arr-i", "func at() -> i32\n    var n: Array<i32> = [343, 0, 0]\n    var c: Option<ref/i32> = .None\n    put(Opt.init()@ref, c@uniq, .Some(n[0]@ref))\n    n = [1, 2, 3]\n    return match c\n        .Some(let x) => x@follow\n        .None => 0\n", "ComparisonLoanConflict_Kd: n = [1, 2, 3]")]
    [InlineData("rbv-id-i", "func at(q: uniq/S) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .Some(Fixed.ten@ref)\n    v = .Some(q.x@ref)\n    return st(v)\n", "UnprovenOriginRelation_Kd: return st(v)")]
    [InlineData("rbr-id-i", "func at(q: uniq/S) -> Option<ref{static}/i32>\n    let u: Option<ref/i32> = .Some(q.x@ref)\n    return st(u)\n", "UnprovenConstraint_Kd: return st(u)")]
    // Statements after the use count as those before it.
    [InlineData("nc1-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    v = .Some(x)\n    return s\n", "UnprovenOriginRelation_Kd: let s = st(v)")]
    [InlineData("nc3-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    v = .Some(Fixed.ten@ref)\n    return s\n", "")]
    [InlineData("nc5-i", "func at() -> i32\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    w = .Some(l@ref)\n    return pair(v, w)\n", "UnsatisfiedOriginRelation_Kd: return pair(v, w)")]
    [InlineData("nc6-v", "func at() -> i32\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    return pair(v, w)\n", "")]
    [InlineData("nc7-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    let s = st(v)\n    fill(v@uniq, l@ref)\n    return s\n", "UnsatisfiedOriginRelation_Kd: let s = st(v)")]
    [InlineData("nc8-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    let g = func [v] () -> Option<ref{static}/i32> => st(v)\n    v = .Some(l@ref)\n    return g()\n", "UnprovenOriginRelation_Kd: let g = func [v] () -> Option<ref{static}/i32> => st(v)")]
    [InlineData("nc9-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .Some(Fixed.ten@ref)\n    let g = func [v] () -> Option<ref{static}/i32> => st(v)\n    return g()\n", "")]
    [InlineData("nc10-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    let l: i32 = 7\n    var v: Option<ref/i32> = .None\n    var w: Option<ref/i32> = .None\n    var s: Option<ref{static}/i32> = .None\n    var n: i32 = 0\n    while n < 3\n        s = st(v)\n        v = w\n        w = .Some(l@ref)\n        n = n + 1\n    return s\n", "UnsatisfiedOriginRelation_Kd: s = st(v)")]
    [InlineData("nc11-i", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    let s = sc(Cs.init(), v)\n    v = .Some(x)\n    return s\n", "UnprovenOriginRelation_Kd: let s = sc(Cs.init(), v)")]
    [InlineData("nc12-v", "func at(x: ref{origin k}/i32) -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    v = .Some(Fixed.ten@ref)\n    return sc(Cs.init(), v)\n", "")]
    public void EveryRelationOfARegionIsJudgedTogether(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Opts + body + "public func main() => ()\n", records);

    [Theory]
    // A meet that holds a region: every operand of the longer end outlives the whole shorter one.
    [InlineData("i1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    var w = f\n    w = e\n    let m: ref{s and v and w}/i32 = w\n    return one<One{s}>(One{s}.init()@ref, m)@follow\n", "")]
    [InlineData("j1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    var w = f\n    let m: ref{s and v}/i32 = v\n    return one<One{s and w}>(One{s and w}.init()@ref, m)@follow\n", "")]
    [InlineData("h1-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    var v = e\n    var w = f\n    let m: ref{v and w}/i32 = v\n    let r = one<One{v}>(One{v}.init()@ref, m)\n    let q = one<One{w}>(One{w}.init()@ref, m)\n    return r@follow + q@follow\n", "UnprovenOriginRelation_Kd: let r = one<One{v}>(One{v}.init()@ref, m) | UnprovenOriginRelation_Kd: let q = one<One{w}>(One{w}.init()@ref, m)")]
    [InlineData("h2-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 1\n    var v = e\n    var w = k@ref\n    let m: ref{v and w}/i32 = w\n    return one<One{v}>(One{v}.init()@ref, m)@follow\n", "UnsatisfiedOriginRelation_Kd: return one<One{v}>(One{v}.init()@ref, m)@follow")]
    [InlineData("ov1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = f\n    let m: ref{s and v}/i32 = v\n    return pick<One{s}>(One{s}.init()@ref, m)\n", "")]
    [InlineData("or2m-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    var v = f\n    let m: ref{e1 and v}/i32 = v\n    return or2<One{e1}>(One{e1}.init()@ref, m, e)\n", "")]
    // Nothing is left to the body where the answer would choose: a negation, the condition of a path.
    [InlineData("nt-pn-i", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let m: ref{s and v}/i32 = v\n    return apart<One{s}, One{s}>(One{s}.init()@ref, One{s}.init()@ref, m)\n", "NoApplicableOverload_Kd: return apart<One{s}, One{s}>(One{s}.init()@ref, One{s}.init()@ref, m)")]
    [InlineData("cc1-v", "func at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let h: Cw<ref{s and v}/i32>{s} = Cw.init()\n    return one<Cw<ref{s and v}/i32>{s}>(h@ref, s)@follow\n", "UnprovenConstraint_Kd: return one<Cw<ref{s and v}/i32>{s}>(h@ref, s)@follow")]
    public void AMeetWithARegionAgreesOperandByOperand(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G3956]", Meets + body + "public func main() => ()\n", records);

    // Two references of one Contract that differ in an Origin, by two conformances or two premises: none is chosen, so nothing is left to the body, in every order of the declarations.
    [Theory]
    [InlineData("tw-i", "contract Eats<A>\ncontract Np<A>: Eats<A>\ncontract Nq<A>: Eats<A>\nstruct Tw {origin a, origin b}\n    Self is Np<ref{a}/i32>\n    Self is Nq<ref{b}/i32>\n    public init() => ()\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = s\n    return want<Tw{a: e1, b: f1}, ref{v}/i32>(Tw{a: e1, b: f1}.init()@ref, v)\npublic func main() => ()\n", "UnprovenConstraint_Kd: return want<Tw{a: e1, b: f1}, ref{v}/i32>(Tw{a: e1, b: f1}.init()@ref, v)")]
    [InlineData("tw-v", "contract Eats<A>\ncontract Np<A>: Eats<A>\ncontract Nq<A>: Eats<A>\nstruct Tw {origin a, origin b}\n    Self is Np<ref{a}/i32>\n    Self is Nq<ref{b}/i32>\n    public init() => ()\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc at(e: ref{origin e1}/i32, f: ref{origin f1}/i32) -> i32\n    let k: i32 = 5\n    let s = k@ref\n    var v = e\n    let m: ref{s and v}/i32 = v\n    return want<Tw{a: s, b: f1}, ref{s and v}/i32>(Tw{a: s, b: f1}.init()@ref, m)\npublic func main() => ()\n", "UnprovenConstraint_Kd: return want<Tw{a: s, b: f1}, ref{s and v}/i32>(Tw{a: s, b: f1}.init()@ref, m)")]
    [InlineData("tp", "contract Eats<A>\nfunc want<K, X>(k: ref/K, x: X) -> i32\n    K is Eats<X>\n    return 1\nfunc gen<X>(x: ref/X, p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    X is Eats<ref{a}/i32>\n    X is Eats<ref{b}/i32>\n    let k: i32 = 5\n    let s = k@ref\n    var v = p\n    let m: ref{s and v}/i32 = v\n    return want<X, ref{s and v}/i32>(x, m)\npublic func main() => ()\n", "UnprovenConstraint_Kd: return want<X, ref{s and v}/i32>(x, m)")]
    public void OfSeveralConformancesNoneIsChosenByARegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder($"{form} [G3956]", program, records);

    // The values that came in through the regions, natively; a warm rebind of these bodies, whose uses leave their relations again, allocates nothing.
    private const string Held = "func through(r: ref{origin w}/i32, s: uniq/ref{w}/i32) -> ()\n    var f = Last.init(s)\n    each(r, f@uniq)\nfunc kept() -> Option<ref{static}/i32>\n    var v: Option<ref/i32> = .None\n    v = .Some(Fixed.ten@ref)\n    return sc(Cs.init(), v)\npublic func main()\n    let one: i32 = 1\n    let two: i32 = 2\n    var b = Box.init(one@ref)\n    store(b@uniq, two@ref)\n    var t = one@ref\n    through(two@ref, t@uniq)\n    var c = Cell.init(one@ref)\n    c.put(two@ref)\n    let n = match kept()\n        .Some(let x) => x@follow\n        .None => 0\n    Console.writeLine(\"\\(b.v@follow) \\(t@follow) \\(c.v@follow) \\(n)\")\n";

    [Fact]
    public void AHolderGivesWhatItWasGiven() => ScalarEmissionTest.EmitFixture("TypeIdentityBodyRegion", Boxes + Opts + Held, "2 2 2 10\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfRelationsLeftToABodyAllocatesNothing()
    {
        var c = CompilationTestHelper.BindSuccess(Boxes + Opts + Held);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }
}
