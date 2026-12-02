// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>The pun rule's former forms (PLAN G667b; SPEC 15.6 Holders, 15.6.4, 5.2, 5.5): raw C A4 deletes the rule (S2-h17-h19), so a
/// scalar written over a Place that holds a raw pointer adds no reach, and each form keeps only the records other rules give.</summary>
public sealed partial class MirBorrowsTest
{
    private const string PunForms = """
        func heap() -> raw/u8 during static
            unsafe => return Raw.allocate<u8>(8)@(raw/u8 during static)
        func stash(slot: raw/(raw/u8), value: raw/u8) => ()
        func punAt(p: raw/usize, v: usize)
            unsafe => *p = v
        func punPast(pp: raw/(raw/usize), v: usize)
            unsafe => *(*pp) = v
        func conv(slot: raw/(raw/u8), v: ref/(raw/usize))
            unsafe => *slot = v@follow@raw/u8
        func putq(target: uniq/(raw/u8) during a, q: raw/u8 during a) => ()
        func keepPair(t: uniq/(u64, raw/(raw/u8)), value: raw/u8) => ()
        func usep<T>(p: raw/T) => ()
        func setTag(p: raw/u32, v: u32)
            unsafe => *p = v
        #Layout("C")
        struct NodeC
            public var tag: u32
            public var next: raw/(raw/u8)
            public init()
                self.tag = 0
                self.next = null
        #Layout("C")
        struct NodeD
            public var next: raw/(raw/u8)
            public var tag: u32
            public init()
                self.next = null
                self.tag = 0
        enum ZE
            Has([0 of raw/(raw/u8)])
            Nil
        struct NodeK
            public var tag: u32
            public var next: raw/(raw/u8)
            public init()
                self.tag = 0
                self.next = null
        struct WrapT<T>
            public var value: T
            public init(value: T)
                self.value = value@move
        func mutateAt<U>(x: uniq/U) => ()
        func lookAt<U>(x: ref/U) => ()
        enum PunE
            Ptr(raw/(raw/u8))
            Num(u64)
        struct OBoxP
            public var v: u64
            public init(v: u64) => self.v = v
        #Layout("C")
        struct NodeO
            public var link: Option<obj/OBoxP>
            public var next: raw/(raw/u8)
            public init()
                self.link = .Some(OBoxP.init(v: 0)@obj)
                self.next = null
        struct NodeKO
            public var link: Option<obj/OBoxP>
            public var next: raw/(raw/u8)
            public init()
                self.link = .Some(OBoxP.init(v: 0)@obj)
                self.next = null
        #Layout("C")
        struct NodeOO
            public var link: Option<Option<obj/OBoxP>>
            public var next: raw/(raw/u8)
            public init()
                self.link = .Some(.Some(OBoxP.init(v: 0)@obj))
                self.next = null
        enum OE
            Has(obj/OBoxP)
            Nil
        #Layout("C")
        struct NodeE
            public var link: OE
            public var next: raw/(raw/u8)
            public init()
                self.link = .Has(OBoxP.init(v: 0)@obj)
                self.next = null
        #Layout("C")
        struct NodeH
            public var h: obj/OBoxP
            public var next: raw/(raw/u8)
            public init()
                self.h = OBoxP.init(v: 0)@obj
                self.next = null
        func setV(h: raw/(obj/OBoxP))
            unsafe => (*h).v = 7
        func storePunBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let bytes = q@raw@raw/usize
            unsafe => *bytes = heap()@usize
            stash(q, spare)
            kk = 2
        func readPunBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var h: raw/usize = q@raw@raw/usize
            var p: raw/u8 = null
            unsafe
                p = *(h@raw@raw/(raw/u8))
                *p = 5
            stash(q, spare)
            kk = 2
        func callPunBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            punAt(q@raw@raw/usize, heap()@usize)
            stash(q, spare)
            kk = 2
        func pastPunBodyBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            var p = q@raw@raw/usize
            punPast(p@raw, heap()@usize)
            unsafe => *q = spare
            kk = 2
        func wholeTupleRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var h: (usize, raw/(raw/u8)) = (0, other@raw)
            let bp = h@raw@raw/usize
            unsafe => *bp = 5
            stash(h.1, spare)
            kk = 2
        func closureMixedRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = other@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            c(spare)
            kk = 2
        func closureMixedNoWriteOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = other@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            c(spare)
            kk = 2
        func selfStoreEscBad(slot: raw/(raw/(raw/u8)))
            var other: raw/u8 = null
            unsafe => *slot = other@raw
            let r = other@uniq
            other = r@follow@raw@raw/u8
        func selfStoreNoEscOk()
            var other: raw/u8 = null
            let r = other@uniq
            other = r@follow@raw@raw/u8
        func selfStoreNoWriteOk()
            var other: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = other@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            var nothing: raw/u8 = null
            c(nothing)
            let r = other@uniq
            other = r@follow@raw@raw/u8
        func viasRestedFirstBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var cc: raw/u8 = null
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = cc@raw
            unsafe => *p = spare
            var m: (raw/(raw/u8), raw/(raw/u8)) = (aa@raw, bb@raw)
            var h: (u64, raw/(raw/(raw/u8), raw/(raw/u8))) = (0, m@raw)
            let tp = h@raw@raw/u16
            unsafe => *tp = 7
            let hp = h.1
            var x: (raw/(raw/u8), raw/(raw/u8)) = (null, null)
            unsafe => x = *hp
            kk = 2
            usep(cc)
            usep(x.0)
        func viasDecidedFirstBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var m: (raw/(raw/u8), raw/(raw/u8)) = (aa@raw, bb@raw)
            var h: (u64, raw/(raw/(raw/u8), raw/(raw/u8))) = (0, m@raw)
            let tp = h@raw@raw/u16
            unsafe => *tp = 7
            let hp = h.1
            var x: (raw/(raw/u8), raw/(raw/u8)) = (null, null)
            unsafe => x = *hp
            var cc: raw/u8 = null
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = cc@raw
            unsafe => *p = spare
            kk = 2
            usep(cc)
            usep(x.0)
        func ownRestedViasBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var cc: raw/u8 = null
            var w1: raw/u8 = null
            var w2: raw/u8 = null
            var g1: (u64, raw/(raw/u8)) = (0, w1@raw)
            var g2: (u64, raw/(raw/u8)) = (0, w2@raw)
            let t1 = g1@raw@raw/u16
            let t2 = g2@raw@raw/u16
            unsafe
                *t1 = 7
                *t2 = 7
            let gp1 = g1.1
            let gp2 = g2.1
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            unsafe
                aa = *gp1
                bb = *gp2
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = cc@raw
            unsafe => *p = spare
            kk = 2
            usep(cc)
            usep(aa)
            usep(bb)
        func ownRestedCcLastBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w1: raw/u8 = null
            var w2: raw/u8 = null
            var g1: (u64, raw/(raw/u8)) = (0, w1@raw)
            var g2: (u64, raw/(raw/u8)) = (0, w2@raw)
            let t1 = g1@raw@raw/u16
            let t2 = g2@raw@raw/u16
            unsafe
                *t1 = 7
                *t2 = 7
            let gp1 = g1.1
            let gp2 = g2.1
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            unsafe
                aa = *gp1
                bb = *gp2
            var cc: raw/u8 = null
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = cc@raw
            unsafe => *p = spare
            kk = 2
            usep(cc)
            usep(aa)
            usep(bb)
        func cutHolderFirstBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = hh@raw
            unsafe => *p = vU
            kk = 2
            usep(hh)
            usep(aa)
            usep(bb)
        func cutHolderLastBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var hh: raw/u8 = spare
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = hh@raw
            unsafe => *p = vU
            kk = 2
            usep(hh)
            usep(aa)
            usep(bb)
        func cutNoWriteBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = hh@raw
            unsafe => *p = vU
            kk = 2
            usep(hh)
            usep(aa)
            usep(bb)
        func cutTwoViasBad(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var aa: raw/u8 = null
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var p: raw/(raw/u8) = aa@raw
            if flag == 2
                p = hh@raw
            unsafe => *p = vU
            kk = 2
            usep(hh)
            usep(aa)
        func selfStoreLiveBad()
            var other: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = other@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            c(nothing)
            let r = other@uniq
            other = r@follow@raw@raw/u8
            usep(other)
        func tookPerTierBad(flag: bool)
            var a: raw/u8 = null
            var b: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = a@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            c(nothing)
            var p: raw/(raw/u8) = b@raw
            if flag
                p = a@raw
            let rp = p@uniq
            unsafe => *p = rp@follow@raw@raw/u8
            usep(b)
        func tookPerTierSwapBad(flag: bool)
            var b: raw/u8 = null
            var a: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = a@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            c(nothing)
            var p: raw/(raw/u8) = b@raw
            if flag
                p = a@raw
            let rp = p@uniq
            unsafe => *p = rp@follow@raw@raw/u8
            usep(b)
        func escBesideRestedBad(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = spare
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            var h: (u64, raw/(raw/u8)) = (0, w@raw)
            let tp = h@raw@raw/u32
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            stash(h.1, nothing)
            kk = 2
        func lengthArrayRests<length N>(z: [N of u16])
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var q: raw/(raw/u8) = other@raw
            let tp = q@raw@raw/[N of u16]
            unsafe => *tp = z
            stash(q, spare)
            kk = 2
        func absOnTupleRests<T>(v: T)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            var h: (raw/(raw/u8), u64) = (other@raw, 0)
            let tp = h@raw@raw/T
            unsafe => *tp = (*tp)@move
            stash(h.0, spare)
            kk = 2
        """;

