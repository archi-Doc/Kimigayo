// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class CoreCatalogTest
{
    // PLAN G949 Stage 2 U3 (changed by decision, X8): compilations made at once read the process's one frozen library for their
    // target, so its identities are the same objects in each. Stage 1's row (ConcurrentCompilationsKeepSeparateLibraryState) gave each
    // compilation a library of its own.
    [Fact]
    public void ConcurrentCompilationsShareTheFrozenLibraryState()
    {
        var libraries = new KimiLibrary[16];
        Parallel.For(0, libraries.Length, i =>
        {
            var c = Compilation.CreateForTest();
            libraries[i] = c.Library;
            Assert.True(c.Bind().IsComplete);
        });
        for (var i = 1; i < libraries.Length; i++)
        {
            Assert.Same(libraries[0].Option, libraries[i].Option);
            Assert.Same(libraries[0].Option.Declaration, libraries[i].Option.Declaration);
        }
    }

    // R8-G1: the library's table is numbered LibraryModule at its creation, so its sources parse under the mark (SPEC 6.7); a source
    // module's table never reads as the library's, before or after Binding numbers it.
    [Fact]
    public void TheLibraryTableIsMarkedBeforeTheFirstBind()
    {
        var c = Compilation.CreateForTest();
        Assert.Equal(SyntaxTable.LibraryModule, c.Library.Kotonoha.Syntax.Module);
        Assert.True(c.Library.Kotonoha.Syntax.IsLibrary);
        Assert.False(c.Kotonoha.Syntax.IsLibrary);
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Library.Kotonoha.Syntax.IsLibrary);
        Assert.False(c.Kotonoha.Syntax.IsLibrary);
    }

    // PLAN G949 Stage 2 U3 (changed by decision, X8): the embedded sources keep their file locations, and two compilations read the one
    // frozen library, so its symbols, declarations and documents are the same objects. Stage 1's row
    // (EmbeddedSourcesKeepFileLocationsAndShareOnlyText) parsed them per compilation and shared only the text.
    [Fact]
    public void EmbeddedSourcesKeepFileLocationsAndAreShared()
    {
        var first = Compilation.CreateForTest();
        var second = Compilation.CreateForTest();
        foreach (var id in new[] { KimiDeclarationId.Copy, KimiDeclarationId.Option, KimiDeclarationId.Iterator, KimiDeclarationId.Slice, KimiDeclarationId.MakeObj, KimiDeclarationId.WriteLine })
        {
            var a = first.Library.GetSymbol(id)!;
            var b = second.Library.GetSymbol(id)!;
            var source = a.Declaration.CodeContext.SourceDocument!;
            Assert.StartsWith("compiler://Kimi/" + Compilation.CurrentLanguageVersion + "/", source.Path);
            Assert.EndsWith(".kimi", source.Path);
            Assert.Same(a, b);
            Assert.Same(a.Declaration, b.Declaration);
            Assert.Same(source, b.Declaration.CodeContext.SourceDocument);
        }

        Assert.True(first.Bind().IsComplete);
        Assert.True(second.Bind().IsComplete);
    }

    [Fact]
    public void DeclarationOrderDoesNotChangeRecognizedIdentities()
    {
        var c = Compilation.CreateForTest();
        BindingSymbol? writeLine = null;
        CompilationTestHelper.UseEditedLibrary(c, x =>
        {
            writeLine = x.WriteLine;
            Assert.IsType<List<DeclarationContainerKoto>>(x.Kotonoha.RootKoto.NestedContainers).Reverse();
            Assert.IsType<List<Koto>>(((DeclarationContainerKoto)writeLine.Declaration.Parent!).Members).Reverse(); // Kimi.Console
        });
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "Console.writeLine(\"x\")");
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        Assert.Same(writeLine, c.Library.WriteLine);
    }

    [Fact]
    public void OrdinaryLibraryHelpersUseTheNormalBindingPipeline()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        CompilationTestHelper.UseEditedLibrary(c, static x =>
        {
            x.Kotonoha.CreateCodeContext().Parse(
                x.Kotonoha.RootKoto,
                "public struct Extra\n    public func read(self: ref/Self) -> i32 => 42\npublic group Helpers\n    public func helper() -> i32 => Extra.init().read()");
            x.Kotonoha.CreateCodeContext().Parse(
                (StructKoto)x.Slice.Declaration,
                "public func extra(self: Self) -> isize => self.length");
            x.Kotonoha.CreateCodeContext().Parse(
                (EnumKoto)x.Option.Declaration,
                "public func extra(self: ref/Self) -> i32 => 42");
        });
        c.Kotonoha.CreateCodeContext().Parse(
            c.Kotonoha.RootKoto,
            "let value = Kimi.Helpers.helper()\nlet a: [1 of i32] = [42]\nlet count = a[..].extra()");
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, string.Join('\n', c.Problems));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void OwnershipAvailabilityIsTrackedPerDeclaration()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Bind().IsComplete);
        foreach (var id in new[] { KimiDeclarationId.MakeObj, KimiDeclarationId.MakeRc, KimiDeclarationId.MakeArc, KimiDeclarationId.Clone })
        {
            Assert.NotNull(c.Library.GetSymbol(id));
        }

        Assert.Equal(BindingState.Resolved, c.Library.GetSymbol(KimiDeclarationId.Weak)?.Declaration.StateOf(c)); // SPEC 22.1: declared `#Unsupported`.
    }

    [Fact]
    public void CompilerImplementedSignaturesHaveNoSourceBodyErrors()
    {
        var c = Compilation.CreateForTest();
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Library.Kotonoha));
        Assert.True(c.Bind().IsComplete);
        foreach (var symbol in new[] { c.Library.GetSymbol(KimiDeclarationId.MakeObj)!, c.Library.GetSymbol(KimiDeclarationId.Clone)! })
        {
            var declaration = Assert.IsType<FunctionKoto>(symbol.Declaration);
            Assert.Null(declaration.Body);
            Assert.Null(declaration.ExpressionBody);
        }

        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "func missing() -> ()");
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == nameof(DiagnosticCode.MissingSyntax_Kd));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindingReusesLibraryStorage()
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "Console.writeLine(\"x\")");
        Assert.True(c.Bind().IsComplete);
        var copy = c.Library.Copy;
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        Assert.Same(copy, c.Library.Copy);
    }

    // SPEC 13.6.2, 13.6.3, 15.7: only the `@` operations reach their Library functions. One record says so, at the Name that finds nothing or
    // no declaration that the program may use.
    [Theory]
    [InlineData("let h = makeObj(1)", "UnresolvedBinding_Kd: makeObj")]
    [InlineData("let h = Kimi.makeObj(1)", "UnresolvedBinding_Kd: Kimi.makeObj")]
    [InlineData("let w = Kimi.downgrade(1@rc)", "UnresolvedBinding_Kd: Kimi.downgrade")]
    [InlineData("var x = 1\nlet y = Kimi.Intrinsics.exchange(x@uniq, with: 2)", "UnresolvedBinding_Kd: Kimi.Intrinsics.exchange")]
    [InlineData("var x = 1\nlet y = Kimi.Operations.exchange(x@uniq, 2)", "InaccessibleBinding_Kd: Kimi.Operations")]
    [InlineData("let h = Kimi.Operations.makeObj(1)", "InaccessibleBinding_Kd: Kimi.Operations")]
    [InlineData("alias Kimi.Operations\nlet h = makeObj(1)", "InaccessibleBinding_Kd: Kimi.Operations")]
    public void NoNameReachesAnOperation(string source, string record)
    {
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(source)));
        Assert.Equal(record, $"{error.Code}: {source.Substring(error.Span.Start, error.Span.Length)}");
    }
}
