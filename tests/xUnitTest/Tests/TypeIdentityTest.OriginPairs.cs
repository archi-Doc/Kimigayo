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
        "contract Has<E>\n    associate Z\n    func get(self: ref/Self) -> i32\nstruct E {p}\n    Self is Has<ref/i32 during p>\n    associate Z is i32\n    public let v: ref/i32 during p\n    public init(v: ref/i32 during p) => self.v = v\n    public func get(self: ref/Self) -> i32 => 0\n" +
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func has<T>(x: Option<T>, n: ref/i32 during k) -> i32\n    T is Has<ref/i32 during k>\n    return n@follow\nfunc hasr<T>(x: ref/T, n: ref/i32 during k) -> i32\n    T is Has<ref/i32 during k>\n    return n@follow\n" +
        "func same<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is U\n    return 0\nfunc diff<T, U>(x: Option<T>, y: Option<U>) -> i32\n    T is not U\n    return 0\n";

    private const string OriginPairReference =
        "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
        "func f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\n";

    [Theory]
    [InlineData("conf-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return has<E during a>(.None, y)\n", "")]
    [InlineData("conf-swap-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    origin a outlives b\n    return has<E during a>(.None, y)\n", "")]
    [InlineData("conf-ab-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    return has<E during a>(.None, y)\n", "UnprovenConstraint_Kd: return has<E during a>(.None, y)")]
    [InlineData("conf-ba-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    return has<E during a>(.None, y)\n", "UnprovenConstraint_Kd: return has<E during a>(.None, y)")]
    [InlineData("ref-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref/i32 during a, ref/i32 during b>(.None, .None)\n", "")]
    [InlineData("ref-exch-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<ref/i32 during b, ref/i32 during a>(.None, .None)\n", "")]
    [InlineData("inv-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("inv-ab-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("inv-static-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives static\n    origin b outlives static\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("inv-static-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives static\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("chain-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives c\n    origin c outlives a\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "")]
    [InlineData("chain-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives c\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("two-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during c)>(.None, .None)\n", "")]
    [InlineData("two-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b, z: ref/i32 during c) -> i32\n    origin a outlives b\n    origin b outlives a\n    return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during a)>(.None, .None)\n", "UnprovenConstraint_Kd: return same<(ref/i32 during a, ref/i32 during c), (ref/i32 during b, ref/i32 during a)>(.None, .None)")]
    [InlineData("not-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    return diff<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "NoApplicableOverload_Kd: return diff<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("prem-v", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    origin a outlives b\n    origin b outlives a\n    return has<W>(.None, y)\n", "")]
    [InlineData("prem-i", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    origin a outlives b\n    return has<W>(.None, y)\n", "UnprovenConstraint_Kd: return has<W>(.None, y)")]
    [InlineData("two-prem-v", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    W is Has<ref/i32 during b>\n    origin a outlives b\n    origin b outlives a\n    return w.get()\n", "")]
    [InlineData("two-prem-i", OriginPair + "func f<W>(w: ref/W, x: ref/i32 during a, y: ref/i32 during b) -> i32\n    W is Has<ref/i32 during a>\n    W is Has<ref/i32 during b>\n    origin a outlives b\n    return w.get()\n", "AmbiguousBinding_Kd: return w.get()")]
    [InlineData("let-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "")]
    [InlineData("let-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    let e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("var-late-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    let n = hasr(e@ref, y)\n    e = E.init(x)\n    return n\n", "UnprovenConstraint_Kd: let n = hasr(e@ref, y)")]
    [InlineData("var-early-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin b outlives a\n    var e = E.init(y)\n    e = E.init(x)\n    return hasr(e@ref, y)\n", "UnprovenConstraint_Kd: return hasr(e@ref, y)")]
    [InlineData("inner-v", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    origin a outlives b\n    origin b outlives a\n    let c = func () -> i32 => same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n    return c()\n", "")]
    [InlineData("outer-i", OriginPair + "func f(x: ref/i32 during a, y: ref/i32 during b) -> i32\n    func m(p: ref/i32 during c, q: ref/i32 during d) -> i32\n        origin c outlives d\n        origin d outlives c\n        return 0\n    return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)\n", "UnprovenConstraint_Kd: return same<Inv<ref/i32 during a>, Inv<ref/i32 during b>>(.None, .None)")]
    [InlineData("eqid-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    origin q1 outlives p1\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqid-exch-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin q1 outlives p1\n    origin p1 outlives q1\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during static>, Inv<ref/i32 during static>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqst-exch-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqml-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    let w = if c => p else => q\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\n", "")]
    [InlineData("eqmt-v", OriginPairReference + "func host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    origin p1 outlives q1\n    var v = p\n    var w = v\n    w = q\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    v = p\n    return 0\n", "")]
    [InlineData("noceq-v", OriginPairReference + "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1, c: bool) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n        origin x.s == y.s\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives p\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\n", "")]
    [InlineData("one-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: U, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\n", "AmbiguousBinding_Kd: let g: (Inv<ref/i32 during p>, Inv<ref/i32 during r>, Inv<ref/i32 during r>) -> i32 = f")]
    public void TypesThatDifferInOriginsAloneAreOneWhereEachPairIsProvenEqual(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1418-O1]", program + "()", records);

    // SPEC 8.2.3, 8.5.3 (PLAN G3285): families bound to each other, or to themselves with their Origins turned, are one Type at each application, and
    // every spelling of it has one form, whichever Contract and whichever family stands first and whether or not a premise names one application:
    // the call's fit compares two forms. Fail-before (both clauses in the supply): InternalInvariant_Kd at the call. A family that is built of
    // itself is the premises' own error, and Y is another Type.
    [Theory]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "Z(o, p) is Self.(Fam).X(o, p)|X(o, p) is Self.(Fam).Z(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)", "X", "", "")]
    [InlineData("X Z Y", "Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).X(e, f) is Q\n", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).Z(e, f) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("Y Z X", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).Y(o, p)|Y(o, p) is Self.(Fam).X(o, p)", "X", "", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(p, o)|Z(o, p) is Self.(Fam).X(o, p)", "X", "    T.(Fam).Z(f, e) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).X(p, o)", "X", "    T.(Fam).X(e, f) is Q\n", "")]
    [InlineData("X Z Y", "X(o, p) is Self.(Fam).Z(o, p)|Z(o, p) is Self.(Fam).X(o, p)", "Y", "", "NoApplicableOverload_Kd: h<T>(x, q, r)")]
    [InlineData("X Z Y", "X(o, p) is Option<Self.(Fam).Z(p, o)>|Z(o, p) is Self.(Fam).X(o, p)", "X", "", "InvalidConstraint_Kd: func h<T>(x: ref/T.(Fam).X(z, y), q: ref/i32 during z, r: ref/i32 during y) -> () | InvalidConstraint_Kd: func g<T>(x: ref/T.(Fam).X(e, f), q: ref/i32 during e, r: ref/i32 during f) -> ()")]
    public void FamiliesBoundToEachOtherHaveOneForm(string families, string clauses, string parameter, string premise, string records)
    {
        var bound = clauses.Split('|');
        var contracts = string.Concat(bound.Select(static (clause, i) => $"contract P{i}: Fam\n    associate Fam.{clause}\n"));
        var premises = string.Concat(bound.Select(static (_, i) => $"    T is P{i}\n"));
        var named = string.Concat(families.Split(' ').Select(static name => $"    associate {name}(a, b)\n"));
        var program = $"contract Q\n    associate N\ncontract Fam\n{named}{contracts}" +
            $"func h<T>(x: ref/T.(Fam).{parameter}(z, y), q: ref/i32 during z, r: ref/i32 during y) -> ()\n{premises}    ()\n" +
            $"func g<T>(x: ref/T.(Fam).X(e, f), q: ref/i32 during e, r: ref/i32 during f) -> ()\n{premises}{premise}    h<T>(x, q, r)\n    ()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"{families}: {clauses} [G3285]", program, records);
    }
}
