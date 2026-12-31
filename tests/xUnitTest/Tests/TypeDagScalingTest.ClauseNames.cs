// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 8.5.2 (PLAN G3899): n clauses of which each names what the next one supplies, in the order that supplies each name first and in the other. A walk of the clauses
    // takes a chain in either order (Binding.BindClauses), so the look-ups' work in the bad order stays within a constant of the good one's; the time is printed.
    [Fact]
    public void AChainOfClausesInTheOtherOrderCostsAConstantMore()
    {
        var text = new List<string>();
        var within = true;
        foreach (var n in new[] { 15, 30, 60, 120 })
        {
            string[] chain = [.. Enumerable.Range(0, n).Select(static i => $"    U{i} is U{i + 1}.Item\n"), $"    U{n} is Node\n"];
            var (bad, badTime) = Work(string.Concat(chain));
            var (good, goodTime) = Work(string.Concat(chain.Reverse()));
            text.Add($"n {n}: {good}, turned {bad}; {goodTime} ms, {badTime} ms");
            within &= bad <= good * 3;

            (long Work, long Time) Work(string clauses)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var c = MinimalEmissionTest.Analyze($"contract Node\n    associate Item is Node\nfunc f<{string.Join(", ", Enumerable.Range(0, n + 1).Select(static i => $"U{i}"))}>(x: ref/U0) -> i32\n{clauses}    return 1\n");
                Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
                return (c.Binding.ClosureIndexWork, watch.ElapsedMilliseconds);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", text));
        Assert.True(within, string.Join("\n", text));
    }
}
