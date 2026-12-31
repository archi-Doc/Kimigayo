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
    [InlineData("contract Vs<Z>\n    func see(self: ref/Self, v: ref{origin u}/i32)\n        Z is @U\n", "<S, E>", "s: ref/S, ", "    S is Vs<E>\n", "s.see(e)")]
    [InlineData("func low<Z>(v: ref{origin u}/i32)\n    Z is @U\n    ()\nfunc see<Z>(v: ref{origin u}/i32)\n    Z is @U\n    low<Z>(v)\n", "<E>", "", "", "see<E>(e)")]
    public Task ABoundIsReadOncePerAssociatedDeclaration(string callee, string own, string input, string premise, string call)
    {
        const int Size = 12;
        return Ends(
            string.Concat(Enumerable.Range(1, Size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<X>\n    associate R is G{i - 1}<X>\n")) +
            callee.Replace("@U", $"G{Size}<ref{{u}}/i32>", StringComparison.Ordinal) +
            $"func mid{own}(m: uniq{{origin a}}/Array<i32>, {input}t: ref{{origin c}}/i32)\n    a outlives c\n{premise}    E is G{Size}<ref{{c}}/i32>\n" +
            $"    let e: ref{{c}}/i32 = m@follow[0]@ref\n    {call}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            string.Empty);
    }

    // `Gn` names G<n-1> at `Option<X>` and at `Array<X>`, so it has 2^n references: past TyCtxt.FlowBound steps what the bounds hand is not known, and the call is a located limit.
    [Theory]
    [InlineData(6, "")]
    [InlineData(12, "OwnershipDepthLimit_Kd see<E>(e)")]
    [InlineData(40, "AnalysisLimit_Kd contract")] // SPEC 8.3.3 Limits: G16 is the first whose premises are past the limit (DECISIONS Q104).
    public Task ABoundWhoseReferencesDoubleIsReadToALimit(int size, string records)
        => Ends(
            string.Concat(Enumerable.Range(1, size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<Option<X>>\n    associate R is G{i - 1}<Array<X>>\n")) +
            $"func low<Z>(v: ref{{origin u}}/i32) -> ref{{u}}/i32\n    Z is G{size}<ref{{u}}/i32>\n    return v\n" +
            $"func see<Z>(v: ref{{origin u}}/i32) -> ref{{u}}/i32\n    Z is G{size}<ref{{u}}/i32>\n    return low<Z>(v)\n" +
            $"func mid<E>(m: uniq{{origin a}}/Array<i32>, t: ref{{origin c}}/i32)\n    a outlives c\n    E is G{size}<ref{{c}}/i32>\n" +
            "    let e: ref{c}/i32 = m@follow[0]@ref\n    see<E>(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            records);

    // A clause that forms a cycle of Contracts has its record at the declaration (SPEC 8.3.3) and supplies nothing to the walk, which follows `T.Next.Next...` no further: it ends at once, by no
    // bound, and the call adds no record.
    [Theory]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n    associate G\n    Self.(Mk).G is Callable<(raw/u8) -> Self.(Mk).Up>\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Ml\n    associate Up\n    Self.(Mk).Next.(Ml).Up is Self\ncontract Ml\n    associate Next is Mk\n    associate Up\n    Self.(Ml).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract; CyclicBinding_Kd contract")]
    public Task ARefusedClauseGivesTheWalkNothing(string contracts, string records)
        => Ends(
            contracts + "func see<T>(r: ref/i32)\n    T is Mk\n    return\nfunc use<T>(s: ref/T)\n    T is Mk\n    var y: i32 = 1\n    see<T>(y@ref)\n    y = 2\npublic func main() => ()\n",
            records);

    // One requirement with `size` clauses that each lead a projection to a Type parameter of its own: each pair of a node and what a call chooses is asked once, by one closure.
    [Theory]
    [InlineData(8)]
    [InlineData(96)]
    public Task ARequirementOfManyClausesIsReadOncePerChosenOrigin(int size)
    {
        string Each(Func<int, string> form, string parted = ", ") => string.Join(parted, Enumerable.Range(0, size).Select(form));
        string Clauses(string indent) => Each(i => $"{indent}W{i} is Src\n{indent}S{i} is Take<W{i}.(Src).Item>\n", string.Empty);
        var (contracts, inputs) = (Each(static i => $"W{i}"), Each(static i => $"s{i}: uniq/S{i}"));
        return Ends(
            $"contract Src\n    associate Item\ncontract Take<V>\n    func take(self: uniq/Self, x: V)\ncontract Give<E, {contracts}>\n    func run<{Each(static i => $"S{i}")}>(self: ref/Self, e: E, {inputs})\n{Clauses("        ")}" +
            $"func mid<X, {contracts}, {Each(static i => $"S{i}")}>(x: ref/X, m: uniq{{origin a}}/Array<i32>, {inputs})\n{Clauses("    ")}    X is Give<ref{{a}}/Array<i32>, {contracts}>\n" +
            $"    let e: ref{{a}}/Array<i32> = m@follow@ref\n    x.run<{Each(static i => $"S{i}")}>(e, {Each(static i => $"s{i}")})\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");
    }

    // `size` callables that hang on one Type parameter of a requirement, none of which takes an Item: each is read once, and the names they give are one.
    [Theory]
    [InlineData(4)]
    [InlineData(64)]
    public Task TheCallablesOfOneSubjectAreReadOnceEach(int size)
        => Ends(
            "contract Items<X>\n    associate Item\n    Self.Item is X\ncontract Bag<X>\n" +
            string.Concat(Enumerable.Range(0, size).Select(static i => $"    associate A{i} is Items<X>\n    func h{i}(self: ref/Self, x: ref/Self.A{i}.Item) -> bool\n")) +
            "contract Give<E>\n    func run<S>(self: ref/Self, e: E, s: uniq/S)\n        S is Bag<E>\nfunc mid<Q, S>(q: Q, m: uniq{origin a}/Array<i32>, s: S)\n    Q is Give<ref{a}/Array<i32>>\n    S is Bag<ref{a}/Array<i32>>\n" +
            "    var t = s@move\n    q.run<S>(m@follow@ref, t@uniq)\n    m@follow = [1, 2, 3, 4]\n    let n = t@move\npublic func main() => ()\n",
            string.Empty);

    // A clause whose Contract supplies its identity n steps on, and whose member names it there: the forms are asked over what the clause hands, each Type once. The Function parts of
    // each prefix of the chain's names are read by a walk of their own, to a fixed depth (TyCtxt.HandedBound), so up to about 32 steps the work grows faster than the chain (1,612 and 4,263
    // at 16 and 32); past it each step costs the same (7,065 at 48), which is what stands here. The classes count from the walk on: each `Ci` lists what it
    // supplies, n - i premises, once at its declaration (SPEC 8.3.2).
    [Fact]
    public async Task AFormThatAClauseSuppliesByStepsIsReadOncePerStep()
    {
        await Ends(Steps(32), "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");
        long[] work = [.. new[] { 16, 32, 48 }.Select(static n =>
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
            string Struct(int i, string rest) => $"struct B{i}<W>\n    W is Copy\n    Self is C{i}<W>\n    associate {rest}\n    public let v: W\n    public init(v: W) => self.v = v\n";
            return Each(static i => $"contract C{i}<X>\n    associate Nx is C{i + 1}<X>\n") + $"    func last(self: ref/Self) -> Self.Nx.T\ncontract C{n}<X>\n    associate T\n    Self.T is X\n" +
                $"contract Sr<X>: C0<X>\n    func take(self: ref/Self) -> Self{string.Concat(Enumerable.Repeat(".Nx", n))}.T\n" + Each(i => Struct(i, $"Nx is B{i + 1}<W>") + (i < n - 1 ? string.Empty : "    public func last(self: ref/Self) -> W => self.v\n")) + Struct(n, "T is W") +
                "struct Bx<W>\n    W is Copy\n    Self is Sr<W>\n    associate Nx is B1<W>\n    public let v: W\n    public init(v: W) => self.v = v\n    public func take(self: ref/Self) -> W => self.v\n" +
                "contract Give<E, D>\n    func run<S>(self: ref/Self, s: S, d: D) -> D\n        S is Sr<E>\nfunc mid<X>(x: X, m: uniq{origin a}/Array<i32>, k: ref{origin b}/i32)\n    a outlives b\n    X is Give<ref{a}/Array<i32>, ref{b}/i32>\n" +
                "    let s = Bx<ref{a}/Array<i32>>.init(m@follow@ref)\n    let d = x.run<Bx<ref{a}/Array<i32>>>(s@move, k)\n    m@follow = [1, 2, 3, 4]\n    let n = d@follow\npublic func main() => ()\n";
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
                Each(n, static i => $"contract G{i}\n    associate Place{{origin o}}\nstruct N{i}<F> {{origin o}}\n    F is G{i}\n    public let next: F.(G{i}).Place{{o}}\n") +
                $"struct N{n}<F> {{origin o}}\n    public let last: (ref{{o}}/i32) -> F\nfunc pass<F>(n: ref/N0<F>{{origin u}}) -> i32\n" +
                Each(n, static i => $"    F is G{i}\n    F.(G{i}).Place{{u}} is N{i + 1}<F>{{u}}\n") + "    return 1\npublic func main() => ()\n");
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
            $"contract Mk\n    associate Next is Mk\ncontract Grp\n    associate Place{{origin o}}\nstruct N<F> {{origin o}}\n    F is Grp\n    public let next: {part}\n" +
            "func pass<F, T>(n: ref/N<F>{origin u}, t: ref/T" + string.Concat(Enumerable.Repeat(".(Mk).Next", depth)) + ") -> i32\n    F is Grp\n    T is Mk\n    F.(Grp).Place{u} is (ref{u}/i32) -> F\n    return 1\npublic func main() => ()\n");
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
            "contract Grp<T>\n    associate Place{origin o}\nstruct Node<T, U, F, G> {origin o}\n    F is Grp<T>\n    G is Grp<U>\n" +
            "    public let next: Array<F.(Grp<T>).Place{o}>\n    public let also: Array<G.(Grp<U>).Place{o}>\n" +
            "struct Fam<T>\n    Self is Grp<T>\n    associate Grp<T>.Place{origin o} is Node<Array<T>, Option<T>, Fam<Array<T>>, Fam<Option<T>>>{o}\n    let one: i32\n" +
            "func look<T, U, F, G>(n: ref/Node<T, U, F, G>, w: uniq/ref{origin a}/i32, q: ref{a}/i32) -> ()\n    F is Grp<T>\n    G is Grp<U>\n    w@follow = q\n" +
            "func pass(n: ref/Node<ref{origin b}/i32, ref{b}/i32, Fam<ref{b}/i32>, Fam<ref{b}/i32>>, w: uniq/ref{origin a}/i32, q: ref{a}/i32) -> ()\n    look(n, w, q)\npublic func main() => ()\n",
            "OwnershipDepthLimit_Kd look(n, w, q)");

    private static async Task Ends(string source, string records)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MirBorrowsTest.Records("contract G0<X>\n    func put(self: uniq/Self, x: X)\n" + source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(records, await run);
    }
}
