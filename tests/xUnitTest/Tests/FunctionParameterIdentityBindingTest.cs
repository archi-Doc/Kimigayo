// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class FunctionParameterIdentityBindingTest
{
    [Theory]
    [InlineData("(i32) -> bool", "(i32,) -> bool", true)]
    [InlineData("(()) -> bool", "((),) -> bool", true)]
    [InlineData("() -> bool", "(()) -> bool", false)]
    [InlineData("((i32, bool)) -> bool", "(i32, bool) -> bool", false)]
    [InlineData("((i32,)) -> bool", "(i32,) -> bool", false)]
    [InlineData("((i32)) -> bool", "(i32) -> bool", true)]
    [InlineData("(i32, bool) -> ()", "(i32, bool,) -> ()", true)]
    [InlineData("((i32) -> bool) -> ()", "((i32,) -> bool,) -> ()", true)]
    [InlineData("() -> (i32) -> bool", "() -> (i32,) -> bool", true)]
    [InlineData("() -> () -> bool", "() -> (()) -> bool", false)]
    public void ParameterListIdentityPreservesArityAndTupleElements(string left, string right, bool same)
    {
        var c = MinimalEmissionTest.Analyze("public struct Target<T>\n    T is " + right + "\nfunc use(value: Target<" + left + ">) => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(same, c.Binding.Result.IsComplete);
        Assert.Equal(same, c.Bind().IsComplete);
        Assert.Equal(same, CompilationTestHelper.Reload(c).Bind().IsComplete);
        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            var written = MinimalEmissionTest.Analyze(builder.ToString());
            Assert.Empty(TestDiagnostics.Of(written, "Hello.kimi"));
            Assert.Equal(same, written.Binding.Result.IsComplete);
        }
        finally
        {
            builder.Dispose();
        }

        var signatures = MinimalEmissionTest.Analyze("group G\n    func f(a: " + left + ", b: " + right + ") => ()");
        Assert.True(signatures.Binding.Result.IsComplete, MinimalEmissionTest.Describe(signatures));
        var function = signatures.Kotonoha.RootKoto.NestedContainers.Single().Members.OfType<FunctionKoto>().Single();
        var a = function.Parameters[0].Type.TypeOf()!;
        var b = function.Parameters[1].Type.TypeOf()!;
        Assert.Equal(same, ReferenceEquals(a, b));
        Assert.Equal(same, c.Binding.FitsType(a, b));
        Assert.Equal(same, c.Binding.FitsType(b, a));
    }

    [Theory]
    [InlineData("(i32,)", true)]
    [InlineData("((i32,))", false)]
    [InlineData("()", false)]
    [InlineData("(())", false)]
    public void GenericRequirementsUseTheCanonicalParameterList(string parameters, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("group G\n    func take<T>()\n        T is (i32) -> bool\n        ()\n    func call() => take<" + parameters + " -> bool>()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        var call = c.Kotonoha.RootKoto.NestedContainers.Single().Members.OfType<FunctionKoto>().Single(x => x.Name == "call");
        Assert.Equal(valid, Assert.IsType<InvocationKoto>(call.ExpressionBody).CallOf() is not null);
        Assert.Equal(valid, CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("(i32)", "(i32,)", true)]
    [InlineData("()", "(())", false)]
    [InlineData("((i32, bool))", "(i32, bool)", false)]
    public void OverloadIdentityPreservesParameterArity(string left, string right, bool duplicate)
    {
        var c = MinimalEmissionTest.Analyze("func f(x: " + left + " -> bool) => ()\nfunc f(x: " + right + " -> bool) => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(!duplicate, c.Binding.Result.IsComplete);
        Assert.Equal(duplicate, c.Binding.Issues.Any(x => x.Node.FailureOf() == BindingRequirement.Duplicate));
    }

    [Theory]
    [InlineData("(T,)", "(i32)", true)]
    [InlineData("((T,))", "(i32)", false)]
    [InlineData("((T,))", "((i32,))", true)]
    public void SubstitutionRetainsParameterListStructure(string parameters, string required, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("public struct Target<T, U>\n    U is " + parameters + " -> bool\nfunc use(value: Target<i32, " + required + " -> bool>) => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void ChangingParameterArityRevokesAndRestoresProofs()
    {
        const string source = "public struct Target<T>\n    T is () -> bool\nfunc use(value: Target<() -> bool>) => ()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        var function = Assert.IsType<FunctionTypeKoto>(c.Kotonoha.RootKoto.NestedContainers.Single().ConstraintNodes[0].Right);
        var original = function.Parameters;
        var donor = MinimalEmissionTest.Analyze(source.Replace("T is () -> bool", "T is (()) -> bool", StringComparison.Ordinal));
        var replacement = Assert.IsType<FunctionTypeKoto>(donor.Kotonoha.RootKoto.NestedContainers.Single().ConstraintNodes[0].Right).Parameters;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(function, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.True(KotoHelper.Replace(function, replacement, original));
        Assert.True(c.Bind().IsComplete);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmCanonicalParameterListsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public struct Target<T, U>\n    T is (i32,) -> bool\n    U is ((),) -> bool\nfunc use(value: Target<(i32) -> bool, (()) -> bool>) => ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Function parameter identity failed.");
            }
        }));
    }
}
