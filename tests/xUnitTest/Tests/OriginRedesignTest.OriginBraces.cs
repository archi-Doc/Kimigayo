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
    private const string Constrained = "contract Src\n    associate Item\ncontract Marker\ncontract Shown\ncontract K<X>\nstruct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Pair {origin a, origin b}\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\nstruct Box<X>\n    public let n: i32\n    public init(n: i32) => self.n = n\n";
    private const string Copied = "struct Cur {origin at}\n    Self is Copy\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Pair {origin a, origin b}\n    Self is Copy\n    public let left: ref{a}/i32\n    public let right: ref{b}/i32\n    public init(left: ref{a}/i32, right: ref{b}/i32)\n        self.left = left\n        self.right = right\nstruct Kept {origin s}\n    Self is Copy\n    origin s outlives static\n    public let p: Option<ref{s}/i32>\n    public init(p: Option<ref{s}/i32>) => self.p = p\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc size(c: Cur, v: ref/i32) -> i32 => v@follow\n";
    private const string Lowered = "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nstruct Con {origin at}\n    public let put: (ref{at}/i32) -> i32\n    public init(put: (ref{at}/i32) -> i32) => self.put = put@move\nstruct Inv {origin at}\n    public let both: (ref{at}/i32) -> ref{at}/i32\n    public init(both: (ref{at}/i32) -> ref{at}/i32) => self.both = both@move\nfunc invS() -> Inv{static} => Inv.init(func [] (z: ref{static}/i32) -> ref{static}/i32 => z)\nfunc invOf(q: ref/i32) -> Inv{q} => Inv.init(func [] (z) => z)\nfunc putS(c: Cur{static}) -> i32 => 0\nfunc bothS(c: Inv{static}) -> i32 => 0\nfunc pass<T>(t: T) -> T => t@move\n" +
        "contract Src\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nstruct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> i32 => 1\n";

    private const string Asked = "func owns<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc same<T>(t: T) -> i32\n    T is Option<(ref{static}/i32, ref{static}/i32)>\n    return 0\n" +
        "func cb<F>(f: F) -> i32\n    F is Callable<(ref/i32) -> (ref{static}/i32, ref{static}/i32)>\n    return 0\nfunc fit(x: Option<(ref{static}/i32, ref{static}/i32)>) -> i32 => 0\n";

    private const string AboveStatic = "struct R {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n" +
        "struct H<T>\n    Self is Src\n    public var v: Option<T>\n    public init() => self.v = .None\n    public func read(self: ref/Self) -> i32 => 1\n" +
        "struct Q {origin s}\n    origin s outlives static\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
        "struct E {origin s}\n    origin s == static\n    public let v: ref{s}/i32\nstruct Pair {origin a, origin b}\n    origin a == b\n    public let l: ref{a}/i32\n    public let r: ref{b}/i32\n";

    private const string Segments = "struct Outer {origin o}\n    public contract K\n        func take(self: ref/Self) -> i32\nstruct Slot {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func one() -> i32 => 1\nstruct Cursor<T> {origin at}\n    public let v: ref{at}/T\n    public init(v: ref{at}/T) => self.v = v\n";
    private const string OneSlot = "struct S {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";
    private const string InvariantAsked = "struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref{origin r}/i32) -> Inv<ref{r}/i32> => Inv.init()\n" +
        "func run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Inv<ref{h}/i32>>\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    var s = a\n";

    // SPEC 15.3.1: a reference in braces is the Origin that it names, at a borrow, in a raw target, on a Type and under a binder: the Types of `f`.
    [Theory]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32 => x", "ref{x}/i32, ref{x}/i32")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "ref{a}/i32, ref{a}/i32, ref{a}/i32")]
    [InlineData("func f(a: ref/i32, p: raw/ref{a}/i32) -> raw/ref{a}/i32 => p", "ref{a}/i32, raw/ref{a}/i32, raw/ref{a}/i32")]
    [InlineData("func f(x: ref/i32, v: Slice<i32>{x}) -> Slice<i32>{x} => v", "ref{x}/i32, Kimi.Slice<i32>{x}, Kimi.Slice<i32>{x}")]
    [InlineData("func f(x: ref/i32, y: ref/i32, v: Slice<i32>{x and y}) -> Slice<i32>{x and y} => v", "ref{x}/i32, ref{y}/i32, Kimi.Slice<i32>{x and y}, Kimi.Slice<i32>{x and y}")]
    [InlineData("func f(v: S{static}) -> ref{static}/i32 => v.v", "S{static}, ref{static}/i32")]
    [InlineData("func f(v: S) -> ref{v.s}/i32 => v.v", "S{v.s}, ref{v.s}/i32")]
    [InlineData("func pick<T>(a: ref{origin x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32) -> ref{x}/i32\n    let y: ref{x}/i32 = a\n    return y\nfunc f() -> i32 => 0", "i32")]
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
    [InlineData("() -> i32 => Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("() -> i32\n            return Box.size<ref{nosuch}/i32>()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("(self: ref{origin a}/Self) -> i32 => Box.size<ref{a}/i32>()", "")]
    public void AnAccessorsBodyIntroducesNothing(string getter, string records)
        => Assert.Equal(records, Unplaced(Box + "    public computed n: i32\n        get" + getter + "\n    public func size<T>() -> i32 => 0"));

    // SPEC 15.3.4, 11.4: the name that an accessor introduces is none of its Property's Type, which stands beside the accessor; the receiver is
    // visible there, and a name of a match arm in the arm's body.
    [Theory]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref{a}/i32\n        get(self: ref{origin a}/Self) -> ref{a}/i32 => self.item@ref", "MissingOriginBinding_Kd a")]
    [InlineData("contract K\n    property p: ref{a}/i32\n        get(self: ref{origin a}/Self) -> ref{a}/i32", "MissingOriginBinding_Kd a")]
    [InlineData("struct Q\n    let item: i32 = 1\n    public computed view: ref{self}/i32\n        get() -> ref{self}/i32 => self.item@ref\nfunc f(b: ref/Q) -> i32 => b.view@follow", "")]
    [InlineData("func f(o: Option<ref{origin s}/i32>) -> i32\n    match o\n        .Some(let p)\n            let z: ref{p}/i32 = p\n            return z@follow\n        .None => return 0", "")]
    [InlineData("func f(o: Option<ref{origin s}/i32>) -> i32\n    match o\n        .Some(let p)\n            func inner(y: ref{p}/i32) -> i32 => y@follow\n            return inner(p)\n        .None => return 0", "")]
    public void ANameIsVisibleInItsDeclarationAlone(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4: a signature declares its Origins with `origin a` and names them with `a`. For each signature with a Type: its Origins in order, each at
    // its place, and its Types; then the program's records.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32) -> ref{a}/i32 => x", "a: ref{a}/i32, ref{a}/i32\n")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref/i32) -> ref{a}/i32 => y", "a: ref{a}/i32, ref{y}/i32, ref{a}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref{a}/i32, y: ref{origin a}/i32) -> ref{a}/i32 => x", "a: ref{a}/i32, ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref{origin a}/Self) -> ref{a}/i32 => self.v@ref", ": i32, none\na: ref{a}/Box, ref{a}/i32\n")]
    [InlineData("func inner(x: ref{origin a}/ref{origin b}/i32) -> ref{b}/i32 => x@follow", "a b: ref{a}/ref{b}/i32, ref{b}/i32\n")]
    [InlineData("func outer(x: ref{origin a}/ref{origin b}/i32) -> ref{b}/ref{b}/i32 => x", "a b: ref{a}/ref{b}/i32, ref{b}/ref{b}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(c: Cursor{origin k}) -> ref{k}/i32 => c.item", ": ref{at}/i32, none\nk: Cursor{k}, ref{k}/i32\n")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(c: Cursor{origin k}, r: ref/i32) -> ref{k}/i32 => r", ": ref{at}/i32, none\nk: Cursor{k}, ref{r}/i32, ref{k}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f(x: Option<ref{origin a}/i32>) -> Option<ref{a}/i32> => x", "a: Kimi.Option<ref{a}/i32>, Kimi.Option<ref{a}/i32>\n")]
    [InlineData("func f(x: (ref{origin a}/i32, [2 of ref{a}/i32])) -> ref{a}/i32 => x.0", "a: (ref{a}/i32, [2 of ref{a}/i32]), ref{a}/i32\n")]
    [InlineData("func f<s/T>(x: s{origin a}/T) -> s{a}/T\n    s is owner or ref\n    return x@move", "a: s{a}/T, s{a}/T\n")]
    [InlineData("func f(cb: (ref{origin a}/i32) -> i32, v: ref{a}/i32) -> i32 => cb(v)", "a: (ref{a}/i32,) -> i32, ref{a}/i32, i32\n")]
    [InlineData("func f(cb: (ref{origin a}/i32) -> i32, v: ref{a}/i32, w: ref/i32) -> i32 => cb(w)", "a: (ref{a}/i32,) -> i32, ref{a}/i32, ref{w}/i32, i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f(make: () -> ref{origin a}/i32) -> ref{a}/i32 => make()", "a: () -> ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Keep {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{origin b}/i32)\n        origin b outlives at\n        self.item = item", "b: ref{b}/i32, none\n")]
    [InlineData("contract Lender\n    func lend(self: ref{origin a}/Self, other: ref/i32) -> ref{a}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self, other: ref/i32) -> ref{self}/i32 => self.v@ref", "a: ref{a}/Self, ref{other}/i32, ref{a}/i32\n: i32, none\n: ref{self}/Box, ref{other}/i32, ref{self}/i32\n")]
    [InlineData("contract Lender\n    func lend(self: ref{origin a}/Self, other: ref/i32) -> ref{a}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref/Self, other: ref/i32) -> ref{other}/i32 => other", "a: ref{a}/Self, ref{other}/i32, ref{a}/i32\n: i32, none\n: ref{self}/Box, ref{other}/i32, ref{other}/i32\nIncompatibleContractImplementation_Kd")]
    [InlineData("contract Lender\n    func lend(self: ref{origin a}/Self, other: ref/i32) -> ref{a}/i32\nstruct Box\n    Self is Lender\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func lend(self: ref{origin q}/Self, other: ref{origin a}/i32) -> ref{q}/i32 => self.v@ref\nfunc through<T>(x: ref/T, y: ref/i32) -> ref{x}/i32\n    T is Lender\n    return x.lend(y)", "a: ref{a}/Self, ref{other}/i32, ref{a}/i32\n: i32, none\nq a: ref{q}/Box, ref{a}/i32, ref{q}/i32\n: ref{x}/T, ref{y}/i32, ref{x}/i32\n")]
    [InlineData("struct Box<T>\n    let item: T\n    public init(item: T) => self.item = item@move\n    public computed view: ref{self}/T\n        get(self: ref{origin a}/Self) -> ref{a}/T => self.item@ref", ": T, none\na: ref{a}/Box<T>, none, ref{a}/T\n")]
    [InlineData("contract View\n    property item: ref{self}/i32\n        get(self: ref{origin a}/Self) -> ref{a}/i32\nstruct Box\n    Self is View\n    let v: i32\n    public init(v: i32) => self.v = v\n    public computed item: ref/i32\n        get() -> ref/i32 => self.v@ref", "a: ref{a}/Self, none, ref{a}/i32\n: i32, none\n: none, none, ref{self}/i32\n")]
    [InlineData("struct Box\n    var v: i32\n    public init(v: i32) => self.v = v\n    public computed n: i32\n        get() -> i32 => self.v\n        set(value: i32) -> () => self.v = value\n    public computed r: ref/i32\n        get() -> ref/i32 => self.v@ref\n        set(value: ref{origin w}/i32) -> () => self.v = value@follow", ": i32, none\n: none, none, i32\n: none, i32, ()\n: none, none, ref{self}/i32\nw: none, ref{w}/i32, ()\n")]
    [InlineData("func longer(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    origin a outlives b\n    return x", "a b: ref{a}/i32, ref{b}/i32, ref{b}/i32\n")]
    [InlineData("func longer(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32 => x", "a b: ref{a}/i32, ref{b}/i32, ref{b}/i32\nUnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref{origin a}/i32) -> ref{a}/i32\n    let z: ref{a}/i32 = x\n    return z", "a: ref{a}/i32, ref{a}/i32\n")]
    [InlineData("func f(x: ref{origin a}/i32) -> ref{a}/i32\n    func inner(y: ref{a}/i32) -> ref{a}/i32 => y\n    return inner(x)", "a: ref{a}/i32, ref{a}/i32\n: ref{a}/i32, ref{a}/i32\n")]
    [InlineData("open struct Base\n    public let v: i32\n    public init(v: i32) => self.v = v\n    public virtual func at(self: objref{origin a}/Self) -> ref{a}/i32 => self.v@ref\nstruct Derived : Base\n    public init(v: i32) : base(v) => ()\n    override func at(self: objref/Self) -> ref/i32 => self.v@ref", ": i32, none\na: objref{a}/Base, ref{a}/i32\n: i32, none\n: objref{a}/Derived, ref{a}/i32\n")]
    [InlineData("func f(cb: (ref{origin a}/i32) -> i32, v: Option<ref{a}/i32>) -> i32 => 0\nfunc count(x: ref/i32) -> i32 => x@follow\nfunc run() -> i32 => f(count, .None)", "a: (ref{a}/i32,) -> i32, Kimi.Option<ref{a}/i32>, i32\n: ref{x}/i32, i32\n: i32\n")]
    [InlineData("func f<T>(x: ref{origin k}/i32, y: T) -> i32\n    T is ref{k}/i32\n    return 0", "k: ref{k}/i32, T, i32\n")]
    public void ASignatureDeclaresItsOrigins(string source, string formed) => Assert.Equal(formed, Formed(source));

    // SPEC 15.3.4: references may precede a declaration, so the names' order, that of the declarations, decides nothing.
    [Theory]
    [InlineData("func f(x: ref{a and b}/i32, y: ref{origin b}/i32, z: ref{origin a}/i32) -> ref{a and b}/i32 => x\nfunc g(p: ref/i32, q: ref/i32) -> ref{p and q}/i32 => f(p, p, q)", "")]
    [InlineData("func f(x: ref{a and b}/i32, y: ref{origin b}/i32, z: ref{origin a}/i32) -> ref{a and b}/i32 => x\nfunc h(p: ref/i32, q: ref/i32) -> ref{p}/i32 => f(p, p, q)", "UnprovenOriginRelation_Kd")]
    public void TheOrderOfTheNamesDecidesNothing(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4, Nested signatures: a declaration in a Function Type is the signature's, one fixed Origin for every call, also where no other place names it.
    [Theory]
    [InlineData("func f(cb: (ref{origin a}/i32) -> i32) -> i32 => 0\nfunc count(x: ref/i32) -> i32 => x@follow\nfunc run() -> i32 => f(count)", "")]
    [InlineData("func f(cb: (ref{origin a}/i32) -> i32, w: ref/i32) -> i32 => cb(w)", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(cb: (Cursor{origin k}) -> i32) -> i32 => 0\nfunc count(x: Cursor) -> i32 => 0\nfunc run() -> i32 => f(count)\nstruct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item", "")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(cb: (Cursor{origin k}) -> i32, w: ref/i32) -> i32 => cb(Cursor.init(w))", "UnprovenOriginRelation_Kd")]
    [InlineData("func link(sink: (ref{origin a}/i32) -> i32, src: () -> ref{a}/i32) -> i32 => sink(src())\nfunc f(sink: (ref{origin p}/i32) -> i32, src: () -> ref{origin q}/i32) -> i32\n    origin q outlives p\n    return link(sink@move, src@move)", "")]
    [InlineData("func link(sink: (ref{origin a}/i32) -> i32, src: () -> ref{a}/i32) -> i32 => sink(src())\nfunc f(sink: (ref{origin p}/i32) -> i32, src: () -> ref{origin q}/i32) -> i32 => link(sink@move, src@move)", "UnprovenOriginContract_Kd")]
    public void ADeclarationInAFunctionTypeIsTheSignatures(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4, 23.1.2: a signature declares each name once. Every further declaration is one record that names the first, which references bind to.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:44 a, first declaration")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32, z: ref{origin a}/i32) -> ref{a}/i32 => x", "DuplicateBinding_Kd 1:44 a, first declaration | DuplicateBinding_Kd 1:66 a, first declaration")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32, z: ref{nosuch}/i32) -> i32\n    let w: i32 = true\n    return w", "DuplicateBinding_Kd 1:44 a, first declaration | MissingOriginBinding_Kd 1:59 nosuch | TypeMismatch_Kd 2:18 true")]
    public void ARepeatedDeclarationIsOneRecord(string source, string records) => Assert.Equal(records, Records(source));

    // SPEC 15.3.4, 7.2.3, 23.1.2: a declared Origin hides no visible Origin, parameter or local. The Name is one record that relates what it would hide,
    // and references to it rest.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32) -> i32\n    func inner(y: ref{origin a}/i32) -> i32 => 0\n    return inner(x)", "2:30 a", "1:22 a")]
    [InlineData("func f(a: ref/i32, x: ref{origin a}/i32) -> i32 => 0", "1:34 a", "1:8 a")]
    [InlineData("func f(a: ref/i32, x: ref{origin a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "1:34 a", "1:8 a")]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public func f(self: ref/Self, x: ref{origin self}/i32) -> i32 => 0", "4:49 self", "4:19 self")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func f(self: ref/Self, x: ref{origin a}/i32) -> i32 => 0", "4:49 a", "1:18 a")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func f(self: ref/Self, x: ref{origin a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "4:49 a", "1:18 a")]
    [InlineData("func f() -> i32\n    let a: i32 = 1\n    func inner(x: ref{origin a}/i32) -> i32 => 0\n    return inner(a@ref)", "3:30 a", "2:5 let a: i32 = 1")]
    [InlineData("func f(a: ref/i32, k: i32 = label w: do\n    func g(y: ref{origin z}/i32) -> i32 => 0\n    exit to w g(a)\n, z: ref/i32) -> i32 => k", "2:26 z", "4:3 z")]
    [InlineData("struct S {origin a}\n    let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public computed n: i32\n        get(self: ref{origin a}/Self) -> i32 => 0", "5:30 a", "1:18 a")]
    [InlineData("func f(x: ref{origin x}/i32) -> i32 => 0", "1:22 x", "1:8 x")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Inner\n        public func f(self: ref/Self, x: ref{origin o}/i32) -> i32 => 0", "5:53 o", "1:22 o")]
    [InlineData("func f(a: ref/i32) -> i32\n    func inner(x: ref{origin a}/i32) -> i32 => 0\n    return inner(a)", "2:30 a", "1:8 a")]
    [InlineData("func f(x: ref/i32) -> i32\n    let g = func [x] () -> i32\n        func inner(y: ref{origin x}/i32) -> i32 => y@follow\n        return inner(x)\n    return g()", "3:34 x", "1:8 x")]
    [InlineData("func f(o: Option<ref{origin s}/i32>) -> i32\n    match o\n        .Some(let p)\n            func inner(x: ref{origin p}/i32) -> i32 => 0\n            return inner(p)\n        .None => return 0", "4:38 p", "3:15 let p")]
    [InlineData("struct H<T> {origin h}\n    T is ref{origin j}/i32\n    public let w: ref{h}/i32\n    public func m(self: ref/Self, x: ref{origin j}/i32) -> i32 => 0", "4:49 j", "2:21 j")]
    [InlineData("struct S\n    public var r: i32\n        set(self: uniq{origin storage}/Self, value: i32) -> () => storage = value\n    public init(r: i32) => self.r = r", "3:31 storage", "2:12 var r: i32")]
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
    [InlineData("func o(p: ref/i32) -> ref{p}/i32\n    let r = p\n    func h(v: ref{r}/i32) -> ref{p}/i32\n        origin r outlives p\n        return v\n    return h(r)" + Main, "3:19 r <- 2:9 r | 4:16 r <- 2:9 r", "local")]
    [InlineData("func o() -> i32\n    let near: i32 = 3\n    let r = near@ref\n    func run<F>(f: ref/F) -> i32\n        F is Callable<() -> ref{r}/i32>\n        return f()@follow\n    let g = func [r] () => r\n    return run(g@ref)" + Main, "5:33 r <- 3:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func h(v: Option<ref{origin a}/i32> = Option<ref{r}/i32>.None) -> i32\n        return match v\n            .Some(let w) => w@follow\n            .None => 0\n    return h()" + Main, "3:54 r <- 2:9 r", "local")]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32) -> i32\n    let r = p\n    func h() -> i32\n        let z: Option<ref{r}/i32> = .None\n        return match z\n            .Some(let w) => w@follow\n            .None => 0\n    return h()" + Main, "8:27 r <- 6:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func h(v: ref{origin a}/i32, cb: (ref{a and r}/i32) -> i32) -> i32 => 0\n    return 0" + Main, "3:49 r <- 2:9 r", "local")]
    [InlineData("func o(xs: Slice<i32>) -> i32\n    var n = 0\n    for x in xs\n        func h(v: ref{x}/i32) -> i32 => v@follow\n        n += h(x)\n    return n" + Main, "4:23 x <- 3:9 x", "local")]
    [InlineData("func o(x: Option<ref{origin q}/i32>) -> i32\n    match x\n        .Some(let v)\n            func h(w: ref{v}/i32) -> i32 => w@follow\n            return h(v)\n        .None => return 0" + Main, "4:27 v <- 3:15 let v", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    func a(x: ref/i32) -> i32\n        let s = x\n        func b(v: ref{r}/i32, w: ref{s}/i32) -> i32 => v@follow + w@follow\n        return b(r2(), s)\n    func r2() -> ref{static}/i32 => $abort(\"x\")\n    return a(r)" + Main, "5:23 r <- 2:9 r | 5:38 s <- 4:13 s", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let r = p\n    let f = func () -> i32\n        func h(w: ref{r}/i32) -> i32 => w@follow\n        return h(r)\n    return f()" + Main, "4:23 r <- 2:9 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    func g(y: ref/i32) -> i32\n        let p = y\n        func h(v: ref{p}/i32) -> i32 => v@follow\n        return h(p)\n    return g(p)" + Main, "4:23 p <- 3:13 p", "local")]
    [InlineData("let n: i32 = 4\nlet r = n@ref\nfunc h(v: ref{r}/i32) -> i32 => v@follow\nConsole.writeLine(\"\\(h(r))\")\n", "3:15 r <- 2:5 r", "local")]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func [] (x: ref/i32) -> i32\n        func h(w: ref{x}/i32) -> i32 => w@follow\n        return h(x)\n    return f(p)" + Main, "3:23 x <- 2:22 x", "Closure")]
    [InlineData("func o(p: ref/i32) -> i32\n    let f = func [p@ref] () -> i32\n        func g(y: ref/i32) -> i32\n            func h(w: ref{p}/i32) -> i32\n                let z: Option<ref{p}/i32> = .None\n                return 0\n            return 0\n        return 0\n    return f()" + Main, "4:27 p <- 2:19 p@ref | 5:35 p <- 2:19 p@ref", "Closure")]
    [InlineData("func run<F>(f: F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(1)\nfunc o(p: ref/i32) -> i32\n    return run(func [p@ref] (x)\n        func h(w: ref{p}/i32) -> i32 => w@follow\n        return x\n    )" + Main, "6:23 p <- 5:22 p@ref", "Closure")]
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
    [InlineData("func o(p: ref/i32, q: ref{origin a}/i32) -> i32\n    func g(y: ref/i32, z: ref{origin b}/i32) -> i32\n        let f = func [] () -> i32\n            func h(u: ref{p}/i32, v: ref{a}/i32, w: ref{y}/i32, x: ref{b}/i32) -> i32 => 0\n            return 0\n        return f()\n    return g(p, q)" + Main)]
    [InlineData("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\nfunc o(p: ref/i32) -> i32\n    func h(v: ref/i32) -> i32\n        let r = v\n        let c: Cur{origin k} = Cur.init(v)\n        let z: Option<ref{r}/i32> = .None\n        let y: Option<ref{k}/i32> = .None\n        let f = func [] (w: Option<ref{r}/i32>, t: Option<ref{k}/i32>) -> i32 => 0\n        return f(z, y)\n    return h(p)" + Main)]
    [InlineData("func o(r: ref/i32) -> i32\n    func g(y: ref/i32) -> i32\n        func h(v: ref{r}/i32) -> ref{r}/i32 => v\n        let r = y\n        return r@follow\n    return g(r)" + Main)]
    public void ANamedFunctionNamesTheOriginsOfTheFunctionsAroundIt(string source) => Assert.Empty(DiagnosticCorpus.LocatedRecords(source));

    // SPEC 15.3.4, 23.1.2: a local and a declared Origin of one Name around the function are outer names, in its header and its body alike, whether or
    // not the later of the two may have the Name (a declared Origin may not: its own record).
    [Theory]
    [InlineData("func o(p: ref/i32) -> i32\n    let k = p\n    let c: ref{origin k}/i32 = p\n    func h(w: ref{k}/i32) -> i32\n        let z: ref{k}/i32 = w\n        return 0\n    return 0" + Main, "DuplicateBinding_Kd 3:23 | InvalidOriginBinding_Kd 4:19 | InvalidOriginBinding_Kd 5:20")]
    [InlineData("func o(p: ref/i32) -> i32\n    let c: ref{origin k}/i32 = p\n    let k = p\n    func h(w: ref{k}/i32) -> i32\n        let z: ref{k}/i32 = w\n        return 0\n    return 0" + Main, "InvalidOriginBinding_Kd 4:19 | InvalidOriginBinding_Kd 5:20")]
    public void ANameInConflictAroundANamedFunctionIsAnOuterName(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    // SPEC 15.3.2, 23.1.2: a refused Name leaves the slot an Origin that is not known, not the Type without the slot. What reads the slot rests on the
    // refusal, in every place and order, and a slot that the Type does not have keeps its whole record.
    [Theory]
    [InlineData("func f(k: i32, c: Cur{origin k}) -> ref{c.at}/i32 => c.item", "DuplicateBinding_Kd 1:30")]
    [InlineData("func f(k: i32, c: Cur{origin k}) -> ref{c.nosuch}/i32 => c.item", "DuplicateBinding_Kd 1:30 | InvalidOriginBinding_Kd 1:43")]
    [InlineData("func f(d: ref{c.nosuch}/i32, e: ref{c.at}/i32, k: i32, c: Cur{origin k}) -> i32 => 0", "InvalidOriginBinding_Kd 1:17 | DuplicateBinding_Kd 1:70")]
    [InlineData("func f(x: ref{origin k}/i32, c: Cur{origin k}, d: ref{c.nosuch}/i32, e: ref{c.at}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:44 | InvalidOriginBinding_Kd 1:57")]
    [InlineData("func f() -> i32\n    let k: i32 = 1\n    func g(c: Cur{origin k}, d: ref{c.nosuch}/i32, e: ref{c.at}/i32) -> i32 => 0\n    return k", "DuplicateBinding_Kd 3:26 | InvalidOriginBinding_Kd 3:39")]
    [InlineData("func f(k: i32, p: Pair{a: origin k, b: origin m}, d: ref{p.nosuch}/i32, e: ref{p.a and p.b}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:34 | InvalidOriginBinding_Kd 1:60")]
    [InlineData("func f(k: i32, c: ref/Cur{origin k}, d: ref{c.nosuch}/i32, e: ref{c.at and c}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:34 | InvalidOriginBinding_Kd 1:47")]
    [InlineData("func f(k: i32, c: ref{origin k}/Cur, d: ref{c.nosuch}/i32, e: ref{c.at and c}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:30 | InvalidOriginBinding_Kd 1:47")]
    [InlineData("func f(k: i32, c: Slice<i32>{origin k}, d: ref{c.nosuch}/i32, e: ref{c.source}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:37 | InvalidOriginBinding_Kd 1:50")]
    [InlineData("func f(k: i32, c: Cur{origin k}, d: Option<Cur{c.at}>, e: Option<Cur{c.nosuch}>) -> i32 => 0", "DuplicateBinding_Kd 1:30 | InvalidOriginBinding_Kd 1:72")]
    [InlineData("func f(k: i32, c: Cur{origin k}, d: ref/i32) -> i32\n    origin c.nosuch outlives d\n    origin c.at outlives d\n    return 0", "DuplicateBinding_Kd 1:30 | InvalidOriginBinding_Kd 2:14")]
    [InlineData("func f<F, G>(k: i32, c: Cur{origin k}, g: F, h: G) -> i32\n    F is Callable<(i32) -> ref{c.at}/i32>\n    G is Callable<(i32) -> ref{c.nosuch}/i32>\n    return 0", "DuplicateBinding_Kd 1:36 | InvalidOriginBinding_Kd 3:34")]
    [InlineData("func f(k: i32, c: Cur{origin k}) -> i32\n    let d: Option<ref{c.nosuch}/i32> = .None\n    let e: Option<ref{c.at}/i32> = .None\n    let g = func [] (x: ref{c.nosuch}/i32) -> i32 => 0\n    return 0", "DuplicateBinding_Kd 1:30 | InvalidOriginBinding_Kd 2:25 | InvalidOriginBinding_Kd 4:31")]
    [InlineData("func f(r: ref/i32, k: i32) -> i32\n    let t: Cur{origin k} = Cur.init(r)\n        origin t.nosuch outlives r\n        origin t.at outlives r\n    let d: Option<ref{t.nosuch}/i32> = .None\n    let e: Option<ref{t.at}/i32> = .None\n    return 0", "DuplicateBinding_Kd 2:23 | InvalidOriginBinding_Kd 3:18 | InvalidOriginBinding_Kd 5:25")]
    public void ARefusedNameLeavesItsSlot(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // A use of the refused Name is the same Origin: a relation at it rests, and another failure of the Type that names it keeps its record.
    [Theory]
    [InlineData("func f(k: i32, c: Cur{origin k}, r: ref/i32) -> ref{k}/i32\n    let a: ref{k}/i32 = c.item\n    let b: Cur{k} = c\n    return r", "DuplicateBinding_Kd 1:30")]
    [InlineData("func f(k: i32, c: Cur{origin k}) -> ref{k}/i64 => c.item", "DuplicateBinding_Kd 1:30 | TypeMismatch_Kd 1:51")]
    [InlineData("func f(k: i32, c: Cur{origin k}, r: ref/i32, x: ref{k and r}/i64) -> i32\n    let a: i32 = x\n    return 0", "DuplicateBinding_Kd 1:30 | TypeMismatch_Kd 2:18")]
    [InlineData("func f(k: i32, c: Cur{origin k}, r: ref/i32, s: ref/i32) -> ref{r}/i32\n    let a: ref{r}/i32 = c.item\n    return s", "DuplicateBinding_Kd 1:30 | UnprovenOriginRelation_Kd 3:12")]
    public void AUseOfARefusedNameIsItsOrigin(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.6.4, 15.6.5, 23.1.2 (DECISIONS R4-M118): the Origin that failed is each call's own, as a good one would be. What one call gives it never
    // reaches another call's result, and a chain through it in one call holds whatever it is, so it is judged.
    [Theory]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    return z", "DuplicateBinding_Kd 1:30")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 1:30 | UnprovenOriginRelation_Kd 7:12")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s)\n    let z = f(1, r)\n    if c\n        return s\n    return z", "DuplicateBinding_Kd 1:30 | UnprovenOriginRelation_Kd 6:16")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let n: i32 = 1\n    let y = f(1, n@ref)\n    return f(1, r)", "DuplicateBinding_Kd 1:30")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let n: i32 = 1\n    return f(1, n@ref)", "DuplicateBinding_Kd 1:30 | UnsatisfiedOriginRelation_Kd 4:12")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32) -> ref{x}/i32 => x\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let g = f\n    let y = g(1, s)\n    let z = g(1, r)\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 1:30 | UnprovenOriginRelation_Kd 8:12")]
    [InlineData("func f(k: i32, x: ref{origin k}/i32, y: ref/i32) -> ref{x and y}/i32 => y\nfunc h(r: ref/i32, s: ref/i32, c: bool) -> ref{r}/i32\n    let y = f(1, s, s)\n    let z = f(1, r, r)\n    if c\n        return z\n    return f(1, s, r)", "DuplicateBinding_Kd 1:30 | UnprovenOriginRelation_Kd 7:12")]
    [InlineData("struct S {origin k}\n    var c: ref{k}/i32\n    public init(c: ref{k}/i32) => self.c = c\n    public computed v: ref/i32\n        get(self: ref{origin k}/Self) -> ref{self}/i32 => self.c\nfunc g(r: ref/S, s: ref/S, c: bool) -> ref{r}/i32\n    let y = s.v\n    let z = r.v\n    if c\n        return z\n    return y", "DuplicateBinding_Kd 5:30 | UnprovenOriginRelation_Kd 11:12")]
    public void AnOriginThatFailedIsEachCallsOwn(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // What compares a whole Type rests where a side holds the Origin that failed: a witness, a Constraint asked at a call, an effect item. A failure that no
    // value of it mends keeps its record.
    [Theory]
    [InlineData("contract C\n    func pick(self: ref/Self, k: i32, a: Cur{origin z}) -> ref{z}/i32\nstruct E\n    Self is C\n    public func pick(self: ref/Self, k: i32, a: Cur{origin k}) -> ref{k}/i32 => a.item", "DuplicateBinding_Kd 5:60")]
    [InlineData("contract C\n    func pick(self: ref/Self, k: i32, a: ref{origin z}/i32, b: ref/i32) -> ref{z}/i32\nstruct E\n    Self is C\n    public func pick(self: ref/Self, k: i32, a: ref{origin k}/i32, b: ref/i32) -> ref{b}/i32 => b", "IncompatibleContractImplementation_Kd 4:5 | DuplicateBinding_Kd 5:60")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\nfunc ask<T>(t: ref/T, k: i32) -> i32\n    T is W<Cur{origin k}>\n    return t.f()\nfunc u(q: ref/Q, n: ref/i32) -> i32 => ask(q, 1) + ask(n, 1)", "DuplicateBinding_Kd 8:23 | NoApplicableOverload_Kd 10:52")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\nfunc ask<T>(t: ref/T, k: i32, v: Cur{origin k}) -> i32\n    T is W<Cur{k}>\n    return t.f()\nfunc u(q: ref/Q, v: Cur) -> i32 => ask(q, 1, v)", "DuplicateBinding_Kd 7:45")]
    [InlineData("contract Src\n    associate Item\nstruct Q {origin a}\n    Self is Src\n    associate Item is Cur{a}\n    public let x: ref{a}/i32\nstruct N\n    Self is Src\n    associate Item is i32\nfunc ask<T>(t: ref/T, k: i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0\nfunc u(q: ref/Q, n: ref/N) -> i32 => ask(q, 1) + ask(n, 1)", "DuplicateBinding_Kd 12:32 | NoApplicableOverload_Kd 14:50")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\nstruct Q {origin a}\n    Self is W<Cur{a}>\n    public let x: ref{a}/i32\n    public func f(self: ref/Self) -> i32 => 0\ncontract G: W<Cur{static}>\n    effect (W<Cur{origin z}>).f confined", "InvalidOriginBinding_Kd 8:26")]
    public void AProofOverARefusedNameRests(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 23.1.2 (DECISIONS Q13 rule W): a judgment rests at the position whose Origin failed alone. Every other position of the Types is judged: by
    // Owned, an identity, a use, a Callable, a call's result, an effect item and a restated signature.
    [Theory]
    [InlineData("func f(q: ref/i32, k: i32, d: Option<Cur{origin k}>, r: Option<(ref{k}/i32, ref{static}/i32)>) -> i32 => owns(r) + same(r) + fit(r)", "DuplicateBinding_Kd 1:49")]
    [InlineData("func f(q: ref/i32, k: i32, d: Option<Cur{origin k}>, g: (ref/i32) -> (ref{k}/i32, ref{static}/i32)) -> i32 => cb(g@move)", "DuplicateBinding_Kd 1:49")]
    [InlineData("func g(k: i32, w: (ref{origin k}/i32, ref{origin b}/i32)) -> (ref{k}/i32, ref{b}/i32) => w\nfunc f(q: ref/i32, w: (ref{static}/i32, ref{static}/i32)) -> (ref{static}/i32, ref{static}/i32) => g(1, w)", "DuplicateBinding_Kd 1:31")]
    [InlineData("func f<T>(q: ref/i32, k: i32, t: T) -> i32\n    T is Option<(ref{origin k}/i32, ref{static}/i32)>\n    return same(t)", "DuplicateBinding_Kd 2:29")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\ncontract G: W<(Cur{static}, i32)>\n    effect (W<(Cur{origin z}, i32)>).f confined", "InvalidOriginBinding_Kd 4:27")]
    [InlineData("func pr<T>(t: T, k: i32, y: Cur{origin c}, x: Pair{a: c, b: origin q}) -> i32 => 0\nspecialize func pr<i32>(t: i32, k: i32, y: Cur{origin k}, x: Pair{a: k, b: q}) -> i32 => 0", "InvalidOriginBinding_Kd 2:55")]
    [InlineData("func f(q: ref/i32, k: i32, d: Option<Cur{origin k}>, r: Option<(ref{k}/i32, ref{q}/i32)>) -> i32 => owns(r) + same(r) + fit(r)", "DuplicateBinding_Kd 1:49 | UnprovenConstraint_Kd 1:101 | UnprovenConstraint_Kd 1:111 | UnprovenOriginRelation_Kd 1:125")]
    [InlineData("func f(q: ref/i32, k: i32, d: Option<Cur{origin k}>, g: (ref/i32) -> (ref{k}/i32, ref{q}/i32)) -> i32 => cb(g@move)", "DuplicateBinding_Kd 1:49 | UnprovenConstraint_Kd 1:109")]
    [InlineData("func g(k: i32, w: (ref{origin k}/i32, ref{origin b}/i32)) -> (ref{k}/i32, ref{b}/i32) => w\nfunc f(q: ref/i32, w: (ref{static}/i32, ref{q}/i32)) -> (ref{static}/i32, ref{static}/i32) => g(1, w)", "DuplicateBinding_Kd 1:31 | UnprovenOriginRelation_Kd 2:95")]
    [InlineData("func f<T>(q: ref/i32, k: i32, t: T) -> i32\n    T is Option<(ref{origin k}/i32, ref{q}/i32)>\n    return same(t)", "DuplicateBinding_Kd 2:29 | UnprovenConstraint_Kd 3:12")]
    [InlineData("contract W<T>\n    func f(self: ref/Self) -> i32\ncontract G: W<(Cur{static}, i32)>\n    effect (W<(Cur{origin z}, i64)>).f confined", "InvalidEffectBound_Kd 4:5 | InvalidOriginBinding_Kd 4:27")]
    [InlineData("func pr<T>(t: T, k: i32, y: Cur{origin c}, x: Pair{a: c, b: origin q}) -> i32 => 0\nspecialize func pr<i32>(t: i32, k: i32, y: Cur{origin k}, x: Pair{a: k, b: static}) -> i32 => 0", "InvalidOriginBinding_Kd 2:55 | UnprovenOriginContract_Kd 2:62")]
    [InlineData("func ask<T>(t: Option<T>, y: ref/i32, x: Cur{origin n}) -> i32\n    T is (Cur{n}, Cur{y})\n    origin n == nosuch\n    return 0\nfunc f(r: ref/i32, s: ref/i32, q: Option<(Cur{r}, Cur{r})>, x: Cur{r}) -> i32 => ask(q@move, r, x)", "MissingOriginBinding_Kd 3:17")]
    [InlineData("func ask<T>(t: Option<T>, y: ref/i32, x: Cur{origin n}) -> i32\n    T is (Cur{n}, Cur{y})\n    origin n == nosuch\n    return 0\nfunc f(r: ref/i32, s: ref/i32, q: Option<(Cur{r}, Cur{s})>, x: Cur{r}) -> i32 => ask(q@move, r, x)", "MissingOriginBinding_Kd 3:17 | UnprovenConstraint_Kd 5:82")]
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
    [InlineData("func f(q: ref/i32) -> i32\n    let d: Option<(Cur{origin k}, Weak<rc/i32>)> = .None\n        origin k == static\n    let r: Option<(ref{k}/i32, ref{static}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "Unsupported_Kd 2:35")]
    [InlineData("func f(q: ref/i32) -> i32\n    let d: Option<(Cur{origin k}, Weak<rc/i32>)> = .None\n        origin k == static\n    let r: Option<(ref{k}/i32, ref{q}/i32)> = .None\n    return owns(r) + same(r) + fit(r)", "Unsupported_Kd 2:35 | UnprovenConstraint_Kd 5:12 | UnprovenConstraint_Kd 5:22 | UnprovenOriginRelation_Kd 5:36")]
    public void ALocalsOriginBesideAFailedTypeRests(string source, string records) => Assert.Equal(records, Placed(source, Copied + Asked));

    // Behind a limit of its own a Name's Origin is not one that failed: a clause that needs it, asked at a call, keeps its record, and a valid program has the limit alone.
    [Theory]
    [InlineData("struct Cur {origin at}\n    Self is Copy\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\ngroup Fixed\n    public let nine: i32 = 9\ncontract Lc\n    associate Item\n    Self.Item is Cur{origin n}\n    func get(self: ref/Self) -> Self.Item\nstruct Sl\n    Self is Lc\n    public init() => ()\n    public func get(self: ref/Self) -> Cur{static} => Cur.init(Fixed.nine@ref)\nfunc one<A>(x: ref/A, y: ref{origin k}/i32) -> i32\n    A is Lc\n    A.(Lc).Item is Cur{k}\n    return 0\nfunc out() -> i32\n    let n = 5\n    let s = Sl.init()\n    return one(s@ref, n@ref)", "Unsupported_Kd 9:29 | UnprovenConstraint_Kd 17:5 | UnprovenConstraint_Kd 22:12")]
    [InlineData("struct Cur {origin at}\n    Self is Copy\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\ngroup Fixed\n    public let nine: i32 = 9\ncontract Lc\n    associate Item\n    Self.Item is Cur{origin n}\n    func get(self: ref/Self) -> Self.Item\nstruct Sl\n    Self is Lc\n    public init() => ()\n    public func get(self: ref/Self) -> Cur{static} => Cur.init(Fixed.nine@ref)\nfunc one<A>(x: ref/A, y: ref{origin k}/i32) -> i32\n    A is Lc\n    A.(Lc).Item is Cur{k}\n    return 0\nfunc out() -> i32\n    let n = 5\n    let s = Sl.init()\n    return one(s@ref, Fixed.nine@ref)", "Unsupported_Kd 9:29 | UnprovenConstraint_Kd 17:5 | UnprovenConstraint_Kd 22:12")]
    [InlineData("contract Fk\n    associate F\n    Self.F is Callable<(ref{origin j}/i32) -> ref{j}/i32>\n    func fn(self: ref/Self) -> Self.F\nfunc ask<F>(f: F) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return 9\nfunc ap<T>(t: ref/T) -> i32\n    T is Fk\n    return ask(t.fn())", "Unsupported_Kd 3:36")]
    public void ALimitOpensNoOrigin(string source, string records) => Assert.Equal(records, Placed(source, string.Empty));

    // Two independent failures of one declaration are both told, in either order.
    [Theory]
    [InlineData("func f(k: i32, c: Cur{origin k}, d: ref{nosuch}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:30 | MissingOriginBinding_Kd 1:41")]
    [InlineData("func f(k: i32, d: ref{nosuch}/i32, c: Cur{origin k}) -> i32 => 0", "MissingOriginBinding_Kd 1:23 | DuplicateBinding_Kd 1:50")]
    [InlineData("func f(k: i32, m: i32, c: Cur{origin k}, e: Cur{origin m}, d: ref{c.nosuch}/i32, h: ref{e.nosuch}/i32) -> i32 => 0", "DuplicateBinding_Kd 1:38 | DuplicateBinding_Kd 1:56 | InvalidOriginBinding_Kd 1:69 | InvalidOriginBinding_Kd 1:91")]
    [InlineData("func f(k: i32, d: ref{c.nosuch}/i32, h: ref{nosuch}/i32, c: Cur{origin k}) -> i32\n    let w: i32 = true\n    return w", "InvalidOriginBinding_Kd 1:25 | MissingOriginBinding_Kd 1:45 | DuplicateBinding_Kd 1:72 | TypeMismatch_Kd 2:18")]
    [InlineData("func f(k: i32, c: Cur{origin k}, h: ref/i32) -> i32\n    origin nosuch outlives h\n    origin c.nosuch outlives h\n    return 0", "DuplicateBinding_Kd 1:30 | MissingOriginBinding_Kd 2:12 | InvalidOriginBinding_Kd 3:14")]
    public void ARefusedNameHidesNoOtherFailure(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // The record of the wrong slot is the one that a good Name gives it, its reason and the slots that the Type has included.
    [Fact]
    public void AWrongSlotBesideARefusedNameHasItsWholeRecord()
    {
        var (refused, good) = (Wrong("k"), Wrong("z"));
        Assert.Equal(("Cur has no Origin slot nosuch", "The Origin slots of Cur are at"), (refused.Label, refused.Note));
        Assert.Equal((good.Label, good.Note, good.Span), (refused.Label, refused.Note, refused.Span));

        static CheckDiagnostic Wrong(string name) => Assert.Single(
            DiagnosticCorpus.Check("func f(k: i32, c: Cur{origin " + name + "}, d: ref{c.nosuch}/i32) -> i32 => 0\n" + Copied + "public func main() => ()\n").Diagnostics,
            static x => x.Code == nameof(DiagnosticCode.InvalidOriginBinding_Kd));
    }

    // SPEC 9.3, 15.3.4: what no lookup at the signature finds is not hidden: another signature's Origin, a Field, a Type parameter, a later local, a local
    // whose initializer holds the signature, and a contextual binding outside its own callable.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc g(x: ref{origin a}/i32) -> ref{a}/i32 => f(x)", "a: ref{a}/i32, ref{a}/i32\na: ref{a}/i32, ref{a}/i32\n")]
    [InlineData("struct Box\n    public let a: i32\n    public init(a: i32) => self.a = a\n    public func f(self: ref/Self, x: ref{origin a}/i32) -> ref{a}/i32 => x", ": i32, none\na: ref{self}/Box, ref{a}/i32, ref{a}/i32\n")]
    [InlineData("func f<a>(x: ref{origin a}/a) -> ref{a}/a => x", "a: ref{a}/a, ref{a}/a\n")]
    [InlineData("func f() -> i32\n    func inner(x: ref{origin a}/i32) -> i32 => 0\n    let a: i32 = 1\n    return inner(a@ref)", ": i32\na: ref{a}/i32, i32\n")]
    [InlineData("func f(x: ref{origin self}/i32) -> ref{self}/i32 => x", "self: ref{self}/i32, ref{self}/i32\n")]
    [InlineData("func f(r: ref/i32) -> i32\n    let a: i32 = label w: do\n        func inner(x: ref{origin a}/i32) -> i32 => x@follow\n        exit to w inner(r)\n    return a", ": ref{r}/i32, i32\na: ref{a}/i32, i32\n")]
    [InlineData("func f(r: ref/i32) -> i32\n    let g = func [] (q: ref/i32) -> i32\n        func inner(x: ref{origin g}/i32) -> i32 => x@follow\n        return inner(q)\n    return g(r)", ": ref{r}/i32, i32\n: ref{q}/i32, i32\ng: ref{g}/i32, i32\n")]
    [InlineData("struct S\n    public func f(self: ref/Self, r: ref/i32) -> i32\n        func inner(x: ref{origin self}/i32) -> ref{self}/i32 => x\n        return inner(r)@follow", ": ref{self}/S, ref{r}/i32, i32\nself: ref{self}/i32, ref{self}/i32\n")]
    [InlineData("struct S\n    public var r: i32\n        set(self: uniq/Self, value: i32) -> ()\n            func inner(x: ref{origin storage}/i32) -> ref{storage}/i32 => x\n            storage = inner(value@ref)@follow\n    public init(r: i32) => self.r = r", ": uniq{self}/S, i32, ()\nstorage: ref{storage}/i32, ref{storage}/i32\n: i32, none\n")]
    [InlineData("struct S\n    public var r: i32\n    public init(r: i32) => self.r = r\n    public computed n: i32\n        get(self: ref{origin storage}/Self) -> i32 => self.r", ": i32, none\nstorage: ref{storage}/S, none, i32\n")]
    public void WhatIsNotVisibleIsNotHidden(string source, string formed) => Assert.Equal(formed, Formed(source));

    // SPEC 15.3.4: outside a named signature, a Constraint and a local's annotation no Origin is declared: one record at its name, on which each use rests; a raw layer's is at its Type.
    [Theory]
    [InlineData("struct Box\n    let v: i32\n    public init(v: i32) => self.v = v\n    public computed n: i32\n        get() -> i32 => Box.size<ref{origin b}/i32>()\n    public func size<T>() -> i32 => 0", "InvalidOriginBinding_Kd b")]
    [InlineData("func size<T>() -> i32 => 0\nfunc f() -> i32 => size<ref{origin b}/i32>()", "InvalidOriginBinding_Kd b")]
    [InlineData("func f(p: raw{origin a}/i32, y: ref{a}/i32) -> i32 => 0", "InvalidOriginBinding_Kd raw{origin a}/i32")]
    [InlineData("func f(p: raw{origin a}/u8, r: ref/i32) -> i32\n    func inner(x: ref{origin a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8")]
    [InlineData("func f(n: raw/u8, r: ref/i32) -> i32\n    let p: raw{origin a}/u8 = n\n    func inner(x: ref{origin a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc g(r: ref/i32) -> i32\n    let h = func [] (c: Cursor{origin k}) -> i32 => 0\n    return h(Cursor.init(r))", "InvalidOriginBinding_Kd k")]
    [InlineData("func pick<T>(a: ref{origin x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{origin x}/i32) -> ref{x}/i32 => a", "InvalidOriginBinding_Kd x")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(a: ref/i32, k: i32 = label w: do\n    let c: Cursor{origin z} = Cursor.init(a)\n    exit to w 0\n, z: ref/i32) -> i32 => k", "DuplicateBinding_Kd z, first declaration")]
    [InlineData("alias H => Outer{origin k}.Helpers\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0\ncontract Q: Outer{origin k}.K", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public open struct Bare\n        public init() => ()\n    public contract K\n        func take(self: ref/Self) -> i32\n    public group Helpers\n        public func n() -> i32 => 0\nfunc f() -> i32\n    let e = Option<Outer{origin k}.Bare>.None\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f() -> i32\n    let e = Option<(Cursor{origin k}) -> i32>.None\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(d: Option<Cursor{static}> = Option<Cursor{origin k}>.None) -> i32 => 0", "InvalidOriginBinding_Kd k")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(x: ref{origin p}/i32) -> ref{p}/i32\n    let s = Cursor{origin p}.init(x)\n    return x", "InvalidOriginBinding_Kd p")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f(x: ref/i32) -> i32\n    let s = Cursor{origin k}.init(x)\n    let z: ref{k}/i32 = x\n    return 0", "InvalidOriginBinding_Kd k")]
    [InlineData("func f() -> i32\n    let y = Option<Slice<i32>{origin a}>.None\n    return 0", "InvalidOriginBinding_Kd a")]
    public void ADeclarationOutsideASignatureIsOneRecord(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4, 15.4.4: an Origin that a local's annotation declares is one of the Origins that the local's declaration infers, with a Name: an
    // equality fixes it, its initializer bounds it, and the relations and the conditions of the declared Types beside it are checked.
    [Theory]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let z: ref{k}/i32 = c.item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n        origin k == r\n    let z: ref{k}/i32 = c.item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n        origin k == y\n    return r", "UnprovenOriginRelation_Kd 2:28")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n        origin k outlives y\n    let z: ref{k}/i32 = c.item\n    return z", "UnprovenOriginRelation_Kd 2:28")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: ref{origin k}/i32 = r\n    let z: ref{k}/i32 = c\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: ref{origin k}/i32 = r\n    let z: ref{k}/i32 = y\n    return z", "UnprovenOriginRelation_Kd 3:25")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> (ref{r}/i32, ref{y}/i32)\n    let c: Pair{b: origin k, a: origin j} = Pair.init(r, y)\n    let z: ref{j}/i32 = c.right\n    let w: ref{k}/i32 = c.right\n    return (z, w)", "UnprovenOriginRelation_Kd 3:25")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> (ref{r}/i32, ref{y}/i32)\n    let c: Pair{a: origin j} = Pair.init(r, y)\n    let z: ref{j}/i32 = c.left\n    return (z, c.right)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Cur{origin k}, ref{k}/i32) = (Cur.init(r), y)\n    return c.0.item", "UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<ref{origin j}/ref{origin k}/i32> = .None\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: Cur{origin k} = Cur.init((*p)@ref)\n            origin k outlives static\n        need(c)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: Kept{origin k} = Kept.init(.Some((*p)@ref))\n        need(c)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: (Option<Cur{origin k}>, Option<Kept{k}>) = (.Some(Cur.init((*p)@ref)), .None)\n        need(c)", "")]
    [InlineData("unsafe func g(p: raw/i32, r: ref/i32)\n    unsafe\n        let c: (Option<Cur{k}>, Option<Kept{origin k}>) = (.Some(Cur.init((*p)@ref)), .None)\n        need(c)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Pair{a: origin j, b: origin k} = Pair.init(r, r)\n        origin j == k\n    let z: ref{j}/i32 = c.right\n    return z", "")]
    [InlineData("func g<s/T>(x: s{origin q}/T) -> i32\n    s is owner or ref\n    let c: s{origin k}/T = x@move\n    let z: Option<ref{k}/i32> = .None\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let b: Pair{a: origin k, b: k} = Pair.init(r, r)\n    let z: ref{k}/i32 = b.right\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var n: i32 = 1\n    let b: Pair{a: origin k, b: k} = Pair.init(r, n@ref)\n    n = 2\n    return b.left@follow", "ComparisonLoanConflict_Kd 4:5")] // PLAN G3750, a limit: k only bounds b's Origin (SPEC 15.6), so this is VALID
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let s: ref{origin j}/i32\n    s = r\n    let z: ref{j}/i32 = s\n    return z", "Unsupported_Kd 2:23")] // PLAN G2976
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k}\n        origin k == r\n    c = Cur.init(r)\n    return c.item", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k}\n        origin k == r\n    c = Cur.init(y)\n    return c.item", "UnprovenOriginRelation_Kd 4:9")]
    [InlineData("func g(r: ref{static}/i32) -> i32\n    var c: Cur{origin k}\n        origin k == static\n    c = Cur.init(r)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var c: Cur{origin k}\n        origin k == static\n    c = Cur.init(r)\n    return 0", "UnprovenOriginRelation_Kd 4:9")]
    [InlineData("func g(r: ref/i32) -> i32\n    var c: Option<Cur{origin k}> = .None\n    c = .Some(Cur.init(r))\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: [_ of Cur{origin k}] = [Cur.init(r)]\n        origin k == r\n    let z: ref{k}/i32 = c[0].item\n    return z", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: [_ of Cur{origin k}] = [Cur.init(r)]\n        origin k == y\n    let z: ref{k}/i32 = c[0].item\n    return z", "UnprovenOriginRelation_Kd 2:36 | UnprovenOriginRelation_Kd 5:12")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: [_ of Cur{origin k}] = [Cur.init(r), Cur.init(pick(r))]\n        origin k == y\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func pick(v: ref/i32) -> ref{v}/i32 => v\n    func pick(v: ref{k}/i32, n: i32) -> ref{k}/i32 => v\n    return 0", "UnprovenOriginRelation_Kd 2:36 | UnprovenOriginRelation_Kd 2:49")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: [_ of [_ of (Cur{origin k}, Option<Kept{k}>)]] = [[(Cur.init(Fixed.nine@ref), .None)]]\n    need(c)\n    return 0\ngroup Fixed\n    public let nine: i32 = 9", "")]
    [InlineData("func g(r: ref/i32, x: ref/i32) -> i32\n    let c: (Cur{origin k}, Option<Kept{x}>) = (Cur.init(r), .None)\n        origin k outlives x\n    return 0", "UnprovenOriginRelation_Kd 2:12 | UnprovenOriginRelation_Kd 2:47")]
    [InlineData("func g(r: ref{static}/i32, x: ref/i32) -> i32\n    origin x outlives static\n    let c: (Cur{origin k}, Option<Kept{x}>) = (Cur.init(r), .None)\n        origin k outlives x\n    let z: ref{static}/i32 = c.0.item\n    return 0", "")]
    public void ALocalDeclaresItsOrigin(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4: declared inside a Function Type of the annotation it is one Origin, fixed for every call, and a declared Type in the nested result
    // publishes its conditions, one in an input none. One declared in an input is a region of the body, read as a `var` local's for a `let` too (15.4.4, 15.6.5):
    // ps and x bound it where h: (Cur{ps}) -> i32 is moved into f and x is read at it.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let c = Cur.init(r)\n    let z = f(c, y@ref)\n    let w = y\n    return z@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let c = Cur.init(r)\n    let z = f(c, y@ref)\n    y = 2\n    return z@follow", "ComparisonLoanConflict_Kd 6:5")]
    [InlineData("func g(r: ref/i32) -> i32\n    var y: i32 = 1\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n        origin k == r\n    let c = Cur.init(r)\n    let z = f(c, y@ref)\n    let w = y\n    return z@follow", "UnsatisfiedOriginRelation_Kd 6:18")]
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n        origin k == r\n    return f(Cur.init(r), r)", "")]
    [InlineData("func g(x: ref/i32, ps: ref/i32, h: (Cur{ps}) -> i32, t: ref/i32) -> i32\n    origin t outlives ps\n    origin x outlives t\n    let f: (Cur{origin v}) -> i32 = h@move\n    let r: ref{v}/i32 = x\n    let u: ref{t}/i32 = r\n    return 0", "")] // 15.4.4: a region of the body, read as a `var` local's
    [InlineData("func g(x: ref/i32, ps: ref/i32, h: (Cur{ps}) -> i32, t: ref/i32) -> i32\n    origin t outlives ps\n    origin x outlives t\n    var f: (Cur{origin v}) -> i32 = h@move\n    let r: ref{v}/i32 = x\n    let u: ref{t}/i32 = r\n    return 0", "")]
    [InlineData("func g(r: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [] (c) => 0\n        origin k == static\n    return f(Cur.init(r))", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [] (c) => 0\n        origin k == static\n    return f(Cur.init(r))", "UnprovenOriginRelation_Kd 4:14")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let f: (Cur{origin k}, ref{k}/i32) -> i32 = size\n    return f(Cur.init(r), y) + f(Cur.init(y), r)", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let f: (Pair{a: origin j}) -> i32 = func [] (c: Pair) -> i32 => 0\n    let i = f(Pair.init(r, r))\n    let z: Option<ref{j}/i32> = .None\n    return i", "")]
    [InlineData("func g(r: ref/i32) -> ref{r}/i32\n    let n: i32 = 3\n    let f: (ref{origin k}/i32) -> ref{k}/i32 = func [] (v) => v\n    let z = f(n@ref)\n    return z", "UnsatisfiedOriginRelation_Kd 5:12")]
    [InlineData("func g(r: ref/i32, h: (ref{r}/i32) -> i32) -> i32\n    let f: (ref{origin k}/i32) -> i32 = h@move\n    let e: ref{k}/i32 = r\n    return f(e)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32, h: (ref{r}/i32) -> i32) -> i32\n    let f: (ref{origin k}/i32) -> i32 = h@move\n    return f(y)", "UnprovenOriginRelation_Kd 2:41")] // 15.4.4: a region of the body, read as a `var` local's
    [InlineData("func g(r: ref/i32, h: (i32) -> Option<ref{r}/i32>) -> Option<ref{r}/i32>\n    let f: (i32) -> Option<ref{origin k}/i32> = h@move\n    return f(1)", "")]
    [InlineData("func g(r: ref/i32, h: (i32) -> Option<ref{r}/i32>) -> Option<ref{static}/i32>\n    let f: (i32) -> Option<ref{origin k}/i32> = h@move\n    return f(1)", "UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<() -> Option<Kept{origin k}>> = .None\n    need(c@move)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.None, .None)\n    need(c@move)\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.Some(Cur.init(r)), .None)\n    return 0", "UnprovenOriginRelation_Kd 2:76")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<() -> Option<Kept{k}>>) = (.None, .None)\n    let z: Option<ref{k}/i32> = .Some(r)\n    return 0", "UnprovenOriginRelation_Kd 3:39")]
    public void ALocalsOriginInAFunctionTypeIsOne(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 7.7.4, 15.4.4, 23.1: a closure that does not convert to the annotation's Function Type is one record at the value, by the part that failed (the
    // receiver, the signature, Owned), whether the annotation declares an Origin or none; an internal error stood where the Origin was the local's own.
    [Theory]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    var f: (Cur{origin k}) -> i32 = func [s] (c)\n        s@follow = .None\n        return 0\n    return 0", "TypeMismatch_Kd 2:37")]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    let f: (i32) -> Option<Cur{origin k}> = func [s] (c)\n        s@follow = .None\n        return .None\n    return 0", "TypeMismatch_Kd 2:45")]
    [InlineData("func g() -> i32\n    let v = func [] (c: Cur) => true\n    let f: (Cur{origin k}) -> i32 = v@move\n    return 0", "TypeMismatch_Kd 3:37")]
    [InlineData("func g() -> i32\n    let v = func [] (n: i32) => true\n    var f: (i32) -> Cur{origin k} = v@move\n    return 0", "TypeMismatch_Kd 3:37")]
    [InlineData("func g(r: ref/i32) -> i32\n    let v = func [] (p: Pair) => true\n    let f: (Pair{a: origin j, b: origin k}) -> i32 = (v@move)\n        origin r outlives j\n        origin k outlives j\n    return 0", "TypeMismatch_Kd 3:54")]
    [InlineData("func g(r: ref/i32) -> i32\n    let v = func [] (c: Cur) => true\n    let f: (Cur{origin k}) -> i32 = v@move\n        origin k == r\n    return 0", "TypeMismatch_Kd 3:37")]
    [InlineData("func g(r: ref/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [r] (c) => r@follow\n    return 0", "UnprovenConstraint_Kd 2:37")]
    [InlineData("func g(r: ref/i32) -> i32\n    var f: (i32) -> Option<Cur{origin k}> = func [r] (n)\n        let m = r@follow\n        return .None\n    return 0", "UnprovenConstraint_Kd 2:45")]
    [InlineData("func g() -> i32\n    let h = func [] () -> i32\n        let v = func [] (c: Cur) => true\n        let f: (Cur{origin k}) -> i32 = v@move\n        return 0\n    return h()", "TypeMismatch_Kd 4:41")]
    [InlineData("func g(s: uniq/Option<i32>) -> i32\n    var f: (Cur) -> i32 = func [s] (c)\n        s@follow = .None\n        return 0\n    return 0", "TypeMismatch_Kd 2:27")]
    [InlineData("func g() -> i32\n    let v = func [] (n: i32) => true\n    let f: (i32) -> i32 = v@move\n    return 0", "TypeMismatch_Kd 3:27")]
    public void AFailedErasureAtALocalsOriginIsOneRecord(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4, 15.4.2, 15.4.4: an Origin declared in an input of a local's annotated Function Type is fixed for every call: what the
    // initializer asks of it, a named function, a written input, a payload or an argument alike, is judged with each use. What a literal's own body asks
    // of it gives it no bound (15.6.5). Where the formed Type drops the part, as a projection its Self, it is that region at no position.
    [Theory]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = putS\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = putS\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    let f: (Cur{origin k}) -> i32 = h\n    let i = f(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    let f: (Cur{origin k}) -> i32 = h\n    let i = f(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 3:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Inv{origin k}) -> i32 = bothS\n    let i = f(invS())\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Inv{origin k}) -> i32 = bothS\n    let i = f(invOf(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    let f: (Inv{origin k}) -> i32 = h\n    let i = f(invOf(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    let f: (Inv{origin k}) -> i32 = h\n    let i = f(invOf(t))\n    return 0", "UnprovenOriginRelation_Kd 3:37 | UnprovenOriginRelation_Kd 4:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = pass(putS)\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = pass(putS)\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: Option<(Cur{origin k}) -> i32> = .Some(putS)\n        origin k outlives static\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: Option<(Cur{origin k}) -> i32> = .Some(putS)\n        origin q outlives k\n    return 0", "UnprovenOriginRelation_Kd 2:51")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    let f: (Inv{origin k}) -> i32 = h\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    let f: (Inv{origin k}) -> i32 = h\n        origin k == q\n    return 0", "UnprovenOriginContract_Kd 3:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = func [] (c) => putS(c@move)\n    return 0", "UnprovenOriginRelation_Kd 2:57")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Con{q}) -> i32 => 0\n    let f: (Con{origin k}) -> i32 = func [] (c) => h(c@move)\n    return 0", "UnprovenOriginRelation_Kd 3:54")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = putS\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = putS\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var f: (Cur{origin k}) -> i32 = h\n    let i = f(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    var f: (Cur{origin k}) -> i32 = h\n    let i = f(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 3:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Inv{origin k}) -> i32 = bothS\n    let i = f(invS())\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Inv{origin k}) -> i32 = bothS\n    let i = f(invOf(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var f: (Inv{origin k}) -> i32 = h\n    let i = f(invOf(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q}) -> i32 => 0\n    var f: (Inv{origin k}) -> i32 = h\n    let i = f(invOf(t))\n    return 0", "UnprovenOriginRelation_Kd 3:37 | UnprovenOriginRelation_Kd 4:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = func [] (c: Cur{static}) => 0\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = pass(putS)\n    let i = f(Cur.init(s))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = pass(putS)\n    let i = f(Cur.init(q))\n    return 0", "UnprovenOriginRelation_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: Option<(Cur{origin k}) -> i32> = .Some(putS)\n        origin k outlives static\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: Option<(Cur{origin k}) -> i32> = .Some(putS)\n        origin q outlives k\n    return 0", "UnprovenOriginRelation_Kd 2:51")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    var f: (Inv{origin k}) -> i32 = h\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Inv{q and t}) -> i32 => 0\n    var f: (Inv{origin k}) -> i32 = h\n        origin k == q\n    return 0", "UnprovenOriginContract_Kd 3:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    var f: (Cur{origin k}) -> i32 = func [] (c) => putS(c@move)\n    return 0", "UnprovenOriginRelation_Kd 2:57")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Con{q}) -> i32 => 0\n    var f: (Con{origin k}) -> i32 = func [] (c) => h(c@move)\n    return 0", "UnprovenOriginRelation_Kd 3:54")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = putS\n        origin k == static\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}) -> i32 = putS\n        origin k == q\n    return 0", "UnprovenOriginContract_Kd 2:37")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let r: ref{q}/i32 = f(Cur.init(q), q)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    let f: (Cur{origin k}, ref{k}/i32) -> ref{k}/i32 = func [] (c, v) => v\n    let r: ref{q}/i32 = f(Cur.init(q), t)\n    return 0", "UnprovenOriginRelation_Kd 3:25")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    let g: Option<(S{origin k}.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let e = func [v] () -> Option<ref{k}/i32> => v\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    var g: Option<(S{origin k}.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let e = func [v] () -> Option<ref{k}/i32> => v\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    var g: Option<(S{origin k}.Item) -> i32> = .None\n    let r: ref{k}/i32 = x\n    let e = func [r] () -> ref{t}/i32 => r\n    return 0", "")]
    [InlineData("func f(x: ref/i32, t: ref/i32) -> i32\n    var g: Option<(S{origin k}.Item) -> i32> = .None\n    let r: ref{k}/i32 = x\n    let e = func [r] () -> ref{t}/i32 => r\n    return 0", "UnprovenOriginRelation_Kd 4:42")]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f() -> i32\n    let g: Option<(S{origin k}.Item) -> i32> = .None\n        origin k outlives static\n    var v: Option<ref{k}/i32> = .None\n    need(v)\n    return 0", "")]
    // One Function Type inside another: the Name is declared in an input inside a result, where the innermost Function Type decides, in an input inside an
    // input, and in an input beside one whose result names it. In a result inside an input (the last five) it is the
    // local's own: a `let` fixes it, which no later line moves, and a `var` takes a later bound. The spelling before the braces refused the valid ones of the five.
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u() -> ((Cur{q}) -> i32) => h\n    let f: () -> ((Cur{origin k}) -> i32) = u\n    let e = f()\n    let i = e(Cur.init(q))\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u() -> ((Cur{q}) -> i32) => h\n    let f: () -> ((Cur{origin k}) -> i32) = u\n    let e = f()\n    let i = e(Cur.init(t))\n    return 0", "UnprovenOriginRelation_Kd 4:45")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{q}) -> i32 => 0\n    func u(c: (Cur{q}) -> i32) -> i32 => 0\n    let f: ((Cur{origin k}) -> i32) -> i32 = u\n    let i = f(h)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func h(c: Cur{static}) -> i32 => 0\n    func u(c: (Cur{q}) -> i32) -> i32 => 0\n    let f: ((Cur{origin k}) -> i32) -> i32 = u\n    let i = f(h)\n    return 0", "UnprovenOriginRelation_Kd 5:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, s: ref{static}/i32) -> i32\n    func u(c: Cur{q}, r: () -> Cur{q}) -> i32 => 0\n    let f: (Cur{origin k}, () -> Cur{k}) -> i32 = u\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, m: () -> Cur{q}) -> i32\n    let f: (() -> Cur{origin k}) -> i32 = h@move\n    let i = f(m@move)\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    origin t outlives q\n    origin x outlives t\n    let f: (() -> Cur{origin k}) -> i32 = h@move\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "UnprovenOriginRelation_Kd 6:25")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, m: () -> Cur{t}) -> i32\n    let f: (() -> Cur{origin k}) -> i32 = h@move\n    let i = f(m@move)\n    return 0", "UnprovenOriginContract_Kd 3:15")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    origin t outlives q\n    origin x outlives t\n    var f: (() -> Cur{origin k}) -> i32 = h@move\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "")]
    [InlineData("func g(q: ref/i32, t: ref/i32, h: (() -> Cur{q}) -> i32, x: ref/i32) -> i32\n    origin x outlives q\n    var f: (() -> Cur{origin k}) -> i32 = h@move\n    let r: ref{k}/i32 = x\n    let z: ref{t}/i32 = r\n    return 0", "UnprovenOriginRelation_Kd 5:25")]
    public void AnOriginDeclaredInAFunctionTypesInputIsItsPlaces(string source, string records) => Assert.Equal(records, Placed(source, Lowered));

    // SPEC 15.2.3, 15.3.6: a local's Origin that a clause of it, or a condition its Type publishes, puts above `static` is `static`, wherever the Name stands and
    // whatever position the formed Type keeps of it. A nested signature's input publishes nothing to the local (15.3.4), and an Origin omitted in a nested
    // result is completed by its defaults (15.4.3), whatever Name stands beside it: no published condition, `outlives static` or an equality, fixes it.
    [Theory]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((R{origin k}.Item) -> i32) -> i32> = .None\n        origin k outlives static\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(S{origin k}.Item) -> ref{k}/i32> = .None\n        origin k outlives static\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(H<(S{origin k}) -> i32>.Item) -> i32> = .None\n        origin k outlives static\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((S{origin k}) -> i32) -> i32> = .None\n        origin k outlives static\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((R{origin k}.Item) -> i32) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(S{origin k}.Item) -> ref{k}/i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(H<(S{origin k}) -> i32>.Item) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((S{origin k}) -> i32) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((R{origin k}.Item) -> i32) -> i32> = .None\n        origin k outlives q\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(S{origin k}.Item) -> ref{k}/i32> = .None\n        origin k outlives q\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(H<(S{origin k}) -> i32>.Item) -> i32> = .None\n        origin k outlives q\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<((S{origin k}) -> i32) -> i32> = .None\n        origin k outlives q\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 5:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<() -> Q{origin k}> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(Q{origin k}) -> i32> = .None\n    var v: Option<ref{k}/i32> = .None\n    let o = owns(v)\n    return 0", "UnprovenConstraint_Kd 4:13")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(ref/i32, Cur{origin k}) -> Q> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:47")]
    [InlineData("func f(q: ref/i32) -> i32\n    let g: Option<(i32, Cur{origin k}) -> Q> = .None\n    return 0", "MissingOriginBinding_Kd 2:43")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> E> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:47")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> E{static}> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    let g: Option<(Cur{origin j}, (ref/i32) -> E)> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:48")]
    [InlineData("func f() -> i32\n    let g: Option<(Cur{origin j}, (ref/i32) -> E{static})> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> (i32, E)> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:47")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> Pair{a: static}> = .None\n    return 0", "UnprovenOriginRelation_Kd 2:47")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> Pair{a: static, b: static}> = .None\n    return 0", "")]
    [InlineData("func f() -> i32\n    let g: Option<(ref/i32, Cur{origin j}) -> Pair> = .None\n    return 0", "")]
    public void AnOriginAboveStaticIsStatic(string source, string records) => Assert.Equal(records, Placed(source, Lowered + Asked + AboveStatic));

    // SPEC 15.3.4, 9.3: it is visible in the annotation, the clauses and the following scope, not in the local's initializer. A value and an Origin of one
    // name in one block clash where a reference meets both; the local itself is found in its clauses, not in its annotation.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, Option<ref/i32>) = (.None, Option<ref{k}/i32>.Some(r))\n    return 0", "MissingOriginBinding_Kd 2:74")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v = d\n    let c: Cur{origin k} = Cur.init(r)\n    return c.item@follow", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k = 5\n    let z: ref{k}/i32 = c.item\n    return z", "DuplicateBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let k = 5\n        let z: ref{k}/i32 = r\n    return r", "InvalidOriginBinding_Kd 5:20")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let z: ref{k}/i32 = r\n    let c: Cur{origin k} = Cur.init(r)\n    return z", "MissingOriginBinding_Kd 2:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    var n = 0\n    while n < 3\n        let c: Cur{origin k} = Cur.init(r)\n        let z: ref{k}/i32 = c.item\n        n += z@follow\n    return n", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let act = func [] (q: ref/i32) -> i32\n        let c: Cur{origin k} = Cur.init(q)\n        let z: ref{k}/i32 = c.item\n        return z@follow\n    return act(r)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    func inner(x: ref{k}/i32) -> ref{k}/i32 => x\n    return inner(c.item)", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    func inner(x: ref{k}/i32) -> ref{k}/i32 => x\n    return inner(y)", "UnprovenOriginRelation_Kd 4:18")]
    [InlineData("func g(r: ref/i32) -> i32\n    func inner(x: ref{k}/i32) -> ref{k}/i32 => x\n    let c: Cur{origin k} = Cur.init(r)\n    return 0", "MissingOriginBinding_Kd 2:23 | MissingOriginBinding_Kd 2:38")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let act = func [c] () -> i32\n        let z: ref{k}/i32 = c.item\n        return z@follow\n    return act()", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n        origin k == j\n    let d: Cur{origin j} = Cur.init(r)\n        origin j == k\n    return r", "MissingOriginBinding_Kd 3:21")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: ref/i32 = r\n    if true\n        let c: Option<ref/i32> = Option<ref{c}/i32>.Some(r)\n        return 1\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    if true\n        let c: Option<ref/i32> = Option<ref{c}/i32>.Some(r)\n        return 1\n    return 0", "MissingOriginBinding_Kd 3:45")]
    [InlineData("func g(r: ref/i32) -> i32\n    if true\n        let c: Cur{origin k} = Cur.init(r)\n    let z: ref{k}/i32 = r\n    return 0", "MissingOriginBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: ref{k}/i32 = c.item\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: ref{k}/i32 = c.item\n    let z: ref{k}/i32 = r\n    return 0", "DuplicateBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let k: ref{k}/i32 = c.item\n        let z: ref{k}/i32 = k\n    return 0", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: Cur{origin j} = Cur.init(r)\n        origin k.at outlives j\n    return k.item@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: Cur{origin j} = Cur.init(r)\n        origin k outlives j\n    return k.item@follow", "InvalidOriginBinding_Kd 4:16")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k: Cur{k} = Cur.init(r)\n        origin k.at == r\n    return 0", "")]
    public void ALocalsOriginIsSeenAfterIt(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4: it hides no visible Origin, parameter or local, the local that declares it included; a local may have its name.
    [Theory]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin k} = Cur.init(r)\n    let d: Cur{origin k} = Cur.init(y)\n    let z: ref{k}/i32 = c.item\n    return z", "DuplicateBinding_Kd 3:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    if true\n        let c: Cur{origin k} = Cur.init(r)\n        let v: ref{k}/i32 = c.item\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v: ref{k}/i32 = d.item\n    return 0", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    if true\n        let d: Cur{origin k} = Cur.init(y)\n        let v = d\n    return 0", "DuplicateBinding_Kd 4:27")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: Cur{origin y} = Cur.init(r)\n        origin y outlives r\n    let z: ref{y}/i32 = c.item\n    return r", "DuplicateBinding_Kd 2:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let k: Cur{origin k} = Cur.init(r)\n    return r", "DuplicateBinding_Kd 2:23")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let m = 5\n    let c: Cur{origin m} = Cur.init(r)\n    return r", "DuplicateBinding_Kd 3:23")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    let k = 5\n    return k + c.item@follow", "")]
    [InlineData("func g(r: ref{origin a}/i32) -> i32\n    let c: Cur{origin a} = Cur.init(r)\n    return 0", "DuplicateBinding_Kd 2:23")]
    [InlineData("struct W {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public func m(self: ref/Self) -> ref{h}/i32\n        let c: Cur{origin h} = Cur.init(self.r)\n        return c.item", "DuplicateBinding_Kd 5:27")]
    [InlineData("func g(r: ref/i32) -> i32\n    let act: (Option<Cur{origin k}>, (ref/i32) -> i32) = (.None, func [] (q: ref/i32) -> i32\n        let c: Cur{origin k} = Cur.init(q)\n        return c.item@follow\n    )\n    return act.1(r)", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(r)\n    func inner(x: ref{origin k}/i32) -> ref{k}/i32 => x\n    return inner(r)@follow", "DuplicateBinding_Kd 3:30")]
    [InlineData("func g(r: ref/i32) -> i32\n    func inner(x: ref{origin k}/i32) -> ref{k}/i32 => x\n    let c: Cur{origin k} = Cur.init(r)\n    return inner(c.item)@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: Cur{origin k} = Cur.init(r)\n    let b: Pair{a: origin k, b: origin j} = Pair.init(r, r)\n    let z: ref{j}/i32 = b.right\n    return 0", "DuplicateBinding_Kd 3:27")]
    [InlineData("func g(r: ref/i32) -> i32\n    let b: Pair{a: origin k, b: origin k} = Pair.init(r, r)\n    let z: ref{k}/i32 = b.right\n    return 0", "DuplicateBinding_Kd 2:40")]
    public void ALocalsOriginHidesNothing(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 23.1.2: its uses and its clauses rest on an annotation or an initializer that failed; another failure in a clause keeps its record, and so do a
    // chain through its Origin and a Loan, which fail whatever it is.
    [Theory]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = nosuch\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:28")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch<Cur{origin k}> = .None\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch{origin k} = .None\n        origin k == r\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Option<Cur{origin k}, i32> = .None\n    let z: ref{k}/i32 = r\n    return 0", "InvalidTypeFormation_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (1, Cur.init(r))\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch{origin k} = .None\n        origin k outlives r\n    let z: ref{k}/i32 = r\n    return 0", "UnresolvedBinding_Kd 2:12")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Nosuch{origin k} = .None\n        origin k == zz\n    return 0", "UnresolvedBinding_Kd 2:12 | MissingOriginBinding_Kd 3:21")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: [_ of Cur{origin k}] = [nosuch]\n    func h(v: ref{k}/i32) -> i32 => v@follow\n    return h(r)", "UnresolvedBinding_Kd 2:36")]
    [InlineData("func g(r: ref/i32) -> i32\n    let a: [_ of Cur{origin k}] = 5\n    func h(v: ref{k}/i32) -> i32 => v@follow\n    return h(r)", "TypeMismatch_Kd 2:35")]
    [InlineData("struct OwnBox<T>\n    T is Owned\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\nfunc g(r: ref/i32, y: ref/i32) -> i32\n    let c: OwnBox<Cur{origin k}> = OwnBox.init(.Some(Cur.init(r)))\n    let z: ref{k}/i32 = y\n    return 0", "UnprovenConstraint_Kd 6:12 | UnprovenConstraint_Kd 6:36 | UnprovenOriginRelation_Kd 7:25")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n        origin k == r\n    let z: ref{k}/i32 = r\n    func h(v: ref{k}/i32) -> i32 => 0\n    return h(r)", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    func h(v: ref{k}/i32) -> ref{static}/i32 => v\n    return h(r)@follow", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n        origin k == static\n    var n: i32 = 1\n    let z: ref{k}/i32 = n@ref\n    n = 5\n    return z@follow", "UnresolvedBinding_Kd 2:13 | UnsatisfiedOriginRelation_Kd 3:9 | ComparisonLoanConflict_Kd 6:5")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n    let z: Option<ref{k}/i32> = .Some(r)\n    need(z)\n    return 0", "UnresolvedBinding_Kd 2:13")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Nosuch, Cur{origin k}) = (0, Cur.init(r))\n        origin k == static\n    let z: Option<Cur{k}> = .None\n        origin k == r\n    return 0", "UnresolvedBinding_Kd 2:13")]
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

    // SPEC 15.3.6, 15.4.4: the header of a nested function that the local's own initializer calls, or another local that it demands, does not see the
    // variable before the declaration has fixed it: a located limit, which fails the call (PLAN G3687). A fixed one is seen (`origin k == r`, a written Origin).
    [Theory]
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let c: Cur{origin k} = Cur.init(h2(n@ref))\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    n = 5\n    return c.item@follow", "PrerequisiteUnavailable_Kd 3:28")]
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let c: Cur{origin k} = Cur.init(h2(n@ref))\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    let w = n\n    return c.item@follow", "PrerequisiteUnavailable_Kd 3:28")] // PLAN G3687
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let c: ref/i32 = h2(n@ref)\n    func h1(v: ref{c}/i32) -> i32 => 0\n    func h2(v: ref{c}/i32) -> ref{c}/i32 => v\n    n = 5\n    return c@follow", "PrerequisiteUnavailable_Kd 3:22")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    var n: i32 = 2\n    let c: (Option<Cur{origin k}>, Option<ref/i32>) = (.Some(Cur.init(y@ref)), .Some(h2(n@ref)))\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    n = 5\n    return match c.1\n        .Some(let v) => v@follow\n        .None => 0", "PrerequisiteUnavailable_Kd 4:55")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> ref{r}/i32\n    let c: (Option<Cur{origin k}>, i32) = (.Some(Cur.init(r)), h2())\n    let d: Cur{origin j} = Cur.init(y)\n        origin j outlives k\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: Option<ref{j}/i32> = .None) -> i32 => 1\n    return r", "Unsupported_Kd 4:27")]
    [InlineData("func g() -> i32\n    var y: i32 = 1\n    var n: Array<i32> = [7, 8]\n    let c: (Option<Cur{origin k}>, Option<ref/i32>) = (.Some(Cur.init(y@ref)), .Some(h2(n[0]@ref)))\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    n = [1, 2, 3]\n    return match c.1\n        .Some(let v) => v@follow\n        .None => 0", "PrerequisiteUnavailable_Kd 4:55")]
    [InlineData("func g(r: ref/i32) -> i32\n    let d: Cur{origin j} = Cur.init(h2(r))\n    let c: Cur{origin k} = Cur.init(d.item)\n        origin k == j\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    return d.item@follow", "PrerequisiteUnavailable_Kd 2:28")] // PLAN G3687
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let d: Cur{origin j} = Cur.init(h2(n@ref))\n    let c: Cur{origin k} = Cur.init(d.item)\n        origin k == j\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    n = 5\n    return d.item@follow", "PrerequisiteUnavailable_Kd 3:28")]
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let d: Cur{origin j} = Cur.init(h2(n@ref))\n    let c: ref/i32 = d.item\n        origin c == j\n    func h1(v: ref{c}/i32) -> i32 => 0\n    func h2(v: ref{c}/i32) -> ref{c}/i32 => v\n    n = 5\n    return d.item@follow", "PrerequisiteUnavailable_Kd 3:28")]
    [InlineData("func g() -> i32\n    var n: i32 = 2\n    let d: Cur{origin j} = Cur.init(h2(n@ref))\n    let c: (Cur{origin k}, Option<Cur{j}>) = (Cur.init(d.item), .None)\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    n = 5\n    return d.item@follow", "PrerequisiteUnavailable_Kd 3:28")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = h(r)\n    func h(v: ref{k}/i32) -> Cur{k} => Cur.init(v)\n    return 0", "PrerequisiteUnavailable_Kd 2:28")] // PLAN G3687
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = h(r)\n        origin k == r\n    func h(v: ref{k}/i32) -> Cur{k} => Cur.init(v)\n    return 0", "PrerequisiteUnavailable_Kd 2:28")] // PLAN G3687
    [InlineData("func g(r: ref/i32) -> i32\n    let c: (Option<Cur{origin k}>, i32) = (.Some(Cur.init(r)), h(r))\n    func h(v: ref{k}/i32) -> i32 => v@follow\n    return c.1", "PrerequisiteUnavailable_Kd 2:43")] // PLAN G3687
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(h2(r))\n        origin k == r\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    return c.item@follow", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(h2(y))\n        origin k == r\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func h2(v: ref{k}/i32) -> ref{k}/i32 => v\n    return c.item@follow", "UnprovenOriginRelation_Kd 2:40")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: ref{r}/i32 = h2(r)\n    func h1(v: ref{c}/i32) -> i32 => 0\n    func h2(v: ref{c}/i32) -> ref{c}/i32 => v\n    return c@follow", "")]
    [InlineData("func g(r: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(pick(r))\n        origin k == r\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func pick(v: ref/i32) -> ref{v}/i32 => v\n    func pick(v: ref{k}/i32, n: i32) -> ref{k}/i32 => v\n    return c.item@follow", "")]
    [InlineData("func g(r: ref/i32, y: ref/i32) -> i32\n    let c: Cur{origin k} = Cur.init(pick(r))\n        origin k == y\n    func h1(v: ref{k}/i32) -> i32 => 0\n    func pick(v: ref/i32) -> ref{v}/i32 => v\n    func pick(v: ref{k}/i32, n: i32) -> ref{k}/i32 => v\n    return c.item@follow", "UnprovenOriginRelation_Kd 2:28")]
    public void AnOpenVariableStaysInItsLocal(string source, string records) => Assert.Equal(records, Placed(source, Copied));

    // SPEC 15.3.4: a Constraint of a function, a struct or an enum declares one Origin, visible in the declaration's clauses and body, in every fragment
    // and nested Type, in any order. A relation fixes it; without one it is quantified, and no finite Origin flows into it. It is declared once and hides nothing:
    // a Name that is refused is one record, which the clause and its declaration rest on (SPEC 23.1.2).
    [Theory]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == y\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k == y\n    let z: ref{k}/i32 = y\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    origin k == y\n    let z: ref{k}/i32 = y\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k outlives y\n    let z: ref{k}/i32 = y\n    return 0", "UnprovenOriginRelation_Kd 5:25")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    let z: ref{k}/i32 = y\n    return 0", "UnprovenOriginRelation_Kd 4:25")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return f(v)", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0\nfunc g<U>(u: ref/U, y: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is Cur{y}\n    return f(u, y)", "UnprovenConstraint_Kd 8:12")]
    [InlineData("func f<T, U>(v: ref/T, u: ref/U, y: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is ref{k}/i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k == y\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: origin j, b: origin k}\n    origin j == k\n    origin k == y\n    let z: ref{j}/i32 = y\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: origin j, b: origin k}\n    origin y outlives j\n    origin y outlives k\n    let z: ref{j and k}/i32 = y\n    return 0", "")]
    [InlineData("func f<T, U>(v: ref/T, u: ref/U, y: ref/i32) -> i32\n    T is Src\n    U is Src\n    T.(Src).Item is Cur{origin k}\n    U.(Src).Item is Cur{origin k}\n    return 0", "DuplicateBinding_Kd 5:32")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: origin k, b: origin k}\n    return 0", "DuplicateBinding_Kd 3:49")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin y}\n    return 0", "DuplicateBinding_Kd 3:32")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32, z: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin y}\n    origin y outlives z\n    return 0", "DuplicateBinding_Kd 3:32")]
    [InlineData("struct W {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public func m<T>(self: ref/Self, v: ref/T) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin h}\n        return 0", "DuplicateBinding_Kd 6:36")]
    [InlineData("struct H<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    public let w: ref{h}/i32\n    public func m<U>(self: ref/Self, u: U) -> i32\n        U is ref{s}/i32\n        return 0\n    public func go(self: ref/Self, y: ref/i32) -> i32 => self.m(self.w)", "")]
    [InlineData("struct H<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    public let w: ref{h}/i32\n    public func m<U>(self: ref/Self, u: U) -> i32\n        U is ref{s}/i32\n        return 0\n    public func go(self: ref/Self, y: ref/i32) -> i32 => self.m(y)", "UnprovenConstraint_Kd 9:58")]
    [InlineData("struct H<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    public let w: ref{h}/i32\nstruct H<T> {origin h}\n    public func item(self: ref/Self) -> ref{s}/i32 => self.w", "")]
    [InlineData("struct H<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    public let w: ref{h}/i32\n    public struct In\n        public let v: ref{s}/i32", "")]
    [InlineData("struct G<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x", "")]
    [InlineData("struct G<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x\nfunc u<V>(g: ref/G<V>, x: ref/i32) -> i32\n    V is Src\n    V.(Src).Item is Cur{x}\n    let z = g.m(x)\n    return 0", "UnprovenConstraint_Kd 7:18 | UnprovenConstraint_Kd 10:13 | UnprovenOriginRelation_Kd 10:17")]
    [InlineData("struct G<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, x: ref/i32) -> ref{j}/i32 => x", "UnprovenOriginRelation_Kd 6:64")]
    [InlineData("struct G<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let n: i32\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{static}/i32 => x", "UnprovenOriginRelation_Kd 5:72")]
    [InlineData("struct H<T> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{h}/i32\n    public struct In {origin j}\n        public let r: ref{j}/i32", "DuplicateBinding_Kd 5:12")]
    [InlineData("struct H<T> {origin j}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{j}/i32", "DuplicateBinding_Kd 3:32")]
    [InlineData("struct H<T> {origin j, origin h}\n    origin j outlives h\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{j}/i32\n    public let u: ref{h}/i32", "DuplicateBinding_Kd 4:32")]
    [InlineData("func f<T, U>(v: ref/T, u: ref/U, y: ref/i32) -> i32\n    T is ref{k}/i32\n    U is Src\n    U.(Src).Item is Cur{origin k}\n    origin k == y\n    let z: T = y\n    return 0", "")]
    [InlineData("func outer(a: ref/i32) -> i32\n    let q = a\n    func inner<T>(v: ref/T, x: ref{q}/i32, y: ref/i32) -> i32\n        origin k == y\n        T is Src\n        T.(Src).Item is Cur{origin k}\n        let z: ref{k}/i32 = y\n        return 0\n    return 0", "")]
    [InlineData("func outer(a: ref/i32) -> i32\n    let q = a\n    func inner<T>(v: ref/T, x: ref{q}/i32, y: ref/i32) -> i32\n        origin k == y\n        T is Src\n        T.(Src).Item is Cur{origin k}\n        let z: ref{k}/i32 = x\n        return 0\n    return 0", "UnprovenOriginRelation_Kd 7:29")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32, x: T.(Src).Item) -> i32\n    origin k == y\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    let z: ref{y}/i32 = x.item\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32, x: T.(Src).Item) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    let z: ref{y}/i32 = x.item\n    return 0", "UnprovenOriginRelation_Kd 4:25")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k == y\n    func in(x: ref{k}/i32) -> ref{k}/i32 => x\n    let z = in(y)\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    func in(x: ref{k}/i32) -> ref{k}/i32 => x\n    let z = in(y)\n    return 0", "UnprovenOriginRelation_Kd 5:16")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k outlives y\n    func in(x: ref{k}/i32) -> ref{k}/i32 => x\n    let z = in(y)\n    return 0", "UnprovenOriginRelation_Kd 6:16")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    origin k == y\n    let c = func (x: ref{k}/i32) -> ref{k}/i32 => x\n    let z = c(y)\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    let c = func (x: ref{k}/i32) -> ref{k}/i32 => x\n    let z = c(y)\n    return 0", "UnprovenOriginRelation_Kd 5:15")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    func in<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is Cur{origin k}\n        return 0\n    return in(v)", "DuplicateBinding_Kd 6:36")]
    [InlineData("contract Picks\n    func pick<T>(self: ref/Self, v: ref/T, y: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin k}\nstruct P\n    Self is Picks\n    public func pick<T>(self: ref/Self, v: ref/T, y: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{y}\n        return 0", "UnprovenConstraint_Kd 6:5")]
    [InlineData("contract Picks\n    func pick<T>(self: ref/Self, v: ref/T, y: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{y}\nstruct P\n    Self is Picks\n    public func pick<T>(self: ref/Self, v: ref/T, y: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin k}\n        return 0", "UnprovenConstraint_Kd 6:5")]
    public void AConstraintDeclaresOneOrigin(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.4: a Name that a function's Constraint declares and its own input or result names is an Origin of the signature, which each call supplies.
    [Theory]
    [InlineData("func f<T>(v: ref/T, y: ref{k}/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0\nfunc g<U>(u: ref/U, y: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is Cur{y}\n    return f(u, y)", "")]
    [InlineData("func f<T>(v: ref/T, y: ref{k}/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0\nfunc g<U>(u: ref/U, y: ref/i32, z: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is Cur{y}\n    return f(u, z)", "UnprovenConstraint_Kd 8:12")]
    [InlineData("func f<T>(v: ref/T) -> Option<ref{k}/i32>\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return .None", "")]
    [InlineData("func f<T>(v: ref/T, y: ref{origin k}/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return 0", "DuplicateBinding_Kd 3:32")]
    [InlineData("contract Picks\n    func pick<T>(self: ref/Self, v: ref/T, y: ref{k}/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin k}\nstruct P\n    Self is Picks\n    public func pick<T>(self: ref/Self, v: ref/T, y: ref{j}/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin j}\n        return 0", "")]
    [InlineData("contract Picks\n    func pick<T>(self: ref/Self, v: ref/T, y: ref{k}/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{origin k}\nstruct P\n    Self is Picks\n    public func pick<T>(self: ref/Self, v: ref/T, y: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is Cur{static}\n        return 0", "UnprovenConstraint_Kd 6:5")]
    [InlineData("struct G<T>\n    public let n: i32\n    public init(v: ref/T, y: ref{k}/i32)\n        T is Src\n        T.(Src).Item is Cur{origin k}\n        self.n = 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32, z: ref{y}/i32) -> i32\n    T is Src\n    T.(Src).Item is Cur{origin y}\n    return 0", "DuplicateBinding_Kd 3:32")]
    [InlineData("struct One {origin o}\n    Self is Src\n    associate Item is Cur{o}\n    public let v: ref{o}/i32\n    public init(v: ref{o}/i32) => self.v = v\nfunc f<T>(v: ref/T, y: ref{k}/i32) -> ref{k}/i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return y\nfunc run(a: ref/i32) -> i32\n    let o = One.init(a)\n    return f(o@ref, a)@follow", "")]
    [InlineData("struct One {origin o}\n    Self is Src\n    associate Item is Cur{o}\n    public let v: ref{o}/i32\n    public init(v: ref{o}/i32) => self.v = v\nfunc f<T>(v: ref/T, y: ref{k}/i32) -> ref{k}/i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return y\nfunc run(a: ref/i32) -> ref{a}/i32\n    let b = 5\n    let o = One.init(a)\n    return f(o@ref, b@ref)", "UnprovenConstraint_Kd 13:12 | UnsatisfiedOriginRelation_Kd 13:12")]
    [InlineData("struct One {origin o}\n    Self is Src\n    associate Item is Cur{o}\n    public let v: ref{o}/i32\n    public init(v: ref{o}/i32) => self.v = v\nfunc f<T>(v: ref/T, y: ref{k}/i32) -> ref{k}/i32\n    T is Src\n    T.(Src).Item is Cur{origin k}\n    return y\nfunc run(a: ref/i32) -> ref{static}/i32\n    let o = One.init(a)\n    return f(o@ref, a)", "UnprovenOriginRelation_Kd 12:12")]
    [InlineData("func f<T, U>(v: ref/T, u: ref/U, y: ref/i32) -> i32\n    T is Src\n    U is Src\n    T.(Src).Item is raw{origin a}/i32\n    U.(Src).Item is Cur{origin a}\n    origin a == y\n    return 0", "InvalidConstraint_Kd 1:6 | InvalidOriginBinding_Kd 4:21")]
    [InlineData("open struct Bas {origin b}\n    public init() => ()\nstruct H<T> {origin h} : Bas{origin a}\n    T is Src\n    T.(Src).Item is Cur{origin a}\n    origin a == h\n    public let w: ref{h}/i32\n    public init(w: ref{h}/i32) : base()\n        self.w = w\n    public func m(self: ref/Self) -> ref{a}/i32 => self.w", "InvalidOriginBinding_Kd 3:37")]
    public void ANameOfTheSignatureIsItsOrigin(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.4, 8.5.3: a `when` list and its conformance's Contract reference declare for the conformance: its other conditions and the members and
    // specifications of its block see the Origin, no other member does. It is quantified, so a use proves such a condition for every choice. No clause
    // relates it there (SPEC F.6).
    [Theory]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n    Self is Shown when U is Cur{origin m}", "")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is ref{m}/i32", "MissingOriginBinding_Kd 3:34")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}, U is ref{m}/i32", "")]
    [InlineData("func need<X>(x: ref/X) -> i32\n    X is Marker\n    return 0\nstruct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\nfunc g(q: ref/Q<Cur{origin x}, i32>) -> i32 => need(q)", "UnprovenConstraint_Kd 7:48")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        public func g(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y", "")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n    public func g(self: ref/Self, y: ref{m}/i32) -> i32 => 0", "MissingOriginBinding_Kd 4:42")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Src when T is Cur{origin m}\n        associate Item is ref{m}/i32", "")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Pass when T is Cur{origin m}\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref/i32) -> ref{m}/i32 => y", "UnprovenOriginRelation_Kd 8:71")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Pass when T is Cur{origin m}\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y\nfunc use<T>(q: ref/Q<T>, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is i32\n    let z = q.take(y)\n    return 0", "UnprovenConstraint_Kd 12:13 | UnprovenOriginRelation_Kd 12:20")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        public func g(self: ref/Self, y: ref/i32) -> i32\n            origin m == y\n            let z: ref{m}/i32 = y\n            return 0", "")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        public func g(self: ref/Self, y: ref/i32) -> ref{m}/i32\n            origin y outlives m\n            return y", "")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        public func g(self: ref/Self, y: ref/i32) -> ref{m}/i32\n            origin m outlives y\n            return y", "UnprovenOriginRelation_Kd 6:20")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin h}", "DuplicateBinding_Kd 3:41")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is raw{origin a}/i32, U is Cur{origin a}\n        public func g(self: ref/Self, y: ref{a}/i32) -> ref{a}/i32 => y", "InvalidConstraint_Kd 3:5 | InvalidOriginBinding_Kd 3:30")]
    [InlineData("struct H<T, U> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{h}/i32\n    Self is Marker when U is Cur{origin j}", "DuplicateBinding_Kd 5:41")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin m}> when T is Marker", "")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Cur{origin h}> when T is Marker", "DuplicateBinding_Kd 3:26")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Pass when T is Cur{origin m}\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{origin p}/i32) -> ref{p}/i32 => y", "")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        origin m == h", "MisplacedSyntax_Kd 4:9")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        public func g(self: ref/Self) -> i32 => 0\n        origin m == h", "DeclarationOrderWarning_Kd 5:9 | MisplacedSyntax_Kd 5:9")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Cur{origin m}\n        origin m == h\n        origin h outlives m", "MisplacedSyntax_Kd 4:9 | MisplacedSyntax_Kd 5:9")]
    [InlineData("enum Q<T> {origin h}\n    One(ref{h}/i32)\n    Self is Marker when T is Marker\n        origin h outlives h", "MisplacedSyntax_Kd 4:9")]
    public void AWhenListsOriginIsItsOwn(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.4: a Contract-wide clause and an associated-Type requirement declare for themselves; an open name there is unsupported
    // (AnOpenOriginOfAnAssociatedTypeIsUnsupported).
    [Theory]
    [InlineData("contract Lens\n    associate Item\n    Self.Item is Cur{origin n}", "Unsupported_Kd 3:29")]
    [InlineData("contract Lens\n    associate Item\n    Self.Item is Cur{origin n}\n    func read(self: ref/Self) -> ref{n}/i32", "Unsupported_Kd 3:29 | MissingOriginBinding_Kd 4:38")]
    [InlineData("contract Lens\n    associate Item\n    associate Other\n    Self.Item is Cur{origin n}\n    Self.Other is Cur{origin n}", "Unsupported_Kd 4:29 | Unsupported_Kd 5:30")]
    [InlineData("contract L\n    associate Item is Cur{origin k}", "Unsupported_Kd 2:34")]
    [InlineData("contract L\n    associate Item is Cur{origin k}\n    func m(self: ref/Self) -> ref{k}/i32", "Unsupported_Kd 2:34 | MissingOriginBinding_Kd 3:35")]
    [InlineData("struct W {origin w}\n    Self is K<Cur{origin p}>\n    public let v: ref{w}/i32", "")]
    public void AContractsClauseDeclaresItsOwn(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.2, 15.3.4: storage names an Origin that a Constraint declares only where a relation makes it public; a hidden one is an Error at its entry.
    [Theory]
    [InlineData("struct H<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    public let w: ref{s}/i32\n    public func get(self: ref/Self) -> ref{s}/i32 => self.w", "")]
    [InlineData("struct H<T> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{j}/i32", "InvalidOriginBinding_Kd 4:23")]
    [InlineData("struct H<T> {origin h}\n    origin j outlives h\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: Cur{j}", "InvalidOriginBinding_Kd 5:23")]
    [InlineData("struct H<T> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: Cur{j}", "InvalidOriginBinding_Kd 4:23")]
    [InlineData("struct H<T> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: Cur{j and h}\n    public let g: (ref{j}/i32) -> i32", "InvalidOriginBinding_Kd 4:23 | InvalidOriginBinding_Kd 5:24")]
    [InlineData("enum E<T> {origin h}\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}\n    One(ref{s}/i32)\n    Two", "")]
    [InlineData("enum E<T> {origin h}\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    One(Option<Cur{j}>)\n    Two", "InvalidOriginBinding_Kd 4:20")]
    [InlineData("open struct Base<X>\n    public let n: i32\nstruct D<T> {origin h} : Base<ref{s}/i32>\n    origin s == h\n    T is Src\n    T.(Src).Item is Cur{origin s}", "")]
    [InlineData("open struct Base<X>\n    public let n: i32\nstruct D<T> {origin h} : Base<Cur{j}>\n    T is Src\n    T.(Src).Item is Cur{origin j}", "InvalidOriginBinding_Kd 3:35")]
    [InlineData("struct H<T>\n    origin j == static\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public let w: ref{j}/i32", "")]
    [InlineData("struct W {origin w}\n    Self is K<Cur{origin p}>\n    origin p == w\n    public let v: ref{p}/i32", "")]
    public void StorageHidesAConstraintsOrigin(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 8.10, 15.3.4: a Callable bound writes and declares Origins as a Function Type does. Each is fixed for every call: a declared one that nothing
    // fixes is every choice, for whoever supplies the callable or a value of its input, and picks none.
    [Theory]
    [InlineData("func f<F>(g: ref/F) -> i32\n    F is Callable<(Cur{origin k}) -> i32>\n    return 0", "")]
    [InlineData("func f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    return g(x)", "UnprovenOriginRelation_Kd 3:14")]
    [InlineData("func f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    origin k == x\n    return g(x)", "")]
    [InlineData("func count(x: ref/i32) -> i32 => x@follow\nfunc f<F>(g: ref/F, x: ref{k}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    return g(x)\nfunc run(x: ref/i32) -> i32\n    let c = count\n    return f(c@ref, x)", "")]
    [InlineData("func pick(c: Cur{static}) -> i32 => c.item@follow\nfunc f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(Cur{x}) -> i32>\n    return g(Cur.init(x))\nfunc run(x: ref/i32) -> i32\n    let c = pick\n    return f(c@ref, x)", "UnprovenConstraint_Kd 7:14")]
    [InlineData("func any(c: Cur) -> i32 => c.item@follow\nfunc f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(Cur{x}) -> i32>\n    return g(Cur.init(x))\nfunc run(x: ref/i32) -> i32\n    let c = any\n    return f(c@ref, x)", "")]
    [InlineData("func pick(c: ref{static}/i32) -> i32 => c@follow\nfunc f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    origin k == x\n    return g(x)\nfunc run(x: ref/i32) -> i32\n    let c = pick\n    return f(c@ref, x)", "UnprovenConstraint_Kd 8:14")]
    [InlineData("func any(c: ref/i32) -> i32 => c@follow\nfunc f<F>(g: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    origin k == x\n    return g(x)\nfunc run(x: ref/i32) -> i32\n    let c = any\n    return f(c@ref, x)", "")]
    [InlineData("func pick(x: ref{static}/i32) -> i32 => x@follow\nfunc f<F>(g: ref/F) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    return 0\nfunc run() -> i32\n    let c = pick\n    return f(c@ref)", "UnprovenConstraint_Kd 7:14")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x\n    public func call(self: ref/Self, x: ref{j}/i32) -> i32 => self.f(x)\nfunc u(a: ref{static}/i32) -> i32\n    let g = G.init(one)\n    return g.m(a)@follow", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x\n    public func call(self: ref/Self, x: ref{j}/i32) -> i32 => self.f(x)\nfunc u(a: ref/i32) -> i32\n    let g = G.init(one)\n    return g.m(a)@follow", "UnprovenOriginRelation_Kd 13:16")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    public func m(self: ref/Self, x: ref{j}/i32) -> ref{j}/i32 => x\n    public func call(self: ref/Self, x: ref{j}/i32) -> i32 => self.f(x)\nfunc u(a: ref{static}/i32) -> ref{static}/i32\n    let g = G.init(one)\n    return g.m(a)", "UnprovenOriginRelation_Kd 13:12")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F> {origin h}\n    origin j == h\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let v: ref{j}/i32\n    public let f: F\n    public init(v: ref{h}/i32, f: F)\n        self.v = v\n        self.f = f@move\n    public func go(self: ref/Self) -> i32 => self.f(self.v)\nfunc u(a: ref/i32) -> i32\n    let g = G.init(a, one)\n    return g.go()", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let v: ref{j}/i32", "InvalidOriginBinding_Kd 7:23")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct G<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public let n: i32\n    public init(f: ref/F, x: ref{j}/i32) => self.n = f@follow(x)\nfunc u(a: ref/i32) -> i32\n    let g = G.init(one@ref, a)\n    return g.n", "UnprovenOriginRelation_Kd 10:29")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{static}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    let z = f(y)\n    return 0\nfunc u(s: ref{static}/i32) -> i32 => app(id, s)", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{static}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    let z = f(y)\n    return 0\nfunc u(s: ref{static}/i32) -> i32 => app(pick, s)", "UnprovenConstraint_Kd 9:42")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{static}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    let z = f(y)\n    return 0", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    let z = f(y)\n    return 0", "UnprovenOriginRelation_Kd 7:15")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{static}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    let z: ref{static}/i32 = f(y)\n    return 0", "UnprovenOriginRelation_Kd 7:30")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{k}/i32) -> ref{k}/i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    return f(y)\nfunc run(a: ref/i32) -> ref{a}/i32 => app(id, a)", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{k}/i32) -> ref{k}/i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    return f(y)\nfunc run(a: ref/i32) -> ref{a}/i32\n    let n = 5\n    return app(id, n@ref)", "UnsatisfiedOriginRelation_Kd 10:12")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{k}/i32) -> ref{k}/i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    return f(y)\nfunc run(a: ref{static}/i32) -> ref{static}/i32 => app(pick, a)", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc app<F>(f: F, y: ref{k}/i32) -> ref{k}/i32\n    F is Callable<(ref{origin k}/i32) -> ref{k}/i32>\n    return f(y)\nfunc run(a: ref/i32) -> ref{a}/i32 => app(pick, a)", "UnprovenConstraint_Kd 8:43")]
    [InlineData("func put(slot: uniq/ref{origin a}/i32) => ()\nfunc app<F>(f: F, s: ref{static}/i32) -> i32\n    F is Callable<(uniq/ref{origin k}/i32) -> ()>\n    var c: ref{k}/i32 = s\n    f(c@uniq)\n    return c@follow\nfunc u(s: ref{static}/i32) -> i32 => app(put, s)", "")]
    [InlineData("func put(slot: uniq/ref{origin a}/i32) => ()\nfunc app<F>(f: F, s: ref{static}/i32, y: ref/i32) -> i32\n    F is Callable<(uniq/ref{origin k}/i32) -> ()>\n    var c: ref{k}/i32 = s\n    f(c@uniq)\n    c = y\n    return 0", "UnprovenOriginRelation_Kd 6:9")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc need<X>(x: ref/X) -> i32\n    X is Marker\n    return 0\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\nfunc call(q: ref/Q<(ref/i32) -> i32>) -> i32 => need(q)", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nfunc need<X>(x: ref/X) -> i32\n    X is Marker\n    return 0\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\nfunc call(q: ref/Q<(ref{static}/i32) -> i32>) -> i32 => need(q)", "UnprovenConstraint_Kd 11:62")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\n        public func g(self: ref/Self, y: ref/i32) -> ref{m}/i32\n            origin y outlives m\n            return y\nfunc call(q: ref/Q<(ref/i32) -> i32>, y: ref{static}/i32) -> i32\n    let z = q.g(y)\n    return 0", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\n        public func g(self: ref/Self, y: ref/i32) -> ref{m}/i32\n            origin m == y\n            return y\nfunc call(q: ref/Q<(ref/i32) -> i32>, y: ref/i32) -> i32\n    let z = q.g(y)\n    return 0", "UnprovenOriginRelation_Kd 12:17")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\n        public func g(self: ref/Self, y: ref/i32) -> i32\n            origin m outlives y\n            return 0\nfunc call(q: ref/Q<(ref/i32) -> i32>, y: ref/i32) -> i32\n    let z = q.g(y)\n    return 0", "")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\n        public func g(self: ref/Self, y: ref/i32, w: ref{m}/i32) -> ref{y}/i32\n            origin m outlives y\n            return w\nfunc call(q: ref/Q<(ref/i32) -> i32>, y: ref/i32, s: ref{static}/i32) -> ref{y}/i32 => q.g(y, s)", "UnprovenOriginRelation_Kd 11:88")]
    [InlineData("func one(x: ref/i32) -> i32 => x@follow\nfunc id(x: ref{origin a}/i32) -> ref{a}/i32 => x\nfunc pick(x: ref{static}/i32) -> ref{static}/i32 => x\nfunc onestat(x: ref{static}/i32) -> i32 => x@follow\nstruct Q<T>\n    public init() => ()\n    Self is Marker when T is Callable<(ref{origin m}/i32) -> i32>\n        public func g(self: ref/Self, y: ref/i32, w: ref{m}/i32) -> ref{y}/i32\n            origin m == y\n            return w\nfunc call(q: ref/Q<(ref/i32) -> i32>, y: ref/i32, s: ref{static}/i32) -> ref{static}/i32 => q.g(s, s)", "UnprovenOriginRelation_Kd 11:93")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T>\n    public init() => ()\n    Self is Pass when T is Callable<(ref{origin m}/i32) -> i32>\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y\nfunc thru<X>(x: ref/X, y: X.(Pass).Item) -> X.(Pass).Item\n    X is Pass\n    return x.take(y@move)\nfunc use(q: ref/Q<(ref/i32) -> i32>, y: ref{static}/i32) -> i32 => thru(q, y)@follow", "")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T>\n    public init() => ()\n    Self is Pass when T is Callable<(ref{origin m}/i32) -> i32>\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y\nfunc thru<X>(x: ref/X, y: X.(Pass).Item) -> X.(Pass).Item\n    X is Pass\n    return x.take(y@move)\nfunc use(q: ref/Q<(ref/i32) -> i32>, y: ref/i32) -> i32 => thru(q, y)@follow", "UnprovenOriginRelation_Kd 12:68")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T>\n    public init() => ()\n    Self is Pass when T is Callable<(ref{origin m}/i32) -> i32>\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y\nfunc thru<X>(x: ref/X, y: X.(Pass).Item) -> X.(Pass).Item\n    X is Pass\n    return x.take(y@move)\nfunc use(q: ref/Q<(ref/i32) -> i32>, y: ref{static}/i32) -> ref{static}/i32 => thru(q, y)", "UnprovenOriginRelation_Kd 12:80")]
    [InlineData("contract Pass\n    associate Item\n    func take(self: ref/Self, y: Self.Item) -> Self.Item\nstruct Q<T>\n    public init() => ()\n    Self is Pass when T is Callable<(ref{origin m}/i32) -> i32>\n        associate Item is ref{m}/i32\n        public func take(self: ref/Self, y: ref{m}/i32) -> ref{m}/i32 => y\nfunc thru<X>(x: ref/X, y: X.(Pass).Item) -> X.(Pass).Item\n    X is Pass\n    return x.take(y@move)\nfunc use(q: ref/Q<(ref/i32) -> i32>, y: ref/i32) -> ref{y}/i32 => thru(q, y)", "UnprovenOriginRelation_Kd 12:67 | UnprovenOriginRelation_Kd 12:75")]
    [InlineData("func app<F>(f: ref/F, y: ref{static}/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    let c = func [f] (x: ref{k}/i32) -> i32 => f@follow(x)\n    let z = c(y)\n    return 0", "")]
    [InlineData("func app<F>(f: ref/F, y: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    let c = func [f] (x: ref{k}/i32) -> i32 => f@follow(x)\n    let z = c(y)\n    return 0", "UnprovenOriginRelation_Kd 4:15")]
    [InlineData("func app<F>(f: ref/F, y: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    let c = func [f, y] () -> i32 => f@follow(y)\n    let z = c()\n    return 0", "UnprovenOriginRelation_Kd 3:47")]
    [InlineData("func app<F>(f: ref/F, y: ref/i32) -> i32\n    F is Callable<(ref{origin k}/i32) -> i32>\n    let c = func [y] () -> ref{k}/i32 => y\n    let z = c()\n    return 0", "UnprovenOriginRelation_Kd 3:42")]
    [InlineData("contract Runs\n    func run<F>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\n        F is Callable<(ref{y}/i32) -> i32>\nstruct R\n    Self is Runs\n    public func run<F>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\n        F is Callable<(ref{y}/i32) -> i32>\n        return 0", "")]
    [InlineData("contract Runs\n    func run<F>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\n        F is Callable<(ref{y}/i32) -> i32>\nstruct R\n    Self is Runs\n    public func run<F>(self: ref/Self, f: ref/F, y: ref/i32) -> i32\n        F is Callable<(ref{origin k}/i32) -> i32>\n        return 0", "UnprovenConstraint_Kd 5:5")]
    public void ACallableBoundWritesOrigins(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.4.2, 15.3.1: a slot that the braces of a Type's own name leave unwritten in a Constraint is quantified, each at each place, as a declared Origin
    // that nothing names. An inherited slot, a Type without braces and a conforming Type's specification need complete information.
    [Theory]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: y}\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair{a: y}>\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{b: origin k}\n    origin k == y\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: y, b: y}\n    return 0\nfunc g<U>(u: ref/U, y: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is Pair{a: y, b: y}\n    return f(u, y)", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: y}\n    return 0\nfunc g<U>(u: ref/U, y: ref/i32) -> i32\n    U is Src\n    U.(Src).Item is Pair{a: y, b: y}\n    return f(u, y)", "UnprovenConstraint_Kd 8:12")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is Pair{a: y}\n    return 0\nfunc g(a: ref/i32, s: ref{static}/i32) -> i32 => f(Pair.init(a, a), a, s)", "UnprovenConstraint_Kd 4:50")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is Pair{a: y}\n    return 0\nfunc g(a: ref/i32, s: ref{static}/i32) -> i32 => f(Pair.init(a, s), a, s)", "UnprovenConstraint_Kd 4:50")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> ref{y}/i32\n    T is Pair{a: y}\n    return p.left", "")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> ref{y}/i32\n    T is Pair{a: y}\n    return p.right", "UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> ref{static}/i32\n    T is Pair{a: y}\n    return p.right", "UnprovenOriginRelation_Kd 3:12")]
    [InlineData("func f<T>(p: uniq/T, y: ref/i32, s: ref{static}/i32)\n    T is Pair{a: y}\n    p@follow = Pair.init(y, s)", "")]
    [InlineData("func f<T>(p: uniq/T, y: ref/i32, s: ref{static}/i32)\n    T is Pair{a: y}\n    p@follow = Pair.init(y, y)", "UnprovenOriginRelation_Kd 3:16")]
    [InlineData("func f<T, U>(t: T, u: U, y: ref/i32) -> i32\n    T is Pair{a: y}\n    U is Pair{a: y}\n    let z: T = u@move\n    return 0", "UnprovenOriginRelation_Kd 4:16")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is owner/(Pair{a: y})\n    return 0", "")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is obj/Pair{a: y}\n    return 0", "")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is ref{y}/Pair{a: y}\n    return 0", "")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is ref/Pair{a: y}\n    return 0", "InvalidConstraint_Kd 1:6 | MissingOriginBinding_Kd 2:10")]
    [InlineData("func f<T>(p: T, y: ref/i32, s: ref{static}/i32) -> i32\n    T is Box<Box<Pair{b: y}>>\n    return 0", "")]
    [InlineData("func f<F>(g: F, y: ref/i32) -> ref{static}/i32\n    F is Callable<() -> Pair{a: y}>\n    let p = g()\n    return p.right", "")]
    [InlineData("struct W {origin w}\n    Self is K<Pair{a: w}>\n    public let v: ref{w}/i32", "")]
    [InlineData("struct Q<T, U> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Pair{a: h}", "")]
    [InlineData("struct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is K<Pair{a: h}> when T is Marker", "")]
    [InlineData("func need<X>(x: ref/X) -> i32\n    X is Marker\n    return 0\nstruct Q<T> {origin h}\n    public let r: ref{h}/i32\n    Self is Marker when T is Pair{a: h}\nfunc g(q: ref/Q<Pair{a: origin x, b: x}>{x}) -> i32 => need(q)", "UnprovenConstraint_Kd 7:56")]
    [InlineData("struct H<T> {origin h}\n    T is Pair{a: h}\n    public let r: ref{h}/i32\n    public func get(self: ref/Self, p: T) -> ref{h}/i32 => p.left", "")]
    [InlineData("struct H<T> {origin h}\n    T is Pair{a: h}\n    public let r: ref{h}/i32\n    public func get(self: ref/Self, p: T) -> ref{h}/i32 => p.right", "UnprovenOriginRelation_Kd 4:60")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: y}\n    func in(p: T.(Src).Item) -> ref{y}/i32 => p.left\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair{a: y}\n    func in(p: T.(Src).Item) -> ref{y}/i32 => p.right\n    return 0", "UnprovenOriginRelation_Kd 4:47")]
    [InlineData("struct G<T>\n    public let n: i32\n    public init(v: T, y: ref/i32)\n        T is Pair{a: y}\n        self.n = v.right@follow", "")]
    [InlineData("struct R\n    Self is Src\n    associate Item is Pair{a: static}", "MissingOriginBinding_Kd 3:23")]
    [InlineData("struct R<T> {origin h}\n    T is Src\n    T.(Src).Item is Pair{a: h}\n    public let w: ref{h}/i32\n    public let x: T.(Src).Item", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Pair\n    return 0", "InvalidConstraint_Kd 1:6 | MissingOriginBinding_Kd 3:21")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair>\n    return 0", "InvalidConstraint_Kd 1:6 | MissingOriginBinding_Kd 3:25")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Own {origin i}\n        public let n: ref{i}/i32\n        public let m: ref{o}/i32\n        public init(n: ref{i}/i32, m: ref{o}/i32)\n            self.n = n\n            self.m = m\nfunc f<T>(v: ref/T, y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Outer.Own{y}\n    return 0", "InvalidConstraint_Kd 10:6 | InvalidConstraint_Kd 12:21 | MissingOriginBinding_Kd 12:21")]
    [InlineData("contract L\n    associate Item is Cur", "InvalidConstraint_Kd 1:1 | MissingOriginBinding_Kd 2:23")]
    public void AnUnwrittenSlotOfAConstraintIsQuantified(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.3.4: a use proves a clause for every choice of the Origins that it quantifies, where the declaration's relations hold at the use's own
    // Origins: a scope's relation, a use's Origin beside it or a premise about the declaration's own choice is none. SPEC 8.2.3: a premise of the scope,
    // inherited or stated through an identity, proves the clause that states the same.
    [Theory]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32) -> i32>\n    origin j outlives h\n    public let r: ref{h}/i32\nfunc f(o: ref/R<(ref{origin b}/i32) -> i32>{b}) => ()", "")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32) -> i32>\n    origin j outlives h\n    public let r: ref{h}/i32\nfunc f(p: ref/R<(ref{origin b}/i32) -> i32>{b}, o: ref/R<(ref{b}/i32) -> i32>{origin a}) => ()", "UnprovenConstraint_Kd 5:56")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32) -> i32>\n    origin j outlives h\n    public let r: ref{h}/i32\n    public func m(self: ref/Self, o: ref/R<(ref{h}/i32) -> i32>{origin a}) => ()", "UnprovenConstraint_Kd 5:42")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32, ref{origin k}/i32) -> i32>\n    origin j outlives k\n    origin k outlives h\n    public let r: ref{h}/i32\nfunc f(o: ref/R<(ref{origin a}/i32, ref{a}/i32) -> i32>{a}) => ()", "")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32, ref{origin k}/i32) -> i32>\n    origin j outlives k\n    public let r: ref{h}/i32\nfunc f(o: ref/R<(ref{origin a}/i32, ref{a}/i32) -> i32>{a}) => ()", "UnprovenConstraint_Kd 5:15")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32) -> ref{static}/i32>\n    origin j outlives h\n    public let r: ref{h}/i32\n    public func m(self: ref/Self, o: ref/R<F>{origin a}) -> i32\n        origin a outlives h\n        return 0", "")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin j}/i32) -> ref{static}/i32>\n    origin j outlives h\n    public let r: ref{h}/i32\n    public func m(self: ref/Self, o: ref/R<F>{origin a}) -> i32\n        return 0", "UnprovenConstraint_Kd 5:42")]
    [InlineData("struct H<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public func m<S>(self: ref/Self, o: ref/H<S>) -> i32\n        S is T\n        return 0", "")]
    [InlineData("struct H<T>\n    T is Src\n    T.(Src).Item is Cur{origin j}\n    public func m<S>(self: ref/Self, o: ref/H<S>) -> i32\n        S is Src\n        S.(Src).Item is Cur{j}\n        return 0", "UnprovenConstraint_Kd 4:45")]
    [InlineData("struct C<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public func m<S>(self: ref/Self, o: ref/C<S.(Src).Item>) -> i32\n        S is Src\n        S.(Src).Item is F\n        return 0", "")]
    [InlineData("struct C<F>\n    F is Callable<(ref{origin j}/i32) -> i32>\n    public func m<S>(self: ref/Self, o: ref/C<S.(Src).Item>) -> i32\n        S is Src\n        S.(Src).Item is (ref{j}/i32) -> i32\n        return 0", "UnprovenConstraint_Kd 3:45")]
    [InlineData("open struct B<T>\n    public init() => ()\n    public virtual func pick(self: objref/Self, n: i32) -> i32\n        T is K<Cur{origin k}>\n        return 0\nstruct D<T> : B<T>\n    public init() : base() => ()\n    override func pick(self: objref/Self, n: i32) -> i32\n        if n == 0 => return 0\n        return self.pick(n - 1)", "")]
    [InlineData("contract G\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct P {origin a, origin b}\n    Self is G\n    associate Item is Pair{a: a, b: b}\n    public let l: ref{a}/i32\n    public let r: ref{b}/i32\n    public init(l: ref{a}/i32, r: ref{b}/i32)\n        self.l = l\n        self.r = r\n    public func get(self: ref/Self) -> Pair{a: a, b: b} => Pair.init(self.l, self.r)\nfunc f<T>(t: ref/T, n: i32) -> i32\n    T is G\n    T.(G).Item is Pair{a: static}\n    let c = t.get()\n    let o = P.init(c.left, c.right)\n    return f(o@ref, n)", "UnprovenConstraint_Kd 18:12")]
    [InlineData("open struct B<T> {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public virtual func pick(self: objref/Self, o: objref/B<T>{origin x}, n: i32) -> i32\n        T is K<Cur{origin k}>\n        origin k outlives h\n        origin x == h\n        return 0\nstruct D<T> {origin g} : B<T>{g}\n    public init(r: ref{g}/i32) : base(r) => ()\n    override func pick(self: objref/Self, o: objref/B<T>, n: i32) -> i32\n        if n == 0 => return 0\n        return o.pick(o, n - 1)", "")]
    [InlineData("open struct B<T> {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public virtual func pick(self: objref/Self, o: objref/B<T>{origin x}, n: i32) -> i32\n        T is K<Cur{origin k}>\n        origin k outlives h\n        origin h outlives x\n        return 0\nstruct D<T> {origin g} : B<T>{g}\n    public init(r: ref{g}/i32) : base(r) => ()\n    override func pick(self: objref/Self, o: objref/B<T>, n: i32) -> i32\n        if n == 0 => return 0\n        return o.pick(o, n - 1)", "UnprovenConstraint_Kd 13:16")]
    [InlineData("contract Fm\n    associate V{origin a}\nstruct Wr<T>\n    T is Fm\n    Self is Fm\n    associate V{origin a} is T.(Fm).V{a}\nstruct Hd<T>\n    T is Fm\n    T.(Fm).V{j} is Cur{origin j}\n    public func see(self: ref/Self, o: ref/Hd<Wr<T>>) -> i32 => 9", "")]
    [InlineData("contract Fm\n    associate V{origin a}\nstruct Wr<T>\n    T is Fm\n    Self is Fm\n    associate V{origin a} is T.(Fm).V{a}\nstruct Hd<T>\n    T is Fm\n    T.(Fm).V{j} is Cur{origin j}\n    public func see(self: ref/Self, o: ref/Hd<Wr<Wr<T>>>) -> i32 => 9", "")]
    [InlineData("contract Fm\n    associate V{origin a}\nstruct Wr<T>\n    T is Fm\n    Self is Fm\n    associate V{origin a} is T.(Fm).V{a}\nstruct Hd<T>\n    T is Fm\n    T.(Fm).V{j} is Cur{origin j}\n    public func see(self: ref/Self, o: ref/Hd<Fx>) -> i32 => 9\nstruct Fx\n    Self is Fm\n    associate V{_} is Cur{static}", "UnprovenConstraint_Kd 10:44")]
    [InlineData("struct Hold {origin o}\n    Self is G\n    associate Item is Cur{o}\n    public let r: ref{o}/i32\n    public func get(self: ref/Self) -> Cur{o} => Cur.init(self.r)\ncontract G\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nfunc al<S>(s: ref/S, o: ref/Hold{origin a}, n: i32) -> i32\n    S is G\n    S.(G).Item is Cur{origin k}\n    origin a == k\n    if n == 0 => return 0\n    return al(o, o, n - 1)", "")]
    [InlineData("struct Hold {origin o}\n    Self is G\n    associate Item is Cur{o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public func get(self: ref/Self) -> Cur{o} => Cur.init(self.r)\ncontract G\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nfunc al<S>(s: ref/S, n: i32) -> i32\n    S is G\n    S.(G).Item is Cur{origin k}\n    if n == 0 => return 0\n    let h = Hold.init(s.get().item)\n    return al(h@ref, n - 1)", "UnprovenConstraint_Kd 15:12")]
    [InlineData("contract Ask<X>\n    X is Callable<(ref{origin n}/i32) -> i32>\nfunc w<T, A>(t: ref/T, a: ref/A) -> i32\n    T is Ask<A>\n    return 0\nfunc u<T, A>(t: ref/T, a: ref/A) -> i32\n    T is Ask<A>\n    return w(t, a)", "")]
    [InlineData("struct Dd<T>\n    T is Cur{origin j}\n    public func m(self: ref/Self, o: ref/Dd<T>) -> i32 => 0", "")]
    public void AQuantifiedOriginIsEveryChoiceAtAUse(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 7.7.1, 15.3.4: an omitted input of a Closure takes the Origin that the callee's Callable clause has there at the use; where the callee quantifies it,
    // it is a per-call Origin of the Closure's own, another one in a Closure inside its body, and no relation of the clause is a premise of the body. The
    // Origins of an omitted result are what the body gives (15.8.2); the proof of the clause, which has the relations, compares them. A parameter's own
    // Function Type has the one Origin that the call solves. A Case construction solves its Origins before its Closures take that signature, as a call does (15.6.4).
    [Theory]
    [InlineData("func each<F>(f: F, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    return f@move(s)\nfunc g(s: ref{static}/i32) -> i32 => each(func [] (v) => v@follow, s)", "")]
    [InlineData("func each<F>(f: F, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    return f@move(s)\nfunc g(l: uniq/ref{origin p}/i32, s: ref{static}/i32) -> i32\n    return each(func [l@move] (v)\n        l@follow = v\n        return 0\n    , s)", "UnprovenOriginRelation_Kd 6:20")]
    [InlineData("func each<F>(f: F, y: ref/i32, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    origin q outlives y\n    return f@move(s)\nfunc g(y: ref/i32, s: ref{static}/i32) -> i32 => each(func [] (v) => v@follow, y, s)", "")]
    [InlineData("func each<F>(f: F, y: ref{origin h}/i32, z: ref{h}/i32, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    origin q outlives h\n    return f@move(s)\nfunc g(y: ref/i32, z: ref/i32, s: ref{static}/i32) -> i32 => each(func [] (v) => v@follow, y, z, s)", "")]
    [InlineData("func each<F>(f: F, y: ref/i32, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    origin q outlives y\n    return f@move(s)\nfunc g(a: ref/i32, b: ref/i32, s: ref{static}/i32) -> i32\n    return each(func [a, b, s] (x) => each(func [x, a] (y) => (if a@follow > 1 => x else => y)@follow, b, s), a, s)", "")]
    [InlineData("struct R<F> {origin h}\n    F is Callable<(ref{origin q}/i32) -> i32>\n    origin q outlives h\n    public let f: F\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32, f: F)\n        self.r = r\n        self.f = f@move\nfunc g(a: ref/i32)\n    let r = R.init(a, func [] (x) => x@follow)", "")]
    [InlineData("func pair<F>(f: F, g: (ref{origin k}/i32) -> i32, v: ref{k}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    return g(v)\nfunc g(a: ref/i32) -> i32 => pair(func [] (x) => x@follow, func [] (y) => y@follow, a)", "")]
    [InlineData("contract Fm\n    associate V{origin a}\nstruct Id\n    Self is Fm\n    associate V{origin a} is Cur{a}\nstruct Hd<T>\n    T is Fm\n    T.(Fm).V{j} is Cur{origin j}\n    public func each<F>(self: ref/Self, f: F)\n        F is Callable<owner, (Cur{origin q}) -> ()>\n        ()\nfunc g(h: ref/Hd<Id>) => h.each(func [] (x) => ())", "")]
    [InlineData("struct Hd<T>\n    T is K<Cur{origin j}>\n    origin j outlives static\n    public func each<F>(self: ref/Self, f: F)\n        F is Callable<owner, (Cur{origin k}, Cur{j}) -> ()>\n        return\n    public func m(self: ref/Self) => self.each(func [] (a, b) => ())", "")]
    [InlineData("struct Hd<T>\n    T is K<Cur{origin j}>\n    public func each<F>(self: ref/Self, f: F)\n        F is Callable<owner, (Cur{j}) -> ()>\n        return\n    public func m(self: ref/Self) => self.each(func [] (b) => ())", "")]
    [InlineData("struct Hd<T>\n    T is K<Cur{origin j}>\n    public func each<F>(self: ref/Self, f: F)\n        F is Callable<owner, (Cur{j}) -> ()>\n        return\n    public func m<G>(self: ref/Self, g: G)\n        G is Callable<owner, (Cur{j}) -> ()>\n        self.each(g@move)", "")]
    [InlineData("struct Hs<F>\n    F is Callable<owner, (ref{origin q}/i32) -> ()>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    public func again(self: ref/Self) -> i32\n        let h = Hs.init(func [] (v) => ())\n        return 0", "")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ref{h}/i32>\n    One(F, ref{h}/i32)\nfunc g(n: ref/i32)\n    let e = En.One(func [] (v) => v, n)", "UnprovenConstraint_Kd 5:13")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ()>\n    origin j outlives h\n    One(F, ref{h}/i32)\nfunc g(n: ref/i32)\n    let e = En.One(func [] (v) => (), n)", "")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ref{h}/i32>\n    origin j outlives h\n    One(F, ref{h}/i32)\nfunc g(n: ref/i32)\n    let e = En.One(func [] (v) => v, n)", "")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ()>\n    origin j outlives h\n    One(F)\n    Two(ref{h}/i32)\nfunc g()\n    let e = En.One(func [] (v) => ())", "")]
    [InlineData("enum En<F, G> {origin h}\n    F is Callable<owner, (ref{origin q}/i32) -> i32>\n    G is Callable<owner, (ref{origin p}/i32) -> i32>\n    origin q outlives h\n    origin p outlives h\n    One(F, ref{h}/i32, G)\nfunc g(n: ref/i32, r: ref/i32)\n    let e = En.One(func [r] (x) => r@follow + x@follow, n, func [] (y) => y@follow)", "")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ()>\n    origin j outlives h\n    One(F, ref{h}/i32)\nfunc g(l: uniq/ref{origin p}/i32, n: ref/i32)\n    let e = En.One(func [l@move] (v) => l@follow = v, n)", "UnprovenOriginRelation_Kd 6:52")]
    [InlineData("struct Rs<F, G> {origin h}\n    F is Callable<owner, (ref{origin q}/i32) -> ref{h}/i32>\n    G is Callable<owner, (ref{origin p}/i32) -> ref{h}/i32>\n    origin q outlives h\n    origin p outlives h\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32, f: F, g: G) => self.r = r\nfunc g(n: ref/i32)\n    let e = Rs.init(n, func [] (x) => x, func [] (y) => y)", "")]
    [InlineData("struct St<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ()>\n    origin j outlives h\n    public let f: F\n    public init(f: F) => self.f = f@move\nfunc take<T>(x: T) => ()\nfunc g()\n    let e = St.init(func [] (v) => ())\n    take(e@move)", "")]
    [InlineData("struct St<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> ()>\n    origin j outlives h\n    public let f: F\n    public init(f: F) => self.f = f@move\nfunc take<T>(x: T) => ()\nfunc g(l: uniq/ref{origin p}/i32)\n    let e = St.init(func [l@move] (v) => l@follow = v)\n    take(e@move)", "UnprovenOriginRelation_Kd 8:53")]
    [InlineData("enum Ex<F> {origin h, origin u}\n    F is Callable<owner, (ref{origin j}/i32) -> i32>\n    origin h outlives u\n    One((F, ref{h}/i32), uniq{u}/ref{h}/i32)\nfunc g(x: uniq/ref{origin p}/i32, s: ref{origin b}/i32)\n    let e = Ex.One((func [] (v) => v@follow, s), x@move)", "UnprovenOriginRelation_Kd 6:20")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32) -> i32 => run(func [] (x) => x, n)", "")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32) -> i32 => run(func [n] (x) => n, n)", "")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32) -> i32\n    return run(func [n] (x)\n        if x@follow == 9 => return n\n        return x\n    , n)", "")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32, m: ref/i32) -> i32\n    return run(func [m] (x)\n        if x@follow == 9 => return m\n        return x\n    , n)", "UnprovenConstraint_Kd 6:16")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32, m: ref/i32) -> i32 => run(func [m] (x) => m, n)", "UnprovenConstraint_Kd 5:46")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32) -> i32 => run(func [] (x) -> ref{static}/i32 => x, n)", "UnprovenOriginRelation_Kd 5:68")]
    [InlineData("enum En<F> {origin h, origin k}\n    F is Callable<owner, (ref{origin j}/i32) -> ref{k}/i32>\n    origin j outlives h\n    origin h outlives k\n    One(F, ref{h}/i32, ref{k}/i32)\nfunc g(b: ref/i32, a: ref/i32)\n    origin a outlives b\n    let e = En.One(func [] (v) => v, a, b)", "")]
    [InlineData("enum En<F> {origin h, origin k}\n    F is Callable<owner, (ref{origin j}/i32) -> ref{k}/i32>\n    origin j outlives h\n    One(F, ref{h}/i32, ref{k}/i32)\nfunc g(b: ref/i32, a: ref/i32)\n    let e = En.One(func [] (v) => v, a, b)", "UnprovenConstraint_Kd 6:13")]
    [InlineData("func keep<F>(v: ref{origin p}/i32, g: F) -> F\n    F is Callable<uniq, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return g@move\nfunc g(n: ref{origin z}/i32) -> i32\n    var g = keep(n, func [] (x) => x)\n    let m: i32 = 7\n    return g(m@ref)@follow", "")]
    [InlineData("func keep<F>(v: ref{origin p}/i32, g: F) -> F\n    F is Callable<uniq, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return g@move\nfunc g(n: ref{origin z}/i32) -> ref{z}/i32\n    var g = keep(n, func [] (x) => x)\n    let m: i32 = 7\n    return g(m@ref)", "UnsatisfiedOriginRelation_Kd 8:12")]
    [InlineData("func keep<F>(v: ref{origin p}/i32, g: F) -> F\n    F is Callable<uniq, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return g@move\nfunc g(n: ref{origin z}/i32)\n    var last: ref{z}/i32 = n\n    let g = keep(n, func [var last] (x)\n        last = x\n        return last\n    )", "UnprovenOriginRelation_Kd 8:16")]
    [InlineData("struct Iv {origin s}\n    public let f: (ref{s}/i32) -> ref{s}/i32\nfunc run<F>(g: F, v: Iv{origin p}) -> i32\n    F is Callable<owner, (Iv{origin q}) -> Iv{p}>\n    origin q outlives p\n    return 0\nfunc g(n: Iv) -> i32 => run(func [] (x) => x@move, n@move)", "Unsupported_Kd 7:25 | UnprovenConstraint_Kd 7:29")]
    [InlineData("struct Iv {origin s}\n    public let f: (ref{s}/i32) -> ref{s}/i32\nfunc same(x: Iv{origin s}, y: Iv{s}) => ()\nfunc each<F>(g: F, v: ref{origin h}/i32)\n    F is Callable<owner, (Iv{origin q}, Iv{q}) -> ()>\n    origin q outlives h\n    return\nfunc g(a: ref/i32) => each(func [a] (x, z) => each(func [] (y, w) => same(y@move, w@move), a), a)", "")]
    [InlineData("struct Iv {origin s}\n    public let f: (ref{s}/i32) -> ref{s}/i32\nfunc same(x: Iv{origin s}, y: Iv{s}) => ()\nfunc each<F>(g: F, v: ref{origin h}/i32)\n    F is Callable<owner, (Iv{origin q}, Iv{q}) -> ()>\n    origin q outlives h\n    return\nfunc g(a: ref/i32) => each(func [a] (x, z) => each(func [x@move] (y, w) => same(x@move, w@move), a), a)", "UnprovenOriginRelation_Kd 8:89")]
    [InlineData("func with<F>(g: F, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{q}/i32>\n    return g@move(s)@follow\nfunc fst(x: ref/i32, n: i32) -> ref{x}/i32 => x\nfunc g(s: ref{static}/i32) -> i32 => with(func [s] (x) => fst(x, with(func [] (y) => y, s)), s)", "")]
    [InlineData("func with<F>(g: F, s: ref{static}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{q}/i32>\n    return g@move(s)@follow\nfunc fst(x: ref/i32, n: i32) -> ref{x}/i32 => x\nfunc g(s: ref{static}/i32) -> i32 => with(func [s] (x) => fst(x, with(func [x] (y) => x, s)), s)", "UnprovenConstraint_Kd 5:71")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32) -> i32\n    let w = n\n    return run(func [w] (x)\n        if x@follow == 9 => return w\n        return x\n    , w)", "")]
    [InlineData("func run<F>(g: F, v: ref{origin p}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> ref{p}/i32>\n    origin q outlives p\n    return 0\nfunc g(n: ref/i32, m: ref/i32) -> i32\n    let w = m\n    return run(func [w] (x) => w, n)", "UnprovenConstraint_Kd 7:16")]
    [InlineData("enum En<F> {origin h}\n    F is Callable<owner, (ref{origin j}/i32) -> i32>\n    origin j outlives h\n    One(ref{h}/F, ref{h}/i32)\nfunc take<T>(x: T) => ()\nfunc g(n: ref/i32) => take(En.One(func [] (v) => v@follow, n))", "")]
    public void AnOmittedInputTakesEveryChoice(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 23.1.1, 15.3.3 (the owner's O-1298): where a relation fails at an Origin that only stands for one that is not inferred, the program is not decided: the located limit alone, at the call or at the
    // returned value, valid or not (the third). So are the literal's own result Origin at a contravariant position (the first four), a quantified Origin that the call took as a bound (the fifth and the sixth) and
    // the open result of an outer literal (the eighth). A comparison that fails at another Origin too keeps its record (the seventh), and so does an independent one (the fourth). A result that every returned
    // value has is proven, and the program is accepted (the last).
    [Theory]
    [InlineData("struct Con {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc mk(v: ref{origin r}/i32) -> Con{r} => Con.init(func [] (w) => w@follow)\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Con{h}>\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    return run(func [a] (z) => mk(a), a)", "Unsupported_Kd 10:12")]
    [InlineData("struct Con {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc mk(v: ref{origin r}/i32) -> Con{r} => Con.init(func [] (w) => w@follow)\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Con{h}>\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    return run(func [b] (z) => mk(b), a)", "Unsupported_Kd 10:12")]
    [InlineData("struct Con {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc mk(v: ref{origin r}/i32) -> Con{r} => Con.init(func [] (w) => w@follow)\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Con{h}>\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    return run(func [a] (z) => mk(a), b)", "Unsupported_Kd 10:12")]
    [InlineData("struct Con {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc mk(v: ref{origin r}/i32) -> Con{r} => Con.init(func [] (w) => w@follow)\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Con{h}>\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    let e: ref{x}/i32 = b\n    return run(func [a] (z) => mk(a), a)", "UnprovenOriginRelation_Kd 10:25 | Unsupported_Kd 11:12")]
    [InlineData("struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref{origin r}/i32) -> Inv<ref{r}/i32> => Inv.init()\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Inv<ref{h}/i32>>\n    origin q outlives h\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    return run(func [a] (z) => mk(a), a)", "Unsupported_Kd 11:12")]
    [InlineData("struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref{origin r}/i32) -> Inv<ref{r}/i32> => Inv.init()\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Inv<ref{h}/i32>>\n    origin q outlives h\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    var s = b\n    return run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , b)", "Unsupported_Kd 14:16")]
    [InlineData("struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref{origin r}/i32) -> Inv<ref{r}/i32> => Inv.init()\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Inv<ref{h}/i32>>\n    origin q outlives h\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    return run(func [a] (z) => mk(a), b)", "UnprovenConstraint_Kd 11:16")]
    [InlineData("struct Inj<T>\n    public var f: Option<(T) -> T>\n    public let t: T\n    public init(t: T)\n        self.f = .None\n        self.t = t@move\nfunc mk(v: ref{origin r}/i32) -> Inj<ref{r}/i32> => Inj.init(v)\nfunc make<F>(g: F, v: ref{origin h}/i32) -> Inj<ref{h}/i32>\n    F is Callable<owner, (ref{origin q}/i32) -> Inj<ref{h}/i32>>\n    return $abort(\"no\")\nfunc f() -> i32\n    let n = 1\n    let m = 2\n    var s = n@ref\n    let t = s\n    s = m@ref\n    let u = s\n    let i = make(func [u, t] (x) => make(func [u] (y) => mk(u), t), t)\n    return i.t@follow", "Unsupported_Kd 18:58")]
    [InlineData("struct Inv<T>\n    public var f: Option<(T) -> T>\n    public init() => self.f = .None\nfunc mk(v: ref{origin r}/i32) -> Inv<ref{r}/i32> => Inv.init()\nfunc run<F>(g: F, v: ref{origin h}/i32) -> i32\n    F is Callable<owner, (ref{origin q}/i32) -> Inv<ref{h}/i32>>\n    origin q outlives h\n    return 0\nfunc f(a: ref{origin x}/i32, b: ref{origin y}/i32) -> i32\n    origin x outlives y\n    var s = b\n    let t = b\n    return run(func [s, t] (z)\n        if z@follow == 5 => return mk(s)\n        return mk(t)\n    , b)", "")]
    public void ARelationAtAnOriginNotInferredIsALimit(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 15.6.5, 15.8.2, 10.7: such a result is asked of the values that the Closure returns, in its own body, where the region of a `var` around it is its
    // candidate, statements after the Closure included; the comparison bounds no region of the body around.
    [Theory]
    [InlineData("    return run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , b)", "UnprovenOriginRelation_Kd 13:16")]
    [InlineData("    return run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , a)", "")]
    [InlineData("    let n = run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , b)\n    s = b\n    return n", "")]
    [InlineData("    let n = run(func [s] (z)\n        let c = mk(s)\n        return c@move\n    , a)\n    s = b\n    return n", "UnprovenOriginRelation_Kd 13:16")]
    [InlineData("    var t = b\n    return run(func [s] (z) => mk(s), t)", "UnprovenOriginRelation_Kd 12:32")]
    [InlineData("    var t = a\n    return run(func [s, t] (z) => mk(s), t)", "")]
    public void AnInvariantResultIsAskedInTheClosuresBody(string lines, string records) => Assert.Equal(records, Placed(InvariantAsked + lines));

    // SPEC 15.4.2, 15.3.4: a Type in a Constraint written without braces leaves no slot to the Constraint: its missing Origin is the record at the
    // Type, whichever declaration's clause it stands in.
    [Theory]
    [InlineData("func f<T>(t: ref/T) -> i32\n    T is Cur\n    return 0", "InvalidConstraint_Kd 1:6 | MissingOriginBinding_Kd 2:10")]
    [InlineData("func f<T>(t: ref/T) -> i32\n    T is (Cur)\n    return 0", "MissingOriginBinding_Kd 2:11")]
    [InlineData("func f<T>(x: ref/i32, t: ref/T) -> i32\n    T is (Pair){a: x, b: x}\n    return 0", "MissingOriginBinding_Kd 2:11 | ExpectedSyntax_Kd 2:16")]
    [InlineData("func f<T>(t: ref/T) -> i32\n    T is Cur and Marker\n    return 0", "InvalidConstraint_Kd 1:6 | MissingOriginBinding_Kd 2:10")]
    [InlineData("struct H<T>\n    T is Cur\n    public let n: i32", "InvalidConstraint_Kd 1:1 | MissingOriginBinding_Kd 2:10")]
    [InlineData("contract L<X>\n    X is Cur", "InvalidConstraint_Kd 1:1 | MissingOriginBinding_Kd 2:10")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    associate Oth is Pair", "InvalidConstraint_Kd 1:1 | Unsupported_Kd 2:23 | MissingOriginBinding_Kd 3:22")]
    public void ATypeWithoutBracesInAConstraintLeavesNoSlot(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 8.5.4: an Origin that a Contract's clause leaves open for an associated Type is one unknown Origin for each projection, which Binding does not
    // have yet (PLAN G3690), so B's Item never passes for A's: one Unsupported_Kd, at the declared name or at the Type whose slot is unwritten, and none
    // at a use that rests on it. A formation Type declares so too, but states every slot (SPEC 15.4.2). Where a local has Origins of its own (`var p = x.get()`), the program is valid and unsupported.
    [Theory]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:23")]
    [InlineData("contract L\n    associate Item is rc/Pair{a: static}\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:26")]
    [InlineData("contract L: Src\n    associate Item is Pair{a: static}", "Unsupported_Kd 2:23")]
    [InlineData("contract L: Src\n    associate Src.Item is Pair{a: static, b: origin k}", "Unsupported_Kd 2:53")]
    [InlineData("contract L\n    associate Item is ref{origin k}/i32\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:34")]
    [InlineData("contract L\n    associate Item is Box<Cur{origin k}>\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:38")]
    [InlineData("contract L\n    associate Item is () -> ref{origin k}/i32\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:40")]
    [InlineData("contract L\n    associate Item is Cur{origin k}\n        origin static outlives k\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:34")]
    [InlineData("contract L\n    associate V{origin s} is Pair{a: s}", "Unsupported_Kd 2:30")]
    [InlineData("contract L\n    associate Item is Pair{a: origin j, b: origin k}\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:38 | Unsupported_Kd 2:51")]
    [InlineData("contract L\n    associate Item is Pair{a: origin j, b: origin k}\n        origin j == k\n    func get(self: ref/Self) -> Self.Item", "Unsupported_Kd 2:38")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> A.(L).Item\n    A is L\n    B is L\n    return y.get()", "Unsupported_Kd 2:23")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> i32\n    A is L\n    B is L\n    var p: A.(L).Item = x.get()\n    p = y.get()\n    return 0", "Unsupported_Kd 2:23")]
    [InlineData("contract L\n    associate Item\n    Self.Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> A.(L).Item\n    A is L\n    B is L\n    return y.get()", "Unsupported_Kd 3:18")]
    [InlineData("contract L<X>\n    X is Src\n    X.(Src).Item is Pair{a: static}\n    func get(self: ref/Self) -> X.(Src).Item\nfunc f<A, B, Y, Z>(x: ref/A, y: ref/B) -> Y.(Src).Item\n    Y is Src\n    Z is Src\n    A is L<Y>\n    B is L<Z>\n    return y.get()", "Unsupported_Kd 3:21")]
    [InlineData("contract L\n    associate Item is Pair{a: static, b: origin k}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> A.(L).Item\n    A is L\n    B is L\n    return y.get()", "Unsupported_Kd 2:49")]
    [InlineData("contract L\n    associate Item is Pair{a: static, b: origin k}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> i32\n    A is L\n    B is L\n    var p: A.(L).Item = x.get()\n    p = y.get()\n    return 0", "Unsupported_Kd 2:49")]
    [InlineData("contract L\n    associate Item\n    Self.Item is Pair{a: static, b: origin k}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> A.(L).Item\n    A is L\n    B is L\n    return y.get()", "Unsupported_Kd 3:44")]
    [InlineData("contract L<X>\n    X is Src\n    X.(Src).Item is Pair{a: static, b: origin k}\n    func get(self: ref/Self) -> X.(Src).Item\nfunc f<A, B, Y, Z>(x: ref/A, y: ref/B) -> Y.(Src).Item\n    Y is Src\n    Z is Src\n    A is L<Y>\n    B is L<Z>\n    return y.get()", "Unsupported_Kd 3:47")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> i32\n    A is L\n    B is L\n    var p = x.get()\n    p = y.get()\n    return 0", "Unsupported_Kd 2:23")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\nstruct R\n    Self is L\n    associate Item is Pair{a: static, b: static}", "Unsupported_Kd 2:23 | InvalidAssociatedType_Kd 4:5")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nstruct R\n    Self is L\n    public func get(self: ref/Self) -> Pair{a: static, b: static} => $abort(\"no\")", "Unsupported_Kd 2:23")]
    [InlineData("contract L\n    associate Item is Pair{a: static}\n    func get(self: ref/Self) -> Self.Item\nstruct R\n    Self is L\n    public func get(self: ref/Self) -> i32 => 3", "Unsupported_Kd 2:23 | IncompatibleContractImplementation_Kd 5:5")]
    [InlineData("contract L\n    associate Item is Pair{a: static, b: origin k}\n        origin k == static\n    func get(self: ref/Self) -> Self.Item\nfunc f<A, B>(x: ref/A, y: ref/B) -> A.(L).Item\n    A is L\n    B is L\n    return y.get()", "")]
    [InlineData("struct S {origin x}\n    Self is Src\n    associate Src.Item is Pair{a: static, b: x}\n    public let v: ref{x}/i32", "")]
    [InlineData("contract L\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nfunc f<T>(x: ref/T) -> i32\n    T is L\n    T.(L).Item is Pair{a: static}\n    let p = x.get()\n    return 0", "")]
    [InlineData("contract L<X>\n    X is Pair{a: static}\n    func get(self: ref/Self) -> i32", "")]
    [InlineData("contract L\n    associate Item is Cur{origin k}\n    func put(self: ref/Self, v: Self.Item)", "Unsupported_Kd 2:34")]
    [InlineData("contract L\n    associate V{origin s} is Cur{origin k}\n        origin s outlives k\n    func view(self: ref{origin s}/Self, x: ref/i32) -> Self.V{s}\nstruct S\n    Self is L\n    public func view(self: ref{origin s}/Self, x: ref{origin t}/i32) -> Cur{t} => Cur.init(x)", "Unsupported_Kd 2:41")]
    [InlineData("contract L\n    associate V{origin s} for ref{origin k}/ref{s}/i32", "Unsupported_Kd 2:42")]
    [InlineData("contract L\n    associate V{origin s} is Copy for ref{origin k}/ref{s}/i32\n    func get(self: ref{origin s}/Self) -> Self.V{s}\nstruct R\n    Self is L\n    associate L.V{origin s} is ref{s}/i32\n    public let i: i32\n    public func get(self: ref{origin s}/Self) -> ref{s}/i32 => self.i@ref", "Unsupported_Kd 2:50")]
    [InlineData("contract L\n    associate V{origin s} for ref{origin k}/i32\n        origin k == s", "")]
    [InlineData("contract L\n    associate V{origin s} is Copy for Cur{origin k}\n        origin k == s", "")]
    [InlineData("contract L\n    associate V{origin s} is Copy for Pair{a: s}", "MissingOriginBinding_Kd 2:39")]
    public void AnOpenOriginOfAnAssociatedTypeIsUnsupported(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 8.5.4, 15.3.4: in a conforming Type's specification a relation fixes each Origin that the right-hand side declares; one that none fixes is a
    // hidden Origin, an Error at its name.
    [Theory]
    [InlineData("struct S {origin at}\n    Self is Src\n    associate Src.Item is Cur{origin k}\n        origin k == at\n    public let v: ref{at}/i32", "")]
    [InlineData("struct S\n    Self is Src\n    associate Src.Item is Cur{origin k}\n        origin k == static", "")]
    [InlineData("struct S\n    Self is Src\n    associate Src.Item is Cur{origin k}", "MissingOriginBinding_Kd 3:38")]
    [InlineData("struct S {origin at}\n    Self is Src\n    associate Src.Item is Cur{origin k}\n        origin at outlives k\n    public let v: ref{at}/i32", "MissingOriginBinding_Kd 3:38")]
    [InlineData("struct S\n    Self is Src\n    associate Src.Item is Pair{a: origin j, b: origin k}\n        origin j == k", "MissingOriginBinding_Kd 3:42")]
    [InlineData("struct S {origin at}\n    Self is Src\n    associate Src.Item is Cur{origin at}\n    public let v: ref{at}/i32", "DuplicateBinding_Kd 3:38")]
    [InlineData("contract P\n    associate V{origin a}\nstruct S\n    Self is P\n    associate P.V{origin s} is Cur{origin s}", "DuplicateBinding_Kd 5:43")]
    [InlineData("contract P\n    associate V{origin a}\nstruct S\n    Self is P\n    associate P.V{origin s} is Cur{origin k}\n        origin k == s\nfunc f(x: ref{origin a}/i32, p: S.(P).V{a}) -> ref{a}/i32 => p.item", "")]
    [InlineData("contract P\n    associate V{origin a}\nstruct S\n    Self is P\n    associate P.V{origin s} is Cur{origin k}\n        origin k == s\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32, p: S.(P).V{b}) -> ref{a}/i32 => p.item", "UnprovenOriginRelation_Kd 7:84")]
    [InlineData("struct B<T> {origin at}\n    Self is Src when T is Copy\n        associate Src.Item is Cur{origin k}\n            origin k == at\n    public let v: ref{at}/i32\n    public let t: T", "")]
    [InlineData("struct B<T> {origin at}\n    Self is Src when T is Copy\n        associate Src.Item is Cur{origin k}\n    public let v: ref{at}/i32\n    public let t: T", "MissingOriginBinding_Kd 3:42")]
    public void AConformersSpecificationFixesItsOrigins(string source, string records) => Assert.Equal(records, Placed(source));

    // SPEC 23.1: a relation on a slot that braces leave unwritten names the slot, so two of one Type read apart.
    [Theory]
    [InlineData("Pair{a: y}", "right", "the omitted Origin of b in Pair{a: y}")]
    [InlineData("Pair{b: y}", "left", "the omitted Origin of a in Pair{b: y}")]
    public void ARecordNamesTheUnwrittenSlot(string written, string field, string text)
    {
        var source = $"func f<T>(p: T, y: ref/i32) -> ref{{static}}/i32\n    T is {written}\n    return p.{field}\n{TwoSlots}public func main() => ()\n";
        var output = DiagnosticCorpus.Check(source);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new DiagnosticResult(output.Diagnostics, output.Sources), string.Empty);
        Assert.Contains(text, console.Text, StringComparison.Ordinal);
    }

    // SPEC 15.3.1, 15.3.4: a refused name that declares nothing covers no later one of its name that is declared: a local's, a path segment's,
    // a member's under a base clause's.
    [Theory]
    [InlineData("func f(n: raw/u8, r: ref/i32) -> i32\n    let p: raw{origin a}/u8 = n\n    let q: ref{origin a}/i32 = r\n    func inner(x: ref{origin a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8 | DuplicateBinding_Kd a, first declaration")]
    [InlineData("struct Outer {origin o}\n    public struct In\nfunc f(p: raw{origin a}/u8, q: Outer{origin a}.In, r: ref/i32) -> i32\n    func inner(x: ref{origin a}/i32) -> ref{a}/i32 => x\n    return inner(r)@follow", "InvalidOriginBinding_Kd raw{origin a}/u8 | DuplicateBinding_Kd a, Origin slot")]
    [InlineData("open struct B {origin b}\n    public init(v: ref{b}/i32) => ()\nstruct D: B{origin k}\n    public init(v: ref{static}/i32): base(v) => ()\n    public func g(self: ref/Self, x: ref{origin k}/i32) -> ref{k}/i32 => x", "InvalidOriginBinding_Kd k")]
    public void ANameThatDeclaresNothingCoversNone(string source, string records) => Assert.Equal(records, Unplaced(source));

    // SPEC 15.3.4: a function lists the Origins that its signature declares, each once and in order: a reference adds none, before its declaration or
    // after it, nor does a refused or a repeated declaration, nor one of a Constraint that the signature does not name.
    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{a}/i32) -> ref{a}/i32 => y", "f a", "")]
    [InlineData("func f(x: ref{origin b}/i32, y: ref{origin a}/i32) -> ref{a}/i32 => x", "f b a", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin a}/i32, z: ref{a}/i32) -> ref{a}/i32 => z", "f a", "DuplicateBinding_Kd")]
    [InlineData("func f(x: raw{origin a}/i32, y: ref{a}/i32) -> i32 => 0", "f", "InvalidOriginBinding_Kd")]
    [InlineData("func f(cb: (ref{a}/i32) -> i32, y: ref{origin a}/i32) -> i32 => cb(y)", "f a", "")]
    [InlineData("func f<T>(v: ref/T, y: ref{k}/i32) -> i32\n    T is ref{origin k}/i32\n    return 0", "f k", "")]
    [InlineData("func f<T>(v: ref/T, y: ref/i32) -> i32\n    T is ref{origin k}/i32\n    return 0", "f", "")]
    public void AFunctionListsEachOriginOnce(string source, string names, string codes)
    {
        Assert.Equal(codes, Codes(source));
        var function = KotoTree.Walk(MinimalEmissionTest.Analyze(source).Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Equal(names, string.Join(' ', function.Origins.Prepend(function.Name)));
    }

    // SPEC 15.3.2: a header declares its slots with `origin`, in every fragment.
    [Theory]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32", "")]
    [InlineData("struct S<T> {origin a, origin b,}\n    origin a outlives b\n    public let v: ref{a}/T\n    public let w: ref{b}/T", "")]
    [InlineData("enum E {origin s}\n    Some(ref{s}/i32)\n    None", "")]
    [InlineData("struct S {origin s}\n    public let v: ref{s}/i32\nstruct S {origin s}\n    public let w: ref{s}/i32", "")]
    [InlineData("struct O {origin o}\n    public let v: ref{o}/i32\n    public struct I {origin i}\n        public let v: ref{i}/i32\n        public let w: ref{o}/i32", "")]
    [InlineData("struct S {origin s, origin s}\n    public let v: ref{s}/i32", "DuplicateBinding_Kd")]
    [InlineData("struct S {origin s}\n    public let v: ref{t}/i32", "MissingOriginBinding_Kd")]
    public void ABraceHeaderDeclaresItsSlots(string source, string codes) => Assert.Equal(codes, Codes(source));

    // SPEC 15.3.4: no Origin is named `own` or `origin`, so no slot is; a Name that begins so is free, but a header declares it. A
    // Contract takes no header, whatever its braces hold.
    [Theory]
    [InlineData("struct H {own}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {owns}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin own}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin owns}", "")]
    [InlineData("struct H {origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origins}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin origin}", "ExpectedSyntax_Kd")]
    [InlineData("struct H {origin origins}", "")]
    [InlineData("enum H {own}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {owns}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {origin own}\n    None", "ExpectedSyntax_Kd")]
    [InlineData("enum H {origin owns}\n    None", "")]
    [InlineData("contract H {own}", "ExpectedSyntax_Kd")]
    [InlineData("contract H {owns}", "ExpectedSyntax_Kd")]
    [InlineData("contract H", "")]
    public void NoSlotIsNamedOwn(string source, string codes) => Assert.Equal(codes, Codes(source));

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
    [InlineData("struct S {own}\nfunc f(x: ref/i32, y: S{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {}\nfunc f(x: ref/i32, y: S{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S<T> {own}\nfunc f(x: ref/i32, y: S<i32>{x}) => ()", "ExpectedSyntax_Kd")]
    [InlineData("struct S {origin a}\n    public let v: ref{a}/i32\nstruct S {own}", "ExpectedSyntax_Kd")]
    [InlineData("struct S {own}\nstruct U\nfunc f(x: ref/i32, y: U{x}) => ()", "ExpectedSyntax_Kd InvalidOriginBinding_Kd")]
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
    [InlineData(Projected + "func f<T>(y: ref/i32) -> i32\n    T is Src\n    T.(Src).Item is Box<Pair>\n    return 0", "InvalidConstraint_Kd MissingOriginBinding_Kd")]
    [InlineData("func f(p: Pair{a: origin k, b: k}, x: ref{k}/i32) -> ref{k}/i32 => p.right", "")]
    [InlineData("func f(p: Pair{a: k, b: origin k}) -> ref{k}/i32 => p.left", "")]
    [InlineData("func f(p: Pair{a: origin k}) -> ref{k}/i32 => p.left", "")]
    [InlineData("func f(p: Pair{a: origin k}) -> ref{k}/i32 => p.right", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(p: Pair{b: origin k, a: origin l}) -> ref{k}/i32 => p.right", "")]
    [InlineData("func f(p: Pair{b: origin k, a: origin l}) -> ref{k}/i32 => p.left", "UnprovenOriginRelation_Kd")]
    [InlineData("func f(p: Pair{a: origin k, b: origin k}) -> i32 => 0", "DuplicateBinding_Kd")]
    [InlineData("func f(p: Pair{c: origin k}, q: ref{k}/i32) -> ref{k}/i32 => q", "InvalidOriginBinding_Kd")]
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
    [InlineData("open struct B {origin b}\n    public init(v: ref{b}/i32) => ()\nstruct D {origin z}: B{origin k}\n    public init(v: ref{z}/i32): base(v) => ()", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public computed c: Option<S{origin k}>\n        get(self: ref/Self) -> Option<S{static}> => .None", "InvalidOriginBinding_Kd k")]
    [InlineData("group G\n    public let p: Option<S{origin k}> = .None", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public let p: Pair{a: origin k, b: nosuch}", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd nosuch, the Type, which writes no Origin header")]
    [InlineData("struct H\n    public var c: Option<S{origin k}>\n        get\n        set", "InvalidOriginBinding_Kd k")]
    [InlineData("struct H\n    public var c: Pair{a: origin k, b: nosuch}\n        get\n        set", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd nosuch, the Type, which writes no Origin header")]
    [InlineData("struct H\n    public let v: ref{origin k}/i32\n    public init(v: ref{k}/i32) => self.v = v", "InvalidOriginBinding_Kd k | MissingOriginBinding_Kd k")]
    [InlineData("open struct Cu {origin c}\n    public init(v: ref{c}/i32) => ()\nstruct Dk {origin a}: Cu{origin k}\n    public init(v: ref{a}/i32): base(v) => ()\n    public func g(self: ref/Self, z: ref{k}/i32) -> i32 => 0", "InvalidOriginBinding_Kd k")]
    public void StorageDeclaresNoOrigin(string source, string records) => Assert.Equal(records, Unplaced(OneSlot + TwoSlots + source));

    // SPEC 15.3.4: in a nested signature's input a slot that braces leave unwritten is a new Origin for each call, and in a body's expression it is
    // inferred; Binding forms neither yet (temporary: PLAN G2974; an expression OB-N10).
    [Theory]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x}) -> i32) -> i32 => 0", "Unsupported_Kd Pair{a: x}")]
    [InlineData("func f(x: ref/i32, cb: (owner/(Pair{a: x})) -> i32) -> i32 => 0", "Unsupported_Kd owner/(Pair{a: x})")]
    [InlineData("func f(x: ref/i32, cb: (Outer.Own{x}) -> i32) -> i32 => 0", "Unsupported_Kd Outer.Own{x}")]
    [InlineData("func f(x: ref/i32, cb: (Pair{a: x, b: x}) -> i32) -> i32 => 0", "")]
    [InlineData("struct H {origin k}\n    public let cb: (Pair{a: k}) -> i32", "Unsupported_Kd Pair{a: k}")]
    [InlineData("func f(x: ref/i32) -> Option<Pair{a: x, b: x}>\n    return Option<Pair{a: x}>.None", "Unsupported_Kd Pair{a: x}")]
    public void WhatBracesLeaveIsUnsupportedOnce(string source, string records) => Assert.Equal(records, Unplaced(TwoSlots + Inner("\n", string.Empty) + Projected + source));

    // SPEC 15.3.1: a Contract, a group and a length have no slots: no list on their names passes in silence.
    [Theory]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T>(t: T) -> i32\n    T is K{static}\n    return 0", "InvalidOriginBinding_Kd")]
    [InlineData("contract K\n    func m(self: ref/Self) -> i32\nfunc f<T>(t: T) -> i32\n    T is K{a: static, b: static}\n    return 0", "InvalidOriginBinding_Kd")]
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
    [InlineData("func g<Z>(z: ref/Z) -> i32\n        Z is Holds<In<bool>{nosuch}>\n        return 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func g(x: ref/i32, w: In<bool>{x}, v: Two<bool>{b: x}) -> i32 => 0", "")]
    [InlineData("func g<Z>(z: ref/Z) -> i32\n        Z is Holds<In<bool>{origin k}>\n        return 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32) -> Mid<bool>.Leaf<i32> => $abort(\"no\")", "")]
    [InlineData("func g(w: Mid<bool>.Leaf<i32>) -> i32\n        let z: Mid<bool>.Leaf<i32> = w@move\n        return 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Gr.Dot<i32>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Option<Mid<bool>.Leaf<i32>>) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>{x}) -> i32 => 0", "")]
    [InlineData("func g(x: ref/i32, w: Mid<bool>.Leaf<i32>{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("let f: Mid<bool>.Leaf<i32>", "MissingOriginBinding_Kd Mid<bool>.Leaf<i32>")]
    [InlineData("func g(x: ref{origin a}/i32, y: ref{origin b}/i32, w: Plain.In) -> i32\n        origin a outlives b\n        return 0", "")]
    [InlineData("func g(x: ref{origin a}/i32, y: ref{origin b}/i32, w: Plain.In{c: x}) -> i32\n        origin a outlives b\n        return 0", "InvalidOriginBinding_Kd Plain.In{c: x}")]
    public void AnOpenSlotOfANameStaysOpen(string member, string records)
        => Assert.Equal(records, Unplaced("contract Holds<A>\n    func hold(self: ref/Self) -> i32\nstruct Outer<T> {origin o}\n    let r: ref{o}/T\n    struct In<U> {origin n}\n        let v: ref{n}/U\n" +
            "    struct Two<U> {origin a, origin b}\n        let v: ref{a}/U\n        let w: ref{b}/U\n    struct Mid<U> {origin m}\n        let v: ref{m}/U\n        public struct Leaf<V> {origin l}\n            let x: ref{l}/V\n" +
            "        public group Gr\n            public struct Dot<V> {origin d}\n                let x: ref{d}/V\n    struct Plain {origin p}\n        let v: ref{p}/i32\n        public struct In {origin n}\n            let x: ref{n}/i32\n    " + member));

    // SPEC 6.1.5, 9.7.2, 15.3.1, 23.1.2 (PLAN G3729): a name's Constraints are judged with its open slots, which have no region: those of a name in the
    // body of its own container, whose construction asks what is owed once the slot is filled, and those of a list that failed, whose record stands beside.
    [Theory]
    [InlineData("func mk(x: ref{origin c}/i32) -> i32\n            let e = Own.One(x)\n            return 0", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> i32\n            let e = Own.None\n            return 0", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> i32\n            let e = In.init(x)\n            return 0", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> ref{c}/i32 => In.init(x).q", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> ref{w}/i32 => In.init(x).q", "UnprovenOriginRelation_Kd In.init(x).q")]
    [InlineData("func mk(x: ref{origin c}/i32) -> i32\n            var n: i32 = 1\n            let e = In.init(n@ref)\n            let z = e.q@copy\n            n = 2\n            return 0", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> i32\n            var n: i32 = 1\n            let e = In.init(n@ref)\n            n = 2\n            return e.q@copy", "ComparisonLoanConflict_Kd n = 2, borrow that created the loan, later use of the value retaining the conflicting loan")]
    [InlineData("func mk(x: ref/i32, y: ref{o}/i32) -> i32\n            let e = Own.Both(y, x)\n            return 0", "")]
    [InlineData("func mk(x: ref/i32, y: ref{o}/i32) -> i32\n            let e = Own.Both(x, y)\n            return 0", "UnprovenOriginRelation_Kd x")]
    [InlineData("func mk(x: ref{origin c}/i32) -> ref{c}/i32\n            origin o outlives c\n            return Rel.init(x).q", "")]
    [InlineData("func mk(x: ref{origin c}/i32) -> ref{c}/i32 => Rel.init(x).q", "UnprovenOriginRelation_Kd Rel.init(x).q")]
    [InlineData("func mk(x: ref{origin c}/i32, t: ref/H{c}) -> ref{c}/i32 => Of.init(t, x).q", "")]
    [InlineData("func mk(x: ref{origin c}/i32, t: ref/H{origin d}) -> ref{c}/i32 => Of.init(t, x).q", "UnprovenConstraint_Kd Of.init(t, x), required by the called declaration, init")]
    [InlineData("func mk(w: Mk<M>{nosuch}) -> i32 => 0", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(w: Mk<bool>{nosuch}) -> i32 => 0", "UnsatisfiedConstraint_Kd Mk<bool> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(x: ref/i32, w: Of<H{x}>{nosuch}) -> i32 => 0", "Unsupported_Kd Of<H{x}> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(x: ref/i32, w: Ow<ref{x}/i32>{nosuch}) -> i32 => 0", "UnprovenConstraint_Kd Ow<ref{x}/i32> | MissingOriginBinding_Kd nosuch")]
    [InlineData("func mk(w: Mid<M>.Leaf<M>) -> i32 => 0", "")]
    [InlineData("func mk(w: Mid<bool>.Leaf<M>) -> i32 => 0", "UnsatisfiedConstraint_Kd Mid<bool>")]
    public void AnOpenSlotUnderAConstraintStaysOpen(string member, string records)
        => Assert.Equal(records, Unplaced("contract L\n    associate View\ncontract Mark\nstruct M\n    Self is Mark\ncontract Holds<A>\n    func hold(self: ref/Self) -> i32\nstruct H {origin h}\n    Self is Holds<ref{h}/i32>\n    public let k: ref{h}/i32\n    public func hold(self: ref/Self) -> i32 => 0\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n" +
            "    public enum Own {origin w}\n        Self is L\n        associate L.View is Own{w}\n        None\n        One(ref{w}/i32)\n        Both(ref{o}/i32, ref{w}/i32)\n" +
            "    public struct Rel {origin w}\n        origin o outlives w\n        public let q: ref{w}/i32\n        public init(q: ref{w}/i32) => self.q = q\n" +
            "    public struct Of<T> {origin w}\n        T is Holds<ref{w}/i32>\n        public let q: ref{w}/i32\n        public init(t: ref/T, q: ref{w}/i32) => self.q = q\n" +
            "    public struct Mk<T> {origin a}\n        T is Mark\n        public let v: ref{a}/T\n    public struct Ow<T> {origin a}\n        T is Owned\n        public let v: ref{a}/i32\n" +
            "    public struct Mid<U> {origin m}\n        U is Mark\n        public let v: ref{m}/U\n        public struct Leaf<V> {origin l}\n            V is Mark\n            public let x: ref{l}/V\n" +
            "    public struct In {origin w}\n        Self is L\n        associate L.View is In{w}\n        public let q: ref{w}/i32\n        public init(q: ref{w}/i32) => self.q = q\n        public " + member));

    // SPEC 15.3.1 "Path segments", 9.7.1: a list on a segment is read as one on a last name: it fills the segment's slots or has its record there, and
    // the path stands. One that declares an Origin in an expression waits, one record at the segment, and what uses it rests on that.
    [Theory]
    [InlineData("func f(r: ref/i32, x: Outer{r}.In) => ()", "")]
    [InlineData("func f(r: ref/i32, x: Outer{r}.Own{r}) => ()", "")]
    [InlineData("func f(r: ref/i32, x: ref/Option<::Outer{r}.In>?) => ()", "MissingOriginBinding_Kd ref/Option<::Outer{r}.In>")]
    [InlineData("func f(r: ref/i32) -> Option<Outer{r}.In> => .None", "")]
    [InlineData("func f(x: Outer{nosuch}.In) => ()", "MissingOriginBinding_Kd nosuch")]
    [InlineData("func f(x: Outer{origin k}.In, y: ref{k}/i32) => ()", "")]
    [InlineData("func f(r: ref/i32, x: Outer{r, r}.In) => ()", "InvalidOriginBinding_Kd Outer{r, r}")]
    [InlineData("func f(r: ref/i32, x: Outer{o: r}.In) => ()", "InvalidOriginBinding_Kd Outer{o: r}")]
    [InlineData("func f(r: ref/i32, x: Outer.In) => x@Outer{r}.In", "TransferRequired_Kd x | UnprovenOriginRelation_Kd x")]
    [InlineData("struct S\n    Self is Outer{static}.K", "MissingContractImplementation_Kd Self is Outer{static}.K, ")]
    [InlineData("contract P: Outer{static}.K", "")]
    [InlineData("func f<T>(t: ref/T, r: ref/i32)\n    T is Outer{r}.K\n    return", "")]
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
    [InlineData("alias A => Outer{static}.G", "")]
    [InlineData("alias Outer{static}.In", "")]
    [InlineData("alias A => Outer{static}.In", "InvalidTypeFormation_Kd alias")] // SPEC 18.2.1: a named target is a group.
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
    [InlineData("func f(a: ref/i32, x: ref{origin a}/i32) -> ref{a}/i32 => x", "DuplicateBinding_Kd a, first declaration")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{b}/i32) -> ref{a}/i32 => x", "MissingOriginBinding_Kd b")]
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
                PropertyAccessorKoto accessor => (accessor.Origins, [accessor.ReceiverType, accessor.ValueType, accessor.ReturnType]),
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
