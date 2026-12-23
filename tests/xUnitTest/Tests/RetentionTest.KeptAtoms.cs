// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a record at a known Self keeps of the identities and the Callables that the conformance's use proved (SPEC 15.6.4: "what the conditions of
/// its `when` clause state and supply"; 8.6.1, 8.8.1, 8.2.3; PLAN G3147): an identity may stand by two `outlives`, and a callable's body rests on the premises
/// of its own scope, which its signature does not name. Each row is read in both orders: the write before the last use is the error, after it none. Blind labels:
/// `artifacts/units/blind-gx-1223/labels.md`; its group 3 names nine VALID programs that the key refuses (a limit: PLAN G3171), of which none is a row here.
/// Fail-before on bb9527d06: every invalid program accepted; run natively on dev, each reads freed storage (91 for 7 at O0 and O2).</summary>
public sealed partial class RetentionTest
{
    private const string KeepsInput = "func keep(o: uniq/(ref/i32 during b), x: ref/i32 during a)\n    origin a outlives b\n    o@follow = x\n";

    private const string Taker = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n";

    private const string HeldInit = "    public let f: F\n    public init(f: F) => self.f = f@move\n";

    private const string PutsByF = "public func put(self: ref/Self, o: uniq/B, x: A) => self.f(o@move, x@move)\n";

    private const string Wraps = HeldInit + "func mkw<F, A, B>(f: F, a: A, b: B) -> Wr<F, A, B> => Wr.init(f@move)\n";

    private const string WrapsUnder = HeldInit + "    " + PutsByF + "func mkw<F, A, B>(f: F, a: A, b: B) -> Wr<F, A, B>\n    {0}\n    return Wr.init(f@move)\n";

    private const string ByElement = "func g(z: ref/i32 during p, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n    origin p outlives q\n";

    private const string PutsElement = "    var r: ref/i32 during q = m\n    give(s@ref, r@uniq, c@follow[0]@ref)\n";

    // `T is i32` is a premise of g, under which the condition of Wd is proven by the two `outlives` (a body without an identity premise reports it unproven).
    private const string ByIdentity = "struct Wd<D> {b}\n{0}    public let d: Option<D>\n    public let w: Option<ref/i32 during b>\n    public init()\n        self.d = .None\n        self.w = .None\n{1}" +
        "func g<T>(s: ref/Wd<ref/i32 during p>{t}, m: ref/i32 during q, c: uniq/Array<i32> during p, u: T) -> i32\n    T is i32\n    origin t.b == q\n    origin p outlives q\n    origin q outlives p\n" +
        "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow[0]@ref)\n";

    private const string PutsInput = "public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: D) => o@follow = x\n";

