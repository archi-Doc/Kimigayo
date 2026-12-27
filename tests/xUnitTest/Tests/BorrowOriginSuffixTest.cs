// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

public partial class BorrowOriginSuffixTest
{
    [Theory]
    [InlineData("objuniq{a}/T")]
    [InlineData("ref{origin a}/T??")]
    [InlineData("ref{origin a}/(T?)")]
    [InlineData("ref{origin a}/uniq{origin b}/T?")]
    [InlineData("raw{a}/T")]
    [InlineData("raw{a}/ref/T")]
    [InlineData("ref{origin a}/((T) -> U)")]
    [InlineData("(T) -> ref{b}/U?")]
    [InlineData("ref{origin during}/T")]
    [InlineData("ref{origin from}/T")]
    [InlineData("Kimi.Text.Utf8Slice{value.source}")]
    public void AttachmentSurvivesWritingAndReload(string type)
    {
        var tree = ParseTestHelper.ParseSuccess($"func f(x: {type}) => ()");
        var parameter = Assert.Single(Assert.Single(ParseTestHelper.GetChildren(tree.RootKoto).OfType<FunctionKoto>()).Parameters).Type;
        Assert.Equal(type, parameter.ToString());
        ParseTestHelper.AssertValid(ParseTestHelper.Parse($"func f(x: {parameter}) => ()"));
        var restored = TinyhandSerializer.Deserialize<Kotonoha>(TinyhandSerializer.Serialize(tree));
        Assert.NotNull(restored);
        restored.OnDeserialized(Compilation.CreateForTest());
        ParseTestHelper.AssertValid(restored);
    }

    [Theory]
    [InlineData("ref{(a, b)}/T")]
    [InlineData("ref{a.b.c}/T")]
    [InlineData("ref{t.0}/T")]
    [InlineData("ref/T from a")]
    public void RejectsInvalidAnnotations(string type)
        => Assert.NotEmpty(TestDiagnostics.Of(ParseTestHelper.Parse($"func f(x: {type}) => ()")));

    [Theory]
    [InlineData("x@(ref{a}/T?)", true)]
    [InlineData("x@ref{a}/T?", true)]
    [InlineData("x@Option<ref{a}/T>", true)]
    [InlineData("x@(ref{value.source}/T?).count", true)]
    [InlineData("x@ref/T? during a", false)]
    [InlineData("x@ref during a", false)]
    [InlineData("x@ref{a}/T", false)]
    [InlineData("x@raw{a}/T", false)]
    [InlineData("x@raw{a}/ref/T", false)]
    [InlineData("x@ref{a}/raw/T", false)]
    [InlineData("x@(raw/ref{a}/T)", false)]
    [InlineData("x@raw/T during a", false)]
    [InlineData("x@s{a}/T", false)]
    public void AdaptationBoundariesAreSyntactic(string expression, bool valid)
    {
        var diagnostics = TestDiagnostics.Of(ParseTestHelper.Parse("let result = " + expression));
        Assert.True(valid == (diagnostics.Length == 0), string.Join("\n", diagnostics.Select(x => x.Message)));
    }

    [Theory]
    [InlineData("View<T>{v}")]
    [InlineData("Outer.View{v}")]
    [InlineData("Outer{v}.View")]
    public void CompletedBracesLeaveTheSlashAsDivision(string target)
    {
        var tree = ParseTestHelper.ParseSuccess($"let result = x@{target} / y");
        var declaration = Assert.IsType<FieldKoto>(Assert.Single(tree.GeneratedFunction!.Body!.Items));
        var division = ParseTestHelper.Binary(KotoKind.Slash, declaration.InitializerKoto);
        var adaptation = Assert.IsType<ConversionKoto>(division.Left);
        Assert.Equal(target, adaptation.Right.ToString());
        Assert.Equal("y", division.Right.ToString());
    }

    [Fact]
    public void OptionalKeepsOuterTargetAndContainedSourceRanges()
    {
        const string Source = "func f(x: ref{a}/(uniq{b}/T)??) => ()";
        var function = ParseTestHelper.ParseSingleFunction(Source);
        var optional = Assert.IsType<OptionalTypeKoto>(function.Parameters[0].Type);
        var second = Assert.IsType<OptionalTypeKoto>(optional.Type);
        var outer = Assert.IsType<TypeSemanticsKoto>(second.Type);
        var inner = Assert.IsType<TypeSemanticsKoto>(Assert.IsType<ParenthesizedTypeKoto>(outer.Type).Type);
        Assert.Equal("a", outer.OriginName);
        Assert.Equal("b", inner.OriginName);
        Assert.Equal("{a}", Source[outer.BorrowOriginSpan.Start..outer.BorrowOriginSpan.End]);
        Assert.True(outer.Span.End <= second.Span.End && second.Span.End <= optional.Span.End);
        Assert.True(outer.OriginExpression!.Span.End <= outer.Span.End);
        Assert.Equal("ref{a}/(uniq{b}/T)??", optional.ToString());
    }

