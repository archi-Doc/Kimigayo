// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Xunit;

namespace XunitTest;

/// <summary>The Semantics cases in which a region's slot exists (SPEC 8.1.2, 8.15.2) and those in which a Closure carries the region (SPEC
/// 15.6.5): each case has its own complete Types, so a pair layer's outer Origin is named in its binder's borrow cases alone (DECISIONS
/// RS-F6). A record is stated as <c>Code@line</c>, none for a valid program.</summary>
public sealed partial class MirBorrowsTest
{
    // `var c: D{x}` gives the covariant region x.s.
    private const string CaseD = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    // `C{x}` gives the contravariant region x.s.
    private const string CaseC = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    private const string CaseNeed = "func need<T>(t: ref/T) -> i32\n    T is Owned\n    return 0\n";

    private const string CaseOwned = "func need<T>(t: T) -> ()\n    T is Owned\n";

    private const string CaseW = "struct W<T>\n    T is Owned\n    public let v: T\n";

    // H's slot `a` is in every case, whatever its argument's Semantics.
    private const string CaseH = "struct H<s2/U> {a}\n    s2 is owner or ref\n    public let v: s2/U during a\n    public init(v: s2/U during a) => self.v = v@move\n";

    // The result's Origin is the argument's, so the call's region is fixed at the call.
    private const string CaseCall = "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\n";

    private const string CaseF = "func f<s/T>(p: ref/i32) -> i32\n    s is owner or ref\n";

    private const string CaseStatic = "func f<s/T>(p: ref/i32 during static) -> i32\n    s is owner or ref\n";

    // x.s is p in every case, and b names it where s is a borrow alone.
    private const string CaseSlot = "    var c: D{x} = D.init(v: p)\n    var b: Option<s/i32 during x.s> = .None\n";

    // y.s is hy.s in every case, and x.s is bounded below by y.s,
    private const string CaseLower = "    t is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n";

    // and by `static` where t is ref: there its candidate names no region.
    private const string CaseAbove = "    var g: Option<t/(ref/i32 during x.s) during static> = .None\n";

    private const string CaseEnd = "    return 0\npublic func main() => ()\n";

    private const string CasePointer = "func f<t/U>(p: raw/i32, n: ref/i32 during static, x: Option<t/i32 during a>) -> i32\n    t is owner or ref\n";

    // z.s is n's Origin where t owns, and its meet with a where t is ref.
    private const string CaseUpper = "    var c: D{z} = D.init(n)\n    var h: Option<t/i32 during z.s> = x@move\n";

    // An exclusive raw borrow kept at a Closure's written result, and one that only a Type with t's slot holds there.
    private const string CaseLend = "        unsafe => return (*p)@uniq@follow@ref\n";

    private const string CaseLendPair = "        unsafe\n            var k: D{m} = D.init((*p)@uniq@follow@ref)\n            var h2: Option<t/i32 during m.s> = .None\n            return h2@move\n";

    private const string CaseTwo = "func f<t/U, u/V>(p: raw/i32, hy: C) -> i32\n    t is owner or ref\n    u is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n"
        + CaseAbove + "    var g2: Option<u/(ref/i32 during y.s) during static> = .None\n";

    private const string CaseTwoUpper = "func f<t/U, u/V>(p: raw/i32, x: Option<t/i32 during a>, y: Option<u/i32 during static>) -> i32\n    t is owner or ref\n    u is owner or ref\n    var c: Option<D{z}> = .None\n    var h: Option<t/i32 during z.s> = x@move\n    var h2: Option<u/i32 during z.s> = y@move\n";

