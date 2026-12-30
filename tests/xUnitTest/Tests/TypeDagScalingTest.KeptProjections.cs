// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 15.3.5, 15.6 (PLAN G4072): the projections that declarations store (DeclarationSchema.Kept): n of one declaration, one that n declarations have, each in the one before,
    // and n of which each has the next in what it is. The visits of the slots, the parts that the position lists' walks take and the Binding's work together grow linearly in n; the
    // time is printed.
    [Theory]
    [InlineData("wide")]
    [InlineData("nested")]
    [InlineData("deep")]
    public void StoredProjectionsAreWalkedOnceEach(string shape)
    {
        int[] counts = shape == "deep" ? [14, 28, 56, 112] : [7, 14, 28, 56];
        var (steps, times) = (new long[counts.Length], new long[counts.Length]);
        for (var i = 0; i < counts.Length; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var c = MirBuildTest.Compile(StoredProjections(shape, counts[i]));
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            c.Analyze();
            Assert.Empty(c.Problems);
            (steps[i], times[i]) = (c.Binding.SlotWork.Visits + c.Binding.PositionWork + c.Binding.TermWalkWork, watch.ElapsedMilliseconds);
        }

        var text = $"{shape} n {string.Join(", ", counts)}: work {string.Join(", ", steps)}; ms {string.Join(", ", times)}";
        TestContext.Current.TestOutputHelper?.WriteLine(text);
        Assert.True(steps[0] < steps[1] && MirBorrowsTest.Grows(steps[..3], 2.5) && MirBorrowsTest.Grows(steps[1..], 2.5), text);
    }

    private static string StoredProjections(string shape, int n)
    {
        string Lines(Func<int, string> line) => string.Concat(Enumerable.Range(1, n).Select(line));
        const string Work = "    Self is Work\n";
        var (items, types, holder) = shape switch
        {
            "wide" => (Lines(static i => $"    associate I{i}\n"), string.Empty, $"Desk<Fill{{w}}>"),
            "nested" => ("    associate I1\n", Lines(static i => $"struct Tray{i}<C>\n    C is Work\n    public let item: {(i == 1 ? "Desk" : $"Tray{i - 1}")}<C>\n"), $"Tray{n}<Fill{{w}}>"),
            _ => ("    associate I1\n", Lines(static i => $"struct Step{i} {{origin w}}\n{Work}    associate Work.I1 is Option<rc/Desk<{(i == 1 ? "Fill" : $"Step{i - 1}")}{{w}}>>\n    let line: ref{{w}}/string\n"), $"Desk<Step{n}{{w}}>"),
        };
        var fields = shape == "wide" ? Lines(static i => $"    public let item{i}: C.I{i}\n") : "    public let item: C.I1\n";
        var given = shape == "wide" ? Lines(static i => $"    associate Work.I{i} is ref{{w}}/string\n") : "    associate Work.I1 is ref{w}/string\n";
        return $"contract Work\n{items}struct Fill {{origin w}}\n{Work}{given}    let line: ref{{w}}/string\nstruct Desk<C>\n    C is Work\n{fields}{types}" +
            $"func pass(desk: {holder.Replace("{w}", "{origin w}", StringComparison.Ordinal)}, line: ref{{w}}/string) -> {holder} => desk@move\n" +
            $"func again(desk: {holder.Replace("{w}", "{origin w}", StringComparison.Ordinal)}, line: ref{{w}}/string) -> {holder} => pass(desk@move, line)\n{LayerMain}";
    }
}
