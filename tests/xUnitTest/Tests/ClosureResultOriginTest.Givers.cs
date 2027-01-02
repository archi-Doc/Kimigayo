// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Linq;
using Xunit;

namespace XunitTest;

// SPEC 15.6.4, 15.8.2 (PLAN G3188, G3506): a body has a callable from each condition that it may assume, whatever holds the condition, so whoever reaches the body supplies what the
// callable may store by its contract (Binding.Supply).
public partial class ClosureResultOriginTest
{
    private const string Handed = "Option<(ref{p}/i32, uniq/ref{q}/i32, Option<ref{q}/ref{p}/i32>) -> ()>";

    private const string Named = "contract Gn\n    associate F\nstruct Nm<A, Q, W>\n    Self is Gn\n    associate Gn.F is Option<(A, uniq/Q, W) -> ()>\n    public let n: i32\n";

    // The conditions of a holder: the callable is an argument of the Contract, or a side of an identity, itself or by a projection.
    private const string ByArgument = "T is Gv<Option<(A, uniq/Q, W) -> ()>>";

    private const string ByIdentity = "T is Ga; T.F is Option<(A, uniq/Q, W) -> ()>";

    private const string ByProjection = "T is Ga; T.F is Nm<A, Q, W>.(Gn).F";

    private const string ByParameter = "T is Ga; V is Rm<A, Q, W>; T.F is V.F";

    private const string ByParent = "T is Zq<A, Q, W>";

    private const string Asks = "contract Go<A, Q, W>\n    func go(self: ref/Self, x: A, s: uniq/Q, w: W)\nfunc run<T is Go<A, Q, W>, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    t.go(x@move, s, w@move)\n";

    private const string Give = "        match self.t.give()\n            .Some(let c) => c(x@move, s, w@move)\n            .None => ()\n";

    private const string Holds = "    public let t: T\n    public init(t: T, x: ref/A, q: ref/Q, w: ref/W) => self.t = t@move\n";

    // A Type that conforms to Stage by a Callable condition, and a function that asks that conformance.
    private const string Step = "contract Stage\nstruct Step<F, X>\n";

    private const string StepFields = "    public let f: F\n    public let x: X\n    public init(f: F, x: X)\n        self.f = f@move\n        self.x = x@move\n";

    private const string Asked = "func mk<K is Stage>(k: K) -> i32\n    return 1\n";

    // Who holds the condition: the Container of the member called, the conforming Type or the conformance's path.
    private const string CallsBox = "let h = Box.init(bag@move, z@ref, y@ref, g@ref)\n            h.call(z, y@uniq, g)";

    private const string AsksWp = "let h = Wp.init(bag@move, z@ref, y@ref, g@ref)\n            run(h@ref, z, y@uniq, g)";

    private const string BuildsBk = "let h = Bk.init(bag@ref, z, y@uniq, g)";

    // A Type that is Go by two ways, the first by a condition that names the callable; the second follows.
    private const string TwoWays = $"contract Go1<A, Q, W>: Go<A, Q, W>\ncontract Go2<A, Q, W>: Go<A, Q, W>\n{Asks}struct Wp<T, A, Q, W>\n{Holds}    Self is Go1<A, Q, W> when {ByArgument}\n";

