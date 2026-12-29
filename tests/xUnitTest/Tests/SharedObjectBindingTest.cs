// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class SharedObjectBindingTest
{
    [Theory]
    [InlineData("rc")]
    [InlineData("arc")]
    public void StrongCreationAndExplicitHandleCloneVerify(string mode)
    {
        var c = MinimalEmissionTest.Analyze($"let first: {mode}/i32 = 7@{mode}\nlet second: {mode}/i32 = Kimi.Intrinsics.clone(first@ref)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("rc")]
    [InlineData("arc")]
    public void CreationPreservesBorrowedPayloadTypes(string mode)
    {
        var c = CompilationTestHelper.Parse($"struct Item {{origin source}}\n    public let value: ref{{source}}/i32\n    public init(value: ref{{source}}/i32) => self.value = value\nlet n = 7\nlet first = Item.init(n@ref)@{mode}\nlet second = Kimi.Intrinsics.clone(first@ref)");
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
    }

    [Fact]
    public void PairGenericCloneUsesItsPublishedModeConstraint()
    {
        var c = CompilationTestHelper.Parse("func duplicate<s/T>(value: ref/(s/T)) -> s/T\n    s is rc or arc\n    return Kimi.Intrinsics.clone(value)\nfunc use(value: ref/rc/i32) -> rc/i32 => duplicate(value)");
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
    }

    // SPEC 8.15, 13.6.2: without a premise that proves `s is rc or arc`, a generic clone is an ordinary unproven call.
    [Theory]
    [InlineData("func dup<T>(value: ref/T) -> T => Kimi.Intrinsics.clone(value)", "T")]
    [InlineData("func dup<s/T>(value: ref/(s/T)) -> s/T => Kimi.Intrinsics.clone(value)", "s/T")]
    [InlineData("func dup<s/T>(value: ref/(s/T)) -> s/T\n    s is object\n    return Kimi.Intrinsics.clone(value)", "s/T")]
    [InlineData("func dup<s/T>(value: ref/(s/T)) -> s/T\n    s is rc or obj\n    return Kimi.Intrinsics.clone(value)", "s/T")]
    public void GenericCloneWithoutTheModePremiseIsUnproven(string source, string subject)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
        Assert.Equal("Kimi.Intrinsics.clone(value)", error.Text);
        Assert.Contains("requires s is rc or arc; this condition cannot be proven for " + subject, error.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rc")]
    [InlineData("arc")]
    public void ACreationRejectsAPayloadOptOut(string mode)
    {
        var c = CompilationTestHelper.Parse($"struct Item\n    Self is not ObjectPayload\nlet value = Item.init()@{mode}");
        Assert.False(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("func bad(value: rc/i32) => Kimi.Intrinsics.clone(value)")]
    [InlineData("func bad(value: arc/i32) => Kimi.Intrinsics.clone(value)")]
    [InlineData("func bad(value: obj/i32) => Kimi.Intrinsics.clone(value@ref)")]
    [InlineData("func bad(value: objref/i32) => Kimi.Intrinsics.clone(value@ref)")]
    [InlineData("func bad(value: i32) => Kimi.Intrinsics.clone(value@ref)")]
    public void CloneRequiresAnExplicitBorrowOfACountedHandle(string source)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.False(c.Bind().IsComplete);
    }
}
