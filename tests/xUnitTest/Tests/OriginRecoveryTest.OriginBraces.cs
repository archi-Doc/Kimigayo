// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class OriginRecoveryTest
{
    [Theory]
    [InlineData("ref{}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{own}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{a, b}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{a}{b}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{a}/i32 during b", "ExpectedSyntax_Kd")]
    [InlineData("ref{x: a}/i32", "MisplacedSyntax_Kd")]
    [InlineData("owner{a}/i32", "BorrowOriginSemantics_Kd")]
    [InlineData("View<i32>{x, b: y}", "MisplacedSyntax_Kd")]
    [InlineData("View<i32>{origin}", "ExpectedSyntax_Kd")]
    public void MalformedBracesEstablishNoTypeAndKeepIndependentErrors(string type, string code)
        => this.MalformedAnnotationsEstablishNoTypeAndKeepIndependentErrors(type, code);

    // SPEC 23.1.2: a Type before a token that its place does not take, or with a list that the text cuts, keeps the records of the names it writes.
    // A list refused whole, by its form, its place or a second list, keeps none of its own.
    [Theory]
    [InlineData("Y 5", "UnresolvedBinding_Kd 2:11 Y | ExpectedSyntax_Kd 2:13 5")]
    [InlineData("Y{a} 5", "UnresolvedBinding_Kd 2:11 Y{a} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{a} 5", "MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:16 5")]
    [InlineData("V{static} 5", "ExpectedSyntax_Kd 2:21 5")]
    [InlineData("Option<Y{a} 5>", "UnresolvedBinding_Kd 2:18 Y{a} | MissingOriginBinding_Kd 2:20 a | ExpectedSyntax_Kd 2:23 5")]
    [InlineData("Option<Y>{a} 5", "UnresolvedBinding_Kd 2:18 Y | MissingOriginBinding_Kd 2:21 a | ExpectedSyntax_Kd 2:24 5")]
    [InlineData("Y{a b}", "UnresolvedBinding_Kd 2:11 Y{a b} | MissingOriginBinding_Kd 2:13 a | ExpectedSyntax_Kd 2:15 b")]
    [InlineData("Y{own}", "UnresolvedBinding_Kd 2:11 Y{own} | ExpectedSyntax_Kd 2:13 own")]
    [InlineData("Y{s: a, b}", "UnresolvedBinding_Kd 2:11 Y{s: a, b} | ExpectedSyntax_Kd 2:19 b")]
    [InlineData("ref{a b}/Y", "MissingOriginBinding_Kd 2:15 a | ExpectedSyntax_Kd 2:17 b | UnresolvedBinding_Kd 2:20 Y")]
    [InlineData("ref{a, b}/i32", "DuplicateBorrowOrigin_Kd 2:18 b")]
    public void ATypeBesideARejectedPartKeepsTheRecordsOfItsNames(string type, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords("struct V {origin s}\nfunc f(v: " + type + ") => ()\npublic func main() => ()\n")));

    // A list that is refused fills no slot, and no other record says so.
    [Theory]
    [InlineData("static b", "")]
    [InlineData("a b", "MissingOriginBinding_Kd a, ")]
    public void ARefusedListIsNoOmittedOne(string list, string own)
        => Assert.Equal(own + "ExpectedSyntax_Kd b", string.Join(", ", DiagnosticCorpus.LocatedRecords("struct P<T> {origin s}\n    public let r: ref{s}/T\nstruct S\n    public let x: P<i32>{" + list + "}\npublic func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2].Split(',')[0]}")));
}
