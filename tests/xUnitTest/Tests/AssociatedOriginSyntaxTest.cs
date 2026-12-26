// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class AssociatedOriginSyntaxTest
{
    [Theory]
    [InlineData("contract C\n    associate Item(a)")]
    [InlineData("contract C\n    associate Item(a, b) is ref/i32 during (a and b)")]
    [InlineData("contract C\n    associate Item(a) for uniq/Self during a")]
    [InlineData("contract C\n    associate Item(a) is Iterator for ref/Self during a")]
    [InlineData("contract C\n    associate Item(a) is Self.Other(a)")]
    [InlineData("contract C\n    associate Item(a) is Other(a)")]
    [InlineData("contract C\n    associate Item(a) for uniq/Self during a\n        origin a outlives a")]
    [InlineData("struct S\n    Self is C\n    associate C.Item(a) is ref/i32 during a")]
    [InlineData("func f<T>(x: ref/T during a) -> T.(C).Item(a)\n    T is C\n    $abort(\"unused\")")]
    [InlineData("func f<T>(x: ref/T during a, y: ref/T during b) -> T.Item((a and b))\n    T is C\n    $abort(\"unused\")")]
    public void ParsesAndRoundTrips(string source)
    {
        var tree = ParseTestHelper.ParseSuccess(source);
        ParseTestHelper.ParseSuccess(tree.RootKoto.ToString());
    }

    [Theory]
    [InlineData("contract C\n    associate Item()")]
    [InlineData("contract C\n    associate Item(a,)")]
    [InlineData("contract C\n    associate Item((a and b))")]
    [InlineData("func f(x: T.Item()) => ()")]
    [InlineData("func f(x: T.Item(a,)) => ()")]
    [InlineData("func f(x: T.Item(a and b)) => ()")]
    public void RejectsInvalidLists(string source)
        => Assert.NotEmpty(TestDiagnostics.Of(ParseTestHelper.Parse(source)));

    // SPEC 8.5.4, F.6.2: braces after an associated Type's Name are its item's parameters in every shape of the item's head, `origin` and `_`
    // each an entry of its own kind; a declaration takes them with or without `is`, `for` and a relation block.
    [Theory]
    [InlineData("contract C\n    associate X{origin a}", "a:Declaration")]
    [InlineData("contract C\n    associate X{origin a, origin b,}", "a:Declaration b:Declaration")]
    [InlineData("contract C\n    associate X{origin a} is Copy", "a:Declaration")]
    [InlineData("contract C\n    associate X{origin a} is Copy for uniq{a}/Self", "a:Declaration")]
    [InlineData("contract C\n    associate X{origin a, origin b} for uniq{a}/Self\n        origin a outlives b", "a:Declaration b:Declaration")]
    [InlineData("struct S\n    associate X{origin s} is i32", "s:Declaration")]
    [InlineData("struct S\n    associate C.X{_} is i32", "_:Unused")]
    [InlineData("struct S\n    associate M.C.X{origin s, _} is i32", "s:Declaration _:Unused")]
    [InlineData("struct S\n    associate C<i32>.X{_} is i32", "_:Unused")]
    [InlineData("struct S\n    associate (C).X{_} is i32", "_:Unused")]
    [InlineData("contract D: C\n    associate C.X{_} is i32", "_:Unused")]
    [InlineData("contract C\n    associate X(a)", "a:Name")]
    public void AnItemsHeadHoldsItsParameters(string source, string entries)
    {
        var tree = ParseTestHelper.ParseSuccess(source);
        var head = Assert.Single(KotoTree.Walk(tree.RootKoto).OfType<OriginApplicationKoto>());
        Assert.Equal(entries, string.Join(' ', head.OriginEntries.Items.Select(static x => x.Value + ":" + x.Kind)));
        Assert.All(head.OriginEntries.Items, x => Assert.Same(head, x.Value.Parent));
        var written = ParseTestHelper.Unparse(tree);
        Assert.Contains(head.ToString(), written, StringComparison.Ordinal);
        Assert.Equal(written, ParseTestHelper.Unparse(ParseTestHelper.ParseSuccess(written)));
    }

    // An edit replaces a parameter in its own entry, whatever its spelling, and the item's text follows.
    [Theory]
    [InlineData("contract C\n    associate X{origin a, origin b}", "X{origin a, origin c}")]
    [InlineData("contract C\n    associate X(a, b)", "X(a, c)")]
    public void AParameterIsReplacedInItsEntry(string source, string written)
    {
        var tree = ParseTestHelper.ParseSuccess(source);
        var head = Assert.Single(KotoTree.Walk(tree.RootKoto).OfType<OriginApplicationKoto>());
        var other = Assert.Single(KotoTree.Walk(ParseTestHelper.ParseSuccess("contract C\n    associate X(c)").RootKoto).OfType<OriginApplicationKoto>());
        var name = other.OriginEntries.Items[0].Value;
        name.Parent = null;
        Assert.True(head.ReplaceChild(head.OriginEntries.Items[1].Value, name));
        Assert.Equal(written, head.ToString());
    }

    [Fact]
    public void ValueCallsKeepTheirOwnSyntax()
    {
        var tree = ParseTestHelper.ParseSuccess("func f() => value.Item(a)");
        Assert.Single(KotoTree.Walk(tree.RootKoto).OfType<InvocationKoto>());
    }

    [Theory]
    [InlineData("contract C\n    associate Item is i32 for uniq/Self during static")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item is i32 for uniq/Self during static")]
    public void UnimplementedFormationCannotCertifyBinding(string source)
    {
        ParseTestHelper.ParseSuccess(source);
        var compilation = MinimalEmissionTest.Analyze(source);
        Assert.False(compilation.Binding.Result.IsComplete);
        Assert.False(compilation.Bind().IsComplete);
    }

    [Theory]
    [InlineData("Item()")]
    [InlineData("Item(a,)")]
    [InlineData("Item(_)")]
    [InlineData("Item(static)")]
    [InlineData("Item((a and b))")]
    [InlineData("Item{}")]
    [InlineData("Item{_}")]
    [InlineData("Item{a}")]
    public void MalformedDeclarationCannotPublishIr(string head)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate " + head + "\nConsole.writeLine(\"unreachable\")");
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }
}
