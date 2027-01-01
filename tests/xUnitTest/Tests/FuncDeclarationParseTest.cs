// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

public class FuncDeclarationParseTest
{
    [Theory]
    [InlineData("func Method2() ->")]
    [InlineData("func Method2() ->\n    return\nfunc Next() => 1")]
    [InlineData("func Method2() -> => 1\nfunc Next() => 2")]
    [InlineData("public group Helper\n    func Method2() ->\n        #if os==\"linux\"\n        // block\n            var i = if (x == true) => 1 else => 0\n        var i2 = if (x == true) => 1\n        else => 3")]
    public void ReportsMissingReturnTypeAtArrow(string source)
    {
        var compilation = Compilation.CreateForTest();
        Assert.True(compilation.Prepare("x86_64-pc-windows-msvc"));
        var kotonoha = compilation.Kotonoha;
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, source);

        var diagnostic = Assert.Single(TestDiagnostics.Of(kotonoha));
        Assert.Equal(nameof(DiagnosticCode.MissingReturnType_Kd), diagnostic.Code);
        Assert.Equal(source.IndexOf("->", StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal(2, diagnostic.Span.Length);
        Assert.Contains("remove '->'", diagnostic.Message);
        if (source.Contains("func Next", StringComparison.Ordinal))
        {
            var body = Assert.IsType<CodeBlockKoto>(kotonoha.GeneratedFunction?.Body);
            Assert.Contains(body.Items, x => x is FunctionKoto function && function.Name == "Next");
        }
    }

    [Fact]
    public void ParsesCompleteFunctionDeclaration()
    {
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        var context = kotonoha.CreateCodeContext();

        var source = """
            group Functions
                private func find<s/T, T2>(
                    value: T = fallback,
                    owned: owner/T,
                    sharedValue: ref/T,
                    exclusiveValue: uniq/T,
                    object: obj/T,
                    sharedObject: rc/T,
                    atomicObject: arc/T,
                    sharedObjectBorrow: objref/T,
                    exclusiveObjectBorrow: objuniq/T,
                    raw: raw/T !
                    in as collection: Collection<s/T>,
                    using as comparer: (s/T, T2) -> ref/Bool
                    ) -> owner/i32
                    return 0

                public func Main() -> ()
                    return
            """;
        context.Parse(kotonoha.RootKoto, source);

        var diagnostics = TestDiagnostics.Of(kotonoha);
        Assert.True(
            diagnostics.Length == 0,
            string.Join(Environment.NewLine, diagnostics.Select(x => $"{x.Span}: {x.Message}")));

        var builder = default(IndentedStringBuilder);
        try
        {
            kotonoha.RootKoto.UnparseAll(ref builder);
            var text = builder.ToString();
            Assert.Contains(
                "private func find<s/T, T2>(value: T = fallback, owned: owner/T, sharedValue: ref/T, exclusiveValue: uniq/T, object: obj/T, sharedObject: rc/T, atomicObject: arc/T, sharedObjectBorrow: objref/T, exclusiveObjectBorrow: objuniq/T, raw: raw/T ! in as collection: Collection<s/T>, using as comparer: (s/T, T2) -> ref/Bool) -> owner/i32",
                text);
            Assert.Contains("public func Main() -> ()", text);
        }
        finally
        {
            builder.Dispose();
        }
    }

    // SPEC 8.2.1, F.5: a slot's requirement is a Constraint Clause of the declaration for each operand of its top `and`, each at its own part, before
    // the body's; the writers join them again on the slot.
    [Theory]
    [InlineData("A and B and C", "T is A", "B", "C")]
    [InlineData("A or B", "T is A or B")]
    [InlineData("A and B or C", "T is A and B or C")]
    [InlineData("A and (B or C)", "T is A", "(B or C)")]
    [InlineData("(A and B) and C", "T is (A and B)", "C")]
    [InlineData("not A", "T is not A")]
    [InlineData("A and not B", "T is A", "not B")]
    [InlineData("Callable<(i32) -> Option<U>> and K<T.Item>", "T is Callable<(i32) -> Option<U>>", "K<T.Item>")]
    public void ASlotsRequirementIsAClauseForEachPart(string requirement, params string[] parts)
    {
        foreach (var declaration in new[]
        {
            "func f<U, {0}>(x: T)\n    U.Next is D\n    U.Item is D", "struct S<U, {0}>\n    U.Next is D\n    U.Item is D", "enum E<U, {0}>\n    U.Next is D\n    U.Item is D\n    A",
            "contract C<U, {0}>\n    U.Next is D\n    U.Item is D", "contract C\n    func f<U, {0}>(x: T)\n        U.Next is D\n        U.Item is D",
        })
        {
            var source = string.Format(declaration, "T is " + requirement);
            var tree = ParseSuccess(source);
            VerifyParents(tree.RootKoto);
            var slot = KotoTree.Walk(tree.RootKoto).OfType<GenericParameterKoto>().Single(static x => x.Identifier == "T");
            var clauses = (slot.Parent is FunctionKoto function ? function.TypeConstraints : ((DeclarationContainerKoto)slot.Parent!).ConstraintNodes).Cast<IsKoto>().ToArray();
            Assert.Equal([.. parts, "U.Next is D", "U.Item is D"], clauses.Select(x => source.Substring(x.Span.Start, x.Span.Length)));
            Assert.Equal(parts.Length, clauses.Count(static x => x.IsSlotConstraint));
            Assert.All(clauses[..parts.Length], x => Assert.Equal((true, "T", slot.Span), (x.IsSlotConstraint, ((IdentifierNameKoto)x.Left).IdentifierName, x.Left.Span)));
            var text = Unparse(tree);
            Assert.Contains($"<U, T is {requirement}>", text, StringComparison.Ordinal);
            Assert.Equal(text, Unparse(ParseSuccess(text)));
        }
    }

    // A clause on a slot is no item of a body: a declaration without another prints none.
    [Theory]
    [InlineData("func f<T is Copy>(x: T) -> T => x")]
    [InlineData("func f<F is Copy>(f: F) -> i32\n    F is Callable<() -> i32>\n        effect confined\n    return 1")]
    [InlineData("func f<F is Callable<{origin b} (ref{b}/i32, ref{b}/i32) -> ref{b}/i32> and Copy> {origin a} (f: F, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => f(x, y)")]
    [InlineData("struct S<T is Copy and D, U is T>")]
    [InlineData("struct S<T is Copy and Keeper<ref{s}/i32>> {origin s} : B<T>")]
    [InlineData("contract C<T is Copy>\n    func f<U is T>(x: U)")]
    public void ASlotsRequirementIsWrittenOnTheSlotAlone(string source)
        => Assert.Equal(source, Unparse(ParseSuccess(source)).Replace("\r\n", "\n", StringComparison.Ordinal).Trim());

    [Theory]
    [InlineData("owner", SemanticsKind.Owner)]
    [InlineData("ref", SemanticsKind.Ref)]
    [InlineData("uniq", SemanticsKind.Uniq)]
    [InlineData("obj", SemanticsKind.Obj)]
    [InlineData("rc", SemanticsKind.Rc)]
    [InlineData("arc", SemanticsKind.Arc)]
    [InlineData("objref", SemanticsKind.ObjRef)]
    [InlineData("objuniq", SemanticsKind.ObjUniq)]
    [InlineData("raw", SemanticsKind.Raw)]
    public void ClassifiesBuiltInSemantics(string text, SemanticsKind expected)
    {
        Assert.True(SemanticsMaskHelper.TryParse(text, out SemanticsKind actual));
        Assert.Equal(expected, actual);
        Assert.Equal(text, actual.ToText());
    }

    [Fact]
    public void ClassifiesSemanticsParameter()
    {
        Assert.False(SemanticsMaskHelper.TryParse("s", out SemanticsKind actual));
        Assert.Equal(SemanticsKind.Parameter, actual);
    }

    [Theory]
    [InlineData(SemanticsKind.Owner, SemanticsMask.Owner)]
    [InlineData(SemanticsKind.Ref, SemanticsMask.Ref)]
    [InlineData(SemanticsKind.Uniq, SemanticsMask.Uniq)]
    [InlineData(SemanticsKind.Obj, SemanticsMask.Obj)]
    [InlineData(SemanticsKind.Rc, SemanticsMask.Rc)]
    [InlineData(SemanticsKind.Arc, SemanticsMask.Arc)]
    [InlineData(SemanticsKind.ObjRef, SemanticsMask.ObjRef)]
    [InlineData(SemanticsKind.ObjUniq, SemanticsMask.ObjUniq)]
    [InlineData(SemanticsKind.Raw, SemanticsMask.Raw)]
    public void ConvertsSemanticsKindToMask(SemanticsKind kind, SemanticsMask expected)
    {
        Assert.Equal(expected, kind.ToMask());
        Assert.True(expected.Contains(kind));
    }

    [Fact]
    public void ProvidesCompositeSemanticsMasks()
    {
        Assert.Equal(
            SemanticsMask.Ref | SemanticsMask.Uniq,
            SemanticsMask.ValueBorrow);
        Assert.Equal(
            SemanticsMask.Obj | SemanticsMask.Rc | SemanticsMask.Arc,
            SemanticsMask.Object);
        Assert.Equal(
            SemanticsMask.ObjRef | SemanticsMask.ObjUniq,
            SemanticsMask.ObjectBorrow);
        Assert.Equal(
            SemanticsMask.ValueBorrow | SemanticsMask.ObjectBorrow,
            SemanticsMask.Borrow);
        Assert.Equal(
            SemanticsMask.Value | SemanticsMask.Object,
            SemanticsMask.Owning);
        Assert.Equal(
            SemanticsMask.ValueBorrow | SemanticsMask.Object | SemanticsMask.ObjectBorrow | SemanticsMask.Raw,
            SemanticsMask.Reference);
        Assert.Equal(
            SemanticsMask.Value | SemanticsMask.ValueBorrow | SemanticsMask.Object | SemanticsMask.ObjectBorrow,
            SemanticsMask.Safe);
        Assert.Equal(SemanticsMask.Safe | SemanticsMask.Raw, SemanticsMask.All);
    }

    [Fact]
    public void MatchesPositiveAndNegatedSemanticsConstraints()
    {
        var borrowed = SemanticsMask.ValueBorrow;

        Assert.True(borrowed.IsSatisfiedBy(SemanticsKind.Ref));
        Assert.False(borrowed.IsSatisfiedBy(SemanticsKind.Owner));
        Assert.False(borrowed.IsSatisfiedBy(SemanticsKind.Ref, isNegated: true));
        Assert.True(borrowed.IsSatisfiedBy(SemanticsKind.Owner, isNegated: true));
        Assert.False(borrowed.IsSatisfiedBy(SemanticsKind.Parameter));
        Assert.False(borrowed.IsSatisfiedBy(SemanticsKind.Parameter, isNegated: true));
    }
}
