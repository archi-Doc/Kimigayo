// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class CallCompletionBindingTest
{
    [Theory]
    [InlineData("Source.(Hidden).Element", "i32")]
    [InlineData("i32", "Source.(Hidden).Element")]
    public void LateApiFailureInvalidatesEarlierCallPlan(string input, string result)
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\n    associate Element\npublic struct Source\n    Self is Hidden\n    associate Hidden.Element is i32\npublic group Api\n    public func identity(value: " + input + ") -> " + result + " => value\ngroup Consumer\n    func call() => Api.identity(1)");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.Null(Call(c).CallOf());
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Null(Call(restored).CallOf());
    }

    [Fact]
    public void LateConstraintApiFailureInvalidatesEarlierCallPlan()
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct Source\n    Self is Hidden\npublic group Api\n    public func take<T>()\n        T is Hidden\n        ()\ngroup Consumer\n    func call() => Api.take<Source>()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.Null(Call(c).CallOf());
    }

    [Theory]
    [InlineData("public", "public")]
    [InlineData("internal", "internal")]
    public void ValidProjectionApiRetainsCallPlan(string contractAccess, string apiAccess)
    {
        var c = MinimalEmissionTest.Analyze(Source(contractAccess, apiAccess));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.NotNull(Call(restored).CallOf());
    }

    [Fact]
    public void UnrelatedApiFailureDoesNotDiscardValidCall()
    {
        var c = MinimalEmissionTest.Analyze(Source("internal", "public").Replace("Api.identity(1)", "take(1)", StringComparison.Ordinal) + "\n    func take(value: i32) -> i32 => value");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.NotNull(Call(c).CallOf());
    }

    [Fact]
    public void CorrectingApiRestoresSameRetainedCallPlan()
    {
        var c = MinimalEmissionTest.Analyze(Source("internal", "public"));
        var target = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<FunctionKoto>().Single();
        var original = target.ReturnType!;
        var donor = MinimalEmissionTest.Analyze(Source("internal", "public").Replace("-> Source.(Hidden).Element", "-> i32", StringComparison.Ordinal));
        var replacement = donor.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<FunctionKoto>().Single().ReturnType!;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(target, original, replacement));
        Assert.True(c.Bind().IsComplete);
        var call = Call(c);
        var plan = call.CallOf();
        Assert.NotNull(plan);
        Assert.True(KotoHelper.Replace(target, replacement, original));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(call.CallOf());
        Assert.True(KotoHelper.Replace(target, original, replacement));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(plan, call.CallOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmCompletionChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Source("public", "public"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Call completion failed.");
            }
        }));
    }

    private static string Source(string contractAccess, string apiAccess)
        => contractAccess + " contract Hidden\n    associate Element\npublic struct Source\n    Self is Hidden\n    associate Hidden.Element is i32\n" + apiAccess + " group Api\n    public func identity(value: i32) -> Source.(Hidden).Element => value\ngroup Consumer\n    func call() => Api.identity(1)";

    private static InvocationKoto Call(Compilation c)
        => Assert.IsType<InvocationKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Consumer").Members.OfType<FunctionKoto>().Single(x => x.Name == "call").ExpressionBody);
}
