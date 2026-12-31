// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G3126: a Type is a DAG and its text a tree, so a record writes a bounded text of it (DiagnosticLimits.TypeText), as Hover does.</summary>
public partial class TypeDagScalingTest
{
    private const string AskedFor = "Call need requires T is Owned; this condition cannot be proven for ";

    // SPEC 15.2.3, 23.1: a Tuple of two equal parts at each of n levels, over a borrow that is asked for Owned, is one record at the call, whose
    // Note shows the Type's first characters, and its last ones while the text stays below the limit (2^16 leaves). Written whole, 30 levels
    // ended in CheckFaulted_Kd after 31 s and 4 GB.
    [Theory]
    [InlineData(6, true)]
    [InlineData(16, true)]
    [InlineData(20, false)]
    [InlineData(30, false)]
    [InlineData(60, false)]
    public async Task ARecordWritesABoundedTextOfASharedType(int levels, bool whole)
    {
        var source = "struct S0<T>\n    public let v: T\n" + string.Concat(Enumerable.Range(1, levels).Select(static i => $"struct S{i}<T>\n    public let s: S{i - 1}<(T, T)>\n")) +
            $"func need<T>(x: ref/T)\n    T is Owned\n    return\nfunc f(x: ref/S{levels}<ref{{origin a}}/i32>) => need(x{string.Concat(Enumerable.Repeat(".s", levels))}.v@ref)\npublic func main() => ()\n";
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => DiagnosticCorpus.Check(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var records = (await run).Diagnostics;
        var record = Assert.Single(records, static x => x.Code != nameof(DiagnosticCode.GenerationResourceLimit_Kd));
        Assert.Equal(levels < 30 ? 1 : 2, records.Length); // A value of 2^30 parts is past the size that can be generated, borrowed or not.
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), source.IndexOf("need(x", StringComparison.Ordinal)), (record.Code, record.Span!.Value.Start));
        var (start, end) = (new string('(', levels - 6), new string(')', levels - 6));
        var inner = "ref/i32";
        for (var i = 0; i < 6; i++)
        {
            inner = $"({inner}, {inner})";
        }

        var head = (DiagnosticLimits.NoteLength * 2) / 3;
        Assert.Equal((AskedFor + start + inner)[..head], record.Note![..head]);
        Assert.EndsWith(whole ? (inner + end)[^100..] : "…), …), …)", record.Note, StringComparison.Ordinal);
        Assert.Equal(DiagnosticLimits.NoteLength, record.Note.Length);
    }

    // The limit's edge: `(i32, .., i32)` has 5n characters, and its last part begins at 5n - 4. One that begins within the limit is written,
    // the next is the mark; what closes the Type is written behind both.
    [Fact]
    public void ATypeThatBeginsPastTheLimitIsTheMark()
    {
        var c = CompilationTestHelper.BindSuccess("()");
        var within = (DiagnosticLimits.TypeText + 4) / 5;
        Assert.Equal(DiagnosticLimits.TypeText, (5 * within) - 4);
        Assert.Equal(Written(within, "i32"), Binding.DiagnosticTypeName(Tuple(within)));
        Assert.Equal(Written(within + 1, DiagnosticText.Elision), Binding.DiagnosticTypeName(Tuple(within + 1)));

        BoundType Tuple(int count) => c.Types.Tuple(Enumerable.Repeat(BoundType.I32, count).ToArray());
        static string Written(int count, string last) => $"({string.Concat(Enumerable.Repeat("i32, ", count - 1))}{last})";
    }
}
