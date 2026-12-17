// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a callable that a contract hands its body keeps (SPEC 15.6.4: "for calls that the callee's body may make through a
/// callable the call hands it"; PLAN G2301): what a direct call of it by its instantiated signature keeps (the owner's O-840 (A)). Each
/// row is labelled from SPEC (I invalid, V valid) before any run.</summary>
public sealed partial class MirBorrowsTest
{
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

    // H<V> stores a Closure that calls V's pick (SPEC 15.3.5, a Closure stored in a Field), and g holds H<U> under U's own premise.
    private const string StoredPick = """
        struct H<V> {z}
            V is AccOf<uniq/i32 during z>
            public let call = func [] (a: ref/V, x: (uniq/i32 during z, i32)) -> ref/i32 => a.pick(x.0@move)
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

    // An Origin-free holder of z's Loan: Hd's `u64` Field.
    private const string OriginFreeHolder = "struct Hd {a}\n    public let r: ref/i32 during a\n    public let n: u64\n    public init(r: ref/i32 during a, n: u64)\n        self.r = r\n        self.n = n\n";

    // A Type of 34 nested Tuples, past StorageBound (32), with no Origin and no Loan anywhere (deep34-v).
    private const string Deep34 = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, i32))))))))))))))))))))))))))))))))))";

    // SPEC 15.6.4, 8.2.3, 15.3.5 (PLAN G2278 (c), G2301): the callable a held callee's contract hands its body is read at the instance that
    // holds it, in the calling definition's view (TyCtxt.InstanceScope): pick at V := U, whose U.(Acc).Arg g's premise makes uniq/i32
    // during w, so the result may hold x's target, and r may hold y's. `y@follow = 5` while r is used after is invalid; after r's last use
    // it is valid. The held rows (h-fldgen-i, which is m-heldgen4-i; h-fldord-i, h-nest-i, h-tup-i, h-tuph2-i, h-tfld-i and r5-g-i, whose
    // result names no Origin of x) were accepted on T2a 2f6467057, their natives reading freed memory; the own-frame rows (c-held-i, a
    // nested Item; h-loc-i, a local Closure; h-k-i, a requirement with no associated Type; c-clo-i, a Closure under its enclosing premises)
    // were accepted on T1 3b97be6ce. A requirement at a known Self (design-t 13.3: SPEC 8.6.1, 8.2.3) reads the Contract's signature through
    // the reference Self's conformance states, whose argument the premise's equals: con-req-i, get at Bag<ref/i32 during w> returning what
    // its Self holds, so j = w and r may hold y's. The handing contract also assumes the conformance's published conditions (design-t
    // 15.1: SPEC 8.6.1, 15.6.1): cnd2-i, put at S storing x in *o under the a outlives b that S's conformance publishes for its inferred W.
    [Theory]
    [InlineData(HeldPick + StoredPick + HeldG + "    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-fldgen-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let call = func [] (x: (uniq/i32 during z, i32), a: ref/V) -> ref/i32 => a.pick(x.0@move)\n    public init() => ()\n" + HeldG + "    let r = k.call((y@follow@uniq, 0), h)\n", "    ")] // h-fldord-i
    [InlineData(HeldPick + StoredPick + "struct O<U> {w}\n    U is AccOf<uniq/i32 during w>\n    public let k: H<U> during w\n    public init() => self.k = H.init()\n    public func go(self: ref/Self, h: ref/U, y: uniq/i32 during w) -> i32\n        let r = self.k.call(h, (y@follow@uniq, 0))\n", "        ")] // h-nest-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k.call, 0)\n    let r = t.0(h, (y@follow@uniq, 0))\n", "    ")] // h-tup-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k@move, 0)\n    let r = t.0.call(h, (y@follow@uniq, 0))\n", "    ")] // h-tuph2-i
    [InlineData(HeldPick + StoredPick + "struct Bx<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + HeldG + "    let b = Bx.init(f: k.call)\n    let r = b.f(h, (y@follow@uniq, 0))\n", "    ")] // h-tfld-i
    [InlineData(HeldPick + "struct One<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\nstruct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let call = func [] (a: ref/V, x: One<uniq/i32 during z>) -> ref/i32 => a.pick(x.t@move)\n    public init() => ()\n" + HeldG + "    let r = k.call(h, One.init(t: y@follow@uniq))\n", "    ")] // r5-g-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V, y: uniq/i32 during z) -> i32\n        func n(a: ref/V during p, x: uniq/i32 during z) -> ref/i32 during p => a.pick(x@move)\n        let f = n\n        let r = f(h, y@follow@uniq)\n", "        ")] // c-held-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V during d, y: uniq/i32 during z) -> i32\n        let f = func [h] (x: (uniq/i32 during z, i32)) -> ref/i32 during d => h.pick(x.0@move)\n        let r = f((y@follow@uniq, 0))\n", "        ")] // h-loc-i
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref\nstruct H<V> {z}\n    V is K<uniq/i32 during z>\n    public let call = func [] (a: ref/V, x: (uniq/i32 during z, i32)) -> ref/i32 => a.pick(x.0@move)\n    public init() => ()\nfunc g<U>(h: ref/U, y: uniq/i32 during w) -> i32\n    U is K<uniq/i32 during w>\n    let k: H<U> during w = H.init()\n    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-k-i
    [InlineData(HeldPick + "func k<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is AccOf<uniq/i32 during w>\n    let f = func [h] (e: uniq/i32 during w) -> ref/i32 during d => h.pick(e@move)\n    let r = f(y@follow@uniq)\n", "    ")] // c-clo-i
    [InlineData("contract Src<A>\n    func get(self: ref/Self) -> A\nstruct Bag<T>\n    T is Copy\n    Self is Src<T>\n    public var v: T\n    public init(v: T) => self.v = v\n    public func get(self: ref/Self) -> T => self.v\nfunc run<V>(h: ref/V, d: ref/i32 during j) -> ref/i32 during j\n    V is Src<ref/i32 during j>\n    return h.get()\nfunc g(y: uniq/i32 during v, o: ref/i32 during w) -> i32\n    origin v outlives w\n    let e: ref/i32 during w = y@follow@ref\n    let b: Bag<ref/i32 during w> = Bag.init(e)\n    let r: ref/i32 during w = run(b@ref, o)\n", "    ")] // con-req-i
    [InlineData("contract Tg<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\n    func put(self: ref/Self, o: uniq/B, x: A)\nstruct S {a, b}\n    Self is Tg<ref/i32 during a, ref/i32 during b>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func put(self: ref/Self, o: uniq/(ref/i32 during b), x: ref/i32 during a) => ()\nfunc give<V, P, Q>(h: ref/V, o: uniq/Q, x: P)\n    V is Tg<P, Q>\n    h.put(o@move, x@move)\nfunc g(s: ref/S{t}, m: ref/i32 during q, y: uniq/i32 during p) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n    var r: ref/i32 during q = m\n    give(s, r@uniq, y@follow@ref)\n", "    ")] // cnd2-i
    public void AHandedCallableKeepsWhatItsDirectCallKeeps(string head, string indent)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records($"{head}{indent}y@follow = 5\n{indent}return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}{indent}let t9 = r@follow\n{indent}y@follow = 5\n{indent}return t9\npublic func main() => ()\n"));
    }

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

    // SPEC 15.6.2, 15.6.4 (design-t 14.3): a written storage keeps its argument at one level. set may write only its rc handle and the
    // payload by value, so the T behind the payload's `uniq/T during a` keeps nothing of child (refE-v); a fresh `rc/T` that set may
    // store holds child, so *x keeps v's Loan (rcT-i, G993).
    [Theory]
    [InlineData("struct Bx<U>\n    public var item: U\nfunc f<T, E>(x: uniq/T, y: E, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, ref/E during u) -> ()) -> ()\n    T is ObjectPayload\n    return\nfunc g<T>(value: uniq/i32 during o, other: T, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(rc/Bx<uniq/T during a>) during u, ref/(uniq/i32 during o) during u) -> ()) -> ()\n    T is ObjectPayload\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 during o = v\n    f<T, uniq/i32 during o>(s@uniq, child@move, ka, ku, set@move)\n", "")] // refE-v
    [InlineData("func f<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: (uniq/(rc/T) during u, E) -> ()) -> ()\n    T is ObjectPayload\n    return\nfunc g<T>(value: uniq/i32 during o, other: T, ku: ref/i32 during u, set: (uniq/(rc/T) during u, uniq/i32 during o) -> ()) -> ()\n    T is ObjectPayload\n    var v = value@move\n    var s = other@move\n    let child: uniq/i32 during o = v\n    f<T, uniq/i32 during o>(s@uniq, child@move, ku, set@move)\n", "ComparisonLoanConflict_Kd v@follow = 5")] // rcT-i
    public void AWrittenStorageKeepsItsArgumentAtOneLevel(string head, string expected)
        => Assert.Equal(expected, Records($"{head}    v@follow = 5\npublic func main() => ()\n"));

    // SPEC 15.6 Holders ("A value read, Copied or Moved from a part carries every Loan the holder carries"), 15.6.4 (an argument's own
    // value is retained by a result or storage that can hold a value of its Type), the owner's O-364 (a) (2) (T's R2.3): `h.n`, a `u64`
    // read from h, carries z's Loan, and a handed callable whose result or written storage can hold a `u64` may keep it in `*slot` (n)
    // where the callee's premises make the Types one (`T is U`, `E is D`, inside `B<E>`), as a direct `put` does. z = 2 while n is used
    // after is invalid; without the premise it is valid (CallMayCarry's holder arm; fail-before on T's revision 1: each -i accepted).
    // Past StorageBound the holder arm asks for the record, which decides: deep34-v holds no Loan anywhere and is valid (M's C1;
    // fail-before on a8e9a16e5: OwnershipDepthLimit_Kd at f's call).
    [Theory]
    [InlineData(OriginFreeHolder + "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    T is U\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "ComparisonLoanConflict_Kd z = 2")] // h-u64rb-i
    [InlineData(OriginFreeHolder + "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, mku)\n    z = 2\n    let k = n\n", "")] // h-u64rb-v
    [InlineData(OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    E is D\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "ComparisonLoanConflict_Kd z = 2")] // h-u64tb-i
    [InlineData(OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    return\nfunc wru(s: uniq/u64, q: u64) => s@follow = q\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, h.n, wru)\n    z = 2\n    let k = n\n", "")] // h-u64tb-v
    [InlineData("struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" + OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    E is D\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => s@follow = b.item\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, B.init(h.n), wrb)\n    z = 2\n    let k = n\n", "ComparisonLoanConflict_Kd z = 2")] // h-u64s1-i
    [InlineData("struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" + OriginFreeHolder + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => s@follow = b.item\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    f(n@uniq, B.init(h.n), wrb)\n    z = 2\n    let k = n\n", "")] // h-u64s1-v
    [InlineData(OriginFreeHolder + "func put(slot: uniq/u64, y: u64) => slot@follow = y\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    put(n@uniq, h.n)\n    z = 2\n    let k = n\n", "ComparisonLoanConflict_Kd z = 2")] // h-u64dir-i
    [InlineData(OriginFreeHolder + "func put(slot: uniq/u64, y: u64) => slot@follow = y\nfunc g(m: u64)\n    var z: i32 = 1\n    var h = Hd.init(z@ref, m)\n    var n: u64 = 0\n    put(n@uniq, h.n)\n    let k = n\n    z = 2\n", "")] // h-u64dir-v
    [InlineData("func f<T, E>(slot: uniq/T, y: E, mk: (E) -> u64) -> ()\n    return\nfunc mkd(q: " + Deep34 + ") -> u64 => 0\nfunc g(d: " + Deep34 + ")\n    var n: u64 = 0\n    f(n@uniq, d@move, mkd)\n    let k = n\n", "")] // deep34-v
    public void AnOriginFreeInputCarriesItsHoldersLoansIntoAHandedCallablesStorage(string source, string expected)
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
}
