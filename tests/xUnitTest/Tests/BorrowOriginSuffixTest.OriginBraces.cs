// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 3.3.2, 15.3.1: Origins in braces, after a Semantics word or a Type name.
public partial class BorrowOriginSuffixTest
{
    [Theory]
    [InlineData("ref{a}/T")]
    [InlineData("uniq{a}/T")]
    [InlineData("objref{a}/T")]
    [InlineData("s{a}/T")]
    [InlineData("ref{static}/T")]
    [InlineData("ref{a.b}/T")]
    [InlineData("ref{a and b}/T")]
    [InlineData("ref{origin a}/T")]
    [InlineData("raw{own}/T")]
    [InlineData("raw/ref{a}/T")]
    [InlineData("ref{a}/uniq{b}/T")]
    [InlineData("ref{a}/T?")]
    [InlineData("(ref{a}/T)?")]
    [InlineData("ref/(ref{a}/T)?")]
    [InlineData("ref{a}/Slice<T>{s}")]
    [InlineData("ref/Slice<T>{s} during a")]
    [InlineData("Slice<T>{s}")]
    [InlineData("Slice<T>{s}?")]
    [InlineData("Slice<T>{a and b}")]
    [InlineData("Slice<T>{origin s}")]
    [InlineData("Slice<ref{a}/T>{s}")]
    [InlineData("Pair{x, y}")]
    [InlineData("Pair{a: x, b: y and z}")]
    [InlineData("Pair{a: origin x, b: static}")]
    [InlineData("(T{a}, [2 of ref{b}/U])")]
    [InlineData("(ref{a}/T) -> ref{a}/U")]
    public void BracesSurviveWritingAndReload(string type) => this.AttachmentSurvivesWritingAndReload(type);

    [Theory]
    [InlineData("ref{a,}/T", "ref{a}/T")]
    [InlineData("Pair{ a:x , b:y, }", "Pair{a: x, b: y}")]
    public void BracesAreWrittenInOneSpelling(string type, string written)
        => Assert.Equal(written, Parameter(type).ToString());

    [Theory]
    [InlineData("ref{a and b}/T", "Reference|-|a and b|a and b")]
    [InlineData("raw{own}/T", "Own|-|own|own")]
    [InlineData("s{origin a}/T", "Declaration|-|a|origin a")]
    [InlineData("Slice<T>{static}", "Reference|-|static|static")]
    [InlineData("Slice<T> during s", "Name|-|s|s")]
    [InlineData("Pair{x, origin y}", "Reference|-|x|x; Declaration|-|y|origin y")]
    [InlineData("Pair{a: x, b: origin y}", "Reference|a|x|a: x; Declaration|b|y|b: origin y")]
    public void EachEntryHasItsKindAndSpan(string type, string entries)
    {
        var source = Source(type);
        var annotated = Assert.IsType<TypeSemanticsKoto>(Parameter(type));
        Assert.Equal(entries, string.Join("; ", annotated.OriginEntries!.Items.Select(x => $"{x.Kind}|{x.Slot ?? "-"}|{x.Value}|{source[x.Span.Start..x.Span.End]}")));
        Assert.All(annotated.OriginEntries.Items, x => Assert.Same(annotated, x.Value.Parent));
        Assert.Equal(source.IndexOf(type, StringComparison.Ordinal) + type.Length, annotated.Span.End);
    }

    // SPEC 15.3.2, 8.5.4: the headers and the families keep their spelling, a bare header and parentheses included until the old notation goes.
    [Theory]
    [InlineData("struct S<T> {origin a, origin b}")]
    [InlineData("struct S {a, b}")]
    [InlineData("enum E {origin a}\n    None")]
    [InlineData("associate X{origin a, origin b}")]
    [InlineData("associate X{origin a} is Copy")]
    [InlineData("associate X{origin a} for uniq{a}/Self")]
    [InlineData("associate X(a)")]
    [InlineData("associate C.X{_} is i32")]
    [InlineData("associate C.X{origin s, _} is ref{s}/i32")]
    [InlineData("associate (C).X{_} is i32")]
    public void HeadersAndFamiliesSurviveWriting(string item)
    {
        var source = item.StartsWith("associate", StringComparison.Ordinal) ? "contract D: C\n    " + item : item;
        var written = ParseTestHelper.Unparse(ParseTestHelper.ParseSuccess(source));
        Assert.Contains(item, written.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Equal(written, ParseTestHelper.Unparse(ParseTestHelper.ParseSuccess(written)));
    }

    // SPEC F.5: a Name without Type arguments before braces and "/" is a Semantics; any other Type ends with its braces.
    [Fact]
    public void ABareNameWithBracesBeforeASlashIsALayer()
    {
        var layer = Assert.IsType<TypeSemanticsKoto>(Parameter("s{a}/T"));
        Assert.Equal("s", layer.SemanticsParameter);
        Assert.False(layer.IsNamedType);
        Assert.Equal("T", layer.Type!.ToString());
        var named = Assert.IsType<TypeSemanticsKoto>(Parameter("Slice<T>{a}"));
        Assert.True(named.IsNamedType);
        Assert.Null(named.SemanticsParameter);
    }

    private static string Source(string type) => "func f(x: " + type + ") => ()";

    private static Koto Parameter(string type)
        => Assert.Single(Assert.Single(ParseTestHelper.GetChildren(ParseTestHelper.ParseSuccess(Source(type)).RootKoto).OfType<FunctionKoto>()).Parameters).Type;
}
