// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a callable that a contract hands its body keeps (SPEC 15.6.4: "for calls that the callee's body may make through a
/// callable the call hands it"; PLAN G2301): what a direct call of it by its instantiated signature keeps (the owner's O-840 (A)). Each
/// row is labelled from SPEC (I invalid, V valid) before any run.</summary>
public sealed partial class MirBorrowsTest
{
    private const string Unfit = "IncompatibleContractImplementation_Kd Self is Sk";

    // P holds a borrow at each of its Origins and an argument; its conformances follow.
    private const string TwoOrigins = "struct P<T> {a, b}\n    public let u: ref/i32 during a\n    public let w: ref/i32 during b\n    public let t: T\n" +
        "    public init(u: ref/i32 during a, w: ref/i32 during b, t: T)\n        self.u = u\n        self.w = w\n        self.t = t@move\n";

    // A known Self by what its declaration states: an `origin` relation (Rel), an identity of its argument (Idn), one below an exclusive layer (Buf), and one of the argument's associated
    // Type (Snk), whose Loan enters a place of its argument that the caller reads.
    private const string KnownSelves = """
        contract Get
            associate Out
            func get(self: ref/Self) -> Self.Out
        contract Tag
            associate K
            func store(self: uniq/Self, v: Self.K)
        contract Put
            associate In
            func put(self: uniq/Self, v: Self.In)
        struct Rel {a, b}
            origin a outlives b
            Self is Get
            associate Out is ref/i32 during b
            public let u: ref/i32 during a
            public let w: ref/i32 during b
            public init(u: ref/i32 during a, w: ref/i32 during b)
                self.u = u
                self.w = w
            public func get(self: ref/Self) -> ref/i32 during b => self.u
        struct Ph {o}
            public init() => ()
        struct Idn<T> {a}
            T is Ph during a
            Self is Get
            associate Out is ref/i32 during a
            public let u: ref/i32 during a
            public let t: T
            public init(u: ref/i32 during a, t: T)
                self.u = u
                self.t = t@move
            public func get(self: ref/Self) -> ref/i32 during a => self.u
        struct Buf<T> {a, h}
            T is uniq/Array<ref/i32 during a> during h
            Self is Get
            associate Out is ref/i32 during a
            public let u: ref/i32 during a
            public let t: T
            public init(u: ref/i32 during a, t: T)
                self.u = u
                self.t = t@move
            public func get(self: ref/Self) -> ref/i32 during a => self.t@follow[0]
        struct Mem {o, h}
            Self is Tag
            associate K is ref/i32 during o
            let q: uniq/Array<ref/i32 during o> during h
            public init(q: uniq/Array<ref/i32 during o> during h) => self.q = q@move
            public func store(self: uniq/Self, v: ref/i32 during o) => self.q@follow.append(v)
        struct Snk<T> {a}
            T is Tag
            T.(Tag).K is ref/i32 during a
            Self is Put
            associate In is ref/i32 during a
            public let u: ref/i32 during a
            public var t: T
            public init(u: ref/i32 during a, t: T)
                self.u = u
                self.t = t@move
            public func put(self: uniq/Self, v: ref/i32 during a) => self.t.store(v)
        func via<T>(t: ref/T) -> T.Out
            T is Get
            return t.get()
        func into<T>(t: ref/T, o: uniq/T.Out)
            T is Get
            o@follow = t.get()
        func add<T>(t: T, v: T.In)
            T is Put
            var s = t@move
            s.put(v@move)
        func mk(x: ref/i32 during o) -> Ph during o => Ph.init()
        func build(x: ref/i32 during o, q: uniq/Array<ref/i32 during o> during k) -> Buf<uniq/Array<ref/i32 during o> during k>{s}
            origin s.a == o
            origin s.h == k
            return Buf.init(x, q@move)
        func sink(x: ref/i32 during o, q: uniq/Array<ref/i32 during o> during k) -> Snk<Mem{m}>{s}
            origin s.a == o
            origin m.o == o
            origin m.h == k
            return Snk.init(x, Mem.init(q@move))

        """;

    // A requirement whose argument is an associated Type, and S, whose pick returns its argument's target (PLAN G2278 (c)'s held routes).
    private const string HeldPick = """
        contract Acc
            associate Arg
            func pick(self: ref/Self during q, e: Self.Arg) -> ref/i32 during q
        contract AccOf<E>: Acc
            Self.(Acc).Arg is E
        struct S {c}
            Self is AccOf<uniq/i32 during c>
            associate Acc.Arg is uniq/i32 during c
            public let v: ref/i32 during c
            public init(v: ref/i32 during c) => self.v = v
            public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref

        """;

    // H<V> has a member that calls V's pick, and g holds H<U> under U's own premise.
    private const string StoredPick = """
        struct H<V> {z}
            V is AccOf<uniq/i32 during z>
            public func call(self: ref/Self, a: ref/V during p, x: (uniq/i32 during z, i32)) -> ref/i32 during p => a.pick(x.0@move)
            public init() => ()

        """;

    private const string HeldG = """
        func g<U>(h: ref/U, y: uniq/i32 during w) -> i32
            U is AccOf<uniq/i32 during w>
            let k: H<U> during w = H.init()

        """;

    // G with S<X>, whose give returns t, and S2, whose give returns e's target; n calls give at V.
    private const string KnownSelfGive = """
        contract G
            associate E
            associate T
            func give(self: ref/Self, e: Self.(G).E, t: Self.(G).T) -> Self.(G).T
        struct S<X> {c}
            Self is G
            associate G.E is X
            associate G.T is ref/i32 during c
            public let v: ref/i32 during c
            public let o: Option<X>
            public init(v: ref/i32 during c, o: Option<X>)
                self.v = v
                self.o = o@move
            public func give(self: ref/Self, e: X, t: ref/i32 during c) -> ref/i32 during c => t
        struct S2 {c}
            Self is G
            associate G.E is uniq/i32 during c
            associate G.T is ref/i32 during c
            public let v: ref/i32 during c
            public init(v: ref/i32 during c) => self.v = v
            public func give(self: ref/Self, e: uniq/i32 during c, t: ref/i32 during c) -> ref/i32 during c => e@follow@ref
        func n<V>(a: ref/V, x: V.(G).E, t: V.(G).T) -> V.(G).T
            V is G
            return a.give(x@move, t@move)

        """;

    // A Closure that gives what it kept and keeps another value: the signature and the read of the kept one.
    private const string StoresIn = "(e: ref/i32 during w) -> ref/V during w\n        let old = ";

    // An Origin-free holder of z's Loan: Hd's `u64` Field.
    private const string OriginFreeHolder = "struct Hd {a}\n    public let r: ref/i32 during a\n    public let n: u64\n    public init(r: ref/i32 during a, n: u64)\n        self.r = r\n        self.n = n\n";

