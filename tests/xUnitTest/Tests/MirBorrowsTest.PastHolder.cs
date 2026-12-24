// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A5's W reads a holder past another at every layer of the key it was reached at (SPEC 15.6 Holders, 5.2, 5.7 Calls,
/// 15.6.4; the A5 value redesign's unit U3c, the owner's O-209 and O-230): each element is typed, punned or read nothing at each layer,
/// and a holder it writes takes the record of that layer's storage, not the Place Type of the Loan that reaches it (R4-M154 Revision 8
/// for an element that is no whole borrow); a call input's key is the called function's parameter key, so a layer its own Type
/// parameters' bindings hide adds no reach (TyCtxt.ParameterKey). The rows are the unit's coverage table, each labelled from SPEC (I
/// invalid, V valid), with the records the head gives (SPEC 23.1.2).</summary>
public sealed partial class MirBorrowsTest
{
    private static readonly Dictionary<string, string> PastHolderForms = new()
    {
        ["zPairLayerBad"] = """
            func usep<T>(p: raw/T) => ()
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakL(slot: uniq/((Option<uniq/(ref/i32 during q) during o>, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func zPairLayer()
                var z: i32 = 0
                var y: i32 = 1
                var b: [2 of ref/i32] = [z@ref, z@ref]
                let pb = b@raw
                unsafe
                    var h: (Option<uniq/(ref/i32)>, uniq/[2 of ref/i32]) = (.None, (*pb)@uniq)
                    sneakL(h@uniq, y@ref)
                    y = 5
                    look(b@ref)
            """,
        ["zPairLayerOk"] = """
            func usep<T>(p: raw/T) => ()
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakL(slot: uniq/((Option<uniq/(ref/i32 during q) during o>, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func zPairLayer()
                var z: i32 = 0
                var y: i32 = 1
                var b: [2 of ref/i32] = [z@ref, z@ref]
                let pb = b@raw
                unsafe
                    var h: (Option<uniq/(ref/i32)>, uniq/[2 of ref/i32]) = (.None, (*pb)@uniq)
                    sneakL(h@uniq, y@ref)
                    look(b@ref)
                    y = 5
            """,
        ["uNarrowBad"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakU(slot: uniq/((uniq/(ref/i32 during q) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func uNarrow()
                var z: i32 = 0
                var y: i32 = 1
                var x: [2 of ref/i32] = [z@ref, z@ref]
                var x2: [2 of ref/i32] = [z@ref, z@ref]
                let p = x@raw@raw/(ref/i32)
                unsafe
                    var h = ((*p)@uniq, x2@uniq)
                    sneakU(h@uniq, y@ref)
                    y = 5
                    look(x@ref)
            """,
        ["uDispBad"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakU(slot: uniq/((uniq/(ref/i32 during q) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func uDisp()
                var z: i32 = 0
                var y: i32 = 1
                var x: [2 of ref/i32] = [z@ref, z@ref]
                var x2: [2 of ref/i32] = [z@ref, z@ref]
                let p0 = x@raw@raw/(ref/i32)
                unsafe
                    let p = p0 + 1
                    var h = ((*p)@uniq, x2@uniq)
                    sneakU(h@uniq, y@ref)
                    y = 5
                    look(x@ref)
            """,
        ["uWideOk"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakUW(slot: uniq/((uniq/(ref/i32 during r) during o, Option<uniq/(Option<ref/i32 during q>) during o>)), y: ref/i32 during q) => ()
            func uWide()
                var z: i32 = 0
                var y: i32 = 1
                var x: [2 of ref/i32] = [z@ref, z@ref]
                let p = x@raw@raw/(ref/i32)
                unsafe
                    var h: (uniq/(ref/i32), Option<uniq/(Option<ref/i32>)>) = ((*p)@uniq, .None)
                    sneakUW(h@uniq, y@ref)
                    y = 5
                    look(x@ref)
            """,
        ["zAddrPairBad"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakP(slot: uniq/((uniq/(ref/i32 during q) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func zAddrPair()
                var z: i32 = 0
                var y: i32 = 1
                var a: ref/i32 = z@ref
                var b: [2 of ref/i32] = [z@ref, z@ref]
                let pa = a@raw
                let pb = b@raw
                unsafe
                    var h = ((*pa)@uniq, (*pb)@uniq)
                    sneakP(h@uniq, y@ref)
                    y = 5
                    look(b@ref)
            """,
        ["zAddrPairOk"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakP(slot: uniq/((uniq/(ref/i32 during q) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func zAddrPair()
                var z: i32 = 0
                var y: i32 = 1
                var a: ref/i32 = z@ref
                var b: [2 of ref/i32] = [z@ref, z@ref]
                let pa = a@raw
                let pb = b@raw
                unsafe
                    var h = ((*pa)@uniq, (*pb)@uniq)
                    sneakP(h@uniq, y@ref)
                    look(b@ref)
                    y = 5
            """,
        ["zAddrPairNoneOk"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakN(slot: uniq/((uniq/(Option<ref/i32 during q>) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func zAddrPairNone()
                var z: i32 = 0
                var y: i32 = 1
                var a2: Option<ref/i32> = .None
                var b: [2 of ref/i32] = [z@ref, z@ref]
                let pa = a2@raw
                let pb = b@raw
                unsafe
                    var h = ((*pa)@uniq, (*pb)@uniq)
                    sneakN(h@uniq, y@ref)
                    y = 5
                    look(b@ref)
            """,
        ["oriRefLeafOk"] = """
            func oriRefLeafOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let rw = w@uniq
                let n: u64 = 3
                let q = rw@follow@raw
                var c = func [n, q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["d4UniqRefLetOk"] = """
            func d4UniqRefLetOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var cell: u8 = 0
                let n: u64 = 3
                let r = cell@uniq
                var c = func [n, r] (v: raw/u8)
                    r@follow = 5
                c(spare)
                kk = 2
            """,
        ["d4NestVarBad"] = """
            func d4NestVarBad()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let q: raw/(ref/u8) = w@raw
                var inner = func [n, q] (v: raw/u8)
                    unsafe => *q = *q
                var outer = func [var inner@move] (v: raw/u8)
                    inner(v)
                outer(spare)
                kk = 2
            """,
        ["d4NestLetOk"] = """
            func d4NestLetOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let k: u64 = 5
                let q: raw/(ref/u8) = w@raw
                var inner = func [n, q] (v: raw/u8)
                    unsafe => *q = *q
                var outer = func [inner@move, var k] (v: raw/u8)
                    k = 4
                outer(spare)
                kk = 2
            """,
        ["d4AggGenOk"] = """
            func touchT<F>(t: uniq/(F, u8), v: raw/u8) => ()
            func d4AggGenOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let z8: u8 = 0
                let q: raw/(ref/u8) = w@raw
                let c = func [n, q] (v: raw/u8) => ()
                var t = (c@move, z8)
                touchT(t@uniq, spare)
                kk = 2
            """,
        ["d4AggGenUseOk"] = """
            func inspect<T>(value: ref/T) => ()
            func touchT<F>(t: uniq/(F, u8), v: raw/u8) => ()
            func d4AggGenUseOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let z8: u8 = 0
                let q: raw/(ref/u8) = w@raw
                let c = func [n, q] (v: raw/u8) => ()
                var t = (c@move, z8)
                touchT(t@uniq, spare)
                kk = 2
                inspect(w)
            """,
        ["aggGenShownBad"] = """
            func touchS<F>(t: uniq/(F, raw/(raw/u8)), v: raw/u8) => ()
            func aggGenShownBad()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var other: raw/u8 = null
                let n: u64 = 3
                let c = func [n] (v: raw/u8) => ()
                var t = (c@move, other@raw)
                touchS(t@uniq, spare)
                kk = 2
            """,
        ["letRefLeafOk"] = """
            func letRefLeafOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let q: raw/(ref/u8) = w@raw
                var c = func [n, q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["dDeepOk"] = """
            func usep<T>(p: raw/T) => ()
            func st(t: uniq/((raw/u32, uniq/(((((((((((((((((((((((((((((((((((((((((i32, i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32)) during c, uniq/((raw/u32, uniq/(((((((((((((((((((((((((((((((((((((((((i32, i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32), i32)) during c2)) during c3, raw/u8)) during e, v: ref/i32 during a) => ()
            func f(p: raw/u8)
                var value = 42
                var x = 1
                var r = (x@ref, 5)
                var n1 = ((((((((((((((((((((((((((((((((((((((((0, 0), 1), 2), 3), 4), 5), 6), 7), 8), 9), 10), 11), 12), 13), 14), 15), 16), 17), 18), 19), 20), 21), 22), 23), 24), 25), 26), 27), 28), 29), 30), 31), 32), 33), 34), 35), 36), 37), 38), 39)
                var n2 = ((((((((((((((((((((((((((((((((((((((((0, 0), 1), 2), 3), 4), 5), 6), 7), 8), 9), 10), 11), 12), 13), 14), 15), 16), 17), 18), 19), 20), 21), 22), 23), 24), 25), 26), 27), 28), 29), 30), 31), 32), 33), 34), 35), 36), 37), 38), 39)
                var d = (r.0@raw@raw/u32, n2@uniq)
                var t = (r.1@raw@raw/u32, n1@uniq, d@uniq, p)
                st(t@uniq, value@ref)
                value = 99
                let z = r
            """,
        ["uUniqBytesYBad"] = """
            func usep<T>(p: raw/T) => ()
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func usei(v: i32) => ()
            func g()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var y: i32 = 5
                var w: uniq/i32 = y@uniq
                keep2(w@raw@raw/(raw/(raw/u8)), spare)
                kk = 2
                usei(y)
            """,
        ["rAliasBorrowBad"] = """
            func usep<T>(p: raw/T) => ()
            func wa<U>(p: raw/U) => ()
            func g()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var a: raw/u8 = null
                var b: raw/u8 = null
                var m = a@uniq
                var h = b@uniq
                var x: (raw/(uniq/(raw/u8)), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                wa(x@raw)
                h@follow = spare
                kk = 2
            """,
        ["rAliasBorrowU64Bad"] = """
            func usep<T>(p: raw/T) => ()
            func wa<U>(p: raw/U) => ()
            func g()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var a: raw/u8 = null
                var b: raw/u8 = null
                var m = a@uniq
                var h = b@uniq
                var x: (raw/(uniq/(raw/u8)), raw/u64) = (m@raw, h@raw@raw/u64)
                wa(x@raw)
                h@follow = spare
                kk = 2
            """,
        ["rAliasBorrowNoEntryBad"] = """
            func usep<T>(p: raw/T) => ()
            func wa<U>(p: raw/U) => ()
            func g()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var b: raw/u8 = null
                var h = b@uniq
                var x: raw/(raw/(raw/u8)) = h@raw@raw/(raw/(raw/u8))
                wa(x@raw)
                h@follow = spare
                kk = 2
            """,
        ["rAliasBorrowNoCallOk"] = """
            func usep<T>(p: raw/T) => ()
            func wa<U>(p: raw/U) => ()
            func g()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var a: raw/u8 = null
                var b: raw/u8 = null
                var m = a@uniq
                var h = b@uniq
                var x: (raw/(uniq/(raw/u8)), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                h@follow = spare
                kk = 2
            """,
        ["rAliasCleanOk"] = """
            func usep<T>(p: raw/T) => ()
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func wa<U>(p: raw/U) => ()
            func g(out: raw/(raw/u8))
                var kk: u8 = 1
                var b: u8 = 0
                var m0: u8 = 0
                var m = m0@uniq
                var h = b@uniq
                var x: (raw/(uniq/u8), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                wa(x@raw)
                let r = kk@uniq
                h@follow = 5
                let z = r@follow
            """,
        ["rAliasCleanBad"] = """
            func usep<T>(p: raw/T) => ()
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func wa<U>(p: raw/U) => ()
            func g(out: raw/(raw/u8))
                var kk: u8 = 1
                keep(out, kk@raw)
                var b: u8 = 0
                var m0: u8 = 0
                var m = m0@uniq
                var h = b@uniq
                var x: (raw/(uniq/u8), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                wa(x@raw)
                let r = kk@uniq
                h@follow = 5
                let z = r@follow
            """,
        ["rAliasCleanNoEntryBad"] = """
            func usep<T>(p: raw/T) => ()
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func wa<U>(p: raw/U) => ()
            func g(out: raw/(raw/u8))
                var kk: u8 = 1
                keep(out, kk@raw)
                var b: u8 = 0
                var h = b@uniq
                var x: raw/(raw/(raw/u8)) = h@raw@raw/(raw/(raw/u8))
                wa(x@raw)
                let r = kk@uniq
                h@follow = 5
                let z = r@follow
            """,
        ["rAliasCleanNoCallOk"] = """
            func usep<T>(p: raw/T) => ()
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func wa<U>(p: raw/U) => ()
            func g(out: raw/(raw/u8))
                var kk: u8 = 1
                keep(out, kk@raw)
                var b: u8 = 0
                var m0: u8 = 0
                var m = m0@uniq
                var h = b@uniq
                var x: (raw/(uniq/u8), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                let r = kk@uniq
                h@follow = 5
                let z = r@follow
            """,
        ["hPunWriteOk"] = """
            func usep<T>(p: raw/T) => ()
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func wa<U>(p: raw/U) => ()
            func put(p: raw/u8, v: u8) => ()
            func g(out: raw/(raw/u8))
                var kk: u8 = 1
                keep(out, kk@raw)
                var b: u8 = 0
                var m0: u8 = 0
                var m = m0@uniq
                var h: raw/u8 = b@raw
                var x: (raw/(uniq/u8), raw/(raw/(raw/u8))) = (m@raw, h@raw@raw/(raw/(raw/u8)))
                wa(x@raw)
                let r = kk@uniq
                put(h, 5)
                let z = r@follow
            """,
        ["n13ParamBad"] = """
            func stashO(slot: raw/(raw/(raw/u8)), own: uniq/(raw/(raw/u8)) during o, value: raw/u8) => ()
            func n13ParamBad()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var hop2: raw/(raw/u8) = null
                let rh = hop2@uniq
                stashO(rh@follow@raw, rh, spare)
                kk = 2
            """,
        ["n13ParamOk"] = """
            func stashO1(slot: raw/(raw/u8), own: uniq/(raw/u8) during o, value: raw/u8) => ()
            func n13ParamOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var hop2: raw/u8 = null
                let rh = hop2@uniq
                stashO1(rh@follow@raw, rh, spare)
                kk = 2
            """,
        ["n13LensBad"] = """
            struct Lens2 {source}
                internal let loan: Loan<uniq/(raw/(raw/u8)) during source>
                internal let at: raw/(raw/(raw/u8))
                internal init(target: uniq/(raw/(raw/u8)) during source)
                    self.at = target@follow@raw
                    self.loan = Loan.init(target)
            func stashL(lens: uniq/Lens2, value: raw/u8) => ()
            func n13LensBad()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var hop2: raw/(raw/u8) = null
                var lens = Lens2.init(target: hop2@uniq)
                stashL(lens@uniq, spare)
                kk = 2
            """,
        ["n13LensSharedOk"] = """
            struct Lens2 {source}
                internal let loan: Loan<uniq/(raw/(raw/u8)) during source>
                internal let at: raw/(raw/(raw/u8))
                internal init(target: uniq/(raw/(raw/u8)) during source)
                    self.at = target@follow@raw
                    self.loan = Loan.init(target)
            func stashS(lens: ref/Lens2, value: raw/u8) => ()
            func n13LensSharedOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var hop2: raw/(raw/u8) = null
                var lens = Lens2.init(target: hop2@uniq)
                stashS(lens@ref, spare)
                kk = 2
            """,
        ["uNarrowTwoBad"] = """
            func look(a: ref/[2 of ref/i32 during k]) => ()
            func sneakU(slot: uniq/((uniq/(ref/i32 during q) during o, uniq/([2 of ref/i32 during r]) during o)), y: ref/i32 during q) => ()
            func uNarrowTwo()
                var z: i32 = 0
                var y: i32 = 1
                var y2: i32 = 2
                var x: [2 of ref/i32] = [z@ref, z@ref]
                var x2: [2 of ref/i32] = [z@ref, z@ref]
                var u: [2 of ref/i32] = [z@ref, z@ref]
                var u2: [2 of ref/i32] = [z@ref, z@ref]
                let p = x@raw@raw/(ref/i32)
                let pu = u@raw@raw/(ref/i32)
                unsafe
                    var h = ((*p)@uniq, x2@uniq)
                    sneakU(h@uniq, y@ref)
                    var h2 = ((*pu)@uniq, u2@uniq)
                    sneakU(h2@uniq, y2@ref)
                    y = 5
                    y2 = 6
                    look(x@ref)
                    look(u@ref)
            """,
        ["zIntMixBad"] = """
            func sneakI(slot: raw/((raw/(raw/u8), raw/u8)), value: raw/u8) => ()
            func zIntMixBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let n: usize = 64
                var h: (raw/(raw/u8), raw/u8) = (n@raw/(raw/u8), null)
                sneakI(h@raw, spare)
                kk = 2
            """,
        ["zIntMixOk"] = """
            func sneakI1(slot: raw/((raw/u8, raw/u8)), value: raw/u8) => ()
            func zIntMixOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let n: usize = 64
                var h: (raw/u8, raw/u8) = (n@raw/u8, null)
                sneakI1(h@raw, spare)
                kk = 2
            """,
        ["lBorrowRefBad"] = """
            func sneakU(slot: uniq/(uniq/(raw/(raw/u8)) during o), value: raw/u8) => ()
            func lBorrowRefBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var y: i32 = 5
                var w = y@ref
                let p = w@raw@raw/(raw/(raw/u8))
                unsafe
                    var h = (*p)@uniq
                    sneakU(h@uniq, spare)
                    kk = 2
                let done = 0
            """,
        ["lBorrowScalarPartBad"] = """
            func sneakU(slot: uniq/(uniq/(raw/(raw/u8)) during o), value: raw/u8) => ()
            func lBorrowScalarPartBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var y: i32 = 5
                var w = (7@u64, y@ref)
                let p = w@raw@raw/(raw/(raw/u8))
                unsafe
                    var h = (*p)@uniq
                    sneakU(h@uniq, spare)
                    kk = 2
                let done = 0
            """,
        ["lBorrowRefTypedNoPun"] = """
            func sneakU(slot: uniq/(uniq/(raw/(raw/u8)) during o), value: raw/u8) => ()
            func lBorrowRefTypedNoPun()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: raw/(raw/u8) = null
                let p = w@raw
                unsafe
                    var h = (*p)@uniq
                    sneakU(h@uniq, spare)
                    kk = 2
                let done = 0
            """,
        ["lBorrowRefOk"] = """
            func sneakU1(slot: uniq/(uniq/(raw/u8) during o), value: raw/u8) => ()
            func lBorrowRefOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var y: i32 = 5
                var w = y@ref
                let p = w@raw@raw/(raw/u8)
                unsafe
                    var h = (*p)@uniq
                    sneakU1(h@uniq, spare)
                    kk = 2
                let done = 0
            """,
        ["kPastRawRefOk"] = """
            func keep1(slot: raw/(raw/u8), value: raw/u8) => ()
            func kPastRawRefOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var y: i32 = 5
                var h = y@ref
                var p: raw/(ref/i32) = h@raw
                keep1(p@raw@raw/(raw/u8), spare)
                kk = 2
            """,
        ["otherOriginNullOk"] = """
            func stO(t: uniq/(raw/(ref/i32 during a)), v: ref/i64 during b) => ()
            func otherOriginNullOk()
                var y: i64 = 2
                var c2: raw/(ref/i32) = null
                stO(c2@uniq, y@ref)
                y = 5
            """,
        ["otherOriginNullBad"] = """
            func stO2(t: uniq/(raw/(ref/i32 during a)), v: ref/i32 during a) => ()
            func otherOriginNullBad()
                var y: i32 = 2
                var c2: raw/(ref/i32) = null
                stO2(c2@uniq, y@ref)
                y = 5
            """,
        ["otherOriginOwnPtrOk"] = """
            func stO(t: uniq/(raw/(ref/i32 during a)), v: ref/i64 during b) => ()
            func otherOriginOwnPtrOk()
                var x: i32 = 1
                var y: i64 = 2
                var cell: ref/i32 = x@ref
                var c2 = cell@raw
                stO(c2@uniq, y@ref)
                y = 5
            """,
        ["otherOriginChainBad"] = """
            func stO(t: uniq/(raw/(ref/i32 during a)), v: ref/i64 during b) => ()
            func otherOriginChainBad()
                var x: i32 = 1
                var y: i64 = 2
                var cell: ref/i32 = x@ref
                var c2 = cell@raw
                stO(c2@uniq, y@ref)
                x = 5
            """,
        ["keepHalfOk"] = """
            func keepH<T>(slot: raw/(raw/T), value: raw/u8) => ()
            func twoLayersHalf(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keepH(hop@raw, w@raw@raw/u8)
                y@follow = 5
            """,
        ["keepShownBad"] = """
            func keepS<T>(slot: raw/(raw/(raw/T)), value: raw/T) => ()
            func twoLayersShown(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keepS(hop@raw, w@raw@raw/u8)
                y@follow = 5
            """,
        ["gHidOwnPtrOk"] = """
            func keepG<T>(slot: raw/(raw/T), value: raw/u8) => ()
            func gHidOwnPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keepG(hop@raw, spare)
                kk = 2
            """,
        ["gShownOwnPtrBad"] = """
            func keepG2<T>(slot: raw/(raw/(raw/T)), value: raw/u8) => ()
            func gShownOwnPtrBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keepG2(hop@raw, spare)
                kk = 2
            """,
        ["keepTHopUsedOk"] = """
            func usepp(p: raw/(raw/u8)) => ()
            func keepT<T>(slot: raw/T, value: raw/u8) => ()
            func twoLayersTHopUsed(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keepT(hop@raw, w@raw@raw/u8)
                y@follow = 5
                usepp(hop)
            """,
        ["twoLayersBad"] = """
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func twoLayers(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keep2(hop@raw, w@raw@raw/u8)
                y@follow = 5
            """,
        ["twoLayersUsedOk"] = """
            func inspect<T>(value: ref/T) => ()
            func keep3(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func twoLayersUsed(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: raw/(raw/u8) = cell@raw
                keep3(hop@raw, w@raw@raw/u8)
                y@follow = 5
                inspect(hop)
                inspect(cell)
            """,
        ["zUniqPastEnumHOk"] = """
            func usep<T>(p: raw/T) => ()
            func viaU(slot: raw/(uniq/((raw/u8, Option<raw/(raw/u8)>)) during o), value: raw/u8) => ()
            func zUniqPastEnumHOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: raw/u8 = null
                var h: (raw/u64, raw/u64, raw/u64) = (x@raw@raw/u64, null, null)
                let p = h@raw@raw/((raw/u8, Option<raw/(raw/u8)>))
                unsafe
                    var g = (*p)@uniq
                    viaU(g@raw, spare)
                    kk = 2
                    usep(h.0)
            """,
        ["zUniqPastRefHOk"] = """
            func usep<T>(p: raw/T) => ()
            func viaB(slot: raw/(uniq/((raw/u8, ref/u64 during k)) during o), value: raw/u8) => ()
            func zUniqPastRefHOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: raw/u8 = null
                var h: (raw/u64, raw/u64, raw/u64) = (x@raw@raw/u64, null, null)
                let p = h@raw@raw/((raw/u8, ref/u64))
                unsafe
                    var g = (*p)@uniq
                    viaB(g@raw, spare)
                    kk = 2
                    usep(h.0)
            """,
        ["zUniqPastTupBad"] = """
            func usep<T>(p: raw/T) => ()
            func viaT(slot: raw/(uniq/((raw/u8, u64)) during o), value: raw/u8) => ()
            func zUniqPastTupBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: raw/u8 = null
                var h: (raw/u64, raw/u64, raw/u64) = (x@raw@raw/u64, null, null)
                let p = h@raw@raw/((raw/u8, u64))
                unsafe
                    var g = (*p)@uniq
                    viaT(g@raw, spare)
                    kk = 2
                    usep(h.0)
            """,
        ["cloVarPtrU8Bad"] = """
            func cloVarPtrU8Bad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: raw/u8 = null
                var c = func [var m] (v: raw/u8)
                    m = v
                c(spare)
                kk = 2
            """,
        ["cloVarPtrU8CellBad"] = """
            func cloVarPtrU8CellBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var cell: u8 = 0
                let m: raw/u8 = cell@raw
                var c = func [var m] (v: raw/u8)
                    m = v
                c(spare)
                kk = 2
            """,
        ["cloVarPtrU8NullWriteBad"] = """
            func cloVarPtrU8NullWriteBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: raw/u8 = null
                var c = func [var m] (v: raw/u8)
                    m = null
                c(spare)
                kk = 2
            """,
        ["cloVarPtrU8OtherVarBad"] = """
            func cloVarPtrU8OtherVarBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: raw/u8 = null
                var n: i32 = 0
                var c = func [var m, var n] (v: raw/u8)
                    n += 1
                c(spare)
                kk = 2
            """,
        ["cloVarPtrU8SharedOk"] = """
            func usep(p: raw/u8) => ()
            func cloVarPtrU8SharedOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: raw/u8 = null
                var c = func [var m] (v: raw/u8)
                    usep(m)
                c(spare)
                kk = 2
            """,
        ["cloVarI32Ok"] = """
            func cloVarI32Ok()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var n: i32 = 0
                var c = func [var n] (v: raw/u8)
                    n += 1
                c(spare)
                kk = 2
            """,
        ["cloVarPtrU8NullArgOk"] = """
            func cloVarPtrU8NullArgOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: raw/u8 = null
                var c = func [var m] (v: raw/u8)
                    m = v
                c(null)
                kk = 2
            """,
        ["cloVarTupPtrU8Bad"] = """
            func cloVarTupPtrU8Bad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let m: (raw/u8, i32) = (null, 0)
                var c = func [var m] (v: raw/u8)
                    m = (v, 1)
                c(spare)
                kk = 2
            """,
        ["tupParamPtrU8Ok"] = """
            func viaTup(t: uniq/((raw/u8, i32)), v: raw/u8) => ()

            func tupParamPtrU8Ok()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (raw/u8, i32) = (null, 0)
                viaTup(t@uniq, spare)
                kk = 2
            """,
        ["enumPayloadPtrU8Bad"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func viaSlot(s: uniq/Slot, v: raw/u8) => ()

            func enumPayloadPtrU8Bad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s: Slot = .Has(null)
                viaSlot(s@uniq, spare)
                kk = 2
            """,
        ["enumPayloadPtrU8Ok"] = """
            func viaRaw(s: uniq/(raw/u8), v: raw/u8) => ()

            func enumPayloadPtrU8Ok()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s: raw/u8 = null
                viaRaw(s@uniq, spare)
                kk = 2
            """,
        ["r4MixHopBad"] = """
            func keep2m(slot: raw/((raw/(raw/u8), raw/u8)), value: raw/u8) => ()

            func mixHop(y: uniq/i32)
                let w = y@follow@ref
                var cell: raw/u8 = null
                var hop: (raw/(raw/u8), raw/u8) = (cell@raw, null)
                keep2m(hop@raw, w@raw@raw/u8)
                y@follow = 5
            """,
        ["r4MixHopOk"] = """
            func keep1m(slot: raw/((raw/u8, raw/u8)), value: raw/u8) => ()

            func mixHopOne(y: uniq/i32)
                let w = y@follow@ref
                var hop: (raw/u8, raw/u8) = (null, null)
                keep1m(hop@raw, w@raw@raw/u8)
                y@follow = 5
            """,
        ["xMixDeclBad"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func viaMixD(t: uniq/((raw/u8, Slot)), v: raw/u8) => ()

            func xMixDeclBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (raw/u8, Slot) = (null, .Has(null))
                viaMixD(t@uniq, spare)
                kk = 2
            """,
        ["xMixDeclOtherOk"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func viaMixD(t: uniq/((raw/u8, Slot)), v: raw/u8) => ()

            func xMixDeclOtherOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: u8 = 3
                let o: raw/u8 = other@raw
                var t: (raw/u8, Slot) = (null, .Has(null))
                viaMixD(t@uniq, o)
                kk = 2
            """,
        ["xMixRawOk"] = """
            func viaMixR(t: uniq/((raw/u8, raw/u8)), v: raw/u8) => ()

            func xMixRawOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (raw/u8, raw/u8) = (null, null)
                viaMixR(t@uniq, spare)
                kk = 2
            """,
        ["xRawDeclBad"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func viaSlotP(s: raw/Slot, v: raw/u8) => ()

            func xRawDeclBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s: Slot = .Has(null)
                viaSlotP(s@raw, spare)
                kk = 2
            """,
        ["xSharedDeclOk"] = """
            enum Slot
                Has(raw/u8)
                Empty

            func viaSlotR(s: ref/Slot, v: raw/u8) => ()

            func xSharedDeclOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s: Slot = .Has(null)
                viaSlotR(s@ref, spare)
                kk = 2
            """,
        ["letRefLeafVarOtherOk"] = """
            func letRefLeafVarOtherOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let q: raw/(ref/u8) = w@raw
                var c = func [var n, q] (v: raw/u8)
                    n = 4
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["letRefLeafXUseOk"] = """
            func useu8(x: u8) => ()
            func letRefLeafXUseOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let q: raw/(ref/u8) = w@raw
                var c = func [n, q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
                useu8(x)
            """,
        ["cloLetU64NoUseOk"] = """
            func cloLetU64NoUseOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var z: u64 = 0
                let q: raw/u64 = z@raw
                var c = func [q] (v: raw/u8)
                    unsafe => *q = 0@u64
                c(spare)
                kk = 2
            """,
        ["cloLetPtrU8ThroughU"] = """
            func cloLetPtrU8ThroughU()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var cell: u8 = 0
                let m: raw/u8 = cell@raw
                var c = func [m] (v: raw/u8)
                    unsafe => *m = 0
                c(spare)
                kk = 2
            """,
        ["cloLetRefMkSharedOk"] = """
            func inspect<T>(value: ref/T) => ()
            func mkq() -> raw/(ref/u8) => null
            func cloLetRefMkSharedOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let q: raw/(ref/u8) = mkq()
                let c = func [q] (v: raw/u8)
                    unsafe => inspect(*q)
                c(spare)
                kk = 2
            """,
        ["cloLetTupPtrBad"] = """
            func cloLetTupPtrBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var pr: (ref/u8, raw/u8) = (x@ref, null)
                let q: raw/((ref/u8, raw/u8)) = pr@raw
                var c = func [q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["cloLetTupU64Ok"] = """
            func cloLetTupU64Ok()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var pr: (ref/u8, u64) = (x@ref, 0)
                let q: raw/((ref/u8, u64)) = pr@raw
                var c = func [q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["cloLetUniqPtrBad"] = """
            func cloLetUniqPtrBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var hop: raw/u8 = null
                var w2: uniq/(raw/u8) = hop@uniq
                let q: raw/(uniq/(raw/u8)) = w2@raw
                var c = func [q] (v: raw/u8)
                    unsafe => (*q)@follow = null
                c(spare)
                kk = 2
            """,
        ["cloLetRefPtrOk"] = """
            func cloLetRefPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var hop: raw/u8 = null
                var w2: ref/(raw/u8) = hop@ref
                let q: raw/(ref/(raw/u8)) = w2@raw
                var c = func [q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["cloVarRefBad"] = """
            func cloVarRefBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let q: raw/(ref/u8) = w@raw
                var c = func [n, var q] (v: raw/u8)
                    unsafe => *q = *q
                c(spare)
                kk = 2
            """,
        ["cloLetVarSameTypeBad"] = """
            func cloLetVarSameTypeBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let q: raw/(ref/u8) = w@raw
                let q2: raw/(ref/u8) = w@raw
                var c = func [q, var q2] (v: raw/u8)
                    unsafe => *q2 = *q2
                c(spare)
                kk = 2
            """,
        ["nestUniqLetBad"] = """
            func nestUniqLetBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let q: raw/(ref/u8) = w@raw
                var c = func [q] (v: raw/u8)
                    unsafe => *q = *q
                let cu = c@uniq
                var d = func [cu@move] (v: raw/u8)
                    cu(v)
                d(spare)
                kk = 2
            """,
        ["cloLetPtrPtrU8ThroughBad"] = """
            func cloLetPtrPtrU8ThroughBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var hop: raw/u8 = null
                let m: raw/(raw/u8) = hop@raw
                var c = func [m] (v: raw/u8)
                    unsafe => *m = null
                c(spare)
                kk = 2
            """,
        ["d4NestLetInnerVarOk"] = """
            func d4NestLetInnerVarOk()
                var kk: u8 = 1
                let rk = kk@uniq
                var spare: raw/u8 = rk@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let n: u64 = 3
                let k: u64 = 5
                let q: raw/(ref/u8) = w@raw
                var inner = func [n, var q] (v: raw/u8)
                    unsafe => *q = *q
                var outer = func [inner@move, var k] (v: raw/u8)
                    k = 4
                outer(spare)
                kk = 2
            """,
        ["letU64ParamSharedOk"] = """
            func useu(z: u64) => ()
            func letU64ParamSharedOk(pz: raw/u64)
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let q: raw/u64 = pz
                let c = func [q] (v: raw/u8)
                    unsafe => useu(*q)
                c(spare)
                kk = 2
            """,
        ["letTupEnvOk"] = """
            func letTupEnvOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var x: u8 = 0
                var w: ref/u8 = x@ref
                let t: (raw/(ref/u8), u64) = (w@raw, 0)
                var c = func [t] (v: raw/u8)
                    unsafe => *(t.0) = *(t.0)
                c(spare)
                kk = 2
            """,
        ["cloResultLetBad"] = """
            func cloResultLetBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let mk = func [] ()
                    let q: raw/u64 = Raw.allocate<u64>(1)
                    return func [q] (v: raw/u8)
                        unsafe => *q = 0@u64
                var c = mk()
                c(spare)
                kk = 2
            """,
        ["cloResultLetSharedBad"] = """
            func useu(z: u64) => ()
            func cloResultLetSharedBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let mk = func [] ()
                    let q: raw/u64 = Raw.allocate<u64>(1)
                    return func [q] (v: raw/u8)
                        unsafe => useu(*q)
                let c = mk()
                c(spare)
                kk = 2
            """,
    };

    // The coverage table's rows (U3c; the state file a5v-u3c-state.md, sections 1 and 4; its implementation review's rows). Not rows
    // here, since no row asserts an invalid program's acceptance: the two environment rows the Front's A5-F builds (an environment's
    // raw layers stated) and a holder whose address a hidden binding carries, written with the
    // record of its own storage Type (the owner's O-312 (a); a Binding fact), each a PLAN row of its unit. PLAN G785's rows
    // (a5v-r3ref-state.md): past a holder through a borrow layer, a punned read over a reference's or an `owner` Scalar's bytes reaches
    // storage the body does not own. PLAN G941's rows (artifacts/units/g941 labels.md, from SPEC 5.7 Calls, 15.6.4, 15.8.2 and the
    // owner's O-254 Q1 D): a `let` environment binding of the call receiver's referent, at any depth by value, is never written by the
    // call, so no own pointer of the call is stored there (rule L; cloLetRefPtrOk, rejected before); S2-h3 removes that store at a
    // `var` binding, a binding past another exclusive layer and a Closure's result too (the rows FIRST A2 below).
    [Theory]
    [InlineData("zPairLayerBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder; a write through it retains nothing), FIRST raw C A3a (P-e)
    [InlineData("zPairLayerOk", "")] // V
    [InlineData("uNarrowBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder; a write through it retains nothing), FIRST raw C A3a (P-e)
    [InlineData("uDispBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder; a write through it retains nothing), FIRST raw C A3a (P-e)
    [InlineData("uWideOk", "")] // V
    [InlineData("zAddrPairBad", "")] // V by S1-h18 and S2-h5 (the stored raw pointer carries no Loan and no address), FIRST raw C A3a (P-e)
    [InlineData("zAddrPairOk", "")] // V
    [InlineData("zAddrPairNoneOk", "")] // V by S1-h18 and S2-h5 (the stored raw pointer carries no Loan and no address), FIRST raw C A3a (P-e)
    [InlineData("oriRefLeafOk", "")] // V
    [InlineData("d4UniqRefLetOk", "")] // V
    [InlineData("d4NestVarBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("d4NestLetOk", "")] // V
    [InlineData("d4AggGenOk", "")] // V
    [InlineData("d4AggGenUseOk", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("aggGenShownBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("letRefLeafOk", "")] // V
    [InlineData("dDeepOk", "")] // V by S2-h13 (d's and t's raw/u32 layers carry no Loan), FIRST A3b: the records at d and n1 went
    [InlineData("uUniqBytesYBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("rAliasBorrowBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("rAliasBorrowU64Bad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("rAliasBorrowNoEntryBad", "")] // V by SPEC; rejected as on dev (valid by O-230); not reached by this unit
    [InlineData("rAliasBorrowNoCallOk", "")] // V
    [InlineData("rAliasCleanOk", "")] // V
    [InlineData("rAliasCleanBad", "")] // V
    [InlineData("rAliasCleanNoEntryBad", "")] // V
    [InlineData("rAliasCleanNoCallOk", "")] // V
    [InlineData("hPunWriteOk", "")] // V
    [InlineData("n13ParamBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("n13ParamOk", "")] // V
    [InlineData("n13LensBad", "")] // V from raw C B1b (S2-h2, h3, h4), a named move from `kk = 2`: stashL's raw value retains nothing, Lens2's raw layers are no borrow, and their unstated inner layers reach no storage the body does not own
    [InlineData("n13LensSharedOk", "")] // V
    [InlineData("uNarrowTwoBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder; a write through it retains nothing), FIRST raw C A3a (P-e: both records)
    [InlineData("zIntMixBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("zIntMixOk", "")] // V
    [InlineData("lBorrowRefBad", "")] // V by S2-h2 (a raw layer is no borrow in an argument or in what may retain it), a named move from `kk = 2` at raw C A4 (G8; the pun rule is gone, S2-h17-h19): its twin lBorrowRefTypedNoPun is accepted, FIRST A4
    [InlineData("lBorrowScalarPartBad", "")] // V, as lBorrowRefBad over an owner Scalar's bytes, a named move from `kk = 2` at raw C A4 (G8), FIRST A4
    [InlineData("lBorrowRefTypedNoPun", "")] // V (S2-h2; S1: a borrow through a raw pointer makes no storage retain anything), lBorrowRefBad's twin with a typed raw Place in place of the pun (raw C A4 G8); must not move
    [InlineData("lBorrowRefOk", "")] // V, only a u8 is stored through the row
    [InlineData("kPastRawRefOk", "")] // V, p retains spare, not used after; h is not reached
    [InlineData("otherOriginNullOk", "")] // V by SPEC: the call's own pointer at c2's layer stores a ref/i32 during a, which v is not; accepted: stO's entry for that storage (G935's rule R, which rule 4 reads) no longer retains v
    [InlineData("otherOriginNullBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("otherOriginOwnPtrOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("otherOriginChainBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("keepHalfOk", "")] // V, the owner's O-353 (a): hop's layer raw/T is shown, its pointee T's binding adds no reach
    [InlineData("keepShownBad", "")] // V from the window (S2-h3, ST-1): the old twoLayers shape, with no later use of hop or cell, FIRST A2.
    [InlineData("gHidOwnPtrOk", "")] // V, as keepHalfOk
    [InlineData("gShownOwnPtrBad", "")] // V from the window (S2-h3, ST-1): the old twoLayers shape, with no later use of hop or cell, FIRST A2.
    [InlineData("keepTHopUsedOk", "")] // V by the owner's O-353 (a); accepted from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A, which gave hop keepT<raw/(raw/u8)>'s instantiated Own record at the first step)
    [InlineData("twoLayersUsedOk", "")] // V by SPEC 15.6, 15.6.4: neither argument names an Origin, so nothing is passed (15.6.4's example until rule R)
    [InlineData("twoLayersBad", "")] // V from the window (S2-h3, ST-1): the old twoLayers shape, with no later use of hop or cell, FIRST A2.
    [InlineData("zUniqPastEnumHOk", "")] // V: through a borrow layer a non-punnable referent designates nothing at h
    [InlineData("zUniqPastRefHOk", "")] // V, the same
    [InlineData("zUniqPastTupBad", "")] // V from B1a (S2-h3: a raw argument retains nothing; S1-h12 removes rule A)
    [InlineData("cloVarPtrU8Bad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloVarPtrU8CellBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloVarPtrU8NullWriteBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloVarPtrU8OtherVarBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloVarTupPtrU8Bad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloVarPtrU8SharedOk", "")] // V, a Shared call writes nothing past ref/Self
    [InlineData("cloVarI32Ok", "")] // V, an environment with no raw layer
    [InlineData("cloVarPtrU8NullArgOk", "")] // V, nothing carries r's Loan into the call
    [InlineData("tupParamPtrU8Ok", "")] // V, a parameter's own Tuple layer: past it only a u8 (15.6.4 oneLayer; Binding's entry is the bound)
    [InlineData("enumPayloadPtrU8Bad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("enumPayloadPtrU8Ok", "")] // V, a parameter's own layer (15.6.4 oneLayer)
    [InlineData("r4MixHopBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("r4MixHopOk", "")] // V, its twin: past hop.0 only a u8
    [InlineData("xMixDeclBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("xMixDeclOtherOk", "")] // V, its control: the argument addresses `other`
    [InlineData("xMixRawOk", "")] // V, the key of one kind: both layers the parameter's own, pointees u8 (oneLayer)
    [InlineData("xRawDeclBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("xSharedDeclOk", "")] // V, the same past a shared borrow: no write authority past ref (5.2.1 condition 3)
    [InlineData("letRefLeafVarOtherOk", "")] // V, G941: another `var` binding beside the `let` q changes nothing
    [InlineData("letRefLeafXUseOk", "")] // V, x is only read through w
    [InlineData("cloLetU64NoUseOk", "")] // V, z past q's `let` layer is not used after
    [InlineData("cloLetPtrU8ThroughU", "")] // V, the same through a raw/u8 binding m
    [InlineData("cloLetRefMkSharedOk", "")] // V, a Shared call writes nothing (7.7.3)
    [InlineData("cloLetTupPtrBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloLetTupU64Ok", "")] // V, past q only a u64 beside the reference
    [InlineData("cloLetUniqPtrBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloLetRefPtrOk", "")] // V, rule L: q is no layer the call writes, and past w2's shared layer it writes nothing (rejected before: var hop, kk = 2)
    [InlineData("cloVarRefBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloLetVarSameTypeBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("nestUniqLetBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloLetPtrPtrU8ThroughBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("d4NestLetInnerVarOk", "")] // V, outer cannot call its `let inner` Exclusively, so inner's `var q` is not written
    [InlineData("letU64ParamSharedOk", "")] // V, a Shared call
    [InlineData("letTupEnvOk", "")] // V, t.0 in a `let` Tuple binding; w not used after
    [InlineData("cloResultLetBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("cloResultLetSharedBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    public void TheReadingKeyPastAHolderReadsEveryLayer(string form, string expected)
    {
        var c = MirBuildTest.Compile(PastHolderForms[form] + "\npublic func main() => ()\n");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }
}
