// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class NominalLengthRecoveryTest
{
    [Theory]
    [InlineData("struct Cursor<length N> {origin source}\n    let value: ref{source}/i32\n    public func read(self: ref/Self) -> i32 => self.value")]
    [InlineData("enum Cursor<length N> {origin source}\n    Some(ref{source}/i32)\n    public func read(self: ref/Self) -> i32 => 0")]
    [InlineData("contract Cursor<length N> {origin source}\n    func read(self: ref/Self) -> i32")]
    [InlineData("struct Outer<length N> {origin source}\n    struct Cursor\n        let value: ref{source}/i32\n        public func read(self: ref/Self) -> i32 => self.value")]
    [InlineData("struct Cursor<length N>\n    public init() => ()")]
    public void InvalidNominalLengthsNeverEnterTypeComponents(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        for (var i = 0; i < 3; i++)
        {
            Assert.False(c.Bind().IsComplete);

            // The parser reports the slot (SPEC 4.4); the formation failure of the header rests on that Error and is not published again.
            Assert.Contains(c.Binding.DerivedIssues, issue => issue.Node.FailureOf() == BindingRequirement.InvalidTypeFormation);
            Assert.DoesNotContain(c.Binding.Issues, issue => issue.Code == DiagnosticCode.InvalidTypeFormation_Kd);
            Assert.False(c.Generate(TextWriter.Null));
        }
    }

    // SPEC 6.5.1, 23.1.2 (R7-E5 b2-else): a Case is written by its Name, so a `case` line declares none and the enum is left without a
    // Case, reported at the enum. Its length slot's formation, which rests on the parser's record, fails the same requirement there: the two
    // reports differ in their cause alone, so they are one problem, direct in either order, since one of them names none.
    [Fact]
    public void AnEnumWithoutACaseIsReportedBesideItsLengthSlot()
    {
        var c = MinimalEmissionTest.Analyze("enum Cursor<length N> {origin source}\n    case Some(ref{source}/i32)\n    public func read(self: ref/Self) -> i32 => 0");
        for (var i = 0; i < 3; i++)
        {
            Assert.False(c.Bind().IsComplete);
            Assert.IsType<EnumKoto>(Assert.Single(c.Binding.Issues, static issue => issue.Code == DiagnosticCode.InvalidTypeFormation_Kd).Node);
            Assert.False(c.Generate(TextWriter.Null));
        }
    }

    // SPEC 6.2, 23.1.2 (R7-E5 b2-else): a struct's formation fails over its length slot and over its base clause, each with its own input: two
    // problems of one requirement, both resting on records of their inputs, never a compiler defect.
    [Fact]
    public void AFailedBaseStandsBesideTheLengthSlot()
        => Assert.Equal(
            "1*MisplacedSyntax_Kd 1*UnresolvedBinding_Kd",
            DiagnosticCorpus.RecordProfile("struct S<length N>: Missing\n    public init(): base() => ()\n"));

    // SPEC 4.4.1, 4.4.2 (DECISIONS BU-85): only functions have length slots, so outside a Function scope nothing proves a compound
    // length; its formation fails at the length, and no length obligation is left unproven for Final. A bare slot is a valid length.
    [Theory]
    [InlineData("struct S<length N>\n    public var cells: [(N - 1) of i32]\npublic func main() => ()", "(N - 1)")]
    [InlineData("struct S<length N>\n    public var cells: [(N + 1) of i32]\npublic func main() => ()", "(N + 1)")]
    [InlineData("struct S<length N>\n    public var cells: [N of i32]\npublic func main() => ()", null)]
    public void CompoundLengthOutsideFunctionFailsAtFormation(string source, string? length)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Bind().IsComplete);
        var failed = c.Binding.Issues.Select(static issue => issue.Node).Concat(c.Binding.DerivedIssues.Select(static issue => issue.Node))
            .Where(static node => node.FailureOf() == BindingRequirement.InvalidTypeFormation)
            .Select(static node => node.ToString()).ToArray();
        if (length is null)
        {
            Assert.DoesNotContain("N", failed);
        }
        else
        {
            Assert.Contains(length, failed);
        }

        Assert.DoesNotContain(c.Binding.Obligations, obligation => obligation.Length is not null && !c.Binding.IsVerifiedLengthObligation(obligation));
    }
}
