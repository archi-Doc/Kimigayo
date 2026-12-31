// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.6, 15.4.4, 15.6.4 step 3 (PLAN G2334): a call's region whose every recorded bound is complete is read from the call's end as its
// candidate, the meet of those bounds. Labelled from SPEC before any build's output (artifacts/units/g2334/labels.md, case-arg/labels.md).
public partial class CallOriginRelationTest
{
    // A callee whose result's x0 is bounded by what `e` gives: by one clause, by two, by its Type's own condition, by a borrow layer; `#` is a relation of f's.
    internal const string Waits = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";

    internal const string WaitsPick = Waits + "func pick(we: Option<ref{origin a0}/i32>, w: Option<ref{origin m0}/i32>) -> (i32, Option<D{origin x0}>)\n    a0 outlives m0\n    m0 outlives x0\n    return (0, .None)\n";

    internal const string WaitsCapture = "    let g: Option<ref{h}/i32> = .Some(wy)\n    let d = func [g] () -> Option<ref{q}/i32> => g\n    return d()\n";

    internal const string WaitsCaseUse = "    let e: Option<ref{q}/i32> = .None\n    let t9 = pick(e, .None)\n    let t: Option<D{origin h}> = t9.1@move\n";

    // A slot at a contravariant position, and a callee whose x0 is at both positions.
    internal const string Takes = "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init() => self.call = .None\n";

    internal const string PickNewest = PickMixed +
        "func newest(own: ref{origin q0}/i32, other: ref{q0}/i32) -> ref{q0}/i32 => own\nfunc f<s/T>(wa: s{origin a}/i32, wb: ref{origin b}/i32, wr: Option<ref{origin r}/i32>, hc: C{origin c}, k: Option<ref{c}/s{a}/i32>, k2: Option<ref{r}/s{a}/i32>) -> i32\n    s is owner or ref\n    b outlives r\n#";

    internal const string ReadNewest = "    let best = newest(wb, t)\n    let u: Option<ref{r}/i32> = .Some(best)\n    return 0\n";

    internal const string SomeWy = "    let g: Option<ref{t}/i32> = .Some(wy)\n    return 0\n";

    // A result at both positions and a parameter that takes its argument; callees whose one Origin an input that gives nothing names beside a pair layer or a result. `#` is f's relations.
    private const string PlacedTypes = Takes +
        "struct I {origin s}\n    public let call: Option<(ref{s}/i32) -> ref{s}/i32>\n    public init() => self.call = .None\nstruct K<T>\n    public let call: Option<(T) -> i32>\n    public init() => self.call = .None\n";

    private const string LowBeside =
        "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>, d: C{origin a1}) -> ref{a0}/i32\n    s2 is owner or ref\n    a0 outlives a1\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32, we: ref{origin e}/i32) -> i32\n    s is owner or ref\n#";

    private const string ResultAlone =
        "func res<s2/U>(v: s2{origin a0}/U, n: Option<ref{origin b0}/i32>) -> I{b0}\n    s2 is owner or ref\n    b0 outlives a0\n    return $abort(\"no\")\nfunc f<s/T>(v: s{origin a}/i32, wy: ref{origin y}/i32) -> i32\n    s is owner or ref\n#    let r = res(v@move, .None)\n";

    private const string ReadsAtOwnZ = "    let u: ref{z}/i32 = r\n    return 0\n";

    private const string GivesLater = "    let u: Option<ref{r.s}/i32> = .Some(wy)\n    return 0\n";

    private const string OneByClauses = LocalOriginClauseTest.EqlType + "struct E {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
        "func both<s2/U>(p: Option<E{origin h}>, q: Option<ref{origin b1}/i32>, w: s2{origin a0}/U) -> ref{b1}/i32\n    s2 is owner or ref\n    b1 outlives h\n    h outlives a0\n    a0 outlives h\n" +
        "    return $abort(\"no\")\nfunc f<s/T>(x: ref/i32, z: ref/i32, v: s{origin a}/i32) -> i32\n    s is owner or ref\n";

    private const string NamesAcross = "    let hy: (Option<E{origin y}>, Option<Eql{a: y, b: a and b}>) = (.None, .None)\n    let hw: (Option<E{origin w}>, Option<Eql{a: w, b: a and b}>) = (.None, .None)\n" +
        "    let t = both<s/i32>(hy.0@move, Option.Some(both<r/i32>(hw.0@move, Option<ref{y}/i32>.None, u@move)), v@move)\n";

    private const string UnderTwoBinders = "func up<s2/U>(p: Option<E{origin h}>, q: Option<ref{origin b1}/i32>, w: s2{origin a0}/U) -> ref{b1}/i32\n    s2 is owner or ref\n    h outlives b1\n    b1 outlives a0\n" +
        "    a0 outlives b1\n    return $abort(\"no\")\n" +
        "func eq<s2/U>(p: Option<E{b1}>, q: Option<ref{origin b1}/i32>, w: s2{origin a0}/U) -> ref{b1}/i32\n    s2 is owner or ref\n    b1 outlives a0\n    a0 outlives b1\n" +
        "    return $abort(\"no\")\nfunc f<s/T, r/R>(x: ref/i32, z: ref/i32, v: s{origin a}/i32, v2: s{a}/i32, u: r{origin b}/i32)";

    private const string ThreeCalls = "let t = up<s/i32>(hy@move, Option.Some(both<r/i32>(hw@move, Option.Some(up<s/i32>(hm@move, Option<ref{w}/i32>.None, v2@move)), u@move)), v@move)";

    private const string NamesInThree = "    let hy: Option<E{origin y}> = .None\n    let hw: Option<E{origin w}> = .None\n    let hm: Option<E{w}> = .None\n    let b0: Option<ref{y}/ref{w}/i32> = .None\n    " + ThreeCalls + "\n";

    private const string WithinOmitted = "    let t = eq<s/i32>(Option<E>.None, Option.Some(eq<r/i32>(Option<E>.None, Option<ref/i32>.None, u@move)), v@move)\n";

    private const string InInitializer = "    let hy: (Option<E{origin y}>, Option<Eql{a: y, b: a}>) = (.None, .None)\n    let t = both<s/i32>(hy.0@move, Option<ref{y}/i32>.None, v@move)\n";

    private const string InInitializerOmitted = "    let t = both<s/i32>(Option<E>.None, Option<ref/i32>.None, v@move)\n";

    private const string AcrossOmitted = "    let t = both<s/i32>(Option<E>.None, Option.Some(both<r/i32>(Option<E>.None, Option<ref/i32>.None, u@move)), v@move)\n";

    private const string BoxedAtB = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc pickc<s2/U>(p: Option<D{origin h}>, w: s2{origin a0}/U, q: ref{origin b}/i32) -> ref{b}/i32\n    s2 is owner or ref\n    h outlives b\n    a0 outlives b\n    return q\n" +
        "func f<s/T>(x: ref/i32, v: s{origin a}/i32, z: ref/i32) -> i32\n    s is owner or ref\n";

    // y stands in the qualifier that the initializer of t writes.
    private const string PicksBoxed = "pickc<s/i32>(Option<D>.Some(D.init(x)), v@move, z)\n";

    private const string ReadsAtZ = "    let k = func [t] () -> ref{z}/i32 => t\n    return 0\n";

    // E: Equatable, Addable<i32> and Negatable while T is Owned (PLAN G2990).
    private const string Conditional = "struct E<T>\n    Self is Equatable when T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n    Self is Addable<i32> when T is Owned\n        associate Addable<i32>.Output is i32\n" +
        "        public func added(self: ref/Self, right: ref/i32) -> i32 => 1\n    Self is Negatable when T is Owned\n        associate Negatable.Output is i32\n" +
        "        public func negated(self: ref/Self) -> i32 => 1\n";

    private const string WaitsOneClause = Waits + "func pick(we: Option<ref{origin a0}/i32>, w: Option<i32>) -> (i32, Option<D{origin x0}>)\n    a0 outlives x0\n    return (0, .None)\n" + WaitsUse;

    private const string WaitsClauses = WaitsPick + WaitsUse;

    private const string WaitsRaw = WaitsPick + "unsafe func f(wy: ref{origin y}/i32, wz: ref{origin z}/i32, p: raw/i32) -> Option<ref{z}/i32>\n#    unsafe\n        let u = (*p)@ref\n        let e: Option<ref{u}/i32> = .None\n        let t9 = pick(e, .None)\n        let t: Option<D{origin h}> = t9.1@move\n";

    private const string WaitsType = Waits + "struct Tw {origin q, origin x}\n    q outlives x\n    public let a: Option<ref{q}/i32>\n    public let b: Option<ref{x}/i32>\nfunc pick(we: Option<ref{wQ}/i32>, wt: Option<Tw{q: origin wQ, x: origin wX}>) -> (i32, Option<D{wX}>)\n    return (0, .None)\n" + WaitsUse;

    private const string WaitsLayer = Waits + "func pick(we: Option<ref{origin a0}/i32>, w: Option<ref{origin x0}/ref{a0}/i32>) -> (i32, Option<D{x0}>)\n    return (0, .None)\n" + WaitsUse;

    private const string WaitsUse = "func f(wy: ref{origin y}/i32, wz: ref{origin z}/i32) -> Option<ref{z}/i32>\n#    let b: Option<D{origin q}> = .None\n    let e: Option<ref{q}/i32> = .None\n    let t9 = pick(e, .None)\n    let t: Option<D{origin h}> = t9.1@move\n";

    private const string WaitsInput = "    let d = func [] (g: Option<ref{h}/i32>) -> Option<ref{q}/i32> => g\n    return d(.Some(wy))\n";

    // A slot's region with an Origin where s is a borrow alone, wv's own or by a call; `#` is f's relations.
    private const string WaitsCase = WaitsPick + "func mk<s/T>(v: s{origin a0}/T) -> Option<D{origin q0}>\n    s is owner or ref\n    a0 outlives q0\n    return .None\n" +
        "func f<s/T>(wv: s{origin a}/i32, wy: ref{origin y}/i32, wk: Option<ref{origin z}/s{a}/i32>) -> Option<ref{z}/i32>\n    s is owner or ref\n#    let b: ";

    private const string WaitsCaseSlot = "(Option<D{origin q}>, Option<s{q}/i32>) = (.None, .Some(wv@move))\n";

    private const string WaitsCaseCall = "Option<D{origin q}> = mk(wv@move)\n";

    private const string PickMixed = Takes +
        "func pick<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/i32>, wd: C{x0}) -> ref{x0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string NoneAtQ = "    let b0: Option<D{origin q}> = .None\n    let e: Option<ref{q}/i32> = .None\n";

    private const string LowCaller = "func f<s/T>(wa: s{origin a}/i32, wy: ref{origin y}/i32, hc: C{origin c}, k: Option<ref{c}/s{a}/i32>) -> i32\n    s is owner or ref\n    y outlives a\n#" +
        NoneAtQ + "    let t = pick(wa@move, e, hc@move)\n" + SomeWy;

    private const string FirstOfTwo = "func first<s2/U>(wa: s2{origin r0}/U, we: Option<ref{r0}/i32>) -> Option<ref{r0}/i32>\n    s2 is owner or ref\n    return .None\nfunc f<s/T>(wa: s{origin a}/i32, wa2: s{a}/i32, hc: C{origin c}, k: Option<ref{c}/s{a}/i32>) -> i32\n    s is owner or ref\n" +
        NoneAtQ + "    let n = first(wa@move, e)\n";

    private const string GivesAtT = "    let g = func [n] () -> Option<ref{t}/i32> => n\n    return 0\n";

    private const string ClauseAlone = "struct D {origin p, origin a}\n    public let x: ref{p}/i32\n    public let call: Option<(ref{a}/i32) -> i32>\nfunc g(d: ref/D{p: origin sP, a: origin sA}) -> Option<ref{sA}/i32>\n    sP outlives sA\n    return .None\n";

    // The result's b has a lower end alone, a finite or fixed Origin (low), the meet of a waiting argument (LowOfE), or one of some cases (LowOfCase).
    private const string ReadsR = "    let k0: Option<ref{r.s}/i32> = .None\n    let m0: Option<ref{w}/i32> = k0\n    return 0\n";

    private const string LowOfK = Takes + "func low(v: ref{origin k}/i32) -> C{origin b}\n    b outlives k\n    return C.init()\n";

    private const string LowOfE = Takes +
        "func low(e: C{origin m}) -> C{origin b}\n    b outlives m\n    return C.init()\nfunc f(a: C{origin p}, b: C{origin q}, w: ref/i32, c: bool) -> i32\n    p outlives q\n#";

    private const string LowOfTwo = "func f<s/T>(a: s{origin x}/i32, y: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(a@move, y)\n" + ReadsR;

    private const string RingLow = Takes +
        "func ring(h1: C{origin a0}, w1: ref{origin x0}/i32) -> ref{origin m0}/i32\n    m0 outlives x0\n    x0 outlives a0\n    return $abort(\"no\")\nfunc two(p: ref{origin w0}/i32, q: ref{w0}/i32) -> ref{w0}/i32 => p\n";

    private const string TwoFrom = "func two(first: ref{origin k}/i32, second: Option<ref{k}/i32>) -> ref{k}/i32\n    return match second\n        .Some(let v) => v\n        .None => first\n";

    private const string TwoCycle = "func cy(x: ref{origin q}/i32, w: Option<ref{q}/i32>, y: Option<ref{origin u}/i32>) -> ref{q}/i32\n    q outlives u\n    u outlives q\n    return x\n";

    private const string ErasedUse = "func use(p: ref{static}/i32, b: ref{origin b1}/i32) -> () -> i32\n";

    private const string ErasedT = "    return func [t] () -> i32 => t@follow\n";

