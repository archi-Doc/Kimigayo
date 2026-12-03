// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Xunit;

namespace XunitTest;

/// <summary>A5 and raw pointers (SPEC 5 "Raw pointers and ownership analysis", 5.2.2, 5.7, 15.6.4; raw C plan A3a): a raw pointer's value
/// carries no Loan and reaches no holder, a write through it makes no storage retain anything, a stored raw layer is classed by its step,
/// and a read of a `during self` layer or of a Place enclosing one carries its layer.</summary>
public sealed partial class MirBorrowsTest
{
    // Z5-R2's shapes beside LentShapes: a holder of a Type argument beside an enclosing Tuple, a fixed array of enclosing Tuples, and a
    // holder whose Type argument holds a raw pointer (no `self`, SPEC 5.7 Origins).
    private const string EnclosingShapes = """
        func usen(n: i32) => ()
        struct Hp<T>
            internal var v: T
            internal var pair: (raw/u8 during self, i32)
            public init(v: T)
                self.v = v@move
                self.pair = (null, 0)
        struct Arr
            internal var ta: [2 of (raw/u8 during self, i32)]
            public init() => self.ta = [(null, 1), (null, 2)]
        struct W<T>
            internal var v: T
            public init(v: T) => self.v = v@move

        """;

    // The raw shapes: a box whose raw Field states no Origin, a cursor over a Type argument, an owning buffer, a Field written by a call
    // the contract ties to nothing, a layer inside a Tuple Field, and the calls through them.
    private const string RawShapes = """
        func usep<T>(p: raw/T) => ()
        struct RawBox {a}
            public var p: raw/(ref/i32 during a)
            public init(p: raw/(ref/i32 during a)) => self.p = p
        func storeRaw(b: uniq/(RawBox during a), x: ref/i32 during a)
            unsafe => Raw.initialize(b.p, x)
        func storeRawV(b: RawBox during a, x: ref/i32 during a)
            unsafe => Raw.initialize(b.p, x)
        func storeRaw2(b: uniq/(uniq/(RawBox during a) during c), x: ref/i32 during a)
            unsafe => Raw.initialize(b@follow.p, x)
        func storeRawT(t: uniq/((i32, RawBox during a)), x: ref/i32 during a)
            unsafe => Raw.initialize(t@follow.1.p, x)
        func storeShared(b: ref/(RawBox during a), x: ref/i32 during a)
            unsafe => Raw.initialize(b.p, x)
        struct Cursor<T>
            public var p: raw/T
            public init(p: raw/T) => self.p = p
        func setC(c: uniq/Cursor<ref/i32 during a>, x: ref/i32 during a)
            unsafe => Raw.initialize(c.p, x)
        struct Buf<T>
            internal var data: raw/T during self
            internal var length: isize
            public init(capacity: isize)
                unsafe => self.data = Raw.allocate<T>(capacity)@(raw/T during self)
                self.length = 0
            public func push(self: uniq/Self, value: T)
                unsafe => Raw.initialize(self.data + self.length, value@move)
                self.length += 1
        struct Pairs
            internal var pair: (raw/u8 during self, isize)
            public init()
                unsafe => self.pair = (Raw.allocate<u8>(1)@(raw/u8 during self), 1)
        struct Hid {a}
            public var r: ref/i32 during a
            public var p: raw/(ref/i32 during a)
            public init(r: ref/i32 during a, p: raw/(ref/i32 during a))
                self.r = r
                self.p = p
        func make(r: ref/i32 during a) -> Hid during a
            let cell: raw/(ref/i32 during a) = Raw.allocate(1)
            return Hid.init(r: r, p: cell)
        func fill(h: uniq/(Hid during a))
            h.p = Raw.allocate(1)
        func addr(v: uniq/i64) -> raw/i64 during v => v@follow@raw
        func deref2(p: raw/(ref/i32 during a)) -> ref/i32 during a
            unsafe => return *p

        """;

    // The own-step shapes: an object payload's Field, a struct holding an owning handle, a buffer whose destruction releases its storage, a
    // callee taking an owner by uniq with a pointer, and one storing a pointer where its slot refers.
    private const string OwnStepShapes = """
        struct Cell
            public var x: i32 = 0
            public init() => ()
        struct Keeper
            public var h: obj/Cell
            public init(h: obj/Cell) => self.h = h@move
        struct Store
            internal var data: raw/i32 during self
            public init()
                unsafe => self.data = Raw.allocate<i32>(1)@(raw/i32 during self)
            drop
                unsafe => Raw.release(self.data)
        func takeBoth(b: uniq/Buf<i32>, p: raw/i32) => ()
        func keepIn(slot: uniq/(raw/i32), p: raw/i32) => slot@follow = p

        """;

    // A struct holding raw layers without an Origin, built by an untied constructor, written through its own Field by value (writeVia)
    // and through a borrow (writeViaRef).
    private const string PlainShapes = """
        struct Plain
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                self.q = q
        func writeVia(x: Plain)
            unsafe => *x.p = x.q
        func writeViaRef(x: uniq/Plain)
            unsafe => *x.p = x.q

        """;

    // By-value arguments holding raw layers without an Origin (PLAN G266): PlainShapes' struct in a generic box, a struct's Field
    // (Outer) and an enum's payload (E2), and callees taking them by value: written through another argument (writeVia2) or two Fields
    // deep (writeDeep), and in an Option, a box's Field, an Array, an Outer, a generic box or an E2.
    private const string ByValueShapes = PlainShapes + """
        struct Bx<T>
            public var item: T
            public init(item: T) => self.item = item@move
        struct Outer
            public var inner: Plain
            public init(inner: Plain) => self.inner = inner@move
        enum E2
            A(i32)
            B(Plain)
        func writeVia2(x: Plain, q: raw/u8)
            unsafe => *x.p = q
        func writeDeep(x: Outer)
            unsafe => *x.inner.p = x.inner.q
        func writeO(x: Option<Plain>, q: raw/u8) => ()
        func writeBP(x: Bx<Plain>, q: raw/u8) => ()
        func writeA(x: Array<Plain>, q: raw/u8) => ()
        func writeDeepQ(x: Outer, q: raw/u8) => ()
        func writeG<T>(x: Bx<T>, q: raw/u8) => ()
        func writeE(x: E2, q: raw/u8) => ()

        """;

    // Calls whose unstated raw layers give Chain rows (SPEC 15.6.4: rule A, R′): two reads through a raw argument, through a reference,
    // into a raw slot, through the written argument itself, and three behind a result borrow (lent); and a raw pointer passed on.
    private const string ChainShapes = """
        func getRRR(ppp: raw/(raw/(raw/u8))) -> raw/u8
            unsafe => return **ppp
        func getRFR(r: ref/(raw/(raw/u8))) -> raw/u8
            unsafe => return *r@follow
        func fRRR(ppp: raw/(raw/(raw/u8)), slot: raw/(raw/u8))
            unsafe => *slot = **ppp
        func unlinkR(p: raw/(raw/(raw/u8)))
            unsafe => *p = (**p)@raw/(raw/u8)
        func lend3(pppp: raw/(raw/(raw/(raw/u8))), x: ref/i32) -> ref/(raw/u8) during x
            unsafe => return (***pppp)@ref
        func touch(p: raw/u8) -> raw/u8 => p

        """;

    // SPEC 5 "Raw pointers and ownership analysis" (raw C plan A3a, S1-h18; S2-h5 removes 15.6 Addresses): `w@raw` carries no Loan and
    // reaches no holder, and a read through it keeps no Loan live, so readThrough's q keeps nothing of y; a pointer keeps no holder used
    // (compared); a Raw Place borrow of w's referent carries its new Loan alone (sliced, 5.2.2 as S1-h21 and h22 revise it); an Adapt the
    // view resolves to a raw Ref (`w@s` under `s is raw`, SPEC 8.14) is such a pointer (adapted). Each is valid (V-h18, FIRST raw C A3a:
    // until then each erred at `y = 5` by 15.6 Addresses), as the dead twins and partAddresses are. V from B1a (S2-h2: a raw layer is no
    // borrow in an argument or in what may retain it; S2-h3: a raw argument retains nothing): chain's `Raw.initialize` through a raw chain
    // to w stores nothing w retains, so `x = 5` is valid.
    [Fact]
    public void ARawPointerCarriesNoHolderItAddresses()
        => Assert.Empty(
            Problems(RawShapes + """
                func readThrough()
                    var y: i32 = 1
                    var v: i32 = 2
                    var w: ref/i32 = y@ref
                    let p = w@raw
                    var q: ref/i32 = v@ref
                    unsafe => q = *p
                    y = 5
                    inspect(q)
                func readThroughDead()
                    var y: i32 = 1
                    var v: i32 = 2
                    var w: ref/i32 = y@ref
                    let p = w@raw
                    var q: ref/i32 = v@ref
                    unsafe => q = *p
                    y = 5
                func chain()
                    var x: i32 = 1
                    var y: i32 = 2
                    var w: ref/i32 = y@ref
                    let p = w@raw
                    let c = p@raw
                    unsafe => Raw.initialize(*c, x@ref)
                    x = 5
                    inspect(w)
                func compared()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let p = w@raw
                    y = 5
                    _ = p == null
                func sliced()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    unsafe
                        let s = Raw.slice(w@raw, 1)
                        let first = s[0]
                        y = 5
                        inspect(first)
                func adapted<s/T>()
                    s is raw
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let p = w@s
                    y = 5
                    let q = p@move
                func adaptedDead<s/T>()
                    s is raw
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let p = w@s
                    y = 5
                """ + "\n" + PartAddresses(4)));

    // SPEC 5.7 Calls, 15.6, 15.6.4 (G160 (a), (c), (d); D6, D10; DECISIONS R4-M116 S2): a result whose Type stores a raw Field stating no
    // Origin is tied to no argument (a hidden pointer, condition 5), so such a holder's pointer reaches storage the body does not own. V
    // from B1a (S2-h2: a result or storage holds a value through a raw layer only at an owning raw layer's pointee; S2-h3: a raw argument
    // retains nothing): a call storing through such a raw Field keeps nothing there, by uniq (byUniq), by value (byValue), past two uniq
    // layers (twoLayers' `x = 5`), in a Tuple holder (inTuple) and through a cursor built from w@raw (cursorLive), so each is valid.
    // twoLayers' `var b` (the call's store of what a read through the outer layer carries, b's Loan, into the untied cell) went at raw C
    // B1b (V, S2-h4: cell, a Raw.allocate result, reaches no storage the body does not own). Nothing past a shared layer (pastShared: a
    // write there is undefined).
    [Fact]
    public void ACallStoresThroughARawFieldWhereItsPointerReaches()
        => Assert.Empty(
            Problems(RawShapes + """
                func byUniq()
                    var x: i32 = 1
                    let cell: raw/(ref/i32) = Raw.allocate(1)
                    var b = RawBox.init(p: cell)
                    storeRaw(b@uniq, x@ref)
                    x = 5
                func byValue()
                    var x: i32 = 1
                    let cell: raw/(ref/i32) = Raw.allocate(1)
                    let b = RawBox.init(p: cell)
                    storeRawV(b@move, x@ref)
                    x = 5
                func twoLayers()
                    var x: i32 = 1
                    let cell: raw/(ref/i32) = Raw.allocate(1)
                    var b = RawBox.init(p: cell)
                    var u = b@uniq
                    storeRaw2(u@uniq, x@ref)
                    x = 5
                func inTuple()
                    var x: i32 = 1
                    let cell: raw/(ref/i32) = Raw.allocate(1)
                    var t = (0, RawBox.init(p: cell))
                    storeRawT(t@uniq, x@ref)
                    x = 5
                func pastShared()
                    var x: i32 = 1
                    let cell: raw/(ref/i32) = Raw.allocate(1)
                    let b = RawBox.init(p: cell)
                    storeShared(b@ref, x@ref)
                    x = 5
                func cursorLive()
                    var y: i32 = 1
                    var x: i32 = 2
                    var w: ref/i32 = y@ref
                    var c = Cursor<ref/i32>.init(w@raw)
                    setC(c@uniq, x@ref)
                    x = 5
                    inspect(w)
                """));

    // SPEC 5.2.1 condition 3, 5.7 Authority, Calls (DECISIONS BU-108): a callee's contract judges a layer a Type argument supplies by its
    // own inputs, so where only a shared input borrow states its Origin the call stores nothing past it: refVia and rawVia are valid
    // (fail-before: a false conflict at `y = 3`). Where a `uniq` input states it too (uniqVia), or a holder keeps the slot it binds by an
    // exclusive Loan Field (slotAlias, its layer declared; slotBoxAlias, in its Field's Type argument), the call may store past it and
    // `y = 3` erred (the review's r04, r27n, r29). bothVia (r05), whose callee states the Origin by `ref` and `uniq`,
    // is valid: h's pointer was taken through `let s = t@ref`, so it has no write authority (SPEC 5.2.1 condition 3, its r@follow@raw
    // example) and rule W writes no holder that only a shared Loan names (SPEC 15.6.4 item 1, DECISIONS R4-M177); its twin bothT2 errs:
    // the callee may store v into t2 through u. From raw C A3a bothUniq is valid: the callee's write through w's raw pointer, taken
    // through `t@uniq`, makes t retain nothing (SPEC 5, S1-h18; its validity is the programmer's obligation, 5.2.1 condition 3), and t2,
    // which may keep y's Loan through u, is not read after (V, FIRST A3a; raw-c ruling 77). The cap judges a layer by its route (the owner's O-23, 「aでお願いいたす」): a layer in a Closure's environment steps by its kind, and
    // a layer written in a Closure's or nested function's own signature keeps the cap whatever binds its Origin, so closureParam,
    // nestedParam and paramOnly (a supplied one) are valid (they err on 22d1216a0, paramOnly also on dev). From raw C A3a the value each
    // of slotAlias, slotBoxAlias, capturedBox, capturedRaw, capturedNested and nestedReceives stores, `w@raw@raw/u8`, carries no Loan and
    // no address (SPEC 5, S1-h18; S2-h5), so their `z = 5` went (V, FIRST A3a; design §4.2); so did uniqVia's `inspect(t)`, which rested
    // on h's `s@follow@raw` carrying s's Loan as a raw value's parents (V by S1-h18 and S2-h5, FIRST A3a; raw-c ruling 77), while uniqVia
    // keeps `y = 3`: the callee may store v into t through its `uniq` input r. Each Closure that writes through a captured pointer also
    // writes its `var n`, so its call is Exclusive (SPEC 7.7.3: a write through a raw pointer alone leaves the call Shared, where the write
    // is undefined behavior, 5.2.1 condition 3, and stores nothing).
    [Fact]
    public void ACallStoresPastASuppliedLayerByItsContractsInputs()
        => Assert.Equal(
            ["uniqVia: y = 3", "bothT2: y = 3"],
            Problems("""
                struct Wrap<E>
                    var value: E
                    public init(value: E) => self.value = value@move
                struct Box2<E>
                    public var value: E
                    public init(value: E) => self.value = value@move
                struct HS {s}
                    let loan: Loan<uniq/(raw/u8) during s>
                    let b: raw/(raw/u8) during s
                    public init(t: uniq/(raw/u8) during s)
                        self.b = t@follow@raw
                        self.loan = Loan.init(t)
                    public func store(self: uniq/Self, v: raw/u8)
                        unsafe => *self.b = v
                struct HB {s}
                    let loan: Loan<uniq/(raw/u8) during s>
                    var b: Box2<raw/(raw/u8) during s>
                    public init(t: uniq/(raw/u8) during s)
                        self.b = Box2.init(t@follow@raw)
                        self.loan = Loan.init(t)
                    public func store(self: uniq/Self, v: raw/u8)
                        unsafe => *self.b.value = v
                func storeVia(w: uniq/Wrap<raw/(ref/i32 during c) during a>, r: ref/(ref/i32 during c) during a, v: ref/i32 during c) => ()
                func storeViaU(w: uniq/Wrap<raw/(ref/i32 during c) during a>, r: uniq/(ref/i32 during c) during a, v: ref/i32 during c) => ()
                func storeViaB(w: uniq/Wrap<raw/(ref/i32 during c) during a>, r: ref/(ref/i32 during c) during a, u: uniq/(ref/i32 during c) during a, v: ref/i32 during c) => ()
                func storeRawVia(w: uniq/Wrap<raw/(raw/u8) during a>, r: ref/(raw/u8) during a, v: raw/u8) => ()
                func refVia()
                    var x = 1
                    var y = 2
                    var t: ref/i32 = x@ref
                    let s = t@ref
                    var h = Wrap.init(s@follow@raw)
                    storeVia(h@uniq, s, y@ref)
                    y = 3
                    inspect(t)
                func uniqVia()
                    var x = 1
                    var y = 2
                    var t: ref/i32 = x@ref
                    var s = t@uniq
                    var h = Wrap.init(s@follow@raw)
                    storeViaU(h@uniq, s, y@ref)
                    y = 3
                    inspect(t)
                func bothVia()
                    var x = 1
                    var y = 2
                    var x2 = 4
                    var t: ref/i32 = x@ref
                    var t2: ref/i32 = x2@ref
                    let s = t@ref
                    var h = Wrap.init(s@follow@raw)
                    storeViaB(h@uniq, s, t2@uniq, y@ref)
                    y = 3
                    inspect(t)
                func bothT2()
                    var x = 1
                    var y = 2
                    var x2 = 4
                    var t: ref/i32 = x@ref
                    var t2: ref/i32 = x2@ref
                    let s = t@ref
                    var h = Wrap.init(s@follow@raw)
                    storeViaB(h@uniq, s, t2@uniq, y@ref)
                    y = 3
                    inspect(t2)
                func bothUniq()
                    var x = 1
                    var y = 2
                    var x2 = 4
                    var x3 = 5
                    var t: ref/i32 = x@ref
                    var t2: ref/i32 = x2@ref
                    var t3: ref/i32 = x3@ref
                    var s = t@uniq
                    var h = Wrap.init(s@follow@raw)
                    let r3 = t3@ref
                    storeViaB(h@uniq, r3, t2@uniq, y@ref)
                    y = 3
                    inspect(s)
                func rawVia()
                    var y = 2
                    var slot: raw/u8 = null
                    let s = slot@ref
                    var h = Wrap.init(s@follow@raw)
                    let k = y@ref
                    storeRawVia(h@uniq, s, k@raw@raw/u8)
                    y = 3
                    inspect(slot@ref)
                func slotAlias(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during c)
                    origin c outlives a
                    var z = 3
                    let w = z@ref
                    let u2: uniq/(raw/u8) during a = u
                    var hs: HS during a = HS.init(u2)
                    hs.store(w@raw@raw/u8)
                    z = 5
                func slotBoxAlias(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during c)
                    origin c outlives a
                    var z = 3
                    let w = z@ref
                    let u2: uniq/(raw/u8) during a = u
                    var hb: HB during a = HB.init(u2)
                    hb.store(w@raw@raw/u8)
                    z = 5
                func capturedBox(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    let n = 0
                    let bx = Box2.init(u@follow@raw)
                    var k = func [bx@move, var n] (q: ref/(raw/u8) during a, v: raw/u8)
                        unsafe => *bx.value = v
                        n = 1
                    k(r, w@raw@raw/u8)
                    z = 5
                func capturedRaw(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    let n = 0
                    let p = u@follow@raw
                    var k = func [p, var n] (q: ref/(raw/u8) during a, v: raw/u8)
                        unsafe => *p = v
                        n = 1
                    k(r, w@raw@raw/u8)
                    z = 5
                func capturedNested(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    let n = 0
                    let p = u@follow@raw
                    var outer = func [p, var n] (r2: ref/(raw/u8) during a, v: raw/u8)
                        unsafe => *p = null
                        n = 1
                        var inner = func [p, var n] (q: ref/(raw/u8) during a, v2: raw/u8)
                            unsafe => *p = v2
                            n = 2
                        inner(r2, v)
                    outer(r, w@raw@raw/u8)
                    z = 5
                func closureParam(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    var k = func (q: ref/(raw/u8) during a, p: uniq/(raw/(raw/u8) during a), v: raw/u8) => ()
                    var x = u@follow@raw
                    k(r, x@uniq, w@raw@raw/u8)
                    z = 5
                func nestedParam(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    func passOn(q: ref/(raw/u8) during a, p: uniq/(raw/(raw/u8) during a), v: raw/u8) => ()
                    var x = u@follow@raw
                    passOn(r, x@uniq, w@raw@raw/u8)
                    z = 5
                func nestedReceives(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    let n = 0
                    let p = u@follow@raw
                    var outer = func [p, var n] (r2: ref/(raw/u8) during a, v: raw/u8)
                        unsafe => *p = null
                        n = 1
                        var inner = func (q: ref/(raw/u8) during a, pp: raw/(raw/u8) during a, v2: raw/u8) => ()
                        inner(r2, p, v)
                    outer(r, w@raw@raw/u8)
                    z = 5
                func paramOnly(r: ref/(raw/u8) during a, u: uniq/(raw/u8) during a)
                    var z = 3
                    let w = z@ref
                    var other = Box2.init(u@follow@raw)
                    var k = func (q: ref/(raw/u8) during a, h: uniq/Box2<raw/(raw/u8) during a>, v: raw/u8) => ()
                    k(r, other@uniq, w@raw@raw/u8)
                    z = 5
                """));

