// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// PLAN G1418-O1 (SPEC 8.2.3, 15.2.2, 15.6.5): two Types that differ in Origins alone are one exactly where each pair of their Origins is proven
// equal in the view, whether or not a Type-identity premise stands in it: by `outlives` both ways (a chain, or `static`, included), never by
// one direction, by one pair of two, or by the bounds of a `var` region (`var-*-i`). The view is the scope's: a nested body reads the
// function around it, never the reverse. The same proof answers `T is U`, its negation, a concrete conformance and a premise of a
// parameter; two premises that it makes one are one candidate (`two-prem-v`). The function references pick the only candidate left (forms
// eqid, eqst, eqmt, eqml and noceq), whatever the order of the clauses and of the declarations.
public partial class TypeIdentityTest
{
    private const string OriginPair =
        "contract Has<E>\n    associate Z\n    func get(self: ref/Self) -> i32\nstruct E {origin p}\n    Self is Has<ref{p}/i32>\n    associate Z is i32\n    public let v: ref{p}/i32\n    public init(v: ref{p}/i32) => self.v = v\n    public func get(self: ref/Self) -> i32 => 0\n" +
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func has<T>(x: Option<T>, n: ref{origin k}/i32) -> i32\n    T is Has<ref{k}/i32>\n    return n@follow\nfunc hasr<T>(x: ref/T, n: ref{origin k}/i32) -> i32\n    T is Has<ref{k}/i32>\n    return n@follow\n" +
        "func same<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is U\n    return 0\nfunc diff<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is not U\n    return 0\n";

    private const string OriginPairReference =
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\n";

    [Theory]
    [InlineData("conf-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return has<E{a}>(.None, y)\n", "")]
    [InlineData("conf-swap-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin b outlives a\n    origin a outlives b\n    return has<E{a}>(.None, y)\n", "")]
    [InlineData("conf-ab-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    return has<E{a}>(.None, y)\n", "UnprovenConstraint_Kd: return has<E{a}>(.None, y)")]
    [InlineData("conf-ba-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin b outlives a\n    return has<E{a}>(.None, y)\n", "UnprovenConstraint_Kd: return has<E{a}>(.None, y)")]
    [InlineData("ref-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref{a}/i32, ref{b}/i32>(.None, .None)\n", "")]
    [InlineData("ref-exch-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref{b}/i32, ref{a}/i32>(.None, .None)\n", "")]
    [InlineData("inv-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "")]
    [InlineData("inv-ab-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)")]
    [InlineData("inv-static-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives static\n    origin b outlives static\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "")]
    [InlineData("inv-static-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives static\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)")]
    [InlineData("chain-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    origin a outlives b\n    origin b outlives c\n    origin c outlives a\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "")]
    [InlineData("chain-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    origin a outlives b\n    origin b outlives c\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)")]
    [InlineData("two-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref{a}/i32, ref{c}/i32), (ref{b}/i32, ref{c}/i32)>(.None, .None)\n", "")]
    [InlineData("two-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref{a}/i32, ref{c}/i32), (ref{b}/i32, ref{a}/i32)>(.None, .None)\n", "UnprovenConstraint_Kd: return same<(ref{a}/i32, ref{c}/i32), (ref{b}/i32, ref{a}/i32)>(.None, .None)")]
    [InlineData("not-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    return diff<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "NoApplicableOverload_Kd: return diff<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)")]
    [InlineData("prem-v", OriginPair + "func f<W>(w: ref/W, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    W is Has<ref{a}/i32>\n    origin a outlives b\n    origin b outlives a\n    return has<W>(.None, y)\n", "")]
    [InlineData("prem-i", OriginPair + "func f<W>(w: ref/W, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    W is Has<ref{a}/i32>\n    origin a outlives b\n    return has<W>(.None, y)\n", "UnprovenConstraint_Kd: return has<W>(.None, y)")]
    [InlineData("two-prem-v", OriginPair + "func f<W>(w: ref/W, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    W is Has<ref{a}/i32>\n    W is Has<ref{b}/i32>\n    origin a outlives b\n    origin b outlives a\n    return w.get()\n", "")]
    [InlineData("two-prem-i", OriginPair + "func f<W>(w: ref/W, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    W is Has<ref{a}/i32>\n    W is Has<ref{b}/i32>\n    origin a outlives b\n    return w.get()\n", "AmbiguousBinding_Kd: return w.get()")]
    [InlineData("let-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "")]
    [InlineData("let-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("var-late-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    let n = hasr(e@ref, y)\n    e = E.init(x)\n    return n\n", "UnprovenConstraint_Kd: let n = hasr(e@ref, y)")]
    [InlineData("var-early-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("inner-v", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin a outlives b\n    origin b outlives a\n    let c = func () -> i32 => same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n    return c()\n", "")]
    [InlineData("outer-i", OriginPair + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    func m(p: ref{origin c}/i32, q: ref{origin d}/i32) -> i32\n        origin c outlives d\n        origin d outlives c\n        return 0\n    return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref{a}/i32>, Inv<ref{b}/i32>>(.None, .None)")]
    [InlineData("eqid-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin p1 outlives q1\n    origin q1 outlives p1\n    let g: (Inv<ref{p1}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqid-exch-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin q1 outlives p1\n    origin p1 outlives q1\n    let g: (Inv<ref{q1}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref{p1}/i32>, Inv<ref{static}/i32>, Inv<ref{static}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-exch-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqml-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin p1 outlives q1\n    let w = if c => p else => q\n    let g: (Inv<ref{w}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqmt-v", OriginPairReference + "func host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    origin p1 outlives q1\n    var v = p\n    var w = v\n    w = q\n    let g: (Inv<ref{w}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = p\n    return 0\n", "")]
    [InlineData("noceq-v", OriginPairReference + "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: bool) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n    let b1: Option<ref{x}/ref{y}/i32> = .None\n    let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives p\n    let g: (Inv<ref{p}/i32>, Inv<ref{r}/i32>, Inv<ref{r}/i32>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    let g: (Inv<ref{p}/i32>, Inv<ref{r}/i32>, Inv<ref{r}/i32>) -> i32 = f\n    return 0\n", "AmbiguousBinding_Kd: let g: (Inv<ref{p}/i32>, Inv<ref{r}/i32>, Inv<ref{r}/i32>) -> i32 = f")]
    public void TypesThatDifferInOriginsAloneAreOneWhereEachPairIsProvenEqual(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1418-O1]", program + "()", records);
}