    private const string OwnedUse = "func need<T>(x: T) -> i32\n    T is Owned\n    return 0\nfunc use(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n";

    private const string ComparedUse = "func ap<T, F>(x: T, f: F) -> i32\n    F is Callable<(T) -> i32>\n    return f(x@move)\nfunc on<T>(x: T, f: (T) -> i32) -> i32 => f(x@move)\n" +
        "func use(p: ref{static}/i32, b: ref{origin b1}/i32, f: (ref{static}/i32) -> i32) -> i32\n";

    private const string ConformingUse = "contract Shh\n    func mk(self: ref/Self) -> () -> i32\nstruct Bc<T>\n    Self is Shh when T is Owned, T is Copy\n" +
        "        public func mk(self: ref/Self) -> () -> i32\n            let y = self.v\n            return func [y] () -> i32 => 7\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
        "func via<X>(x: X) -> () -> i32\n    X is Shh\n    return x.mk()\n" + ErasedUse;

    private const string SameUse = "func same<T>(a: T, b: ref{origin a1}/i32) -> i32\n    T is ref{a1}/i32\n    return 0\nfunc use(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n";

    private const string TwoFromCase = "func need<T>(x: T) -> i32\n    T is Owned\n    return 0\nfunc g<T>(t: ref/T, x: Option<ref{origin k}/T>, y: Option<ref{k}/i32>) -> Option<ref{k}/i32>\n    return y\n" +
        "func use<t/T>(a: ref/t{origin o}/T, p: ref{static}/i32) -> i32\n    t is owner or ref\n    T is Owned\n";

    private const string RawJoin = "struct D {origin a, origin b}\n    Self is Copy\n    public let p: Option<ref{a}/i32>\n    public let q: Option<ref{b}/i32>\n" +
        "    public init(p: Option<ref{a}/i32>, q: Option<ref{b}/i32>)\n        self.p = p\n        self.q = q\nfunc need<T>(t: T) -> ()\n    T is Owned\n" +
        "func pk(o: Option<ref{origin k}/i32>) -> Option<ref{k}/i32> => o\nfunc pk2(o: Option<ref{origin k}/i32>, n: Option<ref{k}/i32>) -> Option<ref{k}/i32> => o\n" +
        "func f(x: ref/i32, sv: ref{static}/i32, p: raw/i32, c: bool)\n    unsafe\n";

    // Two calls, the second of which reads what the first gave, and what bounds h1's region (ACallThatReadsAWaitingCallsRegionWaitsToo).
    private const string TwoCalls = "    let h2 = idC(h1@ref)\n    let h3: Option<C{origin x3}> = idC(h2@ref)\n";
    private const string Shorter = "    let t: Option<ref{m}/ref{x1}/i32> = .None\n";
    private const string Longer = "    let u: Option<ref{z}/ref{x1}/i32> = .None\n";
    private const string UseOfTheSecond = "    let e: Option<ref{x3}/i32> = .Some(kk)\n";

