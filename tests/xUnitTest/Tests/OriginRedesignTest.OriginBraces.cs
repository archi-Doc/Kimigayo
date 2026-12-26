// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 15.3.1, 15.3.4, 3.3.2: Origins in braces, as Binding reads them until the plan Origin Brace Notation is whole.
public partial class OriginRedesignTest
{
    private const string Containers = "struct Pair {a, b}\nstruct Outer {o}\n    public struct In\n    public struct Own {i}\n";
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
    [InlineData("func pick<T>(a: ref/T during x) -> ref/T during x => a\nspecialize func pick<i32>(a: ref/i32 during x) -> ref/i32 during x\n    let y: ref{x}/i32 = a\n    return y\nfunc f() -> i32 => 0", "func f() -> i32 => 0")]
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

    // SPEC 9.1, 15.3.1: a struct's `Self` takes braces as the Type's own name does.
    [Fact]
    public void SelfInBracesIsTheTypeOfItsName()
    {
        const string method = "    public func f(self: ref/Self) -> {0}{self.s} => S.init(self.v)\nfunc f(v: S) -> S{v.s} => v.f()";
        Assert.Equal(Signature(method.Replace("{0}", "S", StringComparison.Ordinal)), Signature(method.Replace("{0}", "Self", StringComparison.Ordinal)));
    }

    // SPEC 3.3.2, 15.3.1: braces bind the own slot of the Type that they follow: a Type without one takes none, whatever its outer Type has.
    [Theory]
    [InlineData("func f<T>(x: ref/i32, y: ref/T{x}) -> i32 => 0", "InvalidOriginBinding_Kd T{x}")]
    [InlineData("func f(x: ref/i32, y: i32{x}) -> i32 => 0", "InvalidOriginBinding_Kd i32{x}")]
    [InlineData("func f(x: ref/i32, y: ref/Outer.In{x}) -> i32 => 0", "InvalidOriginBinding_Kd Outer.In{x}")]
    [InlineData("func f(x: ref/i32, y: ref/Pair{x}) -> i32 => 0", "InvalidOriginBinding_Kd Pair{x}")]
    [InlineData("contract K\n    func g(self: ref/Self, x: ref/i32) -> Self{x}", "InvalidOriginBinding_Kd Self{x}")]
    [InlineData("func f(x: uniq{static}/i32) -> i32 => 0", "InvalidOriginBinding_Kd uniq{static}/i32")]
    public void ATypeWithoutAnOwnSlotTakesNoBraces(string source, string records) => Assert.Equal(records, Unplaced(Containers + source));

