// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 15.6.3, 15.5, 3.3.2: a Reborrow through an exclusive reference stored in a Place is contained in the Origin of each safe
// borrow through which a function reaches it, up to and including the first shared layer, so a published result through a
// receiver or parameter stays within that borrow.
public class StoredReferenceResultBoundTest
{
    private const string View = "struct E {origin a}\n    public var view: uniq{a}/i32\n\n    public init(view: uniq{a}/i32) => self.view = view\n\n" +
        "    public func bump(self: uniq/Self) -> () => self.view@follow += 1\n";

    [Theory]
    [InlineData(View + "    public func get(self: ref/Self) -> ref{self.a}/i32 => self.view@follow@ref\n")]
    [InlineData(View + "    public func step(self: uniq/Self) -> ref{self.a}/i32\n        self.view@follow += 1\n        return self.view@follow@ref\n")]
    [InlineData(View + "    public func bad(self: uniq/Self) -> uniq{self.a}/i32 => self.view\n")]
    [InlineData("func get {origin a} (h: ref/uniq{a}/i32) -> ref{a}/i32 => h@follow@follow@ref\n")]
    public void AResultDetachedFromTheReachingBorrowIsRejected(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(declarations);
        Assert.False(c.Binding.Result.IsComplete && c.Analyze().IsVerified);
    }

    [Theory]
    [InlineData("Shared", View + "    public func get(self: ref/Self) -> ref{self}/i32 => self.view@follow@ref\nvar n = 7\nvar e = E.init(view: n@uniq)\nlet r = e.get()\nrequire r == 7 else => $abort(\"r\")\ne.bump()")]
    [InlineData("Exclusive", View + "    public func take(self: uniq/Self) -> uniq{self}/i32 => self.view\nvar n = 7\nvar e = E.init(view: n@uniq)\nlet r = e.take()\nr@follow += 1\ne.bump()\nrequire n == 9 else => $abort(\"n\")")]
    public void AResultBoundedByItsReceiverRuns(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("StoredReferenceResult" + name, source, string.Empty);
    }

    [Fact]
    public void TheReceiverStaysLentWhileTheResultLives()
    {
        var c = MinimalEmissionTest.Analyze(View + "    public func get(self: ref/Self) -> ref{self}/i32 => self.view@follow@ref\nvar n = 7\nvar e = E.init(view: n@uniq)\nlet r = e.get()\ne.bump()\nrequire r == 7 else => $abort(\"aliased\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.False(c.Generate(TextWriter.Null));
    }
}
