// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

public class BlockSyntaxParseTest
{
    [Fact]
    public void PreservesBlockKindsScopesAndBodyForms()
    {
        var tree = ParseSuccess("""
            func process()
                unsafe
                    work()
                defer => close()
                defer => unsafe => releaseRaw(pointer)
                defer
                    defer => log("end")
                    exit
                let result = label resolve: do
                    if ready()
                        exit to resolve 1
                    exit to resolve 2
            """);
        var function = Assert.IsType<FunctionKoto>(Assert.Single(Items(tree)));
        var body = function.Body!;
        var unsafeBlock = Assert.IsType<UnsafeBlockKoto>(body.Items[0]);
        Assert.False(unsafeBlock.Body.IsExpressionBody);
        Assert.IsType<InvocationKoto>(Assert.Single(unsafeBlock.Body.Items));
        var deferred = Assert.IsType<DeferredBlockKoto>(body.Items[1]);
        Assert.True(deferred.Body.IsExpressionBody);
        Assert.Same(deferred, deferred.Body.Parent);
        Assert.Same(deferred.Body, deferred.Body.Items[0].Parent);
        var nested = Assert.IsType<DeferredBlockKoto>(body.Items[2]);
        Assert.True(Assert.IsType<UnsafeBlockKoto>(Assert.Single(nested.Body.Items)).Body.IsExpressionBody);
        var cleanup = Assert.IsType<DeferredBlockKoto>(body.Items[3]);
        Assert.IsType<ExitKoto>(cleanup.Body.Items[1]);
        var field = Assert.IsType<FieldKoto>(body.Items[4]);
        var labeled = Assert.IsType<LabeledKoto>(field.InitializerKoto);
        var labeledBody = Assert.IsType<DoKoto>(labeled.Target).Body;
        var resultExit = Assert.IsType<ExitKoto>(labeledBody.Items[1]);
        Assert.Equal("resolve", resultExit.Label);
        Assert.IsType<NumberLiteralKoto>(resultExit.Expression);
        Assert.True(KotoHelper.TransfersControl(resultExit, out var target));
        Assert.Same(labeled.Target, target);

        var text = function.ToString();
        var roundTrip = ParseSuccess(text);
        Assert.Equal(text, Assert.Single(Items(roundTrip)).ToString());
    }

    [Theory]
    [InlineData("defer => ()")]
    [InlineData("unsafe => ()")]
    [InlineData("unsafe => call(\n    1)")]
    [InlineData("defer\n    let value = 1")]
    [InlineData("defer => count += 1")]
    [InlineData("defer => defer => work()")]
    [InlineData("defer\n    let result = if ready() => 1 else => 2")]
    [InlineData("unsafe => return *pointer")]
    [InlineData("let value = unsafe => work()")]
    [InlineData("let value = unsafe\n    work()")]
    [InlineData("let value = 1 + unsafe => work()")]
    [InlineData("return unsafe => *pointer")]
    [InlineData("let open = 1\nlet from = open")]
    [InlineData("let pointer: raw/i32 = obtainPointer()")]
    [InlineData("let dictionary = [open: 1, from:2]")]
    [InlineData("call(from: work(), open: 1)")]
    public void AcceptsInlineBodiesAndContextualNames(string source)
        => ParseSuccess(source);

    [Theory]
    [InlineData("call((defer => work()))")]
    [InlineData("let value = 1 + defer => work()")]
    [InlineData("return defer => work()")]
    [InlineData("let value = defer\n    work()")]
    public void RejectsADeferInAValuePosition(string source)
        => Assert.Contains(TestDiagnostics.Of(Parse(source)), x => x.Code == nameof(DiagnosticCode.BlockStatementInExpression_Kd));

    [Theory]
    [InlineData("defer => work(); other()")]
    [InlineData("unsafe => func helper() => 1")]
    [InlineData("defer => group Example")]
    [InlineData("defer => label:\n    work()")]
    [InlineData("defer => if ready()\n    work()")]
    [InlineData("defer => ;")]
    public void RejectsInvalidInlineBodies(string source)
        => Assert.NotEmpty(TestDiagnostics.Of(Parse(source)));

