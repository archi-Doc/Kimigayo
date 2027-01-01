// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Xunit;

namespace XunitTest;

public sealed partial class HoverProjectionTest
{
    // Braces that Binding reads, and those that it does not read yet, leave a snapshot whose every entry answers.
    [Fact]
    public void OriginBracesAnswerAtEveryToken()
    {
        const string text = "struct Buffer\n    let data: raw/u8\nstruct View {origin a, origin b}\n    let item: ref{a}/i32\ncontract Lending\n    associate Lent{origin step} is Copy\nstruct Lender\n    Self is Lending\n    associate Lending.Lent{_} is i32\nstruct Named\n    Self is Lending\n    associate Lending.Lent{origin s} is ref{s}/i32\nfunc f {origin a} (x: ref{a}/i32, y: ref{a}/Slice<i32>{x: a, z: static}) -> ref{x}/i32 => x\n";
        var compilation = Create(text);
        Assert.False(compilation.Bind().IsComplete);
        var snapshot = HoverBuilder.Create(compilation);
        var document = Document(snapshot);
        for (var i = 0; i < text.Length; i++)
        {
            var entry = document.Find(i);
            Assert.True(entry < 0 || document.Entries[entry].Info is not null);
        }

        _ = At(snapshot, text.IndexOf("data", StringComparison.Ordinal));
        Assert.Equal("struct View {origin a, origin b}", Assert.Single(At(snapshot, text.IndexOf("View", StringComparison.Ordinal)).Declarations).Header);
    }

    // SPEC 15.3.1: the names in a list's entries answer as the parameters that they name; a slot's word has no entry of its own (PLAN G3691).
    [Fact]
    public void TheNamesInEntriesAnswer()
    {
        const string text = "struct Pair {origin a, origin b}\n    let left: ref{a}/i32\n    let right: ref{b}/i32\nfunc f(x: ref/i32, y: ref/i32, z: ref/i32, p: Pair{a: x, b: y and z}) -> () => ()\n";
        var compilation = Create(text);
        Assert.True(compilation.Bind().IsComplete);
        var snapshot = HoverBuilder.Create(compilation);
        var list = text.IndexOf("{a: x", StringComparison.Ordinal);
        foreach (var name in "xyz")
        {
            Assert.StartsWith($"{name}: ref{{{name}}}/i32", At(snapshot, text.IndexOf(name, list)).Variable!.Declaration.Header, StringComparison.Ordinal);
        }

        Assert.StartsWith("p: Pair{a: x, b: y and z}", At(snapshot, text.IndexOf("p: Pair", StringComparison.Ordinal)).Variable!.Declaration.Header, StringComparison.Ordinal);
    }

    // SPEC 15.3.1: a variable's Type shows its Origins in braces, also that of a constructor's receiver.
    [Theory]
    [InlineData("func f(x: ref/i32, y: Slice<ref{static}/i32>{x}) -> () => ()\n", "y: ", "y: Kimi.Slice<ref{static}/i32>{x}")]
    [InlineData("struct B\n    let v: i32\n    public init()\n        self.v = 1\n        let r: ref{self}/i32 = self.v@ref\n        _ = r\n", "r\n", "r: ref{self}/i32")]
    public void ATypeShowsItsOriginsInBraces(string text, string target, string header)
        => Assert.Contains(header, At(Project(text), text.IndexOf(target, StringComparison.Ordinal)).Variable!.Declaration.Header, StringComparison.Ordinal);

    // SPEC 15.4.3, rule 2 (Q-1848): a result that has to write its Origin has no Type. Its declaration answers as it is written, and so does every
    // entry of its callers and of a Closure.
    [Fact]
    public void AResultWithoutItsOriginAnswers()
    {
        const string text = "func pick(x: ref/i32, y: ref/i32) -> ref/i32 => x\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let r = pick(p, q)\n    let g = func [] (a: ref/i32, b: ref/i32) -> Option<ref/i32> => .Some(b)\n    return 1\n";
        var compilation = Create(text);
        Assert.False(compilation.Bind().IsComplete);
        var snapshot = HoverBuilder.Create(compilation);
        var document = Document(snapshot);
        for (var i = 0; i < text.Length; i++)
        {
            var entry = document.Find(i);
            Assert.True(entry < 0 || document.Entries[entry].Info is not null);
        }

        Assert.Equal("func pick(x: ref/i32, y: ref/i32) -> ref/i32", Assert.Single(At(snapshot, text.IndexOf("pick(x", StringComparison.Ordinal)).Declarations).Header);
    }

    // SPEC 15.3.4: a declared Name answers as a reference to its Origin does.
    [Fact]
    public void ADeclaredOriginAnswersAsItsReference()
    {
        const string text = "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x\n";
        var document = Document(Project(text));
        Assert.Equal(Answer("a} ("), Answer("a}/i32 =>"));

        string? Answer(string at) => document.Find(text.IndexOf(at, StringComparison.Ordinal)) is >= 0 and var entry ? document.Entries[entry].Info.ToString() : null;
    }
}
