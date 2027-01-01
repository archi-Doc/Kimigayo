// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// G216 (a) U3a (U3-design.md's twelfth amendment): a callee Origin without a candidate is a call region (SPEC 15.6.4 step 1), A5 judges
// a meet at a shorter end by SPEC 15.3.6's meet law, and a failing chain at an enclosing call region is the located limit. Programs from
// the lane's oracle sets (`artifacts/verify/g216a-oracle/`), each with one record per in-edge, as `Code@line:col`.
public partial class OriginRelationDiagnosticTest
{
    // The meet-law family (`progs-meets/`, its oracle a brute-force model over sets): a valid and an invalid program per case, distinct
    // ends, a forced operand, an unbounded operand (valid for every source), nested meets, three operands, two edges into one meet and a
    // cycle of two meets. The `cyc_*_short` rows have one record at 8:56, `short@ref` against (q and e): the relation of the same borrow at the
    // same argument to (r and q and e), a second record until PLAN G2695, names every Origin of that one, so it follows from it (SPEC 15.3.6)
    // and fails only where it fails: no independent requirement (SPEC 23.1.2).
    [Theory]
    [InlineData("dist_named_uruq_r", "func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r)\n", "")]
    [InlineData("dist_named_uruq_short", "func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, short@ref)\n", "UnsatisfiedOriginRelation@4:37")]
    [InlineData("fixop_uruq_q", "func mk {origin f, origin a, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, z: uniq/ref{d}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, uq, q)\n", "")]
    [InlineData("fixop_uruq_e", "func mk {origin f, origin a, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, z: uniq/ref{d}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, uq, e)\n", "UnprovenOriginRelation@4:30")]
    [InlineData("free_short", "func mk {origin a, origin g, origin d} (p: Option<ref{a}/i32>, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, uq, short@ref)\n", "")]
    [InlineData("nest_uque_r", "func mk {origin a, origin f, origin c, origin g, origin h, origin j, origin d} (p: Option<ref{c and h}/ref{a}/i32>, w1: Option<ref{f}/ref{c}/i32>, y1: uniq/ref{f}/i32, w2: Option<ref{g}/ref{h}/i32>, y2: uniq/ref{g}/i32, w3: Option<ref{j}/ref{d}/i32>, y3: uniq/ref{j}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("nest_uqur2_e", "func mk {origin a, origin f, origin c, origin g, origin h, origin j, origin d} (p: Option<ref{c and h}/ref{a}/i32>, w1: Option<ref{f}/ref{c}/i32>, y1: uniq/ref{f}/i32, w2: Option<ref{g}/ref{h}/i32>, y2: uniq/ref{g}/i32, w3: Option<ref{j}/ref{d}/i32>, y3: uniq/ref{j}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, .None, ur2, e)\n", "UnprovenOriginRelation@4:56")]
    [InlineData("three_ue_r", "func mk {origin f, origin a, origin g, origin d, origin j, origin h} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, v: Option<ref{j}/ref{h}/i32>, t: uniq/ref{j}/i32, x: ref{a and d and h}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("three_ue_short", "func mk {origin f, origin a, origin g, origin d, origin j, origin h} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, v: Option<ref{j}/ref{h}/i32>, t: uniq/ref{j}/i32, x: ref{a and d and h}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, short@ref)\n", "UnsatisfiedOriginRelation@4:48")]
    [InlineData("twoin_r_r", "func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32, x2: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, r)\n", "")]
    [InlineData("twoin_r_e", "func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32, x2: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, e)\n", "UnprovenOriginRelation@4:40")]
    [InlineData("cyc_r_q", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = q\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "")]
    [InlineData("cyc_short_e", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = short@ref\n    var v2 = e\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@7:45")]
    [InlineData("cyc_q_short", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = q\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_r_short", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_short_short", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = short@ref\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@7:45 UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_static_short", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = s\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    public void AMeetLawProgramHasItsRecord(string form, string body, string records)
        => AssertPositions(form, body, records);

    // C-49's probes (`probe-c49/`, B1): `x: (a and d)` with operands bounded by distinct ends is Refuted for a local's Borrow (also through
    // a join and with static ends) and Unknown for a third parameter; with r it is valid.
    [Theory]
    [InlineData("mx_bad", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation@4:29")]
    [InlineData("mx_fix", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    return mk(.None, .None, e, ur, uq)\n", "UnprovenOriginRelation@3:29")]
    [InlineData("mx_jroot", MirOriginsTest.DistinctMk + "func k(c: bool, r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    let short = 2\n    return mk(if c => .None else => .None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation@4:51")]
    [InlineData("ms_bad", "func mk {origin a, origin d} (p: Option<ref{static}/ref{a}/i32>, w: Option<ref{static}/ref{d}/i32>, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref)\n", "UnsatisfiedOriginRelation@4:29")]
    [InlineData("mx_ok", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    let short = 2\n    return mk(.None, .None, r, ur, uq)\n", "")]
    public void ADistinctEndsMeetHasItsRecord(string form, string body, string records)
        => AssertPositions(form, body, records);

    // SPEC 15.3.6, 15.6.1: a comparison's relation to a meet follows from a premise that names the meet, in each of the comparison's readers:
    // a member's meet as written (meet) and as a region equal to it (region), the meet of two required per-call Origins, which the required
    // inputs' own well-formedness puts inside the premise's (required), and a requirement's own clause (conformance). Each invalid twin's
    // premise names another meet. A Callable Constraint's proof reads the well-formedness that the body owes for the result's Type,
    // `uniq{p and q}/D{x}`, in the same way (constraint): the value it returns keeps its relations, so the twin has its own record.
    [Theory]
    [InlineData("meet-v", "func k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref{x}/i32) -> i32\n    x outlives (a and b)\n    let g: () -> ref{a and b}/i32 = h@move\n    return 0\n", "")]
    [InlineData("meet-i", "func k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref{x}/i32) -> i32\n    x outlives (a and b and c)\n    let g: () -> ref{a and b}/i32 = h@move\n    return 0\n", "UnprovenOriginContract@3:37")]
    [InlineData("region-v", LocalOriginClauseTest.OverType + "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref{x}/i32) -> i32\n    x outlives (a and b)\n    let d: (Option<D{origin r}>, Option<Over{a: r, b: a and b}>, Option<Over{a: a and b, b: r}>) = (.None, .None, .None)\n    let g: () -> ref{r}/i32 = h@move\n    return 0\n", "")]
    [InlineData("region-i", LocalOriginClauseTest.OverType + "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref{x}/i32) -> i32\n    x outlives (a and b and c)\n    let d: (Option<D{origin r}>, Option<Over{a: r, b: a and b}>, Option<Over{a: a and b, b: r}>) = (.None, .None, .None)\n    let g: () -> ref{r}/i32 = h@move\n    return 0\n", "UnprovenOriginContract@9:31")]
    [InlineData("required-v", "func k(x: ref/i32, a: ref/i32, b: ref/i32, h: (ref/ref{a}/i32, ref/ref{b}/i32) -> ref{x}/i32) -> i32\n    x outlives (a and b)\n    let g: (c: ref/ref{a}/i32, d: ref/ref{b}/i32) -> ref{c and d}/i32 = h@move\n    return 0\n", "")]
    [InlineData("required-i", "func k(x: ref/i32, a: ref/i32, b: ref/i32, h: (ref/ref{a}/i32, ref/ref{a}/i32) -> ref{x}/i32) -> i32\n    x outlives (a and b)\n    let g: (b: ref/ref{a}/i32, c: ref/ref{a}/i32) -> ref{b and c}/i32 = h@move\n    return 0\n", "UnprovenOriginContract@3:73")]
    [InlineData("conformance-v", "contract Q\n    func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n        x outlives (a and b)\nstruct S\n    Self is Q\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref{x}/i32 => x\n", "")]
    [InlineData("conformance-i", "contract Q\n    func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n        x outlives (a and b and self)\nstruct S\n    Self is Q\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref{x}/i32 => x\n", "IncompatibleContractImplementation@5:5")]
    [InlineData("constraint-v", "struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc pick<T>(a: T, b: Option<T>) -> T => a@move\nfunc run<F is Callable<owner, () -> R>, R>(f: F) -> R\n    return f@move()\nfunc k(y: ref/i32, hb: ref/i32) -> ref{hb}/i32\n    y outlives hb\n    var v0: D{origin v} = D.init(hb)\n    let u = v0@uniq\n    let w = pick(run(func [u@move] () => u@move), Option<uniq/D>.None)\n    w@follow = D.init(y)\n    return v0.v\n", "")]
    [InlineData("constraint-i", "struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc pick<T>(a: T, b: Option<T>) -> T => a@move\nfunc run<F is Callable<owner, () -> R>, R>(f: F) -> R\n    return f@move()\nfunc k(y: ref/i32, hb: ref/i32) -> ref{hb}/i32\n    var v0: D{origin v} = D.init(hb)\n    let u = v0@uniq\n    let w = pick(run(func [u@move] () => u@move), Option<uniq/D>.None)\n    w@follow = D.init(y)\n    return v0.v\n", "UnprovenOriginRelation@12:12")]
    public void APremiseThatNamesAMeetProvesAComparison(string form, string body, string records)
        => AssertPositions(form, body, records);

    // The nested-body limit (`probe-u3a-r/`'s hole family): a Closure's call requires a relation of an enclosing call region, which only
    // the enclosing body's rows decide, so each is the located Unsupported_Kd at the chain's site. hole6_ok and hole9_ok (valid, the
    // owner's (i)) left this theory with J2 (PLAN G936; the owner's O-362 (a): an Origin that evidence binds and a waiting part also
    // names is bounded by both, so their chains hold): they are acceptance rows of CallOriginRelationTest; hole9 and its forms left it
    // with PLAN G1862 (AnEnclosingCallRegionFixedAtItsCallIsJudgedInTheClosure).
    // b_enc_bad (invalid: the Closure's `7@ref` must outlive y, SPEC 15.6.5) reaches it since PLAN G410 made y's elided input a region of
    // `mk`'s call, after a Never argument: dev's UnsatisfiedOriginRelation_Kd at 5:43 became the limit there, which the owner accepted
    // as part of (i) (「(i) に含めて認める」, 2026-11-06; PLAN G450).
    [Theory]
    [InlineData("b_enc_bad", "func mk(y: ref/i32, f: (ref{y}/i32) -> ref{y}/i32) -> i32 => 0\nfunc pick {origin s} (x: ref{s}/i32, y: ref{s}/i32) -> ref{s}/i32 => x\n\nfunc k(t: ref/i32) -> i32\n    return mk($abort(\"x\"), func [] (v) => pick(v, 7@ref))\n", "Unsupported@5:43 ComparisonLoanConflict@5:51")]
    public void AnEnclosingCallRegionsChainIsTheLocatedLimit(string form, string body, string records)
        => AssertPositions(form, body, records);

    // PLAN G1862 (SPEC 15.3.6, 15.6.5): an enclosing call region with an upper bound recorded at its call is fixed there (FixedBy, Call),
    // no call region still forming, so a Closure's chain over it is judged in the Closure as its own record: hole9's inner call needs
    // `a outlives static`, which no premise derives, Unknown at the inner call's argument (artifacts/units/g1862/out-r/census-labels.md),
    // also in a second callee (hole9_mk2) and through a Tuple (hole9_tuple); MirOriginsTest's Hole9 row is the same program at A5's layer.
    // It is one failure, told at the inner call's `v`: "the relation that leads into its last end fails" (SPEC 15.6.5), v's fit, which brings the
    // bound; the Closure argument over `static` states no second one (blind .65 for the place, 1225dy).
    [Theory]
    [InlineData("hole9", MirOriginsTest.Hole9, "UnprovenOriginRelation@5:259")]
    [InlineData("hole9_mk2", "func mk {origin b, origin a, origin e, origin d} (p: Option<ref{b}/ref{a}/i32>, u: Option<ref{a}/ref{e}/i32>, w: Option<ref{b}/ref{d}/i32>, y: ref{b}/i32, z: ref{e}/i32, x: ref{a and d}/i32, g: (ref{b}/i32) -> i32, f: (ref{a}/i32, bool) -> i32) -> i32 => 0\nfunc mk2 {origin b, origin a, origin e, origin d} (p: Option<ref{b}/ref{a}/i32>, u: Option<ref{a}/ref{e}/i32>, w: Option<ref{b}/ref{d}/i32>, y: ref{b}/i32, z: ref{e}/i32, x: ref{a and d}/i32, g: (ref{b}/i32) -> i32, f: (ref{a}/i32, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref{static}/i32) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk2(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref{static}/i32) => 0, func [] (v2, c3) => 0))\n", "UnprovenOriginRelation@6:260")]
    [InlineData("hole9_tuple", "func mk {origin b, origin a, origin e, origin d} (p: (Option<ref{b}/ref{a}/i32>, Option<ref{a}/ref{e}/i32>, Option<ref{b}/ref{d}/i32>), y: ref{b}/i32, z: ref{e}/i32, x: ref{a and d}/i32, g: (ref{b}/i32) -> i32, f: (ref{a}/i32, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref{static}/i32) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk((.None, .None, .None), sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk((.None, .None, .None), s, s, v, func [] (t: ref{static}/i32) => 0, func [] (v2, c3) => 0))\n", "UnprovenOriginRelation@5:128")]
    public void AnEnclosingCallRegionFixedAtItsCallIsJudgedInTheClosure(string form, string body, string records)
        => AssertPositions(form, body, records);

    // C-49 re-check's probes (`probe-c49r/`): two_*, `a` with two bounds r and q, `d` with e, so x must outlive (r and e) and (q and e),
    // one record per failing derived edge (two_short: two); late_*, an operand bounded by a local whose bound is a later call's meet.
    [Theory]
    [InlineData("two_e", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, e)\n", "")]
    [InlineData("two_q", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, q)\n", "UnprovenOriginRelation@4:48")]
    [InlineData("two_r", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "UnprovenOriginRelation@4:48")]
    [InlineData("two_r_prq", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    r outlives q\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("two_s", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, s)\n", "")]
    [InlineData("two_short", "func mk {origin f1, origin a, origin f2, origin g, origin d} (p: Option<ref{f1}/ref{a}/i32>, y: uniq/ref{f1}/i32, p2: Option<ref{f2}/ref{a}/i32>, y2: uniq/ref{f2}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, short@ref)\n", "UnsatisfiedOriginRelation@4:48 UnsatisfiedOriginRelation@4:48")]
    [InlineData("late_e", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, e)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "")]
    [InlineData("late_o", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, o)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "UnprovenOriginRelation@6:44")]
    [InlineData("late_r", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, r)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "")]
    [InlineData("late_short", "func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, short@ref)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@6:44")]
    public void AChoiceOfBoundsHasItsRecords(string form, string body, string records)
        => AssertPositions(form, body, records);

    // M's product probes (`probe-c49r/gen_prod.py`): `x: (a and d and h)`, each operand with 17 bounds (4,913 choices), given o under
    // `o outlives ei` for each i but none, the first or the last; one Unknown record per failing choice, every choice enumerated.
    [Theory]
    [InlineData("prod17_ok", 0, 0)]
    [InlineData("prod17_first", 1, 289)]
    [InlineData("prod17_last", 17, 289)]
    public void AProductOfBoundsHasARecordPerFailingChoice(string form, int skip, int count)
        => AssertPositions(form, Product(17, skip), string.Join(' ', Enumerable.Repeat("UnprovenOriginRelation@19:651", count)));

    // PLAN G2695: the invalid counterparts of OriginProofScalingTest.AChainOfCallsThroughLocalsIsJudgedOncePerCall, four calls each: `short`
    // starts from a borrow of a local, which outlives no fixed Origin, and holds its last result at one; `unheld` holds its last result at an
    // Origin that p does not outlive. SPEC 15.3.6: each slot takes the value that its call fixed, so in `short` nothing fails before the last
    // one, whose five ends w1 needs (blind .96, 1225ef); the distinct records are listed.
    [Theory]
    [InlineData("short", "UnprovenOriginRelation@16:26 UnsatisfiedOriginRelation@16:26")]
    [InlineData("unheld", "UnprovenOriginRelation@31:27")]
    public void AFailingChainOfCallsKeepsItsRecords(string form, string records)
        => Assert.Equal(records, string.Join(' ', Positions(OriginProofScalingTest.CallChain(form, 4)).Distinct()));

    // gen_prod.py's program: k bounds per operand (r1..rk, q1..qk, e1..ek), and every premise `o outlives ei` but i = skip.
    private static string Product(int k, int skip)
    {
        var ends = new[] { ("a", "r"), ("d", "q"), ("h", "e") }.SelectMany(x => Enumerable.Range(1, k).Select(i => (x.Item1, $"{x.Item2}{i}"))).ToArray();
        var origins = string.Join(", ", ends.Select(static x => $"origin f{x.Item2}"));
        var mk = string.Join(", ", ends.Select(static x => $"p{x.Item2}: Option<ref{{f{x.Item2}}}/ref{{{x.Item1}}}/i32>, y{x.Item2}: uniq/ref{{f{x.Item2}}}/i32"));
        var parameters = string.Join(", ", ends.Select(static x => $"{x.Item2}: ref/i32").Append("o: ref/i32").Concat(ends.Select(static x => $"u{x.Item2}: uniq/ref{{{x.Item2}}}/i32")));
        var premises = string.Concat(Enumerable.Range(1, k).Where(i => i != skip).Select(static i => $"    o outlives e{i}\n"));
        return $"func mk {{origin a, origin d, origin h, {origins}}} ({mk}, x: ref{{a and d and h}}/i32) -> i32 => 0\nfunc k({parameters}) -> i32\n{premises}" +
            $"    return mk({string.Join(", ", ends.Select(static x => $".None, u{x.Item2}"))}, o)\n";
    }

    private static void AssertPositions(string form, string body, string records)
    {
        var shown = string.Join(' ', Positions(body + Main));
        Assert.True(shown == records, $"{form}: expected [{records}], found [{shown}]");
    }

    // The error records as `Code@line:col` (the code without `_Kd`; one-based), in order.
    private static IEnumerable<string> Positions(string source)
        => DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error).Select(x =>
        {
            var start = x.Span is { } span ? span.Start : 0;
            var line = source.AsSpan(0, start).Count('\n') + 1;
            return $"{x.Code[..^3]}@{line}:{start - source.LastIndexOf('\n', start - 1)}";
        });
}
