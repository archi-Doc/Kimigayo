// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The shared acceptance tests of PLAN G264 U1 (WORKFLOW Q11; written from the problem statement before either candidate):
/// a destruction retains as a call of each <c>drop</c> it runs, whose <c>self</c> is a <c>uniq/Self</c> receiver referring to the
/// destroyed part, and a published operation's cleanup is the destruction its row lists, composed at the call (SPEC 15.6.4, 16.3.1,
/// 16.3.3, 16.4, 4.9.6). Storage the body does not own follows the whole holder (SPEC 15.6, the owner's 「(B)」 of 2026-10-30, DECISIONS
/// BU-67). A raw layer stating no Origin retains nothing past it and unties nothing (SPEC 15's S2-h2 to h4, raw-c B1a and B1b), so a
/// Writer's drop that stores its q through its p retains no Loan of y (before B1a, an untied constructor's value reached that storage
/// through every raw Field, and the drop stored y's Loan there). Each row names the destruction site of the G264 design's §5.2 it
/// covers. The Bad rows of the reassignment, scope, discard and part sites are accepted on dev (A5 composes no drop at a Drop) and fail
/// by design until U1; every other row holds on dev and must hold after.</summary>
public sealed partial class MirBorrowsTest
{
    // A Log's `drop` reads the count that it borrows, a Guard's and a Meter's write it; what else has a `drop` tells its end.
    private const string GivenShapes = """
        func take<T>(value: T) => ()
        func tie {origin p} (pair: uniq/(ref{p}/i32, Log{p})) => pair@follow.1.count = pair@follow.0
        struct Log {origin a}
            public var count: ref{a}/i32
            public init(count: ref{a}/i32) => self.count = count
            drop => Console.writeLine("log \(self.count@follow)")
        struct Guard {origin q}
            public let sum: uniq{q}/i32
            public init(sum: uniq{q}/i32) => self.sum = sum@move
            drop => self.sum@follow += 100
        struct Meter {origin q}
            public let at: uniq{q}/i32
            public var step: i32
            public init(at: uniq{q}/i32)
                self.at = at@move
                self.step = 3
            drop => self.at@follow += self.step
        struct Two<T> {origin a}
            public let list: T
            public let log: Log{a}
            public init(list: T, log: Log{a})
                self.list = list@move
                self.log = log@move
        struct Desk {origin a, origin b}
            public let count: ref{a}/i32
            public let log: Log{b}
            public init(count: ref{a}/i32, log: Log{b})
                self.count = count
                self.log = log@move
        open struct OpenDesk {origin a, origin b}
            public let count: ref{a}/i32
            public let log: Log{b}
            public init(count: ref{a}/i32, log: Log{b})
                self.count = count
                self.log = log@move
        struct Related {origin a, origin b}
            a outlives b
            public let count: ref{a}/i32
            public let log: Log{b}
            public init(count: ref{a}/i32, log: Log{b})
                self.count = count
                self.log = log@move
        struct Both {origin q}
            public let count: ref{q}/i32
            public let log: Log{q}
            public init(count: ref{q}/i32, log: Log{q})
                self.count = count
                self.log = log@move
        struct Room {origin q, origin r}
            public var guard: Guard{q}
            public let rest: (i32, Log{r})
            public init(guard: Guard{q}, rest: (i32, Log{r}))
                self.guard = guard@move
                self.rest = rest@move
        struct Look<T>
            let value: raw/T
            public init(value: ref/T)
                unsafe => self.value = value@follow@raw
            drop => Console.writeLine("look")
        struct Show {origin s, origin t}
            public let at: uniq{s}/ref{t}/i32
            public init(at: uniq{s}/ref{t}/i32) => self.at = at@move
            drop => Console.writeLine("show \(self.at@follow@follow)")
        group Total
            public var sum: i32 = 1
        struct Touch
            public init() => ()
            drop => Total.sum += 5

        """;

    // The forms' Types: Writer stores its q through its raw slot p when destroyed (SPEC 15.6.4's example), Quiet holds the same Fields
    // without a drop, and QuietU8 holds them with p a raw/u8; Outer holds a Writer by value and OuterD's own drop rewrites its inner
    // Writer's slot (two drops, both composed; no row observes their order); BaseW's drop runs for a Derived's base part; Holder<T> is a
    // generic Type with the drop; Setter's drop writes its
    // borrowed value through its borrowed target (no raw layer, so nothing reaches storage the body does not own); ELeaf is a sealed leaf
    // with Writer's drop under an open EBase without one (a handle to EBase destroys erased, SPEC 16.3.3); WKey is a Dictionary key with
    // Writer's drop. (WriterS, whose raw layers stated the slot its Loan keeps, went with raw C C1b-2b: SPEC 5.7, S1-h44.)
    // AnArgumentsStorageEndsWithItsBody's shapes: slot returns storage the body does not own (SPEC 15.6), into which a stored Loan escapes
    // the body; a struct's i32 Field v with its own slot, which a member body finds (SPEC 6.1.1); a Consuming Closure's captures.
    private const string Slot = "func slot() -> uniq{origin t}/ref{origin s}/i32 => $abort(\"never\")\n";
    private const string Fielded = "    public let v: i32\n    public init(v: i32) => self.v = v\n    " + Slot;
    private const string Captured = "    var value: i32 = 1\n    let u = value@uniq\n    let n: i32 = 2\n";

    private const string DropShapes = """
        func inspect<T>(value: ref/T) => ()
        func usep<T>(p: raw/T) => ()
        func consume<T>(x: T) => ()
        struct Writer
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
            drop
                unsafe => *self.p = self.q
        struct Quiet
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
        struct QuietU8
            public var p: raw/u8
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
        struct Outer
            public var inner: Writer
            public var n: i32
            public init(q: raw/u8)
                self.inner = Writer.init(q: q)
                self.n = 0
        struct OuterD
            public var inner: Writer
            public var r: raw/(raw/u8)
            public init(q: raw/u8)
                self.inner = Writer.init(q: q)
                self.r = null
            drop
                unsafe => self.inner.p = self.r
        open struct BaseW
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
            drop
                unsafe => *self.p = self.q
        struct Derived : BaseW
            public init(q: raw/u8) : base(q: q) => ()
        struct Holder<T>
            public var item: T
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(item: T, q: raw/u8)
                self.item = item@move
                self.p = null
                unsafe => self.q = q
            drop
                unsafe => *self.p = self.q
        struct Setter {origin a}
            public var target: uniq{a}/ref{a}/i32
            public var value: ref{a}/i32
            public init(target: uniq{a}/ref{a}/i32, value: ref{a}/i32)
                self.target = target
                self.value = value
            drop
                self.target@follow = self.value
        open struct EBase
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public init(q: raw/u8)
                self.p = null
                unsafe => self.q = q
        struct ELeaf : EBase
            public init(q: raw/u8) : base(q: q) => ()
            drop
                unsafe => *self.p = self.q

        struct RWD {origin a}
            public var p: raw/ref{a}/i32
            public var r: ref{a}/i32
            public init(r: ref{a}/i32)
                self.p = null
                self.r = r
            drop
                unsafe => *self.p = self.r
        struct WKey
            Self is Equatable
            public var p: raw/(raw/u8)
            public var q: raw/u8
            public var n: i32
            public init(n: i32, q: raw/u8)
                self.p = null
                unsafe => self.q = q
                self.n = n
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n
            drop
                unsafe => *self.p = self.q

        """;

