// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class GenericAdaptationOriginTest
{
    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void CreationPreservesTheCompletePayloadAndItsLoan(string mode)
    {
        var source = "struct View{origin source}\n    public let value: ref{source}/i32\n    public init(value: ref{source}/i32) => self.value = value\n" +
            "func box<s/T>(value: View) -> s/View{value.source}\n    s is object\n    return value@move@s\n" +
            $"var number = 7\nlet handle = box<{mode}/i32>(View.init(number@ref))\n" +
            "require handle.value@follow == 7 else => $abort(\"loan\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationLoan" + mode, source, 1, 1, 24);
        var invalid = MinimalEmissionTest.Analyze(source.Replace("require handle.value", "number = 8\nrequire handle.value", StringComparison.Ordinal));
        Assert.True(invalid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(invalid));
        Assert.False(invalid.Analysis.IsVerified);
        Assert.False(invalid.Generate(TextWriter.Null));
    }
}
