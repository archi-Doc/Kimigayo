// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class AssociatedOriginDomainTest
{
    private const string Related = "contract C\n    associate Item{origin a, origin b} is ref{b}/i32\n        origin a outlives b\nstruct S\n    Self is C\n";

    [Theory]
    [InlineData("contract C\n    associate Item{origin a}\n        origin a outlives static")]
    [InlineData("contract C\n    associate Item{origin a, origin b} is i32\n        origin a outlives b")]
    public void RequirementPublishesOriginConditions(string source)
        => Assert.True(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);

    [Theory]
    [InlineData("origin a outlives b", true)]
    [InlineData("origin a outlives b\n    origin b outlives a", true)]
    [InlineData("", false)]
    [InlineData("origin b outlives a", false)]
    public void ApplicationMustProvePublishedRelations(string relation, bool valid)
    {
        var source = Related + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.(C).Item{a, b}\n    " + relation + "\n    return y";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void RelatedFamilyExecutes()
    {
        var source = Related + "func f(x: ref{origin a}/i32) -> S.(C).Item{a, a} => x\nlet value = 7\nlet result = f(value@ref)\nrequire result == 7 else => $abort(\"domain\")\nConsole.writeLine(\"domain\")";
        ScalarEmissionTest.EmitFixture("AssociatedDomainRelation", source, "domain\n");
    }

    [Fact]
    public void ImplementationCannotIntroduceConditions()
    {
        const string source = "contract C\n    associate Item{origin a, origin b}\nstruct S\n    Self is C\n    associate C.Item{origin a, origin b} is ref{b}/i32\n        origin a outlives b";
        Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("origin left outlives right", true)]
    [InlineData("origin static outlives left", true)]
    [InlineData("origin right outlives left", false)]
    [InlineData("origin left outlives right\n        origin right outlives left", false)]
    public void ImplementationConditionsMustFollowFromTheRequirement(string relation, bool valid)
    {
        var source = "contract C\n    associate Item{origin a, origin b}\n        origin a outlives b\nstruct S\n    Self is C\n    associate C.Item{origin left, origin right} is ref{right}/i32\n        " + relation;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(valid, c.Bind().IsComplete);
    }
}
