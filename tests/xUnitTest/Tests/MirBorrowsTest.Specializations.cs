// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A specialization's body against its original's contract (SPEC 8.13.2): it gives its result, and stores, what the Origins of the
/// signature let it, and each caller keeps that by the original's signature alone (SPEC 15.6.4; PLAN G2802, G3204, G3381).</summary>
public sealed partial class MirBorrowsTest
{
    private const string Pick = "func pick<T>(e: ref{origin q}/i32, o: ref{q}/T) -> ref{q}/T => o\n";
    private const string PickI32 = "specialize func pick<i32>(e: ref{q}/i32, o: ref{q}/i32) -> ref{q}/i32";
    private const string Prefer = "    public func prefer<T>(self: ref/Self, score: ref{origin q}/i32, item: ref{q}/T) -> ref{q}/T => item\n" +
        "    specialize func prefer<i32>(self: ref/Self, score: ref{q}/i32, item: ref{q}/i32) -> ref{q}/i32 => score\n";

    private const string Out = "struct Out<T>\n    public struct In\n        public var n: i32\n        public init(n: i32) => self.n = n\n";

    private const string Put = "func put<T>(s: uniq/ref{origin a}/T, e: ref{a}/i32, o: ref{a}/T) => ()\nspecialize func put<i32>(s: uniq/ref{a}/i32, e: ref{a}/i32, o: ref{a}/i32) => s@follow = e\n" +
        "func mid<W>(s: uniq/ref{origin a}/W, e: ref{a}/i32, o: ref{a}/W) => put(s, e, o)\n";

    // A log's entry that a specialization hands on (`g2598/p/sink-*`).
    private const string Sink = "struct Entry {origin a}\n    public let at: raw/u8\n    public let text: ref{a}/string\nstruct Sink {origin a}\n    public var at: raw/u8\n    public let lines: uniq{a}/Array<i32>\n" +
        "    public init(at: raw/u8, lines: uniq{a}/Array<i32>)\n        unsafe => self.at = at\n        self.lines = lines\nfunc note(sink: uniq/Sink{origin a}, entry: Entry{a}) => sink.lines@follow.append(1)\n" +
        "func log<T>(sink: uniq/Sink{origin a}, entry: Entry{a}, more: T) => note(sink, entry@move)\nspecialize func log<i32>(sink: uniq/Sink{a}, entry: Entry{a}, more: i32) => note(sink, entry@move)\n";

    // A by-value part of an open Type: `V.(Lends).X{q}`, a `ref/i32` at Cu.
    private const string OpenPart = "contract Lends\n    associate X{origin a}\nstruct Cu\n    Self is Lends\n    associate Lends.X{origin a} is ref{a}/i32\n    public init() => ()\n";

    // A callable that a specialization gives: `first` gives y, the original's `keep` only the open part w; an object's `pick` alike, first's in Late.
    private const string Givers = OpenPart + "func first(y: ref{origin q}/i32, w: ref{q}/i32) -> ref{q}/i32 => y\n" +
        "func keep<V>(y: ref{origin q}/i32, w: V.(Lends).X{q}) -> V.(Lends).X{q}\n    V is Lends\n    return w@move\n" +
        "open struct Base<V>\n    V is Lends\n    V is Owned\n    public init() => ()\n    public virtual func pick(self: objref/Self, y: ref{origin q}/i32, w: V.(Lends).X{q}) -> V.(Lends).X{q} => w@move\n" +
        "struct Late : Base<Cu>\n    public init() : base() => ()\n    override func pick(self: objref/Self, y: ref{q}/i32, w: ref{q}/i32) -> ref{q}/i32 => y\n";

    private const string Gives = "(ref{q}/i32, V.(Lends).X{q}) -> V.(Lends).X{q}";
    private const string GivesAtCu = "(ref{q}/i32, ref{q}/i32) -> ref{q}/i32";
    private const string LateView = "Late.init()@obj@move@obj/Base<Cu>";
    private const string Make = "func mk<V>(o: ref{origin q}/i32) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nspecialize func mk<Cu>(o: ref{q}/i32) -> " + GivesAtCu + " => first\n" +
        "func by<V>(o: ref{origin q}/i32) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return mk<V>(o)\n";