    // What Binding does not read yet is one Unsupported_Kd at its Type, and what names it rests on that record.
    [Theory]
    [InlineData("func f<T>() -> Slice<T>{origin s} => f<T>()", "Slice<T>{origin s}")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32) -> i32 => 0", "ref{origin a}/i32 | ref{origin a}/i32")]
    [InlineData("func f(x: ref{a}/i32, y: ref{origin a}/i32) -> ref{a}/i32 => x", "ref{origin a}/i32")]
    [InlineData("func f<T>(v: ref{origin a}/Slice<T>{origin s}) -> ref{a}/Slice<T>{s} => v", "ref{origin a}/Slice<T>{origin s} | Slice<T>{origin s}")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref/i32) -> ref{a}/i32\n    origin y outlives a\n    return x", "ref{origin a}/i32")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a}/i32\n    origin a == b\n    return x", "ref{origin a}/i32 | ref{origin b}/i32")]
    [InlineData("func f(x: ref/i32) -> i32\n    let y: ref{origin a}/i32 = x\n    let z: ref{a}/i32 = y\n    return 0", "ref{origin a}/i32")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: Pair{x, y}, q: Pair{a: x}) -> i32 => 0", "Pair{x, y} | Pair{a: x}")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: Pair{a: x, a: y}, q: Pair{c: x}) -> i32 => 0", "Pair{a: x, a: y} | Pair{c: x}")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: Slice<i32>{x, y}, q: Slice<i32>{source: x}) -> i32 => 0", "Slice<i32>{x, y} | Slice<i32>{source: x}")]
    [InlineData("func f(x: ref/i32, y: ref/Outer.Own{x}) -> i32 => 0", "Outer.Own{x}")]
    [InlineData("func f() -> i32\n    let y = Option<Slice<i32>{origin a}>.None\n    return 0", "Slice<i32>{origin a}")]
    [InlineData("contract L\n    associate Item(step)\n    func next(self: uniq/Self during a) -> Self.Item{a}", "Self.Item")]
    [InlineData("contract L\n    associate Item(s, t)\n    func next(self: uniq/Self during a, x: ref/i32) -> Self.Item{a, x}", "Self.Item{a, x}")]
    [InlineData("func pick<T>(a: ref/T during x, b: ref/T during x) -> ref/T during x => a\nspecialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32\n    let y: ref{x}/i32 = a\n    return y", "x | x | x | x")]
    [InlineData("open struct B\n    public init() => ()\n    public virtual func g(self: objref/Self, a: ref/i32 during x) -> ref/i32 during x => a\nstruct D: B\n    public init(): base() => ()\n    override func g(self: objref/Self, a: ref{x}/i32) -> i32\n        let y: ref{x}/i32 = a\n        return 0", "x | x")]
    public void UnreadBracesAreUnsupportedOnce(string source, string at)
        => Assert.Equal(string.Join(" | ", at.Split(" | ").Select(static x => "Unsupported_Kd " + x)), Unplaced(Containers + source));

    // SPEC 23.1.2: the names of a malformed list are known too, and a problem beside a refused list keeps its record.
    [Theory]
    [InlineData("func f(x: ref{origin a, b}/i32) -> ref{a}/i32 => x", "DuplicateBorrowOrigin_Kd b")]
    [InlineData("func f(y: ref{a}/i32, x: owner{origin a}/i32) -> i32 => 0", "BorrowOriginSemantics_Kd {origin a}")]
    [InlineData("func f(y: ref{a}/i32, x: Slice<i32>{origin a b}) -> i32 => 0", "ExpectedSyntax_Kd b")]
    [InlineData("func f(a: ref/i32, x: ref{origin a}/i32) -> ref{a}/i32 => x", "Unsupported_Kd ref{origin a}/i32 | DuplicateBinding_Kd a")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{b}/i32) -> ref{a}/i32 => x", "Unsupported_Kd ref{origin a}/i32 | MissingOriginBinding_Kd b")]
    public void AProblemBesideRefusedBracesKeepsItsRecord(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 8.12.1, 15.3.1: a Contract has no slots, so an effect item's selector writes no Origins; a Type argument's list is read as any other.
    [Theory]
    [InlineData("Source{nosuch}", "InvalidEffectBound_Kd")]
    [InlineData("Source{a, b}", "InvalidEffectBound_Kd")]
    [InlineData("Source{origin a}", "InvalidEffectBound_Kd")]
    [InlineData("Source{x: a}", "InvalidEffectBound_Kd")]
    [InlineData("P<i32>{k}", "InvalidEffectBound_Kd")]
    [InlineData("P<Slice<i32>{origin a}>", "Unsupported_Kd")]
    public void AnEffectSelectorTakesNoBraces(string selector, string code)
    {
        const string contracts = "contract Source\n    func take(self: ref/Self) -> i32\ncontract P<T>\n    func give(self: ref/Self, v: T) -> i32\n";
        var generic = selector.StartsWith('P');
        var parent = !generic ? "Source" : selector.Contains("Slice", StringComparison.Ordinal) ? "P<Slice<i32> during static>" : "P<i32>";
        var records = DiagnosticCorpus.LocatedRecords(contracts + $"contract G: {parent}\n    effect ({selector}).{(generic ? "give" : "take")} confined\npublic func main() => ()\n");
        Assert.Equal(code, Assert.Single(records).Split(' ')[0]);
    }

    private static string Records(string source) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n"));

    // The records in source order, by their code and source text.
    private static string Unplaced(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2]}"));

    private static string Signature(string source)
    {
        var c = MinimalEmissionTest.Analyze(OneSlot + source);
        Assert.True(c.Binding.Result.IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        return string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType!).Select(x => c.Binding.HoverTypeName(x.TypeOf()!)));
    }
}
