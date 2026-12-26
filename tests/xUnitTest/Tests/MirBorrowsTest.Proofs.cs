// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>The effect rule's initialization proof (SPEC 15.6.4, 22.4.3, 22.4.4; docs/dev/DECISIONS.md R4-M92, Z7b; the owner's O-456 (a)):
/// which Borrow, on which paths, proves a static's slot initialized, what a proved initializer leaves out of a call's effects, and what the
/// rule and the proof cost. The rule's rows are MirBorrowsTest.Effects', whose Types and group State these programs share.</summary>
public sealed partial class MirBorrowsTest
{
    // "Every path" is the view's paths with SPEC 14.10.3's phases (Readings R3, R4; Z7b): a Borrow before a loop proves each iteration
    // (loopA), one at the end of the body not the first (loopB, the error), one in each iteration before its access proves it (loopC); a
    // Borrow before a `match` proves each arm (matchA), one on one arm not the site after it (matchB); a Borrow after the access proves
    // nothing (after); an assumed continuation continues from its Never form's state (p2A proved; p2B's path into the Never form passes no
    // Borrow). The Loan on log begins after a Borrow of x that a path may reach first: that Borrow's own access would initialize x and meet
    // it. Fail-before 3b692162b: loopA, loopB, loopC, matchA, matchB and p2A the located Unsupported_Kd.
    [Fact]
    public void AProofFollowsTheBodysPaths()
        => Assert.Equal(
            ["loopB: x", "matchB: x", "after: x", "p2B: x"],
            Effects("""
                    public func loopA(k: bool)
                        let lx = x.view()
                        let ll = log.view()
                        while k
                            _ = x.n
                        inspect(lx)
                        inspect(ll)
                    public func loopB(k: bool)
                        var o = 1
                        var lx = o@ref
                        while k
                            let ll = log.view()
                            let v = x.n
                            inspect(ll)
                            inspect(lx)
                            lx = x.view()
                    public func loopC(k: bool)
                        while k
                            let lx = x.view()
                            let ll = log.view()
                            let v = x.n
                            inspect(lx)
                            inspect(ll)
                    public func matchA(p: Option<i32>)
                        let lx = x.view()
                        let ll = log.view()
                        match p
                            .Some(_) => _ = x.n
                            .None => ()
                        inspect(lx)
                        inspect(ll)
                    public func matchB(p: Option<i32>)
                        var o = 1
                        var lx = o@ref
                        match p
                            .Some(_) => lx = x.view()
                            .None => ()
                        let ll = log.view()
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func after()
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                        let lx = x.view()
                        inspect(lx)
                    public func p2A()
                        let lx = x.view()
                        let ll = log.view()
                        $abort("stop")
                        let v = x.n
                        inspect(lx)
                        inspect(ll)
                    public func p2B(k: bool)
                        if k
                            let lx = x.view()
                            inspect(lx)
                            return
                        let ll = log.view()
                        $abort("stop")
                        let v = x.n
                        inspect(ll)

                """));

    // "A Borrow of that slot" is the body's own Borrow of the slot's storage, a part of it or the payload it owns (Readings R1, R2, R3, R6;
    // Z7b): a Field of x (part), a payload Field through the owning handle xo holds (ownEdge, an own step), a call's receiver reservation
    // before its argument, which holds the Loan on log (resv), and a default evaluated at the call (dfA) prove it, so nothing; an address (addr: `@raw` forms no Loan,
    // SPEC 5.4), a default not evaluated (dfB) and a Closure body's Borrow (clA: another body's, though safe at run time) prove nothing, so
    // the error; a Closure's call after the body's Borrow is proved (clB). Fail-before 3b692162b: part, ownEdge, resv and clB the located
    // Unsupported_Kd, dfA the error.
    [Fact]
    public void AProofIsTheBodysBorrowOfTheSlot()
        => Assert.Equal(
            ["dfB: x", "addr: x", "clA: x"],
            Effects(
                """
                    public var xo: obj/Cell = State.makeXo()
                    public func makeXo() -> obj/Cell
                        log = Counter.init()
                        return Kimi.Intrinsics.makeObj<Cell>(Cell.init())
                    public func useXo() -> i32 => State.xo@follow.x
                    public func peekX(c: ref/Counter) -> i32 => 1
                    public func withX(k: i32 = State.peekX(State.x@ref)) => ()
                    public func part()
                        let ln = x.n@ref
                        let ll = log.view()
                        let v = x.n
                        inspect(ln)
                        inspect(ll)
                    public func ownEdge()
                        let lo = xo@follow.x@ref
                        let ll = log.view()
                        _ = useXo()
                        inspect(lo)
                        inspect(ll)
                    public func beside(l: ref/i32, v: i32) -> i32 => v
                    public func resv() => x.add(beside(log.view(), useX()))
                    public func dfA()
                        State.withX()
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func dfB()
                        State.withX(k: 1)
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func addr()
                        let p = x@raw
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func clA()
                        let f = func [] () => State.inspect(State.x.view())
                        f()
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                    public func clB()
                        let lx = x.view()
                        let ll = log.view()
                        let f = func [] () => State.useX()
                        _ = f()
                        inspect(lx)
                        inspect(ll)

                """,
                "struct Cell\n    public var x: i32 = 0\n    public init() => ()\n"));

