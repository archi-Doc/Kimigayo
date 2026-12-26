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
    private const string TwoSlots = "struct Pair {origin a, origin b}\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\n";
    private const string Inherited = "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Bare\n        public let q: ref{o}/i32\n    public struct Own {origin i}\n        public let n: ref{i}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, m: ref{o}/i32)\n            self.n = n\n            self.m = m\n        OWN\n    public struct Two {origin i, origin j}\n        public let n: ref{i}/i32\n        public let l: ref{j}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, l: ref{j}/i32, m: ref{o}/i32)\n            self.n = n\n            self.l = l\n            self.m = m\n        TWO\n    OUTER\n";
    private const string Projected = "contract Src\n    associate Item\nstruct Box<T>\n    public let v: T\n";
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
    // number rests on it.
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
        Assert.Equal("ExpectedSyntax_Kd", Codes(type + "func f(x: ref/i32, y: ref/i32, z: S{x, y}, w: S{a: x, b: y}) => ()"));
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

    // SPEC 15.3.1, 15.4: an entry fills the slot that it names, in any order; a slot that braces leave unwritten is omitted as one of a Type without
    // braces is, by its position's rule. The order of a header is no API (15.3.2): the same uses fit the header written the other way round.
    [Theory]
    [InlineData("func f(x: ref/i32, p: Pair{a: x}) -> ref{x}/i32 => p.left", "")]
    [InlineData("func f(x: ref/i32, p: Pair{a: x}) -> ref{x}/i32 => p.right", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: Pair{b: y, a: x}) -> ref{y}/i32 => p.right", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: Pair{b: y, a: x}) -> ref{y}/i32 => p.left", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> Pair{a: x, b: y} => Pair.init(x, y)", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> Pair{a: y, b: x} => Pair.init(x, y)", "UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32) -> Pair{a: x} => Pair.init(x, x)", "")]
    [InlineData("func f(q: Pair) -> Pair{a: q.a} => q@move", "MissingOriginBinding_Kd")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> Pair{a: x and y, b: x and y} => Pair.init(x, y)", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> Pair{a: x and y, b: y} => Pair.init(x, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(p: Pair{a: static, b: static}) -> ref{static}/i32 => p.right", "")]
    [InlineData("func f(p: Pair{a: static}) -> ref{static}/i32 => p.right", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: ref{x}/Pair{a: y, b: y}) -> ref{y}/i32 => p.left", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32, p: ref{x}/Pair{a: y, b: x}) -> ref{y}/i32 => p.right", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, p: owner/Pair{a: x}, q: (Pair{b: x})) -> ref{x}/i32 => q.right", "")]
    [InlineData("func f(x: ref/i32, p: owner/Pair{a: x}, q: (Pair{b: x})) -> ref{x}/i32 => q.left", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, y: ::Pair{b: x}, z: Pair{b: x}?, w: [2 of Pair{a: x}]) -> ref{x}/i32 => y.right", "")]
    [InlineData("func f(x: ref/i32, y: ::Pair{b: x}) -> ref{x}/i32 => y.left", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{y}/i32\n    let p: Pair{a: x} = Pair.init(x, y)\n    return p.right", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> i32\n    let p: Pair{a: x} = Pair.init(y, y)\n    return p.left@follow", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32\n    let one: i32 = 1\n    let p: Pair{a: x} = Pair.init(x, one@ref)\n    return p.right", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self, x: ref/i32, y: ref/i32, p: Pair{a: x, b: y}) -> i32\nstruct S\n    Self is K\n    public func m(self: ref/Self, x: ref/i32, y: ref/i32, p: Pair{b: y, a: x}) -> i32 => 0", "")]
    [InlineData("contract K\n    func m(self: ref/Self, x: ref/i32, y: ref/i32, p: Pair{a: x, b: y}) -> ref{x}/i32\nstruct S\n    Self is K\n    public func m(self: ref/Self, x: ref/i32, y: ref/i32, p: Pair{b: y, a: x}) -> ref{y}/i32 => p.right", "IncompatibleContractImplementation_Kd")]
    [InlineData(Projected + "func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair>\n    return 0", "InvalidConstraint_Kd MissingOriginBinding_Kd")]
    public void EntriesFillTheSlotsTheyName(string source, string codes)
    {
        Assert.Equal(codes, Codes(TwoSlots + source));
        Assert.Equal(codes, Codes(TwoSlots.Replace("{origin a, origin b}", "{origin b, origin a}", StringComparison.Ordinal) + source));
    }

    [Fact]
    public void TheOrderOfEntriesIsNoPartOfTheType()
    {
        const string source = "func f(x: ref/i32, y: ref/i32, p: Pair{b: y, a: x}) -> Pair{b: y, a: x} => p@move";
        var types = Signature(TwoSlots + source);
        Assert.EndsWith("Pair{a = x, b = y}, Pair{a = x, b = y}", types, StringComparison.Ordinal);
        Assert.Equal(types, Signature(TwoSlots + source.Replace("{b: y, a: x}", "{a: x, b: y}", StringComparison.Ordinal)));
    }

    // SPEC 15.3.3, 15.6.1: a Type written in an expression is formed once, whether braces fill its last slot or inference does, under a transparent
    // layer too: a header's relation that its slots do not fulfil is one record.
    [Theory]
    [InlineData("Nest{a: x, b: x, c: x}", "")]
    [InlineData("Nest{a: x, b: y, c: y}", "UnprovenOriginRelation_Kd")]
    [InlineData("owner/Nest{a: x, b: y, c: y}", "UnprovenOriginRelation_Kd")]
    [InlineData("(Nest{a: x, b: y, c: y})", "UnprovenOriginRelation_Kd")]
    [InlineData("Nest{a: x, c: x}", "")]
    [InlineData("Nest{a: x, c: y}", "UnprovenOriginRelation_Kd")]
    [InlineData("owner/(Nest{a: x, c: y})", "UnprovenOriginRelation_Kd")]
    public void ATypeWhoseSlotsAreFilledIsFormedOnce(string type, string codes)
        => Assert.Equal(codes, Codes("struct Nest {origin a, origin b, origin c}\n    origin a outlives b\n    origin b outlives c\n    public let l: ref{a}/i32\n    public let m: ref{b}/i32\n    public let r: ref{c}/i32\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    let z = Option<{0}>.None\n    return 0".Replace("{0}", type, StringComparison.Ordinal)));

    // SPEC 15.3.1, last paragraph: a list that does not fit the slots of its Type's own header is one record at the Type.
    [Theory]
    [InlineData("Pair{x, y}")]
    [InlineData("Pair{x}")]
    [InlineData("Pair{a: x, a: y}")]
    [InlineData("Pair{a: x, b: y, a: x}")]
    [InlineData("Pair{c: x}")]
    [InlineData("Pair{a: x, c: y}")]
    [InlineData("Pair{c: x, a: x, a: x}")]
    [InlineData("Slice<i32>{x, y}")]
    [InlineData("Slice<i32>{source: x}")]
    [InlineData("S{s: x}")]
    [InlineData("i32{a: x}")]
    [InlineData("T{a: x}")]
    [InlineData("Outer.Bare{y}")]
    [InlineData("Outer.Two{i: y, o: y}")]
    [InlineData("Outer.Own{o: y}")]
    public void AListThatFitsNoSlotIsOneRecord(string type)
        => Assert.Equal($"InvalidOriginBinding_Kd {type}", Unplaced(OneSlot + TwoSlots + Inner("\n", string.Empty) + $"func f<T>(x: ref/i32, y: ref/i32, p: {type}) -> i32 => 0"));

    // SPEC 23.1.2: each entry fails alone, and a list that does not fit fails beside them.
    [Theory]
    [InlineData("Pair{a: nosuch}", "MissingOriginBinding_Kd nosuch")]
    [InlineData("Pair{a: nosuch, b: other}", "MissingOriginBinding_Kd nosuch | MissingOriginBinding_Kd other")]
    [InlineData("Pair{c: nosuch}", "InvalidOriginBinding_Kd Pair{c: nosuch} | MissingOriginBinding_Kd nosuch")]
    [InlineData("Pair{a: x, b: x.c}", "InvalidOriginBinding_Kd x.c")]
    public void EachEntryFailsAlone(string type, string records)
        => Assert.Equal(records, Unplaced(TwoSlots + $"func f(x: ref/i32, y: ref/i32, p: {type}) -> i32 => 0"));

    // SPEC 15.3.1 Path segments, 9.7.2: braces fill the slots of the header that their name denotes, never an inherited one, which the environment
    // gives or the position completes; what the braces on `Self` leave unwritten keeps the binding that `Self` has.
    [Theory]
    [InlineData("OWN", "public func g(self: ref/Self, x: ref/i32) -> Self{x} => Own.init(x, self.m)", "")]
    [InlineData("OWN", "public func g(self: ref/Self, x: ref/i32) -> Self{x} => Own.init(x, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("TWO", "public func g(self: ref/Self, x: ref/i32) -> Self{i: x} => Two.init(x, self.l, self.m)", "")]
    [InlineData("TWO", "public func g(self: ref/Self, x: ref/i32) -> Self{i: x} => Two.init(x, x, self.m)", "UnprovenOriginRelation_Kd")]
    [InlineData("TWO", "public func g(self: ref/Self, x: ref/i32) -> Self{i: x} => Two.init(x, self.l, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("OWN", "public func g(self: ref/Self, x: ref/i32) -> Self{o: x} => $abort(\"no\")", "InvalidOriginBinding_Kd")]
    [InlineData("OUTER", "public func g(self: ref/Self, x: ref/i32) -> Own{x} => Own.init(x, self.r)", "")]
    [InlineData("OUTER", "public func g(self: ref/Self, x: ref/i32) -> Own{x} => Own.init(x, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("\n", "func f(y: ref/i32, w: Outer.Own{y}) -> ref{y}/i32 => w.n", "")]
    [InlineData("\n", "func f(y: ref/i32, w: Outer.Own{y}) -> ref{y}/i32 => w.m", "UnprovenOriginRelation_Kd")]
    [InlineData("\n", "func f(y: ref/i32, w: Outer.Two{j: y}) -> ref{y}/i32 => w.l", "")]
    [InlineData("\n", "func f(y: ref/i32, w: Outer.Two{j: y}) -> ref{y}/i32 => w.n", "UnprovenOriginRelation_Kd")]
    [InlineData("\n", "func f(y: ref/i32) -> Outer.Own{y} => Outer.Own.init(y, y)", "")]
    [InlineData("\n", "struct H {origin h}\n    public let w: Option<Outer.Own{h}>", "MissingOriginBinding_Kd")]
    [InlineData("\n", Projected + "func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Outer.Own{y}>\n    return 0", "InvalidConstraint_Kd MissingOriginBinding_Kd")]
    public void BracesFillTheOwnSlotsOfTheirName(string place, string source, string codes) => Assert.Equal(codes, Codes(Inner(place, source)));

    // SPEC 15.3.2, 15.4.2: storage, a specification, a formation Type and a base need every slot; static storage gives `static` to one that braces leave.
    [Theory]
    [InlineData("struct H {origin h}\n    public let p: Pair{a: h, b: h}", "")]
    [InlineData("struct H {origin h}\n    public let p: Pair{a: h}", "MissingOriginBinding_Kd Pair{a: h}")]
    [InlineData("enum E {origin h}\n    Some(Pair{b: h, a: h})\n    None", "")]
    [InlineData("enum E {origin h}\n    Some(Pair{b: h})\n    None", "MissingOriginBinding_Kd Pair{b: h}")]
    [InlineData("group G\n    public let p: Option<Pair{a: static}> = .None", "")]
    [InlineData("struct H\n    let v: i32\n    public computed p: Pair{a: self, b: self}\n        get() -> Pair{a: self, b: self} => Pair.init(self.v@ref, self.v@ref)", "")]
    [InlineData("contract L\n    associate Item\nstruct H {origin h}\n    Self is L\n    associate Item is Pair{a: h, b: h}\n    public let v: ref{h}/i32", "")]
    [InlineData("contract L\n    associate Item\nstruct H {origin h}\n    Self is L\n    associate Item is Pair{a: h}\n    public let v: ref{h}/i32", "MissingOriginBinding_Kd Pair{a: h}")]
    [InlineData(Projected + "contract L\n    associate V{origin s} is Src for Pair{a: s, b: static}", "")]
    [InlineData(Projected + "contract L\n    associate V{origin s} is Src for Pair{a: s}", "MissingOriginBinding_Kd Pair{a: s}")]
    [InlineData("open struct B {origin a, origin b}\n    public init(v: ref{a}/i32, w: ref{b}/i32) => ()\nstruct D {origin z}: B{b: z, a: z}\n    public init(v: ref{z}/i32): base(v, v) => ()", "")]
    [InlineData("open struct B {origin a, origin b}\n    public init(v: ref{a}/i32, w: ref{b}/i32) => ()\nstruct D {origin z}: B{b: z}\n    public init(v: ref{z}/i32): base(v, v) => ()", "MissingOriginBinding_Kd B{b: z}")]
    public void StorageNeedsEverySlot(string source, string records) => Assert.Equal(records, Unplaced(TwoSlots + source));

    // SPEC 15.3.4, 15.4.2: in a nested signature's input and in a Constraint, a Contract's requirement included, a slot that braces leave unwritten is
    // completed by a rule that Binding does not have yet (temporary: OB-N8); in a Constraint that is an own slot of the name alone, and a Type
    // without braces needs complete information.
    [Theory]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x}) -> i32) -> i32 => 0", "Unsupported_Kd Pair{a: x}")]
    [InlineData("func f(x: ref/i32, cb: (owner/(Pair{a: x})) -> i32) -> i32 => 0", "Unsupported_Kd owner/(Pair{a: x})")]
    [InlineData("func f(x: ref/i32, cb: (Outer.Own{x}) -> i32) -> i32 => 0", "Unsupported_Kd Outer.Own{x}")]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x, b: x}) -> i32) -> i32 => 0", "")]
    [InlineData("struct H {origin k}\n    public let cb: (Pair{a: k}) -> i32", "Unsupported_Kd Pair{a: k}")]
    [InlineData("func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair{a: y}>\n    return 0", "Unsupported_Kd Pair{a: y}")]
    [InlineData("func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<owner/(Pair{a: y})>\n    return 0", "Unsupported_Kd owner/(Pair{a: y})")]
    [InlineData("func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair{a: y, b: static}>\n    return 0", "")]
    [InlineData("contract L\n    associate Item is Pair{a: static}", "Unsupported_Kd Pair{a: static}")]
    [InlineData("contract L\n    associate Item is Pair{a: static, b: static}", "")]
    public void WhatBracesLeaveIsUnsupportedOnce(string source, string records) => Assert.Equal(records, Unplaced(TwoSlots + Inner("\n", string.Empty) + Projected + source));

    // SPEC 15.3.1: a Contract, a group and a length have no slots: no list on their names passes in silence.
    [Theory]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T>(t: T) -> i32\n    T is K{static}\n    return 0", "PrerequisiteUnavailable_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T>(t: T) -> i32\n    T is K{a: static, b: static}\n    return 0", "PrerequisiteUnavailable_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nstruct S\n    Self is K{a: static, b: static}\n    public func m(self: ref/Self) -> i32 => 0", "PrerequisiteUnavailable_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\ncontract L: K{a: static, b: static}", "InvalidConstraint_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\n    func g(self: ref/Self) -> Self{a: static}", "InvalidOriginBinding_Kd")]
    [InlineData("group G\n    public func h() -> i32 => 0\nfunc f(y: G{a: static}) -> i32 => 0", "UnresolvedBinding_Kd")]
    [InlineData("func w<length N>(x: [N of i32]) -> i32 => 0\nfunc f<length N>(y: [N of i32]) -> i32 => w<N{static}>(y)", "PrerequisiteUnavailable_Kd")]
    [InlineData("func w<length N>(x: [N of i32]) -> i32 => 0\nfunc f<length N>(y: [N of i32]) -> i32 => w<N{a: static, b: static}>(y)", "PrerequisiteUnavailable_Kd")]
    [InlineData("func f<length N>(y: [N{static} of i32]) -> i32 => 0", "ExpectedSyntax_Kd")]
    public void AListOnANameWithoutSlotsIsRefused(string source, string code) => Assert.Contains(code, Codes(source), StringComparison.Ordinal);

    // What Binding does not read yet is one Unsupported_Kd at its Type, and what names it rests on that record.
    [Theory]
    [InlineData("func f<T>() -> Slice<T>{origin s} => f<T>()", "Slice<T>{origin s}")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32) -> i32 => 0", "ref{origin a}/i32 | ref{origin a}/i32")]
    [InlineData("func f(x: ref{a}/i32, y: ref{origin a}/i32) -> ref{a}/i32 => x", "ref{origin a}/i32")]
    [InlineData("func f<T>(v: ref{origin a}/Slice<T>{origin s}) -> ref{a}/Slice<T>{s} => v", "ref{origin a}/Slice<T>{origin s} | Slice<T>{origin s}")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref/i32) -> ref{a}/i32\n    origin y outlives a\n    return x", "ref{origin a}/i32")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a}/i32\n    origin a == b\n    return x", "ref{origin a}/i32 | ref{origin b}/i32")]
    [InlineData("func f(x: ref/i32) -> i32\n    let y: ref{origin a}/i32 = x\n    let z: ref{a}/i32 = y\n    return 0", "ref{origin a}/i32")]
    [InlineData("func f() -> i32\n    let y = Option<Slice<i32>{origin a}>.None\n    return 0", "Slice<i32>{origin a}")]
    [InlineData("contract L\n    associate Item(step)\n    func next(self: uniq/Self during a) -> Self.Item{a}", "Self.Item")]
    [InlineData("contract L\n    associate Item(s, t)\n    func next(self: uniq/Self during a, x: ref/i32) -> Self.Item{a, x}", "Self.Item")]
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

    // The Type `Outer` with nested Types and `member` at one of its three places, or after it.
    private static string Inner(string place, string member)
        => (place == "\n" ? Inherited + member : Inherited.Replace(place, member, StringComparison.Ordinal)).Replace("        OWN\n", string.Empty, StringComparison.Ordinal)
            .Replace("        TWO\n", string.Empty, StringComparison.Ordinal).Replace("    OUTER\n", string.Empty, StringComparison.Ordinal);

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
