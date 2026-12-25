// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class FunctionTypeConstraintBindingTest
{
    private const string NestedCalledTwice = """
        struct Box<T>
            T is Owned
            public init() => ()
        func outer() -> i32
            func inner(b: ref/Box<i32>) -> i32 => 1
            let b = Box<i32>.init()
            let x = inner(b@ref)
            let y = inner(b@ref)
            return x + y
        """;

    private const string NestedInAGenericBody = """
        contract C
            func m(self: ref/Self) -> i32
        struct S
            Self is C
            public init() => ()
            public func m(self: ref/Self) -> i32 => 1
        struct Box<T>
            T is C
            public init() => ()
        func outer<T>(t: ref/T) -> i32
            T is C
            func inner(b: ref/Box<S>) -> i32 => 1
            let b = Box<S>.init()
            return inner(b@ref) + inner(b@ref) + t.m()
        """;

    // PLAN G375: a nested named function's header binds with its enclosing body, and a demand covers it.
    [Theory]
    [InlineData(NestedCalledTwice, "clean")]
    [InlineData(NestedInAGenericBody, "clean")]
    public void ANestedFunctionsSignatureIsDemanded(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    [Theory]
    [InlineData("() -> i32", "Owned", true)]
    [InlineData("(i32) -> bool", "not Copy", true)]
    [InlineData("(i32) -> bool", "Copy", false)]
    [InlineData("(i32) -> bool", "(i32) -> bool", true)]
    [InlineData("(i32) -> bool", "(i32) -> i32", false)]
    [InlineData("() -> bool", "() -> bool", true)]
    [InlineData("((i32) -> bool)", "not Copy", true)]
    [InlineData("(i32) -> bool", "((i32) -> bool)", true)]
    [InlineData("(i32, bool) -> string", "(i32, bool) -> string", true)]
    [InlineData("(() -> i32) -> bool", "(() -> i32) -> bool", true)]
    [InlineData("() -> (i32) -> bool", "() -> (i32) -> bool", true)]
    [InlineData("(i32) -> bool", "(i32) -> bool and Owned", true)]
    [InlineData("(i32) -> bool", "((i32) -> i32 or Copy)", false)]
    [InlineData("[2 of (i32) -> bool]", "not Copy", true)]
    public void FunctionTypesRetainCapabilitiesAndIdentity(string type, string requirement, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("public struct Target<T>\n    T is " + requirement + "\nfunc use(value: Target<" + type + ">) => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Resolved, c.Kotonoha.RootKoto.NestedContainers.Single().StateOf());
        Assert.Equal(valid, c.Bind().IsComplete);
        Assert.Equal(valid, CompilationTestHelper.Reload(c).Bind().IsComplete);
        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            var written = MinimalEmissionTest.Analyze(builder.ToString());
            Assert.Empty(TestDiagnostics.Of(written, "Hello.kimi"));
            Assert.Equal(valid, written.Binding.Result.IsComplete);
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Theory]
    [InlineData("struct")]
    [InlineData("enum")]
    [InlineData("contract")]
    public void EveryTypeDeclarationRegionParsesFunctionRequirements(string kind)
    {
        var c = MinimalEmissionTest.Analyze("public " + kind + " Target<T>\n    T is (i32) -> bool" + (kind == "enum" ? "\n    A" : string.Empty));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("bool", true)]
    [InlineData("i32", false)]
    public void FunctionInputRequirementsAreDischargedAtCalls(string result, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("group Consumer\n    func take<T>()\n        T is (i32) -> bool\n        ()\n    func call() => take<(i32) -> " + result + ">()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        var call = c.Kotonoha.RootKoto.NestedContainers.Single().Members.OfType<FunctionKoto>().Single(x => x.Name == "call");
        Assert.Equal(valid, Assert.IsType<InvocationKoto>(call.ExpressionBody).CallOf() is not null);
    }

    [Theory]
    [InlineData("(Hidden) -> i32")]
    [InlineData("() -> Hidden")]
    [InlineData("(Hidden) -> i32 or Owned")]
    public void FunctionConditionTypesRetainNestedApiDomains(string requirement)
    {
        var c = MinimalEmissionTest.Analyze("internal struct Hidden\npublic struct Target<T>\n    T is " + requirement);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmFunctionConditionChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public struct Target<T>\n    T is (i32) -> bool and Owned\nfunc use(value: Target<(i32) -> bool>) => ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Function Type condition failed.");
            }
        }));
    }
}
