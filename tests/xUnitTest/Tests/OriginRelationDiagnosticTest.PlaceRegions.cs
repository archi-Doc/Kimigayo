// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The regions of a place (SPEC 4.3.1 Places, 14.9.2 steps 2-3, 15.3.6): one at each contravariant position where its typed parts differ, valued at the place's
// end, and those of a waited part, which its own call fixes.
public partial class OriginRelationDiagnosticTest
{
    private const string PlaceHead = "struct E {s}\n    public let call: Option<(ref/i32 during s) -> i32>\n    public init(call: Option<(ref/i32 during s) -> i32>) => self.call = call@move\nfunc tell(e: E{m}, x: ref/i32 during m.s) -> i32 => 1\n";
    private const string PlaceF = "func f(a: E{p}, b: E{q}, x: ref/i32, c: bool) -> i32\n";
    private const string PlaceP = "    origin x outlives p.s\n";
    private const string PlaceQ = "    origin x outlives q.s\n";
    private const string PlaceOption = "func telloo(e: Option<E during m>, x: ref/i32 during m) -> i32 => 1\n";
    private const string PlaceOwned = "func mko<T>() -> Option<T>\n    T is Owned\n    return .None\n";
    private const string PlaceIdentity = "func mki<T>() -> Option<T>\n    T is E during static\n    return .None\n";
    private const string PlaceOf = "func of<T, F>(f: F) -> Option<T>\n    F is Callable<(T) -> i32>\n    return .None\n";
    private const string PlaceBoth = "func both(e: E during m, g: E during m, x: ref/i32 during m) -> i32 => 1\n";
    private const string PlaceEquatable = "struct K {s}\n    Self is Equatable\n    public let call: Option<(ref/i32 during s) -> i32>\n    public init(call: Option<(ref/i32 during s) -> i32>) => self.call = call@move\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";
    private const string PlaceLater = "func swe(o: uniq/E{m}, g: E during m.s) -> i32 => 1\nfunc f(a: E{p}, b: E{q}, h: E{r}, c: bool) -> i32\n    origin p.s outlives q.s\n";
    private const string PlaceHeld = "    let j = if c => a@move else => b@move\n";