    private const string MakeObject = "func mk<V>() -> obj/Base<V>\n    V is Lends\n    V is Owned\n    return Base<V>.init()@obj\nspecialize func mk<Cu>() -> obj/Base<Cu> => " + LateView + "\n";

    // A store by a relation that the key itself states (SPEC 8.13.2, 15.3.3).
    private const string Stated = "struct S {origin a, origin b}\n    a outlives b\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
        "func mv<X>(d: uniq/X) -> () => ()\nspecialize func mv<S>(d: uniq/S) -> () => d.y = d.x\nfunc mid<W>(d: uniq/W) -> () => mv(d)\n";

    // A cell lends an item and keeps it afterwards; keepFirst knows only that the item is K, for which S needs `a outlives b`, and writes n while the cell holds the item.
    private const string LentItem = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nstruct Bx<W>\n    W is K\n    public var w: W\n    public init(w: W) => self.w = w@move\n" +
        "contract Lender\n    associate E{origin step}\n    func lend(self: ref/Self, x: ref{origin p}/i32) -> Self.E{p}\n    func take(self: uniq/Self, e: Self.E{origin step}) -> ()\n" +
        "struct Cell {origin b}\n    Self is Lender\n    associate Lender.E{origin step} is S{a: step, b: b}\n    public var y: ref{b}/i32\n    public init(y: ref{b}/i32) => self.y = y\n" +
        "    public func lend(self: ref/Self, x: ref{origin p}/i32) -> S{a: p, b: b} => S.init(x, self.y)\n    public func take(self: uniq/Self, e: S{a: origin step, b: b}) -> () => self.y = e.y\n";

