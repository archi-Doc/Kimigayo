// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.1, 15.3.4, 3.3.2: Origins in braces, as Binding reads them until the plan Origin Brace Notation is whole.
public partial class OriginRedesignTest
{
    private const string Containers = "struct Pair {origin a, origin b}\nstruct Outer {origin o}\n    public struct In\n    public struct Own {origin i}\n";
    private const string TwoSlots = "struct Pair {origin a, origin b}\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\n";
    private const string Inherited = "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Bare\n        public let q: ref{o}/i32\n    public struct Own {origin i}\n        public let n: ref{i}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, m: ref{o}/i32)\n            self.n = n\n            self.m = m\n        OWN\n    public struct Two {origin i, origin j}\n        public let n: ref{i}/i32\n        public let l: ref{j}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, l: ref{j}/i32, m: ref{o}/i32)\n            self.n = n\n            self.l = l\n            self.m = m\n        TWO\n    OUTER\n";
    private const string Projected = "contract Src\n    associate Item\nstruct Box<T>\n    public let v: T\n";
    private const string ItemOfSlots = "contract Src\n    associate Item\nstruct Cu {origin c}\n    public let v: ref{c}/i32\n    public init(v: ref{c}/i32) => self.v = v\nstruct M {origin w}\n    Self is Src\n    associate Item is Cu{w}\n    public let u: ref{w}/i32\n";
    private const string Box = "struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n";
    private const string Based = "open struct El {origin o}\n    public init() => ()\n    public struct Mark\n        public let r: ref{o}/i32\n        public init(r: ref{o}/i32) => self.r = r\n    public enum Kind\n        No\n        So(ref{o}/i32)\nopen struct He {origin d} : El{d}\n    public init() : base() => ()\n";
    private const string Constrained = "contract Src\n    associate Item\ncontract Marker\ncontract Shown\ncontract K<X>\nstruct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Pair {origin a, origin b}\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\nstruct Box<X>\n    public let n: i32\n    public init(n: i32) => self.n = n\n";
    private const string Copied = "struct Cur {origin at}\n    Self is Copy\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Pair {origin a, origin b}\n    Self is Copy\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\nstruct Kept {origin s}\n    Self is Copy\n    s outlives static\n    public let p: Option<ref{s}/i32>\n    public init(p: Option<ref{s}/i32>) => self.p = p\nfunc need<T is Owned>(t: T) -> () => ()\nfunc size(c: Cur, v: ref/i32) -> i32 => v@follow\n" + LocalOriginClauseTest.OverType + LocalOriginClauseTest.EqlType;
    private const string Lowered = "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Con {origin at}\n    public let put: (ref{at}/i32) -> i32\n    public init(put: (ref{at}/i32) -> i32) => self.put = put@move\nstruct Inv {origin at}\n    public let both: (ref{at}/i32) -> ref{at}/i32\n    public init(both: (ref{at}/i32) -> ref{at}/i32) => self.both = both@move\nfunc invS() -> Inv{static} => Inv.init(func [] (z: ref{static}/i32) -> ref{static}/i32 => z)\nfunc invOf(q: ref/i32) -> Inv{q} => Inv.init(func [] (z) => z)\nfunc putS(c: Cur{static}) -> i32 => 0\nfunc bothS(c: Inv{static}) -> i32 => 0\nfunc pass<T>(t: T) -> T => t@move\n" + LocalOriginClauseTest.OverType + LocalOriginClauseTest.EqlType +
        "contract Src\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nstruct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> i32 => 1\n";

    private const string Asked = "func owns<T is Owned>(t: T) -> i32\n    return 0\nfunc same<T is Option<(ref{static}/i32, ref{static}/i32)>>(t: T) -> i32\n    return 0\n" +
        "func cb<F is Callable<(ref/i32) -> (ref{static}/i32, ref{static}/i32)>>(f: F) -> i32\n    return 0\nfunc fit(x: Option<(ref{static}/i32, ref{static}/i32)>) -> i32 => 0\n";

    private const string AboveStatic = "struct R {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n" +
        "struct H<T>\n    Self is Src\n    public var v: Option<T>\n    public init() => self.v = .None\n    public func read(self: ref/Self) -> i32 => 1\n" +
        "struct Q {origin s}\n    s outlives static\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
        "struct E {origin s}\n    s outlives static\n    static outlives s\n    public let v: ref{s}/i32\nstruct Pair {origin a, origin b}\n    a outlives b\n    b outlives a\n    public let l: ref{a}/i32\n    public let r: ref{b}/i32\n";

    private const string Segments = "struct Outer {origin o}\n    public contract K\n        func take(self: ref/Self) -> i32\nstruct Slot {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func one() -> i32 => 1\nstruct Cursor<T> {origin at}\n    public let v: ref{at}/T\n    public init(v: ref{at}/T) => self.v = v\n";
    private const string OneSlot = "struct S {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";
    private const string InvariantAsked = "struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref/i32) -> Inv<ref{v}/i32> => Inv.init()\n" +
        "func run<F is Callable<owner, (ref/i32) -> Inv<ref{v}/i32>>>(g: F, v: ref/i32) -> i32\n    return 0\nfunc f(a: ref/i32, b: ref/i32) -> i32\n    a outlives b\n    var s = a\n";

