// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

/// <summary>
/// In an expression a '&lt;' opens Type arguments only adjacent to a Name, where the text up to its '&gt;' forms a list and what follows
/// may follow one (SPEC F.9.3); otherwise it compares values. One rule, decided by the tokenizer, serves the layout and the parser.
/// </summary>
public class TypeArgumentRecognitionTest
{
    [Theory]
    [InlineData("func f(a: i32, b: i32, c: i32, d: i32) -> bool\n    if a<b\n        return true\n    return c > d")]
    [InlineData("let r = f(x: a < b, y: c >> 1)\nlet s = r > 0")]
    [InlineData("let r = a<b and c >= d")]
    [InlineData("let r = a<b\nlet s = c >= d")]
    [InlineData("if a<b => f(c > 0)")]
    [InlineData("let r = g(a<b) > c")]
    [InlineData("let r = x[a<b] > c")]
    [InlineData("let r = g(\n    a<b,\n    c > d)")]
    [InlineData("func f(a: i32, b: i32) -> bool\n    return a<b\nfunc g(x: i32) -> i32\n    return x >> 2")]
    public void ComparisonsWithoutAMatchingCloserStayComparisons(string source)
        => Compares(source);

    // Rule 2: what stands between is no list, though a '(' that may follow Type arguments follows the '>' (PLAN G3412).
    [Theory]
    [InlineData("let r = a<b and c>(d)")]
    [InlineData("let r = a<b or c>>1 == 1")]
    [InlineData("let r = g(a<1.5, c>(d))")]
    [InlineData("let r = g(a<-1, c>(d))")]
    [InlineData("let r = g(a<b + 1, c>(d))")]
    [InlineData("let r = g(a<b*2, c>(d))")]
    [InlineData("let r = g(a<b/2, c>(d))")]
    [InlineData("let r = g(a<h(b), c>(d))")]
    [InlineData("let r = g(a<b[0], c>(d))")]
    [InlineData("let r = g(a<b.0, c>(d))")]
    [InlineData("let r = g(a<b@i64, c>(d))")]
    [InlineData("let r = g(a<'b', c>(d))")]
    [InlineData("let r = g(x: a<b, y: c>(d))")]
    [InlineData("let r = g(x: a < b,\n    y: c > d)")]
    [InlineData("let r = g(x: a<b and c>(d))")]
    [InlineData("let r = g(x: a<b\n    and c>(d))")]
    [InlineData("let r = g(x: a<b\n    or c>d)")]
    [InlineData("let r = [1: a<b\n    and c>(d)]")]
    [InlineData("while i<xs.length\n    if xs[i]>limit => n += 1\n    i += 1")]
    [InlineData("while i<n\n    if c>d => i += 1\n    i += 1")]
    [InlineData("while i<n\n    g(c>(d))\n    i += 1")]
    [InlineData("while i<n\n    (g)(c>(d))\n    i += 1")]
    [InlineData("let r = \"\\(g(a<b and c>(d)))\"")]
    public void TextThatFormsNoListCompares(string source)
        => Compares(source);

    // Rule 3: <b, c> forms a list, and what follows begins an operand.
    [Theory]
    [InlineData("let r = g(a<b, c>d)")]
    [InlineData("let r = g(a<b, c > d)")]
    [InlineData("let r = g(a<b, c>1)")]
    [InlineData("let r = g(a<b, c>-1)")]
    [InlineData("let r = g(a<b, c>\"d\")")]
    [InlineData("let r = g(a<b, c>::D.d)")]
    [InlineData("let r = g(a<b, c>/* limit */d)")]
    [InlineData("let r = (a<b, c>d)")]
    [InlineData("let r = [a<b, c>d]")]
    [InlineData("let r = g(a<b, c<d, e>f)")]
    [InlineData("let r = g(a@i64<b, c>d)")]
    [InlineData("let r = g(a<b,\n    c>d)")]
    [InlineData("let r = g(x: (a<b, c>d))")]
    [InlineData("let r = g(x: (a<b, c>=d))")]
    [InlineData("let r = g(x: (a<b,\n        c>=d))")]
    [InlineData("let r = g(x: (a < b,\n        c > (d)))")]
    [InlineData("let r = g(x: h(a, b < c,\n        d > (e)), y: 1)")]
    [InlineData("let r = g(x: h(a, b<c, d>e), y: 1)")]
    [InlineData("let r = g(x: h(a, b<c,\n        d>e), y: 1)")]
    [InlineData("let r = g(a is B, b<c, d>e)")]
    [InlineData("let r = g(not a, b<c, d>e)")]
    public void AListBeforeAnOperandCompares(string source)
        => Compares(source);