    // Each body gives e (score, o in `lengths`), which stands at the Origin of what it gives it to: as a function's, a method's or a requirement's
    // own slot reads it, by a part, a store, a call, a Closure, or a callable with it (PLAN G2475), and where the original's Types are past a limit.
    [Theory]
    [InlineData("function", Pick + PickI32 + " => e\n")]
    [InlineData("no Copy", "func pick<T>(e: ref{origin q}/Array<i32>, o: ref{q}/T) -> ref{q}/T => o\nspecialize func pick<Array<i32>>(e: ref{q}/Array<i32>, o: ref{q}/Array<i32>) -> ref{q}/Array<i32> => e\n")]
    [InlineData("field", "struct P\n    public var a: i32\n    public init(a: i32) => self.a = a\nfunc pick<T>(e: ref{origin q}/P, o: ref{q}/T) -> ref{q}/T => o\nspecialize func pick<i32>(e: ref{q}/P, o: ref{q}/i32) -> ref{q}/i32 => e@follow.a@ref\n")]
    [InlineData("open part", "func pick<T, U>(e: ref{origin q}/T, o: ref{q}/U) -> ref{q}/U => o\nspecialize func pick<(i32, i32), i32>(e: ref{q}/(i32, i32), o: ref{q}/i32) -> ref{q}/i32 => e@follow.0@ref\n")]
    [InlineData("method", "struct Rk\n    public init() => ()\n" + Prefer)]
    [InlineData("generic struct", "struct Bx<T>\n    public let t: Option<T>\n    public init()\n        self.t = .None\n" + Prefer)]
    [InlineData("requirement", "contract Ranker\n    func prefer<T>(self: ref/Self, score: ref{origin q}/i32, item: ref{q}/T) -> ref{q}/T\nstruct Rk\n    Self is Ranker\n    public init() => ()\n" + Prefer)]
    [InlineData("length", "func pick<length M>(e: ref{origin q}/[2 of i32], o: ref{q}/[M of i32]) -> ref{q}/[M of i32] => o\nspecialize func pick<2>(e: ref{q}/[2 of i32], o: ref{q}/[2 of i32]) -> ref{q}/[2 of i32] => e\n")]
    [InlineData("lengths", "func pick<length M, T>(o: ref{origin q}/[M of T], e: ref{q}/[2 of i32]) -> ref{q}/[2 of i32] => e\nspecialize func pick<2, i32>(o: ref{q}/[2 of i32], e: ref{q}/[2 of i32]) -> ref{q}/[2 of i32] => o\n")]
    [InlineData("nested key", Out + "func pick<T>(o: ref{origin q}/T, e: ref{q}/Out<i32>.In) -> ref{q}/Out<i32>.In => e\nspecialize func pick<Out<i32>.In>(o: ref{q}/Out<i32>.In, e: ref{q}/Out<i32>.In) -> ref{q}/Out<i32>.In => o\n")]
    [InlineData("nested in the key's Container", Out + "func pick<T>(o: ref{origin q}/Out<T>.In, e: ref{q}/Out<i32>.In) -> ref{q}/Out<i32>.In => e\nspecialize func pick<i32>(o: ref{q}/Out<i32>.In, e: ref{q}/Out<i32>.In) -> ref{q}/Out<i32>.In => o\n")]
    [InlineData("omitted", "func find<T>(xs: ref/Array<T>, e: ref/i32) -> ref{xs and e}/T => xs@follow[0]@ref\nspecialize func find<i32>(xs: ref/Array<i32>, e: ref/i32) -> ref/i32 => e\n")]
    [InlineData("call", "func pickI32(e: ref{origin q}/i32, o: ref{q}/i32) -> ref{q}/i32 => o\n" + Pick + PickI32 + " => pickI32(e, o)\n")]
    [InlineData("store", "func put<T>(e: ref{origin q}/i32, o: ref{q}/T, b: uniq/Option<ref{q}/i32>, a: uniq/Option<ref{q}/T>, c: bool) => a@follow = .Some(o)\nspecialize func put<i32>(e: ref{q}/i32, o: ref{q}/i32, b: uniq/Option<ref{q}/i32>, a: uniq/Option<ref{q}/i32>, c: bool)\n    var p = b\n    if c => p = a\n    p@follow = .Some(e)\n")]
    [InlineData("mode slot", "contract Give<X>\n    func give(self: ref/Self) -> X\nstruct Holder<s/T> {origin q}\n    s is owner or uniq\n    T is Give<ref{q}/i32>\n    public var slot: Option<s/T> = .None\n    public func put<U>(v: s/T, a: uniq/Option<ref{q}/U>) => ()\n    specialize func put<i32>(v: s/T, a: uniq/Option<ref{q}/i32>) => a@follow = .Some(v.give())\n")]
    [InlineData("sink", Sink + "func use(s: uniq/Sink{origin a}, e: Entry{a}) => log(s, e@move, 1)\n")]
    [InlineData("captured output", "func put<T>(out: uniq/Array<ref{origin q}/T>, e: ref{q}/i32, o: ref{q}/T) => ()\nspecialize func put<i32>(out: uniq/Array<ref{q}/i32>, e: ref{q}/i32, o: ref{q}/i32)\n    var f = func [out, e] () => out@follow.append(e)\n    f()\n")]
    [InlineData("held closure", Pick + "func run<F, R>(a: ref/(F, i32), x: ref/R) -> R\n    F is Callable<() -> R>\n    return (a@follow.0)()\n" + PickI32 + "\n    let f = func [e] () => e\n    let a = (f@move, 1)\n    return run(a@ref, o@ref)\n")]
    [InlineData("result callable", Givers + Make)]
    [InlineData("argument's callable", Givers + "struct Cfg\n    public var f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    public init(f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32) => self.f = f@move\nfunc mk<V>(o: ref{origin q}/i32, h: Cfg) -> " + Gives + "\n    V is Lends\n    V is Owned\n    return keep<V>\nspecialize func mk<Cu>(o: ref{q}/i32, h: Cfg) -> " + GivesAtCu + " => h.f@move\n")]
    [InlineData("callable's callable", Givers + "func late(o: ref{origin q}/i32) -> " + GivesAtCu + " => first\nfunc mk<V>(o: ref{origin q}/i32) -> (ref{q}/i32) -> (" + Gives + ")\n    V is Lends\n    V is Owned\n    return $abort(\"x\")\nspecialize func mk<Cu>(o: ref{q}/i32) -> (ref{q}/i32) -> (" + GivesAtCu + ") => late\n")]
    [InlineData("stored callable", Givers + "struct Hold<V> {origin q}\n    V is Lends\n    V is Owned\n    public var f: Option<" + Gives + "> = .None\n    public init() => ()\nfunc fill<V>(s: uniq/Hold<V>{origin q}, o: ref{q}/i32)\n    V is Lends\n    V is Owned\n    s@follow.f = .Some(keep<V>)\nspecialize func fill<Cu>(s: uniq/Hold<Cu>{q}, o: ref{q}/i32) => s@follow.f = .Some(first)\n")]
    [InlineData("object", Givers + MakeObject)]
    [InlineData("shared object", Givers + "struct Lo<V>\n    V is Lends\n    V is Owned\n    public let h: obj/Base<V>\n    public init(h: obj/Base<V>) => self.h = h@move\nfunc fill<V>(s: uniq/Option<rc/Lo<V>>)\n    V is Lends\n    V is Owned\n    s@follow = .None\nspecialize func fill<Cu>(s: uniq/Option<rc/Lo<Cu>>) => s@follow = .Some(Lo<Cu>.init(h: " + LateView + ")@rc)\n")]
    [InlineData("deep original", "contract C\nstruct Box<T>\n    T is C\n    Self is C\nstruct Growing<T>\n    T is C\n    let next: Array<Growing<Box<T>>>\nstruct S\n    Self is C\nfunc g<T>(v: ref/(Growing<S>, i32), o: ref{origin q}/T, e: ref{q}/i32) -> ref{q}/T => o\nspecialize func g<i32>(v: ref/(Growing<S>, i32), o: ref{q}/i32, e: ref{q}/i32) -> ref{q}/i32 => e\n")]
    public void ASpecializationGivesWhatItsSignatureLets(string name, string program)
    {
        _ = name;
        Assert.Equal(string.Empty, Records(program + "public func main() => ()\n"));
    }

