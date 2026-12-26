// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A5's effect rule (SPEC 15.6.4, 15.6.7, 16.3.3, 16.4, 22.4.3; docs/dev/DECISIONS.md R4-M92; prototype round 18's e1–e17): a
/// Call's or a Drop's effects, by A4's keys, against the live Loans on mutable static roots, in programs that are members of group State.
/// The initialization proof's paths and forms are MirBorrowsTest.Proofs'.</summary>
public sealed partial class MirBorrowsTest
{
    // The effect rule's Types and group State: statics, an initializer that writes another static (x's), destructors that read, write or
    // pass A4's Deep (Lim.run destroys a growing Nest<i32>, past the destruction walk's bound; R4-M153), and helpers that read and write
    // statics.
    private const string EffectTypes = """
        struct Counter
            public var n: i32 = 0
            public init() => ()
            public func add(self: uniq/Self, k: i32) => self.n = self.n + k
            public func bump(self: uniq/Self) => _ = State.counter.n
            public func reset(self: uniq/Self) => State.counter = Counter.init()
            public func view(self: ref/Self) -> ref/i32 during self => self.n@ref
            public func viewU(self: uniq/Self) -> uniq/i32 during self => self.n@uniq
            public func guard(self: ref/Self) -> Guard during self => Guard.init(r: self.n@ref)
            public func peek(self: ref/Self) -> Peek during self => Peek.init(r: self.n@ref)
        struct Guard {a}
            public var r: ref/i32 during a
            public init(r: ref/i32 during a) => self.r = r
            drop => State.counter = Counter.init()
        struct Peek {a}
            public var r: ref/i32 during a
            public init(r: ref/i32 during a) => self.r = r
            drop => _ = State.counter.n
        struct Watch
            public var n: i32 = 0
            public init() => ()
            drop => _ = State.watch.n
        struct XReader
            public var n: i32 = 0
            public init() => ()
            drop => _ = State.x.n
        struct W5
            public var n: i32 = 0
            public init() => ()
            drop
                _ = State.y5.n
                _ = State.w5.n
        struct Quiet
            public var n: i32 = 0
            public init() => ()
            drop => ()
        struct Limited
            public var n: i32 = 0
            public init() => ()
            drop => Lim.run()
        group Lim
            public func run() => _ = Nest<i32>.init(value: 1)
        group State
            public var counter: Counter = Counter.init()
            public let limits: Counter = Counter.init()
            public var x: Counter = State.makeX()
            public var log: Counter = Counter.init()
            public var d: Counter = State.makeD()
            public var x2: Counter = State.makeX2()
            public let lim2: Counter = State.makeL()
            public let y5: Counter = State.makeY5()
            public var w5: W5 = W5.init()
            public var pair: (i32, i32) = (1, 2)
            public var watch: Watch = Watch.init()
            public var quiet: Quiet = Quiet.init()
            public var limited: Limited = Limited.init()
            public var action: () -> () = func [] () => ()
            public var list: Array<i32> = []
            public var refs: Array<ref/i32> = []
            public var count: i32 = 0
            public func makeX() -> Counter
                log = Counter.init()
                return Counter.init()
            public func makeD() -> Counter
                log = Counter.init()
                return Counter.init()
            public func makeX2() -> Counter
                _ = d.n
                return Counter.init()
            public func makeL() -> Counter
                log = Counter.init()
                return Counter.init()
            public func makeY5() -> Counter
                let f: () -> () = func [] () => ()
                return Counter.init()
            public func both3(g: () -> ())
                _ = useLim()
                g()
            public func bumpPair() => State.pair = (3, 4)
            public func readPair() -> i32 => State.pair.1
            public func useX() -> i32 => State.x.n
            public func useLim() -> i32 => State.lim2.n
            public func writeLog() => State.log = Counter.init()
            public func inspect<T>(value: ref/T) => ()
            public func reads() -> i32 => State.counter.n
            public func writes() -> i32
                State.counter = Counter.init()
                return 1
            public func sink<T>(value: T) -> i32 => 1
            public func takes(value: ref/i32) => State.count = 1
            public func clears() => State.list = []
            public func length() -> isize => list.length

        """;

    // SPEC 15.6.4, 15.6.7 (R1, W6, A6 row 1; R4-M92): a Call's effects meet the live Loans on mutable static roots: a write key or an unknown
    // effect any Loan (e3, e6, e11, adapted, forWriter, e15), a read key a unique one only (e2, e7, forReader); a reservation the call
    // activates is unique at its effects (e4, e5), a Loan in a reservation it does not activate is CallReservationConflict_Kd (e1, e3, e15),
    // an activation's conflict and an effect conflict on one Loan are two problems (e4c); Loans on immutable statics (e11b) and dead ones
    // (e14) are never met; a compound assignment reserves its target with no Borrow (e1's writeback). A Loan taken after a generic loop,
    // whose iterator's store the per-part guard decides (e17), and one a default's copy keeps (copied) are met alike.
    [Fact]
    public void ACallsEffectsMeetTheLiveStaticLoans()
        => Assert.Equal(
            [
                "e1: g() CallReservationConflict_Kd", "e3: writes() CallReservationConflict_Kd", "e4: counter.bump()",
                "e4c: counter.reset() CallActivationConflict_Kd", "e4c: counter.reset()", "e6: let g = counter.guard()", "e11: g()",
                "adapted: takes(count)", "forWriter: clears()", "e15: sink(x@move) CallReservationConflict_Kd", "e17: g()", "copied: g()",
            ],
            Effects(
                """
                    public func e1(g: () -> i32) => counter.add(g())
                    public func e1Writeback(g: () -> i32) => State.count += g()
                    public func e2() => counter.add(reads())
                    public func e3() => counter.add(writes())
                    public func e4() => counter.bump()
                    public func e5() => counter.add(1)
                    public func e4c()
                        let c = counter.view()
                        counter.reset()
                        inspect(c)
                    public func e6()
                        let g = counter.guard()
                        inspect(g)
                    public func e7()
                        let p = counter.peek()
                        inspect(p)
                    public func e11(g: () -> ())
                        let c = counter.view()
                        let l = limits.view()
                        g()
                        inspect(c)
                        inspect(l)
                    public func e11b(g: () -> ())
                        let l = limits.view()
                        g()
                        inspect(l)
                    public func e14(g: () -> ())
                        let c = counter.view()
                        inspect(c)
                        g()
                    public func adapted() => takes(count)
                    public func forWriter()
                        for v in list.slice()
                            clears()
                    public func forReader()
                        for v in list.slice()
                            _ = length()
                    public func e15<T>(x: T) => counter.add(sink(x@move))
                    public func e15b<T>(x: T)
                        T is Copy
                        counter.add(sink(x))
                    public func e17<T>(a: T, g: () -> ())
                        T is Copy
                        var xs: Array<T> = []
                        xs.append(a)
                        for e in xs
                            _ = e
                        let c = counter.view()
                        g()
                        inspect(c)
                    public func same(x: ref/i32 during a, y: ref/i32 during a = x) -> ref/i32 during a => y
                    public func copied(g: () -> ())
                        let r = same(counter.view())
                        g()
                        inspect(r)

                """));

