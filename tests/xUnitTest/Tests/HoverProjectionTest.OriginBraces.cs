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
        const string text = "struct Buffer\n    let data: raw{own}/u8\nstruct View {origin a, origin b}\n    let item: ref{a}/i32\ncontract Lending\n    associate Lent{origin step} is Copy\nstruct Lender\n    Self is Lending\n    associate Lending.Lent{_} is i32\nstruct Named\n    Self is Lending\n    associate Lending.Lent{origin s} is ref{s}/i32\nfunc f(x: ref{origin a}/i32, y: ref{a}/Slice<i32>{x: a, z: static}) -> ref{x}/i32 => x\n";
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

    // SPEC 15.3.4: a declared Name answers as a reference to its Origin does.
    [Fact]
    public void ADeclaredOriginAnswersAsItsReference()
    {
        const string text = "func f(x: ref{origin a}/i32) -> ref{a}/i32 => x\n";
        var document = Document(Project(text));
        Assert.Equal(Answer("a}/i32) "), Answer("a}/i32 =>"));

        string? Answer(string at) => document.Find(text.IndexOf(at, StringComparison.Ordinal)) is >= 0 and var entry ? document.Entries[entry].Info.ToString() : null;
    }
}
