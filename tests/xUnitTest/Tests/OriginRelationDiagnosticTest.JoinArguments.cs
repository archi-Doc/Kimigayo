// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// The G216 (a) acceptance rows that implementation reviews 2 and 3 add to d3's (OriginRelationDiagnosticTest.ContextualParts.cs), written
// before the redesign one level higher (the owner, 2026-10-30): a join (`if`, `match`) at a call argument is valid (SPEC 10.5.1, 14.9.2);
// a join whose result sources wait for the call waits for it, for named calls and value calls alike, and an arm is bound in its own
// pattern scope; D-1 (the owner, 2026-10-29) records a relation the call judges at a position it opens at the argument, with the supplying
// payload related, whatever the Case's context; d3 §4.4 judges a join's sources as one value; a check never faults (AGENTS Diagnostics,
// SPEC 23). Forms are R4's (review 3's probes js*, jt2, mj2, pb1*) and BU's (review 2's B5 and G316's named twins, review 3's B6 and B7),
// copied as written, one form per program. Each row names its form and has its twin.
// The rows that wait for PLAN G216 (a) U2.2 (contextual parts, joins, nested generic calls, instantiated Types at calls and
// constructions, D-1) are kept on `claude/a5-g216a-t2-tests` and return with U2.2; the comments below may name them.
public partial class OriginRelationDiagnosticTest
{
    private const string PutT = "func put<T>(slot: uniq/T, v: T) => Kimi.Intrinsics.replace(slot, with: v@move)\n";

    private const string MatchNoneArms = "match c\n        true => .None\n        false => .None\n";

    private const string DepthHead = "func k(q: ref/i32, r: ref/i32, c: bool, d: bool) -> ref/i32 during r\n";

    private const string InnerDepth = "    func inner(p: ((Option<ref/(ref/i32 during q) during r>, i32), i32), x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string DepthJoin = "    return inner(if c => ((if d => .None else => .None, 1), 2) else => ((.None, 3), 4), q)\n";

    private const string PbH = "func h(o: Option<i32>) -> i32\n    return 0\n";

    private const string PbOption = "func k(o: Option<i32>) -> i32\n";

    private const string PbValue = "func k(o: Option<i32>, g: (Option<i32>) -> i32) -> i32\n";

    private const string OptionH = "func h(o: Option<i32>) -> i32 => 0\n";

    private const string RefOne = "func one(x: i32) -> i32 => x\n";

    private const string RefTwo = "func two(x: i32) -> i32 => x + 1\n";

    private const string RefThree = "func three(x: i64) -> i32 => 0\n";

    private const string ApFunc = "func ap(f: (i32) -> i32) -> i32 => f(1)\n";

    private const string RunHead = "func run(c: bool) -> i32\n";

    private const string RunG = "func run(c: bool, g: (Option<i32>) -> i32) -> i32\n";

    private const string RunK = "func run(c: bool, k: ((i32) -> i32) -> i32) -> i32\n";

    private const string Kf = "func kf(v: ref/i64 during x) -> ref/i64 during x => v\n";

    private const string Rr = "func rr(v: ref/i64) -> i64 => v\n";

    private const string FollowP = "func g(a: bool, p: ref/i64, q: ref/i64 during y) -> ref/i64 during y\n";

    private const string Kst = "func kst(v: ref/i64 during static) -> ref/i64 during static => v\n";

    private const string LocalN = "func f(a: bool, m: i64) -> i64\n    var n: i64 = 1\n";

    private const string BothX = "func g(a: bool, m: i64, sr: ref/i64) -> i64\n    var n: i64 = 1\n";

    private const string StaticG = "group G\n    public let s1: i64 = 7\n    public let s2: i64 = 8\n";

    private const string StaticV = "group G\n    public var s1: i64 = 7\n    public var s2: i64 = 8\n";

    private const string StaticF = "func f(a: bool) -> ref/i64 during static\n";

    private static readonly string[] FaultCodes = ["CheckFaulted_Kd", "InternalInvariant_Kd", "Unsupported_Kd"];

