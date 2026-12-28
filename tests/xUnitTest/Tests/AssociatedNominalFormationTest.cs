// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class AssociatedNominalFormationTest
{
    private const string View = "struct View {origin source}\n    public let value: ref{source}/i32\n    public init(value: ref{source}/i32) => self.value = value\n";
    private const string Family = "contract C\n    associate Item{origin a} is View{a}\nstruct S\n    Self is C\nfunc wrap(value: ref{origin a}/i32) -> S.Item{a} => View.init(value)\n";

    [Fact]
    public void NominalOriginSuffixInRequirementParses()
        => ParseTestHelper.ParseSuccess(View + Family);

    [Fact]
    public void NominalFamilyRetainsItsStoredBorrow()
        => ScalarEmissionTest.EmitFixture("AssociatedNominalBorrow", View + Family + "var value = 7\nlet view = wrap(value@ref)\nrequire view.value == 7 else => $abort(\"view\")\nvalue = 9\nConsole.writeLine(\"view\")", "view\n");

    [Fact]
    public void NominalFamilyPreventsConflictingMutation()
    {
        var c = MinimalEmissionTest.Analyze(View + Family + "var value = 7\nlet view = wrap(value@ref)\nvalue = 9\nrequire view.value == 7 else => $abort(\"view\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
    }

    // SPEC 15.3.7: the published stored-Origin condition of the result S.Item{a, b} is a premise of f and an obligation of its calls
    // (AssociatedFormationTest.ACallProvesThePublishedFormationCondition), so f is valid with or without a clause.
    [Theory]
    [InlineData("origin a outlives b")]
    [InlineData("")]
    [InlineData("origin b outlives a")]
    public void BorrowOfNominalTypePublishesStoredOriginConditions(string relation)
    {
        var c = MinimalEmissionTest.Analyze(View + "contract C\n    associate Item{origin a, origin b} is ref{b}/View{a}\nstruct S\n    Self is C\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    " + relation + "\n    $abort(\"unused\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructedFamilyKeepsItsBorrowedTypeArgument(bool mutate)
    {
        const string declarations = "struct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\ncontract C\n    associate Item{origin a} is Box<ref{a}/i32>\nstruct S\n    Self is C\nfunc wrap(value: ref{origin a}/i32) -> S.Item{a} => Box<ref{a}/i32>.init(value)\n";
        var source = declarations + "var value = 7\nlet box = wrap(value@ref)\n" + (mutate ? "value = 9\n" : string.Empty) + "require box.value == 7 else => $abort(\"box\")\nConsole.writeLine(\"box\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!mutate, c.Analysis.IsVerified);
        if (!mutate)
        {
            ScalarEmissionTest.EmitFixture("AssociatedConstructedBorrow", source, "box\n");
        }
    }
}
