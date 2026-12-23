// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The row of a relation between two of a call's own regions (Binding.CallRelationRow; PLAN G2090; SPEC 15.3.6, 15.6.4 step 3, 10.8.1).
public partial class CallOriginRelationTest
{
    // One contract, `a outlives b`, by each way a call states it: the callee's clause, a clause or a borrow layer of its result Type, an Enum's.
    private const string OwnRegions =
        "struct D1 {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: ref/i32 during b\n" +
        "    public init(p: Option<ref/i32 during a>, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n" +
        "struct P1 {a, b}\n    Self is Copy\n    public let p: Option<ref/i32 during a>\n    public let q: ref/i32 during b\n" +
        "    public init(p: Option<ref/i32 during a>, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n" +
        "enum E1 {a, b}\n    Self is Copy\n    origin a outlives b\n    Two(Option<ref/i32 during a>, ref/i32 during b)\n    Wait(Option<ref/i32 during a>, Option<ref/i32 during b>)\n    Nil\n" +
        "struct M0\n    Self is Copy\n    public init() => ()\n    public func pub(self: ref/Self, p: Option<ref/i32 during a1>, q: ref/i32 during b1) -> D1{x}\n" +
        "        origin x.a == a1\n        origin x.b == b1\n        return D1.init(p: p, q: q)\n" +
        "func wr(p: Option<ref/i32 during a1>, q: ref/i32 during b1) -> P1{z}\n    origin a1 outlives b1\n    origin z.a == a1\n    origin z.b == b1\n    return P1.init(p: p, q: q)\n" +
        "func pub(p: Option<ref/i32 during a1>, q: ref/i32 during b1) -> D1{x}\n    origin x.a == a1\n    origin x.b == b1\n    return D1.init(p: p, q: q)\n" +
        "func lay(p: Option<ref/i32 during a>, q: ref/i32 during b) -> (Option<ref/(Option<ref/i32 during a>) during b>, ref/i32 during b)\n    return (.None, q)\n" +
        "func mk(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>) -> Option<ref/i32 during b>\n    origin a outlives b\n    return q\n" +
        "func mks(q: Option<ref/i32 during b>, p: Option<ref/i32 during a>) -> Option<ref/i32 during b>\n    origin a outlives b\n    return q\n";

    // The Types and the empty call of the pair-layer callees below: one that names an Origin, one that relates two and one that equates them.
    private const string PairTypes =
        "struct D {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>) => self.v = v\n" +
        "struct R2 {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n" +
        "struct Q2 {a, b}\n    Self is Copy\n    origin a == b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n" +
        "func none() -> Option<ref/i32 during q> => .None\n";

