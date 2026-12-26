// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 15.3.1, 15.3.4, 3.3.2: Origins in braces, as Binding reads them until the plan Origin Brace Notation is whole.
public partial class OriginRedesignTest
{
    private const string OneSlot = "struct S {s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";

    // One reference in braces is the Origin that `during` writes: the same Types.
    [Theory]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32 => x", "func f(x: ref/i32) -> ref/i32 during x => x")]
    [InlineData("func f(x: ref/i32 during a, y: ref{a}/i32) -> ref{a}/i32 => y", "func f(x: ref/i32 during a, y: ref/i32 during a) -> ref/i32 during a => y")]
    [InlineData("func f(a: ref/i32, p: raw/ref{a}/i32) -> raw/ref{a}/i32 => p", "func f(a: ref/i32, p: raw/(ref/i32 during a)) -> raw/(ref/i32 during a) => p")]
    [InlineData("func f(x: ref/i32, v: Slice<i32>{x}) -> Slice<i32>{x} => v", "func f(x: ref/i32, v: Slice<i32> during x) -> Slice<i32> during x => v")]
    [InlineData("func f(x: ref/i32, y: ref/i32, v: Slice<i32>{x and y}) -> Slice<i32>{x and y} => v", "func f(x: ref/i32, y: ref/i32, v: Slice<i32> during (x and y)) -> Slice<i32> during (x and y) => v")]
    [InlineData("func f(v: S{static}) -> ref{static}/i32 => v.v", "func f(v: S during static) -> ref/i32 during static => v.v")]
    [InlineData("func f(v: S) -> ref{v.s}/i32 => v.v", "func f(v: S) -> ref/i32 during v.s => v.v")]
    [InlineData("func f<s/T>(a: ref/i32, x: s{a}/T) -> i32\n    s is ref\n    0", "func f<s/T>(a: ref/i32, x: s/T during a) -> i32\n    s is ref\n    0")]
    public void AReferenceInBracesIsTheOriginOfDuring(string braces, string during)
        => Assert.Equal(Signature(during), Signature(braces));

    [Fact]
    public void ALocalAndAStoredLayerReadABraceReference()
        => Assert.Equal(string.Empty, Records(OneSlot + "func f(x: ref/i32) -> i32\n    let y: ref{x}/i32 = x\n    let z: S{x} = S.init(y)\n    return z.v@follow"));

    // SPEC 15.3.4: braces introduce no name, so an unbound one is missing, wherever the Type stands.
    [Theory]
    [InlineData("func f(x: ref{y}/i32) -> i32 => 0", "MissingOriginBinding_Kd 1:15 y")]
    [InlineData("func f(x: ref/i32) -> ref{y}/i32 => x", "MissingOriginBinding_Kd 1:27 y")]
    [InlineData("func f(x: ref/i32) -> i32\n    let y: ref{nosuch}/i32 = x\n    return 0", "MissingOriginBinding_Kd 2:16 nosuch")]
    [InlineData("struct Q\n    public let v: ref{nosuch}/i32", "MissingOriginBinding_Kd 2:23 nosuch, the Type, which writes no Origin header")]
    public void AnUnboundBraceNameIsMissing(string source, string records) => Assert.Equal(records, Records(source));

    private static string Records(string source) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n"));

    private static string Signature(string source)
    {
        var c = MinimalEmissionTest.Analyze(OneSlot + source);
        Assert.True(c.Binding.Result.IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        return string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType!).Select(x => c.Binding.HoverTypeName(x.TypeOf()!)));
    }
}