    // A proved initializer leaves the row (SPEC 15.6.4's revision, af6410d81; the owner's O-456 (a); Z7b): what remains decides. Its
    // Deep alone (pDeep, xd's initializer) gives nothing; without the proof it is the depth limit (pDeep2, valid: the limit is A4's record).
    // A Language error whose only deciding fact is a proved initializer becomes the depth limit where what remains is A4's Deep (mixD,
    // valid) and nothing where the rest is proved too, cy's own slot (mixV); another key's slot is not (mixI, onlyQ: the error). Fail-before
    // 3b692162b: pDeep the depth limit; mixV and mixI ComparisonLoanConflict_Kd, makeX's write; mixD the error; until PLAN Q-1616 mixV,
    // mixI and onlyQ the located Unsupported_Kd.
    [Fact]
    public void AProvedInitializerLeavesTheRow()
    {
        Assert.Equal(
            ["pDeep2: useXd() OwnershipDepthLimit_Kd", "mixD: useXLim() OwnershipDepthLimit_Kd"],
            Effects(
                """
                    public var xd: Counter = State.makeXd()
                    public func makeXd() -> Counter
                        Lim.run()
                        return Counter.init()
                    public func useXd() -> i32 => State.xd.n
                    public func pDeep()
                        let ld = xd.view()
                        let lc = counter.view()
                        _ = useXd()
                        inspect(ld)
                        inspect(lc)
                    public func pDeep2()
                        let lc = counter.view()
                        _ = useXd()
                        inspect(lc)
                    public func useXLim() -> i32
                        Lim.run()
                        return State.x.n
                    public func mixD()
                        let lx = x.view()
                        inspect(lx)
                        let ll = log.view()
                        _ = useXLim()
                        inspect(ll)

                """));
        const string Mixed = """
                struct Cache<T>
                    public group S
                        public let cy: Counter = S.makeY()
                        public func makeY() -> Counter => State.makeY5()
                        public func inspect<U>(value: ref/U) => ()
                        public func bothV() -> i32 => State.x.n + cy.n
                        public func bothI() -> i32 => State.x.n + Cache<string>.S.cy.n
                        public func onlyI() -> i32 => Cache<string>.S.cy.n
                        public func mixV()
                            let lx = State.x.view()
                            inspect(lx)
                            let ly = cy.view()
                            let ll = State.log.view()
                            let v = S.bothV()
                            inspect(ly)
                            inspect(ll)
                        public func mixI()
                            let lx = State.x.view()
                            inspect(lx)
                            let ly = cy.view()
                            let ll = State.log.view()
                            let v = S.bothI()
                            inspect(ly)
                            inspect(ll)
                        public func onlyQ()
                            let ly = cy.view()
                            let ll = State.log.view()
                            let v = S.onlyI()
                            inspect(ly)
                            inspect(ll)

                """;
        Assert.Equal(
            ["mixI: S.bothI()", "onlyQ: S.onlyI()"], Effects(string.Empty, Mixed));
    }