    // R3-B1 (review 3): put's `v: T` is a position the call opens, so a contextual payload's relation inside a join argument, also inside a
    // Tuple element (js2, js5), is recorded once at the argument with the payload related, as the direct and Tuple forms are (js3, js4);
    // a join's well-formedness is recorded once at the argument (jt2, mj2). Each `_ok` twin passes a value that outlives `q` or states the
    // relation.
    [Theory]
    [InlineData("js2_ok", PutT + "func good(p: uniq/(Option<ref/i32 during q>), c: bool, w: ref/i32 during q) -> i32\n    put(p, if c => .Some(w) else => .None)\n    return 0\n", "", null)]
    [InlineData("js3_ok", PutT + "func good(p: uniq/(Option<ref/i32 during q>), w: ref/i32 during q) -> i32\n    put(p, .Some(w))\n    return 0\n", "", null)]
    [InlineData("js4_ok", PutT + "func good(p: uniq/((Option<ref/i32 during q>, i32)), w: ref/i32 during q) -> i32\n    put(p, (.Some(w), 1))\n    return 0\n", "", null)]
    [InlineData("js5_ok", PutT + "func good(p: uniq/((Option<ref/i32 during q>, i32)), c: bool, w: ref/i32 during q) -> i32\n    put(p, (if c => .Some(w) else => .None, 1))\n    return 0\n", "", null)]
    [InlineData("jt2_ok", JoinHead + WithPremise + NestedInner + "    return inner(if c => .None else => .None, q)\n", "", null)]
    [InlineData("mj2_ok", JoinHead + WithPremise + NestedInner + "    return inner((" + MatchNoneArms + "    ), q)\n", "", null)]
    public void AJoinArgumentIsRecordedOnceAtTheArgument(string form, string body, string records, string? payload)
        => AssertRecordsRelating(form, body, records, payload);

    // Depth 2 (the redesign's structure row): a join inside a Tuple inside a join is one argument, judged and recorded once at it (dn2), with
    // a payload at an opened position related (dn2p, D-1); each twin states the relation or passes a value that outlives `q`.
    [Theory]
    [InlineData("dn2_ok", DepthHead + WithPremise + InnerDepth + DepthJoin, "", null)]
    [InlineData("dn2p_ok", PutT + "func good(p: uniq/((Option<ref/i32 during q>, i32)), c: bool, d: bool, w: ref/i32 during q) -> i32\n    put(p, if c => (if d => .Some(w) else => .None, 1) else => (.None, 2))\n    return 0\n", "", null)]
    public void ANestedJoinArgumentIsRecordedOnceAtTheArgument(string form, string body, string records, string? payload)
        => AssertRecordsRelating(form, body, records, payload);

    // Scaling (the redesign's structure row): k join arguments of join-in-Tuple depth d each record once at their argument, k records at
    // every size (kd); with the premise every size is valid (kd_ok). The class has no scaling helper, so the row asserts the records at
    // each size, not the work.
    [Theory]
    [InlineData("kd_ok", true)]
    public void JoinArgumentsRecordOncePerArgumentAtEverySize(string form, bool premise)
    {
        foreach (var count in new[] { 1, 2, 4, 8 })
        {
            foreach (var depth in new[] { 1, 2, 3 })
            {
                var (type, join) = NestedJoin(depth);
                var parameters = string.Concat(Enumerable.Range(0, count).Select(i => $"p{i}: {type}, "));
                var arguments = string.Concat(Enumerable.Repeat(join + ", ", count));
                var body = JoinHead + (premise ? WithPremise : string.Empty) + $"    func inner({parameters}x: ref/i32 during q) -> ref/i32 during r => x\n    return inner({arguments}q)\n";
                var records = premise ? string.Empty : string.Join("; ", Enumerable.Repeat($"UnprovenOriginRelation_Kd {join}", count));
                AssertRecords($"{form} k={count} d={depth}", body, records, null);
            }
        }
    }

    // R3-B2 (review 3): a `match` argument whose arm result uses the arm's pattern binding, at a value call (pb1b; in a `let`, pb1g; pb1h_v
    // over a by-value Subject) and a named call (pb1e, in a `let`), and the named forms without an arm binding (pb1c) or over a bool
    // (pb1d), is valid: the arm is bound in its own scope (SPEC 14.9.2) and the join waits for its call (SPEC 10.5.1). Dev accepts pb1b
    // and pb1g; the invalid twins are AFailingJoinArgumentIsALanguageError's pb1*_n rows and pb1h.
    [Theory]
    [InlineData("pb1b", PbValue + "    return g(match o\n        .Some(let x) => .Some(x)\n        .None => .None\n    )\n")]
    [InlineData("pb1c", PbH + PbOption + "    return h(match o\n        .Some(let x) => .Some(1)\n        .None => .None\n    )\n")]
    [InlineData("pb1d", PbH + "func k(c: bool) -> i32\n    return h(match c\n        true => .Some(1)\n        false => .None\n    )\n")]
    [InlineData("pb1e", PbH + PbOption + "    let r = h(match o\n        .Some(let x) => .Some(x)\n        .None => .None\n    )\n    return r\n")]
    [InlineData("pb1g", PbValue + "    let r = g(match o\n        .Some(let x) => .Some(x)\n        .None => .None\n    )\n    return r\n")]
    [InlineData("pb1h_v", PbValue + "    return g(match o@move\n        .Some(let x) => Option.Some(x)\n        .None => .None\n    )\n")]
    public void AMatchArgumentBindsItsArmInItsOwnScope(string form, string body)
        => AssertRecords(form, body, string.Empty, null);