    // SPEC 15.3.6: a, whose own bound is the region of an earlier `let` without a candidate, takes no part in b's candidate, so b is y however
    // the call states `a outlives b` and however its callee is spelled: -v reads t at y in a nested body, -st stores a Borrow of a local at b
    // (Refuted: b is the fixed y); -i, where a is w, needs `w outlives y` where t is read (`at`: the arm that gives it). Each value or construction form is beside its call twin. A struct
    // construction is PLAN G2090's open half. Labels: blind for written, published, value-written, value-published, waiting and case
    // (`artifacts/units/m-blind-1222b`), the author's for the others.
    [Theory]
    [InlineData("written", "let t = wr(e, y)", "ref/i32", "t.q", "t.b")]
    [InlineData("published", "let t = pub(e, y)", "ref/i32", "t.q", "t.b")]
    [InlineData("layer", "let t = lay(e, y)", "ref/i32", "t.1", null)]
    [InlineData("method", "let h = M0.init()\n    let t = h.pub(e, y)", "ref/i32", "t.q", "t.b")]
    [InlineData("value-written", "let g = wr\n    let t = g(e, y)", "ref/i32", "t.q", "t.b")]
    [InlineData("value-published", "let g = pub\n    let t = g(e, y)", "ref/i32", "t.q", "t.b")]
    [InlineData("value-layer", "let g = lay\n    let t = g(e, y)", "ref/i32", "t.1", null)]
    [InlineData("waiting", "let t = mk(e, .Some(y))", "Option<ref/i32>", "t", null)]
    [InlineData("waiting-swapped", "let t = mks(.Some(y), e)", "Option<ref/i32>", "t", null)]
    [InlineData("case", "let t = E1.Two(e, y)", "ref/i32", "match t\n        .Two(_, let q) => q\n        .Wait(_, _) => $abort(\"no\")\n        .Nil => $abort(\"no\")", "t.b", ".Two(_, let q) => q")]
    [InlineData("case-waiting", "let t = E1.Wait(e, .Some(y))", "Option<ref/i32>", "match t\n        .Wait(_, let q) => q@follow@copy\n        .Two(_, _) => .None\n        .Nil => .None", "t.b", ".Wait(_, let q) => q@follow@copy")]
    public void ACallsOwnRegionTakesNoPartHoweverTheCallStatesTheRelation(string form, string call, string type, string read, string? stored, string? at = null)
    {
        var result = type.Replace("ref/i32", "ref/i32 during y");
        var use = $"\n    {call}\n    let k = func [t] () -> {result} => {read}\n    return k()\n{Main}";
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", $"{OwnRegions}func f(y: ref/i32) -> {result}\n    let e: Option<ref/i32> = .None{use}", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(
            form + "-i", $"{OwnRegions}func f(y: ref/i32, w: ref/i32) -> {result}\n    let e: Option<ref/i32> = .Some(w){use}", "UnprovenOriginRelation_Kd: " + (at ?? $"let k = func [t] () -> {result} => {read}"));
        if (stored is not null)
        {
            CompilationTestHelper.AssertRecordsAtLines(
                form + "-st",
                $"{OwnRegions}func f(y: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    {call}\n    let w: i32 = 3\n    let m: ref/i32 during {stored} = w@ref\n    return m@follow\n{Main}",
                $"UnsatisfiedOriginRelation_Kd: let m: ref/i32 during {stored} = w@ref");
        }
    }

    // The same rule where one theory row cannot spell it (SPEC 15.3.6): a bound that is a raw Borrow's region in a generic caller (pair-raw), a
    // region that only a later use bounds (later-bound), a waiting argument at a value call (value-waiting; its I twin records one more
    // relation at the argument, as on dev), two borrow layers below one region (two-layers) and a Subject's Case (subject). contravariant: a is
    // contravariant, so its lower bound k0, never its upper one, is its own bound: it takes part, and `k0 outlives y` is owed where t.0 is
    // read, also where the result's Type alone names a (OriginInference.NamePositions). recursive: the caller's fixed w is the same Origin as the
    // callee's variable w, and a, given at w, takes part (IndexCallRows). waited-atom: a takes no part in z's candidate beside the published
    // `s/U outlives z`, so z keeps e and the abstract Type's borrow; read at e alone it is dead storage (R7-M535's leak with one more relation
    // of the call). pair-store: a0 is w0 where s is a borrow, so what a later use stores at the dead h.s outlives w0 there, as in the plain twin.
    // waiting-construction, waiting-join: d0's region has the bounds e's region and w, so the meet reaches w and is a bound of b (Binding.Meets' temporary arm).
    // invariant-join-v: the same at an invariant position. invariant-twice-v: there an earlier call's b1 is a lower bound of i0's region, which that use alone
    // gave it, so the second call reads its upper bounds alone.
    // Labels: blind for value-waiting and waited-atom (`artifacts/units/m-blind-1222b`), and for waiting-construction and waiting-join2-v (`m-blind-1223e`),
    // the author's for the others.
    [Theory]
    [InlineData("pair-raw-v", "func mkg<s2/U>(p: Option<ref/i32 during a>, q: ref/i32 during b, z: Option<s2/U during b>) -> ref/i32 during b\n    s2 is owner or ref\n    origin a outlives b\n    return q\nfunc f<s/T>(y: ref/i32, z: s/i32 during m, rp: raw/i32) -> ref/i32 during y\n    s is owner or ref\n    origin m outlives y\n    unsafe\n        let e0: Option<ref/i32> = .Some((*rp)@ref)\n        let e = e0\n        let t = mkg<s/i32>(e, y, .Some(z@move))\n        let k = func [t] () -> ref/i32 during y => t\n        return k()\n", "")]
    [InlineData("pair-raw-i", "func mkg<s2/U>(p: Option<ref/i32 during a>, q: ref/i32 during b, z: Option<s2/U during b>) -> ref/i32 during b\n    s2 is owner or ref\n    origin a outlives b\n    return q\nfunc f<s/T>(y: ref/i32, z: s/i32 during m, rp: raw/i32) -> i32\n    s is owner or ref\n    origin m outlives y\n    unsafe\n        let e0: Option<ref/i32> = .Some((*rp)@ref)\n        let e = e0\n        let t = mkg<s/i32>(e, y, .Some(z@move))\n        let w: i32 = 3\n        let m: ref/i32 during t = w@ref\n        return m@follow\n", "UnsatisfiedOriginRelation_Kd: let m: ref/i32 during t = w@ref")]
    [InlineData("later-bound-v", "struct N {n}\n    Self is Copy\n    public let v: Option<ref/i32 during n>\n    public init(v: Option<ref/i32 during n>)\n        self.v = v\nfunc mk(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>) -> Option<ref/i32 during b>\n    origin a outlives b\n    return q\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let e = N.init(.None)\n    let t = mk(e.v, .Some(y))\n    let m0: ref/i32 during e.n = y\n    let k = func [t] () -> Option<ref/i32 during y> => t\n    return k()\n", "")]
    [InlineData("value-waiting-v", "func mk(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>) -> Option<ref/i32 during b>\n    origin a outlives b\n    return q\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let e: Option<ref/i32> = .None\n    let g = mk\n    let t = g(e, .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t\n    return k()\n", "")]
    [InlineData("two-layers-v", "func mklay2(p: Option<ref/i32 during a>, q: ref/i32 during b, r: ref/i32 during c) -> (Option<ref/(Option<ref/i32 during a>) during b>, ref/i32 during b, Option<ref/(Option<ref/i32 during a>) during c>)\n    return (.None, q, .None)\nfunc f(y: ref/i32, z: ref/i32) -> ref/i32 during y\n    let e: Option<ref/i32> = .None\n    let t = mklay2(e, y, z)\n    let k = func [t] () -> ref/i32 during y => t.1\n    return k()\n", "")]
    [InlineData("two-layers-i", "func mklay2(p: Option<ref/i32 during a>, q: ref/i32 during b, r: ref/i32 during c) -> (Option<ref/(Option<ref/i32 during a>) during b>, ref/i32 during b, Option<ref/(Option<ref/i32 during a>) during c>)\n    return (.None, q, .None)\nfunc f(y: ref/i32, z: ref/i32, w: ref/i32) -> ref/i32 during y\n    let e: Option<ref/i32> = .Some(w)\n    let t = mklay2(e, y, z)\n    let k = func [t] () -> ref/i32 during y => t.1\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during y => t.1")]
    [InlineData("subject-v", "enum E2 {a, b}\n    Self is Copy\n    origin a outlives b\n    Two(Option<ref/i32 during a>, Option<ref/i32 during b>)\n    Nil\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let e: Option<ref/i32> = .None\n    match E2.Two(e, .Some(y))\n        .Two(_, let q)\n            let k = func [q] () -> Option<ref/i32 during y> => q\n            return k()\n        .Nil => return .None\n", "")]
    [InlineData("subject-i", "enum E2 {a, b}\n    Self is Copy\n    origin a outlives b\n    Two(Option<ref/i32 during a>, Option<ref/i32 during b>)\n    Nil\nfunc f(y: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    match E2.Two(e, .Some(y))\n        let d\n            let w: i32 = 3\n            let m: ref/i32 during d.b = w@ref\n            return m@follow\n", "UnsatisfiedOriginRelation_Kd: let m: ref/i32 during d.b = w@ref")]
    [InlineData("waited-atom-i", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\n    struct Vv {a}\n        Self is Lend\n        public let r: ref/i32 during a\n        public init(r: ref/i32 during a) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref/Self.Item during k>) -> ref/i32 during k\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref/(s/U) during k>) -> ref/i32 during k => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z, q: Option<ref/i32 during z>, n: Option<ref/i32 during a>) -> ref/i32 during z\n        T is Sr\n        origin a outlives z\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref/i32 during e) -> ref/i32 during e\n        s is owner or ref\n        U is Lend\n        let n: Option<ref/i32> = .None\n        let t = pick<Sp<s/U>>(Ph.init(), o@move, p, .Some(p), n)\n        return t\n    func outer(p: ref/i32 during e) -> ref/i32 during e\n        let short: i32 = 7\n        return carry(Vv.init(short@ref), p)\n    public func run() -> i32\n        let one: i32 = 1\n        let d = outer(one@ref)\n        return d@follow\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("waited-atom-v", "group P0\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\n    struct Vv {a}\n        Self is Lend\n        public let r: ref/i32 during a\n        public init(r: ref/i32 during a) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r\n    contract Sr\n        associate Item\n        func low(x: Self.Item, w: Option<ref/Self.Item during k>) -> ref/i32 during k\n    struct Sp<s/U>\n        s is owner or ref\n        U is Lend\n        Self is Sr\n        associate Item is s/U\n        public func low(x: s/U, w: Option<ref/(s/U) during k>) -> ref/i32 during k => x.lend(.None)\n    struct Ph<T>\n        public init() => ()\n    func pick<T>(w: Ph<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z, q: Option<ref/i32 during z>, n: Option<ref/i32 during a>) -> ref/i32 during z\n        T is Sr\n        origin a outlives z\n        return T.low(v@move, .None)\n    func carry<s/U>(o: s/U, p: ref/i32 during e, w8: Option<ref/(s/U) during e>) -> ref/i32 during e\n        s is owner or ref\n        U is Lend\n        let n: Option<ref/i32> = .None\n        let t = pick<Sp<s/U>>(Ph.init(), o@move, p, .Some(p), n)\n        return t\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n", "")]
    [InlineData("contravariant-published-v", "struct Hc {c}\n    public let h: (ref/i32 during c) -> i32\n    public init(h: (ref/i32 during c) -> i32) => self.h = h@move\nfunc lowpub(h: Hc during a, d: Option<ref/i32 during d0>, q: Option<ref/i32 during b>) -> (Option<ref/i32 during b>, Option<ref/(Option<ref/i32 during a>) during b>, Option<ref/(Option<ref/i32 during d0>) during a>)\n    return (q, .None, .None)\nfunc f(y: ref/i32, hh: Hc during k0) -> Option<ref/i32 during y>\n    origin k0 outlives y\n    let e: Option<ref/i32> = .None\n    let t = lowpub(hh@move, e, .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.0\n    return k()\n", "")]
    [InlineData("contravariant-published-i", "struct Hc {c}\n    public let h: (ref/i32 during c) -> i32\n    public init(h: (ref/i32 during c) -> i32) => self.h = h@move\nfunc lowpub(h: Hc during a, d: Option<ref/i32 during d0>, q: Option<ref/i32 during b>) -> (Option<ref/i32 during b>, Option<ref/(Option<ref/i32 during a>) during b>, Option<ref/(Option<ref/i32 during d0>) during a>)\n    return (q, .None, .None)\nfunc f(y: ref/i32, hh: Hc during k0) -> Option<ref/i32 during y>\n    let e: Option<ref/i32> = .None\n    let t = lowpub(hh@move, e, .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.0\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref/i32 during y> => t.0")]
    [InlineData("contravariant-written-v", "struct Hc {c}\n    public let h: (ref/i32 during c) -> i32\n    public init(h: (ref/i32 during c) -> i32) => self.h = h@move\nfunc lowwr(h: Hc during a, d: Option<ref/i32 during d0>, q: Option<ref/i32 during b>) -> (Option<ref/i32 during b>, i32)\n    origin a outlives b\n    origin d0 outlives a\n    return (q, 0)\nfunc f(y: ref/i32, hh: Hc during k0) -> Option<ref/i32 during y>\n    origin k0 outlives y\n    let e: Option<ref/i32> = .None\n    let t = lowwr(hh@move, e, .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.0\n    return k()\n", "")]
    [InlineData("contravariant-written-i", "struct Hc {c}\n    public let h: (ref/i32 during c) -> i32\n    public init(h: (ref/i32 during c) -> i32) => self.h = h@move\nfunc lowwr(h: Hc during a, d: Option<ref/i32 during d0>, q: Option<ref/i32 during b>) -> (Option<ref/i32 during b>, i32)\n    origin a outlives b\n    origin d0 outlives a\n    return (q, 0)\nfunc f(y: ref/i32, hh: Hc during k0) -> Option<ref/i32 during y>\n    let e: Option<ref/i32> = .None\n    let t = lowwr(hh@move, e, .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.0\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref/i32 during y> => t.0")]
    [InlineData("recursive-direct-v", "func rec(p: Option<ref/i32 during a>, q: ref/i32 during b, n: i32, y: ref/i32, w: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    if n == 0\n        return q\n    let e: Option<ref/i32> = .Some(w)\n    let t = rec(e, y, n - 1, y, w)\n    return q\n", "")]
    [InlineData("recursive-direct-i", "func rec(p: Option<ref/i32 during a>, q: ref/i32 during b, n: i32, y: ref/i32, w: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    if n == 0\n        return q\n    let e: Option<ref/i32> = .Some(w)\n    let t = rec(e, y, n - 1, y, w)\n    let k = func [t] () -> ref/i32 during y => t\n    let u = k()\n    return q\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during y => t")]
    [InlineData("recursive-written-v", "func rec(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, n: i32, y: ref/i32, w: ref/i32) -> Option<ref/i32 during b>\n    origin a outlives b\n    if n == 0\n        return q\n    let e: Option<ref/i32> = .Some(w)\n    let t = rec(e, .Some(y), n - 1, y, w)\n    return q\n", "")]
    [InlineData("recursive-published-v", "func rec(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, n: i32, y: ref/i32, w: ref/i32) -> (Option<ref/i32 during b>, Option<ref/(Option<ref/i32 during a>) during b>)\n    if n == 0\n        return (q, .None)\n    let e: Option<ref/i32> = .Some(w)\n    let t = rec(e, .Some(y), n - 1, y, w)\n    return (q, .None)\n", "")]
    [InlineData("recursive-published-i", "func rec(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, n: i32, y: ref/i32, w: ref/i32) -> (Option<ref/i32 during b>, Option<ref/(Option<ref/i32 during a>) during b>)\n    if n == 0\n        return (q, .None)\n    let e: Option<ref/i32> = .Some(w)\n    let t = rec(e, .Some(y), n - 1, y, w)\n    let k = func [t] () -> Option<ref/i32 during y> => t.0\n    let u = k()\n    return (q, .None)\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref/i32 during y> => t.0")]
    [InlineData("pair-store-v", "struct D {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>) => self.v = v\nfunc mk<s2/U>(p0: s2/U during a0, p1: Option<D{h}>, p2: ref/i32 during b1) -> (s2/U during a0, Option<ref/(Option<ref/i32 during h.s>) during b1>)\n    s2 is owner or ref\n    origin h.s outlives b1\n    origin h.s outlives a0\n    return (p0@move, .None)\nfunc f<s/T>(v: s/i32 during w0, x: ref/i32, y: ref/i32) -> ref/i32 during y\n    s is owner or ref\n    origin x outlives y\n    origin w0 outlives y\n    origin x outlives w0\n    let e: Option<D{u}> = .None\n    let t = mk<s/i32>(v@move, e, y)\n    let m: ref/i32 during u.s = x\n    let k = func [m, t@move] () -> ref/i32 during y => m\n    return k()\n", "")]
    [InlineData("pair-store-i", "struct D {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>) => self.v = v\nfunc mk<s2/U>(p0: s2/U during a0, p1: Option<D{h}>, p2: ref/i32 during b1) -> (s2/U during a0, Option<ref/(Option<ref/i32 during h.s>) during b1>)\n    s2 is owner or ref\n    origin h.s outlives b1\n    origin h.s outlives a0\n    return (p0@move, .None)\nfunc f<s/T>(v: s/i32 during w0, x: ref/i32, y: ref/i32) -> ref/i32 during y\n    s is owner or ref\n    origin x outlives y\n    origin w0 outlives y\n    let e: Option<D{u}> = .None\n    let t = mk<s/i32>(v@move, e, y)\n    let m: ref/i32 during u.s = x\n    let k = func [m, t@move] () -> ref/i32 during y => m\n    return k()\n", "UnprovenOriginRelation_Kd: let t = mk<s/i32>(v@move, e, y)")]
    [InlineData("waiting-construction-v", "struct S1 {a}\n    Self is Copy\n    public let p: Option<ref/i32 during a>\n    public init(p1: Option<ref/i32 during a>, p2: Option<ref/i32 during a>) => self.p = p1\nfunc mkdq(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    origin w outlives y\n    let e: Option<ref/i32> = .None\n    let d0 = S1.init(p1: e, p2: .None)\n    let t = mkdq(d0.p, y)\n    let k = func [t] () -> ref/i32 during y => t\n    return k()\n", "")]
    [InlineData("waiting-construction2-v", "struct S1 {a}\n    Self is Copy\n    public let p: Option<ref/i32 during a>\n    public init(p1: Option<ref/i32 during a>, p2: Option<ref/i32 during a>) => self.p = p1\nfunc mkdq(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    origin w outlives y\n    let e: Option<ref/i32> = .None\n    let d0 = S1.init(p1: e, p2: .Some(w))\n    let t = mkdq(d0.p, y)\n    let k = func [t] () -> ref/i32 during y => t\n    return k()\n", "")]
    [InlineData("waiting-join-v", "func mkdq(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\nfunc f(y: ref/i32, w: ref/i32, c: bool) -> ref/i32 during y\n    origin w outlives y\n    let e: Option<ref/i32> = .None\n    let d0 = if c => e else => .None\n    let t = mkdq(d0, y)\n    let k = func [t] () -> ref/i32 during y => t\n    return k()\n", "")]
    [InlineData("waiting-join2-v", "func mkdq(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\nfunc f(y: ref/i32, w: ref/i32, c: bool) -> ref/i32 during y\n    origin w outlives y\n    let e: Option<ref/i32> = .None\n    let d0 = if c => e else => .Some(w)\n    let t = mkdq(d0, y)\n    let k = func [t] () -> ref/i32 during y => t\n    return k()\n", "")]
    [InlineData("invariant-join-v", "struct Inv {c}\n    public let call: (ref/i32 during c) -> ref/i32 during c\n    public init(call: (ref/i32 during c) -> ref/i32 during c) => self.call = call@move\nfunc mki(p: Option<Inv{i}>, q: ref/i32 during b) -> ref/i32 during b\n    origin i.c outlives b\n    return q\nfunc f(y: ref/i32, w: ref/i32, iw: Inv during w, c: bool) -> ref/i32 during y\n    origin w outlives y\n    let e: Option<Inv> = .None\n    let d0 = if c => e@move else => .Some(iw@move)\n    let t = mki(d0@move, y)\n    let k = func [t] () -> ref/i32 during y => t\n    return k()\n", "")]
    [InlineData("invariant-twice-v", "struct Inv {c}\n    public let call: (ref/i32 during c) -> ref/i32 during c\n    public init(call: (ref/i32 during c) -> ref/i32 during c) => self.call = call@move\nfunc mki(p: ref/(Option<Inv{i}>), q: ref/i32 during b) -> ref/i32 during b\n    origin i.c outlives b\n    return q\nfunc f(y: ref/i32, z: ref/i32) -> ref/i32 during z\n    let i0: Option<Inv> = .None\n    let t1 = mki(i0@ref, y)\n    let t2 = mki(i0@ref, z)\n    let k = func [t2] () -> ref/i32 during z => t2\n    return k()\n", "")]
    public void ACallsOwnRegionTakesNoPartInEachFormOfItsBound(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 15.6.5: a relation whose shorter end is a meet (`y and` a region of the call) is recorded on the meet, an own relation of the local
    // too. It joins the candidate of the local's own variable, which it names; a call's region is fixed before the local's Type exists (15.6.4 step 3), so
    // the meet, read from such a region, gives its operands and its ordinary bounds, never that own one (Binding.TakenBounds). Each result states the
    // cycle of two of the call's Origins by a clause and a layer (clause-upper, clause-lower, value), by its two layers alone (layers) or through Types
    // that relate or equate them (published, equal); in cycle and cycle-type an earlier `let` without a candidate is the own bound of the meet that the
    // cycle's value is. -v holds `premise`; -i does not. equal-v is refused as before PLAN G2090: `u0.s` is the region of a
    // `let` without a candidate, which a nested body does not know to outlive y; so is published-v, rightly: its value has such a region as a bound of its
    // variable (invalid, blind 0.88: `fzb-108`). Labels: blind for clause-upper, clause-lower, layers and equal
    // (`artifacts/units/m-blind-1222w`), the reviewer's (`artifacts/units/g2090/land/attack9b`, `r2-review`) for value, published, cycle and cycle-type.
    [Theory]
    [InlineData("clause-upper", "func mk<s2/U>(p1: ref/i32 during a1, p0: s2/U during a0) -> (s2/U during a0, Option<ref/(Option<ref/i32 during a0>) during a1>)\n    s2 is owner or ref\n    origin a1 outlives a0\n    return (p0@move, .None)\n", "let t = mk<s/i32>(y, v@move)", "t.0")]
    [InlineData("clause-lower", "func mk<s2/U>(p1: ref/i32 during a1, p0: s2/U during a0) -> (s2/U during a0, Option<ref/(Option<ref/i32 during a1>) during a0>)\n    s2 is owner or ref\n    origin a0 outlives a1\n    return (p0@move, .None)\n", "let t = mk<s/i32>(y, v@move)", "t.0")]
    [InlineData("value", "func mk<s2/U>(p1: s2/U during a1, p0: ref/i32 during a0) -> (Option<ref/i32 during a0>, s2/U during a1, Option<ref/(Option<ref/i32 during a1>) during a0>, Option<ref/(Option<ref/i32 during a0>) during a1>)\n    s2 is owner or ref\n    origin a1 outlives a0\n    return (.Some(p0), p1@move, .None, .None)\n", "let g = mk<s/i32>\n    let t = g(v@move, y)", "t.1")]
    [InlineData("layers", "func mk<s2/U>(p1: ref/i32 during a1, p0: s2/U during a0) -> (s2/U during a0, Option<ref/(Option<ref/i32 during a0>) during a1>, Option<ref/(Option<ref/i32 during a1>) during a0>)\n    s2 is owner or ref\n    return (p0@move, .None, .None)\n", "let t = mk<s/i32>(y, v@move)", null)]
    [InlineData("published", "func mk<s2/U>(p3: Option<ref/i32 during a3>, p2: Option<ref/i32 during a2>, p1: s2/U during a1) -> (Option<ref/i32 during a0>, s2/U during a1, Option<ref/i32 during a2>, Option<ref/i32 during a3>, Option<ref/(Option<ref/i32 during a3>) during a1>, Option<R2{z0}>, Option<R2{z1}>, Option<R2{z2}>)\n    s2 is owner or ref\n    origin a3 outlives a1\n    origin z0.a == a1\n    origin z0.b == a2\n    origin z1.a == a0\n    origin z1.b == a3\n    origin a1 outlives a3\n    origin z2.a == a1\n    origin z2.b == a3\n    return (.None, p1@move, p2, p3, .None, .None, .None, .None)\n", "let e3: Option<ref/i32> = .None\n    let t = mk<s/i32>(e3, none(), v@move)", "t.1")]
    [InlineData("cycle", "func mk<s2/U>(p1: Option<D{h1}>, p3: ref/i32 during a3, p0: s2/U during a0, p2: ref/i32 during a2) -> (s2/U during a0, Option<ref/(Option<ref/i32 during h1.s>) during a2>)\n    s2 is owner or ref\n    origin a0 outlives a3\n    origin a3 outlives a0\n    origin a3 outlives a2\n    return (p0@move, .None)\n", "let e1: Option<D{u1}> = .None\n    let t = mk<s/i32>(e1, y, v@move, y)", "t.0")]
    [InlineData("cycle-type", "func mk<s2/U>(p1: Option<D{h1}>, p3: ref/i32 during a3, p0: s2/U during a0, p2: ref/i32 during a2) -> (s2/U during a0, Option<Q2{z0}>, Option<R2{z1}>, Option<ref/(Option<ref/i32 during h1.s>) during a2>)\n    s2 is owner or ref\n    origin z0.a == a0\n    origin z0.b == a3\n    origin z1.a == a3\n    origin z1.b == a2\n    return (p0@move, .None, .None, .None)\n", "let e1: Option<D{u1}> = .None\n    let t = mk<s/i32>(e1, y, v@move, y)", "t.0")]
    public void AMeetsOwnBoundIsNoBoundOfACallsRegion(string form, string callee, string call, string? read, bool accepted = true)
        => AssertPairCallee(form, callee, call, read, accepted);

    [Fact]
    public void AMeetsOwnBoundThroughAnEqualityIsNoBoundOfACallsRegion()
    {
        const string Callee =
            "func mk<s2/U>(p0: Option<D{h0}>, p3: s2/U during a3, p1: ref/i32 during a1) -> (Option<ref/i32 during h0.s>, Option<ref/i32 during a1>, Option<ref/i32 during a2>, s2/U during a3, Option<R2{z0}>, Option<Q2{z1}>)\n" +
            "    s2 is owner or ref\n    origin h0.s outlives a1\n    origin z0.a == h0.s\n    origin z0.b == a1\n    origin z1.a == a3\n    origin z1.b == a1\n    return (.None, .Some(p1), .None, p3@move, .None, .None)\n";
        foreach (var premise in new[] { string.Empty, "    origin x outlives y\n" })
        {
            CompilationTestHelper.AssertRecordsAtLines(
                "equal" + (premise.Length == 0 ? "-i" : "-v"),
                $"{PairTypes}{Callee}func f<s/T>(v: s/i32 during w0, x: ref/i32, y: ref/i32) -> ref/i32 during y\n    s is owner or ref\n{premise}    let e0: Option<D{{u0}}> = .None\n    let t = mk<s/i32>(e0, v@move, x)\n    let m: ref/i32 during u0.s = x\n    let k = func [m, t@move] () -> ref/i32 during y => m\n    return k()\n{Main}",
                "UnprovenOriginRelation_Kd: let k = func [m, t@move] () -> ref/i32 during y => m");
        }
    }

    // SPEC 15.6.4 step 3, 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"): a result Type's own clause `origin a == b` bounds the call's Origins each way, so
    // a0 and a3 are one, the meet of v's and y's. One way alone, a0 stayed v's own and the call owed `y outlives w0`, which nothing needs. pair: s/i32, whose Origin is only where s is a borrow;
    // plain and whole (the Type as the result itself): no binder. -v holds `w0 outlives y`; -i does not, and has the one record at the value that is kept. Labels from SPEC.
    [Theory]
    [InlineData("pair", "func mk<s2/U>(p3: ref/i32 during a3, p0: s2/U during a0) -> (s2/U during a0, Option<Q2{z}>)\n    s2 is owner or ref\n", "func f<s/T>(v: s/i32 during w0, y: ref/i32) -> s/i32 during y\n    s is owner or ref\n", "let t = mk<s/i32>(y, v@move)", "let k = func [t@move] () -> s/i32 during y => t.0", "    return k()\n")]
    [InlineData("plain", "func mk(p3: ref/i32 during a3, p0: ref/i32 during a0) -> (ref/i32 during a0, Option<Q2{z}>)\n", "func f(v: ref/i32 during w0, y: ref/i32) -> ref/i32 during y\n", "let t = mk(y, v)", "let k = func [t] () -> ref/i32 during y => t.0", "    return k()\n")]
    [InlineData("whole", "func mk(p3: ref/i32 during a3, p0: ref/i32 during a0) -> Q2{z}\n", "func f(v: ref/i32 during w0, y: ref/i32) -> Option<ref/i32 during y>\n", "let t = mk(y, v)", "return t.p", "")]
    public void AnEqualityOfAResultsTypeBoundsTheCallEachWay(string form, string callee, string caller, string call, string kept, string rest)
    {
        foreach (var premise in new[] { string.Empty, "    origin w0 outlives y\n" })
        {
            CompilationTestHelper.AssertRecordsAtLines(
                form + (premise.Length == 0 ? "-i" : "-v"),
                $"{PairTypes}{callee}    origin z.a == a0\n    origin z.b == a3\n    return $abort(\"no\")\n{caller}{premise}    {call}\n    {kept}\n{rest}{Main}",
                premise.Length == 0 ? "UnprovenOriginRelation_Kd: " + kept : string.Empty);
        }
    }

    // SPEC 15.3.6 ("in every admitted Semantics case"), 15.6.5: a1, given the region of an empty call, reaches nothing in any case, so it bounds a0 in none:
    // a0 is w0 in the case where s is a borrow and has no value in the other, as without the clause, and a nested body reads that value as the call's own
    // body does (Binding.ValueSources), however the call is spelled and also where the result names a1 itself. Labels: blind, V 0.87 to 0.91 and I 0.95 for one-i
    // (`artifacts/units/m-blind-1222w`); the reviewer's for the other -i.
    [Theory]
    [InlineData("one", "func mk<s2/U>(p1: Option<ref/i32 during a1>, p0: s2/U during a0) -> s2/U during a0\n    s2 is owner or ref\n    origin a1 outlives a0\n    return p0@move\n", "let t = mk<s/i32>(none(), v@move)", "t")]
    [InlineData("one-value", "func mk<s2/U>(p1: Option<ref/i32 during a1>, p0: s2/U during a0) -> s2/U during a0\n    s2 is owner or ref\n    origin a1 outlives a0\n    return p0@move\n", "let g = mk<s/i32>\n    let t = g(none(), v@move)", "t")]
    [InlineData("one-method", "struct Mt\n    Self is Copy\n    public init() => ()\n    public func mk<s2/U>(self: ref/Self, p1: Option<ref/i32 during a1>, p0: s2/U during a0) -> s2/U during a0\n        s2 is owner or ref\n        origin a1 outlives a0\n        return p0@move\n", "let z = Mt.init()\n    let t = z.mk<s/i32>(none(), v@move)", "t")]
    [InlineData("both", "func mk<s2/U>(p1: Option<ref/i32 during a1>, p0: s2/U during a0) -> (s2/U during a0, Option<ref/i32 during a1>)\n    s2 is owner or ref\n    origin a1 outlives a0\n    return (p0@move, p1)\n", "let t = mk<s/i32>(none(), v@move)", "t.0")]
    [InlineData("layer", "func mk<s2/U>(p1: Option<ref/i32 during a1>, p0: s2/U during a0) -> (s2/U during a0, Option<ref/i32 during a1>, Option<ref/(Option<ref/i32 during a1>) during a0>)\n    s2 is owner or ref\n    origin a1 outlives a0\n    return (p0@move, p1, .None)\n", "let t = mk<s/i32>(none(), v@move)", "t.0")]
    public void ACallsRegionThatReachesNothingBoundsNoCaseOfAnother(string form, string callee, string call, string read)
        => AssertPairCallee(form, callee, call, read);

    // SPEC 15.3.6, 8.15.2 (PLAN G2842's walk over RS-7f c2's rows): e is a `let` whose region has a value in one case alone, m where s is a borrow. So
    // a, which it bounds, takes part in b's candidate there alone (Binding.Meets asks Stands in the case): t is (y and m) where s is a borrow and
    // y where it is an owner. A nested body that reads t at y needs `m outlives y` alone; a Borrow at t needs its Origin to outlive y, as `m` is
    // no bound where s is an owner. Labels: the author's from SPEC (V 0.85, 0.92; I 0.93, 0.88), written before the first run.
    [Theory]
    [InlineData("nested-v", "m outlives y", "let k = func [t] () -> ref/i32 during y => t", true)]
    [InlineData("nested-i", "x outlives y", "let k = func [t] () -> ref/i32 during y => t", false)]
    [InlineData("borrow-v", "x outlives y", "let u: Option<ref/i32 during t> = .Some(x)", true)]
    [InlineData("borrow-i", "x outlives m", "let u: Option<ref/i32 during t> = .Some(x)", false)]
    public void ALetWithAValueInOneCaseBoundsACallsRegionThereAlone(string form, string premise, string read, bool accepted)
    {
        const string Callees =
            "func part<s2/U>(y: s2/U during q) -> Option<ref/i32 during q>\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func mk(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\n";
        var body = $"    s is owner or ref\n    origin {premise}\n    let e = part<s/i32>(z@move)\n    let t = mk(e, y)\n    {read}\n    return 0\n";
        CompilationTestHelper.AssertRecordsAtLines(
            form,
            $"{Callees}func f<s/T>(y: ref/i32, z: s/i32 during m, x: ref/i32) -> i32\n{body}{Main}",
            accepted ? string.Empty : "UnprovenOriginRelation_Kd: " + read);
    }

    // SPEC 14.9.2 steps 2-3, 15.3.6, 15.4.3, 8.15.2 (PLAN G2947; the owner's O-1106 no. 2, PLAN G2973): a typed source e, whose region has a candidate in one
    // case alone (m, where s is a borrow) or in none (none-*), beside a waiting `.Some(w)`. The waiting source bounds a region of its own, never e's, and e's
    // gives the join nothing where it has no candidate, so there the join's Origin is w, and t, which it bounds, is (y and w): a nested body that reads t at y
    // needs `w outlives y`. join to two: the two clauses prove it, through the join's local, a Tuple, another `let`, an argument, a second call and a second
    // join, as a written clause is a premise in every case, also where an Origin that it names belongs to a layer that is no borrow there (15.4.3). -i: one
    // clause alone does not. The other -v: with no such read the call needs nothing, nor does e at a call beside or before the join. Labels: blind (sets
    // 1224-m-w, V 0.82 to 0.86, -i 0.90 to 0.95; 1224-m-f, borrow-v), else the reviewer's (`artifacts/units/g834/merge/review`).
    [Theory]
    [InlineData("join-v", "origin m outlives y\norigin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(d, y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("tuple-v", "origin m outlives y\norigin w outlives m\nlet e = part<s/i32>(z@move)\nlet d1 = if b0 => (e, 0) else => (.Some(w), 0)\nlet d = d1.0\nlet t = mk(d, y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("let-v", "origin m outlives y\norigin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet d2 = d\nlet t = mk(d2, y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("argument-v", "origin m outlives y\norigin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(id(d), y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("chain-v", "origin m outlives y\norigin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t1 = mk(d, y)\nlet t = mk(.Some(t1), y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("two-v", "origin m outlives y\norigin w outlives m\norigin n outlives y\norigin m outlives n\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet e2 = part<s/i32>(z2@move)\nlet d3 = if b0 => e2 else => d\nlet t = mk(d3, y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    [InlineData("join-my-i", "origin m outlives y\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(d, y)\nlet k = func [t] () -> ref/i32 during y => t", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during y => t")]
    [InlineData("join-wm-i", "origin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(d, y)\nlet k = func [t] () -> ref/i32 during y => t", "UnprovenOriginRelation_Kd: let k = func [t] () -> ref/i32 during y => t")]
    [InlineData("unread-v", "origin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(d, y)", "")]
    [InlineData("beside-v", "origin w outlives m\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(e, y)", "")]
    [InlineData("before-v", "origin w outlives m\nlet e = part<s/i32>(z@move)\nlet t = mk(e, y)\nlet d = if b0 => e else => .Some(w)", "")]
    [InlineData("borrow-v", "origin w outlives m\norigin x outlives m\norigin x outlives y\nlet e = part<s/i32>(z@move)\nlet d = if b0 => e else => .Some(w)\nlet t = mk(d, y)\nlet u: Option<ref/i32 during t> = .Some(x)", "")]
    [InlineData("none-v", "let e: Option<ref/i32> = .None\nlet t = mk(e, y)\nlet d = if b0 => e else => .Some(w)", "")]
    [InlineData("none-call-v", "let e = id(.None)\nlet t = mk(e, y)\nlet d = if b0 => e else => .Some(w)", "")]
    [InlineData("none-read-v", "origin w outlives y\nlet e: Option<ref/i32> = .None\nlet d = if b0 => e else => .Some(w)\nlet t = mk(e, y)\nlet k = func [t] () -> ref/i32 during y => t", "")]
    public void AWaitingSourceOfAJoinBoundsNoRegionOfItsTypedSource(string form, string body, string records)
    {
        const string Head = "func part<s2/U>(y: s2/U during q) -> Option<ref/i32 during q>\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func id(p: Option<ref/i32 during a>) -> Option<ref/i32 during a> => p\n" +
            "func mk(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\n" +
            "func f<s/T>(y: ref/i32, z: s/i32 during m, z2: s/i32 during n, w: ref/i32, x: ref/i32, b0: bool) -> i32\n    s is owner or ref\n    ";
        CompilationTestHelper.AssertRecordsAtLines(form, $"{Head}{body.Replace("\n", "\n    ", StringComparison.Ordinal)}\n    return 0\n{Main}", records);
    }

    // SPEC 15.3.6, 15.4.4: an Origin that the local's initializer omits takes bounds until the initializer is bound, also after the call that names it is
    // solved (late), so there it counts as reached (Binding.InitializerForms): the call's variable that it bounds is a bound of b, however the
    // initializer writes that Origin: t is (x and z). -v reads nothing; -i needs `x outlives z` where a nested body reads t at z. none is valid (V 0.8, nothing
    // bounds y, so t is z) and refused as before PLAN G2090: at the call it cannot be told from late. Labels: the reviewer's (`artifacts/units/g2090/land/r2-review`).
    [Theory]
    [InlineData("omitted", "let t = pickf(Option<ref/i32>.Some(x), z)", "t")]
    [InlineData("set", "let t = pick(Option<D{y}>.Some(D.init(.Some(x))), z)", "t")]
    [InlineData("argument", "let t = pickg(same<ref/i32>(x), z)", "t")]
    [InlineData("value", "let h = pickf\n    let t = h(Option<ref/i32>.Some(x), z)", "t")]
    [InlineData("published", "let t = pickr(Option<D{y}>.Some(D.init(.Some(x))), z)", "t.0")]
    [InlineData("late", "let t = (pick(Option<D{y}>.None, z), Option<ref/i32 during y.s>.Some(x))", "t.0")]
    [InlineData("none", "let t = pick(Option<D{y}>.None, z)", "t", false)]
    public void AnOriginOfTheOpenInitializerCountsAsReached(string form, string call, string read, bool bounds = true)
    {
        const string Callees =
            "func pick(p: Option<D{h}>, q: ref/i32 during b) -> ref/i32 during b\n    origin h.s outlives b\n    return q\n" +
            "func pickf(p: Option<ref/i32 during a>, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\n" +
            "func pickg(p: ref/i32 during a, q: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return q\n" +
            "func pickr(p: Option<D{h}>, q: ref/i32 during b) -> (ref/i32 during b, Option<R2{z1}>)\n    origin z1.a == h.s\n    origin z1.b == b\n    return (q, .None)\n" +
            "func same<T>(v: T) -> T => v@move\n";
        var local = $"let a = {read}";
        var end = "let k = func [a] () -> ref/i32 during z => a";
        foreach (var nested in new[] { string.Empty, $"    {local}\n    {end}\n" })
        {
            CompilationTestHelper.AssertRecordsAtLines(
                form + (nested.Length == 0 ? "-v" : bounds ? "-i" : "-nested-v"),
                $"{PairTypes}{Callees}func f(x: ref/i32, z: ref/i32) -> i32\n    {call}\n{nested}    return 0\n{Main}",
                nested.Length == 0 || !bounds ? string.Empty : "UnprovenOriginRelation_Kd: " + end);
        }
    }

    // `callee` called with v, a pair layer's slot at w0, in a body whose result is at y, read by a nested body (`read`), or returned at once where that is
    // null: accepted with `w0 outlives y` (-v), refused where t is read without it (-i); not `accepted`: -v is
    // refused there too.
    private static void AssertPairCallee(string form, string callee, string call, string? read, bool accepted = true)
    {
        var end = read is null ? "return t@move.0" : $"let k = func [t@move] () -> s/i32 during y => {read}";
        foreach (var premise in new[] { string.Empty, "    origin w0 outlives y\n" })
        {
            CompilationTestHelper.AssertRecordsAtLines(
                form + (premise.Length == 0 ? "-i" : "-v"),
                $"{PairTypes}{callee}func f<s/T>(v: s/i32 during w0, y: ref/i32) -> s/i32 during y\n    s is owner or ref\n{premise}    {call}\n    {end}\n{(read is null ? string.Empty : "    return k()\n")}{Main}",
                premise.Length != 0 && accepted ? string.Empty : "UnprovenOriginRelation_Kd: " + end);
        }
    }
}