    [Theory]
    [InlineData("let a = f<i32>(1)")]
    [InlineData("let a = f<Option<i32>>(x >> 2)")]
    [InlineData("let a: List<\n    List<i32>> = values")]
    [InlineData("let a = f<\n    Option<i32>\n>(values)")]
    [InlineData("let a = x@wrap<u8>")]
    [InlineData("let a = b is Box<i32>")]
    [InlineData("let a = b is Box <i32>")]
    [InlineData("let a = b is not Box <i32> and c")]
    [InlineData("let a = b is Box<[(n + 1) of i32]> and c")]
    [InlineData("let a = g(f<i32>(1), c > d)")]
    [InlineData("let a = b@V<i32>.W<i32> + c")]
    [InlineData("let a = W<i32>.init(1)")]
    [InlineData("let a = W<i32>{b}.init(1)")]
    public void AdjacentListsWithAMatchingCloserAreTypeArguments(string source)
        => Lists(source);

    // One read judges the '<' after it only as far as it may: a list inside a comparison stays one.
    [Theory]
    [InlineData("let r = g(a<T<i32>.n, b>d)", 1, 1)]
    [InlineData("let r = g(T<i32>.n<b, c>-1)", 1, 1)]
    [InlineData("let r = g(a<b, c<T<i32>.n, b>d)", 2, 1)]
    [InlineData("let r = g(a<b, f<i32>(1), a<b, c>d)", 2, 1)]
    [InlineData("let r = g(a<(f<i32>(1)), c<b)", 2, 1)]
    public void AListInsideAComparisonStaysAList(string source, int comparisons, int lists)
    {
        var nodes = KotoTree.Walk(ParseSuccess(source).RootKoto).ToArray();
        Assert.Equal((comparisons, lists), (nodes.Count(static x => x.Akind == KotoKind.LessThan), nodes.Count(static x => x is GenericsKoto)));
    }

    // What a list may hold: a path, a root, a projection, Semantics with Origins, a length, an array, an optional, a Function Type with its
    // header and its inputs' Names, a comment, a trailing comma.
    [Theory]
    [InlineData("i32,")]
    [InlineData("::A.B, Self.C")]
    [InlineData("A.(C<i32>).B, (i32, u8).(C).B")]
    [InlineData("ref{x}/s/T, uniq{x and y}/[4 of [N of u8]]")]
    [InlineData("0x10, (n * 2 - -1), [(a.b + 1) of T]")]
    [InlineData("i32??, ()")]
    [InlineData("(A<i32>, x: B) -> (C) -> D")]
    [InlineData("{origin a} (x: ref{a}/i32) -> ref{a}/i32")]
    [InlineData("i32 /* key */, i32")]
    public void EveryFormOfTypeArgumentsIsAList(string arguments)
        => Lists($"let a = f<{arguments}>(b)");

    // Rule 3: what may follow. An operator that also goes on after an operand follows an adaptation target's list.
    [Theory]
    [InlineData(" == b")]
    [InlineData(" and b")]
    [InlineData(" @c")]
    [InlineData(" + b")]
    [InlineData(" - b@W<i32>")]
    [InlineData(" * b")]
    [InlineData(" // end")]
    [InlineData("\nlet b = 1")]
    public void WhatEndsAnExpressionFollowsAList(string rest)
        => Lists("let a = x@W<i32>" + rest);