    // The per-entry tier's forms (ARawPunAddsNoReach; DECISIONS R4-M252): the declarations, then the forms.
    private const string TierForms = """
        func usep<T>(p: raw/T) => ()
        func stash(slot: raw/(raw/u8), value: raw/u8) => ()
        func keepChain(slot: raw/((raw/(raw/(raw/u8)), raw/(raw/(raw/(raw/u8))))), value: raw/u8) => ()
        struct PK<T>
            internal var pair: (raw/u8 during self, i32)
            internal var k: T
            public init(k: T)
                self.pair = (null, 0)
                self.k = k@move
        func pickPK<T>(r: ref/PK<T>) -> ref/(raw/u8 during r, i32) during r => r@follow.pair@ref
        func eDecidedBesideRestedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (hh, vU)
            kk = 2
            usep(two.0)
        func eDecidedBesideRestedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (hh, vU)
            usep(two.0)
            kk = 2
        func dEscBesideRestedOk(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            var h: (u64, raw/(raw/u8)) = (0, w@raw)
            let tp = h@raw@raw/u32
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            stash(h.1, nothing)
            kk = 2
        func dClosureEscBesideBad(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = spare
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = w@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            c(nothing)
            kk = 2
        func dClosureEscBesideOk(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            let n: u64 = 3
            let q: raw/(raw/u8) = w@raw
            var c = func [n, q] (v: raw/u8)
                unsafe => *q = v
            let tp = c@raw@raw/u16
            unsafe => *tp = 7
            var nothing: raw/u8 = null
            c(nothing)
            kk = 2
        func rLaterWriteEscBad(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = spare
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var nothing: raw/u8 = null
            unsafe => *gp = nothing
            kk = 2
        func rLaterWriteEscOk(slot: raw/(raw/(raw/u8)))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = null
            unsafe => *slot = other@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var nothing: raw/u8 = null
            unsafe => *gp = nothing
            kk = 2
        func rRestedOnlyRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            unsafe => *gp = spare
            kk = 2
        func rRestedOnlyNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let gp = g.1
            unsafe => *gp = spare
            kk = 2
        func o60StoreSite()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var g: (u64, raw/(raw/u8)) = (0, null)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            unsafe => *gp = spare
            kk = 2
        func o60StoreSiteNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var g: (u64, raw/(raw/u8)) = (0, null)
            let gp = g.1
            unsafe => *gp = spare
            kk = 2
        func rTwoHopStoreRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var wp: raw/(raw/u8) = w@raw
            var g: (u64, raw/(raw/(raw/u8))) = (0, wp@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gpp = g.1
            var p: raw/(raw/u8) = null
            unsafe => p = *gpp
            unsafe => *p = spare
            kk = 2
        func rTwoHopStoreNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var wp: raw/(raw/u8) = w@raw
            var g: (u64, raw/(raw/(raw/u8))) = (0, wp@raw)
            let tg = g@raw@raw/u16
            let gpp = g.1
            var p: raw/(raw/u8) = null
            unsafe => p = *gpp
            unsafe => *p = spare
            kk = 2
        func rTwoHopStoreOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = null
            var w: raw/u8 = null
            var wp: raw/(raw/u8) = w@raw
            var g: (u64, raw/(raw/(raw/u8))) = (0, wp@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gpp = g.1
            var p: raw/(raw/u8) = null
            unsafe => p = *gpp
            unsafe => *p = spare
            kk = 2
        func cutHolderFirstOk(flag: u8)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var aa: raw/u8 = null
            var bb: raw/u8 = null
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var p: raw/(raw/u8) = aa@raw
            if flag == 1
                p = bb@raw
            if flag == 2
                p = hh@raw
            unsafe => *p = vU
            kk = 2
            usep(aa)
            usep(bb)
        func walkOrderRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var t2: raw/u8 = null
            var t: raw/(raw/u8) = t2@raw
            var w: raw/(raw/(raw/u8)) = t@raw
            var g: (u64, raw/(raw/(raw/(raw/u8)))) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/(raw/(raw/u8)) = null
            unsafe => vU = *gp
            var y: raw/(raw/(raw/u8)) = t@raw
            var a: (raw/(raw/(raw/u8)), raw/(raw/(raw/(raw/u8)))) = (vU, y@raw)
            keepChain(a@raw, spare)
            kk = 2
        func walkOrderRestsOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = null
            var t2: raw/u8 = null
            var t: raw/(raw/u8) = t2@raw
            var w: raw/(raw/(raw/u8)) = t@raw
            var g: (u64, raw/(raw/(raw/(raw/u8)))) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/(raw/(raw/u8)) = null
            unsafe => vU = *gp
            var y: raw/(raw/(raw/u8)) = t@raw
            var a: (raw/(raw/(raw/u8)), raw/(raw/(raw/(raw/u8)))) = (vU, y@raw)
            keepChain(a@raw, spare)
            kk = 2
        func rcvMBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            unsafe => *gp = spare
            kk = 2
            usep(w)
        func rcvMOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var nothing: raw/u8 = null
            unsafe => *gp = nothing
            kk = 2
            usep(w)
        func chainPastMBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let q = g@raw
            kk = 2
            usep(q)
        func chainPastMNoStore()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let q = g@raw
            unsafe
                let first = (*q).0
            kk = 2
        func chainPastMRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let q = g.1@raw
            var vU: raw/u8 = null
            unsafe => vU = *(*q)
            kk = 2
            usep(vU)
        func chainPastMNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let q = g.1@raw
            var vU: raw/u8 = null
            unsafe => vU = *(*q)
            kk = 2
            usep(vU)
        func rLaterWriteOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, other@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var nothing: raw/u8 = null
            stash(gp, nothing)
            kk = 2
        func rLaterWriteBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var other: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, other@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var nothing: raw/u8 = null
            stash(gp, nothing)
            kk = 2
            usep(other)
        func sSeedRestedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            kk = 2
            usep(vU)
        func sSeedRestedRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            kk = 2
            usep(vU)
        func sSeedRestedNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            kk = 2
            usep(vU)
        func sSeedRestedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            kk = 2
            usep(vU)
            usep(w)
        func eJoinBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (hh, vU)
            kk = 2
            usep(two.1)
        func eJoinOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (hh, vU)
            usep(two.1)
            kk = 2
        func eJoinRestOnlyRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (null, vU)
            kk = 2
            usep(two.1)
        func eJoinRestOnlyNoPun()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let gp = g.1
            var vU: raw/u8 = null
            unsafe => vU = *gp
            var two: (raw/u8, raw/u8) = (null, vU)
            kk = 2
            usep(two.1)
        func cycRestDecidedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var a: (raw/u8, raw/u8) = (spare, null)
            var b: raw/u8 = a@raw@raw/u8
            a.1 = b@raw@raw/u8
            var g: (u64, raw/(raw/u8)) = (0, b@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var hold: (raw/(raw/u8), raw/u8) = (gp, b)
            kk = 2
            usep(hold.1)
        func cycRestDecidedOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var a: (raw/u8, raw/u8) = (spare, null)
            var b: raw/u8 = a@raw@raw/u8
            a.1 = b@raw@raw/u8
            var g: (u64, raw/(raw/u8)) = (0, b@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var hold: (raw/(raw/u8), raw/u8) = (gp, b)
            usep(hold.1)
            kk = 2
        func cycRestOnlyRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var a: (raw/u8, raw/u8) = (spare, null)
            var b: raw/u8 = a@raw@raw/u8
            a.1 = b@raw@raw/u8
            var g: (u64, raw/(raw/u8)) = (0, b@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            var hold: (raw/(raw/u8), raw/u8) = (gp, null)
            kk = 2
            usep(hold.1)
        func storeThenCallBad(slot: raw/(raw/u8))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            unsafe => *gp = spare
            stash(slot, spare)
            kk = 2
        func storeThenCallOk(slot: raw/(raw/u8))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = null
            var w: raw/u8 = null
            var g: (u64, raw/(raw/u8)) = (0, w@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            unsafe => *gp = spare
            stash(slot, spare)
            kk = 2
        func closureReadRestOnlyRests()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var hh: raw/u8 = spare
            var g: (u64, raw/(raw/u8)) = (0, hh@raw)
            let tg = g@raw@raw/u16
            unsafe => *tg = 7
            let gp = g.1
            let c = func [gp] () -> (raw/u8, raw/u8)
                unsafe => return (*gp, null)
            let got = c()
            kk = 2
            usep(got.1)
        func fForkParam(c: bool, sp: ref/PK<i32>)
            var k: i32 = 1
            let s = PK.init(k@ref)
            var q = pickPK(s@ref)
            if c
                q = pickPK(sp)
            let x = q@follow.0
            k = 2
            usep(x)
        func fForkParamOk(c: bool, sp: ref/PK<i32>)
            var k: i32 = 1
            let s = PK.init(k@ref)
            var q = pickPK(s@ref)
            if c
                q = pickPK(sp)
            let x = q@follow.0
            usep(x)
            k = 2
        func fForkParamOnly(c: bool, sp: ref/PK<i32>)
            var k: i32 = 1
            var q = pickPK(sp)
            if c
                q = pickPK(sp)
            let x = q@follow.0
            k = 2
            usep(x)
        """;

