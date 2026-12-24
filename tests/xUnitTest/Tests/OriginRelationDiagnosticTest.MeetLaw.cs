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
    [InlineData("dist_named_uruq_r", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r)\n", "")]
    [InlineData("dist_named_uruq_short", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, short@ref)\n", "UnsatisfiedOriginRelation@4:37")]
    [InlineData("fixop_uruq_q", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), z: uniq/(ref/i32 during d), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, uq, q)\n", "")]
    [InlineData("fixop_uruq_e", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), z: uniq/(ref/i32 during d), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, uq, e)\n", "UnprovenOriginRelation@4:30")]
    [InlineData("free_short", "func mk(w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, uq, short@ref)\n", "")]
    [InlineData("nest_uque_r", "func mk(p: Option<ref/(ref/i32 during a) during (c and h)>, w1: Option<ref/(ref/i32 during c) during f>, y1: uniq/(ref/i32 during f), w2: Option<ref/(ref/i32 during h) during g>, y2: uniq/(ref/i32 during g), w3: Option<ref/(ref/i32 during d) during j>, y3: uniq/(ref/i32 during j), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("nest_uqur2_e", "func mk(p: Option<ref/(ref/i32 during a) during (c and h)>, w1: Option<ref/(ref/i32 during c) during f>, y1: uniq/(ref/i32 during f), w2: Option<ref/(ref/i32 during h) during g>, y2: uniq/(ref/i32 during g), w3: Option<ref/(ref/i32 during d) during j>, y3: uniq/(ref/i32 during j), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, .None, ur2, e)\n", "UnprovenOriginRelation@4:56")]
    [InlineData("three_ue_r", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), v: Option<ref/(ref/i32 during h) during j>, t: uniq/(ref/i32 during j), x: ref/i32 during (a and d and h)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("three_ue_short", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), v: Option<ref/(ref/i32 during h) during j>, t: uniq/(ref/i32 during j), x: ref/i32 during (a and d and h)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, short@ref)\n", "UnsatisfiedOriginRelation@4:48")]
    [InlineData("twoin_r_r", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d), x2: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, r)\n", "")]
    [InlineData("twoin_r_e", "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d), x2: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, e)\n", "UnprovenOriginRelation@4:40")]
    [InlineData("cyc_r_q", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = q\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "")]
    [InlineData("cyc_short_e", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = short@ref\n    var v2 = e\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@7:45")]
    [InlineData("cyc_q_short", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = q\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_r_short", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_short_short", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = short@ref\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@7:45 UnsatisfiedOriginRelation@8:56")]
    [InlineData("cyc_static_short", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MirOriginsTest.MeetParams + ") -> i32\n    let short = 2\n    var v1 = s\n    var v2 = short@ref\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@8:56")]
    public void AMeetLawProgramHasItsRecord(string form, string body, string records)
        => AssertPositions(form, body, records);

    // C-49's probes (`probe-c49/`, B1): `x: (a and d)` with operands bounded by distinct ends is Refuted for a local's Borrow (also through
    // a join and with static ends) and Unknown for a third parameter; with r it is valid.
    [Theory]
    [InlineData("mx_bad", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation@4:29")]
    [InlineData("mx_fix", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    return mk(.None, .None, e, ur, uq)\n", "UnprovenOriginRelation@3:29")]
    [InlineData("mx_jroot", MirOriginsTest.DistinctMk + "func k(c: bool, r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    return mk(if c => .None else => .None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation@4:51")]
    [InlineData("ms_bad", "func mk(p: Option<ref/(ref/i32 during a) during static>, w: Option<ref/(ref/i32 during d) during static>, x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref)\n", "UnsatisfiedOriginRelation@4:29")]
    [InlineData("mx_ok", MirOriginsTest.DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    return mk(.None, .None, r, ur, uq)\n", "")]
    public void ADistinctEndsMeetHasItsRecord(string form, string body, string records)
        => AssertPositions(form, body, records);

    // SPEC 15.3.6, 15.6.1: a comparison's relation to a meet follows from a premise that names the meet, in each of the comparison's readers:
    // a member's meet as written (meet) and as a region equal to it (region), the meet of two required per-call Origins, which the required
    // inputs' own well-formedness puts inside the premise's (required), and a requirement's own clause (conformance). Each invalid twin's
    // premise names another meet. A Callable Constraint's proof reads the well-formedness that the body owes for the result's Type,
    // `uniq/D{x} during (p and q)`, in the same way (constraint): the value it returns keeps its relations, so the twin has its own record.
    [Theory]
    [InlineData("meet-v", "func k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref/i32 during x) -> i32\n    origin x outlives (a and b)\n    let g: () -> ref/i32 during (a and b) = h@move\n    return 0\n", "")]
    [InlineData("meet-i", "func k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref/i32 during x) -> i32\n    origin x outlives (a and b and c)\n    let g: () -> ref/i32 during (a and b) = h@move\n    return 0\n", "UnprovenOriginContract@3:45")]
    [InlineData("region-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref/i32 during x) -> i32\n    origin x outlives (a and b)\n    let d: Option<D{r}> = .None\n        origin r.s == (a and b)\n    let g: () -> ref/i32 during r.s = h@move\n    return 0\n", "")]
    [InlineData("region-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(x: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32, h: () -> ref/i32 during x) -> i32\n    origin x outlives (a and b and c)\n    let d: Option<D{r}> = .None\n        origin r.s == (a and b)\n    let g: () -> ref/i32 during r.s = h@move\n    return 0\n", "UnprovenOriginContract@8:39")]
    [InlineData("required-v", "func k(x: ref/i32, a: ref/i32, b: ref/i32, h: (ref/(ref/i32 during a), ref/(ref/i32 during b)) -> ref/i32 during x) -> i32\n    origin x outlives (a and b)\n    let g: (ref/(ref/i32 during a), ref/(ref/i32 during b)) -> ref/i32 = h@move\n    return 0\n", "")]
    [InlineData("required-i", "func k(x: ref/i32, a: ref/i32, b: ref/i32, h: (ref/(ref/i32 during a), ref/(ref/i32 during a)) -> ref/i32 during x) -> i32\n    origin x outlives (a and b)\n    let g: (ref/(ref/i32 during a), ref/(ref/i32 during a)) -> ref/i32 = h@move\n    return 0\n", "UnprovenOriginContract@3:74")]
    [InlineData("conformance-v", "contract Q\n    func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during (a and b)\n        origin x outlives (a and b)\nstruct S\n    Self is Q\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during x => x\n", "")]
    [InlineData("conformance-i", "contract Q\n    func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during (a and b)\n        origin x outlives (a and b and self)\nstruct S\n    Self is Q\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during x => x\n", "IncompatibleContractImplementation@5:5")]
    [InlineData("constraint-v", "struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc pick<T>(a: T, b: Option<T>) -> T => a@move\nfunc run<F, R>(f: F) -> R\n    F is Callable<owner, () -> R>\n    return f@move()\nfunc k(y: ref/i32, hb: ref/i32) -> ref/i32 during hb\n    origin y outlives hb\n    var v0: D{v} = D.init(hb)\n    let u = v0@uniq\n    let w = pick(run(func [u@move] () => u@move), Option<uniq/D{q}>.None)\n    w@follow = D.init(y)\n    return v0.v\n", "")]
    [InlineData("constraint-i", "struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc pick<T>(a: T, b: Option<T>) -> T => a@move\nfunc run<F, R>(f: F) -> R\n    F is Callable<owner, () -> R>\n    return f@move()\nfunc k(y: ref/i32, hb: ref/i32) -> ref/i32 during hb\n    var v0: D{v} = D.init(hb)\n    let u = v0@uniq\n    let w = pick(run(func [u@move] () => u@move), Option<uniq/D{q}>.None)\n    w@follow = D.init(y)\n    return v0.v\n", "UnprovenOriginRelation@13:12")]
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
    [InlineData("b_enc_bad", "func mk(y: ref/i32, f: (ref/i32 during y) -> ref/i32 during y) -> i32 => 0\nfunc pick(x: ref/i32 during s, y: ref/i32 during s) -> ref/i32 during s => x\n\nfunc k(t: ref/i32) -> i32\n    return mk($abort(\"x\"), func [] (v) => pick(v, 7@ref))\n", "Unsupported@5:43 ComparisonLoanConflict@5:51")]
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
    [InlineData("hole9_mk2", "func mk(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc mk2(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk2(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref/i32 during static) => 0, func [] (v2, c3) => 0))\n", "UnprovenOriginRelation@6:260")]
    [InlineData("hole9_tuple", "func mk(p: (Option<ref/(ref/i32 during a) during b>, Option<ref/(ref/i32 during e) during a>, Option<ref/(ref/i32 during d) during b>), y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk((.None, .None, .None), sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk((.None, .None, .None), s, s, v, func [] (t: ref/i32 during static) => 0, func [] (v2, c3) => 0))\n", "UnprovenOriginRelation@5:128")]
    public void AnEnclosingCallRegionFixedAtItsCallIsJudgedInTheClosure(string form, string body, string records)
        => AssertPositions(form, body, records);

    // C-49 re-check's probes (`probe-c49r/`): two_*, `a` with two bounds r and q, `d` with e, so x must outlive (r and e) and (q and e),
    // one record per failing derived edge (two_short: two); late_*, an operand bounded by a local whose bound is a later call's meet.
    [Theory]
    [InlineData("two_e", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, e)\n", "")]
    [InlineData("two_q", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, q)\n", "UnprovenOriginRelation@4:48")]
    [InlineData("two_r", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "UnprovenOriginRelation@4:48")]
    [InlineData("two_r_prq", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    origin r outlives q\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, r)\n", "")]
    [InlineData("two_s", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, s)\n", "")]
    [InlineData("two_short", "func mk(p: Option<ref/(ref/i32 during a) during f1>, y: uniq/(ref/i32 during f1), p2: Option<ref/(ref/i32 during a) during f2>, y2: uniq/(ref/i32 during f2), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, .None, ue, short@ref)\n", "UnsatisfiedOriginRelation@4:48 UnsatisfiedOriginRelation@4:48")]
    [InlineData("late_e", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, e)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "")]
    [InlineData("late_o", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, o)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "UnprovenOriginRelation@6:44")]
    [InlineData("late_r", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, r)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "")]
    [InlineData("late_short", "func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(r: ref/i32, q: ref/i32, e: ref/i32, o: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e)) -> i32\n    let short = 2\n    var v = r\n    let t1 = mka(.None, v@uniq, .None, ue, short@ref)\n    let t2 = mkb(.None, ur, .None, uq, v)\n    return t1 + t2\n", "UnsatisfiedOriginRelation@6:44")]
    public void AChoiceOfBoundsHasItsRecords(string form, string body, string records)
        => AssertPositions(form, body, records);

    // M's product probes (`probe-c49r/gen_prod.py`): `x: (a and d and h)`, each operand with 17 bounds (4,913 choices), given o under
    // `origin o outlives ei` for each i but none, the first or the last; one Unknown record per failing choice, every choice enumerated.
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
    [InlineData("short", "UnprovenOriginRelation@16:32 UnsatisfiedOriginRelation@16:32")]
    [InlineData("unheld", "UnprovenOriginRelation@31:33")]
    public void AFailingChainOfCallsKeepsItsRecords(string form, string records)
        => Assert.Equal(records, string.Join(' ', Positions(OriginProofScalingTest.CallChain(form, 4)).Distinct()));

    // gen_prod.py's program: k bounds per operand (r1..rk, q1..qk, e1..ek), and every premise `origin o outlives ei` but i = skip.
    private static string Product(int k, int skip)
    {
        var ends = new[] { ("a", "r"), ("d", "q"), ("h", "e") }.SelectMany(x => Enumerable.Range(1, k).Select(i => (x.Item1, $"{x.Item2}{i}"))).ToArray();
        var mk = string.Join(", ", ends.Select(static x => $"p{x.Item2}: Option<ref/(ref/i32 during {x.Item1}) during f{x.Item2}>, y{x.Item2}: uniq/(ref/i32 during f{x.Item2})"));
        var parameters = string.Join(", ", ends.Select(static x => $"{x.Item2}: ref/i32").Append("o: ref/i32").Concat(ends.Select(static x => $"u{x.Item2}: uniq/(ref/i32 during {x.Item2})")));
        var premises = string.Concat(Enumerable.Range(1, k).Where(i => i != skip).Select(static i => $"    origin o outlives e{i}\n"));
        return $"func mk({mk}, x: ref/i32 during (a and d and h)) -> i32 => 0\nfunc k({parameters}) -> i32\n{premises}" +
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
