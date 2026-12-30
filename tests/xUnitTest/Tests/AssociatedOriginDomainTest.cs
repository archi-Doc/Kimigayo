// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class AssociatedOriginDomainTest
{
    private const string Related = "contract C\n    associate Item{origin a, origin b} is ref{b}/i32\n        a outlives b\nstruct S\n    Self is C\n";

    [Theory]
    [InlineData("contract C\n    associate Item{origin a}\n        a outlives static")]
    [InlineData("contract C\n    associate Item{origin a, origin b} is i32\n        a outlives b")]
    public void RequirementPublishesOriginConditions(string source)
        => Assert.True(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);

    // SPEC 8.6.1, 15.6.1: what the family of a written application needs is a premise of the signature, stated beside it or not: the body assumes it, and
    // each use proves it.
    [Theory]
    [InlineData("    a outlives b\n")]
    [InlineData("")]
    public void ApplicationStatesPublishedRelations(string relation)
    {
        foreach (var given in new[] { "    p outlives q\n", string.Empty })
        {
            var source = Related + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.(C).Item{a, b}\n" + relation + "    return y\n" +
                "func g(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n" + given + "    return f(x, y)";
            source += "\npublic func main() => ()\n";
            string[] records = given.Length != 0 ? [] : ["UnprovenOriginRelation_Kd f(x, y)"];
            var c = MinimalEmissionTest.Analyze(source);
            Assert.Equal(records, Records(c));
            c.Bind(); // Bound again, the premises are stated again.
            c.Analyze();
            Assert.Equal(records, Records(c));
        }

        static string[] Records(Compilation c)
        {
            Assert.True(c.Binding.Result.IsComplete);
            return [.. c.Problems.Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}")];
        }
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
        const string source = "contract C\n    associate Item{origin a, origin b}\nstruct S\n    Self is C\n    associate C.Item{origin a, origin b} is ref{b}/i32\n        a outlives b";
        Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("left outlives right", true)]
    [InlineData("static outlives left", true)]
    [InlineData("right outlives left", false)]
    [InlineData("left outlives right\n        right outlives left", false)]
    public void ImplementationConditionsMustFollowFromTheRequirement(string relation, bool valid)
    {
        var source = "contract C\n    associate Item{origin a, origin b}\n        a outlives b\nstruct S\n    Self is C\n    associate C.Item{origin left, origin right} is ref{right}/i32\n        " + relation;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(valid, c.Bind().IsComplete);
    }
}
