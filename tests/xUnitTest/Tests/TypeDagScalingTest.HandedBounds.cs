// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>PLAN G3440 (Q-1631; SPEC 8.3.2, 15.6.4): the walk of the bounds that a contract hands goes on to the associated Types of each Contract, each
/// associated declaration once per Contract reference. A Contract `G40` whose two associated Types are both `G39` has 2^40 projections in 80 declarations,
/// so a walk of each projection would not end.</summary>
public partial class TypeDagScalingTest
{
    [Theory]
    [InlineData("contract Vs<Z>\n    func see(self: ref/Self, v: ref/i32 during u)\n        Z is @U\n", "<S, E>", "s: ref/S, ", "    S is Vs<E>\n", "s.see(e)")]
    [InlineData("func low<Z>(v: ref/i32 during u)\n    Z is @U\n    ()\nfunc see<Z>(v: ref/i32 during u)\n    Z is @U\n    low<Z>(v)\n", "<E>", "", "", "see<E>(e)")]
    public async Task ABoundIsReadOncePerAssociatedDeclaration(string callee, string own, string input, string premise, string call)
    {
        const int Size = 40;
        var source = "contract G0<X>\n    func put(self: uniq/Self, x: X)\n" +
            string.Concat(Enumerable.Range(1, Size).Select(static i => $"contract G{i}<X>\n    associate L is G{i - 1}<X>\n    associate R is G{i - 1}<X>\n")) +
            callee.Replace("@U", $"G{Size}<ref/i32 during u>", StringComparison.Ordinal) +
            $"func mid{own}(m: uniq/Array<i32> during a, {input}t: ref/i32 during c)\n    origin a outlives c\n{premise}    E is G{Size}<ref/i32 during c>\n" +
            $"    let e: ref/i32 during c = m@follow[0]@ref\n    {call}\n    m@follow = [1, 2, 3, 4]\npublic func main() => ()\n";
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MirBorrowsTest.Records(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        Assert.Equal(string.Empty, await run);
    }
}
