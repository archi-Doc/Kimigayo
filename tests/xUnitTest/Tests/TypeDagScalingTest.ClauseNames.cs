// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 8.5.2 (PLAN G3899): n Type parameters with three clauses each, of which each names what the one before supplies, in the order that supplies every name first and
    // turned. A walk of the list binds at least every clause whose suppliers stand (Binding.BindClauses), so the look-ups' work in the bad order stays within a constant of the
    // good one's; the time is printed.
    [Fact]
    public void ClausesInTheOtherOrderCostAConstantMore()
    {
        var text = new List<string>();
        var within = true;
        foreach (var n in new[] { 10, 20, 40, 80 })
        {
            string[] clauses = [.. new[] { "Node", "Mid<U#.Item>", "Keeper<U#.M>" }.SelectMany(x => Enumerable.Range(0, n).Select(i => $"    U{i} is {x.Replace("#", $"{i}", StringComparison.Ordinal)}\n"))];
            var (good, goodTime) = Work(string.Concat(clauses));
            var (bad, badTime) = Work(string.Concat(clauses.Reverse()));
            text.Add($"n {n}: {good}, turned {bad}; {goodTime} ms, {badTime} ms");
            within &= bad <= good * 3;

            (long Work, long Time) Work(string list)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var c = MinimalEmissionTest.Analyze($"contract Node\n    associate Item\ncontract Mid<K>\n    associate M\ncontract Keeper<K>\n" +
                    $"func f<{string.Join(", ", Enumerable.Range(0, n).Select(static i => $"U{i}"))}>(x: ref/U0) -> i32\n{list}    return 1\n");
                Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
                return (c.Binding.ClosureIndexWork, watch.ElapsedMilliseconds);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", text));
        Assert.True(within, string.Join("\n", text));
    }
}
