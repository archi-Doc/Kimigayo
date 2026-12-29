// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class RawPointerSyntaxTest
{
    // SPEC 5.7, 15.3.1: in braces the owning mark is `own` alone; `self` there is a reference, which a raw layer never holds.
    [Theory]
    [InlineData("struct B\n    let data: raw{own}/u8", "")]
    [InlineData("struct B\n    let data: (raw{own}/u8, i32)", "InvalidOriginBinding_Kd 2:16")]
    [InlineData("struct B\n    let data: [2 of raw{own}/u8]", "InvalidOriginBinding_Kd 2:21")]
    [InlineData("struct B\n    let data: (raw{own}/u8)", "")]
    [InlineData("enum E\n    Two(raw{own}/u8, i32)\n    None", "")]
    [InlineData("enum E\n    Two((raw{own}/u8, i32))\n    None", "InvalidOriginBinding_Kd 2:10")]
    [InlineData("struct B\n    let data: raw{self}/u8", "InvalidOriginBinding_Kd 2:15")]
    [InlineData("struct B {origin a}\n    let data: raw{a}/u8", "InvalidOriginBinding_Kd 2:15")]
    [InlineData("struct B\n    let data: raw{static}/u8", "InvalidOriginBinding_Kd 2:15")]
    [InlineData("struct B\n    let data: Option<raw{own}/u8>", "InvalidOriginBinding_Kd 2:22")]
    [InlineData("struct B\n    let data: raw{origin a}/u8", "InvalidOriginBinding_Kd 2:15")]
    [InlineData("func f(p: raw{own}/u8) => ()", "InvalidOriginBinding_Kd 1:11")]
    [InlineData("func f(q: raw/u8)\n    let p: raw{own}/u8 = q", "InvalidOriginBinding_Kd 2:12")]
    [InlineData("func f(b: ref/i32, p: raw{b}/i32) => ()", "InvalidOriginBinding_Kd 1:23")]
    public void TheOwningMarkInBracesIsOwn(string source, string records) => this.ARawLayerStatesOnlyTheOwningMark(source, records);
}
