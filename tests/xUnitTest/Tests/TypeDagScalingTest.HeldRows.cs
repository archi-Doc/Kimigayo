// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>O-560 (a) (design-b2a §5 note 6): a Closure Type's held row is a part of the Type (PartsOf), so N Boxes over N distinct
/// borrows, each Box's `f` joined with the next one's, intern Types linear in N, and each join records its own relations. Each join is
/// invalid (SPEC 15.3.5, 15.6.5): `f`'s signature names no `T`, so its held slot is invariant and the join needs `x(i) == x(i + 1)`,
/// two fixed Origins that no premise relates. A join whose sources differ in Origins alone leaves BU-156's Position arm (R7-I2 e1 F3;
/// F's I2D2-49 item 3, I2D2-50 item 5), so each join is UnprovenOriginRelation_Kd for each unproven direction of that equality, as
/// g2j's join is, 2 (N - 1) in all. The time is printed, never asserted.</summary>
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
                    Assert.Equal(Enumerable.Repeat("UnprovenOriginRelation_Kd", 2 * (n - 1)), codes);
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

    // R7-P7b-3 (design-b3a §5; B's ruling (z) 6): N containers declared in reverse, each one's Field Closure naming the previous container
    // during its slot as an input, so each slot's variance is read through the chain (S0's input is contravariant, and each step reverses
    // it; SPEC 15:393, 15:387): even i widens and odd i narrows, all valid (before: UnprovenOriginRelation_Kd at each fit the chain made
    // covariant). The declaration fixed points visit each (Type, polarity, position) once (FirstVisit) and run one OccurrenceVariance per
    // held slot per Closure Type over its signature, so the work is O(N * k * |signature|) and the interned Types per container are equal
    // across N. The time is printed, never asserted.
    [Fact]
    public async Task ReverseDeclaredClosureSignaturesAreReadOncePerContainer()
    {
        var cancel = TestContext.Current.CancellationToken;
        var counts = new List<(int N, int Types, long Ms)>();
        foreach (var n in new[] { 16, 32, 64 })
        {
            var source = string.Concat(Enumerable.Range(0, n).Reverse().Select(static i =>
                    $"struct S{i} {{a}}\n    public var g = func [] (y: {(i == 0 ? "ref/i32" : $"S{i - 1}")} during a) -> isize => 4\n    public init() => ()\n")) +
                string.Concat(Enumerable.Range(0, n).Select(static i =>
                    $"func f{i}(p: ref/i32, q: ref/i32, w: S{i} during {(i % 2 == 0 ? "q" : "p")}) -> isize\n    origin p outlives q\n" +
                    $"    let a: S{i} during {(i % 2 == 0 ? "p" : "q")} = w@move\n    return 4\n")) +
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
        // Types per container (HeldRows' ratio): neither OwnFrame nor the walks intern per visit. The increments are not exact (N 16, 32
        // and 64 intern 224, 448 and 890 Types), so the bound is the ratio, not an equality.
        var low = counts[0].Types / (double)counts[0].N;
        var high = counts[2].Types / (double)counts[2].N;
        Assert.True(high <= low * 1.5, text);
    }
}
