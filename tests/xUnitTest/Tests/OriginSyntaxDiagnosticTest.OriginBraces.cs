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
    [InlineData("Outer{§_§}.In", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Outer{§own§}.In{b}", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("Outer{a}.In{b §c§}", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("Outer{a}§{b}§.In", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("Outer{a}§<§T>.In", "ExpectedSyntax_Kd", null)]
    [InlineData("A{a}.B{b}§/§U", "ExpectedSyntax_Kd", null)]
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

    // SPEC F.6.1, F.8: a header, a family's parameters and what a callable refuses are one list each, so a "{" after it is any other text there,
    // such as a body in braces.
    [Theory]
    [InlineData("struct S {a} §{§\n    public let v: i32\n}")]
    [InlineData("struct S {origin a} §{§\n    public let v: i32\n    public let w: i32\n}")]
    [InlineData("struct S {a} §{§}")]
    [InlineData("struct S {origin a} §{§}")]
    [InlineData("struct S {origin a}§{§b}")]
    [InlineData("contract C\n    associate X{origin a}§{§origin b}")]
    public void AHeaderIsOneList(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", null);

    // SPEC F.9.1: braces in an expression are a segment's, before "."; a path's Name alone takes them.
    [Theory]
    [InlineData("C{§}§.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{§own§}.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{§_§}.init(r)", "ExpectedSyntax_Kd", "Expected Name")]
    [InlineData("C{r §s§}.init(r)", "ExpectedSyntax_Kd", "Expected '}'")]
    [InlineData("C{r}§{r}§.init(r)", "DuplicateBorrowOrigin_Kd", null)]
    [InlineData("f(x)§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("x[0]§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("1§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("(C)§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("x@follow§{r}§.y", "OriginBracesTarget_Kd", null)]
    [InlineData("C§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("C§{§r} + 1", "ExpectedSyntax_Kd", null)]
    [InlineData("g§{§r}(1)", "ExpectedSyntax_Kd", null)]
    [InlineData("f(x)§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("a + C§{§r} is T", "ExpectedSyntax_Kd", null)]
    [InlineData("x@i64?§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("b §{§ }", "ExpectedSyntax_Kd", null)]
    [InlineData("C.init§{§r}.x", "ExpectedSyntax_Kd", "Expected '('")]
    [InlineData("x@uniq§{§r}", "ExpectedSyntax_Kd", null)]
    [InlineData("x@ref§{§r}?{r}", "ExpectedSyntax_Kd", null)]
    [InlineData("x@copy§{r}§.y", "OriginBracesTarget_Kd", null)]
    public void BracesInAnExpressionAreOneRecord(string expression, string code, string? message)
        => OneRecord("func f(r: ref/i32)\n    let z = " + expression, code, message);

    // A block in braces, as other languages write it, holds no Origins: the record stays at its "{", as C{r} before anything but "." has it.
    [Theory]
    [InlineData("if a §{§ return 1 }")]
    [InlineData("if a §{§ if a { if a { return 1 } } }")]
    [InlineData("if C§{§r}")]
    [InlineData("if a@move §{§ return 1 }")]
    [InlineData("while a@copy §{§ return 1 }")]
    [InlineData("for i in a@ref §{§ return 1 }")]
    [InlineData("match a@uniq §{§ true => 1 }")]
    [InlineData("if x is T §{§ return 1 }")]
    [InlineData("while a §{§ return 1 }")]
    [InlineData("for i in 0..3 §{§ return 1 }")]
    [InlineData("match a §{§ true => 1 }")]
    [InlineData("T§{§r} is Copy")]
    [InlineData("a.b§{§r} = 1")]
    public void BracesThatHoldABlockAreNoOrigins(string item)
        => OneRecord("func f<T>(r: ref/i32)\n    " + item + "\n    return 0", "ExpectedSyntax_Kd", null);

    // What follows a list is looked up once for each "{" that an expression reaches, so a line of nested ones is read in linear time (a
    // quadratic reading of these does not end).
    [Theory]
    [InlineData("if a { ", "a", " }")]
    [InlineData("b { ", "b", " }")]
    [InlineData("C{", "r", "}.x")]
    public void NestedBracesAreOneRecordInLinearTime(string open, string inner, string close)
    {
        const int depth = 100_000;
        var source = "func f(r: ref/i32)\n    " + string.Concat(Enumerable.Repeat(open, depth)) + inner + string.Concat(Enumerable.Repeat(close, depth));
        Assert.Equal("ExpectedSyntax_Kd", Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics).Code);
    }

    // SPEC 13.5.1, 13.6.4, F.5, F.6.2: the places whose Name takes no braces.
    [Theory]
    [InlineData("let z = x@§ref{r}/i32§", "MisplacedSyntax_Kd")]
    [InlineData("let z = x@C{r}.In§(§1)", "MisplacedSyntax_Kd")]
    [InlineData("let z = x is §C{r}§.In", "MisplacedSyntax_Kd")]
    [InlineData("let z = x is C.In§{§r}", "ExpectedSyntax_Kd")]
    [InlineData("let z = x is §C{r}§.In and a", "MisplacedSyntax_Kd")]
    [InlineData("let z = match x\n        C§{§r}.E.Some(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    [InlineData("let z = match x\n        E<i32>§{§r}.Some(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    [InlineData("let z = match x\n        E.Some§{§r}(let v) => 1\n        _ => 0", "ExpectedSyntax_Kd")]
    public void APlaceWithoutOriginsTakesNoBraces(string item, string code)
        => OneRecord("func f(r: ref/i32)\n    " + item, code, null);

    [Theory]
    [InlineData("contract P: C\n    effect C.take§{§a} confined")]
    [InlineData("contract P: C\n    effect O{§own§}.C.take confined")]
    public void AnEffectItemKeepsItsBracesToItsSegments(string marked) => OneRecord(marked, "ExpectedSyntax_Kd", null);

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
