// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// A selected call's checks over a variable its solve marked (DECISIONS BU-241 as R7-M<m> amends it; PLAN G2242).
public partial class CallOriginRelationTest
{
    private const string MarkedHead = "contract Src\n    associate It\n    associate Jt\nstruct Host<T> {h}\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref/T during h\n    public let z: ref/i32 during h\ncontract Into\n    func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x\nstruct Box {a}\n    Self is Into\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x => self.v\n";

    // SPEC 15.6.4 step 3, 15.6.1, 8.6.1, 15.3.6, 23.1.2 (the owner's O-831 (B); PLAN G2242): g's body assumes `T outlives t.b` (what the
    // formation of its parameter `Option<D<T>{t}>` uses as evidence) and `t.b == y`, so `g(.None, bx@ref, q)` with T := `Box during p` owes
    // `p outlives q`. Its solve marks t.b (its partners `q` and the `.None` argument's meet with a free call region are not proven equal), and
    // the condition bounds no solve, so the call owes it at t.b's equality class's partners, not at the stand-in, and never rests on the
    // mark: through c3's projection (gen-base) and c2's formation root (dv, `Need<Host<T> during b>`), through a variable marked by a bound
    // that reads t.b (propz: z's image, no limit), and a Type's own premise past which Bounding read (propwf). Labels: blind readers
    // (`artifacts/units/g2242/c3/leak/blind`, `fix/blind`, `fix/review/blind2`); gen-base-i prints a dead local natively on 42b629733
    // (`g2242/c3/leak/table.md`); dv-i, propz-i and propwf-i are blind I with no native run. Fail first on 42b629733: gen-base-i, dv-i
    // and propz-i are accepted there; propwf-i is refused there too.
    public static TheoryData<string, string, string> ChecksOverAMarkedVariable => new()
    {
        { "gen-base-i", MarkedHead + "struct D<T> {b}\n    public let f: ((Host<T> during b).(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q)" },
        { "gen-base-v", MarkedHead + "struct D<T> {b}\n    public let f: ((Host<T> during b).(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", string.Empty },
        { "dv-i", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {b}\n    public let f: Option<Need<Host<T> during b>>\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q)" },
        { "dv-v", MarkedHead + "struct Need<U>\n    U is Src\n    public let n: i32\nstruct D<T> {b}\n    public let f: Option<Need<Host<T> during b>>\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q)\n", string.Empty },
        { "propz-i", MarkedHead + "struct D<T> {b}\n    public let f: ((Host<T> during b).(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32, z: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    origin z outlives t.b\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32, w: ref/i32) -> ref/i32 during q\n    origin w outlives q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q, w)\n", "UnprovenOriginRelation_Kd: return g(.None, bx@ref, q, w)" },
        { "propz-v", MarkedHead + "struct D<T> {b}\n    public let f: ((Host<T> during b).(Src).It) -> i32\nfunc g<T>(s: Option<D<T>{t}>, x: ref/T, y: ref/i32, z: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == y\n    origin z outlives t.b\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32, w: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    origin w outlives q\n    let bx: Box during p = Box.init(p)\n    return g(.None, bx@ref, q, w)\n", string.Empty },
        { "propwf-i", MarkedHead + "struct D4<T> {b}\n    public let r: Option<ref/T during b>\n    public let f: ((Host<i32> during b).(Src).It) -> i32\nstruct E {m}\n    public let f: ((Host<i32> during m).(Src).It) -> i32\nfunc g<T>(s: Option<D4<T>{t}>, e: Option<E{u}>, x: ref/T, y: ref/i32) -> ref/i32 during y\n    T is Into\n    origin t.b == u.m\n    origin u.m == y\n    return x.into(.None, y)\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let bx: Box during p = Box.init(p)\n    return g(.None, .None, bx@ref, q)\n", "UnprovenOriginRelation_Kd: return g(.None, .None, bx@ref, q)" },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMarkedVariable))]
    public void ACheckOverAMarkedVariableReadsItsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 (`(a and b) outlives c` exactly when `a outlives c` and `b outlives c`), 15.6.4 step 3, 15.6.1 (PLAN G3094): a call's check
    // whose longer end is a meet with the marked operand `a`, named at two invariant places whose regions are not proven equal, is owed of each
    // operand, `a` at its partners: a formation premise's (`H`'s and `Cu`'s Field relates the whole Type argument to `b`: fl, lp) and a
    // clause's (cl, lc). lp and lc give p's Borrow back as q's where nothing states `p outlives q`. Labels: lp-m-i and lc-m-i blind I (.92,
    // .93; `artifacts/units/joint3/cursor`), the valid two their author's. Fail first: a located limit on ab8cd44d81 (all four); 11f279d73
    // accepts all four.
    public static TheoryData<string, string, string> ChecksOverAMeetWithAMarkedOperand => new()
    {
        { "fl-aak-v", "struct H<T> {c}\n    public let r: ref/T during c\n    public init(r: ref/T during c) => self.r = r\nfunc tch(c: uniq/(H<(ref/i32 during a, ref/i32 during a, ref/i32 during k)> during b)) => ()\nfunc f()\n    let q: i32 = 3\n    let z: i32 = 4\n    let t = (q@ref, z@ref, z@ref)\n    var h = H.init(t@ref)\n    tch(h@uniq)\n", string.Empty },
        { "cl-l-v", "func g(x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), v: ref/i32 during k, y: ref/i32 during b)\n    origin (a and k) outlives b\nfunc f()\n    let q: i32 = 3\n    let r: i32 = 4\n    var s = q@ref\n    var t = r@ref\n    g(s@uniq, t@uniq, q@ref, r@ref)\n", string.Empty },
        { "lp-m-i", "struct Cu<T> {c}\n    internal let p: raw/T\n    internal let l: Loan<uniq/T during c>\n    public init(x: uniq/T during c)\n        self.p = x@follow@raw\n        self.l = Loan.init(x@move)\nfunc g(w: Option<Cu<(ref/i32 during a, ref/i32 during k)> during b>, x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), y: ref/i32 during b) -> ref/i32 during b\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    var s = p\n    var t = p\n    return g(.None, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(.None, s@uniq, t@uniq, q)" },
        { "lc-m-i", "func g(v: ref/i32 during k, x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during a), y: ref/i32 during b) -> ref/i32 during b\n    origin (a and k) outlives b\n    return x@follow\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    var s = p\n    var t = p\n    return g(q, s@uniq, t@uniq, q)\n", "UnprovenOriginRelation_Kd: return g(q, s@uniq, t@uniq, q)" },
    };

    [Theory]
    [MemberData(nameof(ChecksOverAMeetWithAMarkedOperand))]
    public void ACheckOverAMeetReadsEachMarkedOperandsEqualityClass(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // DECISIONS Q13, R7-M<m> (PLAN's class-4 row, O-665 (2)): where the partners' equality really fails (`t.b == y` with `x outlives t.b`
    // and the argument p), the fits report it and each clause over the class reports it again, at its partners: three records where
    // 42b629733 has one. The count is pinned until the solve publishes which partners its fits tie.
    [Fact]
    public void AFailedEqualityIsReportedAtEachClauseOverItsClass()
        => Assert.Equal(3, DiagnosticCorpus.Check("contract Src\n    associate It\nstruct Hz {h}\n    Self is Src\n    associate Src.It is i32\n    public let z: ref/i32 during h\nstruct D3 {b}\n    public let f: ((Hz during b).(Src).It) -> i32\nfunc g(s: Option<D3{t}>, x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin t.b == y\n    origin x outlives t.b\n    return x\nfunc k(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    return g(.None, p, q)\n" + Main).Diagnostics.Count(static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd)));
}