    // The design's forms (R4 notes g264\probes: d2src d1-sites, d2-parts, d3-arrays, d4-generic, d5-borrow, d10-escape; d2bu d93-drop2;
    // r5 lit; new k1-key), with Ok twins valid under SPEC 15.6's whole-holder text where one exists, and the published destroying
    // calls' null twins. Bad writes y before the value a drop stored y's Loan into is used; Ok stores nothing that carries y, or has no
    // later access.
    private const string DropForms = """
        func localBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            x = Writer.init(q: null)
            y = 5
            usep(slot)
        func localReachBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            x = Writer.init(q: null)
            usep(slot)
            y = 5
        func quietCtorBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Quiet.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            x = Quiet.init(q: null)
            y = 5
            usep(slot)
        func quietCtorU8Bad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: u8 = 0
            var x = QuietU8.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            x = QuietU8.init(q: null)
            y = 5
            usep(slot@raw)
        func quietFieldOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Quiet.init(q: null)
            unsafe => x.q = w@raw@raw/u8
            unsafe => x.p = slot@raw
            x = Quiet.init(q: null)
            y = 5
            usep(slot)
        func nullQOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            x = Writer.init(q: null)
            y = 5
            usep(slot)
        func scopeBad(b: bool)
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            if b
                var x = Writer.init(q: w@raw@raw/u8)
                unsafe => x.p = slot@raw
            y = 5
            usep(slot)
        func endReachBad()
            var slot: raw/u8 = null
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
        func endParamOk(y: uniq/i32)
            let w = y@follow@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
        func discardBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            _ = x@move
            y = 5
            usep(slot)
        func setterScopeBad(b: bool)
            var z: i32 = 0
            var t: ref/i32 = z@ref
            var y: i32 = 1
            if b
                var s = Setter.init(target: t@uniq, value: z@ref)
                s.value = y@ref
            y = 5
            inspect(t@ref)
        func setterScopeContentBad(b: bool)
            var z: i32 = 0
            var t: ref/i32 = z@ref
            var y: i32 = 1
            if b
                var s = Setter.init(target: t@uniq, value: z@ref)
                s.value = y@ref
            inspect(t@ref)
            y = 5
        func escapeBad(p: raw/(raw/u8))
            var y: i32 = 1
            let w = y@ref
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = p
        func escapeOk(p: raw/(raw/u8))
            var x = Writer.init(q: null)
            unsafe => x.p = p
        func fieldBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o = Outer.init(q: w@raw@raw/u8)
            unsafe => o.inner.p = slot@raw
            o = Outer.init(q: null)
            y = 5
            usep(slot)
        func orderBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o = OuterD.init(q: w@raw@raw/u8)
            unsafe => o.r = slot@raw
            o = OuterD.init(q: null)
            y = 5
            usep(slot)
        func baseBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var d = Derived.init(q: w@raw@raw/u8)
            unsafe => d.p = slot@raw
            d = Derived.init(q: null)
            y = 5
            usep(slot)
        func baseOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var d = Derived.init(q: null)
            unsafe => d.p = slot@raw
            d = Derived.init(q: null)
            y = 5
            usep(slot)
        func tupleBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var t = (x@move, 1)
            t = (Writer.init(q: null), 2)
            y = 5
            usep(slot)
        func optionBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var o: Option<Writer> = .Some(x@move)
            o = .None
            y = 5
            usep(slot)
        func holderBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var h = Holder<i32>.init(item: 1, q: w@raw@raw/u8)
            unsafe => h.p = slot@raw
            h = Holder<i32>.init(item: 2, q: null)
            y = 5
            usep(slot)
        func closureBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            do
                let f = func [x@move] () => ()
            y = 5
            usep(slot)
        func arrReassignBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a = []
            y = 5
            usep(slot)
        func litScopeBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            do
                var x = Writer.init(q: w@raw@raw/u8)
                unsafe => x.p = slot@raw
                let a: Array<Writer> = [x@move]
            y = 5
            usep(slot)
        func tempOnlyBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            inspect(Writer.init(q: w@raw@raw/u8))
            y = 5
        func tempOnlyNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            inspect(Writer.init(q: null))
            y = 5

        func sealedLateBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o: obj/ELeaf = ELeaf.init(q: null)@obj
            unsafe => o.q = w@raw@raw/u8
            unsafe => o.p = slot@raw
            o = ELeaf.init(q: null)@obj
            y = 5
            usep(slot)
        func sealedLateNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o: obj/ELeaf = ELeaf.init(q: null)@obj
            unsafe => o.p = slot@raw
            o = ELeaf.init(q: null)@obj
            y = 5
            usep(slot)
        func erasedLateBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o: obj/ELeaf = ELeaf.init(q: null)@obj
            unsafe => o.q = w@raw@raw/u8
            unsafe => o.p = slot@raw
            var b: obj/EBase = o@move@obj/EBase
            b = ELeaf.init(q: null)@obj@obj/EBase
            y = 5
            usep(slot)
        func erasedLateNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o: obj/ELeaf = ELeaf.init(q: null)@obj
            unsafe => o.p = slot@raw
            var b: obj/EBase = o@move@obj/EBase
            b = ELeaf.init(q: null)@obj@obj/EBase
            y = 5
            usep(slot)
        func rcCellBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var cell: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.q = cell@raw@raw/u8
            unsafe => x.p = slot@raw
            var h = x@move@rc
            cell = w@raw@raw/u8
            h = Writer.init(q: null)@rc
            y = 5
            usep(slot)
        func rcCellQuietOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var cell: raw/u8 = null
            var x = Quiet.init(q: null)
            unsafe => x.q = cell@raw@raw/u8
            unsafe => x.p = slot@raw
            var h = x@move@rc
            cell = w@raw@raw/u8
            h = Quiet.init(q: null)@rc
            y = 5
            usep(slot)
        func rcCellNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var cell: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.q = cell@raw@raw/u8
            unsafe => x.p = slot@raw
            var h = x@move@rc
            h = Writer.init(q: null)@rc
            y = 5
            usep(slot)
        func dictReassignBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var d: Dictionary<i32, Writer> = [:]
            _ = d.tryInsert(1, x@move)
            d = [:]
            y = 5
            usep(slot)
        func dictReassignNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var d: Dictionary<i32, Writer> = [:]
            _ = d.tryInsert(1, x@move)
            d = [:]
            y = 5
            usep(slot)
        func dictKeyReassignBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var k = WKey.init(n: 1, q: w@raw@raw/u8)
            unsafe => k.p = slot@raw
            var d: Dictionary<WKey, i32> = [:]
            _ = d.tryInsert(k@move, 1)
            d = [:]
            y = 5
            usep(slot)
        func dictKeyReassignNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var k = WKey.init(n: 1, q: null)
            unsafe => k.p = slot@raw
            var d: Dictionary<WKey, i32> = [:]
            _ = d.tryInsert(k@move, 1)
            d = [:]
            y = 5
            usep(slot)
        func fixedReassignBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var f: [2 of Writer] = [x@move, Writer.init(q: null)]
            f = [Writer.init(q: null), Writer.init(q: null)]
            y = 5
            usep(slot)
        func fixedReassignNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var f: [2 of Writer] = [x@move, Writer.init(q: null)]
            f = [Writer.init(q: null), Writer.init(q: null)]
            y = 5
            usep(slot)
        func derefBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            let r = x@uniq
            r@follow = Writer.init(q: null)
            y = 5
            usep(slot)
        func derefOk()
            var x = Writer.init(q: null)
            let r = x@uniq
            r@follow = Writer.init(q: null)
            inspect(x@ref)
        func derefFieldOk()
            var x = Writer.init(q: null)
            var h = (x@uniq, 0)
            h.0@follow = Writer.init(q: null)
            inspect(x@ref)
        func rr2v()
            var x = Writer.init(q: null)
            var r = x@uniq
            let rr = r@uniq
            rr@follow@follow = Writer.init(q: null)
            inspect(x@ref)
        func rr3v()
            var x = Writer.init(q: null)
            var r = x@uniq
            var rr = r@uniq
            let r3 = rr@uniq
            r3@follow@follow@follow = Writer.init(q: null)
            inspect(x@ref)
        func rr2fv()
            var x = Writer.init(q: null)
            var h = (x@uniq, 0)
            let rr = h@uniq
            rr@follow.0@follow = Writer.init(q: null)
            inspect(x@ref)
        func rr2i(y: uniq/i32)
            let w = y@follow@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var r = x@uniq
            let rr = r@uniq
            rr@follow@follow = Writer.init(q: null)
            y@follow = 5
            usep(slot)
            inspect(x@ref)
        func rr2td(y: uniq/i32)
            let w = y@follow@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var h = (x@uniq, w@raw@raw/u8)
            let rr = h@uniq
            rr@follow.0@follow = Writer.init(q: null)
            y@follow = 5
            usep(slot)
            inspect(x@ref)
        func adX2v()
            var z: i32 = 0
            var slot: ref/i32 = z@ref
            var y: i32 = 1
            let v = y@ref
            var k: i32 = 3
            var x = RWD.init(r: v)
            unsafe => x.p = slot@raw
            var h = (x@uniq, v)
            let rr = h@uniq
            rr@follow.0@follow = RWD.init(r: k@ref)
            y = 5
            inspect(slot@ref)
        func dictIndexBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var d: Dictionary<i32, Writer> = [:]
            _ = d.insertOrReplace(1, x@move)
            d[1] = Writer.init(q: null)
            y = 5
            usep(slot)
        func dictIndexOk()
            var d: Dictionary<i32, Writer> = [:]
            _ = d.insertOrReplace(1, Writer.init(q: null))
            d[1] = Writer.init(q: null)
        func uniqElemOk()
            var a: Array<Writer> = [Writer.init(q: null)]
            match a.tryGetUniq(0)
                .Some(let r) => r@follow = Writer.init(q: null)
                .None => ()
        func derefInnerOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var o = Outer.init(q: null)
            unsafe => o.inner.p = slot@raw
            let r = o@uniq
            r.inner = Writer.init(q: null)
            y = 5
            usep(slot)
            inspect(o@ref)
        func setDerefBad(b: bool)
            var z: i32 = 0
            var t: ref/i32 = z@ref
            var t2: ref/i32 = z@ref
            var y: i32 = 1
            if b
                var s = Setter.init(target: t@uniq, value: y@ref)
                let r = s@uniq
                r@follow = Setter.init(target: t2@uniq, value: z@ref)
            y = 5
            inspect(t@ref)
        func arrClearBad()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.clear()
            y = 5
            usep(slot)
        func keyParamBad(d: uniq/Dictionary<WKey, i32>)
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var k = WKey.init(n: 1, q: w@raw@raw/u8)
            unsafe => k.p = slot@raw
            _ = d.insertOrReplace(k@move, 2)
            y = 5
            usep(slot)
        func clearNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.clear()
            y = 5
            usep(slot)
        func truncateNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.truncate(0)
            y = 5
            usep(slot)
        func removeAllNullOk()
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            unsafe => x.p = slot@raw
            var a: Array<Writer> = []
            a.append(x@move)
            a.removeAll(matching: func (v) => true)
            y = 5
            usep(slot)
        func replaceSlotOk()
            var slot: raw/u8 = null
            var x = Writer.init(q: null)
            let r = x@uniq
            var n = Writer.init(q: null)
            unsafe => n.p = slot@raw
            r@follow = n@move
            inspect(x@ref)
            usep(slot)
        func replaceFieldOk()
            var o = Outer.init(q: null)
            let r = o@uniq
            r.inner = Writer.init(q: null)
            inspect(o@ref)
        func replaceElementOk()
            var a: Array<Writer> = [Writer.init(q: null)]
            a[0] = Writer.init(q: null)
            inspect(a@ref)
        func replaceValueBad(y: uniq/i32)
            let w = y@follow@ref
            var x = Writer.init(q: null)
            let r = x@uniq
            r@follow = Writer.init(q: w@raw@raw/u8)
            y@follow = 5
            inspect(x@ref)
        func replaceDerefBad(y: uniq/i32)
            let w = y@follow@ref
            var slot: raw/u8 = null
            var x = Writer.init(q: w@raw@raw/u8)
            unsafe => x.p = slot@raw
            let r = x@uniq
            r@follow = Writer.init(q: null)
            y@follow = 5
            usep(slot)
            inspect(x@ref)
        func keyParamNullOk(d: uniq/Dictionary<WKey, i32>)
            var y: i32 = 1
            var w: ref/i32 = y@ref
            var slot: raw/u8 = null
            var k = WKey.init(n: 1, q: null)
            unsafe => k.p = slot@raw
            _ = d.insertOrReplace(k@move, 2)
            y = 5
            usep(slot)

        """;

