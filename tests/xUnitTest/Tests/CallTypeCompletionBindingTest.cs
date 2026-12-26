// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class CallTypeCompletionBindingTest
{
    [Theory]
    [InlineData("E<Source>")]
    [InlineData("raw/E<Source>")]
    public void LateInvalidGenericArgumentCannotRemainCallable(string type)
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct Source\n    Self is Hidden\npublic enum E<T>\n    T is Hidden\n    A\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<" + type + ">()");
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
    public void InvalidConstructedReceiverCannotRemainCallable()
    {
        var c = MinimalEmissionTest.Analyze("struct Owner<T>\n    T is i32\n    public func take(self: ref/Self) => ()\ngroup Consumer\n    func call(value: ref/Owner<string>) => value.take()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Call(c).CallOf());
    }

    [Theory]
    [InlineData("E<Source>")]
    [InlineData("raw/E<Source>")]
    [InlineData("(E<Source>, i32)")]
    public void LateInvalidSignatureTypeCannotRemainCallable(string type)
    {
        var c = MinimalEmissionTest.Analyze(Prefix("internal") + "group Consumer\n    func take(value: " + type + ") -> " + type + " => value\n    func call(value: " + type + ") => take(value)");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.Null(Call(c).CallOf());
    }

    [Theory]
    [InlineData("E<Source>")]
    [InlineData("raw/E<Source>")]
    [InlineData("(E<Source>, i32)")]
    public void ValidInstantiatedTypesRetainCallPlan(string type)
    {
        var c = MinimalEmissionTest.Analyze(Prefix("public") + "group Consumer\n    func take<T>(value: T) -> T => value@move\n    func call(value: " + type + ") => take(value@move)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.NotNull(Call(restored).CallOf());
    }

    [Theory]
    [InlineData("i32", "")]
    [InlineData("U", "<U>")]
    public void ValidConstructedReceiverRemainsCallable(string type, string generic)
    {
        var constraint = generic.Length == 0 ? string.Empty : "\n        U is i32";
        var body = generic.Length == 0 ? " => value.take()" : constraint + "\n        value.take()";
        var c = MinimalEmissionTest.Analyze("struct Owner<T>\n    T is i32\n    public func take(self: ref/Self) => ()\ngroup Consumer\n    func call" + generic + "(value: ref/Owner<" + type + ">)" + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void CorrectingArgumentRestoresRetainedPlan()
    {
        var c = MinimalEmissionTest.Analyze(Prefix("internal") + "group Consumer\n    func take<T>() => ()\n    func call() => take<i32>()");
        Assert.False(c.Binding.Result.IsComplete);
        var call = Call(c);
        var plan = call.CallOf();
        Assert.NotNull(plan);
        var generic = Assert.IsType<GenericsKoto>(call.Method);
        var original = generic.TypeArguments.Single();
        var donor = MinimalEmissionTest.Analyze(Prefix("internal") + "group Consumer\n    func take<T>() => ()\n    func call() => take<E<Source>>()");
        var replacement = Assert.IsType<GenericsKoto>(Call(donor).Method).TypeArguments.Single();
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(generic, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(call.CallOf());
        Assert.True(KotoHelper.Replace(generic, replacement, original));
        Assert.False(c.Bind().IsComplete); // The unrelated public E constraint still fails API validation.
        Assert.Same(plan, call.CallOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInstantiatedCallChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Prefix("public") + "group Consumer\n    func take<T>(value: T) -> T => value@move\n    func call(value: raw/E<Source>) => take(value)");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Call Type completion failed.");
            }
        }));
    }

    private static string Prefix(string access)
        => access + " contract Hidden\npublic struct Source\n    Self is Hidden\npublic enum E<T>\n    T is Hidden\n    A\n";

    private static InvocationKoto Call(Compilation c)
        => Assert.IsType<InvocationKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Consumer").Members.OfType<FunctionKoto>().Single(x => x.Name == "call").ExpressionBody);
}