    [Theory]
    [InlineData("defer => ")]
    [InlineData("unsafe => ")]
    [InlineData("label blockA: do")]
    [InlineData("if ready()")]
    [InlineData("while ready()")]
    [InlineData("loop")]
    [InlineData("for value in values")]
    [InlineData("func empty()")]
    [InlineData("defer\n    // Only a comment.")]
    [InlineData("unsafe\n    // Empty body")]
    [InlineData("if ready()\n    ()\nelse")]
    [InlineData("match value\n    0 =>")]
    [InlineData("struct Example\n    func empty()")]
    public void RejectsEmptyExecutableBodies(string source)
        => Assert.Contains(TestDiagnostics.Of(Parse(source)), x => x.Code == nameof(DiagnosticCode.MissingSyntax_Kd));

    [Theory]
    [InlineData("defer => ")]
    [InlineData("unsafe => ")]
    [InlineData("label blockA: do")]
    [InlineData("if ready()")]
    [InlineData("while ready()")]
    [InlineData("loop")]
    public void MissingBodyDoesNotConsumeFollowingStatement(string header)
    {
        var tree = Parse($"func process()\n    {header}\n    nextProcess()\n");
        Assert.Contains(TestDiagnostics.Of(tree), x => x.Code == nameof(DiagnosticCode.MissingSyntax_Kd));
        var function = Assert.IsType<FunctionKoto>(Assert.Single(Items(tree)));
        Assert.Equal(2, function.Body!.Items.Count);
        Assert.IsType<InvocationKoto>(function.Body.Items[1]);
    }

    [Theory]
    [InlineData("defer\n    #if false\n        work()")]
    [InlineData("unsafe\n    #if false\n    work()")]
    [InlineData("func process()\n    #if false\n        work()")]
    [InlineData("if ready()\n    #if false\n        work()")]
    [InlineData("defer\n    #switch\n        #case false\n            work()\n        #case _\n            ()")]
    public void ChecksSourceItemsBeforeConditionalSelection(string source)
        => ParseSuccess(source);

    [Theory]
    [InlineData("defer\n    #if false")]
    [InlineData("defer\n    #switch\n        #case true")]
    [InlineData("defer\n    #Inline")]
    [InlineData("defer\n    public")]
    [InlineData("defer\n    #if false\n        ;")]
    [InlineData("#if false\ndefer:")]
    [InlineData("#if false\n    defer\n    nextProcess()")]
    [InlineData("#if false\n    #if\n        work()")]
    [InlineData("#if false\n    if ready() => 1 else")]
    [InlineData("#if false\n    func missing()")]
    public void ExclusionDoesNotHideEmptyBodiesOrIncompleteDirectives(string source)
        => Assert.NotEmpty(TestDiagnostics.Of(Parse(source)));

    [Theory]
    [InlineData("#LibraryImport(LibraryName) func imported()")]
    [InlineData("#if false\n#LibraryImport(LibraryName) func imported()")]
    [InlineData("#if false\n    #LibraryImport(LibraryName)\n    func imported()")]
    [InlineData("#if false\n    struct Empty")]
    [InlineData("#if false\n    public struct Empty\n        // No members")]
    [InlineData("struct S\n    #if false\n        var value: i32\n            get")]
    public void EmptyBodyRulePreservesBodylessDeclarations(string source)
        => ParseSuccess(source);

    [Theory]
    [InlineData("defer => call(")]
    [InlineData("defer => let value =")]
    [InlineData("let value = defer => call()")]
    public void InvalidInlineBodyDoesNotConsumeFollowingStatement(string source)
    {
        var tree = Parse(source + "\nnextProcess()");
        Assert.NotEmpty(TestDiagnostics.Of(tree));
        Assert.Equal("nextProcess()", Items(tree)[^1].ToString());
    }

    [Fact]
    public void ParsesUnsafeFunctionModifierWithoutReservingNamesOrSemantics()
    {
        var tree = ParseSuccess("""
            unsafe func read(pointer: raw/i32) -> i32
                unsafe => return *pointer
            """);
        var function = Assert.IsType<FunctionKoto>(Assert.Single(Items(tree)));
        Assert.True(function.Modifier.HasFlag(ModifierKind.Unsafe));
        Assert.StartsWith("unsafe func", function.ToString());
        ParseSuccess(function.ToString());
    }

    [Theory]
    [InlineData("group Example\n    defer => close()")]
    [InlineData("struct Example\n    unsafe\n        work()")]
    public void StatementBlocksAreNotDeclarationContainerMembers(string source)
        => Assert.NotEmpty(TestDiagnostics.Of(Parse(source)));

    private static IReadOnlyList<Koto> Items(Kotonoha tree) => tree.GeneratedFunction!.Body!.Items;
}
