// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Xunit;

namespace XunitTest;

/// <summary>The Semantics cases in which a region's slot exists (SPEC 8.1.2, 8.15.2) and those in which a Closure carries the region (SPEC
/// 15.6.5): each case has its own complete Types, so a pair layer's outer Origin is named in its binder's borrow cases alone (DECISIONS
/// RS-F6). A record is stated as <c>Code@line</c>, none for a valid program.</summary>
public sealed partial class MirBorrowsTest
{
    // `var c: D{origin x}` gives the covariant region x.
    private const string CaseD = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";

    // `C{origin x}` gives the contravariant region x.
    private const string CaseC = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n";

    private const string CaseNeed = "func need<T>(t: ref/T) -> i32\n    T is Owned\n    return 0\n";

    private const string CaseOwned = "func need<T>(t: T) -> ()\n    T is Owned\n";

    private const string CaseW = "struct W<T>\n    T is Owned\n    public let v: T\n";

    // H's slot `a` is in every case, whatever its argument's Semantics.
    private const string CaseH = "struct H<s2/U> {origin a}\n    s2 is owner or ref\n    public let v: s2{a}/U\n    public init(v: s2{a}/U) => self.v = v@move\n";

    // The result's Origin is the argument's, so the call's region is fixed at the call.
    private const string CaseCall = "func g4(x: Option<ref{origin q}/i32>) -> ref{q}/i32\n    return $abort(\"no\")\n";

    private const string CaseF = "func f<s/T>(p: ref/i32) -> i32\n    s is owner or ref\n";

    private const string CaseStatic = "func f<s/T>(p: ref{static}/i32) -> i32\n    s is owner or ref\n";

    // x is p in every case, and b names it where s is a borrow alone.
    private const string CaseSlot = "    var c: D{origin x} = D.init(v: p)\n    var b: Option<s{x}/i32> = .None\n";

    private const string CaseLate = "    let n: i32 = 3\n    c = D.init(v: n@ref)\n";

    // y is hy.s in every case, and x is bounded below by y,
    private const string CaseLower = "    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n";

    // and by `static` where t is ref: there its candidate names no region.
    private const string CaseAbove = "    var g: Option<t{static}/ref{x}/i32> = .None\n";

    private const string CaseEnd = "    return 0\npublic func main() => ()\n";

    private const string CasePointer = "func f<t/U>(p: raw/i32, n: ref{static}/i32, x: Option<t{origin a}/i32>) -> i32\n    t is owner or ref\n";

    // z is n's Origin where t owns, and its meet with a where t is ref.
    private const string CaseUpper = "    var c: D{origin z} = D.init(n)\n    var h: Option<t{z}/i32> = x@move\n";

    // An exclusive raw borrow kept at a Closure's written result, and one that only a Type with t's slot holds there.
    private const string CaseLend = "        unsafe => return (*p)@uniq@follow@ref\n";

    private const string CaseLendPair = "        unsafe\n            var k: D{origin m} = D.init((*p)@uniq@follow@ref)\n            var h2: Option<t{m}/i32> = .None\n            return h2@move\n";

    private const string CaseTwo = "func f<t/U, u/V>(p: raw/i32, hy: C) -> i32\n    t is owner or ref\n    u is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n"
        + CaseAbove + "    var g2: Option<u{static}/ref{y}/i32> = .None\n";

    private const string CaseTwoUpper = "func f<t/U, u/V>(p: raw/i32, x: Option<t{origin a}/i32>, y: Option<u{static}/i32>) -> i32\n    t is owner or ref\n    u is owner or ref\n    var c: Option<D{origin z}> = .None\n    var h: Option<t{z}/i32> = x@move\n    var h2: Option<u{z}/i32> = y@move\n";

