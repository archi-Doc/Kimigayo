// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// A selected call's checks over a variable its solve marked (DECISIONS BU-241 as R7-M617 amends it; PLAN G2242).
public partial class CallOriginRelationTest
{
    private const string MarkedHead = "contract Src\n    associate It\n    associate Jt\nstruct Host<T> {h}\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref/T during h\n    public let z: ref/i32 during h\ncontract Into\n    func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x\nstruct Box {a}\n    Self is Into\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x => self.v\n";

    // SPEC 15.6.4 step 3, 15.6.1, 8.6.1, 15.3.6, 23.1.2 (the owner's O-831 (B); PLAN G2242): g's body assumes `T outlives t.b` (what the
    // formation of its parameter `Option<D<T>{t}>` uses as evidence) and `t.b == y`, so `g(.None, bx@ref, q)` with T := `Box during p` owes
    // `p outlives q`. Its solve marks t.b (its partners `q` and the `.None` argument's meet with a free call region are not proven equal), and
    // the condition bounds no solve, so the call owes it at t.b's equality class's partners, not at the stand-in, and never rests on the
    // mark: through a formation root (dv, `Need<Host<T> during b>`) and a Type's own premise past which Bounding read (propwf). Labels: blind
    // readers (`artifacts/units/g2242/c3/fix/blind`, `fix/review/blind2`). The forms through a projection (gen-base, propz) need the
    // evidence that a declaration publishes (G2242): `(Host<T> during b).(Src).It` does not bind before it.
    public static TheoryData<string, string, string> ChecksOverAMarkedVariable => new()
    {
        { "dv-i", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {b}\n    public let f: Option<Need<Host<T> during b>>\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q)" },
        { "dv-v", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {b}\n    public let f: Option<Need<Host<T> during b>>\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", string.Empty },
        { "propwf-i", MarkedHead + "struct D4<T> {b}\n    public let r: Option<ref/T during b>\n    public let f: ((Host<i32> during b).(Src).It) -> i32\nstruct E {m}\n    public let f: ((Host<i32> during m).(Src).It) -> i32\nfunc g<T>(s: Option<D4<T>{t}>, e: Option<E{u}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == u.m\n    origin u.m == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let bx: Box during p = Box.init(p)\n    return g(.None, .None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, .None, bx@ref, q)" },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMarkedVariable))]
    public void ACheckOverAMarkedVariableReadsItsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 (`(a and b) outlives c` exactly when `a outlives c` and `b outlives c`), 15.6.4 step 3, 15.6.1 (PLAN G3094): a call's check
    // whose longer end is a meet with the marked operand `a`, named at two invariant places whose regions are not proven equal, is owed of each
    // operand, `a` at its partners: a formation premise's (`H`'s and `Cu`'s Field relates the whole Type argument to `b`: fl, lp) and a
    // clause's (cl-l, lc). lp and lc give p's Borrow back as q's where nothing states `p outlives q`. A meet at the shorter end is never split
    // (sh, cl-s), nor one in an equality (em): it is read whole, `a` at its class's value (PLAN G3104). Labels: lp-m-i and lc-m-i blind I
    // (.92, .93; `artifacts/units/joint3/cursor`), the others their author's. Fail first: a located limit on ab8cd44d81 (all nine);
    // 11f279d73 accepts all but em-i, and sh-i reads freed storage natively there.
    public static TheoryData<string, string, string> ChecksOverAMeetWithAMarkedOperand => new()
    {
        { "fl-aak-v", "struct H<T> {c}\n    public let r: ref/T during c\n    public init(r: ref/T during c) => self.r = r\nfunc tch(c: uniq/(H<(ref/i32 during a, ref/i32 during a, ref/i32 during k)> during b)) => ()\nfunc f()\n    let q: i32 = 3\n    let z: i32 = 4\n    let t = (q@ref, z@ref, z@ref)\n    var h = H.init(t@ref)\n    tch(h@uniq)\n", string.Empty },
        { "cl-l-v", "func g(x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), v: ref/i32 during k, y: ref/i32 during b)\n    origin (a and k) outlives b\nfunc f()\n    let q: i32 = 3\n    let r: i32 = 4\n    var s = q@ref\n    var t = r@ref\n    g(s@uniq, t@uniq, q@ref, r@ref)\n", string.Empty },
        { "lp-m-i", "struct Cu<T> {c}\n    internal let p: raw/T\n    internal let l: Loan<uniq/T during c>\n    public init(x: uniq/T during c)\n        self.p = x@follow@raw\n        self.l = Loan.init(x@move)\nfunc g(w: Option<Cu<(ref/i32 during a, ref/i32 during k)> during b>, x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), y: ref/i32 during b) -> ref/i32 during b\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    var s = p\n    var t = p\n    return g(.None, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(.None, s@uniq, t@uniq, q)" },
        { "lc-m-i", "func g(v: ref/i32 during k, x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), y: ref/i32 during b) -> ref/i32 during b\n    origin (a and k) outlives b\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    var s = p\n    var t = p\n    return g(q, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(q, s@uniq, t@uniq, q)" },
        { "sh-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during (a and k0)\n    origin b outlives (a and k0)\n    return w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    origin p outlives q\n    var ru: ref/i32 = s\n    var rv: ref/i32 = s\n    o@follow = f(ru@uniq, rv@uniq, s, t)\n", string.Empty },
        { "sh-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during (a and k0)\n    origin b outlives (a and k0)\n    return w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    var ru: ref/i32 = s\n    var rv: ref/i32 = s\n    o@follow = f(ru@uniq, rv@uniq, s, t)\n", "UnprovenOriginRelation_Kd: o@follow = f(ru@uniq, rv@uniq, s, t)" },
        { "em-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, o: uniq/(ref/i32 during b)) -> ()\n    origin (a and k0) == b\n    o@follow = u@follow\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    origin p outlives q\n    var ru: ref/i32 = t\n    var rv: ref/i32 = s\n    f(ru@uniq, rv@uniq, s, o)\n", string.Empty },
        { "em-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, o: uniq/(ref/i32 during b)) -> ()\n    origin (a and k0) == b\n    o@follow = u@follow\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    var ru: ref/i32 = t\n    var rv: ref/i32 = s\n    f(ru@uniq, rv@uniq, s, o)\n", "UnprovenOriginRelation_Kd: f(ru@uniq, rv@uniq, s, o)" },
        { "cl-s-v", "func g(x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), v: ref/i32 during k, y: ref/i32 during b)\n    origin b outlives (a and k)\nfunc f()\n    let q: i32 = 3\n    let r: i32 = 4\n    var s = q@ref\n    var t = r@ref\n    g(s@uniq, t@uniq, q@ref, r@ref)\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMeetWithAMarkedOperand))]
    public void ACheckOverAMeetReadsEachMarkedOperandsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 ("variables connected by a cycle of `outlives` relations are equal and solved as one"; the candidate is the meet of every
    // upper bound), 15.6.1 (PLAN G3104): m is tied each way to `a`, which two arguments fix, so m is a's partner and the argument at m is judged
    // at it (mf-oo, without and with a meet over `a`; ctv: m contravariant), as under `origin m == a`; and b, which `a` or `(a and k0)`
    // outlives, is shortened by it, so the result keeps the Borrow in r2 (one-w-ls, w-ls: -i reads it after the write). a's value is q,
    // whichever argument states it first, so the lower bounds e and q of the contravariant m's are ordered by `q outlives e` (ch-no, ch-on),
    // also where m, c and a are on a cycle of three (cy). Labels: mf-oo-*-i and w-ls-v blind (`artifacts/units/f-blind-1225ce`), ch and cy
    // blind in their other argument order, the others their author's (`artifacts/units/g3094/labels2.tsv`). Fail first on ad85034f93: the -i
    // of mf-oo (each reads freed storage natively) and ctv are accepted there, the other -i have a second, false record or another place, and
    // the -v of one-w-ls, w-ls, ch and cy have a false record.
    public static TheoryData<string, string, string> CallsWithAVariableTiedToAMarkedOne => new()
    {
        { "mf-oo-nm-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during m, n: Option<ref/i32 during d>) -> ()\n    origin m outlives a\n    origin a outlives m\n    u@follow = w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", "UnprovenOriginRelation_Kd: f(o, rv@uniq, s, t, .None)" },
        { "mf-oo-nm-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during m, n: Option<ref/i32 during d>) -> ()\n    origin m outlives a\n    origin a outlives m\n    u@follow = w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    origin p outlives q\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", string.Empty },
        { "mf-oo-mt-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during m, n: Option<ref/i32 during d>) -> ()\n    origin m outlives a\n    origin a outlives m\n    origin (a and k0) outlives d\n    u@follow = w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", "UnprovenOriginRelation_Kd: f(o, rv@uniq, s, t, .None)" },
        { "mf-oo-mt-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during m, n: Option<ref/i32 during d>) -> ()\n    origin m outlives a\n    origin a outlives m\n    origin (a and k0) outlives d\n    u@follow = w\nfunc g(o: uniq/(ref/i32 during q), s: ref/i32 during q, t: ref/i32 during p)\n    origin p outlives q\n    var rv: ref/i32 = s\n    f(o, rv@uniq, s, t, .None)\n", string.Empty },
        { "ctv-i", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), h: ref/Sink{z}) -> ()\n    origin z.m outlives a\n    origin a outlives z.m\n    (h.h)(u@follow)\nfunc g(o: uniq/(ref/i32 during p), s: ref/i32 during p, keep: uniq/(ref/i32 during q))\n    var rv: ref/i32 = s\n    let put = Sink.init(func (x: ref/i32 during q) => ())\n    f(o, rv@uniq, put@ref)\n", "UnprovenOriginRelation_Kd: let put = Sink.init(func (x: ref/i32 during q) => ())" },
        { "ctv-v", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), h: ref/Sink{z}) -> ()\n    origin z.m outlives a\n    origin a outlives z.m\n    (h.h)(u@follow)\nfunc g(o: uniq/(ref/i32 during p), s: ref/i32 during p, keep: uniq/(ref/i32 during q))\n    origin p outlives q\n    var rv: ref/i32 = s\n    let put = Sink.init(func (x: ref/i32 during q) => ())\n    f(o, rv@uniq, put@ref)\n", string.Empty },
        { "ch-no-v", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref/i32 during a>), v: uniq/(Option<ref/i32 during a>), h2: ref/Sink{y}, h: ref/Sink{z}) -> ()\n    origin y.m outlives a\n    origin z.m outlives y.m\n    ()\nfunc g(o: uniq/(Option<ref/i32 during q>), keep: ref/i32 during e, put: ref/Sink{y})\n    origin y.m == e\n    origin q outlives e\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, put, put)\n", string.Empty },
        { "ch-on-v", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref/i32 during a>), v: uniq/(Option<ref/i32 during a>), h2: ref/Sink{y}, h: ref/Sink{z}) -> ()\n    origin y.m outlives a\n    origin z.m outlives y.m\n    ()\nfunc g(o: uniq/(Option<ref/i32 during q>), keep: ref/i32 during e, put: ref/Sink{y})\n    origin y.m == e\n    origin q outlives e\n    var r: Option<ref/i32> = .None\n    f(o, r@uniq, put, put)\n", string.Empty },
        { "cy-no-v", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref/i32 during a>), v: uniq/(Option<ref/i32 during a>), n: Option<ref/i32 during c>, h: ref/Sink{z}) -> ()\n    origin z.m outlives c\n    origin c outlives a\n    origin a outlives z.m\n    ()\nfunc g(o: uniq/(Option<ref/i32 during q>), keep: ref/i32 during e, put: ref/Sink{y})\n    origin y.m == e\n    origin q outlives e\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, .None, put)\n", string.Empty },
        { "cy-no-i", "struct Sink {m}\n    public let h: (ref/i32 during m) -> ()\n    public init(h: (ref/i32 during m) -> ()) => self.h = h@move\nfunc f(u: uniq/(Option<ref/i32 during a>), v: uniq/(Option<ref/i32 during a>), n: Option<ref/i32 during c>, h: ref/Sink{z}) -> ()\n    origin z.m outlives c\n    origin c outlives a\n    origin a outlives z.m\n    ()\nfunc g(o: uniq/(Option<ref/i32 during q>), keep: ref/i32 during e, put: ref/Sink{y})\n    origin y.m == e\n    origin e outlives q\n    var r: Option<ref/i32> = .None\n    f(r@uniq, o, .None, put)\n", "UnprovenOriginRelation_Kd: f(r@uniq, o, .None, put)" },
        { "one-w-ls-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return v@follow\nfunc g(c: uniq/Array<i32> during p, s: ref/i32 during o) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return r@follow\n", "ComparisonLoanConflict_Kd: c@follow = [1, 2, 3, 4]" },
        { "one-w-ls-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return v@follow\nfunc g(c: uniq/Array<i32> during p, s: ref/i32 during o) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    let got: i32 = r@follow\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return got\n", string.Empty },
        { "w-ls-i", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during b\n    origin (a and k0) outlives b\n    return v@follow\nfunc g(c: uniq/Array<i32> during p, s: ref/i32 during o) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return r@follow\n", "ComparisonLoanConflict_Kd: c@follow = [1, 2, 3, 4]" },
        { "w-ls-v", "func f(u: uniq/(ref/i32 during a), v: uniq/(ref/i32 during a), k: ref/i32 during k0, w: ref/i32 during b) -> ref/i32 during b\n    origin (a and k0) outlives b\n    return v@follow\nfunc g(c: uniq/Array<i32> during p, s: ref/i32 during o) -> i32\n    var r1: ref/i32 = s\n    var r2: ref/i32 = c@follow[0]@ref\n    let r = f(r1@uniq, r2@uniq, s, s)\n    let got: i32 = r@follow\n    c@follow = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return got\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(CallsWithAVariableTiedToAMarkedOne))]
    public void AVariableTiedToAMarkedOneIsFixedOrShortenedByIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // DECISIONS Q13, R7-M617 (PLAN's class-4 row, O-665 (2)): where the partners' equality really fails (`t.b == y` with `x outlives t.b`
    // and the argument p), the fits report it and each clause over the class reports it again, at its partners: three records where
    // 42b629733 has one. The count is pinned until the solve publishes which partners its fits tie.
    [Fact]
    public void AFailedEqualityIsReportedAtEachClauseOverItsClass()
        => Assert.Equal(3, DiagnosticCorpus.Check("contract Src\n    associate It\nstruct Hz {h}\n    Self is Src\n    associate Src.It is i32\n    public let z: ref/i32 during h\nstruct D3 {b}\n    public let f: ((Hz during b).(Src).It) -> i32\nfunc g(s: Option<D3{t}>, x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin t.b == y\n    origin x outlives t.b\n    return x\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    return g(.None, p, q)\n" + Main).Diagnostics.Count(static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd)));
}