    // SPEC 15.3.1: a reference in braces is the Origin that it names, at a borrow, in a raw target, on a Type and under a binder: the Types of `f`.
    [Theory]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32 => x", "ref{x}/i32, ref{x}/i32")]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "ref{a}/i32, ref{a}/i32, ref{a}/i32")]
    [InlineData("func f(a: ref/i32, p: raw/ref{a}/i32) -> raw/ref{a}/i32 => p", "ref{a}/i32, raw/ref{a}/i32, raw/ref{a}/i32")]
    [InlineData("func f(x: ref/i32, v: Slice<i32>{x}) -> Slice<i32>{x} => v", "ref{x}/i32, Kimi.Slice<i32>{x}, Kimi.Slice<i32>{x}")]
    [InlineData("func f(x: ref/i32, y: ref/i32, v: Slice<i32>{x and y}) -> Slice<i32>{x and y} => v", "ref{x}/i32, ref{y}/i32, Kimi.Slice<i32>{x and y}, Kimi.Slice<i32>{x and y}")]
    [InlineData("func f(v: S{static}) -> ref{static}/i32 => v.v", "S{static}, ref{static}/i32")]
    [InlineData("func f(v: S) -> ref{v.s}/i32 => v.v", "S{v.s}, ref{v.s}/i32")]
    [InlineData("func pick<T>(a: ref/T) -> ref{a}/T => a\nspecialize func pick<i32>(a: ref/i32) -> ref{a}/i32\n    let y: ref{a}/i32 = a\n    return y\nfunc f() -> i32 => 0", "i32")]
    [InlineData("func f<s/T>(a: ref/i32, x: s{a}/T) -> i32\n    s is ref\n    0", "ref{a}/i32, s{a}/T, i32")]
    public void AReferenceInBracesIsTheOriginItNames(string source, string types) => Assert.Equal(types, Signature(source));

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
    [InlineData("() => Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("()\n            return Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("(self: ref/Self) => Box.size<ref{self}/i32>()", "")]
    public void AnAccessorsBodyIntroducesNothing(string getter, string records)
        => Assert.Equal(records, Unplaced(Box + "    public computed n: i32\n        get" + getter + "\n    public func size<T>() -> i32 => 0"));

    // SPEC 15.3.4, 11.4: the name that an accessor introduces is none of its Property's Type, which stands beside the accessor; the receiver is
    // visible there, and a name of a match arm in the arm's body.
    [Theory]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref{a}/i32\n        get(self: ref/Self) => self.item@ref", "MissingOriginBinding_Kd a")]
    [InlineData("contract K\n    property p: ref{a}/i32\n        get(self: ref/Self)", "MissingOriginBinding_Kd a")]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref{self}/i32\n        get() => self.item@ref\nfunc f(b: ref/Q) -> i32 => b.view@follow", "")]
    [InlineData("func f(o: Option<ref/i32>) -> i32\n    match o\n        .Some(let p)\n            let z: ref{p}/i32 = p\n            return z@follow\n        .None => return 0", "")]
    [InlineData("func f(o: Option<ref/i32>) -> i32\n    match o\n        .Some(let p)\n            let inner = func [] (y: ref{p}/i32) -> i32 => y@follow\n            return inner(p)\n        .None => return 0", "")]
    public void ANameIsVisibleInItsDeclarationAlone(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4: a signature declares its Origins in its header with `origin a` and names them with `a`; an omitted one is named by its input. For each signature
    // with a Type: its Names in order and its Types; then the program's records.
    [Theory]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32 => x", ": ref{x}/i32, ref{x}/i32\n")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{x}/i32 => y", ": ref{x}/i32, ref{y}/i32, ref{x}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x", "a: ref{a}/i32, ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self) -> ref{self}/i32 => self.v@ref", ": i32, none\n: ref{self}/Box, ref{self}/i32\n")]
    [InlineData("func inner {origin b} (x: ref/ref{b}/i32) -> ref{b}/i32 => x@follow", "b: ref{x}/ref{b}/i32, ref{b}/i32\n")]
    [InlineData("func outer {origin b} (x: ref/ref{b}/i32) -> ref{b}/ref{b}/i32 => x", "b: ref{x}/ref{b}/i32, ref{b}/ref{b}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(c: Cursor) -> ref{c.at}/i32 => c.item", ": ref{at}/i32, none\n: Cursor{c.at}, ref{c.at}/i32\n")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(c: Cursor, r: ref/i32) -> ref{c.at}/i32 => r", ": ref{at}/i32, none\n: Cursor{c.at}, ref{r}/i32, ref{c.at}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("struct J {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc f(p: ref/i32, q: ref/i32) -> J{a: p, b: p and q} => J.init(p, q)", ": ref{a}/i32, ref{b}/i32, none\n: ref{p}/i32, ref{q}/i32, J{a: p, b: p and q}\n")]
    [InlineData("func f {origin a} (x: Option<ref{a}/i32>) -> Option<ref{a}/i32> => x", "a: Kimi.Option<ref{a}/i32>, Kimi.Option<ref{a}/i32>\n")]
    [InlineData("func f {origin a} (x: (ref{a}/i32, [2 of ref{a}/i32])) -> ref{a}/i32 => x.0", "a: (ref{a}/i32, [2 of ref{a}/i32]), ref{a}/i32\n")]
    [InlineData("func f<s/T> {origin a} (x: s{a}/T) -> s{a}/T\n    s is owner or ref\n    return x@move", "a: s{a}/T, s{a}/T\n")]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32, v: ref{a}/i32) -> i32 => cb(v)", "a: (ref{a}/i32,) -> i32, ref{a}/i32, i32\n")]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32, v: ref{a}/i32, w: ref/i32) -> i32 => cb(w)", "a: (ref{a}/i32,) -> i32, ref{a}/i32, ref{w}/i32, i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f {origin a} (make: () -> ref{a}/i32) -> ref{a}/i32 => make()", "a: () -> ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Keep {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref/i32)\n        item outlives at\n        self.item = item", ": ref{item}/i32, none\n")]
    [InlineData("contract Lender\n    func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32 => self.v@ref", ": ref{self}/Self, ref{other}/i32, ref{self}/i32\n: i32, none\n: ref{self}/Box, ref{other}/i32, ref{self}/i32\n")]
    [InlineData("contract Lender\n    func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self, other: ref/i32) -> ref{other}/i32 => other", ": ref{self}/Self, ref{other}/i32, ref{self}/i32\n: i32, none\n: ref{self}/Box, ref{other}/i32, ref{other}/i32\nIncompatibleContractImplementation_Kd")]
    [InlineData("contract Lender\n    func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32 => self.v@ref\nfunc through<T>(x: ref/T, y: ref/i32) -> ref{x}/i32\n    T is Lender\n    return x.lend(y)", ": ref{self}/Self, ref{other}/i32, ref{self}/i32\n: i32, none\n: ref{self}/Box, ref{other}/i32, ref{self}/i32\n: ref{x}/T, ref{y}/i32, ref{x}/i32\n")]
    [InlineData("struct Box<T>\n    let item: T\n    public init(item: T) => self.item = item@move\n    public computed view: ref{self}/T\n        get(self: ref/Self) => self.item@ref", ": T, none\n: ref{self}/Box<T>, none, ref{self}/T\n")]
    [InlineData("contract View\n    property item: ref{self}/i32\n        get(self: ref/Self)\nstruct Box\n    Self is View\n    let v: i32\n    public init(v: i32) => self.v = v\n    public computed item: ref/i32\n        get() => self.v@ref", ": ref{self}/Self, none, ref{self}/i32\n: i32, none\n: none, none, ref{self}/i32\n")]
    [InlineData("struct Box\n    var v: i32\n    public init(v: i32) => self.v = v\n    public computed n: i32\n        get() => self.v\n        set(value: i32) => self.v = value\n    public computed r: ref/i32\n        get() => self.v@ref\n        set(value: ref/i32) => self.v = value@follow", ": i32, none\n: none, none, i32\n: none, i32, none\n: none, none, ref{self}/i32\n: none, ref{value}/i32, none\n")]
    [InlineData("func longer(x: ref/i32, y: ref/i32) -> ref{y}/i32\n    x outlives y\n    return x", ": ref{x}/i32, ref{y}/i32, ref{y}/i32\n")]
    [InlineData("func longer(x: ref/i32, y: ref/i32) -> ref{y}/i32 => x", ": ref{x}/i32, ref{y}/i32, ref{y}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32\n    let z: ref{x}/i32 = x\n    return z", ": ref{x}/i32, ref{x}/i32\n")]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32\n    func inner(y: ref{x}/i32) -> ref{x}/i32 => y\n    return inner(x)", ": ref{x}/i32, ref{x}/i32\n: ref{x}/i32, ref{x}/i32\n")]
    [InlineData("open struct Base\n    public let v: i32\n    public init(v: i32) => self.v = v\n    public virtual func at(self: objref/Self) -> ref{self}/i32 => self.v@ref\nstruct Derived : Base\n    public init(v: i32) : base(v) => ()\n    override func at(self: objref/Self) -> ref/i32 => self.v@ref", ": i32, none\n: objref{self}/Base, ref{self}/i32\n: i32, none\n: objref{self}/Derived, ref{self}/i32\n")]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32, v: Option<ref{a}/i32>) -> i32 => 0\nfunc count(x: ref/i32) -> i32 => x@follow\nfunc run() -> i32 => f(count, .None)", "a: (ref{a}/i32,) -> i32, Kimi.Option<ref{a}/i32>, i32\n: ref{x}/i32, i32\n: i32\n")]
    [InlineData("func f<T>(x: ref/i32, y: T) -> i32\n    T is ref{x}/i32\n    return 0", ": ref{x}/i32, T, i32\n")]
    public void ASignatureDeclaresItsOrigins(string source, string formed) => Assert.Equal(formed, Formed(source));

    // SPEC 15.3.4: references may precede a declaration, so the names' order, that of the declarations, decides nothing.
    [Theory]
    [InlineData("func f {origin b, origin a} (x: ref{a and b}/i32, y: ref{b}/i32, z: ref{a}/i32) -> ref{a and b}/i32 => x\nfunc g(p: ref/i32, q: ref/i32) -> ref{p and q}/i32 => f(p, p, q)", "")]
    [InlineData("func f {origin b, origin a} (x: ref{a and b}/i32, y: ref{b}/i32, z: ref{a}/i32) -> ref{a and b}/i32 => x\nfunc h(p: ref/i32, q: ref/i32) -> ref{p}/i32 => f(p, p, q)", "UnprovenOriginRelation_Kd")]
    public void TheOrderOfTheNamesDecidesNothing(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4, Nested signatures: a Name of the header is one fixed Origin for every call in a Function Type too, also where no other place names it.
    [Theory]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32) -> i32 => 0\nfunc count(x: ref/i32) -> i32 => x@follow\nfunc run() -> i32 => f(count)", "")]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32, w: ref/i32) -> i32 => cb(w)", "UnprovenOriginRelation_Kd")]
    [InlineData("func f {origin k} (cb: (Cursor{k}) -> i32) -> i32 => 0\nfunc count(x: Cursor) -> i32 => 0\nfunc run() -> i32 => f(count)\nstruct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item", "")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f {origin k} (cb: (Cursor{k}) -> i32, w: ref/i32) -> i32 => cb(Cursor.init(w))", "UnprovenOriginRelation_Kd")]
    [InlineData("func link {origin a} (sink: (ref{a}/i32) -> i32, src: () -> ref{a}/i32) -> i32 => sink(src())\nfunc f {origin p, origin q} (sink: (ref{p}/i32) -> i32, src: () -> ref{q}/i32) -> i32\n    q outlives p\n    return link(sink@move, src@move)", "")]
    [InlineData("func link {origin a} (sink: (ref{a}/i32) -> i32, src: () -> ref{a}/i32) -> i32 => sink(src())\nfunc f {origin p, origin q} (sink: (ref{p}/i32) -> i32, src: () -> ref{q}/i32) -> i32 => link(sink@move, src@move)", "UnprovenOriginContract_Kd")]
    public void AHeadersNameInAFunctionTypeIsTheSignatures(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4, 23.1.2: a signature declares each name once. Every further declaration is one record that names the first, which references bind to.
    [Theory]
    [InlineData("func f {origin a, origin a} (x: ref{a}/i32, y: ref{a}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:26 a, first declaration")]
    [InlineData("func f {origin a, origin a, origin a} (x: ref{a}/i32, y: ref{a}/i32, z: ref{a}/i32) -> ref{a}/i32 => x", "DuplicateBinding_Kd 1:26 a, first declaration | DuplicateBinding_Kd 1:36 a, first declaration")]
    [InlineData("func f {origin a, origin a} (x: ref{a}/i32, y: ref{a}/i32, z: ref{nosuch}/i32) -> i32\n    let w: i32 = true\n    return w", "DuplicateBinding_Kd 1:26 a, first declaration | MissingOriginBinding_Kd 1:67 nosuch | TypeMismatch_Kd 2:18 true")]
    public void ARepeatedDeclarationIsOneRecord(string source, string records) => Assert.Equal(records, Records(source));

    // SPEC 15.3.4, 7.2.3, 23.1.2: a declared Origin hides no visible Origin, parameter or local. The Name is one record that relates what it would hide,
    // and references to it rest.
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/i32, w: ref{a}/i32) -> i32\n    func inner {origin a} (y: ref{a}/i32, v: ref{a}/i32) -> i32 => 0\n    return inner(x, w)", "2:24 a", "1:16 a")]
    [InlineData("func f {origin a} (a: ref/i32, x: ref{a}/i32) -> i32 => 0", "1:16 a", "1:20 a")]
    [InlineData("func f {origin a} (a: ref/i32, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "1:16 a", "1:20 a")]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func f {origin self} (self: ref/Self, x: ref{self}/i32) -> i32 => 0", "4:27 self", "4:34 self")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func f {origin a} (self: ref/Self, x: ref{a}/i32) -> i32 => 0", "4:27 a", "1:18 a")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func f {origin a} (self: ref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "4:27 a", "1:18 a")]
    [InlineData("func f() -> i32\n    let a: i32 = 1\n    func inner {origin a} (x: ref{a}/i32) -> i32 => 0\n    return inner(a@ref)", "3:24 a", "2:5 let a: i32 = 1")]
    [InlineData("func f(a: ref/i32, k: i32 = label w: do\n    func g {origin z} (y: ref{z}/i32) -> i32 => 0\n    exit to w g(a)\n, z: ref/i32) -> i32 => k", "2:20 z", "4:3 z")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public computed n: i32\n        get {origin a} (self: ref{a}/Self) => 0", "5:21 a", "1:18 a")]
    [InlineData("func f {origin x} (x: ref{x}/i32) -> i32 => 0", "1:16 x", "1:20 x")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Inner\n        public func f {origin o} (self: ref/Self, x: ref{o}/i32) -> i32 => 0", "5:31 o", "1:22 o")]
    [InlineData("func f(a: ref/i32) -> i32\n    func inner {origin a} (x: ref{a}/i32) -> i32 => 0\n    return inner(a)", "2:24 a", "1:8 a")]
    [InlineData("func f(x: ref/i32) -> i32\n    let g = func [x] () -> i32\n        func inner {origin x} (y: ref{x}/i32) -> i32 => y@follow\n        return inner(x)\n    return g()", "3:28 x", "1:8 x")]
    [InlineData("func f(o: Option<ref/i32>) -> i32\n    match o\n        .Some(let p)\n            func inner {origin p} (x: ref{p}/i32) -> i32 => 0\n            return inner(p)\n        .None => return 0", "4:32 p", "3:15 let p")]
    [InlineData("struct S\n    public var r: i32\n        set {origin storage} (self: uniq{storage}/Self, value: i32) => storage = value\n    public init(r: i32) => self.r = r", "3:21 storage", "2:12 var r: i32")]
    public void ADeclarationHidesNothing(string source, string at, string hidden)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source + "\npublic func main() => ()\n").Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), at, hidden), (record.Code, Place(source, record.Span), Place(source, Assert.Single(record.Related!).Span)));
        Assert.Equal("An Origin is declared once in its scope and hides no visible Origin, parameter or local (SPEC 15.3.4)", record.Note);
    }

    // SPEC 15.3.4, 23.1.2: a named nested function, in its signature, defaults, Constraints and body, names no Origin of an outer local, of a `for` or
    // Pattern binding, or of a parameter or a written entry of a Closure around it, at whatever depth: one record at each name, which relates the
    // declaration that the name finds. A written entry hides the parameter that it captures, and a nearer local a parameter further out; a top-level
    // binding is a local around a document-local function.
    [Theory]
    [InlineData("func o(p: ref/i32) -> ref{p}/i32\n    let r = p\n    func h(v: ref{r}/i32) -> ref{r}/i32 => v\n    return h(r)" + Main, "3:19 r <- 2:9 r | 3:34 r <- 2:9 r", "local")]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32, q: ref/i32) -> i32\n    var c = Cur.init(p)\n    func put(slot: uniq/Cur{c.at}, v: ref{c.at}/i32) => slot@follow = Cur.init(v)\n    put(c@uniq, q)\n    return c.item@follow" + Main, "7:29 c.at <- 6:9 c | 7:43 c.at <- 6:9 c", "local")]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(p)\n    func h(v: ref{k}/i32) -> i32 => v@follow\n    return h(c.item)" + Main, "7:19 k <- 6:23 k", "local")]
    [InlineData("func o(p: ref/i32) -> ref{p}/i32\n    let r = p\n    func h(v: ref{r}/i32) -> ref{p}/i32\n        r outlives p\n        return v\n    return h(r)" + Main, "3:19 r <- 2:9 r | 4:9 r <- 2:9 r", "local")]
    [InlineData("func o() -> i32\n    let near: i32 = 3\n    let r = near@ref\n    func run<F is Callable<() -> ref{r}/i32>>(f: ref/F) -> i32\n        return f()@follow\n    let g = func [r] () => r\n    return run(g@ref)" + Main, "4:38 r <- 3:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func h(v: Option<ref/i32> = Option<ref{r}/i32>.None) -> i32\n        return match v\n            .Some(let w) => w@follow\n            .None => 0\n    return h()" + Main, "3:44 r <- 2:9 r", "local")]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32) -> i32\n    let r = p\n    func h() -> i32\n        let z: Option<ref{r}/i32> = .None\n        return match z\n            .Some(let w) => w@follow\n            .None => 0\n    return h()" + Main, "8:27 r <- 6:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func h {origin a} (v: ref{a}/i32, cb: (ref{a and r}/i32) -> i32) -> i32 => 0\n    return 0" + Main, "3:54 r <- 2:9 r", "local")]
    [InlineData("func o(xs: Slice<i32>) -> i32\n    var n = 0\n    for x in xs\n        func h(v: ref{x}/i32) -> i32 => v@follow\n        n += h(x)\n    return n" + Main, "4:23 x <- 3:9 x", "local")]
    [InlineData("func o(x: Option<ref/i32>) -> i32\n    match x\n        .Some(let v)\n            func h(w: ref{v}/i32) -> i32 => w@follow\n            return h(v)\n        .None => return 0" + Main, "4:27 v <- 3:15 let v", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func a(x: ref/i32) -> i32\n        let s = x\n        func b(v: ref{r}/i32, w: ref{s}/i32) -> i32 => v@follow + w@follow\n        return b(r2(), s)\n    func r2() -> ref{static}/i32 => $abort(\"x\")\n    return a(r)" + Main, "5:23 r <- 2:9 r | 5:38 s <- 4:13 s", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    let f = func () -> i32\n        func h(w: ref{r}/i32) -> i32 => w@follow\n        return h(r)\n    return f()" + Main, "4:23 r <- 2:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    func g(y: ref/i32) -> i32\n        let p = y\n        func h(v: ref{p}/i32) -> i32 => v@follow\n        return h(p)\n    return g(p)" + Main, "4:23 p <- 3:13 p", "local")]
    [InlineData("let n: i32 = 4\nlet r = n@ref\nfunc h(v: ref{r}/i32) -> i32 => v@follow\nConsole.writeLine(\"\\(h(r))\")\n", "3:15 r <- 2:5 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func [] (x: ref/i32) -> i32\n        func h(w: ref{x}/i32) -> i32 => w@follow\n        return h(x)\n    return f(p)" + Main, "3:23 x <- 2:22 x", "Closure")]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func [p@ref] () -> i32\n        func g(y: ref/i32) -> i32\n            func h(w: ref{p}/i32) -> i32\n                let z: Option<ref{p}/i32> = .None\n                return 0\n            return 0\n        return 0\n    return f()" + Main, "4:27 p <- 2:19 p@ref | 5:35 p <- 2:19 p@ref", "Closure")]
    [InlineData("func run<F is Callable<(i32) -> i32>>(f: F) -> i32\n    return f(1)\nfunc o(p: ref/i32) -> i32\n    return run(func [p@ref] (x)\n        func h(w: ref{p}/i32) -> i32 => w@follow\n        return x\n    )" + Main, "5:23 p <- 4:22 p@ref", "Closure")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func h() -> i32\n        let f = func [] (w: Option<ref{r}/i32>) -> i32 => 0\n        return f(.None)\n    return h()" + Main, "4:40 r <- 2:9 r", "local")]
    public void ANamedFunctionNamesNoOriginOfALocalAroundIt(string source, string records, string around)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x =>
        {
            Assert.Equal((nameof(DiagnosticCode.InvalidOriginBinding_Kd), $"a named nested function names no Origin of a {around} around it"), (x.Code, x.Label));
            return $"{Place(source, x.Span)} <- {Place(source, Assert.Single(x.Related!).Span)}";
        })));

    // SPEC 15.3.4: it names what a named function around it declares, also through a Closure that writes no entry of that name, and its own locals.
    [Theory]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func () -> i32\n        func h(w: ref{p}/i32) -> i32 => w@follow\n        return h(p)\n    return f()" + Main)]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func [] () -> i32\n        func h(w: ref{p}/i32) -> i32 => w@follow\n        return 0\n    return f()" + Main)]
    [InlineData("func o(p: ref/i32, q: ref/i32) -> i32\n    func g(y: ref/i32, z: ref/i32) -> i32\n        let f = func [] () -> i32\n            func h(u: ref{p}/i32, v: ref{q}/i32, w: ref{y}/i32, x: ref{z}/i32) -> i32 => 0\n            return 0\n        return f()\n    return g(p, q)" + Main)]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32) -> i32\n    func h(v: ref/i32) -> i32\n        let r = v\n        let c: Cur{origin k} = Cur.init(v)\n        let z: Option<ref{r}/i32> = .None\n        let y: Option<ref{k}/i32> = .None\n        let f = func [] (w: Option<ref{r}/i32>, t: Option<ref{k}/i32>) -> i32 => 0\n        return f(z, y)\n    return h(p)" + Main)]
    [InlineData("func o(r: ref/i32) -> i32\n    func g(y: ref/i32) -> i32\n        func h(v: ref{r}/i32) -> ref{r}/i32 => v\n        let r = y\n        return r@follow\n    return g(r)" + Main)]
    public void ANamedFunctionNamesTheOriginsOfTheFunctionsAroundIt(string source) => Assert.Empty(DiagnosticCorpus.LocatedRecords(source));

    // SPEC 15.3.4, 23.1.2: a local and a declared Origin of one Name around the function are outer names, in its header and its body alike, whether or
    // not the later of the two may have the Name (a declared Origin may not: its own record).
    [Theory]
    [InlineData("func o(p: ref/i32) -> i32\n    let k = p\n    let c: ref{origin k}/i32 = p\n    func h(w: ref{k}/i32) -> i32\n        let z: ref{k}/i32 = w\n        return 0\n    return 0" + Main, "DuplicateBinding_Kd 3:23 k | InvalidOriginBinding_Kd 4:19 k | InvalidOriginBinding_Kd 5:20 k")]
    [InlineData("func o(p: ref/i32) -> i32\n    let c: ref{origin k}/i32 = p\n    let k = p\n    func h(w: ref{k}/i32) -> i32\n        let z: ref{k}/i32 = w\n        return 0\n    return 0" + Main, "InvalidOriginBinding_Kd 4:19 k | InvalidOriginBinding_Kd 5:20 k")]
    public void ANameInConflictAroundANamedFunctionIsAnOuterName(string source, string records)
    {
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records, string.Join(" | ", diagnostics.Select(x => $"{x.Code} {Place(source, x.Span)}")));
        Assert.All(
            diagnostics.Where(static x => x.Code == nameof(DiagnosticCode.InvalidOriginBinding_Kd)),
            static x => Assert.Equal("a named nested function names no Origin of a local around it", x.Label));
    }

    // SPEC 15.3.2, 23.1.2: a refused Name leaves the slot an Origin that is not known, not the Type without the slot. What reads the slot rests on the
    // refusal, in every place and order, and a slot that the Type does not have keeps its whole record.
    [Theory]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}) -> ref{c.at}/i32 => c.item", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}) -> ref{c.nosuch}/i32 => c.item", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:48")]
    [InlineData("func f {origin k} (d: ref{c.nosuch}/i32, e: ref{c.at}/i32, k: i32, c: Cur{k}) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:29")]
    [InlineData("func f {origin k, origin k} (x: ref{k}/i32, c: Cur{k}, d: ref{c.nosuch}/i32, e: ref{c.at}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:26 | InvalidOriginBinding_Kd 1:65")]
    [InlineData("func f() -> i32\n    let k: i32 = 1\n    func g {origin k} (c: Cur{k}, d: ref{c.nosuch}/i32, e: ref{c.at}/i32) -> i32 => 0\n    return k", "DuplicateBinding_Kd 3:20 | InvalidOriginBinding_Kd 3:44")]
    [InlineData("func f {origin k} (k: i32, p: Pair{a: k}, d: ref{p.nosuch}/i32, e: ref{p.a and p.b}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:52")]
    [InlineData("func f {origin k} (k: i32, c: ref/Cur{k}, d: ref{c.nosuch}/i32, e: ref{c.at and c}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:52")]
    [InlineData("func f {origin k} (k: i32, c: ref{k}/Cur, d: ref{c.nosuch}/i32, e: ref{c.at and c}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:52")]
    [InlineData("func f {origin k} (k: i32, c: Slice<i32>{k}, d: ref{c.nosuch}/i32, e: ref{c.source}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:55")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, d: Option<Cur{c.at}>, e: Option<Cur{c.nosuch}>) -> i32 => 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:77")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, d: ref/i32) -> i32\n    c.nosuch outlives d\n    c.at outlives d\n    return 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 2:7")]
    [InlineData("func f<F is Callable<(i32) -> ref{c.at}/i32>, G is Callable<(i32) -> ref{c.nosuch}/i32>> {origin k} (k: i32, c: Cur{k}, g: F, h: G) -> i32\n    return 0", "InvalidOriginBinding_Kd 1:76 | DuplicateBinding_Kd 1:98")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}) -> i32\n    let d: Option<ref{c.nosuch}/i32> = .None\n    let e: Option<ref{c.at}/i32> = .None\n    let g = func [] (x: ref{c.nosuch}/i32) -> i32 => 0\n    return 0", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 2:25 | InvalidOriginBinding_Kd 4:31")]
    [InlineData("func f(r: ref/i32, k: i32) -> i32\n    let t: Cur{origin k} = Cur.init(r)\n    let b0: Option<ref{r}/ref{t.nosuch}/i32> = .None\n    let b1: Option<ref{r}/ref{t.at}/i32> = .None\n    let d: Option<ref{t.nosuch}/i32> = .None\n    let e: Option<ref{t.at}/i32> = .None\n    return 0\n", "DuplicateBinding_Kd 2:23 | InvalidOriginBinding_Kd 3:33 | InvalidOriginBinding_Kd 5:25")]
    public void ARefusedNameLeavesItsSlot(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // A use of the refused Name is the same Origin: a relation at it rests, and another failure of the Type that names it keeps its record.
    [Theory]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, r: ref/i32) -> ref{k}/i32\n    let a: ref{k}/i32 = c.item\n    let b: Cur{k} = c\n    return r", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}) -> ref{k}/i64 => c.item", "DuplicateBinding_Kd 1:16 | TypeMismatch_Kd 1:56")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, r: ref/i32, x: ref{k and r}/i64) -> i32\n    let a: i32 = x\n    return 0", "DuplicateBinding_Kd 1:16 | TypeMismatch_Kd 2:18")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, r: ref/i32, s: ref/i32) -> ref{r}/i32\n    let a: ref{r}/i32 = c.item\n    return s", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func f(k: ref/i32, r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    return Cur{k}.init(r).item@follow", "DuplicateBinding_Kd 2:23")]
    public void AUseOfARefusedNameIsItsOrigin(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.6.4, 15.6.5, 23.1.2 (DECISIONS R4-M118): the Origin that failed is each call's own, as a good one would be. What one call gives it never
    // reaches another call's result, and a chain through it in one call holds whatever it is, so it is judged.
    [Theory]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    return z", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 7:12")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    if c\n        return s\n    return z", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 6:16")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let n: i32 = 1\n    let y = f(1, n@ref)\n    return f(1, r)", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let n: i32 = 1\n    return f(1, n@ref)", "DuplicateBinding_Kd 1:16 | UnsatisfiedOriginRelation_Kd 4:12")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let g = f\n    let y = g(1, s)\n    let z = g(1, r)\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 8:12")]
    [InlineData("func f {origin k} (k: i32, x: ref{k}/i32, y: ref/i32) -> ref{x and y}/i32 => y\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s, s)\n    let z = f(1, r, r)\n    if c\n        return z\n    return f(1, s, r)", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 7:12")]
    [InlineData("struct S {origin k}\n    var c: ref{k}/i32\n    public init(c: ref{k}/i32) => self.c = c\n    public computed v: ref/i32\n        get {origin k} (self: ref{k}/Self) => self.c\nfunc g(r: ref/S, s: ref/S, c: bool) -> ref{r}/i32\n    let y = s.v\n    let z = r.v\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 5:21 | UnprovenOriginRelation_Kd 11:12")]
    public void AnOriginThatFailedIsEachCallsOwn(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // What compares a whole Type rests where a side holds the Origin that failed: a witness, a Constraint asked at a call, an effect item. A failure that no
    // value of it mends keeps its record.
    [Theory]
    [InlineData("contract C\n    func pick(self: ref/Self, k: i32, a: Cur) -> ref{a.at}/i32\nstruct E\n    Self is C\n    public func pick {origin k} (self: ref/Self, k: i32, a: Cur{k}) -> ref{k}/i32 => a.item", "DuplicateBinding_Kd 5:30")]
    [InlineData("contract C\n    func pick(self: ref/Self, k: i32, a: ref/i32, b: ref/i32) -> ref{a}/i32\nstruct E\n    Self is C\n    public func pick {origin k} (self: ref/Self, k: i32, a: ref{k}/i32, b: ref/i32) -> ref{b}/i32 => b", "IncompatibleContractImplementation_Kd 4:5 | DuplicateBinding_Kd 5:30")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\nfunc ask<T is W<Cur{origin k}>>(t: ref/T, k: i32) -> i32\n    return t.f()\nfunc u(q: ref/Q, n: ref/i32) -> i32 => ask(q, 1) + ask(n, 1)", "InvalidOriginBinding_Kd 7:28 | NoApplicableOverload_Kd 9:52")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\nfunc ask<T is W<Cur{k}>> {origin k} (t: ref/T, k: i32, v: Cur{k}) -> i32\n    return t.f()\nfunc u(q: ref/Q, v: Cur) -> i32 => ask(q, 1, v)", "DuplicateBinding_Kd 7:34")]
    [InlineData("contract Src\n    associate Item\nstruct Q {origin a}\n    Self is Src\n    associate Item is Cur{a}\n    public let x: ref{a}/i32\nstruct N\n    Self is Src\n    associate Item is i32\nfunc ask<T is Src>(t: ref/T, k: i32) -> i32\n    T.(Src).Item is Cur{origin k}\n    return 0\nfunc u(q: ref/Q, n: ref/N) -> i32 => ask(q, 1) + ask(n, 1)", "InvalidOriginBinding_Kd 11:32 | NoApplicableOverload_Kd 13:50")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\ncontract G: W<Cur{static}>\n    effect (W<Cur{origin z}>).f confined", "InvalidOriginBinding_Kd 8:26")]
    public void AProofOverARefusedNameRests(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 23.1.2 (DECISIONS Q13 rule W): a judgment rests at the position whose Origin failed alone. Every other position of the Types is judged: by
    // Owned, an identity, a use, a Callable, a call's result, an effect item and a restated signature.
    [Theory]
    [InlineData("func f {origin k} (q: ref/i32, k: i32, d: Option<Cur{k}>, r: Option<(ref{k}/i32, ref{static}/i32)>) -> i32 => owns(r) + same(r) + fit(r)", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f {origin k} (q: ref/i32, k: i32, d: Option<Cur{k}>, g: (ref/i32) -> (ref{k}/i32, ref{static}/i32)) -> i32 => cb(g@move)", "DuplicateBinding_Kd 1:16")]
    [InlineData("func g {origin k, origin b} (k: i32, w: (ref{k}/i32, ref{b}/i32)) -> (ref{k}/i32, ref{b}/i32) => w\nfunc f(q: ref/i32, w: (ref{static}/i32, ref{static}/i32)) -> (ref{static}/i32, ref{static}/i32) => g(1, w)", "DuplicateBinding_Kd 1:16")]
    [InlineData("func f<T is Option<(ref{origin k}/i32, ref{static}/i32)>>(q: ref/i32, k: i32, t: T) -> i32\n    return same(t)", "InvalidOriginBinding_Kd 1:32")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\ncontract G: W<(Cur{static}, i32)>\n    effect (W<(Cur{origin z}, i32)>).f confined", "InvalidOriginBinding_Kd 4:27")]
    [InlineData("func pr<T> {origin c} (t: T, k: i32, y: Cur{c}, x: Pair{a: c}) -> i32 => 0\nspecialize func pr<i32>(t: i32, k: i32, y: Cur{origin k}, x: Pair{a: k}) -> i32 => 0", "InvalidOriginBinding_Kd 2:55")]
    [InlineData("func f {origin k} (q: ref/i32, k: i32, d: Option<Cur{k}>, r: Option<(ref{k}/i32, ref{q}/i32)>) -> i32 => owns(r) + same(r) + fit(r)", "DuplicateBinding_Kd 1:16 | UnprovenConstraint_Kd 1:106 | UnprovenConstraint_Kd 1:116 | UnprovenOriginRelation_Kd 1:130")]
    [InlineData("func f {origin k} (q: ref/i32, k: i32, d: Option<Cur{k}>, g: (ref/i32) -> (ref{k}/i32, ref{q}/i32)) -> i32 => cb(g@move)", "DuplicateBinding_Kd 1:16 | UnprovenConstraint_Kd 1:114")]
    [InlineData("func g {origin k, origin b} (k: i32, w: (ref{k}/i32, ref{b}/i32)) -> (ref{k}/i32, ref{b}/i32) => w\nfunc f(q: ref/i32, w: (ref{static}/i32, ref{q}/i32)) -> (ref{static}/i32, ref{static}/i32) => g(1, w)", "DuplicateBinding_Kd 1:16 | UnprovenOriginRelation_Kd 2:95")]
    [InlineData("func f<T is Option<(ref{origin k}/i32, ref{q}/i32)>>(q: ref/i32, k: i32, t: T) -> i32\n    return same(t)", "InvalidOriginBinding_Kd 1:32 | UnprovenConstraint_Kd 2:12")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\ncontract G: W<(Cur{static}, i32)>\n    effect (W<(Cur{origin z}, i64)>).f confined", "InvalidEffectBound_Kd 4:5 | InvalidOriginBinding_Kd 4:27")]
    [InlineData("func pr<T> {origin c} (t: T, k: i32, y: Cur{c}, x: Pair{a: c}) -> i32 => 0\nspecialize func pr<i32>(t: i32, k: i32, y: Cur{origin k}, x: Pair{a: k, b: static}) -> i32 => 0", "InvalidOriginBinding_Kd 2:55 | UnprovenOriginContract_Kd 2:62")]
    [InlineData("func ask<T is (Cur{x.at}, Cur{y})>(t: Option<T>, y: ref/i32, x: Cur) -> i32\n    x.at outlives nosuch\n    return 0\nfunc f(r: ref/i32, s: ref/i32, q: Option<(Cur{r}, Cur{r})>, x: Cur{r}) -> i32 => ask(q@move, r, x)", "MissingOriginBinding_Kd 2:19")]
    [InlineData("func ask<T is (Cur{x.at}, Cur{y})>(t: Option<T>, y: ref/i32, x: Cur) -> i32\n    x.at outlives nosuch\n    return 0\nfunc f(r: ref/i32, s: ref/i32, q: Option<(Cur{r}, Cur{s})>, x: Cur{r}) -> i32 => ask(q@move, r, x)", "MissingOriginBinding_Kd 2:19 | UnprovenConstraint_Kd 4:82")]
    public void EveryOtherPositionIsJudged(string source, string records) => Assert.Equal(records, Placed(source, Copied + Asked));

    // SPEC 15.3.4: a local's Name beside a Type that failed is an Origin that is not known: what its initializer would infer decides a judgment that reads it alone.
    [Theory]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Cur{origin k}, Missing) = (Cur.init(q), 1)\n    let r: Option<(ref{k}/i32, ref{static}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "UnresolvedBinding_Kd 2:28")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Cur{origin k}, Missing) = (Cur.init(q), 1)\n    let r: Option<(ref{k}/i32, ref{q}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "UnresolvedBinding_Kd 2:28 | UnprovenConstraint_Kd 4:12 | UnprovenConstraint_Kd 4:22 | UnprovenOriginRelation_Kd 4:36")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Missing, Cur{origin k}) = (1, Cur.init(q))\n    let r: Option<(ref{k}/i32, ref{static}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Missing, Cur{origin k}) = (1, Cur.init(q))\n    let r: Option<(ref{k}/i32, ref{q}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "UnresolvedBinding_Kd 2:13 | UnprovenConstraint_Kd 4:12 | UnprovenConstraint_Kd 4:22 | UnprovenOriginRelation_Kd 4:36")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Cur{origin k}, Missing) = (Cur.init(q), 1)\n    let r: Option<(ref{k}/i32, Nosuch)> = .None\n    let p: Option<Pair{a: k, nosuch: q}> = .None\n    return 0", "UnresolvedBinding_Kd 2:28 | UnresolvedBinding_Kd 3:32 | InvalidOriginBinding_Kd 4:19")]
    [InlineData("func f() -> i32\n    let g = func [] (q: ref/i32) -> i32\n        let d: (Cur{origin k}, Missing) = (Cur.init(q), 1)\n        let r: Option<(ref{k}/i32, ref{q}/i32)> = .None\n        return owns(r)\n    return 0", "UnresolvedBinding_Kd 3:32 | UnprovenConstraint_Kd 5:16")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Cur{origin k}, Missing) = (Cur.init(q), 1)\n    let r: Option<ref{k}/i32> = .None\n    return owns(r)", "UnresolvedBinding_Kd 2:28")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: (Cur{origin k}, i32) = (Cur.init(q), 1)\n    let r: Option<ref{k}/i32> = .None\n    return owns(r)", "UnprovenConstraint_Kd 4:12")]
    [InlineData("func f(q: ref{static}/i32) -> i32\n    let d: (Cur{origin k}, i32) = (Cur.init(q), 1)\n    let r: Option<ref{k}/i32> = .None\n    return owns(r)", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: Option<(Cur{origin k}, Weak<rc/i32>)> = .None\n    let b0: Option<Eql{a: k, b: static}> = .None\n    let r: Option<(ref{k}/i32, ref{static}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "Unsupported_Kd 2:35")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: Option<(Cur{origin k}, Weak<rc/i32>)> = .None\n    let b0: Option<Eql{a: k, b: static}> = .None\n    let r: Option<(ref{k}/i32, ref{q}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "Unsupported_Kd 2:35 | UnprovenConstraint_Kd 5:12 | UnprovenConstraint_Kd 5:22 | UnprovenOriginRelation_Kd 5:36")]
    public void ALocalsOriginBesideAFailedTypeRests(string source, string records) => Assert.Equal(records, Placed(source, Copied + Asked));

    // Two independent failures of one declaration are both told, in either order.
    [Theory]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, d: ref{nosuch}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | MissingOriginBinding_Kd 1:46")]
    [InlineData("func f {origin k} (k: i32, d: ref{nosuch}/i32, c: Cur{k}) -> i32 => 0", "DuplicateBinding_Kd 1:16 | MissingOriginBinding_Kd 1:35")]
    [InlineData("func f {origin k, origin m} (k: i32, m: i32, c: Cur{k}, e: Cur{m}, d: ref{c.nosuch}/i32, h: ref{e.nosuch}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:16 | DuplicateBinding_Kd 1:26 | InvalidOriginBinding_Kd 1:77 | InvalidOriginBinding_Kd 1:99")]
    [InlineData("func f {origin k} (k: i32, d: ref{c.nosuch}/i32, h: ref{nosuch}/i32, c: Cur{k}) -> i32\n    let w: i32 = true\n    return w", "DuplicateBinding_Kd 1:16 | InvalidOriginBinding_Kd 1:37 | MissingOriginBinding_Kd 1:57 | TypeMismatch_Kd 2:18")]
    [InlineData("func f {origin k} (k: i32, c: Cur{k}, h: ref/i32) -> i32\n    nosuch outlives h\n    c.nosuch outlives h\n    return 0", "DuplicateBinding_Kd 1:16 | MissingOriginBinding_Kd 2:5 | InvalidOriginBinding_Kd 3:7")]
    public void ARefusedNameHidesNoOtherFailure(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // The record of the wrong slot is the one that a good Name gives it, its reason and the slots that the Type has included.
    [Fact]
    public void AWrongSlotBesideARefusedNameHasItsWholeRecord()
    {
        var (refused, good) = (Wrong("k"), Wrong("z"));
        Assert.Equal(("Cur has no Origin slot nosuch", "The Origin slots of Cur are at"), (refused.Label, refused.Note));
        Assert.Equal((good.Label, good.Note, good.Span), (refused.Label, refused.Note, refused.Span));

        static CheckDiagnostic Wrong(string name) => Assert.Single(
            DiagnosticCorpus.Check("func f {origin " + name + "} (k: i32, c: Cur{" + name + "}, e: ref{" + name + "}/i32, d: ref{c.nosuch}/i32) -> i32 => 0\n" + Copied + "public func main() => ()\n").Diagnostics,
            static x => x.Code == nameof(DiagnosticCode.InvalidOriginBinding_Kd));
    }

    // SPEC 9.3, 15.3.4: what no lookup at the signature finds is not hidden: another signature's Origin, a Field, a Type parameter, a later local, a local
    // whose initializer holds the signature, and a contextual binding outside its own callable (the last row: the getter's one record is that its Name says what `self` says).
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x\nfunc g {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => f(x, y)", "a: ref{a}/i32, ref{a}/i32, ref{a}/i32\na: ref{a}/i32, ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Box\n    public let a: i32\n    public init(a: i32) => self.a = a\n    public func f {origin a} (self: ref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x", ": i32, none\na: ref{self}/Box, ref{a}/i32, ref{a}/i32, ref{a}/i32\n")]
    [InlineData("func f<a> {origin a} (x: ref{a}/a, y: ref{a}/a) -> ref{a}/a => x", "a: ref{a}/a, ref{a}/a, ref{a}/a\n")]
    [InlineData("func f() -> i32\n    func inner {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> i32 => 0\n    let a: i32 = 1\n    return inner(a@ref, a@ref)", ": i32\na: ref{a}/i32, ref{a}/i32, i32\n")]
    [InlineData("func f {origin self} (x: ref{self}/i32, y: ref{self}/i32) -> ref{self}/i32 => x", "self: ref{self}/i32, ref{self}/i32, ref{self}/i32\n")]
    [InlineData("func f(r: ref/i32) -> i32\n    let a: i32 = label w: do\n        func inner {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> i32 => x@follow\n        exit to w inner(r, r)\n    return a", ": ref{r}/i32, i32\na: ref{a}/i32, ref{a}/i32, i32\n")]
    [InlineData("func f(r: ref/i32) -> i32\n    let g = func [] (q: ref/i32) -> i32\n        func inner {origin g} (x: ref{g}/i32, y: ref{g}/i32) -> i32 => x@follow\n        return inner(q, q)\n    return g(r)", ": ref{r}/i32, i32\n: ref{q}/i32, i32\ng: ref{g}/i32, ref{g}/i32, i32\n")]
    [InlineData("struct S\n    public func f(self: ref/Self, r: ref/i32) -> i32\n        func inner {origin self} (x: ref{self}/i32, y: ref{self}/i32) -> ref{self}/i32 => x\n        return inner(r, r)@follow", ": ref{self}/S, ref{r}/i32, i32\nself: ref{self}/i32, ref{self}/i32, ref{self}/i32\n")]
    [InlineData("struct S\n    public var r: i32\n        set(self: uniq/Self, value: i32)\n            func inner {origin storage} (x: ref{storage}/i32, y: ref{storage}/i32) -> ref{storage}/i32 => x\n            storage = inner(value@ref, value@ref)@follow\n    public init(r: i32) => self.r = r", ": uniq{self}/S, i32, none\nstorage: ref{storage}/i32, ref{storage}/i32, ref{storage}/i32\n: i32, none\n")]
    [InlineData("struct S\n    public var r: i32\n    public init(r: i32) => self.r = r\n    public computed n: i32\n        get {origin storage} (self: ref{storage}/Self) => self.r", ": i32, none\nstorage: ref{storage}/S, none, i32\nInvalidOriginBinding_Kd")]
    public void WhatIsNotVisibleIsNotHidden(string source, string formed) => Assert.Equal(formed, Formed(source));

    // SPEC 15.3.4: outside a named signature, a conformance clause and a local's annotation no Origin is declared: one record at its name, on which each use rests; a raw layer's is at its Type.
    [Theory]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public computed n: i32\n        get() => Box.size<ref{origin b}/i32>()\n    public func size<T>() -> i32 => 0", "InvalidOriginBinding_Kd b")]
    [InlineData("func size<T>() -> i32 => 0\nfunc f() -> i32 => size<ref{origin b}/i32>()", "InvalidOriginBinding_Kd b")]
    [InlineData("func f(p: raw{origin a}/i32, y: ref{a}/i32) -> i32 => 0", "InvalidOriginBinding_Kd raw{origin a}/i32")]
    [InlineData("func f(p: raw{origin a}/u8, r: ref/i32) -> i32\n    func inner(x: ref/i32) -> ref{x}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8")]
    [InlineData("func f(n: raw/u8, r: ref/i32) -> i32\n    let p: raw{origin a}/u8 = n\n    func inner(x: ref/i32) -> ref{x}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc g(r: ref/i32) -> i32\n    let h = func [] (c: Cursor{origin k}) -> i32 => 0\n    return h(Cursor.init(r))", "InvalidOriginBinding_Kd k")]
    [InlineData("func pick<T>(a: ref/T) -> ref{a}/T => a\nspecialize func pick<i32>(a: ref{origin x}/i32) -> ref{x}/i32 => a", "InvalidOriginBinding_Kd x")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(a: ref/i32, k: i32 = label w: do\n    let c: Cursor{origin z} = Cursor.init(a)\n    exit to w 0\n, z: ref/i32) -> i32 => k", "DuplicateBinding_Kd z, first declaration")]
    [InlineData("alias H = Outer{origin k}.Helpers\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0\ncontract Q: Outer{origin k}.K", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0\nfunc f() -> i32\n    let e = Option<Outer{origin k}.Bare>.None\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f() -> i32\n    let e = Option<(Cursor{origin k}) -> i32>.None\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(d: Option<Cursor{static}> = Option<Cursor{origin k}>.None) -> i32 => 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(x: ref/i32) -> ref{x}/i32\n    let s = Cursor{origin p}.init(x)\n    return x", "InvalidOriginBinding_Kd p")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(x: ref/i32) -> i32\n    let s = Cursor{origin k}.init(x)\n    let z: ref{k}/i32 = x\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("func f() -> i32\n    let y = Option<Slice<i32>{origin a}>.None\n    return 0", "InvalidOriginBinding_Kd a")]
    public void ADeclarationOutsideASignatureIsOneRecord(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4, 15.4.4: an Origin that a local's annotation declares is one of the Origins that the local's declaration infers, with a Name: an
    // equality of its Type fixes it, its initializer bounds it, and the relations and the conditions of the declared Types beside it are checked.
    [Theory]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let z: ref{k}/i32 = c.item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, Option<Eql{a: k, b: r}>) = (Cur.init(r), .None)\n    let z: ref{k}/i32 = c.0.item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, Option<Eql{a: k, b: y}>) = (Cur.init(r), .None)\n    return r", "UnprovenOriginRelation_Kd 2:55")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, Option<Over{a: k, b: y}>) = (Cur.init(r), .None)\n    let z: ref{k}/i32 = c.0.item\n    return z", "UnprovenOriginRelation_Kd 2:12")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: ref{origin k}/i32 = r\n    let z: ref{k}/i32 = c\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: ref{origin k}/i32 = r\n    let z: ref{k}/i32 = y\n    return z", "UnprovenOriginRelation_Kd 3:25")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> (ref{r}/i32, ref{y}/i32)\n    let c: Pair{b: origin k, a: origin j} = Pair.init(r, y)\n    let z: ref{j}/i32 = c.right\n    let w: ref{k}/i32 = c.right\n    return (z, w)", "UnprovenOriginRelation_Kd 3:25")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> (ref{r}/i32, ref{y}/i32)\n    let c: Pair{a: origin j} = Pair.init(r, y)\n    let z: ref{j}/i32 = c.left\n    return (z, c.right)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, ref{k}/i32) = (Cur.init(r), y)\n    return c.0.item", "UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<ref{origin j}/ref{origin k}/i32> = .None\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: (Cur{origin k}, Option<Over{a: k, b: static}>) = (Cur.init((*p)@ref), .None)\n        need(c.0)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: Kept{origin k} = Kept.init(.Some((*p)@ref))\n        need(c)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: (Option<Cur{origin k}>, Option<Kept{k}>) = (.Some(Cur.init((*p)@ref)), .None)\n        need(c)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: (Option<Cur{k}>, Option<Kept{origin k}>) = (.Some(Cur.init((*p)@ref)), .None)\n        need(c)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Pair{a: origin j, b: origin k}, Option<Eql{a: j, b: k}>) = (Pair.init(r, y), .None)\n    let z: ref{j}/i32 = c.0.right\n    return r", "")]
    [InlineData("func g<s/T> {origin q} (x: s{q}/T) -> i32\n    s is owner or ref\n    let c: s{origin k}/T = x@move\n    let z: Option<ref{k}/i32> = .None\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let b: Pair{a: origin k, b: k} = Pair.init(r, r)\n    let z: ref{k}/i32 = b.right\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var n: i32 = 1\n    let b: Pair{a: origin k, b: k} = Pair.init(r, n@ref)\n    n = 2\n    return b.left@follow", "ComparisonLoanConflict_Kd 4:5")] // PLAN G3750, a limit: k only bounds b's Origin (SPEC 15.6), so this is VALID
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let s: ref{origin j}/i32\n    s = r\n    let z: ref{j}/i32 = s\n    return z", "Unsupported_Kd 2:23")] // PLAN G2976
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, Option<Eql{a: k, b: r}>)\n    c = (Cur.init(r), .None)\n    return c.0.item", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, Option<Eql{a: k, b: r}>)\n    c = (Cur.init(y), .None)\n    return c.0.item", "UnprovenOriginRelation_Kd 3:9")]
    [InlineData("func g(r: ref{static}/i32) -> i32\n    var c: (Cur{origin k}, Option<Eql{a: k, b: static}>)\n    c = (Cur.init(r), .None)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var c: (Cur{origin k}, Option<Eql{a: k, b: static}>)\n    c = (Cur.init(r), .None)\n    return 0", "UnprovenOriginRelation_Kd 3:9")]
    [InlineData("func g(r: ref/i32) -> i32\n    var c: Option<Cur{origin k}> = .None\n    c = .Some(Cur.init(r))\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: [_ of (Cur{origin k}, Option<Eql{a: k, b: r}>)] = [(Cur.init(r), .None)]\n    let z: ref{k}/i32 = c[0].0.item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: [_ of (Cur{origin k}, Option<Eql{a: k, b: y}>)] = [(Cur.init(r), .None)]\n    let z: ref{k}/i32 = c[0].0.item\n    return z", "UnprovenOriginRelation_Kd 2:63 | UnprovenOriginRelation_Kd 4:12")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: [_ of (Cur{origin k}, Option<Eql{a: k, b: y}>)] = [(Cur.init(r), .None), (Cur.init(pick(r)), .None)]\n    func pick(v: ref/i32) -> ref{v}/i32 => v\n    return 0", "UnprovenOriginRelation_Kd 2:63 | UnprovenOriginRelation_Kd 2:85")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: [_ of [_ of (Cur{origin k}, Option<Kept{k}>)]] = [[(Cur.init(Fixed.nine@ref), .None)]]\n    need(c)\n    return 0\ngroup Fixed\n    public let nine: i32 = 9", "")]
    [InlineData("func g(r: ref/i32, x: ref/i32) -> i32\n    let c: (Cur{origin k}, Option<Kept{x}>, Option<Over{a: k, b: x}>) = (Cur.init(r), .None, .None)\n    return 0", "UnprovenOriginRelation_Kd 2:12 | UnprovenOriginRelation_Kd 2:73")]
    [InlineData("func g(r: ref{static}/i32, x: ref/i32) -> i32\n    x outlives static\n    let c: (Cur{origin k}, Option<Kept{x}>, Option<Over{a: k, b: x}>) = (Cur.init(r), .None, .None)\n    let z: ref{static}/i32 = c.0.item\n    return 0", "")]
    public void ALocalDeclaresItsOrigin(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4: an Origin that a Function Type of an annotation names is one Origin, fixed for every call, and a declared Type in the nested result
    // publishes its conditions, one in an input none. One that inputs name and a `var` local declares is read as a region of the body (15.4.4, 15.6.5):
    // ps and x bound it where h: (Cur{ps}) -> i32 is moved into f and x is read at it.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let c = Cur.init(r)\n    let z = f(c, y@ref)\n    let w = y\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let c = Cur.init(r)\n    let z = f(c, y@ref)\n    y = 2\n    return z@follow", "ComparisonLoanConflict_Kd 7:5")]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    let f: ((Cur{k}, ref{k}/i32) -> ref{k}/i32, Option<Eql{a: origin k, b: r}>) = (func [] (c, v) => v, .None)\n    let c = Cur.init(r)\n    let z = f.0(c, y@ref)\n    let w = y\n    return z@follow", "UnsatisfiedOriginRelation_Kd 5:20")]
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let f: ((Cur{k}, ref{k}/i32) -> ref{k}/i32, Option<Eql{a: origin k, b: r}>) = (func [] (c, v) => v, .None)\n    return f.0(Cur.init(r), r)", "")]
    [InlineData("func g(x: ref/i32, ps: ref/i32, h: (Cur{ps}) -> i32, t: ref/i32) -> i32\n    t outlives ps\n    x outlives t\n    var vSlot: Option<Ink{origin v}> = .None\n    let f: (Cur{v}) -> i32 = h@move\n    let r: ref{v}/i32 = x\n    let u: ref{t}/i32 = r\n    return 0", "")] // 15.4.4: a region of the body, read as a `var` local's
    [InlineData("func g(x: ref/i32, ps: ref/i32, h: (Cur{ps}) -> i32, t: ref/i32) -> i32\n    t outlives ps\n    x outlives t\n    var vSlot: Option<Ink{origin v}> = .None\n    var f: (Cur{v}) -> i32 = h@move\n    let r: ref{v}/i32 = x\n    let u: ref{t}/i32 = r\n    return 0", "")]
    [InlineData("func g(r: ref{static}/i32) -> i32\n    let f: ((Cur{k}) -> i32, Option<Eql{a: origin k, b: static}>) = (func [] (c) => 0, .None)\n    return f.0(Cur.init(r))", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let f: ((Cur{k}) -> i32, Option<Eql{a: origin k, b: static}>) = (func [] (c) => 0, .None)\n    return f.0(Cur.init(r))", "UnprovenOriginRelation_Kd 3:16")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}, ref{k}/i32) -> i32 = size\n    return f(Cur.init(r), y) + f(Cur.init(y), r)", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var jSlot: Option<Ink{origin j}> = .None\n    let f: (Pair{a: j}) -> i32 = func [] (c: Pair) -> i32 => 0\n    let i = f(Pair.init(r, r))\n    let z: Option<ref{j}/i32> = .None\n    return i", "")]
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let n: i32 = 3\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (ref{k}/i32) -> ref{k}/i32 = func [] (v) => v\n    let z = f(n@ref)\n    return z", "UnsatisfiedOriginRelation_Kd 6:12")]
    [InlineData("func g(r: ref/i32, h: (ref{r}/i32) -> i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (ref{k}/i32) -> i32 = h@move\n    let e: ref{k}/i32 = r\n    return f(e)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32, h: (ref{r}/i32) -> i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (ref{k}/i32) -> i32 = h@move\n    return f(y)", "UnprovenOriginRelation_Kd 3:34")] // 15.4.4: a region of the body, read as a `var` local's
    [InlineData("func g(r: ref/i32, h: (i32) -> Option<ref{r}/i32>) -> Option<ref{r}/i32>\n    var kSlot: Option<ref{origin k}/i32> = .None\n    let f: (i32) -> Option<ref{k}/i32> = h@move\n    return f(1)", "")]
    [InlineData("func g(r: ref/i32, h: (i32) -> Option<ref{r}/i32>) -> Option<ref{static}/i32>\n    var kSlot: Option<ref{origin k}/i32> = .None\n    let f: (i32) -> Option<ref{k}/i32> = h@move\n    return f(1)", "UnprovenOriginRelation_Kd 4:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<() -> Option<Kept{k}>>, Option<Kept{origin k}>) = (.None, .None)\n    need(c@move)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.None, .None)\n    need(c@move)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.Some(Cur.init(r)), .None)\n    return 0", "UnprovenOriginRelation_Kd 2:76")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.None, .None)\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "UnprovenOriginRelation_Kd 3:39")]
    public void ALocalsOriginInAFunctionTypeIsOne(string source, string records) => Assert.Equal(records, Placed(source, Copied + LocalOriginClauseTest.InkType));

    // SPEC 7.7.4, 15.4.4, 23.1: a closure that does not convert to the annotation's Function Type is one record at the value, by the part that failed (the
    // receiver, the signature, Owned), whether the annotation names an Origin or none; an internal error stood where the Origin was a local's own.
    [Theory]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    var f: (Cur{k}) -> i32 = func [s] (c)\n        s@follow = .None\n        return 0\n    return 0", "TypeMismatch_Kd 3:30")]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    var kSlot: Option<ref{origin k}/i32> = .None\n    let f: (i32) -> Option<Cur{k}> = func [s] (c)\n        s@follow = .None\n        return .None\n    return 0", "TypeMismatch_Kd 3:38")]
    [InlineData("func g() -> i32\n    let v = func [] (c: Cur) => true\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}) -> i32 = v@move\n    return 0", "TypeMismatch_Kd 4:30")]
    [InlineData("func g() -> i32\n    let v = func [] (n: i32) => true\n    var kSlot: Option<ref{origin k}/i32> = .None\n    var f: (i32) -> Cur{k} = v@move\n    return 0", "TypeMismatch_Kd 4:30")]
    [InlineData("func g(r: ref/i32) -> i32\n    let v = func [] (p: Pair) => true\n    var jSlot: Option<Ink{origin j}> = .None\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Pair{a: j, b: k}) -> i32 = (v@move)\n    let b0: Option<ref{j}/ref{r}/i32> = .None\n    let b1: Option<ref{j}/ref{k}/i32> = .None\n    return 0", "TypeMismatch_Kd 5:40")]
    [InlineData("func g(r: ref/i32) -> i32\n    let v = func [] (c: Cur) => true\n    let f: ((Cur{k}) -> i32, Option<Eql{a: origin k, b: r}>) = (v@move, .None)\n    return 0", "TypeMismatch_Kd 3:64")]
    [InlineData("func g(r: ref/i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}) -> i32 = func [r] (c) => r@follow\n    return 0", "UnprovenConstraint_Kd 3:30")]
    [InlineData("func g(r: ref/i32) -> i32\n    var kSlot: Option<ref{origin k}/i32> = .None\n    var f: (i32) -> Option<Cur{k}> = func [r] (n)\n        let m = r@follow\n        return .None\n    return 0", "UnprovenConstraint_Kd 3:38")]
    [InlineData("func g() -> i32\n    let h = func [] () -> i32\n        let v = func [] (c: Cur) => true\n        var kSlot: Option<Ink{origin k}> = .None\n        let f: (Cur{k}) -> i32 = v@move\n        return 0\n    return h()", "TypeMismatch_Kd 5:34")]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    var f: (Cur) -> i32 = func [s] (c)\n        s@follow = .None\n        return 0\n    return 0", "TypeMismatch_Kd 2:27")]
    [InlineData("func g() -> i32\n    let v = func [] (n: i32) => true\n    let f: (i32) -> i32 = v@move\n    return 0", "TypeMismatch_Kd 3:27")]
    public void AFailedErasureAtALocalsOriginIsOneRecord(string source, string records) => Assert.Equal(records, Placed(source, Copied + LocalOriginClauseTest.InkType));

    // SPEC 15.3.4, 15.4.2, 15.4.4: an Origin that a local's Function Type names in an input is fixed for every call: what the
    // initializer asks of it, a named function, a written input, a payload or an argument alike, is judged with each use. What a literal's own body asks
    // of it gives it no bound (15.6.5). Where the formed Type drops the part, as a projection its Self, it is that region at no position.
    [Theory]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = putS\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = putS\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = h\n    let i = f(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = h\n    let i = f(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 4:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Inv{k}) -> i32 = bothS\n    let i = f(invS())\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Inv{k}) -> i32 = bothS\n    let i = f(invOf(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Inv{k}) -> i32 = h\n    let i = f(invOf(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Inv{k}) -> i32 = h\n    let i = f(invOf(t))\n    return 0", "UnprovenOriginRelation_Kd 4:30 | UnprovenOriginRelation_Kd 5:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = pass(putS)\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = pass(putS)\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Option<(Cur{k}) -> i32>, Option<Over{a: origin k, b: static}>) = (.Some(putS), .None)\n    return 0\n", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: Option<(Cur{k}) -> i32> = .Some(putS)\n    let b0: Option<ref{k}/ref{q}/i32> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:44")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Inv{k}) -> i32 = h\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    let f: ((Inv{k}) -> i32, Option<Eql{a: origin k, b: q}>) = (h, .None)\n    return 0", "UnprovenOriginContract_Kd 3:65")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}) -> i32 = func [] (c) => putS(c@move)\n    return 0", "UnprovenOriginRelation_Kd 3:50")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Con{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Con{k}) -> i32 = func [] (c) => h(c@move)\n    return 0", "UnprovenOriginRelation_Kd 4:47")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = putS\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = putS\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = h\n    let i = f(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = h\n    let i = f(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 4:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Inv{k}) -> i32 = bothS\n    let i = f(invS())\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Inv{k}) -> i32 = bothS\n    let i = f(invOf(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Inv{k}) -> i32 = h\n    let i = f(invOf(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Inv{k}) -> i32 = h\n    let i = f(invOf(t))\n    return 0", "UnprovenOriginRelation_Kd 4:30 | UnprovenOriginRelation_Kd 5:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = pass(putS)\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = pass(putS)\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 3:30")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: Option<(Cur{k}) -> i32> = .Some(putS)\n    let b0: Option<ref{static}/ref{k}/i32> = .None\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: Option<(Cur{k}) -> i32> = .Some(putS)\n    let b0: Option<ref{k}/ref{q}/i32> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:44")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Inv{k}) -> i32 = h\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    var f: ((Inv{k}) -> i32, Option<Eql{a: origin k, b: q}>) = (h, .None)\n    return 0", "UnprovenOriginContract_Kd 3:65")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Cur{k}) -> i32 = func [] (c) => putS(c@move)\n    return 0", "UnprovenOriginRelation_Kd 3:50")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Con{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (Con{k}) -> i32 = func [] (c) => h(c@move)\n    return 0", "UnprovenOriginRelation_Kd 4:47")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: ((Cur{k}) -> i32, Option<Eql{a: origin k, b: static}>) = (putS, .None)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: ((Cur{k}) -> i32, Option<Eql{a: origin k, b: q}>) = (putS, .None)\n    return 0", "UnprovenOriginContract_Kd 2:65")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let r: ref{q}/i32 = f(Cur.init(q), q)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let r: ref{q}/i32 = f(Cur.init(q), t)\n    return 0", "UnprovenOriginRelation_Kd 4:25")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(S{k}.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let e = func [v] () -> Option<ref{k}/i32> => v\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    var g: Option<(S{k}.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let e = func [v] () -> Option<ref{k}/i32> => v\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    x outlives t\n    var kSlot: Option<ref{origin k}/i32> = .None\n    var g: Option<(S{k}.Item) -> i32> = .None\n    let r: ref{k}/i32 = x\n    let e = func [r] () -> ref{t}/i32 => r\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    var kSlot: Option<S{origin k}.Item> = .None\n    var g: Option<(S{k}.Item) -> i32> = .None\n    let r: ref{k}/i32 = x\n    let e = func [r] () -> ref{t}/i32 => r\n    return 0", "UnprovenOriginRelation_Kd 5:42")]
    [InlineData("func need<T is Owned>(t: T) -> () => ()\nfunc f() -> i32\n    let g: (Option<(S{k}.Item) -> i32>, Option<Over{a: origin k, b: static}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    need(v)\n    return 0\n", "")]
    // One Function Type inside another: the Name stands in an input inside a result, in an input inside an input, and in an input beside one whose
    // result names it. In a result inside an input (the last five) a `let` whose Type declares it fixes it, which no later line moves, and a `var` takes a later bound.
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u() -> ((Cur{q}) -> i32) => h\n    var kSlot: Option<Con{origin k}> = .None\n    let f: () -> ((Cur{k}) -> i32) = u\n    let e = f()\n    let i = e(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u() -> ((Cur{q}) -> i32) => h\n    var kSlot: Option<Con{origin k}> = .None\n    let f: () -> ((Cur{k}) -> i32) = u\n    let e = f()\n    let i = e(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 5:38")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u(c: (Cur{q}) -> i32) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: ((Cur{k}) -> i32) -> i32 = u\n    let i = f(h)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{static}) -> i32 => 0\n    func u(c: (Cur{q}) -> i32) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: ((Cur{k}) -> i32) -> i32 = u\n    let i = f(h)\n    return 0", "UnprovenOriginRelation_Kd 6:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func u(c: Cur{q}, r: () -> Cur{q}) -> i32 => 0\n    var kSlot: Option<Con{origin k}> = .None\n    let f: (Cur{k}, () -> Cur{k}) -> i32 = u\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, m: () -> Cur{q}) -> i32\n    let f: ((() -> Cur{k}) -> i32, Option<Con{origin k}>) = (h@move, .None)\n    let i = f.0(m@move)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    t outlives q\n    x outlives t\n    let f: ((() -> Cur{k}) -> i32, Option<Con{origin k}>) = (h@move, .None)\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "UnprovenOriginRelation_Kd 6:25")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, m: () -> Cur{t}) -> i32\n    let f: ((() -> Cur{k}) -> i32, Option<Con{origin k}>) = (h@move, .None)\n    let i = f.0(m@move)\n    return 0", "UnprovenOriginContract_Kd 3:17")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    t outlives q\n    x outlives t\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (() -> Cur{k}) -> i32 = h@move\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    x outlives q\n    var kSlot: Option<Con{origin k}> = .None\n    var f: (() -> Cur{k}) -> i32 = h@move\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "UnprovenOriginRelation_Kd 6:25")]
    public void AnOriginNamedInAFunctionTypesInputIsItsPlaces(string source, string records) => Assert.Equal(records, Placed(source, Lowered));

    // SPEC 15.2.3, 15.3.6: a local's Origin that a condition its Type publishes puts above `static` is `static`, wherever the Name is declared.
    // A nested signature's input publishes nothing to the local (15.3.4), and an Origin omitted in a nested result is completed by its defaults
    // (15.4.3), whatever Name stands beside it: no published condition, `outlives static` or an equality, fixes it.
    [Theory]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<((R{k}.Item) -> i32) -> i32>, Option<Over{a: origin k, b: static}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<(S{k}.Item) -> ref{k}/i32>, Option<Over{a: origin k, b: static}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<(H<(S{k}) -> i32>.Item) -> i32>, Option<Over{a: origin k, b: static}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<((S{k}) -> i32) -> i32>, Option<Over{a: origin k, b: static}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<((R{k}.Item) -> i32) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(S{k}.Item) -> ref{k}/i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(H<(S{k}) -> i32>.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<((S{k}) -> i32) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<((R{k}.Item) -> i32) -> i32>, Option<Over{a: origin k, b: q}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<(S{k}.Item) -> ref{k}/i32>, Option<Over{a: origin k, b: q}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<(H<(S{k}) -> i32>.Item) -> i32>, Option<Over{a: origin k, b: q}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<((S{k}) -> i32) -> i32>, Option<Over{a: origin k, b: q}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: (Option<() -> Q{k}>, Option<Q{origin k}>) = (.None, .None)\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(Q{k}) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(ref/i32, Cur{k}) -> Q> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:40")]
    [InlineData("func f(q: ref/i32) -> i32\n    var kSlot: Option<Con{origin k}> = .None\n    let g: Option<(i32, Cur{k}) -> Q> = .None\n    return 0", "MissingOriginBinding_Kd 3:36")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> E> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:40")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> E{static}> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    let g: Option<(Cur{origin j}, (ref/i32) -> E)> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:48")]
    [InlineData("func f() -> i32\n    let g: Option<(Cur{origin j}, (ref/i32) -> E{static})> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> (i32, E)> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:40")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> Pair{a: static}> = .None\n    return 0", "UnprovenOriginRelation_Kd 3:40")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> Pair{a: static, b: static}> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    var jSlot: Option<Con{origin j}> = .None\n    let g: Option<(ref/i32, Cur{j}) -> Pair> = .None\n    return 0", "")]
    public void AnOriginAboveStaticIsStatic(string source, string records) => Assert.Equal(records, Placed(source, Lowered + Asked + AboveStatic));

    // SPEC 15.3.4, 9.3: it is visible in the annotation and the following scope, not in the local's initializer. A value and an Origin of one
    // name in one block clash where a reference meets both; the local itself is not found in its annotation.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<ref/i32>) = (.None, Option<ref{k}/i32>.Some(r))\n    return 0", "MissingOriginBinding_Kd 2:74")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v = d\n    let c: Cur{origin k} = Cur.init(r)\n    return c.item@follow", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k = 5\n    let z: ref{k}/i32 = c.item\n    return z", "DuplicateBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let k = 5\n        let z: ref{k}/i32 = r\n    return r", "InvalidOriginBinding_Kd 5:20")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let z: ref{k}/i32 = r\n    let c: Cur{origin k} = Cur.init(r)\n    return z", "MissingOriginBinding_Kd 2:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    var n = 0\n    while n < 3\n        let c: Cur{origin k} = Cur.init(r)\n        let z: ref{k}/i32 = c.item\n        n += z@follow\n    return n", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let act = func [] (q: ref/i32) -> i32\n        let c: Cur{origin k} = Cur.init(q)\n        let z: ref{k}/i32 = c.item\n        return z@follow\n    return act(r)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let inner = func [] (x: ref{k}/i32) -> ref{k}/i32 => x\n    return inner(c.item)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let inner = func [] (x: ref{k}/i32) -> ref{k}/i32 => x\n    return inner(y)", "UnprovenOriginRelation_Kd 4:18")]
    [InlineData("func g(r: ref/i32) -> i32\n    func inner(x: ref{k}/i32) -> ref{k}/i32 => x\n    let c: Cur{origin k} = Cur.init(r)\n    return 0", "MissingOriginBinding_Kd 2:23 | MissingOriginBinding_Kd 2:38")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let act = func [c] () -> i32\n        let z: ref{k}/i32 = c.item\n        return z@follow\n    return act()", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: ref/i32 = r\n    if true\n        let c: Option<ref/i32> = Option<ref{c}/i32>.Some(r)\n        return 1\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    if true\n        let c: Option<ref/i32> = Option<ref{c}/i32>.Some(r)\n        return 1\n    return 0", "MissingOriginBinding_Kd 3:45")]
    [InlineData("func g(r: ref/i32) -> i32\n    if true\n        let c: Cur{origin k} = Cur.init(r)\n    let z: ref{k}/i32 = r\n    return 0", "MissingOriginBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: ref{k}/i32 = c.item\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: ref{k}/i32 = c.item\n    let z: ref{k}/i32 = r\n    return 0", "DuplicateBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let k: ref{k}/i32 = c.item\n        let z: ref{k}/i32 = k\n    return 0", "")]
    public void ALocalsOriginIsSeenAfterIt(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4: it hides no visible Origin, parameter or local, the local that declares it included; a local may have its name.
    [Theory]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let d: Cur{origin k} = Cur.init(y)\n    let z: ref{k}/i32 = c.item\n    return z", "DuplicateBinding_Kd 3:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    if true\n        let c: Cur{origin k} = Cur.init(r)\n        let v: ref{k}/i32 = c.item\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v: ref{k}/i32 = d.item\n    return 0", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v = d\n    return 0", "DuplicateBinding_Kd 4:27")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin y} = Cur.init(r)\n    let z: ref{y}/i32 = c.item\n    return r", "DuplicateBinding_Kd 2:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let k: Cur{origin k} = Cur.init(r)\n    return r", "DuplicateBinding_Kd 2:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let m = 5\n    let c: Cur{origin m} = Cur.init(r)\n    return r", "DuplicateBinding_Kd 3:23")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k = 5\n    return k + c.item@follow", "")]
    [InlineData("func g {origin a} (r: ref{a}/i32, q: ref{a}/i32) -> i32\n    let c: Cur{origin a} = Cur.init(r)\n    return 0", "DuplicateBinding_Kd 2:23")]
    [InlineData("struct W {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public func m(self: ref/Self) -> ref{h}/i32\n        let c: Cur{origin h} = Cur.init(self.r)\n        return c.item", "DuplicateBinding_Kd 5:27")]
    [InlineData("func g(r: ref/i32) -> i32\n    let act: (Option<Cur{origin k}>, (ref/i32) -> i32) = (.None, func [] (q: ref/i32) -> i32\n        let c: Cur{origin k} = Cur.init(q)\n        return c.item@follow\n    )\n    return act.1(r)", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    func inner {origin k} (x: ref{k}/i32) -> ref{k}/i32 => x\n    return inner(r)@follow", "DuplicateBinding_Kd 3:24")]
    [InlineData("func g(r: ref/i32) -> i32\n    func inner(x: ref/i32) -> ref{x}/i32 => x\n    let c: Cur{origin k} = Cur.init(r)\n    return inner(c.item)@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: Cur{origin k} = Cur.init(r)\n    let b: Pair{a: origin k, b: origin j} = Pair.init(r, r)\n    let z: ref{j}/i32 = b.right\n    return 0", "DuplicateBinding_Kd 3:27")]
    [InlineData("func g(r: ref/i32) -> i32\n    let b: Pair{a: origin k, b: origin k} = Pair.init(r, r)\n    let z: ref{k}/i32 = b.right\n    return 0", "DuplicateBinding_Kd 2:40")]
    public void ALocalsOriginHidesNothing(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 23.1.2: its uses, a relation of its Type or of a later local's among them, rest on an annotation or an initializer that failed; another failure in
    // such a relation keeps its record, and so do a chain through its Origin and a Loan, which fail whatever it is.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = nosuch\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:28")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch<Cur{origin k}> = .None\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch{origin k} = .None\n    let b0: Option<Eql{a: k, b: r}> = .None\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<Cur{origin k}, i32> = .None\n    let z: ref{k}/i32 = r\n    return 0", "InvalidTypeFormation_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (1, Cur.init(r))\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch{origin k} = .None\n    let b0: Option<Over{a: k, b: r}> = .None\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch{origin k}, Option<Eql{a: k, b: zz}>)\n    return 0", "UnresolvedBinding_Kd 2:13 | MissingOriginBinding_Kd 2:51")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: [_ of Cur{origin k}] = [nosuch]\n    let h = func [] (v: ref{k}/i32) -> i32 => v@follow\n    return h(r)", "UnresolvedBinding_Kd 2:36")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: [_ of Cur{origin k}] = 5\n    let h = func [] (v: ref{k}/i32) -> i32 => v@follow\n    return h(r)", "TypeMismatch_Kd 2:35")]
    [InlineData("struct OwnBox<T is Owned>\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\nfunc g(r: ref/i32, y: ref/i32) -> i32\n    let c: OwnBox<Cur{origin k}> = OwnBox.init(.Some(Cur.init(r)))\n    let z: ref{k}/i32 = y\n    return 0", "UnprovenConstraint_Kd 5:12 | UnprovenConstraint_Kd 5:36 | UnprovenOriginRelation_Kd 6:25")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}, Option<Eql{a: k, b: r}>) = (0, Cur.init(r), Option<Eql{a: r, b: r}>.None)\n    let z: ref{k}/i32 = r\n    let h = func [] (v: ref{k}/i32) -> i32 => 0\n    return h(r)", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    let h = func [] (v: ref{k}/i32) -> ref{static}/i32 => v\n    return h(r)@follow", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    let b0: Option<Eql{a: k, b: static}> = .None\n    var n: i32 = 1\n    let z: ref{k}/i32 = n@ref\n    n = 5\n    return z@follow", "UnresolvedBinding_Kd 2:13 | UnsatisfiedOriginRelation_Kd 3:13 | ComparisonLoanConflict_Kd 6:5")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    let z: Option<ref{k}/i32> = .Some(r)\n    need(z)\n    return 0", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}, Option<Eql{a: k, b: static}>)\n    let z: Option<(Cur{k}, Eql{a: k, b: r})> = .None\n    return 0", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> ref{static}/i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    let z: ref{k}/i32 = r\n    return z", "UnresolvedBinding_Kd 2:13 | UnprovenOriginRelation_Kd 4:12")]
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let c: (Nosuch, Cur{origin k})\n    let z: ref{k}/i32 = r\n    return z", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<Cur{origin k}, i32> = .None\n    var n: i32 = 1\n    let z: ref{k}/i32 = n@ref\n    n = 5\n    return z@follow", "InvalidTypeFormation_Kd 2:12 | ComparisonLoanConflict_Kd 5:5")]
    public void AFailedAnnotationIsOneRecord(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.6: a Type that names it carries the Loans of the local's Type, whatever became of the local.
    [Theory]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    let c: Cur{origin k} = Cur.init(y@ref)\n    let z: ref{k}/i32 = c.item\n    let d = c@move\n    y = 2\n    return z@follow", "ComparisonLoanConflict_Kd 6:5")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    let c: Cur{origin k} = Cur.init(y@ref)\n    let z: ref{k}/i32 = c.item\n    let d = c@move\n    let w = y\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let n: i32 = 3\n    let z: ref{k}/i32 = n@ref\n    return z@follow", "UnsatisfiedOriginRelation_Kd 4:25")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    let c: Cur{origin k} = Cur.init(y@ref)\n    let act = func [c] () -> ref{k}/i32 => c.item\n    y = 2\n    return act()@follow", "ComparisonLoanConflict_Kd 5:5")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    let c: Cur{origin k} = Cur.init(y@ref)\n    let act = func [c] () -> ref{k}/i32 => c.item\n    let w = y\n    return act()@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var c: Cur{origin k} = Cur.init(r)\n    if true\n        let n: i32 = 3\n        c = Cur.init(n@ref)\n    let z: ref{k}/i32 = c.item\n    return z@follow", "ComparisonLoanConflict_Kd 4:9")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    var n: i32 = 2\n    var c: Cur{origin k} = Cur.init(y@ref)\n    let z: ref{k}/i32 = c.item\n    c = Cur.init(n@ref)\n    y = 3\n    return z@follow", "ComparisonLoanConflict_Kd 7:5")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    var n: i32 = 2\n    var c: Cur{origin k} = Cur.init(y@ref)\n    let z: ref{k}/i32 = c.item\n    c = Cur.init(n@ref)\n    n = 3\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var n: i32 = 1\n    var c: Cur{origin k} = Cur.init(r)\n    var i: i32 = 0\n    while i < 2\n        c = Cur.init(n@ref)\n        i = i + 1\n    n = 5\n    return c.item@follow", "ComparisonLoanConflict_Kd 8:5")]
    [InlineData("func g() -> i32\n    var n: i32 = 1\n    var c: Cur{origin k} = Cur.init(n@ref)\n    let z: ref{k}/i32 = c.item\n    n = 5\n    return z@follow", "ComparisonLoanConflict_Kd 5:5")]
    [InlineData("func g(o: Option<i32>) -> i32\n    var keep: Option<ref/i32> = .None\n    match o\n        .Some(let v)\n            var n: i32 = v\n            let c: Cur{origin k} = Cur.init(n@ref)\n            let z: ref{k}/i32 = c.item\n            keep = .Some(z)\n        .None\n            ()\n    return match keep\n        .Some(let v) => v@follow\n        .None => 0", "ComparisonLoanConflict_Kd 5:13")]
    public void ALocalsOriginCarriesItsLoans(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4, 8.5.4: a Constraint of any declaration, a `when` condition and an associated Type's right-hand side and formation Type declare no Origin, at any
    // depth: one record at the Name, on which each use of it rests (SPEC 23.1.2). The Contract reference of a conformance clause declares, also beside a `when` list.
    [Theory]
    [InlineData("func f<T is Cur{origin n}>(t: ref/T, y: ref/i32) -> i32\n    return 0", "InvalidOriginBinding_Kd 1:24")]
    [InlineData("func f<T is Src>(t: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is ref{origin n}/i32\n    return 0", "InvalidOriginBinding_Kd 2:32")]
    [InlineData("func f<T is Callable<(ref{origin q}/i32, ref{q}/i32) -> ()>>(t: ref/T, y: ref/i32) -> i32\n    return 0", "InvalidOriginBinding_Kd 1:34")]
    [InlineData("func f<T is Box<(Pair{a: y, b: origin q}) -> i32>>(t: ref/T, y: ref/i32) -> i32\n    return 0", "InvalidOriginBinding_Kd 1:39")]
    [InlineData("func f<T is Pair{a: origin n, b: origin m}>(t: ref/T, y: ref/i32) -> i32\n    return 0", "InvalidOriginBinding_Kd 1:28 | InvalidOriginBinding_Kd 1:41")]
    [InlineData("func f<T is Cur{origin n}>(t: ref/T, y: ref{n}/i32) -> ref{n}/i32\n    n outlives static\n    let z: ref{n}/i32 = y\n    return z", "InvalidOriginBinding_Kd 1:24")]
    [InlineData("func f<T is Cur{origin n}, U is Cur{n}>(t: ref/T, u: ref/U, y: ref/i32) -> i32\n    n outlives y\n    y outlives n\n    return 0", "InvalidOriginBinding_Kd 1:24")]
    [InlineData("contract V\n    associate View{origin e}\nfunc f<T is V>(t: ref/T) -> i32\n    T.(V).View{origin n} is Marker\n    return 0", "InvalidOriginBinding_Kd 4:23")]
    [InlineData("struct S<T is Cur{origin n}> {origin h}\n    public let r: ref{h}/i32\n    public func m(self: ref/Self, x: ref{n}/i32) -> i32 => 0", "InvalidOriginBinding_Kd 1:26")]
    [InlineData("enum E<T is Cur{origin h}> {origin h}\n    One(ref{h}/i32)", "InvalidOriginBinding_Kd 1:24")]
    [InlineData("struct S {origin h}\n    public let r: ref{h}/i32\n    public func m<T is K<Cur{origin n}>>(self: ref/Self, t: ref/T) -> i32\n        return 0", "InvalidOriginBinding_Kd 3:37")]
    [InlineData("contract C\n    func m<T is Cur{origin n}>(self: ref/Self, t: ref/T) -> i32", "InvalidOriginBinding_Kd 2:28")]
    [InlineData("contract C\n    associate Item\n    Self.Item is Cur{origin n}", "InvalidOriginBinding_Kd 3:29")]
    [InlineData("struct S<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin m}> when T is Cur{origin n}\n        public func g(self: ref/Self, x: ref{m}/i32, y: ref{n}/i32) -> i32 => 0", "InvalidOriginBinding_Kd 3:51")]
    [InlineData("contract C\n    associate Item{origin e} is Pair{a: e, b: origin n}\n        n outlives e", "InvalidOriginBinding_Kd 2:54")]
    [InlineData("contract C: Src\n    associate Src.Item is Cur{origin n}", "InvalidOriginBinding_Kd 2:38")]
    [InlineData("contract C\n    associate Item{origin e} is Src for Pair{a: e, b: origin n}", "InvalidOriginBinding_Kd 2:62")]
    [InlineData("struct S {origin h}\n    Self is Src\n    associate Item is Cur{origin n}\n        n outlives h\n        h outlives n\n    public let r: ref{h}/i32", "InvalidOriginBinding_Kd 3:34")]
    public void AConstraintDeclaresNoOrigin(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 23.1.2, 15.3.7: where a function is a value, a relation of its header that names a refused Origin is owed by nobody, as at a call; another operand's
    // conjunct of the same relation is, at the value.
    [Theory]
    [InlineData("x outlives k", "InvalidOriginBinding_Kd 1:28 | UnprovenConstraint_Kd 5:60")]
    [InlineData("k outlives y\n    x outlives k", "InvalidOriginBinding_Kd 1:28 | UnprovenConstraint_Kd 6:60")]
    [InlineData("(x and k) outlives y", "InvalidOriginBinding_Kd 1:28 | UnprovenConstraint_Kd 5:60 | UnprovenOriginContract_Kd 5:60")]
    public void ARelationOfARefusedNameRestsWhereAFunctionIsAValue(string relations, string records) => Assert.Equal(records, Placed(
        "func low<T is K<Cur{origin k}>>(t: ref/T, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    " + relations +
        "\n    return y\nfunc f<T>(t: ref/T, p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let h: (ref/T, ref{p}/i32, ref{q}/i32) -> ref{q}/i32 = low\n    return h(t, p, q)"));

    // SPEC 15.4.2: a Type in a Constraint is complete from what is written: a slot that its braces leave out is missing as one of a Type without braces, in a conformance
    // clause too. `Self{..}` keeps the binding that `Self` has (SPEC 15.3.1), and a nested signature its own omissions.
    [Theory]
    [InlineData("func f<T is Pair{a: y}>(t: ref/T, y: ref/i32) -> i32\n    return 0", "MissingOriginBinding_Kd 1:13")]
    [InlineData("func f<T is Src>(t: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is Box<Pair{b: y}>\n    return 0", "MissingOriginBinding_Kd 2:25")]
    [InlineData("struct S<T is Pair{a: h}> {origin h}\n    public let r: ref{h}/i32", "MissingOriginBinding_Kd 1:15")]
    [InlineData("struct S<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Pair{a: h}", "MissingOriginBinding_Kd 3:30")]
    [InlineData("struct S {origin h}\n    Self is K<Pair{a: h}>\n    public let r: ref{h}/i32", "MissingOriginBinding_Kd 2:15")]
    [InlineData("contract C\n    associate Item is Pair{a: static}", "MissingOriginBinding_Kd 2:23")]
    [InlineData("contract C: Src\n    associate Src.Item is Pair{a: static}", "MissingOriginBinding_Kd 2:27")]
    [InlineData("contract C\n    associate Item\n    Self.Item is Pair{a: static}", "MissingOriginBinding_Kd 3:18")]
    [InlineData("func f<T is Pair{a: y, b: static}>(t: ref/T, y: ref/i32) -> i32\n    return 0", "")]
    [InlineData("struct S {origin h}\n    Self is K<Pair{a: h, b: origin n}>\n    public let r: ref{h}/i32", "")]
    [InlineData("struct S {origin a, origin b}\n    Self is K<Self{a: a}>\n    public let l: ref{a}/i32\n    public let r: ref{b}/i32\nfunc f<T is K<S{a: y, b: z}>>(t: ref/T, y: ref/i32, z: ref/i32) -> i32\n    return 0\nfunc g {origin p, origin q} (s: ref/S{a: p, b: q}, y: ref{p}/i32, z: ref{q}/i32) -> i32 => f(s, y, z)", "")]
    [InlineData("func f<T is Callable<(ref/i32) -> Pair{a: static}>>(t: ref/T, y: ref/i32) -> i32\n    return 0", "")]
    [InlineData("func f<T is Src>(v: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is Pair{a: y, b: y}\n    return 0\nfunc g<U is Src>(u: ref/U, y: ref/i32) -> i32\n    U.(Src).Item is Pair{a: y, b: y}\n    return f(u, y)", "")]
    [InlineData("func f<F is Callable<() -> Pair{a: y}>>(g: F, y: ref/i32) -> ref{static}/i32\n    let p = g()\n    return p.right", "")]
    [InlineData("struct R\n    Self is Src\n    associate Item is Pair{a: static}", "MissingOriginBinding_Kd 3:23")]
    [InlineData("func f<T is Src>(v: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is Pair\n    return 0", "MissingOriginBinding_Kd 2:21")]
    [InlineData("func f<T is Src>(v: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is Box<Pair>\n    return 0", "MissingOriginBinding_Kd 2:25")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Own {origin i}\n        public let n: ref{i}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, m: ref{o}/i32)\n            self.n = n\n            self.m = m\nfunc f<T is Src>(v: ref/T, y: ref/i32) -> i32\n    T.(Src).Item is Outer.Own{y}\n    return 0", "InvalidConstraint_Kd 11:21 | MissingOriginBinding_Kd 11:21")]
    [InlineData("contract L\n    associate Item is Cur", "MissingOriginBinding_Kd 2:23")]
    [InlineData("struct S {origin x}\n    Self is Src\n    associate Src.Item is Pair{a: static, b: x}\n    public let v: ref{x}/i32", "")]
    [InlineData("contract L\n    associate V{origin s} is Copy for Pair{a: s}", "MissingOriginBinding_Kd 2:39")]
    public void AConstraintLeavesNoSlotOpen(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.4: a conformance clause's Contract reference is the one place after `is` that declares: the Type's Origin, or a conditional conformance's own,
    // which hides no visible one, and storage holds it only where a relation makes it a public one (15.3.2). A `when` list declares none and has no relations.
    [Theory]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is ref{m}/i32", "MissingOriginBinding_Kd 3:34")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin m}> when T is Marker", "")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin h}> when T is Marker", "DuplicateBinding_Kd 3:26")]
    [InlineData("enum Q<T> {origin h}\n    One(ref{h}/i32)\n    Self is Marker when T is Marker\n        h outlives h", "MisplacedSyntax_Kd 4:9")]
    [InlineData("struct W {origin w}\n    Self is K<Cur{origin p}>\n    public let v: ref{w}/i32", "")]
    [InlineData("struct W {origin w}\n    Self is K<Cur{origin p}>\n    p outlives w\n    w outlives p\n    public let v: ref{p}/i32", "")]
    public void AConformanceClauseDeclaresItsOrigins(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.2, 15.3.4: storage and every other Constraint of the Type hold it only where a relation makes it a public Origin: a hidden one is an error at the
    // name, in either order of the clauses. Another conformance clause, the `when` list of its own one and an associated Type's specification name it freely.
    [Theory]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is K<Cur{p}>\n    public let r: ref{h}/i32", "InvalidOriginBinding_Kd 3:16")]
    [InlineData("struct Q<T> {origin h}\n    T is K<Cur{p}>\n    Self is K<Cur{origin p}>\n    public let r: ref{h}/i32", "InvalidOriginBinding_Kd 2:16")]
    [InlineData("enum Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is Callable<(ref{p}/i32) -> i32>\n    One(ref{h}/i32)", "InvalidOriginBinding_Kd 3:24")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is K<Cur{p}>\n    p outlives h\n    public let r: ref{h}/i32", "InvalidOriginBinding_Kd 3:16")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is K<Cur{p and h}>\n    public let r: ref{h}/i32", "InvalidOriginBinding_Kd 3:16")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is K<Cur{p}>\n    p outlives h\n    h outlives p\n    public let r: ref{h}/i32", "")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    T is K<Cur{h}>\n    public let r: ref{h}/i32", "")]
    [InlineData("struct Q<T> {origin h}\n    Self is K<Cur{origin p}>\n    public let r: ref{p}/i32", "InvalidOriginBinding_Kd 3:23")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin p}> when T is K<Cur{p}>", "")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<ref{origin p}/i32>\n    associate Out is ref{p}/i32", "")]
    [InlineData("contract M<X>\n    associate Out{origin e}\nenum Q\n    associate Out{origin e} is Pair{a: e, b: p}\n    Self is M<Cur{origin p}>\n    One", "")]
    [InlineData("contract M<X>\n    associate Out\n    func map(self: ref/Self, x: X) -> Out\nstruct Q\n    Self is M<ref{origin p}/i32>\n    associate M<ref{p}/i32>.Out is ref{p}/i32\n    public init() => ()\n    public func map(self: ref/Self, x: ref{p}/i32) -> ref{p}/i32 => x", "")]
    public void AConformancesOriginIsHiddenElsewhere(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.2, 15.3.4: so is one that no name writes there, where the completed Type of a stored part or of a Constraint brings it. The record stands at
    // the innermost Type that names it, and no body reads the part. A projection whose binding drops the Origin brings none.
    [Theory]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: Self.Out", "InvalidOriginBinding_Kd 6:19")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: Option<(Self.Out, i32)>", "InvalidOriginBinding_Kd 6:27")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: Option<Self.Out>\nfunc f(q: ref/Q) -> i32\n    return match q.x\n        .Some(let c) => c.item@follow\n        .None => 0", "InvalidOriginBinding_Kd 6:26")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let f: (Self.Out) -> i32", "InvalidOriginBinding_Kd 6:20")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: (Self.Out, Cur{p})", "InvalidOriginBinding_Kd 6:20 | InvalidOriginBinding_Kd 6:34")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\nstruct P\n    public let x: Q.Out", "InvalidOriginBinding_Kd 7:19")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\nopen struct Keep<T>\n    public let n: i32\n    public init() => self.n = 0\nstruct P : Keep<Q.Out>\n    public init() : base() => ()", "InvalidOriginBinding_Kd 9:17")]
    [InlineData("contract M<X>\n    associate Out\nenum Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    One\n    Two(Self.Out)\nfunc f(q: ref/Q) -> i32\n    return match q\n        .Two(let c) => c.item@follow\n        .One => 0", "InvalidOriginBinding_Kd 7:9")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q<T is K<Self.Out>>\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}", "InvalidOriginBinding_Kd 3:17")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q<T is (Copy and not K<Option<Self.Out>>)>\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}", "InvalidOriginBinding_Kd 3:38")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q {origin h}\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    p outlives h\n    h outlives p\n    public let x: Option<Self.Out>", "")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q {origin h}\n    Self is M<Cur{h}>\n    associate Out is Cur{h}\n    public let x: Option<Self.Out>\nstruct P {origin h}\n    public let x: Q{h}.Out", "")]
    [InlineData("contract M<X>\n    associate Out\ncontract N\n    associate Of\nstruct H<T>\n    Self is N\n    associate Of is bool\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: Option<H<Self.Out>.Of>\nstruct P<T is K<H<Q.Out>.Of>, U is H<Q.Out>.Of>\n    public let x: H<Q.Out>.Of", "")]
    [InlineData("contract M<X>\n    associate Out\ncontract N\n    associate Of\nstruct H<T>\n    Self is N\n    associate Of is bool\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: (H<Self.Out>.Of, H<Cur{p}>.Of)", "InvalidOriginBinding_Kd 11:42")]
    [InlineData("contract M<X>\n    associate Out\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public init() => ()\n    public func same(x: Self.Out) -> Self.Out => x@move", "")]
    public void ACompletedStoredTypeNamesNoHiddenOrigin(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 23.1.2: the refused part keeps its Type but for that Origin, so every other position is judged as beside an Origin that is not declared at all (`m`)
    // and as beside an omitted one, and what is right has no record. `at` is the column of the Type whose Origin it is.
    [Theory]
    [InlineData("struct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public var x: Option<Cur$>\n    public init() => self.x = .None\n    public func put(self: uniq/Self, c: Cur{p}) => self.x = .Some(c)", 26, "@ | TransferRequired_Kd 8:67")]
    [InlineData("public struct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public var x: Option<(Cur$, Tag)>\n    public init() => self.x = .None", 27, "InaccessibleBinding_Kd 6:19 | @")]
    [InlineData("struct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public let x: Option<(Cur$, Q)>", 27, "InvalidInlineLayout_Kd 3:1 | @")]
    [InlineData("struct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public var x: (i32, Option<Cur$>)\n    public init() => self.x = (0, .None)", 32, "@")]
    [InlineData("struct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n    public var x: Option<Cur$>\n    public init() => self.x = .None\ngroup G\n    public var q: Q = Q.init()", 26, "@")]
    public void APartWithAHiddenOriginIsJudgedAtEveryOtherPosition(string members, int at, string records)
    {
        foreach (var (slot, code) in (ReadOnlySpan<(string, string)>)[("{p}", "InvalidOriginBinding_Kd"), ("{m}", "MissingOriginBinding_Kd"), (string.Empty, "MissingOriginBinding_Kd")])
        {
            var record = $"{code} 6:{at + (slot.Length == 0 ? 0 : 4)}";
            Assert.Equal(records.Replace("@", record), Placed("contract M<X>\n    associate Out\n" + members.Replace("$", slot) + "\nstruct Tag\n    public init() => ()"));
        }
    }

    // A rebind forms each refused part again and refuses it alike, in storage that the first pass left.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ARefusedStoredTypeIsRefusedAlikeInARebind()
    {
        var c = MinimalEmissionTest.Analyze("contract M<X>\n    associate Out\nopen struct Keep<T>\n    public init() => ()\nstruct Q\n    Self is M<Cur{origin p}>\n    associate Out is Cur{p}\n" +
            "    public let x: Option<Self.Out>\nstruct P : Keep<Q.Out>\n    public init() : base() => ()\nenum E\n    One(Q.Out)\n" + Constrained + "public func main() => ()\n");
        var first = c.Binding.Issues.ToArray();
        Assert.Equal(3, first.Length);
        c.Bind();
        Assert.Equal(first, c.Binding.Issues.ToArray());
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        Assert.Equal(first, c.Binding.Issues.ToArray());
    }

    // SPEC 9.7.2, 15.4.2: a path's segment that goes on by its base clause completes its own slots at the path's position; in a Pattern, in every
    // expression (a body, a Property's initializer, a default, a base call; 15.3.6, 15.4.4) and in a length it leaves them to its use. `$` stands for Based.
    [Theory]
    [InlineData("$struct P\n    public let m: He.Mark", "MissingOriginBinding_Kd 12:19")]
    [InlineData("$struct P {origin s}\n    public var m: Option<He.Mark>\n    public init() => self.m = .None\n    public func put(self: uniq/Self, m: ref/El{s}.Mark) => self.m = .Some(m@follow)\nfunc f(p: ref/P) -> i32\n    match p.m\n        .Some(let m) => return m.r@follow\n        .None => return 0", "MissingOriginBinding_Kd 12:26 | TransferRequired_Kd 14:75")]
    [InlineData("$enum P\n    One\n    Two(He.Mark)", "MissingOriginBinding_Kd 13:9")]
    [InlineData("$struct P<T is K<He.Mark>>", "MissingOriginBinding_Kd 11:17")]
    [InlineData("$struct P {origin p}\n    public let m: He{p}.Mark", "")]
    [InlineData("$func f(m: He.Mark) -> i32 => m.r@follow\nfunc g(r: ref/i32) -> He.Mark => El.Mark.init(r)\nfunc h(r: ref/i32) -> i32\n    let m: He.Mark = El.Mark.init(r)\n    return f(m@move) + g(r).r@follow", "")]
    [InlineData("$func f(m: He.Mark, into: uniq/(Option<He.Mark>)) -> () => into@follow = .Some(m@move)", "UnprovenOriginRelation_Kd 11:79")]
    [InlineData("$func f(n: i32) -> He.Mark\n    let k = n\n    return El.Mark.init(k@ref)", "UnsatisfiedOriginRelation_Kd 13:12")]
    [InlineData("$struct P\n    public let f: (He.Mark) -> i32\n    public init(f: (El.Mark) -> i32) => self.f = f@move\nfunc show(m: El.Mark) -> i32 => m.r@follow\nfunc run(p: ref/P) -> i32\n    let n = 7\n    return p.f(El.Mark.init(n@ref))", "")]
    [InlineData("$func run<F is Callable<(He.Mark) -> i32>>(f: ref/F) -> i32\n    let n = 7\n    return f(El.Mark.init(n@ref))\nfunc show(m: He.Mark) -> i32 => m.r@follow\nfunc go() -> i32 => run(show@ref)", "")]
    [InlineData("$func out(f: (El.Mark) -> ref{static}/i32) -> ref{static}/i32\n    let n = 7\n    return f(El.Mark.init(n@ref))\nfunc give(m: He{static}.Mark) -> ref{static}/i32 => m.r\nfunc go() -> ref{static}/i32 => out(give)", "UnprovenOriginContract_Kd 15:37")]
    [InlineData("$func f(k: ref/El.Kind, j: El.Kind = He.Kind.No) -> i32\n    match k\n        He.Kind.So(let r) => return r@follow\n        He.Kind.No => return 0", "")]
    [InlineData("$struct P\n    public var k: El{static}.Kind = He.Kind.No\n    public init() => ()\ngroup G\n    public let n: i32 = G.size(He.Kind.So(G.num()@ref))\n    public func size(k: El.Kind) -> i32 => 1\n    public func num() -> i32 => 7", "")]
    [InlineData("$struct P\n    public var k: He.Kind = He.Kind.No\n    public init() => ()", "MissingOriginBinding_Kd 12:19")]
    [InlineData("$open struct Kp\n    public init(k: El.Kind) => ()\nstruct P : Kp\n    public init() : base(He.Kind.No) => ()", "")]
    [InlineData("open struct Bx\n    public group Lim\n        public let max: isize = 3\n    public init() => ()\nopen struct By {origin d} : Bx\n    public let r: ref{d}/i32\n    public init(r: ref{d}/i32) : base() => self.r = r\nstruct P\n    public var c: [By.Lim.max of i32] = [1, 2, 3]\n    public init() => ()\nfunc f(c: [By.Lim.max of i32]) -> i32 => c[0]", "")]
    [InlineData("open struct Bx\n    public group Lim\n        public let max: i32 = 3\n    public init(n: i32) => ()\nopen struct By {origin d} : Bx\n    public init() : base(0) => ()\nfunc f(n: i32 = By.Lim.max) -> i32 => n", "")]
    [InlineData("open struct Bx\n    public group Lim\n        public let max: i32 = 3\n    public init(n: i32) => ()\nopen struct By {origin d} : Bx\n    public init() : base(0) => ()\nstruct P : Bx\n    public init() : base(By.Lim.max) => ()", "")]
    [InlineData("$open struct Hi {origin d} : El{d}\n    public var last: Option<Self.Mark>\n    public init() : base() => self.last = .None\n    public func put(self: uniq/Self, m: Hi{d}.Mark) -> () => self.last = .Some(m@move)\n    public func set(self: uniq/Self, m: Hi.Mark) -> () => self.last = .Some(m@move)", "UnprovenOriginRelation_Kd 15:77")]
    [InlineData("open struct Duo<A, B> {origin c}\n    public init() => ()\n    public struct Mark\n        public let a: A\n        public let b: B\n        public let r: ref{c}/i32\nopen struct Twice<K> {origin t} : Duo<K, K>{t}\n    public init() : base() => ()\nopen struct Thrice<K> {origin e} : Twice<K>{e}\n    public init() : base() => ()\nfunc f<K>(m: Twice<K>.Mark) -> K => m.b@move\nfunc g(m: Thrice<i32>.Mark) -> i32 => m.r@follow + m.a", "")]
    [InlineData("open struct El\n    public enum Kind\n        One\n        Two\n    public init() => ()\nopen struct He {origin d} : El\n    public let r: ref{d}/i32\n    public init(r: ref{d}/i32) : base() => self.r = r\nstruct P\n    public let k: He.Kind", "MissingOriginBinding_Kd 10:19")]
    [InlineData("open struct El\n    public enum Kind\n        One\n        Two\n    public init() => ()\nopen struct He {origin d} : El\n    public let r: ref{d}/i32\n    public init(r: ref{d}/i32) : base() => self.r = r\nstruct P\n    public let k: El.Kind\n    public let l: He{static}.Kind\ngroup G\n    public let k: He.Kind = .One\nfunc f(k: He.Kind) -> El.Kind => k@move", "")]
    public void ASegmentBeforeABaseCompletesItsSlots(string source, string records) => Assert.Equal(records, Placed(source.Replace("$", Based)));

    // SPEC 8.10, 15.3.4: a Callable bound names Origins as a Function Type does, and each is fixed for every call.
    [Theory]
    [InlineData("func pick(c: Cur{static}) -> i32 => c.item@follow\nfunc f<F is Callable<(Cur{x}) -> i32>>(g: ref/F, x: ref/i32) -> i32\n    return g(Cur.init(x))\nfunc run(x: ref/i32) -> i32\n    let c = pick\n    return f(c@ref, x)", "UnprovenConstraint_Kd 6:14")]
    [InlineData("func any(c: Cur) -> i32 => c.item@follow\nfunc f<F is Callable<(Cur{x}) -> i32>>(g: ref/F, x: ref/i32) -> i32\n    return g(Cur.init(x))\nfunc run(x: ref/i32) -> i32\n    let c = any\n    return f(c@ref, x)", "")]
    [InlineData("contract Runs\n    func run<F is Callable<(ref{y}/i32) -> i32>>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\nstruct R\n    Self is Runs\n    public func run<F is Callable<(ref{y}/i32) -> i32>>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\n        return 0", "")]
    public void ACallableBoundWritesOrigins(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.6.5, 15.8.2, 10.7: such a result is asked of the values that the Closure returns, in its own body, where the region of a `var` around it is its
    // candidate, statements after the Closure included; the comparison bounds no region of the body around.
    [Theory]
    [InlineData("    return run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , b)", "UnprovenOriginRelation_Kd 12:16")]
    [InlineData("    return run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , a)", "")]
    [InlineData("    let n = run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , b)\n    s = b\n    return n", "")]
    [InlineData("    let n = run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , a)\n    s = b\n    return n", "UnprovenOriginRelation_Kd 12:16")]
    [InlineData("    var t = b\n    return run(func [s] (z) => mk(s), t)", "")] // as where t is captured too (Q-1918)
    [InlineData("    var t = a\n    return run(func [s, t] (z) => mk(s), t)", "")]
    public void AnInvariantResultIsAskedInTheClosuresBody(string lines, string records) => Assert.Equal(records, Placed(InvariantAsked + lines));

    // SPEC 15.4.2, 15.3.4: a Type in a Constraint written without braces leaves no slot to the Constraint: its missing Origin is the record at the
    // Type, whichever declaration's clause it stands in.
    [Theory]
    [InlineData("func f<T is Cur>(t: ref/T) -> i32\n    return 0", "MissingOriginBinding_Kd 1:13")]
    [InlineData("func f<T is (Cur)>(t: ref/T) -> i32\n    return 0", "MissingOriginBinding_Kd 1:14")]
    [InlineData("func f<T>(x: ref/i32, t: ref/T) -> i32\n    T is (Pair){a: x, b: x}\n    return 0", "MissingOriginBinding_Kd 2:11 | ExpectedSyntax_Kd 2:16")]
    [InlineData("func f<T is Cur and Marker>(t: ref/T) -> i32\n    return 0", "MissingOriginBinding_Kd 1:13")]
    [InlineData("struct H<T is Cur>\n    public let n: i32", "MissingOriginBinding_Kd 1:15")]
    [InlineData("contract L<X is Cur>", "MissingOriginBinding_Kd 1:17")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    associate Oth is Pair", "MissingOriginBinding_Kd 2:23 | MissingOriginBinding_Kd 3:22")]
    public void ATypeWithoutBracesInAConstraintLeavesNoSlot(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.1, 15.3.4: a refused name that declares nothing covers no later one of its name that is declared: a local's, a path segment's,
    // a member's under a base clause's.
    [Theory]
    [InlineData("func f(n: raw/u8, r: ref/i32) -> i32\n    let p: raw{origin a}/u8 = n\n    let q: ref{origin a}/i32 = r\n    func inner {origin a} (x: ref{a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8 | DuplicateBinding_Kd a, first declaration")]
    [InlineData("struct Outer {origin o}\n    public struct In\nfunc f {origin a} (p: raw{origin a}/u8, q: Outer{a}.In, r: ref/i32) -> i32\n    func inner {origin a} (x: ref{a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8 | DuplicateBinding_Kd a, Origin slot")]
    [InlineData("open struct B {origin b}\n    public init(v: ref{b}/i32) => ()\nstruct D: B{origin k}\n    public init(v: ref{static}/i32): base(v) => ()\n    public func g(self: ref/Self, x: ref/i32) -> ref{x}/i32 => x", "InvalidOriginBinding_Kd k")]
    public void ANameThatDeclaresNothingCoversNone(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4: a function lists the Origins that its signature declares, each once and in order: a reference adds none, nor does
    // a refused or a repeated declaration, nor one of a Constraint that the signature does not name.
    [Theory]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "f a", "")]
    [InlineData("func f {origin b, origin a} (x: ref{b}/i32, w: ref{b}/i32, y: ref{a}/i32, z: ref{a}/i32) -> ref{a}/i32 => x", "f b a", "UnprovenOriginRelation_Kd")]
    [InlineData("func f {origin a, origin a} (x: ref{a}/i32, y: ref{a}/i32, z: ref{a}/i32) -> ref{a}/i32 => z", "f a", "DuplicateBinding_Kd")]
    [InlineData("func f(x: raw{origin a}/i32, y: ref{a}/i32) -> i32 => 0", "f", "InvalidOriginBinding_Kd")]
    [InlineData("func f {origin a} (cb: (ref{a}/i32) -> i32, y: ref{a}/i32) -> i32 => cb(y)", "f a", "")]
    public void AFunctionListsEachOriginOnce(string source, string names, string codes)
    {
        Assert.Equal(codes, Codes(source));
        var function = KotoTree.Walk(MinimalEmissionTest.Analyze(source).Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Equal(names, string.Join(' ', function.Origins.Prepend(function.Name)));
    }

    // SPEC 15.3.2: a header declares its slots with `origin`, in every fragment.
    [Theory]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32", "")]
    [InlineData("struct S<T> {origin a, origin b,}\n    a outlives b\n    public let v: ref{a}/T\n    public let w: ref{b}/T", "")]
    [InlineData("enum E {origin s}\n    Some(ref{s}/i32)\n    None", "")]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32\nstruct S {origin s}\n    public let w: ref{s}/i32", "")]
    [InlineData("struct O {origin o}\n    public let v: ref{o}/i32\n    public struct I {origin i}\n        public let v: ref{i}/i32\n        public let w: ref{o}/i32", "")]
    [InlineData("struct S {origin s, origin s}\n    public let v: ref{s}/i32", "DuplicateBinding_Kd")]
    [InlineData("struct S {origin s}\n    public let v: ref{t}/i32", "MissingOriginBinding_Kd")]
    public void ABraceHeaderDeclaresItsSlots(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4: no Origin is named `origin`, so no slot is; a Name that begins so is free, and so is `own`, but a header declares it. A
    // Contract takes no header, whatever its braces hold.
    [Theory]
    [InlineData("struct H {own}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin own}", "")]
    [InlineData("struct H {origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origins}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin origins}", "")]
    [InlineData("enum H {own}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {origin own}\n    None", "")]
    [InlineData("contract H {own}", "ExpectedSyntax_Kd")]
    [InlineData("contract H", "")]
    public void NoSlotIsNamedOrigin(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.2, 23.1.2: a refused entry is the header's one record: the names that the header writes stay slots, and a check of the slots'
    // number rests on it.
    [Theory]
    [InlineData("static, origin a")]
    [InlineData("1, origin a")]
    [InlineData("a: b")]
    [InlineData("_, origin a")]
    [InlineData("origin a, b.c")]
    [InlineData("own, origin a")]
    [InlineData("origin, origin a")]
    [InlineData("origin a, b")]
    [InlineData("a, origin b")]
    [InlineData("origin a b")]
    public void ARefusedHeaderEntryIsOneRecord(string header)
    {
        var type = $"struct S {{{header}}}\n    public let v: ref{{a}}/i32\n";
        Assert.Equal("ExpectedSyntax_Kd", Codes(type));
        Assert.Equal("ExpectedSyntax_Kd", Codes(type + "func f(x: ref/i32, y: S{x}) => ()"));
        Assert.Equal("ExpectedSyntax_Kd", Codes(type + "func f(x: ref/i32, y: ref/i32, z: S{x, y}, w: S{a: x, b: y}) => ()"));
        Assert.Equal("ExpectedSyntax_Kd UnresolvedBinding_Kd", Codes(type + "func f(x: Nosuch) => ()"));
    }

    [Theory]
    [InlineData("struct S {1}\nfunc f(x: ref/i32, y: S{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {}\nfunc f(x: ref/i32, y: S{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S<T> {1}\nfunc f(x: ref/i32, y: S<i32>{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {origin a}\n    public let v: ref{a}/i32\nstruct S {1}", "ExpectedSyntax_Kd")]
    [InlineData("struct S {1}\nstruct U\nfunc f(x: ref/i32, y: U{x}) => ()", "ExpectedSyntax_Kd InvalidOriginBinding_Kd")]
    [InlineData("struct S {origin a, 1}\nstruct S {origin a, origin b}\nfunc f(x: ref/i32, y: S{x, x}, z: S{a: x, b: x}) => ()", "ExpectedSyntax_Kd InvalidOriginBinding_Kd")]
    [InlineData("struct S {origin a, origin b}\nstruct S {origin a, 1}\nfunc f(x: ref/i32, y: S{x, x}, z: S{a: x, b: x}) => ()", "ExpectedSyntax_Kd InvalidOriginBinding_Kd")]
    public void ACheckOfTheSlotsRestsOnARefusedHeader(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 6.1.2, 23.1.2: a slot that a refused header does not write is known from another fragment's header, in either order, and a third header
    // agrees with that one.
    [Theory]
    [InlineData("{origin a, 1}", "{origin a, origin b}")]
    [InlineData("{origin}", "{origin a, origin b}")]
    public void ARefusedHeaderTakesTheNamesOfAnother(string refused, string whole)
    {
        const string fields = "\n    public let {0}: ref{b}/i32\n    public let {0}2: ref{a}/i32\n";
        var (first, second) = (fields.Replace("{0}", "v", StringComparison.Ordinal), fields.Replace("{0}", "w", StringComparison.Ordinal));
        Assert.Equal("ExpectedSyntax_Kd", Codes($"struct S {refused}{first}struct S {whole}{second}"));
        Assert.Equal("ExpectedSyntax_Kd", Codes($"struct S {whole}{first}struct S {refused}{second}"));
        Assert.Equal("ExpectedSyntax_Kd MissingOriginBinding_Kd", Codes($"struct S {refused}{first}struct S {whole}\n    public let w: ref{{c}}/i32\n"));
        Assert.Equal("ExpectedSyntax_Kd", Codes($"struct S {refused}{first}struct S {whole}{second}struct S {whole}\n"));
        Assert.Equal("DuplicateBinding_Kd ExpectedSyntax_Kd", Codes($"struct S {refused}{first}struct S {whole}{second}struct S {whole.Replace('b', 'c')}\n"));
    }

    // SPEC 6.1.2, 23.1.2: a name that a refused header does write and another fragment lacks is a disagreement of its own.
    [Theory]
    [InlineData("struct S {origin a, 1}\nstruct S")]
    [InlineData("struct S\nstruct S {origin a, 1}")]
    [InlineData("struct S {origin a, 1}\nstruct S {origin b}")]
    [InlineData("struct S {origin a, 1}\nstruct S\nstruct S {origin a}")]
    public void ARefusedHeaderIsComparedByTheNamesItWrites(string source) => Assert.Equal("DuplicateBinding_Kd ExpectedSyntax_Kd", Codes(source));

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
    [InlineData(Projected + "func f<T is Src>(y: ref/i32) -> i32\n    T.(Src).Item is Box<Pair>\n    return 0", "MissingOriginBinding_Kd")]
    [InlineData("func f {origin k} (p: Pair{a: k, b: k}, x: ref{k}/i32) -> ref{k}/i32 => p.right", "")]
    [InlineData("func f {origin k} (p: Pair{a: k, b: k}) -> ref{k}/i32 => p.left", "")]
    [InlineData("func f(p: Pair) -> ref{p.a}/i32 => p.left", "")]
    [InlineData("func f(p: Pair) -> ref{p.a}/i32 => p.right", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(p: Pair) -> ref{p.b}/i32 => p.right", "")]
    [InlineData("func f(p: Pair) -> ref{p.b}/i32 => p.left", "UnprovenOriginRelation_Kd")]
    [InlineData("func f {origin k, origin k} (p: Pair{a: k, b: k}) -> i32 => 0", "DuplicateBinding_Kd")]
    [InlineData("func f {origin k} (p: Pair{c: k}, q: ref{k}/i32) -> ref{k}/i32 => q", "InvalidOriginBinding_Kd")]
    [InlineData(ItemOfSlots + "    public func g(self: ref/Self, x: ref/i32) -> Self.Item{x} => Cu.init(x)", "InvalidOriginBinding_Kd")]
    [InlineData(ItemOfSlots + "    public func g(self: ref/Self) -> Self.Item => Cu.init(self.u)", "")]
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
        Assert.EndsWith("Pair{a: x, b: y}, Pair{a: x, b: y}", types, StringComparison.Ordinal);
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
        => Assert.Equal(codes, Codes("struct Nest {origin a, origin b, origin c}\n    a outlives b\n    b outlives c\n    public let l: ref{a}/i32\n    public let m: ref{b}/i32\n    public let r: ref{c}/i32\nfunc f(x: ref/i32, y: ref/i32) -> i32\n    let z = Option<{0}>.None\n    return 0".Replace("{0}", type, StringComparison.Ordinal)));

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
    [InlineData("\n", Projected + "func f<T is Src>(y: ref/i32) -> i32\n    T.(Src).Item is Box<Outer.Own{y}>\n    return 0", "MissingOriginBinding_Kd")]
    public void BracesFillTheOwnSlotsOfTheirName(string place, string source, string codes) => Assert.Equal(codes, Codes(Inner(place, source)));

    // SPEC 15.3.2, 15.4.2: storage, a specification, a formation Type and a base need every slot; static storage gives `static` to one that braces leave.
    [Theory]
    [InlineData("struct H {origin h}\n    public let p: Pair{a: h, b: h}", "")]
    [InlineData("struct H {origin h}\n    public let p: Pair{a: h}", "MissingOriginBinding_Kd Pair{a: h}")]
    [InlineData("enum E {origin h}\n    Some(Pair{b: h, a: h})\n    None", "")]
    [InlineData("enum E {origin h}\n    Some(Pair{b: h})\n    None", "MissingOriginBinding_Kd Pair{b: h}")]
    [InlineData("group G\n    public let p: Option<Pair{a: static}> = .None", "")]
    [InlineData("struct H\n    let v: i32\n    public computed p: Pair{a: self, b: self}\n        get() => Pair.init(self.v@ref, self.v@ref)", "")]
    [InlineData("contract L\n    associate Item\nstruct H {origin h}\n    Self is L\n    associate Item is Pair{a: h, b: h}\n    public let v: ref{h}/i32", "")]
    [InlineData("contract L\n    associate Item\nstruct H {origin h}\n    Self is L\n    associate Item is Pair{a: h}\n    public let v: ref{h}/i32", "MissingOriginBinding_Kd Pair{a: h}")]
    [InlineData(Projected + "contract L\n    associate V{origin s} is Src for Pair{a: s, b: static}", "")]
    [InlineData(Projected + "contract L\n    associate V{origin s} is Src for Pair{a: s}", "MissingOriginBinding_Kd Pair{a: s}")]
    [InlineData("open struct B {origin a, origin b}\n    public init(v: ref{a}/i32, w: ref{b}/i32) => ()\nstruct D {origin z}: B{b: z, a: z}\n    public init(v: ref{z}/i32): base(v, v) => ()", "")]
    [InlineData("open struct B {origin a, origin b}\n    public init(v: ref{a}/i32, w: ref{b}/i32) => ()\nstruct D {origin z}: B{b: z}\n    public init(v: ref{z}/i32): base(v, v) => ()", "MissingOriginBinding_Kd B{b: z}")]
    public void StorageNeedsEverySlot(string source, string records) => Assert.Equal(records, Unplaced(TwoSlots + source));

    // SPEC 15.3.4: a Field, a Property's Type, a payload and a base clause declare no Origin: each Name that they declare is one record, also where
    // the Name is visible, and what names it there rests on it. A raw layer has its own record.
    [Theory]
    [InlineData("struct H\n    public let v: ref{origin k}/i32", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H {origin k}\n    public let v: Option<S{origin k}>", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H {origin h}\n    public let p: Option<Pair{a: h, b: origin k}>", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public let p: Pair{a: origin k, b: origin l}", "InvalidOriginBinding_Kd k | InvalidOriginBinding_Kd l")]
    [InlineData("struct H\n    public let g: (ref{origin k}/i32) -> ref{k}/i32", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public let v: raw{origin k}/i32", "InvalidOriginBinding_Kd raw{origin k}/i32")]
    [InlineData("enum E\n    Some(S{origin k})\n    None", "InvalidOriginBinding_Kd k")]
    [InlineData("enum E\n    Some(S{origin k}, Missing, ref/i32)\n    None", "InvalidOriginBinding_Kd k | UnresolvedBinding_Kd Missing | MissingOriginBinding_Kd ref/i32")]
    [InlineData("enum E\n    Some(Missing, S{origin k}, ref/i32)\n    None", "UnresolvedBinding_Kd Missing | InvalidOriginBinding_Kd k | MissingOriginBinding_Kd ref/i32")]
    [InlineData("open struct B {origin b}\n    public init(v: ref{b}/i32) => ()\nstruct D {origin z}: B{origin k}\n    public init(v: ref{z}/i32): base(v) => ()", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public computed c: Option<S{origin k}>\n        get(self: ref/Self) => .None", "InvalidOriginBinding_Kd k")]
    [InlineData("group G\n    public let p: Option<S{origin k}> = .None", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public let p: Pair{a: origin k, b: nosuch}", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd nosuch, the Type, which writes no Origin header")]
    [InlineData("struct H\n    public var c: Option<S{origin k}>\n        get\n        set", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public var c: Pair{a: origin k, b: nosuch}\n        get\n        set", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd nosuch, the Type, which writes no Origin header")]
    [InlineData("struct H\n    public let v: ref{origin k}/i32\n    public init(v: ref{k}/i32) => self.v = v", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd k")]
    [InlineData("open struct Cu {origin c}\n    public init(v: ref{c}/i32) => ()\nstruct Dk {origin a}: Cu{origin k}\n    public init(v: ref{a}/i32): base(v) => ()\n    public func g(self: ref/Self, z: ref{k}/i32) -> i32 => 0", "InvalidOriginBinding_Kd k")]
    public void StorageDeclaresNoOrigin(string source, string records) => Assert.Equal(records, Unplaced(OneSlot + TwoSlots + source));

    // SPEC 15.3.4: in a nested signature's input a slot that braces leave unwritten is a new Origin for each call; in an expression (a body, a default, a Property's
    // initializer) it is inferred, which Binding does not form yet (temporary: PLAN G2771).
    [Theory]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x}) -> i32) -> i32 => 0", "")]
    [InlineData("func f(x: ref/i32, cb: (owner/(Pair{a: x})) -> i32) -> i32 => 0", "")]
    [InlineData("func f(x: ref/i32, cb: (Outer.Own{x}) -> i32) -> i32 => 0", "")]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x, b: x}) -> i32) -> i32 => 0", "")]
    [InlineData("struct H {origin k}\n    public let cb: (Pair{a: k}) -> i32", "")]
    [InlineData("func f(x: ref/i32) -> Option<Pair{a: x, b: x}>\n    return Option<Pair{a: x}>.None", "Unsupported_Kd Pair{a: x}")]
    [InlineData("func f(p: Option<Pair{a: static, b: static}> = Option<Pair{a: static}>.None) -> i32 => 0", "Unsupported_Kd Pair{a: static}")]
    [InlineData("struct P\n    public var p: Option<Pair{a: static, b: static}> = Option<Pair{a: static}>.None", "Unsupported_Kd Pair{a: static}")]
    [InlineData("struct P\n    public var p: Option<Pair{a: static}>", "MissingOriginBinding_Kd Pair{a: static}")]
    public void WhatBracesLeaveIsPerCallInAnInput(string source, string records) => Assert.Equal(records, Unplaced(TwoSlots + Inner("\n", string.Empty) + Projected + source));

    // SPEC 15.3.1: a Contract, a group and a length have no slots: no list on their names passes in silence.
    [Theory]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T is K{static}>(t: T) -> i32\n    return 0", "InvalidOriginBinding_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T is K{a: static, b: static}>(t: T) -> i32\n    return 0", "InvalidOriginBinding_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nstruct S\n    Self is K{a: static, b: static}\n    public func m(self: ref/Self) -> i32 => 0", "InvalidOriginBinding_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\ncontract L: K{a: static, b: static}", "InvalidConstraint_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\n    func g(self: ref/Self) -> Self{a: static}", "InvalidOriginBinding_Kd")]
    [InlineData("group G\n    public func h() -> i32 => 0\nfunc f(y: G{a: static}) -> i32 => 0", "UnresolvedBinding_Kd")]
    [InlineData("func w<length N>(x: [N of i32]) -> i32 => 0\nfunc f<length N>(y: [N of i32]) -> i32 => w<N{static}>(y)", "InvalidTypeFormation_Kd NoApplicableOverload_Kd")]
    [InlineData("func w<length N>(x: [N of i32]) -> i32 => 0\nfunc f<length N>(y: [N of i32]) -> i32 => w<N{a: static, b: static}>(y)", "InvalidTypeFormation_Kd NoApplicableOverload_Kd")]
    [InlineData("func f<length N>(y: [N{static} of i32]) -> i32 => 0", "ExpectedSyntax_Kd")]
    public void AListOnANameWithoutSlotsIsRefused(string source, string code) => Assert.Contains(code, Codes(source), StringComparison.Ordinal);

    // SPEC 15.3.1, 9.7.1, 9.7.2, 23.1.2 (PLAN G3714, G3733): the slots of a name stay open where its list fails, and those that a path omits at the
    // qualifier that leaves them. The completion of a declaration's Origins rewrites every Type of it and leaves an open slot open: the list's
    // record stands alone, and the path is what it is.
    [Theory]
    [InlineData("func g(w: In<bool>{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(w: (In<bool>{nosuch})) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(w: Option<In<bool>{nosuch}>) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(w: ref/i32) -> In<bool>{nosuch} => $abort(\"no\")", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(x: ref/i32, w: Two<bool>{a: x, b: nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(x: ref/i32, w: Two<bool>{c: x}) -> i32 => 0", "InvalidOriginBinding_Kd Two<bool>{c: x}")]
    [InlineData("func g(w: In<bool>) -> i32\n        let z: In<bool>{nosuch} = w@move\n        return 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("let f: In<bool>{nosuch}", "MissingOriginBinding_Kd nosuch, the Origin header")]
    [InlineData("let f: In<bool>", "MissingOriginBinding_Kd In<bool>")]
    [InlineData("let f: Two<bool>{a: o}", "MissingOriginBinding_Kd Two<bool>{a: o}")]
    [InlineData("func g<Z is Holds<In<bool>{nosuch}>>(z: ref/Z) -> i32\n        return 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(x: ref/i32, w: In<bool>{x}, v: Two<bool>{b: x}) -> i32 => 0", "")]
    [InlineData("func g<Z is Holds<In<bool>{x}>>(z: ref/Z, x: ref/i32) -> i32\n        return 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32) -> Mid<bool>.Leaf<i32> => $abort(\"no\")", "")]
    [InlineData("func g(w: Mid<bool>.Leaf<i32>) -> i32\n        let z: Mid<bool>.Leaf<i32> = w@move\n        return 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Gr.Dot<i32>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Option<Mid<bool>.Leaf<i32>>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>{x}) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("let f: Mid<bool>.Leaf<i32>", "MissingOriginBinding_Kd Mid<bool>.Leaf<i32>")]
    [InlineData("func g(x: ref/i32, y: ref/i32, w: Plain.In) -> i32\n        x outlives y\n        return 0", "")]
    [InlineData("func g(x: ref/i32, y: ref/i32, w: Plain.In{c: x}) -> i32\n        x outlives y\n        return 0", "InvalidOriginBinding_Kd Plain.In{c: x}")]
    public void AnOpenSlotOfANameStaysOpen(string member, string records)
        => Assert.Equal(records, Unplaced("contract Holds<A>\n    func hold(self: ref/Self) -> i32\nstruct Outer<T> {origin o}\n    let r: ref{o}/T\n    struct In<U> {origin n}\n        let v: ref{n}/U\n" +
            "    struct Two<U> {origin a, origin b}\n        let v: ref{a}/U\n        let w: ref{b}/U\n    struct Mid<U> {origin m}\n        let v: ref{m}/U\n        public struct Leaf<V> {origin l}\n            let x: ref{l}/V\n" +
            "        public group Gr\n            public struct Dot<V> {origin d}\n                let x: ref{d}/V\n    struct Plain {origin p}\n        let v: ref{p}/i32\n        public struct In {origin n}\n            let x: ref{n}/i32\n    " + member));

    // SPEC 6.1.5, 9.7.2, 15.3.1, 23.1.2 (PLAN G3729): a name's Constraints are judged with its open slots, which have no region: those of a name in the
    // body of its own container, whose construction asks what is owed once the slot is filled, and those of a list that failed, whose record stands beside.
    [Theory]
    [InlineData("func mk(x: ref/i32) -> i32\n            let e = Own.One(x)\n            return 0", "")]
    [InlineData("func mk(x: ref/i32) -> i32\n            let e = Own.None\n            return 0", "")]
    [InlineData("func mk(x: ref/i32) -> i32\n            let e = In.init(x)\n            return 0", "")]
    [InlineData("func mk(x: ref/i32) -> ref{x}/i32 => In.init(x).q", "")]
    [InlineData("func mk(x: ref/i32) -> ref{w}/i32 => In.init(x).q", "UnprovenOriginRelation_Kd In.init(x).q")]
    [InlineData("func mk(x: ref/i32) -> i32\n            var n: i32 = 1\n            let e = In.init(n@ref)\n            let z = e.q@copy\n            n = 2\n            return 0", "")]
    [InlineData("func mk(x: ref/i32) -> i32\n            var n: i32 = 1\n            let e = In.init(n@ref)\n            n = 2\n            return e.q@copy", "ComparisonLoanConflict_Kd n = 2, borrow that created the loan, later use of the value retaining the conflicting loan")]
    [InlineData("func mk(x: ref/i32, y: ref{o}/i32) -> i32\n            let e = Own.Both(y, x)\n            return 0", "")]
    [InlineData("func mk(x: ref/i32, y: ref{o}/i32) -> i32\n            let e = Own.Both(x, y)\n            return 0", "UnprovenOriginRelation_Kd x")]
    [InlineData("func mk(x: ref/i32) -> ref{x}/i32\n            o outlives x\n            return Rel.init(x).q", "")]
    [InlineData("func mk(x: ref/i32) -> ref{x}/i32 => Rel.init(x).q", "UnprovenOriginRelation_Kd Rel.init(x).q")]
    [InlineData("func mk {origin c} (x: ref{c}/i32, t: ref/H{c}) -> ref{c}/i32 => Of.init(t, x).q", "")]
    [InlineData("func mk(x: ref/i32, t: ref/H) -> ref{x}/i32 => Of.init(t, x).q", "UnprovenConstraint_Kd Of.init(t, x), required by the called declaration, init")]
    [InlineData("func mk(w: Mk<M>{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(w: Mk<bool>{nosuch}) -> i32 => 0", "UnsatisfiedConstraint_Kd Mk<bool> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(x: ref/i32, w: Of<H{x}>{nosuch}) -> i32 => 0", "Unsupported_Kd Of<H{x}> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(x: ref/i32, w: Ow<ref{x}/i32>{nosuch}) -> i32 => 0", "UnprovenConstraint_Kd Ow<ref{x}/i32> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(w: Mid<M>.Leaf<M>) -> i32 => 0", "")]
    [InlineData("func mk(w: Mid<bool>.Leaf<M>) -> i32 => 0", "UnsatisfiedConstraint_Kd Mid<bool>")]
    public void AnOpenSlotUnderAConstraintStaysOpen(string member, string records)
        => Assert.Equal(records, Unplaced("contract L\n    associate View\ncontract Mark\nstruct M\n    Self is Mark\ncontract Holds<A>\n    func hold(self: ref/Self) -> i32\nstruct H {origin h}\n    Self is Holds<ref{h}/i32>\n    public let k: ref{h}/i32\n    public func hold(self: ref/Self) -> i32 => 0\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n" +
            "    public enum Own {origin w}\n        Self is L\n        associate L.View is Own{w}\n        None\n        One(ref{w}/i32)\n        Both(ref{o}/i32, ref{w}/i32)\n" +
            "    public struct Rel {origin w}\n        o outlives w\n        public let q: ref{w}/i32\n        public init(q: ref{w}/i32) => self.q = q\n" +
            "    public struct Of<T is Holds<ref{w}/i32>> {origin w}\n        public let q: ref{w}/i32\n        public init(t: ref/T, q: ref{w}/i32) => self.q = q\n" +
            "    public struct Mk<T is Mark> {origin a}\n        public let v: ref{a}/T\n    public struct Ow<T is Owned> {origin a}\n        public let v: ref{a}/i32\n" +
            "    public struct Mid<U is Mark> {origin m}\n        public let v: ref{m}/U\n        public struct Leaf<V is Mark> {origin l}\n            public let x: ref{l}/V\n" +
            "    public struct In {origin w}\n        Self is L\n        associate L.View is In{w}\n        public let q: ref{w}/i32\n        public init(q: ref{w}/i32) => self.q = q\n        public " + member));

    // SPEC 15.3.1 "Path segments", 9.7.1: a list on a segment is read as one on a last name: it fills the segment's slots or has its record there, and
    // the path stands. One that declares an Origin in an expression waits, one record at the segment, and what uses it rests on that.
    [Theory]
    [InlineData("func f(r: ref/i32, x: Outer{r}.In) => ()", "")]
    [InlineData("func f(r: ref/i32, x: Outer{r}.Own{r}) => ()", "")]
    [InlineData("func f(r: ref/i32, x: ref/Option<::Outer{r}.In>?) => ()", "")]
    [InlineData("func f(r: ref/i32) -> Option<Outer{r}.In> => .None", "")]
    [InlineData("func f(x: Outer{nosuch}.In) => ()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func f {origin k} (x: Outer{k}.In, y: ref{k}/i32) => ()", "")]
    [InlineData("func f(r: ref/i32, x: Outer{r, r}.In) => ()", "InvalidOriginBinding_Kd Outer{r, r}")]
    [InlineData("func f(r: ref/i32, x: Outer{o: r}.In) => ()", "InvalidOriginBinding_Kd Outer{o: r}")]
    [InlineData("func f(r: ref/i32, x: Outer.In) => x@Outer{r}.In", "TransferRequired_Kd x | UnprovenOriginRelation_Kd x")]
    [InlineData("struct S\n    Self is Outer{static}.K", "MissingContractImplementation_Kd Self is Outer{static}.K, ")]
    [InlineData("contract P: Outer{static}.K", "")]
    [InlineData("func f<T is Outer{r}.K>(t: ref/T, r: ref/i32)\n    return", "")]
    [InlineData("func f(r: ref/i32)\n    let z = Outer{r}.In.init()", "")]
    [InlineData("func f(r: ref/i32)\n    let z = Slot{r}.init(r)", "")]
    [InlineData("func f(r: ref/i32)\n    let z = Slot{nosuch}.init(r)", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func f(r: ref/i32)\n    let z = Slot{origin k}.init(r)", "InvalidOriginBinding_Kd k")]
    [InlineData("func f(r: ref/i32)\n    let z = Cursor<i32>{r}.init(r)", "")]
    [InlineData("func f(r: ref/i32)\n    let z = Cursor{r}.init(r)", "")]
    [InlineData("func f(r: ref/i32)\n    let z = Cursor<i32>{r}.nosuch(r)", "UnresolvedBinding_Kd Cursor<i32>{r}.nosuch")]
    [InlineData("func f(r: ref/i32)\n    let z = r{r}.item", "UnresolvedBinding_Kd r{r}.item")]
    [InlineData("func f(r: ref/i32) -> i32\n    if Slot{r}.one() == 1\n        return 1\n    return 0", "")]
    [InlineData("func f(r: ref/i32)\n    let z = \"\\(Slot{r}.one())\"", "")]
    public void ASegmentTakesBraces(string source, string records)
        => Assert.Equal(records, Unplaced(Containers + Segments + source));

    [Theory]
    [InlineData("alias A = Outer{static}.G", "")]
    [InlineData("alias Outer{static}.In", "")]
    [InlineData("alias A = Outer{static}.In", "")]
    public void AnAliasTakesBracesOnASegment(string alias, string records)
        => Assert.Equal(records, Unplaced(alias + "\n" + Containers + "struct Outer {origin o}\n    public group G\n        public func n() -> i32 => 0\n"));

    // SPEC 23.1.2: what stands beside the segment keeps its record; a missing member of the path is no question of its Origins.
    [Theory]
    [InlineData("func f(r: ref/i32, x: Outer{r}.In, y: Nosuch) => ()", "UnresolvedBinding_Kd Nosuch")]
    [InlineData("func f(r: ref/i32)\n    let z = Slot{r}.init(nosuch)", "UnresolvedBinding_Kd nosuch")]
    [InlineData("contract P: Outer.K{static}", "InvalidConstraint_Kd Outer.K{static}")]
    [InlineData("func f(r: ref/i32)\n    let z = Cursor{r}.nosuch(r)", "InvalidTypeFormation_Kd Cursor, ")] // No Type argument.
    public void AProblemBesideASegmentKeepsItsRecord(string source, string records)
        => Assert.Equal(records, Unplaced(Containers + Segments + source));

    // SPEC 8.12.1, F.6.2, 15.3.1: the segments before an effect item's Contract take Origins, wherever the selector writes them; a list that its
    // segment does not take has its record there, and the item rests on it. The item's own fault keeps its record.
    [Theory]
    [InlineData("Outer{static}.K", "Outer{static}.K", "")]
    [InlineData("Outer{static}.K", "Outer{nosuch}.K", "MissingOriginBinding_Kd nosuch")]
    [InlineData("Outer{static}.K", "(Outer{static}.K)", "")]
    [InlineData("Outer{static}.K", "(::Outer{static}.K)", "")]
    [InlineData("Outer{static}.K", "Outer{r s}.K", "MissingOriginBinding_Kd r | ExpectedSyntax_Kd s")]
    [InlineData("Outer{static}.K", "(::Outer{r s}.K)", "MissingOriginBinding_Kd r | ExpectedSyntax_Kd s")]
    [InlineData("Outer{static}.K", "Outer{static}.K{static}", "InvalidEffectBound_Kd effect Outer{static}.K{static}.take confined, the Contract K")]
    [InlineData("Outer{static}.K", "Outer{static}.K<i32>", "InvalidEffectBound_Kd effect Outer{static}.K<i32>.take confined, the Contract K")]
    [InlineData("Plain.K", "Plain{static}.K", "InvalidOriginBinding_Kd Plain{static}")]
    [InlineData("Plain.K", "(::Plain{static}.K)", "InvalidOriginBinding_Kd Plain{static}")]
    [InlineData("Plain.K", "(::Plain{nosuch}.K)", "InvalidOriginBinding_Kd Plain{nosuch} | MissingOriginBinding_Kd nosuch")]
    public void AnEffectSelectorsSegmentTakesBraces(string parent, string selector, string records)
    {
        const string plain = "struct Plain\n    public contract K\n        func take(self: ref/Self) -> i32\n";
        var source = Containers + Segments + plain + $"contract P: {parent}\n    effect {selector}.take confined";
        Assert.Equal(records, Unplaced(source));
    }

    // SPEC 23.1.2: the names of a malformed list are known too, and a problem beside a refused list keeps its record.
    [Theory]
    [InlineData("func f(x: ref{origin a, b}/i32) -> ref{a}/i32 => x", "DuplicateBorrowOrigin_Kd b | MissingOriginBinding_Kd b")]
    [InlineData("func f(y: ref{a}/i32, x: owner{origin a}/i32) -> i32 => 0", "BorrowOriginSemantics_Kd {origin a}")]
    [InlineData("func f(y: ref{a}/i32, x: Slice<i32>{origin a b}) -> i32 => 0", "ExpectedSyntax_Kd b")]
    [InlineData("func f {origin a} (a: ref/i32, x: ref{a}/i32) -> ref{a}/i32 => x", "DuplicateBinding_Kd a, first declaration")]
    [InlineData("func f(x: ref/i32, y: ref{b}/i32) -> ref{x}/i32 => x", "MissingOriginBinding_Kd b")]
    public void AProblemBesideRefusedBracesKeepsItsRecord(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC F.5, 23.1.2: a group whose braces are refused completes no slot of its inner Type, and the parser's record is the one record.
    [Theory]
    [InlineData("func f(x: ref/i32, v: (Pair{a: x}){b: x}) -> i32 => 0")]
    [InlineData("func f(x: ref/i32, v: ref/(Pair{a: x}){b: x}) -> i32 => 0")]
    [InlineData("func f(x: ref/i32, v: (Pair){b: x}) -> i32 => 0")]
    [InlineData("func f(x: ref/i32, v: ((Pair{a: x}){b: x}) -> i32) -> i32 => 0")]
    [InlineData("struct Fs {origin x}\n    public let v: (Pair{a: x}){b: x}")]
    [InlineData("enum En {origin x}\n    A((Pair{a: x}){b: x})")]
    public void RefusedBracesCompleteNoSlot(string source)
        => Assert.Equal("OriginBracesTarget_Kd", Codes("struct Pair {origin a, origin b}\n    Self is Copy\n" + source));

    // SPEC 8.12.1, 15.3.1: a Contract has no slots, so an effect item's selector writes no Origins; a Type argument's list is read as any other.
    [Theory]
    [InlineData("Source{nosuch}", "InvalidEffectBound_Kd")]
    [InlineData("Source{a, b}", "InvalidEffectBound_Kd")]
    [InlineData("Source{origin a}", "InvalidEffectBound_Kd")]
    [InlineData("Source{x: a}", "InvalidEffectBound_Kd")]
    [InlineData("P<i32>{k}", "InvalidEffectBound_Kd")]
    [InlineData("P<Slice<i32>{origin a}>", "InvalidOriginBinding_Kd")]
    public void AnEffectSelectorTakesNoBraces(string selector, string code)
    {
        const string contracts = "contract Source\n    func take(self: ref/Self) -> i32\ncontract P<T>\n    func give(self: ref/Self, v: T) -> i32\n";
        var generic = selector.StartsWith('P');
        var parent = !generic ? "Source" : selector.Contains("Slice", StringComparison.Ordinal) ? "P<Slice<i32>{static}>" : "P<i32>";
        var records = DiagnosticCorpus.LocatedRecords(contracts + $"contract G: {parent}\n    effect ({selector}).{(generic ? "give" : "take")} confined\npublic func main() => ()\n");
        Assert.Equal(code, Assert.Single(records).Split(' ')[0]);
    }

    // The Type `Outer` with nested Types and `member` at one of its three places, or after it.
    private static string Inner(string place, string member)
        => (place == "\n" ? Inherited + member : Inherited.Replace(place, member, StringComparison.Ordinal)).Replace("        OWN\n", string.Empty, StringComparison.Ordinal)
            .Replace("        TWO\n", string.Empty, StringComparison.Ordinal).Replace("    OUTER\n", string.Empty, StringComparison.Ordinal);

    // A place's line and column, and the first line of its text.
    private static string Place(string source, SourceSpan? span)
        => new string(source.AsSpan(0, span!.Value.Start)) is var before ? $"{before.Count('\n') + 1}:{before.Length - before.LastIndexOf('\n')} {source.Substring(span.Value.Start, span.Value.Length).Split('\n')[0]}" : string.Empty;

    private static string Records(string source) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n"));

    // The records of declarations over the Contracts and Types of Constrained, or of `types`, by code, line and column.
    private static string Placed(string source, string types = Constrained)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\n" + types + "public func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2))));

    private static string Codes(string source)
        => string.Join(' ', DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ')[0]).Order(StringComparer.Ordinal));

    // The records in source order, by their code and source text.
    private static string Unplaced(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ', 3)).Select(static x => $"{x[0]} {x[2]}"));

    // A program's signatures that name an Origin or a Type, each with its Origins in order and its Types, and its records by code. Each Origin's place
    // shows its name.
    private static string Formed(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var signatures = new List<string>();
        foreach (var node in KotoTree.Walk(c.Kotonoha.RootKoto))
        {
            (IReadOnlyList<string> origins, IEnumerable<Koto?> types) = node switch
            {
                FunctionKoto function => (function.Origins, function.Parameters.Select(static x => (Koto?)x.Type).Append(function.ReturnType)),
                PropertyAccessorKoto accessor => (accessor.Origins, [accessor.ReceiverType, accessor.ValueType, accessor.ResultType]),
                _ => ([], []),
            };
            Assert.All(node is FunctionKoto ? node.SymbolOf()?.Schema?.Origins ?? [] : [], x => Assert.Equal(x.Name, source.Substring(x.Span.Start, x.Span.Length)));
            signatures.Add($"{string.Join(' ', origins)}: {string.Join(", ", types.Select(x => x?.TypeOf() is { } type ? c.Binding.HoverTypeName(type) : "none"))}");
        }

        return string.Join("\n", signatures.Where(static x => x is not (": " or ": none")).Append(Codes(source)));
    }

    private static string Signature(string source)
    {
        var c = MinimalEmissionTest.Analyze(OneSlot + source);
        Assert.True(c.Binding.Result.IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        return string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType!).Select(x => c.Binding.HoverTypeName(x.TypeOf()!)));
    }
}
