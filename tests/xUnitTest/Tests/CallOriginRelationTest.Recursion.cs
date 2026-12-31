// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 15.6.4 steps 1 and 2: a call opens its callee's Origins before it fits an argument. A recursive call's callee has the caller's own Origins, and what the header says of the caller's part is
// nothing that holds for the call's: only a premise about the argument's own Origin makes it a part. Fail-before: an internal error at the argument.
public partial class CallOriginRelationTest
{
    private const string Walk =
        "contract Kind\n    associate Part{origin s}\nstruct Word\n    Self is Kind\n    associate Part{origin s} is ref{s}/i32\n" +
        "func walk<P>(x: P.(Kind).Part{origin a}, y: ref{origin b}/i32, left: i32) -> i32\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    if left == 0 => return x@follow\n";

    private const string WalkMain = "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(walk<Word>(n@ref, m@ref, 1))\")\n";

    [Theory]
    [InlineData("hands on a number of which nothing is said", "", "return walk<P>(y, y, left - 1)")]
    [InlineData("hands on a number of its own", "    let t = left * 100\n", "return walk<P>(t@ref, y, left - 1)")]
    [InlineData("exchanges its part with that number", "", "return walk<P>(y, x, left - 1)")]
    [InlineData("does so in a Closure", "    let f = func [y] () -> i32\n        return walk<P>(y, y, 0)\n    return f()\n", "return walk<P>(y, y, 0)")]
    public void ARecursiveCallReadsNoPremiseAboutItsCallersOwnOrigin(string does, string body, string call)
        => CompilationTestHelper.AssertRecordsAtLines(does, Walk + body + (body.Contains(call, StringComparison.Ordinal) ? string.Empty : $"    {call}\n") + WalkMain, "NoApplicableOverload_Kd: " + call);

    // Each is valid, and refused still (PLAN G4100): the argument's own premise does not fix the open Origin yet.
    [Theory]
    [InlineData("P.(Kind).Part{origin a}", "x@move", "n@ref")]
    [InlineData("Option<P.(Kind).Part{origin a}>", "x@move", ".Some(n@ref)")]
    [InlineData("(P.(Kind).Part{origin a}, i32)", "x@move", "(n@ref, 1)")]
    public void ARecursiveCallThatHandsItsPartOnIsNoInternalError(string part, string argument, string first)
    {
        var program = "contract Kind\n    associate Part{origin s}\nstruct Word\n    Self is Kind\n    associate Part{origin s} is ref{s}/i32\n" +
            $"func walk<P>(x: {part}, left: i32) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    return if left == 0 => 1 else => walk<P>({argument}, left - 1)\n" +
            $"public func main()\n    let n = 7\n    Console.writeLine(\"\\(walk<Word>({first}, 1))\")\n";
        Assert.DoesNotContain(DiagnosticCorpus.Check(program).Diagnostics, static x => x.Code is nameof(DiagnosticCode.InternalInvariant_Kd) or nameof(DiagnosticCode.TypeMismatch_Kd));
    }
}
