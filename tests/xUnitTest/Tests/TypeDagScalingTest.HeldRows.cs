// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>O-560 (a) (design-b2a §5 note 6): a Closure Type's held row is a part of the Type (PartsOf), so N Boxes over N distinct
/// borrows, each Box's `f` joined with the next one's, intern Types linear in N, and each join records once. Each join is invalid
/// (SPEC 15.3.5, 15.6.5): `f`'s signature names no `T`, so its held slot is invariant and the join needs `x(i) == x(i + 1)`, two fixed
/// Origins that no premise relates. Until G443 forms the common Type's Origins over every source, a join whose sources differ in
/// Origins alone is the located Unsupported_Kd (FailJoin, R7-P7b-2 commit 2, design-b23-stop7 §2), N - 1 in all; G443's unit makes
/// each the UnprovenOriginRelation_Kd it is. The time is printed, never asserted.</summary>
public partial class TypeDagScalingTest
{
    [Fact]
    public async Task HeldRowsOfJoinedBoxesAreLinearInTheBoxes()
    {
        const string Box = "struct Box<T>\n    T is Copy\n    public var v: T\n    public var f = func [] () -> isize => 4\n" +
            "    public init(v: T) => self.v = v\n";
        var cancel = TestContext.Current.CancellationToken;
        var counts = new List<(int N, int Types, long Ms)>();
        foreach (var n in new[] { 10, 20, 40 })
        {
            var source = Box + $"func pick(c: bool, {string.Join(", ", Enumerable.Range(0, n).Select(static i => $"x{i}: ref/i32"))}) -> isize\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    let b{i} = Box<ref/i32>.init(v: x{i})\n")) +
                string.Concat(Enumerable.Range(0, n - 1).Select(static i => $"    let g{i} = if c => b{i}.f else => b{i + 1}.f\n")) +
                "    return 4\npublic func main() => ()\n";
            var run = Task.Run(
                () =>
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var c = MinimalEmissionTest.Analyze(source);
                    var ms = watch.ElapsedMilliseconds;
                    var codes = c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString()));
                    Assert.Equal(Enumerable.Repeat("Unsupported_Kd", n - 1), codes);
                    return (n, c.Types.TypeCount - c.Library.Layer.TypeCount, ms);
                },
                cancel);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
            counts.Add(await run);
        }

        var text = string.Join(", ", counts.Select(static x => $"N {x.N}: {x.Types} Types, {x.Ms} ms"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        // Types per Box: the library's level is not counted, and the program's fixed part only lowers the N 40 quotient.
        var low = counts[0].Types / (double)counts[0].N;
        var high = counts[2].Types / (double)counts[2].N;
        Assert.True(high <= low * 1.5, text);
    }
}