    // A store at a C-layout first Field through a pun (ATypedStoreAtALeadingFieldReachesItsHolder), complete.
    private const string LeadingStoreForms = """
        #Layout("C")
        struct S {a}
            public var p: ref/i32 during a
            public var n: i32
            public init(p: ref/i32 during a, n: i32)
                self.p = p
                self.n = n
        func look(x: ref/i32) => ()
        func stop2Bad()
            var x: i32 = 1
            var y: i32 = 1
            var s = S.init(p: x@ref, n: 0)
            unsafe => *(s@raw@raw/(ref/i32)) = y@ref
            y = 2
            look(s.p)
        func stop2Ok()
            var x: i32 = 1
            var y: i32 = 1
            var s = S.init(p: x@ref, n: 0)
            unsafe => *(s@raw@raw/(ref/i32)) = y@ref
            look(s.p)
            y = 2
        public func main() => ()
        """;

    // The body read forms' declarations (ARawPunAddsNoReach).
    private const string BodyReadShapes = """
        func usep<T>(p: raw/T) => ()
        func pass<T>(p: ref/T) -> ref/T during p => p
        func stash(slot: raw/(raw/u8), value: raw/u8) => ()
        func at<T>(p: raw/u8) -> raw/T => p@raw/T
        enum PunE
            Ptr(raw/(raw/u8))
            Num(u64)
        struct Node
            public var v: i32
            public init(v: i32) => self.v = v
        #Layout("C")
        struct PS
            public var p: raw/u16
            public var n: u64
            public init()
                self.p = null
                self.n = 7

        """;

