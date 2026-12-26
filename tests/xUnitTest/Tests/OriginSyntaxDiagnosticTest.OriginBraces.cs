// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public sealed partial class OriginSyntaxDiagnosticTest
{
    // SPEC 3.3.2, 15.3.1: malformed braces, or braces that their place does not take, are one record at the marked syntax ('§' pairs).
    [Theory]
    [InlineData("Slice<T>{§}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("ref{§}§/T", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§,§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Pair{a: §}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§_§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin§}§", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §_§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §static§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{a §b§}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Slice<T>{a §=§ x}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Slice<T>{a §=>§ x}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Pair{x, §b§: y}", "MisplacedSyntax_Kd", "Unexpected Origin slot Name")]
    [InlineData("Pair{b: y, §x§}", "ExpectedSyntax_Kd", "Expected Origin slot Name")]
    [InlineData("Pair{b: y, §x§, z}", "ExpectedSyntax_Kd", "Expected Origin slot Name")]
    [InlineData("ref{§own§}/T", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§own§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{a and §own§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{(a and §origin§)}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{§own§.x}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §own§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Slice<T>{origin §origin§}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("raw{§_§}/T", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("ref{a, §b§}/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("raw{own, §a§}/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("ref{§x: a§}/T", "MisplacedSyntax_Kd", "Unexpected Origin slot Name")]
    [InlineData("owner§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("obj§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("rc§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("arc§{a}§/T", "BorrowOriginSemantics_Kd", null)]
    [InlineData("ref{a}§{b}§/T", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("Slice<T>{a}§{b}§", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("ref{a}/T §during§ b", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("Slice<T>{a} §during§ b", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("(T)§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("(T, U)§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("[2 of T]§{a}§", "OriginBracesTarget_Kd", null)]
    [InlineData("(ref{a}/T)§{b}§", "OriginBracesTarget_Kd", null)]
    [InlineData("Slice<T>{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("A.B{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("i32{a}§/§U", "ExpectedSyntax_Kd", null)]
    [InlineData("s{§$§}/T", "ExpectedSyntax_Kd", "Expected Name")]
    public void MalformedBracesAreOneRecord(string type, string code, string? message)
        => OneRecord("func f(x: " + type + ") => ()", code, message);

    // SPEC 15.3.2, F.8 OriginHeader: a struct's or enum's header holds `origin` declarations, or bare names until the old notation goes, all or
    // none; any other entry is one record, whatever stands beside it. A callable takes no header, a Contract and a group read none.
    [Theory]
    [InlineData("struct S {§}§", "Expected Name")]
    [InlineData("struct S {origin§}§", "Expected Name")]
    [InlineData("struct S {origin §_§}", "Expected Name")]
    [InlineData("struct S {origin §static§}", "Expected Name")]
    [InlineData("struct S {origin §own§}", "Expected Name")]
    [InlineData("struct S {origin a, §b§}", "Expected Origin slot Name")]
    [InlineData("struct S {a, §origin b§}", "Expected Origin slot Name")]
    [InlineData("struct S {§own§}", "Expected Origin slot Name")]
    [InlineData("struct S {§own§, a}", "Expected Origin slot Name")]
    [InlineData("struct S {§static§, a}", "Expected Origin slot Name")]
    [InlineData("struct S {§_§}", "Expected Origin slot Name")]
    [InlineData("struct S {§_§, _, a}", "Expected Origin slot Name")]
    [InlineData("struct S {§a.b§}", "Expected Origin slot Name")]
    [InlineData("struct S {§a and b§}", "Expected Origin slot Name")]
    [InlineData("struct S {§x: origin a§}", "Expected Origin slot Name")]
    [InlineData("struct S {§a: b§}", "Expected Origin slot Name")]
    [InlineData("enum E {origin a, §b§}\n    None", "Expected Origin slot Name")]
    [InlineData("struct S {origin a §b§}", "Expected '}'")]
    [InlineData("struct S {origin a§:§ b}", "Expected '}'")]
    [InlineData("contract K §{§origin a}", null)]
    [InlineData("struct §{§origin a}", "Expected Name")]
    public void HeaderBracesAreOneRecord(string marked, string? message) => OneRecord(marked, "ExpectedSyntax_Kd", message);

    [Theory]
    [InlineData("func f §{§origin a}(x: i32) => ()")]
    [InlineData("struct S\n    public init §{§origin a}(x: i32) => ()")]
    public void ACallableTakesNoHeader(string marked) => OneRecord(marked, "CallableOriginList_Kd", null);

    // SPEC 8.5.4, F.6.2: an associated Type's declaration holds `origin` declarations, its specification also `_`.
    [Theory]
    [InlineData("contract C\n    associate X{§}§")]
    [InlineData("contract C\n    associate X{§step§}")]
    [InlineData("contract C\n    associate X{§step§, b}")]
    [InlineData("contract C\n    associate X{§step§} is Copy")]
    [InlineData("contract C\n    associate X{§_§}")]
    [InlineData("contract C\n    associate X{§_§} is Copy")]
    [InlineData("contract C\n    associate X{origin a, §own§}")]
    [InlineData("contract C\n    associate X{§s: origin a§}")]
    [InlineData("contract C\n    associate X{origin§}§")]
    [InlineData("contract C\n    associate X{origin a, §a.b§}")]
    [InlineData("struct S\n    associate C.X{§}§ is i32")]
    [InlineData("struct S\n    associate C.X{§step§} is i32")]
    [InlineData("struct S\n    associate X{_, §own§} is i32")]
    [InlineData("struct S\n    associate (C).X{§s: _§} is i32")]
    [InlineData("contract D: C\n    associate C.X{§step§} is i32")]
    public void FamilyBracesAreOneRecord(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", "Expected Name");

    [Theory]
    [InlineData("owner{}/T", "BorrowOriginSemantics_Kd ExpectedSyntax_Kd")] // The Semantics and the list fail independently.
    [InlineData("(T){a b}", "OriginBracesTarget_Kd ExpectedSyntax_Kd")]
    [InlineData("(ref{a, b}/T, Slice<T>{}, ref{a}{b}/T)", "DuplicateBorrowOrigin_Kd ExpectedSyntax_Kd DuplicateBorrowOrigin_Kd")]
    public void IndependentFailuresOfBracesEachReport(string type, string codes)
        => Assert.Equal(codes, string.Join(' ', Parse("func f(x: " + type + ") => ()").Diagnostics.Finalize(rejected: true).Diagnostics.Select(static x => x.Code)));

    private static void OneRecord(string marked, string code, string? message)
    {
        var start = marked.IndexOf('§', StringComparison.Ordinal);
        var error = Assert.Single(Parse(marked.Replace("§", string.Empty, StringComparison.Ordinal)).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal((code, new SourceSpan(start, marked.LastIndexOf('§') - start - 1)), (error.Code, error.Span!.Value));
        Assert.StartsWith(message ?? string.Empty, error.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.False(string.IsNullOrWhiteSpace(error.Label));
    }
}
