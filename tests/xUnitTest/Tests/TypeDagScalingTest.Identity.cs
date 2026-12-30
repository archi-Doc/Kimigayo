// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // R7-C3a (design review 1, B2): the identity classes are linear in the premises' distinct parts. A Tuple tree of depth d (d premises,
    // 2^d paths) and a chain of n identities cost nodes proportional to d and n; a cycle of n steps is found with no depth bound and
    // recorded once at the declaration (SPEC 8.2.3 Cycles). PLAN G925: a chain of n originals `si/Ai` (each its edge to its target),
    // directly and at a Function parameter beside `obj/Ai` (the meets read each original's slot), and its cycle are the same.
    [Theory]
    [InlineData("tree")]
    [InlineData("chain")]
    [InlineData("pairs")]
    [InlineData("pairsfn")]
    public void IdentityClassesAreLinearInThePremises(string shape)
    {
        var (small, large) = (Work(shape, 16), Work(shape, 32));
        Assert.True(large <= 2 * small, $"{shape}: {small} at 16, {large} at 32");

        static int Work(string shape, int n)
        {
            var c = MinimalEmissionTest.Analyze(IdentitySource(shape, n));
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // PLAN G2295: at an erased callee Fits asks MayUnify of a position whose Type varies by instance; a chain of 32 `[N of ..]` around U
    // against 32 `[1 of ..]` around i32, below the storage bound, unifies once along the chain (the attack's scale.tsv: depth 2 to 60, no
    // growth), and the result keeps y for each kind of callee. The function's nested signature has no formation of its result's `{0}`
    // (SPEC 15.3.4: no premise of the containing body), so its result is also refused there (`records`).
    [Theory]
    [InlineData("function", "func g<length N, U>(f: (ref/{1}) -> ref/{0}, y: uniq/{1}, z: {1})\n    let r = f(y@follow@ref)\n", "UnprovenOriginRelation_Kd ref/{0}; ")]
    [InlineData("requirement", "contract K<E>\n    func pick(self: ref/Self, e: ref{origin q}/{1}) -> ref{q}/E\nfunc g<length N, U, V>(h: ref/V, y: uniq/{1}, z: {1})\n    V is K<{0}>\n    let r = h.pick(y@follow@ref)\n", "")]
    [InlineData("virtual", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref{origin q}/{1}) -> ref{q}/T => $abort(\"no\")\nfunc g<length N, U>(h: objref/Base<{0}>, y: uniq/{1}, z: {1})\n    let r = h.pick(y@follow@ref)\n", "")]
    public void AnErasedFitOfALengthChainUnifiesOnce(string name, string declarations, string records)
    {
        _ = name;
        static string Chain(string length, string leaf) => string.Concat(Enumerable.Repeat($"[{length} of ", 32)) + leaf + new string(']', 32);
        var source = "func see<T>(t: ref/T) => ()\n" + declarations.Replace("{0}", Chain("N", "U"), StringComparison.Ordinal).Replace("{1}", Chain("1", "i32"), StringComparison.Ordinal) +
            "    y@follow = z@move\n    see(r@ref)\npublic func main() => ()\n";
        Assert.Equal(records.Replace("{0}", Chain("N", "U"), StringComparison.Ordinal) + "ComparisonLoanConflict_Kd y@follow = z@move", MirBorrowsTest.Records(source));
    }

    [Theory]
    [InlineData("cycle")]
    [InlineData("paircycle")]
    public void AnIdentityCycleIsFoundWithoutADepthBound(string shape)
        => Assert.Equal("1*InvalidConstraint_Kd", DiagnosticCorpus.RecordProfile(IdentitySource(shape, 70)));

    // SPEC 8.3.3 (PLAN G3983): a chain of n identities that only the argument of a projection closes, itself i64, has a finite expansion: its
    // classes are found to end in a number of rounds that does not grow with n (EndClasses), whichever premise stands first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChainClosedByAnArgumentEndsInLinearWork(bool back)
    {
        var (small, large) = (Work(back, 100), Work(back, 200));
        Assert.True(small >= 200 && large <= 2 * small, $"{small} at 100, {large} at 200");

        static int Work(bool back, int n)
        {
            var premises = Enumerable.Range(0, n).Select(i => $"    T{i} is Option<{(i + 1 < n ? $"T{i + 1}" : "U.(E<T0>).Out")}>\n").Append("    U.(E<T0>).Out is i64\n").Append("    U is E<T0>\n");
            var c = MinimalEmissionTest.Analyze($"contract E<X>\n    associate Out\nfunc f<{string.Concat(Enumerable.Range(0, n).Select(static i => $"T{i}, "))}U>(v: T0) -> i32\n" +
                string.Concat(back ? premises.Reverse() : premises) + "    return 0\npublic func main() -> ()\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // SPEC 8.3.3, Recursive Contracts (PLAN G2978): a chain of n Contracts `Ci<A>: Tree` with `Self.(Tree).Child is Ci+1<A>` is valid, and
    // closed to a ring it is one cycle, each member with its record. The walk over the declarations is iterative (n past every limit and
    // past a stack's depth), visits each Contract and each Constraint once, and is asked once a pass.
    [Theory]
    [InlineData("chain", 1000)]
    [InlineData("ring", 1000)]
    public void TheRecursiveContractsAreFoundInOneLinearWalk(string shape, int n)
    {
        var (small, large) = (Work(shape, n), Work(shape, 2 * n));
        Assert.True(small >= n && large <= 2 * small, $"{shape}: {small} at {n}, {large} at {2 * n}");

        static long Work(string shape, int n)
        {
            var c = MinimalEmissionTest.Analyze("contract Tree\n    associate Child\n" +
                string.Concat(Enumerable.Range(0, n).Select(i => $"contract C{i}<A>: Tree\n" + (i + 1 < n || shape == "ring" ? $"    Self.(Tree).Child is C{(i + 1) % n}<A>\n" : string.Empty))) +
                "public func main() => ()\n");
            Assert.Equal(shape == "ring" ? n : 0, CompilationTestHelper.PublishedErrors(c).Count(static x => x.Code == nameof(Kimi.DiagnosticCode.CyclicBinding_Kd)));
            return c.Binding.RecursionWork;
        }
    }

    // R7-C3 (F's C2 rulings 250 (1), 252, 255; SPEC 8.2.3): the premise fixpoint fails a chain of n premises before the bodies, one more
    // each round (written last premise first, the worst order: n rounds), so each premise's projection reads its failed side when its
    // record is made: the premise error at the declaration, on which each projection rests (23.1.2), never an Unknown judged before its premise
    // failed (d221bee0a: 2 InvalidConstraint_Kd and n - 1 UnprovenConstraint_Kd). check timed at n = 30, 60, 120: 2.7 to 5.0 s on both
    // sides, startup included (design §13.6).
    [Theory]
    [InlineData(30)]
    [InlineData(120)]
    public void APremiseChainFailsWithinTheFixpoint(int n)
        => Assert.Equal("1*InvalidConstraint_Kd", DiagnosticCorpus.RecordProfile(PremiseChainSource(n)));

    // e2-7 (G1406-43; SPEC 8.3.3, 23.1.2; ContractSolver W6): the chain above with a second use after its closures, `h(u)` needing
    // `T1 is K` where T1 is T0.(K).X: it reads T1's closure filing, whose frame read the failed `T0 is K` (T(G)'s build applies each
    // `Tk is T{k-1}.(K).X`), and rests on that failure as the first reader did, so the records are the first-use-only program's.
    [Theory]
    [InlineData(4)]
    [InlineData(30)]
    public void APremiseChainsClosureReadAgainRestsOnItsFailure(int n)
    {
        var source = PremiseChainSource(n).Replace("    associate X\n", "    associate X\nfunc h<A>(a: ref/A) -> i32\n    A is K\n    return 0\n")
            .Replace("(t: ref/T0)", "(t: ref/T0, u: ref/T1)").Replace("    return 0\npublic", "    let r = h(u)\n    return 0\npublic");
        Assert.Equal("1*InvalidConstraint_Kd", DiagnosticCorpus.RecordProfile(source));
    }

    // R7-C2c2 c2-5b2's perf fix (F's CC-66 B2; ContractSolver W6, W7): the chain above reads its failed premises, each read final, so
    // the view's identity table is Final and memoized, a read joining the limit its build wrote. Its work is the fixpoint's rounds
    // times the chain (each of the n rounds fails a premise, so the view's serial moves and the table is built once more over the
    // chain): quadratic, so doubling n at most quadruples it. Read Provisional, the table was rebuilt at every read as well, each
    // build reading every premise, and doubling n multiplied the work by 14.
    [Fact]
    public void AFailedPremiseChainsTableIsBuiltOncePerRound()
    {
        var (small, large) = (Work(30), Work(60));
        Assert.True(large <= 4 * small, $"{small} at 30, {large} at 60");

        static int Work(int n) => MinimalEmissionTest.Analyze(PremiseChainSource(n)).Binding.IdentityClassWork;
    }

    // R7-C3 b (F's V2a2/C3b ruling 3 C3; SPEC 8.6.1, 8.9.1): a Type with n conformances to one Contract declaration, `C<K0>` to `C<Kn-1>`,
    // each specified and each used once: a selection scans the Type's identities of that declaration (SelectConformance, one NamesReference
    // for each one not written as the reference), so a use and a specification cost n judgments and the program n^2, where dev's exact
    // key cost one each; the program is valid at every n (distinct concrete arguments never collide). Timed at n = 32 and 128 on both sides.
    [Theory]
    [InlineData(32)]
    [InlineData(128)]
    public void ConformancesToOneContractAreSelectedByOneScanEach(int n)
    {
        var keys = string.Concat(Enumerable.Range(0, n).Select(static i => $"struct K{i}\n"));
        var clauses = string.Concat(Enumerable.Range(0, n).Select(static i => $"    Self is C<K{i}>\n    associate C<K{i}>.Item is i32\n"));
        var uses = string.Concat(Enumerable.Range(0, n).Select(static i => $"func need{i}<T>(x: ref/T) -> i32\n    T is C<K{i}>\n    return 1\nlet n{i} = need{i}(m@ref)\n"));
        var c = MinimalEmissionTest.Analyze("contract C<E>\n    associate Item\n" + keys + "struct M\n" + clauses + "    public init() => ()\nlet m = M.init()\n" + uses + "let present = 1");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // PLAN G935 c3-2 (F's G935 ruling 74 C4; the Middle's G986 measure): `f<T0..Tn>(v: T0)` with `Ti is (Ti+1, Ti+1)` and a raw leaf. f's
    // declared retention (TyCtxt.Retains, which A5 reads at a call of f) views its signature as f's body sees it (Binding.Viewed), each
    // (part, depth) once (viewedParts): n + 1 distinct parts, not 2^n paths. Before the memo: n = 24 took seconds, n = 32 did not finish.
    [Theory]
    [InlineData(24)]
    [InlineData(32)]
    public void ADeclaredSignatureIsViewedOncePerPartAndDepth(int n)
    {
        var c = MinimalEmissionTest.Analyze(IdentitySource("rawtree", n));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.NotNull(c.Types.OwnRetains(f.SymbolOf()!));
    }

    // PLAN G2644 (SPEC 8.2.3): a Case payload whose premised Type is a Tuple tree of depth n (2^n paths), read in the body's scope
    // (Binding.PartTypeIn) and by the builder's Place: what a match on it adds to the same body without one, in Binding and the builder
    // together, is linear in n. `(_, _)` fits the payload only in the form that the premises give it, `_` in any; a payload bound to a local
    // walks the paths (PLAN G3438).
    [Theory]
    [InlineData("_")]
    [InlineData("(_, _)")]
    public void AMatchOnAPremisedPayloadIsLinearInItsPremises(string payload)
    {
        var work = new[] { 16, 32, 64 }.Select(n => Work(n, $"    match v\n        .A({payload}) => return 1\n        _ => return 0\n") - Work(n, "    return 0\n")).ToArray();
        Assert.True(work[1] > work[0] && MirBorrowsTest.Grows(work, 2), $"{payload}: {string.Join(' ', work)}");

        static long Work(int n, string body)
        {
            var source = IdentitySource("tree", n).Replace("func f<", "contract HasItem\n    associate Item\nenum En<T>\n    T is HasItem\n    A(T.(HasItem).Item)\n    B\nfunc f<T, ", StringComparison.Ordinal)
                .Replace("(v: T0) -> i32\n", "(v: En<T>) -> i32\n    T is HasItem\n    T.(HasItem).Item is T0\n", StringComparison.Ordinal).Replace("    return 0\n", body, StringComparison.Ordinal);
            var c = MirBuildTest.Compile(source);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            Assert.Empty(c.BuildMir().Findings);
            return c.Binding.IdentityClassWork + c.Binding.IdentityKeyWork + c.Binding.ContractPartWork + c.Binding.TermWalkWork;
        }
    }

    // R7-C3a (the provisional path's bound, Binding.TypeIdentity's contract): a table read under a Provisional availability (a Contract's
    // supplied identity) is rebuilt at each read, so its work is the reads times the view's premise nodes: linear in the uses, and in
    // the premises their own clauses' reads times their nodes.
    [Theory]
    [InlineData("uses", 2)]
    [InlineData("premises", 4)]
    public void ProvisionalIdentityWorkIsReadsTimesPremises(string grown, int factor)
    {
        var (small, large) = (Work(8, 8), grown == "uses" ? Work(16, 8) : Work(8, 16));
        Assert.True(large <= factor * small, $"{grown}: {small} at 8, {large} at 16");

        static int Work(int uses, int premises)
        {
            var parameters = string.Concat(Enumerable.Range(0, premises).Select(static i => $", U{i}"));
            var source = "contract K1\n    associate A\n    associate C\n    Self.(K1).A is Option<Self.(K1).C>\n" +
                $"func f<T{parameters}>(c: T.(K1).C) -> i32\n    T is K1\n    T.(K1).C is i32\n" +
                string.Concat(Enumerable.Range(0, premises).Select(static i => $"    U{i} is i32\n")) +
                string.Concat(Enumerable.Range(0, uses).Select(static i => $"    let x{i}: T.(K1).C = c\n")) + "    return 0\n";
            var c = MinimalEmissionTest.Analyze(source + "public func main() -> ()\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // PLAN G2790 A (F3, the memo rule): a table whose judgments read a `let` value of a body still being bound is not kept, so it is
    // rebuilt at each request while the body binds: n calls `keep<P.(K).X{r{i}}>(w{i}, d{i}.v)`, each reading its own `let` value, cost
    // the reads times the view's premise nodes, as the provisional path above: linear in the uses, and in the premises their own clauses'
    // reads times their nodes.
    [Theory]
    [InlineData("uses", 2)]
    [InlineData("premises", 4)]
    public void LetValueIdentityWorkIsReadsTimesPremises(string grown, int factor)
    {
        var (small, large) = (Work(8, 8), grown == "uses" ? Work(16, 8) : Work(8, 16));
        Assert.True(large <= factor * small, $"{grown}: {small} at 8, {large} at 16");

        static int Work(int uses, int premises)
        {
            var parameters = string.Concat(Enumerable.Range(0, premises).Select(static i => $", U{i}"));
            var source = "contract Has<E>\n    associate Z\ncontract K\n    associate X{origin step} is Has<ref{step}/i32>\n" +
                "struct D {origin p}\n    Self is Copy\n    public let v: ref{p}/i32\n    public init(v: ref{p}/i32) => self.v = v\n" +
                "func keep<T>(x: Option<ref{origin z}/T>, n: ref{origin k}/i32) -> ref{z}/i32\n    T is Has<ref{k}/i32>\n    return n\n" +
                $"func f<P{parameters}>(s0: ref/P) -> i32\n    P is K\n" +
                string.Concat(Enumerable.Range(0, premises).Select(static i => $"    U{i} is i32\n")) + "    var a: Array<i32> = [1, 2, 3]\n" +
                string.Concat(Enumerable.Range(0, uses).Select(static i => $"    let d{i}: D{{origin r{i}}} = D.init(a[0]@ref)\n    let w{i}: Option<ref/P.(K).X{{r{i}}}> = .None\n" +
                    $"    let q{i} = keep<P.(K).X{{r{i}}}>(w{i}, d{i}.v)\n")) + "    return 0\n";
            var c = MinimalEmissionTest.Analyze(source + "public func main() -> ()\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // R7-C2c2 c2-1 (design review 2, D): the premise supply's class keys cost one key per distinct Type a table compares and one scan per
    // class, n = 8, 32, 128. Linear in a chain of n parameter identities (one class of n + 1 members) and in the same class with a
    // Contract fact on each member (each member keyed, the class scanned once: 214, 286, 574; 342, 1,398, 17,142 while Representative
    // scanned per Type). A demand n projections deep under `U is T` is quadratic, the bound asserted (276, 912, 9,216): each prefix's fill moves the view's
    // serial, and the table and the view's entry are rebuilt at each serial, re-keying every fact the request indexes; R7-C2c3's fills
    // remove that term, and R7-C2e2 e2-1's kept entry does not: the same 276, 912 and 9,216 with it
    // (cubic while ClassKey kept no key: 11,285 at 8, 11,849,545 at 128). The programs are valid (SPEC 8.2.3, 8.3.2): CopyTree supplies Copy.
    // PLAN G1226: n selections over the sources T and i32 under `T is i32`, each source formed at SelectCommonType's intake, are linear
    // (SPEC 14.9.2 step 2).
    [Theory]
    [InlineData("parameters", 4)]
    [InlineData("members", 4)]
    [InlineData("depth", 16)]
    [InlineData("selections", 4)]
    public void ClassKeyWorkIsAKeyPerComparedType(string shape, int factor)
    {
        var (w8, w32, w128) = (Work(shape, 8), Work(shape, 32), Work(shape, 128));
        Assert.True(w32 <= factor * w8 && w128 <= factor * w32, $"{shape}: {w8} at 8, {w32} at 32, {w128} at 128");

        static long Work(string shape, int n)
        {
            var c = MinimalEmissionTest.Analyze(KeySource(shape, n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityKeyWork;
        }
    }

    // R7-E5 `same` (SPEC 8.2.3; BU-55): two projections of no class, `W.(K<X>).A` with X a Tuple tree of depth n over V and over U under `V is U`,
    // are compared once per distinct pair of parts (IdentityClasses.Same): each comparison is linear in its tree's depth, and T's two chains
    // of n supplied rows compare one pair of trees per level, so the program is at most quadratic in n (685 at 8, 2,017 at 16; 157 and 345 of
    // them the class keys'). One visit per path to a part is 2^n. The program is valid: the two rows `P<W.(K<X>).A>` are one Contract, so
    // `get` is one candidate. n stops at 16: another walk over the tree, not Same, is exponential (PLAN G1969).
    [Fact]
    public void ProjectionsOfASharedArgumentAreComparedOncePerPart()
    {
        var (small, large) = (Work(8), Work(16));
        Assert.True(large <= 4 * small, $"{small} at 8, {large} at 16");

        static long Work(int n)
        {
            var source = "contract K<B>\n    associate A\ncontract C0<X>: K<X>\ncontract P<X>\n    func get(self: ref/Self) -> i32\ncontract R0<W, X>: P<W.(K<X>).A>\n    W is C0<X>\n" +
                string.Concat(Enumerable.Range(1, n).Select(static i => $"contract C{i}<X>: C{i - 1}<(X, X)>\ncontract R{i}<W, X>: R{i - 1}<W, (X, X)>\n    W is C{i}<X>\n")) +
                $"func f<T, W, U, V>(t: ref/T) -> i32\n    V is U\n    W is C{n}<V>\n    T is R{n}<W, V>\n    T is R{n}<W, U>\n    return t.get()\npublic func main() -> ()\n    return\n";
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityKeyWork;
        }
    }

    // PLAN G1985 (DECISIONS R7-M306): retention asks each of f's n inputs against slot's Type in one view, whose n + 1 identities are a chain
    // of nested Types over `ref{o}/i32`. The classes with the Origins set aside are built once for the view's table (OriginsAside), so
    // the nodes added are linear in n (58 at 8, 106 at 16).
    [Fact]
    public void TheOriginsAsideClassesAreBuiltOncePerTable()
    {
        var (small, large) = (Work(8), Work(16));
        Assert.True(large <= 2 * small, $"{small} at 8, {large} at 16");

        static int Work(int n)
        {
            static string Each(int n, Func<int, string> part) => string.Concat(Enumerable.Range(1, n).Select(part));
            var c = MinimalEmissionTest.Analyze(RetentionTest.KeyedY + $"func f<X, V0{Each(n, static i => $", V{i}")}>(slot: uniq/X.(K<V{n}>).Y, u: ref{{origin o}}/i32" +
                Each(n, static i => $", y{i}: X.(K<Option<V{i - 1}>>).Y") + ") -> ()\n    V0 is ref{o}/i32\n" + Each(n, static i => $"    V{i} is Option<V{i - 1}>\n    X is K<V{i}>\n") +
                "    return\npublic func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            var bound = c.Binding.IdentityClassWork;
            Assert.StartsWith($"store 0: own {{0 Content, {n + 1} Value}}", RetentionTest.Declared(c, "f"), StringComparison.Ordinal);
            return c.Binding.IdentityClassWork - bound;
        }
    }

    // PLAN G1985 (DECISIONS R7-M306, the review's C1): a finite supply is read whole, once per table, however wide or deep
    // (RetentionTest.FiniteSupply: "wide" n inputs, "chain" n + 1 steps on two subjects). The answer is checked as well as the cost: f
    // keeps no y at 8 and 16, which a table cut at its bound (cheap, every pair one) would keep; the nodes added are linear in n.
    [Theory]
    [InlineData("wide")]
    [InlineData("chain")]
    public void AFiniteSupplyIsReadWholeOncePerTable(string shape)
    {
        var (small, large) = (Work(shape, 8), Work(shape, 16));
        Assert.True(large <= 2 * small, $"{shape}: {small} at 8, {large} at 16");

        static int Work(string shape, int n)
        {
            var c = MinimalEmissionTest.Analyze(RetentionTest.FiniteSupply(shape, n) + "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            var bound = c.Binding.IdentityClassWork;
            Assert.False(RetentionTest.KeepsLast(c), $"{shape} at {n} keeps y");
            return c.Binding.IdentityClassWork - bound;
        }
    }

    // PLAN G1985 (DECISIONS R7-M306, F's ruling 10): a supply past Binding.OriginsAsideBudget is read to the budget once per table and no
    // further, so a reading's cost is fixed: RetentionTest.FiniteSupply's "fan" is read whole at 8 levels (2^8 premises) and cut at 9 and
    // 12, where f's declared retention reads no answer from the Limited table (no rows: Unsupported), each at most twice the whole
    // reading's work: the table's nodes and the supplied premises read (IdentitySupplyWork), since the fan's upper levels supply Contract
    // premises alone, read without a node (nodes + reads: 1,554 + 2,046 at 8, 1,248 + 2,860 at 9, 13 + 4,097 at 12; the review's C2).
    [Fact]
    public void ASupplyPastTheBudgetIsReadToItOnce()
    {
        var (whole, past, further) = (Work(8), Work(9), Work(12));
        Assert.True(past <= 2 * whole && further <= 2 * whole, $"{whole} at 8, {past} at 9, {further} at 12");

        static long Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(RetentionTest.FiniteSupply("fan", n) + "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            var (nodes, reads) = (c.Binding.IdentityClassWork, c.Binding.IdentitySupplyWork);
            var declared = RetentionTest.Declared(c, "f");
            Assert.True((n > 8) == (declared == "limit"), $"fan {n}: {declared}");
            return c.Binding.IdentityClassWork - nodes + c.Binding.IdentitySupplyWork - reads;
        }
    }

    // PLAN G3285, G3417 (Binding.StatedClasses): what a callee's premises supply is read whole at its call, in one table and, for a family's clause,
    // one more that says it at each Origin applied: n premises on n Type parameters ("premises"), a chain of n Contracts below one parameter
    // ("links"), and a clause of a family whose attribute stands at n Origins ("applications") cost nodes linear in n. A callee without a clause of
    // a family pays nothing for that rule: each further application of one ("free") costs one node, and n of them no more than n plain associated Types
    // do ("plain"), each of which the walk of the bounds that a contract hands (Binding.HandedSignatures) reads as a declaration of its own, the family's
    // as one. At 8, 16 and 32: 589, 1,173, 2,341 premises; 22, 38, 70 links; 475, 859, 1,627 applications; 102, 110, 126 free; 150, 206, 318 plain.
    [Theory]
    [InlineData("premises")]
    [InlineData("links")]
    [InlineData("applications")]
    [InlineData("free")]
    public void WhatACalleesPremisesSupplyIsReadInLinearWork(string grown)
    {
        var (w8, w16, w32) = (Work(grown, 8), Work(grown, 16), Work(grown, 32));
        Assert.True(w8 != 0 && w16 <= 2 * w8 && w32 <= 2 * w16, $"{grown}: {w8} at 8, {w16} at 16, {w32} at 32");
        Assert.True(grown != "free" || (w16 - w8 == 8 && w32 - w16 == 16 && w32 <= Work("plain", 32)), $"{w8}, {w16}, {w32} for a family, {Work("plain", 32)} for plain associated Types");

        // The nodes that the call of h adds to g's.
        static int Work(string grown, int n) => Nodes(grown, n, "h<") - Nodes(grown, n, "// h<");

        static int Nodes(string grown, int n, string call)
        {
            string Each(Func<int, string> part) => string.Concat(Enumerable.Range(0, n).Select(part));
            string Links(string key) => $"    T is C0<{key}>\n";
            string Applied(string key) => $"    T is Fk<{key}>\n";
            var family = grown is "applications" or "free";
            var contracts = grown switch
            {
                "premises" => "contract Pr<V>: H\n    Self.(H).I is Fa<V>\n",
                "links" => Each(static i => $"contract C{i}<V>: H\n    Self.(H).I is C{i + 1}<V>\n") + $"contract C{n}<V>: Fa<V>\n",
                "plain" => $"contract Fam\n{Each(static i => $"    associate X{i}\n")}contract Fk<V>: Fam\n    associate M is Fa<V>\n",
                _ => $"contract Fam\n    associate X{{origin o}}\ncontract Fk<V>: Fam\n    associate {(grown == "free" ? "M" : "Fam.X{_}")} is Fa<V>\n",
            };
            var (parameters, premises) = grown == "premises" ? (Each(static i => $", T{i}"), (Func<string, string>)(key => Each(i => $"    T{i} is Pr<{key}>\n")))
                : (", T", grown == "links" ? Links : Applied);
            string Inputs(string origin) => family ? Each(i => $", q{i}: ref{{origin {origin}{i}}}/i32, s{i}: ref/T.(Fam).X{{{origin}{i}}}")
                : grown == "plain" ? Each(i => $", q{i}: ref{{origin {origin}{i}}}/i32, s{i}: ref/T.(Fam).X{i}") : string.Empty;
            var c = MinimalEmissionTest.Analyze("contract H\n    associate N\n    associate I\ncontract Fa<V>: H\n    Self.(H).N is V\n" + contracts +
                $"func h<A, B{parameters}>(k: uniq/A, v: B{Inputs("z")}) -> ()\n{premises("A")}    ()\n" +
                $"func g<{parameters[2..]}>(w: ref{{origin c}}/i32{Inputs("e")}) -> ()\n{premises("ref{c}/i32")}    var k = w\n" +
                $"    {call}ref{{c}}/i32, ref{{c}}/i32{parameters}>(k@uniq, w{(family || grown == "plain" ? Each(static i => $", q{i}, s{i}") : string.Empty)})\n    ()\n" +
                "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // R7-C2e2-2 (implementation review N3): a closure validator's read forms its view's entry over the scope's whole chain, once per
    // read. The agreement (SPEC 8.9.2) reads each scope with a projection identity premise: a struct with m Contract premises and n
    // methods, each with `T.(C).E is i32`, forms n + 1 entries of about m pairs, linear in n and in m (173, 333, 653 at n = 8, 16, 32;
    // 173, 309, 581 at m = 8, 16, 32). Disjointness (SPEC 8.9.1) reads b's view once per pair of 4 paths whose conditions name
    // distinct Types, over m identity premises: linear in m (94, 174, 334); an entry formed per fact of a's chain is quadratic in m.
    // The pairs over the library's; the programs are valid (SPEC 8.2.3, 8.9.1).
    [Theory]
    [InlineData("methods")]
    [InlineData("premises")]
    [InlineData("paths")]
    public void AClosureValidatorsReadIsLinearInItsChain(string grown)
    {
        var (w8, w16, w32) = (Work(grown, 8), Work(grown, 16), Work(grown, 32));
        Assert.True(w16 <= 2 * w8 && w32 <= 2 * w16, $"{grown}: {w8} at 8, {w16} at 16, {w32} at 32");

        static int Work(string grown, int n)
        {
            var (methods, premises) = grown == "methods" ? (n, 8) : (8, n);
            var parameters = string.Concat(Enumerable.Range(0, premises).Select(static i => $", A{i}"));
            var chain = string.Concat(Enumerable.Range(0, premises).Select(i => $"    A{i} is {(grown == "paths" ? "i32" : "C")}\n"));
            var body = grown == "paths" ?
                string.Concat(new[] { "i32", "string", "bool", "u8" }.Select(static (x, i) => $"    Self is L{i} when T is {x}\n")) +
                "    public func read(self: ref/Self, value: ref/i32) -> i32 => 1\n" :
                "    T is C\n" + string.Concat(Enumerable.Range(0, methods).Select(static i => $"    public func f{i}(self: ref/Self) -> ()\n        T.(C).E is i32\n        ()\n"));
            return Closure("contract C\n    associate E\ncontract P<X>\n    func read(self: ref/Self, value: ref/X) -> i32\n" +
                string.Concat(Enumerable.Range(0, 4).Select(static i => $"contract L{i}: P<i32>\n")) +
                $"struct W<T{parameters}>\n{chain}    var v: T\n{body}") - Closure(string.Empty);
        }

        static int Closure(string source)
        {
            var c = MinimalEmissionTest.Analyze(source + "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.ClosureIndexWork;
        }
    }

    // R7-C2c2 c2-5c (F's CC-36 C1, the review's probe): a view of m Contract facts over a completed projection (`Ai is
    // P<SrcI.(HasItem).Item>`) for n uses `x.size(1)` files their readings, its entry outside a Kept region formed again at each request:
    // Θ(m·(n+m)) closure index work, the identity domain's shape (the twin adds `W is i32`) and never above it; PLAN G1408 is its staged
    // reduction. Measured on 2c at 8, 16, 32: uses 2,538, 3,546, 5,562 (twin 2,926, 4,142, 6,574); facts 2,538, 7,242, 23,562 (twin
    // 2,926, 7,910, 24,790). O-639 (e) U2 (DECISIONS R7-M248): projection facts join the class domain, so the plain view builds classes
    // too (IdentityClassWork above 0), within the same factors as the twin's. The programs are valid (SPEC 8.2.3, 8.6.1: one candidate).
    [Theory]
    [InlineData("uses", 2)]
    [InlineData("facts", 4)]
    public void AViewWithProjectionFactsBuildsClasses(string grown, int factor)
    {
        var plain = new[] { 8, 16, 32 }.Select(n => Work(grown, n, string.Empty)).ToArray();
        var twin = new[] { 8, 16, 32 }.Select(n => Work(grown, n, "    W is i32\n")).ToArray();
        Assert.True(
            Within([.. plain.Select(static w => w.Index)], factor) && plain.Zip(twin).All(static p => p.First.Index <= p.Second.Index) &&
            plain.Concat(twin).All(static w => w.Classes > 0) && Within([.. plain.Select(static w => w.Classes)], factor) && Within([.. twin.Select(static w => w.Classes)], factor),
            $"{grown}: {string.Join(", ", plain)} (twin {string.Join(", ", twin)}) at 8, 16, 32 (closure index work, identity class work)");

        static bool Within(int[] work, int factor) => work[1] <= factor * work[0] && work[2] <= factor * work[1];

        static (int Index, int Classes) Work(string grown, int n, string identity)
        {
            var (uses, facts) = grown == "uses" ? (n, 8) : (8, n);
            var parameters = string.Concat(Enumerable.Range(0, facts).Select(static i => $", A{i}"));
            var premises = string.Concat(Enumerable.Range(0, facts).Select(static i => $"    A{i} is P<SrcI.(HasItem).Item>\n"));
            var body = string.Concat(Enumerable.Range(0, uses).Select(static i => $"    let r{i} = x.size(1)\n"));
            var c = MinimalEmissionTest.Analyze("contract HasItem\n    associate Item\nstruct SrcI\n    Self is HasItem\n    associate HasItem.Item is i32\n" +
                "    public init() => ()\ncontract P<T>\n    func size(self: ref/Self, v: T) -> i32\n" +
                $"func g<T, W{parameters}>(x: ref/T) -> i32\n{premises}    T is P<SrcI.(HasItem).Item>\n{identity}{body}    return 0\n" +
                "public func main() -> ()\n    return\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return (c.Binding.ClosureIndexWork, c.Binding.IdentityClassWork);
        }
    }

    // R7-C2c2 c2-2 (design review N1): an extension round per identity row a walk records, the key changing between rounds. M3's clause
    // `Self.(Tree).Child.(Tree).Alias is Self.(Tree).Child`, supplied at every `T.(Tree).Child...` link, joins each `.(Tree).Alias` of the
    // demand `T` + n times `.(Tree).Child.(Tree).Alias` to a shorter chain. e2-7 (G1406-9 to G1406-11, SPEC 8.2.3; the owner's decision
    // of 11-27, (a); G1406-38): a closure is a function of (root, G), and CloseAsked closes each prefix of the demand, whose first walk
    // joins two prefix Types: at most two rounds more per `.(Tree).Child.(Tree).Alias` of the demand (measured 2n + 2: 10, 18, 34).
    // Valid (SPEC 8.2.3 grounds, 8.3.2): the demand is `T` + n times `.(Tree).Child`, which is M3, so Copy.
    [Fact]
    public void ExtensionRoundsAreLinearInTheKeyChanges()
    {
        var (w4, w8, w16) = (Rounds(4), Rounds(8), Rounds(16));
        Assert.True(w8 - w4 <= 8 && w16 - w8 <= 16, $"{w4} at 4, {w8} at 8, {w16} at 16");

        static long Rounds(int n)
        {
            var demand = "T" + string.Concat(Enumerable.Repeat(".(Tree).Child.(Tree).Alias", n));
            var c = MinimalEmissionTest.Analyze(ContractChain.Expand("contract Tree[70]\n    associate Child is Tree\n    associate Alias is Tree\ncontract M3[70]: Tree, Copy\n" +
                "    Self.(Tree).Child is M3\n    Self.(Tree).Child.(Tree).Alias is Self.(Tree).Child\n" +
                $"func twice<T>(value: {demand}) -> ({demand}, {demand})\n    T is M3\n    return (value, value)\npublic func main() -> ()\n    return\n"));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityRounds;
        }
    }

    // A class, so a collection, of its own, which runs beside the others (LongestCollectionsFirst).
    public sealed class RoundLimitTests
    {
        // PLAN G881 with G881b (the owner's O-321 (b); SPEC 8.3.3 Limits, 23.1.1): the extension rounds end at
        // Binding.PremiseClosureLimit. Pq's path equation `Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up` (allowed) supplies one deeper
        // identity a round through row (5)'s mate, so with Inner supplied at `T` + 2k times `.(Pq).Next` + `.(Pq).Up` the request for
        // `T.(Pq).Up is Inner` is proven (valid: SPEC 8.3.2, 8.2.3) and its mate walks grow with the cube of k (asserted within x16 per x2).
        // e2-7 (G1406-9 to G1406-11, SPEC 8.2.3; the owner's decision of 11-27, (a); G1406-38): a closure is a function of (root, G), and
        // one closure serves each Dec component of T(G) (R7-C2c3 k32fix: row (5) at its root walks the component's projection members),
        // so two closures (f's for `T`, `T.(Pq).Next`, `T.(Pq).Next.(Pq).Next` and `T.(Pq).Up`; Pq's for `Self`, `Self.(Pq).Up`,
        // `Self.(Pq).Next.(Pq).Up` and their chains) spend the budget at every k, whoever asks, and each prefix of the premise past
        // `T.(Pq).Next.(Pq).Next` takes one round: 2 rounds more per k. A found row stands (8.3.3), so
        // the request is proven through k = limit + 2 (spm-a's program; G1406-19, G1406-20). With Inner at the odd depth
        // 2 (limit + 2) - 1 (invalid: the equation's stride is 2, 8.2.3) or nowhere (invalid) it is refused at the limit: the limit's one
        // Resource record at the use, naming the limit, and no Proof or Language record. A call that does not stand at the Origins of its use is asked in
        // the selection's view too (SPEC 10.1), a scope with closures of its own, so its rounds are made twice. They are the closures that spend the budget
        // (at the odd depth also `T.(Pq).Next.(Pq).Up`'s, Inner's class) times the limit and the prefixes', beside those of Pq's own chain
        // (PLAN G2978: a finite chain past the limit), which are not counted.
        [Fact]
        public void ExtensionRoundsEndAtTheRoundLimit()
        {
            const int Limit = Kimi.Compiler.Binding.PremiseClosureLimit;
            var (p4, p8, p16, edge, past) = (Proven(4), Proven(8), Proven(16), Proven(Limit + 1), Proven(Limit + 2));
            Assert.True(p8.Rounds - p4.Rounds == 8 && p16.Rounds - p8.Rounds == 16, $"rounds {p4.Rounds}, {p8.Rounds}, {p16.Rounds}; {edge.Rounds}, {past.Rounds} past the limit");
            Assert.True(p8.Work <= 16 * p4.Work && p16.Work <= 16 * p8.Work, $"mate work {p4.Work}, {p8.Work}, {p16.Work} at 4, 8, 16; {edge.Work} at the edge");
            const int Odd = (2 * (Limit + 2)) - 1;
            Refused(Source(Odd), 2 * ((2 * Limit) + (Odd - 2)));
            Refused(Source(0), 2 * Limit);

            static (long Rounds, long Work) Proven(int k)
            {
                var c = MinimalEmissionTest.Analyze(Source(2 * k));
                Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
                return (c.Binding.IdentityRounds, c.Binding.IdentityMateWork);
            }

            static void Refused(string source, long rounds)
            {
                var c = MinimalEmissionTest.Analyze(source);
                var record = Assert.Single(CompilationTestHelper.PublishedErrors(c));
                Assert.Equal(nameof(Kimi.DiagnosticCode.AnalysisLimit_Kd), record.Code);
                Assert.Contains(Limit.ToString(System.Globalization.CultureInfo.InvariantCulture), record.Message, StringComparison.Ordinal);
                Assert.Equal(source.IndexOf("need(x)", StringComparison.Ordinal), record.Span.Start);
                Assert.True(Kimi.DiagnosticEntries.TryGet(Kimi.DiagnosticCode.AnalysisLimit_Kd, out var entry) && entry.Category == Kimi.Diagnostics.DiagnosticCategory.Resource);
                var contracts = MinimalEmissionTest.Analyze(source[..source.IndexOf("func f<", StringComparison.Ordinal)] + "public func main() => ()\n");
                Assert.Equal(rounds, c.Binding.IdentityRounds - contracts.Binding.IdentityRounds);
            }

            // Inner supplied at `depth` of Pq's chain; 0: nowhere.
            static string Source(int depth)
                => ContractChain.Expand("contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\n" +
                    "func need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n" +
                    (depth == 0 ? string.Empty : $"    T{string.Concat(Enumerable.Repeat(".(Pq).Next", depth))}.(Pq).Up is Inner\n") +
                    "    need(x)\npublic func main() -> ()\n    return\n");
        }
    }

    // PLAN G881 (design review B3): ContractSolver's row (5) work (IdentityMateWork: a class's members scanned once per table, mates
    // walked) over c2-1's `members` shape (one class of n + 1 parameters, no projection mate), n projection mates of one parameter
    // (`Ti.(Outer3).Next.(Mid).Next is U`) and n chained two-link identities (`V{i-1}.(R).A.(R2).B is Vi`, each link's rows from its
    // mate, whose root's from its own: the walk nests n deep). Valid (SPEC 8.2.3, 8.3.2): U is Inner, Vn is R. A parameter-only class
    // costs one scan per table (linear). With projection mates the measured term is quadratic (mates 158, 1,154, 16,658; chained 126,
    // 642, 8,466 at 4, 16, 64): each of the O(n) requests through the class walks its n mates, since before the capability phase a
    // request keeps no rows; R7-C2e2's Closure(scope), which holds a view's rows across requests, removes the requests factor.
    [Theory]
    [InlineData("members", 4)]
    [InlineData("mates", 16)]
    [InlineData("chained", 16)]
    public void MateWorkIsLinearInTheClassAndQuadraticInMatesAndChains(string shape, int factor)
    {
        var (w4, w16, w64) = (Work(shape, 4), Work(shape, 16), Work(shape, 64));
        Assert.True(w16 <= factor * w4 && w64 <= factor * w16, $"{shape}: {w4} at 4, {w16} at 16, {w64} at 64");

        static long Work(string shape, int n)
        {
            var c = MinimalEmissionTest.Analyze(MateSource(shape, n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityMateWork;
        }
    }

    // PLAN G881b: the rounds of ContractSolver's fixpoint (EnumerateRounds) and its mate walks over a ladder of n cycles through one
    // parameter, each needing the last one's row (`T is L0`, `T.(L{i-1}).X.(M{i}).Next is T`: T is Li only once it is L{i-1}), so a
    // request for T walks about n rounds. Valid (SPEC 8.2.3 Cycles and grounds, 8.3.2): T is Ln. The rounds are linear in n (measured
    // 12, 20, 36 at 2, 4, 8); the mate walks are rounds x mates x a round's walks, asserted at x8 per x2 (measured 83, 323, 1,667).
    // The library and a chain of identities walk no second round; projection mates of one class defer each other (each is open
    // while it walks the others), a constant number of rounds whatever their number (measured 4 at 4 and at 16 mates: the first
    // request's rows are kept, and one closure serves the mates' Dec component, R7-C2c3 k32fix).
    [Fact]
    public void CycleRoundsAreBoundedByTheRowsThroughTheCycle()
    {
        var (r2, r4, r8) = (Rounds(LadderSource(2)), Rounds(LadderSource(4)), Rounds(LadderSource(8)));
        Assert.True(r4.Rounds <= 2 * r2.Rounds && r8.Rounds <= 2 * r4.Rounds && r4.Work <= 8 * r2.Work && r8.Work <= 8 * r4.Work, $"rounds {r2.Rounds}, {r4.Rounds}, {r8.Rounds}; mate work {r2.Work}, {r4.Work}, {r8.Work} at 2, 4, 8");
        var (m4, m16, c16, e) = (Rounds(MateSource("mates", 4)).Rounds, Rounds(MateSource("mates", 16)).Rounds, Rounds(MateSource("chained", 16)).Rounds, Rounds(string.Empty).Rounds);
        Assert.True(e == 0 && c16 == 0 && m16 == m4, $"mates {m4}, {m16}; chained {c16}; empty {e}");

        static (long Rounds, long Work) Rounds(string source)
        {
            var c = MinimalEmissionTest.Analyze(source.Length == 0 ? "public func main() -> ()\n    return\n" : source);
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return (c.Binding.EnumerateRounds, c.Binding.IdentityMateWork);
        }

        static string LadderSource(int n)
            => string.Concat(Enumerable.Range(0, n).Select(static i => $"contract L{i}\n    associate X is M{i + 1}\ncontract M{i + 1}\n    associate Next is L{i + 1}\n")) +
                $"contract L{n}\nfunc needL<X>(x: ref/X)\n    X is L{n}\n    return\nfunc f<T>(t: ref/T)\n    T is L0\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    T.(L{i}).X.(M{i + 1}).Next is T\n")) +
                "    needL(t)\npublic func main() -> ()\n    return\n";
    }

    // R7-C2c2 c2-4a (design RB3; rulings 151, 156): the identity table's work along a chain of binding grounds is linear in the chain:
    // `T is B<U1>`, ..., `Un is L`, `V is T.(C).X` grounds `T.(C).X` through n uses of B's binding, one ground per projection node.
    // Measured at n = 4 and 8: the base's walk below it (the nested well-formedness the descent reaches, its own unit) is exponential
    // past about 16, so the row stays where the base allows; the closure limit (PremiseClosureLimit) waits for that fix.
    [Fact]
    public void AGroundChainsTableWorkIsLinearInTheChain()
    {
        var (small, large) = (Work(4), Work(8));
        Assert.True(large <= 2 * small, $"{small} at 4, {large} at 8");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(GroundChainSource(n));
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityClassWork;
        }
    }

    // O-639 (e) A2: own-selection reads along a conditional chain. B conforms to C when its argument's binding is i32 and binds it, so
    // `T.(C).X` at `T is B^n<L>` is i32 by n nested reads (SPEC 8.2.3 Projections, 8.8.2; valid, n below PremiseClosureLimit). The program
    // writes no projection fact, so BindingGrounds grounds nothing: the reads come from ContractTypeCore's arm on the signature's `T.(C).X`
    // and from the premises' formation judgments (each level's `… is C` proves its condition). Each (projection, member) is read once per
    // read in progress. ProjectionSpecification's route (O-639 (e) A4-2) asks each level again from every reader, and no gate answer is
    // kept across gate calls, so the reads are quartic: 45 at n = 4, 414 at n = 8, 4,556 at n = 16, under 16 times per doubling (the
    // owner's O-689 (12-10): the keep store is deleted and this bound restated from 4 times).
    // Reads repeated at every level (each read's instances read again in its caller's range) cost about 2^(n + 1). w8 >= 8: a program no
    // gate reaches would pass 0 <= 0.
    [Fact]
    public void OwnSelectionReadsAlongAConditionalChainGrowAtMostSixteenfoldPerDoubling()
    {
        var (w8, w16) = (Work(8), Work(16));
        Assert.True(w8 >= 8, $"{w8} at 8: no gate read the chain");
        Assert.True(w16 <= 16 * w8, $"{w8} at 8, {w16} at 16");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(ConditionalChainSource(n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OwnSelectionReads;
        }
    }

    // O-639 (e) A2: own-selection reads along a crossing chain. B2 conforms to C when both arguments' bindings are i32 and binds its first,
    // and each level crosses the two chains (`Ui is B2<Ui+1, Vi+1>`, `Vi is B2<Vi+1, Ui+1>`), so every level's two projections are read
    // under two sibling frames (SPEC 8.2.3 Projections, 8.8.2: each level's conditions hold down to L's i32; valid, n below
    // PremiseClosureLimit). w sums the reads of every gate call. A gate call reads 4n - 2 (a read that cut nothing answers in a frame whose
    // reads in progress use no pair more often), but the gate calls grow about 2^n: 298 at n = 4 and 7218 at n = 8, so w is 680 and 25416.
    // They come from ContractTypeCore's Member arm under the conformance-condition proofs (each premise's `… is B2<…>` proves its
    // conditions), not from A2's reads. Explicit until PLAN G1896 cures those gate calls, its bound unchanged; then a default test:
    // w8 <= 5 * w4 (a quadratic count, 40 and 144 by 2n (n + 1)), and w4 >= 4, since a program no gate reaches would pass 0 <= 0. The chain
    // is measured at n = 4 and 8, not 16: the program's compile time grows past this class's budget on the trunk itself (cross16 past 60 s).
    [Fact(Explicit = true)]
    public void OwnSelectionReadsAlongACrossingChainAreQuadratic()
    {
        var (w4, w8) = (Work(4), Work(8));
        Assert.True(w4 >= 4, $"{w4} at 4: no gate read the chains");
        Assert.True(w8 <= 5 * w4, $"{w4} at 4, {w8} at 8");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(CrossingChainSource(n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OwnSelectionReads;
        }
    }

    // O-639 (e) A2 c2b: one gate call's own-selection reads and records along the crossing chain (the row above sums every gate call). A
    // gate call reads 4n - 2: 14 at n = 4, 30 at n = 8. Uk and Vk are one class with two constructed members, so records made once per
    // frame rebuilt a binary tree of frames under each reuse (164 records at n = 4, 3700 at n = 8); a cut-free answer is read once per
    // walk. Reads under 5 times and records at most 8 times per doubling (OE-192 (a)); four reads at n = 4, since a program no gate
    // reaches would pass 0 < 0.
    [Fact]
    public void OneGateCallReadsACrossingChainOncePerWalk()
    {
        var (four, eight) = (Peak(4), Peak(8));
        Assert.True(four.Reads >= 4, $"{four} at 4: no gate read the chains");
        Assert.True(eight.Reads < 5 * four.Reads && eight.Entries <= 8 * four.Entries, $"{four} at 4, {eight} at 8");

        static (int Reads, int Entries) Peak(int n)
        {
            var c = MinimalEmissionTest.Analyze(CrossingChainSource(n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.OwnSelectionPeak;
        }
    }

    // O-639 (e) A2 c2r (OE-302 item 3): the selection grounds a written binding as formed (FormedBinding; SPEC 8.6.3, 8.6.1 Finality).
    // Each D_k's binding D_(k-1)<D_(k-1)<T>.Item>.Item names two projections, so a ground read as written (HeadBinding) is formed again
    // by ContractTypeCore at every level, each projection through the Member arm's gate with a new spelling of its subject. On
    // TypeHeightLimitTest's r2-in form (`struct E<T>`, `T is Dn<i32>.Item`; valid), as written: 1151 gate calls at n = 4 (518 of them the
    // Member arm's; r3-in's form 19.7M, nearly all the Member arm's), past 60 s at n = 6; as formed: 27 at n = 4 to 10 (none the Member
    // arm's; r3-in's 55, 39 of them). Fail-first: with HeadBinding as the selection's ground (c2 before the cure) this row read 1151 at
    // 4 and failed in 2.2 s. At most 16n + 16 gate calls (the owner's O-689 (12-10): with ProjectionSpecification's route, O-639 (e) A4-2,
    // and no gate answer kept across gate calls, 80 at n = 4 and 112 at n = 8; restated from 16n), checked at 4 before 8 runs; at least
    // one at 4, since a program no gate reaches would pass 0 <= 80.
    [Fact]
    public void GateCallsOnADoublingProgramGrowAtMostLinearlyInItsDepth()
    {
        var four = GateCalls(4);
        Assert.True(four is >= 1 and <= (16 * 4) + 16, $"{four} at 4");
        var eight = GateCalls(8);
        Assert.True(eight <= (16 * 8) + 16, $"{four} at 4, {eight} at 8");

        static int GateCalls(int n)
        {
            var source = TypeHeightLimitTest.Doubling(n) + $"struct E<T>\n    T is D{n}<i32>.Item\n    D{n}<D{n}<i32>.Item>.Item is Sealed\n" +
                "    var v: i32\n    public func get(self: ref/Self) -> i32\n        return self.v\npublic func main() => ()\n";
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.GateCalls;
        }
    }

    // G1406-18 N1 (e2-7 R3.1): ReadingOf's key scan over the pass's readings, k scopes with one reading each (k = 8, 32, 128): each
    // function asks the closure of `T.(K).A`, whose Contract clause makes it `T.(K).B` (SPEC 8.2.3's grounds; `U is i32` is a written
    // identity), so its return reads R(A) with A not empty. The programs are valid (SPEC 8.2.3). Predicted before any run on 5c-3:
    // quadratic, about k^2 / 2 readings compared per pass (every reading of the pass is scanned, ForgetClosures clears them per pass
    // and publication only), about 16 times per factor 4 of k, so the linear bound fails. Predicted on 5e (keyed by scope first,
    // identityReadingHeads): linear, c * k + d, c the comparisons of one function's reads against its own scope's readings (about one
    // per read after its first) and d >= 0 the readings outside the k functions, so w32 <= 4 * w8 and w128 <= 4 * w32 hold. The
    // functions are g0, g1, ...: `f32` and `f64` name Types.
    [Fact]
    public void ReadingKeysAreScannedPerScope()
    {
        var (w8, w32, w128) = (Work(8), Work(32), Work(128));
        Assert.True(w32 <= 4 * w8 && w128 <= 4 * w32, $"{w8} at 8, {w32} at 32, {w128} at 128");

        static long Work(int k)
        {
            var functions = string.Concat(Enumerable.Range(0, k).Select(static i => $"func g{i}<T, U>(x: ref/T.(K).A) -> ref/T.(K).B\n    T is K\n    U is i32\n    return x\n"));
            var c = MinimalEmissionTest.Analyze("contract K\n    associate A\n    associate B\n    Self.(K).A is Self.(K).B\n" + functions + "public func main() => ()\n");
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return c.Binding.IdentityReadingWork;
        }
    }

    // R7-C2c3 (the landing plan's section 7; RP8 times these rows in a T slot). A Window like the one SPEC 8.3.3 showed, valid (win-v: T is Window
    // supplies `T.Next.Head is Option<T.Head>`, a ground, so the `let` holds and the program is accepted), and its invalid twin (win-i:
    // `T.Next.Next.Head` against `Option<T.Head>` needs `T.Head is Option<T.Head>`, a side identical with a proper part of the other,
    // Refuted by 8.2.3 Decomposition: its one record at the `let`). Each closes within the bound, so no closure is Limited (no
    // AnalysisLimit_Kd); the rounds are exact (IdentityRounds): 4 and 8 since the k32fix closes each Dec component once (FileClosure;
    // (B+U) without it measured 12 and 15). K5' measured 3 and 5 without the binding fills' scope writes; K5' left the landing (F's
    // C2C3-42; c3-3 deletes fills 1, 2 and 8 with its read). PLAN G2978 (SPEC 8.3.3): a Window that requires itself is an error, so Window is
    // a finite chain and the numbers above are history: probe adds 1 and 3 rounds to its Contracts', measured alike with this text on the
    // compiler before G2978 and after it. Since Q-1726 a lone call that falls is asked in both, at the Origins of its use and in the
    // selection's view (SPEC 10.1), with closures of its own in each: win-i's 3 are made twice.
    [Theory]
    [InlineData("win-v", "nextHead", ".(Window).Next", 1, "")]
    [InlineData("win-i", "next2Head", ".(Window).Next.(Window).Next", 6, "NoApplicableOverload_Kd")]
    public void TheWindowClosesWithinTheRoundBound(string row, string member, string next, int rounds, string codes)
    {
        var source = ContractChain.Expand("contract Window[9]\n    Self.(Window).Next.(Window).Head is Option<Self.(Window).Head>\n    associate Next is Window\n" +
            $"    associate Head\n    func {member}(self: ref/Self) -> ref/Self{next}.(Window).Head\nfunc probe<T>(t: ref/T) -> i32\n    T is Window\n" +
            $"    let a: ref/Option<T.(Window).Head> = t.{member}()\n    return 0\npublic func main() -> ()\n    return\n");
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(codes, string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code)));
        var contracts = MinimalEmissionTest.Analyze(source[..source.IndexOf("func probe<", StringComparison.Ordinal)] + "public func main() => ()\n");
        var found = c.Binding.IdentityRounds - contracts.Binding.IdentityRounds;
        Assert.True(rounds == found, $"{row}: {found} rounds beside the Contracts' {contracts.Binding.IdentityRounds}");
    }

    // R7-C2c3 (section 7's N-key x N-holder row; RP8 times it): K's clauses `Self.(K).Xi is Option^i<Self>` for i = 1..N, each `T.(K).Xi`
    // asked by a `let` at `Option^i<T>` (valid: K's clause at T, a ground; SPEC 8.2.3, 8.3.2). {K} joins the N classes into one Dec, so
    // row (5) walks N members at each of N roots: predicted N^2 mate work, so at most 4 times per doubling, the rounds no worse; N = 8,
    // 16 and 32, each doubling asserted before the next program is formed.
    [Fact]
    public void DecWalksAreQuadraticInTheKeysOfOneHolder()
    {
        var (w8, w16) = (Work(8), Work(16));
        Assert.True(w16.Rounds <= 4 * w8.Rounds && w16.Mates <= 4 * w8.Mates, $"rounds {w8.Rounds}, {w16.Rounds}; mate work {w8.Mates}, {w16.Mates} at 8, 16");
        var w32 = Work(32);
        Assert.True(w32.Rounds <= 4 * w16.Rounds && w32.Mates <= 4 * w16.Mates, $"rounds {w8.Rounds}, {w16.Rounds}, {w32.Rounds}; mate work {w8.Mates}, {w16.Mates}, {w32.Mates} at 8, 16, 32");

        static (long Rounds, long Mates) Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(Source(n));
            Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
            return (c.Binding.IdentityRounds, c.Binding.IdentityMateWork);
        }

        static string Option(int i, string inner) => string.Concat(Enumerable.Repeat("Option<", i)) + inner + new string('>', i);

        static string Source(int n)
            => "contract K\n" + string.Concat(Enumerable.Range(1, n).Select(static i => $"    associate X{i}\n")) +
                string.Concat(Enumerable.Range(1, n).Select(static i => $"    Self.(K).X{i} is {Option(i, "Self")}\n")) +
                "func f<T>(t: ref/T" + string.Concat(Enumerable.Range(1, n).Select(static i => $", x{i}: ref/T.(K).X{i}")) + ")\n    T is K\n" +
                string.Concat(Enumerable.Range(1, n).Select(static i => $"    let a{i}: ref/{Option(i, "T")} = x{i}\n")) +
                "    return\npublic func main() -> ()\n    return\n";
    }

    // R7-C2c3 (SPEC 8.3.3 Limits): no source of these rows reaches Binding.LinkRowLimit, nor does a Contract over its own argument, whose
    // refused Constraint supplies nothing (PLAN G3606). A finite supply that doubles at each of twelve Contracts reaches it a fixed number of times a
    // use (nothing formed over a cut walk is kept, so each use walks again).
    [Fact]
    public void OnlyASupplyPastTheRowLimitIsCut()
    {
        string[] sources = [MateSource("mates", 64), MateSource("chained", 64), KeySource("members", 64), IdentitySource("pairs", 16), PremiseChainSource(16), GroundChainSource(8), ConditionalChainSource(8), CrossingChainSource(6), Uses(16, "contract K12<A, B>\n    A is K12<Self, Option<B>>\n")];
        Assert.All(sources, static x => Assert.Equal(0, Cuts(x)));
        var doubling = "contract K0<A, B>\n" + string.Concat(Enumerable.Range(1, 12).Select(static i => $"contract K{i}<A, B>\n    A is K{i - 1}<A, Option<B>>\n    A is K{i - 1}<A, (B, i32)>\n"));
        var (one, many) = (Cuts(Uses(1, doubling)), Cuts(Uses(16, doubling)));
        Assert.True(one > 0 && many > one && many <= 16 * one, $"{one} at 1 use, {many} at 16");

        static int Cuts(string source) => MinimalEmissionTest.Analyze(source).Binding.LinkCuts;

        static string Uses(int n, string contracts)
            => "contract G\n" + contracts + "func needG<X>() -> ()\n    X is G\n    ()\nfunc f<T>() -> ()\n    T is K12<T, i32>\n" +
                string.Concat(Enumerable.Repeat("    needG<T>()\n", n)) + "public func main() => ()\n";
    }

    private static string MateSource(string shape, int n)
    {
        if (shape == "members")
        {
            return KeySource(shape, n);
        }

        if (shape == "mates")
        {
            var roots = string.Join(", ", Enumerable.Range(0, n).Select(static i => $"T{i}"));
            var premises = string.Concat(Enumerable.Range(0, n).Select(static i => $"    T{i} is Outer3\n    T{i}.(Outer3).Next.(Mid).Next is U\n"));
            return "contract Inner\n    associate F\ncontract Mid\n    associate Next is Inner\ncontract Outer3\n    associate Next is Mid\n" +
                "func need<X>(x: ref/X)\n    X is Inner\n    return\n" +
                $"func f<{roots}, U>(u: ref/U)\n{premises}    need(u)\npublic func main() -> ()\n    return\n";
        }

        var parameters = string.Join(", ", Enumerable.Range(0, n + 1).Select(static i => $"V{i}"));
        var chain = string.Concat(Enumerable.Range(1, n).Select(static i => $"    V{i - 1}.(R).A.(R2).B is V{i}\n"));
        return ContractChain.Expand($"contract R[{2 * n}]\n    associate A is R2\ncontract R2[{2 * n}]\n    associate B is R\nfunc needR<X>(x: ref/X)\n    X is R[0]\n    return\n" +
            $"func f<{parameters}>(v: ref/V{n})\n    V0 is R\n{chain}    needR(v)\npublic func main() -> ()\n    return\n");
    }

    private static string KeySource(string shape, int n)
    {
        var levels = shape == "depth" ? n : 1; // the Contracts supply the deepest projection of the demand, and no more
        var copies = $"contract Tree[{levels}]\n    associate Child is Tree\ncontract CopyTree[{levels}]: Tree, Copy\n    Self.(Tree).Child is CopyTree\n";
        if (shape == "selections")
        {
            var joins = string.Concat(Enumerable.Range(0, n).Select(static i => $"    let r{i} = if c => a else => b\n"));
            return $"func f<T>(c: bool, a: T, b: i32) -> i32\n    T is i32\n{joins}    return r0\npublic func main() -> ()\n    return\n";
        }

        if (shape is "parameters" or "members")
        {
            var parameters = string.Join(", ", Enumerable.Range(0, n + 1).Select(static i => $"T{i}"));
            var chain = string.Concat(Enumerable.Range(1, n).Select(static i => $"    T{i} is T{i - 1}\n"));
            var facts = shape == "members" ? string.Concat(Enumerable.Range(1, n).Select(static i => $"    T{i} is Tree\n")) : string.Empty;
            return ContractChain.Expand(copies + $"func twice<{parameters}>(value: T{n}.(Tree).Child) -> (T{n}.(Tree).Child, T{n}.(Tree).Child)\n" + chain + facts +
                "    T0 is CopyTree\n    return (value, value)\npublic func main() -> ()\n    return\n");
        }

        var demand = "U" + string.Concat(Enumerable.Repeat(".(Tree).Child", n));
        return ContractChain.Expand(copies + $"func twice<T, U>(value: {demand}) -> ({demand}, {demand})\n    U is T\n    T is CopyTree\n    return (value, value)\n" +
            "public func main() -> ()\n    return\n");
    }

    private static string IdentitySource(string shape, int n)
    {
        var binders = shape.StartsWith("pair", StringComparison.Ordinal) ? Enumerable.Range(0, n).Select(static i => $"s{i}/A{i}") : Enumerable.Empty<string>();
        var parameters = string.Join(", ", binders.Concat(Enumerable.Range(0, n + 1).Select(static i => $"T{i}")));
        var premises = shape switch
        {
            "tree" => Enumerable.Range(0, n).Select(static i => $"    T{i} is (T{i + 1}, T{i + 1})\n"),
            "rawtree" => Enumerable.Range(0, n).Select(static i => $"    T{i} is (T{i + 1}, T{i + 1})\n").Append($"    T{n} is raw/u8\n"),
            "chain" => Enumerable.Range(0, n).Select(static i => $"    T{i} is T{i + 1}\n").Append($"    T{n} is i32\n"),
            "pairs" => Enumerable.Range(0, n).Select(static i => $"    s{i} is ref\n    T{i} is s{i}/A{i}\n    A{i} is T{i + 1}\n").Append($"    T{n} is i32\n"),
            "pairsfn" => Enumerable.Range(0, n).Select(static i => $"    s{i} is obj\n    T{i} is (s{i}/A{i}) -> i32\n    T{i} is (obj/A{i}) -> i32\n    A{i} is T{i + 1}\n")
                .Append($"    T{n} is i32\n"),
            "paircycle" => Enumerable.Range(0, n).Select(static i => $"    s{i} is ref\n    T{i} is s{i}/A{i}\n    A{i} is T{i + 1}\n").Append($"    T{n} is T0\n"),
            _ => Enumerable.Range(0, n).Select(static i => $"    T{i} is Option<T{i + 1}>\n").Append($"    T{n} is Option<T0>\n"),
        };

        return $"func f<{parameters}>(v: T0) -> i32\n" + string.Concat(premises) + "    return 0\npublic func main() -> ()\n    return\n";
    }

    // A chain of n premises `Tk is T{k-1}.(K).X` over a failed root, `T0 is i32` beside `T0 is K` (APremiseChainFailsWithinTheFixpoint).
    private static string PremiseChainSource(int n)
    {
        var parameters = string.Join(", ", Enumerable.Range(0, n + 1).Select(static i => $"T{i}"));
        var chain = string.Concat(Enumerable.Range(1, n).Reverse().Select(static k => $"    T{k} is T{k - 1}.(K).X\n"));
        return $"contract K\n    associate X\nfunc f<{parameters}>(t: ref/T0) -> i32\n    T0 is i32\n    T0 is K\n" + chain + "    return 0\n" +
            "public func main() -> ()\n    return\n";
    }

    private static string GroundChainSource(int n)
    {
        var parameters = string.Join(", ", Enumerable.Range(1, n).Select(static i => $"U{i}"));
        var links = string.Concat(Enumerable.Range(1, n - 1).Select(static i => $"    U{i} is B<U{i + 1}>\n"));
        return "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\n" +
            "struct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\n" +
            $"func f<T, {parameters}, V>(x: ref/V) -> i32\n    T is B<U1>\n{links}    U{n} is L\n    V is T.(C).X\n    return 0\n" +
            "public func main() -> ()\n    return\n";
    }

    private static string ConditionalChainSource(int n)
        => "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\nstruct B<A>\n    A is C\n    Self is C when A.(C).X is i32\n" +
            $"        associate C.X is A.(C).X\nfunc use<T>(x: T.(C).X) -> i32\n    T is C\n    T is {string.Concat(Enumerable.Repeat("B<", n))}L{new string('>', n)}\n" +
            "    return x@move\npublic func main() => ()\n";

    private static string CrossingChainSource(int n)
    {
        var parameters = string.Concat(Enumerable.Range(1, n).Select(static i => $", U{i}, V{i}"));
        var links = string.Concat(Enumerable.Range(1, n - 1).Select(static i => $"    U{i} is B2<U{i + 1}, V{i + 1}>\n    V{i} is B2<V{i + 1}, U{i + 1}>\n"));
        return "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n" +
            "struct B2<A1, A2>\n    A1 is C\n    A2 is C\n    Self is C when A1.(C).X is i32, A2.(C).X is i32\n        associate C.X is A1.(C).X\n" +
            $"func use<T, W{parameters}>(x: T.(C).X, y: W.(C).X) -> i32\n    T is C\n    W is C\n    T is B2<U1, V1>\n    W is B2<V1, U1>\n{links}" +
            $"    U{n} is L\n    V{n} is L\n    return x@move\npublic func main() => ()\n";
    }
}
