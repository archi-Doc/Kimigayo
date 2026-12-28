// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class AssociatedSelfFormationTest
{
    private const string Lending = "contract Lending\n    associate Item{origin step} for uniq{step}/Self\n    func next(self: uniq{origin step}/Self) -> Self.Item{step}\nstruct Counter\n    Self is Lending\n    var value: i32 = 0\n    public init() => ()\n    associate Lending.Item{origin a} is ref{a}/i32\n    public func next(self: uniq{origin step}/Self) -> ref{step}/i32\n        self.value += 1\n        return self.value@ref\nfunc advance<T>(iterator: uniq{origin step}/T) -> T.(Lending).Item{step}\n    T is Lending\n    return iterator.next()\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelfFormationSupportsLendingWitnesses(bool generic)
    {
        var next = generic ? "advance(iterator@uniq)" : "iterator.next()";
        var source = Lending + "var iterator = Counter.init()\nlet first = " + next + "\nrequire first == 1 else => $abort(\"first\")\nlet second = " + next + "\nrequire second == 2 else => $abort(\"second\")\nConsole.writeLine(\"self domain\")";
        ScalarEmissionTest.EmitFixture("AssociatedFormationSelf" + (generic ? "Generic" : "Direct"), source, "self domain\n");
    }

    [Theory]
    [InlineData("ref{a}/T", true)]
    [InlineData("T", false)]
    public void GenericSelfNeedsFormationEvidence(string input, bool valid)
    {
        var source = "contract C\n    associate Item{origin a} for ref{a}/Self\nfunc f<T>(value: " + input + ", other: ref{origin a}/i32) -> T.(C).Item{a}\n    T is C\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("contract C\n    associate Item{origin a} is i32 for ref{a}/i32")]
    [InlineData("contract C\n    associate Item for ref{static}/i32")]
    public void FormationTypeNeedsAnUnfixedFamily(string source)
        => Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);

    // SPEC 8.5.4, 23.1.2 (R7-E5 c2-decl, twin f1r): a requirement that fixes its Type takes no formation Type; no other check judges it, so
    // the formation check's record is its own, one InvalidAssociatedType_Kd at the requirement.
    [Fact]
    public void AFixedRequirementsFormationTypeIsItsOwnRecord()
        => Assert.Equal("1*InvalidAssociatedType_Kd", DiagnosticCorpus.RecordProfile("contract C\n    associate Item{origin a} is i32 for ref{a}/i32\n"));
}
