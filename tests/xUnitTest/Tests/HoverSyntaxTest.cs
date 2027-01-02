// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public sealed class HoverSyntaxTest
{
    [Fact]
    public void ParserRetainsEverySplitFragmentAndExactStructuralToken()
    {
        var compilation = Create("struct Box<T>\n    var item: T\nfunc f<s/T>(x: ref/T, value: i32?, array: [2 of i32], callback: () -> ()) => factory()(value)\n");
        compilation.Kotonoha.AddSource(new("second.kimi", "struct Box<T>\n    func get(self: ref/Self) -> ref/T => self.item\n"));
        var anchors = compilation.HoverAnchors;
        var fragments = anchors.Where(static a => a.Syntax is StructKoto { Name: "Box" }).ToArray();
        Assert.Equal(2, fragments.Length);
        Assert.Same(fragments[0].Syntax, fragments[1].Syntax);
        Assert.NotSame(fragments[0].Source, fragments[1].Source);
        Assert.All(fragments, static a => Assert.Equal("Box", Text(a)));
        Assert.Contains(anchors, static a => a.Syntax is GenericParameterKoto { SemanticsParameter: "s" } && Text(a) == "T");
        Assert.Contains(anchors, static a => a.Syntax is TypeSemanticsKoto { Type: not null, SemanticsKind: SemanticsKind.Ref } && Text(a) == "ref");
        Assert.Contains(anchors, static a => a.Syntax is OptionalTypeKoto && Text(a) == "?");
        Assert.Contains(anchors, static a => a.Syntax is FixedArrayTypeKoto && Text(a) == "[");
        Assert.Contains(anchors, static a => a.Syntax is FunctionTypeKoto && Text(a) == "->");
        var calls = anchors.Where(static a => a.Syntax is InvocationKoto).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, static a => Assert.Equal("(", Text(a)));
        Assert.NotEqual(calls[0].Token.Start, calls[1].Token.Start);
        Assert.Contains(anchors, static a => a.Syntax is TupleTypeKoto && Text(a) == "(");
    }

    [Fact]
    public void CollectionIsOptInAndExcludedSyntaxAddsNoTargets()
    {
        // Nobody asks: no place is kept, of those that have no node of their own neither (a label, a capture, a transfer's target, a path's part).
        var source = "#if false\n    struct Hidden\nrootgroup A.B\nstruct Visible\nfunc f(n: i32)\n    label l: for i in 0..n => exit to l\n    let g = func [n] () => f(n: n)\n";
        Assert.Empty(Create(source, false).HoverAnchors);
        var collected = Create(source).HoverAnchors;
        Assert.DoesNotContain(collected, static a => a.Syntax is StructKoto { Name: "Hidden" });
        Assert.Contains(collected, static a => a.Syntax is StructKoto { Name: "Visible" });
    }

    [Fact]
    public void HeaderKeepsContractsAndDefaultsButOmitsExecutableCode()
    {
        var compilation = Create("func apply<T>(x: T, count: i32 = 42) -> T\n    T is Copy\n    return x\nstruct Record\n    public var value: i32 = 123\n        get\n        private set\n    drop => ()\n");
        var function = Assert.Single(compilation.HoverAnchors, static a => a.Syntax is FunctionKoto { Name: "apply" }).Syntax;
        Assert.Equal("func apply<T>(x: T, count: i32 = <default omitted>) -> T\n    T is Copy", HoverBuilder.Header(function));
        Assert.Contains("42", function.ToString());
        var property = Assert.Single(compilation.HoverAnchors, static a => a.Syntax is PropertyKoto).Syntax;
        Assert.Equal("public var value: i32\n    get\n    private set", HoverBuilder.Header(property));
        Assert.Contains("123", property.ToString());
        var destructor = Assert.Single(compilation.HoverAnchors, static a => a.Syntax is FunctionKoto { IsDestructor: true }).Syntax;
        Assert.Equal("drop", HoverBuilder.Header(destructor));
    }

    [Fact]
    public void ContainerHeaderMergesConstraintsAndKeepsConditionalCopy()
    {
        var compilation = Create("struct Box<T>\n    T is Copy\n    Self is Copy when T is Copy\n    var item: T\nstruct Box<T>\n    func get(self: ref/Self) -> T => self.item\n");
        var type = compilation.HoverAnchors.First(static a => a.Syntax is StructKoto).Syntax;
        Assert.Equal("struct Box<T>\n    T is Copy\n    Self is Copy when T is Copy", HoverBuilder.Header(type));
    }

    // Each clause of a container, and of a conditional conformance's block, in the header; no other member.
    [Theory]
    [InlineData("contract C\n    associate Item{origin a} for ref{a}/Self\n        a outlives a\n    associate Next is Copy\n    effect Take.take confined\n    func f(self)\n", "contract C\n    associate Next is Copy\n    associate Item{origin a} for ref{a}/Self\n        a outlives a\n    effect Take.take confined")]
    [InlineData("struct S<T is Copy>\n    Self is P when T is Equatable\n        associate Item is i32\n        func f(self) => ()\n    let x: T\n", "struct S<T is Copy>\n    Self is P when T is Equatable\n        associate Item is i32")]
    public void AContainersHeaderHasEachClause(string source, string expected)
        => Assert.Equal(expected, HoverBuilder.Header(Create(source).HoverAnchors.First(static a => a.Syntax is DeclarationContainerKoto { Name.Length: 1 }).Syntax));

    // The guard reads each clause before a writer does, every condition of a conditional conformance too.
    [Fact]
    public void AClauseBeyondTheDepthIsRefused()
    {
        var deep = $"{new string('(', 70)}Copy{new string(')', 70)}";
        foreach (var source in new[] { $"struct S<T>\n    T is {deep}\n", $"struct S<T, U, V>\n    Self is Copy when T is Copy, U is Copy, V is {deep}\n" })
        {
            Assert.Throws<HoverLimitException>(() => HoverBuilder.Header(Create(source).HoverAnchors.First(static a => a.Syntax is StructKoto).Syntax));
        }
    }

    private static string Text(Compilation.HoverAnchor anchor) => anchor.Source.SourceText.Substring(anchor.Token.Start, anchor.Token.Length);

    private static Compilation Create(string source, bool collect = true)
    {
        var compilation = Compilation.CreateForTest();
        compilation.CollectHover = collect;
        compilation.Kotonoha.AddSource(new("main.kimi", source));
        Assert.Empty(TestDiagnostics.Of(compilation));
        return compilation;
    }
}
