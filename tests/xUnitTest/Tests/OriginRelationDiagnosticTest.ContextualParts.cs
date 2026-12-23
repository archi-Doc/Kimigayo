// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// The G216 (a) acceptance tests that the problem statement d3 adds (see OriginRelationDiagnosticTest.NestedSignatures.cs for d2's): each
// call proves the well-formedness of every instantiated parameter Type (SPEC 15.6.1, 15.6.4 step 3), also where a part of the argument
// takes its Type from the call: a nested generic call, a part of a Tuple, array or empty literal, a part inside a Closure body, a joined
// argument, a Case and a value call's argument. A record of an argument's well-formedness is at that argument; under D-1 (the owner,
// 2026-10-29, 「選択肢 (a)：引数に記録し、payload を関連位置に添える」) a call records a relation that a contextual Case's payload supplies at
// the argument it judges, with the payload as a related location. Each row names its form, states every Error record as
// `Code text` (AssertRecords) and has its twin.
// The rows that wait for PLAN G216 (a) U2.2 (contextual parts, joins, nested generic calls, instantiated Types at calls and
// constructions, D-1) are kept on `claude/a5-g216a-t2-tests` and return with U2.2; the comments below may name them.
public partial class OriginRelationDiagnosticTest
{
    private const string OwnH = "func h(q: ref/i32, r: ref/i32, x: Option<ref/(ref/i32 during q) during r>) -> ref/i32 during r\n    return q\n";

    private const string LocalUse = "func bad(a: ref/i32, b: ref/i32) -> i32\n";

    private const string MkNone = "func mkNone<T>() -> Option<T>\n    return .None\n";

    private const string IdFunc = "func id<T>(x: T) -> T => x@move\n";

    private const string WrapFunc = "func wrap<T>(x: Option<T>) -> Option<T> => x@move\n";

    private const string PairFunc = "func pair<T>(x: T) -> (T, i32) => (x@move, 1)\n";

    private const string RbCall = "func mk<T>(x: (T, Option<ref/(ref/i32 during b) during a>), z: ref/i32 during b) -> (T, ref/i32 during a) => $abort(\"mk\")\n";

    private const string Mk2Call = "func mk2<T>(w: Option<ref/T during static>) -> T => $abort(\"mk2\")\n";

    private const string Mk2RefCall = "func mk2r<T>(w: Option<ref/T during static>) -> ref/T during static => $abort(\"mk2r\")\n";

    private const string Mk2TupleCall = "func mk2t<T>(w: Option<ref/T during static>) -> (T, i32) => $abort(\"mk2t\")\n";

    private const string MkAnyCall = "func mkAny<U>() -> U => $abort(\"any\")\n";

    private const string PairK = "func k<s/X>(a: ref/(s/X)) -> i32\n";

    private const string PairLet = "    let y: ref/(s/X) during a = mkAny()\n    return 0\n";

    private const string RunCall = "func run<T>(f: (T) -> i32, s: T) -> i32 => 0\n";

    private const string NnHead = "func k(q: ref/i32, r: ref/i32, c: bool, d: bool) -> ref/i32 during r\n";