    // The partly stated holder forms (ARawPunAddsNoReach): holders with a raw layer stating `a` beside one
    // stating no Origin (Mixed, MixedQ, Deep), `static` (MixedS) or an abstract part (MixedT), Pin's every layer stated; C-layout ones whose
    // first Field the layout places a store at (CMixedT, CMixedQ: keep, not a zero-sized Loan, keeps `a` from being Phantom).
    private const string CarriedForms = """
        struct Mixed {a}
            let loan: Loan<uniq/(raw/u8) during a>
            public var p: raw/(raw/u8) during a
            public var q: raw/(raw/u8)
            public init(target: uniq/(raw/u8) during a, q: raw/(raw/u8))
                self.p = target@follow@raw
                self.q = q
                self.loan = Loan.init(target)
        struct MixedQ {a}
            let loan: Loan<uniq/(raw/u8) during a>
            public var q: raw/(raw/u8)
            public var p: raw/(raw/u8) during a
            public init(target: uniq/(raw/u8) during a, q: raw/(raw/u8))
                self.q = q
                self.p = target@follow@raw
                self.loan = Loan.init(target)
        struct MixedS {a}
            let loan: Loan<uniq/(raw/u8) during a>
            public var p: raw/(raw/u8) during a
            public var s: raw/(raw/u8) during static
            public init(target: uniq/(raw/u8) during a)
                self.p = target@follow@raw
                self.s = null
                self.loan = Loan.init(target)
        struct MixedT<T> {a}
            let loan: Loan<uniq/(raw/u8) during a>
            public var p: raw/(raw/u8) during a
            public var t: T
            public init(target: uniq/(raw/u8) during a, t: T)
                self.p = target@follow@raw
                self.t = t@move
                self.loan = Loan.init(target)
        struct Pin {a}
            let loan: Loan<uniq/(raw/u8) during a>
            public var p: raw/(raw/u8) during a
            public init(target: uniq/(raw/u8) during a)
                self.p = target@follow@raw
                self.loan = Loan.init(target)
        struct Deep {a}
            let loan: Loan<uniq/(raw/(raw/u8)) during a>
            public var p: raw/(raw/(raw/u8)) during a
            public var q: raw/(raw/u8)
            public init(target: uniq/(raw/(raw/u8)) during a, q: raw/(raw/u8))
                self.p = target@follow@raw
                self.q = q
                self.loan = Loan.init(target)
        struct Carry<T>
            public var w: raw/u8
            public var t: T
            public init(w: raw/u8, t: T)
                self.w = w
                self.t = t@move
        #Layout("C")
        struct CMixedT<T> {a}
            public var p: raw/(raw/u8) during a
            let keep: uniq/(raw/u8) during a
            public var t: T
            public init(target: uniq/(raw/u8) during a, t: T)
                self.p = target@follow@raw
                self.keep = target@move
                self.t = t@move
        #Layout("C")
        struct CMixedQ {a}
            public var q: raw/(raw/u8)
            public var p: raw/(raw/u8) during a
            let keep: uniq/(raw/u8) during a
            public init(target: uniq/(raw/u8) during a, q: raw/(raw/u8))
                self.p = target@follow@raw
                self.keep = target@move
                self.q = q
        func stash(slot: raw/(raw/u8), value: raw/u8) => ()
        func f<T>(t: uniq/T) => ()
        func take<U>(c: uniq/Carry<U>) => ()
        func viaCarriedMixedBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var slot: raw/u8 = null
            var other: raw/u8 = null
            var mx = Mixed.init(target: slot@uniq, q: other@raw)
            var h: raw/usize = mx@raw@raw/usize
            f(h@uniq)
            stash(mx.q, spare)
            kk = 2
        func viaCarriedMixedTPOk<T>(x: T)
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var slot: raw/u8 = null
            var mx = MixedT.init(target: slot@uniq, t: x@move)
            var h: raw/usize = mx@raw@raw/usize
            f(h@uniq)
            stash(mx.p, spare)
            kk = 2
        func viaCarriedPinOk()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var slot: raw/u8 = null
            var pin = Pin.init(target: slot@uniq)
            var h: raw/usize = pin@raw@raw/usize
            f(h@uniq)
            stash(pin.p, spare)
            kk = 2
        func viaParamQPinOk(x: raw/(raw/u8))
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var slot: raw/u8 = null
            var pin = Pin.init(target: slot@uniq)
            stash(pin.p, spare)
            kk = 2
        func placedUnstatedFirstBad()
            var kk: u8 = 1
            let r = kk@uniq
            var spare: raw/u8 = r@follow@raw
            var slot: raw/u8 = null
            var other: raw/u8 = null
            var mx = CMixedQ.init(target: slot@uniq, q: other@raw)
            let w = mx@raw@raw/u8
            unsafe => *w = 0
            stash(mx.p, spare)
            kk = 2
        """;

