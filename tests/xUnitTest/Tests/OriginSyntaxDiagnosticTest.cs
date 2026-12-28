// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed partial class OriginSyntaxDiagnosticTest(ITestOutputHelper output)
{
    [Fact]
    public void BracesRecoveryKeepsIndependentProblems()
    {
        const string source = "func f(x: (ref/i32){}, y: ref{a, b}/i32, z: ref/i32 during b?) => ()\nlet n = (1";
        var errors = Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics;
        Assert.Equal(["OriginBracesTarget_Kd", "ExpectedSyntax_Kd", "DuplicateBorrowOrigin_Kd", "ExpectedSyntax_Kd", "MissingSyntax_Kd"], errors.Select(static x => x.Code));
    }

    [Fact]
    public void BracesRecoveryKeepsIndependentBindingErrors()
    {
        const string source = "func f(x: ref{a, b}/i32) => ()\nlet n: i32 = true";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["MissingOriginBinding_Kd", "DuplicateBorrowOrigin_Kd", "MissingOriginBinding_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
    }

    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a b\n    ()", "b\n", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a > b\n    ()", "> b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a = b\n    ()", "= b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a != b\n    ()", "!= b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a == b\n    ()", "== b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a < b\n    ()", "< b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a <= b\n    ()", "<= b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a >= b\n    ()", ">= b", "OriginRelationOperator_Kd")]
    [InlineData("func f(x: ref/i32)\n    var pending: ref/i32\n        let y = 1", "let y", "MisplacedSyntax_Kd")]
    [InlineData("contract C\n    associate Item{origin a}\n        let y = 1", "let y", "AttachedOriginRelation_Kd")]
    [InlineData("func f(x: (ref/i32)?{a}) => ()", "{", "ExpectedSyntax_Kd")]
    public void ExplainsOriginGrammarWithoutDelimiterCascades(string source, string marked, string code)
    {
        var error = Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal(code, error.Code);
        Assert.Equal(source.IndexOf(marked, StringComparison.Ordinal), error.Span!.Value.Start);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.False(string.IsNullOrWhiteSpace(error.Label));
        Assert.DoesNotContain("Unexpected token", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a outlives b\n    origin b outlives a\n    ()")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a outlives b\n    ()")]
    [InlineData("struct S {origin a, origin b}\n    origin a outlives b")]
    [InlineData("func f<T, U>(x: T)\n    T is ref{a}/U and Copy\n    ()")]
    public void PreservesRelationAndRequirementGrammar(string source)
        => Assert.Empty(Parse(source).Diagnostics.Finalize().Diagnostics);

    [Fact]
    public void BindingKeepsTheFirstAnnotationAndIndependentTypeFailure()
    {
        const string source = "func f(x: ref{origin a}{b}/i32) -> ref{a}/i32 => x\nlet n: i32 = true";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["DuplicateBorrowOrigin_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
    }

    [Theory]
    [InlineData("func f(x: (ref/i32){a}) => ()", "Origin braces must attach directly to a Semantics word or a named Type", "this Type form cannot carry Origin braces")]
    [InlineData("func f(x: objref/Animal) -> bool => x is Slot<raw{static}/i32>", "Unexpected Origin annotation in a runtime Type-test target", "not permitted here")]
    public void CliAndLspExplainAnnotationOrder(string source, string message, string label)
    {
        var path = Path.GetFullPath("origin-syntax.kimi");
        var c = Parse(source, path);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(message, error.Message);
        Assert.Equal(label, error.Label);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("^ " + label, console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Equal(error.Code, sent.Code);
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Theory]
    [InlineData("Slot<ref{static}/i32>", "ref{static}/i32")]
    [InlineData("Slot<raw{static}/i32>", "raw{static}/i32")]
    [InlineData("Slot<Slot<ref{static}/i32>>", "ref{static}/i32")]
    [InlineData("Slot<(i32, ref{static}/i32)>", "ref{static}/i32")]
    [InlineData("Slot<[2 of ref{static}/i32]>", "ref{static}/i32")]
    [InlineData("Slot<(ref{static}/i32) -> i32>", "ref{static}/i32")]
    [InlineData("Slot<() -> ref{static}/i32>", "ref{static}/i32")]
    [InlineData("Slot<View{static}>", "View{static}")]
    [InlineData("Slot<S.Item{static}>", "S.Item{static}")]
    public void RuntimeTypeTargetsRejectWrittenOriginsAtEveryDepth(string target, string marked)
    {
        var source = "func f(x: objref/Animal) -> bool => x is not " + target;
        var error = Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("MisplacedSyntax_Kd", error.Code);
        Assert.Equal("Unexpected Origin annotation in a runtime Type-test target", error.Message);
        Assert.Equal("not permitted here", error.Label);
        Assert.Equal(new SourceSpan(source.IndexOf(marked, StringComparison.Ordinal), marked.Length), error.Span);
    }

    private static Compilation Parse(string source, string path = "origin-syntax.kimi")
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.AddSource(new SourceDocument(path, source));
        return c;
    }
}