    // A Type of 34 nested Tuples, past StorageBound (32), with no Origin and no Loan anywhere (deep34-v).
    private const string Deep34 = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, i32))))))))))))))))))))))))))))))))))";

    // SPEC 15.6.4, 8.2.3, 15.3.5 (PLAN G2278 (c), G2301): the callable a held callee's contract hands its body is read at the instance that
    // holds it, in the calling definition's view (TyCtxt.InstanceScope): pick at V := U, whose U.(Acc).Arg g's premise makes uniq/i32
    // during w, so the result may hold x's target, and r may hold y's. `y@follow = 5` while r is used after is invalid; after r's last use
    // it is valid. The held rows (h-fldgen-i, which is m-heldgen4-i; h-fldord-i, h-nest-i, h-tuph2-i and r5-g-i, a member function in the place of a Field's Closure, whose
    // result names no Origin of x) were accepted on T2a 2f6467057, their natives reading freed memory; the own-frame rows (c-held-i, a
    // nested Item; h-loc-i, a local Closure; h-k-i, a requirement with no associated Type; c-clo-i, a Closure under its enclosing premises)
    // were accepted on T1 3b97be6ce. A requirement at a known Self (design-t 13.3: SPEC 8.6.1, 8.2.3) reads the Contract's signature through
    // the reference Self's conformance states, whose argument the premise's equals: con-req-i, get at Bag<ref/i32 during w> returning what
    // its Self holds, so j = w and r may hold y's. The handing contract also assumes the conformance's published conditions (design-t
    // 15.1: SPEC 8.6.1, 15.6.1): cnd2-i, put at S storing x in *o under the a outlives b that S's conformance publishes for its inferred W.
    [Theory]
    [InlineData(HeldPick + StoredPick + HeldG + "    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-fldgen-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public func call(self: ref/Self, x: (uniq/i32 during z, i32), a: ref/V during p) -> ref/i32 during p => a.pick(x.0@move)\n    public init() => ()\n" + HeldG + "    let r = k.call((y@follow@uniq, 0), h)\n", "    ")] // h-fldord-i
    [InlineData(HeldPick + StoredPick + "struct O<U> {w}\n    U is AccOf<uniq/i32 during w>\n    public let k: H<U> during w\n    public init() => self.k = H.init()\n    public func go(self: ref/Self, h: ref/U, y: uniq/i32 during w) -> i32\n        let r = self.k.call(h, (y@follow@uniq, 0))\n", "        ")] // h-nest-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k@move, 0)\n    let r = t.0.call(h, (y@follow@uniq, 0))\n", "    ")] // h-tuph2-i
    [InlineData(HeldPick + "struct One<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\nstruct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public func call(self: ref/Self, a: ref/V during p, x: One<uniq/i32 during z>) -> ref/i32 during p => a.pick(x.t@move)\n    public init() => ()\n" + HeldG + "    let r = k.call(h, One.init(t: y@follow@uniq))\n", "    ")] // r5-g-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V, y: uniq/i32 during z) -> i32\n        func n(a: ref/V during p, x: uniq/i32 during z) -> ref/i32 during p => a.pick(x@move)\n        let f = n\n        let r = f(h, y@follow@uniq)\n", "        ")] // c-held-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V during d, y: uniq/i32 during z) -> i32\n        let f = func [h] (x: (uniq/i32 during z, i32)) -> ref/i32 during d => h.pick(x.0@move)\n        let r = f((y@follow@uniq, 0))\n", "        ")] // h-loc-i
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref\nstruct H<V> {z}\n    V is K<uniq/i32 during z>\n    public func call(self: ref/Self, a: ref/V during p, x: (uniq/i32 during z, i32)) -> ref/i32 during p => a.pick(x.0@move)\n    public init() => ()\nfunc g<U>(h: ref/U, y: uniq/i32 during w) -> i32\n    U is K<uniq/i32 during w>\n    let k: H<U> during w = H.init()\n    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-k-i
    [InlineData(HeldPick + "func k<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is AccOf<uniq/i32 during w>\n    let f = func [h] (e: uniq/i32 during w) -> ref/i32 during d => h.pick(e@move)\n    let r = f(y@follow@uniq)\n", "    ")] // c-clo-i
    [InlineData("contract Src<A>\n    func get(self: ref/Self) -> A\nstruct Bag<T>\n    T is Copy\n    Self is Src<T>\n    public var v: T\n    public init(v: T) => self.v = v\n    public func get(self: ref/Self) -> T => self.v\nfunc run<V>(h: ref/V, d: ref/i32 during j) -> ref/i32 during j\n    V is Src<ref/i32 during j>\n    return h.get()\nfunc g(y: uniq/i32 during v, o: ref/i32 during w) -> i32\n    origin v outlives w\n    let e: ref/i32 during w = y@follow@ref\n    let b: Bag<ref/i32 during w> = Bag.init(e)\n    let r: ref/i32 during w = run(b@ref, o)\n", "    ")] // con-req-i
    [InlineData("contract Tg<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {a, b}\n    Self is Tg<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/S{t}, m: ref/i32 during q, y: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, y@follow@ref)\n", "    ")] // cnd2-i
    public void AHandedCallableKeepsWhatItsDirectCallKeeps(string head, string indent)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records($"{head}{indent}y@follow = 5\n{indent}return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}{indent}let t9 = r@follow\n{indent}y@follow = 5\n{indent}return t9\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4 (PLAN G2311): a member function takes x of an abstract T, which its body cannot call, though the instance shows a Function
    // Type there. r keeps e by the member's own signature, as V may be i32 (the owner's O-981 (1); before it r kept nothing of e, hinstb).
    [Fact]
    public void AMemberIsHandedNoCallableThatOnlyItsInstanceShows()
        => Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records("struct H<T, U> {z}\n    T is Owned\n    U is Owned\n" +
            "    public func call(self: ref/Self, x: T, e: ref/i32 during z, o: ref/U during z) -> ref/U during z => o\n    public init() => ()\n" +
            "func g<V>(f: (ref/i32) -> ref/V, o: ref/V during w, y: uniq/i32 during w, p: (ref/V) -> i32) -> i32\n    V is Owned\n" +
            "    let h: H<(ref/i32) -> ref/V, V> during w = H.init()\n    let r = h.call(f@move, y@follow@ref, o)\n    y@follow = 5\n    return p(r)\npublic func main() => ()\n"));

    // SPEC 8.10 ("`owner` acquires by Copy or `@move`, borrows the value for a Shared or Exclusive body"), 7.7.3, 15.6.4 (G2401's stop 1,
    // M's ruling): at an owner bound, a Closure with a Shared (f-own) or Exclusive (s1-ownu) body is called through a borrow of the acquired
    // value, so its record's input 0 lies one read above the bound's parameter 0 (TyCtxt.RecordOf's lift): r, its result, keeps the captured
    // borrow of m. `m = 5` while r is used after is invalid; after r's last use it is valid (fail-before on the receiver-as-parameter-0 WIP
    // without the lift: each -i accepted).
    [Theory]
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F, U>(f: F) -> U\n    F is Callable<owner, () -> U>\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    let k = func [m@ref] () => m\n    let r = app(k@move)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // f-own-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F, U>(f: F) -> U\n    F is Callable<owner, () -> U>\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    let k = func [m@ref] () => m\n    let r = app(k@move)\n    let z9 = see(r)\n    m = 5\n    return z9\n", "")] // f-own-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F, U>(f: F) -> U\n    F is Callable<owner, () -> U>\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let p = m@ref\n    var w = n@uniq\n    let k = func [p, w@move] ()\n        w@follow = 3\n        return p\n    let r = app(k@move)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // s1-ownu-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F, U>(f: F) -> U\n    F is Callable<owner, () -> U>\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let p = m@ref\n    var w = n@uniq\n    let k = func [p, w@move] ()\n        w@follow = 3\n        return p\n    let r = app(k@move)\n    let z9 = see(r)\n    m = 5\n    return z9\n", "")] // s1-ownu-v
    public void AnOwnerBoundBorrowsItsValueForASharedOrExclusiveBody(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.8.2, 15.6.4 ("including storage reached through a Closure's captures"; BU-60; PLAN G2464): a Closure's environment bindings are
    // Fields of its receiver with their own declared Types, so what a handed callable gives (f from a bound, m from a requirement) stays in the
    // capture the body stores it in, as in a method's Field, and the next call reads it: a `var` capture (clo-prm-var, read by a result and by a
    // write), a Tuple in one (clo-prm-tup), what a `uniq` capture refers to (clo-prm-unq), a requirement's result (clo-req-var), a held
    // Closure's own capture (prm-hvar), a Consuming body's (prm-own). The write of y before the next read is invalid, after the last one valid.
    // Fail-before on b4641cfdf: each invalid row accepted, its native reading freed memory.
    [Theory]
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-var-res
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = (o, 1)\n    var c = func [f@ref, var s0] " + StoresIn + "s0.0\n        s0.0 = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-tup-res
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c = func [f@ref, s0@uniq] " + StoresIn + "s0@follow\n        s0@follow = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-unq-res
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var t1 = o\n    var t2 = o\n    var c = func [f@ref, var s0] (e: ref/i32 during w, out: uniq/(ref/V during w)) -> ()\n        let old = s0\n        s0 = f(e)\n        out@follow = old", "c(y@follow@ref, t1@uniq)", "c(z, t2@uniq)", "t2")] // clo-prm-var-out
    [InlineData("F is Mk<V>", "var s0 = o\n    var c = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f.mk(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-req-var-res
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c1 = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f(e)\n        return old\n    var c = func [var c1@move] (e: ref/i32 during w) -> ref/V during w => c1(e)", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // prm-hvar
    [InlineData("F is Callable<(ref/i32) -> ref/V>", "var s0 = o\n    let t = Tk.init()\n    let c = func [f@ref, s0@uniq, t@move] (e: ref/i32 during w) -> ()\n        s0@follow = f(e)\n        eat(t@move)", "c@move(y@follow@ref)", "let r2 = s0", "r2")] // prm-own
    public void AClosuresEnvironmentKeepsWhatAHandedCallableGives(string premise, string body, string first, string next, string read)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records(CapturedHand(premise, body, first, $"y@follow = 5\n    {next}\n    return p({read})")));
        Assert.Equal(string.Empty, Records(CapturedHand(premise, body, first, $"{next}\n    let s = p({read})\n    y@follow = 5\n    return s")));
    }

    // The same for what a held Closure's `uniq` capture refers to (prm-hunq): the write of y before the next read is invalid. Its valid twin is
    // refused too, by false records of f and s0 (PLAN G2622, `hunq-v`), which this invalid half has beside its own.
    [Fact]
    public void AHeldClosuresUniqCaptureKeepsWhatAHandedCallableGives()
        => Assert.Contains("ComparisonLoanConflict_Kd y@follow = 5", Records(CapturedHand(
            "F is Callable<(ref/i32) -> ref/V>",
            "var s0 = o\n    var c1 = func [f@ref, s0@uniq] " + StoresIn + "s0@follow\n        s0@follow = f(e)\n        return old\n    var c = func [var c1@move] (e: ref/i32 during w) -> ref/V during w => c1(e)",
            "let r = c(y@follow@ref)",
            "y@follow = 5\n    let r2 = c(z)\n    return p(r2)")).Split("; "));

    // SPEC 15.6.4 ("including storage reached through a Closure's captures", "for calls that the callee's body may make through a callable
    // the call hands it", "through its result or its writes", "These rules compose through any number of such calls"; G2401's Rule E): a
    // handed callable's record writes, through its call receiver (parameter 0), the storage its captures reach, and Compose places those
    // storages as it places any parameter's. 14 of the 15 routes of g2401/routes.md, F2's Closure (f2c) and the witnesses ne-hand, h-clo,
    // h-cloo, h-own, h-uniq (a visible callee storing e in f), h-helper and f-retu: each -i refused at its write, each -v valid (n-hclo is
    // g-clo's text; h-uniq has no V twin). Route 13 (g-aftk-i: k's
    // write after g hands f on, whose Closure writes past its capture) and s2-fnt-i stay open (PLAN G2409, the owner's O-879 (A)): a storage
    // an abstract part's instance holds past a reference is not yet told from the part's own, so g-fld-v and g-loc-v stay valid here, and s2-twoa-v (T's root keeps
    // nothing) and s2-aftz-v (per argument) too. s2-envw-v is invalid by rule R (SPEC 15.6, "A name that a callable's Type writes more than
    // once, in its signature or in its captures, is one Origin there"; the owner's O-906 (A); DECISIONS Q34): w of its input is w behind the
    // captured `s`, whatever its body writes; s2-twoa-v, which does not capture s, is the way out. Fail-before on 55269c18a: every -i but
    // f-retu-i accepted.
    [Theory]
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-hand1-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-hand1-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc mid<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    mid(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-hand2-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc mid<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    mid(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-hand2-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc app<F, A>(f: uniq/F, a: A) -> ()\n    F is Callable<uniq, (A) -> ()>\n    f@follow(a@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    app(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-handgen-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc app<F, A>(f: uniq/F, a: A) -> ()\n    F is Callable<uniq, (A) -> ()>\n    f@follow(a@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    app(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-handgen-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clo-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clo-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clor-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clor-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc cput<C>(c: uniq/C, x: Ca during w) -> ()\n    origin j.at == w\n    C is Callable<uniq, (Ca{j}) -> ()>\n    c@follow(x@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    cput(c@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clo2-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc cput<C>(c: uniq/C, x: Ca during w) -> ()\n    origin j.at == w\n    C is Callable<uniq, (Ca{j}) -> ()>\n    c@follow(x@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    cput(c@uniq, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clo2-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@move)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-val-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@move)\n", "")] // g-val-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc puto<F>(f: F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<owner, (Ca{j}) -> ()>\n    f@move(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<owner, (Ca{j}) -> ()>\n    puto(f@move, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@move)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-own-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc puto<F>(f: F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<owner, (Ca{j}) -> ()>\n    f@move(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<owner, (Ca{j}) -> ()>\n    puto(f@move, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@move)\n", "")] // g-own-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nstruct Bx<F>\n    public var f: F\n    public init(f: F) => self.f = f@move\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, b: uniq/Bx<F>) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(b@follow.f@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    var b = Bx.init(f@move)\n    g(y, b@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-fld-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nstruct Bx<F>\n    public var f: F\n    public init(f: F) => self.f = f@move\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, b: uniq/Bx<F>) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(b@follow.f@uniq, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    var b = Bx.init(f@move)\n    g(y, b@uniq)\n", "")] // g-fld-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc putt<F>(p: (uniq/F during v, i32), c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    p.0@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    putt((f, 1), Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-tup-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc putt<F>(p: (uniq/F during v, i32), c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    p.0@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    putt((f, 1), Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-tup-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(f: uniq/F, y: uniq/Array<i32> during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(f@uniq, y)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-ordr-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(f: uniq/F, y: uniq/Array<i32> during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(f@uniq, y)\n", "")] // g-ordr-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(f: uniq/F, y: uniq/Array<i32> during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(f@uniq, y)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-ordr-clo-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(f: uniq/F, y: uniq/Array<i32> during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(f@uniq, y)\n", "")] // g-ordr-clo-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var i: i32 = 0\n    while i < 2\n        put(f, Ca.init(y@follow[0]@ref))\n        y@follow = [1, 2, 3, 4]\n        i += 1\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-loop-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    y@follow = [1, 2, 3, 4]\n    var i: i32 = 0\n    while i < 2\n        put(f, Ca.init(y@follow[0]@ref))\n        i += 1\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-loop-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, d: ref/i32 during w) -> i32\n    var loc: ref/i32 during w = d\n    var f = func [loc@uniq] (x: Ca during w) => loc@follow = x.v\n    g(y, f@move)\n    return loc@follow\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-loc-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, d: ref/i32 during w) -> i32\n    var loc: ref/i32 during w = d\n    var f = func [loc@uniq] (x: Ca during w) => loc@follow = x.v\n    g(y, f@move)\n    return loc@follow\n", "")] // g-loc-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc look(v: ref/i32) -> () => ()\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w, p: (ref/i32) -> ()) -> ()\n        p(x.v)\n        f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref), look)\n    y@follow = [1, 2, 3, 4]\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // f2c-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc look(v: ref/i32) -> () => ()\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    var c = func [f@move] (x: Ca during w, p: (ref/i32) -> ()) -> ()\n        p(x.v)\n        f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref), look)\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // f2c-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc each<F>(e: ref/i32 during b, x: ref/i32 during p, cb: uniq/F) -> ()\n    origin b outlives p\n    origin c.at == p\n    F is Callable<uniq, (Ca{c}) -> ()>\n    cb@follow(Ca.init(e))\nfunc g<F>(y: uniq/Array<i32> during w, o: ref/i32 during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    each(y@follow[0]@ref, o, f)\n    y@follow = [1, 2, 3, 4]\nfunc k(y2: ref/i32 during w, y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, y2, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // ne-hand-i
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc each<F>(e: ref/i32 during b, x: ref/i32 during p, cb: uniq/F) -> ()\n    origin b outlives p\n    origin c.at == p\n    F is Callable<uniq, (Ca{c}) -> ()>\n    cb@follow(Ca.init(e))\nfunc g<F>(o0: ref/i32 during w, y: uniq/Array<i32> during w, o: ref/i32 during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    each(o0, o, f)\n    y@follow = [1, 2, 3, 4]\nfunc k(o0: ref/i32 during w, y2: ref/i32 during w, y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(o0, y, y2, f@uniq)\n", "")] // ne-hand-v
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/i32 during w, f: uniq/F) -> i32\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    var c = func [f@move] (x: Cu during w) => f@follow(x@move)\n    c(Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-clo-i
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/i32 during w, f: uniq/F) -> i32\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    var c = func [f@move] (x: Cu during w) => f@follow(x@move)\n    y@follow = 5\n    c(Cu.init(y@follow@ref))\n    return 1\n", "")] // h-clo-v
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/i32 during w, f0: F) -> i32\n    origin j.at == w\n    F is Callable<owner, (Cu{j}) -> ()>\n    let c = func [f0@move] (x: Cu during w) => f0@move(x@move)\n    c@move(Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-cloo-i
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(y: uniq/i32 during w, f0: F) -> i32\n    origin j.at == w\n    F is Callable<owner, (Cu{j}) -> ()>\n    let c = func [f0@move] (x: Cu during w) => f0@move(x@move)\n    y@follow = 5\n    c@move(Cu.init(y@follow@ref))\n    return 1\n", "")] // h-cloo-v
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F>(e: ref/i32 during b, x: ref/i32 during p, cb: F) -> ()\n    origin b outlives p\n    origin c.at == p\n    F is Callable<owner, (Cu{c}) -> ()>\n    cb@move(Cu.init(e))\nfunc g<F>(o: ref/i32 during w, y: uniq/i32 during w, f0: F) -> i32\n    origin j.at == w\n    F is Callable<owner, (Cu{j}) -> ()>\n    var f = f0@move\n    each(y@follow@ref, o, f@move)\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-own-i
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F>(e: ref/i32 during b, x: ref/i32 during p, cb: F) -> ()\n    origin b outlives p\n    origin c.at == p\n    F is Callable<owner, (Cu{c}) -> ()>\n    cb@move(Cu.init(e))\nfunc g<F>(o: ref/i32 during w, y: uniq/i32 during w, f0: F) -> i32\n    origin j.at == w\n    F is Callable<owner, (Cu{j}) -> ()>\n    var f = f0@move\n    y@follow = 5\n    each(y@follow@ref, o, f@move)\n    return 1\n", "")] // h-own-v
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F>(e: ref/i32 during b, x: ref/i32 during p, cb: uniq/F) -> ()\n    origin b outlives p\n    origin c.at == p\n    F is Callable<uniq, (Cu{c}) -> ()>\n    cb@follow(Cu.init(e))\nfunc g<F>(o: ref/i32 during w, y: uniq/i32 during w, f0: F) -> i32\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    var f = f0@move\n    each(y@follow@ref, o, f@uniq)\n    y@follow = 5\n    return see(f@ref)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-uniq-i
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Cu during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/i32 during w, f: uniq/F) -> i32\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    put(f, Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-helper-i
    [InlineData("struct Cu {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Cu during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/i32 during w, f: uniq/F) -> i32\n    origin j.at == w\n    F is Callable<uniq, (Cu{j}) -> ()>\n    y@follow = 5\n    put(f, Cu.init(y@follow@ref))\n    return 1\n", "")] // h-helper-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc mapu<F, T, U>(g: uniq/F, x: T) -> U\n    F is Callable<uniq, (T) -> U>\n    return g@follow(x@move)\nfunc g() -> i32\n    var m: i32 = 1\n    var k = func [m@ref] (z: i32) => m\n    let r = mapu(k@uniq, 0)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // f-retu-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc mapu<F, T, U>(g: uniq/F, x: T) -> U\n    F is Callable<uniq, (T) -> U>\n    return g@follow(x@move)\nfunc g() -> i32\n    var m: i32 = 1\n    var k = func [m@ref] (z: i32) => m\n    let r = mapu(k@uniq, 0)\n    let t = see(r)\n    m = 5\n    return t\n", "")] // f-retu-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F, T>(y: uniq/Array<i32> during w, f: uniq/F, t: uniq/T) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, d: ref/i32 during w, s: uniq/(ref/i32 during w)) -> ()\n    var loc: ref/i32 during w = d\n    var f = func [loc@uniq] (x: Ca during w) => loc@follow = x.v\n    g(y, f@uniq, s)\n    y@follow = [1, 2, 3, 4]\n", "")] // s2-twoa-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var r: ref/i32 during w = s@follow\n    var f = func [var r, s@move] (x: Ca during w) => r = x.v\n    g(y, f@uniq)\n    y@follow = [1, 2, 3, 4]\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // s2-envw-v
    [InlineData("struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc put<F>(f: uniq/F, c: Ca during w) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(c@move)\nfunc g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w), z: uniq/Array<i32> during w) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n    z@follow = [1, 2, 3, 4]\n", "")] // s2-aftz-v
    public void AHandedCallablesReceiverWritesTheStorageItsCapturesReach(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.6.4 "through its writes" (design-t 13.1; BU-66): a writer handed `uniq/Bx<uniq/T during a>` may write its E argument into
    // the T behind the borrow Bx holds, so f's x keeps child, and g's other with it; v@follow = 5 while its Loan is held (r6-bxa-i, a guard
    // of the written storages each Reached entry names; its V twin r6-bxa-v is refused alike, PLAN G2301's precision gap).
    [Fact]
    public void AHandedWriterKeepsWhatItMayWriteThroughABorrowItsArgumentHolds()
        => Assert.Equal("ComparisonLoanConflict_Kd v@follow = 5", Records(
            "struct Bx<U>\n    public var item: U\n    public init(item: U) => self.item = item@move\n" +
            "func f<T, E>(x: uniq/T during a, y: E, ka: ref/i32 during a, set: (uniq/(Bx<uniq/T during a>), E) -> ()) -> ()\n    return\n" +
            "func g<T>(value: uniq/i32 during o, other: uniq/T during a, ka: ref/i32 during a, set: (uniq/(Bx<uniq/T during a>), uniq/i32 during o) -> ()) -> ()\n" +
            "    var v = value@move\n    let child: uniq/i32 during o = v\n    f<T, uniq/i32 during o>(other@move, child@move, ka, set@move)\n    v@follow = 5\n" +
            "public func main() => ()\n"));

    // SPEC 15.6.4, 15.6.1, O-840 (A) (design-t 14.4): a requirement at a Self with no abstract part relates only what its conformance
    // relates, never every fixed Origin of Self to every output (R4-M52's erased relations). give at `S<uniq/i32 during w> during u`
    // relates w to nothing of u, so r holds s's Loan and not y's (t2w2-d2-opn-v on the Item Value path, d2-opnd-v by a direct call, both
    // refused before); at S2, whose give returns e's target, r holds y's (their -i twins).
    [Theory]
    [InlineData("func g(h: ref/(S<uniq/i32 during w> during u), y: uniq/i32 during w, s: ref/i32 during u) -> i32\n    let f = n<S<uniq/i32 during w> during u>\n    let r = f(h, y@follow@uniq, s)\n", "")] // t2w2-d2-opn-v
    [InlineData("func g(h: ref/(S<uniq/i32 during w> during u), y: uniq/i32 during w, s: ref/i32 during u) -> i32\n    let r = n<S<uniq/i32 during w> during u>(h, y@follow@uniq, s)\n", "")] // d2-opnd-v
    [InlineData("func g(h: ref/(S2 during w), y: uniq/i32 during w, s: ref/i32 during w) -> i32\n    let f = n<S2 during w>\n    let r = f(h, y@follow@uniq, s)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // t2w2-d2-opn-i
    [InlineData("func g(h: ref/(S2 during w), y: uniq/i32 during w, s: ref/i32 during w) -> i32\n    let r = n<S2 during w>(h, y@follow@uniq, s)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // d2-opnd-i
    public void ARequirementAtAKnownSelfRelatesOnlyWhatItsConformanceRelates(string g, string expected)
        => Assert.Equal(expected, Records($"{KnownSelfGive}{g}    y@follow = 5\n    return r@follow\npublic func main() => ()\n"));

    // SPEC 15.6.4, 8.6.1, 8.9.2 (the owner's O-1214 (A); PLAN G2658; `rp-inst/cl/*`): a conformance that the call knows by a Constraint of its callee alone relates what its
    // conditions relate, `a outlives b` by W, and by it an argument taken exclusively may keep n's borrow at s.w, whether or not the Contract has a requirement to call.
    [Theory]
    [InlineData("", "P", "uniq", true)] // cl-req-none-i
    [InlineData("func id(self: ref/Self) -> ()", "P", "uniq", true)] // cl-req-ref-i
    [InlineData("", "Child", "uniq", true)] // cl-via-child-i
    [InlineData("", "P", "ref", false)]
    [InlineData("", "Child", "ref", false)]
    public void AConstraintOfACalleeRelatesWhatItsConformancesConditionsDo(string requirement, string asked, string borrow, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n = [1, 2]" : string.Empty, Records(
            $"contract P\n    associate W\n    {requirement}\ncontract Child: P\nstruct S {{a, b}}\n    Self is Child\n    associate P.W is Option<ref/(ref/i32 during a) during b>\n" +
            (requirement.Length == 0 ? string.Empty : $"    public {requirement} => ()\n") +
            "    public var v: ref/i32 during a\n    public var w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" +
            $"func run<E>(e: {borrow}/E) -> ()\n    E is {asked}\n    return\n" +
            $"func go() -> i32\n    let m: i32 = 5\n    var n: Array<i32> = [7, 8]\n    var s = S.init(n[0]@ref, m@ref)\n    run(s@{borrow})\n    let w = s.w\n    n = [1, 2]\n    return w@follow\npublic func main() => ()\n"));

    // As above (`rp-inst/lu/*`): of the paths that the use has, whatever their order, what each needs is related; one that needs nothing leaves nothing. q's region is one that the
    // body reads as `static`, p's outlives nothing but a, which the call's contract, whose Origins are numbered, knows from each other (Binding.ReadsStatic).
    [Theory]
    [InlineData("T is Owned", "K is Owned, Y is Mix", "a", true)] // lu-ns-fo-ab-i
    [InlineData("K is Owned, Y is Mix", "T is Owned", "a", true)] // lu-ns-fo-ba-i
    [InlineData("T is Owned, Y is Mix", "K is Owned", "a", false)] // lu-ns-of-ab-v
    [InlineData("K is Owned", "T is Owned, Y is Mix", "a", false)] // lu-ns-of-ba-v
    [InlineData("T is Owned, Y is Mix", "K is Owned, Y is Mix", "static", true)] // lu-ss-oo-ab-i
    [InlineData("T is Owned, Y is Mix", "K is Owned", "static", false)] // lu-ss-of-ab-v
    public void AConstraintOfACalleeRelatesWhatEachPathOfItsUseNeeds(string one, string other, string end, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n = 7" : string.Empty, Records(
            "contract Mix\n    associate W\nstruct S {a, b}\n    Self is Mix\n    associate Mix.W is Option<ref/(ref/i32 during a) during b>\n" +
            "    public var v: ref/i32 during a\n    public var w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" +
            $"contract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct D<T, K, Y, X, Z>\n    Self is A<X> when {one}\n    Self is B<Z> when {other}\n" +
            "    public var t: Option<T>\n    public var k: Option<K>\n    public var y: Y\n    public var x: X\n    public var z: Z\n    public init(t: Option<T>, k: Option<K>, y: Y, x: X, z: Z)\n" +
            "        self.t = t@move\n        self.k = k@move\n        self.y = y@move\n        self.x = x@move\n        self.z = z@move\nfunc need<E>(d: uniq/E) -> ()\n    E is P<i32>\n    return\n" +
            $"func go(xa: ref/i32 during a) -> i32\n    let p0: Option<ref/i32 during {end}> = .None\n    var p = p0\n    let q0: Option<ref/i32 during static> = .None\n    var q = q0\n    var n = 5\n    let m = 6\n" +
            "    let y = S.init(n@ref, m@ref)\n    var z = D.init(p@move, q@move, y@move, 1, 2)\n    need(z@uniq)\n    let w = z.y.w\n    n = 7\n    return w@follow\npublic func main() => ()\n"));

    // As above, of a Type that a requirement gives (`rp-inst/rvm/s-sf-stat-*`): Near's Key asks that A outlives b; A is X.Item at `static` and at n's borrow, so s.y may keep that borrow.
    [Theory]
    [InlineData("uniq", true)]
    [InlineData("ref", false)]
    public void AConstraintOfACalleeRelatesTheOriginsOfAnAssociatedType(string borrow, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n = 8" : string.Empty, Records(
            "contract Keyed\n    associate Key\ncontract Lend\n    associate Item(o, p) is Copy\n    func item(self: ref/Self, a: Option<ref/i32 during o>, b: Option<ref/i32 during p>) -> Self.Item(o, p)\n" +
            "struct Near<A> {b}\n    Self is Keyed\n    associate Keyed.Key is Option<ref/A during b>\n    public var x: A\n    public var y: ref/i32 during b\n" +
            $"    public init(x: A, y: ref/i32 during b)\n        self.x = x@move\n        self.y = y\nfunc run<E>(e: {borrow}/E) -> ()\n    E is Keyed\n    return\n" +
            "func go<X>(x: ref/X) -> i32\n    X is Lend\n    let m: i32 = 5\n    var n: i32 = 7\n    let q0: Option<ref/i32 during static> = .None\n    var q = q0\n    let k: Option<ref/i32> = .Some(n@ref)\n" +
            $"    var s = Near.init(x.item(q, k), m@ref)\n    run(s@{borrow})\n    let w = s.y\n    n = 8\n    return w@follow\npublic func main() => ()\n"));

    // As above, without an exclusive borrow (`f-repairs/specbound/p4/{q-org,e-day}-*`): Rel's Z publishes `p outlives q`, so its Y, a Cu during q, may hold what t's p borrows. A specialization
    // may use the relation in its body; the limit that it meets today leaves the caller's record.
    [Theory]
    [InlineData("func pick<T>(t: ref/T, n: T.Y) -> T.Y\n    T is Two\n    return n@move", "pick(t@ref, Cu.init(k@ref))", "")]
    [InlineData("func pick<T>(t: ref/T) -> T.Y\n    T is Two\n    return $abort(\"no\")\nspecialize func pick<Rel>(t: ref/Rel) -> Cu => Cu.init(t.x)", "pick(t@ref)", "Unsupported_Kd Cu.init(t.x)")]
    public void AnAssociatedTypeOfACalleesConstraintMayHoldWhatOutlivesIt(string pick, string call, string limit)
    {
        string At(string use) => Records(
            "struct Cu {c}\n    Self is Copy\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\ncontract Two\n    associate Y\n    associate Z\n" +
            "struct Rel {p, q}\n    Self is Two\n    associate Two.Y is Cu during q\n    associate Two.Z is ref/(ref/i32 during p) during q\n    public let x: ref/i32 during p\n    public let y: ref/i32 during q\n" +
            $"    public init(x: ref/i32 during p, y: ref/i32 during q)\n        self.x = x\n        self.y = y\n{pick}\nfunc g(values: uniq/Array<i32>) -> i32\n    let k: i32 = 5\n" +
            $"    let t = Rel.init(values@follow[0]@ref, k@ref)\n    let b = {call}\n    {use}\n    return n\npublic func main() => ()\n");
        Assert.Equal((limit + "; ComparisonLoanConflict_Kd values@follow = [91]").TrimStart(';', ' '), At("values@follow = [91]\n    let n = b.v@follow"));
        Assert.Equal(limit, At("let n = b.v@follow\n    values@follow = [91]"));
    }

    // The owner's O-1214 (A), its second program (`rp-inst/cl/cl-join-none-v`): Pair<A, B> is Pair<V, V> at the call, by a Type argument of the call alone, and no condition of Same relates
    // the two, so x keeps no Loan of n.
    [Fact]
    public void AConstraintOfACalleeRelatesNothingThatItsArgumentsAloneJoin()
        => Assert.Equal(string.Empty, Records(
            "contract Pair<A, B>\nstruct Same<V>\n    Self is Pair<V, V>\nfunc offer<T, A, B>(best: uniq/A, x: B) -> ()\n    T is Pair<A, B>\n    return\n" +
            "func go(m: ref/i32 during v, n: uniq/Array<i32> during v) -> i32\n    var x: ref/i32 during v = m\n    offer<Same<ref/i32 during v>, ref/i32 during v, ref/i32 during v>(x@uniq, n@follow[0]@ref)\n" +
            "    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // SPEC 15.6.4, "the subject and the arguments of a Contract reference" (PLAN G3471; `g3471/p/fa-{fn,cont,when,swap,tpar}-*`): S states P at a Type during b and at one that a
    // outlives, by W, so what the call gives at Y may stand in X, whichever Constraint asks for it; where W is i32 no condition relates the two.
    [Theory]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "func run<E, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    E is P<X, Y>\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S {a, b}\n    Self is Q<ref/i32 during a, ref/i32 during b>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "func run<E, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    E is Q<Y, X>\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S<T> {o}\n    Self is P<ref/i32 during o, T>", "Option<ref/T during o>", "S<ref/i32 during a> during b", "func run<E, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    E is P<X, Y>\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "struct G<E, X, Y>\n    E is P<X, Y>\n    public init() => ()\n    public func run(self: ref/Self, e: ref/E, x: uniq/X, y: Y) -> () => ()", "let g: G<S{u}, ref/i32 during b, ref/i32 during a> = G.init()\n        origin u.a == a\n        origin u.b == b\n    g.run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "contract K\nstruct D<E, X, Y>\n    Self is K when E is P<X, Y>\n    public var e: E\n    public var x: X\n    public var y: Y\n    public init(e: E, x: X, y: Y)\n        self.e = e@move\n        self.x = x@move\n        self.y = y@move\nfunc run<F>(d: uniq/F) -> ()\n    F is K\n    return", "var d: D<S{u}, ref/i32 during b, ref/i32 during a> = D.init(s@move, m, n@follow[0]@ref)\n        origin u.a == a\n        origin u.b == b\n    run(d@uniq)\n    x = d.x")]
    public void AConstraintOfACalleeRelatesTheArgumentsOfItsReference(string subject, string related, string given, string callee, string call)
    {
        string At(string bound) => Records(
            $"contract P<X, Y>\n    associate W\ncontract Q<A, B>: P<B, A>\nstruct {subject}\n    associate W is {bound}\n    public init() => ()\n{callee}\n" +
            $"func go(s: {given}, m: ref/i32 during b, n: uniq/Array<i32> during a) -> i32\n    origin a outlives b\n{(given == "S{t}" ? "    origin t.a == a\n    origin t.b == b\n" : string.Empty)}" +
            $"    var x: ref/i32 during b = m\n    {call}\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", At(related));
        Assert.Equal(string.Empty, At("i32"));
    }

    // As above, the owner's O-1214 (A) (`g3471/rv/p/{col-i,col-rev-v,mg-gen-*}`): the condition relates places of the conformance as it is declared. Where the call makes a and b one
    // Origin, X is still related to Y and Y not to X; where it makes K and V one Type, a condition on V relates nothing at K; where it makes c one with both, Y at c reaches no slot
    // that a condition leads on to X (`g3471/rv/r1/life-v`). What an heir's own clauses make one is one Origin of its conformance, whose base's condition relates two (the owner's
    // O-1258 (A): "between two different Origins"; `g3471/rv/r1/inh1-i`).
    [Theory]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", true)]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq", false)]
    [InlineData("S<K, V> {o}\n    Self is P<ref/i32 during o, K>", "Option<ref/K during o>", "S<ref/i32 during a, ref/i32 during a> during b", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", true)]
    [InlineData("S<K, V> {o}\n    Self is P<ref/i32 during o, K>", "Option<ref/V during o>", "S<ref/i32 during a, ref/i32 during a> during b", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", false)]
    [InlineData("S {a, b, c}\n    Self is P<ref/i32 during b, ref/i32 during c>", "Option<ref/(ref/i32 during a) during b>", "S{t}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", false)]
    [InlineData("S {o}: B{h}\n    origin h.a == o\n    origin h.b == o\n    public init() => ()\nopen struct B {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "S during a", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", false)]
    public void AConditionRelatesThePlacesOfItsDeclaration(string subject, string related, string given, string parameters, string arguments, bool kept)
    {
        var held = given.EndsWith("during b", StringComparison.Ordinal) ? "b" : "a";
        var origins = given == "S{t}" ? string.Join("\n    ", subject[3..subject.IndexOf('}')].Split(", ").Select(static x => $"origin t.{x} == a")) : $"origin a outlives {held}";
        Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>\n    associate W\nstruct {subject}\n    associate W is {related}\n    public init() => ()\nfunc run<E, X, Y>(e: ref/E, {parameters}) -> ()\n    E is P<X, Y>\n    return\n" +
            $"func go(s: {given}, m: ref/i32 during {held}, n: uniq/Array<i32> during a) -> i32\n    {origins}\n    var x: ref/i32 during {held} = m\n    run(s@ref, {arguments})\n    let r = x\n" +
            "    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));
    }

    // As above, SPEC 15.6.4, the owner's O-1258 (A) (PLAN G3501, G3135; `g3471/ask/p/clause`, `g3471/ev/p`): a relation that the scope of S proves counts as one that S publishes: its own
    // clause, a Field, a Constraint's evidence, an identity, an Owned, a clause of its base or of an heir; and (`g3471/gives/rv/p/{q1n,s12c}-i`) a relation
    // of a reference that names no Origin, an Owned that a Contract's clause supplies. In each what stands at Y outlives what stands at X, all at one lifetime of the call, so y's
    // Loan reaches x, and what is given at X never reaches a slot at Y.
    [Theory]
    [InlineData("struct S {a, b}\n    origin a outlives b\n    Self is P<ref/i32 during b, ref/i32 during a>", "S{t}", "origin t.a == a\n    origin t.b == a")]
    [InlineData("struct S<K> {b}\n    Self is P<ref/i32 during b, K>\n    public let v: ref/K during b", "S<ref/i32 during a>{t}", "origin t.b == a")]
    [InlineData("struct S<Z, A, B>\n    Z is Mix<A, B>\n    Self is P<B, A>", "S<M{t}, ref/i32 during a, ref/i32 during a>", "origin t.a == a\n    origin t.b == a")]
    [InlineData("struct S<Z, A, B>\n    Z is Mix<A, B>\n    Self is P<B, A>", "S<M{t}, F, G>", "F is ref/i32 during a\n    G is ref/i32 during a\n    origin t.a == a\n    origin t.b == a")]
    [InlineData("struct S<Z, A, B, C>\n    Self is P<B, A> when C is B, Z is Mix<A, C>", "S<M{t}, ref/i32 during a, ref/i32 during a, ref/i32 during a>", "origin t.a == a\n    origin t.b == a")]
    [InlineData("struct S<A, B>\n    Self is P<A, B> when B is Owned", "S<ref/i32 during a, ref/i32 during a>", "origin a outlives static")]
    [InlineData("struct S<A, B>\n    B is Owned\n    Self is P<A, B>", "S<ref/i32 during a, ref/i32 during a>", "origin a outlives static")]
    [InlineData("open struct R {a, b}\n    origin a outlives b\n    Self is P<ref/i32 during b, ref/i32 during a>\n    associate W is i32\n    protected init() => ()\nstruct S {c, d}: R{h}\n    origin h.a == c\n    origin h.b == d", "S{t}", "origin t.c == a\n    origin t.d == a")]
    [InlineData("open struct R {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>\n    associate W is i32\n    protected init() => ()\nstruct S {c, d}: R{h}\n    origin h.a == c\n    origin h.b == d\n    origin c outlives d", "S{t}", "origin t.c == a\n    origin t.d == a")]
    [InlineData("contract KJ\n    associate I\n    associate J\nstruct Mj {a, b}\n    origin a outlives b\n    Self is KJ\n    associate I is ref/i32 during a\n    associate J is ref/i32 during b\n    public init() => ()\nstruct S<Z>\n    Z is KJ\n    Self is P<Z.J, Z.I>", "S<Mj{k}>", "origin k.a == a\n    origin k.b == a")]
    [InlineData("contract Own<B>\n    B is Owned\nstruct Ow<B>\n    B is Owned\n    Self is Own<B>\n    public init() => ()\nstruct S<Z, A, B>\n    Z is Own<B>\n    Self is P<A, B>", "S<Ow<ref/i32 during a>, ref/i32 during a, ref/i32 during a>", "origin a outlives static")]
    public void WhatTheScopeOfAConformanceProvesRelatesTheArgumentsOfItsReference(string subject, string given, string origins)
    {
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref"));
        Assert.Equal(string.Empty, Scoped(subject, given, origins, "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq"));
    }

    // As above, of the ways that may serve the call (SPEC 8.9.2): a relation counts where each of two paths proves it over the scope's clause (`g3471/gives/rv/p/a1-i`), and where each of
    // two references that differ by Origins alone does (`g3471/gives/rv/p/rr1-i`).
    [Theory]
    [InlineData("U is Mix<ref/i32 during a, ref/i32 during b>", true)]
    [InlineData("U is Mix<ref/i32 during b, ref/i32 during b>", false)]
    public void ARelationThatOnePathLacksRelatesNoArguments(string condition, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            "contract A1<X, Y>: P<X, Y>\ncontract B1<X, Y>: P<X, Y>\nstruct S<T, U> {a, c, b}\n    origin c outlives b\n    Self is A1<ref/i32 during b, ref/i32 during a> when T is Mix<ref/i32 during a, ref/i32 during c>\n" +
            $"    Self is B1<ref/i32 during b, ref/i32 during a> when {condition}",
            "S<M{k}, M{l}>{t}",
            "origin t.a == a\n    origin t.b == a\n    origin t.c == a\n    origin k.a == a\n    origin k.b == a\n    origin l.a == a\n    origin l.b == a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    [Theory]
    [InlineData("\n    origin c outlives b", true)]
    [InlineData("", false)]
    public void ARelationThatOneReferenceLacksRelatesNoArguments(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"contract Q<X, Y>\ncontract Q1<X, Y>: Q<X, Y>\ncontract Q2<X, Y>: Q<X, Y>\nstruct S {{a, c, b}}\n    origin a outlives b{clause}\n" +
            "    Self is Q1<ref/i32 during b, ref/i32 during a>\n    Self is Q2<ref/i32 during b, ref/i32 during c>\n    Self is P<i32, i32>",
            "S{t}",
            "origin t.a == a\n    origin t.b == a\n    origin t.c == a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref",
            "Q<X, Y>"));

    // As above, SPEC 8.9.2 (`g3471/gives/rv4/p/jm-hdr-{i,free-v}`): an alternative of S's own `or` relates what its evidence does, and frees the arguments where the Type has the other
    // too, which relates nothing.
    [Theory]
    [InlineData("M", true)]
    [InlineData("Mz", false)]
    public void AnAlternativeThatRelatesNothingFreesTheArguments(string type, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            "contract Zz9\nstruct Mz {a, b}\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    associate V is Option<ref/(ref/i32 during a) during b>\n    Self is Zz9\n    public init() => ()\n" +
            "struct S<D> {a, b}\n    D is Mix<ref/i32 during a, ref/i32 during b> or Zz9\n    Self is P<ref/i32 during b, ref/i32 during a>",
            $"S<{type}{{u}}>{{t}}",
            "origin t.a == a\n    origin t.b == a\n    origin u.a == a\n    origin u.b == a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, SPEC 8.3.2 (`g3471/gives/rv/p/s9-i`): what Z is SameT<A, B> supplies.
    [Theory]
    [InlineData("\n    A is B", true)]
    [InlineData("", false)]
    public void AnIdentityThatAContractSuppliesRelatesTheArguments(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"contract SameT<A, B>{clause}\nstruct Eq<A>\n    Self is SameT<A, A>\n    public init() => ()\nstruct S<Z, A, B>\n    Z is SameT<A, B>\n    Self is P<A, B>",
            "S<Eq<ref/i32 during a>, ref/i32 during a, ref/i32 during a>",
            "origin a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, with many places beside those of the relation (PlacesApart; `g3471/gives/rv/p/e65{w-i,n-v}`): each stands by itself, and past FlowBound the call is Unsupported.
    [Theory]
    [InlineData("Z is Mix<A, B>", 70, "ComparisonLoanConflict_Kd n@follow = [1, 2]")]
    [InlineData("Z is Mix<A, A>", 70, "")]
    [InlineData("Z is Mix<A, B>", 1100, "Unsupported_Kd run(e, x@uniq, n@follow[0]@ref)")]
    public void ManyPlacesLoseNoRelationOfTheScope(string clause, int places, string records)
        => Assert.Equal(records, Scoped(
            $"struct S<Big, Z, A, B>\n    {clause}\n    Self is P<B, A>",
            $"S<({string.Join(", ", Enumerable.Repeat("ref/i32 during a", places))}), M{{t}}, ref/i32 during a, ref/i32 during a>",
            "origin t.a == a\n    origin t.b == a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, two parameters that are one Function Type at the call (`g3471/gives/rv/p/fn1-i`): each has places of its own.
    [Theory]
    [InlineData("Z is Mix<A, B>", true)]
    [InlineData("Z is Mix<A, A>", false)]
    public void TheFixedOriginsOfAFunctionTypeAreToldApart(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"struct F {{a, b}}\n    Self is Mix<() -> ref/i32 during a, () -> ref/i32 during b>\n    associate V is Option<ref/(ref/i32 during a) during b>\n    public init() => ()\nstruct S<Z, A, B>\n    {clause}\n    Self is P<B, A>",
            "S<F{t}, () -> ref/i32 during a, () -> ref/i32 during a>",
            "origin t.a == a\n    origin t.b == a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref",
            "P<() -> X, () -> Y>"));

    // As above: what stands at one Origin or one Type parameter of the conformance is related by no such relation, whatever the scope proves of it (`g3471/gives/p/own-one-*`,
    // `g3471/ev/p/one-v`, `g3471/rv/r1/{inh1,whn1}-*`). The subject carries no Loan from the one to the other either: at a place that the scope makes one with this one, as an identity, a clause
    // and an Owned do, it is given none (Q-1672; `g3471/gives/rv3/p/{sh1,nat6}-v`, `g3471/gives/p/{eq-one,c-own2}-p`).
    [Theory]
    [InlineData("contract Source\n    associate Item\nstruct Walk {k}\n    Self is Source\n    associate Item is ref/i32 during k\n    public init() => ()\nstruct S<I, T>\n    I is Source\n    I.Item is T\n    Self is P<T, T>", "S<Walk during a, ref/i32 during a>", "origin a outlives a")] // refused before
    [InlineData("struct S {o, q}\n    origin o == q\n    Self is P<ref/i32 during o, ref/i32 during o>", "S{t}", "origin t.o == a\n    origin t.q == a")] // refused before
    [InlineData("struct S<T> {o}\n    Self is P<T, T> when T is ref/i32 during o", "S<ref/i32 during a>{t}", "origin t.o == a")] // refused before
    [InlineData("struct S<T, U>\n    Self is P<T, T> when T is Owned, U is Owned", "S<ref/i32 during a, ref/i32 during a>", "origin a outlives static")] // refused before
    [InlineData("struct S {a}\n    Self is P<ref/i32 during a, ref/i32 during a>", "S{t}", "origin t.a == a")]
    [InlineData("struct S<B>\n    Self is P<B, B> when B is Owned", "S<ref/i32 during a>", "origin a outlives static")]
    [InlineData("struct S<B>\n    B is Owned\n    Self is P<B, B>", "S<ref/i32 during a>", "origin a outlives static")]
    [InlineData("struct S<Z> {o}\n    Self is P<ref/i32 during o, ref/i32 during o> when Z is Mix<ref/i32 during o, ref/i32 during o>", "S<M{t}>{u}", "origin t.a == a\n    origin t.b == a\n    origin u.o == a")]
    [InlineData("open struct R {a, b}\n    origin a outlives b\n    Self is P<ref/i32 during b, ref/i32 during a>\n    associate W is i32\n    protected init() => ()\nstruct S {o}: R{h}\n    origin h.a == o\n    origin h.b == o", "S{t}", "origin t.o == a")]
    public void WhatStandsAtOneOriginOfAConformanceIsNotRelated(string subject, string given, string origins)
    {
        Assert.Equal(string.Empty, Scoped(subject, given, origins, "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref"));
        Assert.Equal(string.Empty, Scoped(subject, given, origins, "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq"));
    }

    // As above: two Origins or Type parameters are two names also where the scope makes them one, and so is a projection beside the parameter that it is (`g3471/gives/pair/p/nb5{u-i,w-v}`,
    // `g3471/gives/rv3/p/nb5-v`): what stands at the one reaches the other either way, also through a third argument (`tri-uniq-i`). Without `relation` nothing relates them.
    [Theory]
    [InlineData("struct S<T, U>\n    U is T\n    Self is P<T, U>", "\n    U is T", "S<ref/i32 during a, ref/i32 during a>", "origin a outlives a", "P<X, Y>")]
    [InlineData("struct S {o, q}\n    origin o == q\n    Self is P<ref/i32 during o, ref/i32 during q>", "\n    origin o == q", "S{t}", "origin t.o == a\n    origin t.q == a", "P<X, Y>")]
    [InlineData("contract Source\n    associate Item\nstruct Walk {k}\n    Self is Source\n    associate Item is ref/i32 during k\n    public init() => ()\nstruct S<I, T>\n    I is Source\n    I.Item is T\n    Self is P<T, I.Item>", "\n    I.Item is T", "S<Walk during a, ref/i32 during a>", "origin a outlives a", "P<X, Y>")]
    [InlineData("contract Source\n    associate Item\nstruct Walk {k}\n    Self is Source\n    associate Item is ref/i32 during k\n    public init() => ()\nstruct S<I, T>\n    I is Source\n    Self is P<T, I.Item> when I.Item is T", " when I.Item is T", "S<Walk during a, ref/i32 during a>", "origin a outlives a", "P<X, Y>")]
    [InlineData("struct S {o}\n    origin o outlives static\n    Self is P<ref/i32 during static, ref/i32 during o>", "\n    origin o outlives static", "S{t}", "origin a outlives static\n    origin t.o == a", "P<X, Y>")]
    [InlineData("contract Q<X, Z, Y>\nstruct S<T, U>\n    U is T\n    Self is Q<T, U, T>\n    Self is P<i32, i32>", "\n    U is T", "S<ref/i32 during a, ref/i32 during a>", "origin a outlives a", "Q<X, X, Y>")]
    public void TwoNamesThatTheScopeMakesOneAreRelated(string subject, string relation, string given, string origins, string asked)
    {
        foreach (var (parameters, arguments) in new[] { ("x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref"), ("x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq") })
        {
            Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, parameters, arguments, asked));
            Assert.Equal(string.Empty, Scoped(subject.Replace(relation, string.Empty, StringComparison.Ordinal), given, origins, parameters, arguments, asked));
        }
    }

    // As above, an argument that has a name at two of its places has it at each (`g3471/gives/rv4/p/{da1,da1c,da2,da2c,db1}-*`): the first of the two and the second are read alike.
    [Theory]
    [InlineData("a outlives b", "ref/i32 during b, (ref/i32 during a, ref/i32 during a)", "X, (Y, Z)", "n@follow[0]@ref, m")]
    [InlineData("a outlives b", "ref/i32 during b, (ref/i32 during a, ref/i32 during a)", "X, (Y, Z)", "m, n@follow[0]@ref")]
    [InlineData("a outlives b", "(ref/i32 during b, ref/i32 during b), ref/i32 during a", "(X, V), Y", "n@follow[0]@ref, m")]
    [InlineData("a outlives b", "(ref/i32 during b, ref/i32 during b), ref/i32 during a", "(V, X), Y", "n@follow[0]@ref, m")]
    [InlineData("a == b", "(ref/i32 during a, ref/i32 during a), (ref/i32 during a, ref/i32 during b)", "(V, X), (Y, Z)", "m, n@follow[0]@ref")]
    public void AnArgumentHasANameAtEachOfItsPlaces(string relation, string stated, string asked, string arguments)
    {
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Records(Text($"\n    origin {relation}")));
        Assert.Equal(string.Empty, Records(Text(string.Empty)));

        string Text(string clause)
            => $"contract P<X, Y>\nstruct S {{a, b}}{clause}\n    Self is P<{stated}>\n    public init() => ()\nfunc run<E, V, X, Y, Z>(e: ref/E, v: uniq/V, x: uniq/X, y: Y, z: Z) -> ()\n    E is P<{asked}>\n" +
                "    return\nfunc go(e: ref/S{t}, m: ref/i32 during a, n: uniq/Array<i32> during a) -> i32\n    origin t.a == a\n    origin t.b == a\n    var v: ref/i32 during a = m\n" +
                $"    var x: ref/i32 during a = m\n    run(e, v@uniq, x@uniq, {arguments})\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n";
    }

    // As above, two Origins inside one Type parameter are two names (`g3471/gives/pair/p/wide-{own,none}-v`): what y has at the first of T reaches x at the second where T is Owned.
    [Theory]
    [InlineData(" when T is Owned", true)]
    [InlineData("", false)]
    public void TwoOriginsInsideOneTypeParameterAreTwoNames(string condition, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>\nstruct S<T>\n    Self is P<T, T>{condition}\n    public init() => ()\nfunc run<E, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    E is P<X, Y>\n    return\n" +
            "func go(e: ref/S<(ref/i32 during a, ref/i32 during b)>, m: ref/i32 during a, z: ref/i32 during b, n: uniq/Array<i32> during a) -> i32\n    origin a outlives static\n    origin b outlives static\n" +
            "    var x: (ref/i32 during a, ref/i32 during b) = (m, z)\n    run(e, x@uniq, (n@follow[0]@ref, z))\n    let r = x.1\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, the subject's associated Type at the place of an argument, in an adapter over a source of T (`g3471/gives/pair/p/as-{cmp-v,put-i}`): only a requirement that gives the one to
    // the other relates them.
    [Theory]
    [InlineData("a: ref/X, b: ref/Self.U", "a: ref/T, b: ref/T", "()", "x@follow@ref, y@ref", false)] // refused before
    [InlineData("a: uniq/X, b: Self.U", "a: uniq/T, b: T", "a@follow = b@move", "x@move, y@move", true)]
    public void AnAssociatedTypeAtThePlaceOfAnArgumentIsRelatedByRequirements(string required, string parameters, string body, string arguments, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract Source\n    associate Item\ncontract Sink<X>\n    associate U\n    func take(self: ref/Self, {required}) -> ()\nstruct Walk {{k}}\n    Self is Source\n    associate Item is ref/i32 during k\n" +
            $"    public init() => ()\nstruct Map<I, T>\n    I is Source\n    I.Item is T\n    Self is Sink<T>\n    associate U is T\n    public func take(self: ref/Self, {parameters}) -> () => {body}\n    public init() => ()\n" +
            $"func run<E, X>(e: ref/E, x: uniq/X, y: E.U) -> ()\n    E is Sink<X>\n    e.take({arguments})\n" +
            "func go(e: ref/Map<Walk during a, ref/i32 during a>, m: ref/i32 during a, n: uniq/Array<i32> during a) -> i32\n    var x: ref/i32 during a = m\n    run(e, x@uniq, n@follow[0]@ref)\n" +
            "    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, SPEC 15.6.4 (2) (`k-owner/w694/put/{put-one-i,put-none-v}`): the conformance has one Origin at both arguments, and the Constraint asks `static` at the second. Only a requirement that
    // takes a value at the one and a borrow at the other hands the value on; without it nothing relates the two.
    [Theory]
    [InlineData("\n    func put(y: X, w: uniq/Y)", "    public func put(y: ref/i32 during o, w: uniq/(ref/i32 during o)) => ()\n", true)]
    [InlineData("", "", false)]
    public void OneOriginAtTwoArgumentsIsRelatedByARequirementThatHandsItOn(string required, string body, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>{required}\nstruct S {{o}}\n    Self is P<ref/i32 during o, ref/i32 during o>\n{body}    public init() => ()\n" +
            "func run<E, Y, Z>(e: ref/E, y: Y, z: uniq/Z) -> ()\n    E is P<Y, ref/i32 during static>\n    return\n" +
            "func go(e: ref/(S{t}), m: ref/i32 during a, n: uniq/Array<i32> during a) -> i32\n    origin a outlives static\n    origin t.o == a\n    var x: ref/i32 during a = m\n" +
            "    run(e, n@follow[0]@ref, x@uniq)\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, SPEC 8.2.3 (PLAN G3507; `g3471/rv/p/{aprojg,sprojg}-*`): the reference that the call asks by and the one that the conformance states are read by the premises of the
    // caller, which alone resolve F.I. Where W is i32 nothing relates the two.
    [Theory]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "x: uniq/F.I, y: Y", "P<F.I, Y>", "S{t}", "F.I is ref/i32 during b\n    origin t.a == a\n    origin t.b == b")]
    [InlineData("S {a, b}\n    Self is P<ref/i32 during b, ref/i32 during a>", "Option<ref/(ref/i32 during a) during b>", "x: uniq/X, y: F.I", "P<X, F.I>", "S{t}", "F.I is ref/i32 during a\n    origin t.a == a\n    origin t.b == b")]
    [InlineData("S<T> {o}\n    T is K\n    Self is P<ref/i32 during o, T.I>", "Option<ref/T.I during o>", "x: uniq/X, y: Y", "P<X, Y>", "S<F>{t}", "F.I is ref/i32 during a\n    origin t.o == b")]
    public void AConformancesReferenceIsReadByTheCallersPremises(string subject, string related, string parameters, string asked, string given, string premises)
    {
        string At(string bound) => Records(
            $"contract K\n    associate I\ncontract P<X, Y>\n    associate W\nstruct {subject}\n    associate W is {bound}\n    public init() => ()\n" +
            $"func run<E, F, X, Y>(e: ref/E, f: ref/F, {parameters}, z: ref/(X, Y)) -> ()\n    F is K\n    E is {asked}\n    return\n" +
            $"func go<F>(s: ref/{given}, f: ref/F, z: ref/(ref/i32 during b, ref/i32 during a), m: ref/i32 during b, n: uniq/Array<i32> during a) -> i32\n    F is K\n    {premises}\n    origin a outlives b\n" +
            "    var x: ref/i32 during b = m\n    run(s, f, x@uniq, n@follow[0]@ref, z)\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", At(related));
        Assert.Equal(string.Empty, At("i32"));
    }

    // As above, SPEC 15.3.5, 15.6 (`g3471/ex/short-arg-*`): the condition reaches a slot in an argument. One that no Field shows is invariant, so p's stays its parameter's fixed Origin wherever p is moved, and
    // the Loan put there is live to the end; a Field shows M covariant, and what the body builds has a slot of its own.
    [Theory]
    [InlineData("public init() => ()", "p@move", true)]
    [InlineData("public var v: ref/i32 during o\n    public init(v: ref/i32 during o) => self.v = v", "p@move", false)]
    [InlineData("public init() => ()", "M.init()", false)]
    public void AConditionReachesASlotOfAnArgument(string member, string value, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<Y, Z>\n    associate W\nstruct M {{o}}\n    {member}\nstruct S {{a, b}}\n    Self is P<ref/i32 during a, M during b>\n    associate W is Option<ref/(ref/i32 during a) during b>\n" +
            "func run<E, Y, Z>(e: ref/E, z: uniq/Z, y: Y) -> ()\n    E is P<Y, Z>\n    return\nfunc go(s: ref/S{t}, p: M during b, n: uniq/Array<i32> during a) -> ()\n    origin t.a == a\n    origin t.b == b\n" +
            $"    origin a outlives b\n    var q: M during b = {value}\n    run(s, q@uniq, n@follow[0]@ref)\n    n@follow = [1, 2]\npublic func main() => ()\n"));

    // As above at the subject's own slot (`g3471/ex/short-moved-*`). Without W no condition relates the two, though S names a in its reference.
    [Theory]
    [InlineData("    associate W\n", "public init() => ()", true)] // refused before
    [InlineData("    associate W\n", "public var v: ref/i32 during a\n    public var w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w", false)]
    [InlineData("", "public init() => ()", false)]
    public void AConditionReachesASlotOfItsSubject(string associated, string member, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<Y>\n{associated}struct S {{a, b}}\n    Self is P<ref/i32 during a>\n{(associated.Length == 0 ? string.Empty : "    associate W is Option<ref/(ref/i32 during a) during b>\n")}    {member}\n" +
            "func run<E, Y>(e: uniq/E, y: Y) -> ()\n    E is P<Y>\n    return\nfunc go(s: S{t}, n: uniq/Array<i32> during a) -> ()\n    origin t.a == a\n    origin a outlives t.b\n" +
            "    var q: S{u} = s@move\n        origin u.a == a\n        origin u.b == t.b\n    run(q@uniq, n@follow[0]@ref)\n    n@follow = [1, 2]\npublic func main() => ()\n"));

    // As above, SPEC 8.9.2 (`g3471/p/pt-{mix,free}-*`): of the paths that the use has, whatever their order, what each needs is related at X, a Type with both places: x.w may hold what x.v does.
    [Theory]
    [InlineData("Self is A<T> when T is Mix", "Self is B<T> when K is Copy, T is Mix", true)]
    [InlineData("Self is B<T> when K is Copy, T is Mix", "Self is A<T> when T is Mix", true)]
    [InlineData("Self is A<T> when T is Mix", "Self is B<T> when K is Copy", false)]
    [InlineData("Self is B<T> when K is Copy", "Self is A<T> when T is Mix", false)]
    public void AConstraintOfACalleeRelatesTheArgumentsByWhatEachPathNeeds(string one, string other, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            "contract Mix\n    associate W\nstruct S {a, b}\n    Self is Copy\n    Self is Mix\n    associate Mix.W is Option<ref/(ref/i32 during a) during b>\n    public var v: ref/i32 during a\n    public var w: ref/i32 during b\n" +
            "    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\ncontract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\n" +
            $"struct D<T, K>\n    {one}\n    {other}\n    public var t: Option<T>\n    public var k: Option<K>\n    public init(t: Option<T>, k: Option<K>)\n        self.t = t@move\n        self.k = k@move\n" +
            "func need<E, X>(d: ref/E, x: uniq/X) -> ()\n    E is P<X>\n    return\nfunc go(d: ref/D<S{t}, i32>, m: ref/i32 during b, n: uniq/Array<i32> during a) -> i32\n    origin a outlives b\n    origin t.a == a\n    origin t.b == b\n" +
            "    var x: S{u} = S.init(n@follow[0]@ref, m)\n        origin u.a == a\n        origin u.b == b\n    need(d, x@uniq)\n    let q = x.w\n    n@follow = [1, 2]\n    return q@follow\npublic func main() => ()\n"));

    // SPEC 15.6.1, 15.6.4, 8.9.2 (PLAN G2242; `g2677/review3/p/ty-i`): the record of put at Wr<S{..}, ..> reads what the formation of its Self needs: the
    // evidence for Wr's own Constraint, `a outlives b`, which lets mix store x in *o, so r keeps c's Loan, however many paths S has to Mix.
    [Theory]
    [InlineData("    Self is Mix<ref/i32 during a, ref/i32 during b>\n")]
    [InlineData("    Self is Ma<ref/i32 during a, ref/i32 during b>\n    Self is Mb<ref/i32 during a, ref/i32 during b>\n")]
    [InlineData("    Self is Mix<ref/i32 during a, ref/i32 during b>\n    Self is Ma<ref/i32 during a, ref/i32 during b>\n")]
    public void ARecordReadsTheFormationOfItsSelf(string conformances)
    {
        const string Head = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
            "    func mix(self: ref/Self, o: uniq/B, x: A, w: Option<Self.W>)\ncontract Ma<A, B>: Mix<A, B>\ncontract Mb<A, B>: Mix<A, B>\nstruct Wr<X, A, B>\n    X is Mix<A, B>\n    Self is Tg<A, B>\n" +
            "    public func put(self: ref/Self, o: uniq/B, x: A) => self.v.mix(o@move, x@move, .None)\n    public let v: X\n    public init(v: X) => self.v = v@move\nstruct S {a, b}\n";
        const string Tail = "    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n" +
            "        self.v = v\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "    public func mix(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a, w: Option<Option<ref/(ref/i32 during a) during b>>) => o@follow = x\n" +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
            "func g(s: ref/Wr<S{t}, ref/i32 during p, ref/i32 during q>, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n" +
            "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow[0]@ref)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records($"{Head}{conformances}{Tail}    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{Head}{conformances}{Tail}    return r@follow\npublic func main() => ()\n"));
    }

    // The same where Wr's Constraint has the evidence of an S with several paths (SPEC 8.9.2, 8.8.2; `joint-1222/review/p/rv-na{2,2f,3,3f,4}`,
    // each `-i` 91 for 7): a path of S, or of Two around it, whose condition is Refuted at the Type is no available one, in any order, so it
    // takes nothing of what the others need.
    [Theory]
    [InlineData("M1", false)]
    [InlineData("M1 M3", false)]
    [InlineData("M3 M1", false)]
    [InlineData("M1 M2 M3", false)]
    [InlineData("M3 M1 M2", false)]
    [InlineData("M1 M3", true)]
    [InlineData("M3 M1", true)]
    public void ARecordReadsTheAvailablePathsOfItsSelfsFormation(string paths, bool nested)
    {
        var clauses = paths.Split(' ');
        var s = "S<Kk{t}, ref/i32 during p, ref/i32 during q>";
        var self = nested ? $"Two<{s}, ref/i32 during p, ref/i32 during q>" : s;
        var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Base<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
            "    func mix(self: ref/Self, o: uniq/B, x: A, w: Option<Self.W>)\ncontract M1<A, B>: Base<A, B>\ncontract M2<A, B>: Base<A, B>\ncontract M3<A, B>: Base<A, B>\n" +
            "contract Fw<A, B>\n    func go(self: ref/Self, o: uniq/B, x: A)\ncontract FM1<A, B>: Fw<A, B>\ncontract FM2<A, B>: Fw<A, B>\ncontract FM3<A, B>: Fw<A, B>\n" +
            "contract Gw<A, B>\n    func run(self: ref/Self, o: uniq/B, x: A)\ncontract GM1<A, B>: Gw<A, B>\ncontract GM3<A, B>: Gw<A, B>\n" +
            "struct Kk {c, d}\n    Self is M1<ref/i32 during c, ref/i32 during d>\n    Self is M2<ref/i32 during c, ref/i32 during d>\n    public let v: ref/i32 during c\n    public let w: ref/i32 during d\n" +
            "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during c) during d> => .None\n" +
            "    public func mix(self: ref/Self, o: uniq/(ref/i32 during d), x: ref/i32 during c, w: Option<Option<ref/(ref/i32 during c) during d>>) => o@follow = x\n" +
            "struct S<E, A, B>\n" + string.Concat(clauses.Select(static x => $"    Self is F{x}<A, B> when E is {x}<A, B>\n")) + "    public let e: E\n" +
            "    public func go(self: ref/Self, o: uniq/B, x: A)\n        E is Base<A, B>\n        self.e.mix(o@move, x@move, .None)\n" +
            "struct Two<E, A, B>\n" + string.Concat(clauses.Where(static x => x != "M2").Select(static x => $"    Self is G{x}<A, B> when E is F{x}<A, B>\n")) + "    public let e: E\n" +
            "    public func run(self: ref/Self, o: uniq/B, x: A)\n        E is Fw<A, B>\n        self.e.go(o@move, x@move)\n" +
            $"struct Wr<X, A, B>\n    X is {(nested ? "Gw" : "Fw")}<A, B>\n    Self is Tg<A, B>\n    public let v: X\n" +
            $"    public func put(self: ref/Self, o: uniq/B, x: A) => self.v.{(nested ? "run" : "go")}(o@move, x@move)\n" +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
            $"func g(s: ref/Wr<{self}, ref/i32 during p, ref/i32 during q>, m: ref/i32 during q, c: uniq/Array<i32> during p) -> i32\n    origin t.c == p\n    origin t.d == q\n    origin p outlives q\n" +
            "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow[0]@ref)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    return r@follow\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.4 (PLAN G2677): what the handed put of `Wr<.., D>` may keep by the paths, separated by `|`, that make it
    // a Tg, whatever their order. X is Mix<A, B> owes `a outlives b`, X is Mark nothing. A condition proven by judgment (D is Copy) or built
    // in leaves the others' evidence owed (owed: r may hold c's Loan; the first six rows were accepted before); a Refuted one, an Array's
    // Copy, leaves no path; one that only a use proves (D is Owned where g states that w is static, a Callable by g's p outlives q) adds
    // nothing beside a path that owes nothing. Such a path frees the call of what no record read before, also where evidence itself has it
    // (In2); In6 owes what its Type's own Constraint does (PLAN G2923), so it frees none of the path beside it. X is Mx2<A, B> owes the
    // converse, `b outlives a`, so beside it no path that is left gives put what each proves (PLAN G2923). Several conformances
    // of D that differ by Origins alone (Nq, Ng) are as several paths, in any order, each owing the identity of its reference with the asked
    // one (8.2.3); G2 at the asked one frees the call. A supply that grows at each level (Gr<Bo<..>> by Dq) is read as far as the free path
    // beside it (8.3.3). Beside `X is Mix<A, B>, D is Copy` the path by `D is Owned` counts also where the record's key, which knows no premise of
    // g, leaves it open: one put serves both paths and is checked under each. KA and KB give one conformance to Kz<i32> (Two), so its paths are
    // read together too. The Copy of a Tuple, of an array and of an Option of one rests on that of its parts (SPEC 3.5.2, PLAN G3105). A clause relates
    // A and B only where it writes both: what D's own evidence owes stands at D's arguments, which the call alone makes A and B (PLAN G3471, the owner's O-1082 (A)).
    [Theory]
    [InlineData("D is Copy, X is Mix<A, B>", "(Cy<S{u}, ref/i32 during p, ref/i32 during q>, i32)", true)]
    [InlineData("D is Np, X is Mix<A, B>", "In1<S{u}, ref/i32 during p, ref/i32 during q>", true)]
    [InlineData("D is Ng<A>, X is Mix<A, B>", "In5<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during q>", true)]
    [InlineData("D is Copy", "(Cy<S{u}, ref/i32 during p, ref/i32 during q>, i32)", false)]
    [InlineData("D is Copy", "[2 of Cy<S{u}, ref/i32 during p, ref/i32 during q>]", false)]
    [InlineData("D is Copy", "Option<(i32, Cy<S{u}, ref/i32 during p, ref/i32 during q>)>", false)]
    [InlineData("D is Copy|X is Mark", "(Cy<S{u}, ref/i32 during p, ref/i32 during q>, i32)", false)]
    [InlineData("X is Mix<A, B>, D is Copy|D is Owned", "ref/i32 during w", false)] // refused before
    [InlineData("X is Mix<A, B>, D is Copy|D is Owned, X is Mix<A, B>", "ref/i32 during w", true)]
    [InlineData("D is Kz<i32>", "Two<ref/i32 during w, S{u}, ref/i32 during p, ref/i32 during q, i32, i32>", false)] // refused before
    [InlineData("D is Kz<i32>", "Tw2<ref/i32 during w, S{u}, ref/i32 during p, ref/i32 during q, i32, i32>", false)]
    [InlineData("D is Copy, X is Mix<A, B>", "i32", true)]
    [InlineData("X is Mix<A, B>, D is Owned", "i32", true)]
    [InlineData("D is PrimitiveInteger, X is Mix<A, B>", "i32", true)]
    [InlineData("D is Equatable, D is Sealed, X is Mix<A, B>", "(i32, i32)", true)]
    [InlineData("D is Copy, X is Mix<A, B>|D is Owned, X is Mix<A, B>", "i32", true)]
    [InlineData("D is Copy, X is Mix<A, B>|D is Owned, X is Mix<A, B>", "Array<i32>", true)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mix<A, B>", "ref/i32 during q", true)]
    [InlineData("D is Copy, X is Mix<A, B>|X is Mark", "i32", false)]
    [InlineData("D is Copy, X is Mix<A, B>|X is Mark", "Array<i32>", false)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mark", "ref/i32 during q", false)]
    [InlineData("X is Mix<A, B>|X is Dep<Wr<X, A, B, D>, A, B>", "i32", true)]
    [InlineData("D is Np", "In1<S{u}, ref/i32 during p, ref/i32 during q>", false)]
    [InlineData("D is Sealed, D is Np", "In1<S{u}, ref/i32 during p, ref/i32 during q>", false)]
    [InlineData("D is Sealed, D is Np", "In2<S{u}, ref/i32 during p, ref/i32 during q>", false)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mx2<A, B>", "ref/i32 during static", false)] // refused before
    [InlineData("D is Owned, X is Mix<A, B>|X is Mx2<A, B>", "i32", false)] // refused before
    [InlineData("D is Owned, X is Mix<A, B>|X is Mark", "ref/i32 during w", false)]
    [InlineData("D is Callable<(uniq/B, A) -> ()>, X is Mix<A, B>|X is Mx2<A, B>", "(uniq/(ref/i32 during q), ref/i32 during q) -> ()", true)]
    [InlineData("D is Nq<X, A, B>", "In3<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during p, ref/i32 during q>", true)]
    [InlineData("D is Nq<X, A, B>", "In3<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during q, ref/i32 during q>", true)]
    [InlineData("D is Nq<X, A, B>, X is Mark", "In3<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during q, ref/i32 during q>", true)]
    [InlineData("D is Ng<A>", "In4<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during q>", false)]
    [InlineData("D is Ng<A>", "In5<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during q>", false)]
    [InlineData("D is Ng<A>", "In5<S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during p>", false)]
    [InlineData("D is Tg<A, B>, X is Mix<A, B>|D is Tg<A, B>", "In6<S{u}, ref/i32 during p, ref/i32 during q>", true)]
    [InlineData("D is Owned, D is Dq<Gr<Bo<D>>>", "Bo<i32>", false)]
    [InlineData("D is Owned, D is Dq<Gr<Bo<D>>>, X is Mix<A, B>", "Bo<i32>", true)]
    public void AHandedRequirementOwesWhatNoPathOfItsConformanceIsFreeOf(string paths, string d, bool owed)
    {
        string[] whens = paths.Split('|');
        int[][] orders = whens.Length == 1 ? [[0]] : whens.Length == 2 ? [[0, 1], [1, 0]] : [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        var rests = paths.Contains("Dep<", StringComparison.Ordinal);
        foreach (var order in orders)
        {
            var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract C0<A, B>: Tg<A, B>\ncontract C1<A, B>: Tg<A, B>\ncontract C2<A, B>: Tg<A, B>\n" +
                "contract Mark\ncontract Mk<A>\ncontract Np\ncontract N1: Np\ncontract N2: Np\ncontract Dep<E, A, B>\n    E is Tg<A, B>\n" +
                "contract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Mx2<A, B>\n    associate W2\n    func mk2(self: ref/Self) -> Self.W2\n" +
                "contract Nq<X, A, B>\n    X is Mix<A, B>\ncontract Q1<X, A, B>: Nq<X, A, B>\ncontract Q2<X, A, B>: Nq<X, A, B>\ncontract Ng<A>\ncontract G1<A>: Ng<A>\ncontract G2<A>: Ng<A>\n" +
                "contract Dq<E>\n    E is Np\nstruct Bo<T>\n    Self is Mark\n    Self is Dq<Gr<Bo<Bo<T>>>>\n    public let n: i32\nstruct Gr<X>\n    Self is N1 when X is Dq<Gr<Bo<X>>>\n    Self is N2 when X is Mark\n    public let n: i32\n" +
                "struct In3<T, A, B, C, E>\n    Self is Q1<T, A, B> when T is Mix<A, B>\n    Self is Q2<T, C, E> when T is Mix<C, E>\n    public let t: T\n" +
                "struct In4<T, A, B, C>\n    Self is G1<A> when T is Mix<A, B>\n    Self is G2<C> when T is Mark\n    public let t: T\nstruct In5<T, A, B, C>\n    Self is G2<C> when T is Mark\n    Self is G1<A> when T is Mix<A, B>\n    public let t: T\n" +
                "struct In1<T, A, B>\n    Self is N1 when T is Mix<A, B>\n    public let t: T\nstruct In2<T, A, B>\n    Self is N1 when T is Mix<A, B>\n    Self is N2 when T is Mark\n    public let t: T\n" +
                "struct In6<T, A, B>\n    T is Mix<A, B>\n    Self is Tg<A, B>\n    public let t: T\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "struct Cy<T, A, B>\n    Self is Copy when T is Mix<A, B>\n    public let n: i32\n" +
                "contract Kz<Z>\ncontract KA<Z>: Kz<Z>\ncontract KB<Z>: Kz<Z>\n" + string.Concat(new[] { ("Two", string.Empty), ("Tw2", ", Y is Mix<A, B>") }.Select(static x =>
                    $"struct {x.Item1}<L, Y, A, B, U, R>\n    Self is KA<U> when L is Owned{x.Item2}\n    Self is KB<R> when Y is Mix<A, B>\n    public let d: Option<L>\n    public let y: Option<Y>\n")) +
                "struct Wr<X, A, B, D>\n" + string.Concat(order.Select(i => $"    Self is C{i}<A, B> when {whens[i]}\n")) +
                "    public let v: X\n    public let d: D\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "struct S {a, b}\n    Self is Mark\n    Self is Mk<ref/i32 during a>\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    Self is Mx2<ref/i32 during a, ref/i32 during b>\n" +
                (rests ? "    Self is Dep<Wr<S{v}, ref/i32 during a, ref/i32 during b, i32>, ref/i32 during a, ref/i32 during b>\n    origin v.a == a\n    origin v.b == b\n" : string.Empty) +
                "    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func mk2(self: ref/Self) -> Option<ref/(ref/i32 during b) during a> => .None\n" +
                "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
                $"func g(s: ref/Wr<S{{t}}, ref/i32 during p, ref/i32 during q, {d}>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n" +
                "    origin t.a == p\n    origin t.b == q\n" + (d.Contains("S{", StringComparison.Ordinal) ? "    origin u.a == p\n    origin u.b == q\n" : string.Empty) + (d.Contains('w', StringComparison.Ordinal) ? "    origin w outlives static\n" : string.Empty) +
                "    origin p outlives q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow@ref)\n";
            Assert.Equal((order[0], owed ? "ComparisonLoanConflict_Kd c@follow = 5" : string.Empty), (order[0], Records(source + "    c@follow = 5\n    return r@follow\npublic func main() => ()\n")));
            Assert.Equal((order[0], string.Empty), (order[0], Records(source + "    let n = r@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n")));
        }
    }

    // SPEC 3.5.2, 8.6.1, 15.6.4 (PLAN G3105; `g3105/p/nr-{tup,arr,opt}-i`, 91 for 7 before): so does the record of a requirement whose own clause asks the Copy of a Type that
    // no declaration judges: Cs<S2<@A>{b}> is Copy owes `a outlives b`, by which put writes x to o. The clause may ask it of an associated Type, which the conformance
    // alone gives (PLAN G3192; `g3105/p/nt-{tup,dec}-i`, 91 for 7 before), or by a Contract that refines Copy (8.4.3, 8.8.3; `joint3/attack3/p/cp-anc-i`).
    [Theory]
    [InlineData("(#, i32)", false, "Copy")]
    [InlineData("[2 of #]", false, "Copy")]
    [InlineData("Option<(#, i32)>", false, "Copy")]
    [InlineData("(#, i32)", true, "Copy")]
    [InlineData("#", true, "Copy")]
    [InlineData("Cq<ref/i32 during @a> during @b", false, "Kc")]
    [InlineData("Cq<ref/i32 during @a> during @b", false, "Kd")]
    public void AHandedRequirementOwesWhatTheCopyOfItsArgumentsPartsRestsOn(string argument, bool associated, string asked)
    {
        string At(string a, string b) => argument.Replace("#", "Cs<S2<ref/i32 during @a> during @b>", StringComparison.Ordinal).Replace("@a", a, StringComparison.Ordinal).Replace("@b", b, StringComparison.Ordinal);
        var source = "contract K\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S2<A> {b}\n    Self is K\n    public let x: Option<A>\n    public let y: Option<ref/i32 during b>\n    public func mk(self: ref/Self) -> Option<ref/A during b> => .None\n" +
            "struct Cs<X>\n    Self is Copy when X is K\n    public let n: i32\ncontract Kc: Copy\ncontract Kd: Kc\nstruct Cq<A> {b}\n    Self is Copy\n    Self is Kd\n    public let f: Option<(Cs<S2<A> during b>, i32)>\n" +
            $"contract Tg<A, B, D>\n    associate E\n    func put(self: ref/Self, o: uniq/B, x: A)\n        {(associated ? "Self.E" : "D")} is {asked}\n" +
            $"struct Wd {{a, b}}\n    Self is Tg<ref/i32 during a, ref/i32 during b, {At("a", "b")}>\n    associate Tg<ref/i32 during a, ref/i32 during b, {At("a", "b")}>.E is {At("a", "b")}\n    public let v: Option<ref/i32 during a>\n    public let w: Option<ref/i32 during b>\n" +
            "    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a)\n        origin a outlives b\n        o@follow = x\n" +
            $"func give<V, P, Q, D>(h: ref/V, o: uniq/Q, x: P, d: Option<D>)\n    V is Tg<P, Q, D>\n    D is {asked}\n{(associated ? "    V.E is Copy\n" : string.Empty)}    h.put(o@move, x@move)\n" +
            "func g(s: ref/Wd{t}, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n    var r: ref/i32 during q = m\n" +
            $"    let d: Option<{At("p", "q")}> = .None\n    give(s, r@uniq, c@follow@ref, d@move)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = 5", Records(source + "    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 15.6.4 (PLAN G2987; `g2677/c/review2/p/r2-conv-{own,one,two}-i`, 91 for 7 before): the record of a requirement at a known
    // Self holds what every use of the evidence for it owes, as the contract that is handed it does. S{t} is Mx<.. p, .. r> owes `p outlives r`, and
    // k gives `r outlives c`, so conv, which returns its x, keeps c's Loan in what get returns and in what it writes to o. In the last row
    // (`conv/review/p/tn-i`, 91 for 7) two conformances give the atom, whose references differ by an Origin that get never names.
    [Theory]
    [InlineData("    X is Mx<@A, @B>\n    Self is C0<@A, @B, @A>\n", "")]
    [InlineData("    Self is C0<@A, @B, @A> when X is Mx<@A, @B>\n", "        X is Mx<@A, @B>\n")]
    [InlineData("    Self is C0<@A, @B, @A> when X is Mx<@A, @B>, J is Copy\n    Self is C1<@A, @B, @A> when X is Mx<@A, @B>, J is Copy, J is Owned\n", "        X is Mx<@A, @B>\n")]
    [InlineData("    X is Mx<@A, @B>\n    Self is C0<@A, @B, @A>\n    Self is C1<@A, @B, ref/i32 during q>\n", "")]
    public void AHandedRequirementsOwnRecordHoldsWhatItsEvidenceOwes(string clauses, string premise)
    {
        var source = ("contract Tg<A, B, D>\n    func get(self: Self, x: A, k: ref/B during c, o: uniq/(ref/i32 during c)) -> ref/i32 during c\ncontract C0<A, B, D>: Tg<A, B, D>\ncontract C1<A, B, D>: Tg<A, B, D>\n" +
            "contract Mx<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n    func conv(self: ref/Self, x: A, w: Option<Self.W>) -> B\n" +
            "struct S {a, b}\n    Self is Mx<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n" +
            "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "    public func conv(self: ref/Self, x: ref/i32 during a, w: Option<Option<ref/(ref/i32 during a) during b>>) -> ref/i32 during b => x\n" +
            $"struct Wr<X, J> {{p, q, r}}\n{clauses}    public let v: X\n    public let j: J\n    public let y: Option<@A>\n    public let u: Option<ref/i32 during q>\n    public let z: Option<@B>\n" +
            $"    public func get(self: Self, x: @A, k: ref/(@B) during c, o: uniq/(ref/i32 during c)) -> ref/i32 during c\n{premise}        o@follow = self.v.conv(x, .None)\n        return k@follow\n" +
            "func give<V, P, Q, D>(h: V, x: P, d: Option<D>, k: ref/Q during c, o: uniq/(ref/i32 during c)) -> ref/i32 during c\n    V is Tg<P, Q, D>\n    return h@move.get(x@move, k, o@move)\n" +
            "func g(h: Wr<S{t}, i32>{i}, c: uniq/Array<i32> during p, d: Option<@A>, n: ref/i32 during q, k: ref/(@B) during e) -> i32\n    origin t.a == p\n    origin t.b == r\n    origin i.p == p\n    origin i.q == q\n    origin i.r == r\n    origin p outlives r\n" +
            "    var o: ref/i32 during e = k@follow\n    let w = give(h@move, c@follow[0]@ref, d, k, o@uniq)\n").Replace("@A", "ref/i32 during p").Replace("@B", "ref/i32 during r");
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return o@follow\npublic func main() => ()\n"));
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return w@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let s = o@follow + w@follow\n    c@follow = [1, 2, 3, 4]\n    return s\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 8.6.3, 15.6.4 (PLAN G2676; `slotuse/f5/joint/{rv2/p/{rr-req,req-*},w4/p/b1-*}-i`, 91 for 7 before): the record holds what the evidence for
    // the requirement's own clause owes too, which each call of it proves and the comparison of its implementation assumes, by the clause or by
    // the Types that rest on it. Pair{t} is Keeper owes `a outlives b`, by which Hx's member gives e at R, so what `use` writes keeps c's
    // Loan. A clause about the requirement's own Type parameter beside it, alone or with B, takes nothing from it. So it does where a Type of the
    // signature rests on the clause: Shelf<B> needs `B is Keeper`. B is an argument of use's own `X is Ho<E, B, R>` too, so in each row what use is given at e also comes to p's
    // Pair{m} (15.6.4; PLAN G3471), whose slots no Field shows, so they are invariant (15.3.5) and stand where the value stands; m.a and m.b are fixed Origins of k, live to its
    // end, so r's last use before the write frees nothing (blind label; `g3471/p/ho-{param,built}-v`). Where k builds p its slots are k's own, and that use frees c.
    [Theory]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look(e@move)")]
    [InlineData("func put(self: ref/Self, s: uniq/R, e: E)\n        B is Keeper", "put(self: ref/Self, s: uniq/(@B), e: @B) => s@follow = e", "x.put(s, e@move)")]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "inner(x, s, e@move, m@move)")]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "let f = X.look\n    s@follow = f(x, e@move)")]
    [InlineData("func look<Q>(self: ref/Self, e: E) -> R\n        B is Keeper\n        Q is Mark", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<Mk>(e@move)")]
    [InlineData("func look<Q>(self: ref/Self, e: E) -> R\n        B is Keeper\n        Q is Of<B>", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<Zed<B>>(e@move)")]
    [InlineData("func look<Q>(self: ref/Self, e: E) -> R\n        B is Keeper\n        B is Of<Q>", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<i32>(e@move)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "s@follow = x.look(e@move, .None)")]
    [InlineData("func put(self: ref/Self, s: uniq/R, e: E, q: Option<Shelf<B>>)\n        B is Keeper", "put(self: ref/Self, s: uniq/(@B), e: @A, q: Option<Shelf<Pair{u}>>)@O        s@follow = e", "x.put(s, e@move, .None)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "inner(x, s, e@move, m@move)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "let f = X.look\n    s@follow = f(x, e@move, .None)")]
    [InlineData("func look(self: ref/Self, e: E) -> (R, Option<Shelf<B>>)\n        B is Keeper", "look(self: ref/Self, e: @A) -> (@A, Option<Shelf<Pair{u}>>)@O        return (e, .None)", "let t = x.look(e@move)\n    match t@move\n        (let n, let z) => s@follow = n@move")]
    [InlineData("func look<Q>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper\n        Q is Mark", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "s@follow = x.look<Mk>(e@move, .None)")]
    [InlineData("func look<Q>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper\n        Q is Of<B>", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "s@follow = x.look<Zed<B>>(e@move, .None)")]
    [InlineData("func look<Q>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper\n        B is Of<Q>", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{u}>>) -> @A@O        return e", "s@follow = x.look<i32>(e@move, .None)")]
    public void AHandedRequirementOwesWhatItsOwnClausesEvidenceDoes(string requirement, string member, string call)
    {
        foreach (var heir in new[] { false, true })
        {
            var use = "<X, E, B, R>(x: ref/X, s: uniq/R, e: E, m: Option<B>)\n    B is Keeper\n    B is Of<i32>\n    X is Ho<E, B, R>\n    ";
            var relay = call.StartsWith("inner", StringComparison.Ordinal) ? $"func inner{use}s@follow = x.look(e@move{(requirement.Contains("q: ", StringComparison.Ordinal) ? ", .None" : string.Empty)})\n" : string.Empty;
            var source = ("contract Mark\ncontract Of<Z>\ncontract Keeper\n    associate Kept\nstruct Mk\n    Self is Mark\nstruct Zed<T>\n    Self is Of<T>\nstruct Pair {a, b}\n    Self is Of<i32>\n    Self is Keeper\n    associate Kept is ref/(@A) during b\n    public init() => ()\n" +
                $"struct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\ncontract Ho<E, B, R>\n    {requirement}\n" +
                $"{(heir ? "open struct H0" : "struct Hx")} {{a, b}}\n    Self is Ho<@A, Pair{{t}}, @B>\n    origin t.a == a\n    origin t.b == b\n    public init() => ()\n    public func {member}\n" +
                (heir ? "struct Hx {a, b} : H0{v}\n    origin v.a == a\n    origin v.b == b\n    public init(): base() => ()\n" : string.Empty) +
                $"{relay}func use{use}{call}\n" +
                "func k(c: uniq/Array<i32> during q, o: ref/i32 during w, p: Option<Pair{m}>, h: ref/Hx{s}) -> i32\n    origin q outlives w\n    origin m.a == q\n    origin m.b == w\n    origin s.a == q\n    origin s.b == w\n" +
                "    var r: ref/i32 during w = o\n    use(h, r@uniq, c@follow[0]@ref, p@move)\n").Replace("@A", "ref/i32 during a").Replace("@B", "ref/i32 during b").Replace("@O", "\n        origin u.a == a\n        origin u.b == b\n");
            const string After = "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n", Before = "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n";
            const string Parts = "    origin m.a == q\n    origin m.b == w\n";
            var built = source.Replace(", p: Option<Pair{m}>", string.Empty).Replace(Parts, string.Empty).Replace("    use(h, r", "    let p: Option<Pair{m}> = .Some(Pair.init())\n        origin m.a == q\n        origin m.b == w\n    use(h, r");
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(source + After)));
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(source + Before)));
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(built + After)));
            Assert.Equal((heir, string.Empty), (heir, Records(built + Before)));
        }
    }

    // SPEC 8.2.3, 15.3.4, 15.6.4 (PLAN G3440; class 1, native; `f-repairs/percall/p/{t-arg,t-tup,t-rel,e-ref,n-stp}-i`, 55 for 7 before): a requirement's clauses are a part of its
    // contract, so an Origin that they name, which no input and no result of it has, meets the contract that is handed it: by an identity, a relation, or what the
    // Contract of a reference gives, in one step or two. A clause that relates nothing to an Origin which the call chooses brings nothing there.
    [Theory]
    [InlineData("v: ref/i32 during u)|T is ref/i32 during u", "@R", "z", "s.v@follow", true)]
    [InlineData("v: T)", "@R", "z", "s.v@follow", true)] // The same contract, written out.
    [InlineData("v: ref/i32 during u)|T is (ref/i32 during u, i32)", "(@R, i32)", "(z, 1)", "s.v.0@follow", true)]
    [InlineData("v: ref/i32 during u, y: Option<ref/i32 during x>)|origin u outlives x|T is ref/i32 during x", "@R", "z", "s.v@follow", true)]
    [InlineData("v: ref/i32 during u)|T is Of<ref/i32 during u>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    [InlineData("v: ref/i32 during u)|T is By<ref/i32 during u>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    [InlineData("v: ref/i32 during u)", "@R", "z", "s.v@follow", false)]
    [InlineData("v: ref/i32 during u)|T is Tag<ref/i32 during u>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", false)]
    [InlineData("v: ref/i32 during u)|T is Mark", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", false)]
    public void ARequirementsClausesNameOriginsOfItsContract(string see, string argument, string value, string read, bool owed)
    {
        var clauses = see.Replace("|", "\n        ", StringComparison.Ordinal);
        var source = "contract Mark\ncontract Of<X>\n    func put(self: uniq/Self, x: X)\ncontract By<X>\n    func set(self: uniq/Self, x: ref/i32 during w)\n        X is ref/i32 during w\n" +
            "contract Tag<X>\n    func num(self: ref/Self) -> i32\nstruct Kq<Y>\n    Y is Copy\n    Self is Mark\n    Self is Of<Y>\n    Self is By<Y>\n    Self is Tag<Y>\n    public var y: Y\n    public init(y: Y) => self.y = y\n" +
            "    public func put(self: uniq/Self, x: Y) => self.y = x\n    public func num(self: ref/Self) -> i32 => 1\n    public func set(self: uniq/Self, x: ref/i32 during w)\n        Y is ref/i32 during w\n        self.y = x\n" +
            $"contract Vs<T>\n    func see(self: uniq/Self, {clauses}\nstruct Kp<W>\n    Self is Vs<W>\n    public var v: W\n    public init(v: W) => self.v = v@move\n" +
            $"    public func see(self: uniq/Self, {clauses.Replace("T is", "W is", StringComparison.Ordinal).Replace("v: T", "v: W", StringComparison.Ordinal)}\n        ()\n" +
            $"func feed<S>(e: ref/Array<i32> during a, s: uniq/S, j: ref/i32 during b)\n    origin a outlives b\n    S is Vs<{argument.Replace("@R", "ref/i32 during b", StringComparison.Ordinal)}>\n" +
            $"    let t: ref/i32 during b = e@follow[0]@ref\n    s.see(t{(see.Contains("y: Option", StringComparison.Ordinal) ? ", .Some(j)" : string.Empty)})\n" +
            $"func k(c: uniq/Array<i32> during q, z: ref/i32 during w) -> i32\n    origin q outlives w\n    var s: Kp<{argument.Replace("@R", "ref/i32 during w", StringComparison.Ordinal)}> = Kp.init({value})\n    feed(c@follow@ref, s@uniq, z)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + $"    c@follow = [1, 2, 3, 4]\n    let n = {read}\n    return n\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + $"    let n = {read}\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // A clause relates its Origins as far as the callables that it gives do, for the requirement itself as for one that it hands: `Copy`, and a Contract whose one member keeps nothing, tie no
    // Origin of K to S, whatever else the clause names (`f-repairs/percall/atk/p/{w-min,w-cpy,v-eq,v-two}-v`, which the first form refused); one that takes at u does.
    // A Type parameter of its own, which nobody has given where feed is handed the requirement, stands for itself in a clause (`f-repairs/percall/p/q-{ref,stp}-i`).
    [Theory]
    [InlineData("T is ref/i32 during u\n        K is Copy", "v", false)]
    [InlineData("T is ref/i32 during u\n        K is Eq<K>", "v", false)]
    [InlineData("T is ref/i32 during u\n        K is Rule<T>", "v", false)]
    [InlineData("K is Rule<ref/i32 during u>", "w", false)]
    [InlineData("K is Of<ref/i32 during u>", "w", true)]
    [InlineData("Q is ref/i32 during u\n        K is Of<Q>", "w", true)]
    [InlineData("Q is ref/i32 during u\n        K is Rule<Q>", "w", false)]
    [InlineData("K is Of<Q>", "w", false)]
    public void ARequirementsClauseThatGivesNoTakerRelatesNothing(string clauses, string given, bool owed)
    {
        var (own, choice) = clauses.Contains('Q', StringComparison.Ordinal) ? ("<Q>", "<ref/i32 during c>") : (string.Empty, string.Empty);
        var source = "contract Eq<X>\n    func eq(self: ref/Self, x: ref/X) -> bool\ncontract Rule<X>\n    func ok(self: ref/Self, x: ref/X) -> bool\ncontract Of<X>\n    func put(self: uniq/Self, x: X)\nstruct Key<X, Y>\n    Y is Copy\n    Self is Copy\n    Self is Eq<Key<X, Y>>\n    Self is Rule<X>\n    Self is Of<Y>\n" +
            "    public var y: Y\n    public init(y: Y) => self.y = y\n    public func eq(self: ref/Self, x: ref/Key<X, Y>) -> bool => true\n    public func ok(self: ref/Self, x: ref/X) -> bool => true\n    public func put(self: uniq/Self, x: Y) => self.y = x\n" +
            $"contract Sink<T, K>\n    func put{own}(self: uniq/Self, v: ref/i32 during u)\n        {clauses}\n" +
            $"func feed<S>(s: uniq/S, v: ref/i32 during b, w: ref/i32 during c)\n    S is Sink<ref/i32 during b, @K>\n    s.put{choice}({given})\n" +
            "func mid<S>(m: uniq/Array<i32> during a, k: ref/i32 during b, w: ref/i32 during c, s: uniq/S)\n    origin a outlives c\n    S is Sink<ref/i32 during b, @K>\n    let e: ref/i32 during c = m@follow[0]@ref\n" +
            "    feed<S>(s, k, e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n";
        var key = $"Key<ref/i32 during {(clauses.Contains("Rule<ref", StringComparison.Ordinal) || clauses.Contains("Rule<Q>", StringComparison.Ordinal) ? "c" : "b")}, ref/i32 during c>";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(source.Replace("@K", key, StringComparison.Ordinal)));
    }

    // SPEC 8.3.2, 8.2.3, 15.6.4 (PLAN G3440; native, `f-repairs/percall/p/{f2,b2,lm,sk2,fp2}-d-i`): `Z is H2<..>` bounds `Z.B.A` two steps on. T has that bound by an identity alone, of
    // which no fact of T speaks; and a requirement without `self` needs no value, so neither a clause nor a signature need name the Type that has it. `C` is a second way to the
    // same reference H1<..>. Whatever the last member does, `Z is H2<ref/i32 during u, T>` itself gives that u outlives what Z stores (SPEC 15.2.3: H2 declares associated Types), and so what S,
    // which knows Z, may store (the twins `rs/p/tw-{f2,sk2}-i` keep v there and read freed memory).
    [Theory]
    [InlineData("Of<X>", "Z.(@H2).B.(@H1).A is T")]
    [InlineData("Of<X>", "T is Z.(@H2).B.(@H1).A")]
    [InlineData("Of<X>", "Z.(@H2).C.(@H1).A is T")]
    [InlineData("Rule<X>", "Z.(@H2).B.(@H1).A is T")]
    [InlineData("Mv<X, Y>", "")]
    [InlineData("Mr<X, Y>", "")]
    public void ABoundIsReadThroughAssociatedTypesAtEveryDepth(string last, string identity)
    {
        var see = identity.Length == 0 ? string.Empty : $"        {At(identity, "ref/i32 during u", "T")}\n";
        var mid = identity.Length == 0 ? string.Empty : $"    D is {last.Replace("X", "ref/i32 during c", StringComparison.Ordinal)}\n    {At(identity.Replace("Z.", "E.", StringComparison.Ordinal).Replace("T is", "D is", StringComparison.Ordinal).Replace("is T", "is D", StringComparison.Ordinal), "ref/i32 during c", "D")}\n";
        var source = Associates(last) + $"contract Vs<Z, T>\n    func see(self: uniq/Self, v: ref/i32 during u)\n        Z is H2<ref/i32 during u, T>\n{see}" +
            $"func mid<S, E, D>(m: uniq/Array<i32> during a, s: uniq/S, t: ref/i32 during c)\n    origin a outlives c\n    S is Vs<E, D>\n    E is H2<ref/i32 during c, D>\n{mid}" +
            "    let e: ref/i32 during c = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n";
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Records(source));

        static string At(string clause, string x, string y) => clause.Replace("@H2", $"H2<{x}, {y}>", StringComparison.Ordinal).Replace("@H1", $"H1<{x}, {y}>", StringComparison.Ordinal);
    }

    // The same for a function whose body names no such Type and hands its arguments on to one that does (`f-repairs/percall/p/fp2-d-i`).
    [Theory]
    [InlineData("Mv<X, Y>", "mv(s, v)", true)]
    [InlineData("Mr<X, Y>", "mr(s@follow@ref, v)", false)]
    public void AFunctionThatHandsOnReadsABoundAtEveryDepth(string last, string call, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            Associates(last) + $"func see<Z, T>(s: uniq/T, v: ref/i32 during u)\n    Z is H2<ref/i32 during u, T>\n    Z.(H2<ref/i32 during u, T>).B.(H1<ref/i32 during u, T>).A.{call}\n" +
            "func pass<Z, T>(s: uniq/T, v: ref/i32 during u)\n    Z is H2<ref/i32 during u, T>\n    see<Z, T>(s, v)\n" +
            "func mid<E, D>(m: uniq/Array<i32> during a, s: uniq/D, t: ref/i32 during c)\n    origin a outlives c\n    E is H2<ref/i32 during c, D>\n    let e: ref/i32 during c = m@follow[0]@ref\n    pass<E, D>(s, e)\n" +
            "    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // What `K is Gn` hands has a Type parameter of its own, so it is not known what this clause relates; the Origin that the clause beside it names counts all the same, and the call is no
    // limit (`f-repairs/percall/p/gi-d-i`; `f-repairs/ownreq/rv3/p/k-see-v-v`).
    [Theory]
    [InlineData("        T is ref/i32 during u\n", "    D is ref/i32 during c\n", true)]
    [InlineData("", "", false)]
    public void AClauseThatHandsAGenericMemberHidesNoOther(string clause, string given, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Gn\n    func gn<V>(self: ref/Self, v: ref/V)\ncontract Vs<K, T>\n    func see(self: uniq/Self, v: ref/i32 during u)\n        K is Gn\n{clause}" +
            $"func mid<S, G, D>(m: uniq/Array<i32> during a, s: uniq/S, t: ref/i32 during c)\n    origin a outlives c\n    S is Vs<G, D>\n    G is Gn\n{given}" +
            "    let e: ref/i32 during c = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 23.1.2: a clause whose subject does not bind has its own record, and the contract that is asked for with it states nothing by it (`f-repairs/percall/atk2/p/x-{ref,opt,tup}-e`, an
    // internal error before).
    [Theory]
    [InlineData("ref/K")]
    [InlineData("Option<K>")]
    [InlineData("(K, V)")]
    public void AClauseWithoutASubjectAddsNothingToTheContract(string subject)
        => Assert.Equal($"ExpectedSyntax_Kd {subject}; InvalidConstraint_Kd m.get(o)", Records(
            $"contract Map<K, V>\n    func get(self: ref/Self, other: V) -> ref/V during self\n        {subject} is Copy\n" +
            "func feed<M>(m: ref/M, q: uniq/(ref/i32 during c), o: ref/i32 during b)\n    M is Map<ref/i32 during c, ref/i32 during b>\n    let r = m.get(o)\n" +
            "func mid<M>(m: ref/M, rows: uniq/Array<i32> during a, w: ref/i32 during c, k: ref/i32 during b)\n    origin a outlives b\n    M is Map<ref/i32 during c, ref/i32 during b>\n    var h: ref/i32 during c = w\n" +
            "    let e: ref/i32 during b = rows@follow[0]@ref\n    feed<M>(m, h@uniq, e)\n    rows@follow = [1, 2, 3, 4]\n    let n = h@follow\npublic func main() => ()\n"));

    // The same for what a requirement gives (`f-repairs/percall/p/{g-arg,g-ref}-i`): the result of `take` has what s holds at a.
    [Theory]
    [InlineData("T is ref/i32 during u", "@R", "@E", true)]
    [InlineData("T is Src<ref/i32 during u>", "Kq<@R>", "Kq.init(@E)", true)]
    [InlineData("T is Mark", "Kq<@R>", "Kq.init(@E)", false)]
    public void ARequirementsClausesNameOriginsOfWhatItGives(string clause, string argument, string value, bool owed)
    {
        var type = $"Kp<{argument.Replace("@R", "ref/i32 during q", StringComparison.Ordinal)}>";
        var source = "contract Mark\ncontract Src<X>\n    func out(self: ref/Self) -> X\nstruct Kq<Y>\n    Y is Copy\n    Self is Mark\n    Self is Src<Y>\n    public var y: Y\n    public init(y: Y) => self.y = y\n    public func out(self: ref/Self) -> Y => self.y\n" +
            $"contract Gs<T>\n    func get(self: ref/Self) -> Option<ref/i32 during u>\n        {clause}\nstruct Kp<W>\n    Self is Gs<W>\n    public var v: W\n    public init(v: W) => self.v = v@move\n" +
            $"    public func get(self: ref/Self) -> Option<ref/i32 during u>\n        {clause.Replace("T is", "W is", StringComparison.Ordinal)}\n        return .None\n" +
            $"func take<S>(s: S, j: ref/i32 during b, o: Option<ref/i32 during a>) -> Option<ref/i32 during b>\n    origin a outlives b\n    S is Gs<{argument.Replace("@R", "ref/i32 during a", StringComparison.Ordinal)}>\n    let r: Option<ref/i32 during a> = s.get()\n    return r\n" +
            $"func k(c: uniq/Array<i32> during q, z: ref/i32 during w) -> i32\n    origin q outlives w\n    let s: {type} = Kp.init({value.Replace("@E", "c@follow[0]@ref", StringComparison.Ordinal)})\n    let o: Option<ref/i32 during q> = .None\n    let r = take<{type}>(s@move, z, o)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return match r\n        .Some(let x) => x@follow\n        .None => 0\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = match r\n        .Some(let x) => x@follow\n        .None => 0\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // Where a clause hands the requirement on at a larger Type each time, once or in more ways: a requirement's own contract reads what its
    // clauses hand it as a group, since no one sees that body, so nothing is asked of the larger ones (`f-repairs/percall/p/{y-one,y-two,y-rg6}`).
    [Theory]
    [InlineData("X is Gr<Option<X>>")]
    [InlineData("X is Gr<Option<X>>\n        X is Gr<(X, i32)>")]
    [InlineData("X is Gr<X>")]
    public void ARequirementThatHandsItselfALargerTypeIsAGroup(string clauses)
    {
        var source = $"contract Gr<X>\n    func grow(self: uniq/Self, x: X)\n        {clauses}\nstruct Kg<Z>\n    Z is Copy\n    Self is Copy\n    Self is Gr<Kg<Z>>\n    public var z: Z\n    public init(z: Z) => self.z = z\n" +
            "    public func grow(self: uniq/Self, x: Kg<Z>) => self.z = x.z\ncontract Gs<T, G>\n    func get(self: ref/Self) -> ref/i32 during u\n        T is ref/i32 during u\n        G is Gr<G>\n" +
            "struct Kp<W, H>\n    W is Copy\n    H is Copy\n    Self is Gs<W, H>\n    public var v: W\n    public var h: H\n    public init(v: W, h: H)\n        self.v = v\n        self.h = h\n" +
            "    public func get(self: ref/Self) -> ref/i32 during u\n        W is ref/i32 during u\n        H is Gr<H>\n        return self.v\n" +
            "func take<S>(s: ref/S, x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during a\n    S is Gs<ref/i32 during a, Kg<(ref/i32 during b, ref/i32 during b)>>\n    return s.get()\n" +
            "func k(c: uniq/Array<i32> during q, z: ref/i32 during w) -> i32\n    origin q outlives w\n    let s = Kp.init(c@follow[0]@ref, Kg.init((z, z)))\n    let r = take(s@ref, c@follow[0]@ref, z)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 15.6 (a Loan in a fixed Origin of the body is live to its end), 15.6.4 (PLAN G3440; `f-repairs/percall/p/d-ou2-i`, freed memory read before): called at a Type parameter, the
    // requirement's own contract has them too, so what comes to T's Origin is in S's, though the value of S ends before the write: Kr holds an exclusive reference to a slot of its caller.
    [Theory]
    [InlineData("v: ref/i32 during u)\n        T is ref/i32 during u", true)]
    [InlineData("v: T)", true)]
    [InlineData("v: ref/i32 during u)", false)]
    public void ARequirementsClausesNameOriginsOfItsContractAtADirectCall(string see, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Vs<T>\n    func see(self: uniq/Self, {see}\nfunc eat<S>(s: S) => ()\nfunc k<S>(c: uniq/Array<i32> during q, z: ref/i32 during w, s: S)\n    origin q outlives w\n    S is Vs<ref/i32 during w>\n" +
            "    var r = s@move\n    let t: ref/i32 during w = c@follow[0]@ref\n    r.see(t)\n    eat(r@move)\n    c@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 15.2.3, 15.6.4 (PLAN G3497; class 1, native; `f-repairs/percall/{atk3,rs}/p/{hz1r,ho2,ho7,in,mt}-i`): what a requirement's clauses name gives to the body that no one sees
    // where its own graph leads there from an Origin that the call chooses. `Z is H<ref/i32 during u>` with an associated Type, declared or inherited, gives that u outlives all
    // that Z stores, so S, which knows Z, may keep what comes at u; a known Z that stores two Origins has their meet. A Contract without an associated Type gives no such premise.
    [Theory]
    [InlineData("Z is H<@R>", "E", true)]
    [InlineData("Z is Hi<@R>", "E", true)]
    [InlineData("Z is Hz<@R>", "E", true)]
    [InlineData("Z is Iterator|Z.(Iterator).Item is @R", "E", true)]
    [InlineData("Z is H<@R>", "J<@R, @R>", true)]
    [InlineData("Z is N<@R>", "E", false)]
    [InlineData("Z is N<@R>", "J<@R, @R>", false)]
    public void WhatAClauseRelatesToTheCallGivesToTheBodyOfItsRequirement(string clauses, string argument, bool owed)
    {
        var own = argument == "E";
        var source = "contract H<X>\n    associate A\ncontract Hi<X>: H<X>\ncontract Hb\n    associate A\ncontract Hz<X>: Hb\ncontract N<X>\n" +
            "struct J<Y, V>\n    Y is Copy\n    V is Copy\n    Self is Copy\n    Self is H<Y>\n    Self is N<Y>\n    associate H<Y>.A is Y\n    public var y: Y\n    public var w: V\n    public init(y: Y, w: V)\n        self.y = y\n        self.w = w\n" +
            $"contract Vs<Z>\n    func see(self: uniq/Self, v: ref/i32 during u)\n{Lines(clauses, 8, "u")}" +
            $"func mid<S{(own ? ", E" : string.Empty)}>(m: uniq/Array<i32> during a, s: uniq/S, t: ref/i32 during c)\n    origin a outlives c\n{Lines($"S is Vs<{argument}>", 4, "c")}" +
            (own ? Lines(clauses.Replace("Z", "E", StringComparison.Ordinal), 4, "c") : string.Empty) + "    let e: ref/i32 during c = m@follow[0]@ref\n    s.see(e)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "public func main() => ()\n"));
    }

    // SPEC 15.6.4 (`f-repairs/percall/{atk,atk2}/p/{v-map,t-cmp,t-src}-v`): a clause's Origin is no place of the signature, so the body leaves nothing there. `key: ref/K` and
    // `K is Cmp<V>` relate K to an Origin that the call chooses, and K takes nothing by it.
    [Theory]
    [InlineData("v: ref/i32 during u) -> ref/i32 during u|V is ref/i32 during u|K is Cmp<V>", "Cmp<@R>", "m.get(o)")]
    [InlineData("v: ref/i32 during u) -> ref/i32 during u|V is ref/i32 during u|K is Src<V>", "Src<@R>", "m.get(o)")]
    [InlineData("key: ref/K, other: V) -> ref/V during self|K is Eq<K>", "Eq<K>", "m.get(q@follow@ref, o)")]
    public void AClauseTakesNothingByAnOriginThatTheCallChooses(string get, string bound, string call)
        => Assert.Equal(string.Empty, Records("contract Eq<X>\n    func eq(self: ref/Self, x: ref/X) -> bool\ncontract Cmp<X>\n    func cmp(self: ref/Self, x: X) -> bool\ncontract Src<X>\n    func out(self: ref/Self) -> Option<X>\n" +
            $"contract Map<K, V>\n    func get(self: ref/Self, {Lines(get, 8, "u")[8..]}" +
            $"func feed<M, K>(m: ref/M, q: uniq/K, o: ref/i32 during b)\n{Lines($"K is {bound}|M is Map<K, @R>|let r = {call}", 4, "b")}func eat<K>(k: K) => ()\n" +
            $"func mid<M, K>(m: ref/M, rows: uniq/Array<i32> during a, w: K, k: ref/i32 during b)\n    origin a outlives b\n{Lines($"K is {bound}|M is Map<K, @R>", 4, "b")}" +
            "    var h = w@move\n    let e: ref/i32 during b = rows@follow[0]@ref\n    feed<M, K>(m, h@uniq, e)\n    rows@follow = [1, 2, 3, 4]\n    eat(h@move)\npublic func main() => ()\n"));

    // SPEC 15.6.4 (native; `f-repairs/ownreq/rv3/p/{k-sei,l-arg,l-stt,l-tup}-{v,w}-i`): where the body keeps what it is given in a Type parameter of the requirement itself, for
    // which a call gives a Type and no node stands, the Origin that leads there takes. A `see` that relates v to nothing keeps nothing.
    [Theory]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: @R)|    Self.T is @R", "S is Vs|S.T is D", true)]
    [InlineData("Vs<T>|func see(self: uniq/Self, v: @R)|    T is @R", "S is Vs<D>", true)]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: Self.T)", "S is Vs|S.T is D", true)]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: @R)|    Self.T is (@R, i32)", "S is Vs|S.T is (D, i32)", true)]
    [InlineData("Vs<T>|func see(self: uniq/Self, v: @R)", "S is Vs<D>", false)]
    public void AClauseTakesWhereItLeadsToAnOwnTypeParameterOfTheRequirement(string contract, string clauses, bool owed)
    {
        var given = Lines(clauses.Replace("S", "P", StringComparison.Ordinal).Replace("D", "@R", StringComparison.Ordinal), 4, "b");
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract {Lines(contract, 4, "u")[4..]}contract Give<E, D>\n    func run<S>(self: ref/Self, e: E, s: uniq/S)\n{Lines(clauses, 8, "u")}" +
            $"func mid<X, P>(x: ref/X, m: uniq/Array<i32> during a, s: uniq/P, k: ref/i32 during b)\n    X is Give<ref/Array<i32> during a, ref/i32 during b>\n    origin a outlives b\n{given}" +
            "    let e: ref/Array<i32> during a = m@follow@ref\n    x.run<P>(e, s)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));
    }

    // SPEC 8.3.2, 8.2.3, 15.6.4 (PLAN G3498; native; `f-repairs/percall/{atk3,rs}/p/{ts1-r,tt1-r,tf3,ts3,rp}-i`, `f-repairs/percall/port/r/gwd-i`): `associate B1 is Mv<X, Self.Ot>` differs by its
    // subject, so each subject that something names is walked, whatever the walk met before it: a clause names it, or an identity that a Contract on the way supplies (Gq), also one that the walk
    // meets after it had passed the subject (Gw). A chain that repeats a declaration (Gt) is walked as any other. The requirement and the function that hands its arguments on say the same.
    // Where the last member keeps nothing (Mr), a function leaves no Loan: its signature relates v to nothing (PLAN G3355; `port/r/{gg,g2,gq,gw}-f-v`). Whoever implements the requirement
    // may have a Type for T with an Origin of its own, below all that P stores, and u outlives that (SPEC 15.2.3; `port/r/{gw,gt}-r-v`).
    [Theory]
    [InlineData("P is G2<@R>|P.(G2<@R>).C2.(G1<@R>).Ot is T", "P.(G2<@R>).C2.(G1<@R>).B1")]
    [InlineData("P is G2<@R>|Q is G2<@R>|Q.(G2<@R>).B2.(G1<@R>).Ot is T", "Q.(G2<@R>).B2.(G1<@R>).B1")]
    [InlineData("P is Gq<@R, T>", "P.(Gq<@R, T>).C2.(G1<@R>).B1")]
    [InlineData("P is Gw<@R, T>", "P.(Gw<@R, T>).C2.(G1<@R>).B1")]
    [InlineData("P is Gt<bool, bool>|P.(Gt<bool, bool>).Out is Gt<@R, T>", "P.(Gt<bool, bool>).Out.(Gt<@R, T>).B1")]
    public void ABoundIsReadAtEachSubjectThatSomethingNames(string clauses, string member)
    {
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mv", "mv(r, v)", "S, ", "s: ref/S, ", "S is Vs<P, Q, T>|", "s.see(h, e)"));
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mv", "mv(r, v)", string.Empty, string.Empty, string.Empty, "pass<P, Q, T>(h, e)"));
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mr", "mr(r@follow@ref, v)", "S, ", "s: ref/S, ", "S is Vs<P, Q, T>|", "s.see(h, e)"));
        Assert.Equal(string.Empty, Run("Mr", "mr(r@follow@ref, v)", string.Empty, string.Empty, string.Empty, "pass<P, Q, T>(h, e)"));

        string Run(string last, string call, string own, string value, string bound, string use) => Records(
            "contract Mv<X, Y>\n    func mv(r: uniq/Y, x: X)\ncontract Mr<X, Y>\n    func mr(r: ref/Y, x: X)\n" + $"contract G1<X>\n    associate Ot\n    associate B1 is {last}<X, Self.Ot>\n" +
            "contract G2<X>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\ncontract Gq<X, T>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\n    Self.C2.(G1<X>).Ot is T\n" +
            "contract Wn<X, Y, T>\n    Y is G1<X>\n    Y.(G1<X>).Ot is T\ncontract Gw<X, T>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\n    associate D2 is Wn<X, Self.C2, T>\n" +
            $"contract Gt<X, Y>\n    associate Out\n    associate B1 is {last}<X, Y>\ncontract Vs<P, Q, T>\n    func see(self: ref/Self, r: uniq/T, v: ref/i32 during u)\n{Lines(clauses, 8, "u")}" +
            $"func see<P, Q, T>(r: uniq/T, v: ref/i32 during u)\n{Lines($"{clauses}|{member}.{call}", 4, "u")}func pass<P, Q, T>(r: uniq/T, v: ref/i32 during u)\n{Lines($"{clauses}|see<P, Q, T>(r, v)", 4, "u")}" +
            $"func mid<{own}P, Q, T>(m: uniq/Array<i32> during a, {value}h: uniq/T, t: ref/i32 during c)\n    origin a outlives c\n{Lines(bound + clauses, 4, "c")}" +
            $"    let e: ref/i32 during c = m@follow[0]@ref\n    {use}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n");
    }

    // SPEC 7.7.4, 15.6, 15.6.4 (`f-repairs/percall/p/dp-n-v`, `f-repairs/percall/port/p/dq-n-{v,i}`): a Function value that a body gives a callable, as it is or past a shared layer, leads
    // no Loan from what it takes to what it gives: its environment keeps nothing, and the body gives it, so it calls none. One that the callable gives, or may write, does; and what the
    // callable may write besides takes as ever.
    [Theory]
    [InlineData("x: ref/X, y: Y, r: ref/Z) -> bool", false)]
    [InlineData("x: X, y: Y, r: ref/Z) -> bool", false)]
    [InlineData("x: ref/X, y: Y, r: uniq/Z) -> bool", true)]
    [InlineData("y: Y) -> X", true)]
    [InlineData("x: uniq/X, y: Y) -> bool", true)]
    public void AFunctionThatABodyGivesLeadsNoLoan(string member, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Mf<X, Y, Z>\n    func mf({member}\ncontract Vs<T, K>\n    func see(self: uniq/Self, v: @R)\n        K is Mf<(@R) -> T, @R, T>\n".Replace("@R", "ref/i32 during u", StringComparison.Ordinal) +
            $"func mid<S, G>(m: uniq/Array<i32> during a, s: uniq/S, t: ref/i32 during c)\n    origin a outlives c\n{Lines("S is Vs<@R, G>|G is Mf<(@R) -> @R, @R, @R>", 4, "c")}" +
            "    let e: ref/i32 during c = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 15.6.4 (PLAN G3517, G3518; `f-repairs/g3517/p`): a requirement leaves at what each call of it chooses, an Origin or a Type parameter of its own, every Loan that its body can
    // bring to an Origin which a premise or a callable that the contract hands it leads there, whether or not a clause names that Origin. No Loan rests at the one that leads, and none
    // comes by what the call itself chooses, a projection of it included, or by a part that is Owned where it is asked.
    [Theory]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cv<D, @R>", "W is Cv<@R, @R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cx<D, @R>", "W is Cx<@R, @R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cv<i32, @R>", "W is Cv<i32, @R>", "let r = x.pick(e, k)", "let n = r@follow", false)]
    [InlineData("func pick(self: ref/Self, e: E, q: uniq/(@R))|    W is Cv<D, @R>", "W is Cv<@R, @R>", "var r: @R = k|x.pick(e, r@uniq)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R, f: (D) -> @R) -> @R", "", "let r = x.pick(e, k, f@move)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R, f: (i32) -> @R) -> @R", "", "let r = x.pick(e, k, h@move)", "let n = r@follow", false)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    W is Src|    S is Take<W.(Src).Item>", "W is Src|S is Take<W.(Src).Item>", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    W is Src|    S is Take<W.(Src).Item>", "W is Src|S is Take<W.(Src).Item>|W.(Src).Item is Owned", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", false)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: S) -> S|    W is Src|    S is Take<W.(Src).Item>", "W is Src|S is Take<W.(Src).Item>", "let g = x.run<S>(e, s@move)", "let n = g@move", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    S is Src|    S.(Src).Item is Num", "S is Src|S.(Src).Item is Num", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", false)]
    [InlineData("func run<S, T>(self: ref/Self, e: E, s: uniq/S, t: uniq/T)|    S is Src|    T is Take<S.(Src).Item>", "S is Src|T is Take<S.(Src).Item>", "var g = s@move|var z = t@move|x.run<S, T>(e, g@uniq, z@uniq)", "let n = z@move", false)]
    [InlineData("func pick<Y>(self: ref/Self, e: E, q: @R, y: Y) -> @R|    Y is @R", "", "let r = x.pick<@R>(e, k, k)", "let n = r@follow", false)]
    [InlineData("func pick<Y>(self: ref/Self, e: E, q: @R, y: Y) -> @R|    Y is @R|    W is Cv<D, Y>", "W is Cv<@R, @R>", "let r = x.pick<@R>(e, k, k)", "let n = r@follow", true)]
    public void ARequirementLeavesAtWhatACallChoosesWhateverLeadsThere(string requirement, string clauses, string use, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(requirement, string.Empty, clauses, use, read)));

    // SPEC 15.6.4, 23.1.2: a requirement with an input that does not bind has no signature to read, so what the clause that hands it brings is not known; the check goes on.
    [Fact]
    public void AClauseHandsARequirementWithAnInputThatDoesNotBind()
        => Assert.Equal("ComparisonLoanConflict_Kd; UnresolvedBinding_Kd", string.Join("; ", Records("""
            contract Bad<E>
                func arr<K>(self: ref/Self, e: ref/Missing<E>) -> ()
            contract Give<E>
                func sub<S>(self: ref/Self, e: E, d: S) -> S
                    S is Bad<E>
            func see<V>(v: V) -> () => ()
            func mid<X, S>(x: X, m: uniq/Array<i32> during a, d: S) -> ()
                X is Give<ref/Array<i32> during a>
                S is Bad<ref/Array<i32> during a>
                let r = x.sub<S>(m@follow@ref, d@move)
                m@follow = []
                see(r@move)
            public func main() => ()

            """).Split("; ").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal)));

    // SPEC 15.6.4 (PLAN G3592; `repairs/srctie/q`: n3, n17, n23, w10, w5, z1; `f-repairs/percall/e1/p`: tw, ps, len): a requirement with parameters of its own is read as it is declared, each of
    // them for itself, so its clauses are known where one names Self or a part of it. What they name and lead to whatever a call gives is fixed, also where the call gives that very Type
    // for such a parameter, as an identity makes it do (two other ways to it stay open: PLAN G3575); where no clause leads there from the signature, the call's giving it relates nothing.
    [Theory]
    [InlineData("func run<S, F>(self: ref/Self, e: E, s: uniq/S)|    F is Self.Own|    S is Take<F>", "T is @Own|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S, F>(self: ref/Self, e: E, s: uniq/S)|    F is Self.Own|    F is Num", "T is @Own|T is Num", "x.run<S, T>(e, g@uniq)", false)]
    [InlineData("func run<S, F>(self: ref/Self, e: E, s: uniq/S)|    W is Src|    F is W.(Src).Item|    S is Take<F>", "W is Src|T is W.(Src).Item|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S, F>(self: ref/Self, e: E, s: uniq/S)|    W is Src|    W.(Src).Item is F|    S is Take<F>", "W is Src|W.(Src).Item is T|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S, F>(self: ref/Self, e: E, s: uniq/S, f: Option<F>)|    W is Src|    S is Take<W.(Src).Item>", "W is Src|S is Take<W.(Src).Item>", "x.run<S, W.(Src).Item>(e, g@uniq, .None)", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    S is Take<Self.Own>", "S is Take<@Own>", "x.run<S>(e, g@uniq)", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    Self.Own is Num", "@Own is Num", "x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    W is Take<Self>", "W is Take<X>", "x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<length N, S>(self: ref/Self, e: E, s: [N of S]) -> S|    Self.Own is Num", "@Own is Num", "let y: [1 of S] = [g@move]|g = x.run(e, y@move)", false)]
    public void WhatTheClausesOfARequirementLeadToIsFixedWhateverACallGives(string requirement, string clauses, string call, bool owed)
    {
        const string Give = "Give<ref/Array<i32> during a, ref/i32 during b, W>";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"associate Own|{requirement}", string.Empty, $"X is {Give}|{clauses.Replace("@Own", $"X.({Give}).Own", StringComparison.Ordinal)}", $"var g = s@move|{call}", "let n = g@move")));
    }

    // SPEC 15.6.4 (`f-repairs/percall/rv6/p`: ex1, kp; `f-repairs/percall/atk6/p`: c1, k3): a clause at a projection of a requirement's own Type parameter relates the parameter, for a
    // projection and its subject are related; so what it leads to takes what comes at the parameter, also where the signature names the projection alone, and where the requirement that
    // has the clause is one that a clause hands (`extend`). Where such a clause names nothing else, it relates nothing.
    [Theory]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    S is Sink<E>", "|S is Sink<ref/Array<i32> during a>", "var g = s@move|x.run<S>(e, g@uniq)", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    S is Sums", "|S is Sums", "var g = s@move|x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<B>(self: ref/Self, e: E, b: uniq/B)|    B is Src|    W is Src|    B.(Src).Item is W.(Src).Item", "", "var g = Bag.init(x.own())|x.run(e, g@uniq)", true)]
    [InlineData("func run<B>(self: ref/Self, e: E, b: uniq/B)|    B is Src|    W is Src|    B.(Src).Item is Num|    W.(Src).Item is Num", "|W.(Src).Item is Num", "var g = Bag.init(x.own())|x.run(e, g@uniq)", false)]
    [InlineData("func run<B>(self: ref/Self, e: E, h: uniq/B.(Src).Item)|    B is Src|    W is Src|    B.(Src).Item is W.(Src).Item", "", "var g = x.own()|x.run<Bag<W.(Src).Item>>(e, g@uniq)", true)]
    public void AProjectionOfARequirementsOwnTypeParameterIsOneWithIt(string requirement, string clauses, string call, bool owed)
    {
        const string Declared = "contract Sink<E>\n    func extend<I>(self: uniq/Self, it: I)\n        I is Src\n        I.(Src).Item is E\n" +
            "contract Sums\n    func extend<I>(self: uniq/Self, it: I)\n        I is Src\n        I.(Src).Item is Num\n" +
            "struct Bag<V>\n    Self is Src\n    associate Item is V\n    public var v: V\n    public init(v: V) => self.v = v@move\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"func own(self: ref/Self) -> W.(Src).Item|    W is Src|{requirement}", Declared, $"W is Src|X is Give<ref/Array<i32> during a, ref/i32 during b, W>{clauses}", call, "let n = g@move")));
    }

    // SPEC 15.6.4 (PLAN G3614; `f-repairs/percall/{atk7,fix7}/p`): what the declared signature of a requirement names otherwise than by an own Type parameter is fixed, also where
    // a call gives that very Type for one, written or inferred, and where the premises of the caller give it a form: it takes what the signature's other Types bring, and stands above what
    // a call chooses. What the signature names by the parameter alone stays the call's, and a place takes only where the signature lets it (`h` past a shared layer).
    // A Function part relates the names that stand in it as the comparison of a value's Type with it does (SPEC 15.3.7): an input goes in, also past a shared layer (sh1, s1, s4), a result
    // comes out, a reference too (rr1), and what may be written through goes both ways (w6, p1), which a Type proven Copy may not of itself (w8c, w8t, z11; pvu, ptu: by the places of what
    // the call gives); a Function inside it turns the sides round (nf, nfc). In several steps by a shared name, in any order (p1t, rep), or by a clause (c2k). One past a shared layer
    // alone (w8r), one whose Type in the call names no Origin (fl1), `static` (st1), and one that stands outside the Function parts where nothing is kept, or nowhere (fl1k), takes
    // nothing.
    [Theory]
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I.(Src).Item, e: E, n: Option<T>)", "", "var g = x.deep()|x.run<@I>(g@uniq, e, .None)", true)] // b8h
    [InlineData("func run<T>(self: ref/Self, p: uniq/T, h: uniq/@I.(Src).Item, e: E)", "", "var p = x.own()|var g = x.deep()|x.run(p@uniq, g@uniq, e)", true)] // b8u
    [InlineData("func run<T>(self: ref/Self, e: E, n: Option<T>) -> @I.(Src).Item", "", "let g = x.run<@I>(e, .None)", true)] // b9h
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I, e: E, n: Option<T>)", "", "var g = x.own()|x.run<@I>(g@uniq, e, .None)", true)] // sw
    [InlineData("func run<T>(self: ref/Self, h: ref/@I during u, e: E, n: Option<T>) -> ref/Array<i32> during u", "", "let p = x.own()|let g = x.run<@I>(p@ref, e, .None)", true)] // l2
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I, e: E, n: Option<T>)", "|@I is Bag<T>", "var g = x.own()|x.run<Bag<T>>(g@uniq, e, .None)", true)] // vw
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> T, e: E) -> T", "", "let g = x.run<@I>(x.own(), pick<@I, @I>, e)", true)] // w6
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> T, e: E) -> T", "", "let g = x.run<i32>(1, pick<i32, @I>, e)", false)] // w6k
    [InlineData("func run<T>(self: ref/Self, t: T, f: (@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), one<@I>, e)", false)] // w7
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T) -> @I, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), same<@I>, e)", true)] // p1
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T) -> @I, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), same<@I>, e)", false)] // w8c
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, @I) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), both<@I, @I>, e)", false)] // w8t
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, (@I) -> i32) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), both<@I, (@I) -> i32>, e)", true)] // nf
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, (@I) -> i32) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), both<@I, (@I) -> i32>, e)", false)] // nfc
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, @I) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<Bag<@I>>(Bag.init(x.own()), Bag.init(x.own()), both<Bag<@I>, @I>, e)", false)] // z11
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, ref/@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), look<@I, @I>, e)", true)] // sh1
    [InlineData("func run<T>(self: ref/Self, t: uniq/T, f: (uniq/T, ref/@I) -> (), e: E)", "", "var g = x.own()|x.run<@I>(g@uniq, lay<@I, @I>, e)", true)] // s1
    [InlineData("func run<T>(self: ref/Self, t: uniq/T, f: (uniq/T, ref/@I) -> (), e: E)", "|@I is Copy", "var g = x.own()|x.run<@I>(g@uniq, lay<@I, @I>, e)", true)] // pvu
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, ref/@I) -> (), e: E)", "|@I is Copy", "var g = x.own()|x.run(g@uniq, lay<@I, @I>, e)", true)] // ptu
    [InlineData("func run<T>(self: ref/Self, t: T, f: (ref/@I) -> T, e: E) -> T", "", "let g = x.run<@I>(x.own(), seen<@I>, e)", true)] // s4
    [InlineData("func run<T>(self: ref/Self, t: T, f: (@I, ref/T) -> ref/T, e: E) -> T", "", "let g = x.run<@I>(x.own(), back<@I, @I>, e)", true)] // rr1
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, ref/i32 during static) -> i32, k: (@I, ref/i32 during static) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), held<@I>, held<@I>, e)", false)] // st1
    [InlineData("func run<T, U>(self: ref/Self, t: T, u: T, f: (T) -> U, k: (U) -> @I, e: E) -> T", "", "let g = x.run<@I, @I>(x.own(), x.own(), same<@I>, same<@I>, e)", true)] // p1t
    [InlineData("func run<T, U>(self: ref/Self, t: T, k: (U) -> @I, f: (T) -> U, e: E) -> T", "", "let g = x.run<@I, @I>(x.own(), same<@I>, same<@I>, e)", true)] // rep
    [InlineData("func run<T>(self: ref/Self, t: T, f: (ref/T) -> @I, e: E) -> T", "", "let g = x.run<@I>(x.own(), seen<@I>, e)", false)] // w8r
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T) -> T, k: (@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), same<@I>, one<@I>, e)", false)] // n4
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> T", "", "let g = x.run<@I, i32>(x.own(), one<@I>, e)", false)] // fl1
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> T", "", "let g = x.run<@I, T>(x.own(), turn<@I, T>, e)", false)] // fl1k
    [InlineData("func run<T, V>(self: ref/Self, t: T, k: Hold<@I, V>, e: E) -> T", "", "let g = x.run<@I, i32>(x.own(), Hold.init(one<@I>), e)", false)] // fl6
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> (T, V)", "", "let g = x.run<@I, T>(x.own(), turn<@I, T>, e)", true)] // fl10
    [InlineData("func run<T, V>(self: ref/Self, t: T, v: uniq/V, f: (@I) -> V, e: E) -> T", "", "var g = t@move|x.run<@I, T>(x.own(), g@uniq, turn<@I, T>, e)", true)] // fl11
    [InlineData("func run<T, K>(self: ref/Self, t: uniq/T, f: (@I) -> K, e: E)|    T is Take<K>", "|@I is Take<T>", "var g = x.own()|x.run<@I, T>(g@uniq, turn<@I, T>, e)", true)] // c2k
    [InlineData("func run<T>(self: ref/Self, h: @I, t: uniq/T, e: E)", "", "var g = x.own()|x.run(x.own(), g@uniq, e)", true)] // j1u
    [InlineData("func run<T>(self: ref/Self, h: uniq/T.(Src).Item, e: E, n: Option<T>)|    T is Src", "", "var g = x.deep()|x.run<@I>(g@uniq, e, .None)", false)] // v2
    [InlineData("func run<T>(self: ref/Self, p: ref/@I, h: uniq/T.(Src).Item, e: E)|    T is Src", "", "let p = x.own()|var g = x.deep()|x.run<@I>(p@ref, g@uniq, e)", false)] // v2b
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, t: uniq/T, e: E)", "", "let p = x.own()|var g = x.own()|x.run<@I>(p@ref, g@uniq, e)", false)] // w1
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, t: uniq/T, e: E)|    T is Src", "", "let p = x.own()|var g = x.own()|x.run<@I>(p@ref, g@uniq, e)", false)] // w1c
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, t: T, e: E) -> T", "", "let p = x.own()|let g = x.run(p@ref, x.own(), e)", false)] // w3
    public void WhatTheDeclaredSignatureNamesIsFixedWhateverACallGives(string requirement, string clauses, string call, bool owed)
    {
        const string Item = "W.(Src).Item";
        const string Declared = "struct Bag<V>\n    Self is Src\n    associate Item is V\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc pick<A, B>(p: A, q: B) -> A => p@move\nfunc one<B>(q: B) -> i32 => 1\n" +
            "func same<B>(q: B) -> B => q@move\nfunc both<A, B>(p: A, q: B) -> i32 => 1\nfunc turn<A, B>(q: A) -> B => turn<A, B>(q@move)\nfunc seen<B>(q: ref/B) -> B => seen<B>(q)\n" +
            "func look<A, B>(p: A, q: ref/B) -> i32 => 1\nfunc lay<A, B>(p: uniq/A, q: ref/B) -> () => ()\nfunc back<A, B>(p: A, q: ref/B) -> ref/B => q\nfunc held<B>(p: B, q: ref/i32 during static) -> i32 => 1\n" +
            "struct Hold<A, B>\n    let f: (A) -> B\n    public init(f: (A) -> B) => self.f = f@move\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"W is Src|{Item} is Src|func own(self: ref/Self) -> {Item}|func deep(self: ref/Self) -> {Item}.(Src).Item|{requirement}".Replace("@I", Item, StringComparison.Ordinal),
            Declared,
            $"W is Src|{Item} is Src|X is Give<ref/Array<i32> during a, ref/i32 during b, W>{clauses.Replace("@I", Item, StringComparison.Ordinal)}",
            call.Replace("@I", Item, StringComparison.Ordinal),
            "let n = g@move")));
    }

    // SPEC 15.6.4 (PLAN G3518; `f-repairs/g3517/p`: bn, bn3, c1h, bfh): what a requirement leaves at an Origin that each call of it chooses goes on, where a generic function hands the
    // requirement on, to each Origin of the function that what leads there may lead to, one that no clause of the function names (`W.(Src).Item`) to any; and to no other. So whichever clause says it
    // stands first (`f-repairs/percall/atk5/p`: or1, or2).
    [Theory]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cv<D, @R>", "W is Cv<@R, @R>", "@R", "return x.pick(e, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cx<D, @R>", "W is Cx<@R, @R>", "@R", "return x.pick(e, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Ci<@R>", "W is Ci<@R>", "@R", "return x.pick(e, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R, f: (D) -> @R) -> @R", "", "@R", "return x.pick(e, k, f@move)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cv<D, @R>", "W is Cv<@R, @R>", "ref/i32 during c", "let n = x.pick(e, k)|return o", false)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R, f: (D) -> @R) -> i32", "", "@R", "let n = x.pick(e, k, f@move)|return k", false)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cc<D, @R>", "X is Give<ref/Array<i32> during a, T, W>|W is Cc<T, @R>", "@R", "return x.pick(e, k)", true)] // In either order.
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cc<D, @R>", "W is Cc<T, @R>|X is Give<ref/Array<i32> during a, T, W>", "@R", "return x.pick(e, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: @R) -> @R|    W is Cc<i32, @R>", "X is Give<ref/Array<i32> during a, T, W>|W is Cc<i32, @R>", "@R", "return x.pick(e, k)", false)]
    public void ARequirementThatIsHandedOnLeavesAtWhatTheFunctionChooses(string requirement, string clauses, string result, string body, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            requirement,
            Lines($"func feed<X, W, T>(x: ref/X, e: ref/Array<i32> during a, k: @R, o: ref/i32 during c, f: (@R) -> @R) -> {result}", 0, "b") + Asked(clauses) + Lines(body, 4, "b"),
            clauses,
            "let r = feed<X, W, T>(x@ref, e, k, o, f@move)",
            "let n = r@follow")));

    // SPEC 15.6.4 (`f-repairs/percall/atk3/p/{ge5,ad2,wp3}-v`): a declaration that a chain names again, at another reference, is no recursion (SPEC 8.3.3) and no limit.
    [Fact]
    public void ADeclarationThatAChainRepeatsIsWalked()
    {
        var clauses = Lines("T is Wr<i32>|T.(Wr<i32>).In is Wr<bool>|T.(Wr<i32>).In.(Wr<bool>).In is Wr<i32>", 4, "u");
        Assert.Equal(string.Empty, Records($"contract Wr<X>\n    associate In\nfunc f<T>(t: ref/T, k: ref/i32) -> bool\n{clauses}    return true\nfunc g<T>(t: ref/T, k: ref/i32) -> bool\n{clauses}    return f<T>(t, k)\n" +
            $"func mid<T>(m: uniq/Array<i32> during a, t: ref/T, w: ref/i32 during b)\n    origin a outlives b\n{clauses}    let e: ref/i32 during b = m@follow[0]@ref\n    let r = g<T>(t, e)\n" +
            "    m@follow = [1, 2, 3, 4]\n    let n = r\npublic func main() => ()\n"));
    }

    // SPEC 8.3.2, 8.6.3, 15.6.4 (PLAN G3160, G3644; `g3471/ow/ob/r7/{f,g8}-*`, `g3471/ow/rv3/p/t-{two,res,par}-or-i`, 99 for 7 before): an `or` that a requirement states gives its implementation
    // nothing, whatever each operand gives, since the record of the requirement holds nothing of it: what put keeps in the cell, or pick gives back, does not fit. Of the plain clause the record
    // has it, so the call lends m.
    [Theory]
    [InlineData("Mark", "T0", "", "ComparisonLoanConflict_Kd m = 99", "")]
    [InlineData("Mark or No", "T0", "")]
    [InlineData("No or Mark", "T0", "")]
    [InlineData("Mark or Mz", "T0", "")]
    [InlineData("K9 and (Mark or No)", "T0", "")]
    [InlineData("(K9 and Mark) or No", "T0", "")]
    [InlineData("(Mark or No) or (Mz or Nk)", "T0", "")]
    [InlineData("Nk", "T", "", "ComparisonLoanConflict_Kd m = 99", "")]
    [InlineData("Nk or No", "T", "")]
    [InlineData("Nk or Mark", "T", "")]
    [InlineData("Mark", "T0", "two callers", "ComparisonLoanConflict_Kd m = 99", "")]
    [InlineData("Mark or No", "T0", "two callers")]
    [InlineData("Mark", "T0", "a parent's requirement", "ComparisonLoanConflict_Kd m = 99", "")]
    [InlineData("Mark or No", "T0", "a parent's requirement")]
    [InlineData("Mark", "T0", "a result", "ComparisonLoanConflict_Kd m = 99", "")]
    [InlineData("Mark or No", "T0", "a result")]
    public void AnAlternativeOfARequirementGivesItsImplementationNothing(string clause, string item, string form, string late = Unfit, string early = Unfit)
    {
        var (result, generic) = (form == "a result", item == "T");
        var (member, self, body) = result ? ("pick", "ref", "return x") : ("put", "uniq", "self.y = x");
        var parent = form == "a parent's requirement" ? "Sp" : "Sk";
        var push = $"<D>(d: {self}/D, x: ref/i32 during p) -> {(result ? "D.(Sk).B" : "()")}\n    D is Sk\n    D.({parent}).E(p) is {clause}\n    ";
        var source = "contract K\n    associate Item\nstruct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
            "contract Mark\ncontract Mz\ncontract Nk\ncontract No\ncontract K8\ncontract K9\nstruct Wz<T, Y>\n    Self is Mark when Y is K\n    Self is Mz when Y is K\n    Self is Nk when T is K8, Y is K\n    Self is K9\n    public let t: Option<T>\n    public let y: Option<Y>\n" +
            $"struct T0\n    public let n: i32\nstruct T8\n    Self is K8\n    public let n: i32\ncontract {parent}\n    associate E(step)\n{(result ? "    associate B\n" : string.Empty)}    func {member}(self: {self}/Self, x: ref/i32 during p) -> {(result ? "Self.B" : "()")}\n        Self.E(p) is {clause}\n" +
            $"{(parent == "Sp" ? "contract Sk: Sp\n" : string.Empty)}struct Cell{(generic ? "<T>" : string.Empty)} {{b}}\n    Self is Sk\n    associate {parent}.E(step) is Wz<{item}, S{{v}}>\n        origin v.a == step\n        origin v.b == b\n{(result ? "    associate Sk.B is ref/i32 during b\n" : string.Empty)}" +
            $"    public var y: ref/i32 during b\n    public init(y: ref/i32 during b) => self.y = y\n    public func {member}(self: {self}/Self, x: ref/i32 during p) -> {(result ? "ref/i32 during b" : "()")}\n        origin p outlives b\n        {body}\n" +
            $"func push{push}{(result ? "return " : string.Empty)}d.{member}(x)\n{(form == "two callers" ? $"func relay{push}push(d, x)\n" : string.Empty)}func use() -> i32\n    let k = 5\n    var m = 7\n    var c = Cell{(generic ? "<T8>" : string.Empty)}.init(k@ref)\n" +
            $"    {(result ? "let r = " : string.Empty)}{(form == "two callers" ? "relay" : "push")}(c@{self}, m@ref)\n";
        var kept = result ? "r@follow" : "c.y@follow";
        Assert.Equal((late, early), (Records($"{source}    m = 99\n    return {kept}\npublic func main() => ()\n"), Records($"{source}    let n = {kept}\n    m = 99\n    return n\npublic func main() => ()\n")));
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3192; `q1570/c5/pr`, 91 for 7 before): what a call hands at a projection of a known Self stands where the associated
    // Type of the conformance that the call proves says, also where the reference that the projection names carries Origins: `F.(Cn<G>).Pl` is Im's G, so
    // what comes at G is in x. Where Pl is H, another slot of the subject, x holds nothing of c.
    [Theory]
    [InlineData("func hop<F, G>(f: ref/F, p: uniq/(F.(Cn<G>).Pl) during u, g: G)\n    F is Cn<G>\n    f.push(p, g@move)", "hop(f@ref, x@uniq, c@follow[0]@ref)", true)]
    [InlineData("func hop<F, G>(f: ref/F, p: uniq/(F.(Cn<G>).Pl) during u, g: G)\n    F is Cn<G>\n    f.push(p, g@move)", "hop(f@ref, x@uniq, c@follow[0]@ref)", false)]
    [InlineData("func res<F, G>(f: ref/F, g: G) -> F.(Cn<G>).Pl\n    F is Cn<G>\n    return f.mk(g@move)", "x = res(f@ref, c@follow[0]@ref)", true)]
    [InlineData("func res<F, G>(f: ref/F, g: G) -> F.(Cn<G>).Pl\n    F is Cn<G>\n    return f.mk(g@move)", "x = res(f@ref, c@follow[0]@ref)", false)]
    [InlineData("func res<F, G>(f: ref/F, g: G) -> (F.(Cn<G>).Pl, i32)\n    F is Cn<G>\n    return (f.mk(g@move), 1)", "x = res(f@ref, c@follow[0]@ref).0", true)]
    [InlineData("func rel<F, G, B>(f: ref/F, g: G, s: uniq/B)\n    F is Ho<G, B>\n    s@follow = F.un(F.mk(g@move))", "rel(f@ref, c@follow[0]@ref, x@uniq)", true)]
    public void AProjectionOfAKnownSelfStandsWhereItsConformanceSays(string callee, string call, bool same)
    {
        var (bound, from) = same ? ("G", "w") : ("H", "q");
        var source = "contract Cn<G>\n    associate Pl\n    func push(self: ref/Self, p: uniq/(Self.Pl) during q, g: G)\n    func mk(self: ref/Self, g: G) -> Self.Pl\n" +
            "contract Ho<G, B>\n    associate W\n    func mk(g: G) -> Self.W\n    func un(w: Self.W) -> B\n" +
            $"struct Im<G, H>\n    Self is Cn<G>\n    associate Pl is {bound}\n    public init() => ()\n    public func push(self: ref/Self, p: uniq/{bound} during q, g: G) => {(same ? "p@follow = g@move" : "()")}\n" +
            $"    public func mk(self: ref/Self, g: G) -> {bound} => {(same ? "g@move" : "$abort(\"none\")")}\n" +
            "struct Id<G, H>\n    Self is Ho<G, G>\n    associate Ho<G, G>.W is G\n    public init() => ()\n    public func mk(g: G) -> G => g@move\n    public func un(w: G) -> G => w@move\n" +
            $"{callee}\nfunc k(c: uniq/Array<i32> during {from}, o: ref/i32 during w) -> i32\n    var x: ref/i32 during w = o\n" +
            $"    let f = {(callee.Contains("Ho<", StringComparison.Ordinal) ? "Id" : "Im")}<ref/i32 during {from}, ref/i32 during w>.init()\n    {call}\n";
        Assert.Equal(same ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return x@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = x@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3394; `f-repairs/origrel/fam`, 7 for 41 before): so it does where the declaration of the known Self states `origin` relations, which
    // no scope of the contract's instance proves: a Loan at b reaches what `T.Out` holds at b, one at a reaches it where a outlives b, and one at b none at a.
    [Theory]
    [InlineData("a outlives b", "b", "P.init(y, z)", "via(t@ref)", true)]
    [InlineData("a outlives b", "b", "P.init(z, y)", "via(t@ref)", true)]
    [InlineData("a outlives b", "a", "P.init(z, y)", "via(t@ref)", false)]
    [InlineData("a == (b and c)", "b", "P.init(z, y)", "via(t@ref)", true)]
    [InlineData("a outlives b", "b", "P.init(y, z)", "two(t@ref)", true)]
    [InlineData("a outlives b", "b", "[P.init(y, z)]", "item(t@ref)", true)]
    [InlineData("a outlives b", "b", "W.init(P.init(y, z))", "via(t@ref)", true)]
    public void AProjectionOfAKnownSelfWithOriginRelationsStandsWhereItsConformanceSays(string relation, string named, string value, string call, bool owed)
    {
        var (third, slot) = relation.Contains('c', StringComparison.Ordinal) ? (", c", ", v: ref/i32 during c") : (string.Empty, string.Empty);
        value = third.Length == 0 ? value : value.Replace(")", ", z)", StringComparison.Ordinal);
        var source = $"contract Get\n    associate Out\n    func get(self: ref/Self) -> Self.Out\nstruct P {{a, b{third}}}\n    origin {relation}\n    Self is Get\n    associate Out is ref/i32 during {named}\n" +
            $"    public let u: ref/i32 during a\n    public let w: ref/i32 during b\n{(third.Length == 0 ? string.Empty : "    public let v: ref/i32 during c\n")}    public init(u: ref/i32 during a, w: ref/i32 during b{slot})\n        self.u = u\n        self.w = w\n" +
            (third.Length == 0 ? string.Empty : "        self.v = v\n") + $"    public func get(self: ref/Self) -> ref/i32 during {named} => self.{(named == "a" ? "u" : "w")}\n" +
            "struct W<X>\n    X is Get\n    Self is Get\n    associate Out is X.Out\n    public let x: X\n    public init(x: X) => self.x = x@move\n    public func get(self: ref/Self) -> X.Out => self.x.get()\n" +
            "func via<T>(t: ref/T) -> T.Out\n    T is Get\n    return t.get()\nfunc two<U>(t: ref/U) -> U.Out\n    U is Get\n    return via(t)\nfunc item<T>(t: ref/Array<T>) -> T.Out\n    T is Get\n    return t[0].get()\n" +
            $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    var r = z\n    let y = c@follow[0]@ref\n    let t = {value}\n    r = {call}\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.2.3, 15.6.1, 15.6.4 (PLAN G3394; `f-repairs/origrel/rv/p`): and where a condition of its path, in the Type's Constraints or behind `when`, names an Origin of the Type in an
    // identity, which the contract's instance does not prove with an Origin of its own for each of the caller's regions: the call has proven it. `mk` gives t's argument such a region.
    [Theory]
    [InlineData("T is Ph during a", "ref/i32 during a", "y, z, mk(y)", true)]
    [InlineData("T is Ph during a", "ref/i32 during a", "z, y, mk(z)", false)] // The Loan is at b, which the result does not name.
    [InlineData("T is Tag, T.(Tag).K is ref/i32 during a", "T.(Tag).K", "y, z, mk(y)", true)]
    [InlineData("T is (ref/i32 during a) -> ()", "ref/i32 during a", "y, z, fn(y)", true)]
    public void AProjectionOfAKnownSelfStandsWhereAnIdentityOfItsPathSays(string conditions, string named, string value, bool owed)
    {
        foreach (var when in new[] { false, true })
        {
            var indent = when ? "        " : "    ";
            var path = (when ? $"    Self is Get when {conditions}\n" : $"    {conditions.Replace(", ", "\n    ", StringComparison.Ordinal)}\n    Self is Get\n") +
                $"{indent}associate Out is {named}\n{indent}public func get(self: ref/Self) -> {named} => self.u\n";
            var source = "contract Get\n    associate Out\n    func get(self: ref/Self) -> Self.Out\ncontract Tag\n    associate K\nstruct Ph {o}\n    Self is Tag\n    associate K is ref/i32 during o\n    public init() => ()\n" +
                "func mk(x: ref/i32 during o) -> Ph during o => Ph.init()\nfunc nop(x: ref/i32) => ()\nfunc fn(x: ref/i32 during o) -> ((ref/i32 during o) -> ()) => nop\n" +
                TwoOrigins + path + "func via<T>(t: ref/T) -> T.Out\n    T is Get\n    return t.get()\n" +
                $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    var r = z\n    let y = c@follow[0]@ref\n    let t = P.init({value})\n    r = via(t@ref)\n";
            Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
            Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
        }
    }

    // SPEC 8.9.2 (PLAN G3394): of two paths, the ones that the scope of the use does not refute say what `T.Out` holds, in either order: here the first one, by the argument's Type or by the
    // caller's own premise, or both with one Function Type, which each path writes with its own Origins.
    [Theory]
    [InlineData("T is Ph during a", "ref/i32 during a", "T is (Ph during b, i32)", "ref/i32 during b", "mk(y)")]
    [InlineData("T is Tag, T.(Tag).K is i32", "ref/i32 during a", "T is Tag, T.(Tag).K is string", "ref/i32 during b", "x@move")]
    [InlineData("T is Copy", "(ref/i32 during a, (ref/i32) -> bool)", "T is i32", "(ref/i32 during a, (ref/i32) -> bool)", "1")]
    public void AProjectionOfAKnownSelfIsWhatThePathsOfTheUseGive(string first, string one, string second, string other, string argument)
    {
        foreach (var swapped in new[] { false, true })
        {
            var (a, b) = ($"    Self is C1 when {first}\n        associate Get.Out is {one}\n", $"    Self is C2 when {second}\n        associate Get.Out is {other}\n");
            var source = "contract Get\n    associate Out\ncontract C1: Get\ncontract C2: Get\ncontract Tag\n    associate K\nstruct Ph {o}\n    public init() => ()\nfunc mk(x: ref/i32 during o) -> Ph during o => Ph.init()\n" +
                TwoOrigins.Replace("{a, b}\n", "{a, b}\n    origin a outlives b\n", StringComparison.Ordinal) + (swapped ? b + a : a + b) + "func give<T>(t: ref/T) -> Option<T.(Get).Out>\n    T is C1\n    return .None\nfunc use<V>(v: V) -> i32 => 1\n" +
                $"func k<X>(c: uniq/Array<i32>, z: ref/i32, x: X) -> i32\n    X is Copy\n    X is Tag\n    X.(Tag).K is i32\n    let y = c@follow[0]@ref\n    let t = P.init(y, z, {argument})\n    let r = give(t@ref)\n";
            Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return use(r@move)\npublic func main() => ()\n"));
            Assert.Equal(string.Empty, Records(source + "    let n = use(r@move)\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
        }
    }

    // The leaks of PLAN G3394, 7 for 41 at O0 and O2 before: each reads an element of an Array that a block destroyed, by a projection of a known Self that its declaration's own statement gives.
    [Fact]
    public void WhatAKnownSelfGivesOutlivesNoLender()
    {
        (string Made, string Leaks, string Keeps)[] rows =
        [
            ("let t = Rel.init(a[1]@ref, p)\n        r = via(t@ref)", string.Empty, "r = p"),
            ("let x = a[1]@ref\n        let t = Idn.init(x, mk(x))\n        r = via(t@ref)", string.Empty, "r = p"),
            ("let x = a[1]@ref\n        let t = Idn.init(x, mk(x))\n        into(t@ref, r@uniq)", string.Empty, "r = p"),
            ("var s: Array<ref/i32> = [a[2]@ref]\n        let t = build(a[1]@ref, s@uniq)\n        r = via(t@ref)", string.Empty, "r = p"),
            ("let t = sink(p, q@uniq)", "add(t@move, a[1]@ref)", "add(t@move, p)"),
        ];
        string Program(int leaking) => KnownSelves + string.Concat(rows.Select((row, i) =>
            $"func f{i}(p: ref/i32) -> i32\n    var r = p\n    var q: Array<ref/i32> = [p]\n    if p@follow > 0\n        let a: Array<i32> = [1001, 1002, 1003, 1004]\n        {row.Made}\n        {(i == leaking ? row.Leaks : row.Keeps)}\n" +
            $"    let b: Array<i32> = [7, 7, 7, 7]\n    return {(i == 4 ? "q[1]" : "r")}@follow\n")) +
            "public func main()\n    let p: i32 = 41\n" + string.Concat(rows.Select((_, i) => $"    Console.writeLine(\"\\(f{i}(p@ref))\")\n"));
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Equal("ComparisonLoanConflict_Kd let a: Array<i32> = [1001, 1002, 1003, 1004]", Records(Program(i)));
        }

        ScalarEmissionTest.EmitFixture("KnownSelfProjections", Program(-1), string.Concat(Enumerable.Repeat("41\n", rows.Length)));
    }

    // The same (SPEC 8.6.1, 8.8.2, 8.8.3, 8.9.2) where S{t}, S{u} and S{e} are Mix<.., ..> at `ends`, X, Y and what D holds, and g states
    // `stated`: give's r may hold c's Loan where each clause names A and B itself, whether give names Tg or its child C0. D is Ng<A> by the
    // clause of In8 or In9 whose reference it is, never by one at another Origin, which is another conformance; and a condition that only a
    // use proves (In7 is Np where T is Owned, w being static) adds nothing beside C1, which owes `p outlives r`. PLAN G2923: one put serves
    // both clauses and is checked under each, so it has what each proves by itself: nothing of `a outlives c` and `c outlives b`; `a
    // outlives b` where one gives it through c and the other at once; and always what the Type's own Constraint, before the `;`, gives. What evidence relates
    // at other places of a Type argument, which are at A's and B's Origins in the caller alone, is no premise of a body of put (15.6.4): it stores no x by it.
    [Theory]
    [InlineData("Tg", "X is Mix<A, B>|Y is Mix<A, B>, D is Copy", "i32", "p q p q", "p q", true)]
    [InlineData("C0", "X is Mix<A, B>|Y is Mix<A, B>, D is Copy", "i32", "p q p q", "p q", true)]
    [InlineData("Tg", "X is Mix<A, B>", "i32", "p q r q", "p q", true)]
    [InlineData("Tg", "D is Ng<A>", "In8<S{e}, ref/i32 during p, ref/i32 during q, ref/i32 during q>", "p r p q p q", "p q", false)] // q as In8's H, not as B
    [InlineData("Tg", "D is Ng<A>", "In8<S{e}, ref/i32 during p, ref/i32 during q, ref/i32 during r>", "p r p q p r", "p r", false)] // refused before
    [InlineData("Tg", "D is Ng<A>", "In9<S{e}, ref/i32 during p, ref/i32 during q, ref/i32 during r>", "p r p q p r", "p r", false)] // refused before
    [InlineData("Tg", "D is Np, D is Sealed, Y is Mix<A, B>", "In7<i32>", "p r p q", "p q", true)]
    [InlineData("Tg", "D is Np, D is Sealed, Y is Mix<A, B>|X is Mix<A, C>", "In7<ref/i32 during w>", "p r p q", "p r", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, D is Copy|Y is Mix<C, B>, D is Copy", "i32", "p r r q", "p r r q", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, D is Copy|Y is Mix<C, B>, D is Copy", "i32", "p r r q", "p r", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, Y is Mix<C, B>, D is Sealed|D is Mix<A, B>, D is Sealed", "S{e}", "p r r q p q", "p r r q", true)]
    [InlineData("Tg", "Y is Mix<A, B>;X is Mix<A, C>, D is Copy", "i32", "p r p q", "p r p q", true)] // accepted before
    [InlineData("Tg", "Y is Mix<A, B>;X is Mix<A, C>, D is Copy|D is Copy, D is Owned", "i32", "p r p q", "p r p q", true)] // accepted before
    public void AHandedRequirementOwesWhatThePathsOfItsConformanceGive(string callee, string paths, string d, string ends, string stated, bool owed)
    {
        var own = paths.IndexOf(';') + 1;
        string[] whens = paths[own..].Split('|');
        foreach (var order in whens.Length == 1 ? new[] { new[] { 0 } } : [[0, 1], [1, 0]])
        {
            static string Origins(string pairs, Func<int, string, string, string> clause) => string.Concat(pairs.Split(' ').Chunk(2).Select((x, i) => clause(i, x[0], x[1])));
            var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract C0<A, B>: Tg<A, B>\ncontract C1<A, B>: Tg<A, B>\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
                "contract Np\ncontract N1: Np\ncontract Ng<A>\ncontract G1<A>: Ng<A>\ncontract G2<A>: Ng<A>\nstruct In7<T>\n    Self is N1 when T is Owned\n    public let n: i32\n" +
                "struct In8<T, E, F, H>\n    Self is G1<E> when T is Mix<E, H>\n    Self is G2<F>\n    public let n: i32\nstruct In9<T, E, F, H>\n    Self is G2<F>\n    Self is G1<E> when T is Mix<E, H>\n    public let n: i32\n" +
                "struct S {a, b}\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
                "struct Wr<X, Y, A, B, C, D>\n" + (own == 0 ? string.Empty : $"    {paths[..(own - 1)]}\n") + string.Concat(order.Select(i => $"    Self is C{i}<A, B> when {whens[i]}\n")) + "    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                $"func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is {callee}<P, Q>\n    h.put(o@move, x@move)\n" +
                $"func g(s: ref/Wr<S{{t}}, S{{u}}, ref/i32 during p, ref/i32 during q, ref/i32 during r, {d}>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n" +
                Origins(ends, static (i, a, b) => $"    origin {"tue"[i]}.a == {a}\n    origin {"tue"[i]}.b == {b}\n") + Origins(stated, static (_, a, b) => $"    origin {a} outlives {b}\n") +
                "    var r0: ref/i32 during q = m\n    give(s, r0@uniq, c@follow@ref)\n";
            Assert.Equal((order[0], owed ? "ComparisonLoanConflict_Kd c@follow = 5" : string.Empty), (order[0], Records(source + "    c@follow = 5\n    return r0@follow\npublic func main() => ()\n")));
            Assert.Equal((order[0], string.Empty), (order[0], Records(source + "    let n = r0@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n")));
        }
    }

    // SPEC 8.3.3, 8.9.2 (PLAN G2677): the supply of Bo's Dq grows at each level behind K1, `X is Sealed`, whose path ends by no reading; met
    // again within itself at a larger Type it rests, as in a use. K2, which owes what S{t} does, `a outlives` C, is the evidence. It relates A with C; with B, which
    // only the call makes C's Type, a clause that writes both does (SPEC 15.6.4; PLAN G3471).
    [Theory]
    [InlineData("r", "", "")] // the memory limit before
    [InlineData("q", "", "")]
    [InlineData("q", ", Y is Mix<A, B>", "ComparisonLoanConflict_Kd c@follow = 5")]
    public void ASupplyThatGrowsBesideAPathThatOwesRests(string r, string named, string expected)
        => Assert.Equal(expected, Records("contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract K\ncontract K1: K\ncontract K2: K\ncontract Dq<E>\n    E is K\n" +
            "struct S {a, b}\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "struct G<X, Y, A, C>\n    Y is Mix<A, C>\n    Self is K2 when Y is Mix<A, C>\n    Self is K1 when X is Dq<G<Bo<X, Y, A, C>, Y, A, C>>, X is Sealed\n    public let n: i32\n" +
            "struct Bo<T, Y, A, C>\n    Y is Mix<A, C>\n    Self is Dq<G<Bo<Bo<T, Y, A, C>, Y, A, C>, Y, A, C>>\n    public let n: i32\n" +
            $"struct Wr<X, Y, A, B, C, D>\n    Y is Mix<A, C>\n    Self is Tg<A, B> when D is Copy, X is Dq<G<Bo<X, Y, A, C>, Y, A, C>>{named}\n    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
            $"func g(s: ref/Wr<Bo<i32, S{{t}}, ref/i32 during p, ref/i32 during {r}>, S{{u}}, ref/i32 during p, ref/i32 during q, ref/i32 during {r}, i32>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n" +
            $"    origin t.a == p\n    origin t.b == {r}\n    origin u.a == p\n    origin u.b == {r}\n    origin p outlives {r}\n    var r0: ref/i32 during q = m\n    give(s, r0@uniq, c@follow@ref)\n    c@follow = 5\n    return r0@follow\npublic func main() => ()\n"));

    // The same (SPEC 8.6.1, 8.6.2) at the handed requirement's own Self: a conformance inherited from a generic base owes what the base's
    // does, and of two that differ by Origins alone (Z) give reads the one its reference names, whichever clause it is, by which put may
    // store x: by X is Mix of either clause, or of the Type itself.
    [Theory]
    [InlineData("open struct Bs<X, A, B, Y, Z>\n    Self is Tz<A, B, Y> when X is Mix<A, B>\n        public func put(self: ref/Self, o: uniq/B, x: A) => ()\n    public let v: X\nstruct Wr<X, A, B, Y, Z>: Bs<X, A, B, Y, Z>\n    public let n: i32\n", "ref/i32 during p")]
    [InlineData("struct Wr<X, A, B, Y, Z>\n    Self is Ca<A, B, Y> when X is Mix<A, B>\n    Self is Cb<A, B, Z> when X is Mx3<A, B>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A)\n        X is Mix<A, B>\n        ()\n", "ref/i32 during p")]
    [InlineData("struct Wr<X, A, B, Y, Z>\n    Self is Ca<A, B, Y> when X is Mix<A, B>\n    Self is Cb<A, B, Z> when X is Mx3<A, B>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A)\n        X is Mix<A, B>\n        ()\n", "ref/i32 during q")]
    [InlineData("struct Wr<X, A, B, Y, Z>\n    X is Mix<A, B>\n    Self is Ca<A, B, Y>\n    Self is Cb<A, B, Z>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n", "ref/i32 during p")]
    public void AHandedRequirementReadsEachConformanceOfItsSelf(string wr, string z)
    {
        var source = "contract Tz<A, B, Z>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Ca<A, B, Z>: Tz<A, B, Z>\ncontract Cb<A, B, Z>: Tz<A, B, Z>\ncontract Mark\ncontract Mk<A>\n" +
            "contract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Mx3<A, B>: Mix<A, B>\n" + wr +
            "struct S {a, b}\n    Self is Mark\n    Self is Mk<ref/i32 during a>\n    Self is Mx3<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "func give<V, P, Q, Z>(h: ref/V, o: uniq/Q, x: P, z: ref/Z)\n    V is Tz<P, Q, Z>\n    h.put(o@move, x@move)\n" +
            $"func g(s: ref/Wr<S{{t}}, ref/i32 during p, ref/i32 during q, ref/i32 during p, ref/i32 during q>, m: ref/i32 during q, z: ref/({z}), c: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n" +
            "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow@ref, z)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = 5", Records(source + "    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.4.3, 8.6.1, 15.6.4 (PLAN G2677): Kn<Z> entails Mark<ref/Self during static, Z>, whose reference needs `a outlives static`. Where via
    // states that (N is Mark, N is Owned), what it gives may keep b's Loan, also where Kz entails Mark with a reference that is another Type, or
    // the same but for its Origins; where it states N is Kn alone, a read before the write is accepted.
    [Theory]
    [InlineData("", "i32")]
    [InlineData("    Self is Kz<Z>\n", "i32")]
    [InlineData("    Self is Kz<Z>\n", "ref/i32 during w")]
    public void AnAncestorIsReadAtEachReferenceThatEntailsIt(string clause, string z)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records(Via("    N is Mark<ref/N during static, Z>\n", "n.get(.None)") + "    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records(Via("    N is Owned\n", "n.get(.None)") + "    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));
        // These three owe the conflict too: a Loan in `static` is live to the end of the body (SPEC 15.6). Kept as the build has it, PLAN G3202; no
        // caller in safe code (SPEC 15.2.3).
        foreach (var source in new[] { Via("    N is Mark<ref/N during static, Z>\n", "n.get(.None)"), Via("    N is Owned\n", "n.get(.None)"), Via(string.Empty, "n.tag(k)") })
        {
            Assert.Equal(string.Empty, Records(source + "    let l = r@follow\n    y@follow = 91\n    return l\npublic func main() => ()\n"));
        }

        string Via(string stated, string gives)
            => "contract Mark<E, Z>\n    func get(self: ref/Self, e: Option<E>) -> ref/i32 during static\ncontract Kn<Z>: Mark<ref/Self during static, Z>\n    func tag(self: ref/Self, k: ref/i32 during static) -> ref/i32 during static\ncontract Kz<Z>: Mark<ref/Self during static, Z>\n" +
                "struct KK<Y, Z> {a}\n    Self is Kn<Y>\n" + clause + "    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func tag(self: ref/Self, k: ref/i32 during static) -> ref/i32 during static => k\n" +
                "    public func get(self: ref/Self, e: Option<ref/Self during static>) -> ref/i32 during a => self.v\n" +
                $"func via<N, Z>(n: ref/N, z: Option<Z>, k: ref/i32 during static) -> ref/i32 during static\n    N is Kn<Z>\n{stated}    return {gives}\n" +
                $"func g(n: ref/i32 during v, m: ref/({z}), k: ref/i32 during static, y: uniq/i32 during v) -> i32\n    origin v outlives static\n" + (z.Contains('w', StringComparison.Ordinal) ? "    origin w outlives static\n" : string.Empty) +
                $"    let b = KK<ref/i32 during v, {z}>.init(y@follow@ref)\n    let r = via(b@ref, Option<ref/i32 during v>.None, k)\n";
    }

    // SPEC 8.9.2 (PLAN G2677): evidence that is asked behind a path, dropped with it (C0, by the Copy of an Array) and asked again further
    // down (E by F2 and F) is judged like any other: Mark frees it, so give keeps nothing.
    [Fact]
    public void EvidenceAskedAgainBehindAnotherPathIsJudged()
        => Assert.Equal(string.Empty, Records("contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract C0<A, B>: Tg<A, B>\ncontract C1<A, B>: Tg<A, B>\ncontract C2<A, B>: Tg<A, B>\ncontract Mark\ncontract Mk<A>\ncontract Mix<A, B>\n" +
            "    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Mx2<A, B>\n    associate W2\n    func mk2(self: ref/Self) -> Self.W2\ncontract Np\ncontract N1: Np\ncontract N2: Np\n" +
            "contract Nb\ncontract B1: Nb\ncontract B2: Nb\ncontract Nc\ncontract Q0\nstruct E<T, A, B, K>\n    Self is N1 when T is Mix<A, B>, K is Copy\n    Self is N2 when T is Mark\n" +
            "    public let t: T\nstruct E1<T, A, B, K>\n    Self is N1 when T is Mix<A, B>, K is Copy\n    public let t: T\nstruct E2<T, A, B, K>\n    Self is B1 when T is Mix<A, B>, K is Copy\n    Self is B2 when T is Mark\n    public let t: T\n" +
            "struct G<T>\n    Self is Q0 when T is Copy\n    public let t: T\nstruct F<T>\n    Self is Nc when T is Np\n    public let t: T\nstruct F2<T>\n    Self is Nc when T is Nc\n" +
            "    public let t: T\nstruct Wr<X, A, B, D0, D1, D2, D3>\n    Self is C0<A, B> when D0 is Np, D1 is Q0\n    Self is C1<A, B> when D2 is Nb, D3 is Nc\n    public let v: X\n    public let e0: D0\n    public let e1: D1\n    public let e2: D2\n" +
            "    public let e3: D3\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\nstruct S {a, b}\n    Self is Mark\n    Self is Mk<ref/i32 during a>\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    Self is Mx2<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n" +
            "    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func mk2(self: ref/Self) -> Option<ref/(ref/i32 during b) during a> => .None\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/Wr<S{t}, ref/i32 during p, ref/i32 during q, E<S{u0}, ref/i32 during p, ref/i32 during q, i32>, G<Array<i32>>, E2<S{u1}, ref/i32 during p, ref/i32 during q, i32>, F2<F<E<S{u2}, ref/i32 during p, ref/i32 during q, i32>>>>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n    origin t.a == p\n" +
            "    origin t.b == q\n    origin u0.a == p\n    origin u0.b == q\n    origin u1.a == p\n    origin u1.b == q\n    origin u2.a == p\n    origin u2.b == q\n    origin p outlives q\n" +
            "    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow@ref)\n    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));

    // SPEC 8.9.2, 8.3.3 (PLAN G2677): the key's evidence reads the conditions of each path once per Type (EvidencePathWork): V0 to Vn are
    // each K where X is D1 and D2 of the next, V0 again after Vn, else where S is Mark, which owes nothing, or Mw, which owes `a outlives b` of S's
    // own Origins, no relation of A and B (15.6.4): no body of put stores x by it.
    // What the paths of each prove is compared as often (EvidenceCloseWork; PLAN G2923).
    [Theory]
    [InlineData("Mark", "")]
    [InlineData("Mw", "")]
    public void AKeysEvidenceIsLinearInItsPaths(string by, string expected)
    {
        foreach (var n in new[] { 6, 12, 24 })
        {
            string Each(Func<int, string> form) => string.Concat(Enumerable.Range(0, n + 1).Select(form));
            var source = "contract Mark\ncontract Mw\n    associate W\n    func mw(self: ref/Self) -> Self.W\ncontract K\ncontract K1: K\ncontract K2: K\ncontract D1<E>\n    E is K\ncontract D2<E>\n    E is K\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\n" +
                Each(i => $"struct V{i}<X>\n    Self is K1 when X is D1<V{(i + 1) % (n + 1)}<X>>, X is D2<V{(i + 1) % (n + 1)}<X>>\n    Self is K2 when X is {by}\n    public let x: X\n") +
                "struct S {a, b}\n    Self is Mark\n    Self is Mw\n" + Each(i => $"    Self is D1<V{i}<S{{v{i}}}>>\n    Self is D2<V{i}<S{{w{i}}}>>\n") + Each(i => $"    origin v{i}.a == a\n    origin v{i}.b == b\n    origin w{i}.a == a\n    origin w{i}.b == b\n") +
                "    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mw(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
                "struct Wr<X, A, B>\n    Self is Tg<A, B> when X is D1<V0<X>>\n        public func put(self: ref/Self, o: uniq/B, x: A) => ()\n    public let x: X\n" +
                "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
                "func g(s: ref/Wr<S{t}, ref/i32 during p, ref/i32 during q>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, c@follow@ref)\n" +
                "    c@follow = 5\n    return r@follow\npublic func main() => ()\n";
            var c = MirBuildTest.Compile(source);
            var (use, compared) = (c.Binding.EvidencePathWork, c.Binding.EvidenceCloseWork);
            new Stratum(c.Types).Run(c.BuildMir());
            var (work, closes) = (c.Binding.EvidencePathWork - use, c.Binding.EvidenceCloseWork - compared);
            output.WriteLine($"{by}, n {n}: {use} paths read by the uses, {work} by the keys, {closes} closures");
            Assert.InRange(work, 1, 24 * n);
            if (by == "Mw")
            {
                // Each of the 2 (n + 1) columns, five paths a reading, is read once to find the circle, and with each of them held in turn all are read once (PLAN G2676, G3021); two more
                // are read outside it. Before any is held, each column is read once more for what it owes whatever the circle publishes (PLAN G3186); no row stands so, and none is read
                // again. The one use in a body reads once more each path that the evidence rests on, for what it supplies (SPEC 15.8.2; PLAN G3151): two of each Vi,
                // the 2n + 1 of S beside the use's own, and that to Mw.
                Assert.Equal((20 * (n + 1) * (n + 1)) + (24 * (n + 1)) + 2, use);
            }
            else
            {
                Assert.InRange(use, 1, 20 * (n + 1) * (n + 1));
            }

            Assert.InRange(closes, 0, 48 * n);
            if (n == 6)
            {
                Assert.Equal(expected, Records(source));
            }
        }
    }

    // SPEC 8.6.1, 15.6.4 (PLAN G2923): n paths of one conformance, each owing one of two relations, are compared in work linear in n
    // (EvidenceCloseWork), and what none but some prove is owed by no use.
    [Fact]
    public void ThePathsOfOneConformanceAreComparedInLinearWork()
    {
        foreach (var n in new[] { 6, 12, 24 })
        {
            string Each(Func<int, string> form) => string.Concat(Enumerable.Range(0, n).Select(form));
            var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\n" + Each(static i => $"contract C{i}<A, B>: Tg<A, B>\n") + "contract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
                "struct S {a, b}\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
                "struct Wr<X, Y, A, B, C, D>\n" + Each(static i => $"    Self is C{i}<A, B> when {(i % 2 == 0 ? "X is Mix<A, C>" : "Y is Mix<C, B>")}, D is Copy\n") + "    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
                "func g(s: ref/Wr<S{t}, S{u}, ref/i32 during p, ref/i32 during q, ref/i32 during r, i32>, m: ref/i32 during q, c: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == r\n    origin u.a == r\n    origin u.b == q\n    origin p outlives r\n    origin r outlives q\n" +
                "    var o: ref/i32 during q = m\n    give(s, o@uniq, c@follow@ref)\n    c@follow = 5\n    return o@follow\npublic func main() => ()\n";
            var c = MirBuildTest.Compile(source);
            var compared = c.Binding.EvidenceCloseWork;
            new Stratum(c.Types).Run(c.BuildMir());
            var closes = c.Binding.EvidenceCloseWork - compared;
            output.WriteLine($"n {n}: {closes} closures");
            Assert.InRange(closes, 1, 24 * n);
            Assert.Equal(string.Empty, Records(source));
        }
    }

    // SPEC 8.8.3, 8.9.2, 15.6.4 (PLAN G2242 (7)): the handing contract's `V is Tg` proves Tg's ancestor PB by the path that Tg's own clause
    // entails, so what another clause on PB needs (`W is K` at S{u}, whose conformance has u.a outlive u.b) is no premise of the record, and r
    // keeps nothing of y; needed by the clause on Tg itself, the call owes it, unproven here. r may hold y's where that clause relates W with both (`W is KM<.., ..>`; PLAN G3471).
    [Theory]
    [InlineData("    E is K2\n    Self is Tg<E.(K2).A, E.(K2).B>\n    public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n    Self is PB when W is K\n", "")] // ret-uncond-v
    [InlineData("    Self is Tg<E.(K2).A, E.(K2).B> when E is K2\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n    Self is PB when W is K\n", "")] // ret-pardirect-v
    [InlineData("    Self is Tg<E.(K2).A, E.(K2).B> when W is K, E is K2\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n", "UnprovenOriginRelation_Kd give(s, r@uniq, y@follow@ref)")] // ret-when-i
    [InlineData("    Self is Tg<E.(K2).A, E.(K2).B> when E is K2, W is KM<E.(K2).A, E.(K2).B>\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n", "UnprovenOriginRelation_Kd give(s, r@uniq, y@follow@ref); ComparisonLoanConflict_Kd y@follow = 5")]
    public void AnAncestorIsProvenByTheChildsOwnPath(string conformance, string expected)
        => Assert.Equal(expected, Records("contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\ncontract KM<A, B>\n    associate M\n    func mm(self: ref/Self) -> Self.M\n" +
            "contract K2\n    associate A\n    associate B\n    func ka(self: ref/Self) -> Self.A\n    func kb(self: ref/Self) -> Self.B\n" +
            "contract PB\ncontract Tg<A, B> : PB\n    func put(self: ref/Self, o: uniq/B, x: A)\n" +
            "struct S {a, b}\n    Self is K\n    Self is K2\n    Self is KM<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n" +
            "    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" +
            "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func mm(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "    public func ka(self: ref/Self) -> ref/i32 during a => self.v\n    public func kb(self: ref/Self) -> ref/i32 during b => self.w\n" +
            "struct Wr<W, E> {w}\n    public let v: ref/(Option<W>, Option<E>) during w\n    public init(v: ref/(Option<W>, Option<E>) during w) => self.v = v\n" + conformance +
            "func give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\n" +
            "func g(s: ref/Wr<S{u}, S{z}>, m: ref/i32 during w, y: uniq/i32 during v) -> i32\n    origin u.a == v\n    origin u.b == w\n    origin z.a == v\n    origin z.b == w\n" +
            "    var r: ref/i32 during w = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return r@follow\npublic func main() => ()\n"));

    // The same where another clause of the Type spells the ancestor's reference first (each spelling with a projection is an identity of its
    // own): Kn's own clause still needs `a outlives static`, so r holds y's Loan. cv's body uses Mark by the premise `N is Kn` and owes the
    // same condition there (SPEC 8.8.3, the owner's O-1090 (A)): PLAN G2242, no record yet, so none of these programs is valid.
    [Theory]
    [InlineData("")] // fx-ctl-i
    [InlineData("    Self is Kz\n")] // fx-sib-i
    [InlineData("    Self is Mark<ref/Self.(K2).A0 during static, Self.(K2).A0>\n")] // fx-before-i
    public void AnAncestorIsFoundWhicheverClauseSpellsItFirst(string before)
        => Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records("contract Mark<E, X>\n    func get(self: ref/Self, x: X, e: Option<E>) -> ref/i32 during static\ncontract K2\n    associate A0\n" +
            "contract Kn : K2, Mark<ref/Self.(K2).A0 during static, Self.(K2).A0>\ncontract Kz : K2, Mark<ref/Self.(K2).A0 during static, Self.(K2).A0>\n" +
            "struct KK {a}\n" + before + "    Self is Kn\n    associate A0 is ref/i32 during a\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n" +
            "    public func get(self: ref/Self, x: ref/i32 during a, e: Option<ref/(ref/i32 during a) during static>) -> ref/i32 during a => x\n" +
            "contract Cv<A, B>\n    func cv(self: ref/Self, o: uniq/B, x: A) -> ()\n" +
            "struct W<N> {w, b}\n    public let z: ref/i32 during b\n    public let n: ref/N during w\n    public init(n: ref/N during w, z: ref/i32 during b)\n        self.n = n\n        self.z = z\n" +
            "    Self is Cv<N.(K2).A0, ref/i32 during b> when N is Kn\n        public func cv(self: ref/Self, o: uniq/(ref/i32 during b), x: N.(K2).A0) -> () => o@follow = self.n.get(x@move, .None)\n" +
            "func via<V, A, B>(h: ref/V, o: uniq/B, x: A) -> ()\n    V is Cv<A, B>\n    h.cv(o@move, x@move)\n" +
            "func g(s: ref/W<KK{u}>{t}, m: ref/i32 during w, y: uniq/i32 during v) -> i32\n    origin u.a == v\n    origin t.b == w\n    origin v outlives static\n" +
            "    var r: ref/i32 during w = m\n    via(s, r@uniq, y@follow@ref)\n    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));

    // Rule R (SPEC 15.6, 15.6.4; DECISIONS Q34): the Origins of set's signature reach one another, and `a`, which f's `ka` has too, and T
    // stand behind `uniq/` first, so the child's Loan stays, also where E stands behind `ref/` (refE-v). That set could write only its rc
    // handle and the payload by value (design-t 14.3) is not asked; a fresh `rc/T` that set may store would hold child (rcT-i, G993). A
    // callable that takes `uniq/i32` at an Origin of each call takes nothing (refE-call-v).
    [Theory]
    [InlineData("struct Bx<U>\n    public var item: U\nfunc f<T, E>(x: uniq/T, y: E, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, ref/E during u) -> ()) -> ()\n    T is ObjectPayload\n    return\nfunc g<T>(value: uniq/i32 during o, other: T, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, ref/(uniq/i32 during o) during u) -> ()) -> ()\n    T is ObjectPayload\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 during o = v\n    f<T, uniq/i32 during o>(s@uniq, child@move, ka, ku, set@move)\n", "ComparisonLoanConflict_Kd v@follow = 5")] // refE-v
    [InlineData("struct Bx<U>\n    public var item: U\nfunc f<T>(x: uniq/T, y: uniq/i32, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, uniq/i32) -> ()) -> ()\n    T is ObjectPayload\n    return\nfunc g<T>(value: uniq/i32 during o, other: T, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, uniq/i32) -> ()) -> ()\n    T is ObjectPayload\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 = v\n    f<T>(s@uniq, child@move, ka, ku, set@move)\n", "")] // refE-call-v
    [InlineData("func f<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: (uniq/(rc/T) during u, E) -> ()) -> ()\n    T is ObjectPayload\n    return\nfunc g<T>(value: uniq/i32 during o, other: T, ku: ref/i32 during u, set: (uniq/(rc/T) during u, uniq/i32 during o) -> ()) -> ()\n    T is ObjectPayload\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 during o = v\n    f<T, uniq/i32 during o>(s@uniq, child@move, ku, set@move)\n", "ComparisonLoanConflict_Kd v@follow = 5")] // rcT-i
    public void AWrittenStorageKeepsItsArgumentAtOneLevel(string head, string expected)
        => Assert.Equal(expected, Records($"{head}    v@follow = 5\npublic func main() => ()\n"));

    // SPEC 15.6 ("A part of a value carries by the part's own Type, and an argument by its own, not its parameter's"), rule R (O-1120):
    // `h.n`, a `u64` read from h, carries nothing of z, so a handed callable keeps no Loan of it in `*slot` (n), with the callee's premises
    // that make the Types one (`T is U`, `E is D`, inside `B<E>`: the -i names, `z = 2` by O-364 (a) until rule R) as without them, and as
    // for a direct `put`. deep34-v holds no Loan anywhere and is valid (M's C1; fail-before on a8e9a16e5: OwnershipDepthLimit_Kd at f's call).
    [Theory]
    [InlineData(OriginFreeHolder + "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    T is U\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "")] // h-u64rb-i
    [InlineData(OriginFreeHolder + "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "")] // h-u64rb-v
    [InlineData(OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    E is D\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "")] // h-u64tb-i
    [InlineData(OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "")] // h-u64tb-v
    [InlineData("struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" + OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    E is D\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => s@follow = b.item\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, B.init(h.n), wrb)\n    z = 2\n    let k = n\n", "")] // h-u64s1-i
    [InlineData("struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" + OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => s@follow = b.item\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, B.init(h.n), wrb)\n    z = 2\n    let k = n\n", "")] // h-u64s1-v
    [InlineData(OriginFreeHolder + "func put(slot: uniq/u64, y: u64) => slot@follow = y\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    put(n@uniq, h.n)\n    z = 2\n    let k = n\n", "")] // h-u64dir-i
    [InlineData(OriginFreeHolder + "func put(slot: uniq/u64, y: u64) => slot@follow = y\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    put(n@uniq, h.n)\n    let k = n\n    z = 2\n", "")] // h-u64dir-v
    [InlineData("func f<T, E>(slot: uniq/T, y: E, mk: (E) -> u64) -> ()\n    return\nfunc mkd(q: " + Deep34 + ") -> u64 => 0\nfunc g(d: " + Deep34 + ")\n    var n: u64 = 0\n    f(n@uniq, d@move, mkd)\n    let k = n\n", "")] // deep34-v
    public void AnOriginFreeInputTakesNoLoanIntoAHandedCallablesStorage(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.6.4 ("for a requirement the Contract's signature at the bound `Self`"), 8.6.1 (M's ruling (b), SF-15 as amended by T's
    // R2.1): a premise's requirement whose entry names no bound reference is read by its Contract's own reference as the key binds it,
    // whatever the Contract's arity: put at S stores nothing of x in *o (p and q unrelated), so r keeps no Loan of y (mr-gen-v, a generic
    // Tg; mr-proj-v, the premise's reference naming a projection; mr-gen2-v, a second requirement whose own contract keeps x in *self;
    // each refused on 6f50fea94).
    [Theory]
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {a, b}\n    Self is Tg<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/S{t}, m: ref/i32 during q, y: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-gen-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract K\n    associate A0\n    func ka(self: ref/Self) -> Self.A0\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {a, b}\n    Self is K\n    Self is Tg<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func ka(self: ref/Self) -> ref/i32 during a => self.v\n    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()\nfunc give<V, Q>(h: ref/V, o: uniq/Q, x: V.(K).A0)\n    V is K\n    V is Tg<V.(K).A0, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/S{t}, m: ref/i32 during q, y: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-proj-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\n    func keep(self: uniq/Self, x: A)\nstruct S {a, b}\n    Self is Tg<ref/i32 during a, ref/i32 during b>\n    public var v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()\n    public func keep(self: uniq/Self, x: ref/i32 during a) => self.v = x\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/S{t}, m: ref/i32 during q, y: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-gen2-v
    public void APremisesRequirementIsReadAtItsContractsOwnReference(string source)
        => Assert.Equal(string.Empty, Records(source + "public func main() => ()\n"));

    // SPEC 15.6.4 ("a borrow formed through it"), 15.6.3 (PLAN G2620): a borrow of an opaque T lends f a `ref/T`, so r, f's result, keeps y's
    // Loan: y's write while r is read after is invalid (each a native read of freed storage, 91 for 7); after r's last read it is valid.
    // The layer is an input (`e-u`), a Field (`e-ucl`), a Slice's elements, another callable's result, a borrow of an associated Type and a
    // pair layer (`e-p1a`), the place a whole argument, a part of one, a second generic callee's and a pair beside `owner` (`m-pp-owb`,
    // `c1-cu-ou`). Fail-before on f7ab6699e: every invalid program accepted.
    [Theory]
    [InlineData("func g<T, C>(c: uniq/T during q, f: (ref/T during q) -> C) -> C => f(c@follow@ref)\n", "y[0]@uniq, idt<i32>")] // e-u
    [InlineData("struct Cl<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc g<T, C>(c: Cl<uniq/T during q>, f: (ref/T during q) -> C) -> C => f(c.v@follow@ref)\n", "Cl.init(y[0]@uniq), idt<i32>")] // e-ucl
    [InlineData("func g<T, C>(c: Slice<T> during q, f: (ref/T during q) -> C) -> C => f(c[0]@ref)\n", "y.slice(), idt<i32>")] // l-ss
    [InlineData("func idu<T>(x: uniq/T during p) -> uniq/T during p => x@move\nfunc g<T, C>(c: uniq/T during q, mk: (uniq/T during q) -> uniq/T during q, f: (ref/T during q) -> C) -> C\n    let m = mk(c)\n    return f(m@follow@ref)\n", "y[0]@uniq, idu<i32>, idt<i32>")] // l-mk
    [InlineData("contract Has\n    associate E\nstruct Cell\n    Self is Has\n    associate Has.E is i32\n    public init() => ()\nfunc g<H, C>(h: H, c: uniq/H.E during q, f: (ref/H.E during q) -> C) -> C\n    H is Has\n    return f(c@follow@ref)\n", "Cell.init(), y[0]@uniq, idt<i32>")] // l-ass2
    [InlineData("func g<s/T, C>(c: s/Array<i32> during q, m: s/T, f: (ref/i32 during q) -> C) -> C\n    s is ref or uniq\n    return f(c@follow[0]@ref)\n", "y@ref, m@ref, idt<i32>")] // e-p1a-ref
    [InlineData("func g<s/T, C>(c: s/Array<i32> during q, m: s/T, f: (ref/i32 during q) -> C) -> C\n    s is ref or uniq\n    return f(c@follow[0]@ref)\n", "y@uniq, m@uniq, idt<i32>")] // e-p1a-uniq
    [InlineData("func g<s/T, C>(c: uniq/Array<i32> during q, m: s/T, f: (s/i32 during q) -> C) -> C\n    s is owner or ref\n    return f(c@follow[0]@s)\n", "y@uniq, m@ref, idt<i32>")] // m-pp-owb: one borrow case of the place is enough
    [InlineData("func idu<T>(x: uniq/T during p) -> uniq/T during p => x@move\nfunc g<s/T, C>(c: uniq/Array<i32> during q, m: s/T, f: (s/i32 during q) -> C) -> C\n    s is owner or uniq\n    return f(c@follow[0]@s)\n", "y@uniq, m@uniq, idu<i32>")] // c1-cu-ou
    [InlineData("func some<T>(x: ref/T during p) -> Option<ref/T during p> => .Some(x)\nfunc g<T, C>(c: uniq/T during q, f: (ref/T during q) -> C) -> C => f(c@follow@ref)\n", "y[0]@uniq, some<i32>")] // e-cmp
    [InlineData("func tup<T>(x: (ref/T during p, i32)) -> ref/T during p => x.0\nfunc g<T, C>(c: uniq/T during q, f: ((ref/T during q, i32)) -> C) -> C => f((c@follow@ref, 1))\n", "y[0]@uniq, tup<i32>")] // l-ut
    [InlineData("func h<T, C>(c: ref/T during q, f: (ref/T during q) -> C) -> C => f(c)\nfunc g<T, C>(c: uniq/T during q, f: (ref/T during q) -> C) -> C => h(c@follow@ref, f@move)\n", "y[0]@uniq, idt<i32>")] // l-two
    public void ABorrowOfAnOpaqueReferentLendsABorrowOfThatType(string declarations, string arguments)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = [1]", Records(OpaqueLender(declarations, arguments, "y = [1]\n    return see(r@ref)")));
        Assert.Equal(string.Empty, Records(OpaqueLender(declarations, arguments, "let v = see(r@ref)\n    y = [1]\n    return v")));
    }

    // Rule R (SPEC 15.6.4; DECISIONS Q34): y's borrow and z's enter the call at one Origin, q, which f's result has, so r carries both
    // Loans; that a shared layer lends no `uniq/T` (`k-ru`), also to a pair place whose one borrow case is exclusive (`c6-arr`; PLAN G2620),
    // is not asked. In `k-org`, the way out, y's borrow has an Origin of its own, unrelated to the result's: r borrows z alone.
    [Theory]
    [InlineData("func idu<T>(x: uniq/T during p) -> uniq/T during p => x@move\nfunc g<T, C>(c: ref/T during q, o: uniq/T during q, f: (uniq/T during q) -> C) -> C => f(o)\n", "y[0]@ref, z[0]@uniq, idu<i32>", "ComparisonLoanConflict_Kd y = [1]")] // k-ru
    [InlineData("func idu<T>(x: uniq/T during p) -> uniq/T during p => x@move\nfunc g<s/T, C>(c: ref/Array<i32> during q, m: s/T, b: s/i32 during q, f: (s/i32 during q) -> C) -> C\n    s is owner or uniq\n    return f(b@move)\n", "y@ref, m@uniq, z[0]@uniq, idu<i32>", "ComparisonLoanConflict_Kd y = [1]")] // c6-arr
    [InlineData("func g<T, C>(c: uniq/T during w, o: ref/T during q, f: (ref/T during q) -> C) -> C => f(o)\n", "y[0]@uniq, z[0]@ref, idt<i32>", "")] // k-org
    public void ABorrowOfAnOpaqueReferentLendsNoOtherBorrow(string declarations, string arguments, string expected)
        => Assert.Equal(expected, Records(OpaqueLender(declarations, arguments, "y = [1]\n    return see(r@ref)")));

    // SPEC 15.6.4 ("The same holds for direct calls, ... and for calls that the callee's body may make through a callable the call hands
    // it"), design-t 5.3 (3) as M's ruling reads it: a handle place (`rc`, `arc`, `obj`) meets a composed value by its own Type only, since a
    // body forms a view from a handle or borrow, never a handle from a view or borrow. Handing `b@uniq` (an rc handle of a plain Bx) with a
    // callable of its Type keeps neither the borrow nor the callable in b, as the direct call keeps nothing (s5-rcbx-hr, accepted on dev;
    // fail-before on 0e2f82038: CLC at `show(b.v)`). A writer that stores a fresh rc holding y still keeps y (s2-n22tup-i), and a view
    // formed from an Object Target's rc or arc handle still keeps the handle's Loan (up-rc-i, up-arc-i, refused as on dev).
    [Theory]
    [InlineData("func show(x: ref/i32) -> i32 => x@follow\nstruct Bx<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc put(s: uniq/(rc/Bx<ref/i32 during q>) during u)\n    return\nfunc f(x: uniq/(rc/Bx<ref/i32 during q>) during u, set: (uniq/(rc/Bx<ref/i32 during q>) during u) -> ()) -> ()\n    return\nfunc g() -> i32\n    let one: i32 = 1\n    var b = Bx.init(one@ref)@rc\n    f(b@uniq, put)\n    let k0 = show(b.v)\n    return k0\n", "")] // s5-rcbx-hr
    [InlineData("func show(x: ref/i32) -> i32 => x@follow\nstruct Bx<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc put(t: (uniq/(rc/Bx<ref/i32 during q>) during u, i32), e: ref/i32 during q)\n    let s = t.0\n    s@follow = Bx.init(e)@rc\nfunc f<T, E>(x: uniq/(rc/T) during u, y: E, set: ((uniq/(rc/T) during u, i32), E) -> ()) -> ()\n    T is ObjectPayload\n    set((x, 0), y@move)\nfunc g() -> i32\n    var y: Array<i32> = [7, 8, 9]\n    let one: i32 = 1\n    var b = Bx.init(one@ref)@rc\n    f(b@uniq, y[0]@ref, put)\n    y = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return show(b.v)\n", "ComparisonLoanConflict_Kd y = [1, 2, 3, 4]")] // s2-n22tup-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nopen struct Base<T>\n    public var t: T\n    public init(t: T) => self.t = t@move\nstruct Der<T>: Base<T>\n    public let k: i32\n    public init(t: T, k: i32) : base(t@move)\n        self.k = k\nfunc tOf(b: objref/Base<i32> during p) -> ref/i32 during p => b.t@ref\nfunc peek<T, C>(d: ref/(rc/Der<T>) during q, f: (objref/Base<T> during q) -> C) -> C\n    T is Owned\n    return f(d@follow@objref/Base<T>)\nfunc g() -> i32\n    var y = Der.init(1, 2)@rc\n    let r = peek(y@ref, tOf)\n    y = Der.init(3, 4)@rc\n    return see(r)\n", "ComparisonLoanConflict_Kd y = Der.init(3, 4)@rc")] // up-rc-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nopen struct Base<T>\n    public var t: T\n    public init(t: T) => self.t = t@move\nstruct Der<T>: Base<T>\n    public let k: i32\n    public init(t: T, k: i32) : base(t@move)\n        self.k = k\nfunc tOf(b: objref/Base<i32> during p) -> ref/i32 during p => b.t@ref\nfunc peek<T, C>(d: ref/(arc/Der<T>) during q, f: (objref/Base<T> during q) -> C) -> C\n    T is Owned\n    return f(d@follow@objref/Base<T>)\nfunc g() -> i32\n    var y = Der.init(1, 2)@arc\n    let r = peek(y@ref, tOf)\n    y = Der.init(3, 4)@arc\n    return see(r)\n", "ComparisonLoanConflict_Kd y = Der.init(3, 4)@arc")] // up-arc-i
    public void AHandlePlaceMeetsAComposedValueByItsTypeOnly(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // Bx and slot, which lends the referent of its input's Field (T3's routes, ret-hold/t3/r/gen.py).
    private const string Lender = "func see<T>(t: ref/T) -> i32 => 1\nstruct Bx<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
        "func slot(s: uniq/Bx<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u => s@follow.v@uniq\n";

    private const string LendG = "func g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(q@ref)\n";

    // SPEC 15.6.4 ("where the result of such a callable, or a part of it, may be an exclusive borrow formed within an input's storage,
    // that storage keeps whatever the body or a handed callable may write there", the owner's O-838 (A)), 15.3.5 (PLAN G2304, G2307; T3,
    // design ret-hold/t3/design.md 3.1, 3.2): a handed callable whose record's result keeps an input lends that input's storage through
    // its exclusive result layer (the lent place), whatever writes there: the body (spec-lentplace-i, SPEC's lentPlace, which is
    // relabel-c1's lend-i2c; lend-i2 through an abstract referent), another handed callable's result (wa-f), a handed writer in either
    // order (wa-w, wa-wr), a chain of lenders (wa-c2), an objuniq input (wa-obj), beside a shared input (wa-sh), and a requirement at a
    // known Self with an abstract referent (lendreq, the native n-lendreq). `y = 5` while z is read after is invalid; after z's last read it
    // is valid. Fail-before on c0 0e4a01f19: each -i accepted. Held: alias-i and l-fix-i (a bare abstract lent part B that a writer whose
    // record sees the instance writes into: its write sits at B, which no lent place or Abstract entry carries; PLAN G2409's Place).
    // A write into a part of the referent the lent place holds by value (T3 c1b, C-2's attacker): a Field (pr-fld, pr-obju, obj-res
    // through an objuniq result), an Option payload (rs-opt, obj-opt, pr-optloc through a local, pr-optdir by a direct call), an Array
    // element (rs-arr), a value built around v (rs-noncopy), an Enum payload (sw-enm) and an abstract part of a visible referent, written by
    // the body (sw-absb) and by a handed writer (sw-absbw, G2409's R3.1 row); fail-before on 03295d8e7: each -i accepted.
    [Theory]
    [InlineData(Lender + "func rc<S>(at: (uniq/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = v\n" + LendG + "    rc(slot, y@ref, z@uniq)\n")] // spec-lentplace-i, lend-i2c / lend-v-v2c
    [InlineData(Lender + "func rc<A, S>(at: (uniq/S during u) -> uniq/A during u, v: A, s: uniq/S during u, wit: Option<ref/A during u>)\n    let p = at(s)\n    p@follow = v@move\n" + LendG + "    rc(slot, y@ref, z@uniq, .None)\n")] // lend-i2 / lend-v-v2
    [InlineData(Lender + "func idf(n: ref/i32 during b) -> ref/i32 during b => n\nfunc rc<S>(at: (uniq/S during u) -> uniq/(ref/i32 during a) during u, f: (ref/i32 during a) -> ref/i32 during a, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = f(v)\n" + LendG + "    rc(slot, idf, y@ref, z@uniq)\n")] // wa-f
    [InlineData(Lender + "func store(h: uniq/(ref/i32 during o) during w, v: ref/i32 during o) => h@follow = v\nfunc rc<S>(at: (uniq/S during u) -> uniq/(ref/i32 during a) during u, w: (uniq/(ref/i32 during a) during u, ref/i32 during a) -> (), v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    w(at(s), v)\n" + LendG + "    rc(slot, store, y@ref, z@uniq)\n")] // wa-w
    [InlineData(Lender + "func store2(v: ref/i32 during o, h: uniq/(ref/i32 during o) during w) => h@follow = v\nfunc rc<S>(w: (ref/i32 during a, uniq/(ref/i32 during a) during u) -> (), at: (uniq/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    w(v, at(s))\n" + LendG + "    rc(store2, slot, y@ref, z@uniq)\n")] // wa-wr
    [InlineData(Lender + "func outer(s: uniq/Bx<Bx<ref/i32 during a>> during u) -> uniq/Bx<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at1: (uniq/S during u) -> uniq/Bx<ref/i32 during a> during u, at2: (uniq/Bx<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at2(at1(s))\n    p@follow = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(outer, slot, y@ref, z@uniq)\n")] // wa-c2
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nstruct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slotO(s: objuniq/Ob<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u => s.v@uniq\nfunc rc<S>(at: (objuniq/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: objuniq/S during u)\n    S is ObjectPayload\n    origin a outlives u\n    let p = at(s)\n    p@follow = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(q@ref)@obj\n    rc(slotO, y@ref, z@objuniq)\n")] // wa-obj
    [InlineData(Lender + "func pick2(s: uniq/Bx<ref/i32 during a> during u, t: ref/Bx<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u, ref/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u, t: ref/S during u)\n    origin a outlives u\n    let p = at(s, t)\n    p@follow = v\n" + LendG + "    let w = Bx.init(q@ref)\n    rc(pick2, y@ref, z@uniq, w@ref)\n")] // wa-sh-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc store(h: uniq/(ref/i32 during o), v: ref/i32 during o) => h@follow = v\ncontract Store\n    associate Item\n    func at(self: uniq/Self during s, i: i32) -> uniq/Self.Item during s\nstruct Slots {o}\n    Self is Store\n    associate Store.Item is ref/i32 during o\n    public var a: ref/i32 during o\n    public init(a: ref/i32 during o) => self.a = a\n    public func at(self: uniq/Self during s, i: i32) -> uniq/(ref/i32 during o) during s => self.a@uniq\nfunc put<V, A>(st: uniq/V, v: A, set: (uniq/V.Item, A) -> ())\n    V is Store\n    set(st.at(0), v@move)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Slots.init(q@ref)\n    put(z@uniq, y@ref, store)\n")] // lendreq
    [InlineData(Lender + "struct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc po(s: objuniq/Ob<ref/i32 during a> during u) -> objuniq/Ob<ref/i32 during a> during u => s\nfunc rc<S>(at: (objuniq/S during u) -> objuniq/Ob<ref/i32 during a> during u, v: ref/i32 during a, s: objuniq/S during u)\n    S is ObjectPayload\n    origin a outlives u\n    let p = at(s)\n    p.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(q@ref)@obj\n    rc(po, y@ref, z@objuniq)\n")] // obj-res
    [InlineData(Lender + "struct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slotOo(s: objuniq/Ob<Option<ref/i32 during a>> during u) -> uniq/Option<ref/i32 during a> during u => s.v@uniq\nfunc rc<S>(at: (objuniq/S during u) -> uniq/Option<ref/i32 during a> during u, v: ref/i32 during a, s: objuniq/S during u)\n    S is ObjectPayload\n    origin a outlives u\n    let p = at(s)\n    p@follow = .Some(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(Option<ref/i32>.Some(q@ref))@obj\n    rc(slotOo, y@ref, z@objuniq)\n")] // obj-opt
    [InlineData(Lender + "func slotP(s: uniq/Bx<Option<ref/i32 during a>> during u) -> uniq/Option<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Option<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = .Some(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // rs-opt
    [InlineData(Lender + "func slotB(s: uniq/Bx<Bx<ref/i32 during a>> during u) -> uniq/Bx<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Bx<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = Bx.init(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(slotB, y@ref, z@uniq)\n")] // rs-noncopy
    [InlineData(Lender + "func slotA(s: uniq/Bx<Array<ref/i32 during a>> during u) -> uniq/Array<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Array<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = [v]\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init([q@ref])\n    rc(slotA, y@ref, z@uniq)\n")] // rs-arr
    [InlineData(Lender + "func o2(s: uniq/Bx<Bx<ref/i32 during a>> during u) -> uniq/Bx<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Bx<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(o2, y@ref, z@uniq)\n")] // pr-fld
    [InlineData(Lender + "func pu(s: uniq/Bx<ref/i32 during a> during u) -> uniq/Bx<ref/i32 during a> during u => s\nfunc rc<S>(at: (uniq/S during u) -> uniq/Bx<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(q@ref)\n    rc(pu, y@ref, z@uniq)\n")] // pr-obju
    [InlineData(Lender + "func slotP(s: uniq/Bx<Option<ref/i32 during a>> during u) -> uniq/Option<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Option<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let o: Option<ref/i32 during a> = .Some(v)\n    let p = at(s)\n    p@follow = o\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // pr-optloc
    [InlineData(Lender + "func slotP(s: uniq/Bx<Option<ref/i32 during a>> during u) -> uniq/Option<ref/i32 during a> during u => s@follow.v@uniq\nfunc putO(h: uniq/Option<ref/i32 during o> during w, v: ref/i32 during o) => h@follow = .Some(v)\nfunc rc<S>(at: (uniq/S during u) -> uniq/Option<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    putO(at(s), v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // pr-optdir
    [InlineData(Lender + "enum Pick<T>\n    Has(T)\n    Nil\nfunc lend(s: uniq/Bx<Pick<ref/i32 during a>> during u) -> uniq/Pick<ref/i32 during a> during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u) -> uniq/Pick<ref/i32 during a> during u, v: ref/i32 during a, s: uniq/S during u)\n    origin a outlives u\n    let p = at(s)\n    p@follow = .Has(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Pick<ref/i32>.Has(q@ref))\n    rc(lend, y@ref, z@uniq)\n")] // sw-enm
    [InlineData(Lender + "func lend(s: uniq/Bx<Bx<Option<ref/i32 during a>>> during u) -> uniq/Bx<Option<ref/i32 during a>> during u => s@follow.v@uniq\nfunc rc<B, S>(at: (uniq/S during u) -> uniq/Bx<B> during u, v: B, s: uniq/S during u, wit: Option<ref/B during u>)\n    let p = at(s)\n    p@follow.v = v@move\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(Option<ref/i32>.Some(q@ref)))\n    let o: Option<ref/i32> = .Some(y@ref)\n    rc(lend, o, z@uniq, .None)\n")] // sw-absb
    [InlineData(Lender + "func lend(s: uniq/Bx<Bx<Option<ref/i32 during a>>> during u) -> uniq/Bx<Option<ref/i32 during a>> during u => s@follow.v@uniq\nfunc putf(n: ref/i32 during a, s: uniq/Option<ref/i32 during a> during w) => s@follow = .Some(n)\nfunc rc<A, B, S>(at: (uniq/S during u) -> uniq/Bx<B> during u, f: (A, uniq/B during u) -> (), v: A, s: uniq/S during u, wit: Option<ref/B during u>)\n    let p = at(s)\n    f(v@move, p@follow.v@uniq)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(Option<ref/i32>.Some(q@ref)))\n    rc(lend, putf, y@ref, z@uniq, .None)\n")] // sw-absbw
    public void ALentPlaceKeepsWhatIsWrittenThere(string head)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = 5", Records($"{head}    y = 5\n    return see(z@ref)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let r9 = see(z@ref)\n    y = 5\n    return r9\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4 (T3's guards): a shared input lends nothing, so w, read after y's write, keeps nothing of y (wa-sh-v); a lent place
    // of i32 takes nothing of v's Loan (lendreq-num-v); SPEC's heldPlace is valid, since place's Type names self's Origin alone,
    // written (spec-heldplace-v) or omitted (15.4.3 rule 1; spec-heldplace-omitted-v).
    [Theory]
    [InlineData(Lender + "func pick2(s: uniq/Bx<ref/i32 during a> during u, t: ref/Bx<ref/i32 during a> during u) -> uniq/(ref/i32 during a) during u => s@follow.v@uniq\nfunc rc<S>(at: (uniq/S during u, ref/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u, t: ref/S during u)\n    origin a outlives u\n    let p = at(s, t)\n    p@follow = v\n" + LendG + "    let w = Bx.init(q@ref)\n    rc(pick2, y@ref, z@uniq, w@ref)\n    y = 5\n    return see(w@ref)\n")] // wa-sh-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Store\n    associate Item\n    func at(self: uniq/Self during s, i: i32) -> uniq/Self.Item during s\nstruct Nums\n    Self is Store\n    associate Store.Item is i32\n    public var a: i32\n    public init(a: i32) => self.a = a\n    public func at(self: uniq/Self during s, i: i32) -> uniq/i32 during s => self.a@uniq\nfunc put<V, A>(st: uniq/V, v: A, set: (uniq/V.Item, A) -> ())\n    V is Store\n    set(st.at(0), v@move)\nfunc add(h: uniq/i32, v: ref/i32) => h@follow = h@follow + v@follow\nfunc g() -> i32\n    var y: i32 = 1\n    var r = Nums.init(1)\n    put(r@uniq, y@ref, add)\n    y = 5\n    return see(r@ref)\n")] // lendreq-num-v
    [InlineData("struct Table\n    public var slots: [4 of i32]\n    public init() => self.slots = [0, 0, 0, 0]\n    public func place(self: uniq/Self, index: ref/i32) -> uniq/i32 during self => self.slots[index@follow]@uniq\nfunc heldPlace()\n    var table = Table.init()\n    var index: i32 = 1\n    let place = table.place(index@ref)\n    index = 2\n    place@follow = 7\n")] // spec-heldplace-v
    [InlineData("struct Table\n    public var slots: [4 of i32]\n    public init() => self.slots = [0, 0, 0, 0]\n    public func place(self: uniq/Self, index: ref/i32) -> uniq/i32 => self.slots[index@follow]@uniq\nfunc heldPlace()\n    var table = Table.init()\n    var index: i32 = 1\n    let place = table.place(index@ref)\n    index = 2\n    place@follow = 7\n")] // spec-heldplace-omitted-v
    public void ASharedInputOrAnOriginFreePlaceLendsNothing(string source, string expected = "")
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // The lent-place family's declarations: Hr's borrow forms no ref/i32 in a body; At lends *s as a ref/G place (Ao in an Option, Ou through
    // an output), Mk as what a P hides, through which Pu writes.
    private const string Lenders = "struct Hr\n    internal var q: raw/i32\n    public init(q: raw/i32) => self.q = q\n" +
        "contract At<G>\n    G is Owned\n    func at(self: ref/Self, s: uniq/(ref/i32 during a) during q) -> uniq/(ref/G during a) during q\n" +
        "contract Id<G>\n    G is Owned\n    func id(self: ref/Self, s: uniq/(ref/G during a) during q) -> uniq/(ref/G during a) during q\n" +
        "contract Ao<G>\n    G is Owned\n    func at(self: ref/Self, s: uniq/(ref/i32 during a) during q) -> Option<uniq/(ref/G during a) during q>\n" +
        "contract Ou<G>\n    G is Owned\n    func at(self: ref/Self, s: uniq/(ref/i32 during a) during q, t: uniq/(Option<uniq/(ref/G during a) during q>)) -> ()\n" +
        "contract Mk<X, P>\n    func mk(self: ref/Self, s: X) -> P\ncontract Pu<P, E>\n    func put(self: ref/Self, p: P, e: E) -> ()\n";

    private const string LentS = "uniq/(ref/i32 during w) during u";

    // The family's rows: type parameters, premises, callables by parameter name, and a body that writes what e refers to through what one lends of *s.
    public static TheoryData<string, string, string, string> LentPlaceBodies => new()
    {
        { "G, F, M", "F is Callable<(ref/Hr) -> ref/G>\n    M is At<G>", "f:F m:M", "m.at(s@move)@follow = f(e)" }, // ln-*-dir
        { "G, F, M", "F is Callable<(ref/Hr) -> ref/G>\n    M is Ao<G>", "f:F m:M", "match m.at(s@move)\n        .Some(let x) => x@follow = f(e)\n        .None => ()" }, // ln-*-opt
        { "G, F, M", "F is Callable<(ref/Hr) -> ref/G>\n    M is Ou<G>", "f:F m:M", "var t: Option<uniq/(ref/G during w)> = .None\n    m.at(s@move, t@uniq)\n    match t@move\n        .Some(let x) => x@follow = f(e)\n        .None => ()" }, // ln-*-out
        { "G, F, M, B", "F is Callable<(ref/Hr) -> ref/G>\n    M is At<G>\n    B is Id<G>", "f:F m:M b:B", "b.id(m.at(s@move))@follow = f(e)" }, // ln-*-chn
        { "G, P, M, R", $"M is Mk<{LentS}, P>\n    R is Pu<P, ref/Hr during w>", "m:M r:R n:(P)->()", "r.put(m.mk(s@move), e)" }, // lb-*-own
        { "G, F, P, M, B", $"F is Callable<(ref/Hr) -> ref/G>\n    M is Mk<{LentS}, P>\n    B is Mk<P, uniq/(ref/G during w) during u>", "f:F m:M b:B n:(P)->()", "b.mk(m.mk(s@move))@follow = f(e)" }, // lb-*-mid
        { "G, M, R", "M is Ou<G>\n    R is Pu<uniq/(ref/G during w) during u, ref/Hr during w>", "m:M r:R", "var t: Option<uniq/(ref/G during w)> = .None\n    m.at(s@move, t@uniq)\n    match t@move\n        .Some(let x) => r.put(x, e)\n        .None => ()" }, // sl-*-wrt
    };

    // SPEC 15.6.4 (the lent place: "whatever the callee's body, or a callable it is handed, may write there, that argument's storage may hold";
    // "These rules compose through any number of such calls"; the owner's O-838 (A)), 15.5 (PLAN G2484): what stands in the lent place stands in *s, whatever Type the lender gives it there (ref/G for *s's ref/i32):
    // lent by the result, by value in it, through an output, through two callables, and as what an abstract result hides, so y's write while
    // *s is live is invalid. With z's value in place of y's the program is valid. Fail-before on 209a83e99: each invalid row accepted
    // (cells ln-fun-dir, -opt, -out, -chn, lb-fun-own, -mid; natives of all but -chn read freed memory).
    [Theory]
    [MemberData(nameof(LentPlaceBodies))]
    public void ALentPlaceStandsInTheStorageLentWhateverItsType(string types, string premises, string callables, string body)
    {
        var pairs = callables.Split(' ').Select(static x => (Name: x[..x.IndexOf(':')], Type: x[(x.IndexOf(':') + 1)..].Replace("->", " -> "))).ToArray();
        var hop = $"func hop<{types}>(s: {LentS}, e: ref/Hr during w, {string.Join(", ", pairs.Select(static x => $"{x.Name}: {(x.Type[0] == '(' ? string.Empty : "ref/")}{x.Type}"))}, g: (ref/G) -> ()) -> ()\n    G is Owned\n    {premises}\n    {body}\n";
        var given = string.Join(", ", pairs.Select(static x => x.Name + (x.Type[0] == '(' ? "@move" : "@ref")));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = h@move", Records(LentProgram(types, premises, pairs, hop, $"hop(s@move, y@follow@ref, {given}, g@move)")));
        Assert.Equal(string.Empty, Records(LentProgram(types, premises, pairs, hop, $"hop(s@move, z, {given}, g@move)")));
    }

    // SPEC 15.6.4 (PLAN G2484): st puts z's borrow, which E hides from f, in a slot that f gives it, and f may then write x, or what a handed
    // callable makes of x, through it into z's storage: n's write while z is read after is invalid. "Where it can hold, their Origins set
    // aside, a value that such a read gives, a part that value holds by value or a borrow formed through it": z's storage holds no borrow of
    // z, so z is free again when f returns (each row's second line; the `h` rows beside an input whose storage holds the same Type). "From
    // which the callee's body may form that input": f builds an Option slot (`.None`) and forms a borrow slot from another input (g).
    // By rule R (SPEC 15.6.4; DECISIONS Q34) whether a body can form that input is not asked: the last row, without one, is invalid too.
    // Fail-before on 209a83e99: the invalid rows accepted; on 342db25a4: the valid ones refused.
    [Theory]
    [InlineData("Option<BORROW>", "", "", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-typ-opt-val
    [InlineData("Option<BORROW>", "", "", "let r = z@follow\n    n = 3", "")]
    [InlineData("Option<BORROW>", ", v: (TYPE) -> TYPE", ", gv", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // st-opt-abs-gv
    [InlineData("Option<BORROW>", ", v: (TYPE) -> TYPE", ", gv", "let r = z@follow\n    n = 3", "")]
    [InlineData("Option<BORROW>", ", h: uniq/((TYPE, i32)) during a", ", t0@uniq", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-set-tue
    [InlineData("Option<BORROW>", ", h: uniq/((TYPE, i32)) during a", ", t0@uniq", "let r = z@follow\n    n = 3", "")]
    [InlineData("BORROW", ", g: BORROW", ", g0@uniq", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-typ-giv-val
    [InlineData("BORROW", ", g: BORROW", ", g0@uniq", "let r = z@follow\n    n = 3", "")]
    [InlineData("BORROW", "", "", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-typ-bor-val
    public void WhatACallablePutsInASlotLendsItsStorage(string slot, string callables, string arguments, string use, string expected)
        => Assert.Equal(expected, Records(($"func st(p: uniq/(SLOT) during u, e: BORROW) -> ()\n    origin a outlives u\n    origin b outlives a\n    p@follow = {(slot == "BORROW" ? "e@move" : ".Some(e@move)")}\n" +
            "func gv(v: TYPE) -> TYPE => v\n" +
            $"func f<E>(x: TYPE, y: E, k: ref/i32 during a, set: (uniq/(SLOT), E) -> (){callables}) -> ()\n    origin b outlives a\n    _ = k\n" +
            "public func main()\n    var n: i32 = 1\n    let w: i32 = 2\n    var z: ref/i32 = w@ref\n    var g0: ref/i32 = w@ref\n    var t0: (ref/i32, i32) = (w@ref, 1)\n" +
            $"    f(n@ref, z@uniq, w@ref, st{arguments})\n    {use}\n").Replace("SLOT", slot).Replace("BORROW", "uniq/(TYPE) during a").Replace("TYPE", "ref/i32 during b")));

    // SPEC 15.6.4 ("These rules compose through any number of such calls"; PLAN G2484): what is read through an argument stays where its own
    // value cannot stand: r keeps y's borrow, which g copies from two reads below b beside an i32 (the first), and which rd returns from
    // behind the T that hides it, where set put it (the second). Pins: each row has these records on 209a83e99 too.
    [Theory]
    [InlineData("func g<C>(b: uniq/((uniq/(ref/i32 during w) during u, i32)) during v, f: (ref/i32 during w) -> C) -> C => f(b@follow.0@follow)\nfunc id(x: ref/i32 during p) -> ref/i32 during p => x\n", "var a: ref/i32 = y@ref\n    var b = (a@uniq, 1)\n    let r = g(b@uniq, id)")]
    [InlineData("func g<T, C>(e: ref/i32 during w, b: uniq/T, set: (uniq/T, ref/i32 during w) -> (), rd: (uniq/T) -> C) -> C\n    set(b, e)\n    return rd(b)\nfunc wr(h: uniq/(uniq/(ref/i32 during p) during o), v: ref/i32 during p) -> () => h@follow@follow = v\nfunc rd(h: uniq/(uniq/(ref/i32 during p) during o)) -> ref/i32 during p => h@follow@follow\n", "let o: i32 = 2\n    var a: ref/i32 = o@ref\n    var b = a@uniq\n    let r = g(y@ref, b@uniq, wr, rd)")]
    public void AReadThroughAnArgumentKeepsWhatStandsDeeper(string declarations, string call)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = 3", Records($"{declarations}public func main()\n    var y: i32 = 1\n    {call}\n    y = 3\n    let s = r@follow\n"));
        Assert.Equal(string.Empty, Records($"{declarations}public func main()\n    var y: i32 = 1\n    {call}\n    let s = r@follow\n    y = 3\n"));
    }

    // The same rows with the body in a Closure that captures the callables and s (SPEC 15.8.2; PLAN G2464): its bindings are read by their own
    // Types, so only the lent place carries the write to *s. Refused on 209a83e99 too (a binding without a Type takes every lent place);
    // accepted with the bindings' Types alone.
    [Theory]
    [MemberData(nameof(LentPlaceBodies))]
    public void ALentPlaceStandsInTheStorageAClosureLends(string types, string premises, string callables, string body)
    {
        var pairs = callables.Split(' ').Select(static x => (Name: x[..x.IndexOf(':')], Type: x[(x.IndexOf(':') + 1)..].Replace("->", " -> "))).ToArray();
        var closure = $"let c = func [{string.Concat(pairs.Where(static x => x.Type[0] != '(').Select(static x => x.Name + "@move, "))}s@move] (e: ref/Hr during w) -> ()\n        {body.Replace("\n", "\n    ")}\n    c@move";
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = h@move", Records(LentProgram(types, premises, pairs, string.Empty, $"{closure}(y@follow@ref)")));
        Assert.Equal(string.Empty, Records(LentProgram(types, premises, pairs, string.Empty, $"{closure}(z)")));
    }

    private static string LentProgram(string types, string premises, (string Name, string Type)[] callables, string declarations, string use)
        => $"{Lenders}{declarations}func k<{types}>(s: {LentS}, z: ref/Hr during w, y: uniq/Hr during w, h: Hr, {string.Join(", ", callables.Select(static x => $"{x.Name}: {x.Type}"))}, g: (ref/G) -> ()) -> ()\n    G is Owned\n    {premises}\n    {use}\n    y@follow = h@move\npublic func main() => ()\n";

    // k moves its pair-layer input d to g's s2/U, handing a Closure that owns a D<s2/U>{c} (G2423's twins).
    private const string SlotK = "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during e)) -> i32\n    s is owner or uniq\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n";

    // PLAN G2158 (the owner's O-1019 (A)): SlotK's d is ref/i32 behind s, so U differs by case, and g's Callable clause reads U: the located limit at the call.
    private const string SlotLimit = "Unsupported_Kd g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))";

    // SPEC 8.1.1, 15.6.4 "through its writes" (PLAN G2423): the Closure may write through the `uniq` layer D's pair slot (`slot`, its binder
    // admitting `cases`) takes in k's uniq case, and that storage is sited at the declared pair layer read in the case the instance selects
    // (an exclusive layer; v-owncase: the owner case, U itself). One Origin e (v-base; a Tuple around the slot, v-tup; an exclusive layer
    // above D, v-uniqd; {uniq, raw}, v-raw; a nested pair slot, v-nest) is valid; r4-i's d of Origin o gives put's write no o outlives e.
    // v-ref, a shared layer above D, is the guard. Fail-before on 996d4394e: every row but v-ref CheckFaulted_Kd (InternalInvariant).
    // The five valid rows over SlotK are refused by PLAN G2158's limit until a pair slot binds per case (removal condition: they are accepted again).
    [Theory]
    [InlineData("ref or uniq", "t/X during r", "D<s2/U>{c}", SlotK, SlotLimit)] // v-base
    [InlineData("ref or uniq", "(t/X during r, i32)", "D<s2/U>{c}", SlotK, SlotLimit)] // v-tup
    [InlineData("ref or uniq", "t/X during r", "uniq/D<s2/U>{c}", SlotK, SlotLimit)] // v-uniqd
    [InlineData("ref or uniq", "t/X during r", "ref/D<s2/U>{c}", SlotK, SlotLimit)] // v-ref
    [InlineData("uniq or raw", "t/X during r", "D<s2/U>{c}", "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during e)) -> i32\n    s is uniq or raw\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "")] // v-raw
    [InlineData("owner or uniq", "t/X during r", "D<s2/U>{c}", "func k<s/T>(p: ref/i32 during e, d: s/(uniq/(ref/i32 during e) during e, i32)) -> i32\n    s is owner or uniq\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "")] // v-owncase
    [InlineData("ref or uniq", "t/(t/X during r) during r", "D<s2/U>{c}", SlotK, SlotLimit)] // v-nest
    [InlineData("ref or uniq", "t/X during r", "D<s2/U>{c}", "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during o), oo: ref/i32 during o) -> i32\n    s is owner or uniq\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "Unsupported_Kd g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv)); UnprovenOriginRelation_Kd vv")] // r4-i
    [InlineData("uniq or raw", "t/X during r", "D<s2/U>{c}", "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during o), oo: ref/i32 during o) -> i32\n    s is uniq or raw\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "UnprovenOriginRelation_Kd vv")] // r4-raw, r4-i's control over two cases without owner: where s is raw, D's Field states no o outlives e
    [InlineData("ref or uniq", "t/X during r", "D<s2/U>{c}", "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during o), oo: ref/i32 during o) -> i32\n    s is owner\n    var pp: ref/i32 during e = p\n    var pq: ref/i32 during e = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "UnprovenOriginRelation_Kd vv")] // r4-owner: X is i32, no split, so no limit beside it
    public void APairSlotsWrittenStorageIsSitedInTheInstancesCase(string cases, string slot, string input, string k, string expected)
        => Assert.Equal(expected, Records(
            $"struct D<t/X> {{r}}\n    t is {cases}\n    public var y: Option<{slot}>\n    public init() => self.y = .None\n" +
            "func put(h: uniq/(ref/i32 during a), v: ref/i32 during a) -> i32 => 0\n" +
            $"func g<s2/U, V, W, F>(x: uniq/(ref/i32 during w), d: s2/U, v: V, h: W, f: F) -> i32\n    origin c.r == w\n    s2 is {cases}\n" +
            $"    F is Callable<owner, ({input}, V, W) -> i32>\n    return 0\n{k}public func main() => ()\n"));

    // The lines of `text`, parted by `|`, `indent` deep, with a Borrow at `origin` for @R.
    private static string Lines(string text, int indent, string origin)
        => string.Concat(text.Replace("@R", $"ref/i32 during {origin}", StringComparison.Ordinal).Split('|').Select(x => $"{new string(' ', indent)}{x}\n"));

    // A call by `use` of a requirement of Give<E, D, W> at a Loan of m, a write to m and then `read`; `feed`: a function that may hand it on.
    private static string AsksARequirement(string requirement, string feed, string clauses, string use, string read)
        => "contract Src\n    associate Item\ncontract Num\n    func num(self: ref/Self) -> i32\ncontract Take<V>\n    func take(self: uniq/Self, x: V)\ncontract Ci<X>: Src\n    func ci(x: Self.(Src).Item) -> X\n" +
            $"contract Cv<A, B>\n    func cv(x: A, q: B) -> B\ncontract Cx<A, B>: Cv<A, B>\ncontract Cc<A, B>\n    func cc(x: A, q: B) -> B\n        B is Copy\ncontract Give<E, D, W>\n{Lines(requirement, 4, "u")}{feed}" +
            Lines("func mid<X, W, S, T>(x: X, m: uniq/Array<i32> during a, k: @R, o: ref/i32 during c, s: S, t: T, w: Option<W>, f: (@R) -> @R, h: (i32) -> @R)", 0, "b") +
            $"{Asked(clauses)}    let e: ref/Array<i32> during a = m@follow@ref\n{Lines(use, 4, "b")}    m@follow = [1, 2, 3, 4]\n    {read}\npublic func main() => ()\n";

    // The caller's clauses, X's among them or last.
    private static string Asked(string clauses)
        => (clauses.Length == 0 ? string.Empty : Lines(clauses, 4, "b")) + (clauses.Contains("X is", StringComparison.Ordinal) ? string.Empty : "    X is Give<ref/Array<i32> during a, ref/i32 during b, W>\n");

    // Contracts that give an associated Type of `last` two steps on, by B and by C.
    private static string Associates(string last)
        => "contract Of<X>\n    func put(self: uniq/Self, x: X)\ncontract Rule<X>\n    func ok(self: ref/Self, x: ref/X) -> bool\ncontract Mv<X, Y>\n    func mv(r: uniq/Y, x: X)\ncontract Mr<X, Y>\n    func mr(r: ref/Y, x: X)\n" +
            $"contract H1<X, Y>\n    associate A is {last}\ncontract H2<X, Y>\n    associate B is H1<X, Y>\n    associate C is H1<X, Y>\n";

    // `run` asks `E is P<X, Y>`, or `asked`, at a `given` of `subject`, and takes and gives at X and Y by `parameters` what `arguments` hand it: x, which is read after n, that y or X borrows from, is written.
    private static string Scoped(string subject, string given, string origins, string parameters, string arguments, string asked = "P<X, Y>")
        => Records(
            "contract P<X, Y>\n    associate W\ncontract Mix<A, B>\n    associate V\nstruct M {a, b}\n    Self is Mix<ref/i32 during a, ref/i32 during b>\n" +
            $"    associate V is Option<ref/(ref/i32 during a) during b>\n    public init() => ()\n{subject}\n    associate W is i32\n" +
            $"func run<E, X, Y>(e: ref/E, {parameters}) -> ()\n    E is {asked}\n    return\n" +
            $"func go{(given.Contains("F, G", StringComparison.Ordinal) ? "<F, G>" : string.Empty)}(e: ref/({given}), m: ref/i32 during a, n: uniq/Array<i32> during a) -> i32\n    {origins}\n" +
            $"    var x: ref/i32 during a = m\n    run(e, {arguments})\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");

    private static string OpaqueLender(string declarations, string arguments, string use)
        => $"func see<T>(t: ref/T) -> i32 => 1\nfunc idt<T>(x: ref/T during p) -> ref/T during p => x\n{declarations}" +
            $"func k() -> i32\n    var y: Array<i32> = [7, 8]\n    var z: Array<i32> = [1, 2]\n    var m: i32 = 1\n    let r = g({arguments})\n    {use}\npublic func main() => ()\n";

    private static string CapturedHand(string premise, string body, string first, string rest)
        => "contract Mk<V>\n    func mk(self: ref/Self, e: ref/i32 during q) -> ref/V during q\nstruct Tk\n    public init() => ()\nfunc eat(t: Tk) => ()\n" +
            $"func g<V, F>(f: F, z: ref/i32 during w, o: ref/V during w, y: uniq/i32 during w, p: (ref/V) -> i32) -> i32\n    V is Owned\n    {premise}\n    {body}\n    {first}\n    {rest}\npublic func main() => ()\n";
}
