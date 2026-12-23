// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a record at a known Self keeps of the identities and the Callables that the conformance's use proved (SPEC 15.6.4: "An unproven absence of
/// retention never permits access"; 8.6.1, 8.8.1, 8.2.3; PLAN G3147): an identity may stand by two `outlives`, and a callable's body rests on the premises
/// of its own scope, which its signature does not name. Each row is read in both orders: the write before the last use is the error, after it none. Blind labels:
/// `artifacts/units/blind-gx-1223/labels.md`; its group 3 names VALID programs that the key refuses (a limit: PLAN G3171), of which none is a row here.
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

    private const string TakesAndPuts = "F is Callable<(uniq/B, A) -> ()>";

    private const string ByCallable = "struct Wr<F, A, B>\n    Self is Tg<A, B> when " + TakesAndPuts;

    private const string KeepItem = Wraps + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement;

    private const string KeepClause = WrapsUnder + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement;

    private const string ByMaker = KeepsInput + Taker + "struct Wr<F, A, B>\n    Self is Tg<A, B> when F is Callable<{0}>\n        public func put(self: ref/Self, o: uniq/B, x: A)\n{1}" + Wraps + ByElement +
        "    let mk = func [] {2}    let s = mkw(mk@move, z, m)\n" + PutsElement;

    private const string TwoPaths = "contract C0<A, B>: Tg<A, B>\ncontract C1<A, B>: Tg<A, B>\n";

    // The member's own clause follows from each of the two paths, by different atoms; the second path is the one taken where H is no borrow.
    private const string ByEither = "contract Same<X, Y>\n    X is Y\n" + TwoPaths + "struct Wd<D, H, K> {b}\n    Self is C0<D, ref/i32 during b> when {0}\n    Self is C1<D, ref/i32 during b> when K is D, K is ref/i32 during b\n" +
        "    public let d: Option<D>\n    public let h: Option<H>\n    public let k: Option<K>\n    public let w: Option<ref/i32 during b>\n    public init()\n        self.d = .None\n        self.h = .None\n        self.k = .None\n        self.w = .None\n" +
        "    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: D)\n        D is ref/i32 during b\n        o@follow = x\n" +
        "func g<T>(s: ref/Wd<ref/i32 during p, {1}>{t}, m: ref/i32 during q, c: uniq/Array<i32> during p, u: T) -> i32\n    T is i32\n    origin t.b == q\n    origin p outlives q\n    origin q outlives p\n" +
        "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow[0]@ref)\n";

    [Theory]
    [InlineData(Taker + ByIdentity, "    Self is Tg<D, ref/i32 during b> when D is ref/i32 during b\n        " + PutsInput, "")] // io-one: a path's identity
    [InlineData(Taker + ByIdentity, "    D is ref/i32 during b\n    Self is Tg<D, ref/i32 during b>\n", "    " + PutsInput)] // io-str: the Type's own clause
    [InlineData(KeepsInput + Taker + ByCallable + "\n        " + PutsByF + KeepItem)] // ca-itm: an Item with a clause
    [InlineData(
        Taker + ByCallable + "\n        " + PutsByF + Wraps + ByElement +
            "    let h = func [] (o: uniq/(ref/i32 during q), x: ref/i32 during p) => o@follow = x\n    let s = mkw(h@move, z, m)\n" + PutsElement)] // ca-clp: a Closure of exactly the required signature
    [InlineData(KeepsInput + Taker + "struct Wr<F, A, B>\n    " + TakesAndPuts + "\n    Self is Tg<A, B>\n" + KeepClause, TakesAndPuts)] // ca-str: the Type's own clause
    [InlineData(KeepsInput + Taker + "struct Wr<F, A, B>\n    " + TakesAndPuts + " and Copy\n    Self is Tg<A, B>\n" + KeepClause, TakesAndPuts + " and Copy")] // cmp-sta
    [InlineData(
        KeepsInput + Taker + "struct Ou<F, A, B>\n    " + TakesAndPuts + "\n    public init() => ()\n    public struct Wr\n        Self is Tg<A, B>\n        public let f: F\n        public init(f: F) => self.f = f@move\n        " + PutsByF +
            "func mkw<F, A, B>(f: F, a: A, b: B) -> Ou<F, A, B>.Wr\n    " + TakesAndPuts + "\n    return Ou<F, A, B>.Wr.init(f@move)\n" + ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement)] // ou-ca: an outer Type's clause
    [InlineData(KeepsInput + Taker + ByCallable + " and Copy\n        " + PutsByF + KeepItem)] // ca-and: an operand
    [InlineData(KeepsInput + Taker + ByCallable + ", A is Copy\n        " + PutsByF + KeepItem)] // cmp-cpy: beside an atom of no evidence
    [InlineData(ByMaker, "() -> ((uniq/B, A) -> ())", "            let k = self.f()\n            k(o@move, x@move)\n", "() -> ((uniq/(ref/i32 during q), ref/i32 during p) -> ()) => keep\n")] // rfn: a Function value that the callable gives
    [InlineData(
        ByMaker,
        "() -> (() -> ((uniq/B, A) -> ()))",
        "            let k = self.f()()\n            k(o@move, x@move)\n",
        "() -> (() -> ((uniq/(ref/i32 during q), ref/i32 during p) -> ())) => func [] () -> ((uniq/(ref/i32 during q), ref/i32 during p) -> ()) => keep\n")] // rfnn: two levels
    [InlineData(
        ByMaker,
        "(uniq/Option<(uniq/B, A) -> ()>) -> ()",
        "            var e: Option<(uniq/B, A) -> ()> = .None\n            self.f(e@uniq)\n            match e@move\n                .Some(let k) => k(o@move, x@move)\n                .None => ()\n",
        "(e: uniq/Option<(uniq/(ref/i32 during q), ref/i32 during p) -> ()>) -> ()\n        let k: (uniq/(ref/i32 during q), ref/i32 during p) -> () = keep\n        e@follow = .Some(k@move)\n")] // rfu: one that it writes into a lent slot
    [InlineData(KeepsInput + Taker + TwoPaths + "struct Wr<F, A, B>\n    Self is C0<A, B> when " + TakesAndPuts + "\n        " + PutsByF + "    Self is C1<A, B> when " + TakesAndPuts + " and Copy\n" + KeepItem)] // tp-ent: both paths state it
    [InlineData(Taker + ByEither, "H is D, H is ref/i32 during b", "ref/i32 during p, i32")] // tph: what each path entails, not an atom that both state
    [InlineData(Taker + ByEither, "H is Same<D, ref/i32 during b>", "i32, ref/i32 during p")] // ev-un: a path by a Contract that supplies the identity, without evidence at this Self
    [InlineData(
        "contract Cv<A, B>\n    func conv(self: ref/Self, x: A, w: B) -> B\nstruct Wr<F, A, B>\n    Self is Cv<A, B> when F is Callable<(A) -> B>\n        public func conv(self: ref/Self, x: A, w: B) -> B => self.f(x@move)\n" + Wraps +
            "func give<V, P, Q>(h: ref/V, x: P, w: Q) -> Q\n    V is Cv<P, Q>\n    return h.conv(x@move, w@move)\n" + ByElement +
            "    let h = func [] (x: ref/i32 during p) -> ref/i32 during q => x\n    let s = mkw(h@move, z, m)\n    let r: ref/i32 during q = give(s@ref, c@follow[0]@ref, m)\n")] // rs-clo: a result
    [InlineData(
        "func same<T>(o: uniq/T during s, y: ref/T during t) -> uniq/T during (s and t) => o\ncontract Tl<A, B>\n    func put(self: ref/Self, o: uniq/B, w: ref/A, x: A)\n" +
            "struct Wr<F, A, B>\n    Self is Tl<A, B> when F is Callable<(uniq/B, ref/A) -> uniq/A>\n        public func put(self: ref/Self, o: uniq/B, w: ref/A, x: A) => self.f(o@move, w)@follow = x@move\n" + Wraps +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, w: ref/P, x: P)\n    V is Tl<P, Q>\n    h.put(o@move, w, x@move)\n" + ByElement +
            "    origin q outlives p\n    let s = mkw(same<ref/i32 during q>, z, m)\n    let zz: ref/i32 during p = z\n    var r: ref/i32 during q = m\n    give(s@ref, r@uniq, zz@ref, c@follow[0]@ref)\n")] // cmp-lnd: a place it lends (O-838 (A))
    public void ARecordKeepsWhatTheIdentitiesAndCallablesOfItsConformanceKeep(string program, params string[] parts)
    {
        var source = parts.Select((part, i) => (part, i)).Aggregate(program, (text, x) => text.Replace($"{{{x.i}}}", x.part, StringComparison.Ordinal));
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2]", MirBorrowsTest.Records(source + "    c@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source + "    let n = r@follow\n    c@follow = [1, 2]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.9.2: one member serves every path to a conformance, so where one of them gives nothing that relates Origins, the atoms of the others say nothing.
    [Theory]
    [InlineData(
        Taker + TwoPaths + "struct Wr<F, A, B>\n    Self is C0<A, B> when " + TakesAndPuts + "\n    Self is C1<A, B> when F is Copy\n    public let a: Option<A>\n    public let b: Option<B>\n    public init(f: F)\n        self.a = .None\n        self.b = .None\n" +
            "    public func put(self: ref/Self, o: uniq/B, x: A) => ()\nfunc mkw<F, A, B>(f: F, a: A, b: B) -> Wr<F, A, B> => Wr.init(f@move)\n" +
            "func g(z: ref/i32 during p, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n    let s = mkw(3, z, m)\n" + PutsElement)] // tp-ca: a Callable
    [InlineData(
        Taker + TwoPaths + "struct Wd<D, E> {b}\n    Self is C0<D, ref/i32 during b> when D is ref/i32 during b\n    Self is C1<D, ref/i32 during b> when E is Copy\n    public let d: Option<D>\n    public let e: Option<E>\n    public let w: Option<ref/i32 during b>\n" +
            "    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: D) => ()\nfunc g(s: ref/Wd<ref/i32 during p, i32>{t}, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n    origin t.b == q\n" +
            "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow[0]@ref)\n")] // tp-id: an identity
    [InlineData(
        KeepsInput + Taker + TwoPaths + "open struct Bs<F, A, B>\n    Self is C1<A, B>\n" + HeldInit + "    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
            "struct Wr<F, A, B>: Bs<F, A, B>\n    Self is C0<A, B> when " + TakesAndPuts + "\n    public init(f: F) : base(f@move) => ()\nfunc mkw<F, A, B>(f: F, a: A, b: B) -> Wr<F, A, B> => Wr.init(f@move)\n" +
            ByElement + "    let s = mkw(keep, z, m)\n" + PutsElement)] // iw5: a base's path without a condition
    public void AnAtomOfOnePathAmongSeveralKeepsNothing(string program)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records(program + "    c@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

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
