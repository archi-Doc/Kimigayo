// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>PLAN G4181, G3809 (SPEC 4.2, 4.4.2): a length is a DAG too, since a sum may name one constant twice. A reading of a length evaluates each
/// constant once (Binding's EvaluateLength), and the declaration is asked once for each distinct part of its Types whether it states a length
/// (ProveLength).</summary>
public partial class TypeDagScalingTest
{
    // Forty constants, `a0` first, each naming the one before twice or three times, as locals of a generic function or as a group's, and a Tuple doubled
    // forty times by aliases beside the length that the header states: as a tree each walk meets 2^40 or more, so the check has a deadline and fails,
    // never hangs. The records are those of the same program with two constants.
    [Theory]
    [InlineData("x: ref/[N of u8]", "N", "@ + @", "[a40 of u8] = true", "InvalidTypeFormation_Kd a40")]
    [InlineData("x: ref/[N of u8]", "1", "@ + @ - @", "[a40 of u8] = [7]", "")]
    [InlineData("x: ref/[N of u8]", "1", "@ + @", "Option<[a40 of u8]> = .None", "InvalidTypeFormation_Kd a40")]
    [InlineData("x: ref/[G.a40 of u8]", "N", "@", "Option<[a40 of u8]> = .None", "")]
    [InlineData("p: ref/P40, x: ref/[(N + N) of u8]", "N + N", "@", "Option<[a40 of u8]> = .None", "")]
    [InlineData("p: ref/P40, x: ref/[N of u8]", "N + N", "@", "Option<[a40 of u8]> = .None", "InvalidTypeFormation_Kd a40")]
    public async Task ALengthIsReadOnceForItsDistinctParts(string inputs, string first, string next, string local, string records)
    {
        var source = "alias P0 = i32\n" + string.Concat(Enumerable.Range(1, 40).Select(static k => $"alias P{k} = (P{k - 1}, P{k - 1})\n")) +
            "group G\n" + Chain("    public let a{0}: isize = {1}\n", "1", "@ + @ - @") +
            $"func f<length N>({inputs})\n" + Chain("    let a{0} = {1}\n", first, next) + $"    let z: {local}\n    ()\npublic func main() => ()\n";
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MinimalEmissionTest.Analyze(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var c = await run;
        Assert.Equal(records.Length == 0, c.Binding.Result.IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));

        static string Chain(string line, string first, string next)
            => string.Concat(Enumerable.Range(0, 41).Select(k => string.Format(line, k, k == 0 ? first : next.Replace("@", $"a{k - 1}"))));
    }
}
