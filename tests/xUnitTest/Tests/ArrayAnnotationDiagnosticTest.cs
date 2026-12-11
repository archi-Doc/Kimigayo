// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>Written holes are inference requests, not unresolved identifier names.</summary>
public class ArrayAnnotationDiagnosticTest(ITestOutputHelper output)
{
    private const string Twin = "c: bool, a: i64, b: i32, n: ref/i32";
    private const string TypedJoin = "c: bool, p: [2 of i32], q: [3 of i32], d: Array<i32>, e: Array<i32>";

    [Theory]
    [InlineData("let values: [_ of _] = []", "_", "no element Type", "[]")]
    [InlineData("let values: [_ of [_ of i32]] = []", "_", "no fixed-array length", "[]")]
    [InlineData("let values: [_ of [_ of _]] = [[1], [2, 3]]", "[2, 3]", "length 2 but earlier initializer evidence established 1", "_")]
    [InlineData("let dynamic = [1, 2]\nlet values: [_ of i32] = dynamic@move", "dynamic@move", "initializer has Array<i32>", "[_ of i32]")]
    [InlineData("let values: [_ of [_ of _]] = if true => [[1]] else => [[2, 3]]", "[2, 3]", "length 2 but earlier initializer evidence established 1", "_")]
    [InlineData("let values: [_ of _] = if true => [] else => []", "_", "no element Type", "if true => [] else => []")]
    [InlineData("let dynamic = [1, 2]\nlet values: [_ of _] = if true => [1, 2] else => dynamic@move", "dynamic@move", "initializer has Array<i32>", "[_ of _]")]
    public void HoleFailuresKeepTheirCauseLocationAndContextInPublicOutputs(string source, string text, string reason, string relatedText)
    {
        var path = Path.GetFullPath("ArrayAnnotationDiagnostic.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        var diagnostic = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.ArrayAnnotationInference_Kd), diagnostic.Code);
        Assert.Equal(text, diagnostic.Text);
        Assert.Contains(reason, diagnostic.Label, StringComparison.Ordinal);
        var document = c.Diagnostics.FindDocument(path)!;
        c.Diagnostics.AddInput(document, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Contains(record.Reason!, x => x.Name == "reason" && x.Value.Contains(reason, StringComparison.Ordinal));
        Assert.Contains(record.Related!, x => x.Span is { } span && source.Substring(span.Start, span.Length) == relatedText);

        var check = new CheckOutput(CheckOutcome.Completed, false, TestPresence.No, result);
        DiagnosticOutputTestHelper.Single(check, reason, output);
    }

    [Theory]
    [InlineData("let values: [_ of i32] = missing()", "UnresolvedBinding_Kd")]
    [InlineData("let values: [_ of _] = []\nlet wrong: i32 = true", "ArrayAnnotationInference_Kd,TypeMismatch_Kd")]
    [InlineData("let values: [_ of _] = if true => [] else => []\nlet wrong: i32 = true", "ArrayAnnotationInference_Kd,TypeMismatch_Kd")]
    [InlineData("let values: [_ of _] = if true => [1] else => missing()", "UnresolvedBinding_Kd")]
    [InlineData("let values: [_ of [_ of _]] = if true => [[1]] else => [[2, 3]]\nlet wrong: i32 = true", "ArrayAnnotationInference_Kd,TypeMismatch_Kd")]
    public void FailedEvidenceAndIndependentErrorsAreNotMisreported(string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(codes.Split(',').Order(StringComparer.Ordinal), TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("let values: [_ of i32] = []")]
    [InlineData("let values: [_ of [2 of i32]] = []")]
    [InlineData("let values: [_ of [_ of _]] = [[1, 2], [3, 4]]")]
    [InlineData("let values: [_ of [_ of _]] = if true => [[1, 2]] else => [[3, 4]]")]
    public void SufficientConsistentEvidenceIsAccepted(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
    }

    // R7-I2 e2 (design-e2.md r1.0 §4.1, r1.1-3, r1.1-4): the I twins (artifacts/units/r7-i2e/twins/e2-*), each with its records' codes
    // and sites (line:column in the twin's function). A written skeleton's miss is recorded once by the root (RecordAgainst); a hole the
    // initializer leaves without evidence is its own record, the parts resting on it (SPEC 4.3.1, 23.1.2).
    [Theory]
    [InlineData(Twin, "let r: [_ of _] = []", "ArrayAnnotationInference_Kd@2:18")] // e2-i1
    [InlineData(Twin, "let r: [_ of [_ of _]] = [[1], [2, 3]]", "ArrayAnnotationInference_Kd@2:36")] // e2-i2
    [InlineData(Twin, "let r: [_ of [_ of i32]] = []", "ArrayAnnotationInference_Kd@2:19")] // e2-i3
    [InlineData(Twin, "let d = [1, 2]\n    let r: [_ of i32] = d@move", "ArrayAnnotationInference_Kd@3:25")] // e2-i4
    [InlineData(Twin, "let r: [_ of _] = if c => [1] else => [2, 3]", "ArrayAnnotationInference_Kd@2:43")] // e2-j1
    [InlineData(Twin, "let r: [_ of _] = if c => [] else => []", "ArrayAnnotationInference_Kd@2:18")] // e2-e1
    // F I2D2-68 (trace-e2e1 T2, T14; G1937's AwaitsByParts order): a join takes its verdict before it binds its waited sources, so its
    // `[]` sources rest on the holes' records.
    [InlineData(Twin, "let r: [_ of _] = if c => (if c => [] else => []) else => []", "ArrayAnnotationInference_Kd@2:18")] // T2
    [InlineData(Twin, "let r: [_ of [_ of _]] = if c => [] else => []", "ArrayAnnotationInference_Kd@2:19 ArrayAnnotationInference_Kd@2:24")] // T14
    [InlineData(Twin, "let r: [_ of [2 of i32]] = [[1], [2]]", "TypeMismatch_Kd@2:33 TypeMismatch_Kd@2:38")] // e2-f1
    // I2D2-60 item 3 (S-WL option (2)): a written length's miss is SPEC 12.3.1's record at the part, dev's code and site.
    [InlineData(Twin, "let row: [1 of _] = [1, 2]", "TypeMismatch_Kd@2:25")] // e2-wl1
    [InlineData(Twin, "let matrix: [2 of [1 of _]] = [[2, 3], [1]]", "TypeMismatch_Kd@2:36")] // e2-wl2
    // I2D2-49 item 8 (S-J option (1), class 2 counted): a join of typed sources holds no whole, so its Type is 14.9.2 step 2's and its
    // failure its own record at the join (dev: LengthConflict at `q`; FixedArrayRequired at `d@move`).
    [InlineData(TypedJoin, "let r: [_ of _] = if c => p else => q", "TypeMismatch_Kd@2:23")]
    [InlineData(TypedJoin, "let r: [_ of _] = if c => d@move else => e@move", "ArrayAnnotationInference_Kd@2:23")]
    // R7-I2 e2 r1.2 (review-proto-e2.md B2-B4): each written-length miss is its own record, at the root and below it (SPEC 12.3.1, 23.1.2);
    // a fill's value stands under the written element (4.3.3).
    [InlineData(Twin, "let m: [2 of [1 of _]] = [[1, 2], [3, 4]]", "TypeMismatch_Kd@2:31 TypeMismatch_Kd@2:39")] // rt1
    [InlineData(Twin, "let m: [1 of [1 of _]] = [[1, 2], [3]]", "TypeMismatch_Kd@2:30 TypeMismatch_Kd@2:31")] // rt2
    [InlineData(Twin, "let r: [1 of _] = if c => [1, 2] else => [3, 4]", "TypeMismatch_Kd@2:31 TypeMismatch_Kd@2:46")] // rt3
    [InlineData(Twin, "let r: [_ of [1 of _]] = [2 of [1, 2]]", "TypeMismatch_Kd@2:36")] // rt5
    // R7-I2 e2 r1.3 (F I2D2-69): a failed written length gives its place no expectation (SPEC 4.3.1): the parts' one length forms the
    // place, and a disagreement or none rests it on the length's own record (23.1.2); the initializer ReadHoles bound is not bound again.
    [InlineData(Twin, "let r: [k of _] = [1, 2]", "UnresolvedBinding_Kd@2:13")] // rt8
    [InlineData(Twin, "let r: [_ of [k of _]] = [[1], [2, 3]]", "UnresolvedBinding_Kd@2:19")] // rt11
    [InlineData(Twin, "let r: [k of _] = [1, true]", "TypeMismatch_Kd@2:24 UnresolvedBinding_Kd@2:13")] // w4
    [InlineData(Twin, "let r: [_ of [k of _]] = [[1, 2], [3, 4]]", "UnresolvedBinding_Kd@2:19")] // w7
    public void HoleTwinsKeepTheirRecords(string parameters, string declaration, string records)
    {
        var source = $"func f({parameters}) -> i64\n    {declaration}\n    return 0\n";
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.Equal(records, string.Join(' ', CompilationTestHelper.BindingErrors(c).Select(x => $"{x.Code}@{Position(source, x.Span.Start)}").Order(StringComparer.Ordinal)));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmFailureRecordingAllocatesNothing()
    {
        var c = CompilationTestHelper.ParseSuccess("let values: [_ of [_ of _]] = [[1], [2, 3]]");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    private static string Position(string source, int start) => $"{source.AsSpan(0, start).Count('\n') + 1}:{start - source.LastIndexOf('\n', start - 1)}";
}