    [Theory]
    [InlineData("func during(from: i32) -> i32 => from\nlet value = during(1)")]
    [InlineData("func f<T>(x: ref/T)\n    -> ref{x}/T\n    return x")]
    [InlineData("func f<T>(x: ref/T)\n    -> (ref{x}\n        /T)\n    return x")]
    [InlineData("func f(x: ref{origin a}/i32, cb: ref/((ref{a}/i32) -> ref{a}/i32)) -> ref{cb}/((ref{a}/i32) -> ref{a}/i32) => cb@follow@ref/((ref{a}/i32) -> ref{a}/i32)")]
    public void ContextualNamesAndExistingContinuationBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
    }

    [Theory]
    [InlineData("func f(x: i32) -> ref{x}/i32 => x@ref", null)]
    [InlineData("func f<s/T>(x: s/T)\n    s is ref\n    let y = x@s{a}/T", null)]
    [InlineData("func f(x: i32) => x@ref{a}/i32", null)]
    [InlineData("func f<T>(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    T is ref{a}/i32 and b\n    ()", null)]
    [InlineData("struct View {origin source}\n    let item: ref{source}/i32\nfunc f<T>(x: ref{origin a}/i32, view: View)\n    T is ref{a}/i32 and v.source\n    ()", null)]
    [InlineData("func f(x: ref{origin a}/i32?) -> ref/i32\n    return match x\n        .Some(let value) => value@follow\n        .None => $abort(\"empty\")", null)] // R7-O1 H: A5's record has no OmittedResultNote (Binding's, a named text move).
    [InlineData("struct V {origin source}\n    let value: ref{source}/i32\nfunc f(view: V, x: ref{view.source}/i32?) -> ref/i32\n    return match x\n        .Some(let value) => value@follow\n        .None => $abort(\"empty\")", null)]
    public void InvalidUsesKeepTheirFailure(string source, string? note)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        var failures = c.Binding.Issues.ToArray();
        var messages = CompilationTestHelper.PublishedErrors(c).Select(x => x.Explanation).ToArray();
        Assert.True(note is null || messages.Any(x => x.Contains(note, StringComparison.Ordinal)), string.Join("\n", messages));
        Assert.Equal(failures, c.Binding.Issues);
    }

    [Fact]
    public void StaticResultAndOrdinaryContextualNamesHaveNoWarnings()
    {
        const string Source = "func during(from: i32) -> i32 => from\nfunc f(x: ref{origin a}/i32?, y: ref{static}/i32) -> ref/i32 => y\nfunc use()\n    during(1)\n    let from = during(2)";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        c.Binding.ReportDiagnostics();
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
    }

    [Fact]
    public void RepeatedSuffixRecoveryRetainsTheFirstOriginAndNextDeclaration()
    {
        var tree = ParseTestHelper.Parse("func f(x: ref{first}" + string.Concat(Enumerable.Repeat("{ignored}", 256)) + "/i32) => ()\nfunc after() => ()");
        var functions = ParseTestHelper.GetChildren(tree.RootKoto).OfType<FunctionKoto>().ToArray();
        Assert.Equal(2, functions.Length);
        Assert.Equal("first", Assert.IsType<TypeSemanticsKoto>(functions[0].Parameters[0].Type).OriginName);
        Assert.NotEmpty(TestDiagnostics.Of(tree));
    }

    [Fact]
    public void ATypeNamedLikeSemanticsKeepsItsBraces()
    {
        // SPEC F.5: without a `/` behind them, braces belong to the Type of that name.
        const string Source = "struct ref {origin source}\n    let item: ref{source}/i32\npublic func main() => ()\nfunc f(x: ref{origin input}, other: ref/i32) -> ";
        Assert.Empty(ContextualCaptureTest.PublishedRecords(Source + "ref{input} => x@move\n"));
        Assert.Equal("UnprovenOriginRelation_Kd", Assert.Single(ContextualCaptureTest.PublishedRecords(Source + "ref{other} => x@move\n")).Code);
    }
}