    // SPEC 15.6.4, 4.1, 22.4.4: a Borrow proves the slot of its own key, whose lengths tell slots apart as its Types do. f proves the slot at
    // a key and, with the Loan on Log.n live, calls what reaches one: another length's initializer writes Log.n, the same length's is proved.
    // The key may be open in lengths alone, also beside a Type, or closed where the callee's is open (fail-before: the first row no record,
    // the fifth a false one, as one node stood for every length).
    [Theory]
    [InlineData("[N of i32]", "f([M of 0], [N of 0], t, true)", "22:13")]
    [InlineData("[N of i32]", "f([N of 0], [M of 0], t, true)", "")]
    [InlineData("([N of i32], T)", "f([M of 0], [N of 0], t, true)", "22:13")]
    [InlineData("([N of i32], T)", "f([N of 0], [M of 0], t, true)", "")]
    [InlineData("[4 of i32]", "read([4 of 0])", "")]
    [InlineData("[4 of i32]", "read([5 of 0])", "22:13")]
    public void ABorrowProvesTheSlotOfItsLength(string key, string call, string expected)
        => Assert.Equal(expected, string.Join("; ", Cells($$"""
            func use<T>(value: ref/T) => ()
            group Log
                public var n: Option<i32> = .Some(0)
            struct Cache<T>
                public group S
                    public var x: Option<i32> = S.start()
                    func start() -> Option<i32>
                        Log.n = .Some(1)
                        return .Some(1)
            func read<length N>(a: [N of i32])
                let w = Cache<[N of i32]>.S.x
            func f<length N, length M, T>(a: [N of i32], b: [M of i32], t: Option<T>, k: bool)
                T is Copy
                if k
                    let w = Cache<{{key}}>.S.x
                    return
                match Cache<{{key}}>.S.x
                    .Some(let a) => use(a)
                    .None => ()
                match Log.n
                    .Some(let l)
                        {{call}}
                        use(l)
                    .None => ()
            public func main() => ()

            """).Split("; ").Where(static x => !x.Contains(' ', StringComparison.Ordinal))));

    // Where a proved initializer's kind decided and another conflicting kind outside Q remains, the error stays and its fact changes
    // (Z7b, the fact-change class; SPEC 15.6.4's revision, af6410d81): at fcA x is passed though its Loan has ended, so g's unknown effects
    // decide (fail-before 3b692162b: EffectWrite, makeX's write); at fcB x is passed on one path only, so x is not proved and makeX's
    // write decides first (fail-before: EffectUnknown).
    [Fact]
    public void AnEffectFactIsTheRowWithoutProvedInitializers()
        => Assert.Equal(
            ["fcA: useXG(g@move) EffectUnknown", "fcB: useXG(g@move) EffectWrite"],
            Deciders(
                """
                    public func useXG(g: () -> ()) -> i32
                        let n = State.x.n
                        g()
                        return n
                    public func fcA(g: () -> ())
                        let lx = x.view()
                        inspect(lx)
                        let ll = log.view()
                        _ = useXG(g@move)
                        inspect(ll)
                    public func fcB(k: bool, g: () -> ())
                        if k
                            let lx = x.view()
                            inspect(lx)
                        let ll = log.view()
                        _ = useXG(g@move)
                        inspect(ll)

                """));

    // The initialization proof's one rule (SPEC 15.6.4, 22.4.3; Z7): a conflict of the row with every initialization composed is decided by
    // the row with the initializations of the statics a live Loan is on left out. A direct effect the site makes beside a proved
    // initializer's decides the Language problem (direct2: both2 writes log itself; fail-before: the located Unsupported_Kd, the key
    // counted as proved), as does an initializer the site runs that no Loan proves, beside an immutable static's Loan whose initializer
    // makes the same effect (imm2, R4-M92's immutable-static limit; fail-before: the located Unsupported_Kd). Each root and the
    // destruction read the effect rule's copy of the row: at b4's Drop the counter root's conflict queries the row with P left out, where
    // DW's destructor writes counter itself, and the destruction's own conflict, which only gx's initializer makes, is nothing, since gx is
    // passed (Z7b; fail-before 3b692162b: the located Unsupported_Kd). makeGx's own write of dw is R3's error: the old value's destructor
    // runs gx's initializer, which writes dw.
    [Fact]
    public void ADirectEffectBesideAProvedInitializerDecides()
    {
        const string Writer = """
                struct DW
                    public var n: i32 = 0
                    public init() => ()
                    drop
                        _ = State.gx.n
                        State.counter = Counter.init()

                """;
        Assert.Equal(
            ["makeGx: dw = DW.init()", "direct2: both2()", "imm2: x", "b4: dw = DW.init()"],
            Effects(
                """
                    public var dw: DW = DW.init()
                    public var gx: Counter = State.makeGx()
                    public func makeGx() -> Counter
                        dw = DW.init()
                        return Counter.init()
                    public func both2()
                        State.log = Counter.init()
                        _ = State.d.n
                    public func direct2()
                        let ld = d.view()
                        let ll = log.view()
                        both2()
                        inspect(ld)
                        inspect(ll)
                    public func imm2()
                        let lm = lim2.view()
                        let ll = log.view()
                        let v = x.n
                        inspect(lm)
                        inspect(ll)
                    public func b4()
                        let lx = gx.view()
                        let lc = counter.view()
                        dw = DW.init()
                        inspect(lx)
                        inspect(lc)

                """,
                Writer));
    }