    // Each row is valid with p, whose Origin is `static`, at `#`, and rejected there before this rule (each reader asks before the body is
    // bound: an erasure's Owned, a Constraint's, a Callable's contract, a Function Type's fit, Type identity and a conditional conformance,
    // InternalInvariant_Kd there); with b, whose b1 is not proven `static`, it keeps its one record. The bounds: the typed argument's, the
    // payload's, those of a chain of calls, of a cycle of the callee's clauses (one variable, 15.3.6) and of a join.
    [Theory]
    [InlineData("typed", TwoFrom + ErasedUse, "    let t = two(#, .None)\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("payload", TwoFrom + ErasedUse, "    let t = two(p, .Some(#))\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("chain", TwoFrom + ErasedUse, "    let u = two(p, .Some(#))\n    let w = two(u, .None)\n    let t = two(p, .Some(two(w, .None)))\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("cycle", TwoCycle + ErasedUse, "    let t = cy(p, .None, .Some(#))\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("join", TwoFrom + ErasedUse, "    let t = two(p, if p@follow > 0 => .Some(#) else => .None)\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("erased-twice", TwoFrom + ErasedUse, "    let t = two(#, .None)\n    let c = func [t] () -> (() -> i32)\n        let d = func [t] () -> i32 => t@follow\n        return d@move\n    return c()\n", "UnprovenConstraint_Kd: return d@move")]
    [InlineData("owned-inside", TwoFrom + OwnedUse, "    let t = two(#, .None)\n    let c = func [t] () -> i32 => need(t)\n    return c()\n", "UnprovenConstraint_Kd: let c = func [t] () -> i32 => need(t)")]
    [InlineData("callable", TwoFrom + ComparedUse, "    return ap(two(p, .Some(#)), f@move)\n", "UnprovenConstraint_Kd: return ap(two(p, .Some(#)), f@move)")]
    [InlineData("function-fit", TwoFrom + ComparedUse, "    let t = two(p, .Some(#))\n    return on(t, f@move)\n", "UnprovenOriginContract_Kd: return on(t, f@move)")]
    [InlineData("conformance", TwoFrom + ConformingUse, "    return via(Bc.init(two(#, .None)))\n", "UnprovenConstraint_Kd: return via(Bc.init(two(#, .None)))")]
    [InlineData("identity", TwoFrom + SameUse, "    return same(two(p, .Some(#)), p)\n", "UnprovenConstraint_Kd: return same(two(p, .Some(#)), p)")]
    public void ACallsRegionWithCompleteBoundsIsReadAtItsCallsEnd(string form, string head, string body, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, head + body.Replace('#', 'b') + Main, records.Replace('#', 'b'));
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", head + body.Replace('#', 'p') + Main, string.Empty);
    }

    // What is not complete stays for the body to decide: a `var`'s region that a later line bounds (b after the call; b and no later line is
    // the same one region, 15.3.6), also through a chain and in a Closure's body, where the enclosing `var`'s region is fixed; a Borrow of a
    // local, whose Loan the result holds through every reader; and a bound of some Semantics cases alone.
    [Theory]
    [InlineData("var-later", TwoFrom + ErasedUse, "    var v = p\n    let t = two(v, .None)\n    v = b\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("var-chain", TwoFrom + ErasedUse, "    var v = p\n    let u = two(p, .Some(v))\n    let t = two(u, .None)\n    v = b\n" + ErasedT, "UnprovenConstraint_Kd: return func [t] () -> i32 => t@follow")]
    [InlineData("var-inside", TwoFrom + ErasedUse, "    var v = p\n    let c = func [v] () -> (() -> i32)\n        let t = two(v, .None)\n        let d = func [t] () -> i32 => t@follow\n        return d@move\n    v = b\n    return c()\n", "UnprovenConstraint_Kd: return d@move")]
    [InlineData("var-inside-v", TwoFrom + ErasedUse, "    var v = p\n    let c = func [v] () -> (() -> i32)\n        let t = two(v, .None)\n        let d = func [t] () -> i32 => t@follow\n        return d@move\n    v = p\n    return c()\n", "")]
    [InlineData("loan", TwoFrom + OwnedUse, "    var n = 1\n    let t = two(two(p, .None), .Some(n@ref))\n    n = 2\n    return t@follow\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("loan-v", TwoFrom + OwnedUse, "    var n = 1\n    let t = two(two(p, .None), .Some(n@ref))\n    let w = t@follow\n    n = 2\n    return w\n", "")]
    [InlineData("loan-published", TwoFrom + OwnedUse, "    var n = 1\n    let v = n@ref\n    let c = func [v] () => two(v, .None)\n    let t = c()\n    n = 2\n    return t@follow\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("loan-published-v", TwoFrom + OwnedUse, "    var n = 1\n    let v = n@ref\n    let c = func [v] () => two(v, .None)\n    let t = c()\n    let w = t@follow\n    n = 2\n    return w\n", "")]
    [InlineData("case", TwoFromCase, "    return need(g(a, .None, .Some(p)))\n", "UnprovenConstraint_Kd: return need(g(a, .None, .Some(p)))")]
    [InlineData("case-v", TwoFromCase, "    o outlives static\n    return need(g(a, .None, .Some(p)))\n", "")]
    public void ACallsRegionWithABoundThatIsNotCompleteWaits(string form, string head, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, head + body + Main, records);

    // SPEC 8.8.2, 11.3, 15.3.6, 8.3.3 (PLAN G2967): a conditional computed Property's access is a call of its accessor, so its condition is the
    // call's and is judged again once the body is bound, as a conditional function's is: a later line (`v = b`) bounds the region that the
    // receiver's Type has through a call. Each row is valid where that line stores p again. The receivers: a value, a borrow of each kind, an
    // object handle, a Field, a derived struct; the accesses: `get`, `set`, both of an update; the conditions: a capability's, another
    // conditional conformance's; the contracts: an empty one, one whose requirement the Property fulfils.
    [Theory]
    [InlineData("get", "T is Owned", "    let s = Sp.init(t)\n    let r = s.#")]
    [InlineData("set", "T is Owned", "    var s: Sp<ref{t}/i32> = Sp.init(t)\n    s.# = 1")]
    [InlineData("update", "T is Owned", "    var s: Sp<ref{t}/i32> = Sp.init(t)\n    s.# += 1")]
    [InlineData("ref", "T is Owned", "    let s = Sp.init(t)\n    let q = s@ref\n    let r = q.#")]
    [InlineData("uniq", "T is Owned", "    var s: Sp<ref{t}/i32> = Sp.init(t)\n    let q = s@uniq\n    q.# = 1")]
    [InlineData("object", "T is Owned", "    let q = Sp.init(t)@obj\n    let r = q.#")]
    [InlineData("shared", "T is Owned", "    let q = Sp.init(t)@arc\n    let r = q.#")]
    [InlineData("field", "T is Owned", "    let h = Hd.init(Sp.init(t))\n    let r = h.s.#")]
    [InlineData("inherited", "T is Owned", "    let d = Dp.init(t)\n    let r = d.#")]
    [InlineData("two-accesses", "T is Owned", "    let s = Sp.init(t)\n    let r = s.# + s.other")]
    [InlineData("second-condition", "T is Copy, T is Owned", "    let s = Sp.init(t)\n    let r = s.#")]
    [InlineData("conformance-condition", "T is Marked", "    let s = Sp.init(Cp.init(t))\n    let r = s.#")]
    public void AConditionalPropertysConditionIsJudgedAgainOnceItsBodyIsBound(string form, string condition, string access)
    {
        var line = access[(access.LastIndexOf('\n') + 1)..].Trim();
        foreach (var contract in new[] { "Marked", "HasCount" })
        {
            var head = TwoFrom + "contract Marked\ncontract HasCount\n    property count: i32 has get\nopen struct Sp<T>\n    Self is " + contract + " when " + condition + "\n" +
                "        public computed count: i32\n            get() => 3\n            set(value: i32) => ()\n        public computed other: i32\n            get() => 4\n" +
                "    public let v: T\n    public init(v: T) => self.v = v@move\nstruct Dp<T> : Sp<T>\n    public init(v: T) : base(v@move) => ()\n" +
                "struct Hd<T>\n    public let s: Sp<T>\n    public init(s: Sp<T>) => self.s = s@move\nstruct Cp<T>\n    Self is Marked when T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
                "func use(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let t = two(p, .Some(v))\n";
            var body = access.Replace("#", "count") + "\n    v = $\n    return 0\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(form, head + body.Replace('$', 'b'), ("UnprovenConstraint_Kd: " + line).Replace("#", "count"));
            CompilationTestHelper.AssertRecordsAtLines(form + "-v", head + body.Replace('$', 'p'), string.Empty);
        }
    }

    // SPEC 15.3.6, 10.1, 10.5, 8.3.3 (PLAN G2331): one Type has one answer whatever expression forms it. The region of the `var` v, itself, through
    // `id` and through a call's region over it, is `static` by the bounds recorded so far, so each of these selections, conversions and copies is
    // made; and it is judged again once the body is bound, so a later `v = b` (b1 not proven `static`) refuses it at its own place: at the end,
    // on one path, in a loop before it in the run, and after a Closure captured v. Each is valid where that line stores p again. One spelling's region is v's
    // in one Semantics case alone, and lies beside a, which outlives `static`, in the other; an erased Closure holds its function's Type arguments too (7.7.4), so it is not asked there.
    [Theory]
    [InlineData("fixed-signature", "    let f: (ref{#}/i32) -> i32 = need<ref{#}/i32>", "UnprovenConstraint_Kd")]
    [InlineData("written-argument", "    let z = on(#, need<ref{#}/i32>)", "UnprovenConstraint_Kd")]
    [InlineData("erased-argument", "    let z = run(func [#] () -> i32 => #@follow)", "UnprovenConstraint_Kd")]
    [InlineData("conditional-copy", "    let s = Cp<ref{#}/i32>.init(#)\n    let z = s@copy", "TransferRequired_Kd")]
    [InlineData("waiting-argument", "    let z = each(#, func (x) => x)", "UnprovenConstraint_Kd")]
    public void OneTypesOwnedIsAnsweredTheSameInEverySpelling(string form, string use, string code)
    {
        const string Head = "func id<T>(x: T) -> T => x@move\nfunc need<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc on<T>(x: T, f: (T) -> i32) -> i32 => f(x@move)\n" +
            "func each<T, F>(t: T, f: F) -> i32\n    T is Owned\n    F is Callable<(T) -> T>\n    return 0\n" +
            "func run(g: () -> i32) -> i32 => g()\nstruct Cp<T>\n    Self is Copy when T is Copy, T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
            "func g5<s2/U>(x: Option<ref{origin q}/i32>, y: Option<s2{q}/U>) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n";
        const string Plain = "func use(p: ref{static}/i32, b: ref{origin b1}/i32, c: bool)\n    var v = p\n";
        const string Cased = "func use<s/T>(p: ref{static}/i32, b: ref{origin b1}/i32, d0: s{origin a}/i32, c: bool)\n    s is owner or ref\n    a outlives static\n    var v = p\n";
        const string InCases = "    let z0: Option<s{a}/i32> = .None\n    let t = g5<s/i32>(.Some(v), z0@move)\n";
        (string, string, string)[] spellings = [("v", string.Empty, Plain), ("t", "    let t = id(v)\n", Plain), ("t", "    let t = two(p, .Some(v))\n", Plain), ("t", InCases, Cased)];
        foreach (var (region, let, user) in form == "erased-argument" ? spellings[..3] : spellings)
        {
            var asked = let + use.Replace("#", region) + "\n";
            var line = asked.TrimEnd()[(asked.TrimEnd().LastIndexOf('\n') + 1)..].Trim();
            var indented = "    " + asked.TrimEnd().Replace("\n", "\n    ") + "\n";
            foreach (var later in new[] { asked + "    v = $\n", asked + "    if c\n        v = $\n", "    while c\n" + indented + "        v = $\n", "    let h = func [v] () -> i32 => v@follow\n" + asked + "    v = $\n" })
            {
                CompilationTestHelper.AssertRecordsAtLines(form, TwoFrom + Head + user + later.Replace('$', 'b') + Main, code + ": " + line);
                CompilationTestHelper.AssertRecordsAtLines(form + "-v", TwoFrom + Head + user + later.Replace('$', 'p') + Main, string.Empty);
            }
        }
    }

    // SPEC 8.2.3, 23.1.2 (PLAN G2331): a written Type's own condition is a failure of its own beside the call's: O's `T is Owned` at the Type
    // argument and at the call, whichever spelling gives T its region, and neither where the later line stores p again.
    [Theory]
    [InlineData("v", "")]
    [InlineData("t", "    let t = id(v)\n")]
    [InlineData("t", "    let t = two(p, .Some(v))\n")]
    public void AWrittenTypesConditionKeepsItsOwnRecordInEverySpelling(string region, string let)
    {
        var asked = TwoFrom + "func id<T>(x: T) -> T => x@move\nstruct O<T>\n    T is Owned\n    public init() => ()\nstruct Pair<T>\n    public init() => ()\n" +
            $"func use(p: ref{{static}}/i32, b: ref{{origin b1}}/i32)\n    var v = p\n{let}    let a = Pair<O<ref{{{region}}}/i32>>.init()\n    v = ";
        CompilationTestHelper.AssertRecordsAtLines("p", asked + "p\n" + Main, string.Empty);
        Assert.Equal(["UnprovenConstraint_Kd", "UnprovenConstraint_Kd"], CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(asked + "b\n" + Main)).Select(static x => x.Code));
    }

    // SPEC 8.6.1, 13.4, 13.3.3, 8.3.3 (PLAN G2990): the requirement that an operator runs is its operand's by a conformance, here one conditional on
    // Owned over the region of the `var` v, itself, through `id` and through a call's region over it (PLAN G2331). It is judged again once the body is bound: a later `v = b` (b1 not proven `static`)
    // refuses the operator at its place, and with a later `v = p` MIR resolves the same conformance.
    [Theory]
    [InlineData("comparison", "s == s")]
    [InlineData("arithmetic", "s + 1")]
    [InlineData("negation", "-s")]
    [InlineData("tuple", "(s@ref, 1) == (s@ref, 1)")]
    public void AnOperatorsConformanceIsJudgedAgainOnceTheBodyIsBound(string form, string value)
    {
        foreach (var operand in new[] { "v", "id(v)", "two(p, .Some(v))" })
        {
            var asked = TwoFrom + Conditional + "func id<T>(x: T) -> T => x@move\nfunc use(p: ref{static}/i32, b: ref{origin b1}/i32)\n    var v = p\n" +
                $"    let s = E.init({operand})\n    let r = {value}\n    v = ";
            CompilationTestHelper.AssertRecordsAtLines(form, asked + "b\n" + Main, $"UnprovenConstraint_Kd: let r = {value}");
            CompilationTestHelper.AssertRecordsAtLines(form + "-v", asked + "p\n" + Main, string.Empty);
        }
    }

    // SPEC 15.3.6, 15.6.1, 15.6.5, 8.8.2 (PLAN G2990): MIR reads each Origin of an instance's Self where it is bound or formed, with that function's
    // premises and cases: in the body of a generic called with it, a caller's region, and a caller's parameter by its premise; a join of two
    // premised parameters; the regions of two bodies in one Self; and a call's region whose value differs by s's case. Without the premise
    // each of the premised ones is refused where its conformance is asked, and so is each of the caller's regions that a later line gives b.
    [Theory]
    [InlineData("caller-region", "func use(p: ref{static}/i32, b: ref{origin b1}/i32)\n    var v = p\n    let s = E.init(two(p, .Some(v)))\n    let r = same(s@ref, s@ref)\n    v = p\n", "let r = same(s@ref, s@ref)")]
    [InlineData("two-bodies", "func pair<T>(x: ref/T, p: ref{static}/i32) -> bool\n    T is Owned\n    T is Copy\n    let d = D.init(x@follow, p)\n    return d == d\nfunc use(p: ref{static}/i32, b: ref{origin b1}/i32)\n    var v = p\n    let t = two(p, .Some(v))\n    let r = pair(t@ref, p)\n    v = p\n", "let r = pair(t@ref, p)")]
    [InlineData("premise", "func use(x: ref{origin a}/i32)\n    a outlives static\n    let s = E.init(x)\n    let r = s == s\n", "let r = s == s")]
    [InlineData("caller-premise", "func use(x: ref{origin a}/i32)\n    a outlives static\n    let s = E.init(x)\n    let r = same(s@ref, s@ref)\n", "let r = same(s@ref, s@ref)")]
    [InlineData("premise-join", "func use(x: ref{origin a}/i32, y: ref{a}/i32, c: bool)\n    a outlives static\n    let s = E.init(if c => x else => y)\n    let r = s == s\n", "let r = s == s")]
    [InlineData("cases", "func by<s/T>(p: ref{static}/i32, z: Option<s{origin a}/T>)\n    s is owner or ref\n    a outlives static\n    T is Owned\n    let e = E.init(pick(p, z@move))\n    let r = e == e\nfunc use(p: ref{static}/i32)\n    by(p, Option.Some(p))\n    by(p, Option.Some(1@i32))\n", "let r = e == e")]
    public void AnInstancesConformanceIsReadWhereItsOriginsAreBound(string form, string use, string refused)
    {
        const string Head = TwoFrom + Conditional + "func same<T>(a: ref/T, b: ref/T) -> bool\n    T is Equatable\n    return a == b\n" +
            "struct D<T, U>\n    Self is Equatable when T is Owned, U is Owned\n    public let v: T\n    public let u: U\n    public init(v: T, u: U)\n        self.v = v@move\n        self.u = u@move\n" +
            "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
            "func pick<s/T>(x: ref{origin q}/i32, y: Option<s{q}/T>) -> ref{q}/i32\n    s is owner or ref\n    return x\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Head + use + Main, string.Empty);
        var twin = use.Replace("    a outlives static\n", string.Empty).Replace("    v = p\n", "    v = b\n");
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", Head + twin + Main, "UnprovenConstraint_Kd: " + refused);
    }

    // SPEC 15.3.6, 15.6.5, 5.2.2 (PLAN G2369; O-848 (V)): a call's region whose every end is a shared raw Borrow that its own declaration
    // forms has no candidate at its call's end, so a join's other part, `static`, is the join's value and `need(s)` holds: directly, through
    // pk's region (two calls), as a join of two calls, through a join inside the argument (the review's twin); beside sv's `static` in one
    // call it stays none yet (the value would drop the anchor's Loan), which G2267 reads as accepted too. Labelled from SPEC before any run
    // (artifacts/units/g2334/noneyet/labels.md, rawanchor/labels.md, rawanchor/review/labels.md); the first four fail before this rule.
    [Theory]
    [InlineData("g2369-srss", "if c => D.init(.Some(sv), .Some((*p)@ref)) else => D.init(.Some(sv), .Some(sv))")]
    [InlineData("g2369-ssrs-pk", "if c => D.init(.Some(sv), .Some(sv)) else => D.init(.Some(sv), pk(.Some((*p)@ref)))")]
    [InlineData("g2369-pk-srss", "if c => pk(.Some((*p)@ref)) else => pk(.Some(sv))")]
    [InlineData("g2369-ifarg", "if c => D.init(.Some(sv), .Some(sv)) else => D.init(.Some(sv), (if c => .Some((*p)@ref) else => .Some((*p)@ref)))")]
    [InlineData("g2369-mix-pk", "if c => D.init(.Some(sv), pk2(.Some((*p)@ref), .Some(sv))) else => D.init(.Some(sv), .Some(sv))")]
    public void ACallsRegionWhoseEndsAreItsOwnRawBorrowsHasNoCandidate(string form, string join)
        => CompilationTestHelper.AssertRecordsAtLines(form, RawJoin + "        let s = " + join + "\n        need(s)\n" + Main, string.Empty);

    // SPEC 15.3.6 ("What a bound gives"; the owner's O-1106 no. 2; PLAN G2369, G2973): a raw Borrow's region has no candidate and gives the slot nothing,
    // also where another declaration forms it: an earlier `let` (sruss, blind V .84), one nested in the argument's `do` Body (dolet), so s is `static`
    // there; and where every part is a raw Borrow s has no candidate, never `static` (srsr-pk).
    [Theory]
    [InlineData("g2369-sruss", "        let u = (*p)@ref\n        let s = if c => D.init(.Some(sv), .Some(u)) else => D.init(.Some(sv), .Some(sv))\n", "")]
    [InlineData("g2369-dolet", "        let s = if c => D.init(.Some(sv), .Some(sv)) else => D.init(.Some(sv), label w: do\n            let u = (*p)@ref\n            exit to w .Some(u)\n        )\n", "")]
    [InlineData("g2369-srsr-pk", "        let s = if c => D.init(.Some(sv), .Some((*p)@ref)) else => D.init(.Some(sv), pk(.Some((*p)@ref)))\n", "UnprovenConstraint_Kd: need(s)")]
    public void AnotherDeclarationsRawBorrowGivesTheJoinNothing(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, RawJoin + body + "        need(s)\n" + Main, records);

    // SPEC 15.2.3 (a local region is read as its candidate), 15.3.6 (PLAN G2331; the owner's O-984 (A)): h's inner region has an own relation alone,
    // which gives no candidate, so no Type that reads it is Owned: bare, through a call's region and as both of a call's bounds. Each is valid where
    // h's declaration gives that region a bound at `static`. A `not` is an obligation of the candidate that the selection takes without reading an Origin
    // (SPEC 10.1; the owner's O-1242 (A)): unproven here, and refuted at `static`.
    [Theory]
    [InlineData("bare", "need(h)", "")]
    [InlineData("call", "need(id(h))", "")]
    [InlineData("both", "need(two(h, h))", "")]
    [InlineData("not", "sel(h)", "UnsatisfiedConstraint_Kd: let z = sel(h)")]
    public void ARegionWithAnOwnRelationAloneIsNotStatic(string form, string use, string atStatic)
    {
        const string Head = "alias One\nalias Two\nfunc need<T>(t: T) -> i32\n    T is Owned\n    return 1\nfunc id<T>(x: T) -> T => x@move\nfunc two<T>(a: T, b: T) -> T => a@move\n" +
            "internal group One\n    internal func sel<T>(t: T) -> i32\n        T is not Owned\n        return 1\ninternal group Two\n    internal func sel<T>(t: T, d: i32 = 0) -> i32 => 2\nfunc use(s: ref{static}/ref{static}/i32)\n";
        const string Slot = "    var h: Option<ref/ref{static}/i32> = ";
        var asked = "\n    let z = " + use + "\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, Head + Slot + ".None" + asked, "UnprovenConstraint_Kd: let z = " + use);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", Head + Slot + ".Some(s)" + asked, atStatic);
    }

    // SPEC 15.2.3, 15.3.6 (PLAN G2990): a body reads its own `var` regions as their candidates whatever its kind, a function's, top-level statements',
    // an initializer's, a default argument's, an accessor's or a Closure's in one of them: one Type, one answer, by an argument, a written Type and an operator.
    // SPEC 8.2.3 ("a use in an executable body"), 15.6.1 (PLAN G4031, G4033): a clause over two of them, an identity of a function or of a struct and a Contract's
    // argument, is proven by relations of that body, so the Loan of `cell` that z may keep refuses the write.
    [Theory]
    [InlineData("function", 1, "func k() -> i32\n#    return 0\n" + Main)]
    [InlineData("top", 0, "#")]
    [InlineData("top-block", 1, "if true\n#")]
    [InlineData("static", 2, "group G\n    public let n: i32 = label w: do\n#        exit to w 0\n" + Main)]
    [InlineData("field", 2, "struct F\n    public let n: i32 = label w: do\n#        exit to w 0\n    public init() => ()\n" + Main)]
    [InlineData("default", 1, "func d(n: i32 = label w: do\n#    exit to w 0\n) -> i32 => n\n" + Main)]
    [InlineData("accessor", 3, "struct A\n    public init() => ()\n    public computed n: i32\n        get()\n#            return 0\n" + Main)]
    [InlineData("setter", 3, "struct A\n    public init() => ()\n    public computed n: i32\n        get() => 0\n        set(value: i32)\n#            return\n" + Main)]
    [InlineData("closure-top", 1, "let c = func [] () -> i32\n#    return 0\n")]
    [InlineData("closure-static", 3, "group G\n    public let n: i32 = label w: do\n        let c = func [] () -> i32\n#            return 0\n        exit to w c()\n" + Main)]
    public void ABodyOfEveryKindReadsItsOwnRegions(string form, int depth, string body)
    {
        const string Head = "group H\n    public func need<T>(t: T) -> i32\n        T is Owned\n        return 1\n    public func st() -> ref{static}/i32 => $abort(\"s\")\n" +
            "    public struct E<T>\n        Self is Equatable when T is Owned\n        public let v: T\n        public init(v: T) => self.v = v@move\n" +
            "        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
            "    public func first<A, B>(a: A, b: B) -> A\n        A is B\n        return a@move\n    public struct Same<A, B>\n        A is B\n        public var a: A\n        public var b: B\n" +
            "        public init(a: A, b: B)\n            self.a = a@move\n            self.b = b@move\n    public contract Put<T>\n        func put(self: uniq/Self, t: T)\n" +
            "    public struct Last {origin w}\n        Self is Put<ref{w}/i32>\n        public var v: ref{w}/i32\n        public init(v: ref{w}/i32) => self.v = v\n" +
            "        public func put(self: uniq/Self, t: ref{w}/i32) => self.v = t\n    public func store<L, T>(l: uniq/L, t: T)\n        L is Put<T>\n        l.put(t@move)\n";
        foreach (var use in new[] { "let z = H.need(r)", "let z = H.need<ref{r}/i32>(r)", "let z = if H.E.init(r) == H.E.init(r) => 1 else => 2" })
        {
            CompilationTestHelper.AssertRecordsAtLines(form, Head + Placed("var cell: i32 = 1", "var r = cell@ref", use), "UnprovenConstraint_Kd: " + use);
            CompilationTestHelper.AssertRecordsAtLines(form + "-v", Head + Placed("var r = H.st()", use), string.Empty);
        }

        foreach (var use in new[] { "let z = H.first(s, r)", "let z = H.Same.init(s, r)", "var z = H.Last.init(s)|H.store(z@uniq, r)" })
        {
            string Clause(string then) => Head + Placed($"var cell: i32 = 1|let other: i32 = 2|var r = cell@ref|var s = other@ref|{use}|{then}|let u = z@ref".Split('|'));
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {use}", Clause("cell = 2"), "ComparisonLoanConflict_Kd: cell = 2");
            CompilationTestHelper.AssertRecordsAtLines($"{form}-v: {use}", Clause("let k = cell"), string.Empty);
        }

        string Placed(params string[] lines) => body.Replace("#", string.Concat(lines.Select(x => new string(' ', 4 * depth) + x + "\n")));
    }

    // SPEC 8.2.3 ("between two finite Origins"), 15.6.5 (PLAN G4031): a block in a local's initializer stands in the body of the local: its `let`s are read there as their values, two finite Origins that never agree,
    // and its `var`s are regions of that body, which the clause makes one.
    [Theory]
    [InlineData("let", "UnprovenConstraint_Kd: exit H.first(x, y)@follow")]
    [InlineData("var", "")]
    public void ABlockInALocalsInitializerReadsTheRegionsOfItsBody(string local, string records)
    {
        var program = "group H\n    public func first<A, B>(a: A, b: B) -> A\n        A is B\n        return a@move\n" +
            $"public func main()\n    let a = 3\n    let b = 4\n    let r = do\n        {local} x = a@ref\n        {local} y = b@ref\n        exit H.first(x, y)@follow\n";
        CompilationTestHelper.AssertRecordsAtLines(local, program, records);
    }

    // SPEC 8.15.2, 15.2.3 (PLAN G3963; `g3963/mend/p/ow-*`): an initializer without a block has its struct's scope alone, and is judged in each case of its Property as a method is:
    // where s is ref, pick's a ends at the borrow of a temporary; where s is owner, at `static`.
    [Theory]
    [InlineData("var o: i32 =")]
    [InlineData("func o(self: ref/Self) -> i32 =>")]
    public void AnInitializerIsJudgedInEachCaseOfItsProperty(string member)
    {
        const string Use = "H.need(H.pick<s/T>(H.make()@s, H.limit@ref))";
        string At(string cases) => "group H\n    public let limit: i32 = 5\n    public func make() -> i32 => 41\n    public func need<V>(v: V) -> i32\n        V is Owned\n        return 1\n" +
            "    public func pick<s/T>(v: s{origin a}/i32, w: ref{a}/i32) -> Option<ref{a}/i32>\n        s is owner or ref\n        return .Some(w)\n" +
            $"struct B<s/T>\n    s is {cases}\n    public {member} {Use}\n    public init() => ()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(member, At("owner or ref"), $"UnprovenConstraint_Kd: public {member} {Use}");
        CompilationTestHelper.AssertRecordsAtLines(member + "-v", At("owner"), string.Empty);
    }

    // SPEC 10.1, 10.8, 15.3.6 (PLAN G379 (b), G2968; the owner's O-1228 (A), O-1242 (A)): equalities bind a slot of a reference to regions that a later line still bounds, which chooses
    // no function: `T is not Owned` stands, so the reference is ambiguous whatever the later lines store (sofar-*, top-*, clo-*), and `T is not U` over Types that differ in
    // Origins alone is refuted, so the other function is selected (two-id-*). What a lone function's `T is Owned` owes is judged once the body is bound (own-reg-*).
    // An id's end is its label under the rule before, when an Origin could choose.
    [Theory]
    [InlineData("sofar-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = b\n    w = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:56")]
    [InlineData("sofar-one1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{b1}/i32>) -> i32 = f\n    v = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:57")]
    [InlineData("sofar-one2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{b1}/i32>, Inv<ref{v}/i32>) -> i32 = f\n    v = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:57")]
    [InlineData("sofar-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:56")]
    [InlineData("sofar-mix1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:56")]
    [InlineData("sofar-mix2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{w}/i32>, Inv<ref{v}/i32>) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:56")]
    [InlineData("sofar-one1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{b1}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:57")]
    [InlineData("sofar-one2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{b1}/i32>, Inv<ref{v}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:57")]
    [InlineData("sofar-hard1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{static}/i32>) -> i32 = f\n    v = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:61")]
    [InlineData("two-id-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, d: Inv<ref{origin od}/D>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("two-id-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, d: Inv<ref{origin od}/D>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("two-id-sw-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, d: Inv<ref{origin od}/D>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = p\n    w = b\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("top-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc ps() -> ref{static}/i32 => $abort(\"p\")\nlet k = 1\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nvar v = ps()\nvar w = ps()\nlet g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\nv = ps()\nw = ps()\n", "AmbiguousBinding_Kd 12:52")]
    [InlineData("top-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc ps() -> ref{static}/i32 => $abort(\"p\")\nlet k = 1\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nvar v = ps()\nvar w = ps()\nlet g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\nv = k@ref\nw = ps()\n", "AmbiguousBinding_Kd 12:52")]
    [InlineData("top-sw-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc ps() -> ref{static}/i32 => $abort(\"p\")\nlet k = 1\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nvar v = ps()\nvar w = ps()\nlet g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\nv = ps()\nw = k@ref\n", "AmbiguousBinding_Kd 12:52")]
    [InlineData("clo-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    let c = func () -> i32\n        var v = p\n        var w = p\n        let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n        v = p\n        w = p\n        return 0\n    return c()\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:60")]
    [InlineData("clo-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    let c = func () -> i32\n        var v = p\n        var w = p\n        let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n        v = b\n        w = p\n        return 0\n    return c()\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:60")]
    [InlineData("own-reg-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("own-reg-sw-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    w = b\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:56")]
    public void AClauseOverTwoRegionsOfOneSlotIsJudgedAgain(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 8.3.2, 8.3.3, 15.3.6 (PLAN G2968; the owner's O-1242 (A)): a `not` whose clause v's region alone refutes drops no candidate: the better one is selected and
    // its clause is an obligation at the use, unproven where a later `v = b` (b1 not proven `static`) reaches that region and refuted where that line stores p again.
    // Neither is better in `reference` and in `and-literal` (a literal's default gives `U` only in the selected candidate, SPEC 10.2.1): ambiguous either way.
    // Nothing is owed where another clause (`and`; `and-receiver`, by a receiver mode while S leaves its slot unbound, SPEC 10.8) or another part of the clause
    // (`or`) refutes the candidate whatever the Origins are, or where the winner is better whatever the clause says (`better`).
    [Theory]
    [InlineData("owned", "    let z = sel(#)", "UnprovenConstraint_Kd", "UnsatisfiedConstraint_Kd")]
    [InlineData("conditional-conformance", "    let z = mark(Cp<ref{#}/i32>.init(#))", "UnprovenConstraint_Kd", "UnsatisfiedConstraint_Kd")]
    [InlineData("conditional-copy", "    let z = copy(Cp<ref{#}/i32>.init(#))", "UnprovenConstraint_Kd", "UnsatisfiedConstraint_Kd")]
    [InlineData("method", "    let z = m.sel(#, 0@i32)", "UnprovenConstraint_Kd", "UnsatisfiedConstraint_Kd")]
    [InlineData("reference", "    let f: (Bx<ref{#}/i32>) -> i32 = boxed", "AmbiguousBinding_Kd", "AmbiguousBinding_Kd")]
    [InlineData("and-literal", "    let z = both(#, 1)", "AmbiguousBinding_Kd", "AmbiguousBinding_Kd")]
    [InlineData("and", "    let z = both(#, 1@i32)", "", "")]
    [InlineData("and-receiver", "    var n = 0\n    let c = func [var n] (k: i64) -> Never\n        n = 1\n        $abort(\"c\")\n    let z = held(#, c@move)", "", "")]
    [InlineData("or", "    let z = either(#)", "", "")]
    [InlineData("better", "    let z = plain(Bx.init(#))", "", "")]
    public void AClauseThatOriginsAloneRefuteDropsNoCandidate(string form, string use, string atLocal, string atStatic)
    {
        const string Head = "func id<T>(x: T) -> T => x@move\ncontract Mark\nstruct Cp<T>\n    Self is Copy when T is Copy, T is Owned\n    Self is Mark when T is Owned\n    public let v: T\n" +
            "    public init(v: T) => self.v = v@move\nstruct Bx<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct M\n    public init() => ()\n" +
            "    public func sel<T, K>(self: ref/Self, t: T, k: K) -> i32\n        T is not Owned\n        return 1\n    public func sel<T>(self: ref/Self, t: T, k: i32, d: i32 = 0) -> i32 => 2\n" +
            "internal group One\n    internal func sel<T>(t: T) -> i32\n        T is not Owned\n        return 1\ninternal group Two\n    internal func sel<T>(t: T, d: i32 = 0) -> i32 => 2\n" +
            "internal group One\n    internal func mark<T>(t: T) -> i32\n        T is not Mark\n        return 1\ninternal group Two\n    internal func mark<T>(t: T, d: i32 = 0) -> i32 => 2\n" +
            "internal group One\n    internal func copy<T>(t: T) -> i32\n        T is not Copy\n        return 1\ninternal group Two\n    internal func copy<T>(t: T, d: i32 = 0) -> i32 => 2\n" +
            "internal group One\n    internal func both<T, U>(t: T, u: U) -> i32\n        T is not Owned\n        U is not Copy\n        return 1\ninternal group Two\n    internal func both<T, U>(t: T, u: U, d: i32 = 0) -> i32 => 2\n" +
            "func held<T, S, F>(t: T, g: F) -> i32\n    T is not Owned\n    F is Callable<(i64) -> S>\n    return 1\nfunc held<T, F>(t: T, g: F, d: i32 = 0) -> i32 => 2\n" +
            "internal group One\n    internal func either<T>(t: T) -> i32\n        T is not (Owned or Copy)\n        return 1\ninternal group Two\n    internal func either<T>(t: T, d: i32 = 0) -> i32 => 2\n" +
            "func boxed<T>(t: Bx<T>) -> i32\n    T is not Owned\n    return 1\nfunc boxed<T>(t: Bx<ref{origin q}/T>) -> i32 => 2\n" +
            "func plain<T>(t: Bx<T>) -> i32\n    T is not Owned\n    return 1\nfunc plain(t: Bx<ref{origin q}/i32>) -> i32 => 2\n" +
            "func use(p: ref{static}/i32, b: ref{origin b1}/i32, m: ref/M)\n    var v = p\n";
        foreach (var (region, let) in new[] { ("v", string.Empty), ("t", "    let t = id(v)\n"), ("t", "    let t = two(p, .Some(v))\n") })
        {
            var asked = Head + let + use.Replace("#", region) + "\n    v = ";
            CompilationTestHelper.AssertRecordsAtLines(form, "alias One\nalias Two\n" + TwoFrom + asked + "b\n" + Main, At(atLocal));
            CompilationTestHelper.AssertRecordsAtLines(form + "-v", "alias One\nalias Two\n" + TwoFrom + asked + "p\n" + Main, At(atStatic));
            string At(string code) => code.Length == 0 ? string.Empty : code + ": " + use.Replace("#", region).Trim();
        }
    }

    // SPEC 8.3.3, 10.4, 13.5.3, 4.7.1, 15.3.6 (PLAN G2331): v's bounds so far answer only a question that is asked again once the body is bound
    // (QuerySite.Owing). Each of these is asked once: the Copy of a temporary by a fill and by `@copy`, an exclusive index, a nested call tried
    // at an outer candidate's parameter, whose dropped clause would drop that candidate, and an inferred construction's second selection at its
    // fixed Type (SPEC 10.8.1), whose dropped constructor would make the first the only one. None is accepted before a later `v = b`, over v's region or
    // over a call's value that is that region in one Semantics case alone.
    [Theory]
    [InlineData("fill", "    let a = [2 of Cp<ref{#}/i32>.init(#)]\n", "InvalidConstraint_Kd: let a = [2 of Cp<ref{#}/i32>.init(#)]")]
    [InlineData("copy", "    let a = Cp<ref{#}/i32>.init(#)@copy\n", "NonCopyOperand_Kd: let a = Cp<ref{#}/i32>.init(#)@copy")]
    [InlineData("index", "    var o = Ix<ref{#}/i32>.init(#)\n    o[0] = 1\n", "SharedPathAccess_Kd: o[0] = 1")]
    [InlineData("nested", "    let a = out(mk(#))\n", "AmbiguousBinding_Kd: let a = out(mk(#))")]
    [InlineData("fixed-binding", "    let a = V.init(x, y, #)\n", "ConstructorSelectionChanged_Kd: let a = V.init(x, y, #)")]
    public void AQuestionAskedOnceTakesNoAnswerByTheBoundsSoFar(string form, string use, string record)
    {
        const string Head = "alias One\nalias Two\nalias Three\nstruct Cp<T>\n    Self is Copy when T is Copy, T is Owned\n    let v: T\n    public init(v: T) => self.v = v@move\n" +
            "struct Ix<T>\n    Self is Indexable<i32>\n    associate Element is i32\n    Self is UniqIndexable<i32> when T is Owned\n    let v: T\n    var n: i32\n" +
            "    public init(v: T)\n        self.v = v@move\n        self.n = 0\n    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.n@uniq\n" +
            "struct A\n    public init() => ()\nstruct B\n    public init() => ()\nstruct C\n    public init() => ()\n" +
            "internal group One\n    internal func mk<T>(t: T) -> A\n        T is not Owned\n        return A.init()\ninternal group Two\n    internal func mk<T>(t: T, d: i32 = 0) -> B => B.init()\ninternal group Three\n    internal func mk<T>(t: T, d: bool = true) -> C => C.init()\n" +
            "func out(x: A) -> i32 => 1\nfunc out(x: B) -> i32 => 2\n" +
            "struct V<T, S>\n    public let k: i32\n    public init(x: ref/i32, y: ref/T, s: S)\n        self.k = 0\n    public init(x: ref/T, y: ref/T, s: S)\n        S is not Owned\n        self.k = 1\n" +
            G5;
        const string Inputs = "p: ref{static}/i32, b: ref{origin b1}/i32, x: ref/ref{origin w}/i32, y: ref/i32";
        foreach (var (region, user) in new[] { ("v", $"func use({Inputs})\n    var v = p\n"), ("t", $"func use<s/T>({Inputs}, z: s{{origin a}}/i32)\n    s is owner or ref\n    a outlives static\n    var v = p\n    let t = g5<s/i32>(.Some(v), z@move)\n") })
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {region}", Head + user + use.Replace("#", region) + "    v = b\n" + Main, record.Replace("#", region));
        }
    }

    // SPEC 3.5, 13.5.3, 8.3.3 (PLAN G2331): the Copy of a Place by the same two forms and by a Consuming call is judged again by its acquisition.
    [Theory]
    [InlineData("fill", "    let a = [2 of w]\n")]
    [InlineData("copy", "    let a = w@copy\n")]
    [InlineData("callee", "    let h = func [w@move] () -> i32 => take(w@move)\n    let a = h()\n")]
    public void ACopyOfAPlaceIsJudgedAgainOnceTheBodyIsBound(string form, string use)
    {
        const string Head = "struct Cp<T>\n    Self is Copy when T is Copy, T is Owned\n    let v: T\n    public init(v: T) => self.v = v@move\nfunc take<T>(t: T) -> i32 => 1\n" +
            "func use(p: ref{static}/i32, b: ref{origin b1}/i32)\n    var v = p\n    let w = Cp<ref{v}/i32>.init(v)\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Head + use + "    v = b\n" + Main, "TransferRequired_Kd: " + use.TrimEnd()[(use.TrimEnd().LastIndexOf('\n') + 1)..].Trim());
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", Head + use + "    v = p\n" + Main, string.Empty);
    }

    // SPEC 8.6.1, 14.6.2, 8.3.3 (PLAN G2990): a loop's entry is its Subject's by a conformance conditional on Owned over v's region: a later `v = b`
    // refuses the loop.
    [Theory]
    [InlineData("v")]
    [InlineData("two(p, .Some(v))")]
    public void ALoopsConformanceIsJudgedAgainOnceTheBodyIsBound(string value)
    {
        const string Head = TwoFrom + "struct Counter\n    Self is Iterator\n    associate Iterator.Item is i32\n    var n: i32 = 0\n    public init() => ()\n" +
            "    public func next(self: uniq/Self) -> Option<i32>\n        require self.n < 3 else => return .None\n        self.n += 1\n        return .Some(self.n)\n" +
            "struct Bag<T>\n    let value: T\n    Self is IntoIterable when T is Owned\n        associate IntoIterable.IteratorType is Counter\n" +
            "        public func intoIterator(self: Self) -> Counter => Counter.init()\n    public init(value: T) => self.value = value@move\n" +
            "func use(p: ref{static}/i32, b: ref{origin b1}/i32)\n    var v = p\n    let g = Bag.init(";
        const string Loop = ")\n    for n in g@move\n        let k = n\n    v = ";
        CompilationTestHelper.AssertRecordsAtLines("i", Head + value + Loop + "b\n" + Main, "UnprovenConstraint_Kd: for n in g@move");
        CompilationTestHelper.AssertRecordsAtLines("v", Head + value + Loop + "p\n" + Main, string.Empty);
    }

    // SPEC 8.5, 15.2.3 (PLAN G2990): a declaration's own conformance, first asked inside a function's body, is judged in the declaration's scope.
    [Fact]
    public void ADeclarationsConformanceAskedInABodyIsJudgedInItsOwnScope()
    {
        const string Asked = "contract C\n    associate Item is Owned\nfunc need<T>(t: T) -> i32\n    T is C\n    return 1\nfunc use(p: ref{static}/i32)\n    let z = need(S.init(p))\n";
        const string Declared = "struct S {origin a}\n    Self is C\n    associate C.Item is ref{a}/i32\n    let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n";
        CompilationTestHelper.AssertRecordsAtLines("item", Asked + Declared + Main, "UnprovenConstraint_Kd: Self is C");
    }

    // SPEC 8.5, 8.7.3, 15.2.3 (PLAN G3482): so is what a Field's Type requires, asked by Owned over the struct in a function's body; it ended in an internal error.
    [Theory]
    [InlineData("static", "i32 = own(x)", "")]
    [InlineData("static", "string = put(x)", "")]
    [InlineData("a", "i32 = own(x)", "UnprovenConstraint_Kd: let text: Hold<ref{a}/i32> | UnprovenConstraint_Kd: public init(text: Hold<ref{a}/i32>, r: ref{a}/i32)")]
    public void WhatAFieldsTypeRequiresIsJudgedInTheDeclarationsScope(string origin, string use, string expected)
    {
        var hold = $"Hold<ref{{{origin}}}/i32>";
        var types = "struct Hold<T>\n    T is Owned\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
            $"struct Label {{origin a}}\n    let text: {hold}\n    let r: ref{{a}}/i32\n    public init(text: {hold}, r: ref{{a}}/i32)\n        self.text = text@move\n        self.r = r\n";
        var functions = "func own<T>(x: ref/T) -> i32\n    T is Owned\n    return 1\ninternal group One\n    internal func put<T>(x: ref/T) -> i32\n        T is not Owned\n        return 1\ninternal group Two\n    internal func put<T>(x: ref/T, tag: i32 = 0) -> string => \"two\"\n" +
            $"func host(x: ref{{static}}/Label)\n    let r: {use}\n";
        CompilationTestHelper.AssertRecordsAtLines(origin + use, "alias One\nalias Two\n" + types + functions + Main, expected);
    }

    // SPEC 15.3.6 ("read as the value the call fixed, also where that value is only what it is read as without a candidate"), 15.6.5 (PLAN G3167): x0's one bound is
    // q, the region of a `let` local without a candidate, so h is q and what a Closure takes at h and gives at q keeps y: a captured slot, a struct, a `var`, a
    // Closure in the Closure; raw: so is the region of a `let` over a raw Place's shared borrow. Each is refused where the value leaves and valid with `y outlives z`; the capture rows were accepted, but for `clause`, and a Closure's
    // own input at h was refused also with that relation.
    [Theory]
    [InlineData("clause", WaitsOneClause, WaitsCapture, "return d()")]
    [InlineData("clauses", WaitsClauses, WaitsCapture, "return d()")]
    [InlineData("type", WaitsType, WaitsCapture, "return d()")]
    [InlineData("layer", WaitsLayer, WaitsCapture, "return d()")]
    [InlineData("struct", WaitsClauses, "    let g: D{h} = D.init(wy)\n    let d = func [g@move] () -> ref{q}/i32 => g.v\n    return .Some(d())\n", "return .Some(d())")]
    [InlineData("var", WaitsClauses, "    var g: Option<ref{h}/i32> = .None\n    g = .Some(wy)\n    let d = func [g] () -> Option<ref{q}/i32> => g\n    return d()\n", "return d()")]
    [InlineData("nested", WaitsClauses, "    let g: Option<ref{h}/i32> = .Some(wy)\n    let d = func [g] () -> Option<ref{q}/i32>\n        let i = func [g] () -> Option<ref{q}/i32> => g\n        return i()\n    return d()\n", "return d()")]
    [InlineData("raw", WaitsRaw, "        let g: Option<ref{h}/i32> = .Some(wy)\n        let d = func [g] () -> Option<ref{u}/i32> => g\n        return d()\n", "return d()")]
    [InlineData("input-clauses", WaitsClauses, WaitsInput, "return d(.Some(wy))")]
    [InlineData("input-type", WaitsType, WaitsInput, "return d(.Some(wy))")]
    [InlineData("input-layer", WaitsLayer, WaitsInput, "return d(.Some(wy))")]
    [InlineData("input-raw", WaitsRaw, "        let d = func [] (g: Option<ref{h}/i32>) -> Option<ref{u}/i32> => g\n        return d(.Some(wy))\n", "return d(.Some(wy))")]
    public void ACallsRegionBoundedByARegionWithoutACandidateIsThatRegion(string form, string head, string body, string refused)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, head.Replace("#", string.Empty, StringComparison.Ordinal) + body + Main, "UnprovenOriginRelation_Kd: " + refused);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", head.Replace("#", "    y outlives z\n", StringComparison.Ordinal) + body + Main, string.Empty);
    }

    // SPEC 15.3.6 ("a bound that is another variable stays that variable, whose own candidate is read in turn"), 8.15.2 (PLAN G3167): x0's one bound is q, the region of a
    // `let` local that has `a` where s is a borrow and no candidate where it is `owner`; h is q in each case, so wy at h needs `y outlives a` for the one and, as d() gives
    // it at z, `y outlives z` for the other. Each row gives one of the two, was accepted, and is valid with both.
    [Theory]
    [InlineData("ref-slot", WaitsCaseSlot, "z", "let g: Option<ref{h}/i32> = .Some(wy)")]
    [InlineData("ref-call", WaitsCaseCall, "z", "let g: Option<ref{h}/i32> = .Some(wy)")]
    [InlineData("owner-slot", WaitsCaseSlot, "a", "return d()")]
    [InlineData("owner-call", WaitsCaseCall, "a", "return d()")]
    public void ACallsRegionBoundedByARegionWithAValueInSomeCasesIsReadInEach(string form, string slot, string given, string refused)
    {
        var tail = slot + WaitsCaseUse + WaitsCapture + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, WaitsCase.Replace("#", "    y outlives " + given + "\n", StringComparison.Ordinal) + tail, "UnprovenOriginRelation_Kd: " + refused);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", WaitsCase.Replace("#", "    y outlives a\n    y outlives z\n", StringComparison.Ordinal) + tail, string.Empty);
    }

    // SPEC 15.6.5 ("read as the value the call fixed"), 8.15.2: x0 is bounded by q and by z, and q has entries of their own cases: where s is a borrow a region without a
    // candidate, where t is one o, neither in the last case (two-form); a where s is a borrow, e0's region where it is not (form-mix). What h holds leaves at z in each of
    // them, so it needs that relation of o, of a. The rows guard the walk of a call's sources; labels: the author's.
    [Theory]
    [InlineData("two-form", "s/T, t/U>(v: Option<s{origin a0}/T>, vo: t{a0}/U", "    s is owner or ref\n    t is owner or ref\n", "s/T, t/U>(wo: t{origin o}/i32", "o", "    let e0: Option<s/i32> = .None\n    let b: Option<D{origin q}> = mk(e0@move, wo@move)\n")]
    [InlineData("form-mix", "s/T>(v: s{origin a0}/T, vo: Option<ref{a0}/i32>", "    s is owner or ref\n", "s/T>(wv: s{origin a}/i32", "a", "    let e0: Option<ref/i32> = .None\n    let b: Option<D{origin q}> = mk(wv@move, e0)\n")]
    public void ACallsRegionBoundedByARegionWithEntriesOfTheirOwnCasesReadsEach(string form, string made, string kinds, string inputs, string source, string slot)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, Program(string.Empty), "UnprovenOriginRelation_Kd: let d = func [g] () -> Option<ref{z}/i32> => g");
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", Program($"    {source} outlives z\n"), string.Empty);

        string Program(string stated) => Waits + $"func mk<{made}) -> Option<D{{origin q0}}>\n{kinds}    a0 outlives q0\n    return .None\n" +
            "func pick2(we: Option<ref{origin a0}/i32>, wn: Option<ref{a0}/i32>, wm: Option<ref{origin m0}/i32>) -> (i32, Option<D{origin x0}>)\n    a0 outlives m0\n    m0 outlives x0\n    return (0, .None)\n" +
            $"func f<{inputs}, wz: ref{{origin z}}/i32) -> Option<ref{{z}}/i32>\n{kinds}{stated}{slot}    let e: Option<ref{{q}}/i32> = .None\n    let t9 = pick2(e, .Some(wz), .None)\n" +
            "    let t: Option<D{origin h}> = t9.1@move\n    let g: Option<ref{h}/i32> = .None\n    let d = func [g] () -> Option<ref{z}/i32> => g\n    return d()\n" + Main;
    }

    // SPEC 15.3.6, 8.15.2, 15.6.4 step 3: a call's region takes its candidate in each case from that case's bounds, and from the side its positions choose there.
    [Theory]
    // "an invariant one uses its upper bounds for the covariant candidate, else its lower bounds for the contravariant candidate": where s is an owner, e gives x0 nothing and it is c, by hc.
    // Labels, blind: .88 / .93, .85 / .78, .86 / .82 (1225-m-rc, -rv).
    [InlineData("low-v", Waits + PickMixed + LowCaller, "    y outlives c\n", "")]
    [InlineData("low-i", Waits + PickMixed + LowCaller, "", "UnprovenOriginRelation_Kd: let g: Option<ref{t}/i32> = .Some(wy)")]
    [InlineData("next-v", Waits + PickNewest + NoneAtQ + "    let t = pick(wa@move, e, hc@move)\n" + ReadNewest, "    c outlives r\n", "")]
    [InlineData("next-i", Waits + PickNewest + NoneAtQ + "    let t = pick(wa@move, e, hc@move)\n" + ReadNewest, "", "UnprovenOriginRelation_Kd: let u: Option<ref{r}/i32> = .Some(best)")]
    [InlineData("closure-v", Waits + Takes + "func pick<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/i32>) -> ref{x0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + FirstOfTwo + "    let t = pick(wa2@move, n)\n" + GivesAtT, "", "")]
    [InlineData("closure-i", Waits + PickMixed + FirstOfTwo + "    let t = pick(wa2@move, n, hc@move)\n" + GivesAtT, "", "UnprovenOriginRelation_Kd: let g = func [n] () -> Option<ref{t}/i32> => n")]
    // "a relation of its result's destination or of a later use giving them none": v's `t outlives c` is no bound of x0, which has none where s is an owner. Labels, blind: .85, .86 (1225-m-rc).
    [InlineData("later-v", Waits + PickNewest + NoneAtQ + "    let m: C{origin n} = C.init()\n    let t = pick(wa@move, e, m@move)\n    let v: Option<ref{c}/i32> = .Some(t)\n" + ReadNewest, "", "")]
    [InlineData("later-stated-v", Waits + PickNewest + NoneAtQ + "    let m: C{origin n} = C.init()\n    let t = pick(wa@move, e, m@move)\n    let v: Option<ref{c}/i32> = .Some(t)\n" + ReadNewest, "    c outlives r\n", "")]
    // "using only bounds of that row's kind": s stands at a contravariant position alone, and `p outlives a`, D's own or a clause of g, is an upper bound: it gives nothing, and s is the argument's a (eA, kA), or has no candidate.
    // Labels, blind: .90 / .83 (f-1225do), .85, .88 / .90 (f-1225dp).
    [InlineData("premise-v", "struct D {origin p, origin a}\n    p outlives a\n    public let x: ref{p}/i32\n    public let call: Option<(ref{a}/i32) -> i32>\nfunc g(d: ref/D{a: origin s}) -> Option<ref{s}/i32> => .None\nfunc f(d: D{p: origin eP, a: origin eA}) -> i32\n#    let t = g(d@ref)\n    let u: Option<ref{eP}/i32> = t\n    return 0\n", "    eA outlives eP\n", "")]
    [InlineData("premise-i", "struct D {origin p, origin a}\n    p outlives a\n    public let x: ref{p}/i32\n    public let call: Option<(ref{a}/i32) -> i32>\nfunc g(d: ref/D{a: origin s}) -> Option<ref{s}/i32> => .None\nfunc f(d: D{p: origin eP, a: origin eA}) -> i32\n#    let t = g(d@ref)\n    let u: Option<ref{eP}/i32> = t\n    return 0\n", "    eP outlives eA\n", "UnprovenOriginRelation_Kd: let u: Option<ref{eP}/i32> = t")]
    [InlineData("clause-v", ClauseAlone + "func mk(x: ref{origin p}/i32) -> D{p: origin r}\n    p outlives r\n    return $abort(\"no\")\nfunc f(x: ref{origin p}/i32) -> i32\n    let d = mk(x)\n    let t = g(d@ref)\n    let u: Option<ref{p}/i32> = t\n    return 0\n", "", "")]
    [InlineData("clause-read-v", ClauseAlone + "func f(x: ref{origin p}/i32, d: D{p: origin kP, a: origin kA}) -> i32\n    kP outlives kA\n#    let t = g(d@ref)\n    let c = func [t@move] () -> Option<ref{p}/i32> => t@move\n    return 0\n", "    kA outlives p\n", "")]
    [InlineData("clause-read-i", ClauseAlone + "func f(x: ref{origin p}/i32, d: D{p: origin kP, a: origin kA}) -> i32\n    kP outlives kA\n#    let t = g(d@ref)\n    let c = func [t@move] () -> Option<ref{p}/i32> => t@move\n    return 0\n", "", "UnprovenOriginRelation_Kd: let c = func [t@move] () -> Option<ref{p}/i32> => t@move")]
    // "a variable at no covariant or contravariant position takes the covariant candidate, else the contravariant candidate": the result alone names b, whose lower bound is a fixed Origin, a waiting argument's
    // region, that through another of the result's, or one of some cases; result-above has an upper bound in one case; result-none has two lower bounds without an order and no candidate.
    // Labels, blind: .75, .78, .87, .82, .88 / .86, .90, .86 / .77, .86 / .77, .84, .87 (1225-m-qo, -qv, f-1225dp, -dr).
    [InlineData("result-i", LowOfK + "func f(w: ref/i32, x: ref/i32) -> i32\n    let r = low(x)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-typed-i", LowOfK + "func f(w: ref/i32, x: ref/i32) -> i32\n    let r: C = low(x)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-if-i", LowOfK + "func f(w: ref/i32, x: ref/i32, y: ref/i32, c: bool) -> i32\n    x outlives w\n    let r = low(if c => x else => y)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-waits-i", LowOfE + "    let r = low(if c => a@move else => b@move)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-waits-typed-v", LowOfE + "    let r: C = low(if c => a@move else => b@move)\n" + ReadsR, "    p outlives w\n", "")]
    [InlineData("result-waits-typed-i", LowOfE + "    let r: C = low(if c => a@move else => b@move)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-waits-two-i", Takes + "struct Two {origin s, origin t}\n    public let c1: Option<(ref{s}/i32) -> i32>\n    public let c2: Option<(ref{t}/i32) -> i32>\nfunc low(e: C{origin m}) -> Two{s: origin bS, t: origin bT}\n    bS outlives bT\n    bT outlives m\n    return $abort(\"no\")\nfunc f(a: C{origin p}, b: C{origin q}, w: ref/i32, c: bool) -> i32\n    p outlives q\n    let r = low(if c => a@move else => b@move)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-case-v", Takes + "func low<s2/U>(v: s2{origin k}/U) -> C{origin b}\n    s2 is owner or ref\n    b outlives k\n    return C.init()\nfunc f<s/T>(a: s{origin x}/i32, w: ref/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(a@move)\n" + ReadsR, "    x outlives w\n", "")]
    [InlineData("result-case-i", Takes + "func low<s2/U>(v: s2{origin k}/U) -> C{origin b}\n    s2 is owner or ref\n    b outlives k\n    return C.init()\nfunc f<s/T>(a: s{origin x}/i32, w: ref/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(a@move)\n" + ReadsR, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-cases-v", Takes + "func low<s2/U>(v: s2{origin k}/U, u: ref{k}/i32) -> C{origin b}\n    s2 is owner or ref\n    b outlives k\n    return C.init()\n" + LowOfTwo, "    y outlives w\n    x outlives w\n", "")]
    [InlineData("result-cases-i", Takes + "func low<s2/U>(v: s2{origin k}/U, u: ref{k}/i32) -> C{origin b}\n    s2 is owner or ref\n    b outlives k\n    return C.init()\n" + LowOfTwo, "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("result-above-v", Takes + "func low<s2/U>(v: s2{origin k}/U, u: ref{origin j}/i32) -> C{origin b}\n    s2 is owner or ref\n    k outlives b\n    b outlives j\n    return C.init()\n" + LowOfTwo, "    x outlives y\n    x outlives w\n    y outlives w\n", "")]
    [InlineData("result-none-v", Takes + "func pick2(a: C{origin m}, b: C{m}) -> C{m} => $abort(\"no\")\nfunc fits(c: ref/C{origin k}, w: ref{k}/i32) -> i32 => 0\nfunc f(a: C{origin p}, b: C{origin q}, w: ref{origin w0}/i32) -> i32\n    w0 outlives p\n    w0 outlives q\n    let r = pick2(a@move, b@move)\n    let n = fits(r@ref, w)\n    return 0\n", "", "")]
    // "every fixed Origin ... that the body's relations lead to from it through the inner nodes of a chain": m0 leads through x0 and a0 to c. Labels, blind: .82 / .77 (1225-m-rv).
    [InlineData("inner-v", RingLow + "func f(hc: C{origin c}, wb: ref{origin b}/i32, wo: ref{origin o}/i32, wy: ref{origin y}/i32) -> i32\n    y outlives c\n    b outlives c\n    let t = ring(hc@move, wb)\n    let u = two(t, wo)\n    let g: Option<ref{u}/i32> = .Some(wy)\n    return 0\n", "", "")]
    [InlineData("inner-i", RingLow + "func f(hc: C{origin c}, wb: ref{origin b}/i32, wo: ref{origin o}/i32, k: Option<ref{origin r}/i32>) -> i32\n    b outlives c\n    o outlives r\n    let t = ring(hc@move, wb)\n    let u = two(t, wo)\n    let g: Option<ref{r}/i32> = .Some(u)\n    return 0\n", "", "UnprovenOriginRelation_Kd: let g: Option<ref{r}/i32> = .Some(u)")]
    public void ACallsRegionTakesTheSideOfItsPositionsInEachCase(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // SPEC 15.3.6, 8.15.2: where the pair is no borrow, x0 stands at an invariant place and its one upper bound is the region of the `var` b0, which later statements bound: the call fixes no value
    // there, and what reads t in that case reads x0's bounds. So a later source of b0 needs to outlive c (later-source), and t reaches r through c alone (no-source: x0 is c, solved at the
    // body's end over what the call recorded, which r is not among).
    [Theory]
    [InlineData("later-source-v", "wq: ref{origin q}/V, ", "    c outlives r\n    q outlives c\n", "    b0 = .Some(wq)\n", "")]
    [InlineData("later-source-i", "wq: ref{origin q}/V, ", "    c outlives r\n", "    b0 = .Some(wq)\n", "UnprovenOriginRelation_Kd: let t = pick(wa@move, e, hc@move) | ...")]
    [InlineData("no-source-i", "", "", "", "UnprovenOriginRelation_Kd: let u: Option<ref{r}/V> = .Some(best)")]
    public void ACaseWhoseValueWaitsForTheBodyIsReadByItsBounds(string form, string input, string stated, string later, string records)
    {
        var program =
            "struct V\n    public var n: i32\n    public init(n: i32) => self.n = n\n    drop => self.n = 91\nstruct C {origin s}\n    public let call: Option<(ref{s}/V) -> i32>\n    public init() => self.call = .None\n" +
            "func pick<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/V>, wd: C{x0}) -> ref{x0}/V\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func newest(own: ref{origin q0}/V, other: ref{q0}/V) -> ref{q0}/V => own\n" +
            $"func f<s/T>(wa: s{{origin a}}/i32, wb: ref{{origin b}}/V, {input}wr: Option<ref{{origin r}}/V>, hc: C{{origin c}}, k: Option<ref{{c}}/s{{a}}/i32>, k2: Option<ref{{r}}/s{{a}}/i32>) -> i32\n" +
            $"    s is owner or ref\n    b outlives r\n{stated}    var b0: Option<ref/V> = .None\n    let e = b0\n    let t = pick(wa@move, e, hc@move)\n{later}    let best = newest(wb, t)\n" +
            "    let u: Option<ref{r}/V> = .Some(best)\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.4.4 ("an Origin that it omits ... is a region of the local"), 15.3.6, 15.6.5: y is a region of t once its declaration ends, and the value that the
    // call fixed before that end names that region: a Closure reads it as x, which outlives z. `x outlives z` and `a outlives z` are what it owes. Label of let, blind: .90 (f-1225dy); the others' are the author's.
    [Theory]
    [InlineData("let", "    let t = " + PicksBoxed + ReadsAtZ)]
    [InlineData("annotated", "    let t: ref/i32 = " + PicksBoxed + ReadsAtZ)]
    [InlineData("var", "    var t = " + PicksBoxed + ReadsAtZ)]
    [InlineData("nested", "    let t = pickc<s/i32>(Option<D>.Some(D.init(pickc<s/i32>(Option<D>.Some(D.init(x)), v, z))), v@move, z)\n" + ReadsAtZ)]
    [InlineData("read-in-turn", "    let t0 = pickc<ref/i32>(Option<D>.Some(D.init(x)), z, z)\n    let t = pickc<s/i32>(Option<D>.Some(D.init(t0)), v@move, z)\n" + ReadsAtZ)]
    public void AValueThatACallFixesInAnInitializerNamesTheLocalsRegion(string form, string body)
    {
        const string Record = "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t";
        foreach (var (given, records) in ((string, string)[])[("    x outlives z\n    a outlives z\n", string.Empty), ("    x outlives z\n", Record), ("    a outlives z\n", Record)])
        {
            CompilationTestHelper.AssertRecordsAtLines(form, BoxedAtB + given + body + Main, records);
        }
    }

    // SPEC 15.3.6, 8.15.2, 15.6.4 step 3: an argument that gives nothing, an inline `.None` (n), names the region all the same, so the region takes the side of its positions in each case.
    [Theory]
    // "a pair layer's outer Origin is a position only in the cases where its binder is a borrow": where s is owner a0 is covariant and reads no lower bound; where s is a borrow c and a have no order.
    // Labels, blind: .85, .85, .84, -, .85, .85 (1225-m-sc, -se); that of at-call is the author's.
    [InlineData("none-v", LowBeside + "    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "", "")]
    [InlineData("none-first-v", "func low<s2/U>(n: Option<ref{origin a0}/i32>, k: Option<K<s2{a0}/U>>, d: C{origin a1}) -> ref{a0}/i32\n    s2 is owner or ref\n    a0 outlives a1\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or ref\n    let r = low<s/i32>(.None, p@move, d@move)\n" + ReadsAtOwnZ, "", "")]
    [InlineData("uniq-v", "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>, d: C{origin a1}) -> ref{a0}/i32\n    s2 is owner or uniq\n    a0 outlives a1\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or uniq\n    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "", "")]
    [InlineData("at-call-v", LowBeside + "    let u: ref{z}/i32 = low<s/i32>(p@move, .None, d@move)\n    return 0\n", "", "")]
    [InlineData("var-v", LowBeside + "    var r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "", "")]
    [InlineData("layer-v", LowBeside + "    let r = low<s/i32>(p@move, .None, d@move)\n    let u: Option<ref{z}/ref{r}/i32> = .None\n    return 0\n", "", "")]
    // "else its lower bounds for the contravariant candidate": where s is ref c is a0's one lower end (ref), or the one that outlives the other (low); where s is owner a is, d's input naming a0 too (contra); where n gives e, that is its value (above).
    // Labels, blind: .92, .93, .86, .92, -, .93 (1225-m-se); those of low and above-v are the author's.
    [InlineData("ref-v", "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>) -> ref{a0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(p@move, .None)\n" + ReadsAtOwnZ, "    c outlives z\n", "")]
    [InlineData("ref-i", "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>) -> ref{a0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(p@move, .None)\n" + ReadsAtOwnZ, "", "UnprovenOriginRelation_Kd: let u: ref{z}/i32 = r")]
    [InlineData("contra-v", "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>, d: C{a0}) -> ref{a0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "    a outlives z\n", "")]
    [InlineData("contra-i", "func low<s2/U>(k: Option<K<s2{origin a0}/U>>, n: Option<ref{a0}/i32>, d: C{a0}) -> ref{a0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, d: C{origin a}, wz: ref{origin z}/i32) -> i32\n    s is owner or ref\n#    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "", "UnprovenOriginRelation_Kd: let u: ref{z}/i32 = r")]
    [InlineData("above-v", LowBeside + "    let r = low<s/i32>(p@move, .Some(we), d@move)\n" + ReadsAtOwnZ, "    e outlives c\n    e outlives a\n    e outlives z\n", "")]
    [InlineData("above-i", LowBeside + "    let r = low<s/i32>(p@move, .Some(we), d@move)\n" + ReadsAtOwnZ, "    e outlives c\n    e outlives z\n", "UnprovenOriginRelation_Kd: let r = low<s/i32>(p@move, .Some(we), d@move)")]
    [InlineData("low-v", LowBeside + "    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "    c outlives a\n    c outlives z\n", "")]
    [InlineData("low-i", LowBeside + "    let r = low<s/i32>(p@move, .None, d@move)\n" + ReadsAtOwnZ, "    c outlives a\n", "UnprovenOriginRelation_Kd: let u: ref{z}/i32 = r")]
    // "a result reverses the bound, so its contravariant positions are covariant": n names b0 at a covariant position, so the result alone gives it no side, and a later use leads through b0 to a, at the call; where
    // s is ref k names b0 at a contravariant one, and it is c (result-low). Label of result, blind: .72 (1225-m-sd); the others' are the author's.
    [InlineData("result-v", ResultAlone + "    let m: Option<ref{r.s}/i32> = .None\n    let u: Option<ref{y}/i32> = m\n    return 0\n", "", "")]
    [InlineData("result-later-v", ResultAlone + GivesLater, "    y outlives a\n", "")]
    [InlineData("result-later-i", ResultAlone + GivesLater, "", "UnprovenOriginRelation_Kd: let r = res(v@move, .None)")]
    [InlineData("result-low-v", "func con<s2/U>(k: Option<K<s2{origin b0}/U>>, n: Option<ref{b0}/i32>) -> I{b0}\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, wy: ref{origin y}/i32) -> i32\n    s is owner or ref\n#    let r = con<s/i32>(p@move, .None)\n" + "    let m: Option<ref{r.s}/i32> = .None\n    let u: Option<ref{y}/i32> = m\n    return 0\n", "    c outlives y\n", "")]
    [InlineData("result-low-i", "func con<s2/U>(k: Option<K<s2{origin b0}/U>>, n: Option<ref{b0}/i32>) -> I{b0}\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc f<s/T>(p: Option<K<s{origin c}/i32>>, wy: ref{origin y}/i32) -> i32\n    s is owner or ref\n#    let r = con<s/i32>(p@move, .None)\n" + "    let m: Option<ref{r.s}/i32> = .None\n    let u: Option<ref{y}/i32> = m\n    return 0\n", "", "UnprovenOriginRelation_Kd: let u: Option<ref{y}/i32> = m")]
    public void AnArgumentThatGivesNothingPlacesTheRegionInEachCase(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, PlacedTypes + program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // SPEC 15.3.6 ("What a bound gives"; "in every case, each relation that names a region still bounds that region's own candidate and must hold"), 15.6.4 step 3: b0 waits for n and a0, whose one lower bound
    // shares b0's reading cycle, gives it nothing, so b0 is q and `a0 outlives b0` asks y outlives q of what the result takes later: beside no waiting part (none), one (waits), one of a0's own (both), one of an
    // Origin between them (chain), and where the two are one variable (one). Label of waits, blind: .80 (1225-m-sd); the others' are the author's.
    [Theory]
    [InlineData("none-v", "func g(x: ref{origin b0}/i32) -> D{origin a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq)\n" + GivesLater, "    y outlives q\n", "")]
    [InlineData("none-i", "func g(x: ref{origin b0}/i32) -> D{origin a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq)\n" + GivesLater, "", "UnprovenOriginRelation_Kd: let r = g(wq)")]
    [InlineData("waits-v", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>) -> D{origin a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None)\n" + GivesLater, "    y outlives q\n", "")]
    [InlineData("waits-i", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>) -> D{origin a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None)\n" + GivesLater, "", "UnprovenOriginRelation_Kd: let r = g(wq, .None)")]
    [InlineData("both-v", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin a0}/i32>) -> D{a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "    y outlives q\n", "")]
    [InlineData("both-i", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin a0}/i32>) -> D{a0}\n    a0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "", "UnprovenOriginRelation_Kd: let r = g(wq, .None, .None)")]
    [InlineData("chain-v", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin c0}/i32>) -> D{origin a0}\n    a0 outlives c0\n    c0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "    y outlives q\n", "")]
    [InlineData("chain-i", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin c0}/i32>) -> D{origin a0}\n    a0 outlives c0\n    c0 outlives b0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "", "UnprovenOriginRelation_Kd: let r = g(wq, .None, .None)")]
    [InlineData("one-v", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin a0}/i32>) -> D{a0}\n    a0 outlives b0\n    b0 outlives a0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "    y outlives q\n", "")]
    [InlineData("one-i", "func g(x: ref{origin b0}/i32, n: Option<ref{b0}/i32>, m: Option<ref{origin a0}/i32>) -> D{a0}\n    a0 outlives b0\n    b0 outlives a0\n    return $abort(\"no\")\nfunc f(wq: ref{origin q}/i32, wy: ref{origin y}/i32) -> i32\n#    let r = g(wq, .None, .None)\n" + GivesLater, "", "UnprovenOriginRelation_Kd: let u: Option<ref{r.s}/i32> = .Some(wy)")]
    public void ACallsRegionThatWaitsKeepsTheRelationOfAnotherWithoutACandidate(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Waits + program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // The same of a value that a declaration within the initializer fixes: m is y of t, x here. Labels of let and call, blind: .93, .91 (b1225eg); the others' are the author's.
    [Theory]
    [InlineData("let", "picko(hy@move, z)", "p")]
    [InlineData("anonymous", "picko(Option<D>.Some(D.init(x)), z)", "p")]
    [InlineData("call", "picko(Option<D>.Some(D.init(x)), z)", "low(Option<D>.Some(D.init(p)))")]
    [InlineData("no-call", "Option<D>.Some(D.init(x))", "p.v")]
    public void AValueThatADeclarationFixesInAnInitializerNamesTheLocalsRegion(string form, string matched, string value)
    {
        const string Program = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc low(p: Option<D{origin h}>) -> ref{h}/i32 => $abort(\"no\")\n" +
            "func picko(p: Option<D{origin h}>, q: ref{origin b}/i32) -> Option<ref{b}/i32>\n    h outlives b\n    return .Some(q)\nfunc f(x: ref/i32, z: ref/i32) -> i32\n";
        var named = form == "let" ? "    let hy: Option<D{origin y}> = .Some(D.init(x))\n" : string.Empty;
        var body = named + $"    let t = match {matched}\n        .Some(let p)\n            let m = {value}\n            yield m\n        .None => z\n" + ReadsAtZ + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, Program + "    x outlives z\n" + body, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, Program + body, "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t");
    }

    // SPEC 8.15.2 ("Cases are never merged"), 15.3.6, 15.6.4 step 3: y, both's h and b1 are one by both's clauses; where s is a borrow that is a, where it is an owner it has no candidate. So y
    // reads the call's region in the one case and the call's region names y in the other: neither value is read in a case where the other's names it back, nor names its own region.
    // read-i and unread-v omit the Origins, which are the local's regions then (15.4.4), one by both's clauses; read-v and later-i name y, which hy's own Type fixes before the call.
    // Labels, blind: .87, .95, .93, .88 (b1225eg); that of before-i is the author's.
    [Theory]
    [InlineData("read-v", InInitializer + "    let k = func [t] () -> ref{y}/i32 => t\n", "")]
    [InlineData("read-i", InInitializerOmitted + "    let k = func [t] () -> ref{z}/i32 => t\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t")]
    [InlineData("unread-v", InInitializerOmitted, "")]
    [InlineData("later-i", InInitializer + "    let e: Option<ref{y}/i32> = .Some(x)\n", "UnprovenOriginRelation_Kd: let e: Option<ref{y}/i32> = .Some(x)")]
    [InlineData("before-i", "    let e: (Option<E{origin y}>, Option<ref{y}/i32>) = (.None, .None)\n    let t = both<s/i32>(e.0@move, e.1, v@move)\n    let k = func [t] () -> ref{z}/i32 => t\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t")]
    public void TwoRegionsThatNameEachOtherInDifferentCasesAreReadInEach(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, OneByClauses + body + "    return 0\n" + Main, records);

    // The same with a pair binder for each call: y is a and the inner call's region where s alone is a borrow, b and the outer one's where r alone is. Each call's region has a value in one of the two
    // alone, a single entry, and names y there: read in the case of the other it is itself. three-*: whether what a region gives is settled asks every case at once.
    // within-*: a call's region names y, whose value names that region in the same case: its value leaves itself out. Labels: the author's.
    // two-i and within-i omit the Origins, which are the local's regions then (15.4.4), one by the callee's clauses; the others name them at locals that are fixed before the call.
    [Theory]
    [InlineData("two-v", "    a outlives b\n", NamesAcross, "y", "")]
    [InlineData("two-i", "    a outlives b\n", AcrossOmitted, "z", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t")]
    [InlineData("two-apart-v", "", NamesAcross, "y", "")]
    [InlineData("within-i", "    a outlives b\n", WithinOmitted, "z", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t")]
    [InlineData("three-i", "    z outlives a\n", NamesInThree, "z", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref{z}/i32 => t | UnprovenOriginRelation_Kd: " + ThreeCalls)]
    public void RegionsThatNameEachOtherUnderTwoPairBindersAreReadInEachCase(string form, string premise, string call, string kept, string records)
    {
        var declared = OneByClauses.Replace("func f<s/T>(x: ref/i32, z: ref/i32, v: s{origin a}/i32)", UnderTwoBinders, StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines(form, declared + "    r is owner or ref\n" + premise + call + $"    let k = func [t] () -> ref{{{kept}}}/i32 => t\n    return 0\n" + Main, records);
    }

    // SPEC 15.3.6 ("so no candidate depends on the order of reading"), 15.4.4: h2's `let` slot holds the first call's region, whose value waits for each later line that bounds h1's region.
    // The second call reads it, so it waits too, wherever that line stands: solved at the call, it took m, which stood there alone. Labels: the author's.
    [Theory]
    [InlineData("before-v", "", Shorter + Longer + TwoCalls, "")]
    [InlineData("between-v", "", Shorter + TwoCalls + Longer, "")]
    [InlineData("after-v", "", TwoCalls + Shorter + Longer, "")]
    [InlineData("stored-v", "", "    h1 = .Some(cm@move)\n" + TwoCalls + "    h1 = .Some(cz@move)\n", "")]
    [InlineData("used-v", "    k0 outlives z\n", Shorter + TwoCalls + Longer + UseOfTheSecond, "")]
    [InlineData("used-i", "    k0 outlives m\n", Shorter + TwoCalls + Longer + UseOfTheSecond, "UnprovenOriginRelation_Kd: let e: Option<ref{x3}/i32> = .Some(kk)")]
    public void ACallThatReadsAWaitingCallsRegionWaitsToo(string form, string premise, string body, string records)
    {
        const string Calls = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc idC(x: ref/Option<C{origin q0}>) -> Option<C{q0}> => .None\n";
        var f = "func f(z: ref/i32, m: ref/i32, cz: C{z}, cm: C{m}, kk: ref{origin k0}/i32) -> i32\n    z outlives m\n" + premise + "    var h1: Option<C{origin x1}> = .None\n" + body + "    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, Calls + f, records);
    }

    // SPEC 15.3.6 ("Where none gives anything, the row decides"), 15.4.4, 15.6.5: lc's slot compares what vc's later line gives, so it is closed at the body's end, and only that close
    // gives pk's x0 its one bound with a value, c (PLAN G3240). Solved before it alone, the call had no value: `c outlives r` was never asked, and a Closure read none.
    // Labels: blind ones for returned and captured (artifacts/units/g3240/design.md), the author's for the others.
    [Theory]
    [InlineData("returned-v", "    c outlives r\n", "    return pk(.None, lc@move)\n", "")]
    [InlineData("returned-i", "", "    return pk(.None, lc@move)\n", "UnprovenOriginRelation_Kd: return pk(.None, lc@move)")]
    [InlineData("captured-v", "    c outlives r\n", "    let t = pk(.None, lc@move)\n    let g = func [t] () -> ref{r}/i32 => t\n    return g()\n", "")]
    [InlineData("captured-i", "", "    let t = pk(.None, lc@move)\n    let g = func [t] () -> ref{r}/i32 => t\n    return g()\n", "UnprovenOriginRelation_Kd: let g = func [t] () -> ref{r}/i32 => t")]
    [InlineData("chain-v", "    c outlives r\n", "    let l2: Option<K{origin m}> = idk(lc@move)\n    let t = pk(.None, idk(l2@move))\n    return t\n", "")]
    [InlineData("chain-i", "", "    let l2: Option<K{origin m}> = idk(lc@move)\n    let t = pk(.None, idk(l2@move))\n    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("nested-i", "", "    func w(k1: K{c}) -> ref{r}/i32\n        var v1: Option<K{origin h1}> = .None\n        let l1: Option<K{origin m1}> = v1@move\n        v1 = .Some(k1@move)\n        return pk(.None, l1@move)\n    return d\n", "UnprovenOriginRelation_Kd: return pk(.None, l1@move)")]
    public void ACallThatWaitsForALetIsSolvedAfterItsClose(string form, string premise, string body, string records)
    {
        var source = "struct K {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func idk(x: Option<K{origin x0}>) -> Option<K{x0}> => x@move\nfunc pk(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> ref{x0}/i32 => $abort(\"none\")\n" +
            "func f(d: ref{origin r}/i32, hc: K{origin c}) -> ref{r}/i32\n" + premise + "    var vc: Option<K{origin h}> = .None\n    let lc: Option<K{origin l}> = vc@move\n    vc = .Some(hc@move)\n" + body + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.3.6 ("an invariant one uses its upper bounds"; "it gives neither itself nor its candidate"), 15.6.4, 8.15.2 (PLAN G3240): the first call's region has one bound that gives, b2's
    // region above it, so at the body's end it is that region, an inner node, and the second call reaches c alone. Left open, it stood in l4 as `(b2.s and x0)`, and the second call
    // had the value `(c and b2.s)`: `c outlives r2` was asked (each -v refused). Labels: blind for let-v (artifacts/units/repairs/nocand/design-review.md), the reader's for the others.
    [Theory]
    [InlineData("direct-v", "    c outlives r\n", "    let t = pk(.None, pkk(b2, .Some(hc@move)))\n", "")]
    [InlineData("direct-i", "", "    let t = pk(.None, pkk(b2, .Some(hc@move)))\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("let-v", "    c outlives r\n", "    let l4 = pkk(b2, .Some(hc@move))\n    let l2: Option<K{origin m}> = l4@move\n    let t = pk(.None, l2@move)\n", "")]
    [InlineData("let-i", "", "    let l4 = pkk(b2, .Some(hc@move))\n    let l2: Option<K{origin m}> = l4@move\n    let t = pk(.None, l2@move)\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("pair-v", "    c outlives r\n", "    let l4 = pg(w@move, b2, .Some(hc@move))\n    let t = pk(.None, l4@move)\n", "")]
    [InlineData("pair-i", "", "    let l4 = pg(w@move, b2, .Some(hc@move))\n    let t = pk(.None, l4@move)\n", "UnprovenOriginRelation_Kd: return t")]
    public void ACallsRegionThatWaitedForAVarIsReadAsThatRegion(string form, string premise, string body, string records)
    {
        var source = "struct K {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func pkk(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> Option<K{x0}> => wd@move\nfunc pk(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> ref{x0}/i32 => $abort(\"none\")\n" +
            "func pg<s2/U>(wa: s2{origin x1}/U, we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> Option<K{x0}>\n    s2 is owner or ref\n    return wd@move\n" +
            "func f<s/T>(w: s{origin z}/i32, d2: ref{origin r2}/i32, hc: K{origin c}, d: ref{origin r}/i32) -> ref{r}/i32\n    s is owner or ref\n    r2 outlives c\n" + premise +
            "    var b2: Option<ref/i32> = .None\n" + body + "    b2 = .Some(d2)\n    return t\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.3.6 ("A lower bound proven to outlive every other lower bound"; "Lower bounds in an executable body"), 15.6.4 (PLAN G3240): the regions of the first two calls have b2's
    // region for their value, an inner node, and pk's x0 reaches through it both c and c2. unordered-v: neither is proven to outlive the other, so x0 has no candidate, and no chain that
    // ends at r starts at a fixed Origin; dev W-690 refuses it, by `c2 outlives r` among others. first-i, second-i: with either order x0 is the longer one, which must
    // outlive r. Labels: blind for unordered-v (artifacts/units/m-blind-1225-m-ww), the coordinator's for the others.
    [Theory]
    [InlineData("unordered-v", "", "")]
    [InlineData("first-i", "    c outlives c2\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("second-i", "    c2 outlives c\n", "UnprovenOriginRelation_Kd: return t")]
    public void ACallReachesTheLowerBoundsBehindARegionThatWaited(string form, string premise, string records)
    {
        var source = "struct K {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func pt(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> (Option<ref{x0}/i32>, Option<K{x0}>) => (we, wd@move)\n" +
            "func pf(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> Option<K{x0}>\n    return wd@move\n" +
            "func pk(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> ref{x0}/i32 => $abort(\"none\")\n" +
            "func f(d: ref{origin r}/i32, d2: ref{origin r2}/i32, hc: K{origin c}, hd: K{origin c2}) -> ref{r}/i32\n    r2 outlives c\n    r2 outlives c2\n" + premise +
            "    var b2: Option<ref/i32> = .None\n    let a = pt(b2, .Some(hc@move))\n    let m = a.0\n    let c = pf(m, .Some(hd@move))\n    let t = pk(.None, c@move)\n" +
            "    b2 = .Some(d2)\n    return t\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5, 8.15.2 (PLAN G3240): l4's call waits for b2 where s is owner, and l2's close has that call's region and c2 as its lower bounds. The close comes first
    // and reads through the region to vc's c, so m is the stronger of c and c2; solved first, the call was b2's region there, which gives the close no order, and m was c2 (ordered-v
    // refused). free-i: neither outlives the other, so m has no candidate and a Closure proves nothing of it. Labels: the reviewer's (artifacts/units/g3240/review.md).
    [Theory]
    [InlineData("ordered-v", "    c outlives c2\n    c outlives r\n", "    return t\n", "")]
    [InlineData("ordered-i", "    c outlives c2\n", "    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("free-i", "    c2 outlives r\n", "    let g = func [t] () -> ref{r}/i32 => t\n    return g()\n", "UnprovenOriginRelation_Kd: let g = func [t] () -> ref{r}/i32 => t")]
    public void ACloseReadsACallThatWaitsByWhatItRecorded(string form, string premises, string end, string records)
    {
        var source = "struct K {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
            "func pg<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/i32>, wd: Option<K{x0}>) -> Option<K{x0}>\n    s2 is owner or ref\n    return wd@move\n" +
            "func pk(we: Option<ref{origin x0}/i32>, wd: Option<K{x0}>) -> ref{x0}/i32 => $abort(\"none\")\n" +
            "func f<s/T>(w: s{origin z}/i32, n: bool, d: ref{origin r}/i32, d2: ref{origin r2}/i32, hc: K{origin c}, hd: K{origin c2}) -> ref{r}/i32\n    s is owner or ref\n    z outlives c\n" +
            "    z outlives c2\n    z outlives r\n    r2 outlives c\n    r2 outlives c2\n    r2 outlives r\n" + premises +
            "    var b2: Option<ref/i32> = .None\n    var vc: Option<K{origin h}> = .None\n    let l4 = pg(w@move, b2, vc@move)\n    let l2: Option<K{origin m}> = if n => l4@move else => .Some(hd@move)\n" +
            "    let t = pk(.None, l2@move)\n    vc = .Some(hc@move)\n    b2 = .Some(d2)\n" + end + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.6.5 ("a relation on the Origin so obtained"), 15.3.6 (PLAN G3234): checked's call waits, as what `kept` gives is complete with the body alone, and its region is then kept's. So
    // `next`, put at the result's Origin meanwhile, bounds kept's region, and a Closure reads (best and next). With that bound dropped, kept-line-i ran and printed the text of a later string.
    [Theory]
    [InlineData("kept-line-v", "    q outlives c\n", "    let answer = func [kept] () -> ref{c}/string => kept\n    return answer()\n", "")]
    [InlineData("kept-line-i", "", "    let answer = func [kept] () -> ref{c}/string => kept\n    return answer()\n", "UnprovenOriginRelation_Kd: let answer = func [kept] () -> ref{c}/string => kept")]
    [InlineData("kept-line-direct-i", "", "    return kept\n", "UnprovenOriginRelation_Kd: return kept")]
    public void AClosureReadsWhatWasPutAtTheResultOfACallThatWaited(string form, string premise, string end, string records)
    {
        var source = "struct Rule {origin s}\n    public let skips: Option<(ref{s}/string) -> bool>\n    public init(skips: Option<(ref{s}/string) -> bool>) => self.skips = skips@move\n" +
            "func size(line: ref/string) -> isize => Text.utf8(line).length\nfunc checked(line: ref{origin a}/string, rule: Rule{a}) -> ref{a}/string => line\n" +
            "func longest(best: ref{origin c}/string, next: ref{origin q}/string, rule: Rule{origin b}) -> ref{c}/string\n    c outlives b\n    q outlives b\n" + premise +
            "    var kept = best\n    let seen = checked(kept, rule@move)\n    let other: ref{seen}/string = next\n    if size(other) > size(seen) => kept = other\n" + end + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // The same rule by an oracle of its own: a call that waits (w: beside a value that holds a function) answers as the plain call of the same contract (n). clo-set-n-i ran and gave back a
    // dead local. meet: the relation names a meet with the call's region, which is y's region alone in the end; two: the meet of two calls that wait; hook: the relation comes from a
    // contravariant place; behind: it stands behind the Closure (15.6.5: "Statements after the nested body count for a candidate"). Each -v differs by `q outlives w` alone.
    [Theory]
    [InlineData("clo-set-n-i", "w(y, p@move)", "    let k: ref{r}/i32 = q0\n    y = k\n#")]
    [InlineData("let", "w(y, p@move)", "    let k: ref{r}/i32 = q0\n#")]
    [InlineData("let-n", "n(y)", "    let k: ref{r}/i32 = q0\n#")]
    [InlineData("meet", "w(y, p@move)", "    let k: ref{r and y}/i32 = q0\n#")]
    [InlineData("meet-n", "n(y)", "    let k: ref{r and y}/i32 = q0\n#")]
    [InlineData("two", "w(y, p@move)", "    let r2 = w(y, p2@move)\n    let k: ref{r and r2}/i32 = q0\n#")]
    [InlineData("hook", "h(y, p@move)", "    let k: C{q} = r@move\n#")]
    [InlineData("hook-n", "hn(y)", "    let k: C{q} = r@move\n#")]
    [InlineData("behind", "w(y, p@move)", "#    let k: ref{r}/i32 = q0\n")]
    public void ACallThatWaitsHandsALaterBoundOnAsAPlainCallDoes(string form, string call, string body)
    {
        const string Read = "    let g = func [y] () -> ref{w}/i32 => y\n";
        foreach (var (premise, records) in new[] { ("    q outlives w\n", string.Empty), (string.Empty, "UnprovenOriginRelation_Kd: let g = func [y] () -> ref{w}/i32 => y") })
        {
            var source = "struct C {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
                "func w(x: ref{origin a}/i32, z: C{a}) -> ref{a}/i32 => x\nfunc n(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc h(x: ref{origin a}/i32, z: C{a}) -> C{a} => z@move\n" +
                "func hn(x: ref{origin a}/i32) -> C{a} => C.init(.None)\nfunc f(v0: ref{origin c}/i32, p: C{origin b}, p2: C{b}, q0: ref{origin q}/i32, w0: ref{origin w}/i32) -> ref{w}/i32\n" +
                "    c outlives b\n    q outlives b\n    c outlives w\n" + premise + "    var y = v0\n    let r = " + call + "\n" + body.Replace("#", Read) + "    return g()\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(form, source, records);
        }
    }
}