    // BU's review-2 B5 forms at a value call (b5g, b5go, b5k) and G316's named twins (b5h, b5ho, b5ap), B7's `match` of references at a
    // value call (b7k) and its named twin (b7ap), and B6's valid twins in an unannotated `let` (b6h_ok, b6g_ok, b6ap_ok, b6fn_ok): a join
    // whose sources wait for the call is checked at the selected parameter Type on both call kinds (SPEC 10.5.1, 10.5.3, 14.9.2), so each
    // is valid. Dev accepts b5g, b5go, b5k, b7k, b6g_ok and b6fn_ok.
    [Theory]
    [InlineData("b5g", RunG + "    return g(if c => .None else => .Some(1))\n")]
    [InlineData("b5go", RunG + "    return g(if c => Option.None else => .Some(1))\n")]
    [InlineData("b5k", RefOne + RefTwo + RunK + "    return k(if c => one else => two)\n")]
    [InlineData("b5h", OptionH + RunHead + "    return h(if c => .None else => .Some(1))\n")]
    [InlineData("b5ho", OptionH + RunHead + "    return h(if c => Option.None else => .Some(1))\n")]
    [InlineData("b5ap", RefOne + RefTwo + ApFunc + RunHead + "    return ap(if c => one else => two)\n")]
    [InlineData("b7k", RefOne + RefTwo + RunK + "    return k(match c\n        true => one\n        false => two\n    )\n")]
    [InlineData("b7ap", RefOne + RefTwo + ApFunc + RunHead + "    return ap(match c\n        true => one\n        false => two\n    )\n")]
    [InlineData("b6h_ok", OptionH + RunHead + "    let a = h(if c => .None else => .Some(1))\n    return a\n")]
    [InlineData("b6g_ok", RunG + "    let a = g(if c => .None else => .Some(1))\n    return a\n")]
    [InlineData("b6ap_ok", RefOne + RefTwo + ApFunc + RunHead + "    let a = ap(if c => one else => two)\n    return a\n")]
    [InlineData("b6fn_ok", ApFunc + RunHead + "    let a = ap(if c => func [] (x: i32) -> i32 => x else => func [] (x: i32) -> i32 => x + 1)\n    return a\n")]
    public void AJoinArgumentWaitsForItsCallOnBothCallKinds(string form, string body)
        => AssertRecords(form, body, string.Empty, null);