    // SPEC 23.1.2, DECISIONS R5-M183, Z7 (the rows of MirAnalysisTest.ABodyWithAFindingLeavesOtherBodiesProblems that need a live static
    // Loan): wipe, x's initializer, pair's and cx's have a validator finding. d2's call of wipe is a Derived site (MirEffects.Views), so the
    // Loan it would meet gives no record, while writes() meets it; an initializer with a finding is Derived in the rows the proof reads too,
    // so no conflict rests on it, and r4's own read of x, which meets the unique Loan whatever x's initializer does, is its independent
    // error, as writes() meets the counter's Loan; at r5's readDeep() the read of pair meets the unique Loan, an error of its own, and Met's
    // second block still reports A4's Deep (Lim.run) for the shared Loan a write would meet; r6's ensure of x beside log's live Loan runs
    // only x's initializer, Derived, so no record. At rFind cx's slot is proved and its initializer is Derived, which decides nothing, and
    // the call's own write of clog under the shared Loan is the error. Fail-before (R5-M183): wipe() is a conflict; until Z7 the proof rested
    // on x's and pair's initializers, so useX() and readDeep() had no Loan problem.
    [Fact]
    public void AFindingsEffectsAreDerivedInTheProof()
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + """
                    public func wipe() => State.counter = Counter.init()
                    public func readDeep() -> i32
                        Lim.run()
                        return State.pair.1
                    public func d2()
                        let lc = counter.view()
                        wipe()
                        _ = writes()
                        inspect(lc)
                    public func r4()
                        let u = x.viewU()
                        let lc = counter.view()
                        _ = useX()
                        _ = writes()
                        u@follow = 1
                        inspect(lc)
                    public func r5()
                        let u = pair.0@uniq
                        let s = pair.1@ref
                        _ = readDeep()
                        u@follow = 1
                        inspect(s)
                    public func r6()
                        let ll = log.view()
                        let v = x.n
                        inspect(ll)
                struct Cache<T>
                    public group S
                        public var cx: Counter = S.makeX()
                        public var clog: Counter = Counter.init()
                        public func makeX() -> Counter
                            clog = Counter.init()
                            return Counter.init()
                        public func inspect<U>(value: ref/U) => ()
                        public func readsCxWritesClog()
                            _ = cx.n
                            clog = Counter.init()
                        public func rFind()
                            let lx = cx.view()
                            let ll = clog.view()
                            readsCxWritesClog()
                            inspect(lx)
                            inspect(ll)

                """);
        var program = c.BuildMir();
        program.Problems.Clear(); // The build's, without a finding.
        foreach (var (name, kind) in new[] { ("wipe", MirBodyKind.Fn), ("x", MirBodyKind.StaticInit), ("pair", MirBodyKind.StaticInit), ("cx", MirBodyKind.StaticInit) })
        {
            program.Bodies.ToArray().Single(x => x.Key.Kind == kind && x.Key.Decl?.Name == name).HasFinding = true;
        }

        Assert.Equal(
            ["d2: writes()", "r4: useX()", "r4: writes()", "r5: readDeep()", "r5: readDeep() OwnershipDepthLimit_Kd", "rFind: readsCxWritesClog()"],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd, DiagnosticCode.OwnershipDepthLimit_Kd]));
    }

    // V16 "F5 effects" (DECISIONS R4-M92): one body with M Loans on M mutable statics live across N rounds of eight calls, each to a function
    // writing another static, checks each call's keys once per effect root (A4's row, the root's two bits and its candidates): the work grows
    // linearly in N at M = 4 and within the bound's M × (holders) term in M at four rounds. A guard, not a regression: no problem arises.
    [Fact]
    public void EffectsScaleWithCallsAndStaticLoans()
    {
        static long Work(int n, int m)
        {
            var source = "group F\n«K:    public var m{0}: Counter = Counter.init()\n»" +
                string.Concat(Enumerable.Range(0, 8).Select(static j => $"    public var k{j}: i32 = 0\n    public func w{j}() => F.k{j} = 1\n")) +
                "    public func inspect<T>(value: ref/T) => ()\n    public func shape()\n«K:        let c{0} = m{0}.view()\n»" +
                "«N:" + string.Concat(Enumerable.Range(0, 8).Select(static j => $"        w{j}()\n")) + "»«K:        inspect(c{0})\n»";
            return Measured(EffectTypes + Expand(source, n, m) + Prelude).Work;
        }

        long[] inN = [.. new[] { 4, 8, 16 }.Select(static n => Work(n, 4))];
        long[] inM = [.. new[] { 8, 16, 32 }.Select(static m => Work(4, m))];
        output.WriteLine($"Calls 32, 64, 128 at M 4: work {string.Join(", ", inN)}; M 8, 16, 32 at 32 calls: work {string.Join(", ", inM)}");
        Assert.True(Grows(inN, 2), $"work in N {string.Join(", ", inN)}");
        Assert.True(Grows(inM, 4), $"work in M {string.Join(", ", inM)}");
    }

    // V16 (Z7b; D-957, PLAN G1166): A4's excluded query walks only where an initializer of a static every path passes a Borrow of may make
    // what a decision reads: cut's direct conflicts walk nothing (fail-before 3b692162b: Walked 8, a walk at every conflicting location with a
    // live Loan on a static). There it walks what the call reaches once a call: N calls of a chain of D members, whose tail ensures the proved
    // x beside L live Loans on log, which only x's initializer writes, walk N × D nodes whatever L is (the proved slot is left out), and A5's work is linear in N.
    [Fact]
    public void TheProofWalksOnlyWhereAProvedInitializerMayDecide()
    {
        Assert.Equal((0, "cut: writeLog(); cut: writeLog(); cut: writeLog(); cut: writeLog()"), Walked(
            """
                public func cut()
                    let lc = counter.view()
                    let ll = log.view()
                    writeLog()
                    writeLog()
                    writeLog()
                    writeLog()
                    inspect(lc)
                    inspect(ll)

            """));
        foreach (var (n, d, l) in new[] { (8, 16, 1), (16, 16, 1), (16, 32, 1), (16, 32, 8) })
        {
            Assert.Equal((n * d, string.Empty), Walked(Proofs(n, d, l)));
        }

        long[] inN = [.. new[] { 32, 64, 128 }.Select(static n => Measured(Prelude + EffectTypes + Proofs(n, 1, 1)).Work)];
        output.WriteLine($"N 32, 64, 128 proved sites: work {string.Join(", ", inN)}");
        Assert.True(Grows(inN, 2), $"work in N {string.Join(", ", inN)}");

        static string Proofs(int n, int d, int l)
            => string.Concat(Enumerable.Range(0, d).Select(i => $"    public func c{i}() -> i32 => {(i + 1 < d ? $"State.c{i + 1}()" : "State.x.n")}\n")) +
                Expand("    public func proofs()\n        let lx = x.view()\n«K:        let l{0} = log.view()\n»«N:        _ = c0()\n»        inspect(lx)\n«K:        inspect(l{0})\n»", n, l);

        // The nodes A4's excluded queries walked over a program's bodies, and its problems.
        static (int Walked, string Problems) Walked(string members)
        {
            var c = MirBuildTest.Compile(Prelude + EffectTypes + members);
            var program = c.BuildMir();
            var stratum = new Stratum(c.Types);
            stratum.Run(program);
            return (stratum.Walked, string.Join("; ", Problems(c, Sound(program), [.. LoanCodes, DiagnosticCode.Unsupported_Kd])));
        }
    }

    // V16 (R4-M92, Z7b): A5 with the effect rule on a program version it checked before allocates nothing: the effect roots, the Field
    // numbers, the activation stamps and A4's row keep their storage, each view's keys are A4's pooled row and a slot's its stored one, and
    // the passed fact's entries, arena and store and P and Q are pooled (the proofs of e10a, pA and loopA's loop).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmEffectRunAllocatesNothing()
    {
        var c = MirBuildTest.Compile(Prelude + EffectTypes + """
                public func e1(g: () -> i32) => counter.add(g())
                public func e6()
                    let g = counter.guard()
                    inspect(g)
                public func e8() => watch = Watch.init()
                public func e10a()
                    let lx = x.view()
                    let ll = log.view()
                    let v = x.n
                    inspect(lx)
                    inspect(ll)
                public func e16b()
                    let c = counter.view()
                    counter = Counter.init()
                    counter = Counter.init()
                    inspect(c)
                public func pA()
                    let lx = x.view()
                    let ll = log.view()
                    _ = useX()
                    inspect(lx)
                    inspect(ll)
                public func loopA(k: bool)
                    let lx = x.view()
                    let ll = log.view()
                    while k
                        _ = x.n
                    inspect(lx)
                    inspect(ll)

            """);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        var stratum = new Stratum(c.Types);
        Assert.Equal(0, AllocationMeasurement.Measure(() => stratum.Run(program)));
        Assert.Equal(4, Sound(program).Problems.All.ToArray().Count(static x => LoanCodes.Contains(x.Code) && x.Subject.Module == 0));
    }
}
