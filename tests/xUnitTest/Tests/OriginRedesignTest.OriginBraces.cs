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
    private const string Box = "struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n";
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

    // SPEC 15.3.4: an accessor's signature introduces names, as a function's does, and its body none: a name that nothing declares is missing there.
    [Theory]
    [InlineData("() -> i32 => Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("() -> i32 => Box.size<ref/i32 during nosuch>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("() -> i32\n            return Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("() -> i32\n            return Box.size<ref/i32 during nosuch>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("(self: ref/Self during a) -> i32 => Box.size<ref/i32 during a>()", "")]
    public void AnAccessorsBodyIntroducesNothing(string getter, string records)
        => Assert.Equal(records, Unplaced(Box + "    public computed n: i32\n        get" + getter + "\n    public func size<T>() -> i32 => 0"));

    // SPEC 15.3.4, 11.4: the name that an accessor introduces is none of its Property's Type, which stands beside the accessor; the receiver is
    // visible there, and a name of a match arm in the arm's body.
    [Theory]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref/i32 during a\n        get(self: ref/Self during a) -> ref/i32 during a => self.item@ref", "MissingOriginBinding_Kd a")]
    [InlineData("contract K\n    property p: ref/i32 during a\n        get(self: ref/Self during a) -> ref/i32 during a", "MissingOriginBinding_Kd a")]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref/i32 during self\n        get() -> ref/i32 during self => self.item@ref\nfunc f(b: ref/Q) -> i32 => b.view@follow", "")]
    [InlineData("func f(o: Option<ref/i32 during s>) -> i32\n    match o\n        .Some(let p)\n            let z: ref{p}/i32 = p\n            return z@follow\n        .None => return 0", "")]
    [InlineData("func f(o: Option<ref/i32 during s>) -> i32\n    match o\n        .Some(let p)\n            func inner(y: ref/i32 during p) -> i32 => y@follow\n            return inner(p)\n        .None => return 0", "")]
    public void ANameIsVisibleInItsDeclarationAlone(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.2: a header of `origin` declarations declares the slots of a bare one, in every fragment.
    [Theory]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32", "")]
    [InlineData("struct S<T> {origin a, origin b,}\n    origin a outlives b\n    public let v: ref{a}/T\n    public let w: ref{b}/T", "")]
    [InlineData("enum E {origin s}\n    Some(ref{s}/i32)\n    None", "")]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32\nstruct S {s}\n    public let w: ref{s}/i32", "")]
    [InlineData("struct O {origin o}\n    public let v: ref{o}/i32\n    public struct I {origin i}\n        public let v: ref{i}/i32\n        public let w: ref{o}/i32", "")]
    [InlineData("struct S {origin s, origin s}\n    public let v: ref{s}/i32", "DuplicateBinding_Kd")]
    [InlineData("struct S {origin s}\n    public let v: ref{t}/i32", "MissingOriginBinding_Kd")]
    public void ABraceHeaderDeclaresItsSlots(string source, string codes)
    {
        Assert.Equal(codes, Codes(source));
        Assert.Equal(codes, Codes(source.Replace("origin s}", "s}", StringComparison.Ordinal).Replace("origin s,", "s,", StringComparison.Ordinal)));
    }

    // SPEC 15.3.4: no Origin is named `own` or `origin`, so no slot is, in either spelling of a header; a Name that begins so is free. A
    // Contract takes no header, whatever its braces hold.
    [Theory]
    [InlineData("struct H {own}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {owns}", "")]
    [InlineData("struct H {origin own}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin owns}", "")]
    [InlineData("struct H {origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origins}", "")]
    [InlineData("struct H {origin origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin origins}", "")]
    [InlineData("enum H {own}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {owns}\n    None", "")]
    [InlineData("enum H {origin own}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {origin owns}\n    None", "")]
    [InlineData("contract H {own}", "ExpectedSyntax_Kd")]
    [InlineData("contract H {owns}", "ExpectedSyntax_Kd")]
    [InlineData("contract H", "")]
    public void NoSlotIsNamedOwn(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.2, 23.1.2: a refused entry is the header's one record: the names that the header writes stay slots, and a check of the slots'
    // number rests on it. Two entries at a use are Unsupported_Kd of their own until Binding reads them (OB-N7).
    [Theory]
    [InlineData("static, a")]
    [InlineData("1, a")]
    [InlineData("a: b")]
    [InlineData("_, a")]
    [InlineData("a, b.c")]
    [InlineData("own, a")]
    [InlineData("origin, a")]
    [InlineData("origin a, b")]
    [InlineData("a, origin b")]
    [InlineData("origin a b")]
    public void ARefusedHeaderEntryIsOneRecord(string header)
    {
        var type = $"struct S {{{header}}}\n    public let v: ref/i32 during a\n";
        Assert.Equal("ExpectedSyntax_Kd", Codes(type));
        Assert.Equal("ExpectedSyntax_Kd", Codes(type + "func f(x: ref/i32, y: S{x}, z: S during x) => ()"));
        Assert.Equal("ExpectedSyntax_Kd Unsupported_Kd", Codes(type + "func f(x: ref/i32, y: ref/i32, z: S{x, y}) => ()"));
        Assert.Equal("ExpectedSyntax_Kd UnresolvedBinding_Kd", Codes(type + "func f(x: Nosuch) => ()"));
    }

    [Theory]
    [InlineData("struct S {own}\nfunc f(x: ref/i32, y: S{x}, z: S during x) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {}\nfunc f(x: ref/i32, y: S{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S<T> {own}\nfunc f(x: ref/i32, y: S<i32>{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {origin a}\n    public let v: ref{a}/i32\nstruct S {own}", "ExpectedSyntax_Kd")]
    [InlineData("struct S {own}\nstruct U\nfunc f(x: ref/i32, y: U{x}) => ()", "ExpectedSyntax_Kd InvalidOriginBinding_Kd")]
    public void ACheckOfTheSlotsRestsOnARefusedHeader(string source, string codes) => Assert.Equal(codes, Codes(source));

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

    private static string Codes(string source)
        => string.Join(' ', DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal));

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
