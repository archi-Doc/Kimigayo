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
            var (good, goodTime) = Work(string.Join(", ", Enumerable.Range(0, n).Select(static i => $"U{i} is Node and Mid<U{i}.Item> and Keeper<U{i}.M>")));
            var (bad, badTime) = Work(string.Join(", ", Enumerable.Range(0, n).Reverse().Select(static i => $"U{i} is Keeper<U{i}.M> and Mid<U{i}.Item> and Node")));
            text.Add($"n {n}: {good}, turned {bad}; {goodTime} ms, {badTime} ms");
            within &= bad <= good * 3;

            (long Work, long Time) Work(string list)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var c = MinimalEmissionTest.Analyze($"contract Node\n    associate Item\ncontract Mid<K>\n    associate M\ncontract Keeper<K>\n" +
                    $"func f<{list}>(x: ref/U0) -> i32\n    return 1\n");
                Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
                return (c.Binding.ClosureIndexWork, watch.ElapsedMilliseconds);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", text));
        Assert.True(within, string.Join("\n", text));
    }

    // SPEC 8.2.1: one Type slot with n parts joined by `and`. Where the parts are independent of each other, each counted walk takes the same work for each part. Where each
    // part names what the one before supplies, in that order or turned, the look-up of names and the operands' contexts do; the keys and comparisons of the identity classes
    // grow with the third power of n (turned: the fourth) and the other walks with the second, which the row prints and does not bound (docs/UNSETTLED_CODE.md).
    [Theory]
    [InlineData("independent")]
    [InlineData("chain")]
    [InlineData("turned")]
    public void ASlotTakesTheSameWorkForEachOfItsParts(string shape)
    {
        var work = new[] { 16, 32, 64, 128 }.Select(Work).ToArray();
        var text = string.Join("\n", work.Select(static x => $"names {x[0]}, operands {x[1]}, rows {x[2]}, Contract parts {x[3]}, terms {x[4]}, classes {x[5]}, keys {x[6]}"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        for (var counter = 0; counter < (shape == "independent" ? work[0].Length : 2); counter++)
        {
            Assert.True(work[3][counter] - work[2][counter] == 2 * (work[2][counter] - work[1][counter]) && work[2][counter] - work[1][counter] == 2 * (work[1][counter] - work[0][counter]), text);
        }

        long[] Work(int n)
        {
            var parts = Enumerable.Range(0, n).Select(i => i == 0 || shape == "independent" ? $"C{i}<i32>" : $"C{i}<T.I{i - 1}>");
            var c = MinimalEmissionTest.Analyze(string.Concat(Enumerable.Range(0, n).Select(static i => $"contract C{i}<K>\n    associate I{i}\n")) +
                $"func f<T is {string.Join(" and ", shape == "turned" ? parts.Reverse() : parts)}>(x: ref/T) -> i32\n    return 1\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return [c.Binding.NameWalkWork, c.Binding.OperandContextWork, c.Binding.ClosureIndexWork, c.Binding.ContractPartWork, c.Binding.TermWalkWork, c.Binding.IdentityClassWork, c.Binding.IdentityKeyWork];
        }
    }
}