    // Each body read form's statements after its head (BodyRead): kk, its `uniq` borrow r and spare, a raw pointer that holds r's Loan.
    private static readonly Dictionary<string, string> BodyReadForms = new()
    {
        ["uRefBytesBodyBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uUniqBytesBodyBad"] = """
                var y: i32 = 5
                var w: uniq/i32 = y@uniq
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uScalarPartBodyBad"] = """
                var y: i32 = 5
                var w: (u64, ref/i32) = (7@u64, y@ref)
                unsafe
                    let q = *(w.0@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBodyArrBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let q = (*(w@raw@raw/[1 of raw/(raw/u8)]))[0]
                    *q = spare
                kk = 2
            """,
        ["uRefBytesIndexBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let p = w@raw@raw/(raw/(raw/u8))
                unsafe
                    let q = p[0]
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBodySharedBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let rw = w@ref
                unsafe
                    let q = *(rw@follow@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBodyMoveBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let q = (*(w@raw@raw/(raw/(raw/u8))))@move
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBodyWholeArrBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let t = *(w@raw@raw/[1 of raw/(raw/u8)])
                    let q = t[0]
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBorrowBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@ref
                    let q = b@follow
                    *q = spare
                kk = 2
            """,
        ["uRefBytesUniqBorrowBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@uniq
                    let q = b@follow
                    *q = spare
                kk = 2
            """,
        ["uSliceBytesBodyBad"] = """
                let values = [2 of 3@u64]
                var sl: Slice<u64> = values[..]
                unsafe
                    let q = *(sl@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uPtrTupleBodyOk"] = """
                var other: raw/u8 = null
                var w: (raw/u16, u64) = (other@raw@raw/u16, 7@u64)
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uFieldViaBorrowBodyOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let q = (rs@follow).1@raw
                unsafe
                    let v = *q
                    *v = spare
                kk = 2
            """,
        ["uHandleBytesBodyBad"] = """
                var h: obj/Node = Node.init(5)@obj
                unsafe
                    let q = *(h@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uScalarBytesBodyBad"] = """
                var w: u64 = 7
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uPtrBytesBodyBad"] = """
                var other: raw/u8 = null
                var w: raw/u16 = other@raw@raw/u16
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
                usep(other)
            """,
        ["uPtrFieldBodyOk"] = """
                var other: raw/u8 = null
                var w = PS.init()
                w.p = other@raw@raw/u16
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uReborrowFieldBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@ref
                unsafe
                    let v = rr@follow
                    *v = spare
                kk = 2
                usep(other)
            """,
        ["uRefBytesBodyOk"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = null
                kk = 2
            """,
        ["uScalarPartBodyOk"] = """
                var y: i32 = 5
                var w: (u64, ref/i32) = (7@u64, y@ref)
                unsafe
                    let q = *(w.0@raw@raw/(raw/(raw/u8)))
                    *q = null
                kk = 2
            """,
        ["uPtrBytesBodyOk"] = """
                var other: raw/u8 = null
                var w: raw/u16 = other@raw@raw/u16
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBodyReadOk"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    let v = *q
                    usep(v)
                kk = 2
            """,
        ["uRefBytesBodyTypedOk"] = """
                var other: u8 = 0
                var pw: raw/u8 = other@raw
                unsafe
                    let q = *(pw@raw)
                    *q = 5
                kk = 2
            """,
        ["uRefBytesBorrowOk"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@ref
                    let q = b@follow
                    *q = null
                kk = 2
            """,
        ["uPtrBorrowTypedOk"] = """
                var o: u8 = 0
                var other: raw/u8 = o@raw
                var pw: raw/(raw/u8) = other@raw
                unsafe
                    let b = (*(pw@raw))@ref
                    let q = b@follow
                    *q = spare
                kk = 2
            """,
        ["uReborrowFieldOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@ref
                unsafe
                    let v = rr@follow
                    *v = spare
                kk = 2
            """,
        ["uRefBytesReborrowBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@uniq
                    let b2 = (b@follow)@uniq
                    let q = b2@follow
                    *q = spare
                kk = 2
            """,
        ["uRefBytesReborrow3Bad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@uniq
                    let b2 = (b@follow)@uniq
                    let b3 = (b2@follow)@ref
                    let q = b3@follow
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBorrowCopyBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@ref
                    let c = b
                    let q = c@follow
                    *q = spare
                kk = 2
            """,
        ["uRefBytesBorrowCallBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@ref
                    let c = pass(b)
                    let q = c@follow
                    *q = spare
                kk = 2
            """,
        ["rvBorrowCallReborrowBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@ref
                    let c = pass(b)
                    let d = (c@follow)@ref
                    let q = d@follow
                    *q = spare
                kk = 2
            """,
        ["rvBorrowRelentTwiceBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                unsafe
                    let b = (*(w@raw@raw/(raw/(raw/u8))))@uniq
                    var c = (b@follow)@ref
                    if flag
                        c = (b@follow)@ref
                    let q = c@follow
                    *q = spare
                kk = 2
            """,
        ["rvMatchPunTupleSharedBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                var ws: (ref/i32, ref/i32) = (y@ref, y@ref)
                unsafe
                    match *(ws@raw@raw/((raw/(raw/u8), raw/(raw/u8))))
                        (let q, let q2) => *(q@follow) = spare
                kk = 2
            """,
        ["rvMatchPunTupleUniqBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                var ws: (ref/i32, ref/i32) = (y@ref, y@ref)
                unsafe
                    match (*(ws@raw@raw/((raw/(raw/u8), raw/(raw/u8)))))@uniq
                        (let q, let q2) => *(q@follow) = spare
                kk = 2
            """,
        ["sOriginLetOk"] = """
                var other: raw/u8 = null
                let ro = other@uniq
                var y: i32 = 5
                var w: ref/i32 = y@ref
                var cell: raw/(raw/u8) during ro = null
                unsafe
                    let q = *(w@raw@raw/(raw/(raw/u8)))
                    cell = q@(raw/(raw/u8) during ro)
                    *cell = spare
                kk = 2
            """,
        ["sOriginGenSpareBad"] = """
                var other: raw/u8 = null
                let ro = other@uniq
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let pp = at<raw/(raw/u8) during ro>(w@raw@raw/u8)
                unsafe
                    let q = *pp
                    *q = spare
                kk = 2
            """,
        ["sOriginGenReadOk"] = """
                var other: raw/u8 = null
                let ro = other@uniq
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let pp = at<raw/(raw/u8) during ro>(w@raw@raw/u8)
                unsafe
                    let q = *pp
                    let z = q
                kk = 2
            """,
        ["oqPartRefBodyBad"] = """
                var y: u64 = 5@u64
                let h = (y@ref, 7@u64)
                let p = (h.0)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["uReborrowChainOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@uniq
                let rr2 = (rr@follow)@ref
                unsafe
                    let v = rr2@follow
                    *v = spare
                kk = 2
            """,
        ["uReborrowChainBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@uniq
                let rr2 = (rr@follow)@ref
                unsafe
                    let v = rr2@follow
                    *v = spare
                kk = 2
                usep(other)
            """,
        ["uReborrowFieldCopyOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@ref
                let c = rr
                unsafe
                    let v = c@follow
                    *v = spare
                kk = 2
            """,
        ["uReborrowFieldTwiceOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                var rr = (rs@follow).1@ref
                if flag
                    rr = (rs@follow).1@ref
                unsafe
                    let v = rr@follow
                    *v = spare
                kk = 2
            """,
        ["absEnumUniqNoWriteOk"] = """
                var other: raw/u8 = null
                var e: PunE = .Ptr(other@raw)
                if flag
                    e = .Num(5)
                let m = e@uniq
                match m@follow
                    .Ptr(let q) => stash(q@follow, spare)
                    .Num(let n) => ()
                kk = 2
            """,
        ["absEnumUniqBad"] = """
                var other: raw/u8 = null
                var e: PunE = .Ptr(other@raw)
                if flag
                    e = .Num(5)
                let m = e@uniq
                match m@follow
                    .Ptr(let q) => stash(q@follow, spare)
                    .Num(let n) => ()
                kk = 2
                usep(other)
            """,
        ["uScalarViaBorrowBodyBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let q = (rs@follow).0@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *q
                    *v = spare
                kk = 2
            """,
        ["uReborrowFieldCallOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let rr = (rs@follow).1@ref
                let c = pass(rr)
                unsafe
                    let v = c@follow
                    *v = spare
                kk = 2
            """,
        ["rvCallFieldBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                unsafe
                    let c = pass((*((rs@follow).0@raw@raw/(raw/(raw/u8))))@ref)
                    let v = c@follow
                    *v = spare
                kk = 2
            """,
        ["rvIndexViaBorrowOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let q = (rs@follow).1@raw
                unsafe
                    let v = q[0]
                    *v = spare
                kk = 2
            """,
        ["rvIndexViaBorrowBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let q = (rs@follow).0@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = q[0]
                    *v = spare
                kk = 2
            """,
        ["rvExposedViaBorrowOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                let rs = s@uniq
                let q = (rs@follow).1@raw
                let qa = q@raw
                unsafe
                    let v = *q
                    *v = spare
                kk = 2
            """,
        ["rvBorrowTwiceMixedBad"] = """
                var y: i32 = 5
                var w: ref/i32 = y@ref
                var other: raw/u8 = null
                var x: raw/(raw/u8) = other@raw
                var c = x@ref
                if flag
                    unsafe => c = (*(w@raw@raw/(raw/(raw/u8))))@ref
                unsafe
                    let q = c@follow
                    *q = spare
                kk = 2
            """,
        ["r3MixRefCastOk"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (a@ref, w@ref)
                let p = (h.0)@follow@raw@raw/u8@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r3MixRefCastBad"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (a@ref, w@ref)
                let p = (h.1)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r3PartRefsCastOk"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: u64 = 5@u64
                let h = (a@ref, y@ref)
                let p = (h.0)@follow@raw@raw/u8@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["oqPartRefsBodyBad"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: u64 = 5@u64
                let h = (a@ref, y@ref)
                let p = (h.1)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["oqPartRefsCallOk"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: u64 = 5@u64
                let h = (a@ref, y@ref)
                let c = pass(h.0)
                unsafe
                    let v = c@follow
                    *v = spare
                kk = 2
            """,
        ["oqPartRefsCallBad"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var y: u64 = 5@u64
                let h = (a@ref, y@ref)
                unsafe
                    let c = pass((*((h.1)@follow@raw@raw/(raw/(raw/u8))))@ref)
                    let v = c@follow
                    *v = spare
                kk = 2
            """,
        ["r4MixOpenCastOk"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var other2: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other2@raw)
                let h = (a@ref, s@ref)
                let p = (h.0)@follow@raw@raw/u8@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r4MixOpenS1Ok"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var other2: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other2@raw)
                let h = (a@ref, s@ref)
                let p = ((h.1)@follow).1@raw@raw/u8@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r4MixOpenCastBad"] = """
                var other: raw/u8 = null
                var a: raw/(raw/u8) = other@raw
                var other2: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other2@raw)
                let h = (a@ref, s@ref)
                let p = ((h.1)@follow).0@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r3bOpenRefCastOk"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (s@ref, w@ref)
                let p = ((h.0)@follow).1@raw@raw/u8@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r3bOpenRefCastBad"] = """
                var other: raw/u8 = null
                var s: (u64, raw/(raw/u8)) = (7@u64, other@raw)
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (s@ref, w@ref)
                let p = (h.1)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r5PunPtrRefCastOk"] = """
                var other: raw/u8 = null
                var b: raw/u16 = other@raw@raw/u16
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (b@ref, w@ref)
                let p = (h.0)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
        ["r5PunPtrRefCastBad"] = """
                var other: raw/u8 = null
                var b: raw/u16 = other@raw@raw/u16
                var y: i32 = 5
                var w: ref/i32 = y@ref
                let h = (b@ref, w@ref)
                let p = (h.1)@follow@raw@raw/(raw/(raw/u8))
                unsafe
                    let v = *p
                    *v = spare
                kk = 2
            """,
    };

    // A raw pun adds no reach (SPEC 15.6 Holders, 15.6.4, 5.2, 5.5; raw C A4, S2-h17-h19; its design §1.7): a scalar written over a
    // Place that holds a raw pointer, at a Type the Place does not designate, no longer leaves that pointer reaching storage the body
    // does not own, so the pun rule's former forms keep only the records other rules give. One row per former site: a store
    // (storePunBad), a read of punned bytes (readPunBad), a call's write (callPunBad) and the body's store past a call's write
    // (pastPunBodyBad); one per former located Unsupported_Kd family: a write the layout decides (wholeTupleRests), a length that is no
    // constant (lengthArrayRests), an abstract written part (absOnTupleRests), a call through a holder such a write left undecided
    // (closureMixedRests), a stated layers holder (tuplePunnedBad, StatedForms), partly stated layers (viaCarriedMixedBad) and a placed
    // write (placedUnstatedFirstBad). A record that stays is another rule's: a decided route (the vias, ownRested, cutHolder and
    // tookPerTier rows, escBesideRestedBad, selfStoreLiveBad, eDecidedBesideRestedBad, dClosureEscBesideBad, rLaterWrite*Bad, rcvMBad,
    // chainPastMBad, sSeedRestedBad, eJoin*, cycRest*; DECISIONS R4-M252), a self-link's escape (selfStoreEscBad), a may-join's Loan
    // (fForkParam), O-60's record (o60StoreSite and its twin, until A3a), 15.6 Addresses at A4's text (chainPastMRests,
    // sSeedRestedRests, eJoinRestOnlyRests and their NoPun twins; V by S1-h18, FIRST A3a) and an abstract part's (viaCarriedMixedTPOk).
    // The body read rows (PLAN G785, BodyReadForms) store spare through a pointer read from bytes no raw pointer wrote: at A4's text
    // their Bad rows are I by 5.5:172, accepted early with the punned read's removal and V by A3a's S1-h18, h24 and h31 (FIRST A3a, O-614 (a));
    // the rows that keep `kk = 2` are unchanged by A4. Each Ok row is a valid twin.
    [Theory]
    [InlineData("storePunBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("readPunBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("callPunBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("pastPunBodyBad", "")] // V from A4 (S2-h17-h19: the pun rule goes; punPast retains nothing, S2-h3)
    [InlineData("wholeTupleRests", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("closureMixedRests", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("closureMixedNoWriteOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("selfStoreEscBad", "selfStoreEscBad: other = r@follow@raw@raw/u8")]
    [InlineData("selfStoreNoEscOk", "")]
    [InlineData("selfStoreNoWriteOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("viasRestedFirstBad", "viasRestedFirstBad: kk = 2")]
    [InlineData("viasDecidedFirstBad", "viasDecidedFirstBad: kk = 2")]
    [InlineData("ownRestedViasBad", "ownRestedViasBad: kk = 2")]
    [InlineData("ownRestedCcLastBad", "ownRestedCcLastBad: kk = 2")]
    [InlineData("cutHolderFirstBad", "cutHolderFirstBad: kk = 2")]
    [InlineData("cutHolderLastBad", "cutHolderLastBad: kk = 2")]
    [InlineData("cutNoWriteBad", "cutNoWriteBad: kk = 2")]
    [InlineData("cutTwoViasBad", "cutTwoViasBad: kk = 2")]
    [InlineData("selfStoreLiveBad", "selfStoreLiveBad: other = r@follow@raw@raw/u8")]
    [InlineData("tookPerTierBad", "tookPerTierBad: *p = rp@follow@raw@raw/u8")]
    [InlineData("tookPerTierSwapBad", "tookPerTierSwapBad: *p = rp@follow@raw@raw/u8")]
    [InlineData("escBesideRestedBad", "escBesideRestedBad: kk = 2")]
    [InlineData("lengthArrayRests", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("absOnTupleRests", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("eDecidedBesideRestedBad", "eDecidedBesideRestedBad: kk = 2")]
    [InlineData("eDecidedBesideRestedOk", "")]
    [InlineData("dEscBesideRestedOk", "")]
    [InlineData("dClosureEscBesideBad", "dClosureEscBesideBad: kk = 2")]
    [InlineData("dClosureEscBesideOk", "")]
    [InlineData("rLaterWriteEscBad", "rLaterWriteEscBad: kk = 2")]
    [InlineData("rLaterWriteEscOk", "")]
    [InlineData("rRestedOnlyRests", "")] // V, S1-h12 (raw C A4: the pun rule is gone, S2-h17-h19), a named Q13 move from the located Unsupported_Kd: the rested-only route has no reader, FIRST A4
    [InlineData("rRestedOnlyNoPun", "")] // V, rRestedOnlyRests' twin (raw C A4 §3.0): `*gp = spare` stores r's Loan only into w, unused after (15.6 Live); must not move
    [InlineData("o60StoreSite", "o60StoreSite: kk = 2")] // O-60's record (R4-M183), as its twin, once raw C A4 removes the pun's located Unsupported_Kd (S2-h17-h19); O-614's class, a named move removed by A3a in the same window
    [InlineData("o60StoreSiteNoPun", "o60StoreSiteNoPun: kk = 2")] // o60StoreSite's twin: O-60's record (R4-M183), gp's empty set reaching E until A3a
    [InlineData("rTwoHopStoreRests", "")] // V, S1-h12 (raw C A4: the pun rule is gone, S2-h17-h19), a named Q13 move from the located Unsupported_Kd: the rested-only route has no reader, FIRST A4
    [InlineData("rTwoHopStoreNoPun", "")] // V, rTwoHopStoreRests' twin (raw C A4 §3.0), as rRestedOnlyNoPun two hops; must not move
    [InlineData("rTwoHopStoreOk", "")]
    [InlineData("cutHolderFirstOk", "")]
    [InlineData("walkOrderRests", "")] // V by S2-h3; accepted from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A, and with it the rested pun entry's Unsupported_Kd that A2 left for A4: an early match of A4's).
    [InlineData("walkOrderRestsOk", "")]
    [InlineData("rcvMBad", "rcvMBad: kk = 2")]
    [InlineData("rcvMOk", "")]
    [InlineData("chainPastMBad", "chainPastMBad: kk = 2")]
    [InlineData("chainPastMNoStore", "")]
    [InlineData("chainPastMRests", "chainPastMRests: kk = 2")] // I at A4's text only (the twin's record, 15.6 Addresses; R4-M252's decided entry), V by S1-h18, FIRST A3a; raw C A4 removes the located Unsupported_Kd (S2-h17-h19), a named Q13 move
    [InlineData("chainPastMNoPun", "chainPastMNoPun: kk = 2")] // chainPastMRests' twin (raw C A4 §3.0): I at A4's text (`*(*q)` reads hh's content through g.1's address, 15.6 Addresses), V by S1-h18, FIRST A3a
    [InlineData("rLaterWriteOk", "")] // V under 5.5 (stash stores nothing into other), accepted from raw C B1a; with selfStoreRests, accepted from B1a too, PLAN G788 closes at raw C A4.
    [InlineData("rLaterWriteBad", "rLaterWriteBad: kk = 2")]
    [InlineData("sSeedRestedOk", "")]
    [InlineData("sSeedRestedRests", "sSeedRestedRests: kk = 2")] // I at A4's text only (the twin's record, 15.6 Addresses; R4-M252's decided entry), V by S1-h18, FIRST A3a; raw C A4 removes the located Unsupported_Kd (S2-h17-h19), a named Q13 move
    [InlineData("sSeedRestedNoPun", "sSeedRestedNoPun: kk = 2")] // sSeedRestedRests' twin (raw C A4 §3.0): I at A4's text (vU reads w's content through g.1's address, 15.6 Addresses), V by S1-h18, FIRST A3a
    [InlineData("sSeedRestedBad", "sSeedRestedBad: kk = 2")]
    [InlineData("eJoinBad", "eJoinBad: kk = 2")]
    [InlineData("eJoinOk", "")]
    [InlineData("eJoinRestOnlyRests", "eJoinRestOnlyRests: kk = 2")] // I at A4's text only (the twin's record, 15.6 Addresses; R4-M252's decided entry), V by S1-h18, FIRST A3a; raw C A4 removes the located Unsupported_Kd (S2-h17-h19), a named Q13 move
    [InlineData("eJoinRestOnlyNoPun", "eJoinRestOnlyNoPun: kk = 2")] // eJoinRestOnlyRests' twin (raw C A4 §3.0): I at A4's text (vU through g.1's address of hh), V by S1-h18, FIRST A3a
    [InlineData("cycRestDecidedBad", "cycRestDecidedBad: kk = 2")]
    [InlineData("cycRestDecidedOk", "")]
    [InlineData("cycRestOnlyRests", "cycRestOnlyRests: kk = 2")] // Invalid in every layout: hold.1 uses b and so a (15.6 Live).
    [InlineData("storeThenCallBad", "")] // V by S2-h3 (the stash call retains nothing); raw C A4 removes B1a's located Unsupported_Kd at the rested pun entry (S2-h17-h19), a named Q13 move (U to accepted, FIRST A4)
    [InlineData("storeThenCallOk", "")]
    [InlineData("closureReadRestOnlyRests", "")] // V from B1a (S2-h2: a result or storage holds a value through a raw layer only at an owning raw layer's pointee)
    [InlineData("fForkParam", "fForkParam: k = 2")]
    [InlineData("fForkParamOk", "")]
    [InlineData("fForkParamOnly", "")]
    [InlineData("tuplePunnedBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("uRefBytesBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uUniqBytesBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uScalarPartBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBodyArrBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesIndexBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBodySharedBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBodyMoveBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBodyWholeArrBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBorrowBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesUniqBorrowBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uSliceBytesBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uPtrTupleBodyOk", "")] // V by the final text, by layout at A4's text (w.0's raw pointer or w.1's u64); accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uFieldViaBorrowBodyOk", "")] // V, an exact raw Ref of s.1: its own Type
    [InlineData("uHandleBytesBodyBad", "uHandleBytesBodyBad: kk = 2")] // I, a handle's bytes
    [InlineData("uScalarBytesBodyBad", "uScalarBytesBodyBad: kk = 2")] // I, a lone u64's bytes
    [InlineData("uPtrBytesBodyBad", "uPtrBytesBodyBad: kk = 2")] // I, a raw pointer's bytes: its provenance, other used after
    [InlineData("uPtrFieldBodyOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("uReborrowFieldBad", "uReborrowFieldBad: kk = 2")] // I, other holds spare and is used after
    [InlineData("uRefBytesBodyOk", "")] // V, nothing stored through q
    [InlineData("uScalarPartBodyOk", "")] // V, as uRefBytesBodyOk
    [InlineData("uPtrBytesBodyOk", "")] // V, a raw pointer's bytes: other, unused after
    [InlineData("uRefBytesBodyReadOk", "")] // V, a read through q, no store
    [InlineData("uRefBytesBodyTypedOk", "")] // V, a typed read
    [InlineData("uRefBytesBorrowOk", "")] // V, as uRefBytesBodyOk through the borrow
    [InlineData("uPtrBorrowTypedOk", "")] // V, a typed raw Place's borrow
    [InlineData("uReborrowFieldOk", "")] // V, a safe reborrow of s.1 at its own Type
    [InlineData("uRefBytesReborrowBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesReborrow3Bad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBorrowCopyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uRefBytesBorrowCallBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvBorrowCallReborrowBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvBorrowRelentTwiceBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvMatchPunTupleSharedBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvMatchPunTupleUniqBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("sOriginLetOk", "")] // V at A4's text (S2-h2); I by C1b's formation record (S1-h33); raw C A4 removes the punned read's record (S2-h17-h19)
    [InlineData("sOriginGenSpareBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("oqPartRefBodyBad", "oqPartRefBodyBad: kk = 2")] // I, a non-holder's u64 bytes
    [InlineData("uReborrowChainBad", "uReborrowChainBad: kk = 2")] // I, other holds spare and is used after
    [InlineData("absEnumUniqBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("sOriginGenReadOk", "")] // V, the read at a Type stating an Origin, no store
    [InlineData("uReborrowChainOk", "")] // V, a typed reborrow chain
    [InlineData("uReborrowFieldCopyOk", "")] // V, a Copy of a typed reborrow
    [InlineData("uReborrowFieldTwiceOk", "")] // V, a local stored twice, each store exact
    [InlineData("absEnumUniqNoWriteOk", "")] // V, a match binding of e's payload
    [InlineData("uScalarViaBorrowBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvCallFieldBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvIndexViaBorrowBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("rvBorrowTwiceMixedBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("oqPartRefsBodyBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("oqPartRefsCallBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("r3MixRefCastBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("r4MixOpenCastBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("r3bOpenRefCastBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("r5PunPtrRefCastBad", "")] // I at A4's text (5.5:172), V by S1-h18, h24 and h31; accepted early at A4 (the punned read goes, S2-h17-h19), FIRST A3a (O-614 (a))
    [InlineData("uReborrowFieldCallOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("rvIndexViaBorrowOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("rvExposedViaBorrowOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r4MixOpenS1Ok", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r3bOpenRefCastOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r4MixOpenCastOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r3MixRefCastOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r3PartRefsCastOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("oqPartRefsCallOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("r5PunPtrRefCastOk", "")] // V; raw C A4 removes the punned read's located Unsupported_Kd (S2-h17-h19), accepted early, FIRST A3a (O-614 (a))
    [InlineData("viaCarriedMixedBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("viaCarriedMixedTPOk", "viaCarriedMixedTPOk: var slot: raw/u8 = null")] // I, an abstract part
    [InlineData("placedUnstatedFirstBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("viaCarriedPinOk", "")] // V, every layer stated: f leaves at pin.p only what a admits
    [InlineData("viaParamQPinOk", "")] // V, no unstated layer
    public void ARawPunAddsNoReach(string form, string expected)
    {
        var c = MirBuildTest.Compile(PunSource(form));
        var problems = Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]).Order(StringComparer.Ordinal);
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", problems)}]");
    }

    // SPEC 15.6.4 and 15.6 Holders (M's raw-c ruling 70; A3a fold r5 row 6): st5 stores v through t, whose second part is d, a Tuple
    // five levels deep around a raw layer stating no Origin. W's punned reading of w's Loan against that layer's referent reached
    // storage the body does not own and kept y's Loan whole (Unowned's written.All) until raw C A4 deleted the pun rule; now nothing
    // past the raw layer is retained. d5Ok (d's raw element `h.1@raw`) and d5NoAddr (a null local in its place) are V: w may hold y's
    // Loan and is unused after `y = 5`; their three records each go, FIRST A4. d5Bad is I at 12:5 and 13:5 (st5 may store v through
    // t.0 into h.0, 15.6.4's per-argument retention, and h is read after `y = 5`); its 8:5 and 9:5 go, FIRST A4. Whole programs, their
    // LABEL comment lines left out.
    [Theory]
    [InlineData("d5Ok", "")] // V (S2-h2), FIRST A4 (ruling 70).
    [InlineData("d5NoAddr", "")] // V (S2-h2), FIRST A4 (ruling 70).
    [InlineData("d5Bad", "12:5; 13:5")] // I at 12:5 and 13:5 (15.6.4, 15.6 Live); 8:5 and 9:5 went, FIRST A4 (ruling 70).
    public void APunAtADeepRawLayerAddsNoReach(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(DeepRawForms[form])}]");

    // SPEC 5.2, 5.2.1 condition 5, 5.6 (C-457 R-c; OSF2's row 27 premise): C-457's peek, a volatile read of a ref's bits through a raw
    // pointer to it and then a follow of the ref through that pointer, is accepted. It does not observe Raw.readVolatile's NoStore row
    // (it is accepted without the row, as is its writeVolatile twin).
    [Fact]
    public void AVolatilePeekAtARefsBitsBeforeItsFollowIsAccepted()
    {
        var c = MirBuildTest.Compile(Prelude + "func peek(r: ref/i32) -> i32\n    var held: ref/i32 = r\n    var cell: raw/(ref/i32) = held@raw\n" +
            "    unsafe\n        let bits = Raw.readVolatile(cell@raw@raw/u64)\n        return (*cell)@follow\n");
        Assert.Empty(c.Binding.Issues);
        Assert.Empty(Problems(c, Analyze(c), Enum.GetValues<DiagnosticCode>()));
    }

    // Raw C A4's Stop 2 (the Middle's ruling 16; ruling 58 M3): `*(s@raw@raw/(ref/i32)) = y@ref` writes S's C-layout first Field p, so
    // W's designation judge (Designates' leading chain, SPEC 5.2) makes s.p a typed target holding y's Loan, read by `look(s.p)` after
    // `y = 2` (stop2Bad, 14:5); with the read first, stop2Ok is valid. stop2Bad is I at A4's text only (S1-h18 removes the raw write's
    // target at A3a); `SameStructure` alone would accept it before then, so A4 must not move either cell.
    [Fact]
    public void ATypedStoreAtALeadingFieldReachesItsHolder()
        => Assert.Equal("14:5", Cells(LeadingStoreForms));

    // A former pun form's program: a body read form over its shapes, or another form over its forms text's declarations.
    private static string PunSource(string form)
    {
        if (BodyReadForms.ContainsKey(form))
        {
            return BodyReadShapes + BodyRead(form) + "public func main() => ()\n";
        }

        foreach (var (forms, first) in new (string, string)[] { (PunForms, "func storePunBad("), (TierForms, "func eDecidedBesideRestedBad("), (CarriedForms, "func via"), (StatedForms, "func endOk(") })
        {
            if (forms.Contains($"func {form}(", StringComparison.Ordinal) || forms.Contains($"func {form}<", StringComparison.Ordinal))
            {
                return Prelude + forms[..forms.IndexOf(first, StringComparison.Ordinal)] + Form(forms, form);
            }
        }

        throw new ArgumentException(form, nameof(form));
    }

    // A body read form (BodyReadForms) as its function: the head (a `flag` for the forms that branch), kk, its `uniq` borrow r and spare
    // (a raw pointer holding r's Loan), then its statements.
    private static string BodyRead(string form)
        => $"func {form}(flag: bool)\n    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n{BodyReadForms[form]}\n";

    // Ruling 70's d5 programs (`artifacts/units/raw-c/a3a/r5-twins`, temp/m-a3a5/progs/d5-*), their LABEL comment lines left out.
    private static readonly Dictionary<string, string> DeepRawForms = new()
    {
        ["d5Ok"] = """
            func st5(t: uniq/((uniq/(ref/i32 during a) during b, uniq/((((((raw/(ref/i64 during k), i32), i32), i32), i32), i32)) during c)) during e, v: ref/i32 during a) => ()
            func inspect<T>(value: T) => ()

            func f5()
                var y: i32 = 2
                var z: i32 = 1
                var q: i64 = 3
                var h: (ref/i32, ref/i64) = (z@ref, q@ref)
                var w: ref/i32 = z@ref
                var d = (((((h.1@raw, 0), 1), 2), 3), 4)
                var t = (w@uniq, d@uniq)
                st5(t@uniq, y@ref)
                y = 5
                inspect(h)

            public func main() => f5()
            """,
        ["d5NoAddr"] = """
            func st5(t: uniq/((uniq/(ref/i32 during a) during b, uniq/((((((raw/(ref/i64 during k), i32), i32), i32), i32), i32)) during c)) during e, v: ref/i32 during a) => ()
            func inspect<T>(value: T) => ()

            func f5()
                var y: i32 = 2
                var z: i32 = 1
                var q: i64 = 3
                var h: (ref/i32, ref/i64) = (z@ref, q@ref)
                var w: ref/i32 = z@ref
                var n: raw/(ref/i64) = null
                var d = (((((n, 0), 1), 2), 3), 4)
                var t = (w@uniq, d@uniq)
                st5(t@uniq, y@ref)
                y = 5
                inspect(h)

            public func main() => f5()
            """,
        ["d5Bad"] = """
            func st5(t: uniq/((uniq/(ref/i32 during a) during b, uniq/((((((raw/(ref/i64 during k), i32), i32), i32), i32), i32)) during c)) during e, v: ref/i32 during a) => ()
            func inspect<T>(value: T) => ()

            func f5()
                var y: i32 = 2
                var z: i32 = 1
                var q: i64 = 3
                var h: (ref/i32, ref/i64) = (z@ref, q@ref)
                var d = (((((h.1@raw, 0), 1), 2), 3), 4)
                var t = (h.0@uniq, d@uniq)
                st5(t@uniq, y@ref)
                y = 5
                inspect(h)

            public func main() => f5()
            """,
    };
}
