// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

public class ConstructorInferenceReuseTest
{
    // SPEC 10.8.1 (DECISIONS R7-M181): the fixed-binding check is a query of the call's own pipeline that tries each candidate of the
    // original group once at the inferred construction Type, and it keeps the selection the written Type makes.
    [Theory]
    [InlineData(4, false)]
    [InlineData(8, false)]
    [InlineData(16, false)]
    [InlineData(16, true)]
    public void TheFixedBindingQueryTriesEachCandidateOnce(int count, bool reverse)
    {
        var inferred = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create("candidates", count, reverse: reverse));
        var written = CompilationTestHelper.Parse(ConstructorInferenceWorkloads.Create("candidates", count, explicitType: true, reverse));
        inferred.Binding.MeasureCallInference = true;
        Assert.True(inferred.Bind().IsComplete, MinimalEmissionTest.Describe(inferred));
        Assert.True(written.Bind().IsComplete, MinimalEmissionTest.Describe(written));
        Assert.Equal(count, inferred.Binding.InferenceMetrics.FixedChecks);
        Assert.Equal(count * (count - 1) / 2, inferred.Binding.InferenceMetrics.Correlations);
        Assert.Equal(Selected(written), Selected(inferred));

        static string Selected(Compilation c)
        {
            var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.CallOf()?.DeclaringType?.Symbol?.Name == "Box");
            return call.CallOf()!.Target.Declaration.ToString() + Binding.DiagnosticTypeName(call.TypeOf()!);
        }
    }

    [Theory]
    [InlineData("ambiguous", nameof(BindingFailure.Ambiguous))]
    [InlineData("unbound", nameof(BindingFailure.UnboundTypeArgument))]
    [InlineData("conflict", nameof(BindingFailure.NoApplicableCandidate))]
    [InlineData("correlation", nameof(BindingFailure.UnprovenAcquisitionCorrelation))]
    [InlineData("selection", nameof(BindingFailure.ConstructorSelectionChanged))]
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
}
