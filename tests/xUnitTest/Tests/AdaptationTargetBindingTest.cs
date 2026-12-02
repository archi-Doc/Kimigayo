// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.7.3 and 13.5.1: payload role evidence and independent adaptation-target lookup.</summary>
public class AdaptationTargetBindingTest
{
    [Theory]
    [InlineData("T is ObjectPayload", "")]
    [InlineData("T is Payload", "contract Payload\n    Self is ObjectPayload\n")]
    public void ObjectPayloadProvesThePairTargetsValueRole(string premise, string declarations)
    {
        var source = declarations + "func box<s/T>(value: T) -> obj/T\n    s is object\n    " + premise + "\n    return Kimi.Intrinsics.makeObj(value@move)";
        var c = CompilationTestHelper.Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("s is object")]
    [InlineData("s is objectborrow")]
    public void ObjectTargetEvidenceAloneDoesNotProveAValuePayload(string premise)
    {
        var c = CompilationTestHelper.Parse("func box<s/T>(value: T) -> obj/T\n    " + premise + "\n    return Kimi.Intrinsics.makeObj(value@move)");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    [Theory]
    [InlineData("value@move@s")]
    [InlineData("7@s")]
    public void ATypeAndSemanticsAtDifferentStagesAreAmbiguous(string expression)
    {
        var c = CompilationTestHelper.Parse("struct s\nfunc adapt<s/T>(value: T)\n    s is object\n    T is ObjectPayload\n    _ = " + expression);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Fact]
    public void AnAmbiguityWithinTheTypeRoleCannotBeSolvedByTheOperand()
    {
        const string Source = "alias A\nalias B\ngroup A\n    public struct Target\ngroup B\n    public struct Target\nlet value = 7@Target";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 13.5.1: each role fixes its own stage, so the Type role's ambiguity is reported and the pair binder is still the target it selects.
    [Fact]
    public void AnAmbiguousTypeRoleStandsBesideTheSelectedBinder()
    {
        const string Source = "alias A\nalias B\ngroup A\n    public struct s\ngroup B\n    public struct s\nfunc f<s/T>(v: s/T) -> ()\n    let w = v@s\n    return ()";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TransferRequired_Kd);
    }

    [Fact]
    public void ACompleteSemanticsTargetDoesNotCompeteWithTheTypeRole()
    {
        const string Source = "struct s\nfunc adapt<s/T>(value: T) -> s/T\n    s is object\n    T is ObjectPayload\n    return value@move@s/T";
        var c = CompilationTestHelper.Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void QualificationSelectsOnlyTheTypeRole()
    {
        const string Source = "struct s\n    Self is Copy\nfunc adapt<s/T>(value: ::s) -> ::s\n    s is object\n    return value@::s";
        var c = CompilationTestHelper.Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void TheFirstEligibleTypeStageDoesNotReopenForArity()
    {
        const string Source = "struct Target\ngroup Scope\n    struct Target<T>\n    func adapt(value: ::Target)\n        _ = value@move@Target";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Container")]
    [InlineData("Requirement")]
    public void MissingAndWrongRoleTargetsRetainOrdinaryErrors(string target)
    {
        var c = CompilationTestHelper.Parse("group Container\ncontract Requirement\nlet value = 7@" + target);
        Assert.False(c.Bind().IsComplete);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd || x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 13.5.1, 15.4.2 (PLAN G203 (1), DECISIONS R7-M147): outside a local, only a pointer conversion's and a typed borrow's target
    // take the operand's Origins; another target's omitted Origin is the located Unsupported_Kd at the omission of a valid program
    // (rev7v, also d3-q2 B; rev7, whose `during c` names takeO's fresh region, which meets b as `Option` is covariant, 15.6.4, 15.3.6).
    [Theory]
    [InlineData("func takeO(c: ref/i32, o: Option<ref/i32 during c>) => ()\nfunc f(b: ref/i32, o: Option<ref/i32 during b>)\n    takeO(b, o@Option<ref/i32>)")] // rev7v
    [InlineData("func takeO(c: ref/i32, o: Option<ref/i32 during c>) => ()\nfunc f(b: ref/i32, c: ref/i32, o: Option<ref/i32 during b>)\n    takeO(c, o@Option<ref/i32>)")] // rev7
    public void AnotherTargetsOmittedOriginIsUnsupported(string declarations)
        => Assert.Equal(["Unsupported_Kd: ref/i32"], RawPointerSyntaxTest.Records(declarations));

    // SPEC 15.4.2 (PLAN G203 (1)): a conversion target's omissions taken from the operand (TakeOmissions) are built on Binding's nested
    // scratch, so a warm rebind allocates nothing: a typed borrow whose V takes its omission (here before its mismatch).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("func keep<T>(x: T) => ()\nfunc g(b: ref/i32, q: ref/(ref/i32 during b))\n    keep(q@ref/(ref/i32))", "TypeMismatch_Kd")] // tb
    public void AWarmConversionTakesItsTargetsOmissionsWithoutAllocation(string declarations, params string[] records)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "\npublic func main() => ()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        Assert.Equal(records, c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues);
}