    // SPEC 15.6.4 (PLAN G266; DECISIONS BU-52): a call writes through a `uniq` Field a by-value argument holds (uBad), so `slot` may keep
    // w's raw address, which from raw C A3a carries no Loan and no address (SPEC 5, S1-h18; S2-h5): uBad is valid (V, FIRST A3a; it erred
    // at `y = 5` until then, keeping y's Loan with the address). V from B1a (S2-h3: a raw argument retains nothing, and neither does a
    // destruction whose drop stores through a raw layer; S2-h2: a raw layer is no borrow in what may retain it): the writes through the raw
    // layers without an Origin a by-value argument holds, in a struct's Field (viaBad, via2Bad, viaUntiedBad, deepUntiedBad), an enum's
    // payload (optBad), a Type argument's Field (boxPlainBad, boxUntiedBad, genUntiedBad) or an Array's element (arrPlainBad), and a
    // consuming callee's cleanup through its drop (consumeWBad, consumeDrop2Bad, arrConsumeBad), keep nothing, so each is valid at `y = 5`;
    // from B1b (S2-h4) no constructor's raw layer stating no Origin reaches storage the body does not own either (the *Untied* names stay).
    // Valid as before: a Tuple used before `y = 5` (tupOk), and arguments whose chain carries no Loan (viaQuietOk, consumeQuietOk).
    [Fact]
    public void ACallWritesThroughTheRawLayersOfAByValueArgument()
        => Assert.Empty(
            Problems(RawShapes + ReferentShapes + ByValueShapes + """
                struct WU {a}
                    public var r: uniq/(raw/u8) during a
                    public init(r: uniq/(raw/u8) during a) => self.r = r
                func consumeW(x: Writer) => ()
                func writeT(x: (raw/(raw/u8), raw/u8))
                    unsafe => *x.0 = x.1
                func writeU(x: WU during a, q: raw/u8)
                    x.r@follow = q
                func viaBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: w@raw@raw/u8)
                    x.p = slot@raw
                    writeVia(x@move)
                    y = 5
                    usep(slot)
                func via2Bad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeVia2(x@move, w@raw@raw/u8)
                    y = 5
                    usep(slot)
                func viaUntiedBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: w@raw@raw/u8)
                    writeVia(x@move)
                    y = 5
                    usep(slot)
                func consumeWBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Writer.init(q: w@raw@raw/u8)
                    x.p = slot@raw
                    consumeW(x@move)
                    y = 5
                    usep(slot)
                func consumeDrop2Bad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Writer.init(q: w@raw@raw/u8)
                    x.p = slot@raw
                    consume(x@move)
                    y = 5
                    usep(slot)
                func arrConsumeBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Writer.init(q: w@raw@raw/u8)
                    x.p = slot@raw
                    var a: Array<Writer> = []
                    a.append(x@move)
                    consume(a@move)
                    y = 5
                    usep(slot)
                func optBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeO(.Some(x@move), w@raw@raw/u8)
                    y = 5
                    usep(slot)
                func boxPlainBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeBP(Bx.init(item: x@move), w@raw@raw/u8)
                    y = 5
                    usep(slot)
                func arrPlainBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    var a: Array<Plain> = []
                    a.append(x@move)
                    writeA(a@move, w@raw@raw/u8)
                    y = 5
                    usep(slot)
                func uBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    writeU(WU.init(r: slot@uniq), w@raw@raw/u8)
                    y = 5
                    usep(slot)
                func genUntiedBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeG(Bx.init(item: x@move), w@raw@raw/u8)
                    usep(slot)
                    y = 5
                func boxUntiedBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeBP(Bx.init(item: x@move), w@raw@raw/u8)
                    usep(slot)
                    y = 5
                func deepUntiedBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Outer.init(inner: Plain.init(q: w@raw@raw/u8))
                    x.inner.p = slot@raw
                    writeDeep(x@move)
                    usep(slot)
                    y = 5
                func tupOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    writeT((slot@raw, w@raw@raw/u8))
                    usep(slot)
                    y = 5
                func viaQuietOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Plain.init(q: null)
                    x.p = slot@raw
                    writeVia(x@move)
                    y = 5
                    usep(slot)
                func consumeQuietOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var slot: raw/u8 = null
                    var x = Writer.init(q: null)
                    x.p = slot@raw
                    consume(x@move)
                    y = 5
                    usep(slot)
                """));

    // SPEC 15.6 Holders, 15.6.4, 5.2.1 (PLAN G582): a keeper held by value (no dereference: a Field or a Tuple element of the argument) is
    // that argument's own value, so a raw layer without an Origin that the call writes through it never keeps the keeper's Loan, and
    // `usep(slot)` is valid (keeperOk, keeperTupOk, as uBad's `usep(slot)`). Safe storage that can hold a part or a borrow formed through
    // the argument keeps its Loans, and a stated layer retains as its borrow would (5.7 Calls, PLAN G339). V from B1a (S2-h3: a raw
    // argument retains nothing; S2-h2: a raw layer is no borrow in what may retain it, and a result holds a value through a raw layer only
    // at an owning raw layer's pointee): a keeper reached past a dereference (keeperBorrowedBad) or behind a borrow a by-value argument
    // holds (keeperChainBad), another argument's raw storage (keeperOtherBad) and a raw result (keeperResultBad) keep nothing, so each is
    // valid. So is keeperTupResultBad, whose raw result x carries no Loan (V by S2-h13, FIRST A3b; ST-2's E clause ends).
    [Fact]
    public void AByValueKeeperIsItsArgumentsOwnValue()
        => Assert.Empty(
            Problems("""
                func usep<T>(p: raw/T) => ()
                struct K {s}
                    public var r: uniq/(raw/u8) during s
                    public init(r: uniq/(raw/u8) during s) => self.r = r
                func f(w: K during a) => ()
                func fTup(w: (uniq/(raw/u8) during a, i32)) => ()
                func fBorrowed(w: uniq/(K during a)) => ()
                func fChain(w: (uniq/(K during a) during b, i32)) => ()
                func fOther(w: K during a, t: uniq/(raw/u8)) => ()
                func fResult(w: K during a) -> raw/u8
                    return null
                func fTupResult(w: (uniq/(raw/u8) during a, i32)) -> raw/u8
                    return null
                func keeperOk()
                    var slot: raw/u8 = null
                    var w = K.init(r: slot@uniq)
                    f(w@move)
                    usep(slot)
                func keeperTupOk()
                    var slot: raw/u8 = null
                    fTup((slot@uniq, 1))
                    usep(slot)
                func keeperBorrowedBad()
                    var slot: raw/u8 = null
                    var w = K.init(r: slot@uniq)
                    fBorrowed(w@uniq)
                    usep(slot)
                func keeperChainBad()
                    var slot: raw/u8 = null
                    var kk = K.init(r: slot@uniq)
                    fChain((kk@uniq, 1))
                    usep(slot)
                func keeperOtherBad()
                    var other: raw/u8 = null
                    var slot: raw/u8 = null
                    var w = K.init(r: slot@uniq)
                    fOther(w@move, other@uniq)
                    slot = null
                    usep(other)
                func keeperResultBad()
                    var slot: raw/u8 = null
                    var w = K.init(r: slot@uniq)
                    let x = fResult(w@move)
                    usep(slot)
                    usep(x)
                func keeperTupResultBad()
                    var slot: raw/u8 = null
                    let x = fTupResult((slot@uniq, 1))
                    usep(slot)
                    usep(x)
                """));

    // SPEC 4.9.6, 15.6.4 (DECISIONS BU-52, BU-40): `append` and `insertOrReplace` write only their result and their receiver's element
    // storage, so the raw layers an added value holds by value (an enum's payload, a struct's Field, an Option's Type argument) are no
    // storage they write, and `slot`, which the added value addresses, keeps nothing of the call: appEnumOk, dictEnumOk, appStructOk and
    // optAppOk, which write w's address into `cell` through `slot` and use `cell` before `y = 5`, are valid (fail-before: each erred at `y
    // = 5`, the added value's untied record handing `slot` Φ_E; optAppOk on dev too). V from B1a (S2-h3: a raw argument retains nothing):
    // `put` keeps nothing in `cell`, so the twins that use `cell` after `y = 5` (appEnumBad, dictEnumBad, appStructBad) are valid too.
    [Fact]
    public void ATransferOperationWritesNoRawLayerOfAnAddedValue()
        => Assert.Empty(
            Problems("""
                func usep<T>(p: raw/T) => ()
                func put(at: raw/(raw/u8), v: raw/u8)
                    unsafe => *at = v
                enum E3
                    A(raw/(raw/(raw/u8)))
                    B
                struct P3
                    public var p: raw/(raw/(raw/u8))
                    public init() => self.p = null
                func appEnumOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var a: Array<E3> = []
                    a.append(.A(slot@raw))
                    put(slot, w@raw@raw/u8)
                    usep(cell)
                    y = 5
                func appEnumBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var a: Array<E3> = []
                    a.append(.A(slot@raw))
                    put(slot, w@raw@raw/u8)
                    y = 5
                    usep(cell)
                func dictEnumOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var d: Dictionary<i32, E3> = [:]
                    _ = d.insertOrReplace(1, .A(slot@raw))
                    put(slot, w@raw@raw/u8)
                    usep(cell)
                    y = 5
                func dictEnumBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var d: Dictionary<i32, E3> = [:]
                    _ = d.insertOrReplace(1, .A(slot@raw))
                    put(slot, w@raw@raw/u8)
                    y = 5
                    usep(cell)
                func appStructOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var x = P3.init()
                    x.p = slot@raw
                    var a: Array<P3> = []
                    a.append(x@move)
                    put(slot, w@raw@raw/u8)
                    usep(cell)
                    y = 5
                func appStructBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var x = P3.init()
                    x.p = slot@raw
                    var a: Array<P3> = []
                    a.append(x@move)
                    put(slot, w@raw@raw/u8)
                    y = 5
                    usep(cell)
                func optAppOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var cell: raw/u8 = null
                    var slot: raw/(raw/u8) = cell@raw
                    var a: Array<Option<raw/(raw/(raw/u8))>> = []
                    a.append(.Some(slot@raw))
                    put(slot, w@raw@raw/u8)
                    usep(cell)
                    y = 5
                """));

    // SPEC 15.6.4 (the owner's 「(B)」 of 2026-10-30, PLAN G264 S1; DECISIONS BU-67; raw C plan B1a): a value an untied constructor made
    // (Plain.init's, Writer.init's or Bx.init's result) may reach storage the body does not own through every raw Field, also after the
    // caller rewrote one, but a call that writes through such a value stores nothing there. V from B1a (S2-h3: a raw argument retains
    // nothing, and neither does a destruction whose drop stores through a raw layer; S2-h2: a raw layer is no borrow in what may retain
    // it): x's own chain (viaOk, consumeDrop2Ok, arrConsumeOk; viaRefOk through a borrow) and input 1's (via2Ok; deepQOk two Fields deep,
    // enumBOk in an enum's payload, optOk in an Option, genPLateOk and boxPLateOk in a box's Field, arrPlainOk in an Array) keep nothing,
    // so each `y = 5` is valid. The function names keep their earlier suffix. Since the MIR decides acceptance (R6-check H5, DECISIONS
    // R5-M185) check accepts the program too.
    [Fact]
    public void AWriteThroughARewrittenRawFieldRetainsNothing()
    {
        const string Source = WriterShapes + ByValueShapes + """
            func usep<T>(p: raw/T) => ()
            func viaOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: w@raw@raw/u8)
                x.p = slot@raw
                writeVia(x@move)
                usep(slot)
                y = 5
            func viaRefOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: w@raw@raw/u8)
                x.p = slot@raw
                writeViaRef(x@uniq)
                usep(slot)
                y = 5
            func consumeDrop2Ok()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Writer.init(q: w@raw@raw/u8)
                x.p = slot@raw
                consume(x@move)
                usep(slot)
                y = 5
            func arrConsumeOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Writer.init(q: w@raw@raw/u8)
                x.p = slot@raw
                var a: Array<Writer> = []
                a.append(x@move)
                consume(a@move)
                usep(slot)
                y = 5
            func via2Ok()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: null)
                x.p = slot@raw
                writeVia2(x@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            func deepQOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Outer.init(inner: Plain.init(q: null))
                x.inner.p = slot@raw
                writeDeepQ(x@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            func enumBOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: null)
                x.p = slot@raw
                let e: E2 = .B(x@move)
                writeE(e@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            func optOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: null)
                x.p = slot@raw
                writeO(.Some(x@move), w@raw@raw/u8)
                usep(slot)
                y = 5
            func genPLateOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var b = Bx.init(item: Plain.init(q: null))
                b.item.p = slot@raw
                writeG(b@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            func boxPLateOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var b = Bx.init(item: Plain.init(q: null))
                b.item.p = slot@raw
                writeBP(b@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            func arrPlainOk()
                var y: i32 = 1
                var w: ref/i32 = y@ref
                var slot: raw/u8 = null
                var x = Plain.init(q: null)
                x.p = slot@raw
                var a: Array<Plain> = []
                a.append(x@move)
                writeA(a@move, w@raw@raw/u8)
                usep(slot)
                y = 5
            public func main() => ()

            """;
        var c = MirBuildTest.Compile(Source);
        Assert.Empty(Problems(c, Analyze(c), LoanCodes));
        var analyzed = MinimalEmissionTest.Analyze(Source);
        Assert.True(analyzed.Accepts, MinimalEmissionTest.Problems(analyzed));
    }

    // SPEC 5.7 Reading a Field, 5.2.1 (G184, `during self`): a pointer read from a `during self` Field gives a pointer without an Origin,
    // which carries no Loan and reaches no holder (SPEC 5, S1-h18, h26), so a Loan pushed into the buffer and read back through it, directly
    // or through a borrow of the buffer, keeps nothing live: direct and throughRef are valid, with undefined behavior by condition 5 (V,
    // FIRST raw C A3a; F8, each erred at `y = 5` until then); a dead buffer is valid; the Loan the buffer keeps is checked while it lives
    // (live, I by B1a's Calls).
    [Fact]
    public void ADuringSelfLayerKeepsItsOwnLoanOnly()
        => Assert.Equal(
            ["live: y = 5"],
            Problems(RawShapes + """
                func direct()
                    var y: i32 = 1
                    var v: i32 = 2
                    var b = Buf<ref/i32>.init(4)
                    b.push(y@ref)
                    let p = b.data
                    var e: ref/i32 = v@ref
                    unsafe => e = p[0]
                    y = 5
                    inspect(e)
                func throughRef()
                    var y: i32 = 1
                    var v: i32 = 2
                    var b = Buf<ref/i32>.init(4)
                    b.push(y@ref)
                    let r = b@ref
                    let p = r.data
                    var e: ref/i32 = v@ref
                    unsafe => e = p[0]
                    y = 5
                    inspect(e)
                func live()
                    var y: i32 = 1
                    var b = Buf<ref/i32>.init(4)
                    b.push(y@ref)
                    y = 5
                    inspect(b@ref)
                func dead()
                    var y: i32 = 1
                    var b = Buf<ref/i32>.init(4)
                    b.push(y@ref)
                    y = 5
                """));

    // SPEC 15.6 (S2-h4; raw C plan B1a, B1b; formerly condition 5, D6, DECISIONS R4-M116 S2, S3, R-B2, B-B1): from B1b a raw layer stating
    // no Origin that the contract ties to nothing reaches no storage the body does not own, in a result's raw Field (hiddenInit,
    // hiddenHolder: the ends of v's and t's storage hold nothing, since S2-h3 removes make's own-pointer store; V, FIRST A2) or written
    // into an input's raw Field by the call (fill). V from B1a (S2-h3: a
    // raw argument retains nothing; S2-h2: a raw layer is no borrow in an argument or in what may retain it): `Raw.initialize` through such
    // a pointer (hiddenInit, hiddenHolder, filled) or through a pointer formed through a Loan-free local (punCall) stores nothing there,
    // and a raw argument's pointee read into the result (snap) is retained by no result, so each `y = 5` and filled's `var v` are valid. A
    // pointer that addresses a Loan-free local, or carries an exclusive Loan on one, stores y's Loan in that local, an exposed holder,
    // unused after (punBorrow, punAddress: valid, the A5 value redesign's U6; R4-M120's untracked rule sent the store to E), and one that
    // stores a value with no Loan is valid.
    [Fact]
    public void AStoreThroughAnUntiedPointerRetainsNothing()
        => Assert.Empty(
            Problems(RawShapes + """
                func hiddenInit()
                    var y: i32 = 1
                    var v: i32 = 2
                    let h = make(v@ref)
                    unsafe => Raw.initialize(h.p, y@ref)
                    y = 5
                func hiddenHolder()
                    var y: i32 = 1
                    var t = (5, y@ref)
                    let h = make(t.0@ref)
                    unsafe => Raw.initialize(h.p, y@ref)
                    y = 5
                func filled()
                    var y: i32 = 1
                    var v: i32 = 2
                    var w: ref/i32 = v@ref
                    var h = Hid.init(r: v@ref, p: w@raw)
                    fill(h@uniq)
                    unsafe => Raw.initialize(h.p, y@ref)
                    y = 5
                func punCall()
                    var y: i32 = 1
                    var v: i32 = 2
                    var x: i64 = 0
                    let q = addr(x@uniq)
                    let q1: raw/(ref/i32) = q@raw/(ref/i32)
                    unsafe => Raw.initialize(q1, y@ref)
                    var z: ref/i32 = v@ref
                    unsafe => z = *q1
                    y = 5
                    inspect(z)
                func punBorrow()
                    var y: i32 = 1
                    var x: i64 = 0
                    let r = x@uniq
                    let q = r@follow@raw
                    let q1: raw/(ref/i32) = q@raw/(ref/i32)
                    unsafe => Raw.initialize(q1, y@ref)
                    y = 5
                func punAddress()
                    var y: i32 = 1
                    var x: i64 = 0
                    let q = x@raw
                    let q1: raw/(ref/i32) = q@raw/(ref/i32)
                    unsafe => Raw.initialize(q1, y@ref)
                    y = 5
                func punValid(k: ref/i32)
                    var x: i64 = 0
                    let q = x@raw
                    let q1: raw/(ref/i32) = q@raw/(ref/i32)
                    unsafe => Raw.initialize(q1, k)
                func snap()
                    var y: i32 = 1
                    var z: i32 = 2
                    var w: ref/i32 = y@ref
                    let res = deref2(w@raw)
                    w = z@ref
                    y = 5
                    inspect(res)
                """));

    // SPEC 15.6.4 (D-933, F's G147 ruling 14; raw C plan B1a): a raw layer an argument holds by value through no shared layer, a Tuple
    // element, an Option payload, a Field or a Type argument included, is no raw source. V from B1a (S2-h2: a raw layer is no borrow in an
    // argument or in what may retain it; S2-h3: a raw argument retains nothing): Raw.initialize stores nothing of a value whose raw layer
    // addresses w (y's Loan), so `y@follow = 5` is valid whether the layer is a Tuple element (tupleBad), a Field (fieldBad), a Case
    // payload (payloadBad), a nested Field (nestedBad), a generic struct's own Field (genericBad), a Field of its Type argument
    // (argumentBad), past an rc or arc payload (the rc/arc Field and Tuple forms, a Type argument held past an rc), or a local cell read
    // after the write (localCellBad); each null twin stays valid. `replace` placing the value in its target (replacedFieldBad: the placed
    // value's Loans are kept, SPEC 15.6 Holders) keeps only raw pointers, which carry no Loan and no address (SPEC 5, S1-h18; S2-h5), so it
    // is valid from raw C A3a (FIRST A3a; it erred at `y@follow = 5` until then by 15.6 Addresses), as its twin replacedFieldOk is
    // (the Middle's RP17 on Q-586, N1u and X4). w's address enters the value by a body write, as in quietFieldOk: a constructor given it
    // (localCellCtorBad, replacedFieldCtorBad) is valid: Inq's raw Field without an Origin retains nothing the constructor stores through
    // it (S2-h2/h3; V, FIRST A2).
    [Fact]
    public void AFieldOrPayloadRawLayerRetainsNothing()
        => Assert.Empty(
            Problems("""
                struct Fq
                    public var p: raw/(raw/u8)
                    public var q: raw/u8
                    public init(q: raw/u8)
                        self.p = null
                        self.q = q
                enum Eq
                    A(raw/u8)
                    B
                struct Inq
                    public var q: raw/u8
                    public init(q: raw/u8) => self.q = q
                struct Nq
                    public var inner: Inq
                    public init(q: raw/u8) => self.inner = Inq.init(q: q)
                struct Gq<T>
                    public var v: T
                    public var q: raw/u8
                    public init(v: T, q: raw/u8)
                        self.v = v@move
                        self.q = q
                struct G2q<T>
                    public var v: T
                    public init(v: T) => self.v = v@move
                func tupleBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/(raw/u8, i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(s, (w@raw@raw/u8, 1))
                    y@follow = 5
                func fieldBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Fq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Fq.init(q: w@raw@raw/u8))
                    y@follow = 5
                func fieldOk(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Fq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Fq.init(q: null))
                    y@follow = 5
                func payloadBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Eq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, .A(w@raw@raw/u8))
                    y@follow = 5
                func payloadOk(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Eq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, .A(null))
                    y@follow = 5
                func nestedBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Nq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Nq.init(q: w@raw@raw/u8))
                    y@follow = 5
                func nestedOk(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Nq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Nq.init(q: null))
                    y@follow = 5
                func genericBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Gq<i32> = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Gq<i32>.init(v: 1, q: w@raw@raw/u8))
                    y@follow = 5
                func genericOk(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Gq<i32> = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Gq<i32>.init(v: 1, q: null))
                    y@follow = 5
                func argumentBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/G2q<raw/u8> = Raw.allocate(1)
                    unsafe => Raw.initialize(s, G2q<raw/u8>.init(v: w@raw@raw/u8))
                    y@follow = 5
                struct Rq
                    public var f: rc/Inq
                    public init(f: rc/Inq) => self.f = f@move
                struct Aq
                    public var f: arc/Inq
                    public init(f: arc/Inq) => self.f = f@move
                struct Bx<T>
                    public var v: T
                    public init(v: T) => self.v = v@move
                struct Gr<T>
                    public var f: rc/Bx<T>
                    public init(f: rc/Bx<T>) => self.f = f@move
                struct Og
                    public var g: Gr<raw/u8>
                    public init(g: Gr<raw/u8>) => self.g = g@move
                func rcFieldBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Rq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Rq.init(f: Kimi.Intrinsics.makeRc(Inq.init(q: w@raw@raw/u8))))
                    y@follow = 5
                func rcTupleBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/(rc/Inq, i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(s, (Kimi.Intrinsics.makeRc(Inq.init(q: w@raw@raw/u8)), 1))
                    y@follow = 5
                func rcFieldOk(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Rq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Rq.init(f: Kimi.Intrinsics.makeRc(Inq.init(q: null))))
                    y@follow = 5
                func arcFieldBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Aq = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Aq.init(f: Kimi.Intrinsics.makeArc(Inq.init(q: w@raw@raw/u8))))
                    y@follow = 5
                func arcTupleBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/(arc/Inq, i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(s, (Kimi.Intrinsics.makeArc(Inq.init(q: w@raw@raw/u8)), 1))
                    y@follow = 5
                func argRcFieldBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/Og = Raw.allocate(1)
                    unsafe => Raw.initialize(s, Og.init(g: Gr<raw/u8>.init(f: Kimi.Intrinsics.makeRc(Bx<raw/u8>.init(v: w@raw@raw/u8)))))
                    y@follow = 5
                func argRcTupleBad(y: uniq/i32)
                    let w = y@follow@ref
                    let s: raw/(Gr<raw/u8>, i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(s, (Gr<raw/u8>.init(f: Kimi.Intrinsics.makeRc(Bx<raw/u8>.init(v: w@raw@raw/u8))), 1))
                    y@follow = 5
                func usep<T>(p: raw/T) => ()
                func localCellBad(y: uniq/i32)
                    let w = y@follow@ref
                    var cell = Inq.init(q: null)
                    var v = Inq.init(q: null)
                    v.q = w@raw@raw/u8
                    unsafe => Raw.initialize(cell@raw, v@move)
                    y@follow = 5
                    inspect(cell@ref)
                func localCellOk(y: uniq/i32)
                    let w = y@follow@ref
                    var cell = Inq.init(q: null)
                    var v = Inq.init(q: null)
                    v.q = w@raw@raw/u8
                    unsafe => Raw.initialize(cell@raw, v@move)
                    y@follow = 5
                func localCellCtorBad(y: uniq/i32)
                    let w = y@follow@ref
                    var cell = Inq.init(q: null)
                    unsafe => Raw.initialize(cell@raw, Inq.init(q: w@raw@raw/u8))
                    y@follow = 5
                func replacedFieldBad(y: uniq/i32)
                    let w = y@follow@ref
                    var x = Inq.init(q: null)
                    let r = x@uniq
                    var v = Inq.init(q: null)
                    v.q = w@raw@raw/u8
                    Kimi.Intrinsics.replace(r@follow@uniq, with: v@move)
                    y@follow = 5
                    usep(x.q)
                func replacedFieldOk(y: uniq/i32)
                    let w = y@follow@ref
                    var x = Inq.init(q: null)
                    let r = x@uniq
                    var v = Inq.init(q: null)
                    v.q = w@raw@raw/u8
                    Kimi.Intrinsics.replace(r@follow@uniq, with: v@move)
                    usep(x.q)
                    y@follow = 5
                func replacedFieldCtorBad(y: uniq/i32)
                    let w = y@follow@ref
                    var x = Inq.init(q: null)
                    let r = x@uniq
                    Kimi.Intrinsics.replace(r@follow@uniq, with: Inq.init(q: w@raw@raw/u8))
                    usep(x.q)
                    y@follow = 5
                """));

