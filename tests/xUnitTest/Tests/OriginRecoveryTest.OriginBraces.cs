// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class OriginRecoveryTest
{
    [Theory]
    [InlineData("ref{}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{own}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{static, static}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{static}{static}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{static}/i32 during b", "ExpectedSyntax_Kd")]
    [InlineData("ref{x: static}/i32", "MisplacedSyntax_Kd")]
    [InlineData("owner{static}/i32", "BorrowOriginSemantics_Kd")]
    [InlineData("View<i32>{static, source: static}", "MisplacedSyntax_Kd")]
    [InlineData("View<i32>{origin}", "ExpectedSyntax_Kd")]
    public void MalformedBracesEstablishNoTypeAndKeepIndependentErrors(string type, string code)
        => this.MalformedAnnotationsEstablishNoTypeAndKeepIndependentErrors(type, code);

    // SPEC 23.1.2: a Type before a token that its place does not take, or with a list that is cut or refused, keeps the records of the names it writes.
    // `own` and `_` name no Origin, so the syntax record alone stands at them.
    [Theory]
    [InlineData("Y 5", "UnresolvedBinding_Kd 2:11 Y | ExpectedSyntax_Kd 2:13 5")]
    [InlineData("Y{a} 5", "UnresolvedBinding_Kd 2:11 Y{a} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{a} 5", "MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{static} 5", "ExpectedSyntax_Kd 2:21 5")]
    [InlineData("Option<Y{a} 5>", "UnresolvedBinding_Kd 2:18 Y{a} | MissingOriginBinding_Kd 2:20 a | ExpectedSyntax_Kd 2:23 5")]
    [InlineData("Option<Y>{a} 5", "UnresolvedBinding_Kd 2:18 Y | MissingOriginBinding_Kd 2:21 a | ExpectedSyntax_Kd 2:24 5")]
    [InlineData("Y{a b}", "UnresolvedBinding_Kd 2:11 Y{a b} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:15 b")]
    [InlineData("Y{own}", "UnresolvedBinding_Kd 2:11 Y{own} | ExpectedSyntax_Kd 2:13 own")]
    [InlineData("V{own, a b}", "MissingOriginBinding_Kd 2:18 a | ExpectedSyntax_Kd 2:20 b")]
    [InlineData("Y{s: a, b}", "UnresolvedBinding_Kd 2:11 Y{s: a, b} | MissingOriginBinding_Kd 2:16 a | ExpectedSyntax_Kd 2:19 b | MissingOriginBinding_Kd 2:19 b")]
    [InlineData("ref{a b}/Y", "MissingOriginBinding_Kd 2:15 a | ExpectedSyntax_Kd 2:17 b | UnresolvedBinding_Kd 2:20 Y")]
    [InlineData("ref{a, b}/i32", "MissingOriginBinding_Kd 2:15 a | DuplicateBorrowOrigin_Kd 2:18 b | MissingOriginBinding_Kd 2:18 b")]
    public void ATypeBesideARejectedPartKeepsTheRecordsOfItsNames(string type, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("struct V {origin s}\nfunc f(v: " + type + ") => ()\npublic func main() => ()\n")));

    // Beside a list that the text cuts, or braces refused on a layer above it, a Type's name has no omitted slot of its own; the names in them bind.
    [Theory]
    [InlineData("P<i32>{static b}", "ExpectedSyntax_Kd b")]
    [InlineData("P<i32>{a b}", "MissingOriginBinding_Kd a, ExpectedSyntax_Kd b")]
    [InlineData("owner{nope}/P<i32>", "BorrowOriginSemantics_Kd {nope}, MissingOriginBinding_Kd nope")]
    public void ARejectedListLeavesNoOmittedSlot(string type, string records)
        => Assert.Equal(records, string.Join(", ", DiagnosticCorpus.LocatedRecords("struct P<T> {origin s}\n    public let r: ref{s}/T\nstruct S\n    public let x: " + type + "\npublic func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2].Split(',')[0]}")));
}
