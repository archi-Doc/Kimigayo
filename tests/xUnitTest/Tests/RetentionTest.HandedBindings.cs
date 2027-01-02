// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a caller counts through a callable that it hands over, where the callee's Types are open (SPEC 15.6.4: "by this section applied to
/// that callable's instantiated signature"; the owner's O-926 (K), O-981 (1); PLAN G2648, part 1): the callee's body, checked once, may hand on what a
/// function that it calls forms, whose specialization knows the open part. Each row is labelled from SPEC before any run and read in both orders: the
/// write before the last use is the error, after it none. Fail-before on dfbcea921: every invalid program accepted; run natively there, nearly all of
/// the unit's programs read freed storage (91 for 5 at O0 and O2, `artifacts/units/g2648/impl/nat-base.tsv`, `nat-base2.tsv`).</summary>
public sealed partial class RetentionTest
{
    // What stands in a Box and behind a Cu, formed by a specialization of a function that shows neither.
    private const string Behind = "struct Box\n    public var a: Array<i64>\n    public init(a: Array<i64>) => self.a = a@move\n" +
        "struct Cu {origin c}\n    public let v: ref{c}/Array<i64>\n    public init(v: ref{c}/Array<i64>) => self.v = v\n" +
        "group Fx\n    public func peek<T>(x: ref/T) -> ref{x}/Array<i64> => $abort(\"peek\")\n" +
        "    specialize func peek<Box>(x: ref/Box) -> ref{x}/Array<i64> => x@follow.a@ref\n" +
        "    specialize func peek<Cu>(x: ref/Cu) -> ref{x}/Array<i64> => x@follow.v\n" +
        "func same(x: ref/Array<i64>) -> ref{x}/Array<i64> => x\n";

    // An object view out of an open part, whose handle stands in a Bo.
    private const string Views = "open struct Ba\n    public var a: Array<i64>\n    public init(a: Array<i64>) => self.a = a@move\nstruct De: Ba\n    public init(a: Array<i64>) : base(a@move) => ()\n" +
        "struct Hb\n    public var f: Ba\n    public init(f: Ba) => self.f = f@move\nstruct Bo\n    public var o: obj/Ba\n    public init(o: obj/Ba) => self.o = o@move\n" +
        "group Vx\n    public func view<T>(x: ref/T) -> objref{x}/Ba => $abort(\"view\")\n    specialize func view<Bo>(x: ref/Bo) -> objref{x}/Ba => x@follow.o@objref\n" +
        "func samev(x: objref/Ba) -> objref{x}/Ba => x\n";

    private const string OfBo = "func g(b: uniq/Bo, nb: Bo, h: ref/Hb, d: objref/De)\n";

    // An open struct that shows no Array, and a derived one that lends its own.
    private const string Hiding = "open struct Op\n    public init() => ()\n    public virtual func arr(self: objref/Self) -> ref{self}/Array<i64> => $abort(\"arr\")\n" +
        "    public func look(self: objref/Self) -> ref{self}/Array<i64> => self.arr()\n" +
        "struct Hid: Op\n    public var a: Array<i64>\n    public init(a: Array<i64>) : base() => self.a = a@move\n    override func arr(self: objref/Self) -> ref{self}/Array<i64> => self.a@ref\n";

    private const string OfOp = "func g(b: uniq/(obj/Op), nb: obj/Op)\n";

    private const string ToOp = "    let r = f(b@follow@objref, same)\n";

    private const string Lend = "k: (ref{t}/Array<i64>) -> K) -> K => ";

    private const string Peek = "k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n";

    private const string OfBox = "func g(b: uniq/Box, nb: Box, o: ref/Array<i64>)\n";

    private const string ToBox = "    let r = f(b@follow@ref, same)\n";

    private const string OverBox = "b@follow = nb@move";

    // A text formed behind an open key, and the ordinary way to a text: a requirement's result.
    private const string Texts = "contract HasName\n    func name(self: ref/Self) -> ref{self}/string\nstruct Tag\n    public var n: string\n    public init(n: string) => self.n = n@move\n" +
        "func textOf<C>(c: ref/C) -> ref{c}/string => $abort(\"textOf\")\nspecialize func textOf<Tag>(c: ref/Tag) -> ref{c}/string => c@follow.n@ref\n" +
        "func sames(x: ref/string) -> ref{x}/string => x\n";

    private const string OfTag = "func g<U is HasName>(u: ref/U, b: uniq/Tag, nb: Tag)\n    let r = by(u, b@follow@ref, sames)\n";

