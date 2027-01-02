// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.3.2, 15.6.4: the walk of the bounds that a contract hands reads the premises of its scope, those that Contracts supply at any depth
/// included. A Contract `Gn` whose two associated Types are both `G(n-1)` supplies 2^(n+1) premises, of which one subject answers for all that state one
/// Contract reference and that nothing names. Where each level doubles the references themselves, the walk ends at a bound.</summary>
public partial class TypeDagScalingTest
{
    // The size stays under the premise limit (SPEC 8.3.3, DECISIONS Q104): 12 levels supply 8,191 premises, 16 are past it.
    [Theory]
    [InlineData("contract Vs<Z>\n    func see(self: ref/Self, v: ref/i32)\n        Z is @U\n", "S is Vs<E>, ", "s: ref/S, ", "s.see(e)")]
    [InlineData("func low<Z is @U>(v: ref/i32)\n    ()\nfunc see<Z is @U>(v: ref/i32)\n    low<Z>(v)\n", "", "", "see<E>(e)")]
    public Task ABoundIsReadOncePerAssociatedDeclaration(string callee, string own, string input, string call)
    {
        const int Size = 12;
        return Ends(
            string.Concat(Enumerable.Range(1, Size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<X>\n    associate R is G{i - 1}<X>\n")) +
            callee.Replace("@U", $"G{Size}<ref{{v}}/i32>", StringComparison.Ordinal) +
            $"func mid<{own}E is G{Size}<ref{{t}}/i32>>(m: uniq/Array<i32>, {input}t: ref/i32)\n    m outlives t\n" +
            $"    let e: ref{{t}}/i32 = m@follow[0]@ref\n    {call}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            string.Empty);
    }

    // `Gn` names G<n-1> at `Option<X>` and at `Array<X>`, so it has 2^n references: past TyCtxt.FlowBound steps what the bounds hand is not known, and the call is a located limit.
    [Theory]
    [InlineData(6, "")]
    [InlineData(12, "OwnershipDepthLimit_Kd see<E>(e)")]
    [InlineData(40, "AnalysisLimit_Kd contract; Unsupported_Kd see<E>(e)")] // SPEC 8.3.3 Limits: G16 is the first whose premises are past the limit (DECISIONS Q104). The call stands beside it since Q-1982 (DECISIONS Q197).
    public Task ABoundWhoseReferencesDoubleIsReadToALimit(int size, string records)
        => Ends(
            string.Concat(Enumerable.Range(1, size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<Option<X>>\n    associate R is G{i - 1}<Array<X>>\n")) +
            $"func low<Z is G{size}<ref{{v}}/i32>>(v: ref/i32) -> ref{{v}}/i32\n    return v\n" +
            $"func see<Z is G{size}<ref{{v}}/i32>>(v: ref/i32) -> ref{{v}}/i32\n    return low<Z>(v)\n" +
            $"func mid<E is G{size}<ref{{t}}/i32>>(m: uniq/Array<i32>, t: ref/i32)\n    m outlives t\n" +
            "    let e: ref{t}/i32 = m@follow[0]@ref\n    see<E>(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            records);

    // A clause that forms a cycle of Contracts has its record at the declaration (SPEC 8.3.3) and supplies nothing to the walk, which follows `T.Next.Next...` no further: it ends at once, by no
    // bound, and the call adds no record.
    [Theory]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n    associate G\n    Self.(Mk).G is Callable<(raw/u8) -> Self.(Mk).Up>\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Ml\n    associate Up\n    Self.(Mk).Next.(Ml).Up is Self\ncontract Ml\n    associate Next is Mk\n    associate Up\n    Self.(Ml).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract; CyclicBinding_Kd contract")]
    public Task ARefusedClauseGivesTheWalkNothing(string contracts, string records)
        => Ends(
            contracts + "func see<T is Mk>(r: ref/i32)\n    return\nfunc use<T is Mk>(s: ref/T)\n    var y: i32 = 1\n    see<T>(y@ref)\n    y = 2\npublic func main() => ()\n",
            records);

    // One requirement with `size` clauses that each lead a projection to a Type parameter of its own: each pair of a node and what a call chooses is asked once, by one closure.
    [Theory]
    [InlineData(8)]
    [InlineData(96)]
    public Task ARequirementOfManyClausesIsReadOncePerChosenOrigin(int size)
    {
        string Each(Func<int, string> form, string parted = ", ") => string.Join(parted, Enumerable.Range(0, size).Select(form));
        var (contracts, takes, inputs) = (Each(static i => $"W{i}"), Each(static i => $"S{i} is Take<W{i}.(Src).Item>"), Each(static i => $"s{i}: uniq/S{i}"));
        return Ends(
            $"contract Src\n    associate Item\ncontract Take<V>\n    func take(self: uniq/Self, x: V)\ncontract Give<E, {contracts}>\n    func run<{takes}>(self: ref/Self, e: E, {inputs})\n{Each(static i => $"        W{i} is Src\n", string.Empty)}" +
            $"func mid<X is Give<ref{{m}}/Array<i32>, {contracts}>, {Each(static i => $"W{i} is Src")}, {takes}>(x: ref/X, m: uniq/Array<i32>, {inputs})\n" +
            $"    let e: ref{{m}}/Array<i32> = m@follow@ref\n    x.run<{Each(static i => $"S{i}")}>(e, {Each(static i => $"s{i}")})\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");
    }

    // `size` callables that hang on one Type parameter of a requirement, none of which takes an Item: each is read once, and the names they give are one. The write is
    // refused since Q-1982: `S is Bag<E>` gives S and E together (SPEC 15.6.4; DECISIONS Q197, a known price).
    [Theory]
    [InlineData(4)]
    [InlineData(64)]
    public Task TheCallablesOfOneSubjectAreReadOnceEach(int size)
        => Ends(
            "contract Items<X>\n    associate Item\n    Self.Item is X\ncontract Bag<X>\n" +
            string.Concat(Enumerable.Range(0, size).Select(static i => $"    associate A{i} is Items<X>\n    func h{i}(self: ref/Self, x: ref/Self.A{i}.Item) -> bool\n")) +
            "contract Give<E>\n    func run<S is Bag<E>>(self: ref/Self, e: E, s: uniq/S)\nfunc mid<Q is Give<ref{m}/Array<i32>>, S is Bag<ref{m}/Array<i32>>>(q: Q, m: uniq/Array<i32>, s: S)\n" +
            "    var t = s@move\n    q.run<S>(m@follow@ref, t@uniq)\n    m@follow = [1, 2, 3, 4]\n    let n = t@move\npublic func main() => ()\n",
            "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");

    // A clause whose Contract supplies its identity n steps on, and whose member names it there: the forms are asked over what the clause hands, each Type once. The Function parts of
    // each prefix of the chain's names are read by a walk of their own, to a fixed depth (TyCtxt.HandedBound), so up to about 32 steps the work grows faster than the chain (1,186
    // and 3,487 at 16 and 32); from there each step costs the same, 175 (6,287 and 9,087 at 48 and 64), which is what stands here. The classes count from the walk on: each `Ci` lists what it
    // supplies, n - i premises, once at its declaration (SPEC 8.3.2).
    [Fact]
    public async Task AFormThatAClauseSuppliesByStepsIsReadOncePerStep()
    {
        await Ends(Steps(32), "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");
        long[] work = [.. new[] { 32, 48, 64 }.Select(static n =>
        {
            var c = MirBuildTest.Compile("contract G0<X>\n    func put(self: uniq/Self, x: X)\n" + Steps(n));
            var declared = c.Binding.IdentityClassWork;
            _ = c.BuildMir();
            return c.Binding.RetentionWork + c.Binding.TermWalkWork + c.Types.HandedWork + c.Binding.IdentityClassWork - declared;
        })];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work, 1.1), $"work {string.Join(", ", work)}");

        static string Steps(int n)
        {
            string Each(Func<int, string> form) => string.Concat(Enumerable.Range(0, n).Select(form));
            string Struct(int i, string rest) => $"struct B{i}<W is Copy>\n    Self is C{i}<W>\n    associate {rest}\n    public let v: W\n    public init(v: W) => self.v = v\n";
            return Each(static i => $"contract C{i}<X>\n    associate Nx is C{i + 1}<X>\n") + $"    func last(self: ref/Self) -> Self.Nx.T\ncontract C{n}<X>\n    associate T\n    Self.T is X\n" +
                $"contract Sr<X>: C0<X>\n    func take(self: ref/Self) -> Self{string.Concat(Enumerable.Repeat(".Nx", n))}.T\n" + Each(i => Struct(i, $"Nx is B{i + 1}<W>") + (i < n - 1 ? string.Empty : "    public func last(self: ref/Self) -> W => self.v\n")) + Struct(n, "T is W") +
                "struct Bx<W is Copy>\n    Self is Sr<W>\n    associate Nx is B1<W>\n    public let v: W\n    public init(v: W) => self.v = v\n    public func take(self: ref/Self) -> W => self.v\n" +
                "contract Give<E, D>\n    func run<S is Sr<E>>(self: ref/Self, s: S, d: D) -> D\nfunc mid<X is Give<ref{m}/Array<i32>, ref{k}/i32>>(x: X, m: uniq/Array<i32>, k: ref/i32)\n    m outlives k\n" +
                "    let s = Bx<ref{m}/Array<i32>>.init(m@follow@ref)\n    let d = x.run<Bx<ref{m}/Array<i32>>>(s@move, k)\n    m@follow = [1, 2, 3, 4]\n    let n = d@follow\npublic func main() => ()\n";
        }
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G4179): `Ni` stores a part that a premise of the reader makes `N(i+1)`, and the last one a function: the reader's view gives one form more at each level, and each Type is
    // read once, so the function is found and the work (HandedWork) grows with the levels. Past TyCtxt.FlowBound Types the walk ends and leaves the whole Type undecided (a subject).
    [Fact]
    public void AStoredPartIsReadThroughEachPremiseOnce()
    {
        long[] work = [.. new[] { 100, 200, 400 }.Select(static n => Read(n, limit: false))];
        Assert.True(work[0] >= 100 && MirBorrowsTest.Grows(work, 2), $"work {string.Join(", ", work)}");
        Read(TyCtxt.FlowBound + 1, limit: true);

        static long Read(int n, bool limit)
        {
            static string Each(int n, Func<int, string> form) => string.Concat(Enumerable.Range(0, n).Select(form));
            var c = MirBuildTest.Compile(
                Each(n, static i => $"contract G{i}\n    associate Place{{origin o}}\nstruct N{i}<F is G{i}> {{origin o}}\n    public let next: F.(G{i}).Place{{o}}\n") +
                $"struct N{n}<F> {{origin o}}\n    public let last: (ref{{o}}/i32) -> F\nfunc pass<F is {string.Join(" and ", Enumerable.Range(0, n).Select(static i => $"G{i}"))}>(n: ref/N0<F>) -> i32\n" +
                Each(n, static i => $"    F.(G{i}).Place{{n.o}} is N{i + 1}<F>{{n.o}}\n") + "    return 1\npublic func main() => ()\n");
            var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pass");
            var (type, subjects, before) = (function.Parameters[0].Type.TypeOf()!, new List<(BoundType? Type, PairCase[] Cases)>(), c.Types.HandedWork);
            var functions = c.Types.HandedFunctions(type, subjects, new(c.Binding.ConstraintScope(function), [])).Length;
            Assert.Equal((limit ? 0 : 1, limit ? type : null), (functions, subjects.SingleOrDefault().Type));
            return c.Types.HandedWork - before;
        }
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G4179): a projection in nested Tuples past the depth bound (TyCtxt.HandedBound) is read in the reader's view as one within it, and a long name whose form is itself is no subject.
    [Theory]
    [InlineData(3)]
    [InlineData(60)]
    public void AStoredPartPastTheDepthBoundIsReadInTheView(int depth)
    {
        var part = string.Concat(Enumerable.Repeat("(", depth)) + "F.(Grp).Place{o}" + string.Concat(Enumerable.Repeat(", i32)", depth));
        var c = MirBuildTest.Compile(
            $"contract Mk\n    associate Next is Mk\ncontract Grp\n    associate Place{{origin o}}\nstruct N<F is Grp> {{origin o}}\n    public let next: {part}\n" +
            "func pass<F is Grp, T is Mk>(n: ref/N<F>, t: ref/T" + string.Concat(Enumerable.Repeat(".(Mk).Next", depth)) + ") -> i32\n    F.(Grp).Place{n.o} is (ref{n.o}/i32) -> F\n    return 1\npublic func main() => ()\n");
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pass");
        var (subjects, view) = (new List<(BoundType? Type, PairCase[] Cases)>(), new Binding.RetentionView(c.Binding.ConstraintScope(function), []));
        Assert.Equal([1, 0], function.Parameters.Select(x => c.Types.HandedFunctions(x.Type.TypeOf()!, subjects, view).Length));
        Assert.Empty(subjects);
    }

    // SPEC 8.3.3 Limits (PLAN G4179): the conformance of `Fam<T>` gives a part that is a node of two larger ones, and a contract's instance gives each position an Origin of its own, and the part has
    // the form that the conformance states (Binding.KeptType). It is a Type past the storage limits as one that is written, never read further, with the record that the same Type has where it is written directly: twice as many Types stand at each step.
    [Fact]
    public Task AStoredPartWhoseFormGrowsIsNotRead()
        => Ends(
            "contract Grp<T>\n    associate Place{origin o}\nstruct Node<T, U, F is Grp<T>, G is Grp<U>> {origin o}\n" +
            "    public let next: Array<F.(Grp<T>).Place{o}>\n    public let also: Array<G.(Grp<U>).Place{o}>\n" +
            "struct Fam<T>\n    Self is Grp<T>\n    associate Grp<T>.Place{origin o} is Node<Array<T>, Option<T>, Fam<Array<T>>, Fam<Option<T>>>{o}\n    let one: i32\n" +
            "func look<T, U, F is Grp<T>, G is Grp<U>> {origin a} (n: ref/Node<T, U, F, G>, w: uniq/ref{a}/i32, q: ref{a}/i32) -> ()\n    w@follow = q\n" +
            "func pass {origin b, origin a} (n: ref/Node<ref{b}/i32, ref{b}/i32, Fam<ref{b}/i32>, Fam<ref{b}/i32>>, w: uniq/ref{a}/i32, q: ref{a}/i32) -> ()\n    look(n, w, q)\npublic func main() => ()\n",
            "OwnershipDepthLimit_Kd look(n, w, q)");

    // SPEC 8.2.3, 15.3.5 (PLAN G4267): a form that grows, stated by a premise of the reader of a holder that keeps the part unresolved. The call ends and is accepted: whether a Loan can stand in
    // the part is asked of its summary. The walk of the handed callables names the stated form itself, which is past the storage's limits, and reads none of its parts (TyCtxt.HandedFunctions).
    [Fact]
    public async Task AFormThatGrowsIsNotReadWhereAPremiseGivesIt()
    {
        const string Source =
            "contract Grp<T>\n    associate Place{origin o}\nstruct Node<T, F is Grp<T>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\n" +
            "struct Fam<T>\n    Self is Grp<T>\n    associate Grp<T>.Place{origin o} is Node<Array<T>, Fam<Array<T>>>{o}\n    let one: i32\n" +
            "struct Held<T, F is Grp<T>> {origin o}\n    public let next: Array<F.(Grp<T>).Place{o}>\n" +
            "func look<T, F is Grp<T>> {origin a} (n: ref/Held<T, F>, w: uniq/ref{a}/i32, q: ref{a}/i32) -> ()\n    w@follow = q\n" +
            "func pass<F is Grp<ref{b}/i32>> {origin b, origin a} (n: ref/Held<ref{b}/i32, F>{b}, w: uniq/ref{a}/i32, q: ref{a}/i32) -> ()\n" +
            "    F.(Grp<ref{b}/i32>).Place{b} is Node<Array<ref{b}/i32>, Fam<Array<ref{b}/i32>>>{b}\n    look(n, w, q)\npublic func main() => ()\n";
        await Ends(Source, string.Empty);
        var c = MirBuildTest.Compile(Source);
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pass");
        var subjects = new List<(BoundType? Type, PairCase[] Cases)>();
        Assert.Equal(0, c.Types.HandedFunctions(function.Parameters[0].Type.TypeOf()!, subjects, new(c.Binding.ConstraintScope(function), [])).Length);
        var form = Assert.Single(subjects).Type!;
        Assert.Equal(("Node", BoundTypeKind.Array, BoundTypeKind.Semantics), (form.Symbol?.Name, form.Components[0].Kind, form.Components[0].Components[0].Kind));
    }

    private static async Task Ends(string source, string records)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MirBorrowsTest.Records("contract G0<X>\n    func put(self: uniq/Self, x: X)\n" + source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(records, await run);
    }
}