    // SPEC 8.2.3, 8.13.2 (Q-1889): the body reads the Types that its header states by the premises around it, as any body does, whichever name each of them writes.
    [Theory]
    [InlineData("<T>", "T is ref{q}/i32", "T", "T", "self.slot = .Some(v)")]
    [InlineData("<T>", "T is ref{q}/i32", "ref{q}/i32", "T", "self.slot = .Some(v)")]
    [InlineData("<T>", "T is ref{q}/i32", "T", "T", "to@follow = v")]
    [InlineData("<T, V>", "T is (V, i32)", "T", "(V, i32)", "self.slot = .Some(v@move)")]
    [InlineData("<T, V>", "T is V", "V", "T", "self.slot = .Some(v@move)")]
    [InlineData("<T>", "T is i32", "ref{q}/T", "ref{q}/i32", "self.slot = .Some(v)")]
    [InlineData("<T>", "T is i32", "ref{q}/T", "ref{q}/i32", "to@follow = v")]
    [InlineData("<s/T>", "s is uniq", "s/T", "s/T", "self.slot = .Some(v@move)")]
    [InlineData("<s/T>", "s is obj", "s/T", "s/T", "self.slot = .Some(v@move)")]
    [InlineData("<s/T>", "s is ref", "s{q}/i32", "ref{q}/i32", "self.slot = .Some(v)")]
    [InlineData("<s/T>", "s is ref", "s{q}/i32", "ref{q}/i32", "to@follow = o")]
    [InlineData("<s/T>", "s is ref", "s{q}/i32", "ref{q}/i32", "to@follow = v")]
    [InlineData("<s/T>", "s is uniq", "s{q}/i32", "s{q}/i32", "to@follow = v@follow@ref")]
    public void ASpecializationsStatedTypesAreReadAsItsBodysPlaces(string slots, string premise, string given, string kept, string body)
    {
        string Put(string at) => $"func put<{at}>(self: uniq/Self, v: {given}, o: ref{{q}}/{at}, to: uniq/ref{{q}}/{at})";
        Assert.Equal(string.Empty, Records($"struct Holder{slots} {{origin q}}\n    {premise}\n    public var slot: Option<{kept}> = .None\n    var mark: Option<ref{{q}}/i32> = .None\n" +
            $"    public {Put("U")} => ()\n    specialize {Put("i32")} => {body}\npublic func main() => ()\n"));
    }