    // Each condition at each place where one may stand. Before, the twins without the clause of b and o were accepted, and what those up to `abdeep` read was freed (0 for 41, O0 and O2); the
    // givers of the others give no callable, by which nothing is stored.
    public static TheoryData<string, string, string, string> Givers => new()
    {
        { "gvbox", "Gv", Box(ByArgument), CallsBox },
        { "gvwhen", "Gv", ByPath(ByArgument), AsksWp },
        { "gvcls", "Gv", ByType(ByArgument), AsksWp },
        { "gabox", "Ga", Box(ByIdentity), CallsBox },
        { "gawhen", "Ga", ByPath(ByIdentity), AsksWp },
        { "gacls", "Ga", ByType(ByIdentity), AsksWp },

        // A member that serves two paths, each of which proves the condition (SPEC 15.6.4).
        {
            "paths", "Gv", $"{TwoWays}    Self is Go2<A, Q, W> when {ByArgument}\n" +
                $"    public func go(self: ref/Self, x: A, s: uniq/Q, w: W)\n        {ByArgument}\n{Give}", AsksWp
        },

        // The bound of an associated Type, and a clause of the Contract on its own parameter.
        {
            "ass", "Gv", "contract Gg<A, Q, W>\n    associate G\n    Self.G is Gv<Option<(A, uniq/Q, W) -> ()>>\n    func g(self: ref/Self) -> ref/Self.G\n" +
                "struct Hb<B is Gv<Option<(A, uniq/Q, W) -> ()>>, A, Q, W>\n    Self is Gg<A, Q, W>\n    associate G is B\n    public let bag: B\n" +
                "    public init(bag: B, x: ref/A, q: ref/Q, w: ref/W) => self.bag = bag@move\n    public func g(self: ref/Self) -> ref/B => self.bag@ref\n" +
                "func callit<T is Gg<A, Q, W>, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    match t.g().give()\n        .Some(let c) => c(x@move, s, w@move)\n        .None => ()\n",
            "let hb = Hb.init(bag@move, z@ref, y@ref, g@ref)\n            callit(hb@ref, z, y@uniq, g)"
        },
        {
            "con", "Gv", "contract Rz<T is Gv<Option<(A, uniq/Q, W) -> ()>>, A, Q, W>\n    func go(self: ref/Self, t: ref/T, x: A, s: uniq/Q, w: W)\n" +
                "struct Rr<T is Gv<Option<(A, uniq/Q, W) -> ()>>, A, Q, W>\n    Self is Rz<T, A, Q, W>\n    public let n: i32\n    public init(t: ref/T, x: ref/A, q: ref/Q, w: ref/W) => self.n = 0\n" +
                "    public func go(self: ref/Self, t: ref/T, x: A, s: uniq/Q, w: W)\n        match t.give()\n            .Some(let c) => c(x@move, s, w@move)\n            .None => ()\n" +
                "func rz<R is Rz<T, A, Q, W>, T, A, Q, W>(r: ref/R, t: ref/T, x: A, s: uniq/Q, w: W)\n    r.go(t, x@move, s, w@move)\n",
            "let r = Rr.init(bag@ref, z@ref, y@ref, g@ref)\n            rz(r@ref, bag@ref, z, y@uniq, g)"
        },

        // The Container's clause read by a constructor, one that hands back what it stored, a destructor, an heir's call, and with the callable inside another Type.
        { "ctor", "Gv", Built(ByArgument), BuildsBk },
        {
            "ctorq", "Gv", "struct Bq<T is Gv<Option<(A, uniq/Q, W) -> ()>>, A, Q, W>\n    public let q: Q\n    public init(t: ref/T, x: A, q: Q, w: W)\n        var s = q@move\n" +
                "        match t.give()\n            .Some(let c) => c(x@move, s@uniq, w@move)\n            .None => ()\n        self.q = s@move\n",
            "let h = Bq.init(bag@ref, z, y, g)\n            y = h.q"
        },
        {
            "dein", "Gv", "struct Bz<T is Gv<Option<(A, uniq/Q, W) -> ()>>, A is Copy, Q, W is Copy> {origin r}\n    public let t: T\n    public let x: A\n    public var s: uniq{r}/Q\n    public let w: W\n" +
                "    public init(t: T, x: A, s: uniq{r}/Q, w: W)\n        self.t = t@move\n        self.x = x\n        self.s = s\n        self.w = w\n" +
                "    drop\n        match self.t.give()\n            .Some(let c) => c(self.x, self.s@follow@uniq, self.w)\n            .None => ()\n",
            "if o@follow == 2\n                let h = Bz.init(bag@move, z, y@uniq, g)"
        },
        {
            "heir", "Gv", $"open {Box(ByArgument)}struct Bd<T is Gv<Option<(A, uniq/Q, W) -> ()>>, A, Q, W>: Box<T, A, Q, W>\n    public init(t: T, x: ref/A, q: ref/Q, w: ref/W): base(t@move, x, q, w) => ()\n",
            "let h = Bd.init(bag@move, z@ref, y@ref, g@ref)\n            h.call(z, y@uniq, g)"
        },
        {
            "hold", "Hd", Box("T is Gv<Hd<(A, uniq/Q, W) -> ()>>").Replace("give()", "give().f", StringComparison.Ordinal), CallsBox
        },
        {
            "sub", "Ga", "contract Id\n    associate Me\nstruct Idp<X>\n    Self is Id\n    associate Me is Option<X>\n    public let n: i32\n" + Box("T is Ga; Idp<(A, uniq/Q, W) -> ()>.(Id).Me is T.F"), CallsBox
        },

        // The callable by a projection that is one as written, through another one, inside another Type, on the other side, and behind a second conformance.
        { "pidbox", "Ga", Named + Box(ByProjection), CallsBox },
        { "prjid", "Ga", Named + ByType(ByProjection), AsksWp },
        { "pidwhen", "Ga", Named + ByPath(ByProjection), AsksWp },
        { "pidctor", "Ga", Named + Built(ByProjection), BuildsBk },
        { "pidrev", "Ga", Named + ByType("T is Ga; Nm<A, Q, W>.(Gn).F is T.F"), AsksWp },
        { "pid2", "Ga", Named + "struct Nn<A, Q, W>\n    Self is Gn\n    associate Gn.F is Nm<A, Q, W>.(Gn).F\n    public let n: i32\n" + ByType("T is Ga; T.F is Nn<A, Q, W>.(Gn).F"), AsksWp },
        { "pidnest", "Ga", Named.Replace("is Option<(A, uniq/Q, W) -> ()>", "is (A, uniq/Q, W) -> ()", StringComparison.Ordinal) + ByType("T is Ga; T.F is Option<Nm<A, Q, W>.(Gn).F>"), AsksWp },
        {
            "pidfar", "Ga", Named + ByType(ByProjection) + "struct Wq<U is Go<A, Q, W>, A, Q, W>\n    Self is Go<A, Q, W>\n    public let u: U\n    public init(u: U, x: ref/A, q: ref/Q, w: ref/W) => self.u = u@move\n" +
                "    public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.u.go(x@move, s, w@move)\n",
            "let h = Wp.init(bag@move, z@ref, y@ref, g@ref)\n            let h2 = Wq.init(h@move, z@ref, y@ref, g@ref)\n            run(h2@ref, z, y@uniq, g)"
        },

        // By a projection of a parameter, which only the use's argument binds to a callable.
        { "abid", "Ga", Bound("Option<(A, uniq/Q, W) -> ()>") + KeptBox(ByParameter, "    public func call"), KeptCall("h.call(") },
        { "abidblk", "Ga", "contract Mk\n" + Bound("Option<(A, uniq/Q, W) -> ()>") + KeptBox(string.Empty, $"    Self is Mk when {When(ByParameter)}\n        public func call"), KeptCall("h.call(") },
        { "abidwhen", "Ga", Asks + Bound("Option<(A, uniq/Q, W) -> ()>") + KeptByPath(ByParameter), KeptCall("run(h@ref, ") },
        { "abcon", "Ga", Asks + Bound(null) + KeptByPath(ByParameter), KeptCall("run(h@ref, ") },
        {
            "abchain", "Ga", Asks + "contract Hf\n    associate G\nstruct Mid<A, Q, W>\n    Self is Hf\n    associate Hf.G is Option<(A, uniq/Q, W) -> ()>\n    public let n: i32\n" + Bound("Mid<A, Q, W>.(Hf).G") + KeptByPath(ByParameter),
            KeptCall("run(h@ref, ")
        },
        { "abdeep", "Ga", Asks + Bound("(A, uniq/Q, W) -> ()").Replace("f: Self.F", "f: Option<Self.F>", StringComparison.Ordinal) + KeptByPath("T is Ga; V is Rm<A, Q, W>; T.F is Option<V.F>"), KeptCall("run(h@ref, ") },

        // By the reference to a parent of the Contract that the condition names (SPEC 8.8.3).
        { "parent-container", "Zq", Box(ByParent), CallsBox },
        { "parent-type", "Zq", ByType(ByParent), AsksWp },
        { "parent-path", "Zq", ByPath(ByParent), AsksWp },
        { "parent-of-a-parent", "Zr", "contract Zr<A, Q, W>: Zq<A, Q, W>\n" + ByType("T is Zr<A, Q, W>"), AsksWp },
        { "parent-function", "Zq", "func callit<T is Zq<A, Q, W>, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    match t.give()\n        .Some(let c) => c(x@move, s, w@move)\n        .None => ()\n", "callit(bag@ref, z, y@uniq, g)" },

        // Behind twenty conformances whose condition stands at the last alone, and behind twelve that are reached by two Types each but for the middle one: finite, and read to the end.
        { "chain", "Gv", Chain(20, false), "let h: P<St, ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = P.init(z@ref, y@ref, g@ref)\n            asks(h@ref, z, y@uniq, g)" },
        { "wide", "Gv", Chain(12, true), "let h: P<St, ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = P.init(z@ref, y@ref, g@ref)\n            asks(h@ref, z, y@uniq, g)" },
    };

