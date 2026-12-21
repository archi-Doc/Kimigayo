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
        // (a construction, a call's result, a written Type in an expression, a local's written clause): the -i rows were accepted on dev,
        // or rejected only by the formation proof's false record (ltt: the Loan is its own judge); the -v rows were rejected by it.
        { "laymsta4-i", "struct Hs {k}\n    public let v: ref/i32 during k\n    public init(v: ref/i32 during k) => self.v = v\n    public func thru(self: ref/Self, o: Option<ref/(ref/i32 during k) during static>, y: ref/i32 during k) -> ref/i32 during static => y\n    public func none(self: ref/Self) -> Option<ref/(ref/i32 during k) during static> => .None\nfunc nones(v: ref/i32 during k) -> Option<ref/(ref/i32 during k) during static> => .None\nfunc f(x: ref/i32, p: raw/i32) -> ref/i32 during static\n    unsafe\n        let u = (*p)@ref\n        return Hs.init(v: u@follow@ref).thru(nones(u@follow@ref), x)\n", "UnprovenOriginRelation_Kd: return Hs.init(v: u@follow@ref).thru(nones(u@follow@ref), x)" },
        { "locclause-i", "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n            origin u outlives t\n        return t\n", "UnprovenOriginRelation_Kd: origin u outlives t" },
        { "relset-i", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    var u = x\n    let o = none<Rel{q}>()\n        origin q.a == u\n        origin q.b == y\n    return 0\n", "UnprovenOriginRelation_Kd: let o = none<Rel{q}>()" },
        { "relset-v", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    origin x outlives y\n    var u = x\n    let o = none<Rel{q}>()\n        origin q.a == u\n        origin q.b == y\n    return 0\n", string.Empty },
        { "relom-v", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc none<T>() -> Option<T> => .None\nfunc f(d: Rel) -> i32\n    var t = d\n    var o = none<Rel>()\n    o = .Some(t)\n    return 0\n", string.Empty },
        { "fmeth-v", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(d: Rel) -> i32\n    let t = d\n    return t.n()\n", string.Empty },
        { "fconf-v", "struct Rel {a, b}\n    Self is Copy\n    Self is Show\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\n    public func show(self: ref/Self) -> i32 => 1\ncontract Show\n    func show(self: ref/Self) -> i32\nfunc sh<T>(v: ref/T) -> i32\n    T is Show\n    return v.show()\nfunc f(d: Rel) -> i32\n    var t = d\n    return sh(t@ref)\n", string.Empty },
        { "enstavar-v", "enum Es {a}\n    origin a outlives static\n    One(ref/i32 during a)\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during static => y\nfunc f(x: ref/i32) -> i32\n    origin x outlives static\n    var a = x\n    let e = Es.One(a)\n    return 0\n", string.Empty },
        { "fmatch4-v", "enum En {a, b}\n    origin a outlives b\n    One(ref/i32 during a, ref/i32 during b)\n    Two(Option<ref/i32 during a>, ref/i32 during b)\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    var a = x\n    let e = En.One(a, t)\n    match e\n        .One(let p, let q)\n            return p@follow\n        .Two(let p, let q)\n            return q@follow\n", string.Empty },
        { "ltt-i", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f() -> i32\n    let m: i32 = 2\n    var k = m@ref\n    do\n        let n: i32 = 1\n        k = Rel.init(v: n@ref, w: m@ref).conv(n@ref)\n    return k@follow\n", "ComparisonLoanConflict_Kd: let n: i32 = 1" },
        { "retctor-i", "struct Rel {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let a = x\n    var b = y\n    return Rel.init(v: a, w: b).conv(x)\n", "UnprovenOriginRelation_Kd: return Rel.init(v: a, w: b).conv(x)" },

        // G990's D2: a named function's result clause bounds the call's solve (SPEC 15.3.6), so the call is well formed and a read that
        // needs more fails (r0i), where dev gave the call a false UnprovenConstraint_Kd.
        { "r0m-v", "struct Related {first, second}\n    origin first outlives second\n    public let left: ref/i32 during first\n    public let right: ref/i32 during second\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> Related{r}\n    origin r.first == a\n    origin r.second == b\n    $abort(\"unused\")\nfunc g(p: ref/i32) -> i32\n    let v: i32 = 1\n    let t = f(v@ref, p)\n    return 0\n", string.Empty },
        { "r0i-i", "struct Related {first, second}\n    origin first outlives second\n    public let left: ref/i32 during first\n    public let right: ref/i32 during second\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> Related{r}\n    origin r.first == a\n    origin r.second == b\n    $abort(\"unused\")\nfunc g(p: ref/i32) -> ref/i32 during p\n    let v: i32 = 1\n    let t = f(v@ref, p)\n    return t.right\n", "ComparisonLoanConflict_Kd: let v: i32 = 1 | UnsatisfiedOriginRelation_Kd: return t.right" },
        { "c0-v", "struct S {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n\nfunc make(p: ref/i32, q: ref/i32) -> S{s}\n    origin s.a == p\n    origin s.b == q\n    return S.init(p, q)\n\nfunc g(x: ref/i32, y: ref/i32) -> i32\n    let t = make(x, y)\n    return 0\n", string.Empty },
        { "c5-v", "struct Related {first, second}\n    origin first outlives second\n    public let left: ref/i32 during first\n    public let right: ref/i32 during second\ncontract C\n    associate Item(a, b) is Related{view}\n        origin view.first == a\n        origin view.second == b\nstruct S\n    Self is C\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> S.Item(a, b)\n    $abort(\"unused\")\nfunc g(p: ref/i32, q: ref/i32) -> i32\n    let t = f(p, q)\n    return 0\n", string.Empty },
        { "r0c-v", "struct Related {first, second}\n    origin first outlives second\n    public let left: ref/i32 during first\n    public let right: ref/i32 during second\nfunc f(x: ref/i32 during a, y: ref/i32 during b) -> Related{r}\n    origin r.first == a\n    origin r.second == b\n    $abort(\"unused\")\nfunc g(p: ref/i32, q: ref/i32) -> i32\n    let t = f(p, q)\n    return 0\n", string.Empty },

        // G2014: a nested Type owes its containers' clauses (NextClause), at its construction as at a call (d5-run, as the flat Type does on
        // dev), to a Closure's body that assumes them (inner-a) and through a method's result (r7-launder); c2-let: the construction's
        // solve takes them as bounds too (JoinOwnerBounds), accepted on dev and lost without it. The owner's O-835 (A) (SPEC 15.3.6): Ct's
        // clause makes the construction's slot `static`, so d5-run-i's record is the argument's fit (UnprovenOriginRelation_Kd), no longer
        // the formation proof's UnprovenConstraint_Kd at the call, and it relates the clause (CallFitRow).
        { "d5-run-i", "struct Ct {a}\n    origin a outlives static\n    public struct In\n        public let y: ref/i32 during a\n        public init(y: ref/i32 during a) => self.y = y\n        public func conv(self: ref/Self, q: ref/i32 during a) -> ref/i32 during static => q\nfunc f(x: ref/i32) -> ref/i32 during static => Ct.In.init(y: x).conv(x)\nfunc g() -> ref/i32 during static\n    let n: i32 = 7\n    return f(n@ref)\n", "UnprovenOriginRelation_Kd: func f(x: ref/i32) -> ref/i32 during static => Ct.In.init(y: x).conv(x)" },
        { "inner-a-i", "struct Outer {a, b}\n    origin a outlives b\n    public struct Inner\n        Self is Copy\n        public let p: ref/i32 during a\n        public let q: ref/i32 during b\n        public init(p: ref/i32 during a, q: ref/i32 during b)\n            self.p = p\n            self.q = q\n\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    origin y outlives x\n    let own: i32 = 7\n    var t = Outer.Inner.init(p: y, q: x)\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(own@ref)\n", "UnsatisfiedOriginRelation_Kd: return k(own@ref)" },
        { "r7-launder-i", "struct Outer{a, b}\n    origin a == b\n    public let p0: ref/i32 during a\n    public let q0: ref/i32 during b\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p0 = p\n        self.q0 = q\n    public struct Inner\n        public let p: ref/i32 during a\n        public let q: ref/i32 during b\n        public init(p: ref/i32 during a, q: ref/i32 during b)\n            self.p = p\n            self.q = q\n        public func left(self: ref/Self) -> ref/i32 during b => self.p\nfunc g(y: ref/i32, x: ref/i32) -> ref/i32 during y\n    let s = Outer.Inner.init(p: x, q: y)\n    return s.left()\nfunc h(y: ref/i32) -> i32\n    var w = y\n    if y@follow > 0\n        var own: i32 = 7\n        w = g(y, own@ref)\n    return w@follow\n", "UnprovenOriginRelation_Kd: return s.left()" },
        { "c2-let-v", "struct Rel {a, b}\n    origin a outlives b\n    public struct In\n        public let v: ref/i32 during a\n        public let w: ref/i32 during b\n        public init(v: ref/i32 during a, w: ref/i32 during b)\n            self.v = v\n            self.w = w\n        public func conv(self: ref/Self, x: ref/i32 during a) -> ref/i32 during b => x\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    let r = Rel.In.init(v: x, w: t)\n    return r.conv(x)@follow\n", string.Empty },

        // G2054: a local of a generic Copy Type with a clause is Copy: the proof no longer reads the clause over the local's regions.
        { "copy-capture-v", "struct R<T> {a, b}\n    Self is Copy\n    origin a outlives b\n    public let m: ref/T during a\n    public let n: ref/T during b\n    public init(m: ref/T during a, n: ref/T during b)\n        self.m = m\n        self.n = n\nfunc k(x: ref/i32, y: ref/i32) -> i32\n    origin y outlives x\n    let t: R<i32>{z} = R.init(m: y, n: x)\n    let g = func [t] () -> i32 => 1\n    return g()\n", string.Empty },
        { "copy-let-v", "struct R<T> {a, b}\n    Self is Copy\n    origin a outlives b\n    public let m: ref/T during a\n    public let n: ref/T during b\n    public init(m: ref/T during a, n: ref/T during b)\n        self.m = m\n        self.n = n\nfunc k(x: ref/i32, y: ref/i32) -> i32\n    origin y outlives x\n    let t = R.init(m: y, n: x)\n    let u = t\n    let v = t\n    return 1\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ClauseRowRows))]
    public void ATypesClauseOverTheBodysOriginsIsARowOfItsSite(string name, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, body + Main, records);

    // SPEC 15.2.3 ("`a outlives static` proves `a` equal to `static`"), 15.3.6 (Unless fixed by equality; PLAN G2081): a local's clause that its
    // slot outlives `static`, or an Origin the signature proves equal to it, fixes the slot as its `==` spelling does, `let` or `var`, a
    // struct's or an annotated Borrow's (SubstituteOriginEqualities): the value is Owned though a raw Place's Borrow fills the slot, whose
    // own region has no candidate, and a value held during such a Borrow fills it only where it outlives `static`, one record at the
    // initializer (the `outlives` spelling also had UnprovenConstraint_Kd at `need` before, where the slot took its candidate).
    [Theory]
    [InlineData("== static")]
    [InlineData("outlives static")]
    [InlineData("== t")]
    [InlineData("outlives t")]
    public void AClauseThatMakesItsSlotStaticFixesIt(string clause)
    {
        foreach (var local in new[] { "let", "var" })
        {
            foreach (var (initializer, slot) in new[] { ("d: D{r} = D.init(#)", "r.s"), ("d: ref/i32 = #", "d") })
            {
                Assert.Empty(Records("(*p)@ref"));
                Assert.Equal([$"UnprovenOriginRelation_Kd: {initializer[(initializer.IndexOf('=') + 2)..].Replace("#", "m", StringComparison.Ordinal)}"], Records("m"));

                string[] Records(string value) => ClauseRecords($"{local} {initializer.Replace("#", value, StringComparison.Ordinal)}\n            origin {slot} {clause}\n        need(d)\n");
            }
        }
    }

    // The same clause through a meet, which outlives `static` when each operand does (SPEC 15.3.6), and through an end whose slot another
    // clause or declaration has made `static`: a second slot of the same Type, a `let` region, and one of the enclosing body, which a
    // Closure carries; each `outlives` beside its `==` twin.
    [Theory]
    [InlineData("let e: E{r} = E.init((*p)@ref, (*p)@ref)\n            origin (r.a and r.b) # static\n        need(e)\n")]
    [InlineData("var d: D{r} = D.init((*p)@ref)\n            origin r.s # (t and t2)\n        need(d)\n")]
    [InlineData("let e: E{r} = E.init((*p)@ref, (*p)@ref)\n            origin r.a # r.b\n            origin r.b == static\n        need(e)\n")]
    [InlineData("let c = D.init(t)\n        let d: D{r} = D.init((*p)@ref)\n            origin r.s # c.s\n        need(d)\n")]
    [InlineData("let c = D.init(t)\n        let h = func [c, p] () -> ()\n            unsafe\n                let b = c.p\n                let d: D{r} = D.init((*p)@ref)\n                    origin r.s # c.s\n                need(d)\n")]
    public void AClauseOverAStaticSlotFixesItsOwn(string lines)
    {
        Assert.Empty(ClauseRecords(lines.Replace("#", "==", StringComparison.Ordinal)));
        Assert.Empty(ClauseRecords(lines.Replace("#", "outlives", StringComparison.Ordinal)));
    }

    // SPEC 15.3.6, 15.2.3, 15.6.5 (M's 12-21 14:17 ruling on RS-7f c2): a clause over a `let` region with a value per Semantics case reads its
    // value in each case (StaticEnd, EveryCaseMeet): y.s is p, or (p and a) where s is ref, and each outlives `static`, so z.s does by its
    // clause and m is Owned (se-all-v); where a case's value does not, it is not (se-all-i: a where s is ref). With two binders every case is
    // read, the middle ones included (se-mid: c where t is ref). Labels: `artifacts/units/rs-7/c1b-design/labels.md`, `rs-7/c2/land/labels.tsv`.
    [Theory]
    [InlineData("se-all-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(d: D during p, w: s/i32 during a) -> i32\n    s is owner or ref\n    origin p outlives static\n    origin a outlives static\n    let b: (D{y}, Option<s/i32 during y.s>) = (d@move, .Some(w))\n    let g: Option<D{z}> = .None\n        origin z.s outlives y.s\n    let m: Option<ref/i32 during z.s> = .None\n    need(m@move)\n    return 0\n", "")]
    [InlineData("se-all-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T>(d: D during p, w: s/i32 during a) -> i32\n    s is owner or ref\n    origin p outlives static\n    let b: (D{y}, Option<s/i32 during y.s>) = (d@move, .Some(w))\n    let g: Option<D{z}> = .None\n        origin z.s outlives y.s\n    let m: Option<ref/i32 during z.s> = .None\n    need(m@move)\n    return 0\n", "UnprovenConstraint_Kd: need(m@move)")]
    [InlineData("se-mid-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(d: D during p, w: s/i32 during a, x: t/i32 during c) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives static\n    origin a outlives static\n    origin c outlives static\n    let b: (D{y}, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (d@move, .Some(w), .Some(x))\n    let g: Option<D{z}> = .None\n        origin z.s outlives y.s\n    let m: Option<ref/i32 during z.s> = .None\n    need(m@move)\n    return 0\n", "")]
    [InlineData("se-mid-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f<s/T, t/U>(d: D during p, w: s/i32 during a, x: t/i32 during c) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin p outlives static\n    origin a outlives static\n    let b: (D{y}, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (d@move, .Some(w), .Some(x))\n    let g: Option<D{z}> = .None\n        origin z.s outlives y.s\n    let m: Option<ref/i32 during z.s> = .None\n    need(m@move)\n    return 0\n", "UnprovenConstraint_Kd: need(m@move)")]
    public void AClauseOverALetRegionWithAValuePerCaseReadsEachCase(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // An operand that is no slot of the local stays the clause's own question: `y` is not proven `static`, and the slot beside it is fixed.
    [Theory]
    [InlineData("(r.s and y) outlives static")]
    [InlineData("static == (r.s and y)")]
    public void AClauseOverAMeetFixesItsSlotsAlone(string clause)
        => Assert.Equal([$"UnprovenOriginRelation_Kd: origin {clause}"], ClauseRecords($"let d: D{{r}} = D.init((*p)@ref)\n            origin {clause}\n        need(d)\n"));

    // PLAN G2121: the fixed slot needs no candidate, so a local input with a lower bound alone is Owned by its clause.
    [Fact]
    public void AClauseFixesASlotThatHasALowerBoundAlone()
        => Assert.Empty(ClauseRecords("var g: Option<(D{k}) -> i32> = .None\n            origin k.s outlives t\n        var v: Option<ref/i32 during k.s> = .None\n        need(v@move)\n"));

    private static string[] ClauseRecords(string lines) => RawPointerSyntaxTest.Records(
        "func need<T>(t: T) -> ()\n    T is Owned\nstruct D {s}\n    Self is Copy\n    public let p: ref/i32 during s\n    public init(p: ref/i32 during s) => self.p = p\n" +
        "struct E {a, b}\n    Self is Copy\n    public let p: ref/i32 during a\n    public let q: ref/i32 during b\n    public init(p: ref/i32 during a, q: ref/i32 during b)\n        self.p = p\n        self.q = q\n" +
        "func f(x: ref/i32, y: ref/i32, t: ref/i32, t2: ref/i32, p: raw/i32)\n    origin t outlives static\n    origin t2 outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        " + lines);
}
