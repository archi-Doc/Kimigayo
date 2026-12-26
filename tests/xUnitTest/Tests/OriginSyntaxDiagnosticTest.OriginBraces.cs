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
    {
        var marked = "func f(x: " + type + ") => ()";
        var start = marked.IndexOf('§', StringComparison.Ordinal);
        var error = Assert.Single(Parse(marked.Replace("§", string.Empty, StringComparison.Ordinal)).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal((code, new SourceSpan(start, marked.LastIndexOf('§') - start - 1)), (error.Code, error.Span!.Value));
        Assert.StartsWith(message ?? string.Empty, error.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.False(string.IsNullOrWhiteSpace(error.Label));
    }

    [Theory]
    [InlineData("owner{}/T", "BorrowOriginSemantics_Kd ExpectedSyntax_Kd")] // The Semantics and the list fail independently.
    [InlineData("(T){a b}", "OriginBracesTarget_Kd ExpectedSyntax_Kd")]
    [InlineData("(ref{a, b}/T, Slice<T>{}, ref{a}{b}/T)", "DuplicateBorrowOrigin_Kd ExpectedSyntax_Kd DuplicateBorrowOrigin_Kd")]
    public void IndependentFailuresOfBracesEachReport(string type, string codes)
        => Assert.Equal(codes, string.Join(' ', Parse("func f(x: " + type + ") => ()").Diagnostics.Finalize(rejected: true).Diagnostics.Select(static x => x.Code)));
}