    [Theory]
    [MemberData(nameof(Givers))]
    public void WhatAConditionHandsOnIsSuppliedWhereverItStands(string form, string giver, string types, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", GiverProgram(string.Empty, giver, types, use), "UnprovenOriginRelation_Kd: return f@move()");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", GiverProgram("    b outlives o\n", giver, types, use), string.Empty);
    }

    // SPEC 15.6.1, 15.6.4 step 3, 10.7 (PLAN G3188; `rp-g3188/s/seam`): what a Callable condition leaves to the body is owed by the body and never proven by what the use supplies, whatever holds the
    // condition and whichever is declared first. By a clause of the Container around the callee (`around`) the use owes nothing: whoever formed that Type did.
    [Theory]
    [InlineData("cond", "", "func mk<F is Callable<(X) -> i32>, X>(f: F, x: X) -> i32\n    return 1\n", "mk(g@move, x)")]
    [InlineData("clause", "contract Stage\nstruct Step<F is Callable<(X) -> i32>, X>\n    Self is Stage\n" + StepFields, Asked, "mk(Step.init(g@move, x))")]
    [InlineData("when", Step + "    Self is Stage when F is Callable<(X) -> i32>\n" + StepFields, Asked, "mk(Step.init(g@move, x))")]
    public void WhatACallableLeavesToTheBodyIsNeverSupplied(string form, string type, string callee, string call)
    {
        const string Bound = "let g: (ref{r}/i32) -> i32 = f@move";
        AssertLeft(form, type + LocalOriginClauseTest.InkType, callee, $"var rSlot: Option<Ink{{origin r}}> = .None\n    {Bound}\n    return {call}\n", $"UnprovenOriginRelation_Kd: {Bound}");
    }

    [Fact]
    public void ACallByWhatTheContainerAssumesOwesNothingForIt()
        => AssertLeft(
            "around",
            "struct Host<F is Callable<(X) -> i32>, X>\n    public let f: F\n    public init(f: F, x: ref/X) => self.f = f@move\n    public func run(self: ref/Self, x: X) -> i32 => 1\n",
            string.Empty,
            "var g = f@move\n    return Host.init(g@move, x@ref).run(x)\n",
            "UnprovenOriginRelation_Kd: return Host.init(g@move, x@ref).run(x) | UnprovenConstraint_Kd: return Host.init(g@move, x@ref).run(x)");

    // SPEC 15.6.4 ("what these paths bring counts only where each of them proves it"): one member serves two ways, by a source of callables and by a mark. Where the source has the mark, both
    // hold and the member can use no callable, as the second gives none; without it the first holds alone.
    [Theory]
    [InlineData("    Self is Mk\n", "")]
    [InlineData("", "UnprovenOriginRelation_Kd: return f@move()")]
    public void WhatSeveralPathsBringIsSuppliedOnlyWhereEachBringsIt(string mark, string records)
    {
        const string Bag = "struct Bag {origin p, origin q}\n";
        var source = GiverProgram(string.Empty, "Gv", $"contract Mk\n{TwoWays}    Self is Go2<A, Q, W> when T is Mk\n    public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => ()\n", AsksWp);
        CompilationTestHelper.AssertRecordsAtLines($"mark: {mark}", source.Replace(Bag, Bag + mark, StringComparison.Ordinal), records);
    }

    // SPEC 8.3.2: a body that assumes an `or` can prove neither operand, as there is no case analysis, so it has a callable by none, and the use supplies none. The one operand is `gvbox`'s condition.
    [Fact]
    public void ADisjunctionHandsOnNoCallable()
        => CompilationTestHelper.AssertRecordsAtLines("or", GiverProgram(string.Empty, "Gv", $"contract Mk\nfunc callit<{ByArgument} or Mk, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    return\n", "callit(bag@ref, z, y@uniq, g)"), string.Empty);

    // A use reads what may lead to a callable alone (Binding.PublishLeading): Types that grow for ever in what does not are never read (`other`, `forks`), nor where the callable relates
    // nothing (`free`, `value`, `borrow`). One that does lead there ends in a located limit (SupplyHeight): the program is VALID, and `borrow` is the way out.
    [Theory]
    [InlineData("other", "")]
    [InlineData("forks", "")]
    [InlineData("free", "")]
    [InlineData("value", "")]
    [InlineData("borrow", "")]
    [InlineData("static", "Unsupported_Kd: need(h)")]
    public void ASupplyThatGrowsIsReadOnlyWhereItLeadsToACallable(string form, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Growing(form), records);

    // The supply of a use is one least fixed point over the conditions that lead to a callable, each once (Binding.Supply): n conformances free of conditions, each reached by two paths of the
    // Type a level above, 2n levels; read path by path the work doubles per level. Zc's clause alone names a callable, by which all of them are read (n = 10 to 40, asserted). Where that
    // callable relates nothing, they are read for what the use owes alone.
    [Fact]
    public void ASupplyReadsEachConditionOnce()
    {
        int[] sizes = [10, 20, 40];
        var (both, owed) = (sizes.Select(static n => Work(n, "(ref{static}/i32) -> ()")).ToArray(), sizes.Select(static n => Work(n, "(ref/i32) -> ()")).ToArray());
        Assert.True(owed[0] > 0 && MirBorrowsTest.Grows(owed, 2.5) && MirBorrowsTest.Grows(both, 2.5) && both[^1] > owed[^1], $"{string.Join(' ', both)}; owed alone {string.Join(' ', owed)}");

        static long Work(int n, string callable)
        {
            string Each(int count, Func<int, string> text) => string.Concat(Enumerable.Range(0, count).Select(text));
            var c = CompilationTestHelper.ParseSuccess(
                "contract P\ncontract K\n    associate A is P\ncontract Has\n    associate One\n    associate Two\ncontract P1: P\nstruct E<L>\n    Self is P\n    Self is K\n    associate A is E<L>\n" +
                "struct S0<L>\n    Self is Has\n    associate One is E<L>\n    associate Two is E<L>\n" +
                "struct Wx<T is Has>\n    Self is P\n    Self is P1 when T.One is K, T.Two is K\n        func f1(self: ref/Self) => ()\n" +
                Each(n, static i => $"struct X{i}<T is Has>\n    Self is K\n    associate K.A is Wx<T>\n") +
                Each((2 * n) - 1, i => $"struct S{i + 1}<L>\n    Self is Has\n    associate One is X{(2 * (i + 1)) % n}<S{i}<L>>\n    associate Two is X{((2 * (i + 1)) + 1) % n}<S{i}<L>>\n") +
                $"struct Zc<F is Callable<{callable}>>\n    Self is P\n    public init(f: F) => ()\nfunc need<T is K>(t: ref/Option<T>)\n    return\n" +
                $"func k(h: ref/Option<X0<S{(2 * n) - 1}<ref/i32>>>)\n    need(h)\npublic func main() => ()\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // What leads to a callable is read of each declaration once (Binding.PublishLeading; PLAN G3188), in whatever order they stand: a chain of n conformances, or of n bindings, whose last alone
    // names a callable, from its end or against its direction, where read round by round it took n of them (n = 20 and 80).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatLeadsToACallableIsReadOfEachDeclarationOnce(bool bindings)
    {
        var (few, many) = (Work(20, false), Work(80, false));
        Assert.Equal(60, many - few);
        Assert.Equal((few, many), (Work(20, true), Work(80, true)));

        int Work(int n, bool against)
        {
            var types = Enumerable.Range(0, n + 1).Select(i => (bindings, i == n) switch
            {
                (false, false) => $"struct S{i}<T>\n    Self is G{i} when T is G{i + 1}\n",
                (false, true) => $"struct S{i}<F, A, Q>\n    Self is G{i} when F is Callable<(A, uniq/Q) -> ()>\n",
                (true, false) => $"struct S{i}<T is G{i + 1}>\n    Self is G{i}\n    associate G{i}.F is Option<T.(G{i + 1}).F>\n",
                _ => $"struct S{i}<A, Q>\n    Self is G{i}\n    associate G{i}.F is Option<(A, uniq/Q) -> ()>\n",
            });
            var c = CompilationTestHelper.ParseSuccess(string.Concat(Enumerable.Range(0, n + 1).Select(i => $"contract G{i}\n{(bindings ? "    associate F\n" : string.Empty)}")) +
                string.Concat(against ? types : types.Reverse()) + "public func main() => ()\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // `use` hands a callable that asks `c outlives a`: with no premise, and with it, the declarations first and last.
    private static void AssertLeft(string form, string type, string callee, string use, string records)
    {
        foreach (var (premise, expected) in new[] { (string.Empty, records), ("    x outlives a\n", string.Empty) })
        {
            var body = $"func use {{origin a}} (f: (ref{{a}}/i32) -> i32, x: ref/i32) -> i32\n{premise}    {use}";
            CompilationTestHelper.AssertRecordsAtLines($"{form} {premise}", $"{type}{callee}{body}public func main() => ()\n", expected);
            CompilationTestHelper.AssertRecordsAtLines($"{form} {premise}, the use first", $"{body}{callee}{type}public func main() => ()\n", expected);
        }
    }

    private static string Growing(string form)
    {
        // `lead`: the callable that every condition of the circle asks of F, if any; else Zc alone asks one.
        var lead = form switch { "free" => "() -> ()", "value" => "(i32) -> ()", "borrow" => "(ref/i32) -> ()", "static" => "(ref{static}/i32) -> ()", _ => null };
        var (f, arg, slot) = lead is null ? (string.Empty, string.Empty, string.Empty) : (", F", $", {lead}", $", F is Callable<{lead}>");
        int[] ways = form == "forks" ? [0, 1] : [0];
        string Each(Func<int, string> text) => string.Concat(ways.Select(text));
        return "contract Mk\ncontract J\ncontract J2: J\ncontract K1\n" + Each(static i => $"    associate N{i}\n    Self.N{i} is J\n") + "contract Has\n    associate It\n" +
            "struct St {origin p}\n    Self is Mk\n    public let v: ref{p}/i32\nstruct Se\n    Self is J\n    public let n: i32\n" +
            Each(i => string.Concat(new[] { 1, 2 }.Select(k => $"struct G{k}{i}<T{slot}>\n    Self is Mk\n    Self is Has\n    associate Has.It is P{k}<G{k}{i}<T{f}>{f}>\n    public let n: i32\n"))) +
            $"struct S<U is Has{f}>\n    public let n: i32\n    Self is J when U is Mk{slot}\n    Self is J2 when U.It is K1{slot}\n" +
            string.Concat(new[] { 1, 2 }.Select(k => $"struct P{k}<T{slot}>\n    Self is K1\n{Each(i => $"    associate K1.N{i} is S<G{3 - k}{i}<T{f}>{f}>\n")}    public let n: i32\n")) +
            (form == "other" ? "struct Zc<F is Callable<(ref/i32) -> ()>>\n    Self is K1\n    associate K1.N0 is Se\n    public init(f: F) => ()\n"
                : $"struct Zc<F is Callable<{lead ?? "() -> ()"}>>\n    Self is J\n    public init(f: F) => ()\n") +
            $"func need<T is K1>(t: ref/T)\n    return\nfunc k(h: ref/P1<St{arg}>)\n    need(h)\npublic func main() => ()\n";
    }

    // The program of the first theory: `use` stands in a nested body, where z, b's value, y, a slot at t.s, g, which relates the two, and bag, which gives a callable that stores z in y, are in
    // scope. The giver names the callable by its reference (Gv; Hd, inside another Type) or its binding (Ga). One that names it by the parent of its reference (Zq, Zr) is generic, so that no row
    // of its own reference relates the two.
    private static string GiverProgram(string premise, string giver, string types, string use)
    {
        const string ByReference = "contract Gv<F>\n    func give(self: ref/Self) -> F\n";
        var held = Handed.Replace("Option<(", "Hd<(", StringComparison.Ordinal);
        var (contract, conforms, result, give) = giver switch
        {
            "Ga" => ("contract Ga\n    associate F\n    func give(self: ref/Self) -> Self.F\n", $"Ga\n    associate Ga.F is {Handed}", Handed, "Fs.make(self.a@ref, self.b@ref)"),
            "Hd" => (ByReference + "struct Hd<F>\n    public let f: Option<F>\n    public init(f: Option<F>) => self.f = f@move\n", $"Gv<{held}>", held, "Hd.init(Fs.make(self.a@ref, self.b@ref))"),
            "Gv" => (ByReference, $"Gv<{Handed}>", Handed, "Fs.make(self.a@ref, self.b@ref)"),
            _ => (ByReference + "contract Zq<A, Q, W>: Gv<Option<(A, uniq/Q, W) -> ()>>\n", $"{giver}<A, Q, W>", "Option<(A, uniq/Q, W) -> ()>", ".None"),
        };
        var generic = giver is "Zq" or "Zr";
        return "group Fs\n    public func take {origin p, origin q} (x: ref{p}/i32, s: uniq/ref{q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x\n" +
            "    public func make {origin p, origin q} (c: ref/Option<C{p}>, d: ref/Option<C{q}>) -> Option<(ref{p}/i32, uniq/ref{q}/i32, Option<ref{q}/ref{p}/i32>) -> ()> => .Some(take)\n" +
            "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" + contract +
            (generic ? $"struct Bag<A, Q, W>\n    Self is {conforms}\n    public init(x: ref/A, q: ref/Q, w: ref/W) => ()\n"
                : $"struct Bag {{origin p, origin q}}\n    Self is {conforms}\n    public let a: Option<C{{p}}>\n    public let b: Option<C{{q}}>\n" +
                    "    public init()\n        self.a = .None\n        self.b = .None\n") +
            $"    public func give(self: ref/Self) -> {result} => {give}\n{types}" +
            $"func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        var hh: Option<C{{origin h}}> = .None\n        var cc: Option<C{{origin c}}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
            "        let w = func [e, o] (z: ref{b}/i32) -> ref{h and o}/i32\n            var tt: Option<C{origin t}> = .None\n            var bb: Option<C{b}> = .None\n" +
            "            var y: ref{t}/i32 = o\n            let g: Option<ref{t}/ref{b}/i32> = .None\n" +
            (generic ? "            let bag = Bag.init(z@ref, y@ref, g@ref)\n" : "            let bag: Bag{p: b, q: t} = Bag.init()\n") +
            $"            {use}\n            return y\n        return w(b)\n    return f@move()\npublic func main() => ()\n";
    }

    // The slots `names`, each with what the conditions ask of it.
    private static string Slots(string names, string conditions)
        => string.Join(", ", names.Split(", ").Select(x => conditions.Split("; ").FirstOrDefault(y => y.StartsWith($"{x} is ", StringComparison.Ordinal), x)));

    // What the conditions ask of a projection: a clause of the body.
    private static string Clauses(string conditions) => string.Concat(conditions.Split("; ").Where(static x => x.IndexOf(" is ", StringComparison.Ordinal) > 1).Select(static x => $"    {x}\n"));

    private static string When(string conditions) => conditions.Replace("; ", ", ", StringComparison.Ordinal);

    private static string Box(string conditions) => $"struct Box<{Slots("T, A, Q, W", conditions)}>\n{Clauses(conditions)}{Holds}    public func call(self: ref/Self, x: A, s: uniq/Q, w: W)\n{Give}";

    private static string ByType(string conditions) => $"{Asks}struct Wp<{Slots("T, A, Q, W", conditions)}>\n{Clauses(conditions)}    Self is Go<A, Q, W>\n{Holds}    public func go(self: ref/Self, x: A, s: uniq/Q, w: W)\n{Give}";

    private static string ByPath(string conditions)
        => $"{Asks}struct Wp<T, A, Q, W>\n{Holds}    Self is Go<A, Q, W> when {When(conditions)}\n        public func go(self: ref/Self, x: A, s: uniq/Q, w: W)\n    {Give.TrimEnd('\n').Replace("\n", "\n    ", StringComparison.Ordinal)}\n";

    private static string Built(string conditions)
        => $"struct Bk<{Slots("T, A, Q, W", conditions)}>\n{Clauses(conditions)}    public let n: i32\n    public init(t: ref/T, x: A, s: uniq/Q, w: W)\n        self.n = 0\n{Give.Replace("self.t", "t", StringComparison.Ordinal)}";

    // A Contract whose binding `callable` names the callable, or whose own bound does, and a Type that calls what it is given by it.
    private static string Bound(string? callable)
        => $"contract Rm<A, Q, W>\n    associate F{(callable is null ? " is Option<(A, uniq/Q, W) -> ()>" : string.Empty)}\n    func run(self: ref/Self, f: Self.F, x: A, s: uniq/Q, w: W)\n" +
            $"struct Rr<A, Q, W>\n    Self is Rm<A, Q, W>\n{(callable is null ? string.Empty : $"    associate Rm<A, Q, W>.F is {callable}\n")}    public let n: i32\n    public init(x: ref/A, q: ref/Q, w: ref/W) => self.n = 0\n" +
            "    public func run(self: ref/Self, f: Option<(A, uniq/Q, W) -> ()>, x: A, s: uniq/Q, w: W)\n        match f@move\n            .Some(let c) => c(x@move, s, w@move)\n            .None => ()\n";

    private static string KeptBox(string conditions, string member)
        => $"struct Box<{Slots("T, V, A, Q, W", conditions)}>\n{Clauses(conditions)}    public let t: T\n    public let v: V\n    public init(t: T, v: V, x: ref/A, q: ref/Q, w: ref/W)\n        self.t = t@move\n        self.v = v@move\n" +
            $"{member}(self: ref/Self, x: A, s: uniq/Q, w: W) => self.v.run(self.t.give(), x@move, s, w@move)\n";

    private static string KeptByPath(string conditions) => KeptBox(string.Empty, $"    Self is Go<A, Q, W> when {When(conditions)}\n        public func go");

    private static string KeptCall(string call) => $"let v = Rr.init(z@ref, y@ref, g@ref)\n            let h = Box.init(bag@move, v@move, z@ref, y@ref, g@ref)\n            {call}z, y@uniq, g)";

    // P is Kc by an associated Type whose conformance rests on V1's clause, V1's on V2's, to V(levels), whose clause alone rests on a callable: each at one Type more, or, where `forks`, at
    // two, but for the middle one, which states one clause at one Type.
    private static string Chain(int levels, bool forks)
    {
        static string Of(string v, string t) => $"S<{v}<{t}, A, Q, W>, A, Q, W>";
        return "contract Go<A, Q, W>\n    func go(self: ref/Self, x: A, s: uniq/Q, w: W)\ncontract Id\n    associate Me\ncontract Mk<A, Q, W>\n    func on(self: ref/Self, x: A, s: uniq/Q, w: W)\n" +
            "contract Kc<A, Q, W>\n    associate Na\n    Self.Na is Go<A, Q, W>\n    func na(self: ref/Self) -> Self.Na\nstruct Wl<T>\n    public let n: i32\nstruct Wr<T>\n    public let n: i32\nstruct St\n    public let n: i32\n" +
            "struct Hg<F, A, Q, W>\n    Self is Id\n    associate Me is Hg<F, A, Q, W>\n    public var f: Option<F>\n    public init(f: Option<F>) => self.f = f@move\n    Self is Go<A, Q, W> when F is Callable<(A, uniq/Q, W) -> ()>\n" +
            "        public func go(self: ref/Self, x: A, s: uniq/Q, w: W)\n            match self.f@ref\n                .Some(let f) => f(x@move, s, w@move)\n                .None => ()\n" +
            "struct S<U is Mk<A, Q, W>, A, Q, W>\n    Self is Go<A, Q, W>\n    Self is Id\n    associate Me is S<U, A, Q, W>\n    public let u: U\n    public init(u: U) => self.u = u@move\n" +
            "    public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.u.on(x@move, s, w@move)\n" +
            $"struct P<T, A, Q, W>\n    Self is Kc<A, Q, W>\n    associate Na is {Of("V1", "T")}\n    public init(x: ref/A, q: ref/Q, w: ref/W) => ()\n    public func na(self: ref/Self) -> {Of("V1", "T")} => {Of("V1", "T")}.init(V1<T, A, Q, W>.init())\n" +
            "func asks<T is Kc<A, Q, W>, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    let i = t.na()\n    i.go(x@move, s, w@move)\n" +
            string.Concat(Enumerable.Range(1, levels).Select(i => $"struct V{i}<T, A, Q, W>\n" +
                (i == levels ? "    Hg<(A, uniq/Q, W) -> (), A, Q, W>.(Id).Me is Go<A, Q, W>\n" : string.Concat((forks && i == levels / 2 ? ["St"] : forks ? new[] { "Wr<T>", "Wl<T>" } : ["Wr<T>"]).Select(t => $"    {Of($"V{i + 1}", t)}.(Id).Me is Go<A, Q, W>\n"))) +
                "    Self is Mk<A, Q, W>\n    public init() => ()\n    public func on(self: ref/Self, x: A, s: uniq/Q, w: W) => ()\n"));
    }
}