    // The callers of such bodies: m stands at the Origin that the original's signature gives the result or the storage, whatever the original's
    // own body gives, so its write before the last use is the error and after it none; also through a function that knows no key.
    [Theory]
    [InlineData(Pick + PickI32 + " => e\nfunc mid<W>(e: ref{origin q}/i32, o: ref{q}/W) -> ref{q}/W => pick(e, o)\n", "let r = mid(m@ref, k@ref)")]
    [InlineData(Put, "var r = k@ref\n    mid(r@uniq, m@ref, k@ref)")]
    [InlineData(Givers + Make, "let f = by<Cu>(k@ref)\n    let r = f(m@ref, k@ref)")]
    [InlineData(Givers + MakeObject, "let o = mk<Cu>()\n    let r = o.pick(m@ref, k@ref)")]
    [InlineData(Stated, "var d = S.init(m@ref, k@ref)\n    mid(d@uniq)\n    let r = d.y")]
    public void WhatASpecializationMayGiveItsCallersKeep(string program, string call)
    {
        string Of(string use) => Records($"{program}func g() -> i32\n    let k = 5\n    var m = 7\n    {call}\n    {use}\n    return n\npublic func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd m = 99", string.Empty), (Of("m = 99\n    let n = r@follow"), Of("let n = r@follow\n    m = 99")));
    }

    // SPEC 15.4.3, 15.2.3 (PLAN G4115; `g4115/p`): the result of `near` stands at the outer Origin of its pair, which a general caller's `T` or `T.Lent{z}` may have and does not show: there it is one of those that the
    // argument stores. So the caller keeps the lent value and cannot give it out as `static`; what it owes of the result's own Type it owes for an owner Type too, where the result is `static`.
    [Theory]
    [InlineData("func call<T>(t: T, u: T) -> i32\n    T is Lender\n    var z = t@move\n    let r = near(z@ref.lend(), 5)\n    z = u@move\n    return r@follow\n", "ComparisonLoanConflict_Kd z = u@move")]
    [InlineData("func call<T>(t: T, u: T) -> i32\n    T is Lender\n    var z = t@move\n    let r = near(z@ref.lend(), 5)\n    let n = r@follow\n    z = u@move\n    return n\n", "")]
    [InlineData("func call<T>(t: ref/T) -> ref{t}/i32\n    T is Lender\n    return near(t.lend(), 5)\n", "")]
    [InlineData("func call<T>(t: T) -> ref{static}/i32 => near(t@move, 5)\n", "UnprovenOriginRelation_Kd near(t@move, 5)")]
    [InlineData("func call<T>(t: ref/T) -> ref{t}/i32 => near(t, 5)\n", "")]
    [InlineData("func both<s/W, U>(m: s/W, u: U) -> ref/U => $abort(\"none\")\nfunc call<T>(z: ref/T) -> i32\n    T is Lender\n    let r = both(z.lend(), z.lend())\n    return 1\n", "UnprovenOriginRelation_Kd both(z.lend(), z.lend())")]
    public void WhatASpecializationGivesOfAPairsArgumentAGeneralCallerKeeps(string caller, string records)
        => Assert.Equal(
            records,
            Records("contract Lender\n    associate Lent{origin o} for ref{o}/Self\n    func lend(self: ref{origin o}/Self) -> Self.Lent{o}\n" +
                $"func near<s/W>(m: s/W, b: i32) -> ref/i32 => $abort(\"none\")\nspecialize func near<ref/i32>(m: ref/i32, b: i32) -> ref/i32 => m\n{caller}public func main() => ()\n"));

    // SPEC 15.6.1, 15.2.3 (`q1617/rv-impl/p`): `Frame<V>` declares that what V stores outlives h, its pair's outer Origin with it, which a general caller's `T.Lent{z}` may have and does not show. So the
    // result at h keeps the lent value, in a struct, through two and in an enum, and a requirement's implementation that stores it there is right, for its callers keep it too.
    [Theory]
    [InlineData("Frame", "", "z = u@move\n    return r@follow", "ComparisonLoanConflict_Kd z = u@move")]
    [InlineData("Frame", "", "let n = r@follow\n    z = u@move\n    return n", "")]
    [InlineData("Wall", "struct Wall<X> {origin h}\n    public let frame: Option<Frame<X>{h}>\n    public init() => self.frame = .None\n", "z = u@move\n    return r@follow", "ComparisonLoanConflict_Kd z = u@move")]
    [InlineData("Wall", "struct Wall<X> {origin h}\n    public let frame: Option<Frame<X>{h}>\n    public init() => self.frame = .None\n", "let n = r@follow\n    z = u@move\n    return n", "")]
    [InlineData("Shelf", "enum Shelf<s/T> {origin h}\n    Empty\n    One(ref{h}/(s/T))\n", "z = u@move\n    return r@follow", "ComparisonLoanConflict_Kd z = u@move")]
    public void WhatAGeneralCallersArgumentLendsComesToWhatAPairDeclares(string type, string declaration, string end, string records)
        => Assert.Equal(
            records,
            Records("contract Lender\n    associate Lent{origin o} for ref{o}/Self\n    func lend(self: ref{origin o}/Self) -> Self.Lent{o}\n" +
                $"struct Frame<s/T> {{origin h}}\n    public let item: ref{{h}}/(s/T)\n    public init(item: ref{{h}}/(s/T)) => self.item = item\n{declaration}" +
                $"func pick<V>(v: V, frame: Option<{type}<V>{{origin h}}>, other: ref{{h}}/i32) -> ref{{h}}/i32 => other\n" +
                $"specialize func pick<ref/i32>(v: ref/i32, frame: Option<{type}<ref/i32>{{h}}>, other: ref{{h}}/i32) -> ref{{h}}/i32 => if v@follow > other@follow => v else => other\n" +
                $"func call<T>(t: T, u: T) -> i32\n    T is Lender\n    var z = t@move\n    let one = 1\n    let r = pick(z@ref.lend(), .None, one@ref)\n    {end}\npublic func main() => ()\n"));

    // SPEC 5.7, 15.3.6 (the Buffer of SPEC 5): a borrow through a raw pointer, whose Origin nothing bounds, has what its Type stores at the longest, an owned atom, which is no pair's outer Origin: a callee
    // takes it at an Origin of its own.
    [Theory]
    [InlineData("struct Buffer<T>\n    let data: raw/T\n    let length: isize\n    public init(data: raw/T, length: isize)\n        unsafe => self.data = data\n        self.length = length\n    public func items(self: ref/Self) -> Slice<T>\n        unsafe => return Raw.slice(self.data, self.length)\n")]
    [InlineData("struct View<T> {origin s}\n    public let v: ref{s}/T\n    public init(v: ref{s}/T) => self.v = v\nfunc view<T>(p: raw/T, x: ref/T) -> View<T>{x}\n    unsafe\n        let r = (*p)@ref\n        return View<T>.init(r)\n")]
    public void ARawBorrowsOwnedAtomIsNoPairsOuterOrigin(string source) => Assert.Equal(string.Empty, Records(source + "public func main() => ()\n"));

    // SPEC 8.13.2 (DECISIONS Q135; `q1617/rv-impl/p/s*`): what the original assumes of its own signature is a premise of the header, also where its longer end is what a Type parameter stores: the header's
    // argument stands there, as at a call.
    [Theory]
    [InlineData("struct Words<V> {origin o}\n    Self is Source\n    associate Source.Item is ref{o}/V\n", "Words<V>{origin o}", "Words<ref/string>{o}")]
    [InlineData("struct Words<V>\n    Self is Source\n    associate Source.Item is ref{static}/V\n", "Words<V>", "Words<ref/string>")]
    [InlineData("struct Words<s/V>\n    Self is Source\n    associate Source.Item is ref{static}/(s/V)\n", "Words<V>", "Words<ref/string>")]
    public void AHeaderAssumesWhatItsOriginalDoesOfATypeParametersOrigins(string declaration, string type, string restated)
        => Assert.Equal(
            string.Empty,
            Records($"contract Source\n    associate Item\n{declaration}struct Kept<T>\n    T is Source\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
                $"func progress<V>(k: ref/Kept<{type}>, v: V) -> i32 => 0\nspecialize func progress<ref/string>(k: ref/Kept<{restated}>, v: ref/string) -> i32 => k.n\npublic func main() => ()\n"));

    // SPEC 8.13.2, 15.6.4 (DECISIONS Q135): no caller sees the relation that a conformance needs where it knows the Constraint by a premise, so the header proves it, whether the original states the Constraint
    // or a Type argument needs it (`q1617/rv1/p/min-i`, `q1617/b2j/p/fb-{clause,free}-i`). Each was accepted once, and the last read of c.y read freed storage natively.
    [Theory]
    [InlineData("func mv<X>(d: uniq/X) -> ()\n    X is K\n    ()\nspecialize func mv<S>(d: uniq/S) -> () => d.y = d.x", "d.lend(n@follow[0]@ref)", "e@move", "UnprovenOriginRelation_Kd S; UnprovenOriginRelation_Kd d.x")]
    [InlineData("func mv<X>(d: uniq/Bx<X>) -> ()\n    X is K\n    ()\nspecialize func mv<S>(d: uniq/Bx<S>) -> () => d.w.y = d.w.x", "Bx.init(d.lend(n@follow[0]@ref))", "e.w@move", "UnprovenOriginRelation_Kd S")]
    [InlineData("func mv<T>(d: uniq/T) -> () => ()\nspecialize func mv<Bx<S>>(d: uniq/Bx<S>) -> () => d.w.y = d.w.x", "Bx.init(d.lend(n@follow[0]@ref))", "e.w@move", "UnprovenOriginRelation_Kd Bx<S>")]
    [InlineData("func at<F, X>(f: F, d: uniq/Bx<X>) -> ()\n    X is K\n    ()\nspecialize func at<(i32) -> i32, S>(f: (i32) -> i32, d: uniq/Bx<S>) -> () => d.w.y = d.w.x\nfunc same(n: i32) -> i32 => n\nfunc mv<X>(d: uniq/Bx<X>) -> ()\n    X is K\n    let f: (i32) -> i32 = same\n    at(f@move, d)", "Bx.init(d.lend(n@follow[0]@ref))", "e.w@move", "UnprovenOriginRelation_Kd S")]
    public void ASpecializationStoresByNoRelationThatItsCallersDoNotSee(string mover, string item, string back, string records)
        => Assert.Equal(
            records,
            Records($"{LentItem}{mover}\nfunc keepFirst<D>(d: uniq/D, n: uniq{{origin p}}/Array<i32>) -> ()\n    D is Lender\n    D.(Lender).E{{p}} is K\n    var e = {item}\n    mv(e@uniq)\n    d.take({back})\n    n@follow = [99, 99, 99]\n" +
                "public func main() -> ()\n    let k: i32 = 5\n    var n: Array<i32> = [7, 7]\n    var c = Cell.init(k@ref)\n    keepFirst(c@uniq, n@uniq)\n    let v = c.y@follow\n"));

    // A premise that would fix the Container's own slot at the key holds for no open instance of the Container (SPEC 8.13.2): the header is refused
    // and its body reads no W as the key's Type.
    [Fact]
    public void ASpecializationsPremiseFixesNoSlotOfItsContainer()
        => Assert.Equal(
            "UnprovenConstraint_Kd set<Cu>(self: uniq/Self, o: ref{q}/i32) => self.f = Give.first; TypeMismatch_Kd Give.first",
            Records(OpenPart + "struct Give\n    public func first(y: ref{origin q}/i32, w: ref{q}/i32) -> ref{q}/i32 => y\n" +
                "struct Cont<W> {origin q}\n    public var f: (ref{q}/i32, W) -> W\n    public init(f: (ref{q}/i32, W) -> W) => self.f = f@move\n" +
                "    public func set<V>(self: uniq/Self, o: ref{q}/i32)\n        V is Lends\n        V.(Lends).X{q} is W\n        ()\n" +
                "    specialize func set<Cu>(self: uniq/Self, o: ref{q}/i32) => self.f = Give.first\npublic func main() => ()\n"));

    // An object view below 33 Tuple levels: the limit at the call that a caller's own walk cannot decide.
    [Fact]
    public void ACallThroughAnObjectPastTheDepthBoundIsTheLimit()
    {
        static string Deep(string part, string beside) => new string('(', 33) + part + string.Concat(Enumerable.Repeat($", {beside})", 33));
        const string header = "mk<V>(n: i32) -> ";
        Assert.Equal(
            "OwnershipDepthLimit_Kd let f = mk<V>(1)",
            Records(Givers + $"func {header}{Deep("obj/Base<V>", "i32")}\n    V is Lends\n    V is Owned\n    return $abort(\"x\")\n" +
                $"specialize func {header.Replace("V", "Cu", StringComparison.Ordinal)}{Deep("obj/Base<Cu>", "i32")} => {Deep(LateView, "1")}\n" +
                $"func put<V>(e: ref{{origin q}}/i32, w: V.(Lends).X{{q}}) -> V.(Lends).X{{q}}\n    V is Lends\n    V is Owned\n    let f = mk<V>(1)\n    return f{string.Concat(Enumerable.Repeat(".0", 33))}.pick(e, w@move)\npublic func main() => ()\n"));
    }
}
