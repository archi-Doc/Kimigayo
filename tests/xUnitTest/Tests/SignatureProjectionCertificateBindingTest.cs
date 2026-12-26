// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class SignatureProjectionCertificateBindingTest
{
    // SPEC 8.5.2 (R7-M717): Source's witness, which fails, fails Source's path alone; the signature of S names the Type that Source's path binds,
    // so S stays verified, before the repair and after its reversal, and the program is refused for Source.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInvalidProjectionWitnessFailsItsOwnDefinitionAlone(bool property)
    {
        var c = MinimalEmissionTest.Analyze(Prefix("internal") + Consumer(property));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        AssertVerified(c, false);
        Assert.False(c.Bind().IsComplete);
        AssertVerified(c, false);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        AssertVerified(restored, false);
    }

    [Theory]
    [InlineData(false, false, "internal", false)]
    [InlineData(true, false, "internal", false)]
    [InlineData(false, true, "internal", false)]
    [InlineData(true, true, "internal", false)]
    [InlineData(false, false, "public", true)]
    [InlineData(true, false, "public", true)]
    [InlineData(false, true, "public", true)]
    [InlineData(true, true, "public", true)]
    public void TransitiveWitnessesDoNotDependOnSourceOrder(bool property, bool reverse, string access, bool valid)
    {
        var middle = Consumer(property).Replace("contract C\n", "contract C\n    associate Item\n", StringComparison.Ordinal).Replace("Self is C\n", "Self is C\n    associate C.Item is i32\n", StringComparison.Ordinal);
        const string last = "contract D\n    func end(x: i32) -> i32\nstruct Last\n    Self is D\n    public func end(x: S.(C).Item) -> i32 => x\n";
        var c = MinimalEmissionTest.Analyze(reverse ? last + middle + Prefix(access) : Prefix(access) + middle + last);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.True(!valid || Definition(c).IsVerified);
        CheckLast(c);
        var restored = CompilationTestHelper.Reload(c);
        Assert.Equal(valid, restored.Bind().IsComplete);
        CheckLast(restored);
        void CheckLast(Compilation compilation)
        {
            var type = compilation.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Last");
            var contract = compilation.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "D");
            Assert.True(!valid || compilation.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!)!.IsVerified);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepairingOriginalWitnessRestoresItsDefinition(bool property)
    {
        var source = Prefix("internal") + Consumer(property);
        var c = MinimalEmissionTest.Analyze(source);
        AssertVerified(c, false);
        var function = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Source").Members.OfType<FunctionKoto>().Single();
        var original = function.Parameters[1].Type;
        var donor = MinimalEmissionTest.Analyze(source.Replace("x: Local.(Hidden).Item", "x: i32", StringComparison.Ordinal));
        var replacement = donor.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Source").Members.OfType<FunctionKoto>().Single().Parameters[1].Type;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(function, original, replacement));
        Assert.True(c.Bind().IsComplete);
        AssertVerified(c, true);
        Assert.True(KotoHelper.Replace(function, replacement, original));
        Assert.False(c.Bind().IsComplete);
        AssertVerified(c, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidSelfProjectionDoesNotLoseItsEvidence(bool property)
    {
        var source = Consumer(property).Replace("contract C\n", "contract C\n    associate Item\n", StringComparison.Ordinal).Replace("Self is C\n", "Self is C\n    associate C.Item is i32\n", StringComparison.Ordinal).Replace("Source.(Origin).Item", "Self.(C).Item", StringComparison.Ordinal);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Definition(c).IsVerified);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void InvalidFunctionSignatureCannotRetainDirectCall()
    {
        var c = MinimalEmissionTest.Analyze(Prefix("internal") + "group G\n    func take(x: Source.(Origin).Item) -> i32 => x\n    func call() -> i32 => take(1)");
        Assert.False(c.Binding.Result.IsComplete);
        var call = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "call");
        Assert.Null(Assert.IsType<InvocationKoto>(call.ExpressionBody).CallOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmSignatureProofsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Prefix("public") + Consumer(true));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Signature projection verification failed.");
            }
        }));
    }

    private static string Prefix(string access)
        => access + " contract Hidden\n    associate Item\npublic struct Local\n    Self is Hidden\n    associate Hidden.Item is i32\npublic contract Origin\n    associate Item\n    func f(self: ref/Self, x: i32) -> i32\npublic struct Source\n    Self is Origin\n    associate Origin.Item is i32\n    public func f(self: ref/Self, x: Local.(Hidden).Item) -> i32 => x\n";

    private static string Consumer(bool property)
        => property
            ? "contract C\n    property value: i32 has get\nstruct S\n    Self is C\n    public let value: Source.(Origin).Item\n"
            : "contract C\n    func g(self: ref/Self, x: i32) -> i32\nstruct S\n    Self is C\n    public func g(self: ref/Self, x: Source.(Origin).Item) -> i32 => x\n";

    private static void AssertVerified(Compilation c, bool source)
    {
        Assert.Equal(source, Definition(c, "Source", "Origin").IsVerified);
        Assert.True(Definition(c).IsVerified);
    }

    private static BoundConformance Definition(Compilation c, string typeName = "S", string contractName = "C")
    {
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == typeName);
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == contractName);
        return c.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!)!;
    }
}
