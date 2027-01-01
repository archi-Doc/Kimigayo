// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Xunit;

namespace XunitTest;

// Settled design 4.5, 6.1: an edit of `try` whose place is a declaration's name or a part of it.
public sealed partial class McpEditTest
{
    // An #if before the declaration stays above its new text and controls the first item of it alone, which the answer says: of two functions sent for one the second
    // is every target's.
    [Fact]
    public async Task AnIfThatStaysAboveANewTextIsNamed()
    {
        await using var client = this.Client();
        this.Write("App/Util.kimi", "// one\n#if linux\n// two\nfunc a() => 1\nfunc g() => 3\n");
        var state = await this.Take(client);
        var (json, text) = await Edit(client, state, new { declaration = "a", @new = "func a() => help()\nfunc help() => 1" });
        Assert.Contains(
            """
            Util.kimi:4:1 to 5:1: edited
            - func a() => 1
            + func a() => help()
            + func help() => 1
            \ Edit 1 leaves the #if above its text, which controls only the first item there: Util.kimi:2:1 to 4:1
            2 | #if linux
              | ^^^^^^^^^

            """.ReplaceLineEndings("\n"),
            text,
            StringComparison.Ordinal);
        Assert.Equal(
            """[{"edit":1,"what":"Directive","at":{"file":"Util.kimi","line":2,"character":1,"endLine":4,"endCharacter":1},"excerpt":{"line":2,"text":"#if linux","start":0,"length":9}}]""",
            Assert.Single(json.GetProperty("edited").GetProperty("items").EnumerateArray()).GetProperty("leftAbove").GetRawText());

        // Deleted, it takes the #if with it, and the comment above that is named.
        (json, text) = await Edit(client, state, new { declaration = "G.one", part = "body", @new = "2" }, new { document = "Util.kimi", declaration = "a", @new = string.Empty });
        Assert.Contains("- #if linux\n- // two\n- func a() => 1\n\\ Edit 2 leaves the comment above it: Util.kimi:1:1 to 2:1\n1 | // one\n  | ^^^^^^\n", text, StringComparison.Ordinal);
        Assert.Equal("Comment", json.GetProperty("edited").GetProperty("items")[1].GetProperty("leftAbove")[0].GetProperty("what").GetString());
        Assert.False(json.GetProperty("edited").GetProperty("items")[0].TryGetProperty("leftAbove", out _));
    }
}