    // SPEC 15.6.2, 15.6.4, 15.6.7: a mutable static's Loan meets the body's own accesses as a local's does, by the static's qualified and bare
    // name (update), whatever forms it (written, an expected Type, a Case payload, a case adaptation, a Closure's own Borrow of `storage`),
    // each beside the valid twin that ends the Loan first or touches another static: a write, across a `defer`, on a loop's second turn, a
    // read under an exclusive one, exchange, one call's two inputs, an argument that writes a reserved static, and a call of an unknown
    // function beside a kept Borrow (callback).
    [Theory]
    [InlineData("write-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    G.n = 5\n    use(r)\n", "10:5")]
    [InlineData("write-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    use(r)\n    G.n = 5\n", "")]
    [InlineData("update-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\n    public func f()\n        let r = n@ref\n        n += 1\n        m = r@follow\n", "10:9 PlacementActivationConflict_Kd")]
    [InlineData("update-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\n    public func f()\n        let r = n@ref\n        m += r@follow\n        n += 1\n", "")]
    [InlineData("defer-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    defer => use(r)\n    G.n = 5\n", "11:5")]
    [InlineData("defer-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    defer => use(r)\n    G.m = 5\n", "")]
    [InlineData("turn-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f(b: bool)\n    var r = G.m@ref\n    while b\n        use(r)\n        r = G.n@ref\n        G.n = 5\n", "13:9")]
    [InlineData("turn-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f(b: bool)\n    var r = G.m@ref\n    while b\n        r = G.n@ref\n        use(r)\n        G.n = 5\n", "")]
    [InlineData("uniq-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f() -> i32\n    let r = G.n@uniq\n    let v = G.n\n    r@follow = v\n    return v\n", "10:13")]
    [InlineData("uniq-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f() -> i32\n    let v = G.n\n    let r = G.n@uniq\n    r@follow = v\n    return G.n\n", "")]
    [InlineData("exchange-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    _ = Kimi.Intrinsics.exchange(G.n@uniq, with: 2)\n    use(r)\n", "10:9 CallActivationConflict_Kd")]
    [InlineData("exchange-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r = G.n@ref\n    use(r)\n    _ = Kimi.Intrinsics.exchange(G.n@uniq, with: 2)\n", "")]
    [InlineData("inputs-i", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc both(t: uniq/i32, v: ref/i32) => t@follow = v@follow\nfunc f() => both(G.n@uniq, G.n@ref)\n", "8:13 CallActivationConflict_Kd")]
    [InlineData("inputs-v", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc both(t: uniq/i32, v: ref/i32) => t@follow = v@follow\nfunc f() => both(G.n@uniq, G.m@ref)\n", "")]
    [InlineData("reserved-i", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc set(t: uniq/i32, v: i32) => t@follow = v\nfunc f() => set(G.n@uniq, G.next())\n", "8:27 CallReservationConflict_Kd")]
    [InlineData("reserved-v", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc set(t: uniq/i32, v: i32) => t@follow = v\nfunc f() => set(G.m@uniq, G.next())\n", "")]
    [InlineData("expected-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r: ref/i32 = G.n\n    G.n = 5\n    use(r)\n", "10:5")]
    [InlineData("expected-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r: ref/i32 = G.n\n    use(r)\n    G.n = 5\n", "")]
    [InlineData("case-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r: Option<ref/i32> = .Some(G.n)\n    G.n = 5\n    use(r)\n", "10:5")]
    [InlineData("case-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f()\n    let r: Option<ref/i32> = .Some(G.n)\n    use(r)\n    G.n = 5\n", "")]
    [InlineData("adaptation-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f<s/T>(a: s/T)\n    s is ref\n    let r = G.n@s\n    G.n = 5\n    _ = r@follow@copy\n", "11:5")]
    [InlineData("adaptation-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc f<s/T>(a: s/T)\n    s is ref\n    let r = G.n@s\n    _ = r@follow@copy\n    G.n = 5\n", "")]
    [InlineData("callback-i", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc run(r: ref/i32, g: () -> i32) -> i32 => g() + r@follow\nfunc f() -> i32 => run(G.n@ref, func [] () => 1)\n", "8:20")]
    [InlineData("callback-v", "group G\n    public var n: i32 = 1\n    public var m: i32 = 2\n    public func next() -> i32\n        G.n = 9\n        return 3\nfunc run(r: ref/i32, k: i32) -> i32 => k + r@follow\nfunc f() -> i32 => run(G.n@ref, 1)\n", "")]
    [InlineData("storage-i", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n        get() -> i32\n            let g = func () -> i32\n                let r = storage@ref\n                storage = 2\n                return r@follow\n            return g()\n", "7:17")]
    [InlineData("storage-v", "func use<T>(value: ref/T) => ()\ngroup G\n    public var n: i32 = 1\n        get() -> i32\n            let g = func () -> i32\n                let r = storage@ref\n                return r@follow\n            return g()\n", "")]
    public void AMutableStaticsLoanMeetsTheBodysAccesses(string form, string source, string records)
        => Assert.Equal((form, records), (form, Cells(source + "public func main() => ()\n")));

    // SPEC 16.4 with 16.3.1, 16.3.3 (R3) and 15.6.4: destroying a mutable static's old value holds an exclusive Loan on it until it
    // completes, so its own effects on that static conflict, a read (e8) or an erased destruction's unknown effects (e9), at the
    // assignment's Drop, with no Loan issued; a quiet destructor does not (e8b), and one past A4's Deep is the depth limit (e8c; the owner's
    // 「G272: (1)」, R4-M153).
    // Exchange is the way out, its Loan on the static ending at the call (e9b, and e9w, whose old value's destructor reads the static); an
    // erased destruction of a local meets every live mutable-static Loan (e9s). Fail-before: e8, e8c and e9.
    [Fact]
    public void ADestructionMeetsItsOwnStaticAndTheLiveStaticLoans()
        => Assert.Equal(
            [
                "e8: watch = Watch.init()", "e8c: limited = Limited.init() OwnershipDepthLimit_Kd", "e9: action = func []() => ()",
                "e9s: local = func []() => ()",
            ],
            Effects(
                """
                    public func e8() => watch = Watch.init()
                    public func e8b() => quiet = Quiet.init()
                    public func e8c() => limited = Limited.init()
                    public func e9() => action = func [] () => ()
                    public func e9b() => _ = Kimi.Intrinsics.exchange(action@uniq, with: func [] () => ())
                    public func e9w() => _ = Kimi.Intrinsics.exchange(watch@uniq, with: Watch.init())
                    public func e9s(g: () -> ())
                        var local: () -> () = g@move
                        let c = counter.view()
                        local = func [] () => ()
                        inspect(c)

                """));

    // SPEC 15.6.4, 22.4.3 (R4, PD12 (ii); R4-M92, Z7, O-456 (a)): a staticEnsure runs its static's initializer, whose effects meet the live
    // Loans unless every path to it passes a Borrow of the ensured static's slot (e10a; e10b and e10f, with none or on one path only, are
    // the error; e10c meets nothing), whatever is live there: the Borrow's Loan has ended (e10g), its holder is reassigned (e10h, e10j), a
    // Borrow stands on each arm (e10i). A static of a generic container is proved by its slot (PLAN Q-1616): e10e and e10gc pass a Borrow of
    // x's own slot; e10d and e10dd borrow another key's and e10fc's Borrow is on one path only, the error. Fail-before (Z7's reading of a
    // static with several slots, R4-M92): e10e, e10d and e10fc the located Unsupported_Kd, e10gc the error.
    [Fact]
    public void AnEnsuresInitializerMeetsTheLiveLoansUnlessABorrowProvesIt()
    {
        const string Cache = """
                struct Cache<T>
                    public group S
                        public var x: Counter = S.makeX()
                        public var log: Counter = Counter.init()
                        public func makeX() -> Counter
                            log = Counter.init()
                            return Counter.init()
                        public func inspect<U>(value: ref/U) => ()
                        public func e10e()
                            let lx = x.view()
                            let ll = log.view()
                            let v = x.n
                            inspect(lx)
                            inspect(ll)
                        public func e10d()
                            let lx = x.view()
                            let ll = log.view()
                            let v = Cache<string>.S.x.n
                            inspect(lx)
                            inspect(ll)
                        public func e10fc(k: bool)
                            var o = 1
                            var lx = o@ref
                            if k => lx = x.view()
                            let ll = log.view()
                            let v = x.n
                            inspect(lx)
                            inspect(ll)
                        public func e10gc()
                            let lx = x.view()
                            inspect(lx)
                            let ll = log.view()
                            let v = x.n
                            inspect(ll)
                        public func e10dd()
                            let lx = x.view()
                            inspect(lx)
                            let ll = log.view()
                            let v = Cache<string>.S.x.n
                            inspect(ll)

                """;
        Assert.Equal(
            ["e10b: x", "e10f: x", "e10d: Cache<string>.S.x", "e10fc: x", "e10dd: Cache<string>.S.x"],
            Effects(
                """
                    public func e10a()
                        let lx = x.view()
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func e10b()
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func e10c()
                        let lx = x.view()
                        let v = x.n
                        inspect(lx)
                    public func e10f(k: bool)
                        var o = 1
                        var lx = o@ref
                        if k => lx = x.view()
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func e10g()
                        let lx = x.view()
                        inspect(lx)
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func e10j(k: bool)
                        var o = 1
                        var lx = x.view()
                        if k => lx = o@ref
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func e10h()
                        var o = 1
                        var lx = x.view()
                        lx = o@ref
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func e10i(p: Option<i32>)
                        var o = 1
                        var lx = o@ref
                        match p
                            .Some(_) => lx = x.view()
                            .None => lx = x.view()
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)

                """,
                Cache));
    }

    // SPEC 15.6.4, 22.4.3 (DECISIONS R4-M92, R4-M89's PD12 (ii)): every first access of a static is an ensure, which A4 composes into every
    // site that may run it, so the proof applies wherever a conflict's deciding effect lies in the initializer of a static every path to the
    // site passes a Borrow of (pA, pB, the immutable lim2's pQ, early, the immutable y5's pQu, whose initializer is Unknown); without that
    // Borrow it is the error (pA2, pB2), as at a site that never reaches the initializer (direct).
    [Fact]
    public void AnInitializationProofDecidesWhereverAnInitializerComposes()
        => Assert.Equal(
            ["pA2: useX()", "pB2: x2", "direct: writeLog()"],
            Effects(
                """
                    public func pA()
                        let lx = x.view()
                        let ll = log.view()
                        _ = useX()
                        inspect(lx)
                        inspect(ll)
                    public func pA2()
                        let ll = log.view()
                        _ = useX()
                        inspect(ll)
                    public func pB()
                        let ld = d.view()
                        let ll = log.view()
                        let v = x2.n
                        inspect(ld)
                        inspect(ll)
                    public func pB2()
                        let ll = log.view()
                        let v = x2.n
                        inspect(ll)
                    public func pQ()
                        let lm = lim2.view()
                        let ll = log.view()
                        _ = useLim()
                        inspect(lm)
                        inspect(ll)
                    public func direct()
                        let ld = d.view()
                        let ll = log.view()
                        writeLog()
                        inspect(ld)
                        inspect(ll)
                    public func early()
                        let lx = x.view()
                        let ll = log.view()
                        do
                            let r = XReader.init()
                        inspect(lx)
                        inspect(ll)
                    public func useY5() -> i32 => State.y5.n
                    public func pQu()
                        let ly = y5.view()
                        let lc = counter.view()
                        _ = useY5()
                        inspect(ly)
                        inspect(lc)

                """));

    // SPEC 15.6.4: a Borrow that is itself a static's first access proves nothing for its own ensure, so the initializer of x meets the live
    // Loan on log at x; taken before that Loan (viewV), it is no conflict.
    [Fact]
    public void ABorrowIsNoProofOfItsOwnFirstAccess()
        => Assert.Equal(
            ["view: x", "raw: x", "part: x"],
            Effects(
                """
                    public func view()
                        let ll = log.view()
                        let lx = x.view()
                        inspect(ll)
                    public func viewV()
                        let lx = x.view()
                        let ll = log.view()
                        inspect(ll)
                    public func raw()
                        let ll = log.view()
                        let p = x@raw
                        inspect(ll)
                    public func part()
                        let ll = log.view()
                        let ln = x.n@ref
                        inspect(ll)

                """));

    // SPEC 15.6.4, PD12 (ii) (R4-M92, the group review's R2-B1): a conflict is nothing only where every effect that would decide it lies in a
    // proved initializer; the first effect outside it decides the Language problem: multiImm's unknown g beside the proved lim2's write of
    // log, r3Unproved's destructor, which reads w5 while w5 is destroyed (R3, no Loan), beside the proved immutable y5's unknown initializer,
    // and chain1's readsLog, which reads clog under the unique Loan beside the write of clog by cx's initializer, whose slot is proved.
    [Fact]
    public void AnUnprovedEffectStillDecides()
    {
        const string Chain = """
            struct Cache<T>
                public group S
                    public var cx: Counter = S.makeX()
                    public var clog: Counter = Counter.init()
                    public func makeX() -> Counter
                        clog = Counter.init()
                        return Counter.init()
                    public func inspect<U>(value: ref/U) => ()
                    public func readsLog() -> i32
                        _ = cx.n
                        return clog.n
                    public func chain1()
                        let lx = cx.view()
                        let lg = clog.viewU()
                        let v = readsLog()
                        lg@follow = 1
                        inspect(lx)

            """;
        Assert.Equal(
            ["multiImm: both3(g@move) EffectUnknown", "r3Unproved: w5 = W5.init() EffectRead", "chain1: readsLog() EffectRead"],
            Deciders(
                """
                    public func multiImm(g: () -> ())
                        let lm = lim2.view()
                        let ll = log.view()
                        both3(g@move)
                        inspect(lm)
                        inspect(ll)
                    public func r3Unproved()
                        let ly = y5.view()
                        w5 = W5.init()
                        inspect(ly)

                """,
                Chain));
    }

    // DIAGNOSTICS A6 `Store` (Z18b, design review 1's R1): the effect rule's Loan problem via E names E's store. A `match` Subject's
    // shared Loan on olog (SPEC 22.4.3) bound to v is stored into *p, so writeOlog's write key meets it in E (SPEC 15.6.4) and the store
    // witnesses (e), also after the match, since E keeps the value carrying the Loan (eEnded); a v used past the call is witnessed by its
    // use (eHeld); a v dead before the call, never stored, meets nothing (eDead). Fail-before (81a7be6f5): e's and eEnded's Store was the
    // call itself.
    [Fact]
    public void AnEffectOnALoanKeptInEIsWitnessedByItsStore()
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + """
                public var olog: Option<i32> = .Some(0)
                public func writeOlog() => olog = .Some(7)
                public func e(p: uniq/(Option<ref/i32 during q>)) -> i32
                    match State.olog
                        .Some(let v)
                            p@follow = .Some(v)
                            State.writeOlog()
                            return 0
                        .None => return 0
                public func eEnded(p: uniq/(Option<ref/i32 during q>)) -> i32
                    match State.olog
                        .Some(let v) => p@follow = .Some(v)
                        .None => ()
                    State.writeOlog()
                    return 0
                public func eHeld() -> i32
                    match State.olog
                        .Some(let v)
                            State.writeOlog()
                            return v@follow
                        .None => return 0
                public func eDead() -> i32
                    var k = 0
                    match State.olog
                        .Some(let v) => k = v@follow
                        .None => ()
                    State.writeOlog()
                    return k

            """);
        var program = c.BuildMir();
        Assert.Empty(c.Binding.Issues);
        new Stratum(c.Types).Run(program);
        Assert.Equal(
            [
                "e: State.writeOlog(): Anchor State.olog, Store p@follow = .Some(v), EffectWrite public var olog: Option<i32> = .Some(0), Cause v",
                "eEnded: State.writeOlog(): Anchor State.olog, Store p@follow = .Some(v), EffectWrite public var olog: Option<i32> = .Some(0), Cause v",
                "eHeld: State.writeOlog(): Anchor State.olog, Use v@follow, EffectWrite public var olog: Option<i32> = .Some(0)",
            ],
            program.Problems.All.ToArray().Select((x, i) => (x, i)).Where(static x => !x.x.IsRecord && x.x.Subject.Module == 0 && LoanCodes.Contains(x.x.Code))
                .Select(x => $"{Function(c.SyntaxOf(x.x.Subject))}: {Line(c, x.x.Subject)}: " +
                    string.Join(", ", program.Problems.Facts(x.i).ToArray().Select(f => $"{f.Kind} {Line(c, f.Site)}"))));
    }

    // SPEC 15.6.4, 22.4.3 (Z7, Z7b; G224: a `match` Subject borrows a static Shared, so its Loan reaches A5 from source): the row with the
    // initializations of the statics every path passes a Borrow of left out decides a conflict. f1's Subject Borrow of ox dominates the
    // call, so ox is proved and nothing conflicts, as at f1c, whose Loan has ended (the Borrow, not its Loan, proves); f1e's Borrow is on
    // one path only, so makeOx's write is the error. A direct write beside a proved initializer's (f1b, f1f) and an initializer no Borrow
    // proves beside an immutable static's Borrow (f1d) are errors. Moved by SPEC 15.6.4's revision (af6410d81, O-456 (a)): fail-before
    // 3b692162b, f1 and f1e the located Unsupported_Kd, f1c EffectWrite.
    [Fact]
    public void ASubjectLoanOnAStaticMeetsTheInitializationRule()
        => Assert.Equal(
            [
                "f1b: State.useOxW() EffectWrite", "f1d: State.useOe3() EffectWrite", "f1e: State.useOx() EffectWrite",
                "f1f: State.useOxWG(g@move) EffectWrite",
            ],
            Deciders(
                """
                    public let ox: Option<i32> = State.makeOx()
                    public var olog: Option<i32> = .Some(0)
                    public let oe3: Option<i32> = State.makeOe3()
                    public let olim: Option<i32> = State.makeOlim()
                    public func makeOx() -> Option<i32>
                        olog = .Some(1)
                        return .Some(2)
                    public func makeOe3() -> Option<i32>
                        olog = .Some(3)
                        return .Some(4)
                    public func makeOlim() -> Option<i32>
                        olog = .Some(5)
                        return .Some(6)
                    public func useOx() -> i32
                        match State.ox
                            .Some(let w) => return w@follow
                            .None => return 0
                    public func useOxW() -> i32
                        olog = .Some(7)
                        return State.useOx()
                    public func useOxWG(g: () -> ()) -> i32
                        olog = .Some(8)
                        g()
                        return State.useOx()
                    public func useOe3() -> i32
                        match State.oe3
                            .Some(let w) => return w@follow
                            .None => return 0
                    public func f1() -> i32
                        match State.ox
                            .Some(let w)
                                match State.olog
                                    .Some(let v)
                                        let n = State.useOx()
                                        return w@follow + v@follow + n
                                    .None => return 0
                            .None => return 0
                    public func f1b() -> i32
                        match State.ox
                            .Some(let w)
                                match State.olog
                                    .Some(let v)
                                        let n = State.useOxW()
                                        return w@follow + v@follow + n
                                    .None => return 0
                            .None => return 0
                    public func f1c() -> i32
                        var a = 0
                        match State.ox
                            .Some(let w) => a = w@follow
                            .None => a = 1
                        match State.olog
                            .Some(let v)
                                let n = State.useOx()
                                return a + v@follow + n
                            .None => return 0
                    public func f1d() -> i32
                        match State.olim
                            .Some(let m)
                                match State.olog
                                    .Some(let v)
                                        let n = State.useOe3()
                                        return m@follow + v@follow + n
                                    .None => return 0
                            .None => return 0
                    public func f1e(k: bool) -> i32
                        var o = 1
                        var r: ref/i32 = o@ref
                        if k
                            match State.ox
                                .Some(let w) => r = w
                                .None => ()
                        match State.olog
                            .Some(let v)
                                let n = State.useOx()
                                return r@follow + v@follow + n
                            .None => return 0
                    public func f1f(g: () -> ()) -> i32
                        match State.ox
                            .Some(let w)
                                match State.olog
                                    .Some(let v)
                                        let n = State.useOxWG(g@move)
                                        return w@follow + v@follow + n
                                    .None => return 0
                            .None => return 0

                """));

    // SPEC 15.6.2, 15.6.4 (Z7, the code review's R1): a Loan on a slot of a generic container's static (Cache<T>.S.log) proves the slot's
    // initialization, never the call's own write under the live Subject Loan: ComparisonLoanConflict_Kd (g1, and g1b, whose callee matches
    // log too), as for the static with one slot (g2). Fail-before (6a24256fe): g1 and g1b the located Unsupported_Kd.
    [Fact]
    public void AGenericContainersStaticKeepsADirectWritesError()
    {
        const string Probe = """
                struct Cache<T>
                    public group S
                        public var log: Option<i32> = .Some(0)
                        public func writeLog() -> i32
                            log = .Some(1)
                            return 1
                        public func writeLog2() -> i32
                            var a = 0
                            match S.log
                                .Some(let w) => a = w@follow
                                .None => a = 1
                            log = .Some(a)
                            return a
                        public func g1() -> i32
                            match S.log
                                .Some(let v)
                                    let n = S.writeLog()
                                    return v@follow + n
                                .None => return 0
                        public func g1b() -> i32
                            match S.log
                                .Some(let v)
                                    let n = S.writeLog2()
                                    return v@follow + n
                                .None => return 0
                group G
                    public var log: Option<i32> = .Some(0)
                    public func writeLog() -> i32
                        log = .Some(1)
                        return 1
                    public func g2() -> i32
                        match G.log
                            .Some(let v)
                                let n = G.writeLog()
                                return v@follow + n
                            .None => return 0

                """;
        Assert.Equal(["g1: S.writeLog()", "g1b: S.writeLog2()", "g2: G.writeLog()"], Effects(string.Empty, Probe));
    }

    // SPEC 16.4, 15.6.4, 8.15 (PLAN Q-1616): the destruction of a mutable static's old value reads a slot whose initializer destroys an
    // Option of its key, under the Container's premises: with T Copy it does nothing where the key is a Type of the program with a silent
    // destructor or a library Type, whose destructor's body the solve asks for (fail-before: each a false conflict, the key's parts read as
    // foreign parameters); one that reads the Field itself, whatever the key, conflicts.
    [Theory]
    [InlineData("Own<T>", "one(.None)", "")]
    [InlineData("Kimi.ArrayOwningIterator<T>", "one(.None)", "")]
    [InlineData("Option<T>", "one(.None)", "")]
    [InlineData("Option<T>", "two()", "reset: s = Sink<T>.init()")]
    public void ADestructionsInitializationHasItsKeysEffects(string key, string initializer, string expected)
    {
        var c = MirBuildTest.Compile(
            "struct Own<T>\n    public init() => ()\n    drop => ()\nstruct Cache<T>\n    T is Owned\n    public group S\n        public let n: i32 = " + initializer +
            "\n        func one(v: Option<T>) -> i32 => 1\n        func two() -> i32\n            Hold<i32>.S.count()\n            return 1\n" +
            "struct Sink<T>\n    T is Copy and Owned\n    public init() => ()\n    drop\n        let n = Cache<" + key + ">.S.n\n" +
            "struct Hold<T>\n    T is Copy and Owned\n    public group S\n        public var s: Sink<T> = Sink<T>.init()\n        public func count()\n" +
            "            match s\n                _ => ()\n        public func reset() => s = Sink<T>.init()\n");
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(expected.Length == 0 ? [] : [expected], Problems(c, c.BuildMir(), [.. LoanCodes, DiagnosticCode.Unsupported_Kd, DiagnosticCode.OwnershipDepthLimit_Kd]));
    }

    // SPEC 15.6.2, 15.6.4, 22.4.4 (PLAN Q-1616): the slots of one static are one root: a Loan on one conflicts with a write of another, of
    // two closed occurrences, two open ones, either named first or by a call, whichever entry the body has first; after the Loan's last use
    // and on another static of the container none does.
    [Fact]
    public void TheSlotsOfOneStaticAreOneRoot()
    {
        const string Probe = """
                struct Cache<T>
                    public group S
                        public var log: Option<i32> = .Some(0)
                        public var other: Option<i32> = .Some(0)
                        public func writeLog() -> ()
                            log = .Some(1)
                func closedKeys() -> i32
                    match Cache<i32>.S.log
                        .Some(let v)
                            Cache<bool>.S.log = .Some(1)
                            return v@follow
                        .None => return 0
                func openKeys<T, U>() -> i32
                    match Cache<T>.S.log
                        .Some(let v)
                            Cache<U>.S.log = .Some(1)
                            return v@follow
                        .None => return 0
                func secondKey() -> i32
                    Cache<bool>.S.log = .Some(1)
                    match Cache<i32>.S.log
                        .Some(let v)
                            Cache<bool>.S.log = .Some(2)
                            return v@follow
                        .None => return 0
                func calledKey() -> i32
                    match Cache<i32>.S.log
                        .Some(let v)
                            Cache<bool>.S.writeLog()
                            return v@follow
                        .None => return 0
                func lateKey() -> i32
                    match Cache<i32>.S.log
                        .Some(let v)
                            let n = v@follow
                            Cache<bool>.S.log = .Some(1)
                            return n
                        .None => return 0
                func otherStatic() -> i32
                    match Cache<i32>.S.log
                        .Some(let v)
                            Cache<bool>.S.other = .Some(1)
                            return v@follow
                        .None => return 0

                """;
        Assert.Equal(
            ["closedKeys: Cache<bool>.S.log = .Some(1)", "openKeys: Cache<U>.S.log = .Some(1)", "secondKey: Cache<bool>.S.log = .Some(2)", "calledKey: Cache<bool>.S.writeLog()"],
            Effects(string.Empty, Probe));
    }

    // SPEC 15.6.2, 15.6.4 (Z7 Revision 4; the review's D1, the owner's O-458 (a)): the row with the initializations of the statics a live
    // Loan is on left out holds every body the call runs, however its callee reaches it: a destructor (h1, the owner's example), a
    // Function Item (hItem), the witness its callee's inline default copy runs (hWitness: a requirement call on a closed Self, SPEC 7.2.3;
    // the requirement has no default body), as a call edge (h3); an erased Closure is unknown (h2). Every reading rejects each call: it writes hlog while v, which carries the `match` Subject Loan
    // on hlog, is used after it, and hlog's initializer writes nothing. Fail-before (090b599bb): h1, hItem and hWitness the located
    // Unsupported_Kd.
    [Fact]
    public void AnExcludedRowHoldsWhatTheCallRuns()
        => Assert.Equal(
            [
                "h1: State.dropsW() EffectWrite", "hItem: State.callsItem() EffectWrite", "hWitness: State.pings() EffectWrite",
                "h2: State.callsClosure() EffectUnknown", "h3: State.writesLog() EffectWrite",
            ],
            Deciders(
                """
                    public var hlog: Option<i32> = .Some(0)
                    public func dropsW() -> i32
                        let w = HW.init()
                        return 1
                    public func writesLog() -> i32
                        hlog = .Some(2)
                        return 2
                    public func callsItem() -> i32
                        let f = State.writesLog
                        return f()
                    public func callsClosure() -> i32
                        let f: () -> () = func [] () => State.hlog = .Some(8)
                        f()
                        return 1
                    public func pingAll<C>(c: ref/C, seen: bool = c.ping()) -> i32
                        C is HPinged
                        return 1
                    public func pings() -> i32
                        let n = HNoisy.init()
                        return State.pingAll(n@ref)
                    public func h1() -> i32
                        match State.hlog
                            .Some(let v)
                                let n = State.dropsW()
                                return v@follow + n
                            .None => return 0
                    public func hItem() -> i32
                        match State.hlog
                            .Some(let v)
                                let n = State.callsItem()
                                return v@follow + n
                            .None => return 0
                    public func hWitness() -> i32
                        match State.hlog
                            .Some(let v)
                                let n = State.pings()
                                return v@follow + n
                            .None => return 0
                    public func h2() -> i32
                        match State.hlog
                            .Some(let v)
                                let n = State.callsClosure()
                                return v@follow + n
                            .None => return 0
                    public func h3() -> i32
                        match State.hlog
                            .Some(let v)
                                let n = State.writesLog()
                                return v@follow + n
                            .None => return 0
                struct HW
                    public var n: i32 = 0
                    public init() => ()
                    drop => State.hlog = .Some(9)
                contract HPinged
                    func ping(self: ref/Self) -> bool
                struct HNoisy
                    Self is HPinged
                    public var n: i32 = 0
                    public init() => ()
                    public func ping(self: ref/Self) -> bool
                        State.hlog = .Some(5)
                        return true

                """));

    // SPEC 15.6.2, 15.6.4 (R4-M92; DECISIONS BU-18): an explicit Borrow of a qualified static's part is a Loan on that static, which a writer's
    // call meets (qp1) and a reader's does not (qp1r).
    [Fact]
    public void AQualifiedPartBorrowIsALoanOnItsStatic()
    {
        const string Qualified = """
            func qp1()
                let r = State.pair.0@ref
                State.bumpPair()
                inspect(r)
            func qp1r()
                let r = State.pair.0@ref
                _ = State.readPair()
                inspect(r)

            """;
        var c = MirBuildTest.Compile(Prelude + EffectTypes + Qualified);
        Assert.Equal(["qp1: State.bumpPair()"], Problems(c, Analyze(c), LoanCodes));
    }

    // AGENTS Diagnostics, R4-M10 (A4's classes, R4-M91): A4's Deep (Lim's destruction past the walk's bound, R4-M153) is the depth limit
    // where a live mutable-static Loan would be met (e12a), nothing where none is (e12b), and an unknown effect beside it decides (e12c); a
    // callee's dependent of an error (Derived) reports nothing by itself (e13a), a key beside it stays checked (e13b).
    [Fact]
    public void ADeepEffectIsTheDepthLimitAndADerivedEffectReportsNothing()
    {
        Assert.Equal(
            ["e12a: Lim.run() OwnershipDepthLimit_Kd", "e12c: both(g@move)"],
            Effects(
                """
                    public func e12a()
                        let c = counter.view()
                        Lim.run()
                        inspect(c)
                    public func e12b()
                        let c = counter.view()
                        inspect(c)
                        Lim.run()
                    public func both(g: () -> ())
                        Lim.run()
                        g()
                    public func e12c(g: () -> ())
                        let c = counter.view()
                        both(g@move)
                        inspect(c)

                """));
        const string Derived = """
                    public func opaque() => _ = missing
                    public func opaqueWrite()
                        _ = missing
                        State.counter = Counter.init()
                    public func e13a()
                        let c = counter.view()
                        opaque()
                        inspect(c)
                    public func e13b()
                        let c = counter.view()
                        opaqueWrite()
                        inspect(c)

                """;
        Assert.Equal(["e13b: opaqueWrite()"], RejectedProblems(EffectTypes + Derived));
    }

    // SPEC 15.6, 15.1.3, 15.6.3 (G136, DECISIONS R4-M92, OQ-F5-1 (a)): a whole write of a static ends its Field's Loans, so a write that
    // meets a live Loan is one problem however often it is written again (e16b), and a dead Loan meets nothing (e16c). y's borrow cannot
    // outlive the `static` of refs' elements, a failure of its own at append's argument, and the static keeps it, so y's write meets it
    // (stored); a call's written argument that is the static's own Borrow keeps it alike (putStatic, the A5 value redesign's U3a), also where
    // the same call writes a local holder (putStaticTwo: the array may keep the Loan of z that t carries, so z's storage end meets it too, and
    // t, whose region is z's, is no holder of a `static` Borrow).
    [Fact]
    public void AStaticsLoanNamesEAndAWholeWriteEndsIt()
        => Assert.Equal(
            [
                "e16a: counter = Counter.init()", "e16b: counter = Counter.init()", "stored: y@ref UnsatisfiedOriginRelation_Kd", "stored: y = 2",
                "putStatic: y@ref UnsatisfiedOriginRelation_Kd", "putStatic: y = 2", "putStaticTwo: y@ref UnsatisfiedOriginRelation_Kd",
                "putStaticTwo: t@uniq UnsatisfiedOriginRelation_Kd", "putStaticTwo: y = 2", "putStaticTwo: var z = 0",
            ],
            Effects(
                """
                    public func e16a()
                        let c = counter.view()
                        counter = Counter.init()
                        inspect(c)
                    public func e16b()
                        let c = counter.view()
                        counter = Counter.init()
                        counter = Counter.init()
                        inspect(c)
                    public func e16c()
                        let c = counter.view()
                        inspect(c)
                        counter = Counter.init()
                    public func stored()
                        var y = 1
                        refs.append(y@ref)
                        y = 2
                    public func put(a: uniq/Array<ref/i32 during p>, v: ref/i32 during p) => ()
                    public func put2(a: uniq/Array<ref/i32 during p>, b: uniq/(ref/i32 during p), v: ref/i32 during p) => ()
                    public func putStatic()
                        var y = 1
                        State.put(refs@uniq, y@ref)
                        y = 2
                    public func putStaticTwo()
                        var y = 1
                        var z = 0
                        var t: ref/i32 = z@ref
                        State.put2(refs@uniq, t@uniq, y@ref)
                        y = 2
                        inspect(t)

                """,
                codes: DiagnosticCode.UnsatisfiedOriginRelation_Kd));

    // PD31, AGENTS Diagnostics (R4-M92): an effect problem records typed facts where it fails: its Loan's anchor, its witness, and the static
    // Field it met, by what decided it, a write key, else Unknown, else a read key; R3's is anchored at its Drop and has no witness, since no
    // value carries the destruction's hold.
    [Fact]
    public void AnEffectProblemNamesTheFieldItMet()
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + """
                public func e3() => counter.add(writes())
                public func e11(g: () -> ())
                    let c = counter.view()
                    g()
                    inspect(c)
                public func unique()
                    let u = counter.viewU()
                    _ = reads()
                    u@follow = 1
                public func e8() => watch = Watch.init()

            """);
        var program = Analyze(c);
        Assert.Equal(
            [
                "writes(): Anchor counter, Use counter.add(writes()), EffectWrite public var counter: Counter = Counter.init()",
                "g(): Anchor counter, Use inspect(c), EffectUnknown public var counter: Counter = Counter.init()",
                "reads(): Anchor counter, Use u@follow = 1, EffectRead public var counter: Counter = Counter.init()",
                "watch = Watch.init(): Anchor watch = Watch.init(), EffectRead public var watch: Watch = Watch.init()",
            ],
            program.Problems.All.ToArray().Select((x, i) => (x, i)).Where(static x => LoanCodes.Contains(x.x.Code) && x.x.Subject.Module == 0).Select(x =>
                $"{Line(c, x.x.Subject)}: {string.Join(", ", program.Problems.Facts(x.i).ToArray().Select(f => $"{f.Kind} {Line(c, f.Site)}"))}"));
    }

    // R4-M11 (R4-M91, R4-M92): a body no view decides is checked once for its views, but its calls' keys are each view's: forward's owner
    // case destroys the Noisy it moves into hold, whose destructor writes G.x while c lives, and its reference case does not, so the conflict
    // has view 0 only.
    [Fact]
    public void AnEffectConflictHasTheViewsWhoseKeysMeetIt()
    {
        var c = MirBuildTest.Compile(EffectTypes + """
            struct Noisy
                public var n: i32 = 0
                public init() => ()
                drop => G.x = Counter.init()
            group G
                public var x: Counter = Counter.init()
                public func inspect<T>(value: ref/T) => ()
                public func hold<s/T>(value: s/T)
                    s is owner or ref
                    ()
                public func forward<s/T>(value: s/Noisy, marker: s/T)
                    s is owner or ref
                    let c = x.view()
                    hold(value@move)
                    inspect(c)
            struct Nest<T>
                public var value: T
                public var next: Option<rc/Nest<(T, T)>> = .None
                public init(value: T) => self.value = value@move

            """);
        var program = Analyze(c);
        var forward = Body(program, "forward");
        Assert.Equal(2, MirCases.Count(forward));
        Assert.Equal(["hold(value@move) 1"], program.Problems.All.ToArray().Where(x => x.Body == forward.Ordinal && LoanCodes.Contains(x.Code))
            .Select(x => $"{Line(c, x.Subject)} {x.Views}"));
    }

    // SPEC 15.6, 15.6.4 (R4-M92): every form that borrows a mutable static forms its Loan, and an implicit one is lent as its written twin
    // (written): a receiver's with a retained result (retained, parenthesized, a base method's BaseBorrow, a handle's PayloadProjection), an
    // exclusive one's (grabbed), a reserved receiver's, an argument's adaptation, a kept argument's and an expected Type's meet nothing; the
    // unknown effects of a call meet the Loan kept across it (effect), and the Loan on the static that holds the callee itself, which lasts
    // through the call (called; calls, handles, qualified, handled: parenthesized, a struct Field, a handle's payload Field, an element,
    // with an input, obj and rc handles, a followed one, an Exclusive Closure's element), but not on an immutable one's (fixedFn).
    [Fact]
    public void EveryFormOfAMutableStaticsBorrowIsALoan()
    {
        var c = MirBuildTest.Compile("""
            struct Counter
                public var n: i32 = 0
                public init() => ()
                public func add(self: uniq/Self, k: i32) => self.n = self.n + k
                public func view(self: ref/Self) -> ref/i32 during self => self.n@ref
                public func grab(self: uniq/Self) -> uniq/i32 during self => self.n@uniq
            open struct Base
                public var m: i32 = 0
                protected init() => ()
                public func look(self: ref/Self) -> ref/i32 during self => self.m@ref
            struct Leaf : Base
                public init() : base()
                    ()
            struct Holder
                public var fn: () -> i32 = func [] () => 1
                public init() => ()
            group Held
                public var counter: Counter = Counter.init()
                public var count: i32 = 0
                public var leaf: Leaf = Leaf.init()
                public var handle: obj/Counter = Kimi.Intrinsics.makeObj<Counter>(Counter.init())
                public var fn: () -> i32 = func [] () => 1
                public let fixedFn: () -> i32 = func [] () => 2
                public var f1: (i32) -> i32 = func [] (k: i32) => k
                public var rec: Holder = Holder.init()
                public var h: obj/Holder = Kimi.Intrinsics.makeObj<Holder>(Holder.init())
                public var fns: Array<() -> i32> = [func [] () => 3]
                public var oc: obj/((i32) -> i32) = Kimi.Intrinsics.makeObj<(i32) -> i32>(func [] (k: i32) => k)
                public var rcf: rc/((i32) -> i32) = Kimi.Intrinsics.makeRc<(i32) -> i32>(func [] (k: i32) => k)
                public func inspect<T>(value: ref/T) => ()
                public func touch(value: uniq/i32) => ()
                public func takes(value: ref/i32) => ()
                public func keep(value: ref/i32 during a) -> ref/i32 during a => value
                public func parenthesized()
                    let c = (counter).view()
                    inspect(c)
                public func grabbed()
                    let g = counter.grab()
                    touch(g)
                public func based()
                    let b = leaf.look()
                    inspect(b)
                public func payload()
                    let p = handle.view()
                    inspect(p)
                public func called() -> i32 => fn()
                public func calls() -> i32 => (fn)() + fixedFn() + rec.fn() + h.fn() + fns[0]() + f1(count)
                public func handles() -> i32 => oc(1) + oc@follow(2) + rcf(3)
                public func retained()
                    let c = counter.view()
                    inspect(c)
                public func effect(g: () -> ())
                    let c = counter.view()
                    g()
                    inspect(c)
                public func reserved() => counter.add(1)
                public func adapted() => takes(count)
                public func kept()
                    let r = keep(count)
                    inspect(r)
                public func expected()
                    let r: ref/Counter = counter
                    inspect(r)
                public func written()
                    let r = counter@ref
                    inspect(r)
            func qualified() -> i32 => Held.fn() + (Held.fn)() + Held.fixedFn() + Held.rec.fn() + Held.h.fn() + Held.fns[0]() + Held.f1(1)
            func handled() -> i32 => Held.oc(1) + Held.rcf(2)
            public func main() => ()

            """);
        Assert.Equal(
            [
                "called: fn()", "calls: (fn)()", "calls: rec.fn()", "calls: h.fn()", "calls: fns[0]()", "calls: f1(count)",
                "handles: oc(1)", "handles: oc@follow(2)", "handles: rcf(3)", "effect: g()",
                "qualified: Held.fn()", "qualified: (Held.fn)()", "qualified: Held.rec.fn()", "qualified: Held.h.fn()", "qualified: Held.fns[0]()", "qualified: Held.f1(1)",
                "handled: Held.oc(1)", "handled: Held.rcf(2)",
            ],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // The Loan problems and limit records (a located Unsupported_Kd, the depth limit) of a program: the prelude, the effect Types and group
    // State with the given members, then the given declarations.
    private static string[] Effects(string members, string declarations = "", params DiagnosticCode[] codes)
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + members + declarations);
        return Problems(c, Analyze(c), [.. LoanCodes, .. codes, DiagnosticCode.Unsupported_Kd, DiagnosticCode.OwnershipDepthLimit_Kd]);
    }

    // As Effects over State's members, each Loan problem with the effects that decided it (DIAGNOSTICS A6).
    private static string[] Deciders(string members, string declarations = "")
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + members + declarations);
        var program = Analyze(c);
        return [.. program.Problems.All.ToArray().Select((x, i) => (Problem: x, Index: i))
            .Where(static x => !x.Problem.IsRecord && x.Problem.Subject.Module == 0 && (LoanCodes.Contains(x.Problem.Code) || x.Problem.Code == DiagnosticCode.Unsupported_Kd))
            .Select(x => $"{Function(c.SyntaxOf(x.Problem.Subject))}: {Line(c, x.Problem.Subject)}{Suffix(x.Problem.Code)} " +
                string.Join(",", program.Problems.Facts(x.Index).ToArray().Select(static f => f.Kind)
                    .Where(static k => k is ProblemFactKind.EffectRead or ProblemFactKind.EffectWrite or ProblemFactKind.EffectUnknown)))];
    }
}