    // SPEC 15.6 (a raw pointer that reaches no holder reaches only storage the body does not own; condition 5; DECISIONS R4-M120's
    // departure 1, B1): a pointer read through a parameter reaches that storage from any local holder that keeps it. V from B1a (S2-h3: a
    // raw argument retains nothing; S2-h2: a raw layer is no borrow in what may retain it): a call storing x's Loan through such a pointer
    // keeps nothing there, from a raw local (viaUniqLocal), a Tuple (viaUniqTuple) or a Tuple beside a direct part (viaUniqMixed's `var
    // y`), so those records go. viaUniqMixed's `x = 5` and w's storage end went at A3b (V by S2-h13 and S2-h3: c2, a raw pointer read
    // from u's raw layer, carries nothing, so t reaches no storage the body does not own; FIRST A3b). Valid as
    // before: a value with no Loan of the body stored through the pointer read (noLoan), and the twins with the pointer formed to a local
    // holder that is dead after the call (formedLocal, formedTuple, formedMixed): the written storage (c2, t.0) is a raw layer without an
    // Origin, through which no call stores a pointer of its own (S2-h3; V, FIRST A2).
    [Fact]
    public void APointerReadFromStorageTheBodyDoesNotOwnReachesIt()
        => Assert.Empty(
            Problems(RawShapes + """
                func storeThrough(c: uniq/(raw/(ref/i32 during a)), x: ref/i32 during a)
                    unsafe => Raw.initialize(c@follow, x)
                func storeT(t: uniq/((raw/(ref/i32 during a), i32)), x: ref/i32 during a)
                    unsafe => Raw.initialize(t@follow.0, x)
                func storeM(t: uniq/((raw/(ref/i32 during a), uniq/(ref/i32 during a) during c)), x: ref/i32 during a)
                    unsafe => Raw.initialize(t@follow.0, x)
                func viaUniqLocal(u: uniq/(raw/i64))
                    var x: i32 = 1
                    var c2: raw/(ref/i32) = (u@follow)@raw/(ref/i32)
                    storeThrough(c2@uniq, x@ref)
                    x = 5
                func viaUniqTuple(u: uniq/(raw/i64))
                    var x: i32 = 1
                    let c2: raw/(ref/i32) = (u@follow)@raw/(ref/i32)
                    var t = (c2, 0)
                    storeT(t@uniq, x@ref)
                    x = 5
                func viaUniqMixed(u: uniq/(raw/i64))
                    var x: i32 = 1
                    var y: i32 = 2
                    var w: ref/i32 = y@ref
                    let c2: raw/(ref/i32) = (u@follow)@raw/(ref/i32)
                    var t = (c2, w@uniq)
                    storeM(t@uniq, x@ref)
                    x = 5
                func formedLocal()
                    var x: i32 = 1
                    var v: i32 = 2
                    var cell: ref/i32 = v@ref
                    var c2 = cell@raw
                    storeThrough(c2@uniq, x@ref)
                    x = 5
                func formedTuple()
                    var x: i32 = 1
                    var v: i32 = 2
                    var cell: ref/i32 = v@ref
                    var t = (cell@raw, 0)
                    storeT(t@uniq, x@ref)
                    x = 5
                func formedMixed()
                    var x: i32 = 1
                    var y: i32 = 2
                    var v: i32 = 3
                    var w: ref/i32 = y@ref
                    var cell: ref/i32 = v@ref
                    var t = (cell@raw, w@uniq)
                    storeM(t@uniq, x@ref)
                    x = 5
                func noLoan(u: uniq/(raw/i64), k: ref/i32)
                    let c2: raw/(ref/i32) = (u@follow)@raw/(ref/i32)
                    var t = (c2, 0)
                    storeT(t@uniq, k)
                """));

    // SPEC 15.6.4, 15.7 (DECISIONS R4-M131, BU-40; raw C plan B1a, RC-F33): a popped or iterated raw item and a user Iterator's item keep
    // no Loan of their receiver, and an Array constructed from a raw value, alone or in a Tuple, keeps that value (`repeating`, the input
    // construction adds, SPEC 4.9.6: repRawBad, repTupBad). 15.7's operations are moves, and a moved value keeps its Loans: `exchange`'s
    // result is the target's old value and `swap` exchanges the contents; a moved value keeps its Loans, and a raw pointer has none (SPEC 5,
    // S1-h18; 15.6 :61), so exchangeRawOwnBad's `old`, swapRawBad's and swapRawOwnBad's z, and repRawBad's and repTupBad's Arrays keep no
    // Loan of y and `y = 5` is valid (V-h18, FIRST raw C A3a; fold r5, P-l). V by the same rule: exchangeRawOwnResultOk's
    // x, exchangeRawFieldOk's s.q and exchangeRawBoxOk's Box held null, so `old` holds nothing (exchangeRawBoxOk from B1a, S2-h2: Box's
    // raw Field keeps nothing of the replaced x). V from B1a (S2-h2: a raw layer is no borrow in an argument or in what may retain it;
    // S2-h3 removes rule A): an Array built from a pointer to a replaced raw value keeps nothing read through it (repTupRepl), and Writer's
    // or RW's raw slot keeps nothing a flush stores through it (rr2tm, rrAi, adXm, adXm0, adX2m, stXm, mvXm's `var h` and `var z`), so
    // those records go. Through two or more Derefs (D-935; 15.6.3's parent Loans): rr2m, rr3m (three), rr2fm (a Field between), rawo (a raw
    // pointer over the reference), rrcm (a stored Reborrow) and sw2 (`swap`'s second target) are valid, as the one-Deref x8m is, and rawi
    // (a raw intermediate) and sh2m (a shared one, which writes nothing) stay valid. mvXm keeps only the move of c's prefix rr (its `y = 5` went at raw C A3a: V-h18);
    // its `var x` (a stored Reborrow used through one more Deref, the open issue D-935 names) went at raw C B1b (V, S2-h2, h3, h4: flush's
    // store through RW's raw p retains nothing, and x, tied to r, reaches no storage the body does not own). The forms' `var q` went with
    // S2-h3: RW's raw Field without an Origin retains nothing `RW.init(r: u)` stores through it (V, FIRST A2).
    [Fact]
    public void AChainRowIsAReadThroughTheArgument()
        => Assert.Equal(
            ["mvXm: rr"],
            Problems("""
                func usep<T>(p: raw/T) => ()
                func uset<T>(p: T) => ()
                struct Cell
                    public var q: raw/i32
                    public init() => self.q = null
                struct Box
                    public var q: raw/i32
                    public init(q: raw/i32) => self.q = q
                struct Writer
                    public var p: raw/(raw/u8)
                    public var q: raw/u8
                    public init(q: raw/u8)
                        self.p = null
                        self.q = q
                    public func flush(self: uniq/Self)
                        unsafe => *self.p = self.q
                    drop
                        unsafe => *self.p = self.q
                struct Shown
                    public var p: raw/(raw/u8)
                    public var q: raw/u8
                    public init(q: raw/u8)
                        self.p = null
                        self.q = q
                    public func peek(self: ref/Self)
                        unsafe => *self.p = self.q
                struct RW {a}
                    public var p: raw/(ref/i32 during a)
                    public var r: ref/i32 during a
                    public init(r: ref/i32 during a)
                        self.p = null
                        self.r = r
                    public func flush(self: uniq/Self)
                        unsafe => *self.p = self.r
                func flushWith<T>(a: uniq/RW, b: T)
                    a.flush()
                func deepFlush(a: uniq/(uniq/Writer during w))
                    unsafe => *a@follow@follow.p = a@follow@follow.q
                struct RawIter
                    Self is Iterator
                    associate Iterator.Item is raw/u8
                    var items: Array<raw/u8>
                    public init(items: Array<raw/u8>) => self.items = items@move
                    public func next(self: uniq/Self) -> Option<raw/u8> => self.items.pop()
                func popRaw()
                    var a: Array<raw/u8> = [null, null]
                    let x = a.pop()
                    a.append(null)
                    inspect(x)
                func exchangeRawOwnResultOk()
                    var y: i32 = 1
                    let r = y@ref
                    let p = r@follow@raw
                    var x: raw/i32 = null
                    let old = Kimi.Intrinsics.exchange(x@uniq, with: p)
                    x = null
                    y = 5
                    usep(old)
                func exchangeRawOwnBad()
                    var y: i32 = 1
                    let r = y@ref
                    var x: raw/i32 = r@follow@raw
                    let old = Kimi.Intrinsics.exchange(x@uniq, with: null)
                    x = null
                    y = 5
                    usep(old)
                func exchangeRawFieldOk()
                    var y: i32 = 1
                    let r = y@ref
                    let p = r@follow@raw
                    var s = Cell.init()
                    let old = Kimi.Intrinsics.exchange(s.q@uniq, with: p)
                    s.q = null
                    y = 5
                    usep(old)
                func exchangeRawBoxOk()
                    var y: i32 = 1
                    let r = y@ref
                    let p = r@follow@raw
                    var x = Box.init(q: null)
                    let old = Kimi.Intrinsics.exchange(x@uniq, with: Box.init(q: p))
                    x = Box.init(q: null)
                    y = 5
                    uset(old@move)
                func iterRaw()
                    let a: Array<raw/u8> = [null, null]
                    var it = a.iterate()
                    let first = it.next()
                    let second = it.next()
                    inspect(first)
                    inspect(second)
                func userIter()
                    var it = RawIter.init([null, null])
                    let first = it.next()
                    let second = it.next()
                    inspect(first)
                    inspect(second)
                func swapRawBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var x: raw/u8 = w@raw@raw/u8
                    var z: raw/u8 = null
                    Kimi.Intrinsics.swap(x@uniq, z@uniq)
                    y = 5
                    usep(z)
                func swapRawOwnBad()
                    var y: i32 = 1
                    let r = y@ref
                    var x: raw/i32 = r@follow@raw
                    var z: raw/i32 = null
                    Kimi.Intrinsics.swap(x@uniq, z@uniq)
                    y = 5
                    usep(z)
                func repRawBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let q = w@raw@raw/u8
                    let a = Array<raw/u8>.init(repeating: q, count: 2)
                    y = 5
                    inspect(a)
                func repRawOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let q = w@raw@raw/u8
                    let a = Array<raw/u8>.init(repeating: q, count: 2)
                    inspect(a)
                    y = 5
                func repTupBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let q = w@raw@raw/u8
                    let a = Array<(raw/u8, i32)>.init(repeating: (q, 1), count: 2)
                    y = 5
                    inspect(a)
                func repTupRepl()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var h: raw/u8 = w@raw@raw/u8
                    let a = Array<raw/(raw/u8)>.init(repeating: h@raw, count: 2)
                    h = null
                    y = 5
                    inspect(a)
                func x8m()
                    var x = Writer.init(q: null)
                    let r = x@uniq
                    r.flush()
                    inspect(x@ref)
                func rr2m()
                    var x = Writer.init(q: null)
                    var r = x@uniq
                    let rr = r@uniq
                    rr@follow.flush()
                    inspect(x@ref)
                func rr3m()
                    var x = Writer.init(q: null)
                    var r = x@uniq
                    var rr = r@uniq
                    let r3 = rr@uniq
                    r3@follow@follow.flush()
                    inspect(x@ref)
                func rr2fm()
                    var x = Writer.init(q: null)
                    var h = (x@uniq, 0)
                    let rr = h@uniq
                    rr@follow.0@follow.flush()
                    inspect(x@ref)
                func rr2tm(y: uniq/i32)
                    let w = y@follow@ref
                    var slot: raw/u8 = null
                    var x = Writer.init(q: null)
                    x.p = slot@raw
                    var h = (x@uniq, w@raw@raw/u8)
                    let rr = h@uniq
                    rr@follow.0@follow.flush()
                    y@follow = 5
                    usep(slot)
                    inspect(x@ref)
                func rrAi()
                    var x = Writer.init(q: null)
                    var r = x@uniq
                    deepFlush(r@uniq)
                    inspect(x@ref)
                func rawo()
                    var x = Writer.init(q: null)
                    var r = x@uniq
                    let pr = r@raw
                    unsafe => (*pr)@follow.flush()
                    inspect(x@ref)
                func rawi()
                    var x = Writer.init(q: null)
                    var p = x@raw
                    let rr = p@uniq
                    unsafe => (*rr@follow).flush()
                    inspect(x@ref)
                func sh2m()
                    var x = Shown.init(q: null)
                    var r = x@uniq
                    let rr = r@ref
                    rr@follow.peek()
                    inspect(x@ref)
                func sw1()
                    var x = Writer.init(q: null)
                    var z = Writer.init(q: null)
                    var r = z@uniq
                    Kimi.Intrinsics.swap(x@uniq, r@follow@uniq)
                    inspect(z@ref)
                    inspect(x@ref)
                func sw2()
                    var x = Writer.init(q: null)
                    var z = Writer.init(q: null)
                    var r = z@uniq
                    let rr = r@uniq
                    Kimi.Intrinsics.swap(x@uniq, rr@follow@follow@uniq)
                    inspect(z@ref)
                    inspect(x@ref)
                func rrcm()
                    var x = Writer.init(q: null)
                    var r = x@uniq
                    var rr = r@uniq
                    let c = rr@follow@uniq
                    c@follow.flush()
                    inspect(x@ref)
                func adXm()
                    var z: i32 = 0
                    var slot: ref/i32 = z@ref
                    var y: i32 = 1
                    let v = y@ref
                    var x = RW.init(r: v)
                    x.p = slot@raw
                    var h = (x@uniq, v)
                    h.0@follow.flush()
                    y = 5
                    inspect(slot@ref)
                func adXm0()
                    var z: i32 = 0
                    var slot: ref/i32 = z@ref
                    var y: i32 = 1
                    let v = y@ref
                    var x = RW.init(r: v)
                    x.p = slot@raw
                    var h = (x@uniq, 0)
                    h.0@follow.flush()
                    y = 5
                    inspect(slot@ref)
                func adX2m()
                    var z: i32 = 0
                    var slot: ref/i32 = z@ref
                    var y: i32 = 1
                    let v = y@ref
                    var x = RW.init(r: v)
                    x.p = slot@raw
                    var h = (x@uniq, v)
                    let rr = h@uniq
                    rr@follow.0@follow.flush()
                    y = 5
                    inspect(slot@ref)
                func stXm()
                    var z: i32 = 0
                    var slot: ref/i32 = z@ref
                    var y: i32 = 1
                    let v = y@ref
                    var q: i32 = 3
                    let u = q@ref
                    var x = RW.init(r: v)
                    x.p = slot@raw
                    var x2 = RW.init(r: u)
                    var h = (x@uniq, v)
                    var h2 = (x2@uniq, u)
                    var rr = h@uniq
                    let c = rr@follow.0@follow@uniq
                    rr = h2@uniq
                    c@follow.flush()
                    y = 5
                    inspect(slot@ref)
                func mvXm()
                    var z: i32 = 0
                    var slot: ref/i32 = z@ref
                    var y: i32 = 1
                    let v = y@ref
                    var q: i32 = 3
                    let u = q@ref
                    var x = RW.init(r: v)
                    x.p = slot@raw
                    var x2 = RW.init(r: u)
                    var h = (x@uniq, v)
                    var rr = h@uniq
                    let c = rr@follow.0@follow@uniq
                    flushWith(c, rr@move)
                    y = 5
                    inspect(slot@ref)
                """));