    private const string NnInner = "    func inner(p: (Option<ref/(ref/i32 during q) during r>, i32), x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string NdInner = "    func inner(p: Option<ref/(ref/i32 during q) during r>, x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string WfEnum = "enum WF<T>\n    Make((T) -> i32, Option<ref/T during static>)\n    Empty\nfunc mkf<T>(f: (T) -> i32, w: Option<ref/T during static>) -> WF<T>\n    return WF.Make(f@move, w@move)\n";

    private const string WtEnum = "enum WT<T>\n    Make((T, i32), Option<ref/T during static>)\n    Empty\nfunc mkt<T>(t: (T, i32), w: Option<ref/T during static>) -> WT<T>\n    return WT.Make(t@move, w@move)\n";

    private const string PassStruct = "struct S\n    public init() => ()\n    public func pass<T>(self: ref/Self, x: T) -> T => x@move\n";

    private const string EmptyStruct = "struct E<T>\n    public init() => ()\n";

    private const string InnerE = "    func inner(p: E<Option<ref/(ref/i32 during q) during r>>, x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string InnerPair = "    func inner(p: (Option<ref/(ref/i32 during q) during r>, i32), x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string InnerArray = "    func inner(p: Array<Option<ref/(ref/i32 during q) during r>>, x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string InnerNested = "    func inner(p: Option<Option<ref/(ref/i32 during q) during r>>, x: ref/i32 during q) -> ref/i32 during r => x\n";

    private const string InnerTrailing = "    func inner(p: ref/i32 during q, o: Option<ref/(ref/i32 during q) during r>) -> ref/i32 during r\n        return p\n";

    private const string Put3 = "func put3(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: (Option<ref/(ref/i32 during b) during a>, i32))\n    slot@follow = v\n";

    private const string PutRef = "func putr(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: ref/(Option<ref/(ref/i32 during b) during a>, i32))\n    slot@follow = v\n";

    private const string Put4 = "func put4(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: [1 of Option<ref/(ref/i32 during b) during a>])\n    slot@follow = v\n";

    private const string Put5 = "func put5(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: Array<ref/(ref/i32 during b) during a>)\n    slot@follow = v\n";

    private const string Put6 = "func put6(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: ((Option<ref/(ref/i32 during b) during a>, i32), i32))\n    slot@follow = v\n";

    private const string PutBox = "func putBox(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: Box<Option<ref/(ref/i32 during b) during a>>)\n    slot@follow = v\n";

    // A body whose `short` ends before `keep` is read, which put3 may store into only through a relation b outlives a.
    private const string KeepShort = "func outer() -> i32\n    let long = 1\n    var keep = long@ref\n    if true\n        let short = 2\n        put3(keep@uniq, short@ref, (Option.None, 1))\n";

    private const string TwoCopies = "func use(p: ref/i32) -> i32\n    let a = p\n    let b = p\n";

    private const string CaseStore = "func g(x: Option<ref/i32 during q>, s: uniq/(Option<ref/i32 during q>)) -> ()\n    s@follow = x@move\n";

    private const string ClosureStore = "func use(p: uniq/(Option<ref/i32 during q>)) -> i32\n    let f = func [] (o: uniq/(Option<ref/i32 during q>)) -> ()\n        let short = 2\n";

    private const string JoinHead = "func k(q: ref/i32, r: ref/i32, c: bool) -> ref/i32 during r\n";

    private const string MatchNone = "match c\n        true => Option.None\n        false => Option.None\n";

    private const string WithPremise = "    origin q outlives r\n";

    private const string PayloadHead = "func k(q: ref/i32, r: ref/i32, v: ref/(ref/i32 during q) during r) -> ref/i32 during r\n";

    private const string ClauseCall = "struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n\n" +
        "func g(x: Option<T during q>, y: ref/i32 during q) -> i32\n    return 0\nfunc k(p: ref/i32) -> i32\n";

    private const string FxArray = "func fx(x: Array<ref/i32 during a>) -> () => ()\n";

    private const string LitHead = "func k(c: bool, n: ref/i32, m: ref/i32) -> ()\n";

    private const string Tp = "func tp<T>(value: (T, T)) -> () => ()\n";

    private const string Tp2 = "func tp2<T>(a: T, b: T) -> () => ()\n";

    private const string Tp2r = "func tp2r<T>(a: T, b: T) -> T => $abort(\"no\")\n";

    private const string Use = "func use(x: ref/i32) -> () => ()\n";

    private const string WeakPayloadHead = "func k(q: ref/i32, r: ref/i32, v: ref/(ref/i32 during q) during q) -> ref/i32 during r\n";

    // Nested generic calls (d3 §1): a generic call nested in an argument takes its Type from the outer call, which proves the instantiated
    // well-formedness for its own solution, at the outer argument. h's Origins are its own (fresh at the call), so k3, d01, d04, i01, i02,
    // q10b, q14 and j01 are valid; put2's `a` is fixed by `p` and `b` by the Borrow of `short`, so each `_n` twin, k4 and j01n (whose nested
    // signature names k's fixed Origins) err once at the argument. In ea1 the annotation contributes the expected result that solves `T`,
    // so `Option.None`, at the slot `T` itself, is that solution's contributor's, which the annotation proves at its written Type
    // (DECISIONS R4-M164 U1d, BU-99: the premise visits stop at a slot; G412: one obligation per Type occurrence, as for u1, expl and boxe).
    // q10b's and q14's twins are q10 and q15 (the aggregate theory).
    [Theory]
    [InlineData("k3", MkNone + OwnH + LocalUse + "    let x = h(a, b, mkNone())\n    return 0\n", "")]
    [InlineData("k4", MkNone + ImpliedStore + ShortBody + "    put2(p, sr, mkNone())\n    return 0\n", "UnsatisfiedOriginRelation_Kd mkNone()")]
    [InlineData("d01", IdFunc + OwnH + LocalUse + "    let x = h(a, b, id(Option.None))\n    return 0\n", "")]
    [InlineData("d01_n", ImpliedStore + IdFunc + ShortBody + "    put2(p, sr, id(Option.None))\n    return 0\n", "UnsatisfiedOriginRelation_Kd id(Option.None)")]
    [InlineData("d04", WrapFunc + OwnH + LocalUse + "    let x = h(a, b, wrap(Option.None))\n    return 0\n", "")]
    [InlineData("d04_n", ImpliedStore + WrapFunc + ShortBody + "    put2(p, sr, wrap(Option.None))\n    return 0\n", "UnsatisfiedOriginRelation_Kd wrap(Option.None)")]
    [InlineData("i01", LayerBox + "func h3(q: ref/i32, r: ref/i32, x: Box<Option<ref/(ref/i32 during q) during r>>) -> ref/i32 during r\n    return q\n" + LocalUse + "    let x = h3(a, b, Box.init(item: Option.None))\n    return 0\n", "")]
    [InlineData("i01_n", LayerBox + PutBox + ShortBody + "    putBox(p, sr, Box.init(item: Option.None))\n    return 0\n", "UnsatisfiedOriginRelation_Kd Box.init(item: Option.None)")]
    [InlineData("i02", PassStruct + OwnH + LocalUse + "    let s = S.init()\n    let x = h(a, b, s.pass(Option.None))\n    return 0\n", "")]
    [InlineData("i02_n", PassStruct + ImpliedStore + ShortBody + "    let s = S.init()\n    put2(p, sr, s.pass(Option.None))\n    return 0\n", "UnsatisfiedOriginRelation_Kd s.pass(Option.None)")]
    [InlineData("q10b", "func h(q: ref/i32, r: ref/i32, x: (Option<ref/(ref/i32 during q) during r>, i32)) -> ref/i32 during r\n    return q\n" + PairFunc + LocalUse + "    let x = h(a, b, pair(Option.None))\n    return 0\n", "")]
    [InlineData("q14", IdFunc + OwnH + LocalUse + "    let x = h(a, b, id(id(Option.None)))\n    return 0\n", "")]
    [InlineData("j01", EmptyStruct + "func h4(q: ref/i32, r: ref/i32, x: E<Option<ref/(ref/i32 during q) during r>>) -> ref/i32 during r\n    return q\n" + LocalUse + "    let x = h4(a, b, E.init())\n    return 0\n", "")]
    [InlineData("j01n", EmptyStruct + NestedHead + InnerE + "    return inner(E.init(), q)\n", "UnprovenOriginRelation_Kd E.init()")]
    [InlineData("j01n_ok", EmptyStruct + NestedHead + WithPremise + InnerE + "    return inner(E.init(), q)\n", "")]
    [InlineData("ea1", IdFunc + "func k(a: ref/i32, b: ref/i32) -> i32\n    let y: Option<ref/(ref/i32 during a) during b> = id(Option.None)\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during a) during b")]
    [InlineData("ea2", IdFunc + "func k(a: ref/i32, b: ref/i32) -> i32\n    origin a outlives b\n    let y: Option<ref/(ref/i32 during a) during b> = id(Option.None)\n    return 0\n", "")]
    public void EachCallProvesItsInputsThroughANestedGenericCall(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // Contextual parts in aggregates (d3 §2; dev defect (i): dev never judges a named call's aggregate argument, so it accepts b01, b02 and
    // d09): a part of a Tuple, array or empty literal argument, nested or named, takes its Type from the call, which judges the whole
    // argument's instantiated well-formedness at that argument. d09's call adds `short`'s Loan to `keep`, read after `short` ends, so its
    // record is the Loan conflict at `short`. Each twin passes a value that outlives `q`, states the relation or reads before the end; the
    // same shape without a contextual part (t03) stays valid inside a Closure, as s04 does (ClosureEnvironmentOriginTest). cs2 is b11 and
    // q12 is vc2 (not repeated). b01_ref is b01 borrowed by the cross-semantics borrow (SPEC 10.2; U2's review B1).
    [Theory]
    [InlineData("b01", Put3 + ShortBody + "    put3(p, sr, (Option.None, 1))\n    return 0\n", "UnsatisfiedOriginRelation_Kd (Option.None, 1)")]
    [InlineData("b01_ok", Put3 + LongBody + "    put3(p, v, (Option.None, 1))\n    return 0\n", "")]
    [InlineData("b01_ref", PutRef + ShortBody + "    putr(p, sr, (Option.None, 1))\n    return 0\n", "UnsatisfiedOriginRelation_Kd (Option.None, 1)")]
    [InlineData("b01_ref_ok", PutRef + LongBody + "    putr(p, v, (Option.None, 1))\n    return 0\n", "")]
    [InlineData("b02", Put4 + ShortBody + "    put4(p, sr, [Option.None])\n    return 0\n", "UnsatisfiedOriginRelation_Kd [Option.None]")]
    [InlineData("b02_ok", Put4 + LongBody + "    put4(p, v, [Option.None])\n    return 0\n", "")]
    [InlineData("b03", Put5 + ShortBody + "    put5(p, sr, [])\n    return 0\n", "UnsatisfiedOriginRelation_Kd []")]
    [InlineData("b03_ok", Put5 + LongBody + "    put5(p, v, [])\n    return 0\n", "")]
    [InlineData("b11", NestedHead + InnerPair + "    return inner((Option.None, 1), q)\n", "UnprovenOriginRelation_Kd (Option.None, 1)")]
    [InlineData("b11_ok", NestedHead + WithPremise + InnerPair + "    return inner((Option.None, 1), q)\n", "")]
    [InlineData("d09", Put3 + KeepShort + "    return keep@follow\n", "ComparisonLoanConflict_Kd let short = 2")]
    [InlineData("d09_ok", Put3 + KeepShort + "        let seen = keep@follow\n    return 0\n", "")]
    [InlineData("q06", Put6 + ShortBody + "    put6(p, sr, ((Option.None, 1), 2))\n    return 0\n", "UnsatisfiedOriginRelation_Kd ((Option.None, 1), 2)")]
    [InlineData("q06_ok", Put6 + LongBody + "    put6(p, v, ((Option.None, 1), 2))\n    return 0\n", "")]
    [InlineData("t03", "func same11<T>(x: [2 of (ref/T during c, i32)]) => ()\n" + TwoCopies + "    let f = func [a, b] () -> ()\n        same11([(a@ref, 1), (b@ref, 1)])\n    f()\n    return 0\n", "")]
    [InlineData("q05", ImpliedStore + ShortBody + "    put2(slot: p, v: sr, w: Option.None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd Option.None")]
    [InlineData("q05_ok", ImpliedStore + LongBody + "    put2(slot: p, v: v, w: Option.None)\n    return 0\n", "")]
    [InlineData("q10", Put3 + PairFunc + ShortBody + "    put3(p, sr, pair(Option.None))\n    return 0\n", "UnsatisfiedOriginRelation_Kd pair(Option.None)")]
    [InlineData("q15", ImpliedStore + IdFunc + ShortBody + "    put2(p, sr, id(id(Option.None)))\n    return 0\n", "UnsatisfiedOriginRelation_Kd id(id(Option.None))")]
    public void AContextualPartOfAnAggregateArgumentIsJudged(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // Inside Closures (d3 §3): r03 to r06 (`.Some(a@ref)`, `swap3(.Some(a@uniq), b@uniq)`, `(a@ref, .None)`, `[.Some(a@ref), .None]`) are
    // valid and stay ClosureEnvironmentOriginTest's rows (not repeated). Their twins store a Closure local's Borrow toward the enclosing `q`
    // through the same shapes: a Refuted relation. A Case whose expected Type the parameter fixes (r03_n, r04_n, r06_n) is judged by its own
    // fit, at the payload; only a position the call opens records at the argument (r05_n's `.None`; D-1's scope, decided 2026-10-29),
    // once for each of r05_n's two Borrows of short, each its own Origin (SPEC 15.6.5, 23.1.2; PLAN G922 tms, Q13 class 4).
    // Each payload record is A5's one (R7-O1 H; the MIR's twin at the same span, H0b §5.4, R4-M108, went with Binding's record). Each
    // also has A5's Loan conflict at `short`'s declaration: `*s` may retain `short`'s Loan through the aggregate argument, which is neither
    // the borrow nor a Copy, so the record is shown by SPEC 15.6.5 rule W's letter (family F-b, class 4; R4's verdict, R6-check H5; r03_n,
    // r04_n and r06_n since R7-O1 H built their payloads, F-H1-1's aggregate class).
    [Theory]
    [InlineData("r03_n", CaseStore + ClosureStore + "        g(.Some(short@ref), o)\n    f(p)\n    return 0\n", "ComparisonLoanConflict_Kd let short = 2; UnsatisfiedOriginRelation_Kd short@ref", null)]
    [InlineData("r04_n", "func g4(x: Option<uniq/i32 during q>, s: uniq/(Option<uniq/i32 during q>)) -> ()\n    s@follow = x@move\nfunc use(p: uniq/(Option<uniq/i32 during q>)) -> i32\n    let f = func [] (o: uniq/(Option<uniq/i32 during q>)) -> ()\n        var short = 2\n        g4(.Some(short@uniq), o)\n    f(p)\n    return 0\n", "ComparisonLoanConflict_Kd var short = 2; UnsatisfiedOriginRelation_Kd short@uniq", null)]
    [InlineData("r05_n", "func put7(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: (ref/i32 during b, Option<ref/(ref/i32 during b) during a>))\n    slot@follow = v\nfunc use(p: uniq/(ref/i32 during q)) -> i32\n    let f = func [] (s: uniq/(ref/i32 during q)) -> ()\n        let short = 2\n        put7(s, short@ref, (short@ref, .None))\n    f(p)\n    return 0\n", "ComparisonLoanConflict_Kd let short = 2; UnsatisfiedOriginRelation_Kd (short@ref, .None); UnsatisfiedOriginRelation_Kd (short@ref, .None)", null)]
    [InlineData("r06_n", "func put8(x: [2 of Option<ref/i32 during q>], s: uniq/(Option<ref/i32 during q>)) => ()\n" + ClosureStore + "        put8([.Some(short@ref), .None], o)\n    f(p)\n    return 0\n", "ComparisonLoanConflict_Kd let short = 2; UnsatisfiedOriginRelation_Kd short@ref", null)]
    public void AContextualPartInsideAClosureIsJudged(string form, string body, string records, string? payload)
        => AssertRecordsRelating(form, body, records, payload);

    // Joins (d3 §4): the sources of an `if` or `match` argument or initializer form one value, judged once. jt1_ok, mj4 and cv4 (whose `t`
    // gives the relation by its signature's well-formedness) are valid; jt1 errs at the argument and mj4_n at its annotation only. A `match`
    // argument whose sources are contextual Cases waits for its call as an `if` one does (SPEC 10.5.1, 14.9.2; planning decision,
    // 2026-10-30, accepted in G216 (a) round 2): mj1 errs at the argument as jt1 does and mj1_ok is valid (both were dev's located
    // Unsupported_Kd with the call's dependent record).
    [Theory]
    [InlineData("jt1_ok", JoinHead + WithPremise + InnerPair + "    return inner((if c => Option.None else => Option.None, 1), q)\n", "")]
    [InlineData("mj4", JoinHead + WithPremise + "    let t: Option<ref/(ref/i32 during q) during r> = " + MatchNone + NestedInner + "    return inner(t, q)\n", "")]
    [InlineData("mj4_n", JoinHead + "    let t: Option<ref/(ref/i32 during q) during r> = " + MatchNone + NestedInner + "    return inner(t, q)\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("cv4", "func k(q: ref/i32, r: ref/i32, c: bool, t: (Option<ref/(ref/i32 during q) during r>, i32)) -> ref/i32 during r\n" + InnerPair + "    return inner(if c => t else => (Option.None, 1), q)\n", "")]
    [InlineData("mj1_ok", JoinHead + WithPremise + NestedInner + "    return inner((" + MatchNone + "    ), q)\n", "")]
    public void AJoinedArgumentIsJudgedAsOneValue(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // Explicit qualifiers and Cases with payload (d3 §6): `Option.Some(v)` types itself from `v`, whose signature Type gives q outlives r
    // (cv1 to cv3 valid); with `v` during q the argument's fit fails once at the argument, and cv3_n's literal records its element's place
    // fit at `Option.Some(v)` beside it (PLAN G1379; R4-M164 U2 S1 as amended). cs1's contextual inner `Option.None` is judged at
    // the argument; when an annotation settles the construction (cs1_ty), the annotation proves its contextual payload at its written Type,
    // as in ea1 (R4-M164 U1d; the payload's record waits for R7). cr5's Case takes a Type its parameter fixes, so the relation is the Case's own fit, recorded at the payload as cr6's
    // assignment and dev do; D-1 covers only relations the call judges at a position it opens (decided 2026-10-29). cp1 is cs1 (not repeated).
    // cr5's and cr6's payload record is A5's one (R7-O1 H; the MIR's twin at the same span, H0b §5.4, R4-M108, went with Binding's), beside
    // A5's Loan conflict at `let short = 2` that the stored payload derives (F-H1-1's aggregate class, SPEC 15.6.5 rule W).
    [Theory]
    [InlineData("cv1", PayloadHead + NestedInner + "    return inner(Option.Some(v), q)\n", "", null)]
    [InlineData("cv1_n", WeakPayloadHead + NestedInner + "    return inner(Option.Some(v), q)\n", "UnprovenOriginRelation_Kd Option.Some(v)", null)]
    [InlineData("cv2", PayloadHead + InnerPair + "    return inner((Option.Some(v), 1), q)\n", "", null)]
    [InlineData("cv2_n", WeakPayloadHead + InnerPair + "    return inner((Option.Some(v), 1), q)\n", "UnprovenOriginRelation_Kd (Option.Some(v), 1)", null)]
    [InlineData("cv3", PayloadHead + InnerArray + "    return inner([Option.Some(v), Option.None], q)\n", "", null)]
    [InlineData("cv3_n", WeakPayloadHead + InnerArray + "    return inner([Option.Some(v), Option.None], q)\n", "UnprovenOriginRelation_Kd Option.Some(v); UnprovenOriginRelation_Kd [Option.Some(v), Option.None]", null)]
    [InlineData("cs1", NestedHead + InnerNested + "    return inner(Option.Some(Option.None), q)\n", "UnprovenOriginRelation_Kd Option.Some(Option.None)", null)]
    [InlineData("cs1_ok", NestedHead + WithPremise + InnerNested + "    return inner(Option.Some(Option.None), q)\n", "", null)]
    [InlineData("cs1_ty", NestedHead + "    let t: Option<Option<ref/(ref/i32 during q) during r>> = Option.Some(Option.None)\n" + InnerNested + "    return inner(t, q)\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r", null)]
    [InlineData("cr5", CaseStore + "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    let short = 2\n    g(.Some(short@ref), p)\n    return 0\n", "ComparisonLoanConflict_Kd let short = 2; UnsatisfiedOriginRelation_Kd short@ref", null)]
    [InlineData("cr5_ok", CaseStore + "func bad(p: uniq/(Option<ref/i32 during q>), v: ref/i32 during q) -> i32\n    g(.Some(v), p)\n    return 0\n", "", null)]
    [InlineData("cr6", "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    let short = 2\n    p@follow = .Some(short@ref)\n    return 0\n", "ComparisonLoanConflict_Kd let short = 2; UnsatisfiedOriginRelation_Kd short@ref", null)]
    [InlineData("cr6_ok", "func good(p: uniq/(Option<ref/i32 during q>), v: ref/i32 during q) -> i32\n    p@follow = .Some(v)\n    return 0\n", "", null)]
    public void AnArgumentsCaseIsJudgedAtTheArgument(string form, string body, string records, string? payload)
        => AssertRecordsRelating(form, body, records, payload);

    // Contextual parts of value calls (d3 §7; the owner's (A)): a value call proves its callee's nested input well-formedness for the
    // instantiated Types at the argument, as a named call does; each twin states the relation. k6 is vc1 (not repeated).
    [Theory]
    [InlineData("vc1", "func k(q: ref/i32, r: ref/i32, g: (Option<ref/(ref/i32 during q) during r>) -> i32) -> i32\n    return g(Option.None)\n", "UnprovenOriginRelation_Kd Option.None")]
    [InlineData("vc1_ok", "func k(q: ref/i32, r: ref/i32, g: (Option<ref/(ref/i32 during q) during r>) -> i32) -> i32\n" + WithPremise + "    return g(Option.None)\n", "")]
    [InlineData("vc2", "func k(q: ref/i32, r: ref/i32, g: ((Option<ref/(ref/i32 during q) during r>, i32)) -> i32) -> i32\n    return g((Option.None, 1))\n", "UnprovenOriginRelation_Kd (Option.None, 1)")]
    [InlineData("vc2_ok", "func k(q: ref/i32, r: ref/i32, g: ((Option<ref/(ref/i32 during q) during r>, i32)) -> i32) -> i32\n" + WithPremise + "    return g((Option.None, 1))\n", "")]
    public void AValueCallProvesItsCalleesNestedInputs(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // One-record pins (d3 §8): a contextual `.None` after another argument is one record at it, never a second one at the call or at `q`;
    // n7h2, p1b and n7g2's Loan conflict are ALocatedRecordThatDoesNotFailBindingIsReported's rows.
    [Theory]
    [InlineData("nn1t", NestedHead + WithPremise + InnerTrailing + "    return inner(q, Option.None)\n", "")]
    [InlineData("nn1t_n", NestedHead + InnerTrailing + "    return inner(q, Option.None)\n", "UnprovenOriginRelation_Kd Option.None")]
    public void AOneRecordFormKeepsOneRecord(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // Probes 2 and 3 (d3 §4.9): j02 wraps put2's position in E's Type argument (as j01n does k's) and errs at the argument (dev accepts it);
    // a Case construction's payload Type that another payload instantiates must be well-formed (cx2 errs at `.None`, dev accepts it), while
    // cx1's slot `s` takes the meet of its upper bounds, the third payload's well-formedness among them (SPEC 15.3.6), so cx1 is valid, as
    // are cx5 (whose clause `a outlives s` holds by that meet), its call analogue cxc and cxc's concrete twin cxc2 (probe 4);
    // t7c_ok's clause follows from k's premise; fn0's Origins without evidence are local regions; dl1's contextual payload supplies two
    // failing positions, each at the argument with the payload related (D-1). j01f is j01 (not repeated); t7c has its own theory below.
    // cx2's and c3n's family with a written qualifier (c3q, cx2q) or an expected Type (c3a, cx2e, cx2c) errs at `.None` as the named
    // call c3m does: a payload's evidence binds T, so `.None` is a Signature position (U4's review B1). cx2q/cx2e/cx2c's T holds the
    // written Type's omitted Origin, a body region that never outlives `static`, so the record is UnsatisfiedOriginRelation_Kd as
    // DIAGNOSTICS requires: the MIR's, which decides since the flip (DECISIONS R5-M185; R6-check H5), where the old analysis's shared
    // judge gave Unproven (PLAN G392). wf (a Function payload's written header) and wt (an aggregate payload's typed child) err at
    // `.None` as the named calls do: the layer `ref/T during static` around the slot is the construction's, judged with T's stored
    // Origins (DECISIONS BU-99, R1; a soundness move from their former acceptance, the Case's own derivation removed, DECISIONS
    // R7-M132 j). O-757 C1 (o757 ruling 9.1, group A, counted by code; SPEC 15.3.2, 15.3.3): the payload `Option<ref/T during static>`
    // publishes `T outlives static` as the enum's formation, so cx2, cx2q, cx2e, cx2c, c3a, c3m, wf and wt also record it where the
    // enum's Type is formed (the written Type, the construction or mkw's call), beside `.None`'s record.
    [Theory]
    [InlineData("j02", EmptyStruct + "func put8(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: E<Option<ref/(ref/i32 during b) during a>>)\n    slot@follow = v\n" + ShortBody + "    put8(p, sr, E.init())\n    return 0\n", "UnsatisfiedOriginRelation_Kd E.init()", null)]
    [InlineData("j02_ok", EmptyStruct + "func put8(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: E<Option<ref/(ref/i32 during b) during a>>)\n    slot@follow = v\n" + LongBody + "    put8(p, v, E.init())\n    return 0\n", "", null)]
    [InlineData("t7c_ok", ClauseCall + "    origin p outlives static\n    return g(.None, p)\n", "", null)]
    [InlineData("cx1", "enum W<T> {s}\n    Make(T, ref/i32 during s, Option<ref/T during s>)\n    Empty\nfunc bad(p: ref/i32) -> i32\n    let short = 2\n    let w = W.Make(short@ref, p, .None)\n    return 0\n", "", null)]
    [InlineData("cx1_ok", "enum W<T> {s}\n    Make(T, ref/i32 during s, Option<ref/T during s>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    let short = 2\n    let sr = short@ref\n    let w = W.Make(p, sr, .None)\n    return 0\n", "", null)]
    [InlineData("cx5", "enum W3 {a, s}\n    origin a outlives s\n    Make(ref/i32 during a, ref/i32 during s, Option<ref/(ref/i32 during a) during s>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    let short = 2\n    let w = W3.Make(short@ref, p, .None)\n    return 0\n", "", null)]
    [InlineData("cxc", "func mk<T>(t: T, x: ref/i32 during s, w: Option<ref/T during s>) -> i32\n    return 0\nfunc ok(p: ref/i32) -> i32\n    let short = 2\n    return mk(short@ref, p, .None)\n", "", null)]
    [InlineData("cxc2", "func mk(t: ref/i32 during a, x: ref/i32 during s, w: Option<ref/(ref/i32 during a) during s>) -> i32\n    return 0\nfunc ok(p: ref/i32) -> i32\n    let short = 2\n    return mk(short@ref, p, .None)\n", "", null)]
    [InlineData("cx2", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad() -> i32\n    let short = 2\n    let w = W.Make(short@ref, .None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd .None; UnsatisfiedOriginRelation_Kd W.Make(short@ref, .None)", null)]
    [InlineData("cx2_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    origin p outlives static\n    let w = W.Make(p, .None)\n    return 0\n", "", null)]
    [InlineData("c3q", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad(q: ref/i32) -> i32\n    let w = W<ref/i32 during q>.Make(q, .None)\n    return 0\n", "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd W<ref/i32 during q>", null)]
    [InlineData("c3q_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w = W<ref/i32 during q>.Make(q, .None)\n    return 0\n", "", null)]
    [InlineData("c3a", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad(q: ref/i32) -> i32\n    let w: W<ref/i32 during q> = W.Make(q, .None)\n    return 0\n", "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd W<ref/i32 during q>", null)]
    [InlineData("c3a_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w: W<ref/i32 during q> = W.Make(q, .None)\n    return 0\n", "", null)]
    [InlineData("c3m", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc mkw<T>(t: T, w: Option<ref/T during static>) -> W<T>\n    return W.Make(t@move, w@move)\nfunc bad(q: ref/i32) -> i32\n    let w: W<ref/i32 during q> = mkw(q, .None)\n    return 0\n", "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd W<ref/i32 during q>; UnprovenOriginRelation_Kd mkw(q, .None)", null)]
    [InlineData("cx2q", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad() -> i32\n    let short = 2\n    let w = W<ref/i32>.Make(short@ref, .None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd .None; UnsatisfiedOriginRelation_Kd W<ref/i32>", null)]
    [InlineData("cx2q_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    origin p outlives static\n    let w = W<ref/i32>.Make(p, .None)\n    return 0\n", "", null)]
    [InlineData("cx2e", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad() -> i32\n    let short = 2\n    let w: W<ref/i32> = W.Make(short@ref, .None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd .None; UnsatisfiedOriginRelation_Kd W<ref/i32>", null)]
    [InlineData("cx2e_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    origin p outlives static\n    let w: W<ref/i32> = W.Make(p, .None)\n    return 0\n", "", null)]
    [InlineData("cx2c", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc bad() -> i32\n    let short = 2\n    let w: W<ref/i32> = .Make(short@ref, .None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd .None; UnsatisfiedOriginRelation_Kd W<ref/i32>", null)]
    [InlineData("cx2c_ok", "enum W<T>\n    Make(T, Option<ref/T during static>)\n    Empty\nfunc ok(p: ref/i32) -> i32\n    origin p outlives static\n    let w: W<ref/i32> = .Make(p, .None)\n    return 0\n", "", null)]
    [InlineData("wf", "enum WF<T>\n    Make((T) -> i32, Option<ref/T during static>)\n    Empty\nfunc bad(q: ref/i32) -> i32\n    let w: WF<ref/i32 during q> = WF.Make(func [] (x: ref/i32 during q) -> i32 => 0, .None)\n    return 0\n", "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd WF<ref/i32 during q>", null)]
    [InlineData("wt", "enum WT<T>\n    Make((T, i32), Option<ref/T during static>)\n    Empty\nfunc bad(q: ref/i32) -> i32\n    let w: WT<ref/i32 during q> = WT.Make((q, 1), .None)\n    return 0\n", "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd WT<ref/i32 during q>", null)]
    [InlineData("fn0", "func f(w: Option<ref/(ref/i32 during c) during d>) -> i32\n    return 0\nfunc g() -> i32\n    return f(.None)\n", "", null)]
    [InlineData("dl1_ok", ImpliedStore + "func good(p: uniq/(ref/i32 during q), v: ref/i32 during q, ys: ref/(ref/i32 during q) during q) -> i32\n    put2(p, v, .Some(ys))\n    return 0\n", "", null)]
    public void EachCallAndConstructionProvesItsInstantiatedTypes(string form, string body, string records, string? payload)
        => AssertRecordsRelating(form, body, records, payload);

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other unit is the plan's unit that makes the row pass: the row is Explicit
    // until that unit lands and removes the marker. `dotnet xUnitTest.dll -class <class> -explicit only` runs those.
    [Theory]
    // SPEC 15.6.1, 15.6.4 (PLAN G388, closed): a Signature position inside a Result-position aggregate (rb) and a layer around the slot the expected
    // result solves (mk2t) are judged; each with its valid twin. SPEC 10.2.2 item 2 (PLAN G924, K's revision; F's ruling 74): at an expected
    // `ref/U` a declared result `T` is a returned value, matched against U, so mk2's `T` is `i32` and its result a temporary whose borrow
    // is not `during q` (mk2, mk2_bare: invalid, where the earlier text bound `T = ref/i32 during q`); a declared `ref/T` result is matched
    // against `ref/U` (mk2_ref, valid). Inside a Tuple the expected result still binds `T` to the reference Type (mk2t, mk2t_ok).
    [InlineData("guard", "rb", RbCall + "func k(q: ref/i32) -> i32\n    let short = 2\n    let t: (Option<i32>, ref/i32 during q) = mk((Option.None, Option.None), short@ref)\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let t: (Option<i32>, ref/i32 during q) = mk((Option.None, Option.None), short@ref)")]
    [InlineData("guard", "rb_ok", RbCall + "func k(q: ref/i32, v: ref/i32 during q) -> i32\n    let t: (Option<i32>, ref/i32 during q) = mk((Option.None, Option.None), v)\n    return 0\n", "")]
    [InlineData("guard", "mk2", Mk2Call + "func k(q: ref/i32) -> i32\n    let y: ref/i32 during q = mk2(.None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let y: ref/i32 during q = mk2(.None)")]
    [InlineData("guard", "mk2_bare", Mk2Call + "func k(q: ref/i32) -> i32\n    origin q outlives static\n    let y: ref/i32 during q = mk2(.None)\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let y: ref/i32 during q = mk2(.None)")]
    [InlineData("guard", "mk2_ref", Mk2RefCall + "func k(q: ref/i32) -> i32\n    let y: ref/i32 during q = mk2r(.None)\n    return 0\n", "")]
    [InlineData("guard", "mk2t", Mk2TupleCall + "func k(q: ref/i32) -> i32\n    let y: (ref/i32 during q, i32) = mk2t(.None)\n    return 0\n", "UnprovenOriginRelation_Kd: let y: (ref/i32 during q, i32) = mk2t(.None)")]
    [InlineData("guard", "mk2t_ok", Mk2TupleCall + "func k(q: ref/i32) -> i32\n    origin q outlives static\n    let y: (ref/i32 during q, i32) = mk2t(.None)\n    return 0\n", "")]

    // SPEC 10.2.2 item 2, 10.2, 14.9.2 step 3 (PLAN G924, the owner's O-407 (a)): at an expected `ref/U` whose U is itself a borrow Type
    // there is no owner temporary, so a returned value is matched against `ref/U` by structure (mkAny's U' the whole `ref/U`), at a
    // closure-bound slot (q1_run), a join (q1_join), inside a Tuple (q1_jelem), a fixed parameter (q1_arg) and a declared binding
    // (q1_let); at an owner U it is matched against U (q1_own: the statement temporary does not outlive `a`; q1_ownarg: an argument
    // temporary through the call).
    [InlineData("guard", "q1_run", MkAnyCall + RunCall + "func k(a: ref/i32) -> i32\n    return run(func [] (p: ref/(ref/i32 during a)) -> i32 => 0, mkAny())\n", "")]
    [InlineData("guard", "q1_join", MkAnyCall + RunCall + "func k(a: ref/i32, c: bool) -> i32\n    return run(func [] (p: ref/(ref/i32 during a)) -> i32 => 0, if c => mkAny() else => mkAny())\n", "")]
    [InlineData("guard", "q1_jelem", MkAnyCall + RunCall + "func k(a: ref/i32, c: bool) -> i32\n    return run(func [] (p: (ref/(ref/i32 during a), i32)) -> i32 => 0, (if c => mkAny() else => mkAny(), 1))\n", "")]
    [InlineData("guard", "q1_arg", MkAnyCall + "func look(x: ref/(ref/i32 during a)) -> i32 => 0\nfunc k(a: ref/i32) -> i32\n    return look(mkAny())\n", "")]
    [InlineData("guard", "q1_let", MkAnyCall + "func k(a: ref/i32) -> i32\n    let y: ref/(ref/i32 during a) during a = mkAny()\n    return 0\n", "")]
    [InlineData("guard", "q1_own", MkAnyCall + "func k(a: ref/i32) -> i32\n    let y: ref/i32 during a = mkAny()\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let y: ref/i32 during a = mkAny()")]
    [InlineData("guard", "q1_ownarg", MkAnyCall + "func look(x: ref/i32) -> i32 => 0\nfunc k() -> i32\n    return look(mkAny())\n", "")]

    // SPEC 10.2.2 item 2, 15.6.5 (PLAN G924, the review's N6): at a borrow U the structural match keeps the declared Origins, with no
    // temporary to fail at the `let`; a result that needs another Origin then fails at the return (q1_bor_i), its twin passes (q1_bor).
    [InlineData("guard", "q1_bor", MkAnyCall + "func k(a: ref/i32, b: ref/i32) -> ref/(ref/i32 during a) during a\n    let y: ref/(ref/i32 during a) during a = mkAny()\n    return y\n", "")]
    [InlineData("guard", "q1_bor_i", MkAnyCall + "func k(a: ref/i32, b: ref/i32) -> ref/(ref/i32 during b) during b\n    let y: ref/(ref/i32 during a) during a = mkAny()\n    return y\n", "UnprovenOriginRelation_Kd: return y")]

    // SPEC 10.2.2 item 2, 8.3.4 (PLAN G924, the owner's O-416 (b); K's revision 12): a pair `s/X` has a borrow value's outer Semantics
    // exactly when its binder's admitted set lies within `borrow`: then there is no owner temporary and the returned value is matched
    // against `ref/U` by structure (o_ref, o_refuniq), as at their concrete spellings (o_ref_c, o_refuniq_c); a set admitting `owner`
    // (o_ownref, o_none) or another Semantics outside `borrow` (o_refraw, o_refobj) is matched against U, whose statement temporary does
    // not outlive `a`, as at the owner and raw spellings (o_owner_c, o_raw_c).
    [InlineData("guard", "o_ref", MkAnyCall + PairK + "    s is ref\n" + PairLet, "")]
    [InlineData("guard", "o_ref_c", MkAnyCall + "func k<X>(a: ref/X) -> i32\n    let y: ref/(ref/X during a) during a = mkAny()\n    return 0\n", "")]
    [InlineData("guard", "o_refuniq", MkAnyCall + PairK + "    s is ref or uniq\n" + PairLet, "")]
    [InlineData("guard", "o_refuniq_c", MkAnyCall + "func k<X>(a: uniq/X) -> i32\n    let y: ref/(uniq/X during a) during a = mkAny()\n    return 0\n", "")]
    [InlineData("guard", "o_ownref", MkAnyCall + PairK + "    s is owner or ref\n" + PairLet, "UnsatisfiedOriginRelation_Kd: let y: ref/(s/X) during a = mkAny()")]
    [InlineData("guard", "o_none", MkAnyCall + PairK + PairLet, "UnsatisfiedOriginRelation_Kd: let y: ref/(s/X) during a = mkAny()")]
    [InlineData("guard", "o_refraw", MkAnyCall + PairK + "    s is ref or raw\n" + PairLet, "UnsatisfiedOriginRelation_Kd: let y: ref/(s/X) during a = mkAny()")]
    [InlineData("guard", "o_refobj", MkAnyCall + PairK + "    s is ref or obj\n" + PairLet, "UnsatisfiedOriginRelation_Kd: let y: ref/(s/X) during a = mkAny()")]
    [InlineData("guard", "o_owner_c", MkAnyCall + "func k<X>(a: ref/X) -> i32\n    let y: ref/X during a = mkAny()\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let y: ref/X during a = mkAny()")]
    [InlineData("guard", "o_raw_c", MkAnyCall + "func k<X>(a: ref/(raw/X)) -> i32\n    let y: ref/(raw/X) during a = mkAny()\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let y: ref/(raw/X) during a = mkAny()")]

    // SPEC 10.5.1, 14.9.2, 15.6.1 (PLAN G390, closed): the selected call judges a nested join's positions (nn in a Tuple, nd alone).
    [InlineData("guard", "nn", NnHead + NnInner + "    return inner(if c => (if d => .None else => .None, 1) else => (if d => .None else => .None, 2), q)\n", "UnprovenOriginRelation_Kd: return inner(if c => (if d => .None else => .None, 1) else => (if d => .None else => .None, 2), q)")]
    [InlineData("guard", "nn_ok", NnHead + "    origin q outlives r\n" + NnInner + "    return inner(if c => (if d => .None else => .None, 1) else => (if d => .None else => .None, 2), q)\n", "")]
    [InlineData("guard", "nd", NnHead + NdInner + "    return inner(if c => (if d => .None else => .None) else => (if d => .None else => .None), q)\n", "UnprovenOriginRelation_Kd: return inner(if c => (if d => .None else => .None) else => (if d => .None else => .None), q)")]
    [InlineData("guard", "nd_ok", NnHead + "    origin q outlives r\n" + NdInner + "    return inner(if c => (if d => .None else => .None) else => (if d => .None else => .None), q)\n", "")]

    // SPEC 15.6.1, 10.8.1 (DECISIONS R7-M132 j): wf and wt above have their valid twins here, and their named calls (wfm, wtm)
    // judge the same layer. wfm's call also forms WF<ref/i32 during q> as mkf's result, whose payload's condition is WF's published
    // formation (O-757 (A); o757 ruling 9.1: a use record, counted): its UnprovenConstraint_Kd at the call.
    [InlineData("guard", "wf_ok", WfEnum + "func ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w: WF<ref/i32 during q> = WF.Make(func [] (x: ref/i32 during q) -> i32 => 0, .None)\n    return 0\n", "")]
    [InlineData("guard", "wt_ok", WtEnum + "func ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w: WT<ref/i32 during q> = WT.Make((q, 1), .None)\n    return 0\n", "")]
    [InlineData("guard", "wfm", WfEnum + "func bad(q: ref/i32) -> i32\n    let w: WF<ref/i32 during q> = mkf(func [] (x: ref/i32 during q) -> i32 => 0, .None)\n    return 0\n", "UnprovenOriginRelation_Kd: let w: WF<ref/i32 during q> = mkf(func [] (x: ref/i32 during q) -> i32 => 0, .None) | UnprovenConstraint_Kd: let w: WF<ref/i32 during q> = mkf(func [] (x: ref/i32 during q) -> i32 => 0, .None)")]
    [InlineData("guard", "wfm_ok", WfEnum + "func ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w: WF<ref/i32 during q> = mkf(func [] (x: ref/i32 during q) -> i32 => 0, .None)\n    return 0\n", "")]
    [InlineData("guard", "wtm", WtEnum + "func bad(q: ref/i32) -> i32\n    let w: WT<ref/i32 during q> = mkt((q, 1), .None)\n    return 0\n", "UnprovenOriginRelation_Kd: let w: WT<ref/i32 during q> = mkt((q, 1), .None)")]
    [InlineData("guard", "wtm_ok", WtEnum + "func ok(q: ref/i32) -> i32\n    origin q outlives static\n    let w: WT<ref/i32 during q> = mkt((q, 1), .None)\n    return 0\n", "")]
    public void AResultPositionAndANestedJoinAreJudgedByTheCall(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // An ill-formed explicit Type argument whose slot a contextual argument fills: the written Type occurrence is the slot's
    // contributor and carries the one obligation (PLAN G412), and the argument at the slot `T` itself is that solution's, so the call
    // records nothing there (DECISIONS BU-99, R1; rule W: the argument's former record restated the Type occurrence's). This replaces
    // the planning session's ruling of 2026-11-03 (the call records at the argument), whose reason, the Type's record waiting for H11
    // (PLAN G56), no longer holds since G412.
    [Theory]
    [InlineData("u1", "func use1<T>(x: T) -> i32 => 0\nfunc k(q: ref/i32, r: ref/i32) -> i32\n    return use1<Option<ref/(ref/i32 during q) during r>>(Option.None)\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("expl", "func id<T>(x: T) -> T => x@move\nfunc k(q: ref/i32, r: ref/i32) -> i32\n    let y = id<Option<ref/(ref/i32 during q) during r>>(Option.None)\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("boxe", "struct Box<T>\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc k(q: ref/i32, r: ref/i32) -> i32\n    let y = Box<Option<ref/(ref/i32 during q) during r>>.init(item: Option.None)\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    public void AnExplicitTypeArgumentsContextualArgumentRecordsAtTheArgument(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // SPEC 10.5.1 ¶2, 10.2 row 2, 3.6, 15.6.4, 15.3.6 (PLAN G2551o): a literal beside typed parts at one place is fitted to the Type they
    // fix, and its temporary, an argument temporary through the call, bounds the call's per-call Origin as a lone literal's does (a06,
    // b02 and b08's call result are its controls): `fx([n, 1])` solves `a` to the meet of n and the temporary, not n alone, in an
    // Array, a fixed array, Dictionary values, a selection, beside two literals, in an aggregate beside a typed part, at an explicit Type
    // argument and at a method. A result kept past the statement (a13_i) still meets the temporary's end; a local written `during n`
    // (a17_i) has no per-call Origin.
    [Theory]
    [InlineData("a01", FxArray + LitHead + "    fx([n, 1])\n", "")]
    [InlineData("y05", FxArray + LitHead + "    let r = fx([n, 1])\n", "")]
    [InlineData("b04", "func ffa(x: [2 of ref/i32 during a]) -> () => ()\n" + LitHead + "    ffa([n, 1])\n", "")]
    [InlineData("b05", "func fdi(x: Dictionary<string, ref/i32 during a>) -> () => ()\n" + LitHead + "    fdi([\"a\": n, \"b\": 1])\n", "")]
    [InlineData("b07", FxArray + LitHead + "    fx([n, if c => 1 else => 2])\n", "")]
    [InlineData("d01", FxArray + LitHead + "    fx([n, 1, 2])\n", "")]
    [InlineData("d03", "func fxx(x: Array<Array<ref/i32 during a>>) -> () => ()\nfunc k(m: Array<ref/i32 during q>) -> ()\n    fxx([m@move, [1]])\n", "")]
    [InlineData("a14", "func gr<T>(values: Array<ref/T during a>) -> () => ()\n" + LitHead + "    gr<i32>([n, 1])\n", "")]
    [InlineData("a20", "struct M\n    public init() => ()\n    public func put(self: ref/Self, values: Array<ref/i32 during a>) -> () => ()\n" + LitHead + "    let mm = M.init()\n    mm.put([n, 1])\n", "")]
    [InlineData("a13_i", "func fk(x: Array<ref/i32 during a>) -> ref/i32 during a => $abort(\"no\")\nfunc use(x: ref/i32) -> () => ()\n" + LitHead + "    let r = fk([n, 1])\n    use(r)\n", "ComparisonLoanConflict_Kd 1")]
    [InlineData("a06", "func ft(x: (ref/i32 during a, ref/i32 during a)) -> () => ()\n" + LitHead + "    ft((n, 1))\n", "")]
    [InlineData("b02", "func fd2(x: ref/i32 during a, y: ref/i32 during a) -> () => ()\n" + LitHead + "    fd2(n, 1)\n", "")]
    [InlineData("b08", "func mk() -> i32 => 1\n" + FxArray + LitHead + "    fx([n, mk()])\n", "")]
    [InlineData("a17_i", LitHead + "    let v: Array<ref/i32 during n> = [n, 1]\n", "UnsatisfiedOriginRelation_Kd 1")]
    public void ALiteralBesideTypedPartsBoundsTheCallsOrigin(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // SPEC 10.8 Solving, 10.5.1, 15.3.6, 10.2 row 2, 3.6 (PLAN G2789; the owner's O-1038 (B)): a temporary at a slot's position (a literal,
    // a Literal flow) is an argument checked against the expected Type, so its fit bounds the slot's solution as a binding does, as
    // `idr(1)`'s does: `tp2(n, 1)` at `tp2<T>(a: T, b: T)` solves T's Origin to the meet of n and the temporary, at a Tuple place, nested,
    // beside an Array binding, at a pair `s/U` (t02: a Constraint over s keeps J2's limit, PLAN G944, as for `idr(1)`), as a selection, in a
    // loop and in a nested call's argument (r5, r7). A result read past the statement meets the temporary's end (f09, f35 the selection's,
    // r1, r3, r4, r6), and one returned at `during n` does not outlive n (f12, r8: at the literal and at the call, as `tp2r(n, idr(1))` has
    // them).
    [Theory]
    [InlineData("f01", Tp + LitHead + "    tp((n, 1))\n", "")]
    [InlineData("f03", Tp2 + LitHead + "    tp2(n, 1)\n", "")]
    [InlineData("f05", "func tq<T>(value: ((T, T), i32)) -> () => ()\n" + LitHead + "    tq(((n, 1), 0))\n", "")]
    [InlineData("f07", Tp + LitHead + "    tp((n, if c => 1 else => 2))\n", "")]
    [InlineData("f18", "func fa2<T>(value: (Array<T>, T)) -> () => ()\n" + LitHead + "    fa2(([n], 1))\n", "")]
    [InlineData("t02", "func ps2<s/U>(a: s/U, b: s/U) -> () => ()\n" + LitHead + "    ps2(n, 1)\n", "")]
    [InlineData("f32", Tp2 + LitHead + "    tp2(n, if c => 1 else => 2)\n", "")]
    [InlineData("r5", Tp2r + Use + LitHead + "    use(tp2r(tp2r(n, 1), 2))\n", "")]
    [InlineData("r7", Tp2r + Use + LitHead + "    while c\n        use(tp2r(n, 1))\n", "")]
    [InlineData("f09_i", Tp2r + Use + LitHead + "    let r = tp2r(n, 1)\n    use(r)\n", "ComparisonLoanConflict_Kd 1")]
    [InlineData("f35_i", Tp2r + Use + LitHead + "    let r = tp2r(n, if c => 1 else => 2)\n    use(r)\n", "ComparisonLoanConflict_Kd if c => 1 else => 2")]
    [InlineData("r1_i", Tp2r + Use + LitHead + "    var r = n\n    while c\n        r = tp2r(n, 1)\n    use(r)\n", "ComparisonLoanConflict_Kd 1")]
    [InlineData("r3_i", Tp2r + Use + LitHead + "    var r = n\n    r = tp2r(n, 1)\n    use(r)\n", "ComparisonLoanConflict_Kd 1")]
    [InlineData("r4_i", Tp2r + Use + LitHead + "    let r = tp2r(tp2r(n, 1), n)\n    use(r)\n", "ComparisonLoanConflict_Kd 1")]
    [InlineData("r6_i", Tp2r + Use + LitHead + "    var r = n\n    if c\n        let z = 5\n        r = tp2r(z@ref, 1)\n    use(r)\n", "ComparisonLoanConflict_Kd 1; ComparisonLoanConflict_Kd let z = 5")]
    [InlineData("f12_i", Tp2r + "func k(n: ref/i32) -> ref/i32 during n\n    return tp2r(n, 1)\n", "UnsatisfiedOriginRelation_Kd 1; UnsatisfiedOriginRelation_Kd tp2r(n, 1)")]
    [InlineData("r8_i", Tp2r + "func k(n: ref/i32) -> Option<ref/i32 during n>\n    return .Some(tp2r(n, 1))\n", "ComparisonLoanConflict_Kd 1; UnsatisfiedOriginRelation_Kd 1; UnsatisfiedOriginRelation_Kd tp2r(n, 1)")]
    public void ATemporaryAtASlotBoundsItsSolutionAsABindingDoes(string form, string body, string records)
        => AssertRecords(form, body, records, null);

    // t7c (d3 §6; the planning session's decision, by D-3's reasoning): T's own clause in x's instantiated Type fails (`p outlives static`
    // is Unknown) and is required as an Origin relation record at the argument `.None` (DIAGNOSTICS: source `declared`); SPEC 23.1.2 leaves
    // grouping implementation-defined, so at most one further record is allowed and none beyond. Its twin is t7c_ok above. Since the
    // owner's O-835 (A) (SPEC 15.3.6) the clause makes q `static`, so `.None` fits and the one failure is the argument p's fit to q,
    // which relates the clause (CallFitRow).
    [Theory]
    [InlineData("t7c", ClauseCall + "    return g(.None, p)\n")]
    public void AnArgumentsTypeClauseIsRecordedAtTheArgument(string form, string body)
    {
        var source = body + Main;
        CompilationTestHelper.ParseSuccess(source, "Hello.kimi");
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(static x => $"{x.Code} {(x.Text ?? string.Empty).Split('\n')[0]}").ToArray();
        Assert.True(errors.Contains("UnprovenOriginRelation_Kd p") && errors.Length <= 2, $"{form}: expected UnprovenOriginRelation_Kd p and at most one further record, found [{string.Join("; ", errors)}]");
    }

    // AssertRecords, and for a contextual payload (`payload` not null) D-1's related location: every Error record relates the payload's
    // text.
    private static void AssertRecordsRelating(string form, string body, string records, string? payload)
    {
        AssertRecords(form, body, records, null);
        if (payload is not null)
        {
            var source = body + Main;
            foreach (var record in DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error))
            {
                var related = (record.Related ?? []).Select(x => x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty).ToArray();
                Assert.True(related.Contains(payload), $"{form}: expected the payload {payload} related, found [{string.Join(", ", related)}]");
            }
        }
    }
}
