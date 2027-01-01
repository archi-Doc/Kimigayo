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
                : "func f(b: ref/Bx<ref{origin z}/i32>, u: ref{origin c}/i32) -> i32\n    var s: i32 = 0\n" +
                    string.Concat(Enumerable.Range(0, n).Select(_ => $"    s = {(method ? "b.see((u, 2))" : "seeF(b, (u, 2))")}\n")) + "    return s\n";
            var c = MinimalEmissionTest.Analyze(Types + source + "public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return (c.Types.TypeCount - c.Library.Layer.TypeCount, c.Binding.TermWalkWork);
        }
    }

    // SPEC 15.6.4 step 1 (Binding.OpenOccurrence): each of N clauses compares two Types, so 2N regions are kept and each is asked for once more with the others kept. Counted are the references that the
    // proofs of the call read (ReferenceWork) and the Types that it forms, beside those of the same function without it.
    [Fact]
    public void EachRegionThatAReceiverKeepsIsAskedForOnce()
    {
        var work = new[] { 4, 8, 16, 32 }.Select(static n => (N: n, With: Work(n, true), Without: Work(n, false))).Select(static x => (x.N, References: x.With.References - x.Without.References, Types: x.With.Types - x.Without.Types, x.With.Time)).ToArray();
        var text = string.Join(", ", work.Select(static x => $"N {x.N}: {x.References} references, {x.Types} Types, {x.Time:0.0} ms"));
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(work[3].References - work[2].References <= (2 * (work[2].References - work[1].References)) + 4, text);

        static (int References, int Types, double Time) Work(int n, bool calls)
        {
            string Each(Func<int, string> part) => string.Concat(Enumerable.Range(0, n).Select(part));
            var program =
                "contract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\nstruct It {origin s}\n    Self is Eats<ref{s}/i32>\n    public let y: ref{s}/i32\n    public func eat(self: ref/Self, e: ref{s}/i32) -> i32 => 1\n" +
                $"struct V<{Each(static i => $"I{i}, T{i}, ")}X>\n{Each(static i => $"    I{i} is Eats<T{i}>\n")}    X is Copy\n{Each(static i => $"    public let i{i}: I{i}\n    public let t{i}: T{i}\n")}    public let x: X\n    public func m(self: ref/Self, x: X) -> i32 => 1\n" +
                $"func f(v: ref/(V<{Each(static i => $"It{(i == 0 ? "{origin a}" : "{a}")}, ref{{a}}/i32, ")}ref{{a}}/i32>), x: ref{{origin c}}/i32) -> i32\n    return {(calls ? "v.m(x)" : "1")}\npublic func main() => ()\n";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var c = MinimalEmissionTest.Analyze(program);
            var time = clock.Elapsed.TotalMilliseconds;
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return (c.Binding.ReferenceWork, c.Types.TypeCount, time);
        }
    }

    // SPEC 8.9.2, 15.6.4 step 1 (Binding.UnprovenRegions): what a call proves of its receiver's Type is read once for each part, over N conformances of which each holds by the next, also where the last
    // compares two Types (Eats<T>), whose Origins the receiver keeps. Counted are the references that the proofs of the call read (ReferenceWork) beside those of the same function without it: `references` for each part, as the
    // row stands alone and is judged once, at the Origins of its use (SPEC 10.1). A second asking of the whole reads one more for each, as what is Proven for good is kept, and is refused.
    [Theory]
    [InlineData("F is Mark", 3)]
    [InlineData("F is Eats<T>", 5)]
    public async Task WhatAnOpenedReceiverProvesIsReadOnceForEachPart(string last, int references)
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => new[] { 8, 16, 32 }.Select(n => Work(n, true) - Work(n, false)).ToArray(), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var work = await run;
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", work));
        Assert.True(work[0] > 0 && work[1] - work[0] < 8 * (references + 1) && work[2] - work[1] < 16 * (references + 1), string.Join(", ", work));

        int Work(int n, bool calls)
        {
            var c = MinimalEmissionTest.Analyze(
                "contract Mark\ncontract Gives\ncontract Eats<E>\nstruct It {origin s}\n    Self is Mark\n    Self is Eats<ref{s}/i32>\n    public let y: ref{s}/i32\n    public init(y: ref{s}/i32) => self.y = y\n" +
                $"struct Wh<F, T>\n    Self is Gives when {last}\n    public let f: F\n    public let t: Option<T>\n    public init(f: F)\n        self.f = f@move\n        self.t = .None\n" +
                "struct Wr<F>\n    Self is Gives when F is Gives\n    public let f: F\n    public init(f: F) => self.f = f@move\n" +
                "struct V<K, X>\n    K is Gives\n    X is Copy\n    public let k: K\n    public let x: X\n    public init(k: K, x: X)\n        self.k = k@move\n        self.x = x\n    public func m(self: ref/Self, x: X) -> i32 => 1\n" +
                $"func f(v: ref/(V<{string.Concat(Enumerable.Repeat("Wr<", n))}Wh<It{{origin a}}, ref{{a}}/i32>{new string('>', n)}, ref{{a}}/i32>), x: ref{{a}}/i32) -> i32\n    return {(calls ? "v.m(x)" : "1")}\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.ReferenceWork;
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3923; Binding.EvidenceOf): of N conformances of which each holds by the next and by a Callable of its own, compared over regions of its own, a walk of evidence asks at each whether it holds, which
    // rests on all below, and each comparison reads what the receiver's Type gives by such a walk. A walk proves each once (ProofInRequest), so the references that the proofs of the call read grow by the square, one walk for each Callable.
    [Fact]
    public async Task AWalkProvesEachConformanceOfAnOpenedReceiverOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => new[] { 8, 16, 32, 64 }.Select(static n => Work(n, true) - Work(n, false)).ToArray(), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var work = await run;
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", work));
        Assert.True(work[0] > 0 && work[2] <= 4 * work[1] && work[3] <= 4 * work[2], string.Join(", ", work));

        static int Work(int n, bool calls)
        {
            var c = MinimalEmissionTest.Analyze(
                "contract Gives\nstruct Wh<F, T>\n    Self is Gives when F is Callable<(T) -> i32>\n    public let f: F\n    public let t: T\n" +
                "struct Wr<F, G, T>\n    Self is Gives when F is Gives, G is Callable<(T) -> i32>\n    public let f: F\n    public let g: G\n    public let t: T\n" +
                "struct V<K, X>\n    K is Gives\n    X is Copy\n    public let k: K\n    public let x: X\n    public func m(self: ref/Self, x: X) -> i32 => 1\n" +
                $"func f(v: ref/(V<{string.Concat(Enumerable.Repeat("Wr<", n))}Wh<((ref{{origin a}}/i32) -> i32), ref{{a}}/i32>{string.Concat(Enumerable.Repeat(", ((ref{a}/i32) -> i32), ref{a}/i32>", n))}, ref{{a}}/i32>), x: ref{{a}}/i32) -> i32\n" +
                $"    return {(calls ? "v.m(x)" : "1")}\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.ReferenceWork;
        }
    }

    // SPEC 15.3.5, 15.6.4 step 1 (DECISIONS BU-19, PLAN G492-a): the input of a call that opened its receiver stands at the call's regions, so an argument of the same Type differs from it at each
    // Origin position and its first fit fails there (FitsTypeAt). A Tuple doubled N times has 2^N of them, which each walk relates, and keeps, once for each distinct part (enteredParts, fittingParts), so the
    // relation's steps (RelationVisitWork) grow by the same step at each level, the fits of the chain's own `let`s included (ALetDagsRelationWalkStepsGrowEquallyAtEachLevel). So do the
    // steps of what reads the argument before the fit and behind it (TermWalkWork, SlotWalkWork; PLAN G4281): the match of its Origins and slots, their bounds, and the rows of the fit.
    [Theory]
    [InlineData("b + (t{0}, 2)")]
    [InlineData("b.see((t{0}, 2))")]
    public void AnArgumentThatDiffersFromAnOpenedInputIsRelatedOnceForEachPart(string call)
    {
        long[] work = [.. new[] { 8, 10, 12, 14 }.Select(n =>
        {
            var c = MinimalEmissionTest.Analyze(
                "struct Bx<T>\n    T is Copy\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is i32\n    public let t: T\n    public init(t: T) => self.t = t\n" +
                "    public func added(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n" +
                $"func f(a: ref/i32) -> i32\n    let t0 = (a, a)\n{string.Concat(Enumerable.Range(0, n).Select(static i => $"    let t{i + 1} = (t{i}, t{i})\n"))}" +
                $"    let b = Bx.init(t{n})\n    let r = {string.Format(System.Globalization.CultureInfo.InvariantCulture, call, n)}\n    return r\npublic func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.RelationVisitWork + c.Binding.TermWalkWork + c.Binding.SlotWalkWork;
        })];
        Assert.True(work[0] < work[1] && work[3] - (2 * work[2]) + work[1] == work[2] - (2 * work[1]) + work[0], string.Join(' ', work));
    }
}
