// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class PairGroupingBindingTest
{
    [Theory]
    [InlineData("s/T")]
    [InlineData("s/(T)")]
    [InlineData("s/((T))")]
    public void OriginalPairGroupingPreservesTheWholeType(string type)
    {
        var c = Parse($"func identity<s/T>(value: {type}) -> {type} => value@move\nfunc use(value: ref/i32) -> ref/i32 => identity(value)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var identity = Function(c, "identity");
        Assert.Same(identity.SymbolOf()!.Schema!.GenericSlots[0].Symbol.WholeType, identity.Parameters[0].Type.TypeOf());
        Assert.Same(identity.Parameters[0].Type.TypeOf(), identity.ReturnType!.TypeOf());
        var use = Function(c, "use");
        Assert.Same(use.Parameters[0].Type.TypeOf(), use.ExpressionBody!.TypeOf());
        Assert.DoesNotContain(c.Binding.Obligations, x => x.Deadline == BindingDeadline.Definition);
    }

    [Theory]
    [InlineData("(s/(T))")]
    [InlineData("owner/(s/((T)))")]
    [InlineData("ref/(s/(T)) during static")]
    [InlineData("raw/(s/((T)))")]
    [InlineData("[2 of s/(T)]")]
    [InlineData("(s/(T), s/((T)))")]
    [InlineData("Box<s/(T)>")]
    public void NestedWholeTypesRemainValidAcrossReloadAndWriting(string type)
    {
        var source = $"struct Box<U>\n    var value: U\nfunc identity<s/T>(value: {type}) -> {type} => value@move";
        var c = Parse(source);
        Verify(c);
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

        static void Verify(Compilation c)
        {
            Assert.True(c.Bind().IsComplete, Describe(c));
            var identity = Function(c, "identity");
            var bound = identity.Parameters[0].Type.TypeOf();
            Assert.Same(bound, identity.ReturnType!.TypeOf());
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Same(bound, identity.Parameters[0].Type.TypeOf());
        }
    }

    [Theory]
    [InlineData("s/(U)")]
    [InlineData("s/((U))")]
    [InlineData("T")]
    [InlineData("(T)")]
    [InlineData("s/(owner/T)")]
    public void GroupingDoesNotProveAnUnrelatedApplicationOrStandaloneTarget(string type)
    {
        var c = Parse($"func f<s/T, r/U>(value: {type}) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        Assert.Contains(c.Binding.Obligations, x => x.Deadline == BindingDeadline.Definition);
    }

    [Theory]
    // SPEC 15.3.1, 23.1.2: a Type parameter has no Origin slot, so its braces name none, an unbound Name is a problem of its own, and `=>` is no entry.
    [InlineData("s/(T{static})", "InvalidOriginBinding_Kd")]
    [InlineData("s/((T{missing}))", "InvalidOriginBinding_Kd MissingOriginBinding_Kd")]
    [InlineData("s/(T{static => static})", "ExpectedSyntax_Kd")]
    public void GroupingNeverErasesTargetOriginAnnotations(string type, string codes)
    {
        var syntaxError = codes == "ExpectedSyntax_Kd";
        var c = Parse($"func f<s/T>(value: {type}) => ()", syntaxError);
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(codes, string.Join(' ', TestDiagnostics.Of(c).Select(static x => x.Code)));
        if (syntaxError)
        {
            Assert.Null(Function(c, "f").Parameters[0].Type.TypeOf());
        }

        Assert.False(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void PairIdentityIsNotInferredFromEqualTargetConstraints()
    {
        var c = Parse("func f<s/T, r/U>(value: s/(U))\n    T is i32\n    U is i32\n    r is owner or ref\n    ()");
        Assert.True(c.Bind().IsComplete);
        var f = Function(c, "f");
        Assert.Equal(BoundTypeKind.SemanticsApplication, f.Parameters[0].Type.TypeOf()!.Kind);
        Assert.NotSame(f.SymbolOf()!.Schema!.GenericSlots[0].Symbol.WholeType, f.Parameters[0].Type.TypeOf());
    }

    [Fact]
    public void RemovingGroupingDoesNotChangeDuplicateSignatureIdentity()
    {
        var c = Parse("func f<s/T>(value: s/(T)) => ()\nfunc f<r/U>(value: r/U) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
    }

    [Fact]
    public void ReplacingTheGroupedTargetInvalidatesPairReconstruction()
    {
        var c = Parse("func f<s/T, r/U>(value: s/(T))\n    r is owner or ref\n    ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var semantics = Assert.IsType<TypeSemanticsKoto>(Function(c, "f").Parameters[0].Type);
        var group = Assert.IsType<ParenthesizedTypeKoto>(semantics.Type);
        var replacement = Function(Parse("func f<U>(value: U) => ()"), "f").Parameters[0].Type;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(group, group.Type, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        Assert.Equal(BoundTypeKind.SemanticsApplication, semantics.TypeOf()!.Kind);
    }

    [Fact]
    public void GenericGenerationStillRequiresItsOwnImplementation()
    {
        var c = Parse("func identity<s/T>(value: s/(T)) -> s/(T) => value@move\nidentity(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmGroupedPairBindingAllocatesNothing()
    {
        var c = Parse("func identity<s/T>(value: s/((T))) -> s/(T) => value@move\nfunc use(value: ref/i32) -> ref/i32 => identity(value)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Grouped pair Binding failed.");
            }
        }));
    }

    private static Compilation Parse(string source, bool syntaxError = false)
    {
        var c = CompilationTestHelper.Parse(source, "pair.kimi");
        Assert.Equal(syntaxError, TestDiagnostics.Of(c).Length != 0);
        return c;
    }

    private static FunctionKoto Function(Compilation c, string name)
        => c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FunctionKoto>().Single(x => x.Name == name);

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
