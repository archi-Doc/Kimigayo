// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A5's holders are the locals a Loan can reach (SPEC 15.6 Holders: a holder carries the Loans of the values stored in every
/// part of it; the A5 value redesign's unit U6): a local whose Type holds no Loan is a holder once a pointer the body formed may write
/// it, through an address of it, of an element or a Field (15.6 Addresses), or a raw pointer or a call result carrying an exclusive
/// Loan on it (15.6.3, 15.6.4); a store through that pointer lands there, a punned one over its Scalars included (5.2), and its Loans
/// live while the local or a pointer addressing it is used. A shared borrow writes nothing (5.2.1 condition 3), and a raw layer
/// whose pointee holds no Loan stores none (5.7 Calls). The rows are the unit's coverage table, each labelled from SPEC (I invalid, V
/// valid; P3: RESULT.md batch 1's settled label), the record each invalid one gives (SPEC 23.1.2); the valid rows marked fail-before
/// were rejected only by R4-M120's untracked rule, which sent the store to storage the body does not own. A local a store gives a value
/// read from a holder is one too, whatever its Type (15.6 Holders: "A value read, Copied or Moved from a part carries every Loan the
/// holder carries"; rule H, MirBorrows.Holders' Flowing).</summary>
public sealed partial class MirBorrowsTest
{
    private const string ExposedShapes = "func usep<T>(p: raw/T) => ()\n";