    // The place is a parameter of a handed callable; the value what a borrow of the open part forms (a referent's part, a borrow read through it).
    [Theory]
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" + OfBox + ToBox)] // u-dir
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc g<U>(b: uniq/U, nb: U)\n" + ToBox)] // u-opn: open at the caller too
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc g(b: uniq/Array<i64>, nb: Array<i64>)\n    let c = Cu.init(b@follow@ref)\n    let r = f(c@ref, same)\n")] // u-rd
    [InlineData("group Ux\n    public func peek<T>(x: uniq/T) -> uniq{x}/Array<i64> => $abort(\"peek\")\n    specialize func peek<Box>(x: uniq/Box) -> uniq{x}/Array<i64> => x@follow.a@uniq\n" +
        "func sameu(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\nfunc f<T, K> {origin t} (x: uniq{t}/T, k: (uniq{t}/Array<i64>) -> K) -> K => k(Ux.peek(x@move))\n" + OfBox + "    let r = f(b@follow@uniq, sameu)\n")] // u-uq
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, k: ((ref{t}/Array<i64>, i64)) -> K) -> K => k((Fx.peek(x), 1))\nfunc first {origin q} (x: (ref{q}/Array<i64>, i64)) -> ref{q}/Array<i64> => x.0\n" + OfBox + "    let r = f(b@follow@ref, first)\n")] // a part of the parameter
    [InlineData("struct H<T> {origin s}\n    public let g: ref{s}/T\n    public init(g: ref{s}/T) => self.g = g\nfunc f<T, K> {origin t} (h: ref/H<T>{t}, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(h@follow.g))\n" +
        OfBox + "    let h = H.init(b@follow@ref)\n    let r = f(h@ref, same)\n")] // u-nst: the value in a Field behind a borrow
    [InlineData("struct Step<K> {origin t}\n    public let k: (ref{t}/Array<i64>) -> K\n    public init(k: (ref{t}/Array<i64>) -> K) => self.k = k@move\n" +
        "func f<T, K> {origin t} (x: ref{t}/T, s: ref/Step<K>{t}) -> K => s@follow.k(Fx.peek(x))\n" + OfBox + "    let s = Step<ref/Array<i64>>.init(same)\n    let r = f(b@follow@ref, s@ref)\n")] // kfield: the callable in a Field
    [InlineData("group Ix\n    public func walk<T>(x: ref/T) -> ArrayIterator<i64>{x} => $abort(\"walk\")\n    specialize func walk<Box>(x: ref/Box) -> ArrayIterator<i64>{x} => x@follow.a.iterate()\n" +
        "func f<T, K> {origin t} (x: ref{t}/T, k: (ArrayIterator<i64>{t}) -> K) -> K => k(Ix.walk(x))\nfunc itself(x: ArrayIterator<i64>) -> ArrayIterator<i64>{x.source} => x@move\n" + OfBox + "    var r = f(b@follow@ref, itself)\n")] // iter: the T of a Loan<T>
    public void AHandedCallableTakesWhatTheCodeBehindTheBodyForms(string program) => InBothOrders(Behind + program, OverBox);

    // SPEC 3.3.1, 6.4.5, 15.6.4: behind a view of an open struct stands an object whose Fields the view's Type does not show, so what the body hands on may lie in
    // it, however the body reaches it (a virtual, a base member), wherever the view stands and whatever takes the borrow; the header decides,
    // never the body. One reading with the contract's own result (`AVirtualResultProtectsTheFieldsItsViewHides`). PLAN G2881.
    [Theory]
    [InlineData("func f<K> {origin t} (m: objref{t}/Op, " + Lend + "k(m.arr())\n" + OfOp + ToOp)] // o-ba
    [InlineData("func f<K> {origin t} (m: objref{t}/Op, " + Lend + "k(m.look())\n" + OfOp + ToOp)] // w-base
    [InlineData("func f<K> {origin t} (m: objref{t}/Op, y: ref{t}/Array<i64>, " + Lend + "k(y)\n" + OfOp + "    let y: Array<i64> = [1]\n    let r = f(b@follow@objref, y@ref, same)\n")] // p-*: a harmless body under the same header
    [InlineData("func un(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\nfunc f<K> {origin t} (m: objuniq{t}/Op, k: (uniq{t}/Array<i64>) -> K) -> K => $abort(\"f\")\n" + OfOp + "    let r = f(b@follow@objuniq, un)\n")] // o-uq
    [InlineData("struct Hv {origin c}\n    public let v: objref{c}/Op\n    public init(v: objref{c}/Op) => self.v = v\nfunc f<K> {origin t} (h: Hv{t}, " + Lend + "k(h.v.arr())\n" + OfOp + "    let r = f(Hv.init(b@follow@objref), same)\n")] // h-fld
    [InlineData("func f<K> {origin t} (p: (objref{t}/Op, i64), " + Lend + "k(p.0.arr())\n" + OfOp + "    let r = f((b@follow@objref, 1), same)\n")] // h-tup
    [InlineData("func run(x: Slice<i64>) -> Slice<i64>{x.source} => x\nfunc f<K> {origin t} (m: objref{t}/Op, k: (Slice<i64>{t}) -> K) -> K => k(m.arr()@follow.slice())\n" + OfOp + "    let r = f(b@follow@objref, run)\n")] // t-run
    [InlineData("func head(x: ref/Array<i64>) -> ref{x}/i64 => x@follow[0]@ref\nfunc samei(x: ref/i64) -> ref{x}/i64 => x\n" +
        "func f<K> {origin t} (m: objref{t}/Op, g: (ref{t}/Array<i64>) -> ref{t}/i64, k: (ref{t}/i64) -> K) -> K => k(g(m.arr()))\n" + OfOp + "    let r = f(b@follow@objref, head, samei)\n")] // t-chain: a lender's argument
    [InlineData("func f<W> {origin t} (m: objref{t}/Op, out: uniq/Option<W>, k: (ref{t}/Array<i64>) -> W) -> () => out@follow = .Some(k(m.arr()))\n" + OfOp + "    var r: Option<ref/Array<i64>> = .None\n    f(b@follow@objref, r@uniq, same)\n")] // o-ws: a written storage
    public void AHandedCallableTakesWhatAnOpenViewHides(string program) => InBothOrders(Behind + Hiding + program, OverBox);

    // "These rules compose through any number of such calls": a forwarder, two hands in a row, filters at a written and at a per-call Origin (what one gives
    // lasts as long as what it takes, so no filter starts a chain), a requirement whose result is a projection at its per-call Origin.
    [Theory]
    [InlineData("func h<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc f<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => h(x, k@move)\n" + OfBox + ToBox)] // u-mid
    [InlineData("func f<T, M, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> M, l: (M) -> K) -> K => l(k(Fx.peek(x)))\n" + OfBox + "    let r = f(b@follow@ref, same, same)\n")] // u-two
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, trim: (ref{t}/Array<i64>) -> ref{t}/Array<i64>, skip: (ref{t}/Array<i64>) -> ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(skip(trim(Fx.peek(x))))\n" +
        OfBox + "    let r = f(b@follow@ref, same, same, same)\n")] // filt2
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, trim: (ref/Array<i64>) -> ref/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(trim(Fx.peek(x)))\n" + OfBox + "    let r = f(b@follow@ref, same, same)\n")] // b-trim
    [InlineData("contract Gives\n    associate X{origin a}\n    func mk(self: ref/Self, x: ref/Array<i64>) -> Self.(Gives).X{x}\nstruct S\n    Self is Gives\n    associate Gives.X{origin a} is ref{a}/Array<i64>\n    public init() => ()\n" +
        "    public func mk(self: ref/Self, x: ref/Array<i64>) -> ref{x}/Array<i64> => x\nfunc f<T, V is Gives, K> {origin t} (x: ref{t}/T, v: ref/V, k: (V.(Gives).X{t}) -> K) -> K\n    return k(v@follow.mk(Fx.peek(x)))\n" +
        OfBox + "    let m = S.init()\n    let r = f(b@follow@ref, m@ref, same)\n")] // prjp
    public void AChainOfHandedCallablesTakesIt(string program) => InBothOrders(Behind + program, OverBox);

    // A storage that the callable writes: a slot, a sink's Field; and a storage that a callable lends, which the body can call only with what peek forms
    // ("from which the callee's body may form that input"): v stands in r.
    [Theory]
    [InlineData(
        "func f<T, S> {origin t} (x: ref{t}/T, s: uniq/S, k: (uniq/S, ref{t}/Array<i64>) -> ()) => k(s@move, Fx.peek(x))\nfunc set {origin q} (slot: uniq/ref{q}/Array<i64>, x: ref{q}/Array<i64>) => slot@follow = x\n" +
            OfBox + "    var r = o\n    f(b@follow@ref, r@uniq, set)\n",
        OverBox)] // u-set
    [InlineData(
        "contract Sink<X>\n    func absorb(self: uniq/Self, x: X)\nstruct Keep {origin q}\n    Self is Sink<ref{q}/Array<i64>>\n    public var last: Option<ref{q}/Array<i64>> = .None\n    public init() => ()\n" +
            "    public func absorb(self: uniq/Self, x: ref{q}/Array<i64>) => self.last = .Some(x)\nfunc f<T, S is Sink<ref{x}/Array<i64>>>(x: ref/T, s: uniq/S)\n    s@follow.absorb(Fx.peek(x))\n" +
            "func g(b: uniq/Box, nb: Box)\n    var r: Keep{b} = Keep.init()\n    f(b@follow@ref, r@uniq)\n",
        OverBox)] // u-snk
    [InlineData(
        "func f<T, S> {origin t, origin u} (x: ref{t}/T, v: ref{t}/i64, s: uniq{u}/S, at: (uniq{u}/S, ref{t}/Array<i64>) -> uniq{u}/ref{t}/i64)\n    t outlives u\n    at(s@move, Fx.peek(x))@follow = v\n" +
            "func slot {origin q} (s: uniq/ref{q}/i64, k: ref{q}/Array<i64>) -> uniq{s}/ref{q}/i64 => s@move\nfunc g(x: ref/Box, b: uniq/i64, o: ref/i64)\n    var r = o\n    f(x, b@follow@ref, r@uniq, slot)\n",
        "b@follow = 3")] // c-key's shape
    public void AStorageBehindAHandedCallableTakesIt(string program, string write) => InBothOrders(Behind + program, write);

    // A shown value that cannot fill the place is no reason to leave x out: its Origin is its own, shorter by a clause, or a requirement's per-call one
    // that lasts no longer than u; or no rule of SPEC forms the place's from what its Type shows, or from what a callable gives whose argument the
    // body cannot form.
    [Theory]
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" + OfBox + "    let r = f(b@follow@ref, o, same)\n")] // ownorig
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    t outlives y\n    return k(Fx.peek(x))\n" + OfBox + "    let r = f(b@follow@ref, o, same)\n")] // a-short
    [InlineData(Behind + "struct Ho {origin s}\n    public let n: ref{s}/i64\n    public init(n: ref{s}/i64) => self.n = n\n    public func run<T, K>(self: ref/Self, x: ref{s}/T, k: (ref{s}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" +
        "func g(b: uniq/Box, nb: Box)\n    let n: i64 = 1\n    let h = Ho.init(n@ref)\n    let r = h.run(b@follow@ref, same)\n")] // a-slot: the hand names the struct's Origin
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, z: ref{t}/Option<T>, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" + OfBox + "    let z: Option<Box> = .None\n    let r = f(b@follow@ref, z@ref, same)\n")] // d-opt: the open part of z may hold any, and shows none
    [InlineData(Behind + "func f<E, K> {origin t} (y: E, z: ref{t}/Option<E>, k: (ref{t}/Array<i64>) -> K) -> K => $abort(\"f\")\nfunc g(b: uniq/Array<i64>, nb: Array<i64>)\n" +
        "    let z: Option<Cu> = .None\n    let r = f(Cu.init(b@follow@ref), z@ref, same)\n")] // y open by value, whose Origins last t by z's well-formedness
    [InlineData(Behind + "func f<T, K> {origin t, origin u} (x: ref{t}/T, z: ref{u}/i64, k: (ref{t and u}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" + OfBox + "    let n: i64 = 1\n    let r = f(b@follow@ref, n@ref, same)\n")] // c-meet
    [InlineData(Behind + Views + "func f<T, K> {origin t} (x: ref{t}/T, k: (objref{t}/Ba) -> K) -> K => k(Vx.view(x))\n" + OfBo + "    var r = f(b@follow@ref, samev)\n")] // v-obj0: no other value at all; a view is no may-answer
    [InlineData(Behind + Views + "func f<T, K> {origin t} (x: ref{t}/T, z: ref{t}/Hb, k: (objref{t}/Ba) -> K) -> K => k(Vx.view(x))\n" + OfBo + "    var r = f(b@follow@ref, h, samev)\n")] // w-view: 13.5.6, of a handle, not of a Field
    [InlineData(Behind + "func fst {origin q} (p: (ref{q}/Array<i64>, i64)) -> ref{q}/Array<i64> => p.0\n" +
        "func f<T, K> {origin t} (x: ref{t}/T, trim: ((ref{t}/Array<i64>, i64)) -> ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(trim((Fx.peek(x), 1)))\n" +
        OfBox + "    let r = f(b@follow@ref, fst, same)\n")] // h-tup: an argument that holds a borrow
    [InlineData(Behind + "func swap {origin q} (s: uniq/ref{q}/Array<i64>, p: (ref{q}/Array<i64>, i64)) -> ref{q}/Array<i64>\n    let old = s@follow\n    s@follow = p.0\n    return old\n" +
        "func f<T, S> {origin t} (x: ref{t}/T, s: uniq/S, put: (uniq/S, (ref{t}/Array<i64>, i64)) -> ref{t}/Array<i64>)\n    _ = put(s@move, (Fx.peek(x), 1))\n" +
        OfBox + "    var r = o\n    f(b@follow@ref, r@uniq, swap)\n")] // h-swap: the same at a write
    [InlineData(Behind + "func peeku<T>(x: uniq/T) -> uniq{x}/Array<i64> => $abort(\"peek\")\nspecialize func peeku<Box>(x: uniq/Box) -> uniq{x}/Array<i64> => x@follow.a@uniq\n" +
        "func samex(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\n" +
        "func f<T, K> {origin t} (x: uniq{t}/T, y: ref/uniq{t}/Array<i64>, k: (uniq{t}/Array<i64>) -> K) -> K => k(peeku(x@move))\n" +
        "func g(b: uniq/Box, nb: Box, y: ref/uniq/Array<i64>)\n    var r = f(b@follow@uniq, y, samex)\n")] // l-uqsh: an exclusive borrow behind a shared one
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref/uniq{t}/Array<i64>, " + Peek +
        "func g(b: uniq/Box, nb: Box, y: ref/uniq/Array<i64>)\n    let r = f(b@follow@ref, y, same)\n")] // l-uqref: what is formed through it lasts u alone
    [InlineData(Behind + "struct Own\n    let cell: raw/u8\n    public init() => self.cell = null\nfunc f<T, K> {origin t} (x: ref{t}/T, y: ref{t}/Own, " + Peek +
        OfBox + "    let y = Own.init()\n    let r = f(b@follow@ref, y@ref, same)\n")] // r-own: storage that no Type shows
    [InlineData(Behind + "func run {origin q} (g: ((i64) -> ref{q}/Array<i64>, i64), z: ref{q}/i64) -> i64 => 1\n" +
        "func f<T, K> {origin t} (x: ref{t}/T, hh: (((i64) -> ref{t}/Array<i64>, i64), ref{t}/i64) -> i64, " + Peek + OfBox + "    let r = f(b@follow@ref, run, same)\n")] // c-inner: a callable that a hand takes, in a Tuple
    [InlineData(Behind + "func fresh {origin q} (b: Box) -> ref{q}/Array<i64> => $abort(\"fresh\")\nfunc f<T, K> {origin t} (x: ref{t}/T, make: (T) -> ref{t}/Array<i64>, " + Peek +
        OfBox + "    let r = f(b@follow@ref, fresh, same)\n")] // o-conv: an open value that the body has only behind a borrow
    [InlineData(Texts + "func by<U is HasName, C, K> {origin t} (u: ref/U, key: ref{t}/C, k: (ref{t}/string) -> K) -> K\n    return k(textOf(key))\n" + OfTag)] // b-nameown
    public void AShownValueThatCannotFillThePlaceLeavesItOpen(string program) => InBothOrders(program, OverBox);

    // The body is checked once for every Semantics case that it admits (SPEC 8.15.2) and for every instance, so what holds in some of them alone is no
    // proof that it can fill the place: a premise, a Type, an access. Fail-before on 155c7149c: every invalid program accepted; run natively there, each
    // reads freed storage (91 for 5 at O0 and O2; `artifacts/units/g2648/land-a/nat-dev.tsv`).
    [Theory]
    [InlineData("func f<T, K, s/U> {origin t, origin p} (x: ref{t}/T, y: ref{p}/Array<i64>, u: s/U, w: Option<s{t}/ref{p}/i32>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, o, n@ref, .None, same)\n")] // q-pairr: p outlives t where s is a borrow
    [InlineData("func f<T, K, s/U, r/V> {origin t, origin p} (x: ref{t}/T, y: ref{p}/Array<i64>, u: s/U, v: r/V, w: Option<s{t}/r/ref{p}/i32>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    r is ref\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, o, n@ref, n@ref, .None, same)\n")] // prey: by two binders, of which one varies
    [InlineData("contract MA\n    associate Wa\nstruct Pc<s/T> {origin a, origin b}\n    s is ref or owner\n    Self is MA\n    associate MA.Wa is Option<s{b}/ref{a}/i32>\n    public let z: Option<s/T>\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nstruct Hm<T is MA>\n    public let v: Option<T>\nfunc f<T, K, s/U> {origin t, origin p} (x: ref{t}/T, y: ref{p}/Array<i64>, u: s/U, w: Option<Hm<Pc<s/U>{a: p, b: t}>>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is ref or owner\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, o, n@ref, .None, same)\n")] // x-evr: by the evidence of a conformance
    [InlineData("contract Fam\n    associate View{origin o}\nstruct Im\n    Self is Fam\n    associate Fam.View{origin o} is ref{o}/i32\n    public init() => ()\nfunc f<T, V is Fam, K> {origin t, origin p} (x: ref{t}/T, v: V, y: ref{p}/Array<i64>, w: Option<ref{t}/V.(Fam).View{p}>, k: (ref{t}/Array<i64>) -> K) -> K\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, Im.init(), o, .None, same)\n")] // inst: by what V is at this call, no Semantics at all
    [InlineData("func f<T, K, s/U> {origin t} (x: ref{t}/T, u: s/U, y: s{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, n@ref, o, same)\n")] // val: a borrow where s is one
    [InlineData("func f<T, K, s/U> {origin t} (x: ref{t}/T, u: s/U, y: ref{t}/s{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, n, o, same)\n")] // below: an Array where s is owner
    [InlineData("func f<T, K, s/U> {origin t} (x: ref{t}/T, u: s/U, y: s/Array<i64>, mk: (s{t}/Array<i64>) -> ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, n@ref, o, same, same)\n")] // argp: an argument at another Origin where s is a borrow
    [InlineData("func f<T, K, s/U, r/V> {origin t} (x: ref{t}/T, u: s/U, v: r/V, y: s{t}/Array<i64>, mk: (r{t}/Array<i64>) -> ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is ref\n    r is ref or uniq\n    return k(Fx.peek(x))\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, n@ref, n@ref, o, same, same)\n")] // bin2: the argument is exclusive in one case
    [InlineData("func peeku<T>(x: uniq/T) -> uniq{x}/Array<i64> => $abort(\"peek\")\nspecialize func peeku<Box>(x: uniq/Box) -> uniq{x}/Array<i64> => x@follow.a@uniq\nfunc sameu(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\nfunc f<T, K, s/U> {origin t} (x: uniq{t}/T, u: s/U, y: s{t}/Array<i64>, k: (uniq{t}/Array<i64>) -> K) -> K\n    s is ref or uniq\n    return k(peeku(x@move))\nfunc g(b: uniq/Box, nb: Box, y: uniq/Array<i64>)\n    var n: i32 = 1\n    var r = f(b@follow@uniq, n@uniq, y, sameu)\n")] // uq: shared in one case
    [InlineData("func peeku<T>(x: uniq/T) -> uniq{x}/Array<i64> => $abort(\"peek\")\nspecialize func peeku<Box>(x: uniq/Box) -> uniq{x}/Array<i64> => x@follow.a@uniq\nfunc sameu(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\nfunc f<T, K, s/U> {origin t} (x: uniq{t}/T, u: s/U, y: s{t}/uniq{t}/Array<i64>, k: (uniq{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    return k(peeku(x@move))\nfunc g(b: uniq/Box, nb: Box, y: uniq/Array<i64>)\n    var n: i32 = 1\n    var r = f(b@follow@uniq, n, y, sameu)\n")] // own: behind a shared borrow in one case
    [InlineData("struct Ho {origin s, origin r}\n    public let y: ref{r}/Array<i64>\n    public let n: ref{s}/i32\n    public init(y: ref{r}/Array<i64>, n: ref{s}/i32)\n        self.y = y\n        self.n = n\n    public func run<T, K>(self: ref/Self, x: ref{s}/T, k: (ref{s}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc g {origin w} (o: ref{w}/Array<i64>, n: ref{w}/i32, b: uniq{w}/Box, nb: Box)\n    let h = Ho.init(o, n)\n    let r = h.run(b@follow@ref, same)\n")] // a-slots: two slots of the declaring struct that this call makes one
    public void AProofOfSomeCasesFillsNoPlace(string program) => InBothOrders(Behind + program, OverBox);

    // SPEC 15.6.4 (text of 12-29; PLAN G2484): k's own signature gives a K for a borrow whose Origin each call of it chooses, so K, which g's caller chose, holds nothing of the borrow, and r keeps
    // none. Through a requirement or a virtual (the next test) it is the same.
    [Fact]
    public void AHandKeepsWhatItsOwnSignatureSays()
    {
        const string program = Behind + "func f<U, K> {origin t} (x: ref{t}/U, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc g<U, K is Copy>(b: uniq/U, nb: U, k: (ref/Array<i64>) -> K)\n    var r = f(b@follow@ref, k@move)\n";
        Assert.Equal(string.Empty, Ordered(program, OverBox, "see(r@ref)", "    "));
        Assert.Equal(string.Empty, Ordered(program, "see(r@ref)", OverBox, "    "));
    }

    // One hand, one verdict (the owner's principle: same Type, same contract, same verdict): its callee a requirement or a virtual, whose implementation is erased. K is the caller's, chosen
    // before the call chose t, so it holds nothing of that Origin (SPEC 15.3.6). Refused until Q-1982 (DECISIONS Q197).
    [Theory]
    [InlineData("contract Runs<T, K>\n    func f {origin t} (self: ref/Self, x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K\nfunc g<R is Runs<U, K>, U, K is Copy>(h: ref/R, b: uniq/U, nb: U, k: (ref/Array<i64>) -> K)\n    var r = h.f(b@follow@ref, k@move)\n")]
    [InlineData("open struct Base<U, K>\n    public init() => ()\n    public virtual func f {origin t} (self: objref/Self, x: ref{t}/U, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\n" +
        "func g<U, K is Copy>(h: objref/Base<U, K>, b: uniq/U, nb: U, k: (ref/Array<i64>) -> K)\n    var r = h.f(b@follow@ref, k@move)\n")]
    public void AHandHasOneVerdictWhateverItsCallee(string program)
    {
        Assert.Equal(string.Empty, Ordered(Behind + program, OverBox, "see(r@ref)", "    "));
        Assert.Equal(string.Empty, Ordered(Behind + program, "see(r@ref)", OverBox, "    "));
    }

    // The price of part 2, the owner's answer: the contract shows a value that fills the place, so a harmless body has the same header, and the other argument
    // at its written Origin was not counted. Rule R (SPEC 15.6.4; DECISIONS Q34) is his answer (A): "the signature and the Type arguments of the call alone say
    // where Loans go", so each argument at the Origin that k takes is kept; the leaking body of the first is `s-dir-i`. The last three were valid as
    // "what no body can hand on" (uqpast, f-copy, a Sealed Target), which is not asked either.
    [Theory]
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(y)\n" + OfBox + "    let r = f(b@follow@ref, o, same)\n", OverBox)] // s-dir-l
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    y outlives t\n    return k(y)\n" + OfBox + "    let r = f(b@follow@ref, o, same)\n", OverBox)] // a-long-l
    [InlineData(
        Behind + "struct Ho {origin s}\n    public let y: ref{s}/Array<i64>\n    public init(y: ref{s}/Array<i64>) => self.y = y\n    public func run<T, K>(self: ref/Self, x: ref{s}/T, k: (ref{s}/Array<i64>) -> K) -> K => k(self.y)\n" +
            OfBox + "    let l: Array<i64> = [7]\n    let h = Ho.init(l@ref)\n    let r = h.run(b@follow@ref, same)\n",
        OverBox)] // a-slotf-l
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, y: ref{t}/Array<i64>, trim: (ref/Array<i64>) -> ref/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(trim(y))\n" + OfBox + "    let r = f(b@follow@ref, o, same, same)\n", OverBox)] // b-trims-l
    [InlineData(Behind + Views + "func f<T, K> {origin t} (x: ref{t}/T, z: objref{t}/De, k: (objref{t}/Ba) -> K) -> K => k(z@objref/Ba)\n" + OfBo + "    var r = f(b@follow@ref, d, samev)\n", OverBox)] // f-upcast
    [InlineData(
        Behind + "func sames(x: Slice<i64>) -> Slice<i64>{x.source} => x\nfunc f<T, K> {origin t} (x: ref{t}/T, z: ref{t}/Array<i64>, k: (Slice<i64>{t}) -> K) -> K => k(z@follow.slice())\n" +
            OfBox + "    let r = f(b@follow@ref, o, sames)\n",
        OverBox)] // f-run
    [InlineData(Behind + "func f<T, K> {origin t} (x: ref{t}/T, z: ref{t}/(Array<i64>, T), k: (ref{t}/Array<i64>) -> K) -> K => k(z@follow.0@ref)\nfunc g(b: uniq/Box, nb: Box, z: ref/(Array<i64>, Box))\n    let r = f(b@follow@ref, z, same)\n", OverBox)] // e-tup: a shown part beside an open one
    [InlineData(Texts + "func by<U is HasName, C, K> {origin t} (u: ref{t}/U, key: ref{t}/C, k: (ref{t}/string) -> K) -> K\n    return k(u@follow.name())\n" + OfTag, OverBox)] // b-name-l
    [InlineData(
        "contract Table<K, X>\n    func entry(self: uniq/Self, key: ref/K) -> uniq{self}/Option<X>\nfunc insert<M is Table<K, ref{q}/V>, K, V> {origin q} (m: uniq/M, key: ref{q}/K, v: ref{q}/V)\n    m@follow.entry(key)@follow = .Some(v)\n" +
            "struct One<K, X>\n    Self is Table<K, X>\n    public var slot: Option<X> = .None\n    public init() => ()\n    public func entry(self: uniq/Self, key: ref/K) -> uniq{self}/Option<X> => self.slot@uniq\n" +
            "func g {origin w} (o: ref{w}/string, b: uniq{w}/string, nb: string)\n    var r: One<string, ref{w}/string> = One.init()\n    insert(r@uniq, b@follow@ref, o)\n",
        OverBox)] // l-entry-l
    [InlineData(Behind + "func f<T, K, s/U> {origin t} (x: ref{t}/T, u: s/U, y: s{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is ref or uniq\n    return k(y@follow@ref)\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, n@ref, o, same)\n", OverBox)] // a borrow in every case
    [InlineData(Behind + "func f<T, K, s/U> {origin t, origin p} (x: ref{t}/T, y: ref{p}/Array<i64>, u: s/U, w: Option<s{t}/ref{p}/i32>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is owner or ref\n    p outlives t\n    return k(y)\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, o, n@ref, .None, same)\n", OverBox)] // the premise in every case, by a clause
    [InlineData(Behind + "func f<T, K, s/U, r/V> {origin t, origin p} (x: ref{t}/T, y: ref{p}/Array<i64>, u: s/U, v: r/V, w: Option<s{t}/r/ref{p}/i32>, k: (ref{t}/Array<i64>) -> K) -> K\n    s is ref\n    r is owner or ref\n    return k(y)\n" + OfBox + "    let n: i32 = 1\n    let r = f(b@follow@ref, o, n@ref, n@ref, .None, same)\n", OverBox)] // in each case, by another way
    [InlineData(
        Behind + "struct Ux {origin q}\n    public let u: uniq{q}/Array<i64>\n    public init(u: uniq{q}/Array<i64>) => self.u = u@move\nfunc sameu(x: uniq/Array<i64>) -> uniq{x}/Array<i64> => x@move\n" +
            "func f<T, K> {origin t} (x: ref{t}/T, y: uniq{t}/Array<i64>, k: (uniq{t}/Array<i64>) -> K) -> K => k(y@move)\nfunc g(b: uniq/Array<i64>, y: uniq/Array<i64>)\n    let h = Ux.init(b@follow@uniq)\n    let r = f(h@ref, y, sameu)\n",
        "b@follow = [1]")] // uqpast
    [InlineData(
        Behind + "func one {origin q} (n: i64) -> ref{q}/Array<i64> => $abort(\"one\")\nfunc f<T is Copy, K> {origin t} (x: ref{t}/T, make: (T) -> ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K\n" +
            "    return k(make(x@follow))\nfunc g(b: uniq/i64, nb: i64)\n    let r = f(b@follow@ref, one, same)\n",
        OverBox)] // f-copy: the body Copies x, and no part of the result holds an i64
    [InlineData(Behind + "struct Cl\n    public init() => ()\nfunc f<K> {origin t} (m: objref{t}/Cl, y: ref{t}/Array<i64>, " + Lend + "k(y)\nfunc g(b: uniq/(obj/Cl), nb: obj/Cl, o: ref/Array<i64>)\n    let r = f(b@follow@objref, o, same)\n", OverBox)] // a Sealed Target shows its whole object
    public void AShownValueThatFillsThePlaceKeepsTheOtherArgumentFree(string program, string write)
        => InBothOrders(program, write);

    // A written storage always shows its own old value, as a lent place does, so its places are part 2's as well: c writes what f gives into what s0 holds
    // and gives back what stood there; r, y's borrow, is used up before the write. `g2464/review/p/c-uslice-v`.
    [Fact]
    public void AWrittenStorageShowsItsOldValue()
        => Assert.Equal(string.Empty, Ordered(
            "func g<V is Owned, F is Callable<(ref/i32) -> ref/V>> {origin w} (f: F, z: ref{w}/i32, o: ref{w}/V, y: uniq{w}/Array<i32>)\n" +
                "    var a0: Array<ref{w}/V> = [o]\n    var s0 = a0.sliceUniq()\n    var c = func [f@ref, var s0@move] (e: ref{w}/i32) -> ref{w}/V\n" +
                "        let was = s0[0]\n        s0[0] = f(e)\n        return was\n    let q = c(y@follow[0]@ref)\n    let r = c(z)\n",
            "see(r)",
            "y@follow = [5]",
            "    "));

    // What no body can hand on is not kept: an argument of its own Origin, a hand that keeps nothing.
    [Theory]
    [InlineData("func f<T, K> {origin t} (x: ref/T, y: ref{t}/Array<i64>, k: (ref{t}/Array<i64>) -> K) -> K => k(y)\n" + OfBox + "    let r = f(b@follow@ref, o, same)\n", OverBox)]
    [InlineData("func f<T, K> {origin t} (x: ref/T, y: ref{t}/i64, k: (ref{t}/Array<i64>) -> K) -> Option<K> => .None\n" + "func g(b: uniq/Box, nb: Box, n: ref/i64)\n    let r = f(b@follow@ref, n, same)\n", OverBox)]
    [InlineData("func f<T, K> {origin t} (x: ref{t}/T, k: (ref{t}/Array<i64>) -> K) -> K => k(Fx.peek(x))\nfunc size(x: ref/Array<i64>) -> isize => x@follow.length\n" + OfBox + "    let n = f(b@follow@ref, size)\n    let r = n@ref\n", OverBox)]
    [InlineData("contract Sink\n    func visit(self: uniq/Self, x: ref/Array<i64>)\nfunc f<T, V is Sink>(x: ref/T, v: uniq/V)\n    v@follow.visit(Fx.peek(x))\nfunc g<V is Sink>(b: uniq/Box, nb: Box, v: V)\n    var r = v@move\n    f(b@follow@ref, r@uniq)\n", OverBox)] // visit
    [InlineData(Hiding + "func f<K> {origin t} (m: objref/Op, y: ref{t}/Array<i64>, " + Lend + "k(y)\nfunc g(b: uniq/(obj/Op), nb: obj/Op, o: ref/Array<i64>)\n    let r = f(b@follow@objref, o, same)\n", OverBox)] // an open one at an Origin of its own
    public void WhatNoBodyCanHandOnIsNotKept(string program, string write)
        => Assert.Equal(string.Empty, Ordered(Behind + program, write, program.Contains("    var r", StringComparison.Ordinal) ? "see(r@ref)" : "see(r)", "    "));
}
