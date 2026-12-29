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
        BindingSymbol? makeObj = null;
        CompilationTestHelper.UseEditedLibrary(c, x =>
        {
            makeObj = x.MakeObj;
            Assert.IsType<List<DeclarationContainerKoto>>(x.Kotonoha.RootKoto.NestedContainers).Reverse();
            Assert.IsType<List<Koto>>(((DeclarationContainerKoto)makeObj.Declaration.Parent!).Members).Reverse(); // Kimi.Intrinsics
        });
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "let value = Kimi.Intrinsics.makeObj(42)");
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        Assert.Same(makeObj, c.Library.MakeObj);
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
        foreach (var symbol in new[] { c.Library.MakeObj, c.Library.GetSymbol(KimiDeclarationId.Clone)! })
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

    [Theory]
    [InlineData("", "Kimi.Intrinsics.")]
    [InlineData("", "::Kimi.Intrinsics.")]
    [InlineData("", "Intrinsics.")]
    [InlineData("alias Memory => Kimi.Intrinsics\n", "Memory.")]
    [InlineData("alias Kimi.Intrinsics\n", "")]
    [InlineData("let Intrinsics = 0\n", "::Kimi.Intrinsics.")]
    public void OwnershipOperationsKeepIdentityThroughQualifiedAndAliasLookup(string prefix, string qualifier)
    {
        var c = Compilation.CreateForTest();
        var source = prefix + "var x: i32 = 1\nvar y: i32 = 2\n" +
            qualifier + "exchange(x@uniq, with: 4)\n" + qualifier + "swap(x@uniq, y@uniq)\n" + qualifier + "makeObj(5)";
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        var expected = new[] { c.Library.Exchange, c.Library.Swap, c.Library.MakeObj };
        for (var iteration = 0; iteration < 3; iteration++)
        {
            Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
            var calls = c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<InvocationKoto>().ToArray();
            Assert.Equal(expected.Length, calls.Length);
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.Same(expected[i], calls[i].CallOf()!.Target);
                Assert.Equal("Intrinsics", Assert.IsType<GroupKoto>(expected[i].Declaration.Parent).Name);
            }
        }
    }

    [Theory]
    [InlineData("Kimi.exchange(x, with: 2)")]
    [InlineData("Kimi.swap(x, y)")]
    [InlineData("Kimi.makeObj(1)")]
    [InlineData("exchange(x, with: 2)")]
    [InlineData("swap(x, y)")]
    [InlineData("makeObj(1)")]
    public void DefaultAliasDoesNotExposeOwnershipFunctionsAtTheRoot(string expression)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "var x: i32 = 1\nvar y: i32 = 2\n" + expression);
        Assert.False(c.Bind().IsComplete);
    }

    // SPEC 15.7: `P = v` is the one form that replaces a value in place, so the library declares no function for it.
    [Theory]
    [InlineData("Kimi.Intrinsics.replace(x@uniq, with: 2)")]
    [InlineData("let f = Kimi.Intrinsics.replace<i32>")]
    public void NoLibraryFunctionReplacesAValueInPlace(string statement)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "var x: i32 = 1\n" + statement);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.UnresolvedBinding_Kd, Assert.Single(c.Binding.Issues).Code);
    }
}