    // SPEC F.2.1, F.4.3: in a declaration every '<' after a Type name begins a list, so one over several lines closes at a '>=' too, and
    // a space before it changes nothing (PLAN G3412).
    [Theory]
    [InlineData("let a: Dictionary<\n    i32,\n    i32>= b")]
    [InlineData("let a: Dictionary<\n    i32,\n    Option<i32>\n>= b")]
    [InlineData("let a: Dictionary<\n    i32, // key\n\n    // value\n    i32>= b")]
    [InlineData("func f(a: Dictionary<\n        i32,\n        (i32) -> Array<i32>>= b) => ()")]
    [InlineData("func f <T,\n    U>(x: T, y: U) => ()")]
    [InlineData("func f <\n    length N,\n    T\n>(x: ref/[N of T]) => ()")]
    [InlineData("struct S <T,\n    U>\n    public init() => ()")]
    [InlineData("let a: Dictionary <i32,\n    i32> = b")]
    [InlineData("let a: (i32, Array <\n        i32>) = b")]
    [InlineData("func f() -> (i32, Dictionary <\n        i32,\n        i32>) => b")]
    [InlineData("contract C\n    property p: ref{static}/Dictionary<\n        i32,\n        i32> has get")]
    [InlineData("let a: ref{static}/Dictionary<\n    i32,\n    Array<i32>>= b")]
    [InlineData("let a: V<Array<i32>>.W<\n    i32,\n    Array<i32>>= b")]
    [InlineData("let a: S.(C).V{b}.W<\n    i32,\n    Array<i32>>= b")]
    [InlineData("func f<\n    T is Copy,\n    U\n>(x: T, y: U) => ()")]
    [InlineData("func f <T is Comparable and Copy,\n    U>(x: T, y: U) => ()")]
    [InlineData("func f<\n    T is Copy,\n    F is Callable<(T) -> T>\n>(x: T, f: F) -> T => f(x)")]
    [InlineData("struct S<\n    K is Equatable\n    and Copy,\n    V is not Copy\n>\n    public init() => ()")]
    [InlineData("enum E<\n    A is (i32 or i64) and not B,\n    B\n>\n    One(A)")]
    [InlineData("contract C<\n    K is Equatable,\n    V\n>\n    func f(self: ref/Self) -> K")]
    public void AListOfADeclarationGoesOnOverLines(string source)
        => Assert.DoesNotContain(KotoTree.Walk(ParseSuccess(source).RootKoto), static x => x.Akind == KotoKind.LessThan);

    // PLAN G1498: nested lists and repeated comparisons are read once; read again at each '<' such a line took minutes.
    [Theory]
    [InlineData("let a: ", "Box<", "i32", ">", true)]
    [InlineData("let a = f(", "i<n, ", "true)", "", false)]
    [InlineData("let a = f(", "Box<", "i32)", "", false)]
    [InlineData("let a = f(", "i<n, c>d, ", "true)", "", false)]
    [InlineData("let a = f(", "i<n, ", "c>d)", "", false)]
    public async Task NestedListsAndRepeatedComparisonsAreReadOnce(string start, string open, string middle, string close, bool lists)
    {
        const int Count = 300_000;
        var source = new SourceDocument("t.kimi", start + string.Concat(Enumerable.Repeat(open, Count)) + middle + string.Concat(Enumerable.Repeat(close, Count)));
        var read = Task.Run(
            () =>
            {
                var tokenizer = new Tokenizer(Compilation.CreateForTest().Diagnostics.GetOrAddCollection("t"), source);
                try
                {
                    tokenizer.ReadAll();
                    var found = tokenizer.Tokens.ToArray().Where(static x => x.Kind == TokenKind.LessThan).ToArray();
                    Assert.Equal(Count, found.Length);
                    Assert.All(found, x => Assert.Equal(lists, x.OpensTypeArguments));
                }
                finally
                {
                    tokenizer.Dispose();
                }
            },
            TestContext.Current.CancellationToken);
        await read.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    private static void Compares(string source)
    {
        var tree = ParseSuccess(source);
        var nodes = KotoTree.Walk(tree.RootKoto).ToArray();
        Assert.DoesNotContain(nodes, static x => x is GenericsKoto);
        Assert.Contains(nodes, static x => x.Akind == KotoKind.LessThan);
    }

    private static void Lists(string source)
    {
        var tree = ParseSuccess(source);
        Assert.Contains(KotoTree.Walk(tree.RootKoto), static x => x is GenericsKoto);
        Assert.DoesNotContain(KotoTree.Walk(tree.RootKoto), static x => x.Akind == KotoKind.LessThan);
        var roundTrip = ParseSuccess(Unparse(tree));
        Assert.DoesNotContain(KotoTree.Walk(roundTrip.RootKoto), static x => x.Akind == KotoKind.LessThan);
    }
}
