// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.3.5 Projections, 15.3.6 (PLAN G4100): a function's header says what a part is at one Origin, and the body hands such a value on as a part. The argument fits the parameter only as the part that
// the header states, so the callee's Origin is that one. Fail-before: NoApplicableOverload_Kd, unless a row says otherwise.
public partial class TypeIdentityTest
{
    private const string StatedKind =
        """
        contract Kind
            associate Part{origin s}
            func count(part: Self.Part{origin s}) -> i32
            func size(part: Self.Part{s}, y: ref{origin s}/i32) -> i32
            func both(x: Self.Part{origin s}, y: Self.Part{s}) -> i32
            func back(part: Self.Part{origin s}) -> ref{s}/i32
            func some(part: Option<Self.Part{origin s}>) -> i32
        struct Word
            Self is Kind
            associate Part{origin s} is ref{s}/i32
            public func count(part: ref{origin s}/i32) -> i32 => part@follow
            public func size(part: ref{origin s}/i32, y: ref{s}/i32) -> i32 => part@follow + y@follow
            public func both(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow + y@follow
            public func back(part: ref{origin s}/i32) -> ref{s}/i32 => part
            public func some(part: Option<ref{origin s}/i32>) -> i32
                return match part
                    .Some(let x) => x@follow
                    .None => 0
        struct Case<P> {origin a}
            P is Kind
            P.(Kind).Part{a} is ref{a}/i32
            public let part: P.(Kind).Part{a}
            public init(part: P.(Kind).Part{a}) => self.part = part@move
        func plain<P>(part: P.(Kind).Part{origin s}) -> i32
            P is Kind
            return P.count(part@move)
        func maybe(x: ref/i32) -> Option<ref{x}/i32> => .Some(x)

        """;

    private const string StatedAtB = "    P.(Kind).Part{b} is ref{b}/i32\n";

    // `r` lives for a, whose part the header states, and `z` for b.
    [Theory]
    [InlineData("counts it", "", "P.count(r)", "")]
    [InlineData("counts the part of a holder", "", "P.count(c.part@move)", "")]
    [InlineData("hands it to itself", "", "if r@follow == 0 => 0 else => open<P>(r, z, c@move)", "")]
    [InlineData("weighs it beside a longer number", "    b outlives a\n", "P.size(r, z)", "")]
    [InlineData("counts a longer number as it", "    b outlives a\n", "P.count(z)", "")]
    [InlineData("puts both at the shorter life, stated too", "    a outlives b\n" + StatedAtB, "P.both(r, z)", "")]
    [InlineData("counts two of unrelated lives", StatedAtB, "P.count(r) + P.count(z)", "")]
    [InlineData("counts one that a Case holds", "", "P.some(maybe(r))", "")]
    [InlineData("shortens it to where the other stands (guard)", "    a outlives b\n" + StatedAtB, "P.size(r, z)", "")]
    [InlineData("weighs it beside a shorter number", "", "P.size(r, z)", "UnprovenOriginRelation_Kd")]
    [InlineData("counts a number of which nothing is said (guard)", "", "P.count(z)", "NoApplicableOverload_Kd")]
    [InlineData("puts two of unrelated lives at one", StatedAtB, "P.both(r, z)", "UnprovenOriginRelation_Kd")]
    public void AStatedPartIsHandedOn(string does, string relations, string call, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32, c: Case<P>{{a}}) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n{relations}    return {call}\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(n@ref, m@ref, Case<Word>.init(n@ref)))\")\n";
        CompilationTestHelper.AssertRecordsAtLines(does, program, record.Length == 0 ? string.Empty : $"{record}: return {call}");
    }

    // What the kind gives back lives as long as the part, for no other life.
    [Theory]
    [InlineData("a", "")]
    [InlineData("b", "UnprovenOriginRelation_Kd: return P.back(r)")]
    public void AStatedPartComesBackForItsOwnLife(string life, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32) -> ref{{{life}}}/i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    return P.back(r)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(life, program, record);
    }

    // The function is a value here, whose call has a solve of its own.
    [Theory]
    [InlineData("r", "")]
    [InlineData("z", "NoApplicableOverload_Kd: return f(z)")]
    public void AStatedPartIsHandedToAFunctionValue(string number, string record)
    {
        var program = StatedKind + $"func open<P>(r: ref{{origin a}}/i32, z: ref{{origin b}}/i32) -> i32\n    P is Kind\n    P.(Kind).Part{{a}} is ref{{a}}/i32\n    let f = plain<P>\n    return f({number})\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(number, program, record);
    }

    [Fact]
    public void AStatedPartIsReadAtRun()
    {
        var program = StatedKind + "func open<P>(c: Case<P>{origin a}, y: ref{a}/i32, left: i32) -> i32\n    P is Kind\n    P.(Kind).Part{a} is ref{a}/i32\n    if left != 0 => return open<P>(c@move, y, left - 1)\n" +
            "    let r: ref{a}/i32 = c.part@move\n    let f = plain<P>\n    return P.count(r) + P.size(r, y) + P.back(r)@follow + f(r)\n" +
            "public func main()\n    let n = 7\n    let m = 30\n    Console.writeLine(\"\\(open<Word>(Case<Word>.init(n@ref), m@ref, 2))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentityStatedParts", program, "58\n");
    }
}
