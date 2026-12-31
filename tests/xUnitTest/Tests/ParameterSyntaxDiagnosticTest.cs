// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class ParameterSyntaxDiagnosticTest(ITestOutputHelper output)
{
    private const string Main = "\npublic func main() => ()\n";

    [Theory]
    [InlineData("func f(a: i32, ! b: i32) => ()", ",", "ArgumentBoundaryComma_Kd")]
    [InlineData("func f(a: i32 !, b: i32) => ()", ",", "ArgumentBoundaryComma_Kd")]
    [InlineData("func f(a?: i32) => ()", "?", "ParameterNameMarker_Kd")]
    [InlineData("func f(! a: i32 ! b: i32) => ()", "! b", "DuplicateArgumentBoundary_Kd")]
    [InlineData("let f = func (! x: i32) => x", "!", "ArgumentBoundaryContext_Kd")]
    [InlineData("specialize func f<i32>(! x: i32) => ()", "!", "ArgumentBoundaryContext_Kd")]
    [InlineData("func f(!) => ()", ")", "EmptyNamedParameterSection_Kd")]
    [InlineData("func f(a: i32 !) => ()", ")", "EmptyNamedParameterSection_Kd")]
    public void ReportsTheInvalidPunctuation(string source, string marked, string code)
    {
        var error = Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal(code, error.Code);
        Assert.Equal(new SourceSpan(source.IndexOf(marked, StringComparison.Ordinal), 1), error.Span);
        Assert.False(string.IsNullOrWhiteSpace(error.Label));
        Assert.DoesNotContain("Unexpected token", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("func f(! a: i32) => ()")]
    [InlineData("func f(a: i32 ! b: i32,) => ()")]
    [InlineData("let f = func (x: i32) => x")]
    [InlineData("specialize func f<i32>(x: i32) => ()")]
    public void KeepsValidForms(string source) => Assert.Empty(Parse(source).Diagnostics.Finalize().Diagnostics);

    [Theory]
    [InlineData("func f(value as first: i32, value as second: i32) => ()")]
    [InlineData("func f(value as first: i32 ! value as second: i32) => ()")]
    [InlineData("func f(値 as first: i32, 値 as second: i32) => ()", "値")]
    [InlineData("struct S\n    func f(self, self as value: i32) => ()", "self")]
    [InlineData("\nfunc f(\n    value as first: i32,\n    value as second: i32\n) => ()")]
    public void DuplicateExternalNamesIdentifyBothDeclarations(string source, string name = "value")
    {
        var error = Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("DuplicateExternalParameterName_Kd", error.Code);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal($"The external parameter name '{name}' is already used in this parameter list", error.Message);
        Assert.Equal(new SourceSpan(source.LastIndexOf(name, StringComparison.Ordinal), name.Length), error.Span);
        Assert.Equal("external name is repeated", error.Label);
        var first = Assert.Single(error.Related!);
        Assert.Equal("declaration", first.Role);
        Assert.Equal("first external parameter name", first.Label);
        Assert.Equal(new SourceSpan(source.IndexOf(name, StringComparison.Ordinal), name.Length), first.Span);
    }

    [Fact]
    public void ExternalAndInternalNamesHaveSeparateUniquenessRules()
    {
        var c = MinimalEmissionTest.Analyze("func f(first as second: i32 ! second as first: i32) => ()");
        c.Binding.ReportDiagnostics();
        Assert.Empty(c.Diagnostics.Finalize().Diagnostics);
        Assert.Equal("DuplicateBinding_Kd", Assert.Single(DiagnosticCorpus.Check("func f(a as x: i32, b as x: i32) => ()" + Main).Diagnostics).Code);
    }

    [Fact]
    public void LongExternalNamesKeepBothFullLocations()
    {
        var name = new string('x', 200);
        var source = $"func f({name} as a: i32, {name} as b: i32) => ()";
        var error = Assert.Single(Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("DuplicateExternalParameterName_Kd", error.Code);
        Assert.Equal(200, error.Span!.Value.Length);
        Assert.Equal(200, Assert.Single(error.Related!).Span!.Value.Length);
        var fact = Assert.Single(error.Reason!);
        Assert.Equal("name", fact.Name);
        Assert.Contains("…", fact.Value, StringComparison.Ordinal);
        Assert.Contains("already used in this parameter list", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EachDuplicateAndIndependentBindingErrorSurvive()
    {
        const string source = "func f(value as a: i32, value as b: i32 ! value as c: i32) => ()\nlet n: i32 = true";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["DuplicateExternalParameterName_Kd", "DuplicateExternalParameterName_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        foreach (var error in result.Diagnostics.Take(2))
        {
            Assert.Equal(new SourceSpan(source.IndexOf("value", StringComparison.Ordinal), 5), Assert.Single(error.Related!).Span);
        }

        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
    }

    [Fact]
    public void CliAndLspExplainDuplicateExternalNames()
    {
        const string source = "func f(value as a: i32 ! value as b: i32) => ()";
        var path = Path.GetFullPath("parameter-duplicate.kimi");
        var c = Parse(source, path);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("DuplicateExternalParameterName_Kd", error.Code);
        var first = Assert.Single(error.Related!);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("^ " + error.Label, console.Text, StringComparison.Ordinal);
        Assert.Contains(first.Label!, console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
            if (related)
            {
                Assert.Equal(first.Range, Assert.Single(sent.RelatedInformation!).Location.Range);
            }
            else
            {
                Assert.Contains("parameter-duplicate.kimi:1:8: first external parameter name", sent.Message, StringComparison.Ordinal);
            }

            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    // SPEC 7.2.1: the former arrow is one record, and the candidate is offered only where `as` leaves a valid clause.
    [Theory]
    [InlineData("func f(by => factor: i32) -> i32 => factor", true)]
    [InlineData("func f(by=>factor: i32) -> i32 => factor", true)]
    [InlineData("func f(by\n    => factor: i32) -> i32 => factor", false)]
    [InlineData("func f(by =>\n    factor: i32) -> i32 => factor", false)]
    [InlineData("func f(x => x: i32) -> i32 => x", false)]
    [InlineData("func f(by => self: i32) -> i32 => self\nfunc g() -> i32 => f(by: 1)", false)]
    [InlineData("func f() -> i32\n    let g: (i32) -> i32 = func (x => x) => x\n    return g(1)", false)]
    [InlineData("func f() -> i32\n    let g: (i32) -> i32 = func (x => y) => y\n    return g(1)", false)]
    public void TheFormerArrowIsOneRecord(string source, bool repaired)
    {
        source += Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        AssertForm(error, SyntaxForm.NamingArrow, new(source.IndexOf("=>", source.Contains("func (", StringComparison.Ordinal) ? source.IndexOf("func (", StringComparison.Ordinal) : 0, StringComparison.Ordinal), 2));
        Assert.Equal(repaired, error.Repairs is not null);
        if (repaired)
        {
            var edited = UnnecessaryUnsafeBlockTest.Apply(source, Assert.Single(error.Repairs!).Edits);
            Assert.Contains("(by as factor: i32)", edited, StringComparison.Ordinal);
            Assert.True(DiagnosticCorpus.Check(edited).Accepted);
        }
    }

    // SPEC 23.1.2: the parameter under a former arrow is read as written, so every other failure keeps its record.
    [Theory]
    [InlineData("func f(by => factor: bool) -> i32 => factor", "TypeMismatch_Kd")]
    [InlineData("func f(by => factor: Missing) -> i32 => 0", "UnresolvedBinding_Kd")]
    [InlineData("func f(by => factor: ref{missing}/i32) -> i32 => 0", "MissingOriginBinding_Kd")]
    [InlineData("func f(by => factor: i32) -> i32 => factor\nfunc g() -> i32 => f(true)", "NoApplicableOverload_Kd")]
    [InlineData("func f(by => : i32) -> i32 => 0", "ExpectedSyntax_Kd")]
    public void TheFormerArrowHidesNoOtherFailure(string source, string other)
        => Assert.Equal(["MisplacedSyntax_Kd", other], DiagnosticCorpus.Check(source + Main).Diagnostics.Select(static x => x.Code));

    // SPEC 7.3.1: a receiver is not renamed, so a former arrow before it adds its own record to those of the plain receiver.
    [Theory]
    [InlineData("struct S\n    public func f(this => self: ref/Self) => ()\nfunc g(s: ref/S) => s.f()")]
    [InlineData("struct S\n    public func f(self => self: ref/Self) => ()\nfunc g(s: ref/S) => s.f()")]
    [InlineData("struct S\n    public func f(this => self) => ()\nfunc g(s: ref/S) => s.f()")]
    [InlineData("contract C\n    func f(this => self: ref/Self)\nstruct S\n    Self is C\n    public func f(self) => ()")]
    [InlineData("contract C\n    func f(self)\nstruct S\n    Self is C\n    public func f(this => self: ref/Self) => ()")]
    [InlineData("open struct B\n    public virtual func f(self: objref/Self) => ()\nstruct S : B\n    override func f(this => self: objref/Self) => ()")]
    [InlineData("struct S\n    public func f<T>(self, x: T) => ()\n    specialize func f<i32>(this => self: ref/Self, x: i32) => ()")]
    [InlineData("struct S\n    public init(this => self: i32) => ()", "DuplicateBinding_Kd")]
    [InlineData("struct S\n    public func f(this => self: ref/Self = 1) => ()", "MisplacedSyntax_Kd,TypeMismatch_Kd")]
    [InlineData("struct S\n    public func f(this => self: Missing) => ()", "InvalidTypeFormation_Kd,UnresolvedBinding_Kd")]
    [InlineData("struct S\n    public func f(this => self: i32) => ()", "InvalidTypeFormation_Kd")]
    [InlineData("struct S\n    public func f(this => self: ref/Self) => ()\nfunc g(s: ref/S) => S.f(this: s)", "NoApplicableOverload_Kd")]
    public void TheFormerArrowBeforeAReceiverIsOneRecord(string source, string others = "")
    {
        var plain = DiagnosticCorpus.Check(source.Replace("this => self", "self", StringComparison.Ordinal).Replace("self => self", "self", StringComparison.Ordinal) + Main);
        Assert.Equal(others, string.Join(',', plain.Diagnostics.Select(static x => x.Code)));
        var written = DiagnosticCorpus.Check(source + Main).Diagnostics;
        var arrow = Assert.Single(written, x => x.Span == new SourceSpan(source.IndexOf("=> self", StringComparison.Ordinal), 2));
        AssertForm(arrow, SyntaxForm.NamingArrow, arrow.Span!.Value);
        Assert.Null(arrow.Repairs);
        Assert.Equal(plain.Diagnostics.Select(static x => x.Code), written.Where(x => x != arrow).Select(static x => x.Code));
    }

    // SPEC 7.2.1, 7.3.1: a clause under `as` renames; a function expression has none, which stays its one record.
    [Theory]
    [InlineData("func f(x as | x: i32) => ()")]
    [InlineData("func f(x: i32 ! y as | y: i32 = 1) => ()")]
    [InlineData("struct S\n    public init(x as | x: i32) => ()")]
    [InlineData("struct S\n    public func f(self, x as | x: i32) => ()")]
    [InlineData("struct S\n    public func f(self as | self: ref/Self) => ()")]
    [InlineData("struct S\n    public func f(self as | self) => ()")]
    [InlineData("contract C\n    func f(self, x as | x: i32)")]
    [InlineData("open struct B\n    public virtual func f(self: objref/Self, x: i32) => ()\nstruct S : B\n    override func f(self: objref/Self, x as | x: i32) => ()")]
    [InlineData("func f<T>(x: T) => ()\nspecialize func f<i32>(x as | x: i32) => ()")]
    [InlineData("group N\n    #LibraryImport(\"kernel32\", \"QueryPerformanceCounter\")\n    func read(x as | x: ref/i64) -> i32")]
    [InlineData("func f() -> i32\n    let g: (i32) -> i32 = func (| x as x) => x\n    return g(1)", SyntaxForm.FunctionExpressionParameter)]
    [InlineData("func f() -> i32\n    let g: (i32) -> i32 = func (| x as y) => y\n    return g(1)", SyntaxForm.FunctionExpressionParameter)]
    public void AClauseThatRenamesNothingIsOneRecord(string marked, SyntaxForm form = SyntaxForm.NonRenamingClause)
    {
        var start = marked.IndexOf("| ", StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(marked.Remove(start, 2) + Main).Diagnostics);
        AssertForm(error, form, new(start, marked.AsSpan(start + 2).StartsWith("self") ? 4 : 1));
        Assert.Null(error.Repairs);
    }

    // SPEC 7.2.1: one `as` stands between the two Names, and nothing else does.
    [Theory]
    [InlineData("func f(x as y as z: i32) => ()", "as z", 2)]
    [InlineData("func f(a = b: i32) => ()", "= b", 1)]
    public void AClauseHasOneAs(string source, string marked, int length)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics);
        Assert.Equal("ExpectedSyntax_Kd", error.Code);
        Assert.Equal(new SourceSpan(source.IndexOf(marked, StringComparison.Ordinal), length), error.Span);
        Assert.Null(error.Repairs);
    }

    [Fact]
    public void BothCommasAndIndependentErrorsSurviveRecovery()
    {
        const string source = "func f(a: i32, !, b?: i32) => ()\nlet n = (1";
        var errors = Parse(source).Diagnostics.Finalize(rejected: true).Diagnostics;
        Assert.Equal(["ArgumentBoundaryComma_Kd", "ArgumentBoundaryComma_Kd", "ParameterNameMarker_Kd", "MissingSyntax_Kd"], errors.Select(static x => x.Code));
        Assert.Equal(source.IndexOf(','), errors[0].Span!.Value.Start);
        Assert.Equal(source.LastIndexOf(','), errors[1].Span!.Value.Start);
    }

    [Fact]
    public void ParameterRecoveryPreservesIndependentBindingErrors()
    {
        var c = MinimalEmissionTest.Analyze("func f(a?: i32) => ()\nlet n: i32 = true");
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["ParameterNameMarker_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
    }

    [Fact]
    public void CliAndLspSelectTheCommaRatherThanTheNextParameter()
    {
        const string source = "func f(a: i32 !, b: i32) => ()";
        var path = Path.GetFullPath("parameter-syntax.kimi");
        var c = Parse(source, path);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("A comma cannot appear immediately before or after an argument-name boundary", error.Message);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("^ " + error.Label, console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    private static void AssertForm(CheckDiagnostic error, SyntaxForm form, SourceSpan span)
    {
        Assert.Equal("MisplacedSyntax_Kd", error.Code);
        Assert.Equal(DiagnosticRequirement.SyntaxOf(form).Name, Assert.Single(error.Reason!, static x => x.Kind == DiagnosticValueKind.Requirement).Value);
        Assert.Equal(span, error.Span);
    }

    private static Compilation Parse(string source, string path = "parameter-syntax.kimi")
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.AddSource(new SourceDocument(path, source));
        return c;
    }
}