    private static readonly Dictionary<string, string> ExposedForms = new()
    {
        ["fScalarLetPtrOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fScalarLetPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let w: u64 = 3
                let p = w@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fScalarVarPtrOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fScalarVarPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let p = w@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fScalarUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fScalarUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let w: u64 = 3
                let p = w@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                let z = w
            """,
        ["fScalarPtrUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fScalarPtrUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let w: u64 = 3
                let p = w@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                usep(p)
            """,
        ["eStorageEndOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func eStorageEndOk()
                var w: u64 = 3
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                keep(w@raw@raw/(raw/u8), spare)
                kk = 2
            """,
        ["eStorageEndBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func eStorageEndBad()
                var w: u64 = 3
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                keep(w@raw@raw/(raw/u8), spare)
                kk = 2
                let z = w
            """,
        ["fElemPtrNoSliceOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fElemPtrNoSliceOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let p = values[0]@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fElemUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fElemUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let p = values[0]@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                let z = values[1]
            """,
        ["fWholePtrLetOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fWholePtrLetOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let p = values@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fWholeUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fWholeUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let p = values@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                let z = values[1]
            """,
        ["fTupleScalarPtrOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fTupleScalarPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let t = (3@u64, 4@u64)
                let p = t@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fTupleUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fTupleUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let t = (3@u64, 4@u64)
                let p = t@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                let z = t.1
            """,
        ["fStructScalarPtrOk"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fStructScalarPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let s = Pt.init()
                let p = s@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fFieldPtrOk"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fFieldPtrOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = Pt.init()
                let p = s.b@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fStructUsedAfterBad"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fStructUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = Pt.init()
                let p = s.b@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                let z = s.a
            """,
        ["fUniqScalarRawOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fUniqScalarRawOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let r2 = w@uniq
                let q = r2@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
            """,
        ["fUniqScalarRawBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fUniqScalarRawBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let r2 = w@uniq
                let q = r2@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
                let z = w
            """,
        ["qElemUniqOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func qElemUniqOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var values = [2 of 3@u64]
                let e = values[1]@uniq
                let q = e@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
            """,
        ["qElemUniqBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func qElemUniqBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var values = [2 of 3@u64]
                let e = values[1]@uniq
                let q = e@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
                let z = values[0]
            """,
        ["eUniqFieldOk"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func eUniqFieldOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = Pt.init()
                let e = s.b@uniq
                let q = e@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
            """,
        ["eUniqFieldBad"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func eUniqFieldBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = Pt.init()
                let e = s.b@uniq
                let q = e@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
                let z = s.a
            """,
        ["eSharedOnlyOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func eSharedOnlyOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let s = w@ref
                let q = s@follow@raw@raw/(raw/u8)
                keep(q, spare)
                kk = 2
                let z = w
            """,
        ["kCalleeConvOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func view1(p: uniq/u64) -> raw/(raw/u8) during p => p@follow@raw@raw/(raw/u8)
            func kCalleeConvOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let q = view1(w@uniq)
                keep(q, spare)
                kk = 2
            """,
        ["kCalleeConvBad"] = """
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func view(p: uniq/u64) -> raw/(raw/(raw/u8)) during p => p@follow@raw@raw/(raw/(raw/u8))
            func kCalleeConvBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let q = view(w@uniq)
                keep2(q, spare)
                kk = 2
            """,
        ["kCalleeConvUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func view1(p: uniq/u64) -> raw/(raw/u8) during p => p@follow@raw@raw/(raw/u8)
            func kCalleeConvUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let q = view1(w@uniq)
                keep(q, spare)
                kk = 2
                usep(q)
            """,
        ["kCalleeConvReadBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func view1(p: uniq/u64) -> raw/(raw/u8) during p => p@follow@raw@raw/(raw/u8)
            func kCalleeConvReadBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let q = view1(w@uniq)
                keep(q, spare)
                kk = 2
                let z = w
            """,
        ["kCalleeRefOk"] = """
            func pick(p: uniq/u64) -> uniq/u64 during p => p
            func kCalleeRefOk()
                var w: u64 = 3
                let q = pick(w@uniq)
                let v = q@follow
            """,
        ["fSliceKeepDirectOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func fSliceKeepDirectOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let sl: Slice<u64> = values[..]
                let p = sl[0]@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
            """,
        ["fSliceUsedAfterBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func usev(v: ref/[2 of u64]) => ()
            func fSliceUsedAfterBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let values = [2 of 3@u64]
                let sl: Slice<u64> = values[..]
                let p = sl[0]@raw@raw/(raw/u8)
                keep(p, spare)
                kk = 2
                usev(values@ref)
            """,
        ["aSliceTupleNoWriteOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func aSliceTupleNoWriteOk(flag: bool)
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: raw/u8 = null
                let values = [2 of 3@u64]
                let sl: Slice<u64> = values[..]
                var o = (sl, [0 of other@raw])
                let tp = o@raw@raw/u16
                keep(o.1[0], spare)
                kk = 2
            """,
        ["qPunLoanOk"] = """
            func qPunLoanOk()
                var y: i32 = 1
                var x: i64 = 0
                let q = x@raw
                let q1: raw/(ref/i32) = q@raw/(ref/i32)
                unsafe => Raw.initialize(q1, y@ref)
                y = 5
            """,
        ["uHandleBytesOk"] = """
            struct Node
                public var v: i32
                public init(v: i32) => self.v = v
            func keep4(slot: raw/(raw/u8), value: raw/u8) => ()
            func uHandleBytesOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var h: obj/Node = Node.init(5)@obj
                keep4(h@raw@raw/(raw/u8), spare)
                kk = 2
            """,
        ["uHandleBytesBad"] = """
            struct Node
                public var v: i32
                public init(v: i32) => self.v = v
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func uHandleBytesBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var h: obj/Node = Node.init(5)@obj
                keep2(h@raw@raw/(raw/(raw/u8)), spare)
                kk = 2
            """,
        ["qIntChainNarrowOk"] = """
            func keep4(slot: raw/(raw/u8), value: raw/u8) => ()
            func qIntChainNarrowOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                let q = w@raw@raw/(raw/u8)
                keep4(q, spare)
                kk = 2
            """,
        ["sBufOk"] = """
            func keep4(slot: raw/(raw/u8), value: raw/u8) => ()
            func sBufOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var buf = [8 of 0@u8]
                keep4(buf@raw@raw/(raw/u8), spare)
                kk = 2
            """,
        ["sPairOk"] = """
            func keep4(slot: raw/(raw/u8), value: raw/u8) => ()
            func sPairOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u32, u32) = (1@u32, 2@u32)
                keep4(w@raw@raw/(raw/u8), spare)
                kk = 2
            """,
        ["sTupElemOk"] = """
            func keepT2(slot: raw/(raw/u8, u64), value: raw/u8) => ()
            func sTupElemOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u64, u64) = (3@u64, 4@u64)
                keepT2(w@raw@raw/(raw/u8, u64), spare)
                kk = 2
            """,
        ["sArrElemOk"] = """
            func keepA2(slot: raw/[2 of raw/u8], value: raw/u8) => ()
            func sArrElemOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u64, u64) = (3@u64, 4@u64)
                keepA2(w@raw@raw/[2 of raw/u8], spare)
                kk = 2
            """,
        ["sBufBad"] = """
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func sBufBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var buf = [8 of 0@u8]
                keep2(buf@raw@raw/(raw/(raw/u8)), spare)
                kk = 2
            """,
        ["sPairBad"] = """
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func sPairBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u32, u32) = (1@u32, 2@u32)
                keep2(w@raw@raw/(raw/(raw/u8)), spare)
                kk = 2
            """,
        ["sTupElemBad"] = """
            func keepT(slot: raw/(raw/(raw/u8), u64), value: raw/u8) => ()
            func sTupElemBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u64, u64) = (3@u64, 4@u64)
                keepT(w@raw@raw/(raw/(raw/u8), u64), spare)
                kk = 2
            """,
        ["sArrElemBad"] = """
            func keepA(slot: raw/[2 of raw/(raw/u8)], value: raw/u8) => ()
            func sArrElemBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: (u64, u64) = (3@u64, 4@u64)
                keepA(w@raw@raw/[2 of raw/(raw/u8)], spare)
                kk = 2
            """,
        ["sPtrPartOk"] = """
            func keep2u(slot: raw/(raw/(raw/u16)), value: raw/u8) => ()
            func sPtrPartOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: raw/u8 = null
                var w: (raw/(raw/u8), u64) = (other@raw, 3@u64)
                keep2u(w.0@raw@raw/(raw/(raw/u16)), spare)
                kk = 2
            """,
        ["sPtrPartBad"] = """
            func keep2u(slot: raw/(raw/(raw/u16)), value: raw/u8) => ()
            func sPtrPartBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: raw/u8 = null
                var w: (raw/(raw/u8), u64) = (other@raw, 3@u64)
                keep2u(w.0@raw@raw/(raw/(raw/u16)), spare)
                kk = 2
                usep(other)
            """,
        ["qTwoHopOk"] = """
            func stash4(slot: raw/(raw/(raw/(raw/u8))), value: raw/u8) => ()
            func qTwoHopOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u64 = 0
                var hop2: raw/u8 = v@raw@raw/u8
                var hop1: raw/u8 = hop2@raw@raw/u8
                stash4(hop1@raw@raw/(raw/(raw/(raw/u8))), spare)
                kk = 2
            """,
        ["fPunChainBad"] = """
            func keep2(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func fPunChainBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: raw/u8 = null
                var w: u64 = 3
                let q = w@raw@raw/(raw/(raw/u8))
                unsafe => *q = other@raw
                keep2(q, spare)
                kk = 2
                usep(other)
            """,
        ["qPastHopU64Bad"] = """
            func stash3(slot: raw/(raw/(raw/u8)), value: raw/u8) => ()
            func qPastHopU64Bad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u64 = 0
                var hop: u64 = 0
                let hp = hop@raw@raw/(raw/u8)
                unsafe => *hp = v@raw@raw/u8
                stash3(hop@raw@raw/(raw/(raw/u8)), spare)
                kk = 2
                let z = v
            """,
        ["qTupScalarReadOk"] = """
            func flushT(w: uniq/(raw/(raw/u8), raw/u8), value: raw/u8) => ()
            func qTupScalarReadOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var slot: raw/u8 = null
                var v: u8 = 0
                var x: (raw/(raw/u8), raw/u8) = (slot@raw, v@raw)
                flushT(x@uniq, spare)
                kk = 2
                let z = v
            """,
        ["ePastScalarOk"] = """
            func flushU(w: uniq/(raw/u8), value: raw/u8) => ()
            func ePastScalarOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u8 = 0
                var x: raw/u8 = v@raw
                flushU(x@uniq, spare)
                kk = 2
                let z = v
            """,
        ["ePastScalarU64Ok"] = """
            func flushU(w: uniq/(raw/u8), value: raw/u8) => ()
            func ePastScalarU64Ok()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u64 = 0
                var x: raw/u8 = v@raw@raw/u8
                flushU(x@uniq, spare)
                kk = 2
                let z = v
            """,
        ["ePastScalarBad"] = """
            func flushU(w: uniq/(raw/u8), value: raw/u8) => ()
            func ePastScalarBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u8 = 0
                var x: raw/u8 = v@raw
                flushU(x@uniq, spare)
                kk = 2
                usep(x)
            """,
        ["ePastTupScalarOk"] = """
            func flushT2(w: uniq/(raw/u8, raw/u8), value: raw/u8) => ()
            func ePastTupScalarOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var a: u8 = 0
                var v: u8 = 0
                var x: (raw/u8, raw/u8) = (a@raw, v@raw)
                flushT2(x@uniq, spare)
                kk = 2
                let z = v
            """,
        ["ePastTupScalarBad"] = """
            func flushT2(w: uniq/(raw/u8, raw/u8), value: raw/u8) => ()
            func ePastTupScalarBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var a: u8 = 0
                var v: u8 = 0
                var x: (raw/u8, raw/u8) = (a@raw, v@raw)
                flushT2(x@uniq, spare)
                kk = 2
                usep(x.0)
            """,
        ["ePutScalarOk"] = """
            func put8(p: raw/u8, v: raw/u8) => ()
            func ePutScalarOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                put8(w@raw@raw/u8, spare)
                kk = 2
                let z = w
            """,
        ["ePutScalarHOk"] = """
            func put8(p: raw/u8, v: raw/u8) => ()
            func ePutScalarHOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var other: raw/u8 = null
                var w: (raw/u8, u64) = (other, 3@u64)
                put8(w.1@raw@raw/u8, spare)
                kk = 2
                let z = w
            """,
        ["dW2Bad"] = """
            struct W2
                public var p: raw/(raw/u8)
                public var q: raw/u8
                public init(q: raw/u8)
                    self.p = null
                    self.q = q
                public func flush(self: uniq/Self, value: raw/u8) => unsafe => *self.p = value
            func dW2Bad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u8 = 0
                var x = W2.init(null)
                x.p = v@raw@raw/(raw/u8)
                x.flush(spare)
                kk = 2
                let z = v
            """,
        ["dCellBad"] = """
            struct Cell
                public var p: raw/(raw/u8)
                public init(p: raw/(raw/u8)) => self.p = p
                public func put(self: uniq/Self, value: raw/u8) => unsafe => *self.p = value
            func dCellBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var v: u64 = 0
                var c = Cell.init(v@raw@raw/(raw/u8))
                c.put(spare)
                kk = 2
                let z = v
            """,
    };

    private static readonly Dictionary<string, string> FlowForms = new()
    {
        ["cpyOutBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyOutBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w
                kk = 2
                let y = z
            """,
        ["cpyOutOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyOutOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w
                kk = 2
            """,
        ["cpyPunBad2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func cpyPunBad2()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w
                var w2: u64 = z
                let q = get(w2@raw@raw/(raw/u8))
                kk = 2
                put8(q, null)
            """,
        ["cpyPunOk2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func cpyPunOk2()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w
                var w2: u64 = z
                let q = get(w2@raw@raw/(raw/u8))
                put8(q, null)
                kk = 2
            """,
        ["cpyPunDirectBad2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func cpyPunDirectBad2()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var w2: u64 = w
                let q = get(w2@raw@raw/(raw/u8))
                kk = 2
                put8(q, null)
            """,
        ["cpyHolderBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyHolderBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z: (u64, raw/u8) = (w, null)
                kk = 2
                let y = z.0
            """,
        ["cpyTupOutBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyTupOutBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (u64, raw/u8) = (3@u64, null)
                keep(t.0@raw@raw/(raw/u8), spare)
                let z = t.0
                kk = 2
                let y = z
            """,
        ["cpyTupOutOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyTupOutOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (u64, raw/u8) = (3@u64, null)
                keep(t.0@raw@raw/(raw/u8), spare)
                let z = t.0
                kk = 2
            """,
        ["cpyTupPunBad2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func cpyTupPunBad2()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (u64, raw/u8) = (3@u64, null)
                keep(t.0@raw@raw/(raw/u8), spare)
                let z = t.0
                var w2: u64 = z
                let q = get(w2@raw@raw/(raw/u8))
                kk = 2
                put8(q, null)
            """,
        ["cpyTupAggBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyTupAggBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let s = (w, 1@u64)
                kk = 2
                let y = s.0
            """,
        ["cpyTupAggOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyTupAggOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let s = (w, 1@u64)
                kk = 2
            """,
        ["loopCpyBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func loopCpyBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: u64 = 0
                var b: u64 = 0
                var i: i32 = 0
                while i < 2
                    a = b
                    b = w
                    i = i + 1
                kk = 2
                let y = a
            """,
        ["loopCpyOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func loopCpyOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: u64 = 0
                var b: u64 = 0
                var i: i32 = 0
                while i < 2
                    a = b
                    b = w
                    i = i + 1
                kk = 2
            """,
        ["capCpyBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func capCpyBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let f = func [w] () -> u64 => w
                kk = 2
                let y = f()
            """,
        ["capCpyOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func capCpyOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let f = func [w] () -> u64 => w
                kk = 2
            """,
        ["argUseBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func use64(v: u64) => ()
            func argUseBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w
                kk = 2
                use64(z)
            """,
        ["arithOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func arithOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = w + 0
                kk = 2
                let y = z
            """,
        ["cpyResultBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func id64(a: u64) -> u64 => a
            func cpyResultBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = id64(w)
                kk = 2
                let y = z
            """,
        ["cpyResultOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func id64(a: u64) -> u64 => a
            func cpyResultOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = id64(w)
                kk = 2
            """,
        ["cpyFieldBad"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init(a: u64)
                    self.a = a
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyFieldBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let s = Pt.init(a: w)
                kk = 2
                let y = s.a
            """,
        ["cpyFieldOk"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init(a: u64)
                    self.a = a
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyFieldOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let s = Pt.init(a: w)
                kk = 2
            """,
        ["narrowResultOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func lo(a: u64) -> u8 => 1
            func narrowResultOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = lo(w)
                kk = 2
                let y = z
            """,
        ["intFirstBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64(slot: raw/u64, v: u64) => ()
            func intFirstBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                put64(d@raw, w0)
                kk = 2
                let y = d
            """,
        ["intFirstPunBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64(slot: raw/u64, v: u64) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func intFirstPunBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                put64(d@raw, w0)
                let q = get(d@raw@raw/(raw/u8))
                kk = 2
                put8(q, null)
            """,
        ["intFirstPunOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64(slot: raw/u64, v: u64) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func intFirstPunOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                put64(d@raw, w0)
                let q = get(d@raw@raw/(raw/u8))
                put8(q, null)
                kk = 2
            """,
        ["storeCopyBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func set(x: uniq/u64, v: u64) => x@follow = v
            func storeCopyBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var a: u64 = 0
                set(a@uniq, w0)
                kk = 2
                let y = a
            """,
        ["storeCopyOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func set(x: uniq/u64, v: u64) => x@follow = v
            func storeCopyOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var a: u64 = 0
                set(a@uniq, w0)
                kk = 2
            """,
        ["storeSafeOk"] = """
            func set(x: uniq/i32, v: i32) => x@follow = v
            func storeSafeOk()
                var kk: u8 = 1
                let r = kk@uniq
                var a: i32 = 0
                set(a@uniq, 5)
                kk = 2
                let y = a
            """,
        ["intPastBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64p(w: uniq/(raw/u64), v: u64) => ()
            func intPastBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                var x: raw/u64 = d@raw
                put64p(x@uniq, w0)
                kk = 2
                let y = d
            """,
        ["intPastPunBad2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64p(w: uniq/(raw/u64), v: u64) => ()
            func get(slot: raw/(raw/u8)) -> raw/u8
                unsafe => return *slot
            func put8(p: raw/u8, v: raw/u8) => ()
            func intPastPunBad2()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                var x: raw/u64 = d@raw
                put64p(x@uniq, w0)
                let q = get(d@raw@raw/(raw/u8))
                kk = 2
                put8(q, null)
            """,
        ["intPastComposedBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put64p(w: uniq/(raw/u64), v: u64) => ()
            func intPastComposedBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                var x: raw/u64 = d@raw
                put64p(x@uniq, w0)
                kk = 2
            """,
        ["ownerQBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func id64(a: u64) -> u64 => a
            func put64(slot: raw/u64, v: u64) => ()
            func ownerQBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = id64(w)
                var d: u64 = 0
                put64(d@raw, w)
                kk = 2
                let y = z + d
            """,
        ["ownerQOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func id64(a: u64) -> u64 => a
            func put64(slot: raw/u64, v: u64) => ()
            func ownerQOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                let z = id64(w)
                var d: u64 = 0
                put64(d@raw, w)
                let y = z + d
                kk = 2
            """,
        ["intPastScalarOk"] = """
            func put64p(w: uniq/(raw/u64), v: u64) => ()
            func intPastScalarOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                var d: u64 = 0
                var x: raw/u64 = d@raw
                put64p(x@uniq, w0)
                kk = 2
                let y = d
            """,
        ["cpyNoHolderOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyNoHolderOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var n: u64 = 4
                let z = n
                kk = 2
                let y = z
            """,
        ["resultPlainOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func id64(a: u64) -> u64 => a
            func resultPlainOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var n: u64 = 4
                let z = id64(n)
                kk = 2
                let y = z
            """,
        ["sharedSrcOk"] = """
            func peek(p: ref/u64) => ()
            func sharedSrcOk()
                var kk: u8 = 1
                let r = kk@uniq
                var w: u64 = 3
                peek(w@ref)
                let z = w
                kk = 2
                let y = z
            """,
        ["cpyReplOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func cpyReplOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var z: u64 = w
                z = 5
                kk = 2
                let y = z
            """,
        ["replOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func replOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                w = 5
                kk = 2
                let y = w
            """,
        ["partWriteBad"] = """
            struct Pt
                public var a: u64
                public var b: u64
                public init()
                    self.a = 1
                    self.b = 2
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func partWriteBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var s = Pt.init()
                keep(s.a@raw@raw/(raw/u8), spare)
                s.a = 5
                kk = 2
                let y = s.b
            """,
        ["rvPastU64HolderBad"] = """
            func put64p(w: uniq/(raw/u64), v: u64) => ()
            func rvPastU64HolderBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var t: (u64, raw/u8) = (3@u64, spare)
                var d: u64 = 0
                var x: raw/u64 = d@raw
                put64p(x@uniq, t.0)
                kk = 2
            """,
        ["rvPastU8OwnBad"] = """
            func setb(w: uniq/(raw/u8), v: u8) => ()
            func rvPastU8OwnBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                let t: (u8, raw/u8) = (1@u8, spare)
                var b: u8 = 0
                var x: raw/u8 = b@raw
                setb(x@uniq, t.0)
                kk = 2
            """,
        ["rvPastU8Ok"] = """
            func keep1(slot: raw/(raw/u8), value: raw/u8) => ()
            func rvPastU8Ok(y: uniq/i32)
                let w = y@follow@ref
                var b: u8 = 0
                var cell: raw/u8 = b@raw
                keep1(cell@raw, w@raw@raw/u8)
                y@follow = 5
                let k = b
            """,
        ["rvPastU8UniqOk"] = """
            func setp(w: uniq/(raw/u8), v: raw/u8) => ()
            func rvPastU8UniqOk(y: uniq/i32)
                let t = y@follow@ref
                var b: u8 = 0
                var x: raw/u8 = b@raw
                setp(x@uniq, t@raw@raw/u8)
                y@follow = 5
                let k = b
            """,
        ["rvPastU8UniqBad"] = """
            func setp(w: uniq/(raw/u8), v: raw/u8) => ()
            func rvPastU8UniqBad(y: uniq/i32)
                let t = y@follow@ref
                var b: u8 = 0
                var x: raw/u8 = b@raw
                setp(x@uniq, t@raw@raw/u8)
                y@follow = 5
                let k = x
            """,
        ["rvCompRawBad"] = """
            func put8p(w: uniq/(raw/(raw/u8)), v: raw/u8) => ()
            func rvCompRawBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var d: raw/u8 = null
                var x: raw/(raw/u8) = d@raw
                put8p(x@uniq, spare)
                kk = 2
            """,
        ["rvCompTupBad"] = """
            func putT(w: uniq/(raw/(u64, raw/u8)), v: (u64, raw/u8)) => ()
            func rvCompTupBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var d: (u64, raw/u8) = (0@u64, null)
                var x: raw/(u64, raw/u8) = d@raw
                putT(x@uniq, (1@u64, spare))
                kk = 2
            """,
        ["rvCompRawOk"] = """
            func put8p(w: uniq/(raw/(raw/u8)), v: raw/u8) => ()
            func rvCompRawOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var d: raw/u8 = null
                var x: raw/(raw/u8) = d@raw
                put8p(x@uniq, null)
                kk = 2
            """,
        ["rvTupPartSafeBad"] = """
            func rvTupPartSafeBad() -> i32
                var a: i32 = 1
                let t = (a@ref, 3)
                let n = t.1
                a = 2
                return n
            """,
        ["rvTupPartSafeOk"] = """
            func rvTupPartSafeOk() -> i32
                var a: i32 = 1
                let t = (a@ref, 3)
                let n = t.1
                let m = n + 1
                a = 2
                return m
            """,
        ["rvFieldSafeBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            func rvFieldSafeBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let n = s.n
                a = 2
                return n
            """,
        ["rvFieldSafeOk"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            func rvFieldSafeOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let n = s.n
                let m = n + 1
                a = 2
                return m
            """,
        ["rvReborrowRetBad"] = """
            struct KI
                public var v: i32 = 0
                public init() => ()
                public func keep(self: uniq/Self) -> uniq/KI during self => self
            func rvReborrowRetBad() -> i32
                var x = KI.init()
                var slot = x@uniq
                var rr = slot@uniq
                let res = rr@follow@follow.keep()
                return res.v
            """,
        ["rvReborrowUseBad"] = """
            struct KI
                public var v: i32 = 0
                public init() => ()
                public func keep(self: uniq/Self) -> uniq/KI during self => self
            func rvReborrowUseBad()
                var x = KI.init()
                var slot = x@uniq
                var rr = slot@uniq
                let res = rr@follow@follow.keep()
                let n = res.v
                x.v = 5
                let y = n
            """,
        ["rvReborrowUseOk"] = """
            struct KI
                public var v: i32 = 0
                public init() => ()
                public func keep(self: uniq/Self) -> uniq/KI during self => self
            func rvReborrowUseOk()
                var x = KI.init()
                var slot = x@uniq
                var rr = slot@uniq
                let res = rr@follow@follow.keep()
                let n = res.v
                let y = n
                x.v = 5
            """,
        ["arView"] = """
            func arView(values: uniq/Array<i32>) -> i32
                var outer = values.sliceUniq()
                var inner = outer.sliceUniq()
                return inner[0]
            """,
        ["viewRet"] = """
            func viewRet() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                return v[0]
            """,
        ["viewWrite"] = """
            func viewWrite() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                let x = v[0]
                a[1] = 5
                return x
            """,
        ["viewWriteOk"] = """
            func viewWriteOk() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                let x = v[0]
                let y = x + 1
                a[1] = 5
                return y
            """,
        ["viewRefUseBad"] = """
            func viewRefUseBad() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                let r = v[0]@ref
                a[1] = 5
                return r@follow
            """,
        ["sliceRet"] = """
            func sliceRet() -> i32
                var a: Array<i32> = [1, 2]
                let s = a.slice()
                return s[0]
            """,
        ["sliceWrite"] = """
            func sliceWrite() -> i32
                var a: Array<i32> = [1, 2]
                let s = a.slice()
                let x = s[0]
                a[1] = 5
                return x
            """,
        ["elemRefBad"] = """
            func elemRefBad() -> i32
                var x: i32 = 1
                var arr: Array<ref/i32> = [x@ref]
                var v = arr.sliceUniq()
                let r = v[0]
                x = 2
                return r@follow
            """,
        ["viewRefCopy"] = """
            func viewRefCopy() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                let r = v.index(0)
                return r@follow
            """,
        ["viewRefReborrowBad"] = """
            func viewRefReborrowBad() -> i32
                var a: Array<i32> = [1, 2]
                var v = a.sliceUniq()
                let r = v.index(0)
                let q = r@follow@ref
                return q@follow
            """,
        ["dictPayload"] = """
            func dictPayload() -> i32
                var d: Dictionary<i64, i32> = [1: 5]
                match d.tryGet(1)
                    .Some(let r) => return r@follow
                    .None => return 0
            """,
        ["optPayloadGet"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func nOpt(self: ref/Self) -> Option<ref/i32 during self> => .Some(self.n@ref)
            func optPayloadGet() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var k: i32 = 0
                match s.nOpt()
                    .Some(let r) => k = r@follow
                    .None => k = 0
                a = 2
                return k
            """,
        ["tupPartGet"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func pr(self: ref/Self) -> (ref/i32 during self, i32) => (self.n@ref, 0)
            func tupPartGet() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var k: i32 = 0
                match s.pr()
                    (let r, _) => k = r@follow
                a = 2
                return k
            """,
        ["tupMixedBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func pr(self: ref/Self) -> (ref/i32 during self, i32) => (self.n@ref, 0)
            func tupMixedBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var t = s.pr()
                if a > 0
                    t = (s.n@ref, 0)
                var k: i32 = 0
                match t
                    (let r, _) => k = r@follow
                a = 2
                return k
            """,
        ["fieldPartGet"] = """
            struct W {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> W during self => W.init(r: self.n@ref, n: 0)
            func fieldPartGet() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let q = s.wrap().r
                let k = q@follow
                a = 2
                return k
            """,
        ["wrapGet"] = """
            struct W {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> W during self => W.init(r: self.n@ref, n: 0)
            func wrapGet() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let w = s.wrap()
                let k = w.r@follow
                a = 2
                return k
            """,
        ["wrapDirect"] = """
            struct W {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> W during self => W.init(r: self.n@ref, n: 0)
            func wrapDirect() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let k = s.wrap().r@follow
                a = 2
                return k
            """,
        ["wrapMixedBad"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func wrapMixedBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                if a > 0
                    w.r = s.n@ref
                let k = w.r@follow
                a = 2
                return k
            """,
        ["wrapHopBad"] = """
            struct W {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> W during self => W.init(r: self.n@ref, n: 0)
            func wrapHopBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let w = s.wrap()
                let q = w.r@follow@ref
                let k = q@follow
                a = 2
                return k
            """,
        ["refGetBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func nRef(self: ref/Self) -> ref/i32 during self => self.n@ref
            func refGetBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let k = s.nRef()@follow
                a = 2
                return k
            """,
        ["refReadBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            func refReadBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                let q = s@ref
                let k = q.n
                a = 2
                return k
            """,
        ["mvViewTwo"] = """
            func mvViewTwo() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..2]
                let x = s[0]
                return x
            """,
        ["mvReborrowElem"] = """
            func mvReborrowElem() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x = a[0]
                return x
            """,
        ["mvViewExcl"] = """
            func mvViewExcl() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..2]
                let x = s[0]
                let e = (rr@follow)[2]@uniq
                e@follow = 1
                return x
            """,
        ["mvViewExclBad"] = """
            func mvViewExclBad() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..2]
                let e = (rr@follow)[2]@uniq
                let x = s[0]
                e@follow = 1
                return x
            """,
        ["mvArrayWrite"] = """
            func mvArrayWrite() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x = a[0]
                values[1] = 5
                return x + values[1]
            """,
        ["mvElemRefBad"] = """
            func mvElemRefBad() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let q = (rr@follow)[0]@ref
                let x: i32 = q@follow
                values[1] = 5
                return x + values[1]
            """,
        ["mvViewThree"] = """
            func mvViewThree() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                var rr = r@uniq
                let rrr = rr@uniq
                let s = (rrr@follow@follow)[0..2]
                let x = s[0]
                return x
            """,
        ["mvViewThreeExclBad"] = """
            func mvViewThreeExclBad() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                var rr = r@uniq
                let rrr = rr@uniq
                let s = (rrr@follow@follow)[0..2]
                let e = (rrr@follow@follow)[2]@uniq
                let x = s[0]
                e@follow = 1
                return x
            """,
        ["mvPathDirect"] = """
            func mvPathDirect() -> i32
                var v: i32 = 1
                var r = v@uniq
                let rr = r@uniq
                let x: i32 = rr@follow@follow
                v = 5
                return x + v
            """,
        ["mvReborrowRetBad"] = """
            func mvReborrowRetBad() -> i32
                var v: i32 = 1
                var r = v@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x: i32 = a
                return x
            """,
        ["mvReborrowUseBad"] = """
            func mvReborrowUseBad() -> i32
                var v: i32 = 1
                var r = v@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x: i32 = a
                v = 5
                return x + v
            """,
        ["mvReborrowThreeBad"] = """
            func mvReborrowThreeBad() -> i32
                var v: i32 = 1
                var r = v@uniq
                var rr = r@uniq
                let rrr = rr@uniq
                let a = rrr@follow@follow@follow@ref
                let x: i32 = a
                v = 5
                return x + v
            """,
        ["mvFieldArray"] = """
            struct W {s}
                public let r: ref/i32 during s
                public var a: Array<i32> = [1, 2]
                public init(r: ref/i32 during s)
                    self.r = r
            func mvFieldArray() -> i32
                var v: i32 = 1
                var w = W.init(r: v@ref)
                var p = w@uniq
                let pp = p@uniq
                let x = pp@follow@follow.a[0]
                v = 5
                return x + v
            """,
        ["mvFieldFixedBad"] = """
            struct W {s}
                public let r: ref/i32 during s
                public var a: [2 of i32] = [2 of 1]
                public init(r: ref/i32 during s)
                    self.r = r
            func mvFieldFixedBad() -> i32
                var v: i32 = 1
                var w = W.init(r: v@ref)
                var p = w@uniq
                let pp = p@uniq
                let x = pp@follow@follow.a[0]
                v = 5
                return x + v
            """,
        ["mvRefElemsBad"] = """
            func mvRefElemsBad() -> i32
                var v: i32 = 1
                var refs: Array<ref/i32> = [v@ref]
                var r = refs@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..1]
                let e = s[0]
                v = 5
                let y = e@follow
                return 0
            """,
        ["mvMixedView"] = """
            func mvMixedView() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@ref
                let s = (rr@follow)[0..2]
                let x = s[0]
                return x
            """,
        ["mvMixedViewBad"] = """
            func mvMixedViewBad() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@ref
                let s = (rr@follow)[0..2]
                r[2] = 7
                let x = s[0]
                return x
            """,
        ["mvParamWrite"] = """
            func mvParamWrite(values: uniq/Array<i32>) -> i32
                var r = values@follow@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..2]
                let x = s[0]
                values[1] = 5
                return x
            """,
        ["mvParamElemRefBad"] = """
            func mvParamElemRefBad(values: uniq/Array<i32>) -> i32
                var r = values@follow@uniq
                let rr = r@uniq
                let q = (rr@follow)[0]@ref
                let x: i32 = q@follow
                values[1] = 5
                return x
            """,
        ["mvClosure"] = """
            func mvClosure() -> i32
                let f = func () -> i32
                    var values: Array<i32> = [1, 2, 3]
                    var r = values@uniq
                    let rr = r@uniq
                    let s = (rr@follow)[0..2]
                    let x = s[0]
                    return x
                return f()
            """,
        ["mvClosureElemRefBad"] = """
            func mvClosureElemRefBad() -> i32
                let f = func () -> i32
                    var values: Array<i32> = [1, 2, 3]
                    var r = values@uniq
                    let rr = r@uniq
                    let q = (rr@follow)[0]@ref
                    let x: i32 = q@follow
                    return x
                return f()
            """,
        ["mvAccessor"] = """
            struct B
                public var a: Array<i32> = [1, 2, 3]
                public init() => ()
                public func items(self: ref/Self) -> ref/Array<i32> during self => self.a@ref
            func mvAccessor() -> i32
                var b = B.init()
                var r = b@uniq
                let rr = r@uniq
                let a = rr@follow@follow.items()@follow@ref
                let x = a[0]
                return x
            """,
        ["mvAccessorElemRefBad"] = """
            struct B
                public var a: Array<i32> = [1, 2, 3]
                public init() => ()
                public func items(self: ref/Self) -> ref/Array<i32> during self => self.a@ref
            func mvAccessorElemRefBad() -> i32
                var b = B.init()
                var r = b@uniq
                let rr = r@uniq
                let a = rr@follow@follow.items()
                let e = a[0]@ref
                let x: i32 = e@follow
                return x
            """,
        ["mvDefaultArg"] = """
            func mvPick(s: ref/Array<i32>, y: i32 = s[0]) -> i32 => y
            func mvDefaultArg() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x = mvPick(a)
                return x
            """,
        ["mvDefaultArgExclBad"] = """
            func mvPick(s: ref/Array<i32>, y: i32 = s[0]) -> i32 => y
            func mvDefaultArgExclBad() -> i32
                var values: Array<i32> = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let e = (rr@follow)[2]@uniq
                let x = mvPick(a)
                e@follow = 1
                return x
            """,
        ["mvHolderElem"] = """
            struct W {s}
                public let r: ref/i32 during s
                public var a: Array<i32> = [1, 2]
                public init(r: ref/i32 during s)
                    self.r = r
            func mvHolderElem() -> i32
                var v: i32 = 1
                var ws = [W.init(r: v@ref)]
                let x = ws[0].a[1]
                v = 5
                return x + v
            """,
        ["mvHolderFieldBad"] = """
            struct W {s}
                public let r: ref/i32 during s
                public var a: Array<i32> = [1, 2]
                public var n: i32 = 2
                public init(r: ref/i32 during s)
                    self.r = r
            func mvHolderFieldBad() -> i32
                var v: i32 = 1
                var ws = [W.init(r: v@ref)]
                let x = ws[0].n
                v = 5
                return x + v
            """,
        ["mvTupleElemPartBad"] = """
            func mvTupleElemPartBad() -> i32
                var v: i32 = 1
                var pairs: Array<(i32, ref/i32)> = [(1, v@ref)]
                var r = pairs@uniq
                let rr = r@uniq
                let s = (rr@follow)[0..1]
                let x: i32 = s[0].0
                v = 5
                return x + v
            """,
        ["mvFixedReborrowBad"] = """
            func mvFixedReborrowBad() -> i32
                var values: [3 of i32] = [1, 2, 3]
                var r = values@uniq
                let rr = r@uniq
                let a = rr@follow@follow@ref
                let x = a[0]
                return x
            """,
        ["rvDerefPlainOk"] = """
            struct KI
                public var v: i32 = 0
                public init() => ()
            func rvDerefPlainOk()
                var x = KI.init()
                let r = x@uniq
                let n = r@follow.v
                x.v = 5
                let y = n
            """,
        ["rvCopyUseBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func rvCopyUseBad()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                d = w0
                kk = 2
                let y = d
            """,
        ["rvPutROk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func putR(slot: raw/u64, v: u64, f: ref/i32) => ()
            func rvPutROk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                var i: i32 = 0
                putR(d@raw, w0, i@ref)
                kk = 2
            """,
        ["rvPutRNoKeepOk"] = """
            func putR(slot: raw/u64, v: u64, f: ref/i32) => ()
            func rvPutRNoKeepOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                var d: u64 = 0
                var i: i32 = 0
                putR(d@raw, w0, i@ref)
                kk = 2
                let y = d
            """,
        ["rvPutTROk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func putTR<T>(slot: raw/T, v: T, f: ref/i32) => ()
            func rvPutTROk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var d: u64 = 0
                var i: i32 = 0
                putTR(d@raw, w0, i@ref)
                kk = 2
            """,
        ["rvPickSpillOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func pickR<T>(a: T, b: ref/i32) -> T => a@move
            func rvPickSpillOk()
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                var e: u64 = 0
                let pe = e@raw
                var i: i32 = 0
                e = pickR(w0, i@ref)
                kk = 2
            """,
        ["tryErrLocal"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func tryErrLocal() -> Result<(), Full>
                var a: i32 = 0
                let w = try reserve(a@uniq)
                w@follow = 1
                return .Ok(())
            """,
        ["tryErrMatchLocal"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func tryErrMatchLocal() -> Result<(), Full>
                var a: i32 = 0
                match reserve(a@uniq)@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["tryErrLetLocal"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func tryErrLetLocal() -> Result<(), Full>
                var a: i32 = 0
                let r = reserve(a@uniq)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["tryErrExposedE"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func touch(e: uniq/Full) => ()
            func tryErrExposedE() -> Result<(), Full>
                var a: i32 = 0
                match reserve(a@uniq)@move
                    .Ok(let w) => w@follow = 1
                    .Err(var e)
                        touch(e@uniq)
                        return .Err(e@move)
                return .Ok(())
            """,
        ["tryErrParamOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func tryErrParamOk(a: uniq/i32) -> Result<(), Full>
                let w = try reserve(a)
                w@follow = 1
                return .Ok(())
            """,
        ["tryErrFreshOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func tryErrFreshOk() -> Result<(), Full>
                var a: i32 = 0
                match reserve(a@uniq)@move
                    .Ok(let w) => w@follow = 1
                    .Err(_) => return .Err(Full.init())
                return .Ok(())
            """,
        ["caseHoldsUseBad"] = """
            func lend(x: uniq/i32) -> Result<(), uniq/i32> => .Err(x)
            func caseHoldsUseBad() -> i32
                var a: i32 = 0
                match lend(a@uniq)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        e@follow = 3
                        return 1
            """,
        ["caseHoldsUseOk"] = """
            func lend(x: uniq/i32) -> Result<(), uniq/i32> => .Err(x)
            func caseHoldsUseOk() -> i32
                var a: i32 = 0
                match lend(a@uniq)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        e@follow = 3
                        a = 2
                        return 1
            """,
        ["casePartHoldsBad"] = """
            func lend2(x: uniq/i32) -> Result<(), (uniq/i32, i32)> => .Err((x, 3))
            func casePartHoldsBad() -> i32
                var a: i32 = 0
                match lend2(a@uniq)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        let n = e.1
                        a = 2
                        return n
            """,
        ["caseBuiltLocal"] = """
            struct Full
                public init() => ()
            func caseBuiltLocal(c: bool) -> Result<(), Full>
                var a: i32 = 0
                var r: Result<uniq/i32, Full> = .Err(Full.init())
                if c => r = .Ok(a@uniq)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["callFieldSafeBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            func mk(r: ref/i32) -> RS => RS.init(r: r, n: 3)
            func callFieldSafeBad() -> i32
                var a: i32 = 1
                let s = mk(a@ref)
                let n = s.n
                a = 2
                return n
            """,
        ["tryErrRefRead"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func tryErrRefRead() -> i32
                var a: i32 = 0
                let r = count(a@uniq)
                match r
                    .Ok(_) => return 0
                    .Err(let e) => return e@follow
            """,
        ["caseOwnValueBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32, v: u64) -> Result<uniq/i32, u64> => .Err(v)
            func caseOwnValueBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                match mk(a@uniq, w)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rvCaseNestedTryOk"] = """
            struct Full
                public init() => ()
            func reserve2(x: uniq/i32) -> Result<Result<uniq/i32, Full>, Full> => .Ok(.Ok(x))
            func rvCaseNestedTryOk() -> Result<(), Full>
                var a: i32 = 0
                let inner = try reserve2(a@uniq)
                let w = try inner@move
                w@follow = 1
                return .Ok(())
            """,
        ["rvCaseOptionOk"] = """
            struct Full
                public init() => ()
            func next1(x: uniq/i32) -> Option<Result<uniq/i32, Full>> => .Some(.Ok(x))
            func rvCaseOptionOk() -> Result<(), Full>
                var a: i32 = 0
                match next1(a@uniq)@move
                    .Some(let item)
                        let w = try item@move
                        w@follow = 1
                    .None => return .Ok(())
                return .Ok(())
            """,
        ["rvCaseNestedOk"] = """
            struct Full
                public init() => ()
            func reserve2(x: uniq/i32) -> Result<Result<uniq/i32, Full>, Full> => .Ok(.Ok(x))
            func rvCaseNestedOk() -> Result<(), Full>
                var a: i32 = 0
                match reserve2(a@uniq)@move
                    .Ok(let inner)
                        match inner@move
                            .Ok(let w) => w@follow = 1
                            .Err(let e) => return .Err(e@move)
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseNestedHoldsBad"] = """
            struct Full
                public init() => ()
            func reserve2(x: uniq/i32) -> Result<Result<Full, uniq/i32>, Full> => .Ok(.Err(x))
            func rvCaseNestedHoldsBad() -> i32
                var a: i32 = 0
                match reserve2(a@uniq)@move
                    .Ok(let inner)
                        match inner@move
                            .Ok(_) => return 0
                            .Err(let e)
                                a = 2
                                e@follow = 3
                                return 1
                    .Err(_) => return 0
                return 0
            """,
        ["rvCaseNestedBuiltBad"] = """
            struct Full
                public init() => ()
            func reserve2(x: uniq/i32) -> Result<Result<uniq/i32, Full>, Full> => .Ok(.Ok(x))
            func rvCaseNestedBuiltBad(c: bool) -> Result<(), Full>
                var a: i32 = 0
                match reserve2(a@uniq)@move
                    .Ok(var inner)
                        if c => inner = .Err(Full.init())
                        match inner@move
                            .Ok(let w) => w@follow = 1
                            .Err(let e) => return .Err(e@move)
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseFieldResBad"] = """
            struct Full
                public init() => ()
            struct Wrap {s}
                public var res: Result<uniq/i32 during s, Full>
                public init(res: Result<uniq/i32 during s, Full>) => self.res = res@move
            func wrap(x: uniq/i32) -> Wrap => Wrap.init(res: .Ok(x))
            func rvCaseFieldResBad() -> Result<(), Full>
                var a: i32 = 0
                var s = wrap(a@uniq)
                match s.res@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCasePayloadFieldBad"] = """
            struct Full
                public init() => ()
            struct Wrap {s}
                public var res: Result<uniq/i32 during s, Full>
                public init(res: Result<uniq/i32 during s, Full>) => self.res = res@move
            func wrap2(x: uniq/i32) -> Result<Wrap, Full> => .Ok(Wrap.init(res: .Ok(x)))
            func rvCasePayloadFieldBad() -> Result<(), Full>
                var a: i32 = 0
                match wrap2(a@uniq)@move
                    .Ok(var s)
                        match s.res@move
                            .Ok(let w) => w@follow = 1
                            .Err(let e) => return .Err(e@move)
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseUniqOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func touchR(r: uniq/Result<uniq/i32 during s, Full>) => ()
            func rvCaseUniqOk() -> Result<(), Full>
                var a: i32 = 0
                var r = reserve(a@uniq)
                touchR(r@uniq)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseRawOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func rvCaseRawOk() -> Result<(), Full>
                var a: i32 = 0
                var r = reserve(a@uniq)
                let p = r@raw
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseRefCodeOk"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefCodeOk() -> i32
                var a: i32 = 0
                let r = count(a@uniq)
                match r
                    .Ok(_) => return 0
                    .Err(let code) => return code@follow
            """,
        ["rvCaseRefHoldsBad"] = """
            func lend2(x: uniq/i32) -> Result<(), (uniq/i32, i32)> => .Err((x, 3))
            func rvCaseRefHoldsBad() -> i32
                var a: i32 = 0
                let r = lend2(a@uniq)
                match r
                    .Ok(_) => return 0
                    .Err(let e)
                        let n = e@follow.1
                        a = 2
                        return n
            """,
        ["rvCaseRefBuiltBad"] = """
            func rvCaseRefBuiltBad(c: bool) -> i32
                var a: i32 = 0
                var r: Result<uniq/i32, i32> = .Err(3)
                if c => r = .Ok(a@uniq)
                match r
                    .Ok(_) => return 0
                    .Err(let code) => return code@follow
            """,
        ["rvCaseAssignBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rvCaseAssignBad(a: uniq/i32, c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                if c => res = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rvCaseRefWriteBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rvCaseRefWriteBad(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                rr@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rvCaseLoopOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func rvCaseLoopOk(c: bool) -> Result<(), Full>
                var a: i32 = 0
                var b: i32 = 0
                var r = reserve(a@uniq)
                if c => r = reserve(b@uniq)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseSharedOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func look(r: ref/Result<uniq/i32 during s, Full>) => ()
            func rvCaseSharedOk() -> Result<(), Full>
                var a: i32 = 0
                var r = reserve(a@uniq)
                look(r@ref)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvMatchBuiltBad"] = """
            func rvMatchBuiltBad(c: bool) -> i32
                var a: i32 = 1
                var r: Result<ref/i32, i32> = .Err(3)
                if c => r = .Ok(a@ref)
                match r@move
                    .Ok(_) => return 0
                    .Err(let n)
                        a = 2
                        return n
            """,
        ["rvGenCaseBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkT<T>(x: uniq/i32, v: T) -> Result<uniq/i32, T> => .Err(v@move)
            func rvGenCaseBad(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w0: u64 = 3
                keep(w0@raw@raw/(raw/u8), spare)
                match mkT(a, w0)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rvCaseKeptOk"] = """
            struct Full
                public init() => ()
            func reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)
            func touchR(r: uniq/Result<uniq/i32 during s, Full>) => ()
            func rvCaseKeptOk() -> Result<(), Full>
                var a: i32 = 0
                var r = reserve(a@uniq)
                let rr = r@uniq
                touchR(rr)
                match r@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCasePairOk"] = """
            struct Full
                public init() => ()
            enum Two {s}
                Both(Result<uniq/i32 during s, Full>, i32)
                Neither
            func both(x: uniq/i32) -> Two => .Both(.Ok(x), 3)
            func rvCasePairOk() -> Result<(), Full>
                var a: i32 = 0
                match both(a@uniq)@move
                    .Both(let item, let n)
                        let w = try item@move
                        w@follow = n
                    .Neither => return .Ok(())
                return .Ok(())
            """,
        ["rvCasePairPartBad"] = """
            struct Full
                public init() => ()
            enum Two {s}
                Both(Result<uniq/i32 during s, Full>, i32)
                Neither
            func both(x: uniq/i32) -> Two => .Both(.Ok(x), 3)
            func rvCasePairPartBad() -> i32
                var a: i32 = 0
                match both(a@uniq)@move
                    .Both(let item, let n)
                        a = 2
                        return n
                    .Neither => return 0
            """,
        ["rvCaseRefNestedOk"] = """
            func count2(x: uniq/i32) -> Result<Result<uniq/i32, i32>, i32> => .Ok(.Ok(x))
            func rvCaseRefNestedOk() -> i32
                var a: i32 = 0
                let r = count2(a@uniq)
                match r
                    .Ok(let inner)
                        match inner@follow
                            .Ok(_) => return 0
                            .Err(let code) => return code@follow
                    .Err(let code) => return code@follow
            """,
        ["rvCaseRefUniqSubjectBad"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefUniqSubjectBad() -> i32
                var a: i32 = 0
                var r = count(a@uniq)
                match r@uniq
                    .Ok(_) => return 0
                    .Err(let code) => return code@follow
            """,
        ["rvCaseElementBad"] = """
            struct Full
                public init() => ()
            func pair(x: uniq/i32) -> (Result<uniq/i32, Full>, i32) => (.Ok(x), 3)
            func rvCaseElementBad() -> Result<(), Full>
                var a: i32 = 0
                var t = pair(a@uniq)
                match t.0@move
                    .Ok(let w) => w@follow = 1
                    .Err(let e) => return .Err(e@move)
                return .Ok(())
            """,
        ["rvCaseFieldOfFreeOk"] = """
            struct Code
                public var n: i32
                public init(n: i32) => self.n = n
            func coded(x: uniq/i32) -> Result<uniq/i32, Code> => .Ok(x)
            func rvCaseFieldOfFreeOk() -> i32
                var a: i32 = 0
                match coded(a@uniq)@move
                    .Ok(_) => return 0
                    .Err(let e) => return e.n
            """,
        ["rvCaseRefTwiceOk"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefTwiceOk(c: bool) -> i32
                var a: i32 = 0
                var b: i32 = 5
                let r = count(a@uniq)
                var p: ref/i32 = b@ref
                match r
                    .Ok(_) => return 0
                    .Err(let code)
                        if c => p = code
                        return p@follow
            """,
        ["rvCaseRefTwiceBuiltBad"] = """
            func rvCaseRefTwiceBuiltBad(c: bool) -> i32
                var a: i32 = 0
                var b: i32 = 5
                var r: Result<uniq/i32, i32> = .Err(3)
                if c => r = .Ok(a@uniq)
                var p: ref/i32 = b@ref
                match r
                    .Ok(_) => return 0
                    .Err(let code)
                        if c => p = code
                        return p@follow
            """,
        ["rvCaseRefTwoOk"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefTwoOk(c: bool) -> i32
                var a: i32 = 0
                var d: i32 = 0
                let r = count(a@uniq)
                let s = count(d@uniq)
                match s
                    .Ok(_) => return 0
                    .Err(let first)
                        var p: ref/i32 = first
                        match r
                            .Ok(_) => return 1
                            .Err(let code)
                                if c => p = code
                                return p@follow
            """,
        ["rvCaseRefCycleOk"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefCycleOk(c: bool) -> i32
                var a: i32 = 0
                var b: i32 = 5
                let r = count(a@uniq)
                var p: ref/i32 = b@ref
                var q: ref/i32 = p
                match r
                    .Ok(_) => return 0
                    .Err(let code)
                        if c => p = code
                        if c => q = p
                        if c => p = q
                        return q@follow
            """,
        ["rvCaseRefTwiceHolderBad"] = """
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefTwiceHolderBad(c: bool) -> i32
                var a: i32 = 1
                var d: i32 = 0
                let s = RS.init(r: a@ref, n: 3)
                let n = s.n
                let r = count(d@uniq)
                var p: ref/i32 = n@ref
                match r
                    .Ok(_) => return 0
                    .Err(let code)
                        if c => p = code
                        let v = p@follow
                        a = 2
                        let w = v
                        return 0
            """,
        ["rvCaseRefCopyOk"] = """
            func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)
            func rvCaseRefCopyOk() -> i32
                var a: i32 = 0
                let r = count(a@uniq)
                match r
                    .Ok(_) => return 0
                    .Err(let code)
                        let q = code
                        return q@follow
            """,
        ["caseWriteR2Bad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2Bad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteR2Ok"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2Ok() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        let k = e
                        kk = 2
                        return 0
            """,
        ["caseWriteR2CleanOk"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2CleanOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var w: u64 = 3
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteR2ConstOk"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2ConstOk() -> u64
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, 3)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e) => return e
            """,
        ["caseWriteR2FieldBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2FieldBad() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                let w = s.n
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteR2KeptBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2KeptBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                let rr = res@uniq
                put(rr, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteOtherOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteOtherOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var oth = mk(b@uniq)
                let ro = res@uniq
                put(oth@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteOkCaseOk"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put2(dst: uniq/Result<uniq/i32 during s, u64>, y: uniq/i32 during s) => ()
            func caseWriteOkCaseOk() -> u64
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                put2(res@uniq, b@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e) => return e
            """,
        ["caseWriteR2LenderOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2LenderOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        return e
            """,
        ["caseWriteR2LenderUseOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2LenderUseOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        let k = e
                        return 0
            """,
        ["caseWriteR2KeptUseOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2KeptUseOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                let rr = res@uniq
                put(rr, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        let k = e
                        return 0
            """,
        ["caseWriteR2LaterBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2LaterBad() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var w = s.n
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                w = 7
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteR2ExposedBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2ExposedBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                var rr = res@uniq
                let pr = rr@raw
                put(rr, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["caseWriteR2BindUseOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2BindUseOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        let pe = e@raw
                        a = 2
                        let k = e
                        return 0
            """,
        ["caseWriteR2BindBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2BindBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        let pe = e@raw
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvResPartBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk2(x: uniq/i32 during s, v: RS during s) -> Result<uniq/i32 during s, u64> => .Err(v.n)
            func rvResPartBad() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var a: i32 = 0
                match mk2(a@uniq, s@move)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvResPartMixedBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk2(x: uniq/i32 during s, v: RS during s) -> Result<uniq/i32 during s, u64> => .Err(v.n)
            func rvResPartMixedBad(c: bool) -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var a: i32 = 0
                var res = mk2(a@uniq, s@move)
                if c => res = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvResTupBad"] = """
            func mk3(x: uniq/i32 during s, v: (ref/u8 during s, u64)) -> Result<uniq/i32 during s, u64> => .Err(v.1)
            func rvResTupBad() -> u64
                var kk: u8 = 1
                let t: (ref/u8, u64) = (kk@ref, 3)
                var a: i32 = 0
                match mk3(a@uniq, t)@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvResTupMixedBad"] = """
            func mk3(x: uniq/i32 during s, v: (ref/u8 during s, u64)) -> Result<uniq/i32 during s, u64> => .Err(v.1)
            func rvResTupMixedBad(c: bool) -> u64
                var kk: u8 = 1
                let t: (ref/u8, u64) = (kk@ref, 3)
                var a: i32 = 0
                var res = mk3(a@uniq, t)
                if c => res = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvwPartBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func putS(dst: uniq/Result<uniq/i32 during s, u64>, v: RS during s) => ()
            func rvwPartBad() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var a: i32 = 0
                var res = mk(a@uniq)
                putS(res@uniq, s@move)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvwPartBuiltBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func putS(dst: uniq/Result<uniq/i32 during s, u64>, v: RS during s) => ()
            func rvwPartBuiltBad() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var a: i32 = 0
                var res: Result<uniq/i32, u64> = .Ok(a@uniq)
                putS(res@uniq, s@move)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgFieldD"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xchgFieldD() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(s.n)
                let old = Kimi.Intrinsics.exchange(res@uniq, with: mk(b@uniq))
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgFieldExpD"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xchgFieldExpD() -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(s.n)
                let old = Kimi.Intrinsics.exchange(res@uniq, with: mk(b@uniq))
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        let pe = e@raw
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgFieldMixedBad"] = """
            struct RS {s}
                public let r: ref/u8 during s
                public let n: u64
                public init(r: ref/u8 during s, n: u64)
                    self.r = r
                    self.n = n
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xchgFieldMixedBad(c: bool) -> u64
                var kk: u8 = 1
                let s = RS.init(r: kk@ref, n: 3)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(s.n)
                var old = Kimi.Intrinsics.exchange(res@uniq, with: mk(b@uniq))
                if c => old = .Err(5)
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgUserD"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xch(dst: uniq/Result<uniq/i32 during s, u64> during t, v: Result<uniq/i32 during s, u64>) -> Result<uniq/i32 during s, u64> => v@move
            func xchgUserD() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(w)
                let old = xch(res@uniq, mk(b@uniq))
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgUserMixedBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xch(dst: uniq/Result<uniq/i32 during s, u64> during t, v: Result<uniq/i32 during s, u64>) -> Result<uniq/i32 during s, u64> => v@move
            func xchgUserMixedBad(c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(w)
                var old = xch(res@uniq, mk(b@uniq))
                if c => old = .Err(5)
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["cpyIntoD"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put2(dst: uniq/Result<uniq/i32 during s, u64>, src: ref/Result<uniq/i32 during s, u64>) => ()
            func cpyIntoD() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var src: Result<uniq/i32, u64> = .Err(w)
                var res = mk(a@uniq)
                put2(res@uniq, src@ref)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["cpyIntoBuiltBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func put2(dst: uniq/Result<uniq/i32 during s, u64>, src: ref/Result<uniq/i32 during s, u64>) => ()
            func cpyIntoBuiltBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var src: Result<uniq/i32, u64> = .Err(w)
                var res: Result<uniq/i32, u64> = .Ok(a@uniq)
                put2(res@uniq, src@ref)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgOldD"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xchgOldD() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(w)
                let old = Kimi.Intrinsics.exchange(res@uniq, with: mk(b@uniq))
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["xchgOldMixedBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func xchgOldMixedBad(c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var b: i32 = 0
                var res: Result<uniq/i32, u64> = .Err(w)
                var old = Kimi.Intrinsics.exchange(res@uniq, with: mk(b@uniq))
                if c => old = .Err(5)
                match old@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvwRefillOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func rvwRefillOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                res = mk(b@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["rvwRefillBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func rvwRefillBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                put(res@uniq, w)
                res = mk(b@uniq)
                put(res@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        let k = e
                        return 0
            """,
        ["caseWriteR2ExposedUseOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func caseWriteR2ExposedUseOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                var rr = res@uniq
                let pr = rr@raw
                put(rr, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        let k = e
                        return 0
            """,
        ["rw0v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw0v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                rr@follow = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw0u"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw0u(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                rr@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return 0
            """,
        ["rw1"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkO(x: uniq/i32) -> Option<Result<uniq/i32, u64>> => .Some(.Ok(x))
            func rw1(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkO(a)
                let rr = res@uniq
                rr@follow = .Some(.Err(w))
                match res@move
                    .Some(let item)
                        match item@move
                            .Ok(_) => return 0
                            .Err(let e)
                                kk = 2
                                return e
                    .None => return 0
            """,
        ["rw1v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkO(x: uniq/i32) -> Option<Result<uniq/i32, u64>> => .Some(.Ok(x))
            func rw1v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkO(a)
                let rr = res@uniq
                rr@follow = .Some(.Err(5))
                match res@move
                    .Some(let item)
                        match item@move
                            .Ok(_) => return 0
                            .Err(let e)
                                kk = 2
                                return e
                    .None => return 0
            """,
        ["rw2"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkT(x: uniq/i32) -> Result<uniq/i32, (u64, u64)> => .Ok(x)
            func rw2(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkT(a)
                let rr = res@uniq
                rr@follow = .Err((w, 1))
                match res@move
                    .Ok(_) => return 0
                    .Err(let t)
                        kk = 2
                        return t.0
            """,
        ["rw2v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkT(x: uniq/i32) -> Result<uniq/i32, (u64, u64)> => .Ok(x)
            func rw2v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkT(a)
                let rr = res@uniq
                rr@follow = .Err((5, 1))
                match res@move
                    .Ok(_) => return 0
                    .Err(let t)
                        kk = 2
                        return t.0
            """,
        ["rw3"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            struct Code
                public let n: u64
                public init(n: u64)
                    self.n = n
            func mkC(x: uniq/i32) -> Result<uniq/i32, Code> => .Ok(x)
            func rw3(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkC(a)
                let rr = res@uniq
                rr@follow = .Err(Code.init(n: w))
                match res@move
                    .Ok(_) => return 0
                    .Err(let c)
                        kk = 2
                        return c.n
            """,
        ["rw3v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            struct Code
                public let n: u64
                public init(n: u64)
                    self.n = n
            func mkC(x: uniq/i32) -> Result<uniq/i32, Code> => .Ok(x)
            func rw3v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mkC(a)
                let rr = res@uniq
                rr@follow = .Err(Code.init(n: 5))
                match res@move
                    .Ok(_) => return 0
                    .Err(let c)
                        kk = 2
                        return c.n
            """,
        ["rw4"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw4(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                let r2 = rr@follow@uniq
                r2@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw4v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw4v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                let r2 = rr@follow@uniq
                r2@follow = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw4b"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw4b(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                match res@uniq
                    .Ok(_) => ()
                    .Err(let p) => p@follow = w
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw4bv"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw4bv(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                match res@uniq
                    .Ok(_) => ()
                    .Err(let p) => p@follow = 5
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw5"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw5(a: uniq/i32, c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                if c => rr@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw5v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw5v(a: uniq/i32, c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                if c => rr@follow = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw6"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw6(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var n: u64 = 0
                var i: i32 = 0
                while i < 2
                    match res
                        .Ok(_) => n = 0
                        .Err(let e) => n = e@follow
                    let rr = res@uniq
                    rr@follow = .Err(w)
                    i = i + 1
                kk = 2
                return n
            """,
        ["rw6v"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw6v(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var n: u64 = 0
                var i: i32 = 0
                while i < 2
                    match res
                        .Ok(_) => n = 0
                        .Err(let e) => n = e@follow
                    let rr = res@uniq
                    rr@follow = .Err(5)
                    i = i + 1
                kk = 2
                return n
            """,
        ["rw7"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw7(a: uniq/i32, b: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let rr = res@uniq
                rr@follow = .Err(w)
                res = mk(b)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw8"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw8(a: uniq/i32, b: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var oth = mk(b)
                let ro = res@uniq
                let rt = oth@uniq
                rt@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["rw9"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rw9(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var b: i32 = 0
                var res = mk(a)
                let rr = res@uniq
                rr@follow = mk(b@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        b = 2
                        let k = e
                        return 0
            """,
        ["rwl"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func rwl() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                let rr = res@uniq
                rr@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        let k = e
                        return 0
            """,
        ["rwr"] = """
            func mkRi(x: uniq/i32) -> uniq/i32 => x
            func rwr(a: uniq/i32) -> i32
                var x: i32 = 1
                var h = mkRi(a)
                let hh = h@uniq
                hh@follow = x@uniq
                let n = h@follow
                x = 5
                return n
            """,
        ["rwry"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkR(x: uniq/u64) -> uniq/u64 => x
            func rwry(a: uniq/u64) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var h = mkR(a)
                let hh = h@uniq
                hh@follow = w@uniq
                let n = h@follow
                kk = 2
                return n
            """,
        ["rwryv"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkR(x: uniq/u64) -> uniq/u64 => x
            func rwryv(a: uniq/u64) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var z: u64 = 5
                var h = mkR(a)
                let hh = h@uniq
                hh@follow = z@uniq
                let n = h@follow
                kk = 2
                return n
            """,
        ["itConstStore"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func itConstStore() -> u64
                var a: i32 = 0
                var res = mk(a@uniq)
                let rr = res@uniq
                rr@follow = .Err(5)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        return e
            """,
        ["itRawStore"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func itRawStore(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let pr = res@raw
                unsafe => *pr = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["itRawCopy"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func itRawCopy(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                let p1 = res@raw
                let p2 = p1
                unsafe => *p2 = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["itTupleRef"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func itTupleRef(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var t = (res@uniq, 7)
                t.0@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["itTwoDeref"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func itTwoDeref(a: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var rr = res@uniq
                let rrr = rr@uniq
                rrr@follow@follow = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["vMoveRet"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vMoveRet() -> u64
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                let rr = res@uniq
                rr@follow = res2@move
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        let k = e
                        return k
            """,
        ["vRefillMove"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vRefillMove(a: uniq/i32, b: uniq/i32) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var res = mk(a)
                var res2 = mk(b)
                let rr = res@uniq
                rr@follow = .Err(w)
                res = res2@move
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        kk = 2
                        return e
            """,
        ["vParamReborrow"] = """
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vParamReborrow(q: uniq/u64) -> u64
                var a: i32 = 0
                var res = mk(a@uniq)
                let rq = q@follow@uniq
                rq@follow = 7
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        return e
            """,
        ["vRefOwnLoan"] = """
            func mkRi(x: uniq/i32) -> uniq/i32 => x
            func vRefOwnLoan() -> i32
                var a: i32 = 1
                var z: i32 = 4
                var h = mkRi(a@uniq)
                let hh = h@uniq
                hh@follow = z@uniq
                let n = h@follow
                a = 5
                z = 6
                return n
            """,
        ["rwh"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkP(x: uniq/u64) -> (uniq/u64, i32) => (x, 1)
            func rwh(a: uniq/u64) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var t = mkP(a)
                let tt = t@uniq
                tt@follow = (w@uniq, 2)
                let n = t.0@follow
                kk = 2
                return n
            """,
        ["rwhv"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mkP(x: uniq/u64) -> (uniq/u64, i32) => (x, 1)
            func rwhv(a: uniq/u64) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var z: u64 = 5
                var t = mkP(a)
                let tt = t@uniq
                tt@follow = (z@uniq, 2)
                let n = t.0@follow
                kk = 2
                return n
            """,
        ["vLaterMixed"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vLaterMixed() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                let rr = res@uniq
                rr@follow = res2@move
                res2 = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["iLaterMixed"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func iLaterMixed() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                let rr = res@uniq
                var i: i32 = 0
                while i < 2
                    rr@follow = res2@move
                    res2 = .Err(w)
                    i = i + 1
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["vEarlierMixed"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vEarlierMixed() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var c: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(c@uniq)
                res2 = .Err(w)
                res2 = mk(b@uniq)
                let rr = res@uniq
                rr@follow = res2@move
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["iEarlierMixed"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func iEarlierMixed() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var c: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(c@uniq)
                res2 = .Err(w)
                let rr = res@uniq
                rr@follow = res2@move
                res2 = mk(b@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["vLaterMixedDirect"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vLaterMixedDirect() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                res = res2@move
                res2 = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["iLaterMixedDirect"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func iLaterMixedDirect() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                var i: i32 = 0
                while i < 2
                    res = res2@move
                    res2 = .Err(w)
                    i = i + 1
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["vRefillOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vRefillOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                res = .Err(w)
                res = mk(b@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["iRefillBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func iRefillBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                res = mk(b@uniq)
                res = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["vLaterWholeOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vLaterWholeOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                var k: u64 = 0
                match res@move
                    .Ok(_) => k = 0
                    .Err(let e) => k = e
                res = .Err(w)
                a = 2
                kk = 2
                return k
            """,
        ["iEarlierWholeBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func iEarlierWholeBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                var k: u64 = 0
                res = .Err(w)
                match res@move
                    .Ok(_) => k = 0
                    .Err(let e) => k = e
                a = 2
                kk = 2
                return k
            """,
        ["wrapLaterPartOk"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func wrapLaterPartOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                let k = w.r@follow
                w.r = s.n@ref
                a = 2
                return k
            """,
        ["wrapEarlierPartBad"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func wrapEarlierPartBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                w.r = s.n@ref
                let k = w.r@follow
                a = 2
                return k
            """,
        ["vArgRefillOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vArgRefillOk(p: Result<uniq/i32 during o, u64>) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = p@move
                res = mk(a@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["vBranchOtherPath"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func vBranchOtherPath(c: bool) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var res = mk(a@uniq)
                if c
                    res = .Err(w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        let k = e
                        return 0
            """,
        ["tPartWholeOk"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tPartWholeOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                w.r = s.n@ref
                w = s.wrap()
                let k = w.r@follow
                a = 2
                return k
            """,
        ["tWholePartBad"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tWholePartBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                w = s.wrap()
                w.r = s.n@ref
                let k = w.r@follow
                a = 2
                return k
            """,
        ["tPartMoveBad"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tPartMoveBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                var v = s.wrap()
                v.r = s.n@ref
                w = v@move
                let k = w.r@follow
                a = 2
                return k
            """,
        ["tPartRefillMoveOk"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tPartRefillMoveOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                var v = s.wrap()
                v.r = s.n@ref
                v = s.wrap()
                w = v@move
                let k = w.r@follow
                a = 2
                return k
            """,
        ["tCallPartRefillOk"] = """
            func idr(x: ref/i32) -> ref/i32 during x => x
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tCallPartRefillOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w = s.wrap()
                w.r = idr(s.n@ref)
                w = s.wrap()
                let k = w.r@follow
                a = 2
                return k
            """,
        ["tCallPartKeepsBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func errOf(x: uniq/i32, v: u64) -> Result<uniq/i32, u64> => .Err(v)
            struct RV {s}
                public var p: Result<uniq/i32 during s, u64>
                public init(p: Result<uniq/i32 during s, u64>)
                    self.p = p@move
            func mkv(x: uniq/i32) -> RV during x => RV.init(p: .Ok(x))
            func tCallPartKeepsBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var v = mkv(a@uniq)
                v.p = errOf(b@uniq, w)
                match v.p@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["tKeepsBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func errOf(x: uniq/i32, v: u64) -> Result<uniq/i32, u64> => .Err(v)
            func tKeepsBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                res = errOf(b@uniq, w)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["tKeepsRefillOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func errOf(x: uniq/i32, v: u64) -> Result<uniq/i32, u64> => .Err(v)
            func tKeepsRefillOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = errOf(b@uniq, w)
                res = mk(a@uniq)
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["tThroughDirectBad"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tThroughDirectBad() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w1 = s.wrap()
                var w2 = s.wrap()
                w2.r = s.n@ref
                let rw = w1@uniq
                rw@follow = w2@move
                let k = w1.r@follow
                a = 2
                return k
            """,
        ["tThroughDirectRefillOk"] = """
            struct WV {s}
                public var r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
            struct RS {s}
                public let r: ref/i32 during s
                public let n: i32
                public init(r: ref/i32 during s, n: i32)
                    self.r = r
                    self.n = n
                public func wrap(self: ref/Self) -> WV during self => WV.init(r: self.n@ref, n: 0)
            func tThroughDirectRefillOk() -> i32
                var a: i32 = 1
                let s = RS.init(r: a@ref, n: 3)
                var w1 = s.wrap()
                var w2 = s.wrap()
                w2.r = s.n@ref
                w2 = s.wrap()
                let rw = w1@uniq
                rw@follow = w2@move
                let k = w1.r@follow
                a = 2
                return k
            """,
        ["tWriteSourceMoveBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()
            func tWriteSourceMoveBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                var res2 = mk(b@uniq)
                put(res2@uniq, w)
                res = res2@move
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
        ["tLoopScopeBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func tLoopScopeBad() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res2 = mk(b@uniq)
                var out: u64 = 0
                var i: i32 = 0
                while i < 2
                    var res = res2@move
                    res2 = .Err(w)
                    match res@move
                        .Ok(_) => out = 0
                        .Err(let e) => out = e
                    i = i + 1
                a = 2
                b = 2
                kk = 2
                return out
            """,
        ["tLoopScopeOk"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func tLoopScopeOk() -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res2 = mk(b@uniq)
                var out: u64 = 0
                var i: i32 = 0
                while i < 2
                    var res = res2@move
                    match res@move
                        .Ok(_) => out = 0
                        .Err(let e) => out = e
                    res2 = .Err(w)
                    res2 = mk(b@uniq)
                    i = i + 1
                a = 2
                b = 2
                kk = 2
                return out
            """,
        ["tArgThroughBad"] = """
            func keep(slot: raw/(raw/u8), value: raw/u8) => ()
            func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)
            func tArgThroughBad(p: Result<uniq/i32 during o, u64>) -> u64
                var kk: u8 = 1
                let r = kk@uniq
                var spare: raw/u8 = r@follow@raw
                var w: u64 = 3
                keep(w@raw@raw/(raw/u8), spare)
                var a: i32 = 0
                var b: i32 = 0
                var res = mk(a@uniq)
                let rr = res@uniq
                rr@follow = p@move
                match res@move
                    .Ok(_) => return 0
                    .Err(let e)
                        a = 2
                        b = 2
                        kk = 2
                        return e
            """,
    };

    // The coverage table's rows (a5v-u6-state.md), by exposure.
    [Theory]
    [InlineData("fScalarLetPtrOk", "")] // V, an address of a `let` local (fail-before: the untracked rule sent the store to E)
    [InlineData("fScalarVarPtrOk", "")] // V, the same of a `var` local (fail-before)
    [InlineData("fScalarUsedAfterBad", "fScalarUsedAfterBad: kk = 2")] // I, w carries r's Loan and is read after
    [InlineData("fScalarPtrUsedAfterBad", "fScalarPtrUsedAfterBad: kk = 2")] // I, the pointer addressing w is used after (15.6: a use of w)
    [InlineData("eStorageEndOk", "")] // V, w declared before kk: its storage end observes nothing (15.6.6; fail-before)
    [InlineData("eStorageEndBad", "eStorageEndBad: kk = 2")] // I, as eStorageEndOk, w read after
    [InlineData("fElemPtrNoSliceOk", "")] // V, an element's address names the root's holder (fail-before)
    [InlineData("fElemUsedAfterBad", "fElemUsedAfterBad: kk = 2")] // I, another element read after: the whole holder carries the Loan
    [InlineData("fWholePtrLetOk", "")] // V, a whole array's address (fail-before)
    [InlineData("fWholeUsedAfterBad", "fWholeUsedAfterBad: kk = 2")] // I
    [InlineData("fTupleScalarPtrOk", "")] // V, a Tuple of Scalars (fail-before)
    [InlineData("fTupleUsedAfterBad", "fTupleUsedAfterBad: kk = 2")] // I
    [InlineData("fStructScalarPtrOk", "")] // V, a struct of Scalar Fields (fail-before)
    [InlineData("fFieldPtrOk", "")] // V, a Field's address names the struct's holder (fail-before)
    [InlineData("fStructUsedAfterBad", "fStructUsedAfterBad: kk = 2")] // I, another Field read after
    [InlineData("fUniqScalarRawOk", "")] // V, a raw pointer formed through an exclusive borrow carries its Loan (15.6 Addresses; fail-before)
    [InlineData("fUniqScalarRawBad", "fUniqScalarRawBad: kk = 2")] // I
    [InlineData("qElemUniqOk", "")] // V, an exclusive borrow of an element, stored in a local (fail-before)
    [InlineData("qElemUniqBad", "qElemUniqBad: kk = 2")] // I
    [InlineData("eUniqFieldOk", "")] // V, an exclusive borrow of a Field, stored (fail-before)
    [InlineData("eUniqFieldBad", "eUniqFieldBad: kk = 2")] // I
    [InlineData("eSharedOnlyOk", "")] // V, a shared borrow only: no exposed holder, the call writes nothing past it (15.6.4, 5.2.1 condition 3)
    [InlineData("kCalleeConvOk", "")] // V, a call result tied to an exclusive argument (fail-before: the untracked rule's call-result arm)
    [InlineData("kCalleeConvBad", "kCalleeConvBad: kk = 2")] // I, a pointer read from w's u64 bytes reaches storage the body does not own (15.6 Holders)
    [InlineData("kCalleeConvUsedAfterBad", "kCalleeConvUsedAfterBad: kk = 2")] // I, the result, carrying w's Loan, is used after: a use of w (15.6)
    [InlineData("kCalleeConvReadBad", "kCalleeConvReadBad: kk = 2")] // I, w, which carries spare, is read after (15.6 Holders)
    [InlineData("kCalleeRefOk", "")] // V, a result whose Type holds no raw pointer keeps its exclusive Loan only (15.6.4)
    [InlineData("fSliceKeepDirectOk", "")] // V, a range selection's storage address (fail-before)
    [InlineData("fSliceUsedAfterBad", "fSliceUsedAfterBad: kk = 2")] // I
    [InlineData("aSliceTupleNoWriteOk", "")] // V, an always-failing position is a Warning (4.7.4; fail-before)
    [InlineData("qPunLoanOk", "")] // V, Raw.initialize over a punned Place of a Loan-free local, unused after (fail-before)
    [InlineData("uHandleBytesOk", "")] // V, a handle local's bytes read at a row storing only a u8 (fail-before)
    [InlineData("uHandleBytesBad", "uHandleBytesBad: kk = 2")] // I, a stepping row over a handle's bytes (PLAN G785)
    [InlineData("qIntChainNarrowOk", "")] // V, the row stores only a u8 (fail-before)
    [InlineData("sBufOk", "")] // V, a byte buffer read at raw/u8: only a u8 past it (fail-before)
    [InlineData("sPairOk", "")] // V, as sBufOk over (u32, u32) (fail-before)
    [InlineData("sTupElemOk", "")] // V, a punned Tuple's element raw/u8 (fail-before)
    [InlineData("sArrElemOk", "")] // V, a punned array's elements raw/u8 (fail-before)
    [InlineData("sBufBad", "sBufBad: kk = 2")] // I, a stepping row over owner Scalar bytes reaches storage the body does not own (15.6 Holders)
    [InlineData("sPairBad", "sPairBad: kk = 2")] // I
    [InlineData("sTupElemBad", "sTupElemBad: kk = 2")] // I
    [InlineData("sArrElemBad", "sArrElemBad: kk = 2")] // I
    [InlineData("sPtrPartOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("sPtrPartBad", "sPtrPartBad: kk = 2")] // I
    [InlineData("qTwoHopOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("fPunChainBad", "fPunChainBad: kk = 2")] // I, a pointer punned over w's bytes read on
    [InlineData("qPastHopU64Bad", "qPastHopU64Bad: kk = 2")] // I
    [InlineData("qTupScalarReadOk", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("ePastScalarOk", "")] // V, past a raw/u8 layer only a u8 is stored (5.7 Calls)
    [InlineData("ePastScalarU64Ok", "")] // V, as ePastScalarOk over a u64
    [InlineData("ePastScalarBad", "ePastScalarBad: kk = 2")] // I, x used after
    [InlineData("ePastTupScalarOk", "")] // V, past a Tuple of raw/u8 layers only u8s are stored
    [InlineData("ePastTupScalarBad", "ePastTupScalarBad: kk = 2")] // I, x used after
    [InlineData("ePutScalarOk", "")] // V, a parameter's raw/u8 admits no Loan (5.7 Calls)
    [InlineData("ePutScalarHOk", "")] // V, as ePutScalarOk into a Loan-holding holder
    [InlineData("dW2Bad", "dW2Bad: kk = 2")] // I, a declaration's own layer addressing a Loan-free local (the declared step)
    [InlineData("dCellBad", "dCellBad: kk = 2")] // I, as dW2Bad over a u64
    public void AnExposedLocalIsAHolderWhateverItsType(string form, string expected)
    {
        var c = MirBuildTest.Compile(ExposedShapes + ExposedForms[form] + "\npublic func main() => ()\n");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // H's coverage table (a5v-u6flow-design.md, section 1 and R1.2), each row labelled from SPEC 15.6 Holders and Loans (O-230 Q1 (a),
    // O-364 (a): as written, a Scalar part's Copy included), 15.6.4 and 5.7 Calls; rows marked "with G935's rule R" are invalid and keep
    // today's acceptance until Binding retains an Origin-free input's own value (PLAN G935). The tryErr, case and rvCase rows are the
    // Case bound's (the owner's O-383 (b)): a value Moved or Copied out of a Case payload of a call's result, a payload of a payload
    // included, directly or through a shared reference to the result, carries only the Loans the result can hold through that Case;
    // a Field of the result or of a payload, and a value the body built, keep O-364 (a)'s rule.
    [Theory]
    [InlineData("cpyOutBad", "cpyOutBad: kk = 2")] // I, z, a Copy of w (which carries r's Loan), is read after (15.6 Holders' Copy sentence; U6's F1)
    [InlineData("cpyOutOk", "")] // V
    [InlineData("cpyPunBad2", "cpyPunBad2: kk = 2")] // I, z copied on into the exposed w2 and a pointer read over w2's bytes (U6's F1)
    [InlineData("cpyPunOk2", "")] // V
    [InlineData("cpyPunDirectBad2", "cpyPunDirectBad2: kk = 2")] // I, the control: the Copy straight into the exposed local (U6's holders)
    [InlineData("cpyHolderBad", "cpyHolderBad: kk = 2")] // I, the control: into a Loan-holding Tuple (a holder by its Type)
    [InlineData("cpyTupOutBad", "cpyTupOutBad: kk = 2")] // I, a Scalar part of an exposed Tuple holder copied out (accepted before on every build)
    [InlineData("cpyTupOutOk", "")] // V
    [InlineData("cpyTupPunBad2", "cpyTupPunBad2: kk = 2")] // I, the same re-punned (accepted before on every build)
    [InlineData("cpyTupAggBad", "cpyTupAggBad: kk = 2")] // I, into an aggregate built by value (15.6 Loans bullet 1)
    [InlineData("cpyTupAggOk", "")] // V
    [InlineData("loopCpyBad", "loopCpyBad: kk = 2")] // I, a = b in a loop: the second iteration's a holds the first's Copy (liveness's fixed point)
    [InlineData("loopCpyOk", "")] // V
    [InlineData("capCpyBad", "capCpyBad: kk = 2")] // I, a Closure capturing the Copy (15.6 Loans bullet 1)
    [InlineData("capCpyOk", "")] // V
    [InlineData("argUseBad", "argUseBad: kk = 2")] // I, the Copy passed to a call after kk = 2 (a use)
    [InlineData("arithOk", "")] // V, an arithmetic result carries nothing (A3 5's val)
    [InlineData("cpyResultBad", "cpyResultBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R) (an Origin-free input's own value at a result that can hold it, 15.6.4)
    [InlineData("cpyResultOk", "")] // V
    [InlineData("cpyFieldBad", "cpyFieldBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R) (a constructor's Field holds the input by value)
    [InlineData("cpyFieldOk", "")] // V
    [InlineData("narrowResultOk", "")] // V, a u8 result cannot hold a u64 or a part of one (15.6.4)
    [InlineData("intFirstBad", "intFirstBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R) (put64 stores v at d: 5.7 Calls, 5.2.1 Retained dependencies)
    [InlineData("intFirstPunBad", "intFirstPunBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R)
    [InlineData("intFirstPunOk", "")] // V
    [InlineData("storeCopyBad", "storeCopyBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R) (set stores v through x into a)
    [InlineData("storeCopyOk", "")] // V
    [InlineData("storeSafeOk", "")] // V, a safe store of a constant
    [InlineData("intPastBad", "intPastBad: kk = 2")] // I; kk = 2 with G935's rule R (the storage past a parameter's raw layer without an Origin)
    [InlineData("intPastPunBad2", "intPastPunBad2: kk = 2")] // I; kk = 2 with G935's rule R
    [InlineData("intPastComposedBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("ownerQBad", "ownerQBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R)
    [InlineData("ownerQOk", "")] // V
    [InlineData("intPastScalarOk", "")] // V, the control: w0 never punned, so it carries nothing
    [InlineData("cpyNoHolderOk", "")] // V, a Copy of a local that carries nothing
    [InlineData("resultPlainOk", "")] // V
    [InlineData("sharedSrcOk", "")] // V, a shared-only source (5.2.1 condition 3)
    [InlineData("cpyReplOk", "")] // V, z = 5 replaces the Copy (15.6 Holders: completely replaced)
    [InlineData("replOk", "")] // V
    [InlineData("partWriteBad", "partWriteBad: kk = 2")] // I, a part write ends none (15.6 Holders)
    [InlineData("rvPastU64HolderBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("rvPastU8OwnBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("rvPastU8Ok", "")] // V, past a parameter's raw/u8 layer the u8 admits no raw/u8 own value (15.6.4's oneLayer)
    [InlineData("rvPastU8UniqOk", "")] // V
    [InlineData("rvPastU8UniqBad", "rvPastU8UniqBad: y@follow = 5")] // I, x itself receives v, which addresses t
    [InlineData("rvCompRawBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("rvCompTupBad", "")] // V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("rvCompRawOk", "")] // V
    [InlineData("rvTupPartSafeBad", "rvTupPartSafeBad: a = 2")] // I (15.6 Holders' Copy sentence as written, O-364 (a)): a Scalar part of a Loan-holding Tuple copied, the owner written, the Copy used
    [InlineData("rvTupPartSafeOk", "")] // V
    [InlineData("rvFieldSafeBad", "rvFieldSafeBad: a = 2")] // I (O-364 (a)): the same with a struct Field
    [InlineData("rvFieldSafeOk", "")] // V
    [InlineData("rvReborrowRetBad", "")] // V by the owner's O-437 (b) (I under O-364 (a), its name's label): a Scalar read through keep's reference result carries only what KI can hold, nothing, though the reference was reborrowed through another holder
    [InlineData("rvReborrowUseBad", "")] // V by O-437 (b): the same used after x.v = 5
    [InlineData("rvReborrowUseOk", "")] // V
    // The referent bound (the owner's O-437 (b)): a Copy read through a reference a call returns carries only the Loans its referent
    // Type can hold; an index expression is such a read (SPEC 4.7.1: the Place `v.index(0)@follow` selects).
    [InlineData("arView", "")] // V by O-437 (b): the i32 read through nested UniqSlice views' index result carries nothing
    [InlineData("viewRet", "")] // V by O-437 (b): the element of a local array's view, returned past the array's end
    [InlineData("viewWrite", "")] // V by O-437 (b): the element Copy, used after a write of the array
    [InlineData("viewWriteOk", "")] // V
    [InlineData("viewRefUseBad", "viewRefUseBad: a[1]; viewRefUseBad: a[1] = 5; viewRefUseBad: var a: Array<i32> = [1, 2]")] // I (15.6.4, 15.6): the reference itself retains the view's borrow and is used after the write; `v[0]@ref` is a Borrow the body forms through index's reference (4.7.1), so the i32 read through it keeps O-364 (a) and is returned past a's end
    [InlineData("sliceRet", "")] // V (4.7.1: a Slice element retains s.source's shared Loan, whose reach a carries nothing)
    [InlineData("sliceWrite", "")] // V
    [InlineData("elemRefBad", "elemRefBad: x = 2")] // I (4.7.1, O-437 (b)): an element that stores a reference keeps its Loan, its Type holding one
    [InlineData("refGetBad", "")] // V by O-437 (b) (I under O-364 (a), its name's label): a getter's reference result into a Loan-holding struct; the i32 read through it carries nothing
    [InlineData("refReadBad", "refReadBad: a = 2")] // I (O-364 (a), kept by O-437 (b)): the same read through a reference the body forms
    [InlineData("viewRefCopy", "")] // V by O-437 (b): index's reference result kept in a local, then read through
    [InlineData("viewRefReborrowBad", "viewRefReborrowBad: var a: Array<i32> = [1, 2]")] // I by O-437 (b) as written: q, a reference the body forms through r, keeps O-364 (a) (it reaches v, which carries the uniq Loan on a)
    [InlineData("dictPayload", "")] // V: tryGet's Option payload reference; d carries no Loan, so V under O-364 (a) too
    [InlineData("optPayloadGet", "")] // V by O-437 (b) where an Option payload of a call's result is the call's reference (I under O-364 (a))
    [InlineData("tupPartGet", "")] // V by O-437 (b): r is the call's reference as a part of its result, a Tuple element, as optPayloadGet's Case payload
    [InlineData("tupMixedBad", "tupMixedBad: a = 2")] // I (O-364 (a)): on the path through the `if`, r is `s.n@ref`, a reference the body forms, so t holds a value no call returned
    [InlineData("fieldPartGet", "")] // V by O-437 (b): a reference Field of the call's result, held whole in q
    [InlineData("wrapGet", "")] // V by O-437 (b): `w.r` is a reference the call returned as a part of its result, held whole in w and read in place
    [InlineData("wrapDirect", "")] // V by O-437 (b): the same without a local, `s.wrap().r@follow`
    [InlineData("wrapMixedBad", "wrapMixedBad: a = 2")] // I (O-364 (a)): on the path through the `if`, w.r is `s.n@ref`, a reference the body forms, so w holds a value no call returned
    [InlineData("wrapHopBad", "wrapHopBad: a = 2")] // I (O-437 (b): a reference the body forms keeps O-364 (a)): q reborrows w.r
    // The referent bound at a conformance index's element (MV1, PLAN G1694): an index expression reads the referent of the reference
    // `index` returns, the call's own result read directly (SPEC 4.7.1), so an element of a Type that holds no Loan carries none of the
    // Loans of what that reference reaches (15.6's bound and its `v[0]` example). The start covers any root: an Array or view element of
    // a Loan-free Type that a Loan-carrying holder holds, a plain local's (mvHolderElem) as well as one through a stored view or Reborrow.
    // An element whose Type holds a Loan, a part of it included, and a Borrow the body forms of the element keep O-364 (a); a fixed
    // array's element is a built-in projection (4.7.1), not a call's referent. Fail-before: each V row and the record lists of
    // mvViewExclBad, mvViewThreeExclBad, mvMixedViewBad and mvDefaultArgExclBad.
    [InlineData("mvViewTwo", "")] // V (4.7.1, 15.6's bound): `s[0]` of a view stored through two `uniq` layers carries nothing
    [InlineData("mvReborrowElem", "")] // V (4.7.1, 15.6's bound): `a[0]` of a stored Reborrow, met before the Reborrow's Deref
    [InlineData("mvViewExcl", "")] // V: s is not used after the exclusive element borrow
    [InlineData("mvViewExclBad", "mvViewExclBad: (rr@follow)[2]@uniq")] // I (4.8.4, 15.6.2): the exclusive element borrow while s, which Loans the whole Array, is used after it; x carries nothing
    [InlineData("mvArrayWrite", "")] // V (4.7.1, 15.6's bound): x carries nothing, so the Array's write meets no live Loan
    [InlineData("mvElemRefBad", "mvElemRefBad: values[1]; mvElemRefBad: values[1] = 5; mvElemRefBad: values[1]; mvElemRefBad: x + values[1]")] // I (15.6, O-364 (a)): q is a Borrow the body forms through index's reference, so x carries r's uniq Loan on values
    [InlineData("mvViewThree", "")] // V (4.7.1, 15.6's bound): a view through three layers, returned past values' end
    [InlineData("mvViewThreeExclBad", "mvViewThreeExclBad: (rrr@follow@follow)[2]@uniq")] // I (4.8.4, 15.6.2): mvViewExclBad through three layers
    [InlineData("mvPathDirect", "")] // V (15.6): the direct path reads through r's value, which reaches v alone
    [InlineData("mvReborrowRetBad", "mvReborrowRetBad: var v: i32 = 1")] // I by SPEC 15.6 as written (the owner's O-619 (a)): a, a Reborrow the body forms, reaches r, which carries the uniq Loan on v
    [InlineData("mvReborrowUseBad", "mvReborrowUseBad: v = 5")] // I by SPEC 15.6 as written (the owner's O-619 (a)): the same used after v = 5
    [InlineData("mvReborrowThreeBad", "mvReborrowThreeBad: v = 5")] // I by SPEC 15.6 as written (the owner's O-619 (a)): the same through three layers
    [InlineData("mvFieldArray", "")] // V (4.7.1, 15.6's bound): an `Array<i32>` Field's element beside a reference Field
    [InlineData("mvFieldFixedBad", "mvFieldFixedBad: v = 5")] // I (4.7.1: a fixed array's element is a built-in projection, no call): x carries w's shared Loan on v
    [InlineData("mvRefElemsBad", "mvRefElemsBad: v = 5")] // I (15.6): an `Array<ref/i32>` element keeps its Loan, its Type holding one
    [InlineData("mvMixedView", "")] // V (4.7.1, 15.6's bound): a view through a shared layer over an exclusive one
    [InlineData("mvMixedViewBad", "mvMixedViewBad: r[2] = 7")] // I (4.8.4): a write through r while s, which Loans the whole Array, is used after it
    [InlineData("mvParamWrite", "")] // V (4.7.1, 15.6's bound): the write through the parameter meets no live Loan
    [InlineData("mvParamElemRefBad", "mvParamElemRefBad: values[1]; mvParamElemRefBad: values[1] = 5")] // I (15.6, O-364 (a)): mvElemRefBad's Borrow over a parameter's referent
    [InlineData("mvClosure", "")] // V (4.7.1, 15.6's bound) in a Closure's body
    [InlineData("mvClosureElemRefBad", ": var values: Array<i32> = [1, 2, 3]")] // I (15.6, O-364 (a)): mvElemRefBad's Borrow in a Closure's body
    [InlineData("mvAccessor", "")] // V (4.7.1, 15.6's bound): `a[0]` of a Reborrow of an accessor's result
    [InlineData("mvAccessorElemRefBad", "mvAccessorElemRefBad: var b = B.init()")] // I (15.6, O-364 (a)): a Borrow the body forms of the accessor result's element
    [InlineData("mvDefaultArg", "")] // V (7.2.3, 4.7.1, 15.6's bound): the default `s[0]` evaluated at the call
    [InlineData("mvDefaultArgExclBad", "mvDefaultArgExclBad: (rr@follow)[2]@uniq")] // I (15.6.2): the exclusive element borrow through rr while a is used after it
    [InlineData("mvHolderElem", "")] // V (4.7.1, 15.6's bound): `ws[0].a[1]` of a plain local, the inner `index`'s referent an `i32` read directly
    [InlineData("mvHolderFieldBad", "mvHolderFieldBad: v = 5")] // I (O-364 (a)): `ws[0].n`, the element W holds a Loan, so its Field carries ws's shared Loan on v
    [InlineData("mvTupleElemPartBad", "mvTupleElemPartBad: v = 5")] // I (15.6): the element `(i32, ref/i32)` holds a Loan, so its Loan-free part `.0` keeps it; the start tests the element's Type, not the part's
    [InlineData("mvFixedReborrowBad", "mvFixedReborrowBad: var values: [3 of i32] = [1, 2, 3]")] // I by SPEC 15.6 as written (the owner's O-619 (a); 4.7.1: a fixed array's element is a built-in projection): mvReborrowElem's fixed-array twin, x carries r's uniq Loan on values
    [InlineData("rvDerefPlainOk", "")] // V, the control: r reaches x only, which carries nothing
    [InlineData("rvCopyUseBad", "rvCopyUseBad: kk = 2")] // I, the Copy by assignment into an initialized local: d carries w0's Loans and is read after (15.6 Holders' Copy sentence)
    [InlineData("rvPutROk", "")] // V, a Scalar argument the builder spills into a temporary before a borrow argument; d is not used after
    [InlineData("rvPutRNoKeepOk", "")] // V, the same with d read after and no keep: w0 carries nothing, so neither does its Copy in the temporary
    [InlineData("rvPutTROk", "")] // V, the spill before a borrow argument in a generic call (T = u64); d is not used after
    [InlineData("rvPickSpillOk", "")] // V, the spill in a call whose result is stored into an exposed local; e is not used after
    [InlineData("tryErrLocal", "")] // V (the owner's O-383 (b)): the Err payload `try` Moves out of reserve's result carries none, Full holding no Loan
    [InlineData("tryErrMatchLocal", "")] // V (O-383 (b)): the same by an explicit match, the result Moved whole into the Subject
    [InlineData("tryErrLetLocal", "")] // V (O-383 (b)): the result Moved whole into a local first is still the call's result
    [InlineData("tryErrExposedE", "")] // V (O-383 (b)): the payload carries none into an exposed binding either
    [InlineData("tryErrParamOk", "")] // V, the control: the lender is a parameter's referent
    [InlineData("tryErrFreshOk", "")] // V, the control: a fresh Err is returned
    [InlineData("caseHoldsUseBad", "caseHoldsUseBad: a = 2")] // I, a Case whose payload Type holds the reference: e carries the result's Loan on a
    [InlineData("caseHoldsUseOk", "")] // V
    [InlineData("casePartHoldsBad", "casePartHoldsBad: a = 2")] // I (O-364 (a) within the Case): a Scalar beside the reference in the payload, copied out of the binding
    [InlineData("caseBuiltLocal", "caseBuiltLocal: var a: i32 = 0")] // I (O-364 (a); O-383 (b) bounds a call's result only): a value the body built, its Err payload returned past a's end
    [InlineData("callFieldSafeBad", "callFieldSafeBad: a = 2")] // I (O-364 (a)): a struct Field of a call's result, which O-383 (b) does not bound
    [InlineData("tryErrRefRead", "")] // V (O-383 (b); I before the Middle's reading of 2026-11-17): a Copy out of the payload through a shared reference to the result is bounded like a Move
    [InlineData("caseOwnValueBad", "caseOwnValueBad: kk = 2; caseOwnValueBad: var a: i32 = 0")] // I: the Err Case, u64, holds v's own value, which the payload Type does not show; kk = 2 since the A5 landing (MirBorrows.Holders' Mixing: a result that keeps by Value an input that may carry a Loan is no Case bound), and `var a` a record on a program rejected anyway (DECISIONS Q13)
    [InlineData("rvCaseNestedTryOk", "")] // V (O-383 (b), a Case payload of a Case payload): through Ok then Err the result holds a Full; two `try`s
    [InlineData("rvCaseOptionOk", "")] // V (O-383 (b)): through Some then Err, a fallible iterator's `Option<Result<..>>`
    [InlineData("rvCaseNestedOk", "")] // V (O-383 (b)): the same by two nested matches
    [InlineData("rvCaseNestedHoldsBad", "rvCaseNestedHoldsBad: a = 2")] // I, the other side: through Ok then Err the result holds the reference on a
    [InlineData("rvCaseNestedBuiltBad", "rvCaseNestedBuiltBad: var a: i32 = 0")] // I (O-364 (a)): the payload's binding also receives a value the body built, so it is no Case payload of a call's result only
    [InlineData("rvCaseFieldResBad", "rvCaseFieldResBad: var a: i32 = 0")] // I (O-364 (a)'s Field rule before the Case): a Case payload of a Field of a call's result carries what the holder carries
    [InlineData("rvCasePayloadFieldBad", "rvCasePayloadFieldBad: var a: i32 = 0")] // I (O-364 (a)): the same Field rule inside a payload, a Case payload of a Field of the Ok payload
    [InlineData("rvCaseUniqOk", "")] // V (O-383 (b)): an exclusive borrow of the call's result passed to a call does not unbound it (15.6.4: touchR retains nothing)
    [InlineData("rvCaseRawOk", "")] // V (O-383 (b)): the result's address formed and never stored through (a store through it is the body's own, itRawStore, R4-M250)
    [InlineData("rvCaseRefCodeOk", "")] // V (O-383 (b)): a Copy out of the payload through the shared match Subject is bounded like a Move
    [InlineData("rvCaseRefHoldsBad", "rvCaseRefHoldsBad: a = 2")] // I (O-364 (a) within the Case): through the shared Subject, a Scalar beside the reference in the payload
    [InlineData("rvCaseRefBuiltBad", "rvCaseRefBuiltBad: var a: i32 = 0")] // I (O-364 (a)): the shared read of a value the body built is not bounded
    [InlineData("rvCaseAssignBad", "rvCaseAssignBad: kk = 2")] // I (O-364 (a)): a value the body built assigned into the call's result holder; e carries what the holder carries
    [InlineData("rvCaseRefWriteBad", "rvCaseRefWriteBad: kk = 2")] // I (15.6 l. 547-548, O-364 (a)); kk = 2 since G1093 (R4-M250): a store of the body through a reference into a call's result holder is the body's own value from that point on (accepted on every build before)
    [InlineData("rvCaseLoopOk", "")] // V (O-383 (b)): two calls' results in one local
    [InlineData("rvCaseSharedOk", "")] // V (O-383 (b)): a shared borrow of the result writes nothing (5.2.1 condition 3)
    [InlineData("rvMatchBuiltBad", "rvMatchBuiltBad: a = 2")] // I (O-364 (a)): a body-built Result's Copy-type Err payload copied out while its Ok Case may hold a shared Loan on a
    [InlineData("rvGenCaseBad", "rvGenCaseBad: kk = 2")] // I: the Err Case, T = u64, holds v's own value; kk = 2 since the A5 landing (as caseOwnValueBad)
    [InlineData("rvCaseKeptOk", "")] // V (O-383 (b)): an exclusive reference to the call's result kept in a local and never stored through does not unbound it
    [InlineData("rvCasePairOk", "")] // V (O-383 (b)): an element of a Case payload Moved into a local is bounded as the result is
    [InlineData("rvCasePairPartBad", "rvCasePairPartBad: a = 2")] // I (O-364 (a) within the Case): the Scalar beside the Result in the payload, whose Type holds the reference
    [InlineData("rvCaseRefNestedOk", "")] // V (O-383 (b)): a Copy out of a nested Case payload through shared references
    [InlineData("rvCaseRefUniqSubjectBad", "rvCaseRefUniqSubjectBad: var a: i32 = 0")] // I (O-364 (a)): the payload read through an exclusive Subject, which the bound does not follow
    [InlineData("rvCaseElementBad", "rvCaseElementBad: var a: i32 = 0")] // I (O-364 (a)'s rule for an element before the Case): a Case payload of an element of a Tuple result
    [InlineData("rvCaseFieldOfFreeOk", "")] // V (O-383 (b)): a Field of a Case payload whose Type holds no Loan lies in it
    [InlineData("rvCaseRefTwiceOk", "")] // V (O-383 (b)): a Copy through a shared reference stored twice, which refers to a local that is no holder or to the Err payload of a call's result
    [InlineData("rvCaseRefTwiceBuiltBad", "rvCaseRefTwiceBuiltBad: var a: i32 = 0")] // I (O-364 (a)): the same where the result is a value the body built, so one Place the reference refers to carries what its holder carries
    [InlineData("rvCaseRefTwoOk", "")] // V (O-383 (b)): both Places the reference refers to are Err payloads of calls' results
    [InlineData("rvCaseRefCycleOk", "")] // V (O-383 (b)): the same Places through reference locals that Copy each other
    [InlineData("rvCaseRefTwiceHolderBad", "rvCaseRefTwiceHolderBad: a = 2")] // I (O-364 (a)): one Place the reference refers to is a local that is a holder by value flow
    [InlineData("rvCaseRefCopyOk", "")] // V (O-383 (b)): a Copy of the payload's reference refers to what it refers to
    [InlineData("caseWriteR2Bad", "caseWriteR2Bad: kk = 2")] // I; kk = 2 since C-370's landing, where G935's rule R retains v in put's write: put's write of a Loan-carrying u64 is then a write source of res's Loan-free payloads (MirBorrows.Holders' Writes, WriteSlots)
    [InlineData("caseWriteR2Ok", "")] // V: e is not used after kk = 2
    [InlineData("caseWriteR2CleanOk", "")] // V: w is plain, so the u64 put may write carries nothing and res stays a call's result
    [InlineData("caseWriteR2ConstOk", "")] // V: a constant written
    [InlineData("caseWriteR2FieldBad", "caseWriteR2FieldBad: kk = 2")] // I (O-364 (a): w, a Copy of a Field of s, carries kk's Loan); kk = 2 since C-370's landing (G935's rule R), as caseWriteR2Bad
    [InlineData("caseWriteR2KeptBad", "caseWriteR2KeptBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R): put writes through rr, which refers to res
    [InlineData("caseWriteOtherOk", "")] // V: put writes into oth, not res; res's exclusive reference ro is never written through
    [InlineData("caseWriteOkCaseOk", "")] // V (O-383 (b)): put2 may store y only in the Ok Case, and a value of a Type that holds a Loan reaches no Loan-free payload
    [InlineData("caseWriteR2LenderOk", "caseWriteR2LenderOk: var kk: u8 = 1")] // I (the Middle's relabel, 08:2x; SPEC 15.6): e carries r's Loan on kk and is returned past kk's end; var kk: u8 = 1 since C-370's landing (G935's rule R), a = 2 no longer (the write slot)
    [InlineData("caseWriteR2LenderUseOk", "")] // V by O-383 (b), the cost the owner's O-383 (b) accepted (R4-M220 approximation (1); rwl is the body's store, R4-M250): put's write reaches only the Err payload, so e carries r's Loan and not a's; a = 2 with G935's rule R while the write mixed res
    [InlineData("caseWriteR2KeptUseOk", "")] // V: the same through a kept exclusive reference
    [InlineData("caseWriteR2LaterBad", "caseWriteR2LaterBad: kk = 2")] // I (O-364 (a)); kk = 2 since C-370's landing (G935's rule R): the write slot keeps the value written, though w is overwritten after the call
    [InlineData("caseWriteR2ExposedBad", "caseWriteR2ExposedBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R): put writes through an exposed reference local, so every exposed local is written (Written's lost argument)
    [InlineData("caseWriteR2ExposedUseOk", "")] // V by O-383 (b), the cost the owner's O-383 (b) accepted (R4-M220 approximation (1)): the same with e used after a = 2; the lost argument's targets keep their bound
    [InlineData("caseWriteR2BindUseOk", "")] // V: e's address taken, so no store of Flowing reads the bounded payload; Mixing runs before the slots are numbered (MirBorrows.Holders' Holders), so res keeps its write slot (a = 2 with G935's rule R while Mixing ran after the slots were numbered)
    [InlineData("rvResPartBad", "")] // V by O-383 (b), the cost the owner's O-383 (b) accepted: a Loan-free Case payload is bounded by its Case's Type, though it may hold a Loan-free part of an argument whose Type holds a Loan (15.6.4); accepted on every build
    [InlineData("rvResPartMixedBad", "rvResPartMixedBad: kk = 2")] // I (O-364 (a): the holder is also stored by the body, so no call's result only); kk = 2 since C-370's landing (G935's retention), the control of rvResPartBad
    [InlineData("rvResTupBad", "")] // V by O-383 (b), the same through a Tuple holding the reference and the u64 by value; accepted on every build
    [InlineData("rvResTupMixedBad", "rvResTupMixedBad: kk = 2")] // I (O-364 (a)); kk = 2 since C-370's landing (G935's retention), the control of rvResTupBad
    [InlineData("rvwPartBad", "")] // V by O-383 (b) and R7, the same part reaching the Err payload through putS's write (an input whose Type holds a Loan is no write source); accepted on every build
    [InlineData("rvwPartBuiltBad", "rvwPartBuiltBad: kk = 2")] // I (O-364 (a): res a value the body built); kk = 2 since C-370's landing (G935's retention), the control of rvwPartBad
    // The same bound where the Loan reaches the payload as a value read through a borrowed input (15.6.4, 15.7.1: what a read through
    // the argument carries): the owner's O-383 (b) bounds a Case payload by its Case's Type, so a Loan-free Case payload carries no Loan
    // whatever reached it (the Middle's decision on the repeated review's R1). Each beside its control, kk = 2 where the holder is no
    // call's result only (O-364 (a)), on dev's own retention.
    [InlineData("xchgFieldD", "")] // V by O-383 (b): e, s.n (which carries s's Loan on kk, O-364 (a)) through exchange's old contents, is used after kk = 2
    [InlineData("xchgFieldExpD", "")] // V by O-383 (b): the same with e's address taken; kk = 2 on the chain's base, where e is a holder by exposure
    [InlineData("xchgFieldMixedBad", "xchgFieldMixedBad: kk = 2")] // I (O-364 (a): old also stored by the body), the control of xchgFieldD
    [InlineData("xchgUserD", "")] // V by O-383 (b): xch's result names s, an Origin inside dst's referent Type, so it may hold what a read through dst carries (w, raw-written)
    [InlineData("xchgUserMixedBad", "xchgUserMixedBad: kk = 2")] // I (O-364 (a)), the control of xchgUserD
    [InlineData("cpyIntoD", "")] // V by O-383 (b) and R7: put2 may store what a read through src carries in res's Err payload (src's Type holds a Loan: no write source)
    [InlineData("cpyIntoBuiltBad", "cpyIntoBuiltBad: kk = 2")] // I (O-364 (a): res a value the body built), the control of cpyIntoD
    [InlineData("xchgOldD", "")] // V by O-383 (b): exchange's old contents hold w, which a raw store made carry r's Loan, in the Err payload
    [InlineData("xchgOldMixedBad", "xchgOldMixedBad: kk = 2")] // I (O-364 (a)), the control of xchgOldD
    [InlineData("rvwRefillOk", "")] // V (15.6 Holders: a holder completely replaced no longer carries its old value's Loans): res refilled by a new call's result after put's write clears its write slot (MirBorrows.Flow's Store; the review's B2)
    [InlineData("rvwRefillBad", "rvwRefillBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R): put writes the refilled res again
    [InlineData("caseWriteR2BindBad", "caseWriteR2BindBad: kk = 2")] // I; kk = 2 since C-370's landing (G935's rule R), through the same path
    // A store of the body through a borrow or raw Deref (G1093, R4-M250; SPEC 15.6 l. 547-548): a write through a reference adds
    // the written value's Loans to every holder it may reach and ends none, so the call's result holder it reaches no longer holds
    // only calls' results from that point on. rvCaseRefWriteBad is rw0; labels from SPEC before any run (G1093 design.md).
    [InlineData("rw0v", "")] // V (15.6 l. 547-548): the body's own .Err(5) stored through rr; e then carries res's Loans, none of them on kk
    [InlineData("rw0u", "")] // V (15.6.6): .Err(w) stored through rr, but e is not used after kk = 2
    [InlineData("rw1", "rw1: kk = 2")] // I (15.6 l. 548, then 547 through item): .Some(.Err(w)) stored through rr into an Option of a call's result
    [InlineData("rw1v", "")] // V: the same with 5
    [InlineData("rw2", "rw2: kk = 2")] // I (15.6 l. 548, 547): a Tuple payload .Err((w, 1)) stored through rr; t.0 returned after kk = 2
    [InlineData("rw2v", "")] // V: the same with 5
    [InlineData("rw3", "rw3: kk = 2")] // I (15.6.4, 15.6 l. 548, 547): .Err(Code.init(n: w)), whose result keeps w by value, stored through rr; c.n returned after kk = 2
    [InlineData("rw3v", "")] // V: the same with 5
    [InlineData("rw4", "rw4: kk = 2")] // I (15.6 l. 548): the store through r2, a Reborrow through rr, reaches res
    [InlineData("rw4v", "")] // V: the same with 5
    [InlineData("rw4b", "rw4b: kk = 2")] // I (15.6 l. 548): w stored through p, the Err payload's exclusive reference through the match Subject
    [InlineData("rw4bv", "")] // V: the same with 5
    [InlineData("rw5", "rw5: kk = 2")] // I (15.6 l. 548, on one path): the store under `if c`
    [InlineData("rw5v", "")] // V: the same with 5
    [InlineData("rw6", "rw6: kk = 2")] // I (15.6 l. 548, then 548's read through e in the second iteration): the store at the loop's bottom, read at its top
    [InlineData("rw6v", "")] // V: the same with 5
    [InlineData("rw7", "")] // V (15.6 l. 547, completely replaced): res refilled by mk(b) after the store
    [InlineData("rw8", "")] // V (15.6 l. 548): the store through rt reaches only oth; res's exclusive reference ro is never written through
    [InlineData("rw9", "")] // V (O-383 (b)): a call's result stored through rr (the builder holds it in a temporary first); e comes from mk(b)'s Err payload
    [InlineData("rwl", "rwl: a = 2")] // I (15.6 l. 547-548; R4-M250, a body's store, not approximation (1)'s call write): .Err(w) stored through rr; res still carries a's Loan
    [InlineData("rwr", "")] // V (15.6 l. 548, 15.6.3): a reference stored through hh into h; n reads x's content, which carries no Loan
    [InlineData("rwry", "rwry: kk = 2")] // I (15.6 l. 548, a reference the body forms is read by the rule above): n reads through w@uniq, w carrying kk's Loan
    [InlineData("rwryv", "")] // V: the same through a Loan-free z
    [InlineData("itConstStore", "itConstStore: a = 2")] // I (15.6 l. 547; 548, "ends none"): a constant .Err(5) stored through rr; res still carries a's Loan, so e does
    [InlineData("itRawStore", "itRawStore: kk = 2")] // I (15.6 l. 546 addresses, 548): .Err(w) stored through res's raw address
    [InlineData("itRawCopy", "itRawCopy: kk = 2")] // I (15.6 l. 546, an address carried by Copies): the same through a Copy of the pointer
    [InlineData("itTupleRef", "itTupleRef: kk = 2")] // I (15.6 l. 548): the store through a reference held in a Tuple's element
    [InlineData("itTwoDeref", "itTwoDeref: kk = 2")] // I (15.6 l. 548, through the reference a reference was Reborrowed through): two Derefs
    [InlineData("vMoveRet", "")] // V (O-383 (b)): another call's result Moved through rr; e comes from mk(b)'s Err payload
    [InlineData("vRefillMove", "")] // V (15.6 l. 547, completely replaced): res refilled by res2@move after the store
    [InlineData("vParamReborrow", "")] // V (O-383 (b)): the store through a Reborrow of q reaches only q's referent; res stays bounded
    [InlineData("vRefOwnLoan", "")] // V (15.6 l. 548, 15.6.3): n reads a's and z's contents through h, which carry no Loan
    [InlineData("rwh", "rwh: kk = 2")] // I (15.6 l. 548, a reference the body forms): the body's Tuple (w@uniq, 2) stored through tt replaces the call's reference part
    [InlineData("rwhv", "")] // V: the same with a Loan-free z
    // A store of the body is Φ_B in its holder's write slot, direct or through a Deref (G1446; SPEC 15.6 l. 547-548, 15.1.1, 7): a whole
    // store completely replaces the holder's value, so a value the body stores before a refill or after the read does not decide the
    // read. Each V row rests on the owner's O-383 (b) (the Case bound) or O-437 (b) (the referent bound); labels from SPEC before any
    // run (artifacts/units/g1446 probes.txt and review-design-twins.txt).
    [InlineData("vLaterMixed", "")] // V (l. 548; O-383 (b)): the value written through rr is mk(b)'s result; res2's later value is never read
    [InlineData("iLaterMixed", "iLaterMixed: a = 2; iLaterMixed: b = 2; iLaterMixed: kk = 2")] // I: on the second iteration res receives the body's .Err(w) (l. 548, 547)
    [InlineData("vEarlierMixed", "")] // V (l. 547; O-383 (b)): res2 completely replaced by mk(b)'s result before the Move through rr
    [InlineData("iEarlierMixed", "iEarlierMixed: a = 2; iEarlierMixed: kk = 2")] // I: res receives the body's .Err(w) through rr (itConstStore's reason)
    [InlineData("vLaterMixedDirect", "")] // V (l. 547; O-383 (b)): res completely replaced by mk(b)'s result Moved whole
    [InlineData("iLaterMixedDirect", "iLaterMixedDirect: a = 2; iLaterMixedDirect: b = 2; iLaterMixedDirect: kk = 2")] // I: on the second iteration res holds the body's .Err(w); a and b by A5's holder-level join, counted (DECISIONS Q13)
    [InlineData("vRefillOk", "")] // V (l. 547; O-383 (b)): the body's .Err(w) completely replaced by mk(b)'s result
    [InlineData("iRefillBad", "iRefillBad: kk = 2")] // I: the body's .Err(w) last; e carries kk's Loan
    [InlineData("vLaterWholeOk", "")] // V (O-383 (b)): at the read res holds mk(a)'s result only; the body's store comes after it
    [InlineData("iEarlierWholeBad", "iEarlierWholeBad: kk = 2")] // I: the body's .Err(w) before the read; k carries kk's Loan
    [InlineData("wrapLaterPartOk", "")] // V (O-437 (b)): the referent bound at the read; the part store comes after it
    [InlineData("wrapEarlierPartBad", "wrapEarlierPartBad: a = 2")] // I (l. 548): k reads through a reference the body formed (wrapMixedBad without its `if`)
    [InlineData("vArgRefillOk", "")] // V (l. 547, SPEC 7; O-383 (b)): the argument's value Moved once, then completely replaced by mk(a)'s result
    [InlineData("vBranchOtherPath", "vBranchOtherPath: a = 2")] // V (15.6's Case bound read per path, O-550 (a)): rejected, A5 joins the write slots before the bounds (PLAN G1508)
    [InlineData("tPartWholeOk", "")] // V (15.6 Holders; O-437 (b)): the whole store replaces w after the part store
    [InlineData("tWholePartBad", "tWholePartBad: a = 2")] // I: the part store after the refill; k reads through a reference the body formed
    [InlineData("tPartRefillMoveOk", "")] // V (O-437 (b); the whole Move, O-383 (b)): v refilled by wrap before its Move into w
    [InlineData("tPartMoveBad", "tPartMoveBad: a = 2")] // I: w receives v's value, whose r the body formed
    [InlineData("tCallPartRefillOk", "")] // V (O-437 (b)): the Call into a part, then a whole refill by wrap
    [InlineData("tCallPartKeepsBad", "tCallPartKeepsBad: a = 2; tCallPartKeepsBad: b = 2; tCallPartKeepsBad: kk = 2")] // I (15.6.4): writing v.p ends none of v's Loans; errOf's Err payload keeps w's value; a and b counted (Q13)
    [InlineData("tKeepsRefillOk", "")] // V (O-383 (b)): the KeepsSourced value completely replaced by mk(a)'s result before the read
    [InlineData("tKeepsBad", "tKeepsBad: b = 2; tKeepsBad: kk = 2")] // I (15.6.4): errOf's Err payload keeps w's value; b counted (Q13; R4-M220 approximation (1))
    [InlineData("tThroughDirectRefillOk", "")] // V (l. 548; O-437 (b)): w2 refilled by wrap before it is stored through rw; w1 holds only wrap's results
    [InlineData("tThroughDirectBad", "tThroughDirectBad: a = 2")] // I (l. 548): w1 receives w2's value, whose r the body formed
    [InlineData("tLoopScopeOk", "")] // V (l. 547; O-383 (b)): res2 completely replaced by mk(b)'s result before the back edge
    [InlineData("tLoopScopeBad", "tLoopScopeBad: b = 2; tLoopScopeBad: kk = 2")] // I: the second iteration's res holds .Err(w); b by the loop head's join, counted (Q13)
    [InlineData("tWriteSourceMoveBad", "tWriteSourceMoveBad: kk = 2")] // I (15.6.4): put may store w's value in res2, whose slot res's whole Move copies (V control: vRefillOk)
    [InlineData("tArgThroughBad", "tArgThroughBad: a = 2")] // I (O-383 (b) bounds the body's own calls' results): res holds the caller's value, stored through rr (V control: vArgRefillOk)
    public void AValueReadFromAHolderCarriesItsLoansWhateverItsType(string form, string expected)
    {
        var c = MirBuildTest.Compile(ExposedShapes + FlowForms[form] + "\npublic func main() => ()\n");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // The Case bound's fact, which locals hold only calls' results (MirBorrows.Holders' Mixing), is linear in the body: a call's result
    // Moved whole through N locals, then its Err payload Moved out and returned past the lender's end (N = 16, 32, 64; valid by the
    // owner's O-383 (b) at every N, which Measured asserts).
    [Fact]
    public void ACallsResultMovedWholeStaysOneInLinearWork()
    {
        const string Head = "struct Full\n    public init() => ()\nfunc reserve(x: uniq/i32) -> Result<uniq/i32, Full> => .Ok(x)\n" +
            "func shape() -> Result<(), Full>\n    var a: i32 = 0\n    let r0 = reserve(a@uniq)\n«N:    let r{1} = r{0}@move\n»";
        const string Tail = "@move\n        .Ok(let w) => w@follow = 1\n        .Err(let e) => return .Err(e@move)\n    return .Ok(())\n" +
            "public func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0) + $"    match r{n}" + Tail).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // The Places a shared reference local refers to (MirBorrows.Values' Sources over MirBorrows.Loans' Referred) are followed in work
    // linear in its stores and reads: a reference stored N more times with the Err payload's reference, then N Copies through it into
    // a local returned past the lender's end (N = 16, 32, 64; valid by the owner's O-383 (b) at every N, which Measured asserts).
    [Fact]
    public void AReferenceStoredManyTimesIsFollowedInLinearWork()
    {
        const string Head = "func count(x: uniq/i32) -> Result<uniq/i32, i32> => .Ok(x)\nfunc shape(c: bool) -> i32\n    var a: i32 = 0\n" +
            "    var b: i32 = 5\n    let r = count(a@uniq)\n    var p: ref/i32 = b@ref\n    match r\n        .Ok(_) => return 0\n" +
            "        .Err(let code)\n            var s: i32 = 0\n«N:            if c => p = code\n»«N:            s = p@follow\n»" +
            "            return s\npublic func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0)).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // The referent bound at a conformance index's element (MirBorrows.Values' Sources, MirSteps.Called; MV1) ends each walk at the
    // element: N views and N Reborrows stored through two `uniq` layers, each read by an index into a local returned past the Array's
    // end (N = 16, 32, 64; valid by SPEC 4.7.1 and 15.6's bound at every N, which Measured asserts).
    [Fact]
    public void AnElementReadThroughStoredViewsIsBoundedInLinearWork()
    {
        const string Head = "func shape() -> i32\n    var values: Array<i32> = [1, 2, 3]\n    var r = values@uniq\n    let rr = r@uniq\n" +
            "    var x: i32 = 0\n«N:    let s{0} = (rr@follow)[0..2]\n    x = s{0}[0]\n    let a{0} = rr@follow@follow@ref\n    x = a{0}[0]\n»" +
            "    return x\npublic func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0)).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // A read that reaches a write slot keeps its answer like any other follow (MirBorrows.Values' Sources): N calls writing one result
    // holder, a shared reference stored N more times with its Err payload's reference, then N Copies through it (N = 16, 32, 64; valid
    // by the owner's O-383 (b) at every N, which Measured asserts). The writes are write sources only where Binding retains the
    // written u64 (G935's rule R); on dev's retention this measures the plain follows. The numbers are the evidence, not the assertion,
    // which passes before the answers were kept too: on the G935 probe, work 183608, 202328, 252248 (x2.67 per doubling) before and
    // 181438, 193886, 218974 (x2.02) after (H phase 8).
    [Fact]
    public void AReadOfAWrittenHolderIsFollowedInLinearWork()
    {
        const string Head = "func keep(slot: raw/(raw/u8), value: raw/u8) => ()\nfunc mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)\n" +
            "func put(dst: uniq/Result<uniq/i32 during s, u64>, v: u64) => ()\nfunc shape(c: bool) -> u64\n    var kk: u8 = 1\n" +
            "    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var w: u64 = 3\n    keep(w@raw@raw/(raw/u8), spare)\n" +
            "    var a: i32 = 0\n    var res = mk(a@uniq)\n«N:    put(res@uniq, w)\n»    var b: u64 = 5\n    var p: ref/u64 = b@ref\n" +
            "    match res\n        .Ok(_) => return 0\n        .Err(let code)\n            var s: u64 = 0\n«N:            if c => p = code\n»" +
            "«N:            s = p@follow\n»            return 0\npublic func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0)).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // A store of the body through a reference into a call's result holder (MirBorrows.Holders' WriteStored, R4-M250) is followed in
    // work linear in the body: N stores through one exclusive reference into a call's result holder, then N whole Moves of it, each
    // into a local that takes a write slot (a written local's Moves spread it), then the last one's Err payload Moved out, which carries
    // a's Loan and is not used after (N = 16, 32, 64; valid at every N, which Measured asserts).
    [Fact]
    public void AStoreThroughAReferenceIntoACallsResultIsFollowedInLinearWork()
    {
        const string Head = "func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)\nfunc shape() -> u64\n    var a: i32 = 0\n" +
            "    var r0 = mk(a@uniq)\n    let q = r0@uniq\n«N:    q@follow = .Err(5)\n»«N:    var r{1} = r{0}@move\n»";
        const string Tail = "@move\n        .Ok(_) => return 0\n        .Err(let e)\n            let k = e\n            return 0\n" +
            "public func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0) + $"    match r{n}" + Tail).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // A call's result Moved whole through N locals, each refilled with the body's own value after its Move (MirBorrows.Holders'
    // returned and write slots; MirBorrows.Flow's Store, direct path): N + 1 write slots, 2N direct stores, then the last one's Err
    // payload returned past the lender's write (N = 16, 32, 64; valid by the owner's O-383 (b) and SPEC 15.6 l. 547 at every N,
    // which Measured asserts).
    [Fact]
    public void ALocalRefilledAfterItsMoveStaysBoundedInLinearWork()
    {
        const string Head = "func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)\nfunc shape() -> u64\n    var a: i32 = 0\n" +
            "    var r0 = mk(a@uniq)\n«N:    var r{1} = r{0}@move\n    r{0} = .Err(5)\n»";
        const string Tail = "@move\n        .Ok(_) => return 0\n        .Err(let e)\n            a = 2\n            return e\n" +
            "public func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0) + $"    match r{n}" + Tail).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // A call's result refilled N times, by the body's own value and then by a call, in one local (MirBorrows.Holders' returned, written
    // and WriteStored; MirBorrows.Flow's Store, direct path at a returning Call): one write slot, 2N + 1 direct stores, N + 1 of them returning
    // Calls, then the last call's Err payload returned past the lender's write (N = 16, 32, 64; valid by the owner's O-383 (b) and SPEC 15.6
    // l. 547 at every N, which Measured asserts).
    [Fact]
    public void ALocalRefilledByACallStaysBoundedInLinearWork()
    {
        const string Head = "func mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)\nfunc shape() -> u64\n    var a: i32 = 0\n" +
            "    var r = mk(a@uniq)\n«N:    r = .Err(5)\n    r = mk(a@uniq)\n»";
        const string Tail = "@move\n        .Ok(_) => return 0\n        .Err(let e)\n            a = 2\n            return e\n" +
            "public func main() => ()\n";
        long[] work = [.. new[] { 16, 32, 64 }.Select(n => Measured(Expand(Head, n, 0) + "    match r" + Tail).Work)];
        output.WriteLine($"N 16, 32, 64: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 3), $"work {string.Join(", ", work)}");
    }
}
