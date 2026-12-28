// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.3, 15.6.1, 15.6.4 step 3, 15.6.5 (PLAN G2002, G2014, G990's D2, G2054; DECISIONS R7-M318, R7-M320): a Type's clause with
// an end that the body does not fix (a region, a finite Origin, a raw anchor: ConstrainsRegions) is a row of the site that forms the
// Type, which A5 judges with the body's rows; only a clause between Origins that the body fixes is the formation proof's. A nested
// Type's clauses include its containers' (NextClause). Each row but c2-let fails on dev d18f230c8; the names are the units' programs
// (artifacts/units/g2002, g990, g1995, g2045).
public partial class LocalOriginClauseTest
{
    public static TheoryData<string, string, string> ClauseRowRows => new()
    {
        // G2002: a clause over a raw anchor, a `var`'s region, a local's Borrow or an omitted slot is the row of the site that forms the Type
        // (a construction, a call's result, a written Type in an expression or at a local): the -i rows were accepted on dev,
        // or rejected only by the formation proof's false record (ltt: the Loan is its own judge); the -v rows were rejected by it.
        { "laymsta4-i", "struct Hs {origin k}\n    public let v: ref{k}/i32\n    public init(v: ref{k}/i32) => self.v = v\n    public func thru(self: ref/Self, o: Option<ref{static}/ref{k}/i32>, y: ref{k}/i32) -> ref{static}/i32 => y\n    public func none(self: ref/Self) -> Option<ref{static}/ref{k}/i32> => .None\nfunc nones(v: ref{origin k}/i32) -> Option<ref{static}/ref{k}/i32> => .None\nfunc f(x: ref/i32, p: raw/i32) -> ref{static}/i32\n    unsafe\n        let u = (*p)@ref\n        return Hs.init(v: u@follow@ref).thru(nones(u@follow@ref), x)\n", "UnprovenOriginRelation_Kd: return Hs.init(v: u@follow@ref).thru(nones(u@follow@ref), x)" },
        { "locclause-i", "struct Over {origin a, origin b}\n    origin a outlives b\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref{t}/i32\n    unsafe\n        let u = (*p)@ref\n        let m: ref{u}/i32 = x\n        let b0: Option<Over{a: u, b: t}> = .None\n        return t\n", "UnprovenOriginRelation_Kd: let b0: Option<Over{a: u, b: t}> = .None" },
        { "relset-i", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    var u = x\n    let o = none<Rel{a: u, b: y}>()\n    return 0\n", "UnprovenOriginRelation_Kd: let o = none<Rel{a: u, b: y}>()" },
        { "relset-v", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    origin x outlives y\n    var u = x\n    let o = none<Rel{a: u, b: y}>()\n    return 0\n", string.Empty },
        { "relom-v", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(d: Rel) -> i32\n    var t = d\n    var o = none<Rel>()\n    o = .Some(t)\n    return 0\n", string.Empty },
        { "fmeth-v", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(d: Rel) -> i32\n    let t = d\n    return t.n()\n", string.Empty },
        { "fconf-v", "struct Rel {origin a, origin b}\n    Self is Copy\n    Self is Show\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\n    public func show(self: ref/Self) -> i32 => 1\ncontract Show\n    func show(self: ref/Self) -> i32\nfunc sh<T>(v: ref/T) -> i32\n    T is Show\n    return v.show()\nfunc f(d: Rel) -> i32\n    var t = d\n    return sh(t@ref)\n", string.Empty },
        { "enstavar-v", "enum Es {origin a}\n    origin a outlives static\n    One(ref{a}/i32)\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{static}/i32 => y\nfunc f(x: ref/i32) -> i32\n    origin x outlives static\n    var a = x\n    let e = Es.One(a)\n    return 0\n", string.Empty },
        { "fmatch4-v", "enum En {origin a, origin b}\n    origin a outlives b\n    One(ref{a}/i32, ref{b}/i32)\n    Two(Option<ref{a}/i32>, ref{b}/i32)\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    var a = x\n    let e = En.One(a, t)\n    match e\n        .One(let p, let q)\n            return p@follow\n        .Two(let p, let q)\n            return q@follow\n", string.Empty },
        { "ltt-i", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f() -> i32\n    let m: i32 = 2\n    var k = m@ref\n    do\n        let n: i32 = 1\n        k = Rel.init(v: n@ref, w: m@ref).conv(n@ref)\n    return k@follow\n", "ComparisonLoanConflict_Kd: let n: i32 = 1" },
        { "retctor-i", "struct Rel {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(x: ref/i32, y: ref/i32) -> ref{y}/i32\n    let a = x\n    var b = y\n    return Rel.init(v: a, w: b).conv(x)\n", "UnprovenOriginRelation_Kd: return Rel.init(v: a, w: b).conv(x)" },

        // G990's D2: a named function's result clause bounds the call's solve (SPEC 15.3.6), so the call is well formed and a read that
        // needs more fails (r0i), where dev gave the call a false UnprovenConstraint_Kd.
        { "r0m-v", "struct Related {origin first, origin second}\n    origin first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Related{first: a, second: b}\n    $abort(\"unused\")\nfunc g(p: ref/i32) -> i32\n    let v: i32 = 1\n    let t = f(v@ref, p)\n    return 0\n", string.Empty },
        { "r0i-i", "struct Related {origin first, origin second}\n    origin first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Related{first: a, second: b}\n    $abort(\"unused\")\nfunc g(p: ref/i32) -> ref{p}/i32\n    let v: i32 = 1\n    let t = f(v@ref, p)\n    return t.right\n", "UnsatisfiedOriginRelation_Kd: return t.right" },
        { "c0-v", "struct S {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n\nfunc make(p: ref/i32, q: ref/i32) -> S{a: p, b: q}\n    return S.init(p, q)\n\nfunc g(x: ref/i32, y: ref/i32) -> i32\n    let t = make(x, y)\n    return 0\n", string.Empty },
        { "c5-v", "struct Related {origin first, origin second}\n    origin first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\ncontract C\n    associate Item{origin a, origin b} is Related{first: a, second: b}\nstruct S\n    Self is C\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    $abort(\"unused\")\nfunc g(p: ref/i32, q: ref/i32) -> i32\n    let t = f(p, q)\n    return 0\n", string.Empty },
        { "r0c-v", "struct Related {origin first, origin second}\n    origin first outlives second\n    public let left: ref{first}/i32\n    public let right: ref{second}/i32\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Related{first: a, second: b}\n    $abort(\"unused\")\nfunc g(p: ref/i32, q: ref/i32) -> i32\n    let t = f(p, q)\n    return 0\n", string.Empty },

        // G2014: a nested Type owes its containers' clauses (NextClause), at its construction as at a call (d5-run, as the flat Type does on
        // dev), to a Closure's body that assumes them (inner-a) and through a method's result (r7-launder); c2-let: the construction's
        // solve takes them as bounds too (JoinOwnerBounds), accepted on dev and lost without it. The owner's O-835 (A) (SPEC 15.3.6): Ct's
        // clause makes the construction's slot `static`, so d5-run-i's record is the argument's fit (UnprovenOriginRelation_Kd), no longer
        // the formation proof's UnprovenConstraint_Kd at the call, and it relates the clause (CallFitRow).
        { "d5-run-i", "struct Ct {origin a}\n    origin a outlives static\n    public struct In\n        public let y: ref{a}/i32\n        public init(y: ref{a}/i32) => self.y = y\n        public func conv(self: ref/Self, q: ref{a}/i32) -> ref{static}/i32 => q\nfunc f(x: ref/i32) -> ref{static}/i32 => Ct.In.init(y: x).conv(x)\nfunc g() -> ref{static}/i32\n    let n: i32 = 7\n    return f(n@ref)\n", "UnprovenOriginRelation_Kd: func f(x: ref/i32) -> ref{static}/i32 => Ct.In.init(y: x).conv(x)" },
        { "inner-a-i", "struct Outer {origin a, origin b}\n    origin a outlives b\n    public struct Inner\n        Self is Copy\n        public let p: ref{a}/i32\n        public let q: ref{b}/i32\n        public init(p: ref{a}/i32, q: ref{b}/i32)\n            self.p = p\n            self.q = q\n\nfunc f(x: ref/i32, y: ref/i32) -> ref{x}/i32\n    origin y outlives x\n    let own: i32 = 7\n    var t = Outer.Inner.init(p: y, q: x)\n    let k = func [t] (z: ref{t.a}/i32) -> ref{t.b}/i32 => z\n    return k(own@ref)\n", "UnsatisfiedOriginRelation_Kd: return k(own@ref)" },
        { "r7-launder-i", "struct Outer{origin a, origin b}\n    origin a == b\n    public let p0: ref{a}/i32\n    public let q0: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p0 = p\n        self.q0 = q\n    public struct Inner\n        public let p: ref{a}/i32\n        public let q: ref{b}/i32\n        public init(p: ref{a}/i32, q: ref{b}/i32)\n            self.p = p\n            self.q = q\n        public func left(self: ref/Self) -> ref{b}/i32 => self.p\nfunc g(y: ref/i32, x: ref/i32) -> ref{y}/i32\n    let s = Outer.Inner.init(p: x, q: y)\n    return s.left()\nfunc h(y: ref/i32) -> i32\n    var w = y\n    if y@follow > 0\n        var own: i32 = 7\n        w = g(y, own@ref)\n    return w@follow\n", "UnprovenOriginRelation_Kd: return s.left()" },
        { "c2-let-v", "struct Rel {origin a, origin b}\n    origin a outlives b\n    public struct In\n        public let v: ref{a}/i32\n        public let w: ref{b}/i32\n        public init(v: ref{a}/i32, w: ref{b}/i32)\n            self.v = v\n            self.w = w\n        public func conv(self: ref/Self, x: ref{a}/i32) -> ref{b}/i32 => x\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    let r = Rel.In.init(v: x, w: t)\n    return r.conv(x)@follow\n", string.Empty },

        // G2054: a local of a generic Copy Type with a clause is Copy: the proof no longer reads the clause over the local's regions.
        { "copy-capture-v", "struct R<T> {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let m: ref{a}/T\n    public let n: ref{b}/T\n    public init(m: ref{a}/T, n: ref{b}/T)\n        self.m = m\n        self.n = n\nfunc k(x: ref/i32, y: ref/i32) -> i32\n    origin y outlives x\n    let t: R<i32>{a: origin zA, b: origin zB} = R.init(m: y, n: x)\n    let g = func [t] () -> i32 => 1\n    return g()\n", string.Empty },
        { "copy-let-v", "struct R<T> {origin a, origin b}\n    Self is Copy\n    origin a outlives b\n    public let m: ref{a}/T\n    public let n: ref{b}/T\n    public init(m: ref{a}/T, n: ref{b}/T)\n        self.m = m\n        self.n = n\nfunc k(x: ref/i32, y: ref/i32) -> i32\n    origin y outlives x\n    let t = R.init(m: y, n: x)\n    let u = t\n    let v = t\n    return 1\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ClauseRowRows))]
    public void ATypesClauseOverTheBodysOriginsIsARowOfItsSite(string name, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, body + Main, records);

    // SPEC 15.2.3 ("`a outlives static` proves `a` equal to `static`"), 15.3.6 (PLAN G2081): a condition that a local's Type publishes and that puts
    // its slot above `static`, or above an Origin the signature proves equal to it, fixes the slot, `let` or `var`, a struct's or an annotated
    // Borrow's (StaticEnd): the value is Owned though a raw Place's Borrow fills the slot, whose own region has no candidate, and a value held
    // during such a Borrow fills it only where it outlives `static`, one record at the initializer.
    [Theory]
    [InlineData("static")]
    [InlineData("t")]
    public void AClauseThatMakesItsSlotStaticFixesIt(string end)
    {
        foreach (var local in new[] { "let", "var" })
        {
            foreach (var (type, initializer) in new[] { ("D{origin r}", "D.init(#)"), ("ref{origin r}/i32", "#") })
            {
                Assert.Empty(Records("(*p)@ref"));
                Assert.Equal([$"UnprovenOriginRelation_Kd: {Filled("m")}"], Records("m"));

                string Filled(string value) => $"({initializer.Replace("#", value, StringComparison.Ordinal)}, .None)";
                string[] Records(string value) => ClauseRecords($"{local} d: ({type}, Option<Over{{a: r, b: {end}}}>) = {Filled(value)}\n        need(d@move)\n");
            }
        }
    }

    // The same condition over a meet, which outlives `static` when each operand does (SPEC 15.3.6), above a meet, in a chain through a second slot of
    // the same Type, and above a region of the enclosing body, which a Closure carries; each -i: with an end that is not `static`.
    [Theory]
    [InlineData("let e: (E{a: origin rA, b: origin rB}, Option<Over{a: rA and rB, b: static}>) = (E.init((*p)@ref, (*p)@ref), .None)\n        need(e@move)\n", "")]
    [InlineData("var d: (D{origin r}, Option<Over{a: r, b: t and t2}>) = (D.init((*p)@ref), .None)\n        need(d@move)\n", "")]
    [InlineData("var d: (D{origin r}, Option<Over{a: r, b: t and y}>) = (D.init((*p)@ref), .None)\n        need(d@move)\n", "UnprovenConstraint_Kd: need(d@move)")] // -i
    [InlineData("let e: (E{a: origin rA, b: origin rB}, Option<Over{a: rA, b: rB}>, Option<Over{a: rB, b: static}>) = (E.init((*p)@ref, (*p)@ref), .None, .None)\n        need(e@move)\n", "")]
    [InlineData("let c = D.init(t)\n" + CarriesTheEnd, "")]
    [InlineData("let c = D.init(y)\n" + CarriesTheEnd, "UnprovenConstraint_Kd: need(d@move)")] // -i
    public void AClauseOverAStaticSlotFixesItsOwn(string lines, string records)
        => Assert.Equal(records.Length == 0 ? [] : [records], ClauseRecords(lines));

    // SPEC 15.3.6, 15.2.3, 15.6.5 (M's 12-21 14:17 ruling on RS-7f c2): a condition over a `let` region with a value per Semantics case reads its
    // value in each case (StaticEnd, EveryCaseMeet): y is p, a where s is ref, or c where t is, and each outlives `static`, so z does and m is Owned
    // (se-mid-v); where a case's value does not, a middle one too, it is not (se-mid-i: c where t is ref). One binder: perCase, perCaseOpen of
    // APublishedConditionReadsTheValueOfAnotherLocalsRegion. Labels: `artifacts/units/rs-7/c1b-design/labels.md`, `rs-7/c2/land/labels.tsv`.
    [Theory]
    [InlineData("se-all-v", "struct Over {origin a, origin b}\n    origin a outlives b\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(d: D{origin p}, w: s{origin a}/i32) -> i32\n    s is owner or ref\n    origin p outlives static\n    origin a outlives static\n    let b: (D{origin y}, Option<s{y}/i32>) = (d@move, .Some(w))\n    let g: Option<Over{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "")]
    [InlineData("se-all-i", "struct Over {origin a, origin b}\n    origin a outlives b\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(d: D{origin p}, w: s{origin a}/i32) -> i32\n    s is owner or ref\n    origin p outlives static\n    let b: (D{origin y}, Option<s{y}/i32>) = (d@move, .Some(w))\n    let g: Option<Over{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "UnprovenConstraint_Kd: need(m@move)")]
    [InlineData("se-mid-v", "struct Over {origin a, origin b}\n    origin a outlives b\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(d: D{origin p}, w: s{origin a}/i32, x: t{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives static\n    origin a outlives static\n    origin c outlives static\n    let b: (D{origin y}, Option<s{y}/i32>, Option<t{y}/i32>) = (d@move, .Some(w), .Some(x))\n    let g: Option<Over{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "")]
    [InlineData("se-mid-i", "struct Over {origin a, origin b}\n    origin a outlives b\nstruct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(d: D{origin p}, w: s{origin a}/i32, x: t{origin c}/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives static\n    origin a outlives static\n    let b: (D{origin y}, Option<s{y}/i32>, Option<t{y}/i32>) = (d@move, .Some(w), .Some(x))\n    let g: Option<Over{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "UnprovenConstraint_Kd: need(m@move)")]
    public void AClauseOverALetRegionWithAValuePerCaseReadsEachCase(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // An operand that is no slot of the local stays the condition's own question: `y` is not proven `static`, and the slot beside it is fixed.
    [Fact]
    public void AClauseOverAMeetFixesItsSlotsAlone()
        => Assert.Equal(["UnprovenOriginRelation_Kd: (D{origin r}, Option<Over{a: r and y, b: static}>)"], ClauseRecords("let d: (D{origin r}, Option<Over{a: r and y, b: static}>) = (D.init((*p)@ref), .None)\n        need(d.0)\n"));

    // PLAN G2121: the fixed slot needs no candidate, so a local input with a lower bound alone is Owned by the condition, and only by it.
    [Theory]
    [InlineData("t", "")]
    [InlineData("y", "UnprovenConstraint_Kd: need(v@move)")]
    public void AClauseFixesASlotThatHasALowerBoundAlone(string end, string records)
        => Assert.Equal(records.Length == 0 ? [] : [records], ClauseRecords($"var g: (Option<(D{{origin k}}) -> i32>, Option<Over{{a: k, b: {end}}}>) = (.None, .None)\n        var v: Option<ref{{k}}/i32> = .None\n        need(v@move)\n"));

    private const string CarriesTheEnd = "        let h = func [c, p] () -> ()\n            unsafe\n                let b = c.p\n                let d: (D{origin r}, Option<Over{a: r, b: c.s}>) = (D.init((*p)@ref), .None)\n                need(d@move)\n";

    private static string[] ClauseRecords(string lines) => RawPointerSyntaxTest.Records(
        "func need<T>(t: T) -> ()\n    T is Owned\nstruct D {origin s}\n    Self is Copy\n    public let p: ref{s}/i32\n    public init(p: ref{s}/i32) => self.p = p\n" +
        "struct E {origin a, origin b}\n    Self is Copy\n    public let p: ref{a}/i32\n    public let q: ref{b}/i32\n    public init(p: ref{a}/i32, q: ref{b}/i32)\n        self.p = p\n        self.q = q\n" +
        "struct Over {origin a, origin b}\n    origin a outlives b\n" +
        "func f(x: ref/i32, y: ref/i32, t: ref/i32, t2: ref/i32, p: raw/i32)\n    origin t outlives static\n    origin t2 outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref{u}/i32 = x\n        " + lines);
}
