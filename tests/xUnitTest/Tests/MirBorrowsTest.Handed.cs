// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

/// <summary>What a callable that a contract hands its body keeps (SPEC 15.6.4: "for calls that the callee's body may make through a
/// callable the call hands it"; PLAN G2301): what a direct call of it by its instantiated signature keeps (the owner's O-840 (A)). Each
/// row is labelled from SPEC (I invalid, V valid) before any run.</summary>
public sealed partial class MirBorrowsTest
{
    private const string ClauseStores = """
        contract Vs<T>
            func see(self: uniq/Self, v: ref/i32)
                T is ref{v}/i32
        struct Kp<W is Copy>
            Self is Vs<W>
            public var v: W
            public init(v: W) => self.v = v
            public func see(self: uniq/Self, v: ref/i32)
                W is ref{v}/i32
                self.v = v
        func feed<S is Vs<ref{j}/i32>>(e: ref/Array<i32>, s: uniq/S, j: ref/i32)
            e outlives j
            let t: ref{j}/i32 = e@follow[0]@ref
            s.see(t)
        func show(c: uniq/Array<i32>, k: ref/i32)
            c outlives k
            var s: Kp<ref{k}/i32> = Kp.init(k)
        $body
            Console.writeLine("\(s.v@follow)")
        public func main()
            var c: Array<i32> = [7, 7, 7, 7]
            let one: i32 = 1
            show(c@uniq, one@ref)

        """;

    private const string ClauseLeads = """
        contract Cv<A, B>
            func cv(x: A, q: B) -> B
        struct Dc<Y is Copy>
            Self is Cv<Y, Y>
            public func cv(x: Y, q: Y) -> Y => x
        contract Give<E, D, W>
            func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32
                W is Cv<D, ref{q}/i32>
        struct Id<W> {origin a, origin b}
            a outlives b
            Self is Give<ref{a}/Array<i32>, ref{b}/i32, W>
            public init() => ()
            public func pick(self: ref/Self, e: ref{a}/Array<i32>, q: ref/i32) -> ref{q}/i32
                W is Cv<ref{b}/i32, ref{q}/i32>
                let t: ref{b}/i32 = e@follow[0]@ref
                return W.cv(t, q)
        func mid<X is Give<ref{c}/Array<i32>, ref{k}/i32, W>, W is Cv<ref{k}/i32, ref{k}/i32>>(x: X, c: uniq/Array<i32>, k: ref/i32, w: Option<W>)
        $body
            Console.writeLine("\(s@follow)")
        func show(c: uniq/Array<i32>, k: ref/i32)
            c outlives k
            let id: Id<Dc<ref{k}/i32>>{a: c, b: k} = Id<Dc<ref{k}/i32>>.init()
            let w: Option<Dc<ref{k}/i32>> = .None
            mid(id@move, c@move, k, w@move)
        public func main()
            var c: Array<i32> = [7, 7, 7, 7]
            let one: i32 = 1
            show(c@uniq, one@ref)

        """;

    private const string Unfit = "IncompatibleContractImplementation_Kd Self is Sk";

    // P holds a borrow at each of its Origins and an argument; its conformances follow.
    private const string TwoOrigins = "struct P<T> {origin a, origin b}\n    public let u: ref{a}/i32\n    public let w: ref{b}/i32\n    public let t: T\n" +
        "    public init(u: ref{a}/i32, w: ref{b}/i32, t: T)\n        self.u = u\n        self.w = w\n        self.t = t@move\n";

    // A known Self by what its declaration states: an Origin relation (Rel), an identity of its argument (Idn), one below an exclusive layer (Buf), and one of the argument's associated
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
        struct Rel {origin a, origin b}
            a outlives b
            Self is Get
            associate Out is ref{b}/i32
            public let u: ref{a}/i32
            public let w: ref{b}/i32
            public init(u: ref{a}/i32, w: ref{b}/i32)
                self.u = u
                self.w = w
            public func get(self: ref/Self) -> ref{b}/i32 => self.u
        struct Ph {origin o}
            public init() => ()
        struct Idn<T is Ph{a}> {origin a}
            Self is Get
            associate Out is ref{a}/i32
            public let u: ref{a}/i32
            public let t: T
            public init(u: ref{a}/i32, t: T)
                self.u = u
                self.t = t@move
            public func get(self: ref/Self) -> ref{a}/i32 => self.u
        struct Buf<T is uniq{h}/Array<ref{a}/i32>> {origin a, origin h}
            Self is Get
            associate Out is ref{a}/i32
            public let u: ref{a}/i32
            public let t: T
            public init(u: ref{a}/i32, t: T)
                self.u = u
                self.t = t@move
            public func get(self: ref/Self) -> ref{a}/i32 => self.t@follow[0]
        struct Mem {origin o, origin h}
            Self is Tag
            associate K is ref{o}/i32
            let q: uniq{h}/Array<ref{o}/i32>
            public init(q: uniq{h}/Array<ref{o}/i32>) => self.q = q@move
            public func store(self: uniq/Self, v: ref{o}/i32) => self.q@follow.append(v)
        struct Snk<T is Tag> {origin a}
            T.(Tag).K is ref{a}/i32
            Self is Put
            associate In is ref{a}/i32
            public let u: ref{a}/i32
            public var t: T
            public init(u: ref{a}/i32, t: T)
                self.u = u
                self.t = t@move
            public func put(self: uniq/Self, v: ref{a}/i32) => self.t.store(v)
        func via<T is Get>(t: ref/T) -> T.Out
            return t.get()
        func into<T is Get>(t: ref/T, o: uniq/T.Out)
            o@follow = t.get()
        func add<T is Put>(t: T, v: T.In)
            var s = t@move
            s.put(v@move)
        func mk(x: ref/i32) -> Ph{x} => Ph.init()
        func build {origin o} (x: ref{o}/i32, q: uniq/Array<ref{o}/i32>) -> Buf<uniq{q}/Array<ref{o}/i32>>{a: o, h: q}
            return Buf.init(x, q@move)
        func sink {origin o} (x: ref{o}/i32, q: uniq/Array<ref{o}/i32>) -> Snk<Mem{o: o, h: q}>{o}
            return Snk.init(x, Mem.init(q@move))

        """;

    // A requirement whose argument is an associated Type, and S, whose pick returns its argument's target (PLAN G2278 (c)'s held routes).
    private const string HeldPick = """
        contract Acc
            associate Arg
            func pick(self: ref/Self, e: Self.Arg) -> ref{self}/i32
        contract AccOf<E>: Acc
            Self.(Acc).Arg is E
        struct S {origin c}
            Self is AccOf<uniq{c}/i32>
            associate Acc.Arg is uniq{c}/i32
            public let v: ref{c}/i32
            public init(v: ref{c}/i32) => self.v = v
            public func pick(self: ref/Self, e: uniq{c}/i32) -> ref{self}/i32 => e@follow@ref

        """;

    // H<V> has a member that calls V's pick, and g holds H<U> under U's own premise.
    private const string StoredPick = """
        struct H<V is AccOf<uniq{z}/i32>> {origin z}
            public func call(self: ref/Self, a: ref/V, x: (uniq{z}/i32, i32)) -> ref{a}/i32 => a.pick(x.0@move)
            public init() => ()

        """;

    private const string HeldG = """
        func g<U is AccOf<uniq{y}/i32>>(h: ref/U, y: uniq/i32) -> i32
            let k: H<U>{y} = H.init()

        """;

    // G with S<X>, whose give returns t, and S2, whose give returns e's target; n calls give at V.
    private const string KnownSelfGive = """
        contract G
            associate E
            associate T
            func give(self: ref/Self, e: Self.(G).E, t: Self.(G).T) -> Self.(G).T
        struct S<X> {origin c}
            Self is G
            associate G.E is X
            associate G.T is ref{c}/i32
            public let v: ref{c}/i32
            public let o: Option<X>
            public init(v: ref{c}/i32, o: Option<X>)
                self.v = v
                self.o = o@move
            public func give(self: ref/Self, e: X, t: ref{c}/i32) -> ref{c}/i32 => t
        struct S2 {origin c}
            Self is G
            associate G.E is uniq{c}/i32
            associate G.T is ref{c}/i32
            public let v: ref{c}/i32
            public init(v: ref{c}/i32) => self.v = v
            public func give(self: ref/Self, e: uniq{c}/i32, t: ref{c}/i32) -> ref{c}/i32 => e@follow@ref
        func n<V is G>(a: ref/V, x: V.(G).E, t: V.(G).T) -> V.(G).T
            return a.give(x@move, t@move)

        """;

    // A Closure that gives what it kept and keeps another value: the signature and the read of the kept one.
    private const string StoresIn = "(e: ref{w}/i32) -> ref{w}/V\n        let old = ";

    // An Origin-free holder of z's Loan: Hd's `u64` Field.
    private const string OriginFreeHolder = "struct Hd {origin a}\n    public let r: ref{a}/i32\n    public let n: u64\n    public init(r: ref{a}/i32, n: u64)\n        self.r = r\n        self.n = n\n";

    // A Type of 34 nested Tuples, past StorageBound (32), with no Origin and no Loan anywhere (deep34-v).
    private const string Deep34 = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, i32))))))))))))))))))))))))))))))))))";

    // SPEC 15.6.4, 8.2.3, 15.3.5 (PLAN G2278 (c), G2301): the callable a held callee's contract hands its body is read at the instance that
    // holds it, in the calling definition's view (TyCtxt.InstanceScope): pick at V := U, whose U.(Acc).Arg g's premise makes uniq{w}/i32,
    // so the result may hold x's target, and r may hold y's. `y@follow = 5` while r is used after is invalid; after r's last use
    // it is valid. The held rows (h-fldgen-i, which is m-heldgen4-i; h-fldord-i, h-nest-i, h-tuph2-i and r5-g-i, a member function in the place of a Field's Closure, whose
    // result names no Origin of x) were accepted on T2a 2f6467057, their natives reading freed memory; the own-frame rows (c-held-i, a
    // nested Item; h-loc-i, a local Closure; h-k-i, a requirement with no associated Type; c-clo-i, a Closure under its enclosing premises)
    // were accepted on T1 3b97be6ce. A requirement at a known Self (design-t 13.3: SPEC 8.6.1, 8.2.3) reads the Contract's signature through
    // the reference Self's conformance states, whose argument the premise's equals: con-req-i, get at Bag<ref{w}/i32> returning what
    // its Self holds, so j = w and r may hold y's. The handing contract also assumes the conformance's published conditions (design-t
    // 15.1: SPEC 8.6.1, 15.6.1): cnd2-i, put at S storing x in *o under the a outlives b that S's conformance publishes for its inferred W.
    [Theory]
    [InlineData(HeldPick + StoredPick + HeldG + "    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-fldgen-i
    [InlineData(HeldPick + "struct H<V is AccOf<uniq{z}/i32>> {origin z}\n    public func call(self: ref/Self, x: (uniq{z}/i32, i32), a: ref/V) -> ref{a}/i32 => a.pick(x.0@move)\n    public init() => ()\n" + HeldG + "    let r = k.call((y@follow@uniq, 0), h)\n", "    ")] // h-fldord-i
    [InlineData(HeldPick + StoredPick + "struct O<U is AccOf<uniq{w}/i32>> {origin w}\n    public let k: H<U>{w}\n    public init() => self.k = H.init()\n    public func go(self: ref/Self, h: ref/U, y: uniq{w}/i32) -> i32\n        let r = self.k.call(h, (y@follow@uniq, 0))\n", "        ")] // h-nest-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k@move, 0)\n    let r = t.0.call(h, (y@follow@uniq, 0))\n", "    ")] // h-tuph2-i
    [InlineData(HeldPick + "struct One<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\nstruct H<V is AccOf<uniq{z}/i32>> {origin z}\n    public func call(self: ref/Self, a: ref/V, x: One<uniq{z}/i32>) -> ref{a}/i32 => a.pick(x.t@move)\n    public init() => ()\n" + HeldG + "    let r = k.call(h, One.init(t: y@follow@uniq))\n", "    ")] // r5-g-i
    [InlineData(HeldPick + "struct H<V is AccOf<uniq{z}/i32>> {origin z}\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V, y: uniq{z}/i32) -> i32\n        func n(a: ref/V, x: uniq{z}/i32) -> ref{a}/i32 => a.pick(x@move)\n        let f = n\n        let r = f(h, y@follow@uniq)\n", "        ")] // c-held-i
    [InlineData(HeldPick + "struct H<V is AccOf<uniq{z}/i32>> {origin z}\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V, y: uniq{z}/i32) -> i32\n        let f = func [h] (x: (uniq{z}/i32, i32)) -> ref{h}/i32 => h.pick(x.0@move)\n        let r = f((y@follow@uniq, 0))\n", "        ")] // h-loc-i
    [InlineData("contract K<E>\n    func pick(self: ref/Self, e: E) -> ref{self}/i32\nstruct S {origin c}\n    Self is K<uniq{c}/i32>\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\n    public func pick(self: ref/Self, e: uniq{c}/i32) -> ref{self}/i32 => e@follow@ref\nstruct H<V is K<uniq{z}/i32>> {origin z}\n    public func call(self: ref/Self, a: ref/V, x: (uniq{z}/i32, i32)) -> ref{a}/i32 => a.pick(x.0@move)\n    public init() => ()\nfunc g<U is K<uniq{y}/i32>>(h: ref/U, y: uniq/i32) -> i32\n    let k: H<U>{y} = H.init()\n    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-k-i
    [InlineData(HeldPick + "func k<V is AccOf<uniq{y}/i32>>(h: ref/V, y: uniq/i32) -> i32\n    let f = func [h] (e: uniq{y}/i32) -> ref{h}/i32 => h.pick(e@move)\n    let r = f(y@follow@uniq)\n", "    ")] // c-clo-i
    [InlineData("contract Src<A>\n    func get(self: ref/Self) -> A\nstruct Bag<T is Copy>\n    Self is Src<T>\n    public var v: T\n    public init(v: T) => self.v = v\n    public func get(self: ref/Self) -> T => self.v\nfunc run<V is Src<ref{d}/i32>>(h: ref/V, d: ref/i32) -> ref{d}/i32\n    return h.get()\nfunc g(y: uniq/i32, o: ref/i32) -> i32\n    y outlives o\n    let e: ref{o}/i32 = y@follow@ref\n    let b: Bag<ref{o}/i32> = Bag.init(e)\n    let r: ref{o}/i32 = run(b@ref, o)\n", "    ")] // con-req-i
    [InlineData("contract Tg<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {origin a, origin b}\n    Self is Tg<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32) => ()\nfunc give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\nfunc g {origin q, origin p} (s: ref/S{a: p, b: q}, m: ref{q}/i32, y: uniq{p}/i32) -> i32\n    p outlives q\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, y@follow@ref)\n", "    ")] // cnd2-i
    public void AHandedCallableKeepsWhatItsDirectCallKeeps(string head, string indent)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records($"{head}{indent}y@follow = 5\n{indent}return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}{indent}let t9 = r@follow\n{indent}y@follow = 5\n{indent}return t9\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4 (PLAN G2311): a member function takes x of an abstract T, which its body cannot call, though the instance shows a Function
    // Type there. r keeps e by the member's own signature, as V may be i32 (the owner's O-981 (1); before it r kept nothing of e, hinstb).
    [Fact]
    public void AMemberIsHandedNoCallableThatOnlyItsInstanceShows()
        => Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records("struct H<T is Owned, U is Owned> {origin z}\n" +
            "    public func call(self: ref/Self, x: T, e: ref{z}/i32, o: ref{z}/U) -> ref{z}/U => o\n    public init() => ()\n" +
            "func g<V is Owned> {origin w} (f: (ref/i32) -> ref/V, o: ref{w}/V, y: uniq{w}/i32, p: (ref/V) -> i32) -> i32\n" +
            "    let h: H<(ref/i32) -> ref/V, V>{w} = H.init()\n    let r = h.call(f@move, y@follow@ref, o)\n    y@follow = 5\n    return p(r)\npublic func main() => ()\n"));

    // SPEC 8.10 ("`owner` acquires by Copy or `@move`, borrows the value for a Shared or Exclusive body"), 7.7.3, 15.6.4 (G2401's stop 1,
    // M's ruling): at an owner bound, a Closure with a Shared (f-own) or Exclusive (s1-ownu) body is called through a borrow of the acquired
    // value, so its record's input 0 lies one read above the bound's parameter 0 (TyCtxt.RecordOf's lift): r, its result, keeps the captured
    // borrow of m. `m = 5` while r is used after is invalid; after r's last use it is valid (fail-before on the receiver-as-parameter-0 WIP
    // without the lift: each -i accepted).
    [Theory]
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F is Callable<owner, () -> U>, U>(f: F) -> U\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    let k = func [m@ref] () => m\n    let r = app(k@move)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // f-own-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F is Callable<owner, () -> U>, U>(f: F) -> U\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    let k = func [m@ref] () => m\n    let r = app(k@move)\n    let z9 = see(r)\n    m = 5\n    return z9\n", "")] // f-own-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F is Callable<owner, () -> U>, U>(f: F) -> U\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let p = m@ref\n    var w = n@uniq\n    let k = func [p, w@move] ()\n        w@follow = 3\n        return p\n    let r = app(k@move)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // s1-ownu-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc app<F is Callable<owner, () -> U>, U>(f: F) -> U\n    return f@move()\nfunc g() -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let p = m@ref\n    var w = n@uniq\n    let k = func [p, w@move] ()\n        w@follow = 3\n        return p\n    let r = app(k@move)\n    let z9 = see(r)\n    m = 5\n    return z9\n", "")] // s1-ownu-v
    public void AnOwnerBoundBorrowsItsValueForASharedOrExclusiveBody(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.8.2, 15.6.4 ("including storage reached through a Closure's captures"; BU-60; PLAN G2464): a Closure's environment bindings are
    // Fields of its receiver with their own declared Types, so what a handed callable gives (f from a bound, m from a requirement) stays in the
    // capture the body stores it in, as in a method's Field, and the next call reads it: a `var` capture (clo-prm-var, read by a result and by a
    // write), a Tuple in one (clo-prm-tup), what a `uniq` capture refers to (clo-prm-unq), a requirement's result (clo-req-var), a held
    // Closure's own capture (prm-hvar), a Consuming body's (prm-own). The write of y before the next read is invalid, after the last one valid.
    // Fail-before on b4641cfdf: each invalid row accepted, its native reading freed memory.
    [Theory]
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-var-res
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = (o, 1)\n    var c = func [f@ref, var s0] " + StoresIn + "s0.0\n        s0.0 = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-tup-res
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c = func [f@ref, s0@uniq] " + StoresIn + "s0@follow\n        s0@follow = f(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-prm-unq-res
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var t1 = o\n    var t2 = o\n    var c = func [f@ref, var s0] (e: ref{w}/i32, out: uniq/ref{w}/V) -> ()\n        let old = s0\n        s0 = f(e)\n        out@follow = old", "c(y@follow@ref, t1@uniq)", "c(z, t2@uniq)", "t2")] // clo-prm-var-out
    [InlineData("Mk<V>", "var s0 = o\n    var c = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f.mk(e)\n        return old", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // clo-req-var-res
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = o\n    var c1 = func [f@ref, var s0] " + StoresIn + "s0\n        s0 = f(e)\n        return old\n    var c = func [var c1@move] (e: ref{w}/i32) -> ref{w}/V => c1(e)", "let r = c(y@follow@ref)", "let r2 = c(z)", "r2")] // prm-hvar
    [InlineData("Callable<(ref/i32) -> ref/V>", "var s0 = o\n    let t = Tk.init()\n    let c = func [f@ref, s0@uniq, t@move] (e: ref{w}/i32) -> ()\n        s0@follow = f(e)\n        eat(t@move)", "c@move(y@follow@ref)", "let r2 = s0", "r2")] // prm-own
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
            "Callable<(ref/i32) -> ref/V>",
            "var s0 = o\n    var c1 = func [f@ref, s0@uniq] " + StoresIn + "s0@follow\n        s0@follow = f(e)\n        return old\n    var c = func [var c1@move] (e: ref{w}/i32) -> ref{w}/V => c1(e)",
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
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-hand1-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-hand1-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc mid<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    put(f, c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    mid(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-hand2-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc mid<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    put(f, c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    mid(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-hand2-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc app<F is Callable<uniq, (A) -> ()>, A>(f: uniq/F, a: A) -> ()\n    f@follow(a@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    app(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-handgen-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc app<F is Callable<uniq, (A) -> ()>, A>(f: uniq/F, a: A) -> ()\n    f@follow(a@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    app(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-handgen-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clo-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clo-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clor-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clor-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc cput<C is Callable<uniq, (Ca{x.at}) -> ()>>(c: uniq/C, x: Ca) -> ()\n    c@follow(x@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    cput(c@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-clo2-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc cput<C is Callable<uniq, (Ca{x.at}) -> ()>>(c: uniq/C, x: Ca) -> ()\n    c@follow(x@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    cput(c@uniq, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-clo2-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@move)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-val-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@move)\n", "")] // g-val-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc puto<F is Callable<owner, (Ca{c.at}) -> ()>>(f: F, c: Ca) -> ()\n    f@move(c@move)\nfunc g<F is Callable<owner, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    puto(f@move, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@move)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-own-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc puto<F is Callable<owner, (Ca{c.at}) -> ()>>(f: F, c: Ca) -> ()\n    f@move(c@move)\nfunc g<F is Callable<owner, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    puto(f@move, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@move)\n", "")] // g-own-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nstruct Bx<F>\n    public var f: F\n    public init(f: F) => self.f = f@move\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, b: uniq/Bx<F>) -> ()\n    put(b@follow.f@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    var b = Bx.init(f@move)\n    g(y, b@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-fld-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nstruct Bx<F>\n    public var f: F\n    public init(f: F) => self.f = f@move\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, b: uniq/Bx<F>) -> ()\n    put(b@follow.f@uniq, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    var b = Bx.init(f@move)\n    g(y, b@uniq)\n", "")] // g-fld-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc putt<F is Callable<uniq, (Ca{c.at}) -> ()>>(p: (uniq/F, i32), c: Ca) -> ()\n    p.0@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    putt((f, 1), Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-tup-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc putt<F is Callable<uniq, (Ca{c.at}) -> ()>>(p: (uniq/F, i32), c: Ca) -> ()\n    p.0@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    putt((f, 1), Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-tup-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(f: uniq/F, y: uniq/Array<i32>) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(f@uniq, y)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-ordr-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(f: uniq/F, y: uniq/Array<i32>) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(f@uniq, y)\n", "")] // g-ordr-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(f: uniq/F, y: uniq/Array<i32>) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(f@uniq, y)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-ordr-clo-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(f: uniq/F, y: uniq/Array<i32>) -> ()\n    var c = func [f@move] (x: Ca{y}) => f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(f@uniq, y)\n", "")] // g-ordr-clo-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var i: i32 = 0\n    while i < 2\n        put(f, Ca.init(y@follow[0]@ref))\n        y@follow = [1, 2, 3, 4]\n        i += 1\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-loop-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    y@follow = [1, 2, 3, 4]\n    var i: i32 = 0\n    while i < 2\n        put(f, Ca.init(y@follow[0]@ref))\n        i += 1\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // g-loop-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, d: ref{w}/i32) -> i32\n    var loc: ref{w}/i32 = d\n    var f = func [loc@uniq] (x: Ca{w}) => loc@follow = x.v\n    g(y, f@move)\n    return loc@follow\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // g-loc-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: F) -> ()\n    var h = f@move\n    put(h@uniq, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, d: ref{w}/i32) -> i32\n    var loc: ref{w}/i32 = d\n    var f = func [loc@uniq] (x: Ca{w}) => loc@follow = x.v\n    g(y, f@move)\n    return loc@follow\n", "")] // g-loc-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc look(v: ref/i32) -> () => ()\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}, p: (ref/i32) -> ()) -> ()\n        p(x.v)\n        f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref), look)\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // f2c-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc look(v: ref/i32) -> () => ()\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    var c = func [f@move] (x: Ca{y}, p: (ref/i32) -> ()) -> ()\n        p(x.v)\n        f@follow(x@move)\n    c(Ca.init(y@follow[0]@ref), look)\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n", "")] // f2c-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc each<F is Callable<uniq, (Ca{x}) -> ()>>(e: ref/i32, x: ref/i32, cb: uniq/F) -> ()\n    e outlives x\n    cb@follow(Ca.init(e))\nfunc g<F is Callable<uniq, (Ca{w}) -> ()>> {origin w} (y: uniq{w}/Array<i32>, o: ref{w}/i32, f: uniq/F) -> ()\n    each(y@follow[0]@ref, o, f)\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (y2: ref{w}/i32, y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, y2, f@uniq)\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // ne-hand-i
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc each<F is Callable<uniq, (Ca{x}) -> ()>>(e: ref/i32, x: ref/i32, cb: uniq/F) -> ()\n    e outlives x\n    cb@follow(Ca.init(e))\nfunc g<F is Callable<uniq, (Ca{w}) -> ()>> {origin w} (o0: ref{w}/i32, y: uniq{w}/Array<i32>, o: ref{w}/i32, f: uniq/F) -> ()\n    each(o0, o, f)\n    y@follow = [1, 2, 3, 4]\nfunc k {origin w} (o0: ref{w}/i32, y2: ref{w}/i32, y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(o0, y, y2, f@uniq)\n", "")] // ne-hand-v
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Cu{y}) -> ()>>(y: uniq/i32, f: uniq/F) -> i32\n    var c = func [f@move] (x: Cu{y}) => f@follow(x@move)\n    c(Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-clo-i
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<uniq, (Cu{y}) -> ()>>(y: uniq/i32, f: uniq/F) -> i32\n    var c = func [f@move] (x: Cu{y}) => f@follow(x@move)\n    y@follow = 5\n    c(Cu.init(y@follow@ref))\n    return 1\n", "")] // h-clo-v
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<owner, (Cu{y}) -> ()>>(y: uniq/i32, f0: F) -> i32\n    let c = func [f0@move] (x: Cu{y}) => f0@move(x@move)\n    c@move(Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-cloo-i
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc g<F is Callable<owner, (Cu{y}) -> ()>>(y: uniq/i32, f0: F) -> i32\n    let c = func [f0@move] (x: Cu{y}) => f0@move(x@move)\n    y@follow = 5\n    c@move(Cu.init(y@follow@ref))\n    return 1\n", "")] // h-cloo-v
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F is Callable<owner, (Cu{x}) -> ()>>(e: ref/i32, x: ref/i32, cb: F) -> ()\n    e outlives x\n    cb@move(Cu.init(e))\nfunc g<F is Callable<owner, (Cu{w}) -> ()>> {origin w} (o: ref{w}/i32, y: uniq{w}/i32, f0: F) -> i32\n    var f = f0@move\n    each(y@follow@ref, o, f@move)\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-own-i
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F is Callable<owner, (Cu{x}) -> ()>>(e: ref/i32, x: ref/i32, cb: F) -> ()\n    e outlives x\n    cb@move(Cu.init(e))\nfunc g<F is Callable<owner, (Cu{w}) -> ()>> {origin w} (o: ref{w}/i32, y: uniq{w}/i32, f0: F) -> i32\n    var f = f0@move\n    y@follow = 5\n    each(y@follow@ref, o, f@move)\n    return 1\n", "")] // h-own-v
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc see<T>(t: ref/T) -> i32 => 1\nfunc each<F is Callable<uniq, (Cu{x}) -> ()>>(e: ref/i32, x: ref/i32, cb: uniq/F) -> ()\n    e outlives x\n    cb@follow(Cu.init(e))\nfunc g<F is Callable<uniq, (Cu{w}) -> ()>> {origin w} (o: ref{w}/i32, y: uniq{w}/i32, f0: F) -> i32\n    var f = f0@move\n    each(y@follow@ref, o, f@uniq)\n    y@follow = 5\n    return see(f@ref)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-uniq-i
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Cu{c.at}) -> ()>>(f: uniq/F, c: Cu) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Cu{y}) -> ()>>(y: uniq/i32, f: uniq/F) -> i32\n    put(f, Cu.init(y@follow@ref))\n    y@follow = 5\n    return 1\n", "ComparisonLoanConflict_Kd y@follow = 5")] // h-helper-i
    [InlineData("struct Cu {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Cu{c.at}) -> ()>>(f: uniq/F, c: Cu) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Cu{y}) -> ()>>(y: uniq/i32, f: uniq/F) -> i32\n    y@follow = 5\n    put(f, Cu.init(y@follow@ref))\n    return 1\n", "")] // h-helper-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc mapu<F is Callable<uniq, (T) -> U>, T, U>(g: uniq/F, x: T) -> U\n    return g@follow(x@move)\nfunc g() -> i32\n    var m: i32 = 1\n    var k = func [m@ref] (z: i32) => m\n    let r = mapu(k@uniq, 0)\n    m = 5\n    return see(r)\n", "ComparisonLoanConflict_Kd m = 5")] // f-retu-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc mapu<F is Callable<uniq, (T) -> U>, T, U>(g: uniq/F, x: T) -> U\n    return g@follow(x@move)\nfunc g() -> i32\n    var m: i32 = 1\n    var k = func [m@ref] (z: i32) => m\n    let r = mapu(k@uniq, 0)\n    let t = see(r)\n    m = 5\n    return t\n", "")] // f-retu-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>, T>(y: uniq/Array<i32>, f: uniq/F, t: uniq/T) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, d: ref{w}/i32, s: uniq/ref{w}/i32) -> ()\n    var loc: ref{w}/i32 = d\n    var f = func [loc@uniq] (x: Ca{w}) => loc@follow = x.v\n    g(y, f@uniq, s)\n    y@follow = [1, 2, 3, 4]\n", "")] // s2-twoa-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32) -> ()\n    var r: ref{w}/i32 = s@follow\n    var f = func [var r, s@move] (x: Ca{w}) => r = x.v\n    g(y, f@uniq)\n    y@follow = [1, 2, 3, 4]\n", "ComparisonLoanConflict_Kd y@follow = [1, 2, 3, 4]")] // s2-envw-v
    [InlineData("struct Ca {origin at}\n    public var v: ref{at}/i32\n    public init(v: ref{at}/i32) => self.v = v\nfunc put<F is Callable<uniq, (Ca{c.at}) -> ()>>(f: uniq/F, c: Ca) -> ()\n    f@follow(c@move)\nfunc g<F is Callable<uniq, (Ca{y}) -> ()>>(y: uniq/Array<i32>, f: uniq/F) -> ()\n    put(f, Ca.init(y@follow[0]@ref))\nfunc k {origin w} (y: uniq{w}/Array<i32>, s: uniq/ref{w}/i32, z: uniq{w}/Array<i32>) -> ()\n    var f = func [s@move] (x: Ca{w}) => s@follow = x.v\n    g(y, f@uniq)\n    z@follow = [1, 2, 3, 4]\n", "")] // s2-aftz-v
    public void AHandedCallablesReceiverWritesTheStorageItsCapturesReach(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.6.4 "through its writes" (design-t 13.1; BU-66): a writer handed `uniq/Bx<uniq{a}/T>` may write its E argument into
    // the T behind the borrow Bx holds, so f's x keeps child, and g's other with it; v@follow = 5 while its Loan is held (r6-bxa-i, a guard
    // of the written storages each Reached entry names; its V twin r6-bxa-v is refused alike, PLAN G2301's precision gap).
    [Fact]
    public void AHandedWriterKeepsWhatItMayWriteThroughABorrowItsArgumentHolds()
        => Assert.Equal("ComparisonLoanConflict_Kd v@follow = 5", Records(
            "struct Bx<U>\n    public var item: U\n    public init(item: U) => self.item = item@move\n" +
            "func f<T, E> {origin a} (x: uniq{a}/T, y: E, ka: ref{a}/i32, set: (uniq/(Bx<uniq{a}/T>), E) -> ()) -> ()\n    return\n" +
            "func g<T> {origin o, origin a} (value: uniq{o}/i32, other: uniq{a}/T, ka: ref{a}/i32, set: (uniq/(Bx<uniq{a}/T>), uniq{o}/i32) -> ()) -> ()\n" +
            "    var v = value@move\n    let child: uniq{o}/i32 = v\n    f<T, uniq{o}/i32>(other@move, child@move, ka, set@move)\n    v@follow = 5\n" +
            "public func main() => ()\n"));

    // SPEC 15.6.4, 15.6.1, O-840 (A) (design-t 14.4): a requirement at a Self with no abstract part relates only what its conformance
    // relates, never every fixed Origin of Self to every output (R4-M52's erased relations). give at `S<uniq{w}/i32>{u}`
    // relates w to nothing of u, so r holds s's Loan and not y's (t2w2-d2-opn-v on the Item Value path, d2-opnd-v by a direct call, both
    // refused before); at S2, whose give returns e's target, r holds y's (their -i twins).
    [Theory]
    [InlineData("func g {origin w, origin u} (h: ref/S<uniq{w}/i32>{u}, y: uniq{w}/i32, s: ref{u}/i32) -> i32\n    let f = n<S<uniq{w}/i32>{u}>\n    let r = f(h, y@follow@uniq, s)\n", "")] // t2w2-d2-opn-v
    [InlineData("func g {origin w, origin u} (h: ref/S<uniq{w}/i32>{u}, y: uniq{w}/i32, s: ref{u}/i32) -> i32\n    let r = n<S<uniq{w}/i32>{u}>(h, y@follow@uniq, s)\n", "")] // d2-opnd-v
    [InlineData("func g {origin w} (h: ref/S2{w}, y: uniq{w}/i32, s: ref{w}/i32) -> i32\n    let f = n<S2{w}>\n    let r = f(h, y@follow@uniq, s)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // t2w2-d2-opn-i
    [InlineData("func g {origin w} (h: ref/S2{w}, y: uniq{w}/i32, s: ref{w}/i32) -> i32\n    let r = n<S2{w}>(h, y@follow@uniq, s)\n", "ComparisonLoanConflict_Kd y@follow = 5")] // d2-opnd-i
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
            $"contract P\n    associate W\n    {requirement}\ncontract Child: P\nstruct S {{origin a, origin b}}\n    Self is Child\n    associate P.W is Option<ref{{b}}/ref{{a}}/i32>\n" +
            (requirement.Length == 0 ? string.Empty : $"    public {requirement} => ()\n") +
            "    public var v: ref{a}/i32\n    public var w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n" +
            $"func run<E is {asked}>(e: {borrow}/E) -> ()\n    return\n" +
            $"func go() -> i32\n    let m: i32 = 5\n    var n: Array<i32> = [7, 8]\n    var s = S.init(n[0]@ref, m@ref)\n    run(s@{borrow})\n    let w = s.w\n    n = [1, 2]\n    return w@follow\npublic func main() => ()\n"));

    // As above (`rp-inst/lu/*`): of the paths that the use has, whatever their order, what each needs is related; one that needs nothing leaves nothing. q's region is one that the
    // body reads as `static`, p's outlives nothing but a, which the call's contract, whose Origins are numbered, knows from each other (Binding.ReadsStatic).
    [Theory]
    [InlineData("T is Owned", "K is Owned, Y is Mix", "xa", true)] // lu-ns-fo-ab-i
    [InlineData("K is Owned, Y is Mix", "T is Owned", "xa", true)] // lu-ns-fo-ba-i
    [InlineData("T is Owned, Y is Mix", "K is Owned", "xa", false)] // lu-ns-of-ab-v
    [InlineData("K is Owned", "T is Owned, Y is Mix", "xa", false)] // lu-ns-of-ba-v
    [InlineData("T is Owned, Y is Mix", "K is Owned, Y is Mix", "static", true)] // lu-ss-oo-ab-i
    [InlineData("T is Owned, Y is Mix", "K is Owned", "static", false)] // lu-ss-of-ab-v
    public void AConstraintOfACalleeRelatesWhatEachPathOfItsUseNeeds(string one, string other, string end, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n = 7" : string.Empty, Records(
            PathsOfD(one, other) +
            $"func go(xa: ref/i32) -> i32\n    let p0: Option<ref{{{end}}}/i32> = .None\n    var p = p0\n    let q0: Option<ref{{static}}/i32> = .None\n    var q = q0\n    var n = 5\n    let m = 6\n" +
            "    let y = S.init(n@ref, m@ref)\n    var z = D.init(p@move, q@move, y@move, 1, 2)\n    need(z@uniq)\n    let w = z.y.w\n    n = 7\n    return w@follow\npublic func main() => ()\n"));

    // As above, where s tells which path answers (PLAN G3963; `g3963/mend/p/lu-*`): p's region is `static` where s is owner and ends at l's borrow too where s is ref, so there B's path
    // alone stands, and by its W z.y.w may keep n's borrow; in a method and in a getter, whose cases are its Property's.
    [Theory]
    [InlineData("func got(self: ref/Self) -> i32\n", 2)]
    [InlineData("computed got: i32\n        get(self: ref/Self)\n", 3)]
    public void AConstraintOfACalleeRelatesWhatAPathNeedsInEachCase(string member, int depth)
    {
        string At(string cases) => Records("group G\n    public let limit: i32 = 5\n    public func need<E is P<i32>>(d: uniq/E) -> ()\n        return\n" +
            PathsOfD("T is Owned", "K is Owned, Y is Mix") + $"struct H<s/T>\n    s is {cases}\n    public init() => ()\n    public {member}" + string.Concat(
                ((string[])["let l = 41", "let b: ref/i32 = l@ref", "var c: Option<ref{origin y}/i32> = .Some(G.limit@ref)", "let d: Option<s{y}/i32> = .Some(b@follow@s)", "var p: Option<ref{y}/i32> = .None",
                "let q0: Option<ref{static}/i32> = .None", "var q = q0", "var n = 5", "let m = 6", "let y0 = S.init(n@ref, m@ref)", "var z = D.init(p@move, q@move, y0@move, 1, 2)", "G.need(z@uniq)",
                "let w = z.y.w", "n = 7", "return w@follow"]).Select(x => $"{new string(' ', 4 * depth)}{x}\n")) + "public func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd n = 7", At("owner or ref"));
        Assert.Equal(string.Empty, At("owner"));
    }

    // As above, of a Type that a requirement gives (`rp-inst/rvm/s-sf-stat-*`): Near's Key asks that A outlives b; A is X.Item at `static` and at n's borrow, so s.y may keep that borrow.
    [Theory]
    [InlineData("uniq", true)]
    [InlineData("ref", false)]
    public void AConstraintOfACalleeRelatesTheOriginsOfAnAssociatedType(string borrow, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n = 8" : string.Empty, Records(
            "contract Keyed\n    associate Key\ncontract Lend\n    associate Item{origin o, origin p} is Copy\n    func item {origin o, origin p} (self: ref/Self, a: Option<ref{o}/i32>, b: Option<ref{p}/i32>) -> Self.Item{o, p}\n" +
            "struct Near<A> {origin b}\n    Self is Keyed\n    associate Keyed.Key is Option<ref{b}/A>\n    public var x: A\n    public var y: ref{b}/i32\n" +
            $"    public init(x: A, y: ref{{b}}/i32)\n        self.x = x@move\n        self.y = y\nfunc run<E is Keyed>(e: {borrow}/E) -> ()\n    return\n" +
            "func go<X is Lend>(x: ref/X) -> i32\n    let m: i32 = 5\n    var n: i32 = 7\n    let q0: Option<ref{static}/i32> = .None\n    var q = q0\n    let k: Option<ref/i32> = .Some(n@ref)\n" +
            $"    var s = Near.init(x.item(q, k), m@ref)\n    run(s@{borrow})\n    let w = s.y\n    n = 8\n    return w@follow\npublic func main() => ()\n"));

    // As above, without an exclusive borrow (`f-repairs/specbound/p4/{q-org,e-day}-*`): Rel's Z publishes `p outlives q`, so its Y, a Cu{q}, may hold what t's p borrows. Where Rel itself states
    // it, a specialization may use the relation in its body (SPEC 8.13.2), and the caller keeps what it gives, also through a function that knows no Rel (`p3/{e-res,e-rmd}-*`).
    [Theory]
    [InlineData("", "func pick<T is Two>(t: ref/T, n: T.Y) -> T.Y\n    return n@move", "pick(t@ref, Cu.init(k@ref))")]
    [InlineData("    p outlives q\n", "func pick<T is Two>(t: ref/T) -> T.Y\n    return $abort(\"no\")\nspecialize func pick<Rel>(t: ref/Rel) -> Cu => Cu.init(t.x)", "pick(t@ref)")]
    [InlineData("    p outlives q\n", "func pick<T is Two>(t: ref/T) -> T.Y\n    return $abort(\"no\")\nspecialize func pick<Rel>(t: ref/Rel) -> Cu => Cu.init(t.x)\nfunc mid<S is Two>(t: ref/S) -> S.Y\n    return pick(t)", "mid(t@ref)")]
    public void AnAssociatedTypeOfACalleesConstraintMayHoldWhatOutlivesIt(string stated, string pick, string call)
    {
        string At(string use) => Records(
            "struct Cu {origin c}\n    Self is Copy\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\ncontract Two\n    associate Y\n    associate Z\n" +
            "struct Rel {origin p, origin q}\n" + stated + "    Self is Two\n    associate Two.Y is Cu{q}\n    associate Two.Z is ref{q}/ref{p}/i32\n    public let x: ref{p}/i32\n    public let y: ref{q}/i32\n" +
            $"    public init(x: ref{{p}}/i32, y: ref{{q}}/i32)\n        self.x = x\n        self.y = y\n{pick}\nfunc g(values: uniq/Array<i32>) -> i32\n    let k: i32 = 5\n" +
            $"    let t = Rel.init(values@follow[0]@ref, k@ref)\n    let b = {call}\n    {use}\n    return n\npublic func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd values@follow = [91]", string.Empty), (At("values@follow = [91]\n    let n = b.v@follow"), At("let n = b.v@follow\n    values@follow = [91]")));
    }

    // SPEC 15.6.4, 8.3.2 (DECISIONS Q114; `g3471/ow/ob/r10/g{c,f,w}-*`, `q1617/or/*`): an `or` of the callee relates nothing, since no body can call a requirement by it, nor does a specialization's
    // take a relation from it (8.13.2); a conjunction relates what each of its parts does. Mark needs `a outlives b`.
    [Theory]
    [InlineData("Mark", true)]
    [InlineData("K9 and Mark", true)]
    [InlineData("Mark or No", false)]
    [InlineData("Mark or Mz", false)]
    public void AnAlternativeOfACalleesConstraintRelatesNothing(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd m = 99" : string.Empty, Records(
            "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n" +
            "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\ncontract Mark\ncontract Mz\ncontract No\ncontract K9\n" +
            "struct Wy<Y>\n    Self is Mark when Y is K\n    Self is Mz when Y is K\n    Self is K9\n    public var y: Y\n    public init(y: Y) => self.y = y@move\n" +
            $"func mv<X is {clause}>(d: uniq/X) -> ()\n    return\nfunc go() -> i32\n    let k = 5\n    var m = 7\n    var d = Wy.init(S.init(m@ref, k@ref))\n    mv(d@uniq)\n    let p = d.y.y\n    m = 99\n    return p@follow\n" +
            "public func main() => ()\n"));

    // The owner's O-1214 (A), its second program (`rp-inst/cl/cl-join-none-v`): Pair<A, B> is Pair<V, V> at the call, and no condition of Same relates the two.
    // Refused since Q-1982: A and B are given together, for Same writes both with its one V, so x may keep n's Loan (SPEC 15.6.4; a known price).
    [Fact]
    public void AConstraintOfACalleeRelatesWhatItsConformanceWritesWithOneName()
        => Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Records(
            "contract Pair<A, B>\nstruct Same<V>\n    Self is Pair<V, V>\nfunc offer<T is Pair<A, B>, A, B>(best: uniq/A, x: B) -> ()\n    return\n" +
            "func go {origin v} (m: ref{v}/i32, n: uniq{v}/Array<i32>) -> i32\n    var x: ref{v}/i32 = m\n    offer<Same<ref{v}/i32>, ref{v}/i32, ref{v}/i32>(x@uniq, n@follow[0]@ref)\n" +
            "    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // SPEC 15.6.4, "the subject and the arguments of a Contract reference" (PLAN G3471; `g3471/p/fa-{fn,cont,swap,tpar}-*`): S states P at a Type of Origin b and at one that a
    // outlives, by W, so what the call gives at Y may stand in X, whichever Constraint asks for it; where W is i32 no condition relates the two.
    [Theory]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: b}", "func run<E is P<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S {origin a, origin b}\n    Self is Q<ref{a}/i32, ref{b}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: b}", "func run<E is Q<Y, X>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S<T> {origin o}\n    Self is P<ref{o}/i32, T>", "Option<ref{o}/T>", "S<ref{a}/i32>{b}", "func run<E is P<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    return", "run(s@ref, x@uniq, n@follow[0]@ref)")]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: b}", "struct G<E is P<X, Y>, X, Y>\n    public init() => ()\n    public func run(self: ref/Self, e: ref/E, x: uniq/X, y: Y) -> () => ()", "let g: G<S{a: a, b: b}, ref{b}/i32, ref{a}/i32> = G.init()\n    g.run(s@ref, x@uniq, n@follow[0]@ref)")]
    public void AConstraintOfACalleeRelatesTheArgumentsOfItsReference(string subject, string related, string given, string callee, string call)
    {
        string At(string bound) => Records(
            $"contract P<X, Y>\n    associate W\ncontract Q<A, B>: P<B, A>\nstruct {subject}\n    associate W is {bound}\n    public init() => ()\n{callee}\n" +
            $"func go {{origin a, origin b}} (s: {given}, m: ref{{b}}/i32, n: uniq{{a}}/Array<i32>) -> i32\n    a outlives b\n" +
            $"    var x: ref{{b}}/i32 = m\n    {call}\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", At(related));
        Assert.Equal(string.Empty, At("i32"));
    }

    // SPEC 8.2.3, 15.6.4 (Q-1482): on t/S the call still gets the relation between P's two arguments from S's conformance alone.
    [Theory]
    [InlineData("Option<ref{b}/ref{a}/i32>", "ComparisonLoanConflict_Kd n@follow = [1, 2]")]
    [InlineData("i32", "")]
    public void AnOwnerLayerPreservesWhatTheConformanceRelatesAtTheCall(string bound, string expected)
        => Assert.Equal(expected, Records(
            "contract P<X, Y>\n    associate W\nstruct S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>\n" +
            $"    associate W is {bound}\n    public init() => ()\nfunc run<E is P<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    return\n" +
            "func go<t/Z> {origin a, origin b} (k: t/Z, s: t/S{a: a, b: b}, m: ref{b}/i32, n: uniq{a}/Array<i32>) -> i32\n    t is owner\n    a outlives b\n" +
            "    var x: ref{b}/i32 = m\n    run(s@ref, x@uniq, n@follow[0]@ref)\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // SPEC 8.2.3, 16.3.3 (Q-1759): the item that a call returns at t/W keeps W's borrow, by W's conformance, and is read back through it.
    [Theory]
    [InlineData("", "")]
    [InlineData("    a = 5\n", "ComparisonLoanConflict_Kd a = 5")]
    public void AnItemTakenThroughAnOwnerLayerKeepsWhatItBorrows(string write, string expected)
        => Assert.Equal(expected, Records(
            "contract Src\n    associate It\n    func get(self: ref/Self) -> Self.It\n    func rd(self: ref/Self, v: Self.It) -> i32\n" +
            "struct W {origin a}\n    Self is Src\n    associate It is ref{a}/i32\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n" +
            "    public func get(self: ref/Self) -> ref{a}/i32 => self.v\n    public func rd(self: ref/Self, v: ref{a}/i32) -> i32 => v@follow\n" +
            "func tk<T is Src>(x: ref/T) -> T.(Src).It\n    return x.get()\nfunc rd<T is Src>(x: ref/T, v: T.(Src).It) -> i32\n    return x.rd(v@move)\n" +
            $"func f<t/Z>(k: t/Z) -> i32\n    t is owner\n    var a: i32 = 2\n    let w = W.init(a@ref)@t\n    let r = tk(w@ref)\n{write}    return rd(w@ref, r@move)\npublic func main() => ()\n"));

    // The same where the Constraint is the condition of a conformance that the callee asks for (`g3471/p/fa-when-i`); with W i32 the same record is false (PLAN G3842).
    [Fact]
    public void AConditionOfAConformanceRelatesTheArgumentsOfItsReference()
        => Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Records(
            "contract P<X, Y>\n    associate W\nstruct S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>\n    associate W is Option<ref{b}/ref{a}/i32>\n    public init() => ()\n" +
            "contract K\nstruct D<E, X, Y>\n    Self is K when E is P<X, Y>\n    public var e: E\n    public var x: X\n    public var y: Y\n" +
            "    public init(e: E, x: X, y: Y)\n        self.e = e@move\n        self.x = x@move\n        self.y = y@move\nfunc run<F is K>(d: uniq/F) -> ()\n    return\n" +
            "func go {origin a, origin b} (s: S{a: a, b: b}, m: ref{b}/i32, n: uniq{a}/Array<i32>) -> i32\n    a outlives b\n    var x: ref{b}/i32 = m\n" +
            "    var d: D<S{a: a, b: b}, ref{b}/i32, ref{a}/i32> = D.init(s@move, m, n@follow[0]@ref)\n    run(d@uniq)\n    x = d.x\n    let r = x\n    n@follow = [1, 2]\n" +
            "    return r@follow\npublic func main() => ()\n"));

    // As above, the owner's O-1214 (A) (`g3471/rv/p/{col-i,col-rev-v,mg-gen-*}`): the condition relates places of the conformance as it is declared. Where the call makes a and b one
    // Origin, X is still related to Y and Y not to X; where it makes K and V one Type, a condition on V relates nothing at K; where it makes c one with both, Y at c reaches no slot
    // that a condition leads on to X (`g3471/rv/r1/life-v`). What an heir's own clauses make one is one Origin of its conformance, whose base's condition relates two (the owner's
    // O-1258 (A): "between two different Origins"; `g3471/rv/r1/inh1-i`). Refused since Q-1982 there: X and Y are given together, for the heir writes both with its one o (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: a}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", true)]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: a}", "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq", false)]
    [InlineData("S<K, V> {origin o}\n    Self is P<ref{o}/i32, K>", "Option<ref{o}/K>", "S<ref{a}/i32, ref{a}/i32>{b}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", true)]
    [InlineData("S<K, V> {origin o}\n    Self is P<ref{o}/i32, K>", "Option<ref{o}/V>", "S<ref{a}/i32, ref{a}/i32>{b}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", false)]
    [InlineData("S {origin a, origin b, origin c}\n    Self is P<ref{b}/i32, ref{c}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a: a, b: a, c: a}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", false)]
    [InlineData("S {origin o}: B{a: o, b: o}\n    public init() => ()\nopen struct B {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "S{a}", "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", true)]
    public void AConditionRelatesThePlacesOfItsDeclaration(string subject, string related, string given, string parameters, string arguments, bool kept)
    {
        var held = given.EndsWith("{b}", StringComparison.Ordinal) ? "b" : "a";
        var origins = given.StartsWith("S{a: ", StringComparison.Ordinal) ? string.Empty : $"a outlives {held}";
        Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>\n    associate W\nstruct {subject}\n    associate W is {related}\n    public init() => ()\nfunc run<E is P<X, Y>, X, Y>(e: ref/E, {parameters}) -> ()\n    return\n" +
            $"func go {{origin a{(held == "b" ? ", origin b" : string.Empty)}}} (s: {given}, m: ref{{{held}}}/i32, n: uniq{{a}}/Array<i32>) -> i32\n    {origins}\n    var x: ref{{{held}}}/i32 = m\n    run(s@ref, {arguments})\n    let r = x\n" +
            "    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));
    }

    // As above, SPEC 15.6.4, the owner's O-1258 (A) (PLAN G3501, G3135; `g3471/ask/p/clause`, `g3471/ev/p`): a relation that the scope of S proves counts as one that S publishes: its own
    // clause, a Field, a Constraint's evidence, an identity, an Owned, a clause of its base or of an heir; and (`g3471/gives/rv/p/{q1n,s12c}-i`) a relation
    // of a reference that names no Origin, an Owned that a Contract's clause supplies. In each what stands at Y outlives what stands at X, all at one lifetime of the call, so y's
    // Loan reaches x, and what is given at X never reaches a slot at Y.
    [Theory]
    [InlineData("struct S {origin a, origin b}\n    a outlives b\n    Self is P<ref{b}/i32, ref{a}/i32>", "S{a: a, b: a}", "a outlives a")]
    [InlineData("struct S<K> {origin b}\n    Self is P<ref{b}/i32, K>\n    public let v: ref{b}/K", "S<ref{a}/i32>{a}", "a outlives a")]
    [InlineData("struct S<Z is Mix<A, B>, A, B>\n    Self is P<B, A>", "S<M{a: a, b: a}, ref{a}/i32, ref{a}/i32>", "a outlives a")]
    [InlineData("struct S<Z is Mix<A, B>, A, B>\n    Self is P<B, A>", "S<M{a: a, b: a}, F, G>", "")]
    [InlineData("struct S<Z, A, B, C>\n    Self is P<B, A> when C is B, Z is Mix<A, C>", "S<M{a: a, b: a}, ref{a}/i32, ref{a}/i32, ref{a}/i32>", "a outlives a")]
    [InlineData("struct S<A, B>\n    Self is P<A, B> when B is Owned", "S<ref{a}/i32, ref{a}/i32>", "a outlives static")]
    [InlineData("struct S<A, B is Owned>\n    Self is P<A, B>", "S<ref{a}/i32, ref{a}/i32>", "a outlives static")]
    [InlineData("open struct R {origin a, origin b}\n    a outlives b\n    Self is P<ref{b}/i32, ref{a}/i32>\n    associate W is i32\n    protected init() => ()\nstruct S {origin c, origin d}: R{a: c, b: d}", "S{c: a, d: a}", "a outlives a")]
    [InlineData("open struct R {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>\n    associate W is i32\n    protected init() => ()\nstruct S {origin c, origin d}: R{a: c, b: d}\n    c outlives d", "S{c: a, d: a}", "a outlives a")]
    [InlineData("contract KJ\n    associate I\n    associate J\nstruct Mj {origin a, origin b}\n    a outlives b\n    Self is KJ\n    associate I is ref{a}/i32\n    associate J is ref{b}/i32\n    public init() => ()\nstruct S<Z is KJ>\n    Self is P<Z.J, Z.I>", "S<Mj{a: a, b: a}>", "a outlives a")]
    [InlineData("contract Own<B is Owned>\nstruct Ow<B is Owned>\n    Self is Own<B>\n    public init() => ()\nstruct S<Z is Own<B>, A, B>\n    Self is P<A, B>", "S<Ow<ref{a}/i32>, ref{a}/i32, ref{a}/i32>", "a outlives static")]
    public void WhatTheScopeOfAConformanceProvesRelatesTheArgumentsOfItsReference(string subject, string given, string origins)
    {
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref"));
        Assert.Equal(string.Empty, Scoped(subject, given, origins, "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq"));
    }

    // As above, of the ways that may serve the call (SPEC 8.9.2): a relation counts where each of two paths proves it over the scope's clause (`g3471/gives/rv/p/a1-i`), and where each of
    // two references that differ by Origins alone does (`g3471/gives/rv/p/rr1-i`).
    [Theory]
    [InlineData("U is Mix<ref{a}/i32, ref{b}/i32>", true)]
    [InlineData("U is Mix<ref{b}/i32, ref{b}/i32>", false)]
    public void ARelationThatOnePathLacksRelatesNoArguments(string condition, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            "contract A1<X, Y>: P<X, Y>\ncontract B1<X, Y>: P<X, Y>\nstruct S<T, U> {origin a, origin c, origin b}\n    c outlives b\n    Self is A1<ref{b}/i32, ref{a}/i32> when T is Mix<ref{a}/i32, ref{c}/i32>\n" +
            $"    Self is B1<ref{{b}}/i32, ref{{a}}/i32> when {condition}",
            "S<M{a: a, b: a}, M{a: a, b: a}>{a: a, c: a, b: a}",
            "a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    [Theory]
    [InlineData("\n    c outlives b", true)]
    [InlineData("", false)]
    public void ARelationThatOneReferenceLacksRelatesNoArguments(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"contract Q<X, Y>\ncontract Q1<X, Y>: Q<X, Y>\ncontract Q2<X, Y>: Q<X, Y>\nstruct S {{origin a, origin c, origin b}}\n    a outlives b{clause}\n" +
            "    Self is Q1<ref{b}/i32, ref{a}/i32>\n    Self is Q2<ref{b}/i32, ref{c}/i32>\n    Self is P<i32, i32>",
            "S{a: a, c: a, b: a}",
            "a outlives a",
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
            "contract Zz9\nstruct Mz {origin a, origin b}\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    associate V is Option<ref{b}/ref{a}/i32>\n    Self is Zz9\n    public init() => ()\n" +
            "struct S<D is Mix<ref{a}/i32, ref{b}/i32> or Zz9> {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>",
            $"S<{type}{{a: a, b: a}}>{{a: a, b: a}}",
            "a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, SPEC 8.3.2 (`g3471/gives/rv/p/s9-i`): what Z is SameT<A, B> supplies. Refused since Q-1982 without the identity too: A and B are given together by that Constraint of S (SPEC 15.6.4; a
    // known price).
    [Theory]
    [InlineData(" is B", true)]
    [InlineData("", true)]
    public void AnIdentityThatAContractSuppliesRelatesTheArguments(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"contract SameT<A{clause}, B>\nstruct Eq<A>\n    Self is SameT<A, A>\n    public init() => ()\nstruct S<Z is SameT<A, B>, A, B>\n    Self is P<A, B>",
            "S<Eq<ref{a}/i32>, ref{a}/i32, ref{a}/i32>",
            "a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, with many places beside those of the relation (PlacesApart; `g3471/gives/rv/p/e65{w-i,n-v}`): each stands by itself, and past FlowBound the call is Unsupported.
    [Theory]
    [InlineData("Z is Mix<A, B>", 70, "ComparisonLoanConflict_Kd n@follow = [1, 2]")]
    [InlineData("Z is Mix<A, A>", 70, "")]
    [InlineData("Z is Mix<A, B>", 1100, "Unsupported_Kd run(e, x@uniq, n@follow[0]@ref)")]
    public void ManyPlacesLoseNoRelationOfTheScope(string clause, int places, string records)
        => Assert.Equal(records, Scoped(
            $"struct S<Big, {clause}, A, B>\n    Self is P<B, A>",
            $"S<(ref{{a}}/i32, {string.Join(", ", Enumerable.Repeat("ref{a}/i32", places - 1))}), M{{a: a, b: a}}, ref{{a}}/i32, ref{{a}}/i32>",
            "a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref"));

    // As above, two parameters that are one Function Type at the call (`g3471/gives/rv/p/fn1-i`). Refused since Q-1982 also where nothing relates A and B: the
    // Origin of the one Function Type that the call gives both is one name there; of two Function Types at two Origins each has its own.
    [Theory]
    [InlineData("Z is Mix<A, B>", true)]
    [InlineData("Z is Mix<A, A>", true)]
    public void TheFixedOriginsOfAFunctionTypeAreOneNameForBoth(string clause, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(
            $"struct F {{origin a, origin b}}\n    Self is Mix<() -> ref{{a}}/i32, () -> ref{{b}}/i32>\n    associate V is Option<ref{{b}}/ref{{a}}/i32>\n    public init() => ()\nstruct S<{clause}, A, B>\n    Self is P<B, A>",
            "S<F{a: a, b: a}, () -> ref{a}/i32, () -> ref{a}/i32>",
            "a outlives a",
            "x: uniq/X, y: Y",
            "x@uniq, n@follow[0]@ref",
            "P<() -> X, () -> Y>"));

    // As above, what stands at one Origin or one Type parameter of the conformance (`g3471/gives/p/own-one-*`, `g3471/ev/p/one-v`, `g3471/rv/r1/{inh1,whn1}-*`,
    // `g3471/gives/rv3/p/{sh1,nat6}-v`, `g3471/gives/p/{eq-one,c-own2}-p`). Refused since Q-1982, whatever the scope proves of it: X and Y are given together, for the conformance writes both with
    // one name, so what stands at the one reaches the other either way (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("contract Source\n    associate Item\nstruct Walk {origin k}\n    Self is Source\n    associate Item is ref{k}/i32\n    public init() => ()\nstruct S<I is Source, T>\n    I.Item is T\n    Self is P<T, T>", "S<Walk{a}, ref{a}/i32>", "a outlives a")]
    [InlineData("struct S {origin o, origin q}\n    o outlives q\n    q outlives o\n    Self is P<ref{o}/i32, ref{o}/i32>", "S{o: a, q: a}", "a outlives a")]
    [InlineData("struct S<T> {origin o}\n    Self is P<T, T> when T is ref{o}/i32", "S<ref{a}/i32>{a}", "a outlives a")]
    [InlineData("struct S<T, U>\n    Self is P<T, T> when T is Owned, U is Owned", "S<ref{a}/i32, ref{a}/i32>", "a outlives static")]
    [InlineData("struct S {origin a}\n    Self is P<ref{a}/i32, ref{a}/i32>", "S{a}", "a outlives a")]
    [InlineData("struct S<B>\n    Self is P<B, B> when B is Owned", "S<ref{a}/i32>", "a outlives static")]
    [InlineData("struct S<B is Owned>\n    Self is P<B, B>", "S<ref{a}/i32>", "a outlives static")]
    [InlineData("struct S<Z> {origin o}\n    Self is P<ref{o}/i32, ref{o}/i32> when Z is Mix<ref{o}/i32, ref{o}/i32>", "S<M{a: a, b: a}>{a}", "a outlives a")]
    [InlineData("open struct R {origin a, origin b}\n    a outlives b\n    Self is P<ref{b}/i32, ref{a}/i32>\n    associate W is i32\n    protected init() => ()\nstruct S {origin o}: R{a: o, b: o}", "S{a}", "a outlives a")]
    public void WhatStandsAtOneOriginOfAConformanceIsRelated(string subject, string given, string origins)
    {
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, "x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref"));
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, "x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq"));
    }

    // As above: two Origins or Type parameters are two names also where the scope makes them one, and so is a projection beside the parameter that it is (`g3471/gives/pair/p/nb5{u-i,w-v}`,
    // `g3471/gives/rv3/p/nb5-v`): what stands at the one reaches the other either way, also through a third argument (`tri-uniq-i`). Without `relation` nothing relates them, but in the
    // last two rows (`toX`, `toY`: what then takes), refused since Q-1982, for X and Y are given together by the reference (SPEC 15.6.4; a known price): `static`, which S writes for X, outlives o by
    // itself, and Q<T, U, T> has its one T at both.
    [Theory]
    [InlineData("struct S<T, U is T>\n    Self is P<T, U>", " is T", "S<ref{a}/i32, ref{a}/i32>", "a outlives a", "P<X, Y>")]
    [InlineData("struct S {origin o, origin q}\n    o outlives q\n    q outlives o\n    Self is P<ref{o}/i32, ref{q}/i32>", "\n    o outlives q\n    q outlives o", "S{o: a, q: a}", "a outlives a", "P<X, Y>")]
    [InlineData("contract Source\n    associate Item\nstruct Walk {origin k}\n    Self is Source\n    associate Item is ref{k}/i32\n    public init() => ()\nstruct S<I is Source, T>\n    I.Item is T\n    Self is P<T, I.Item>", "\n    I.Item is T", "S<Walk{a}, ref{a}/i32>", "a outlives a", "P<X, Y>")]
    [InlineData("contract Source\n    associate Item\nstruct Walk {origin k}\n    Self is Source\n    associate Item is ref{k}/i32\n    public init() => ()\nstruct S<I is Source, T>\n    Self is P<T, I.Item> when I.Item is T", " when I.Item is T", "S<Walk{a}, ref{a}/i32>", "a outlives a", "P<X, Y>")]
    [InlineData("struct S {origin o}\n    o outlives static\n    Self is P<ref{static}/i32, ref{o}/i32>", "\n    o outlives static", "S{a}", "a outlives static", "P<X, Y>", false, true)]
    [InlineData("contract Q<X, Z, Y>\nstruct S<T, U is T>\n    Self is Q<T, U, T>\n    Self is P<i32, i32>", " is T", "S<ref{a}/i32, ref{a}/i32>", "a outlives a", "Q<X, X, Y>", true, true)]
    public void TwoNamesThatTheScopeMakesOneAreRelated(string subject, string relation, string given, string origins, string asked, bool toX = false, bool toY = false)
    {
        foreach (var (parameters, arguments, kept) in new[] { ("x: uniq/X, y: Y", "x@uniq, n@follow[0]@ref", toX), ("x: X, y: uniq/Y", "n@follow[0]@ref, x@uniq", toY) })
        {
            Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Scoped(subject, given, origins, parameters, arguments, asked));
            Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Scoped(subject.Replace(relation, string.Empty, StringComparison.Ordinal), given, origins, parameters, arguments, asked));
        }
    }

    // As above, an argument that has a name at two of its places has it at each (`g3471/gives/rv4/p/{da1,da1c,da2,da2c,db1}-*`): the first of the two and the second are read alike.
    [Theory]
    [InlineData("a outlives b", "ref{b}/i32, (ref{a}/i32, ref{a}/i32)", "X, (Y, Z)", "n@follow[0]@ref, m")]
    [InlineData("a outlives b", "ref{b}/i32, (ref{a}/i32, ref{a}/i32)", "X, (Y, Z)", "m, n@follow[0]@ref")]
    [InlineData("a outlives b", "(ref{b}/i32, ref{b}/i32), ref{a}/i32", "(X, V), Y", "n@follow[0]@ref, m")]
    [InlineData("a outlives b", "(ref{b}/i32, ref{b}/i32), ref{a}/i32", "(V, X), Y", "n@follow[0]@ref, m")]
    [InlineData("a outlives b\n    b outlives a", "(ref{a}/i32, ref{a}/i32), (ref{a}/i32, ref{b}/i32)", "(V, X), (Y, Z)", "m, n@follow[0]@ref")]
    public void AnArgumentHasANameAtEachOfItsPlaces(string relation, string stated, string asked, string arguments)
    {
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", Records(Text($"\n    {relation}")));
        Assert.Equal(string.Empty, Records(Text(string.Empty)));

        string Text(string clause)
            => $"contract P<X, Y>\nstruct S {{origin a, origin b}}{clause}\n    Self is P<{stated}>\n    public init() => ()\nfunc run<E is P<{asked}>, V, X, Y, Z>(e: ref/E, v: uniq/V, x: uniq/X, y: Y, z: Z) -> ()\n" +
                "    return\nfunc go {origin a} (e: ref/S{a: a, b: a}, m: ref{a}/i32, n: uniq{a}/Array<i32>) -> i32\n    var v: ref{a}/i32 = m\n" +
                $"    var x: ref{{a}}/i32 = m\n    run(e, v@uniq, x@uniq, {arguments})\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n";
    }

    // As above, two Origins inside one Type parameter are two names (`g3471/gives/pair/p/wide-{own,none}-v`): what y has at the first of T reaches x at the second where T is Owned.
    [Theory]
    [InlineData(" when T is Owned", true)]
    [InlineData("", false)]
    public void TwoOriginsInsideOneTypeParameterAreTwoNames(string condition, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>\nstruct S<T>\n    Self is P<T, T>{condition}\n    public init() => ()\nfunc run<E is P<X, Y>, X, Y>(e: ref/E, x: uniq/X, y: Y) -> ()\n    return\n" +
            "func go {origin a, origin b} (e: ref/S<(ref{a}/i32, ref{b}/i32)>, m: ref{a}/i32, z: ref{b}/i32, n: uniq{a}/Array<i32>) -> i32\n    a outlives static\n    b outlives static\n" +
            "    var x: (ref{a}/i32, ref{b}/i32) = (m, z)\n    run(e, x@uniq, (n@follow[0]@ref, z))\n    let r = x.1\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, the subject's associated Type at the place of an argument, in an adapter over a source of T (`g3471/gives/pair/p/as-{cmp-v,put-i}`). Refused since Q-1982 also
    // where no requirement gives the one to the other: X and E.U are given together, for Map writes both with its one T (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("a: ref/X, b: ref/Self.U", "a: ref/T, b: ref/T", "()", "x@follow@ref, y@ref", true)]
    [InlineData("a: uniq/X, b: Self.U", "a: uniq/T, b: T", "a@follow = b@move", "x@move, y@move", true)]
    public void AnAssociatedTypeAtThePlaceOfAnArgumentIsRelatedByRequirements(string required, string parameters, string body, string arguments, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract Source\n    associate Item\ncontract Sink<X>\n    associate U\n    func take(self: ref/Self, {required}) -> ()\nstruct Walk {{origin k}}\n    Self is Source\n    associate Item is ref{{k}}/i32\n" +
            $"    public init() => ()\nstruct Map<I is Source, T>\n    I.Item is T\n    Self is Sink<T>\n    associate U is T\n    public func take(self: ref/Self, {parameters}) -> () => {body}\n    public init() => ()\n" +
            $"func run<E is Sink<X>, X>(e: ref/E, x: uniq/X, y: E.U) -> ()\n    e.take({arguments})\n" +
            "func go {origin a} (e: ref/Map<Walk{a}, ref{a}/i32>, m: ref{a}/i32, n: uniq{a}/Array<i32>) -> i32\n    var x: ref{a}/i32 = m\n    run(e, x@uniq, n@follow[0]@ref)\n" +
            "    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, SPEC 15.6.4 (2) (`k-owner/w694/put/{put-one-i,put-none-v}`): the conformance has one Origin at both arguments, and the Constraint asks `static` at the second. Accepted since Q-1982 with a
    // requirement that takes a value at the one and a borrow at the other too, and no run can do harm: no clause of `run` names Z, so its body has nothing that takes z.
    [Theory]
    [InlineData("\n    func put(y: X, w: uniq/Y)", "    public func put(y: ref{o}/i32, w: uniq/ref{o}/i32) => ()\n", false)]
    [InlineData("", "", false)]
    public void OneOriginAtTwoArgumentsReachesNothingThatNoClauseNames(string required, string body, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<X, Y>{required}\nstruct S {{origin o}}\n    Self is P<ref{{o}}/i32, ref{{o}}/i32>\n{body}    public init() => ()\n" +
            "func run<E is P<Y, ref{static}/i32>, Y, Z>(e: ref/E, y: Y, z: uniq/Z) -> ()\n    return\n" +
            "func go {origin a} (e: ref/S{a}, m: ref{a}/i32, n: uniq{a}/Array<i32>) -> i32\n    a outlives static\n    var x: ref{a}/i32 = m\n" +
            "    run(e, n@follow[0]@ref, x@uniq)\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n"));

    // As above, SPEC 8.2.3 (PLAN G3507; `g3471/rv/p/{aprojg,sprojg}-*`): the reference that the call asks by and the one that the conformance states are read by the premises of the
    // caller, which alone resolve F.I. Where W is i32 nothing relates the two.
    [Theory]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "x: uniq/F.I, y: Y", "P<F.I, Y>", "S{a: a, b: b}", "F.I is ref{b}/i32")]
    [InlineData("S {origin a, origin b}\n    Self is P<ref{b}/i32, ref{a}/i32>", "Option<ref{b}/ref{a}/i32>", "x: uniq/X, y: F.I", "P<X, F.I>", "S{a: a, b: b}", "F.I is ref{a}/i32")]
    [InlineData("S<T is K> {origin o}\n    Self is P<ref{o}/i32, T.I>", "Option<ref{o}/T.I>", "x: uniq/X, y: Y", "P<X, Y>", "S<F>{b}", "F.I is ref{a}/i32")]
    public void AConformancesReferenceIsReadByTheCallersPremises(string subject, string related, string parameters, string asked, string given, string premises)
    {
        string At(string bound) => Records(
            $"contract K\n    associate I\ncontract P<X, Y>\n    associate W\nstruct {subject}\n    associate W is {bound}\n    public init() => ()\n" +
            $"func run<E is {asked}, F is K, X, Y>(e: ref/E, f: ref/F, {parameters}, z: ref/(X, Y)) -> ()\n    return\n" +
            $"func go<F is K> {{origin b, origin a}} (s: ref/{given}, f: ref/F, z: ref/(ref{{b}}/i32, ref{{a}}/i32), m: ref{{b}}/i32, n: uniq{{a}}/Array<i32>) -> i32\n    {premises}\n    a outlives b\n" +
            "    var x: ref{b}/i32 = m\n    run(s, f, x@uniq, n@follow[0]@ref, z)\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd n@follow = [1, 2]", At(related));
        Assert.Equal(string.Empty, At("i32"));
    }

    // As above, SPEC 15.3.5, 15.6 (`g3471/ex/short-arg-*`): the condition reaches a slot in an argument. One that no Field shows is invariant, so p's stays its parameter's fixed Origin wherever p is moved, and
    // the Loan put there is live to the end; a Field shows M covariant, and what the body builds has a slot of its own.
    [Theory]
    [InlineData("public init() => ()", "p@move", true)]
    [InlineData("public var v: ref{o}/i32\n    public init(v: ref{o}/i32) => self.v = v", "p@move", false)]
    [InlineData("public init() => ()", "M.init()", false)]
    public void AConditionReachesASlotOfAnArgument(string member, string value, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<Y, Z>\n    associate W\nstruct M {{origin o}}\n    {member}\nstruct S {{origin a, origin b}}\n    Self is P<ref{{a}}/i32, M{{b}}>\n    associate W is Option<ref{{b}}/ref{{a}}/i32>\n" +
            "func run<E is P<Y, Z>, Y, Z>(e: ref/E, z: uniq/Z, y: Y) -> ()\n    return\nfunc go {origin b, origin a} (s: ref/S{a: a, b: b}, p: M{b}, n: uniq{a}/Array<i32>) -> ()\n" +
            $"    a outlives b\n    var q: M{{b}} = {value}\n    run(s, q@uniq, n@follow[0]@ref)\n    n@follow = [1, 2]\npublic func main() => ()\n"));

    // As above at the subject's own slot (`g3471/ex/short-moved-*`). Refused since Q-1982 without W too: y's Type and the slot a are given together, for S writes a in its
    // reference (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("    associate W\n", "public init() => ()", true)] // refused before
    [InlineData("    associate W\n", "public var v: ref{a}/i32\n    public var w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w", false)]
    [InlineData("", "public init() => ()", true)]
    public void AConditionReachesASlotOfItsSubject(string associated, string member, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            $"contract P<Y>\n{associated}struct S {{origin a, origin b}}\n    Self is P<ref{{a}}/i32>\n{(associated.Length == 0 ? string.Empty : "    associate W is Option<ref{b}/ref{a}/i32>\n")}    {member}\n" +
            "func run<E is P<Y>, Y>(e: uniq/E, y: Y) -> ()\n    return\nfunc go {origin a} (s: S{a: a}, n: uniq{a}/Array<i32>) -> ()\n    a outlives s.b\n" +
            "    var q: S{a: a, b: s.b} = s@move\n    run(q@uniq, n@follow[0]@ref)\n    n@follow = [1, 2]\npublic func main() => ()\n"));

    // As above, SPEC 8.9.2 (`g3471/p/pt-{mix,free}-*`): of the paths that the use has, whatever their order, what each needs is related at X, a Type with both places: x.w may hold what x.v does.
    [Theory]
    [InlineData("Self is A<T> when T is Mix", "Self is B<T> when K is Copy, T is Mix", true)]
    [InlineData("Self is B<T> when K is Copy, T is Mix", "Self is A<T> when T is Mix", true)]
    [InlineData("Self is A<T> when T is Mix", "Self is B<T> when K is Copy", false)]
    [InlineData("Self is B<T> when K is Copy", "Self is A<T> when T is Mix", false)]
    public void AConstraintOfACalleeRelatesTheArgumentsByWhatEachPathNeeds(string one, string other, bool kept)
        => Assert.Equal(kept ? "ComparisonLoanConflict_Kd n@follow = [1, 2]" : string.Empty, Records(
            "contract Mix\n    associate W\nstruct S {origin a, origin b}\n    Self is Copy\n    Self is Mix\n    associate Mix.W is Option<ref{b}/ref{a}/i32>\n    public var v: ref{a}/i32\n    public var w: ref{b}/i32\n" +
            "    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\ncontract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\n" +
            $"struct D<T, K>\n    {one}\n    {other}\n    public var t: Option<T>\n    public var k: Option<K>\n    public init(t: Option<T>, k: Option<K>)\n        self.t = t@move\n        self.k = k@move\n" +
            "func need<E is P<X>, X>(d: ref/E, x: uniq/X) -> ()\n    return\nfunc go {origin b, origin a} (d: ref/D<S{a: a, b: b}, i32>, m: ref{b}/i32, n: uniq{a}/Array<i32>) -> i32\n    a outlives b\n" +
            "    var x: S{a: a, b: b} = S.init(n@follow[0]@ref, m)\n    need(d, x@uniq)\n    let q = x.w\n    n@follow = [1, 2]\n    return q@follow\npublic func main() => ()\n"));

    // SPEC 15.6.1, 15.6.4, 8.9.2 (PLAN G2242; `g2677/review3/p/ty-i`): the record of put at Wr<S{..}, ..> reads what the formation of its Self needs: the
    // evidence for Wr's own Constraint, `a outlives b`, which lets mix store x in *o, so r keeps c's Loan, however many paths S has to Mix.
    [Theory]
    [InlineData("    Self is Mix<ref{a}/i32, ref{b}/i32>\n")]
    [InlineData("    Self is Ma<ref{a}/i32, ref{b}/i32>\n    Self is Mb<ref{a}/i32, ref{b}/i32>\n")]
    [InlineData("    Self is Mix<ref{a}/i32, ref{b}/i32>\n    Self is Ma<ref{a}/i32, ref{b}/i32>\n")]
    public void ARecordReadsTheFormationOfItsSelf(string conformances)
    {
        const string Head = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
            "    func mix(self: ref/Self, o: uniq/B, x: A, w: Option<Self.W>)\ncontract Ma<A, B>: Mix<A, B>\ncontract Mb<A, B>: Mix<A, B>\nstruct Wr<X is Mix<A, B>, A, B>\n    Self is Tg<A, B>\n" +
            "    public func put(self: ref/Self, o: uniq/B, x: A) => self.v.mix(o@move, x@move, .None)\n    public let v: X\n    public init(v: X) => self.v = v@move\nstruct S {origin a, origin b}\n";
        const string Tail = "    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n" +
            "        self.v = v\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "    public func mix(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32, w: Option<Option<ref{b}/ref{a}/i32>>) => o@follow = x\n" +
            "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
            "func g {origin p, origin q} (s: ref/Wr<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>, m: ref{q}/i32, c: uniq{p}/Array<i32>) -> i32\n    p outlives q\n" +
            "    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow[0]@ref)\n";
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
        var s = "S<Kk{c: p, d: q}, ref{p}/i32, ref{q}/i32>";
        var self = nested ? $"Two<{s}, ref{{p}}/i32, ref{{q}}/i32>" : s;
        var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Base<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
            "    func mix(self: ref/Self, o: uniq/B, x: A, w: Option<Self.W>)\ncontract M1<A, B>: Base<A, B>\ncontract M2<A, B>: Base<A, B>\ncontract M3<A, B>: Base<A, B>\n" +
            "contract Fw<A, B>\n    func go(self: ref/Self, o: uniq/B, x: A)\ncontract FM1<A, B>: Fw<A, B>\ncontract FM2<A, B>: Fw<A, B>\ncontract FM3<A, B>: Fw<A, B>\n" +
            "contract Gw<A, B>\n    func run(self: ref/Self, o: uniq/B, x: A)\ncontract GM1<A, B>: Gw<A, B>\ncontract GM3<A, B>: Gw<A, B>\n" +
            "struct Kk {origin c, origin d}\n    Self is M1<ref{c}/i32, ref{d}/i32>\n    Self is M2<ref{c}/i32, ref{d}/i32>\n    public let v: ref{c}/i32\n    public let w: ref{d}/i32\n" +
            "    public func mk(self: ref/Self) -> Option<ref{d}/ref{c}/i32> => .None\n" +
            "    public func mix(self: ref/Self, o: uniq/ref{d}/i32, x: ref{c}/i32, w: Option<Option<ref{d}/ref{c}/i32>>) => o@follow = x\n" +
            "struct S<E, A, B>\n" + string.Concat(clauses.Select(static x => $"    Self is F{x}<A, B> when E is {x}<A, B>\n")) + "    public let e: E\n" +
            "    public func go(self: ref/Self, o: uniq/B, x: A)\n        E is Base<A, B>\n        self.e.mix(o@move, x@move, .None)\n" +
            "struct Two<E, A, B>\n" + string.Concat(clauses.Where(static x => x != "M2").Select(static x => $"    Self is G{x}<A, B> when E is F{x}<A, B>\n")) + "    public let e: E\n" +
            "    public func run(self: ref/Self, o: uniq/B, x: A)\n        E is Fw<A, B>\n        self.e.go(o@move, x@move)\n" +
            $"struct Wr<X is {(nested ? "Gw" : "Fw")}<A, B>, A, B>\n    Self is Tg<A, B>\n    public let v: X\n" +
            $"    public func put(self: ref/Self, o: uniq/B, x: A) => self.v.{(nested ? "run" : "go")}(o@move, x@move)\n" +
            "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
            $"func g {{origin p, origin q}} (s: ref/Wr<{self}, ref{{p}}/i32, ref{{q}}/i32>, m: ref{{q}}/i32, c: uniq{{p}}/Array<i32>) -> i32\n    p outlives q\n" +
            "    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow[0]@ref)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    return r@follow\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.4 (PLAN G2677): what the handed put of `Wr<.., D>` may keep by the paths, separated by `|`, that make it
    // a Tg, whatever their order. X is Mix<A, B> owes `a outlives b`, X is Mark nothing. A condition proven by judgment (D is Copy) or built
    // in leaves the others' evidence owed (owed: r may hold c's Loan; the first six rows were accepted before); a Refuted one, an Array's
    // Copy, leaves no path; one that only a use proves (D is Owned where g states that w is static, a Callable by g's p outlives q) adds
    // nothing beside a path that owes nothing. Such a path frees the call of what no record read before, also where evidence itself has it
    // (In2); In6 owes what its Type's own Constraint does (PLAN G2923), so it frees none of the path beside it. X is Mx2<A, B> owes the
    // converse, `b outlives a`, so beside it no path that is left gives put what each proves (PLAN G2923). Nor does a Callable beside it (accepted since Q-1982): one put serves both paths
    // and can call D under neither, so no run can do harm (`k-owner/guard/trial/gt2/two-call-i`: NotCallable_Kd). Several conformances
    // of D that differ by Origins alone (Nq, Ng) are as several paths, in any order, each owing the identity of its reference with the asked
    // one (8.2.3); G2 at the asked one frees the call. A supply that grows at each level (Gr<Bo<..>> by Dq) is read as far as the free path
    // beside it (8.3.3). Beside `X is Mix<A, B>, D is Copy` the path by `D is Owned` counts also where the record's key, which knows no premise of
    // g, leaves it open: one put serves both paths and is checked under each. KA and KB give one conformance to Kz<i32> (Two), so its paths are
    // read together too. The Copy of a Tuple, of an array and of an Option of one rests on that of its parts (SPEC 3.5.2, PLAN G3105). A clause relates
    // A and B only where it writes both: what D's own evidence owes stands at D's arguments, which the call alone makes A and B (PLAN G3471, the owner's O-1082 (A)).
    [Theory]
    [InlineData("D is Copy, X is Mix<A, B>", "(Cy<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>, i32)", true)]
    [InlineData("D is Np, X is Mix<A, B>", "In1<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>", true)]
    [InlineData("D is Ng<A>, X is Mix<A, B>", "In5<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32>", true)]
    [InlineData("D is Copy", "(Cy<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>, i32)", false)]
    [InlineData("D is Copy", "[2 of Cy<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>]", false)]
    [InlineData("D is Copy", "Option<(i32, Cy<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>)>", false)]
    [InlineData("D is Copy|X is Mark", "(Cy<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>, i32)", false)]
    [InlineData("X is Mix<A, B>, D is Copy|D is Owned", "ref{w}/i32", false)] // refused before
    [InlineData("X is Mix<A, B>, D is Copy|D is Owned, X is Mix<A, B>", "ref{w}/i32", true)]
    [InlineData("D is Kz<i32>", "Two<ref{w}/i32, S{a: p, b: q}, ref{p}/i32, ref{q}/i32, i32, i32>", false)] // refused before
    [InlineData("D is Kz<i32>", "Tw2<ref{w}/i32, S{a: p, b: q}, ref{p}/i32, ref{q}/i32, i32, i32>", false)]
    [InlineData("D is Copy, X is Mix<A, B>", "i32", true)]
    [InlineData("X is Mix<A, B>, D is Owned", "i32", true)]
    [InlineData("D is PrimitiveInteger, X is Mix<A, B>", "i32", true)]
    [InlineData("D is Equatable, D is Sealed, X is Mix<A, B>", "(i32, i32)", true)]
    [InlineData("D is Copy, X is Mix<A, B>|D is Owned, X is Mix<A, B>", "i32", true)]
    [InlineData("D is Copy, X is Mix<A, B>|D is Owned, X is Mix<A, B>", "Array<i32>", true)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mix<A, B>", "ref{q}/i32", true)]
    [InlineData("D is Copy, X is Mix<A, B>|X is Mark", "i32", false)]
    [InlineData("D is Copy, X is Mix<A, B>|X is Mark", "Array<i32>", false)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mark", "ref{q}/i32", false)]
    [InlineData("X is Mix<A, B>|X is Dep<Wr<X, A, B, D>, A, B>", "i32", true)]
    [InlineData("D is Np", "In1<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>", false)]
    [InlineData("D is Sealed, D is Np", "In1<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>", false)]
    [InlineData("D is Sealed, D is Np", "In2<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>", false)]
    [InlineData("D is Owned, X is Mix<A, B>|X is Mx2<A, B>", "ref{static}/i32", false)] // refused before
    [InlineData("D is Owned, X is Mix<A, B>|X is Mx2<A, B>", "i32", false)] // refused before
    [InlineData("D is Owned, X is Mix<A, B>|X is Mark", "ref{w}/i32", false)]
    [InlineData("D is Callable<(uniq/B, A) -> ()>, X is Mix<A, B>|X is Mx2<A, B>", "(uniq/ref{q}/i32, ref{q}/i32) -> ()", false)]
    [InlineData("D is Nq<X, A, B>", "In3<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{p}/i32, ref{q}/i32>", true)]
    [InlineData("D is Nq<X, A, B>", "In3<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32, ref{q}/i32>", true)]
    [InlineData("D is Nq<X, A, B>, X is Mark", "In3<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32, ref{q}/i32>", true)]
    [InlineData("D is Ng<A>", "In4<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32>", false)]
    [InlineData("D is Ng<A>", "In5<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32>", false)]
    [InlineData("D is Ng<A>", "In5<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{p}/i32>", false)]
    [InlineData("D is Tg<A, B>, X is Mix<A, B>|D is Tg<A, B>", "In6<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>", true)]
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
                "contract Mark\ncontract Mk<A>\ncontract Np\ncontract N1: Np\ncontract N2: Np\ncontract Dep<E is Tg<A, B>, A, B>\n" +
                "contract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Mx2<A, B>\n    associate W2\n    func mk2(self: ref/Self) -> Self.W2\n" +
                "contract Nq<X is Mix<A, B>, A, B>\ncontract Q1<X, A, B>: Nq<X, A, B>\ncontract Q2<X, A, B>: Nq<X, A, B>\ncontract Ng<A>\ncontract G1<A>: Ng<A>\ncontract G2<A>: Ng<A>\n" +
                "contract Dq<E is Np>\nstruct Bo<T>\n    Self is Mark\n    Self is Dq<Gr<Bo<Bo<T>>>>\n    public let n: i32\nstruct Gr<X>\n    Self is N1 when X is Dq<Gr<Bo<X>>>\n    Self is N2 when X is Mark\n    public let n: i32\n" +
                "struct In3<T, A, B, C, E>\n    Self is Q1<T, A, B> when T is Mix<A, B>\n    Self is Q2<T, C, E> when T is Mix<C, E>\n    public let t: T\n" +
                "struct In4<T, A, B, C>\n    Self is G1<A> when T is Mix<A, B>\n    Self is G2<C> when T is Mark\n    public let t: T\nstruct In5<T, A, B, C>\n    Self is G2<C> when T is Mark\n    Self is G1<A> when T is Mix<A, B>\n    public let t: T\n" +
                "struct In1<T, A, B>\n    Self is N1 when T is Mix<A, B>\n    public let t: T\nstruct In2<T, A, B>\n    Self is N1 when T is Mix<A, B>\n    Self is N2 when T is Mark\n    public let t: T\n" +
                "struct In6<T is Mix<A, B>, A, B>\n    Self is Tg<A, B>\n    public let t: T\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "struct Cy<T, A, B>\n    Self is Copy when T is Mix<A, B>\n    public let n: i32\n" +
                "contract Kz<Z>\ncontract KA<Z>: Kz<Z>\ncontract KB<Z>: Kz<Z>\n" + string.Concat(new[] { ("Two", string.Empty), ("Tw2", ", Y is Mix<A, B>") }.Select(static x =>
                    $"struct {x.Item1}<L, Y, A, B, U, R>\n    Self is KA<U> when L is Owned{x.Item2}\n    Self is KB<R> when Y is Mix<A, B>\n    public let d: Option<L>\n    public let y: Option<Y>\n")) +
                "struct Wr<X, A, B, D>\n" + string.Concat(order.Select(i => $"    Self is C{i}<A, B> when {whens[i]}\n")) +
                "    public let v: X\n    public let d: D\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "struct S {origin a, origin b}\n    Self is Mark\n    Self is Mk<ref{a}/i32>\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    Self is Mx2<ref{a}/i32, ref{b}/i32>\n" +
                (rests ? "    Self is Dep<Wr<S{a: a, b: b}, ref{a}/i32, ref{b}/i32, i32>, ref{a}/i32, ref{b}/i32>\n" : string.Empty) +
                "    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func mk2(self: ref/Self) -> Option<ref{a}/ref{b}/i32> => .None\n" +
                "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
                $"func g {{origin p, origin q{(d.Contains('w', StringComparison.Ordinal) ? ", origin w" : string.Empty)}}} (s: ref/Wr<S{{a: p, b: q}}, ref{{p}}/i32, ref{{q}}/i32, {d}>, m: ref{{q}}/i32, c: uniq{{p}}/i32) -> i32\n" +
                (d.Contains('w', StringComparison.Ordinal) ? "    w outlives static\n" : string.Empty) +
                "    p outlives q\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow@ref)\n";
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
    [InlineData("Cq<ref{@a}/i32>{@b}", false, "Kc")]
    [InlineData("Cq<ref{@a}/i32>{@b}", false, "Kd")]
    public void AHandedRequirementOwesWhatTheCopyOfItsArgumentsPartsRestsOn(string argument, bool associated, string asked)
    {
        string At(string a, string b) => argument.Replace("#", "Cs<S2<ref{@a}/i32>{@b}>", StringComparison.Ordinal).Replace("@a", a, StringComparison.Ordinal).Replace("@b", b, StringComparison.Ordinal);
        var (own, given) = (At("a", "b"), At("p", "q"));
        var source = "contract K\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S2<A> {origin b}\n    Self is K\n    public let x: Option<A>\n    public let y: Option<ref{b}/i32>\n    public func mk(self: ref/Self) -> Option<ref{b}/A> => .None\n" +
            "struct Cs<X>\n    Self is Copy when X is K\n    public let n: i32\ncontract Kc: Copy\ncontract Kd: Kc\nstruct Cq<A> {origin b}\n    Self is Copy\n    Self is Kd\n    public let f: Option<(Cs<S2<A>{b}>, i32)>\n" +
            $"contract Tg<A, B, D>\n    associate E\n    func put(self: ref/Self, o: uniq/B, x: A)\n        {(associated ? "Self.E" : "D")} is {asked}\n" +
            $"struct Wd {{origin a, origin b}}\n    Self is Tg<ref{{a}}/i32, ref{{b}}/i32, {own}>\n    associate Tg<ref{{a}}/i32, ref{{b}}/i32, {own}>.E is {own}\n    public let v: Option<ref{{a}}/i32>\n    public let w: Option<ref{{b}}/i32>\n" +
            "    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32)\n        a outlives b\n        o@follow = x\n" +
            $"func give<V is Tg<P, Q, D>, P, Q, D is {asked}>(h: ref/V, o: uniq/Q, x: P, d: Option<D>)\n{(associated ? "    V.E is Copy\n" : string.Empty)}    h.put(o@move, x@move)\n" +
            "func g {origin q, origin p} (s: ref/Wd{a: p, b: q}, m: ref{q}/i32, c: uniq{p}/i32) -> i32\n    p outlives q\n    var r: ref{q}/i32 = m\n" +
            $"    let d: Option<{given}> = .None\n    give(s, r@uniq, c@follow@ref, d@move)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = 5", Records(source + "    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 15.6.4 (PLAN G2987; `g2677/c/review2/p/r2-conv-{own,one,two}-i`, 91 for 7 before): the record of a requirement at a known
    // Self holds what every use of the evidence for it owes, as the contract that is handed it does. S{a: p, b: r} is Mx<.. p, .. r> owes `p outlives r`, and
    // k gives `r outlives c`, so conv, which returns its x, keeps c's Loan in what get returns and in what it writes to o. In the last row
    // (`conv/review/p/tn-i`, 91 for 7) two conformances give the atom, whose references differ by an Origin that get never names.
    [Theory]
    [InlineData("    Self is C0<@A, @B, @A>\n", "")]
    [InlineData("    Self is C0<@A, @B, @A> when X is Mx<@A, @B>\n", "        X is Mx<@A, @B>\n")]
    [InlineData("    Self is C0<@A, @B, @A> when X is Mx<@A, @B>, J is Copy\n    Self is C1<@A, @B, @A> when X is Mx<@A, @B>, J is Copy, J is Owned\n", "        X is Mx<@A, @B>\n")]
    [InlineData("    Self is C0<@A, @B, @A>\n    Self is C1<@A, @B, ref{q}/i32>\n", "")]
    public void AHandedRequirementsOwnRecordHoldsWhatItsEvidenceOwes(string clauses, string premise)
    {
        var source = ("contract Tg<A, B, D>\n    func get {origin c} (self: Self, x: A, k: ref{c}/B, o: uniq/ref{c}/i32) -> ref{c}/i32\ncontract C0<A, B, D>: Tg<A, B, D>\ncontract C1<A, B, D>: Tg<A, B, D>\n" +
            "contract Mx<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n    func conv(self: ref/Self, x: A, w: Option<Self.W>) -> B\n" +
            "struct S {origin a, origin b}\n    Self is Mx<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n" +
            "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "    public func conv(self: ref/Self, x: ref{a}/i32, w: Option<Option<ref{b}/ref{a}/i32>>) -> ref{b}/i32 => x\n" +
            $"struct Wr<X{(premise.Length == 0 ? " is Mx<@A, @B>" : string.Empty)}, J> {{origin p, origin q, origin r}}\n{clauses}    public let v: X\n    public let j: J\n    public let y: Option<@A>\n    public let u: Option<ref{{q}}/i32>\n    public let z: Option<@B>\n" +
            $"    public func get {{origin c}} (self: Self, x: @A, k: ref{{c}}/@B, o: uniq/ref{{c}}/i32) -> ref{{c}}/i32\n{premise}        o@follow = self.v.conv(x, .None)\n        return k@follow\n" +
            "func give<V is Tg<P, Q, D>, P, Q, D> {origin c} (h: V, x: P, d: Option<D>, k: ref{c}/Q, o: uniq/ref{c}/i32) -> ref{c}/i32\n    return h@move.get(x@move, k, o@move)\n" +
            "func g {origin r, origin p, origin q} (h: Wr<S{a: p, b: r}, i32>{p: p, q: q, r: r}, c: uniq{p}/Array<i32>, d: Option<@A>, n: ref{q}/i32, k: ref/@B) -> i32\n    p outlives r\n" +
            "    var o: ref{k}/i32 = k@follow\n    let w = give(h@move, c@follow[0]@ref, d, k, o@uniq)\n").Replace("@A", "ref{p}/i32").Replace("@B", "ref{r}/i32");
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return o@follow\npublic func main() => ()\n"));
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return w@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let s = o@follow + w@follow\n    c@follow = [1, 2, 3, 4]\n    return s\npublic func main() => ()\n"));
    }

    // SPEC 8.6.1, 8.6.3, 15.6.4 (PLAN G2676; `slotuse/f5/joint/{rv2/p/{rr-req,req-*},w4/p/b1-*}-i`, 91 for 7 before): the record holds what the evidence for
    // the requirement's own clause owes too, which each call of it proves and the comparison of its implementation assumes, by the clause or by
    // the Types that rest on it. Pair{..} is Keeper owes `a outlives b`, by which Hx's member gives e at R, so what `use` writes keeps c's
    // Loan. A clause about the requirement's own Type parameter beside it, alone or with B, takes nothing from it. So it does where a Type of the
    // signature rests on the clause: Shelf<B> needs `B is Keeper`. B is an argument of use's own `X is Ho<E, B, R>` too, so in each row what use is given at e also comes to p's
    // Pair{a: mA, b: mB} (15.6.4; PLAN G3471), whose slots no Field shows, so they are invariant (15.3.5) and stand where the value stands; mA and mB are fixed Origins of k, live to its
    // end, so r's last use before the write frees nothing (blind label; `g3471/p/ho-{param,built}-v`). Where k builds p, the value is k's own, and that use frees c.
    [Theory]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look(e@move)")]
    [InlineData("func put(self: ref/Self, s: uniq/R, e: E)\n        B is Keeper", "put(self: ref/Self, s: uniq/@B, e: @B) => s@follow = e", "x.put(s, e@move)")]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "inner(x, s, e@move, m@move)")]
    [InlineData("func look(self: ref/Self, e: E) -> R\n        B is Keeper", "look(self: ref/Self, e: @A) -> @A => e", "let f = X.look\n    s@follow = f(x, e@move)")]
    [InlineData("func look<Q is Mark>(self: ref/Self, e: E) -> R\n        B is Keeper", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<Mk>(e@move)")]
    [InlineData("func look<Q is Of<B>>(self: ref/Self, e: E) -> R\n        B is Keeper", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<Zed<B>>(e@move)")]
    [InlineData("func look<Q>(self: ref/Self, e: E) -> R\n        B is Keeper\n        B is Of<Q>", "look<Q>(self: ref/Self, e: @A) -> @A => e", "s@follow = x.look<i32>(e@move)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "s@follow = x.look(e@move, .None)")]
    [InlineData("func put(self: ref/Self, s: uniq/R, e: E, q: Option<Shelf<B>>)\n        B is Keeper", "put(self: ref/Self, s: uniq/@B, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>)@O        s@follow = e", "x.put(s, e@move, .None)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "inner(x, s, e@move, m@move)")]
    [InlineData("func look(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "let f = X.look\n    s@follow = f(x, e@move, .None)")]
    [InlineData("func look(self: ref/Self, e: E) -> (R, Option<Shelf<B>>)\n        B is Keeper", "look(self: ref/Self, e: @A) -> (@A, Option<Shelf<Pair{a: a, b: b}>>)@O        return (e, .None)", "let t = x.look(e@move)\n    match t@move\n        (let n, let z) => s@follow = n@move")]
    [InlineData("func look<Q is Mark>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "s@follow = x.look<Mk>(e@move, .None)")]
    [InlineData("func look<Q is Of<B>>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "s@follow = x.look<Zed<B>>(e@move, .None)")]
    [InlineData("func look<Q>(self: ref/Self, e: E, q: Option<Shelf<B>>) -> R\n        B is Keeper\n        B is Of<Q>", "look<Q>(self: ref/Self, e: @A, q: Option<Shelf<Pair{a: a, b: b}>>) -> @A@O        return e", "s@follow = x.look<i32>(e@move, .None)")]
    public void AHandedRequirementOwesWhatItsOwnClausesEvidenceDoes(string requirement, string member, string call)
    {
        foreach (var heir in new[] { false, true })
        {
            var use = "<X is Ho<E, B, R>, E, B is Keeper and Of<i32>, R>(x: ref/X, s: uniq/R, e: E, m: Option<B>)\n    ";
            var relay = call.StartsWith("inner", StringComparison.Ordinal) ? $"func inner{use}s@follow = x.look(e@move{(requirement.Contains("q: ", StringComparison.Ordinal) ? ", .None" : string.Empty)})\n" : string.Empty;
            var source = ("contract Mark\ncontract Of<Z>\ncontract Keeper\n    associate Kept\nstruct Mk\n    Self is Mark\nstruct Zed<T>\n    Self is Of<T>\nstruct Pair {origin a, origin b}\n    Self is Of<i32>\n    Self is Keeper\n    associate Kept is ref{b}/@A\n    public init() => ()\n" +
                $"struct Shelf<T is Keeper>\n    public let item: Option<T>\ncontract Ho<E, B, R>\n    {requirement}\n" +
                $"{(heir ? "open struct H0" : "struct Hx")} {{origin a, origin b}}\n    Self is Ho<@A, Pair{{a: a, b: b}}, @B>\n    public init() => ()\n    public func {member}\n" +
                (heir ? "struct Hx {origin a, origin b} : H0{a: a, b: b}\n    public init(): base() => ()\n" : string.Empty) +
                $"{relay}func use{use}{call}\n" +
                "func k {origin q, origin w} (c: uniq{q}/Array<i32>, o: ref{w}/i32, p: Option<Pair{a: q, b: w}>, h: ref/Hx{a: q, b: w}) -> i32\n    q outlives w\n" +
                "    var r: ref{w}/i32 = o\n    use(h, r@uniq, c@follow[0]@ref, p@move)\n").Replace("@A", "ref{a}/i32").Replace("@B", "ref{b}/i32").Replace("@O", "\n");
            const string After = "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n", Before = "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n";
            var built = source.Replace(", p: Option<Pair{a: q, b: w}>", string.Empty).Replace("    use(h, r", "    let p: Option<Pair{a: q, b: w}> = .Some(Pair.init())\n    use(h, r");
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(source + After)));
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(source + Before)));
            Assert.Equal((heir, "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]"), (heir, Records(built + After)));
            Assert.Equal((heir, string.Empty), (heir, Records(built + Before)));
        }
    }

    // SPEC 15.6.4, natively: the two ways by which an unseen body keeps a borrow that only a clause relates: S stores what comes at u, and `cv` leads D to the result at u. The call after the
    // write reads the storage as it stands; before it the write is refused, for what the call kept reads freed memory.
    [Theory]
    [InlineData("Stores", ClauseStores, "    feed(c@follow@ref, s@uniq, k)\n")]
    [InlineData("Leads", ClauseLeads, "    let s = x.pick(c@follow@ref, k)\n")]
    public void WhatAClauseLetsARequirementKeepIsReadWhileItsStorageLives(string name, string source, string call)
    {
        const string Write = "    c@follow = [9, 9, 9, 9]\n";
        ScalarEmissionTest.EmitFixture("RequirementClause" + name, source.Replace("$body\n", Write + call, StringComparison.Ordinal), "9\n");
        Assert.Equal("ComparisonLoanConflict_Kd " + Write.Trim(), Records(source.Replace("$body\n", call + Write, StringComparison.Ordinal)));
    }

    // SPEC 8.2.3, 15.3.4, 15.6.4: a requirement's clauses are a part of its contract, so an Origin that they name, which no input and no result of it has, meets the contract that is
    // handed it: by an identity, a relation, or what the Contract of a reference gives, in one step or two. Refused since Q-1982 also where no clause relates
    // that Origin (the last three rows): S and j are given together by `S is Vs<.. j ..>` of feed, and e outlives j (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("v: ref/i32)|T is ref{v}/i32", "@R", "z", "s.v@follow", true)]
    [InlineData("v: T)", "@R", "z", "s.v@follow", true)] // The same contract, written out.
    [InlineData("v: ref/i32)|T is (ref{v}/i32, i32)", "(@R, i32)", "(z, 1)", "s.v.0@follow", true)]
    [InlineData("v: ref/i32, y: Option<ref{x}/i32>)|v outlives x|T is ref{x}/i32", "@R", "z", "s.v@follow", true)]
    [InlineData("v: ref/i32)|T is Of<ref{v}/i32>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    [InlineData("v: ref/i32)|T is By<ref{v}/i32>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    [InlineData("v: ref/i32)", "@R", "z", "s.v@follow", true)]
    [InlineData("v: ref/i32)|T is Tag<ref{v}/i32>", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    [InlineData("v: ref/i32)|T is Mark", "Kq<@R>", "Kq.init(z)", "s.v.y@follow", true)]
    public void ARequirementsClausesNameOriginsOfItsContract(string see, string argument, string value, string read, bool owed)
    {
        var (clauses, header) = (see.Replace("|", "\n        ", StringComparison.Ordinal), see.Contains("{x}", StringComparison.Ordinal) ? " {origin x} " : string.Empty);
        var source = "contract Mark\ncontract Of<X>\n    func put(self: uniq/Self, x: X)\ncontract By<X>\n    func set(self: uniq/Self, x: ref/i32)\n        X is ref{x}/i32\n" +
            "contract Tag<X>\n    func num(self: ref/Self) -> i32\nstruct Kq<Y is Copy>\n    Self is Mark\n    Self is Of<Y>\n    Self is By<Y>\n    Self is Tag<Y>\n    public var y: Y\n    public init(y: Y) => self.y = y\n" +
            "    public func put(self: uniq/Self, x: Y) => self.y = x\n    public func num(self: ref/Self) -> i32 => 1\n    public func set(self: uniq/Self, x: ref/i32)\n        Y is ref{x}/i32\n        self.y = x\n" +
            $"contract Vs<T>\n    func see{header}(self: uniq/Self, {clauses}\nstruct Kp<W>\n    Self is Vs<W>\n    public var v: W\n    public init(v: W) => self.v = v@move\n" +
            $"    public func see{header}(self: uniq/Self, {clauses.Replace("T is", "W is", StringComparison.Ordinal).Replace("v: T", "v: W", StringComparison.Ordinal)}\n        ()\n" +
            $"func feed<S is Vs<{argument.Replace("@R", "ref{j}/i32", StringComparison.Ordinal)}>>(e: ref/Array<i32>, s: uniq/S, j: ref/i32)\n    e outlives j\n" +
            $"    let t: ref{{j}}/i32 = e@follow[0]@ref\n    s.see(t{(see.Contains("y: Option", StringComparison.Ordinal) ? ", .Some(j)" : string.Empty)})\n" +
            $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    c outlives z\n    var s: Kp<{argument.Replace("@R", "ref{z}/i32", StringComparison.Ordinal)}> = Kp.init({value})\n    feed(c@follow@ref, s@uniq, z)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + $"    c@follow = [1, 2, 3, 4]\n    let n = {read}\n    return n\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + $"    let n = {read}\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4: a clause that gives a callable which takes at u relates its Origins, for the requirement itself as for one that it hands. A Type parameter of its own, which nobody has given
    // where feed is handed the requirement, stands for itself in a clause. Refused since Q-1982 also where the clause gives none (`Copy`, and a Contract whose one member keeps nothing): S and w
    // are given together by `S is Sink<.., Key<.. w ..>>` of feed (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("T is ref{v}/i32\n        K is Copy", "v", true)]
    [InlineData("T is ref{v}/i32\n        K is Eq<K>", "v", true)]
    [InlineData("T is ref{v}/i32\n        K is Rule<T>", "v", true)]
    [InlineData("K is Rule<ref{v}/i32>", "w", true)]
    [InlineData("K is Of<ref{v}/i32>", "w", true)]
    [InlineData("Q is ref{v}/i32|K is Of<Q>", "w", true)]
    [InlineData("Q is ref{v}/i32|K is Rule<Q>", "w", true)]
    [InlineData("K is Of<Q>", "w", true)]
    public void ARequirementsClauseThatGivesNoTakerRelatesNothing(string clauses, string given, bool owed)
    {
        var parts = clauses.Split('|');
        var (own, choice) = clauses.Contains('Q', StringComparison.Ordinal) ? ($"<{(parts.Length == 2 ? parts[0] : "Q")}>", "<ref{w}/i32>") : (string.Empty, string.Empty);
        var source = "contract Eq<X>\n    func eq(self: ref/Self, x: ref/X) -> bool\ncontract Rule<X>\n    func ok(self: ref/Self, x: ref/X) -> bool\ncontract Of<X>\n    func put(self: uniq/Self, x: X)\nstruct Key<X, Y is Copy>\n    Self is Copy\n    Self is Eq<Key<X, Y>>\n    Self is Rule<X>\n    Self is Of<Y>\n" +
            "    public var y: Y\n    public init(y: Y) => self.y = y\n    public func eq(self: ref/Self, x: ref/Key<X, Y>) -> bool => true\n    public func ok(self: ref/Self, x: ref/X) -> bool => true\n    public func put(self: uniq/Self, x: Y) => self.y = x\n" +
            $"contract Sink<T, K>\n    func put{own}(self: uniq/Self, v: ref/i32)\n        {parts[^1]}\n" +
            $"func feed<S is Sink<ref{{v}}/i32, @K>>(s: uniq/S, v: ref/i32, w: ref/i32)\n    s.put{choice}({given})\n" +
            "func mid<S is Sink<ref{v}/i32, @K>>(m: uniq/Array<i32>, v: ref/i32, w: ref/i32, s: uniq/S)\n    m outlives w\n    let e: ref{w}/i32 = m@follow[0]@ref\n" +
            "    feed<S>(s, v, e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n";
        var key = $"Key<ref{{{(clauses.Contains("Rule<ref", StringComparison.Ordinal) || clauses.Contains("Rule<Q>", StringComparison.Ordinal) ? "w" : "v")}}}/i32, ref{{w}}/i32>";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(source.Replace("@K", key, StringComparison.Ordinal)));
    }

    // SPEC 8.3.2, 8.2.3, 15.6.4: `Z is H2<..>` bounds `Z.B.A` two steps on. T has that bound by an identity alone, of which no fact of T speaks; and a requirement without `self` needs no
    // value, so neither a clause nor a signature need name the Type that has it. `C` is a second way to the same reference H1<..>. Whatever the last member does, `Z is H2<ref{u}/i32, T>`
    // itself gives that u outlives what Z stores (SPEC 15.2.3: H2 declares associated Types), and so what S, which knows Z, may store.
    [Theory]
    [InlineData("Of<X>", "Z.(@H2).B.(@H1).A is T")]
    [InlineData("Of<X>", "T is Z.(@H2).B.(@H1).A")]
    [InlineData("Of<X>", "Z.(@H2).C.(@H1).A is T")]
    [InlineData("Rule<X>", "Z.(@H2).B.(@H1).A is T")]
    [InlineData("Mv<X, Y>", "")]
    [InlineData("Mr<X, Y>", "")]
    public void ABoundIsReadThroughAssociatedTypesAtEveryDepth(string last, string identity)
    {
        var see = identity.Length == 0 ? string.Empty : $"        {At(identity, "ref{v}/i32", "T")}\n";
        var (first, own) = (identity.StartsWith("T is ", StringComparison.Ordinal), At(identity.Replace("Z.", "E.", StringComparison.Ordinal).Replace("T is ", string.Empty, StringComparison.Ordinal).Replace("is T", "is D", StringComparison.Ordinal), "ref{t}/i32", "D"));
        var slot = identity.Length == 0 ? string.Empty : $" is {last.Replace("X", "ref{t}/i32", StringComparison.Ordinal)}{(first ? $" and {own}" : string.Empty)}";
        var source = Associates(last) + $"contract Vs<Z, T>\n    func see(self: uniq/Self, v: ref/i32)\n        Z is H2<ref{{v}}/i32, T>\n{see}" +
            $"func mid<S is Vs<E, D>, E is H2<ref{{t}}/i32, D>, D{slot}>(m: uniq/Array<i32>, s: uniq/S, t: ref/i32)\n    m outlives t\n{(first || identity.Length == 0 ? string.Empty : $"    {own}\n")}" +
            "    let e: ref{t}/i32 = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n";
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Records(source));

        static string At(string clause, string x, string y) => clause.Replace("@H2", $"H2<{x}, {y}>", StringComparison.Ordinal).Replace("@H1", $"H1<{x}, {y}>", StringComparison.Ordinal);
    }

    // The same for a function whose body names no such Type and hands its arguments on to one that does. Refused since Q-1982 also where the last member keeps nothing (Mr): v and T are given
    // together by `Z is H2<.. v .., T>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Mv<X, Y>", "mv(s, v)", true)]
    [InlineData("Mr<X, Y>", "mr(s@follow@ref, v)", true)]
    public void AFunctionThatHandsOnReadsABoundAtEveryDepth(string last, string call, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            Associates(last) + $"func see<Z is H2<ref{{v}}/i32, T>, T>(s: uniq/T, v: ref/i32)\n    Z.(H2<ref{{v}}/i32, T>).B.(H1<ref{{v}}/i32, T>).A.{call}\n" +
            "func pass<Z is H2<ref{v}/i32, T>, T>(s: uniq/T, v: ref/i32)\n    see<Z, T>(s, v)\n" +
            "func mid<E is H2<ref{t}/i32, D>, D>(m: uniq/Array<i32>, s: uniq/D, t: ref/i32)\n    m outlives t\n    let e: ref{t}/i32 = m@follow[0]@ref\n    pass<E, D>(s, e)\n" +
            "    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 15.6.4: what `K is Gn` hands has a Type parameter of its own, so it is not known what this clause relates; the Origin that the clause beside it names counts all the same, and the
    // call is no limit.
    [Theory]
    [InlineData("        T is ref{v}/i32\n", " is ref{t}/i32", true)]
    [InlineData("", "", false)]
    public void AClauseThatHandsAGenericMemberHidesNoOther(string clause, string given, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Gn\n    func gn<V>(self: ref/Self, v: ref/V)\ncontract Vs<K, T>\n    func see(self: uniq/Self, v: ref/i32)\n        K is Gn\n{clause}" +
            $"func mid<S is Vs<G, D>, G is Gn, D{given}>(m: uniq/Array<i32>, s: uniq/S, t: ref/i32)\n    m outlives t\n" +
            "    let e: ref{t}/i32 = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 23.1.2: a clause whose subject does not bind has its own record, and the contract that is asked for with it states nothing by it. The Loan record
    // beside it is feed's own, which stands without the clause too: since Q-1982 c and o are given together by `M is Map<.. c .., .. o ..>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("ref/K")]
    [InlineData("Option<K>")]
    [InlineData("(K, V)")]
    public void AClauseWithoutASubjectAddsNothingToTheContract(string subject)
        => Assert.Equal($"ExpectedSyntax_Kd {subject}; InvalidConstraint_Kd m.get(o); ComparisonLoanConflict_Kd rows@follow = [1, 2, 3, 4]", Records(
            $"contract Map<K, V>\n    func get(self: ref/Self, other: V) -> ref{{self}}/V\n        {subject} is Copy\n" +
            "func feed<M is Map<ref{c}/i32, ref{o}/i32>> {origin c} (m: ref/M, q: uniq/ref{c}/i32, o: ref/i32)\n    let r = m.get(o)\n" +
            "func mid<M is Map<ref{w}/i32, ref{k}/i32>>(m: ref/M, rows: uniq/Array<i32>, w: ref/i32, k: ref/i32)\n    rows outlives k\n    var h: ref{w}/i32 = w\n" +
            "    let e: ref{k}/i32 = rows@follow[0]@ref\n    feed<M>(m, h@uniq, e)\n    rows@follow = [1, 2, 3, 4]\n    let n = h@follow\npublic func main() => ()\n"));

    // SPEC 15.6.4: the same for what a requirement gives: the result of `take` has what s holds at a. Refused since Q-1982 also where the clause names no u: S and a are given together by
    // `S is Gs<.. a ..>` of take, and a outlives j (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("T is ref{u}/i32", "@R", "@E", true)]
    [InlineData("T is Src<ref{u}/i32>", "Kq<@R>", "Kq.init(@E)", true)]
    [InlineData("T is Mark", "Kq<@R>", "Kq.init(@E)", true)]
    public void ARequirementsClausesNameOriginsOfWhatItGives(string clause, string argument, string value, bool owed)
    {
        var type = $"Kp<{argument.Replace("@R", "ref{c}/i32", StringComparison.Ordinal)}>";
        var source = "contract Mark\ncontract Src<X>\n    func out(self: ref/Self) -> X\nstruct Kq<Y is Copy>\n    Self is Mark\n    Self is Src<Y>\n    public var y: Y\n    public init(y: Y) => self.y = y\n    public func out(self: ref/Self) -> Y => self.y\n" +
            $"contract Gs<T>\n    func get {{origin u}} (self: ref/Self) -> Option<ref{{u}}/i32>\n        {clause}\nstruct Kp<W>\n    Self is Gs<W>\n    public var v: W\n    public init(v: W) => self.v = v@move\n" +
            $"    public func get {{origin u}} (self: ref/Self) -> Option<ref{{u}}/i32>\n        {clause.Replace("T is", "W is", StringComparison.Ordinal)}\n        return .None\n" +
            $"func take<S is Gs<{argument.Replace("@R", "ref{a}/i32", StringComparison.Ordinal)}>> {{origin a}} (s: S, j: ref/i32, o: Option<ref{{a}}/i32>) -> Option<ref{{j}}/i32>\n    a outlives j\n    let r: Option<ref{{a}}/i32> = s.get()\n    return r\n" +
            $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    c outlives z\n    let s: {type} = Kp.init({value.Replace("@E", "c@follow[0]@ref", StringComparison.Ordinal)})\n    let o: Option<ref{{c}}/i32> = .None\n    let r = take<{type}>(s@move, z, o)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return match r\n        .Some(let x) => x@follow\n        .None => 0\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = match r\n        .Some(let x) => x@follow\n        .None => 0\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4: where a clause hands the requirement on at a larger Type each time, once or in more ways: no one sees the body of a requirement, so its own contract reads what its
    // clauses hand it as a group and asks nothing of the larger ones.
    [Theory]
    [InlineData("X is Gr<Option<X>>")]
    [InlineData("X is Gr<Option<X>>\n        X is Gr<(X, i32)>")]
    [InlineData("X is Gr<X>")]
    public void ARequirementThatHandsItselfALargerTypeIsAGroup(string clauses)
    {
        var source = $"contract Gr<X>\n    func grow(self: uniq/Self, x: X)\n        {clauses}\nstruct Kg<Z is Copy>\n    Self is Copy\n    Self is Gr<Kg<Z>>\n    public var z: Z\n    public init(z: Z) => self.z = z\n" +
            "    public func grow(self: uniq/Self, x: Kg<Z>) => self.z = x.z\ncontract Gs<T, G>\n    func get {origin u} (self: ref/Self) -> ref{u}/i32\n        T is ref{u}/i32\n        G is Gr<G>\n" +
            "struct Kp<W is Copy, H is Copy>\n    Self is Gs<W, H>\n    public var v: W\n    public var h: H\n    public init(v: W, h: H)\n        self.v = v\n        self.h = h\n" +
            "    public func get {origin u} (self: ref/Self) -> ref{u}/i32\n        W is ref{u}/i32\n        H is Gr<H>\n        return self.v\n" +
            "func take<S is Gs<ref{x}/i32, Kg<(ref{y}/i32, ref{y}/i32)>>>(s: ref/S, x: ref/i32, y: ref/i32) -> ref{x}/i32\n    return s.get()\n" +
            "func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    c outlives z\n    let s = Kp.init(c@follow[0]@ref, Kg.init((z, z)))\n    let r = take(s@ref, c@follow[0]@ref, z)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]", Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 15.6 (a Loan in a fixed Origin of the body is live to its end), 15.6.4: called at a Type parameter, the requirement's own contract has them too, so what comes to T's Origin is in
    // S's, though the value of S ends before the write: a Type for S may hold an exclusive reference to a slot of its caller.
    [Theory]
    [InlineData("v: ref/i32)\n        T is ref{v}/i32", true)]
    [InlineData("v: T)", true)]
    [InlineData("v: ref/i32)", false)]
    public void ARequirementsClausesNameOriginsOfItsContractAtADirectCall(string see, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Vs<T>\n    func see(self: uniq/Self, {see}\nfunc eat<S>(s: S) => ()\nfunc k<S is Vs<ref{{z}}/i32>>(c: uniq/Array<i32>, z: ref/i32, s: S)\n    c outlives z\n" +
            "    var r = s@move\n    let t: ref{z}/i32 = c@follow[0]@ref\n    r.see(t)\n    eat(r@move)\n    c@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 15.2.3, 15.6.4: what a requirement's clauses name gives to the body that no one sees where its own graph leads there from an Origin that the call chooses. `Z is H<ref{u}/i32>` with
    // an associated Type, declared or inherited, gives that u outlives all that Z stores, so S, which knows Z, may keep what comes at u; a known Z that stores two Origins has their meet. A
    // Contract without an associated Type gives no such premise; refused since Q-1982 all the same: v and Z are given together by the clause, Z and S by `S is Vs<Z>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Z is H<@R>", "E", true)]
    [InlineData("Z is Hi<@R>", "E", true)]
    [InlineData("Z is Hz<@R>", "E", true)]
    [InlineData("Z is Iterator|Z.(Iterator).Item is @R", "E", true)]
    [InlineData("Z is H<@R>", "J<@R, @R>", true)]
    [InlineData("Z is Hq<@R>", "E", true)]
    [InlineData("Z is Hq<@R>", "J<@R, @R>", true)]
    [InlineData("Z is Hb|Z.(Hb).A is Hq<@R>", "E", true)]
    [InlineData("Z is Hb|Z.(Hb).A is N<@R>", "E", true)]
    [InlineData("Z is N<@R>", "E", true)]
    [InlineData("Z is N<@R>", "J<@R, @R>", true)]
    public void WhatAClauseRelatesToTheCallGivesToTheBodyOfItsRequirement(string clauses, string argument, bool owed)
    {
        var own = argument == "E";
        var (slots, body) = Placed(own ? "S, E" : "S", $"S is Vs<{argument}>{(own ? "|" + clauses.Replace("Z", "E", StringComparison.Ordinal) : string.Empty)}".Replace("@R", "ref{t}/i32", StringComparison.Ordinal), 4);
        var source = "contract H<X>\n    associate A\ncontract Hi<X>: H<X>\ncontract Hb\n    associate A\ncontract Hz<X>: Hb\ncontract N<X>\n" +
            "contract In<X>\n    associate T\n    Self.T is X\nstruct Ih<W>\n    Self is In<W>\n    associate T is W\ncontract Hq<X>\n    associate Nx is In<X>\n    func sz(self: ref/Self, x: ref/Self.Nx.T) -> i32\n" +
            "struct J<Y is Copy, V is Copy>\n    Self is Copy\n    Self is H<Y>\n    Self is N<Y>\n    Self is Hq<Y>\n    associate H<Y>.A is Y\n    associate Hq<Y>.Nx is Ih<Y>\n    public func sz(self: ref/Self, x: ref/Y) -> i32 => 0\n    public var y: Y\n    public var w: V\n    public init(y: Y, w: V)\n        self.y = y\n        self.w = w\n" +
            $"contract Vs<Z>\n    func see(self: uniq/Self, v: ref/i32)\n{Lines(clauses, 8, "v")}" +
            $"func mid<{slots}>(m: uniq/Array<i32>, s: uniq/S, t: ref/i32)\n    m outlives t\n{body}    let e: ref{{t}}/i32 = m@follow[0]@ref\n    s.see(e)\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "public func main() => ()\n"));
    }

    // SPEC 15.6.4: a clause's Origin is no place of the signature, so K takes nothing by `key: ref/K` and `K is Cmp<V>`, which relate it to an Origin that the call chooses. Refused since Q-1982
    // all the same: K and o are given together by `M is Map<K, .. o ..>` of feed, which has q exclusively (SPEC 15.6.4; a known price); with `q: ref/K` it takes nothing.
    [Theory]
    [InlineData("v: ref/i32) -> ref{v}/i32|V is ref{v}/i32|K is Cmp<V>", "Cmp<@R>", "m.get(o)")]
    [InlineData("v: ref/i32) -> ref{v}/i32|V is ref{v}/i32|K is Src<V>", "Src<@R>", "m.get(o)")]
    [InlineData("key: ref/K, other: V) -> ref{self}/V|K is Eq<K>", "Eq<K>", "m.get(q@follow@ref, o)")]
    public void WhatAPremiseNamesBesideAnOriginTakesThoughNoClauseDoes(string get, string bound, string call)
        => Assert.Equal("ComparisonLoanConflict_Kd rows@follow = [1, 2, 3, 4]", Records("contract Eq<X>\n    func eq(self: ref/Self, x: ref/X) -> bool\ncontract Cmp<X>\n    func cmp(self: ref/Self, x: X) -> bool\ncontract Src<X>\n    func out(self: ref/Self) -> Option<X>\n" +
            $"contract Map<K, V>\n    func get(self: ref/Self, {Lines(get, 8, "u")[8..]}" +
            $"func feed<M is Map<K, @R>, K is {bound}>(m: ref/M, q: uniq/K, o: ref/i32)\n    let r = {call}\n".Replace("@R", "ref{o}/i32", StringComparison.Ordinal) + "func eat<K>(k: K) => ()\n" +
            $"func mid<M is Map<K, @R>, K is {bound}>(m: ref/M, rows: uniq/Array<i32>, w: K, k: ref/i32)\n    rows outlives k\n".Replace("@R", "ref{k}/i32", StringComparison.Ordinal) +
            "    var h = w@move\n    let e: ref{k}/i32 = rows@follow[0]@ref\n    feed<M, K>(m, h@uniq, e)\n    rows@follow = [1, 2, 3, 4]\n    eat(h@move)\npublic func main() => ()\n"));

    // SPEC 15.6.4: where the body keeps what it is given in a Type parameter of the requirement itself, for which a call gives a Type and no node stands, the Origin that leads there takes.
    // Refused since Q-1982 also with a `see` that relates v to nothing: E and D are given together by `X is Give<E, D>`, D and S by `S is Vs<D>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: ref/i32)|    Self.T is ref{v}/i32", "S is Vs|S.T is D", true)]
    [InlineData("Vs<T>|func see(self: uniq/Self, v: ref/i32)|    T is ref{v}/i32", "S is Vs<D>", true)]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: Self.T)", "S is Vs|S.T is D", true)]
    [InlineData("Vs|associate T|func see(self: uniq/Self, v: ref/i32)|    Self.T is (ref{v}/i32, i32)", "S is Vs|S.T is (D, i32)", true)]
    [InlineData("Vs<T>|func see(self: uniq/Self, v: ref/i32)", "S is Vs<D>", true)]
    public void AClauseTakesWhereItLeadsToAnOwnTypeParameterOfTheRequirement(string contract, string clauses, bool owed)
    {
        var ((own, rest), (given, body)) = (Placed("S", clauses, 8), Placed("P", clauses.Replace("S", "P", StringComparison.Ordinal).Replace("D", "ref{k}/i32", StringComparison.Ordinal), 4));
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract {Lines(contract, 4, "u")[4..]}contract Give<E, D>\n    func run<{own}>(self: ref/Self, e: E, s: uniq/S)\n{rest}" +
            $"func mid<X is Give<ref{{m}}/Array<i32>, ref{{k}}/i32>, {given}>(x: ref/X, m: uniq/Array<i32>, s: uniq/P, k: ref/i32)\n    m outlives k\n{body}" +
            "    let e: ref{m}/Array<i32> = m@follow@ref\n    x.run<P>(e, s)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));
    }

    // SPEC 8.3.2, 8.2.3, 15.6.4: `associate B1 is Mv<X, Self.Ot>` differs by its subject, so each subject that something names is walked, whatever the walk met before it: a clause names it, or
    // an identity that a Contract on the way supplies (Gq), also one that the walk meets after it had passed the subject (Gw). A chain that repeats a declaration (Gt) is walked as any other.
    // The requirement and the function that hands its arguments on say the same, also where the last member keeps nothing (Mr): another body under these clauses may know what T is
    // (DECISIONS Q174, Q175). Refused since Q-1982 also where no clause says that T is a projection (Gt): v and T are given together by `.. is Gt<.. v .., T>` (SPEC 15.6.4; a known price).
    // Whoever implements the requirement may have a Type for T with an Origin of its own, below all that P stores, and u outlives that (SPEC 15.2.3).
    [Theory]
    [InlineData("P is G2<@R>|P.(G2<@R>).C2.(G1<@R>).Ot is T", "P.(G2<@R>).C2.(G1<@R>).B1", true)]
    [InlineData("P is G2<@R>|Q is G2<@R>|Q.(G2<@R>).B2.(G1<@R>).Ot is T", "Q.(G2<@R>).B2.(G1<@R>).B1", true)]
    [InlineData("P is Gq<@R, T>", "P.(Gq<@R, T>).C2.(G1<@R>).B1", true)]
    [InlineData("P is Gw<@R, T>", "P.(Gw<@R, T>).C2.(G1<@R>).B1", true)]
    [InlineData("P is Gt<bool, bool>|P.(Gt<bool, bool>).Out is Gt<@R, T>", "P.(Gt<bool, bool>).Out.(Gt<@R, T>).B1", true)]
    public void ABoundIsReadAtEachSubjectThatSomethingNames(string clauses, string member, bool owed)
    {
        var (slots, body) = Placed("P, Q, T", clauses, 4);
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mv", "mv(r, v)", "S is Vs<P, Q, T>, ", "s: ref/S, ", "s.see(h, e)"));
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mv", "mv(r, v)", string.Empty, string.Empty, "pass<P, Q, T>(h, e)"));
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Run("Mr", "mr(r@follow@ref, v)", "S is Vs<P, Q, T>, ", "s: ref/S, ", "s.see(h, e)"));
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Run("Mr", "mr(r@follow@ref, v)", string.Empty, string.Empty, "pass<P, Q, T>(h, e)"));

        string Run(string last, string call, string own, string value, string use) => Records(
            "contract Mv<X, Y>\n    func mv(r: uniq/Y, x: X)\ncontract Mr<X, Y>\n    func mr(r: ref/Y, x: X)\n" + $"contract G1<X>\n    associate Ot\n    associate B1 is {last}<X, Self.Ot>\n" +
            "contract G2<X>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\ncontract Gq<X, T>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\n    Self.C2.(G1<X>).Ot is T\n" +
            "contract Wn<X, Y is G1<X>, T>\n    Y.(G1<X>).Ot is T\ncontract Gw<X, T>\n    associate B2 is G1<X>\n    associate C2 is G1<X>\n    associate D2 is Wn<X, Self.C2, T>\n" +
            $"contract Gt<X, Y>\n    associate Out\n    associate B1 is {last}<X, Y>\ncontract Vs<P, Q, T>\n    func see(self: ref/Self, r: uniq/T, v: ref/i32)\n{Lines(clauses, 8, "v")}" +
            $"func see<{slots}>(r: uniq/T, v: ref/i32)\n{body}    {member}.{call}\nfunc pass<{slots}>(r: uniq/T, v: ref/i32)\n{body}    see<P, Q, T>(r, v)\n".Replace("@R", "ref{v}/i32", StringComparison.Ordinal) +
            $"func mid<{own}{slots}>(m: uniq/Array<i32>, {value}h: uniq/T, t: ref/i32)\n    m outlives t\n{body}".Replace("@R", "ref{t}/i32", StringComparison.Ordinal) +
            $"    let e: ref{{t}}/i32 = m@follow[0]@ref\n    {use}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n");
    }

    // SPEC 7.7.4, 15.6, 15.6.4: a Function value that a body gives a callable, as it is or past a shared layer, leads no Loan from what it takes to what it gives: its environment keeps
    // nothing, and the body gives it, so it calls none. One that the callable gives, or may write, does; and what the callable may write besides takes as ever. Refused since Q-1982 also
    // where the callable neither gives nor writes one: v, T and K are given together by the clause `K is Mf<..>`, T, K and S by `S is Vs<T, K>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("x: ref/X, y: Y, r: ref/Z) -> bool", true)]
    [InlineData("x: X, y: Y, r: ref/Z) -> bool", true)]
    [InlineData("x: ref/X, y: Y, r: uniq/Z) -> bool", true)]
    [InlineData("y: Y) -> X", true)]
    [InlineData("x: uniq/X, y: Y) -> bool", true)]
    public void AFunctionThatABodyGivesLeadsNoLoan(string member, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            $"contract Mf<X, Y, Z>\n    func mf({member}\ncontract Vs<T, K>\n    func see(self: uniq/Self, v: ref/i32)\n        K is Mf<(@R) -> T, @R, T>\n".Replace("@R", "ref{v}/i32", StringComparison.Ordinal) +
            Lines("func mid<S is Vs<@R, G>, G is Mf<(@R) -> @R, @R, @R>>(m: uniq/Array<i32>, s: uniq/S, t: ref/i32)|    m outlives t", 0, "t") +
            "    let e: ref{t}/i32 = m@follow[0]@ref\n    s.see(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n"));

    // SPEC 15.6.4: a requirement leaves at what each call of it chooses, an Origin or a Type parameter of its own, every Loan that its body can bring to an Origin which a premise or a
    // callable that the contract hands it leads there, whether or not a clause names that Origin. None comes by what the call itself chooses, a projection of it included. Refused since
    // Q-1982 also where no callable leads e there (Cv<i32, ..>, Cn) and where what leads is Owned: E and W are given together by `X is Give<E, D, W>`, W and q, or W and S, by the requirement's own
    // clause (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cv<D, ref{q}/i32>", "W is Cv<@R, @R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cx<D, ref{q}/i32>", "W is Cx<@R, @R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cv<i32, ref{q}/i32>", "W is Cv<i32, @R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick {origin u} (self: ref/Self, e: E, q: uniq/(ref{u}/i32))|    W is Cv<D, ref{u}/i32>", "W is Cv<@R, @R>", "var r: @R = k|x.pick(e, r@uniq)", "let n = r@follow", true)]
    [InlineData("func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (D) -> ref{u}/i32) -> ref{u}/i32", "", "let r = x.pick(e, k, f@move)", "let n = r@follow", true)]
    [InlineData("func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (i32) -> ref{u}/i32) -> ref{u}/i32", "", "let r = x.pick(e, k, h@move)", "let n = r@follow", false)]
    [InlineData("func run<S is Take<W.(Src).Item>>(self: ref/Self, e: E, s: uniq/S)|    W is Src", "W is Src|S is Take<W.(Src).Item>", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", true)]
    [InlineData("func run<S is Take<W.(Src).Item>>(self: ref/Self, e: E, s: uniq/S)|    W is Src", "W is Src|S is Take<W.(Src).Item>|W.(Src).Item is Owned", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", true)]
    [InlineData("func run<S is Take<W.(Src).Item>>(self: ref/Self, e: E, s: S) -> S|    W is Src", "W is Src|S is Take<W.(Src).Item>", "let g = x.run<S>(e, s@move)", "let n = g@move", true)]
    [InlineData("func run<S is Src>(self: ref/Self, e: E, s: uniq/S)|    S.(Src).Item is Num", "S is Src|S.(Src).Item is Num", "var g = s@move|x.run<S>(e, g@uniq)", "let n = g@move", false)]
    [InlineData("func run<S is Src, T is Take<S.(Src).Item>>(self: ref/Self, e: E, s: uniq/S, t: uniq/T)", "S is Src|T is Take<S.(Src).Item>", "var g = s@move|var z = t@move|x.run<S, T>(e, g@uniq, z@uniq)", "let n = z@move", false)]
    [InlineData("func pick<Y is ref{q}/i32>(self: ref/Self, e: E, q: ref/i32, y: Y) -> ref{q}/i32", "", "let r = x.pick<@R>(e, k, k)", "let n = r@follow", false)]
    [InlineData("func pick<Y is ref{q}/i32>(self: ref/Self, e: E, q: ref/i32, y: Y) -> ref{q}/i32|    W is Cv<D, Y>", "W is Cv<@R, @R>", "let r = x.pick<@R>(e, k, k)", "let n = r@follow", true)]
    [InlineData("func pick<Y is ref{q}/i32, G is Callable<ref, (D) -> i32>>(self: ref/Self, e: E, q: ref/i32, g: ref/G) -> ref{q}/i32", "X is Give<ref{m}/Array<i32>, W, W>|T is @R|S is Callable<ref, (W) -> i32>", "let r = x.pick<T, S>(e, k, s@ref)", "let n = r@follow", false)]
    [InlineData("func pick<Y is ref{q}/i32, G is Callable<ref, (D) -> Y>>(self: ref/Self, e: E, q: ref/i32, g: ref/G) -> ref{q}/i32", "X is Give<ref{m}/Array<i32>, W, W>|T is @R|S is Callable<ref, (W) -> T>", "let r = x.pick<T, S>(e, k, s@ref)", "let n = r@follow", true)]
    [InlineData("func pick<S>(self: ref/Self, e: E, q: ref/i32, o: Option<S>) -> ref{q}/i32|    W is Cn<D, ref{q}/i32>", "S is Src|X is Give<ref{m}/Array<i32>, S.(Src).Item, W>|W is Cn<S.(Src).Item, @R>", "let r = x.pick<S>(e, k, .None)", "let n = r@follow", true)]
    [InlineData("func pick<S>(self: ref/Self, e: E, q: ref/i32, o: Option<S>) -> ref{q}/i32|    W is Cv<D, ref{q}/i32>", "S is Src|X is Give<ref{m}/Array<i32>, S.(Src).Item, W>|W is Cv<S.(Src).Item, @R>", "let r = x.pick<S>(e, k, .None)", "let n = r@follow", true)]
    [InlineData("func run<S is Src and Take<N>, N>(self: ref/Self, e: E, s: uniq/S)|    S.(Src).Item is () -> N|    S.(Src).Item is () -> D", "S is Src|S.(Src).Item is () -> @R|S is Take<@R>", "var g = s@move|x.run<S, @R>(e, g@uniq)", "let n = g@move", true)]
    [InlineData("func run<S is Take<N>, N>(self: ref/Self, e: E, s: uniq/S)", "S is Take<@R>", "var g = s@move|x.run<S, @R>(e, g@uniq)", "let n = g@move", false)]
    public void ARequirementLeavesAtWhatACallChoosesWhateverLeadsThere(string requirement, string clauses, string use, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(requirement, string.Empty, clauses, use, read)));

    // SPEC 15.6.4: a projection of a fixed subject has what the subject has by itself, also where it names an Origin that each call chooses (`W.(Grp).Place{u}`): the body brings e there, and from there
    // to what the call chooses, by a callable of a clause or of an input, to the projection itself and to what an identity makes one with it. A callable that gives the place or a part of it, or
    // that has it in an input, leaves e at `u`, which its name has, and what came at `u` at each fixed place.
    // Refused since Q-1982, also where the callable of the clause only reads the place (`Num`): W and `q` are given together in `W.(Grp).Place{q} is Num`, E, D and W in `Give<E, D, W>`
    // (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp|    W.(Grp).Place{q} is Ci<ref{q}/i32>", "|W.(Grp).Place{b} is Ci<@R>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("W is Grp|func pick<Y> {origin u} (self: ref/Self, e: E, q: ref{u}/i32, y: Y, f: (W.(Grp).Place{u}) -> ref{u}/i32) -> ref{u}/i32", "", "let r = x.pick<i32>(e, k, 3, turn<W.(Grp).Place{b}, @R>)", "let n = r@follow", true)]
    [InlineData("func pick<Y is Array<W.(Grp).Place{q}>>(self: ref/Self, e: E, q: ref/i32) -> Y|    W is Grp", "", "let r = x.pick<Array<W.(Grp).Place{b}>>(e, k)", "let n = r@move", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp", "", "let r = x.pick(e, k)", "let n = r@follow", false)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp|    W.(Grp).Place{q} is Num", "|W.(Grp).Place{b} is Num", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp|    W.(Grp).Place{q} is Ci<i32>", "|W.(Grp).Place{b} is Ci<i32>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp|    W.(Grp).Place{q} is Take<i32>", "|W.(Grp).Place{b} is Take<i32>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("W is Grp|func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (E) -> W.(Grp).Place{u}) -> ref{u}/i32", "", "let r = x.pick(e, k, turn<ref{m}/Array<i32>, W.(Grp).Place{b}>)", "let n = r@follow", true)]
    [InlineData("W is Grp|func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (uniq/W.(Grp).Place{u}, E) -> ()) -> ref{u}/i32", "", "let r = x.pick(e, k, fill<W.(Grp).Place{b}, ref{m}/Array<i32>>)", "let n = r@follow", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Grp|    W is Cv<E, W.(Grp).Place{q}>", "|W is Cv<ref{m}/Array<i32>, W.(Grp).Place{b}>", "let r = x.pick(e, k)", "let n = r@follow", true)]
    [InlineData("func put(self: ref/Self, q: ref/Array<i32>, to: uniq/D)|    W is Grp|    W.(Grp).Place{q} is Ci<ref{q}/Array<i32>>", "|W.(Grp).Place{m} is Ci<ref{m}/Array<i32>>", "var r: @R = k|x.put(e, r@uniq)", "let n = r@follow", true)]
    [InlineData("func put(self: ref/Self, q: ref/Array<i32>, to: uniq/D)|    W is Grp|    W.(Grp).Place{q} is Num", "|W.(Grp).Place{m} is Num", "var r: @R = k|x.put(e, r@uniq)", "let n = r@follow", true)]
    public void AProjectionThatNamesWhatACallChoosesHasWhatItsSubjectHas(string requirement, string clauses, string use, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            requirement, "contract Grp\n    associate Place{origin o}\nfunc turn<A, B>(q: A) -> B => turn<A, B>(q@move)\nfunc fill<A, B>(p: uniq/A, q: B) => ()\n", $"W is Grp{clauses}", use, read)));

    // SPEC 15.6.4, 3.5: a callable that is given a Copy value by value has a copy, so what the body leaves there comes back to no one, and the caller may overwrite the line and give the value
    // again. The premises at the call prove it. One behind an exclusive layer, one that a callable keeps that is asked again, and one that is given back take the line.
    // Refused since Q-1982, where the finder is behind `uniq`, also with a scan that is Copy: S and the line are given together in `S.(Scanner).Scan{line} is Finish`, F and S in
    // `F is Finder<S, D>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("ref/", "D", "i32", "D is Copy", "to", false)]
    [InlineData("ref/", "Option<D>", "i32", "D is Copy", "to", false)]
    [InlineData("", "i32", "i32", "F is Copy", "to", false)]
    [InlineData("uniq/", "i32", "i32", "S.(Scanner).Scan{line} is Copy", "to", true)]
    [InlineData("uniq/", "i32", "i32", "S.(Scanner).Scan{line} is Scanner", "to", true)]
    [InlineData("uniq/", "D", "i32", "D is Copy", "to", true)]
    [InlineData("ref/", "uniq/D", "i32", "D is Copy", "to@follow@uniq", true)]
    [InlineData("ref/", "uniq/Array<D>", "i32", "D is Copy", "to@follow@uniq", true)]
    [InlineData("ref/", "D", "D", "D is Copy", "to", true)]
    public void ACopyThatACallableIsGivenLeadsNothingBack(string self, string taken, string given, string clause, string to, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd line@follow = [4, 5, 6]" : string.Empty, Records(
            "contract Finish\n    func finish(x: Self) -> i32\ncontract Scanner\n    associate Scan{origin o}\ncontract Finder<S is Scanner, D>\n" +
            $"    func find(self: {self}Self, line: ref/Array<i32>, to: {taken}) -> {given}\n        S.(Scanner).Scan{{line}} is Finish\nfunc use<T>(value: T) => ()\n" +
            $"func show<F is Finder<S, D>{(clause == "F is Copy" ? " and Copy" : string.Empty)}, S is Scanner, D{(clause == "D is Copy" ? " is Copy" : string.Empty)}>(finder: {self}F, to: {taken}, line: uniq/Array<i32>)\n" +
            $"    S.(Scanner).Scan{{line}} is Finish\n{(clause[0] == 'S' ? $"    {clause}\n" : string.Empty)}    let now: ref{{line}}/Array<i32> = line@follow@ref\n    let one = finder.find(now, {to})\n    line@follow = [4, 5, 6]\n    use(one)\n" +
            $"    let next: ref{{line}}/Array<i32> = line@follow@ref\n    use(finder.find(next, {to}))\npublic func main() => ()\n"));

    // The same without a projection: what stands at a fixed place is left there, but in a copy.
    [Theory]
    [InlineData("w: Option<W>", "let r = x.pick(e, w)", "let n = w", false)]
    [InlineData("w: uniq/Option<W>", "var v = w|x.pick(e, v@uniq)", "let n = v", true)]
    public void ACopyThatARequirementIsGivenTakesNothing(string taken, string use, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            AsksARequirement($"func pick(self: ref/Self, e: E, {taken})", string.Empty, "W is Copy", use, read)));

    // SPEC 15.2.3, 15.6.4: a value whose abstract Type is proven Owned carries no Loan, also none at an Origin that its Type names itself or by its subject: a number read off what a guard shows
    // outlives the guard, and the thing may be wiped. One that is only Copy, one that nobody says anything of, and the guard itself keep it.
    [Theory]
    [InlineData("    Self.Num is Owned\n", "let n = lent(m).num()", "n.read()", "")]
    [InlineData("    Self.Num is Owned and Copy\n", "let n = lent(m).num()", "n.read()", "")]
    [InlineData("    Self.Num is Copy\n", "let n = lent(m).num()", "n.read()", "ComparisonLoanConflict_Kd m")]
    [InlineData("", "let n = lent(m).num()", "n.read()", "ComparisonLoanConflict_Kd m")]
    [InlineData("    Self.Num is Owned\n", "let g = lent(m)|let n = g.num()", "n.read() + g.num().read()", "ComparisonLoanConflict_Kd m")]
    [InlineData("    Self.Num is Owned\n", "let n = lent(m).both()", "n.1.read()", "ComparisonLoanConflict_Kd m")]
    [InlineData("", "let n = m.count()", "n.read()", "")]
    [InlineData("", "let n = m.look()", "n.read()", "CallActivationConflict_Kd m.wipe()")]
    public void AnOwnedPartKeepsNothingAtTheOriginsOfItsName(string shown, string use, string read, string expected)
        => Assert.Equal(expected, Records(
            "contract Read\n    func read(self: ref/Self) -> i32\n" +
            $"contract Guard\n    associate Num is Read\n    associate Rest is Read\n{shown}    func num(self: ref/Self) -> Self.Num\n    func both(self: ref/Self) -> (Self.Num, Self.Rest)\n" +
            "contract Lock\n    associate G{origin a} is Guard for uniq{a}/Self\n    associate Count{origin a} is Read and Owned\n    associate Look{origin a} is Read\n" +
            "    func lock(self: uniq/Self) -> Self.G{self}\n    func count(self: ref/Self) -> Self.Count{self}\n    func look(self: ref/Self) -> Self.Look{self}\n    func wipe(self: uniq/Self) -> ()\n" +
            "func lent<M is Lock>(m: uniq/M) -> M.G{m}\n    return m.lock()\n" +
            $"func f<M is Lock>(m: uniq/M) -> i32\n    {use.Replace("|", "\n    ")}\n    m.wipe()\n    return {read}\npublic func main() => ()\n"));

    // SPEC 15.6.4: what the Contract of a clause supplies in several steps (`S.Nx.T is E`) relates S with E where a callable that the clause hands names S.Nx.T, in its signature or in its clauses.
    // `gives`: the member of the Contract; `runs`: that of the Type, whose W stands for both.
    // Refused since Q-1982, also where no callable names it or one only states the identity: S and E are given together in `S is Sr<E>`, E and D in `Give<E, D>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func take(self: ref/Self) -> Self.Nx.T", "func take(self: ref/Self) -> W => self.v", true)]
    [InlineData("func take<V is Self.Nx.T>(self: ref/Self) -> V", "func take<V is W>(self: ref/Self) -> V|        return self.v", true)]
    [InlineData("func take(self: ref/Self) -> Self.Nx", "func take(self: ref/Self) -> Ih<W> => Ih<W>.init(self.v)", true)] // In.get names it.
    [InlineData("func take(self: ref/Self) -> i32", "func take(self: ref/Self) -> i32 => 1", true, "")]
    [InlineData("func take(self: ref/Self) -> i32|        Self.Nx.T is X", "func take(self: ref/Self) -> i32 => 1", true, "")]
    public void AClauseRelatesByWhatTheCallablesThatItHandsName(string gives, string runs, bool owed, string get = "    func get(self: ref/Self) -> Self.T|")
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(
            ("contract In<X>|    associate T|    Self.T is X|" + get + "struct Ih<W is Copy>|    Self is In<W>|    associate T is W|    public let v: W|    public init(v: W) => self.v = v|    public func get(self: ref/Self) -> W => self.v|" +
                $"contract Sr<X>|    associate Nx is In<X>|    {gives}|struct Bx<W is Copy>|    Self is Sr<W>|    associate Nx is Ih<W>|    public let v: W|    public init(v: W) => self.v = v|    public {runs}|" +
                "contract Give<E, D>|    func run<S is Sr<E>>(self: ref/Self, s: S, d: D) -> D|func mid<X is Give<ref{m}/Array<i32>, ref{k}/i32>>(x: X, m: uniq/Array<i32>, k: ref/i32)|    m outlives k|" +
                "    let s = Bx<ref{m}/Array<i32>>.init(m@follow@ref)|    let d = x.run<Bx<ref{m}/Array<i32>>>(s@move, k)|    m@follow = [1, 2, 3, 4]|    let n = d@follow|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4, 23.1.2: a requirement with an input that does not bind has no signature to read, so what the clause that hands it brings is not known; the check goes on.
    [Fact]
    public void AClauseHandsARequirementWithAnInputThatDoesNotBind()
        => Assert.Equal("ComparisonLoanConflict_Kd; UnresolvedBinding_Kd", string.Join("; ", Records("""
            contract Bad<E>
                func arr<K>(self: ref/Self, e: ref/Missing<E>) -> ()
            contract Give<E>
                func sub<S is Bad<E>>(self: ref/Self, e: E, d: S) -> S
            func see<V>(v: V) -> () => ()
            func mid<X is Give<ref{m}/Array<i32>>, S is Bad<ref{m}/Array<i32>>>(x: X, m: uniq/Array<i32>, d: S) -> ()
                let r = x.sub<S>(m@follow@ref, d@move)
                m@follow = []
                see(r@move)
            public func main() => ()

            """).Split("; ").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal)));

    // SPEC 15.6.4: a requirement with parameters of its own is read as it is declared, each of them for itself, so its clauses are known where one names Self or a part of it. What they name
    // and lead to whatever a call gives is fixed, also where the call gives that very Type for such a parameter, as an identity makes it do; where no clause leads there from the signature,
    // the call's giving it relates nothing.
    [Theory]
    [InlineData("func run<S is Take<F>, F is Self.Own>(self: ref/Self, e: E, s: uniq/S)", "T is @Own|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S, F is Self.Own and Num>(self: ref/Self, e: E, s: uniq/S)", "T is @Own|T is Num", "x.run<S, T>(e, g@uniq)", false)]
    [InlineData("func run<S is Take<F>, F is W.(Src).Item>(self: ref/Self, e: E, s: uniq/S)|    W is Src", "W is Src|T is W.(Src).Item|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S is Take<F>, F>(self: ref/Self, e: E, s: uniq/S)|    W is Src|    W.(Src).Item is F", "W is Src|W.(Src).Item is T|S is Take<T>", "x.run<S, T>(e, g@uniq)", true)]
    [InlineData("func run<S is Take<W.(Src).Item>, F>(self: ref/Self, e: E, s: uniq/S, f: Option<F>)|    W is Src", "W is Src|S is Take<W.(Src).Item>", "x.run<S, W.(Src).Item>(e, g@uniq, .None)", true)]
    [InlineData("func run<S is Take<Self.Own>>(self: ref/Self, e: E, s: uniq/S)", "S is Take<@Own>", "x.run<S>(e, g@uniq)", true)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    Self.Own is Num", "@Own is Num", "x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<S>(self: ref/Self, e: E, s: uniq/S)|    W is Take<Self>", "W is Take<X>", "x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<length N, S>(self: ref/Self, e: E, s: [N of S]) -> S|    Self.Own is Num", "@Own is Num", "let y: [1 of S] = [g@move]|g = x.run(e, y@move)", false)]
    public void WhatTheClausesOfARequirementLeadToIsFixedWhateverACallGives(string requirement, string clauses, string call, bool owed)
    {
        const string Give = "Give<ref{m}/Array<i32>, ref{b}/i32, W>";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"associate Own|{requirement}", string.Empty, $"X is {Give}|{clauses.Replace("@Own", $"X.({Give}).Own", StringComparison.Ordinal)}", $"var g = s@move|{call}", "let n = g@move")));
    }

    // SPEC 15.6.4: a clause at a projection of a requirement's own Type parameter relates the parameter, for a projection and its subject are related where a callable of the clauses takes the
    // one or gives it, as `extend` does; so what it leads to takes what comes at the parameter, also where the signature names the projection alone. Where such a clause names nothing else, it
    // relates nothing.
    // Refused since Q-1982, though no callable of `Src` has the projection: the call gives B a Bag of W's Item, and E and W are given together in `Give<E, D, W>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func run<S is Sink<E>>(self: ref/Self, e: E, s: uniq/S)", "|S is Sink<ref{m}/Array<i32>>", "var g = s@move|x.run<S>(e, g@uniq)", true)]
    [InlineData("func run<S is Sums>(self: ref/Self, e: E, s: uniq/S)", "|S is Sums", "var g = s@move|x.run<S>(e, g@uniq)", false)]
    [InlineData("func run<B is Src>(self: ref/Self, e: E, b: uniq/B)|    W is Src|    B.(Src).Item is W.(Src).Item", "", "var g = Bag.init(x.own())|x.run(e, g@uniq)", true)]
    [InlineData("func run<B is Src>(self: ref/Self, e: E, b: uniq/B)|    W is Src|    B.(Src).Item is Num|    W.(Src).Item is Num", "|W.(Src).Item is Num", "var g = Bag.init(x.own())|x.run(e, g@uniq)", true)]
    [InlineData("func run<B is Src>(self: ref/Self, e: E, h: uniq/B.(Src).Item)|    W is Src|    B.(Src).Item is W.(Src).Item", "", "var g = x.own()|x.run<Bag<W.(Src).Item>>(e, g@uniq)", true)]
    public void AProjectionOfARequirementsOwnTypeParameterIsOneWithIt(string requirement, string clauses, string call, bool owed)
    {
        const string Declared = "contract Sink<E>\n    func extend<I is Src>(self: uniq/Self, it: I)\n        I.(Src).Item is E\n" +
            "contract Sums\n    func extend<I is Src>(self: uniq/Self, it: I)\n        I.(Src).Item is Num\n" +
            "struct Bag<V>\n    Self is Src\n    associate Item is V\n    public var v: V\n    public init(v: V) => self.v = v@move\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"func own(self: ref/Self) -> W.(Src).Item|    W is Src|{requirement}", Declared, $"W is Src|X is Give<ref{{m}}/Array<i32>, ref{{b}}/i32, W>{clauses}", call, "let n = g@move")));
    }

    // SPEC 15.6.4: what the declared signature of a requirement names otherwise than by an own Type parameter is fixed, also where a call gives that very Type for one, written or inferred,
    // and where the premises of the caller give it a form: it takes what the signature's other Types bring. A parameter that the call gives a Type without an Origin (`i32`) takes nothing.
    // Refused since Q-1982, where the call gives @I for a parameter, also where the signature has @I past a shared layer alone, in a Function part that leads nowhere, or not at all, and
    // with an @I that is Copy: @I is the Item of W, and E and W are given together in `Give<E, D, W>` (SPEC 15.6.4; a known price).
    // Accepted since Q-1982, where the call gives V the caller's own T and, for f, `turn<@I, T>`: `turn` relates its two Types by nothing, so it hands no Loan on and no run can do harm
    // (`k-owner/guard/trial/gt2/turn-v`); with a function that the caller itself is given it is refused (`gt2/turn-given-i`).
    [Theory]
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I.(Src).Item, e: E, n: Option<T>)", "", "var g = x.deep()|x.run<@I>(g@uniq, e, .None)", true)]
    [InlineData("func run<T>(self: ref/Self, p: uniq/T, h: uniq/@I.(Src).Item, e: E)", "", "var p = x.own()|var g = x.deep()|x.run(p@uniq, g@uniq, e)", true)]
    [InlineData("func run<T>(self: ref/Self, e: E, n: Option<T>) -> @I.(Src).Item", "", "let g = x.run<@I>(e, .None)", true)]
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I, e: E, n: Option<T>)", "", "var g = x.own()|x.run<@I>(g@uniq, e, .None)", true)]
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, e: E, n: Option<T>) -> ref{h}/Array<i32>", "", "let p = x.own()|let g = x.run<@I>(p@ref, e, .None)", true)]
    [InlineData("func run<T>(self: ref/Self, h: uniq/@I, e: E, n: Option<T>)", "|@I is Bag<T>", "var g = x.own()|x.run<Bag<T>>(g@uniq, e, .None)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> T, e: E) -> T", "", "let g = x.run<@I>(x.own(), first<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> T, e: E) -> T", "", "let g = x.run<i32>(1, pick<i32, @I>, e)", false)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), one<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T) -> @I, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), same<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T) -> @I, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), same<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, @I) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), pair<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, (@I) -> i32) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), hands<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, (@I) -> i32) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<@I>(x.own(), x.own(), hands<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, @I) -> i32, e: E) -> T", "|@I is Copy", "let g = x.run<Bag<@I>>(Bag.init(x.own()), Bag.init(x.own()), both<Bag<@I>, @I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, u: T, f: (T, ref/@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), x.own(), look<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: uniq/T, f: (uniq/T, ref/@I) -> (), e: E)", "", "var g = x.own()|x.run<@I>(g@uniq, lay<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: uniq/T, f: (uniq/T, ref/@I) -> (), e: E)", "|@I is Copy", "var g = x.own()|x.run<@I>(g@uniq, lay<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, ref/@I) -> (), e: E)", "|@I is Copy", "var g = x.own()|x.run(g@uniq, lay<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (ref/@I) -> T, e: E) -> T", "", "let g = x.run<@I>(x.own(), seen<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (@I, ref/T) -> ref/T, e: E) -> T", "", "let g = x.run<@I>(x.own(), back<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, ref{static}/i32) -> i32, k: (@I, ref{static}/i32) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), held<@I>, held<@I>, e)", true)]
    [InlineData("func run<T, U>(self: ref/Self, t: T, u: T, f: (T) -> U, k: (U) -> @I, e: E) -> T", "", "let g = x.run<@I, @I>(x.own(), x.own(), same<@I>, same<@I>, e)", true)]
    [InlineData("func run<T, U>(self: ref/Self, t: T, k: (U) -> @I, f: (T) -> U, e: E) -> T", "", "let g = x.run<@I, @I>(x.own(), same<@I>, same<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (ref/T) -> @I, e: E) -> T", "", "let g = x.run<@I>(x.own(), seen<@I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T) -> T, k: (@I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), same<@I>, one<@I>, e)", true)]
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> T", "", "let g = x.run<@I, i32>(x.own(), one<@I>, e)", true)]
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> T", "", "let g = x.run<@I, T>(x.own(), turn<@I, T>, e)", true)]
    [InlineData("func run<T, V>(self: ref/Self, t: T, k: Hold<@I, V>, e: E) -> T", "", "let g = x.run<@I, i32>(x.own(), Hold.init(one<@I>), e)", true)]
    [InlineData("func run<T, V>(self: ref/Self, t: T, f: (@I) -> V, e: E) -> (T, V)", "", "let g = x.run<@I, T>(x.own(), turn<@I, T>, e)", true)]
    [InlineData("func run<T, V>(self: ref/Self, t: T, v: uniq/V, f: (@I) -> V, e: E) -> T", "", "var g = t@move|x.run<@I, T>(x.own(), g@uniq, turn<@I, T>, e)", false)]
    [InlineData("func run<T is Take<K>, K>(self: ref/Self, t: uniq/T, f: (@I) -> K, e: E)", "|@I is Take<T>", "var g = x.own()|x.run<@I, T>(g@uniq, turn<@I, T>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, h: @I, t: uniq/T, e: E)", "", "var g = x.own()|x.run(x.own(), g@uniq, e)", true)]
    [InlineData("func run<T is Src>(self: ref/Self, h: uniq/T.(Src).Item, e: E, n: Option<T>)", "", "var g = x.deep()|x.run<@I>(g@uniq, e, .None)", true)]
    [InlineData("func run<T is Src>(self: ref/Self, p: ref/@I, h: uniq/T.(Src).Item, e: E)", "", "let p = x.own()|var g = x.deep()|x.run<@I>(p@ref, g@uniq, e)", true)]
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, t: uniq/T, e: E)", "", "let p = x.own()|var g = x.own()|x.run<@I>(p@ref, g@uniq, e)", true)]
    [InlineData("func run<T is Src>(self: ref/Self, h: ref/@I, t: uniq/T, e: E)", "", "let p = x.own()|var g = x.own()|x.run<@I>(p@ref, g@uniq, e)", true)]
    [InlineData("func run<T>(self: ref/Self, h: ref/@I, t: T, e: E) -> T", "", "let p = x.own()|let g = x.run(p@ref, x.own(), e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> i32, e: E) -> T", "", "let p = x.own()|let g = x.run<ref/@I>(p@ref, both<ref/@I, @I>, e)", true)]
    [InlineData("func run<T>(self: ref/Self, t: T, f: (T, @I) -> i32, e: E) -> T", "", "let g = x.run<@I>(x.own(), pair<@I>, e)", true)]
    [InlineData("func run<S is @I, R>(self: ref/Self, e: E, s: ref/S, r: uniq/R)", "", "let q = x.own()|var g = x.own()|x.run<@I, @I>(e, q@ref, g@uniq)", true)]
    [InlineData("func run<S is @I, R>(self: ref/Self, e: E, s: ref/R, r: uniq/S)", "", "let q = x.own()|var g = x.own()|x.run<@I, @I>(e, q@ref, g@uniq)", true)]
    public void WhatTheDeclaredSignatureNamesIsFixedWhateverACallGives(string requirement, string clauses, string call, bool owed)
    {
        const string Item = "W.(Src).Item";
        const string Declared = "struct Bag<V>\n    Self is Src\n    associate Item is V\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc pick<A, B>(p: A, q: B) -> A => p@move\nfunc first<A>(p: A, q: A) -> A => p@move\nfunc one<B>(q: B) -> i32 => 1\n" +
            "func same<B>(q: B) -> B => q@move\nfunc both<A, B>(p: A, q: B) -> i32 => 1\nfunc pair<A>(p: A, q: A) -> i32 => 1\nfunc hands<A>(p: A, k: (A) -> i32) -> i32 => 1\nfunc turn<A, B>(q: A) -> B => turn<A, B>(q@move)\nfunc seen<B>(q: ref/B) -> B => seen<B>(q)\n" +
            "func look<A>(p: A, q: ref/A) -> i32 => 1\nfunc lay<A>(p: uniq/A, q: ref/A) -> () => ()\nfunc back<A>(p: A, q: ref/A) -> ref/A => q\nfunc held<B>(p: B, q: ref{static}/i32) -> i32 => 1\n" +
            "struct Hold<A, B>\n    let f: (A) -> B\n    public init(f: (A) -> B) => self.f = f@move\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            $"W is Src|{Item} is Src|func own(self: ref/Self) -> {Item}|func deep(self: ref/Self) -> {Item}.(Src).Item|{requirement}".Replace("@I", Item, StringComparison.Ordinal),
            Declared,
            $"W is Src|{Item} is Src|X is Give<ref{{m}}/Array<i32>, ref{{b}}/i32, W>{clauses.Replace("@I", Item, StringComparison.Ordinal)}",
            call.Replace("@I", Item, StringComparison.Ordinal),
            "let n = g@move")));
    }

    // SPEC 15.6.4: a requirement's own Type parameter and its projections meet by one call of a callable that the clauses hand, from what it is given to what it gives: an Item comes into s
    // where a function takes it, by its own parameter too, where a Property has a set, and where the result may be written through.
    // Refused since Q-1982, also where the callable only reads an Item or only gives one: S and E are given together in `S is Bag<E>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func has(self: ref/Self, x: ref/Self.All.Item) -> bool", true)]
    [InlineData("func take(self: uniq/Self, x: Self.All.Item)", true)]
    [InlineData("func nop<V is Self.All.Item>(self: ref/Self, v: V) -> i32", true)]
    [InlineData("func put<V is Self.All.Item>(self: uniq/Self, v: V)", true)]
    [InlineData("property v: i32|        get()|    func see(self: ref/Self, x: ref/X) -> i32", true)]
    [InlineData("property v: i32|        get()|        set(value: X)", true)]
    [InlineData("func at(self: ref/Self) -> ref{self}/X", true)]
    [InlineData("func at(self: uniq/Self) -> uniq{self}/X", true)]
    public void AnOwnTypeParameterMeetsItsProjectionsByOneCallOfWhatTheClausesHand(string member, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            $"contract Items<X>|    associate Item|    Self.Item is X|contract Bag<X>|    associate All is Items<X>|    {member}|contract Give<E>|    func run<S is Bag<E>>(self: ref/Self, e: E, s: uniq/S)|" +
            "func mid<Q is Give<ref{m}/Array<i32>>, S is Bag<ref{m}/Array<i32>>>(q: Q, m: uniq/Array<i32>, s: S)|    var t = s@move|    q.run<S>(m@follow@ref, t@uniq)|" +
            "    m@follow = [1, 2, 3, 4]|    let n = t@move|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4: what a callable gives leads back to what gave it where a body may write behind it: a value of an abstract Type, and one behind `uniq`.
    // Refused since Q-1982, also where the caller's premises prove the Type Copy, and for a `ref` and what stands behind one: I and V are given together in `I.(Iterator).Item is V`, E and V in
    // `Fold<E, V>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("V", "", true)]
    [InlineData("V", " is Copy", true)]
    [InlineData("ref{k}/i32", "", true)]
    [InlineData("ref{k}/V", "", true)]
    [InlineData("uniq{k}/Option<ref{m}/Array<i32>>", "", true)]
    [InlineData("uniq{k}/Option<V>", " is Copy", true)]
    [InlineData("ref{k}/uniq{k}/Option<V>", " is Copy", true)]
    public void WhatACallableGivesLeadsBackWhereItMayBeWrittenThrough(string given, string premise, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            "contract Fold<E, V>|    func load<I is Iterator>(self: ref/Self, e: E, it: uniq/I) -> ()|        I.(Iterator).Item is V|" +
            $"func fill<X is Fold<ref{{m}}/Array<i32>, {given}>, V{premise}, I is Iterator>(x: ref/X, m: uniq/Array<i32>, k: ref/i32, it: uniq/I) -> ()|    I.(Iterator).Item is {given}|" +
            "    x.load<I>(m@follow@ref, it)|    m@follow = [1, 2, 3, 4]|    let n = it.next()|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4, 8.2.3: an identity makes two Types one and moves nothing: of a parameter without a value or a callable (`H is Option<T>` with an h brings its T), of two forms of one
    // projection, whose names are one, and of the parts of one, which are related over it.
    // Refused since Q-1982, where the identity itself names both: T and U are given together in `H is (T) -> U` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("T", "H is Option<T>", "h: H, ", ".Some(e), ", "Option<@E>, @E, @E, i32", true)]
    [InlineData("U", "H is Option<T>", "h: H, ", ".Some(e), ", "Option<@E>, @E, @E, i32", false)]
    [InlineData("U", "H is Src|H.(Src).Item is () -> T|H.(Src).Item is () -> U", "h: T, ", "e, ", "Fn, @E, @E, i32", true)]
    [InlineData("U", "H is Src|H.(Src).Item is () -> U", "h: T, ", "e, ", "Fn, @E, @E, i32", false)]
    [InlineData("U", "H is (T) -> U", "h: T, ", "e, ", "(@E) -> @E, @E, @E, i32", true)]
    public void AnIdentityOfARequirementsOwnTypeParameterMovesNothing(string into, string clauses, string input, string given, string types, bool owed)
    {
        var (slot, body) = Placed("H", clauses, 8);
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            $"contract Src|    associate Item|struct Fn {{origin z}}|    Self is Src|    associate Item is () -> ref{{z}}/Array<i32>|    let n: Option<ref{{z}}/i32>|contract Give|    func run<{slot}, T, U, K>(self: ref/Self, {input}t: uniq/{into})|{body}" +
            $"func mid<Q is Give> {{origin a}} (q: Q, m: uniq{{a}}/Array<i32>, o: ref{{a}}/Array<i32>)|    var v: ref{{a}}/Array<i32> = o|    let e: ref{{a}}/Array<i32> = m@follow@ref|" +
            $"    q.run<{types.Replace("Fn", "Fn{a}", StringComparison.Ordinal).Replace("@E", "ref{a}/Array<i32>", StringComparison.Ordinal)}>({given}v@uniq)|    m@follow = [1, 2, 3, 4]|    let n = v@follow[0]|public func main() => ()|").Replace('|', '\n')));
    }

    // SPEC 8.2.3, 15.6.4: an identity ties a requirement's own S to W, an argument of the Contract, also behind a raw layer, among other parts, in a Function Type, and in several steps, here by
    // a projection of Z, which is W. What the call gives for S may then hold e. A K that no identity ties is the call's own choice, though it is given beside it.
    [Theory]
    [InlineData("W is raw/S", "W is raw/S")]
    [InlineData("W is (i32, raw/S)", "W is (i32, raw/S)")]
    [InlineData("W is (i32) -> raw/S", "W is (i32) -> raw/S")]
    [InlineData("W is Src|    Z.(Src).Item is S", "W is Src|W.(Src).Item is S")]
    public void AnIdentityTiesARequirementsOwnTypeParameterToTheContract(string tie, string clauses)
    {
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]", Gives("S"));
        Assert.Equal(string.Empty, Gives("K"));

        string Gives(string result)
            => Records(AsksARequirement($"func pick<S, K, Z{(tie.Contains('Z', StringComparison.Ordinal) ? " is W" : string.Empty)}>(self: ref/Self, e: E, k: K) -> {result}|    {tie}", string.Empty, clauses, "let r = x.pick<S, T, W>(e, t@move)", "let n = r@move"));
    }

    // SPEC 8.2.3, 15.6.4: S is a part of W wherever it stands, here in a clause alone or in the signature of a function alone: what the body makes of an S may hold e, by a callable that the clause
    // hands or by the function that the caller gives.
    // Refused since Q-1982, also where I is the call's own choice: E and W are given together in `Give<E, D, W>`, W, S and K in `W is Cv<S, K>`, and W and T in the caller's
    // `S is (W.(Src).Item) -> T` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("I is W", true)]
    [InlineData("I is Src", true)]
    public void APartOfTheContractLendsWhereverItStands(string tie, bool owed)
    {
        var (slots, expected) = ($"{tie}, S is I.(Src).Item", owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty);
        Assert.Equal(expected, Asks($"func pick<{slots}, K>(self: ref/Self, e: E) -> K|    W is Src|    W is Cv<S, K>", "W is Src|W is Cv<S, T>|W.(Src).Item is S", "let r = x.pick<W, S, T>(e)"));
        Assert.Equal(expected, Asks($"func pick<{slots}, K>(self: ref/Self, e: E, f: (S) -> K) -> K|    W is Src", "W is Src|S is (W.(Src).Item) -> T", "let r = x.pick<W, W.(Src).Item, T>(e, s@move)"));

        static string Asks(string requirement, string clauses, string use) => Records(AsksARequirement(requirement, string.Empty, clauses, use, "let n = r@move"));
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4: S is W's Item because the Contract of a clause says so, or one that it refines, a raw layer's target too; it stays so for whoever hands `mk` on, a requirement or a
    // function.
    // Refused since Q-1982, also where no Contract says it: W and S are given together in `W is K0<S>`, E and W in `Give<E, W>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("V", "K2<S>", "S", "h.feed", true)]
    [InlineData("V", "K3<S>", "ref{q}/i32", "h.feed", true)]
    [InlineData("raw/V", "K2<S>", "S", "h.feed", true)]
    [InlineData("V", "K0<S>", "S", "h.feed", true)]
    [InlineData("V", "K2<S>", "ref{q}/i32", "pass", true)]
    [InlineData("V", "K0<S>", "ref{q}/i32", "pass", true)]
    public void WhatAClausesContractSuppliesIsHandedOn(string item, string tie, string result, string call, bool owed)
    {
        var feed = $"<X is Give<ref{{e}}/Array<i32>, W>, W is {tie}, S is Sr<ref{{q}}/i32>>(@Sx: ref/X, e: ref/Array<i32>, q: ref/i32) -> {result}\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2]" : string.Empty, Records(
            $"contract Src\n    associate Item\ncontract K0<V>: Src\ncontract K2<V>: Src\n    Self.(Src).Item is {item}\ncontract K3<V>: K2<V>\ncontract Sr<R>\n    func at(self: ref/Self) -> R\n" +
            $"contract Give<E, W>\n    func mk<S is Sr<ref{{q}}/i32>>(self: ref/Self, e: E, q: ref/i32) -> {result}\n        W is {tie}\n" +
            $"contract Hands\n    func feed{feed.Replace("@S", "self: ref/Self, ", StringComparison.Ordinal)}func pass{feed.Replace("@S", string.Empty, StringComparison.Ordinal)}    return x.mk<S>(e, q)\n" +
            $"func mid<X is Give<ref{{m}}/Array<i32>, W>, W is {tie}, S is Sr<ref{{q}}/i32>, H is Hands>(h: H, x: X, m: uniq/Array<i32>, q: ref/i32) -> ()\n" +
            $"    let r = {call}<X, W, S>(x@ref, m@follow@ref, q)\n    m@follow = [1, 2]\n    let n = r@move\npublic func main() => ()\n"));
    }

    // SPEC 15.6, 15.6.4, 3.5.2: of a value that is Copy a call is given a copy, so what the call leaves at the value's Type comes to the result and to what stands past an exclusive layer, and the
    // caller's own value takes nothing.
    // Refused since Q-1982, where a call gives one S for K and V: what comes at K comes at V too, for W and S are given together in `W is raw/S`, E and W in `Give<E, D, W>`
    // (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func pick<K>(self: ref/Self, e: E, o: K) -> K|    W is raw/K", "W is raw/S|S is Copy", "let r = x.pick<S>(e, s)", "let n = s", false)]
    [InlineData("func pick<K>(self: ref/Self, e: E, o: K) -> K|    W is raw/K", "W is raw/S|S is Copy", "let r = x.pick<S>(e, s)", "let n = r", true)]
    [InlineData("func put(self: ref/Self, e: E, o: Option<W>)", "W is Copy", "x.put(e, w)", "let n = w", false)]
    [InlineData("func put(self: ref/Self, e: E, o: uniq/Option<W>)", "W is Copy", "var v = w|x.put(e, v@uniq)", "let n = v", true)]
    [InlineData("func put<K, V>(self: ref/Self, e: E, o: K, p: uniq/V)|    W is raw/K", "W is raw/S|S is Copy", "var v = s|x.put<S, S>(e, s, v@uniq)", "let n = v", true)]
    [InlineData("func put<K, V>(self: ref/Self, e: E, o: K, p: uniq/K)|    W is raw/K", "W is raw/S|S is Copy", "var v = s|x.put<S, S>(e, s, v@uniq)", "let n = v", true)]
    public void AnArgumentThatIsCopyTakesNothing(string requirement, string clauses, string use, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(requirement, string.Empty, clauses, use, read)));

    // SPEC 15.6.4, 8.2.3: finds the handler of a key in a table that is made from a configuration, and runs it. A row holds its handler behind a raw layer, so the handler may borrow from the
    // configuration, which changes only after its last use.
    [Theory]
    [InlineData("cfg@follow = []|        let n = got.run(3)", "ComparisonLoanConflict_Kd cfg@follow = []")]
    [InlineData("let n = got.run(3)|        cfg@follow = []", "")]
    public void AHandlerOfATableBorrowsFromWhatTheTableIsMadeOf(string use, string conflict)
    {
        var source = ("contract Run|    func run(self: ref/Self, x: i32) -> i32|struct Scale {origin a}|    Self is Run|    Self is Copy|    let by: ref{a}/i32|    public init(by: ref{a}/i32) => self.by = by|" +
            "    public func run(self: ref/Self, x: i32) -> i32 => self.by@follow * x|contract Handlers<E>|    associate Row|    func find<H>(e: E, key: i32) -> H|        Self.(Handlers<E>).Row is (i32, raw/H)|" +
            "struct Scales {origin a}|    Self is Handlers<ref{a}/i32>|    associate Handlers<ref{a}/i32>.Row is (i32, raw/Scale{a})|    public init() => ()|    public func find<H is Scale{a}>(e: ref{a}/i32, key: i32) -> H|" +
            "        return Scale.init(e)|contract Serve<Q>|    func serve(cfg: Q) -> ()|struct Server<T is Handlers<ref{a}/i32>, H is Run and Copy> {origin a}|    T.(Handlers<ref{a}/i32>).Row is (i32, raw/H)|" +
            $"    Self is Serve<uniq{{a}}/Array<i32>>|    let n: Option<ref{{a}}/i32> = .None|    public init() => ()|    public func serve(cfg: uniq{{a}}/Array<i32>) -> ()|        let got: H = T.find<H>(cfg@follow[0]@ref, 1)|        {use}|" +
            "        let next: Array<i32> = [55, 56, 57]|        require n == 21 and next[0] == 55 else => $abort(\"handler\")|func drive<S is Serve<Q>, Q>(cfg: Q) -> ()|    S.serve(cfg@move)|" +
            "func start(cfg: uniq/Array<i32>) -> () => drive<Server<Scales{cfg}, Scale{cfg}>{cfg}, uniq{cfg}/Array<i32>>(cfg)|public func main()|    var cfg: Array<i32> = [7, 8, 9]|    start(cfg@uniq)|").Replace('|', '\n');
        Assert.Equal(conflict, Records(source));
        if (conflict.Length == 0)
        {
            ScalarEmissionTest.EmitFixture("RequirementHandlerTable", source, string.Empty);
        }
    }

    // SPEC 8.2.3, 15.6.4: an own S that a clause makes one with a place at an Origin that the call chooses reads as that place, as the place itself and a tuple of it do. A picker gives back a key of
    // the list, by the view that the caller's function makes of it, or by a function that the place has with it: the caller lends the list for as long as it uses the key.
    [Theory]
    [InlineData("<S is @P>", "q: ref/i32, f: (@E) -> S) -> ref{q}/i32", "return f(e).it", "let r = x.pick<@P>(e, k, f@move)", "(@E) -> @P")]
    [InlineData("<S is @P> {origin u} ", "q: uniq/ref{u}/i32, f: (@E) -> S) -> ()", "q@follow = f(e).it", "var r: ref{b}/i32 = k|    x.pick<@P>(e, r@uniq, f@move)", "(@E) -> @P")]
    [InlineData("<S is @P, G is (@E) -> S>", "q: ref/i32, f: ref/G) -> ref{q}/i32", "return f(e).it", "let r = x.pick<@P, (@E) -> @P>(e, k, f@ref)", "(@E) -> @P")]
    [InlineData("<S is @P> {origin u} ", "q: ref{u}/i32, f: (ref{u}/i32) -> S) -> ref{u}/i32", "return f(q).first(e)", "let r = x.pick<@P>(e, k, f@move)", "(ref{b}/i32) -> @P")]
    [InlineData(" {origin u} ", "q: ref{u}/i32, f: (ref{u}/i32) -> @P) -> ref{u}/i32", "return f(q).first(e)", "let r = x.pick(e, k, f@move)", "(ref{b}/i32) -> @P")]
    [InlineData("<S is (@P, i32)> {origin u} ", "q: ref{u}/i32, f: (ref{u}/i32) -> S) -> ref{u}/i32", "let p = f(q)|        return p.0.first(e)", "let r = x.pick<(@P, i32)>(e, k, f@move)", "(ref{b}/i32) -> (@P, i32)")]
    public void AnOwnTypeParameterReadsAsThePlaceThatItIs(string own, string inputs, string body, string call, string handed)
    {
        var (a, u) = (handed.StartsWith("(@E)", StringComparison.Ordinal) ? "a" : "m", own.Contains("origin u", StringComparison.Ordinal) ? "u" : "q");
        const string Write = "    m@follow = [91, 92]|    let next: Array<i32> = [55, 56]|";
        const string Read = "    let n = r@follow|";
        var made = $"Row{{x: m, o: k}}.init({(a == "a" ? "y@follow[0]@ref" : "y")}, func(z: ref{{m}}/Array<i32>) -> ref{{k}}/i32 => z@follow[0]@ref)";
        var maker = At($"func(y: {handed[1..handed.IndexOf(')', StringComparison.Ordinal)]}) -> {handed[(handed.IndexOf('>', StringComparison.Ordinal) + 2)..]} => ".Replace("{b}", "{k}", StringComparison.Ordinal), "m", "Row{x: m, o: k}") + (handed.Contains("(@P", StringComparison.Ordinal) ? $"({made}, 0)" : made);
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [91, 92]", Records(Source(Write + Read)));
        Assert.Equal(string.Empty, Records(Source(Read + Write)));
        ScalarEmissionTest.EmitFixture($"OwnParameterIsAPlace{own.Length}{inputs.Length}", Source(Read + Write), string.Empty);

        string Source(string use)
            => ("contract Grp|    associate Place{origin o}|struct Row {origin x, origin o}|    public let it: ref{o}/i32|    public let first: (ref{x}/Array<i32>) -> ref{o}/i32|" +
                "    public init(it: ref{o}/i32, first: (ref{x}/Array<i32>) -> ref{o}/i32)|        self.it = it|        self.first = first@move|struct Rows {origin x}|    Self is Grp|    associate Place{origin o} is Row{x: x, o: o}|" +
                $"contract Give<E, F is Grp>|    func pick{own}(self: ref/Self, e: E, {inputs}|".Replace("@E", "E", StringComparison.Ordinal).Replace("@P", $"F.(Grp).Place{{{u}}}", StringComparison.Ordinal) +
                At($"struct First {{origin x}}|    Self is Give<@E, Rows{{x}}>|    public init() => ()|    public func pick{own}(self: ref/Self, e: @E, {inputs}|        {body}|", "x", $"Row{{x: x, o: {u}}}") +
                At($"func mid<X is Give<@E, F>, F is Grp> {{{(a == "a" ? "origin a, " : string.Empty)}origin b}} (x: X, m: uniq{(a == "a" ? "{a}" : string.Empty)}/Array<i32>, k: ref{{b}}/i32, f: {handed}) -> i32|    let e: @E = m@follow@ref|    {call}|{use}    return n|", a, "F.(Grp).Place{b}") +
                $"func go(m: uniq/Array<i32>, k: ref/i32) -> i32|    m outlives k|    return mid<First{{m}}, Rows{{m}}>(First{{m}}.init(), m@move, k, {maker})|" +
                "public func main()|    var list: Array<i32> = [7, 8]|    let key: i32 = 1|    require go(list@uniq, key@ref) == 7 else => $abort(\"key\")|").Replace('|', '\n');

        static string At(string text, string origin, string place) => text.Replace("@E", $"ref{{{origin}}}/Array<i32>", StringComparison.Ordinal).Replace("@P", place, StringComparison.Ordinal);
    }

    // SPEC 8.2.3, 15.6.4: the body that no one sees was written for the declared names. A second name of a place, one of the Contract's, one of two places and one inside another's each read as the
    // clauses make them. The caller lends `m`, or a view of it as the hint, for as long as it uses the key.
    // Refused since Q-1982, where the hint is a view of `m` and has the place's own Type: the caller gives one K for S and T, and K and the key's Origin are given together in
    // `K is F.(Grp).Place{k}` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("", "S is @P, T", "", "", "K, K", "s, f(m@follow@ref), k, f", true)]
    [InlineData("", "S is @P, T", "", "", "K, K", "m@follow@ref, f(s), k, f", true)]
    [InlineData("", "S is V, V is @P, T", "", "", "K, K, F", "m@follow@ref, x.other(), k, f", true)]
    [InlineData(", S", "T", "        S is @P|", ", K", "K", "m@follow@ref, f(s), k, f", true)]
    [InlineData("", "S is T.(Grp).Place{q} and @P, T is Grp", "", "", "K, F", "m@follow@ref, x.other(), k, f", true)]
    [InlineData("", "S is V.(Has).It, V is @P, T", "", "", "K.(Has).It, K, F", "m@follow@ref, x.other(), k, g", true)]
    public void ANameThatTheCallerHasForTwoTypesJoinsNone(string more, string own, string clauses, string given, string call, string handed, bool lends)
    {
        Assert.Equal(lends ? "ComparisonLoanConflict_Kd m@follow = 1" : string.Empty, Records((
            "contract Has|    associate It|contract Grp|    associate Place{origin o} is Has|" +
            $"contract Give<E, F is Grp{more}>|    func other(self: ref/Self) -> F|    func pick<{own}>(self: ref/Self, e: E, hint: T, q: ref/i32, f: (E) -> S) -> ref{{q}}/i32|{clauses}" +
            $"func mid<X is Give<ref{{a}}/i32, F{given}>, F is Grp, K is F.(Grp).Place{{k}}> {{origin a}} (x: X, m: uniq{{a}}/i32, s: ref{{a}}/i32, k: ref/i32, f: (ref{{a}}/i32) -> K, g: (ref{{a}}/i32) -> K.(Has).It) -> i32|" +
            $"    let r = x.pick<{call}>({handed}@move)|    m@follow = 1|    return r@follow|public func main() => ()|")
            .Replace("@P", "F.(Grp).Place{q}", StringComparison.Ordinal).Replace('|', '\n')));
    }

    // SPEC 8.2.3, 15.6.4: a projection of a Type that a requirement's own parameters alone make up is the call's choice as they are, by its own name or by that of a parameter that is one with it. One
    // part of the Contract's makes it no choice, for no clause says which part the projection is.
    [Theory]
    [InlineData("Kv<Y, Q>", false)]
    [InlineData("Kv<D, Q>", true)]
    [InlineData("Kv<Y, Kv<Q, D>>", true)]
    public void AProjectionOfATypeOfOwnParametersIsTheCallsChoice(string subject, bool owed)
    {
        foreach (var (result, tie, last) in new[] { ("Z.(Srg<K>).Item", string.Empty, "i32"), ("S", " is Z.(Srg<K>).Item", "S") })
        {
            var slots = $"S{tie}, Q, Z is {subject} and Srg<K>, K, Y";
            Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2]" : string.Empty, Records((
                Pairs + $"contract Give<E, D>|    func mk<{slots}>(self: ref/Self, e: E) -> {result}|" +
                $"func mid<X is Give<ref{{m}}/Array<i32>, D>, D, {slots}>(x: X, m: uniq/Array<i32>)|" +
                $"    let e: ref{{m}}/Array<i32> = m@follow@ref|    let r = x.mk<{last}, Q, Z, K, Y>(e)|    m@follow = [1, 2]|    let n = r@move|public func main() => ()|").Replace('|', '\n')));
        }
    }

    // SPEC 15.6.4: at a call whose body no one sees `static` takes no Loan of what the callable is given, also where that has a fixed Origin of the caller: the value that has it lasts anyway. Beside it
    // another Origin takes one, and an identity or a clause that makes the key itself last keeps it lent.
    [Theory]
    [InlineData("(ref{o}/i32) -> ref{static}/i32", "", "let r = f(h@follow[0]@ref)", "r", false)]
    [InlineData("(ref{o}/i32) -> (ref{static}/i32, ref{u}/i32)", "", "let r = f(h@follow[0]@ref).0", "r", false)]
    [InlineData("(ref{o}/i32) -> (ref{static}/i32, ref{u}/i32)", "", "let r = f(h@follow[0]@ref).1", "r", true)]
    [InlineData("(ref{o}/i32) -> ref{(static and u)}/i32", "", "let r = f(h@follow[0]@ref)", "r", true)]
    [InlineData("(ref{o}/i32, uniq/ref{static}/i32) -> ()", "", "var s: ref{static}/i32 = one|    f(h@follow[0]@ref, s@uniq)", "s", false)]
    [InlineData("(ref{o}/i32, uniq/ref{u}/i32) -> ()", "", "var s: ref{u}/i32 = k|    f(h@follow[0]@ref, s@uniq)", "s", true)]
    [InlineData("(ref{static}/i32) -> ref{static}/i32", "    h outlives static|", "let r = f(h@follow[0]@ref)", "r", true)]
    public void StaticTakesNoLoanOfACallableThatNoOneSees(string callable, string clause, string call, string read, bool lends)
    {
        var named = new[] { "o", "u" }.Where(x => Regex.IsMatch(callable, $@"\b{x}\b")).ToArray();
        var header = named.Length == 0 ? string.Empty : $" {{{string.Join(", ", named.Select(static x => $"origin {x}"))}}} ";
        Assert.Equal(lends ? "ComparisonLoanConflict_Kd h@follow = []" : string.Empty, Records(
            $"func run{header}(f: {callable}, h: uniq{At("o")}/Array<i32>, k: ref{At("u")}/i32, one: ref{{static}}/i32) -> i32|{clause}    {call}|    h@follow = []|    return {read}@follow|public func main() => ()|".Replace('|', '\n')));

        string At(string origin) => named.Contains(origin) ? $"{{{origin}}}" : string.Empty;
    }

    // SPEC 15.2.3, 15.6.4: `static` in the name of a part is no place that is `static`: the family may store what it was given in it, and a tool that takes the part gives that back as the family's item.
    [Theory]
    [InlineData("F.Pl{@}", true)]
    [InlineData("Option<F.Pl{@}>", true)]
    [InlineData("(F.Pl{@}, i32)", true)]
    [InlineData("ref{@}/i32", false)]
    public void APartNamedWithStaticTakesALoan(string place, bool lends)
    {
        const string Write = "    h@follow = []|";
        const string Read = "    let n = took(r@move)|";
        Assert.Equal(lends ? "ComparisonLoanConflict_Kd h@follow = []" : string.Empty, Records(Source(Write + Read)));
        Assert.Equal(string.Empty, Records(Source(Read + Write)));

        string Source(string use)
            => ($"contract Gp|    associate It|    associate Pl{{origin a}}|contract Take<F is Gp>|    func take {{origin e}} (self: ref/Self, i: ref{{e}}/i32, p: {At("e")}) -> Option<F.It>|func took<T>(t: T) -> i32 => 1|" +
                $"func made<F is Gp, D is Take<F>, U>(f: (U) -> {At("static")}, u: U, d: ref/D, o: ref{{static}}/i32) -> Option<F.It>|    return d.take(o, f(u@move))|" +
                $"func run<F is Gp, D is Take<F>> {{origin v}} (f: (ref{{v}}/i32) -> {At("static")}, d: ref/D, o: ref{{static}}/i32, h: uniq{{v}}/Array<i32>) -> i32|" +
                $"    let r = made<F, D, ref{{v}}/i32>(f@move, h@follow[0]@ref, d, o)|{use}    return n|public func main() => ()|").Replace('|', '\n');

        string At(string origin) => place.Replace("@", origin, StringComparison.Ordinal);
    }

    // SPEC 8.2.3, 15.6.4: a requirement that a contract hands its body is read once more at each choice of its Origins at which a clause names a place: one of its signature, of a clause of its own or
    // of what its Types store. A picker makes a view of the list by the caller's function, has the family find the key in it and gives that back: the caller lends the list for as long as it uses the key.
    [Theory]
    [InlineData(" {origin o} (p: @P{o}) -> ref{o}/i32", "p.it", "(v@move)")]
    [InlineData("<T is Self.(Grp).Place{q}>(p: T, q: ref/i32) -> ref{q}/i32", "p.it", "<Q.(Grp).Place{q}>(v@move, q)")]
    [InlineData("(q: ref/i32, p: @P{q}) -> ref{q}/i32", "p.it", "(q, v@move)")]
    [InlineData(" {origin o, origin n} (p: @P{(o and n)}, a: ref{o}/i32, b: ref{n}/i32) -> ref{(o and n)}/i32", "p.it", "(v@move, q, q)")]
    [InlineData("(p: Held<Self>) -> ref{p.o}/i32", "p.at.it", "(Held<Q>{q}.init(v@move))")]
    public void ARequirementIsReadAtEachPlaceThatAClauseNames(string find, string found, string call)
    {
        const string Write = "    m@follow = [91, 92]|    let next: Array<i32> = [55, 56]|";
        const string Read = "    let n = r@follow|";
        const string Known = "        Q.(Grp).Place{q} is D|";
        Picks("D", "View{k}", "Q is Grp", "D", Known, "K", "Q", string.Empty);
        Picks("D", "View{k}", "Q is Grp", "Q.(Grp).Place{q}", Known, "K", "Q", string.Empty);
        Picks("F", "Views", "S is F.(Grp).Place{p} and Q.(Grp).Place{q}, Q is Grp", "S", string.Empty, "F", "K, Q", ", k"); // One Type that two families have.

        // `given`: the Contract's Type parameter; `own`: the picker's; `made`: what the function makes; `tie`: the clause about a projection that names the place; `more`: the argument p.
        void Picks(string given, string image, string own, string made, string tie, string at, string types, string more)
        {
            var slot = given == "F" ? "F is Grp" : given;
            Assert.Equal("ComparisonLoanConflict_Kd m@follow = [91, 92]", Records(Source(Write + Read)));
            Assert.Equal(string.Empty, Records(Source(Read + Write)));
            if (made == "D")
            {
                ScalarEmissionTest.EmitFixture($"RequirementAtAPlace{find.Length}", Source(Read + Write), string.Empty);
            }

            string Source(string use)
                => ($"contract Grp|    associate Place{{origin o}}|    func key{find.Replace("@P", "Self.Place", StringComparison.Ordinal)}|struct View {{origin o}}|    public let it: ref{{o}}/i32|    public init(it: ref{{o}}/i32) => self.it = it|" +
                    "struct Held<Q is Grp> {origin o}|    public let at: Q.(Grp).Place{o}|    public init(at: Q.(Grp).Place{o}) => self.at = at@move|struct Views|    Self is Grp|    associate Place{origin o} is View{o}|    public init() => ()|" +
                    $"    public func key{find.Replace("@P", "View", StringComparison.Ordinal).Replace("<Self>", "<Views>", StringComparison.Ordinal).Replace(" {origin o} (p: View{o}) -> ref{o}/i32", "(p: View) -> ref{p.o}/i32", StringComparison.Ordinal)}|        return {found}|contract Give<E, {slot}>|    {Pick("E")}" +
                    $"struct First<{slot}> {{origin x}}|    Self is Give<ref{{x}}/Array<i32>, {given}>|    public init() => ()|    public {Pick("ref{x}/Array<i32>")}        let v: Q.(Grp).Place{{q}} = f(e)|        return Q.key{call}|" +
                    $"func mid<X is Give<ref{{a}}/Array<i32>, {at}>, F is Grp, Q is Grp, K is F.(Grp).Place{{k}} and Q.(Grp).Place{{k}}> {{origin a}} (x: X, m: uniq{{a}}/Array<i32>, k: ref/i32, f: (ref{{a}}/Array<i32>) -> K) -> i32|" +
                    $"    let r = x.pick<{types}>(m@follow@ref, k{more}, f@move)|{use}    return n|func go(m: uniq/Array<i32>, k: ref/i32) -> i32|    m outlives k|" +
                    $"    return mid<First<{image}>{{m}}, Views, Views, View{{k}}>(First<{image}>{{m}}.init(), m@move, k, func(y: ref{{m}}/Array<i32>) -> View{{k}} => View{{k}}.init(y@follow[0]@ref))|" +
                    "public func main()|    var list: Array<i32> = [7, 8]|    let one: i32 = 1|    require go(list@uniq, one@ref) == 7 else => $abort(\"key\")|").Replace('|', '\n');

            string Pick(string list) => $"func pick<{own}>(self: ref/Self, e: {list}, {(more.Length > 0 ? "p: ref/i32, " : string.Empty)}q: ref/i32, f: ({list}) -> {made}) -> ref{{q}}/i32|{tie}";
        }
    }

    // SPEC 8.2.3, 15.6.4: a requirement names a place also by a function that one of its Types keeps: a family's opener keeps the function that finds the key in a view, or the family is given a holder
    // with the function that makes the view. A picker gives the key back: the caller lends the list for as long as it uses that.
    [Theory]
    [InlineData("opener(q: ref/i32) -> Keeps<Self>{o: q, x: q}", "(Q.(Grp).Place{o}) -> ref{o}/i32")]
    [InlineData("key(p: Keeps<Self>) -> ref{p.o}/i32", "(ref{x}/Array<i32>) -> Q.(Grp).Place{o}")]
    public void AFunctionThatATypeKeepsIsReadAtThePlaceThatAClauseNames(string requirement, string kept)
    {
        const string Write = "    m@follow = [91, 92]|";
        const string Read = "    let n = r@follow|";
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [91, 92]", Records(Source(Write + Read)));
        Assert.Equal(string.Empty, Records(Source(Read + Write)));

        string Source(string use)
            => ($"contract Grp|    associate Place{{origin o}}|    func {requirement}|struct Keeps<Q is Grp> {{origin o, origin x}}|    let at: ref{{x}}/i32|    public let kept: {kept}|" +
                "contract Give<E, D>|    func pick<Q is Grp>(self: ref/Self, e: E, q: ref/i32, f: (E) -> D) -> ref{q}/i32|        Q.(Grp).Place{q} is D|" +
                "func mid<X is Give<ref{a}/Array<i32>, K>, Q is Grp, K> {origin a} (x: X, m: uniq{a}/Array<i32>, k: ref/i32, f: (ref{a}/Array<i32>) -> K) -> i32|    Q.(Grp).Place{k} is K|" +
                $"    let r = x.pick<Q>(m@follow@ref, k, f@move)|{use}    return n|public func main() => ()|").Replace('|', '\n');
    }

    // SPEC 8.2.3, 15.6.4: the premise of the function called names the Type of a guard at the Origin that it locks at, so what the guard gives out is what the table was given: the caller lends the list for it.
    [Theory]
    [InlineData("ref{@}/i32")]
    [InlineData("Option<ref{@}/i32>")]
    [InlineData("(ref{@}/i32, ref{static}/i32)")]
    public void AMemberGivesAtThePlaceThatItsPremiseNames(string value)
    {
        const string Write = "    h@follow = []|";
        const string Read = "    let n = took(r@move)|";
        Assert.Equal("ComparisonLoanConflict_Kd h@follow = []", Records(Source(Write + Read)));
        Assert.Equal(string.Empty, Records(Source(Read + Write)));

        string Source(string use)
            => ("contract Table|    associate Guard{origin a}|    func lock(self: ref/Self, x: ref/i32) -> Self.Guard{x}|struct Held<T> {origin a}|    let t: ref{a}/i32|    public let v: T|" +
                "    public init(t: ref{a}/i32, v: T)|        self.t = t|        self.v = v@move|    public func out(self: Self) -> T => self.v@move|func took<T>(t: T) -> i32 => 1|" +
                $"func found<M is Table>(m: ref/M, x: ref/i32, w: ref/i32) -> {At("w")}|    M.Guard{{x}} is Held<{At("w")}>{{x}}|    return m.lock(x).out()|" +
                $"func run<M is Table> {{origin o}} (m: ref/M, h: uniq{{o}}/Array<i32>, k: ref{{o}}/i32) -> i32|    M.Guard{{o}} is Held<{At("o")}>{{o}}|    let r = found(m, h@follow[0]@ref, k)|{use}    return n|" +
                "public func main() => ()|").Replace('|', '\n');

        string At(string origin) => value.Replace("@", origin, StringComparison.Ordinal);
    }

    // SPEC 15.6.4: a builder puts two things in a pair and gives the part that a key names. Where it makes one of them out of the list, by a callable of its clauses, the part may lend the list;
    // where both are given to it, it lends nothing of the list, which it is only shown.
    [Theory]
    [InlineData("", " is Make<@E>", "Y.make(e)", "", true)]
    [InlineData(", y: Y", "", "y@move", ", Seen{a}.init(s)", false)]
    public void APartOfAPairThatABuilderMakesLendsWhatItIsMadeOf(string input, string clause, string made, string given, bool owed)
    {
        var source = (Pairs + "contract Make<E>|    func make(e: E) -> Self|contract Num|    func num(self: ref/Self) -> i32|struct Seen {origin o}|    Self is Num|    Self is Make<ref{o}/Array<i32>>|    let it: ref{o}/Array<i32>|" +
            "    public init(it: ref{o}/Array<i32>) => self.it = it|    public func num(self: ref/Self) -> i32 => self.it@follow[0]|    public func make(e: ref{o}/Array<i32>) -> Seen{o} => Seen.init(e)|" +
            "group Parts|    public func taken<P is Srg<K>, K>(p: P, key: K) -> P.(Srg<K>).Item|        return p@move.part(key@move)|    public func numOf<T is Num>(t: T) -> i32|        return t.num()|" +
            Mk("contract Give<E>|    func", "E") + Mk("struct First {origin x}|    Self is Give<ref{x}/Array<i32>>|    public init() => ()|    public func", "ref{x}/Array<i32>") +
            $"        let z: Z = Kv<Y, Q>.init({made}, q@move)|        return Parts.taken<Z, K>(z@move, key@move)|" +
            $"func mid<X is Give<ref{{m}}/Array<i32>>, Q, Z is Kv<Y, Q> and Srg<K>, K, Y{clause.Replace("@E", "ref{m}/Array<i32>", StringComparison.Ordinal)}>(x: X, m: uniq/Array<i32>, q: Q, key: K{input}) -> i32|" +
            $"    Z.(Srg<K>).Item is Num|    let e: ref{{m}}/Array<i32> = m@follow@ref|" +
            $"    let r = x.mk<Q, Z, K, Y>(e, q@move, key@move{(input.Length == 0 ? string.Empty : ", y@move")})|    m@follow = [91, 92]|    let next: Array<i32> = [55, 56]|    return Parts.numOf(r@move)|" +
            $"func go {{origin a}} (m: uniq{{a}}/Array<i32>, s: ref{{a}}/Array<i32>) -> i32 => mid<First{{a}}, i32, Kv<Seen{{a}}, i32>, i32, Seen{{a}}>(First{{a}}.init(), m@move, 5, 0{given})|" +
            "public func main()|    var list: Array<i32> = [7, 8]|    let spare: Array<i32> = [3, 4]|    require go(list@uniq, spare@ref) == 3 else => $abort(\"part\")|").Replace('|', '\n');
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [91, 92]" : string.Empty, Records(source));
        if (!owed)
        {
            ScalarEmissionTest.EmitFixture("RequirementPairPart", source, string.Empty);
        }

        string Mk(string head, string list) => $"{head} mk<Q, Z is Kv<Y, Q> and Srg<K>, K, Y{clause.Replace("@E", list, StringComparison.Ordinal)}>(self: ref/Self, e: {list}, q: Q, key: K{input}) -> Z.(Srg<K>).Item|";
    }

    // SPEC 15.6.4, 6.4.1: a virtual function whose body the call does not see brings what it is given to T where a premise has both names, one of its own (`M.H{m} is T`) or one of the Type around
    // it (`M.H{q} is T`).
    // Accepted since Q-1982, where no premise has both, with a clause of its own as without one: another body comes there only with an object that is seen through its base, and each way to such a
    // view asks that the object is Owned (`k-owner/guard/trial/op`), so it keeps no Loan and no run can do harm.
    [Theory]
    [InlineData("{origin q}", "", "", "M is Hv", false)]
    [InlineData("{origin q}", "", "|        M is Hv", "M is Hv", false)]
    [InlineData("{origin q}", "M.H{q} is T", "|        M is Hv", "M is Hv|M.H{q} is T", true)]
    [InlineData("", "", "|        M is Hv|        M.H{m} is T", "M is Hv|M.H{m} is T", true)]
    [InlineData("", "M is Owned", "|        M is Hv|        M is Owned", "M is Hv|M is Owned", false)]
    public void AnUnseenVirtualIsItsOwnGroupWithAClauseOfItsOwn(string owner, string outside, string own, string clauses, bool owed)
    {
        var ((slots, body), (given, rest), held) = (Placed("M, T", $"M is Hv|{outside}", 4), Placed("M, T", clauses, 4), owner.Length == 0 ? string.Empty : "{q}");
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd m" : string.Empty, Records((
            $"contract Hv|    associate H{{origin a}}|    func lend(self: uniq/Self) -> Self.H{{self}}|open struct Vb<{slots}> {owner}|{body}    let n: Option<{(owner.Length == 0 ? "i32" : "ref{q}/i32")}>|    let k: Option<raw/M>|    let l: Option<raw/T>|" +
            $"    public init()|        self.n = .None|        self.k = .None|        self.l = .None|    public virtual func go(self: objref/Self, m: uniq{held}/M, t: uniq/T) -> (){own}|        ()|" +
            $"func wipe<M>(m: uniq/M) -> () => ()|func see<T>(t: ref/T) -> () => ()|func run<{given}>{(owner.Length == 0 ? string.Empty : " {origin q} ")}(x: objref/Vb<M, T>{held}, m: uniq{held}/M, t: uniq/T) -> ()|{rest}    x.go(m, t)|" +
            "    wipe<M>(m)|    see<T>(t@ref)|public func main() => ()|").Replace('|', '\n')));
    }

    // SPEC 15.6.4: a value of a requirement's own Type parameter moves whole, each place of what the call gives to the same place, also through
    // a function from T to T. A function that the caller gives may move one place to another by its own clause (`cross`), which the call has to prove: that relates the two.
    // Accepted since Q-1982, where the body gives a K for it and takes one back: the caller chose K before the region of g began, so a K holds nothing that g lends (SPEC 15.3.6) and no run can do
    // harm (`k-owner/guard/trial/gt2/whole-v`).
    [Theory]
    [InlineData("t: uniq/T)", "g@uniq", false)]
    [InlineData("t: uniq/T, f: (T) -> T)", "g@uniq, same", false)]
    [InlineData("t: uniq/T, f: (T) -> K)", "g@uniq, into", false)]
    [InlineData("t: uniq/T, f: (T) -> K, h: (K) -> T)", "g@uniq, into, into", false)]
    [InlineData("t: uniq/T, f: (T) -> T)", "g@uniq, cross", true)]
    public void AValueOfAnOwnTypeParameterMovesWhole(string inputs, string arguments, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            $"contract C<K>|    func run<T>(self: ref/Self, {inputs}|struct Pr{{origin p, origin q}}|    public var x: ref{{p}}/Array<i32>|    public var y: ref{{q}}/Array<i32>|" +
            "    public init(x: ref{p}/Array<i32>, y: ref{q}/Array<i32>)|        self.x = x|        self.y = y|func same<B>(q: B) -> B => q@move|func into<A, B>(q: A) -> B => into<A, B>(q@move)|" +
            "func cross(v: Pr) -> Pr{p: v.p, q: v.q}|    v.p outlives v.q|    return Pr.init(v.x, v.x)|" +
            $"func mid<X is C<K>, K>(x: X, m: uniq/Array<i32>, k: ref/Array<i32>, i: K) -> i32|    var g = Pr.init(m@follow@ref, k)|    x.run({arguments})|    let r = g.y|" +
            "    m@follow = [1, 2, 3, 4]|    return r@follow[0]|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.3.6, 15.6.5, 15.6: the caller chose each abstract Type of a body before a region of the body began, so what stands at a region comes to none of them: a callback that has borrowed
    // a local is given to X, and X holds nothing of it afterwards. It comes there where the region leads to a fixed Origin of the body, and to a Type whose name holds the region.
    [Theory]
    [InlineData("Feed", "Array<X.Item>", "var got: Array<X.Item> = []|var take = func [got@uniq] (item: X.Item) => got.append(item@move)|_ = x.drain(take@uniq)|_ = x.drain(take@uniq)|return got@move", "")]
    [InlineData("Feed", "i32", "var n = 0|var add = func [n@uniq] (item: X.Item) => n@follow += 1|while x.drain(add@uniq)|    ()|return n", "")]
    [InlineData("Put<ref{m}/Array<i32>>", "()", "let e = m@follow@ref|x.put(e)|m@follow = [1, 2, 3, 4]", "m@follow = [1, 2, 3, 4]")]
    [InlineData("Put<ref{m}/Array<i32>>", "()", "m@follow = [1, 2, 3, 4]|let e = m@follow@ref|x.put(e)", "")]
    [InlineData("Mk<F>", "()", "var l: Array<i32> = [1]|let r = x.make(l@ref)|l = [2]|eat(r@move)", "l = [2]")]
    [InlineData("Mk<F>", "()", "var l: Array<i32> = [1]|let r = x.make(l@ref)|eat(r@move)|l = [2]", "")]
    public void WhatStandsAtARegionComesToNoAbstractTypeOfTheBody(string contract, string result, string body, string conflict)
        => Assert.Equal(conflict.Length == 0 ? string.Empty : $"ComparisonLoanConflict_Kd {conflict}", Records((
            "contract Feed|    associate Item|    func drain<F is Callable<uniq, (Item) -> ()>>(self: uniq/Self, sink: uniq/F) -> bool|contract Put<V>|    func put(self: uniq/Self, v: V)|contract Fam|    associate Place{origin o}|" +
            "contract Mk<F is Fam>|    func make(self: uniq/Self, e: ref/Array<i32>) -> F.(Fam).Place{e}|func eat<T>(t: T) => ()|" +
            $"func mid<X is {contract}, F is Fam>(x: uniq/X, m: uniq/Array<i32>, f: Option<F>) -> {result}|    {body.Replace("|", "|    ", StringComparison.Ordinal)}|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.2.3, 15.6.4: what an unresolved projection may store has an Origin of each argument that it names, those of its subject among them (`F.(Grp).Place{u}.(Has).It`): what a call lends at
    // `u` is lent as long as a part of it is used, in the result, in a slot of the caller and in a Field, and nothing at another Origin is.
    [Theory]
    [InlineData("(e: ref/Array<i32>) -> @P", "let r = x.make(l@ref)", "eat(r@move)", true)]
    [InlineData("(e: uniq/Array<i32>) -> @P", "let r = x.make(l@uniq)", "eat(r@move)", true)]
    [InlineData("(e: ref/Array<i32>) -> (@P, i32)", "let r = x.make(l@ref)", "eat(r@move)", true)]
    [InlineData("(e: ref/Array<i32>) -> @P.(In).It", "let r = x.make(l@ref)", "eat(r@move)", true)]
    [InlineData(" {origin u} (e: ref{u}/Array<i32>, to: uniq/Option<@P>) -> ()", "var r = x.none(k@ref)|x.make(l@ref, r@uniq)", "eat(r@move)", true)]
    [InlineData("(e: ref/Array<i32>) -> @P", "let p = Page<F>.init(x.make(l@ref))", "eat(p@move)", true)]
    [InlineData("(e: ref/Array<i32>, o: ref/Array<i32>) -> @P", "let r = x.make(k@ref, l@ref)", "eat(r@move)", false)]
    public void WhatAProjectionsSubjectNamesIsLentWithThePart(string make, string call, string use, bool owed)
    {
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd l = [9]" : string.Empty, Lent($"l = [9]|{use}"));
        Assert.Equal(string.Empty, Lent($"{use}|l = [9]"));

        string Lent(string last)
            => Records((
                "contract In|    associate It|contract Has|    associate It is In|contract Grp|    associate Place{origin o} is Has|contract Mk<F is Grp>|    func none(self: ref/Self, v: ref/Array<i32>) -> Option<F.(Grp).Place{v}.(Has).It>|" +
                $"    func make{make.Replace("(e: ", "(self: ref/Self, e: ", StringComparison.Ordinal)}|struct Page<F is Grp> {{origin z}}|    public let it: F.(Grp).Place{{z}}.(Has).It|    public init(it: F.(Grp).Place{{z}}.(Has).It) => self.it = it@move|" +
                "func eat<T>(t: T) => ()|func mid<X is Mk<F>, F is Grp>(x: X, f: Option<F>)|    var l: Array<i32> = [1]|    let k: Array<i32> = [2]|" +
                $"    {call.Replace("|", "|    ", StringComparison.Ordinal)}|    {last.Replace("|", "|    ", StringComparison.Ordinal)}|public func main() => ()|").Replace("@P", $"F.(Grp).Place{{{(make[0] == '(' ? "e" : "u")}}}.(Has).It", StringComparison.Ordinal).Replace('|', '\n'));
    }

    // SPEC 8.2.3, 15.6.4: where an identity makes two parameters of a requirement's own one, the body has the one's value for the other's, each place for the same one.
    // Without an identity two parameters have nothing in common.
    [Theory]
    [InlineData(" is Option<T>", "Option<ref{a}/Array<i32>>", ".Some(m@follow@ref)", true)]
    [InlineData(" is T", "ref{a}/Array<i32>", "m@follow@ref", true)]
    [InlineData("", "ref{a}/Array<i32>", "m@follow@ref", false)]
    public void AnIdentityMakesTwoOwnTypeParametersOne(string clause, string type, string given, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            $"contract C|    func run<H{clause}, T>(self: ref/Self, h: H, t: uniq/T)|func mid<X is C> {{origin a}} (x: X, m: uniq{{a}}/Array<i32>, k: ref{{a}}/Array<i32>) -> i32|    var v: ref{{a}}/Array<i32> = k|" +
            $"    x.run<{type}, ref{{a}}/Array<i32>>({given}, v@uniq)|    m@follow = [1, 2, 3, 4]|    return v@follow[0]|public func main() => ()|").Replace('|', '\n')));

    [Theory]
    [InlineData(" is T", "x", true)]
    [InlineData(" is T", "y", false)]
    [InlineData("", "x", false)]
    public void AnIdentityMakesEachPlaceOneWithTheSameOne(string clause, string read, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            $"contract C|    func run<T, U{clause}>(self: ref/Self, t: uniq/T, u: uniq/U)|struct Pr{{origin p, origin q}}|    public var x: ref{{p}}/Array<i32>|    public var y: ref{{q}}/Array<i32>|" +
            "    public init(x: ref{p}/Array<i32>, y: ref{q}/Array<i32>)|        self.x = x|        self.y = y|" +
            "func mid<X is C> {origin a} (x: X, m: uniq{a}/Array<i32>, k: ref{a}/Array<i32>, j: ref/Array<i32>) -> i32|    var g: Pr{p: a, q: j} = Pr.init(m@follow@ref, j)|" +
            $"    var h: Pr{{p: a, q: j}} = Pr.init(k, j)|    x.run<Pr{{p: a, q: j}}, Pr{{p: a, q: j}}>(g@uniq, h@uniq)|    let r = h.{read}|    m@follow = [1, 2, 3, 4]|    return r@follow[0]|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4: `t: T` is given `uniq/I`, whose borrow of g comes neither into the I behind it nor into anything that lasts.
    [Fact]
    public void ABorrowThatARequirementIsGivenByValueEndsWithTheCall()
        => Assert.Equal(string.Empty, Records("contract C\n    func run<T>(self: ref/Self, t: T)\nfunc mid<X is C, I>(x: X, i: I)\n    var g = i@move\n    x.run(g@uniq)\n    let n = g@move\npublic func main() => ()\n"));

    // SPEC 15.6.4: each Origin that the signature, its Constraints or the reference names relates to each other one, also a D that a clause alone names: e comes by it into what stores an
    // S.Item. No Loan stays where the signature has a name past a shared layer alone (`key: ref/K`), or in no place.
    [Theory]
    [InlineData("s: uniq/Box<S>)|        S.Item is D", true)]
    [InlineData("s: ref/Box<S>)|        S.Item is D", false)]
    [InlineData("s: uniq/Box<S>)|        D is Copy", false)]
    public void ANameThatAClauseAloneHasPassesALoanOn(string rest, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records((
            "contract Src|    associate Item|struct Tag<W>|    Self is Src|    associate Src.Item is W|    public init() => ()|struct Box<I is Src>|    public var item: Option<I.Item>|    public init(item: I.Item) => self.item = .Some(item@move)|" +
            $"contract Give<E, D>|    func run<S is Src>(self: ref/Self, e: E, {rest}|func mid<X is Give<ref{{m}}/Array<i32>, ref{{k}}/i32>>(x: X, m: uniq/Array<i32>, k: ref/i32)|" +
            $"    var s: Box<Tag<ref{{k}}/i32>> = Box<Tag<ref{{k}}/i32>>.init(k)|    x.run<Tag<ref{{k}}/i32>>(m@follow@ref, s@{(rest.StartsWith("s: ref", StringComparison.Ordinal) ? "ref" : "uniq")})|" +
            "    m@follow = [1, 2, 3, 4]|    let n = s@move|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4: what a requirement leaves at an Origin that each call of it chooses goes on, where a generic function hands the requirement on, to each Origin of the function that what
    // leads there may lead to, one that no clause of the function names (`W.(Src).Item`) to any; and to no other, whichever clause says it stands first.
    // Refused since Q-1982, also where the requirement leaves nothing at the result: m, b and W are given together in `X is Give<ref{m}/Array<i32>, @R, W>`, a premise of `feed`, or m and W
    // in `X is Give<ref{m}/Array<i32>, T, W>` and W and b in `W is Cc<i32, @R>` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cv<D, ref{q}/i32>", "W is Cv<@R, @R>", "@R", "return x.pick(m, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cx<D, ref{q}/i32>", "W is Cx<@R, @R>", "@R", "return x.pick(m, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Ci<ref{q}/i32>", "W is Ci<@R>", "@R", "return x.pick(m, k)", true)]
    [InlineData("func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (D) -> ref{u}/i32) -> ref{u}/i32", "", "@R", "return x.pick(m, k, f@move)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cv<D, ref{q}/i32>", "W is Cv<@R, @R>", "ref{o}/i32", "let n = x.pick(m, k)|return o", false)]
    [InlineData("func pick {origin u} (self: ref/Self, e: E, q: ref{u}/i32, f: (D) -> ref{u}/i32) -> i32", "", "@R", "let n = x.pick(m, k, f@move)|return k", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cc<D, ref{q}/i32>", "X is Give<ref{m}/Array<i32>, T, W>|W is Cc<T, @R>", "@R", "return x.pick(m, k)", true)]
    [InlineData("func pick(self: ref/Self, e: E, q: ref/i32) -> ref{q}/i32|    W is Cc<i32, ref{q}/i32>", "X is Give<ref{m}/Array<i32>, T, W>|W is Cc<i32, @R>", "@R", "return x.pick(m, k)", true)]
    public void ARequirementThatIsHandedOnLeavesAtWhatTheFunctionChooses(string requirement, string clauses, string result, string body, bool owed)
        => Assert.Equal(owed ? "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]" : string.Empty, Records(AsksARequirement(
            requirement,
            Lines($"func feed<{Asked("X, W, T", clauses).Slots}> {{origin b}} (x: ref/X, m: ref/Array<i32>, k: @R, o: ref/i32, f: (@R) -> @R) -> {result}", 0, "b") + Lines(body, 4, "b"),
            clauses,
            "let r = feed<X, W, T>(x@ref, e, k, o, f@move)",
            "let n = r@follow")));

    // SPEC 15.6.4: a declaration that a chain names again, at another reference, is no recursion (SPEC 8.3.3) and no limit.
    [Fact]
    public void ADeclarationThatAChainRepeatsIsWalked()
    {
        var (slot, clauses) = Placed("T", "T is Wr<i32>|T.(Wr<i32>).In is Wr<bool>|T.(Wr<i32>).In.(Wr<bool>).In is Wr<i32>", 4);
        Assert.Equal(string.Empty, Records($"contract Wr<X>\n    associate In\nfunc f<{slot}>(t: ref/T, k: ref/i32) -> bool\n{clauses}    return true\nfunc g<{slot}>(t: ref/T, k: ref/i32) -> bool\n{clauses}    return f<T>(t, k)\n" +
            $"func mid<{slot}>(m: uniq/Array<i32>, t: ref/T, w: ref/i32)\n    m outlives w\n{clauses}    let e: ref{{w}}/i32 = m@follow[0]@ref\n    let r = g<T>(t, e)\n" +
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
        var push = $"<D is Sk>(d: {self}/D, x: ref/i32) -> {(result ? "D.(Sk).B" : "()")}\n    D.({parent}).E{{x}} is {clause}\n    ";
        var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n" +
            "contract Mark\ncontract Mz\ncontract Nk\ncontract No\ncontract K8\ncontract K9\nstruct Wz<T, Y>\n    Self is Mark when Y is K\n    Self is Mz when Y is K\n    Self is Nk when T is K8, Y is K\n    Self is K9\n    public let t: Option<T>\n    public let y: Option<Y>\n" +
            $"struct T0\n    public let n: i32\nstruct T8\n    Self is K8\n    public let n: i32\ncontract {parent}\n    associate E{{origin step}}\n{(result ? "    associate B\n" : string.Empty)}    func {member}(self: {self}/Self, x: ref/i32) -> {(result ? "Self.B" : "()")}\n        Self.E{{x}} is {clause}\n" +
            $"{(parent == "Sp" ? "contract Sk: Sp\n" : string.Empty)}struct Cell{(generic ? "<T>" : string.Empty)} {{origin b}}\n    Self is Sk\n    associate {parent}.E{{origin step}} is Wz<{item}, S{{a: step, b: b}}>\n{(result ? "    associate Sk.B is ref{b}/i32\n" : string.Empty)}" +
            $"    public var y: ref{{b}}/i32\n    public init(y: ref{{b}}/i32) => self.y = y\n    public func {member}(self: {self}/Self, x: ref/i32) -> {(result ? "ref{b}/i32" : "()")}\n        x outlives b\n        {body}\n" +
            $"func push{push}{(result ? "return " : string.Empty)}d.{member}(x)\n{(form == "two callers" ? $"func relay{push}push(d, x)\n" : string.Empty)}func use() -> i32\n    let k = 5\n    var m = 7\n    var c = Cell{(generic ? "<T8>" : string.Empty)}.init(k@ref)\n" +
            $"    {(result ? "let r = " : string.Empty)}{(form == "two callers" ? "relay" : "push")}(c@{self}, m@ref)\n";
        var kept = result ? "r@follow" : "c.y@follow";
        Assert.Equal((late, early), (Records($"{source}    m = 99\n    return {kept}\npublic func main() => ()\n"), Records($"{source}    let n = {kept}\n    m = 99\n    return n\npublic func main() => ()\n")));
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3192; `q1570/c5/pr`, 91 for 7 before): what a call hands at a projection of a known Self stands where the associated
    // Type of the conformance that the call proves says, also where the reference that the projection names carries Origins: `F.(Cn<G>).Pl` is Im's G, so
    // what comes at G is in x. Where Pl is H, another slot of the subject, x holds nothing of c.
    [Theory]
    [InlineData("func hop<F is Cn<G>, G>(f: ref/F, p: uniq/(F.(Cn<G>).Pl), g: G)\n    f.push(p, g@move)", "hop(f@ref, x@uniq, c@follow[0]@ref)", true)]
    [InlineData("func hop<F is Cn<G>, G>(f: ref/F, p: uniq/(F.(Cn<G>).Pl), g: G)\n    f.push(p, g@move)", "hop(f@ref, x@uniq, c@follow[0]@ref)", false)]
    [InlineData("func res<F is Cn<G>, G>(f: ref/F, g: G) -> F.(Cn<G>).Pl\n    return f.mk(g@move)", "x = res(f@ref, c@follow[0]@ref)", true)]
    [InlineData("func res<F is Cn<G>, G>(f: ref/F, g: G) -> F.(Cn<G>).Pl\n    return f.mk(g@move)", "x = res(f@ref, c@follow[0]@ref)", false)]
    [InlineData("func res<F is Cn<G>, G>(f: ref/F, g: G) -> (F.(Cn<G>).Pl, i32)\n    return (f.mk(g@move), 1)", "x = res(f@ref, c@follow[0]@ref).0", true)]
    [InlineData("func rel<F is Ho<G, B>, G, B>(f: ref/F, g: G, s: uniq/B)\n    s@follow = F.un(F.mk(g@move))", "rel(f@ref, c@follow[0]@ref, x@uniq)", true)]
    public void AProjectionOfAKnownSelfStandsWhereItsConformanceSays(string callee, string call, bool same)
    {
        var (bound, from, held, header, at) = same ? ("G", "w", "w", " {origin w} ", "{w}") : ("H", "c", "o", string.Empty, string.Empty);
        var source = "contract Cn<G>\n    associate Pl\n    func push(self: ref/Self, p: uniq/(Self.Pl), g: G)\n    func mk(self: ref/Self, g: G) -> Self.Pl\n" +
            "contract Ho<G, B>\n    associate W\n    func mk(g: G) -> Self.W\n    func un(w: Self.W) -> B\n" +
            $"struct Im<G, H>\n    Self is Cn<G>\n    associate Pl is {bound}\n    public init() => ()\n    public func push(self: ref/Self, p: uniq/{bound}, g: G) => {(same ? "p@follow = g@move" : "()")}\n" +
            $"    public func mk(self: ref/Self, g: G) -> {bound} => {(same ? "g@move" : "$abort(\"none\")")}\n" +
            "struct Id<G, H>\n    Self is Ho<G, G>\n    associate Ho<G, G>.W is G\n    public init() => ()\n    public func mk(g: G) -> G => g@move\n    public func un(w: G) -> G => w@move\n" +
            $"{callee}\nfunc k{header}(c: uniq{at}/Array<i32>, o: ref{at}/i32) -> i32\n    var x: ref{{{held}}}/i32 = o\n" +
            $"    let f = {(callee.Contains("Ho<", StringComparison.Ordinal) ? "Id" : "Im")}<ref{{{from}}}/i32, ref{{{held}}}/i32>.init()\n    {call}\n";
        Assert.Equal(same ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return x@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = x@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.2.3, 15.6.4 (Q-1982): such a projection is the Type that the declaration states, no abstract one: what its reference names is none of its names, neither where it is the result nor where
    // an identity of the callee asks for it. What comes at G is in the item where the Type writes A there, and not at l.
    [Theory]
    [InlineData("-> F.(Tagger<G>).Out", "ref{l}/i32", "self.text", "r")]
    [InlineData("-> ref{x}/i32\n    F.(Tagger<G>).Out is ref{x}/i32", "ref{l}/i32", "self.text", "r")]
    [InlineData("-> F.(Tagger<G>).Out", "(A, ref{l}/i32)", "(g, self.text)", "r.1")]
    [InlineData("-> F.(Tagger<G>).Out", "(A, ref{l}/i32)", "(g, self.text)", "r.0", "ComparisonLoanConflict_Kd c@follow = [1, 2]")]
    [InlineData("-> (G, ref{x}/i32)\n    F.(Tagger<G>).Out is (G, ref{x}/i32)", "(A, ref{l}/i32)", "(g, self.text)", "r.0", "ComparisonLoanConflict_Kd c@follow = [1, 2]")]
    public void AProjectionOfAKnownSelfHasNoNameOfItsReference(string result, string item, string value, string kept, string record = "")
        => Assert.Equal(record, Records("contract Tagger<G>\n    associate Out\n    func tag(self: ref/Self, g: G) -> Self.Out\n" +
            $"struct Label<A is Copy> {{origin l}}\n    Self is Tagger<A>\n    associate Tagger<A>.Out is {item}\n    let text: ref{{l}}/i32\n    public init(text: ref{{l}}/i32) => self.text = text\n" +
            $"    public func tag(self: ref/Self, g: A) -> {item} => {value}\n" +
            $"func tagged<F is Tagger<G>, G>{(result.Contains("{x}", StringComparison.Ordinal) ? "{origin x}" : string.Empty)}(f: ref/F, g: G) {result}\n    return f.tag(g@move)\n" +
            $"func k(c: uniq/Array<i32>, o: ref/i32) -> i32\n    let label = Label<ref/i32>.init(o)\n    let r = tagged(label@ref, c@follow[0]@ref)\n    c@follow = [1, 2]\n    return {kept}@follow\npublic func main() => ()\n"));

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3394; `f-repairs/origrel/fam`, 7 for 41 before): so it does where the declaration of the known Self states Origin relations, which
    // no scope of the contract's instance proves: a Loan at b reaches what `T.Out` holds at b, one at a reaches it where a outlives b, and one at b none at a.
    [Theory]
    [InlineData("a outlives b", "b", "P.init(y, z)", "via(t@ref)", true)]
    [InlineData("a outlives b", "b", "P.init(z, y)", "via(t@ref)", true)]
    [InlineData("a outlives b", "a", "P.init(z, y)", "via(t@ref)", false)]
    [InlineData("a outlives (b and c)\n    (b and c) outlives a", "b", "P.init(z, y)", "via(t@ref)", true)]
    [InlineData("a outlives b", "b", "P.init(y, z)", "two(t@ref)", true)]
    [InlineData("a outlives b", "b", "[P.init(y, z)]", "item(t@ref)", true)]
    [InlineData("a outlives b", "b", "W.init(P.init(y, z))", "via(t@ref)", true)]
    public void AProjectionOfAKnownSelfWithOriginRelationsStandsWhereItsConformanceSays(string relation, string named, string value, string call, bool owed)
    {
        var (third, slot) = relation.Contains('c', StringComparison.Ordinal) ? (", origin c", ", v: ref{c}/i32") : (string.Empty, string.Empty);
        value = third.Length == 0 ? value : value.Replace(")", ", z)", StringComparison.Ordinal);
        var source = $"contract Get\n    associate Out\n    func get(self: ref/Self) -> Self.Out\nstruct P {{origin a, origin b{third}}}\n    {relation}\n    Self is Get\n    associate Out is ref{{" + named + "}/i32\n" +
            $"    public let u: ref{{a}}/i32\n    public let w: ref{{b}}/i32\n{(third.Length == 0 ? string.Empty : "    public let v: ref{c}/i32\n")}    public init(u: ref{{a}}/i32, w: ref{{b}}/i32{slot})\n        self.u = u\n        self.w = w\n" +
            (third.Length == 0 ? string.Empty : "        self.v = v\n") + $"    public func get(self: ref/Self) -> ref{{{named}}}/i32 => self.{(named == "a" ? "u" : "w")}\n" +
            "struct W<X is Get>\n    Self is Get\n    associate Out is X.Out\n    public let x: X\n    public init(x: X) => self.x = x@move\n    public func get(self: ref/Self) -> X.Out => self.x.get()\n" +
            "func via<T is Get>(t: ref/T) -> T.Out\n    return t.get()\nfunc two<U is Get>(t: ref/U) -> U.Out\n    return via(t)\nfunc item<T is Get>(t: ref/Array<T>) -> T.Out\n    return t[0].get()\n" +
            $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    var r = z\n    let y = c@follow[0]@ref\n    let t = {value}\n    r = {call}\n";
        Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.2.3, 15.6.1, 15.6.4 (PLAN G3394; `f-repairs/origrel/rv/p`): and where a condition of its path, in the Type's Constraints or behind `when`, names an Origin of the Type in an
    // identity, which the contract's instance does not prove with an Origin of its own for each of the caller's regions: the call has proven it. `mk` gives t's argument such a region.
    [Theory]
    [InlineData("T is Ph{a}", "ref{a}/i32", "y, z, mk(y)", true)]
    [InlineData("T is Ph{a}", "ref{a}/i32", "z, y, mk(z)", false)] // The Loan is at b, which the result does not name.
    [InlineData("T is Tag, T.(Tag).K is ref{a}/i32", "T.(Tag).K", "y, z, mk(y)", true)]
    [InlineData("T is (ref{a}/i32) -> ()", "ref{a}/i32", "y, z, fn(y)", true)]
    public void AProjectionOfAKnownSelfStandsWhereAnIdentityOfItsPathSays(string conditions, string named, string value, bool owed)
    {
        foreach (var when in new[] { false, true })
        {
            var indent = when ? "        " : "    ";
            var clauses = conditions.Split(", "); // The first one is T's own.
            var path = (when ? $"    Self is Get when {conditions}\n" : string.Concat(clauses[1..].Select(static x => $"    {x}\n")) + "    Self is Get\n") +
                $"{indent}associate Out is {named}\n{indent}public func get(self: ref/Self) -> {named} => self.u\n";
            var source = "contract Get\n    associate Out\n    func get(self: ref/Self) -> Self.Out\ncontract Tag\n    associate K\nstruct Ph {origin o}\n    Self is Tag\n    associate K is ref{o}/i32\n    public init() => ()\n" +
                "func mk(x: ref/i32) -> Ph{x} => Ph.init()\nfunc nop(x: ref/i32) => ()\nfunc fn(x: ref/i32) -> ((ref{x}/i32) -> ()) => nop\n" +
                (when ? TwoOrigins : TwoOrigins.Replace("struct P<T>", $"struct P<{clauses[0]}>", StringComparison.Ordinal)) + path + "func via<T is Get>(t: ref/T) -> T.Out\n    return t.get()\n" +
                $"func k(c: uniq/Array<i32>, z: ref/i32) -> i32\n    var r = z\n    let y = c@follow[0]@ref\n    let t = P.init({value})\n    r = via(t@ref)\n";
            Assert.Equal(owed ? "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]" : string.Empty, Records(source + "    c@follow = [1, 2, 3, 4]\n    return r@follow\npublic func main() => ()\n"));
            Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\npublic func main() => ()\n"));
        }
    }

    // SPEC 8.9.2 (PLAN G3394): of two paths, the ones that the scope of the use does not refute say what `T.Out` holds, in either order: here the first one, by the argument's Type or by the
    // caller's own premise, or both with one Function Type, which each path writes with its own Origins.
    [Theory]
    [InlineData("T is Ph{a}", "ref{a}/i32", "T is (Ph{b}, i32)", "ref{b}/i32", "mk(y)")]
    [InlineData("T is Tag, T.(Tag).K is i32", "ref{a}/i32", "T is Tag, T.(Tag).K is string", "ref{b}/i32", "x@move")]
    [InlineData("T is Copy", "(ref{a}/i32, (ref/i32) -> bool)", "T is i32", "(ref{a}/i32, (ref/i32) -> bool)", "1")]
    public void AProjectionOfAKnownSelfIsWhatThePathsOfTheUseGive(string first, string one, string second, string other, string argument)
    {
        foreach (var swapped in new[] { false, true })
        {
            var (a, b) = ($"    Self is C1 when {first}\n        associate Get.Out is {one}\n", $"    Self is C2 when {second}\n        associate Get.Out is {other}\n");
            var source = "contract Get\n    associate Out\ncontract C1: Get\ncontract C2: Get\ncontract Tag\n    associate K\nstruct Ph {origin o}\n    public init() => ()\nfunc mk(x: ref/i32) -> Ph{x} => Ph.init()\n" +
                TwoOrigins.Replace("{origin a, origin b}\n", "{origin a, origin b}\n    a outlives b\n", StringComparison.Ordinal) + (swapped ? b + a : a + b) + "func give<T is C1>(t: ref/T) -> Option<T.(Get).Out>\n    return .None\nfunc use<V>(v: V) -> i32 => 1\n" +
                $"func k<X is Copy and Tag>(c: uniq/Array<i32>, z: ref/i32, x: X) -> i32\n    X.(Tag).K is i32\n    let y = c@follow[0]@ref\n    let t = P.init(y, z, {argument})\n    let r = give(t@ref)\n";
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

    // The same (SPEC 8.6.1, 8.8.2, 8.8.3, 8.9.2) where the S{a: .., b: ..} are Mix<.., ..> at `ends`, X, Y and what D holds, and g states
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
    [InlineData("Tg", "D is Ng<A>", "In8<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, ref{q}/i32>", "p r p q", "p q", false)] // q as In8's H, not as B
    [InlineData("Tg", "D is Ng<A>", "In8<S{a: p, b: r}, ref{p}/i32, ref{q}/i32, ref{r}/i32>", "p r p q", "p r", false)] // refused before
    [InlineData("Tg", "D is Ng<A>", "In9<S{a: p, b: r}, ref{p}/i32, ref{q}/i32, ref{r}/i32>", "p r p q", "p r", false)] // refused before
    [InlineData("Tg", "D is Np, D is Sealed, Y is Mix<A, B>", "In7<i32>", "p r p q", "p q", true)]
    [InlineData("Tg", "D is Np, D is Sealed, Y is Mix<A, B>|X is Mix<A, C>", "In7<ref/i32>", "p r p q", "p r", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, D is Copy|Y is Mix<C, B>, D is Copy", "i32", "p r r q", "p r r q", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, D is Copy|Y is Mix<C, B>, D is Copy", "i32", "p r r q", "p r", false)] // refused before
    [InlineData("Tg", "X is Mix<A, C>, Y is Mix<C, B>, D is Sealed|D is Mix<A, B>, D is Sealed", "S{a: p, b: q}", "p r r q", "p r r q", true)]
    [InlineData("Tg", " is Mix<A, B>;X is Mix<A, C>, D is Copy", "i32", "p r p q", "p r p q", true)] // accepted before
    [InlineData("Tg", " is Mix<A, B>;X is Mix<A, C>, D is Copy|D is Copy, D is Owned", "i32", "p r p q", "p r p q", true)] // accepted before
    public void AHandedRequirementOwesWhatThePathsOfItsConformanceGive(string callee, string paths, string d, string ends, string stated, bool owed)
    {
        var (header, third) = ends.Contains('r', StringComparison.Ordinal) ? (", origin r", "{r}") : (string.Empty, string.Empty);
        var own = paths.IndexOf(';') + 1;
        string[] whens = paths[own..].Split('|');
        foreach (var order in whens.Length == 1 ? new[] { new[] { 0 } } : [[0, 1], [1, 0]])
        {
            static string Origins(string pairs, Func<string, string, string> clause) => string.Concat(pairs.Split(' ').Chunk(2).Select(x => clause(x[0], x[1])));
            var source = "contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract C0<A, B>: Tg<A, B>\ncontract C1<A, B>: Tg<A, B>\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n" +
                "contract Np\ncontract N1: Np\ncontract Ng<A>\ncontract G1<A>: Ng<A>\ncontract G2<A>: Ng<A>\nstruct In7<T>\n    Self is N1 when T is Owned\n    public let n: i32\n" +
                "struct In8<T, E, F, H>\n    Self is G1<E> when T is Mix<E, H>\n    Self is G2<F>\n    public let n: i32\nstruct In9<T, E, F, H>\n    Self is G2<F>\n    Self is G1<E> when T is Mix<E, H>\n    public let n: i32\n" +
                "struct S {origin a, origin b}\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
                $"struct Wr<X, Y{(own == 0 ? string.Empty : paths[..(own - 1)])}, A, B, C, D>\n" + string.Concat(order.Select(i => $"    Self is C{i}<A, B> when {whens[i]}\n")) + "    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                $"func give<V is {callee}<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
                $"func g {{origin p, origin q{header}}} (s: ref/Wr<{Origins(ends, static (a, b) => $"S{{a: {a}, b: {b}}}, ")}ref{{p}}/i32, ref{{q}}/i32, ref{third}/i32, {d}>, m: ref{{q}}/i32, c: uniq{{p}}/i32) -> i32\n" +
                Origins(stated, static (a, b) => $"    {a} outlives {b}\n") +
                "    var r0: ref{q}/i32 = m\n    give(s, r0@uniq, c@follow@ref)\n";
            Assert.Equal((order[0], owed ? "ComparisonLoanConflict_Kd c@follow = 5" : string.Empty), (order[0], Records(source + "    c@follow = 5\n    return r0@follow\npublic func main() => ()\n")));
            Assert.Equal((order[0], string.Empty), (order[0], Records(source + "    let n = r0@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n")));
        }
    }

    // SPEC 8.3.3, 8.9.2 (PLAN G2677): the supply of Bo's Dq grows at each level behind K1, `X is Sealed`, whose path ends by no reading; met
    // again within itself at a larger Type it rests, as in a use. K2, which owes what S{a: p, b: r} does, `a outlives` C, is the evidence. It relates A with C; with B, which
    // only the call makes C's Type, a clause that writes both does (SPEC 15.6.4; PLAN G3471).
    [Theory]
    [InlineData("r", "", "")] // the memory limit before
    [InlineData("q", "", "")]
    [InlineData("q", ", Y is Mix<A, B>", "ComparisonLoanConflict_Kd c@follow = 5")]
    public void ASupplyThatGrowsBesideAPathThatOwesRests(string r, string named, string expected)
        => Assert.Equal(expected, Records("contract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract K\ncontract K1: K\ncontract K2: K\ncontract Dq<E is K>\n" +
            "struct S {origin a, origin b}\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "struct G<X, Y is Mix<A, C>, A, C>\n    Self is K2 when Y is Mix<A, C>\n    Self is K1 when X is Dq<G<Bo<X, Y, A, C>, Y, A, C>>, X is Sealed\n    public let n: i32\n" +
            "struct Bo<T, Y is Mix<A, C>, A, C>\n    Self is Dq<G<Bo<Bo<T, Y, A, C>, Y, A, C>, Y, A, C>>\n    public let n: i32\n" +
            $"struct Wr<X, Y is Mix<A, C>, A, B, C, D>\n    Self is Tg<A, B> when D is Copy, X is Dq<G<Bo<X, Y, A, C>, Y, A, C>>{named}\n    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
            "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
            $"func g {{origin p, origin q{(r == "q" ? string.Empty : ", origin r")}}} (s: ref/Wr<Bo<i32, S{{a: p, b: {r}}}, ref{{p}}/i32, ref{{{r}}}/i32>, S{{a: p, b: {r}}}, ref{{p}}/i32, ref{{q}}/i32, ref{{{r}}}/i32, i32>, m: ref{{q}}/i32, c: uniq{{p}}/i32) -> i32\n" +
            $"    p outlives {r}\n    var r0: ref{{q}}/i32 = m\n    give(s, r0@uniq, c@follow@ref)\n    c@follow = 5\n    return r0@follow\npublic func main() => ()\n"));

    // The same (SPEC 8.6.1, 8.6.2) at the handed requirement's own Self: a conformance inherited from a generic base owes what the base's
    // does, and of two that differ by Origins alone (Z) give reads the one its reference names, whichever clause it is, by which put may
    // store x: by X is Mix of either clause, or of the Type itself.
    [Theory]
    [InlineData("open struct Bs<X, A, B, Y, Z>\n    Self is Tz<A, B, Y> when X is Mix<A, B>\n        public func put(self: ref/Self, o: uniq/B, x: A) => ()\n    public let v: X\nstruct Wr<X, A, B, Y, Z>: Bs<X, A, B, Y, Z>\n    public let n: i32\n", "ref{p}/i32")]
    [InlineData("struct Wr<X, A, B, Y, Z>\n    Self is Ca<A, B, Y> when X is Mix<A, B>\n    Self is Cb<A, B, Z> when X is Mx3<A, B>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A)\n        X is Mix<A, B>\n        ()\n", "ref{p}/i32")]
    [InlineData("struct Wr<X, A, B, Y, Z>\n    Self is Ca<A, B, Y> when X is Mix<A, B>\n    Self is Cb<A, B, Z> when X is Mx3<A, B>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A)\n        X is Mix<A, B>\n        ()\n", "ref{q}/i32")]
    [InlineData("struct Wr<X is Mix<A, B>, A, B, Y, Z>\n    Self is Ca<A, B, Y>\n    Self is Cb<A, B, Z>\n    public let v: X\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n", "ref{p}/i32")]
    public void AHandedRequirementReadsEachConformanceOfItsSelf(string wr, string z)
    {
        var source = "contract Tz<A, B, Z>\n    func put(self: ref/Self, o: uniq/B, x: A)\ncontract Ca<A, B, Z>: Tz<A, B, Z>\ncontract Cb<A, B, Z>: Tz<A, B, Z>\ncontract Mark\ncontract Mk<A>\n" +
            "contract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Mx3<A, B>: Mix<A, B>\n" + wr +
            "struct S {origin a, origin b}\n    Self is Mark\n    Self is Mk<ref{a}/i32>\n    Self is Mx3<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "func give<V is Tz<P, Q, Z>, P, Q, Z>(h: ref/V, o: uniq/Q, x: P, z: ref/Z)\n    h.put(o@move, x@move)\n" +
            $"func g {{origin p, origin q}} (s: ref/Wr<S{{a: p, b: q}}, ref{{p}}/i32, ref{{q}}/i32, ref{{p}}/i32, ref{{q}}/i32>, m: ref{{q}}/i32, z: ref/{z}, c: uniq{{p}}/i32) -> i32\n    p outlives q\n" +
            "    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow@ref, z)\n";
        Assert.Equal("ComparisonLoanConflict_Kd c@follow = 5", Records(source + "    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records(source + "    let n = r@follow\n    c@follow = 5\n    return n\npublic func main() => ()\n"));
    }

    // SPEC 8.4.3, 8.6.1, 15.6.4 (PLAN G2677): Kn<Z> entails Mark<ref{static}/Self, Z>, whose reference needs `a outlives static`. Where via
    // states that (N is Mark, N is Owned), what it gives may keep b's Loan, also where Kz entails Mark with a reference that is another Type, or
    // the same but for its Origins; where it states N is Kn alone, a read before the write is accepted.
    [Theory]
    [InlineData("", "i32")]
    [InlineData("    Self is Kz<Z>\n", "i32")]
    [InlineData("    Self is Kz<Z>\n", "ref{w}/i32")]
    public void AnAncestorIsReadAtEachReferenceThatEntailsIt(string clause, string z)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records(Via(" and Mark<ref{static}/N, Z>", "n.get(.None)") + "    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records(Via(" and Owned", "n.get(.None)") + "    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));
        // These three owe the conflict too: a Loan in `static` is live to the end of the body (SPEC 15.6). Kept as the build has it, PLAN G3202; no
        // caller in safe code (SPEC 15.2.3).
        foreach (var source in new[] { Via(" and Mark<ref{static}/N, Z>", "n.get(.None)"), Via(" and Owned", "n.get(.None)"), Via(string.Empty, "n.tag(k)") })
        {
            Assert.Equal(string.Empty, Records(source + "    let l = r@follow\n    y@follow = 91\n    return l\npublic func main() => ()\n"));
        }

        string Via(string stated, string gives)
            => "contract Mark<E, Z>\n    func get(self: ref/Self, e: Option<E>) -> ref{static}/i32\ncontract Kn<Z>: Mark<ref{static}/Self, Z>\n    func tag(self: ref/Self, k: ref{static}/i32) -> ref{static}/i32\ncontract Kz<Z>: Mark<ref{static}/Self, Z>\n" +
                "struct KK<Y, Z> {origin a}\n    Self is Kn<Y>\n" + clause + "    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func tag(self: ref/Self, k: ref{static}/i32) -> ref{static}/i32 => k\n" +
                "    public func get(self: ref/Self, e: Option<ref{static}/Self>) -> ref{a}/i32 => self.v\n" +
                $"func via<N is Kn<Z>{stated}, Z>(n: ref/N, z: Option<Z>, k: ref{{static}}/i32) -> ref{{static}}/i32\n    return {gives}\n" +
                $"func g {{origin v{(z.Contains('w', StringComparison.Ordinal) ? ", origin w" : string.Empty)}}} (n: ref{{v}}/i32, m: ref/({z}), k: ref{{static}}/i32, y: uniq{{v}}/i32) -> i32\n    v outlives static\n" + (z.Contains('w', StringComparison.Ordinal) ? "    w outlives static\n" : string.Empty) +
                $"    let b = KK<ref{{v}}/i32, {z}>.init(y@follow@ref)\n    let r = via(b@ref, Option<ref{{v}}/i32>.None, k)\n";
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
            "    public let e3: D3\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\nstruct S {origin a, origin b}\n    Self is Mark\n    Self is Mk<ref{a}/i32>\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    Self is Mx2<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n" +
            "    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func mk2(self: ref/Self) -> Option<ref{a}/ref{b}/i32> => .None\nfunc give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\nfunc g {origin p, origin q} (s: ref/Wr<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, E<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, i32>, G<Array<i32>>, E2<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, i32>, F2<F<E<S{a: p, b: q}, ref{p}/i32, ref{q}/i32, i32>>>>, m: ref{q}/i32, c: uniq{p}/i32) -> i32\n" +
            "    p outlives q\n" +
            "    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow@ref)\n    c@follow = 5\n    return r@follow\npublic func main() => ()\n"));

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
            var source = "contract Mark\ncontract Mw\n    associate W\n    func mw(self: ref/Self) -> Self.W\ncontract K\ncontract K1: K\ncontract K2: K\ncontract D1<E is K>\ncontract D2<E is K>\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\n" +
                Each(i => $"struct V{i}<X>\n    Self is K1 when X is D1<V{(i + 1) % (n + 1)}<X>>, X is D2<V{(i + 1) % (n + 1)}<X>>\n    Self is K2 when X is {by}\n    public let x: X\n") +
                "struct S {origin a, origin b}\n    Self is Mark\n    Self is Mw\n" + Each(i => $"    Self is D1<V{i}<S{{a: a, b: b}}>>\n    Self is D2<V{i}<S{{a: a, b: b}}>>\n") +
                "    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mw(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
                "struct Wr<X, A, B>\n    Self is Tg<A, B> when X is D1<V0<X>>\n        public func put(self: ref/Self, o: uniq/B, x: A) => ()\n    public let x: X\n" +
                "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
                "func g {origin p, origin q} (s: ref/Wr<S{a: p, b: q}, ref{p}/i32, ref{q}/i32>, m: ref{q}/i32, c: uniq{p}/i32) -> i32\n    p outlives q\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, c@follow@ref)\n" +
                "    c@follow = 5\n    return r@follow\npublic func main() => ()\n";
            var c = MirBuildTest.Compile(source);
            var (use, compared) = (c.Binding.EvidencePathWork, c.Binding.EvidenceCloseWork);
            new Stratum(c.Types).Run(c.BuildMir());
            var (work, closes) = (c.Binding.EvidencePathWork - use, c.Binding.EvidenceCloseWork - compared);
            output.WriteLine($"{by}, n {n}: {use} paths read by the uses, {work} by the keys, {closes} closures");
            Assert.InRange(work, 1, 24 * n);
            if (by == "Mw")
            {
                // Each of the 2 (n + 1) columns, five paths a reading, is read five times (SPEC 8.3.3; DECISIONS Q89): to find the circle, for what it owes whichever ways hold, for all that it owes,
                // again as each has grown, and for what implementations take; two more are read outside it. The one use in a body reads once more each path that the evidence rests on, for what
                // it supplies (SPEC 15.8.2; PLAN G3151): two of each Vi, the 2n + 1 of S beside the use's own, and that to Mw.
                Assert.Equal((54 * (n + 1)) + 2, use);
            }
            else
            {
                Assert.InRange(use, 1, 54 * (n + 1));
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
                "struct S {origin a, origin b}\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
                "struct Wr<X, Y, A, B, C, D>\n" + Each(static i => $"    Self is C{i}<A, B> when {(i % 2 == 0 ? "X is Mix<A, C>" : "Y is Mix<C, B>")}, D is Copy\n") + "    public let n: i32\n    public func put(self: ref/Self, o: uniq/B, x: A) => ()\n" +
                "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
                "func g {origin p, origin q, origin r} (s: ref/Wr<S{a: p, b: r}, S{a: r, b: q}, ref{p}/i32, ref{q}/i32, ref{r}/i32, i32>, m: ref{q}/i32, c: uniq{p}/i32) -> i32\n    p outlives r\n    r outlives q\n" +
                "    var o: ref{q}/i32 = m\n    give(s, o@uniq, c@follow@ref)\n    c@follow = 5\n    return o@follow\npublic func main() => ()\n";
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
    // entails, so what another clause on PB needs (`W is K` at S{a: v, b: w}, whose conformance has v outlive w) is no premise of the record, and r
    // keeps nothing of y; needed by the clause on Tg itself, the call owes it, unproven here. r may hold y's where that clause relates W with both (`W is KM<.., ..>`; PLAN G3471).
    [Theory]
    [InlineData("E is K2", "    Self is Tg<E.(K2).A, E.(K2).B>\n    public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n    Self is PB when W is K\n", "")] // ret-uncond-v
    [InlineData("E", "    Self is Tg<E.(K2).A, E.(K2).B> when E is K2\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n    Self is PB when W is K\n", "")] // ret-pardirect-v
    [InlineData("E", "    Self is Tg<E.(K2).A, E.(K2).B> when W is K, E is K2\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n", "UnprovenOriginRelation_Kd give(s, r@uniq, y@follow@ref)")] // ret-when-i
    [InlineData("E", "    Self is Tg<E.(K2).A, E.(K2).B> when E is K2, W is KM<E.(K2).A, E.(K2).B>\n        public func put(self: ref/Self, o: uniq/(E.(K2).B), x: E.(K2).A) => ()\n", "UnprovenOriginRelation_Kd give(s, r@uniq, y@follow@ref); ComparisonLoanConflict_Kd y@follow = 5")]
    public void AnAncestorIsProvenByTheChildsOwnPath(string slot, string conformance, string expected)
        => Assert.Equal(expected, Records("contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\ncontract KM<A, B>\n    associate M\n    func mm(self: ref/Self) -> Self.M\n" +
            "contract K2\n    associate A\n    associate B\n    func ka(self: ref/Self) -> Self.A\n    func kb(self: ref/Self) -> Self.B\n" +
            "contract PB\ncontract Tg<A, B> : PB\n    func put(self: ref/Self, o: uniq/B, x: A)\n" +
            "struct S {origin a, origin b}\n    Self is K\n    Self is K2\n    Self is KM<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n" +
            "    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n" +
            "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func mm(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "    public func ka(self: ref/Self) -> ref{a}/i32 => self.v\n    public func kb(self: ref/Self) -> ref{b}/i32 => self.w\n" +
            $"struct Wr<W, {slot}> {{origin w}}\n    public let v: ref{{w}}/(Option<W>, Option<E>)\n    public init(v: ref{{w}}/(Option<W>, Option<E>)) => self.v = v\n" + conformance +
            "func give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\n" +
            "func g {origin w, origin v} (s: ref/Wr<S{a: v, b: w}, S{a: v, b: w}>, m: ref{w}/i32, y: uniq{v}/i32) -> i32\n" +
            "    var r: ref{w}/i32 = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return r@follow\npublic func main() => ()\n"));

    // The same where another clause of the Type spells the ancestor's reference first (each spelling with a projection is an identity of its
    // own): Kn's own clause still needs `a outlives static`, so r holds y's Loan. cv's body uses Mark by the premise `N is Kn` and owes the
    // same condition there (SPEC 8.8.3, the owner's O-1090 (A)): PLAN G2242, no record yet, so none of these programs is valid.
    [Theory]
    [InlineData("")] // fx-ctl-i
    [InlineData("    Self is Kz\n")] // fx-sib-i
    [InlineData("    Self is Mark<ref{static}/Self.(K2).A0, Self.(K2).A0>\n")] // fx-before-i
    public void AnAncestorIsFoundWhicheverClauseSpellsItFirst(string before)
        => Assert.Equal("ComparisonLoanConflict_Kd y@follow = 91", Records("contract Mark<E, X>\n    func get(self: ref/Self, x: X, e: Option<E>) -> ref{static}/i32\ncontract K2\n    associate A0\n" +
            "contract Kn : K2, Mark<ref{static}/Self.(K2).A0, Self.(K2).A0>\ncontract Kz : K2, Mark<ref{static}/Self.(K2).A0, Self.(K2).A0>\n" +
            "struct KK {origin a}\n" + before + "    Self is Kn\n    associate A0 is ref{a}/i32\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n" +
            "    public func get(self: ref/Self, x: ref{a}/i32, e: Option<ref{static}/ref{a}/i32>) -> ref{a}/i32 => x\n" +
            "contract Cv<A, B>\n    func cv(self: ref/Self, o: uniq/B, x: A) -> ()\n" +
            "struct W<N> {origin w, origin b}\n    public let z: ref{b}/i32\n    public let n: ref{w}/N\n    public init(n: ref{w}/N, z: ref{b}/i32)\n        self.n = n\n        self.z = z\n" +
            "    Self is Cv<N.(K2).A0, ref{b}/i32> when N is Kn\n        public func cv(self: ref/Self, o: uniq/ref{b}/i32, x: N.(K2).A0) -> () => o@follow = self.n.get(x@move, .None)\n" +
            "func via<V is Cv<A, B>, A, B>(h: ref/V, o: uniq/B, x: A) -> ()\n    h.cv(o@move, x@move)\n" +
            "func g {origin w, origin v} (s: ref/W<KK{v}>{b: w}, m: ref{w}/i32, y: uniq{v}/i32) -> i32\n    v outlives static\n" +
            "    var r: ref{w}/i32 = m\n    via(s, r@uniq, y@follow@ref)\n    y@follow = 91\n    return r@follow\npublic func main() => ()\n"));

    // Rule R (SPEC 15.6, 15.6.4; DECISIONS Q34): the Origins of set's signature reach one another, and `a`, which f's `ka` has too, and T
    // stand behind `uniq/` first, so the child's Loan stays, also where E stands behind `ref/` (refE-v). That set could write only its rc
    // handle and the payload by value (design-t 14.3) is not asked; a fresh `rc/T` that set may store would hold child (rcT-i, G993). A
    // callable that takes `uniq/i32` at an Origin of each call takes nothing (refE-call-v).
    [Theory]
    [InlineData("struct Bx<U>\n    public var item: U\nfunc f<T is ObjectPayload, E> {origin a, origin u} (x: uniq/T, y: E, ka: ref{a}/i32, ku: ref{u}/i32, set: (uniq{u}/(rc/Bx<uniq{a}/T>), ref{u}/E) -> ()) -> ()\n    return\nfunc g<T is ObjectPayload> {origin o, origin a, origin u} (value: uniq{o}/i32, other: T, ka: ref{a}/i32, ku: ref{u}/i32, set: (uniq{u}/(rc/Bx<uniq{a}/T>), ref{u}/uniq{o}/i32) -> ()) -> ()\n    var v = value@move\n    var s = other@move\n    let child: uniq{o}/i32 = v\n    f<T, uniq{o}/i32>(s@uniq, child@move, ka, ku, set@move)\n", "ComparisonLoanConflict_Kd v@follow = 5")] // refE-v
    [InlineData("struct Bx<U>\n    public var item: U\nfunc f<T is ObjectPayload> {origin a, origin u} (x: uniq/T, y: uniq/i32, ka: ref{a}/i32, ku: ref{u}/i32, set: (uniq{u}/(rc/Bx<uniq{a}/T>), uniq/i32) -> ()) -> ()\n    return\nfunc g<T is ObjectPayload> {origin a, origin u} (value: uniq/i32, other: T, ka: ref{a}/i32, ku: ref{u}/i32, set: (uniq{u}/(rc/Bx<uniq{a}/T>), uniq/i32) -> ()) -> ()\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 = v\n    f<T>(s@uniq, child@move, ka, ku, set@move)\n", "")] // refE-call-v
    [InlineData("func f<T is ObjectPayload, E> {origin u} (x: uniq/T, y: E, ku: ref{u}/i32, set: (uniq{u}/(rc/T), E) -> ()) -> ()\n    return\nfunc g<T is ObjectPayload> {origin o, origin u} (value: uniq{o}/i32, other: T, ku: ref{u}/i32, set: (uniq{u}/(rc/T), uniq{o}/i32) -> ()) -> ()\n    var v = value@move\n    var s = other@move\n    let child: uniq{o}/i32 = v\n    f<T, uniq{o}/i32>(s@uniq, child@move, ku, set@move)\n", "ComparisonLoanConflict_Kd v@follow = 5")] // rcT-i
    public void AWrittenStorageKeepsItsArgumentAtOneLevel(string head, string expected)
        => Assert.Equal(expected, Records($"{head}    v@follow = 5\npublic func main() => ()\n"));

    // SPEC 15.6 ("A part of a value carries by the part's own Type, and an argument by its own, not its parameter's"), rule R (O-1120):
    // `h.n`, a `u64` read from h, carries nothing of z, so a handed callable keeps no Loan of it in `*slot` (n), with the callee's premises
    // that make the Types one (`T is U`, `E is D`, inside `B<E>`: the -i names, `z = 2` by O-364 (a) until rule R) as without them, and as
    // for a direct `put`. deep34-v holds no Loan anywhere and is valid (M's C1; fail-before on a8e9a16e5: OwnershipDepthLimit_Kd at f's call).
    [Theory]
    [InlineData(OriginFreeHolder + "func f<T is U, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "")] // h-u64rb-i
    [InlineData(OriginFreeHolder + "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "")] // h-u64rb-v
    [InlineData(OriginFreeHolder + "func f<T, E is D, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "")] // h-u64tb-i
    [InlineData(OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "")] // h-u64tb-v
    [InlineData("struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" + OriginFreeHolder + "func f<T, E is D, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => s@follow = b.item\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, B.init(h.n), wrb)\n    z = 2\n    let k = n\n", "")] // h-u64s1-i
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
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {origin a, origin b}\n    Self is Tg<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32) => ()\nfunc give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\nfunc g {origin q, origin p} (s: ref/S{a: p, b: q}, m: ref{q}/i32, y: uniq{p}/i32) -> i32\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-gen-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract K\n    associate A0\n    func ka(self: ref/Self) -> Self.A0\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {origin a, origin b}\n    Self is K\n    Self is Tg<ref{a}/i32, ref{b}/i32>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func ka(self: ref/Self) -> ref{a}/i32 => self.v\n    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32) => ()\nfunc give<V is K and Tg<V.(K).A0, Q>, Q>(h: ref/V, o: uniq/Q, x: V.(K).A0)\n    h.put(o@move, x@move)\nfunc g {origin q, origin p} (s: ref/S{a: p, b: q}, m: ref{q}/i32, y: uniq{p}/i32) -> i32\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-proj-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Tg<A, B>\n    func put(self: ref/Self, o: uniq/B, x: A)\n    func keep(self: uniq/Self, x: A)\nstruct S {origin a, origin b}\n    Self is Tg<ref{a}/i32, ref{b}/i32>\n    public var v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n    public func put(self: ref/Self, o: uniq/ref{b}/i32, x: ref{a}/i32) => ()\n    public func keep(self: uniq/Self, x: ref{a}/i32) => self.v = x\nfunc give<V is Tg<P, Q>, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    h.put(o@move, x@move)\nfunc g {origin q, origin p} (s: ref/S{a: p, b: q}, m: ref{q}/i32, y: uniq{p}/i32) -> i32\n    var r: ref{q}/i32 = m\n    give(s, r@uniq, y@follow@ref)\n    y@follow = 5\n    return see(r)\n")] // mr-gen2-v
    public void APremisesRequirementIsReadAtItsContractsOwnReference(string source)
        => Assert.Equal(string.Empty, Records(source + "public func main() => ()\n"));

    // SPEC 15.6.4 ("a borrow formed through it"), 15.6.3 (PLAN G2620): a borrow of an opaque T lends f a `ref/T`, so r, f's result, keeps y's
    // Loan: y's write while r is read after is invalid (each a native read of freed storage, 91 for 7); after r's last read it is valid.
    // The layer is an input (`e-u`), a Field (`e-ucl`), a Slice's elements, another callable's result, a borrow of an associated Type and a
    // pair layer (`e-p1a`), the place a whole argument, a part of one, a second generic callee's and a pair beside `owner` (`m-pp-owb`,
    // `c1-cu-ou`). Fail-before on f7ab6699e: every invalid program accepted.
    [Theory]
    [InlineData("func g<T, C> {origin q} (c: uniq{q}/T, f: (ref{q}/T) -> C) -> C => f(c@follow@ref)\n", "y[0]@uniq, idt<i32>")] // e-u
    [InlineData("struct Cl<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc g<T, C> {origin q} (c: Cl<uniq{q}/T>, f: (ref{q}/T) -> C) -> C => f(c.v@follow@ref)\n", "Cl.init(y[0]@uniq), idt<i32>")] // e-ucl
    [InlineData("func g<T, C> {origin q} (c: Slice<T>{q}, f: (ref{q}/T) -> C) -> C => f(c[0]@ref)\n", "y.slice(), idt<i32>")] // l-ss
    [InlineData("func idu<T>(x: uniq/T) -> uniq{x}/T => x@move\nfunc g<T, C> {origin q} (c: uniq{q}/T, mk: (uniq{q}/T) -> uniq{q}/T, f: (ref{q}/T) -> C) -> C\n    let m = mk(c)\n    return f(m@follow@ref)\n", "y[0]@uniq, idu<i32>, idt<i32>")] // l-mk
    [InlineData("contract Has\n    associate E\nstruct Cell\n    Self is Has\n    associate Has.E is i32\n    public init() => ()\nfunc g<H is Has, C> {origin q} (h: H, c: uniq{q}/H.E, f: (ref{q}/H.E) -> C) -> C\n    return f(c@follow@ref)\n", "Cell.init(), y[0]@uniq, idt<i32>")] // l-ass2
    [InlineData("func g<s/T, C> {origin q} (c: s{q}/Array<i32>, m: s/T, f: (ref{q}/i32) -> C) -> C\n    s is ref or uniq\n    return f(c@follow[0]@ref)\n", "y@ref, m@ref, idt<i32>")] // e-p1a-ref
    [InlineData("func g<s/T, C> {origin q} (c: s{q}/Array<i32>, m: s/T, f: (ref{q}/i32) -> C) -> C\n    s is ref or uniq\n    return f(c@follow[0]@ref)\n", "y@uniq, m@uniq, idt<i32>")] // e-p1a-uniq
    [InlineData("func g<s/T, C> {origin q} (c: uniq{q}/Array<i32>, m: s/T, f: (s{q}/i32) -> C) -> C\n    s is owner or ref\n    return f(c@follow[0]@s)\n", "y@uniq, m@ref, idt<i32>")] // m-pp-owb: one borrow case of the place is enough
    [InlineData("func idu<T>(x: uniq/T) -> uniq{x}/T => x@move\nfunc g<s/T, C> {origin q} (c: uniq{q}/Array<i32>, m: s/T, f: (s{q}/i32) -> C) -> C\n    s is owner or uniq\n    return f(c@follow[0]@s)\n", "y@uniq, m@uniq, idu<i32>")] // c1-cu-ou
    [InlineData("func some<T>(x: ref/T) -> Option<ref{x}/T> => .Some(x)\nfunc g<T, C> {origin q} (c: uniq{q}/T, f: (ref{q}/T) -> C) -> C => f(c@follow@ref)\n", "y[0]@uniq, some<i32>")] // e-cmp
    [InlineData("func tup<T> {origin p} (x: (ref{p}/T, i32)) -> ref{p}/T => x.0\nfunc g<T, C> {origin q} (c: uniq{q}/T, f: ((ref{q}/T, i32)) -> C) -> C => f((c@follow@ref, 1))\n", "y[0]@uniq, tup<i32>")] // l-ut
    [InlineData("func h<T, C> {origin q} (c: ref{q}/T, f: (ref{q}/T) -> C) -> C => f(c)\nfunc g<T, C> {origin q} (c: uniq{q}/T, f: (ref{q}/T) -> C) -> C => h(c@follow@ref, f@move)\n", "y[0]@uniq, idt<i32>")] // l-two
    public void ABorrowOfAnOpaqueReferentLendsABorrowOfThatType(string declarations, string arguments)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = [1]", Records(OpaqueLender(declarations, arguments, "y = [1]\n    return see(r@ref)")));
        Assert.Equal(string.Empty, Records(OpaqueLender(declarations, arguments, "let v = see(r@ref)\n    y = [1]\n    return v")));
    }

    // Rule R (SPEC 15.6.4; DECISIONS Q34): y's borrow and z's enter the call at one Origin, q, which f's result has, so r carries both
    // Loans; that a shared layer lends no `uniq/T` (`k-ru`), also to a pair place whose one borrow case is exclusive (`c6-arr`; PLAN G2620),
    // is not asked. In `k-org`, the way out, y's borrow has an Origin of its own, unrelated to the result's: r borrows z alone.
    [Theory]
    [InlineData("func idu<T>(x: uniq/T) -> uniq{x}/T => x@move\nfunc g<T, C> {origin q} (c: ref{q}/T, o: uniq{q}/T, f: (uniq{q}/T) -> C) -> C => f(o)\n", "y[0]@ref, z[0]@uniq, idu<i32>", "ComparisonLoanConflict_Kd y = [1]")] // k-ru
    [InlineData("func idu<T>(x: uniq/T) -> uniq{x}/T => x@move\nfunc g<s/T, C> {origin q} (c: ref{q}/Array<i32>, m: s/T, b: s{q}/i32, f: (s{q}/i32) -> C) -> C\n    s is owner or uniq\n    return f(b@move)\n", "y@ref, m@uniq, z[0]@uniq, idu<i32>", "ComparisonLoanConflict_Kd y = [1]")] // c6-arr
    [InlineData("func g<T, C> {origin q} (c: uniq/T, o: ref{q}/T, f: (ref{q}/T) -> C) -> C => f(o)\n", "y[0]@uniq, z[0]@ref, idt<i32>", "")] // k-org
    public void ABorrowOfAnOpaqueReferentLendsNoOtherBorrow(string declarations, string arguments, string expected)
        => Assert.Equal(expected, Records(OpaqueLender(declarations, arguments, "y = [1]\n    return see(r@ref)")));

    // SPEC 15.6.4 ("The same holds for direct calls, ... and for calls that the callee's body may make through a callable the call hands
    // it"), design-t 5.3 (3) as M's ruling reads it: a handle place (`rc`, `arc`, `obj`) meets a composed value by its own Type only, since a
    // body forms a view from a handle or borrow, never a handle from a view or borrow. Handing `b@uniq` (an rc handle of a plain Bx) with a
    // callable of its Type keeps neither the borrow nor the callable in b, as the direct call keeps nothing (s5-rcbx-hr, accepted on dev;
    // fail-before on 0e2f82038: CLC at `show(b.v)`). A writer that stores a fresh rc holding y still keeps y (s2-n22tup-i), and a view
    // formed from an Object Target's rc or arc handle still keeps the handle's Loan (up-rc-i, up-arc-i, refused as on dev).
    [Theory]
    [InlineData("func show(x: ref/i32) -> i32 => x@follow\nstruct Bx<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc put(s: uniq/(rc/Bx<ref/i32>))\n    return\nfunc f {origin u, origin q} (x: uniq{u}/(rc/Bx<ref{q}/i32>), set: (uniq{u}/(rc/Bx<ref{q}/i32>)) -> ()) -> ()\n    return\nfunc g() -> i32\n    let one: i32 = 1\n    var b = Bx.init(one@ref)@rc\n    f(b@uniq, put)\n    let k0 = show(b.v)\n    return k0\n", "")] // s5-rcbx-hr
    [InlineData("func show(x: ref/i32) -> i32 => x@follow\nstruct Bx<V>\n    public var v: V\n    public init(v: V) => self.v = v@move\nfunc put {origin q} (t: (uniq/(rc/Bx<ref{q}/i32>), i32), e: ref{q}/i32)\n    let s = t.0\n    s@follow = Bx.init(e)@rc\nfunc f<T is ObjectPayload, E> {origin u} (x: uniq{u}/(rc/T), y: E, set: ((uniq{u}/(rc/T), i32), E) -> ()) -> ()\n    set((x, 0), y@move)\nfunc g() -> i32\n    var y: Array<i32> = [7, 8, 9]\n    let one: i32 = 1\n    var b = Bx.init(one@ref)@rc\n    f(b@uniq, y[0]@ref, put)\n    y = [1, 2, 3, 4]\n    let other: Array<i32> = [91, 92, 93]\n    return show(b.v)\n", "ComparisonLoanConflict_Kd y = [1, 2, 3, 4]")] // s2-n22tup-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nopen struct Base<T>\n    public var t: T\n    public init(t: T) => self.t = t@move\nstruct Der<T>: Base<T>\n    public let k: i32\n    public init(t: T, k: i32) : base(t@move)\n        self.k = k\nfunc tOf(b: objref/Base<i32>) -> ref{b}/i32 => b.t@ref\nfunc peek<T is Owned, C> {origin q} (d: ref{q}/(rc/Der<T>), f: (objref{q}/Base<T>) -> C) -> C\n    return f(d@follow@objref/Base<T>)\nfunc g() -> i32\n    var y = Der.init(1, 2)@rc\n    let r = peek(y@ref, tOf)\n    y = Der.init(3, 4)@rc\n    return see(r)\n", "ComparisonLoanConflict_Kd y = Der.init(3, 4)@rc")] // up-rc-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nopen struct Base<T>\n    public var t: T\n    public init(t: T) => self.t = t@move\nstruct Der<T>: Base<T>\n    public let k: i32\n    public init(t: T, k: i32) : base(t@move)\n        self.k = k\nfunc tOf(b: objref/Base<i32>) -> ref{b}/i32 => b.t@ref\nfunc peek<T is Owned, C> {origin q} (d: ref{q}/(arc/Der<T>), f: (objref{q}/Base<T>) -> C) -> C\n    return f(d@follow@objref/Base<T>)\nfunc g() -> i32\n    var y = Der.init(1, 2)@arc\n    let r = peek(y@ref, tOf)\n    y = Der.init(3, 4)@arc\n    return see(r)\n", "ComparisonLoanConflict_Kd y = Der.init(3, 4)@arc")] // up-arc-i
    public void AHandlePlaceMeetsAComposedValueByItsTypeOnly(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // Bx and slot, which lends the referent of its input's Field (T3's routes, ret-hold/t3/r/gen.py).
    private const string Lender = "func see<T>(t: ref/T) -> i32 => 1\nstruct Bx<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
        "func slot {origin a} (s: uniq/Bx<ref{a}/i32>) -> uniq{s}/ref{a}/i32 => s@follow.v@uniq\n";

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
    [InlineData(Lender + "func rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = v\n" + LendG + "    rc(slot, y@ref, z@uniq)\n")] // spec-lentplace-i, lend-i2c / lend-v-v2c
    [InlineData(Lender + "func rc<A, S> {origin u} (at: (uniq{u}/S) -> uniq{u}/A, v: A, s: uniq{u}/S, wit: Option<ref{u}/A>)\n    let p = at(s)\n    p@follow = v@move\n" + LendG + "    rc(slot, y@ref, z@uniq, .None)\n")] // lend-i2 / lend-v-v2
    [InlineData(Lender + "func idf(n: ref/i32) -> ref{n}/i32 => n\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/ref{a}/i32, f: (ref{a}/i32) -> ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = f(v)\n" + LendG + "    rc(slot, idf, y@ref, z@uniq)\n")] // wa-f
    [InlineData(Lender + "func store {origin o} (h: uniq/ref{o}/i32, v: ref{o}/i32) => h@follow = v\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/ref{a}/i32, w: (uniq{u}/ref{a}/i32, ref{a}/i32) -> (), v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    w(at(s), v)\n" + LendG + "    rc(slot, store, y@ref, z@uniq)\n")] // wa-w
    [InlineData(Lender + "func store2 {origin o} (v: ref{o}/i32, h: uniq/ref{o}/i32) => h@follow = v\nfunc rc<S> {origin a, origin u} (w: (ref{a}/i32, uniq{u}/ref{a}/i32) -> (), at: (uniq{u}/S) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    w(v, at(s))\n" + LendG + "    rc(store2, slot, y@ref, z@uniq)\n")] // wa-wr
    [InlineData(Lender + "func outer {origin a} (s: uniq/Bx<Bx<ref{a}/i32>>) -> uniq{s}/Bx<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at1: (uniq{u}/S) -> uniq{u}/Bx<ref{a}/i32>, at2: (uniq{u}/Bx<ref{a}/i32>) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at2(at1(s))\n    p@follow = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(outer, slot, y@ref, z@uniq)\n")] // wa-c2
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nstruct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slotO {origin a} (s: objuniq/Ob<ref{a}/i32>) -> uniq{s}/ref{a}/i32 => s.v@uniq\nfunc rc<S is ObjectPayload> {origin a, origin u} (at: (objuniq{u}/S) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: objuniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(q@ref)@obj\n    rc(slotO, y@ref, z@objuniq)\n")] // wa-obj
    [InlineData(Lender + "func pick2 {origin u, origin a} (s: uniq{u}/Bx<ref{a}/i32>, t: ref{u}/Bx<ref{a}/i32>) -> uniq{u}/ref{a}/i32 => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S, ref{u}/S) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S, t: ref{u}/S)\n    a outlives u\n    let p = at(s, t)\n    p@follow = v\n" + LendG + "    let w = Bx.init(q@ref)\n    rc(pick2, y@ref, z@uniq, w@ref)\n")] // wa-sh-i
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\nfunc store {origin o} (h: uniq/ref{o}/i32, v: ref{o}/i32) => h@follow = v\ncontract Store\n    associate Item\n    func at(self: uniq/Self, i: i32) -> uniq{self}/Self.Item\nstruct Slots {origin o}\n    Self is Store\n    associate Store.Item is ref{o}/i32\n    public var a: ref{o}/i32\n    public init(a: ref{o}/i32) => self.a = a\n    public func at(self: uniq/Self, i: i32) -> uniq{self}/ref{o}/i32 => self.a@uniq\nfunc put<V is Store, A>(st: uniq/V, v: A, set: (uniq/V.Item, A) -> ())\n    set(st.at(0), v@move)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Slots.init(q@ref)\n    put(z@uniq, y@ref, store)\n")] // lendreq
    [InlineData(Lender + "struct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc po {origin a} (s: objuniq/Ob<ref{a}/i32>) -> objuniq{s}/Ob<ref{a}/i32> => s\nfunc rc<S is ObjectPayload> {origin a, origin u} (at: (objuniq{u}/S) -> objuniq{u}/Ob<ref{a}/i32>, v: ref{a}/i32, s: objuniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(q@ref)@obj\n    rc(po, y@ref, z@objuniq)\n")] // obj-res
    [InlineData(Lender + "struct Ob<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc slotOo {origin a} (s: objuniq/Ob<Option<ref{a}/i32>>) -> uniq{s}/Option<ref{a}/i32> => s.v@uniq\nfunc rc<S is ObjectPayload> {origin a, origin u} (at: (objuniq{u}/S) -> uniq{u}/Option<ref{a}/i32>, v: ref{a}/i32, s: objuniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = .Some(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Ob.init(Option<ref/i32>.Some(q@ref))@obj\n    rc(slotOo, y@ref, z@objuniq)\n")] // obj-opt
    [InlineData(Lender + "func slotP {origin a} (s: uniq/Bx<Option<ref{a}/i32>>) -> uniq{s}/Option<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Option<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = .Some(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // rs-opt
    [InlineData(Lender + "func slotB {origin a} (s: uniq/Bx<Bx<ref{a}/i32>>) -> uniq{s}/Bx<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Bx<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = Bx.init(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(slotB, y@ref, z@uniq)\n")] // rs-noncopy
    [InlineData(Lender + "func slotA {origin a} (s: uniq/Bx<Array<ref{a}/i32>>) -> uniq{s}/Array<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Array<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = [v]\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init([q@ref])\n    rc(slotA, y@ref, z@uniq)\n")] // rs-arr
    [InlineData(Lender + "func o2 {origin a} (s: uniq/Bx<Bx<ref{a}/i32>>) -> uniq{s}/Bx<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Bx<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(q@ref))\n    rc(o2, y@ref, z@uniq)\n")] // pr-fld
    [InlineData(Lender + "func pu {origin a} (s: uniq/Bx<ref{a}/i32>) -> uniq{s}/Bx<ref{a}/i32> => s\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Bx<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p.v = v\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(q@ref)\n    rc(pu, y@ref, z@uniq)\n")] // pr-obju
    [InlineData(Lender + "func slotP {origin a} (s: uniq/Bx<Option<ref{a}/i32>>) -> uniq{s}/Option<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Option<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let o: Option<ref{a}/i32> = .Some(v)\n    let p = at(s)\n    p@follow = o\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // pr-optloc
    [InlineData(Lender + "func slotP {origin a} (s: uniq/Bx<Option<ref{a}/i32>>) -> uniq{s}/Option<ref{a}/i32> => s@follow.v@uniq\nfunc putO {origin o} (h: uniq/Option<ref{o}/i32>, v: ref{o}/i32) => h@follow = .Some(v)\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Option<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    putO(at(s), v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Option<ref/i32>.Some(q@ref))\n    rc(slotP, y@ref, z@uniq)\n")] // pr-optdir
    [InlineData(Lender + "enum Pick<T>\n    Has(T)\n    Nil\nfunc lend {origin a} (s: uniq/Bx<Pick<ref{a}/i32>>) -> uniq{s}/Pick<ref{a}/i32> => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S) -> uniq{u}/Pick<ref{a}/i32>, v: ref{a}/i32, s: uniq{u}/S)\n    a outlives u\n    let p = at(s)\n    p@follow = .Has(v)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Pick<ref/i32>.Has(q@ref))\n    rc(lend, y@ref, z@uniq)\n")] // sw-enm
    [InlineData(Lender + "func lend {origin a} (s: uniq/Bx<Bx<Option<ref{a}/i32>>>) -> uniq{s}/Bx<Option<ref{a}/i32>> => s@follow.v@uniq\nfunc rc<B, S> {origin u} (at: (uniq{u}/S) -> uniq{u}/Bx<B>, v: B, s: uniq{u}/S, wit: Option<ref{u}/B>)\n    let p = at(s)\n    p@follow.v = v@move\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(Option<ref/i32>.Some(q@ref)))\n    let o: Option<ref/i32> = .Some(y@ref)\n    rc(lend, o, z@uniq, .None)\n")] // sw-absb
    [InlineData(Lender + "func lend {origin a} (s: uniq/Bx<Bx<Option<ref{a}/i32>>>) -> uniq{s}/Bx<Option<ref{a}/i32>> => s@follow.v@uniq\nfunc putf {origin a} (n: ref{a}/i32, s: uniq/Option<ref{a}/i32>) => s@follow = .Some(n)\nfunc rc<A, B, S> {origin u} (at: (uniq{u}/S) -> uniq{u}/Bx<B>, f: (A, uniq{u}/B) -> (), v: A, s: uniq{u}/S, wit: Option<ref{u}/B>)\n    let p = at(s)\n    f(v@move, p@follow.v@uniq)\nfunc g() -> i32\n    var y: i32 = 1\n    let q: i32 = 4\n    var z = Bx.init(Bx.init(Option<ref/i32>.Some(q@ref)))\n    rc(lend, putf, y@ref, z@uniq, .None)\n")] // sw-absbw
    public void ALentPlaceKeepsWhatIsWrittenThere(string head)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y = 5", Records($"{head}    y = 5\n    return see(z@ref)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}    let r9 = see(z@ref)\n    y = 5\n    return r9\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4 (T3's guards): a shared input lends nothing, so w, read after y's write, keeps nothing of y (wa-sh-v); a lent place
    // of i32 takes nothing of v's Loan (lendreq-num-v); SPEC's heldPlace is valid, since place's Type names self's Origin alone,
    // written (spec-heldplace-v) or omitted (15.4.3 rule 1; spec-heldplace-omitted-v).
    [Theory]
    [InlineData(Lender + "func pick2 {origin u, origin a} (s: uniq{u}/Bx<ref{a}/i32>, t: ref{u}/Bx<ref{a}/i32>) -> uniq{u}/ref{a}/i32 => s@follow.v@uniq\nfunc rc<S> {origin a, origin u} (at: (uniq{u}/S, ref{u}/S) -> uniq{u}/ref{a}/i32, v: ref{a}/i32, s: uniq{u}/S, t: ref{u}/S)\n    a outlives u\n    let p = at(s, t)\n    p@follow = v\n" + LendG + "    let w = Bx.init(q@ref)\n    rc(pick2, y@ref, z@uniq, w@ref)\n    y = 5\n    return see(w@ref)\n")] // wa-sh-v
    [InlineData("func see<T>(t: ref/T) -> i32 => 1\ncontract Store\n    associate Item\n    func at(self: uniq/Self, i: i32) -> uniq{self}/Self.Item\nstruct Nums\n    Self is Store\n    associate Store.Item is i32\n    public var a: i32\n    public init(a: i32) => self.a = a\n    public func at(self: uniq/Self, i: i32) -> uniq{self}/i32 => self.a@uniq\nfunc put<V is Store, A>(st: uniq/V, v: A, set: (uniq/V.Item, A) -> ())\n    set(st.at(0), v@move)\nfunc add(h: uniq/i32, v: ref/i32) => h@follow = h@follow + v@follow\nfunc g() -> i32\n    var y: i32 = 1\n    var r = Nums.init(1)\n    put(r@uniq, y@ref, add)\n    y = 5\n    return see(r@ref)\n")] // lendreq-num-v
    [InlineData("struct Table\n    public var slots: [4 of i32]\n    public init() => self.slots = [0, 0, 0, 0]\n    public func place(self: uniq/Self, index: ref/i32) -> uniq{self}/i32 => self.slots[index@follow]@uniq\nfunc heldPlace()\n    var table = Table.init()\n    var index: i32 = 1\n    let place = table.place(index@ref)\n    index = 2\n    place@follow = 7\n")] // spec-heldplace-v
    [InlineData("struct Table\n    public var slots: [4 of i32]\n    public init() => self.slots = [0, 0, 0, 0]\n    public func place(self: uniq/Self, index: ref/i32) -> uniq/i32 => self.slots[index@follow]@uniq\nfunc heldPlace()\n    var table = Table.init()\n    var index: i32 = 1\n    let place = table.place(index@ref)\n    index = 2\n    place@follow = 7\n")] // spec-heldplace-omitted-v
    public void ASharedInputOrAnOriginFreePlaceLendsNothing(string source, string expected = "")
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 15.5 ("supplied independently"), 15.6.2, 5.2.2: a contract may show an exclusive borrow beside an input that holds storage past a shared
    // layer; what an unsafe body lends there is its author's obligation, and no contract is refused by it (DECISIONS Q88). The borrow is the
    // caller's: a callback's, held, handed on and written through beside a `ref/` or an `rc/`; what an `exchange` takes out; SPEC's `step`. What
    // is written there is kept: x, written while the place that holds its borrow is read, is refused.
    [Theory]
    [InlineData(Rack + RackPick + RackMain + "    let r = pick(rack@ref, once@uniq)\n    r@follow = x@ref\n    _ = r@follow@follow\n")]
    [InlineData(Rack + RackPick + RackMain + "    let r = pick(rack@ref, once@uniq)\n    r@follow = x@ref\n    x = 9\n    _ = place@follow\n", "ComparisonLoanConflict_Kd x = 9")]
    [InlineData(Rack + "func pick<F is Callable<uniq, () -> Option<uniq{k}/ref{a}/i32>>> {origin a} (k: ref/(rc/Rack{a}), f: uniq/F) -> uniq{k}/ref{a}/i32\n    return unwrap(f())\n" + RackMain + "    let shared = Rack.init(one@ref)@rc\n    let r = pick(shared@ref, once@uniq)\n    r@follow = x@ref\n    _ = r@follow@follow\n")]
    [InlineData(Rack + RackFill + RackMain + "    fill(rack@ref, once@uniq, x@ref)\n    _ = place@follow\n")]
    [InlineData(Rack + RackFill + RackMain + "    fill(rack@ref, once@uniq, x@ref)\n    x = 9\n    _ = place@follow\n", "ComparisonLoanConflict_Kd x = 9")]
    [InlineData(Rack + "func take<T, K> {origin u} (slot: uniq/Option<uniq{u}/T>, k: ref/K) -> Option<uniq{k}/T>\n    u outlives k\n    return slot@follow@exchange(.None)\n" + RackMain + "    var held: Option<uniq/ref/i32> = once()\n    let r = unwrap(take(held@uniq, rack@ref))\n    r@follow = x@ref\n    _ = r@follow@follow\n")]
    [InlineData("struct Walk {origin a}\n    let at: raw/ref{a}/i32\n    let loan: Loan<uniq{a}/i64>\nstruct Shelf {origin a}\n    let items: raw/ref{a}/i32\nfunc step {origin u, origin a} (walk: uniq{u}/Walk{a}, shelf: ref{u}/Shelf{a}) -> uniq{u}/ref{a}/i32 => $abort(\"no\")\npublic func main() => ()\n")]
    [InlineData("func lend<T>(t: ref/T) -> uniq{t}/T\n    unsafe => return (*(t@follow@raw))@uniq\npublic func main() => ()\n")]
    public void AnExclusiveBorrowGivenBesideASharedInputIsTheCallers(string source, string expected = "")
        => Assert.Equal(expected, Records(source));

    // The programs above: a rack with a cellar, two ways to ask a callback for a place beside it, and a `main` whose callback gives `place`.
    private const string Rack = "func unwrap<T>(o: Option<T>) -> T\n    match o@move\n        .Some(let v) => return v@move\n        .None => $abort(\"none\")\nstruct Rack {origin a}\n" +
        "    internal let first: ref{a}/i32\n    internal let spare: raw/ref{a}/i32\n    public init(first: ref{a}/i32)\n        self.first = first\n        self.spare = null\n";

    private const string RackPick = "func pick<F is Callable<uniq, () -> Option<uniq{k}/ref{k.a}/i32>>>(k: ref/Rack, f: uniq/F) -> uniq{k}/ref{k.a}/i32\n    return unwrap(f())\n";

    private const string RackFill = "func ask<F is Callable<uniq, () -> Option<uniq{k}/ref{k.a}/i32>>>(k: ref/Rack, f: uniq/F) -> Option<uniq{k}/ref{k.a}/i32>\n    return f()\n" +
        "func fill<F is Callable<uniq, () -> Option<uniq{k}/ref{a}/i32>>> {origin a} (k: ref/Rack{a}, f: uniq/F, w: ref{a}/i32)\n    let r = unwrap(ask(k, f))\n    r@follow = w\n";

    // A pair whose first part is the Item of Srg<i32> and whose second part is that of Srg<bool>.
    private const string Pairs =
        "contract Srg<T>|    associate Item|    func part(self: Self, key: T) -> Self.Item|struct Kv<A, B>|    Self is Srg<i32>|    Self is Srg<bool>|    associate Srg<i32>.Item is A|    associate Srg<bool>.Item is B|    var a: A|    var b: B|" +
        "    public init(a: A, b: B)|        self.a = a@move|        self.b = b@move|    public func part(self: Self, key: i32) -> A => self.a@move|    public func part(self: Self, key: bool) -> B => self.b@move|";

    private const string RackMain = "public func main()\n    let one: i32 = 1\n    var x: i32 = 7\n    let rack = Rack.init(one@ref)\n    var place = one@ref\n    var spot: Option<uniq/ref/i32> = .Some(place@uniq)\n" +
        "    var once = func [var spot@move] () => spot@exchange(.None)\n";

    // The lent-place family's declarations: Hr's borrow forms no ref/i32 in a body; At lends *s as a ref/G place (Ao in an Option, Ou through
    // an output), Mk as what a P hides, through which Pu writes.
    private const string Lenders = "struct Hr\n    internal var q: raw/i32\n    public init(q: raw/i32) => unsafe => self.q = q\n" +
        "contract At<G is Owned>\n    func at {origin a} (self: ref/Self, s: uniq/ref{a}/i32) -> uniq{s}/ref{a}/G\n" +
        "contract Id<G is Owned>\n    func id {origin a} (self: ref/Self, s: uniq/ref{a}/G) -> uniq{s}/ref{a}/G\n" +
        "contract Ao<G is Owned>\n    func at {origin a} (self: ref/Self, s: uniq/ref{a}/i32) -> Option<uniq{s}/ref{a}/G>\n" +
        "contract Ou<G is Owned>\n    func at {origin q, origin a} (self: ref/Self, s: uniq{q}/ref{a}/i32, t: uniq/(Option<uniq{q}/ref{a}/G>)) -> ()\n" +
        "contract Mk<X, P>\n    func mk(self: ref/Self, s: X) -> P\ncontract Pu<P, E>\n    func put(self: ref/Self, p: P, e: E) -> ()\n";

    private const string LentS = "uniq{s}/ref{w}/i32";

    // The family's rows: type parameters, premises, callables by parameter name, and a body that writes what e refers to through what one lends of *s.
    public static TheoryData<string, string, string> LentPlaceBodies => new()
    {
        { "G is Owned, F is Callable<(ref/Hr) -> ref/G>, M is At<G>", "f:F m:M", "m.at(s@move)@follow = f(e)" }, // ln-*-dir
        { "G is Owned, F is Callable<(ref/Hr) -> ref/G>, M is Ao<G>", "f:F m:M", "match m.at(s@move)\n        .Some(let x) => x@follow = f(e)\n        .None => ()" }, // ln-*-opt
        { "G is Owned, F is Callable<(ref/Hr) -> ref/G>, M is Ou<G>", "f:F m:M", "var t: Option<uniq/ref{w}/G> = .None\n    m.at(s@move, t@uniq)\n    match t@move\n        .Some(let x) => x@follow = f(e)\n        .None => ()" }, // ln-*-out
        { "G is Owned, F is Callable<(ref/Hr) -> ref/G>, M is At<G>, B is Id<G>", "f:F m:M b:B", "b.id(m.at(s@move))@follow = f(e)" }, // ln-*-chn
        { $"G is Owned, P, M is Mk<{LentS}, P>, R is Pu<P, ref{{w}}/Hr>", "m:M r:R n:(P)->()", "r.put(m.mk(s@move), e)" }, // lb-*-own
        { $"G is Owned, F is Callable<(ref/Hr) -> ref/G>, P, M is Mk<{LentS}, P>, B is Mk<P, uniq{{s}}/ref{{w}}/G>", "f:F m:M b:B n:(P)->()", "b.mk(m.mk(s@move))@follow = f(e)" }, // lb-*-mid
        { "G is Owned, M is Ou<G>, R is Pu<uniq{s}/ref{w}/G, ref{w}/Hr>", "m:M r:R", "var t: Option<uniq/ref{w}/G> = .None\n    m.at(s@move, t@uniq)\n    match t@move\n        .Some(let x) => r.put(x, e)\n        .None => ()" }, // sl-*-wrt
    };

    // SPEC 15.6.4 (the lent place: "whatever the callee's body, or a callable it is handed, may write there, that argument's storage may hold";
    // "These rules compose through any number of such calls"; the owner's O-838 (A)), 15.5 (PLAN G2484): what stands in the lent place stands in *s, whatever Type the lender gives it there (ref/G for *s's ref/i32):
    // lent by the result, by value in it, through an output, through two callables, and as what an abstract result hides, so y's write while
    // *s is live is invalid. With z's value in place of y's the program is valid. Fail-before on 209a83e99: each invalid row accepted
    // (cells ln-fun-dir, -opt, -out, -chn, lb-fun-own, -mid; natives of all but -chn read freed memory).
    [Theory]
    [MemberData(nameof(LentPlaceBodies))]
    public void ALentPlaceStandsInTheStorageLentWhateverItsType(string slots, string callables, string body)
    {
        var pairs = callables.Split(' ').Select(static x => (Name: x[..x.IndexOf(':')], Type: x[(x.IndexOf(':') + 1)..].Replace("->", " -> "))).ToArray();
        var hop = $"func hop<{slots}> {{origin w}} (s: uniq/ref{{w}}/i32, e: ref{{w}}/Hr, {string.Join(", ", pairs.Select(static x => $"{x.Name}: {(x.Type[0] == '(' ? string.Empty : "ref/")}{x.Type}"))}, g: (ref/G) -> ()) -> ()\n    {body}\n";
        var given = string.Join(", ", pairs.Select(static x => x.Name + (x.Type[0] == '(' ? "@move" : "@ref")));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = h@move", Records(LentProgram(slots, pairs, hop, $"hop(s@move, y@follow@ref, {given}, g@move)")));
        Assert.Equal(string.Empty, Records(LentProgram(slots, pairs, hop, $"hop(s@move, z, {given}, g@move)")));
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
    [InlineData("Option<BORROW>", ", h: uniq{a}/((TYPE, i32))", ", t0@uniq", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-set-tue
    [InlineData("Option<BORROW>", ", h: uniq{a}/((TYPE, i32))", ", t0@uniq", "let r = z@follow\n    n = 3", "")]
    [InlineData("BORROW", ", g: BORROW", ", g0@uniq", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-typ-giv-val
    [InlineData("BORROW", ", g: BORROW", ", g0@uniq", "let r = z@follow\n    n = 3", "")]
    [InlineData("BORROW", "", "", "n = 3\n    let r = z@follow", "ComparisonLoanConflict_Kd n = 3")] // sl-typ-bor-val
    public void WhatACallablePutsInASlotLendsItsStorage(string slot, string callables, string arguments, string use, string expected)
        => Assert.Equal(expected, Records(($"func st {{origin a, origin b}} (p: uniq/(SLOT), e: uniq{{a}}/ref{{b}}/i32) -> ()\n    a outlives p\n    b outlives a\n    p@follow = {(slot == "BORROW" ? "e@move" : ".Some(e@move)")}\n" +
            "func gv(v: ref/i32) -> ref{v}/i32 => v\n" +
            $"func f<E> {{origin b, origin a}} (x: ref{{b}}/i32, y: E, k: ref{{a}}/i32, set: (uniq/(SLOT), E) -> (){callables}) -> ()\n    b outlives a\n    _ = k\n" +
            "public func main()\n    var n: i32 = 1\n    let w: i32 = 2\n    var z: ref/i32 = w@ref\n    var g0: ref/i32 = w@ref\n    var t0: (ref/i32, i32) = (w@ref, 1)\n" +
            $"    f(n@ref, z@uniq, w@ref, st{arguments})\n    {use}\n").Replace("SLOT", slot).Replace("BORROW", "uniq{a}/(TYPE)").Replace("TYPE", "ref{b}/i32")));

    // SPEC 15.6.4 (PLAN G2484): a callable that a call gives relates the Origins of its own signature, met by the one asked for: a function item and a Closure, which the call erases, what their
    // signature and body relate, a Function value those that its Type names. So a step that relates nothing leaves the place free, whether the call asks for it by a Function Type, by one beside a
    // default that it omits, or by a Callable bound. Fail-before on 3f3115072: each valid row with a Function value, by all three, and each other valid one, by the first two, was refused at the
    // write and at the read, for the signature asked for, which T and V fill, was read as one group.
    [Theory]
    [InlineData("nothing", "", "y outlives a\n    ", false)]
    [InlineData("func [] (q, v) => ()", "", "", false)]
    [InlineData("step@move", "", "y outlives a\n    let step: (uniq/ref/i32, ref/i32) -> () = nothing\n    ", false)]
    [InlineData("own@move", ", own: (uniq/ref{a}/i32, ref/i32) -> ()", "y outlives a\n    ", false)]
    [InlineData("own@move", ", own: (uniq/ref{a}/i32, ref{y}/i32) -> ()", "", true)]
    [InlineData("put", "", "y outlives a\n    ", true)]
    [InlineData("func [] (q, v) => q@follow = v", "", "y outlives a\n    ", true)]
    public void ACallableThatACallGivesDoesWhatItsOwnSignatureSays(string given, string input, string before, bool keeps)
    {
        var (header, at) = before.Length + input.Length == 0 ? (string.Empty, string.Empty) : (" {origin a} ", "{a}");
        foreach (var asks in new[] { "<T, V>(place: T, value: V, step: (T, V) -> ()) -> ()", "<T, V>(place: T, value: V, step: (T, V) -> (), times: i32 = 1) -> ()", "<T, V, F is Callable<(T, V) -> ()>>(place: T, value: V, step: F) -> ()" })
        {
            Assert.Equal(keeps ? "ComparisonLoanConflict_Kd y@follow = [4]" : string.Empty, Records(
                $"func with{asks}\n    step(place@move, value@move)\nfunc nothing(p: uniq/ref/i32, v: ref/i32) -> () => ()\n" +
                "func put {origin a} (p: uniq/ref{a}/i32, v: ref{a}/i32) -> () => p@follow = v\n" +
                $"func set{header}(p: uniq/ref{at}/i32, y: uniq/Array<i32>{input}) -> i32\n    {before}with(p@follow@uniq, y@follow[0]@ref, {given})\n    y@follow = [4]\n    return p@follow@follow\n" +
                "public func main() => ()\n"));
        }
    }

    // SPEC 15.6.4, 7.2.3 (PLAN G2484): the callable's own Type goes with it wherever the call takes it from: the default that it omits, a borrow of a Function value, a Field, whose struct holds
    // another one besides. What a call of it gives, a step in the row of `maker`, the callee has too, by the signature asked for; and so
    // has it what another argument holds at the same Type (the last row: an Option holds the step that stores, a harmless one is given beside it; TyCtxt.InstancePart). Fail-before on 3f3115072: the valid rows; the others pin.
    [Theory]
    [InlineData("func skip<T, V>(p: T, v: V) -> () => ()\nfunc with<T, V>(place: T, value: V, step: (T, V) -> () = skip) -> ()", "with(p@follow@uniq, y@follow[0]@ref)", false)]
    [InlineData("func put<X is Copy>(q: uniq/X, v: X) -> ()\n    q@follow = v\nfunc with<X is Copy>(place: uniq/X, value: X, step: (uniq/X, X) -> () = put) -> ()", "with(p@follow@uniq, y@follow[0]@ref)", true)]
    [InlineData("func with<T, V>(place: T, value: V, step: ref/((T, V) -> ())) -> ()", "with(p@follow@uniq, y@follow[0]@ref, two.quiet@ref)", false)]
    [InlineData("func with<T, V>(place: T, value: V, step: ref/((T, V) -> ())) -> ()", "with(p@follow@uniq, y@follow[0]@ref, two.store@ref)", true)]
    [InlineData("func with<T, V>(place: T, value: V, step: (T, V) -> ()) -> ()", "with(p@follow@uniq, y@follow[0]@ref, two.store@move)\n    with(p@follow@uniq, z, two.quiet@move)", true)]
    [InlineData("func put {origin q} (p: uniq/ref{q}/i32, v: ref{q}/i32) -> () => p@follow = v\nfunc maker {origin q} () -> ((uniq/ref{q}/i32, ref{q}/i32) -> ()) => put\nfunc with<T, V>(place: T, value: V, make: () -> ((T, V) -> ())) -> ()\n    let step = make()", "with(p@follow@uniq, y@follow[0]@ref, maker)", true)]
    [InlineData("func with<T, V>(place: T, value: V, kept: Option<(T, V) -> ()>, next: (T, V) -> ()) -> ()\n    let step = match kept@move\n        .Some(let f) => f@move\n        .None => next@move", "with(p@follow@uniq, y@follow[0]@ref, .Some(two.store@move), two.quiet@move)", true)]
    public void AGivenCallableKeepsItsOwnTypeWhereverItIsTakenFrom(string with, string call, bool keeps)
    {
        var source =
            "struct Two {origin a}\n    public let quiet: (uniq/ref{a}/i32, ref/i32) -> ()\n    public let store: (uniq/ref{a}/i32, ref{a}/i32) -> ()\n" +
            "    public init(quiet: (uniq/ref{a}/i32, ref/i32) -> (), store: (uniq/ref{a}/i32, ref{a}/i32) -> ())\n        self.quiet = quiet@move\n        self.store = store@move\n" +
            $"{with}\n    step(place{(with.Contains("func with<X", StringComparison.Ordinal) ? ", value)" : "@move, value@move)")}\n" +
            $"func set {{origin a}} (p: uniq/ref{{a}}/i32, y: uniq{{a}}/Array<i32>, z: ref/i32, two: Two{{a}}) -> i32\n    {call}\n    y@follow = [4]\n    return p@follow@follow\npublic func main() => ()\n";
        Assert.Equal(keeps ? "ComparisonLoanConflict_Kd y@follow = [4]" : string.Empty, Records(source).Split("; ")[0]);
    }

    // SPEC 15.6.4, 15.6.5 (PLAN G4228, harm): a Closure gives its title, whose region the body around it chose, where the Type of the callable that it hands on says `ref{a}`: by that name the
    // callable may bring it to the slot, whose Type the caller chose at `a`. So the names change while the slot has one. Fail-before on ff3e35e85: each row but the last; the Closure pins.
    [Theory]
    [InlineData("let g: (uniq/X, ref{names}/i32) -> () = func [] (s: uniq/X, t: ref{names}/i32) => s.put(t)\n        apply(slot, title, g@move)")]
    [InlineData("let g: (uniq/X, ref{names}/i32) -> () = func [] (s: uniq/X, t: ref{names}/i32) => s.put(t)\n        ask(slot, title, g@move)")]
    [InlineData("let g: (uniq/X, ref{names}/i32) -> () = func [] (s: uniq/X, t: ref{names}/i32) => s.put(t)\n        bring(slot, title, g@move)")]
    [InlineData("apply(slot, title, into<X, ref{names}/i32>)")]
    [InlineData("apply(slot, title, X.put)")]
    [InlineData("apply(slot, title, func [] (s: uniq/X, t: ref{names}/i32) => s.put(t))")]
    public void AGivenCallableBringsATitleByTheNameThatItsTypeHas(string fill)
    {
        foreach (var write in new[] { string.Empty, "\n    names@follow = [4]" })
        {
            Assert.Equal(write.Length > 0 ? "ComparisonLoanConflict_Kd names@follow = [4]" : string.Empty, Records(
                "contract Slot<V>\n    func put(self: uniq/Self, value: V)\nfunc apply<S, T, G is Callable<(S, T) -> ()>>(s: S, t: T, g: G)\n    g(s@move, t@move)\n" +
                "func ask<S, T>(s: S, t: T, g: (S, T) -> ()) => g(s@move, t@move)\nfunc bring<S, T, G is Callable<(S, T) -> ()>>(s: S, t: T, g: G)\n    apply(s@move, t@move, g@move)\n" +
                "func into<Y is Slot<V>, V>(s: uniq/Y, v: V)\n    s.put(v@move)\nfunc relabel<X is Slot<ref{names}/i32>>(slots: uniq/Array<X>, names: uniq/Array<i32>)\n" +
                $"    var title = names@follow[0]@ref\n    var fill = func [title] (slot: uniq/X)\n        {fill}\n    fill(slots@follow[0]@uniq){write}\npublic func main() => ()\n"));
        }
    }

    // SPEC 15.6.4 ("These rules compose through any number of such calls"; PLAN G2484): what is read through an argument stays where its own
    // value cannot stand: r keeps y's borrow, which g copies from two reads below b beside an i32 (the first), and which rd returns from
    // behind the T that hides it, where set put it (the second). Pins: each row has these records on 209a83e99 too.
    [Theory]
    [InlineData("func g<C> {origin w} (b: uniq/((uniq/ref{w}/i32, i32)), f: (ref{w}/i32) -> C) -> C => f(b@follow.0@follow)\nfunc id(x: ref/i32) -> ref{x}/i32 => x\n", "var a: ref/i32 = y@ref\n    var b = (a@uniq, 1)\n    let r = g(b@uniq, id)")]
    [InlineData("func g<T, C> {origin w} (e: ref{w}/i32, b: uniq/T, set: (uniq/T, ref{w}/i32) -> (), rd: (uniq/T) -> C) -> C\n    set(b, e)\n    return rd(b)\nfunc wr {origin p} (h: uniq/uniq/ref{p}/i32, v: ref{p}/i32) -> () => h@follow@follow = v\nfunc rd {origin p} (h: uniq/uniq/ref{p}/i32) -> ref{p}/i32 => h@follow@follow\n", "let o: i32 = 2\n    var a: ref/i32 = o@ref\n    var b = a@uniq\n    let r = g(y@ref, b@uniq, wr, rd)")]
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
    public void ALentPlaceStandsInTheStorageAClosureLends(string slots, string callables, string body)
    {
        var pairs = callables.Split(' ').Select(static x => (Name: x[..x.IndexOf(':')], Type: x[(x.IndexOf(':') + 1)..].Replace("->", " -> "))).ToArray();
        var closure = $"let c = func [{string.Concat(pairs.Where(static x => x.Type[0] != '(').Select(static x => x.Name + "@move, "))}s@move] (e: ref{{w}}/Hr) -> ()\n        {body.Replace("\n", "\n    ")}\n    c@move";
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = h@move", Records(LentProgram(slots, pairs, string.Empty, $"{closure}(y@follow@ref)")));
        Assert.Equal(string.Empty, Records(LentProgram(slots, pairs, string.Empty, $"{closure}(z)")));
    }

    private static string LentProgram(string slots, (string Name, string Type)[] callables, string declarations, string use)
        => $"{Lenders}{declarations}func k<{slots}> {{origin w}} (s: uniq/ref{{w}}/i32, z: ref{{w}}/Hr, y: uniq{{w}}/Hr, h: Hr, {string.Join(", ", callables.Select(static x => $"{x.Name}: {x.Type}"))}, g: (ref/G) -> ()) -> ()\n    {use}\n    y@follow = h@move\npublic func main() => ()\n";

    // k moves its pair-layer input d to g's s2/U, handing a Closure that owns a D<s2/U>{c} (G2423's twins).
    private const string SlotK = "func k<s/T> {origin e} (p: ref{e}/i32, d: s/ref{e}/i32) -> i32\n    s is owner or uniq\n    var pp: ref{e}/i32 = p\n    var pq: ref{e}/i32 = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n";

    // PLAN G2158 (the owner's O-1019 (A)): SlotK's d is ref/i32 behind s, so U differs by case, and g's Callable clause reads U: the located limit at the call.
    private const string SlotLimit = "Unsupported_Kd g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))";

    // SPEC 8.1.1, 15.6.4 "through its writes" (PLAN G2423): the Closure may write through the `uniq` layer D's pair slot (`slot`, its binder
    // admitting `cases`) takes in k's uniq case, and that storage is sited at the declared pair layer read in the case the instance selects
    // (an exclusive layer; v-owncase: the owner case, U itself). One Origin e (v-base; a Tuple around the slot, v-tup; an exclusive layer
    // above D, v-uniqd; {uniq, raw}, v-raw; a nested pair slot, v-nest) is valid; r4-i's d of Origin o gives put's write no o outlives e.
    // v-ref, a shared layer above D, is the guard. Fail-before on 996d4394e: every row but v-ref CheckFaulted_Kd (InternalInvariant).
    // The five valid rows over SlotK are refused by PLAN G2158's limit until a pair slot binds per case (removal condition: they are accepted again).
    [Theory]
    [InlineData("ref or uniq", "t{r}/X", "D<s2/U>{w}", SlotK, SlotLimit)] // v-base
    [InlineData("ref or uniq", "(t{r}/X, i32)", "D<s2/U>{w}", SlotK, SlotLimit)] // v-tup
    [InlineData("ref or uniq", "t{r}/X", "uniq/D<s2/U>{w}", SlotK, SlotLimit)] // v-uniqd
    [InlineData("ref or uniq", "t{r}/X", "ref/D<s2/U>{w}", SlotK, SlotLimit)] // v-ref
    [InlineData("uniq or raw", "t{r}/X", "D<s2/U>{w}", "func k<s/T> {origin e} (p: ref{e}/i32, d: s/ref{e}/i32) -> i32\n    s is uniq or raw\n    var pp: ref{e}/i32 = p\n    var pq: ref{e}/i32 = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "")] // v-raw
    [InlineData("owner or uniq", "t{r}/X", "D<s2/U>{w}", "func k<s/T> {origin e} (p: ref{e}/i32, d: s/(uniq{e}/ref{e}/i32, i32)) -> i32\n    s is owner or uniq\n    var pp: ref{e}/i32 = p\n    var pq: ref{e}/i32 = p\n    return g(pp@uniq, d@move, p, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "")] // v-owncase
    [InlineData("ref or uniq", "t{r}/t{r}/X", "D<s2/U>{w}", SlotK, SlotLimit)] // v-nest
    [InlineData("ref or uniq", "t{r}/X", "D<s2/U>{w}", "func k<s/T> {origin o} (p: ref/i32, d: s/ref{o}/i32, oo: ref{o}/i32) -> i32\n    s is owner or uniq\n    var pp: ref{p}/i32 = p\n    var pq: ref{p}/i32 = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "Unsupported_Kd g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv)); UnprovenOriginRelation_Kd vv")] // r4-i
    [InlineData("uniq or raw", "t{r}/X", "D<s2/U>{w}", "func k<s/T> {origin o} (p: ref/i32, d: s/ref{o}/i32, oo: ref{o}/i32) -> i32\n    s is uniq or raw\n    var pp: ref{p}/i32 = p\n    var pq: ref{p}/i32 = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "UnprovenOriginRelation_Kd vv")] // r4-raw, r4-i's control over two cases without owner: where s is raw, D's Field states no o outlives e
    [InlineData("ref or uniq", "t{r}/X", "D<s2/U>{w}", "func k<s/T> {origin o} (p: ref/i32, d: s/ref{o}/i32, oo: ref{o}/i32) -> i32\n    s is owner\n    var pp: ref{p}/i32 = p\n    var pq: ref{p}/i32 = p\n    return g(pp@uniq, d@move, oo, pq@uniq, func [] (yy, vv, ww) => put(ww@move, vv))\n", "UnprovenOriginRelation_Kd vv")] // r4-owner: X is i32, no split, so no limit beside it
    public void APairSlotsWrittenStorageIsSitedInTheInstancesCase(string cases, string slot, string input, string k, string expected)
        => Assert.Equal(expected, Records(
            $"struct D<t/X> {{origin r}}\n    t is {cases}\n    public var y: Option<{slot}>\n    public init() => self.y = .None\n" +
            "func put {origin a} (h: uniq/ref{a}/i32, v: ref{a}/i32) -> i32 => 0\n" +
            $"func g<s2/U, V, W, F is Callable<owner, ({input}, V, W) -> i32>> {{origin w}} (x: uniq/ref{{w}}/i32, d: s2/U, v: V, h: W, f: F) -> i32\n    s2 is {cases}\n" +
            $"    return 0\n{k}public func main() => ()\n"));

    // SPEC 8.3.2, 8.2.3, 15.6.4: the identity `W.(Sub).Part.(Src).Item is S` that Contracts two steps away supply ties a requirement's own S to W, an argument of its Contract: what a call
    // makes of an S may hold e, in a result of S, in a result that S gives, and through a function that hands the requirement on.
    [Theory]
    [InlineData("S", "", "x.mk<S>(m@follow@ref, q)")]
    [InlineData("ref{q}/Array<i32>", " is Sr<ref{q}/Array<i32>>", "x.mk<S>(m@follow@ref, q)")]
    [InlineData("ref{q}/Array<i32>", " is Sr<ref{q}/Array<i32>>", "feed<X, W, S>(x@ref, m@follow@ref, q)")]
    public void AnIdentityTwoContractsAwayTiesARequirementsOwnTypeParameter(string result, string tie, string call)
    {
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [1, 2]", Records(Lends("m@follow = [1, 2]", "eat(r@move)")));
        Assert.Equal(string.Empty, Records(Lends("eat(r@move)", "m@follow = [1, 2]")));

        string Lends(string first, string then)
            => "contract Src\n    associate Item\ncontract K2<V>: Src\n    Self.(Src).Item is V\ncontract Sub\n    associate Part\ncontract Kn<V>: Sub\n    Self.(Sub).Part is K2<V>\n" +
                $"contract Sr<T>\n    func at(self: ref/Self) -> T\ncontract Give<E, W>\n    func mk<S{tie}>(self: ref/Self, e: E, q: ref/Array<i32>) -> {result}\n        W is Kn<S>\n" +
                $"func feed<X is Give<ref{{e}}/Array<i32>, W>, W is Kn<S>, S{tie}>(x: ref/X, e: ref/Array<i32>, q: ref/Array<i32>) -> {result}\n    return x.mk<S>(e, q)\n" +
                $"func mid<X is Give<ref{{m}}/Array<i32>, W>, W is Kn<S>, S{tie}>(x: X, m: uniq/Array<i32>, q: ref/Array<i32>)\n" +
                $"    let r = {call}\n    {first}\n    {then}\nfunc eat<V>(v: V) => ()\npublic func main() => ()\n";
    }

    // SPEC 8.3.2, 15.6.4: of two shelves of one Contract, a book that the second one's Clerk, whom its Type alone calls, puts away is kept at the place given to him. What names the second
    // shelf is the signature, a clause, or a clause of a Contract that a clause names, near or far: a shelf that is named answers for itself, not the first one for both.
    // Below a family that is applied (`Day{static}`, SPEC 8.5.3), what its law supplies is read at the application.
    [Theory]
    [InlineData("S, D", "S is Library<@>|D is Library<@>", "D", "D.(Library<@>).Main.(Shelf<@>).Place", "w")]
    [InlineData("S, D, W", "S is Library<@>|D is Library<@>|W is Slot<D.(Library<@>).Main.(Shelf<@>).Place>", "D", "W", "w.slot()")]
    [InlineData("T", "T is Town<@>", "T.(Town<@>).South", "T.(Town<@>).Cart", "w.slot()")]
    [InlineData("T", "T is Land<@>", "T.(Land<@>).Capital.(Town<@>).South", "T.(Land<@>).Capital.(Town<@>).Cart", "w.slot()")]
    [InlineData("T", "T is Show<@>", "T.(Show<@>).Day{static}.(Town<@>).South", "T.(Show<@>).Day{static}.(Town<@>).South.(Library<@>).Main.(Shelf<@>).Place", "w")]
    [InlineData("T", "T is Show<@>", "T.(Show<@>).Day{static}.(Town<@>).South", "T.(Show<@>).Day{static}.(Town<@>).Cart", "w.slot()")]
    public void AShelfThatSomethingNamesAnswersForItself(string types, string clauses, string side, string place, string at)
    {
        var slots = Placed(types, clauses, 4).Slots;
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = [8, 9]", Records(Lends("y@follow[0]@ref")));
        Assert.Equal(string.Empty, Records(Lends("o")));

        string Lends(string book)
            => "contract Shelf<B>\n    associate Place\n    associate Clerk is Puts<Self.(Shelf<B>).Place, B>\ncontract Puts<A, B>\n    func put(k: uniq/A, v: B) -> ()\ncontract Library<B>\n    associate Main is Shelf<B>\n" +
                "contract Slot<X>\n    func slot(self: uniq/Self) -> uniq{self}/X\ncontract Town<B>\n    associate North is Library<B>\n    associate South is Library<B>\n" +
                "    associate Cart is Slot<Self.(Town<B>).South.(Library<B>).Main.(Shelf<B>).Place>\ncontract Land<B>\n    associate Capital is Town<B>\ncontract Show<B>\n    associate Day{origin a} is Town<B>\n" +
                $"func lend<{slots}, B>(w: uniq/{place}, v: B)\n    {side}.(Library<@>).Main.(Shelf<@>).Clerk.put({at}, v@move)\n".Replace("@>", "B>", StringComparison.Ordinal) +
                $"func late<{slots}> {{origin c}} (y: uniq{{c}}/Array<i32>, o: ref{{c}}/i32, w: uniq/{place})\n    {side}.(Library<@>).Main.(Shelf<@>).Place is ref{{c}}/i32\n    lend<{types}, ref{{c}}/i32>(w, {book})\n".Replace("@>", "ref{c}/i32>", StringComparison.Ordinal) +
                $"    y@follow = [8, 9]\n    let n = {at}@follow@follow\npublic func main() => ()\n";
    }

    // SPEC 8.5.3, 8.5.4, 15.6.4: a law of a family holds at each application of it, so what it hands counts at every one that something names, whatever part of the law speaks of it: a
    // Loan that such a callable may put into `k` lives while `k` does. `office`, `desk`: what the two Contracts state; `named`: what `late` says of the slot's Type.
    [Theory]
    [InlineData("associate View{origin a} is Desk<B>", "associate Tag|associate Hand is Out<Self.(Desk<B>).Tag, B>", "K", "T.(Office<@>).View{static}.(Desk<@>).Tag is K", "T.(Office<@>).View{static}.(Desk<@>).Hand.put(k, v@move)", "T.(Office<@>).View{static}.(Desk<@>).Tag")] // the slot's Type, by an identity
    [InlineData("associate View{origin a} is Desk<B>", "associate Tag|associate Top is Box|associate Drawer is Box|Self.(Desk<B>).Drawer.(Box).Hand is Out<Self.(Desk<B>).Tag, B>", "T.(Office<@>).View{static}.(Desk<@>).Tag", "", "T.(Office<@>).View{static}.(Desk<@>).Drawer.(Box).Hand.put(k, v@move)", "T.(Office<@>).View{static}.(Desk<@>).Tag")] // below a second projection, whose sibling comes first
    [InlineData("associate View{origin a} is Desk<B>", "associate Top is Slot<B>|associate Drawer is Slot<B>", "K", "T.(Office<@>).View{static}.(Desk<@>).Drawer.(Slot<@>).Tag is K", "T.(Office<@>).View{static}.(Desk<@>).Drawer.(Slot<@>).Hand.put(k, v@move)", "T.(Office<@>).View{static}.(Desk<@>).Drawer.(Slot<@>).Tag")] // two of one kind, the second named at its application
    [InlineData("associate Tag{origin a}|associate Hand{origin a} is Out<Self.(Office<B>).Tag{a}, B>", "", "T.(Office<@>).Tag{static}", "", "T.(Office<@>).Hand{static}.put(k, v@move)", "T.(Office<@>).Tag{static}")] // the law's argument
    [InlineData("associate Tag{origin a}|associate Hand{origin a} is Out<Self.(Office<B>).Tag{a}, B>", "", "K", "T.(Office<@>).Tag{static} is K", "T.(Office<@>).Hand{static}.put(k, v@move)", "T.(Office<@>).Tag{static}")] // the law's argument, by an identity
    [InlineData("associate Tag{origin a}|associate Hand{origin a, origin b} is Out<Self.(Office<B>).Tag{b}, B>", "", "T.(Office<@>).Tag{static}", "", "T.(Office<@>).Hand{t, static}.put(k, v@move)", "T.(Office<@>).Tag{static}")] // one of two parameters
    [InlineData("associate Tag{origin a}|associate Hand{origin a, origin b} is Out<Self.(Office<B>).Tag{a and b}, B>", "", "T.(Office<@>).Tag{static}", "", "T.(Office<@>).Hand{static, static}.put(k, v@move)", "T.(Office<@>).Tag{static}")] // a meet of two parameters
    [InlineData("associate Cup{origin a}|associate Tap{origin a} is Pours<Self.(Office<B>).Cup{a}, B>|associate Hand{origin a} is Out<B, Self.(Office<B>).Cup{a}>", "", "B", "", "let c = T.(Office<@>).Tap{static}.pour(v@move)|T.(Office<@>).Hand{static}.put(k, c@move)", "")] // two laws that meet at an application which nothing names
    public void ALawIsReadAtEachApplicationThatSomethingNames(string office, string desk, string slot, string clause, string put, string named)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = [8, 9]", Records(LendsByALaw(office, desk, slot, clause, put, named, "y@follow[0]@ref")));
        Assert.Equal(string.Empty, Records(LendsByALaw(office, desk, slot, clause, put, named, "first")));
    }

    // SPEC 15.6.4 ("itself or in a value that holds it"), 8.5.3 (PLAN G4167, G4134): a law counts at each application that a declared Type of the contract stores, at any depth: `word` is given a
    // step that holds a rule from a line to a word of it, so its result may be of the line. A rule at the line's Origin alone relates it with no word, nor does a Type that only knows the family.
    [Theory]
    [InlineData("struct Step@|    public let r: T.R{i, o}")]
    [InlineData("struct Step@|    public let r: (i32, Option<T.R{i, o}>)")]
    [InlineData("struct Cell<V>|    public let v: V|struct Step@|    public let r: Cell<T.R{i, o}>")]
    [InlineData("enum Step@|    By(i32, T.R{i, o})|    Not")]
    [InlineData("struct Inner@|    public let r: T.R{i, o}|struct Step@|    public let s: Inner<T>{i: i, o: o}")]
    [InlineData("struct Inner@|    public let r: T.R{i, o}|struct Step@|    public let s: Array<obj/Inner<T>{i: i, o: o}>")]
    [InlineData("open struct Inner@|    public let r: T.R{i, o}|struct Step<T is Rules> {origin i, origin o}: Inner<T>{i: i, o: o}|    public let n: i32")]
    [InlineData("struct Step@|    public let r: T.R{i, o}|    public let next: Option<obj/Step<T>{i: i, o: o}>")]
    [InlineData(
        "contract Make<V>|    func make(self: ref/Self) -> V|contract Makers: Rules|    associate M{origin i, origin o} is Make<Inner<Self>{i: i, o: o}>|" +
        "struct Inner@|    public let r: T.R{i, o}|struct Step<T is Makers> {origin i, origin o}|    public let m: T.M{i, o}",
        "ComparisonLoanConflict_Kd line@follow = [8, 9]",
        "Makers")] // what the law's value gives stores the rule
    [InlineData("struct Step@|    public let r: T.R{i, i}|    public let o: ref{o}/i32", "")]
    [InlineData("struct Inner@|    public let r: T.R{i, o}|struct Step@|    public let s: Inner<T>{i: i, o: i}|    public let o: ref{o}/i32", "")]
    [InlineData("struct Step@|    public let r: ref{i}/T.Mark|    public let o: ref{o}/i32", "")]
    public void ALawIsReadAtEachApplicationThatADeclaredTypeStores(string step, string records = "ComparisonLoanConflict_Kd line@follow = [8, 9]", string knows = "Rules")
    {
        const string Write = "    line@follow = [8, 9]\n", Read = "    let n = r@follow\n";
        Assert.Equal(records, Records(Taken(Write + Read)));
        Assert.Equal(string.Empty, Records(Taken(Read + Write)));

        string Taken(string end)
            => "contract Rule<A, B>\n    func apply(self: ref/Self, a: A) -> B\ncontract Rules\n    associate Mark\n    associate R{origin i, origin o} is Rule<ref{i}/Array<i32>, ref{o}/i32>\n" +
                $"{step.Replace("@", "<T is Rules> {origin i, origin o}", StringComparison.Ordinal).Replace('|', '\n')}\n" +
                $"func word<T is {knows}> {{origin i}} (s: ref/Step<T>{{i: i}}, line: ref{{i}}/Array<i32>) -> ref{{s.o}}/i32\n    $abort(\"x\")\n" +
                $"func late<T is {knows}> {{origin i}} (s: ref/Step<T>{{i: i}}, line: uniq{{i}}/Array<i32>)\n    let r = word(s, line@follow@ref)\n{end}public func main() => ()\n";
    }

    // SPEC 8.2.3 (Equivalents), 15.6.4 (PLAN G4179): the Contract makes the part of a holder that is written `F.Place{o}` a rule from a number to an `E`, so the body of `give` may call it, wherever
    // the part stands, and what the call gives, or what the rule writes into `out`, may be the number: that is written once `out` has ended. A part written as the rule itself answers alike.
    [Theory]
    [InlineData("struct Shelf$|    public let at: %|    public init(at: %) => self.at = at@move", "Shelf<E, Fam<E>>.init(r@move)", "s.at.rate#")]
    [InlineData("enum Shelf$|    One(%)", ".One(r@move)", "match s|        .One(let x) => x.rate#")]
    [InlineData("open struct Box<T>|    public let at: T|    public init(at: T) => self.at = at@move|struct Shelf<E, F is Kid<E>> {origin o}: Box<%>|    public init(at: %) : base(at@move) => ()", "Shelf<E, Fam<E>>.init(r@move)", "s.at.rate#")]
    [InlineData("enum Shelf$|    One((%, i32))", ".One((r@move, 3))", "match s|        .One((let x, let n)) => x.rate#")]
    [InlineData("enum Inner$|    Two(%)|enum Shelf$|    One(Inner<E, F>{o})", ".One(.Two(r@move))", "match s|        .One(let y) => match y|            .Two(let x) => x.rate#")]
    [InlineData("enum Shelf$|    One(ref{o}/%)", ".One(r)", "match s|        .One(let x) => x.rate#")]
    [InlineData("enum Shelf$|    One(Option<%>)", ".One(.Some(r@move))", "match s|        .One(let y) => match y|            .Some(let x) => x.rate#|            .None => $abort(\"x\")")]
    public void AStoredPartIsWhatTheBodyKnowsOfIt(string holder, string make, string call)
    {
        foreach (var part in new[] { "F.(Grp<E>).Place{o}", "Rate<E>{o}" })
        {
            var shelf = holder.Replace("$", "<E, F is Kid<E>> {origin o}", StringComparison.Ordinal).Replace("%", part, StringComparison.Ordinal);
            Lends(false, shelf, make, $"func give<E, F is Kid<E>> {{origin u}} (s: ref/Shelf<E, F>{{u}}, q: ref{{u}}/i32) -> E|    return {call.Replace("#", "(q)", StringComparison.Ordinal)}|", "give(s@ref, @)");
            Lends(true, shelf, make, $"func give<E, F is Kid<E>> {{origin u}} (s: ref/Shelf<E, F>{{u}}, w: uniq/E, q: ref{{u}}/i32) -> ()|    {call.Replace("#", "(w, q)", StringComparison.Ordinal)}|", "give(s@ref, @)");
        }
    }

    // SPEC 15.6.4 (PLAN G4179), as above, by the way in which the body gets the holder: its own method, a requirement of a Contract, a Closure; and by where the body knows the part from: its own
    // premise at the Origin, or that of the holder too.
    [Theory]
    [InlineData("Kid<E>> {origin o}|    One(%)|    public func ask(self: ref/Self, q: ref{o}/i32) -> E|        return match self|            .One(let x) => x.rate(q)", "", "s.ask(@)")]
    [InlineData("Kid<E>> {origin o}|    One(%)", "contract Runner<E, F is Kid<E>>|    func take {origin u} (self: ref/Self, s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E|struct Go<E, F is Kid<E>>|    Self is Runner<E, F>|    public init() => ()|    public func take {origin u} (self: ref/Self, s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E => match s|        .One(let x) => x.rate(q)|func going<E, F is Kid<E>>(s: ref/Shelf<E, F>) -> Go<E, F>|    return Go<E, F>.init()|func on<X is Runner<E, F>, E, F is Kid<E>> {origin u} (x: ref/X, s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E|    return x.take(s, q)|", "on(going(s@ref)@ref, s@ref, @)")]
    [InlineData("Kid<E>> {origin o}|    One(%)", "func give<E, F is Kid<E>> {origin u} (s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E|    let ask = func [s] (z: ref{u}/i32) -> E => match s|        .One(let x) => x.rate(z)|    return ask(q)|", "give(s@ref, @)")]
    [InlineData("Grp<E>> {origin o}|    F.(Grp<E>).Place{o} is Rate<E>{o}|    One(%)", "func give<E, F is Grp<E>> {origin u} (s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E|    F.(Grp<E>).Place{u} is Rate<E>{u}|    return match s|        .One(let x) => x.rate(q)|", "give(s@ref, @)")]
    [InlineData("Grp<E>> {origin o}|    One(%)", "func give<E, F is Grp<E>> {origin u} (s: ref/Shelf<E, F>{u}, q: ref{u}/i32) -> E|    F.(Grp<E>).Place{u} is Rate<E>{u}|    return match s|        .One(let x) => x.rate(q)|", "give(s@ref, @)")]
    public void AStoredPartIsWhatTheBodyKnowsOfItOnEachWay(string holder, string given, string call)
        => Lends(false, "enum Shelf<E, F is " + holder.Replace("%", "F.(Grp<E>).Place{o}", StringComparison.Ordinal), ".One(r@move)", given, call);

    // SPEC 8.5.4: a law whose family has a formation condition (`for`) hands nothing at an application that the premises do not form, for no body can name it.
    // Refused since Q-1982, whatever the law: T and B are given together in `T is Office<B>`, and the slot that `write` is given is a `T.(Office<B>).Tag{static}` (SPEC 15.6.4; a known price).
    [Theory]
    [InlineData("", "return", "", "ComparisonLoanConflict_Kd y@follow = [8, 9]")]
    [InlineData("T.(Office<@>).Mark is Owned", "T.(Office<@>).Hand{static}.put(k, v@move)", "T.(Office<@>).Mark is Owned\n    ", "ComparisonLoanConflict_Kd y@follow = [8, 9]")]
    public void ALawHandsNothingAtAnApplicationThatCannotBeFormed(string clause, string put, string given, string records)
        => Assert.Equal(
            records,
            Records(LendsByALaw(
                "associate Mark|associate Tag{origin a}|associate Hand{origin a} is Out<Self.(Office<B>).Tag{a}, B> for ref{a}/Self.(Office<B>).Mark", string.Empty, "T.(Office<@>).Tag{static}", clause, put, given + "T.(Office<@>).Tag{static}", "y@follow[0]@ref")));

    // SPEC 8.5.3, 8.5.4: a family of two Origins that the parts of another family mirror. Its laws are read at some 600 applications, each once, whatever a law calls its parameters: matched
    // again under each of their names, they passed the bound, and the call of `straight`, which gives the second of two numbers, was a limit.
    [Theory]
    [InlineData("    let n = r@follow\n    y = 8\n", "")]
    [InlineData("    y = 8\n    let n = r@follow\n", "ComparisonLoanConflict_Kd y = 8")]
    public void AMirroredFamilyBelowAFamilyStaysWithinTheBound(string end, string records)
        => Assert.Equal(records, Records(
            "contract Picker\n    associate Out{origin a, origin b}\n    func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> Self.(Picker).Out{x, y}\n" +
            "contract Mirror<U is Picker>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Picker).Out{p, o}\n" +
            "contract Holder\n    associate Part{origin q} is Picker\n    func part(self: ref/Self, x: ref/i32) -> Self.(Holder).Part{x}\n" +
            "contract Straight<U is Holder>: Picker\n    associate Picker.Out{origin o, origin p} is U.(Holder).Part{o}.(Picker).Out{o, p}\n" +
            "contract Mirrored<X is Picker>: Holder\n    associate Holder.Part{_} is Mirror<X>\n" +
            "func straight<T is Straight<U>, U is Mirrored<X>, X>(t: ref/T, x: ref/i32, y: ref/i32) -> X.(Picker).Out{y, x}\n    let r = t.pick(x, y)\n    return r@move\n" +
            "struct First\n    Self is Picker\n    associate Picker.Out{origin o, _} is ref{o}/i32\n    public init() => ()\n" +
            "    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\n" +
            "struct Last\n    Self is Mirror<First>\n    associate Picker.Out{_, origin p} is ref{p}/i32\n    public init() => ()\n" +
            "    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{y}/i32 => y\n" +
            "struct Hall\n    Self is Mirrored<First>\n    associate Holder.Part{_} is Last\n    public init() => ()\n    public func part(self: ref/Self, x: ref/i32) -> Last => Last.init()\n" +
            "struct Plain\n    Self is Straight<Hall>\n    associate Picker.Out{_, origin p} is ref{p}/i32\n    public init() => ()\n" +
            "    public func pick(self: ref/Self, x: ref/i32, y: ref/i32) -> ref{y}/i32 => y\n" +
            $"public func main() -> ()\n    var y: i32 = 7\n    let x: i32 = 3\n    let r = straight<Plain, Hall, First>(Plain.init()@ref, x@ref, y@ref)\n{end}"));

    // A Loan that `write` is given with `value` and may put into `k` by a law of Office or Desk, whose own statements are `office` and `desk`; `late` says that `named` is the slot's Type.
    // A number is lent to `call`, `@` in it, whose holder `shelf` keeps a rule from a number to an `E`, made by `make`; `writes`: the rule puts what it gives into its first argument. What the call
    // gives or writes is read after the number is written, and before.
    private static void Lends(bool writes, string shelf, string make, string given, string call)
    {
        const string Write = "    n = 9\n", Read = "    let end = out@follow\n";
        Assert.Equal("ComparisonLoanConflict_Kd n = 9", Records(Lent(Write + Read)));
        Assert.Equal(string.Empty, Records(Lent(Read + Write)));

        string Lent(string end)
        {
            var (rule, into) = (writes ? "(uniq/E, ref{o}/i32) -> ()" : "(ref{o}/i32) -> E", writes ? "out@uniq, n@ref" : "n@ref");
            return $"struct Rate<E> {{origin o}}\n    public let rate: {rule}\n    public init(rate: {rule}) => self.rate = rate@move\n" +
                "contract Grp<E>\n    associate Place{origin o}\ncontract Kid<E>: Grp<E>\n    associate Grp<E>.Place{origin o} is Rate<E>{o}\n" +
                "struct Fam<T>\n    Self is Kid<T>\n    associate Grp<T>.Place{origin o} is Rate<T>{o}\n    let one: T\n" + $"{shelf}|{given}".Replace('|', '\n') +
                $"func make<E>{(make == ".One(r)" ? " {origin o} (r: ref{o}/Rate<E>{o}) -> Shelf<E, Fam<E>>{o}" : "(r: Rate<E>) -> Shelf<E, Fam<E>>{r.o}")} => {make}\n" +
                (writes ? "func same {origin c} (w: uniq/ref{c}/i32, r: ref{c}/i32) -> () => w@follow = r\n" : "func same(r: ref/i32) -> ref{r}/i32 => r\n") +
                $"public func main()\n    let f = same\n    var n: i32 = 5\n    let r = Rate.init(f)\n    let s = make({(make == ".One(r)" ? "r@ref" : "r@move")})\n" +
                (writes ? "    let long: i32 = 7\n    var out: ref/i32 = long@ref\n    " : "    let out = ") + call.Replace("@)", into + ")", StringComparison.Ordinal) + "\n" + end;
        }
    }

    private static string LendsByALaw(string office, string desk, string slot, string clause, string put, string named, string value)
    {
        var (own, given) = slot == "K" ? (", K", ", ref{c}/i32") : (string.Empty, string.Empty);
        return "contract Out<A, B>\n    func put(k: uniq/A, v: B) -> ()\ncontract Pours<A, B>\n    func pour(v: B) -> A\ncontract Box\n    associate Hand\n" +
            $"contract Slot<B>\n    associate Tag\n    associate Hand is Out<Self.(Slot<B>).Tag, B>\ncontract Desk<B>\n{Lines(desk, 4, "a")}contract Office<B>\n{Lines(office, 4, "a")}" +
            $"func write<T is Office<B>{own}, B>(t: ref/T, k: uniq/{slot}, v: B) -> ()\n{Lines(clause, 4, "a")}{Lines(put, 4, "a")}".Replace("@>", "B>", StringComparison.Ordinal) +
            "func late<T is Office<ref{c}/i32>> {origin c} (t: ref/T, first: ref{c}/i32, y: uniq{c}/Array<i32>) -> i32\n" +
            (named.Length == 0 ? string.Empty : $"    {named.Replace("@>", "ref{c}/i32>", StringComparison.Ordinal)} is ref{{c}}/i32\n") +
            $"    var k = first\n    write<T{given}, ref{{c}}/i32>(t, k@uniq, {value})\n    y@follow = [8, 9]\n    return k@follow\npublic func main() => ()\n";
    }

    // The lines of `text`, parted by `|`, `indent` deep, with a Borrow at `origin` for @R.
    private static string Lines(string text, int indent, string origin)
        => string.Concat(text.Replace("@R", $"ref{{{origin}}}/i32", StringComparison.Ordinal).Split('|').Select(x => $"{new string(' ', indent)}{x}\n"));

    // Each of `clauses`, parted by `|`, where it stands: on its slot of `names`, or, about a projection, as a line of the body, `indent` deep.
    private static (string Slots, string Body) Placed(string names, string clauses, int indent)
    {
        var (slots, stated) = (names.Split(", "), clauses.Split('|', StringSplitOptions.RemoveEmptyEntries));
        var own = slots.Select(x => string.Join(" and ", stated.Where(y => y.StartsWith($"{x} is ", StringComparison.Ordinal)).Select((y, i) => i == 0 ? y : y[(x.Length + 4)..]).DefaultIfEmpty(x)));
        return (string.Join(", ", own), string.Concat(stated.Where(x => !slots.Any(y => x.StartsWith($"{y} is ", StringComparison.Ordinal))).Select(x => $"{new string(' ', indent)}{x}\n")));
    }

    // A call by `use` of a requirement of Give<E, D, W> at a Loan of m, a write to m and then `read`; `feed`: a function that may hand it on.
    private static string AsksARequirement(string requirement, string feed, string clauses, string use, string read)
    {
        var ((slots, body), at) = (Asked("X, W, S, T", clauses), requirement.StartsWith("W is ", StringComparison.Ordinal) ? requirement.IndexOf('|', StringComparison.Ordinal) : -1);
        return "contract Src\n    associate Item\ncontract Num\n    func num(self: ref/Self) -> i32\ncontract Take<V>\n    func take(self: uniq/Self, x: V)\ncontract Ci<X>: Src\n    func ci(x: Self.(Src).Item) -> X\n" +
            $"contract Cv<A, B>\n    func cv(x: A, q: B) -> B\ncontract Cx<A, B>: Cv<A, B>\ncontract Cc<A, B>\n    func cc(x: A, q: B) -> B\n        B is Copy\ncontract Cn<A, B>\n    func cn(x: i32, q: B) -> B\ncontract Give<E, D, {(at < 0 ? "W" : requirement[..at])}>\n{Lines(requirement[(at + 1)..], 4, "u")}{feed}" +
            Lines($"func mid<{slots}> {{origin b}} (x: X, m: uniq/Array<i32>, k: @R, o: ref/i32, s: S, t: T, w: Option<W>, f: (@R) -> @R, h: (i32) -> @R)", 0, "b") +
            $"{body}    let e: ref{{m}}/Array<i32> = m@follow@ref\n{Lines(use, 4, "b")}    m@follow = [1, 2, 3, 4]\n    {read}\npublic func main() => ()\n";
    }

    // The caller's slots and the lines of its body by `clauses`, X's among them or added.
    private static (string Slots, string Body) Asked(string names, string clauses)
        => Placed(names, (clauses.Contains("X is", StringComparison.Ordinal) ? clauses : $"{clauses}|X is Give<ref{{m}}/Array<i32>, @R, W>").Replace("@R", "ref{b}/i32", StringComparison.Ordinal), 4);

    // Contracts that give an associated Type of `last` two steps on, by B and by C.
    private static string Associates(string last)
        => "contract Of<X>\n    func put(self: uniq/Self, x: X)\ncontract Rule<X>\n    func ok(self: ref/Self, x: ref/X) -> bool\ncontract Mv<X, Y>\n    func mv(r: uniq/Y, x: X)\ncontract Mr<X, Y>\n    func mr(r: ref/Y, x: X)\n" +
            $"contract H1<X, Y>\n    associate A is {last}\ncontract H2<X, Y>\n    associate B is H1<X, Y>\n    associate C is H1<X, Y>\n";

    // `run` asks `E is P<X, Y>`, or `asked`, at a `given` of `subject`, and takes and gives at X and Y by `parameters` what `arguments` hand it: x, which is read after n, that y or X borrows from, is written.
    private static string Scoped(string subject, string given, string origins, string parameters, string arguments, string asked = "P<X, Y>")
        => Records(
            "contract P<X, Y>\n    associate W\ncontract Mix<A, B>\n    associate V\nstruct M {origin a, origin b}\n    Self is Mix<ref{a}/i32, ref{b}/i32>\n" +
            $"    associate V is Option<ref{{b}}/ref{{a}}/i32>\n    public init() => ()\n{subject}\n    associate W is i32\n" +
            $"func run<E is {asked}, X, Y>(e: ref/E, {parameters}) -> ()\n    return\n" +
            $"func go{(given.Contains("F, G", StringComparison.Ordinal) ? "<F is ref{a}/i32, G is ref{a}/i32>" : string.Empty)} {{origin a}} (e: ref/{given}, m: ref{{a}}/i32, n: uniq{{a}}/Array<i32>) -> i32\n    {origins}\n" +
            $"    var x: ref{{a}}/i32 = m\n    run(e, {arguments})\n    let r = x\n    n@follow = [1, 2]\n    return r@follow\npublic func main() => ()\n");

    // D states P by A's path under `one` and by B's under `other`; S's W relates its a to its b.
    private static string PathsOfD(string one, string other)
        => "contract Mix\n    associate W\nstruct S {origin a, origin b}\n    Self is Mix\n    associate Mix.W is Option<ref{b}/ref{a}/i32>\n" +
            "    public var v: ref{a}/i32\n    public var w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n" +
            $"contract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct D<T, K, Y, X, Z>\n    Self is A<X> when {one}\n    Self is B<Z> when {other}\n" +
            "    public var t: Option<T>\n    public var k: Option<K>\n    public var y: Y\n    public var x: X\n    public var z: Z\n    public init(t: Option<T>, k: Option<K>, y: Y, x: X, z: Z)\n" +
            "        self.t = t@move\n        self.k = k@move\n        self.y = y@move\n        self.x = x@move\n        self.z = z@move\nfunc need<E is P<i32>>(d: uniq/E) -> ()\n    return\n";

    private static string OpaqueLender(string declarations, string arguments, string use)
        => $"func see<T>(t: ref/T) -> i32 => 1\nfunc idt<T>(x: ref/T) -> ref{{x}}/T => x\n{declarations}" +
            $"func k() -> i32\n    var y: Array<i32> = [7, 8]\n    var z: Array<i32> = [1, 2]\n    var m: i32 = 1\n    let r = g({arguments})\n    {use}\npublic func main() => ()\n";

    private static string CapturedHand(string premise, string body, string first, string rest)
        => "contract Mk<V>\n    func mk(self: ref/Self, e: ref/i32) -> ref{e}/V\nstruct Tk\n    public init() => ()\nfunc eat(t: Tk) => ()\n" +
            $"func g<V is Owned, F is {premise}> {{origin w}} (f: F, z: ref{{w}}/i32, o: ref{{w}}/V, y: uniq{{w}}/i32, p: (ref/V) -> i32) -> i32\n    {body}\n    {first}\n    {rest}\npublic func main() => ()\n";
}