    [Theory]
    [InlineData(Taker, ByIdentity, "    Self is Tg<D, ref/i32 during b> when D is ref/i32 during b\n        " + PutsInput, "")] // io-one: a path's identity
    [InlineData(Taker, ByIdentity, "    D is ref/i32 during b\n    Self is Tg<D, ref/i32 during b>\n", "    " + PutsInput)] // io-str: the Type's own clause
    [InlineData(KeepsInput + Taker, "struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<(uniq/B, A) -> ()>\n        " + PutsByF + Wraps + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement)] // ca-itm: an Item with a clause
    [InlineData(
        Taker,
        "struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<(uniq/B, A) -> ()>\n        " + PutsByF + Wraps + ByElement +
            "    let h = func [] (o: uniq/(ref/i32 during q), x: ref/i32 during p) => o@follow = x\n    let s = mkw(h@move, z, m)\n" + PutsElement)] // ca-clp: a Closure of exactly the required signature
    [InlineData(KeepsInput + Taker, "struct Wr<F, A, B>\n    F is Callable<(uniq/B, A) -> ()>\n    Self is Tg<A, B>\n" + WrapsUnder + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement, "F is Callable<(uniq/B, A) -> ()>")] // ca-str
    [InlineData(KeepsInput + Taker, "struct Wr<F, A, B>\n    F is Callable<(uniq/B, A) -> ()> and Copy\n    Self is Tg<A, B>\n" + WrapsUnder + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement, "F is Callable<(uniq/B, A) -> ()> and Copy")] // cmp-sta
    [InlineData(KeepsInput + Taker, "struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<(uniq/B, A) -> ()> and Copy\n        " + PutsByF + Wraps + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement)] // ca-and: an operand
    [InlineData(KeepsInput + Taker, "struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<(uniq/B, A) -> ()>, A is Copy\n        " + PutsByF + Wraps + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement)] // cmp-cpy: beside an atom of no evidence
    [InlineData(
        "contract Cv<A, B>\n    func conv(self: ref/Self, x: A, w: B) -> B\n",
        "struct Wr<F, A, B>\n    Self is Cv<A, B> when F is Callable<(A) -> B>\n        public func conv(self: ref/Self, x: A, w: B) -> B => self.f(x@move)\n" + Wraps +
            "func give<V, P, Q>(h: ref/V, x: P, w: Q) -> Q\n    V is Cv<P, Q>\n    return h.conv(x@move, w@move)\n" + ByElement +
            "    let h = func [] (x: ref/i32 during p) -> ref/i32 during q => x\n    let s = mkw(h@move, z, m)\n    let r: ref/i32 during q = give(s@ref, c@follow[0]@ref, m)\n")] // rs-clo: a result
    [InlineData(
        "func same<T>(o: uniq/T during s, y: ref/T during t) -> uniq/T during (s and t) => o\ncontract Tl<A, B>\n    func put(self: ref/Self, o: uniq/B, w: ref/A, x: A)\n",
        "struct Wr<F, A, B>\n    Self is Tl<A, B> when F is Callable<(uniq/B, ref/A) -> uniq/A>\n        public func put(self: ref/Self, o: uniq/B, w: ref/A, x: A) => self.f(o@move, w)@follow = x@move\n" + Wraps +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, w: ref/P, x: P)\n    V is Tl<P, Q>\n    h.put(o@move, w, x@move)\n" + ByElement +
            "    origin q outlives p\n    let s = mkw(same<ref/i32 during q>, z, m)\n    let zz: ref/i32 during p = z\n    var r: ref/i32 during q = m\n    give(s@ref, r@uniq, zz@ref, c@follow[0]@ref)\n")] // cmp-lnd: a place it lends (O-838 (A))
    public void ARecordKeepsWhatTheIdentitiesAndCallablesOfItsConformanceKeep(string declarations, string program, params string[] parts)
    {
        var source = declarations + parts.Select((part, i) => (part, i)).Aggregate(program, (text, x) => text.Replace($"{{{x.i}}}", x.part, StringComparison.Ordinal));
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2]", MirBorrowsTest.Records(source + "    c@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source + "    let n = r@follow\n    c@follow = [1, 2]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4: a callable whose signature has no output to keep an input in keeps nothing, so the storage may be written while r lives.
    [Theory]
    [InlineData("(ref/A, ref/B) -> bool", "self.f(x@ref, y@ref)", "less", "")] // cmp-v: a comparer
    [InlineData("(ref/A) -> bool", "self.f(x@ref)", "h@move", "    let top: i32 = 100\n    let h = func [top] (x: ref/(ref/i32 during p)) -> bool => x@follow@follow < top\n")] // cmp-flt-v: a filter
    public void ACallableOfNoOutputKeepsNothing(string signature, string call, string argument, string setup)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records(
            "func less(x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> bool => x@follow@follow < y@follow@follow\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A, y: B)\n" +
                $"struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<{signature}>\n        public func put(self: ref/Self, o: uniq/B, x: A, y: B)\n            if {call} => o@follow = y@move\n" + Wraps +
                "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P, y: Q)\n    V is Tg<P, Q>\n    h.put(o@move, x@move, y@move)\nfunc g(z: ref/i32 during p, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n" +
                $"{setup}    let s = mkw({argument}, z, m)\n    var r: ref/i32 during q = m\n    give(s@ref, r@uniq, c@follow[0]@ref, m)\n    c@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));
}
