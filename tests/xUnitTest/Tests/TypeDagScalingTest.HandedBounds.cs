// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>PLAN G3440 (Q-1631; SPEC 8.3.2, 15.6.4): the walk of the bounds that a contract hands goes on to the associated Types of each Contract, each
/// associated declaration once per Contract reference. A Contract `G40` whose two associated Types are both `G39` has 2^40 projections in 80 declarations,
/// so a walk of each projection would not end. Where each level doubles the references themselves, the walk ends at a bound.</summary>
public partial class TypeDagScalingTest
{
    [Theory]
    [InlineData("contract Vs<Z>\n    func see(self: ref/Self, v: ref/i32 during u)\n        Z is @U\n", "<S, E>", "s: ref/S, ", "    S is Vs<E>\n", "s.see(e)")]
    [InlineData("func low<Z>(v: ref/i32 during u)\n    Z is @U\n    ()\nfunc see<Z>(v: ref/i32 during u)\n    Z is @U\n    low<Z>(v)\n", "<E>", "", "", "see<E>(e)")]
    public Task ABoundIsReadOncePerAssociatedDeclaration(string callee, string own, string input, string premise, string call)
    {
        const int Size = 40;
        return Ends(
            string.Concat(Enumerable.Range(1, Size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<X>\n    associate R is G{i - 1}<X>\n")) +
            callee.Replace("@U", $"G{Size}<ref/i32 during u>", StringComparison.Ordinal) +
            $"func mid{own}(m: uniq/Array<i32> during a, {input}t: ref/i32 during c)\n    origin a outlives c\n{premise}    E is G{Size}<ref/i32 during c>\n" +
            $"    let e: ref/i32 during c = m@follow[0]@ref\n    {call}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            string.Empty);
    }

    // `Gn` names G<n-1> at `Option<X>` and at `Array<X>`, so it has 2^n references: past TyCtxt.FlowBound steps what the bounds hand is not known, and the call is a located limit.
    [Theory]
    [InlineData(6, "")]
    [InlineData(12, "OwnershipDepthLimit_Kd see<E>(e)")]
    [InlineData(40, "OwnershipDepthLimit_Kd see<E>(e)")]
    public Task ABoundWhoseReferencesDoubleIsReadToALimit(int size, string records)
        => Ends(
            string.Concat(Enumerable.Range(1, size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<Option<X>>\n    associate R is G{i - 1}<Array<X>>\n")) +
            $"func low<Z>(v: ref/i32 during u) -> ref/i32 during u\n    Z is G{size}<ref/i32 during u>\n    return v\n" +
            $"func see<Z>(v: ref/i32 during u) -> ref/i32 during u\n    Z is G{size}<ref/i32 during u>\n    return low<Z>(v)\n" +
            $"func mid<E>(m: uniq/Array<i32> during a, t: ref/i32 during c)\n    origin a outlives c\n    E is G{size}<ref/i32 during c>\n" +
            "    let e: ref/i32 during c = m@follow[0]@ref\n    see<E>(e)\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            records);

    // A clause that forms a cycle of Contracts has its record at the declaration (SPEC 8.3.3) and supplies nothing to the walk, which follows `T.Next.Next...` no further: it ends at once, by no
    // bound, and the call adds no record (`f-repairs/percall/port/p/mk1*`: more than two minutes, or a located limit beside the error).
    [Theory]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n    associate G\n    Self.(Mk).G is Callable<(raw/u8) -> Self.(Mk).Up>\n", "CyclicBinding_Kd contract")]
    [InlineData("contract Mk\n    associate Next is Ml\n    associate Up\n    Self.(Mk).Next.(Ml).Up is Self\ncontract Ml\n    associate Next is Mk\n    associate Up\n    Self.(Ml).Next.(Mk).Up is Self\n", "CyclicBinding_Kd contract; CyclicBinding_Kd contract")]
    public Task ARefusedClauseGivesTheWalkNothing(string contracts, string records)
        => Ends(
            contracts + "func see<T>(r: ref/i32)\n    T is Mk\n    return\nfunc use<T>(s: ref/T)\n    T is Mk\n    var y: i32 = 1\n    see<T>(y@ref)\n    y = 2\npublic func main() => ()\n",
            records);

    // One requirement with `size` clauses that each lead a projection to a Type parameter of its own (PLAN G3517): each pair of a node and what a call chooses is asked once, by one closure.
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
            $"func mid<X, {contracts}, {Each(static i => $"S{i}")}>(x: ref/X, m: uniq/Array<i32> during a, {inputs})\n{Clauses("    ")}    X is Give<ref/Array<i32> during a, {contracts}>\n" +
            $"    let e: ref/Array<i32> during a = m@follow@ref\n    x.run<{Each(static i => $"S{i}")}>(e, {Each(static i => $"s{i}")})\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n",
            "ComparisonLoanConflict_Kd m@follow = [1, 2, 3, 4]");
    }

    private static async Task Ends(string source, string records)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MirBorrowsTest.Records("contract G0<X>\n    func put(self: uniq/Self, x: X)\n" + source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(records, await run);
    }
}