    // The invalid twins: a join source that does not fit the selected parameter Type is a Language error at that source, on both call
    // kinds (SPEC 10.1: a waiting argument is checked after selection, not per candidate; 14.9.2 step 4), and B6's forms in an unannotated
    // `let` (a mismatch, a wrong arity, an unresolved payload name, a value call, references, and anonymous functions, which fault on dev
    // too) keep their Language errors. SPEC 23.1.2 leaves dependent records implementation-defined, so the row requires the failing part's
    // record (`required`, `Code text`; empty: any record) and allows further records, never Unsupported_Kd or a fault of the check. b6fn's
    // location is open: SPEC 10.5.4 lets an anonymous function's header filter candidates, which a join of them may or may not do. pb1h and
    // pb1h_n: a bare Place Subject is borrowed (SPEC 15.1.6, 14.8.1: `x` is `ref/i32`), so the qualified `Option.Some(x)` keeps its own
    // Type (10.5.1). At the value call `g` it does not adapt to the value's parameter Type (10.1 step 5, 10.2: a value call has no
    // candidate set), which is that source's own TypeMismatch_Kd, as pb1b_n's; at the declared function `h` (pb1h_h) it leaves the one
    // candidate inapplicable (10.5.1, 10.1; PLAN G924 AF-3b, ArgFlow ruling 123).
    [Theory]
    [InlineData("pb1b_n", PbValue + "    return g(match o\n        .Some(let x) => .Some(x == 0)\n        .None => .None\n    )\n", "TypeMismatch_Kd .Some(x == 0)")]
    [InlineData("pb1c_n", PbH + PbOption + "    return h(match o\n        .Some(let x) => .Some(true)\n        .None => .None\n    )\n", "NoApplicableOverload_Kd h(match o")]
    [InlineData("pb1d_n", PbH + "func k(c: bool) -> i32\n    return h(match c\n        true => .Some(true)\n        false => .None\n    )\n", "NoApplicableOverload_Kd h(match c")]
    [InlineData("pb1e_n", PbH + PbOption + "    let r = h(match o\n        .Some(let x) => .Some(x == 0)\n        .None => .None\n    )\n    return r\n", "NoApplicableOverload_Kd h(match o")]
    [InlineData("pb1g_n", PbValue + "    let r = g(match o\n        .Some(let x) => .Some(x == 0)\n        .None => .None\n    )\n    return r\n", "TypeMismatch_Kd .Some(x == 0)")]
    [InlineData(
        "pb1h",
        PbValue + "    return g(match o\n        .Some(let x) => Option.Some(x)\n        .None => .None\n    )\n",
        "TypeMismatch_Kd Option.Some(x)")]
    [InlineData(
        "pb1h_h",
        PbH + PbOption + "    return h(match o\n        .Some(let x) => Option.Some(x)\n        .None => .None\n    )\n",
        "NoApplicableOverload_Kd h(match o")]
    [InlineData(
        "pb1h_n",
        PbValue + "    return g(match o\n        .Some(let x) => Option.Some(x == 0)\n        .None => .None\n    )\n",
        "TypeMismatch_Kd Option.Some(x == 0)")]
    [InlineData("b5g_n", RunG + "    return g(if c => .None else => .Some(true))\n", "TypeMismatch_Kd .Some(true)")]
    [InlineData("b5go_n", RunG + "    return g(if c => Option.None else => .Some(true))\n", "TypeMismatch_Kd .Some(true)")]
    [InlineData("b5k_n", RefOne + RefThree + RunK + "    return k(if c => one else => three)\n", "TypeMismatch_Kd three")]
    [InlineData("b5h_n", OptionH + RunHead + "    return h(if c => .None else => .Some(true))\n", "NoApplicableOverload_Kd h(if c => .None else => .Some(true))")]
    [InlineData("b5ho_n", OptionH + RunHead + "    return h(if c => Option.None else => .Some(true))\n", "NoApplicableOverload_Kd h(if c => Option.None else => .Some(true))")]
    [InlineData("b5ap_n", RefOne + RefThree + ApFunc + RunHead + "    return ap(if c => one else => three)\n", "NoApplicableOverload_Kd ap(if c => one else => three)")]
    [InlineData("b7k_n", RefOne + RefThree + RunK + "    return k(match c\n        true => one\n        false => three\n    )\n", "TypeMismatch_Kd three")]
    [InlineData("b7ap_n", RefOne + RefThree + ApFunc + RunHead + "    return ap(match c\n        true => one\n        false => three\n    )\n", "NoApplicableOverload_Kd ap(match c")]
    [InlineData("b6h", OptionH + RunHead + "    let a = h(if c => .None else => .Some(true))\n    return a\n", "NoApplicableOverload_Kd h(if c => .None else => .Some(true))")]
    [InlineData("b6ar", OptionH + RunHead + "    let a = h(if c => .None else => .Some(1), 2)\n    return a\n", "NoApplicableOverload_Kd h(if c => .None else => .Some(1), 2)")]
    [InlineData("b6u", OptionH + RunHead + "    let a = h(if c => .None else => .Some(undefinedName))\n    return a\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("b6g", RunG + "    let a = g(if c => .None else => .Some(true))\n    return a\n", "TypeMismatch_Kd .Some(true)")]
    [InlineData("b6ap", RefOne + RefThree + ApFunc + RunHead + "    let a = ap(if c => one else => three)\n    return a\n", "NoApplicableOverload_Kd ap(if c => one else => three)")]
    [InlineData("b6fn", ApFunc + RunHead + "    let a = ap(if c => func [] (x: i32) -> i32 => x else => func [] (x: i64) -> i32 => 0)\n    return a\n", "")]
    public void AFailingJoinArgumentIsALanguageError(string form, string body, string required)
        => AssertLanguageErrors(form, body, required);

    // SPEC 14.9.2 steps 1 and 3, 15.6.1 (PLAN G2058): a join argument whose sources are all Places or borrow values is no one value; taken
    // through its sources, each source is borrowed or passed at the position's Type and its Origin related there (R7-O1), so the join
    // records as its twin with each source borrowed explicitly (a9x, p1x): at `during static` the Loans of `n` and `m` cannot outlive it,
    // at a call (a9i), a Tuple's part (a9t) and a payload (a9o); p's referent is not proven to outlive y (p1); a body-owned `n` returned
    // (p3). Each `v` row's call is `during x`, its own; kc2v relates the join and another argument to that one Origin. p1's
    // UnsatisfiedOriginRelation_Kd beside its twin's record (and p3's second, at the call) is PLAN G2084's found class-3 form (a relation
    // over a join with a `@follow` source at a `during` parameter, its valid twin rejected too), not this rule's.
    [Theory]
    [InlineData("a9i", Rr + Kst + LocalN + "    return rr(kst(if a => n else => m))\n", "UnsatisfiedOriginRelation_Kd: return rr(kst(if a => n else => m))")]
    [InlineData("a9x", Rr + Kst + LocalN + "    return rr(kst(if a => n@ref else => m@ref))\n", "UnsatisfiedOriginRelation_Kd: return rr(kst(if a => n@ref else => m@ref))")]
    [InlineData("a9v", Rr + Kf + LocalN + "    return rr(kf(if a => n else => m))\n", "")]
    [InlineData("a9t", Rr + "func kt(t: (ref/i64 during static, i32)) -> ref/i64 during static => t.0\n" + LocalN + "    return rr(kt((if a => n else => m, 1)))\n", "UnsatisfiedOriginRelation_Kd: return rr(kt((if a => n else => m, 1)))")]
    [InlineData("a9tv", Rr + "func kt(t: (ref/i64 during x, i32)) -> ref/i64 during x => t.0\n" + LocalN + "    return rr(kt((if a => n else => m, 1)))\n", "")]
    [InlineData("a9o", "func ko(o: Option<ref/i64 during static>) -> i64 => 0\n" + LocalN + "    return ko(.Some(if a => n else => m))\n", "UnsatisfiedOriginRelation_Kd: return ko(.Some(if a => n else => m))")]
    [InlineData("a9ov", "func ko(o: Option<ref/i64 during x>) -> i64 => 0\n" + LocalN + "    return ko(.Some(if a => n else => m))\n", "")]
    [InlineData("p1", Kf + FollowP + "    return kf(if a => p@follow else => q@follow)\n", "UnprovenOriginRelation_Kd: return kf(if a => p@follow else => q@follow) | UnsatisfiedOriginRelation_Kd: return kf(if a => p@follow else => q@follow)")]
    [InlineData("p1x", Kf + FollowP + "    return kf(if a => p@follow@ref else => q@follow@ref)\n", "UnprovenOriginRelation_Kd: return kf(if a => p@follow@ref else => q@follow@ref)")]
    [InlineData("p3", Kf + "func g3(a: bool, q: ref/i64 during y) -> ref/i64 during y\n    var n: i64 = 1\n    return kf(if a => n else => q@follow)\n", "UnsatisfiedOriginRelation_Kd: return kf(if a => n else => q@follow)")]
    [InlineData("kc2v", "func kc2(v: ref/i64 during x, w: ref/i64 during x) -> i64 => 0\n" + BothX + "    return kc2(if a => n else => m, sr)\n", "")]
    public void AJoinTakenThroughItsSourcesRelatesEachSourceAtItsPosition(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 14.9.2 step 3, 10.2 row 1, 11.8, 23.1.2 (PLAN G197, P42, G2058): a join of static Places taken through its sources borrows each
    // source at the position's Type. An immutable static's Borrow has Origin `static`: at a call (st-j), a Tuple's part (st-t) and a payload
    // (st-o), as its explicit twin (st-x) and a `let` whose Type is known first (st-l), and at `ref/i64` (st-r, st-rn; accepted before G2058
    // as one value's temporary); a local source beside it fails its own fit (st-j-i). A mutable one's is P42's located Unsupported_Kd at the
    // source (-m), which fails it before its Origin fit (JudgeSelectedInput), so no relation records beside it.
    [Theory]
    [InlineData("st-j", StaticG + Kst + StaticF + "    return kst(if a => G.s1 else => G.s2)\n", "")]
    [InlineData("st-x", StaticG + Kst + StaticF + "    return kst(if a => G.s1@ref else => G.s2@ref)\n", "")]
    [InlineData("st-l", StaticG + StaticF + "    let r: ref/i64 during static = if a => G.s1 else => G.s2\n    return r\n", "")]
    [InlineData("st-t", StaticG + "func kt(t: (ref/i64 during static, i32)) -> ref/i64 during static => t.0\n" + StaticF + "    return kt((if a => G.s1 else => G.s2, 1))\n", "")]
    [InlineData("st-o", StaticG + "func ko(o: Option<ref/i64 during static>) -> i64 => 0\nfunc f(a: bool) -> i64\n    return ko(.Some(if a => G.s1 else => G.s2))\n", "")]
    [InlineData("st-r", StaticG + Rr + "func f(a: bool) -> i64\n    return rr(if a => G.s1 else => G.s2)\n", "")]
    [InlineData("st-rn", StaticG + Rr + "func f(a: bool) -> i64\n    var n: i64 = 1\n    return rr(if a => G.s1 else => n)\n", "")]
    [InlineData("st-j-i", StaticG + Rr + Kst + "func f(a: bool) -> i64\n    var n: i64 = 1\n    return rr(kst(if a => G.s1 else => n))\n", "UnsatisfiedOriginRelation_Kd: return rr(kst(if a => G.s1 else => n))")]
    [InlineData("st-j-m", StaticV + Kst + StaticF + "    return kst(if a => G.s1 else => G.s2)\n", "Unsupported_Kd: public var s1: i64 = 7 | Unsupported_Kd: public var s2: i64 = 8 | Unsupported_Kd: return kst(if a => G.s1 else => G.s2)")]
    [InlineData("st-t-m", StaticV + "func kt(t: (ref/i64 during static, i32)) -> ref/i64 during static => t.0\n" + StaticF + "    return kt((if a => G.s1 else => G.s2, 1))\n", "Unsupported_Kd: public var s1: i64 = 7 | Unsupported_Kd: public var s2: i64 = 8 | Unsupported_Kd: return kt((if a => G.s1 else => G.s2, 1))")]
    [InlineData("st-r-m", StaticV + Rr + "func f(a: bool) -> i64\n    return rr(if a => G.s1 else => G.s2)\n", "Unsupported_Kd: public var s1: i64 = 7 | Unsupported_Kd: public var s2: i64 = 8 | Unsupported_Kd: return rr(if a => G.s1 else => G.s2)")]
    public void AStaticPlaceSourceIsLentByItsMutability(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // The SPEC 23.1.2 check of an invalid form: the program parses without a record, and its Error records include each of `required`
    // (each `Code text`, "; " between them; empty: any record), allow further dependent records, and never Unsupported_Kd or a fault of
    // the check.
    private static void AssertLanguageErrors(string form, string body, string required)
    {
        var source = body + Main;
        CompilationTestHelper.ParseSuccess(source, "Hello.kimi");
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        var shown = errors.Select(static x => $"{x.Code} {(x.Text ?? string.Empty).Split('\n')[0]}").ToArray();
        string[] each = required.Length == 0 ? [] : required.Split("; ");
        Assert.True(
            shown.Length > 0 && each.All(shown.Contains) && !errors.Any(static x => FaultCodes.Contains(x.Code)),
            $"{form}: expected a Language error{(required.Length == 0 ? string.Empty : $" with [{required}]")} and no {string.Join(", ", FaultCodes)}, found [{string.Join("; ", shown)}]");
    }

    // The depth-d join of JoinArgumentsRecordOncePerArgumentAtEverySize and its parameter Type: a join whose sources are Tuples holding the
    // depth d - 1 join or a plain part of the same Type.
    private static (string Type, string Join) NestedJoin(int depth)
    {
        var (type, join, plain) = ("Option<ref/(ref/i32 during q) during r>", ".None", ".None");
        for (var i = 1; i <= depth; i++)
        {
            (type, join, plain) = ($"({type}, i32)", $"if c => ({join}, {i}) else => ({plain}, 0)", $"({plain}, 0)");
        }

        return (type, join);
    }
}
