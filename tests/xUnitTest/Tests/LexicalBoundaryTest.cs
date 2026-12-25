// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

public class LexicalBoundaryTest(ITestOutputHelper output)
{
    [Theory]
    [InlineData("0abc")]
    [InlineData("0_")]
    [InlineData("1_2")]
    [InlineData("0xFF")]
    [InlineData("1e2")]
    [InlineData("123日本語")]
    public void TupleIndexNameContinuationsFormOneMalformedNumber(string index)
    {
        var source = "let t = (1, 2)\nlet n = t." + index;
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.InvalidNumericLiteral_Kd), error.Code);
        Assert.Equal(index, error.Text);
        Assert.Equal(new SourceSpan(source.Length - index.Length, index.Length), error.Span);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("t.0.1")]
    [InlineData("t. 0. 1")]
    [InlineData("t./* index */0.1")]
    public void TupleIndicesKeepTheirDecimalBoundaries(string expression)
        => ScalarEmissionTest.EmitFixture("TupleIndexBoundary" + expression.Length, "let t = ((2, 3), 4)\nrequire " + expression + " == 3 and 0.1 < 1.0 else => $abort(\"index\")", string.Empty);

    // SPEC F.2.1: a closer takes the first '>' of its token, and the source after it is lexed again by the longest spelling.
    [Theory]
    [InlineData(">", "")]
    [InlineData(">=", "=")]
    [InlineData(">==", "==")]
    [InlineData(">=>", "=>")]
    [InlineData(">>", ">", "")]
    [InlineData(">>=", ">=", "=")]
    [InlineData(">>==", ">=", "==")]
    [InlineData(">>=>", ">=", "=>")]
    [InlineData(">>>", ">>", ">", "")]
    [InlineData(">>>=", ">>=", ">=", "=")]
    [InlineData(">>>=>", ">>=", ">=", "=>")]
    [InlineData("> =", "=")]
    [InlineData(">= =", "=")]
    public void AGenericCloserLexesTheRestAgain(string text, params string[] rests)
    {
        var c = Compilation.CreateForTest();
        var source = new SourceDocument("boundary.kimi", text);
        var context = new CodeContext(c.Kotonoha, sourceDocument: source);
        var tokenizer = new Tokenizer(context.DiagnosticCollection, source);
        try
        {
            tokenizer.ReadAll();
            var tokens = tokenizer.Tokens.ToArray();
            var reader = new TokenReader(context, ref tokenizer);
            for (var i = 0; i < rests.Length; i++)
            {
                Assert.True(reader.TryConsumeTypeClose(out var closer));
                Assert.Equal(new SourceSpan(i, 1), closer);
                Assert.Equal(rests[i], reader.CanRead ? text.Substring(reader.CurrentTokenRange.Start, reader.CurrentTokenRange.Length) : string.Empty);
                Assert.Equal(rests[i], reader.CanRead ? reader.CurrentTokenKind.ToText() : string.Empty);
            }

            Assert.Equal(tokens, tokenizer.Tokens.ToArray()); // The shared tokens stay as they were read.
        }
        finally
        {
            tokenizer.Dispose();
        }
    }

    [Theory]
    [InlineData("let a: Array<i32> = []")]
    [InlineData("let a: Array<i32>= []")]
    [InlineData("let a: Array<Array<i32>>= []")]
    [InlineData("let a: Array<Array<Array<i32>>>= []")]
    [InlineData("let a: Array<[(1 + 2) of i32]>= []")]
    [InlineData("let a: Dictionary<\n    ref/::Kimi.Option<S.(C<i32>).A?>,\n    [2 of [2 of (ref/i32 during static, u8)]]>= [:]")]
    [InlineData("let a: Dictionary<\n    i32,\n    [2 of (i32) -> ref/i32]\n>= [:]")]
    [InlineData("func f<T>(a: Option<T>= .None) -> Option<T>=> .None")]
    [InlineData("func f<T>() -> Option<Option<T>>=> .None")]
    [InlineData("struct S {o}\n    let x: ref/i32 during o\nfunc f(x: ref/i32) -> Option<S{x}>=> .None")]
    [InlineData("let a = f<i32>>= 4")]
    [InlineData("let a = x@wrap<i8>==y")]
    [InlineData("let a = x@wrap<i8>>>1")]
    [InlineData("let a = if o is Box<i32>=> 1 else => 2")]
    public void EveryCloserSpellingClosesAGenericList(string source)
        => Assert.Contains(KotoTree.Walk(ParseSuccess(source).RootKoto), static x => x is GenericsKoto);

    // SPEC F.9.3: a '<' without a TypeArguments after it compares, and so does the '>=' that follows.
    [Theory]
    [InlineData("let a = value >= 4\nlet b = value >> 2\nvalue >>= 1")]
    [InlineData("let a = i<n and c>=d")]
    [InlineData("let a = i<n or c>=d")]
    [InlineData("let a = (i<n)==(c>=d)")]
    [InlineData("let a = two(i < n, c>=d)")]
    [InlineData("let a = two(x: i<n, y: c>=d)")]
    [InlineData("let a = two(i<a[0], c>=d)")]
    [InlineData("let a = two(i<f(1), c>=d)")]
    [InlineData("let a = two(i<length(1), c>=d)")]
    [InlineData("let a = two(i<p.0, c>=d)")]
    [InlineData("let a = two(i<1.5, c>=d)")]
    [InlineData("let a = two(i<1e5, c>=d)")]
    [InlineData("let a = two(i<4/2, c>=d)")]
    [InlineData("let a = two(i<n/2, c>=d)")]
    [InlineData("let a = two(i<p.x/n, c>=d)")]
    [InlineData("let a = two(i<(p).x, c>=d)")]
    [InlineData("let a = two(i<[1, 2].length, c>=d)")]
    [InlineData("let a = two(i<n + 1, c>=d)")]
    [InlineData("let a = two(i<-1, c>=d)")]
    [InlineData("let a = two(i<n@i64, c>=d)")]
    [InlineData("let a = two(i<.Low, c>=d)")]
    [InlineData("while i<n\n    if c>=d => i += 1")]
    public void AComparisonIsNoGenericCloser(string source)
        => Assert.DoesNotContain(KotoTree.Walk(ParseSuccess(source).RootKoto), static x => x is GenericsKoto);

    // SPEC F.9.3: the tokens `<n, c>` form TypeArguments, and the '=' after them cannot begin an expression.
    [Fact]
    public void AnAmbiguousListIsReadAsTypeArguments()
        => Assert.Contains(KotoTree.Walk(Parse("let a = two(i<n, c>=d)").RootKoto), static x => x is GenericsKoto);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void NumericBoundariesReuseLexicalStorage()
    {
        var c = Compilation.CreateForTest();
        var diagnostics = c.Diagnostics.GetOrAddCollection("boundaries");
        var source = new SourceDocument("boundary.kimi", "let t = ((2, 3), 4)\nlet n = t.0.1\nlet a: Array<Array<i32>>= []\nlet c = n >= 0.1");
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            var tokenizer = new Tokenizer(diagnostics, source);
            try
            {
                tokenizer.ReadAll();
            }
            finally
            {
                tokenizer.Dispose();
            }
        }));
        Assert.Empty(TestDiagnostics.Of(c));
    }

    [Fact]
    public void TupleIndexFailureKeepsItsRangeAndIndependentErrorsInAdapters()
    {
        const string Source = "let t = (1, 2)\nlet n = t.0abc\nlet wrong: i32 = true";
        var path = Path.GetFullPath("boundary.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["InvalidNumericLiteral_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.Equal(new SourceRange(new(1, 10), new(1, 14)), result.Diagnostics[0].Display!.Range);
        Assert.Equal(DiagnosticCategory.Language, result.Diagnostics[0].Category);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("boundary.kimi:2:11", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Select(static x => x.Display!.Range!.Value), sent.Select(static x => x.Range));
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }
}
