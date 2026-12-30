// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// A selected call's checks over an Origin at two places whose Origins are not proven equal (DECISIONS R7-M616, R7-M617; PLAN G3094, G3104, G3122). Where a region of the
// body is one of them the equality is A5's and fails at no solve, so the variable has its class's one value and no mark: the three tables. Where the premises leave the equality
// unproven it is a record and a mark, and each check over it is owed at the partners: AFailedEqualityIsFoundInEveryOrderOfItsPlaces and ACheckOverAMeetIsOwedAtAMarkedOperandsPartners.
public partial class CallOriginRelationTest
{
    private const string MarkedHead = "contract Src\n    associate It\n    associate Jt\nstruct Host<T> {origin h}\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/T\n    public let z: ref{h}/i32\ncontract Into\n    func into(self: ref/Self, w: Option<ref{x}/Self>, x: ref/i32) -> ref{x}/i32\nstruct Box {origin a}\n    Self is Into\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func into(self: ref/Self, w: Option<ref{x}/Self>, x: ref/i32) -> ref{x}/i32 => self.v\n";

    // SPEC 15.6.4 step 3, 15.6.1, 8.6.1, 15.3.6, 23.1.2 (the owner's O-831 (B); PLAN G2242): g's body assumes `T outlives y` (what the
    // formation of its parameter `Option<D<T>{y}>` uses as evidence), so `g(.None, bx@ref, q)` with T := `Box{p}` owes
    // `p outlives q`. y stands at `q` and, in the `.None` argument's Type, at a meet with a region of the body, whose equality A5 takes;
    // the condition bounds no solve, so the call owes it over y's value: through c3's projection (gen-base) and c2's formation root (dv,
    // `Need<Host<T>{b}>`), through a variable that y bounds (propz), and a Type's own premise past which Bounding read (propwf).
    // Labels: blind readers (`artifacts/units/g2242/c3/leak/blind`, `fix/blind`, `fix/review/blind2`); gen-base-i prints a dead local
    // natively on 42b629733 (`g2242/c3/leak/table.md`); dv-i, propz-i and propwf-i are blind I with no native run. Fail first on 42b629733:
    // gen-base-i, dv-i and propz-i are accepted there; propwf-i is refused there too.
    public static TheoryData<string, string, string> ChecksOverAMarkedVariable => new()
    {
        { "gen-base-i", MarkedHead + "struct D<T> {origin b}\n    public let f: (Host<T>{b}.(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32) -> ref{y}/i32\n    T is Into\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q)" },
        { "gen-base-v", MarkedHead + "struct D<T> {origin b}\n    public let f: (Host<T>{b}.(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32) -> ref{y}/i32\n    T is Into\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    p outlives q\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q)\n", string.Empty },
        { "dv-i", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {origin b}\n    public let f: Option<Need<Host<T>{b}>>\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32) -> ref{y}/i32\n    T is Into\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q)" },
        { "dv-v", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {origin b}\n    public let f: Option<Need<Host<T>{b}>>\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32) -> ref{y}/i32\n    T is Into\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    p outlives q\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q)\n", string.Empty },
        { "propz-i", MarkedHead + "struct D<T> {origin b}\n    public let f: (Host<T>{b}.(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32, z: ref/i32) -> ref{y}/i32\n    T is Into\n    z outlives y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32, w: ref/i32) -> ref{q}/i32\n    w outlives q\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q, w)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q, w)" },
        { "propz-v", MarkedHead + "struct D<T> {origin b}\n    public let f: (Host<T>{b}.(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{y}>, x: ref/T, y: ref/i32, z: ref/i32) -> ref{y}/i32\n    T is Into\n    z outlives y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32, w: ref/i32) -> ref{q}/i32\n    p outlives q\n    w outlives q\n    let bx: Box{p} = Box.init(p)\n    return g(.None, bx@ref, q, w)\n", string.Empty },
        { "propwf-i", MarkedHead + "struct D4<T> {origin b}\n    public let r: Option<ref{b}/T>\n    public let f: (Host<i32>{b}.(Src).It) -> i32\nstruct E {origin m}\n    public let f: (Host<i32>{m}.(Src).It) -> i32\nfunc g<T>(s: Option<D4<T>{y}>, e: Option<E{y}>, x: ref/T, y: ref/i32) -> ref{y}/i32\n    T is Into\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let bx: Box{p} = Box.init(p)\n    return g(.None, .None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, .None, bx@ref, q)" },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMarkedVariable))]
    public void ACheckOverAMarkedVariableReadsItsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 (`(a and b) outlives c` exactly when `a outlives c` and `b outlives c`), 15.6.4 step 3, 15.6.1 (PLAN G3094): a call's check
    // whose longer end is a meet with `a`, which stands at two regions of the body or at one and `q`, is owed of each operand: a formation
    // premise's (`H`'s and `Cu`'s Field relates the whole Type argument to `b`: fl, lp) and a clause's (cl-l, lc). lp and lc give p's Borrow
    // back as q's where nothing states `p outlives q`. A meet at the shorter end is never split (sh, cl-s), nor one in an equality (em): it is
    // read whole, `a` at its class's value (PLAN G3104). Labels: lp-m-i and lc-m-i blind I (.92, .93; `artifacts/units/joint3/cursor`), the
    // others their author's. Fail first: a located limit on ab8cd44d81 (all nine); 11f279d73 accepts all but em-i, and sh-i reads freed
    // storage natively there. An operand that is marked: ACheckOverAMeetIsOwedAtAMarkedOperandsPartners.
    public static TheoryData<string, string, string> ChecksOverAMeetWithAMarkedOperand => new()
    {
        { "fl-aak-v", "struct H<T> {origin c}\n    public let r: ref{c}/T\n    public init(r: ref{c}/T) => self.r = r\nfunc tch(c: uniq/H<(ref{origin a}/i32, ref{a}/i32, ref{origin k}/i32)>{origin b}) => ()\nfunc f()\n    let q: i32 = 3\n    let z: i32 = 4\n    let t = (q@ref, z@ref, z@ref)\n    var h = H.init(t@ref)\n    tch(h@uniq)\n", string.Empty },
        { "cl-l-v", "func g(x: uniq/ref{origin a}/i32, z: uniq/ref{a}/i32, v: ref{origin k}/i32, y: ref{origin b}/i32)\n    (a and k) outlives b\nfunc f()\n    let q: i32 = 3\n    let r: i32 = 4\n    var s = q@ref\n    var t = r@ref\n    g(s@uniq, t@uniq, q@ref, r@ref)\n", string.Empty },
        { "lp-m-i", "struct Cu<T> {origin c}\n    internal let p: raw/T\n    internal let l: Loan<uniq{c}/T>\n    public init(x: uniq{c}/T)\n        unsafe => self.p = x@follow@raw\n        self.l = Loan.init(x@move)\nfunc g(w: Option<Cu<(ref{origin a}/i32, ref{origin k}/i32)>{origin b}>, x: uniq/ref{a}/i32, z: uniq/ref{a}/i32, y: ref{b}/i32) -> ref{b}/i32\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    var s = p\n    var t = p\n    return g(.None, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(.None, s@uniq, t@uniq, q)" },
        { "lc-m-i", "func g(v: ref{origin k}/i32, x: uniq/ref{origin a}/i32, z: uniq/ref{a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    (a and k) outlives b\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    var s = p\n    var t = p\n    return g(q, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(q, s@uniq, t@uniq, q)" },
        { "sh-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{a and k0}/i32\n    b outlives (a and k0)\n    return w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    p outlives q\n    var ru: ref/i32 = s\n    var rv: ref/i32 = s\n    o@follow = f(ru@uniq, rv@uniq, s, t)\n", string.Empty },
        { "sh-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{a and k0}/i32\n    b outlives (a and k0)\n    return w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    var ru: ref/i32 = s\n    var rv: ref/i32 = s\n    o@follow = f(ru@uniq, rv@uniq, s, t)\n", "UnprovenOriginRelation_Kd: o@follow = f(ru@uniq, rv@uniq, s, t)" },
        { "em-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, o: uniq/ref{origin b}/i32) -> ()\n    (a and k0) outlives b\n    b outlives (a and k0)\n    o@follow = u@follow\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    p outlives q\n    var ru: ref/i32 = t\n    var rv: ref/i32 = s\n    f(ru@uniq, rv@uniq, s, o)\n", string.Empty },
        { "em-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, o: uniq/ref{origin b}/i32) -> ()\n    (a and k0) outlives b\n    b outlives (a and k0)\n    o@follow = u@follow\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    var ru: ref/i32 = t\n    var rv: ref/i32 = s\n    f(ru@uniq, rv@uniq, s, o)\n", "UnprovenOriginRelation_Kd: f(ru@uniq, rv@uniq, s, o)" },
        { "cl-s-v", "func g(x: uniq/ref{origin a}/i32, z: uniq/ref{a}/i32, v: ref{origin k}/i32, y: ref{origin b}/i32)\n    b outlives (a and k)\nfunc f()\n    let q: i32 = 3\n    let r: i32 = 4\n    var s = q@ref\n    var t = r@ref\n    g(s@uniq, t@uniq, q@ref, r@ref)\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMeetWithAMarkedOperand))]
    public void ACheckOverAMeetReadsEachMarkedOperandsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 15.6.4 step 3, 23.1.2 (PLAN G3094): `a` stands at p and at r, two Origins of the caller, so `r == p` is a record and marks it. What `H`'s Field needs at
    // `.None`, `(a and k) outlives b`, is owed of m and, in a's place, of both p and r; with these three stated the equality's record is the only one. Labels: their author's, a
    // reader's (`artifacts/units/g3094/rvc/p12/lp-i`, `lp-b-i`). Fail first on bb9527d06: the first has the equality's record alone there.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd 7:10 | UnprovenOriginRelation_Kd 7:13 | UnprovenOriginRelation_Kd 7:13 | UnprovenOriginRelation_Kd 7:13")]
    [InlineData("    p outlives q\n    r outlives q\n    m outlives q\n", "UnprovenOriginRelation_Kd 10:10")]
    public void ACheckOverAMeetIsOwedAtAMarkedOperandsPartners(string given, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(
            "struct H<T> {origin c}\n    public let r: ref{c}/T\n    public init(r: ref{c}/T) => self.r = r\n" +
            "func g(x: uniq/ref{origin a}/i32, z: uniq/ref{a}/i32, w: Option<H<(ref{a}/i32, ref{origin k}/i32)>{origin b}>, v: ref{k}/i32, y: uniq/ref{b}/i32)\n    ()\n" +
            $"func k(s: uniq/ref{{origin p}}/i32, t: uniq/ref{{origin r}}/i32, v: ref{{origin m}}/i32, y: uniq/ref{{origin q}}/i32)\n{given}    g(s, t, .None, v, y)\n" + Main)
            .Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"; the candidate is the meet of every
    // upper bound), 15.6.1 (PLAN G3104): m is tied each way to `a`, which two arguments fix, so m is a's partner and the argument at m is judged
    // at it (mf-oo, without and with a meet over `a`; ctv: m contravariant), as where both lines between m and a stand; and b, which `a` or `(a and k0)`
    // outlives, is shortened by it, so the result keeps the Borrow in r2 (one-w-ls, w-ls: -i reads it after the write). a's value is q,
    // whichever argument states it first, so the lower bounds e and q of the contravariant m's are ordered by `q outlives e` (ch-no, ch-on),
    // also where m, c and a are on a cycle of three (cy). Labels: mf-oo-*-i and w-ls-v blind (`artifacts/units/f-blind-1225ce`), ch and cy
    // blind in their other argument order, the others their author's (`artifacts/units/g3094/labels2.tsv`). Fail first on ad85034f93: the -i
    // of mf-oo (each reads freed storage natively) and ctv are accepted there, the other -i have a second, false record or another place, and
    // the -v of one-w-ls, w-ls, ch and cy have a false record.
    // same-owe (its author's): u and w, `let` regions that take no later bound, fix `a` at one region, so the call `same` owes nothing where m is `ref`: j
    // outlives a, and nothing asks for `a outlives j`; without the test in Owe, -v is refused at `tie` and -i has a second, false record.
    public static TheoryData<string, string, string> CallsWithAVariableTiedToAMarkedOne => new()
    {
        { "mf-oo-nm-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin m}/i32, n: Option<ref{origin d}/i32>) -> ()\n    m outlives a\n    a outlives m\n    u@follow = w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", "UnprovenOriginRelation_Kd: f(o, rv@uniq, s, t, .None)" },
        { "mf-oo-nm-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin m}/i32, n: Option<ref{origin d}/i32>) -> ()\n    m outlives a\n    a outlives m\n    u@follow = w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    p outlives q\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", string.Empty },
        { "mf-oo-mt-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin m}/i32, n: Option<ref{origin d}/i32>) -> ()\n    m outlives a\n    a outlives m\n    (a and k0) outlives d\n    u@follow = w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", "UnprovenOriginRelation_Kd: f(o, rv@uniq, s, t, .None)" },
        { "mf-oo-mt-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin m}/i32, n: Option<ref{origin d}/i32>) -> ()\n    m outlives a\n    a outlives m\n    (a and k0) outlives d\n    u@follow = w\nfunc g(o: uniq/ref{origin q}/i32, s: ref{q}/i32, t: ref{origin p}/i32)\n    p outlives q\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", string.Empty },
        { "ctv-i", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, h: ref/Sink{origin z}) -> ()\n    z outlives a\n    a outlives z\n    (h.h)(u@follow)\nfunc g(o: uniq/ref{origin p}/i32, s: ref{p}/i32, keep: uniq/ref{origin q}/i32)\n    var rv: ref/i32 = s\n    let put = Sink.init(func (x: ref{q}/i32) => ())\n    f(o, rv@uniq, put@ref)\n", "UnprovenOriginRelation_Kd: f(o, rv@uniq, put@ref)" },
        { "ctv-v", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, h: ref/Sink{origin z}) -> ()\n    z outlives a\n    a outlives z\n    (h.h)(u@follow)\nfunc g(o: uniq/ref{origin p}/i32, s: ref{p}/i32, keep: uniq/ref{origin q}/i32)\n    p outlives q\n    var rv: ref/i32 = s\n    let put = Sink.init(func (x: ref{q}/i32) => ())\n    f(o, rv@uniq, put@ref)\n", string.Empty },
        { "ch-no-v", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref{origin a}/i32>), v: uniq/(Option<ref{a}/i32>), h2: ref/Sink{origin y}, h: ref/Sink{origin z}) -> ()\n    y outlives a\n    z outlives y\n    ()\nfunc g(o: uniq/(Option<ref{origin q}/i32>), keep: ref{origin e}/i32, put: ref/Sink{e})\n    q outlives e\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, put, put)\n", string.Empty },
        { "ch-on-v", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref{origin a}/i32>), v: uniq/(Option<ref{a}/i32>), h2: ref/Sink{origin y}, h: ref/Sink{origin z}) -> ()\n    y outlives a\n    z outlives y\n    ()\nfunc g(o: uniq/(Option<ref{origin q}/i32>), keep: ref{origin e}/i32, put: ref/Sink{e})\n    q outlives e\n    var r: Option<ref/i32> = .None\n    f(o, r@uniq, put, put)\n", string.Empty },
        { "cy-no-v", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref{origin a}/i32>), v: uniq/(Option<ref{a}/i32>), n: Option<ref{origin c}/i32>, h: ref/Sink{origin z}) -> ()\n    z outlives c\n    c outlives a\n    a outlives z\n    ()\nfunc g(o: uniq/(Option<ref{origin q}/i32>), keep: ref{origin e}/i32, put: ref/Sink{e})\n    q outlives e\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, .None, put)\n", string.Empty },
        { "cy-no-i", "struct Sink {origin m}\n    public let h: (ref{m}/i32) -> ()\n    public init(h: (ref{m}/i32) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref{origin a}/i32>), v: uniq/(Option<ref{a}/i32>), n: Option<ref{origin c}/i32>, h: ref/Sink{origin z}) -> ()\n    z outlives c\n    c outlives a\n    a outlives z\n    ()\nfunc g(o: uniq/(Option<ref{origin q}/i32>), keep: ref{origin e}/i32, put: ref/Sink{e})\n    e outlives q\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, .None, put)\n", "UnprovenOriginRelation_Kd: f(r@uniq, o, .None, put)" },
        { "one-w-ls-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{b}/i32\n    a outlives b\n    return v@follow\nfunc g(c: uniq{origin p}/Array<i32>, s: ref{origin o}/i32) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return r@follow\n", "ComparisonLoanConflict_Kd: c@follow = [1, 2, 3, 4]" },
        { "one-w-ls-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{b}/i32\n    a outlives b\n    return v@follow\nfunc g(c: uniq{origin p}/Array<i32>, s: ref{origin o}/i32) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    let got: i32 = r@follow\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return got\n", string.Empty },
        { "w-ls-i", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{b}/i32\n    (a and k0) outlives b\n    return v@follow\nfunc g(c: uniq{origin p}/Array<i32>, s: ref{origin o}/i32) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return r@follow\n", "ComparisonLoanConflict_Kd: c@follow = [1, 2, 3, 4]" },
        { "w-ls-v", "func f(u: uniq/ref{origin a}/i32, v: uniq/ref{a}/i32, k: ref{origin k0}/i32, w: ref{origin b}/i32) -> ref{b}/i32\n    (a and k0) outlives b\n    return v@follow\nfunc g(c: uniq{origin p}/Array<i32>, s: ref{origin o}/i32) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    let got: i32 = r@follow\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return got\n", string.Empty },
        { "same-owe-v", "func same<m/T>(x: ref/Option<uniq{origin b1}/Option<ref{origin a}/i32>>, y: ref/Option<uniq{origin b2}/Option<ref{a}/i32>>, z: Option<m{a}/T>) -> ()\n    m is owner or ref\n    ()\nfunc tie(x: ref/Option<uniq{origin b3}/Option<ref{origin a}/i32>>, o: ref{a}/i32) -> ()\n    ()\nfunc k<m/T>(o: ref/i32, z: Option<m{origin j}/T>) -> ()\n    m is owner or ref\n    let u: Option<uniq/Option<ref/i32>> = .None\n    let w: Option<uniq/Option<ref/i32>> = .None\n    same(u@ref, w@ref, z@move)\n    tie(u@ref, o)\n", string.Empty },
        { "same-owe-i", "func same<m/T>(x: ref/Option<uniq{origin b1}/Option<ref{origin a}/i32>>, y: ref/Option<uniq{origin b2}/Option<ref{a}/i32>>, z: Option<m{a}/T>) -> ()\n    m is owner or ref\n    ()\nfunc tie(x: ref/Option<uniq{origin b3}/Option<ref{origin a}/i32>>, o: ref{a}/i32) -> ()\n    ()\nfunc under(x: ref/Option<uniq{origin b4}/Option<ref{origin a}/i32>>, q: uniq/ref{origin c}/i32) -> ()\n    a outlives c\n    ()\nfunc k<m/T>(o: ref/i32, q: uniq/ref{origin h}/i32, z: Option<m{origin j}/T>) -> ()\n    m is owner or ref\n    let u: Option<uniq/Option<ref/i32>> = .None\n    let w: Option<uniq/Option<ref/i32>> = .None\n    same(u@ref, w@ref, z@move)\n    tie(u@ref, o)\n    under(u@ref, q)\n", "UnprovenOriginRelation_Kd: under(u@ref, q)" },
    };

    [Theory]
    [MemberData(nameof(CallsWithAVariableTiedToAMarkedOne))]
    public void AVariableTiedToAMarkedOneIsFixedOrShortenedByIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 15.6.1, 23.1.2 (PLAN G3104): three places of one Origin v, two of them at Origins that the premises decide, `a` and `b`, one at a
    // region of the body, r. `a == b` fails, so v is marked in every order of the places, and `v outlives c` is owed of both: a record at the
    // first argument, which names v, beside the equality's own at the second of e1 and e2. x1 and x2: the same through a `let` region, which
    // the body reads as its value. Labels: `artifacts/units/joint3/o1128-read/p12/eq-r-*` (Back's), the others their author's. Fail first with
    // the places asked against the first alone: (r, e1, e2) and (r, x1, x2) lose the record at the first argument.
    [Theory]
    [InlineData("r", "e1", "e2", "", "UnprovenOriginRelation_Kd 14:10 | UnprovenOriginRelation_Kd 14:27")]
    [InlineData("e1", "r", "e2", "", "UnprovenOriginRelation_Kd 14:10 | UnprovenOriginRelation_Kd 14:27")]
    [InlineData("e1", "e2", "r", "", "UnprovenOriginRelation_Kd 14:10 | UnprovenOriginRelation_Kd 14:19")]
    [InlineData("r", "x1", "x2", "", "UnprovenOriginRelation_Kd 14:10 | UnprovenOriginRelation_Kd 14:27")]
    [InlineData("r", "e1", "e2", "    a outlives b\n    b outlives a\n", "")]
    [InlineData("e1", "e2", "r", "    a outlives b\n    b outlives a\n", "")]
    [InlineData("r", "x1", "x2", "    a outlives b\n    b outlives a\n", "")]
    public void AFailedEqualityIsFoundInEveryOrderOfItsPlaces(string first, string second, string third, string given, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(
            "func putq(s: uniq/ref{origin v}/i32, t: uniq/ref{v}/i32, u: uniq/ref{v}/i32, x: uniq/ref{origin q}/i32) -> ()\n    v outlives q\n    ()\n" +
            $"func caller(a: ref/i32, b: ref/i32, c: ref/i32) -> ()\n{given}    a outlives c\n    var r = a\n    var e1: ref{{a}}/i32 = a\n    var e2: ref{{b}}/i32 = b\n" +
            $"    let la = a\n    let lb = b\n    var x1: ref{{la}}/i32 = a\n    var x2: ref{{lb}}/i32 = b\n    var e3: ref{{c}}/i32 = c\n    putq({first}@uniq, {second}@uniq, {third}@uniq, e3@uniq)\n" + Main)
            .Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // SPEC 15.6.1, 15.3.7, 15.6.5 (PLAN G3104, G3122): a comparison whose Origin `a` stands at a region of the body, m0, and at `q`. Their equality
    // bounds the region and is no failed one, so `a` still bounds what the implementation relates to it: `p0`, which the required input fixes
    // (cm), and the result's Origin, `d` below it (co-d) or `a` itself (co-a). Labels: blind, batch 1225cw (the programs of
    // `artifacts/units/g3094/rvc/{p3,p4}`, with a Droppable type). Fail first on eb27ba6c00: each -v is an UnprovenOriginContract_Kd there.
    public static TheoryData<string, string, string> ComparisonsOverARegionsPlace => new()
    {
        { "cm-Rq-i", "func put(x: ref{origin p0}/i32, y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ()\n    p0 outlives a\n    y0@follow = x\n    y1@follow = x\nfunc k(b: ref{origin p}/i32, o: uniq/ref{origin q}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    var m0: ref/i32 = c\n    let f: (ref{p}/i32, uniq/ref{m0}/i32, uniq/ref{q}/i32) -> () = put\n    f(b, m0@uniq, o)\n", "UnprovenOriginContract_Kd: let f: (ref{p}/i32, uniq/ref{m0}/i32, uniq/ref{q}/i32) -> () = put" },
        { "cm-Rq-v", "func put(x: ref{origin p0}/i32, y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ()\n    p0 outlives a\n    y0@follow = x\n    y1@follow = x\nfunc k(b: ref{origin p}/i32, o: uniq/ref{origin q}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    p outlives q\n    var m0: ref/i32 = c\n    let f: (ref{p}/i32, uniq/ref{m0}/i32, uniq/ref{q}/i32) -> () = put\n    f(b, m0@uniq, o)\n", string.Empty },
        { "co-d-Rq-i", "func take(y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ref{origin d}/i32\n    a outlives d\n    return y1@follow\nfunc k(o: uniq/ref{origin q}/i32, w: uniq/ref{origin w0}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    k0 outlives w0\n    var m0: ref/i32 = c\n    let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take\n    w@follow = f(m0@uniq, o)\n", "UnprovenOriginContract_Kd: let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take" },
        { "co-d-Rq-v", "func take(y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ref{origin d}/i32\n    a outlives d\n    return y1@follow\nfunc k(o: uniq/ref{origin q}/i32, w: uniq/ref{origin w0}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    k0 outlives w0\n    q outlives w0\n    var m0: ref/i32 = c\n    let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take\n    w@follow = f(m0@uniq, o)\n", string.Empty },
        { "co-a-Rq-i", "func take(y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ref{a}/i32\n    return y1@follow\nfunc k(o: uniq/ref{origin q}/i32, w: uniq/ref{origin w0}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    k0 outlives w0\n    var m0: ref/i32 = c\n    let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take\n    w@follow = f(m0@uniq, o)\n", "UnprovenOriginContract_Kd: let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take" },
        { "co-a-Rq-v", "func take(y0: uniq/ref{origin a}/i32, y1: uniq/ref{a}/i32) -> ref{a}/i32\n    return y1@follow\nfunc k(o: uniq/ref{origin q}/i32, w: uniq/ref{origin w0}/i32, c: ref{origin k0}/i32) -> ()\n    k0 outlives q\n    k0 outlives w0\n    q outlives w0\n    var m0: ref/i32 = c\n    let f: (uniq/ref{m0}/i32, uniq/ref{q}/i32) -> ref{w0}/i32 = take\n    w@follow = f(m0@uniq, o)\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ComparisonsOverARegionsPlace))]
    public void AComparisonOverARegionsPlaceKeepsItsBounds(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // DECISIONS Q13, R7-M617 (PLAN's class-4 row, O-665 (2); PLAN G3122): `D3{y}` with `x outlives y` and the argument p. y's partners
    // are the caller's `q` and, at `.None`, a meet with a region of the body, so no equality fails at the call and `p outlives q` is reported
    // once, as on 42b629733 (three records while a mark stood over such a meet).
    [Fact]
    public void AFailedEqualityIsReportedAtEachClauseOverItsClass()
        => Assert.Equal(1, DiagnosticCorpus.Check("contract Src\n    associate It\nstruct Hz {origin h}\n    Self is Src\n    associate Src.It is i32\n    public let z: ref{h}/i32\nstruct D3 {origin b}\n    public let f: (Hz{b}.(Src).It) -> i32\nfunc g(s: Option<D3{y}>, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    x outlives y\n    return x\nfunc k(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    return g(.None, p, q)\n" + Main).Diagnostics.Count(static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd)));

    // SPEC 10.8, 15.3.6, 23.1.2 (R7-M617): x and y owe `a == b` for T's Origin, v and w `a == e` for V's. q is one with T's, so the clause is owed at a and at b, and never
    // at e, though both slots take the value a. Labels: `artifacts/units/r7-start/rv-q1522.md` (F1, F2).
    [Theory]
    [InlineData("v, w", "    o outlives a\n    o outlives b\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData("w, v", "    o outlives a\n    o outlives b\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData("v, w", "    o outlives a\n", "3*UnprovenOriginRelation_Kd")]
    public void AClauseIsOwedAtItsOwnClassesPartnersWhereTwoSlotsTakeOneValue(string second, string given, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "func st<T, V>(f: (uniq/ref{q}/i32, T) -> (), x: T, y: T, v: uniq/V, w: uniq/V, q0: Option<ref{origin q}/i32>, z: ref{origin g}/i32) -> ()\n    g outlives q\n    return ()\n" +
            "func h2(a: uniq/ref{origin k}/i32, b: uniq/ref{k}/i32) -> () => ()\n" +
            "func k(e2: ref{origin o}/i32, x: uniq/ref{origin a}/i32, y: uniq/ref{origin b}/i32, v: uniq/ref{a}/i32, w: uniq/ref{origin e}/i32) -> ()\n" +
            $"{given}    st(h2, x, y, {second}, .None, e2)\n" + Main));

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"; "The proven equality"), 8.15.2: a class has one candidate in each case, from the bounds of
    // all its members there. class: wd's slot is x0 (`C{x0}`), a where s is a borrow and c where not. cycle: n and m are one, p by the argument that waits. static: `h == static` fixes h and leaves a0 to
    // its bounds, z where s is an owner; static-class: `a0 == static` fixes the class, and wa needs `a outlives static` where s is a borrow.
    // Labels, blind: .90 / .86, .89, .90 / .90, .91 / .94 (1225-m-rv, -ro, -qo, -qp).
    [Theory]
    [InlineData("class-v", Waits + Takes + "func pick<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/i32>, wd: C{x0}) -> ref{x0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + LowCaller, "    y outlives c\n", "")]
    [InlineData("class-i", Waits + Takes + "func pick<s2/U>(wa: s2{origin x0}/U, we: Option<ref{x0}/i32>, wd: C{x0}) -> ref{x0}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n" + LowCaller, "", "UnprovenOriginRelation_Kd: let g: Option<ref{t}/i32> = .Some(wy)")]
    [InlineData("cycle-i", Takes + "func cy(e: C{origin m}) -> Option<ref{origin n}/i32>\n    n outlives m\n    m outlives n\n    return .None\nfunc f(a: C{origin p}, b: C{origin q}, w: ref/i32, c: bool) -> i32\n    p outlives q\n    let r = cy(if c => a@move else => b@move)\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    [InlineData("static-v", ResultPremiseTest.Convs + ResultPremiseTest.ConvSink + "    h outlives static\n    static outlives h\n" + ResultPremiseTest.ConvEnds + "    return idc()\n" + ResultPremiseTest.ConvCaller + ResultPremiseTest.ConvCall + ResultPremiseTest.ConvRead, "    y outlives a\n    y outlives z\n", "")]
    [InlineData("static-i", ResultPremiseTest.Convs + ResultPremiseTest.ConvSink + "    h outlives static\n    static outlives h\n" + ResultPremiseTest.ConvEnds + "    return idc()\n" + ResultPremiseTest.ConvCaller + ResultPremiseTest.ConvCall + ResultPremiseTest.ConvRead, "    y outlives a\n    y outlives c\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    [InlineData("static-class-v", ResultPremiseTest.Convs + "func sink<s2/U>(wa: s2{origin a0}/U, wb: Conv{o: a0}) -> i32\n    s2 is owner or ref\n    a0 outlives static\n    static outlives a0\n    return 7\nfunc f<s/T>(wa: s{origin a}/i32#) -> i32\n    s is owner or ref\n    let gc = idc()\n    return sink(wa@move, gc@move)\n", ", wm: Option<s{static}/ref{a}/i32>", "")]
    [InlineData("static-class-i", ResultPremiseTest.Convs + "func sink<s2/U>(wa: s2{origin a0}/U, wb: Conv{o: a0}) -> i32\n    s2 is owner or ref\n    a0 outlives static\n    static outlives a0\n    return 7\nfunc f<s/T>(wa: s{origin a}/i32#) -> i32\n    s is owner or ref\n    let gc = idc()\n    return sink(wa@move, gc@move)\n", "", "UnprovenOriginRelation_Kd: return sink(wa@move, gc@move)")]
    public void AnEqualityClassHasOneCandidateInEachCase(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // SPEC 10.1, 15.3.6, 10.8, 8.3 (the owner's O-1183 (B), O-1228 (A), O-1242 (A)): Origins that equalities bind to one variable decide no selection, whatever their order and whether they
    // are proven equal or not: `T is not Owned` stands and the call is ambiguous (param-*), also over a `var` local's region, whatever a later line does to it (var-*), one without a
    // candidate (none) and case, where v holds o where s is ref alone. swap: a call that needs no value stays as it is.
    // type, one: `T is not U` over Types that differ in Origins alone is refuted, so the other function is selected, also where two lines make two variables one.
    // item-member: no Type of the trial reads the value either (PLAN G3388); the selected call's result does (dev de47aa4aa: InternalInvariant_Kd beside the record).
    [Theory]
    [InlineData("param-pq", "a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>", "    return f(a@move, b@move)\n", "AmbiguousBinding_Kd: return f(a@move, b@move)")]
    [InlineData("param-qp", "a: Inv<ref{origin q}/i32>, b: Inv<ref{origin p}/i32>", "    return f(a@move, b@move)\n", "AmbiguousBinding_Kd: return f(a@move, b@move)")]
    [InlineData("param-equal", "a: Inv<ref{origin p}/i32>, b: Inv<ref{static}/i32>", "    return f(a@move, b@move)\n", "AmbiguousBinding_Kd: return f(a@move, b@move)")]
    [InlineData("none", "a: Inv<ref{origin p}/i32>", "    let b = Inv<ref/i32>.init()\n    return f(a@move, b@move)\n", "AmbiguousBinding_Kd: return f(a@move, b@move)")]
    [InlineData("var-pq", "x: ref{origin p}/i32, y: ref/i32", "    var a = x\n    var b = y\n    return g(a@uniq, b@uniq)\n", "AmbiguousBinding_Kd: return g(a@uniq, b@uniq)")]
    [InlineData("var-qp", "x: ref/i32, y: ref{origin p}/i32", "    var a = x\n    var b = y\n    return g(a@uniq, b@uniq)\n", "AmbiguousBinding_Kd: return g(a@uniq, b@uniq)")]
    [InlineData("var-later", "x: ref{origin p}/i32, y: ref/i32", "    var a = x\n    var b = y\n    let r = g(a@uniq, b@uniq)\n    b = x\n    return r\n", "AmbiguousBinding_Kd: let r = g(a@uniq, b@uniq)")]
    [InlineData("var-equal", "x: ref{origin p}/i32, y: ref{static}/i32", "    var a = x\n    var b = y\n    return g(a@uniq, b@uniq)\n", "AmbiguousBinding_Kd: return g(a@uniq, b@uniq)")]
    [InlineData("swap", "x: ref{origin p}/i32, y: ref/i32", "    var a = x\n    var b = y\n    return swap(a@uniq, b@uniq)\n", "")]
    [InlineData("type-pq", "a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32", "    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{x}/i32>, t: ref/C) -> i32\n    C is not (ref{x}/i32)\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D) -> i32 => 1\n", "")]
    [InlineData("type-qp", "a: Inv<ref{origin q}/i32>, b: Inv<ref{origin p}/i32>, e: ref{p}/i32", "    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{x}/i32>, t: ref/C) -> i32\n    C is not (ref{x}/i32)\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D) -> i32 => 1\n", "")]
    [InlineData("one-pq", "a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>, e: ref{p}/i32", "    return k(a@move, b@move, e@ref)\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>, t: ref/C) -> i32\n    C is not (ref{x}/i32)\n    x outlives y\n    y outlives x\n    return 0\nfunc k<D, U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, t: ref/D) -> i32 => 1\n", "")]
    [InlineData("item-member", "a: Inv<ref{origin p}/i32>, b: Inv<ref{origin q}/i32>", "    return k(a@move, b@move, M<ref{p}/i32>.init()@ref).v\ncontract K<T>\n    associate Item\nstruct N\n    public let v: i32\n    public init() => self.v = 1\nstruct M<T>\n    Self is K<T>\n    associate Item is N\n    public init() => ()\nfunc k<C>(a: Inv<ref{origin x}/i32>, b: Inv<ref{x}/i32>, t: ref/C) -> C.Item\n    C is K<ref{x}/i32>\n    return $abort(\"no\")\n", "UnprovenOriginRelation_Kd: return k(a@move, b@move, M<ref{p}/i32>.init()@ref).v")]
    [InlineData("case", "x: ref{origin p}/i32", "    return 0\nfunc h<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc h<U, V>(a: Inv<U>, b: Inv<V>) -> i32 => 1\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc cased<s/W>(x: s{origin o}/W, y: Inv<s{static}/W>) -> i32\n    s is owner or ref\n    W is Owned\n    var v = x@move\n    let k = wrap(v@move)\n    return h(k@move, y@move)\n", "AmbiguousBinding_Kd: return h(k@move, y@move)")]
    public void AVariableThatSeveralOriginsFixHasNoValueWhileAConstraintIsJudged(string form, string inputs, string body, string records)
    {
        var program = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
            "func f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\n" +
            "func g<T>(a: uniq/T, b: uniq/T) -> i32\n    T is not Owned\n    return 0\nfunc g<U, V>(a: uniq/ref{origin x}/U, b: uniq/ref{origin y}/V) -> i32 => 1\n" +
            $"func swap<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Copy\n    return 1\nfunc host({inputs}) -> i32\n    p outlives static\n{body}";
        CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);
    }

    // SPEC 10.1, 15.3.6, 10.8 (PLAN G3564, G3335; the owner's O-1228 (A), O-1242 (A)): where equalities bind T to several `var` regions of the body, no region is read until a candidate is
    // selected: `T is not Owned` stands and the call is ambiguous, whichever region comes first, whether they end at `static` (`#` is s) or not (q, `#1` is q1), and whatever a later line
    // does (late). meet, meets: a meet that names a region beside one, and two. fixed, fixed-last: a fixed Origin beside a meet of regions; fixed-meet: beside a region and a meet that
    // holds q1. callable: one of them is a Function Type's input. The rule's own labels; an answer for each order where the first partner's value is read.
    [Theory]
    [InlineData("uniq", "g({0}@uniq, {1}@uniq)", "#", "#")]
    [InlineData("three", "f(Inv<ref{{v}}/i32>.init(), Inv<ref{{{0}}}/i32>.init(), Inv<ref{{{1}}}/i32>.init())", "#", "#")]
    [InlineData("late", "f(Inv<ref{{{0}}}/i32>.init(), Inv<ref{{{1}}}/i32>.init())", "s", "#")]
    [InlineData("meet", "f(Inv<ref{{{0}}}/i32>.init(), Inv<ref{{{1} and #1}}/i32>.init())", "s", "s")]
    [InlineData("meets", "f(Inv<ref{{v and w}}/i32>.init(), Inv<ref{{{0} and #1}}/i32>.init())", "s", "s")]
    [InlineData("fixed", "f(Inv<ref{{#1}}/i32>.init(), Inv<ref{{{0} and {1}}}/i32>.init())", "s", "s")]
    [InlineData("fixed-last", "f(Inv<ref{{{0} and {1}}}/i32>.init(), Inv<ref{{#1}}/i32>.init())", "s", "s")]
    [InlineData("fixed-meet", "f(Inv<ref{{static}}/i32>.init(), Inv<ref{{{0}}}/i32>.init(), Inv<ref{{{1} and #1}}/i32>.init())", "s", "s")]
    [InlineData("callable", "h(func [] (x: uniq/ref{{{0}}}/i32) -> i32 => 0, {1}@uniq)", "#", "#")]
    public void AConstraintReadsNoRegionThatEqualitiesBindToOneVariable(string form, string use, string source, string later)
    {
        foreach (var (first, second) in ((string, string)[])[("v", "w"), ("w", "v")])
        {
            foreach (var end in (string[])["q", "s"])
            {
                var call = End(string.Format(System.Globalization.CultureInfo.InvariantCulture, use, first, second));
                var program = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" +
                    "func f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\n" +
                    "func f<T>(a: Inv<T>, b: Inv<T>, c: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>, c: Inv<ref{origin z}/W>) -> i32 => 1\n" +
                    "func g<T>(a: uniq/T, b: uniq/T) -> i32\n    T is not Owned\n    return 0\nfunc g<U, V>(a: uniq/ref{origin x}/U, b: uniq/ref{origin y}/V) -> i32 => 1\n" +
                    "func h<T>(a: (uniq/T) -> i32, b: uniq/T) -> i32\n    T is not Owned\n    return 0\nfunc h<F, V>(a: F, b: uniq/ref{origin y}/V) -> i32 => 1\n" +
                    $"func host(s: ref{{static}}/i32, q: ref{{origin q1}}/i32) -> i32\n    var v = s\n    var w = {End(source)}\n    let r = {call}\n    v = s\n    w = {End(later)}\n    return r\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form} {first}{second} {end}", program + Main, $"AmbiguousBinding_Kd: let r = {call}");

                string End(string text) => text.Replace("#1", end == "s" ? "static" : "q1", StringComparison.Ordinal).Replace("#", end, StringComparison.Ordinal);
            }
        }
    }

    // SPEC 10.1, 8.2.3 (PLAN G3564; the owner's O-1228 (A)): such a variable, a slot's (slot) or the callee's own Origin x (own), is one Type with each of the regions that bind it, so the
    // `not` over it and a slot at v is refuted and the second function is selected: whichever comes first, wherever v and w end (s, q) and whether a later line ends them (late).
    [Theory]
    [InlineData("slot", "func f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\n")]
    [InlineData("own", "func f<U>(a: Inv<ref{origin x}/i32>, b: Inv<ref{x}/i32>, c: Inv<U>) -> i32\n    U is not (ref{x}/i32)\n    return 0\n")]
    public void AVariableThatSeveralRegionsBindIsOneTypeWithEachOfThem(string form, string callee)
    {
        foreach (var (first, second) in ((string, string)[])[("v", "w"), ("w", "v")])
        {
            foreach (var (v, w, late) in from v in "sq" from w in "sq" from late in (bool[])[false, true] select (v, w, late))
            {
                var program = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n" + callee +
                    "func f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\n" +
                    $"func host(s: ref{{static}}/i32, q: ref{{origin q1}}/i32) -> i32\n    var v = {(late ? 's' : v)}\n    var w = {(late ? 's' : w)}\n" +
                    $"    let r = f(Inv<ref{{{first}}}/i32>.init(), Inv<ref{{{second}}}/i32>.init(), Inv<ref{{v}}/i32>.init())\n    v = {v}\n    w = {w}\n    return r\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form} {first}{second} {v}{w} {late}", program + Main, string.Empty);
            }
        }
    }

    // SPEC 10.1, 15.3.6 ("What a bound gives"), 10.8 (the owner's O-1242 (A)): the meet of what its operands give, a `var` local's region its candidate so far, is no evidence for a
    // selection: `T is not Owned` stands whichever argument comes first and whatever a later line does (ends), so the call is ambiguous; `m` is a `let` whose value is the
    // meet (v and p), `n` (w and p), `o` (v and w).
    [Theory]
    [InlineData("let", "Inv<ref{m}/i32>.init()", "Inv<ref{static}/i32>.init()", "y", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    [InlineData("region", "Inv<ref{o}/i32>.init()", "Inv<ref{v}/i32>.init()", "y", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    [InlineData("two", "Inv<ref{m}/i32>.init()", "Inv<ref{n}/i32>.init()", "y", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    [InlineData("written", "Inv<ref{v and p}/i32>.init()", "Inv<ref{static}/i32>.init()", "y", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    [InlineData("wrapped", "wrap(m)", "Inv<ref{static}/i32>.init()", "y", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    [InlineData("ends", "Inv<ref{m}/i32>.init()", "Inv<ref{static}/i32>.init()", "z", "AmbiguousBinding_Kd: let r = f(k@move, l@move)")]
    public void AMeetFixesAVariableAtWhatItsOperandsGive(string form, string one, string other, string last, string records)
    {
        foreach (var (first, second) in ((string, string)[])[(one, other), (other, one)])
        {
            var program = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\n" +
                "func f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\n" +
                "func host(x: ref{origin p}/i32, y: ref{static}/i32, z: ref/i32, c: bool) -> i32\n    p outlives static\n    var v = y\n    var w = y\n" +
                "    let m = if c => v else => x\n    let n = if c => w else => x\n    let o = if c => v else => w\n" +
                $"    let k = {first}\n    let l = {second}\n    let r = f(k@move, l@move)\n    v = {last}\n    w = y\n    return r\n";
            CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);
        }
    }

    // SPEC 15.3.6 ("The candidate", "What a bound gives"), 10.8, 8.3: a region that stands under a parameter alone takes its strongest lower bound: x holds p, whatever
    // names it as a longer one (upper), so T is the Type of `d` in either order, `T is not U` is refuted and the call has one candidate.
    // Labels: VALID, as the reference's twins (blind .83); red before the row's direction was read: upper, AmbiguousBinding_Kd in both orders.
    [Theory]
    [InlineData("lowr-call", "    let e: Option<ref{x}/ref{q}/i32> = .None\n")]
    [InlineData("lowr0-call", "")]
    public void ARegionSolvedFromItsLowerBoundsFixesAVariableAtItsStrongestOne(string form, string upper)
    {
        foreach (var (first, second) in ((string, string)[])[("p", "x"), ("x", "p")])
        {
            var program = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\n" +
                "func f<A, B, E>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/E>) -> i32 => 1\n" +
                $"func host(c: C{{origin p}}, r: ref{{origin q}}/i32) -> i32\n    q outlives p\n    var k: Option<C{{origin x}}> = .Some(c@move)\n{upper}" +
                $"    let a = Inv<ref{{{first}}}/i32>.init()\n    let b = Inv<ref{{{second}}}/i32>.init()\n    let d = Inv<ref{{p}}/i32>.init()\n    return f(a@move, b@move, d@move)\n";
            CompilationTestHelper.AssertRecordsAtLines(form, program + Main, string.Empty);
        }
    }

    // SPEC 15.3.6, 15.4.3 rule 4, 10.8 (the owner's O-1183 (B)): a partner that a later line may still change takes no part. A `var` local's candidate counts each
    // assignment of its body: v, static so far, ends at q1 (end, loop, uniq, closure), x at q (function: a callee without a Constraint, whose Function Type holds no
    // region of the call). A deferred slot's atom reads as `static` (deferred), so beside q1 it is a second value (deferred-q). No part either: an Origin that a
    // local's initializer still infers (15.4.4; omitted), a Borrow through a capture before the Closure is classified (15.6.5; captured: q1 once the call consumes
    // it) and a raw Borrow's anchor, which the body's relations order (raw). A Borrow's own Origin is fixed (borrow), as p1 and q1 are (omitted-pq), and its meet
    // with q1 is it (borrow-met: q1 outlives it without a premise, 15.6.5). Where such a second value stands (deferred-q, omitted-pq, borrow) the `not` over Types that differ in
    // Origins alone is refuted all the same, and the other function is selected (SPEC 10.1; the owner's O-1228 (A); ambiguous before).
    // Labels: deferred, blind .79; borrow-met, blind .82; omitted, blind .78 to .80; the rest the reviews' and the rule's own. Red while such a partner counted: each
    // but deferred-q, omitted-pq and borrow.
    [Theory]
    [InlineData("end-kl", "    var v = s\n    let r = f(Inv<ref{v}/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{q1}/i32>.init())\n    v = q\n    return r\n", "")]
    [InlineData("end-lk", "    var v = s\n    let r = f(Inv<ref{q1}/i32>.init(), Inv<ref{v}/i32>.init(), Inv<ref{q1}/i32>.init())\n    v = q\n    return r\n", "")]
    [InlineData("loop", "    var v = s\n    while c\n        let r = f(Inv<ref{q1}/i32>.init(), Inv<ref{v}/i32>.init(), Inv<ref{q1}/i32>.init())\n        v = q\n    return 0\n", "")]
    [InlineData("uniq", "    var v = s\n    var w = q\n    let r = g(w@uniq, v@uniq, Inv<ref{w}/i32>.init())\n    v = w\n    return r\n", "")]
    [InlineData("uniq-vw", "    var v = s\n    var w = q\n    let r = g(v@uniq, w@uniq, Inv<ref{w}/i32>.init())\n    v = w\n    return r\n", "")]
    [InlineData("closure", "    var v = s\n    let call = func [] () -> i32 => f(Inv<ref{q1}/i32>.init(), Inv<ref{v}/i32>.init(), Inv<ref{q1}/i32>.init())\n    v = q\n    return call()\n", "")]
    [InlineData("deferred", "    var v = s\n    let d: (Option<ref{v}/i32>) -> EI<i32> = func [] (x: Option<ref{v}/i32>) -> EI<i32>{static} => EI<i32>.init()\n    let r = e(own(), d(.None), own())\n    v = s\n    return r\n", "")]
    [InlineData("deferred-q", "    var v = s\n    let d: (Option<ref{v}/i32>) -> EI<i32> = func [] (x: Option<ref{v}/i32>) -> EI<i32>{static} => EI<i32>.init()\n    let r = e(y@move, d(.None), z@move)\n    v = s\n    return r\n", "")]
    [InlineData("function", "    var x = p\n    let w = q\n    let h: (ref{w}/i32) -> ref{w}/i32 = idr\n    let t: ref{x}/i32 = call(h@move, x)\n    return 0\n", "")]
    [InlineData("omitted", "    let r = f(Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init())\n    return r\n", "")]
    [InlineData("omitted-nested", "    let r = same(f(Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init()))\n    return r\n", "")]
    [InlineData("omitted-call", "    let r = f(Inv<ref{q1}/i32>.init(), mk<ref/i32>(), Inv<ref{q1}/i32>.init())\n    return r\n", "")]
    [InlineData("omitted-annotation", "    let r: Inv<ref/i32> = ask(func (x) => f(Inv<ref{q1}/i32>.init(), x@move, Inv<ref{q1}/i32>.init()))\n    return 0\n", "")]
    [InlineData("omitted-pq", "    let r = f(Inv<ref{p1}/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init())\n    return r\n", "")]
    [InlineData("captured", "    let m = Inv<i32>.init()\n    let r = func [u, m@move] () -> i32\n        _ = m@move\n        return f(Inv<ref{q1}/i32>.init(), wrap(u@follow@ref), Inv<ref{q1}/i32>.init())\n    return (r@move)()\n", "")]
    [InlineData("raw", "    var r = 0\n    unsafe\n        r = f(Inv<ref{q1}/i32>.init(), wrap((*o)@ref), Inv<ref{q1}/i32>.init())\n    return r\n", "")]
    [InlineData("borrow", "    let n = 1\n    let r = f(Inv<ref{q1}/i32>.init(), wrap(n@ref), Inv<ref{q1}/i32>.init())\n    return r\n", "")]
    [InlineData("borrow-met", "    let n = 1\n    let b = n@ref\n    let e = if c => b else => q\n    let r = f(wrap(b), wrap(e), wrap(b))\n    return r\n", "")]
    public void APartnerThatALaterLineMayChangeTakesNoPart(string form, string body, string records)
    {
        var program = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct EI<W> {origin a}\n    public let f: Option<(ref{a}/i32) -> ref{a}/i32>\n    public init() => self.f = .None\n" +
            "func own() -> EI<i32> => EI<i32>.init()\nfunc mk<X>() -> Inv<X> => Inv<X>.init()\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc same(x: i32) -> i32 => x\nfunc ask<T>(h: (Inv<T>) -> i32) -> Inv<T> => Inv<T>.init()\n" +
            "func idr(v: ref{origin c}/i32) -> ref{c}/i32 => v\nfunc call(h: (ref{c}/i32) -> ref{c}/i32, v: ref{origin c}/i32) -> ref{c}/i32 => h(v)\n" +
            "func f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\n" +
            "func g<T, U>(a: uniq/T, b: uniq/T, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc g<A, B, C>(a: uniq/ref{origin oa}/A, b: uniq/ref{origin ob}/B, c: Inv<ref{origin oc}/C>) -> i32 => 1\n" +
            "func e<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc e<A, B, C>(a: EI<A>, b: EI<B>, c: EI<C>) -> i32 => 1\n" +
            $"func host(s: ref{{static}}/i32, p: ref{{origin p1}}/i32, q: ref{{origin q1}}/i32, y: EI<i32>{{q1}}, z: EI<i32>{{q1}}, c: bool, u: uniq{{q1}}/i32, o: raw/i32) -> i32\n    p1 outlives q1\n{body}";
        CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);
    }
}
