// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>PLAN G2947 (SPEC 14.9.2 steps 2-3): a source that waits beside a typed one is checked against the form of the typed one's Type, which opens
/// regions of the source's own (Binding's PartForm). The form opens a part that holds others once, so its regions are linear in the distinct parts, and
/// a join interns a constant number of Types.</summary>
public partial class TypeDagScalingTest
{
    // shared: a Tuple doubled N times, whose form has 2^N regions when each occurrence is opened apart (a check of N 12 took 20 s against 4 s), so the
    // check has a deadline and fails, never hangs; past 18 the fit itself doubles per level, with every Type written too (PLAN G1335). joins: N joins in
    // one body, each source of one Type; chain: each join's typed source is the last one's local. Counted is what the waiting sources add to the
    // same program with typed ones, so what a program of the size costs without them is no part of it. sink, sink-typed: a Type doubled so whose Origin
    // stands at a contravariant position, where the place's own region stands: one for a pair of parts, not one for each occurrence (PLAN G1421); the
    // second part waits, or is typed at another Origin. Their sizes lie past the bound of MIR's destruction walk (depth 32, MirTypes.Destruction): up
    // to 9 levels it reads E's Field at the place's own region, from 10 on no more, so three Types go once, between two equal slopes. The layout read
    // that Field at every level, which hid the step, until it was of the settled Type (TyCtxt.Settled, DECISIONS R7-M659).
    [Theory]
    [InlineData("shared", 8, 12, 16)]
    [InlineData("joins", 200, 400, 800)]
    [InlineData("chain", 200, 400, 800)]
    [InlineData("sink", 10, 14, 18)]
    [InlineData("sink-typed", 10, 14, 18)]
    public async Task AWaitedPartsFormIsLinear(string shape, int small, int middle, int large)
    {
        var cancel = TestContext.Current.CancellationToken;
        var counts = new List<(int N, int Types, long Walks)>();
        foreach (var n in new[] { small, middle, large })
        {
            var run = Task.Run(() => (Waits: Count(shape, n, true), Typed: Count(shape, n, false)), cancel);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
            var (waits, typed) = await run;
            counts.Add((n, waits.Types - typed.Types, waits.Walks - typed.Walks));
        }

        var text = string.Join(", ", counts.Select(static x => $"N {x.N}: {x.Types} Types, {x.Walks} term walks"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True((counts[2].Types - counts[1].Types) / (double)(large - middle) <= (counts[1].Types - counts[0].Types) / (double)(middle - small) * 1.1, text);
        Assert.True((counts[2].Walks - counts[1].Walks) / (double)(large - middle) <= (counts[1].Walks - counts[0].Walks) / (double)(middle - small) * 1.1, text);

        static (int Types, long Walks) Count(string shape, int n, bool waits)
        {
            var source = shape switch
            {
                "shared" => "func some<T>(t: T) -> Option<T> => .Some(t@move)\nfunc f(c: bool, w: ref/i32) -> i32\n    let t0 = (w, w)\n" +
                    string.Concat(Enumerable.Range(0, n).Select(static i => $"    let t{i + 1} = (t{i}, t{i})\n")) + $"    let p = some(t{n})\n    let d = if c => p else => {(waits ? ".None" : "p")}\n    return 0\n",
                "joins" => "func f(c: bool, p: Option<ref/i32 during y>, w: ref/i32, y: ref/i32) -> i32\n" +
                    string.Concat(Enumerable.Range(0, n).Select(i => $"    let d{i} = if c => p else => {(waits ? ".Some(w)" : "p")}\n")) + "    return 0\n",
                "sink" or "sink-typed" => "struct E {s}\n    public let call: (ref/i32 during s) -> i32\nfunc twice<T>(t: T) -> Option<(T, T)> => .None\nfunc f(c: bool, a: E{p}, b: E{q}) -> i32\n" +
                    "    origin q.s outlives p.s\n    let a0 = twice(a@move)\n    let b0 = twice(b@move)\n" +
                    string.Concat(Enumerable.Range(0, n).Select(static i => $"    let a{i + 1} = twice(a{i}@move)\n    let b{i + 1} = twice(b{i}@move)\n")) +
                    $"    let d = if c => a{n}@move else => {(!waits ? $"a{n}@move" : shape == "sink" ? ".None" : $"b{n}@move")}\n    return 0\n",
                _ => "func f(c: bool, d0: Option<ref/i32 during y>, w: ref/i32, y: ref/i32) -> i32\n" +
                    string.Concat(Enumerable.Range(0, n).Select(i => $"    let d{i + 1} = if c => d{i} else => {(waits ? ".Some(w)" : $"d{i}")}\n")) + "    return 0\n",
            };
            var c = MinimalEmissionTest.Analyze(source + "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return (c.Types.TypeCount - c.Library.Layer.TypeCount, c.Binding.TermWalkWork);
        }
    }
}
