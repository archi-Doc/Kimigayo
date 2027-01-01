// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class GenericTypeArgumentBindingTest
{
    [Theory]
    [InlineData("[2 of i32]")]
    [InlineData("([2 of i32])")]
    [InlineData("(([2 of i32]))")]
    [InlineData("([2 of i32], i32)")]
    [InlineData("([0 of i32])")]
    [InlineData("([2 of [3 of i32]])")]
    [InlineData("([(1 + 2) of i32])")]
    [InlineData("(raw/[2 of i32])")]
    [InlineData("(Box<[2 of i32]>)")]
    [InlineData("(([2 of i32]) -> i32)")]
    public void CompleteArrayTypesAreValidGenericArguments(string type)
    {
        var c = Parse($"struct Box<T>\nfunc f(value: Box<{type}>) => ()\nfunc take<T>() => ()\ntake<{type}>()");
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Function(c, "f");
        var argument = Assert.Single(f.Parameters[0].Type.TypeOf()!.Components);
        var call = c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<InvocationKoto>().Single();
        Assert.Same(argument, Assert.Single(call.CallOf()!.TypeArguments.ToArray()));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Same(argument, Assert.Single(f.Parameters[0].Type.TypeOf()!.Components));
        Verify(CompilationTestHelper.Reload(c));
        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            Verify(Parse(builder.ToString()));
        }
        finally
        {
            builder.Dispose();
        }

        static void Verify(Compilation c) => Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("G", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("C", DiagnosticCode.UnresolvedBinding_Kd)] // SPEC 9.2: a Contract is not eligible in the Core row, as a group is not.
    [InlineData("1", DiagnosticCode.UnresolvedBinding_Kd, DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("(1 + 2)", DiagnosticCode.UnresolvedBinding_Kd, DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("Box", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("([2 of Box])", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("([2 of C])", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("(Box<C>)", DiagnosticCode.UnresolvedBinding_Kd)]
    public void NonTypesAndIncompleteNestedTypesRemainInvalid(string type, DiagnosticCode expected, DiagnosticCode? callExpected = null)
    {
        foreach (var use in new[] { $"func f(value: Box<{type}>) => ()", $"take<{type}>()" })
        {
            var c = Parse($"group G\ncontract C\nstruct Box<T>\nfunc take<T>() => ()\n{use}");
            Assert.False(c.Bind().IsComplete);
            var diagnostic = use.StartsWith("take", StringComparison.Ordinal) ? callExpected ?? expected : expected;
            Assert.Contains(c.Binding.Issues, x => x.Code == diagnostic);
            Assert.False(CompilationTestHelper.Reload(c).Bind().IsComplete);
        }
    }

    [Theory]
    [InlineData("([2 of ref{a}/i32])")]
    [InlineData("([2 of ref{static}/i32])")]
    public void NestedBorrowTypesRetainTheirOrigins(string type)
    {
        var c = Parse($"struct Box<T>\nfunc f {{origin a}} (value: Box<{type}>, others: (ref{{a}}/i32, ref{{a}}/i32)) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Function(c, "f");
        var array = Assert.Single(f.Parameters[0].Type.TypeOf()!.Components);
        var element = Assert.Single(array.Components);
        Assert.Equal(SemanticsKind.Ref, element.Semantics);
        Assert.Same(type.Contains("static", StringComparison.Ordinal) ? BoundOrigin.Static : f.SymbolOf()!.Schema!.Origins[0].Origin, element.Origin);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("(N + 1)")]
    [InlineData("((N * 2) + 1)")]
    [InlineData("(1 + 2)")]
    public void NumericLengthArgumentSyntaxIsPreserved(string length)
    {
        var c = Parse($"func f<length N>() => ()\nf<{length}>()");
        var call = c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<InvocationKoto>().Single();
        var arguments = Assert.IsType<GenericsKoto>(call.Method);
        Assert.IsType<ParenthesizedKoto>(Assert.Single(arguments.TypeArguments));
        // General explicit length calls are outside this group; parsing is the assertion.
    }

    [Fact]
    public void GroupingKeepsTheSameConstructedTypeIdentity()
    {
        var c = Parse("struct Box<T>\nfunc f(x: Box<[2 of i32]>, y: Box<([2 of i32])>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Function(c, "f");
        Assert.Same(f.Parameters[0].Type.TypeOf(), f.Parameters[1].Type.TypeOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmNestedTypeArgumentBindingAllocatesNothing()
    {
        var c = Parse("struct Box<T>\nfunc f(value: Box<([2 of i32])>) => ()\nfunc take<T>() => ()\ntake<([2 of i32])>()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Nested Type argument Binding failed.");
            }
        }));
    }

    private static FunctionKoto Function(Compilation c, string name)
        => c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FunctionKoto>().Single(x => x.Name == name);

    private static Compilation Parse(string source)
        => CompilationTestHelper.Parse(source, "arguments.kimi");

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