    // SPEC 15.2.3, 8.15.2, 8.1.2: `T is Owned` of a Type whose pair layer names x.s asks x.s to be `static` in the cases that have the slot
    // alone: over an own region, `static` there (ownslot-v; ownslot2-v in a Closure), both rejected before, and over a region carried
    // there alone (the owned and hdr rows; two binders, ow2-v and own-np-v; a Function Type's input, oft-v; the original `s/T`, oorig-v).
    // Invalid: a slot that every case has (ownslot-i), a parameter's Origin, judged once under the slot's Condition, where no premise
    // makes it `static` (owned-param-i), and a region that is not `static` where the slot exists (owned-slot-i).
    [Theory]
    [InlineData("ownslot-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<t/i32 during x.s> = .None\n    return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot2-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<t/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("owned-slot-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("owned-let-v", CaseD + CaseNeed + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr-slot-v", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] (o: Option<W<s/i32 during x.s>>) -> i32 => 0\n" + CaseEnd, "")]
    [InlineData("ow2-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref/i32 during static) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: (Option<s/i32 during x.s>, Option<t/i32 during x.s>) = (.None, .None)\n    let d = func [b@move] () -> i32\n        let k: Option<t/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("own-np-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref/i32 during static) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: Option<s/(t/i32 during x.s) during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr2b-v", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let e = func [k@move] (o: Option<W<s/i32 during x.s>>) -> i32 => 0\n        return 0\n" + CaseEnd, "")]
    [InlineData("oft-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let z: Option<(Option<s/i32 during x.s>) -> i32> = .None\n        return need(z@ref)\n" + CaseEnd, "")]
    [InlineData("oorig-v", CaseD + CaseNeed + CaseStatic + "    T is Owned\n    var c: D{x} = D.init(v: p)\n    var b: Option<s/T during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot-i", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<ref/i32 during x.s> = .None\n    return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("owned-param-i", CaseD + CaseNeed + "func f<s/T>(p: ref/i32, o: Option<s/i32 during p>) -> i32\n    s is owner or ref\n    return need(o@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd@9")]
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
    [InlineData("r36-dir-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>, v: s/i32 during q) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("r36-v", CaseOwned + "func pass<t/U>(a: t/U) -> t/U\n    t is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>, v: s/i32 during q) -> i32\n    s is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "")]
    [InlineData("d6-uniq-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>, v: s/i32 during q) -> i32\n    s is owner or ref or uniq\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-two-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>, u: t/i32, v: s/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-two-t-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>, u: s/i32, v: t/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-meet-v", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during q) during static>, x: Option<s/(ref/i32 during p) during static>, v: s/i32 during (q and p)) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("d6-let-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    let k: ref/i32 = q\n    let m: Option<s/i32 during k> = .None\n    need(m@move)\n" + CaseEnd, "")]
    [InlineData("d6-clo-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<s/i32 during q> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("d6-nest-v", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during p) during static>, v: Option<s/(ref/i32 during q) during p>) -> i32\n    s is owner or ref\n    origin q outlives static\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("m6-call-src2-v", CaseOwned + "func pick<u/U>(a: u/U, b: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during q) during static>, y: Option<s/(ref/i32 during p) during static>, v: s/i32 during q, x: s/i32 during p) -> i32\n    s is owner or ref\n    need(pick(v@move, x@move))\n" + CaseEnd, "")]
    [InlineData("m6-clo-two-t-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<t/i32 during q> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("m6-clolet-v", CaseOwned + "func f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    let k: ref/i32 = q\n    let c = func [k] () -> i32\n        let m: Option<s/i32 during k> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "")]
    [InlineData("m6-nest2-v", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during p) during static>, x: Option<t/(ref/i32 during q) during static>, v: Option<s/(t/i32 during q) during p>) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "")]
    [InlineData("m6-over-slot-v", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(q: ref/i32, w: Option<s1/(ref/i32 during q) during static>, v: s1/i32 during q) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(v@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3")]
    [InlineData("d6-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>, v: s/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("d6-meet-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during q) during static>, v: s/i32 during (q and p)) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@5")]
    [InlineData("d6-nest-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, v: Option<s/(ref/i32 during q) during p>) -> i32\n    s is owner or ref\n    origin q outlives static\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("r36-i", CaseOwned + "func pass<t/U>(a: t/U) -> t/U\n    t is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, v: s/i32 during q) -> i32\n    s is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("r36-all-i", CaseOwned + "func pass2(a: ref/i32) -> ref/i32\n    return a\nfunc f<s/T>(q: ref/i32, w: Option<s/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    need(pass2(q))\n" + CaseEnd, "UnprovenConstraint_Kd@7")]
    [InlineData("d6-over-i", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(x: ref/i32) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(x@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3 UnprovenConstraint_Kd@11")]
    [InlineData("m6-call-src2-i", CaseOwned + "func pick<u/U>(a: u/U, b: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during q) during static>, v: s/i32 during q, x: s/i32 during p) -> i32\n    s is owner or ref\n    need(pick(v@move, x@move))\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-call-two-i", CaseOwned + "func pass<u/U>(a: u/U) -> u/U\n    u is owner or ref\n    return a@move\nfunc f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>, v: s/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(pass(v@move))\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-clo-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let c = func [q] () -> i32\n        let m: Option<s/i32 during q> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-clolet-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let k: ref/i32 = q\n    let c = func [k] () -> i32\n        let m: Option<s/i32 during k> = .None\n        need(m@move)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-implicit-i", CaseOwned + "func f<s/T>(v: s/i32) -> i32\n    s is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@5")]
    [InlineData("m6-let-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    let k: ref/i32 = q\n    let m: Option<s/i32 during k> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@8")]
    [InlineData("m6-letvar-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, w: Option<t/(ref/i32 during q) during static>) -> i32\n    s is owner or ref\n    t is owner or ref\n    var k: ref/i32 = q\n    let j: ref/i32 = k\n    let m: Option<s/i32 during j> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@9")]
    [InlineData("m6-meet-two-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during q) during static>, x: Option<t/(ref/i32 during p) during static>, v: s/i32 during (q and p)) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("m6-nest2-i", CaseOwned + "func f<s/T, t/U>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during p) during static>, x: Option<s/(ref/i32 during q) during static>, v: Option<s/(t/i32 during q) during p>) -> i32\n    s is owner or ref\n    t is owner or ref\n    need(v@move)\n" + CaseEnd, "UnprovenConstraint_Kd@6")]
    [InlineData("m6-over-slot-i", CaseOwned + "func f<s1/T1, s2/T2, s3/T3, s4/T4, s5/T5, s6/T6, s7/T7>(q: ref/i32, w: Option<s2/(ref/i32 during q) during static>, v: s1/i32 during q) -> i32\n    s1 is owner or ref\n    s2 is owner or ref\n    s3 is owner or ref\n    s4 is owner or ref\n    s5 is owner or ref\n    s6 is owner or ref\n    s7 is owner or ref\n    need(v@move)\n" + CaseEnd, "OwnershipCaseLimit_Kd@3 UnprovenConstraint_Kd@11")]
    [InlineData("m6-varmix-i", CaseOwned + "func f<s/T>(q: ref/i32, p: ref/i32, w: Option<s/(ref/i32 during p) during static>) -> i32\n    s is owner or ref\n    var k: ref/i32 = p\n    let m: Option<s/i32 during (k and q)> = .None\n    need(m@move)\n" + CaseEnd, "UnprovenConstraint_Kd@7")]
    public void ACaseFreeOwnedJudgmentIsMadeUnderItsSlotsCondition(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.6.5, 8.15.2 (PLAN G1951): a Closure body reads x.s as its value in the cases where a binding it captures names it, or a region
    // it reaches in turn does. Invalid, each accepted before: the slot of a pair layer, where the relation is required in every case
    // (the q15, own, cons, st, ct and ft rows), in another binder's cases (two) or through a candidate that names the region in some
    // cases alone (turn, lo2, lo3, nb2, np2, the comp rows), by way of a nested Closure (nest) or a captured one's captures and signature
    // (clo, its result's or its parameter's own signature too), of an enclosing call's region (encl) and of a call's region of the body,
    // whose value names x.s as the relation itself would (the fx rows). Valid: another capture names it in every case, the relation is
    // required in the slot's cases alone, a declared Type's slot is in every case (nom-v; in a captured Closure's signature, the nom0 and
    // nomp rows), and a region reached in turn is read in the cases that reach it, at a meet's operand too (the long rows, im3-meet-v;
    // im3-meet-i has one record, hy.s's: z.s, which x.s's value names where t is owner alone, is read in turn).
    [Theory]
    [InlineData("q15-abs-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-bor-i", CaseD + CaseF + CaseSlot + "    let d = func [b@ref] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-omit-i", CaseD + CaseF + CaseSlot + "    let d = func (w: ref/i32 during x.s) -> ref/i32 during p\n        let k = b@ref\n        return w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("own-let-i", CaseD + CaseF + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-short-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during p) -> ref/i32 during x.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("own-meet-i", CaseD + "func f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var b: Option<s/i32 during (x.s and y.s)> = .None\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("own-none-i", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner\n" + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@8")]
    [InlineData("two-t-i", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" + CaseSlot + "    let d = func [b@move] (w: Option<t/i32 during x.s>) -> Option<t/i32 during p> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("two-all-i", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: (Option<s/i32 during x.s>, Option<t/i32 during x.s>) = (.None, .None)\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("turn-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [k@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("turn-and-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    var b: Option<s/i32 during y.s> = .None\n    let d = func [b@move] (w: Option<t/i32 during x.s>) -> Option<t/i32 during p> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("lo2-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during hy.s) -> ref/i32 during y.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("lo3-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives (y.s and z.s)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [b@move] (w: ref/i32 during hz.s) -> ref/i32 during z.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("nest-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32\n        let e = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("nest-in-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let e = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("nest-own-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let e = func [k@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("nest-lo-i", CaseC + "func f<t/U>(hu: C) -> i32\n    t is owner or ref\n    var cu: C{u} = hu@move\n    var cy: Option<C{y}> = .None\n        origin y.s outlives u.s\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    var h: Option<t/i32 during u.s> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during y.s> = .None\n        let l: Option<t/i32 during u.s> = .None\n        let e = func [k@move, l@move] (w: ref/i32 during hu.s) -> ref/i32 during u.s => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@16")]
    [InlineData("clo-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> Option<s/i32 during x.s> => b@move\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-own-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => 0\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-arg-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (a: Option<s/i32 during x.s>) -> i32 => 0\n        let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("cons-i", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner or uniq\n" + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p\n        let k = b@move\n        return w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("nb2-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    let d = func [b@move] (w: Option<s/i32 during hy.s>) -> Option<s/i32 during y.s> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("np2-i", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var b: Option<s/(t/i32 during x.s) during y.s> = .None\n    let d = func [b@move] (w: Option<s/i32 during x.s>) -> Option<s/i32 during p> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("st-i", CaseD + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => 0\n    let z = (d@move, 1)\n    let e = func [z@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("ct-i", CaseD + "struct S<s/T>\n    s is owner or ref\n    public let n: i32\n    public func f(self: ref/Self, p: ref/i32) -> i32\n        var c: D{x} = D.init(v: p)\n        var b: Option<s/i32 during x.s> = .None\n        let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@10")]
    [InlineData("ft-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    var z: Option<(Option<s/i32 during x.s>) -> i32> = .None\n    let d = func [z@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("lo2-longy-i", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during y.s) -> ref/i32 during hy.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("im3-meet-i", CaseC + "func f<t/U>(hy: C, hz: C, hw: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives (y.s and z.s)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [b@move] (w: ref/i32 during (x.s and hy.s)) -> ref/i32 during hz.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@11")]
    [InlineData("clo-ret-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let mk = func [] (z: i32) => func [] (a: Option<s/i32 during x.s>) -> i32 => 0\n        let e = func [mk@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("clo-ft-i", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (cb: Option<(Option<s/i32 during x.s>) -> i32>) -> i32 => 0\n        let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@9")]
    [InlineData("comp-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    var h: Option<s/i32 during y.s> = .None\n    let d = func [b@move, h@move] (w: ref/i32 during hy.s) -> ref/i32 during y.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("comp-t-i", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    var h: Option<s/i32 during y.s> = .None\n    let d = func [b@move, h@move] (w: Option<t/i32 during hy.s>) -> Option<t/i32 during y.s> => w@move\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("encl-i", CaseD + CaseCall + CaseF + "    var t = g4(.Some(p))\n    var b: Option<s/i32 during t> = .None\n    let d = func [b@move] (w: ref/i32 during t) -> ref/i32 during p => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    [InlineData("fx-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxu-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> i32\n        let t = g4(.Some(w))\n        let u: ref/i32 during p = t\n        return 0\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxp-i", CaseD + "func pair<T>(x: T, y: Option<ref/i32 during q>) -> (T, ref/i32 during q)\n    return $abort(\"no\")\n" + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p\n        let t = pair(1, .Some(w))\n        return t.1\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxc-i", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> D during p\n        let t = g4(.Some(w))\n        return D.init(v: t)\n" + CaseEnd, "UnprovenOriginRelation_Kd@12")]
    [InlineData("fxl-i", CaseC + CaseCall + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during y.s) -> ref/i32 during hy.s\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "UnprovenOriginRelation_Kd@14")]
    [InlineData("q15-abs-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("own-short-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref/i32 during p) -> ref/i32 during x.s => w\n" + CaseEnd, "")]
    [InlineData("own-ref-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move] (w: Option<s/i32 during x.s>) -> Option<s/i32 during p> => w@move\n" + CaseEnd, "")]
    [InlineData("own-all-v", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is ref\n" + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("nom-v", CaseD + CaseH + CaseF + "    var b: Option<H<s/i32>{x}> = .None\n        origin p outlives x.a\n    let d = func [b@move] (w: ref/i32 during x.a) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("two-t-v", CaseD + "func f<s/T, t/U>(p: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: (Option<s/i32 during x.s>, Option<t/i32 during x.s>) = (.None, .None)\n    let d = func [b@move] (w: Option<t/i32 during x.s>) -> Option<t/i32 during p> => w@move\n" + CaseEnd, "")]
    [InlineData("turn-ref-v", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [k@move] (w: Option<t/i32 during x.s>) -> Option<t/i32 during p> => w@move\n" + CaseEnd, "")]
    [InlineData("turn-and-v", CaseD + "func f<s/T, t/U>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var k: D{y} = D.init(v: q)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    var b: Option<s/i32 during y.s> = .None\n    let d = func [b@move] () -> i32\n        let e: Option<s/(t/i32 during x.s) during p> = .None\n        return 0\n" + CaseEnd, "")]
    [InlineData("lo2-own-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move, cy@move] (w: ref/i32 during hy.s) -> ref/i32 during y.s => w\n" + CaseEnd, "")]
    [InlineData("lo2-cover-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    var h: Option<t/i32 during y.s> = .None\n    let d = func [b@move, h@move] (w: ref/i32 during hy.s) -> ref/i32 during y.s => w\n" + CaseEnd, "")]
    [InlineData("lo3-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives (y.s and z.s)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [b@move, cz@move] (w: ref/i32 during hz.s) -> ref/i32 during z.s => w\n" + CaseEnd, "")]
    [InlineData("nest-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let e = func [b@move, c@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("nest-own-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let e = func [k@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("nest-lo-v", CaseC + "func f<t/U>(hu: C) -> i32\n    t is owner or ref\n    var cu: C{u} = hu@move\n    var cy: Option<C{y}> = .None\n        origin y.s outlives u.s\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    var h: Option<t/i32 during u.s> = .None\n    let d = func [b@move, h@move] () -> i32\n        let k: Option<ref/i32 during y.s> = .None\n        let l: Option<t/i32 during u.s> = .None\n        let e = func [k@move, l@move] (w: ref/i32 during hu.s) -> ref/i32 during u.s => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("clo-v", CaseD + CaseF + CaseSlot + "    let d = func [b@move, c@move] () -> i32 => 0\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("clo-arg-v", CaseD + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (a: ref/i32 during x.s) -> i32 => 0\n        let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("cons-v", CaseD + "func f<s/T>(p: ref/i32) -> i32\n    s is owner or uniq\n" + CaseSlot + "    let d = func [b@move] () -> Option<s/i32 during p> => b@move\n" + CaseEnd, "")]
    [InlineData("lo2-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during hy.s => w\n" + CaseEnd, "")]
    [InlineData("lo3-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives (y.s and z.s)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during (hy.s and hz.s) => w\n" + CaseEnd, "")]
    [InlineData("lo5-long-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var b: C{x} = cy@move\n" + CaseAbove + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during hy.s => w\n" + CaseEnd, "")]
    [InlineData("lo2-longb-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during x.s) -> i32\n        let r: ref/i32 during hy.s = w\n        return 0\n" + CaseEnd, "")]
    [InlineData("lo2-longn-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let e = func [k@move] (w: ref/i32 during x.s) -> ref/i32 during hy.s => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("im3-meet-v", CaseC + "func f<t/U>(hy: C, hz: C, hw: C) -> i32\n    t is owner or ref\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives (y.s and z.s)\n    var g: Option<t/(ref/i32 during x.s) during y.s> = .None\n    let d = func [b@move] (w: ref/i32 during (x.s and hy.s)) -> ref/i32 during (hy.s and hz.s) => w\n" + CaseEnd, "")]
    [InlineData("clo-nom0-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (a: Option<H<i32> during x.s>) -> i32 => 0\n        let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("mk-nom0-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    var c: D{x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] (a: Option<H<i32> during q>) -> i32 => 0\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("mk-nom0-ret-v", CaseD + CaseH + "func f(p: ref/i32) -> i32\n    var c: D{x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] () -> Option<H<i32> during q> => .None\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("clo-nomp-v", CaseD + CaseH + CaseF + "    let o = func [] (p1: ref/i32) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (a: Option<H<s/i32 during p1> during x.s>) -> i32 => 0\n        let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p1 => w\n        return 0\n" + CaseEnd, "")]
    [InlineData("mk-nomp-v", CaseD + CaseH + CaseF + "    var c: D{x} = D.init(v: p)\n    let mk = func [] (q: ref/i32) => func [] (a: Option<H<s/i32 during q> during q>) -> i32 => 0\n    let d = mk(c.v)\n    let e = func [d@move] (w: ref/i32 during x.s) -> ref/i32 during p => w\n" + CaseEnd, "")]
    [InlineData("comp-s-v", CaseC + "func f<t/U, s/T>(hy: C, hz: C) -> i32\n    t is owner or ref\n    s is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    var h: Option<s/i32 during y.s> = .None\n    let d = func [b@move, h@move] (w: Option<s/i32 during hy.s>) -> Option<s/i32 during y.s> => w@move\n" + CaseEnd, "")]
    [InlineData("fx-v", CaseD + CaseCall + CaseF + CaseSlot + "    let d = func [b@move, c@move] (w: ref/i32 during x.s) -> ref/i32 during p\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "")]
    [InlineData("lo-cover-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n    t is owner or ref\n    origin hz.s outlives hy.s\n    var cy: C{y} = hy@move\n    var cz: C{z} = hz@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n    var g: Option<t/(ref/i32 during x.s) during z.s> = .None\n    var h: Option<t/i32 during y.s> = .None\n    let d = func [b@move, h@move] (w: ref/i32 during hy.s) -> ref/i32 during y.s => w\n" + CaseEnd, "")]
    [InlineData("fxl-long-v", CaseC + CaseCall + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during hy.s\n        let t = g4(.Some(w))\n        return t\n" + CaseEnd, "")]
    public void AClosureCarriesARegionInTheCasesThatNameIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.2.3, 15.6.5, 8.15.2 (PLAN G1951): an Owned proof in a Closure's body or header reads a carried region as its value in the
    // cases that carry it alone: required in every case, it is unproven (each accepted before; own-both-i and own-both2-i ask the same
    // Type at the slot too, in either order; fxo-i through a call's region of the body, whose value names x.s). Valid: carried in every
    // case, a region reached in turn in one case too (lo2-owned-v), and through a call's region at the slot alone (the fxo-slot rows).
    [Theory]
    [InlineData("owned-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@13")]
    [InlineData("owned-let-i", CaseD + CaseNeed + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@13")]
    [InlineData("owned-arg2-i", CaseD + CaseNeed + CaseStatic + "    let o = func [] (p1: ref/i32 during static) -> i32\n        var c: D{x} = D.init(v: p1)\n        let d = func [] (a: Option<s/i32 during x.s>) -> i32 => 0\n        let e = func [d@move] () -> i32\n            let k: Option<ref/i32 during x.s> = .None\n            return need(k@ref)\n        return 0\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("hdr-i", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] (o: Option<W<ref/i32 during x.s>>) -> i32 => 0\n" + CaseEnd, "UnprovenConstraint_Kd@11")]
    [InlineData("own-both-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let n = need(b@ref)\n        let k: Option<ref/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("own-both2-i", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let n = need(k@ref)\n        return need(b@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@13")]
    [InlineData("fxo-i", CaseD + CaseCall + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> i32\n        let t = g4(.Some(w))\n        let k: Option<ref/i32 during t> = .None\n        return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@16")]
    [InlineData("owned-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move, c@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("hdr-v", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move, c@move] (o: Option<W<ref/i32 during x.s>>) -> i32 => 0\n" + CaseEnd, "")]
    [InlineData("lo2-owned-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n    t is owner or ref\n    origin hy.s outlives static\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n" + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("fxo-slot-v", CaseD + CaseCall + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] (w: ref/i32 during x.s) -> i32\n        let t = g4(.Some(w))\n        let k: Option<s/i32 during t> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("fxo2-slot-v", CaseD + CaseCall + CaseNeed + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] (w: ref/i32 during x.s) -> i32\n        let t = g4(.Some(w))\n        let k: Option<s/i32 during t> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    public void AnOwnedProofReadsACarriedRegionInTheCasesThatCarryIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 15.6.5, 8.15.2: valid programs these rows reject until RegionSolution reads each case by itself. lo2-prem-v (RS-6b's classes): the
    // relation holds by y.s = hy.s where t is owner, and by the input's well-formedness where t is ref.
    [Theory]
    [InlineData("lo2-prem-v", CaseC + "func f<t/U>(hy: C, hz: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] (w: ref/i32 during hy.s, z: Option<t/(ref/i32 during hy.s) during y.s>) -> ref/i32 during y.s => w\n" + CaseEnd, "UnprovenOriginRelation_Kd@10")]
    public void ARelationThatEachCaseProvesItsOwnWayIsUnprovenPending(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    // SPEC 5.2.2, 8.15.2, 15.3.6, 15.6.5 (PLAN G2013; DECISIONS R7-M319): an exclusive raw borrow's Origin is refused at a region that is
    // `static` in one case, where the Closure carries the region in that case alone (the low rows: y.s, of hy.s or of a pair's `static`) or
    // in every case (the up rows: z.s, whose one candidate where t owns is `static`; in turn, a nested Closure). Each was accepted before.
    // A proof beside it still asks every case (both-i: v is unproven where t is ref, the second record; the only one before). Valid: the
    // region is `static` in no case (low-hy-v, up-b-v), or not in a case that has the slot (low2-slot-v, up-slot-v, up2-slot-v) or that
    // carries the region (up-cap-v). Programs of `artifacts/units/g2013/review-probes/`, labelled from SPEC before the runs.
    [Theory]
    [InlineData("low-i", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n    origin hy.s == static\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] () -> ref/i32 during y.s\n" + CaseLend + CaseEnd, "UnsatisfiedOriginRelation_Kd@12")]
    [InlineData("low2-i", CaseC + CaseTwo + "    let d = func [b@move, p] () -> ref/i32 during y.s\n" + CaseLend + CaseEnd, "UnsatisfiedOriginRelation_Kd@13")]
    [InlineData("up-i", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> ref/i32 during z.s\n" + CaseLend + CaseEnd, "UnsatisfiedOriginRelation_Kd@9")]
    [InlineData("up2-i", CaseD + CaseTwoUpper + "    let d = func [c@move, p] () -> ref/i32 during z.s\n" + CaseLend + CaseEnd, "UnsatisfiedOriginRelation_Kd@11")]
    [InlineData("up-turn-i", CaseD + CasePointer + CaseUpper + "    var c2: D{z2} = c@move\n    let d = func [c2@move, p] () -> ref/i32 during z2.s\n" + CaseLend + CaseEnd, "UnsatisfiedOriginRelation_Kd@10")]
    [InlineData("up-nest-i", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> i32\n        let e = func [c@move, p] () -> ref/i32 during z.s\n    " + CaseLend + "        return 0\n" + CaseEnd, "UnsatisfiedOriginRelation_Kd@10")]
    [InlineData("both-i", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n    origin hy.s == static\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] (v: ref/i32 during y.s, w: uniq/(ref/i32 during y.s)) -> ref/i32 during hy.s\n        unsafe\n            w@follow = (*p)@uniq@follow@ref\n            return v\n" + CaseEnd, "UnsatisfiedOriginRelation_Kd@13 UnprovenOriginRelation_Kd@14")]
    [InlineData("low-hy-v", CaseC + "func f<t/U>(p: raw/i32, hy: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move, p] () -> ref/i32 during y.s\n" + CaseLend + CaseEnd, "")]
    [InlineData("low2-slot-v", CaseC + CaseD + CaseTwo + "    let d = func [b@move, p] () -> Option<t/i32 during y.s>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up-b-v", CaseD + "func f<t/U>(p: raw/i32, n: ref/i32 during b, x: Option<t/i32 during a>) -> i32\n    t is owner or ref\n" + CaseUpper + "    let d = func [c@move, p] () -> ref/i32 during z.s\n" + CaseLend + CaseEnd, "")]
    [InlineData("up-slot-v", CaseD + CasePointer + CaseUpper + "    let d = func [c@move, p] () -> Option<t/i32 during z.s>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up2-slot-v", CaseD + CaseTwoUpper + "    let d = func [c@move, p] () -> Option<t/i32 during z.s>\n" + CaseLendPair + CaseEnd, "")]
    [InlineData("up-cap-v", CaseD + CasePointer + CaseUpper + "    let d = func [h@move, p] () -> ref/i32 during z.s\n" + CaseLend + CaseEnd, "")]
    public void AnExclusiveRawBorrowIsRefusedWhereOneCaseIsStatic(string form, string program, string records)
        => AssertCaseRecord(form, program, records);

    // `records`: each `Code@line`, separated by a space; none for a valid program.
    private static void AssertCaseRecord(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Join(" | ", records.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(record =>
            record.Split('@') is [var code, var line] ? $"{code}: {program.Split('\n')[int.Parse(line, CultureInfo.InvariantCulture) - 1].Trim()}" : record)));
}