    // Site 5's guard programs (AnErasedDestructionStoresItsPartsLoansWhereAParameterReaches), each complete.
    private static readonly Dictionary<string, string> Site5Forms = new()
    {
        ["site5GuardBBad"] = """
            func inspect<T>(value: ref/T) => ()
            func consume<T>(x: T) => ()
            func site5GuardBBad<T>(t: T, t2: T)
                var y: i32 = 1
                var w: i32 = 3
                var z: i32 = 2
                var h: ref/i32 = y@ref
                var h2: ref/i32 = w@ref
                var x = (t@move, h@uniq, z@ref)
                x = (t2@move, h2@uniq, w@ref)
                z = 5
                inspect(h@ref)
                consume(x@move)
            public func main() => ()
            """,
        ["site5GuardBOk"] = """
            func inspect<T>(value: ref/T) => ()
            func consume<T>(x: T) => ()
            func site5GuardBOk<T>(t: T, t2: T)
                var y: i32 = 1
                var w: i32 = 3
                var z: i32 = 2
                var h: ref/i32 = y@ref
                var h2: ref/i32 = w@ref
                var x = (t@move, h@uniq, z@ref)
                x = (t2@move, h2@uniq, w@ref)
                inspect(h@ref)
                z = 5
                consume(x@move)
            public func main() => ()
            """,
        ["site5BHolderDiag"] = """
            func consume<T>(x: T) => ()
            func site5BHolderDiag<T>(t: T)
                var y: i32 = 1
                var z: i32 = 2
                var h: ref/i32 = y@ref
                var x = (t@move, h@uniq, z@ref)
                z = 5
                consume(x@move)
            public func main() => ()
            """,
        ["site5ParamBad"] = """
            func site5ParamBad<T>(t: T, t2: T, p: ref/i32)
                var z: i32 = 2
                var x = (t@move, z@ref)
                x = (t2@move, p)
                z = 5
            public func main() => ()
            """,
        ["site5ParamCopyOk"] = """
            func site5ParamCopyOk<T>(t: T, t2: T, p: ref/i32)
                T is Copy
                var z: i32 = 2
                var x = (t@move, z@ref)
                x = (t2@move, p)
                z = 5
            public func main() => ()
            """,
        ["site5ParamSplitOk"] = """
            func inspect<T>(value: ref/T) => ()
            func site5ParamSplitOk<T>(t: T, t2: T, p: ref/i32)
                var z: i32 = 2
                let r = z@ref
                var x = (t@move, p)
                x = (t2@move, p)
                inspect(r)
                z = 5
            public func main() => ()
            """,
    };

