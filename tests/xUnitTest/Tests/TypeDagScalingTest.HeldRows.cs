// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A chain of containers, each naming the previous one in a stored Function Type, is read once per container.</summary>
public partial class TypeDagScalingTest
{
    // R7-P7b-3 (design-b3a §5; B's ruling (z) 6): N containers declared in reverse, each one's Function Type Field naming the previous container
    // during its slot as an input, so each slot's variance is read through the chain (S0's input is contravariant, and each step reverses
    // it; SPEC 15:393, 15:387): even i widens and odd i narrows, all valid (before: UnprovenOriginRelation_Kd at each fit the chain made
    // covariant). The declaration fixed points visit each (Type, polarity, position) once (FirstVisit) and run one OccurrenceVariance per
    // slot per Function Type over its signature, so the work is O(N * k * |signature|) and the interned Types per container are equal
    // across N. One function holds the transfers, so every container has the same two instances. The time is printed, never asserted.
    [Fact]
    public async Task ReverseDeclaredFunctionFieldsAreReadOncePerContainer()
    {
        var cancel = TestContext.Current.CancellationToken;
        var counts = new List<(int N, int Types, long Ms)>();
        foreach (var n in new[] { 16, 32, 64 })
        {
            var source = string.Concat(Enumerable.Range(0, n).Reverse().Select(static i =>
                    $"struct S{i} {{a}}\n    public var g: ({(i == 0 ? "ref/i32" : $"S{i - 1}")} during a) -> isize\n")) +
                $"func f(p: ref/i32, q: ref/i32, {string.Join(", ", Enumerable.Range(0, n).Select(static i => $"w{i}: S{i} during {(i % 2 == 0 ? "q" : "p")}"))}) -> isize\n    origin p outlives q\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    let a{i}: S{i} during {(i % 2 == 0 ? "p" : "q")} = w{i}@move\n")) +
                "    return 4\n" +
                "public func main() => ()\n";
            var run = Task.Run(
                () =>
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var c = MinimalEmissionTest.Analyze(source);
                    var ms = watch.ElapsedMilliseconds;
                    Assert.Empty(c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString())));
                    return (n, c.Types.TypeCount - c.Library.Layer.TypeCount, ms);
                },
                cancel);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
            counts.Add(await run);
        }

        var text = string.Join(", ", counts.Select(static x => $"N {x.N}: {x.Types} Types, {x.Ms} ms"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        // Types per container (HeldRows' ratio): neither OwnFrame nor the walks intern per visit. The increments need not be exact, so the
        // bound is the ratio, not an equality.
        var low = counts[0].Types / (double)counts[0].N;
        var high = counts[2].Types / (double)counts[2].N;
        Assert.True(high <= low * 1.5, text);
    }
}
