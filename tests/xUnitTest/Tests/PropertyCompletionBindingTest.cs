// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class PropertyCompletionBindingTest
{
    [Theory]
    [InlineData("E<Source>")]
    [InlineData("raw/E<Source>")]
    [InlineData("(E<Source>, i32)")]
    public void LateInvalidPropertyTypeCannotRemainVerified(string type)
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct Source\n    Self is Hidden\npublic enum E<T>\n    T is Hidden\n    A\nstruct S\n    var value: " + type);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.False(Property(c).IsVerified);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Property(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.False(Property(restored).IsVerified);
    }

    [Theory]
    [InlineData("E<Source>")]
    [InlineData("raw/E<Source>")]
    [InlineData("(E<Source>, i32)")]
    public void ValidApiTypesRemainVerified(string type)
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "struct S\n    var value: " + type);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Property(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.True(Property(restored).IsVerified);
    }

    [Fact]
    public void LateInvalidOwnerCannotCertifyIndependentPropertyType()
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct S<T>\n    T is Hidden\n    var value: i32");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.False(Property(c).IsVerified);
    }

    [Fact]
    public void StaticBorrowCannotRetainPropertyCertificate()
    {
        var c = MinimalEmissionTest.Analyze("group S\n    var value: ref/i32 during static = make()\n    func make() -> ref/i32 during static => $abort(\"unused\")");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(Property(c).IsVerified);
    }

    [Fact]
    public void ValidDependentPropertyUsesItsDeclaredEvidence()
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "struct S<U>\n    U is Hidden\n    var value: E<U>");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Property(c).IsVerified);
    }

    [Fact]
    public void CorrectingTypeRestoresSamePropertyCertificate()
    {
        var c = MinimalEmissionTest.Analyze(Prefix.Replace("public contract Hidden", "internal contract Hidden", StringComparison.Ordinal) + "struct S\n    var value: i32");
        Assert.False(c.Binding.Result.IsComplete);
        var property = Property(c);
        Assert.True(property.IsVerified);
        var original = property.Declaration.TypeKoto!;
        var donor = MinimalEmissionTest.Analyze(Prefix + "struct S\n    var value: E<Source>");
        var replacement = Property(donor).Declaration.TypeKoto!;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(property.Declaration, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.False(property.IsVerified);
        Assert.True(KotoHelper.Replace(property.Declaration, replacement, original));
        Assert.False(c.Bind().IsComplete); // The unused E declaration still has an invalid API.
        Assert.Same(property, Property(c));
        Assert.True(property.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPropertyCompletionAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "struct S\n    var value: E<Source>");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Property completion failed.");
            }
        }));
    }

    private const string Prefix = "public contract Hidden\npublic struct Source\n    Self is Hidden\npublic enum E<T>\n    T is Hidden\n    A\n";

    private static BoundProperty Property(Compilation c)
        => Assert.IsType<PropertyKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S").Members.OfType<PropertyKoto>().Single()).SymbolOf()!.Property!;
}