    // SPEC 15.6.4, 16.3.1-16.3.3, 16.4, 4.9.6 and 15.6 (the owner's 「(B)」): each destruction site of the design's §5.2 composes the
    // drop of every destroyed part as a call over a `uniq/Self` receiver. A Writer from `Writer.init` reaches storage the body does not
    // own through every raw Field, so its drop stores q (which addresses w, which carries y's Loan) into slot and there, where it may be
    // used after every point: a later write of y errs at the write, and with no write at y's storage end (its declaration, as A5 locates
    // a storage end). One row per rule and site, each Bad with a valid twin where SPEC gives one:
    // - Drop at `=`: localBad (also localDrop2Bad, reset and k2's resetSpecBad, the same source); localReachBad uses slot first and errs
    //   all the same by the whole-holder text (as Raw's viaOk); quietCtorBad and quietCtorU8Bad (p a raw/u8) are valid, with no drop (Quiet
    //   has none): Quiet.init stores nothing through a pointer of its own at p, a raw layer without an Origin (S2-h3; V, FIRST A2);
    //   quietFieldOk is the valid twin for the destruction rule: the constructors receive only null, w's address
    //   enters x by a body write and the old x is replaced without a drop; nullQOk's drop stores null. (statedBad and statedSlotBad,
    //   WriterS's stated raw layers, went with raw C C1b-2b: SPEC 5.7, S1-h44.)
    // - A temporary's Drop: tempOnlyBad (no slot: only that storage).
    // - Scope end: scopeBad; endReachBad, y's storage end after x's drop; escapeBad adds a raw layer that comes from a parameter (SPEC
    //   15.6; escapeOk stores null); endParamOk is SPEC 15.6.4's valid shape (a parameter referent's Loan there, no later access).
    // - `_ = x@move`: discardBad.
    // - A drop writing through a borrow Field (Setter, no raw layer): Setter's `a` makes t's Origin equal to that of `t@uniq` and of
    //   `y@ref`, so t carries both Loans, and `y = 5` errs while t is used after it. The Loan on t itself does not: `t@ref` borrows the
    //   shared reference that t alone is, and s, the one value that could hold an exclusive one, has ended (SPEC 15.6.2, "A holder that
    //   lends to itself"; rule R, DECISIONS Q34; setterScopeBad, setterScopeContentBad).
    // - Parts: a Field (fieldBad); an outer drop and its Field's drop both composed (orderBad: the inner Writer reaches that storage
    //   whether or not OuterD's drop rewrites its slot first, so no verdict observes SPEC 16.3.2's order); a base (baseBad respelled
    //   `: base(q: q)`); Tuple and Option payloads; a generic Type's drop (holderBad); a Closure capture (closureBad respelled: the
    //   Closure ends with its `do` block); a Sealed handle payload walked on and an erased destruction of a non-Sealed handle's payload
    //   (sealedLateBad, erasedLateBad: q is set after makeObj, whose by-value call would decide the verdict by itself); an `rc` payload
    //   at a possibly final release (SPEC 16.3.3; rcCellBad: q addresses a local cell written only after `@rc`, whose conversion would
    //   otherwise decide the verdict by itself; rcCellQuietOk has no drop, rcCellNullOk never writes the cell); Array elements
    //   (arrReassignBad, also scopeDrop2Bad; litScopeBad adds the Array literal's own construction, R5-M129); Dictionary values and keys
    //   (dictReassignBad, dictKeyReassignBad); fixed-array elements (fixedReassignBad).
    // - `=` through an exclusive reference (D-918): the destroyed part's receiver is the reference's Reborrow, the input the drop writes
    //   through, so the drop's store keeps what reads through it carry (derefBad's q, which addresses w: `y = 5` errs) and never the
    //   reference's own Loan (rule A, SPEC 15.6.4): derefOk, derefFieldOk (a reference a Tuple holds), uniqElemOk (tryGetUniq's) and a
    //   Dictionary's indexed replacement through indexUniq's reference (dictIndexOk; dictIndexBad keeps its `y = 5`) are valid, as their
    //   method twin `r.flush()` is; on dev each kept r's Loan, an error at its referent's storage end and later uses. A Field past the
    //   reference takes the same receiver (derefInnerOk: `r.inner = ...`), and so does a drop row of the Content kind (setDerefBad:
    //   Setter's, whose records are setterScopeBad's).
    // - `=` through two or more exclusive Derefs (D-935; their call forms are AChainRowIsAReadThroughTheArgument's): the receiver also
    //   carries the parent Loans, which a read through the intermediate reference's holder gives back, the own value the drop's store
    //   never keeps (rule A): rr2v, rr3v (three) and rr2fv (a Field between) are valid; rr2i and rr2td are valid too, since what the read
    //   at the last Deref carries is a raw pointer, which carries no Loan and no address (S1-h18, S2-h5; rr2i's `y@follow = 5` went at
    //   raw C A3a), and adX2v keeps v's Loan, which the old x holds though h.1 holds it too (`y = 5`; `var z` and the new x's `var k` are
    //   its own records on dev too).
    [Theory]
    [InlineData("localBad", "")] // Drop at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("localReachBad", "")] // Drop at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("quietCtorBad", "")] // Drop at `=`, no drop: V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("quietCtorU8Bad", "")] // Drop at `=`, no drop: V by S2-h3 (no call stores through a pointer of its own at a raw layer without an Origin), FIRST A2.
    [InlineData("quietFieldOk", "")] // Drop at `=`, no drop: w's address enters x by a body write
    [InlineData("nullQOk", "")] // Drop at `=`
    [InlineData("tempOnlyBad", "")] // a temporary's Drop; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("tempOnlyNullOk", "")] // a temporary's Drop
    [InlineData("scopeBad", "")] // scope end; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("endReachBad", "")] // scope end; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("endParamOk", "")] // scope end
    [InlineData("escapeBad", "")] // scope end, a parameter's raw layer; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("escapeOk", "")] // scope end, a parameter's raw layer
    [InlineData("discardBad", "")] // `_ = x@move`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("setterScopeBad", "setterScopeBad: y = 5")] // scope end, a borrow Field's drop
    [InlineData("setterScopeContentBad", "")] // scope end, a borrow Field's drop
    [InlineData("fieldBad", "")] // Field part; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("orderBad", "")] // an outer drop and its Field's drop; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("baseBad", "")] // base part; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("baseOk", "")] // base part
    [InlineData("tupleBad", "")] // Tuple element; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("optionBad", "")] // Case payload; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("holderBad", "")] // generic Type's drop; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("closureBad", "")] // Closure capture; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sealedLateBad", "")] // Sealed handle payload; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("sealedLateNullOk", "")] // Sealed handle payload
    [InlineData("erasedLateBad", "")] // erased destruction (non-Sealed handle payload); V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("erasedLateNullOk", "")] // erased destruction (non-Sealed handle payload)
    [InlineData("rcCellBad", "")] // rc payload at a possibly final release; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("rcCellQuietOk", "")] // rc payload at a possibly final release
    [InlineData("rcCellNullOk", "")] // rc payload at a possibly final release
    [InlineData("arrReassignBad", "")] // Array elements at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("litScopeBad", "")] // Array literal's elements at a scope end; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictReassignBad", "")] // Dictionary values at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictReassignNullOk", "")] // Dictionary values at `=`
    [InlineData("dictKeyReassignBad", "")] // Dictionary keys at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("dictKeyReassignNullOk", "")] // Dictionary keys at `=`
    [InlineData("fixedReassignBad", "")] // fixed-array elements at `=`; V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("fixedReassignNullOk", "")] // fixed-array elements at `=`
    [InlineData("derefBad", "")] // `=` through an exclusive reference (D-918); the drop's store keeps q, a raw pointer, whose value carries no Loan: V by S1-h18, FIRST raw C A3a (P-f)
    [InlineData("derefOk", "")] // `=` through an exclusive reference (D-918)
    [InlineData("derefFieldOk", "")] // `=` through a reference a Tuple holds (D-918)
    [InlineData("dictIndexBad", "")] // a Dictionary's indexed replacement, through indexUniq's reference (D-918); V by S1-h18 (the stored raw pointer carries no Loan), FIRST raw C A3a (P-f)
    [InlineData("dictIndexOk", "")] // a Dictionary's indexed replacement (D-918)
    [InlineData("uniqElemOk", "")] // `=` through tryGetUniq's reference (D-918)
    [InlineData("derefInnerOk", "")] // `=` of a Field past an exclusive reference (D-918)
    [InlineData("setDerefBad", "setDerefBad: y = 5")] // a Content-kind drop row through a reference: setterScopeBad's records (D-918)
    [InlineData("rr2v", "")] // `=` through two exclusive Derefs (D-935)
    [InlineData("rr3v", "")] // `=` through three exclusive Derefs (D-935)
    [InlineData("rr2fv", "")] // `=` through two Derefs with a Field between (D-935)
    [InlineData("rr2i", "")] // through two Derefs (D-935): q, read at the last Deref, is a raw pointer whose value carries no Loan: V by S1-h18, FIRST raw C A3a (P-f)
    [InlineData("rr2td", "")] // through two Derefs: w's Loan read through h.1's address stays (D-935); V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing)
    [InlineData("adX2v", "adX2v: y = 5")] // through two Derefs: v's Loan, held by x and h.1, stays (D-935); `var k` went at raw C B1b (V, S2-h3, h4: the old x's drop stores through a raw layer and retains nothing, and the new x, which holds k's Loan, is destroyed before k ends)
    public void ADestructionRetainsAsItsDropsCall(string form, string expected)
    {
        var c = MirBuildTest.Compile(DropShapes + Form(DropForms, form));
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]))}]");
    }

    // SPEC 15.6.5 (:911, :921), 15.6.6, 16.2.1, 16.3.1-16.3.2, 7.7.3 (PLAN G1549): the storage of every Arg but a PreparedInput ends with
    // the body's parameters scope, whether or not its Type may need drop, and conflicts there with a Loan that is live: one in a fixed Origin
    // (retParam: static). Its conflict is caused only by the Refuted relation at x@ref, so rule W derives it, with no record of its own
    // (15.6.5, 23.1.2). Valid: a value that slot() gives has Origins of its own (15.6, rule R), so c, which carries the Loan and is not
    // used after the store, keeps nothing alive: a parameter (f3, twoI), a method's self (selfOwn), a destructor's receiver (drop, 16.3.2),
    // a Consuming call's environment (envOwn), and f4p, whose `q` only bounds c's own Origin and whose relation is refused at x@ref; a Copy
    // of a reference (e); a Loan dead before the end (moved, twoV, localFirst, selfDrop: passed to a helper, 16.3.1; envOwnV); and one
    // through a borrow, whose end destroys the reference, not its referent (reborrow, selfRef; 3.4, 15.6.2).
    [Theory]
    [InlineData("f3", Slot + "func f3(x: i32) -> i32\n    let c = slot()\n    c@follow = x@ref\n    return 0\n", "")]
    [InlineData("twoI", Slot + "func twoI(x: i32, y: i32) -> i32\n    let c = slot()\n    c@follow = y@ref\n    return x\n", "")]
    [InlineData("selfOwn", "struct K\n" + Fielded + "    public func selfOwn(self: Self) -> i32\n        let c = slot()\n        c@follow = self.v@ref\n        return 0\n", "")]
    [InlineData("drop", "struct E\n" + Fielded + "    drop\n        let c = slot()\n        c@follow = self.v@ref\n", "")]
    [InlineData("envOwn", Slot + "func envOwn()\n" + Captured + "    let take = func [n, u@move] ()\n        let w = u@move\n        let c = slot()\n        c@follow = n@ref\n    take@move()\n", "")]
    [InlineData("e", Slot + "func e(p: ref/i32) -> i32\n    let c = slot()\n    c@follow = p\n    return 0\n", "")]
    [InlineData("moved", "struct D\n" + Fielded + "    drop => ()\nfunc consume(d: D) => ()\nfunc moved(x: D) -> i32\n    let r = x.v@ref\n    let n = r@follow\n    consume(x@move)\n    return n\n", "")]
    [InlineData("twoV", "func twoV(x: i32, y: i32) -> i32\n    let r = y@ref\n    return x + r@follow\n", "")]
    [InlineData("localFirst", "func localFirst(x: i32) -> i32\n    let r = x@ref\n    return r@follow\n", "")]
    [InlineData("reborrow", Slot + "func reborrow(x: uniq/i32) -> i32\n    let c = slot()\n    c@follow = x@follow@ref\n    return 0\n", "")]
    [InlineData("selfRef", "struct K\n" + Fielded + "    public func selfRef(self: ref/Self) -> i32\n        let c = slot()\n        c@follow = self.v@ref\n        return 0\n", "")]
    [InlineData("selfDrop", "struct E\n" + Fielded + "    func see(n: i32) => ()\n    drop\n        let r = self.v@ref\n        see(r@follow)\n", "")]
    [InlineData("envOwnV", "func envOwnV() -> i32\n" + Captured + "    let take = func [n, u@move] () -> i32\n        let w = u@move\n        let r = n@ref\n        return r@follow\n    return take@move()\n", "")]
    [InlineData("f4p", Slot + "func f4p(q: ref/i32, x: i32) -> i32\n    let c: uniq{q}/ref{q}/i32 = slot()\n    c@follow = x@ref\n    return 0\n", "")]
    [InlineData("retParam", "func retParam(x: i32) -> ref{static}/i32\n    return x@ref\n", "retParam: i32 <- x@ref")]
    public void AnArgumentsStorageEndsWithItsBody(string form, string source, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Caused(source))}]");

    // SPEC 4.9.6, 15.6.4, 16.3.3: a published destroying call composes the destruction its row lists at the call, after its own rows,
    // over the pre-call state: `clear` of an Array, `insertOrReplace`'s unused key (keyParamBad: a parameter's
    // Dictionary, so 4.9.6's key dependencies also reach storage the body does not own); `truncate` and `removeAll` have their Bad rows in
    // ATruncateOrRemoveAllComposesItsElementsDestruction. Each Bad erred at `y = 5` through the composition (DECISIONS R4-M150; before it,
    // R4-M143's referent guard) or the key's dependencies until raw C A3a: the drop stores q, a raw pointer whose value carries no Loan and
    // reaches no holder (SPEC 5, S1-h18), so every row is valid (FIRST A3a, P-f), as each null twin is.
    // D-933 (SPEC 15.7, 13.7.1): a replacement writes only its target and places the
    // new value there, never writing through it, so the target's own Loans (`x@uniq` past `r`, `o@uniq` past `r` to a Field, the element
    // borrow) reach no storage through the value's raw Field: replaceSlotOk (the value addresses a local slot),
    // replaceFieldOk and replaceElementOk are valid (fail-before, by a call: records at the root's storage end and the later `@ref`);
    // replaceValueBad's placed value and replaceDerefBad's old value's drop carry only raw
    // pointers, which carry no Loan (S1-h18), so both are valid from raw C A3a (until then each erred at `y@follow = 5`).
    [Theory]
    [InlineData("arrClearBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder), FIRST raw C A3a (P-f)
    [InlineData("clearNullOk", "")]
    [InlineData("truncateNullOk", "")]
    [InlineData("removeAllNullOk", "")]
    [InlineData("replaceSlotOk", "")]
    [InlineData("replaceFieldOk", "")]
    [InlineData("replaceElementOk", "")]
    [InlineData("replaceValueBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder), FIRST raw C A3a (P-f)
    [InlineData("replaceDerefBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder), FIRST raw C A3a (P-f)
    [InlineData("keyParamBad", "")] // V by S1-h18 (a raw pointer's value carries no Loan and reaches no holder), FIRST raw C A3a (P-f)
    [InlineData("keyParamNullOk", "")]
    public void APublishedDestroyingCallComposesItsRowsDestruction(string form, string expected)
    {
        var c = MirBuildTest.Compile(DropShapes + Form(DropForms, form));
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]))}]");
    }

    // SPEC 15.6.6, 16.3.2, 15.1.6 (PLAN G220): a Drop observes only what its group destroys (A2's walk, MirDropTable.Destroyed, as A4
    // reads it). S's drop writes through its r, so destroying an S observes y's Loan. A case-tested Subject's `.None` arm destroys no S
    // (a5Dropping), nor does an Open group whose S was moved out, leaving an i32 (a5Partial): `y = 2` there is valid. A `_` that keeps
    // the S in the Subject destroys it at the arm's exit, after `y = 2` while y's Loan is live (iA5Dropping, iA5Partial).
    [Theory]
    [InlineData("a5Dropping", "S", "S.init(y@uniq)", "        .Some(let s) => return 0\n        .None\n            y = 2\n            return y\n", "")]
    [InlineData("iA5Dropping", "S", "S.init(y@uniq)", "        .Some(_)\n            y = 2\n            return y\n        .None => return 0\n", "iA5Dropping: y = 2")]
    [InlineData("a5Partial", "(S, i32)", "(S.init(y@uniq), 3)", "        .Some((let s, _))\n            consume(s@move)\n            y = 2\n            return y\n        .None => return 0\n", "")]
    [InlineData("iA5Partial", "(S, i32)", "(S.init(y@uniq), 3)", "        .Some((_, let n))\n            y = 2\n            return y + n\n        .None => return 0\n", "iA5Partial: y = 2")]
    public void ADropObservesOnlyWhatItsGroupDestroys(string form, string item, string made, string arms, string expected)
    {
        var c = MirBuildTest.Compile(
            "struct S {origin a}\n    let r: uniq{a}/i32\n    public init(r: uniq{a}/i32) => self.r = r@move\n    drop\n        self.r@follow = 0\n" +
            $"func consume<T>(value: T) => ()\nfunc {form}(flag: bool) -> i32\n    var y = 1\n    let o: Option<{item}> = if flag\n" +
            $"        yield .Some({made})\n    else => .None\n    match o@move\n{arms}");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // SPEC 15.6, 15.6.6, 16.3.2 (PLAN G4145): the Drop of a value without a `drop` of its own uses each part that it observes, where that may be: one that
    // was moved out is used no more, and what is put there later is another value.
    [Theory]
    [InlineData("var t = (Guard.init(x@uniq), 5)\nfinish(t.0@move)\nx += 10\nput(t.1)", "")]
    [InlineData("var t = (Guard.init(x@uniq), 5)\nx += 10\nput(t.1)", "x += 10")]
    [InlineData("var t = (Guard.init(x@uniq), Guard.init(y@uniq))\nfinish(t.0@move)\nx += 10", "")]
    [InlineData("var t = (Guard.init(x@uniq), Guard.init(y@uniq))\nfinish(t.0@move)\ny += 10", "y += 10")]
    [InlineData("var t = (Guard.init(x@uniq), 5)\nfinish(t.0@move)\nx += 10\nt.0 = Guard.init(x@uniq)", "")] // Put back (PLAN G4145).
    [InlineData("var t = (Guard.init(x@uniq), 5)\nfinish(t.0@move)\nt.0 = Guard.init(x@uniq)\nx += 10", "x += 10")]
    [InlineData("var t = (Guard.init(x@uniq), 5)\nif flag => finish(t.0@move)\nx += 10", "x += 10")] // On one way a Guard is there.
    [InlineData("let t = ((Guard.init(x@uniq), y@ref), 5)\nlet u = t.0.1\ny = 9\nput(t.1)", "")] // The Guard alone is observed.
    [InlineData("let t = ((Guard.init(x@uniq), y@ref), 5)\nx = 9\nput(t.1)", "x = 9")]
    [InlineData("let t = Pack.init(Guard.init(x@uniq), y@ref)\nlet u = t.l\nlet g = t.g@ref\ny = 9", "")] // Pack has no `drop` of its own.
    [InlineData("let t = Owner.init(Guard.init(x@uniq), y@ref)\nlet u = t.l\nlet g = t.g@ref\ny = 9", "y = 9")] // Owner has one, which may read each Field.
    public void ADropUsesThePartsThatItObserves(string body, string expected)
        => Assert.Equal(
            expected.Length == 0 ? [] : [$"parts: {expected}"],
            Problems(
                "struct Guard {origin q}\n    let n: uniq{q}/i32\n    public init(n: uniq{q}/i32) => self.n = n\n    drop\n        self.n@follow += 100\nfunc finish(g: Guard) => ()\nfunc put(n: i32) => ()\n" +
                "struct Pack {origin a, origin b}\n" + "    public let g: Guard{a}\n    public let l: ref{b}/i32\n    public init(g: Guard{a}, l: ref{b}/i32)\n        self.g = g@move\n        self.l = l\n" + "struct Owner {origin a, origin b}\n" + "    public let g: Guard{a}\n    public let l: ref{b}/i32\n    public init(g: Guard{a}, l: ref{b}/i32)\n        self.g = g@move\n        self.l = l\n" + "    drop => ()\n" +
                "func parts(flag: bool)\n    var x = 7\n    var y = 1\n" + string.Concat(body.Split('\n').Select(static line => $"    {line}\n"))));

    // SPEC 15.6, 15.6.6, 16.3.2 (PLAN G4331, G4330): a destruction is one operation for each `drop` that it runs, and each observes what it is given, whatever stands beside that part, also
    // where no Place names it. So the count that a part without a `drop` borrows may be set before the end, and the count that the Log is given may not. Natives: artifacts/units/g4331.
    [Theory]
    [InlineData("let both = (SPARED@ref, Log.init(GIVEN@ref))")]
    [InlineData("let refs: Array<ref/i32> = [SPARED@ref]\nlet both = (refs@move, Log.init(GIVEN@ref))")]
    [InlineData("let refs: Array<ref/i32> = [SPARED@ref]\nlet both = (refs@move.intoIterator(), Log.init(GIVEN@ref))")]
    [InlineData("let both = Two.init(SPARED@ref, Log.init(GIVEN@ref))")]
    [InlineData("let refs: Array<ref/i32> = [SPARED@ref]\nlet both = Two.init(refs@move, Log.init(GIVEN@ref))")]
    [InlineData("let refs: Array<ref/i32> = [SPARED@ref]\nlet both = Two.init(refs@move.intoIterator(), Log.init(GIVEN@ref))")]
    [InlineData("let row: Option<(ref/i32, Log)> = .Some((SPARED@ref, Log.init(GIVEN@ref)))")]
    [InlineData("let count = SPARED@ref\nlet log = Log.init(GIVEN@ref)\nlet show = func [count, log@move] () => take(count)\nshow()")]
    [InlineData("let desk = Desk.init(SPARED@ref, Log.init(GIVEN@ref))@obj")] // Sealed: the payload's own `drop`s.
    [InlineData("let rows: [2 of (ref/i32, Log)] = [(SPARED@ref, Log.init(GIVEN@ref)), (SPARED@ref, Log.init(GIVEN@ref))]\ntake(rows[0]@move)")]
    public void ADropUsesWhatItsDropsAreGiven(string body)
    {
        Assert.Equal(string.Empty, Over("n", "m"));
        Assert.Equal("ComparisonLoanConflict_Kd n = 2", Over("m", "n"));

        string Over(string spared, string given)
            => GivenRecords(body.Replace("SPARED", spared, StringComparison.Ordinal).Replace("GIVEN", given, StringComparison.Ordinal) + "\nn = 2");
    }

    // The same where the value's own Type is abstract: an abstract part is given its own Origins alone, so a count of the body beside it is free (the last, its twin, hands the count to the Log).
    [Theory]
    [InlineData("func tagged<T>(value: T)\n    var n: i32 = 1\n    var rows: Array<(T, ref/i32)> = []\n    rows.append((value@move, n@ref))\n    n = 2\n", "")]
    [InlineData("func tagged<s/T>(value: s/T)\n    s is owner or ref\n    var n: i32 = 1\n    var rows: Array<(s/T, ref/i32)> = []\n    rows.append((value@move, n@ref))\n    n = 2\n", "")]
    [InlineData("func tagged<s/T>(value: s/T)\n    s is rc\n    var n: i32 = 1\n    var rows: Array<(s/T, ref/i32)> = []\n    rows.append((value@move, n@ref))\n    n = 2\n", "")]
    [InlineData("func tagged<T>(value: T)\n    var n: i32 = 1\n    let both = (n@ref, value@move)\n    n = 2\n", "")]
    [InlineData("func tagged<T>(value: T)\n    var n: i32 = 1\n    let both = (value@move, Log.init(n@ref))\n    n = 2\n", "ComparisonLoanConflict_Kd n = 2")]
    public void AnAbstractPartIsGivenItsOwnOriginsAlone(string function, string expected)
        => Assert.Equal(expected, Records(GivenShapes + function + "public func main() => ()\n"));

    // SPEC 8.3.3: a projection past the analysis limit whose form is known (`i32`) is a closed Type where a Field has it, and no abstract part: its Origins were asked for beside any Loan,
    // an internal error.
    [Theory]
    [InlineData("")]
    [InlineData("    var n: i32 = 1\n    let r = n@ref\n")]
    public void AFieldOfAProjectionAtRestHasItsKnownForm(string lent)
        => Assert.Equal(
            "AnalysisLimit_Kd contract; AnalysisLimit_Kd struct",
            Records("contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\nstruct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\ncontract K\n    associate Y\n" +
                $"contract D1: K\n    Self.(K).Y is {string.Concat(Enumerable.Repeat("B<", 34))}L{new string('>', 34)}.(C).X\ncontract D2: K\n    Self.(K).Y is i32\nstruct S\n    Self is D1\n    Self is D2\n" +
                $"struct Q<U, V>\n    var u: U\n    var v: V\nfunc h(p: Q<S.(K).Y, S.(K).Y>)\n{lent}    let z = p@move\npublic func main() => ()\n"));

    // SPEC 15.6, 15.6.4, 15.6.6, 16.3.3: each way in which a Loan that a `drop` is given could be taken for one that it is not, and, where there is one, the VALID form beside it.
    [Theory]
    [InlineData("let both = Both.init(n@ref, Log.init(m@ref))\nn = 2", "n = 2")] // One Origin for the two parts.
    [InlineData("let desk = Related.init(n@ref, Log.init(m@ref))\nn = 2", "n = 2")] // `a outlives b` passes the Loan on.
    [InlineData("var both = (n@ref, Log.init(m@ref))\ntie(both@uniq)\nn = 2", "n = 2")] // So does a call.
    [InlineData("let r = n@ref\nlet both = (m@ref, Look.init(r@ref))\nn = 2", "n = 2")] // An argument that a pointer alone shows.
    [InlineData("var at = m@ref\nlet both = (m@ref, Show.init(at@uniq))\nboth.1.at@follow = n@ref\nn = 2", "n = 2")] // Written behind the borrow that the `drop` is given.
    [InlineData("let desk = OpenDesk.init(n@ref, Log.init(m@ref))@obj\nn = 2", "n = 2")] // Erased: an heir's `drop` may read each Field.
    [InlineData("let both = (Log.init(Total.sum@ref), Touch.init())", "let both = (Log.init(Total.sum@ref), Touch.init())")] // The Log reads what Touch's `drop` writes before.
    [InlineData("let both = (Total.sum@ref, Touch.init(), Log.init(m@ref))", "")]
    [InlineData("var out = o@uniq\ndo\n    let both = (m@ref, Guard.init(n@uniq))\n    out = both.1.sum@follow@uniq\nout@follow = 3", "let both = (m@ref, Guard.init(n@uniq))")] // Reached by the `drop`.
    [InlineData("var out = o@uniq\ndo\n    let both = (n@uniq, Log.init(m@ref))\n    out = both.0@follow@uniq\nout@follow = 3", "")]
    [InlineData("var pair: (Option<Log>, Meter) = (.None, Meter.init(n@uniq))\npair.0 = .Some(Log.init(pair.1.step@ref))", "var pair: (Option<Log>, Meter) = (.None, Meter.init(n@uniq))")] // Read after the Meter.
    [InlineData("var pair: (Option<Log>, Meter) = (.None, Meter.init(n@uniq))\npair.0 = .Some(Log.init(pair.1.step@ref))\nmatch pair.0@move\n    .Some(let log) => take(log@move)\n    .None => ()", "")]
    [InlineData("var room = Room.init(Guard.init(n@uniq), (3, Log.init(m@ref)))\ntake(room.guard@move)\nn = 2\nroom.guard = Guard.init(o@uniq)", "")] // The Log in the unnamed part is not given n.
    [InlineData("var room = Room.init(Guard.init(o@uniq), (3, Log.init(n@ref)))\ntake(room.guard@move)\nn = 2\nroom.guard = Guard.init(o@uniq)", "n = 2")]
    public void ADropKeepsEachLoanThatItIsGiven(string body, string conflict)
        => Assert.Equal(conflict.Length == 0 ? string.Empty : $"ComparisonLoanConflict_Kd {conflict}", GivenRecords(body));

    // DECISIONS R4-M153, SPEC 15.6.6: what the unseen `drop` may be given stands in the part that is past the bound. A part beside it that the program names, and whose end observes nothing, is free; a
    // struct's too, where the deep part can hold no Loan.
    [Theory]
    [InlineData("let w = (items@move, x@ref)\n    let k = w.1@follow", "Guard", "Guard.init(m@ref)", "")]
    [InlineData("let w = (items@move, m@ref)\n    let k = w.1@follow", "Guard", "Guard.init(x@ref)", "OwnershipDepthLimit_Kd let w = (items@move, m@ref)")]
    [InlineData("let w = Pair.init(items@move, x@ref)\n    let k = w.b@follow", "i32", "5", "")]
    public void APartPastTheWalksBoundLeavesANamedPartFree(string held, string item, string lent, string expected)
    {
        var body = $"    let m: i32 = 7\n    let items: {string.Concat(Enumerable.Repeat("Array<", 40))}ITEM{new string('>', 40)} = {new string('[', 40)}LENT{new string(']', 40)}\n    {held}\n    x = 2\n";
        Assert.Equal(expected, LentItems(body, item, lent));
    }

    // A Type of more positions than a contract's graph is asked over (TyCtxt.FlowBound) is not numbered: its own Origins tell its positions apart.
    [Theory]
    [InlineData("m", "n", "ComparisonLoanConflict_Kd n = 2")]
    [InlineData("n", "m", "")]
    public void ADropOfMorePositionsThanAreNumberedUsesWhatItIsGiven(string spared, string given, string expected)
    {
        var (types, values) = (string.Concat(Enumerable.Repeat("ref/i32, ", 1100)), string.Concat(Enumerable.Repeat("m@ref, ", 1099)));
        Assert.Equal(expected, GivenRecords($"let both: ({types}Log) = ({spared}@ref, {values}Log.init({given}@ref))\nn = 2"));
    }

    // DECISIONS R4-M153 (PLAN G4355): what a `drop` past the walk's bound (32) is given nobody sees, so beside a Log, which decides for itself alone, a list 40 deep answers as it does alone: the
    // depth limit, whether its items are Guards, whose `drop` reads the Loan, or borrows. The text that the third's Guard prints would be freed.
    [Theory]
    [InlineData("items@move")]
    [InlineData("(Log.init(), items@move)")]
    public void APartPastTheWalksBoundIsUnsureBesideADecidedOne(string kept)
    {
        var (open, close) = (string.Concat(Enumerable.Repeat("Array<", 40)), new string('>', 40));
        var body = $"    var items: {open}ITEM{close} = {new string('[', 40)}LENT{new string(']', 40)}\n    let held = {kept}\n    x = 2\n";
        Assert.Equal($"OwnershipDepthLimit_Kd let held = {kept}", LentItems(body, "Guard", "Guard.init(p: x@ref)"));
        Assert.Equal($"OwnershipDepthLimit_Kd let held = {kept}", LentItems(body, "ref/i32", "x@ref"));
        Assert.Equal(
            $"OwnershipDepthLimit_Kd let held = {kept}",
            LentItems(body.Replace("x = 2", "texts = []", StringComparison.Ordinal).Replace("    var items", "    var texts: Array<string> = [\"a \\(x)\"]\n    var items", StringComparison.Ordinal), "Text", "Text.init(p: texts[0]@ref)"));
    }

    // SPEC 15.1.6, 16.3.2 (PLAN G4133, G4138): what an earlier arm's test found absent stays absent for an arm that names no part of the
    // Subject exclusively (`.None`, `_`), whether the others leave or go on to the destruction they share: it destroys no S there. An arm
    // with such a name may leave an S there, whose drop observes y's Loan (iA5Lent), whether it uses the name or not (iA5Named).
    [Theory]
    [InlineData("a5Unnamed", "        .Some(.Some(let s)) => return\n        .Some(_) => y = 2\n        .None => ()\n", "")]
    [InlineData("a5Beside", "        .Some(.Some(let s)) => return\n        .Some(let n)\n            lend(n)\n            return\n        .None => y = 2\n", "")]
    [InlineData("a5LentFalls", "        .Some(.Some(let s)) => return\n        .Some(let n) => lend(n)\n        .None => y = 2\n", "")]
    [InlineData("a5NamedFalls", "        .Some(.Some(let s)) => return\n        .Some(let n) => ()\n        .None => y = 2\n", "")]
    [InlineData("a5NoneFirst", "        .None => y = 2\n        .Some(.Some(let s)) => return\n        .Some(let n) => lend(n)\n", "")]
    [InlineData("a5InnerNone", "        .Some(.Some(let s)) => return\n        .Some(.None) => y = 2\n        .Some(let n) => lend(n)\n        .None => ()\n", "")]
    [InlineData("a5NoTest", "        .Some(let n) => lend(n)\n        .None => y = 2\n", "")]
    [InlineData("a5SharedReturn", "        .Some(.Some(let s)) => return\n        .Some(_)\n            y = 2\n            return\n        .None => return\n", "")]
    [InlineData("iA5Lent", "        .Some(.Some(let s)) => return\n        .Some(let n)\n            lend(n)\n            y = 2\n        .None => ()\n", "iA5Lent: y = 2")]
    [InlineData("iA5Named", "        .Some(.Some(let s)) => return\n        .Some(let n) => y = 2\n        .None => ()\n", "iA5Named: y = 2")]
    public void AnExclusiveNameMayRefillWhatATestExcluded(string form, string arms, string expected)
    {
        var c = MirBuildTest.Compile(
            "struct S {origin a}\n    let r: uniq{a}/i32\n    public init(r: uniq{a}/i32) => self.r = r@move\n    drop\n        self.r@follow = 0\n" +
            "func lend(o: uniq/Option<S>) => ()\nfunc made<s/T>(like: s/T, r: uniq{origin a}/i32) -> s{a}/Option<Option<S{a}>>\n    s is owner or uniq\n" +
            $"    loop\n        ()\nfunc {form}<s/T>(like: s/T)\n    s is owner or uniq\n    var y = 1\n    match made(like@move, y@uniq)\n{arms}");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // SPEC 15.1.6, 15.6.6, 16.3.2 (PLAN G4138): the arms share the Subject's destruction, which uses y's Loan only on the ways where an S may be
    // in the Subject: `y = 2` is valid in an arm whose Case has none, whatever the others leave there, and after the S was moved out; so for
    // a part of a `var` until the ways meet. Each invalid twin has an S there: under `_`, a name, in the other element, where the ways have met.
    [Theory]
    [InlineData("dNone", "Option<S{a}>", "    match made(y@uniq)\n        .Some(_) => ()\n        .None => y = 2\n", "")]
    [InlineData("iDWild", "Option<S{a}>", "    match made(y@uniq)\n        .Some(_) => y = 2\n        .None => ()\n", "iDWild: y = 2")]
    [InlineData("iDNamed", "Option<S{a}>", "    match made(y@uniq)\n        .Some(let s) => y = 2\n        .None => ()\n", "iDNamed: y = 2")]
    [InlineData("iDGuarded", "Option<S{a}>", "    match made(y@uniq)\n        .None => ()\n        .Some(_) if flag => ()\n        _ => y = 2\n", "iDGuarded: y = 2")]
    [InlineData("dThird", "Three{a}", "    match made(y@uniq)\n        .A(_) => ()\n        .B(let s) => ()\n        .C => y = 2\n", "")]
    [InlineData("dMovedOut", "Three{a}", "    match made(y@uniq)\n        .A(let s)\n            consume(s@move)\n            y = 2\n        .B(_) => ()\n        .C => ()\n", "")]
    [InlineData("iDOther", "Three{a}", "    match made(y@uniq)\n        .A(let s) => consume(s@move)\n        .B(_) => y = 2\n        .C => ()\n", "iDOther: y = 2")]
    [InlineData("dInner", "Option<Option<S{a}>>", "    match made(y@uniq)\n        .Some(.Some(_)) => ()\n        .Some(.None) => y = 2\n        _ => ()\n", "")]
    [InlineData("iDInner", "Option<Option<S{a}>>", "    match made(y@uniq)\n        .Some(_) => y = 2\n        .None => ()\n", "iDInner: y = 2")]
    [InlineData("dElement", "Option<(Option<S{a}>, i32)>", "    match made(y@uniq)\n        .Some((.Some(_), _)) => ()\n        .Some((.None, _)) => y = 2\n        _ => ()\n", "")]
    [InlineData("iDElement", "Option<(Option<i32>, Option<S{a}>)>", "    match made(y@uniq)\n        .Some((.Some(_), _)) => ()\n        .Some((.None, _)) => y = 2\n        _ => ()\n", "iDElement: y = 2")]
    [InlineData("dDropped", "Option<Box{a}>", "    match made(y@uniq)\n        .Some(_) => ()\n        .None => y = 2\n", "")]
    [InlineData("iDDropped", "Option<Box{a}>", "    match made(y@uniq)\n        .Some(_) => y = 2\n        .None => ()\n", "iDDropped: y = 2")]
    [InlineData("dLoop", "Option<S{a}>", "    var i = 0\n    while i < 3\n        i += 1\n        match made(y@uniq)\n            .Some(_) if flag => continue\n            .Some(_) => ()\n            .None => y = 2\n", "")]
    [InlineData("dPart", "(S{a}, i32)", "    var p = made(y@uniq)\n    if flag\n        consume(p.0@move)\n        y = 2\n    look()\n", "")]
    [InlineData("iDPart", "(S{a}, i32)", "    var p = made(y@uniq)\n    if flag\n        y = 2\n    else\n        consume(p.0@move)\n    look()\n", "iDPart: y = 2")]
    [InlineData("iDJoined", "(S{a}, i32)", "    var p = made(y@uniq)\n    if flag => consume(p.0@move)\n    y = 2\n    look()\n", "iDJoined: y = 2")]
    [InlineData("iDSecond", "(S{a}, S{a})", "    var p = made(y@uniq)\n    if flag\n        consume(p.0@move)\n        y = 2\n    look()\n", "iDSecond: y = 2")]
    public void ADropUsesALoanOnlyWhereItsPartMayBe(string form, string type, string body, string expected)
    {
        var c = MirBuildTest.Compile(
            "struct S {origin a}\n    let r: uniq{a}/i32\n    public init(r: uniq{a}/i32) => self.r = r@move\n    drop\n        self.r@follow = 0\n" +
            "enum Three {origin a}\n    A(S{a})\n    B(S{a})\n    C\nstruct Box {origin a}\n    let s: Option<S{a}>\n" +
            "    public init(s: Option<S{a}>) => self.s = s@move\n    drop => ()\nfunc consume<T>(value: T) => ()\nfunc look() => ()\n" +
            $"func made(r: uniq{{origin a}}/i32) -> {type}\n    loop\n        ()\nfunc {form}(flag: bool)\n    var y = 1\n{body}");
        Assert.Equal($"{form}: [{expected}]", $"{form}: [{string.Join("; ", Problems(c, Analyze(c), LoanCodes))}]");
    }

    // SPEC 4.1, 15.6.6 (R8-X1 U3): a destruction that observes no Origin adds no requirement. Pair has no drop, and a `[0 of Guard]` it
    // holds destroys nothing, as its own Field (a5obs), in a Tuple (atup), an Option (aopt) or a Field's struct (awrap): no Guard's drop
    // observes a at pr's end, so x's Loan ends with pr's last use and `x = 2` is valid. A Guard's drop observes a there (one element:
    // a5obs1, atup1; a Guard Field beside the empty array: aguard), Pair's own drop observes all it reaches (apdrop), and a later use
    // keeps the Loan without any destruction (ause): each errs at `x = 2`. A non-regular Type behind an empty array (agrow, agrowq) is
    // never destroyed: no record at `x = 2`. Their call's OwnershipDepthLimit_Kd is a known limit on these valid programs, an open issue.
    [Theory]
    [InlineData("a5obs", "    public let gs: [0 of Guard{a}]\n", "        self.gs = []\n", "    x = 2\n", "")]
    [InlineData("atup", "    public let t: (i32, [0 of Guard{a}])\n", "        self.t = (1, [])\n", "    x = 2\n", "")]
    [InlineData("aopt", "    public let o: Option<[0 of Guard{a}]>\n", "        self.o = .Some([])\n", "    x = 2\n", "")]
    [InlineData("awrap", "    public let w: Wrap{a}\n", "        self.w = Wrap.init()\n", "    x = 2\n", "")]
    [InlineData("a5obs1", "    public let gs: [1 of Guard{a}]\n", "        self.gs = [Guard.init(p: p)]\n", "    x = 2\n", "a5obs1: x = 2")]
    [InlineData("atup1", "    public let t: (i32, [1 of Guard{a}])\n", "        self.t = (1, [Guard.init(p: p)])\n", "    x = 2\n", "atup1: x = 2")]
    [InlineData("aguard", "    public let gs: [0 of Guard{a}]\n    public let g: Guard{a}\n", "        self.gs = []\n        self.g = Guard.init(p: p)\n", "    x = 2\n", "aguard: x = 2")]
    [InlineData("apdrop", "    public let gs: [0 of Guard{a}]\n", "        self.gs = []\n    drop => ()\n", "    x = 2\n", "apdrop: x = 2")]
    [InlineData("ause", "    public let gs: [0 of Guard{a}]\n", "        self.gs = []\n", "    x = 2\n    inspect(pr@ref)\n", "ause: x = 2")]
    [InlineData("agrow", "    public let kids: [0 of rc/G<(i32, i32)>]\n", "        self.kids = []\n", "    x = 2\n", "agrow: Pair.init(p: x@ref) OwnershipDepthLimit_Kd")]
    [InlineData("agrowq", "    public let kids: [0 of rc/G<(i32, i32)>]\n", "        self.kids = []\n", "", "agrowq: Pair.init(p: x@ref) OwnershipDepthLimit_Kd")]
    public void AFixedArrayWithoutAnElementObservesNothing(string form, string fields, string init, string rest, string expected)
    {
        var c = MirBuildTest.Compile(
            "func inspect<T>(value: ref/T) => ()\nstruct G<T>\n    public var kids: [0 of rc/G<(T, T)>]\n    public init() => self.kids = []\n" +
            "struct Guard {origin a}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    drop => Console.writeLine(\"g\")\n" +
            "struct Wrap {origin a}\n    public let gs: [0 of Guard{a}]\n    public init() => self.gs = []\n" +
            $"struct Pair {{origin a}}\n    public let p: ref{{a}}/i32\n{fields}    public init(p: ref{{a}}/i32)\n        self.p = p\n{init}" +
            $"func {form}()\n    var x: i32 = 1\n    let pr = Pair.init(p: x@ref)\n{rest}");
        Assert.Equal(
            $"{form}: [{expected}]",
            $"{form}: [{string.Join("; ", Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.OwnershipDepthLimit_Kd]))}]");
    }

    // SPEC 4.9.6, 15.6.6: destroying a standard owning iterator, a local's or a loop's, observes what destroying the items it still holds does,
    // for its own `drop` is not user-defined: nothing where they are borrows, whose referent may then be set, and their Loan where they are
    // Guards, whose drop observes it. The item that was taken is gone before the write, so the iterator's end alone decides. So too where a part
    // with a drop of its own, a Log, stands beside the iterator or beside each item: each `drop` observes what it is given.
    [Theory]
    [InlineData("    var items: Array<ITEM> = [LENT, LENT]\n    var it = items@move.intoIterator()\n    _ = it.next()\n    x = 2\n")]
    [InlineData("    var items: Dictionary<string, ITEM> = [\"a\": LENT, \"b\": LENT]\n    var it = items@move.intoIterator()\n    _ = it.next()\n    x = 2\n")]
    [InlineData("    let items: [2 of ITEM] = [LENT, LENT]\n    for item in items@move\n        _ = item@move\n        x = 2\n        exit\n")]
    [InlineData("    var items: Array<ITEM> = [LENT, LENT]\n    for item in items@move\n        _ = item@move\n        x = 2\n        exit\n")]
    [InlineData("    var items: Array<ITEM> = [LENT, LENT]\n    let both = (Log.init(), items@move.intoIterator())\n    x = 2\n")]
    [InlineData("    var items: Array<(Log, ITEM)> = [(Log.init(), LENT), (Log.init(), LENT)]\n    let it = items@move.intoIterator()\n    x = 2\n")]
    public void AnOwningIteratorsDestructionObservesWhatItsItemsDo(string body)
    {
        Assert.Equal(string.Empty, LentItems(body, "ref/i32", "x@ref"));
        Assert.Equal("ComparisonLoanConflict_Kd x = 2", LentItems(body, "Guard", "Guard.init(p: x@ref)"));
    }

    // DECISIONS R4-M153: no `drop` answers Deep, so what an owning iterator destroys past the walk's bound (32) is taken for a destruction that
    // nobody sees, alone and beside a Log: the Guard 40 lists down keeps its Loan.
    [Theory]
    [InlineData("items@move.intoIterator()")]
    [InlineData("(Log.init(), items@move.intoIterator())")]
    public void AnOwningIteratorsItemsPastTheWalksBoundAreObserved(string kept)
    {
        var (open, close) = (string.Concat(Enumerable.Repeat("Array<", 40)), new string('>', 40));
        var body = $"    var items: {open}ITEM{close} = {new string('[', 40)}LENT{new string(']', 40)}\n    let held = {kept}\n    x = 2\n";
        Assert.Equal("ComparisonLoanConflict_Kd x = 2", LentItems(body, "Guard", "Guard.init(p: x@ref)"));
    }

    // SPEC 15.6, 15.6.4, 15.6.6 (G264 U1's review B1): a declared drop whose receiver holds a Writer 40 levels down a Tuple records nothing,
    // at x's reassignment, at its storage end and at each DQ40.init call. The Types name no Origin: q is a raw pointer, which carries no Loan,
    // though it is w's address in dq40Bad, and the drops observe none, so `y@follow = 5` is valid in both.
    // The initializer moves its non-Copy `d` with `d@move` (SPEC 3.5 row 3; R6-check H1-tests (t), da41db914's form).
    [Theory]
    [InlineData("dq40Ok")]
    [InlineData("dq40Bad")]
    public void ADeclaredDropPastTheDepthBoundRecordsNothing(string form)
    {
        var type = new string('(', 40) + "Writer" + string.Concat(Enumerable.Repeat(", i32)", 40));
        var (made, remade) = ($"DQ40.init(d: {Nested("wr@move", 40)})", $"DQ40.init(d: {Nested("Writer.init(q: null)", 40)})");
        var (first, second) = ($"var x = {made}", $"x = {remade}");
        var q = form == "dq40Bad" ? "w@raw@raw/u8" : "null";
        var c = MirBuildTest.Compile(DropShapes + $"struct DQ40\n    public var d: {type}\n    public init(d: {type})\n        self.d = d@move\n" +
            $"    drop\n        return\nfunc {form}(y: uniq/i32)\n    let w = y@follow@ref\n    var slot: raw/u8 = null\n" +
            $"    var wr = Writer.init(q: {q})\n    unsafe => wr.p = slot@raw\n    {first}\n    {second}\n    y@follow = 5\n    usep(slot)\n");
        Assert.Empty(DepthRecords(c, Analyze(c), form).Select(static x => $"{x.Line} {x.Code}"));
    }

    // Site 5, an erased destruction of an abstract part (SPEC 16.3.3, T not proven Copy). By rule R (SPEC 15.6.4, "A destruction asks for no
    // relation but the well-formedness of the `Self` of each `drop` that it runs"; DECISIONS Q34, which replaces the raw C rulings 47 item 3,
    // 48 and 50) it passes no Loan of one part to another's Origin, so what h, x's later value or a parameter's referent holds keeps nothing
    // of the old x: only site5BHolderDiag's `z = 5` conflicts, whose z x.2 borrows and `consume(x@move)` uses.
    [Theory]
    [InlineData("site5GuardBBad", "")]
    [InlineData("site5GuardBOk", "")]
    [InlineData("site5BHolderDiag", "7:5")]
    [InlineData("site5ParamBad", "")]
    [InlineData("site5ParamCopyOk", "")]
    [InlineData("site5ParamSplitOk", "")]
    public void AnErasedDestructionStoresItsPartsLoansWhereAParameterReaches(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(Site5Forms[form])}]");

    // V16 (the design's §5.7; the owner's 「A) 原因を先に直す」 of 2026-10-31, with G342's rows): N locals whose drops store a parameter
    // referent's Loan through their raw slot, each destroyed by a reassignment (N = 8, 16, 32; SPEC 15.6.4's valid shape). Each Loan stays
    // live until `usep(slot)` (15.6.4's example), so the output is quadratic: the work grows at most 5 times as much from 16 to 32 as from 8
    // to 16, the class's precedent for values whose Loans are live together (MirBorrowsTest.Unowned's G342 rows; DECISIONS R4-M160).
    [Fact]
    public void DestructionsWorkStaysWithinTheirLiveLoans()
    {
        const string Shape = "func shape(y: uniq/i32)\n    var slot: raw/u8 = null\n" +
            "«N:    let w{0} = y@follow@ref\n    var x{0} = Writer.init(q: w{0}@raw@raw/u8)\n    unsafe => x{0}.p = slot@raw\n    x{0} = Writer.init(q: null)\n»" +
            "    usep(slot)\npublic func main() => ()\n";
        long[] work = [.. new[] { 8, 16, 32 }.Select(n => Measured(DropShapes + Expand(Shape, n, 0)).Work)];
        output.WriteLine($"N 8, 16, 32: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 5), $"work {string.Join(", ", work)}");
    }

    // V16: A5 on a program version it checked before allocates nothing at destructions: every site's composition, the published
    // destroying calls, a drop writing through a borrow Field and one through stated raw layers, and a Drop through an exclusive
    // reference, whose receiver is its Reborrow (D-918), also through two (D-935: the referent and the Remove nodes of rr2v, rr2td and
    // adX2v interned once); and a nested Function part's erased destruction taking route 1 at its receiver key (PLAN G1575), with the
    // body's own record beside it (fnPairSafeLiveBad: raw C A3a leaves fnPairSiblingBodyLiveBad no record, since a raw pointer's value
    // carries no Loan and a write through it no target, so a raw-free form over the same erased destruction keeps the record-forming
    // path; M's raw-c ruling 72 item 4).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmDestructionAllocatesNothing()
    {
        string[] forms = ["localBad", "tempOnlyBad", "scopeBad", "discardBad", "escapeBad", "setterScopeBad", "fieldBad", "orderBad",
            "baseBad", "tupleBad", "optionBad", "holderBad", "closureBad", "sealedLateBad", "erasedLateBad", "rcCellBad", "arrReassignBad",
            "litScopeBad", "dictReassignBad", "dictKeyReassignBad", "fixedReassignBad", "arrClearBad", "keyParamBad", "derefOk",
            "derefBad", "rr2v", "rr2td", "adX2v"];
        const string Parts = "struct S {origin a}\n    let r: uniq{a}/i32\n    public init(r: uniq{a}/i32) => self.r = r@move\n" +
            "    drop => self.r@follow = 0\nfunc made(r: uniq{origin a}/i32) -> Option<S{a}> => .Some(S.init(r))\n" +
            "func main()\n    var y = 1\n    match made(y@uniq)\n        .Some(_) => y = 2\n        .None => y = 3\nmain()\n"; // A1's second solve (PLAN G4138).
        foreach (var source in new[] { DropShapes + string.Concat(forms.Select(static x => Form(DropForms, x))) + "public func main() => ()\n", Erased(Form(ErasedForms, "fnPairSafeLiveBad")), Parts })
        {
            var c = MirBuildTest.Compile(source);
            var program = c.BuildMir();
            var stratum = new Stratum(c.Types);
            Assert.Equal(0, AllocationMeasurement.Measure(() => stratum.Run(program)));
            Assert.NotEmpty(Problems(c, program, LoanCodes));
        }
    }

    // The records of `main` over a body with the shapes of GivenShapes, the counts n and o, which may be set, and m.
    private static string GivenRecords(string body)
        => Records(GivenShapes + "public func main()\n    var n: i32 = 1\n    var o: i32 = 1\n    let m: i32 = 7\n" + string.Concat(body.Split('\n').Select(static line => $"    {line}\n")));

    // The records of `main` over a body in which ITEM is a Type whose value LENT borrows `x`.
    private static string LentItems(string body, string item, string lent) => Records(
        "struct Guard {origin a}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    drop => Console.writeLine(\"g\")\n" +
        "struct Log\n    drop => Console.writeLine(\"l\")\n" + "struct Pair<A, B>\n    public let a: A\n    public let b: B\n    public init(a: A, b: B)\n        self.a = a@move\n        self.b = b@move\n" + "struct Text {origin a}\n    public let p: ref{a}/string\n    public init(p: ref{a}/string) => self.p = p\n    drop => Console.writeLine(\"\\(self.p@follow)\")\n" +
        "public func main()\n    var x: i32 = 1\n" + body.Replace("ITEM", item, StringComparison.Ordinal).Replace("LENT", lent, StringComparison.Ordinal));
}
