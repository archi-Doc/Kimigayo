// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class OwnedLendingIterationTest
{
    private const string Source =
        "struct Cursor\n    Self is LendingIterator\n    associate LentItem{origin step} is ref{step}/i32\n    var count: i32 = 0\n    public func next(self: uniq/Self) -> Option<ref{self}/i32>\n        if self.count == 3 => return .None\n        self.count += 1\n        return .Some(self.count@ref)\nstruct Values\n    Self is IntoIterable\n    associate IntoIterable.IteratorType is Cursor\n    public func intoIterator(self: Self) -> Cursor => Cursor.init()\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnedEntryCanReturnASelfLendingIterator(bool skipMiddle)
    {
        var source = Source + "var values = Values.init()\nvar sum = 0\nfor item in values@move\n" +
            (skipMiddle ? "    if item == 2 => continue\n" : string.Empty) +
            "    sum += item\nrequire sum == " + (skipMiddle ? "4" : "6") + " else => $abort(\"sum\")\nConsole.writeLine(\"owned lending\")";
        ScalarEmissionTest.EmitFixture("AssociatedOwnedLending" + (skipMiddle ? "Continue" : "Backedge"), source, "owned lending\n");
    }

    // SPEC 15.6.4: valid. Refused until Q-1982 (DECISIONS Q197): the destruction of the lent item stored next()'s Loan into the iterator.
    [Fact]
    public void GenericOwnedEntryUsesTheLendingRequirement()
    {
        var source = Source + "func count<T is IntoIterable>(values: T) -> i32\n    var count = 0\n    for _ in values@move => count += 1\n    return count\nrequire count(Values.init()) == 3 else => $abort(\"count\")\nConsole.writeLine(\"generic lending\")";
        ScalarEmissionTest.EmitFixture("AssociatedOwnedLendingGeneric", source, "generic lending\n");
    }

    [Fact]
    public void OwningIterationConsumesItsSource()
    {
        var c = MinimalEmissionTest.Analyze(Source + "var values = Values.init()\nfor _ in values@move => ()\nlet again = values@move");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
    }

    [Fact]
    public void AnOwnedLentItemCannotEscapeTheIterator()
    {
        var c = MinimalEmissionTest.Analyze(Source + "func escape() -> ref{static}/i32\n    for item in Values.init()\n        return item\n    $abort(\"empty\")");
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }
}
