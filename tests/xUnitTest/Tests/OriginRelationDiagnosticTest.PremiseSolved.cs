// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// DECISIONS BU-99 R2' (PLAN G396 (11)): a call's per-call Origin that only well-formedness bounds, a used default's premise included
// (SPEC 15.6.4 step 3, 7.2.3), takes the meet of its upper bounds (SPEC 15.3.6), and each other bound is judged against that candidate
// (SPEC 15.6.5): an expected result's lower bound at the call's result fit (Unproven between fixed ends, Unsatisfied from a body-local
// Borrow), a written annotation's layer at its occurrence and a Type argument's layer, explicit or the receiver's, at its Signature
// position, one record for each Origin of its referent's OwnedOrigins not proven to outlive the layer's (SPEC 15.2.3, 15.6.1; every
// failing position is its own record). The G216 (a) oracle's premise-solved family (rows revision 7): 24 of its 26 rows and the four
// twins its review asked for (mixwok, annotok, methst, s3pexplok); z2d and z2okd are CallOriginRelationTest's z2 rows, and a result
// fit is A5's one record at the call (R7-O1 H; PLAN G430).
public partial class OriginRelationDiagnosticTest
{
    private const string SolvedBand = "func f {origin v, origin a, origin x} (p: Option<ref{v}/ref{a}/i32>, w: Option<ref{x}/ref{v}/i32>, y: ref{a}/i32, z: ref{x}/i32) -> i32 => 0\n";
    private const string SolvedBand2 = "func f {origin v, origin a, origin x} (p: Option<ref{v}/ref{a}/i32>, w: Option<ref{x}/ref{v}/i32>, y: ref{a}/i32) -> ref{x}/i32 => $abort(\"f\")\n";
    private const string SolvedTuple = "func g {origin v, origin a, origin x} (p: (Option<ref{v}/ref{a}/i32>, Option<ref{x}/ref{v}/i32>), y: ref{a}/i32) -> ref{x}/i32 => $abort(\"g\")\n";
    private const string SolvedChild = "func h {origin a, origin c} (p: (ref{a}/i32, Option<ref{c}/ref{a}/i32>)) -> ref{c}/i32 => $abort(\"h\")\n";
    private const string SolvedMix = "func d {origin c, origin b, origin e} (w: Option<ref{c}/ref{b}/i32>, v: ref{b}/i32, u: Option<ref{e}/ref{c}/i32> = .None) -> ref{e}/i32 => $abort(\"d\")\n";
    private const string SolvedRecv = "struct H\n    var v: i32 = 0\n    public init() => ()\n    public func m {origin s, origin c} (self: ref{s}/Self, w: Option<ref{c}/ref{s}/i32>) -> ref{c}/i32 => $abort(\"m\")\n";
    private const string SolvedZ2 = "func z2 {origin b, origin a} (v: ref{b}/i32, w: Option<ref{a}/ref{b}/i32> = .None) -> ref{a}/i32\n    return v\n";
    private const string SolvedId = "func id<T>(v: T) -> T => v@move\n";
    private const string SolvedUse = "func use {origin r, origin q} (o: Option<ref{r}/ref{q}/i32>, x: ref{q}/i32, y: ref{r}/i32) -> i32 => 0\n";
    private const string SolvedBox = "struct Box<E>\n    public let item: E\n    public init(item: E) => self.item = item@move\n    public func put {origin s} (self: ref/Self, w: Option<ref{s}/E>, x: ref{s}/i32) -> i32 => 0\n";
    private const string SolvedStaticBox = "struct Box<E>\n    public let item: E\n    public init(item: E) => self.item = item@move\n    public func put(self: ref/Self, w: Option<ref{static}/E>, x: ref/i32) -> i32 => 0\n";
    private const string SolvedMk2 = "func mk2<T>(w: Option<ref{static}/T>) -> i32 => 0\n";
    private const string SolvedNested = "func k(q: ref/i32, r: ref/i32, b: ref/Box<ref{r}/ref{q}/i32>) -> i32\n    return b.put(.None, r)\n";

