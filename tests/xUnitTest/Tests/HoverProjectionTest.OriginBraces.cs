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
        const string text = "struct Buffer\n    let data: raw{own}/u8\nfunc f(x: ref{origin a}/i32, y: ref{a}/Slice<i32>{x: a, z: static}) -> ref{x}/i32 => x\n";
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
    }
}