    // DECISIONS R4-M116 PQ-10 (B′ §4.3), narrowed by Z5-R1 and Z5-R2, removed by G1301 C (R7-M129): a Copy read of a Tuple or fixed-array
    // Place enclosing a `during self` layer inline (also inside a nested Tuple) is read element by element and carries its owner's own-step
    // entry (enclosingCopy, enclosingOnly, arrayCopy, nestedCopy); a Borrow of a layer's Place or of an enclosing one issues its Loan, and a read through it is placed by its exact lent position (layerRef, enclosingRef; arrayRef
    // reads none), carrying its parents whole (SPEC 15.6 Holders): layerRef's read carries y's Loan, which b holds, into the generic
    // call; under the owner's O-529 (a) that Loan is b's own `during self` content and ends with b, which ends first, so y's end
    // conflicts only where b outlives y and is used after it (layerOutlived; the Middle's ruling on G415-N3 b2's stop, 11-28, which
    // supersedes Z5-R1's layerRef label; I by SPEC 15.6 Liveness: r, a borrow of b's raw part b.data, carries a Loan on a Place overlapping
    // b, so using r uses b, raw-c ruling 88), not where b outlives y unused after it (layerEnded, the dropless twin of the Front's
    // dropAfterEndBad: Buf declares no `drop`, so its end observes no Loan, SPEC 15.6.6; V, a family-1 acceptance move under O-529 (a));
    // a Borrow of the holder, a read of the layer through it, a read of an element and of a scalar beside the layer are precise.
    [Fact]
    public void ACopyOrBorrowOfADuringSelfLayersEnclosingPlaceIsPrecise()
    {
        var c = MirBuildTest.Compile(Prelude + RawShapes + """
            struct Arrs
                internal var arr: [2 of raw/u8 during self]
                internal var n: i32
                public init()
                    self.arr = [null, null]
                    self.n = 0
            struct Nest
                internal var nest: ((raw/u8 during self, i32), i32)
                public init()
                    self.nest = ((null, 1), 2)
            func layerRef()
                var y: i32 = 1
                var b = Buf<ref/i32>.init(4)
                b.push(y@ref)
                let r = b.data@ref
                usep(r@follow)
            func layerOutlived()
                var b = Buf<ref/i32>.init(4)
                if true
                    var y: i32 = 1
                    b.push(y@ref)
                let r = b.data@ref
                usep(r@follow)
            func layerEnded()
                var b = Buf<ref/i32>.init(4)
                if true
                    var y: i32 = 1
                    b.push(y@ref)
            func enclosingRef()
                let s = Pairs.init()
                let r = s.pair@ref
                usep(r@follow.0)
            func enclosingCopy()
                let s = Pairs.init()
                let t = s.pair
                usep(t.0)
            func holderRef()
                var y: i32 = 1
                var b = Buf<ref/i32>.init(4)
                b.push(y@ref)
                let r = b@ref
                let p = r.data
            func enclosingOnly()
                let s = Pairs.init()
                let t = s.pair
            func arrayCopy()
                let a = Arrs.init()
                let t = a.arr
            func arrayRef()
                let a = Arrs.init()
                let r = a.arr@ref
            func arrayElement() -> bool
                let a = Arrs.init()
                let p = a.arr[1]
                return p == null
            func arrayScalar() -> i32
                let a = Arrs.init()
                return a.n
            func nestedCopy()
                let s = Nest.init()
                let t = s.nest
            func nestedScalar() -> i32
                let s = Nest.init()
                return s.nest.1
            """);
        Assert.Equal(
            "layerOutlived: var y: i32 = 1",
            string.Join(" | ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd])));
    }

    // Z5-R2 (SPEC 5.7 Reading and Writing a Field: an enclosing Tuple or fixed-array Place is read element by element, a Move reads the
    // layer's element; 15.6 Holders; 5.2.1 (3)): a Copy or Move read of the Place through no dereference carries the Place's layer, its
    // root's state read through rule W, and a raw pointer read there carries no Loan (SPEC 5, S1-h18; the owner's own-step entry went
    // with raw C A3a), so the owning value's or an ancestor's Move, exclusive Borrow or replacing write while the value is used records
    // nothing (w1, ra5-ra8, ra14, rr5, rr6), nor does a Move of the enclosing Place (ra1, rr7); a write under the holder's Loan conflicts
    // while a Copy of the layer's Place carries the root's state (ra2f, ra3f: V by S2-h13, FIRST A3b, a raw pointer carrying no Loan as a
    // part of a value); no `self` in a Type argument (rr9). A reference stored beside the owner in the same root keeps its exact lender
    // (rr1-rr4, rv3, rv5; ex1's `d` went at A3b as ra2f's). Labels from SPEC (Z5-R2 design, Revision 1 R1.4; A3a design §4.1).
    [Theory]
    [InlineData("ra1", "var b = Packet.init()|let t = b.pair|let m = b.pair@move|b.pair = (null, 2)|usep(t.0)|usep(m.0)", "")]
    [InlineData("ra2vf", "var y: i32 = 1|let b = Hp.init(y@ref)|let t = b.pair|usep(t.0)|y = 2", "")]
    [InlineData("ra13", "let b = Packet.init()|let n = b.pair.1|let c = b@move|usen(n)", "")]
    [InlineData("rr5v", "let a = Arr.init()|let t = a.ta|usep(t[1].0)|let c = a@move", "")]
    [InlineData("rr7", "var b = Packet.init()|let p = b.data|let m = b.pair@move|b.pair = (null, 2)|usep(p)|usep(m.0)", "")]
    [InlineData("rr9", "let w = W.init((fresh, 1))|let t = w.v|let c = w@move|usep(t.0)", "")]
    [InlineData("w1", "let b = Packet.init()|let t = b.pair|let c = b@move|usep(t.0)", "")]
    [InlineData("ra5", "let b = Packet.init()|let t = b.arr|let c = b@move|usep(t[0])", "")]
    [InlineData("ra6", "var b = Packet.init()|let t = b.pair|let w = b@uniq|usep(t.0)", "")]
    [InlineData("ra7", "var b = Packet.init()|let t = b.pair|b = Packet.init()|usep(t.0)", "")]
    [InlineData("ra8", "let o = Outer.init()|let t = o.inner.pair|let c = o@move|usep(t.0)", "")]
    [InlineData("ra14", "var b = Packet.init()|let m = b.nest.0@move|b.nest.0 = (null, 1)|let c = b@move|usep(m.0)", "")]
    [InlineData("rr5", "let a = Arr.init()|let t = a.ta|let c = a@move|usep(t[1].0)", "")]
    [InlineData("rr6", "let a = Arr.init()|let i: isize = 1|let e = a.ta[i]|let c = a@move|usep(e.0)", "")]
    [InlineData("ra2f", "var y: i32 = 1|let b = Hp.init(y@ref)|let t = b.pair|y = 2|usep(t.0)", "")] // V by S2-h13 (a raw pointer carries no Loan, alone or as a part of a value), FIRST A3b: reading t.0 is no use of t
    [InlineData("ra3f", "var y: i32 = 1|let b = Hp.init(y@ref)|let m = b.pair@move|y = 2|usep(m.0)", "")] // V by S2-h13 (a raw pointer carries no Loan, alone or as a part of a value), FIRST A3b: reading m.0 is no use of m
    [InlineData("rr5i", "var a = Arr.init()|let r = a.ta[0]@ref|let m = a.ta@move|a.ta = [(null, 3), (null, 4)]|usen(r@follow.1)", "a.ta|a.ta = [(null, 3), (null, 4)]")]
    [InlineData("rr7i", "var b = Packet.init()|let r = b.pair.0@ref|let m = b.pair@move|b.pair = (null, 2)|usep(r@follow)", "b.pair|b.pair = (null, 2)")]
    [InlineData("rr1", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let n = tt.0.pair.1|let x = tt.1@follow.0|usep(x)|usen(n)", "")]
    [InlineData("rr2", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let q = tt.0.pair@ref|let x = tt.1@follow.0|usep(x)|usen(q@follow.1)", "")]
    [InlineData("rv3", "let d = Packet.init()|let tt = (Outer.init(), d.pair@ref)|let n = tt.0.inner.pair.1|let x = tt.1@follow.0|usep(x)|usen(n)", "")]
    [InlineData("rr3", "let d = Packet.init()|let tt = (Packet.init(), d.pair@raw)|let n = tt.0.pair.1|unsafe|    let x = (*tt.1).0|    let c = d@move|    usep(x)|usen(n)", "")]
    [InlineData("rr4", "let d = Packet.init()|let tt = (Packet.init(), d.pair@raw)|let t = tt.0.pair|unsafe|    let x = (*tt.1).0|    let c = d@move|    usep(x)|usep(t.0)", "")]
    [InlineData("rv5", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let n = tt.0.pair.1|let c = d@move|usep(tt.1@follow.0)|usen(n)", "d")]
    [InlineData("ex1", "let d = Packet.init()|let tt = (Packet.init(), d@ref)|let t = tt.0.pair|let x = tt.1@follow.pair.0|let c = d@move|usep(x)|usep(t.0)", "")] // V by S2-h13 (a raw pointer carries no Loan, alone or as a part of a value), FIRST A3b: x carries nothing, and reading t.0 is no use of t
    public void AnEnclosingPlacesCopyOrMoveCarriesItsLayer(string id, string lines, string expected)
        => Assert.Equal(OwnStepExpected(id, expected), OwnStepProblems(id, lines));

    // Z5-R2's B1 (SPEC 5.7's Origin table, 15.6 Holders): a reference stored beside the owner of a `during self` layer in the same root
    // keeps its exact lender, whatever reads the owner's layer (an enclosing Copy, ex2; the layer's own read, q12, ex2p, q12w), and a raw
    // pointer to the reference's own position (rv1: `tt.1@raw`) carries no Loan (SPEC 5, S1-h18): nothing conflicts while x is used, and
    // the valid programs are accepted. q12's `d` went at A3b (p = `tt.0.pair.0`, a raw pointer, carries no Loan: V by S2-h13).
    [Theory]
    [InlineData("q12", "let d = Packet.init()|let tt = (Packet.init(), d@ref)|let p = tt.0.pair.0|let x = tt.1@follow.pair.0|let m = d@move|usep(x)|usep(p)", "")] // V by S2-h13 (a raw pointer carries no Loan, alone or as a part of a value), FIRST A3b
    [InlineData("q12w", "let d = Packet.init()|let tt = (Packet.init(), d@raw)|let p = tt.0.pair.0|unsafe|    let x = (*tt.1).pair.0|    let c = d@move|    usep(x)|usep(p)", "")]
    [InlineData("ex2", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let t = tt.0.pair|let x = tt.1@follow.0|usep(x)|usep(t.0)", "")]
    [InlineData("ex2p", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let p = tt.0.pair.0|let x = tt.1@follow.0|usep(x)|usep(p)", "")]
    [InlineData("rv1", "let d = Packet.init()|let tt = (Packet.init(), d.pair@ref)|let p = tt.1@raw|let x = tt.1@follow.0|usep(x)", "")]
    public void AReferenceBesideALayerKeepsItsLender(string id, string lines, string expected)
        => Assert.Equal(OwnStepExpected(id, expected), OwnStepProblems(id, lines));

    // Z5-R1 (SPEC 15.6 Holders, 5.7 Reading a Field through a dereference, 5.2.1 (3); G1276; G1301): a read of a `during self` layer or
    // of an enclosing Place through a dereference carries its layer, the content of what the dereference goes through, and a raw pointer
    // read there carries no Loan and reaches no holder (SPEC 5, S1-h18, h26: Reading a Field gives a pointer without an Origin): V-h18, so
    // the owner's Move, write or Borrow under it records nothing where the read value is a raw pointer no one dereferences (the rows whose
    // record, until raw C A3a, rested on the owner's own-step entry at its lent position with every Loan its parents carry, or on
    // `tabling`'s rested parents, R7-M129: FIRST A3a). A safe reference read through the dereference keeps its Loan, so a write under it
    // while it is used conflicts (bn3, mxq: I). cg1m's record is B1a's (gt's raw result's row). A Place past a dereference whose Type
    // is no pointer and holds none inline carries its layer alone (nt1hr, nt1). A local stored more than once forks, a complete
    // replacement ending the old Loans (tw3m, d3, prs2, tw2), a runtime Index reads every element (d7), a Ref's Place continues past its
    // Deref (d13, d15, v1), and locals stored from one another round a loop share every store (cy1g, cy1h). Labels from SPEC (Z5-R1
    // design section 5; G1276 design section 6 and Revision 1c; G1301 C's design section 6 and U0's Revision 2g; A3a design §4.1).
    [Theory]
    [InlineData("t5c", "let t = (b.pair@ref, d.pair@ref)|let x = t.1@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("mx", "let t = (b.data@ref, d.pair@ref)|let x = t.1@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("mxi", "let t = (b.data@ref, d.pair@ref)|let x = t.1@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("h1", "let t = (b@ref, d@ref)|let x = t.1@follow.pair.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("h1v", "let t = (b@ref, d@ref)|let x = t.1@follow.pair.0|usep(x)|let m = b@move", "", "")]
    [InlineData("n1", "let o = Outer.init()|let r = o.inner.pair@ref|let x = r@follow.0|let m = o@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("n1v", "let o = Outer.init()|let r = o.inner.pair@ref|let x = r@follow.0|usep(x)|let m = o@move", "", "")]
    [InlineData("ix1", "var i: isize = 1|let r = b.arr@ref|let x = r@follow[i]|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("ix1v", "var i: isize = 1|let r = b.arr@ref|let x = r@follow[i]|usep(x)|let m = b@move", "", "")]
    [InlineData("s2c", "let r = b.pair@ref|let r2 = r|let c = r2@follow|let m = b@move|usep(c.0)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("g1", "let o = Outer.init()|let r = o.inner@ref|let x = r@follow.data|let m = o@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("g1v", "let o = Outer.init()|let r = o.inner@ref|let x = r@follow.data|usep(x)|let m = o@move", "", "")]
    [InlineData("g2", "let o = Outer.init()|let r = o@ref|let x = r@follow.inner.pair.0|let m = o@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("g5", "let u = Duo.init()|let r = u.duo@ref|let x = r@follow.0.pair.0|let m = u@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("ix2", "var i: isize = 1|let a = Arr2.init()|let r = a.ps[i]@ref|let x = r@follow.pair.0|let m = a@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("t9", "let o = Outer.init()|let t = (b@ref, o.inner@ref)|let x = t.1@follow.data|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("cg1", "let x = gt(b.pair@ref)|usep(x)", "func gt(r: ref/(raw/u8, i32)) -> raw/u8 => r@follow.0\n", "")]
    [InlineData("cg1m", "let x = gt(b.pair@ref)|let m = b@move|usep(x)", "func gt(r: ref/(raw/u8, i32)) -> raw/u8 => r@follow.0\n", "")] // V from B1a (S2-h2: a raw layer read past a borrow is no raw source; x keeps nothing of b).
    [InlineData("n2", "let o = Outer.init()|let r = o@ref|let q = r@follow.inner.pair@ref|let x = q@follow.0|let m = o@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("n2v", "let o = Outer.init()|let r = o@ref|let q = r@follow.inner.pair@ref|let x = q@follow.0|usep(x)|let m = o@move", "", "")]
    [InlineData("pr1", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("pr1v", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    usep(x)|    let m = o@move", "", "")]
    [InlineData("pr2", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner.pair@raw|let p2 = p|unsafe|    let x = (*p2).0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("prt", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner@raw|unsafe|    let x = (*p).pair.0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("prtv", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner@raw|unsafe|    let x = (*p).pair.0|    usep(x)|    let m = o@move", "", "")]
    [InlineData("pr3", "let o = Outer.init()|let r = o@ref|let q = r@follow.inner@ref|let p = q@follow.pair@raw|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("pr3v", "let o = Outer.init()|let r = o@ref|let q = r@follow.inner@ref|let p = q@follow.pair@raw|unsafe|    let x = (*p).0|    usep(x)|    let m = o@move", "", "")]
    [InlineData("pre", "let o = Outer.init()|let r = o@ref|let p = r@follow.inner.pair@raw|unsafe|    let t = *p|    let m = o@move|    usep(t.0)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("prw", "var o = Outer.init()|let r = o@ref|let p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    o = Outer.init()|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("pru", "var o = Outer.init()|let r = o@uniq|let p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("pra", "let o = Outer.init()|let p = o.inner.pair@raw|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "", "")]
    [InlineData("oh1", "let h = Packet.init()@obj|let r = h@follow@ref|let x = r@follow.pair.0|let m = h@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("oh1v", "let h = Packet.init()@obj|let r = h@follow@ref|let x = r@follow.pair.0|usep(x)|let m = h@move", "", "")]
    [InlineData("oh2", "var h = Packet.init()@obj|let r = h@follow@ref|let x = r@follow.pair.0|let w = h@uniq|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("oh2v", "var h = Packet.init()@obj|let r = h@follow@ref|let x = r@follow.pair.0|usep(x)|let w = h@uniq", "", "")]
    [InlineData("oh3", "var h = Packet.init()@obj|let rr = h@ref|let r = rr@follow@follow@ref|let x = r@follow.pair.0|let w = h@uniq|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("oh3v", "var h = Packet.init()@obj|let rr = h@ref|let r = rr@follow@follow@ref|let x = r@follow.pair.0|usep(x)|let w = h@uniq", "", "")]
    [InlineData("oha", "var h = Packet.init()@obj|let rp = h@raw|unsafe|    let p = (*rp)@follow@raw|    let x = (*p).pair.0|    let w = h@uniq|    usep(x)", "", "")]
    [InlineData("ohav", "var h = Packet.init()@obj|let rp = h@raw|unsafe|    let p = (*rp)@follow@raw|    let x = (*p).pair.0|    usep(x)|    let w = h@uniq", "", "")]
    [InlineData("prs", "let o = Outer.init()|let o2 = Outer.init()|let r = o@ref|let s = o2@ref|var p = s@follow.inner.pair@raw|p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("prs2", "let o = Outer.init()|let o2 = Outer.init()|let r = o@ref|let s = o2@ref|var p = s@follow.inner.pair@raw|p = r@follow.inner.pair@raw|unsafe|    let x = (*p).0|    let m = o2@move|    usep(x)", "", "")]
    [InlineData("prc2", "let o = Outer.init()|let p = gp(o@ref)|unsafe|    let x = (*p).0|    let m = o@move|    usep(x)", "func gp(r: ref/Outer) -> raw/(raw/u8 during r, i32) during r => r@follow.inner.pair@raw\n", "")]
    [InlineData("prc2v", "let o = Outer.init()|let p = gp(o@ref)|unsafe|    let x = (*p).0|    usep(x)|    let m = o@move", "func gp(r: ref/Outer) -> raw/(raw/u8 during r, i32) during r => r@follow.inner.pair@raw\n", "")]
    [InlineData("prp", "gq(fresh@raw/(raw/u8, i32))", "func gq(p: raw/(raw/u8, i32))\n    unsafe\n        let x = (*p).0\n        usep(x)\n", "")]
    [InlineData("bn1", "var a = (1, 2)|let q = pickN(a@ref)|let t = q@follow|a = (3, 4)|usen(t.0)", "func usen(n: i32) => ()\nfunc pickN(r: ref/(i32, i32)) -> ref/(i32, i32) during r => r\n", "")]
    [InlineData("bn2", "var a = (fresh, 1)|let q = pickR(a@ref)|let x = q@follow.0|a = (fresh, 2)|usep(x)", PickR, "")]
    [InlineData("bn3", "var a = (1, 2)|let q = pickN(a@ref)|let t = q@follow|a = (3, 4)|usen(t.0)|usen(q@follow.0)", "func usen(n: i32) => ()\nfunc pickN(r: ref/(i32, i32)) -> ref/(i32, i32) during r => r\n", "a = (3, 4)")]
    [InlineData("nt1hr", "let z = b.pair@ref|let h1 = ((1, 2), b.pair@ref)|var h2 = ((3, 4), b.pair@ref)|var r = h1.0@ref|r = h2.0@ref|let t = r@follow|h2 = ((5, 6), b.pair@ref)|usen(t.0)", "func usen(n: i32) => ()\n", "")]
    [InlineData("nt1hi", "let z = b.pair@ref|let h1 = Packet.init()|var h2 = Packet.init()|var r = h1.pair@ref|r = h2.pair@ref|let t = r@follow|h2 = Packet.init()|usep(t.0)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("nt1", "let z = b.pair@ref|let a1 = (1, 2)|let a2 = (3, 4)|var r = a1@ref|r = a2@ref|let t = r@follow|usen(t.0)", "func usen(n: i32) => ()\n", "")]
    [InlineData("tw3", "var r = b.pair@ref|r = d.pair@ref|let x = r@follow.0|usep(x)", "", "")]
    [InlineData("tw3m", "var r = b.pair@ref|r = d.pair@ref|let x = r@follow.0|let m = b@move|usep(x)", "", "")]
    [InlineData("tw3d", "var r = b.pair@ref|r = d.pair@ref|let x = r@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d3", "var t = (b.pair@ref, d.pair@ref)|t = (d.pair@ref, b.pair@ref)|let x = t.1@follow.0|usep(x)", "", "")]
    [InlineData("d3b", "var t = (b.pair@ref, d.pair@ref)|t = (d.pair@ref, b.pair@ref)|let x = t.1@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d3d", "var t = (b.pair@ref, d.pair@ref)|t = (d.pair@ref, b.pair@ref)|let x = t.1@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("tw", "var r = b@ref|r = d@ref|let x = r@follow.pair.0|usep(x)", "", "")]
    [InlineData("tw2", "var r = b@ref|r = d@ref|let x = r@follow.pair.0|let m = b@move|usep(x)", "", "")]
    [InlineData("twd", "var r = b@ref|r = d@ref|let x = r@follow.pair.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d7", "let a: [2 of ref/(raw/u8, i32)] = [b.pair@ref, d.pair@ref]|var i: isize = 1|let x = a[i]@follow.0|usep(x)", "", "")]
    [InlineData("d7b", "let a: [2 of ref/(raw/u8, i32)] = [b.pair@ref, d.pair@ref]|var i: isize = 1|let x = a[i]@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d7d", "let a: [2 of ref/(raw/u8, i32)] = [b.pair@ref, d.pair@ref]|var i: isize = 1|let x = a[i]@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("lim1i", "var i: isize = 1|let a0: [2 of ref/Packet] = [b@ref, d@ref]|let a1: [2 of [2 of ref/Packet]] = [a0, a0]|let y = a1[i][i]@follow.pair.0|let m = b@move|usep(y)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d13", "let t = (b.pair@ref, d.pair@ref)|let x: raw/u8 = match t|    (_, let q) => q@follow.0|usep(x)", "", "")]
    [InlineData("d13d", "let t = (b.pair@ref, d.pair@ref)|let x: raw/u8 = match t|    (_, let q) => q@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d13b", "let t = (b.pair@ref, d.pair@ref)|let x: raw/u8 = match t|    (_, let q) => q@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("cy1g", "var r = b@ref|var s = d@ref|while cond()|    let t = r|    r = s|    s = t|let n = r@follow.pair.0|usep(n)|let y = s@follow.pair.0|let m = b@move|usep(y)", Cond, "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("cy1h", "var r = b@ref|var s = d@ref|while cond()|    let t = r|    r = s|    s = t|let n = s@follow.pair.0|usep(n)|let y = r@follow.pair.0|let m = d@move|usep(y)", Cond, "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("d15", "var t = (b.pair@ref, d.pair@ref)|let u = t@ref|let x = t.1@follow.0|let y = u@follow.1@follow.0|usep(x)|usep(y)", "", "")]
    [InlineData("d15d", "var t = (b.pair@ref, d.pair@ref)|let u = t@ref|let x = t.1@follow.0|let y = u@follow.1@follow.0|let m = d@move|usep(x)|usep(y)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("v1", "let r = b.pair@ref|let rr = r@ref|let x = rr@follow@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("v1d", "let r = b.pair@ref|let rr = r@ref|let x = rr@follow@follow.0|let m = d@move|usep(x)", "", "")]
    [InlineData("a04", "let s = b.arr.slice()|let x = s[0]|usep(x)", "", "")]
    [InlineData("d6arr", "let a = [b.pair@ref, d.pair@ref]|let x = a[1]@follow.0|usep(x)", "", "")]
    [InlineData("d7arr", "let a = [b.pair@ref, d.pair@ref]|var i: isize = 1|let x = a[i]@follow.0|usep(x)", "", "")]
    [InlineData("d14", "var t = (b.pair@ref, d.pair@ref)|let u = t@uniq|let x = t.1@follow.0|usep(x)", "", "")]
    [InlineData("d14d", "var t = (b.pair@ref, d.pair@ref)|let u = t@uniq|let x = t.1@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("rv1d", "let tt = (Packet.init(), d.pair@ref)|let p = tt.1@raw|let x = tt.1@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("q1", "var tt = (Packet.init(), b.pair@ref)|let p = tt@raw|tt.1 = d.pair@ref|let x = tt.1@follow.0|usep(x)", "", "")]
    [InlineData("q11", "var tt = (Packet.init(), b.pair@ref)|let p = tt.0@raw|tt.1 = d.pair@ref|let x = tt.1@follow.0|usep(x)", "", "")]
    [InlineData("ps1", "var t = (b.pair@ref, b.pair@ref)|t.1 = d.pair@ref|let x = t.1@follow.0|usep(x)", "", "")]
    [InlineData("ps1m", "var t = (b.pair@ref, b.pair@ref)|t.1 = d.pair@ref|let x = t.1@follow.0|let m = d@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("ps1b", "var t = (b.pair@ref, b.pair@ref)|t.1 = d.pair@ref|let x = t.1@follow.0|let m = b@move|usep(x)", "", "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("mxe", "let q = pickR(b.pair@ref)|let x = q@follow.0|let m = b@move|usep(x)", PickR, "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("rbc", "let r: ref/(raw/u8, i32) = b.pair@ref|let q = pickR(r@follow@ref)|let x = q@follow.0|let m = b@move|usep(x)", PickR, "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("rbc2", "let q1 = pickR(b.pair@ref)|let q2 = pickR(q1@follow@ref)|let x = q2@follow.0|let m = b@move|usep(x)", PickR, "")] // V by S1-h18 (the raw pointer read past the dereference carries no Loan and reaches no holder), FIRST raw C A3a (design §4.1)
    [InlineData("rbcv", "let r: ref/(raw/u8, i32) = b.pair@ref|let q = pickR(r@follow@ref)|let x = q@follow.0|usep(x)|let m = b@move", PickR, "")]
    [InlineData("mxq", "let q = pickR(b.pair@ref)|let x = q@follow.0|let m = b@move|usep(x)|let y = q@follow.1|usen(y)", PickR + "func usen(n: i32) => ()\n", "b")]
    public void ALayerReadThroughADereferenceCarriesNoRawLoan(string id, string lines, string declarations, string expected)
    {
        var c = MirBuildTest.Compile(LentShapes + declarations + $"func {id}(fresh: raw/u8)\n    let b = Packet.init()\n    let d = Packet.init()\n" +
            string.Concat(lines.Split('|').Select(static x => "    " + x + "\n")));
        Assert.Equal(
            expected.Length == 0 ? string.Empty : string.Join(" | ", expected.Split('|').Select(x => $"{id}: {x}").Order(StringComparer.Ordinal)),
            string.Join(" | ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]).Order(StringComparer.Ordinal)));
    }

    // G1301 C (SPEC 5.7 Reading a Field through a dereference, 15.6 Holders; the owner's O-547 (a)): a read of a layer through a call's
    // result or a reference with no closed lent position carries its layer, and a raw pointer read there carries no Loan (SPEC 5, S1-h18):
    // the rows whose record, until raw C A3a, rested on `tabling`'s rested parents (R7-M129) or 15.6 Addresses' own-step text, which S2-h5
    // removes, are V and accepted (FIRST A3a); e1c keeps Binding's UOR, an independent record; nbkt's `k = 2` went at A3b (x, a raw pointer,
    // carries no Loan; V by S2-h13); vws keeps its UnsafeBlockRequired_Kd. The rows whose signature or
    // declarations the template above lacks (UnplacedReads), with their published records; labels from SPEC before any run (G1301 C's
    // design section 6 and its review's twins; A3a design §4.1).
    [Theory]
    [InlineData("cy1", "")] // V (U1's named limit, a store cycle)
    [InlineData("cy1b", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("cy1bv", "")] // V: cy1b's cycle, the write at b.plain disjoint from b.p.pair
    [InlineData("cyp", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("cypv", "")] // V: cyp with x dead at `h@move`
    [InlineData("lim1", "")] // V (U1's named limit, B1's)
    [InlineData("epr", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("tw3j", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("prsj", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("e1c", "UnsatisfiedOriginRelation_Kd: b.pair@ref")] // I: UOR (Binding, an independent record); its CLC at `b@move` went at raw C A3a (V-h18, design §4.1)
    [InlineData("e1d", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("e1p", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("e1pv", "")] // V (SPEC 5.7, 15.6.2; design 2h item 4, E empty): e1p over Hold, whose closed store hh.plain names no layer, so the union is C
    [InlineData("pxp", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("nbkt", "")] // V by S2-h13 (a raw pointer carries no Loan, alone or as a part of a value), FIRST A3b: x, read past q's dereference, carries nothing past `k = 2`
    [InlineData("lpx", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("nl", "")] // V: only shared reads through r; the view has no Loan (N8's twin)
    [InlineData("rcall", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("lpr", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("ist", "")] // I until raw C A3a; V by S1-h18 (x, a raw pointer read past the call's result or reference, carries no Loan), FIRST raw C A3a (design §4.1)
    [InlineData("vst", "")] // V: ist with h dead at `b@move`
    [InlineData("rbc3v", "")] // V: a Reborrow chain, x dead at `b@move`
    [InlineData("vws", "UnsafeBlockRequired_Kd: b.data = fresh")] // I by SPEC 5.7 h31 (a write of a non-null source to an owning raw layer's Place outside an unsafe context), an independent record
    public void ALayerReadThroughACallsResultCarriesNoRawLoan(string id, string records)
        => Assert.Equal(records.Length == 0 ? [] : records.Split(" | "), RawPointerSyntaxTest.Records(LentShapes + PickR + UnplacedReads[id]));

    // G1301 U1d (its design section 3, Store cycles; Revision 2d R2, Revision 2e Note 1): borrows stored from one another round a loop
    // through an owning handle's payload keep their own spans, their stores outside the cycle with the cycle's open candidate (SPEC 6.2
    // permits the reach; 15.6 Holders, 5.7). The read x is Node's `data: raw/u8 during self`, a raw pointer whose value carries no Loan
    // and reaches no holder (SPEC 5, S1-h18, h26), so neither h@move (cyo) nor k@move (cyw) conflicts while x is used: both are valid
    // from raw C A3a (FIRST A3a; until then cyo erred by h's closed, direct own-step entry and cyw by the cycle's open candidate), as cyov,
    // with x dead at the move, is.
    [Fact]
    public void ACycleOfBorrowsThroughAPayloadReadsARawLayerThatCarriesNoLoan()
    {
        var c = MirBuildTest.Compile(LentShapes + CycleNode + """
            func cyo(c: bool, h: obj/Node, k: obj/Node)
                var p = h@follow@ref
                var q = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = p@follow.next@follow@ref
                let x = p@follow.data
                let m = h@move
                usep(x)
            func cyov(c: bool, h: obj/Node, k: obj/Node)
                var p = h@follow@ref
                var q = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = p@follow.next@follow@ref
                let x = p@follow.data
                usep(x)
                let m = h@move
            func cyw(c: bool, h: obj/Node, k: obj/Node)
                var p = h@follow@ref
                var q = h@follow@ref
                var r = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = r@follow.next@follow@ref
                    r = p@follow.next@follow@ref
                let x = p@follow.data
                let m = k@move
                usep(x)

            """);
        Assert.Empty(Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // V16 (SPEC 5.2.1; raw-c A1, M3; raw C A3a): a view that reads a `during self` layer N times holds no Loan (each read gives a raw
    // pointer, which carries none, S1-h18, h26), so it runs no stratum: it makes no Loan set at any N (equal bytes), and its work grows
    // linearly (a work bound; the own-step entries and the address pre-pass went at A3a).
    [Fact]
    public void AnOwnStepOnlyViewRunsNoStratum()
    {
        const string Shape = "func shape(b: uniq/Buf<i32>)\n«N:    let p{0} = b.data\n»«N:    usep(p{0})\n»";
        var runs = new[] { 32, 64, 128 }.Select(n => Measured(Prelude + RawShapes + Expand(Shape, n, 0))).ToArray();
        long[] work = [.. runs.Select(static x => x.Work)];
        long[] bytes = [.. runs.Select(static x => x.Bytes)];
        output.WriteLine($"N 32, 64, 128: work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        Assert.True(bytes[0] == bytes[1] && bytes[1] == bytes[2], $"bytes {string.Join(", ", bytes)}");
        Assert.True(Grows(work, 2), $"work {string.Join(", ", work)}");
    }

    // V16 (PLAN G307; DECISIONS R4-M157): A5's Type walks visit a Type once per walk, each visit a step, so over BU's family
    // D_i<T> { x: D_{i+1}<(T, T)> }, whose last part is a Tuple DAG of 2^(n-1) positions, A5's work grows linearly in n (DECISIONS
    // BU-58). A work bound: the address pre-pass's walks went with raw C A3a, so the work only falls.
    [Theory]
    [InlineData("i32")]
    [InlineData("raw/i32 during static")]
    public void TheAddressWalksVisitATypeDagOncePerWalk(string leaf)
    {
        long[] work = [.. new[] { 8, 12, 16 }.Select(n => Measured(Prelude + TypeDag(leaf, n)).Work)];
        output.WriteLine($"N 8, 12, 16: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 2), $"work {string.Join(", ", work)}");
    }

    // V16 (G1301, design scaling row 8; DECISIONS R4-M157): over BU's family, a chain of shared Reborrows from D_n's part, each level one
    // of the two parts of the level before, keeps A5's work linear in n: a lent position is its frontier, whose node is the part's Type
    // DAG node (one per level), not the path to it.
    [Theory]
    [InlineData("raw/i32 during static")]
    public void ATypeDagReborrowChainIsLinearInItsDepth(string leaf)
    {
        long[] work = [.. new[] { 8, 12, 16 }.Select(n => Measured(Prelude + TypeDagReborrow(leaf, n)).Work)];
        output.WriteLine($"N 8, 12, 16: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 2), $"work {string.Join(", ", work)}");
    }

    // V16 (PLAN G667a): an address names its Place (SPEC 5.2.1 condition 1), so the N part addresses of one root h that one holder t
    // holds are N entries, which each of the N stores through t's elements reads: Work and bytes grow as N², within the class's quadratic
    // bound (5; DECISIONS R4-M159). Work and bytes at N 16, 32, 64 with their growth factors: dev (4562e91f0, one root address) 124,823,
    // 128,842, 136,877 (2.00) and 4,444 flat; G667a 126,068, 133,647, 155,714 (2.91) and 5,044, 6,676, 13,012 (3.88). A work bound from
    // raw C A3a, whose raw pointers name nothing (S1-h18; S2-h5), so the work only falls. Its verdict twin is
    // ARawPointerCarriesNoHolderItAddresses's partAddresses.
    [Fact]
    public void PartAddressesInOneHolderCostAsTheirEntries()
    {
        var (sizes, work, bytes) = (new[] { 16, 32, 64 }, new long[3], new long[3]);
        for (var i = 0; i < sizes.Length; i++)
        {
            (work[i], bytes[i]) = Measured(Prelude + PartAddresses(sizes[i]));
        }

        output.WriteLine($"N {string.Join(", ", sizes)}: work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        Assert.True(Grows(work, 5), $"work {string.Join(", ", work)}");
        Assert.True(Grows(bytes, 5), $"bytes {string.Join(", ", bytes)}");
    }

    // SPEC 15.6.4 (raw C plan B1a; DECISIONS R4-M131 Q4 (a), BU-40, R4-M138): V from B1a (S2-h3: a raw argument retains nothing, however
    // many raw layers it has; S2-h2: a result or storage holds a value through a raw layer only at an owning raw layer's pointee): no chain
    // of reads through a raw argument is retained, so a pointee two or more raw reads deep keeps no Loan when a holder on the way is
    // replaced after the call: a result two raw layers below the argument (getRRRRepl, also through a reference, getRFRRepl), a raw slot
    // written from them (fRRRRepl), the written argument read through itself (unlinkRBad), a lent result three raw layers deep (lend3Repl),
    // a popped pointer whose pointee is replaced after the call (popLateBad, popLateBadX), and a chain through E, the storage the body
    // does not own (viaEBad): each `y = 5` is valid, as are the twins with the result's use before `y = 5` and viaEOk without the store
    // (getRRROk, fRRROk, unlinkROk, lend3Ok); lend3's other argument (z@ref) is kept nowhere: the written storage (h2, h1, h3) is a raw
    // layer without an Origin, which retains nothing a call stores through it (S2-h2/h3; V, FIRST A2). By 15.7's identity rule (RC-F33)
    // `exchange`'s result and `swap`'s other target are moves of x's old value, which keeps its Loans; that value is a raw pointer, which
    // carries no Loan and no address (SPEC 5, S1-h18; S2-h5), so exchangeTwoBadX's `old` and swapTwoBad's z keep nothing of y and their use
    // after `y = 5` is valid (I by 15.7's identity rule while raw values carried addresses, until raw C A3a; V from A3a), as their twins
    // (exchangeTwoOk, swapTwoOk) are.
    [Fact]
    public void AChainOfReadsThroughARawArgumentRetainsNothing()
        => Assert.Empty(
            Problems(RawShapes + ChainShapes + ChainForms));

    // SPEC 23.1.2: the chain's error stands beside an unrelated error. From B1a a raw argument's chain retains nothing (S2-h3; the
    // getRRRRepl form above is valid), so the chain is a safe one past two shared layers, B1d's must-not-move `pick` (15.6.4).
    [Fact]
    public void AChainRowsErrorStandsBesideAnUnrelatedError()
        => Assert.Equal(["pickRepl: z = [2]"], RejectedProblems(SafeChainRepl + "    let unrelated: bool = 3\n"));

    // A safe Chain row's form: `pick` reads a copy through two shared layers, so r keeps z's Loan while `z = [2]` writes z.
    private const string SafeChainRepl = """
        func pick<T>(p: ref/(ref/T during b)) -> T
            T is Copy
            return p@follow@follow@copy
        func pickRepl()
            var z: Array<i32> = [1]
            let a = z@ref
            let b = a@ref
            let r = pick<ref/Array<i32>>(p: b@ref)
            z = [2]
            inspect(r)

        """;

    // PLAN G255 (C3; DECISIONS R4-M143): popLateOk is SPEC-valid (SPEC 4.9.6; the pointee is replaced and the popped pointer used before
    // `y = 5`), as check accepts it: its literal is one aggregate (DECISIONS R5-M129), which writes no receiver store and leaves
    // no Φ_E in its elements, so pop's Chain row reads no E; built by appends, each receiver store, a referent store, reaches refs(S) only.
    [Fact]
    public void APopOverElementsAnUntiedStoreReachedIsValid()
    {
        const string PopLateOk = "func popLateOk()\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    var h: raw/u8 = null\n" +
            "    var a: Array<raw/(raw/u8)> = [h@raw]\n    h = w@raw@raw/u8\n    let x = a.pop()\n    inspect(a)\n    h = null\n    inspect(x)\n" +
            "    y = 5\n";
        Assert.Empty(Problems(RawShapes + PopLateOk));
        Assert.Empty(MinimalEmissionTest.Analyze("func inspect<T>(value: ref/T) => ()\n" + PopLateOk + "public func main() => ()\n").Problems);
    }

    // SPEC 5.4: a bare `@raw` "checks like an immediately ending `@ref`, reads nothing and leaves no Loan", so h's write while
    // p lives is valid; the clause's error half, a `@raw` while an exclusive borrow of h is live, is MirBorrowsTest.Derived's z-raw-ok.
    [Fact]
    public void ABareRawLeavesNoLoan()
        => Assert.Empty(Problems("func rawWrite()\n    var h = 1\n    let p = h@raw\n    h = 2\n    _ = p == null\n"));

    // SPEC 15.6.4, 5.7, 5.2 (PLAN G415; DECISIONS BU-91): an owning raw layer's pointee is stored content of the holding value, so a borrow
    // `at` forms within the storage a receiver holds through a `during self` raw layer, punned to another Type than its pointee's, keeps
    // the receiver's Loan: each errs at the free while the result lives (punRefUse also at `b@uniq`; punStoreUse through a stored local,
    // punHolderAssign in the holder's own Tuple). V from B1a (S2-h2: a result or storage holds a value through a raw layer only at an
    // owning raw layer's pointee): a raw layer stating no Origin (IntBuf, unpunned, and PunNo, punned) holds no storage of the receiver, so
    // the borrow formed there keeps nothing and intUse and punNoUse are valid. Fails on dev a788e14d5: the pun forms are valid.
    [Fact]
    public void ABorrowFormedInPunnedRawStorageKeepsItsInput()
    {
        const string Source = """
            struct IntBuf
                internal var p: raw/i32
                public init()
                    unsafe
                        self.p = Raw.allocate<i32>(1)
                        Raw.initialize(self.p, 7)
                public func at(self: ref/Self) -> ref/i32
                    unsafe => return (*self.p)@ref
                public func free(self: uniq/Self)
                    unsafe => Raw.release(self.p)
                    self.p = null
            struct PunBuf
                internal var buffer: raw/u8 during self
                public init()
                    unsafe
                        self.buffer = Raw.allocate<u8>(4)@(raw/u8 during self)
                        Raw.initialize(self.buffer@raw/i32, 7)
                public func at(self: ref/Self) -> ref/i32
                    unsafe => return (*(self.buffer@raw/i32))@ref
                public func free(self: uniq/Self)
                    unsafe => Raw.release(self.buffer)
                    self.buffer = null
            struct PunNo
                internal var buffer: raw/u8
                public init()
                    unsafe
                        self.buffer = Raw.allocate<u8>(4)
                        Raw.initialize(self.buffer@raw/i32, 7)
                public func at(self: ref/Self) -> ref/i32
                    unsafe => return (*(self.buffer@raw/i32))@ref
                public func free(self: uniq/Self)
                    unsafe => Raw.release(self.buffer)
                    self.buffer = null
            func intUse()
                var b = IntBuf.init()
                let r = b.at()
                b.free()
                inspect(r)
            func intOk()
                var b = IntBuf.init()
                let r = b.at()
                inspect(r)
                b.free()
            func punUse()
                var b = PunBuf.init()
                let r = b.at()
                b.free()
                inspect(r)
            func punOk()
                var b = PunBuf.init()
                let r = b.at()
                inspect(r)
                b.free()
            func punRefUse()
                var b = PunBuf.init()
                let rb = b@ref
                let r = rb.at()
                let ub = b@uniq
                ub.free()
                inspect(r)
            func punStoreUse()
                var zero = 0
                var keep: ref/i32 = zero@ref
                var b = PunBuf.init()
                keep = b.at()
                b.free()
                inspect(keep)
            func punHolderAssign()
                var zero = 0
                var h: (PunBuf, ref/i32) = (PunBuf.init(), zero@ref)
                h.1 = h.0.at()
                h.0.free()
                inspect(h.1)
            func punNoUse()
                var b = PunNo.init()
                let r = b.at()
                b.free()
                inspect(r)
            func punNoOk()
                var b = PunNo.init()
                let r = b.at()
                inspect(r)
                b.free()

            """;
        Assert.Equal(
            [
                "punUse: b.free() CallActivationConflict_Kd", "punRefUse: b@uniq", "punRefUse: ub.free() CallActivationConflict_Kd",
                "punStoreUse: b.free() CallActivationConflict_Kd", "punHolderAssign: h.0.free() CallActivationConflict_Kd",
            ],
            Problems(Source));
    }

    // The same rule at a position (PLAN G415's review B1; DECISIONS BU-91): `make`'s result holds `during self` storage that `x` reaches
    // by its Origin, so it keeps `big`'s Loan: posUse errs at `big = 3` while `h` lives, posOk writes after its last use. Fails on dev
    // a788e14d5: posUse valid.
    [Fact]
    public void AResultHoldingRawStorageKeepsAnInputOfAnyType()
        => Assert.Equal(
            ["posUse: big = 3"],
            Problems("""
                struct HolderA {a}
                    public var r: ref/i32 during a
                    public var buffer: raw/u8 during self
                    public init(r: ref/i32 during a)
                        self.r = r
                        unsafe => self.buffer = Raw.allocate<u8>(8)@(raw/u8 during self)
                func make(x: ref/i64 during a, y: ref/i32 during a) -> HolderA during a
                    return HolderA.init(y)
                func posUse()
                    var one = 1
                    var big: i64 = 2
                    let h = make(big@ref, one@ref)
                    big = 3
                    inspect(h.r)
                func posOk()
                    var one = 1
                    var big: i64 = 2
                    let h = make(big@ref, one@ref)
                    inspect(h.r)
                    big = 3

                """));

    // SPEC 4.8.4, 5.6, 15.6.4 (PLAN G780; C-189; raw C plan B1a): a range selection, a written Raw.slice and Raw.release store nothing
    // through their storage, so the holder array `values` keeps `cell`'s address alone. V from B1a (S2-h3: a raw argument retains nothing):
    // `keep` stores nothing of `spare` (r's Loan) in `cell`, so every form is valid at `kk = 2`, whether `cell` is dead after it (range,
    // written, released) or read after it (rangeBad, writtenBad), through a user function of Raw.slice's shape (userBad), after
    // Raw.initialize stores a pointer from an integer (initializedBad, SPEC 5.5) or past a reslice (nestedReadAfter). `released` releases a
    // stack element's address and `initializedBad` initializes an Initialized Place: both break 5.6's run-time preconditions and only probe
    // the analysis. A reslice's range selection stores nothing through its backing either, its Slice tied to that backing (DECISIONS
    // R4-M63's amendment): subRange `sl[0..1]`, nested `values[..][1..]`, whole `sl[..]` and ending `sl[..1]` are valid.
    [Fact]
    public void ARawArgumentBesideASliceOrReleaseRetainsNothing()
        => Assert.Empty(
            Problems("""
                func keep(slot: raw/(raw/u8), value: raw/u8) => ()
                func mine(storage: raw/(raw/(raw/u8)), length: isize) => ()
                func range()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    let values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    let sl = values[..]
                    keep(values[0], spare)
                    kk = 2
                func rangeBad()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    let values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    let sl = values[..]
                    keep(values[0], spare)
                    kk = 2
                    let z = cell
                func written()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    let values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    unsafe
                        let w = Raw.slice(values[0]@raw, 2)
                    keep(values[0], spare)
                    kk = 2
                func writtenBad()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    let values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    unsafe
                        let w = Raw.slice(values[0]@raw, 2)
                    keep(values[0], spare)
                    kk = 2
                    let z = cell
                func userBad()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    var values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    mine(values[0]@raw, 2)
                    keep(values[0], spare)
                    kk = 2
                func released()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    let values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    unsafe
                        Raw.release(values[1]@raw)
                    keep(values[0], spare)
                    kk = 2
                func initializedBad(n: usize)
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var cell: raw/u8 = null
                    var values: [2 of raw/(raw/u8)] = [cell@raw, cell@raw]
                    let q = n@raw/(raw/u8)
                    unsafe
                        Raw.initialize(values[0]@raw, q)
                    keep(values[0], spare)
                    kk = 2
                func subRange()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let part = sl[0..1]
                    let p = part[0]@raw
                    keep(p, spare)
                    kk = 2
                func nested()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let part = values[..][1..]
                    let p = part[0]@raw
                    keep(p, spare)
                    kk = 2
                func whole()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let part = sl[..]
                    let p = part[0]@raw
                    keep(p, spare)
                    kk = 2
                func ending()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let part = sl[..1]
                    let p = part[0]@raw
                    keep(p, spare)
                    kk = 2
                func nestedReadAfter()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let part = values[..][1..]
                    let p = part[0]@raw
                    keep(p, spare)
                    kk = 2
                    let z = part[0]

                """));

    // Content rows stay one read (SPEC 15.6.4's premises; R4-M138 keys the closure on the row's kind only): an Array iterator's `next`
    // (its premise result row), a Dictionary `remove`'s key borrow and a Utf8Writer `write<T>` (a store untied only by `static`) keep what
    // one read carries, valid where the borrowed values are not used after `y = 5`; the twins use them after it. A Content result through
    // two Derefs (D-935; SPEC 15.6.3's `takeFirst`, 15.6.4): Cell's `get` keeps what a read through its receiver carries (x.v's Loan on
    // y), not the receiver's parent Loans r's read gives back, so rr2c is valid as rr1c is, and rr2ci errs at `y = 2` alone; the Loan
    // the read at the last Deref carries stays where the intermediate holds it too (adGm, adG2m; adGm0 without h.1's) and after the
    // route is replaced (stGm).
    [Fact]
    public void AContentRowStaysOneRead()
        => Assert.Equal(
            ["iterLate: y = 5", "emitLate: y = 5", "rr2ci: y = 2", "adGm: y = 2", "adGm0: y = 2", "adG2m: y = 2", "stGm: y = 2"],
            Problems(RawShapes + """
                struct Cell {a}
                    public var v: ref/i32 during a
                    public init(v: ref/i32 during a) => self.v = v
                    public func get(self: uniq/Self) -> ref/i32 during a
                        return self.v
                func iterOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let a: Array<ref/i32> = [w]
                    var it = a.iterate()
                    let first = it.next()
                    inspect(first)
                    y = 5
                func iterLate()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let a: Array<ref/i32> = [w]
                    var it = a.iterate()
                    let first = it.next()
                    y = 5
                    inspect(first)
                func dictKeyOk()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    var d: Dictionary<i32, ref/i32> = [:]
                    var k: i32 = 1
                    _ = d.remove(k)
                    k = 2
                    inspect(d)
                    y = 5
                func emitOk(writer: uniq/Utf8Writer)
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    _ = writer.write(w@follow)
                    inspect(w)
                    y = 5
                func emitLate(writer: uniq/Utf8Writer)
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    _ = writer.write(w@follow)
                    y = 5
                    inspect(w)
                func rr1c()
                    let y: i32 = 1
                    var x = Cell.init(v: y@ref)
                    var r = x@uniq
                    let g = r@follow.get()
                    inspect(x@ref)
                    inspect(g)
                func rr2c()
                    let y: i32 = 1
                    var x = Cell.init(v: y@ref)
                    var r = x@uniq
                    let rr = r@uniq
                    let g = rr@follow.get()
                    inspect(x@ref)
                    inspect(g)
                func rr2ci()
                    var y: i32 = 1
                    var x = Cell.init(v: y@ref)
                    var r = x@uniq
                    let rr = r@uniq
                    let g = rr@follow.get()
                    inspect(x@ref)
                    y = 2
                    inspect(g)
                func adGm()
                    var y: i32 = 1
                    let v = y@ref
                    var c = Cell.init(v: v)
                    var h = (c@uniq, v)
                    let g = h.0@follow.get()
                    y = 2
                    inspect(g@ref)
                func adGm0()
                    var y: i32 = 1
                    let v = y@ref
                    var c = Cell.init(v: v)
                    var h = (c@uniq, 0)
                    let g = h.0@follow.get()
                    y = 2
                    inspect(g@ref)
                func adG2m()
                    var y: i32 = 1
                    let v = y@ref
                    var c = Cell.init(v: v)
                    var h = (c@uniq, v)
                    let rr = h@uniq
                    let g = rr@follow.0@follow.get()
                    y = 2
                    inspect(g@ref)
                func stGm()
                    var y: i32 = 1
                    let v = y@ref
                    var q: i32 = 3
                    let u = q@ref
                    var c1 = Cell.init(v: v)
                    var c2 = Cell.init(v: u)
                    var h = (c1@uniq, v)
                    var h2 = (c2@uniq, u)
                    var rr = h@uniq
                    let c = rr@follow.0@follow@uniq
                    rr = h2@uniq
                    let g = c@follow.get()
                    y = 2
                    inspect(g@ref)
                """));

    // V16 (R4-M138): a closure queues each holder once and joins what it read in one n-ary union (MirLoanSets.Union), so the Work its Chain
    // rows add beside the same body without them is linear in what they read: N calls each reading a pointer chain of depth K, a K-cycle
    // of raw holders read once, N vacuous Chain rows (`Raw.allocate`'s count) after E holds M addresses of Loan holders, and a holder
    // fanning out to M addresses, and N sparse rows (the N2 landing review 2's B1: each joins {Φ_E} and one of N Loans, so its least and
    // greatest elements span the body's numbering). A linear measure's growth doubles per doubling (2.00 to 2.04 measured); the bound 2.1
    // leaves its margin for the marker words the union sorts (a log factor's 2.14 to 2.25 for balanced unions; a union reading its range
    // 2.69 and 3.03 on the sparse rows; a quadratic's 4).
    [Fact]
    public void AChainsWorkIsWithinWhatItReads()
    {
        const string Read = "    _ = touch(h)\n";
        long[] calls = [.. new[] { 16, 32, 64 }.Select(n => this.Added(PointerChain(8, n, "w"), PointerChain(8, 0, "w")))];
        long[] depth = [.. new[] { 16, 32, 64 }.Select(k => this.Added(PointerChain(k, 8, "w"), PointerChain(k, 0, "w")))];
        long[] cycle = [.. new[] { 16, 32, 64 }.Select(k => this.Added(PointerChain(k, 1, "h0"), PointerChain(k, 0, "h0")))];
        long[] vacuous = [.. new[] { 16, 32, 64 }.Select(n => this.Added(Escaping(8, n), Escaping(8, 0)))];
        long[] escaped = [.. new[] { 16, 32, 64 }.Select(m => this.Added(Escaping(m, 8), Escaping(m, 0)))];
        long[] fan = [.. new[] { 16, 32, 64 }.Select(m => this.Added(FanOut(m, Read), FanOut(m, string.Empty)))];
        long[] sparse = [.. new[] { 64, 128, 256 }.Select(n => this.Added(Sparse(n, calls: true), Sparse(n, calls: false)))];
        output.WriteLine($"calls {string.Join(", ", calls)}; depth {string.Join(", ", depth)}; cycle {string.Join(", ", cycle)}; " +
            $"vacuous {string.Join(", ", vacuous)}; escaped {string.Join(", ", escaped)}; fan {string.Join(", ", fan)}; sparse {string.Join(", ", sparse)}");
        Assert.All(new[] { calls, depth, cycle, vacuous, escaped, fan, sparse }, static x => Assert.True(Grows(x, 2.1), string.Join(", ", x)));
    }

    // G415-N3 P1 (SPEC 15.6.4 item 1, 5.7 Calls; DECISIONS R4-M249): a store writes storage the body does not own (E)
    // past a holder only where what it reads was reached through no shared layer (Φ_W), and the declared step keeps dev's E at a target
    // it cannot place. A sibling part's raw layer is no storage a call through another part writes (r3SibAddrArrOk, r2SibArrOk); since
    // S2-h3 no call stores through a pointer of its own at a raw layer without an Origin, through the whole (r3SibAddrWholeBad,
    // r2SibArrWholeBad) or at a reading key (p1rKeyedAddrBad, p1rOwnStepAddrBad, r2ArrRawBad; V, FIRST A2), as never past a shared one
    // (r2ArrRawSharedOk, r2SibPastSharedOk); a stated layer's pointee is a declared-step target (r3Stated*). Labels from SPEC before
    // any run (artifacts/units/g415n3/p1-labels.md, Revision 2 and the
    // reviewers' twins; the p1rOwnStep and p1dProbe records as Revision 1 corrected them after its run); "var v" is the conflict that ends
    // v's Loan.
    [Theory]
    [InlineData("r3SibAddrArrOk", P1Sibling + "|p1PutArr(t.1@uniq, z@ref)|z = 3", "")]
    [InlineData("r3SibAddrArrUseBad", P1Sibling + "|p1PutArr(t.1@uniq, z@ref)|z = 3|inspect(t@ref)", "z = 3")]
    [InlineData("r3SibAddrWholeBad", P1Sibling + "|p1PutArrT2(t@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("r3SibAddrDerefBad", P1Sibling + "|p1PutRR(t.0@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("r3StatedCellBad", P1Cell + "|var c = P1Cell<raw/(ref/i32)>.init(a@ref, h@raw)|c.put(z@ref)|z = 3", "")] // V: `var y` from B1a (S2-h2: c holds h, its owning layer's pointee, but nothing through h's raw layer); `var a` and `z = 3` from B1b (S2-h4: no untie of init's unstated raw layer gives c storage the body does not own, and c is unused after z = 3).
    [InlineData("r3StatedCellOk", P1Cell + "|var c = P1Cell<ref/i32>.init(a@ref, x@raw)|c.put(z@ref)|z = 3", "")]
    [InlineData("r3StatedSubOk", P1Sub + "|c.put(z@ref)|z = 3", "")]
    [InlineData("r3StatedSubUseBad", P1Sub + "|c.put(z@ref)|z = 3|inspect(t@ref)", "")] // V by S1-h18 (the stated layer's pointee is reached through a raw pointer that carries no Loan; its lent position went), FIRST raw C A3a (stops-c2 group B); I by C1b's formation record if it states a raw Origin (S1-h33)
    [InlineData("r2SibArrOk", P1SiblingRaw + "|var a: Array<ref/i32> = [y2@ref]|var t = (h, a@move)|p1PutArr(t.1@uniq, z@ref)|z = 3", "")]
    [InlineData("r2SibArrUseBad", P1SiblingRaw + "|var a: Array<ref/i32> = [y2@ref]|var t = (h, a@move)|p1PutArr(t.1@uniq, z@ref)|z = 3|inspect(t@ref)", "z = 3")]
    [InlineData("r2SibArrWholeBad", P1SiblingRaw + "|var a: Array<ref/i32> = [y2@ref]|var t = (h, a@move)|p1PutArrT(t@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("r2ArrRawBad", P1Addr + "|var arr: Array<raw/(ref/i32)> = [h]|p1PutA(arr@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("r2ArrRawSharedOk", P1Addr + "|var arr: Array<raw/(ref/i32)> = [h]|p1PutAr(arr@ref, z@ref)|z = 3", "")]
    [InlineData("r2SibStatedOk", P1SiblingRaw + "|var t = (h, y2@ref)|p1PutR2(t.1@uniq, z@ref)|z = 3", "")]
    [InlineData("r2SibPastSharedOk", P1SiblingRaw + "|var t = (h@ref, y2@ref)|p1PutR2(t.1@uniq, z@ref)|z = 3", "")]
    [InlineData("p1rKeyedAddrBad", P1Addr + "|p1Put(h@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("p1rOwnStepAddrBad", P1Addr + "|var arr: Array<uniq/(raw/(ref/i32))> = [h@uniq]|p1Put7(arr@uniq, z@ref)|z = 3", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    // h read from a parameter past a shared layer: its pointee keeps the parameter's Origin o, so the store of z's borrow is refuted at the
    // read (UnsatisfiedOriginRelation_Kd), and h is still a node through the Array element's Borrow layer.
    [InlineData("p1rOwnStepShLoanBad", "var z: i32 = 2|let r = s@ref|var h: raw/(ref/i32) = r@follow@follow|var arr: Array<uniq/(raw/(ref/i32))> = [h@uniq]|p1Put7(arr@uniq, z@ref)|z = 3", "r@follow@follow UnsatisfiedOriginRelation_Kd", "s: uniq/(raw/(ref/i32 during o))")] // I (the refuted relation at the read stays); `var h` and `z = 3` go: V by S2-h2/h3 (a raw layer without an Origin or an owning mark retains nothing a call stores through it), FIRST A2.
    [InlineData("p1rOwnStepParamBad", "var z: i32 = 2|var h: raw/(ref/i32) = s@follow|var arr: Array<uniq/(raw/(ref/i32))> = [h@uniq]|p1Put7(arr@uniq, z@ref)|z = 3", "s@follow UnsatisfiedOriginRelation_Kd", "s: ref/(raw/(ref/i32 during o))")] // I (the refuted relation at the read stays); `var h` and `z = 3` go: V by S2-h2/h3 (a raw layer without an Origin or an owning mark retains nothing a call stores through it), FIRST A2.
    // P1-d's row: a Deep holder d with Φ_W beside h. s's slot is {Φ_E} (a `ref/` parameter), so E is reached only by h's own pointer with
    // its layer's record, and d's left-out step would write E with all it carries: p1St2(t@uniq)'s limit, a record added on a program dev
    // rejects (dev wrote E past h through s's Φ_W).
    [InlineData("p1dProbe", "var h: raw/(ref/i32) = s@follow|var arr: Array<uniq/(raw/(ref/i32))> = [h@uniq]|var d = (w, " + P1Nest + ")|var t = (arr@uniq, d@uniq)|p1St2(t@uniq)", "var d = (w, " + P1Nest + ") OwnershipDepthLimit_Kd|p1St2(t@uniq) OwnershipDepthLimit_Kd", "s: ref/(raw/(ref/i32 during o)), w: uniq/i32 during k")] // The two limits stay; `var h`, `var arr` and `var d` go: V by S2-h2/h3 (a raw layer without an Origin or an owning mark retains nothing a call stores through it), FIRST A2.
    public void AStoreWritesUnownedStorageOnlyPastWhatNoSharedLayerReaches(string id, string lines, string expected, string parameters = "")
        => Assert.Equal(OwnStepExpected(id, expected), P1Problems(id, parameters, lines));

    // SPEC 15.6.4 as S2-h2 and h3 revise it (raw C plan B1a; design B1d §3 and §5): a raw layer is no borrow, in an argument or in what
    // may retain it, so a result or storage holds a value through a raw layer only at an owning raw layer's pointee, and a raw argument
    // retains nothing, however many raw layers it has. The argument's own value is still retained by storage that can hold a value of its
    // Type, but from raw C A3a a raw pointer's value carries no Loan (S1-h18; adv2 and rc-lent-i, FIRST A3a), an owning layer's pointee is
    // stored content (I12, adv3), a Loan Field keeps its Loan (I2), and a raw layer
    // stating an Origin keeps its rows until C1b (ST-3: mk, mk-claim, rc-stated-s). The whole programs of B1d's twins, each with every
    // record its complete check publishes at its line and column, labelled from S2's text before any run.
    [Theory]
    [InlineData("v1", "")] // V (G1648; S2-h2): zs's elements are raw layers stating no Origin, so the loop's writes keep nothing in zs, and the Subject Loan lives only while the Iterator does (14.6.2). A2: 2:5.
    [InlineData("v2", "")] // V (V1 in a Closure; S2-h2): 3:9 goes. A2: 3:9, 5:13 Unsupported_Kd (the Closure's named limit on its by-reference `for` slot, gone with SPEC 7.7.3's raw rule).
    [InlineData("v3", "")] // V (G1136 p06; S2-h2): b.arr's raw/u8 elements keep nothing, so b's later read conflicts with no Loan. A2: 6:5, 9:17.
    [InlineData("v4", "")] // V (S2-h2): a read and a write of zs after the loop. A2: 4:5, 7:5, 7:10, 8:5, 8:5.
    [InlineData("v5", "")] // V (S2-h2): one next over null elements; it and o are dead at the read, and no raw layer retains. A2: 7:5, 7:10.
    [InlineData("v7", "")] // V (S2-h2): an Array<raw/(ref/i32)> element layer states no Origin, so nothing past it is retained. A2: 2:5.
    [InlineData("v8", "")] // V (S2-h2): a parameter's referent iterated, then read. A2: 6:5, 6:10.
    [InlineData("v9", "")] // V (S2-h2): b.arr iterated through r = b@uniq, then b read. A2: 6:5, 10:17.
    [InlineData("v10", "")] // V (S2-h2): step<E> over v7's element Type. A2: 4:5.
    [InlineData("v11", "")] // V (S2-h2, h4): zs's raw/u64 elements state no Origin, so z reaches no storage the body does not own; 2:5 and 3:5 (Held's Address untie, ST-1) went at B1b.
    [InlineData("adv4", "")] // V (S2-h2; B1d review B5 (i)): no sentence retains a raw value past a borrow, and raw/u8 states no Origin. A2: 9:5, 10:5.
    [InlineData("adv4D2", "")] // V (S2-h2; B5 (i)): adv4 at depth 2. A2: 10:5, 11:5.
    [InlineData("rcRawRef", "")] // V (S2-h2): p is a raw argument whose layer states no Origin, so out's referent keeps nothing through it, the Origin inside its pointee included. A2: 10:5.
    [InlineData("rcRawFit", "")] // V (S2-h2): s, a (raw/u8, i32), cannot hold a ref/i32, and its raw element holds a value only at an owning raw layer's pointee. A2: 8:5.
    [InlineData("rcAll1", "")] // V (S2-h2, h4): stS retains nothing through t.0's raw layer stating no Origin, and c2 cannot hold v; r, which may hold v through t.1, is unused after y = 5. Before B1b's A5 reader fix 12:5 (PastEntry's All fallback past the Address layer, M's raw-c ruling 57 item 4).
    [InlineData("rcStatedU", "1:51 UnsatisfiedOriginRelation_Kd")] // V (S2-h2): neither src's stated nor dst's unstated raw layer is a borrow, so b keeps nothing from take; 1:51 is mk's body (C1a's), which stays. A2: 1:51 UnsatisfiedOriginRelation_Kd, 11:5.
    [InlineData("i5V", "9:5; 9:13")] // V, a defect row outside the C plan (RC-F27 item 3): zs retains the iterator's own uniq Loan past next() over Array<ref/i32>; open issue, owner Middle (provisional, M 13:55).
    [InlineData("i2Raw", "4:5")] // I at 4:5 (I2; 15.6.4): ArrayUniqIterator's UniqRemainder keeps zs's Loan by its Loan Field, never by a raw layer, and it is used after the append.
    [InlineData("i12", "33:5")] // I at 33:5 (S1-h11, h14; 15.3.5): Buffer's owning layer's pointee is stored content holding x's Loan, used after x = 2.
    [InlineData("adv1", "9:5")] // I at 9:5 (15.6.4): target's `ref/i32 during anchor` keeps anchor's Loan by its Origin, beside the raw element.
    [InlineData("adv2", "")] // I at 8:5 until A3a (S2-h2's own-value sentence: slot's referent keeps value's own value, the address of w); V from A3a (S1-h18, S2-h5: that value carries no Loan and no address), FIRST A3a.
    [InlineData("rcLent", "")] // V (S2-h2, h3): res holds a raw/u8 only as a shared referent's content, and get writes nothing through r.
    [InlineData("rcLentI", "")] // I at 10:5 until A3a (the address of w, S2-h2's own-value sentence: get stores h.0 through r into cell); V from A3a (S1-h18, S2-h5: `w@raw@raw/u8` carries nothing), FIRST A3a.
    [InlineData("adv3", "12:5")] // I at 12:5 (S1-h11 Calls; 15.3.5): Own<ref/i32>'s owning layer's pointee is stored content, so put may keep v in o.
    [InlineData("mk", "1:51 UnsatisfiedOriginRelation_Kd")] // 1:51: mk's body omits its raw Origin (C1a's); 7:5 went: V by S2-h2 and S2-h13 (a stated raw layer keeps no Loan), FIRST A3b.
    [InlineData("mkClaim", "1:51 UnsatisfiedOriginRelation_Kd")] // As mk, the record at x@raw itself; 7:5 went, FIRST A3b.
    [InlineData("rcStatedS", "1:51 UnsatisfiedOriginRelation_Kd")] // 1:51: mk's body (C1a's); 12:5 went: V by S2-h2 and S2-h13 (a stated raw layer is no borrow and keeps no Loan), FIRST A3b; rc-stated-u's boundary.
    [InlineData("x10", "4:5; 4:5")] // V (S2's X10; 15.6.4): kept by the Origin retention of LentItem(step), not by a raw layer (B1d S3; PLAN open row).
    [InlineData("b1b1", "")] // V from S2-h4 (B1b): m, a Raw.allocate result, is no longer untied; O-60's reach (R4-M183) sent `*m = w` to E until A3a, which removes the exposed holders (S1-h18, S2-h31: a write through m retains nothing). FIRST A3a.
    [InlineData("b1b2", "")] // As b1b1, through mk's raw result. FIRST A3a.
    [InlineData("i15View", "59:5 CallActivationConflict_Kd")] // I at 59:5 (15.6.7): v's Loan Field keeps b's Loan while r lives; 55:5 went at A2 (S2-h3) and must not return.
    [InlineData("i15ViewV", "")] // V (15.6.1): the view and its result are last used before the push; 55:5 and 60:5 went at A2 (S2-h3) and must not return.
    public void ARawLayerStatingNoOriginRetainsNothing(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(RawLayerForms[form])}]");

    // SPEC 5 "Raw pointers and ownership analysis" and 5.2.2 as S1-h18 to h26 revise them (raw C plan A3a; design §3): a raw pointer's
    // value carries no Loan and reaches no holder, and a read, write, Take or borrow through it makes no storage retain anything. Until
    // A3a's commit 2 the raw value carried its parents and the address of its Place (15.6 Addresses), and a write through it reached
    // them, so the FIRST A3a rows kept their base cells (e2 5:5, f2i01 9:5, f7Closure 7:5, e7 11:5, x5 5:5, bodyWriteUsed 9:5). bodywrite
    // and f9twinref are (b′)'s guards (a body-formed pointer names nothing, so nothing is reached through it); rawparamread reads through
    // a raw parameter, which kept E until A3b (Q1 (a)). A3b's rows (design §3.1) moved at A3b's commit 2: rawParamRead, ringPeek,
    // q1Keep, rawFieldDeref and rawPartUse (V or F), and the I guards refPartUse and slotGet must not move. The whole programs (raw
    // C corpus e2, f2-i01, f7-closure, e7 and x5; A3a's and A3b's design probes), their LABEL comment lines left out.
    [Theory]
    [InlineData("e2", "")] // F (S1-h18, the plan's hole): valid, undefined at the write through p. FIRST A3a.
    [InlineData("f2i01", "")] // V (S1-h18): `w@follow@raw` keeps no Loan live. FIRST A3a (base 9:5; 6:5, 10:5 and 10:10 went before A3a's base).
    [InlineData("f7Closure", "")] // F (S1-h18): the capture keeps no Loan. FIRST A3a.
    [InlineData("e7", "")] // F (S1-h23, 5.2.2 anchored): e carries its anchor alone, and put's write reaches nothing. FIRST A3a.
    [InlineData("x5", "")] // V (S2-h13, h15): a value holding only raw pointers carries no Loan. FIRST A3a.
    [InlineData("bodyWrite", "")] // V: x is unused after y = 5. Must stay accepted.
    [InlineData("bodyWriteUsed", "")] // UB by S1-h20 (the write through p retains nothing). FIRST A3a.
    [InlineData("f9TwinRef", "")] // V ((b′)): pp names nothing, so q reads nothing and the write through q reaches nothing. Must stay accepted.
    [InlineData("rawParamRead", "")] // F (S1-h27, Q1 (a)): a value read through a raw parameter carries nothing. FIRST A3b.
    [InlineData("ringPeek", "")] // V (S2-h13: a raw pointer carries no Loan, alone; J1): p carries nothing past `x = 2`. FIRST A3b.
    [InlineData("q1Keep", "")] // F (S1-h27, Q1 (a)): s, read through the raw parameter, carries nothing, so keep stores nothing of E. FIRST A3b.
    [InlineData("rawFieldDeref", "")] // F (S1-h27): e, read through h.p, carries nothing. FIRST A3b (its 10:5, V as rawFieldHeld, went before A3b's base).
    [InlineData("rawFieldHeld", "")] // V (S2-h13, h14): h's raw Field keeps no Loan; its 9:5 and 11:5 went before A3b's base.
    [InlineData("rawPartUse", "")] // V (S2-h13: no Loan as a part of a value): reading t.0 is no use of t. FIRST A3b.
    [InlineData("refPartUse", "4:5")] // I (15.6 Holders): t.1 is a safe reference, so reading it uses t. Must not move.
    [InlineData("slotGet", "13:5")] // I (S1-h27): the dependency the `Loan<T>` Field and get's signature state keeps x's Loan in r. Must not move.
    public void ARawPointerKeepsNoLoan(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(RawPointerForms[form])}]");

    // SPEC 15.6 Holders (raw C plan A3a, design §1.4; M raw-c rulings 23 O1, 60 item 2 and 77): what a call's W writes into a holder (an
    // exclusive Loan of it the call takes: MirBorrows.Calls' Deliver, route 1) carries Φ_N, which a value read from the holder carries
    // on, so a write through a reference read from it reaches E where it names no direct Loan. guard2 and guard3 are I: a callee or a
    // stored handle may write `.Some(s@uniq)` into o where A5 reads no store, and s is used after y = 2; they keep 14:5. A body's own
    // store into an exposed holder carries no Φ_N from A3a (Flow's union went, ruling 77), so noneWrite2 (o is `.None`: a dead arm) and
    // scalarCarry2 (t.1 is `.None`) are valid and accepted (V, FIRST A3a; their records were false errors); noneWriteSome and noneCall
    // stay accepted.
    [Theory]
    [InlineData("noneWrite2", "")]
    [InlineData("noneWriteSome", "")]
    [InlineData("noneCall", "")]
    [InlineData("scalarCarry2", "")]
    [InlineData("guard2", "14:5")]
    [InlineData("guard3", "14:5")]
    public void AHolderACallMayWriteCarriesPhiN(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(RawPointerForms[form])}]");

    // The Work a shape's body adds beside its twin's, both over the raw and chain shapes.
    private long Added(string shape, string twin)
        => Measured(Prelude + RawShapes + ChainShapes + shape).Work - Measured(Prelude + RawShapes + ChainShapes + twin).Work;

    // The chain forms' bodies (sources in the R4 notes' N2 review), each Bad form's valid twin beside it.
    private const string ChainForms = ChainRepl + """
        func getRRROk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            let r = getRRR(h2@raw)
            h = null
            usep(r)
            y = 5
        func getRFRRepl()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            let r = getRFR(h2@ref)
            h = null
            y = 5
            usep(r)
        func getRFROk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            let r = getRFR(h2@ref)
            h = null
            usep(r)
            y = 5
        func fRRRRepl()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            var s: raw/u8 = null
            fRRR(h2@raw, s@raw)
            h = null
            y = 5
            usep(s)
        func fRRROk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            var s: raw/u8 = null
            fRRR(h2@raw, s@raw)
            h = null
            usep(s)
            y = 5
        func unlinkRBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h2: raw/u8 = w@raw@raw/u8
            var h1: raw/(raw/u8) = h2@raw
            unlinkR(h1@raw)
            h2 = null
            y = 5
            let used = h1 == null
        func unlinkROk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h2: raw/u8 = w@raw@raw/u8
            var h1: raw/(raw/u8) = h2@raw
            unlinkR(h1@raw)
            h2 = null
            let used = h1 == null
            y = 5
        func lend3Repl()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            var h3: raw/(raw/(raw/u8)) = h2@raw
            var z: i32 = 0
            var other: raw/u8 = null
            let r = lend3(h3@raw, z@ref)
            h2 = other@raw
            y = 5
            inspect(r)
        func lend3Ok()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            var h3: raw/(raw/(raw/u8)) = h2@raw
            var z: i32 = 0
            var other: raw/u8 = null
            let r = lend3(h3@raw, z@ref)
            h2 = other@raw
            inspect(r)
            y = 5
        func popLateBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = null
            var a: Array<raw/(raw/u8)> = [h@raw]
            h = w@raw@raw/u8
            let x = a.pop()
            h = null
            y = 5
            inspect(x)
        func popLateBadX()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = null
            var a: Array<raw/(raw/u8)> = [h@raw]
            h = w@raw@raw/u8
            let x = a.pop()
            inspect(a)
            h = null
            y = 5
            inspect(x)
        func exchangeTwoBadX()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var x: raw/(raw/u8) = h@raw
            let old = Kimi.Intrinsics.exchange(x@uniq, with: null)
            let seen = x == null
            h = null
            y = 5
            let used = old == null
        func exchangeTwoOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var x: raw/(raw/u8) = h@raw
            let old = Kimi.Intrinsics.exchange(x@uniq, with: null)
            let seen = x == null
            h = null
            let used = old == null
            y = 5
        func swapTwoBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var x: raw/(raw/u8) = h@raw
            var z: raw/(raw/u8) = null
            Kimi.Intrinsics.swap(x@uniq, z@uniq)
            h = null
            y = 5
            let used = z == null
        func swapTwoOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var x: raw/(raw/u8) = h@raw
            var z: raw/(raw/u8) = null
            Kimi.Intrinsics.swap(x@uniq, z@uniq)
            h = null
            let used = z == null
            y = 5
        func viaEBad(sink: raw/(raw/u8))
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            unsafe => *sink = h@raw@raw/u8
            var s = sink
            let r = getRRR(s@raw)
            h = null
            y = 5
            let used = r == null
        func viaEOk(sink: raw/(raw/u8))
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var s = sink
            let r = getRRR(s@raw)
            h = null
            y = 5
            let used = r == null
        """;

    // getRRRRepl: a result two raw layers below the argument, the middle holder replaced after the call (its body ends a statement list).
    private const string ChainRepl = """
        func getRRRRepl()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var h: raw/u8 = w@raw@raw/u8
            var h2: raw/(raw/u8) = h@raw
            let r = getRRR(h2@raw)
            h = null
            y = 5
            usep(r)

        """;

    // N calls of `touch` over a pointer chain of K raw holders h0 -> ... -> h(K-1) -> last (w, which holds a Loan, or h0, a cycle), each
    // call's result used.
    private static string PointerChain(int depth, int calls, string last)
    {
        var text = new StringBuilder("func shape()\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n");
        for (var k = 0; k < depth; k++)
        {
            text.Append($"    var h{k}: raw/u8 = null\n");
        }

        for (var k = 0; k + 1 < depth; k++)
        {
            text.Append($"    h{k} = h{k + 1}@raw@raw/u8\n");
        }

        text.Append($"    h{depth - 1} = {last}@raw@raw/u8\n");
        for (var n = 0; n < calls; n++)
        {
            text.Append($"    _ = touch(h0)\n");
        }

        return text.ToString();
    }

    // M addresses of Loan holders stored where the body does not own them (E), then N vacuous Chain rows (`Raw.allocate`'s `isize` count).
    private static string Escaping(int holders, int calls)
    {
        var text = new StringBuilder("func shape(sink: raw/(raw/u8))\n    var y: i32 = 1\n");
        for (var m = 0; m < holders; m++)
        {
            text.Append($"    var w{m}: ref/i32 = y@ref\n    unsafe => *sink = w{m}@raw@raw/u8\n");
        }

        for (var n = 0; n < calls; n++)
        {
            text.Append($"    let p{n}: raw/u8 = Raw.allocate(1)\n    let used{n} = p{n} == null\n");
        }

        return text.ToString();
    }

    // N Loan holders, each read into a raw holder that otherwise keeps a pointer read from E, then (calls) a call reading each, whose Chain
    // row joins {Φ_E}, element 0, with that holder's Loan, numbered past every holder before it (the N2 landing review 2's probe).
    private static string Sparse(int holders, bool calls)
    {
        var text = new StringBuilder("func shape(sink: raw/(raw/u8), c: i32)\n    var y: i32 = 1\n    var g: raw/u8 = null\n    unsafe => g = *sink\n");
        for (var i = 0; i < holders; i++)
        {
            text.Append($"    var w{i}: ref/i32 = y@ref\n    var k{i}: raw/u8 = g\n    if c == {i} => k{i} = w{i}@raw@raw/u8\n");
            text.Append(calls ? $"    _ = touch(k{i})\n" : string.Empty);
        }

        return text.ToString();
    }

    // A holder that may hold any of M addresses (one per branch) of holders that copy one reference, so the closure's own fan-out is
    // measured (M distinct Loans in the result would cost the checks after it as much under a one-read row), then the tail (a call reading
    // it, or none).
    private static string FanOut(int addresses, string tail)
    {
        var text = new StringBuilder("func shape(c: i32)\n    var y: i32 = 1\n    let first: ref/i32 = y@ref\n    var h: raw/u8 = null\n");
        for (var m = 0; m < addresses; m++)
        {
            text.Append($"    var w{m}: ref/i32 = first\n    if c == {m} => h = w{m}@raw@raw/u8\n");
        }

        return text.Append(tail).ToString();
    }

    // BU's family of a size over a leaf, with a read of D_n's part and of its first leaf.
    private static string TypeDag(string leaf, int size)
    {
        var text = new StringBuilder();
        for (var i = 1; i < size; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct D{i}<T>\n    public var x: D{i + 1}<(T, T)>\n");
        }

        var (path, first) = (string.Concat(Enumerable.Repeat(".x", size - 1)), string.Concat(Enumerable.Repeat(".0", size - 1)));
        return text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct D{size}<T>\n    public var x: T\n")
            .Append(System.Globalization.CultureInfo.InvariantCulture, $"func rd(d: ref/D1<{leaf}>) -> {leaf}\n")
            .Append(System.Globalization.CultureInfo.InvariantCulture, $"    let v = d{path}.x\n    return v{first}\n").ToString();
    }

    // TypeDag's family and read, with `tdr`: p0 borrows D_n's part, and each p_k one of the two parts of p_(k-1)'s referent (design scaling
    // row 8, the TypeDag Reborrow program).
    private static string TypeDagReborrow(string leaf, int size)
    {
        var text = new StringBuilder(TypeDag(leaf, size)).Append(System.Globalization.CultureInfo.InvariantCulture, $"func tdr(c: bool, d: ref/D1<{leaf}>) -> {leaf}\n")
            .Append(System.Globalization.CultureInfo.InvariantCulture, $"    var p0 = d@follow{string.Concat(Enumerable.Repeat(".x", size))}@ref\n");
        for (var k = 1; k <= size - 2; k++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"    var p{k} = p{k - 1}@follow.0@ref\n    if c\n        p{k} = p{k - 1}@follow.1@ref\n");
        }

        return text.Append(System.Globalization.CultureInfo.InvariantCulture, $"    let v = p{size - 2}@follow\n    return v.0\n").ToString();
    }

    // The addresses of N parts of one fixed array h (constant indices: N Places), stored into one holder t, then a store through each of
    // a pointer carrying kk's Loan (which makes the view a Loan-stratum producer, D5).
    private static string PartAddresses(int n)
        => Expand(
            $"func partAddresses()\n    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var h: [{n} of raw/u8] = [null«K:, null»]\n" +
                $"    var t: [{n} of raw/(raw/u8)] = [null«K:, null»]\n«N:    t[{{0}}] = h[{{0}}]@raw\n»«N:    unsafe => *(t[{{0}}]) = spare\n»",
            n,
            n - 1);

    // The rows' records, "id: subject" with the code where it is no Loan conflict, in order.
    private static string OwnStepExpected(string id, string expected)
        => expected.Length == 0 ? string.Empty : string.Join(" | ", expected.Split('|').Select(x => $"{id}: {x}").Order(StringComparer.Ordinal));

    // A5's Loan conflicts and located Unsupported_Kd of a function `id` over LentShapes and EnclosingShapes, in order.
    private static string OwnStepProblems(string id, string lines)
    {
        var c = MirBuildTest.Compile(LentShapes + EnclosingShapes + $"func {id}(fresh: raw/u8)\n" + string.Concat(lines.Split('|').Select(static x => "    " + x + "\n")));
        return string.Join(" | ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]).Order(StringComparer.Ordinal));
    }

    // A5's Loan conflicts, Origin refutations, located Unsupported_Kd and depth limits of a function `id` of `parameters` over P1Callees,
    // in order.
    private static string P1Problems(string id, string parameters, string lines)
    {
        var c = MirBuildTest.Compile(Prelude + P1Callees + $"func {id}({parameters})\n" + string.Concat(lines.Split('|').Select(static x => "    " + x + "\n")));
        return string.Join(" | ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.UnsatisfiedOriginRelation_Kd, DiagnosticCode.Unsupported_Kd, DiagnosticCode.OwnershipDepthLimit_Kd]).Order(StringComparer.Ordinal));
    }

    // P1's rows' bodies (AStoreWritesUnownedStorageOnlyPastWhatNoSharedLayerReaches): y's address h (P1Addr); beside it y2 (P1SiblingRaw);
    // h behind g in t's raw part beside y2's Loan in t's Array part (P1Sibling); a cell stating its slot, with a's Loan (P1Cell); and one
    // whose slot addresses t.1 beside h in t.0 (P1Sub).
    private const string P1Addr = "var z: i32 = 2|var y: i32 = 1|var x: ref/i32 = y@ref|var h: raw/(ref/i32) = x@raw";
    private const string P1SiblingRaw = "var z: i32 = 2|var y: i32 = 1|var y2: i32 = 5|var x: ref/i32 = y@ref|var h: raw/(ref/i32) = x@raw";
    private const string P1Sibling = P1SiblingRaw + "|var g: raw/(raw/(ref/i32)) = h@raw|var a: Array<ref/i32> = [y2@ref]|var t = (g, a@move)";
    private const string P1Cell = "var a: i32 = 1|" + P1Addr;
    private const string P1Sub = "var a: i32 = 1|" + P1SiblingRaw + "|var x2: ref/i32 = y2@ref|var t = (h, x2)|var c = P1Cell<ref/i32>.init(a@ref, t.1@raw)";

    // p1dProbe's NEST(40), the DepthLimit rows' Nested("0", 40) and NestedType("i32", 40).
    private const string P1Nest = "((((((((((((((((((((((((((((((((((((((((0, 0), 1), 2), 3), 4), 5), 6), 7), 8), 9), 10), 11), 12), 13), 14), 15), 16), 17), 18), 19), 20), 21), 22), 23), 24), 25), 26), 27), 28), 29), 30), 31), 32), 33), 34), 35), 36), 37), 38), 39)";
    private const string P1NestType = "((((((((((((((((((((((((((((((((((((((((i32, i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32)";

    // P1's callees (p1-labels.md Revision 1, Revision 2 and the reviewers' twins): stores of v through a part or the whole, a cell whose
    // slot is a Field's raw layer stating `self` (Stated: the declared step reaches its pointee), and a store through a Deep holder's
    // sibling (p1St2).
    private const string P1Callees = """
        func p1PutArr(p: uniq/(Array<ref/i32 during o>), v: ref/i32 during o) => ()
        func p1PutArrT(p: uniq/((raw/(ref/i32 during o), Array<ref/i32 during o>)), v: ref/i32 during o) => ()
        func p1PutArrT2(p: uniq/((raw/(raw/(ref/i32 during o)), Array<ref/i32 during o>)), v: ref/i32 during o) => ()
        func p1PutRR(p: uniq/(raw/(raw/(ref/i32 during o))), v: ref/i32 during o) => ()
        func p1Put(p: uniq/(raw/(ref/i32 during o)), v: ref/i32 during o) => ()
        func p1Put7(a: uniq/(Array<uniq/(raw/(ref/i32 during o)) during q>), v: ref/i32 during o) => ()
        func p1PutA(a: uniq/(Array<raw/(ref/i32 during o)>), v: ref/i32 during o) => ()
        func p1PutAr(a: ref/(Array<raw/(ref/i32 during o)>), v: ref/i32 during o) => ()
        func p1PutR2(p: uniq/(ref/i32 during o), v: ref/i32 during o) => ()
        struct P1Cell<T> {o}
            internal var slot: raw/T during self
            internal let keep: Loan<ref/i32 during o>
            public init(k: ref/i32 during o, s: raw/T)
                self.keep = Loan.init(k)
                unsafe => self.slot = s@(raw/T during self)
            public func put(self: uniq/Self, v: ref/i32 during o) => ()

        """ + "func p1St2(t: uniq/((uniq/(Array<uniq/(raw/(ref/i32 during o)) during q>) during b, uniq/((uniq/i32 during k, " + P1NestType +
        ")) during c)) during e) => ()\n";

    // The raw C corpus's i15-view twins' Buffer, BufferView and makeBuffer (lines 1-51).
    private const string I15Buffer = """
        public struct Buffer<T>
            internal var data: raw/T during self
            internal var length: isize
            let capacity: isize

            public init(capacity: isize)
                self.data = null
                self.length = 0
                self.capacity = capacity

            public func push(self: uniq/Self, value: T)
                require self.length < self.capacity else => $abort("Buffer is full")
                unsafe => Raw.initialize(self.data + self.length, value@move)
                self.length += 1

            public func get(self: ref/Self, index: isize) -> ref/T
                require 0 <= index and index < self.length else => $abort("Index out of range")
                unsafe => return self.data[index]@ref

            public func items(self: ref/Self) -> Slice<T>
                unsafe => return Raw.slice(self.data, self.length)

            public func view(self: ref/Self) -> BufferView<T>
                return BufferView<T>.init(self)

            drop
                let data = self.data
                while self.length > 0
                    self.length -= 1
                    unsafe => _ = data[self.length]@move
                unsafe => Raw.release(data)

        public struct BufferView<T> {source}
            let loan: Loan<ref/Buffer<T> during source>
            let data: raw/T
            let length: isize

            internal init(buffer: ref/Buffer<T> during source)
                self.data = buffer.data
                self.length = buffer.length
                self.loan = Loan.init(buffer)

            public func get(self: ref/Self, index: isize) -> ref/T during self.source
                require 0 <= index and index < self.length else => $abort("Index out of range")
                unsafe => return self.data[index]@ref

        func makeBuffer<T>(capacity: isize) -> Buffer<T>
            var b = Buffer<T>.init(capacity: capacity)
            let handle = b@raw
            unsafe => (*handle).data = Raw.allocate<T>(capacity)
            return b@move

        """;

    // G1301 C's whole programs (ALayerReadThroughACallsResultCarriesNoRawLoan), each after LentShapes and pickR: a read with no
    // closed lent position whose step runs name no owner, in a view with a borrow of a layer's or enclosing Place.
    private static readonly Dictionary<string, string> UnplacedReads = new()
    {
        ["cy1"] = """
            func cy1(c: bool)
                let b = Packet.init()
                let d = Packet.init()
                var r = b.pair@ref
                var s = d.pair@ref
                while c
                    let t = r
                    r = s
                    s = t
                let x = r@follow.0
                usep(x)
            """,
        ["cy1b"] = """
            func cy1b(c: bool)
                let b = Packet.init()
                let d = Packet.init()
                var r = b.pair@ref
                var s = d.pair@ref
                while c
                    let t = r
                    r = s
                    s = t
                let x = r@follow.0
                let m = b@move
                usep(x)
            """,
        ["cy1bv"] = """
            struct Hold
                internal var p: Packet
                internal var plain: (raw/u8, i32)
                public init()
                    self.p = Packet.init()
                    self.plain = (null, 1)
            func cy1bv(c: bool, fresh: raw/u8)
                var b = Hold.init()
                let d = Hold.init()
                var r = b.p.pair@ref
                var s = d.p.pair@ref
                while c
                    let t = r
                    r = s
                    s = t
                let x = r@follow.0
                b.plain = (fresh, 2)
                usep(x)
            """,
        ["cyp"] = """
            struct NodeP
                internal var pair: (raw/u8 during self, i32)
                internal var next: obj/NodeP
            func cyp(c: bool, h: obj/NodeP, k: obj/NodeP)
                var p = h@follow@ref
                var q = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = p@follow.next@follow@ref
                let w = p@follow.pair@ref
                let x = w@follow.0
                let m = h@move
                usep(x)
            """,
        ["cypv"] = """
            struct NodeP
                internal var pair: (raw/u8 during self, i32)
                internal var next: obj/NodeP
            func cypv(c: bool, h: obj/NodeP, k: obj/NodeP)
                var p = h@follow@ref
                var q = k@follow@ref
                while c
                    p = q@follow.next@follow@ref
                    q = p@follow.next@follow@ref
                let w = p@follow.pair@ref
                let x = w@follow.0
                usep(x)
                let m = h@move
            """,
        ["lim1"] = """
            func lim1(c: bool)
                let b = Packet.init()
                let x0 = (b.pair@ref, 1)
                var x1 = x0
                if c
                    x1 = x0
                var x2 = x1
                if c
                    x2 = x1
                let y = x2.0@follow.0
                usep(y)
            """,
        ["epr"] = """
            func epr(c: bool, r: ref/(raw/u8, i32))
                let b = Packet.init()
                var q = r@follow@ref
                if c
                    q = b.pair@ref
                let x = q@follow.0
                let m = b@move
                usep(x)
            """,
        ["tw3j"] = """
            func tw3j(fresh: raw/u8, c: bool)
                let b = Packet.init()
                let d = Packet.init()
                var r = b.pair@ref
                if c
                    r = d.pair@ref
                let x = r@follow.0
                let m = b@move
                usep(x)
            """,
        ["prsj"] = """
            func prsj(fresh: raw/u8, c: bool)
                let o = Outer.init()
                let o2 = Outer.init()
                let r = o@ref
                let s = o2@ref
                var p = s@follow.inner.pair@raw
                if c
                    p = r@follow.inner.pair@raw
                unsafe
                    let x = (*p).0
                    let m = o2@move
                    usep(x)
            """,
        ["e1c"] = """
            func e1c(r: ref/Packet)
                let b = Packet.init()
                var q = r@follow.pair@ref
                q = b.pair@ref
                let x = q@follow.0
                let m = b@move
                usep(x)
            """,
        ["e1d"] = """
            func e1d(r: ref/Packet, c: bool)
                let b = Packet.init()
                var q = b.pair@ref
                if c
                    q = r@follow.pair@ref
                let x = q@follow.0
                let m = b@move
                usep(x)
            """,
        ["e1p"] = """
            func e1p(c: bool, r: ref/(raw/u8, i32))
                let b = Packet.init()
                var q = r
                if c
                    q = b.pair@ref
                let x = q@follow.0
                let m = b@move
                usep(x)
            """,
        ["e1pv"] = """
            struct Hold
                internal var p: Packet
                internal var plain: (raw/u8, i32)
                public init()
                    self.p = Packet.init()
                    self.plain = (null, 1)
            func e1pv(c: bool, r: ref/(raw/u8, i32))
                let hh = Hold.init()
                var q = r
                if c
                    q = hh.plain@ref
                let x = q@follow.0
                let m = hh@move
                usep(x)
            """,
        ["pxp"] = """
            func pickP(r: ref/Packet) -> ref/(raw/u8 during r, i32) during r => r@follow.pair@ref
            func pxp(r: uniq/Packet)
                let b = Packet.init()
                let z = b.pair@ref
                let q = pickP(r@follow@ref)
                let x = q@follow.0
                r@follow = Packet.init()
                usep(x)
            """,
        ["nbkt"] = """
            struct PK<T>
                internal var pair: (raw/u8 during self, i32)
                internal var k: T
                public init(k: T)
                    self.pair = (null, 0)
                    self.k = k@move
            func pickPK<T>(r: ref/PK<T>) -> ref/(raw/u8 during r, i32) during r => r@follow.pair@ref
            func nbkt()
                var k: i32 = 1
                let s = PK.init(k@ref)
                let z = s.pair@ref
                let q = pickPK(s@ref)
                let x = q@follow.0
                k = 2
                usep(x)
            """,
        ["lpx"] = """
            func lpx(c: bool)
                var d = Packet.init()
                var x: raw/u8 = null
                while c
                    usep(x)
                    let q = pickR(d.pair@ref)
                    x = q@follow.0
                    d = Packet.init()
            """,
        ["nl"] = """
            func nl(r: ref/Packet)
                let z = r@follow.pair@ref
                let q = pickR(r@follow.pair@ref)
                let x = q@follow.0
                usep(x)
            """,
        ["rcall"] = """
            func takeU(p: uniq/Packet) => ()
            func rcall(fresh: raw/u8)
                var b = Packet.init()
                let q = pickR(b.pair@ref)
                let x = q@follow.0
                takeU(b@uniq)
                usep(x)
            """,
        ["lpr"] = """
            func lpr(c: bool)
                var d = Packet.init()
                var q = pickR(d.pair@ref)
                while c
                    let x = q@follow.0
                    d = Packet.init()
                    usep(x)
                    q = pickR(d.pair@ref)
            """,
        ["ist"] = """
            func ist(fresh: raw/u8)
                let b = Packet.init()
                let q = pickR(b.pair@ref)
                let x = q@follow.0
                let h = (x, 1)
                let m = b@move
                usep(h.0)
            """,
        ["vst"] = """
            func vst(fresh: raw/u8)
                let b = Packet.init()
                let q = pickR(b.pair@ref)
                let x = q@follow.0
                let h = (x, 1)
                usep(h.0)
                let m = b@move
            """,
        ["rbc3v"] = """
            func rbc3v(fresh: raw/u8)
                let b = Packet.init()
                let r: ref/(raw/u8, i32) = b.pair@ref
                let r2: ref/(raw/u8, i32) = r@follow@ref
                let q = pickR(r2@follow@ref)
                let x = q@follow.0
                usep(x)
                let m = b@move
            """,
        ["vws"] = """
            func vws(fresh: raw/u8)
                var b = Packet.init()
                let q = pickR(b.pair@ref)
                let x = q@follow.0
                b.data = fresh
                usep(x)
            """,
    };

    // B1d's twins (design-b1d §3; raw C corpus v2, x10, i5-v, b1b1, b1b2, i15-view and i15-view-v), their LABEL comment lines left out.
    private static readonly Dictionary<string, string> RawLayerForms = new()
    {
        ["v1"] = """
            func g()
                var zs: Array<raw/u64> = [Raw.allocate<u64>(1)]
                for z in zs@uniq
                    z@follow = Raw.allocate<u64>(1)

            public func main() => g()
            """,
        ["v2"] = """
            func g()
                let c = func [] () -> ()
                    var zs: Array<raw/u64> = [Raw.allocate<u64>(1)]
                    for z in zs@uniq
                        z@follow = Raw.allocate<u64>(1)
                c()

            g()
            """,
        ["v3"] = """
            struct Bare
                public var arr: [2 of raw/u8]
                public init() => self.arr = [null, null]

            func g()
                var b = Bare.init()
                for z in b.arr@uniq
                    z@follow = null
                let first = b.arr[0]

            public func main() => g()
            """,
        ["v4"] = """
            func usep(p: raw/u64) => ()

            func g()
                var zs: Array<raw/u64> = [Raw.allocate<u64>(1)]
                for z in zs@uniq
                    z@follow = Raw.allocate<u64>(1)
                usep(zs[0])
                zs[0] = null

            public func main() => g()
            """,
        ["v5"] = """
            func usep(p: raw/u64) => ()

            func g()
                var zs: Array<raw/u64> = [null]
                var it = zs.iterateUniq()
                let o = it.next()
                usep(zs[0])

            public func main() => g()
            """,
        ["v7"] = """
            func g()
                var zs: Array<raw/(ref/i32)> = [null]
                for z in zs@uniq
                    z@follow = null

            public func main() => g()
            """,
        ["v8"] = """
            func usep(p: raw/u64) => ()

            func f(p: uniq/Array<raw/u64>)
                for z in p@follow@uniq
                    z@follow = null
                usep(p@follow[0])

            public func main() => ()
            """,
        ["v9"] = """
            struct Bare
                public var arr: [2 of raw/u8]
                public init() => self.arr = [null, null]

            func g()
                var b = Bare.init()
                let r = b@uniq
                for z in r@follow.arr@uniq
                    z@follow = null
                let first = b.arr[0]

            public func main() => g()
            """,
        ["v10"] = """
            func step<E>(it: uniq/ArrayUniqIterator<E>) => ()

            func g()
                var zs: Array<raw/(ref/i32)> = [null]
                var it = zs.iterateUniq()
                step(it@uniq)

            public func main() => g()
            """,
        ["v11"] = """
            func g()
                var zs: Array<raw/u64> = [null]
                var it = zs.iterateUniq()
                for z in Kimi.Iteration.borrowing(it@uniq)
                    z@follow = null

            public func main() => g()
            """,
        ["adv4"] = """
            func take(src: uniq/(raw/u8), dst: uniq/(raw/u8)) => ()
            func usep(p: raw/u8) => ()

            func f(y: uniq/i32)
                let w = y@follow@ref
                var a: raw/u8 = w@raw@raw/u8
                var b: raw/u8 = null
                take(a@uniq, b@uniq)
                y@follow = 5
                usep(b)

            public func main() => ()
            """,
        ["adv4D2"] = """
            func take2(src: uniq/(uniq/(raw/u8) during s), dst: uniq/(raw/u8)) => ()
            func usep(p: raw/u8) => ()

            func f(y: uniq/i32)
                let w = y@follow@ref
                var a: raw/u8 = w@raw@raw/u8
                var s = a@uniq
                var b: raw/u8 = null
                take2(s@uniq, b@uniq)
                y@follow = 5
                usep(b)

            public func main() => ()
            """,
        ["rcRawRef"] = """
            func get(p: raw/(ref/i32 during a), out: uniq/(ref/i32 during a)) => ()
            func inspect<T>(value: T) => ()

            func rawRef()
                var z: i32 = 1
                var w: i32 = 0
                var q: ref/i32 = z@ref
                var r2: ref/i32 = w@ref
                get(q@raw, r2@uniq)
                z = 5
                inspect(r2)

            public func main() => rawRef()
            """,
        ["rcRawFit"] = """
            func store(slot: uniq/((raw/u8, i32)), value: ref/i32) => ()
            func inspect<T>(value: T) => ()

            func f()
                var y: i32 = 1
                var s: (raw/u8, i32) = (null, 0)
                store(s@uniq, y@ref)
                y = 2
                inspect(s)

            public func main() => f()
            """,
        ["rcAll1"] = """
            func stS(t: uniq/((raw/(ref/i64 during c), uniq/(ref/i32 during a) during o)), v: ref/i32 during a) => ()
            func inspect<T>(value: T) => ()

            func allFallback()
                var y: i32 = 2
                var z: i32 = 1
                var q: i64 = 3
                var r: ref/i32 = z@ref
                var c2: ref/i64 = q@ref
                var t: (raw/(ref/i64), uniq/(ref/i32)) = (c2@raw, r@uniq)
                stS(t@uniq, y@ref)
                y = 5
                inspect(c2)

            public func main() => allFallback()
            """,
        ["rcStatedU"] = """
            func mk(x: ref/u8 during a) -> raw/u8 during a => x@raw@raw/u8
            func take(src: uniq/(raw/u8 during a), dst: uniq/(raw/u8), anchor: ref/u8 during a) => ()
            func usep(p: raw/u8) => ()

            func f()
                var y: u8 = 1
                var z: u8 = 0
                var p = mk(x: y@ref)
                var b: raw/u8 = null
                take(p@uniq, b@uniq, z@ref)
                y = 2
                usep(b)

            public func main() => f()
            """,
        ["i5V"] = """
            func inspect<T>(value: T) => ()

            func i05()
                var x: i32 = 0
                var y: i32 = 1
                var zs: Array<ref/i32> = [x@ref]
                for z in zs@uniq
                    z@follow = y@ref
                inspect(zs[0])
                y = 3

            i05()
            """,
        ["i2Raw"] = """
            func g()
                var zs: Array<raw/u64> = [null]
                var it = zs.iterateUniq()
                zs.append(null)
                let o = it.next()

            public func main() => g()
            """,
        ["i12"] = """
            public struct Buffer<T>
                internal let data: raw/T during self
                internal var length: isize
                let capacity: isize

                public init(capacity: isize)
                    unsafe => self.data = Raw.allocate<T>(capacity)@(raw/T during self)
                    self.length = 0
                    self.capacity = capacity

                public func push(self: uniq/Self, value: T)
                    require self.length < self.capacity else => $abort("Buffer is full")
                    unsafe => Raw.initialize(self.data + self.length, value@move)
                    self.length += 1

                public func get(self: ref/Self, index: isize) -> ref/T
                    require 0 <= index and index < self.length else => $abort("Index out of range")
                    unsafe => return self.data[index]@ref

                drop
                    let data = self.data
                    while self.length > 0
                        self.length -= 1
                        unsafe => _ = data[self.length]@move
                    unsafe => Raw.release(data)

            func inspect<T>(r: ref/T) => ()

            func example()
                var x: i32 = 1
                var b = Buffer<ref/i32>.init(capacity: 1)
                b.push(x@ref)
                x = 2
                let item = b.get(index: 0)
                inspect(item)

            public func main() => example()
            """,
        ["adv1"] = """
            func stash(anchor: ref/i32, target: uniq/(raw/u8, ref/i32 during anchor)) => ()
            func usep<T>(t: ref/T) => ()

            func g()
                var y: i32 = 1
                var z: i32 = 0
                var t: (raw/u8, ref/i32) = (null, z@ref)
                stash(y@ref, t@uniq)
                y = 2
                usep(t@ref)

            public func main() => g()
            """,
        ["adv2"] = """
            func store(slot: uniq/(raw/u8), value: raw/u8) => ()
            func usep(p: raw/u8) => ()

            func f(y: uniq/i32)
                let w = y@follow@ref
                var s: raw/u8 = null
                store(s@uniq, w@raw@raw/u8)
                y@follow = 5
                usep(s)

            public func main() => ()
            """,
        ["rcLent"] = """
            func get(h: (raw/u8, i32), r: ref/(raw/u8) during a) -> ref/(raw/u8) during a => r
            func inspect<T>(value: T) => ()

            func f(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                let res = get((w@raw@raw/u8, 0), cell@ref)
                y@follow = 5
                inspect(res)

            public func main() => ()
            """,
        ["rcLentI"] = """
            func get(h: (raw/u8, i32), r: uniq/(raw/u8) during a) -> uniq/(raw/u8) during a
                r@follow = h.0
                return r
            func inspect<T>(value: T) => ()

            func f(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                let res = get((w@raw@raw/u8, 0), cell@uniq)
                y@follow = 5
                inspect(res)

            public func main() => ()
            """,
        ["adv3"] = """
            struct Own<T>
                var data: raw/T during self
                public init() => self.data = null

            func put<T>(o: uniq/Own<T>, v: T) => ()
            func usep<T>(o: ref/T) => ()

            func g()
                var y: i32 = 1
                var o = Own<ref/i32>.init()
                put(o@uniq, y@ref)
                y = 2
                usep(o@ref)

            public func main() => g()
            """,
        ["mk"] = """
            func mk(x: ref/u8 during a) -> raw/u8 during a => x@raw@raw/u8
            func usep(p: raw/u8) => ()

            func f()
                var y: u8 = 1
                let p = mk(x: y@ref)
                y = 2
                usep(p)

            public func main() => f()
            """,
        ["mkClaim"] = """
            func mk(x: ref/u8 during a) -> raw/u8 during a => x@raw@(raw/u8 during a)
            func usep(p: raw/u8) => ()

            func f()
                var y: u8 = 1
                let p = mk(x: y@ref)
                y = 2
                usep(p)

            public func main() => f()
            """,
        ["rcStatedS"] = """
            func mk(x: ref/u8 during a) -> raw/u8 during a => x@raw@raw/u8
            func take(src: uniq/(raw/u8 during a), dst: uniq/(raw/u8 during a), anchor: ref/u8 during a) => ()
            func usep(p: raw/u8) => ()

            func f()
                var y: u8 = 1
                var z: u8 = 0
                var w: u8 = 3
                var p = mk(x: y@ref)
                var b = mk(x: w@ref)
                take(p@uniq, b@uniq, z@ref)
                y = 2
                usep(b)

            public func main() => f()
            """,
        ["x10"] = """
            func count<S>(items: S) -> i32
                S is Iterable
                var n: i32 = 0
                for _ in items
                    n += 1
                return n
            public func main() => ()
            """,
        ["b1b1"] = """
            func f(y: uniq/i32)
                let w = y@follow@ref
                let m = Raw.allocate<ref/i32>(1)
                unsafe => *m = w
                y@follow = 5
                unsafe => Raw.release(m)

            public func main() => ()
            """,
        ["b1b2"] = """
            func mk<T>() -> raw/T => Raw.allocate<T>(1)

            func f(y: uniq/i32)
                let w = y@follow@ref
                let m = mk<ref/i32>()
                unsafe => *m = w
                y@follow = 5
                unsafe => Raw.release(m)

            public func main() => ()
            """,
        ["i15View"] = I15Buffer + """
            func inspect<T>(value: T) => ()

            func g()
                var b = makeBuffer<i32>(capacity: 2)
                b.push(1)
                let v = b.view()
                let r = v.get(index: 0)
                b.push(2)
                inspect(r)
            public func main() => ()
            """,
        ["i15ViewV"] = I15Buffer + """
            func inspect<T>(value: T) => ()

            func g()
                var b = makeBuffer<i32>(capacity: 2)
                b.push(1)
                let v = b.view()
                let r = v.get(index: 0)
                inspect(r)
                b.push(2)
            public func main() => ()
            """,
    };

    // A3a's rows (design §3; raw C corpus e2, f2-i01, f7-closure, e7, x5; probes bodywrite, bodywriteused, f9twinref, rawparamread,
    // nonewrite2, nonewritesome, nonecall, scalarcarry2, guard2 and guard3), their LABEL comment lines left out.
    private static readonly Dictionary<string, string> RawPointerForms = new()
    {
        ["e2"] = """
            func g()
                var y: i32 = 1
                let r = y@uniq
                let p = r@follow@raw
                y = 5
                unsafe => *p = 7

            g()
            """,
        ["f2i01"] = """
            func usep<T>(p: raw/T) => ()

            func i01()
                var y: i32 = 1
                let w = y@ref
                var zs: Array<raw/i32> = [null]
                for z in zs@uniq
                    z@follow = w@follow@raw
                y = 5
                usep(zs[0])
            public func main() => ()
            """,
        ["f7Closure"] = """
            func f7()
                var y: i32 = 1
                let r = y@uniq
                let p = r@follow@raw
                let peek = func [p] () -> i32
                    unsafe => return *p
                y = 5
                _ = peek()

            f7()
            """,
        ["e7"] = """
            func put(slot: uniq/(ref/i32 during q), value: ref/i32 during q) => slot@follow = value

            func anchored()
                var z: i32 = 0
                var y: i32 = 1
                var x: [2 of ref/i32] = [z@ref, z@ref]
                let p = x@raw@raw/(ref/i32)
                unsafe
                    let e = (*p)@uniq
                    put(e, y@ref)
                y = 5
                inspect(x)
            func inspect<T>(value: T) => ()
            public func main() => ()
            """,
        ["x5"] = """
            func untracked()
                var y: i32 = 1
                let r = y@ref
                let t: (raw/i32, i32) = (r@follow@raw, 2)
                y = 5
                inspect(t)
            func inspect<T>(value: T) => ()
            public func main() => ()
            """,
        ["bodyWrite"] = """
            func inspect<T>(value: T) => ()

            func bodyWrite()
                var z: i32 = 0
                var y: i32 = 1
                var x: ref/i32 = z@ref
                let p = x@raw
                unsafe => *p = y@ref
                y = 5
            public func main() => ()
            """,
        ["bodyWriteUsed"] = """
            func inspect<T>(value: T) => ()

            func bodyWriteUsed()
                var z: i32 = 0
                var y: i32 = 1
                var x: ref/i32 = z@ref
                let p = x@raw
                unsafe => *p = y@ref
                y = 5
                inspect(x)
            public func main() => ()
            """,
        ["f9TwinRef"] = """
            func bodyF9Ref()
                var z: i32 = 0
                var y: i32 = 1
                var s: ref/i32 = z@ref
                var x: uniq/(ref/i32) = s@uniq
                let pp = x@raw
                unsafe
                    let q = *pp
                    q@follow = y@ref
                y = 2
            public func main() => ()
            """,
        ["rawParamRead"] = """
            func rawParamRead(p: raw/(uniq/i32 during a))
                var y: i32 = 1
                let m: raw/(uniq/(ref/i32)) = p@raw/(uniq/(ref/i32))
                var z: i32 = 0
                var s: ref/i32 = z@ref
                unsafe
                    let q = *m
                    q@follow = y@ref
                y = 5
            public func main() => ()
            """,
        ["ringPeek"] = """
            struct Ring {o}
                let loan: Loan<ref/i32 during o>
                public let data: raw/i32 during o
                public init(target: ref/i32 during o)
                    self.loan = Loan.init(target)
                    self.data = target@follow@raw
            func peek()
                var x: i32 = 1
                let ring = Ring.init(target: x@ref)
                let p = ring.data
                x = 2
                inspect(p)
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["q1Keep"] = """
            func keep(slot: uniq/(ref/i32 during a), v: ref/i32 during a)
                slot@follow = v
            func q1(p: raw/(uniq/i32 during a))
                var y: i32 = 1
                let m: raw/(uniq/(ref/i32)) = p@raw/(uniq/(ref/i32))
                unsafe
                    let s = *m
                    keep(s, y@ref)
                y = 2
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["rawFieldDeref"] = """
            struct HL {a}
                public var r: ref/(ref/i32 during a) during a
                public var p: raw/(ref/i32 during a)
                public init(r: ref/(ref/i32 during a) during a)
                    self.r = r
                    self.p = null
            func rawFieldDeref()
                var y: i32 = 1
                var z: i32 = 2
                let s: ref/i32 = y@ref
                let h = HL.init(s@ref)
                var e: ref/i32 = z@ref
                unsafe => e = *h.p
                y = 5
                inspect(e)
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["rawFieldHeld"] = """
            struct HL {a}
                public var r: ref/(ref/i32 during a) during a
                public var p: raw/(ref/i32 during a)
                public init(r: ref/(ref/i32 during a) during a)
                    self.r = r
                    self.p = null
            func rawFieldDeref()
                var y: i32 = 1
                let s: ref/i32 = y@ref
                let h = HL.init(s@ref)
                y = 5
            public func main() => ()
            """,
        ["rawPartUse"] = """
            func f()
                var y: i32 = 1
                let t: (raw/i32, ref/i32) = (null, y@ref)
                y = 2
                inspect(t.0)
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["refPartUse"] = """
            func f()
                var y: i32 = 1
                let t: (raw/i32, ref/i32) = (null, y@ref)
                y = 2
                inspect(t.1)
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["slotGet"] = """
            struct Slot {a}
                let loan: Loan<ref/i32 during a>
                let p: raw/i32
                public init(target: ref/i32 during a)
                    self.loan = Loan.init(target)
                    self.p = target@follow@raw
                public func get(self: ref/Self) -> ref/i32 during a
                    unsafe => return (*self.p)@ref
            func slotGet()
                var x: i32 = 1
                let s = Slot.init(target: x@ref)
                let r = s.get()
                x = 2
                inspect(r)
            public func main() => ()
            func inspect<T>(value: T) => ()
            """,
        ["noneWrite2"] = """
            func noneWrite()
                var y: i32 = 1
                var o: Option<uniq/(ref/i32)> = .None
                match o@uniq
                    .Some(let r) => r@follow@follow = y@ref
                    .None => ()
                y = 2
            public func main() => ()
            """,
        ["noneWriteSome"] = """
            func noneWriteSome(c: bool)
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = z@ref
                var o: Option<uniq/(ref/i32)> = .None
                if c
                    o = .Some(s@uniq)
                match o@uniq
                    .Some(let r) => r@follow@follow = y@ref
                    .None => ()
                y = 2
            public func main() => ()
            """,
        ["noneCall"] = """
            func put(t: uniq/(ref/i32 during a), v: ref/i32 during a) => ()

            func noneCall()
                var y: i32 = 1
                var o: Option<uniq/(ref/i32)> = .None
                match o@uniq
                    .Some(let r) => put(r@follow, y@ref)
                    .None => ()
                y = 2
            public func main() => ()
            """,
        ["scalarCarry2"] = """
            func touch(x: uniq/i32) => ()

            func scalarCarry()
                var y: i32 = 1
                var x: i32 = 0
                touch(x@uniq)
                var t: (i32, Option<uniq/(ref/i32)>) = (x, .None)
                match t.1@move
                    .Some(let r) => r@follow = y@ref
                    .None => ()
                y = 2
            public func main() => ()
            """,
        ["guard2"] = """
            func keepO(slot: uniq/(Option<uniq/(ref/i32 during a) during a>)) => ()
            func fill(v: uniq/(ref/i32 during a)) => ()

            func guard2()
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = z@ref
                var o: Option<uniq/(ref/i32)> = .None
                keepO(o@uniq)
                fill(s@uniq)
                match o@uniq
                    .Some(let r) => r@follow@follow = y@ref
                    .None => ()
                y = 2
                let t = s
            public func main() => ()
            """,
        ["guard3"] = """
            func setSome(h: uniq/(Option<uniq/(ref/i32 during a) during a>) during b, v: uniq/(ref/i32 during a) during a)
                h@follow = .Some(v)

            func guard()
                var y: i32 = 1
                var z: i32 = 0
                var s: ref/i32 = z@ref
                var o: Option<uniq/(ref/i32)> = .None
                var h = o@uniq
                setSome(h, s@uniq)
                match o@uniq
                    .Some(let r) => r@follow@follow = y@ref
                    .None => ()
                y = 2
                let t = s
            public func main() => ()
            """,
    };
}