    [Theory]
    [InlineData("band", SolvedBand + "func k(q: ref/i32, r: ref/i32) -> i32\n    return f(.None, .None, q, r)\n", "")]
    [InlineData("bandok", SolvedBand + "func k(q: ref/i32) -> i32\n    return f(.None, .None, q, q)\n", "")]
    [InlineData("bandsh", SolvedBand + "func k(p: ref/i32) -> i32\n    let short = 2\n    return f(.None, .None, short@ref, p)\n", "")]
    [InlineData("band2", SolvedBand2 + "func k(q: ref/i32, r: ref/i32) -> ref{r}/i32\n    return f(.None, .None, q)\n", "UnprovenOriginRelation_Kd f(.None, .None, q)")]
    [InlineData("band2ok", SolvedBand2 + "func k(q: ref/i32) -> ref{q}/i32\n    return f(.None, .None, q)\n", "")]
    [InlineData("band2sh", SolvedBand2 + "func k(q: ref/i32) -> ref{q}/i32\n    let short = 2\n    return f(.None, .None, short@ref)\n", "UnsatisfiedOriginRelation_Kd f(.None, .None, short@ref)")]
    [InlineData("band2t", SolvedTuple + "func k(q: ref/i32, r: ref/i32) -> ref{r}/i32\n    return g((.None, .None), q)\n", "UnprovenOriginRelation_Kd g((.None, .None), q)")]
    [InlineData("band2tok", SolvedTuple + "func k(q: ref/i32) -> ref{q}/i32\n    return g((.None, .None), q)\n", "")]
    [InlineData("child", SolvedChild + "func k(q: ref/i32, r: ref/i32) -> ref{r}/i32\n    return h((q, .None))\n", "UnprovenOriginRelation_Kd h((q, .None))")]
    [InlineData("childok", SolvedChild + "func k(q: ref/i32) -> ref{q}/i32\n    return h((q, .None))\n", "")]
    [InlineData("mixd", SolvedMix + "func k(q: ref/i32, r: ref/i32) -> ref{r}/i32\n    return d(.None, q)\n", "UnprovenOriginRelation_Kd d(.None, q)")]
    [InlineData("mixdok", SolvedMix + "func k(q: ref/i32) -> ref{q}/i32\n    return d(.None, q)\n", "")]
    [InlineData("mixw", SolvedMix + "func k(q: ref/i32, r: ref/i32) -> ref{r}/i32\n    return d(.None, q, .None)\n", "UnprovenOriginRelation_Kd d(.None, q, .None)")]
    [InlineData("mixwok", SolvedMix + "func k(q: ref/i32) -> ref{q}/i32\n    return d(.None, q, .None)\n", "")]
    [InlineData("recv", SolvedRecv + "func k(q: ref/i32) -> i32\n    let h = H.init()\n    let r: ref{q}/i32 = h.m(.None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd h.m(.None)")]
    [InlineData("recvok", SolvedRecv + "func k(q: ref/i32, h: ref{q}/H) -> i32\n    let r: ref{q}/i32 = h.m(.None)\n    return 0\n", "")]
    [InlineData("z2w", SolvedZ2 + "func bad(p: ref/i32) -> ref{p}/i32\n    let short = 2\n    return z2(short@ref, .None)\n", "UnsatisfiedOriginRelation_Kd z2(short@ref, .None)")]
    [InlineData("z2okw", SolvedZ2 + "func ok(p: ref/i32) -> ref{p}/i32\n    return z2(p, .None)\n", "")]
    [InlineData("z2qd", SolvedZ2 + "func bad(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    return z2(q)\n", "UnprovenOriginRelation_Kd z2(q)")]
    [InlineData("z2qw", SolvedZ2 + "func bad(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    return z2(q, .None)\n", "UnprovenOriginRelation_Kd z2(q, .None)")]
    [InlineData("annot", SolvedId + "func k(q: ref/i32, r: ref/i32) -> i32\n    let y: Option<ref{r}/ref{q}/i32> = id(.None)\n    return 0\n", "UnprovenOriginRelation_Kd ref{r}/ref{q}/i32")]
    [InlineData("annotok", SolvedId + "func k(q: ref/i32, r: ref/i32) -> i32\n    q outlives r\n    let y: Option<ref{r}/ref{q}/i32> = id(.None)\n    return 0\n", "")]
    [InlineData("idnest", SolvedId + SolvedUse + "func k(a: ref/i32, b: ref/i32) -> i32\n    return use(id(.None), a, b)\n", "")]
    [InlineData("idnestok", SolvedId + SolvedUse + "func k(a: ref/i32) -> i32\n    return use(id(.None), a, a)\n", "")]
    [InlineData("meth", SolvedBox + SolvedNested, "")]
    [InlineData("methst", SolvedStaticBox + SolvedNested, "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd .None")]
    [InlineData("s3pexpl", SolvedMk2 + "func k(q: ref/i32) -> i32\n    return mk2<ref{q}/i32>(.None)\n", "UnprovenOriginRelation_Kd .None")]
    [InlineData("s3pexplok", SolvedMk2 + "func k(q: ref/i32) -> i32\n    q outlives static\n    return mk2<ref{q}/i32>(.None)\n", "")]
    public void APremiseSolvedOriginTakesTheMeetOfItsBounds(string form, string body, string records)
        => AssertRecords(form, body, records, null);
}
