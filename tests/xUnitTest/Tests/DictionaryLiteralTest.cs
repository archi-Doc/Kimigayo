// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class DictionaryLiteralTest
{
    [Theory]
    [InlineData("let entries = [1: true, 2: false]", "i32", "bool")]
    [InlineData("let key: u8 = 2\nlet value: i64 = 3\nlet entries = [1: 2, key: value]", "u8", "i64")]
    [InlineData("let key: u8 = 2\nlet value: i64 = 3\nlet entries = [key: value, 1: 2]", "u8", "i64")]
    [InlineData("let entries = [\"first\": 1.0, \"second\": 2.0]", "string", "f64")]
    public void IndependentLiteralsInferKeyAndValueTypes(string source, string key, string value)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var declaration = c.Kotonoha.GeneratedFunction!.Body!.Children().OfType<VariableKoto>().Last();
        var type = declaration.TypeOf()!;
        Assert.Equal(BoundTypeKind.Dictionary, type.Kind);
        Assert.Same(key == "string" ? BoundType.String : BoundType.Primitives[key], type.Components[0]);
        Assert.Same(BoundType.Primitives[value], type.Components[1]);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let key: u8 = 1\nlet entries = [key: 1, 256: 2]")]
    [InlineData("let entries = [1: true, 2: 3]")]
    [InlineData("let entries = [1: true, \"two\": false]")]
    [InlineData("let entries = [:]")]
    [InlineData("struct Key\n    public init() => ()\nlet entries = [Key.init(): 1]")]
    [InlineData("func f<K>(key: K)\n    let entries = [key: 1]")]
    public void InferenceRequiresFittingAndEqualityEvidence(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, static x => x.Code is nameof(DiagnosticCode.Unsupported_Kd) or nameof(DiagnosticCode.PrerequisiteUnavailable_Kd));
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 4.3.1 Places, 14.9.2 step 2, 23.1.2 (R7-I2 e1, E1-site (i); F's I2D2-49 item 5): a Dictionary literal no expected Type
    // reaches is its whole's root, so a conflict among its places' typed parts is the literal's own record, at the literal, as a join
    // root's is, with no actual or expected Type of one part; a rebind keeps it.
    [Theory]
    [InlineData("let key: i64 = 1\nlet other: u8 = 2\nlet entries = [key: true, other: false]", "[key: true, other: false]")]
    [InlineData("let entries = [1: true, 2: \"wrong\"]", "[1: true, 2: \"wrong\"]")]
    public void ARootsConflictIsTheLiteralsOwnRecord(string source, string text)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal(text, error.Text);
        Assert.False(c.Binding.Result.IsComplete);
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(error, Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("let entries: Dictionary<i32, bool> = [1: \"wrong\"]", "\"wrong\"", "string", "bool")]
    public void ConflictingEvidenceExplainsActualAndExpectedTypes(string source, string text, string actual, string expected)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal(text, error.Text);
        Assert.Contains(actual, error.Label, StringComparison.Ordinal);
        Assert.Contains(expected, error.Label, StringComparison.Ordinal);
        Assert.False(c.Binding.Result.IsComplete);
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(error, Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("let entries = [1: true, (+1): false]")]
    [InlineData("let entries = [1: [1: true], 1: [2: false]]")]
    public void InferredKeysKeepMandatoryDuplicateChecking(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.DuplicateDictionaryKey_Kd), error.Code);
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("let entries = [1: [1: true], 2: [2: false]]")]
    [InlineData("func f<K>(key: K)\n    K is Equatable\n    let entries = [key@move: 1]")]
    [InlineData("func f()\n    let entries: Dictionary<i32, bool> = [1: $abort(\"stop\"), 2: true]")]
    public void NestedAndGenericEvidenceAndNeverValuesBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmDictionaryInferenceAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("let key: u8 = 2\nlet entries = [1: [1: true], key: [2: false]]");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    [Theory]
    [InlineData("let entries = [1: true, 2: \"wrong\"]", "TypeMismatch_Kd")]
    [InlineData("let entries = [1: true, +1: false]", "DuplicateDictionaryKey_Kd")]
    public void InferenceDiagnosticsReachBothOutputAdapters(string source, string code)
    {
        var path = Path.GetFullPath("DictionaryLiteral.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(code, record.Code);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(record.Code, console.Text, StringComparison.Ordinal);
        Assert.Contains(record.Label ?? record.Message, console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        var check = new CheckOutput(CheckOutcome.Completed, false, TestPresence.No, result);
        var sent = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, true)[identity]);
        Assert.Equal(record.Display!.Range, sent.Range);
        Assert.Equal(record.Code, sent.Code);
        Assert.Contains(record.Label ?? record.Message, sent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IndependentErrorsRemainVisibleWithInvalidLiteralChildren()
    {
        var c = MinimalEmissionTest.Analyze("let entries = [missing: true, 2: false]\nlet wrong: i32 = true");
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(2, errors.Length);
        Assert.Contains(errors, static x => x.Text == "missing");
        Assert.Contains(errors, static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd) && x.Text == "true");
    }

    [Theory]
    [InlineData("i32", "1", "(+1)")]
    [InlineData("i32", "1_000", "1000")]
    [InlineData("i32", "0", "-0")]
    [InlineData("i32", "-2147483648", "(-2147483648)")]
    [InlineData("u128", "340282366920938463463374607431768211455", "340282366920938463463374607431768211455")]
    [InlineData("bool", "true", "(true)")]
    [InlineData("char", "'a'", "'\\u(61)'")]
    [InlineData("string", "\"a\"", "\"\\u(61)\"")]
    [InlineData("()", "()", "(())")]
    public void MandatoryDuplicateKeysFailBinding(string type, string first, string later)
    {
        var source = "let entries: Dictionary<" + type + ", i32> = [" + first + ": 1, " + later + ": 2]";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains("DuplicateDictionaryKey_Kd", MinimalEmissionTest.Describe(c));
        var duplicate = Assert.Single(c.Binding.Issues, issue => issue.Code == DiagnosticCode.DuplicateDictionaryKey_Kd);
        Assert.Equal(source.LastIndexOf(later, StringComparison.Ordinal), duplicate.Node.Span.Start);
    }

    [Fact]
    public void EligibleKeysAreComparedAcrossRuntimeKeysAndInUnreachableCode()
    {
        var c = MinimalEmissionTest.Analyze("func unused(key: i32)\n    if false\n        let entries: Dictionary<i32, i32> = [1: 1, key: 2, (1): 3, +1: 4]");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains("DuplicateDictionaryKey_Kd", MinimalEmissionTest.Describe(c));
        Assert.Equal(2, c.Binding.Issues.Count(issue => issue.Code == DiagnosticCode.DuplicateDictionaryKey_Kd));
    }

    [Theory]
    [InlineData("i32", "1", "2")]
    [InlineData("i32", "-1", "1")]
    [InlineData("i32", "1", "1 + 0")]
    [InlineData("i32", "1", "1@i32")]
    [InlineData("i32", "1", "+(1)")]
    [InlineData("i32", "-1", "-(1)")]
    [InlineData("f64", "1.0", "1.0")]
    [InlineData("(i32, i32)", "(1, 2)", "(1, 2)")]
    public void StaticCheckingDoesNotExpandIntoOtherExpressions(string type, string first, string later)
    {
        var c = MinimalEmissionTest.Analyze("let entries: Dictionary<" + type + ", i32> = [" + first + ": 1, " + later + ": 2]");
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void NamedKeysAndNestedLiteralsDoNotPolluteStaticChecking()
    {
        var c = MinimalEmissionTest.Analyze("let key = 1\nlet entries: Dictionary<i32, Dictionary<i32, i32>> = [key: [1: 2], key: [1: 3], 1: [1: 4]]");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.5.1, 12.4.1, 12.4.3 (PLAN G980, BU-43 C1 deleted): a Dictionary literal argument's keys and values are its parts, each
    // checked as an argument at the candidate's key or value Type, as a Tuple's or array's elements are: alone, in a Tuple or array
    // argument, empty (`[:]`, as `[]`), at a reference, beside a typed key (d2s), with a nested call, with an anonymous function at its
    // value (r3, beside its array twin r3a), and in a join with a moved Dictionary (dj2). Each failed before G980 with
    // NoApplicableOverload_Kd (alone, in a Tuple or array, with a nested call) or UnresolvedBinding_Kd (`[:]`, also at a reference;
    // r3), except d2s, r3a and dj2, which pass on dev too.
    [Theory]
    [InlineData("func takeDI(d: Dictionary<i64, i32>) -> () => ()", "takeDI([1: 2])")]
    [InlineData("func takeT(p: (Dictionary<i64, i32>, i32)) -> () => ()", "takeT(([1: 2], v))")]
    [InlineData("func takeD(d: Dictionary<i32, i32>) -> () => ()", "takeD([:])")]
    [InlineData("func kd(x: ref/Dictionary<string, i32>) -> i32 => 0", "_ = kd([:])")]
    [InlineData("func takeAD(a: Array<Dictionary<i64, i32>>) -> () => ()", "takeAD([[1: 2]])")]
    [InlineData("func fd2(d: Dictionary<i32, i32>) -> () => ()\nfunc fd2(d: Dictionary<i64, i64>) -> () => ()", "fd2([v: 2])")]
    [InlineData("func fd(x: Dictionary<string, i64>) -> () => ()", "fd([\"k\": 1])")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc takeEntry(e: (i32, Dictionary<string, i64>)) -> () => ()", "takeEntry((1, [\"a\": identity(1)]))")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc inspectWideTable(table: ref/Dictionary<string, i64>) -> () => ()", "inspectWideTable([\"a\": identity(1)])")]
    [InlineData("func takeDC(d: Dictionary<string, (i64) -> i64>) -> () => ()", "takeDC([\"k\": func (v) => v + 1])")]
    [InlineData("func takeAC(a: Array<(i64) -> i64>) -> () => ()", "takeAC([func (v) => v + 1])")]
    [InlineData("func takeDI(d: Dictionary<i64, i32>) -> () => ()", "takeDI(if c => [1: 2] else => dm@move)")]
    public void ADictionaryLiteralArgumentsKeysAndValuesAreItsParts(string declarations, string use)
        => Assert.Equal(string.Empty, ArgumentRecords(declarations, use));

    // The records of those forms and of their invalid counterparts (SPEC 10.5.1, 10.4, 23.1.2; PLAN G980): a key or value that misfits
    // every candidate (d1n, d4n, d5n, dnn; on dev too) makes the call's NoApplicableOverload_Kd; a literal whose parts fit two
    // candidates equally (d2, d2r, d3, dn, d2gl, d2j) is ambiguous at the call (Q17 class 1: dev accepted each, its Dictionary typed
    // whole at the first candidate).
    [Theory]
    [InlineData("func takeDI(d: Dictionary<i64, i32>) -> () => ()", "takeDI([1: 2.5])", "NoApplicableOverload_Kd takeDI([1: 2.5])")]
    [InlineData("func takeT(p: (Dictionary<i64, i32>, i32)) -> () => ()", "takeT(([1: 2.5], v))", "NoApplicableOverload_Kd takeT(([1: 2.5], v))")]
    [InlineData("func takeD(d: Dictionary<i32, i32>) -> () => ()", "takeD([\"a\": 1])", "NoApplicableOverload_Kd takeD([\"a\": 1])")]
    [InlineData("func takeAD(a: Array<Dictionary<i64, i32>>) -> () => ()", "takeAD([[1: 2.5]])", "NoApplicableOverload_Kd takeAD([[1: 2.5]])")]
    [InlineData("func fd2(d: Dictionary<i32, i32>) -> () => ()\nfunc fd2(d: Dictionary<i64, i64>) -> () => ()", "fd2([1: 2])", "AmbiguousBinding_Kd fd2([1: 2])")]
    [InlineData("func fd2(d: Dictionary<i64, i64>) -> () => ()\nfunc fd2(d: Dictionary<i32, i32>) -> () => ()", "fd2([1: 2])", "AmbiguousBinding_Kd fd2([1: 2])")]
    [InlineData("func fdo(p: (Dictionary<i32, i32>, i32)) -> () => ()\nfunc fdo(p: (Dictionary<i64, i64>, i32)) -> () => ()", "fdo(([1: 2], v))", "AmbiguousBinding_Kd fdo(([1: 2], v))")]
    [InlineData("func fa(a: Array<Dictionary<i32, i32>>) -> () => ()\nfunc fa(a: Array<Dictionary<i64, i64>>) -> () => ()", "fa([[1: 2]])", "AmbiguousBinding_Kd fa([[1: 2]])")]
    [InlineData("func fd2(d: Dictionary<i32, i32>) -> () => ()\nfunc fd2<K>(d: Dictionary<K, i32>) -> ()\n    K is Equatable\n    return ()", "fd2([1: 2])", "AmbiguousBinding_Kd fd2([1: 2])")]
    [InlineData("func fd2(d: Dictionary<i32, i32>) -> () => ()\nfunc fd2(d: Dictionary<i64, i64>) -> () => ()", "fd2(if c => [1: 2] else => [3: 4])", "AmbiguousBinding_Kd fd2(if c => [1: 2] else => [3: 4])")]
    public void ADictionaryLiteralArgumentsPartsGiveTheCallsRecord(string declarations, string use, string records)
        => Assert.Equal(records, ArgumentRecords(declarations, use));

    // Each record of a program calling `use` from a function with a bool `c`, an i32 `v` and a moved Dictionary `dm`: its code and the
    // text it is at, in result order.
    private static string ArgumentRecords(string declarations, string use)
    {
        var source = declarations + "\nfunc t(c: bool, v: i32, dm: Dictionary<i64, i32>)\n    " + use + "\npublic func main() => ()\n";
        return string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"));
    }
}