    // SPEC 15.2.3, 8.15.2, 8.1.2: `T is Owned` of a Type whose pair layer names x asks x to be `static` in the cases that have the slot
    // alone: over an own region, `static` there (ownslot-v; ownslot2-v in a Closure), both rejected before, and over a region carried
    // there alone (the owned and hdr rows; two binders, ow2-v and own-np-v; a Function Type's input, oft-v; the original `s/T`, oorig-v).
    // Invalid: a slot that every case has (ownslot-i), a parameter's Origin, judged once under the slot's Condition, where no premise
    // makes it `static` (owned-param-i), and a region that is not `static` where the slot exists (owned-slot-i).
    [Theory]
    [InlineData("ownslot-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<t{x}/i32> = .None\n    return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot2-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<t{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("owned-slot-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("owned-let-v", CaseD + CaseNeed + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr-slot-v", CaseD + CaseW + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (o: Option<W<s{x}/i32>>) -> i32 => 0\n" + CaseEnd, "")]
    [InlineData("ow2-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref{static}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var b: (Option<s{x}/i32>, Option<t{x}/i32>) = (.None, .None)\n    let d = func [b@move] () -> i32\n        let k: Option<t{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("own-np-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref{static}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var b: Option<s{x}/t{x}/i32> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr2b-v", CaseD + CaseW + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let e = func [k@move] (o: Option<W<s{x}/i32>>) -> i32 => 0\n        return 0\n" + CaseEnd, "")]
    [InlineData("oft-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let z: Option<(Option<s{x}/i32>) -> i32> = .None\n        return need(z@ref)\n" + CaseEnd, "")]
    [InlineData("oorig-v", CaseD + CaseNeed + CaseStatic + "    T is Owned\n    var c: D{origin x} = D.init(v: p)\n    var b: Option<s{x}/T> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot-i", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<ref{x}/i32> = .None\n    return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("owned-param-i", CaseD + CaseNeed + "func f<s/T>(p: ref/i32, o: Option<s{p}/i32>) -> i32\n    s is owner or ref\n    return need(o@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd@9")]
    [InlineData("owned-slot-i", CaseD + CaseNeed + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@11")]
    public void ASlotsOriginIsOwnedInTheCasesThatHaveIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.6.5, 8.1.2, 15.2.3 (PLAN G1942): an Owned judgment whose read is one Origin in every case (a parameter's, a meet of them, a
    // `let` region's value, a fixed Origin in a Closure, a carried `let`, a call's open region through its sources) is made once, under its
    // slot's Condition, from the premises of the cases that have the slot (w's well-formedness, 15.6.1), each rejected before: at a second
    // binder's slot (two-t, clo-two-t), in both borrow cases (uniq), at a nested layer (nest, nest2), over a call's two sources (call-src2)
    // and beyond the case bound (over-slot-v, the limit's record alone). Invalid: the premise in another binder's cases (the two rows,
    // letvar-i, over-slot-i), an Origin of a meet, a call or a nested layer with none (meet-i, varmix-i, call-src2-i, nest-i, nest2-i), no
    // premise (r36-i; implicit-i, whose omitted slot is an outer Origin of its own where s is ref, 8.1.2) and a requirement in every case
    // (all-i; over-i beside the limit).
    [Theory]
    [InlineData("r36-dir-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>, v: s{q}/i32) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("r36-v", CaseOwned + "func pass<t/U>(a: t/U) -> t/U\n    t is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>, v: s{q}/i32) -> i32\n    s is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "")]
    [InlineData("d6-uniq-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>, v: s{q}/i32) -> i32\n    s is owner or ref or uniq\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-two-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<s{static}/ref{q}/i32>, u: t/i32, v: s{q}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-two-t-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>, u: s/i32, v: t{q}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-meet-v", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{q}/i32>, x: Option<s{static}/ref{p}/i32>, v: s{q and p}/i32) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-let-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    let k: ref/i32 = q\n    let m: Option<s{k}/i32> = .None\n    need(m@move)\n" + CaseEnd, "")]
    [InlineData("d6-clo-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<s{q}/i32> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("d6-nest-v", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{p}/i32>, v: Option<s{p}/ref{q}/i32>) -> i32\n    s is owner or ref\n    q outlives static\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("m6-call-src2-v", CaseOwned + "func pick<u/U>(a: u/U, b: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{q}/i32>, y: Option<s{static}/ref{p}/i32>, v: s{q}/i32, x: s{p}/i32) -> i32\n    s is owner or ref\n    need(pick(v@move, x@move))\n" + CaseEnd, "")]
    [InlineData("m6-clo-two-t-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<t{q}/i32> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("m6-clolet-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    let k: ref/i32 = q\n    let c = func [k] () -> i32\n        let m: Option<s{k}/i32> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("m6-nest2-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{p}/i32>, x: Option<t{static}/ref{q}/i32>, v: Option<s{p}/t{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("m6-over-slot-v", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(q: ref/i32, w: Option<s1{static}/ref{q}/i32>, v: s1{q}/i32) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(v@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3")]
    [InlineData("d6-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>, v: s{q}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("d6-meet-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{q}/i32>, v: s{q and p}/i32) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@5")]
    [InlineData("d6-nest-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, v: Option<s{p}/ref{q}/i32>) -> i32\n    s is owner or ref\n    q outlives static\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("r36-i", CaseOwned + "func pass<t/U>(a: t/U) -> t/U\n    t is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, v: s{q}/i32) -> i32\n    s is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("r36-all-i", CaseOwned + "func pass2(a: ref/i32) -> ref/i32\n    return a\nfunc f<s/T>(q: ref/i32, w: Option<s{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    need(pass2(q))\n" + CaseEnd, "UnprovenConstraint_Kd@7")]
    [InlineData("d6-over-i", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(x: ref/i32) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(x@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3 UnprovenConstraint_Kd@11")]
    [InlineData("m6-call-src2-i", CaseOwned + "func pick<u/U>(a: u/U, b: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{q}/i32>, v: s{q}/i32, x: s{p}/i32) -> i32\n    s is owner or ref\n    need(pick(v@move, x@move))\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-call-two-i", CaseOwned + "func pass<u/U>(a: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>, v: s{q}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-clo-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<s{q}/i32> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-clolet-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let k: ref/i32 = q\n    let c = func [k] () -> i32\n        let m: Option<s{k}/i32> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-implicit-i", CaseOwned + "func f<s/T>(v: s/i32) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@5")]
    [InlineData("m6-let-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let k: ref/i32 = q\n    let m: Option<s{k}/i32> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-letvar-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t{static}/ref{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    var k: ref/i32 = q\n    let j: ref/i32 = k\n    let m: Option<s{j}/i32> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-meet-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{q}/i32>, x: Option<t{static}/ref{p}/i32>, v: s{q and p}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("m6-nest2-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{p}/i32>, x: Option<s{static}/ref{q}/i32>, v: Option<s{p}/t{q}/i32>) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("m6-over-slot-i", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(q: ref/i32, w: Option<s2{static}/ref{q}/i32>, v: s1{q}/i32) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(v@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3 UnprovenConstraint_Kd@11")]
    [InlineData("m6-varmix-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s{static}/ref{p}/i32>) -> i32\n    s is owner or ref\n    var k: ref/i32 = p\n    let m: Option<s{k and q}/i32> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@7")]
    public void ACaseFreeOwnedJudgmentIsMadeUnderItsSlotsCondition(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.6.5, 8.15.2 (PLAN G1951): a Closure body reads x as its value in the cases where a binding it captures names it, or a region
    // it reaches in turn does. Invalid, each accepted before: the slot of a pair layer, where the relation is required in every case
    // (the q15, own, cons, st, ct and ft rows), in another binder's cases (two) or through a candidate that names the region in some
    // cases alone (turn, lo2, lo3, nb2, np2, the comp rows), by way of a nested Closure (nest) or a captured one's captures and signature
    // (clo, its result's or its parameter's own signature too), of an enclosing call's region (encl) and of a call's region of the body,
    // whose value names x as the relation itself would (the fx rows). Valid: another capture names it in every case, the relation is
    // required in the slot's cases alone, a declared Type's slot is in every case (nom-v; in a captured Closure's signature, the nom0 and
    // nomp rows), and a region reached in turn is read in the cases that reach it, at a meet's operand too (the long rows, im3-meet-v;
    // im3-meet-i has one record, hy.s's: z, which x's value names where t is owner alone, is read in turn). A `let` region with a candidate
    // is that candidate in every body (the owner's O-948 (3); PLAN G2514 B3, R7-M500), whatever a later layer names: own-let-v is valid, and
    // own-later-i keeps its record at the later layer that asks more of it (own-later-v, with the premise); the CaseSlot rows (`var`) are not.
    [Theory]
    [InlineData("q15-abs-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-bor-i", CaseD + CaseF + CaseSlot + "    let d = func [b@ref] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-omit-i", CaseD + CaseF + CaseSlot + "    let d = func (w: ref{x}/i32) -> ref{p}/i32\n        let k = b@ref\n        return w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("own-let-v", CaseD + CaseF + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")] // PLAN G2514 B3: V by the owner's O-948 (3) (R7-M500): x is c's `let` region, its candidate p in every body
    [InlineData("own-later-i", CaseD + "func f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    let c: D{origin x} = D.init(v: p)\n    let e: Option<s{x}/ref{q}/i32> = .None\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@7")] // the Middle's twin (12:34): e's layer asks q to outlive x, which is p: unproven at e; in d x is p
    [InlineData("own-later-v", CaseD + "func f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    q outlives p\n    let c: D{origin x} = D.init(v: p)\n    let e: Option<s{x}/ref{q}/i32> = .None\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")] // its valid twin: q outlives p
    [InlineData("own-short-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{p}/i32) -> ref{x}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-meet-i", CaseD + "func f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var b: Option<s{x and y}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("own-none-i", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner\n" + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("two-t-i", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" + CaseSlot + "    let d = func [b@move] (w: Option<t{x}/i32>) -> Option<t{p}/i32> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("two-all-i", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var b: (Option<s{x}/i32>, Option<t{x}/i32>) = (.None, .None)\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("turn-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [k@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("turn-and-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var g: Option<t{y}/ref{x}/i32> = .None\n    var b: Option<s{y}/i32> = .None\n    let d = func [b@move] (w: Option<t{x}/i32>) -> Option<t{p}/i32> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("lo2-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{hy.s}/i32) -> ref{y}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("lo3-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y and z}/ref{x}/i32> = .None\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [b@move] (w: ref{hz.s}/i32) -> ref{z}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("nest-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32\n        let e = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("nest-in-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let e = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("nest-own-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let e = func [k@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("nest-lo-i", CaseC + "func f<t/U>(hu: C) -> i32\n    t is owner or ref\n    var cu: C{origin u} = hu@move\n    var cy: Option<C{origin y}> = .None\n    let b0: Option<ref{u}/ref{y}/i32> = .None\n    var b: Option<C{origin x}> = .None\n    let b1: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    var h: Option<t{u}/i32> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref{y}/i32> = .None\n        let l: Option<t{u}/i32> = .None\n        let e = func [k@move, l@move] (w: ref{hu.s}/i32) -> ref{u}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@16")]
    [InlineData("clo-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> Option<s{x}/i32> => b@move\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-own-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => 0\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-arg-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: Option<s{x}/i32>) -> i32 => 0\n        let e = func [d@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("cons-i", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner or uniq\n" + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32\n        let k = b@move\n        return w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("nb2-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    let d = func [b@move] (w: Option<s{hy.s}/i32>) -> Option<s{y}/i32> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("np2-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var b: Option<s{y}/t{x}/i32> = .None\n    let d = func [b@move] (w: Option<s{x}/i32>) -> Option<s{p}/i32> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("st-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => 0\n    let z = (d@move, 1)\n    let e = func [z@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("ct-i", CaseD + "struct S<s/T>\n    s is owner or ref\n    public let n: i32\n    public func f(self: ref/Self, p: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p)\n        var b: Option<s{x}/i32> = .None\n        let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@10")]
    [InlineData("ft-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    var z: Option<(Option<s{x}/i32>) -> i32> = .None\n    let d = func [z@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("lo2-longy-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{y}/i32) -> ref{hy.s}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("im3-meet-i", CaseC + "func f<t/U>(hy: C, hz: C, hw: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y and z}/ref{x}/i32> = .None\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [b@move] (w: ref{x and hy.s}/i32) -> ref{hz.s}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("clo-ret-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let mk = func [] (z: i32) => func [] (a: Option<s{x}/i32>) -> i32 => 0\n        let e = func [mk@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-ft-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (cb: Option<(Option<s{x}/i32>) -> i32>) -> i32 => 0\n        let e = func [d@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("comp-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    var h: Option<s{y}/i32> = .None\n    let d = func [b@move, h@move] (w: ref{hy.s}/i32) -> ref{y}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("comp-t-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    var h: Option<s{y}/i32> = .None\n    let d = func [b@move, h@move] (w: Option<t{hy.s}/i32>) -> Option<t{y}/i32> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("encl-i", CaseD + CaseCall + CaseF + "    var t = g4(.Some(p))\n    var b: Option<s{t}/i32> = .None\n    let d = func [b@move] (w: ref{t}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("fx-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxu-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let t = g4(.Some(w))\n        let u: ref{p}/i32 = t\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxp-i", CaseD + "func pair<T>(x: T, y: Option<ref{origin q}/i32>) -> (T, ref{q}/i32)\n    return $abort(\"no\")\n" + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32\n        let t = pair(1, .Some(w))\n        return t.1\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxc-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> D{p}\n        let t = g4(.Some(w))\n        return D.init(v: t)\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxl-i", CaseC + CaseCall + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{y}/i32) -> ref{hy.s}/i32\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "UnprovenOriginRelation_Kd@14")]
    [InlineData("q15-abs-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("own-short-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref{p}/i32) -> ref{x}/i32 => w\n" + CaseEnd, "")]
    [InlineData("own-ref-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: Option<s{x}/i32>) -> Option<s{p}/i32> => w@move\n" + CaseEnd, "")]
    [InlineData("own-all-v", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is ref\n" + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("nom-v", CaseD + CaseH + CaseF + "    var b: Option<H<s/i32>{origin x}> = .None\n    let b0: Option<ref{x}/ref{p}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("two-t-v", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var b: (Option<s{x}/i32>, Option<t{x}/i32>) = (.None, .None)\n    let d = func [b@move] (w: Option<t{x}/i32>) -> Option<t{p}/i32> => w@move\n" + CaseEnd, "")]
    [InlineData("turn-ref-v", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [k@move] (w: Option<t{x}/i32>) -> Option<t{p}/i32> => w@move\n" + CaseEnd, "")]
    [InlineData("turn-and-v", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{origin x} = D.init(v: p)\n    var k: D{origin y} = D.init(v: q)\n    var g: Option<t{y}/ref{x}/i32> = .None\n    var b: Option<s{y}/i32> = .None\n    let d = func [b@move] () -> i32\n        let e: Option<s{p}/t{x}/i32> = .None\n        return 0\n" + CaseEnd, "")]
    [InlineData("lo2-own-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move, cy@move] (w: ref{hy.s}/i32) -> ref{y}/i32 => w\n" + CaseEnd, "")]
    [InlineData("lo2-cover-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    var h: Option<t{y}/i32> = .None\n    let d = func [b@move, h@move] (w: ref{hy.s}/i32) -> ref{y}/i32 => w\n" + CaseEnd, "")]
    [InlineData("lo3-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y and z}/ref{x}/i32> = .None\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [b@move, cz@move] (w: ref{hz.s}/i32) -> ref{z}/i32 => w\n" + CaseEnd, "")]
    [InlineData("nest-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let e = func [b@move, c@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("nest-own-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let e = func [k@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("nest-lo-v", CaseC + "func f<t/U>(hu: C) -> i32\n    t is owner or ref\n    var cu: C{origin u} = hu@move\n    var cy: Option<C{origin y}> = .None\n    let b0: Option<ref{u}/ref{y}/i32> = .None\n    var b: Option<C{origin x}> = .None\n    let b1: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    var h: Option<t{u}/i32> = .None\n    let d = func [b@move, h@move] () -> i32\n        let k: Option<ref{y}/i32> = .None\n        let l: Option<t{u}/i32> = .None\n        let e = func [k@move, l@move] (w: ref{hu.s}/i32) -> ref{u}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("clo-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32 => 0\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("clo-arg-v", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: ref{x}/i32) -> i32 => 0\n        let e = func [d@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("cons-v", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner or uniq\n" + CaseSlot + "    let d = func [b@move] () -> Option<s{p}/i32> => b@move\n" + CaseEnd, "")]
    [InlineData("lo2-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{x}/i32) -> ref{hy.s}/i32 => w\n" + CaseEnd, "")]
    [InlineData("lo3-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y and z}/ref{x}/i32> = .None\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> ref{hy.s and hz.s}/i32 => w\n" + CaseEnd, "")]
    [InlineData("lo5-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: C{origin x} = cy@move\n" + CaseAbove + "    let d = func [b@move] (w: ref{x}/i32) -> ref{hy.s}/i32 => w\n" + CaseEnd, "")]
    [InlineData("lo2-longb-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let r: ref{hy.s}/i32 = w\n        return 0\n" + CaseEnd, "")]
    [InlineData("lo2-longn-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let e = func [k@move] (w: ref{x}/i32) -> ref{hy.s}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("im3-meet-v", CaseC + "func f<t/U>(hy: C, hz: C, hw: C) -> i32\n    t is owner or ref\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y and z}/ref{x}/i32> = .None\n    var g: Option<t{y}/ref{x}/i32> = .None\n    let d = func [b@move] (w: ref{x and hy.s}/i32) -> ref{hy.s and hz.s}/i32 => w\n" + CaseEnd, "")]
    [InlineData("clo-nom0-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: Option<H<i32>{x}>) -> i32 => 0\n        let e = func [d@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("mk-nom0-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    var c: D{origin x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] (a: Option<H<i32>{q}>) -> i32 => 0\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("mk-nom0-ret-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    var c: D{origin x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] () -> Option<H<i32>{q}> => .None\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("clo-nomp-v", CaseD + CaseH + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: Option<H<s{p1}/i32>{x}>) -> i32 => 0\n        let e = func [d@move] (w: ref{x}/i32) -> ref{p1}/i32 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("mk-nomp-v", CaseD + CaseH + CaseF + "    var c: D{origin x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] (a: Option<H<s{q}/i32>{q}>) -> i32 => 0\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref{x}/i32) -> ref{p}/i32 => w\n" + CaseEnd, "")]
    [InlineData("comp-s-v", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    var h: Option<s{y}/i32> = .None\n    let d = func [b@move, h@move] (w: Option<s{hy.s}/i32>) -> Option<s{y}/i32> => w@move\n" + CaseEnd, "")]
    [InlineData("fx-v", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref{x}/i32) -> ref{p}/i32\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "")]
    [InlineData("lo-cover-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    hz.s outlives hy.s\n    var cy: C{origin y} = hy@move\n    var cz: C{origin z} = hz@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n    var g: Option<t{z}/ref{x}/i32> = .None\n    var h: Option<t{y}/i32> = .None\n    let d = func [b@move, h@move] (w: ref{hy.s}/i32) -> ref{y}/i32 => w\n" + CaseEnd, "")]
    [InlineData("fxl-long-v", CaseC + CaseCall + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{x}/i32) -> ref{hy.s}/i32\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "")]
    public void AClosureCarriesARegionInTheCasesThatNameIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.2.3, 15.6.5, 8.15.2 (PLAN G1951, G710): an Owned proof in a Closure's body or header reads a region of a body around it as its candidate in every case, whether the Closure carries it
    // there or only names it, a `var` local's too (the owner's O-1106, no. 1, of 12-22): the -var-v rows, refused before by labels older than that answer. Each -late-i has a number of the body
    // written later, which its candidate then is no more than: unproven (own-both and own-both2 ask the same Type at the slot too, in either order; fxo through a call's region of the body, whose
    // value names x). Valid: carried in every
    // case, a region reached in turn in one case too (lo2-owned-v), and through a call's region at the slot alone (the fxo-slot rows), and a
    // `let` region with a candidate, `static` here, in every body (owned-let-v, hdr-v; the owner's O-948 (3), PLAN G2514 B3).
    // RS-7f c2 (R-7, landing L3; the LR:1623 sweep, landing L6): a `let` region with a value per case, carried, is read in each case: pc-own-v
    // (p and (p and a), both static) Owned from L3, ua-own-v, ua-nest-v and ua-meet-v (a `var` region its value names there) from L6;
    // pc-own-i, pc-nest-i, pc-meet-i and ua-own-i keep their records. Twins `artifacts/units/rs-7/c2/l6w/rows/`, labels `l6w/witnesses.md`.
    [Theory]
    [InlineData("owned-var-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("owned-late-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseLate + CaseEnd, "UnprovenConstraint_Kd@13")]
    [InlineData("owned-let-v", CaseD + CaseNeed + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")] // PLAN G2514 B3: V by the owner's O-948 (3) (R7-M500): x is c's `let` region, its candidate p in every body, `static`
    [InlineData("owned-arg2-var-v", CaseD + CaseNeed + CaseStatic + "    let o = func [] (p1: ref{static}/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: Option<s{x}/i32>) -> i32 => 0\n        let e = func [d@move] () -> i32\n            let k: Option<ref{x}/i32> = .None\n            return need(k@ref)\n        return 0\n" + CaseEnd, "")]
    [InlineData("owned-arg2-late-i", CaseD + CaseNeed + CaseStatic + "    let o = func [] (p1: ref{static}/i32) -> i32\n        var c: D{origin x} = D.init(v: p1)\n        let d = func [] (a: Option<s{x}/i32>) -> i32 => 0\n        let e = func [d@move] () -> i32\n            let k: Option<ref{x}/i32> = .None\n            return need(k@ref)\n        let n: i32 = 3\n        c = D.init(v: n@ref)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("hdr-v", CaseD + CaseW + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (o: Option<W<ref{x}/i32>>) -> i32 => 0\n" + CaseEnd, "")] // PLAN G2514 B3: V by the owner's O-948 (3) (R7-M500): x is c's `let` region, its candidate p in every body, `static`
    [InlineData("own-both-var-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let n = need(b@ref)\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("own-both-late-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let n = need(b@ref)\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseLate + CaseEnd, "UnprovenConstraint_Kd@12 UnprovenConstraint_Kd@14")]
    [InlineData("own-both2-var-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let n = need(k@ref)\n        return need(b@ref)\n" + CaseEnd, "")]
    [InlineData("own-both2-late-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        let n = need(k@ref)\n        return need(b@ref)\n" + CaseLate + CaseEnd, "UnprovenConstraint_Kd@13 UnprovenConstraint_Kd@14")]
    [InlineData("fxo-var-v", CaseD + CaseCall + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let t = g4(.Some(w))\n        let k: Option<ref{t}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("fxo-late-i", CaseD + CaseCall + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let t = g4(.Some(w))\n        let k: Option<ref{t}/i32> = .None\n        return need(k@ref)\n" + CaseLate + CaseEnd, "UnprovenConstraint_Kd@16")]
    [InlineData("owned-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("hdr-v", CaseD + CaseW + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move, c@move] (o: Option<W<ref{x}/i32>>) -> i32 => 0\n" + CaseEnd, "")]
    [InlineData("lo2-owned-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n    t is owner or ref\n    hy.s outlives static\n    var cy: C{origin y} = hy@move\n    var b: Option<C{origin x}> = .None\n    let b0: Option<ref{y}/ref{x}/i32> = .None\n" + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<ref{x}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("fxo-slot-v", CaseD + CaseCall + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let t = g4(.Some(w))\n        let k: Option<s{t}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("fxo2-slot-v", CaseD + CaseCall + CaseNeed + CaseStatic + "    let c: D{origin x} = D.init(v: p)\n    let b: Option<s{x}/i32> = .None\n    let d = func [b@move] (w: ref{x}/i32) -> i32\n        let t = g4(.Some(w))\n        let k: Option<s{t}/i32> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("pc-own-v", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    a outlives static\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, .Some(wp), .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> () => need(k)\n" + CaseEnd, "")] // l6w twin rs-7/c2/impl-delta/p/lr-own-v
    [InlineData("pc-own-i", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, .Some(wp), .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> () => need(k)\n" + CaseEnd, "UnprovenConstraint_Kd@11")] // l6w twin rs-7/c2/impl-delta/p/lr-own-i
    [InlineData("pc-nest-i", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, .Some(wp), .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> i32\n        let h2 = func [k] () -> () => need(k)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@12")] // l6w twin rs-7/c2/l6w/p/lw-nest-i
    [InlineData("pc-meet-i", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wq: ref{origin q}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    q outlives static\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, .Some(wp), .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] (kq: Option<ref{q}/i32>) -> i32\n        let b2: (Option<D{origin z}>, Option<ref{z}/i32>, Option<ref{z}/i32>) = (.None, k, kq)\n        let k2: Option<ref{z}/i32> = .None\n        need(k2)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@15")] // l6w twin rs-7/c2/l6w/p/lw-meet-i
    [InlineData("ua-own-v", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    a outlives static\n    var v: D{origin u} = D.init(v: wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> () => need(k)\n" + CaseEnd, "")] // l6w twin rs-7/c2/l6w/p/lw-ua-v
    [InlineData("ua-own-i", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    var v: D{origin u} = D.init(v: wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> () => need(k)\n" + CaseEnd, "UnprovenConstraint_Kd@13")] // l6w twin rs-7/c2/l6w/p/lw-ua-i
    [InlineData("ua-nest-v", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    a outlives static\n    var v: D{origin u} = D.init(v: wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] () -> i32\n        let h2 = func [k] () -> () => need(k)\n        return 0\n" + CaseEnd, "")] // l6w twin rs-7/c2/l6w/p/lw-ua-nest-v
    [InlineData("ua-meet-v", CaseD + CaseOwned + "func f<s/T>(wp: ref{origin p}/i32, wa: s{origin a}/i32, wq: ref{origin q}/i32) -> i32\n    s is owner or ref\n    p outlives static\n    q outlives static\n    a outlives static\n    var v: D{origin u} = D.init(v: wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let k: Option<ref{y}/i32> = .None\n    let h = func [k] (kq: Option<ref{q}/i32>) -> i32\n        let b2: (Option<D{origin z}>, Option<ref{z}/i32>, Option<ref{z}/i32>) = (.None, k, kq)\n        let k2: Option<ref{z}/i32> = .None\n        need(k2)\n        return 0\n" + CaseEnd, "")] // l6w twin rs-7/c2/l6w/p/lw-ua-meet-v
    public void AnOwnedProofReadsACarriedRegionInTheCasesThatCarryIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.6.5, 8.15.2 (RS-6b c2a's fourth commit, M's rs-6b rulings 23 and 24): a relation each case proves its own way. lo2-prem-v (V
    // by its blind label): y, carried only where t is owner, is read in the owner class as its value there, y = hy.s, and where t is ref
    // the input's well-formedness proves it; it was rejected until A5's class Close read a carried region at its class value.
    [Theory]
    [InlineData("lo2-prem-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref{hy.s}/i32, z: Option<t{y}/ref{hy.s}/i32>) -> ref{y}/i32 => w\n" + CaseEnd, "")]
    public void ARelationThatEachCaseProvesItsOwnWayIsProven(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 5.2.2, 8.15.2, 15.3.6, 15.6.5 (PLAN G2013; the owner's O-1345): the compiler asks nothing of an exclusive raw borrow at a region that
    // is `static` in one case, where the Closure carries the region in that case alone (the low rows: y, of hy.s or of a pair's `static`) or
    // in every case (the up rows: z, whose one candidate where t owns is `static`; in turn, a nested Closure), as at one that is `static` in
    // no case (low-hy-v, up-b-v), in none that has the slot (*-slot-v) or in none that carries the region (up-cap-v). A relation of another
    // value beside it asks every case (both-i: v is unproven where t is ref). Programs of `artifacts/units/g2013/review-probes/`.
    [Theory]
    [InlineData("low-v", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n    hy.s outlives static\n    static outlives hy.s\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] () -> ref{y}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("low2-v", CaseC + CaseTwo + "    let d = func [b@move, p] () -> ref{y}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("up-v", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> ref{z}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("up2-v", CaseD + CaseTwoUpper + "    let d = func [c@move, p] () -> ref{z}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("up-turn-v", CaseD + CasePointer + CaseUpper + "    var c2: D{origin z2} = c@move\n    let d = func [c2@move, p] () -> ref{z2}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("up-nest-v", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> i32\n        let e = func [c@move, p] () -> ref{z}/i32\n    " + CaseLend + "        return 0\n" + CaseEnd, "")]
    [InlineData("both-i", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n    hy.s outlives static\n    static outlives hy.s\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] (v: ref{y}/i32, w: uniq/ref{y}/i32) -> ref{hy.s}/i32\n        unsafe\n            w@follow = (*p)@uniq@follow@ref\n            return v\n" + CaseEnd, "UnprovenOriginRelation_Kd@15")]
    [InlineData("low-hy-v", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] () -> ref{y}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("low2-slot-v", CaseC + CaseD + CaseTwo + "    let d = func [b@move, p] () -> Option<t{y}/i32>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up-b-v", CaseD + "func f<t/U>(p: raw/i32, n: ref{origin b}/i32, x: Option<t{origin a}/i32>) -> i32\n    t is owner or ref\n" + CaseUpper + "    let d = func [c@move, p] () -> ref{z}/i32\n" + CaseLend + CaseEnd, "")]
    [InlineData("up-slot-v", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> Option<t{z}/i32>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up2-slot-v", CaseD + CaseTwoUpper + "    let d = func [c@move, p] () -> Option<t{z}/i32>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up-cap-v", CaseD + CasePointer + CaseUpper + "    let d = func [h@move, p] () -> ref{z}/i32\n" + CaseLend + CaseEnd, "")]
    public void AnExclusiveRawBorrowFitsARegionInEveryCase(string form, string program, string records)
        => AssertCaseRecord(form, program, records);

    // SPEC 15.3.6, 15.6.5, 8.15.2 (RS-6a c3 R1; PLAN G2151): a Closure carries x, a region solved from its lower bounds, as its value in
    // each case, and its strongest end is chosen comparing each end at that case: a meet end's region operand (k: ha where s owns, tt
    // where s is ref) is read at its value there, so x is w where s owns and (k and y) where s is ref (left-v; on a mixed row, mix-v;
    // with the direction under another binder, told-v; two meet levels down, deep-v), all rejected before, when k read at its every-case
    // ceiling took the meet where s owns. A call's region fixed at its call (t: p where s owns, (p and m) where s is ref) is read at each
    // case too, its sources' Condition among x's cases (cf-v). Invalid: a requirement one case's value fails (left-i: `w outlives tt`
    // where s owns, the meet split of the old value gone; deep-i, and leak2-i: x is not w where s is ref). The closure judges x in one
    // class of cases until RS-6b c2 splits it, which owns cf-i and left-i's record where s is ref (M's rs-6a ruling 12). Programs of
    // `artifacts/units/rs-6a/c3/`, labelled from SPEC before the runs.
    [Theory]
    [InlineData("lr-left-v", CaseC + "func f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    w outlives ha\n    tt outlives w\n    y outlives w\n    q0 outlives tt\n    var kk: Option<C{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let a1: Option<s{tt}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let d = func [h@move] (z: ref{x}/i32) -> ref{w}/i32 => z\n" + CaseEnd, "")]
    [InlineData("lr-left-i", CaseC + "func f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    w outlives ha\n    tt outlives w\n    y outlives w\n    q0 outlives tt\n    var kk: Option<C{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let a1: Option<s{tt}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let d = func [h@move] (z: ref{x}/i32) -> ref{tt}/i32 => z\n" + CaseEnd, "UnprovenOriginRelation_Kd@17")]
    [InlineData("lr-mix-v", CaseC + "struct E {origin s}\n    public let v: ref{s}/i32\n    public let call: (ref{s}/i32) -> i32\n    public init(v: ref{s}/i32, call: (ref{s}/i32) -> i32)\n        self.v = v\n        self.call = call@move\nfunc f<s/T>(w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, g0: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    w outlives ha\n    tt outlives w\n    y outlives w\n    g0 outlives w\n    g0 outlives tt\n    var kk: Option<C{origin k}> = .None\n    var h: Option<E{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let a1: Option<s{tt}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let e4: Option<s{x}/ref{g0}/i32> = .None\n    let d = func [h@move] (z: ref{x}/i32) -> ref{w}/i32 => z\n" + CaseEnd, "")]
    [InlineData("lr-told-v", CaseC + "struct E {origin s}\n    public let v: ref{s}/i32\n    public let call: (ref{s}/i32) -> i32\n    public init(v: ref{s}/i32, call: (ref{s}/i32) -> i32)\n        self.v = v\n        self.call = call@move\nfunc f<s/T, t/U>(w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, g0: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    tt outlives ha\n    w outlives ha\n    tt outlives w\n    y outlives w\n    g0 outlives w\n    g0 outlives tt\n    var kk: Option<C{origin k}> = .None\n    var h: Option<E{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let a1: Option<s{tt}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let e4: Option<t{x}/ref{g0}/i32> = .None\n    let d = func [h@move] (z: ref{x}/i32) -> ref{w}/i32 => z\n" + CaseEnd, "")]
    [InlineData("lr-deep-v", CaseC + "func f<s/T>(w: ref/i32, v: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    v outlives ha\n    tt outlives v\n    y outlives v\n    w outlives v\n    tt outlives w\n    y outlives w\n    z outlives w\n    var mm: Option<C{origin m}> = .None\n    var kk: Option<C{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{m}/i32> = .None\n    let a1: Option<s{tt}/ref{m}/i32> = .None\n    let b0: Option<ref{v}/ref{k}/i32> = .None\n    let b1: Option<ref{m and y}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and z}/ref{x}/i32> = .None\n    let d = func [h@move] (q: ref{x}/i32) -> ref{w}/i32 => q\n" + CaseEnd, "")]
    [InlineData("lr-deep-i", CaseC + "func f<s/T>(q0: ref/i32, w: ref/i32, v: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    v outlives ha\n    tt outlives v\n    y outlives v\n    w outlives v\n    tt outlives w\n    y outlives w\n    z outlives w\n    q0 outlives w\n    var mm: Option<C{origin m}> = .None\n    var kk: Option<C{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{m}/i32> = .None\n    let a1: Option<s{tt}/ref{m}/i32> = .None\n    let b0: Option<ref{v}/ref{k}/i32> = .None\n    let b1: Option<ref{m and y}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and z}/ref{x}/i32> = .None\n    let d = func [h@move] (q: ref{q0}/i32) -> ref{x}/i32 => q\n" + CaseEnd, "UnprovenOriginRelation_Kd@24")]
    [InlineData("lr-leak2-i", CaseC + "func f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    tt outlives ha\n    w outlives ha\n    tt outlives w\n    y outlives w\n    q0 outlives w\n    var kk: Option<C{origin k}> = .None\n    var h: Option<C{origin x}> = .None\n    let a0: Option<ref{ha}/ref{k}/i32> = .None\n    let a1: Option<s{tt}/ref{k}/i32> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let e1: Option<ref{k and y}/ref{x}/i32> = .None\n    let d = func [h@move] (z: ref{q0}/i32) -> ref{x}/i32 => z\n" + CaseEnd, "UnprovenOriginRelation_Kd@17")]
    [InlineData("lr-cf-v", CaseC + "func g5<s2/U>(x: Option<ref{origin q}/i32>, y: s2{q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: ref/i32, z: s{origin m}/i32, w: ref/i32) -> i32\n    s is owner or ref\n    p outlives w\n    w outlives m\n    let t = g5<s/i32>(.Some(p), z@move)\n    var h: Option<C{origin x}> = .None\n    let k2: Option<ref{w}/ref{x}/i32> = .None\n    let k3: Option<ref{t}/ref{x}/i32> = .None\n    let d = func [h@move] (zz: ref{x}/i32) -> ref{w}/i32 => zz\n" + CaseEnd, "")]
    public void AChainEndIsComparedAtTheCaseItsRequestReadsItIn(string form, string program, string records)
        => AssertCaseRecord(form, program, records);

    // SPEC 15.6.3, 15.6.4, 8.15.2 (PLAN G3008, DECISIONS Q34): a pair's value that a nested body takes by case is contained in each borrow through which
    // it is reached; the pair's own Origin, its parent's, gets nothing from it. So the call's Loan goes with the taken value and ends with it: a Closure
    // that keeps the value (kept-v) and a nested function whose result is used last before the next call (last-v) leave none, where the join of the
    // receiver with the parent's Origin held it to the end of `f`; a result used after the next call keeps it (closure-i, nested-i).
    [Theory]
    [InlineData("kept-v", "    var h = func [v] () -> ()\n        let x = at(v)@follow\n        look(x@ref)\n    h()\n    h()\n", "")]
    [InlineData("closure-i", "    var h = func [v] () => at(v)@follow\n    let a = h()\n    let b = h()\n    look(a@ref)\n    look(b@ref)\n", "ComparisonLoanConflict_Kd@7")]
    [InlineData("last-v", "    func g(q: uniq/(s/T)) -> s{q}/T => q@follow\n    let a = g(v)\n    look(a@ref)\n    let b = g(v)\n    look(b@ref)\n", "")]
    [InlineData("nested-i", "    func g(q: uniq/(s/T)) -> s{q}/T => q@follow\n    let a = g(v)\n    let b = g(v)\n    look(a@ref)\n    look(b@ref)\n", "ComparisonLoanConflict_Kd@7")]
    public void AChildTakenByCaseGivesItsParentNothing(string form, string body, string records)
        => AssertCaseRecord(form, "func at<E>(p: uniq/E) -> uniq{p}/E => p\nfunc look<E>(x: ref/E) => ()\nfunc f<s/T>(v: uniq/(s/T)) -> ()\n    s is uniq\n" + body + "public func main() => ()\n", records);

    // SPEC 8.2.3, 8.15, 15.6.4 (PLAN G3367): a pair's target has the parts that an identity premise gives it, more positions than an abstract
    // one, others or none, and a borrow of it is one of the pair's storage in the owner case and of its referent in the uniq case: a write to it while the borrow
    // is used later is refused, one after the last use is not. Each row was a fault of the check. The storage is a local, a Field's pair slot, a Tuple's
    // element, a Closure's capture; the borrow is written, given by a call or behind a base's Field.
    [Theory]
    [InlineData("<s/T>(x: s/T, v: i32)", "T is i32\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q@follow")]
    [InlineData("<s/T, U>(x: s/T, v: U)", "T is U\n    U is i32\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q@follow")]
    [InlineData("<s/T, P>(x: s/T, v: i32)", "P is Has\n    P.Item is i32\n    T is P.Item\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q@follow")]
    [InlineData("<s/T, t/U>(x: s/T, v: i32)", "t is owner or uniq\n    T is t/U\n    U is i32\n    var own = x@move\n    let q = own@follow@follow@ref", "own@follow@follow = v", "q@follow")]
    [InlineData("<s/T>(x: s/T, v: ref{origin w}/i32)", "T is ref{w}/i32\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q@follow@follow")]
    [InlineData("<s/T>(x: s/T, v: (ref{origin w}/i32, i32))", "T is (ref{w}/i32, i32)\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q.0@follow")]
    [InlineData("<s/T>(x: s/T, v: Holder<ref{origin w}/i32>)", "T is Holder<ref{w}/i32>\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v@move", "q.item@follow")]
    [InlineData("<s/T>(x: s/T, v: Leaf<ref{origin w}/i32>)", "T is Leaf<ref{w}/i32>\n    var own = x@move\n    let q = own@follow.item@ref", "own@follow = v@move", "q@follow@follow")]
    [InlineData("<s/T>(x: s/T, v: [2 of i32])", "T is [2 of i32]\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v", "q[0]")]
    [InlineData("<s/T>(x: s/T, v: Array<i32>)", "T is Array<i32>\n    var own = x@move\n    let q = own@follow@ref", "own@follow = v@move", "q[0]")]
    [InlineData("<s/T>(x: s/T, v: ref{origin w}/i32)", "T is ref{w}/i32\n    var c = Cup.init(x@move)\n    let q = c.item@follow@ref", "c.item@follow = v", "q@follow@follow")]
    [InlineData("<s/T>(x: s/T, v: ref{origin w}/i32)", "T is Holder<ref{w}/i32>\n    var own = x@move\n    let q = lend(own@follow.item@ref)", "own@follow.item = v", "q@follow@follow")]
    [InlineData("<s/T>(x: s/T, v: Holder<ref{origin w}/i32>)", "T is Holder<ref{w}/i32>\n    var t = (x@move, 1)\n    let q = t.0@follow@ref", "t.0@follow = v@move", "q.item@follow")]
    [InlineData("<s/T>(x: s/T, v: i32)", "T is i32\n    var own = x@move\n    let q = func [own@ref] () => own@follow@follow", "own@follow = v", "q()")]
    public void ABorrowOfAPremisedTargetIsOneOfItsStorage(string signature, string body, string write, string use)
    {
        const string Declarations = "struct Holder<A>\n    public var item: A\n    public init(item: A) => self.item = item@move\nstruct Cup<s/T>\n    public var item: s/T\n    public init(item: s/T) => self.item = item@move\n" +
            "open struct Root<A>\n    public var item: A\n    public init(item: A) => self.item = item@move\nstruct Leaf<A>: Root<A>\n    public init(item: A): base(item@move) => ()\n" +
            "contract Has\n    associate Item\nfunc lend<A>(p: ref/A) -> ref/A => p\n";
        var head = $"{Declarations}func f{signature} -> i32\n    s is owner or uniq\n    {body}\n";
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", Records($"{head}    {write}\n    return {use}\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let z = {use}\n    {write}\n    return z\npublic func main() => ()\n"));
    }

    // `records`: each `Code@line`, separated by a space; none for a valid program.
    private static void AssertCaseRecord(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Join(" | ", records.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(record =>
            record.Split('@') is [var code, var line] ? $"{code}: {program.Split('\n')[int.Parse(line, CultureInfo.InvariantCulture) - 1].Trim()}" : record)));
}
