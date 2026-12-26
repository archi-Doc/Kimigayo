// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 15.6.4 step 1 (PLAN G3250): a call on a value opens each Origin of its receiver's Type as a region of the call. shared: a Tuple doubled N times as the
    // receiver's Type argument, whose 2^N positions are opened once for each distinct part (OccurrenceOpening), with a deadline, since a walk of each occurrence does
    // not end; past 18 the fit itself doubles per level (PLAN G1335). The argument stands at another Origin, so the function that writes the same contract opens its
    // T by its solve. calls: N calls on one receiver. Counted is what the method adds to that function.
    [Theory]
    [InlineData("shared", 8, 12, 16)]
    [InlineData("calls", 100, 200, 400)]
    public async Task AnOpenedOccurrenceIsLinear(string shape, int small, int middle, int large)
    {
        var cancel = TestContext.Current.CancellationToken;
        var counts = new List<(int N, int Types, long Walks)>();
        foreach (var n in new[] { small, middle, large })
        {
            var run = Task.Run(() => (Method: Count(shape, n, true), Function: Count(shape, n, false)), cancel);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
            var (method, function) = await run;
            counts.Add((n, method.Types - function.Types, method.Walks - function.Walks));
        }

        var text = string.Join(", ", counts.Select(static x => $"N {x.N}: {x.Types} Types, {x.Walks} term walks"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(Grows(static x => x.Types) && Grows(static x => x.Walks), text);

        // At most a tenth more for each further N in the second half than in the first.
        bool Grows(Func<(int N, int Types, long Walks), long> of)
            => (of(counts[2]) - of(counts[1])) / (double)(large - middle) <= Math.Max(0, (of(counts[1]) - of(counts[0])) / (double)(middle - small)) * 1.1;

        static (int Types, long Walks) Count(string shape, int n, bool method)
        {
            const string Types = "struct Bx<T>\n    T is Copy\n    Self is Copy\n    public let t: T\n    public init(t: T) => self.t = t\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n" +
                "func seeF<T>(v: ref/Bx<T>, right: ref/(T, i32)) -> i32\n    T is Copy\n    return right.1\n";
            var source = shape == "shared"
                ? "func f(a: ref/i32, c: ref/i32) -> i32\n    let t0 = (a, a)\n    let w0 = (c, c)\n" + string.Concat(Enumerable.Range(0, n).Select(static i => $"    let t{i + 1} = (t{i}, t{i})\n    let w{i + 1} = (w{i}, w{i})\n")) +
                    $"    let b = Bx.init(t{n})\n    return {(method ? $"b.see((w{n}, 2))" : $"seeF(b@ref, (w{n}, 2))")}\n"
                : "func f(b: ref/Bx<ref/i32 during z>, u: ref/i32 during c) -> i32\n    var s: i32 = 0\n" +
                    string.Concat(Enumerable.Range(0, n).Select(_ => $"    s = {(method ? "b.see((u, 2))" : "seeF(b, (u, 2))")}\n")) + "    return s\n";
            var c = MinimalEmissionTest.Analyze(Types + source + "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return (c.Types.TypeCount - c.Library.Layer.TypeCount, c.Binding.TermWalkWork);
        }
    }

    // SPEC 8.9.2, 15.6.4 step 1 (Binding.NeedsAgreement): what a call proves of its receiver's Type is read once for each part, over N conformances of which each holds by the next: none compares two Types
    // (Mark), so the whole chain is read and the Type opens; or the last does (Eats<T>). Counted are the conditions that the call reads (EvidencePathWork) beside those of the same function without it.
    [Theory]
    [InlineData("F is Mark")]
    [InlineData("F is Eats<T>")]
    public async Task WhatAnOpenedReceiverProvesIsReadOnceForEachPart(string last)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => new[] { 8, 16, 32 }.Select(n => Work(n, true) - Work(n, false)).ToArray(), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var work = await run;
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", work));
        Assert.True(work[0] > 0 && work[2] - work[1] <= (2 * (work[1] - work[0])) + 4, string.Join(", ", work));

        int Work(int n, bool calls)
        {
            var c = MinimalEmissionTest.Analyze(
                "contract Mark\ncontract Gives\ncontract Eats<E>\nstruct It {s}\n    Self is Mark\n    Self is Eats<ref/i32 during s>\n    public let y: ref/i32 during s\n    public init(y: ref/i32 during s) => self.y = y\n" +
                $"struct Wh<F, T>\n    Self is Gives when {last}\n    public let f: F\n    public let t: Option<T>\n    public init(f: F)\n        self.f = f@move\n        self.t = .None\n" +
                "struct Wr<F>\n    F is Gives\n    Self is Gives when F is Gives\n    public let f: F\n    public init(f: F) => self.f = f@move\n" +
                "struct V<K, X>\n    K is Gives\n    X is Copy\n    public let k: K\n    public let x: X\n    public init(k: K, x: X)\n        self.k = k@move\n        self.x = x\n    public func m(self: ref/Self, x: X) -> i32 => 1\n" +
                $"func f(v: ref/(V<{string.Concat(Enumerable.Repeat("Wr<", n))}Wh<It during a, ref/i32 during a>{new string('>', n)}, ref/i32 during a>), x: ref/i32 during a) -> i32\n    return {(calls ? "v.m(x)" : "1")}\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }
}
