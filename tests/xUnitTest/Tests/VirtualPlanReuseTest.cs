// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Verification;
using Xunit;

namespace XunitTest;

public sealed class VirtualPlanReuseTest
{
    [Theory]
    [InlineData(1, 1, 0, "obj")]
    [InlineData(8, 1, 0, "obj")]
    [InlineData(4, 8, 0, "rc")]
    [InlineData(4, 32, 0, "arc")]
    [InlineData(2, 1, 32, "obj")]
    [InlineData(2, 1, 128, "obj")]
    public void ScalingWorkloadsExecuteTheSameSelectedContracts(int depth, int slots, int aliases, string mode)
        => ScalarEmissionTest.EmitFixture($"VirtualPlanD{depth}S{slots}A{aliases}{mode}", VerificationWorkloads.VirtualPlans(depth, slots, aliases, mode), string.Empty);

    [Theory]
    [InlineData(8, 1, 0)]
    [InlineData(4, 32, 0)]
    [InlineData(2, 1, 128)]
    [Trait("Purpose", "Allocation")]
    public void FixedScalingWorkloadsReuseAllCompilerPhases(int depth, int slots, int aliases)
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.VirtualPlans(depth, slots, aliases));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }
}