    // Each end of a place gives the region its lower bounds, one per part, and what holds the value asks the rest: valid where `x` outlives both. The five ends:
    // a join (join), an array literal without and with an expected element Type (array, array-typed), a Dictionary literal (dictionary) and an operand of a
    // comparison (operand-l: two operands that differ in Origins alone are 13.4's limit). covariant: the meet, as before; referent, borrow: a contravariant
    // position below a borrow, as a value and as an argument's operand; two: two regions of one place, the parts in both orders; order: two functions, whose
    // places have the same paths, in both orders of the text.
    // later: one more bound, asked of a place's region after its end valued it (`@uniq` equates the region with the callee's), is judged against the value; what
    // that does not prove is the located limit, as another value might have done; r.s, which must outlive the value, fails for each value (later-equal-i).
    // owned, identity, callable: a call without a bound of its own takes its place's Origins, before its Constraints are judged, at every variance and in both
    // orders of the branches (O-1175 (A)); own-bounds: one with bounds of its own does not.
    [Theory]
    [InlineData("join-v", PlaceHead + PlaceF + PlaceP + PlaceQ + PlaceHeld + "    return tell(j@move, x)\n", "")]
    [InlineData("join-i", PlaceHead + PlaceF + PlaceP + PlaceHeld + "    return tell(j@move, x)\n", "UnprovenOriginRelation@7:13")]
    [InlineData("array-v", PlaceHead + "func all(e: Array<E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + PlaceQ + "    let j = [a@move, b@move]\n    return all(j@move, x)\n", "")]
    [InlineData("array-i", PlaceHead + "func all(e: Array<E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + "    let j = [a@move, b@move]\n    return all(j@move, x)\n", "UnprovenOriginRelation@8:22")]
    [InlineData("array-typed-v", PlaceHead + "func all(e: Array<E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + PlaceQ + "    let j: Array<E> = [a@move, b@move]\n    return all(j@move, x)\n", "")]
    [InlineData("array-typed-i", PlaceHead + "func all(e: Array<E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + "    let j: Array<E> = [a@move, b@move]\n    return all(j@move, x)\n", "UnprovenOriginRelation@8:32")]
    [InlineData("dictionary-v", PlaceHead + "func all(e: Dictionary<string, E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + PlaceQ + "    let j = [\"k\": a@move, \"l\": b@move]\n    return all(j@move, x)\n", "")]
    [InlineData("dictionary-i", PlaceHead + "func all(e: Dictionary<string, E during m>, x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + "    let j = [\"k\": a@move, \"l\": b@move]\n    return all(j@move, x)\n", "UnprovenOriginRelation@8:32")]
    [InlineData("operand-l", PlaceEquatable + "func f(a: K{p}, b: K{q}, t: ((K{w}, i32), i32), c: bool) -> bool\n    origin w.s outlives p.s\n    origin w.s outlives q.s\n    return ((if c => (a@move, 1) else => (b@move, 1)), 2) == t\n", "Unsupported@9:12")]
    [InlineData("covariant-v", PlaceHead + "func f(a: ref/i32, b: ref/i32, w: ref/i32, c: bool) -> ref/i32 during w\n    origin a outlives w\n    origin b outlives w\n    let j = if c => (a, 1) else => (b, 2)\n    return j.0\n", "")]
    [InlineData("covariant-i", PlaceHead + "func f(a: ref/i32, b: ref/i32, w: ref/i32, c: bool) -> ref/i32 during w\n    origin a outlives w\n    let j = if c => (a, 1) else => (b, 2)\n    return j.0\n", "UnprovenOriginRelation@8:12")]
    [InlineData("referent-v", PlaceHead + PlaceOption + "func none<T>(t: ref/T) -> Option<T> => .None\nfunc f(a: ref/(E{p}), b: ref/(E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    return telloo(none(if c => a else => b), x)\n", "")]
    [InlineData("referent-i", PlaceHead + PlaceOption + "func none<T>(t: ref/T) -> Option<T> => .None\nfunc f(a: ref/(E{p}), b: ref/(E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + "    return telloo(none(if c => a else => b), x)\n", "UnprovenOriginRelation@9:24")]
    [InlineData("borrow-v", PlaceHead + "func peek(e: ref/(E during m), x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + PlaceQ + "    return peek(if c => a@ref else => b@ref, x)\n", "")]
    [InlineData("borrow-i", PlaceHead + "func peek(e: ref/(E during m), x: ref/i32 during m) -> i32 => 1\n" + PlaceF + PlaceP + "    return peek(if c => a@ref else => b@ref, x)\n", "UnprovenOriginRelation@8:17")]
    [InlineData("two-v", PlaceHead + PlaceBoth + "func f(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    origin x outlives v.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\n", "")]
    [InlineData("two-i", PlaceHead + PlaceBoth + "func f(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\n", "UnprovenOriginRelation@10:13")]
    [InlineData("two-swap-v", PlaceHead + PlaceBoth + "func f(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    origin x outlives v.s\n    let j = if c => b@move else => a@move\n    return both(j.0@move, j.1@move, x)\n", "")]
    [InlineData("two-swap-i", PlaceHead + PlaceBoth + "func f(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    let j = if c => b@move else => a@move\n    return both(j.0@move, j.1@move, x)\n", "UnprovenOriginRelation@10:13")]
    [InlineData("order-v", PlaceHead + PlaceBoth + "func one(a: (i32, E{p}), b: (i32, E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + PlaceHeld + "    return tell(j.1@move, x)\nfunc two(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    origin x outlives v.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\n", "")]
    [InlineData("order-swap-v", PlaceHead + PlaceBoth + "func two(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    origin x outlives v.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\nfunc one(a: (i32, E{p}), b: (i32, E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + PlaceHeld + "    return tell(j.1@move, x)\n", "")]
    [InlineData("order-i", PlaceHead + PlaceBoth + "func one(a: (i32, E{p}), b: (i32, E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceHeld + "    return tell(j.1@move, x)\nfunc two(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\n", "UnprovenOriginRelation@8:13 UnprovenOriginRelation@14:13")]
    [InlineData("order-swap-i", PlaceHead + PlaceBoth + "func two(a: (E{p}, E{r}), b: (E{q}, E{v}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n" + PlaceHeld + "    return both(j.0@move, j.1@move, x)\nfunc one(a: (i32, E{p}), b: (i32, E{q}), x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceHeld + "    return tell(j.1@move, x)\n", "UnprovenOriginRelation@10:13 UnprovenOriginRelation@14:13")]
    [InlineData("later-proven", PlaceHead + PlaceLater + "    origin p.s outlives r.s\n    return swe((if c => a@move else => b@move)@uniq, h@move)\n", "")]
    [InlineData("later", PlaceHead + PlaceLater + "    return swe((if c => a@move else => b@move)@uniq, h@move)\n", "Unsupported@8:54")]
    [InlineData("later-swap", PlaceHead + PlaceLater + "    return swe((if c => b@move else => a@move)@uniq, h@move)\n", "Unsupported@8:54")]
    [InlineData("later-equal", PlaceHead + "func same(o: uniq/E{m}, g: uniq/(E during m.s)) -> i32 => 1\nfunc f(a: E{p}, b: E{q}, h: uniq/E{r}, c: bool) -> i32\n    origin p.s outlives q.s\n    origin r.s outlives p.s\n    return same((if c => a@move else => b@move)@uniq, h@move)\n", "Unsupported@9:17")]
    [InlineData("later-equal-i", PlaceHead + "func same(o: uniq/E{m}, g: uniq/(E during m.s)) -> i32 => 1\nfunc f(a: E{p}, b: E{q}, h: uniq/E{r}, c: bool) -> i32\n    origin p.s outlives q.s\n    origin r.s outlives q.s\n    return same((if c => a@move else => b@move)@uniq, h@move)\n", "Unsupported@9:17 UnprovenOriginRelation@9:17")]
    [InlineData("owned-v", PlaceHead + PlaceOwned + "func f(o: Option<E during static>, c: bool) -> i32\n    let j = if c => o@move else => mko()\n    return 1\n", "")]
    [InlineData("owned-i", PlaceHead + PlaceOwned + "func f(o: Option<E{p}>, c: bool) -> i32\n    let j = if c => o@move else => mko()\n    return 1\n", "UnprovenConstraint@9:36")]
    [InlineData("owned-swap-v", PlaceHead + PlaceOwned + "func f(o: Option<E during static>, c: bool) -> i32\n    let j = if c => mko() else => o@move\n    return 1\n", "")]
    [InlineData("identity-v", PlaceHead + PlaceIdentity + "func f(o: Option<E during static>, c: bool) -> i32\n    let j = if c => o@move else => mki()\n    return 1\n", "")]
    [InlineData("identity-i", PlaceHead + PlaceIdentity + "func f(o: Option<E{p}>, c: bool) -> i32\n    let j = if c => o@move else => mki()\n    return 1\n", "UnprovenConstraint@9:36")]
    [InlineData("identity-swap-v", PlaceHead + PlaceIdentity + "func f(o: Option<E during static>, c: bool) -> i32\n    let j = if c => mki() else => o@move\n    return 1\n", "")]
    [InlineData("owned-covariant-v", PlaceHead + PlaceOwned + "func f(o: Option<ref/i32 during static>, c: bool) -> i32\n    let j = if c => o else => mko()\n    return 1\n", "")]
    [InlineData("owned-covariant-i", PlaceHead + PlaceOwned + "func f(o: Option<ref/i32 during p>, c: bool) -> i32\n    let j = if c => o else => mko()\n    return 1\n", "UnprovenConstraint@9:31")]
    [InlineData("owned-covariant-swap-v", PlaceHead + PlaceOwned + "func f(o: Option<ref/i32 during static>, c: bool) -> i32\n    let j = if c => mko() else => o\n    return 1\n", "")]
    [InlineData("callable-invariant-v", PlaceHead + "func put(w: uniq/(ref/i32 during m), x: ref/i32 during m) -> i32 => 1\n" + PlaceOf + "func f(o: Option<uniq/(ref/i32 during p) during r>, x: ref/i32 during p, c: bool) -> i32\n    let j = if c => o@move else => of(func [x] (e) => put(e@move, x))\n    return 1\n", "")]
    [InlineData("callable-invariant-i", PlaceHead + "func put(w: uniq/(ref/i32 during m), x: ref/i32 during m) -> i32 => 1\n" + PlaceOf + "func f(o: Option<uniq/(ref/i32 during p) during r>, x: ref/i32, c: bool) -> i32\n    let j = if c => o@move else => of(func [x] (e) => put(e@move, x))\n    return 1\n", "UnprovenOriginRelation@10:67")]
    [InlineData("callable-v", PlaceHead + PlaceOf + "func f(o: Option<E{p}>, x: ref/i32, c: bool) -> i32\n" + PlaceP + "    let j = if c => o@move else => of(func [x] (e) => tell(e@move, x))\n    return 1\n", "")]
    [InlineData("callable-i", PlaceHead + PlaceOf + "func f(o: Option<E{p}>, x: ref/i32, c: bool) -> i32\n    let j = if c => o@move else => of(func [x] (e) => tell(e@move, x))\n    return 1\n", "UnprovenOriginRelation@9:60")]
    [InlineData("callable-swap-v", PlaceHead + PlaceOf + "func f(o: Option<E{p}>, x: ref/i32, c: bool) -> i32\n" + PlaceP + "    let j = if c => of(func [x] (e) => tell(e@move, x)) else => o@move\n    return 1\n", "")]
    [InlineData("own-bounds-v", PlaceHead + PlaceOption + "func lk<T>(x: Option<T>, y: Option<T>) -> Option<T> => x@move\nfunc f(o: Option<E{p}>, b: E{q}, d: E{r}, x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    origin x outlives r.s\n    let j = if c => o@move else => lk(.Some(b@move), .Some(d@move))\n    return telloo(j@move, x)\n", "")]
    [InlineData("own-bounds-i", PlaceHead + PlaceOption + "func lk<T>(x: Option<T>, y: Option<T>) -> Option<T> => x@move\nfunc f(o: Option<E{p}>, b: E{q}, d: E{r}, x: ref/i32, c: bool) -> i32\n" + PlaceP + PlaceQ + "    let j = if c => o@move else => lk(.Some(b@move), .Some(d@move))\n    return telloo(j@move, x)\n", "UnprovenOriginRelation@10:60")]
    public void APlacesRegionHasItsVerdict(string form, string body, string records)
        => AssertPositions(form, body, records);
}
