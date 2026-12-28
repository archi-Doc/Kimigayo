// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

public class ConstructorInferenceReuseTest
{
    // SPEC 10.8.1 (DECISIONS R7-M181, the owner's O-582 B): a group whose selected row is Stable at the construction and whose other
    // rows are rejected at every construction already is the fixed-binding query's answer, so FB does not ask (FixedReuses counts the
    // group's rows), and the selection is the one the written Type makes.
    [Theory]
    [InlineData(4, false)]
    [InlineData(8, false)]
    [InlineData(16, false)]
    [InlineData(16, true)]
    public void AStableWinnerAnswersTheFixedBindingQuery(int count, bool reverse)
    {
        var inferred = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create("candidates", count, reverse: reverse));
        var written = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create("candidates", count, explicitType: true, reverse));
        inferred.Binding.MeasureCallInference = true;
        Assert.True(inferred.Bind().IsComplete, MinimalEmissionTest.Describe(inferred));
        Assert.True(written.Bind().IsComplete, MinimalEmissionTest.Describe(written));
        Assert.Equal(count, inferred.Binding.InferenceMetrics.FixedReuses);
        Assert.Equal(0, inferred.Binding.InferenceMetrics.FixedChecks);
        Assert.Equal(count * (count - 1) / 2, inferred.Binding.InferenceMetrics.Correlations);
        Assert.Equal(Selected(written), Selected(inferred));
    }

    // SPEC 10.8.1: each call's group, one Stable init, answers its own query.
    [Fact]
    public void EachCallsStableWinnerAnswersItsQuery()
    {
        var c = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create("calls", 8));
        c.Binding.MeasureCallInference = true;
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(8, c.Binding.InferenceMetrics.FixedReuses);
        Assert.Equal(0, c.Binding.InferenceMetrics.FixedChecks);
    }

    // SPEC 10.8.1: any other group asks the query, which keeps the written Type's selection and failures. The first winner fits a
    // literal, so it is not Stable; the second's loser fails at an input that reads T, so it is no IndependentRejection (a Stable winner
    // alone does not answer). The third's Stable winner answers, whose Unknown premise is the call's obligation (SPEC 10.1).
    [Theory]
    [InlineData("struct Box<T>\n    public init(value: T) => ()\nlet v = Box.init(42)\n", "i32", 1, 0, "")]
    [InlineData("struct Tag<T>\n    public init() => ()\nstruct Box<T>\n    public init(value: (T, bool), other: Tag<T>) => ()\n    public init(value: (T, bool), other: i64) => ()\nlet p: (i32, bool) = (1, true)\nlet m: i64 = 2\nlet v = Box.init(p, m)\n", "i32", 2, 0, "")]
    [InlineData("struct Box<T>\n    public var tag: i32 = 0\n    public init(value: T)\n        T is Equatable\n        self.tag = 2\nfunc make<U>(value: U) -> i32\n    let box = Box.init(value@move)\n    return box.tag\n", "U", 0, 1, "UnprovenConstraint")]
    public void TheQueryIsAskedUnlessTheGroupAnswersIt(string source, string construction, int checks, int reuses, string failures)
    {
        var inferred = CompilationTestHelper.Parse(source);
        var written = CompilationTestHelper.Parse(source.Replace("Box.init", $"Box<{construction}>.init", StringComparison.Ordinal));
        inferred.Binding.MeasureCallInference = true;
        inferred.Bind();
        written.Bind();
        Assert.Equal(failures, string.Join(' ', inferred.Binding.Issues.Select(static x => x.Failure)));
        Assert.Equal(failures, string.Join(' ', written.Binding.Issues.Select(static x => x.Failure)));
        Assert.Equal(checks, inferred.Binding.InferenceMetrics.FixedChecks);
        Assert.Equal(reuses, inferred.Binding.InferenceMetrics.FixedReuses);
        Assert.Equal(Selected(written), Selected(inferred));
    }

    [Theory]
    [InlineData("ambiguous", nameof(BindingRequirement.Ambiguous))]
    [InlineData("unbound", nameof(BindingRequirement.UnboundTypeArgument))]
    [InlineData("conflict", nameof(BindingRequirement.NoApplicableCandidate))]
    [InlineData("correlation", nameof(BindingRequirement.UnprovenAcquisitionCorrelation))]
    [InlineData("selection", nameof(BindingRequirement.ConstructorSelectionChanged))]
    public void FailureWorkloadsKeepTheirIndependentExpectedOutcome(string axis, string expected)
    {
        var c = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create(axis, 1));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Failure.ToString() == expected);
    }

    // A warm Bind repeats the previous warm Bind's inference work and allocates nothing. PLAN G949 S1-1 (c12): the first Bind's work
    // includes the library pass, which no later Bind runs, so the work is read from the second Bind on.
    [Theory]
    [InlineData("candidates", 16)]
    [InlineData("slots", 65)]
    [InlineData("depth", 8)]
    [InlineData("calls", 32)]
    [Trait("Purpose", "Allocation")]
    public void GrowingWorkloadsRetainBoundedStorageAndAllocateNothing(string axis, int count)
    {
        var c = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create(axis, count));
        c.Binding.MeasureCallInference = true;
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var before = c.Binding.InferenceMetrics;
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
        Assert.Equal(before, c.Binding.InferenceMetrics);
        Assert.InRange(before.SlotWordCapacity, 0, 256);
        Assert.InRange(before.ContractCapacity, 0, 256);
        Assert.InRange(before.DependencyCapacity, 0, 256);
    }

    // The Box construction's published selection and Type; null when the call publishes none (a failed obligation).
    private static string? Selected(Compilation c)
    {
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().SingleOrDefault(x => x.CallOf()?.DeclaringType?.Symbol?.Name == "Box");
        return call is null ? null : call.CallOf()!.Target.Declaration.ToString() + Binding.DiagnosticTypeName(call.TypeOf()!);
    }
}
